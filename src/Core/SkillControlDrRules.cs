using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // C32 控制递减（control_dr）：纯规则层（零 Unity / BepInEx / Harmony / ZDO / RPC）。
    // 演进：W2b-2 首版（乘性递减）→ **DR 阶梯曲线改造片（2026-12-07，尘拍板）**：乘性 → 三档阶梯。
    //
    // 语义（**阶梯曲线**，取代原乘性保留乘数 (1−ratio)^(n−1)）：
    //   同一目标在 window 秒内被重复同类控制 ⇒ 时长按**三档阶梯**走，不再逐次滚雪球：
    //     · n ≤ immune_at−2   ⇒ **全额档**（Factor 恰 1.0f，位级等于被动后时长）
    //     · n == immune_at−1  ⇒ **半额档**（Factor = 1 − ratio；ratio=0.5 ⇒ ×0.5）
    //     · n ≥ immune_at     ⇒ **完全免控**（Duration 0、宿主跳过施加、**不写账本**）
    //   定档（本 mod 现网 7 条阶梯定义的三个数）：ratio 0.5 / window 3 / immune_at 6
    //     ⇒ 时长序列 1, 1, 1, 1, 0.5, 0（前 4 次全晕、第 5 次半晕、第 6 次起完全免疫）。
    //   窗口内没有新控制（距上次施加 > window）⇒ 计数归零（重新按第 1 次算）。
    //   永不免疫（immune_at ≤ 0）⇒ 阶梯缺了免疫端点，退化 = **半额平台**：第 1 次 1.0、第 2 次起恒为 1 − ratio
    //     （不再继续下降；与「免疫前一次减半」同一条阶梯语义，禁退回乘性曲线）。
    //   控制种类闭集 = SkillDebuffKind 的 Stun / Taunt / Slow / AttackSlow / Root；Vulnerable / Dot 不是控制（不递减）。
    //
    // 本片职责边界（单源铁律）：
    //   ① 本文件只回答一个问题：这一次施加，**时长乘多少 / 要不要干脆不施加 / 计数走到几**。
    //      账本（谁在什么时候被同类控了几次）在 SkillControlDrRuntime.cs；宿主接线在 SkillPayloadExecutor。
    //   ② **零第二份乘法**：宿主只读本文件返回的 Duration（= 传入的 baseDurAfterPassive × 本文件的 Factor），
    //      禁止在宿主再乘一遍 ratio / 再判一次免疫。
    //   ③ 顺序钉死（设计 §5.2）：baseDur × 被动 ControlDurationMultiplier（宿主原式不动）→ × 本文件的 Factor。
    //      精确算术可交换，浮点结合次序固定（宿主先算 dur，再把 dur 传进来），故本文件收的是**被动之后**的时长。
    //   ④ 缺省位级恒等：cfg = null / Enabled=false ⇒ Duration **位级** == 传入值（Factor 恰 1.0f，不乘）、
    //      不免疫、计数原样返回 ⇒ 未开 DR 的 1003 条基线定义（1010 条里 7 条开）+ 自定义定义逐位不变。
    //
    // ⚠ 口径裁定（三条，均已登记进交付报告；改这条数学之前先读完）：
    //   ① ratio 的**方向**（W2b-2 沿袭）：ratio = 「该档**减掉**的比例」⇒ 半额档保留 1 − ratio。
    //      设计 §5.2 伪码写 `Pow(ratio, n-1)` 是反的（同文档 §5.5/§5.7、字段注释、docs §8.6 四处都是正方向）；
    //      按伪码实现会让 ratio=0（字段缺省值）变成「时长 0」、ratio=1 变成「完全不递减」。
    //      本片口径不变：ratio=0 ⇒ 恒 1.0（不递减，缺省）；ratio=1 ⇒ 半额档 0（软免控，与免疫档重叠 ⇒ lint 黄）。
    //      注：拍板语「n == immune_at−1 → ×ratio（0.5）」在 ratio=0.5 时与「保留 1 − ratio」同值，本文件按字段既有
    //      语义取 1 − ratio（否则 ratio=0=不递减、ratio=1=满时长，四处正文全反）。
    //   ② 阶梯**取代乘性**（本片，2026-12-07）：决策轴 = 「前 4 次全晕、第 5 次半晕、第 6 次起完全免疫」。
    //      乘性 (1−ratio)^(n−1) 在第 3/4 次就掉到 1/4、1/8，与「阶梯」不符 ⇒ 改成半额档起点
    //      halfAt = immune_at−1（有免疫）/ 2（永不免疫），**只掉一档**后封顶，不再逐次下降。
    //   ③ 免疫**阈值**（W2b-2 沿袭）：§5.1「第 immune_at 次**起**完全免控」+ §5.7「immune_at=1 首次即免」
    //      ⇒ n ≥ immune_at，不是 n > immune_at（后者会让 immune_at=1 允许第一次）。
    // ============================================================================================

    /// <summary>
    /// control_dr 的**纯数据配置**（不可变；零 Unity 依赖，宿主从 schema 容器逐次搬运）。
    ///
    /// 与 <see cref="SkillDefControlDrV3"/>（schema 容器：可空 + 编辑器读写）是「容器 ↔ 规则入参」关系，
    /// 不是两套配置：转换单源 = <see cref="SkillControlDrRules.ConfigOf"/>（禁宿主手抄四参顺序）。
    /// 缺省（null / Enabled=false）⇒ 求值恒位级恒等。
    /// </summary>
    public readonly struct SkillControlDrConfig
    {
        /// <summary>开关；false = 旧行为（零消费）。</summary>
        public readonly bool Enabled;
        /// <summary>半额档**减掉**的比例（0..1；0 = 不递减，1 = 半额档时长 0）。原始值，消毒在规则里做。</summary>
        public readonly float Ratio;
        /// <summary>计数重置窗口（秒；≤0 = 不重置）。原始值，消毒在规则里做。</summary>
        public readonly float Window;
        /// <summary>第 N 次控制起完全免控（≤0 = 永不免疫）。原始值，消毒在规则里做。</summary>
        public readonly int ImmuneAt;

        public SkillControlDrConfig(bool enabled, float ratio, float window, int immuneAt)
        {
            Enabled = enabled;
            Ratio = ratio;
            Window = window;
            ImmuneAt = immuneAt;
        }

        /// <summary>缺省配置（= 键缺失 / 未启用）：求值恒位级恒等、不免疫。</summary>
        public static SkillControlDrConfig Disabled
        {
            get { return new SkillControlDrConfig(false, 0f, 0f, 0); }
        }
    }

    /// <summary>
    /// 一次「施加某种控制」的递减裁决结果（不可变）：本次时长 + 是否免控 + 走完之后的窗口内计数 + 脏值诊断位。
    ///
    /// 注意 <see cref="Duration"/> 是**最终时长**（已含被动乘区与 DR 乘数），宿主直接拿去 Apply；
    /// <see cref="Factor"/> 只作诊断/单测用（宿主再乘一次 = 双份乘法，源码锁禁止）。
    /// </summary>
    public readonly struct SkillControlDrDecision
    {
        /// <summary>本次施加时长：未启用 ⇒ 位级 == 传入的 baseDurAfterPassive；免控 ⇒ 0（宿主禁施加）。</summary>
        public readonly float Duration;
        /// <summary>DR 乘数（全额档恰 1.0f；半额档 1 − ratio；免控 = 0；未启用 = 位级 1.0f）。</summary>
        public readonly float Factor;
        /// <summary>本次走完后的窗口内计数（n = 本次是第几次）；未启用 ⇒ 原样返回入参 count。</summary>
        public readonly int Count;
        /// <summary>true = 本次完全免控（宿主必须跳过施加，且**不推进**账本计数）。</summary>
        public readonly bool Immune;
        /// <summary>ratio 是脏值（NaN / ±Inf）⇒ 已回落 0（不递减）—— lint 红。</summary>
        public readonly bool RatioDirty;
        /// <summary>ratio 是有限值但越出 [0,1] ⇒ 已钳到端点（方向保守）—— lint 红走既有 CheckRange。</summary>
        public readonly bool RatioClamped;
        /// <summary>window 是脏值（NaN / ±Inf / 负）⇒ 已回落 0（不重置）—— 负值 lint 红走既有 CheckRange。</summary>
        public readonly bool WindowDirty;
        /// <summary>immune_at 是负值 ⇒ 已回落 0（永不免疫）—— lint 红走既有 CheckRange。</summary>
        public readonly bool ImmuneAtDirty;

        public SkillControlDrDecision(
            float duration, float factor, int count, bool immune,
            bool ratioDirty, bool ratioClamped, bool windowDirty, bool immuneAtDirty)
        {
            Duration = duration;
            Factor = factor;
            Count = count;
            Immune = immune;
            RatioDirty = ratioDirty;
            RatioClamped = ratioClamped;
            WindowDirty = windowDirty;
            ImmuneAtDirty = immuneAtDirty;
        }

        /// <summary>本次是否含脏值（lint / 自检用；与版本无关的机读位）。</summary>
        public bool AnyDirty
        {
            get { return RatioDirty || WindowDirty || ImmuneAtDirty; }
        }
    }

    /// <summary>
    /// C32 控制递减（control_dr）的纯规则单源：五控制种类判定 + 配置搬运 + 脏值消毒 + 阶梯乘数 + 免疫判定。
    ///
    /// 账本接口不在这里（<see cref="SkillControlDrRuntime"/> 负责「谁、什么种类、哪个技能、几次、上次何时」），
    /// 宿主把它们串起来：Peek 计数 → 本文件 Apply → 免控则跳过，否则 Record。
    /// </summary>
    public static class SkillControlDrRules
    {
        /// <summary>中性乘数（不递减）：`x * 1.0f == x` 位级恒等，禁改成 0.999f 之类的近似。</summary>
        public const float NeutralFactor = 1f;

        /// <summary>半额档乘数下限（ratio=1 ⇒ 该档保留 0 ⇒ 半额档不施加时长）。</summary>
        public const float MinRetainFactor = 0f;

        /// <summary>
        /// 永不免疫（immune_at ≤ 0）时半额档的起点：第 2 次。
        /// 阶梯缺一个免疫端点，退化规则 = **半额平台**（不再继续下降），与「免疫前一次减半」同一条阶梯语义。
        /// </summary>
        public const int NeverImmuneHalfStepAt = 2;

        /// <summary>计数硬上限（防长会话里 count 无限长大；immune_at 大于它就等价「永不免疫」）。</summary>
        public const int MaxCount = 10000;

        /// <summary>
        /// 控制种类闭集（设计 §5.1）：Stun / Taunt / Slow / AttackSlow / Root（批 3 · P1-4）= 控制（吃递减）；
        /// Vulnerable / Dot **不是**控制（既不免控也不递减），未知枚举值一律不算控制（保守）。
        /// </summary>
        public static bool IsControlKind(SkillDebuffKind kind)
        {
            switch (kind)
            {
                case SkillDebuffKind.Stun:
                case SkillDebuffKind.Taunt:
                case SkillDebuffKind.Slow:
                case SkillDebuffKind.AttackSlow:
                case SkillDebuffKind.Root:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// schema 容器 → 规则入参（**唯一**转换口，禁宿主手抄四参顺序）。null / 未启用 ⇒ null（宿主走旁路）。
        /// </summary>
        public static SkillControlDrConfig? ConfigOf(SkillDefControlDrV3 container)
        {
            if (container == null || !container.Enabled) return null;
            return new SkillControlDrConfig(true, container.Ratio, container.Window, container.ImmuneAt);
        }

        /// <summary>ratio 消毒：NaN/±Inf ⇒ 0（不递减，方向保守）+ dirty；有限值钳到 [0,1] + clamped。</summary>
        public static float SanitizeRatio(float ratio, out bool dirty, out bool clamped)
        {
            dirty = false;
            clamped = false;
            if (float.IsNaN(ratio) || float.IsInfinity(ratio))
            {
                dirty = true;
                return 0f;
            }
            if (ratio < 0f) { clamped = true; return 0f; }
            if (ratio > 1f) { clamped = true; return 1f; }
            return ratio;
        }

        /// <summary>window 消毒：NaN/±Inf/负 ⇒ 0（不重置）+ dirty。</summary>
        public static float SanitizeWindow(float window, out bool dirty)
        {
            dirty = false;
            if (float.IsNaN(window) || float.IsInfinity(window) || window < 0f)
            {
                dirty = true;
                return 0f;
            }
            return window;
        }

        /// <summary>immune_at 消毒：负 ⇒ 0（永不免疫）+ dirty。</summary>
        public static int SanitizeImmuneAt(int immuneAt, out bool dirty)
        {
            dirty = false;
            if (immuneAt < 0)
            {
                dirty = true;
                return 0;
            }
            return immuneAt;
        }

        /// <summary>
        /// 距上次施加的秒数消毒：NaN / 负 / −Inf ⇒ 0（**按窗口内**处理，脏时钟不该让递减变弱）；
        /// **+Inf 保留**（= 「很久以前」的合法哨兵值 ⇒ 会判为窗口外、计数归零）。
        /// </summary>
        public static float SanitizeElapsed(float secondsSinceLast)
        {
            if (float.IsNaN(secondsSinceLast) || secondsSinceLast < 0f
                || float.IsNegativeInfinity(secondsSinceLast)) return 0f;
            return secondsSinceLast;
        }

        /// <summary>
        /// 半额档起点（从第几次起 ×(1−ratio)）：有免疫 ⇒ immune_at−1（免疫的那一次的前一次）；永不免疫 ⇒ 第 2 次。
        /// **单源**：<see cref="StepFactor"/> 与文档/测试同口径（禁宿主或 lint 另算一个阈值）。
        /// </summary>
        public static int HalfStepAt(int sanitizedImmuneAt)
        {
            if (sanitizedImmuneAt >= 1) return sanitizedImmuneAt - 1;
            return NeverImmuneHalfStepAt;
        }

        /// <summary>
        /// 阶梯乘数（n = 本次是第几次）：n &lt; 半额档起点 ⇒ 恰 1.0f（全额档）；否则 1 − ratio（半额档）。
        /// 免控档由 <see cref="Apply"/> 先行判掉（n ≥ immune_at ⇒ Duration 0），本函数**不**重复判免疫。
        /// ratio 已在入口消毒到 [0,1] ⇒ 结果恒 ∈ [0,1]（零 NaN/负值可能），且**封顶在一档**（与 n 无关地不再下降）。
        /// 乘性回流（把本条写回 Math.Pow）⇒ 真值表 + 窗口用例 + 源码锁三处同红。
        /// </summary>
        public static float StepFactor(float sanitizedRatio, int n, int sanitizedImmuneAt)
        {
            int halfAt = HalfStepAt(sanitizedImmuneAt);
            if (halfAt < 1) halfAt = 1;               // immune_at=1：免控档已先命中，这里只防脏算术
            if (n < halfAt) return NeutralFactor;     // 全额档：位级 1.0f（禁改成近似值）
            float retain = 1f - sanitizedRatio;
            if (retain <= MinRetainFactor) return MinRetainFactor;
            if (retain >= NeutralFactor) return NeutralFactor;
            return retain;
        }

        /// <summary>
        /// 阶梯人话（**从实值推导，禁钉字面**）：描述补全批 C（§7 #21）。
        /// <para>三档端点全部走本文件既有消毒/阶梯函数（<see cref="SanitizeRatio"/> / <see cref="SanitizeWindow"/> /
        /// <see cref="SanitizeImmuneAt"/> / <see cref="HalfStepAt"/>），不写死「前 4 次 / 第 5 次 / 第 6 次」——
        /// 那些数字只是内置 7 条（ratio 0.5 / window 3 / immune_at 6）的**偶然结果**。
        /// 未来改 valume 文案自动跟随，不会变成谎话。</para>
        /// <para>返回空串 = 未启用（调用方不出句）。</para>
        /// </summary>
        public static string DescribeLadder(SkillControlDrConfig? config)
        {
            if (config == null || !config.Value.Enabled) return "";
            SkillControlDrConfig cfg = config.Value;
            bool ratioDirty, ratioClamped, windowDirty, immuneAtDirty;
            float ratio = SanitizeRatio(cfg.Ratio, out ratioDirty, out ratioClamped);
            float window = SanitizeWindow(cfg.Window, out windowDirty);
            int immuneAt = SanitizeImmuneAt(cfg.ImmuneAt, out immuneAtDirty);
            float retain = Math.Max(MinRetainFactor, 1f - ratio);

            var sb = new System.Text.StringBuilder("同类控制递减：");
            if (window > 0f) sb.Append(Fmt(window)).Append(" 秒内");

            int halfAt = HalfStepAt(immuneAt);
            if (immuneAt >= 1)
            {
                sb.Append("前 ").Append(Math.Max(1, immuneAt - 2)).Append(" 次全额");
                if (retain < NeutralFactor && halfAt >= 1)
                {
                    sb.Append("、第 ").Append(halfAt).Append(" 次减半（×").Append(Fmt(retain)).Append("）");
                }
                sb.Append("、第 ").Append(immuneAt).Append(" 次起完全免控");
            }
            else
            {
                // 永不免疫：阶梯缺端点 ⇒ 半额平台（第 2 次起恒为 1−ratio，不再下降）。
                sb.Append("第 ").Append(NeverImmuneHalfStepAt).Append(" 次起时长");
                if (retain < NeutralFactor) sb.Append("×").Append(Fmt(retain));
                else sb.Append("不再递减");
                sb.Append("（不免疫）");
            }
            return sb.ToString();
        }

        private static string Fmt(float value)
        {
            if (!float.IsFinite(value)) return "0";
            double rounded = System.Math.Round((double)value, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 本次施加的递减裁决（阶梯数学的**唯一实装**；真值表见 tests/SkillControlDrTests.cs）：
        /// 全额档 / 半额档 / 免控档三选一，与 <see cref="StepFactor"/> + <see cref="HalfStepAt"/> 同一口径。
        ///
        /// <paramref name="baseDurAfterPassive"/> = 宿主已算好的 `baseDur × Max(0.1, ControlDurationMultiplier)`；
        /// <paramref name="count"/> = 账本里该 (目标, 种类, 技能) 的上一次计数（无记录传 0）；
        /// <paramref name="secondsSinceLast"/> = now − 上次施加时刻（无记录传 float.PositiveInfinity 即可）。
        ///
        /// 返回：免控 ⇒ Duration 0 且 Immune=true（宿主跳过施加、**不 Record**）；否则 Duration 为最终时长、
        /// Count 为本次之后应写回账本的计数（宿主 Record）。
        /// </summary>
        public static SkillControlDrDecision Apply(
            float baseDurAfterPassive,
            SkillControlDrConfig? config,
            int count,
            float secondsSinceLast)
        {
            // ① 未配置 / 未启用：位级恒等（Factor 恰 1.0f，不乘；Duration 原样透传），计数原样返回。
            if (config == null || !config.Value.Enabled)
            {
                return new SkillControlDrDecision(
                    baseDurAfterPassive, NeutralFactor, count < 0 ? 0 : count,
                    false, false, false, false, false);
            }

            SkillControlDrConfig cfg = config.Value;
            bool ratioDirty, ratioClamped, windowDirty, immuneAtDirty;
            float ratio = SanitizeRatio(cfg.Ratio, out ratioDirty, out ratioClamped);
            float window = SanitizeWindow(cfg.Window, out windowDirty);
            int immuneAt = SanitizeImmuneAt(cfg.ImmuneAt, out immuneAtDirty);
            float elapsed = SanitizeElapsed(secondsSinceLast);

            // ② 窗口判定：window ≤ 0 = 不重置（永远在窗口内）；否则距上次 ≤ window 视为「同一串重复控」。
            bool inWindow = window <= 0f || elapsed <= window;
            int previous = count < 0 ? 0 : count;
            int n = inWindow ? previous + 1 : 1;
            if (n > MaxCount) n = MaxCount;

            // ③ 免控：第 immune_at 次**起**（n ≥ immune_at，immune_at ≥ 1 才有意义）。
            if (immuneAt >= 1 && n >= immuneAt)
            {
                return new SkillControlDrDecision(
                    0f, 0f, n, true, ratioDirty, ratioClamped, windowDirty, immuneAtDirty);
            }

            // ④ 阶梯：全额档 → 半额档（1 − ratio）；n=1 ⇒ 恰 1.0f ⇒ 首次施加位级等于被动后时长。
            float factor = StepFactor(ratio, n, immuneAt);
            float duration = factor == NeutralFactor ? baseDurAfterPassive : baseDurAfterPassive * factor;
            return new SkillControlDrDecision(
                duration, factor, n, false, ratioDirty, ratioClamped, windowDirty, immuneAtDirty);
        }
    }
}
