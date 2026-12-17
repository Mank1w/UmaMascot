"""动作与表情目录：默认候选 12 动作 + 12 表情，每项含中文名、简述与资源键。

默认 24 项为针对特别周（1001）实际观感挑选的组合：动作全部有 Q 版 / 正常体型
两套循环资源，替换掉旧版中不适合该角色的动作。开关与增删状态不写在本文件，
存于 server.toml 的 [performance].selected / .disabled；不写 selected 即使用本
目录的默认组合，显式写 [] 表示全部移除。

资源名核对依据 UmaViewer_docs/verification/performance_catalog_dump.txt：
- action.asset / action.mini_asset 为 3d/motion 下的循环动作（normal / mini 体型）；
- face.asset 为 master.mdb 的 face_type_data.label；
- face.mini_asset 为 mini_face_type_data.label，由客户端换算 UV 偏移。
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
    # 动作：3 项原有候选 + 9 项从全量资源库挑选、Q 版可用的循环动作
    _entry("act_think", "思考", "action", "手抵下巴沉吟，适合回应问题",
           NORMAL + "think01_01_loop", MINI + "idea01_loop"),
    _entry("act_idea", "灵光一闪", "action", "想到好点子时的恍然动作",
           NORMAL + "idea01_loop", MINI + "idea02_loop"),
    _entry("act_surprise", "吃了一惊", "action", "身体后仰的惊讶反应",
           NORMAL + "surprise01_loop", MINI + "surprise01_loop"),
    _entry("lib_act_hello05", "打招呼 05", "action", "「打招呼」类动作 · 编号 hello05；Q 版可用",
           NORMAL + "hello05_loop", MINI + "hello04_loop"),
    _entry("lib_act_clap01", "鼓掌 01", "action", "「鼓掌」类动作 · 编号 clap01；Q 版可用",
           NORMAL + "clap01_loop", MINI + "clap01_loop"),
    _entry("lib_act_happy04", "开心 04", "action", "「开心」类动作 · 编号 happy04；Q 版可用",
           NORMAL + "happy04_loop", MINI + "happy05_loop"),
    _entry("lib_act_laugh10", "大笑 10", "action", "「大笑」类动作 · 编号 laugh10；Q 版可用",
           NORMAL + "laugh10_loop", MINI + "laugh21_loop"),
    _entry("lib_act_byebye06", "告别 06", "action", "「告别」类动作 · 编号 byebye06；Q 版可用",
           NORMAL + "byebye06_loop", MINI + "byebye08_loop"),
    _entry("lib_act_bow16", "鞠躬 16", "action", "「鞠躬」类动作 · 编号 bow16；Q 版可用",
           NORMAL + "bow16_loop", MINI + "bow02_loop"),
    _entry("lib_act_good02", "肯定 02", "action", "「肯定」类动作 · 编号 good02；Q 版可用",
           NORMAL + "good02_loop", MINI + "good01_loop"),
    _entry("lib_act_gatts06", "干劲 06", "action", "「干劲」类动作 · 编号 gatts06；Q 版可用",
           NORMAL + "gatts06_loop", MINI + "gatts04_loop"),
    _entry("lib_act_dance02", "跳舞 02", "action", "「跳舞」类动作 · 编号 dance02；Q 版可用",
           NORMAL + "dance02_loop", MINI + "dance13_loop"),
    # 表情：10 项原有候选 + 2 项从全量资源库挑选的基础表情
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
    _entry("lib_face_Base", "基础 · Base", "face", "「基础」类表情；仅正常体型",
           "Base", ""),
    _entry("lib_face_KusyoAL", "KusyoAL · KusyoAL", "face", "「KusyoAL」类表情；仅正常体型",
           "KusyoAL", ""),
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
        # 默认目录是权威：与全量资源库同 id 时以 ENTRIES 的定义为准。
        self.all_by_id: dict[str, dict] = dict(self.library)
        self.all_by_id.update(BY_ID)

    def selected(self) -> list[str]:
        """未写 selected（或值非法）→ 默认 24 项；显式写 [] → 用户已全部移除。"""
        ids = self.store.performance().get("selected")
        if ids is None or not isinstance(ids, list):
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
        # 已从设置页删掉的默认项也放回候选池，保证「×」删除后能从资源库加回。
        removed_defaults = {eid: dict(e, family="默认")
                            for eid, e in BY_ID.items() if eid not in sel}
        pool = {**self.library, **removed_defaults}
        hits = [dict(e, in_settings=e["id"] in sel,
                     enabled=(e["id"] in sel and e["id"] not in off))
                for e in pool.values()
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
        if eid not in self.library and eid not in BY_ID:
            return {"ok": False, "reason": "资源不存在"}
        if eid in self.selected():
            return {"ok": False, "reason": "已在设置页中"}
        sel = self.selected() + [eid]
        self.store.update_performance({"selected": sel,
                                      "disabled": sorted(self.disabled() | {eid})})
        return {"ok": True, "disabled": sorted(self.disabled())}

    def remove(self, eid: str) -> dict[str, Any]:
        """默认项与资源库项均可从设置页移除；移除后仍可从资源库重新添加。"""
        if eid not in self.selected():
            return {"ok": False, "reason": "该项不在设置页中"}
        self.store.update_performance({"selected": [x for x in self.selected() if x != eid],
                                      "disabled": sorted(self.disabled() - {eid})})
        return {"ok": True, "disabled": sorted(self.disabled())}
