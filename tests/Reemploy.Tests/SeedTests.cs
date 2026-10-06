using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Tests;

[Collection("db")]
public class SeedTests(DbFixture fx)
{
    [Fact]
    public async Task デモデータで各状態の申請ができる()
    {
        await using var db = fx.NewContext();
        var statuses = await db.Applications.Select(a => a.Status).ToListAsync();
        Assert.Contains(AppStatus.Contracted, statuses);
        Assert.Contains(AppStatus.DocsIssued, statuses);
        Assert.Contains(AppStatus.MemoConfirming, statuses);
        Assert.Contains(AppStatus.MemoDisputed, statuses);
        Assert.Contains(AppStatus.HrCheck, statuses);
        Assert.Contains(AppStatus.DeptApproval, statuses);
        Assert.Contains(AppStatus.DeptReview, statuses);
        Assert.Contains(AppStatus.Renegotiating, statuses);
        Assert.Contains(AppStatus.Withdrawn, statuses);
        Assert.Contains(AppStatus.MemoPreparing, statuses);
        Assert.Contains(AppStatus.Draft, statuses);
    }

    [Fact]
    public async Task 再交渉した申請は第2版で再締結され旧版と旧書類が残る()
    {
        await using var db = fx.NewContext();
        var app = await fx.AppOfAsync(db, "10021284");
        Assert.Equal(AppStatus.Contracted, app.Status);
        var conds = await db.Conditions.Where(c => c.ApplicationId == app.Id).OrderBy(c => c.Version).ToListAsync();
        Assert.Equal(2, conds.Count);
        Assert.Equal(ConditionStatus.Superseded, conds[0].Status);
        Assert.Equal(ConditionStatus.Agreed, conds[1].Status);
        Assert.Equal(4, conds[1].DaysPerWeek);
        var docs = await db.Documents.Where(d => d.ApplicationId == app.Id).ToListAsync();
        Assert.Contains(docs, d => d.DocType == DocType.ChangeAgreement && d.Status == DocStatus.Issued);
        Assert.Contains(docs, d => d.Status == DocStatus.Superseded);
        var reneg = await db.Renegotiations.SingleAsync(r => r.ApplicationId == app.Id);
        Assert.Equal(RenegotiationStatus.Closed, reneg.Status);
        Assert.Equal(2, reneg.ToVersion);
    }

    [Fact]
    public async Task 最低賃金は47都道府県の2年度分が入る()
    {
        await using var db = fx.NewContext();
        Assert.Equal(94, await db.MinimumWages.CountAsync());
        var tokyo = await db.MinimumWages.Where(m => m.Prefecture == "東京").OrderBy(m => m.EffectiveFrom).Select(m => m.Amount).ToListAsync();
        Assert.Equal([1226, 1280], tokyo);
    }
}
