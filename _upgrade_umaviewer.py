# -*- coding: utf-8 -*-
"""Replace the legacy UmaViewer core inside UmaAIChat with the current UmaViewer.

Read-only with respect to the game data folder. The whole legacy project is
expected to be backed up at D:\\UmaAIChat\\backup\\UmaAIChat before running.
"""
import json
import shutil
import sys
from pathlib import Path

ROOT = Path(r"D:\UmaAIChat\UmaAIChat")
NEW = Path(r"D:\UmaAIChat\UmaViewer")
BACKUP = Path(r"D:\UmaAIChat\backup\UmaAIChat")
LEGACY = ROOT / "UmaAIChat_legacy"


def check(cond, msg):
    if not cond:
        print("[FAIL] " + msg)
        sys.exit(1)


# 0. Preflight: never start half-way through.
check(BACKUP.is_dir(), "backup directory missing")
check((BACKUP / "Assets" / "Scenes" / "Version2.unity").is_file(), "backup is incomplete")
check((BACKUP / "Assets" / "Scripts" / "Chat").is_dir(), "backup has no Chat sources")
for d in ("Assets", "Packages", "ProjectSettings"):
    check((NEW / d).is_dir(), "new project missing " + d)
    check((ROOT / d).is_dir(), "target project missing " + d)
check((NEW / "Assets" / "Scripts" / "UmaDatabase" / "Sqlite3MC.cs").is_file(), "new project lacks SQLite3MC")
check((NEW / "Assets" / "Plugins" / "sqlite3mc_x64.dll").is_file(), "new project lacks sqlite3mc_x64.dll")
print("[OK] preflight passed; backup is complete")

# 1. Archive the UmaAIChat-only assets outside Assets so Unity ignores them.
legacy_items = [
    "Assets/Scripts/Chat",
    "Assets/StreamingAssets/Prompt",
    "Assets/StreamingAssets/CharacterAnimation",
    "Assets/StreamingAssets/CharacterDefault",
    "Assets/StreamingAssets/AnimationMap.json",
    "Assets/StreamingAssets/AnimationMap.json.meta",
    "Assets/Resources/Prefabs/ChatUI",
    "Assets/Kirurobo",
    "Assets/Kirurobo.meta",
    "Assets/Font",
    "Assets/Font.meta",
    "Assets/Scenes/Version2Old.unity",
    "Assets/Scenes/Version2Old.unity.meta",
    "Assets/Scenes/Version2Old2.unity",
    "Assets/Scenes/Version2Old2.unity.meta",
    "Assets/Scenes/Version2Old3.unity",
    "Assets/Scenes/Version2Old3.unity.meta",
]
LEGACY.mkdir(parents=True, exist_ok=True)
archived = 0
for rel in legacy_items:
    src = ROOT / rel
    if not src.exists():
        continue
    dst = LEGACY / rel
    dst.parent.mkdir(parents=True, exist_ok=True)
    if src.is_dir():
        shutil.copytree(src, dst, dirs_exist_ok=True)
    else:
        shutil.copy2(src, dst)
    archived += 1
print("[OK] archived %d legacy items into UmaAIChat_legacy" % archived)

# 2. Remove the old Unity project core.
for d in ("Assets", "Packages", "ProjectSettings", "UserSettings"):
    p = ROOT / d
    if p.exists():
        shutil.rmtree(p)
print("[OK] removed legacy Assets/Packages/ProjectSettings/UserSettings")

# 3. Install the new UmaViewer core.
for d in ("Assets", "Packages", "ProjectSettings", "UserSettings"):
    src = NEW / d
    if src.exists():
        shutil.copytree(src, ROOT / d, dirs_exist_ok=True)
for f in ("app.config", ".vsconfig"):
    if (NEW / f).is_file():
        shutil.copy2(NEW / f, ROOT / f)
print("[OK] installed new UmaViewer core")

# 4. Keep the new project documentation without overwriting UmaAIChat's README.
docdst = ROOT / "UmaViewer_docs"
docdst.mkdir(exist_ok=True)
for rel in ("README.md", "README.zh-CN.md", "implementation_plan.md"):
    if (NEW / rel).is_file():
        shutil.copy2(NEW / rel, docdst / rel)
if (NEW / "docs").is_dir():
    shutil.copytree(NEW / "docs", docdst / "docs", dirs_exist_ok=True)
print("[OK] copied new documentation")

# 5. Pin a safe configuration. DownloadMissingResources=false prevents any
#    write into the game data folder; RegionDetectionPassed=true avoids the
#    auto-detector switching to Global (which would use the wrong DB key).
cfg = {
    "Version": "",
    "MainPath": r"C:\Users\27556\AppData\LocalLow\Cygames\umamusume",
    "WorkMode": 0,
    "Region": 1,
    "RegionDetectionPassed": True,
    "DownloadMissingResources": False,
    "Language": 0,
    "TargetFrameRate": 60,
    "AntiAliasing": 2,
}
(ROOT / "Config.json").write_text(json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")
print("[OK] wrote Config.json (Default / Jp / read-only game data)")

# 6. Static verification.
check((ROOT / "Assets" / "Scripts" / "UmaDatabase" / "UmaDatabaseController.cs").is_file(), "controller missing")
ctrl = (ROOT / "Assets" / "Scripts" / "UmaDatabase" / "UmaDatabaseController.cs").read_text(encoding="utf-8", errors="replace")
check("ReadMetaFromEncryptedDb" in ctrl, "encrypted-db fallback missing")
check((ROOT / "Assets" / "Plugins" / "sqlite3mc_x64.dll").is_file(), "sqlite3mc dll missing")
check(not (ROOT / "Assets" / "Scripts" / "Chat").exists(), "Chat sources still inside Assets")
check((LEGACY / "Assets" / "Scripts" / "Chat").is_dir(), "Chat sources were not archived")
scene = (ROOT / "Assets" / "Scenes" / "Version2.unity").stat().st_size
check(scene > 2_000_000, "Version2 scene looks like the old one")
cs = list((ROOT / "Assets" / "Scripts").rglob("*.cs"))
bad = [str(p.relative_to(ROOT)) for p in cs if "using Chat;" in p.read_text(encoding="utf-8", errors="replace")]
check(not bad, "scripts still reference the Chat namespace: " + str(bad[:3]))
cfg_back = json.loads((ROOT / "Config.json").read_text(encoding="utf-8"))
check(cfg_back["Region"] == 1 and cfg_back["WorkMode"] == 0, "Config.json enum values wrong")
print("[OK] verification passed")
print("     new scene bytes: %d" % scene)
print("     scripts in Assets/Scripts: %d" % len(cs))
print("     legacy Chat sources kept at: %s" % (LEGACY / "Assets" / "Scripts" / "Chat"))
print("DONE")
