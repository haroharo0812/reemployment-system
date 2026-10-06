using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.My;

/// <summary>再雇用確認ページ（応募者本人）。</summary>
public class IndexModel : AppPageModel
{
    public ReemployApplication? App { get; set; }
    public Employee Emp { get; set; } = null!;
    public List<Deadline> Deadlines { get; set; } = [];
    public List<IssuedDocument> Docs { get; set; } = [];
    public ConditionSet? Agreed { get; set; }
    public Memorandum? Memo { get; set; }
    public List<StatusHistory> History { get; set; } = [];
    public List<(GenericPage Page, int Filled, int Total, bool Required)> Pages { get; set; } = [];
    public List<(FieldDefinition F, string? V, EffectiveAccess A)> Answers { get; set; } = [];
    public List<Renegotiation> Renegotiations { get; set; } = [];
    public int ChatThreadId { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Emp = await Db.Employees.Include(e => e.Department).FirstAsync(e => e.Id == Me.EmployeeId);
        App = await Db.Applications.Include(a => a.AssignedDepartment).Include(a => a.FirstPost).FirstOrDefaultAsync(a => a.ApplicantAccountId == Me.Id);
        if (App is null) return;
        Deadlines = await Db.Deadlines.Where(d => d.ApplicationId == App.Id).OrderBy(d => d.Stage).ToListAsync();
        Docs = await Db.Documents.Where(d => d.ApplicationId == App.Id).OrderByDescending(d => d.Status == DocStatus.Issued).ThenBy(d => d.DocType).ThenByDescending(d => d.IssuedAt).ToListAsync();
        var wf = new Workflow(Db);
        Agreed = await wf.AgreedConditionAsync(App.Id);
        Memo = await wf.CurrentMemoAsync(App.Id);
        History = await Db.StatusHistories.Where(h => h.ApplicationId == App.Id).OrderByDescending(h => h.Id).ToListAsync();
        Renegotiations = await Db.Renegotiations.Where(r => r.ApplicationId == App.Id).OrderByDescending(r => r.Id).ToListAsync();
        ChatThreadId = (await new ChatService(Db).ThreadsForAsync(Me.Id, App.Id)).Select(t => t.Thread.Id).FirstOrDefault();

        var policy = await FieldPolicy.ForAsync(Db, Me);
        var values = await Db.FieldValues.Where(v => v.ApplicationId == App.Id).ToListAsync();
        var fields = await Db.Fields.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.SortOrder).ToListAsync();
        Answers = fields.Where(f => f.Page == FormPage.Application).Select(f => (f, values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value, policy.For(f)))
            .Where(x => x.Item3.Visible).ToList();
        foreach (var p in await Db.GenericPages.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync())
        {
            if (!policy.PageVisible(p) || App.Status < p.ShowFromStatus || Workflow.IsClosed(App.Status)) continue;
            var pf = fields.Where(f => f.GenericPageId == p.Id && policy.For(f).Visible).ToList();
            if (pf.Count == 0) continue;
            var filled = pf.Count(f => !string.IsNullOrWhiteSpace(values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value));
            Pages.Add((p, filled, pf.Count, pf.Any(f => f.Required && policy.For(f).CanEdit)));
        }
    }

    public async Task<IActionResult> OnPostReceiptAsync(int docId)
    {
        await LoadMeAsync();
        return await Run(() => new Workflow(Db).ConfirmReceiptAsync(docId, Me), "受領を確認しました。", () => RedirectToPage());
    }

    public async Task<IActionResult> OnPostRenegotiateAsync(string category, string reason)
    {
        await LoadMeAsync();
        var app = await Db.Applications.FirstAsync(a => a.ApplicantAccountId == Me.Id);
        return await Run(() => new Workflow(Db).OpenRenegotiationAsync(app.Id, Me, category, reason), "条件変更の申出を受け付けました。人事部からチャットでご連絡します。", () => RedirectToPage());
    }

    public async Task<IActionResult> OnPostWithdrawAsync(string reason)
    {
        await LoadMeAsync();
        var app = await Db.Applications.FirstAsync(a => a.ApplicantAccountId == Me.Id);
        return await Run(() => new Workflow(Db).WithdrawAsync(app.Id, Me, reason), "応募を取り下げました。", () => RedirectToPage());
    }
}
