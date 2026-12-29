using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m14 S05 亚格鲁斯「火焰新星」原版载体直放（范式 A 第三棒：Aoe 载体）
    //
    // 范式：不自己算范围伤害，直接实例化**原版 Aoe prefab**（`aoe_nova`，原版 GoblinKing 的
    //       火焰新星载体，武器级 `spawnTrig`），落点判定 / 每秒跳伤 / TTL 自毁全部交给原版 `Aoe`；
    //       武魂伤害走 `HitData` 注入（`Aoe.Setup(..., hitData, ...)` 把伤害抄进实例字段）——
    //       **只填实例字段、不改原版资产**，零 CSV 行 / 零新 RPC / 零新持久 ZDO 键 / 零 cfg 键。
    //
    // 五条契约（改前必读，禁止顺手「补」）：
    //   ① **`useAttackSettings` 必须实例翻 1**：`aoe_nova` prefab 取证实测 `m_useAttackSettings=0`，
    //      而 `Aoe.Setup` 只在 `hitData != null && m_useAttackSettings` 成立时才把 HitData 的
    //      `m_damage/m_blockable/m_dodgeable/m_attackForce/m_backstabBonus/m_toolTier/m_skill` 抄进实例
    //      （反编译 `Aoe.cs:531-545`）——不翻就永远按 prefab 自带 `fire=100` 打，武魂伤害全丢。
    //      翻法是**实例字段**（`aoe.m_useAttackSettings = true`），prefab 资产一字不动。
    //   ② **每跳 = 有效总量 ÷ 跳数**（`PerTickDamage`）：原版新星是 `ttl=10s / hitInterval=1s` 的持续火场
    //      ⇒ 站满全程共 10 跳。旧真身槽 1（CSV 行 `S05_A06` 火灵熔爆）的输出由两块构成——
    //      `damage` 块 1 份 + `dot` 块（`scale=0.7 × 6 跳` ≈ 4.2 份）≈ **合计 5.2 份**；而本载体只消费
    //      `damage` 块、不复刻 `dot`（原版 Aoe 自己每跳一次，再挂 mod DoT 就是双写）⇒ 尘 2026-12
    //      **平衡裁决 B1：`TotalPlanMultiplier = 5.2`**，让「站满 10 秒 ≈ 旧槽 1 总输出（damage+dot 合计）」，
    //      未被复刻的 `dot` 由这个倍率补偿。与 m11 光束的 3 倍口径不是同一回事（那是保「3 落点重叠」DPS）。
    //   ③ **不吃真身增伤乘区**：真身乘区由 `CombatDamageApplier.ComputeSkillDamage` 内的
    //      `TrueBodyInput.IsMonsterSkillCastActive` 门控（只有怪物技施放期置真）；机制位从不置该标记 ⇒ 恒 1。
    //      与文件内的「交付倍率恒 1」（`ComputePayloadCoeff(…, 1f, 1f)`）不是同一件事，两个都 =1 但来源不同。
    //   ④ **根 ZNetView 绝不能剥**：`Aoe.CustomFixedUpdate` 首行 `if (m_nview != null && !m_nview.IsOwner()) return;`
    //      ——有网络面但本端不是 Owner 时它什么都不做；剥了根网络面则 `m_nview == null`，看着能跑，但队友端
    //      收不到这个 ZDO（火场对朋友不可见 = 假演出）。保留根网络面 ⇒ 原版同步链把火场复制给队友，零新 RPC。
    //      销毁：原版 `m_ttl` 到期自毁为主（`Aoe.CustomFixedUpdate` 尾部 `ZNetScene.instance.Destroy`），
    //      `ZNetDestroyUtil.ScheduleDestroyTree` 只作 ttl+1s 兜底（禁裸 `UnityEngine.Object.Destroy`）。
    //   ⑤ **点光保真蓝色，禁染色**：原版 `aoe_nova` 点光实测 RGBA(0.070, 0.757, 0.992)、新星演出
    //      `fx_goblinking_nova` 点光 RGBA(0.228, 0.457, 1)——**都是蓝紫**，这是原版「新星」的观感，
    //      不要因为 S05 是火系就顺手调火橙（m11 光束调火橙是尘对**光束**的单独裁决，不适用于新星）。
    //      本文件与运行时因此**没有任何染色代码**（源码锁钉住）。
    //
    // 另两条实现口径（与「联机安全 / 保真」直接相关）：
    //   · **友军伤害关闭（刻意偏离 prefab 默认）**：本载体由玩家在真身里施放，`Aoe.ShouldHit` 的
    //     阵营判据是「`BaseAI.IsEnemy(owner, target)` 为假时，只要 `m_hitFriendly` 为真就放行」——
    //     原版 prefab 是 Boss 丢给玩家吃的，`m_hitFriendly` 默认为真 ⇒ 队友与驯服动物会被烧。
    //     故运行时把**实例**的 `m_hitFriendly=false`、`m_hitEnemy=true`、`m_hitOwner=false` 显式写上。
    //     **例外（如实）**：判据里还有一条 `component.GetBaseAI() && GetBaseAI().IsAggravatable() && m_owner.IsPlayer()`
    //     也会把目标算作「敌人」——`m_aggravatable=true` 的驯服生物（如驯服 Lox 一族）与 mod 自己的友方召唤物
    //     仍会被烧。这是原版 `Aoe` 的本性，**`m_hitFriendly=false` 挡不住**，属已知边界（不是本载体的 bug）。
    //   · **落点 = 身前 4.51m**：原版 `Attack` 的 Area 分支在原点
    //      `attackOrigin + up*m_attackHeight + forward*m_attackRange` 生成载体（反编译 `Attack.cs:1053`），
    //     GoblinKing_Nova 的 weapon 取证值就是 `range=4.51 / height=0.36`。本载体照原版落点，
    //     不贴身放（贴身 = 半径 10m 的火场直接盖住施法者脚下，观感与原版差一截）。
    //
    // 取证来源（反编译副本 = assembly_valheim 1.0.21 / ilspy，行号供复核）：
    //   `Aoe.Setup:517-553`（`m_useAttackSettings` 门控 :531-545；`hitData` 始终存进 `m_hitData` :551）、
    //   `Aoe.CustomFixedUpdate:309-410`（Owner 门 :311、非触发器按 `m_hitInterval` 反复 `Initiate` :332-339、
    //     `m_ttl` 到期自毁 :400-408）、`Aoe.Initiate:418`（`CheckHits` → 半径内逐个 `OnHit`）、
    //   `Aoe.OnHit:589-757`（技能因子 `:598-601`、`HitData` 重建 `:706-721`、`RaiseSkill` :746-750）、
    //   `Aoe.ShouldHit:467-506`（阵营/友军/闪避判据）、`Attack.cs:1053`（Area 分支 origin 公式）。
    // ============================================================================================

    /// <summary>
    /// 原版 Aoe 载体参数档（m14 S05 火焰新星）：prefab 名 / 半径 / ttl / 跳间隔 / 落点偏移 /
    /// 总量倍率 / 手感（可闪避、可格挡、推力、背刺）/ 借用行 id。
    /// 除 <see cref="TotalPlanMultiplier"/> 与 <see cref="ForwardOffsetMeters"/> 属平衡手感面外，
    /// 其余全部是「原版保真」取证值。
    /// </summary>
    public readonly struct VanillaNovaProfile
    {
        public VanillaNovaProfile(
            bool enabled,
            string prefabName,
            float radiusMeters,
            float ttlSeconds,
            float hitIntervalSeconds,
            float forwardOffsetMeters,
            float heightMeters,
            float totalPlanMultiplier,
            bool dodgeable,
            bool blockable,
            float attackForce,
            float backstabBonus,
            string borrowSkillId)
        {
            Enabled = enabled;
            PrefabName = prefabName ?? "";
            RadiusMeters = radiusMeters;
            TtlSeconds = ttlSeconds;
            HitIntervalSeconds = hitIntervalSeconds;
            ForwardOffsetMeters = forwardOffsetMeters;
            HeightMeters = heightMeters;
            TotalPlanMultiplier = totalPlanMultiplier;
            Dodgeable = dodgeable;
            Blockable = blockable;
            AttackForce = attackForce;
            BackstabBonus = backstabBonus;
            BorrowSkillId = borrowSkillId ?? "";
        }

        /// <summary>是否启用原版 Aoe 载体直放（false = 该机制键没有登记，分派按失败诚实上报）。</summary>
        public bool Enabled { get; }

        /// <summary>原版 Aoe prefab 名（空 = 不可用档）。</summary>
        public string PrefabName { get; }

        /// <summary>火场半径（米，原版 10——prefab 自带值，本档只读来算日志与验收口径，不写回 prefab）。</summary>
        public float RadiusMeters { get; }

        /// <summary>火场寿命（秒，原版 10；prefab 自管理自毁，**禁挂/禁改 `TimedDestruction`**）。</summary>
        public float TtlSeconds { get; }

        /// <summary>跳伤间隔（秒，原版 1）。</summary>
        public float HitIntervalSeconds { get; }

        /// <summary>落点前移量（米，原版 `Attack.m_attackRange`=4.51）。</summary>
        public float ForwardOffsetMeters { get; }

        /// <summary>落点抬高量（米，原版 `Attack.m_attackHeight`=0.36）。</summary>
        public float HeightMeters { get; }

        /// <summary>
        /// 伤害总量倍率（本档 = 1）：有效总量 = 计划总量 × 本值，再按跳数摊分。
        /// 改这个值等于改 Boss 强度，属平衡面，须尘重新拍板。
        /// </summary>
        public float TotalPlanMultiplier { get; }

        /// <summary>可闪避（原版 1：翻滚无敌帧能躲掉每一跳）。</summary>
        public bool Dodgeable { get; }

        /// <summary>可格挡（原版 0：火场伤害不可格挡，与 m11 光束的「可格挡」相反）。</summary>
        public bool Blockable { get; }

        /// <summary>推力（原版 0）。</summary>
        public float AttackForce { get; }

        /// <summary>背刺倍率（原版 1）。</summary>
        public float BackstabBonus { get; }

        /// <summary>借用 CSV 伤害计划的技能 id（运行时 `SkillPrimitiveRunner.TryGetPlan` 解析）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档。</summary>
        public static readonly VanillaNovaProfile Disabled =
            new VanillaNovaProfile(false, "", 0f, 0f, 0f, 0f, 0f, 0f, false, false, 0f, 0f, "");
    }

    /// <summary>
    /// 原版 Aoe 载体直放（m14 S05 火焰新星）的常量、跳伤换算与参数档真源。
    /// 契约全文见本文件头；宿主层（<c>src/VanillaNovaRuntime.cs</c>）只许从这里取名字与数值。
    /// </summary>
    public static class VanillaNovaRules
    {
        // ---------- 原版保真定档（取证结论，禁随手动） ----------

        /// <summary>
        /// 原版火焰新星 Aoe prefab 名（唯一取件名，运行时零其它字面量）。
        /// <para>
        /// 取证出处：原版 `GoblinKing_Nova` 武器的 `Attack.m_spawnOnTrigger`（inventory S05 节：
        /// `Area` 攻击、`spawnTrig=aoe_nova`；`aoe_nova` 在 ZNetScene 注册表命中，取证档案 §五）。
        /// 与「亚格鲁斯（GoblinKing）」身份天然对齐。
        /// </para>
        /// <para>
        /// **刻意不入玩家可选白名单** <c>SkillVanillaProjectileCatalog</c>（那是 CSV `prefab=` 参数的值域）；
        /// Boss 专属载体走本机制表，两名表互不干涉。
        /// </para>
        /// </summary>
        public const string PrefabName = "aoe_nova";

        /// <summary>火场半径（米，取证值 10；仅日志/验收口径，prefab 自带）。</summary>
        public const float RadiusMeters = 10f;

        /// <summary>
        /// 火场寿命（秒，取证值 10；prefab 自管理自毁，禁挂/禁改 `TimedDestruction`）。
        /// **行为依赖**：跳数 = <see cref="TtlSeconds"/> ÷ <see cref="HitIntervalSeconds"/>（现 10 跳），
        /// 单跳 = 有效总量 ÷ 跳数 ⇒ **改这个值等于改伤害总量**，不是「只算日志」的展示字段。
        /// <para>
        /// m14 端内回归 FAIL2 收敛：本值现在**同时钉到载体实例**（`aoe.m_ttl`，并把 `m_ttlMax` 归零以关掉原版
        /// Awake 的随机化），保证「实际跳数」与「摊分跳数」同源。
        /// </para>
        /// </summary>
        public const float TtlSeconds = 10f;

        /// <summary>
        /// 跳伤间隔（秒，取证值 1）。**行为依赖**同上：跳数由它与 <see cref="TtlSeconds"/> 派生
        /// （`TickCountFor`），改它同样改跳数、改单跳、改总输出。
        /// <para>
        /// m14 端内回归 FAIL2 收敛：本值现在**同时会钉到载体实例**（`aoe.m_hitInterval`，见宿主的「跳数语义实例钉住」段），
        /// 不再只是「算分用的常量」——否则伤害摊分按档、实际跳动按 prefab，两者一旦不等值总伤就静默漂移。
        /// </para>
        /// </summary>
        public const float HitIntervalSeconds = 1f;

        /// <summary>
        /// 载体是否在 ttl 到期时**再补一跳**（写给 `Aoe.m_hitAfterTtl`；本档 = false）。
        /// <para>
        /// 原版 `Aoe.CustomFixedUpdate` 尾部：`m_ttl` 减到 ≤0 时先 `if (m_hitAfterTtl) Initiate();` 再自毁
        /// （反编译 `Aoe.cs:398-408`）。摊分口径假设「站满 = <see cref="TickCountFor"/> 跳」（现 10），
        /// 若载体为 true 就会多出一整跳（总量 = 设计的 11/10）。故本档显式钉 false：
        /// <b>跳数语义与算分口径严格一致</b>，不靠资产默默决定。
        /// </para>
        /// <para>取证说明（据实）：`aoe_nova` 的 `m_hitAfterTtl` 在本仓取证档（`boss-carrier-forensics.md` §五）中未 dump，
        /// 属未测字段——本常量把它的影响归零（无论原版是 0 还是 1，本载体都恰好 10 跳），不是「抄原版值」。</para>
        /// </summary>
        public const bool HitAfterTtl = false;

        /// <summary>落点前移量（米，取证值 4.51 = 原版 `Attack.m_attackRange`；见文件头口径）。</summary>
        public const float ForwardOffsetMeters = 4.51f;

        /// <summary>落点抬高量（米，取证值 0.36 = 原版 `Attack.m_attackHeight`）。</summary>
        public const float HeightMeters = 0.36f;

        /// <summary>
        /// 伤害总量倍率（**= 5.2**，尘 2026-12 平衡裁决 B1）。
        /// <para>
        /// 出处：旧真身槽 1（`S05_A06` 火灵熔爆）的输出 = `damage` 块 1 份 + `dot` 块（`scale=0.7`、`duration=6`、
        /// `interval=1` ⇒ 6 跳 × 0.7 = 4.2 份）≈ **5.2 份**。本载体只消费 `damage` 块（`dot` 不复刻，否则与原版
        /// Aoe 的每跳结算双写），故用 5.2 倍把「站满 10 秒」的总输出补回旧槽 1 的量级。
        /// </para>
        /// <para>改这个值 = 改 Boss 强度（平衡面），须尘重新拍板；锁 `TotalPlanMultiplier_IsFivePointTwo_ForLegacySlot1Output`。</para>
        /// </summary>
        public const float TotalPlanMultiplier = 5.2f;

        /// <summary>可闪避（取证值 1）。</summary>
        public const bool Dodgeable = true;

        /// <summary>可格挡（取证值 0：火场不可格挡）。</summary>
        public const bool Blockable = false;

        /// <summary>推力（取证值 0：火场不推人）。</summary>
        public const float AttackForce = 0f;

        /// <summary>背刺倍率（取证值 1）。</summary>
        public const float BackstabBonus = 1f;

        // ---------- 载体实例字段（取证：prefab 值 → 本载体写入值） ----------

        /// <summary>
        /// `m_useAttackSettings` 写入值（**取证：prefab 自带 0，本载体必须翻 1**）。
        /// 来源见文件头契约①：不翻 1，`Aoe.Setup` 不会把注入的武魂 HitData 抄进实例，
        /// 火场永远按 prefab 自带 `fire=100` 打。锁：`UseAttackSettings_IsFlippedOnInstance`。
        /// </summary>
        public const bool UseAttackSettings = true;

        /// <summary>友军伤害（写入值 false：真身玩家施放的火场不得误伤队友；取证见文件头「友军伤害关闭」）。</summary>
        public const bool HitFriendly = false;

        /// <summary>伤害敌人（写入值 true：只烧敌对单位）。</summary>
        public const bool HitEnemy = true;

        /// <summary>伤害施法者自己（写入值 false：不烧自己）。</summary>
        public const bool HitOwner = false;

        // ---------- 演出（范式 C：原版 fx 直放） ----------

        /// <summary>
        /// 原版新星演出 prefab（`GoblinKing_Nova` 武器的 `Attack.m_triggerEffects`）。
        /// 结构：root = ZNetView + TimedDestruction(10s) + CamShaker(1.5/50)，子物件 7 个 ParticleSystem
        /// （shockwave_plane / shockwave / up_poff ×2 / pebbles / poff_ring / vfx_RockHit）+ 点光
        /// RGBA(0.228, 0.457, 1)（**蓝**，保真不染色）。
        /// </summary>
        public const string FxPrefab = "fx_goblinking_nova";

        /// <summary>
        /// 原版新星「吼声」prefab（`GoblinKing_Nova` 武器的 `Attack.m_trailStartEffects`）。
        /// 取证：**纯音频资产**（root = TimedDestruction(10s) + ZSFX + AudioSource，零 ParticleSystem 零 Light）——
        /// 别把它当视觉资产找粒子。"vo" = voice-over。
        /// </summary>
        public const string VoicePrefab = "fx_goblinking_vo_nova";

        /// <summary>
        /// 演出实例存活秒数（秒）：原版 `fx_goblinking_nova` 的 `TimedDestruction` 是 10s，加 1s 余量让尾粒子自然散完。
        /// 剥掉 `TimedDestruction` 后由 mod 兜底销毁接管，故必须自带这个寿命。
        /// <para>
        /// **故意不从 `TtlSeconds` 派生**（虽然两者现都 = 10s）：一个是**机制火场**的 ttl（行为口径，改它改伤害总量），
        /// 一个是**原版 fx 资产的**自毁时长（观感口径，跟着 fx 走）。数值相同是巧合，派生会把两个独立来源焊死。
        /// </para>
        /// </summary>
        public const float PresentFxLifetimeSeconds = 11f;

        /// <summary>兜底销毁余量（秒）：ttl + 1s，原版自毁为主，兜底只防「自毁没跑」的残余。</summary>
        public const float BackupLifetimeMarginSeconds = 1f;

        /// <summary>兜底销毁时刻（秒）= <see cref="TtlSeconds"/> + <see cref="BackupLifetimeMarginSeconds"/>。</summary>
        public const float BackupLifetimeSeconds = TtlSeconds + BackupLifetimeMarginSeconds;

        // ---------- 借用行（伤害计划） ----------

        /// <summary>
        /// 借用行的技能 id。
        /// 本载体只消费该行的 `damage` 效果块（`dot` 不消费——原版 Aoe 自己每跳一次，再挂 mod DoT 会双写）。
        /// <para>【S 系落库波 2026-12-07】`S05_A06` → <c>S05_A08a</c>：新库 #6「亚格嗜血」只有 apply_buff lifesteal，
        /// 无 damage 块（借了等于新星沒伤害）；#8「亚格焰息」是 S05 唯一 fire damage 行。</para>
        /// </summary>
        public const string BorrowSkillId = "S05_A08a";

        /// <summary>本载体登记的机制键（S05 亚格鲁斯真身槽 1「火焰新星」）。</summary>
        public const string MechanicKey = "S05_nova";

        private static readonly Dictionary<string, VanillaNovaProfile> s_profiles = BuildProfiles();

        /// <summary>
        /// 取某机制键的原版 Aoe 载体档；未登记 / 未知 / 空键回落 <see cref="VanillaNovaProfile.Disabled"/>。
        /// 结构照 <see cref="VanillaBeamRules.BeamProfileFor"/> / <see cref="RootBarrageRules.RootBarrageProfileFor"/> 同构：
        /// 表是唯一真源，取值只做原样透出（档内数值已是定档常量，运行时不再二次钳制）。
        /// </summary>
        public static VanillaNovaProfile NovaProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return VanillaNovaProfile.Disabled;
            VanillaNovaProfile p;
            return s_profiles.TryGetValue(mechanicKey, out p) ? p : VanillaNovaProfile.Disabled;
        }

        /// <summary>
        /// 火场跳数 = 寿命 ÷ 跳间隔（原版 10 ÷ 1 = 10 跳）。NaN / 非正参数 ⇒ 1（不做无意义的除法）。
        /// 跳数**从档内两个时间常量派生**，不另写一份 `TickCount=10` 常量（参数单源）。
        /// </summary>
        public static int TickCountFor(float ttlSeconds, float hitIntervalSeconds)
        {
            if (float.IsNaN(ttlSeconds) || float.IsInfinity(ttlSeconds) || ttlSeconds <= 0f) return 1;
            if (float.IsNaN(hitIntervalSeconds) || float.IsInfinity(hitIntervalSeconds) || hitIntervalSeconds <= 0f) return 1;
            int ticks = (int)Math.Round(ttlSeconds / hitIntervalSeconds, MidpointRounding.AwayFromZero);
            return ticks < 1 ? 1 : ticks;
        }

        /// <summary>
        /// 单跳伤害 = 传入总量 ÷ 跳数（「总量等值」摊分，见文件头契约②）。
        /// 调用方传的是**已乘 <see cref="TotalPlanMultiplier"/> 的有效总量**。
        /// <para>
        /// <b>m17 起本体委托单源内核 <see cref="VanillaCarrierDoseRules.PerDose"/></b>（六载体共用一份除法/除零/NaN 闸）：
        /// 本档提供「落回派生跳数 = <see cref="TickCountFor"/>(ttl, interval)」与倍率 1f（只做除法，IEEE 乘 1.0 精确，位级不变），
        /// 次序取与本源生产路径相同的**先乘后除**分支（生产侧把倍率当形参传进内核，此处倍率恒 1）。
        /// </para>
        /// <para>
        /// <b>生产路径不经此函数</b>：新星宿主 <c>DdVanillaNova</c> 直接吃内核 out 的 <c>perTick</c>
        /// （倍率是档内形参，不能写死成 1），故 <c>src/</c> 内零调用——它现在**仅作位级 oracle 兼容入口**，
        /// 被 <c>tests/VanillaNovaRulesTests</c>（契约② 的「总量等值」算术口径）与
        /// <c>tests/VanillaCarrierDoseRulesTests</c>（包装与内核/旧公式的位级对照）消费。
        /// 保留而非删除的理由：让六载体在规则层保持同一形状的公开入口，避免后人以为新星漏了一个。
        /// **新增生产调用前先想清楚倍率从哪来** —— 写死 1 会静默丢掉 5.2 倍。
        /// </para>
        /// </summary>
        public static float PerTickDamage(float planTotal, int tickCount)
        {
            return VanillaCarrierDoseRules.PerDose(planTotal, tickCount, TickCountFor(TtlSeconds, HitIntervalSeconds), 1f, true);
        }

        // 原版载体档真源表：键 = MechanicKey；本波只启用 S05（其余键零变化）。
        private static Dictionary<string, VanillaNovaProfile> BuildProfiles()
        {
            var l = new Dictionary<string, VanillaNovaProfile>(StringComparer.Ordinal);
            // S05 亚格鲁斯：原版火焰新星直放（aoe_nova / 半径 10 / ttl 10 / 每秒 1 跳 / 落点身前 4.51m 抬高 0.36m；
            // 伤害借 S05_A06 火灵熔爆计划，按 1 倍总量摊分 10 跳；可闪避不可格挡、零推力、背刺 1）。
            l[MechanicKey] = new VanillaNovaProfile(
                true, PrefabName, RadiusMeters, TtlSeconds, HitIntervalSeconds,
                ForwardOffsetMeters, HeightMeters, TotalPlanMultiplier,
                Dodgeable, Blockable, AttackForce, BackstabBonus, BorrowSkillId);
            return l;
        }
    }
}
