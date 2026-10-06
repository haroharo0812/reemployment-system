using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Data;
using Reemploy.Core.Domain;

namespace Reemploy.Core.Services;

public static class Csv
{
    static Csv() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding ShiftJis => Encoding.GetEncoding(932);

    /// <summary>BOM 付き UTF-8 を優先し、UTF-8 として不正なら Shift_JIS とみなして読む。</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return ShiftJis.GetString(bytes); }
    }

    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else sb.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inQuotes = true; break;
                case ',': row.Add(sb.ToString()); sb.Clear(); break;
                case '\r': break;
                case '\n': row.Add(sb.ToString()); sb.Clear(); rows.Add(row); row = []; break;
                default: sb.Append(c); break;
            }
        }
        if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(v => v.Length > 0)).ToList();
    }

    public static string Escape(string? v)
    {
        v ??= "";
        // 表計算ソフトで数式として解釈されないようにする（CSV インジェクション対策）
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0]) && !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static string Write(IEnumerable<IEnumerable<string?>> rows)
        => string.Join("\r\n", rows.Select(r => string.Join(",", r.Select(Escape)))) + "\r\n";

    public static byte[] Encode(string text, bool shiftJis)
        => shiftJis ? ShiftJis.GetBytes(text) : [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];
}

public sealed record ImportResult(int Inserted, int Updated, int AccountsCreated, List<string> Errors, List<(string EmployeeNo, string Name, string InviteUrl)> Invitations);

/// <summary>人事システム（HRIS）との連携: 社員マスタの取込、申請・契約データの出力。</summary>
public sealed class IntegrationService(AppDbContext db)
{
    public static readonly string[] EmployeeColumns =
        ["社員番号", "氏名", "カナ", "生年月日", "入社日", "部署コード", "拠点コード", "メールアドレス", "等級", "役職", "月額賃金"];

    /// <summary>社員マスタ CSV を取り込み、定年到達が近い社員には応募用アカウント（招待リンク）を作る。</summary>
    public async Task<ImportResult> ImportEmployeesAsync(byte[] file, int inviteWithinDays, int? actorId)
    {
        var rows = Csv.Parse(Csv.Decode(file));
        var errors = new List<string>();
        var invitations = new List<(string, string, string)>();
        int ins = 0, upd = 0, acc = 0;
        if (rows.Count == 0) return new(0, 0, 0, ["ファイルが空です。"], []);
        var header = rows[0].Select(h => h.Trim()).ToList();
        var idx = EmployeeColumns.ToDictionary(c => c, c => header.IndexOf(c));
        var missing = idx.Where(kv => kv.Value < 0 && kv.Key is "社員番号" or "氏名" or "生年月日" or "入社日").Select(kv => kv.Key).ToList();
        if (missing.Count > 0) return new(0, 0, 0, ["必須の列がありません: " + string.Join("、", missing)], []);

        var policy = await PolicySettings.LoadAsync(db);
        var depts = await db.Departments.ToDictionaryAsync(d => d.Code);
        var locs = await db.Locations.ToDictionaryAsync(l => l.Code);
        string Col(List<string> r, string name) => idx[name] >= 0 && idx[name] < r.Count ? r[idx[name]].Trim() : "";

        for (var i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            var line = i + 1;
            var no = Col(r, "社員番号");
            if (no.Length == 0) { errors.Add($"{line} 行目: 社員番号が空です。"); continue; }
            if (!DateOnly.TryParse(Col(r, "生年月日"), CultureInfo.InvariantCulture, out var birth)) { errors.Add($"{line} 行目（{no}）: 生年月日が日付ではありません。"); continue; }
            if (!DateOnly.TryParse(Col(r, "入社日"), CultureInfo.InvariantCulture, out var hire)) { errors.Add($"{line} 行目（{no}）: 入社日が日付ではありません。"); continue; }
            decimal.TryParse(Col(r, "月額賃金").Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var salary);
            var deptCode = Col(r, "部署コード");
            var locCode = Col(r, "拠点コード");
            if (deptCode.Length > 0 && !depts.ContainsKey(deptCode)) errors.Add($"{line} 行目（{no}）: 部署コード {deptCode} が未登録のため、部署は空で取り込みました。");
            if (locCode.Length > 0 && !locs.ContainsKey(locCode)) errors.Add($"{line} 行目（{no}）: 拠点コード {locCode} が未登録のため、拠点は空で取り込みました。");

            var e = await db.Employees.FirstOrDefaultAsync(x => x.EmployeeNo == no);
            if (e is null) { e = new Employee { EmployeeNo = no }; db.Employees.Add(e); ins++; } else upd++;
            e.Name = Col(r, "氏名");
            e.Kana = Col(r, "カナ");
            e.BirthDate = birth;
            e.HireDate = hire;
            e.DepartmentId = depts.GetValueOrDefault(deptCode)?.Id;
            e.LocationId = locs.GetValueOrDefault(locCode)?.Id;
            e.Email = Col(r, "メールアドレス");
            e.JobGrade = Col(r, "等級");
            e.JobTitle = Col(r, "役職");
            e.MonthlySalary = salary;
            e.RetirementDate = AgeRules.RetirementDate(birth, policy);
            e.IsActive = true;
            e.UpdatedAt = db.Now;
            await db.SaveChangesAsync();

            var days = e.RetirementDate.DayNumber - db.Today.DayNumber;
            if (days >= 0 && days <= inviteWithinDays && !await db.Accounts.AnyAsync(a => a.EmployeeId == e.Id))
            {
                var (account, url) = await CreateApplicantAccountAsync(e, policy);
                acc++;
                invitations.Add((e.EmployeeNo, e.Name, url));
                await new Notifier(db).MailAsync("INVITE", account, null, "自動", new Dictionary<string, string>
                {
                    ["氏名"] = e.Name, ["定年日"] = Labels.Date(e.RetirementDate), ["URL"] = url,
                });
            }
        }
        db.IntegrationRuns.Add(new IntegrationRun
        {
            Kind = "社員マスタ取込", At = db.Now, ById = actorId, Rows = rows.Count - 1, Errors = errors.Count,
            Summary = $"新規 {ins} 件・更新 {upd} 件・応募アカウント作成 {acc} 件" + (errors.Count > 0 ? "\n" + string.Join("\n", errors.Take(30)) : ""),
        });
        await db.SaveChangesAsync();
        return new(ins, upd, acc, errors, invitations);
    }

    /// <summary>応募者アカウントを作り、初回パスワード設定用の招待 URL を返す（有効期限 14 日）。</summary>
    public async Task<(Account Account, string InviteUrl)> CreateApplicantAccountAsync(Employee e, PolicySettings? policy = null)
    {
        policy ??= await PolicySettings.LoadAsync(db);
        var token = Passwords.NewToken();
        var a = await db.Accounts.FirstOrDefaultAsync(x => x.EmployeeId == e.Id);
        if (a is null)
        {
            a = new Account
            {
                LoginId = e.EmployeeNo, DisplayName = e.Name, Email = e.Email, Role = AccountRole.Applicant, EmployeeId = e.Id,
                DepartmentId = e.DepartmentId, PasswordHash = "", CreatedAt = db.Now, MustChangePassword = true,
            };
            db.Accounts.Add(a);
        }
        a.InviteTokenHash = Passwords.Sha256(token);
        a.InviteExpiresAt = db.Now.AddDays(14);
        await db.SaveChangesAsync();
        return (a, $"{policy.BaseUrl}/Account/Activate?id={a.Id}&token={token}");
    }

    /// <summary>申請一覧の CSV（項目の出力可否はアカウントごとの設定に従う）。</summary>
    public async Task<string> ExportApplicationsAsync(Account actor, IEnumerable<int> applicationIds)
    {
        var ids = applicationIds.ToList();
        var policy = await FieldPolicy.ForAsync(db, actor);
        var fields = await db.Fields.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.Page).ThenBy(f => f.GenericPageId).ThenBy(f => f.SortOrder).ToListAsync();
        var exportable = fields.Where(f => policy.For(f) is { CanRead: true, CanExport: true }).ToList();
        var apps = await db.Applications.AsNoTracking().Include(a => a.Employee).Include(a => a.AssignedDepartment).Include(a => a.HrOwner)
            .Where(a => ids.Contains(a.Id)).OrderBy(a => a.ApplicationNo).ToListAsync();
        var values = await db.FieldValues.AsNoTracking().Where(v => ids.Contains(v.ApplicationId)).ToListAsync();
        var conds = await db.Conditions.AsNoTracking().Include(c => c.Location).Where(c => ids.Contains(c.ApplicationId)).ToListAsync();
        var deadlines = await db.Deadlines.AsNoTracking().Where(d => ids.Contains(d.ApplicationId)).ToListAsync();

        var header = new List<string> { "申請番号", "社員番号", "氏名", "状態", "定年退職日", "開始予定日", "受入部署", "人事担当", "受付日時",
            "現工程の期限", "勤務条件の版", "契約開始", "契約終了", "勤務形態", "週所定時間", "賃金形態", "基本賃金", "就業場所" };
        header.AddRange(exportable.Select(f => f.Label));
        var rows = new List<List<string?>> { header.Cast<string?>().ToList() };
        foreach (var a in apps)
        {
            var c = conds.Where(x => x.ApplicationId == a.Id).OrderByDescending(x => x.Version).FirstOrDefault();
            var stage = DeadlineService.CurrentStage(a.Status);
            var due = stage is null ? null : deadlines.FirstOrDefault(d => d.ApplicationId == a.Id && d.Stage == stage)?.DueDate;
            var r = new List<string?>
            {
                a.ApplicationNo, a.Employee!.EmployeeNo, a.Employee.Name, Labels.Of(a.Status), a.RetirementDate.ToString("yyyy-MM-dd"), a.PlannedStartDate.ToString("yyyy-MM-dd"),
                a.AssignedDepartment?.Name, a.HrOwner?.DisplayName, a.SubmittedAt?.ToString("yyyy-MM-dd HH:mm"), due?.ToString("yyyy-MM-dd"),
                c?.Version.ToString(), c?.ContractStart.ToString("yyyy-MM-dd"), c?.ContractEnd.ToString("yyyy-MM-dd"), c is null ? null : Labels.Of(c.WorkStyle),
                c?.WeeklyHours.ToString("0.##"), c is null ? null : Labels.Of(c.WageType), c?.BaseWage.ToString("0"), c?.Location?.Name,
            };
            foreach (var f in exportable)
            {
                var v = values.FirstOrDefault(x => x.ApplicationId == a.Id && x.FieldDefinitionId == f.Id)?.Value;
                r.Add(policy.For(f).Access == FieldAccess.Masked ? FieldPolicy.MaskedText(v ?? "") : FormValidator.Display(f, v));
            }
            rows.Add(r);
        }
        db.IntegrationRuns.Add(new IntegrationRun { Kind = "申請一覧 CSV 出力", At = db.Now, ById = actor.Id, Rows = apps.Count, Summary = $"項目 {exportable.Count} 列（出力不可の項目を除外）" });
        await db.SaveChangesAsync();
        return Csv.Write(rows);
    }

    /// <summary>給与・社会保険の手続に渡す、締結済み契約の CSV。</summary>
    public async Task<string> ExportContractsAsync(Account actor, DateOnly? startFrom)
    {
        var q = db.Applications.AsNoTracking().Include(a => a.Employee).Where(a => a.Status == AppStatus.Contracted || a.Status == AppStatus.DocsIssued);
        if (startFrom is not null) q = q.Where(a => a.PlannedStartDate >= startFrom);
        var apps = await q.OrderBy(a => a.PlannedStartDate).ToListAsync();
        var ids = apps.Select(a => a.Id).ToList();
        var conds = await db.Conditions.AsNoTracking().Include(c => c.Location).Include(c => c.Department).Include(c => c.WageItems)
            .Where(c => ids.Contains(c.ApplicationId) && c.Status == ConditionStatus.Agreed).ToListAsync();
        var rows = new List<List<string?>>
        {
            new() { "社員番号", "氏名", "申請番号", "状態", "契約開始", "契約終了", "部署コード", "拠点コード", "勤務形態", "週所定日数", "週所定時間",
                "賃金形態", "基本賃金", "賃金項目合計(月額)", "社会保険", "雇用保険", "同日得喪", "無期転換特例", "条件の版" },
        };
        foreach (var a in apps)
        {
            var c = conds.Where(x => x.ApplicationId == a.Id).OrderByDescending(x => x.Version).FirstOrDefault();
            if (c is null) continue;
            rows.Add([a.Employee!.EmployeeNo, a.Employee.Name, a.ApplicationNo, Labels.Of(a.Status), c.ContractStart.ToString("yyyy-MM-dd"), c.ContractEnd.ToString("yyyy-MM-dd"),
                c.Department?.Code, c.Location?.Code, Labels.Of(c.WorkStyle), c.DaysPerWeek.ToString(), c.WeeklyHours.ToString("0.##"), Labels.Of(c.WageType),
                c.BaseWage.ToString("0"), c.WageItems.Sum(w => w.AfterAmount).ToString("0"), c.SocialInsurance == SocialInsurance.Enrolled ? "1" : "0",
                c.EmploymentInsurance ? "1" : "0", c.SameDayReacquisition ? "1" : "0", c.SpecialMeasureApplied ? "1" : "0", c.Version.ToString()]);
        }
        db.IntegrationRuns.Add(new IntegrationRun { Kind = "契約データ CSV 出力", At = db.Now, ById = actor.Id, Rows = rows.Count - 1 });
        await db.SaveChangesAsync();
        return Csv.Write(rows);
    }
}
