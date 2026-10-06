using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Web.Infrastructure;

/// <summary>
/// 外部システム連携用の REST API（/api/v1）。ヘッダー X-Api-Key で認証する（キーはハッシュで保存）。
/// 要配慮個人情報・チャット本文は返さない。
/// </summary>
public static class IntegrationApi
{
    public static void MapIntegrationApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireRateLimiting("api").AddEndpointFilter(async (ctx, next) =>
        {
            var key = ctx.HttpContext.Request.Headers["X-Api-Key"].ToString();
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (key.Length < 20) return Results.Json(new { error = "API キーが必要です（X-Api-Key ヘッダー）。" }, statusCode: 401);
            var prefix = key[..8];
            var k = await db.ApiKeys.FirstOrDefaultAsync(x => x.Prefix == prefix && x.IsActive);
            if (k is null || k.KeyHash != Passwords.Sha256(key)) return Results.Json(new { error = "API キーが無効です。" }, statusCode: 401);
            k.LastUsedAt = db.Now;
            await db.SaveChangesAsync();
            return await next(ctx);
        });

        // 申請の一覧（状態・更新日時で絞り込み）
        api.MapGet("/applications", async (AppDbContext db, string? status, string? updatedSince) =>
        {
            var q = db.Applications.AsNoTracking().Include(a => a.Employee).Where(a => a.Status != AppStatus.Draft);
            if (!string.IsNullOrEmpty(status) && Enum.TryParse<AppStatus>(status, true, out var s)) q = q.Where(a => a.Status == s);
            if (DateTime.TryParse(updatedSince, CultureInfo.InvariantCulture, DateTimeStyles.None, out var since)) q = q.Where(a => a.UpdatedAt >= since);
            var apps = await q.OrderBy(a => a.Id).Take(500).ToListAsync();
            var wf = new Workflow(db);
            var list = new List<object>();
            foreach (var a in apps) list.Add(await wf.PayloadAsync(a));
            return Results.Json(new { count = list.Count, items = list }, Json.Options);
        });

        api.MapGet("/applications/{no}", async (AppDbContext db, string no) =>
        {
            var a = await db.Applications.AsNoTracking().Include(x => x.Employee).FirstOrDefaultAsync(x => x.ApplicationNo == no);
            if (a is null) return Results.NotFound(new { error = "該当する申請がありません。" });
            var history = await db.StatusHistories.AsNoTracking().Where(h => h.ApplicationId == a.Id).OrderBy(h => h.Id)
                .Select(h => new { from = h.FromStatus.ToString(), to = h.ToStatus.ToString(), at = h.At }).ToListAsync();
            return Results.Json(new { application = await new Workflow(db).PayloadAsync(a), history }, Json.Options);
        });

        // 締結済み契約（給与・勤怠システムへの連携用）
        api.MapGet("/contracts", async (AppDbContext db, string? startFrom) =>
        {
            var q = db.Applications.AsNoTracking().Include(a => a.Employee).Where(a => a.Status == AppStatus.Contracted);
            if (DateOnly.TryParse(startFrom, CultureInfo.InvariantCulture, out var from)) q = q.Where(a => a.PlannedStartDate >= from);
            var wf = new Workflow(db);
            var list = new List<object>();
            foreach (var a in await q.OrderBy(a => a.PlannedStartDate).ToListAsync()) list.Add(await wf.PayloadAsync(a));
            return Results.Json(new { count = list.Count, items = list }, Json.Options);
        });

        // 人事システムからの社員マスタ更新（JSON 配列。CSV と同じ列名を英字で受け取る）
        api.MapPost("/employees", async (AppDbContext db, List<EmployeeDto> rows) =>
        {
            var header = string.Join(",", IntegrationService.EmployeeColumns);
            var lines = rows.Select(r => string.Join(",", new[] { r.EmployeeNo, r.Name, r.Kana, r.BirthDate, r.HireDate, r.DepartmentCode, r.LocationCode, r.Email, r.JobGrade, r.JobTitle, r.MonthlySalary?.ToString(CultureInfo.InvariantCulture) }.Select(Csv.Escape)));
            var bytes = System.Text.Encoding.UTF8.GetBytes(header + "\n" + string.Join("\n", lines));
            var result = await new IntegrationService(db).ImportEmployeesAsync(bytes, 180, null);
            return Results.Json(new { inserted = result.Inserted, updated = result.Updated, accountsCreated = result.AccountsCreated, errors = result.Errors }, Json.Options);
        });
    }

    public sealed record EmployeeDto(string EmployeeNo, string Name, string? Kana, string BirthDate, string HireDate, string? DepartmentCode,
        string? LocationCode, string? Email, string? JobGrade, string? JobTitle, decimal? MonthlySalary);
}
