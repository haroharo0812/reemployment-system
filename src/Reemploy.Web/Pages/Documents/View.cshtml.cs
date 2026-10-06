using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages.Documents;

/// <summary>発行書類の表示・印刷・Word 出力。本人と人事だけが閲覧できる（受入部署は不可）。</summary>
public class ViewModel : AppPageModel
{
    public IssuedDocument Doc { get; set; } = null!;
    public ReemployApplication App { get; set; } = null!;
    public bool HashOk { get; set; }

    private async Task<bool> LoadAsync(int id)
    {
        await LoadMeAsync();
        var d = await Db.Documents.FirstOrDefaultAsync(x => x.Id == id);
        if (d is null) return false;
        var app = await Db.Applications.Include(a => a.Employee).FirstAsync(a => a.Id == d.ApplicationId);
        var allowed = Workflow.IsHr(Me) || (Me.Role == AccountRole.Applicant && app.ApplicantAccountId == Me.Id);
        if (!allowed) return false;
        Doc = d;
        App = app;
        HashOk = Passwords.Sha256(d.Html) == d.ContentHash;
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        Db.AuditLogs.Add(new AuditLog { ApplicationId = App.Id, Action = "DOC_VIEW", Entity = "IssuedDocument", EntityKey = Doc.Id.ToString(), Changes = JsonSerializer.Serialize(new { 文書番号 = Doc.DocNo }, Json.Options) });
        await Db.SaveChangesAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetDocxAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        var blocks = JsonSerializer.Deserialize<List<DocBlock>>(Doc.BlocksJson) ?? [];
        Db.AuditLogs.Add(new AuditLog { ApplicationId = App.Id, Action = "DOC_DOWNLOAD", Entity = "IssuedDocument", EntityKey = Doc.Id.ToString(), Changes = JsonSerializer.Serialize(new { 文書番号 = Doc.DocNo, 形式 = "DOCX" }, Json.Options) });
        await Db.SaveChangesAsync();
        return File(DocxWriter.Write(blocks), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"{Doc.DocNo}_{Doc.Title}.docx");
    }

    public async Task<IActionResult> OnPostReceiptAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        return await Run(() => new Workflow(Db).ConfirmReceiptAsync(id, Me), Workflow.IsHr(Me) ? "書面での受領を代理で記録しました。" : "受領を確認しました。",
            () => Redirect($"/Documents/View/{id}"));
    }
}
