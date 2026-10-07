using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;

namespace Reemploy.Tests;

/// <summary>テスト用 DB（専用インスタンス (localdb)\Reemploy の ReemployDb_Test）を作り直し、マスタとデモデータを入れる。</summary>
public sealed class DbFixture : IAsyncLifetime
{
    public const string ConnectionString = @"Server=(localdb)\Reemploy;Database=ReemployDb_Test;Trusted_Connection=True;TrustServerCertificate=True";

    public AppDbContext NewContext(IActorContext? actor = null)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options, actor);

    public async Task InitializeAsync()
    {
        await Reemploy.Web.Infrastructure.DbInitializer.EnsureAttachedAsync(ConnectionString, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        await Seeder.SeedMastersAsync(db);
        await Seeder.SeedDemoAsync(db);
        await Seeder.SeedMatchingDemoAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task<Account> AccountAsync(AppDbContext db, string loginId)
        => await db.Accounts.Include(a => a.Employee).FirstAsync(a => a.LoginId == loginId);

    public async Task<ReemployApplication> AppOfAsync(AppDbContext db, string employeeNo)
        => await db.Applications.Include(a => a.Employee).FirstAsync(a => a.Employee!.EmployeeNo == employeeNo);
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<DbFixture>;

public sealed class TestActor(int? id, string name) : IActorContext
{
    public int? ActorId => id;
    public string ActorName => name;
    public string Ip => "127.0.0.1";
}
