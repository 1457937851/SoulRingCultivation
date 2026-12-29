#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""dev/gen_forge_docs.py —— 由 forge-schema.json 生成 docs/工坊参数表.md（单文件、模板内嵌、可 --check）。

真源链：src/Core/ForgeFieldMetaTable.cs（元数据表）
        → GateTool gen-forge-schema → dev/ai-schema-pack/forge-schema.json（本脚本只读它，不读 cs）
        → 本脚本 → docs/工坊参数表.md

设计要点
--------
1. **层名 → 中文节标题映射在本文件单源**（LAYER_TITLES）。层名闭集由该映射的键集定义：
   json 里出现未登记层、或登记层缺节 ⇒ 退出 1（Fail-Fast，绝不静默降级）。
2. **Fail-Fast**：渲染前先校验 json 结构不变量（field_count 与 layers 求和一致 / 层名闭集 /
   Select 必有枚举或目录引用 / 字段键齐全 / 控件词表已知），任一不满足即非零退出并给人话原因。
3. **不造第二套语义**：所有文案（中文名 / 默认 / 值域 / 显示条件 / 积分 / 备注 / 枚举）**逐字来自 json**，
   本脚本只做排版与「可选值」汇总，不翻译、不推算。
4. **确定性**：输出无时间戳、无 git HEAD、无随机序；节序与行序 = json 声明序。
5. **--check**：只渲染到内存，与磁盘 md 逐字节比对：一致 exit 0 / 不一致 exit 1（打印漂移行号并给人话修法）。
   CRLF→LF 归一后一致放行并提示（仓库 .gitattributes 已把该文件钉成 `text eol=lf`）。

用法
----
    python dev/gen_forge_docs.py            # 生成（写盘）
    python dev/gen_forge_docs.py --check    # 只读校验（Gate f-forge-docs）
    python dev/gen_forge_docs.py --check --root D:/path/to/repo
"""

from __future__ import annotations

import difflib
import io
import json
import os
import sys

# ---------------------------------------------------------------------------------------------
# 常量
# ---------------------------------------------------------------------------------------------

DOC = "工坊参数表.md"
JSON_REL = "dev/ai-schema-pack/forge-schema.json"

# 渲染用换行：仓库把该 md 钉成 `text eol=lf`（.gitattributes），生成器输出 LF 与之对齐，
# 无论本机 core.autocrlf 怎么设，checkout 出来都是 LF ⇒ Gate 的逐字节比对跨机器也成立。
NEWLINE = "\n"

# 层名 → 中文节标题（单源；键集即层名闭集，序即节序）
LAYER_TITLES = (
    ("common", "根层 · 通用参数"),
    ("target", "目标层"),
    ("trigger", "触发层"),
    ("delivery.common", "投送层 · 方式选择"),
    ("delivery.projectile", "投送层 · 投射物"),
    ("delivery.zone", "投送层 · 持续区域"),
    ("delivery.chain", "投送层 · 连锁跳转"),
    ("effect.common", "效果块 · 公共"),
    ("effect.apply_buff", "效果块 · 增益（apply_buff）"),
    ("effect.damage", "效果块 · 伤害（damage）"),
    ("effect.apply_debuff", "效果块 · 减益（apply_debuff）"),
    ("effect.dot", "效果块 · 持续伤害（dot）"),
    ("effect.heal_resource", "效果块 · 回复（heal_resource）"),
    ("effect.cleanse", "效果块 · 驱散（cleanse）"),
    ("effect.dash", "效果块 · 位移（dash）"),
    ("effect.ally_damage_share", "效果块 · 生命链接（ally_damage_share）"),
    ("effect.damage_redirect", "效果块 · 荆棘领域（damage_redirect）"),
    ("effect.summon", "效果块 · 召唤（summon）"),
    ("effect.teleport_targets", "效果块 · 传送目标（teleport_targets）"),
    ("passive", "被动层"),
)

# 控件线名 → 文档中文（与 ForgeControlKind 逐字对应；未知值即 Fail-Fast）
CONTROL_LABEL = {
    "Slider": "滑块",
    "Select": "下拉",
    "Toggle": "开关",
    "Number": "数值",
    "Text": "文本",
    "Composite": "复合",
    "Hidden": "系统自动（不渲染）",
}

# 属性分组线名 → 文档中文（与 ForgeStatGroup 逐字对应；未知值即 Fail-Fast）
STAT_GROUP_LABEL = {
    "damage": "伤害",
    "defense": "防御",
    "resource": "资源",
    "movement": "移动",
    "combat": "战斗机制",
}

# 计价线名 → 文档中文（与 ForgeStatPricing 逐字对应；未知值即 Fail-Fast）
STAT_PRICING_LABEL = {
    "percent": "百分比",
    "flat": "固定值",
    "oneshot": "一次性",
    "selector": "选择器",
    "unpriced": "未计价",
}

# 造型类别线名 → 文档中文（与 shape_kind 枚举 / shape_kind 行枚举词逐字对应；未知值即 Fail-Fast）
SHAPE_KIND_LABEL = {
    "crescent": "程序生成月牙",
    "vanilla": "原版投射物",
    "weapon": "武器模型",
}

# 目录引用（字段 catalog_ref）→ json 根级节名（片 2 三节；键集即目录闭集）
CATALOG_SECTIONS = {
    "shape": "shape_catalog",
}

# 字段键集（json 每字段节点必须齐全，防导出器悄悄改形状）
FIELD_KEYS = (
    "field", "label", "control", "default", "min", "max", "unit",
    "visible_when", "score_rule", "enum_values", "catalog_ref", "notes",
)

# 尾部「机制说明」节（设计 §九 拍板文案；脚本内常量，改文案 = 改这里再重生成）
MECHANICS = (
    ("无载体", (
        "效果不经过任何中间物，立刻生效。",
        "位移、自身增益、直接伤害、召唤都属于这一类。",
        "没有飞行过程、没有范围扩散、没有持续时间。",
    )),
    ("投射物", (
        "发射一个会飞的实体，飞行中命中才结算。",
        "弹数 > 1 时自动散开（每多 1 弹 +12°，上限 180°）。",
        "**判定球半径**决定能不能打到；**溅射半径**决定打到后波及多大。",
        "**溅射与穿透互斥**——弹要么炸开一片，要么贯穿一条线。",
    )),
    ("持续区域", (
        "在场上留一块区域，持续影响圈内目标。",
        "**触发模式**：持续领域（每跳结算一次）/ 触碰触发（有敌人进入就爆一次然后消失）。",
        "**位置由目标层决定**：圆形·自己 = 跟着你走；圆形·指定地点 = 固定在落点。",
        "**领域可随时手动关闭**。",
    )),
    ("造型与朝向", (
        "投射物造型分三族：程序生成月牙（6 种几何码）、原版投射物（44 种）、武器模型（78 种）。",
        "**武器模型挂网格朝向自动校正 −90°**（玩家无参数；原版投射物 0°，月牙沿用现有逻辑）。",
        "朝向校正只作用于**飞行 holder**；引导环绕期朝向由 orbit_facing 另定。",
    )),
    ("连锁跳转", (
        "击中第一个目标后，跳向附近的下一个敌人，逐跳传递。",
        "**伤害逐跳递减**：第 1 跳 100%、第 2 跳 85%……第 5 跳起固定 **40%**。",
        "**附近没有其他敌人会提前断链**（打单体 Boss 只有第 1 跳有效）。",
        "搜索范围填 0 会使用默认 8 米；跳跃间隔固定 **0.2 秒**。",
    )),
)


class DocGenError(Exception):
    """Fail-Fast：json 结构不变量失败。"""


def fail(msg):
    raise DocGenError(msg)


# ---------------------------------------------------------------------------------------------
# 文件与路径
# ---------------------------------------------------------------------------------------------


def repo_root():
    return os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir))


def read_text(path):
    if not os.path.isfile(path):
        fail("缺少文件：" + path)
    with io.open(path, "r", encoding="utf-8-sig", newline="") as f:
        return f.read()


def write_text(path, text):
    """按 LF 落盘、UTF-8 无 BOM（与 .gitattributes 的 `text eol=lf` 对齐）。"""
    data = text.replace("\r\n", "\n").replace("\n", NEWLINE)
    with io.open(path, "wb") as f:
        f.write(data.encode("utf-8"))


def as_bytes(text):
    return text.replace("\r\n", "\n").replace("\n", NEWLINE).encode("utf-8")


# ---------------------------------------------------------------------------------------------
# 载入 + 不变量
# ---------------------------------------------------------------------------------------------


def load_schema(root):
    path = os.path.join(root, *JSON_REL.split("/"))
    raw = read_text(path)
    try:
        schema = json.loads(raw)
    except ValueError as e:
        fail("json 解析失败（%s）：%s" % (JSON_REL, e))
    if not isinstance(schema, dict):
        fail("json 根节点不是对象：" + JSON_REL)
    return schema


def validate(schema):
    """渲染前的结构不变量（任一不满足 ⇒ 退出 1，不产出半成品文档）。"""
    for key in ("generator", "source", "field_count", "max_effect_blocks", "layers"):
        if key not in schema:
            fail("json 缺顶层键：%s" % key)
    if not isinstance(schema["layers"], list) or not schema["layers"]:
        fail("json layers 为空或不是数组")

    titles = dict(LAYER_TITLES)
    closed = set(titles.keys())

    seen_layers = []
    total = 0
    for layer_node in schema["layers"]:
        if not isinstance(layer_node, dict) or "layer" not in layer_node or "fields" not in layer_node:
            fail("layers 元素形状不符（需 layer + fields）：%r" % (layer_node,))
        layer = layer_node["layer"]
        if layer not in closed:
            fail("层名不在闭集内：%s（闭集 = 本脚本 LAYER_TITLES 的键集）" % layer)
        if layer in seen_layers:
            fail("层重复声明：%s" % layer)
        seen_layers.append(layer)

        fields = layer_node["fields"]
        if not isinstance(fields, list) or not fields:
            fail("层 %s 的字段列表为空" % layer)

        seen_fields = set()
        for f in fields:
            if not isinstance(f, dict):
                fail("层 %s 的字段节点不是对象" % layer)
            for key in FIELD_KEYS:
                if key not in f:
                    fail("层 %s 的字段 %r 缺键：%s" % (layer, f.get("field", "?"), key))
            name = f["field"]
            if not name:
                fail("层 %s 出现空字段名" % layer)
            if name in seen_fields:
                fail("层 %s 字段重复：%s" % (layer, name))
            seen_fields.add(name)

            control = f["control"]
            if control not in CONTROL_LABEL:
                fail("层 %s / %s 的控件未知：%r" % (layer, name, control))
            if control == "Select" and not f["enum_values"] and not f["catalog_ref"]:
                fail("层 %s / %s 是下拉但既无枚举也无目录引用" % (layer, name))
            if control == "Hidden" and not f["notes"]:
                fail("层 %s / %s 是隐藏字段但没有自动规则备注" % (layer, name))
        total += len(fields)

    validate_vocab_sections(schema)

    missing = closed.difference(seen_layers)
    if missing:
        fail("登记了节标题但 json 里没有该层：%s" % "、".join(sorted(missing)))
    if seen_layers != [name for name, _ in LAYER_TITLES]:
        fail("层序与 LAYER_TITLES 不一致（json 侧：%s）" % " / ".join(seen_layers))
    if schema["field_count"] != total:
        fail("field_count=%r 与 layers 求和=%d 不一致" % (schema["field_count"], total))


def validate_vocab_sections(schema):
    """片 2 三节（属性总表 / 造型目录 / 组合矩阵）的结构不变量。"""
    for key in ("stat_vocabulary", "shape_catalog", "target_delivery_matrix"):
        if key not in schema:
            fail("json 缺顶层节：%s（修法：GateTool gen-forge-schema 重生成）" % key)

    stats = schema["stat_vocabulary"]
    if not isinstance(stats, list) or not stats:
        fail("stat_vocabulary 为空或不是数组")
    seen = set()
    for e in stats:
        if not isinstance(e, dict):
            fail("stat_vocabulary 元素不是对象")
        for key in ("wire", "label", "group", "active", "passive", "pricing", "denominator", "notes"):
            if key not in e:
                fail("属性条目缺键 %s：%r" % (key, e.get("wire", "?")))
        if not e["wire"] or not e["label"]:
            fail("属性条目 wire/label 为空：%r" % (e,))
        if e["wire"] in seen:
            fail("属性重复：%s" % e["wire"])
        seen.add(e["wire"])
        if e["group"] not in STAT_GROUP_LABEL:
            fail("未知属性分组：%r（wire=%s）" % (e["group"], e["wire"]))
        if e["pricing"] not in STAT_PRICING_LABEL:
            fail("未知计价类：%r（wire=%s）" % (e["pricing"], e["wire"]))
        if e["pricing"] in ("selector", "unpriced"):
            if e["denominator"] is not None:
                fail("选择器/未计价属性不许有分母：%s" % e["wire"])
        elif e["denominator"] is None:
            fail("百分比/固定值/一次性属性缺分母：%s" % e["wire"])

    shapes = schema["shape_catalog"]
    if not isinstance(shapes, list) or not shapes:
        fail("shape_catalog 为空或不是数组")
    seen_wire = {}
    for e in shapes:
        if not isinstance(e, dict):
            fail("shape_catalog 元素不是对象")
        for key in ("kind", "wire", "label", "source_ref", "orientation_fix_deg"):
            if key not in e:
                fail("造型条目缺键 %s：%r" % (key, e.get("wire", "?")))
        if e["kind"] not in SHAPE_KIND_LABEL:
            fail("未知造型类别：%r" % e["kind"])
        if not e["wire"] or not e["label"] or not e["source_ref"]:
            fail("造型条目 wire/label/source_ref 为空：%r" % (e,))
        if e["wire"] in seen_wire:
            fail("造型 wire 重复（跨类别）：%s（%s / %s）" % (e["wire"], seen_wire[e["wire"]], e["kind"]))
        seen_wire[e["wire"]] = e["kind"]

    matrix = schema["target_delivery_matrix"]
    for key in ("targets", "deliveries", "blocked"):
        if key not in matrix:
            fail("target_delivery_matrix 缺键：%s" % key)
    if not matrix["targets"] or not matrix["deliveries"]:
        fail("矩阵 targets/deliveries 为空")
    for b in matrix["blocked"]:
        if not isinstance(b, dict) or not b.get("target") or not b.get("delivery") or not b.get("reason"):
            fail("禁格条目形状不符：%r" % (b,))
        if b["target"] not in matrix["targets"]:
            fail("禁格目标不在 targets 内：%s" % b["target"])
        if b["delivery"] not in matrix["deliveries"]:
            fail("禁格投送不在 deliveries 内：%s" % b["delivery"])


# ---------------------------------------------------------------------------------------------
# 渲染
# ---------------------------------------------------------------------------------------------


def fmt_num(v):
    if isinstance(v, bool):  # bool 是 int 子类，显式挡掉
        return str(v)
    if isinstance(v, float) and v.is_integer():
        return str(int(v))
    return str(v)


def fmt_range(f):
    lo, hi, unit = f["min"], f["max"], f["unit"] or ""
    if lo is not None and hi is not None:
        body = "%s~%s" % (fmt_num(lo), fmt_num(hi))
    elif lo is not None:
        body = "≥%s" % fmt_num(lo)
    elif hi is not None:
        body = "≤%s" % fmt_num(hi)
    else:
        return "—"
    if unit:
        body += " " + unit
    return body


def build_catalogs(schema):
    """目录引用 → (wire → 目录条目, 条数)；只认 CATALOG_SECTIONS 声明的三节之一。"""
    catalogs = {}
    for ref, section in CATALOG_SECTIONS.items():
        entries = schema[section]
        by_wire = {}
        for e in entries:
            by_wire[e["wire"]] = e
        catalogs[ref] = (by_wire, len(entries))
    return catalogs


def fmt_default(f, catalogs):
    if f["control"] == "Hidden" and f["default"] is None:
        return "系统自动"
    if f["default"] is None:
        return "—（必填）"
    if f["default"] == "":
        return "空"
    ref = f["catalog_ref"]
    if f["control"] == "Select" and ref:
        # 目录类下拉的缺省值是**目录 wire**，文档必须渲染中文（禁裸露 wire）
        by_wire, _n = catalogs[ref]
        entry = by_wire.get(f["default"])
        if entry is None:
            fail("层 %s / %s 的缺省值 %r 不在目录 %s 内（目录缺少该 wire）"
                 % (f.get("layer", "?"), f["field"], f["default"], ref))
        return "%s (%s)" % (entry["label"], entry["wire"])
    return f["default"]


def fmt_control(f):
    label = CONTROL_LABEL[f["control"]]
    if f["control"] == "Select" and f["enum_values"]:
        return "%s（%d 选 1）" % (label, len(f["enum_values"]))
    if f["control"] == "Select" and f["catalog_ref"]:
        return "%s（目录：%s）" % (label, f["catalog_ref"])
    return label


def fmt_notes(f, catalogs):
    parts = []
    enums = f["enum_values"] or []
    if enums:
        parts.append("可选项：" + " / ".join("%s（%s）" % (e["wire"], e["label"]) for e in enums))
    if f["catalog_ref"]:
        by_wire, n = catalogs[f["catalog_ref"]]
        parts.append("取值目录：%s（%d 项，见文末「造型目录」节）" % (f["catalog_ref"], n))
    if f["notes"]:
        parts.append(f["notes"])
    return "；".join(parts) if parts else "—"


def cell(v):
    s = "" if v is None else str(v)
    s = s.replace("\r\n", " ").replace("\n", " ").replace("|", "\\|")
    return s.strip()


def md_table(headers, rows):
    lines = ["| " + " | ".join(headers) + " |", "|" + "|".join(["---"] * len(headers)) + "|"]
    for row in rows:
        lines.append("| " + " | ".join(cell(c) for c in row) + " |")
    return "\n".join(lines)


def fmt_denominator(e):
    pricing = e["pricing"]
    den = e["denominator"]
    if pricing in ("selector", "unpriced"):
        return "—"
    if pricing == "oneshot":
        return "%s/次" % fmt_num(den)
    return fmt_num(den)


def render_stat_vocabulary(schema, out):
    """属性总表（56 行）：wire / 中文 / 分组 / 主动 / 被动 / 计价 / 分母 / 备注。"""
    out.append("## 属性总表")
    out.append("")
    out.append("> 本表是属性注解层的**唯一真源**（分组 / 中文 / 暴露范围 / 计价类 / 缺省分母）；"
               "计件分母是 Core 缺省值，服主改配置属积分引擎片。主动 / 被动两列标记该属性出现在哪个下拉；"
               "两列均为「不暴露」的行 wire 仍合法，只是不进工坊下拉（原因见备注）。")
    out.append("")
    rows = []
    for e in schema["stat_vocabulary"]:
        hidden = (not e["active"]) and (not e["passive"])
        rows.append((
            "`%s`" % e["wire"],
            e["label"],
            STAT_GROUP_LABEL[e["group"]],
            "不暴露" if hidden else ("✓" if e["active"] else "—"),
            "不暴露" if hidden else ("✓" if e["passive"] else "—"),
            STAT_PRICING_LABEL[e["pricing"]],
            fmt_denominator(e),
            e["notes"] if e["notes"] else "—",
        ))
    out.append(md_table(("属性 wire", "中文", "分组", "主动", "被动", "计价", "分母", "备注"), rows))
    out.append("")


def fmt_orientation(v):
    if v is None:
        return "—（沿用现有逻辑）"
    return "%s°" % fmt_num(v)


def render_shape_catalog(schema, out):
    """造型目录（128 行，按族三表）：类别 / 造型 wire / 中文 / 朝向校正。"""
    out.append("## 造型目录")
    out.append("")
    out.append("> 「朝向校正」只用于投射物**飞行 holder** 的挂网格姿态（元数据登记，运行时消费在片 4）；"
               "引导环绕期朝向另由 orbit_facing 决定，不适用本列。个别 prefab 的特例角待端内目检后补登记。")
    out.append("")
    by_kind = {}
    for e in schema["shape_catalog"]:
        by_kind.setdefault(e["kind"], []).append(e)
    for kind in ("crescent", "vanilla", "weapon"):
        entries = by_kind.get(kind)
        if not entries:
            fail("造型目录缺类别：%s" % kind)
        out.append("### %s（%d 项）" % (SHAPE_KIND_LABEL[kind], len(entries)))
        out.append("")
        rows = [(
            SHAPE_KIND_LABEL[kind],
            "`%s`" % e["wire"],
            e["label"],
            fmt_orientation(e["orientation_fix_deg"]),
        ) for e in entries]
        out.append(md_table(("类别", "造型 wire", "中文", "朝向校正"), rows))
        out.append("")


def label_map(schema, layer, field):
    """从 json 的层枚举取 wire → 中文（禁在本脚本里另写第二份中文表）。"""
    for layer_node in schema["layers"]:
        if layer_node["layer"] != layer:
            continue
        for f in layer_node["fields"]:
            if f["field"] == field:
                return dict((e["wire"], e["label"]) for e in f["enum_values"])
    fail("json 缺层字段枚举：%s / %s" % (layer, field))


def render_target_delivery_matrix(schema, out):
    """目标 × 投送组合矩阵（7×4）：✅ 可用 / 🔴 禁用 + 禁因。"""
    matrix = schema["target_delivery_matrix"]
    targets = matrix["targets"]
    deliveries = matrix["deliveries"]
    target_label = label_map(schema, "target", "kind")
    delivery_label = label_map(schema, "delivery.common", "kind")
    blocked = set((b["target"], b["delivery"]) for b in matrix["blocked"])

    out.append("## 目标×投送组合矩阵")
    out.append("")
    out.append("> %d 个目标 × %d 种投送 = %d 格：**%d 格可用 / %d 格禁用**。"
               "矩阵是目标态规则（lint 黄与面板下拉过滤在片 3/5 接入），不是现役行为描述。"
               % (len(targets), len(deliveries), len(targets) * len(deliveries),
                  len(targets) * len(deliveries) - len(blocked), len(blocked)))
    out.append("")
    headers = ["目标 \\ 投送"] + ["%s（%s）" % (delivery_label[d], d) for d in deliveries]
    rows = []
    for t in targets:
        row = ["%s（%s）" % (target_label[t], t)]
        for d in deliveries:
            row.append("🔴" if (t, d) in blocked else "✅")
        rows.append(tuple(row))
    out.append(md_table(tuple(headers), rows))
    out.append("")
    out.append("**禁用格与原因**：")
    out.append("")
    for b in matrix["blocked"]:
        out.append("- %s（%s）× %s（%s）：%s"
                   % (target_label[b["target"]], b["target"],
                      delivery_label[b["delivery"]], b["delivery"], b["reason"]))
    out.append("")


HEADERS = ("参数", "中文", "控件", "默认", "范围", "显示条件", "积分", "备注")


def render(schema):
    out = []
    out.append("# 工坊参数表（自动生成，勿手改）")
    out.append("")
    out.append("生成源：src/Core/ForgeFieldMetaTable.cs → dev/ai-schema-pack/forge-schema.json")
    out.append("校验：python dev/gen_forge_docs.py --check")
    out.append("")
    out.append("> 本表描述的是**重构后五层模型的目标态参数面**（设计定稿），不是现役 v3 字段的镜像；"
               "两表并存，迁移属片 3。全表 %d 个参数、%d 个层；效果块数上限 %d。"
               % (schema["field_count"], len(schema["layers"]), schema["max_effect_blocks"]))
    out.append(">")
    out.append("> 「显示条件」列语法：`字段 op 值`、`字段 in [值1,值2]`、可用 `&&` 串联；"
               "无限定层名时表示同层字段，`层名.字段` 为跨层引用。「总是」= 无条件显示。")
    out.append("")

    catalogs = build_catalogs(schema)
    titles = dict(LAYER_TITLES)
    for layer_node in schema["layers"]:
        layer = layer_node["layer"]
        out.append("## " + titles[layer])
        out.append("")
        rows = []
        for f in layer_node["fields"]:
            rows.append((
                "`%s`" % f["field"],
                f["label"],
                fmt_control(f),
                fmt_default(f, catalogs),
                fmt_range(f),
                f["visible_when"] if f["visible_when"] else "总是",
                f["score_rule"] if f["score_rule"] else "—",
                fmt_notes(f, catalogs),
            ))
        out.append(md_table(HEADERS, rows))
        out.append("")

    render_stat_vocabulary(schema, out)
    render_shape_catalog(schema, out)
    render_target_delivery_matrix(schema, out)

    out.append("## 机制说明")
    out.append("")
    for name, bullets in MECHANICS:
        out.append("### " + name)
        out.append("")
        for line in bullets:
            out.append("- " + line)
        out.append("")

    return "\n".join(out).rstrip("\n") + "\n"


# ---------------------------------------------------------------------------------------------
# 入口
# ---------------------------------------------------------------------------------------------


def diff_lines(expected, actual, limit=20):
    exp = expected.decode("utf-8").split("\n")
    act = actual.decode("utf-8").split("\n")
    hits = []
    sm = difflib.SequenceMatcher(None, act, exp, autojunk=False)
    for tag, i1, i2, _j1, _j2 in sm.get_opcodes():
        if tag == "equal":
            continue
        for n in range(i1, min(i2, i1 + 3)):
            hits.append(n + 1)
        if not (i2 > i1):
            hits.append(i1 + 1)
        if len(hits) >= limit:
            break
    uniq = []
    for n in sorted(set(hits)):
        if n not in uniq:
            uniq.append(n)
    return uniq[:limit], len(exp) - 1, len(act) - 1


def main(argv):
    # Windows 控制台默认 GBK：把不可编码字符降级为 '?'，避免「报告本身把门禁崩掉」。
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(errors="replace")
        except (AttributeError, ValueError):
            pass

    root = repo_root()
    check = False
    i = 0
    while i < len(argv):
        arg = argv[i]
        if arg == "--check":
            check = True
        elif arg == "--root":
            i += 1
            if i >= len(argv):
                sys.stderr.write("--root 需要一个路径\n")
                return 2
            root = argv[i]
        elif arg in ("-h", "--help"):
            sys.stdout.write(__doc__ or "")
            return 0
        else:
            sys.stderr.write("未知参数：%s（可用：--check / --root <repo>）\n" % arg)
            return 2
        i += 1

    try:
        schema = load_schema(root)
        validate(schema)
    except DocGenError as e:
        sys.stderr.write("FAIL 工坊参数不变量校验未通过：%s\n" % e)
        return 1

    text = render(schema)
    path = os.path.join(root, "docs", DOC)

    if not check:
        old = None
        if os.path.isfile(path):
            with io.open(path, "rb") as f:
                old = f.read()
        new = as_bytes(text)
        if old == new:
            sys.stdout.write("skip（零 diff）：docs/%s\n" % DOC)
            return 0
        write_text(path, text)
        sys.stdout.write("write：docs/%s\n" % DOC)
        return 0

    if not os.path.isfile(path):
        sys.stderr.write("FAIL docs/%s 不存在（先跑：python dev/gen_forge_docs.py）\n" % DOC)
        return 1
    with io.open(path, "rb") as f:
        actual = f.read()
    expected = as_bytes(text)
    if actual == expected:
        sys.stdout.write("OK docs/%s（逐字节一致，%d 行）\n" % (DOC, expected.count(b"\n")))
        return 0
    # 换行符差异不算不同步（autocrlf 机器可检出 CRLF）：先按 LF 归一再比一次。
    if actual.replace(b"\r\n", b"\n") == expected.replace(b"\r\n", b"\n"):
        sys.stdout.write("OK docs/%s（仅换行符不同，已按 LF 归一后一致；建议跑一次生成器对齐 eol）\n" % DOC)
        return 0

    lines_hit, exp_n, act_n = diff_lines(expected, actual)
    sys.stderr.write("FAIL docs/%s 与 forge-schema.json 不一致（生成 %d 行 / 磁盘 %d 行），"
                     "漂移行号（磁盘侧）：%s\n"
                     % (DOC, exp_n, act_n, ",".join(str(n) for n in lines_hit)))
    sys.stderr.write("     修法：python dev/gen_forge_docs.py（重新生成）。"
                     "若手工改过该文件，请改生成器模板或 src/Core/ForgeFieldMetaTable.cs"
                     "（改表后先跑 GateTool gen-forge-schema）。\n")
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
