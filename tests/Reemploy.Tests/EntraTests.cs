using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Tests;

/// <summary>Entra ID サインイン後のアカウント対応付け（実際の Entra ID には接続しない）。</summary>
[Collection("db")]
public class EntraSignInTests(DbFixture fx)
{
    [Fact]
    public async Task 初回はメールアドレスで紐付け2回目以降はオブジェクトIDで照合する()
    {
        await using var db = fx.NewContext();
        var oid = Guid.NewGuid().ToString();
        var r1 = await EntraSignIn.ResolveAsync(db, oid, [null, "HR.SATO@example.co.jp"], "127.0.0.1");   // 大文字小文字は区別しない
        Assert.NotNull(r1.Account);
        Assert.True(r1.Linked);
        Assert.Equal("hr.sato", r1.Account!.LoginId);
        Assert.Equal(oid, (await db.Accounts.AsNoTracking().FirstAsync(a => a.LoginId == "hr.sato")).EntraObjectId);
        Assert.True(await db.AuditLogs.AnyAsync(l => l.Action == "ENTRA_LINK" && l.EntityKey == r1.Account.Id.ToString()));

        // メールが変わっても oid で同じアカウントになる
        var r2 = await EntraSignIn.ResolveAsync(db, oid, ["changed@example.co.jp"], "127.0.0.1");
        Assert.Equal(r1.Account.Id, r2.Account!.Id);
        Assert.False(r2.Linked);

        // 紐付け済みのアカウントに別の oid では入れない
        var r3 = await EntraSignIn.ResolveAsync(db, Guid.NewGuid().ToString(), ["hr.sato@example.co.jp"], "127.0.0.1");
        Assert.Null(r3.Account);
        Assert.Contains("別の Microsoft アカウント", r3.Error);

        // 解除すると、次回はメールアドレスで紐付け直せる
        await EntraSignIn.UnlinkAsync(db, r1.Account.Id);
        var r4 = await EntraSignIn.ResolveAsync(db, Guid.NewGuid().ToString(), ["hr.sato@example.co.jp"], "127.0.0.1");
        Assert.NotNull(r4.Account);
        await EntraSignIn.UnlinkAsync(db, r1.Account.Id);
    }

    [Fact]
    public async Task 未登録や停止中や識別子なしはサインインさせない()
    {
        await using var db = fx.NewContext();
        Assert.Contains("登録されていません", (await EntraSignIn.ResolveAsync(db, Guid.NewGuid().ToString(), ["nobody@example.co.jp"], "")).Error);
        Assert.Contains("メールアドレスが設定されていない", (await EntraSignIn.ResolveAsync(db, Guid.NewGuid().ToString(), [null, ""], "")).Error);
        Assert.Contains("oid", (await EntraSignIn.ResolveAsync(db, null, ["hr.tanaka@example.co.jp"], "")).Error);
        var a = await db.Accounts.FirstAsync(x => x.LoginId == "fac.yoshida");
        a.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Contains("利用停止中", (await EntraSignIn.ResolveAsync(db, Guid.NewGuid().ToString(), [a.Email], "")).Error);
        a.IsActive = true;
        a.EntraObjectId = null;
        await db.SaveChangesAsync();
    }

    [Fact]
    public void 設定がそろわなければ有効にしない()
    {
        Assert.False(new EntraIdOptions { Enabled = true, TenantId = "contoso.onmicrosoft.com", ClientId = "not-a-guid", ClientSecret = "x" }.IsConfigured);
        Assert.False(new EntraIdOptions { Enabled = true, TenantId = "t", ClientId = Guid.NewGuid().ToString(), ClientSecret = "" }.IsConfigured);
        Assert.False(new EntraIdOptions { Enabled = false, TenantId = "t", ClientId = Guid.NewGuid().ToString(), ClientSecret = "x" }.IsConfigured);
        var ok = new EntraIdOptions { Enabled = true, TenantId = "11111111-2222-3333-4444-555555555555", ClientId = Guid.NewGuid().ToString(), ClientSecret = "x" };
        Assert.True(ok.IsConfigured);
        Assert.Equal("https://login.microsoftonline.com/11111111-2222-3333-4444-555555555555/v2.0", ok.Authority);
    }
}

[Collection("web")]
public class EntraLoginPageTests(WebFixture fx)
{
    [Fact]
    public async Task 既定では無効でボタンを出さず_有効にするとボタンを出しパスワード欄を隠せる()
    {
        var off = await fx.Factory.CreateClient().GetStringAsync("/Account/Login");
        Assert.DoesNotContain("/Account/EntraSignIn", off);
        var r = await fx.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).GetAsync("/Account/EntraSignIn");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/Account/Login", r.Headers.Location!.ToString());

        string[] keys = ["EntraId__Enabled", "EntraId__TenantId", "EntraId__ClientId", "EntraId__ClientSecret", "EntraId__AllowPasswordLogin"];
        try
        {
            Environment.SetEnvironmentVariable(keys[0], "true");
            Environment.SetEnvironmentVariable(keys[1], "11111111-2222-3333-4444-555555555555");
            Environment.SetEnvironmentVariable(keys[2], "22222222-3333-4444-5555-666666666666");
            Environment.SetEnvironmentVariable(keys[3], "dummy-secret");
            Environment.SetEnvironmentVariable(keys[4], "false");
            await using var on = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Development"));
            var c = on.CreateClient();
            var html = await c.GetStringAsync("/Account/Login");
            Assert.Contains("/Account/EntraSignIn", html);
            Assert.Contains("Microsoft アカウント（Entra ID）でサインイン", html);
            Assert.DoesNotContain("id=\"Password\"", html);
            Assert.Contains("id=\"Password\"", await c.GetStringAsync("/Account/Login?local=1"));   // 管理者用
        }
        finally
        {
            foreach (var k in keys) Environment.SetEnvironmentVariable(k, null);
        }
    }
}
