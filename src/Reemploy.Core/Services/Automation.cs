using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

public sealed record AutomationRunResult(int Reminders, int Escalations, int Skipped, List<string> Log);

/// <summary>
/// 人事向けの自動機能。期限前の催促・期限超過のエスカレーションを既定文メール＋画面内通知で送る。
/// 同じ相手への再送はルールの IntervalDays 以上あける（送りすぎ防止）。
/// </summary>
public sealed class AutomationRunner(AppDbContext db)
{
    private readonly Notifier _notify = new(db);

    public async Task<AutomationRunResult> RunAsync(CancellationToken ct = default)
    {
        var log = new List<string>();
        int reminders = 0, escalations = 0, skipped = 0;
        var today = db.Today;
        var rules = await db.AutomationRules.Where(r => r.IsEnabled && r.Kind != AutomationKind.StatusNotify).OrderBy(r => r.SortOrder).ToListAsync(ct);
        var open = await db.Deadlines.Include(d => d.Application!).ThenInclude(a => a.Employee)
            .Where(d => d.CompletedAt == null && d.Application!.Status != AppStatus.Draft && d.Application.Status != AppStatus.Rejected
                        && d.Application.Status != AppStatus.Withdrawn && d.Application.Status != AppStatus.Contracted)
            .ToListAsync(ct);

        foreach (var d in open)
        {
            var app = d.Application!;
            // いま進行中の工程の期限だけを催促する（先の工程は対象外）
            if (DeadlineService.CurrentStage(app.Status) != d.Stage) continue;
            var daysLeft = d.DueDate.DayNumber - today.DayNumber;
            foreach (var r in rules.Where(r => r.Stage is null || r.Stage == d.Stage))
            {
                var hit = r.Kind == AutomationKind.DeadlineReminder ? daysLeft >= 0 && daysLeft <= r.Days : -daysLeft >= r.Days && daysLeft < 0;
                if (!hit) continue;
                if (d.LastRemindedAt is { } last && (db.Now - last).TotalDays < r.IntervalDays) { skipped++; continue; }
                var targets = await RecipientsAsync(app, d.Stage, r.Recipient);
                var extra = new Dictionary<string, string>
                {
                    ["期限名"] = Labels.Of(d.Stage),
                    ["期限"] = Labels.Date(d.DueDate),
                    ["残日数"] = Math.Max(0, daysLeft).ToString(),
                    ["超過日数"] = Math.Max(0, -daysLeft).ToString(),
                };
                foreach (var t in targets)
                {
                    await _notify.MailAsync(r.TemplateCode, t, app, "自動", extra);
                    _notify.Notify([t.Id], r.Kind == AutomationKind.DeadlineReminder ? $"期限が近づいています（{Labels.Of(d.Stage)}）" : $"期限を過ぎています（{Labels.Of(d.Stage)}）",
                        $"{app.ApplicationNo} {app.Employee!.Name} さん: 期限 {Labels.Date(d.DueDate)}", LinkFor(t, app));
                }
                d.LastRemindedAt = db.Now;
                d.RemindCount++;
                if (r.Kind == AutomationKind.DeadlineReminder) reminders++; else escalations++;
                log.Add($"{app.ApplicationNo} {Labels.Of(d.Stage)}（期限 {d.DueDate:MM/dd}）→ {r.Name}: {string.Join("、", targets.Select(t => t.DisplayName))}");
                break;   // 1 つの期限には 1 回の実行で 1 ルールだけ適用する
            }
        }
        foreach (var r in rules) r.LastRunAt = db.Now;
        await db.SaveChangesAsync(ct);
        return new AutomationRunResult(reminders, escalations, skipped, log);
    }

    public static string LinkFor(Account a, ReemployApplication app) => a.Role switch
    {
        AccountRole.Applicant => "/My",
        AccountRole.Dept => $"/Dept/Review/{app.Id}",
        _ => $"/Hr/Application/{app.Id}",
    };

    /// <summary>工程の担当者（部署審査→受入部署、本人確認・受領→応募者、それ以外→人事担当）。</summary>
    public async Task<List<Account>> RecipientsAsync(ReemployApplication app, DeadlineStage stage, RecipientKind kind)
    {
        switch (kind)
        {
            case RecipientKind.Applicant:
                return await db.Accounts.Where(a => a.Id == app.ApplicantAccountId).ToListAsync();
            case RecipientKind.Hr:
                return await HrAsync(app);
            case RecipientKind.DeptApprover:
                return await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == app.AssignedDepartmentId && a.IsDeptApprover).ToListAsync();
            default:
                return stage switch
                {
                    DeadlineStage.DeptReview => app.Status == AppStatus.DeptApproval
                        ? await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == app.AssignedDepartmentId && a.IsDeptApprover).ToListAsync()
                        : await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == app.AssignedDepartmentId).ToListAsync(),
                    DeadlineStage.MemoConfirm or DeadlineStage.Contract => await db.Accounts.Where(a => a.Id == app.ApplicantAccountId).ToListAsync(),
                    _ => await HrAsync(app),
                };
        }
    }

    private async Task<List<Account>> HrAsync(ReemployApplication app)
        => app.HrOwnerId is { } id
            ? await db.Accounts.Where(a => a.Id == id).ToListAsync()
            : await db.Accounts.Where(a => a.IsActive && (a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin)).ToListAsync();

    /// <summary>一覧から選んだ申請へ、既定文の催促を手動で送る。</summary>
    public async Task<int> SendManualAsync(IEnumerable<int> applicationIds, string templateCode, RecipientKind kind)
    {
        var n = 0;
        foreach (var id in applicationIds.Distinct())
        {
            var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == id);
            var stage = DeadlineService.CurrentStage(app.Status);
            var d = stage is null ? null : await db.Deadlines.FirstOrDefaultAsync(x => x.ApplicationId == id && x.Stage == stage);
            var extra = new Dictionary<string, string>();
            if (d is not null)
            {
                var left = d.DueDate.DayNumber - db.Today.DayNumber;
                extra["期限名"] = Labels.Of(d.Stage);
                extra["期限"] = Labels.Date(d.DueDate);
                extra["残日数"] = Math.Max(0, left).ToString();
                extra["超過日数"] = Math.Max(0, -left).ToString();
                d.LastRemindedAt = db.Now;
                d.RemindCount++;
            }
            foreach (var t in await RecipientsAsync(app, stage ?? DeadlineStage.HrCheck, kind))
            {
                if (await _notify.MailAsync(templateCode, t, app, "手動", extra) is not null) n++;
                _notify.Notify([t.Id], "人事部からのご連絡", $"{app.ApplicationNo} についてご確認をお願いします。", LinkFor(t, app));
            }
        }
        await db.SaveChangesAsync();
        return n;
    }

    /// <summary>定年到達予定で未応募の社員に、応募の案内（招待）を送る。</summary>
    public async Task<int> InviteUnappliedAsync(int withinDays)
    {
        var limit = db.Today.AddDays(withinDays);
        var accounts = await db.Accounts.Include(a => a.Employee)
            .Where(a => a.Role == AccountRole.Applicant && a.IsActive && a.Employee!.RetirementDate >= db.Today && a.Employee.RetirementDate <= limit
                        && !db.Applications.Any(x => x.ApplicantAccountId == a.Id && x.Status != AppStatus.Draft))
            .ToListAsync();
        foreach (var a in accounts)
            await _notify.MailAsync("APPLY_INVITATION", a, null, "手動", new Dictionary<string, string>
            {
                ["氏名"] = a.Employee!.Name, ["定年日"] = Labels.Date(a.Employee.RetirementDate), ["URL"] = (await PolicySettings.LoadAsync(db)).BaseUrl + "/Apply",
            });
        await db.SaveChangesAsync();
        return accounts.Count;
    }
}
