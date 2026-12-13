"""从只读资产盘点导出全量动作与表情库，供设置页「资源库」添加使用。

输入：UmaAIChat/UmaViewer_docs/verification/performance_catalog_dump.txt
输出：server/data/performance_library.json
"""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DUMP = ROOT.parent / "UmaAIChat" / "UmaViewer_docs" / "verification" / "performance_catalog_dump.txt"
OUT = ROOT / "server" / "data" / "performance_library.json"

NORMAL = "3d/motion/event/body/type00/anm_eve_type00_"
MINI = "3d/motion/mini/event/body/type00/anm_min_eve_type00_"

FAMILY_CN = {
    "hello": "打招呼", "clap": "鼓掌", "happy": "开心", "laugh": "大笑",
    "good": "肯定", "think": "思考", "bookthink": "读书思考", "byebye": "告别",
    "bow": "鞠躬", "gatts": "干劲", "idea": "灵光一闪", "dance": "跳舞",
    "surprise": "惊讶", "shock": "震惊", "akire": "无奈", "angry": "生气",
    "fight": "打气", "pose": "摆姿势", "point": "指认", "shy": "害羞",
    "tired": "疲惫", "pain": "疼痛", "eat": "吃东西", "drink": "喝东西",
    "sleep": "睡觉", "stretch": "伸展", "walk": "行走", "run": "奔跑",
    "soppo": "别过脸", "udekumi": "抱臂", "tekumi": "挽手", "muneate": "手放胸前",
    "koshiate": "叉腰", "homestand": "站姿", "homewalk": "走动",
    "sudachi": "起跑", "prologue": "开场", "pair": "双人", "take": "取物",
    "near": "靠近", "send": "递出", "sword": "挥剑", "book": "看书",
    "cry": "哭泣", "wink": "眨眼", "nod": "点头", "smile": "微笑",
    "cheer": "欢呼", "talk": "交谈", "phone": "手机", "chair": "坐下",
    "music": "音乐", "joy": "喜悦", "hope": "期待", "hungry": "饥饿",
    "come": "招手", "comeon": "招手", "hightouch": "击掌", "eartouch": "摸耳朵",
    "advice": "建议", "serious": "认真", "chuni": "中二", "ikaku": "威吓",
    "kuchiate": "手抵唇", "bit": "咬", "bookshelf": "书架", "bowl": "捧碗",
}

FACE_CN = {
    "Warai": "笑", "Ikari": "生气", "Kanasi": "难过", "Komari": "困扰",
    "Odoroki": "惊讶", "Kusyo": "苦笑", "Dere": "害羞", "Doya": "得意",
    "Jitome": "白眼", "Eye": "眼神", "Kiri": "认真", "Futu": "平常",
    "Close": "闭眼", "Serious": "认真", "Shiwa": "皱眉", "Tan": "汗",
    "Wink": "眨眼", "Cheek": "脸红", "Unique": "专属", "Mouth": "口型",
    "Run": "奔跑", "OutGame": "大厅", "Base": "基础", "Manga": "漫画",
    "Eyelid": "眼睑", "EyeHide": "遮眼", "Tooth": "牙齿",
    "Sleep": "困倦", "Guruguru": "眩晕", "Hawawa": "慌张", "Fight": "干劲",
    "Booboo": "委屈", "Harapeko": "饥饿", "Prize": "得意",
}


def family_of(name: str, prefix: str) -> str:
    m = re.search(re.escape(prefix) + r"([a-zA-Z]+)", name)
    return m.group(1) if m else ""


def cn_face(label: str) -> str:
    m = re.match(r"([A-Za-z]+)", label)
    key = m.group(1) if m else label
    return FACE_CN.get(key, key)


def load_lines() -> list[str]:
    return DUMP.read_text(encoding="utf-8").splitlines()


def main() -> None:
    lines = load_lines()
    normal = [x.split(" ", 1)[1] for x in lines if x.startswith("NORMAL_TYPE00 ")]
    mini = [x.split(" ", 1)[1] for x in lines if x.startswith("MINI_TYPE00 ")]
    face_lines = [x.split(" ", 1)[1] for x in lines if x.startswith("FACE ")]
    mini_faces = [x.split(" ", 1)[1].split(",")[0]
                  for x in lines if x.startswith("MINI_FACE ")]

    normal_loops = sorted(x for x in normal if x.endswith("_loop"))
    mini_loops = sorted(x for x in mini if x.endswith("_loop"))
    mini_by_family: dict[str, list[str]] = {}
    for name in mini_loops:
        mini_by_family.setdefault(family_of(name, "anm_min_eve_type00_"), []).append(name)

    actions = []
    for i, asset in enumerate(normal_loops):
        key = asset[len(NORMAL):-len("_loop")]
        fam = family_of(asset, "anm_eve_type00_")
        cn = FAMILY_CN.get(fam, fam)
        variants = mini_by_family.get(fam, [])
        mini_asset = variants[i % len(variants)] if variants else ""
        actions.append({
            "id": "lib_act_" + key,
            "name": (cn + " " + key[len(fam):].lstrip("_")).strip() or key,
            "kind": "action",
            "desc": f"「{cn}」类动作 · 编号 {key}" + ("；Q 版可用" if mini_asset else "；仅正常体型"),
            "asset": asset,
            "mini_asset": mini_asset,
            "family": fam,
        })

    mini_face_by_family: dict[str, list[str]] = {}
    for label in mini_faces:
        mini_face_by_family.setdefault(re.match(r"([A-Za-z]+)", label).group(1), []).append(label)
    faces = []
    for line in face_lines:
        label = line.split(" ", 1)[0]
        if label.startswith("_"):
            continue
        fam = re.match(r"([A-Za-z]+)", label).group(1)
        match = label if label in mini_faces else (mini_face_by_family.get(fam) or [""])[0]
        faces.append({
            "id": "lib_face_" + label,
            "name": f"{cn_face(label)} · {label}",
            "kind": "face",
            "desc": f"「{cn_face(label)}」类表情" + ("；Q 版可用" if match else "；仅正常体型"),
            "asset": label,
            "mini_asset": match,
            "family": fam,
        })

    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps({"actions": actions, "faces": faces},
                              ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"[library] actions={len(actions)} faces={len(faces)} -> {OUT}")


if __name__ == "__main__":
    main()
