using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>社内規程・制度値の設定（Settings 表）。画面「規程・制度値の設定」から変更する。</summary>
public sealed class PolicySettings
{
    /// <summary>設定キーの定義（キー・既定値・説明・区分）。シーダーと設定画面の両方で使う。</summary>
    public static readonly (string Key, string Default, string Description, string Group)[] Definitions =
    [
        ("Company.Name", "株式会社サンプルホールディングス", "会社名（書類・メールに表示）", "会社"),
        ("Company.Representative", "代表取締役社長　山田 太郎", "書類の使用者名義", "会社"),
        ("Company.Address", "東京都千代田区丸の内一丁目1番1号", "本店所在地（書類に表示）", "会社"),
        ("Company.EmployeeCount", "12000", "常時使用する従業員数（社会保険の企業規模要件の判定に使う）", "会社"),
        ("Company.SpecialMeasureCertified", "true", "第二種計画認定（定年後継続雇用者の無期転換特例）を受けているか", "会社"),
        ("Company.SpecialMeasureCertNo", "東京労働局 第二種 2019-0001", "第二種計画認定の認定番号・労働局", "会社"),
        ("Retirement.Age", "60", "定年年齢", "定年・再雇用"),
        ("Retirement.Rule", "MonthEnd", "定年退職日の決め方（BirthdayEve=到達日 / MonthEnd=到達月の末日 / FiscalYearEnd=到達年度末）", "定年・再雇用"),
        ("Reemploy.MaxAge", "65", "再雇用の上限年齢（規程）。この年齢に達した日以後の最初の 3 月 31 日まで更新可", "定年・再雇用"),
        ("Reemploy.AllowTo70", "true", "70 歳までの就業確保措置（努力義務）として、上限年齢を超える継続雇用を認めるか", "定年・再雇用"),
        ("Reemploy.ApplyOpenDaysBefore", "180", "定年日の何日前から応募を受け付けるか", "定年・再雇用"),
        ("Contract.MaxYears", "5", "1 回の契約期間の上限（年）。満 60 歳以上は労基法 14 条により 5 年", "契約"),
        ("Contract.DefaultTermMonths", "12", "初回の契約期間（月）", "契約"),
        ("Contract.FullTimeWeeklyHours", "38.75", "正社員の週所定労働時間（社会保険の 4 分の 3 基準の判定に使う）", "契約"),
        ("Policy.MinDaysPerWeek", "3", "規程上の週所定労働日数の下限", "社内規程"),
        ("Policy.MaxDaysPerWeek", "5", "規程上の週所定労働日数の上限", "社内規程"),
        ("Policy.WageRatioWarnPercent", "60", "定年前の月額に対する再雇用後の月額の比率がこれ未満なら「要確認」（%）", "社内規程"),
        ("Policy.WageRatioMinPercent", "45", "同比率がこれ未満なら規程違反（%）", "社内規程"),
        ("Policy.RequireExplanationRecord", "true", "待遇に関する説明面談の記録を必須とするか（社内規程）", "社内規程"),
        ("Law.ExplanationRightFrom", "2026-10-01", "雇入れ時に「待遇差の説明を求めることができる旨」の明示が必要になる日（改正パートタイム・有期雇用労働法）", "法令"),
        ("Law.SocialInsuranceSizeThreshold", "51", "短時間労働者の社会保険適用の企業規模要件（人以上）。段階的に撤廃予定", "法令"),
        ("Law.SocialInsuranceWeeklyHours", "20", "短時間労働者の社会保険適用の週所定労働時間（時間以上）。賃金要件は 2026-10-01 撤廃", "法令"),
        ("Law.EmploymentInsuranceWeeklyHours", "20", "雇用保険の加入要件（週所定労働時間・時間以上）", "法令"),
        ("Law.BenefitRateNew", "10", "高年齢雇用継続給付の支給率上限（2025-04-01 以降に 60 歳到達）（%）", "法令"),
        ("Law.BenefitRateOld", "15", "同上（2025-03-31 以前に 60 歳到達）（%）", "法令"),
        ("Law.BenefitThresholdPercent", "75", "高年齢雇用継続給付の対象となる賃金低下率（60 歳到達時の何%未満）", "法令"),
        ("Law.PensionStopThreshold", "650000", "在職老齢年金の支給停止調整額（円、2026-04-01 以降）", "法令"),
        ("Law.RetentionYears", "5", "雇入れ書類の保存年数（労基法 109 条は 5 年、経過措置で当分 3 年。社内は長い方で運用）", "法令"),
        ("Matching.Threshold", "60", "応募内容と受入ポストを「合う」と判定する点数の下限（100 点満点。本人が選んだ希望ポストは点数に関係なく合うとみなす）", "マッチング"),
        ("Matching.RequestDueDays", "5", "受入部署への検討依頼の回答期限（営業日）", "マッチング"),
        ("App.BaseUrl", "http://localhost:5300", "メール本文に載せるシステムの URL", "システム"),
        ("Mail.From", "jinji-reemploy@example.co.jp", "送信元メールアドレス", "システム"),
        ("Chat.MaxAttachmentMB", "5", "チャット添付ファイルの上限（MB）", "システム"),
    ];

    private readonly Dictionary<string, string> _values;

    private PolicySettings(Dictionary<string, string> values) => _values = values;

    public static async Task<PolicySettings> LoadAsync(AppDbContext db)
    {
        var dict = Definitions.ToDictionary(d => d.Key, d => d.Default);
        foreach (var s in await db.Settings.AsNoTracking().ToListAsync()) dict[s.Key] = s.Value;
        return new PolicySettings(dict);
    }

    public static PolicySettings Defaults() => new(Definitions.ToDictionary(d => d.Key, d => d.Default));

    public string Get(string key) => _values.TryGetValue(key, out var v) ? v : "";
    public int Int(string key) => int.TryParse(Get(key), out var v) ? v : 0;
    public decimal Dec(string key) => decimal.TryParse(Get(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;
    public bool Bool(string key) => bool.TryParse(Get(key), out var v) && v;
    public DateOnly Date(string key) => DateOnly.TryParse(Get(key), CultureInfo.InvariantCulture, out var v) ? v : DateOnly.MinValue;

    public string CompanyName => Get("Company.Name");
    public string BaseUrl => Get("App.BaseUrl").TrimEnd('/');
}

/// <summary>年齢・定年日・再雇用の上限日の計算。</summary>
public static class AgeRules
{
    /// <summary>満年齢（年齢計算ニ関スル法律: 誕生日の前日に加齢）。</summary>
    public static int AgeOn(DateOnly birth, DateOnly on)
    {
        var age = on.Year - birth.Year;
        if (on < ReachDate(birth, age)) age--;
        return age;
    }

    /// <summary>満 age 歳に達する日（誕生日の前日）。</summary>
    public static DateOnly ReachDate(DateOnly birth, int age)
    {
        var y = birth.Year + age;
        var day = Math.Min(birth.Day, DateTime.DaysInMonth(y, birth.Month));
        return new DateOnly(y, birth.Month, day).AddDays(-1);
    }

    public static DateOnly RetirementDate(DateOnly birth, PolicySettings p)
    {
        var reach = ReachDate(birth, p.Int("Retirement.Age"));
        return p.Get("Retirement.Rule") switch
        {
            "BirthdayEve" => reach,
            "FiscalYearEnd" => new DateOnly(reach.Month >= 4 ? reach.Year + 1 : reach.Year, 3, 31),
            _ => new DateOnly(reach.Year, reach.Month, DateTime.DaysInMonth(reach.Year, reach.Month)),
        };
    }

    /// <summary>規程の上限年齢に達した日以後の最初の 3 月 31 日（更新の上限日）。</summary>
    public static DateOnly CapDate(DateOnly birth, int maxAge)
    {
        var reach = ReachDate(birth, maxAge);
        return new DateOnly(reach.Month >= 4 ? reach.Year + 1 : reach.Year, 3, 31);
    }
}

/// <summary>パスワードのハッシュ（PBKDF2-SHA256）。</summary>
public static class Passwords
{
    private const int Iterations = 210_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2") return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, int.Parse(parts[1]), HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(key, expected);
    }

    /// <summary>パスワードの最低要件（12 文字以上・英字と数字を含む）。満たさない理由を返す。</summary>
    public static string? Weakness(string password)
    {
        if (password.Length < 12) return "12 文字以上にしてください。";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit)) return "英字と数字を両方含めてください。";
        return null;
    }

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}

/// <summary>採番（年ごとの連番）。</summary>
public static class Numbering
{
    public static async Task<int> NextAsync(AppDbContext db, string key)
    {
        // UPDLOCK で同時採番を直列化する
        var rows = await db.Database.SqlQueryRaw<int>(
            """
            MERGE Counters WITH (HOLDLOCK) AS t
            USING (SELECT {0} AS [Key]) AS s ON t.[Key] = s.[Key]
            WHEN MATCHED THEN UPDATE SET Value = t.Value + 1
            WHEN NOT MATCHED THEN INSERT ([Key], Value) VALUES (s.[Key], 1)
            OUTPUT inserted.Value;
            """, key).ToListAsync();
        return rows[0];
    }

    public static async Task<string> ApplicationNoAsync(AppDbContext db, DateOnly today)
        => $"RE-{today.Year}-{await NextAsync(db, $"APP-{today.Year}"):D5}";

    public static async Task<string> DocNoAsync(AppDbContext db, DocType type, DateOnly today)
    {
        var prefix = type switch
        {
            DocType.DecisionNotice => "DN",
            DocType.LaborConditions => "LC",
            DocType.Memorandum => "MO",
            DocType.TreatmentExplanation => "TE",
            DocType.SpecialMeasureNotice => "SM",
            _ => "CA",
        };
        return $"{prefix}-{today:yyyyMM}-{await NextAsync(db, $"DOC-{prefix}-{today:yyyyMM}"):D4}";
    }
}

public static class Money
{
    /// <summary>100 円単位に丸める（四捨五入）。</summary>
    public static decimal Round100(decimal v) => Math.Round(v / 100m, MidpointRounding.AwayFromZero) * 100m;
}
