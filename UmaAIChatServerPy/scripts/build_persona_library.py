"""从官方设定中文翻译与权威名单导出 145 位角色的默认人设库。

输入：
  效果演示/赛马娘官方设定_中文翻译.md          角色官方设定译文，每段以 **日文名（中文译名）** 起头
  UmaAIChat/Assets/DesktopPet/PetCharaNames.cs 收录范围、id、主流译名与别名
  server/persona/template.md                   通用提示词（只进 system prompt，不进人设输入框）
  server/persona/samples_1001.md               特别周专属台词例句
输出：
  server/data/persona_library.json             以主流中文译名为键的角色特有默认正文
  server/persona/default.md                    未命中角色时的兜底正文，恒等于特别周条目
"""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORKSPACE = ROOT.parent
PROFILE_MD = WORKSPACE / "效果演示" / "赛马娘官方设定_中文翻译.md"
ROSTER_CS = WORKSPACE / "UmaAIChat" / "Assets" / "DesktopPet" / "PetCharaNames.cs"
TEMPLATE = ROOT / "server" / "persona" / "template.md"
SAMPLES = ROOT / "server" / "persona" / "samples_1001.md"
DEFAULT_MD = ROOT / "server" / "persona" / "default.md"
OUT = ROOT / "server" / "data" / "persona_library.json"

HEAD = re.compile(r"^\*\*([^*]+)\*\*\s*$", re.M)
TITLE = re.compile(r"^(.+?)[（(](.+?)[）)]\s*$")
ROSTER_ROW = re.compile(r'^\s*"(\d+)\|([^|]*)\|([^|]*)\|([^"]*)",', re.M)

# 名单笔误：人设表与名单原文作「サクラチトせオー」，master.mdb 与 PetCharaNames 以「セ」为准。
JP_FIX = {"サクラチトせオー": "サクラチトセオー"}
SAMPLES_ID = 1001


def read_profiles() -> dict[str, tuple[str, list[str], str]]:
    text = PROFILE_MD.read_text(encoding="utf-8")
    heads = list(HEAD.finditer(text))
    out: dict[str, tuple[str, list[str], str]] = {}
    for i, m in enumerate(heads):
        end = heads[i + 1].start() if i + 1 < len(heads) else len(text)
        body = text[m.end():end].strip()
        title = TITLE.match(m.group(1).strip())
        if title is None:
            raise ValueError("无法解析标题：" + m.group(1))
        jp = JP_FIX.get(title.group(1).strip(), title.group(1).strip())
        names = [x.strip() for x in re.split(r"[,，、]", title.group(2)) if x.strip()]
        if not names or not body:
            raise ValueError("译名或正文为空：" + m.group(1))
        if jp in out:
            raise ValueError("日文名重复：" + jp)
        out[jp] = (names[0], names[1:], body)
    return out


def read_roster() -> list[dict]:
    src = ROSTER_CS.read_text(encoding="utf-8")
    rows = []
    for seg in ROSTER_ROW.findall(src):
        rows.append({
            "id": int(seg[0]),
            "cn": seg[1],
            "aliases": [x for x in seg[2].split(",") if x],
            "jp": seg[3],
        })
    return rows


def main() -> None:
    profiles = read_profiles()
    roster = read_roster()
    template = TEMPLATE.read_text(encoding="utf-8").strip()
    samples = SAMPLES.read_text(encoding="utf-8").strip()
    if "{profile}" not in template:
        raise ValueError("通用模板缺少 {profile} 占位符")

    by_jp = {e["jp"]: e for e in roster}
    extra = set(profiles) - set(by_jp)
    missing = set(by_jp) - set(profiles)
    if extra or missing:
        raise ValueError(f"与权威名单不一致：人设表多出={sorted(extra)} 名单缺少={sorted(missing)}")

    entries: dict[str, dict] = {}
    for e in roster:
        cn, aliases, profile = profiles[e["jp"]]
        if cn != e["cn"]:
            raise ValueError(f"主流译名不一致：{e['jp']} 人设表={cn} 名单={e['cn']}")
        if "{" in profile or "}" in profile:
            raise ValueError("设定译文含花括号：" + e["cn"])
        # 通用提示词由 PersonaLibrary.common_text 单独注入 system prompt，
        # 这里只保留角色特有正文，避免设置页人设输入框每段都重复同一套规则。
        text = profile
        if e["id"] == SAMPLES_ID:
            text += "\n\n" + samples
        if e["cn"] in entries:
            raise ValueError("主流译名重复：" + e["cn"])
        entries[e["cn"]] = {
            "id": e["id"], "cn": cn, "jp": e["jp"],
            "aliases": aliases, "profile": profile, "text": text,
            "samples": e["id"] == SAMPLES_ID,
        }

    doc = {
        "source": "效果演示/赛马娘官方设定_中文翻译.md",
        "roster": "UmaAIChat/Assets/DesktopPet/PetCharaNames.cs",
        "count": len(entries),
        "entries": entries,
    }
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(doc, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    DEFAULT_MD.write_text(entries["特别周"]["text"] + "\n", encoding="utf-8")
    print(f"[library] persona={len(entries)} roster={len(roster)} -> {OUT}")
    print(f"[library] fallback -> {DEFAULT_MD}")


if __name__ == "__main__":
    main()
