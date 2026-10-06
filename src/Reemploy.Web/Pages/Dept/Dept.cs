using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Dept;

/// <summary>受入部署の一覧（自部署に割り当てられた申請）。</summary>
public class IndexModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "todo";
    public List<Row> Rows { get; set; } = [];
    public Dictionary<string, int> Counts { get; set; } = [];

    public sealed record Row(ReemployApplication App, Deadline? Due, DeptReview? Review, bool MyTurn);

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var deptId = Me.DepartmentId;
        var apps = await Db.Applications.AsNoTracking().Include(a => a.Employee!).ThenInclude(e => e.Department).Include(a => a.FirstPost)
            .Where(a => a.AssignedDepartmentId == deptId && a.Status != AppStatus.Draft).OrderBy(a => a.RetirementDate).ToListAsync();
        var ids = apps.Select(a => a.Id).ToList();
        var deadlines = await Db.Deadlines.AsNoTracking().Where(d => ids.Contains(d.ApplicationId) && d.Stage == DeadlineStage.DeptReview).ToListAsync();
        var reviews = await Db.DeptReviews.AsNoTracking().Where(r => ids.Contains(r.ApplicationId) && r.DepartmentId == deptId).ToListAsync();
        var all = apps.Select(a =>
        {
            var r = reviews.Where(x => x.ApplicationId == a.Id).OrderByDescending(x => x.Round).FirstOrDefault();
            var myTurn = a.Status == AppStatus.DeptReview || (a.Status == AppStatus.DeptApproval && Me.IsDeptApprover);
            return new Row(a, deadlines.FirstOrDefault(d => d.ApplicationId == a.Id), r, myTurn);
        }).ToList();
        Counts["todo"] = all.Count(r => r.MyTurn);
        Counts["progress"] = all.Count(r => !r.MyTurn && r.App.Status is not (AppStatus.Contracted or AppStatus.Rejected or AppStatus.Withdrawn));
        Counts["done"] = all.Count(r => r.App.Status is AppStatus.Contracted or AppStatus.Rejected or AppStatus.Withdrawn);
        Rows = Tab switch
        {
            "progress" => all.Where(r => !r.MyTurn && r.App.Status is not (AppStatus.Contracted or AppStatus.Rejected or AppStatus.Withdrawn)).ToList(),
            "done" => all.Where(r => r.App.Status is AppStatus.Contracted or AppStatus.Rejected or AppStatus.Withdrawn).ToList(),
            _ => all.Where(r => r.MyTurn).ToList(),
        };
    }
}

/// <summary>受入部署の審査画面（審査・勤務条件の提案・部署長承認・受入準備）。</summary>
public class ReviewModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    public ReemployApplication App { get; set; } = null!;
    public DeptReview Review { get; set; } = null!;
    public List<DeptReview> PastReviews { get; set; } = [];
    public ConditionSet? Cond { get; set; }
    public List<(FieldDefinition F, string? V, EffectiveAccess A)> Answers { get; set; } = [];
    public List<Location> Locations { get; set; } = [];
    public Deadline? Due { get; set; }
    public GenericPage? OnboardingPage { get; set; }
    public List<FieldDefinition> OnboardingFields { get; set; } = [];
    public Dictionary<string, string?> Values { get; set; } = [];
    public FieldPolicy Policy { get; set; } = null!;
    public int ChatThreadId { get; set; }
    public bool Editable => App.Status == AppStatus.DeptReview && Me.DepartmentId == App.AssignedDepartmentId && Review.Status is ReviewStatus.Draft or ReviewStatus.Returned;
    public bool CanApprove => App.Status == AppStatus.DeptApproval && Me.IsDeptApprover && Me.DepartmentId == App.AssignedDepartmentId;

    private async Task<bool> LoadAsync()
    {
        await LoadMeAsync();
        var app = await Db.Applications.Include(a => a.Employee!).ThenInclude(e => e.Department).Include(a => a.Employee!).ThenInclude(e => e.Location)
            .Include(a => a.FirstPost).Include(a => a.SecondPost).Include(a => a.AssignedDepartment).FirstOrDefaultAsync(a => a.Id == Id);
        if (app is null || app.Status == AppStatus.Draft) return false;
        var mine = app.AssignedDepartmentId == Me.DepartmentId || await Db.DeptReviews.AnyAsync(r => r.ApplicationId == app.Id && r.DepartmentId == Me.DepartmentId);
        if (!mine) return false;   // 他部署の申請は存在を伏せる
        App = app;
        PastReviews = await Db.DeptReviews.Include(r => r.Reviewer).Include(r => r.Approver).Include(r => r.Department)
            .Where(r => r.ApplicationId == app.Id && r.DepartmentId == Me.DepartmentId).OrderByDescending(r => r.Round).ToListAsync();
        Review = PastReviews.First();
        Cond = app.AssignedDepartmentId == Me.DepartmentId ? await new Workflow(Db).LatestConditionAsync(app.Id) : null;
        Locations = await Db.Locations.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync();
        Due = await Db.Deadlines.FirstOrDefaultAsync(d => d.ApplicationId == app.Id && d.Stage == DeadlineStage.DeptReview);
        Policy = await FieldPolicy.ForAsync(Db, Me);
        var values = await Db.FieldValues.AsNoTracking().Where(v => v.ApplicationId == app.Id).ToListAsync();
        var fields = await Db.Fields.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.SortOrder).ToListAsync();
        Answers = fields.Where(f => f.Page == FormPage.Application).Select(f => (f, values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value, Policy.For(f)))
            .Where(x => x.Item3.Visible).ToList();
        OnboardingPage = await Db.GenericPages.AsNoTracking().FirstOrDefaultAsync(p => p.IsActive && p.FillerRole == AccountRole.Dept && app.Status >= p.ShowFromStatus);
        if (OnboardingPage is not null && Policy.PageVisible(OnboardingPage) && !Workflow.IsClosed(app.Status) && app.AssignedDepartmentId == Me.DepartmentId)
        {
            OnboardingFields = fields.Where(f => f.GenericPageId == OnboardingPage.Id && Policy.For(f).Visible).ToList();
            Values = OnboardingFields.ToDictionary(f => f.Key, f => values.FirstOrDefault(v => v.FieldDefinitionId == f.Id)?.Value);
        }
        else OnboardingPage = null;
        // 健康など要配慮個人情報を閲覧したことを記録する
        var sensitive = Answers.Where(a => a.F.IsSensitive && a.A.CanRead && !string.IsNullOrEmpty(a.V)).Select(a => a.F.Label).ToList();
        if (sensitive.Count > 0)
            Db.AuditLogs.Add(new AuditLog { ApplicationId = app.Id, Action = "VIEW_SENSITIVE", Entity = "FieldValue", EntityKey = app.Id.ToString(), Changes = System.Text.Json.JsonSerializer.Serialize(new { 項目 = sensitive }, Reemploy.Core.Data.Json.Options) });
        await Db.SaveChangesAsync();
        ChatThreadId = (await new ChatService(Db).ThreadsForAsync(Me.Id, app.Id)).Select(t => t.Thread.Id).FirstOrDefault();
        return true;
    }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    private ReviewInput ReadReview() => new()
    {
        Decision = Enum.TryParse<ReviewDecision>(Request.Form["Decision"], out var d) ? d : null,
        ScoreSkill = int.TryParse(Request.Form["ScoreSkill"], out var s1) ? s1 : null,
        ScoreMotivation = int.TryParse(Request.Form["ScoreMotivation"], out var s2) ? s2 : null,
        ScoreFit = int.TryParse(Request.Form["ScoreFit"], out var s3) ? s3 : null,
        Comment = Request.Form["Comment"].ToString(),
        DeclineReason = Request.Form["DeclineReason"].ToString(),
    };

    private async Task SaveProposalAsync(Workflow wf)
    {
        var c = await wf.CurrentDraftConditionAsync(Id);
        if (c is null) return;
        var f = Request.Form;
        await wf.UpdateConditionAsync(c.Id, Me, x =>
        {
            x.DutiesInitial = f["DutiesInitial"].ToString().Trim();
            x.DutiesScope = f["DutiesScope"].ToString().Trim();
            x.Position = f["Position"].ToString().Trim();
            if (int.TryParse(f["LocationId"], out var loc)) x.LocationId = loc;
            x.WorkplaceInitial = f["WorkplaceInitial"].ToString().Trim();
            if (Enum.TryParse<WorkStyle>(f["WorkStyle"], out var ws)) x.WorkStyle = ws;
            if (int.TryParse(f["DaysPerWeek"], out var days)) x.DaysPerWeek = Math.Clamp(days, 1, 6);
            x.StartTime = f["StartTime"].ToString();
            x.EndTime = f["EndTime"].ToString();
            if (int.TryParse(f["BreakMinutes"], out var br)) x.BreakMinutes = Math.Clamp(br, 0, 180);
            x.Overtime = f["Overtime"] == "true";
            if (Enum.TryParse<DutySameness>(f["DutySameness"], out var same)) x.DutySameness = same;
        });
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await LoadAsync()) return NotFound();
        var wf = new Workflow(Db);
        return await Run(async () => { await wf.SaveReviewAsync(Id, Me, ReadReview()); await SaveProposalAsync(wf); }, "審査内容を保存しました（まだ提出していません）。");
    }

    public async Task<IActionResult> OnPostSubmitAsync()
    {
        if (!await LoadAsync()) return NotFound();
        var wf = new Workflow(Db);
        return await Run(async () => { await SaveProposalAsync(wf); await wf.SubmitReviewAsync(Id, Me, ReadReview()); },
            Me.IsDeptApprover ? "審査を承認し、人事部へ送りました。" : "審査を提出しました。部署長の承認後に人事部へ送られます。");
    }

    public async Task<IActionResult> OnPostApproveAsync(string comment)
    {
        if (!await LoadAsync()) return NotFound();
        return await Run(() => new Workflow(Db).ApproveReviewAsync(Id, Me, comment ?? ""), "承認し、人事部へ送りました。");
    }

    public async Task<IActionResult> OnPostReturnAsync(string comment)
    {
        if (!await LoadAsync()) return NotFound();
        return await Run(() => new Workflow(Db).ReturnReviewAsync(Id, Me, comment ?? ""), "担当者へ差し戻しました。");
    }

    public async Task<IActionResult> OnPostOnboardingAsync()
    {
        if (!await LoadAsync() || OnboardingPage is null) return NotFound();
        var input = FormBinding.Read(Request.Form, OnboardingFields);
        return await Run(async () =>
        {
            var errors = await new Workflow(Db).SaveFieldsAsync(Id, Me, input, FormPage.General, OnboardingPage.Id, validate: true);
            if (errors.Count > 0) throw new WorkflowException(string.Join(" / ", errors.Values));
        }, "受入準備チェックを保存しました。");
    }

    public FieldInputModel Input(FieldDefinition f) => new(f, Values.GetValueOrDefault(f.Key), Policy.For(f), null);
}

/// <summary>受入ポスト（社内公募型の募集枠）の管理。</summary>
public class PostsModel : AppPageModel
{
    public List<AcceptancePost> Posts { get; set; } = [];
    public List<Location> Locations { get; set; } = [];
    [BindProperty(SupportsGet = true)] public int? Edit { get; set; }
    public AcceptancePost? Editing { get; set; }
    public Dictionary<int, int> Applicants { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Posts = await Db.Posts.Include(p => p.Location).Where(p => p.DepartmentId == Me.DepartmentId).OrderByDescending(p => p.IsOpen).ThenBy(p => p.Id).ToListAsync();
        Locations = await Db.Locations.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync();
        Editing = Edit is null ? null : Posts.FirstOrDefault(p => p.Id == Edit);
        var ids = Posts.Select(p => p.Id).ToList();
        Applicants = await Db.Applications.Where(a => a.FirstPostId != null && ids.Contains(a.FirstPostId.Value) && a.Status != AppStatus.Draft)
            .GroupBy(a => a.FirstPostId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
    }

    public async Task<IActionResult> OnPostSaveAsync(int? id)
    {
        await LoadMeAsync();
        var f = Request.Form;
        var title = f["Title"].ToString().Trim();
        if (title.Length == 0 || f["Description"].ToString().Trim().Length == 0) { FlashError = "ポスト名と業務内容を入力してください。"; return RedirectToPage(new { edit = id }); }
        var p = id is null ? new AcceptancePost { DepartmentId = Me.DepartmentId!.Value, CreatedAt = Db.Now } : await Db.Posts.FirstAsync(x => x.Id == id && x.DepartmentId == Me.DepartmentId);
        p.Title = title;
        p.Description = f["Description"].ToString().Trim();
        p.RequiredSkills = f["RequiredSkills"].ToString().Trim();
        p.LocationId = int.TryParse(f["LocationId"], out var loc) ? loc : null;
        p.WorkStyle = Enum.TryParse<WorkStyle>(f["WorkStyle"], out var ws) ? ws : WorkStyle.FullTime;
        p.DaysPerWeek = int.TryParse(f["DaysPerWeek"], out var d) ? Math.Clamp(d, 1, 6) : 5;
        p.WageType = Enum.TryParse<WageType>(f["WageType"], out var wt) ? wt : WageType.Monthly;
        p.WageMin = decimal.TryParse(f["WageMin"], NumberStyles.Number, CultureInfo.InvariantCulture, out var min) ? min : 0;
        p.WageMax = decimal.TryParse(f["WageMax"], NumberStyles.Number, CultureInfo.InvariantCulture, out var max) ? max : 0;
        if (p.WageMax < p.WageMin) { FlashError = "賃金の上限は下限以上にしてください。"; return RedirectToPage(new { edit = id }); }
        p.Headcount = int.TryParse(f["Headcount"], out var h) ? Math.Max(1, h) : 1;
        p.IsOpen = f["IsOpen"] == "true";
        if (id is null) Db.Posts.Add(p);
        await Db.SaveChangesAsync();
        Flash = id is null ? "受入ポストを登録しました。応募ページに掲載されます。" : "受入ポストを更新しました。";
        return RedirectToPage();
    }
}
