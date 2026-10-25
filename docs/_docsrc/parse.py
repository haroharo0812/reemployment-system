import re, json, sys
root = r"C:/Users/HideoA/Desktop/Calude/reemployment-system/src/Reemploy.Core/"
snap = open(root + "Data/Migrations/AppDbContextModelSnapshot.cs", encoding="utf-8").read()
ent = open(root + "Domain/Entities.cs", encoding="utf-8").read()
# entity comments
classes = {}
cur = None; pending = None; classdoc = {}
for line in ent.splitlines():
    m = re.match(r'\s*/// <summary>(.*?)</summary>', line)
    if m: pending = m.group(1); continue
    m = re.match(r'\s*public (?:sealed )?class (\w+)', line)
    if m:
        cur = m.group(1); classes[cur] = {}; classdoc[cur] = pending; pending = None; continue
    m = re.search(r'public ([\w<>?,\[\] ]+?) (\w+) \{ get', line)
    if m and cur:
        classes[cur][m.group(2)] = (m.group(1), pending); pending = None; continue
    if line.strip() and not line.strip().startswith('//') and not line.strip().startswith('['): pending = None
# snapshot: split entity blocks (first section only: properties)
blocks = re.findall(r'modelBuilder\.Entity\("Reemploy\.Core\.Domain\.(\w+)", b =>\s*\{(.*?)\n                \}\);', snap, re.S)
tables = {}
fks = {}
for name, body in blocks:
    t = re.search(r'b\.ToTable\("(\w+)"', body)
    props = re.findall(r'b\.Property<([\w?]+)>\("(\w+)"\)(.*?);', body, re.S)
    if t:
        cols = []
        keys = re.findall(r'b\.HasKey\(([^)]*)\)', body)
        idx = re.findall(r'b\.HasIndex\(([^)]*)\)(\s*\.IsUnique\(\))?', body)
        seen=set()
        for clr, col, rest in props:
            if col in seen: continue
            seen.add(col)
            ct = re.search(r'HasColumnType\("([^"]+)"\)', rest)
            req = clr.endswith('?') is False and (not clr.startswith('string') or '.IsRequired()' in rest)
            if clr == 'string' and '.IsRequired()' not in rest: req = False
            ident = 'ValueGeneratedOnAdd' in rest
            dflt = re.search(r'HasDefaultValue(?:Sql)?\(([^)]*)\)', rest)
            cols.append(dict(col=col, clr=clr, type=ct.group(1) if ct else '?', notnull=req, ident=ident, default=dflt.group(1) if dflt else None))
        tables[name] = dict(table=t.group(1), cols=cols, keys=keys, idx=[(i[0], bool(i[1])) for i in idx])
    else:
        # relationship blocks
        for m in re.finditer(r'b\.HasOne\("Reemploy\.Core\.Domain\.(\w+)", "?(\w*)"?\)(.*?)HasForeignKey\("(\w+)"\)(.*?);', body, re.S):
            od = re.search(r'OnDelete\(DeleteBehavior\.(\w+)\)', m.group(5))
            fks.setdefault(name, []).append((m.group(4), m.group(1), od.group(1) if od else 'Restrict?'))
out = dict(tables=tables, fks=fks, classes={k: {p: v for p, v in d.items()} for k, d in classes.items()}, classdoc=classdoc)
json.dump(out, open(sys.argv[1], 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print(len(tables), sum(len(t['cols']) for t in tables.values()))
for k, t in tables.items(): print(k, t['table'], len(t['cols']), fks.get(k))
