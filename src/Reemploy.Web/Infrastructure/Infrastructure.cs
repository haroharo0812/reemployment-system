using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Web.Infrastructure;

public static class Roles
{
    public const string Hr = "HrPolicy";
    public const string HrAdmin = "HrAdminPolicy";
    public const string Dept = "DeptPolicy";
    public const string Applicant = "ApplicantPolicy";
}

/// <summary>監査ログ用の操作者（ログイン中のアカウント）。</summary>
public sealed class HttpActorContext(IHttpContextAccessor http) : IActorContext
{
    public int? ActorId => int.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string ActorName => http.HttpContext?.User.Identity?.Name ?? "（未ログイン）";
    public string Ip => http.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "";
}

/// <summary>ログイン中のアカウント（要求ごとに 1 回だけ読む）。</summary>
public sealed class CurrentUser(AppDbContext db, IHttpContextAccessor http)
{
    private Account? _account;

    public int? Id => int.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<Account?> GetAsync()
    {
        if (_account is not null || Id is null) return _account;
        _account = await db.Accounts.Include(a => a.Department).Include(a => a.Employee).FirstOrDefaultAsync(a => a.Id == Id);
        return _account;
    }

    public static string Stamp(Account a) => Passwords.Sha256($"{a.PasswordHash}|{a.Role}|{a.IsActive}|{a.DepartmentId}|{a.IsDeptApprover}")[..16];

    public static ClaimsPrincipal Principal(Account a)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, a.Id.ToString()),
            new(ClaimTypes.Name, a.DisplayName),
            new(ClaimTypes.Role, a.Role.ToString()),
            new("stamp", Stamp(a)),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>アカウントが無効化された・役割やパスワードが変わった場合はログアウトさせる。</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        if (!int.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) { ctx.RejectPrincipal(); return; }
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (a is null || !a.IsActive || Stamp(a) != ctx.Principal!.FindFirstValue("stamp"))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>全ページ共通の基底クラス。業務エラーをメッセージとして表示し、画面を作り直す。</summary>
public abstract class AppPageModel : PageModel
{
    private AppDbContext? _db;
    private CurrentUser? _user;
    protected AppDbContext Db => _db ??= HttpContext.RequestServices.GetRequiredService<AppDbContext>();
    protected CurrentUser Current => _user ??= HttpContext.RequestServices.GetRequiredService<CurrentUser>();

    public Account Me { get; private set; } = null!;

    [TempData] public string? Flash { get; set; }
    [TempData] public string? FlashError { get; set; }

    protected async Task<Account> LoadMeAsync()
    {
        Me = await Current.GetAsync() ?? throw new InvalidOperationException("ログインしていません。");
        return Me;
    }

    /// <summary>業務処理を実行し、WorkflowException は画面上のエラーとして返す。</summary>
    protected async Task<IActionResult> Run(Func<Task> action, string success, Func<IActionResult>? onSuccess = null)
    {
        try
        {
            await action();
            if (!string.IsNullOrEmpty(success)) Flash = success;
            return onSuccess?.Invoke() ?? RedirectToPage(null, new { id = RouteData.Values["id"] ?? Request.Query["id"].ToString() });
        }
        catch (WorkflowException ex)
        {
            FlashError = ex.Message;
            return onSuccess?.Invoke() ?? RedirectToPage(null, new { id = RouteData.Values["id"] ?? Request.Query["id"].ToString() });
        }
        catch (DbUpdateConcurrencyException)
        {
            FlashError = "他の人が同時に更新しました。画面を開き直してから、もう一度操作してください。";
            return RedirectToPage(null, new { id = RouteData.Values["id"] ?? Request.Query["id"].ToString() });
        }
    }

    protected string ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
}

/// <summary>セキュリティ関連の HTTP ヘッダー。インラインスクリプトは使わない前提で CSP を厳しめにする。</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
        if (ctx.Request.Path.StartsWithSegments("/Chat") || ctx.Request.Path.StartsWithSegments("/Hr") || ctx.Request.Path.StartsWithSegments("/My"))
            h["Cache-Control"] = "no-store";
        return next(ctx);
    }
}

/// <summary>メール・Webhook の送信と、期限催促の自動実行。</summary>
public sealed class AutomationWorker(IServiceProvider sp, IConfiguration cfg, ILogger<AutomationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!cfg.GetValue("Automation:Enabled", true)) return;
        var interval = TimeSpan.FromMinutes(Math.Max(1, cfg.GetValue("Automation:ReminderIntervalMinutes", 60)));
        var lastRun = DateTime.MinValue;
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var dispatcher = new Dispatcher(db, scope.ServiceProvider.GetRequiredService<IMailTransport>(),
                    scope.ServiceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("webhook"));
                if (DateTime.UtcNow - lastRun >= interval)
                {
                    var r = await new AutomationRunner(db).RunAsync(ct);
                    lastRun = DateTime.UtcNow;
                    if (r.Reminders + r.Escalations > 0) log.LogInformation("自動催促: 催促 {R} 件・エスカレーション {E} 件", r.Reminders, r.Escalations);
                }
                await dispatcher.SendMailsAsync(ct);
                await dispatcher.SendWebhooksAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "自動処理でエラー");
            }
            await Task.Delay(TimeSpan.FromSeconds(cfg.GetValue("Automation:DispatchSeconds", 20)), ct);
        }
    }
}

public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration cfg)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await EnsureAttachedAsync(db.Database.GetConnectionString()!, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer"));
        await db.Database.MigrateAsync();
        await Seeder.SeedMastersAsync(db);
        if (cfg.GetValue("Demo:Seed", true))
        {
            await Seeder.SeedDemoAsync(db);
            await Seeder.SeedMatchingDemoAsync(db);
        }
    }

    /// <summary>
    /// LocalDB のインスタンスが作り直されると、データファイル（.mdf/.ldf）は残ったままデータベースの登録だけが消える。
    /// その状態で新規作成しようとすると「ファイルが既にある」で起動に失敗するため、残っているファイルを再登録（アタッチ）する。
    /// </summary>
    public static async Task EnsureAttachedAsync(string connectionString, ILogger log)
    {
        var csb = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
        var name = csb.InitialCatalog;
        if (string.IsNullOrEmpty(name)) return;
        csb.InitialCatalog = "master";
        await using var con = new Microsoft.Data.SqlClient.SqlConnection(csb.ConnectionString);
        await con.OpenAsync();
        await using (var exists = new Microsoft.Data.SqlClient.SqlCommand("SELECT DB_ID(@n)", con))
        {
            exists.Parameters.AddWithValue("@n", name);
            if (await exists.ExecuteScalarAsync() is not (null or DBNull)) return;   // 登録済み
        }
        string dir;
        await using (var path = new Microsoft.Data.SqlClient.SqlCommand("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400))", con))
            dir = (await path.ExecuteScalarAsync()) as string ?? "";
        var mdf = Path.Combine(dir, name + ".mdf");
        var ldf = Path.Combine(dir, name + "_log.ldf");
        if (!File.Exists(mdf)) return;   // ファイルも無ければ通常どおり新規作成させる
        string Q(string v) => v.Replace("'", "''");
        var sql = File.Exists(ldf)
            ? $"CREATE DATABASE [{name.Replace("]", "]]")}] ON (FILENAME = N'{Q(mdf)}'), (FILENAME = N'{Q(ldf)}') FOR ATTACH"
            : $"CREATE DATABASE [{name.Replace("]", "]]")}] ON (FILENAME = N'{Q(mdf)}') FOR ATTACH_REBUILD_LOG";
        await using var attach = new Microsoft.Data.SqlClient.SqlCommand(sql, con);
        await attach.ExecuteNonQueryAsync();
        log.LogWarning("データベース {Name} の登録が消えていたため、既存のファイル {Mdf} を再登録しました。", name, mdf);
    }
}
