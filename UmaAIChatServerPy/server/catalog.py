"""动作与表情目录：从游戏资产中选出的固定候选，每项含中文名、简述与资源键。

资源名核对依据 UmaViewer_docs/verification/performance_catalog_dump.txt：
- action.asset / action.mini_asset 为 3d/motion 下的循环动作（normal / mini 体型）；
- face.asset 为 master.mdb 的 face_type_data.label；
- face.mini_asset 为 mini_face_type_data.label，由客户端换算 UV 偏移。

开关状态不写在本文件，存于 server.toml 的 [performance].disabled。
"""
from __future__ import annotations

import json
from pathlib import Path
from typing import Any

LIBRARY_FILE = Path(__file__).resolve().parent / "data" / "performance_library.json"
MAX_PER_KIND = 12

NORMAL = "3d/motion/event/body/type00/anm_eve_type00_"
MINI = "3d/motion/mini/event/body/type00/anm_min_eve_type00_"


def _entry(eid: str, name: str, kind: str, desc: str, asset: str, mini_asset: str) -> dict[str, str]:
    return {"id": eid, "name": name, "kind": kind, "desc": desc,
            "asset": asset, "mini_asset": mini_asset}


ENTRIES: list[dict[str, str]] = [
    # 动作（normal / mini 均有对应循环动作）
    _entry("act_hello", "打招呼", "action", "抬手轻快地问候，适合开场与主动搭话",
           NORMAL + "hello02_01_loop", MINI + "hello04_loop"),
    _entry("act_clap", "鼓掌", "action", "双手轻拍，表示称赞或为对方加油",
           NORMAL + "clap01_loop", MINI + "clap01_loop"),
    _entry("act_happy", "开心", "action", "小幅雀跃的欢喜动作",
           NORMAL + "happy01_loop", MINI + "happy03_loop"),
    _entry("act_laugh", "大笑", "action", "幅度较大的开怀动作",
           NORMAL + "laugh01_loop", MINI + "laugh02_loop"),
    _entry("act_good", "肯定", "action", "点头或握拳表示认可、没问题",
           NORMAL + "good01_loop", MINI + "good01_loop"),
    _entry("act_think", "思考", "action", "手抵下巴沉吟，适合回应问题",
           NORMAL + "think01_01_loop", MINI + "idea01_loop"),
    _entry("act_byebye", "告别", "action", "挥手道别或暂别",
           NORMAL + "byebye05_loop", MINI + "byebye08_loop"),
    _entry("act_bow", "鞠躬", "action", "微微欠身，用于致意或道谢",
           NORMAL + "bow01_loop", MINI + "bow02_loop"),
    _entry("act_gatts", "干劲十足", "action", "振作精神、鼓起气势",
           NORMAL + "gatts01_loop", MINI + "gatts03_loop"),
    _entry("act_idea", "灵光一闪", "action", "想到好点子时的恍然动作",
           NORMAL + "idea01_loop", MINI + "idea02_loop"),
    _entry("act_dance", "跳舞", "action", "轻快的原地舞步",
           NORMAL + "dance01_loop", MINI + "dance01_loop"),
    _entry("act_surprise", "吃了一惊", "action", "身体后仰的惊讶反应",
           NORMAL + "surprise01_loop", MINI + "surprise01_loop"),
    # 表情
    _entry("face_smile", "微笑", "face", "嘴角轻扬的温和笑容",
           "WaraiA", "WaraiA"),
    _entry("face_laugh", "开朗大笑", "face", "眯起眼睛的明亮笑容",
           "WaraiC", "WaraiC"),
    _entry("face_angry", "生气", "face", "眉眼收紧、带一点怒意",
           "IkariA", "IkariA"),
    _entry("face_sad", "难过", "face", "眉眼下垂的失落表情",
           "KanasiA", "KanasiA"),
    _entry("face_troubled", "困扰", "face", "皱眉为难、拿不定主意",
           "KomariA", "KomariA"),
    _entry("face_surprised", "惊讶", "face", "睁大眼睛吃了一惊",
           "OdorokiA", "OdorokiA"),
    _entry("face_wry", "苦笑", "face", "尴尬时单侧的苦笑",
           "KusyoAL", "KusyoA"),
    _entry("face_serious", "认真", "face", "目光专注、收敛笑意",
           "SeriousA", "KiriA"),
    _entry("face_sleepy", "困倦", "face", "闭上眼睛、昏昏欲睡",
           "EyeClose", "SleepA"),
    _entry("face_flustered", "慌张", "face", "手忙脚乱的慌乱神情",
           "OdorokiE", "HawawaA"),
    _entry("face_dizzy", "眩晕", "face", "眼神涣散、眼前发晕",
           "EyeHalfA", "GuruguruA"),
    _entry("face_blush", "脸红", "face", "双颊泛红的害羞样子",
           "CheekA_LR", "KusyoB"),
]

BY_ID = {e["id"]: e for e in ENTRIES}
DEFAULT_SELECTED = [e["id"] for e in ENTRIES]


class PerformanceCatalog:
    def __init__(self, store):
        self.store = store
        try:
            data = json.loads(LIBRARY_FILE.read_text(encoding="utf-8"))
            self.library: dict[str, dict] = {e["id"]: e for e in data["actions"] + data["faces"]}
        except (OSError, ValueError, KeyError):
            self.library = {}
        self.all_by_id: dict[str, dict] = dict(BY_ID)
        self.all_by_id.update(self.library)

    def selected(self) -> list[str]:
        ids = self.store.performance().get("selected", [])
        if not isinstance(ids, list) or not ids:
            return list(DEFAULT_SELECTED)
        return [x for x in dict.fromkeys(str(i) for i in ids) if x in self.all_by_id]

    def disabled(self) -> set[str]:
        return {str(x) for x in self.store.performance().get("disabled", [])}

    def items(self, enabled_only: bool = False) -> list[dict[str, Any]]:
        off = self.disabled()
        out = []
        for eid in self.selected():
            e = self.all_by_id.get(eid)
            if e is None:
                continue
            row = dict(e)
            row["enabled"] = eid not in off
            row["custom"] = eid not in BY_ID
            if enabled_only and not row["enabled"]:
                continue
            out.append(row)
        return out

    def enabled(self, kind: str) -> list[dict[str, str]]:
        return [e for e in self.items(True) if e["kind"] == kind]

    def enabled_count(self) -> dict[str, int]:
        return {k: len(self.enabled(k)) for k in ("action", "face")}

    def find(self, kind: str, name: str) -> dict[str, str] | None:
        name = (name or "").strip()
        for e in self.enabled(kind):
            if e["name"] == name:
                return e
        return None

    def library_page(self, kind: str, query: str, page: int, size: int) -> dict[str, Any]:
        sel = set(self.selected())
        off = self.disabled()
        q = (query or "").strip().lower()
        hits = [dict(e, in_settings=e["id"] in sel,
                     enabled=(e["id"] in sel and e["id"] not in off))
                for e in self.library.values()
                if (not kind or e["kind"] == kind)
                and (not q or q in e["name"].lower() or q in e["desc"].lower()
                     or q in e["family"].lower() or q in e["asset"].lower())]
        hits.sort(key=lambda x: x["id"])
        size = max(1, min(50, size))
        pages = max(1, (len(hits) + size - 1) // size)
        page = max(0, min(page, pages - 1))
        return {"items": hits[page * size:(page + 1) * size], "total": len(hits),
                "page": page, "pages": pages, "size": size, "kind": kind, "q": query or ""}

    def set_disabled(self, ids: list[str]) -> list[str]:
        """只保留目录中真实存在的 id，避免无效配置累积。"""
        clean = [x for x in dict.fromkeys(ids) if x in self.all_by_id]
        self.store.update_performance({"disabled": clean})
        return clean

    def toggle(self, eid: str, enabled: bool) -> dict[str, Any]:
        if eid not in self.selected():
            return {"ok": False, "reason": "该项不在设置页中"}
        if enabled and eid in self.disabled():
            counts = self.enabled_count()
            kind = self.all_by_id[eid]["kind"]
            if counts.get(kind, 0) >= MAX_PER_KIND:
                return {"ok": False, "reason":
                        f"{'动作' if kind == 'action' else '表情'}最多启用 {MAX_PER_KIND} 项，请先关闭其它项"}
        off = self.disabled()
        if enabled:
            off.discard(eid)
        else:
            off.add(eid)
        return {"ok": True, "disabled": self.set_disabled(sorted(off))}

    def add(self, eid: str) -> dict[str, Any]:
        if eid not in self.library:
            return {"ok": False, "reason": "资源不存在"}
        if eid in self.selected():
            return {"ok": False, "reason": "已在设置页中"}
        sel = self.selected() + [eid]
        self.store.update_performance({"selected": sel,
                                      "disabled": sorted(self.disabled() | {eid})})
        return {"ok": True, "disabled": sorted(self.disabled())}

    def remove(self, eid: str) -> dict[str, Any]:
        if eid not in self.selected():
            return {"ok": False, "reason": "该项不在设置页中"}
        if eid in BY_ID:
            return {"ok": False, "reason": "默认项不可移除"}
        self.store.update_performance({"selected": [x for x in self.selected() if x != eid],
                                      "disabled": sorted(self.disabled() - {eid})})
        return {"ok": True, "disabled": sorted(self.disabled())}
