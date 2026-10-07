using Reemploy.Core.Domain;

namespace Reemploy.Core.Data;

/// <summary>初期マスタ（制度値・既定文・項目定義など）。</summary>
public static class SeedMasters
{
    public const string MinimumWageSource = "厚生労働省「地域別最低賃金の全国一覧」（令和7年度・令和8年度）https://www.mhlw.go.jp/stf/seisakunitsuite/bunya/koyou_roudou/roudoukijun/minimumichiran/ 2026-10-06 取得";

    /// <summary>都道府県, 令和7年度額, 発効日, 令和8年度額, 発効日（厚生労働省の一覧から転記）。</summary>
    public static readonly (string Pref, int R7, string R7From, int R8, string R8From)[] MinimumWages =
    [
        ("北海道", 1075, "2025-10-04", 1131, "2026-10-01"), ("青森", 1029, "2025-11-21", 1090, "2026-10-29"),
        ("岩手", 1031, "2025-12-01", 1090, "2026-12-01"), ("宮城", 1038, "2025-10-04", 1098, "2026-10-01"),
        ("秋田", 1031, "2026-03-31", 1090, "2026-10-14"), ("山形", 1032, "2025-12-23", 1092, "2026-10-30"),
        ("福島", 1033, "2026-01-01", 1094, "2026-10-16"), ("茨城", 1074, "2025-10-12", 1136, "2026-10-18"),
        ("栃木", 1068, "2025-10-01", 1125, "2026-10-01"), ("群馬", 1063, "2026-03-01", 1120, "2026-10-03"),
        ("埼玉", 1141, "2025-11-01", 1196, "2026-10-01"), ("千葉", 1140, "2025-10-03", 1195, "2026-10-01"),
        ("東京", 1226, "2025-10-03", 1280, "2026-10-01"), ("神奈川", 1225, "2025-10-04", 1279, "2026-10-01"),
        ("新潟", 1050, "2025-10-02", 1108, "2026-10-01"), ("富山", 1062, "2025-10-12", 1119, "2026-10-01"),
        ("石川", 1054, "2025-10-08", 1113, "2026-10-03"), ("福井", 1053, "2025-10-08", 1112, "2026-10-04"),
        ("山梨", 1052, "2025-12-01", 1113, "2026-11-01"), ("長野", 1061, "2025-10-03", 1117, "2026-10-02"),
        ("岐阜", 1065, "2025-10-18", 1121, "2026-10-01"), ("静岡", 1097, "2025-11-01", 1154, "2026-10-15"),
        ("愛知", 1140, "2025-10-18", 1195, "2026-10-01"), ("三重", 1087, "2025-11-21", 1143, "2026-10-01"),
        ("滋賀", 1080, "2025-10-05", 1136, "2026-10-03"), ("京都", 1122, "2025-11-21", 1180, "2026-11-16"),
        ("大阪", 1177, "2025-10-16", 1231, "2026-10-01"), ("兵庫", 1116, "2025-10-04", 1172, "2026-10-01"),
        ("奈良", 1051, "2025-11-16", 1107, "2026-10-04"), ("和歌山", 1045, "2025-11-01", 1101, "2026-10-03"),
        ("鳥取", 1030, "2025-10-04", 1090, "2026-10-03"), ("島根", 1033, "2025-11-17", 1092, "2026-10-10"),
        ("岡山", 1047, "2025-12-01", 1104, "2026-10-02"), ("広島", 1085, "2025-11-01", 1141, "2026-10-11"),
        ("山口", 1043, "2025-10-16", 1101, "2026-10-08"), ("徳島", 1046, "2026-01-01", 1103, "2026-11-01"),
        ("香川", 1036, "2025-10-18", 1092, "2026-10-01"), ("愛媛", 1033, "2025-12-01", 1093, "2026-11-01"),
        ("高知", 1023, "2025-12-01", 1086, "2026-10-29"), ("福岡", 1057, "2025-11-16", 1114, "2026-10-04"),
        ("佐賀", 1030, "2025-11-21", 1095, "2026-11-15"), ("長崎", 1031, "2025-12-01", 1087, "2026-11-02"),
        ("熊本", 1034, "2026-01-01", 1092, "2026-12-01"), ("大分", 1035, "2026-01-01", 1096, "2026-11-01"),
        ("宮崎", 1023, "2025-11-16", 1085, "2026-10-24"), ("鹿児島", 1026, "2025-11-01", 1090, "2026-10-25"),
        ("沖縄", 1023, "2025-12-01", 1086, "2026-12-02"),
    ];

    public static Location[] Locations() =>
    [
        new() { Code = "TKY", Name = "本社（東京・丸の内）", Prefecture = "東京", SortOrder = 1 },
        new() { Code = "TKY2", Name = "東京技術センター（江東区）", Prefecture = "東京", SortOrder = 2 },
        new() { Code = "YKH", Name = "横浜事業所", Prefecture = "神奈川", SortOrder = 3 },
        new() { Code = "SPR", Name = "札幌支店", Prefecture = "北海道", SortOrder = 4 },
        new() { Code = "SDI", Name = "仙台支店", Prefecture = "宮城", SortOrder = 5 },
        new() { Code = "NGY", Name = "名古屋支社", Prefecture = "愛知", SortOrder = 6 },
        new() { Code = "OSK", Name = "大阪支社", Prefecture = "大阪", SortOrder = 7 },
        new() { Code = "HRS", Name = "広島支店", Prefecture = "広島", SortOrder = 8 },
        new() { Code = "FKO", Name = "福岡支社", Prefecture = "福岡", SortOrder = 9 },
        new() { Code = "KMT", Name = "熊本工場", Prefecture = "熊本", SortOrder = 10 },
        new() { Code = "NGT", Name = "新潟工場", Prefecture = "新潟", SortOrder = 11 },
        new() { Code = "SGP", Name = "シンガポール駐在員事務所", Prefecture = null, Country = "SG", IsOverseas = true, SortOrder = 20 },
        new() { Code = "BKK", Name = "バンコク駐在員事務所", Prefecture = null, Country = "TH", IsOverseas = true, SortOrder = 21 },
    ];

    /// <summary>部署（コード, 名称, 親コード, 拠点コード）。</summary>
    public static readonly (string Code, string Name, string? Parent, string Loc)[] Departments =
    [
        ("H100", "人事部", null, "TKY"),
        ("H110", "人事部 人事企画課", "H100", "TKY"),
        ("G200", "経営企画部", null, "TKY"),
        ("F300", "経理財務部", null, "TKY"),
        ("E400", "技術本部 設計開発部", null, "TKY2"),
        ("E410", "技術本部 品質保証部", null, "YKH"),
        ("M500", "生産本部 熊本工場 製造課", null, "KMT"),
        ("M510", "生産本部 新潟工場 保全課", null, "NGT"),
        ("S600", "営業本部 東日本営業部", null, "TKY"),
        ("S610", "営業本部 中部営業部", null, "NGY"),
        ("S620", "営業本部 西日本営業部", null, "OSK"),
        ("S630", "営業本部 九州営業所", null, "FKO"),
        ("A700", "総務部 施設管理課", null, "TKY"),
        ("T800", "人材開発センター", null, "TKY"),
        ("I900", "海外事業部 アジア課", null, "TKY"),
    ];

    public static List<FieldDefinition> ApplicationFields(IEnumerable<string> locationNames)
    {
        var order = 0;
        FieldDefinition F(string key, string label, FieldType type, string section, bool required = false, string options = "",
            string help = "", int? min = null, int? max = null, bool sensitive = false, bool other = false,
            FieldAccess app = FieldAccess.Edit, FieldAccess dept = FieldAccess.Read, FieldAccess hr = FieldAccess.Read, string placeholder = "")
            => new()
            {
                Page = FormPage.Application, Key = key, Label = label, Type = type, Section = section, Required = required, Options = options,
                HelpText = help, MinLength = min, MaxLength = max, IsSensitive = sensitive, AllowOtherText = other, SortOrder = ++order,
                DefaultApplicant = app, DefaultDept = dept, DefaultHr = hr, Placeholder = placeholder,
            };

        return
        [
            F("work_style", "希望する勤務形態", FieldType.Radio, "希望する働き方", true,
                "フルタイム（週5日・1日7.5時間）\n短時間勤務（1日5〜6時間）\n日数限定（週3〜4日）",
                "定年前と同じフルタイム勤務のほか、短時間・日数限定も選べます。"),
            F("days_per_week", "希望する週の勤務日数", FieldType.Select, "希望する働き方", true, "5日\n4日\n3日"),
            F("desired_location", "希望する勤務地", FieldType.Select, "希望する働き方", true,
                "現在の勤務地\n" + string.Join("\n", locationNames), "一覧にない場合は「その他」を選んで入力してください。", max: 100, other: true),
            F("relocation", "転居を伴う異動", FieldType.Radio, "希望する働き方", true,
                "転居を伴う異動も可\n転居を伴わない範囲で可\n現在の勤務地のみを希望"),
            F("desired_duties", "希望する業務（自由記述）", FieldType.TextArea, "希望する働き方", false,
                help: "受入ポスト以外に希望があれば記入してください。", max: 400, placeholder: "例: 品質保証業務の後進育成、設計レビューの支援 など"),
            F("career_summary", "これまでの主な職務経験", FieldType.TextArea, "経験・スキル", true,
                help: "担当業務・役職・期間を中心に記入してください。", min: 30, max: 1000, placeholder: "例: 1990年入社。設計開発部で制御機器の設計を担当し、2015年から課長として…"),
            F("strengths", "活かしたい強み（複数選択可）", FieldType.MultiSelect, "経験・スキル", true,
                "技術・専門知識の継承\n若手の育成・指導\n顧客・取引先との関係維持\n品質・安全管理\n業務改善・DX\n管理・調整業務\n海外業務・語学", other: true, max: 100),
            F("licenses", "保有資格・免許", FieldType.TextArea, "経験・スキル", false, max: 500, placeholder: "例: 第一種電気工事士、TOEIC 750点、普通自動車免許"),
            F("pc_skill", "PC・業務システムの利用", FieldType.Select, "経験・スキル", true,
                "日常業務で問題なく使える\n基本操作は可能\n支援があれば使える"),
            F("motivation", "再雇用後に取り組みたいこと", FieldType.TextArea, "経験・スキル", true,
                help: "受入部署の審査で参考にします。", min: 20, max: 800),
            F("health_consideration", "健康面で配慮を希望する事項", FieldType.Radio, "健康・生活", true,
                "特になし\n配慮を希望する事項がある", "人事部のみが閲覧します（受入部署には配慮内容のみを必要な範囲で共有します）。",
                sensitive: true, dept: FieldAccess.Masked),
            F("health_detail", "配慮を希望する内容", FieldType.TextArea, "健康・生活", false,
                help: "通院・勤務時間・作業内容など、配慮を希望する内容を記入してください。", max: 500, sensitive: true, dept: FieldAccess.Hidden),
            F("pension_status", "老齢厚生年金の受給状況", FieldType.Select, "健康・生活", false,
                "受給中（特別支給を含む）\n65歳から受給予定\n繰下げを検討中\n未定・わからない", "在職老齢年金の試算・ご案内に使います。", dept: FieldAccess.Hidden),
            F("benefit_intent", "高年齢雇用継続給付", FieldType.Select, "健康・生活", false,
                "対象であれば申請を希望する\n申請を希望しない\n説明を聞いてから決めたい", "定年前より賃金が75%未満に下がる場合に雇用保険から支給されます（上限は賃金の10%）。", dept: FieldAccess.Hidden),
            F("emergency_tel", "日中に連絡がつく電話番号", FieldType.Tel, "健康・生活", true, placeholder: "090-1234-5678", dept: FieldAccess.Masked),
            F("contact_email", "私用のメールアドレス（任意）", FieldType.Email, "健康・生活", false, max: 200, dept: FieldAccess.Hidden,
                help: "退職後も連絡が取れるアドレスがあれば記入してください。"),
            F("consent_privacy", "個人情報の取扱いへの同意", FieldType.Consent, "確認・同意", true,
                help: "入力した情報を再雇用の審査・契約手続・社会保険等の手続に利用することに同意します。"),
            F("consent_sensitive", "健康情報（要配慮個人情報）の取得への同意", FieldType.Consent, "確認・同意", false,
                help: "健康面の配慮事項を記入した場合は、就業上の配慮のために人事部が取得・利用することに同意してください。"),
            F("remarks", "その他、人事部への連絡事項", FieldType.TextArea, "確認・同意", false, max: 500),
        ];
    }

    public static List<(GenericPage Page, List<FieldDefinition> Fields)> GenericPages()
    {
        FieldDefinition F(string key, string label, FieldType type, int order, bool required = false, string options = "", string help = "",
            int? max = null, FieldAccess app = FieldAccess.Edit, FieldAccess dept = FieldAccess.Hidden, FieldAccess hr = FieldAccess.Read)
            => new()
            {
                Page = FormPage.General, Key = key, Label = label, Type = type, Required = required, Options = options, HelpText = help, MaxLength = max,
                SortOrder = order, DefaultApplicant = app, DefaultDept = dept, DefaultHr = hr,
            };
        return
        [
            (new GenericPage { Code = "commute", Title = "通勤経路の確認", Description = "再雇用後の通勤経路と手段を入力してください（通勤手当の計算に使います）。", FillerRole = AccountRole.Applicant, ShowFromStatus = AppStatus.MemoPreparing, SortOrder = 1 },
            [
                F("commute_method", "通勤手段", FieldType.Select, 1, true, "電車・バス\n自家用車\n徒歩・自転車\nその他"),
                F("commute_route", "通勤経路", FieldType.TextArea, 2, true, help: "自宅最寄り駅から勤務地までの経路", max: 300),
                F("commute_cost", "1 か月の定期代（円）", FieldType.Number, 3, false),
            ]),
            (new GenericPage { Code = "dept_onboarding", Title = "受入準備チェック", Description = "受入部署で着任までに準備する事項です。", FillerRole = AccountRole.Dept, ShowFromStatus = AppStatus.HrCheck, SortOrder = 2 },
            [
                F("onb_mentor", "受入担当者（氏名）", FieldType.Text, 1, true, max: 60, app: FieldAccess.Read, dept: FieldAccess.Edit),
                F("onb_seat", "座席・ロッカーの準備", FieldType.Checkbox, 2, app: FieldAccess.Hidden, dept: FieldAccess.Edit),
                F("onb_pc", "PC・業務アカウントの準備", FieldType.Checkbox, 3, app: FieldAccess.Hidden, dept: FieldAccess.Edit),
                F("onb_plan", "着任後 1 か月の業務計画", FieldType.TextArea, 4, false, max: 1000, app: FieldAccess.Read, dept: FieldAccess.Edit),
            ]),
            (new GenericPage { Code = "hr_procedures", Title = "入社手続チェック（人事）", Description = "社会保険・給付・システム登録などの手続の進捗です。", FillerRole = AccountRole.Hr, ShowFromStatus = AppStatus.MemoAgreed, SortOrder = 3 },
            [
                F("hrp_sameday", "同日得喪の添付書類を確認した", FieldType.Checkbox, 1, app: FieldAccess.Hidden, hr: FieldAccess.Edit),
                F("hrp_benefit", "高年齢雇用継続給付", FieldType.Select, 2, false, "申請予定\n申請しない（本人希望）\n対象外", app: FieldAccess.Hidden, hr: FieldAccess.Edit),
                F("hrp_pension", "在職老齢年金の説明を行った", FieldType.Checkbox, 3, app: FieldAccess.Hidden, hr: FieldAccess.Edit),
                F("hrp_payroll", "給与システムへ登録した", FieldType.Checkbox, 4, app: FieldAccess.Hidden, hr: FieldAccess.Edit),
                F("hrp_note", "手続メモ", FieldType.TextArea, 5, false, max: 1000, app: FieldAccess.Hidden, hr: FieldAccess.Edit),
            ]),
        ];
    }

    public static DeadlineRule[] DeadlineRules() =>
    [
        new() { Stage = DeadlineStage.DeptReview, Name = "部署審査", Base = DeadlineBase.Submission, Days = 10, BusinessDays = true, Responsible = RecipientKind.Responsible, SortOrder = 1 },
        new() { Stage = DeadlineStage.HrCheck, Name = "人事確認", Base = DeadlineBase.PreviousStage, Days = 5, BusinessDays = true, Responsible = RecipientKind.Hr, SortOrder = 2 },
        new() { Stage = DeadlineStage.MemoConfirm, Name = "覚書の本人確認", Base = DeadlineBase.PreviousStage, Days = 7, BusinessDays = true, Responsible = RecipientKind.Applicant, SortOrder = 3 },
        new() { Stage = DeadlineStage.DocsIssue, Name = "書類発行", Base = DeadlineBase.PreviousStage, Days = 3, BusinessDays = true, Responsible = RecipientKind.Hr, SortOrder = 4 },
        new() { Stage = DeadlineStage.Contract, Name = "契約締結（書類受領）", Base = DeadlineBase.RetirementDate, Days = -10, BusinessDays = true, Responsible = RecipientKind.Applicant, SortOrder = 5 },
    ];

    public static AutomationRule[] AutomationRules() =>
    [
        new() { Name = "部署審査の期限 3 日前に催促", Kind = AutomationKind.DeadlineReminder, Stage = DeadlineStage.DeptReview, Days = 3, IntervalDays = 2, TemplateCode = "REMIND_DEPT", Recipient = RecipientKind.Responsible, SortOrder = 1 },
        new() { Name = "人事確認の期限 2 日前に担当者へ", Kind = AutomationKind.DeadlineReminder, Stage = DeadlineStage.HrCheck, Days = 2, IntervalDays = 1, TemplateCode = "REMIND_HR", Recipient = RecipientKind.Responsible, SortOrder = 2 },
        new() { Name = "覚書確認の期限 3 日前に本人へ", Kind = AutomationKind.DeadlineReminder, Stage = DeadlineStage.MemoConfirm, Days = 3, IntervalDays = 2, TemplateCode = "REMIND_APPLICANT", Recipient = RecipientKind.Responsible, SortOrder = 3 },
        new() { Name = "書類発行の期限 1 日前に担当者へ", Kind = AutomationKind.DeadlineReminder, Stage = DeadlineStage.DocsIssue, Days = 1, IntervalDays = 1, TemplateCode = "REMIND_HR", Recipient = RecipientKind.Responsible, SortOrder = 4 },
        new() { Name = "書類受領の期限 3 日前に本人へ", Kind = AutomationKind.DeadlineReminder, Stage = DeadlineStage.Contract, Days = 3, IntervalDays = 2, TemplateCode = "REMIND_APPLICANT", Recipient = RecipientKind.Responsible, SortOrder = 5 },
        new() { Name = "部署審査の期限超過を部署長へ", Kind = AutomationKind.OverdueEscalation, Stage = DeadlineStage.DeptReview, Days = 1, IntervalDays = 2, TemplateCode = "OVERDUE_ESCALATION", Recipient = RecipientKind.DeptApprover, SortOrder = 6 },
        new() { Name = "期限超過を人事担当へエスカレーション", Kind = AutomationKind.OverdueEscalation, Stage = null, Days = 1, IntervalDays = 1, TemplateCode = "OVERDUE_ESCALATION", Recipient = RecipientKind.Hr, SortOrder = 7 },
    ];

    private const string Sign = "\n\n――――――――――――――――\n{{会社名}} 人事部 再雇用制度担当\n本メールはシステムから自動送信しています。返信はシステム内のチャットをご利用ください。";

    public static MailTemplate[] MailTemplates() =>
    [
        T("INVITE", "応募アカウントのご案内", "【{{会社名}}】定年後の再雇用制度のご案内と応募ページのご利用について",
            "{{氏名}} 様\n\n長年にわたり当社の業務にご尽力いただき、誠にありがとうございます。\n{{氏名}} 様は {{定年日}} に定年を迎えられる予定です。\n\n当社では、定年後も引き続きご活躍いただくための再雇用制度を設けています。\n下記の URL から初回のパスワードを設定し、応募ページをご確認ください（有効期限 14 日）。\n\n{{URL}}" + Sign,
            "社員マスタ取込で応募アカウントを作成したとき"),
        T("APPLY_INVITATION", "未応募者への応募案内", "【{{会社名}}】再雇用制度への応募についてのご案内",
            "{{氏名}} 様\n\n{{定年日}} の定年退職後の働き方について、再雇用制度への応募を受け付けています。\nご希望の有無にかかわらず、応募ページで意向をお知らせください。\n\n{{URL}}" + Sign,
            "人事が定年到達予定者へ一括で案内するとき"),
        T("APPLY_RECEIVED", "応募受付の通知", "【{{会社名}}】再雇用の応募を受け付けました（{{申請番号}}）",
            "{{氏名}} 様\n\n再雇用制度への応募を受け付けました。\n申請番号: {{申請番号}}\n今後、受入部署での審査、人事部での確認を経て、合意事項（覚書）をご確認いただきます。\n進み具合は「再雇用確認ページ」でいつでもご覧いただけます。\n\n{{URL}}" + Sign,
            "応募者が申請を提出したとき"),
        T("DEPT_ASSIGNED", "受入部署への審査依頼", "【再雇用】審査のお願い：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{部署名}} を受入部署とする再雇用の応募がありました。\n氏名: {{氏名}}（社員番号 {{社員番号}}）\n定年退職日: {{定年日}}\n\n審査と勤務条件の提案をお願いします。\n{{URL}}" + Sign,
            "受入部署が割り当てられたとき"),
        T("DEPT_APPROVAL_REQUEST", "部署長への承認依頼", "【再雇用】審査結果の承認依頼：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{部署名}} の担当者から、再雇用応募の審査結果が提出されました。内容をご確認のうえ承認をお願いします。\n{{URL}}" + Sign,
            "部署の担当者が審査を提出したとき"),
        T("HR_CHECK_REQUEST", "人事確認の依頼", "【再雇用】人事確認の依頼：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n受入部署の審査が完了しました。法令・社内規程の確認をお願いします。\n{{URL}}" + Sign,
            "部署の審査が承認されたとき"),
        T("RETURNED", "人事からの差戻し", "【再雇用】人事部から差戻しがありました（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{氏名}} さんの再雇用審査について、人事部から差戻しがありました。内容をご確認ください。\n{{URL}}" + Sign,
            "人事が部署へ差し戻したとき"),
        T("MEMO_SENT", "覚書の確認依頼", "【{{会社名}}】再雇用の合意事項（覚書）のご確認のお願い",
            "{{氏名}} 様\n\n再雇用後の勤務条件について、合意事項（覚書）を作成しました。\n各条項の内容をご確認いただき、相違がなければ「相違なし」、異なる点があれば「相違あり」としてお知らせください。\n\n{{URL}}" + Sign,
            "人事が覚書を送付したとき"),
        T("MEMO_AGREED", "覚書合意の通知", "【再雇用】覚書に合意しました：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{氏名}} さんが覚書に合意しました。契約書類の発行をお願いします。\n{{URL}}" + Sign,
            "本人が覚書に合意したとき"),
        T("MEMO_DISPUTED", "相違の申出の通知", "【再雇用】覚書に相違の申出があります：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{氏名}} さんから覚書の内容について相違の申出がありました。内容を確認し、対応してください。\n{{URL}}" + Sign,
            "本人が相違ありと回答したとき"),
        T("DOCS_ISSUED", "契約書類の発行通知", "【{{会社名}}】再雇用の契約書類を発行しました",
            "{{氏名}} 様\n\n再雇用に関する契約書類一式を発行しました。\n各書類の内容をご確認のうえ、「受領を確認」を押してください。印刷・Word 形式での保存もできます。\n\n{{URL}}" + Sign,
            "人事が書類を発行したとき"),
        T("CONTRACTED", "契約締結の通知", "【再雇用】契約締結：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{氏名}} さんの再雇用契約が締結されました（開始予定日 {{開始予定日}}）。\n入社手続チェックの残りを進めてください。\n{{URL}}" + Sign,
            "全書類の受領確認がそろったとき"),
        T("RENEGOTIATION", "再交渉の申出", "【再雇用】条件変更（再交渉）の申出：{{氏名}} さん（{{申請番号}}）",
            "{{宛先名}} 様\n\n{{氏名}} さんの再雇用条件について、変更の申出（再交渉）がありました。\n{{URL}}" + Sign,
            "合意後に条件変更が申し出られたとき"),
        T("REMIND_DEPT", "部署審査の催促", "【再雇用】審査期限が近づいています：{{氏名}} さん（期限 {{期限}}）",
            "{{宛先名}} 様\n\n{{氏名}} さん（{{申請番号}}）の{{期限名}}の期限は {{期限}} です（残り {{残日数}} 日）。\nお手数ですが、期限までに審査をお願いします。\n{{URL}}" + Sign,
            "部署審査の期限が近いとき（自動・手動）"),
        T("REMIND_HR", "人事担当への催促", "【再雇用】{{期限名}}の期限が近づいています（{{申請番号}}・期限 {{期限}}）",
            "{{宛先名}} 様\n\n{{氏名}} さん（{{申請番号}}）の{{期限名}}の期限は {{期限}} です（残り {{残日数}} 日）。\n{{URL}}" + Sign,
            "人事の工程の期限が近いとき"),
        T("REMIND_APPLICANT", "本人への催促", "【{{会社名}}】再雇用手続のご確認のお願い（期限 {{期限}}）",
            "{{氏名}} 様\n\n再雇用の手続で、{{期限名}}をお願いしています。期限は {{期限}} です。\nお忙しいところ恐れ入りますが、再雇用確認ページからご確認ください。\n\n{{URL}}" + Sign,
            "本人の工程（覚書確認・書類受領）の期限が近いとき"),
        T("OVERDUE_ESCALATION", "期限超過のエスカレーション", "【再雇用・期限超過】{{期限名}}：{{氏名}} さん（{{超過日数}} 日超過）",
            "{{宛先名}} 様\n\n{{氏名}} さん（{{申請番号}}）の{{期限名}}が期限（{{期限}}）を {{超過日数}} 日過ぎています。\n定年退職日（{{定年日}}）までに契約を締結できるよう、状況の確認をお願いします。\n{{URL}}" + Sign,
            "期限を過ぎたとき"),
        T("GENERAL_NOTICE", "人事部からの一般連絡", "【{{会社名}}】再雇用手続についてのご連絡",
            "{{宛先名}} 様\n\n再雇用手続（{{申請番号}}）について、人事部からご連絡があります。システムにログインしてご確認ください。\n{{URL}}" + Sign,
            "一覧から選んで手動で送る汎用連絡"),
        T("CONSIDER_REQUEST", "受入部署への検討依頼", "【再雇用】受入のご検討のお願い：{{氏名}} さん（{{申請番号}}）",
            "{{宛先部署}} ご担当者様\n\n再雇用制度に応募された {{氏名}} さん（現所属 {{現所属}}、定年退職日 {{定年日}}）について、現在募集中の受入ポストに条件の合うものがありません。\n\n【本人の希望】\n・勤務形態: {{希望勤務形態}}（{{希望日数}}）\n・勤務地: {{希望勤務地}}（{{転居}}）\n・活かしたい強み: {{強み}}\n・希望する業務: {{希望業務}}\n\n【これまでの経験】\n{{経験}}\n\n65 歳までは希望者全員の継続雇用が必要なため、貴部署での受入（業務の切り出しを含む）をご検討いただけないでしょうか。\n{{回答期限}} までに、システムの「マッチング・検討依頼」からご回答をお願いいたします。",
            "合う受入ポストが無い応募者について、人事が受入部署へ検討を依頼するとき（人事が文面を編集して送信）"),
        T("CONSIDER_RESPONSE", "検討依頼への回答の通知", "【再雇用】検討依頼への回答：{{氏名}} さん（{{部署名}}）",
            "{{宛先名}} 様\n\n{{部署名}} から、{{氏名}} さん（{{申請番号}}）の受入の検討依頼に回答がありました。\n回答: {{回答}}\n{{回答内容}}\n\n{{URL}}" + Sign,
            "受入部署が検討依頼に回答したとき"),
        T("MATCH_INTEREST", "受入部署の受入意向の通知", "【再雇用】受入の意向：{{氏名}} さん（{{部署名}}）",
            "{{宛先名}} 様\n\n{{部署名}} から、自部署の受入ポストに合う応募者 {{氏名}} さん（{{申請番号}}）について、受入の意向が寄せられました。\n{{コメント}}\n\n{{URL}}" + Sign,
            "受入部署がマッチング一覧から受入の意向を伝えたとき"),
    ];

    private static MailTemplate T(string code, string name, string subject, string body, string purpose)
        => new() { Code = code, Name = name, Subject = subject, Body = body, Purpose = purpose };
}
