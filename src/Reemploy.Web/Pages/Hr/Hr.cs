using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Hr;

/// <summary>人事ダッシュボード。</summary>
public class IndexModel : AppPageModel
{
    public int Open { get; set; }
    public int Overdue { get; set; }
    public int Soon { get; set; }
    public int ContractedThisMonth { get; set; }
    public int Disputes { get; set; }
    public int Unapplied { get; set; }
    public int MailQueued { get; set; }
    public int MailFailed { get; set; }
    public Dictionary<AppStatus, int> Pipeline { get; set; } = [];
    public List<(ReemployApplication App, Deadline? Due)> Todo { get; set; } = [];
    public List<(string Month, int Count, int Applied)> Retirements { get; set; } = [];
    public List<StatusHistory> Recent { get; set; } = [];
    public Dictionary<int, string> Names { get; set; } = [];
    public DateTime? LastAutomation { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var today = Db.Today;
        var apps = await Db.Applications.AsNoTracking().Include(a => a.Employee).Include(a => a.AssignedDepartment).Where(a => a.Status != AppStatus.Draft).ToListAsync();
        var deadlines = await Db.Deadlines.AsNoTracking().Where(d => d.CompletedAt == null).ToListAsync();
        Deadline? Cur(ReemployApplication a) => DeadlineService.CurrentStage(a.Status) is { } s ? deadlines.FirstOrDefault(d => d.ApplicationId == a.Id && d.Stage == s) : null;
        var open = apps.Where(a => !Workflow.IsClosed(a.Status) && a.Status != AppStatus.Contracted).ToList();
        Open = open.Count;
        Overdue = open.Count(a => Cur(a) is { } d && d.DueDate < today);
        Soon = open.Count(a => Cur(a) is { } d && d.DueDate >= today && d.DueDate <= today.AddDays(3));
        var monthStart = new DateTime(today.Year, today.Month, 1);
        ContractedThisMonth = apps.Count(a => a.Status == AppStatus.Contracted && a.CompletedAt >= monthStart);
        Disputes = apps.Count(a => a.Status is AppStatus.MemoDisputed or AppStatus.Renegotiating);
        Pipeline = Enum.GetValues<AppStatus>().Where(s => s != AppStatus.Draft).ToDictionary(s => s, s => apps.Count(a => a.Status == s));
        Todo = open.Where(a => a.HrOwnerId == Me.Id || (Cur(a) is { } d && d.DueDate <= today))
            .Select(a => (a, Cur(a))).OrderBy(x => x.Item2?.DueDate ?? DateOnly.MaxValue).Take(12).ToList();

        // 定年到達予定（今後 6 か月）と応募状況
        var until = today.AddMonths(6);
        var emps = await Db.Employees.AsNoTracking().Where(e => e.IsActive && e.RetirementDate >= today && e.RetirementDate <= until).Select(e => new { e.Id, e.RetirementDate }).ToListAsync();
        var applied = apps.Select(a => a.EmployeeId).ToHashSet();
        Unapplied = emps.Count(e => !applied.Contains(e.Id));
        for (var m = 0; m < 6; m++)
        {
            var d = new DateOnly(today.Year, today.Month, 1).AddMonths(m);
            var inMonth = emps.Where(e => e.RetirementDate.Year == d.Year && e.RetirementDate.Month == d.Month).ToList();
            Retirements.Add(($"{d:yyyy/MM}", inMonth.Count, inMonth.Count(e => applied.Contains(e.Id))));
        }
        Recent = await Db.StatusHistories.AsNoTracking().OrderByDescending(h => h.Id).Take(10).ToListAsync();
        var appIds = Recent.Select(r => r.ApplicationId).ToList();
        Names = await Db.Applications.Where(a => appIds.Contains(a.Id)).Include(a => a.Employee).ToDictionaryAsync(a => a.Id, a => $"{a.ApplicationNo} {a.Employee!.Name}");
        MailQueued = await Db.MailLogs.CountAsync(m => m.Status == MailStatus.Queued);
        MailFailed = await Db.MailLogs.CountAsync(m => m.Status == MailStatus.Failed);
        LastAutomation = await Db.AutomationRules.MaxAsync(r => r.LastRunAt);
    }
}

/// <summary>申請一覧（状態・期限・部署などで絞り込み、一括催促・CSV 出力）。</summary>
public class ApplicationsModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public int? Dept { get; set; }
    [BindProperty(SupportsGet = true)] public int? Owner { get; set; }
    [BindProperty(SupportsGet = true)] public string? Due { get; set; }
    [BindProperty(SupportsGet = true)] public string? Retire { get; set; }
    [BindProperty(SupportsGet = true)] public bool Closed { get; set; }
    [BindProperty(SupportsGet = true)] public string Sort { get; set; } = "due";

    public List<Row> Rows { get; set; } = [];
    public Dictionary<string, int> StatusCounts { get; set; } = [];
    public List<Department> Departments { get; set; } = [];
    public List<Account> HrAccounts { get; set; } = [];
    public List<MailTemplate> Templates { get; set; } = [];

    public sealed record Row(ReemployApplication App, Deadline? Due, DeadlineStage? Stage);

    private async Task<List<Row>> QueryAsync()
    {
        var today = Db.Today;
        var q = Db.Applications.AsNoTracking().Include(a => a.Employee!).ThenInclude(e => e.Department).Include(a => a.AssignedDepartment).Include(a => a.HrOwner)
            .Where(a => a.Status != AppStatus.Draft);
        if (!Closed && string.IsNullOrEmpty(Status)) q = q.Where(a => a.Status != AppStatus.Withdrawn && a.Status != AppStatus.Rejected);
        if (!string.IsNullOrWhiteSpace(Q))
        {
            var k = Q.Trim();
            q = q.Where(a => a.ApplicationNo.Contains(k) || a.Employee!.Name.Contains(k) || a.Employee.Kana.Contains(k) || a.Employee.EmployeeNo.Contains(k));
        }
        if (Dept is not null) q = q.Where(a => a.AssignedDepartmentId == Dept);
        if (Owner is not null) q = q.Where(a => a.HrOwnerId == Owner);
        if (!string.IsNullOrEmpty(Retire) && DateOnly.TryParse(Retire + "-01", out var rm)) q = q.Where(a => a.RetirementDate >= rm && a.RetirementDate < rm.AddMonths(1));
        var apps = await q.ToListAsync();
        var ids = apps.Select(a => a.Id).ToList();
        var deadlines = await Db.Deadlines.AsNoTracking().Where(d => ids.Contains(d.ApplicationId)).ToListAsync();
        var rows = apps.Select(a =>
        {
            var st = DeadlineService.CurrentStage(a.Status);
            return new Row(a, st is null ? null : deadlines.FirstOrDefault(d => d.ApplicationId == a.Id && d.Stage == st), st);
        }).ToList();

        StatusCounts = rows.GroupBy(r => r.App.Status.ToString()).ToDictionary(g => g.Key, g => g.Count());
        StatusCounts["all"] = rows.Count;
        if (!string.IsNullOrEmpty(Status)) rows = rows.Where(r => Status.Split(',').Contains(r.App.Status.ToString())).ToList();
        rows = Due switch
        {
            "over" => rows.Where(r => r.Due is { CompletedAt: null } d && d.DueDate < today).ToList(),
            "soon" => rows.Where(r => r.Due is { CompletedAt: null } d && d.DueDate >= today && d.DueDate <= today.AddDays(3)).ToList(),
            _ => rows,
        };
        return Sort switch
        {
            "no" => rows.OrderByDescending(r => r.App.ApplicationNo).ToList(),
            "retire" => rows.OrderBy(r => r.App.RetirementDate).ToList(),
            "updated" => rows.OrderByDescending(r => r.App.UpdatedAt).ToList(),
            "status" => rows.OrderBy(r => r.App.Status).ToList(),
            _ => rows.OrderBy(r => r.Due?.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.App.RetirementDate).ToList(),
        };
    }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Rows = await QueryAsync();
        Departments = await Db.Departments.AsNoTracking().Where(d => d.IsAccepting).OrderBy(d => d.SortOrder).ToListAsync();
        HrAccounts = await Db.Accounts.AsNoTracking().Where(a => a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin).OrderBy(a => a.DisplayName).ToListAsync();
        Templates = await Db.MailTemplates.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Code).ToListAsync();
    }

    /// <summary>CSV 出力（選択した行、なければ絞り込み結果すべて）。</summary>
    public async Task<IActionResult> OnPostExportAsync(bool sjis)
    {
        await LoadMeAsync();
        var ids = Request.Form["ids"].Select(v => int.TryParse(v, out var i) ? i : 0).Where(i => i > 0).ToList();
        if (ids.Count == 0) ids = (await QueryAsync()).Select(r => r.App.Id).ToList();
        var csv = await new IntegrationService(Db).ExportApplicationsAsync(Me, ids);
        return File(Csv.Encode(csv, sjis), "text/csv", $"再雇用申請一覧_{Db.Now:yyyyMMdd_HHmm}.csv");
    }

    public async Task<IActionResult> OnPostRemindAsync(string template, RecipientKind recipient)
    {
        await LoadMeAsync();
        var ids = Request.Form["ids"].Select(v => int.TryParse(v, out var i) ? i : 0).Where(i => i > 0).ToList();
        if (ids.Count == 0) { FlashError = "催促する申請を一覧で選択してください。"; return Redirect(Request.Headers.Referer.ToString() is { Length: > 0 } r ? r : "/Hr/Applications"); }
        var n = await new AutomationRunner(Db).SendManualAsync(ids, template, recipient);
        Flash = $"{ids.Count} 件の申請について、既定文のメール {n} 通を送信待ちに登録しました。";
        var back = Request.Headers.Referer.ToString();
        return Redirect(Url.IsLocalUrl(back) || back.StartsWith(Request.Scheme + "://" + Request.Host) ? back : "/Hr/Applications");
    }

    public string Link(object changes)
    {
        var dict = new Dictionary<string, string?> { ["q"] = Q, ["status"] = Status, ["dept"] = Dept?.ToString(), ["owner"] = Owner?.ToString(), ["due"] = Due, ["retire"] = Retire, ["closed"] = Closed ? "true" : null, ["sort"] = Sort };
        foreach (var p in changes.GetType().GetProperties()) dict[p.Name.ToLowerInvariant()] = p.GetValue(changes)?.ToString();
        var sb = new StringBuilder("/Hr/Applications?");
        foreach (var kv in dict.Where(kv => !string.IsNullOrEmpty(kv.Value))) sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value!)).Append('&');
        return sb.ToString().TrimEnd('&', '?');
    }
}
