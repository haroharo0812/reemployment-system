using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.My;

public class MemorandumModel : AppPageModel
{
    public ReemployApplication App { get; set; } = null!;
    public Memorandum? Memo { get; set; }
    public List<Memorandum> History { get; set; } = [];
    public string? Error { get; set; }

    private async Task LoadAsync()
    {
        await LoadMeAsync();
        App = await Db.Applications.FirstAsync(a => a.ApplicantAccountId == Me.Id);
        // 本人に見せるのは送付済みの版だけ（作成中の版は見せない）
        History = await Db.Memoranda.Include(m => m.Clauses).Where(m => m.ApplicationId == App.Id && m.Status != MemoStatus.Draft)
            .OrderByDescending(m => m.Revision).ToListAsync();
        Memo = History.FirstOrDefault();
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync(string overall)
    {
        await LoadAsync();
        var answers = new Dictionary<int, (bool, string)>();
        foreach (var c in Memo?.Clauses ?? [])
        {
            var v = Request.Form[$"c_{c.Id}"].ToString();
            if (v is "ok" or "ng") answers[c.Id] = (v == "ok", Request.Form[$"cm_{c.Id}"].ToString());
        }
        try
        {
            await new Workflow(Db).RespondMemoAsync(App.Id, Me, answers, overall ?? "", ClientIp, Request.Headers.UserAgent.ToString());
        }
        catch (WorkflowException ex)
        {
            Error = ex.Message;
            return Page();
        }
        var status = (await Db.Applications.FirstAsync(a => a.Id == App.Id)).Status;
        Flash = status == AppStatus.MemoAgreed
            ? "ご確認ありがとうございました。合意事項が確定しました。人事部から契約書類をお送りします。"
            : "相違のお申出を受け付けました。人事担当から内容を確認のうえご連絡します。";
        return Redirect("/My");
    }
}

/// <summary>確認事項の汎用ページ（本人入力分）。</summary>
public class PageModel2 : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Code { get; set; } = "";
    public GenericPage GPage { get; set; } = null!;
    public ReemployApplication App { get; set; } = null!;
    public List<FieldDefinition> Fields { get; set; } = [];
    public Dictionary<string, string?> Values { get; set; } = [];
    public Dictionary<string, string> Errors { get; set; } = [];
    public FieldPolicy Policy { get; set; } = null!;

    private async Task<bool> LoadAsync()
    {
        await LoadMeAsync();
        App = await Db.Applications.FirstAsync(a => a.ApplicantAccountId == Me.Id);
        var page = await Db.GenericPages.AsNoTracking().FirstOrDefaultAsync(p => p.Code == Code && p.IsActive);
        Policy = await FieldPolicy.ForAsync(Db, Me);
        if (page is null || !Policy.PageVisible(page) || App.Status < page.ShowFromStatus) return false;
        GPage = page;
        Fields = (await Db.Fields.AsNoTracking().Where(f => f.GenericPageId == page.Id && f.IsActive).OrderBy(f => f.SortOrder).ToListAsync())
            .Where(f => Policy.For(f).Visible).ToList();
        var stored = await Db.FieldValues.AsNoTracking().Where(v => v.ApplicationId == App.Id).ToListAsync();
        Values = Fields.ToDictionary(f => f.Key, f => stored.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value);
        return true;
    }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync()) return NotFound();
        var input = FormBinding.Read(Request.Form, Fields);
        try
        {
            Errors = await new Workflow(Db).SaveFieldsAsync(App.Id, Me, input, FormPage.General, GPage.Id, validate: true);
        }
        catch (WorkflowException ex) { FlashError = ex.Message; return RedirectToPage(); }
        if (Errors.Count > 0)
        {
            foreach (var kv in input) Values[kv.Key] = kv.Value;
            return Page();
        }
        Flash = $"「{GPage.Title}」を保存しました。";
        return Redirect("/My");
    }

    public FieldInputModel Input(FieldDefinition f) => new(f, Values.GetValueOrDefault(f.Key), Policy.For(f), Errors.GetValueOrDefault(f.Key));
}
