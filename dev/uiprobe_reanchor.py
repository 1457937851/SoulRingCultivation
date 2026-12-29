#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""uiprobe 锚重排工具（src 锚 = `src/Xxx.cs:<行号>` 编译期常量）。

## 为什么需要它

`src/Core/UiProbeCatalog.cs` 里每条元素条目的 `Src` 字段写的是「宿主文件第 N 行」，
由 `tests/UiProbeWiringLockTests.cs` 的 `AssertFileCoversCatalog` 逐条断言「该行正文
含创建调用 token」。行号是编译期常量 ⇒ **宿主类内任何增删行都会让其后所有锚整体
偏移**，测试只会报「src 锚不含创建调用」，不会告诉后来者该怎么修。

历史上（2026-12-07 换皮片 1′）为绕开这个枷锁，被迫采用「废方法不删 + 新逻辑塞类外」。
本脚本把「重排」变成一条命令，枷锁即解。

## 用法

    # 体检（只读）：逐条验证锚行是否仍含创建调用 token；额外校验同锚共享白名单同步
    python dev/uiprobe_reanchor.py --check

    # 重排（写盘）：以「改面板之前的提交」为基线，按行 diff 把锚搬到改后的行
    python dev/uiprobe_reanchor.py --apply --base HEAD
    python dev/uiprobe_reanchor.py --apply --base 4d90dc72 --dry-run

`--base` 语义：**改面板之前的那个提交**（改了多个提交就取最早那个）。脚本用
`git show <base>:<file>` 取旧文本，与当前工作区文本做逐行 diff，得到「旧行号 →
新行号」映射：

  * 纯插入/删除区段之间 → 整体平移（精确，语义不动）；
  * 锚落在被改写/删除的区段 → 退化为「邻近创建行」重定位（同文件里按「与旧行
    文本相似度 + 距离」打分取最优）；
  * 任何无法保证「新锚行确实含创建 token」的锚 → **一律拒绝写盘并报出来**，
    交人工裁决（脚本绝不静默把锚指到不含创建调用的行）。

写盘范围（三处，全部跟同一份行映射走）：
  1. `src/Core/UiProbeCatalog.cs` 的 210 条锚（唯一真源；以 `--check` 实跑输出为准，禁信旧快照数字）；
  2. `tests/UiProbeWiringLockTests.cs` 的 `SameSrcSharedGroups` 白名单 src
     （与目录锚逐字全等，不同步就红「同面板两条条目共用一个未登记的 src 锚」）；
  3. 其他 `src/`、`tests/` 下**恰好等于某个旧目录锚**的字面量（如变异 M35 引用的
     `forge.template{i}` 锚）。刻意写错的变异锚（如 M21 的 `CraftingTabHost.cs:521`）
     不等于任何目录锚 ⇒ 不会被误改。

幂等：`--apply` 先体检，锚已全绿就报「无需重排」直接退场，绝不二次平移。

退出码：0 = 就绪 / 1 = 有锚待修或无法自动重排 / 2 = 用法或环境错误。
"""

from __future__ import print_function

import argparse
import codecs
import difflib
import io
import os
import re
import subprocess
import sys

CATALOG_REL = "src/Core/UiProbeCatalog.cs"
LOCK_REL = "tests/UiProbeWiringLockTests.cs"

# 锚字面形：src/<相对路径>.cs:<行号>（不吞后面多一位数字，避免 :341 吃到 :3415）
ANCHOR_RE = re.compile(r"(src/[A-Za-z0-9_./\-]+\.cs):(\d+)(?!\d)")
TOKEN_ARRAY_START = "string[] CreationTokens"
GROUP_RE = re.compile(r'new\s+SameSrcGroup\(\s*"([^"]+)"\s*,\s*"(src/[^"]+)"\s*,\s*new\s*\[\s*\]\s*\{(.*?)\}\s*\)', re.S)
QUOTED_RE = re.compile(r'"((?:[^"\\]|\\.)*)"')


# ---------------------------------------------------------------------------------------------
# 基础设施
# ---------------------------------------------------------------------------------------------

def force_utf8_stdout():
    """Windows 控制台默认 GBK，中文/符号会 UnicodeEncodeError ⇒ 统一按 UTF-8 输出。"""
    try:
        if hasattr(sys.stdout, "buffer"):
            sys.stdout = codecs.getwriter("utf-8")(sys.stdout.buffer, "replace")
    except Exception:
        pass


def repo_root():
    return os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def read_raw(path):
    """原样读（保留 BOM 与 CRLF），返回 (text, had_bom)。"""
    with open(path, "rb") as f:
        data = f.read()
    had_bom = data.startswith(codecs.BOM_UTF8)
    if had_bom:
        data = data[len(codecs.BOM_UTF8):]
    return data.decode("utf-8", "strict"), had_bom


def write_raw(path, text, had_bom):
    data = text.encode("utf-8")
    if had_bom:
        data = codecs.BOM_UTF8 + data
    with open(path, "wb") as f:
        f.write(data)


def split_lines(text):
    """只按 \\n 切（与 C# 测试里的 text.Split('\\n') 同口径，行号 1 基）。

    额外去掉行尾 \\r：本仓 `core.autocrlf=true`，git blob 存 LF、工作区是 CRLF，
    不做这步规范化会让「旧文本 vs 新文本」逐行全不相等 ⇒ 行映射退化成 positional。
    """
    raw = text.split("\n")
    return [l[:-1] if l.endswith("\r") else l for l in raw]


def creation_tokens(root):
    """从接线锁原文解析 CreationTokens（单一真源：锁与工具永远同一套判据）。"""
    text, _ = read_raw(os.path.join(root, LOCK_REL))
    start = text.find(TOKEN_ARRAY_START)
    if start < 0:
        raise SystemExit("解析失败：%s 里找不到 `%s`" % (LOCK_REL, TOKEN_ARRAY_START))
    end = text.find("};", start)
    if end < 0:
        raise SystemExit("解析失败：CreationTokens 数组没有 `};` 收尾")
    return [m.group(1) for m in QUOTED_RE.finditer(text[start:end])]


def has_creation(line, tokens):
    if line is None:
        return False
    for t in tokens:
        if t in line:
            return True
    return False


def git_show(root, rev, rel):
    """取 <rev>:<rel> 原文；失败返回 None（该提交里没有这个文件）。"""
    try:
        out = subprocess.check_output(
            ["git", "-C", root, "show", "%s:%s" % (rev, rel)],
            stderr=subprocess.STDOUT,
        )
    except subprocess.CalledProcessError:
        return None
    return out.decode("utf-8-sig", "replace")


# ---------------------------------------------------------------------------------------------
# 行映射与重定位
# ---------------------------------------------------------------------------------------------

def build_line_map(old_lines, new_lines):
    """旧行下标(0基) → 新行下标(0基)；被删除的旧行得到 None。"""
    mapping = [None] * len(old_lines)
    sm = difflib.SequenceMatcher(None, old_lines, new_lines, autojunk=False)
    for tag, i1, i2, j1, j2 in sm.get_opcodes():
        if tag in ("equal", "replace"):
            span = min(i2 - i1, j2 - j1)
            for k in range(span):
                mapping[i1 + k] = j1 + k
        # insert：old 侧无行；delete：保持 None
    return mapping


def nearest_creation(new_lines, tokens, old_line_text, guess_idx, window=400):
    """在 new_lines 里重定位「最可能是同一创建点」的行（0 基）。返回 (idx, score)。"""
    old = (old_line_text or "").strip()
    best_idx, best_score = None, -1.0
    lo = 0 if window is None else max(0, guess_idx - window)
    hi = len(new_lines) if window is None else min(len(new_lines), guess_idx + window)
    for i in range(lo, hi):
        line = new_lines[i]
        if not has_creation(line, tokens):
            continue
        ratio = difflib.SequenceMatcher(None, old, line.strip()).ratio() if old else 0.0
        dist_pen = min(0.35, abs(i - guess_idx) / float(max(1, window)) * 0.35)
        score = ratio - dist_pen
        if score > best_score:
            best_idx, best_score = i, score
    return best_idx, best_score


def collect_anchors(text):
    """返回 [{file, line, span}]，按出现顺序（span 用于原位改写）。"""
    return [{"file": m.group(1), "line": int(m.group(2)), "span": m.span()} for m in ANCHOR_RE.finditer(text)]


# ---------------------------------------------------------------------------------------------
# 体检
# ---------------------------------------------------------------------------------------------

def catalog_lines(root):
    text, _ = read_raw(os.path.join(root, CATALOG_REL))
    return split_lines(text)


def collect_check(root, tokens):
    """对当前工作区逐条验证锚行含创建 token。返回 (anchors, bad, file_count)。"""
    text, _ = read_raw(os.path.join(root, CATALOG_REL))
    anchors = collect_anchors(text)
    cache, bad = {}, []
    for a in anchors:
        rel = a["file"]
        if rel not in cache:
            path = os.path.join(root, rel.replace("/", os.sep))
            cache[rel] = split_lines(read_raw(path)[0]) if os.path.isfile(path) else None
        lines = cache[rel]
        if lines is None:
            bad.append((a, "宿主文件不存在"))
            continue
        n = a["line"]
        if n < 1 or n > len(lines):
            bad.append((a, "锚行越界（文件共 %d 行）" % len(lines)))
            continue
        if not has_creation(lines[n - 1], tokens):
            idx, _ = nearest_creation(lines, tokens, None, n - 1, window=200)
            hint = ("最近创建行：:%d（%s）" % (idx + 1, lines[idx].strip()[:60])) if idx is not None \
                else "附近 200 行内无创建行"
            bad.append((a, "锚行不含创建调用（%s）" % hint))
    return anchors, bad, len(cache)


def group_sync_issues(root, tokens):
    """校验 SameSrcSharedGroups 白名单与目录锚同步（不同步 ⇒ 接线锁报「未登记的 src 锚」）。"""
    lock_path = os.path.join(root, LOCK_REL)
    lock_text, _ = read_raw(lock_path)
    cat_text, _ = read_raw(os.path.join(root, CATALOG_REL))
    # 目录：key → Src
    by_key = {}
    for m in re.finditer(r'(?:AddFixed|AddFamily)\(list,\s*"([^"]+)"(.*?)\);', cat_text, re.S):
        srcs = ANCHOR_RE.findall(m.group(2))
        if srcs:
            by_key[m.group(1)] = "%s:%s" % (srcs[-1][0], srcs[-1][1])
    # 行拼装形：AddFamily 的 src 在参数列表里（上面的正则已覆盖）；补 AddFixed 无 src 的情况不用管。
    issues = []
    for m in GROUP_RE.finditer(lock_text):
        panel, src, body = m.group(1), m.group(2), m.group(3)
        keys = [k for k in QUOTED_RE.findall(body)]
        actual = []
        for k in keys:
            actual.append((k, by_key.get(k)))
        wrong = [(k, s) for k, s in actual if s is not None and s != src]
        if wrong:
            issues.append((panel, src, wrong))
    return issues


def check(root, tokens):
    anchors, bad, file_count = collect_check(root, tokens)
    issues = group_sync_issues(root, tokens)
    print("uiprobe 锚体检：%d 条锚 / %d 个宿主文件 / 锚失败 %d 条 / 白名单失同步 %d 组"
          % (len(anchors), file_count, len(bad), len(issues)))
    for a, why in bad:
        print("  \u2717 %s:%d  [%s]" % (a["file"], a["line"], why))
    for panel, src, wrong in issues:
        print("  \u2717 SameSrcSharedGroups(%s, %s) 与目录锚不一致：" % (panel, src))
        for k, s in wrong[:6]:
            print("      %s → 目录锚 %s" % (k, s))
    if bad or issues:
        print("")
        print("修复：python dev/uiprobe_reanchor.py --apply --base <改面板前的提交>")
        print("（改了多个提交就取最早那个；脚本按行 diff 精确平移，改不动的会报出来交人工）")
        return 1
    print("\u2713 全部锚行仍含创建调用 token，共享白名单与目录一致")
    return 0


# ---------------------------------------------------------------------------------------------
# 重排
# ---------------------------------------------------------------------------------------------

def plan(root, base_rev, tokens):
    catalog_text, _ = read_raw(os.path.join(root, CATALOG_REL))
    anchors = collect_anchors(catalog_text)

    per_file = {}
    for rel in sorted(set(a["file"] for a in anchors)):
        new_path = os.path.join(root, rel.replace("/", os.sep))
        if not os.path.isfile(new_path):
            per_file[rel] = {"error": "宿主文件不存在：%s" % rel}
            continue
        new_lines = split_lines(read_raw(new_path)[0])
        old_text = git_show(root, base_rev, rel) if base_rev else None
        if old_text is None:
            per_file[rel] = {"new_lines": new_lines, "mapping": None, "old_lines": None,
                             "note": "基线 %s 里没有该文件" % base_rev}
        else:
            old_lines = split_lines(old_text)
            per_file[rel] = {"new_lines": new_lines, "old_lines": old_lines,
                             "mapping": build_line_map(old_lines, new_lines)}

    results = []
    for a in anchors:
        rel, old_no = a["file"], a["line"]
        info = per_file.get(rel, {})
        if "error" in info:
            results.append(dict(a, new=None, status="error", detail=info["error"]))
            continue
        new_lines, mapping, old_lines = info["new_lines"], info.get("mapping"), info.get("old_lines")
        if old_lines is not None and (old_no < 1 or old_no > len(old_lines)):
            results.append(dict(a, new=None, status="error",
                                detail="基线里没有第 %d 行（该文件共 %d 行）" % (old_no, len(old_lines))))
            continue

        old_text_line = old_lines[old_no - 1] if old_lines is not None else None
        guess = mapping[old_no - 1] if (mapping is not None and old_no - 1 < len(mapping)) else None

        # ① 映射到的就是同一行（文本一致 + 含创建 token）⇒ 精确平移
        if guess is not None and has_creation(new_lines[guess], tokens) and \
                (old_text_line is None or new_lines[guess].strip() == old_text_line.strip()):
            results.append(dict(a, new=guess + 1,
                                status="shift" if guess + 1 != old_no else "same", detail=""))
            continue
        if mapping is None and 1 <= old_no <= len(new_lines) and has_creation(new_lines[old_no - 1], tokens):
            results.append(dict(a, new=old_no, status="same", detail=""))
            continue

        # ② 退化：邻近创建行重定位
        anchor_guess = guess if guess is not None else min(max(0, old_no - 1), len(new_lines) - 1)
        idx, score = nearest_creation(new_lines, tokens, old_text_line, anchor_guess)
        if idx is not None and score >= 0.30:
            results.append(dict(a, new=idx + 1, status="fuzzy",
                                detail="相似度 %.2f（旧行：%s）" % (score, (old_text_line or "").strip()[:60])))
            continue

        # ③ 新登记的锚（本片手写的新控件）：基线同位置没有对应创建行、但**当前值本身就对**
        # （指向真创建行）⇒ 沿用，不拖回旧位置。典型场景：新加两枚按钮→顺手写成当前行号，
        # 而基线里那两行是别的代码（相似度≈0）——若当成 unresolved 报错，每次加新控件都得手改工具返回值。
        if 1 <= old_no <= len(new_lines) and has_creation(new_lines[old_no - 1], tokens):
            results.append(dict(a, new=old_no, status="kept",
                                detail="新锚（基线同位置无对应创建行，沿用当前值）"))
            continue

        results.append(dict(a, new=None, status="unresolved",
                            detail="找不到可信的创建行（最佳候选：%s，相似度 %.2f）"
                                   % ("第 %d 行" % (idx + 1) if idx is not None else "无", score)))
    return catalog_text, results


def sync_other_files(root, old_to_new):
    """把 `src/`、`tests/` 下**恰好等于某个旧目录锚**的字面量跟着改（白名单/M35 等）。"""
    if not old_to_new:
        return []
    hits = []
    for base_dir in ("src", "tests"):
        for dirpath, _dirnames, filenames in os.walk(os.path.join(root, base_dir)):
            for fn in filenames:
                if not fn.endswith(".cs"):
                    continue
                path = os.path.join(dirpath, fn)
                rel = os.path.relpath(path, root).replace(os.sep, "/")
                if rel == CATALOG_REL:
                    continue
                text, had_bom = read_raw(path)
                count = [0]

                def repl(m):
                    old = "%s:%s" % (m.group(1), m.group(2))
                    if old in old_to_new:
                        count[0] += 1
                        return old_to_new[old]
                    return m.group(0)

                patched = ANCHOR_RE.sub(repl, text)
                if count[0]:
                    write_raw(path, patched, had_bom)
                    hits.append((rel, count[0]))
    return hits


def apply(root, base_rev, tokens, dry_run):
    catalog_path = os.path.join(root, CATALOG_REL)

    # 幂等守卫：锚已全绿 ⇒ 已重排过（或本次改动没动行号），再跑会把已平移的锚二次平移。
    anchors_now, bad_now, _ = collect_check(root, tokens)
    if not bad_now and not group_sync_issues(root, tokens):
        print("uiprobe 锚重排（base=%s）：当前 %d 条锚全部就绪 \u21d2 无需重排（不改盘）"
              % (base_rev, len(anchors_now)))
        return 0

    catalog_text, results = plan(root, base_rev, tokens)
    unresolved = [r for r in results if r["status"] in ("unresolved", "error")]
    changed = [r for r in results if r["status"] in ("shift", "fuzzy") and r["new"] != r["line"]]
    same = [r for r in results if r["new"] == r["line"]]
    kept = [r for r in results if r["status"] == "kept"]

    print("uiprobe 锚重排（base=%s）：共 %d 条 → 需改 %d 条 / 不变 %d 条 / 新锚沿用 %d 条 / 待人工 %d 条"
          % (base_rev, len(results), len(changed), len(same), len(kept), len(unresolved)))
    for r in changed:
        print("  %-6s %s:%d → :%d  %s" % (r["status"], r["file"], r["line"], r["new"], r["detail"]))
    for r in kept:
        print("  %-6s %s:%d  %s" % (r["status"], r["file"], r["line"], r["detail"]))
    for r in unresolved:
        print("  \u2717 无法自动重排 %s:%d [%s] %s" % (r["file"], r["line"], r["status"], r["detail"]))

    if unresolved:
        print("")
        print("有 %d 条锚无法自动重排 —— 已拒绝写盘（不静默改坏）。"
              "请人工确认这些键的创建点后改 UiProbeCatalog.cs。" % len(unresolved))
        return 1
    if not changed:
        print("\u2713 无需改动")
        return 0

    # 从后往前替换，避免 span 位移
    patched = catalog_text
    for r in sorted(changed, key=lambda x: x["span"][0], reverse=True):
        s, e = r["span"]
        patched = patched[:s] + ("%s:%d" % (r["file"], r["new"])) + patched[e:]

    old_to_new = dict(("%s:%d" % (r["file"], r["line"]), "%s:%d" % (r["file"], r["new"])) for r in changed)

    if dry_run:
        print("（--dry-run：未写盘；另需同步 %d 条跨文件字面量）" % len(old_to_new))
        return 0

    _, had_bom = read_raw(catalog_path)
    write_raw(catalog_path, patched, had_bom)
    print("\u2713 已写盘 %s（%d 条）" % (CATALOG_REL, len(changed)))
    for rel, n in sync_other_files(root, old_to_new):
        print("  \u21b3 同步字面量 %s（%d 处）" % (rel, n))

    return check(root, tokens)


# ---------------------------------------------------------------------------------------------

def main(argv):
    ap = argparse.ArgumentParser(add_help=True, description="uiprobe src 锚体检 / 重排")
    ap.add_argument("--check", action="store_true", help="只读体检（默认动作）")
    ap.add_argument("--apply", action="store_true", help="按 --base 的行 diff 重排并写盘")
    ap.add_argument("--base", default=None, help="改面板之前的提交（--apply 必填）")
    ap.add_argument("--dry-run", action="store_true", help="只打印改动，不写盘")
    args = ap.parse_args(argv)

    force_utf8_stdout()
    root = repo_root()
    tokens = creation_tokens(root)
    if not tokens:
        raise SystemExit("解析失败：CreationTokens 为空")

    if args.apply:
        if not args.base:
            raise SystemExit("--apply 需要 --base <改面板之前的提交>")
        return apply(root, args.base, tokens, args.dry_run)
    return check(root, tokens)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
