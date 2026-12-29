using System;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 源码锁提取助手（全仓唯一实现）：从源码文本 + 方法签名锚点取出方法体（含首尾花括号）。
    ///
    /// 与 tests 下历史各文件本地拷贝的差别（参数契约 §8.5 记债同族：攻速波 GAP-2 / 等级闸波 advisory③ /
    /// 年份 issue02 <b>⑦</b>）：旧拷贝按裸 <c>{</c>/<c>}</c> 计数配平，不识别字符串与注释里的花括号，
    /// 被锁方法体一旦出现 <c>"}"</c> / <c>// {</c> 这类内容就会提前截断或错配（静默假绿/假红）。
    /// 本助手配对时跳过：<c>//</c> 行注释、<c>/* */</c> 块注释、普通字符串（含 <c>\</c> 转义）、
    /// verbatim <c>@"…"</c>（含 <c>""</c> 转义）、插值字符串（含 <c>{…}</c> 洞内嵌套代码与 <c>{{</c>/<c>}}</c> 转义）、
    /// char 字面量。
    ///
    /// 尾部校验：扫到文本末尾仍未配平 ⇒ <see cref="Assert.Fail"/>（绝不返回截断结果）；
    /// 结论体必须以 <c>}</c> 收尾（<see cref="Assert.EndsWith"/>）。
    /// 迁移口径：各测试文件保留自己的本地包装签名（调用点零改动），方法体委托本助手单源实现。
    ///
    /// <b>已知限制（显式声明）</b>：
    ///   ① 不支持 C# 11 raw string（<c>"""…"""</c>）与 <c>u8</c> 后缀字符串——它们是另两种字面量状态机，
    ///      若直接上字符串会出现“第三引号被当成字符串结尾”式错配；当前 src/tests 无此写法（grep 已核）。
    ///      将来真要用，先在本文件的 <see cref="TrySkipNonCode"/> 里补分支，不得让锁静默错配。
    ///   ② 本助手在**配对时**跳注释与字面量，但**不剥离**返回文本里的注释；「注释是否进断言靶面」
    ///      由调用方决定（需要时用 <see cref="StripComments"/> 预处理，见 IconTint/TrueBodyGlow/TrueBodyRingHalo 先例）。
    /// </summary>
    internal static class SourceLockKit
    {
        /// <summary>输入源码 + 方法签名锚点，返回方法体文本（含首尾花括号）。</summary>
        internal static string ExtractMethodBody(string text, string signature)
        {
            return ExtractMethodBody(text, signature, 0);
        }

        /// <summary>同上；<paramref name="startIndex"/> = 签名搜索起点（同名重载/同文多份时跳过前一份）。</summary>
        internal static string ExtractMethodBody(string text, string signature, int startIndex)
        {
            Assert.True(text != null, "源码文本为 null：" + signature);
            Assert.False(string.IsNullOrEmpty(signature), "方法签名锚点为空");
            Assert.True(startIndex >= 0 && startIndex <= text.Length, "startIndex 越界：" + startIndex);

            int sig = text.IndexOf(signature, startIndex, StringComparison.Ordinal);
            Assert.True(sig >= 0, "未找到方法签名：" + signature);

            // 签名之后第一个「代码位置」的 '{'（跳过参数默认值字符串里可能出现的 '{'）
            int open = IndexOfCodeBrace(text, sig);
            Assert.True(open > sig, "方法签名后缺少方法体：" + signature);

            int end = FindMatchingBrace(text, open);
            Assert.True(end > open, "方法体花括号不闭合（疑似含未识别的字面量/注释花括号）：" + signature);

            string body = text.Substring(open, end - open + 1);
            Assert.EndsWith("}", body);
            return body;
        }

        /// <summary>
        /// 通用「锚点 → 其后第一个代码花括号块」切块（含首尾花括号）：
        /// 锚点可以是方法签名、<c>if (…)</c> 条件、<c>else if (…)</c> 分支头等任意文本。
        /// 配平走 <see cref="FindMatchingBrace"/>（跳过字符串/char/注释里的花括号），不截断不静默返空。
        /// <paramref name="label"/> 只用于断言消息（如「守卫签名」「else-if 分支体」）。
        /// </summary>
        internal static string ExtractBracedBlockAfter(string text, string anchor, string label)
        {
            Assert.True(text != null, "源码文本为 null：" + anchor);
            Assert.False(string.IsNullOrEmpty(anchor), label + "锚点为空");

            int sig = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(sig >= 0, "未找到" + label + "：" + anchor);

            int open = IndexOfCodeBrace(text, sig);
            Assert.True(open > sig, label + "后缺少花括号：" + anchor);

            int end = FindMatchingBrace(text, open);
            Assert.True(end > open, label + "花括号不闭合：" + anchor);

            return text.Substring(open, end - open + 1);
        }

        /// <summary>
        /// 「方法签名 + 方法体」整块（从签名首字符切到配对 '}'），供需要连签名一起断言的锁。
        /// 配对内核同 <see cref="ExtractMethodBody"/>；签名缺失/无体/不闭合都显式失败。
        /// </summary>
        internal static string ExtractMethodBlockIncludingSignature(string text, string signature)
        {
            Assert.True(text != null, "源码文本为 null：" + signature);
            Assert.False(string.IsNullOrEmpty(signature), "方法签名锚点为空");

            int sig = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sig >= 0, "源码里找不到方法签名：" + signature);

            int open = IndexOfCodeBrace(text, sig);
            Assert.True(open > sig, "方法签名后没有方法体：" + signature);

            int end = FindMatchingBrace(text, open);
            Assert.True(end > open, "方法体花括号不闭合：" + signature);

            return text.Substring(sig, end - sig + 1);
        }

        /// <summary>
        /// 从 <paramref name="openBraceIdx"/> 处的 '{' 按花括号配平切出整块（含首尾括号）。
        /// 配平跳过字符串/char 字面量与注释里的花括号（与 <see cref="FindMatchingBrace"/> 同内核）。
        ///
        /// <b>与历史本地拷贝的差别（迁移时逐点核过）</b>：旧拷贝在各测试文件里按裸 <c>{</c>/<c>}</c> 计数，
        /// 靶面里一旦出现带花括号的字面量就会提前截断（当时靠「该方法体内没有带裸花括号的字符串」的注释假设兜着）。
        /// 本实现不依赖该假设：同一输入下旧实现要么给出同一结果、要么给出更短的前缀，绝不更长。
        /// 语义保留：下标非法 / 不是 '{' / 花括号不闭合 ⇒ 返回 <c>""</c>（调用点照旧用 <c>IsNullOrEmpty</c> 判红）。
        /// </summary>
        internal static string SliceBracedBlock(string text, int openBraceIdx)
        {
            if (text == null || openBraceIdx < 0 || openBraceIdx >= text.Length || text[openBraceIdx] != '{') return "";
            int end = FindMatchingBrace(text, openBraceIdx);
            if (end <= openBraceIdx) return "";
            return text.Substring(openBraceIdx, end - openBraceIdx + 1);
        }

        /// <summary>
        /// <paramref name="needleIdx"/> 是否落在「<paramref name="anchorIdx"/> 之后第一个花括号块」内（左闭右开）。
        /// 用于门控锁：某句必须在本体抑制 <c>if (…)</c> 块内、另一句必须留在门外。
        /// 起始 `'{'` 是裸 `IndexOf('{')`（从 anchorIdx 起找），只有配平阶段跳过字面量/注释。
        /// 依赖调用前提：锚点行内不得出现字面量花括号。若锚点行含字符串 "{"，起点提前落在字面量上、块找不到（返回 false）；
        /// 若含 char '{'，该字面量会被当成真实开块、块被判得比实际更大。两条路径的结果都可能与本意不符，
        /// 当前 8 处调用的输入均满足该前提（与旧裸计数 0 差异）。
        /// 锚点/针下标非法、锚点后无块、块不闭合 ⇒ <c>false</c>。
        /// </summary>
        internal static bool IsInsideBracedBlock(string text, int anchorIdx, int needleIdx)
        {
            if (text == null || anchorIdx < 0 || needleIdx < 0) return false;
            int open = text.IndexOf('{', Math.Min(anchorIdx, text.Length));
            if (open < 0 || needleIdx < open) return false;
            int end = FindMatchingBrace(text, open);
            if (end <= open) return false;
            return needleIdx < end;
        }

        /// <summary>从 <paramref name="from"/> 起找第一个「代码位置」的 '{'；跳过注释/字符串/char 字面量内出现的花括号。</summary>
        internal static int IndexOfCodeBrace(string text, int from)
        {
            Assert.True(text != null, "源码文本为 null");
            int i = Math.Max(0, from);
            while (i < text.Length)
            {
                if (TrySkipNonCode(text, ref i)) continue;
                if (text[i] == '{') return i;
                i++;
            }
            return -1;
        }

        /// <summary>
        /// 源码锁辅助（剥字面量契约，SkillNameAuditTests 历史口径）：返回方法体的「可执行代码」文本——
        /// 首尾花括号之外的全部字符原样保留，但字符串/char 字面量的内容与注释整体剔除（不进断言靶面）。
        /// 配对与跳过规则同 <see cref="ExtractMethodBody"/>，只是跳过时不累加字符。
        ///
        /// <b>与 base 旧实现的空白级差异（已知并接受）</b>：行注释（<c>// …</c>）后的**换行符本实现保留**，
        /// 旧实现（<c>i = nl; continue;</c>）连换行一起吞。差异只影响空白，对 Contains/DoesNotContain 型断言无影响
        /// （全量 7341 绿实证）；已作为显式契约写在此处，免得后人以为逐字节等价。
        /// </summary>
        internal static string ExtractMethodBodyCode(string text, string signature)
        {
            Assert.True(text != null, "源码文本为 null：" + signature);
            int sig = text.IndexOf(signature, 0, StringComparison.Ordinal);
            Assert.True(sig >= 0, "源码里找不到方法签名：" + signature);
            int open = IndexOfCodeBrace(text, sig);
            Assert.True(open > sig, "方法签名后没有方法体：" + signature);

            var sb = new System.Text.StringBuilder();
            int depth = 0;
            int i = open;
            while (i < text.Length)
            {
                if (TrySkipNonCode(text, ref i)) continue;
                char c = text[i];
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return sb.ToString();
                }
                sb.Append(c);
                i++;
            }
            Assert.Fail("方法体花括号不闭合：" + signature);
            return "";
        }

        /// <summary>
        /// 剔注释（单源版，供需要「注释不进断言靶面」的锁预处理）：
        /// <c>// …</c> 行注释（保留其后的换行）与 <c>/* … */</c> 块注释整段删去；
        /// <b>字符串与 char 字面量原文原样保留</b>（含 <c>//</c>/<c>/*</c> 字样与花括号）——
        /// 这是与旧本地拷贝的关键差别：旧实现不认字符串，会把 <c>"a//b"</c> 的尾巴当注释吃掉。
        /// verbatim / 插值字符串整体跳过（内容保留原文）。
        /// </summary>
        internal static string StripComments(string text)
        {
            Assert.True(text != null, "源码文本为 null");
            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '/' && i + 1 < text.Length)
                {
                    if (text[i + 1] == '/')
                    {
                        while (i < text.Length && text[i] != '\n') i++;
                        continue;
                    }
                    if (text[i + 1] == '*')
                    {
                        i += 2;
                        while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                        i = i + 1 < text.Length ? i + 2 : text.Length;
                        continue;
                    }
                }
                if (IsStringStart(text, i))
                {
                    int end = SkipStringLiteral(text, i);
                    sb.Append(text, i, end - i);
                    i = end;
                    continue;
                }
                if (c == '\'')
                {
                    int end = SkipCharLiteral(text, i);
                    if (end > i)
                    {
                        sb.Append(text, i, end - i);
                        i = end;
                        continue;
                    }
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary><paramref name="open"/> 处必须是 '{'；返回到配对 '}' 的下标，未配平返回 -1。</summary>
        internal static int FindMatchingBrace(string text, int open)
        {
            Assert.True(text != null, "源码文本为 null");
            Assert.True(open >= 0 && open < text.Length && text[open] == '{', "FindMatchingBrace 起点不是 '{'");
            int depth = 0;
            int i = open;
            while (i < text.Length)
            {
                if (TrySkipNonCode(text, ref i)) continue;
                char c = text[i];
                if (c == '{')
                {
                    depth++;
                    i++;
                    continue;
                }
                if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                    i++;
                    continue;
                }
                i++;
            }
            return -1;
        }

        /// <summary>
        /// 返回「包住 <paramref name="index"/> 所在语句的祖先代码块」的开花括号下标，**由内向外**排列
        /// （不含 index 自身；index 必须是代码位置，落在注释/字面量里直接 <see cref="Assert.Fail"/>）。
        ///
        /// 用途：源码锁的天花板是「恰好出现 / 先后位置正确」，对
        /// <c>if (false) { Call(); }</c> 这类**不可达包裹**无能为力（语句仍在、次序未变 ⇒ 旧锁全绿）。
        /// 本助手把「祖先块」暴露给锁自己去审块头（见 SummonYearRulesTests 的
        /// SourceLock_PurgeCallNotInsideConditionalWrapper：块头带 if/else/while… 即判红）。
        /// 配对与跳过规则同 <see cref="ExtractMethodBody"/>（注释/字符串/char 字面量里的花括号不参与）。
        /// </summary>
        internal static int[] EnclosingBlockOpeners(string text, int index)
        {
            Assert.True(text != null, "源码文本为 null");
            Assert.True(index >= 0 && index < text.Length, "index 越界：" + index);

            var stack = new System.Collections.Generic.List<int>();
            var result = new System.Collections.Generic.List<int>();
            int i = 0;
            while (i < text.Length)
            {
                int start = i;
                if (TrySkipNonCode(text, ref i))
                {
                    Assert.False(start <= index && i > index,
                        "index 落在注释/字符串/char 字面量内部（调用方应先把靶面剥成代码）：" + index);
                    continue;
                }
                if (i >= index)
                {
                    for (int k = stack.Count - 1; k >= 0; k--) result.Add(stack[k]);
                    return result.ToArray();
                }
                char c = text[i];
                if (c == '{') stack.Add(i);
                else if (c == '}' && stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                i++;
            }
            Assert.Fail("扫描到文本末尾仍未到达 index：" + index);
            return new int[0];
        }

        /// <summary>
        /// 取 <paramref name="open"/>（必须是 '{'）之前、到最近一个**顶层**语句边界（<c>;</c> <c>{</c> <c>}</c>）
        /// 之间的块头文本（已 Trim）：签名 / <c>if (…)</c> / <c>else</c> / <c>while (…)</c> 等。
        ///
        /// 与「向回扫到最近的 ; { }」的裸写法（本助手首版，合入前闸门 N2 打死）的关键差别：
        /// 正向扫描 + 跟踪圆/方括号深度，**深度 &gt; 0 里的花括号属于块头本身**（lambda 体、集合初始化器）。
        /// 否则 <c>if (new Func&lt;bool&gt;(() =&gt; { return false; })()) { Call(); }</c> 会在 lambda 体的 '}'
        /// 处截断，块头退化成 <c>))</c> ⇒ 条件包裹锁全绿（真实漏判）。
        /// 字面量/注释里的括号与花括号同样不参与（复用 <see cref="TrySkipNonCode"/>）；
        /// 若 <paramref name="open"/> 本身落在字面量/注释里则直接判红（防「锁在字符串上」）。
        /// </summary>
        internal static string BlockHeaderBefore(string text, int open)
        {
            Assert.True(text != null, "源码文本为 null");
            Assert.True(open >= 0 && open < text.Length, "open 越界：" + open);
            Assert.True(text[open] == '{', "BlockHeaderBefore 起点不是 '{'：" + open);

            int depth = 0;          // 圆括号/方括号深度：其中的 ; { } 不是语句边界
            int lastBoundary = -1;  // 最近一个顶层边界的下标
            int i = 0;
            while (i < open)
            {
                if (TrySkipNonCode(text, ref i))
                {
                    Assert.False(i > open, "open 落在注释/字面量内部：" + open);
                    continue;
                }
                char c = text[i];
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') { if (depth > 0) depth--; }
                else if (depth == 0 && (c == ';' || c == '{' || c == '}')) lastBoundary = i;
                i++;
            }
            return text.Substring(lastBoundary + 1, open - lastBoundary - 1).Trim();
        }

        // ---------- 扫描内核 ----------

        /// <summary>若 <paramref name="i"/> 处是注释/字符串/char 字面量，则把 i 推到其后并返回 true。</summary>
        private static bool TrySkipNonCode(string text, ref int i)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length)
            {
                if (text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n') i++;
                    return true;
                }
                if (text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i = i + 1 < text.Length ? i + 2 : text.Length;
                    return true;
                }
            }
            if (IsStringStart(text, i))
            {
                i = SkipStringLiteral(text, i);
                return true;
            }
            if (c == '\'')
            {
                int after = SkipCharLiteral(text, i);
                if (after > i)
                {
                    i = after;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 把**字符串/字符字面量的内容**替换成空格（引号本身也遮掉；换行与列位置原样保留），
        /// 让源码锁只扫「真代码」。
        /// <para>为什么需要它：源码锁常断言「某文件里出现了 X」，而测试自己也常把 X 写成字符串字面量去断言别人
        /// （例：`UiLanguageRulesTests` 用 `Assert.Contains("L.UseEnglish = false", …)` 锁宿主接线）——
        /// 不屏蔽字面量，锁就会把自己的断言样本当成违规（假红）。</para>
        /// <para>与 <see cref="StripComments"/> 组合：`MaskStringLiterals(StripComments(text))` = 纯代码靶面。
        /// 字面量跳过走本文件同一套状态机（`IsStringStart`/`SkipStringLiteral`/`SkipCharLiteral`），不另写第二份。</para>
        /// </summary>
        internal static string MaskStringLiterals(string text)
        {
            Assert.True(text != null, "源码文本为 null");
            char[] chars = text.ToCharArray();
            int i = 0;
            while (i < text.Length)
            {
                if (IsStringStart(text, i))
                {
                    int end = SkipStringLiteral(text, i);
                    MaskRange(chars, i, end);
                    i = end;
                    continue;
                }
                if (text[i] == '\'')
                {
                    int end = SkipCharLiteral(text, i);
                    if (end > i)
                    {
                        MaskRange(chars, i, end);
                        i = end;
                        continue;
                    }
                }
                i++;
            }
            return new string(chars);
        }

        private static void MaskRange(char[] chars, int from, int to)
        {
            int end = to < chars.Length ? to : chars.Length;
            for (int k = from; k < end; k++)
            {
                if (chars[k] == '\n' || chars[k] == '\r') continue;   // 保住行结构，报错行号才准
                chars[k] = ' ';
            }
        }

        private static bool IsStringStart(string text, int i)
        {
            char c = text[i];
            if (c == '"') return true;
            if (c != '@' && c != '$') return false;
            int j = i;
            while (j < text.Length && (text[j] == '@' || text[j] == '$')) j++;
            return j < text.Length && text[j] == '"';
        }

        /// <summary><paramref name="i"/> 指向字符串前缀或起始引号；返回闭合引号之后的下标（未闭合则返回到末尾）。</summary>
        private static int SkipStringLiteral(string text, int i)
        {
            bool verbatim = false;
            bool interpolated = false;
            while (i < text.Length && (text[i] == '@' || text[i] == '$'))
            {
                if (text[i] == '@') verbatim = true;
                else interpolated = true;
                i++;
            }
            if (i >= text.Length || text[i] != '"') return i;
            i++;
            while (i < text.Length)
            {
                char c = text[i];
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }
                        return i + 1;
                    }
                    if (interpolated && c == '{')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '{')
                        {
                            i += 2;
                            continue;
                        }
                        i = SkipInterpolationHole(text, i);
                        continue;
                    }
                    i++;
                    continue;
                }
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }
                if (c == '"') return i + 1;
                if (interpolated && c == '{')
                {
                    if (i + 1 < text.Length && text[i + 1] == '{')
                    {
                        i += 2;
                        continue;
                    }
                    i = SkipInterpolationHole(text, i);
                    continue;
                }
                i++;
            }
            return i;
        }

        /// <summary>插值洞 <c>{ … }</c> 内的内容是代码：按代码规则扫到同层的 '}' 之后。</summary>
        private static int SkipInterpolationHole(string text, int i)
        {
            if (i >= text.Length || text[i] != '{') return i;
            i++;
            int depth = 1;
            while (i < text.Length)
            {
                if (TrySkipNonCode(text, ref i)) continue;
                char c = text[i];
                if (c == '{')
                {
                    depth++;
                    i++;
                    continue;
                }
                if (c == '}')
                {
                    depth--;
                    i++;
                    if (depth == 0) return i;
                    continue;
                }
                i++;
            }
            return i;
        }

        /// <summary>char 字面量 <c>'x'</c> / <c>'\n'</c> / <c>'\u0041'</c>；不在同一行内闭合则返回 i（按普通字符处理）。</summary>
        private static int SkipCharLiteral(string text, int i)
        {
            int j = i + 1;
            if (j >= text.Length || text[j] == '\n') return i;
            if (text[j] == '\\')
            {
                j++;
                if (j < text.Length && text[j] != '\n') j++;
            }
            else if (text[j] != '\'')
            {
                j++;
            }
            if (j < text.Length && text[j] == '\'') return j + 1;
            return i;
        }
    }
}
