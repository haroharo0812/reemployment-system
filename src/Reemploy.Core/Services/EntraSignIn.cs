using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>Entra ID のサインイン結果（成功ならアカウント、失敗なら利用者に見せる理由）。</summary>
public sealed record EntraSignInResult(Account? Account, string? Error, bool Linked);

/// <summary>
/// Microsoft Entra ID（OpenID Connect）でサインインした利用者を、このシステムのアカウントに対応付ける。
/// 1) オブジェクト ID（oid）で紐付け済みのアカウント
/// 2) 未紐付けなら、メールアドレス（email / preferred_username / upn）が一致する有効なアカウントに初回だけ紐付ける
/// 役割（人事・受入部署・応募者）と項目の権限はこのシステムのアカウントのものを使う（Entra 側のグループでは決めない）。
/// </summary>
public static class EntraSignIn
{
    public static async Task<EntraSignInResult> ResolveAsync(AppDbContext db, string? objectId, IEnumerable<string?> emails, string ip)
    {
        if (string.IsNullOrWhiteSpace(objectId))
            return new(null, "Entra ID からユーザーの識別子（oid）を受け取れませんでした。管理者にお問い合わせください。", false);

        var account = await db.Accounts.FirstOrDefaultAsync(a => a.EntraObjectId == objectId);
        var linked = false;
        if (account is null)
        {
            var candidates = emails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!.Trim().ToLowerInvariant()).Distinct().ToList();
            if (candidates.Count == 0)
                return new(null, "Entra ID のアカウントにメールアドレスが設定されていないため、利用者を特定できません。", false);
            var matches = await db.Accounts.Where(a => candidates.Contains(a.Email.ToLower())).ToListAsync();
            if (matches.Count == 0)
                return new(null, "この Microsoft アカウントは再雇用制度管理システムに登録されていません。人事部にお問い合わせください。", false);
            if (matches.Count > 1)
                return new(null, "同じメールアドレスのアカウントが複数あるため、自動で紐付けできません。人事部にお問い合わせください。", false);
            account = matches[0];
            if (account.EntraObjectId is not null && account.EntraObjectId != objectId)
                return new(null, "このアカウントは別の Microsoft アカウントと紐付いています。人事部にお問い合わせください。", false);
            account.EntraObjectId = objectId;
            account.EntraLinkedAt = db.Now;
            linked = true;
        }
        if (!account.IsActive)
            return new(null, "このアカウントは利用停止中です。人事部にお問い合わせください。", false);

        account.LastLoginAt = db.Now;
        account.FailedLoginCount = 0;
        account.LockedUntil = null;
        if (account.Role == AccountRole.Applicant) account.MustChangePassword = false;   // パスワードを使わないため
        db.AuditLogs.Add(new AuditLog
        {
            Action = linked ? "ENTRA_LINK" : "LOGIN", Entity = "Account", EntityKey = account.Id.ToString(), ActorId = account.Id, ActorName = account.DisplayName, Ip = ip,
            Changes = JsonSerializer.Serialize(new { 方式 = "Entra ID", oid = objectId }, Json.Options),
        });
        await db.SaveChangesAsync();
        return new(account, null, linked);
    }

    /// <summary>人事管理者が紐付けを解除する（次回のサインインでメールアドレスにより紐付け直される）。</summary>
    public static async Task UnlinkAsync(AppDbContext db, int accountId)
    {
        var a = await db.Accounts.FirstAsync(x => x.Id == accountId);
        if (a.EntraObjectId is null) return;
        db.AuditLogs.Add(new AuditLog
        {
            Action = "ENTRA_UNLINK", Entity = "Account", EntityKey = a.Id.ToString(),
            Changes = JsonSerializer.Serialize(new { 解除したoid = a.EntraObjectId }, Json.Options),
        });
        a.EntraObjectId = null;
        a.EntraLinkedAt = null;
        await db.SaveChangesAsync();
    }
}
