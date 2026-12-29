using System;

namespace DouluoDalu
{
    /// <summary>
    /// D22/F10：**引导蓄力齐放**（`delivery_params.charge_release="1"`）的纯规则单源（零 Unity 类型）。
    /// <para>
    /// 语义：引导×投射物（`channel_hold=1` + 载体 projectile）开 `charge_release=1` 时，
    /// 按住的每一拍（`interval`，缺省 0.5 秒 = <see cref="SkillChannelCarrierRules.ChannelTickDefaultSeconds"/>）
    /// 照常扣魂 / 重查目标，但**不发射**；把「已蓄把数」累计起来（每拍 +`max(1, count)`，上限
    /// <see cref="OrbitVolleyRules.MaxVolleyCount"/> = 12）。松手 / 到期 / 魂力耗尽结算（`OnRelease`）时
    /// 把已蓄把数**一次齐放**（走同一条 `DdPrimitiveProjectile.SpawnVolley` 链，自带多弹 12° 总弧散开）。
    /// 取消 / 打断仍走现有引导矩阵（`OnCancel` 丢已蓄；`still_release` / `release_on_interrupt` 走 Release 齐放）。
    /// </para>
    /// <para>
    /// <b>单源纪律</b>：拍数累计、上限钳制、松手发数、环绕视觉剑数全部收敛到本类，宿主
    /// （<c>DdPrimitiveChannel</c> / <c>DdOrbitVisual</c>）只转调，禁各写一份。
    /// 上限单源 = <see cref="OrbitVolleyRules.MaxVolleyCount"/>（禁另造 12 字面量）。
    /// </para>
    /// </summary>
    public static class SkillChargeReleaseRules
    {
        /// <summary>单次齐放的硬上限（把数）——单源引用 <see cref="OrbitVolleyRules.MaxVolleyCount"/>（= 12）。</summary>
        public const int MaxChargeShots = OrbitVolleyRules.MaxVolleyCount;

        /// <summary>该投送计划是否开启蓄力齐放（读 <see cref="DeliveryPlan.ChargeRelease"/>，不另拼条件）。</summary>
        public static bool IsChargeRelease(DeliveryPlan delivery)
        {
            return delivery != null && delivery.ChargeRelease;
        }

        /// <summary>每拍蓄几把：`count` 缺省 / 非正 ⇒ 1（与 SpawnVolley 的 `d.Count > 0 ? d.Count : 1` 同口径）。</summary>
        public static int PerTickShots(int count)
        {
            return count > 0 ? count : 1;
        }

        /// <summary>
        /// 蓄一拍后的已蓄把数：`pending + PerTickShots(count)`，钳到 [0, <see cref="MaxChargeShots"/>]。
        /// <para>越上限后保持不变（继续按住不会无限累加——上限保护，防短 interval + 长时长一次刷出上百发）。</para>
        /// </summary>
        public static int AddPending(int pending, int countPerTick)
        {
            int basePending = pending < 0 ? 0 : pending;
            int add = PerTickShots(countPerTick);
            if (basePending >= MaxChargeShots) return MaxChargeShots;
            long sum = (long)basePending + add;
            return sum > MaxChargeShots ? MaxChargeShots : (int)sum;
        }

        /// <summary>
        /// 松手（结算）时一次齐放几把：`pending` 钳到 [0, <see cref="MaxChargeShots"/>]。
        /// 0 = 一把都没蓄到（没撑到第一拍就松手 / 立即到期）⇒ 调用方不得发弹（提示 `custom_charge_none`）。
        /// </summary>
        public static int ResolveReleaseShots(int pending)
        {
            if (pending <= 0) return 0;
            return pending > MaxChargeShots ? MaxChargeShots : pending;
        }

        /// <summary>
        /// 蓄力态环绕视觉剑数（纯视觉）：已蓄把数钳到 [0, <see cref="SkillOrbitVisualRules.MaxVisualSwords"/>]。
        /// <para>缺省（未蓄）= 0 把；每蓄一拍 +1 把（`count=1` 时与拍的个数一一对应；`count&gt;1` 时跟已蓄把数走）。</para>
        /// </summary>
        public static int VisualSwordCount(int pending)
        {
            if (pending <= 0) return 0;
            return pending > SkillOrbitVisualRules.MaxVisualSwords ? SkillOrbitVisualRules.MaxVisualSwords : pending;
        }

        /// <summary>
        /// 联机表现 C · Wave 3（kind 6 零新包）：**远端估算**引导 elapsed 秒后应显示几把
        /// （与 <c>DdPrimitiveChannel</c> 逐拍 <see cref="AddPending"/> + <see cref="VisualSwordCount"/> 同式）。
        /// <para>
        /// 拍数 = <c>floor((elapsed + 1e-4) / tick)</c>（1e-4 容差抵浮点拍边界）；每拍 <see cref="PerTickShots"/> 把；
        /// 钳到 <see cref="MaxChargeShots"/> 再经 <see cref="VisualSwordCount"/>。
        /// 非正 / 非有限 elapsed ⇒ 0；tick 非正 / 非有限 ⇒ 回落 <see cref="SkillChannelCarrierRules.ChannelTickDefaultSeconds"/>。
        /// 相位误差上限 = 1 tick（网络延迟 + 拍累加对齐），属已接受的远端观感偏差。
        /// </para>
        /// </summary>
        public static int EstimateChargeVisualCount(float elapsedSeconds, float tickIntervalSeconds, int countPerTick)
        {
            if (!(elapsedSeconds > 0f) || float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds)) return 0;
            float tick = (tickIntervalSeconds > 0f && !float.IsNaN(tickIntervalSeconds) && !float.IsInfinity(tickIntervalSeconds))
                ? tickIntervalSeconds
                : SkillChannelCarrierRules.ChannelTickDefaultSeconds;
            long pulses = (long)Math.Floor((elapsedSeconds + 1e-4) / tick);
            long pending = pulses * PerTickShots(countPerTick);
            if (pending > MaxChargeShots) pending = MaxChargeShots;
            return VisualSwordCount((int)pending);
        }
    }
}
