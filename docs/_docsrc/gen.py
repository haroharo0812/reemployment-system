import json, re, sys, os
sys.path.insert(0, os.path.dirname(__file__))
from gloss import G, TN

d = json.load(open(os.path.join(os.path.dirname(__file__), 'model.json'), encoding='utf-8'))
T, FK, CL, CD = d['tables'], d['fks'], d['classes'], d['classdoc']
ENUMS = {"AccountRole", "AppStatus", "FieldAccess", "FieldType", "FormPage", "ReviewDecision", "ReviewStatus", "ConditionOrigin", "ConditionStatus",
         "CheckResult", "CheckCategory", "MemoStatus", "DocStatus", "DocType", "RenegotiationStatus", "DeadlineStage", "DeadlineBase", "MailStatus",
         "AutomationKind", "RecipientKind", "WorkStyle", "WageType", "DutySameness", "SocialInsurance", "ConsiderationStatus"}
ent2tab = {k: v['table'] for k, v in T.items()}
DEL = {"Cascade": "CASCADE", "NoAction": "NO ACTION", "Restrict?": "NO ACTION", "Restrict": "RESTRICT", "SetNull": "SET NULL"}


def table_rows(ent):
    t = T[ent]
    fks = {f[0]: f for f in FK.get(ent, [])}
    uq = {}
    for cols, unique in t['idx']:
        names = [c.strip().strip('"') for c in cols.split(',')]
        for n in names:
            uq.setdefault(n, []).append(("UQ" if unique else "IX") + ("(" + ",".join(names) + ")" if len(names) > 1 else ""))
    rows = []
    for c in t['cols']:
        col = c['col']
        keys = []
        if col == 'Id': keys.append("PK" + (" IDENTITY" if c['ident'] else ""))
        if col in fks:
            f = fks[col]
            keys.append(f"FK→{ent2tab.get(f[1], f[1])} ({DEL.get(f[2], f[2])})")
        keys += uq.get(col, [])
        if ent == 'Setting' and col == 'Key' or ent == 'Counter' and col == 'Key': keys.insert(0, "PK")
        typ = c['type'].upper().replace('NVARCHAR', 'NVARCHAR').replace('DATETIME2', 'DATETIME2')
        clrtype, doc = (CL.get(ent, {}).get(col) or [None, None])
        desc = doc or G.get(col, "")
        if col == 'Id' and not desc: desc = "主キー"
        base = (clrtype or "").rstrip('?')
        if base in ENUMS: desc += f" (列挙 {base})"
        rows.append([col, typ, "不可" if c['notnull'] else "可", " / ".join(keys), desc])
    return rows


GROUPS = [
    ("組織・人・受入ポスト", ["Location", "Department", "Employee", "Account", "AcceptancePost"]),
    ("申請・項目・汎用ページ", ["ReemployApplication", "FieldDefinition", "FieldAccountSetting", "GenericPage", "PageAccountSetting", "FieldValue"]),
    ("審査・勤務条件・法令チェック", ["DeptReview", "ConditionSet", "WageItem", "ExplanationRecord", "ComplianceCheck"]),
    ("覚書・書類・再交渉", ["Memorandum", "MemorandumClause", "IssuedDocument", "Renegotiation"]),
    ("期限", ["Deadline", "DeadlineRule", "CompanyHoliday"]),
    ("記録・チャット", ["StatusHistory", "AuditLog", "ChatThread", "ChatParticipant", "ChatMessage"]),
    ("通知・自動化・連携", ["Notification", "MailTemplate", "MailLog", "AutomationRule", "WebhookEndpoint", "WebhookDelivery", "ApiKey", "IntegrationRun"]),
    ("設定・マスタ・マッチング", ["MinimumWage", "Setting", "Counter", "ConsiderationRequest", "DeptInterest"]),
]
assert sorted(e for _, es in GROUPS for e in es) == sorted(T.keys()), set(T) - {e for _, es in GROUPS for e in es}

W5 = ["34mm", "29mm", "14mm", "42mm", "61mm"]
data_sections = []
for title, ents in GROUPS:
    blocks = []
    for e in ents:
        tn = T[e]['table']
        cd = CD.get(e)
        blocks.append({"h3": f"{tn} ({TN[tn]}) — エンティティ {e}"})
        if cd: blocks.append({"p": cd})
        blocks.append({"table": {"head": ["列名", "型", "NULL", "キー・索引", "説明"], "widths": W5, "rows": table_rows(e)}})
    data_sections.append({"title": f"テーブル定義: {title}", "break": True, "blocks": blocks})

# 一覧表
tlist = []
for title, ents in GROUPS:
    for e in ents:
        tlist.append([T[e]['table'], TN[T[e]['table']], e, title, str(len(T[e]['cols']))])

# ER (FK 一覧)
er = []
for e, fs in sorted(FK.items(), key=lambda x: ent2tab.get(x[0], x[0])):
    if e not in T: continue
    for col, target, beh in fs:
        er.append([ent2tab.get(target, target), f"{T[e]['table']}.{col}", DEL.get(beh, beh)])
er.sort()

spec = json.load(open(os.path.join(os.path.dirname(__file__), 'body.json'), encoding='utf-8'))
for ch in spec['chapters']:
    if ch['title'] == 'データ仕様':
        new = []
        for s in ch['sections']:
            if s.get('title') == '__TABLES__':
                new += data_sections
            elif s.get('title') == 'テーブル一覧':
                s['blocks'].append({"table": {"head": ["テーブル", "論理名", "エンティティ", "区分", "列数"], "widths": ["40mm", "44mm", "38mm", "44mm", "14mm"], "rows": tlist}})
                s['blocks'].append({"p": f"合計 {len(T)} テーブル・{sum(len(t['cols']) for t in T.values())} 列 (EF Core のモデルスナップショット AppDbContextModelSnapshot.cs から抽出)。"})
                new.append(s)
            elif s.get('title') == 'ER の関係 (外部キー)':
                s['blocks'].append({"table": {"head": ["参照先 (親)", "参照元の列 (子)", "削除時"], "widths": ["50mm", "90mm", "40mm"], "rows": er}})
                new.append(s)
            else:
                new.append(s)
        ch['sections'] = new
out = sys.argv[1]
json.dump(spec, open(out, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print("tables", len(T), "fk", len(er))
