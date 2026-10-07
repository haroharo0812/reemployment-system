using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Dept;

/// <summary>
/// 受入部署用マッチング。自部署の受入ポストに合う応募者の一覧（受入の意向を人事へ伝える）と、人事からの検討依頼への回答。
/// 合うポストが無い応募者の一覧そのものは人事だけに表示し、部署には自部署あての検討依頼だけを見せる。
/// </summary>
public class MatchingModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "matches";
    public List<(ApplicantMatches A, MatchResult M)> Rows { get; set; } = [];
    public List<ConsiderationRequest> Requests { get; set; } = [];
    public List<DeptInterest> MyInterests { get; set; } = [];
    public Dictionary<int, List<(string Label, string Value)>> Summaries { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var deptId = Me.DepartmentId ?? -1;
        var evals = await new MatchingService(Db).EvaluateAsync(deptId);
        Rows = evals.SelectMany(e => e.Matches.Select(m => (e, m))).OrderByDescending(x => x.m.Score).ToList();
        Requests = await Db.ConsiderationRequests.AsNoTracking().Include(r => r.Application!).ThenInclude(a => a.Employee!).ThenInclude(e => e.Department)
            .Include(r => r.RequestedBy).Include(r => r.RespondedBy)
            .Where(r => r.DepartmentId == deptId && r.Status != ConsiderationStatus.Withdrawn).OrderBy(r => r.Status).ThenBy(r => r.DueDate).ToListAsync();
        MyInterests = await Db.DeptInterests.AsNoTracking().Where(i => i.DepartmentId == deptId).ToListAsync();

        // 応募内容の要約は、受入部署に許された項目だけを出す（健康情報などは出さない）
        var policy = await FieldPolicy.ForAsync(Db, Me);
        var fields = await Db.Fields.AsNoTracking().Where(f => MatchingService.SummaryKeys.Contains(f.Key)).ToListAsync();
        var appIds = Rows.Select(r => r.A.App.Id).Concat(Requests.Select(r => r.ApplicationId)).Distinct().ToList();
        var values = await Db.FieldValues.AsNoTracking().Where(v => appIds.Contains(v.ApplicationId)).ToListAsync();
        foreach (var id in appIds)
        {
            var list = new List<(string, string)>();
            foreach (var key in MatchingService.SummaryKeys)
            {
                var f = fields.FirstOrDefault(x => x.Key == key);
                if (f is null) continue;
                var acc = policy.For(f);
                if (!acc.Visible) continue;
                var v = values.FirstOrDefault(x => x.ApplicationId == id && x.FieldDefinitionId == f.Id)?.Value;
                list.Add((f.Label, acc.CanRead ? FormValidator.Display(f, v) : FieldPolicy.MaskedText(v ?? "")));
            }
            Summaries[id] = list;
        }
    }

    public async Task<IActionResult> OnPostInterestAsync(int applicationId, int? postId, string comment)
    {
        await LoadMeAsync();
        return await Run(() => new MatchingService(Db).ExpressInterestAsync(applicationId, postId, Me, comment ?? ""),
            "受入の意向を人事部に伝えました。", () => RedirectToPage(new { tab = "matches" }));
    }

    public async Task<IActionResult> OnPostRespondAsync(int requestId, bool consider, string response)
    {
        await LoadMeAsync();
        return await Run(() => new MatchingService(Db).RespondAsync(requestId, Me, consider, response ?? ""),
            consider ? "「受入を検討する」と回答しました。人事部から審査の依頼が届きます。" : "「受入困難」と回答しました。",
            () => RedirectToPage(new { tab = "requests" }));
    }
}
