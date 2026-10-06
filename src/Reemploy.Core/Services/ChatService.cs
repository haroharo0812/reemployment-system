using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>
/// 申請ごとのチャット。スレッドの参加者（連絡担当者）以外には、人事管理者であっても本文を見せない。
/// 参加者でない人には、スレッドの存在自体も返さない（404 扱い）。
/// </summary>
public sealed class ChatService(AppDbContext db)
{
    public static readonly string[] AllowedExtensions = [".pdf", ".png", ".jpg", ".jpeg", ".xlsx", ".docx", ".txt", ".csv"];

    public Task<bool> IsParticipantAsync(int threadId, int accountId)
        => db.ChatParticipants.AnyAsync(p => p.ThreadId == threadId && p.AccountId == accountId);

    public async Task<ChatThread?> GetAsync(int threadId, int accountId)
        => await IsParticipantAsync(threadId, accountId)
            ? await db.ChatThreads.Include(t => t.Participants).ThenInclude(p => p.Account).FirstOrDefaultAsync(t => t.Id == threadId)
            : null;

    /// <summary>その人が参加しているスレッド（未読件数つき）。</summary>
    public async Task<List<(ChatThread Thread, int Unread, ChatMessage? Last)>> ThreadsForAsync(int accountId, int? applicationId = null)
    {
        var q = db.ChatThreads.Include(t => t.Application).ThenInclude(a => a!.Employee).Include(t => t.Participants).ThenInclude(p => p.Account)
            .Where(t => t.Participants.Any(p => p.AccountId == accountId));
        if (applicationId is not null) q = q.Where(t => t.ApplicationId == applicationId);
        var threads = await q.OrderByDescending(t => t.Id).ToListAsync();
        var result = new List<(ChatThread, int, ChatMessage?)>();
        foreach (var t in threads)
        {
            var me = t.Participants.First(p => p.AccountId == accountId);
            var unread = await db.ChatMessages.CountAsync(m => m.ThreadId == t.Id && m.Id > me.LastReadMessageId && m.SenderId != accountId);
            var last = await db.ChatMessages.Where(m => m.ThreadId == t.Id).OrderByDescending(m => m.Id).Select(m => new ChatMessage { Id = m.Id, Body = m.Body, SentAt = m.SentAt, SenderId = m.SenderId, AttachmentName = m.AttachmentName }).FirstOrDefaultAsync();
            result.Add((t, unread, last));
        }
        return result.OrderByDescending(x => x.Item3?.SentAt ?? x.Item1.CreatedAt).ToList();
    }

    public async Task<int> UnreadTotalAsync(int accountId)
        => await (from p in db.ChatParticipants
                  where p.AccountId == accountId
                  from m in db.ChatMessages
                  where m.ThreadId == p.ThreadId && m.Id > p.LastReadMessageId && m.SenderId != accountId
                  select m.Id).CountAsync();

    public async Task<List<ChatMessage>> MessagesAsync(int threadId, int accountId, int afterId = 0)
    {
        if (!await IsParticipantAsync(threadId, accountId)) throw new WorkflowException("このスレッドは閲覧できません。");
        return await db.ChatMessages.Include(m => m.Sender).Where(m => m.ThreadId == threadId && m.Id > afterId).OrderBy(m => m.Id)
            .Select(m => new ChatMessage { Id = m.Id, ThreadId = m.ThreadId, SenderId = m.SenderId, Sender = m.Sender, Body = m.Body, SentAt = m.SentAt, AttachmentName = m.AttachmentName, AttachmentType = m.AttachmentType })
            .ToListAsync();
    }

    public async Task MarkReadAsync(int threadId, int accountId)
    {
        var p = await db.ChatParticipants.FirstOrDefaultAsync(x => x.ThreadId == threadId && x.AccountId == accountId);
        if (p is null) return;
        var last = await db.ChatMessages.Where(m => m.ThreadId == threadId).MaxAsync(m => (int?)m.Id) ?? 0;
        if (last > p.LastReadMessageId) { p.LastReadMessageId = last; await db.SaveChangesAsync(); }
    }

    public async Task<ChatMessage> PostAsync(int threadId, Account sender, string body, string? fileName = null, string? contentType = null, byte[]? data = null)
    {
        var t = await GetAsync(threadId, sender.Id) ?? throw new WorkflowException("このスレッドには投稿できません。");
        if (t.IsClosed) throw new WorkflowException("このスレッドは終了しています。");
        body = (body ?? "").Trim();
        if (body.Length == 0 && data is null) throw new WorkflowException("メッセージを入力してください。");
        if (body.Length > 4000) throw new WorkflowException("メッセージは 4,000 文字以内で入力してください。");
        if (data is not null)
        {
            var p = await PolicySettings.LoadAsync(db);
            var max = Math.Max(1, p.Int("Chat.MaxAttachmentMB")) * 1024 * 1024;
            if (data.Length > max) throw new WorkflowException($"添付ファイルは {p.Int("Chat.MaxAttachmentMB")} MB 以内にしてください。");
            var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext)) throw new WorkflowException("添付できるのは PDF・画像・Excel・Word・テキストのファイルです。");
        }
        var m = new ChatMessage
        {
            ThreadId = threadId, SenderId = sender.Id, Body = body, SentAt = db.Now,
            AttachmentName = data is null ? null : Path.GetFileName(fileName), AttachmentType = data is null ? null : contentType, AttachmentData = data,
        };
        db.ChatMessages.Add(m);
        await db.SaveChangesAsync();
        // 自分の投稿は既読にする
        var me = t.Participants.First(p => p.AccountId == sender.Id);
        me.LastReadMessageId = m.Id;
        // 通知には本文を載せない（メール・通知一覧から内容が漏れないようにする）
        var app = await db.Applications.FirstAsync(a => a.Id == t.ApplicationId);
        foreach (var p in t.Participants.Where(p => p.AccountId != sender.Id))
            db.Notifications.Add(new Notification
            {
                AccountId = p.AccountId, Title = "新しいメッセージ", Body = $"「{t.Title}」に {sender.DisplayName} さんからメッセージがあります。",
                Link = $"/Chat/Thread/{t.Id}", CreatedAt = db.Now,
            });
        await db.SaveChangesAsync();
        return m;
    }

    public async Task<ChatMessage?> AttachmentAsync(int messageId, int accountId)
    {
        var m = await db.ChatMessages.FirstOrDefaultAsync(x => x.Id == messageId);
        if (m is null || m.AttachmentData is null || !await IsParticipantAsync(m.ThreadId, accountId)) return null;
        return m;
    }

    /// <summary>新しいスレッドを作る（人事のみ）。参加者は申請に関係する人（本人・受入部署・人事）に限る。</summary>
    public async Task<ChatThread> CreateAsync(int applicationId, Account creator, string title, IEnumerable<int> participantIds)
    {
        if (!Workflow.IsHr(creator)) throw new WorkflowException("スレッドを作成できるのは人事部です。");
        if (string.IsNullOrWhiteSpace(title)) throw new WorkflowException("スレッドの件名を入力してください。");
        var app = await db.Applications.FirstAsync(a => a.Id == applicationId);
        var allowed = await AllowedParticipantsAsync(app);
        var ids = participantIds.Append(creator.Id).Distinct().ToList();
        var invalid = ids.Where(id => allowed.All(a => a.Id != id)).ToList();
        if (invalid.Count > 0) throw new WorkflowException("この申請に関係しない人は参加者にできません。");
        if (ids.Count < 2) throw new WorkflowException("参加者を 1 人以上選んでください。");
        var t = new ChatThread { ApplicationId = applicationId, Title = title.Trim(), CreatedById = creator.Id, CreatedAt = db.Now };
        foreach (var id in ids) t.Participants.Add(new ChatParticipant { AccountId = id, AddedAt = db.Now });
        db.ChatThreads.Add(t);
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog
        {
            ApplicationId = applicationId, Action = "CHAT_CREATE", Entity = "ChatThread", EntityKey = t.Id.ToString(),
            Changes = System.Text.Json.JsonSerializer.Serialize(new { 件名 = t.Title, 参加者 = ids }, Json.Options),
        });
        await db.SaveChangesAsync();
        return t;
    }

    /// <summary>参加者の追加・除外（人事の参加者のみ）。除外された人は以後、過去の発言も含めて閲覧できない。</summary>
    public async Task SetParticipantAsync(int threadId, Account actor, int accountId, bool add)
    {
        if (!Workflow.IsHr(actor)) throw new WorkflowException("参加者を変更できるのは人事部です。");
        var t = await GetAsync(threadId, actor.Id) ?? throw new WorkflowException("このスレッドの参加者ではありません。");
        var app = await db.Applications.FirstAsync(a => a.Id == t.ApplicationId);
        if (add)
        {
            if ((await AllowedParticipantsAsync(app)).All(a => a.Id != accountId)) throw new WorkflowException("この申請に関係しない人は参加者にできません。");
            if (t.Participants.Any(p => p.AccountId == accountId)) return;
            t.Participants.Add(new ChatParticipant { AccountId = accountId, AddedAt = db.Now });
        }
        else
        {
            if (accountId == actor.Id) throw new WorkflowException("自分自身は除外できません。");
            var p = t.Participants.FirstOrDefault(x => x.AccountId == accountId);
            if (p is null) return;
            db.ChatParticipants.Remove(p);
        }
        db.AuditLogs.Add(new AuditLog
        {
            ApplicationId = app.Id, Action = add ? "CHAT_ADD" : "CHAT_REMOVE", Entity = "ChatThread", EntityKey = t.Id.ToString(),
            Changes = System.Text.Json.JsonSerializer.Serialize(new { 対象アカウント = accountId }, Json.Options),
        });
        await db.SaveChangesAsync();
    }

    /// <summary>参加者にできる人: 本人・現在の受入部署のメンバー・人事。</summary>
    public async Task<List<Account>> AllowedParticipantsAsync(ReemployApplication app)
        => await db.Accounts.Where(a => a.IsActive && (a.Id == app.ApplicantAccountId
                || (a.Role == AccountRole.Dept && a.DepartmentId == app.AssignedDepartmentId)
                || a.Role == AccountRole.Hr || a.Role == AccountRole.HrAdmin))
            .OrderBy(a => a.Role).ThenBy(a => a.DisplayName).ToListAsync();
}
