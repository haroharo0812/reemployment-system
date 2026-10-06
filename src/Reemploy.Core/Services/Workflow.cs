using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>利用者に見せてよい業務エラー（入力不足・状態不整合・権限なし）。</summary>
public sealed class WorkflowException(string message) : Exception(message);

public sealed class ReviewInput
{
    public ReviewDecision? Decision { get; set; }
    public int? ScoreSkill { get; set; }
    public int? ScoreMotivation { get; set; }
    public int? ScoreFit { get; set; }
    public string Comment { get; set; } = "";
    public string DeclineReason { get; set; } = "";
}

/// <summary>
/// 再雇用ワークフロー。状態遷移・期限・通知・履歴をここに集約し、画面からは必ずこのクラスを通して状態を変える。
/// </summary>
public sealed class Workflow(AppDbContext db)
{
    private readonly Notifier _notify = new(db);
    private readonly DeadlineService _deadlines = new(db);

    /// <summary>許される遷移（from → to の一覧）。</summary>
    public static readonly IReadOnlyDictionary<AppStatus, AppStatus[]> Transitions = new Dictionary<AppStatus, AppStatus[]>
    {
        [AppStatus.Draft] = [AppStatus.DeptReview, AppStatus.Withdrawn],
        [AppStatus.DeptReview] = [AppStatus.DeptApproval, AppStatus.HrCheck, AppStatus.Withdrawn, AppStatus.Rejected],
        [AppStatus.DeptApproval] = [AppStatus.HrCheck, AppStatus.DeptReview, AppStatus.Withdrawn],
        [AppStatus.HrCheck] = [AppStatus.MemoPreparing, AppStatus.DeptReview, AppStatus.Rejected, AppStatus.Withdrawn],
        [AppStatus.MemoPreparing] = [AppStatus.MemoConfirming, AppStatus.HrCheck, AppStatus.Withdrawn],
        [AppStatus.MemoConfirming] = [AppStatus.MemoAgreed, AppStatus.MemoDisputed, AppStatus.MemoPreparing, AppStatus.Withdrawn],
        [AppStatus.MemoDisputed] = [AppStatus.MemoPreparing, AppStatus.HrCheck, AppStatus.Withdrawn],
        [AppStatus.MemoAgreed] = [AppStatus.DocsIssued, AppStatus.Renegotiating, AppStatus.Withdrawn],
        [AppStatus.DocsIssued] = [AppStatus.Contracted, AppStatus.Renegotiating, AppStatus.Withdrawn],
        [AppStatus.Contracted] = [AppStatus.Renegotiating],
        [AppStatus.Renegotiating] = [AppStatus.HrCheck, AppStatus.MemoAgreed, AppStatus.DocsIssued, AppStatus.Contracted],
        [AppStatus.Rejected] = [],
        [AppStatus.Withdrawn] = [],
    };

    public static bool IsClosed(AppStatus s) => s is AppStatus.Rejected or AppStatus.Withdrawn;
    public static bool IsHr(Account a) => a.Role is AccountRole.Hr or AccountRole.HrAdmin;

    // ───────────────────────── 応募者 ─────────────────────────

    /// <summary>応募者の申請を取得（無ければ下書きを作る）。取下げ・見送り後の再申請はできない。</summary>
    public async Task<ReemployApplication> GetOrCreateDraftAsync(Account applicant)
    {
        if (applicant.Role != AccountRole.Applicant || applicant.EmployeeId is null) throw new WorkflowException("応募者アカウントではありません。");
        var app = await db.Applications.Include(a => a.FieldValues).FirstOrDefaultAsync(a => a.ApplicantAccountId == applicant.Id);
        if (app is not null) return app;
        var emp = await db.Employees.FirstAsync(e => e.Id == applicant.EmployeeId);
        var p = await PolicySettings.LoadAsync(db);
        var openFrom = emp.RetirementDate.AddDays(-p.Int("Reemploy.ApplyOpenDaysBefore"));
        if (db.Today < openFrom) throw new WorkflowException($"応募の受付は {Labels.Date(openFrom)} からです。");
        app = new ReemployApplication
        {
            // 下書きには仮番号（一意制約のため）を振り、提出時に正式な申請番号に置き換える
            ApplicationNo = "D" + Guid.NewGuid().ToString("N")[..19],
            EmployeeId = emp.Id,
            ApplicantAccountId = applicant.Id,
            Status = AppStatus.Draft,
            RetirementDate = emp.RetirementDate,
            PlannedStartDate = emp.RetirementDate.AddDays(1),
            CreatedAt = db.Now,
            UpdatedAt = db.Now,
        };
        db.Applications.Add(app);
        await db.SaveChangesAsync();
        return app;
    }

    /// <summary>
    /// 項目の値を保存する。編集権限のある項目だけを書き込み、権限のない項目が送られてきても無視する。
    /// validate=true なら入力チェックを行い、エラーがあれば保存しない。
    /// </summary>
    public async Task<Dictionary<string, string>> SaveFieldsAsync(int applicationId, Account actor, IReadOnlyDictionary<string, string?> input,
        FormPage page, int? genericPageId = null, bool validate = false)
    {
        var app = await db.Applications.Include(a => a.FieldValues).FirstAsync(a => a.Id == applicationId);
        if (actor.Role == AccountRole.Applicant && app.ApplicantAccountId != actor.Id) throw new WorkflowException("この申請は編集できません。");
        if (page == FormPage.Application && app.Status != AppStatus.Draft && actor.Role == AccountRole.Applicant)
            throw new WorkflowException("提出後の申請内容は変更できません。変更が必要な場合はチャットで人事にご連絡ください。");
        if (IsClosed(app.Status)) throw new WorkflowException("終了した申請は編集できません。");

        var policy = await FieldPolicy.ForAsync(db, actor);
        var fields = await db.Fields.Where(f => f.IsActive && f.Page == page && f.GenericPageId == genericPageId).ToListAsync();
        var editable = fields.Where(f => policy.For(f).CanEdit && input.ContainsKey(f.Key)).ToList();
        if (validate)
        {
            var errors = FormValidator.ValidateAll(editable, input);
            if (errors.Count > 0) return errors;
        }
        foreach (var f in editable)
        {
            var v = (input[f.Key] ?? "").Trim();
            if (f.MaxLength is { } max && v.Length > max * 2) v = v[..(max * 2)];   // 自動保存でも極端な長さは切る
            var existing = app.FieldValues.FirstOrDefault(x => x.FieldDefinitionId == f.Id);
            if (existing is null)
            {
                if (v.Length == 0) continue;
                app.FieldValues.Add(new FieldValue { FieldDefinitionId = f.Id, Value = v, UpdatedAt = db.Now, UpdatedById = actor.Id });
            }
            else if (existing.Value != v)
            {
                existing.Value = v;
                existing.UpdatedAt = db.Now;
                existing.UpdatedById = actor.Id;
            }
        }
        app.UpdatedAt = db.Now;
        await db.SaveChangesAsync();
        return [];
    }

    /// <summary>希望ポスト・電子交付の希望（固定項目）を保存する。</summary>
    public async Task SaveApplicantChoicesAsync(int applicationId, Account applicant, int? firstPostId, int? secondPostId, bool electronic)
    {
        var app = await db.Applications.FirstAsync(a => a.Id == applicationId && a.ApplicantAccountId == applicant.Id);
        if (app.Status != AppStatus.Draft) throw new WorkflowException("提出後は変更できません。");
        if (firstPostId is not null && firstPostId == secondPostId) secondPostId = null;
        app.FirstPostId = firstPostId;
        app.SecondPostId = secondPostId;
        if (electronic != app.ElectronicDeliveryConsent)
        {
            app.ElectronicDeliveryConsent = electronic;
            app.ElectronicDeliveryConsentAt = electronic ? db.Now : null;
        }
        app.UpdatedAt = db.Now;
        await db.SaveChangesAsync();
    }

    /// <summary>提出前の最終チェック（必須項目・希望ポスト）。エラー一覧を返す。</summary>
    public async Task<Dictionary<string, string>> ValidateForSubmitAsync(int applicationId, Account applicant)
    {
        var app = await db.Applications.Include(a => a.FieldValues).FirstAsync(a => a.Id == applicationId);
        var policy = await FieldPolicy.ForAsync(db, applicant);
        var fields = await db.Fields.Where(f => f.IsActive && f.Page == FormPage.Application).ToListAsync();
        var visible = fields.Where(f => policy.For(f).CanEdit).ToList();
        var values = visible.ToDictionary(f => f.Key, f => (string?)app.FieldValues.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value);
        var errors = FormValidator.ValidateAll(visible, values);
        if (app.FirstPostId is { } fp && !await db.Posts.AnyAsync(p => p.Id == fp && p.IsOpen))
            errors["first_post"] = "第 1 希望の受入ポストは募集を終了しました。選び直してください。";
        return errors;
    }

    public async Task<ReemployApplication> SubmitAsync(int applicationId, Account applicant)
    {
        var errors = await ValidateForSubmitAsync(applicationId, applicant);
        if (errors.Count > 0) throw new WorkflowException("入力内容に不足があります: " + string.Join(" / ", errors.Values));
        var app = await db.Applications.Include(a => a.Employee).Include(a => a.FirstPost).FirstAsync(a => a.Id == applicationId);
        if (app.ApplicantAccountId != applicant.Id) throw new WorkflowException("この申請は提出できません。");
        Ensure(app, AppStatus.DeptReview);

        app.ApplicationNo = await Numbering.ApplicationNoAsync(db, db.Today);
        app.SubmittedAt = db.Now;
        app.AssignedDepartmentId = app.FirstPost?.DepartmentId ?? app.Employee!.DepartmentId;
        app.HrOwnerId = await PickHrOwnerAsync();
        Move(app, AppStatus.DeptReview, applicant, "応募を受け付けました。");
        await db.SaveChangesAsync();

        await _deadlines.SetOnSubmissionAsync(app, db.Today);
        db.DeptReviews.Add(new DeptReview { ApplicationId = app.Id, DepartmentId = app.AssignedDepartmentId!.Value, Round = 1, Status = ReviewStatus.Draft, CreatedAt = db.Now });
        await CreateInitialConditionAsync(app, applicant);
        await CreateDefaultThreadsAsync(app);

        await _notify.MailAsync("APPLY_RECEIVED", applicant, app, "自動");
        await NotifyDeptAsync(app, "DEPT_ASSIGNED", "再雇用応募の審査依頼", $"{app.Employee!.Name} さん（{app.ApplicationNo}）の審査をお願いします。");
        await NotifyHrAsync(app, "新しい再雇用応募", $"{app.ApplicationNo} {app.Employee.Name} さんが応募しました。", null);
        await _notify.EventAsync("application.submitted", await PayloadAsync(app));
        await db.SaveChangesAsync();
        return app;
    }

    public async Task WithdrawAsync(int applicationId, Account actor, string reason)
    {
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (actor.Role == AccountRole.Applicant && app.ApplicantAccountId != actor.Id) throw new WorkflowException("この申請は取り下げできません。");
        if (actor.Role == AccountRole.Dept) throw new WorkflowException("受入部署は取下げできません。");
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("取下げの理由を入力してください。");
        Move(app, AppStatus.Withdrawn, actor, reason.Trim());
        app.ClosedReason = reason.Trim();
        await NotifyHrAsync(app, "応募の取下げ", $"{app.ApplicationNo} {app.Employee!.Name} さんの応募が取り下げられました。", null);
        await _notify.EventAsync("application.withdrawn", await PayloadAsync(app));
        await db.SaveChangesAsync();
    }

    // ───────────────────────── 受入部署 ─────────────────────────

    public async Task<DeptReview> CurrentReviewAsync(int applicationId)
    {
        var app = await db.Applications.FirstAsync(a => a.Id == applicationId);
        return await db.DeptReviews.Where(r => r.ApplicationId == applicationId && r.DepartmentId == app.AssignedDepartmentId)
            .OrderByDescending(r => r.Round).FirstAsync();
    }

    private async Task<(ReemployApplication App, DeptReview Review)> DeptContextAsync(int applicationId, Account actor)
    {
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (actor.Role != AccountRole.Dept || actor.DepartmentId != app.AssignedDepartmentId)
            throw new WorkflowException("この申請の受入部署の担当者ではありません。");
        return (app, await CurrentReviewAsync(applicationId));
    }

    public async Task SaveReviewAsync(int applicationId, Account actor, ReviewInput input)
    {
        var (app, r) = await DeptContextAsync(applicationId, actor);
        if (app.Status != AppStatus.DeptReview || r.Status is ReviewStatus.Submitted or ReviewStatus.Approved)
            throw new WorkflowException("審査内容を編集できる状態ではありません。");
        r.ReviewerId = actor.Id;
        r.Decision = input.Decision;
        r.ScoreSkill = Clamp(input.ScoreSkill);
        r.ScoreMotivation = Clamp(input.ScoreMotivation);
        r.ScoreFit = Clamp(input.ScoreFit);
        r.Comment = input.Comment.Trim();
        r.DeclineReason = input.DeclineReason.Trim();
        await db.SaveChangesAsync();
    }

    private static int? Clamp(int? v) => v is null ? null : Math.Clamp(v.Value, 1, 5);

    /// <summary>審査を提出する。承認者本人が提出した場合はそのまま承認とし、人事確認へ進む。</summary>
    public async Task SubmitReviewAsync(int applicationId, Account actor, ReviewInput input)
    {
        await SaveReviewAsync(applicationId, actor, input);
        var (app, r) = await DeptContextAsync(applicationId, actor);
        if (r.Decision is null) throw new WorkflowException("受入可否を選択してください。");
        if (r.ScoreSkill is null || r.ScoreMotivation is null || r.ScoreFit is null) throw new WorkflowException("評価（専門性・意欲・職場適合）をすべて選択してください。");
        if (r.Decision == ReviewDecision.Decline && string.IsNullOrWhiteSpace(r.DeclineReason))
            throw new WorkflowException("受入不可の場合は理由を入力してください（65 歳までは希望者全員の継続雇用が義務のため、人事が別部署への割当てを検討します）。");
        if (r.Decision != ReviewDecision.Decline)
        {
            var cond = await CurrentDraftConditionAsync(app.Id);
            if (cond is null || string.IsNullOrWhiteSpace(cond.DutiesInitial) || cond.LocationId is null)
                throw new WorkflowException("受入れる場合は「勤務条件の提案」で業務内容と就業場所を入力してください。");
        }
        r.Status = ReviewStatus.Submitted;
        r.SubmittedAt = db.Now;
        if (actor.IsDeptApprover)
        {
            await ApproveCoreAsync(app, r, actor, "承認者が審査・承認");
        }
        else
        {
            Move(app, AppStatus.DeptApproval, actor, $"審査を提出（{Labels.Of(r.Decision.Value)}）");
            var approvers = await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == app.AssignedDepartmentId && a.IsDeptApprover).ToListAsync();
            _notify.Notify(approvers.Select(a => a.Id), "審査の承認依頼", $"{app.ApplicationNo} {app.Employee!.Name} さんの審査結果の承認をお願いします。", $"/Dept/Review/{app.Id}");
            foreach (var a in approvers) await _notify.MailAsync("DEPT_APPROVAL_REQUEST", a, app, "自動");
        }
        await db.SaveChangesAsync();
    }

    public async Task ApproveReviewAsync(int applicationId, Account actor, string comment)
    {
        var (app, r) = await DeptContextAsync(applicationId, actor);
        if (!actor.IsDeptApprover) throw new WorkflowException("承認権限がありません。");
        if (app.Status != AppStatus.DeptApproval || r.Status != ReviewStatus.Submitted) throw new WorkflowException("承認待ちの審査がありません。");
        r.ApproverComment = comment.Trim();
        await ApproveCoreAsync(app, r, actor, "部署長が承認");
        await db.SaveChangesAsync();
    }

    public async Task ReturnReviewAsync(int applicationId, Account actor, string comment)
    {
        var (app, r) = await DeptContextAsync(applicationId, actor);
        if (!actor.IsDeptApprover) throw new WorkflowException("差戻しの権限がありません。");
        if (app.Status != AppStatus.DeptApproval) throw new WorkflowException("承認待ちの審査がありません。");
        if (string.IsNullOrWhiteSpace(comment)) throw new WorkflowException("差戻しの理由を入力してください。");
        r.Status = ReviewStatus.Returned;
        r.ApproverComment = comment.Trim();
        Move(app, AppStatus.DeptReview, actor, "部署長が差戻し: " + comment.Trim());
        if (r.ReviewerId is { } rid) _notify.Notify([rid], "審査が差し戻されました", comment.Trim(), $"/Dept/Review/{app.Id}");
        await db.SaveChangesAsync();
    }

    private async Task ApproveCoreAsync(ReemployApplication app, DeptReview r, Account actor, string note)
    {
        r.Status = ReviewStatus.Approved;
        r.ApproverId = actor.Id;
        r.ApprovedAt = db.Now;
        await _deadlines.CompleteAsync(app.Id, DeadlineStage.DeptReview);
        Move(app, AppStatus.HrCheck, actor, $"{note}（{Labels.Of(r.Decision!.Value)}）");
        await NotifyHrAsync(app, r.Decision == ReviewDecision.Decline ? "受入不可の審査結果" : "人事確認の依頼",
            $"{app.ApplicationNo} {app.Employee!.Name} さん: 受入部署の判断は「{Labels.Of(r.Decision.Value)}」です。", "HR_CHECK_REQUEST");
    }

    // ───────────────────────── 勤務条件 ─────────────────────────

    public Task<ConditionSet?> CurrentDraftConditionAsync(int applicationId)
        => db.Conditions.Include(c => c.WageItems).Where(c => c.ApplicationId == applicationId && c.Status == ConditionStatus.Draft)
            .OrderByDescending(c => c.Version).FirstOrDefaultAsync();

    /// <summary>最新の版（作成中を含む）。</summary>
    public Task<ConditionSet?> LatestConditionAsync(int applicationId)
        => db.Conditions.Include(c => c.WageItems).Include(c => c.Location).Include(c => c.Department)
            .Where(c => c.ApplicationId == applicationId).OrderByDescending(c => c.Version).FirstOrDefaultAsync();

    /// <summary>最新の合意済みの版。</summary>
    public Task<ConditionSet?> AgreedConditionAsync(int applicationId)
        => db.Conditions.Include(c => c.WageItems).Include(c => c.Location).Include(c => c.Department)
            .Where(c => c.ApplicationId == applicationId && c.Status == ConditionStatus.Agreed).OrderByDescending(c => c.Version).FirstOrDefaultAsync();

    private async Task CreateInitialConditionAsync(ReemployApplication app, Account actor)
    {
        var emp = app.Employee ?? await db.Employees.FirstAsync(e => e.Id == app.EmployeeId);
        var post = app.FirstPostId is null ? null : await db.Posts.FirstAsync(p => p.Id == app.FirstPostId);
        var p = await PolicySettings.LoadAsync(db);
        var start = app.PlannedStartDate;
        var cap = AgeRules.CapDate(emp.BirthDate, p.Int("Reemploy.MaxAge"));
        var end = start.AddMonths(Math.Max(1, p.Int("Contract.DefaultTermMonths"))).AddDays(-1);
        if (end > cap) end = cap;
        var location = post?.LocationId ?? emp.LocationId;
        var locName = location is null ? "" : (await db.Locations.FirstAsync(l => l.Id == location)).Name;
        var dept = post?.DepartmentId ?? emp.DepartmentId;
        var after = post is null ? Money.Round100(emp.MonthlySalary * 0.7m) : post.WageType == WageType.Monthly ? post.WageMin : post.WageMin;
        var cond = new ConditionSet
        {
            ApplicationId = app.Id,
            Version = 1,
            Origin = ConditionOrigin.DeptProposal,
            Status = ConditionStatus.Draft,
            WorkStyle = post?.WorkStyle ?? WorkStyle.FullTime,
            ContractStart = start,
            ContractEnd = end,
            Renewable = true,
            RenewalCriteria = "契約期間満了時の業務量、勤務成績・態度、能力、健康状態および会社の経営状況により判断する。",
            HasRenewalCap = true,
            RenewalCapDetail = $"満{p.Int("Reemploy.MaxAge")}歳に達した日以後の最初の3月31日（{Labels.Date(cap)}）を超えて更新しない。",
            DepartmentId = dept,
            LocationId = location,
            WorkplaceInitial = locName,
            WorkplaceScope = "会社の定める国内の事業所（転居を伴う異動は本人の同意がある場合に限る）",
            DutiesInitial = post?.Description is { Length: > 0 } d ? (d.Length > 400 ? d[..400] : d) : "",
            DutiesScope = "会社の定める業務（本人の経験・能力を考慮する）",
            Position = post?.Title ?? "",
            DutySameness = post is null ? DutySameness.Same : DutySameness.PartlyChanged,
            DaysPerWeek = post?.DaysPerWeek ?? 5,
            WageType = post?.WageType ?? WageType.Monthly,
            BaseWage = after,
            Allowances = "通勤手当（実費、定年前と同じ基準）",
            Bonus = "年2回（会社業績および本人の勤務成績により支給。支給しないことがある）",
            SpecialMeasureApplied = p.Bool("Company.SpecialMeasureCertified"),
            ExplanationRightNotified = true,
            CreatedById = actor.Id,
            CreatedAt = db.Now,
            UpdatedAt = db.Now,
        };
        if (cond.WorkStyle == WorkStyle.ShortTime) cond.EndTime = "15:00";
        cond.WageItems.Add(new WageItem { SortOrder = 1, Name = "基本給", BeforeAmount = emp.MonthlySalary, AfterAmount = ComplianceEngine.BaseMonthly(cond), Purpose = "職務内容・職責に対する対価" });
        cond.WageItems.Add(new WageItem { SortOrder = 2, Name = "通勤手当", BeforeAmount = 0, AfterAmount = 0, Purpose = "通勤に要する費用の補填（実費支給・定年前と同じ基準）" });
        db.Conditions.Add(cond);
    }

    /// <summary>勤務条件（作成中の版）を更新する。受入部署は業務・場所・時間の提案項目だけ、人事は全項目を変更できる。</summary>
    public async Task UpdateConditionAsync(int conditionId, Account actor, Action<ConditionSet> apply, IReadOnlyList<WageItem>? wageItems = null)
    {
        var c = await db.Conditions.Include(x => x.WageItems).FirstAsync(x => x.Id == conditionId);
        var app = await db.Applications.FirstAsync(a => a.Id == c.ApplicationId);
        if (c.Status != ConditionStatus.Draft) throw new WorkflowException("確定・合意済みの勤務条件は変更できません（再交渉で新しい版を作成してください）。");
        if (actor.Role == AccountRole.Dept)
        {
            if (actor.DepartmentId != app.AssignedDepartmentId || app.Status != AppStatus.DeptReview) throw new WorkflowException("勤務条件の提案を編集できる状態ではありません。");
            // 受入部署が変えられる項目だけを写す
            var tmp = Clone(c);
            apply(tmp);
            c.DutiesInitial = tmp.DutiesInitial; c.DutiesScope = tmp.DutiesScope; c.Position = tmp.Position;
            c.LocationId = tmp.LocationId; c.WorkplaceInitial = tmp.WorkplaceInitial; c.WorkStyle = tmp.WorkStyle;
            c.DaysPerWeek = tmp.DaysPerWeek; c.StartTime = tmp.StartTime; c.EndTime = tmp.EndTime; c.BreakMinutes = tmp.BreakMinutes;
            c.DutySameness = tmp.DutySameness; c.Overtime = tmp.Overtime;
            c.UpdatedAt = db.Now;
            await db.SaveChangesAsync();
            return;
        }
        if (!IsHr(actor)) throw new WorkflowException("勤務条件を変更する権限がありません。");
        if (app.Status is not (AppStatus.HrCheck or AppStatus.DeptReview or AppStatus.DeptApproval))
            throw new WorkflowException("人事確認中以外は勤務条件を変更できません。");
        apply(c);
        c.Origin = c.Origin == ConditionOrigin.DeptProposal && app.Status == AppStatus.HrCheck ? ConditionOrigin.HrDraft : c.Origin;
        if (wageItems is not null)
        {
            db.WageItems.RemoveRange(c.WageItems);
            c.WageItems = wageItems.Where(w => !string.IsNullOrWhiteSpace(w.Name))
                .Select((w, i) => new WageItem { SortOrder = i + 1, Name = w.Name.Trim(), BeforeAmount = w.BeforeAmount, AfterAmount = w.AfterAmount, Purpose = w.Purpose.Trim(), DifferenceReason = w.DifferenceReason.Trim() })
                .ToList();
        }
        if (c.ContractEnd < c.ContractStart) throw new WorkflowException("契約終了日が開始日より前です。");
        // 賃金項目の「基本給」は基本賃金の月額換算に合わせる（二重管理による食い違いを防ぐ）
        var basic = c.WageItems.FirstOrDefault(w => w.Name == "基本給");
        if (basic is not null) basic.AfterAmount = ComplianceEngine.BaseMonthly(c);
        c.UpdatedAt = db.Now;
        await db.SaveChangesAsync();
    }

    public static ConditionSet Clone(ConditionSet s)
    {
        var c = (ConditionSet)s.GetType().GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, null)!;
        c.Id = 0;
        c.Application = null; c.Location = null; c.Department = null;
        c.WageItems = s.WageItems.Select(w => new WageItem { SortOrder = w.SortOrder, Name = w.Name, BeforeAmount = w.BeforeAmount, AfterAmount = w.AfterAmount, Purpose = w.Purpose, DifferenceReason = w.DifferenceReason }).ToList();
        return c;
    }

    public async Task AddExplanationAsync(int applicationId, Account actor, string kind, DateTime heldAt, string method, string materials, string content)
    {
        if (!IsHr(actor)) throw new WorkflowException("説明記録を登録する権限がありません。");
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(content))
            throw new WorkflowException("種別・方法・内容を入力してください。");
        var cond = await LatestConditionAsync(applicationId);
        db.Explanations.Add(new ExplanationRecord
        {
            ApplicationId = applicationId, ConditionSetId = cond?.Id, Kind = kind.Trim(), HeldAt = heldAt, Method = method.Trim(),
            Materials = materials.Trim(), Content = content.Trim(), RecordedById = actor.Id, RecordedAt = db.Now,
        });
        await db.SaveChangesAsync();
    }

    // ───────────────────────── 人事 ─────────────────────────

    private async Task<ReemployApplication> HrContextAsync(int applicationId, Account actor)
    {
        if (!IsHr(actor)) throw new WorkflowException("人事部の操作です。");
        return await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
    }

    /// <summary>受入部署を割り当て直す（受入不可だった場合や、第 2 希望へ回す場合）。</summary>
    public async Task AssignDepartmentAsync(int applicationId, Account actor, int departmentId, string reason)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status is not (AppStatus.HrCheck or AppStatus.DeptReview or AppStatus.DeptApproval)) throw new WorkflowException("この状態では受入部署を変更できません。");
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("割当て変更の理由を入力してください。");
        var round = await db.DeptReviews.Where(r => r.ApplicationId == app.Id).MaxAsync(r => (int?)r.Round) ?? 0;
        app.AssignedDepartmentId = departmentId;
        db.DeptReviews.Add(new DeptReview { ApplicationId = app.Id, DepartmentId = departmentId, Round = round + 1, Status = ReviewStatus.Draft, CreatedAt = db.Now });
        var cond = await CurrentDraftConditionAsync(app.Id);
        if (cond is not null) { cond.DepartmentId = departmentId; }
        if (app.Status != AppStatus.DeptReview) Move(app, AppStatus.DeptReview, actor, "受入部署を変更: " + reason.Trim());
        else await HistoryAsync(app, app.Status, app.Status, actor, "受入部署を変更: " + reason.Trim());
        await _deadlines.ApplyAsync(app, db.Today, DeadlineStage.DeptReview, "受入部署の変更に伴い再設定");
        await db.SaveChangesAsync();
        await NotifyDeptAsync(app, "DEPT_ASSIGNED", "再雇用応募の審査依頼", $"{app.Employee!.Name} さん（{app.ApplicationNo}）の審査をお願いします。");
        await SyncDeptThreadAsync(app);
        await db.SaveChangesAsync();
    }

    public async Task ChangeHrOwnerAsync(int applicationId, Account actor, int hrAccountId)
    {
        var app = await HrContextAsync(applicationId, actor);
        var hr = await db.Accounts.FirstAsync(a => a.Id == hrAccountId);
        if (!IsHr(hr)) throw new WorkflowException("人事のアカウントを選択してください。");
        var old = app.HrOwnerId;
        app.HrOwnerId = hr.Id;
        // 人事担当が入っているスレッドの担当者を差し替える（旧担当は以後閲覧できない）
        var threads = await db.ChatThreads.Include(t => t.Participants).Where(t => t.ApplicationId == app.Id).ToListAsync();
        foreach (var t in threads.Where(t => old is not null && t.Participants.Any(p => p.AccountId == old)))
        {
            db.ChatParticipants.RemoveRange(t.Participants.Where(p => p.AccountId == old));
            if (t.Participants.All(p => p.AccountId != hr.Id)) t.Participants.Add(new ChatParticipant { AccountId = hr.Id, AddedAt = db.Now });
            AuditNote(app.Id, "CHAT_MEMBER", "ChatThread", t.Id.ToString(), $"人事担当の交代により参加者を変更（{old} → {hr.Id}）");
        }
        _notify.Notify([hr.Id], "担当申請の割当て", $"{app.ApplicationNo} {app.Employee!.Name} さんの担当になりました。", $"/Hr/Application/{app.Id}");
        await db.SaveChangesAsync();
    }

    /// <summary>法令・規程の自動チェックを実行する（実行のたびに回数を増やし、過去の結果も残す）。</summary>
    public async Task<int> RunComplianceAsync(int applicationId, Account actor)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.HrCheck) throw new WorkflowException("人事確認中のときに実行できます。");
        var cond = await CurrentDraftConditionAsync(app.Id) ?? throw new WorkflowException("確認する勤務条件（作成中の版）がありません。");
        var ctx = await ComplianceEngine.BuildContextAsync(db, app.Id, cond.Id);
        var round = (await db.ComplianceChecks.Where(c => c.ApplicationId == app.Id).MaxAsync(c => (int?)c.Round) ?? 0) + 1;
        foreach (var r in ComplianceEngine.Evaluate(ctx))
        {
            db.ComplianceChecks.Add(new ComplianceCheck
            {
                ApplicationId = app.Id, ConditionSetId = cond.Id, Round = round, RuleCode = r.Code, Category = r.Category, Title = r.Title, Basis = r.Basis,
                AutoResult = r.Result, AutoMessage = r.Message.Length > 1000 ? r.Message[..1000] : r.Message,
                FinalResult = r.Result is CheckResult.Ok or CheckResult.NotApplicable ? r.Result : null,
                CreatedAt = db.Now,
            });
        }
        await db.SaveChangesAsync();
        return round;
    }

    /// <summary>自動判定の結果を人事が確認して最終判断を付ける。不適合を適合に変える場合はコメント必須。</summary>
    public async Task SetCheckResultAsync(int checkId, Account actor, CheckResult final, string comment)
    {
        if (!IsHr(actor)) throw new WorkflowException("人事部の操作です。");
        var c = await db.ComplianceChecks.FirstAsync(x => x.Id == checkId);
        var latest = await db.ComplianceChecks.Where(x => x.ApplicationId == c.ApplicationId).MaxAsync(x => x.Round);
        if (c.Round != latest) throw new WorkflowException("過去の確認結果は変更できません。");
        if (final is CheckResult.Manual) throw new WorkflowException("最終判断は「適合・要確認・不適合・対象外」から選んでください。");
        if (c.AutoResult is CheckResult.Ng or CheckResult.Warn or CheckResult.Manual && final is CheckResult.Ok or CheckResult.NotApplicable && string.IsNullOrWhiteSpace(comment))
            throw new WorkflowException("自動判定が「" + Labels.Of(c.AutoResult) + "」の項目を適合とする場合は、確認内容をコメントに記録してください。");
        c.FinalResult = final;
        c.ReviewerComment = comment.Trim();
        c.CheckedById = actor.Id;
        c.CheckedAt = db.Now;
        await db.SaveChangesAsync();
    }

    /// <summary>人事確認を完了する。最新回のチェックがすべて判断済みで不適合・要確認がないこと。</summary>
    public async Task CompleteHrCheckAsync(int applicationId, Account actor)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.HrCheck) throw new WorkflowException("人事確認中ではありません。");
        var cond = await CurrentDraftConditionAsync(app.Id) ?? throw new WorkflowException("確認する勤務条件がありません。");
        var round = await db.ComplianceChecks.Where(c => c.ApplicationId == app.Id).MaxAsync(c => (int?)c.Round);
        if (round is null) throw new WorkflowException("法令・規程チェックを実行してください。");
        var checks = await db.ComplianceChecks.Where(c => c.ApplicationId == app.Id && c.Round == round).ToListAsync();
        if (checks.Any(c => c.ConditionSetId != cond.Id)) throw new WorkflowException("勤務条件の版が変わっています。チェックを再実行してください。");
        if (checks.Max(c => c.CreatedAt) < cond.UpdatedAt)
            throw new WorkflowException("チェック実行後に勤務条件が変更されています。チェックを再実行してください。");
        var pending = checks.Where(c => c.FinalResult is null).Select(c => c.RuleCode + " " + c.Title).ToList();
        if (pending.Count > 0) throw new WorkflowException("最終判断が未入力の項目があります: " + string.Join("、", pending));
        var bad = checks.Where(c => c.FinalResult is CheckResult.Ng or CheckResult.Warn).Select(c => c.RuleCode + " " + c.Title).ToList();
        if (bad.Count > 0) throw new WorkflowException("不適合・要確認のままの項目があります: " + string.Join("、", bad));
        var review = await CurrentReviewAsync(app.Id);
        if (review.Decision == ReviewDecision.Decline) throw new WorkflowException("受入部署の判断が「受入不可」です。別部署を割り当てるか、見送りとしてください。");

        cond.Status = ConditionStatus.Fixed;
        cond.FixedAt = db.Now;
        await _deadlines.CompleteAsync(app.Id, DeadlineStage.HrCheck);
        Move(app, AppStatus.MemoPreparing, actor, $"法令・規程の確認を完了（第 {round} 回・勤務条件 第 {cond.Version} 版）");
        await db.SaveChangesAsync();
        await CreateMemorandumAsync(app, cond, actor);
        await db.SaveChangesAsync();
    }

    public async Task ReturnToDeptAsync(int applicationId, Account actor, string comment)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.HrCheck) throw new WorkflowException("人事確認中ではありません。");
        if (string.IsNullOrWhiteSpace(comment)) throw new WorkflowException("差戻しの理由を入力してください。");
        var r = await CurrentReviewAsync(app.Id);
        db.DeptReviews.Add(new DeptReview
        {
            ApplicationId = app.Id, DepartmentId = r.DepartmentId, Round = r.Round + 1, Status = ReviewStatus.Draft, CreatedAt = db.Now,
            Decision = r.Decision, ScoreSkill = r.ScoreSkill, ScoreMotivation = r.ScoreMotivation, ScoreFit = r.ScoreFit, Comment = r.Comment,
        });
        Move(app, AppStatus.DeptReview, actor, "人事から差戻し: " + comment.Trim());
        await _deadlines.ApplyAsync(app, db.Today, DeadlineStage.DeptReview, "人事からの差戻しに伴い再設定");
        await db.SaveChangesAsync();
        await NotifyDeptAsync(app, "RETURNED", "人事から差戻しがありました", comment.Trim());
        await db.SaveChangesAsync();
    }

    public async Task RejectAsync(int applicationId, Account actor, string reason)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("見送りの理由を入力してください。");
        var age = AgeRules.AgeOn(app.Employee!.BirthDate, app.PlannedStartDate);
        if (age < 65 && reason.Trim().Length < 20)
            throw new WorkflowException("65 歳未満の方の見送りは、就業規則の解雇・退職事由に該当する場合に限られます。該当する条項と事実を 20 文字以上で記録してください。");
        Move(app, AppStatus.Rejected, actor, reason.Trim());
        app.ClosedReason = reason.Trim();
        await _notify.EventAsync("application.rejected", await PayloadAsync(app));
        await db.SaveChangesAsync();
    }

    // ───────────────────────── 覚書 ─────────────────────────

    private async Task CreateMemorandumAsync(ReemployApplication app, ConditionSet cond, Account actor)
    {
        var p = await PolicySettings.LoadAsync(db);
        var emp = app.Employee ?? await db.Employees.FirstAsync(e => e.Id == app.EmployeeId);
        var full = await db.Conditions.Include(c => c.WageItems).Include(c => c.Location).Include(c => c.Department).FirstAsync(c => c.Id == cond.Id);
        var rev = (await db.Memoranda.Where(m => m.ApplicationId == app.Id).MaxAsync(m => (int?)m.Revision) ?? 0) + 1;
        var memo = new Memorandum
        {
            ApplicationId = app.Id, ConditionSetId = cond.Id, Revision = rev, Status = MemoStatus.Draft, CreatedById = actor.Id, CreatedAt = db.Now,
            Preface = $"{p.CompanyName}（以下「会社」という）と {emp.Name}（以下「本人」という）は、定年退職後の再雇用にあたり、次の事項について相互に認識が一致していることを確認する。",
        };
        foreach (var (h, t, i) in DocumentFactory.MemorandumClauses(full, emp, p).Select((x, i) => (x.Heading, x.Text, i)))
            memo.Clauses.Add(new MemorandumClause { Order = i + 1, Heading = h, Text = t });
        db.Memoranda.Add(memo);
    }

    public Task<Memorandum?> CurrentMemoAsync(int applicationId)
        => db.Memoranda.Include(m => m.Clauses.OrderBy(c => c.Order)).Where(m => m.ApplicationId == applicationId)
            .OrderByDescending(m => m.Revision).FirstOrDefaultAsync();

    public async Task UpdateMemoClauseAsync(int clauseId, Account actor, string heading, string text)
    {
        if (!IsHr(actor)) throw new WorkflowException("人事部の操作です。");
        var c = await db.MemorandumClauses.FirstAsync(x => x.Id == clauseId);
        var m = await db.Memoranda.FirstAsync(x => x.Id == c.MemorandumId);
        if (m.Status != MemoStatus.Draft) throw new WorkflowException("送付済みの覚書は編集できません。");
        if (string.IsNullOrWhiteSpace(heading) || string.IsNullOrWhiteSpace(text)) throw new WorkflowException("見出しと本文を入力してください。");
        c.Heading = heading.Trim();
        c.Text = text.Trim();
        await db.SaveChangesAsync();
    }

    public async Task SendMemoAsync(int applicationId, Account actor)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.MemoPreparing) throw new WorkflowException("覚書作成中ではありません。");
        var m = await CurrentMemoAsync(app.Id) ?? throw new WorkflowException("覚書がありません。");
        if (m.Status != MemoStatus.Draft) throw new WorkflowException("この覚書は送付済みです。");
        m.Status = MemoStatus.Sent;
        m.SentAt = db.Now;
        m.ContentHash = MemoHash(m);
        Move(app, AppStatus.MemoConfirming, actor, $"覚書（第 {m.Revision} 版）を本人へ送付");
        var applicant = await db.Accounts.FirstAsync(a => a.Id == app.ApplicantAccountId);
        _notify.Notify([applicant.Id], "覚書のご確認をお願いします", "再雇用の合意事項（覚書）を確認し、内容に相違がないかご回答ください。", "/My/Memorandum");
        await _notify.MailAsync("MEMO_SENT", applicant, app, "自動");
        await db.SaveChangesAsync();
    }

    public static string MemoHash(Memorandum m)
        => Passwords.Sha256(m.Preface + "\n" + string.Join("\n", m.Clauses.OrderBy(c => c.Order).Select(c => $"{c.Order}|{c.Heading}|{c.Text}")));

    /// <summary>本人の回答。全条項に「確認しました」なら合意、1 つでも「相違あり」なら相違の申出。</summary>
    public async Task RespondMemoAsync(int applicationId, Account applicant, IReadOnlyDictionary<int, (bool Confirmed, string Comment)> answers,
        string overallComment, string ip, string userAgent)
    {
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (app.ApplicantAccountId != applicant.Id) throw new WorkflowException("この覚書には回答できません。");
        if (app.Status != AppStatus.MemoConfirming) throw new WorkflowException("確認待ちの覚書はありません。");
        var m = await CurrentMemoAsync(app.Id) ?? throw new WorkflowException("覚書がありません。");
        if (MemoHash(m) != m.ContentHash) throw new WorkflowException("覚書の内容が送付時から変わっています。人事にお問い合わせください。");
        foreach (var c in m.Clauses)
        {
            if (!answers.TryGetValue(c.Id, out var a)) throw new WorkflowException($"「{c.Heading}」の確認結果を選んでください。");
            if (!a.Confirmed && string.IsNullOrWhiteSpace(a.Comment)) throw new WorkflowException($"「{c.Heading}」で相違ありとした内容を入力してください。");
            c.Confirmed = a.Confirmed;
            c.ApplicantComment = (a.Comment ?? "").Trim();
        }
        m.RespondedAt = db.Now;
        m.RespondIp = ip;
        m.RespondUserAgent = userAgent.Length > 300 ? userAgent[..300] : userAgent;
        m.DisputeComment = overallComment.Trim();
        if (m.Clauses.All(c => c.Confirmed == true))
        {
            m.Status = MemoStatus.Agreed;
            var cond = await db.Conditions.FirstAsync(c => c.Id == m.ConditionSetId);
            // 以前に合意していた版は旧版にする
            foreach (var old in await db.Conditions.Where(c => c.ApplicationId == app.Id && c.Status == ConditionStatus.Agreed && c.Id != cond.Id).ToListAsync())
                old.Status = ConditionStatus.Superseded;
            cond.Status = ConditionStatus.Agreed;
            cond.AgreedAt = db.Now;
            await _deadlines.CompleteAsync(app.Id, DeadlineStage.MemoConfirm);
            Move(app, AppStatus.MemoAgreed, applicant, $"覚書（第 {m.Revision} 版）に合意");
            await NotifyHrAsync(app, "覚書に合意しました", $"{app.ApplicationNo} {app.Employee!.Name} さんが覚書に合意しました。書類を発行してください。", "MEMO_AGREED");
            await _notify.EventAsync("conditions.agreed", await PayloadAsync(app));
        }
        else
        {
            m.Status = MemoStatus.Disputed;
            Move(app, AppStatus.MemoDisputed, applicant, $"覚書（第 {m.Revision} 版）に相違の申出");
            await NotifyHrAsync(app, "覚書に相違の申出があります", $"{app.ApplicationNo} {app.Employee!.Name} さんから相違の申出がありました。", "MEMO_DISPUTED");
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// 相違の申出への対応。勤務条件を変えるなら新しい版を作って人事確認へ戻し、
    /// 文言の修正だけなら覚書の新しい版を作って覚書作成中へ戻す。
    /// </summary>
    public async Task ReviseAfterDisputeAsync(int applicationId, Account actor, bool changeConditions, string reason)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status is not (AppStatus.MemoDisputed or AppStatus.MemoConfirming)) throw new WorkflowException("相違の申出への対応ができる状態ではありません。");
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("対応内容（理由）を入力してください。");
        var m = await CurrentMemoAsync(app.Id) ?? throw new WorkflowException("覚書がありません。");
        if (m.Status is MemoStatus.Sent or MemoStatus.Disputed) m.Status = MemoStatus.Superseded;
        if (changeConditions)
        {
            var src = await db.Conditions.Include(c => c.WageItems).FirstAsync(c => c.Id == m.ConditionSetId);
            await NewConditionVersionAsync(app, src, actor, ConditionOrigin.HrDraft, "相違の申出による見直し: " + reason.Trim());
            Move(app, AppStatus.HrCheck, actor, "相違の申出を受け、勤務条件を見直し: " + reason.Trim());
            await _deadlines.ApplyAsync(app, db.Today, DeadlineStage.HrCheck, "相違の申出による条件見直し");
        }
        else
        {
            var copy = new Memorandum
            {
                ApplicationId = app.Id, ConditionSetId = m.ConditionSetId, Revision = m.Revision + 1, Status = MemoStatus.Draft,
                Preface = m.Preface, CreatedById = actor.Id, CreatedAt = db.Now,
                Clauses = m.Clauses.Select(c => new MemorandumClause { Order = c.Order, Heading = c.Heading, Text = c.Text }).ToList(),
            };
            db.Memoranda.Add(copy);
            Move(app, AppStatus.MemoPreparing, actor, "覚書の文言を修正: " + reason.Trim());
        }
        await db.SaveChangesAsync();
    }

    private async Task<ConditionSet> NewConditionVersionAsync(ReemployApplication app, ConditionSet src, Account actor, ConditionOrigin origin, string reason)
    {
        // 作成中の版が既にあればそれを使う
        var draft = await CurrentDraftConditionAsync(app.Id);
        if (draft is not null) return draft;
        var max = await db.Conditions.Where(c => c.ApplicationId == app.Id).MaxAsync(c => c.Version);
        var c = Clone(src);
        c.Version = max + 1;
        c.Origin = origin;
        c.Status = ConditionStatus.Draft;
        c.ChangeReason = reason.Length > 1000 ? reason[..1000] : reason;
        c.CreatedById = actor.Id;
        c.CreatedAt = db.Now;
        c.UpdatedAt = db.Now;
        c.FixedAt = null;
        c.AgreedAt = null;
        if (src.Status == ConditionStatus.Fixed) src.Status = ConditionStatus.Superseded;
        db.Conditions.Add(c);
        return c;
    }

    // ───────────────────────── 書類 ─────────────────────────

    public async Task<List<IssuedDocument>> IssueDocumentsAsync(int applicationId, Account actor)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.MemoAgreed) throw new WorkflowException("覚書の合意後に発行できます。");
        var cond = await AgreedConditionAsync(app.Id) ?? throw new WorkflowException("合意済みの勤務条件がありません。");
        var memo = await db.Memoranda.Include(m => m.Clauses).Where(m => m.ApplicationId == app.Id && m.Status == MemoStatus.Agreed).OrderByDescending(m => m.Revision).FirstAsync();
        var p = await PolicySettings.LoadAsync(db);
        var prevAgreed = await db.Conditions.Include(c => c.WageItems).Where(c => c.ApplicationId == app.Id && c.Status == ConditionStatus.Superseded && c.AgreedAt != null)
            .OrderByDescending(c => c.Version).FirstOrDefaultAsync();
        var explanations = await db.Explanations.Where(e => e.ApplicationId == app.Id).OrderBy(e => e.HeldAt).ToListAsync();
        var oldDocs = await db.Documents.Where(d => d.ApplicationId == app.Id && d.Status == DocStatus.Issued).ToListAsync();

        var types = new List<DocType> { DocType.DecisionNotice, DocType.LaborConditions, DocType.Memorandum, DocType.TreatmentExplanation };
        if (cond.SpecialMeasureApplied) types.Add(DocType.SpecialMeasureNotice);
        if (prevAgreed is not null) { types.Remove(DocType.DecisionNotice); types.Insert(0, DocType.ChangeAgreement); }

        // 保存期限は契約の完結（期間満了）日から起算する（更新・変更で新しい書類が出れば延びる）
        var retention = cond.ContractEnd.AddYears(p.Int("Law.RetentionYears"));
        var docs = new List<IssuedDocument>();
        foreach (var t in types)
        {
            var no = await Numbering.DocNoAsync(db, t, db.Today);
            var blocks = DocumentFactory.Build(t, new DocContext(app, app.Employee!, cond, prevAgreed, memo, explanations, p, no, db.Today));
            var html = DocumentRenderer.ToHtml(blocks);
            var d = new IssuedDocument
            {
                ApplicationId = app.Id, ConditionSetId = cond.Id, DocType = t, DocNo = no, Title = Labels.Of(t),
                Html = html, BlocksJson = System.Text.Json.JsonSerializer.Serialize(blocks, Json.Options), ContentHash = Passwords.Sha256(html),
                Status = DocStatus.Issued, IssuedAt = db.Now, IssuedById = actor.Id, RetentionUntil = retention,
            };
            db.Documents.Add(d);
            docs.Add(d);
        }
        await db.SaveChangesAsync();
        foreach (var o in oldDocs)
        {
            o.Status = DocStatus.Superseded;
            o.SupersededById = docs.FirstOrDefault(d => d.DocType == o.DocType || (o.DocType == DocType.DecisionNotice && d.DocType == DocType.ChangeAgreement))?.Id;
        }
        await _deadlines.CompleteAsync(app.Id, DeadlineStage.DocsIssue);
        Move(app, AppStatus.DocsIssued, actor, $"書類 {docs.Count} 件を発行（勤務条件 第 {cond.Version} 版）");
        var applicant = await db.Accounts.FirstAsync(a => a.Id == app.ApplicantAccountId);
        _notify.Notify([applicant.Id], "契約書類を発行しました", "内容をご確認のうえ、各書類の「受領を確認」を押してください。", "/My");
        await _notify.MailAsync("DOCS_ISSUED", applicant, app, "自動");
        await db.SaveChangesAsync();
        return docs;
    }

    /// <summary>受領確認（本人が画面で確認、または書面交付時に人事が代理記録）。全書類がそろったら契約締結。</summary>
    public async Task ConfirmReceiptAsync(int documentId, Account actor)
    {
        var d = await db.Documents.FirstAsync(x => x.Id == documentId);
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == d.ApplicationId);
        if (actor.Role == AccountRole.Applicant && app.ApplicantAccountId != actor.Id) throw new WorkflowException("この書類は確認できません。");
        if (actor.Role == AccountRole.Dept) throw new WorkflowException("受入部署は受領確認できません。");
        if (d.Status != DocStatus.Issued) throw new WorkflowException("有効な書類ではありません。");
        if (app.Status != AppStatus.DocsIssued) throw new WorkflowException("受領確認を受け付ける状態ではありません。");
        if (d.ReceivedAt is null)
        {
            d.ReceivedAt = db.Now;
            if (IsHr(actor)) AuditNote(app.Id, "RECEIPT_BY_HR", "IssuedDocument", d.Id.ToString(), "書面交付のため人事が受領を代理記録");
        }
        await db.SaveChangesAsync();
        var remaining = await db.Documents.CountAsync(x => x.ApplicationId == app.Id && x.Status == DocStatus.Issued && x.ReceivedAt == null);
        if (remaining > 0) return;

        await _deadlines.CompleteAsync(app.Id, DeadlineStage.Contract);
        app.CompletedAt = db.Now;
        Move(app, AppStatus.Contracted, actor, "全書類の受領を確認し、契約締結");
        foreach (var r in await db.Renegotiations.Where(r => r.ApplicationId == app.Id && r.Status == RenegotiationStatus.Open).ToListAsync())
        {
            r.Status = RenegotiationStatus.Closed;
            r.ClosedAt = db.Now;
            r.ToVersion = d.ConditionSetId == 0 ? null : (await db.Conditions.FirstAsync(c => c.Id == d.ConditionSetId)).Version;
            if (string.IsNullOrEmpty(r.Outcome)) r.Outcome = "変更後の条件で合意・締結";
        }
        await NotifyHrAsync(app, "契約締結", $"{app.ApplicationNo} {app.Employee!.Name} さんの再雇用契約が締結されました。", "CONTRACTED");
        await NotifyDeptAsync(app, null, "再雇用契約の締結", $"{app.Employee.Name} さんの再雇用契約が締結されました（開始 {Labels.Date(app.PlannedStartDate)}）。");
        await _notify.EventAsync("contract.concluded", await PayloadAsync(app));
        await db.SaveChangesAsync();
    }

    // ───────────────────────── 再交渉 ─────────────────────────

    /// <summary>合意後の条件変更（再交渉）を開始する。応募者からの申出・人事からの提案のどちらでも記録が残る。</summary>
    public async Task<Renegotiation> OpenRenegotiationAsync(int applicationId, Account actor, string category, string reason)
    {
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (actor.Role == AccountRole.Applicant && app.ApplicantAccountId != actor.Id) throw new WorkflowException("この申請の再交渉は申し出できません。");
        if (actor.Role == AccountRole.Dept) throw new WorkflowException("受入部署からの条件変更は、人事へチャットで依頼してください。");
        if (app.Status is not (AppStatus.MemoAgreed or AppStatus.DocsIssued or AppStatus.Contracted))
            throw new WorkflowException("合意後（覚書合意済・書類発行済・契約締結済）に申し出できます。");
        if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("変更したい内容の区分と理由を入力してください。");
        var agreed = await AgreedConditionAsync(app.Id) ?? throw new WorkflowException("合意済みの勤務条件がありません。");
        var r = new Renegotiation
        {
            ApplicationId = app.Id, FromVersion = agreed.Version, Category = category.Trim(), Reason = reason.Trim(), RequestedById = actor.Id,
            Status = RenegotiationStatus.Open, ReturnStatus = app.Status, OpenedAt = db.Now,
        };
        db.Renegotiations.Add(r);
        Move(app, AppStatus.Renegotiating, actor, $"再交渉を開始（{category.Trim()}）: {reason.Trim()}");
        await NotifyHrAsync(app, "再交渉の申出", $"{app.ApplicationNo} {app.Employee!.Name} さん: {category.Trim()}", "RENEGOTIATION");
        if (IsHr(actor))
        {
            var applicant = await db.Accounts.FirstAsync(a => a.Id == app.ApplicantAccountId);
            _notify.Notify([applicant.Id], "勤務条件の見直しについて", $"人事部から勤務条件の見直し（{category.Trim()}）のご相談があります。チャットをご確認ください。", "/My");
        }
        await _notify.EventAsync("renegotiation.opened", await PayloadAsync(app));
        await db.SaveChangesAsync();
        return r;
    }

    /// <summary>再交渉で新しい版の勤務条件を作り、人事確認（法令・規程チェック）に回す。</summary>
    public async Task<ConditionSet> StartRenegotiationDraftAsync(int applicationId, Account actor)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.Renegotiating) throw new WorkflowException("再交渉中ではありません。");
        var r = await db.Renegotiations.Where(x => x.ApplicationId == app.Id && x.Status == RenegotiationStatus.Open).OrderByDescending(x => x.Id).FirstAsync();
        var agreed = await AgreedConditionAsync(app.Id) ?? throw new WorkflowException("合意済みの勤務条件がありません。");
        var c = await NewConditionVersionAsync(app, agreed, actor, ConditionOrigin.Renegotiation, $"再交渉（{r.Category}）: {r.Reason}");
        Move(app, AppStatus.HrCheck, actor, $"再交渉: 勤務条件 第 {agreed.Version + 1} 版を作成");
        await _deadlines.ApplyAsync(app, db.Today, DeadlineStage.HrCheck, "再交渉に伴い再設定");
        await db.SaveChangesAsync();
        return c;
    }

    /// <summary>再交渉を取りやめ、元の状態へ戻す（取りやめた経緯も残る）。</summary>
    public async Task CancelRenegotiationAsync(int applicationId, Account actor, string outcome)
    {
        var app = await HrContextAsync(applicationId, actor);
        if (app.Status != AppStatus.Renegotiating) throw new WorkflowException("再交渉中ではありません。");
        if (string.IsNullOrWhiteSpace(outcome)) throw new WorkflowException("取りやめの経緯を入力してください。");
        var r = await db.Renegotiations.Where(x => x.ApplicationId == app.Id && x.Status == RenegotiationStatus.Open).OrderByDescending(x => x.Id).FirstAsync();
        r.Status = RenegotiationStatus.Cancelled;
        r.ClosedAt = db.Now;
        r.Outcome = outcome.Trim();
        Move(app, r.ReturnStatus, actor, "再交渉を取りやめ（現行条件を維持）: " + outcome.Trim());
        await db.SaveChangesAsync();
    }

    // ───────────────────────── チャット ─────────────────────────

    private async Task CreateDefaultThreadsAsync(ReemployApplication app)
    {
        var hr = app.HrOwnerId;
        var t1 = new ChatThread { ApplicationId = app.Id, Title = "ご本人 ⇔ 人事担当", CreatedById = hr ?? app.ApplicantAccountId, CreatedAt = db.Now };
        t1.Participants.Add(new ChatParticipant { AccountId = app.ApplicantAccountId, AddedAt = db.Now });
        if (hr is not null) t1.Participants.Add(new ChatParticipant { AccountId = hr.Value, AddedAt = db.Now });
        var t2 = new ChatThread { ApplicationId = app.Id, Title = "受入部署 ⇔ 人事担当（本人非公開）", CreatedById = hr ?? app.ApplicantAccountId, CreatedAt = db.Now };
        if (hr is not null) t2.Participants.Add(new ChatParticipant { AccountId = hr.Value, AddedAt = db.Now });
        foreach (var a in await DeptMembersAsync(app.AssignedDepartmentId))
            t2.Participants.Add(new ChatParticipant { AccountId = a.Id, AddedAt = db.Now });
        db.ChatThreads.AddRange(t1, t2);
    }

    /// <summary>受入部署が変わったとき、部署向けスレッドの部署側参加者を入れ替える。</summary>
    private async Task SyncDeptThreadAsync(ReemployApplication app)
    {
        var t = await db.ChatThreads.Include(x => x.Participants).ThenInclude(p => p.Account)
            .FirstOrDefaultAsync(x => x.ApplicationId == app.Id && x.Title.StartsWith("受入部署"));
        if (t is null) return;
        var members = await DeptMembersAsync(app.AssignedDepartmentId);
        var remove = t.Participants.Where(p => p.Account!.Role == AccountRole.Dept && members.All(m => m.Id != p.AccountId)).ToList();
        db.ChatParticipants.RemoveRange(remove);
        foreach (var m in members.Where(m => t.Participants.All(p => p.AccountId != m.Id)))
            t.Participants.Add(new ChatParticipant { AccountId = m.Id, AddedAt = db.Now });
        AuditNote(app.Id, "CHAT_MEMBER", "ChatThread", t.Id.ToString(), $"受入部署の変更により部署側参加者を入れ替え（除外 {remove.Count} 名）");
    }

    private Task<List<Account>> DeptMembersAsync(int? deptId)
        => db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == deptId).ToListAsync();

    // ───────────────────────── 共通 ─────────────────────────

    /// <summary>担当件数が最も少ない人事担当者を選ぶ（自動割当て）。</summary>
    private async Task<int?> PickHrOwnerAsync()
    {
        var hrs = await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Hr).Select(a => a.Id).ToListAsync();
        if (hrs.Count == 0) hrs = await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.HrAdmin).Select(a => a.Id).ToListAsync();
        if (hrs.Count == 0) return null;
        var load = await db.Applications.Where(a => a.HrOwnerId != null && a.Status != AppStatus.Contracted && a.Status != AppStatus.Rejected && a.Status != AppStatus.Withdrawn)
            .GroupBy(a => a.HrOwnerId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        return hrs.OrderBy(id => load.FirstOrDefault(l => l.Key == id)?.Count ?? 0).ThenBy(id => id).First();
    }

    private static void Ensure(ReemployApplication app, AppStatus to)
    {
        if (!Transitions.TryGetValue(app.Status, out var allowed) || !allowed.Contains(to))
            throw new WorkflowException($"「{Labels.Of(app.Status)}」から「{Labels.Of(to)}」へは進められません。");
    }

    private void Move(ReemployApplication app, AppStatus to, Account actor, string comment)
    {
        Ensure(app, to);
        var from = app.Status;
        app.PreviousStatus = from;
        app.Status = to;
        app.UpdatedAt = db.Now;
        db.StatusHistories.Add(new StatusHistory { ApplicationId = app.Id, FromStatus = from, ToStatus = to, ActorId = actor.Id, Comment = Trunc(comment, 1000), At = db.Now });
    }

    private Task HistoryAsync(ReemployApplication app, AppStatus from, AppStatus to, Account actor, string comment)
    {
        db.StatusHistories.Add(new StatusHistory { ApplicationId = app.Id, FromStatus = from, ToStatus = to, ActorId = actor.Id, Comment = Trunc(comment, 1000), At = db.Now });
        return Task.CompletedTask;
    }

    private static string Trunc(string s, int n) => s.Length > n ? s[..n] : s;

    public void AuditNote(int? applicationId, string action, string entity, string key, string note)
        => db.AuditLogs.Add(new AuditLog
        {
            ApplicationId = applicationId, Action = action, Entity = entity, EntityKey = key,
            Changes = System.Text.Json.JsonSerializer.Serialize(new { 内容 = note }, Json.Options),
        });

    private async Task NotifyHrAsync(ReemployApplication app, string title, string body, string? template)
    {
        var targets = app.HrOwnerId is { } id
            ? await db.Accounts.Where(a => a.Id == id).ToListAsync()
            : await db.Accounts.Where(a => a.IsActive && (a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin)).ToListAsync();
        _notify.Notify(targets.Select(a => a.Id), title, body, $"/Hr/Application/{app.Id}");
        if (template is not null) foreach (var a in targets) await _notify.MailAsync(template, a, app, "自動");
    }

    private async Task NotifyDeptAsync(ReemployApplication app, string? template, string title, string body)
    {
        var members = await DeptMembersAsync(app.AssignedDepartmentId);
        _notify.Notify(members.Select(a => a.Id), title, body, $"/Dept/Review/{app.Id}");
        if (template is not null) foreach (var a in members) await _notify.MailAsync(template, a, app, "自動");
    }

    /// <summary>Webhook・API で外部に渡す申請の要約（要配慮個人情報は含めない）。</summary>
    public async Task<object> PayloadAsync(ReemployApplication app)
    {
        var emp = app.Employee ?? await db.Employees.AsNoTracking().FirstAsync(e => e.Id == app.EmployeeId);
        var cond = await db.Conditions.AsNoTracking().Include(c => c.Location).Include(c => c.Department)
            .Where(c => c.ApplicationId == app.Id && (c.Status == ConditionStatus.Agreed || c.Status == ConditionStatus.Fixed))
            .OrderByDescending(c => c.Version).FirstOrDefaultAsync();
        return new
        {
            applicationNo = app.ApplicationNo,
            status = app.Status.ToString(),
            statusLabel = Labels.Of(app.Status),
            employeeNo = emp.EmployeeNo,
            name = emp.Name,
            retirementDate = app.RetirementDate.ToString("yyyy-MM-dd"),
            plannedStartDate = app.PlannedStartDate.ToString("yyyy-MM-dd"),
            conditions = cond is null ? null : new
            {
                version = cond.Version,
                status = cond.Status.ToString(),
                contractStart = cond.ContractStart.ToString("yyyy-MM-dd"),
                contractEnd = cond.ContractEnd.ToString("yyyy-MM-dd"),
                workStyle = cond.WorkStyle.ToString(),
                departmentCode = cond.Department?.Code,
                locationCode = cond.Location?.Code,
                daysPerWeek = cond.DaysPerWeek,
                weeklyHours = cond.WeeklyHours,
                wageType = cond.WageType.ToString(),
                baseWage = cond.BaseWage,
                socialInsurance = cond.SocialInsurance == SocialInsurance.Enrolled,
                employmentInsurance = cond.EmploymentInsurance,
            },
            updatedAt = app.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ss+09:00"),
        };
    }
}
