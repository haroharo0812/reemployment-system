namespace Reemploy.Core.Domain;

/// <summary>アカウントの役割。画面（管理画面）の出し分けと既定の項目権限に使う。</summary>
public enum AccountRole
{
    Applicant = 1,   // 再雇用応募者（定年到達予定の社員）
    Dept = 2,        // 受入部署
    Hr = 3,          // 人事部 担当者
    HrAdmin = 4,     // 人事部 管理者（設定変更が可能）
}

/// <summary>申請の状態。ワークフローの遷移は ApplicationWorkflow.Transitions で一元管理する。</summary>
public enum AppStatus
{
    Draft = 0,              // 下書き
    DeptReview = 20,        // 部署審査中
    DeptApproval = 25,      // 部署長承認待ち
    HrCheck = 30,           // 人事確認中（法令・規程）
    MemoPreparing = 40,     // 覚書作成中
    MemoConfirming = 45,    // 本人確認中（覚書）
    MemoDisputed = 47,      // 相違の申出あり
    MemoAgreed = 50,        // 覚書合意済
    DocsIssued = 60,        // 書類発行済（受領待ち）
    Contracted = 70,        // 契約締結済
    Renegotiating = 80,     // 再交渉中
    Rejected = 90,          // 見送り
    Withdrawn = 95,         // 取下げ
}

/// <summary>項目ごとのアクセスレベル。数値が大きいほど強い。</summary>
public enum FieldAccess
{
    Hidden = 0,   // 非表示（項目自体を出さない）
    Masked = 1,   // 伏字表示（入力済みかどうかだけ分かる）
    Read = 2,     // 閲覧のみ
    Edit = 3,     // 編集可
}

public enum FieldType
{
    Text = 1, TextArea = 2, Select = 3, Radio = 4, Checkbox = 5, MultiSelect = 6,
    Date = 7, Number = 8, Email = 9, Tel = 10, Consent = 11,
}

/// <summary>項目が載るページ。</summary>
public enum FormPage { Application = 1, General = 2 }

public enum ReviewDecision { Accept = 1, ConditionalAccept = 2, Decline = 3 }

public enum ReviewStatus { Draft = 0, Submitted = 1, Approved = 2, Returned = 3 }

public enum ConditionOrigin { DeptProposal = 1, HrDraft = 2, Renegotiation = 3 }

public enum ConditionStatus { Draft = 0, Fixed = 1, Agreed = 2, Superseded = 3 }

public enum CheckResult { Ok = 1, Warn = 2, Ng = 3, Manual = 4, NotApplicable = 5 }

public enum CheckCategory { Law = 1, Policy = 2 }

public enum MemoStatus { Draft = 0, Sent = 1, Agreed = 2, Disputed = 3, Superseded = 4 }

public enum DocStatus { Issued = 1, Superseded = 2, Revoked = 3 }

public enum DocType
{
    DecisionNotice = 1,        // 再雇用決定通知書
    LaborConditions = 2,       // 労働条件通知書 兼 雇用契約書
    Memorandum = 3,            // 覚書（合意事項確認書）
    TreatmentExplanation = 4,  // 待遇に関する説明書（パート・有期雇用労働法14条）
    SpecialMeasureNotice = 5,  // 無期転換ルールの特例に関する説明書（第二種計画認定）
    ChangeAgreement = 6,       // 労働条件変更合意書（再交渉時）
}

public enum RenegotiationStatus { Open = 0, Closed = 1, Cancelled = 2 }

public enum DeadlineStage
{
    DeptReview = 1,      // 部署審査
    HrCheck = 2,         // 人事確認
    MemoConfirm = 3,     // 覚書の本人確認
    DocsIssue = 4,       // 書類発行
    Contract = 5,        // 契約締結（受領）
}

public enum DeadlineBase { Submission = 1, PreviousStage = 2, RetirementDate = 3 }

public enum MailStatus { Queued = 0, Sent = 1, Failed = 2 }

public enum AutomationKind
{
    DeadlineReminder = 1,    // 期限前の催促
    OverdueEscalation = 2,   // 期限超過のエスカレーション
    StatusNotify = 3,        // 状態変化の通知
}

public enum RecipientKind { Responsible = 1, Applicant = 2, Hr = 3, DeptApprover = 4 }

public enum WorkStyle { FullTime = 1, ShortTime = 2, Alternate = 3 }

public enum WageType { Monthly = 1, Hourly = 2, Daily = 3 }

public enum DutySameness { Same = 1, PartlyChanged = 2, Changed = 3 }

public enum SocialInsurance { Enrolled = 1, NotEnrolled = 2 }

/// <summary>受入部署への検討依頼の状態。</summary>
public enum ConsiderationStatus
{
    Open = 0,          // 回答待ち
    Considering = 1,   // 受入を検討する
    Declined = 2,      // 受入困難
    Withdrawn = 3,     // 人事が取下げ
}
