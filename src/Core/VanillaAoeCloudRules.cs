using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m14「S03 邪骨恶灵真身剩余技能原版对齐」第二棒（片 2：纯 Core，零 Unity / BepInEx / Harmony / Jotunn）
    //
    // 范围：S03 真身**右键「毒雾」**从「CSV 持续区域（`S03_A02` 的 `persistent_zone` = 程序化绿球 + 每 tick 全量载荷）」
    //       换成**原版毒云载体直放**（`bonemass_aoe`，范式 A：staging 实例化 → `Aoe.Setup` 注入武魂 HitData → 激活）。
    //       载体取证见 `E:/tools/dd-backlog/boss-carrier-forensics.md` §三「bonemass_aoe」。
    //
    // 原版事实（取证结论，改前必读）：
    //   * `bonemass_aoe` 根组件 = `[ZNetView, Aoe, SphereCollider]`；radius=9 / ttl=15 / hitInterval=1 /
    //     activationDelay=0 / **useAttackSettings=1** / dmg=[0]（伤害全靠武器注入）/ statusEffect=-；
    //     dodgeable=1 / blockable=0 / attackForce=0 / backstab=4；scaleByDistance=0 / maxTargets=0（不限）。
    //     视觉自带：SphereCollider 子 + Light（毒绿 `(0.797,1,0.632)` range15）+ 4×PS（毒绿云）——**无需 mod 补视觉**。
    //   * 伤害源 = 武器 `bonemass_attack_aoe` 的 `shared.m_damages = [poison=130]`，**attackStatusEffect 为空**
    //     ⇒ 「毒」是**伤害类型**不是状态效果（本载体同样零 SE）。
    //   * 反编译依据（assembly_valheim 1.0.21 / ilspy）：
    //     `Aoe.Setup:517-552`（`hitData != null && m_useAttackSettings` 时整组覆盖
    //      `m_damage / m_blockable / m_dodgeable / m_attackForce / m_backstabBonus / m_statusEffectHash / m_toolTier / m_skill`）、
    //     `Aoe.CustomFixedUpdate:311`（`m_nview != null && !m_nview.IsOwner()` 直接 return ⇒ **根 ZNetView 不能剥**）、
    //     `Aoe.FindHits:453`（每 tick 先 `m_hitList.Clear()` 再 OverlapSphere ⇒ **每目标每 tick 可再受伤**）、
    //     `Aoe.OnHit:589-736`（自建 HitData + `GetDamage()` = `m_damage` ⇒ 注入的伤害每 tick 原样生效；
    //      `m_skill != All` 时伤害先乘 `GetRandomSkillFactor` 且命中一次 `RaiseSkill`）、
    //     `Aoe.CustomFixedUpdate:309`（非 Owner 直接 return ⇒ 根 ZNetView 不能剥）、`Aoe.FindHits:452`（每 tick 先
    //      `m_hitList.Clear()` 再 OverlapSphere ⇒ 每目标每 tick 可再受伤）、`Aoe.ShouldHit:467-500`（`m_hitFriendly`
    //      过滤非敌人 / `m_hitCharacters`、`m_hitProps` 开关与 `Awake:213-220` 的 rayMask 构成）。
    //
    // 六条契约（改前必读，禁止顺手「补」）：
    //   ① **等值配平（保旧毒域总输出，m_skill=None 无技能税）**：旧「毒雾」是 `persistent_zone duration=8 tick_interval=1`
    //      ⇒ 目标每 tick 吃**一整份**计划伤害，共 **8 份**（`DdPersistentZone` 每 tick 走
    //      `SkillPayloadExecutor.ExecutePayloads(…, 1f)` 全量载荷，全程**无**原版技能税——伤害是 mod 侧算好的）。
    //      新载体注入 `m_skill = None`（**与 S05 新星 VanillaNovaRuntime 统一口径**，m14 合并裁决，
    //      禁同范式两处各写）：`Aoe.OnHit` 对 None **不乘** `GetRandomSkillFactor`、不涨级 ⇒ **无技能税**。
    //      倍率 = **8 ÷ 1.0 = 8**（`TotalPlanMultiplier`，单源派生）：
    //      15 跳 × (计划总量 × 8 ÷ 15) = **8 份** = 旧毒域输出。
    //      （历史：S03 施工期曾用 `ElementalMagic` + 技能税补偿倍率 20 = 8 ÷ 0.40；技能税取证
    //      `Skills.GetRandomSkillFactor:188-195`，0 级 = `Lerp(0.25,0.55)` 期望 0.40，消费点 `Aoe.cs:600`；
    //      合并统一到 None 后该税不再发生，补偿除数恒 1.0。）
    //      **dot 块未复刻**（原版毒云零 SE，没有 DoT 载体）——那部分按尘裁决**不**用倍率撑，如实记为缺失。
    //   ①b **只打敌人（对齐旧毒域语义）**：原版 `Aoe` 的 `m_hitFriendly`/`m_hitProps` 默认 true，直放会把
    //      自己召的骷髅/软泥、tamed 友军与玩家建筑一起毒⇒本类在激活前把它们翻 false（只填实例字段）。
    //   ② **不吃真身增伤乘区**：机制位伤害按现行刻意口径**不**乘真身乘区（门控在 `CombatDamageApplier` 的
    //      `IsMonsterSkillCastActive`，机制位从不置该标记 ⇒ 恒 1）；`ComputePayloadCoeff(…, 1f, 1f)` 的
    //      「交付倍率恒 1」是另一条（只吃计划自己的 scale×ratio）。两条都=1 但来源不同，**禁顺手补**。
    //   ③ **根 ZNetView 绝不能剥**：`Aoe.CustomFixedUpdate` 首行对「有 nview 但非 Owner」直接 return；
    //      本载体是**本地实例化 ⇒ 本端就是 Owner**，剥掉 nview 虽仍会 tick，但队友就看不到毒云（原版同步链依赖 ZDO）。
    //      生成走 `ZNetScene.GetPrefab` + 非激活暂存实例化，销毁以原版 ttl 自毁（`ZNetScene.instance.Destroy`）为主，
    //      兜底 `ZNetDestroyUtil.ScheduleDestroyTree`（= ttl + 1s），禁裸 `UnityEngine.Object.Destroy`。
    //   ④ **借用行只消费 damage 块**：借用行 `S03_A02` 自带的 `targeting=enemy_circle_point(radius=7;range=12)`、
    //      `delivery=persistent_zone(duration=8;tick_interval=1)`、`dot:scale=0.6,duration=5,interval=1,type=poison`
    //      **全部被本载体取代**（半径 9 / ttl 15 / interval 1 由 prefab 决定；原版毒云零 SE ⇒ 没有 DoT 载体）。
    //      即：`damage:scale=1,type=poison` 那一块是唯一下游消费的内容。**DoT 块丢弃是刻意口径**（原版无 SE），
    //      对应损失不靠倍率补（契约①只保旧 8 份）；要连 DoT 一起保旧须尘重新拍板强度。
    //   ⑤ **CD 沿用原行 28s（不被机制位 6s 通用 CD 抹平）**：原版 `bonemass_attack_aoe.aiInterval = 30`，
    //      CSV 行 `S03_A02` 的 `cd` 列同为 28s ⇒ 手感对齐。本常量是该值的**唯一运行时真源**，
    //      `BossMechanicRules.ResolveMechanicCdSecondsForKey` 按机制键覆盖（记账点与 HUD 冷却环共用同一处），
    //      `VanillaAoeCloudRulesTests` 有数据锁逐字比对 CSV 行（改行不改此常量即红）。
    //   ⑥ **不涨原版技能级**：注入 `m_skill = None`（与 S05 统一；None 本就不涨级），实例
    //      `m_canRaiseSkill` 仍翻 false 作**双保险**（`Aoe.OnHit` 里那是 `m_skillRaiseAmount` 的等价物，
    //      Projectile 侧靠 `HitData.m_skillRaiseAmount = 0f`）——防未来有人把 m_skill 改回非 None 时白涨级。
    //
    // 手感回填（取证实测值，`HitData` 必须写回，否则被 `HitData` 默认值抹平）：
    //   `m_blockable = false`（毒云不可格挡）/ `m_dodgeable = true`（可闪避，与 `Aoe.ShouldHit` 的
    //   `IsDodgeInvincible` 门对应）/ `m_attackForce = 0`（无推力）/ `m_backstabBonus = 4`。
    // ============================================================================================

    /// <summary>
    /// 原版毒云载体参数档（m14 S03「毒雾」）：prefab 名 / 半径 / ttl / 每跳间隔 / 总量倍率 / 借用行。
    /// 数值全部是**原版 prefab + 武器取证实测值**（见文件头），运行时只读不改（改 = 平衡面，须尘拍板）。
    /// </summary>
    public readonly struct VanillaAoeCloudProfile
    {
        public VanillaAoeCloudProfile(
            bool enabled,
            string prefabName,
            float radiusMeters,
            float ttlSeconds,
            float hitIntervalSeconds,
            float totalPlanMultiplier,
            string borrowSkillId)
        {
            Enabled = enabled;
            PrefabName = prefabName ?? "";
            RadiusMeters = radiusMeters;
            TtlSeconds = ttlSeconds;
            HitIntervalSeconds = hitIntervalSeconds;
            TotalPlanMultiplier = totalPlanMultiplier;
            BorrowSkillId = borrowSkillId ?? "";
        }

        /// <summary>是否启用原版毒云载体直放（false = 该 MechanicKey 保持旧 Volley 演出零变化）。</summary>
        public bool Enabled { get; }

        /// <summary>原版载体 prefab 名（`ZNetScene.GetPrefab` 取件；空 = 不可用档）。</summary>
        public string PrefabName { get; }

        /// <summary>毒云半径（米，原版 prefab 实测 9）——<b>对账快照，非消费源</b>：实际半径永远由 prefab 实例决定，
        /// 本字段只给日志/漂移诊断/测试对账用（运行时不得拿它去写 `m_radius`）。</summary>
        public float RadiusMeters { get; }

        /// <summary>载体自带 ttl（秒，原版 prefab 实测 15）——<b>对账快照，非消费源</b>：寿命由 prefab 自管理，
        /// 本字段只用于算跳数（`TotalPlanMultiplier` 的推导）与日志/漂移诊断。</summary>
        public float TtlSeconds { get; }

        /// <summary>每跳间隔（秒，原版 prefab 实测 1）——<b>对账快照，非消费源</b>（同上）。</summary>
        public float HitIntervalSeconds { get; }

        /// <summary>
        /// 伤害总量口径倍率（= 8 = 旧毒域 8 份 ÷ 1.0，m_skill=None 无技能税、与 S05 统一；推导见
        /// <see cref="VanillaAoeCloudRules.TotalPlanMultiplier"/>）——本档唯一被下毒伤害链消费的字段（其余数值字段仅对账）。
        /// </summary>
        public float TotalPlanMultiplier { get; }

        /// <summary>借用 CSV 伤害计划的技能 id（运行时 `SkillPrimitiveRunner.TryGetPlan` 解析；只消费 damage 块）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档（旧 Volley 演出零变化）。</summary>
        public static readonly VanillaAoeCloudProfile Disabled =
            new VanillaAoeCloudProfile(false, "", 0f, 0f, 0f, 0f, "");
    }

    /// <summary>
    /// 原版毒云载体直放（m14）的常量与参数真源：S03 邪骨恶灵真身右键「毒雾」从 mod 持续区域换成
    /// **原版 `bonemass_aoe`**。范式与六条契约全文见本文件头。
    /// </summary>
    public static class VanillaAoeCloudRules
    {
        // ---------- 原版保真定档（取证结论，禁随手动） ----------

        /// <summary>本载体启用档的机制键（S03 真身右键）。</summary>
        public const string MechanicKey = "S03_aoe";

        /// <summary>
        /// 原版毒云 prefab 名（唯一取件名，运行时零其它字面量）。
        /// 取证：`ZNetScene.GetPrefab("bonemass_aoe")` 命中（`boss-carrier-forensics.md` §三）。
        /// **刻意不入玩家可选白名单** `SkillVanillaProjectileCatalog`（那是 CSV `prefab=` 参数值域）；
        /// Boss 专属载体走本机制表，两名表互不干涉。
        /// </summary>
        public const string PrefabName = "bonemass_aoe";

        /// <summary>
        /// 施放瞬间的原版开场演出（武器 `bonemass_attack_aoe` 的 `sharedFx.start`）。
        /// 取证：`fx_Bonemass_aoe_start` 解析存在；毒云本体视觉在 prefab 内（4×PS + 毒绿点光），
        /// 本资源只是开云那一瞬的爆发音画，用 `SkillSystem.SpawnVfxScaled` 直放（自带 3s 安全销毁）。
        /// </summary>
        public const string StartFxPrefab = "fx_Bonemass_aoe_start";

        /// <summary>毒云半径（米，原版 `Aoe.m_radius` 实测 9）。</summary>
        public const float RadiusMeters = 9f;

        /// <summary>载体自带 ttl（秒，原版 `Aoe.m_ttl` 实测 15；过期由原版 `ZNetScene.Destroy` 自毁）。</summary>
        public const float TtlSeconds = 15f;

        /// <summary>每跳间隔（秒，原版 `Aoe.m_hitInterval` 实测 1）。</summary>
        public const float HitIntervalSeconds = 1f;

        /// <summary>
        /// 目标最多能吃到的跳数（= ttl ÷ interval）。**派生常量**（不写死 15）：改 ttl 或 interval 漏改本行即编译期/
        /// 测试期就露；`VanillaAoeCloudRulesTests` 仍保留「== `(int)(TtlSeconds / HitIntervalSeconds)`」作反证。
        /// </summary>
        public const int TickCount = (int)(TtlSeconds / HitIntervalSeconds);

        /// <summary>
        /// 旧 mod 毒域每目标吃掉的**计划份数**（= 8）：`persistent_zone duration=8 / tick_interval=1` ⇒ 8 跳 ×
        /// 每跳一整份计划伤害（`DdPersistentZone` 每 tick 走 `ExecutePayloads(…, 1f)` 全量，无原版技能税）。
        /// 数据锁：CSV 行 `S03_A02` 的 `delivery_params` 必须仍是 `duration=8;tick_interval=1`。
        /// </summary>
        public const float LegacyZonePlanDoses = 8f;

        /// <summary>
        /// 伤害总量口径倍率（= 8 ÷ 1.0 = **8**）：15 跳 × (计划总量 × 8 ÷ 15) = **8 份** = 旧毒域总输出。
        /// `m_skill = None`（与 S05 新星统一）⇒ `Aoe.OnHit` 不乘原版技能因子，**无技能税**，除数恒 1.0。
        /// （历史：施工期曾用 ElementalMagic，倍率 = 8 ÷ 技能税期望 0.40 = 20；合并统一后税不再发生，
        /// 0.40 取证仅作历史注释保留，不再立常量消费——禁死常量/禁同语义两处各写。）
        /// <b>两段乘法的位置不同（改口径时按语义改，不能逐字照改）</b>：本函数把倍率乘在
        /// `PerTickDamage` **内部**；m12 根刺/ m11 光束把倍率乘在**调用方**（`TotalPlanMultiplier` 外乘在
        /// `PerShotDamage` 之后）。语义都是「计划总量 × 倍率 ÷ 跳数」，只是写法形不一样。
        /// **dot 未复刻**（原版毒云零 SE），本倍率只保旧 8 份、不撑 dot。改这个值 = 改强度，属平衡面。
        /// </summary>
        public const float TotalPlanMultiplier = LegacyZonePlanDoses / 1.0f;

        /// <summary>
        /// 本机制的运行时 CD（秒 = 28）：与 CSV 行 `S03_A02` 的 `cd` 列逐字一致（原版 `aiInterval` 30 同量级）。
        /// **为什么不走机制位通用 6s**：毒云是 15 秒场地技能，6s CD 会变成铺地刷子（原版 30s 一次）。
        /// 本常量是唯一运行时真源（`BossMechanicRules.ResolveMechanicCdSecondsForKey` 按键覆盖），
        /// 并有数据锁逐字比对 CSV 行。
        /// </summary>
        public const float MechanicCdSeconds = 28f;

        /// <summary>兜底销毁余量（秒）：ttl 15 + 1 = 16s，覆盖「原版自毁没跑」的残余（重复销毁幂等）。</summary>
        public const float BackupLifetimeMarginSeconds = 1f;

        /// <summary>兜底销毁时刻（秒）= 16（见 <see cref="BackupLifetimeMarginSeconds"/>）。</summary>
        public const float BackupLifetimeSeconds = TtlSeconds + BackupLifetimeMarginSeconds;

        // ---------- 手感回填（取证实测的 prefab 值，单源） ----------

        /// <summary>命中可被格挡（取证 `m_blockable` 实测 false：毒云不可格挡）。</summary>
        public const bool VanillaBlockable = false;

        /// <summary>命中可被闪避（取证 `m_dodgeable` 实测 true）。</summary>
        public const bool VanillaDodgeable = true;

        /// <summary>命中击退力（取证 `m_attackForce` 实测 0 = 无推力；勿套 m11 光束的 40 / m12 根刺的 0）。</summary>
        public const float VanillaAttackForce = 0f;

        /// <summary>背刺倍率（取证 `m_backstabBonus` 实测 4）。</summary>
        public const float VanillaBackstabBonus = 4f;

        /// <summary>
        /// 伤害通路口径（取证 `m_useTriggers` 实测 false）：false = 距离判定（`CustomFixedUpdate` 每跳
        /// `FindHits` 做 OverlapSphere）。漂移成 true 会换成碰撞触发，云可能完全不 tick 伤害（哑云）
        /// ⇒ 运行时 `WarnFeelDrift` 有专门告警。
        /// </summary>
        public const bool VanillaUseTriggers = false;

        /// <summary>命中生物开关（取证 `m_hitCharacters` 实测 true）：false = 云永不命中生物（哑云），运行时漂移告警。</summary>
        public const bool VanillaHitCharacters = true;

        // ---------- 借用行语义 ----------

        /// <summary>
        /// 借用行的技能 id（伤害计划的唯一来源）。
        /// 该行的 `damage:scale=1,type=poison` 是唯一下游消费内容（delivery/targeting/dot 被载体取代，见契约④）。
        /// <para>【S 系落库波 2026-12-07】`S03_A02` → <c>S03_A08a</c>：新库 #2 是邪骨震踏（blunt 物理），
        /// #8 邪骨蚀息才是 **poison** 伤害行 —— 毒雾载体借物理行会变成「名叫毒雾、打的是阵伤」，元素必须保真。</para>
        /// </summary>
        public const string BorrowSkillId = "S03_A08a";

        private static readonly Dictionary<string, VanillaAoeCloudProfile> s_profiles = BuildProfiles();

        /// <summary>
        /// 取某 Volley 机制键的原版毒云档；未登记 / 未知 / 空键回落 <see cref="VanillaAoeCloudProfile.Disabled"/>
        /// （该键保持旧 Volley 演出，零行为变化）。结构照 `VanillaBeamRules.BeamProfileFor` /
        /// `RootBarrageRules.RootBarrageProfileFor` 同构：表是唯一真源，取值只做原样透出。
        /// </summary>
        public static VanillaAoeCloudProfile CloudProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return VanillaAoeCloudProfile.Disabled;
            VanillaAoeCloudProfile p;
            return s_profiles.TryGetValue(mechanicKey, out p) ? p : VanillaAoeCloudProfile.Disabled;
        }

        /// <summary>
        /// 单跳伤害 = 传入总量 ÷ 跳数 × <paramref name="totalPlanMultiplier"/>（尘法则「旧演出总量等值」配平）。
        /// 调用方传**计划伤害总量**（未乘倍率）。
        /// <para>
        /// <b>m17 起本体委托单源内核 <see cref="VanillaCarrierDoseRules.PerDose"/></b>（六载体共用一份除法/除零/NaN 闸）：
        /// 本档提供「落回跳数 = <see cref="TickCount"/>」与倍率 <see cref="TotalPlanMultiplier"/>，次序
        /// **先除后乘**（与 m11/m12 同形）—— 位级与旧实现逐位相同。
        /// </para>
        /// </summary>
        public static float PerTickDamage(float planTotal, int tickCount)
        {
            return VanillaCarrierDoseRules.PerDose(planTotal, tickCount, TickCount, TotalPlanMultiplier, false);
        }

        // 原版载体档真源表：键 = Volley MechanicKey；本棒只启用 S03（m14 单点，其余键零变化）。
        // 与 VanillaBeamRules / RootBarrageRules 的表**互斥**：同一个键不得同时命中多张表（否则 DispatchVolley
        // 里先出现的分支永远吃掉后者 = 「写了没人消费」；源码锁 `VanillaAoeCloud_KeyNotAlsoBeamOrRootBarrage`）。
        private static Dictionary<string, VanillaAoeCloudProfile> BuildProfiles()
        {
            var l = new Dictionary<string, VanillaAoeCloudProfile>(StringComparer.Ordinal);
            // S03 邪骨恶灵：原版毒云直放（bonemass_aoe r9 / ttl15 / 每 1s 一跳 / 毒伤害注入，
            // 总量 = 借用计划 × 8（m_skill=None 无技能税、与 S05 统一，保旧 8 份）等值拆 15 跳；CD 沿用原行 28s）。
            l[MechanicKey] = new VanillaAoeCloudProfile(
                true, PrefabName, RadiusMeters, TtlSeconds, HitIntervalSeconds,
                TotalPlanMultiplier, BorrowSkillId);
            return l;
        }
    }
}
