using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Tests;

/// <summary>Web アプリを専用 DB（ReemployDb_WebTest）で起動する。</summary>
public sealed class WebFixture : IAsyncLifetime
{
    public const string ConnectionString = @"Server=(localdb)\Reemploy;Database=ReemployDb_WebTest;Trusted_Connection=True;TrustServerCertificate=True";
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Reemploy", ConnectionString);
        Environment.SetEnvironmentVariable("Automation__Enabled", "false");
        Environment.SetEnvironmentVariable("Security__LoginAttemptsPer5Minutes", "1000");
        Environment.SetEnvironmentVariable("Mail__PickupDirectory", Path.Combine(Path.GetTempPath(), "reemploy-test-mail"));
        await Reemploy.Web.Infrastructure.DbInitializer.EnsureAttachedAsync(ConnectionString, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Development"));
        _ = Factory.Server;   // 起動（マイグレーション＋デモデータ投入）
    }

    public AppDbContext NewContext() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task<HttpClient> LoginAsync(string loginId)
    {
        var c = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var html = await c.GetStringAsync("/Account/Login");
        var token = Token(html);
        var res = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["LoginId"] = loginId, ["Password"] = Seeder.DemoPassword, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return c;
    }

    public static string Token(string html)
        => Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
    }
}

[CollectionDefinition("web")]
public sealed class WebCollection : ICollectionFixture<WebFixture>;

[Collection("web")]
public class WebTests(WebFixture fx)
{
    private static async Task<string> Ok(HttpClient c, string url)
    {
        var res = await c.GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url} → {(int)res.StatusCode}\n{(body.Length > 2000 ? body[..2000] : body)}");
        return body;
    }

    [Fact]
    public async Task 人事管理者は全画面を開ける()
    {
        var c = await fx.LoginAsync("hradmin");
        foreach (var url in new[]
        {
            "/Hr", "/Hr/Applications", "/Hr/Applications?due=over", "/Hr/Applications?status=Contracted&sort=retire", "/Hr/Applications?closed=true&q=上田",
            "/Hr/Employees", "/Hr/Employees?filter=unapplied", "/Hr/Employees?filter=all", "/Hr/Automation", "/Hr/Automation?mail=Queued", "/Hr/Reports", "/Hr/Reports?year=2027",
            "/Hr/Admin/Forms", "/Hr/Admin/FieldEdit", "/Hr/Admin/Permissions", "/Hr/Admin/Permissions?role=Dept", "/Hr/Admin/Deadlines", "/Hr/Admin/Templates",
            "/Hr/Admin/Integration", "/Hr/Admin/Settings", "/Hr/Admin/Accounts", "/Hr/Admin/Audit", "/Chat", "/Notifications", "/Account/ChangePassword",
        }) await Ok(c, url);

        await using var db = fx.NewContext();
        var tabs = new[] { "overview", "answers", "pages", "review", "conditions", "compliance", "memo", "docs", "reneg", "deadlines", "chat", "history" };
        foreach (var id in await db.Applications.Where(a => a.Status != AppStatus.Draft).Select(a => a.Id).ToListAsync())
            foreach (var t in tabs) await Ok(c, $"/Hr/Application/{id}?tab={t}");
        var fieldId = await db.Fields.Select(f => f.Id).FirstAsync();
        await Ok(c, $"/Hr/Admin/FieldEdit?id={fieldId}");
        var page = await db.GenericPages.Select(p => p.Id).FirstAsync();
        await Ok(c, $"/Hr/Admin/Permissions?pageFilter={page}");
        foreach (var d in await db.Documents.Select(d => d.Id).Take(6).ToListAsync())
        {
            await Ok(c, $"/Documents/View/{d}");
            var docx = await c.GetAsync($"/Documents/View/{d}?handler=Docx");
            Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", docx.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task 受入部署は自部署の画面だけ開ける()
    {
        var c = await fx.LoginAsync("dev.takahashi");
        await Ok(c, "/Dept");
        await Ok(c, "/Dept?tab=progress");
        await Ok(c, "/Dept?tab=done");
        await Ok(c, "/Dept/Posts");
        await using var db = fx.NewContext();
        var dev = await db.Departments.FirstAsync(d => d.Code == "E400");
        foreach (var id in await db.Applications.Where(a => a.AssignedDepartmentId == dev.Id && a.Status != AppStatus.Draft).Select(a => a.Id).ToListAsync())
            await Ok(c, $"/Dept/Review/{id}");
        // 他部署の申請は存在を伏せる
        var other = await db.Applications.FirstAsync(a => a.AssignedDepartmentId != dev.Id && a.Status != AppStatus.Draft && !db.DeptReviews.Any(r => r.ApplicationId == a.Id && r.DepartmentId == dev.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Dept/Review/{other.Id}")).StatusCode);
        // 人事の画面・書類は見られない
        var hr = await c.GetAsync("/Hr");
        Assert.Equal(HttpStatusCode.Redirect, hr.StatusCode);
        Assert.Contains("/Account/Denied", hr.Headers.Location!.ToString());
        var doc = await db.Documents.FirstAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Documents/View/{doc.Id}")).StatusCode);
    }

    [Fact]
    public async Task 応募者は自分の確認ページと覚書と書類を開ける()
    {
        var c = await fx.LoginAsync("10020518");   // 本人確認中
        var my = await Ok(c, "/My");
        Assert.Contains("合意事項（覚書）のご確認をお願いします", my);
        var memo = await Ok(c, "/My/Memorandum");
        Assert.Contains("相違なし", memo);
        await Ok(c, "/Chat");
        await Ok(c, "/Notifications");

        var c2 = await fx.LoginAsync("10020412");  // 書類受領待ち
        var my2 = await Ok(c2, "/My");
        Assert.Contains("契約書類を受け取ってください", my2);
        await using var db = fx.NewContext();
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == "10020412");
        var doc = await db.Documents.FirstAsync(d => d.ApplicationId == app.Id);
        await Ok(c2, $"/Documents/View/{doc.Id}");
        // 他人の書類は見られない
        var others = await db.Documents.FirstAsync(d => d.ApplicationId != app.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await c2.GetAsync($"/Documents/View/{others.Id}")).StatusCode);
        // 人事・部署の画面には入れない
        Assert.Equal(HttpStatusCode.Redirect, (await c2.GetAsync("/Hr")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await c2.GetAsync("/Dept")).StatusCode);
    }

    [Fact]
    public async Task 入力途中の応募者はステップ形式のフォームを開ける()
    {
        var c = await fx.LoginAsync("10021628");
        var html = await Ok(c, "/Apply");
        Assert.Contains("基本情報の確認", html);
        Assert.Contains("希望する働き方", html);
        Assert.Contains("入力内容の確認", html);
        Assert.Contains("data-autosave", html);
    }

    [Fact]
    public async Task 参加していないチャットは人事管理者でも見られない()
    {
        var c = await fx.LoginAsync("hradmin");
        await using var db = fx.NewContext();
        var admin = await db.Accounts.FirstAsync(a => a.LoginId == "hradmin");
        var thread = await db.ChatThreads.FirstAsync(t => !t.Participants.Any(p => p.AccountId == admin.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Chat/Thread/{thread.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/Chat/Thread/{thread.Id}?handler=Messages&id={thread.Id}&after=0")).StatusCode);
    }

    [Fact]
    public async Task 未ログインはログイン画面へ送られトップは表示できる()
    {
        var c = fx.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var top = await c.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
        var body = await top.Content.ReadAsStringAsync();
        Assert.Contains("現在募集中の受入ポスト", body);
        var my = await c.GetAsync("/My");
        Assert.Equal(HttpStatusCode.Redirect, my.StatusCode);
        Assert.Contains("/Account/Login", my.Headers.Location!.ToString());
        Assert.Contains("Content-Security-Policy", top.Headers.Select(h => h.Key));
    }

    [Fact]
    public async Task APIはキーなしで拒否しキーがあれば締結データを返す()
    {
        var c = fx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/contracts")).StatusCode);
        var raw = "rk_" + Reemploy.Core.Services.Passwords.NewToken();
        await using (var db = fx.NewContext())
        {
            db.ApiKeys.Add(new ApiKey { Name = "テスト", Prefix = raw[..8], KeyHash = Reemploy.Core.Services.Passwords.Sha256(raw), CreatedAt = DateTime.Now });
            await db.SaveChangesAsync();
        }
        c.DefaultRequestHeaders.Add("X-Api-Key", raw);
        var json = await c.GetStringAsync("/api/v1/contracts");
        Assert.Contains("\"applicationNo\"", json);
        Assert.Contains("\"conditions\"", json);
        Assert.DoesNotContain("health", json);
        var list = await c.GetStringAsync("/api/v1/applications?status=MemoConfirming");
        Assert.Contains("MemoConfirming", list);
    }

    /// <summary>画面を開いてトークンを取り、フォームを送信する。</summary>
    private static async Task<HttpResponseMessage> PostAsync(HttpClient c, string pageUrl, string postUrl, Dictionary<string, string> fields)
    {
        var html = await Ok(c, pageUrl);
        fields["__RequestVerificationToken"] = WebFixture.Token(html);
        return await c.PostAsync(postUrl, new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task 画面のボタン操作で覚書送付から契約締結まで進められる()
    {
        await using var db = fx.NewContext();
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == "10021517");
        Assert.Equal(AppStatus.MemoPreparing, app.Status);
        var owner = await db.Accounts.FirstAsync(a => a.Id == app.HrOwnerId);
        var hr = await fx.LoginAsync(owner.LoginId);
        var res = await PostAsync(hr, $"/Hr/Application/{app.Id}?tab=memo", $"/Hr/Application/{app.Id}?handler=SendMemo&tab=memo", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var me = await fx.LoginAsync("10021517");
        db.ChangeTracker.Clear();
        var memo = await db.Memoranda.Include(m => m.Clauses).Where(m => m.ApplicationId == app.Id).OrderByDescending(m => m.Revision).FirstAsync();
        Assert.Equal(MemoStatus.Sent, memo.Status);
        var answers = memo.Clauses.ToDictionary(c => $"c_{c.Id}", c => "ok");
        answers["overall"] = "";
        res = await PostAsync(me, "/My/Memorandum", "/My/Memorandum", answers);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        res = await PostAsync(hr, $"/Hr/Application/{app.Id}?tab=docs", $"/Hr/Application/{app.Id}?handler=Issue&tab=docs", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        db.ChangeTracker.Clear();
        var docs = await db.Documents.Where(d => d.ApplicationId == app.Id && d.Status == DocStatus.Issued).ToListAsync();
        Assert.True(docs.Count >= 4);
        foreach (var d in docs)
            await PostAsync(me, "/My", "/My?handler=Receipt", new() { ["docId"] = d.Id.ToString() });
        db.ChangeTracker.Clear();
        Assert.Equal(AppStatus.Contracted, (await db.Applications.FirstAsync(a => a.Id == app.Id)).Status);
    }

    [Fact]
    public async Task 部署長が画面で承認すると人事確認に進み人事がチェックを実行できる()
    {
        await using var db = fx.NewContext();
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == "10020846");
        Assert.Equal(AppStatus.DeptApproval, app.Status);
        var head = await fx.LoginAsync("dev.takahashi");
        var res = await PostAsync(head, $"/Dept/Review/{app.Id}", $"/Dept/Review/{app.Id}?handler=Approve", new() { ["comment"] = "承認します" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        db.ChangeTracker.Clear();
        Assert.Equal(AppStatus.HrCheck, (await db.Applications.FirstAsync(a => a.Id == app.Id)).Status);

        var hr = await fx.LoginAsync("hradmin");
        res = await PostAsync(hr, $"/Hr/Application/{app.Id}?tab=compliance", $"/Hr/Application/{app.Id}?handler=RunCheck&tab=compliance", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.True(await db.ComplianceChecks.AnyAsync(c => c.ApplicationId == app.Id));
        var page = await Ok(hr, $"/Hr/Application/{app.Id}?tab=compliance");
        Assert.Contains("L09", page);
    }

    [Fact]
    public async Task ログアウトするとセッションが切れる()
    {
        var c = await fx.LoginAsync("hr.tanaka");
        var res = await PostAsync(c, "/Hr", "/Account/Logout", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Account/Login", res.Headers.Location!.ToString());
        var after = await c.GetAsync("/Hr");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/Account/Login", after.Headers.Location!.ToString());
    }

    [Fact]
    public async Task 健康情報は伏字設定の人事担当には表示されず閲覧は記録される()
    {
        await using var db = fx.NewContext();
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == "10020731");   // 健康情報ありのデモ
        var tanaka = await fx.LoginAsync("hr.tanaka");
        var masked = await Ok(tanaka, $"/Hr/Application/{app.Id}?tab=answers");
        Assert.DoesNotContain("月 1 回の通院", masked);
        Assert.Contains("閲覧権限なし", masked);
        var sato = await fx.LoginAsync("hr.sato");
        var shown = await Ok(sato, $"/Hr/Application/{app.Id}?tab=answers");
        Assert.Contains("月 1 回の通院", shown);
        Assert.True(await db.AuditLogs.AnyAsync(l => l.ApplicationId == app.Id && l.Action == "VIEW_SENSITIVE"));
        // 受入部署には項目自体を出さない
        var dept = await fx.LoginAsync("tc.kato");
        var deptView = await Ok(dept, $"/Dept/Review/{app.Id}");
        Assert.DoesNotContain("月 1 回の通院", deptView);
        Assert.DoesNotContain("配慮を希望する内容", deptView);
    }

    [Fact]
    public async Task パスワードを5回続けて誤るとロックされる()
    {
        var c = fx.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string body = "";
        for (var i = 0; i < 6; i++)
        {
            var html = await c.GetStringAsync("/Account/Login");
            var res = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["LoginId"] = "hr.kobayashi", ["Password"] = "wrong-password-1", ["__RequestVerificationToken"] = WebFixture.Token(html),
            }));
            body = await res.Content.ReadAsStringAsync();
        }
        Assert.Contains("まで利用できません", body);
        await using var db = fx.NewContext();
        Assert.True(await db.AuditLogs.CountAsync(l => l.Action == "LOGIN_FAIL" && l.ActorName == "hr.kobayashi") >= 5);
    }

    [Fact]
    public async Task マッチング画面は人事に3タブ表示され合わない一覧は部署に見せない()
    {
        var hr = await fx.LoginAsync("hradmin");
        var matches = await Ok(hr, "/Hr/Matching");
        Assert.Contains("合うポストがある", matches);
        var nomatch = await Ok(hr, "/Hr/Matching?tab=nomatch");
        Assert.Contains("土屋 康夫", nomatch);
        Assert.Contains("検討依頼を送る", nomatch);
        Assert.Contains("{{宛先部署}}", nomatch);
        await Ok(hr, "/Hr/Matching?tab=requests");

        var dept = await fx.LoginAsync("dev.takahashi");
        var r = await dept.GetAsync("/Hr/Matching?tab=nomatch");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/Account/Denied", r.Headers.Location!.ToString());
        var mine = await Ok(dept, "/Dept/Matching");
        Assert.DoesNotContain("土屋 康夫", mine);
        Assert.DoesNotContain("配慮を希望する内容", mine);
    }

    [Fact]
    public async Task 人事が画面から検討依頼を送り部署が画面で回答できる()
    {
        await using var db = fx.NewContext();
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == "10021951");
        var qa = await db.Departments.FirstAsync(d => d.Code == "E410");
        var hr = await fx.LoginAsync("hradmin");
        var res = await PostAsync(hr, "/Hr/Matching?tab=nomatch", "/Hr/Matching?handler=Send", new()
        {
            ["applicationId"] = app.Id.ToString(), ["departmentIds"] = qa.Id.ToString(),
            ["subject"] = "【再雇用】受入のご検討のお願い", ["message"] = "{{宛先部署}} ご担当者様\n海外品質監査での受入をご検討ください。",
            ["due"] = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd"),
        });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var req = await db.ConsiderationRequests.FirstAsync(r => r.ApplicationId == app.Id && r.DepartmentId == qa.Id);
        Assert.StartsWith(qa.Name, req.Message);

        // 他部署には見えず、依頼先の部署には見える
        var dev = await fx.LoginAsync("dev.takahashi");
        Assert.DoesNotContain("海外品質監査での受入", await Ok(dev, "/Dept/Matching?tab=requests"));
        var qaHead = await fx.LoginAsync("qa.watanabe");
        Assert.Contains("海外品質監査での受入", await Ok(qaHead, "/Dept/Matching?tab=requests"));
        res = await PostAsync(qaHead, "/Dept/Matching?tab=requests", "/Dept/Matching?handler=Respond", new()
        {
            ["requestId"] = req.Id.ToString(), ["consider"] = "true", ["response"] = "検討します",
        });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        db.ChangeTracker.Clear();
        Assert.Equal(ConsiderationStatus.Considering, (await db.ConsiderationRequests.FirstAsync(r => r.Id == req.Id)).Status);
        Assert.Contains("この部署で審査を依頼", await Ok(hr, "/Hr/Matching?tab=requests"));
    }
}

