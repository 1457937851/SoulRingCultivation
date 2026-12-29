using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M8-演出精校（动作循环单）：anim_spec 引导循环段可视化编辑器的纯核心规则（零 Unity，xUnit 直测）。
    //
    // 读口径单源 = SkillActionParser.Parse / ResolveClipPlan：拖柄值 a/b 与 DdAnimClipPlan.StartNorm/EndNorm
    // 是同一套 0~1 归一化口径，本类与 UI 层都禁止另写一份归一化换算（违规记债）。
    // 写口径单源 = SkillActionParser.WithSegment / WithoutSegment / WithAction（DSL 所有者做字符串手术，
    // 其余 token 原样保留）；本类只做钳制、摘要、提示判定与按钮启停判定。
    // ================================================================================================
    public static class AnimLoopEditorRules
    {
        /// <summary>
        /// 拖柄最小循环段宽。ResolveClipPlan 对「区间宽度 ≤ start+0.05」会按 0.2 宽度补齐（防原地抖动）；
        /// 本值取 0.1 = 补齐阈值的 2 倍安全边距，保证 UI 拖柄写回的 seg 永远原样生效、不触发运行时补齐
        /// （「与 ResolveClipPlan 同一口径」= 写回值即生效值，而不是 UI 里再写一份换算去追运行时）。
        /// </summary>
        public const float MinSegGap = 0.1f;

        /// <summary>完整引导预览的循环轮数（起手 0→a 一次 → 循环 [a,b] N 轮 → 结束自然回落）。</summary>
        public const int FullPreviewLoopRounds = 2;

        /// <summary>
        /// 是否含引导：引导期存在 = channel.duration > 0。编辑器「完整形态」（时间轴编辑区）与
        /// 兜底提示的判定单源；口径与 SkillForgeBudget.ChannelDurationSeconds 一致（时长 ≤0 ⇒ 无引导期）。
        /// </summary>
        public static bool IsChanneled(SkillDefV3 def)
        {
            return def != null && def.Channel != null && def.Channel.Duration > 0f;
        }

        // ---------------- 拖柄钳制（a<b 且 a,b∈[0,1]，最小段宽 MinSegGap） ----------------

        /// <summary>起点柄钳制：clamp 到 [0, end-MinSegGap]（end 先自钳 [0,1]）。NaN→0（与 ResolveClipPlan.Clamp01 同口径）。</summary>
        public static float ClampSegStart(float start, float end)
        {
            float e = Clamp01(end);
            float s = Clamp01(start);
            float max = Math.Max(0f, e - MinSegGap);
            if (s > max) s = max;
            return s;
        }

        /// <summary>终点柄钳制：clamp 到 [start+MinSegGap, 1]（start 先自钳 [0,1]）。NaN→0。</summary>
        public static float ClampSegEnd(float start, float end)
        {
            float s = Clamp01(start);
            float e = Clamp01(end);
            float min = Math.Min(1f, s + MinSegGap);
            if (e < min) e = min;
            return e;
        }

        /// <summary>
        /// 一对值钳成合法循环段：必须先钳起点（用原 end 做上界）、再用钳后起点钳终点；
        /// 返回值恒满足 0 ≤ start、end ≤ 1 且 end - start ≥ MinSegGap（顺序不可颠倒，xUnit 锁）。
        /// </summary>
        public static void ClampSegPair(ref float start, ref float end)
        {
            start = ClampSegStart(start, end);
            end = ClampSegEnd(start, end);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        // ---------------- 展示与判定 ----------------

        /// <summary>归一化值 → 四舍五入整百分数（先钳 [0,1]；NaN→0）。摘要文案与进度回显共用。</summary>
        public static int PercentLabel(float v)
        {
            float p = Clamp01(v) * 100f;
            return (int)Math.Round(p, MidpointRounding.AwayFromZero);
        }

        /// <summary>循环段摘要「循环 a%~b%」（本地化，参数为整百分数）。</summary>
        public static string SegSummary(float a, float b)
        {
            return L.F("forge_animloop_seg_summary", PercentLabel(a), PercentLabel(b));
        }

        /// <summary>
        /// 字段行富显示：动作名 + 循环段摘要。仅含引导且已配 seg 时带「· 循环 a%~b%」；
        /// 无引导只显示动作名（spec 里的 seg 不展示——完整形态是引导技专属）；
        /// seg 值经 ResolveClipPlan 同口径取出（含钳制/补齐，禁止另算）。
        /// </summary>
        public static string RowSummary(string animSpec, bool channeled)
        {
            var spec = SkillActionParser.Parse(animSpec);
            string action = spec.Trigger1 ?? "";
            string disp = PresentationResourceCatalog.HasDisplacement(animSpec) ? "（带位移）" : "";
            if (!channeled || string.IsNullOrEmpty(action) || !spec.Segment)
            {
                return action + disp;
            }
            var plan = SkillActionParser.ResolveClipPlan(spec, 0f);
            return action + " · " + SegSummary(plan.StartNorm, plan.EndNorm) + disp;
        }

        /// <summary>
        /// 兜底提示判定（口径 A 定案）：含引导、有动作、且既无 seg 也无 hold ⇒ 引导期走旧 SetTrigger 路径
        /// 反复完整播放动作（每次重播含起手）——提示「建议设置循环段」；
        /// seg 已配（循环段）或 hold 已配（冻结姿态，同样规避整段反复）都不提示。
        /// </summary>
        public static bool NeedsSegmentHint(SkillDefV3 def, string animSpec)
        {
            if (!IsChanneled(def)) return false;
            var spec = SkillActionParser.Parse(animSpec);
            if (string.IsNullOrEmpty(spec.Trigger1)) return false;
            if (spec.Segment || spec.Hold) return false;
            return true;
        }

        /// <summary>
        /// 完整引导预览按钮启停（纯函数）：克隆可路由 + 片段计划有效才可点。
        /// 克隆缺失/无 controller 一律置灰——绝不回落真玩家（试放零侵扰边界，§4）。
        /// </summary>
        public static bool FullPreviewEnabled(bool cloneRoutable, DdAnimClipPlan plan)
        {
            return cloneRoutable && plan.IsValid;
        }

        /// <summary>写回 seg（先钳成合法循环段，再交 SkillActionParser.WithSegment 手术）；无动作/显式 none 时原样返回（seg 无从挂靠）。</summary>
        public static string SetSegment(string spec, float a, float b)
        {
            ClampSegPair(ref a, ref b);
            return SkillActionParser.WithSegment(spec, a, b);
        }
    }
}
