using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>判定に必要な材料一式。</summary>
public sealed class ComplianceContext
{
    public required ReemployApplication App { get; init; }
    public required Employee Employee { get; init; }
    public required ConditionSet Cond { get; init; }
    public ConditionSet? PreviousAgreed { get; init; }
    public Location? Location { get; init; }
    public required PolicySettings Policy { get; init; }
    public required IReadOnlyList<MinimumWage> MinimumWages { get; init; }
    public required IReadOnlyList<DeptReview> Reviews { get; init; }
    public required IReadOnlyList<ExplanationRecord> Explanations { get; init; }
    public required IReadOnlyDictionary<string, string> Values { get; init; }
    public required IReadOnlyList<FieldDefinition> Fields { get; init; }

    public int AgeAtStart => AgeRules.AgeOn(Employee.BirthDate, Cond.ContractStart);
    public int AgeAtEnd => AgeRules.AgeOn(Employee.BirthDate, Cond.ContractEnd);
}

public sealed record RuleResult(string Code, CheckCategory Category, string Title, string Basis, CheckResult Result, string Message);

/// <summary>
/// 法令・社内規程の自動チェック。各ルールは「適合 / 要確認 / 不適合 / 目視確認 / 対象外」を返し、
/// 人事担当者が内容を確認して最終判断（FinalResult）を付ける。
/// 制度値（最低賃金・在職老齢年金の基準額など）は Settings / MinimumWage 表で改定できる。
/// </summary>
public static class ComplianceEngine
{
    public sealed record Rule(string Code, CheckCategory Category, string Title, string Basis, Func<ComplianceContext, (CheckResult, string)> Eval);

    public static readonly Rule[] Rules =
    [
        new("L01", CheckCategory.Law, "65 歳までの継続雇用（希望者全員）",
            "高年齢者雇用安定法 9 条（経過措置は 2025-03-31 で終了）", ContinuousEmployment),
        new("L02", CheckCategory.Law, "1 回の契約期間の上限",
            "労働基準法 14 条（満 60 歳以上は 5 年）", ContractLength),
        new("L03", CheckCategory.Law, "更新の有無・判断基準・更新上限の明示",
            "労働基準法施行規則 5 条（2024-04 改正）／有期契約の締結・更新・雇止めに関する基準", RenewalTerms),
        new("L04", CheckCategory.Law, "就業場所（雇入れ直後と変更の範囲）の明示",
            "労働基準法施行規則 5 条 1 項 1 号の 3（2024-04 改正）", Workplace),
        new("L05", CheckCategory.Law, "業務（雇入れ直後と変更の範囲）の明示",
            "労働基準法施行規則 5 条 1 項 1 号の 3（2024-04 改正）", Duties),
        new("L06", CheckCategory.Law, "無期転換ルール（第二種計画認定の特例）",
            "有期雇用特別措置法 8 条・同施行規則／労働契約法 18 条", SpecialMeasure),
        new("L07", CheckCategory.Law, "待遇差の説明を求めることができる旨の明示",
            "パートタイム・有期雇用労働法 14 条（2026-10-01 施行の改正）", ExplanationRight),
        new("L08", CheckCategory.Law, "賃金項目ごとの待遇差の理由",
            "パートタイム・有期雇用労働法 8 条・9 条（長澤運輸 H30.6.1／名古屋自動車学校 R5.7.20 最高裁）", TreatmentReasons),
        new("L09", CheckCategory.Law, "最低賃金（就業場所の都道府県）",
            "最低賃金法 4 条（地域別最低賃金・発効日で判定）", MinimumWageRule),
        new("L10", CheckCategory.Law, "社会保険・雇用保険の加入区分",
            "健康保険法・厚生年金保険法（短時間労働者の適用拡大、賃金要件は 2026-10-01 撤廃）／雇用保険法", Insurance),
        new("L11", CheckCategory.Law, "社会保険の同日得喪",
            "日本年金機構「60 歳以上の方の継続再雇用時の取扱い」", SameDay),
        new("L12", CheckCategory.Law, "年次有給休暇の勤続年数の通算",
            "労働基準法 39 条（昭和 63 年 3 月 14 日 基発 150 号）", AnnualLeave),
        new("L13", CheckCategory.Law, "労働条件通知書の交付方法",
            "労働基準法施行規則 5 条 4 項（電子交付は本人の希望・出力可能な方法に限る）", Delivery),
        new("L14", CheckCategory.Law, "海外拠点での就業",
            "就業地の労働法令／個人情報保護法 28 条（外国にある第三者への提供）", Overseas),
        new("L15", CheckCategory.Law, "70 歳までの就業確保措置の記録",
            "高年齢者雇用安定法 10 条の 2（努力義務）", Over65),
        new("L16", CheckCategory.Law, "要配慮個人情報（健康情報）の取扱い",
            "個人情報保護法 20 条 2 項／労働者の心身の状態に関する情報の適正な取扱い指針", HealthInfo),
        new("L17", CheckCategory.Law, "高年齢雇用継続給付の見込み（参考）",
            "雇用保険法 61 条（2025-04-01 以降の 60 歳到達者は上限 10%）", Benefit),
        new("L18", CheckCategory.Law, "在職老齢年金の見込み（参考）",
            "厚生年金保険法 46 条（2026-04-01 以降の支給停止調整額）", Pension),
        new("P01", CheckCategory.Policy, "再雇用の上限年齢", "再雇用規程（上限年齢）", MaxAge),
        new("P02", CheckCategory.Policy, "週所定労働日数の範囲", "再雇用規程（勤務形態）", DaysPerWeek),
        new("P03", CheckCategory.Policy, "賃金水準（定年前比）", "再雇用規程（賃金決定基準）", WageRatio),
        new("P04", CheckCategory.Policy, "受入部署の審査記録", "再雇用規程（受入審査）", ReviewRecord),
        new("P05", CheckCategory.Policy, "待遇に関する説明面談の記録", "再雇用規程（説明手続）", ExplanationRecordRule),
    ];

    public static List<RuleResult> Evaluate(ComplianceContext c)
        => Rules.Select(r =>
        {
            var (res, msg) = r.Eval(c);
            return new RuleResult(r.Code, r.Category, r.Title, r.Basis, res, msg);
        }).ToList();

    public static async Task<ComplianceContext> BuildContextAsync(AppDbContext db, int applicationId, int conditionSetId)
    {
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        var cond = await db.Conditions.Include(c => c.WageItems).Include(c => c.Location).FirstAsync(c => c.Id == conditionSetId);
        var prev = await db.Conditions.AsNoTracking().Where(c => c.ApplicationId == applicationId && c.Version < cond.Version && (c.Status == ConditionStatus.Agreed || c.Status == ConditionStatus.Superseded))
            .OrderByDescending(c => c.Version).FirstOrDefaultAsync();
        var fields = await db.Fields.AsNoTracking().ToListAsync();
        var values = await db.FieldValues.AsNoTracking().Where(v => v.ApplicationId == applicationId)
            .Join(db.Fields, v => v.FieldDefinitionId, f => f.Id, (v, f) => new { f.Key, v.Value }).ToDictionaryAsync(x => x.Key, x => x.Value);
        return new ComplianceContext
        {
            App = app,
            Employee = app.Employee!,
            Cond = cond,
            PreviousAgreed = prev,
            Location = cond.Location,
            Policy = await PolicySettings.LoadAsync(db),
            MinimumWages = await db.MinimumWages.AsNoTracking().ToListAsync(),
            Reviews = await db.DeptReviews.AsNoTracking().Where(r => r.ApplicationId == applicationId).ToListAsync(),
            Explanations = await db.Explanations.AsNoTracking().Where(e => e.ApplicationId == applicationId).ToListAsync(),
            Values = values,
            Fields = fields,
        };
    }

    // ───── 計算の補助 ─────

    /// <summary>1 か月の平均所定労働時間（週所定 × 52 ÷ 12）。</summary>
    public static decimal MonthlyHours(ConditionSet c) => Math.Round(c.WeeklyHours * 52m / 12m, 2);

    /// <summary>時間額への換算（最低賃金の比較用。基本給のみで判定し、手当は含めない＝安全側）。</summary>
    public static decimal HourlyEquivalent(ConditionSet c) => c.WageType switch
    {
        WageType.Hourly => c.BaseWage,
        WageType.Daily => c.DailyMinutes == 0 ? 0 : Math.Round(c.BaseWage / (c.DailyMinutes / 60m), 2),
        _ => MonthlyHours(c) == 0 ? 0 : Math.Round(c.BaseWage / MonthlyHours(c), 2),
    };

    /// <summary>基本賃金の月額換算（時給・日給は所定労働時間・日数から換算）。</summary>
    public static decimal BaseMonthly(ConditionSet c) => c.WageType switch
    {
        WageType.Hourly => Math.Round(c.BaseWage * MonthlyHours(c), 0),
        WageType.Daily => Math.Round(c.BaseWage * c.DaysPerWeek * 52m / 12m, 0),
        _ => c.BaseWage,
    };

    /// <summary>
    /// 月額への換算（定年前比較用）。基本賃金の月額換算に、「基本給」以外の賃金項目（手当・賞与の月割など）を加える。
    /// 賃金項目の「基本給」は定年前との比較表示用で、金額は基本賃金（BaseWage）を正とする。
    /// </summary>
    public static decimal MonthlyEquivalent(ConditionSet c)
        => BaseMonthly(c) + c.WageItems.Where(w => w.Name != "基本給").Sum(w => w.AfterAmount);

    public static MinimumWage? MinimumWageFor(IEnumerable<MinimumWage> table, string prefecture, DateOnly on)
        => table.Where(m => m.Prefecture == prefecture && m.EffectiveFrom <= on).OrderByDescending(m => m.EffectiveFrom).FirstOrDefault();

    // ───── 各ルール ─────

    private static (CheckResult, string) ContinuousEmployment(ComplianceContext c)
    {
        var declined = c.Reviews.Where(r => r.Decision == ReviewDecision.Decline && r.Status is ReviewStatus.Submitted or ReviewStatus.Approved).ToList();
        if (c.AgeAtStart >= 65) return (CheckResult.NotApplicable, "開始時点で 65 歳以上のため、義務の対象外です（70 歳までは努力義務）。");
        if (declined.Count == 0) return (CheckResult.Ok, "受入部署で受入可と判断されています。");
        if (c.App.AssignedDepartmentId is not null && c.Reviews.Any(r => r.DepartmentId == c.App.AssignedDepartmentId && r.Decision != ReviewDecision.Decline && r.Status == ReviewStatus.Approved))
            return (CheckResult.Ok, $"受入不可の部署が {declined.Count} 件ありますが、別部署での受入が決まっています。");
        if (declined.All(d => string.IsNullOrWhiteSpace(d.DeclineReason)))
            return (CheckResult.Ng, "受入不可とされていますが、就業規則の解雇・退職事由への該当が記録されていません。65 歳までは希望者全員の継続雇用が必要です。別部署への割当てを検討してください。");
        return (CheckResult.Manual, "受入不可の理由が記録されています。就業規則の解雇・退職事由（心身の故障・勤務状況の著しい不良など）に該当するか、人事で確認してください。");
    }

    private static (CheckResult, string) ContractLength(ComplianceContext c)
    {
        var cond = c.Cond;
        if (cond.ContractEnd < cond.ContractStart) return (CheckResult.Ng, "契約終了日が開始日より前です。");
        var maxYears = c.AgeAtStart >= 60 ? Math.Max(1, c.Policy.Int("Contract.MaxYears")) : 3;
        var limit = cond.ContractStart.AddYears(maxYears).AddDays(-1);
        return cond.ContractEnd <= limit
            ? (CheckResult.Ok, $"契約期間 {Labels.Date(cond.ContractStart)}〜{Labels.Date(cond.ContractEnd)}（上限 {maxYears} 年以内）。")
            : (CheckResult.Ng, $"1 回の契約期間が {maxYears} 年を超えています（上限日 {Labels.Date(limit)}）。");
    }

    private static (CheckResult, string) RenewalTerms(ComplianceContext c)
    {
        var x = c.Cond;
        if (!x.Renewable) return (CheckResult.Ok, "更新しない契約として明示されています。");
        if (string.IsNullOrWhiteSpace(x.RenewalCriteria)) return (CheckResult.Ng, "更新する場合の判断基準が入力されていません。");
        if (x.HasRenewalCap && string.IsNullOrWhiteSpace(x.RenewalCapDetail)) return (CheckResult.Ng, "更新上限ありとされていますが、上限の内容（通算期間または回数）が入力されていません。");
        if (c.PreviousAgreed is { } prev)
        {
            var newlySet = !prev.HasRenewalCap && x.HasRenewalCap;
            var shortened = prev.HasRenewalCap && x.HasRenewalCap && prev.RenewalCapDetail != x.RenewalCapDetail;
            if ((newlySet || shortened) && string.IsNullOrWhiteSpace(x.RenewalCapExplanation))
                return (CheckResult.Ng, "前の版から更新上限を新設・変更しています。事前に理由を説明した記録（日時・方法）を入力してください。");
        }
        return (CheckResult.Ok, x.HasRenewalCap ? $"更新上限: {x.RenewalCapDetail}" : "更新上限なしとして明示されています。");
    }

    private static (CheckResult, string) Workplace(ComplianceContext c)
        => string.IsNullOrWhiteSpace(c.Cond.WorkplaceInitial) || string.IsNullOrWhiteSpace(c.Cond.WorkplaceScope)
            ? (CheckResult.Ng, "就業場所の「雇入れ直後」と「変更の範囲」の両方を入力してください。")
            : (CheckResult.Ok, $"直後: {c.Cond.WorkplaceInitial}／変更の範囲: {c.Cond.WorkplaceScope}");

    private static (CheckResult, string) Duties(ComplianceContext c)
        => string.IsNullOrWhiteSpace(c.Cond.DutiesInitial) || string.IsNullOrWhiteSpace(c.Cond.DutiesScope)
            ? (CheckResult.Ng, "業務の「雇入れ直後」と「変更の範囲」の両方を入力してください。")
            : (CheckResult.Ok, $"直後: {c.Cond.DutiesInitial}／変更の範囲: {c.Cond.DutiesScope}");

    private static (CheckResult, string) SpecialMeasure(ComplianceContext c)
    {
        var certified = c.Policy.Bool("Company.SpecialMeasureCertified");
        if (c.Cond.SpecialMeasureApplied)
            return certified
                ? (CheckResult.Ok, $"第二種計画認定（{c.Policy.Get("Company.SpecialMeasureCertNo")}）により、定年後の継続雇用期間は無期転換申込権が発生しない旨を書面で明示します。")
                : (CheckResult.Ng, "特例を適用するとしていますが、会社として第二種計画認定を受けていない設定です。");
        // 特例なし: 通算 5 年を超えるか
        var start = c.Cond.ContractStart;
        var capDate = AgeRules.CapDate(c.Employee.BirthDate, c.Policy.Int("Reemploy.MaxAge"));
        var years = (capDate.DayNumber - start.DayNumber) / 365.25;
        return years > 5
            ? (CheckResult.Warn, $"特例を適用しない場合、更新上限まで通算約 {years:0.0} 年となり無期転換申込権が発生し得ます。申込機会と転換後の労働条件の明示が必要です。")
            : (CheckResult.Ok, "通算 5 年以内のため、無期転換申込権は発生しない見込みです。");
    }

    private static (CheckResult, string) ExplanationRight(ComplianceContext c)
    {
        var from = c.Policy.Date("Law.ExplanationRightFrom");
        if (c.Cond.ContractStart < from && c.App.SubmittedAt is { } s && DateOnly.FromDateTime(s) < from)
            return c.Cond.ExplanationRightNotified ? (CheckResult.Ok, "施行前ですが明示しています。") : (CheckResult.NotApplicable, $"施行日（{Labels.Date(from)}）前の契約です。");
        return c.Cond.ExplanationRightNotified
            ? (CheckResult.Ok, "労働条件通知書に「待遇の相違の内容・理由について説明を求めることができる旨」を記載します。")
            : (CheckResult.Ng, "雇入れ時に、待遇差の説明を求めることができる旨の明示が必要です。");
    }

    private static (CheckResult, string) TreatmentReasons(ComplianceContext c)
    {
        var items = c.Cond.WageItems;
        if (items.Count == 0) return (CheckResult.Warn, "賃金項目ごとの比較（定年前／再雇用後）が登録されていません。項目別に性質・目的と差の理由を記録してください。");
        var lowered = items.Where(w => w.AfterAmount < w.BeforeAmount).ToList();
        var missing = lowered.Where(w => string.IsNullOrWhiteSpace(w.Purpose) || string.IsNullOrWhiteSpace(w.DifferenceReason)).Select(w => w.Name).ToList();
        if (missing.Count > 0) return (CheckResult.Ng, $"減額・不支給となる項目の性質・目的または差の理由が未記入です: {string.Join("、", missing)}");
        if (c.Cond.DutySameness == DutySameness.Same && lowered.Count > 0 && string.IsNullOrWhiteSpace(c.Cond.TreatmentDifferenceReason))
            return (CheckResult.Warn, "職務内容が定年前と同一で賃金が下がります。待遇差の総合的な理由（労使交渉の経緯を含む）を記録してください。");
        return (CheckResult.Ok, lowered.Count == 0 ? "定年前より下がる賃金項目はありません。" : $"減額 {lowered.Count} 項目すべてに性質・目的と理由が記録されています。");
    }

    private static (CheckResult, string) MinimumWageRule(ComplianceContext c)
    {
        if (c.Location is null) return (CheckResult.Ng, "就業場所（拠点）が選択されていません。");
        if (c.Location.IsOverseas || string.IsNullOrEmpty(c.Location.Prefecture)) return (CheckResult.NotApplicable, "海外拠点のため日本の地域別最低賃金の対象外です（L14 で現地法令を確認）。");
        var hourly = HourlyEquivalent(c.Cond);
        var mw = MinimumWageFor(c.MinimumWages, c.Location.Prefecture, c.Cond.ContractStart);
        if (mw is null) return (CheckResult.Warn, $"{c.Location.Prefecture} の最低賃金が登録されていません。");
        // 契約期間中に改定が発効するなら、その額でも確認する
        var next = c.MinimumWages.Where(m => m.Prefecture == c.Location.Prefecture && m.EffectiveFrom > c.Cond.ContractStart && m.EffectiveFrom <= c.Cond.ContractEnd)
            .OrderBy(m => m.EffectiveFrom).LastOrDefault();
        if (hourly < mw.Amount) return (CheckResult.Ng, $"時間額換算 {hourly:#,0.##} 円が {c.Location.Prefecture} の最低賃金 {mw.Amount:#,0} 円（{Labels.Date(mw.EffectiveFrom)} 発効）を下回ります。");
        if (next is not null && hourly < next.Amount)
            return (CheckResult.Warn, $"契約期間中の {Labels.Date(next.EffectiveFrom)} に最低賃金が {next.Amount:#,0} 円に改定されます。時間額換算 {hourly:#,0.##} 円では下回るため、改定時の見直しが必要です。");
        return (CheckResult.Ok, $"時間額換算 {hourly:#,0.##} 円 ≧ {c.Location.Prefecture} の最低賃金 {(next ?? mw).Amount:#,0} 円。");
    }

    private static (CheckResult, string) Insurance(ComplianceContext c)
    {
        var h = c.Cond.WeeklyHours;
        var full = c.Policy.Dec("Contract.FullTimeWeeklyHours");
        var size = c.Policy.Int("Company.EmployeeCount");
        var threshold = c.Policy.Int("Law.SocialInsuranceSizeThreshold");
        var shortHours = c.Policy.Dec("Law.SocialInsuranceWeeklyHours");
        var shouldEnroll = h >= full * 0.75m || (h >= shortHours && size >= threshold);
        var shouldEmp = h >= c.Policy.Dec("Law.EmploymentInsuranceWeeklyHours");
        var msgs = new List<string>();
        var result = CheckResult.Ok;
        if (shouldEnroll != (c.Cond.SocialInsurance == SocialInsurance.Enrolled))
        {
            result = CheckResult.Ng;
            msgs.Add($"週所定 {h:0.##} 時間のため社会保険は「{(shouldEnroll ? "加入" : "加入しない")}」となるべきですが、「{Labels.Of(c.Cond.SocialInsurance)}」になっています。");
        }
        if (shouldEmp != c.Cond.EmploymentInsurance)
        {
            result = CheckResult.Ng;
            msgs.Add($"週所定 {h:0.##} 時間のため雇用保険は「{(shouldEmp ? "加入" : "加入しない")}」となるべきです。");
        }
        if (result == CheckResult.Ok) msgs.Add($"週所定 {h:0.##} 時間 → 社会保険 {Labels.Of(c.Cond.SocialInsurance)}・雇用保険 {(c.Cond.EmploymentInsurance ? "加入" : "加入しない")}（判定どおり）。");
        return (result, string.Join(" ", msgs));
    }

    private static (CheckResult, string) SameDay(ComplianceContext c)
    {
        if (c.Cond.SocialInsurance != SocialInsurance.Enrolled) return (CheckResult.NotApplicable, "社会保険に加入しないため対象外です。");
        var continuous = c.Cond.ContractStart == c.App.RetirementDate.AddDays(1);
        if (!continuous) return (CheckResult.Manual, "定年退職日の翌日開始ではありません（空白期間あり）。資格の取得・喪失の手続を個別に確認してください。");
        return c.Cond.SameDayReacquisition
            ? (CheckResult.Manual, "同日得喪で届け出ます。添付書類（就業規則または退職辞令の写し＋雇用契約書の写し、または事業主の証明書）を確認してください。")
            : (CheckResult.Warn, "継続再雇用ですが同日得喪を行わない設定です。標準報酬月額が下がる場合、同日得喪を行わないと保険料が高いまま残ります。");
    }

    private static (CheckResult, string) AnnualLeave(ComplianceContext c)
        => c.Cond.AnnualLeaveContinued
            ? (CheckResult.Ok, $"勤続年数を入社日（{Labels.Date(c.Employee.HireDate)}）から通算します。週 {c.Cond.DaysPerWeek} 日のため{(c.Cond.DaysPerWeek <= 4 && c.Cond.WeeklyHours < 30 ? "比例付与で再計算します。" : "通常付与です。")}")
            : (CheckResult.Ng, "定年後の再雇用でも実態として継続勤務のため、勤続年数は通算する必要があります。");

    private static (CheckResult, string) Delivery(ComplianceContext c)
        => c.App.ElectronicDeliveryConsent
            ? (CheckResult.Ok, $"本人が電子交付を希望（{Labels.DateTimeText(c.App.ElectronicDeliveryConsentAt)}）。書面に出力できる形式（印刷・DOCX）で交付し、受領確認を記録します。")
            : (CheckResult.Manual, "電子交付の希望がないため、書面で交付してください（システムから印刷可能）。");

    private static (CheckResult, string) Overseas(ComplianceContext c)
        => c.Location is { IsOverseas: true }
            ? (CheckResult.Manual, $"就業場所が海外（{c.Location.Name}）です。現地の労働法令・就労ビザ、個人データを外国の第三者へ提供する場合の本人同意（または委託・保存形態）を確認してください。")
            : (CheckResult.NotApplicable, "国内拠点での就業です。");

    private static (CheckResult, string) Over65(ComplianceContext c)
    {
        // 65 歳到達年度末までの更新は 65 歳までの雇用確保の範囲として扱い、それを超える場合だけ 70 歳までの措置の記録を求める
        var cap65 = AgeRules.CapDate(c.Employee.BirthDate, 65);
        var beyond = c.Cond.ContractEnd > cap65 || (c.Cond.Renewable && c.Policy.Int("Reemploy.MaxAge") > 65);
        if (!beyond) return (CheckResult.NotApplicable, "65 歳までの雇用です。");
        return string.IsNullOrWhiteSpace(c.Cond.Over65Measure)
            ? (CheckResult.Warn, "65 歳を超える雇用・更新の可能性があります。70 歳までの就業確保措置の種類（継続雇用・業務委託など）を記録してください。")
            : (CheckResult.Ok, $"65 歳超の措置: {c.Cond.Over65Measure}");
    }

    private static (CheckResult, string) HealthInfo(ComplianceContext c)
    {
        var sensitive = c.Fields.Where(f => f.IsSensitive).ToList();
        var filled = sensitive.Where(f => c.Values.TryGetValue(f.Key, out var v) && !string.IsNullOrWhiteSpace(v) && v != "特になし").ToList();
        if (filled.Count == 0) return (CheckResult.NotApplicable, "要配慮個人情報の入力はありません。");
        var consent = c.Values.TryGetValue("consent_sensitive", out var cv) && cv == "true";
        return consent
            ? (CheckResult.Ok, $"要配慮個人情報（{string.Join("、", filled.Select(f => f.Label))}）について本人の同意を取得済みです。閲覧は監査ログに記録されます。")
            : (CheckResult.Ng, "要配慮個人情報が入力されていますが、取得についての本人同意がありません。");
    }

    private static (CheckResult, string) Benefit(ComplianceContext c)
    {
        var before = c.Employee.MonthlySalary;
        if (before <= 0) return (CheckResult.NotApplicable, "定年前の月額賃金が登録されていません。");
        var after = MonthlyEquivalent(c.Cond);
        var ratio = after / before * 100m;
        var reach60 = AgeRules.ReachDate(c.Employee.BirthDate, 60);
        var rate = reach60 >= new DateOnly(2025, 4, 1) ? c.Policy.Int("Law.BenefitRateNew") : c.Policy.Int("Law.BenefitRateOld");
        var th = c.Policy.Dec("Law.BenefitThresholdPercent");
        if (c.Cond.EmploymentInsurance == false) return (CheckResult.NotApplicable, "雇用保険に加入しないため対象外です。");
        return ratio < th
            ? (CheckResult.Ok, $"再雇用後の月額 {after:#,0} 円は 60 歳時点の {ratio:0.0}% です（{th}% 未満）。高年齢雇用継続給付の対象見込み（支給率上限 {rate}%）。本人への案内と申請手続を行ってください。")
            : (CheckResult.Ok, $"再雇用後の月額は 60 歳時点の {ratio:0.0}% のため、高年齢雇用継続給付の対象外見込みです。");
    }

    private static (CheckResult, string) Pension(ComplianceContext c)
    {
        if (c.Cond.PensionMonthly is not { } basic || basic <= 0) return (CheckResult.NotApplicable, "年金の基本月額が未入力のため試算していません（本人申告があれば入力）。");
        var bonusMonthly = c.Cond.WageItems.Where(w => w.Name.Contains("賞与")).Sum(w => w.AfterAmount);
        var salary = MonthlyEquivalent(c.Cond) - bonusMonthly;
        var total = salary + bonusMonthly;     // 総報酬月額相当額の近似（賞与は月割で入力されている前提）
        var th = c.Policy.Dec("Law.PensionStopThreshold");
        var stop = Math.Max(0, (basic + total - th) / 2m);
        return (CheckResult.Ok, stop == 0
            ? $"基本月額 {basic:#,0} 円＋総報酬月額相当額 約 {total:#,0} 円 ≦ {th:#,0} 円のため、在職老齢年金による支給停止はない見込みです。"
            : $"支給停止見込み 月額 約 {stop:#,0} 円（基準額 {th:#,0} 円）。本人へ案内してください。");
    }

    private static (CheckResult, string) MaxAge(ComplianceContext c)
    {
        var maxAge = c.Policy.Int("Reemploy.MaxAge");
        var cap = AgeRules.CapDate(c.Employee.BirthDate, maxAge);
        if (c.Cond.ContractEnd <= cap) return (CheckResult.Ok, $"契約終了日は上限日（{maxAge} 歳到達後の 3 月 31 日 = {Labels.Date(cap)}）以内です。");
        if (c.Policy.Bool("Reemploy.AllowTo70") && c.Cond.ContractEnd <= AgeRules.CapDate(c.Employee.BirthDate, 70))
            return (CheckResult.Warn, $"規程の上限日（{Labels.Date(cap)}）を超えます。70 歳までの就業確保措置として承認を得てください。");
        return (CheckResult.Ng, $"契約終了日が規程の上限日（{Labels.Date(cap)}）を超えています。");
    }

    private static (CheckResult, string) DaysPerWeek(ComplianceContext c)
    {
        int min = c.Policy.Int("Policy.MinDaysPerWeek"), max = c.Policy.Int("Policy.MaxDaysPerWeek");
        return c.Cond.DaysPerWeek >= min && c.Cond.DaysPerWeek <= max
            ? (CheckResult.Ok, $"週 {c.Cond.DaysPerWeek} 日（規程 {min}〜{max} 日）。")
            : (CheckResult.Ng, $"週 {c.Cond.DaysPerWeek} 日は規程の範囲（{min}〜{max} 日）外です。");
    }

    private static (CheckResult, string) WageRatio(ComplianceContext c)
    {
        var before = c.Employee.MonthlySalary;
        if (before <= 0) return (CheckResult.Manual, "定年前の月額賃金が未登録のため比較できません。");
        var after = MonthlyEquivalent(c.Cond);
        // 短時間勤務は所定時間の比率で割り戻して比べる
        var full = c.Policy.Dec("Contract.FullTimeWeeklyHours");
        var adjusted = c.Cond.WeeklyHours > 0 && c.Cond.WeeklyHours < full ? after * full / c.Cond.WeeklyHours : after;
        var ratio = adjusted / before * 100m;
        var warn = c.Policy.Dec("Policy.WageRatioWarnPercent");
        var min = c.Policy.Dec("Policy.WageRatioMinPercent");
        var text = $"フルタイム換算の月額 {adjusted:#,0} 円 ÷ 定年前 {before:#,0} 円 = {ratio:0.0}%";
        if (ratio < min) return (CheckResult.Ng, text + $"（規程の下限 {min}% 未満）。");
        if (ratio < warn) return (CheckResult.Warn, text + $"（{warn}% 未満のため理由の確認が必要）。");
        return (CheckResult.Ok, text + "。");
    }

    private static (CheckResult, string) ReviewRecord(ComplianceContext c)
    {
        var r = c.Reviews.Where(x => x.DepartmentId == c.App.AssignedDepartmentId && x.Status == ReviewStatus.Approved).OrderByDescending(x => x.Round).FirstOrDefault();
        if (r is null) return (CheckResult.Ng, "現在の受入部署の承認済み審査記録がありません。");
        if (r.ScoreSkill is null || r.ScoreMotivation is null || r.ScoreFit is null) return (CheckResult.Warn, "審査の評価点に未入力があります。");
        return (CheckResult.Ok, $"{Labels.Of(r.Decision ?? ReviewDecision.Accept)}（専門性 {r.ScoreSkill}・意欲 {r.ScoreMotivation}・適合 {r.ScoreFit}）。");
    }

    private static (CheckResult, string) ExplanationRecordRule(ComplianceContext c)
    {
        if (!c.Policy.Bool("Policy.RequireExplanationRecord")) return (CheckResult.NotApplicable, "規程上、説明面談の記録は任意です。");
        var rec = c.Explanations.Where(e => e.Kind == "待遇差の説明" || e.Kind == "労働条件の説明").OrderByDescending(e => e.HeldAt).FirstOrDefault();
        return rec is null
            ? (CheckResult.Warn, "待遇・労働条件の説明面談の記録がありません（日時・方法・資料・内容を記録してください）。")
            : (CheckResult.Ok, $"{rec.Kind}: {Labels.DateTimeText(rec.HeldAt)}（{rec.Method}）");
    }
}
