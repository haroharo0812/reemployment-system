"""再雇用制度管理システムの画面を Edge（ヘッドレス）で撮影し、余白を切り落とす。"""
import os, subprocess, sys, tempfile, shutil, urllib.parse
from concurrent.futures import ThreadPoolExecutor
from PIL import Image

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
BASE = "http://localhost:5310"
OUT = r"C:\Users\HideoA\Desktop\Calude\reemployment-system\docs\manual\img"
W = 1440

# (ファイル名, ログインするアカウント or None, URL, 撮影の高さ, 種類 portal/admin/full)
SHOTS = [
    ("01_top", None, "/", 3600, "portal"),
    ("02_login", None, "/Account/Login", 900, "full"),
    ("03_apply_step1", "10021628", "/Apply", 1100, "portal"),
    ("04_apply_step2", "10021628", "/Apply?CurrentStep=1", 2600, "portal"),
    ("05_apply_step3", "10021628", "/Apply?CurrentStep=2", 1800, "portal"),
    ("06_apply_step4", "10021628", "/Apply?CurrentStep=3", 1900, "portal"),
    ("07_my_memo", "10020518", "/My", 2200, "portal"),
    ("08_memorandum", "10020518", "/My/Memorandum", 3600, "portal"),
    ("09_my_docs", "10020412", "/My", 2200, "portal"),
    ("10_document", "10020412", "/Documents/View/7", 2600, "portal"),
    ("11_my_chat", "10020623", "/Chat", 1000, "portal"),
    ("12_dept_index", "dev.suzuki", "/Dept", 1000, "admin"),
    ("13_dept_review", "dev.takahashi", "/Dept/Review/6", 2600, "admin"),
    ("14_dept_posts", "dev.takahashi", "/Dept/Posts", 1400, "admin"),
    ("15_dept_matching", "tc.kato", "/Dept/Matching", 2400, "admin"),
    ("16_dept_requests", "tc.kato", "/Dept/Matching?tab=requests", 1500, "admin"),
    ("20_hr_dashboard", "hradmin", "/Hr", 1700, "admin"),
    ("21_hr_list", "hradmin", "/Hr/Applications", 1500, "admin"),
    ("22_hr_overview", "hradmin", "/Hr/Application/5", 1700, "admin"),
    ("23_hr_answers", "hradmin", "/Hr/Application/5?tab=answers", 1500, "admin"),
    ("24_hr_conditions", "hradmin", "/Hr/Application/10?tab=conditions", 3600, "admin"),
    ("25_hr_compliance", "hradmin", "/Hr/Application/5?tab=compliance", 3400, "admin"),
    ("26_hr_memo", "hradmin", "/Hr/Application/4?tab=memo", 3000, "admin"),
    ("27_hr_docs", "hradmin", "/Hr/Application/10?tab=docs", 1300, "admin"),
    ("28_hr_reneg", "hradmin", "/Hr/Application/10?tab=reneg", 1300, "admin"),
    ("29_hr_deadlines", "hradmin", "/Hr/Application/7?tab=deadlines", 1500, "admin"),
    ("30_hr_history", "hradmin", "/Hr/Application/10?tab=history", 1400, "admin"),
    ("31_hr_matching", "hradmin", "/Hr/Matching", 2000, "admin"),
    ("32_hr_nomatch", "hradmin", "/Hr/Matching?tab=nomatch", 2000, "admin"),
    ("33_hr_requests", "hradmin", "/Hr/Matching?tab=requests", 1100, "admin"),
    ("34_hr_employees", "hradmin", "/Hr/Employees", 1500, "admin"),
    ("35_hr_automation", "hradmin", "/Hr/Automation", 1800, "admin"),
    ("36_hr_reports", "hradmin", "/Hr/Reports", 1200, "admin"),
    ("37_hr_chat", "hr.sato", "/Chat", 1000, "admin"),
    ("40_admin_forms", "hradmin", "/Hr/Admin/Forms", 2000, "admin"),
    ("41_admin_fieldedit", "hradmin", "/Hr/Admin/FieldEdit?id=12", 1600, "admin"),
    ("42_admin_permissions", "hradmin", "/Hr/Admin/Permissions", 1400, "admin"),
    ("43_admin_deadlines", "hradmin", "/Hr/Admin/Deadlines", 1200, "admin"),
    ("44_admin_templates", "hradmin", "/Hr/Admin/Templates", 1300, "admin"),
    ("45_admin_integration", "hradmin", "/Hr/Admin/Integration", 1700, "admin"),
    ("46_admin_settings", "hradmin", "/Hr/Admin/Settings", 1500, "admin"),
    ("47_admin_accounts", "hradmin", "/Hr/Admin/Accounts", 1400, "admin"),
    ("48_admin_audit", "hradmin", "/Hr/Admin/Audit", 1100, "admin"),
]


def url_for(acc, path):
    if acc is None:
        return BASE + "/__shot?to=" + urllib.parse.quote(path)   # 未ログイン状態にしてから開く
    return f"{BASE}/__shot?as={urllib.parse.quote(acc)}&to={urllib.parse.quote(path)}"


def crop(path, kind):
    im = Image.open(path).convert("RGB")
    w, h = im.size
    if kind == "full":
        return
    x0 = 280 if kind == "admin" else 0   # 管理画面は左メニューを除いた本文の列で判定する
    px = im.load()
    bg = px[w - 5, h - 5]
    def blank(y):
        for x in range(x0, w - 20, 7):
            p = px[x, y]
            if abs(p[0] - bg[0]) + abs(p[1] - bg[1]) + abs(p[2] - bg[2]) > 12:
                return False
        return True
    y = h - 1
    while y > 300 and blank(y):
        y -= 1
    im.crop((0, 0, w, min(h, y + 36))).save(path, optimize=True)


def shoot(item):
    name, acc, path, height, kind = item
    out = os.path.join(OUT, name + ".png")
    prof = tempfile.mkdtemp(prefix="edgeshot_")
    try:
        subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run", "--disable-extensions",
                        f"--user-data-dir={prof}", f"--window-size={W},{height}", "--force-device-scale-factor=1",
                        "--virtual-time-budget=4000", f"--screenshot={out}", url_for(acc, path)],
                       check=True, timeout=120, capture_output=True)
        crop(out, kind)
        return f"ok {name} {Image.open(out).size}"
    except Exception as e:
        return f"NG {name}: {e}"
    finally:
        shutil.rmtree(prof, ignore_errors=True)


if __name__ == "__main__":
    only = set(sys.argv[1:])
    items = [s for s in SHOTS if not only or s[0] in only]
    with ThreadPoolExecutor(max_workers=4) as ex:
        for r in ex.map(shoot, items):
            print(r)
