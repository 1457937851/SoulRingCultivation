using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 服务器校验 + 参数钳制 + 性能预算 + 技能库治理 —— 治理默认值表（纯核心层，零 Unity）。
    //
    // 三层权威模型（设计提案 §3.1，防「假校验」——施工纪律：任何消费点注释必须指明属于哪一层）：
    //   L1 写入权威：服务器（含单人房主）写世界注册表 custom_skills.json。防「超限定义进入世界」。
    //      不防：房主自己手改注册表文件（只有 L2 载入净化能兜）。
    //   L2 载入净化：LoadServerRegistry 钳 + 审计。防「旧档/手改档里的越界值」。不防：无法区分作者本意。
    //   L3 消费点兜底：定义→计划降型 + 运行时 clamp 单源。防「任何漏网越界值（含基线 CSV 未来误改）」。
    //      不防：改过的客户端整体（它可以直接跳过 clamp）。
    //   L3' 上行请求门：TeleportTargetsRequest / DashAudit / SkillStateBit 服务器侧限速。防「扇出风暴/发包洪水」。
    //      不防：客户端本地伤害与本地演出（服务器看不见——Valheim 伤害/位移/位置是 owner 客户端权威）。
    //
    // 默认值总原则（尘拍板 2026-11-30 + 提案 §3.3）：
    //   ① 能复用既有常量的**一律复用**（投射物上限 == OrbitVolleyRules.MaxVolleyCount，禁造第二个数）；
    //   ② 每条上限注释必须带「基线极值 + 余量倍数」，防未来有人把 10 改成 6；
    //   ③ 拒收时红字回显「实测值 / 上限 / 建议值」三段（文案拼装在 SkillGovernanceRules）。
    // ============================================================================================

    /// <summary>
    /// 治理上限快照（纯数据，可 cfg 覆盖）：<see cref="SkillGovernanceRules.Evaluate"/> 与
    /// <see cref="SkillGovernanceRules.ClampInPlace"/> 共用**同一实例**做判定与钳制（同表防漂移）。
    /// <para><b>上限字面量纪律（2026-12-09 订正）</b>：两函数体的上限一律取自入参 <see cref="SkillGovernanceLimitValues"/> 实例，
    /// 不写上限数字。注意它目前是评审纪律，**没有** xUnit 源码锁（旧注释声称「xUnit 源码锁」与事实不符——
    /// 实测 tests/ 内对 <c>SkillGovernanceLimits.cs</c> 零命中；真正的源码字面量锁在
    /// <c>SkillForgeLimitRulesTests.SourceLock_CoreRulesHaveNoHardcodedLimitLiterals</c>，只扫
    /// <c>SkillForgeLimitRules.cs</c>）。</para>
    /// </summary>
    public sealed class SkillGovernanceLimitValues
    {
        /// <summary>伤害倍率上限（基线极值 3.6，2.8× 余量）。</summary>
        public float MaxDmgScale = 10f;

        /// <summary>范围半径上限·米（基线极值 16.0，1.9× 余量；同管 target.radius/delivery.radius/splash_radius/payload.radius 四处）。</summary>
        public float MaxRadiusMeters = 30f;

        /// <summary>目标数上限（尘拍板 24 ≈ MaxTargetsPerCast 16 的 1.5×；基线缺省 0=不限**不碰**，只钳自定义定义）。</summary>
        public int MaxTargetsPerCastDefined = 24;

        /// <summary>单次召唤数量上限（尘拍板 2026-12-09 拆闸：工坊写门 5 / Boss 审计 3 分域；Boss 不读本值）。</summary>
        public int MaxSummonsPerSkillCast = 5;

        /// <summary>每玩家召唤合计上限（mp-client-restrict-relax R9：6→8，允许「5+3」或「4+4」；写门只钳单技，合计是运行期预算门）。</summary>
        public int MaxSummonsPerPlayer = 8;

        /// <summary>单次投射物数量上限（**复用** OrbitVolleyRules.MaxVolleyCount，源码锁禁造第二个数）。</summary>
        public int MaxProjectilesPerCast = 12;

        /// <summary>敌军传送距离上限·米（尘拍板 15：敌军传送=操纵对手位置，超过 15m 已接近「把怪扔进你家」）。</summary>
        public float EnemyTeleportMaxMeters = 15f;

        /// <summary>敌军传送数量上限·次（尘拍板 3）。</summary>
        public int EnemyTeleportMaxTargets = 3;

        /// <summary>友军传送距离上限·米（尘拍板：沿用既有 40m 上限，不收紧）。</summary>
        public float FriendlyTeleportMaxMeters = 40f;

        /// <summary>友军传送数量上限·次（尘拍板 8）。</summary>
        public int FriendlyTeleportMaxTargets = 8;

        /// <summary>引导时长上限·秒（§8.13 O9 记债接单：1800s=30min；运行期 clamp + 审计）。</summary>
        public float MaxChannelSeconds = 1800f;

        /// <summary>同目标同来源待起跳 DoT 上限（§7.2 注 2 记债接单；默认 3 = 现状，零行为变化）。</summary>
        public int MaxPendingDotsPerTarget = 3;

        /// <summary>每玩家域（Zone）实体预算（mp-client-restrict-relax R9：4→6，域是跳技能累计）。</summary>
        public int MaxZonePerPlayer = 6;

        /// <summary>每玩家陷阱（Trap）实体预算（mp-client-restrict-relax R9：4→6）。</summary>
        public int MaxTrapPerPlayer = 6;

        /// <summary>每玩家投射物实体预算（mp-client-restrict-relax R9：12→16，允许「一轮 12 + 一轮 4」连放）。</summary>
        public int MaxProjectilePerPlayer = 16;

        /// <summary>每玩家实体合计预算（mp-client-restrict-relax R9：16→24；8 人同屏最坏 8×24=192，仍有闸）。</summary>
        public int MaxEntityTotalPerPlayer = 24;

        /// <summary>派生预算阈值（G28 定稿：30 保持；超阈值红字可存非硬拦截）。</summary>
        public float BudgetThreshold = 30f;

        /// <summary>同键 VFX 节流秒数（0.25s；≤0 = 不节流；量级参照 SkillStateBitLimits.SendDebounceSeconds）。</summary>
        public float VfxThrottleSeconds = 0.25f;

        /// <summary>每玩家传送请求速率：窗口内次数上限（mp-client-restrict-relax R5 · Q3：3→8；超限改回执人话）。</summary>
        public int TeleportRequestsPerWindow = 8;

        /// <summary>传送请求速率窗口秒数。</summary>
        public float TeleportRequestWindowSeconds = 10f;

        /// <summary>每玩家位移审计（DdDashAudit）每秒上限。</summary>
        public int DashAuditPerSecond = 5;

        /// <summary>定义写入限速（次/分；为 15 单玩家创造预留）。</summary>
        public int RegistryWritesPerMinute = 30;

        /// <summary>
        /// 削韧**倍率**上限（`stagger` 载荷键；1 = 标准踉跄，0 = 关闭）。
        /// <para>**同源引用** <see cref="SkillParamRules.MaxStaggerMul"/>（禁造第二个数）：语法层硬拒、面板实时红字、写门判定
        /// 三面同一张尺。0 = 关闭是合法值，故本字段不作「≤0 即关闭」语义使用（San 会把非正值收敛回默认）。</para>
        /// </summary>
        public float MaxStaggerMul = SkillParamRules.MaxStaggerMul;

        /// <summary>
        /// 击退**倍率**上限（`knockback` 载荷键；wire 是倍率，面板按米显示：米 = 倍率 × <see cref="SkillParamRules.KnockbackMetersPerMul"/>）。
        /// <para>**同源引用** <see cref="SkillParamRules.MaxKnockbackMul"/>（现役 10 = 100 米，与语法层同一张尺，禁造第二个数）。</para>
        /// </summary>
        public float MaxKnockbackMul = SkillParamRules.MaxKnockbackMul;

        /// <summary>
        /// 群体处决线帽（`hp_threshold` 在**群体形态**上的上限；积分片 b · I4/C3 尘拍板 0.1 = 10%）。
        /// <para>**同源引用** <see cref="SkillFinisherGovernanceRules.GroupHpThresholdCap"/>（禁造第二个数）；
        /// 单体制见 <see cref="MaxFinisherHpThresholdSingle"/>；分类单源 = <see cref="SkillFinisherGovernanceRules.Classify"/>（H10 闭集）。</para>
        /// <para>值域（数值配置批 a1 · spec §20 E8/E9）：**0 合法**（= 禁用群体处决线，任何 &gt;0 阈值都算超帽）；
        /// 负值 / NaN / ±Inf 由 <see cref="Sanitize"/> 回落缺省。读到比单体帽大时由
        /// <see cref="SkillFinisherGovernanceRules.HpThresholdCapFor"/> 收敛到单体帽（收敛不写回本字段，防配置被偷偷改值）。</para>
        /// </summary>
        public float MaxFinisherHpThresholdGroup = SkillFinisherGovernanceRules.GroupHpThresholdCap;

        /// <summary>
        /// 单体制处决线帽（`hp_threshold` 在**单体形态**上的上限；数值配置批 a1 新增 cfg 位，spec §20 E9）。
        /// <para><b>缺省 = 引用 <see cref="SkillFinisherRules.DefaultHpThreshold"/></b>（0.3f 常量本身是红线，一字不动；
        /// 本字段只是它的 cfg 注入位，缺省即拍板值 ⇒ 不注入时行为与历史逐位一致）。</para>
        /// <para>值域与群体帽同口径：**0 合法**（= 禁用单体制处决线）；负 / NaN / ±Inf ⇒ <see cref="Sanitize"/> 回落缺省。
        /// cfg 上调本值（如 0.9）后，工坊 meta 值域已抬到比例全值域 1.0（spec §20 E2）⇒ 本帽成为有效写闸。</para>
        /// </summary>
        public float MaxFinisherHpThresholdSingle = SkillFinisherRules.DefaultHpThreshold;

        /// <summary>
        /// **全局主倍率**（数值配置批 a1 · spec §19 三 / §20 E4+E13）：乘**所有技能伤害**的总缩放，服主负责平衡。
        /// <para>作用域（E4 裁决，宿主侧）：单点注入乘算器 <c>CombatDamageApplier.ComputeSkillDamage</c> 的 dmgMult/yearMult 处；
        /// 登记不吃主倍率的漏口：领域脉冲 / 反伤 incoming / ally_share·redirect / 原版 SE DoT / 控制台诊断 / 处决致死额 HP×50。</para>
        /// <para><b>引擎不读本值</b>：主倍率**不计积分**（积分只付设计强度，不付服主平衡旋钮）——xUnit 反向锁
        /// <see cref="SkillForgeIntegralRules.Estimate"/> 不随本字段变化。</para>
        /// <para>Sanitize（E8）：≤ 0 / NaN / ±Inf 一律回落 1.0（主倍率没有「关掉伤害」语义，0 = 坏 cfg）。</para>
        /// </summary>
        public float GlobalSkillDamageMultiplier = 1f;

        /// <summary>全默认快照（xUnit 与缺省消费共用；构造时即全部合法值）。</summary>
        public static readonly SkillGovernanceLimitValues Defaults = new SkillGovernanceLimitValues();

        public SkillGovernanceLimitValues Clone()
        {
            return (SkillGovernanceLimitValues)MemberwiseClone();
        }

        /// <summary>
        /// cfg 覆盖值收敛（非法值回落默认）：cfg 手改可能写进负数/NaN/0，消费端一律走本方法兜底。
        /// 判定与钳制共读同一实例 ⇒ 收敛一次即可。
        /// </summary>
        public void Sanitize(SkillGovernanceLimitValues fallback = null)
        {
            var d = fallback ?? Defaults;
            MaxDmgScale = San(MaxDmgScale, d.MaxDmgScale);
            MaxRadiusMeters = San(MaxRadiusMeters, d.MaxRadiusMeters);
            MaxTargetsPerCastDefined = SanI(MaxTargetsPerCastDefined, d.MaxTargetsPerCastDefined);
            MaxSummonsPerSkillCast = SanI(MaxSummonsPerSkillCast, d.MaxSummonsPerSkillCast);
            MaxSummonsPerPlayer = SanI(MaxSummonsPerPlayer, d.MaxSummonsPerPlayer);
            MaxProjectilesPerCast = SanI(MaxProjectilesPerCast, d.MaxProjectilesPerCast);
            EnemyTeleportMaxMeters = San(EnemyTeleportMaxMeters, d.EnemyTeleportMaxMeters);
            EnemyTeleportMaxTargets = SanI(EnemyTeleportMaxTargets, d.EnemyTeleportMaxTargets);
            FriendlyTeleportMaxMeters = San(FriendlyTeleportMaxMeters, d.FriendlyTeleportMaxMeters);
            FriendlyTeleportMaxTargets = SanI(FriendlyTeleportMaxTargets, d.FriendlyTeleportMaxTargets);
            MaxChannelSeconds = San(MaxChannelSeconds, d.MaxChannelSeconds);
            MaxPendingDotsPerTarget = SanI(MaxPendingDotsPerTarget, d.MaxPendingDotsPerTarget);
            MaxZonePerPlayer = SanI(MaxZonePerPlayer, d.MaxZonePerPlayer);
            MaxTrapPerPlayer = SanI(MaxTrapPerPlayer, d.MaxTrapPerPlayer);
            MaxProjectilePerPlayer = SanI(MaxProjectilePerPlayer, d.MaxProjectilePerPlayer);
            MaxEntityTotalPerPlayer = SanI(MaxEntityTotalPerPlayer, d.MaxEntityTotalPerPlayer);
            BudgetThreshold = San(BudgetThreshold, d.BudgetThreshold);
            VfxThrottleSeconds = float.IsNaN(VfxThrottleSeconds) || VfxThrottleSeconds < 0f ? d.VfxThrottleSeconds : VfxThrottleSeconds;
            TeleportRequestsPerWindow = SanI(TeleportRequestsPerWindow, d.TeleportRequestsPerWindow);
            TeleportRequestWindowSeconds = San(TeleportRequestWindowSeconds, d.TeleportRequestWindowSeconds);
            DashAuditPerSecond = SanI(DashAuditPerSecond, d.DashAuditPerSecond);
            RegistryWritesPerMinute = SanI(RegistryWritesPerMinute, d.RegistryWritesPerMinute);
            MaxStaggerMul = San(MaxStaggerMul, d.MaxStaggerMul);
            MaxKnockbackMul = San(MaxKnockbackMul, d.MaxKnockbackMul);
            // 处决线帽走 SanCap 而不是 San：0 是**合法语义值**（= 禁用该档处决线），不是脏值。
            MaxFinisherHpThresholdGroup = SanCap(MaxFinisherHpThresholdGroup, d.MaxFinisherHpThresholdGroup);
            MaxFinisherHpThresholdSingle = SanCap(MaxFinisherHpThresholdSingle, d.MaxFinisherHpThresholdSingle);
            // 主倍率：≤0 回落 1.0（没有「关掉伤害」语义；E8）
            GlobalSkillDamageMultiplier = San(GlobalSkillDamageMultiplier, d.GlobalSkillDamageMultiplier);
        }

        private static float San(float v, float d)
        {
            return float.IsNaN(v) || float.IsInfinity(v) || v <= 0f ? d : v;
        }

        /// <summary>
        /// 处决线帽专用收敛（数值配置批 a1 · spec §20 E8）：**0 合法**（0 = 禁用该档处决线，任何 &gt;0 阈值都超帽）；
        /// 负值 / NaN / ±Inf 回落缺省。**不做 group ≤ single 收敛**——那条比较在
        /// <see cref="SkillFinisherGovernanceRules.HpThresholdCapFor"/> 读侧单源执行（本方法不写回，防配置被静默改值）。
        /// </summary>
        private static float SanCap(float v, float d)
        {
            return float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? d : v;
        }

        private static int SanI(int v, int d)
        {
            return v <= 0 ? d : v;
        }
    }

    /// <summary>
    /// 每玩家滑窗限速窗口（宿主按 peer 存；纯函数判定见 <see cref="SkillRateLimitRules.Admit"/>）。
    /// </summary>
    public sealed class SkillRateLimitWindow
    {
        public float StartedAt;
        public int Count;
    }

    /// <summary>
    /// 上行请求限速纯函数（G43 SkillStateBitLimits 先例的通用化；三个上行口共用同一份语义，禁各自造限速）。
    /// 时间由调用方注入（xUnit 直测，禁 Time.time）。
    /// </summary>
    public static class SkillRateLimitRules
    {
        /// <summary>
        /// 滑窗判定：limit &lt;= 0 = 不限（恒放行）；时钟 NaN = 放行（安全侧，时钟异常不吞正常操作）；
        /// 窗口过期重开；窗口内 count ≥ limit ⇒ 拒。
        /// </summary>
        public static bool Admit(ref SkillRateLimitWindow window, float now, int limit, float windowSeconds)
        {
            if (limit <= 0) return true;
            if (float.IsNaN(now)) return true;
            float w = windowSeconds > 0f ? windowSeconds : 1f;
            if (window == null)
            {
                window = new SkillRateLimitWindow { StartedAt = now, Count = 1 };
                return true;
            }
            if (now - window.StartedAt >= w || now < window.StartedAt)
            {
                window.StartedAt = now;
                window.Count = 1;
                return true;
            }
            if (window.Count >= limit) return false;
            window.Count++;
            return true;
        }
    }

    /// <summary>
    /// VFX 同键节流纯函数（M7 PhantomRules.ShouldPlaySound 先例同型）：
    /// throttle ≤ 0 = 不节流；timeSinceLast &lt; 0（首次/未记录）= 放行；NaN/Infinity（时钟异常）= 放行（安全侧）。
    /// </summary>
    public static class SkillVfxThrottleRules
    {
        public static bool ShouldSpawn(float timeSinceLast, float throttleSeconds)
        {
            if (throttleSeconds <= 0f) return true;
            if (timeSinceLast < 0f) return true;
            if (float.IsNaN(timeSinceLast) || float.IsInfinity(timeSinceLast)) return true;
            return timeSinceLast >= throttleSeconds;
        }

        /// <summary>
        /// 节流键拼装（P2-3）：<c>skillId|prefabName</c>（不同技能同 prefab 不互相压制）；
        /// skillId 空/未知（调用点没有施放上下文）回落 prefabName（全局共享名额，可接受）。
        /// </summary>
        public static string Key(string skillId, string prefabName)
        {
            string prefab = string.IsNullOrEmpty(prefabName) ? "?" : prefabName;
            return string.IsNullOrEmpty(skillId) ? prefab : skillId + "|" + prefab;
        }
    }
}
