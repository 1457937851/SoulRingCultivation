using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m16 S08「冰霜之王」（FrozenKing_p3）真身满配 8 招的**纯 Core 真源**。零 Unity / BepInEx / Harmony。
    //
    // 立项四裁决（尘 2026-12-04，全窗口生效）：
    //   ① **换对象**：S08 → `FrozenKing_p3`（P3 完全体，HP30000 / 8 武器 / 锁链+冰刺+触手全套），
    //      alias `Jotnar` 同源重定向，**零 CSV 新行 / 零换包边界**，魂 id 仍 S08 ⇒ 旧存档零影响；
    //   ② **P3 单阶段**：不做三阶段换 prefab（P2 召残影另立项；P2 双 Visual 陷阱已取证在案）；
    //   ③ **满配 8 招原版对齐**：旧 CSV 原创三槽（冰吐息 volley / 冰柱 obstacle / 寒域 A05）的**真身槽绑定**去掉，
    //      换 FrozenKing 原版六招（旋风 / 冰刺雨 / 召触手 / 拳震 / 乱舞 / 冲撞）+ 左右键两招原版对齐；
    //      **CSV 行 `S08_A01..A09` 一字不改**（仍是常态魂技真源，本波只是真身槽改绑）；
    //   ④ 武魂名 冰霜巨人 → **冰霜之王**（wuhun.csv 现有行值改，见片 1）。
    //
    // 取证真源（端内实测，禁凭推导名）：`E:/tools/dd-backlog/frozenking-forensics.md`
    //   · §gap-2 P3 克隆体 18 个真实 Trigger（攻击白名单 14 个）= 本文件施法动作表的唯一依据；
    //   · §gap-5 跳数 = **clip Hit 事件数**（`CharacterAnimEvent.Hit()` 与 `OnAttackTrigger()` 同义），
    //     `bursts=4` 是 Area 路径**死字段**（`Attack.cs:784/800` 只在 Projectile 路径消费）⇒ 本文件按
    //     clip 时刻表调度 N 次载荷，**绝不读 bursts**；
    //   · §gap-6 冰刺雨 = 15 m/s 朝目标初速 + prefab 自带 gravity 15（**非零初速**，不是陨石那套纯重力撒布）；
    //     且 `SpawnAbility.SetupProjectile` 传 `hitData=null`（`SpawnAbility.cs:311-321`）⇒ 直放载体无法注入
    //     mod 伤害 ⇒ 走**路线 B**（mod 自管撒布，逐发 Instantiate+Setup 注入，照 QueenSpitRuntime 范式）；
    //   · §gap-7 触手 = 真单位（Tendril，HP80 / faction=Boss / 无 CharacterDrop / CTD 9~12s /
    //     randomWeapon=[tendril_attack]，aiRange40 远程闪电投掷手）⇒ 范式 B 真单位，**不直放载体**。
    //
    // 红线：零新 CSV 行（改 wuhun 现有行值已登记指纹）/ 零新枚举（复用既有 Volley/Summon/PierceArea）/
    //   零新 RPC / 零新持久 ZDO 键 / 零新 cfg；参数单源在本文件（宿主禁散写字面量，源码锁钉住）。
    // ============================================================================================

    /// <summary>
    /// 「自身范围伤害」参数档（PierceArea 泛化，m16 S08 起按机制键索引）：形状 + 几何 + 伤害原点 + 演出 +
    /// 借用行 + **跳数时刻表**。S06 蜂后穿刺地面那份是本表的**兼容默认行**（全部数值从
    /// <see cref="QueenSkillRules"/> 常量派生，行为逐位不变），S08 五招各自一行。
    /// </summary>
    public readonly struct BossPierceAreaProfile
    {
        public BossPierceAreaProfile(
            bool enabled,
            SkillTargeting shape,
            float radiusMeters,
            float arcDegrees,
            bool hasArc,
            float reachMeters,
            int maxTargets,
            float damageOriginUpMeters,
            float fxForwardOffsetMeters,
            string fxPrefab,
            float fxLifetimeSeconds,
            string borrowSkillId,
            string actionName,
            int jumpCount,
            float planMultiplierPerJump,
            float[] jumpDelaysSeconds,
            int effectiveSlot,
            bool fxUsesPrefabOrientation)
        {
            Enabled = enabled;
            Shape = shape;
            RadiusMeters = radiusMeters;
            ArcDegrees = arcDegrees;
            HasArc = hasArc;
            ReachMeters = reachMeters;
            MaxTargets = maxTargets;
            DamageOriginUpMeters = damageOriginUpMeters;
            FxForwardOffsetMeters = fxForwardOffsetMeters;
            FxPrefab = fxPrefab ?? "";
            FxLifetimeSeconds = fxLifetimeSeconds;
            BorrowSkillId = borrowSkillId ?? "";
            ActionName = actionName ?? "";
            JumpCount = jumpCount;
            PlanMultiplierPerJump = planMultiplierPerJump;
            JumpDelaysSeconds = jumpDelaysSeconds ?? Array.Empty<float>();
            EffectiveSlot = effectiveSlot;
            FxUsesPrefabOrientation = fxUsesPrefabOrientation;
        }

        /// <summary>是否启用本档（false = 该键不走 PierceArea，保持旧历史路径）。</summary>
        public bool Enabled { get; }

        /// <summary>选敌形态（`enemy_cone` 扇形 / `enemy_circle_self` 自身球形）。</summary>
        public SkillTargeting Shape { get; }

        /// <summary>球形半径（米；扇形形态不消费）。</summary>
        public float RadiusMeters { get; }

        /// <summary>扇形总张角（度；球形形态不消费）。</summary>
        public float ArcDegrees { get; }

        /// <summary>张角是否显式声明。</summary>
        public bool HasArc { get; }

        /// <summary>射程上限（米；0 = 不限）。</summary>
        public float ReachMeters { get; }

        /// <summary>最多选几个目标（0 = 不截断，原版 Area 打全部）。</summary>
        public int MaxTargets { get; }

        /// <summary>伤害结算原点相对施法者脚下的抬高量（米；原版 Area 的 height 字段口径）。</summary>
        public float DamageOriginUpMeters { get; }

        /// <summary>演出 prefab 相对施法者的前向偏移（米）。</summary>
        public float FxForwardOffsetMeters { get; }

        /// <summary>演出 prefab 名（空 = 本招无原版演出，只结算伤害）。</summary>
        public string FxPrefab { get; }

        /// <summary>演出存活时长（秒；取 prefab 自带 `TimedDestruction.timeout` 的实测值，寿命由我们接管）。</summary>
        public float FxLifetimeSeconds { get; }

        /// <summary>借用 CSV 伤害计划 id（只消费 damage 块，delivery/targeting 被本档几何取代）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>动作中文名（真身槽 HUD / 失败提示的唯一字面量源）。</summary>
        public string ActionName { get; }

        /// <summary>跳数（= 原版 clip 的 `Hit` 事件数；1 = 单跳）。</summary>
        public int JumpCount { get; }

        /// <summary>每跳吃几份借用计划伤害（1 = 每跳整份，= 原版「每个 Hit 事件一次整份武器伤害」）。</summary>
        public float PlanMultiplierPerJump { get; }

        /// <summary>每跳相对施法时刻的延迟（秒，升序；长度 = <see cref="JumpCount"/>）。</summary>
        public float[] JumpDelaysSeconds { get; }

        /// <summary>
        /// 本次施法的真身槽位号（1~6；左右键 / 非真身路径用 0 = 不指定）。
        /// 为什么放进档：<see cref="SkillExecutionContext.EffectiveSlot"/> 只影响「引导类效果块的再次按键」判据，
        /// 本类两族招都是 instant 行不吃它；但 S06 历史上写的是 4，保持同值才能证明「S06 行为逐位不变」。
        /// </summary>
        public int EffectiveSlot { get; }

        /// <summary>
        /// 演出是否使用 **prefab 自带朝向**（true = 不按施法者前向旋转）。
        /// <para>
        /// 为什么必须有这个字段（三审 G2/G3）：S06 穿刺的地面穿刺演出在改动前就是「prefab 朝向」原样直放
        /// （`QueenSkillFx.SpawnPierceGround` 不写 rotation）；m16 泛化时若统一按施法者前向摆，就等于
        /// **悄悄改了 S06 的观感**。S08 那几族锁链/冰环 fx 才需要面向前方（原版是跟着 boss 甩出去的）。
        /// </para>
        /// </summary>
        public bool FxUsesPrefabOrientation { get; }

        /// <summary>未配置回落的禁用档（旧行为零变化）。</summary>
        public static readonly BossPierceAreaProfile Disabled = new BossPierceAreaProfile(
            false, SkillTargeting.EnemyCone, 0f, 0f, false, 0f, 0, 0f, 0f, "", 0f, "", "", 1, 1f, new[] { 0f }, 0, false);
    }

    /// <summary>
    /// 冰刺雨参数档（范式 A 第四棒：**路线 B** mod 自管撒布）。字段全部来自端内实测
    /// （`spawn_frozenking_spikerain` / `projectile_spikes_frozenking`，见文件头 §gap-6）。
    /// </summary>
    public readonly struct FrozenKingSpikeProfile
    {
        public FrozenKingSpikeProfile(
            bool enabled,
            string prefabName,
            int shotCount,
            float shotIntervalSeconds,
            float speedMetersPerSecond,
            float spawnHeightMeters,
            float spawnRadiusMeters,
            float ttlSeconds,
            float totalPlanMultiplier,
            string borrowSkillId,
            string actionName,
            string fxPrefab,
            float fxLifetimeSeconds)
        {
            Enabled = enabled;
            PrefabName = prefabName ?? "";
            ShotCount = shotCount;
            ShotIntervalSeconds = shotIntervalSeconds;
            SpeedMetersPerSecond = speedMetersPerSecond;
            SpawnHeightMeters = spawnHeightMeters;
            SpawnRadiusMeters = spawnRadiusMeters;
            TtlSeconds = ttlSeconds;
            TotalPlanMultiplier = totalPlanMultiplier;
            BorrowSkillId = borrowSkillId ?? "";
            ActionName = actionName ?? "";
            FxPrefab = fxPrefab ?? "";
            FxLifetimeSeconds = fxLifetimeSeconds;
        }

        /// <summary>是否启用本档（false = 该 Volley 键保持旧环状落点演出）。</summary>
        public bool Enabled { get; }

        /// <summary>原版投射物 prefab 名（`projectile_spikes_frozenking`）。</summary>
        public string PrefabName { get; }

        /// <summary>撒布发数（原版 `SpawnAbility.min/max = 20~25`，取 20 = 性能与观感的折中，见档内注释）。</summary>
        public int ShotCount { get; }

        /// <summary>相邻两发的发射间隔（秒）——纯**分帧**用途，不是原版数值（原版 delay=0 一帧全出）。</summary>
        public float ShotIntervalSeconds { get; }

        /// <summary>初速（米/秒；原版 `SpawnAbility.m_projectileVelocity = 15`，**非零初速**）。</summary>
        public float SpeedMetersPerSecond { get; }

        /// <summary>生成高度（米；原版 `groundOffset = 15` = 施法者上方）。</summary>
        public float SpawnHeightMeters { get; }

        /// <summary>生成散布半径（米；原版 `spawnRadius = 30`）。</summary>
        public float SpawnRadiusMeters { get; }

        /// <summary>载体自带 TTL（秒；取证 `m_ttl = 8`）。</summary>
        public float TtlSeconds { get; }

        /// <summary>伤害总量倍率（1 = 20 发合计恰好一份借用计划；新招无旧基准，端内调口径留此单源）。</summary>
        public float TotalPlanMultiplier { get; }

        /// <summary>借用 CSV 伤害计划 id（只消费 damage 块）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>动作中文名（唯一字面量源）。</summary>
        public string ActionName { get; }

        /// <summary>施法起手演出 prefab（原版 `fx_frozenking_spikerain_summoning`；空 = 不放）。</summary>
        public string FxPrefab { get; }

        /// <summary>起手演出存活时长（秒；prefab `TimedDestruction.timeout = 5`）。</summary>
        public float FxLifetimeSeconds { get; }

        /// <summary>未配置回落的禁用档。</summary>
        public static readonly FrozenKingSpikeProfile Disabled = new FrozenKingSpikeProfile(
            false, "", 0, 0f, 0f, 0f, 0f, 0f, 1f, "", "", "", 0f);
    }

    /// <summary>
    /// CSV 行施法时直放的原版演出档（左键「锁链砸击」这类**走 CSV 计划**的招：伤害由载荷管线结算，
    /// 本档只补原版命中演出）。与 `BossMeleeSfxRules` 同一范式（按 soulId|skillId 精确匹配，未登记零开销）。
    /// </summary>
    public readonly struct FrozenKingCastFxProfile
    {
        public FrozenKingCastFxProfile(string fxPrefab, float lifetimeSeconds, float forwardOffsetMeters, float heightMeters)
        {
            FxPrefab = fxPrefab ?? "";
            LifetimeSeconds = lifetimeSeconds;
            ForwardOffsetMeters = forwardOffsetMeters;
            HeightMeters = heightMeters;
        }

        /// <summary>原版演出 prefab 名（空 = 无演出）。</summary>
        public string FxPrefab { get; }

        /// <summary>存活时长（秒）。</summary>
        public float LifetimeSeconds { get; }

        /// <summary>相对施法者的前向偏移（米）。</summary>
        public float ForwardOffsetMeters { get; }

        /// <summary>相对施法者脚下的抬高量（米）。</summary>
        public float HeightMeters { get; }

        /// <summary>未配置档（无演出）。</summary>
        public static readonly FrozenKingCastFxProfile None = new FrozenKingCastFxProfile("", 0f, 0f, 0f);

        /// <summary>本档是否真的有演出（宿主据此零开销早退）。</summary>
        public bool Enabled { get { return !string.IsNullOrEmpty(FxPrefab); } }
    }

    /// <summary>S08 冰霜之王真身八招的参数与语义唯一真源。</summary>
    public static class FrozenKingSkillRules
    {
        // ---------- 机制键（唯一字面量源；BossMechanicRules / TrueBodyInputRules / 施法动作表都从这里取） ----------

        /// <summary>右键「双横扫」（原版 `attack_double_sweep`：Horizontal 90°/10m，clip 2 跳）。</summary>
        public const string SweepMechanicKey = "S08_sweep";

        /// <summary>槽 1「锁链旋风」（原版 `P3_ChainWhirl`：Area r8.5 圆心 boss+up2，clip 2 跳）。</summary>
        public const string WhirlMechanicKey = "S08_whirl";

        /// <summary>槽 2「冰刺雨」（原版 `SpikeRain`：`spawn_frozenking_spikerain` → r30 高空 20 发）。</summary>
        public const string SpikeRainMechanicKey = "S08_spikerain";

        /// <summary>槽 3「召触手」（原版 `tendrilspawn` → `spawn_tendril` → Tendril×9）。</summary>
        public const string SummonTendrilMechanicKey = "S08_summon";

        /// <summary>槽 4「拳震」（原版 `Punch_AOE`：Area r8.5，clip 3 跳）。</summary>
        public const string PunchMechanicKey = "S08_punch";

        /// <summary>槽 5「锁链乱舞」（原版 `ChainFlurry`：Horizontal 80°/5m，clip 4 跳连打）。</summary>
        public const string FlurryMechanicKey = "S08_flurry";

        /// <summary>槽 6「锁链冲撞」（原版 P1 `attack_rush`：Horizontal 70°/10m）。</summary>
        public const string RushMechanicKey = "S08_rush";

        // ---------- 动作中文名（唯一字面量源：HUD 槽位 / 失败提示 / 日志三处共用） ----------

        /// <summary>双横扫的动作名。</summary>
        public const string SweepActionName = "双横扫";

        /// <summary>锁链旋风的动作名。</summary>
        public const string WhirlActionName = "锁链旋风";

        /// <summary>冰刺雨的动作名。</summary>
        public const string SpikeRainActionName = "冰刺雨";

        /// <summary>召触手的动作名。</summary>
        public const string SummonTendrilActionName = "召触手";

        /// <summary>拳震的动作名。</summary>
        public const string PunchActionName = "拳震";

        /// <summary>锁链乱舞的动作名。</summary>
        public const string FlurryActionName = "锁链乱舞";

        /// <summary>锁链冲撞的动作名。</summary>
        public const string RushActionName = "锁链冲撞";

        // ---------- 机制 CD（右键 = 近身普攻级节奏，不能被通用 6s 抹平） ----------

        /// <summary>
        /// 右键「双横扫」的机制 CD（秒）= 3.0 = 与 <see cref="TrueBodyInputRules.ActionCdHeavySeconds"/> 同值。
        /// <para>
        /// 为什么需要一个覆盖值：右键在本波改成**机制位**（PierceArea 档）才能表达「2 跳」，
        /// 而机制位默认吃 <see cref="BossMechanicRules.MechanicCdSeconds"/>（6s）——那会把近身重击的节奏砍半。
        /// 本常量只登记进 `BossMechanicRules` 的每键覆盖表（单源取值，不在那张表里再写一份 3.0f）。
        /// </para>
        /// </summary>
        public const float SweepMechanicCdSeconds = 3f;

        // ---------- ① PierceArea 自身范围档表 ----------
        //
        // 跳数/时刻全部来自端内 clip 实测（`frozenking-forensics.md §gap-5` 的 effective clip Hit 事件表）：
        //   whirl = 2 跳（1.226 / 2.449）  punch = 3 跳（1.239 / 2.145 / 3.080）
        //   flurry = 4 跳（2.457 / 2.550 / 2.637 / 2.731，0.274s 内连打）  sweep = 2 跳（0.887 / 2.033）
        //   rush  = P3 无此武器（P1 才有），clip 事件未测 ⇒ **1 跳、立即结算**（保守口径，端内可再校准）
        // 几何全部取原版武器级 angle/range/radius 实测值（同一档案 §一 武器表）。
        //
        // 【S 系落库波 2026-12-07】S01–S08 的 72 条新库行取代了旧 CSV 九行，故下列六个借用行全部改到新库 id：
        //   · 只能借 **有 damage 块** 的行：新库 #3/#5/#6/#9 是纯 apply_buff，借了等于借空；
        //   · **绝不能借 #1/#7**：那两条是 empower，payloads 为空（攻击载荷在 empower.attack_payload 里），
        //     且 empower 账本键 = 本地玩家，怪物侧本来就无效。
        //   · 本 Boss 的可用伤害行 = #2 霜王震踏（blunt）/ #4 霜王嗒嗒（scale 0.4，不用）/ #8 霜王冰息（frost）。

        /// <summary>锁链旋风借用行（`S08_A08a`「霜王冰息」= 唯一 frost damage 行，只消费其 damage 块）。</summary>
        public const string WhirlBorrowSkillId = "S08_A08a";

        /// <summary>拳震借用行（`S08_A02a`「霜王震踏」= 自身范围伤害；原 `S08_A07` 新库是 empower 碎骨，避开）。</summary>
        public const string PunchBorrowSkillId = "S08_A02a";

        /// <summary>锁链乱舞借用行（`S08_A08a`「霜王冰息」= frost 伤害；原 `S08_A01` 新库是 empower 冰袭，避开）。</summary>
        public const string FlurryBorrowSkillId = "S08_A08a";

        /// <summary>锁链冲撞借用行（`S08_A02a`「霜王震踏」= 自身范围伤害，撞击单体语义借其 damage 块）。</summary>
        public const string RushBorrowSkillId = "S08_A02a";

        /// <summary>双横扫借用行（`S08_A08a`「霜王冰息」= frost damage；原 `S08_A01` 新库是 empower 冰袭，避开；
        /// 且不得与左键同 id（`LeftAndRight_DifferentRows` 锁：左右必须指向不同行））。</summary>
        public const string SweepBorrowSkillId = "S08_A08a";

        /// <summary>旋风球形半径（米，原版 `P3_ChainWhirl` 武器级 `m_attackRayWidth = 8.5`）。</summary>
        public const float WhirlRadiusMeters = 8.5f;

        /// <summary>旋风/拳震球形圆心抬高（米，原版 Area 级 `m_attackHeight = 2`）。</summary>
        public const float AreaCenterUpMeters = 2f;

        /// <summary>拳震球形半径（米，原版 `Punch_AOE` 武器级 `m_attackRayWidth = 8.5`）。</summary>
        public const float PunchRadiusMeters = 8.5f;

        /// <summary>乱舞扇形总张角（度，原版 `ChainFlurry` 武器级 `m_attackAngle = 80`）。</summary>
        public const float FlurryArcDegrees = 80f;

        /// <summary>乱舞射程（米，原版 `ChainFlurry` `m_attackRange = 5`）。</summary>
        public const float FlurryReachMeters = 5f;

        /// <summary>冲撞扇形总张角（度，P1 `attack_rush` 武器级 `m_attackAngle = 70`）。</summary>
        public const float RushArcDegrees = 70f;

        /// <summary>冲撞射程（米，P1 `attack_rush` `m_attackRange = 10`）。</summary>
        public const float RushReachMeters = 10f;

        /// <summary>双横扫扇形总张角（度，原版 `DoubleSweep` `m_attackAngle = 90`）。</summary>
        public const float SweepArcDegrees = 90f;

        /// <summary>双横扫射程（米，原版 `DoubleSweep` `m_attackRange = 10`）。</summary>
        public const float SweepReachMeters = 10f;

        /// <summary>扇形形态的伤害原点抬高（米，沿用 S06 穿刺的胸口口径）。</summary>
        public const float ConeDamageOriginUpMeters = QueenSkillRules.PierceDamageOriginUpMeters;

        /// <summary>扇形形态的演出前向偏移（米，沿用 S06 穿刺的「落在身前」口径）。</summary>
        public const float ConeFxForwardOffsetMeters = QueenSkillRules.PierceFxForwardOffsetMeters;

        /// <summary>每跳吃几份借用计划伤害（= 1：原版每个 `Hit` 事件都是一次**整份**武器伤害）。</summary>
        public const float PlanMultiplierPerJump = 1f;

        /// <summary>
        /// 旋风演出 prefab：`fx_frozenking_spin`（**znetscene 可取件**，双 flame ring 正/反 + 冰青点光）。
        /// 为什么不写 `fx_frozenking_chainwhirl`：取证 `boss-carrier-forensics.md §七` 判定它只在 **loadedasset**
        /// （被引用但未注册进 ZNetScene），`GetPrefab` 取不到 ⇒ 直放会静默无演出。原版 P3 旋风的 start fx
        /// 也正是 `fx_frozenking_spin`（P1 才用 chainwhirl）。
        /// </summary>
        public const string WhirlFxPrefab = "fx_frozenking_spin";

        /// <summary>旋风演出存活（秒，prefab `TimedDestruction.timeout = 5`）。</summary>
        public const float WhirlFxLifetimeSeconds = 5f;

        /// <summary>拳震演出 prefab（`fx_frozenking_punch_aoe`，znetscene，prefab 自带 3/50 屏震）。</summary>
        public const string PunchFxPrefab = "fx_frozenking_punch_aoe";

        /// <summary>拳震演出存活（秒，prefab 实测 TD = 20）。</summary>
        public const float PunchFxLifetimeSeconds = 20f;

        /// <summary>
        /// 乱舞演出 prefab（`fx_frozenking_chain_fury_ascending` = 乱舞**起手**演出，znetscene 可取件）。
        /// `fx_frozenking_chain_fury`（attach 型）未进取证资产表（疑同 chainwhirl 属 loadedasset）⇒ 不拿它冒险。
        /// </summary>
        public const string FlurryFxPrefab = "fx_frozenking_chain_fury_ascending";

        /// <summary>乱舞演出存活（秒，prefab TD = 5）。</summary>
        public const float FlurryFxLifetimeSeconds = 5f;

        /// <summary>冲撞演出 prefab（`fx_frozenking_chain_rush`，znetscene，prefab 自带 2/30 屏震）。</summary>
        public const string RushFxPrefab = "fx_frozenking_chain_rush";

        /// <summary>冲撞演出存活（秒，prefab TD = 15）。</summary>
        public const float RushFxLifetimeSeconds = 15f;

        /// <summary>冲撞演出的前向偏移（米）：冲撞把锁链甩到**身前**，比扇形默认 1.2m 更远一点才看得出「撞」。</summary>
        public const float RushFxForwardOffsetMeters = 3f;

        private static readonly float[] s_whirlJumps = { 1.226f, 2.449f };
        private static readonly float[] s_punchJumps = { 1.239f, 2.145f, 3.080f };
        private static readonly float[] s_flurryJumps = { 2.457f, 2.550f, 2.637f, 2.731f };
        private static readonly float[] s_sweepJumps = { 0.887f, 2.033f };
        private static readonly float[] s_singleJump = { 0f };

        private static readonly Dictionary<string, BossPierceAreaProfile> s_pierceProfiles = BuildPierceProfiles();

        /// <summary>
        /// 取某 PierceArea 机制键的自身范围档；未登记 / 未知 / 空键回落
        /// <see cref="BossPierceAreaProfile.Disabled"/>（该键保持历史行为）。
        /// </summary>
        public static BossPierceAreaProfile PierceProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return BossPierceAreaProfile.Disabled;
            BossPierceAreaProfile p;
            return s_pierceProfiles.TryGetValue(mechanicKey.Trim(), out p) ? p : BossPierceAreaProfile.Disabled;
        }

        private static Dictionary<string, BossPierceAreaProfile> BuildPierceProfiles()
        {
            var l = new Dictionary<string, BossPierceAreaProfile>(StringComparer.Ordinal);

            // ---- 兼容默认行：S06 蜂后「穿刺地面」 ----
            // 全部数值**从 QueenSkillRules 派生**（不是第二份字面量）：改蜂后几何只改那一处，本行自动跟。
            // 运行时路径也与改动前逐位一致（1 跳 + 立即结算 = 旧同步链），源码锁 `S06Profile_EqualsLegacyConstants` 钉住。
            l[QueenSkillRules.PierceMechanicKey] = new BossPierceAreaProfile(
                true,
                SkillTargeting.EnemyCone,
                0f,                                   // 扇形不消费半径
                QueenSkillRules.PierceArcDegrees,
                true,
                QueenSkillRules.PierceReachMeters,
                0,                                    // 不截断
                QueenSkillRules.PierceDamageOriginUpMeters,
                QueenSkillRules.PierceFxForwardOffsetMeters,
                QueenSkillRules.PierceFxPrefab,
                QueenSkillRules.PierceFxLifetimeSeconds,
                QueenSkillRules.PierceBorrowSkillId,
                QueenSkillRules.PierceActionName,
                1,                                    // 原版 SeekerQueen_PierceAOE 每次调用一次球形判定
                PlanMultiplierPerJump,
                s_singleJump, 4, true);

            // ---- S08 冰霜之王五招（本波新增） ----

            // 右键「双横扫」：Horizontal 90°/10m，clip 2 跳（0.887/2.033）。**无原版演出**（原版 sharedFx 只挂音效）。
            l[SweepMechanicKey] = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCone, 0f, SweepArcDegrees, true, SweepReachMeters, 0,
                ConeDamageOriginUpMeters, ConeFxForwardOffsetMeters, "", 0f,
                SweepBorrowSkillId, SweepActionName, 2, PlanMultiplierPerJump, s_sweepJumps, 0, false);

            // 槽 1「锁链旋风」：Area 球形 r8.5、圆心 boss+up2，clip 2 跳；演出 fx_frozenking_spin（znetscene）。
            l[WhirlMechanicKey] = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCircleSelf, WhirlRadiusMeters, 0f, false, 0f, 0,
                AreaCenterUpMeters, ConeFxForwardOffsetMeters, WhirlFxPrefab, WhirlFxLifetimeSeconds,
                WhirlBorrowSkillId, WhirlActionName, 2, PlanMultiplierPerJump, s_whirlJumps, 1, false);

            // 槽 4「拳震」：Area 球形 r8.5、圆心 boss+up2，clip 3 跳；演出 fx_frozenking_punch_aoe（自带 3/50 屏震）。
            l[PunchMechanicKey] = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCircleSelf, PunchRadiusMeters, 0f, false, 0f, 0,
                AreaCenterUpMeters, ConeFxForwardOffsetMeters, PunchFxPrefab, PunchFxLifetimeSeconds,
                PunchBorrowSkillId, PunchActionName, 3, PlanMultiplierPerJump, s_punchJumps, 4, false);

            // 槽 5「锁链乱舞」：Horizontal 80°/5m，clip 4 跳连打；演出 fx_frozenking_chain_fury_ascending。
            l[FlurryMechanicKey] = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCone, 0f, FlurryArcDegrees, true, FlurryReachMeters, 0,
                ConeDamageOriginUpMeters, ConeFxForwardOffsetMeters, FlurryFxPrefab, FlurryFxLifetimeSeconds,
                FlurryBorrowSkillId, FlurryActionName, 4, PlanMultiplierPerJump, s_flurryJumps, 5, false);

            // 槽 6「锁链冲撞」：Horizontal 70°/10m，1 跳（P3 无 rush 武器，clip 未测）；演出 fx_frozenking_chain_rush。
            l[RushMechanicKey] = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCone, 0f, RushArcDegrees, true, RushReachMeters, 0,
                ConeDamageOriginUpMeters, RushFxForwardOffsetMeters, RushFxPrefab, RushFxLifetimeSeconds,
                RushBorrowSkillId, RushActionName, 1, PlanMultiplierPerJump, s_singleJump, 6, false);

            return l;
        }

        // ---------- ② 冰刺雨档（路线 B：mod 自管撒布） ----------

        /// <summary>原版投射物 prefab 名（znetscene 命中，取证 §gap-6）。</summary>
        public const string SpikePrefabName = "projectile_spikes_frozenking";

        /// <summary>
        /// 撒布发数 = **20**（原版 `SpawnAbility.minToSpawn = 20 / maxToSpawn = 25` 取下界）。
        /// 为什么取 20 而不是 25：单发都是真实 `Projectile` 实例（各建 ZDO、各自飞行/溅射），
        /// 20 发已是同帧可观负载；原版本身就是 20~25 随机，取定值 20 属**可复现的保守档**（端内可上探 25）。
        /// </summary>
        public const int SpikeShotCount = 20;

        /// <summary>
        /// 相邻两发的发射间隔（秒）= 0.05：**纯分帧**（原版 `delay=0` 一帧全出，20 发同帧实例化会顶帧）。
        /// 0.05 × 20 = 1s 放完，视觉上仍是「一梭子砸下来」，不改变单发初速/弹道。
        /// </summary>
        public const float SpikeShotIntervalSeconds = 0.05f;

        /// <summary>初速（米/秒；原版 `SpawnAbility.m_projectileVelocity = 15`，固定值 `VelocityMax = 0`）。</summary>
        public const float SpikeSpeedMetersPerSecond = 15f;

        /// <summary>生成高度（米；原版 `groundOffset = 15` = 施法者上方 15m）。</summary>
        public const float SpikeSpawnHeightMeters = 15f;

        /// <summary>生成散布半径（米；原版 `spawnRadius = 30`）。</summary>
        public const float SpikeSpawnRadiusMeters = 30f;

        /// <summary>载体自带 TTL（秒；取证 `m_ttl = 8`）。</summary>
        public const float SpikeTtlSeconds = 8f;

        /// <summary>载体自带重力（取证 `m_gravity = 15`）——**只作文档锚/校准锚**，不改 prefab 字段（原版弹道自带）。</summary>
        public const float SpikeGravity = 15f;

        /// <summary>兜底销毁余量（秒）：覆盖命中后 `m_stayTTL = 1` 的落地残留。 */
        public const float SpikeBackupLifetimeMarginSeconds = 2f;

        /// <summary>兜底销毁时刻（秒）= ttl 8 + 2 = 10（原版自毁为主，兜底只防「自毁没跑」）。</summary>
        public const float SpikeBackupLifetimeSeconds = SpikeTtlSeconds + SpikeBackupLifetimeMarginSeconds;

        /// <summary>
        /// 伤害总量倍率（= 1）：20 发合计 = **一份**借用计划总量（每发 = 计划总量 ÷ 20）。
        /// <para>
        /// **这是本波唯一需要端内调的旋钮**：冰刺雨是新招（旧 S08 槽 2 是「冰柱」实体障碍，没有同语义旧基准），
        /// 原版单发吃的是 prefab 自带 4×100 = 400 武器伤害（且 `SpawnAbility` 无法注入 mod 伤害），
        /// 因此「mod 的一发该等于计划的几分之一」只能先按既有等值配平法则（m11 光束 / m12 根刺 / m14 酸液
        /// 都是「总量守恒」）取 1，端内实测后再改**这一个常量**（禁在宿主里乘系数）。
        /// </para>
        /// </summary>
        public const float SpikeTotalPlanMultiplier = 1f;

        /// <summary>借用伤害计划 id（`S08_A08a`「霜王冰息」= frost damage；
        /// 原 `S08_A06` 新库是 #6 霜王嗜血（纯 apply_buff 无伤害块），借了等于借空）。</summary>
        public const string SpikeBorrowSkillId = "S08_A08a";

        /// <summary>施法起手演出 prefab（`fx_frozenking_spikerain_summoning`，znetscene，TD=5，Chain swirls×2）。</summary>
        public const string SpikeFxPrefab = "fx_frozenking_spikerain_summoning";

        /// <summary>起手演出存活（秒，prefab TD = 5）。</summary>
        public const float SpikeFxLifetimeSeconds = 5f;

        private static readonly Dictionary<string, FrozenKingSpikeProfile> s_spikeProfiles = BuildSpikeProfiles();

        /// <summary>取某 Volley 机制键的冰刺雨档；未登记 / 未知回落 <see cref="FrozenKingSpikeProfile.Disabled"/>。</summary>
        public static FrozenKingSpikeProfile SpikeProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return FrozenKingSpikeProfile.Disabled;
            FrozenKingSpikeProfile p;
            return s_spikeProfiles.TryGetValue(mechanicKey.Trim(), out p) ? p : FrozenKingSpikeProfile.Disabled;
        }

        private static Dictionary<string, FrozenKingSpikeProfile> BuildSpikeProfiles()
        {
            var l = new Dictionary<string, FrozenKingSpikeProfile>(StringComparer.Ordinal);
            l[SpikeRainMechanicKey] = new FrozenKingSpikeProfile(
                true, SpikePrefabName, SpikeShotCount, SpikeShotIntervalSeconds, SpikeSpeedMetersPerSecond,
                SpikeSpawnHeightMeters, SpikeSpawnRadiusMeters, SpikeTtlSeconds, SpikeTotalPlanMultiplier,
                SpikeBorrowSkillId, SpikeRainActionName, SpikeFxPrefab, SpikeFxLifetimeSeconds);
            return l;
        }

        /// <summary>
        /// 单发伤害 = 传入总量 ÷ 发数（调用方传的是**已乘 <see cref="SpikeTotalPlanMultiplier"/> 的有效总量**）。
        /// <para>
        /// <b>m17 起本体委托单源内核 <see cref="VanillaCarrierDoseRules.PerDose"/></b>（六载体共用一份除法/除零/NaN 闸）：
        /// 本档只提供「落回发数 = <see cref="SpikeShotCount"/>」与「倍率 1f（只做除法，乘 1.0 在 IEEE 下精确，位级不变）」。
        /// 位级相等由 <c>tests/VanillaCarrierDoseRulesTests</c> 锁住。
        /// </para>
        /// </summary>
        public static float SpikePerShotDamage(float planTotal, int shotCount)
        {
            return VanillaCarrierDoseRules.PerDose(planTotal, shotCount, SpikeShotCount, 1f, false);
        }

        /// <summary>
        /// 单发发射速度向量（纯函数）：从生成点指向目标点，长度恒 = <see cref="SpikeSpeedMetersPerSecond"/>。
        /// 两点重合 / 脏数据 ⇒ 回落 fallback 水平方向（仍按同一初速，绝不产出 NaN 速度）。
        /// <b>刻意不含弹道抬升</b>：原版 `SpawnAbility.SetupProjectile` 就是「朝目标直线 15 m/s + prefab 自带 gravity」，
        /// 加抬升反而是偏离（与 m14 酸液那套抛物线抬升**不是**同一口径）。
        /// </summary>
        public static DdVec3 SpikeLaunchVelocity(DdVec3 from, DdVec3 to, DdVec3 fallbackForward)
        {
            float dx = to.X - from.X;
            float dy = to.Y - from.Y;
            float dz = to.Z - from.Z;
            bool dirty = float.IsNaN(dx) || float.IsNaN(dy) || float.IsNaN(dz)
                         || float.IsInfinity(dx) || float.IsInfinity(dy) || float.IsInfinity(dz);
            if (!dirty)
            {
                float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len > SpikeDirectionEpsilon)
                {
                    float k = SpikeSpeedMetersPerSecond / len;
                    return new DdVec3(dx * k, dy * k, dz * k);
                }
            }
            // 退化：水平回落方向 × 初速（向下 15° 让镜头看得出「斜射」，与「朝目标」同量级的观感）
            DdVec3 flat = new DdVec3(fallbackForward.X, 0f, fallbackForward.Z).NormalizedHorizontal();
            if (flat.IsZero) flat = new DdVec3(0f, 0f, 1f);
            const float degenerateDown = -0.25f;
            float norm = MathF.Sqrt(flat.X * flat.X + degenerateDown * degenerateDown + flat.Z * flat.Z);
            float scale = SpikeSpeedMetersPerSecond / norm;
            return new DdVec3(flat.X * scale, degenerateDown * scale, flat.Z * scale);
        }

        /// <summary>方向解算的退化阀（米）：与 Core 其他几何判据同量级（`1e-4`）。</summary>
        public const float SpikeDirectionEpsilon = 1e-4f;

        /// <summary>
        /// 单发精度抖动（度，**半角**）：取证 `SpawnAbility.m_projectileAccuracy = 3` ⇒ 原版每发在 ±3° 锥内随机。
        /// <para>
        /// 为什么必须由我们自己做（三审 G4）：`m_projectileAccuracy` 是 **SpawnAbility 的字段**，原版在
        /// `SetupProjectile` 里用它算方向；而 `Projectile.Setup` 本身**不做任何散布**（它只吃传进来的速度向量）。
        /// 本波走路线 B 自管撒布、根本不经过 SpawnAbility ⇒ 不自己抖，20 发就会精确汇聚成一条线，
        /// **比原版更准**（观感是「冰锥串成一束」而不是「一片冰刺雨」）。
        /// </para>
        /// </summary>
        public const float SpikeAccuracyDegrees = 3f;

        /// <summary>
        /// 在 <paramref name="spreadDegrees"/> 半角锥内抖动速度方向（纯函数，零 Unity，可单测）。
        /// 锥内取点口径 = `θ = spread · √roll`（面积均匀，不扎堆锥心）+ `φ = 2π · azimuthRoll`；
        /// 结果**保持原速度大小**（原版精度抖动只改方向不改初速）。
        /// 边界：spread ≤ 0 / NaN ⇒ 原样返回；零向量 / 脏数据 ⇒ 原样返回（绝不掷 NaN）。
        /// </summary>
        public static DdVec3 SpikeApplySpread(DdVec3 velocity, float spreadDegrees, float radialRoll, float azimuthRoll)
        {
            float speed = (float)Math.Sqrt(velocity.X * velocity.X + velocity.Y * velocity.Y + velocity.Z * velocity.Z);
            if (speed <= SpikeDirectionEpsilon) return velocity;
            if (float.IsNaN(spreadDegrees) || spreadDegrees <= 0f) return velocity;
            if (float.IsNaN(radialRoll) || float.IsNaN(azimuthRoll)) return velocity;

            float spreadRad = Math.Min(spreadDegrees, 45f) * (MathF.PI / 180f);
            float radial = radialRoll < 0f ? 0f : (radialRoll > 1f ? 1f : radialRoll);
            float theta = spreadRad * MathF.Sqrt(radial);
            float phi = MathF.PI * 2f * azimuthRoll;

            // 正交基：dir 为轴；up 退化（速度几乎垂直）时换 +X 做参考轴（避免叉乘为零）
            float dx = velocity.X / speed, dy = velocity.Y / speed, dz = velocity.Z / speed;
            float refX = 0f, refY = 1f, refZ = 0f;
            if (Math.Abs(dy) > 0.9f) { refX = 1f; refY = 0f; refZ = 0f; }
            float rx = refY * dz - refZ * dy, ry = refZ * dx - refX * dz, rz = refX * dy - refY * dx;
            float rLen = MathF.Sqrt(rx * rx + ry * ry + rz * rz);
            if (rLen <= SpikeDirectionEpsilon) return velocity;
            rx /= rLen; ry /= rLen; rz /= rLen;
            float ux = dy * rz - dz * ry, uy = dz * rx - dx * rz, uz = dx * ry - dy * rx;

            float cosT = MathF.Cos(theta), sinT = MathF.Sin(theta);
            float cosP = MathF.Cos(phi), sinP = MathF.Sin(phi);
            float nx = dx * cosT + (rx * cosP + ux * sinP) * sinT;
            float ny = dy * cosT + (ry * cosP + uy * sinP) * sinT;
            float nz = dz * cosT + (rz * cosP + uz * sinP) * sinT;
            float nLen = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nLen <= SpikeDirectionEpsilon) return velocity;
            float k = speed / nLen;
            return new DdVec3(nx * k, ny * k, nz * k);
        }

        // ---------- 冰刺雨档钳制与归一（三审 W2/W9：Core 里写了钳制函数就必须有人消费） ----------

        /// <summary>生成高度上限（米，防把冰刺下到天上/地下）。</summary>
        public const float MaxSpikeSpawnHeightMeters = 60f;

        /// <summary>散布半径上限（米；原版 30，留余量）。</summary>
        public const float MaxSpikeSpawnRadiusMeters = 50f;

        /// <summary>初速上限（米/秒；原版 15）。</summary>
        public const float MaxSpikeSpeedMetersPerSecond = 60f;

        /// <summary>相邻发间隔上限（秒；纯分帧用，超过 1s 会变成「一发一发掉」）。</summary>
        public const float MaxSpikeShotIntervalSeconds = 1f;

        /// <summary>生成高度钳 0~60 米；NaN/负数 ⇒ 0（零 Unity，可单测）。</summary>
        public static float ClampSpikeSpawnHeight(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxSpikeSpawnHeightMeters);
        }

        /// <summary>散布半径钳 0~50 米；NaN/负数 ⇒ 0（零 Unity，可单测）。</summary>
        public static float ClampSpikeSpawnRadius(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxSpikeSpawnRadiusMeters);
        }

        /// <summary>初速钳 1~60 米/秒；NaN/非正 ⇒ <see cref="SpikeSpeedMetersPerSecond"/>（零 Unity，可单测）。</summary>
        public static float ClampSpikeSpeed(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return SpikeSpeedMetersPerSecond;
            return Math.Min(requested, MaxSpikeSpeedMetersPerSecond);
        }

        /// <summary>相邻发间隔钳 0~1 秒；NaN/负数 ⇒ 0（= 同帧全出，原版 delay=0 语义）。</summary>
        public static float ClampSpikeShotInterval(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxSpikeShotIntervalSeconds);
        }

        /// <summary>
        /// 把外来的冰刺雨档**归一**（发数/间隔/高度/半径/初速全部过钳制）：宿主只认归一后的档，
        /// 防止「档里写了 999 发 / -5 米高度」这类脏数据被直接拿去循环（三审 W9：钳制函数必须有消费点）。
        /// 未启用档原样返回（早退不消耗）。
        /// </summary>
        public static FrozenKingSpikeProfile NormalizeSpikeProfile(FrozenKingSpikeProfile profile)
        {
            if (!profile.Enabled) return profile;
            return new FrozenKingSpikeProfile(
                true,
                profile.PrefabName,
                ClampShotCount(profile.ShotCount),
                ClampSpikeShotInterval(profile.ShotIntervalSeconds),
                ClampSpikeSpeed(profile.SpeedMetersPerSecond),
                ClampSpikeSpawnHeight(profile.SpawnHeightMeters),
                ClampSpikeSpawnRadius(profile.SpawnRadiusMeters),
                profile.TtlSeconds,
                profile.TotalPlanMultiplier,
                profile.BorrowSkillId,
                profile.ActionName,
                profile.FxPrefab,
                profile.FxLifetimeSeconds);
        }


        // ---------- ③ 召触手档（范式 B 真单位） ----------

        /// <summary>触手 prefab 名（znetscene 命中；HP80 / faction=Boss / 无 CharacterDrop / CTD 9~12s）。</summary>
        public const string TendrilPrefabName = "Tendril";

        /// <summary>
        /// 每次施放召几只 = **9**（原版 `spawn_tendril.minToSpawn = maxToSpawn = 9`，逐项一致，不做收敛）。
        /// 强度来源是原版 prefab 原生属性（远程闪电投掷手，aiRange40 / interval5），mod 侧只做友方化 + TTL + 零掉落。
        /// </summary>
        public const int TendrilPerCastCount = 9;

        /// <summary>触手落点散布半径（米；原版 `spawn_tendril.spawnRadius = 15` + `circleSpawn = 1` 环形）。</summary>
        public const float TendrilSpawnSpreadRadiusMeters = 15f;

        // ---------- ④ CSV 行走 CSV 计划时的原版演出档（左键「锁链砸击」） ----------

        /// <summary>左键技能行 id（`S08_A02a`「霜王震踏」= 有 damage 块的真身行；
        /// 原 `S08_A02`「冰拳」已随 S 系 CSV 退役）。</summary>
        public const string ChainSlamSkillId = "S08_A02a";

        /// <summary>左键动作名（唯一字面量源）。</summary>
        public const string ChainSlamActionName = "锁链砸击";

        /// <summary>左键命中演出 prefab（`fx_frozenking_chain_ground_impact_1`，znetscene，22 PS + 冰裂贴花 + 2.3 屏震）。</summary>
        public const string ChainSlamFxPrefab = "fx_frozenking_chain_ground_impact_1";

        /// <summary>左键演出存活（秒，prefab TD = 2.3）。</summary>
        public const float ChainSlamFxLifetimeSeconds = 2.3f;

        /// <summary>左键演出前向偏移（米）：砸击落在身前，原版 `m_attackRange = 10` 的近端。</summary>
        public const float ChainSlamFxForwardOffsetMeters = 2f;

        /// <summary>左键演出抬高（米）：地面冲击特效抬 0.2 防与地形 z-fighting。</summary>
        public const float ChainSlamFxHeightMeters = 0.2f;

        /// <summary>
        /// CSV 行施法演出表（键 = `soulId|skillId`，与 `BossMeleeSfxRules` / `BossRoarRules` 同一坐标轴）。
        /// 只覆盖**走 CSV 计划**的招（机制位不需要本表：它们的演出在各自档里）。
        /// </summary>
        private static readonly Dictionary<string, FrozenKingCastFxProfile> s_castFx =
            new Dictionary<string, FrozenKingCastFxProfile>(StringComparer.Ordinal)
            {
                {
                    "S08|" + ChainSlamSkillId,
                    new FrozenKingCastFxProfile(ChainSlamFxPrefab, ChainSlamFxLifetimeSeconds,
                        ChainSlamFxForwardOffsetMeters, ChainSlamFxHeightMeters)
                }
            };

        /// <summary>取某 (武魂, CSV 技能行) 的施法演出档；未登记返回 <see cref="FrozenKingCastFxProfile.None"/>（零开销）。</summary>
        public static FrozenKingCastFxProfile CastFxFor(string soulId, string skillId)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(skillId)) return FrozenKingCastFxProfile.None;
            FrozenKingCastFxProfile p;
            return s_castFx.TryGetValue(soulId + "|" + skillId, out p) ? p : FrozenKingCastFxProfile.None;
        }

        // ---------- 真身动作名覆写表（真身槽叫法与 CSV 常态魂技名不同时登记） ----------
        // 为什么需要：左键在真身里叫「锁链砸击」（原版 FrozenKing 的锁链砸），而 CSV 行 `S08_A02` 的
        // 常态魂技名仍是「冰拳」（红线：CSV 行不改）。两份名字各自在自己的场域是对的，但没有一处
        // **可机读**的登记就会变成「注释说不一致、测试无处可查」。
        private static readonly Dictionary<string, string> s_trueBodyActionOverrides =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "S08|" + ChainSlamSkillId, ChainSlamActionName }
            };

        /// <summary>
        /// 取某 (武魂, CSV 技能行) 在真身里的**动作显示名覆写值**；未登记返回 null（= 沿用 CSV 行名）。
        /// 供真身映射一致性测试与未来 HUD 文案使用（禁在测试里手写第二份中文名）。
        /// </summary>
        public static string TrueBodyActionOverride(string soulId, string skillId)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(skillId)) return null;
            string name;
            return s_trueBodyActionOverrides.TryGetValue(soulId + "|" + skillId, out name) ? name : null;
        }

        // ---------- ⑤ 钳制纯函数（禁宿主散写边界） ----------

        /// <summary>自身范围档的球形半径上限（米；原版最大 r10 已覆盖，留余量）。</summary>
        public const float MaxAreaRadiusMeters = 20f;

        /// <summary>自身范围档的扇形张角上限（度）。</summary>
        public const float MaxAreaArcDegrees = 360f;

        /// <summary>自身范围档的跳数上限（= 本波最大 4 跳）。</summary>
        public const int MaxAreaJumpCount = 4;

        /// <summary>球形半径钳 0~20 米；NaN/负数 ⇒ 0（零 Unity，可单测）。</summary>
        public static float ClampAreaRadius(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxAreaRadiusMeters);
        }

        /// <summary>扇形张角钳 0~360 度；NaN/负数 ⇒ 0（零 Unity，可单测）。</summary>
        public static float ClampAreaArc(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxAreaArcDegrees);
        }

        /// <summary>跳数钳 1~4；非法 ⇒ 1（零 Unity，可单测）。</summary>
        public static int ClampJumpCount(int requested)
        {
            if (requested <= 0) return 1;
            return Math.Min(requested, MaxAreaJumpCount);
        }

        /// <summary>撒布发数钳 1~25（原版上限）；非法 ⇒ <see cref="SpikeShotCount"/>（零 Unity，可单测）。</summary>
        public static int ClampShotCount(int requested)
        {
            if (requested <= 0) return SpikeShotCount;
            return Math.Min(requested, 25);
        }

        /// <summary>第 <paramref name="jumpIndex"/> 跳的延迟（秒）；越界 / 档内延迟表缺失 ⇒ 0（立即结算）。</summary>
        public static float JumpDelay(BossPierceAreaProfile profile, int jumpIndex)
        {
            if (jumpIndex < 0) return 0f;
            if (profile.JumpDelaysSeconds == null || jumpIndex >= profile.JumpDelaysSeconds.Length) return 0f;
            float d = profile.JumpDelaysSeconds[jumpIndex];
            return float.IsNaN(d) || d < 0f ? 0f : d;
        }

        /// <summary>
        /// 本档是否需要**延迟调度**（多跳 / 首跳非零延迟）：false = 走旧同步链（S06 与首跳 0 延迟的单跳招）。
        /// 判据单源在这里，宿主禁自己数跳数/比延迟。
        /// </summary>
        public static bool RequiresScheduledJumps(BossPierceAreaProfile profile)
        {
            if (profile.JumpCount > 1) return true;
            return JumpDelay(profile, 0) > 0f;
        }

        /// <summary>
        /// 由档构造选敌计划（禁宿主自拼 <see cref="TargetingPlan"/>）：扇形走 `enemy_cone`（张角 + 射程），
        /// 自身球形走 `enemy_circle_self`（半径）。`radius` 对扇形不参与、`angle` 对球形不参与。
        /// </summary>
        public static TargetingPlan ToTargetingPlan(BossPierceAreaProfile profile)
        {
            if (profile.Shape == SkillTargeting.EnemyCircleSelf)
            {
                return new TargetingPlan(
                    SkillTargeting.EnemyCircleSelf,
                    ClampAreaRadius(profile.RadiusMeters),
                    0f, false, 0f, 0f, 0f);
            }
            // HasArc 真正接上消费（三审 W3）：档里没声明张角时不硬给一个 0° 扇（那会变成「永远打空」），
            // 而是交给 SkillTargetQuery 的「未声明 = 只要求正前方」口径（与 CSV 解析层同一语义）。
            return new TargetingPlan(
                SkillTargeting.EnemyCone,
                0f,
                ClampAreaArc(profile.ArcDegrees),
                profile.HasArc,
                profile.ReachMeters > 0f ? profile.ReachMeters : 0f,
                0f, 0f);
        }
    }
}
