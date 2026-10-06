using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Tests;

/// <summary>ワークフロー・法令チェック・チャット・監査ログの結合テスト（テスト専用 DB）。各テストは自分専用の社員を作って使う。</summary>
[Collection("db")]
public class WorkflowTests(DbFixture fx)
{
    private static int _seq;

    /// <summary>新しい社員と応募者アカウントを作り、必須項目を入れた下書きを返す。</summary>
    private async Task<(AppDbContext Db, Account Applicant, ReemployApplication App)> NewApplicantAsync(string dept = "E400", int retireInDays = 120, string? postTitle = null, bool health = false)
    {
        var db = fx.NewContext();
        var n = Interlocked.Increment(ref _seq);
        var p = await PolicySettings.LoadAsync(db);
        var d = await db.Departments.FirstAsync(x => x.Code == dept);
        var target = db.Today.AddDays(retireInDays);
        var birth = new DateOnly(target.Year - 60, target.Month, 10).AddDays(1);
        var emp = new Employee
        {
            EmployeeNo = $"T{DateTime.Now:HHmmss}{n:D3}", Name = $"試験 太郎{n}", Kana = "シケン タロウ", BirthDate = birth, HireDate = new DateOnly(1990, 4, 1),
            DepartmentId = d.Id, LocationId = d.LocationId, Email = $"t{n}@example.co.jp", MonthlySalary = 450000, UpdatedAt = db.Now,
        };
        emp.RetirementDate = AgeRules.RetirementDate(birth, p);
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        var acc = new Account { LoginId = emp.EmployeeNo, DisplayName = emp.Name, Email = emp.Email, Role = AccountRole.Applicant, EmployeeId = emp.Id, PasswordHash = "x", CreatedAt = db.Now };
        db.Accounts.Add(acc);
        await db.SaveChangesAsync();
        var wf = new Workflow(db);
        var app = await wf.GetOrCreateDraftAsync(acc);
        await wf.SaveFieldsAsync(app.Id, acc, new Dictionary<string, string?>
        {
            ["work_style"] = "フルタイム（週5日・1日7.5時間）", ["days_per_week"] = "5日", ["desired_location"] = "現在の勤務地", ["relocation"] = "転居を伴わない範囲で可",
            ["career_summary"] = new string('経', 40), ["strengths"] = "若手の育成・指導", ["pc_skill"] = "日常業務で問題なく使える", ["motivation"] = new string('意', 25),
            ["health_consideration"] = health ? "配慮を希望する事項がある" : "特になし", ["health_detail"] = health ? "通院" : "",
            ["emergency_tel"] = "090-0000-0000", ["consent_privacy"] = "true",
        }, FormPage.Application);
        var post = postTitle is null ? null : await db.Posts.FirstAsync(x => x.Title == postTitle);
        await wf.SaveApplicantChoicesAsync(app.Id, acc, post?.Id, null, true);
        return (db, acc, app);
    }

    private static Task<Account> Acc(AppDbContext db, string login) => db.Accounts.FirstAsync(a => a.LoginId == login);

    /// <summary>提出→部署承認→人事チェック（未判断を適合に）まで進める。</summary>
    private static async Task ToCheckedAsync(AppDbContext db, ReemployApplication app, Account applicant)
    {
        var wf = new Workflow(db);
        await wf.SubmitAsync(app.Id, applicant);
        var head = await Acc(db, "dev.takahashi");
        var c = (await wf.CurrentDraftConditionAsync(app.Id))!;
        await wf.UpdateConditionAsync(c.Id, head, x => x.DutiesInitial = "設計レビュー");
        await wf.SubmitReviewAsync(app.Id, head, new ReviewInput { Decision = ReviewDecision.Accept, ScoreSkill = 4, ScoreMotivation = 4, ScoreFit = 4 });
        var hr = await Acc(db, "hr.sato");
        c = (await wf.CurrentDraftConditionAsync(app.Id))!;
        await wf.UpdateConditionAsync(c.Id, hr, x => { }, c.WageItems.Select(w => new WageItem { Name = w.Name, BeforeAmount = w.BeforeAmount, AfterAmount = w.AfterAmount, Purpose = w.Purpose, DifferenceReason = "職責の限定" }).ToList());
        await wf.AddExplanationAsync(app.Id, hr, "待遇差の説明", db.Now, "対面", "資料", "説明した");
        await wf.RunComplianceAsync(app.Id, hr);
        foreach (var ch in await db.ComplianceChecks.Where(x => x.ApplicationId == app.Id && x.FinalResult == null).ToListAsync())
            await wf.SetCheckResultAsync(ch.Id, hr, CheckResult.Ok, "確認済み");
    }

    [Fact]
    public async Task 応募から契約締結まで一通り進み期限と履歴と書類がそろう()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await ToCheckedAsync(db, app, applicant);
        var hr = await Acc(db, "hr.sato");
        await wf.CompleteHrCheckAsync(app.Id, hr);
        await wf.SendMemoAsync(app.Id, hr);
        var memo = (await wf.CurrentMemoAsync(app.Id))!;
        await wf.RespondMemoAsync(app.Id, applicant, memo.Clauses.ToDictionary(c => c.Id, c => (true, "")), "", "127.0.0.1", "test");
        var docs = await wf.IssueDocumentsAsync(app.Id, hr);
        Assert.Contains(docs, d => d.DocType == DocType.LaborConditions);
        Assert.Contains(docs, d => d.DocType == DocType.SpecialMeasureNotice);
        Assert.All(docs, d => Assert.Equal(Passwords.Sha256(d.Html), d.ContentHash));
        foreach (var d in docs) await wf.ConfirmReceiptAsync(d.Id, applicant);

        var fresh = await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id);
        Assert.Equal(AppStatus.Contracted, fresh.Status);
        Assert.StartsWith("RE-", fresh.ApplicationNo);
        var deadlines = await db.Deadlines.Where(d => d.ApplicationId == app.Id).ToListAsync();
        Assert.Equal(5, deadlines.Count);
        Assert.All(deadlines, d => Assert.NotNull(d.CompletedAt));
        var history = await db.StatusHistories.Where(h => h.ApplicationId == app.Id).Select(h => h.ToStatus).ToListAsync();
        Assert.Equal([AppStatus.DeptReview, AppStatus.HrCheck, AppStatus.MemoPreparing, AppStatus.MemoConfirming, AppStatus.MemoAgreed, AppStatus.DocsIssued, AppStatus.Contracted], history);
        Assert.True(await db.MailLogs.AnyAsync(m => m.ApplicationId == app.Id && m.TemplateCode == "APPLY_RECEIVED"));
        Assert.True(await db.MailLogs.AnyAsync(m => m.ApplicationId == app.Id && m.TemplateCode == "DOCS_ISSUED"));
    }

    [Fact]
    public async Task 提出後は応募者が申請内容を変更できず権限のない項目は書き込まれない()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        // 人事専用の項目（汎用ページの hrp_note）は応募者が送っても保存されない
        var hrPage = await db.GenericPages.FirstAsync(p => p.Code == "hr_procedures");
        await wf.SaveFieldsAsync(app.Id, applicant, new Dictionary<string, string?> { ["hrp_note"] = "改ざん" }, FormPage.General, hrPage.Id);
        var hrField = await db.Fields.FirstAsync(f => f.Key == "hrp_note");
        Assert.False(await db.FieldValues.AnyAsync(v => v.ApplicationId == app.Id && v.FieldDefinitionId == hrField.Id));
        await wf.SubmitAsync(app.Id, applicant);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SaveFieldsAsync(app.Id, applicant, new Dictionary<string, string?> { ["motivation"] = "変更" }, FormPage.Application));
    }

    [Fact]
    public async Task 必須項目が欠けていると提出できない()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await wf.SaveFieldsAsync(app.Id, applicant, new Dictionary<string, string?> { ["motivation"] = "", ["consent_privacy"] = "" }, FormPage.Application);
        var errors = await wf.ValidateForSubmitAsync(app.Id, applicant);
        Assert.Contains("motivation", errors.Keys);
        Assert.Contains("consent_privacy", errors.Keys);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SubmitAsync(app.Id, applicant));
    }

    [Fact]
    public async Task 受入不可は理由が必須で人事は65歳未満を理由なく見送れない()
    {
        var (db, applicant, app) = await NewApplicantAsync("M500", postTitle: "製造現場の安全・技能指導員");
        await using var _ = db;
        var wf = new Workflow(db);
        await wf.SubmitAsync(app.Id, applicant);
        var head = await Acc(db, "mfg.yamamoto");
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SubmitReviewAsync(app.Id, head, new ReviewInput { Decision = ReviewDecision.Decline, ScoreSkill = 3, ScoreMotivation = 3, ScoreFit = 2 }));
        await wf.SubmitReviewAsync(app.Id, head, new ReviewInput { Decision = ReviewDecision.Decline, ScoreSkill = 3, ScoreMotivation = 3, ScoreFit = 2, DeclineReason = "枠が埋まった" });
        var hr = await Acc(db, "hr.sato");
        await wf.RunComplianceAsync(app.Id, hr);
        var l01 = await db.ComplianceChecks.Where(c => c.ApplicationId == app.Id && c.RuleCode == "L01").SingleAsync();
        Assert.Equal(CheckResult.Manual, l01.AutoResult);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.CompleteHrCheckAsync(app.Id, hr));
        await Assert.ThrowsAsync<WorkflowException>(() => wf.RejectAsync(app.Id, hr, "枠なし"));   // 理由が短すぎる
        // 別部署へ割り当て直すと、新しい部署の審査が始まり期限も再設定される
        var tc = await db.Departments.FirstAsync(d => d.Code == "T800");
        await wf.AssignDepartmentAsync(app.Id, hr, tc.Id, "第 2 希望の人材開発センターで審査");
        var fresh = await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id);
        Assert.Equal(AppStatus.DeptReview, fresh.Status);
        Assert.Equal(tc.Id, fresh.AssignedDepartmentId);
        Assert.Equal(2, await db.DeptReviews.CountAsync(r => r.ApplicationId == app.Id));
    }

    [Fact]
    public async Task 不適合や未判断が残ると人事確認を完了できず条件変更後は再実行が必要()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await wf.SubmitAsync(app.Id, applicant);
        var head = await Acc(db, "dev.takahashi");
        var c = (await wf.CurrentDraftConditionAsync(app.Id))!;
        await wf.UpdateConditionAsync(c.Id, head, x => x.DutiesInitial = "設計レビュー");
        await wf.SubmitReviewAsync(app.Id, head, new ReviewInput { Decision = ReviewDecision.Accept, ScoreSkill = 4, ScoreMotivation = 4, ScoreFit = 4 });
        var hr = await Acc(db, "hr.sato");
        // 最低賃金を下回る時給・6 年契約にする
        await wf.UpdateConditionAsync(c.Id, hr, x => { x.WageType = WageType.Hourly; x.BaseWage = 1000; x.ContractEnd = x.ContractStart.AddYears(6); });
        await wf.RunComplianceAsync(app.Id, hr);
        var checks = await db.ComplianceChecks.Where(x => x.ApplicationId == app.Id).ToListAsync();
        Assert.Equal(CheckResult.Ng, checks.Single(x => x.RuleCode == "L09").AutoResult);
        Assert.Equal(CheckResult.Ng, checks.Single(x => x.RuleCode == "L02").AutoResult);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.CompleteHrCheckAsync(app.Id, hr));
        // 不適合を適合にするには確認内容が必須
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SetCheckResultAsync(checks.Single(x => x.RuleCode == "L09").Id, hr, CheckResult.Ok, ""));
        // 条件を直したら、古い結果では完了できない
        await Task.Delay(20);
        await wf.UpdateConditionAsync(c.Id, hr, x => { x.WageType = WageType.Monthly; x.BaseWage = 320000; x.ContractEnd = x.ContractStart.AddYears(1).AddDays(-1); });
        foreach (var ch in await db.ComplianceChecks.Where(x => x.ApplicationId == app.Id && x.FinalResult == null).ToListAsync())
            await wf.SetCheckResultAsync(ch.Id, hr, CheckResult.Ok, "修正済み");
        var ex = await Assert.ThrowsAsync<WorkflowException>(() => wf.CompleteHrCheckAsync(app.Id, hr));
        Assert.Contains("再実行", ex.Message);
    }

    [Fact]
    public async Task 相違の申出から条件を見直すと新しい版で再確認し旧版の記録が残る()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await ToCheckedAsync(db, app, applicant);
        var hr = await Acc(db, "hr.sato");
        await wf.CompleteHrCheckAsync(app.Id, hr);
        await wf.SendMemoAsync(app.Id, hr);
        var memo = (await wf.CurrentMemoAsync(app.Id))!;
        await Assert.ThrowsAsync<WorkflowException>(() => wf.RespondMemoAsync(app.Id, applicant, memo.Clauses.ToDictionary(c => c.Id, c => (false, "")), "", "", ""));
        await wf.RespondMemoAsync(app.Id, applicant, memo.Clauses.ToDictionary(c => c.Id, c => c.Order == 5 ? (false, "週 4 日のはず") : (true, "")), "確認願います", "127.0.0.1", "t");
        Assert.Equal(AppStatus.MemoDisputed, (await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id)).Status);
        await wf.ReviseAfterDisputeAsync(app.Id, hr, true, "週 4 日に見直す");
        var versions = await db.Conditions.Where(c => c.ApplicationId == app.Id).OrderBy(c => c.Version).ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal(ConditionStatus.Superseded, versions[0].Status);
        Assert.Equal(ConditionStatus.Draft, versions[1].Status);
        Assert.Equal(AppStatus.HrCheck, (await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id)).Status);
        var memos = await db.Memoranda.Where(m => m.ApplicationId == app.Id).ToListAsync();
        Assert.Single(memos);
        Assert.Equal(MemoStatus.Superseded, memos[0].Status);
        Assert.Equal("週 4 日のはず", (await db.MemorandumClauses.FirstAsync(c => c.MemorandumId == memos[0].Id && c.Order == 5)).ApplicantComment);
    }

    [Fact]
    public async Task 送付後に覚書が書き換えられたら回答できない()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await ToCheckedAsync(db, app, applicant);
        var hr = await Acc(db, "hr.sato");
        await wf.CompleteHrCheckAsync(app.Id, hr);
        await wf.SendMemoAsync(app.Id, hr);
        var memo = (await wf.CurrentMemoAsync(app.Id))!;
        await Assert.ThrowsAsync<WorkflowException>(() => wf.UpdateMemoClauseAsync(memo.Clauses[0].Id, hr, "x", "y"));
        // DB を直接書き換えた場合も指紋の不一致で検出する
        await db.MemorandumClauses.Where(c => c.Id == memo.Clauses[0].Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Text, "改ざん"));
        db.ChangeTracker.Clear();
        memo = (await wf.CurrentMemoAsync(app.Id))!;
        var ex = await Assert.ThrowsAsync<WorkflowException>(() => wf.RespondMemoAsync(app.Id, applicant, memo.Clauses.ToDictionary(c => c.Id, c => (true, "")), "", "", ""));
        Assert.Contains("変わっています", ex.Message);
    }

    [Fact]
    public async Task チャットは参加者だけが読め外された人は過去の発言も読めない()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        await new Workflow(db).SubmitAsync(app.Id, applicant);
        var chat = new ChatService(db);
        var deptThread = await db.ChatThreads.Include(t => t.Participants).FirstAsync(t => t.ApplicationId == app.Id && t.Title.StartsWith("受入部署"));
        // 本人は部署向けスレッドの参加者ではない
        Assert.DoesNotContain(deptThread.Participants, p => p.AccountId == applicant.Id);
        Assert.Null(await chat.GetAsync(deptThread.Id, applicant.Id));
        await Assert.ThrowsAsync<WorkflowException>(() => chat.MessagesAsync(deptThread.Id, applicant.Id));
        await Assert.ThrowsAsync<WorkflowException>(() => chat.PostAsync(deptThread.Id, applicant, "見えますか"));
        // 人事管理者も参加していなければ読めない
        var admin = await Acc(db, "hradmin");
        Assert.Null(await chat.GetAsync(deptThread.Id, admin.Id));

        var ownerId = (await db.Applications.AsNoTracking().FirstAsync(x => x.Id == app.Id)).HrOwnerId;
        var owner = await db.Accounts.FirstAsync(a => a.Id == ownerId);
        var lead = await Acc(db, "dev.suzuki");
        await chat.PostAsync(deptThread.Id, owner, "受入の可否をご確認ください");
        Assert.Single(await chat.MessagesAsync(deptThread.Id, lead.Id));
        // 通知に本文を載せない
        var note = await db.Notifications.Where(n => n.AccountId == lead.Id).OrderByDescending(n => n.Id).FirstAsync();
        Assert.DoesNotContain("受入の可否", note.Body);
        await chat.SetParticipantAsync(deptThread.Id, owner, lead.Id, add: false);
        await Assert.ThrowsAsync<WorkflowException>(() => chat.MessagesAsync(deptThread.Id, lead.Id));
        // 関係しない人は追加できない
        var otherDept = await Acc(db, "sales.nakamura");
        await Assert.ThrowsAsync<WorkflowException>(() => chat.SetParticipantAsync(deptThread.Id, owner, otherDept.Id, add: true));
        Assert.True(await db.AuditLogs.AnyAsync(l => l.Action == "CHAT_REMOVE" && l.ApplicationId == app.Id));
    }

    [Fact]
    public async Task 再交渉は合意後だけ開始でき取りやめると元の状態に戻る()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.OpenRenegotiationAsync(app.Id, applicant, "勤務日数", "変更したい"));
        await ToCheckedAsync(db, app, applicant);
        var hr = await Acc(db, "hr.sato");
        await wf.CompleteHrCheckAsync(app.Id, hr);
        await wf.SendMemoAsync(app.Id, hr);
        var memo = (await wf.CurrentMemoAsync(app.Id))!;
        await wf.RespondMemoAsync(app.Id, applicant, memo.Clauses.ToDictionary(c => c.Id, c => (true, "")), "", "", "");
        await wf.OpenRenegotiationAsync(app.Id, applicant, "勤務時間", "通院のため 1 時間短くしたい");
        Assert.Equal(AppStatus.Renegotiating, (await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id)).Status);
        await Assert.ThrowsAsync<WorkflowException>(() => wf.CancelRenegotiationAsync(app.Id, hr, ""));
        await wf.CancelRenegotiationAsync(app.Id, hr, "面談の結果、現行どおりで合意");
        Assert.Equal(AppStatus.MemoAgreed, (await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id)).Status);
        var r = await db.Renegotiations.SingleAsync(x => x.ApplicationId == app.Id);
        Assert.Equal(RenegotiationStatus.Cancelled, r.Status);
        Assert.Equal("面談の結果、現行どおりで合意", r.Outcome);
    }

    [Fact]
    public async Task 遷移表にない操作は拒否する()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        var wf = new Workflow(db);
        var hr = await Acc(db, "hr.sato");
        await Assert.ThrowsAsync<WorkflowException>(() => wf.IssueDocumentsAsync(app.Id, hr));
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SendMemoAsync(app.Id, hr));
        await Assert.ThrowsAsync<WorkflowException>(() => wf.RunComplianceAsync(app.Id, hr));
        // 受入部署は人事の操作をできない
        var head = await Acc(db, "dev.takahashi");
        await Assert.ThrowsAsync<WorkflowException>(() => wf.RunComplianceAsync(app.Id, head));
        await wf.WithdrawAsync(app.Id, applicant, "家庭の事情");
        await Assert.ThrowsAsync<WorkflowException>(() => wf.SubmitAsync(app.Id, applicant));
    }

    [Fact]
    public async Task 監査ログはハッシュで連鎖し書換えを検出できる()
    {
        await using var db = fx.NewContext();
        var logs = await db.AuditLogs.AsNoTracking().OrderBy(l => l.Id).ToListAsync();
        Assert.True(logs.Count > 100);
        var prev = "";
        foreach (var l in logs)
        {
            Assert.Equal(prev, l.PrevHash);
            Assert.Equal(AppDbContext.ComputeHash(l), l.Hash);
            prev = l.Hash;
        }
        var tampered = logs[10];
        tampered.Changes = "{\"書換え\":1}";
        Assert.NotEqual(AppDbContext.ComputeHash(tampered), tampered.Hash);
        // パスワードのハッシュは履歴に値を残さない
        Assert.DoesNotContain(logs, l => l.Entity == "Account" && l.Changes.Contains("pbkdf2"));
    }

    [Fact]
    public async Task 自動催促は現工程の期限だけを対象にし再送間隔を守る()
    {
        var (db, applicant, app) = await NewApplicantAsync();
        await using var _ = db;
        await new Workflow(db).SubmitAsync(app.Id, applicant);
        var d = await db.Deadlines.FirstAsync(x => x.ApplicationId == app.Id && x.Stage == DeadlineStage.DeptReview);
        d.DueDate = db.Today.AddDays(1);
        await db.SaveChangesAsync();
        var runner = new AutomationRunner(db);
        var r1 = await runner.RunAsync();
        Assert.Contains(r1.Log, l => l.Contains(app.ApplicationNo));
        Assert.True(await db.MailLogs.AnyAsync(m => m.ApplicationId == app.Id && m.TemplateCode == "REMIND_DEPT"));
        var r2 = await runner.RunAsync();
        Assert.DoesNotContain(r2.Log, l => l.Contains(app.ApplicationNo));   // 間隔内は送らない
        // 期限変更は理由が必須
        await Assert.ThrowsAsync<WorkflowException>(() => new DeadlineService(db).ChangeAsync(d.Id, db.Today.AddDays(5), ""));
    }

    [Fact]
    public async Task メールとWebhookを送信し失敗は再送する()
    {
        await using var db = fx.NewContext();
        db.WebhookEndpoints.Add(new WebhookEndpoint { Name = "test", Url = "http://localhost:1/hook", Secret = "s", Events = "test.*" });
        await db.SaveChangesAsync();
        await new Notifier(db).EventAsync("test.ping", new { ok = true });
        await db.SaveChangesAsync();
        var transport = new FakeTransport();
        var ok = new HttpClient(new FakeHandler(System.Net.HttpStatusCode.OK));
        var dispatcher = new Dispatcher(db, transport, ok);
        while (await dispatcher.SendMailsAsync() > 0) { }
        Assert.False(await db.MailLogs.AnyAsync(m => m.Status == MailStatus.Queued));
        Assert.NotEmpty(transport.Sent);
        await dispatcher.SendWebhooksAsync();
        var delivery = await db.WebhookDeliveries.OrderByDescending(x => x.Id).FirstAsync(x => x.Event == "test.ping");
        Assert.Equal(MailStatus.Sent, delivery.Status);

        await new Notifier(db).EventAsync("test.fail", new { ok = false });
        await db.SaveChangesAsync();
        await new Dispatcher(db, transport, new HttpClient(new FakeHandler(System.Net.HttpStatusCode.InternalServerError))).SendWebhooksAsync();
        var failed = await db.WebhookDeliveries.OrderByDescending(x => x.Id).FirstAsync(x => x.Event == "test.fail");
        Assert.Equal(MailStatus.Queued, failed.Status);
        Assert.Equal(1, failed.Attempts);
        Assert.NotNull(failed.NextAttemptAt);
        var ep = await db.WebhookEndpoints.FirstAsync(e => e.Name == "test");
        ep.IsEnabled = false;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task 社員マスタCSVを取り込み定年が近い人に招待を発行する()
    {
        await using var db = fx.NewContext();
        var birth = db.Today.AddDays(60).AddYears(-60);
        var csv = $"社員番号,氏名,カナ,生年月日,入社日,部署コード,拠点コード,メールアドレス,等級,役職,月額賃金\r\nCSV001,取込 花子,トリコミ ハナコ,{birth:yyyy-MM-dd},1991-04-01,E400,TKY2,csv001@example.co.jp,S3,主任,\"430,000\"\r\nCSV002,取込 次郎,,不正な日付,1991-04-01,E400,TKY2,,,,\r\n";
        var r = await new IntegrationService(db).ImportEmployeesAsync(Csv.Encode(csv, true), 180, null);
        Assert.Equal(1, r.Inserted);
        Assert.Equal(1, r.AccountsCreated);
        Assert.Single(r.Errors);
        var e = await db.Employees.FirstAsync(x => x.EmployeeNo == "CSV001");
        Assert.Equal(430000, e.MonthlySalary);
        Assert.Equal(AgeRules.RetirementDate(birth, PolicySettings.Defaults()), e.RetirementDate);
        var acc = await db.Accounts.FirstAsync(a => a.EmployeeId == e.Id);
        Assert.NotNull(acc.InviteTokenHash);
        Assert.Contains("/Account/Activate?id=", r.Invitations[0].InviteUrl);
        Assert.True(await db.MailLogs.AnyAsync(m => m.AccountId == acc.Id && m.TemplateCode == "INVITE"));
    }

    private sealed class FakeTransport : IMailTransport
    {
        public List<string> Sent { get; } = [];
        public Task SendAsync(string from, string to, string subject, string body, CancellationToken ct) { Sent.Add(to); return Task.CompletedTask; }
    }

    private sealed class FakeHandler(System.Net.HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.StartsWith("sha256=", request.Headers.GetValues("X-Reemploy-Signature").First());
            return Task.FromResult(new HttpResponseMessage(code));
        }
    }
}

[Collection("db")]
public class ComplianceRuleTests(DbFixture fx)
{
    private async Task<ComplianceContext> ContextAsync(Action<ConditionSet> change, Action<PolicySettings>? _ = null)
    {
        await using var db = fx.NewContext();
        var app = await fx.AppOfAsync(db, "10020345");   // 契約締結済のデモ
        var cond = await db.Conditions.Where(c => c.ApplicationId == app.Id && c.Status == ConditionStatus.Agreed).FirstAsync();
        var ctx = await ComplianceEngine.BuildContextAsync(db, app.Id, cond.Id);
        change(ctx.Cond);
        return ctx;
    }

    private static CheckResult Result(ComplianceContext c, string code) => ComplianceEngine.Evaluate(c).Single(r => r.Code == code).Result;

    [Fact]
    public async Task デモの締結済み条件は不適合がない()
    {
        var ctx = await ContextAsync(_ => { });
        Assert.DoesNotContain(ComplianceEngine.Evaluate(ctx), r => r.Result == CheckResult.Ng);
    }

    [Fact]
    public async Task 就業場所と業務の変更の範囲が空なら不適合()
    {
        var ctx = await ContextAsync(c => { c.WorkplaceScope = ""; c.DutiesScope = " "; });
        Assert.Equal(CheckResult.Ng, Result(ctx, "L04"));
        Assert.Equal(CheckResult.Ng, Result(ctx, "L05"));
    }

    [Fact]
    public async Task 週20時間未満で社会保険加入としていると不適合()
    {
        var ctx = await ContextAsync(c => { c.DaysPerWeek = 3; c.StartTime = "10:00"; c.EndTime = "15:00"; c.BreakMinutes = 0; });   // 週 15 時間
        Assert.Equal(CheckResult.Ng, Result(ctx, "L10"));
    }

    [Fact]
    public async Task 減額項目の理由が空なら不適合()
    {
        var ctx = await ContextAsync(c => { foreach (var w in c.WageItems) w.DifferenceReason = ""; });
        Assert.Equal(CheckResult.Ng, Result(ctx, "L08"));
    }

    [Fact]
    public async Task 認定がないのに特例を適用すると不適合()
    {
        var ctx = await ContextAsync(c => c.SpecialMeasureApplied = true);
        var policy = typeof(PolicySettings).GetField("_values", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ctx.Policy) as Dictionary<string, string>;
        policy!["Company.SpecialMeasureCertified"] = "false";
        Assert.Equal(CheckResult.Ng, Result(ctx, "L06"));
    }

    [Fact]
    public async Task 契約期間中に最低賃金が改定されて下回るなら要確認()
    {
        // 東京: 2025-10-03 1,226 円 → 2026-10-01 1,280 円
        var ctx = await ContextAsync(c =>
        {
            c.WageType = WageType.Hourly; c.BaseWage = 1250; c.ContractStart = new DateOnly(2026, 4, 1); c.ContractEnd = new DateOnly(2027, 3, 31);
            c.LocationId = null;
        });
        Assert.Equal(CheckResult.Warn, Result(ctx, "L09"));
        ctx.Cond.BaseWage = 1200;
        Assert.Equal(CheckResult.Ng, Result(ctx, "L09"));
    }

    [Fact]
    public async Task 待遇差の説明請求権の明示は施行日以降の契約で必須()
    {
        var ctx = await ContextAsync(c => c.ExplanationRightNotified = false);
        Assert.Equal(CheckResult.Ng, Result(ctx, "L07"));
    }

    [Fact]
    public async Task 規程の上限年齢を超える契約は不適合または要確認()
    {
        var ctx = await ContextAsync(c => c.ContractEnd = AgeRules.CapDate(c.ContractStart.AddYears(-60), 66));
        Assert.NotEqual(CheckResult.Ok, Result(ctx, "P01"));
    }
}
