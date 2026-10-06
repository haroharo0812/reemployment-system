using System.IO.Compression;
using System.Text;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Tests;

public class CalendarTests
{
    private readonly BusinessCalendar _cal = new([new DateOnly(2026, 12, 29)]);

    [Theory]
    [InlineData("2026-01-01", "元日")]
    [InlineData("2026-01-12", "成人の日")]
    [InlineData("2026-03-20", "春分の日")]
    [InlineData("2026-05-06", "振替休日")]       // 5/3（日）の振替
    [InlineData("2026-09-21", "敬老の日")]
    [InlineData("2026-09-22", "国民の休日")]     // 敬老の日と秋分の日に挟まれた日
    [InlineData("2026-09-23", "秋分の日")]
    [InlineData("2026-10-12", "スポーツの日")]
    [InlineData("2026-11-23", "勤労感謝の日")]
    public void 祝日を規則どおりに計算する(string date, string name)
        => Assert.Equal(name, _cal.HolidayName(DateOnly.Parse(date)));

    [Fact]
    public void 営業日は土日祝と会社休日を除いて数える()
    {
        Assert.Equal(new DateOnly(2026, 10, 21), _cal.AddBusinessDays(new DateOnly(2026, 10, 6), 10));   // 10/12 スポーツの日を飛ばす
        Assert.False(_cal.IsBusinessDay(new DateOnly(2026, 12, 29)));                                     // 会社休日
        Assert.Equal(new DateOnly(2026, 10, 9), _cal.PreviousBusinessDayIfHoliday(new DateOnly(2026, 10, 12)));
        Assert.Equal(new DateOnly(2026, 10, 2), _cal.AddBusinessDays(new DateOnly(2026, 10, 6), -2));
    }
}

public class AgeRuleTests
{
    [Fact]
    public void 年齢は誕生日の前日に加算する()
    {
        var birth = new DateOnly(1966, 4, 1);
        Assert.Equal(new DateOnly(2026, 3, 31), AgeRules.ReachDate(birth, 60));
        Assert.Equal(60, AgeRules.AgeOn(birth, new DateOnly(2026, 3, 31)));
        Assert.Equal(59, AgeRules.AgeOn(birth, new DateOnly(2026, 3, 30)));
    }

    [Fact]
    public void 定年退職日は規程の決め方に従う()
    {
        var birth = new DateOnly(1966, 11, 16);
        var p = PolicySettings.Defaults();
        Assert.Equal(new DateOnly(2026, 11, 30), AgeRules.RetirementDate(birth, p));   // 到達月の末日
        Assert.Equal(new DateOnly(2032, 3, 31), AgeRules.CapDate(birth, 65));          // 65 歳到達後の 3 月 31 日
        Assert.Equal(new DateOnly(2027, 3, 31), AgeRules.CapDate(new DateOnly(1966, 4, 2), 60));
        Assert.Equal(new DateOnly(2026, 3, 31), AgeRules.CapDate(new DateOnly(1966, 4, 1), 60)); // 4/1 生まれは 3/31 到達
    }
}

public class DeadlinePlanTests
{
    private static List<DeadlineRule> Rules() => [.. Reemploy.Core.Data.SeedMasters.DeadlineRules()];

    [Fact]
    public void 受付日から工程ごとに期限を積み上げる()
    {
        var cal = new BusinessCalendar();
        var plan = DeadlineService.Plan(Rules(), cal, new DateOnly(2026, 10, 6), new DateOnly(2027, 3, 31));
        Assert.Equal(5, plan.Count);
        Assert.Equal(new DateOnly(2026, 10, 21), plan[0].Due);
        Assert.All(plan, p => Assert.False(p.Compressed));
        for (var i = 1; i < plan.Count; i++) Assert.True(plan[i].Due >= plan[i - 1].Due);
        Assert.Equal(DeadlineStage.Contract, plan[^1].Stage);
    }

    [Fact]
    public void 定年までに収まらない場合は圧縮して最終期限以内に収める()
    {
        var cal = new BusinessCalendar();
        var retire = new DateOnly(2026, 10, 30);
        var plan = DeadlineService.Plan(Rules(), cal, new DateOnly(2026, 10, 6), retire);
        var cap = cal.AddBusinessDays(retire, -10);
        Assert.All(plan, p => Assert.True(p.Compressed));
        Assert.All(plan, p => Assert.True(p.Due <= cap));
        Assert.True(plan[0].Due > new DateOnly(2026, 10, 6));
    }
}

public class FormValidatorTests
{
    private static FieldDefinition Select(bool other = false) => new() { Key = "s", Label = "勤務地", Type = FieldType.Select, Options = "東京\n大阪", Required = true, AllowOtherText = other };

    [Fact]
    public void 必須と選択肢と自由記述を検証する()
    {
        Assert.Equal("「勤務地」を選択してください。", FormValidator.Validate(Select(), ""));
        Assert.Null(FormValidator.Validate(Select(), "大阪"));
        Assert.NotNull(FormValidator.Validate(Select(), "名古屋"));
        Assert.Null(FormValidator.Validate(Select(true), "その他:名古屋"));
        Assert.NotNull(FormValidator.Validate(Select(true), "その他:"));
        Assert.NotNull(FormValidator.Validate(Select(false), "その他:名古屋"));
    }

    [Fact]
    public void 文字数と形式を検証する()
    {
        var t = new FieldDefinition { Key = "t", Label = "経験", Type = FieldType.TextArea, MinLength = 5, MaxLength = 10 };
        Assert.Null(FormValidator.Validate(t, ""));                 // 任意項目の空欄は可
        Assert.Contains("5 文字以上", FormValidator.Validate(t, "短い"));
        Assert.Contains("10 文字以内", FormValidator.Validate(t, "とても長い入力内容です"));
        var tel = new FieldDefinition { Key = "p", Label = "電話", Type = FieldType.Tel };
        Assert.Null(FormValidator.Validate(tel, "090-1234-5678"));
        Assert.NotNull(FormValidator.Validate(tel, "abc"));
        var mail = new FieldDefinition { Key = "m", Label = "メール", Type = FieldType.Email };
        Assert.NotNull(FormValidator.Validate(mail, "foo@"));
        var consent = new FieldDefinition { Key = "c", Label = "同意", Type = FieldType.Consent, Required = true };
        Assert.Contains("同意が必要", FormValidator.Validate(consent, ""));
        Assert.Null(FormValidator.Validate(consent, "true"));
        var num = new FieldDefinition { Key = "n", Label = "定期代", Type = FieldType.Number, MinValue = 0, MaxValue = 100000 };
        Assert.NotNull(FormValidator.Validate(num, "-1"));
        Assert.Null(FormValidator.Validate(num, "12,500"));
        var pattern = new FieldDefinition { Key = "z", Label = "郵便番号", Type = FieldType.Text, Pattern = "^[0-9]{3}-[0-9]{4}$", PatternMessage = "郵便番号は 123-4567 の形式で入力してください。" };
        Assert.Equal("郵便番号は 123-4567 の形式で入力してください。", FormValidator.Validate(pattern, "1234567"));
    }

    [Fact]
    public void 複数選択はその他の記述を含めて検証し表示する()
    {
        var m = new FieldDefinition { Key = "ms", Label = "強み", Type = FieldType.MultiSelect, Options = "A\nB", AllowOtherText = true };
        Assert.Null(FormValidator.Validate(m, "A\nその他:C"));
        Assert.NotNull(FormValidator.Validate(m, "A\nX"));
        Assert.Equal("A、その他（C）", FormValidator.Display(m, "A\nその他:C"));
    }
}

public class TemplateAndCsvTests
{
    [Fact]
    public void 既定文の差込は未定義のものを残す()
    {
        var s = TemplateRenderer.Render("{{氏名}} 様 期限 {{ 期限 }} {{未定義}}", new Dictionary<string, string> { ["氏名"] = "山田", ["期限"] = "10/21" });
        Assert.Equal("山田 様 期限 10/21 {{未定義}}", s);
    }

    [Fact]
    public void CSVは引用符と改行を扱い数式として解釈される値を無害化する()
    {
        var rows = Csv.Parse("a,\"b,c\",\"d\"\"e\"\r\n\"改\n行\",x,\r\n");
        Assert.Equal(["a", "b,c", "d\"e"], rows[0]);
        Assert.Equal("改\n行", rows[1][0]);
        Assert.Equal("'=SUM(A1)", Csv.Escape("=SUM(A1)"));
        Assert.Equal("-100", Csv.Escape("-100"));   // 数値はそのまま
        var sjis = Csv.Encode("氏名\r\n", true);
        Assert.Equal("氏名\r\n", Csv.Decode(sjis));
        var utf8 = Csv.Encode("氏名\r\n", false);
        Assert.Equal(0xEF, utf8[0]);
        Assert.Equal("氏名\r\n", Csv.Decode(utf8));
    }

    [Fact]
    public void Webhookの署名と購読判定()
    {
        Assert.Equal("sha256=" + Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes("k"), Encoding.UTF8.GetBytes("{}"))).ToLowerInvariant(),
            Dispatcher.Sign("k", "{}"));
        var e = new WebhookEndpoint { Events = "application.*, contract.concluded" };
        Assert.True(Notifier.Subscribes(e, "application.submitted"));
        Assert.True(Notifier.Subscribes(e, "contract.concluded"));
        Assert.False(Notifier.Subscribes(e, "conditions.agreed"));
        Assert.True(Notifier.Subscribes(new WebhookEndpoint { Events = "*" }, "x"));
    }

    [Fact]
    public void DOCXはWordで開ける構造で出力する()
    {
        var bytes = DocxWriter.Write([DocBlock.Title("労働条件通知書"), DocBlock.Kv(("契約期間", "2027年4月1日〜<2028>&")), DocBlock.Table(["項目", "額"], [["基本給", "300,000 円"]]), DocBlock.Sign("会社")]);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("_rels/.rels"));
        using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var xml = r.ReadToEnd();
        System.Xml.Linq.XDocument.Parse(xml);   // 整形式であること
        Assert.Contains("&lt;2028&gt;&amp;", xml);
        Assert.Contains("労働条件通知書", xml);
    }

    [Fact]
    public void パスワードはハッシュで照合し弱いものを拒否する()
    {
        var h = Passwords.Hash("Reemploy2026!");
        Assert.True(Passwords.Verify("Reemploy2026!", h));
        Assert.False(Passwords.Verify("reemploy2026!", h));
        Assert.NotNull(Passwords.Weakness("short1"));
        Assert.NotNull(Passwords.Weakness("onlyletterslong"));
        Assert.Null(Passwords.Weakness("letters12345a"));
    }
}

public class FieldPolicyTests
{
    [Fact]
    public void 役割の既定より個別設定を優先し要配慮情報は既定で出力しない()
    {
        var f = new FieldDefinition { Id = 1, Key = "h", DefaultHr = FieldAccess.Read, DefaultDept = FieldAccess.Hidden, IsSensitive = true };
        Assert.Equal(FieldAccess.Read, FieldPolicy.RoleDefault(f, AccountRole.HrAdmin));
        Assert.Equal(FieldAccess.Hidden, FieldPolicy.RoleDefault(f, AccountRole.Dept));
        var acc = new EffectiveAccess(FieldAccess.Masked, false, false, true);
        Assert.True(acc.Visible);
        Assert.False(acc.CanRead);
        Assert.Equal("（未入力）", FieldPolicy.MaskedText(""));
        Assert.Contains("閲覧権限なし", FieldPolicy.MaskedText("持病あり"));
    }
}
