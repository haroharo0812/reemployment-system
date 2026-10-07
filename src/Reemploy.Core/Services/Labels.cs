using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>列挙値の日本語表示。</summary>
public static class Labels
{
    public static string Of(AppStatus s) => s switch
    {
        AppStatus.Draft => "下書き",
        AppStatus.DeptReview => "部署審査中",
        AppStatus.DeptApproval => "部署長承認待ち",
        AppStatus.HrCheck => "人事確認中",
        AppStatus.MemoPreparing => "覚書作成中",
        AppStatus.MemoConfirming => "本人確認中",
        AppStatus.MemoDisputed => "相違の申出あり",
        AppStatus.MemoAgreed => "覚書合意済",
        AppStatus.DocsIssued => "書類発行済",
        AppStatus.Contracted => "契約締結済",
        AppStatus.Renegotiating => "再交渉中",
        AppStatus.Rejected => "見送り",
        AppStatus.Withdrawn => "取下げ",
        _ => s.ToString(),
    };

    /// <summary>状態の色分け（CSS クラス名の接尾辞）。</summary>
    public static string Tone(AppStatus s) => s switch
    {
        AppStatus.Draft => "muted",
        AppStatus.DeptReview or AppStatus.DeptApproval => "blue",
        AppStatus.HrCheck or AppStatus.MemoPreparing => "violet",
        AppStatus.MemoConfirming or AppStatus.DocsIssued => "amber",
        AppStatus.MemoDisputed or AppStatus.Renegotiating => "orange",
        AppStatus.MemoAgreed or AppStatus.Contracted => "green",
        _ => "gray",
    };

    public static string Of(AccountRole r) => r switch
    {
        AccountRole.Applicant => "応募者",
        AccountRole.Dept => "受入部署",
        AccountRole.Hr => "人事担当",
        AccountRole.HrAdmin => "人事管理者",
        _ => r.ToString(),
    };

    public static string Of(FieldAccess a) => a switch
    {
        FieldAccess.Hidden => "非表示",
        FieldAccess.Masked => "伏字",
        FieldAccess.Read => "閲覧",
        FieldAccess.Edit => "編集",
        _ => a.ToString(),
    };

    public static string Of(FieldType t) => t switch
    {
        FieldType.Text => "1 行テキスト",
        FieldType.TextArea => "複数行テキスト",
        FieldType.Select => "プルダウン",
        FieldType.Radio => "ラジオボタン",
        FieldType.Checkbox => "チェックボックス",
        FieldType.MultiSelect => "複数選択",
        FieldType.Date => "日付",
        FieldType.Number => "数値",
        FieldType.Email => "メールアドレス",
        FieldType.Tel => "電話番号",
        FieldType.Consent => "同意チェック",
        _ => t.ToString(),
    };

    public static string Of(ReviewDecision d) => d switch
    {
        ReviewDecision.Accept => "受入可",
        ReviewDecision.ConditionalAccept => "条件付き受入可",
        ReviewDecision.Decline => "受入不可",
        _ => d.ToString(),
    };

    public static string Of(ReviewStatus s) => s switch
    {
        ReviewStatus.Draft => "作成中",
        ReviewStatus.Submitted => "承認待ち",
        ReviewStatus.Approved => "承認済",
        ReviewStatus.Returned => "差戻し",
        _ => s.ToString(),
    };

    public static string Of(ConditionOrigin o) => o switch
    {
        ConditionOrigin.DeptProposal => "部署提案",
        ConditionOrigin.HrDraft => "人事作成",
        ConditionOrigin.Renegotiation => "再交渉",
        _ => o.ToString(),
    };

    public static string Of(ConditionStatus s) => s switch
    {
        ConditionStatus.Draft => "作成中",
        ConditionStatus.Fixed => "確認済",
        ConditionStatus.Agreed => "合意済",
        ConditionStatus.Superseded => "旧版",
        _ => s.ToString(),
    };

    public static string Of(CheckResult r) => r switch
    {
        CheckResult.Ok => "適合",
        CheckResult.Warn => "要確認",
        CheckResult.Ng => "不適合",
        CheckResult.Manual => "目視確認",
        CheckResult.NotApplicable => "対象外",
        _ => r.ToString(),
    };

    public static string Tone(CheckResult r) => r switch
    {
        CheckResult.Ok => "green",
        CheckResult.Warn => "amber",
        CheckResult.Ng => "red",
        CheckResult.Manual => "blue",
        _ => "gray",
    };

    public static string Of(CheckCategory c) => c == CheckCategory.Law ? "法令" : "社内規程";

    public static string Of(MemoStatus s) => s switch
    {
        MemoStatus.Draft => "作成中",
        MemoStatus.Sent => "本人確認中",
        MemoStatus.Agreed => "合意",
        MemoStatus.Disputed => "相違あり",
        MemoStatus.Superseded => "旧版",
        _ => s.ToString(),
    };

    public static string Of(DocType t) => t switch
    {
        DocType.DecisionNotice => "再雇用決定通知書",
        DocType.LaborConditions => "労働条件通知書 兼 雇用契約書",
        DocType.Memorandum => "覚書（合意事項確認書）",
        DocType.TreatmentExplanation => "待遇に関する説明書",
        DocType.SpecialMeasureNotice => "無期転換ルールの特例に関する説明書",
        DocType.ChangeAgreement => "労働条件変更合意書",
        _ => t.ToString(),
    };

    public static string Of(DocStatus s) => s switch
    {
        DocStatus.Issued => "有効",
        DocStatus.Superseded => "旧版",
        DocStatus.Revoked => "取消",
        _ => s.ToString(),
    };

    public static string Of(DeadlineStage s) => s switch
    {
        DeadlineStage.DeptReview => "部署審査",
        DeadlineStage.HrCheck => "人事確認",
        DeadlineStage.MemoConfirm => "覚書の本人確認",
        DeadlineStage.DocsIssue => "書類発行",
        DeadlineStage.Contract => "契約締結（書類受領）",
        _ => s.ToString(),
    };

    public static string Of(DeadlineBase b) => b switch
    {
        DeadlineBase.Submission => "受付日",
        DeadlineBase.PreviousStage => "前工程の期限",
        DeadlineBase.RetirementDate => "定年退職日",
        _ => b.ToString(),
    };

    public static string Of(RecipientKind r) => r switch
    {
        RecipientKind.Responsible => "その工程の担当者",
        RecipientKind.Applicant => "応募者",
        RecipientKind.Hr => "人事担当者",
        RecipientKind.DeptApprover => "受入部署の承認者",
        _ => r.ToString(),
    };

    public static string Of(AutomationKind k) => k switch
    {
        AutomationKind.DeadlineReminder => "期限前の催促",
        AutomationKind.OverdueEscalation => "期限超過のエスカレーション",
        AutomationKind.StatusNotify => "状態変化の通知",
        _ => k.ToString(),
    };

    public static string Of(WorkStyle w) => w switch
    {
        WorkStyle.FullTime => "フルタイム嘱託",
        WorkStyle.ShortTime => "短時間勤務",
        WorkStyle.Alternate => "隔日・日数限定勤務",
        _ => w.ToString(),
    };

    public static string Of(WageType w) => w switch
    {
        WageType.Monthly => "月給",
        WageType.Hourly => "時給",
        WageType.Daily => "日給",
        _ => w.ToString(),
    };

    public static string Of(DutySameness d) => d switch
    {
        DutySameness.Same => "定年前と同一",
        DutySameness.PartlyChanged => "一部変更",
        DutySameness.Changed => "変更",
        _ => d.ToString(),
    };

    public static string Of(SocialInsurance s) => s == SocialInsurance.Enrolled ? "加入" : "加入しない";

    public static string Of(MailStatus s) => s switch
    {
        MailStatus.Queued => "送信待ち",
        MailStatus.Sent => "送信済",
        MailStatus.Failed => "失敗",
        _ => s.ToString(),
    };

    public static string Of(RenegotiationStatus s) => s switch
    {
        RenegotiationStatus.Open => "交渉中",
        RenegotiationStatus.Closed => "完了",
        RenegotiationStatus.Cancelled => "取りやめ",
        _ => s.ToString(),
    };

    public static string Of(ConsiderationStatus s) => s switch
    {
        ConsiderationStatus.Open => "回答待ち",
        ConsiderationStatus.Considering => "受入を検討する",
        ConsiderationStatus.Declined => "受入困難",
        _ => "取下げ",
    };

    public static string Tone(ConsiderationStatus s) => s switch
    {
        ConsiderationStatus.Open => "amber",
        ConsiderationStatus.Considering => "green",
        ConsiderationStatus.Declined => "red",
        _ => "gray",
    };

    public static string Yen(decimal v) => $"{v:#,0} 円";

    public static string Date(DateOnly d) => $"{d:yyyy年M月d日}";
    public static string Date(DateOnly? d) => d is null ? "" : Date(d.Value);
    public static string DateTimeText(DateTime d) => $"{d:yyyy/MM/dd HH:mm}";
    public static string DateTimeText(DateTime? d) => d is null ? "" : DateTimeText(d.Value);

    public static string Wareki(DateOnly d)
    {
        var y = d.Year - 2018;
        return $"令和{(y == 1 ? "元" : y.ToString())}年{d.Month}月{d.Day}日";
    }
}
