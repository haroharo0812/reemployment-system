using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Notifications;

public class IndexModel : AppPageModel
{
    public List<Notification> Items { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Items = await Db.Notifications.Where(n => n.AccountId == Me.Id).OrderByDescending(n => n.Id).Take(200).ToListAsync();
    }

    /// <summary>通知を既読にしてリンク先へ移動する。</summary>
    public async Task<IActionResult> OnGetOpenAsync(int id)
    {
        await LoadMeAsync();
        var n = await Db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.AccountId == Me.Id);
        if (n is null) return NotFound();
        n.ReadAt ??= Db.Now;
        await Db.SaveChangesAsync();
        return Url.IsLocalUrl(n.Link) ? LocalRedirect(n.Link) : RedirectToPage();
    }

    public async Task<IActionResult> OnPostReadAllAsync()
    {
        await LoadMeAsync();
        await Db.Notifications.Where(n => n.AccountId == Me.Id && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, Db.Now));
        Flash = "すべて既読にしました。";
        return RedirectToPage();
    }
}
