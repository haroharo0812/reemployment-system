using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Hr;

/// <summary>
/// 人事用マッチング。①応募内容と受入ポストが合うものの一覧 ②合うポストが無い応募者の一覧（人事のみ）と受入部署への検討依頼
/// ③検討依頼の回答状況。
/// </summary>
public class MatchingModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "matches";
    public List<ApplicantMatches> Evaluations { get; set; } = [];
    public List<DeptInterest> Interests { get; set; } = [];
    public List<ConsiderationRequest> Requests { get; set; } = [];
    public List<Department> Departments { get; set; } = [];
    public Dictionary<int, int> DeptMemberCounts { get; set; } = [];
    public Dictionary<int, (string Subject, string Body)> Drafts { get; set; } = [];
    public DateOnly DefaultDue { get; set; }
    public int Threshold { get; set; }

    public List<(ApplicantMatches A, MatchResult M)> MatchRows =>
        Evaluations.SelectMany(e => e.Matches.Select(m => (e, m))).OrderByDescending(x => x.m.Score).ToList();
    public List<ApplicantMatches> NoMatch => Evaluations.Where(e => !e.HasMatch).ToList();

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var ms = new MatchingService(Db);
        Evaluations = await ms.EvaluateAsync();
        var p = await PolicySettings.LoadAsync(Db);
        Threshold = p.Int("Matching.Threshold");
        var ids = Evaluations.Select(e => e.App.Id).ToList();
        Interests = await Db.DeptInterests.AsNoTracking().Include(i => i.Department).Include(i => i.Account).Include(i => i.Post)
            .Where(i => ids.Contains(i.ApplicationId)).OrderByDescending(i => i.Id).ToListAsync();
        Requests = await Db.ConsiderationRequests.AsNoTracking().Include(r => r.Application!).ThenInclude(a => a.Employee)
            .Include(r => r.Department).Include(r => r.RequestedBy).Include(r => r.RespondedBy)
            .OrderByDescending(r => r.Id).Take(200).ToListAsync();
        Departments = await Db.Departments.AsNoTracking().Where(d => d.IsActive && d.IsAccepting).OrderBy(d => d.SortOrder).ToListAsync();
        DeptMemberCounts = await Db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId != null)
            .GroupBy(a => a.DepartmentId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var cal = await new DeadlineService(Db).CalendarAsync();
        DefaultDue = cal.AddBusinessDays(Db.Today, Math.Max(1, p.Int("Matching.RequestDueDays")));
        if (Tab == "nomatch")
            foreach (var e in NoMatch) Drafts[e.App.Id] = await ms.DraftRequestAsync(e.App, e.Answers, DefaultDue);
    }

    /// <summary>マッチしたポストの部署を受入部署にして審査を依頼する。</summary>
    public async Task<IActionResult> OnPostAssignAsync(int applicationId, int postId)
    {
        await LoadMeAsync();
        var post = await Db.Posts.Include(x => x.Department).FirstAsync(x => x.Id == postId);
        return await Run(() => new Workflow(Db).AssignDepartmentAsync(applicationId, Me, post.DepartmentId, $"マッチング結果により「{post.Title}」（{post.Department?.Name}）で審査を依頼"),
            $"{post.Department?.Name} に審査を依頼しました。", () => RedirectToPage(new { tab = Tab }));
    }

    /// <summary>検討依頼で「受入を検討する」と回答した部署を受入部署にする。</summary>
    public async Task<IActionResult> OnPostAssignDeptAsync(int applicationId, int departmentId)
    {
        await LoadMeAsync();
        var dept = await Db.Departments.FirstAsync(d => d.Id == departmentId);
        return await Run(() => new Workflow(Db).AssignDepartmentAsync(applicationId, Me, departmentId, $"検討依頼への回答（受入を検討する）により {dept.Name} で審査を依頼"),
            $"{dept.Name} に審査を依頼しました。", () => RedirectToPage(new { tab = "requests" }));
    }

    public async Task<IActionResult> OnPostSendAsync(int applicationId, string subject, string message, string due)
    {
        await LoadMeAsync();
        var depts = Request.Form["departmentIds"].Select(v => int.TryParse(v, out var i) ? i : 0).Where(i => i > 0).ToList();
        var dueDate = DateOnly.TryParse(due, CultureInfo.InvariantCulture, out var d) ? d : Db.Today;
        return await Run(async () => await new MatchingService(Db).SendRequestsAsync(applicationId, Me, depts, subject ?? "", message ?? "", dueDate),
            $"{depts.Count} 部署へ検討依頼を送りました（各部署のメンバーに通知とメール）。", () => RedirectToPage(new { tab = "requests" }));
    }

    public async Task<IActionResult> OnPostWithdrawAsync(int requestId)
    {
        await LoadMeAsync();
        return await Run(() => new MatchingService(Db).WithdrawRequestAsync(requestId, Me), "検討依頼を取り下げました。", () => RedirectToPage(new { tab = "requests" }));
    }

    public string Answer(ApplicantMatches a, string key)
    {
        var v = a.Answers.GetValueOrDefault(key) ?? "";
        if (v.Length == 0) return "—";
        return string.Join("、", v.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.StartsWith(FormValidator.OtherPrefix) ? "その他（" + x[FormValidator.OtherPrefix.Length..] + "）" : x));
    }
}
