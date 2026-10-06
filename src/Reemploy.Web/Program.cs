using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// 日本語を &#x...; に変換しない
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IActorContext, HttpActorContext>();
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(cfg.GetConnectionString("Reemploy")));
builder.Services.AddScoped<CurrentUser>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/Denied";
        o.Cookie.Name = "reemploy.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromMinutes(cfg.GetValue("Security:SessionMinutes", 60));
        o.Events.OnValidatePrincipal = CurrentUser.ValidateAsync;   // 無効化・役割変更をすぐ反映する
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Roles.Hr, p => p.RequireRole("Hr", "HrAdmin"))
    .AddPolicy(Roles.HrAdmin, p => p.RequireRole("HrAdmin"))
    .AddPolicy(Roles.Dept, p => p.RequireRole("Dept"))
    .AddPolicy(Roles.Applicant, p => p.RequireRole("Applicant"));

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/Hr", Roles.Hr);
    o.Conventions.AuthorizeFolder("/Hr/Admin", Roles.HrAdmin);
    o.Conventions.AuthorizeFolder("/Dept", Roles.Dept);
    o.Conventions.AuthorizeFolder("/My", Roles.Applicant);
    o.Conventions.AuthorizeFolder("/Apply", Roles.Applicant);
    o.Conventions.AuthorizeFolder("/Chat");
    o.Conventions.AuthorizeFolder("/Documents");
    o.Conventions.AuthorizeFolder("/Notifications");
    o.Conventions.AuthorizePage("/Auth/ChangePassword");
    o.Conventions.AddPageRoute("/Chat/Thread", "/Chat");
});
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    // ログインの総当たり対策（送信だけを数える。画面の表示は制限しない）
    var loginLimit = cfg.GetValue("Security:LoginAttemptsPer5Minutes", 20);
    o.AddPolicy("login", ctx => HttpMethods.IsPost(ctx.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "-",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = loginLimit, Window = TimeSpan.FromMinutes(5) })
        : RateLimitPartition.GetNoLimiter("get"));
    o.AddPolicy("api", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Request.Headers["X-Api-Key"].ToString(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

// メール送信方式（Pickup = フォルダに .eml を出力／Smtp）
builder.Services.AddSingleton<IMailTransport>(sp =>
{
    var m = cfg.GetSection("Mail");
    return m["Mode"] == "Smtp"
        ? new SmtpTransport(m["Host"]!, m.GetValue("Port", 587), m.GetValue("EnableSsl", true), m["User"], m["Password"])
        : new PickupDirectoryTransport(Path.GetFullPath(m["PickupDirectory"] ?? "App_Data/mail", builder.Environment.ContentRootPath));
});
builder.Services.AddHttpClient("webhook");
builder.Services.AddHostedService<AutomationWorker>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // HTTPS で公開する場合だけ有効にする（社内 PC で http://localhost で動かすときは無効）
    if (cfg.GetValue("Security:HttpsRedirect", false))
    {
        app.UseHsts();
        app.UseHttpsRedirection();
    }
}
app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapIntegrationApi();

await DbInitializer.InitializeAsync(app.Services, cfg);
app.Run();

public partial class Program;
