using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Hr;

/// <summary>人事用の申請詳細（ドリルダウン）。タブごとに必要なデータだけを読む。</summary>
public class ApplicationModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "overview";
    [BindProperty(SupportsGet = true)] public int? V { get; set; }

    public ReemployApplication App { get; set; } = null!;
    public Employee Emp => App.Employee!;
    public List<Deadline> Deadlines { get; set; } = [];
    public List<StatusHistory> History { get; set; } = [];
    public FieldPolicy Policy { get; set; } = null!;
    public PolicySettings Settings { get; set; } = null!;
    public DateOnly Today => Db.Today;
    public Dictionary<string, int> Badges { get; set; } = [];

    // タブ別
    public List<(FieldDefinition F, string? V, EffectiveAccess A)> Answers { get; set; } = [];
    public List<(GenericPage Page, List<FieldDefinition> Fields)> GPages { get; set; } = [];
    public Dictionary<string, string?> Values { get; set; } = [];
    public List<DeptReview> Reviews { get; set; } = [];
    public List<Department> Departments { get; set; } = [];
    public List<Account> HrAccounts { get; set; } = [];
    public List<ConditionSet> Conditions { get; set; } = [];
    public ConditionSet? Cond { get; set; }
    public ConditionSet? PrevCond { get; set; }
    public List<Location> Locations { get; set; } = [];
    public List<ExplanationRecord> Explanations { get; set; } = [];
    public List<ComplianceCheck> Checks { get; set; } = [];
    public int CheckRound { get; set; }
    public List<int> Rounds { get; set; } = [];
    public List<Memorandum> Memos { get; set; } = [];
    public List<IssuedDocument> Docs { get; set; } = [];
    public List<Renegotiation> Renegotiations { get; set; } = [];
    public List<MailLog> Mails { get; set; } = [];
    public List<MailTemplate> Templates { get; set; } = [];
    public List<(ChatThread Thread, int Unread, ChatMessage? Last)> Threads { get; set; } = [];
    public List<Account> ChatCandidates { get; set; } = [];
    public int ThreadCountAll { get; set; }
    public List<AuditLog> Audit { get; set; } = [];
    public Dictionary<int, string> AccountNames { get; set; } = [];

    private async Task<bool> LoadAsync()
    {
        await LoadMeAsync();
        var app = await Db.Applications.Include(a => a.Employee!).ThenInclude(e => e.Department).Include(a => a.Employee!).ThenInclude(e => e.Location)
            .Include(a => a.AssignedDepartment).Include(a => a.HrOwner).Include(a => a.FirstPost!).ThenInclude(p => p.Department)
            .Include(a => a.SecondPost!).ThenInclude(p => p.Department).FirstOrDefaultAsync(a => a.Id == Id);
        if (app is null) return false;
        App = app;
        Settings = await PolicySettings.LoadAsync(Db);
        Policy = await FieldPolicy.ForAsync(Db, Me);
        Deadlines = await Db.Deadlines.Where(d => d.ApplicationId == Id).OrderBy(d => d.Stage).ToListAsync();
        History = await Db.StatusHistories.Include(h => h.Actor).Where(h => h.ApplicationId == Id).OrderByDescending(h => h.Id).ToListAsync();
        Badges["compliance"] = await Db.ComplianceChecks.Where(c => c.ApplicationId == Id && c.Round == Db.ComplianceChecks.Where(x => x.ApplicationId == Id).Max(x => x.Round))
            .CountAsync(c => c.FinalResult == null || c.FinalResult == CheckResult.Ng || c.FinalResult == CheckResult.Warn);
        Badges["reneg"] = await Db.Renegotiations.CountAsync(r => r.ApplicationId == Id && r.Status == RenegotiationStatus.Open);
        Badges["chat"] = (await new ChatService(Db).ThreadsForAsync(Me.Id, Id)).Sum(t => t.Unread);
        HrAccounts = await Db.Accounts.Where(a => a.IsActive && (a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin)).OrderBy(a => a.DisplayName).ToListAsync();
        Departments = await Db.Departments.Where(d => d.IsActive && d.IsAccepting).OrderBy(d => d.SortOrder).ToListAsync();

        switch (Tab)
        {
            case "answers":
            case "pages":
                await LoadFieldsAsync();
                break;
            case "review":
                Reviews = await Db.DeptReviews.Include(r => r.Department).Include(r => r.Reviewer).Include(r => r.Approver).Where(r => r.ApplicationId == Id).OrderByDescending(r => r.Round).ToListAsync();
                break;
            case "conditions":
                Conditions = await Db.Conditions.Include(c => c.WageItems).Include(c => c.Location).Include(c => c.Department).Where(c => c.ApplicationId == Id).OrderByDescending(c => c.Version).ToListAsync();
                Cond = V is null ? Conditions.FirstOrDefault() : Conditions.FirstOrDefault(c => c.Version == V);
                PrevCond = Cond is null ? null : Conditions.Where(c => c.Version < Cond.Version).OrderByDescending(c => c.Version).FirstOrDefault();
                Locations = await Db.Locations.OrderBy(l => l.SortOrder).ToListAsync();
                Explanations = await Db.Explanations.Include(e => e.RecordedBy).Where(e => e.ApplicationId == Id).OrderByDescending(e => e.HeldAt).ToListAsync();
                break;
            case "compliance":
                Rounds = await Db.ComplianceChecks.Where(c => c.ApplicationId == Id).Select(c => c.Round).Distinct().OrderByDescending(r => r).ToListAsync();
                CheckRound = V ?? Rounds.FirstOrDefault();
                Checks = await Db.ComplianceChecks.Where(c => c.ApplicationId == Id && c.Round == CheckRound).OrderBy(c => c.RuleCode).ToListAsync();
                Cond = await new Workflow(Db).CurrentDraftConditionAsync(Id);
                break;
            case "memo":
                Memos = await Db.Memoranda.Include(m => m.Clauses).Where(m => m.ApplicationId == Id).OrderByDescending(m => m.Revision).ToListAsync();
                break;
            case "docs":
                Docs = await Db.Documents.Where(d => d.ApplicationId == Id).OrderByDescending(d => d.Status == DocStatus.Issued).ThenByDescending(d => d.IssuedAt).ThenBy(d => d.DocType).ToListAsync();
                break;
            case "reneg":
                Renegotiations = await Db.Renegotiations.Include(r => r.RequestedBy).Where(r => r.ApplicationId == Id).OrderByDescending(r => r.Id).ToListAsync();
                Conditions = await Db.Conditions.Include(c => c.WageItems).Where(c => c.ApplicationId == Id).OrderBy(c => c.Version).ToListAsync();
                break;
            case "deadlines":
                Mails = await Db.MailLogs.Where(m => m.ApplicationId == Id).OrderByDescending(m => m.Id).Take(50).ToListAsync();
                Templates = await Db.MailTemplates.Where(t => t.IsActive).OrderBy(t => t.Code).ToListAsync();
                break;
            case "chat":
                var chat = new ChatService(Db);
                Threads = await chat.ThreadsForAsync(Me.Id, Id);
                ThreadCountAll = await Db.ChatThreads.CountAsync(t => t.ApplicationId == Id);
                ChatCandidates = await chat.AllowedParticipantsAsync(App);
                break;
            case "history":
                Audit = await Db.AuditLogs.Where(l => l.ApplicationId == Id).OrderByDescending(l => l.Id).Take(400).ToListAsync();
                await LoadFieldsAsync();
                break;
        }
        AccountNames = await Db.Accounts.ToDictionaryAsync(a => a.Id, a => a.DisplayName);
        return true;
    }

    private async Task LoadFieldsAsync()
    {
        var values = await Db.FieldValues.AsNoTracking().Where(v => v.ApplicationId == Id).ToListAsync();
        var fields = await Db.Fields.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.SortOrder).ToListAsync();
        Answers = fields.Where(f => f.Page == FormPage.Application).Select(f => (f, values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value, Policy.For(f)))
            .Where(x => x.Item3.Visible).ToList();
        foreach (var p in await Db.GenericPages.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync())
        {
            if (!Policy.PageVisible(p)) continue;
            var pf = fields.Where(f => f.GenericPageId == p.Id && Policy.For(f).Visible).ToList();
            if (pf.Count > 0) GPages.Add((p, pf));
        }
        Values = fields.ToDictionary(f => f.Key, f => values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value);
        if (Tab == "answers")
        {
            var sensitive = Answers.Where(a => a.F.IsSensitive && a.A.CanRead && !string.IsNullOrEmpty(a.V)).Select(a => a.F.Label).ToList();
            if (sensitive.Count > 0)
            {
                Db.AuditLogs.Add(new AuditLog { ApplicationId = Id, Action = "VIEW_SENSITIVE", Entity = "FieldValue", EntityKey = Id.ToString(), Changes = JsonSerializer.Serialize(new { 項目 = sensitive }, Json.Options) });
                await Db.SaveChangesAsync();
            }
        }
    }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    private IActionResult Back(string? tab = null, int? v = null) => RedirectToPage(new { id = Id, tab = tab ?? Tab, v });
    private Workflow Wf => new(Db);

    // ───── 概要・割当て ─────
    public async Task<IActionResult> OnPostOwnerAsync(int ownerId)
    { await LoadMeAsync(); return await Run(() => Wf.ChangeHrOwnerAsync(Id, Me, ownerId), "人事担当者を変更しました。", () => Back("overview")); }

    public async Task<IActionResult> OnPostAssignAsync(int departmentId, string reason)
    { await LoadMeAsync(); return await Run(() => Wf.AssignDepartmentAsync(Id, Me, departmentId, reason ?? ""), "受入部署を変更し、審査を依頼しました。", () => Back("review")); }

    public async Task<IActionResult> OnPostRejectAsync(string reason)
    { await LoadMeAsync(); return await Run(() => Wf.RejectAsync(Id, Me, reason ?? ""), "見送りとしました。", () => Back("overview")); }

    public async Task<IActionResult> OnPostWithdrawAsync(string reason)
    { await LoadMeAsync(); return await Run(() => Wf.WithdrawAsync(Id, Me, reason ?? ""), "取下げとして記録しました。", () => Back("overview")); }

    // ───── 汎用ページ（人事入力分） ─────
    public async Task<IActionResult> OnPostPageAsync(int pageId)
    {
        await LoadMeAsync();
        var fields = await Db.Fields.Where(f => f.GenericPageId == pageId && f.IsActive).ToListAsync();
        var input = FormBinding.Read(Request.Form, fields);
        return await Run(async () =>
        {
            var errors = await Wf.SaveFieldsAsync(Id, Me, input, FormPage.General, pageId, validate: true);
            if (errors.Count > 0) throw new WorkflowException(string.Join(" / ", errors.Values));
        }, "保存しました。", () => Back("pages"));
    }

    // ───── 勤務条件 ─────
    public async Task<IActionResult> OnPostConditionAsync(int conditionId)
    {
        await LoadMeAsync();
        var f = Request.Form;
        DateOnly D(string k, DateOnly fallback) => DateOnly.TryParse(f[k], CultureInfo.InvariantCulture, out var d) ? d : fallback;
        decimal M(string k) => decimal.TryParse(f[k].ToString().Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var m) ? m : 0;
        var names = f["w_name"]; var before = f["w_before"]; var after = f["w_after"]; var purpose = f["w_purpose"]; var reason = f["w_reason"];
        var items = new List<WageItem>();
        for (var i = 0; i < names.Count; i++)
        {
            decimal.TryParse(before[i]?.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var b);
            decimal.TryParse(after[i]?.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var a);
            items.Add(new WageItem { Name = names[i] ?? "", BeforeAmount = b, AfterAmount = a, Purpose = purpose[i] ?? "", DifferenceReason = reason[i] ?? "" });
        }
        return await Run(() => Wf.UpdateConditionAsync(conditionId, Me, c =>
        {
            c.WorkStyle = Enum.TryParse<WorkStyle>(f["WorkStyle"], out var ws) ? ws : c.WorkStyle;
            c.ContractStart = D("ContractStart", c.ContractStart);
            c.ContractEnd = D("ContractEnd", c.ContractEnd);
            c.Renewable = f["Renewable"] == "true";
            c.RenewalCriteria = f["RenewalCriteria"].ToString().Trim();
            c.HasRenewalCap = f["HasRenewalCap"] == "true";
            c.RenewalCapDetail = f["RenewalCapDetail"].ToString().Trim();
            c.RenewalCapExplanation = f["RenewalCapExplanation"].ToString().Trim();
            c.DepartmentId = int.TryParse(f["DepartmentId"], out var dep) ? dep : c.DepartmentId;
            c.LocationId = int.TryParse(f["LocationId"], out var loc) ? loc : c.LocationId;
            c.WorkplaceInitial = f["WorkplaceInitial"].ToString().Trim();
            c.WorkplaceScope = f["WorkplaceScope"].ToString().Trim();
            c.DutiesInitial = f["DutiesInitial"].ToString().Trim();
            c.DutiesScope = f["DutiesScope"].ToString().Trim();
            c.Position = f["Position"].ToString().Trim();
            c.DutySameness = Enum.TryParse<DutySameness>(f["DutySameness"], out var ds) ? ds : c.DutySameness;
            c.StartTime = f["StartTime"].ToString();
            c.EndTime = f["EndTime"].ToString();
            c.BreakMinutes = int.TryParse(f["BreakMinutes"], out var br) ? Math.Clamp(br, 0, 180) : c.BreakMinutes;
            c.DaysPerWeek = int.TryParse(f["DaysPerWeek"], out var dw) ? Math.Clamp(dw, 1, 6) : c.DaysPerWeek;
            c.Holidays = f["Holidays"].ToString().Trim();
            c.Overtime = f["Overtime"] == "true";
            c.WageType = Enum.TryParse<WageType>(f["WageType"], out var wt) ? wt : c.WageType;
            c.BaseWage = M("BaseWage");
            c.Allowances = f["Allowances"].ToString().Trim();
            c.Bonus = f["Bonus"].ToString().Trim();
            c.PayDay = f["PayDay"].ToString().Trim();
            c.RetirementAllowance = f["RetirementAllowance"].ToString().Trim();
            c.AnnualLeaveContinued = f["AnnualLeaveContinued"] == "true";
            c.SocialInsurance = f["SocialInsurance"] == "Enrolled" ? SocialInsurance.Enrolled : SocialInsurance.NotEnrolled;
            c.EmploymentInsurance = f["EmploymentInsurance"] == "true";
            c.SameDayReacquisition = f["SameDayReacquisition"] == "true";
            c.SpecialMeasureApplied = f["SpecialMeasureApplied"] == "true";
            c.ExplanationRightNotified = f["ExplanationRightNotified"] == "true";
            c.TreatmentDifferenceReason = f["TreatmentDifferenceReason"].ToString().Trim();
            c.Over65Measure = f["Over65Measure"].ToString().Trim();
            c.OtherTerms = f["OtherTerms"].ToString().Trim();
            c.PensionMonthly = decimal.TryParse(f["PensionMonthly"], NumberStyles.Number, CultureInfo.InvariantCulture, out var pm) && pm > 0 ? pm : null;
        }, items), "勤務条件を保存しました。内容を変えた場合は、法令・規程チェックを再実行してください。", () => Back("conditions"));
    }

    public async Task<IActionResult> OnPostExplanationAsync(string kind, string heldAt, string method, string materials, string content)
    {
        await LoadMeAsync();
        var at = DateTime.TryParse(heldAt, CultureInfo.InvariantCulture, out var d) ? d : Db.Now;
        return await Run(() => Wf.AddExplanationAsync(Id, Me, kind ?? "", at, method ?? "", materials ?? "", content ?? ""), "説明・交渉の記録を追加しました。", () => Back("conditions"));
    }

    // ───── 法令・規程チェック ─────
    public async Task<IActionResult> OnPostRunCheckAsync()
    { await LoadMeAsync(); return await Run(() => Wf.RunComplianceAsync(Id, Me), "法令・規程チェックを実行しました。「要確認」「目視確認」の項目に最終判断を付けてください。", () => Back("compliance")); }

    public async Task<IActionResult> OnPostJudgeAsync(int checkId, CheckResult result, string comment)
    { await LoadMeAsync(); return await Run(() => Wf.SetCheckResultAsync(checkId, Me, result, comment ?? ""), "最終判断を記録しました。", () => Back("compliance")); }

    public async Task<IActionResult> OnPostCompleteCheckAsync()
    { await LoadMeAsync(); return await Run(() => Wf.CompleteHrCheckAsync(Id, Me), "人事確認を完了しました。覚書の案を作成したので、内容を確認して本人へ送付してください。", () => Back("memo")); }

    public async Task<IActionResult> OnPostReturnDeptAsync(string comment)
    { await LoadMeAsync(); return await Run(() => Wf.ReturnToDeptAsync(Id, Me, comment ?? ""), "受入部署へ差し戻しました。", () => Back("overview")); }

    // ───── 覚書 ─────
    public async Task<IActionResult> OnPostClauseAsync(int clauseId, string heading, string text)
    { await LoadMeAsync(); return await Run(() => Wf.UpdateMemoClauseAsync(clauseId, Me, heading ?? "", text ?? ""), "条項を更新しました。", () => Back("memo")); }

    public async Task<IActionResult> OnPostSendMemoAsync()
    { await LoadMeAsync(); return await Run(() => Wf.SendMemoAsync(Id, Me), "覚書を本人へ送付しました。", () => Back("memo")); }

    public async Task<IActionResult> OnPostReviseAsync(bool changeConditions, string reason)
    {
        await LoadMeAsync();
        return await Run(() => Wf.ReviseAfterDisputeAsync(Id, Me, changeConditions, reason ?? ""),
            changeConditions ? "勤務条件の新しい版を作成し、人事確認に戻しました。" : "覚書の新しい版を作成しました。文言を修正して再送付してください。",
            () => Back(changeConditions ? "conditions" : "memo"));
    }

    // ───── 書類 ─────
    public async Task<IActionResult> OnPostIssueAsync()
    { await LoadMeAsync(); return await Run(() => Wf.IssueDocumentsAsync(Id, Me), "契約書類一式を発行し、本人に通知しました。", () => Back("docs")); }

    public async Task<IActionResult> OnPostReceiptAsync(int docId)
    { await LoadMeAsync(); return await Run(() => Wf.ConfirmReceiptAsync(docId, Me), "書面での受領を代理で記録しました。", () => Back("docs")); }

    // ───── 再交渉 ─────
    public async Task<IActionResult> OnPostRenegotiateAsync(string category, string reason)
    { await LoadMeAsync(); return await Run(() => Wf.OpenRenegotiationAsync(Id, Me, category ?? "", reason ?? ""), "再交渉を開始しました。", () => Back("reneg")); }

    public async Task<IActionResult> OnPostRenegDraftAsync()
    { await LoadMeAsync(); return await Run(() => Wf.StartRenegotiationDraftAsync(Id, Me), "新しい版の勤務条件を作成しました。変更内容を入力してください。", () => Back("conditions")); }

    public async Task<IActionResult> OnPostRenegCancelAsync(string outcome)
    { await LoadMeAsync(); return await Run(() => Wf.CancelRenegotiationAsync(Id, Me, outcome ?? ""), "再交渉を取りやめ、現行条件を維持しました。", () => Back("reneg")); }

    // ───── 期限・催促 ─────
    public async Task<IActionResult> OnPostDeadlineAsync(int deadlineId, string due, string reason)
    {
        await LoadMeAsync();
        if (!DateOnly.TryParse(due, CultureInfo.InvariantCulture, out var d)) { FlashError = "期限の日付を入力してください。"; return Back("deadlines"); }
        return await Run(async () => { await new DeadlineService(Db).ChangeAsync(deadlineId, d, reason ?? ""); await Db.SaveChangesAsync(); }, "期限を変更しました（変更理由は履歴に残ります）。", () => Back("deadlines"));
    }

    public async Task<IActionResult> OnPostRecalcAsync()
    {
        await LoadMeAsync();
        var stage = DeadlineService.CurrentStage(App?.Status ?? (await Db.Applications.FirstAsync(a => a.Id == Id)).Status) ?? DeadlineStage.DeptReview;
        return await Run(async () =>
        {
            var app = await Db.Applications.FirstAsync(a => a.Id == Id);
            await new DeadlineService(Db).ApplyAsync(app, Db.Today, stage, "期限ルールで再計算（手動実行）");
            await Db.SaveChangesAsync();
        }, "今日を起点に、現在の工程以降の期限をルールどおり再計算しました。", () => Back("deadlines"));
    }

    public async Task<IActionResult> OnPostRemindAsync(string template, RecipientKind recipient)
    {
        await LoadMeAsync();
        var n = 0;
        return await Run(async () => { n = await new AutomationRunner(Db).SendManualAsync([Id], template, recipient); }, "催促メールを送信待ちに登録しました。", () => Back("deadlines"));
    }

    // ───── チャット ─────
    public async Task<IActionResult> OnPostThreadAsync(string title)
    {
        await LoadMeAsync();
        var ids = Request.Form["participants"].Select(v => int.TryParse(v, out var i) ? i : 0).Where(i => i > 0).ToList();
        ChatThread? t = null;
        var result = await Run(async () => { t = await new ChatService(Db).CreateAsync(Id, Me, title ?? "", ids); }, "スレッドを作成しました。", () => Back("chat"));
        return t is null ? result : Redirect($"/Chat/Thread/{t.Id}");
    }

    // ───── 表示用 ─────
    public string Name(int? id) => id is { } i && AccountNames.TryGetValue(i, out var n) ? n : "システム";
    public Deadline? CurrentDeadline => DeadlineService.CurrentStage(App.Status) is { } s ? Deadlines.FirstOrDefault(d => d.Stage == s) : null;
    public FieldInputModel Input(FieldDefinition f) => new(f, Values.GetValueOrDefault(f.Key), Policy.For(f), null);
    public bool CanEditCond(ConditionSet c) => c.Status == ConditionStatus.Draft && App.Status is AppStatus.HrCheck or AppStatus.DeptReview or AppStatus.DeptApproval;
}
