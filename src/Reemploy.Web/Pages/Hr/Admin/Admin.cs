using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Hr.Admin;

/// <summary>申請ページ・汎用ページの項目一覧。</summary>
public class FormsModel : AppPageModel
{
    public List<FieldDefinition> AppFields { get; set; } = [];
    public List<GenericPage> Pages { get; set; } = [];
    public Dictionary<int, int> OverrideCounts { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        AppFields = await Db.Fields.AsNoTracking().Where(f => f.Page == FormPage.Application).OrderBy(f => f.SortOrder).ToListAsync();
        Pages = await Db.GenericPages.AsNoTracking().Include(p => p.Fields).OrderBy(p => p.SortOrder).ToListAsync();
        OverrideCounts = await Db.FieldAccountSettings.GroupBy(s => s.FieldDefinitionId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
    }

    public async Task<IActionResult> OnPostPageAsync(int? id)
    {
        await LoadMeAsync();
        var f = Request.Form;
        var code = f["Code"].ToString().Trim();
        var title = f["Title"].ToString().Trim();
        if (code.Length == 0 || title.Length == 0) { FlashError = "コードと名称を入力してください。"; return RedirectToPage(); }
        var p = id is null ? new GenericPage() : await Db.GenericPages.FirstAsync(x => x.Id == id);
        if (id is null && await Db.GenericPages.AnyAsync(x => x.Code == code)) { FlashError = "同じコードのページがあります。"; return RedirectToPage(); }
        p.Code = code;
        p.Title = title;
        p.Description = f["Description"].ToString().Trim();
        p.FillerRole = Enum.TryParse<AccountRole>(f["FillerRole"], out var r) ? r : AccountRole.Applicant;
        p.ShowFromStatus = Enum.TryParse<AppStatus>(f["ShowFromStatus"], out var s) ? s : AppStatus.DeptReview;
        p.IsActive = f["IsActive"] == "true";
        p.SortOrder = int.TryParse(f["SortOrder"], out var so) ? so : 0;
        if (id is null) Db.GenericPages.Add(p);
        await Db.SaveChangesAsync();
        Flash = $"汎用ページ「{p.Title}」を保存しました。";
        return RedirectToPage();
    }
}

/// <summary>項目の編集（型・選択肢・必須・入力制約・既定の権限・アカウント別の設定）。</summary>
public class FieldEditModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    [BindProperty(SupportsGet = true)] public int? PageId { get; set; }
    public FieldDefinition Field { get; set; } = new();
    public List<GenericPage> Pages { get; set; } = [];
    public List<Account> Accounts { get; set; } = [];
    public List<FieldAccountSetting> Overrides { get; set; } = [];
    public List<string> Sections { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadMeAsync();
        if (Id is not null)
        {
            var f = await Db.Fields.FirstOrDefaultAsync(x => x.Id == Id);
            if (f is null) return NotFound();
            Field = f;
        }
        else
        {
            Field = new FieldDefinition { Page = PageId is null ? FormPage.Application : FormPage.General, GenericPageId = PageId, IsActive = true };
            if (PageId is not null) { Field.DefaultDept = FieldAccess.Hidden; }
        }
        Pages = await Db.GenericPages.OrderBy(p => p.SortOrder).ToListAsync();
        Accounts = await Db.Accounts.Where(a => a.IsActive && a.Role != AccountRole.Applicant).OrderBy(a => a.Role).ThenBy(a => a.DisplayName).ToListAsync();
        Overrides = Id is null ? [] : await Db.FieldAccountSettings.Include(s => s.Account).Where(s => s.FieldDefinitionId == Id).ToListAsync();
        Sections = await Db.Fields.Where(f => f.Page == FormPage.Application).Select(f => f.Section).Distinct().ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadMeAsync();
        var f = Request.Form;
        var key = f["Key"].ToString().Trim();
        var label = f["Label"].ToString().Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z][a-z0-9_]{1,59}$")) { FlashError = "キーは英小文字で始まる英小文字・数字・_（2〜60 文字）にしてください。"; return RedirectToPage(new { id = Id, pageId = PageId }); }
        if (label.Length == 0) { FlashError = "表示名を入力してください。"; return RedirectToPage(new { id = Id, pageId = PageId }); }
        var field = Id is null ? new FieldDefinition() : await Db.Fields.FirstAsync(x => x.Id == Id);
        if (await Db.Fields.AnyAsync(x => x.Key == key && x.Id != field.Id)) { FlashError = "同じキーの項目があります。"; return RedirectToPage(new { id = Id, pageId = PageId }); }
        int? I(string k) => int.TryParse(f[k], out var v) ? v : null;
        decimal? D(string k) => decimal.TryParse(f[k], NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
        field.Key = key;
        field.Label = label;
        field.Type = Enum.TryParse<FieldType>(f["Type"], out var t) ? t : FieldType.Text;
        field.GenericPageId = I("GenericPageId");
        field.Page = field.GenericPageId is null ? FormPage.Application : FormPage.General;
        field.Section = f["Section"].ToString().Trim();
        field.Options = string.Join("\n", f["Options"].ToString().Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
        field.AllowOtherText = f["AllowOtherText"] == "true";
        field.Required = f["Required"] == "true";
        field.MinLength = I("MinLength");
        field.MaxLength = I("MaxLength");
        field.MinValue = D("MinValue");
        field.MaxValue = D("MaxValue");
        field.Pattern = string.IsNullOrWhiteSpace(f["Pattern"]) ? null : f["Pattern"].ToString().Trim();
        field.PatternMessage = string.IsNullOrWhiteSpace(f["PatternMessage"]) ? null : f["PatternMessage"].ToString().Trim();
        field.HelpText = f["HelpText"].ToString().Trim();
        field.Placeholder = f["Placeholder"].ToString().Trim();
        field.SortOrder = I("SortOrder") ?? 0;
        field.IsSensitive = f["IsSensitive"] == "true";
        field.IsActive = f["IsActive"] == "true";
        field.DefaultApplicant = Enum.TryParse<FieldAccess>(f["DefaultApplicant"], out var a1) ? a1 : FieldAccess.Edit;
        field.DefaultDept = Enum.TryParse<FieldAccess>(f["DefaultDept"], out var a2) ? a2 : FieldAccess.Read;
        field.DefaultHr = Enum.TryParse<FieldAccess>(f["DefaultHr"], out var a3) ? a3 : FieldAccess.Read;
        if (field.Pattern is not null)
        {
            try { _ = new System.Text.RegularExpressions.Regex(field.Pattern); }
            catch (ArgumentException) { FlashError = "入力形式（正規表現）が正しくありません。"; return RedirectToPage(new { id = Id, pageId = PageId }); }
        }
        if (field.Type is FieldType.Select or FieldType.Radio or FieldType.MultiSelect && field.OptionList.Count() == 0) { FlashError = "選択式の項目には選択肢を 1 つ以上入力してください。"; return RedirectToPage(new { id = Id, pageId = PageId }); }
        if (Id is null) Db.Fields.Add(field);
        await Db.SaveChangesAsync();
        Flash = $"項目「{field.Label}」を保存しました。";
        return RedirectToPage(new { id = field.Id });
    }

    public async Task<IActionResult> OnPostOverrideAsync(int accountId, FieldAccess access, bool canExport, bool canViewHistory, string? note, bool remove)
    {
        await LoadMeAsync();
        var s = await Db.FieldAccountSettings.FirstOrDefaultAsync(x => x.FieldDefinitionId == Id && x.AccountId == accountId);
        if (remove) { if (s is not null) Db.FieldAccountSettings.Remove(s); }
        else
        {
            if (s is null) { s = new FieldAccountSetting { FieldDefinitionId = Id!.Value, AccountId = accountId }; Db.FieldAccountSettings.Add(s); }
            s.Access = access; s.CanExport = canExport; s.CanViewHistory = canViewHistory; s.Note = note?.Trim() ?? "";
        }
        await Db.SaveChangesAsync();
        Flash = remove ? "個別設定を削除し、役割の既定に戻しました。" : "アカウント別の設定を保存しました。";
        return RedirectToPage(new { id = Id });
    }
}

/// <summary>項目×アカウントの表示権限マトリクス。</summary>
public class PermissionsModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public AccountRole Role { get; set; } = AccountRole.Hr;
    [BindProperty(SupportsGet = true)] public int? PageFilter { get; set; }
    public List<Account> Accounts { get; set; } = [];
    public List<FieldDefinition> Fields { get; set; } = [];
    public List<GenericPage> Pages { get; set; } = [];
    public Dictionary<(int Field, int Account), FieldAccountSetting> Settings { get; set; } = [];
    public Dictionary<(int Page, int Account), PageAccountSetting> PageSettings { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Accounts = await Db.Accounts.AsNoTracking().Include(a => a.Department).Where(a => a.IsActive && (Role == AccountRole.Hr ? a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin : a.Role == Role))
            .OrderBy(a => a.DepartmentId).ThenBy(a => a.DisplayName).Take(40).ToListAsync();
        Pages = await Db.GenericPages.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync();
        var q = Db.Fields.AsNoTracking().Where(f => f.IsActive);
        q = PageFilter is null ? q.Where(f => f.Page == FormPage.Application) : q.Where(f => f.GenericPageId == PageFilter);
        Fields = await q.OrderBy(f => f.SortOrder).ToListAsync();
        var ids = Accounts.Select(a => a.Id).ToList();
        Settings = (await Db.FieldAccountSettings.AsNoTracking().Where(s => ids.Contains(s.AccountId)).ToListAsync()).ToDictionary(s => (s.FieldDefinitionId, s.AccountId));
        PageSettings = (await Db.PageAccountSettings.AsNoTracking().Where(s => ids.Contains(s.AccountId)).ToListAsync()).ToDictionary(s => (s.GenericPageId, s.AccountId));
    }

    /// <summary>マトリクスをまとめて保存する。役割の既定と同じ値は個別設定を持たない（既定の変更に追従させる）。</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        await LoadMeAsync();
        await OnGetAsync();
        var changed = 0;
        foreach (var f in Fields)
        foreach (var a in Accounts)
        {
            var v = Request.Form[$"m_{f.Id}_{a.Id}"].ToString();
            if (!Enum.TryParse<FieldAccess>(v, out var access)) continue;
            var existing = await Db.FieldAccountSettings.FirstOrDefaultAsync(s => s.FieldDefinitionId == f.Id && s.AccountId == a.Id);
            var def = FieldPolicy.RoleDefault(f, a.Role);
            if (access == def && existing is not null && existing.CanExport && existing.CanViewHistory) { Db.FieldAccountSettings.Remove(existing); changed++; }
            else if (access != def)
            {
                if (existing is null) { Db.FieldAccountSettings.Add(new FieldAccountSetting { FieldDefinitionId = f.Id, AccountId = a.Id, Access = access, Note = "権限マトリクスで設定" }); changed++; }
                else if (existing.Access != access) { existing.Access = access; changed++; }
            }
        }
        if (PageFilter is { } pid)
        {
            foreach (var a in Accounts)
            {
                var visible = Request.Form[$"p_{pid}_{a.Id}"] == "true";
                var ps = await Db.PageAccountSettings.FirstOrDefaultAsync(s => s.GenericPageId == pid && s.AccountId == a.Id);
                if (visible && ps is not null) { Db.PageAccountSettings.Remove(ps); changed++; }
                else if (!visible && ps is null) { Db.PageAccountSettings.Add(new PageAccountSetting { GenericPageId = pid, AccountId = a.Id, Visible = false }); changed++; }
            }
        }
        await Db.SaveChangesAsync();
        Flash = $"権限を保存しました（変更 {changed} 件）。";
        return RedirectToPage(new { role = Role, pageFilter = PageFilter });
    }
}

/// <summary>期限ルール・会社休日。</summary>
public class DeadlinesModel : AppPageModel
{
    public List<DeadlineRule> Rules { get; set; } = [];
    public List<CompanyHoliday> Holidays { get; set; } = [];
    public BusinessCalendar Calendar { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? SampleRetire { get; set; }
    public List<(DeadlineStage Stage, DateOnly Due, bool Compressed)> Sample { get; set; } = [];
    public DateOnly SampleRetireDate { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Rules = await Db.DeadlineRules.OrderBy(r => r.SortOrder).ToListAsync();
        Holidays = await Db.Holidays.Where(h => h.Date >= Db.Today.AddMonths(-1)).OrderBy(h => h.Date).ToListAsync();
        Calendar = await new DeadlineService(Db).CalendarAsync();
        SampleRetireDate = DateOnly.TryParse(SampleRetire, CultureInfo.InvariantCulture, out var d) ? d : Db.Today.AddDays(90);
        Sample = DeadlineService.Plan(Rules, Calendar, Db.Today, SampleRetireDate);
    }

    public async Task<IActionResult> OnPostRuleAsync(int id, DeadlineBase @base, int days, bool businessDays)
    {
        await LoadMeAsync();
        var r = await Db.DeadlineRules.FirstAsync(x => x.Id == id);
        r.Base = r.Stage == DeadlineStage.Contract ? @base : r.Stage == DeadlineStage.DeptReview ? DeadlineBase.Submission : DeadlineBase.PreviousStage;
        r.Days = r.Base == DeadlineBase.RetirementDate ? -Math.Abs(days) : Math.Clamp(days, 1, 120);
        r.BusinessDays = businessDays;
        await Db.SaveChangesAsync();
        Flash = $"期限ルール「{r.Name}」を保存しました。新しく受け付ける申請から適用されます。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostHolidayAsync(string date, string name, int? removeId)
    {
        await LoadMeAsync();
        if (removeId is not null)
        {
            var h = await Db.Holidays.FirstAsync(x => x.Id == removeId);
            Db.Holidays.Remove(h);
        }
        else
        {
            if (!DateOnly.TryParse(date, CultureInfo.InvariantCulture, out var d) || string.IsNullOrWhiteSpace(name)) { FlashError = "日付と名称を入力してください。"; return RedirectToPage(); }
            if (await Db.Holidays.AnyAsync(h => h.Date == d)) { FlashError = "その日は登録済みです。"; return RedirectToPage(); }
            Db.Holidays.Add(new CompanyHoliday { Date = d, Name = name.Trim() });
        }
        await Db.SaveChangesAsync();
        Flash = "会社休日を更新しました。";
        return RedirectToPage();
    }
}

/// <summary>メール既定文の編集（差込みのプレビュー付き）。</summary>
public class TemplatesModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    public List<MailTemplate> Templates { get; set; } = [];
    public MailTemplate? Current2 { get; set; }
    public string PreviewSubject { get; set; } = "";
    public string PreviewBody { get; set; } = "";

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Templates = await Db.MailTemplates.OrderBy(t => t.Code).ToListAsync();
        Current2 = Templates.FirstOrDefault(t => t.Id == Id) ?? Templates.FirstOrDefault();
        if (Current2 is not null)
        {
            var sample = await Db.Applications.Include(a => a.Employee).Where(a => a.Status != AppStatus.Draft).OrderBy(a => a.Id).FirstOrDefaultAsync();
            var values = await new Notifier(Db).ValuesAsync(Me, sample, new Dictionary<string, string> { ["期限名"] = "部署審査", ["期限"] = Labels.Date(Db.Today.AddDays(3)), ["残日数"] = "3", ["超過日数"] = "2" });
            PreviewSubject = TemplateRenderer.Render(Current2.Subject, values);
            PreviewBody = TemplateRenderer.Render(Current2.Body, values);
        }
    }

    public async Task<IActionResult> OnPostAsync(int id, string subject, string body, bool isActive)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(body)) { FlashError = "件名と本文を入力してください。"; return RedirectToPage(new { id }); }
        var t = await Db.MailTemplates.FirstAsync(x => x.Id == id);
        t.Subject = subject.Trim();
        t.Body = body.Replace("\r\n", "\n").Trim();
        t.IsActive = isActive;
        t.UpdatedAt = Db.Now;
        await Db.SaveChangesAsync();
        Flash = $"既定文「{t.Name}」を保存しました。";
        return RedirectToPage(new { id });
    }
}

/// <summary>データ連携（API キー・Webhook・CSV 出力）。</summary>
public class IntegrationModel : AppPageModel
{
    public List<ApiKey> Keys { get; set; } = [];
    public List<WebhookEndpoint> Endpoints { get; set; } = [];
    public List<IntegrationRun> Runs { get; set; } = [];
    [TempData] public string? NewKey { get; set; }
    public EntraIdOptions Entra { get; set; } = new();
    public int EntraLinked { get; set; }
    public int EntraTargets { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Entra = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<EntraIdOptions>>().Value;
        EntraLinked = await Db.Accounts.CountAsync(a => a.EntraObjectId != null);
        EntraTargets = await Db.Accounts.CountAsync(a => a.IsActive);
        Keys = await Db.ApiKeys.OrderByDescending(k => k.Id).ToListAsync();
        Endpoints = await Db.WebhookEndpoints.OrderBy(e => e.Id).ToListAsync();
        Runs = await Db.IntegrationRuns.OrderByDescending(r => r.Id).Take(20).ToListAsync();
    }

    public async Task<IActionResult> OnPostKeyAsync(string name)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(name)) { FlashError = "キーの用途（名前）を入力してください。"; return RedirectToPage(); }
        var raw = "rk_" + Passwords.NewToken();
        Db.ApiKeys.Add(new ApiKey { Name = name.Trim(), Prefix = raw[..8], KeyHash = Passwords.Sha256(raw), CreatedAt = Db.Now });
        await Db.SaveChangesAsync();
        NewKey = raw;
        Flash = "API キーを発行しました。キーはこの画面で一度だけ表示されます。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRevokeAsync(int id)
    {
        await LoadMeAsync();
        var k = await Db.ApiKeys.FirstAsync(x => x.Id == id);
        k.IsActive = false;
        await Db.SaveChangesAsync();
        Flash = $"API キー「{k.Name}」を無効にしました。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostWebhookAsync(int? id, string name, string url, string events, bool enabled, bool remove)
    {
        await LoadMeAsync();
        if (remove && id is not null)
        {
            var del = await Db.WebhookEndpoints.FirstAsync(x => x.Id == id);
            del.IsEnabled = false;
            await Db.SaveChangesAsync();
            Flash = "Webhook を停止しました。";
            return RedirectToPage();
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) { FlashError = "URL を正しく入力してください（https を推奨）。"; return RedirectToPage(); }
        var e = id is null ? new WebhookEndpoint { Secret = Passwords.NewToken() } : await Db.WebhookEndpoints.FirstAsync(x => x.Id == id);
        e.Name = string.IsNullOrWhiteSpace(name) ? u.Host : name.Trim();
        e.Url = url.Trim();
        e.Events = string.IsNullOrWhiteSpace(events) ? "*" : events.Trim();
        e.IsEnabled = enabled;
        if (id is null) Db.WebhookEndpoints.Add(e);
        await Db.SaveChangesAsync();
        Flash = "Webhook の宛先を保存しました。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostContractsAsync(string? from, bool sjis)
    {
        await LoadMeAsync();
        DateOnly? d = DateOnly.TryParse(from, CultureInfo.InvariantCulture, out var x) ? x : null;
        var csv = await new IntegrationService(Db).ExportContractsAsync(Me, d);
        return File(Csv.Encode(csv, sjis), "text/csv", $"再雇用契約データ_{Db.Now:yyyyMMdd_HHmm}.csv");
    }
}

/// <summary>規程・制度値と最低賃金。</summary>
public class SettingsModel : AppPageModel
{
    public List<Setting> Settings { get; set; } = [];
    public List<MinimumWage> Wages { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        Settings = await Db.Settings.OrderBy(s => s.Group).ToListAsync();
        var order = PolicySettings.Definitions.Select(d => d.Key).ToList();
        Settings = Settings.OrderBy(s => order.IndexOf(s.Key) < 0 ? 999 : order.IndexOf(s.Key)).ToList();
        Wages = await Db.MinimumWages.OrderBy(w => w.Id).ToListAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadMeAsync();
        var n = 0;
        foreach (var s in await Db.Settings.ToListAsync())
        {
            if (!Request.Form.ContainsKey("s_" + s.Key)) continue;
            var v = Request.Form["s_" + s.Key].ToString().Trim();
            if (v != s.Value) { s.Value = v; n++; }
        }
        await Db.SaveChangesAsync();
        Flash = $"規程・制度値を保存しました（変更 {n} 件）。変更は以後のチェック・計算から反映されます。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostWageAsync(string prefecture, int amount, string from)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(prefecture) || amount <= 0 || !DateOnly.TryParse(from, CultureInfo.InvariantCulture, out var d)) { FlashError = "都道府県・金額・発効日を入力してください。"; return RedirectToPage(); }
        var w = await Db.MinimumWages.FirstOrDefaultAsync(x => x.Prefecture == prefecture && x.EffectiveFrom == d);
        if (w is null) Db.MinimumWages.Add(new MinimumWage { Prefecture = prefecture.Trim(), Amount = amount, EffectiveFrom = d, Source = $"人事が手入力（{Db.Now:yyyy-MM-dd}）" });
        else w.Amount = amount;
        await Db.SaveChangesAsync();
        Flash = $"{prefecture} の最低賃金（{d:yyyy/MM/dd} 発効）を登録しました。";
        return RedirectToPage();
    }
}

/// <summary>アカウント・部署・拠点の管理。</summary>
public class AccountsModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public AccountRole? Role { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<Account> Accounts { get; set; } = [];
    public List<Department> Departments { get; set; } = [];
    public List<Location> Locations { get; set; } = [];
    [TempData] public string? IssuedPassword { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var q = Db.Accounts.Include(a => a.Department).AsQueryable();
        if (Role is not null) q = q.Where(a => a.Role == Role);
        else q = q.Where(a => a.Role != AccountRole.Applicant);
        if (!string.IsNullOrWhiteSpace(Q)) q = q.Where(a => a.DisplayName.Contains(Q) || a.LoginId.Contains(Q));
        Accounts = await q.OrderBy(a => a.Role).ThenBy(a => a.DepartmentId).ThenBy(a => a.LoginId).Take(300).ToListAsync();
        Departments = await Db.Departments.Include(d => d.Location).OrderBy(d => d.SortOrder).ToListAsync();
        Locations = await Db.Locations.OrderBy(l => l.SortOrder).ToListAsync();
    }

    public async Task<IActionResult> OnPostSaveAsync(int? id, string loginId, string displayName, string email, AccountRole role, int? departmentId, bool approver, bool active)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(loginId) || string.IsNullOrWhiteSpace(displayName)) { FlashError = "ログイン ID と氏名を入力してください。"; return RedirectToPage(); }
        if (await Db.Accounts.AnyAsync(a => a.LoginId == loginId.Trim() && a.Id != id)) { FlashError = "同じログイン ID のアカウントがあります。"; return RedirectToPage(); }
        if (role == AccountRole.Dept && departmentId is null) { FlashError = "受入部署のアカウントには部署を選んでください。"; return RedirectToPage(); }
        if (id == Me.Id && (!active || role != AccountRole.HrAdmin)) { FlashError = "自分自身の管理者権限は外せません。"; return RedirectToPage(); }
        var a = id is null ? new Account { CreatedAt = Db.Now, MustChangePassword = true } : await Db.Accounts.FirstAsync(x => x.Id == id);
        a.LoginId = loginId.Trim();
        a.DisplayName = displayName.Trim();
        a.Email = email?.Trim() ?? "";
        a.Role = role;
        a.DepartmentId = departmentId;
        a.IsDeptApprover = role == AccountRole.Dept && approver;
        a.IsActive = active;
        if (id is null)
        {
            var pw = "Tmp" + Passwords.NewToken()[..10] + "9";
            a.PasswordHash = Passwords.Hash(pw);
            Db.Accounts.Add(a);
            IssuedPassword = $"{a.LoginId} の初期パスワード: {pw}（初回ログイン時に変更を求めます）";
        }
        await Db.SaveChangesAsync();
        Flash = id is null ? "アカウントを作成しました。" : "アカウントを更新しました。";
        return RedirectToPage(new { role = Role });
    }

    public async Task<IActionResult> OnPostUnlinkEntraAsync(int id)
    {
        await LoadMeAsync();
        await EntraSignIn.UnlinkAsync(Db, id);
        Flash = "Entra ID との紐付けを解除しました。次回のサインインで、登録済みのメールアドレスにより紐付け直します。";
        return RedirectToPage(new { role = Role });
    }

    public async Task<IActionResult> OnPostResetAsync(int id)
    {
        await LoadMeAsync();
        var a = await Db.Accounts.FirstAsync(x => x.Id == id);
        var pw = "Tmp" + Passwords.NewToken()[..10] + "9";
        a.PasswordHash = Passwords.Hash(pw);
        a.MustChangePassword = true;
        a.LockedUntil = null;
        a.FailedLoginCount = 0;
        await Db.SaveChangesAsync();
        IssuedPassword = $"{a.LoginId} の仮パスワード: {pw}（初回ログイン時に変更を求めます）";
        return RedirectToPage(new { role = Role });
    }

    public async Task<IActionResult> OnPostDeptAsync(int? id, string code, string name, int? locationId, bool accepting, bool active)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) { FlashError = "部署コードと名称を入力してください。"; return RedirectToPage(); }
        var d = id is null ? new Department() : await Db.Departments.FirstAsync(x => x.Id == id);
        if (await Db.Departments.AnyAsync(x => x.Code == code.Trim() && x.Id != d.Id)) { FlashError = "同じ部署コードがあります。"; return RedirectToPage(); }
        d.Code = code.Trim(); d.Name = name.Trim(); d.LocationId = locationId; d.IsAccepting = accepting; d.IsActive = active;
        if (id is null) { d.SortOrder = await Db.Departments.MaxAsync(x => (int?)x.SortOrder) + 1 ?? 1; Db.Departments.Add(d); }
        await Db.SaveChangesAsync();
        Flash = "部署を保存しました。";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLocationAsync(int? id, string code, string name, string? prefecture, string country, bool overseas)
    {
        await LoadMeAsync();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) { FlashError = "拠点コードと名称を入力してください。"; return RedirectToPage(); }
        var l = id is null ? new Location() : await Db.Locations.FirstAsync(x => x.Id == id);
        l.Code = code.Trim(); l.Name = name.Trim(); l.IsOverseas = overseas; l.Prefecture = overseas ? null : prefecture?.Trim(); l.Country = overseas ? (country ?? "").Trim().ToUpperInvariant() : "JP";
        if (id is null) { l.SortOrder = await Db.Locations.MaxAsync(x => (int?)x.SortOrder) + 1 ?? 1; Db.Locations.Add(l); }
        await Db.SaveChangesAsync();
        Flash = "拠点を保存しました。";
        return RedirectToPage();
    }
}

/// <summary>変更履歴（監査ログ）と改ざん検知。</summary>
public class AuditModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string? Action2 { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<AuditLog> Logs { get; set; } = [];
    public string? VerifyResult { get; set; }
    public long Total { get; set; }

    public async Task OnGetAsync()
    {
        await LoadMeAsync();
        var q = Db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(Action2)) q = q.Where(l => l.Action == Action2);
        if (!string.IsNullOrWhiteSpace(Q)) q = q.Where(l => l.ActorName.Contains(Q) || l.Entity.Contains(Q) || l.Changes.Contains(Q));
        Total = await Db.AuditLogs.LongCountAsync();
        Logs = await q.OrderByDescending(l => l.Id).Take(300).ToListAsync();
    }

    /// <summary>ハッシュ連鎖を先頭から検証する。</summary>
    public async Task<IActionResult> OnPostVerifyAsync()
    {
        await OnGetAsync();
        var prev = "";
        long n = 0;
        await foreach (var l in Db.AuditLogs.AsNoTracking().OrderBy(l => l.Id).AsAsyncEnumerable())
        {
            n++;
            if (l.PrevHash != prev || AppDbContext.ComputeHash(l) != l.Hash)
            {
                VerifyResult = $"⚠ #{l.Id}（{l.At:yyyy/MM/dd HH:mm:ss}）で連鎖が一致しません。この行以降が改ざん・削除された可能性があります。";
                return Page();
            }
            prev = l.Hash;
        }
        VerifyResult = $"✓ {n:#,0} 件すべてのハッシュ連鎖が一致しました（改ざんは検出されませんでした）。";
        return Page();
    }
}
