using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Data;

/// <summary>操作者の情報。Web では要求ごと、バッチ処理では「システム」を入れる。</summary>
public interface IActorContext
{
    int? ActorId { get; }
    string ActorName { get; }
    string Ip { get; }
}

public sealed class SystemActor : IActorContext
{
    public static readonly SystemActor Instance = new();
    public int? ActorId => null;
    public string ActorName => "システム";
    public string Ip => "";
}

public class AppDbContext(DbContextOptions<AppDbContext> options, IActorContext? actor = null, TimeProvider? clock = null)
    : DbContext(options)
{
    private readonly IActorContext _actor = actor ?? SystemActor.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>監査ログのハッシュ連鎖を 1 プロセス内で直列化する（複数台構成では DB のアプリケーションロックに置き換える）。</summary>
    private static readonly SemaphoreSlim AuditLock = new(1, 1);

    /// <summary>自動で変更履歴を残さない（量が多い・記録自体である）エンティティ。</summary>
    private static readonly HashSet<Type> NotAudited =
    [
        typeof(AuditLog), typeof(Notification), typeof(MailLog), typeof(WebhookDelivery),
        typeof(Counter), typeof(ChatParticipant), typeof(ChatMessage), typeof(IntegrationRun),
    ];

    /// <summary>変更履歴に値を残さない列（パスワード・トークン・添付本体など）。</summary>
    private static readonly HashSet<string> SecretColumns =
        ["PasswordHash", "InviteTokenHash", "KeyHash", "Secret", "AttachmentData", "Html", "BlocksJson", "RowVersion"];

    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AcceptancePost> Posts => Set<AcceptancePost>();
    public DbSet<ReemployApplication> Applications => Set<ReemployApplication>();
    public DbSet<FieldDefinition> Fields => Set<FieldDefinition>();
    public DbSet<FieldAccountSetting> FieldAccountSettings => Set<FieldAccountSetting>();
    public DbSet<GenericPage> GenericPages => Set<GenericPage>();
    public DbSet<PageAccountSetting> PageAccountSettings => Set<PageAccountSetting>();
    public DbSet<FieldValue> FieldValues => Set<FieldValue>();
    public DbSet<DeptReview> DeptReviews => Set<DeptReview>();
    public DbSet<ConditionSet> Conditions => Set<ConditionSet>();
    public DbSet<WageItem> WageItems => Set<WageItem>();
    public DbSet<ExplanationRecord> Explanations => Set<ExplanationRecord>();
    public DbSet<ComplianceCheck> ComplianceChecks => Set<ComplianceCheck>();
    public DbSet<Memorandum> Memoranda => Set<Memorandum>();
    public DbSet<MemorandumClause> MemorandumClauses => Set<MemorandumClause>();
    public DbSet<IssuedDocument> Documents => Set<IssuedDocument>();
    public DbSet<Renegotiation> Renegotiations => Set<Renegotiation>();
    public DbSet<ConsiderationRequest> ConsiderationRequests => Set<ConsiderationRequest>();
    public DbSet<DeptInterest> DeptInterests => Set<DeptInterest>();
    public DbSet<Deadline> Deadlines => Set<Deadline>();
    public DbSet<DeadlineRule> DeadlineRules => Set<DeadlineRule>();
    public DbSet<CompanyHoliday> Holidays => Set<CompanyHoliday>();
    public DbSet<StatusHistory> StatusHistories => Set<StatusHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ChatThread> ChatThreads => Set<ChatThread>();
    public DbSet<ChatParticipant> ChatParticipants => Set<ChatParticipant>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<MailTemplate> MailTemplates => Set<MailTemplate>();
    public DbSet<MailLog> MailLogs => Set<MailLog>();
    public DbSet<AutomationRule> AutomationRules => Set<AutomationRule>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<IntegrationRun> IntegrationRuns => Set<IntegrationRun>();
    public DbSet<MinimumWage> MinimumWages => Set<MinimumWage>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Counter> Counters => Set<Counter>();

    public IActorContext Actor => _actor;
    public DateTime Now => Jst.Now(_clock);
    public DateOnly Today => DateOnly.FromDateTime(Now);

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // 金額は円単位だが、時給換算の途中値を持つため小数 2 桁で保持する
        c.Properties<decimal>().HavePrecision(14, 2);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Location>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Department>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Department>().HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<Employee>().HasIndex(x => x.EmployeeNo).IsUnique();
        b.Entity<Account>().HasIndex(x => x.LoginId).IsUnique();
        b.Entity<Account>().HasIndex(x => x.EntraObjectId).IsUnique().HasFilter("[EntraObjectId] IS NOT NULL");

        b.Entity<ReemployApplication>(e =>
        {
            e.ToTable("Applications");
            e.HasIndex(x => x.ApplicationNo).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.ApplicantAccount).WithMany().HasForeignKey(x => x.ApplicantAccountId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.HrOwner).WithMany().HasForeignKey(x => x.HrOwnerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.FirstPost).WithMany().HasForeignKey(x => x.FirstPostId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.SecondPost).WithMany().HasForeignKey(x => x.SecondPostId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.AssignedDepartment).WithMany().HasForeignKey(x => x.AssignedDepartmentId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<FieldDefinition>().HasIndex(x => x.Key).IsUnique();
        b.Entity<FieldDefinition>().HasOne(x => x.GenericPage).WithMany(p => p.Fields).HasForeignKey(x => x.GenericPageId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<FieldAccountSetting>().HasIndex(x => new { x.FieldDefinitionId, x.AccountId }).IsUnique();
        b.Entity<PageAccountSetting>().HasIndex(x => new { x.GenericPageId, x.AccountId }).IsUnique();
        b.Entity<GenericPage>().HasIndex(x => x.Code).IsUnique();
        b.Entity<FieldValue>().HasIndex(x => new { x.ApplicationId, x.FieldDefinitionId }).IsUnique();
        b.Entity<FieldValue>().HasOne(x => x.FieldDefinition).WithMany().HasForeignKey(x => x.FieldDefinitionId).OnDelete(DeleteBehavior.NoAction);

        b.Entity<DeptReview>().HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<DeptReview>().HasOne(x => x.Approver).WithMany().HasForeignKey(x => x.ApproverId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<DeptReview>().HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.NoAction);

        b.Entity<ConditionSet>().HasIndex(x => new { x.ApplicationId, x.Version }).IsUnique();
        b.Entity<ConditionSet>().HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ConditionSet>().HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ExplanationRecord>().HasOne(x => x.RecordedBy).WithMany().HasForeignKey(x => x.RecordedById).OnDelete(DeleteBehavior.NoAction);

        b.Entity<ComplianceCheck>().HasIndex(x => new { x.ApplicationId, x.Round });
        b.Entity<Memorandum>().HasOne(x => x.ConditionSet).WithMany().HasForeignKey(x => x.ConditionSetId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<IssuedDocument>().HasIndex(x => x.DocNo).IsUnique();
        b.Entity<Renegotiation>().HasOne(x => x.RequestedBy).WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ConsiderationRequest>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.DepartmentId });
            e.HasOne(x => x.Application).WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.RequestedBy).WithMany().HasForeignKey(x => x.RequestedById).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.RespondedBy).WithMany().HasForeignKey(x => x.RespondedById).OnDelete(DeleteBehavior.NoAction);
        });
        b.Entity<DeptInterest>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.DepartmentId });
            e.HasOne(x => x.Application).WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Post).WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        });
        b.Entity<Deadline>().HasIndex(x => new { x.ApplicationId, x.Stage }).IsUnique();
        b.Entity<CompanyHoliday>().HasIndex(x => x.Date).IsUnique();
        b.Entity<StatusHistory>().HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<AuditLog>().HasIndex(x => x.ApplicationId);
        b.Entity<AuditLog>().HasIndex(x => x.At);

        b.Entity<ChatParticipant>().HasIndex(x => new { x.ThreadId, x.AccountId }).IsUnique();
        b.Entity<ChatParticipant>().HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChatMessage>().HasIndex(x => x.ThreadId);
        b.Entity<ChatMessage>().HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ChatThread>().HasOne(x => x.Application).WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.NoAction);

        b.Entity<Notification>().HasIndex(x => new { x.AccountId, x.ReadAt });
        b.Entity<MailTemplate>().HasIndex(x => x.Code).IsUnique();
        b.Entity<MinimumWage>().HasIndex(x => new { x.Prefecture, x.EffectiveFrom }).IsUnique();
        b.Entity<ApiKey>().HasIndex(x => x.Prefix).IsUnique();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ChangeTracker.DetectChanges();
        var pending = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                        && !NotAudited.Contains(e.Entity.GetType()))
            .Select(e => new PendingAudit(e, e.State, Snapshot(e)))
            .ToList();
        var explicitLogs = ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();

        if (pending.Count == 0 && explicitLogs.Count == 0)
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);

        var ownTx = Database.CurrentTransaction is null && Database.IsRelational()
            ? await Database.BeginTransactionAsync(ct) : null;
        await AuditLock.WaitAsync(ct);
        try
        {
            // 明示的に追加された監査ログは先に保存せず、エンティティ変更のログとまとめて連鎖させる
            foreach (var l in explicitLogs) Entry(l).State = EntityState.Detached;
            var n = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);

            var logs = new List<AuditLog>(explicitLogs);
            var now = Now;
            foreach (var p in pending)
            {
                var entity = p.Entry.Entity;
                logs.Add(new AuditLog
                {
                    At = now,
                    ActorId = _actor.ActorId,
                    ActorName = _actor.ActorName,
                    Ip = _actor.Ip,
                    Action = p.State switch { EntityState.Added => "CREATE", EntityState.Deleted => "DELETE", _ => "UPDATE" },
                    Entity = entity.GetType().Name,
                    EntityKey = string.Join(",", p.Entry.Metadata.FindPrimaryKey()!.Properties.Select(k => p.Entry.Property(k.Name).CurrentValue)),
                    ApplicationId = ApplicationIdOf(p.Entry),
                    Changes = p.Changes,
                });
            }
            if (logs.Count > 0)
            {
                var prev = await AuditLogs.AsNoTracking().OrderByDescending(x => x.Id).Select(x => x.Hash).FirstOrDefaultAsync(ct) ?? "";
                foreach (var l in logs)
                {
                    if (l.At == default) l.At = now;
                    if (l.ActorId is null && l.ActorName == "") { l.ActorId = _actor.ActorId; l.ActorName = _actor.ActorName; l.Ip = _actor.Ip; }
                    l.PrevHash = prev;
                    l.Hash = ComputeHash(l);
                    prev = l.Hash;
                    AuditLogs.Add(l);
                }
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
            }
            if (ownTx is not null) await ownTx.CommitAsync(ct);
            return n;
        }
        catch
        {
            if (ownTx is not null) await ownTx.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            AuditLock.Release();
            if (ownTx is not null) await ownTx.DisposeAsync();
        }
    }

    public static string ComputeHash(AuditLog l)
    {
        var s = string.Join("|", l.PrevHash, l.At.ToString("O"), l.ActorId, l.ActorName, l.Action, l.Entity, l.EntityKey, l.ApplicationId, l.Changes);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    }

    private sealed record PendingAudit(EntityEntry Entry, EntityState State, string Changes);

    private static string Snapshot(EntityEntry e)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var p in e.Properties)
        {
            if (SecretColumns.Contains(p.Metadata.Name)) { if (e.State != EntityState.Added && p.IsModified) dict[p.Metadata.Name] = "（変更あり・値は記録しない）"; continue; }
            switch (e.State)
            {
                case EntityState.Added:
                    if (p.CurrentValue is not null && !p.Metadata.IsPrimaryKey()) dict[p.Metadata.Name] = p.CurrentValue;
                    break;
                case EntityState.Deleted:
                    dict[p.Metadata.Name] = p.OriginalValue;
                    break;
                default:
                    if (p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
                        dict[p.Metadata.Name] = new { 旧 = p.OriginalValue, 新 = p.CurrentValue };
                    else if (p.Metadata.IsForeignKey())
                        dict[p.Metadata.Name] = p.CurrentValue;   // どの親に属する行かを分かるようにする
                    break;
            }
        }
        return JsonSerializer.Serialize(dict, Json.Options);
    }

    private static int? ApplicationIdOf(EntityEntry e)
    {
        if (e.Entity is ReemployApplication a) return a.Id;
        var p = e.Metadata.FindProperty("ApplicationId");
        return p is null ? null : e.Property("ApplicationId").CurrentValue as int?;
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
        WriteIndented = false,
    };
}

/// <summary>日本時間。サーバーの地域設定に依存しないように明示的に変換する。</summary>
public static class Jst
{
    private static readonly TimeZoneInfo Zone = FindZone();

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Tokyo Standard Time", "Asia/Tokyo" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        return TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");
    }

    public static DateTime Now(TimeProvider clock) => TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone).DateTime;
}
