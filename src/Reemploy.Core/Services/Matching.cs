using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>一致度の内訳 1 行（項目・判定・説明・点数）。</summary>
public sealed record MatchFactor(string Item, string Result, string Detail, int Points)
{
    /// <summary>"ok"＝一致、"partial"＝一部一致、"ng"＝不一致。</summary>
    public string Tone => Result switch { "ok" => "green", "partial" => "amber", _ => "gray" };
}

public sealed record MatchResult(ReemployApplication App, AcceptancePost Post, int Score, bool IsMatch, bool HardFail, string? HardFailReason, List<MatchFactor> Factors);

/// <summary>応募者 1 人分の判定（合うポスト・最も近いポスト）。</summary>
public sealed record ApplicantMatches(ReemployApplication App, Dictionary<string, string> Answers, List<MatchResult> Matches, MatchResult? Nearest)
{
    public bool HasMatch => Matches.Count > 0;
}

/// <summary>
/// 応募内容と受入ポスト（募集内容）の照合。
/// 勤務形態・週の日数・勤務地（転居の可否を含む）・強みと求める経験の一致、本人が選んだ希望ポストから点数を付ける。
/// 本人が「現在の勤務地のみ」を希望しているのに勤務地が違う場合などは、点数に関係なく不一致（HardFail）にする。
/// </summary>
public sealed class MatchingService(AppDbContext db)
{
    /// <summary>照合の対象にする状態（受入部署が決まる前後の段階）。</summary>
    public static readonly AppStatus[] TargetStatuses = [AppStatus.DeptReview, AppStatus.DeptApproval, AppStatus.HrCheck];

    /// <summary>強みの選択肢と、ポストの文面から探す言葉。</summary>
    public static readonly Dictionary<string, string[]> StrengthKeywords = new()
    {
        ["技術・専門知識の継承"] = ["技術", "継承", "設計", "標準", "専門", "レビュー"],
        ["若手の育成・指導"] = ["育成", "指導", "講師", "研修", "教育", "後進", "教材"],
        ["顧客・取引先との関係維持"] = ["顧客", "取引先", "営業", "代理店", "引継ぎ", "リレーション"],
        ["品質・安全管理"] = ["品質", "安全", "監査", "ISO", "巡視", "保全"],
        ["業務改善・DX"] = ["改善", "DX", "システム", "効率", "標準化"],
        ["管理・調整業務"] = ["管理", "調整", "業者", "計画"],
        ["海外業務・語学"] = ["海外", "語学", "英語", "アジア", "グローバル"],
    };

    /// <summary>求める経験の文面から照合に使わない言葉（年数・程度を表す語）。</summary>
    private static readonly HashSet<string> NoiseWords = ["年以上", "以上", "実務", "程度", "年", "経験者", "歓迎"];

    public static readonly string[] SummaryKeys =
        ["work_style", "days_per_week", "desired_location", "relocation", "strengths", "desired_duties", "career_summary", "licenses"];

    public async Task<List<ApplicantMatches>> EvaluateAsync(int? onlyDepartmentPosts = null)
    {
        var p = await PolicySettings.LoadAsync(db);
        var threshold = p.Int("Matching.Threshold");
        var apps = await db.Applications.AsNoTracking().Include(a => a.Employee!).ThenInclude(e => e.Location).Include(a => a.Employee!).ThenInclude(e => e.Department)
            .Include(a => a.AssignedDepartment).Include(a => a.HrOwner)
            .Where(a => TargetStatuses.Contains(a.Status)).OrderBy(a => a.RetirementDate).ToListAsync();
        var ids = apps.Select(a => a.Id).ToList();
        var values = await db.FieldValues.AsNoTracking().Where(v => ids.Contains(v.ApplicationId))
            .Join(db.Fields, v => v.FieldDefinitionId, f => f.Id, (v, f) => new { v.ApplicationId, f.Key, v.Value }).ToListAsync();
        var posts = await db.Posts.AsNoTracking().Include(x => x.Department).Include(x => x.Location).Where(x => x.IsOpen).ToListAsync();
        var locations = await db.Locations.AsNoTracking().ToListAsync();

        var result = new List<ApplicantMatches>();
        foreach (var app in apps)
        {
            var answers = values.Where(v => v.ApplicationId == app.Id).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value);
            var scored = posts.Select(post => Score(app, answers, post, locations, threshold)).OrderByDescending(m => m.Score).ToList();
            var matches = scored.Where(m => m.IsMatch).ToList();
            if (onlyDepartmentPosts is { } d) matches = matches.Where(m => m.Post.DepartmentId == d).ToList();
            result.Add(new ApplicantMatches(app, answers, matches, scored.FirstOrDefault()));
        }
        return result;
    }

    /// <summary>応募 1 件 × ポスト 1 件の照合。</summary>
    public static MatchResult Score(ReemployApplication app, IReadOnlyDictionary<string, string> answers, AcceptancePost post, IReadOnlyList<Location> locations, int threshold)
    {
        var f = new List<MatchFactor>();
        string A(string key) => answers.TryGetValue(key, out var v) ? v : "";
        string? hardFail = null;

        // 本人が選んだ希望ポスト
        var preferred = app.FirstPostId == post.Id ? 40 : app.SecondPostId == post.Id ? 30 : 0;
        if (preferred > 0) f.Add(new("希望ポスト", "ok", app.FirstPostId == post.Id ? "第 1 希望として選択" : "第 2 希望として選択", preferred));

        // 勤務形態
        var desiredStyle = ParseStyle(A("work_style"));
        if (desiredStyle is null) f.Add(new("勤務形態", "ng", "希望が未入力", 0));
        else if (desiredStyle == post.WorkStyle) f.Add(new("勤務形態", "ok", $"{Labels.Of(post.WorkStyle)}（希望どおり）", 25));
        else f.Add(new("勤務形態", "ng", $"希望 {Labels.Of(desiredStyle.Value)} ／ 募集 {Labels.Of(post.WorkStyle)}", 0));

        // 週の勤務日数
        var desiredDays = int.TryParse(new string(A("days_per_week").Where(char.IsDigit).ToArray()), out var dd) ? dd : 0;
        var diff = desiredDays == 0 ? 9 : Math.Abs(desiredDays - post.DaysPerWeek);
        f.Add(diff switch
        {
            0 => new("週の日数", "ok", $"週 {post.DaysPerWeek} 日（希望どおり）", 15),
            1 => new("週の日数", "partial", $"希望 週 {desiredDays} 日 ／ 募集 週 {post.DaysPerWeek} 日", 8),
            _ => new("週の日数", "ng", desiredDays == 0 ? "希望が未入力" : $"希望 週 {desiredDays} 日 ／ 募集 週 {post.DaysPerWeek} 日", 0),
        });

        // 勤務地と転居の可否
        var desiredLoc = DesiredLocation(app, A("desired_location"), locations);
        var reloc = A("relocation");
        var postLoc = post.Location;
        if (postLoc is null) f.Add(new("勤務地", "partial", "募集の勤務地が未設定", 10));
        else if (desiredLoc is not null && desiredLoc.Id == postLoc.Id) f.Add(new("勤務地", "ok", $"{postLoc.Name}（希望どおり）", 25));
        else
        {
            var current = app.Employee?.Location;
            var samePref = postLoc.Prefecture is not null && (postLoc.Prefecture == desiredLoc?.Prefecture || postLoc.Prefecture == current?.Prefecture);
            if (preferred > 0 && !samePref)
                f.Add(new("勤務地", "partial", $"{postLoc.Name}（本人の転居の希望「{reloc}」と異なるが、本人がこのポストを選択。要確認）", 5));
            else if (reloc.Contains("現在の勤務地のみ"))
            {
                hardFail = $"本人は現在の勤務地のみを希望（募集は {postLoc.Name}）";
                f.Add(new("勤務地", "ng", hardFail, 0));
            }
            else if (samePref) f.Add(new("勤務地", "partial", $"{postLoc.Name}（同じ都道府県・転居なし）", 15));
            else if (reloc.Contains("転居を伴う異動も可")) f.Add(new("勤務地", "partial", $"{postLoc.Name}（転居を伴う・本人は可）", 10));
            else
            {
                hardFail = $"転居を伴う勤務地（{postLoc.Name}）で、本人は転居を希望していない";
                f.Add(new("勤務地", "ng", hardFail, 0));
            }
        }

        // 強み・経験と求める経験
        var postText = $"{post.Title} {post.Description} {post.RequiredSkills}";
        var hits = new List<string>();
        foreach (var s in A("strengths").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (StrengthKeywords.TryGetValue(s, out var words) && words.Any(w => postText.Contains(w, StringComparison.OrdinalIgnoreCase))) hits.Add(s);
        var freeText = $"{A("career_summary")} {A("desired_duties")} {A("licenses")}";
        var skillWords = post.RequiredSkills.Split(['、', '・', ',', ' ', '　', '/', '（', '）', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && !w.EndsWith("経験") && !w.EndsWith("知識") && !w.All(c => char.IsDigit(c) || c == '.')
                        && !NoiseWords.Contains(w)).ToList();
        var textHits = skillWords.Where(w => freeText.Contains(w, StringComparison.OrdinalIgnoreCase)).ToList();
        var skillPoints = Math.Min(35, hits.Count * 15 + textHits.Count * 10);
        var detail = hits.Count + textHits.Count == 0 ? "強み・経験の記述に、募集が求める内容との共通点が見つからない"
            : string.Join("、", hits.Concat(textHits.Select(t => $"経験「{t}」")));
        f.Add(new("強み・経験", skillPoints >= 25 ? "ok" : skillPoints > 0 ? "partial" : "ng", detail, skillPoints));

        var score = Math.Min(100, f.Sum(x => x.Points));
        var isMatch = hardFail is null && (preferred > 0 || score >= threshold);
        return new MatchResult(app, post, score, isMatch, hardFail is not null, hardFail, f);
    }

    public static WorkStyle? ParseStyle(string v)
        => v.StartsWith("フルタイム") ? WorkStyle.FullTime : v.StartsWith("短時間") ? WorkStyle.ShortTime : v.StartsWith("日数限定") ? WorkStyle.Alternate : null;

    public static Location? DesiredLocation(ReemployApplication app, string desired, IReadOnlyList<Location> locations)
    {
        if (string.IsNullOrEmpty(desired) || desired == "現在の勤務地") return app.Employee?.Location;
        var text = desired.StartsWith(FormValidator.OtherPrefix) ? desired[FormValidator.OtherPrefix.Length..] : desired;
        return locations.FirstOrDefault(l => l.Name == text) ?? locations.FirstOrDefault(l => text.Contains(l.Name) || (l.Prefecture is not null && text.Contains(l.Prefecture)));
    }

    // ───────────────────────── 検討依頼 ─────────────────────────

    public const string DeptPlaceholder = "{{宛先部署}}";
    public const string DuePlaceholder = "{{回答期限}}";

    /// <summary>
    /// 既定の依頼文（既定文 CONSIDER_REQUEST に応募内容を差し込む）。人事が画面で編集してから送る。
    /// {{宛先部署}} と {{回答期限}} は残しておき、送信時に依頼先の部署名と画面で選んだ期限に置き換える。
    /// </summary>
    public async Task<(string Subject, string Body)> DraftRequestAsync(ReemployApplication app, IReadOnlyDictionary<string, string> answers, DateOnly due)
    {
        var t = await db.MailTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Code == "CONSIDER_REQUEST");
        var values = RequestValues(app, answers, due);
        return (TemplateRenderer.Render(t?.Subject ?? "【再雇用】受入のご検討のお願い：{{氏名}} さん", values),
                TemplateRenderer.Render(t?.Body ?? "", values));
    }

    public static Dictionary<string, string> RequestValues(ReemployApplication app, IReadOnlyDictionary<string, string> answers, DateOnly due)
    {
        string A(string key) => answers.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : "（記入なし）";
        string Disp(string v) => v.StartsWith(FormValidator.OtherPrefix) ? "その他（" + v[FormValidator.OtherPrefix.Length..] + "）" : v;
        return new Dictionary<string, string>
        {
            ["氏名"] = app.Employee?.Name ?? "",
            ["申請番号"] = app.ApplicationNo,
            ["現所属"] = app.Employee?.Department?.Name ?? "",
            ["定年日"] = Labels.Date(app.RetirementDate),
            ["希望勤務形態"] = Disp(A("work_style")),
            ["希望日数"] = A("days_per_week"),
            ["希望勤務地"] = Disp(A("desired_location")),
            ["転居"] = A("relocation"),
            ["強み"] = string.Join("、", A("strengths").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Disp)),
            ["希望業務"] = A("desired_duties"),
            ["経験"] = A("career_summary"),
        };
    }

    /// <summary>人事が受入部署へ検討依頼を送る（部署ごとに 1 件ずつ記録し、部署のメンバーへ通知・メール）。</summary>
    public async Task<List<ConsiderationRequest>> SendRequestsAsync(int applicationId, Account hr, IReadOnlyList<int> departmentIds, string subject, string message, DateOnly due)
    {
        if (!Workflow.IsHr(hr)) throw new WorkflowException("検討依頼を送れるのは人事部です。");
        if (departmentIds.Count == 0) throw new WorkflowException("依頼先の受入部署を 1 つ以上選んでください。");
        if (string.IsNullOrWhiteSpace(message)) throw new WorkflowException("依頼文を入力してください。");
        if (message.Length > 4000) throw new WorkflowException("依頼文は 4,000 文字以内にしてください。");
        if (due < db.Today) throw new WorkflowException("回答期限は今日以降の日付にしてください。");
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (!TargetStatuses.Contains(app.Status)) throw new WorkflowException("受入部署が決まる前（部署審査中〜人事確認中）の応募に送れます。");
        var notifier = new Notifier(db);
        var p = await PolicySettings.LoadAsync(db);
        var list = new List<ConsiderationRequest>();
        foreach (var deptId in departmentIds.Distinct())
        {
            var dept = await db.Departments.FirstAsync(d => d.Id == deptId);
            if (await db.ConsiderationRequests.AnyAsync(r => r.ApplicationId == applicationId && r.DepartmentId == deptId && r.Status == ConsiderationStatus.Open))
                throw new WorkflowException($"{dept.Name} には回答待ちの依頼がすでにあります。");
            var text = message.Trim().Replace(DeptPlaceholder, dept.Name).Replace(DuePlaceholder, Labels.Date(due));
            var subj = subject.Trim().Replace(DeptPlaceholder, dept.Name).Replace(DuePlaceholder, Labels.Date(due));
            var r = new ConsiderationRequest
            {
                ApplicationId = applicationId, DepartmentId = deptId, Message = text, DueDate = due, RequestedById = hr.Id,
                RequestedAt = db.Now, Status = ConsiderationStatus.Open,
            };
            db.ConsiderationRequests.Add(r);
            list.Add(r);
            var members = await db.Accounts.Where(a => a.IsActive && a.Role == AccountRole.Dept && a.DepartmentId == deptId).ToListAsync();
            notifier.Notify(members.Select(m => m.Id), "人事部から受入の検討依頼", $"{app.Employee!.Name} さんの受入をご検討ください（回答期限 {Labels.Date(due)}）。", "/Dept/Matching?tab=requests");
            foreach (var m in members.Where(m => !string.IsNullOrWhiteSpace(m.Email)))
            {
                db.MailLogs.Add(new MailLog
                {
                    To = m.Email, Subject = subj.Length > 200 ? subj[..200] : subj,
                    Body = $"{text}\n\n回答はこちらから: {p.BaseUrl}/Dept/Matching?tab=requests\n\n――――――――――――――――\n{p.CompanyName} 人事部 再雇用制度担当（{hr.DisplayName}）",
                    TemplateCode = "CONSIDER_REQUEST", ApplicationId = applicationId, AccountId = m.Id, Status = MailStatus.Queued, Trigger = "手動", CreatedAt = db.Now,
                });
            }
        }
        await db.SaveChangesAsync();
        return list;
    }

    /// <summary>受入部署の回答（受入を検討する／受入困難）。</summary>
    public async Task RespondAsync(int requestId, Account dept, bool consider, string response)
    {
        var r = await db.ConsiderationRequests.Include(x => x.Application!).ThenInclude(a => a.Employee).Include(x => x.Department).FirstAsync(x => x.Id == requestId);
        if (dept.Role != AccountRole.Dept || dept.DepartmentId != r.DepartmentId) throw new WorkflowException("この依頼に回答できるのは依頼先の部署です。");
        if (r.Status != ConsiderationStatus.Open) throw new WorkflowException("この依頼は回答済み、または取り下げられています。");
        if (!consider && string.IsNullOrWhiteSpace(response)) throw new WorkflowException("受入が難しい場合は理由を入力してください。");
        r.Status = consider ? ConsiderationStatus.Considering : ConsiderationStatus.Declined;
        r.Response = (response ?? "").Trim();
        r.RespondedById = dept.Id;
        r.RespondedAt = db.Now;
        var notifier = new Notifier(db);
        var app = r.Application!;
        var targets = await db.Accounts.Where(a => a.Id == r.RequestedById || a.Id == app.HrOwnerId).ToListAsync();
        var label = consider ? "受入を検討する" : "受入困難";
        notifier.Notify(targets.Select(t => t.Id), $"検討依頼に回答（{label}）", $"{r.Department!.Name}: {app.Employee!.Name} さん", "/Hr/Matching?tab=requests");
        foreach (var t in targets)
            await notifier.MailAsync("CONSIDER_RESPONSE", t, app, "自動", new Dictionary<string, string>
            {
                ["部署名"] = r.Department.Name, ["回答"] = label, ["回答内容"] = r.Response,
                ["URL"] = (await PolicySettings.LoadAsync(db)).BaseUrl + "/Hr/Matching?tab=requests",
            });
        await db.SaveChangesAsync();
    }

    public async Task WithdrawRequestAsync(int requestId, Account hr)
    {
        if (!Workflow.IsHr(hr)) throw new WorkflowException("人事部の操作です。");
        var r = await db.ConsiderationRequests.FirstAsync(x => x.Id == requestId);
        if (r.Status != ConsiderationStatus.Open) throw new WorkflowException("回答待ちの依頼だけ取り下げられます。");
        r.Status = ConsiderationStatus.Withdrawn;
        r.RespondedAt = db.Now;
        await db.SaveChangesAsync();
    }

    /// <summary>受入部署が、自部署のポストに合う応募者について受入の意向を人事に伝える。</summary>
    public async Task ExpressInterestAsync(int applicationId, int? postId, Account dept, string comment)
    {
        if (dept.Role != AccountRole.Dept || dept.DepartmentId is null) throw new WorkflowException("受入部署のアカウントで操作してください。");
        var app = await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == applicationId);
        if (!TargetStatuses.Contains(app.Status)) throw new WorkflowException("この応募は受入部署の検討段階を過ぎています。");
        if (postId is { } pid && !await db.Posts.AnyAsync(x => x.Id == pid && x.DepartmentId == dept.DepartmentId))
            throw new WorkflowException("自部署のポストを選んでください。");
        if (await db.DeptInterests.AnyAsync(x => x.ApplicationId == applicationId && x.DepartmentId == dept.DepartmentId))
            throw new WorkflowException("この応募者への受入の意向は、すでに人事に伝えています。");
        db.DeptInterests.Add(new DeptInterest
        {
            ApplicationId = applicationId, PostId = postId, DepartmentId = dept.DepartmentId.Value, AccountId = dept.Id, Comment = (comment ?? "").Trim(), CreatedAt = db.Now,
        });
        var deptName = (await db.Departments.FirstAsync(d => d.Id == dept.DepartmentId)).Name;
        var notifier = new Notifier(db);
        var hrs = app.HrOwnerId is { } o ? await db.Accounts.Where(a => a.Id == o).ToListAsync()
            : await db.Accounts.Where(a => a.IsActive && (a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin)).ToListAsync();
        notifier.Notify(hrs.Select(h => h.Id), "受入部署から受入の意向", $"{deptName}: {app.Employee!.Name} さん", "/Hr/Matching");
        foreach (var h in hrs)
            await notifier.MailAsync("MATCH_INTEREST", h, app, "自動", new Dictionary<string, string>
            {
                ["部署名"] = deptName, ["コメント"] = string.IsNullOrWhiteSpace(comment) ? "" : "コメント: " + comment.Trim(),
                ["URL"] = (await PolicySettings.LoadAsync(db)).BaseUrl + "/Hr/Matching",
            });
        await db.SaveChangesAsync();
    }
}
