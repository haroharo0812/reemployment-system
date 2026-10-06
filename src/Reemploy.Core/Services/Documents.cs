using System.IO.Compression;
using System.Net;
using System.Text;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>
/// 書類の構造化本文。HTML（画面・印刷）と DOCX（Word）の両方をこの 1 つの形から作る。
/// Kind: title / right（右寄せの行）/ heading / para / kv（2 列の表）/ table（見出し行付きの表）/ note / sign
/// </summary>
public sealed class DocBlock
{
    public string Kind { get; set; } = "para";
    public string Text { get; set; } = "";
    public List<List<string>> Rows { get; set; } = [];

    public static DocBlock Title(string t) => new() { Kind = "title", Text = t };
    public static DocBlock Right(string t) => new() { Kind = "right", Text = t };
    public static DocBlock Heading(string t) => new() { Kind = "heading", Text = t };
    public static DocBlock Para(string t) => new() { Kind = "para", Text = t };
    public static DocBlock Note(string t) => new() { Kind = "note", Text = t };
    public static DocBlock Kv(params (string K, string V)[] rows) => new() { Kind = "kv", Rows = rows.Select(r => new List<string> { r.K, r.V }).ToList() };
    public static DocBlock Table(List<string> header, IEnumerable<List<string>> rows) => new() { Kind = "table", Rows = [header, .. rows] };
    public static DocBlock Sign(params string[] lines) => new() { Kind = "sign", Rows = lines.Select(l => new List<string> { l }).ToList() };
}

public sealed record DocContext(
    ReemployApplication App, Employee Employee, ConditionSet Cond, ConditionSet? Previous, Memorandum Memo,
    IReadOnlyList<ExplanationRecord> Explanations, PolicySettings Policy, string DocNo, DateOnly IssueDate);

public static class DocumentFactory
{
    public static List<DocBlock> Build(DocType type, DocContext c) => type switch
    {
        DocType.DecisionNotice => Decision(c),
        DocType.LaborConditions => LaborConditions(c),
        DocType.Memorandum => MemorandumDoc(c),
        DocType.TreatmentExplanation => Treatment(c),
        DocType.SpecialMeasureNotice => SpecialMeasure(c),
        DocType.ChangeAgreement => ChangeAgreement(c),
        _ => [],
    };

    private static List<DocBlock> Header(DocContext c, string title) =>
    [
        DocBlock.Right($"文書番号 {c.DocNo}"),
        DocBlock.Right(Labels.Wareki(c.IssueDate)),
        DocBlock.Para($"{c.Employee.Name}　殿（社員番号 {c.Employee.EmployeeNo}）"),
        DocBlock.Right(c.Policy.CompanyName),
        DocBlock.Right(c.Policy.Get("Company.Representative")),
        DocBlock.Title(title),
    ];

    public static string WageText(ConditionSet x) => x.WageType switch
    {
        WageType.Hourly => $"時給 {x.BaseWage:#,0} 円",
        WageType.Daily => $"日給 {x.BaseWage:#,0} 円",
        _ => $"月給 {x.BaseWage:#,0} 円",
    };

    public static string HoursText(ConditionSet x)
        => $"始業 {x.StartTime}　終業 {x.EndTime}　休憩 {x.BreakMinutes} 分（1 日 {x.DailyMinutes / 60m:0.##} 時間・週 {x.DaysPerWeek} 日・週 {x.WeeklyHours:0.##} 時間）";

    public static string RenewalText(ConditionSet x)
        => !x.Renewable ? "更新しない"
            : $"更新する場合がある。判断基準: {x.RenewalCriteria}" + (x.HasRenewalCap ? $"\n更新上限: あり（{x.RenewalCapDetail}）" : "\n更新上限: なし");

    private static List<DocBlock> Decision(DocContext c)
    {
        var x = c.Cond;
        var b = Header(c, "再雇用決定通知書");
        b.Add(DocBlock.Para($"あなたから申出のありました定年退職後の再雇用について、下記のとおり再雇用することを決定しましたので通知します。"));
        b.Add(DocBlock.Heading("記"));
        b.Add(DocBlock.Kv(
            ("申請番号", c.App.ApplicationNo),
            ("定年退職日", Labels.Date(c.App.RetirementDate)),
            ("再雇用開始日", Labels.Date(x.ContractStart)),
            ("契約期間", $"{Labels.Date(x.ContractStart)} から {Labels.Date(x.ContractEnd)} まで"),
            ("所属・役職", $"{x.Department?.Name ?? ""}　{x.Position}".Trim()),
            ("勤務形態", Labels.Of(x.WorkStyle)),
            ("詳細", "労働条件通知書 兼 雇用契約書のとおり")));
        b.Add(DocBlock.Right("以上"));
        return b;
    }

    private static List<DocBlock> LaborConditions(DocContext c)
    {
        var x = c.Cond;
        var p = c.Policy;
        var b = Header(c, "労働条件通知書 兼 雇用契約書（有期雇用・定年後再雇用）");
        b.Add(DocBlock.Para("会社と本人は、次の労働条件により有期労働契約を締結する。"));
        b.Add(DocBlock.Kv(
            ("契約期間", $"期間の定めあり　{Labels.Date(x.ContractStart)} 〜 {Labels.Date(x.ContractEnd)}"),
            ("契約の更新", RenewalText(x)),
            ("就業の場所", $"（雇入れ直後）{x.WorkplaceInitial}\n（変更の範囲）{x.WorkplaceScope}"),
            ("従事すべき業務", $"（雇入れ直後）{x.DutiesInitial}\n（変更の範囲）{x.DutiesScope}"),
            ("所属・役職", $"{x.Department?.Name ?? ""}　{x.Position}".Trim()),
            ("勤務形態", Labels.Of(x.WorkStyle)),
            ("始業・終業・休憩", HoursText(x)),
            ("所定時間外労働", x.Overtime ? "あり（36 協定の範囲内）" : "原則としてなし"),
            ("休日", x.Holidays),
            ("休暇", x.AnnualLeaveContinued ? $"年次有給休暇は、勤続年数を入社日（{Labels.Date(c.Employee.HireDate)}）から通算して付与する。" : "年次有給休暇は法定どおり付与する。"),
            ("賃金", $"{WageText(x)}\n諸手当: {Blank(x.Allowances)}\n支払日: {x.PayDay}"),
            ("賞与", Blank(x.Bonus)),
            ("退職金", Blank(x.RetirementAllowance)),
            ("退職に関する事項", "契約期間満了による退職のほか、就業規則（再雇用規程を含む）に定める事由による。自己都合退職は 30 日前までに届け出ること。"),
            ("社会保険等", $"健康保険・厚生年金保険: {Labels.Of(x.SocialInsurance)}／雇用保険: {(x.EmploymentInsurance ? "加入" : "加入しない")}"),
            ("無期転換", x.SpecialMeasureApplied
                ? $"有期雇用特別措置法に基づく第二種計画認定（{p.Get("Company.SpecialMeasureCertNo")}）により、定年後引き続き雇用されている期間は無期転換申込権が発生しない。"
                : "通算契約期間が 5 年を超える場合は、労働契約法 18 条により無期労働契約への転換を申し込むことができる。"),
            ("待遇差の説明", x.ExplanationRightNotified
                ? "本人は、通常の労働者との待遇の相違の内容および理由について、会社に説明を求めることができる。会社は説明を求めたことを理由として不利益な取扱いをしない。"
                : "—"),
            ("その他", Blank(x.OtherTerms))));
        b.Add(DocBlock.Note("本通知書は、本人の希望により電子的方法で交付する場合があります。その場合は、書面に出力して保存してください。"));
        b.Add(DocBlock.Sign($"（会社）{p.CompanyName}　{p.Get("Company.Representative")}", $"（本人）住所・氏名　{c.Employee.Name}"));
        return b;
    }

    public static IEnumerable<(string Heading, string Text)> MemorandumClauses(ConditionSet x, Employee e, PolicySettings p)
    {
        yield return ("契約期間", $"{Labels.Date(x.ContractStart)} から {Labels.Date(x.ContractEnd)} までの有期雇用とする（勤務形態: {Labels.Of(x.WorkStyle)}）。");
        yield return ("契約の更新", RenewalText(x));
        yield return ("就業場所", $"雇入れ直後は「{x.WorkplaceInitial}」とし、変更の範囲は「{x.WorkplaceScope}」とする。");
        yield return ("業務内容", $"雇入れ直後は「{x.DutiesInitial}」とし、変更の範囲は「{x.DutiesScope}」とする。役職: {Blank(x.Position)}／定年前の職務との関係: {Labels.Of(x.DutySameness)}。");
        yield return ("労働時間・休日", $"{HoursText(x)}。休日: {x.Holidays}。所定時間外労働: {(x.Overtime ? "あり" : "原則なし")}。");
        var items = x.WageItems.OrderBy(w => w.SortOrder).Select(w => $"{w.Name} {w.AfterAmount:#,0} 円（定年前 {w.BeforeAmount:#,0} 円）").ToList();
        yield return ("賃金", $"{WageText(x)}。" + (items.Count > 0 ? "内訳: " + string.Join("、", items) + "。" : "") + $"諸手当: {Blank(x.Allowances)}。支払日: {x.PayDay}。");
        yield return ("賞与・退職金", $"賞与: {Blank(x.Bonus)}。退職金: {Blank(x.RetirementAllowance)}。");
        yield return ("年次有給休暇", x.AnnualLeaveContinued ? $"勤続年数は入社日（{Labels.Date(e.HireDate)}）から通算し、未消化の日数は時効の範囲で引き継ぐ。" : "法定どおり付与する。");
        yield return ("社会保険・雇用保険", $"健康保険・厚生年金保険は{Labels.Of(x.SocialInsurance)}、雇用保険は{(x.EmploymentInsurance ? "加入" : "加入しない")}とする。" + (x.SameDayReacquisition && x.SocialInsurance == SocialInsurance.Enrolled ? "定年退職日の翌日に資格を取り直す（同日得喪）手続を会社が行う。" : ""));
        if (x.SpecialMeasureApplied)
            yield return ("無期転換ルールの特例", "第二種計画認定により、定年後引き続き雇用されている期間は無期転換申込権が発生しないことを確認する。");
        yield return ("待遇の説明", "定年前および通常の労働者との待遇の相違の内容・理由について説明を受け、今後も説明を求めることができることを確認する。");
        if (!string.IsNullOrWhiteSpace(x.OtherTerms)) yield return ("その他", x.OtherTerms);
    }

    private static List<DocBlock> MemorandumDoc(DocContext c)
    {
        var m = c.Memo;
        var b = Header(c, $"覚書（再雇用に関する合意事項確認書）第 {m.Revision} 版");
        b.Add(DocBlock.Para(m.Preface));
        foreach (var cl in m.Clauses.OrderBy(x => x.Order))
        {
            b.Add(DocBlock.Heading($"第 {cl.Order} 条（{cl.Heading}）"));
            b.Add(DocBlock.Para(cl.Text));
        }
        b.Add(DocBlock.Kv(
            ("本人の確認", $"全 {m.Clauses.Count} 条項について「相違なし」と回答"),
            ("確認日時", Labels.DateTimeText(m.RespondedAt)),
            ("確認時の記録", $"IP {m.RespondIp}"),
            ("内容の指紋（SHA-256）", m.ContentHash)));
        b.Add(DocBlock.Sign($"（会社）{c.Policy.CompanyName}", $"（本人）{c.Employee.Name}"));
        return b;
    }

    private static List<DocBlock> Treatment(DocContext c)
    {
        var x = c.Cond;
        var b = Header(c, "待遇に関する説明書（パートタイム・有期雇用労働法第 14 条）");
        b.Add(DocBlock.Para("あなたの待遇について、比較対象となる通常の労働者（定年前のあなたと同等の職務に従事する正社員）との相違の内容と理由を、次のとおり説明します。"));
        b.Add(DocBlock.Heading("1. 職務の内容・人材活用の仕組み"));
        b.Add(DocBlock.Kv(
            ("職務の内容", $"{x.DutiesInitial}（定年前との関係: {Labels.Of(x.DutySameness)}）"),
            ("責任の程度", Blank(x.Position)),
            ("配置変更の範囲", $"就業場所: {x.WorkplaceScope}／業務: {x.DutiesScope}"),
            ("その他の事情", "定年後の再雇用であること（長期雇用を前提とした賃金体系から外れること、老齢厚生年金・高年齢雇用継続給付の受給が見込まれること等）")));
        b.Add(DocBlock.Heading("2. 賃金項目ごとの比較"));
        b.Add(DocBlock.Table(["項目", "定年前", "再雇用後", "性質・目的", "相違の理由"],
            x.WageItems.OrderBy(w => w.SortOrder).Select(w => new List<string> { w.Name, $"{w.BeforeAmount:#,0} 円", $"{w.AfterAmount:#,0} 円", w.Purpose, Blank(w.DifferenceReason) })));
        if (!string.IsNullOrWhiteSpace(x.TreatmentDifferenceReason))
        {
            b.Add(DocBlock.Heading("3. 総合的な理由（労使協議の経緯を含む）"));
            b.Add(DocBlock.Para(x.TreatmentDifferenceReason));
        }
        var rec = c.Explanations.Where(e => e.Kind is "待遇差の説明" or "労働条件の説明").ToList();
        if (rec.Count > 0)
        {
            b.Add(DocBlock.Heading("説明の記録"));
            b.Add(DocBlock.Table(["日時", "種別", "方法", "資料"], rec.Select(e => new List<string> { Labels.DateTimeText(e.HeldAt), e.Kind, e.Method, e.Materials })));
        }
        b.Add(DocBlock.Note("この説明に関して不明な点や、さらに説明を求めたい事項があれば、人事部までお申し出ください。説明を求めたことを理由として不利益な取扱いをすることはありません。"));
        return b;
    }

    private static List<DocBlock> SpecialMeasure(DocContext c)
    {
        var b = Header(c, "無期転換ルールの特例に関する説明書");
        b.Add(DocBlock.Para("専門的知識等を有する有期雇用労働者等に関する特別措置法に基づき、会社は定年後引き続き雇用される有期雇用労働者について、雇用管理に関する措置の計画（第二種計画）の認定を受けています。"));
        b.Add(DocBlock.Kv(
            ("認定", c.Policy.Get("Company.SpecialMeasureCertNo")),
            ("特例の内容", "定年後引き続き当社（およびグループの特殊関係事業主）に雇用されている期間は、労働契約法 18 条に定める無期転換申込権が発生しません。"),
            ("対象となる期間", $"{Labels.Date(c.Cond.ContractStart)} 以降、定年後引き続き雇用されている期間"),
            ("会社が講じる措置", "高年齢者の特性に配慮した配置・職務・職場環境の整備（再雇用規程に定めるとおり）")));
        return b;
    }

    private static List<DocBlock> ChangeAgreement(DocContext c)
    {
        var x = c.Cond;
        var prev = c.Previous!;
        var b = Header(c, "労働条件変更合意書");
        b.Add(DocBlock.Para($"会社と本人は、{Labels.Date(prev.ContractStart)} 付で締結した再雇用契約（勤務条件 第 {prev.Version} 版）の労働条件を、本人との協議を経て次のとおり変更することに合意する。"));
        b.Add(DocBlock.Table(["項目", "変更前", "変更後"], Diff(prev, x).Select(d => new List<string> { d.Item, d.Before, d.After })));
        b.Add(DocBlock.Kv(("変更の理由", Blank(x.ChangeReason)), ("適用日", Labels.Date(x.ContractStart > c.IssueDate ? x.ContractStart : c.IssueDate)), ("変更しない事項", "上記以外の労働条件は従前のとおりとする。")));
        b.Add(DocBlock.Sign($"（会社）{c.Policy.CompanyName}　{c.Policy.Get("Company.Representative")}", $"（本人）{c.Employee.Name}"));
        return b;
    }

    /// <summary>勤務条件の 2 つの版の差分（画面の比較表示・変更合意書で使う）。</summary>
    public static List<(string Item, string Before, string After)> Diff(ConditionSet a, ConditionSet b)
    {
        var list = new List<(string, string, string)>();
        void Add(string name, string x, string y) { if (x != y) list.Add((name, x, y)); }
        Add("契約期間", $"{Labels.Date(a.ContractStart)}〜{Labels.Date(a.ContractEnd)}", $"{Labels.Date(b.ContractStart)}〜{Labels.Date(b.ContractEnd)}");
        Add("勤務形態", Labels.Of(a.WorkStyle), Labels.Of(b.WorkStyle));
        Add("契約の更新", RenewalText(a), RenewalText(b));
        Add("就業場所（直後）", a.WorkplaceInitial, b.WorkplaceInitial);
        Add("就業場所（変更の範囲）", a.WorkplaceScope, b.WorkplaceScope);
        Add("業務（直後）", a.DutiesInitial, b.DutiesInitial);
        Add("業務（変更の範囲）", a.DutiesScope, b.DutiesScope);
        Add("役職", a.Position, b.Position);
        Add("労働時間", HoursText(a), HoursText(b));
        Add("休日", a.Holidays, b.Holidays);
        Add("賃金", WageText(a), WageText(b));
        Add("諸手当", a.Allowances, b.Allowances);
        Add("賞与", a.Bonus, b.Bonus);
        Add("社会保険", Labels.Of(a.SocialInsurance), Labels.Of(b.SocialInsurance));
        Add("雇用保険", a.EmploymentInsurance ? "加入" : "加入しない", b.EmploymentInsurance ? "加入" : "加入しない");
        Add("その他", a.OtherTerms, b.OtherTerms);
        var names = a.WageItems.Select(w => w.Name).Union(b.WageItems.Select(w => w.Name));
        foreach (var n in names)
        {
            var wa = a.WageItems.FirstOrDefault(w => w.Name == n);
            var wb = b.WageItems.FirstOrDefault(w => w.Name == n);
            Add($"賃金項目: {n}", wa is null ? "（なし）" : $"{wa.AfterAmount:#,0} 円", wb is null ? "（なし）" : $"{wb.AfterAmount:#,0} 円");
        }
        if (list.Count == 0) list.Add(("（変更なし）", "", ""));
        return list;
    }

    private static string Blank(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
}

public static class DocumentRenderer
{
    private static string H(string s) => WebUtility.HtmlEncode(s).Replace("\n", "<br>");

    public static string ToHtml(IEnumerable<DocBlock> blocks)
    {
        var sb = new StringBuilder("<article class=\"doc\">");
        foreach (var b in blocks)
        {
            switch (b.Kind)
            {
                case "title": sb.Append($"<h1 class=\"doc-title\">{H(b.Text)}</h1>"); break;
                case "right": sb.Append($"<p class=\"doc-right\">{H(b.Text)}</p>"); break;
                case "heading": sb.Append($"<h2 class=\"doc-heading\">{H(b.Text)}</h2>"); break;
                case "note": sb.Append($"<p class=\"doc-note\">{H(b.Text)}</p>"); break;
                case "kv":
                    sb.Append("<table class=\"doc-kv\">");
                    foreach (var r in b.Rows) sb.Append($"<tr><th>{H(r[0])}</th><td>{H(r[1])}</td></tr>");
                    sb.Append("</table>");
                    break;
                case "table":
                    sb.Append("<table class=\"doc-table\"><thead><tr>");
                    foreach (var h in b.Rows[0]) sb.Append($"<th>{H(h)}</th>");
                    sb.Append("</tr></thead><tbody>");
                    foreach (var r in b.Rows.Skip(1)) { sb.Append("<tr>"); foreach (var v in r) sb.Append($"<td>{H(v)}</td>"); sb.Append("</tr>"); }
                    sb.Append("</tbody></table>");
                    break;
                case "sign":
                    sb.Append("<div class=\"doc-sign\">");
                    foreach (var r in b.Rows) sb.Append($"<p>{H(r[0])}<span class=\"seal\">印</span></p>");
                    sb.Append("</div>");
                    break;
                default: sb.Append($"<p>{H(b.Text)}</p>"); break;
            }
        }
        return sb.Append("</article>").ToString();
    }
}

/// <summary>最小構成の DOCX 生成（外部パッケージなし）。段落・見出し・表だけを使う。</summary>
public static class DocxWriter
{
    private static string X(string s) => System.Security.SecurityElement.Escape(s) ?? "";

    private static string Run(string text, bool bold = false, int halfPoints = 21)
    {
        var parts = text.Split('\n');
        var sb = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            sb.Append("<w:r><w:rPr><w:rFonts w:ascii=\"Yu Mincho\" w:eastAsia=\"Yu Mincho\" w:hAnsi=\"Yu Mincho\"/>");
            if (bold) sb.Append("<w:b/>");
            sb.Append($"<w:sz w:val=\"{halfPoints}\"/></w:rPr>");
            if (i > 0) sb.Append("<w:br/>");
            sb.Append($"<w:t xml:space=\"preserve\">{X(parts[i])}</w:t></w:r>");
        }
        return sb.ToString();
    }

    private static string P(string text, string align = "left", bool bold = false, int size = 21, int after = 80)
        => $"<w:p><w:pPr><w:spacing w:after=\"{after}\"/><w:jc w:val=\"{align}\"/></w:pPr>{Run(text, bold, size)}</w:p>";

    private static string Cell(string text, int width, bool header)
        => $"<w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"dxa\"/>{(header ? "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"E8EDF5\"/>" : "")}</w:tcPr>{P(text, "left", header, 19, 0)}</w:tc>";

    private static string Table(List<List<string>> rows, bool firstColHeader, bool firstRowHeader)
    {
        var cols = rows.Max(r => r.Count);
        var total = 9300;
        var widths = cols == 2 ? new[] { 2300, 7000 } : Enumerable.Repeat(total / cols, cols).ToArray();
        var sb = new StringBuilder("<w:tbl><w:tblPr><w:tblW w:w=\"9300\" w:type=\"dxa\"/><w:tblBorders>");
        foreach (var e in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
            sb.Append($"<w:{e} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"8A94A6\"/>");
        sb.Append("</w:tblBorders><w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
        foreach (var w in widths) sb.Append($"<w:gridCol w:w=\"{w}\"/>");
        sb.Append("</w:tblGrid>");
        for (var r = 0; r < rows.Count; r++)
        {
            sb.Append("<w:tr>");
            for (var c = 0; c < cols; c++)
                sb.Append(Cell(c < rows[r].Count ? rows[r][c] : "", widths[c], (firstRowHeader && r == 0) || (firstColHeader && c == 0)));
            sb.Append("</w:tr>");
        }
        return sb.Append("</w:tbl>").Append(P("", after: 60)).ToString();
    }

    public static byte[] Write(IEnumerable<DocBlock> blocks)
    {
        var body = new StringBuilder();
        foreach (var b in blocks)
        {
            body.Append(b.Kind switch
            {
                "title" => P(b.Text, "center", true, 30, 240),
                "right" => P(b.Text, "right", after: 0),
                "heading" => P(b.Text, "left", true, 23, 80),
                "note" => P(b.Text, "left", false, 18, 120),
                "kv" => Table(b.Rows, true, false),
                "table" => Table(b.Rows, false, true),
                "sign" => string.Concat(b.Rows.Select(r => P(r[0] + "　　　　印", "right", after: 120))),
                _ => P(b.Text),
            });
        }
        var document = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
            + body
            + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1418\" w:right=\"1304\" w:bottom=\"1418\" w:left=\"1304\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr>"
            + "</w:body></w:document>";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Entry(string name, string content)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Entry("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
            Entry("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Entry("word/document.xml", document);
        }
        return ms.ToArray();
    }
}
