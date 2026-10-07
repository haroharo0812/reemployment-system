using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Reemploy.Core.Data;
using Reemploy.Core.Services;

namespace Reemploy.Web.Infrastructure;

/// <summary>appsettings の EntraId セクション。</summary>
public sealed class EntraIdOptions
{
    public const string Scheme = "EntraId";
    public bool Enabled { get; set; }
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>クライアントシークレット。appsettings に書かず、環境変数 EntraId__ClientSecret かユーザーシークレットで渡す。</summary>
    public string ClientSecret { get; set; } = "";
    public string CallbackPath { get; set; } = "/signin-oidc";
    public string SignedOutCallbackPath { get; set; } = "/signout-callback-oidc";
    /// <summary>ID・パスワードでのログインも残すか（false にすると管理者用の ?local=1 以外は Entra ID だけになる）。</summary>
    public bool AllowPasswordLogin { get; set; } = true;
    /// <summary>ボタンに表示する名前。</summary>
    public string ButtonText { get; set; } = "Microsoft アカウント（Entra ID）でサインイン";

    /// <summary>有効にする設定がそろっているか。そろっていなければ起動はするが Entra ID は使わない。</summary>
    public bool IsConfigured => Enabled && Guid.TryParse(ClientId, out _) && !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientSecret);
    public string Authority => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";
}

public static class EntraIdSetup
{
    public static AuthenticationBuilder AddEntraId(this AuthenticationBuilder auth, IConfiguration cfg, ILogger? log = null)
    {
        var opt = cfg.GetSection("EntraId").Get<EntraIdOptions>() ?? new EntraIdOptions();
        if (opt.Enabled && !opt.IsConfigured)
            log?.LogWarning("EntraId:Enabled=true ですが TenantId / ClientId / ClientSecret がそろっていないため、Entra ID 連携は無効のまま起動します。");
        if (!opt.IsConfigured) return auth;

        return auth.AddOpenIdConnect(EntraIdOptions.Scheme, "Microsoft Entra ID", o =>
        {
            o.Authority = opt.Authority;
            o.ClientId = opt.ClientId;
            o.ClientSecret = opt.ClientSecret;
            o.ResponseType = OpenIdConnectResponseType.Code;   // 認可コードフロー（PKCE 併用）
            o.UsePkce = true;
            o.CallbackPath = opt.CallbackPath;
            o.SignedOutCallbackPath = opt.SignedOutCallbackPath;
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.Scope.Add("profile");
            o.Scope.Add("email");
            o.SaveTokens = false;
            o.MapInboundClaims = false;
            // http（社内 PC の localhost）でも動くよう、form_post ではなくクエリで受け取り、相関 Cookie を Lax にする
            o.ResponseMode = OpenIdConnectResponseMode.Query;
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.Events = new OpenIdConnectEvents
            {
                OnTokenValidated = async ctx =>
                {
                    var p = ctx.Principal!;
                    var oid = p.FindFirstValue("oid") ?? p.FindFirstValue("http://schemas.microsoft.com/identity/claims/objectidentifier");
                    var emails = new[] { p.FindFirstValue("email"), p.FindFirstValue("preferred_username"), p.FindFirstValue("upn") };
                    var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                    var ip = ctx.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
                    var result = await EntraSignIn.ResolveAsync(db, oid, emails, ip);
                    if (result.Account is null)
                    {
                        ctx.HandleResponse();
                        ctx.Response.Redirect("/Account/Login?entraError=" + Uri.EscapeDataString(result.Error ?? "サインインできませんでした。"));
                        return;
                    }
                    // 以降はこのシステムのアカウント（役割・権限）でログインした状態にする
                    ctx.Principal = CurrentUser.Principal(result.Account);
                    var ret = ctx.Properties?.RedirectUri;
                    if (string.IsNullOrEmpty(ret) || ret == "/") ctx.Properties!.RedirectUri = Auth.LoginHome(result.Account.Role);
                },
                OnRemoteFailure = ctx =>
                {
                    ctx.HandleResponse();
                    ctx.Response.Redirect("/Account/Login?entraError=" + Uri.EscapeDataString("Microsoft のサインインを完了できませんでした（" + ctx.Failure?.Message + "）。"));
                    return Task.CompletedTask;
                },
            };
        });
    }
}

/// <summary>ログイン後の移動先（Razor Page と Entra ID の両方で使う）。</summary>
public static class Auth
{
    public static string LoginHome(Reemploy.Core.Domain.AccountRole r) => r switch
    {
        Reemploy.Core.Domain.AccountRole.Applicant => "/My",
        Reemploy.Core.Domain.AccountRole.Dept => "/Dept",
        _ => "/Hr",
    };
}
