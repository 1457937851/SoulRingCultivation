using System;

namespace DouluoDalu
{
    /// <summary>
    /// 一次投掷的**回手触发原因**（日志 / 探针口径）。
    /// 值一旦落地就是契约：`dd_*` 探针与回归报告按枚举名读数，禁改数值。
    /// </summary>
    public enum ThrowReturnTrigger
    {
        /// <summary>还没到任何触发点（继续飞）。</summary>
        None = 0,
        /// <summary>命中 / 入水后 <see cref="ThrowReturnRules.ReturnDelaySeconds"/> 到点回包（规格 #8 的口径）。</summary>
        HitDelayElapsed = 1,
        /// <summary>整整飞了 <see cref="ThrowReturnRules.MaxFlightSeconds"/> 还没命中（空放 / 落海 / 区域未载入）。</summary>
        TimeoutFallback = 2,
        /// <summary>弹体已被原版销毁（TTL 到点 / 被打掉 / 场景卸载）—— 立刻兜底，不给玩家丢东西。</summary>
        ProjectileGone = 3
    }

    /// <summary>
    /// B 波 · T（投掷回手 + 矛落点传送）的**纯判据单源**：所有「该不该回手 / 什么时候回 /
    /// 落点还算不算数」都在这里，宿主（<c>ThrowReturnRuntime</c> / <c>TraversalRuntime</c>）只反射取数。
    ///
    /// <para><b>为什么数值与判据必须放 Core</b>：回手是「0.35s / 8s / 30s」三个时间的组合，
    /// 而这套逻辑在端内极难稳定复现（飞行时间、命中时机、弹体被谁销毁三者叠加）。
    /// 把三段时钟做成纯函数直测，是唯一能在毫秒级卡住回归的办法；规格 §5.6 的变异 M-T-1
    /// （删超时兜底）也只有在这里才有可测出点。</para>
    ///
    /// <para><b>反编译为据</b>（`assembly_valheim.dll`，ILSpy 8.2，1.0.21）：
    /// <c>Projectile.Setup</c> :408 里 <c>if (m_respawnItemOnHit) m_spawnItem = item;</c>（:442-445）——
    /// 原件被 <c>m_spawnItem</c> 持有，命中时 <c>SpawnOnHit</c> 才用它 <c>ItemDrop.DropItem</c> 掉**副本**；
    /// <c>Projectile.OnHit</c> :570 的 <c>hitPoint</c> 就是落点；
    /// <c>m_ttl</c> 缺省 4f（:53）但矛系预制体实读 **10f**，且命中后 <c>m_ttl = m_stayTTL</c>（:709 = 1f）
    /// ⇒ 原版时钟**不能**当回手时钟（命中后只剩 1 秒），本文件的 <see cref="MaxFlightSeconds"/> 是自建时钟。</para>
    /// </summary>
    public static class ThrowReturnRules
    {
        /// <summary>
        /// 命中/入水后到回包的延迟（秒）= 规格拍板 #8 的「飞行到位后 0.35s」。
        /// 为什么不是立即回手：飞雷神的落点要在矛**看得见地扎在那儿**之后才有意义，
        /// 出手即回会让「锚点」在视觉上从未落地。
        /// </summary>
        public const float ReturnDelaySeconds = 0.35f;

        /// <summary>
        /// 整段飞行的时间上限（秒）= 规格拍板 #8 的兜底 8s。
        /// 为什么必须自建：原版 <c>m_ttl</c> 矛系实读 10f、命中后变 <c>m_stayTTL</c>=1f，
        /// 既不是「飞行上限」也不是稳定的「命中后存活」；而 <c>m_spawnOnTtl = 0</c>（三把矛实测）
        /// ⇒ 原版 TTL 到点只销毁不落物，矛就永久没了。8s 比矛系 10s 早，
        /// 保证「兜底先于原版销毁」这条顺序不是靠运气。
        /// </summary>
        public const float MaxFlightSeconds = 8f;

        /// <summary>
        /// 落点（飞雷神标记）的有效期（秒）= 规格 T4 的 30s。超过就当没有标记 ⇒ 回落瞄准点。
        /// </summary>
        public const float MarkValidSeconds = 30f;

        /// <summary>
        /// 回手的**技能门控**（规格拍板 #12 选项 b）：只有这个 toggle 技处于开启态，投出的矛才回背包。
        /// 为什么写死在 Core 而不是读数据：判据是「这条技开着」而不是「某条载荷存在」，
        /// 数据侧只保留 toggle 本体（<c>W04_A04a</c>），不新增任何 schema（规格 §5.3 末段）。
        /// </summary>
        public const string GatingSkillId = "W04_A04a";

        /// <summary>飞雷神没有落点时的提示（规格 T7「回落 to_aim_point + 提示」，文案单源）。</summary>
        public const string NoMarkNotice = "无投掷标记，已按瞄准点结算";

        /// <summary>
        /// `Setup` 时刻的登记判据：**这一发要不要进入本账本**（= 要不要记落点）。
        /// 三条缺一不可：总开关开、是本地玩家自己投的、原版确实会为它掉一把（<c>m_spawnItem != null</c>）。
        /// 第三条就是天然白名单：只有矛系预制体设了 <c>m_respawnItemOnHit</c>（三把矛实测 = 1），
        /// 箭矢/弩矢/法杖弹体都 <c>m_spawnItem == null</c> ⇒ 零影响（规格 T8）。
        /// </summary>
        public static bool ShouldTrackMark(bool modEnabled, bool localPlayerOwner, bool vanillaWouldDrop)
        {
            return modEnabled && localPlayerOwner && vanillaWouldDrop;
        }

        /// <summary>
        /// 是否**连武器一起接管**（把「掉地上一把」改成「飞回背包」）。
        /// 在 <see cref="ShouldTrackMark"/> 之上多一道 <paramref name="gateToggleActive"/>：
        /// 关着 ⇒ 仍记落点（飞雷神可用），但原版掉地行为原样保留（规格 T7 与 #12 互不牵连）。
        /// </summary>
        public static bool ShouldArm(bool modEnabled, bool localPlayerOwner, bool gateToggleActive, bool vanillaWouldDrop)
        {
            return ShouldTrackMark(modEnabled, localPlayerOwner, vanillaWouldDrop) && gateToggleActive;
        }

        /// <summary>
        /// 本帧该不该回手。<paramref name="returnAt"/> 只在 <paramref name="hasHit"/> 为真时有意义
        /// （= 命中时刻 + <see cref="ReturnDelaySeconds"/>）。
        ///
        /// <para><b>判据顺序是命门</b>：弹体消失**优先于**命中延迟（原版命中后 <c>m_ttl = m_stayTTL</c>=1s
        /// 就销毁，0.35s 与 1s 只差 0.65s，先判存活才能保证「绝不丢」）；超时兜底放最后（命中过的投掷
        /// 已经有更早的触发点，不该被 8s 再触发第二次）。</para>
        /// </summary>
        public static ThrowReturnTrigger Decide(
            bool projectileAlive, bool hasHit, float returnAt, float flightStartedAt, float now)
        {
            if (!projectileAlive) return ThrowReturnTrigger.ProjectileGone;
            if (hasHit && now >= returnAt) return ThrowReturnTrigger.HitDelayElapsed;
            if (now - flightStartedAt >= MaxFlightSeconds) return ThrowReturnTrigger.TimeoutFallback;
            return ThrowReturnTrigger.None;
        }

        /// <summary>
        /// 落点是否还在有效期（规格 T4 的 30s）。
        /// 反向时钟（<paramref name="now"/> &lt; <paramref name="markedAt"/>，联机重连后 <c>Time.time</c> 归零）
        /// 按「不新鲜」处理：宁可让玩家按瞄准点结算，也不要拿一个来路不明的时间戳当有效标记。
        /// </summary>
        public static bool IsMarkFresh(bool hasMark, float markedAt, float now)
        {
            if (!hasMark) return false;
            if (now < markedAt) return false;
            return now - markedAt <= MarkValidSeconds;
        }

        /// <summary>无落点提示的整句（带技名前缀，与位移回显同一句式）。</summary>
        public static string ComposeNoMarkNotice(string displayName)
        {
            return string.IsNullOrEmpty(displayName) ? NoMarkNotice : displayName + "：" + NoMarkNotice;
        }
    }
}
