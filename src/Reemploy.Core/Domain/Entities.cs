using System.ComponentModel.DataAnnotations;

namespace Reemploy.Core.Domain;

// ───────────────────────── 組織・人 ─────────────────────────

public class Location
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Name { get; set; } = "";
    /// <summary>国内拠点の都道府県名（最低賃金の判定に使う）。海外拠点は null。</summary>
    [MaxLength(10)] public string? Prefecture { get; set; }
    [MaxLength(2)] public string Country { get; set; } = "JP";
    public bool IsOverseas { get; set; }
    public int SortOrder { get; set; }
}

public class Department
{
    public int Id { get; set; }
    [MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Name { get; set; } = "";
    public int? ParentId { get; set; }
    public Department? Parent { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    /// <summary>再雇用者の受入部署として選択できるか。</summary>
    public bool IsAccepting { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>人事システム（HRIS）から取り込む社員マスタ。</summary>
public class Employee
{
    public int Id { get; set; }
    [MaxLength(20)] public string EmployeeNo { get; set; } = "";
    [MaxLength(60)] public string Name { get; set; } = "";
    [MaxLength(60)] public string Kana { get; set; } = "";
    public DateOnly BirthDate { get; set; }
    public DateOnly HireDate { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [MaxLength(200)] public string Email { get; set; } = "";
    [MaxLength(20)] public string JobGrade { get; set; } = "";
    [MaxLength(60)] public string JobTitle { get; set; } = "";
    /// <summary>定年到達前の月額賃金（基本給＋固定手当）。待遇差・給付見込みの比較に使う。</summary>
    public decimal MonthlySalary { get; set; }
    /// <summary>定年退職日（規程に従い取込時に算出して保存）。</summary>
    public DateOnly RetirementDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}

public class Account
{
    public int Id { get; set; }
    /// <summary>ログイン ID（応募者は社員番号、職員はメールアドレスの @ 前など）。</summary>
    [MaxLength(60)] public string LoginId { get; set; } = "";
    [MaxLength(60)] public string DisplayName { get; set; } = "";
    [MaxLength(200)] public string Email { get; set; } = "";
    [MaxLength(200)] public string PasswordHash { get; set; } = "";
    public AccountRole Role { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>受入部署の承認者（部署長）か。</summary>
    public bool IsDeptApprover { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    /// <summary>招待リンク（初回パスワード設定）のトークンの SHA-256。</summary>
    [MaxLength(64)] public string? InviteTokenHash { get; set; }
    public DateTime? InviteExpiresAt { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Microsoft Entra ID のユーザーのオブジェクト ID（oid）。初回サインイン時にメールアドレスで照合して紐付ける。</summary>
    [MaxLength(64)] public string? EntraObjectId { get; set; }
    public DateTime? EntraLinkedAt { get; set; }
}

/// <summary>受入部署が登録する受入ポスト（社内公募型の募集枠）。</summary>
public class AcceptancePost
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string Description { get; set; } = "";
    [MaxLength(500)] public string RequiredSkills { get; set; } = "";
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    public WorkStyle WorkStyle { get; set; } = WorkStyle.FullTime;
    public int DaysPerWeek { get; set; } = 5;
    public WageType WageType { get; set; } = WageType.Monthly;
    public decimal WageMin { get; set; }
    public decimal WageMax { get; set; }
    public int Headcount { get; set; } = 1;
    public bool IsOpen { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

// ───────────────────────── 申請 ─────────────────────────

public class ReemployApplication
{
    public int Id { get; set; }
    [MaxLength(20)] public string ApplicationNo { get; set; } = "";
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int ApplicantAccountId { get; set; }
    public Account? ApplicantAccount { get; set; }
    public AppStatus Status { get; set; }
    public int? FirstPostId { get; set; }
    public AcceptancePost? FirstPost { get; set; }
    public int? SecondPostId { get; set; }
    public AcceptancePost? SecondPost { get; set; }
    /// <summary>現在審査している受入部署。</summary>
    public int? AssignedDepartmentId { get; set; }
    public Department? AssignedDepartment { get; set; }
    /// <summary>人事の担当者。</summary>
    public int? HrOwnerId { get; set; }
    public Account? HrOwner { get; set; }
    public DateOnly RetirementDate { get; set; }
    /// <summary>再雇用の開始予定日（定年退職日の翌日）。</summary>
    public DateOnly PlannedStartDate { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public bool ElectronicDeliveryConsent { get; set; }
    public DateTime? ElectronicDeliveryConsentAt { get; set; }
    [MaxLength(500)] public string? ClosedReason { get; set; }
    /// <summary>直前の状態（再交渉や差戻しから戻る先の判断用）。</summary>
    public AppStatus? PreviousStatus { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];

    public List<FieldValue> FieldValues { get; set; } = [];
    public List<Deadline> Deadlines { get; set; } = [];
    public List<ConditionSet> Conditions { get; set; } = [];
}

/// <summary>申請ページ・汎用ページの項目定義。必須・選択肢・入力制約・既定の権限を持つ。</summary>
public class FieldDefinition
{
    public int Id { get; set; }
    public FormPage Page { get; set; } = FormPage.Application;
    public int? GenericPageId { get; set; }
    public GenericPage? GenericPage { get; set; }
    [MaxLength(60)] public string Key { get; set; } = "";
    [MaxLength(100)] public string Label { get; set; } = "";
    public FieldType Type { get; set; } = FieldType.Text;
    /// <summary>選択肢（改行区切り）。</summary>
    [MaxLength(4000)] public string Options { get; set; } = "";
    /// <summary>選択肢で「その他」を選んだときに自由記述を併記させるか。</summary>
    public bool AllowOtherText { get; set; }
    public bool Required { get; set; }
    public int? MinLength { get; set; }
    public int? MaxLength { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    [MaxLength(200)] public string? Pattern { get; set; }
    [MaxLength(200)] public string? PatternMessage { get; set; }
    [MaxLength(500)] public string HelpText { get; set; } = "";
    [MaxLength(200)] public string Placeholder { get; set; } = "";
    /// <summary>申請ページのステップ（区分）名。</summary>
    [MaxLength(40)] public string Section { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>要配慮個人情報など（閲覧を監査ログに残す）。</summary>
    public bool IsSensitive { get; set; }
    public bool IsActive { get; set; } = true;
    public FieldAccess DefaultApplicant { get; set; } = FieldAccess.Edit;
    public FieldAccess DefaultDept { get; set; } = FieldAccess.Read;
    public FieldAccess DefaultHr { get; set; } = FieldAccess.Read;

    public IEnumerable<string> OptionList =>
        Options.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>項目×アカウントの個別設定（役割の既定を上書きする）。</summary>
public class FieldAccountSetting
{
    public int Id { get; set; }
    public int FieldDefinitionId { get; set; }
    public FieldDefinition? FieldDefinition { get; set; }
    public int AccountId { get; set; }
    public Account? Account { get; set; }
    public FieldAccess Access { get; set; }
    /// <summary>CSV 出力・データ連携に含めてよいか。</summary>
    public bool CanExport { get; set; } = true;
    /// <summary>この項目の変更履歴を閲覧できるか。</summary>
    public bool CanViewHistory { get; set; } = true;
    [MaxLength(200)] public string Note { get; set; } = "";
}

/// <summary>確認事項の汎用ページ（例: 健康状態の確認、通勤経路、年金・給付の意向）。</summary>
public class GenericPage
{
    public int Id { get; set; }
    [MaxLength(40)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
    /// <summary>入力する役割（応募者 / 受入部署 / 人事）。</summary>
    public AccountRole FillerRole { get; set; } = AccountRole.Applicant;
    /// <summary>この状態以降に表示する。</summary>
    public AppStatus ShowFromStatus { get; set; } = AppStatus.DeptReview;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public List<FieldDefinition> Fields { get; set; } = [];
}

/// <summary>汎用ページ×アカウントの表示設定。</summary>
public class PageAccountSetting
{
    public int Id { get; set; }
    public int GenericPageId { get; set; }
    public GenericPage? GenericPage { get; set; }
    public int AccountId { get; set; }
    public Account? Account { get; set; }
    public bool Visible { get; set; } = true;
}

public class FieldValue
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int FieldDefinitionId { get; set; }
    public FieldDefinition? FieldDefinition { get; set; }
    [MaxLength(8000)] public string Value { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
}

// ───────────────────────── 審査・条件 ─────────────────────────

public class DeptReview
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int Round { get; set; } = 1;
    public int? ReviewerId { get; set; }
    public Account? Reviewer { get; set; }
    public ReviewDecision? Decision { get; set; }
    public int? ScoreSkill { get; set; }
    public int? ScoreMotivation { get; set; }
    public int? ScoreFit { get; set; }
    [MaxLength(2000)] public string Comment { get; set; } = "";
    /// <summary>見送りとする場合の理由（就業規則の解雇・退職事由への該当を記録）。</summary>
    [MaxLength(2000)] public string DeclineReason { get; set; } = "";
    public ReviewStatus Status { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public int? ApproverId { get; set; }
    public Account? Approver { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [MaxLength(1000)] public string ApproverComment { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>勤務条件（版管理）。合意後の変更は必ず新しい版を作り、旧版は Superseded として残す。</summary>
public class ConditionSet
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int Version { get; set; }
    public ConditionOrigin Origin { get; set; }
    public ConditionStatus Status { get; set; }
    [MaxLength(1000)] public string ChangeReason { get; set; } = "";

    // 契約期間・更新
    public WorkStyle WorkStyle { get; set; } = WorkStyle.FullTime;
    public DateOnly ContractStart { get; set; }
    public DateOnly ContractEnd { get; set; }
    public bool Renewable { get; set; } = true;
    [MaxLength(500)] public string RenewalCriteria { get; set; } = "";
    public bool HasRenewalCap { get; set; } = true;
    [MaxLength(200)] public string RenewalCapDetail { get; set; } = "";
    /// <summary>更新上限を新設・短縮した場合の事前説明（日時・方法）。</summary>
    [MaxLength(500)] public string RenewalCapExplanation { get; set; } = "";

    // 就業場所・業務（雇入れ直後と変更の範囲）
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [MaxLength(200)] public string WorkplaceInitial { get; set; } = "";
    [MaxLength(300)] public string WorkplaceScope { get; set; } = "";
    [MaxLength(500)] public string DutiesInitial { get; set; } = "";
    [MaxLength(500)] public string DutiesScope { get; set; } = "";
    [MaxLength(60)] public string Position { get; set; } = "";
    public DutySameness DutySameness { get; set; } = DutySameness.PartlyChanged;

    // 労働時間・休日
    [MaxLength(5)] public string StartTime { get; set; } = "09:00";
    [MaxLength(5)] public string EndTime { get; set; } = "17:30";
    public int BreakMinutes { get; set; } = 60;
    public int DaysPerWeek { get; set; } = 5;
    [MaxLength(200)] public string Holidays { get; set; } = "土日祝日、年末年始（会社カレンダーによる）";
    public bool Overtime { get; set; }

    // 賃金
    public WageType WageType { get; set; } = WageType.Monthly;
    public decimal BaseWage { get; set; }
    [MaxLength(300)] public string Allowances { get; set; } = "";
    [MaxLength(300)] public string Bonus { get; set; } = "";
    [MaxLength(100)] public string PayDay { get; set; } = "毎月末日締め、翌月25日払い";
    [MaxLength(300)] public string RetirementAllowance { get; set; } = "なし";
    /// <summary>年次有給休暇の勤続年数を定年前から通算するか。</summary>
    public bool AnnualLeaveContinued { get; set; } = true;

    // 社会保険・明示事項
    public SocialInsurance SocialInsurance { get; set; } = SocialInsurance.Enrolled;
    public bool EmploymentInsurance { get; set; } = true;
    public bool SameDayReacquisition { get; set; } = true;
    /// <summary>第二種計画認定による無期転換特例を適用するか。</summary>
    public bool SpecialMeasureApplied { get; set; } = true;
    /// <summary>待遇差の説明を求めることができる旨を明示したか（2026-10-01 施行）。</summary>
    public bool ExplanationRightNotified { get; set; } = true;
    [MaxLength(2000)] public string TreatmentDifferenceReason { get; set; } = "";
    /// <summary>70 歳までの就業確保措置の種類（65 歳超に及ぶ場合）。</summary>
    [MaxLength(100)] public string Over65Measure { get; set; } = "";
    [MaxLength(1000)] public string OtherTerms { get; set; } = "";

    /// <summary>試算用: 老齢厚生年金の基本月額（本人申告）。</summary>
    public decimal? PensionMonthly { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? FixedAt { get; set; }
    public DateTime? AgreedAt { get; set; }

    public List<WageItem> WageItems { get; set; } = [];

    public decimal WeeklyHours => Math.Round(DailyMinutes * DaysPerWeek / 60m, 2);
    public int DailyMinutes
    {
        get
        {
            if (!TimeOnly.TryParse(StartTime, out var s) || !TimeOnly.TryParse(EndTime, out var e)) return 0;
            return Math.Max(0, (int)(e - s).TotalMinutes - BreakMinutes);
        }
    }
}

/// <summary>賃金項目ごとの比較（定年前との比較・性質と目的・差の理由）。</summary>
public class WageItem
{
    public int Id { get; set; }
    public int ConditionSetId { get; set; }
    public ConditionSet? ConditionSet { get; set; }
    public int SortOrder { get; set; }
    [MaxLength(60)] public string Name { get; set; } = "";
    public decimal BeforeAmount { get; set; }
    public decimal AfterAmount { get; set; }
    [MaxLength(300)] public string Purpose { get; set; } = "";
    [MaxLength(500)] public string DifferenceReason { get; set; } = "";
}

/// <summary>説明・交渉の記録（待遇差の説明、更新上限の説明、条件交渉の経緯など）。</summary>
public class ExplanationRecord
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int? ConditionSetId { get; set; }
    [MaxLength(40)] public string Kind { get; set; } = "";
    public DateTime HeldAt { get; set; }
    [MaxLength(60)] public string Method { get; set; } = "";
    [MaxLength(200)] public string Materials { get; set; } = "";
    [MaxLength(2000)] public string Content { get; set; } = "";
    public int RecordedById { get; set; }
    public Account? RecordedBy { get; set; }
    public DateTime RecordedAt { get; set; }
}

public class ComplianceCheck
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int ConditionSetId { get; set; }
    public int Round { get; set; }
    [MaxLength(40)] public string RuleCode { get; set; } = "";
    public CheckCategory Category { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    [MaxLength(300)] public string Basis { get; set; } = "";
    public CheckResult AutoResult { get; set; }
    [MaxLength(1000)] public string AutoMessage { get; set; } = "";
    /// <summary>人事担当者の最終判断（自動判定を確認・上書き）。</summary>
    public CheckResult? FinalResult { get; set; }
    [MaxLength(1000)] public string ReviewerComment { get; set; } = "";
    public int? CheckedById { get; set; }
    public DateTime? CheckedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Memorandum
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int ConditionSetId { get; set; }
    public ConditionSet? ConditionSet { get; set; }
    public int Revision { get; set; }
    public MemoStatus Status { get; set; }
    [MaxLength(1000)] public string Preface { get; set; } = "";
    public DateTime? SentAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    [MaxLength(60)] public string? RespondIp { get; set; }
    [MaxLength(300)] public string? RespondUserAgent { get; set; }
    [MaxLength(64)] public string ContentHash { get; set; } = "";
    [MaxLength(2000)] public string DisputeComment { get; set; } = "";
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<MemorandumClause> Clauses { get; set; } = [];
}

public class MemorandumClause
{
    public int Id { get; set; }
    public int MemorandumId { get; set; }
    public int Order { get; set; }
    [MaxLength(100)] public string Heading { get; set; } = "";
    [MaxLength(2000)] public string Text { get; set; } = "";
    public bool? Confirmed { get; set; }
    [MaxLength(1000)] public string ApplicantComment { get; set; } = "";
}

public class IssuedDocument
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int ConditionSetId { get; set; }
    public DocType DocType { get; set; }
    [MaxLength(30)] public string DocNo { get; set; } = "";
    [MaxLength(100)] public string Title { get; set; } = "";
    public string Html { get; set; } = "";
    /// <summary>DOCX を作るための構造化本文（JSON）。</summary>
    public string BlocksJson { get; set; } = "";
    [MaxLength(64)] public string ContentHash { get; set; } = "";
    public DocStatus Status { get; set; }
    public DateTime IssuedAt { get; set; }
    public int IssuedById { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateOnly RetentionUntil { get; set; }
    public int? SupersededById { get; set; }
}

public class Renegotiation
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int FromVersion { get; set; }
    public int? ToVersion { get; set; }
    [MaxLength(40)] public string Category { get; set; } = "";
    [MaxLength(2000)] public string Reason { get; set; } = "";
    public int RequestedById { get; set; }
    public Account? RequestedBy { get; set; }
    public RenegotiationStatus Status { get; set; }
    public AppStatus ReturnStatus { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    [MaxLength(1000)] public string Outcome { get; set; } = "";
}

// ───────────────────────── 期限 ─────────────────────────

public class Deadline
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public DeadlineStage Stage { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly OriginalDueDate { get; set; }
    public bool AutoSet { get; set; } = true;
    public DateTime? CompletedAt { get; set; }
    [MaxLength(500)] public string ChangeReason { get; set; } = "";
    public int? ChangedById { get; set; }
    public DateTime? LastRemindedAt { get; set; }
    public int RemindCount { get; set; }
    /// <summary>定年日までの日程に収まらず圧縮した場合 true。</summary>
    public bool Compressed { get; set; }
}

public class DeadlineRule
{
    public int Id { get; set; }
    public DeadlineStage Stage { get; set; }
    [MaxLength(40)] public string Name { get; set; } = "";
    public DeadlineBase Base { get; set; }
    /// <summary>基準日からの日数（RetirementDate 基準は負数で「定年日の N 日前」）。</summary>
    public int Days { get; set; }
    public bool BusinessDays { get; set; } = true;
    public RecipientKind Responsible { get; set; }
    public int SortOrder { get; set; }
}

public class CompanyHoliday
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    [MaxLength(60)] public string Name { get; set; } = "";
}

// ───────────────────────── 記録 ─────────────────────────

public class StatusHistory
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public AppStatus? FromStatus { get; set; }
    public AppStatus ToStatus { get; set; }
    public int? ActorId { get; set; }
    public Account? Actor { get; set; }
    [MaxLength(1000)] public string Comment { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>変更履歴（監査ログ）。直前の行のハッシュを含めて連鎖させ、改ざんを検出できるようにする。</summary>
public class AuditLog
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public int? ActorId { get; set; }
    [MaxLength(60)] public string ActorName { get; set; } = "";
    [MaxLength(40)] public string Action { get; set; } = "";
    [MaxLength(60)] public string Entity { get; set; } = "";
    [MaxLength(40)] public string EntityKey { get; set; } = "";
    public int? ApplicationId { get; set; }
    public string Changes { get; set; } = "";
    [MaxLength(60)] public string Ip { get; set; } = "";
    [MaxLength(64)] public string PrevHash { get; set; } = "";
    [MaxLength(64)] public string Hash { get; set; } = "";
}

// ───────────────────────── チャット ─────────────────────────

public class ChatThread
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    [MaxLength(100)] public string Title { get; set; } = "";
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsClosed { get; set; }
    public List<ChatParticipant> Participants { get; set; } = [];
}

public class ChatParticipant
{
    public int Id { get; set; }
    public int ThreadId { get; set; }
    public ChatThread? Thread { get; set; }
    public int AccountId { get; set; }
    public Account? Account { get; set; }
    public DateTime AddedAt { get; set; }
    public int LastReadMessageId { get; set; }
}

public class ChatMessage
{
    public int Id { get; set; }
    public int ThreadId { get; set; }
    public int SenderId { get; set; }
    public Account? Sender { get; set; }
    [MaxLength(4000)] public string Body { get; set; } = "";
    public DateTime SentAt { get; set; }
    [MaxLength(200)] public string? AttachmentName { get; set; }
    [MaxLength(100)] public string? AttachmentType { get; set; }
    public byte[]? AttachmentData { get; set; }
}

// ───────────────────────── 通知・自動化・連携 ─────────────────────────

public class Notification
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(1000)] public string Body { get; set; } = "";
    [MaxLength(300)] public string Link { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

public class MailTemplate
{
    public int Id { get; set; }
    [MaxLength(40)] public string Code { get; set; } = "";
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(200)] public string Subject { get; set; } = "";
    [MaxLength(4000)] public string Body { get; set; } = "";
    [MaxLength(300)] public string Purpose { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}

public class MailLog
{
    public int Id { get; set; }
    [MaxLength(200)] public string To { get; set; } = "";
    [MaxLength(200)] public string Subject { get; set; } = "";
    [MaxLength(8000)] public string Body { get; set; } = "";
    [MaxLength(40)] public string TemplateCode { get; set; } = "";
    public int? ApplicationId { get; set; }
    public int? AccountId { get; set; }
    public MailStatus Status { get; set; }
    [MaxLength(20)] public string Trigger { get; set; } = "";
    [MaxLength(1000)] public string Error { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

public class AutomationRule
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    public AutomationKind Kind { get; set; }
    public DeadlineStage? Stage { get; set; }
    /// <summary>期限の何日前から催促するか（OverdueEscalation は超過後の日数）。</summary>
    public int Days { get; set; }
    /// <summary>同じ相手に再送するまでの間隔（日）。</summary>
    public int IntervalDays { get; set; } = 2;
    [MaxLength(40)] public string TemplateCode { get; set; } = "";
    public RecipientKind Recipient { get; set; }
    /// <summary>StatusNotify の対象状態。</summary>
    public AppStatus? OnStatus { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime? LastRunAt { get; set; }
    public int SortOrder { get; set; }
}

public class WebhookEndpoint
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(500)] public string Url { get; set; } = "";
    [MaxLength(100)] public string Secret { get; set; } = "";
    /// <summary>購読するイベント（カンマ区切り、* で全件）。</summary>
    [MaxLength(500)] public string Events { get; set; } = "*";
    public bool IsEnabled { get; set; } = true;
}

public class WebhookDelivery
{
    public long Id { get; set; }
    public int EndpointId { get; set; }
    public WebhookEndpoint? Endpoint { get; set; }
    [MaxLength(60)] public string Event { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public MailStatus Status { get; set; }
    public int? ResponseCode { get; set; }
    [MaxLength(1000)] public string Error { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
}

public class ApiKey
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(12)] public string Prefix { get; set; } = "";
    [MaxLength(64)] public string KeyHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

public class IntegrationRun
{
    public int Id { get; set; }
    [MaxLength(40)] public string Kind { get; set; } = "";
    public DateTime At { get; set; }
    public int? ById { get; set; }
    public int Rows { get; set; }
    public int Errors { get; set; }
    [MaxLength(4000)] public string Summary { get; set; } = "";
}

public class MinimumWage
{
    public int Id { get; set; }
    [MaxLength(10)] public string Prefecture { get; set; } = "";
    public int Amount { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    [MaxLength(300)] public string Source { get; set; } = "";
}

public class Setting
{
    [Key, MaxLength(60)] public string Key { get; set; } = "";
    [MaxLength(1000)] public string Value { get; set; } = "";
    [MaxLength(300)] public string Description { get; set; } = "";
    [MaxLength(40)] public string Group { get; set; } = "";
}

public class Counter
{
    [Key, MaxLength(40)] public string Key { get; set; } = "";
    public int Value { get; set; }
}

// ───────────────────────── マッチング ─────────────────────────

/// <summary>合う受入ポストが無い応募について、人事が受入部署へ送る検討依頼。</summary>
public class ConsiderationRequest
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    [MaxLength(4000)] public string Message { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public int RequestedById { get; set; }
    public Account? RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; }
    public ConsiderationStatus Status { get; set; }
    [MaxLength(2000)] public string Response { get; set; } = "";
    public int? RespondedById { get; set; }
    public Account? RespondedBy { get; set; }
    public DateTime? RespondedAt { get; set; }
}

/// <summary>受入部署が、自部署のポストに合う応募者について人事へ伝えた受入の意向。</summary>
public class DeptInterest
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReemployApplication? Application { get; set; }
    public int? PostId { get; set; }
    public AcceptancePost? Post { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int AccountId { get; set; }
    public Account? Account { get; set; }
    [MaxLength(1000)] public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
