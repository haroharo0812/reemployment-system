using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Auth;

[EnableRateLimiting("login")]
public class LoginModel : AppPageModel
{
    [BindProperty] public string LoginId { get; set; } = "";
    [BindProperty] public string Password { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; set; }
    public bool ShowDemo { get; set; }
    public string CompanyName { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? EntraError { get; set; }
    [BindProperty(SupportsGet = true)] public string? Local { get; set; }
    public EntraIdOptions Entra { get; set; } = new();
    /// <summary>ID・パスワードの欄を出すか（Entra ID だけにした場合も、?local=1 なら管理者用に出す）。</summary>
    public bool ShowPassword => !Entra.IsConfigured || Entra.AllowPasswordLogin || Local is "1" or "true";

    public async Task OnGetAsync()
    {
        Entra = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<EntraIdOptions>>().Value;
        ShowDemo = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Demo:Seed", true);
        CompanyName = (await PolicySettings.LoadAsync(Db)).CompanyName;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await OnGetAsync();
        if (!ShowPassword) { Error = "この環境では Microsoft アカウント（Entra ID）でサインインしてください。"; return Page(); }
        var a = await Db.Accounts.FirstOrDefaultAsync(x => x.LoginId == LoginId.Trim());
        var now = Db.Now;
        if (a is not null && a.LockedUntil is { } until && until > now)
        {
            Error = $"ログインに続けて失敗したため、{until:HH:mm} まで利用できません。";
            return Page();
        }
        if (a is null || !a.IsActive || string.IsNullOrEmpty(a.PasswordHash) || !Passwords.Verify(Password, a.PasswordHash))
        {
            if (a is not null)
            {
                a.FailedLoginCount++;
                if (a.FailedLoginCount >= 5) { a.LockedUntil = now.AddMinutes(15); a.FailedLoginCount = 0; }
                Db.AuditLogs.Add(new AuditLog { Action = "LOGIN_FAIL", Entity = "Account", EntityKey = a.Id.ToString(), Changes = "{}", ActorName = a.LoginId, Ip = ClientIp });
                await Db.SaveChangesAsync();
            }
            Error = "ログイン ID またはパスワードが正しくありません。";
            return Page();
        }
        a.FailedLoginCount = 0;
        a.LockedUntil = null;
        a.LastLoginAt = now;
        Db.AuditLogs.Add(new AuditLog { Action = "LOGIN", Entity = "Account", EntityKey = a.Id.ToString(), Changes = "{}", ActorId = a.Id, ActorName = a.DisplayName, Ip = ClientIp });
        await Db.SaveChangesAsync();
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, CurrentUser.Principal(a));

        if (a.MustChangePassword) return RedirectToPage("/Account/ChangePassword");
        if (!string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)) return LocalRedirect(ReturnUrl);
        return Redirect(Home(a.Role));
    }

    public static string Home(AccountRole r) => r switch
    {
        AccountRole.Applicant => "/My",
        AccountRole.Dept => "/Dept",
        _ => "/Hr",
    };
}
