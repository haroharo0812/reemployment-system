using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Core.Data;

/// <summary>初期データ。マスタはキー単位で不足分だけ入れる（既存の設定を上書きしない）。デモデータは空の DB にだけ入れる。</summary>
public static class Seeder
{
    public const string DemoPassword = "Reemploy2026!";

    public static async Task SeedMastersAsync(AppDbContext db)
    {
        foreach (var d in PolicySettings.Definitions)
            if (!await db.Settings.AnyAsync(s => s.Key == d.Key))
                db.Settings.Add(new Setting { Key = d.Key, Value = d.Default, Description = d.Description, Group = d.Group });
        await db.SaveChangesAsync();

        foreach (var m in SeedMasters.MinimumWages)
        {
            foreach (var (amount, from) in new[] { (m.R7, m.R7From), (m.R8, m.R8From) })
            {
                var date = DateOnly.Parse(from, CultureInfo.InvariantCulture);
                if (!await db.MinimumWages.AnyAsync(x => x.Prefecture == m.Pref && x.EffectiveFrom == date))
                    db.MinimumWages.Add(new MinimumWage { Prefecture = m.Pref, Amount = amount, EffectiveFrom = date, Source = SeedMasters.MinimumWageSource });
            }
        }
        foreach (var l in SeedMasters.Locations())
            if (!await db.Locations.AnyAsync(x => x.Code == l.Code)) db.Locations.Add(l);
        await db.SaveChangesAsync();

        var locs = await db.Locations.ToDictionaryAsync(l => l.Code);
        var order = 0;
        foreach (var d in SeedMasters.Departments)
        {
            order++;
            if (await db.Departments.AnyAsync(x => x.Code == d.Code)) continue;
            var parent = d.Parent is null ? null : await db.Departments.FirstOrDefaultAsync(x => x.Code == d.Parent);
            db.Departments.Add(new Department { Code = d.Code, Name = d.Name, ParentId = parent?.Id, LocationId = locs[d.Loc].Id, SortOrder = order, IsAccepting = !d.Code.StartsWith('H') });
            await db.SaveChangesAsync();
        }

        if (!await db.Fields.AnyAsync(f => f.Page == FormPage.Application))
        {
            db.Fields.AddRange(SeedMasters.ApplicationFields(locs.Values.OrderBy(l => l.SortOrder).Select(l => l.Name)));
            await db.SaveChangesAsync();
        }
        foreach (var (page, fields) in SeedMasters.GenericPages())
        {
            if (await db.GenericPages.AnyAsync(p => p.Code == page.Code)) continue;
            page.Fields = fields;
            db.GenericPages.Add(page);
            await db.SaveChangesAsync();
        }
        foreach (var r in SeedMasters.DeadlineRules())
            if (!await db.DeadlineRules.AnyAsync(x => x.Stage == r.Stage)) db.DeadlineRules.Add(r);
        if (!await db.AutomationRules.AnyAsync()) db.AutomationRules.AddRange(SeedMasters.AutomationRules());
        foreach (var t in SeedMasters.MailTemplates())
            if (!await db.MailTemplates.AnyAsync(x => x.Code == t.Code)) { t.UpdatedAt = db.Now; db.MailTemplates.Add(t); }
        // 会社休日（年末年始）
        for (var y = db.Today.Year - 1; y <= db.Today.Year + 2; y++)
        {
            foreach (var (m, d) in new[] { (12, 29), (12, 30), (12, 31), (1, 2), (1, 3) })
            {
                var date = new DateOnly(y, m, d);
                if (!await db.Holidays.AnyAsync(h => h.Date == date)) db.Holidays.Add(new CompanyHoliday { Date = date, Name = "年末年始休暇" });
            }
        }
        await db.SaveChangesAsync();

        if (!await db.Accounts.AnyAsync(a => a.Role == AccountRole.HrAdmin))
        {
            db.Accounts.Add(new Account { LoginId = "hradmin", DisplayName = "人事部 管理者", Email = "hradmin@example.co.jp", Role = AccountRole.HrAdmin, PasswordHash = Passwords.Hash(DemoPassword), CreatedAt = db.Now });
            await db.SaveChangesAsync();
        }
    }

    // ───────────────────────── デモデータ ─────────────────────────

    private sealed record Person(string No, string Name, string Kana, int RetireInDays, string Dept, string Loc, decimal Salary, string Title, string Grade, int HireYear);

    public static async Task SeedDemoAsync(AppDbContext db)
    {
        if (await db.Employees.AnyAsync()) return;
        // 途中で失敗したときに中途半端なデモデータが残らないよう、1 つのトランザクションで入れる
        await using var tx = await db.Database.BeginTransactionAsync();
        var p = await PolicySettings.LoadAsync(db);
        var depts = await db.Departments.ToDictionaryAsync(d => d.Code);
        var locs = await db.Locations.ToDictionaryAsync(l => l.Code);
        var hash = Passwords.Hash(DemoPassword);

        // 人事・受入部署のアカウント
        Account Staff(string login, string name, AccountRole role, string? dept = null, bool approver = false)
        {
            var a = new Account
            {
                LoginId = login, DisplayName = name, Email = $"{login}@example.co.jp", Role = role, PasswordHash = hash, CreatedAt = db.Now,
                DepartmentId = dept is null ? null : depts[dept].Id, IsDeptApprover = approver,
            };
            db.Accounts.Add(a);
            return a;
        }
        var hr1 = Staff("hr.sato", "佐藤 美咲（人事）", AccountRole.Hr, "H110");
        var hr2 = Staff("hr.tanaka", "田中 健一（人事）", AccountRole.Hr, "H110");
        var hr3 = Staff("hr.kobayashi", "小林 由香（人事）", AccountRole.Hr, "H110");
        var devLead = Staff("dev.suzuki", "鈴木 誠（設計開発部 課長）", AccountRole.Dept, "E400");
        var devHead = Staff("dev.takahashi", "高橋 修（設計開発部 部長）", AccountRole.Dept, "E400", true);
        var qaLead = Staff("qa.ito", "伊藤 直子（品質保証部 課長）", AccountRole.Dept, "E410");
        var qaHead = Staff("qa.watanabe", "渡辺 剛（品質保証部 部長）", AccountRole.Dept, "E410", true);
        var mfgHead = Staff("mfg.yamamoto", "山本 隆（熊本工場 製造課長）", AccountRole.Dept, "M500", true);
        var salesHead = Staff("sales.nakamura", "中村 亮（西日本営業部 部長）", AccountRole.Dept, "S620", true);
        var tcHead = Staff("tc.kato", "加藤 恵（人材開発センター長）", AccountRole.Dept, "T800", true);
        Staff("fac.yoshida", "吉田 聡（施設管理課長）", AccountRole.Dept, "A700", true);
        Staff("ngy.yamada", "山田 浩二（中部営業部 部長）", AccountRole.Dept, "S610", true);
        await db.SaveChangesAsync();

        // 受入ポスト
        AcceptancePost Post(string dept, string title, string desc, string skills, string loc, WorkStyle ws, int days, WageType wt, decimal min, decimal max, int head = 1)
        {
            var post = new AcceptancePost
            {
                DepartmentId = depts[dept].Id, Title = title, Description = desc, RequiredSkills = skills, LocationId = locs[loc].Id, WorkStyle = ws,
                DaysPerWeek = days, WageType = wt, WageMin = min, WageMax = max, Headcount = head, CreatedAt = db.Now,
            };
            db.Posts.Add(post);
            return post;
        }
        var pDev = Post("E400", "設計レビュー・技術継承アドバイザー", "制御機器の設計レビュー、若手設計者への技術指導、設計標準書の整備を担当します。", "機械・電気設計の実務経験 10 年以上", "TKY2", WorkStyle.FullTime, 5, WageType.Monthly, 320000, 380000, 2);
        var pQa = Post("E410", "品質監査スペシャリスト", "取引先の品質監査、社内工程監査、品質教育の講師を担当します。", "品質保証・ISO 9001 監査の経験", "YKH", WorkStyle.FullTime, 5, WageType.Monthly, 300000, 350000);
        var pMfg = Post("M500", "製造現場の安全・技能指導員", "製造ラインの安全巡視、技能検定の指導、設備の小改善を担当します。", "製造現場の経験・安全衛生の知識", "KMT", WorkStyle.ShortTime, 4, WageType.Hourly, 1800, 2200, 2);
        var pSales = Post("S620", "顧客リレーション担当（西日本）", "重要顧客との関係維持、後任営業担当への引継ぎ支援を担当します。", "法人営業の経験", "OSK", WorkStyle.FullTime, 5, WageType.Monthly, 300000, 360000);
        var pTc = Post("T800", "社内講師（技術・ビジネス研修）", "新入社員・中堅社員向け研修の講師と教材作成を担当します。週 3〜4 日勤務。", "指導経験・資料作成", "TKY", WorkStyle.Alternate, 4, WageType.Daily, 18000, 22000);
        Post("A700", "施設・設備管理アドバイザー", "本社ビルの設備保全計画、業者管理の支援を担当します。", "建築設備・電気設備の知識", "TKY", WorkStyle.FullTime, 5, WageType.Monthly, 280000, 320000);
        Post("S610", "代理店支援担当（中部）", "代理店の営業支援と技術説明を担当します。", "営業経験", "NGY", WorkStyle.FullTime, 5, WageType.Monthly, 290000, 330000);
        await db.SaveChangesAsync();

        // 社員（定年到達予定者）
        var people = new Person[]
        {
            new("10020345", "青木 一郎", "アオキ イチロウ", 150, "E400", "TKY2", 520000, "課長", "M2", 1990),
            new("10020412", "石井 和子", "イシイ カズコ", 120, "E410", "YKH", 480000, "主任", "S3", 1991),
            new("10020518", "上田 博之", "ウエダ ヒロユキ", 110, "M500", "KMT", 410000, "職長", "S2", 1989),
            new("10020623", "遠藤 正樹", "エンドウ マサキ", 100, "S620", "OSK", 560000, "部長代理", "M3", 1990),
            new("10020731", "大野 裕子", "オオノ ユウコ", 90, "T800", "TKY", 450000, "課長", "M1", 1992),
            new("10020846", "岡田 茂", "オカダ シゲル", 85, "E400", "TKY2", 500000, "主査", "M1", 1990),
            new("10020957", "加藤 信二", "カトウ シンジ", 80, "E410", "YKH", 470000, "主任", "S3", 1991),
            new("10021068", "木村 恵美", "キムラ エミ", 75, "S620", "OSK", 430000, "主任", "S2", 1992),
            new("10021179", "久保 達也", "クボ タツヤ", 70, "M500", "KMT", 390000, "班長", "S2", 1990),
            new("10021284", "小島 浩", "コジマ ヒロシ", 65, "E400", "TKY2", 540000, "課長", "M2", 1989),
            new("10021395", "斉藤 典子", "サイトウ ノリコ", 60, "T800", "TKY", 440000, "主任", "S3", 1992),
            new("10021406", "酒井 勉", "サカイ ツトム", 55, "S620", "OSK", 510000, "課長", "M1", 1990),
            new("10021517", "清水 弘", "シミズ ヒロシ", 50, "E410", "YKH", 490000, "主査", "M1", 1991),
            new("10021628", "関 美和", "セキ ミワ", 45, "E400", "TKY2", 460000, "主任", "S3", 1992),
            new("10021739", "高田 誠一", "タカダ セイイチ", 160, "S610", "NGY", 500000, "課長", "M1", 1990),
            new("10021840", "千葉 洋子", "チバ ヨウコ", 170, "A700", "TKY", 420000, "主任", "S2", 1991),
            new("10021951", "土屋 康夫", "ツチヤ ヤスオ", 175, "I900", "SGP", 600000, "所長", "M3", 1989),
            new("10022062", "中島 修", "ナカジマ オサム", 300, "E400", "TKY2", 530000, "課長", "M2", 1991),
        };
        var emps = new List<Employee>();
        foreach (var x in people)
        {
            // 定年退職日（月末）が今日から約 RetireInDays 日後になるように生年月日を逆算する
            var target = db.Today.AddDays(x.RetireInDays);
            var reachMonth = new DateOnly(target.Year, target.Month, 1);
            var birth = new DateOnly(reachMonth.Year - p.Int("Retirement.Age"), reachMonth.Month, Math.Min(15, DateTime.DaysInMonth(reachMonth.Year - 60, reachMonth.Month))).AddDays(1);
            var e = new Employee
            {
                EmployeeNo = x.No, Name = x.Name, Kana = x.Kana, BirthDate = birth, HireDate = new DateOnly(x.HireYear, 4, 1),
                DepartmentId = depts[x.Dept].Id, LocationId = locs[x.Loc].Id, Email = $"emp{x.No}@example.co.jp", JobGrade = x.Grade, JobTitle = x.Title,
                MonthlySalary = x.Salary, UpdatedAt = db.Now,
            };
            e.RetirementDate = AgeRules.RetirementDate(birth, p);
            db.Employees.Add(e);
            emps.Add(e);
        }
        await db.SaveChangesAsync();
        var accounts = new List<Account>();
        foreach (var e in emps)
        {
            var a = new Account { LoginId = e.EmployeeNo, DisplayName = e.Name, Email = e.Email, Role = AccountRole.Applicant, EmployeeId = e.Id, DepartmentId = e.DepartmentId, PasswordHash = hash, CreatedAt = db.Now };
            db.Accounts.Add(a);
            accounts.Add(a);
        }
        await db.SaveChangesAsync();

        var wf = new Workflow(db);
        var fields = await db.Fields.Where(f => f.Page == FormPage.Application).ToListAsync();
        var locNames = locs.Values.ToDictionary(l => l.Code, l => l.Name);

        Dictionary<string, string?> Answers(int i, string loc, bool health = false) => new()
        {
            ["work_style"] = i % 3 == 0 ? "短時間勤務（1日5〜6時間）" : "フルタイム（週5日・1日7.5時間）",
            ["days_per_week"] = i % 3 == 0 ? "4日" : "5日",
            ["desired_location"] = i % 4 == 0 ? "現在の勤務地" : locNames[loc],
            ["relocation"] = "転居を伴わない範囲で可",
            ["desired_duties"] = "これまでの経験を活かし、後進の育成と業務標準化に貢献したいと考えています。",
            ["career_summary"] = "入社以来、設計・品質・現場改善の各部門で実務を担当し、直近 10 年はチームのリーダーとして後進の指導と業務改善を推進してきました。",
            ["strengths"] = i % 2 == 0 ? "技術・専門知識の継承\n若手の育成・指導" : "顧客・取引先との関係維持\n業務改善・DX",
            ["licenses"] = i % 2 == 0 ? "技術士（機械部門）、第一種衛生管理者" : "普通自動車免許、TOEIC 700点",
            ["pc_skill"] = "日常業務で問題なく使える",
            ["motivation"] = "培ってきた知識と人脈を次の世代へ確実に引き継ぎ、部署の成果に貢献したいです。",
            ["health_consideration"] = health ? "配慮を希望する事項がある" : "特になし",
            ["health_detail"] = health ? "月 1 回の通院のため、平日に半日の休暇を取得したい。" : "",
            ["pension_status"] = "65歳から受給予定",
            ["benefit_intent"] = "説明を聞いてから決めたい",
            ["emergency_tel"] = $"090-1234-{5600 + i:D4}",
            ["consent_privacy"] = "true",
            ["consent_sensitive"] = health ? "true" : "",
        };

        async Task<ReemployApplication> Apply(int i, AcceptancePost? first, AcceptancePost? second, bool submit = true, bool health = false)
        {
            var applicant = accounts[i];
            var app = await wf.GetOrCreateDraftAsync(applicant);
            await wf.SaveFieldsAsync(app.Id, applicant, Answers(i, people[i].Loc, health), FormPage.Application);
            await wf.SaveApplicantChoicesAsync(app.Id, applicant, first?.Id, second?.Id, i % 5 != 4);
            if (submit) await wf.SubmitAsync(app.Id, applicant);
            return app;
        }
        Account DeptHead(ReemployApplication app)
        {
            var code = depts.Values.First(d => d.Id == app.AssignedDepartmentId).Code;
            return code switch { "E400" => devHead, "E410" => qaHead, "M500" => mfgHead, "S620" => salesHead, "T800" => tcHead, _ => devHead };
        }
        var good = new ReviewInput { Decision = ReviewDecision.Accept, ScoreSkill = 5, ScoreMotivation = 4, ScoreFit = 4, Comment = "豊富な経験があり、技術継承の要として期待できる。" };

        async Task DeptPropose(ReemployApplication app, Account by)
        {
            var c = (await wf.CurrentDraftConditionAsync(app.Id))!;
            await wf.UpdateConditionAsync(c.Id, by, x =>
            {
                if (string.IsNullOrWhiteSpace(x.DutiesInitial)) x.DutiesInitial = "担当分野の業務支援および後進への技術指導";
                x.LocationId ??= app.Employee!.LocationId;
                if (string.IsNullOrWhiteSpace(x.WorkplaceInitial)) x.WorkplaceInitial = locs.Values.First(l => l.Id == x.LocationId).Name;
            });
        }
        async Task ToHr(ReemployApplication app, ReviewInput? input = null)
        {
            await DeptPropose(app, DeptHead(app));
            await wf.SubmitReviewAsync(app.Id, DeptHead(app), input ?? good);
        }
        async Task PrepareHr(ReemployApplication app, Account hr)
        {
            var c = (await wf.CurrentDraftConditionAsync(app.Id))!;
            var items = c.WageItems.Select(w => new WageItem
            {
                Name = w.Name, BeforeAmount = w.BeforeAmount, AfterAmount = w.AfterAmount, Purpose = w.Purpose,
                DifferenceReason = w.AfterAmount < w.BeforeAmount ? "役職・管理責任を外れ、職務の範囲と責任の程度が定年前より限定されるため。賃金決定にあたり労働組合と協議済み（2026 年 春季交渉）。" : "",
            }).ToList();
            await wf.UpdateConditionAsync(c.Id, hr, x => x.TreatmentDifferenceReason = "定年後再雇用であり、職責の範囲が限定されること、老齢厚生年金等の受給が見込まれることを総合的に考慮した。", items);
            await wf.AddExplanationAsync(app.Id, hr, "待遇差の説明", db.Now.AddDays(-1), "資料を用いた口頭説明（オンライン面談）", "待遇に関する説明資料 v2026.10", "賃金項目ごとの比較と理由、説明を求めることができる旨を説明した。本人から質問なし。");
            await wf.RunComplianceAsync(app.Id, hr);
            var round = await db.ComplianceChecks.Where(x => x.ApplicationId == app.Id).MaxAsync(x => x.Round);
            foreach (var ch in await db.ComplianceChecks.Where(x => x.ApplicationId == app.Id && x.Round == round && x.FinalResult == null).ToListAsync())
                await wf.SetCheckResultAsync(ch.Id, hr, CheckResult.Ok, "添付書類・記録を確認済み（デモデータ）");
        }
        async Task ToMemo(ReemployApplication app, Account hr)
        {
            await PrepareHr(app, hr);
            await wf.CompleteHrCheckAsync(app.Id, hr);
            await wf.SendMemoAsync(app.Id, hr);
        }
        async Task Agree(ReemployApplication app, Account applicant)
        {
            var m = (await wf.CurrentMemoAsync(app.Id))!;
            await wf.RespondMemoAsync(app.Id, applicant, m.Clauses.ToDictionary(c => c.Id, c => (true, "")), "", "10.0.0.15", "Mozilla/5.0 (Demo)");
        }
        async Task Contract(ReemployApplication app, Account hr, Account applicant)
        {
            var docs = await wf.IssueDocumentsAsync(app.Id, hr);
            foreach (var d in docs) await wf.ConfirmReceiptAsync(d.Id, applicant);
        }
        Account HrOf(ReemployApplication app) => new[] { hr1, hr2, hr3 }.First(h => h.Id == app.HrOwnerId);

        // 0: 契約締結済
        var a0 = await Apply(0, pDev, null);
        await ToHr(a0); await ToMemo(a0, HrOf(a0)); await Agree(a0, accounts[0]); await Contract(a0, HrOf(a0), accounts[0]);
        // 1: 書類発行済（受領待ち）
        var a1 = await Apply(1, pQa, null);
        await ToHr(a1); await ToMemo(a1, HrOf(a1)); await Agree(a1, accounts[1]); await wf.IssueDocumentsAsync(a1.Id, HrOf(a1));
        // 2: 本人確認中（覚書）
        var a2 = await Apply(2, pMfg, null);
        await ToHr(a2); await ToMemo(a2, HrOf(a2));
        // 3: 相違の申出あり
        var a3 = await Apply(3, pSales, null);
        await ToHr(a3); await ToMemo(a3, HrOf(a3));
        var m3 = (await wf.CurrentMemoAsync(a3.Id))!;
        await wf.RespondMemoAsync(a3.Id, accounts[3], m3.Clauses.ToDictionary(c => c.Id, c => c.Heading == "労働時間・休日" ? (false, "面談では週 4 日勤務と伺っていました。週 5 日になっています。") : (true, "")),
            "勤務日数の確認をお願いします。", "10.0.0.21", "Mozilla/5.0 (Demo)");
        // 4: 人事確認中（チェック実行済・未判断あり）
        var a4 = await Apply(4, pTc, null, health: true);
        await ToHr(a4);
        await wf.RunComplianceAsync(a4.Id, HrOf(a4));
        // 5: 部署長承認待ち
        var a5 = await Apply(5, pDev, pQa);
        await DeptPropose(a5, devLead);
        await wf.SubmitReviewAsync(a5.Id, devLead, good);
        // 6: 部署審査中（期限超過のデモ）
        var a6 = await Apply(6, pQa, null);
        foreach (var d in await db.Deadlines.Where(x => x.ApplicationId == a6.Id).ToListAsync())
        {
            d.DueDate = d.Stage == DeadlineStage.DeptReview ? db.Today.AddDays(-2) : d.DueDate;
            d.ChangeReason = "デモ用に期限超過の状態を作成";
            d.AutoSet = false;
        }
        await db.SaveChangesAsync();
        // 7: 部署審査中（期限間近）
        var a7 = await Apply(7, pSales, null);
        var d7 = await db.Deadlines.FirstAsync(x => x.ApplicationId == a7.Id && x.Stage == DeadlineStage.DeptReview);
        d7.DueDate = db.Today.AddDays(2); d7.ChangeReason = "デモ用に期限間近の状態を作成"; d7.AutoSet = false;
        await db.SaveChangesAsync();
        // 8: 受入不可 → 人事確認中（別部署の検討が必要）
        var a8 = await Apply(8, pMfg, pTc);
        await wf.SubmitReviewAsync(a8.Id, mfgHead, new ReviewInput
        {
            Decision = ReviewDecision.Decline, ScoreSkill = 3, ScoreMotivation = 4, ScoreFit = 2, Comment = "製造課では短時間勤務の受入枠が埋まった。",
            DeclineReason = "受入枠（2 名）が他の応募者で充足したため。本人の能力・勤務態度の問題ではない。",
        });
        // 9: 契約締結後に再交渉 → 第 2 版で再締結
        var a9 = await Apply(9, pDev, null);
        await ToHr(a9); await ToMemo(a9, HrOf(a9)); await Agree(a9, accounts[9]); await Contract(a9, HrOf(a9), accounts[9]);
        await wf.OpenRenegotiationAsync(a9.Id, accounts[9], "勤務日数", "家族の介護のため、週 4 日勤務に変更したい。");
        var c9 = await wf.StartRenegotiationDraftAsync(a9.Id, HrOf(a9));
        await wf.UpdateConditionAsync(c9.Id, HrOf(a9), x =>
        {
            x.WorkStyle = WorkStyle.Alternate; x.DaysPerWeek = 4; x.BaseWage = Money.Round100(x.BaseWage * 0.8m);
        }, c9.WageItems.Select(w => new WageItem { Name = w.Name, BeforeAmount = w.BeforeAmount, AfterAmount = w.Name == "基本給" ? Money.Round100(w.AfterAmount * 0.8m) : w.AfterAmount, Purpose = w.Purpose, DifferenceReason = w.Name == "基本給" ? "勤務日数を週 5 日から週 4 日に変更したことに伴い、所定労働時間に比例して減額。" : w.DifferenceReason }).ToList());
        await wf.AddExplanationAsync(a9.Id, HrOf(a9), "条件交渉の経緯", db.Now, "対面面談", "勤務日数変更の試算表", "本人の申出（介護）を受け、週 4 日勤務・賃金は時間比例とすることで合意。");
        await wf.RunComplianceAsync(a9.Id, HrOf(a9));
        var r9 = await db.ComplianceChecks.Where(x => x.ApplicationId == a9.Id).MaxAsync(x => x.Round);
        foreach (var ch in await db.ComplianceChecks.Where(x => x.ApplicationId == a9.Id && x.Round == r9 && x.FinalResult == null).ToListAsync())
            await wf.SetCheckResultAsync(ch.Id, HrOf(a9), CheckResult.Ok, "確認済み（デモデータ）");
        await wf.CompleteHrCheckAsync(a9.Id, HrOf(a9));
        await wf.SendMemoAsync(a9.Id, HrOf(a9));
        await Agree(a9, accounts[9]);
        await Contract(a9, HrOf(a9), accounts[9]);
        // 10: 契約締結後、再交渉中
        var a10 = await Apply(10, pTc, null);
        await ToHr(a10); await ToMemo(a10, HrOf(a10)); await Agree(a10, accounts[10]); await Contract(a10, HrOf(a10), accounts[10]);
        await wf.OpenRenegotiationAsync(a10.Id, HrOf(a10), "業務内容", "研修体系の見直しに伴い、e ラーニング教材の制作を業務に追加したい。");
        // 11: 取下げ
        var a11 = await Apply(11, pSales, null);
        await wf.WithdrawAsync(a11.Id, accounts[11], "家業を継ぐことになったため、再雇用を希望しないこととしました。");
        // 12: 覚書作成中
        var a12 = await Apply(12, pQa, null);
        await ToHr(a12); await PrepareHr(a12, HrOf(a12)); await wf.CompleteHrCheckAsync(a12.Id, HrOf(a12));
        // 13: 下書き（入力途中）
        var a13 = await wf.GetOrCreateDraftAsync(accounts[13]);
        await wf.SaveFieldsAsync(a13.Id, accounts[13], new Dictionary<string, string?> { ["work_style"] = "フルタイム（週5日・1日7.5時間）", ["days_per_week"] = "5日" }, FormPage.Application);
        // 14〜17: 未応募（14 は応募受付前）

        // チャットのサンプル
        var chat = new ChatService(db);
        async Task Talk(ReemployApplication app, string titlePrefix, params (Account By, string Text)[] lines)
        {
            var t = await db.ChatThreads.FirstAsync(x => x.ApplicationId == app.Id && x.Title.StartsWith(titlePrefix));
            foreach (var (by, text) in lines) await chat.PostAsync(t.Id, by, text);
        }
        await Talk(a3, "ご本人", (HrOf(a3), "覚書のご確認ありがとうございます。勤務日数の件、面談記録を確認のうえご連絡します。"), (accounts[3], "よろしくお願いします。週 4 日での勤務を希望しています。"));
        await Talk(a3, "受入部署", (HrOf(a3), "遠藤さんから週 4 日勤務の希望が出ています。受入可能かご確認ください。"), (salesHead, "週 4 日でも顧客対応は可能です。条件の見直しで進めてください。"));
        await Talk(a2, "ご本人", (HrOf(a2), "覚書をお送りしました。ご不明な点があればこちらでお知らせください。"));
        await Talk(a8, "受入部署", (mfgHead, "製造課の短時間枠が埋まってしまいました。人材開発センターでの受入を検討いただけないでしょうか。"));
        await Talk(a10, "ご本人", (HrOf(a10), "研修体系の見直しに伴い、業務内容の追加についてご相談させてください。"), (accounts[10], "承知しました。教材制作は経験がありますので前向きに検討します。"));

        // 健康情報の閲覧を一部の人事担当に制限する設定例（項目×アカウント）
        var healthDetail = fields.First(f => f.Key == "health_detail");
        db.FieldAccountSettings.Add(new FieldAccountSetting { FieldDefinitionId = healthDetail.Id, AccountId = hr2.Id, Access = FieldAccess.Masked, CanExport = false, CanViewHistory = false, Note = "健康情報取扱規程により産業保健担当以外は伏字" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>
    /// マッチング機能のデモ（合う受入ポストが無い応募者 2 名と、人事からの検討依頼 1 件）。
    /// 既存のデモ DB にも後から足せるよう、対象の社員に応募が無いときだけ入れる。
    /// </summary>
    public static async Task SeedMatchingDemoAsync(AppDbContext db)
    {
        var chiba = await db.Accounts.Include(a => a.Employee).FirstOrDefaultAsync(a => a.LoginId == "10021840");
        var tsuchiya = await db.Accounts.Include(a => a.Employee).FirstOrDefaultAsync(a => a.LoginId == "10021951");
        if (chiba is null || tsuchiya is null) return;
        if (await db.Applications.AnyAsync(a => a.ApplicantAccountId == chiba.Id || a.ApplicantAccountId == tsuchiya.Id)) return;
        var p = await PolicySettings.LoadAsync(db);
        var wf = new Workflow(db);

        async Task<ReemployApplication?> Apply(Account acc, Dictionary<string, string?> answers)
        {
            if (db.Today < acc.Employee!.RetirementDate.AddDays(-p.Int("Reemploy.ApplyOpenDaysBefore"))) return null;
            var app = await wf.GetOrCreateDraftAsync(acc);
            await wf.SaveFieldsAsync(app.Id, acc, answers, FormPage.Application);
            await wf.SaveApplicantChoicesAsync(app.Id, acc, null, null, true);
            return await wf.SubmitAsync(app.Id, acc);
        }

        // 東京で週 3 日・短時間を希望。施設管理の経験 → 本社の募集は勤務形態・日数が合わない
        var a1 = await Apply(chiba, new()
        {
            ["work_style"] = "短時間勤務（1日5〜6時間）", ["days_per_week"] = "3日", ["desired_location"] = "現在の勤務地", ["relocation"] = "現在の勤務地のみを希望",
            ["desired_duties"] = "総務・庶務の経験を活かした事務支援（週 3 日程度）", ["career_summary"] = "総務部で庶務・備品管理・社内行事の運営を 20 年以上担当し、近年は施設の予約管理の仕組みづくりも行いました。",
            ["strengths"] = "管理・調整業務\nその他:社内行事の運営", ["pc_skill"] = "日常業務で問題なく使える",
            ["motivation"] = "家族の介護と両立しながら、これまでの経験を活かして部署の事務を支えたいです。",
            ["health_consideration"] = "特になし", ["emergency_tel"] = "090-2345-6789", ["consent_privacy"] = "true",
        });
        // シンガポール駐在から帰任せず現地での継続を希望 → 海外拠点の募集が無い
        await Apply(tsuchiya, new()
        {
            ["work_style"] = "フルタイム（週5日・1日7.5時間）", ["days_per_week"] = "5日", ["desired_location"] = "現在の勤務地", ["relocation"] = "現在の勤務地のみを希望",
            ["desired_duties"] = "アジア地域の代理店開拓と現地スタッフの指導", ["career_summary"] = "海外事業部で東南アジアの販売網立ち上げを担当し、2018 年からシンガポール駐在員事務所長として現地法人との調整を行ってきました。",
            ["strengths"] = "海外業務・語学\n顧客・取引先との関係維持", ["licenses"] = "TOEIC 900点", ["pc_skill"] = "日常業務で問題なく使える",
            ["motivation"] = "現地の人脈を活かし、後任への引継ぎと新規代理店の開拓を続けたいです。",
            ["health_consideration"] = "特になし", ["emergency_tel"] = "080-3456-7890", ["consent_privacy"] = "true",
        });
        // 千葉さんについて、人材開発センターへ検討依頼を送った状態にしておく
        if (a1 is not null)
        {
            var hr = await db.Accounts.FirstAsync(a => a.Id == a1.HrOwnerId);
            var tc = await db.Departments.FirstAsync(d => d.Code == "T800");
            var cal = await new DeadlineService(db).CalendarAsync();
            var due = cal.AddBusinessDays(db.Today, Math.Max(1, p.Int("Matching.RequestDueDays")));
            var ms = new MatchingService(db);
            var answers = await db.FieldValues.Where(v => v.ApplicationId == a1.Id).Join(db.Fields, v => v.FieldDefinitionId, f => f.Id, (v, f) => new { f.Key, v.Value }).ToDictionaryAsync(x => x.Key, x => x.Value);
            var app = await db.Applications.Include(a => a.Employee!).ThenInclude(e => e.Department).FirstAsync(a => a.Id == a1.Id);
            var (subject, body) = await ms.DraftRequestAsync(app, answers, due);
            await ms.SendRequestsAsync(a1.Id, hr, [tc.Id], subject, body, due);
        }
    }
}
