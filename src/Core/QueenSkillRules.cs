using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // S06 蜂后（SeekerQueen）真身剩余技能「原版对齐」波的**纯 Core 真源**（m14-s06-queen）。
    // 零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 可直测。
    //
    // 三块能力（对应原版三招，取证 = boss-attack-inventory.md §S06 + boss-carrier-forensics.md 六）：
    //   ① **闪烁位移**（原版 TeleportAbility，锚点式 200m）——尘裁决：**复用现有自身位移机制**
    //      （`delivery=dash_move` + `delivery_params.destination_mode`，08 单已实装的四态），
    //      做成「闪烁到瞄准点」，不新造位移数学。四态解析/落点校验/安全走廊全部在
    //      `SkillDisplacementRules` + `TraversalRuntime`，本文件只提供**机制档合成规格与距离预算**。
    //   ② **穿刺地面**（原版 SeekerQueen_PierceAOE：Area，angle=146.62 / ray=4.5 / force=250）
    //      —— mod 侧自身周围宽扇范围伤害 + `fx_QueenPierceGround` 原版演出直放（范式 C）。
    //   ③ **酸液弹幕**（原版 SeekerQueen_Spit：bursts=20 / aoe=1.5 溅射 / 命中残留 1s）
    //      —— 范式 A 原版载体直放（`SeekerQueen_projectile_spit`），伤害走 HitData 注入。
    //
    // ⚠ **酸液直放的命门（取证钉死，禁「顺手恢复」）**：prefab 的 `m_spawnOnHit` 指向
    //   `SeekerQueen_SpitSpawnAbility`（chance 0.3 → 原地孵出**敌对** SeekerBrood，maxSpawned 30）。
    //   直放时**必须在实例上把它剥成 null**（`QueenSpitRuntime` 每次发射都做）；否则玩家按一发槽技
    //   就往自己脚边刷敌对虫群。孵化语义另走范式 B 真单位（`S06_summon` = Seeker，m9 已端内实证），
    //   SeekerBrood 扩池评估结论见本波报告（怪池扩至 5 只 = 工坊 schema 值域变更，按 m13 裁决「扩大另立单」挂账）。
    //
    // 红线：零新 CSV 行 / 零新 RPC / 零新持久 ZDO 键 / 零新 cfg / 不改原版资产（只填实例字段）；
    //   宿主禁散写本文件里的任何字面量（源码锁 `QueenWaveWiringLockTests` 钉住）。
    //
    // 取证锚（assembly_valheim 1.0.21 / ilspy 副本 E:/tools/dd-tmp/calib-vanilla-ilspy/）：
    //   `Projectile.cs:409-461`（Setup 整组覆盖 m_damage/m_blockable/m_dodgeable/m_attackForce/
    //   m_backstabBonus/m_skillRaiseAmount）、`Projectile.cs:109`（`public GameObject m_spawnOnHit`）、
    //   `Projectile.cs:804`（`m_spawnOnHit != null && chance` ⇒ Instantiate 召唤载体）、
    //   `Projectile.cs:709`（命中后 `m_ttl = m_stayTTL` = 残留）、`TeleportAbility.cs:13-49`（Setup 才瞬移）。
    // ============================================================================================

    /// <summary>
    /// 原版酸液载体参数档（S06 蜂后酸液弹幕）：prefab 名 / 连发数 / 连发间隔 / 初速 / 载体自带 ttl /
    /// 散布角 / 借用 CSV 伤害计划 id。数值全部按取证与原版保真口径定档（见 <see cref="QueenSkillRules"/>）。
    /// </summary>
    public readonly struct QueenSpitProfile
    {
        public QueenSpitProfile(
            bool enabled,
            string prefabName,
            int burstCount,
            float burstIntervalSeconds,
            float speed,
            float ttlSeconds,
            float spreadDegrees,
            string borrowSkillId)
        {
            Enabled = enabled;
            PrefabName = prefabName ?? "";
            BurstCount = burstCount;
            BurstIntervalSeconds = burstIntervalSeconds;
            Speed = speed;
            TtlSeconds = ttlSeconds;
            SpreadDegrees = spreadDegrees;
            BorrowSkillId = borrowSkillId ?? "";
        }

        /// <summary>是否启用原版酸液载体直放（false = 该 Volley 键保持旧演出零变化）。</summary>
        public bool Enabled { get; }

        /// <summary>原版投射物 prefab 名（`ZNetScene.GetPrefab` 取件）。</summary>
        public string PrefabName { get; }

        /// <summary>连发数（伤害总量按此均分）。</summary>
        public int BurstCount { get; }

        /// <summary>连发间隔（秒）。</summary>
        public float BurstIntervalSeconds { get; }

        /// <summary>初速（米/秒）。</summary>
        public float Speed { get; }

        /// <summary>载体自带 TTL（秒，prefab 自管理自毁；兜底销毁 = <see cref="QueenSkillRules.SpitBackupLifetimeSeconds"/>）。</summary>
        public float TtlSeconds { get; }

        /// <summary>单发散布角（度，正负对称两轴抖动）。</summary>
        public float SpreadDegrees { get; }

        /// <summary>借用 CSV 伤害计划的技能 id（只消费 damage 块，delivery/targeting 被本载体取代）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档（旧 Volley 演出零变化）。</summary>
        public static readonly QueenSpitProfile Disabled =
            new QueenSpitProfile(false, "", 0, 0f, 0f, 0f, 0f, "");
    }

    /// <summary>
    /// S06 蜂后真身剩余技能（闪烁 / 穿刺地面 / 酸液弹幕）的参数与语义唯一真源。
    /// </summary>
    public static class QueenSkillRules
    {
        // ---------- 机制键（唯一字面量源；BossMechanicRules 与 TrueBodyInputRules 都从这里取） ----------

        /// <summary>闪烁位移（原版 TeleportAbility 的复用实现）。</summary>
        public const string TeleportMechanicKey = "S06_teleport";

        /// <summary>穿刺地面（原版 SeekerQueen_PierceAOE）。</summary>
        public const string PierceMechanicKey = "S06_pierce";

        /// <summary>酸液弹幕（原版 SeekerQueen_Spit，20 连发）；沿用 Volley 维度，键名与既有 `S0X_volley` 同构。</summary>
        public const string SpitMechanicKey = "S06_volley";

        // ---------- 动作中文名（**唯一字面量源**） ----------
        // 为什么放 Core：这个名字同时被三处消费——真身映射表（HUD 槽位显示）、机制分派（失败/回显文案前缀）、
        // 日志。散写就会出「HUD 写闪烁、提示写闪现」那种错位。

        /// <summary>闪烁控位的动作名。</summary>
        public const string TeleportActionName = "闪烁";

        /// <summary>穿刺地面的动作名。</summary>
        public const string PierceActionName = "穿刺地面";

        /// <summary>酸液弹幕的动作名。</summary>
        public const string SpitActionName = "酸液弹幕";

        // ---------- ① 闪烁（复用 08 位移机制，不新造位移数学） ----------

        /// <summary>
        /// 单次闪烁的最大水平位移（米，**决策常量**）。
        /// <para>
        /// 为什么需要一个数：`destination_mode=to_aim_point` 的落点由准星决定，原版 TeleportAbility 的
        /// 200m 是「竞技场锚点最远距离」，本机制没有锚点（世界 123123 无 `SeekerQueenTeleportTarget`），
        /// 落点必须限量，否则蜂后可以一按离开战场。取值 20m ≈ 原版蜂后单次位移的量级（对比同族的
        /// 俯冲 `S06_A08` = 6m、其他 Boss 位移档 `distance` 收口 1~40m），既保留「闪出去再打」的手感，
        /// 又不至于变成跨地形旅行技。**改这个数等于改蜂后机动性，属平衡面，须尘重新拍板。**
        /// </para>
        /// </summary>
        public const float BlinkMaxDistanceMeters = 20f;

        /// <summary>
        /// 闪烁两端的原版演出 prefab 名（取证：`SeekerQueen_projectile_teleport` = 血雾/甲片飞散的
        /// 「现身/消失」PS 群，root 上另挂 <c>TeleportAbility</c>）。
        /// </summary>
        public const string BlinkFxPrefab = "SeekerQueen_projectile_teleport";

        /// <summary>
        /// 闪烁演出存活时长（秒）：载体 root **没有** `TimedDestruction`（取证仅 ZNetView + TeleportAbility），
        /// 原版靠 `TeleportAbility.Setup` 自毁；我们只借它的 PS 群，所以寿命由本常量接管
        /// （8 组 PS 都是短促爆散，1.5s 足够放完，留一点余量防截断）。
        /// </summary>
        public const float BlinkFxLifetimeSeconds = 1.5f;

        // ---------- ② 穿刺地面（自身周围宽扇 + 原版地面穿刺演出） ----------

        /// <summary>穿刺地面演出 prefab 名（范式 C 直放；取证 = znetscene 命中）。</summary>
        public const string PierceFxPrefab = "fx_QueenPierceGround";

        /// <summary>
        /// 穿刺演出存活时长（秒）= 取证实测 `TimedDestruction.timeout = 3`（onAwake=1）。
        /// 运行时仍会把这个值写进自己的兜底销毁（原版自毁为主，兜底只防「自毁没跑」）。
        /// </summary>
        public const float PierceFxLifetimeSeconds = 3f;

        /// <summary>
        /// 穿刺扇形的**总张角**（度，原版武器级 `m_attackAngle = 146.62`）。
        /// 为什么保留小数：这是取证实测值，不是估的圆整值；`SkillTargetQuery` 的扇形按总张角收半角，
        /// 所以最终判定是「前方 ±73.31°、4.5m 内」= 近身一大片，与原版「贴脸横扫」一致。
        /// </summary>
        public const float PierceArcDegrees = 146.62f;

        /// <summary>穿刺作用距离（米，原版 `m_attackRayWidth = 4.5` 的近身半径口径）。</summary>
        public const float PierceReachMeters = 4.5f;

        /// <summary>
        /// 穿刺推力（原版武器级 `m_attackForce = 250`）。
        /// <b>说明</b>：本机制伤害走 CSV 借用计划的 HitData，推力由 payload 的 push 口径决定，
        /// 这个常量是**取证快照 + 校准锚**（端内对账用），不在运行时硬塞（硬塞会与计划口径两处各写一份）。
        /// </summary>
        public const float PierceAttackForce = 250f;

        /// <summary>穿刺借用伤害计划 id（只消费 damage 块：pierce 单一类型，无 debuff / 无 dot）。
        /// <para>【S 系落库波 2026-12-07】`S06_A03` → <c>S06_A02a</c>：新库 72 条里 #3 是「蜂后觉醒」（纯 apply_buff，
        /// 无伤害块，借了等于借空），#2「蜂后震踏」才是 pierce damage 行（与旧「精神冲击」同穿刺类型）。</para></summary>
        public const string PierceBorrowSkillId = "S06_A02a";

        /// <summary>
        /// 伤害结算原点相对施法者脚下的抬高量（米，0.5 = 胸口下半）。
        /// <para>
        /// m16 起从宿主 <c>QueenPierceRuntime</c> 的私有字面量**下沉到 Core**：穿刺地面已泛化成
        /// 「按机制键索引的自身范围档」（<see cref="FrozenKingSkillRules.PierceProfileFor"/>），
        /// S06 那份兼容默认行的抬高量要从这里派生 —— 两处各写一个 0.5f 就是「同语义两处各写」。
        /// </para>
        /// </summary>
        public const float PierceDamageOriginUpMeters = 0.5f;

        /// <summary>
        /// 演出 prefab 相对施法者的前向偏移（米）：让穿刺落在**身前**而不是脚底（原版 ray 4.5 的几何中心附近）。
        /// m16 同 <see cref="PierceDamageOriginUpMeters"/> 一并从宿主私有常量下沉（泛化后由档表消费）。
        /// </summary>
        public const float PierceFxForwardOffsetMeters = 1.2f;

        /// <summary>
        /// 酸液弹幕借用伤害计划 id：与穿刺**同一张行**（`S06_A02a` 只有一块 `damage:scale=1,type=pierce`，
        /// 无 debuff / 无 dot，正是毒刺/酸液要的纯伤害面），故从 <see cref="PierceBorrowSkillId"/> 派生 ——
        /// 同一个字符串只写一处；若将来两者要分化，改这一行成本为零（两处调用点各自引用自己的常量）。
        /// </summary>
        public const string SpitBorrowSkillId = PierceBorrowSkillId;

        /// <summary>
        /// 穿刺的形状计划（Core 单源，宿主禁自己拼 <see cref="TargetingPlan"/>）：
        /// `enemy_cone` + 总张角 <see cref="PierceArcDegrees"/> + 射程 <see cref="PierceReachMeters"/>。
        /// `radius` 对扇形不参与（Core 用它只给圆域）；目标数不截断（原版 Area 打全部）。
        /// </summary>
        public static TargetingPlan PierceTargetingPlan()
        {
            return new TargetingPlan(
                SkillTargeting.EnemyCone,
                0f,                       // radius：扇形不消费
                PierceArcDegrees,
                true,                     // hasAngle：显式声明张角
                PierceReachMeters,        // range：射程上限
                0f, 0f);                  // length / width：直线专用
        }

        // ---------- ③ 酸液弹幕（原版载体直放，范式 A 第三棒） ----------

        /// <summary>原版酸液投射物 prefab 名（唯一取件名）。</summary>
        public const string SpitPrefabName = "SeekerQueen_projectile_spit";

        /// <summary>连发数（原版 `SeekerQueen_Spit.m_projectileBursts = 20`），伤害总量按此均分。</summary>
        public const int SpitBurstCount = 20;

        /// <summary>
        /// 连发间隔（秒）。原版武器级 `m_burstInterval` **未在取证里 dump**（微缺口），此处取 0.1s——
        /// 与同族原版载体（光束 / 根刺）实测的 0.1s 一致，端内 dump 真值后可改这一个常量（校准项）。
        /// </summary>
        public const float SpitBurstIntervalSeconds = 0.1f;

        /// <summary>
        /// 初速（米/秒）。原版武器级 `m_projectileVel` 同样未 dump（微缺口），取 25 m/s：酸液是抛物线弹道
        /// （prefab `gravity = 10`），太重会砸脚、太轻会飘过目标；25 与 `aoe 1.5` 的溅射手感匹配。校准项。
        /// </summary>
        public const float SpitSpeedMetersPerSecond = 25f;

        /// <summary>载体自带 TTL（秒，取证 `m_ttl = 4`）。</summary>
        public const float SpitTtlSeconds = 4f;

        /// <summary>载体自带重力（取证 `m_gravity = 10`）——只用于抛物线抬升解算，不改 prefab 字段。</summary>
        public const float SpitGravity = 10f;

        /// <summary>
        /// 单发散布角（度，正负对称两轴抖动）。原版酸液的散布角未 dump（微缺口），取同族原版载体实测的 10°
        /// （根刺 = 10°、酸液武器级 `m_attackAngle = 10`）⇒ 端内实测后可改这一个常量（校准项）。
        /// </summary>
        public const float SpitSpreadDegrees = 10f;

        /// <summary>
        /// 伤害总量口径倍率（= 1）：新载体单发 = <b>1 × 计划总量 ÷ 20</b>。
        /// <para>
        /// 出处：真身里「酸液」原先只是毒刺 <c>S06_A02</c> 的**形态近似**（inventory §S06 ②），
        /// 那份近似吃的是 **1 份计划伤害**；本波把它换成 20 连发原版载体，按既有「等值配平」法则
        /// （m11 光束 3 倍 / m12 根刺 5 倍同法则）保 1 份计划总量 ⇒ <c>TotalPlanMultiplier = 1</c>。
        /// 原版 20 发**各带武器注入伤害**（武器级 damages 未 dump），因此原版实伤大概率高于本口径 ——
        /// 属**校准候选**：端内 dump 出武器级 damages 后改这一个常量即可，禁止在宿主里乘系数。
        /// </para>
        /// </summary>
        public const float SpitTotalPlanMultiplier = 1f;

        /// <summary>发射点前移量（米，从施法者胸口沿射向）：避免首发与自己胶囊相交（与光束/根刺同口径）。</summary>
        public const float SpitLaunchOffsetMeters = 0.4f;

        /// <summary>兜底销毁余量（秒）：覆盖命中后 `m_stayTTL = 1` 的残留（原版自毁为主）。</summary>
        public const float SpitBackupLifetimeMarginSeconds = 1f;

        /// <summary>兜底销毁时刻（秒）= ttl 4 + 1 = 5（与根刺 6+1=7 同构：真正的约束是「ttl + stayTTL」这个和）。</summary>
        public const float SpitBackupLifetimeSeconds = SpitTtlSeconds + SpitBackupLifetimeMarginSeconds;

        // ---------- 酸液手感回填（取证实测的 prefab 值，单源） ----------

        /// <summary>命中推力（取证 `m_attackForce = 0` = 无推力）。</summary>
        public const float SpitAttackForce = 0f;

        /// <summary>命中可被格挡（取证 `m_blockable = 1`）。</summary>
        public const bool SpitBlockable = true;

        /// <summary>命中可被闪避（取证 `m_dodgeable = 1`）。</summary>
        public const bool SpitDodgeable = true;

        /// <summary>背刺倍率（取证 `m_backstabBonus = 4`）。</summary>
        public const float SpitBackstabBonus = 4f;

        /// <summary>
        /// 命中孵化链**必须剥除**的字段名（文档锚：`Projectile.m_spawnOnHit`）。
        /// 取值本身是 null（运行时把实例字段置 null），本常量只作为「剥哪一项」的单源与源码锁锚点。
        /// </summary>
        public const string SpitStrippedSpawnOnHitField = "m_spawnOnHit";

        private static readonly Dictionary<string, QueenSpitProfile> s_spitProfiles = BuildSpitProfiles();

        /// <summary>
        /// 取某 Volley 机制键的原版酸液档；未登记 / 未知 / 空键回落 <see cref="QueenSpitProfile.Disabled"/>
        /// （该键保持旧 Volley 演出，零行为变化）。
        /// </summary>
        public static QueenSpitProfile SpitProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return QueenSpitProfile.Disabled;
            QueenSpitProfile p;
            return s_spitProfiles.TryGetValue(mechanicKey, out p) ? p : QueenSpitProfile.Disabled;
        }

        private static Dictionary<string, QueenSpitProfile> BuildSpitProfiles()
        {
            var l = new Dictionary<string, QueenSpitProfile>(StringComparer.Ordinal);
            // S06 蜂后：原版酸液弹幕直放（20 连发 × 0.1s / 25 m/s / prefab 自带 4s ttl / 两轴 10° 抖动 /
            // aoe 1.5 溅射与命中残留 1s 均保留 prefab 行为；伤害借 S06_A03 穿刺计划，1 倍总量等值拆 20 发；
            // 实例剥 m_spawnOnHit —— 见文件头命门）。
            l[SpitMechanicKey] = new QueenSpitProfile(
                true, SpitPrefabName, SpitBurstCount, SpitBurstIntervalSeconds, SpitSpeedMetersPerSecond,
                SpitTtlSeconds, SpitSpreadDegrees, SpitBorrowSkillId);
            return l;
        }

        /// <summary>
        /// 单发伤害 = 传入总量 ÷ 发数。调用方传的是**已乘 <see cref="SpitTotalPlanMultiplier"/> 的有效总量**。
        /// <para>
        /// <b>m17 起本体委托单源内核 <see cref="VanillaCarrierDoseRules.PerDose"/></b>（六载体共用一份除法/除零/NaN 闸）：
        /// 本档只提供「落回发数 = <see cref="SpitBurstCount"/>」与「倍率 1f（只做除法，乘 1.0 在 IEEE 下精确，位级不变）」。
        /// 位级相等由 <c>tests/VanillaCarrierDoseRulesTests</c> 锁住。
        /// </para>
        /// </summary>
        public static float SpitPerShotDamage(float planTotal, int burstCount)
        {
            return VanillaCarrierDoseRules.PerDose(planTotal, burstCount, SpitBurstCount, 1f, false);
        }

        /// <summary>
        /// 抛物线抬升量（米）：给定水平距离、初速与重力，把「打到落点」所需的抬升算出来
        /// （`lift = ½ · g · t²`，`t = distance / speed`）。
        /// <para>
        /// 为什么需要：酸液 prefab `gravity = 10`（取证），水平直射会一出门就啃地；原版是 `Attack` 按目标
        /// 做弹道仰角。我们不重写原版弹道，只在**发射方向上补这一段抬升**，让 20 发落在瞄准区域。
        /// </para>
        /// 边界：距离/初速非法（NaN/±Inf/≤0）⇒ 0（不掷 NaN 坐标），重力 <see cref="SpitGravity"/> 量级不变。
        /// </summary>
        public static float SpitBallisticLiftMeters(float distanceMeters, float speedMetersPerSecond)
        {
            if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters <= 0f) return 0f;
            if (float.IsNaN(speedMetersPerSecond) || float.IsInfinity(speedMetersPerSecond) || speedMetersPerSecond <= 0f)
                return 0f;
            float t = distanceMeters / speedMetersPerSecond;
            return 0.5f * SpitGravity * t * t;
        }

        /// <summary>发射方向解算的水平退化阀（米）：与 Core 其他几何判据同量级（`1e-4`）。</summary>
        public const float SpitHorizontalEpsilon = 1e-4f;

        /// <summary>
        /// 酸液单发**发射方向**（含仰角）——纯函数，**符号由 xUnit 钉死**（m14-s06-queen 微补片 G1 的根治）。
        /// <para>
        /// <b>为什么必须下沉到 Core</b>：首版在宿主用 `Quaternion.AngleAxis(-pitch, Cross(dir, up))` 算上仰角，
        /// 实际把方向**压低**了（左轴配负角 = 俯角），表现为「瞄远砸近」——而宿主层那几行离线无法断言，
        /// 三审只能靠读代码发现。搬到 Core 后：<br/>
        /// ① 仰角 = <c>atan2(lift, 水平距离)</c>，方向 = <c>(水平方向 × cosθ, sinθ)</c> ⇒ **Y 分量恒为正**（上仰）；<br/>
        /// ② 散布抖动仍在宿主（需要 Unity 随机数），但**只能绕着这个已上仰的方向做**，不可能再把符号翻回去。
        /// </para>
        /// 退化口径：两点水平重合（≤ <see cref="SpitHorizontalEpsilon"/>）⇒ 无抬升，回水平方向（含 fallback 链）；
        /// 入参含 NaN/Inf ⇒ 回 fallback 水平方向（不掷脏坐标）。
        /// </summary>
        /// <param name="from">发射点（施法者胸口）。</param>
        /// <param name="to">目标点（瞽准落点）。</param>
        /// <param name="fallbackForward">两者水平重合时的朝向回落（通常是施法者前向）。</param>
        public static DdVec3 SpitLaunchDirection(DdVec3 from, DdVec3 to, DdVec3 fallbackForward)
        {
            float dx = to.X - from.X;
            float dz = to.Z - from.Z;

            // 脏数据先拦：`DdVec3.NormalizedHorizontal` 对 NaN 入参**不**返回 Zero（NaN 比较恒假），
            // 若先归一化再判脏，NaN 会被原样传下去（xUnit 实测抓到的就是这个顺序错）。
            bool dirty = float.IsNaN(dx) || float.IsNaN(dz) || float.IsInfinity(dx) || float.IsInfinity(dz)
                         || float.IsNaN(to.Y) || float.IsInfinity(to.Y);
            if (dirty)
            {
                return FlatOrFallback(DdVec3.Zero, fallbackForward);
            }

            DdVec3 flatDir = FlatOrFallback(new DdVec3(dx, 0f, dz), fallbackForward);

            float distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance <= SpitHorizontalEpsilon) return flatDir;   // 水平重合：无抬升

            float lift = SpitBallisticLiftMeters(distance, SpitSpeedMetersPerSecond);
            if (lift <= 0f) return flatDir;

            // 仰角：atan2(lift, 水平距离)；正角 + 正 sin ⇒ Y > 0（这就是「上仰」的唯一判据）
            float pitch = MathF.Atan2(lift, distance);
            float cos = MathF.Cos(pitch);
            float sin = MathF.Sin(pitch);
            return new DdVec3(flatDir.X * cos, sin, flatDir.Z * cos);
        }

        /// <summary>
        /// 水平方向解算的**退化链单源**：先归一化 <paramref name="direction"/>，为零则回落
        /// <paramref name="fallbackForward"/>（同样拍平归一），仍为零则 `(0,0,+1)`。
        /// 抽出来是因为上面那条「脏数据 ⇒ 直接给 fallback」的分支要走**同一段**回落逻辑（禁两处各写一份）。
        /// </summary>
        private static DdVec3 FlatOrFallback(DdVec3 direction, DdVec3 fallbackForward)
        {
            DdVec3 flat = new DdVec3(direction.X, 0f, direction.Z).NormalizedHorizontal();
            if (!flat.IsZero) return flat;
            flat = new DdVec3(fallbackForward.X, 0f, fallbackForward.Z).NormalizedHorizontal();
            return flat.IsZero ? new DdVec3(0f, 0f, 1f) : flat;   // 最终兜底 = +Z（与 Unity Vector3.forward 同值）
        }
    }
}
