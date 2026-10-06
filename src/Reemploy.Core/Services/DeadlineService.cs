using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>
/// 期限の自動設定。受付時に「期限ルール」に従って全工程の期限を一括で決める。
/// 最終の契約締結期限（定年退職日基準）に収まらない場合は、各工程の日数を比率で圧縮し Compressed を立てる。
/// </summary>
public sealed class DeadlineService(AppDbContext db)
{
    public static readonly DeadlineStage[] Order =
        [DeadlineStage.DeptReview, DeadlineStage.HrCheck, DeadlineStage.MemoConfirm, DeadlineStage.DocsIssue, DeadlineStage.Contract];

    public async Task<BusinessCalendar> CalendarAsync()
        => new(await db.Holidays.AsNoTracking().Select(h => h.Date).ToListAsync());

    /// <summary>期限案を計算する（保存はしない）。from 以降の工程だけを baseDate から組み直す。</summary>
    public static List<(DeadlineStage Stage, DateOnly Due, bool Compressed)> Plan(
        IReadOnlyList<DeadlineRule> rules, BusinessCalendar cal, DateOnly baseDate, DateOnly retirementDate,
        DeadlineStage from = DeadlineStage.DeptReview)
    {
        var ruleOf = rules.ToDictionary(r => r.Stage);
        var stages = Order.SkipWhile(s => s != from).ToList();

        // 最終期限（定年退職日基準のルール。無ければ定年退職日そのもの）
        var finalRule = ruleOf.GetValueOrDefault(DeadlineStage.Contract);
        DateOnly cap = retirementDate;
        if (finalRule is { Base: DeadlineBase.RetirementDate })
            cap = finalRule.BusinessDays ? cal.AddBusinessDays(retirementDate, finalRule.Days) : retirementDate.AddDays(finalRule.Days);
        cap = cal.PreviousBusinessDayIfHoliday(cap);

        var result = new List<(DeadlineStage, DateOnly, bool)>();
        var cursor = baseDate;
        var chain = new List<(DeadlineStage Stage, int Days, bool Business)>();
        foreach (var s in stages)
        {
            if (!ruleOf.TryGetValue(s, out var r)) continue;
            if (r.Base == DeadlineBase.RetirementDate) continue;   // 最終期限は cap として扱う
            chain.Add((s, Math.Max(1, r.Days), r.BusinessDays));
        }

        // まず通常どおり積み上げる
        var planned = new List<(DeadlineStage Stage, DateOnly Due)>();
        foreach (var c in chain)
        {
            cursor = c.Business ? cal.AddBusinessDays(cursor, c.Days) : cal.PreviousBusinessDayIfHoliday(cursor.AddDays(c.Days));
            planned.Add((c.Stage, cursor));
        }

        var overflow = planned.Count > 0 && planned[^1].Due > cap;
        if (!overflow)
        {
            result.AddRange(planned.Select(p => (p.Stage, p.Due, false)));
        }
        else
        {
            // 受付日から cap までの営業日を、各工程の日数の比で配分する（最低 1 営業日）
            var available = Math.Max(chain.Count, cal.BusinessDaysBetween(baseDate, cap));
            var total = chain.Sum(c => c.Days);
            var d = baseDate;
            var used = 0;
            for (var i = 0; i < chain.Count; i++)
            {
                var share = i == chain.Count - 1 ? available - used : Math.Max(1, (int)Math.Floor(chain[i].Days * (double)available / total));
                share = Math.Max(1, Math.Min(share, available - used - (chain.Count - 1 - i)));
                used += share;
                d = cal.AddBusinessDays(d, share);
                if (d > cap) d = cap;
                result.Add((chain[i].Stage, d, true));
            }
        }

        if (stages.Contains(DeadlineStage.Contract) && finalRule is not null)
        {
            var last = result.Count > 0 ? result[^1].Item2 : baseDate;
            var contractDue = finalRule.Base == DeadlineBase.RetirementDate ? cap
                : finalRule.BusinessDays ? cal.AddBusinessDays(last, finalRule.Days) : last.AddDays(finalRule.Days);
            if (contractDue < last) contractDue = last;
            result.Add((DeadlineStage.Contract, contractDue, overflow));
        }
        return result;
    }

    /// <summary>受付時に全期限を設定する。</summary>
    public async Task SetOnSubmissionAsync(ReemployApplication app, DateOnly submittedOn)
        => await ApplyAsync(app, submittedOn, DeadlineStage.DeptReview);

    /// <summary>再交渉などで、ある工程以降の期限を組み直す（既存の期限は上書きし、変更理由を残す）。</summary>
    public async Task ApplyAsync(ReemployApplication app, DateOnly baseDate, DeadlineStage from, string reason = "")
    {
        var rules = await db.DeadlineRules.AsNoTracking().ToListAsync();
        var cal = await CalendarAsync();
        var plan = Plan(rules, cal, baseDate, app.RetirementDate, from);
        var existing = await db.Deadlines.Where(d => d.ApplicationId == app.Id).ToListAsync();
        foreach (var (stage, due, compressed) in plan)
        {
            var d = existing.FirstOrDefault(x => x.Stage == stage);
            if (d is null)
            {
                db.Deadlines.Add(new Deadline
                {
                    ApplicationId = app.Id, Stage = stage, DueDate = due, OriginalDueDate = due,
                    AutoSet = true, Compressed = compressed,
                });
            }
            else
            {
                d.DueDate = due;
                d.AutoSet = true;
                d.Compressed = compressed;
                d.CompletedAt = null;
                d.RemindCount = 0;
                d.LastRemindedAt = null;
                d.ChangeReason = reason;
                d.ChangedById = db.Actor.ActorId;
            }
        }
    }

    public async Task CompleteAsync(int applicationId, DeadlineStage stage)
    {
        var d = await db.Deadlines.FirstOrDefaultAsync(x => x.ApplicationId == applicationId && x.Stage == stage);
        if (d is not null && d.CompletedAt is null) d.CompletedAt = db.Now;
    }

    /// <summary>手動で期限を変更する（理由必須）。</summary>
    public async Task ChangeAsync(int deadlineId, DateOnly newDue, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("期限を変更する理由を入力してください。");
        var d = await db.Deadlines.FirstAsync(x => x.Id == deadlineId);
        d.DueDate = newDue;
        d.AutoSet = false;
        d.ChangeReason = reason.Trim();
        d.ChangedById = db.Actor.ActorId;
    }

    /// <summary>状態から「いま進行中の工程」を返す。</summary>
    public static DeadlineStage? CurrentStage(AppStatus s) => s switch
    {
        AppStatus.DeptReview or AppStatus.DeptApproval => DeadlineStage.DeptReview,
        AppStatus.HrCheck or AppStatus.MemoPreparing or AppStatus.Renegotiating => DeadlineStage.HrCheck,
        AppStatus.MemoConfirming or AppStatus.MemoDisputed => DeadlineStage.MemoConfirm,
        AppStatus.MemoAgreed => DeadlineStage.DocsIssue,
        AppStatus.DocsIssued => DeadlineStage.Contract,
        _ => null,
    };
}
