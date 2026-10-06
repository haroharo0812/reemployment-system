using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>ある項目について、あるアカウントに実際に効く権限。</summary>
public sealed record EffectiveAccess(FieldAccess Access, bool CanExport, bool CanViewHistory, bool Overridden)
{
    public bool Visible => Access >= FieldAccess.Masked;
    public bool CanRead => Access >= FieldAccess.Read;
    public bool CanEdit => Access == FieldAccess.Edit;
}

/// <summary>
/// 項目単位のアクセス制御。役割ごとの既定（FieldDefinition.Default*）を、アカウント個別の設定（FieldAccountSetting）が上書きする。
/// 汎用ページはページ単位の表示設定（PageAccountSetting）でも絞り込む。
/// </summary>
public sealed class FieldPolicy
{
    private readonly Account _account;
    private readonly Dictionary<int, FieldAccountSetting> _fieldOverrides;
    private readonly Dictionary<int, PageAccountSetting> _pageOverrides;

    private FieldPolicy(Account account, Dictionary<int, FieldAccountSetting> f, Dictionary<int, PageAccountSetting> p)
    {
        _account = account;
        _fieldOverrides = f;
        _pageOverrides = p;
    }

    public static async Task<FieldPolicy> ForAsync(AppDbContext db, Account account)
    {
        var f = await db.FieldAccountSettings.AsNoTracking().Where(x => x.AccountId == account.Id).ToDictionaryAsync(x => x.FieldDefinitionId);
        var p = await db.PageAccountSettings.AsNoTracking().Where(x => x.AccountId == account.Id).ToDictionaryAsync(x => x.GenericPageId);
        return new FieldPolicy(account, f, p);
    }

    public static FieldAccess RoleDefault(FieldDefinition f, AccountRole role) => role switch
    {
        AccountRole.Applicant => f.DefaultApplicant,
        AccountRole.Dept => f.DefaultDept,
        _ => f.DefaultHr,
    };

    public EffectiveAccess For(FieldDefinition f)
    {
        if (_fieldOverrides.TryGetValue(f.Id, out var o))
            return new EffectiveAccess(o.Access, o.CanExport, o.CanViewHistory, true);
        var access = RoleDefault(f, _account.Role);
        // 既定では、要配慮個人情報は出力対象外・人事以外は履歴も見せない
        var export = !f.IsSensitive && access >= FieldAccess.Read;
        var history = _account.Role is AccountRole.Hr or AccountRole.HrAdmin && access >= FieldAccess.Read;
        return new EffectiveAccess(access, export, history, false);
    }

    public bool PageVisible(GenericPage page)
        => !_pageOverrides.TryGetValue(page.Id, out var o) || o.Visible;

    public static string MaskedText(string value) => string.IsNullOrEmpty(value) ? "（未入力）" : "●●●●●（入力あり・閲覧権限なし）";
}

/// <summary>申請ページ・汎用ページの入力チェック（必須・文字数・数値範囲・形式・選択肢）。</summary>
public static class FormValidator
{
    public const string OtherPrefix = "その他:";

    /// <summary>1 項目を検証してエラー文を返す（問題なければ null）。</summary>
    public static string? Validate(FieldDefinition f, string? raw)
    {
        var v = (raw ?? "").Trim();
        var empty = v.Length == 0 || (f.Type is FieldType.Checkbox or FieldType.Consent && v != "true");
        if (empty)
        {
            if (!f.Required) return null;
            return f.Type switch
            {
                FieldType.Consent => $"「{f.Label}」への同意が必要です。",
                FieldType.Select or FieldType.Radio or FieldType.MultiSelect => $"「{f.Label}」を選択してください。",
                _ => $"「{f.Label}」を入力してください。",
            };
        }

        switch (f.Type)
        {
            case FieldType.Select or FieldType.Radio:
                {
                    var options = f.OptionList.ToList();
                    if (v.StartsWith(OtherPrefix) && f.AllowOtherText)
                    {
                        if (v.Length <= OtherPrefix.Length) return $"「{f.Label}」で「その他」を選んだ場合は内容を入力してください。";
                        break;
                    }
                    if (!options.Contains(v)) return $"「{f.Label}」は一覧から選択してください。";
                    break;
                }
            case FieldType.MultiSelect:
                {
                    var options = f.OptionList.ToHashSet();
                    foreach (var item in v.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (!options.Contains(item) && !(f.AllowOtherText && item.StartsWith(OtherPrefix)))
                            return $"「{f.Label}」は一覧から選択してください。";
                    break;
                }
            case FieldType.Number:
                {
                    if (!decimal.TryParse(v.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                        return $"「{f.Label}」は数値で入力してください。";
                    if (f.MinValue is { } min && n < min) return $"「{f.Label}」は {min:0.##} 以上で入力してください。";
                    if (f.MaxValue is { } max && n > max) return $"「{f.Label}」は {max:0.##} 以下で入力してください。";
                    break;
                }
            case FieldType.Date:
                if (!DateOnly.TryParse(v, CultureInfo.InvariantCulture, out _)) return $"「{f.Label}」は日付（例: 2027-04-01）で入力してください。";
                break;
            case FieldType.Email:
                if (!Regex.IsMatch(v, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) return $"「{f.Label}」はメールアドレスの形式で入力してください。";
                break;
            case FieldType.Tel:
                if (!Regex.IsMatch(v, @"^[0-9０-９+\-‐ー（）() ]{10,20}$")) return $"「{f.Label}」は電話番号（数字とハイフン）で入力してください。";
                break;
        }

        if (f.Type is FieldType.Text or FieldType.TextArea or FieldType.Email or FieldType.Tel
            || (f.Type is FieldType.Select or FieldType.Radio && v.StartsWith(OtherPrefix)))
        {
            var len = v.Replace("\r\n", "\n").Length;
            if (f.MinLength is { } minL && len < minL) return $"「{f.Label}」は {minL} 文字以上で入力してください（現在 {len} 文字）。";
            if (f.MaxLength is { } maxL && len > maxL) return $"「{f.Label}」は {maxL} 文字以内で入力してください（現在 {len} 文字）。";
        }

        if (!string.IsNullOrEmpty(f.Pattern) && f.Type is FieldType.Text or FieldType.Tel or FieldType.Email
            && !Regex.IsMatch(v, f.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200)))
            return string.IsNullOrEmpty(f.PatternMessage) ? $"「{f.Label}」の形式が正しくありません。" : f.PatternMessage;

        return null;
    }

    /// <summary>まとめて検証し、項目キー→エラー文を返す。</summary>
    public static Dictionary<string, string> ValidateAll(IEnumerable<FieldDefinition> fields, IReadOnlyDictionary<string, string?> values)
    {
        var errors = new Dictionary<string, string>();
        foreach (var f in fields)
        {
            values.TryGetValue(f.Key, out var v);
            var e = Validate(f, v);
            if (e is not null) errors[f.Key] = e;
        }
        return errors;
    }

    /// <summary>表示用の値（選択肢の「その他:」を整形、チェックを はい/いいえ に）。</summary>
    public static string Display(FieldDefinition f, string? v)
    {
        v ??= "";
        if (f.Type is FieldType.Checkbox or FieldType.Consent) return v == "true" ? (f.Type == FieldType.Consent ? "同意済" : "はい") : "—";
        if (v.Length == 0) return "—";
        if (v.StartsWith(OtherPrefix)) return "その他（" + v[OtherPrefix.Length..] + "）";
        if (f.Type == FieldType.MultiSelect) return string.Join("、", v.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.StartsWith(OtherPrefix) ? "その他（" + x[OtherPrefix.Length..] + "）" : x));
        return v;
    }
}
