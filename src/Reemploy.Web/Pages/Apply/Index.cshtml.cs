using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Apply;

public class IndexModel : AppPageModel
{
    public ReemployApplication App { get; set; } = null!;
    public Employee Emp { get; set; } = null!;
    public List<FieldDefinition> Fields { get; set; } = [];
    public List<string> Sections { get; set; } = [];
    public Dictionary<string, string?> Values { get; set; } = [];
    public Dictionary<string, string> Errors { get; set; } = [];
    public FieldPolicy Policy { get; set; } = null!;
    public List<AcceptancePost> Posts { get; set; } = [];
    public string? NotOpen { get; set; }
    [BindProperty] public int? FirstPostId { get; set; }
    [BindProperty] public int? SecondPostId { get; set; }
    [BindProperty] public bool ElectronicDelivery { get; set; }
    [BindProperty(SupportsGet = true)] public int CurrentStep { get; set; }

    private async Task<bool> LoadAsync()
    {
        await LoadMeAsync();
        try
        {
            App = await new Workflow(Db).GetOrCreateDraftAsync(Me);
        }
        catch (WorkflowException ex)
        {
            NotOpen = ex.Message;
            return false;
        }
        Emp = await Db.Employees.Include(e => e.Department).Include(e => e.Location).FirstAsync(e => e.Id == App.EmployeeId);
        Policy = await FieldPolicy.ForAsync(Db, Me);
        Fields = (await Db.Fields.AsNoTracking().Where(f => f.IsActive && f.Page == FormPage.Application).OrderBy(f => f.SortOrder).ToListAsync())
            .Where(f => Policy.For(f).Visible).ToList();
        Sections = Fields.Select(f => string.IsNullOrEmpty(f.Section) ? "その他" : f.Section).Distinct().ToList();
        var stored = await Db.FieldValues.AsNoTracking().Where(v => v.ApplicationId == App.Id).ToListAsync();
        Values = Fields.ToDictionary(f => f.Key, f => stored.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value);
        Posts = await Db.Posts.AsNoTracking().Include(p => p.Department).Include(p => p.Location).Where(p => p.IsOpen).OrderBy(p => p.DepartmentId).ToListAsync();
        return true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync()) return Page();
        if (App.Status != AppStatus.Draft)
        {
            Flash = "応募は提出済みです。手続の状況は再雇用確認ページでご確認ください。";
            return Redirect("/My");
        }
        FirstPostId = App.FirstPostId;
        SecondPostId = App.SecondPostId;
        ElectronicDelivery = App.ElectronicDeliveryConsent;
        return Page();
    }

    /// <summary>自動保存（入力チェックはしない）。</summary>
    public async Task<IActionResult> OnPostAutosaveAsync()
    {
        if (!await LoadAsync() || App.Status != AppStatus.Draft) return BadRequest();
        var wf = new Workflow(Db);
        await wf.SaveFieldsAsync(App.Id, Me, FormBinding.Read(Request.Form, Fields), FormPage.Application);
        await wf.SaveApplicantChoicesAsync(App.Id, Me, FirstPostId, SecondPostId, ElectronicDelivery);
        return new JsonResult(new { savedAt = Db.Now.ToString("HH:mm:ss") });
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await LoadAsync()) return Page();
        var wf = new Workflow(Db);
        await wf.SaveFieldsAsync(App.Id, Me, FormBinding.Read(Request.Form, Fields), FormPage.Application);
        await wf.SaveApplicantChoicesAsync(App.Id, Me, FirstPostId, SecondPostId, ElectronicDelivery);
        Flash = "下書きを保存しました。続きはいつでも入力できます。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSubmitAsync()
    {
        if (!await LoadAsync()) return Page();
        var wf = new Workflow(Db);
        var input = FormBinding.Read(Request.Form, Fields);
        // 入力値を画面に戻せるようにしておく
        foreach (var kv in input) Values[kv.Key] = kv.Value;
        try
        {
            await wf.SaveApplicantChoicesAsync(App.Id, Me, FirstPostId, SecondPostId, ElectronicDelivery);
            await wf.SaveFieldsAsync(App.Id, Me, input, FormPage.Application);
            Errors = await wf.ValidateForSubmitAsync(App.Id, Me);
            if (Errors.Count > 0)
            {
                CurrentStep = StepOf(Errors.Keys.First());
                return Page();
            }
            await wf.SubmitAsync(App.Id, Me);
        }
        catch (WorkflowException ex)
        {
            FlashError = ex.Message;
            return RedirectToPage();
        }
        Flash = "応募を受け付けました。受入部署の審査が始まります。進み具合はこのページでいつでも確認できます。";
        return Redirect("/My");
    }

    /// <summary>エラーのある項目が何番目のステップにあるか（0 = 基本情報）。</summary>
    public int StepOf(string key)
    {
        var f = Fields.FirstOrDefault(x => x.Key == key);
        if (f is null) return 1;
        return Sections.IndexOf(string.IsNullOrEmpty(f.Section) ? "その他" : f.Section) + 1;
    }

    public FieldInputModel Input(FieldDefinition f) => new(f, Values.GetValueOrDefault(f.Key), Policy.For(f), Errors.GetValueOrDefault(f.Key));
}
