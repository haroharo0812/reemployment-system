using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

/// <summary>画面内通知・メール（既定文）・Webhook の発行をまとめる。実際の送信は Dispatcher が非同期で行う。</summary>
public sealed class Notifier(AppDbContext db)
{
    public void Notify(IEnumerable<int> accountIds, string title, string body, string link)
    {
        foreach (var id in accountIds.Distinct())
            db.Notifications.Add(new Notification { AccountId = id, Title = title, Body = body, Link = link, CreatedAt = db.Now });
    }

    /// <summary>既定文（MailTemplate）でメールを送信待ちに積む。テンプレートが無効なら何もしない。</summary>
    public async Task<MailLog?> MailAsync(string templateCode, Account to, ReemployApplication? app, string trigger,
        IDictionary<string, string>? extra = null)
    {
        var t = await db.MailTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Code == templateCode && x.IsActive);
        if (t is null || string.IsNullOrWhiteSpace(to.Email)) return null;
        var values = await ValuesAsync(to, app, extra);
        var log = new MailLog
        {
            To = to.Email,
            Subject = TemplateRenderer.Render(t.Subject, values),
            Body = TemplateRenderer.Render(t.Body, values),
            TemplateCode = templateCode,
            ApplicationId = app?.Id,
            AccountId = to.Id,
            Status = MailStatus.Queued,
            Trigger = trigger,
            CreatedAt = db.Now,
        };
        db.MailLogs.Add(log);
        return log;
    }

    public async Task<Dictionary<string, string>> ValuesAsync(Account to, ReemployApplication? app, IDictionary<string, string>? extra)
    {
        var p = await PolicySettings.LoadAsync(db);
        var v = new Dictionary<string, string>
        {
            ["会社名"] = p.CompanyName,
            ["宛先名"] = to.DisplayName,
            ["システムURL"] = p.BaseUrl,
        };
        if (app is not null)
        {
            var emp = app.Employee ?? await db.Employees.AsNoTracking().FirstAsync(e => e.Id == app.EmployeeId);
            var dept = app.AssignedDepartmentId is null ? null : await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == app.AssignedDepartmentId);
            v["氏名"] = emp.Name;
            v["社員番号"] = emp.EmployeeNo;
            v["申請番号"] = app.ApplicationNo;
            v["状態"] = Labels.Of(app.Status);
            v["定年日"] = Labels.Date(app.RetirementDate);
            v["開始予定日"] = Labels.Date(app.PlannedStartDate);
            v["部署名"] = dept?.Name ?? "（未割当）";
            v["URL"] = to.Role switch
            {
                AccountRole.Applicant => $"{p.BaseUrl}/My",
                AccountRole.Dept => $"{p.BaseUrl}/Dept/Review/{app.Id}",
                _ => $"{p.BaseUrl}/Hr/Application/{app.Id}",
            };
        }
        else v["URL"] = p.BaseUrl;
        if (extra is not null) foreach (var kv in extra) v[kv.Key] = kv.Value;
        return v;
    }

    /// <summary>購読している Webhook 宛先ごとに配信待ちを積む。</summary>
    public async Task EventAsync(string evt, object payload)
    {
        var endpoints = await db.WebhookEndpoints.AsNoTracking().Where(e => e.IsEnabled).ToListAsync();
        if (endpoints.Count == 0) return;
        var body = JsonSerializer.Serialize(new { @event = evt, occurredAt = db.Now.ToString("yyyy-MM-ddTHH:mm:ss+09:00"), data = payload }, Json.Options);
        foreach (var e in endpoints.Where(e => Subscribes(e, evt)))
            db.WebhookDeliveries.Add(new WebhookDelivery
            {
                EndpointId = e.Id, Event = evt, Payload = body, Status = MailStatus.Queued, CreatedAt = db.Now, NextAttemptAt = db.Now,
            });
    }

    public static bool Subscribes(WebhookEndpoint e, string evt)
        => e.Events.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(x => x == "*" || x == evt || (x.EndsWith(".*") && evt.StartsWith(x[..^1])));
}

/// <summary>{{差込名}} を置換する。未定義の差込は空にせず、そのまま残して気付けるようにする。</summary>
public static partial class TemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*([^{}\s]+)\s*\}\}")]
    private static partial Regex Placeholder();

    public static string Render(string text, IReadOnlyDictionary<string, string> values)
        => Placeholder().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public static readonly string[] Available =
        ["会社名", "宛先名", "氏名", "社員番号", "申請番号", "状態", "定年日", "開始予定日", "部署名", "URL", "システムURL", "期限名", "期限", "残日数", "超過日数"];
}

public interface IMailTransport
{
    Task SendAsync(string from, string to, string subject, string body, CancellationToken ct);
}

/// <summary>指定フォルダに .eml を書き出す（開発・検証用。メールクライアントで開いて確認できる）。</summary>
public sealed class PickupDirectoryTransport(string directory) : IMailTransport
{
    public async Task SendAsync(string from, string to, string subject, string body, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        static string B(string s) => "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";
        var sb = new StringBuilder();
        sb.Append($"From: {from}\r\nTo: {to}\r\nSubject: {B(subject)}\r\nDate: {DateTimeOffset.Now:r}\r\n");
        sb.Append("MIME-Version: 1.0\r\nContent-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n");
        sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(body), Base64FormattingOptions.InsertLineBreaks));
        var name = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}"[..32] + ".eml";
        await File.WriteAllTextAsync(Path.Combine(directory, name), sb.ToString(), ct);
    }
}

public sealed class SmtpTransport(string host, int port, bool ssl, string? user, string? password) : IMailTransport
{
    public async Task SendAsync(string from, string to, string subject, string body, CancellationToken ct)
    {
#pragma warning disable SYSLIB0014
        using var client = new System.Net.Mail.SmtpClient(host, port) { EnableSsl = ssl };
#pragma warning restore SYSLIB0014
        if (!string.IsNullOrEmpty(user)) client.Credentials = new System.Net.NetworkCredential(user, password);
        using var msg = new System.Net.Mail.MailMessage(from, to, subject, body)
        {
            SubjectEncoding = Encoding.UTF8, BodyEncoding = Encoding.UTF8,
        };
        await client.SendMailAsync(msg, ct);
    }
}

/// <summary>送信待ちのメールと Webhook を送る。</summary>
public sealed class Dispatcher(AppDbContext db, IMailTransport mail, HttpClient http)
{
    public async Task<int> SendMailsAsync(CancellationToken ct = default)
    {
        var from = (await PolicySettings.LoadAsync(db)).Get("Mail.From");
        var queued = await db.MailLogs.Where(m => m.Status == MailStatus.Queued).OrderBy(m => m.Id).Take(100).ToListAsync(ct);
        foreach (var m in queued)
        {
            try
            {
                await mail.SendAsync(from, m.To, m.Subject, m.Body, ct);
                m.Status = MailStatus.Sent;
                m.SentAt = db.Now;
            }
            catch (Exception ex)
            {
                m.Status = MailStatus.Failed;
                m.Error = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
            }
        }
        await db.SaveChangesAsync(ct);
        return queued.Count;
    }

    public static string Sign(string secret, string body)
        => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    /// <summary>Webhook を送る。失敗時は 1, 4, 9, 16 分後に再送し、5 回で打ち切る。</summary>
    public async Task<int> SendWebhooksAsync(CancellationToken ct = default)
    {
        var now = db.Now;
        var due = await db.WebhookDeliveries.Include(d => d.Endpoint)
            .Where(d => d.Status == MailStatus.Queued && (d.NextAttemptAt == null || d.NextAttemptAt <= now))
            .OrderBy(d => d.Id).Take(50).ToListAsync(ct);
        foreach (var d in due)
        {
            d.Attempts++;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, d.Endpoint!.Url)
                {
                    Content = new StringContent(d.Payload, Encoding.UTF8, "application/json"),
                };
                req.Headers.Add("X-Reemploy-Event", d.Event);
                req.Headers.Add("X-Reemploy-Delivery", d.Id.ToString());
                req.Headers.Add("X-Reemploy-Signature", Sign(d.Endpoint.Secret, d.Payload));
                req.Headers.UserAgent.Add(new ProductInfoHeaderValue("ReemploySystem", "1.0"));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var res = await http.SendAsync(req, cts.Token);
                d.ResponseCode = (int)res.StatusCode;
                if (res.IsSuccessStatusCode) { d.Status = MailStatus.Sent; d.DeliveredAt = db.Now; d.Error = ""; }
                else Retry(d, $"HTTP {(int)res.StatusCode}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
            {
                Retry(d, ex.Message);
            }
        }
        await db.SaveChangesAsync(ct);
        return due.Count;
    }

    private void Retry(WebhookDelivery d, string error)
    {
        d.Error = error.Length > 1000 ? error[..1000] : error;
        if (d.Attempts >= 5) { d.Status = MailStatus.Failed; d.NextAttemptAt = null; }
        else d.NextAttemptAt = db.Now.AddMinutes(d.Attempts * d.Attempts);
    }
}
