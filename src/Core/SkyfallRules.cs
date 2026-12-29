using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// P2-7「天降件」的造型族（wire 名 = <c>def.vfx_preset</c> 的四个新值）。
    /// <see cref="None"/> = 不是天降技（<c>vfx_preset</c> 为空或既有 19 名之一）⇒ 宿主一个件都不造。
    /// </summary>
    public enum SkyfallKind
    {
        None = 0,
        /// <summary>`rain`：细长冰锥连续下落（视觉密度最高）。</summary>
        Rain = 1,
        /// <summary>`meteor`：成块火块/陨石从高处砸下，落地有尘土。</summary>
        Meteor = 2,
        /// <summary>`bolt`：竖直闪电柱，一次 1~2 道，带亮光。</summary>
        Bolt = 3,
        /// <summary>`arrow_rain`：斜向箭矢连成片段下落。</summary>
        ArrowRain = 4
    }

    /// <summary>
    /// P2 波 · 片 2 · P2-7「落雨 / 落雷表现」的纯规则单源（零 Unity）。
    ///
    /// 只回答四件事，全部可被 xUnit 逐位复现：
    ///   ① preset 名 ↔ <see cref="SkyfallKind"/> 的双向映射（未知名 ⇒ <see cref="SkyfallKind.None"/>，不抛）；
    ///   ② 四个新 preset 名（与 <see cref="PresentationResourceCatalog.VfxPresetNames"/> 的追加项同源，禁写第二份）；
    ///   ③ 节奏/并发常量（**常量 + 上限收敛**，本波不新增 cfg 键：<c>ConfigLocalizationRules.Count</c> 锁在 190）；
    ///   ④ 每拍件数与下落时长的取值范围（GWT T1~T4 的口径）。
    ///
    /// 与 <c>RangeVfxBudgetRules</c> 的关系：那套是「范围残留轮廓」的并发上限（<c>LingerMaxConcurrent=8</c> /
    /// <c>Ceiling=32</c>），语义与生命周期都不同（残留是可数的短命件、天降是每拍新生的落物）⇒ 只照抄
    /// 「常量 + 收敛」的形状，**不复用它的数字**（spec §5.3-2）。
    /// </summary>
    public static class SkyfallRules
    {
        // ---------------- 四个新 preset 名（软值域：旧端读到即走 switch default，不拒收） ----------------

        /// <summary>新增的 4 个 <c>vfx_preset</c> 名（顺序 = 追加到 <see cref="PresentationResourceCatalog.VfxPresetNames"/> 的顺序）。</summary>
        public static readonly IReadOnlyList<string> PresetNames = new[]
        {
            "rain", "meteor", "bolt", "arrow_rain"
        };

        // ---------------- 节奏与上限（常量单源；宿主禁写第二份字面量） ----------------

        /// <summary>节拍地板：任何配置/代码算出的间隔都不得小于它（防物件风暴）。</summary>
        public const float MinIntervalSeconds = 0.4f;

        /// <summary>同屏存活落物上限（**全局部**，所有域共享）：超出即不再新生（最旧的先落地，不淘汰）。</summary>
        public const int MaxConcurrent = 24;

        /// <summary>单拍件数上限（<see cref="CountOf"/> 的返回值恒在 [1, MaxPerPulse]）。</summary>
        public const int MaxPerPulse = 8;

        /// <summary>落物生成高度下界（域上方米数）。</summary>
        public const float SpawnHeightMin = 12f;

        /// <summary>落物生成高度上界（域上方米数）。</summary>
        public const float SpawnHeightMax = 18f;

        // ---------------- 映射 ----------------

        /// <summary>是不是天降族（= <see cref="KindOf"/> 非 None）。</summary>
        public static bool IsSkyfallPreset(string preset)
        {
            return KindOf(preset) != SkyfallKind.None;
        }

        /// <summary>preset 名 → 造型族（大小写/首尾空白不敏感；未知名/空串 ⇒ None，绝不抛）。</summary>
        public static SkyfallKind KindOf(string preset)
        {
            if (string.IsNullOrEmpty(preset)) return SkyfallKind.None;
            switch (preset.Trim().ToLowerInvariant())
            {
                case "rain": return SkyfallKind.Rain;
                case "meteor": return SkyfallKind.Meteor;
                case "bolt": return SkyfallKind.Bolt;
                case "arrow_rain": return SkyfallKind.ArrowRain;
                default: return SkyfallKind.None;
            }
        }

        /// <summary>造型族 → wire 名（None ⇒ 空串；<see cref="KindOf"/> 的逆映射）。</summary>
        public static string Wire(SkyfallKind kind)
        {
            switch (kind)
            {
                case SkyfallKind.Rain: return "rain";
                case SkyfallKind.Meteor: return "meteor";
                case SkyfallKind.Bolt: return "bolt";
                case SkyfallKind.ArrowRain: return "arrow_rain";
                default: return "";
            }
        }

        // ---------------- 节奏 ----------------

        /// <summary>
        /// 该造型族的默认节拍（秒）。恒 &gt;= <see cref="MinIntervalSeconds"/>。
        /// 密度关系按 GWT：雨（最密）&lt; 箭雨 &lt; 火雨 &lt; 落雷（最疏）。
        /// </summary>
        public static float IntervalOf(SkyfallKind kind)
        {
            switch (kind)
            {
                case SkyfallKind.Rain: return 0.45f;
                case SkyfallKind.ArrowRain: return 0.6f;
                case SkyfallKind.Meteor: return 0.75f;
                case SkyfallKind.Bolt: return 1.0f;
                default: return 0f;   // None = 不排拍（宿主按 0 判「不造件」）
            }
        }

        /// <summary>把任意间隔钳进 [<see cref="MinIntervalSeconds"/>, +∞)；None/脏值（&lt;=0/NaN）也钳到地板。</summary>
        public static float ClampInterval(float interval)
        {
            if (float.IsNaN(interval) || interval <= 0f) return MinIntervalSeconds;
            return interval < MinIntervalSeconds ? MinIntervalSeconds : interval;
        }

        /// <summary>该造型族的落物下落时长（秒）：闪电最快、箭雨最慢。</summary>
        public static float FallDurationOf(SkyfallKind kind)
        {
            switch (kind)
            {
                case SkyfallKind.Bolt: return 0.22f;
                case SkyfallKind.Rain: return 0.5f;
                case SkyfallKind.Meteor: return 0.55f;
                case SkyfallKind.ArrowRain: return 0.65f;
                default: return 0.5f;
            }
        }

        // ---------------- 件数 ----------------

        /// <summary>
        /// 单拍件数（GWT 口径：火雨 3~6 块 / 冰锥 4~8 根 / 落雷 1~2 道 / 箭雨 3~5 支）。
        /// <paramref name="roll"/> = 宿主给的伪随机整数（任意 int 都可以；本函数只做确定性取模，可复现）。
        /// <para>
        /// 与 spec §5.3-2 的「count ∈ [1,3]」摘要相比，这里按 §5.2 的 GWT 表取值（T1 明写 3~6 块、
        /// T3 明写 1~2 道）：GWT 是验收合同，摘要行是草图。两条口径的**上限**都由 <see cref="MaxPerPulse"/>
        /// 兜住，风暴风险仍由 <see cref="MaxConcurrent"/> 控制。
        /// </para>
        /// </summary>
        public static int CountOf(SkyfallKind kind, int roll)
        {
            int lo;
            int hi;
            switch (kind)
            {
                case SkyfallKind.Meteor: lo = 3; hi = 6; break;
                case SkyfallKind.Rain: lo = 4; hi = 8; break;
                case SkyfallKind.Bolt: lo = 1; hi = 2; break;
                case SkyfallKind.ArrowRain: lo = 3; hi = 5; break;
                default: return 0;
            }
            int span = hi - lo + 1;
            int idx = roll % span;
            if (idx < 0) idx += span;
            int count = lo + idx;
            if (count < 1) return 1;
            return count > MaxPerPulse ? MaxPerPulse : count;
        }

        /// <summary>
        /// 从某个落物的**进度**算它该在哪（0 = 出生高度、1 = 地面），纯函数便于端内偏离时复算。
        /// 匀速下落（不做重力加速度：视觉上「砸下来」比「飘下来」更像天降，且与 <see cref="FallDurationOf"/> 一对一）。
        /// </summary>
        public static float ProgressAt(float elapsedSeconds, float fallSeconds)
        {
            if (fallSeconds <= 0f) return 1f;
            float t = elapsedSeconds / fallSeconds;
            if (float.IsNaN(t) || t <= 0f) return 0f;
            return t >= 1f ? 1f : t;
        }

        /// <summary>落物起点高度（在 [<see cref="SpawnHeightMin"/>, <see cref="SpawnHeightMax"/>] 内按 roll 取值）。</summary>
        public static float SpawnHeightFor(int roll)
        {
            int span = (int)(SpawnHeightMax - SpawnHeightMin) + 1;
            int idx = roll % span;
            if (idx < 0) idx += span;
            return SpawnHeightMin + idx;
        }
    }
}
