using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Chat;

/// <summary>チャット（一覧＋スレッド）。参加していないスレッドは存在自体を返さない。</summary>
public class ThreadModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    public List<(ChatThread Thread, int Unread, ChatMessage? Last)> Threads { get; set; } = [];
    public ChatThread? Current2 { get; set; }
    public List<ChatMessage> Messages { get; set; } = [];
    public List<Account> Candidates { get; set; } = [];
    public string AppLink { get; set; } = "";

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadMeAsync();
        var chat = new ChatService(Db);
        Threads = await chat.ThreadsForAsync(Me.Id);
        if (Id is null)
        {
            if (Threads.Count > 0 && Request.Query["list"] != "1") Id = Threads[0].Thread.Id;
            else return Page();
        }
        Current2 = await chat.GetAsync(Id.Value, Me.Id);
        if (Current2 is null) return NotFound();
        Messages = await chat.MessagesAsync(Id.Value, Me.Id);
        await chat.MarkReadAsync(Id.Value, Me.Id);
        var app = await Db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == Current2.ApplicationId);
        AppLink = Me.Role switch { AccountRole.Dept => $"/Dept/Review/{app.Id}", AccountRole.Applicant => "/My", _ => $"/Hr/Application/{app.Id}" };
        if (Workflow.IsHr(Me)) Candidates = (await chat.AllowedParticipantsAsync(app)).Where(a => Current2.Participants.All(p => p.AccountId != a.Id)).ToList();
        return Page();
    }

    /// <summary>新着の取得（10 秒ごとのポーリング）。</summary>
    public async Task<IActionResult> OnGetMessagesAsync(int id, int after)
    {
        await LoadMeAsync();
        var chat = new ChatService(Db);
        if (!await chat.IsParticipantAsync(id, Me.Id)) return NotFound();
        var list = await chat.MessagesAsync(id, Me.Id, after);
        if (list.Count > 0) await chat.MarkReadAsync(id, Me.Id);
        return new JsonResult(list.Select(m => new
        {
            id = m.Id, senderId = m.SenderId, sender = m.Sender?.DisplayName, body = m.Body, sentAt = m.SentAt.ToString("M/d HH:mm"),
            attachment = m.AttachmentName, attachmentUrl = m.AttachmentName is null ? null : $"/Chat/Thread/{id}?handler=Attachment&messageId={m.Id}",
        }));
    }

    public async Task<IActionResult> OnPostAsync(int id, string body, IFormFile? file)
    {
        await LoadMeAsync();
        byte[]? data = null;
        if (file is { Length: > 0 })
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            data = ms.ToArray();
        }
        return await Run(() => new ChatService(Db).PostAsync(id, Me, body, file?.FileName, file?.ContentType, data), "",
            () => Redirect($"/Chat/Thread/{id}"));
    }

    public async Task<IActionResult> OnGetAttachmentAsync(int id, int messageId)
    {
        await LoadMeAsync();
        var m = await new ChatService(Db).AttachmentAsync(messageId, Me.Id);
        if (m is null || m.ThreadId != id) return NotFound();
        return File(m.AttachmentData!, "application/octet-stream", m.AttachmentName);
    }

    public async Task<IActionResult> OnPostMemberAsync(int id, int accountId, bool add)
    {
        await LoadMeAsync();
        return await Run(() => new ChatService(Db).SetParticipantAsync(id, Me, accountId, add), add ? "参加者を追加しました。" : "参加者を外しました（以後このスレッドを閲覧できません）。",
            () => Redirect($"/Chat/Thread/{id}"));
    }
}
