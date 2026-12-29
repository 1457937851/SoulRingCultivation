using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DouluoDalu
{
    // 技能动作/效果覆盖表数据结构与纯文本解析器
    public class DdActionSpec
    {
        public string Trigger1;
        public string Trigger2;
        public float Dash;
        public float Back;
        public float BlockSeconds;
        public float Delay;
        public string Raw;
        public bool ExplicitNone;   // 表里写「无动作 / 不播放动作」= 明确不播动画
        public bool Hold;           // hold[:0.95]  = 引导期间停在动作最后（可指定归一化位置）
        public float HoldNorm = 1f;
        public bool Segment;        // seg:0.2,0.8 = 引导期间循环播放动作的这一段
        public float SegStart = 0.2f;
        public float SegEnd = 0.8f;
        public bool Blocking;       // 表里写「blocking」= 摆格挡姿态

        public bool HasAny
        {
            get
            {
                return ExplicitNone || Blocking || Hold || Segment
                    || !string.IsNullOrEmpty(Trigger1)
                    || Dash > 0f || Back > 0f || BlockSeconds > 0f;
            }
        }
    }

    public static class SkillActionParser
    {
        // internal：动作循环编辑器（AnimLoopEditorRules 写口径）复用同一正则做 seg 手术，禁止 UI 层另写第二份 seg 语法
        internal static readonly Regex SegCommaRegex = new Regex(
            @"seg:\s*([+-]?(?:\d+\.?\d*|\.\d+))\s*[,，]\s*([+-]?(?:\d+\.?\d*|\.\d+))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // 解析动作描述：兼容 "swing_longsword0+swing_longsword2; dash:1.2; block:0.8; delay:0.25" 与 "seg:0.2,0.8"
        public static DdActionSpec Parse(string spec)
        {
            var r = new DdActionSpec();
            r.Raw = spec == null ? "" : spec.Trim();
            if (string.IsNullOrEmpty(r.Raw)) return r;

            // 「无动作 / 不播放动作」= 明确不播动画（区别于空值=用默认动作）
            string norm = r.Raw.Trim().Trim('_').Trim();
            if (norm == "无动作" || norm == "不播放动作" || norm == "none" || norm == "-" || norm == "无")
            {
                r.ExplicitNone = true;
                return r;
            }

            // 先保护 seg:a,b 的内部逗号，避免被后续的 , -> ; 统一分隔符拆断
            norm = SegCommaRegex.Replace(norm, "seg:$1\u0001$2");

            // 中文连接词统一成 ; 分隔
            norm = norm.Replace("和", ";").Replace("与", ";").Replace("、", ";").Replace("，", ";").Replace(",", ";");
            var tokens = norm.Split(new char[] { ';', '；' });
            for (int i = 0; i < tokens.Length; i++)
            {
                string tk = tokens[i].Trim();
                if (tk.Length == 0) continue;
                string low = tk.ToLowerInvariant();
                if (low == "blocking" || low == "block")
                {
                    r.Blocking = true;
                    if (r.BlockSeconds <= 0f) r.BlockSeconds = 0.8f;
                    continue;
                }
                if (low == "hold" || low.StartsWith("hold:", StringComparison.Ordinal))
                {
                    r.Hold = true;
                    if (low.StartsWith("hold:", StringComparison.Ordinal)) r.HoldNorm = ParseFloat(tk.Substring(5), 1f);
                    if (r.HoldNorm <= 0f) r.HoldNorm = 1f;
                    if (r.HoldNorm > 1f) r.HoldNorm = 1f;
                    continue;
                }
                if (low.StartsWith("seg:", StringComparison.Ordinal))
                {
                    r.Segment = true;
                    var parts2 = tk.Substring(4).Split(new char[] { '\u0001', ',' });
                    if (parts2.Length >= 2)
                    {
                        r.SegStart = ParseFloat(parts2[0], 0.2f);
                        r.SegEnd = ParseFloat(parts2[1], 0.8f);
                    }
                    if (r.SegEnd <= r.SegStart + 0.03f) r.SegEnd = Math.Min(1f, r.SegStart + 0.2f);
                    continue;
                }
                if (low.StartsWith("dash:", StringComparison.Ordinal)) { r.Dash = ParseFloat(tk.Substring(5), r.Dash); continue; }
                if (low.StartsWith("back:", StringComparison.Ordinal)) { r.Back = ParseFloat(tk.Substring(5), r.Back); continue; }
                if (low.StartsWith("block:", StringComparison.Ordinal)) { r.Blocking = true; r.BlockSeconds = ParseFloat(tk.Substring(6), Math.Max(0.8f, r.BlockSeconds)); continue; }
                if (low.StartsWith("delay:", StringComparison.Ordinal)) { r.Delay = ParseFloat(tk.Substring(6), r.Delay); continue; }

                // 触发器（可含 + 两段）
                var trigs = tk.Split('+');
                for (int k = 0; k < trigs.Length; k++)
                {
                    string tr = trigs[k].Trim();
                    if (tr.Length == 0) continue;
                    if (string.IsNullOrEmpty(r.Trigger1)) r.Trigger1 = tr;
                    else if (string.IsNullOrEmpty(r.Trigger2)) r.Trigger2 = tr;
                }
            }
            return r;
        }

        public static float ParseFloat(string s, float fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            float v;
            if (float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        /// <summary>片段未指定持续时长时的缺省值（秒）：引导技会传入真实 duration，非引导技用本值。</summary>
        public const float DefaultClipSeconds = 1.5f;

        /// <summary>
        /// M8-08 DSL 消费端单源：把 `hold:` / `seg:a,b` 解析成可执行的片段计划。
        /// 口径：① 无动作 / 显式 none / 没有动作 token / 既无 hold 也无 seg ⇒ <see cref="DdAnimClipPlan.None"/>
        /// （消费端保持原有 SetTrigger 行为，基线零变化）；
        /// ② seg 优先于 hold（同时写时按「循环片段」处理，区间取 [SegStart, SegEnd]）；
        /// ③ 归一化时间一律夹到 [0,1]，且区间宽度不足 0.05 时按 0.2 宽度补齐，避免原地抖动。
        /// </summary>
        public static DdAnimClipPlan ResolveClipPlan(DdActionSpec spec, float durationSeconds)
        {
            if (spec == null || spec.ExplicitNone) return DdAnimClipPlan.None;
            if (string.IsNullOrEmpty(spec.Trigger1)) return DdAnimClipPlan.None;
            if (!spec.Hold && !spec.Segment) return DdAnimClipPlan.None;

            float seconds = durationSeconds > 0f ? durationSeconds : DefaultClipSeconds;

            if (spec.Segment)
            {
                float start = Clamp01(spec.SegStart);
                float end = Clamp01(spec.SegEnd);
                if (end <= start + 0.05f) end = Math.Min(1f, start + 0.2f);
                return new DdAnimClipPlan(spec.Trigger1, start, end, true, false, seconds);
            }

            return new DdAnimClipPlan(spec.Trigger1, Clamp01(spec.HoldNorm), 1f, false, true, seconds);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        /// <summary>
        /// 提取 `anim_spec` 里所有「真实 Animator Trigger 名」token（动作名白名单门禁用，M4 工单 05）。
        /// 与 <see cref="Parse"/> 同一套归一化语义：`none`/中文别名 → 空集；`seg:a,b` 内部逗号保护；
        /// 中文连接词与 `,` 统一成 `;`；`+` 多段全量展开；
        /// `dash/back/block/delay/hold/seg/spin/blocking` 语法关键字（含带参形式）一律豁免。
        /// 返回 token 保留原始大小写与内容（只 Trim），由调用方按运行时基线做大小写敏感的存在性判定。
        /// </summary>
        public static IReadOnlyList<string> ExtractTriggerTokens(string spec)
        {
            var list = new List<string>();
            string raw = spec == null ? "" : spec.Trim();
            if (string.IsNullOrEmpty(raw)) return list;

            string norm = raw.Trim().Trim('_').Trim();
            if (norm == "无动作" || norm == "不播放动作" || norm == "none" || norm == "-" || norm == "无")
            {
                return list; // ExplicitNone：明确不播动画，无触发器
            }

            norm = SegCommaRegex.Replace(norm, "seg:$1\u0001$2");
            norm = norm.Replace("和", ";").Replace("与", ";").Replace("、", ";").Replace("，", ";").Replace(",", ";");
            var tokens = norm.Split(new char[] { ';', '；' });
            for (int i = 0; i < tokens.Length; i++)
            {
                string tk = tokens[i].Trim();
                if (tk.Length == 0) continue;
                string low = tk.ToLowerInvariant();
                if (low == "blocking" || low == "block" || low == "spin") continue;
                if (low == "hold" || low.StartsWith("hold:", StringComparison.Ordinal)) continue;
                if (low.StartsWith("seg:", StringComparison.Ordinal)) continue;
                if (low.StartsWith("dash:", StringComparison.Ordinal)) continue;
                if (low.StartsWith("back:", StringComparison.Ordinal)) continue;
                if (low.StartsWith("block:", StringComparison.Ordinal)) continue;
                if (low.StartsWith("delay:", StringComparison.Ordinal)) continue;

                // 触发器（可含 + 多段）
                var trigs = tk.Split('+');
                for (int k = 0; k < trigs.Length; k++)
                {
                    string tr = trigs[k].Trim();
                    if (tr.Length == 0) continue;
                    list.Add(tr);
                }
            }
            return list;
        }

        // --------------------------------------------------------------------------------------------
        // M8-演出精校（动作循环单）：seg 文本写口径单源（UI 拖柄写回/清空、动作名换选保留 seg）。
        // 全部用本类内部 SegCommaRegex 同一正则做原位手术（其余 token 一字不动）；
        // 「别的 token 里恰好含 seg: 子串」（如 myseg:1,2）用前一字非标识符字符的守卫跳过，防误伤。
        // --------------------------------------------------------------------------------------------

        /// <summary>把 spec 里的循环段改成 seg:a,b（已有则原位替换，无则末尾追加）；无动作/显式 none 时原样返回（seg 无从挂靠）。</summary>
        public static string WithSegment(string spec, float a, float b)
        {
            var p = Parse(spec);
            if (p.ExplicitNone || string.IsNullOrEmpty(p.Trigger1)) return spec == null ? "" : spec;
            string seg = "seg:" + FmtSeg(a) + "," + FmtSeg(b);
            string raw = spec.Trim();
            if (p.Segment)
            {
                return SegCommaRegex.Replace(raw, delegate (Match m)
                {
                    if (m.Index > 0)
                    {
                        char prev = raw[m.Index - 1];
                        if (char.IsLetterOrDigit(prev) || prev == '_') return m.Value; // 别的 token 的子串，不动
                    }
                    return seg;
                });
            }
            return raw.TrimEnd(';', '；').TrimEnd() + "; " + seg;
        }

        /// <summary>清空 seg: 循环段（整段循环旧行为）；无 seg 原样返回。只做字符串手术，不重排其余 token。</summary>
        public static string WithoutSegment(string spec)
        {
            if (spec == null) return "";
            var p = Parse(spec);
            if (!p.Segment) return spec;
            string r = SegCommaRegex.Replace(spec, delegate (Match m)
            {
                if (m.Index > 0)
                {
                    char prev = spec[m.Index - 1];
                    if (char.IsLetterOrDigit(prev) || prev == '_') return m.Value; // 别的 token 的子串，不动
                }
                return "";
            });
            r = r.Replace("; ;", ";").Replace(";;", ";").Replace(",,", ",").Replace(", ,", ",");
            r = r.Trim().Trim(';', '；', ',', '，').Trim();
            return r;
        }

        /// <summary>
        /// 替换第一个动作 token（动作名换选），其余 token（seg/dash/hold 等）原样保留；
        /// 新动作 = 空/「none」⇒ 整体清空为显式无动作（与选择器「无（不播）」同口径）。
        /// 手术依据：Trigger1 恒为规范里第一个触发器 token，且关键字/数值不可能包含它，
        /// 其首次出现即真实动作 token 起点（xUnit 锁）。
        /// </summary>
        public static string WithAction(string spec, string action)
        {
            string a = action == null ? "" : action.Trim();
            if (a.Length == 0 || string.Equals(a, "none", StringComparison.OrdinalIgnoreCase)) return "none";
            var p = Parse(spec);
            if (p.ExplicitNone || string.IsNullOrEmpty(p.Trigger1)) return a;
            int idx = spec.IndexOf(p.Trigger1, StringComparison.Ordinal);
            if (idx < 0) return a;
            return spec.Substring(0, idx) + a + spec.Substring(idx + p.Trigger1.Length);
        }

        private static string FmtSeg(float v)
        {
            if (float.IsNaN(v) || v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 动作片段播放计划（M8-08 DSL 消费端的纯结构）：把 <see cref="DdActionSpec"/> 里的
    /// `hold[:n]` / `seg:a,b` 归一成「进哪个动作、从哪个归一化时间切入、循环到哪个时间、持续多久」，
    /// 由运行时 DdAnimClipRunner 直接执行。Core 层零 Unity 依赖，xUnit 可直测。
    /// <see cref="IsValid"/> 为 false ⇒ 无片段语义，消费端必须走原有 SetTrigger 路径（缺省 = 旧行为）。
    /// </summary>
    public readonly struct DdAnimClipPlan
    {
        /// <summary>Animator 状态名（取 anim_spec 的第一个动作 token）。</summary>
        public readonly string StateName;
        /// <summary>切入的归一化时间（0~1）。</summary>
        public readonly float StartNorm;
        /// <summary>循环段结束的归一化时间（仅 <see cref="Loops"/> 为真时有意义）。</summary>
        public readonly float EndNorm;
        /// <summary>是否循环播放 [StartNorm, EndNorm] 这一段。</summary>
        public readonly bool Loops;
        /// <summary>是否冻结在该姿态（`hold:`：把 Animator 速度置 0 停在 StartNorm）。</summary>
        public readonly bool Freezes;
        /// <summary>片段调度持续时长（秒）。</summary>
        public readonly float DurationSeconds;

        public DdAnimClipPlan(string stateName, float startNorm, float endNorm, bool loops, bool freezes, float durationSeconds)
        {
            StateName = stateName;
            StartNorm = startNorm;
            EndNorm = endNorm;
            Loops = loops;
            Freezes = freezes;
            DurationSeconds = durationSeconds;
        }

        public bool IsValid { get { return !string.IsNullOrEmpty(StateName); } }

        /// <summary>无片段语义（不做任何动作片段调度的哨兵值）。</summary>
        public static readonly DdAnimClipPlan None = new DdAnimClipPlan(null, 0f, 0f, false, false, 0f);
    }
}
