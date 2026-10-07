using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Tests;

public class MatchingScoreTests
{
    private static readonly Location Tokyo = new() { Id = 1, Name = "本社（東京・丸の内）", Prefecture = "東京" };
    private static readonly Location Tokyo2 = new() { Id = 2, Name = "東京技術センター（江東区）", Prefecture = "東京" };
    private static readonly Location Osaka = new() { Id = 3, Name = "大阪支社", Prefecture = "大阪" };
    private static readonly List<Location> Locs = [Tokyo, Tokyo2, Osaka];

    private static ReemployApplication App(Location current, int? first = null)
        => new() { Id = 1, FirstPostId = first, Employee = new Employee { Name = "試験", Location = current, LocationId = current.Id } };

    private static AcceptancePost Post(int id, Location loc, WorkStyle ws, int days, string desc, string skills)
        => new() { Id = id, Title = "ポスト" + id, Description = desc, RequiredSkills = skills, Location = loc, LocationId = loc.Id, WorkStyle = ws, DaysPerWeek = days };

    private static Dictionary<string, string> Answers(string style = "フルタイム（週5日・1日7.5時間）", string days = "5日", string loc = "現在の勤務地",
        string reloc = "転居を伴わない範囲で可", string strengths = "若手の育成・指導", string career = "")
        => new() { ["work_style"] = style, ["days_per_week"] = days, ["desired_location"] = loc, ["relocation"] = reloc, ["strengths"] = strengths, ["career_summary"] = career };

    [Fact]
    public void 条件がそろえば合うと判定し内訳を返す()
    {
        var post = Post(10, Tokyo, WorkStyle.FullTime, 5, "新入社員研修の講師と教材作成", "指導経験・資料作成");
        var m = MatchingService.Score(App(Tokyo), Answers(), post, Locs, 60);
        Assert.True(m.IsMatch);
        Assert.Equal(25 + 15 + 25 + 15, m.Score);   // 形態・日数・勤務地・強み（育成）
        Assert.Contains(m.Factors, f => f.Item == "強み・経験" && f.Detail.Contains("若手の育成・指導"));
    }

    [Fact]
    public void 現在の勤務地のみ希望で勤務地が違えば点数に関係なく不一致()
    {
        var post = Post(11, Osaka, WorkStyle.FullTime, 5, "研修講師", "指導");
        var m = MatchingService.Score(App(Tokyo), Answers(reloc: "現在の勤務地のみを希望"), post, Locs, 10);
        Assert.False(m.IsMatch);
        Assert.True(m.HardFail);
        Assert.Contains("現在の勤務地のみ", m.HardFailReason);
    }

    [Fact]
    public void 同じ都道府県なら転居なしとして一部一致_転居不可で他県なら不一致()
    {
        var near = MatchingService.Score(App(Tokyo), Answers(), Post(12, Tokyo2, WorkStyle.FullTime, 5, "", ""), Locs, 60);
        Assert.Contains(near.Factors, f => f.Item == "勤務地" && f.Result == "partial");
        var far = MatchingService.Score(App(Tokyo), Answers(), Post(13, Osaka, WorkStyle.FullTime, 5, "", ""), Locs, 0);
        Assert.True(far.HardFail);
        var ok = MatchingService.Score(App(Tokyo), Answers(reloc: "転居を伴う異動も可"), Post(13, Osaka, WorkStyle.FullTime, 5, "", ""), Locs, 0);
        Assert.False(ok.HardFail);
    }

    [Fact]
    public void 本人が選んだ希望ポストは点数が低くても合うとみなす()
    {
        var post = Post(14, Tokyo, WorkStyle.Alternate, 3, "施設管理", "建築設備");
        var m = MatchingService.Score(App(Tokyo, first: 14), Answers(strengths: ""), post, Locs, 90);
        Assert.True(m.IsMatch);
        Assert.Contains(m.Factors, f => f.Item == "希望ポスト");
    }

    [Fact]
    public void 勤務形態と日数が合わず強みも無ければ合わない()
    {
        var post = Post(15, Tokyo, WorkStyle.FullTime, 5, "設計レビュー", "機械設計");
        var m = MatchingService.Score(App(Tokyo), Answers(style: "短時間勤務（1日5〜6時間）", days: "3日", strengths: "管理・調整業務"), post, Locs, 60);
        Assert.False(m.IsMatch);
        Assert.False(m.HardFail);
        Assert.True(m.Score < 60);
    }
}

public class MatchingNoiseTests
{
    [Fact]
    public void 求める経験の年数の数字だけでは一致としない()
    {
        var loc = new Location { Id = 1, Name = "本社", Prefecture = "東京" };
        var app = new ReemployApplication { Employee = new Employee { Location = loc, LocationId = 1 } };
        var post = new AcceptancePost { Id = 1, Title = "設計", RequiredSkills = "機械・電気設計の実務経験 10 年以上", Location = loc, LocationId = 1 };
        var m = MatchingService.Score(app, new Dictionary<string, string> { ["career_summary"] = "入社 10 年目から課長" }, post, [loc], 60);
        Assert.Equal(0, m.Factors.Single(f => f.Item == "強み・経験").Points);
    }
}

[Collection("db")]
public class MatchingFlowTests(DbFixture fx)
{
    [Fact]
    public async Task デモでは合う応募者と合うポストが無い応募者の両方がある()
    {
        await using var db = fx.NewContext();
        var evals = await new MatchingService(db).EvaluateAsync();
        Assert.Contains(evals, e => e.HasMatch);
        var noMatch = evals.Where(e => !e.HasMatch).Select(e => e.App.Employee!.EmployeeNo).ToList();
        Assert.Contains("10021840", noMatch);   // 千葉: 短時間・週 3 日・現在の勤務地のみ
        Assert.Contains("10021951", noMatch);   // 土屋: シンガポールのみ
        // 部署で絞ると、その部署のポストだけが残る
        var dev = await db.Departments.FirstAsync(d => d.Code == "E400");
        var devOnly = await new MatchingService(db).EvaluateAsync(dev.Id);
        Assert.All(devOnly.SelectMany(e => e.Matches), m => Assert.Equal(dev.Id, m.Post.DepartmentId));
    }

    [Fact]
    public async Task 検討依頼を送り部署が回答すると人事に通知され部署名が差し込まれる()
    {
        await using var db = fx.NewContext();
        var app = await fx.AppOfAsync(db, "10021951");
        var hr = await db.Accounts.FirstAsync(a => a.Id == app.HrOwnerId);
        var qa = await db.Departments.FirstAsync(d => d.Code == "E410");
        var ms = new MatchingService(db);
        var answers = await db.FieldValues.Where(v => v.ApplicationId == app.Id).Join(db.Fields, v => v.FieldDefinitionId, f => f.Id, (v, f) => new { f.Key, v.Value }).ToDictionaryAsync(x => x.Key, x => x.Value);
        var full = await db.Applications.Include(a => a.Employee!).ThenInclude(e => e.Department).FirstAsync(a => a.Id == app.Id);
        var (subject, body) = await ms.DraftRequestAsync(full, answers, db.Today.AddDays(7));
        Assert.Contains(MatchingService.DeptPlaceholder, body);
        Assert.Contains("海外業務・語学", body);
        Assert.DoesNotContain("health", body);

        // 受入部署以外・空の依頼文・過去の期限は拒否
        var lead = await db.Accounts.FirstAsync(a => a.LoginId == "qa.ito");
        await Assert.ThrowsAsync<WorkflowException>(() => ms.SendRequestsAsync(app.Id, lead, [qa.Id], subject, body, db.Today));
        await Assert.ThrowsAsync<WorkflowException>(() => ms.SendRequestsAsync(app.Id, hr, [qa.Id], subject, " ", db.Today));
        await Assert.ThrowsAsync<WorkflowException>(() => ms.SendRequestsAsync(app.Id, hr, [qa.Id], subject, body, db.Today.AddDays(-1)));

        var sent = await ms.SendRequestsAsync(app.Id, hr, [qa.Id], subject, body, db.Today.AddDays(7));
        var r = Assert.Single(sent);
        Assert.Contains(qa.Name, r.Message);
        Assert.Contains(Labels.Date(db.Today.AddDays(7)), r.Message);
        Assert.DoesNotContain(MatchingService.DuePlaceholder, r.Message);
        Assert.DoesNotContain(MatchingService.DeptPlaceholder, r.Message);
        Assert.True(await db.MailLogs.AnyAsync(m => m.ApplicationId == app.Id && m.TemplateCode == "CONSIDER_REQUEST" && m.AccountId == lead.Id));
        // 同じ部署への二重依頼は不可
        await Assert.ThrowsAsync<WorkflowException>(() => ms.SendRequestsAsync(app.Id, hr, [qa.Id], subject, body, db.Today.AddDays(7)));

        // 他部署は回答できない／受入困難は理由必須
        var dev = await db.Accounts.FirstAsync(a => a.LoginId == "dev.suzuki");
        await Assert.ThrowsAsync<WorkflowException>(() => ms.RespondAsync(r.Id, dev, true, ""));
        await Assert.ThrowsAsync<WorkflowException>(() => ms.RespondAsync(r.Id, lead, false, ""));
        await ms.RespondAsync(r.Id, lead, true, "海外品質監査の担当として検討します。");
        var fresh = await db.ConsiderationRequests.AsNoTracking().FirstAsync(x => x.Id == r.Id);
        Assert.Equal(ConsiderationStatus.Considering, fresh.Status);
        Assert.True(await db.Notifications.AnyAsync(n => n.AccountId == hr.Id && n.Title.Contains("受入を検討する")));
        await Assert.ThrowsAsync<WorkflowException>(() => ms.RespondAsync(r.Id, lead, false, "やはり困難"));

        // 回答を受けて、その部署で審査を依頼できる
        await new Workflow(db).AssignDepartmentAsync(app.Id, hr, qa.Id, "検討依頼の回答により");
        Assert.Equal(qa.Id, (await db.Applications.AsNoTracking().FirstAsync(a => a.Id == app.Id)).AssignedDepartmentId);
    }

    [Fact]
    public async Task 部署は自部署のポストに合う応募者に受入の意向を一度だけ伝えられる()
    {
        await using var db = fx.NewContext();
        var tc = await db.Departments.FirstAsync(d => d.Code == "T800");
        var head = await db.Accounts.FirstAsync(a => a.LoginId == "tc.kato");
        var evals = await new MatchingService(db).EvaluateAsync(tc.Id);
        var target = evals.First(e => e.HasMatch && e.App.AssignedDepartmentId != tc.Id);
        var ms = new MatchingService(db);
        var otherPost = await db.Posts.FirstAsync(p => p.DepartmentId != tc.Id);
        await Assert.ThrowsAsync<WorkflowException>(() => ms.ExpressInterestAsync(target.App.Id, otherPost.Id, head, ""));
        await ms.ExpressInterestAsync(target.App.Id, target.Matches[0].Post.Id, head, "来月から受入可能");
        Assert.True(await db.DeptInterests.AnyAsync(i => i.ApplicationId == target.App.Id && i.DepartmentId == tc.Id));
        await Assert.ThrowsAsync<WorkflowException>(() => ms.ExpressInterestAsync(target.App.Id, target.Matches[0].Post.Id, head, ""));
    }
}
