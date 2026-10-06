using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Web.Infrastructure;

/// <summary>項目定義に基づくフォームの入出力。入力名は f_{キー}、「その他」の自由記述は f_{キー}__other。</summary>
public static class FormBinding
{
    public const string Other = "その他";

    public static string Name(FieldDefinition f) => "f_" + f.Key;
    public static string OtherName(FieldDefinition f) => "f_" + f.Key + "__other";

    public static Dictionary<string, string?> Read(IFormCollection form, IEnumerable<FieldDefinition> fields)
    {
        var result = new Dictionary<string, string?>();
        foreach (var f in fields)
        {
            var name = Name(f);
            // 画面に出していない（非表示・閲覧のみの）項目は値を送らない＝変更しない
            if (!form.ContainsKey(name) && !form.ContainsKey(name + "__present")) continue;
            var raw = form[name];
            var other = form[OtherName(f)].ToString().Trim();
            switch (f.Type)
            {
                case FieldType.Checkbox or FieldType.Consent:
                    result[f.Key] = raw.Any(v => v == "true") ? "true" : "";
                    break;
                case FieldType.MultiSelect:
                    result[f.Key] = string.Join("\n", raw.Where(v => !string.IsNullOrEmpty(v))
                        .Select(v => v == Other && f.AllowOtherText ? FormValidator.OtherPrefix + other : v!));
                    break;
                case FieldType.Select or FieldType.Radio:
                    var v1 = raw.ToString();
                    result[f.Key] = v1 == Other && f.AllowOtherText && !f.OptionList.Contains(Other) ? FormValidator.OtherPrefix + other : v1;
                    break;
                default:
                    result[f.Key] = raw.ToString();
                    break;
            }
        }
        return result;
    }

    /// <summary>保存値を「選択値」と「その他の記述」に分ける。</summary>
    public static (HashSet<string> Selected, string OtherText) Split(FieldDefinition f, string? value)
    {
        var selected = new HashSet<string>();
        var other = "";
        foreach (var part in (value ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith(FormValidator.OtherPrefix)) { selected.Add(Other); other = part[FormValidator.OtherPrefix.Length..]; }
            else selected.Add(part);
        }
        return (selected, other);
    }

    public static IEnumerable<string> Options(FieldDefinition f)
    {
        var list = f.OptionList.ToList();
        if (f.AllowOtherText && !list.Contains(Other)) list.Add(Other);
        return list;
    }
}

/// <summary>_FieldInput 部分ビューのモデル。</summary>
public sealed record FieldInputModel(FieldDefinition Field, string? Value, EffectiveAccess Access, string? Error);
