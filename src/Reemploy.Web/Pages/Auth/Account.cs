using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Auth;

public class LogoutModel : AppPageModel
{
    public async Task<IActionResult> OnPostAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Redirect("/Account/Login");
    }

    public IActionResult OnGet() => Redirect("/");
}

public class DeniedModel : AppPageModel
{
    public void OnGet() { }
}

/// <summary>招待リンクから初回パスワードを設定する。</summary>
public class ActivateModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string Token { get; set; } = "";
    [BindProperty] public string NewPassword { get; set; } = "";
    [BindProperty] public string Confirm { get; set; } = "";
    public string? Error { get; set; }
    public string Name { get; set; } = "";
    public bool Valid { get; set; }

    private async Task<Reemploy.Core.Domain.Account?> FindAsync()
    {
        var a = await Db.Accounts.FirstOrDefaultAsync(x => x.Id == Id);
        if (a is null || a.InviteTokenHash is null || a.InviteExpiresAt < Db.Now || a.InviteTokenHash != Passwords.Sha256(Token)) return null;
        return a;
    }

    public async Task OnGetAsync()
    {
        var a = await FindAsync();
        Valid = a is not null;
        Name = a?.DisplayName ?? "";
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var a = await FindAsync();
        Valid = a is not null;
        if (a is null) return Page();
        Name = a.DisplayName;
        if (NewPassword != Confirm) { Error = "確認用のパスワードが一致しません。"; return Page(); }
        if (Passwords.Weakness(NewPassword) is { } w) { Error = w; return Page(); }
        a.PasswordHash = Passwords.Hash(NewPassword);
        a.InviteTokenHash = null;
        a.InviteExpiresAt = null;
        a.MustChangePassword = false;
        a.IsActive = true;
        await Db.SaveChangesAsync();
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, CurrentUser.Principal(a));
        Flash = "パスワードを設定しました。再雇用制度への応募を始められます。";
        return Redirect(LoginModel.Home(a.Role));
    }
}

public class ChangePasswordModel : AppPageModel
{
    [BindProperty] public string CurrentPassword { get; set; } = "";
    [BindProperty] public string NewPassword { get; set; } = "";
    [BindProperty] public string Confirm { get; set; } = "";
    public string? Error { get; set; }

    public async Task OnGetAsync() => await LoadMeAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        var me = await LoadMeAsync();
        if (!Passwords.Verify(CurrentPassword, me.PasswordHash)) { Error = "現在のパスワードが正しくありません。"; return Page(); }
        if (NewPassword != Confirm) { Error = "確認用のパスワードが一致しません。"; return Page(); }
        if (NewPassword == CurrentPassword) { Error = "現在と異なるパスワードにしてください。"; return Page(); }
        if (Passwords.Weakness(NewPassword) is { } w) { Error = w; return Page(); }
        me.PasswordHash = Passwords.Hash(NewPassword);
        me.MustChangePassword = false;
        await Db.SaveChangesAsync();
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, CurrentUser.Principal(me));
        Flash = "パスワードを変更しました。";
        return Redirect(LoginModel.Home(me.Role));
    }
}
