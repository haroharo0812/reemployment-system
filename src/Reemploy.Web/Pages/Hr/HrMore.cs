using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Hr;

/// <summary>社員マスタ・定年到達予定者・応募案内（招待）。</summary>
public class EmployeesModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Filter { get; set; } = "upcoming";
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<Row> Rows { get; set; } = [];
    public List<IntegrationRun> Runs { get; set; } = [];
    [TempData] public string? InviteLinks { get; set; }

    public sealed record Row(Employee Emp, Account? Account, ReemployApplication? App);

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var today = Db.Today;
        var q = Db.Employees.AsNoTracking().Include(e => e.Department).Include(e => e.Location).Where(e => e.IsActive);
        if (!string.IsNullOrWhiteSpace(Q)) q = q.Where(e => e.Name.Contains(Q) || e.EmployeeNo.Contains(Q) || e.Kana.Contains(Q));
        if (Filter is "upcoming" or "unapplied") q = q.Where(e => e.RetirementDate >= today && e.RetirementDate <= today.AddMonths(12));
        var emps = await q.OrderBy(e => e.RetirementDate).Take(500).ToListAsync();
        var ids = emps.Select(e => e.Id).ToList();
        var accounts = await Db.Accounts.AsNoTracking().Where(a => a.EmployeeId != null && ids.Contains(a.EmployeeId.Value)).ToListAsync();
        var apps = await Db.Applications.AsNoTracking().Where(a => ids.Contains(a.EmployeeId)).ToListAsync();
        Rows = emps.Select(e => new Row(e, accounts.FirstOrDefault(a => a.EmployeeId == e.Id), apps.FirstOrDefault(a => a.EmployeeId == e.Id))).ToList();
        if (Filter == "unapplied") Rows = Rows.Where(r => r.App is null || r.App.Status == AppStatus.Draft).ToList();
        Runs = await Db.IntegrationRuns.AsNoTracking().Where(r => r.Kind == "社員マスタ取込").OrderByDescending(r => r.Id).Take(5).ToListAsync();
    }

    public async Task<IActionResult> OnPostImportAsync(IFormFile? file, int inviteDays)
    {
        await LoadMeAsync();
        if (file is null || file.Length == 0) { FlashError = "CSV ファイルを選択してください。"; return RedirectToPage(); }
        if (file.Length > 10 * 1024 * 1024) { FlashError = "ファイルは 10 MB 以内にしてください。"; return RedirectToPage(); }
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var r = await new IntegrationService(Db).ImportEmployeesAsync(ms.ToArray(), Math.Clamp(inviteDays, 0, 730), Me.Id);
        Flash = $"取込完了: 新規 {r.Inserted} 件・更新 {r.Updated} 件・応募アカウント作成 {r.AccountsCreated} 件（案内メールを送信待ちに登録）" + (r.Errors.Count > 0 ? $"　注意 {r.Errors.Count} 件" : "");
        if (r.Errors.Count > 0) FlashError = string.Join(" / ", r.Errors.Take(10));
        if (r.Invitations.Count > 0) InviteLinks = string.Join("\n", r.Invitations.Select(i => $"{i.EmployeeNo} {i.Name}: {i.InviteUrl}"));
        return RedirectToPage(new { filter = "upcoming" });
    }

    public async Task<IActionResult> OnPostInviteAsync(int employeeId)
    {
        await LoadMeAsync();
        var e = await Db.Employees.FirstAsync(x => x.Id == employeeId);
        var (account, url) = await new IntegrationService(Db).CreateApplicantAccountAsync(e);
        await new Notifier(Db).MailAsync("INVITE", account, null, "手動", new Dictionary<string, string> { ["氏名"] = e.Name, ["定年日"] = Labels.Date(e.RetirementDate), ["URL"] = url });
        await Db.SaveChangesAsync();
        Flash = $"{e.Name} さんの招待リンクを発行し、案内メールを送信待ちに登録しました（有効期限 14 日）。";
        InviteLinks = $"{e.EmployeeNo} {e.Name}: {url}";
        return RedirectToPage(new { filter = Filter, q = Q });
    }

    public async Task<IActionResult> OnPostAnnounceAsync(int days)
    {
        await LoadMeAsync();
        var n = await new AutomationRunner(Db).InviteUnappliedAsync(Math.Clamp(days, 1, 730));
        Flash = $"定年まで {days} 日以内で未応募の {n} 名に、応募の案内メールを送信待ちに登録しました。";
        return RedirectToPage(new { filter = "unapplied" });
    }

    public IActionResult OnGetTemplate()
    {
        var csv = Csv.Write([IntegrationService.EmployeeColumns, ["10099999", "見本 太郎", "ミホン タロウ", "1966-11-20", "1990-04-01", "E400", "TKY2", "mihon@example.co.jp", "M1", "課長", "480000"]]);
        return File(Csv.Encode(csv, false), "text/csv", "社員マスタ取込_ひな形.csv");
    }
}

/// <summary>通知・催促・自動化（ルールの状況・今すぐ実行・送信履歴・Webhook 配信状況）。</summary>
public class AutomationModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string? Mail { get; set; }
    public List<AutomationRule> Rules { get; set; } = [];
    public List<MailTemplate> Templates { get; set; } = [];
    public List<MailLog> Mails { get; set; } = [];
    public List<WebhookDelivery> Deliveries { get; set; } = [];
    [TempData] public string? RunLog { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Rules = await Db.AutomationRules.OrderBy(r => r.SortOrder).ToListAsync();
        Templates = await Db.MailTemplates.AsNoTracking().OrderBy(t => t.Code).ToListAsync();
        var q = Db.MailLogs.AsNoTracking().AsQueryable();
        if (Enum.TryParse<MailStatus>(Mail, out var ms)) q = q.Where(m => m.Status == ms);
        Mails = await q.OrderByDescending(m => m.Id).Take(100).ToListAsync();
        Deliveries = await Db.WebhookDeliveries.AsNoTracking().Include(d => d.Endpoint).OrderByDescending(d => d.Id).Take(30).ToListAsync();
    }

    public async Task<IActionResult> OnPostRunAsync()
    {
        await LoadMeAsync();
        var r = await new AutomationRunner(Db).RunAsync();
        Flash = $"自動催促を実行しました: 期限前の催促 {r.Reminders} 件・期限超過のエスカレーション {r.Escalations} 件（再送間隔内のため見送り {r.Skipped} 件）。";
        RunLog = string.Join("\n", r.Log);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRuleAsync(int id, bool enabled, int days, int interval, string template, RecipientKind recipient)
    {
        await LoadMeAsync();
        if (Me.Role != AccountRole.HrAdmin) { FlashError = "ルールを変更できるのは人事管理者です。"; return RedirectToPage(); }
        var r = await Db.AutomationRules.FirstAsync(x => x.Id == id);
        r.IsEnabled = enabled;
        r.Days = Math.Clamp(days, 0, 60);
        r.IntervalDays = Math.Clamp(interval, 1, 30);
        r.TemplateCode = template;
        r.Recipient = recipient;
        await Db.SaveChangesAsync();
        Flash = $"「{r.Name}」を更新しました。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRetryAsync()
    {
        await LoadMeAsync();
        var n = await Db.MailLogs.Where(m => m.Status == MailStatus.Failed).ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MailStatus.Queued).SetProperty(m => m.Error, ""));
        Flash = $"送信に失敗したメール {n} 通を再送の対象にしました。";
        return RedirectToPage();
    }
}

/// <summary>集計・報告（高年齢者雇用状況等報告の基礎数値、手続の所要日数など）。</summary>
public class ReportsModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int Year { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public int Reached { get; set; }
    public int Continued { get; set; }
    public int NotWished { get; set; }
    public int Rejected { get; set; }
    public int InProgress { get; set; }
    public List<(string Label, int Count)> AgeBands { get; set; } = [];
    public List<(string Label, int Count)> Styles { get; set; } = [];
    public List<(string Dept, int Count)> ByDept { get; set; } = [];
    public double AvgLeadDays { get; set; }
    public double AvgRatio { get; set; }
    public int Disputes { get; set; }
    public int Renegotiations { get; set; }
    public int Total { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var today = Db.Today;
        if (Year == 0) Year = today.Month >= 6 ? today.Year : today.Year - 1;
        // 報告基準日（6 月 1 日）時点で、過去 1 年間に定年に到達した人
        To = new DateOnly(Year, 5, 31);
        From = new DateOnly(Year - 1, 6, 1);
        var emps = await Db.Employees.AsNoTracking().Where(e => e.RetirementDate >= From && e.RetirementDate <= To).Select(e => e.Id).ToListAsync();
        var apps = await Db.Applications.AsNoTracking().Where(a => emps.Contains(a.EmployeeId)).ToListAsync();
        Reached = emps.Count;
        Continued = apps.Count(a => a.Status is AppStatus.Contracted or AppStatus.Renegotiating);
        Rejected = apps.Count(a => a.Status == AppStatus.Rejected);
        NotWished = apps.Count(a => a.Status == AppStatus.Withdrawn) + emps.Count(id => apps.All(a => a.EmployeeId != id || a.Status == AppStatus.Draft));
        InProgress = Reached - Continued - Rejected - NotWished;

        var contracted = await Db.Applications.AsNoTracking().Include(a => a.Employee).Where(a => a.Status == AppStatus.Contracted || a.Status == AppStatus.Renegotiating).ToListAsync();
        var conds = await Db.Conditions.AsNoTracking().Include(c => c.WageItems).Include(c => c.Department).Where(c => c.Status == ConditionStatus.Agreed).ToListAsync();
        AgeBands =
        [
            ("60〜64 歳", contracted.Count(a => AgeRules.AgeOn(a.Employee!.BirthDate, today) is >= 60 and <= 64)),
            ("65〜69 歳", contracted.Count(a => AgeRules.AgeOn(a.Employee!.BirthDate, today) is >= 65 and <= 69)),
            ("70 歳以上", contracted.Count(a => AgeRules.AgeOn(a.Employee!.BirthDate, today) >= 70)),
        ];
        var latest = conds.GroupBy(c => c.ApplicationId).Select(g => g.OrderByDescending(c => c.Version).First()).Where(c => contracted.Any(a => a.Id == c.ApplicationId)).ToList();
        Styles = Enum.GetValues<WorkStyle>().Select(w => (Labels.Of(w), latest.Count(c => c.WorkStyle == w))).ToList();
        ByDept = latest.GroupBy(c => c.Department?.Name ?? "（未設定）").Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
        var leads = contracted.Where(a => a.SubmittedAt is not null && a.CompletedAt is not null).Select(a => (a.CompletedAt!.Value - a.SubmittedAt!.Value).TotalDays).ToList();
        AvgLeadDays = leads.Count == 0 ? 0 : leads.Average();
        var ratios = latest.Select(c => (c, e: contracted.First(a => a.Id == c.ApplicationId).Employee!)).Where(x => x.e.MonthlySalary > 0)
            .Select(x => (double)(ComplianceEngine.MonthlyEquivalent(x.c) / x.e.MonthlySalary * 100)).ToList();
        AvgRatio = ratios.Count == 0 ? 0 : ratios.Average();
        Total = await Db.Applications.CountAsync(a => a.Status != AppStatus.Draft);
        Disputes = await Db.Memoranda.CountAsync(m => m.Status == MemoStatus.Disputed || (m.Status == MemoStatus.Superseded && m.Clauses.Any(c => c.Confirmed == false)));
        Renegotiations = await Db.Renegotiations.CountAsync();
    }

    public async Task<IActionResult> OnGetCsvAsync(int year)
    {
        Year = year;
        await OnGetAsync();
        var rows = new List<List<string?>>
        {
            new() { "区分", "人数", "備考" },
            new() { "定年到達者", Reached.ToString(), $"{From:yyyy/MM/dd}〜{To:yyyy/MM/dd} に定年退職日を迎えた人" },
            new() { "うち継続雇用者", Continued.ToString(), "契約締結済（再交渉中を含む）" },
            new() { "うち継続雇用を希望しなかった者", NotWished.ToString(), "取下げ・未応募" },
            new() { "うち継続雇用されなかった者（見送り）", Rejected.ToString(), "就業規則の解雇・退職事由に該当" },
            new() { "うち手続中", InProgress.ToString(), "" },
        };
        foreach (var (l, c) in AgeBands) rows.Add(["継続雇用者（年齢別・現在）" + l, c.ToString(), ""]);
        return File(Csv.Encode(Csv.Write(rows), true), "text/csv", $"高年齢者雇用状況_基礎数値_{Year}.csv");
    }
}
