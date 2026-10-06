using System.Net;
using Microsoft.AspNetCore.Html;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Web.Infrastructure;

/// <summary>画面の小さな部品（状態バッジ・期限表示など）。</summary>
public static class Ui
{
    private static string H(string s) => WebUtility.HtmlEncode(s);

    public static IHtmlContent Status(AppStatus s) => new HtmlString($"<span class=\"badge tone-{Labels.Tone(s)}\">{H(Labels.Of(s))}</span>");

    public static IHtmlContent Badge(string text, string tone, bool plain = false) => new HtmlString($"<span class=\"badge tone-{tone}{(plain ? " plain" : "")}\">{H(text)}</span>");

    public static IHtmlContent Check(CheckResult? r) => r is null ? Badge("未判断", "gray") : Badge(Labels.Of(r.Value), Labels.Tone(r.Value));

    /// <summary>期限の表示（超過・3 日以内・それ以外で色と文言を変える）。</summary>
    public static IHtmlContent Due(DateOnly? due, DateOnly today, bool completed = false)
    {
        if (due is null) return new HtmlString("<span class=\"muted\">—</span>");
        var d = due.Value;
        if (completed) return new HtmlString($"<span class=\"due ok\">{d:M/d} 完了</span>");
        var left = d.DayNumber - today.DayNumber;
        return left switch
        {
            < 0 => new HtmlString($"<span class=\"due over\">⚠ {d:M/d}（{-left}日超過）</span>"),
            0 => new HtmlString($"<span class=\"due over\">⚠ {d:M/d}（本日）</span>"),
            <= 3 => new HtmlString($"<span class=\"due soon\">{d:M/d}（あと{left}日）</span>"),
            _ => new HtmlString($"<span class=\"due ok\">{d:M/d}（あと{left}日）</span>"),
        };
    }

    public static string DueClass(DateOnly? due, DateOnly today)
    {
        if (due is null) return "";
        var left = due.Value.DayNumber - today.DayNumber;
        return left <= 0 ? "is-over" : left <= 3 ? "is-soon" : "";
    }

    public static string Initial(string name) => string.IsNullOrEmpty(name) ? "?" : name[..1];

    /// <summary>応募者向けの段階表示（6 段階）。</summary>
    public static readonly (string Name, AppStatus[] Covers)[] ApplicantSteps =
    [
        ("応募", [AppStatus.Draft]),
        ("部署審査", [AppStatus.DeptReview, AppStatus.DeptApproval]),
        ("人事確認", [AppStatus.HrCheck, AppStatus.MemoPreparing, AppStatus.Renegotiating]),
        ("覚書の確認", [AppStatus.MemoConfirming, AppStatus.MemoDisputed]),
        ("書類の受領", [AppStatus.MemoAgreed, AppStatus.DocsIssued]),
        ("契約締結", [AppStatus.Contracted]),
    ];

    public static int StepIndex(AppStatus s)
    {
        for (var i = 0; i < ApplicantSteps.Length; i++) if (ApplicantSteps[i].Covers.Contains(s)) return i;
        return -1;
    }

    /// <summary>人事向け: いまの状態で次にやること。</summary>
    public static string NextAction(AppStatus s) => s switch
    {
        AppStatus.Draft => "応募者が入力中です。",
        AppStatus.DeptReview => "受入部署の審査待ちです。期限が近ければ催促してください。",
        AppStatus.DeptApproval => "受入部署の部署長の承認待ちです。",
        AppStatus.HrCheck => "勤務条件を確認・調整し、法令・規程チェックを実行して最終判断を付けてください。",
        AppStatus.MemoPreparing => "覚書の文面を確認し、本人へ送付してください。",
        AppStatus.MemoConfirming => "本人の覚書確認待ちです。",
        AppStatus.MemoDisputed => "本人から相違の申出があります。チャットで確認し、条件見直しか文言修正を選んでください。",
        AppStatus.MemoAgreed => "覚書に合意済みです。契約書類一式を発行してください。",
        AppStatus.DocsIssued => "本人の書類受領待ちです（書面交付の場合は代理で受領を記録）。",
        AppStatus.Contracted => "契約締結済みです。入社手続チェックを確認してください。",
        AppStatus.Renegotiating => "再交渉中です。新しい版の勤務条件を作成するか、取りやめてください。",
        _ => "終了した申請です。",
    };
}
