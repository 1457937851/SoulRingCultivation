using System;

namespace DouluoDalu
{
    /// <summary>
    /// 作物催熟**档位**（B 波 · B5）。世界钩子 <c>HandleW17</c> 按旗标选定一档，再交给催熟管线
    /// <c>WorldHookRuntime.ApplyPlantAccelerationOnOwner</c>：
    /// <list type="bullet">
    /// <item><description><see cref="Ripen"/>：温和催熟（`w17_ripen` 作物成熟）——按 <c>0.25 · accel</c> 推进已生长时间，
    /// **逐位等于 B5 之前的行为**（老档手感零变化）。</description></item>
    /// <item><description><see cref="Mature"/>：一次全熟（`w17_harvest` 丰收领域）——不看等级/环数，直接把作物推到成熟。</description></item>
    /// </list>
    ///
    /// <para><b>为什么需要这一档（审察 M2 订正后的真价值）</b>：B5 之前的算式是「先回拨
    /// <c>growTime · clamp01(0.25·accel)</c>，再把已生长时间乘一次 <c>accel</c>」，净推进 =
    /// <c>0.25 · accel² · growTime</c> ⇒ <b>accel ≥ 2 今天就已经一次成熟</b>（不是草案 R1 写的 ≥4）。
    /// 所以本档解决的不是「让本来不熟的变熟」，而是三件别的事：① <b>低环保底</b>——10 级 0 环 accel=1.1 只推 30%，
    /// 新角色第一批种子靠丰收领域根本收不了；② <b>语义确定</b>——「就熟」而不是「看等级推 25~80%」；
    /// ③ <b>跨端一致</b>——客机施放也一次全熟（RPC 载荷位 +1，线上值见
    /// <see cref="CropMaturityRules.WireRipen"/> / <see cref="CropMaturityRules.WireMature"/>）。</para>
    ///
    /// <para><b>平衡闸</b>：本类不加「每株一次」「每次 N 株」之类的运行时帽（会与
    /// <c>DdEntityBudgetRules</c> 那套预算体系打架）；闸在数据侧——`W17_A03a` 的 <c>cd=120</c>/<c>cost_spirit=45</c>。</para>
    ///
    /// <para><b>纯核心层</b>：零 Unity / BepInEx 引用，全部算术可在离线 xUnit 直测；宿主只剩
    /// 「取 ZDO 真值 → 调本类 → 写回 <c>plantTime</c>」三段搬运，禁在宿主里再写一份 0.25/1.0 的推进公式。</para>
    /// </summary>
    public enum CropAdvance
    {
        /// <summary>
        /// 温和催熟（线上值 0，也是 RPC 缺省/未知值的回落档）：已生长时间按 <c>0.25 · accel</c> 推进。
        /// </summary>
        Ripen = 0,

        /// <summary>
        /// 一次全熟（线上值 1）：直接推满 <c>growTime</c>，**不再被 accel 二次放大**。
        /// </summary>
        Mature = 1,
    }

    /// <summary>
    /// 催熟**推进量单源**（B 波 · B5）。把「回拨多少秒 `plantTime`」「已生长时间要不要再乘 accel」两件事
    /// 收在一处，宿主只调不写公式。为什么收成纯函数：这两条恰恰是最容易写错、又最难在端内稳定复现的地方——
    /// 多乘一次 accel 在 accel≥2 时**看起来完全正常**（本来就熟），只有低环角色才会露馅。
    ///
    /// <para><b>旧算式的数学（审察 M2，防复发）</b>：回拨 <c>advance = growTime · clamp01(0.25 · accel)</c> 之后
    /// 已生长时间 = <c>advance · accel</c>，判熟用「已生长 ≥ growTime」⇒ 判据 <c>0.25 · accel² ≥ 1</c>。
    /// 因此 accel=1 → 25%、1.3 → 42%、1.5 → 56%、1.8 → 81%、<b>2.0 → 100%</b>、3 → 225%（超额）。
    /// 这组数字由 <see cref="LegacyEffectiveProgressRatio"/> 固化，只服务单测与文档，**不参与运行时**。</para>
    ///
    /// <para><b>Mature 档的铁律</b>：<see cref="MatureAdvanceSeconds"/> 就等于 <c>growTime</c>，且
    /// <see cref="ElapsedScale"/> 恒为 1 —— 两者相乘必须**恰好**等于 growTime。若沿用旧的
    /// 「advance 再乘 accel」两步走，accel=3 时已生长时间会变成 3 倍 growTime：判熟结果碰巧不变，
    /// 但 <c>Plant.UpdateHealth</c> 拿到的是伪造的衰老时间，且任何后续「按已生长时间算」的功能都会被污染
    /// （规格 §4.3 明确要求：Mature 分支不得被 accel 二次放大）。</para>
    /// </summary>
    public static class CropMaturityRules
    {
        /// <summary>
        /// 生长计时下限（秒）：与宿主原实现的 <c>Mathf.Max(10f, …)</c> **逐位一致**。
        /// 为什么是 10：`Plant.UpdateHealth` 把「种下不到 10 秒」直接判 Healthy（不受日照/地力影响），
        /// 且原版生长判据本身就按十几秒~几十分钟量级设计，小于 10 秒的 growTime 只可能是脏数据。
        /// </summary>
        public const float MinGrowTime = 10f;

        /// <summary>线上值：温和催熟（缺省/未知一律回落此档）。</summary>
        public const int WireRipen = 0;

        /// <summary>线上值：一次全熟。</summary>
        public const int WireMature = 1;

        /// <summary>
        /// growTime 收口：`m_growTimeMax &gt; 0 ? m_growTimeMax : m_growTime`，再夹到 <see cref="MinGrowTime"/> 以上。
        /// 为什么取 **max**：原版 <c>Plant.GetGrowTime()</c> 是按 <c>m_seed</c> 在
        /// <c>[m_growTime, m_growTimeMax]</c> 之间 lerp 的随机值——取上界 = 保证「判熟」对**这一株**的任何随机取值都成立
        /// （取平均会让约一半作物差一点点不熟，那才是真 bug）。
        /// NaN/负数/0 一律归一到下限：脏数据不该让整条催熟链抛异常（旧实现会走到 <c>TimeSpan.FromSeconds(NaN)</c> 抛错）。
        /// </summary>
        /// <param name="growTimeMax">`Plant.m_growTimeMax`。</param>
        /// <param name="growTime">`Plant.m_growTime`（max 未配置时的回落值）。</param>
        public static float SanitizeGrowTime(float growTimeMax, float growTime)
        {
            float raw = growTimeMax > 0f ? growTimeMax : growTime;
            if (!(raw > 0f)) raw = 0f; // 同时吃掉 NaN 与 ≤0
            return Math.Max(MinGrowTime, raw);
        }

        /// <summary>
        /// 加速倍率收口：夹在 <see cref="WorldHookRules.MinGrowAcceleration"/>–<see cref="WorldHookRules.MaxGrowAcceleration"/>
        /// （**禁在本类另写一份 4f**——上限的唯一真源是 <see cref="WorldHookRules.MaxGrowAcceleration"/>）。
        /// NaN 回落 1 倍：NaN 传下去会让 advance 变 NaN，等于「技能放了个寂寞」。
        /// </summary>
        public static float ClampAccel(float accel)
        {
            if (float.IsNaN(accel)) return WorldHookRules.MinGrowAcceleration;
            return Math.Clamp(accel, WorldHookRules.MinGrowAcceleration, WorldHookRules.MaxGrowAcceleration);
        }

        /// <summary>
        /// <see cref="CropAdvance.Ripen"/> 的回拨秒数：<c>growTime · clamp01(0.25 · accel)</c>。
        /// **逐位等于 B5 之前的宿主实现**（0.25f 与 <c>Mathf.Clamp01</c> 的比较顺序都照抄，别"优化"成除法）。
        /// </summary>
        /// <param name="growTime">已由 <see cref="SanitizeGrowTime"/> 收口过的生长时间（秒）。</param>
        public static float RipenAdvanceSeconds(float growTime, float accel)
        {
            return growTime * Clamp01(0.25f * ClampAccel(accel));
        }

        /// <summary>
        /// <see cref="CropAdvance.Mature"/> 的回拨秒数：就是 <c>growTime</c>（推满）。
        /// 结果与 accel 无关 —— 这是「一次全熟」的字面意思，也是低环保底的全部实现。
        /// </summary>
        public static float MatureAdvanceSeconds(float growTime)
        {
            return Math.Max(MinGrowTime, growTime > 0f ? growTime : 0f);
        }

        /// <summary>按档位取回拨秒数（宿主唯一入口；两档的唯一分叉点）。</summary>
        /// <param name="growTime">已由 <see cref="SanitizeGrowTime"/> 收口过的生长时间（秒）。</param>
        public static float AdvanceSeconds(CropAdvance mode, float growTime, float accel)
        {
            return mode == CropAdvance.Mature
                ? MatureAdvanceSeconds(growTime)
                : RipenAdvanceSeconds(growTime, accel);
        }

        /// <summary>
        /// 已生长时间的**倍率**：Ripen 沿用旧口径再乘一次 accel（历史行为，位置不能挪），Mature **恒 1**。
        /// 这是规格 §4.3「Mature 分支不得再被 accel 二次放大」的唯一落点——
        /// 只要 Mature 走的是本函数，宿主就不可能再自己乘错。
        /// </summary>
        public static double ElapsedScale(CropAdvance mode, float accel)
        {
            return mode == CropAdvance.Mature ? 1d : (double)ClampAccel(accel);
        }

        /// <summary>
        /// 宿主回写 <c>plantTime</c> 之后，把「读回来的真实已生长秒数」按档位缩放成给 <c>Plant.UpdateHealth</c>
        /// 与判熟用的秒数。**负数/NaN 归零**（时钟跳变时 ZDO 时间戳可能比 now 大）。
        /// </summary>
        /// <param name="rawElapsedSeconds">`now − plantTime` 的原始差值（秒，未乘倍率）。</param>
        public static double ScaleElapsedSeconds(CropAdvance mode, double rawElapsedSeconds, float accel)
        {
            if (double.IsNaN(rawElapsedSeconds) || rawElapsedSeconds <= 0d) rawElapsedSeconds = 0d;
            return rawElapsedSeconds * ElapsedScale(mode, accel);
        }

        /// <summary>
        /// 标称推进结果（新种作物 elapsed≈0 时的已生长秒数）：<c>AdvanceSeconds · ElapsedScale</c>。
        /// 只服务单测/文档的「这一档到底推了多少」，宿主用 <see cref="ScaleElapsedSeconds"/> 走真实时间戳。
        /// </summary>
        public static double NominalElapsedSeconds(CropAdvance mode, float growTime, float accel)
        {
            return (double)AdvanceSeconds(mode, growTime, accel) * ElapsedScale(mode, accel);
        }

        /// <summary>
        /// 这一档能否让**新种作物**（elapsed≈0）一次达到成熟门槛。
        /// 语义上等价于宿主里那句 <c>elapsedSec &gt;= reqGrow</c>，把「≥2 即熟」这类结论搬进可测的真值表。
        /// </summary>
        public static bool ReachesMaturity(CropAdvance mode, float growTime, float accel)
        {
            float grow = Math.Max(MinGrowTime, growTime > 0f ? growTime : 0f);
            return NominalElapsedSeconds(mode, grow, accel) >= (double)grow;
        }

        /// <summary>
        /// **旧算式**（B5 之前）的净推进比例：<c>0.25 · accel²</c>（accel 已收口）。比值 ≥1 即「一天一次就熟」。
        /// 只用于单测与文档，**运行时不调用**——它的存在就是为了让 M2 那次算错永不再犯：
        /// 谁要改回「看等级推进」的旧口径，必须先把这里的数字一起改掉，而这条测试会立刻红。
        /// </summary>
        public static float LegacyEffectiveProgressRatio(float accel)
        {
            float a = ClampAccel(accel);
            return 0.25f * a * a;
        }

        /// <summary>**旧算式**的净推进秒数：<c>0.25 · accel² · growTime</c>（可能超过 growTime，未 clamp）。</summary>
        public static float LegacyEffectiveProgress(float growTime, float accel)
        {
            return Math.Max(MinGrowTime, growTime > 0f ? growTime : 0f) * LegacyEffectiveProgressRatio(accel);
        }

        /// <summary>
        /// 线上值 → 档位。**未知值一律回落 <see cref="CropAdvance.Ripen"/>**：这是「旧端/脏包不该被解读成加强」的
        /// 保守口径（多给一档全熟是送资源漏洞，少给一档只是手感差一点）。
        /// </summary>
        public static CropAdvance ParseWire(int mode)
        {
            return mode == WireMature ? CropAdvance.Mature : CropAdvance.Ripen;
        }

        /// <summary>档位 → 线上值（RPC 载荷位）。</summary>
        public static int ToWire(CropAdvance mode)
        {
            return mode == CropAdvance.Mature ? WireMature : WireRipen;
        }

        /// <summary>
        /// 逐位复刻 <c>Mathf.Clamp01</c>（Core 层不许引 UnityEngine）：NaN 原样返回 NaN，
        /// 这样「脏 growTime 抛错」与「脏 accel 变 NaN」的行为与旧实现完全一致，不会被本片悄悄"修好"。
        /// </summary>
        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
