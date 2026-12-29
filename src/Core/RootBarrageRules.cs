using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m12「原版载体直放」第二棒（片 1：纯 Core，零 Unity / BepInEx / Harmony / Jotunn 引用）
    //
    // 范围：S02 古树长老真身槽 3「根刺投射」从「借 S06_A03 计划做 5 发扇射（DdVolleyFan 空中扇形）」
    //       换成**原版 `gdking_root_projectile` 载体直放（25 连发）**。载体 prefab 取证结论见
    //       `E:/tools/dd-backlog/m12-root-barrage-forensics.md`（原始证据 `m12-rootprobe-raw.log`）。
    //
    // ⚠ **路径 A 的历史与 m17 现状（改前必读）**：m12 波按尘 2026-12-03 裁决**复制一套独立驱动**
    //   （`src/RootBarrageRuntime.cs` 的 `DdRootBarrage`），m11 光束（`src/VanillaBeamRuntime.cs` /
    //   `src/Core/VanillaBeamRules.cs`）当波**零触碰**（不泛化、不改名、不给 m11 加开关）—— 理由是 m11 是
    //   端内已回归 7 PASS 的冻结试点（含点光染色 / 减速补挂等根刺完全没有的路径），当波泛化会改动已验证代码。
    //   **该裁决的代价（伤害注入链两处各一份 / 必须逐行等价 / CSV 属性链改动两处同改 / 单向互指注释 +
    //   等价锁）已由 m17「泛化债收敛」波整体销账**：六份载体（beam / root / spit / 冰刺雨 / 毒云 / 新星）的
    //   伤害注入链**服务链本体**已收成 Core 一份纯函数内核 `src/Core/VanillaCarrierDoseRules.cs`
    //   （遍历 → 累加 → 摊分（位级保序）→ 按块等比还原 → 失败文案）+ 插件侧薄胶水
    //   `src/DdVanillaCarrierDamage.cs`（合成 LearnedSkill / ComputePayloadCoeff / ComputeSkillDamage /
    //   WriteDamage 累加）。**CSV 属性链现在全仓只有一处** —— 逐行等价锁与互指约定已删除，改由
    //   「宿主薄调用锁（零算术回流）+ 内核单源锁 + 六载体次序锁 + 位级相等锁」守护
    //   （`tests/RootBarrageWiringLockTests.cs` / `tests/VanillaCarrierDoseRulesTests.cs`）。
    //   本载体在伤害链上只剩**参数层**：发数 25 / 回落发数 `BurstCount` / 倍率 5 / 次序 DivideThenMultiply /
    //   命名「单发」。仍**不收敛**的只剩 `BuildHitData`（四份 Projectile 逐行等价 + 两份 Aoe 差异大，
    //   m17 刻意不碰），它的 BuildHitData 等价锁仍在位（`tests/RootBarrageWiringLockTests.cs:740`）。
    //
    // 六条契约（尘 2026-12-03 四裁决 + 取证结论，改前必读，禁止顺手「补」）：
    //   ① **发射时刻算伤害 + 5 倍计划总量**：旧扇形 5 发各吃一份计划伤害 ⇒ 合计 5 份（与 m11 同法则：
    //      新载体按「旧演出实际吃掉的总量」配平）；本载体单发 = **计划总量 × 5 ÷ 25**
    //      （`TotalPlanMultiplier = 5`）。25 发共用同一份数值，不逐发重算。
    //   ② **不吃真身增伤乘区**：机制位伤害按现行刻意口径**不**乘真身乘区（门控在 `CombatDamageApplier`
    //      的 `IsMonsterSkillCastActive`，机制位从不置该标记 ⇒ 恒 1）；`ComputePayloadCoeff(…, 1f, 1f)`
    //      的「交付倍率恒 1」是另一条（只吃计划自己的 scale×ratio）。两条都=1 但来源不同，**禁顺手补**。
    //   ③ **根 ZNetView 绝不能剥**：剥掉根 ZNetView ⇒ 没有 ZDO ⇒ `Projectile.FixedUpdate` 直返回 ⇒
    //      投射物原地不动、永不命中。生成走 `ZNetScene.GetPrefab` + 非激活暂存实例化（保留 ZDO 同步 ⇒
    //      队友可见），销毁一律 `ZNetDestroyUtil.ScheduleDestroyTree`。
    //   ④ **借用行禁声明 `suppress_vanilla_ms`**：命中帧的平砍压制门依赖 `SkillHitScope.IsActive`，而 scope
    //      **不跨帧**——根刺命中在若干帧之后才发生 ⇒ 声明该键会把自己的命中整发抹 0。
    //   ⑤ **借用行只消费 damage payload**：借用行 `S06_A03` 自带的 `delivery=projectile(speed=20;pattern=linear)`
    //      与 `targeting=enemy_line(length=14;width=1.5)` **被本载体取代**（原版 prefab 的弹道/命中/射程全部
    //      由 `gdking_root_projectile` 决定：直线 vel30 / ttl6 / 射程 180m / rayRadius 0.5 单体命中）。
    //      即：`damage:scale=1,type=pierce` 那一块是唯一下游消费的内容；delivery/targeting 两份参数**不参与**
    //      本载体任何计算，也不得据此在本文件「对齐」speed/length（那是两条不同语义的参数面）。
    //   ⑥ **不做的事（尘裁决钉死，禁「顺手改进」）**：零染色（根刺 = 纯孢子粒子、无点光，保真原版自然绿）；
    //      无减速（`SlowPct = 0`，**不挂 `m_onHit`**）；不补命中特效（`m_hitEffects` 自带的
    //      `vfx_gdking_projectile_hit` / `sfx_gdking_projectile_hit` 由 `EffectList.Create` 直接 Instantiate
    //      自动播放，取证已澄清 `GetPrefab(...)=NULL` 属正常，**勿误判断链去重新注册**）。
    //
    // 手感回填（取证实测值，`HitData` 必须写回，否则被 HitData 默认值抹平）：
    //   `m_attackForce = 0`（**无推力**，绝不套 m11 光束的 40）/ `m_blockable = false` / `m_dodgeable = false` /
    //   `m_backstabBonus = 4`。四个常量在此单源声明，运行时回填时与 prefab 实例值比对（漂移只告警不改行为）。
    //
    // 取证来源（`E:/tools/dd-backlog/m12-root-barrage-forensics.md`；反编译副本 = assembly_valheim 1.0.21 / ilspy）：
    //   `Projectile.Setup:408-461`（传入 hitData 时整组覆盖 `m_damage/m_blockable/m_dodgeable/m_attackForce/
    //   m_backstabBonus/m_healthReturn/m_eitrAdd/m_skill/m_raiseSkillAmount(:434)/m_hitVariant/m_hitType`）、
    //   `Projectile.FixedUpdate:255` 起（`:257` 无有效 ZNetView 直接 return）、`Projectile.OnHit:570` 起
    //   （命中即毁 `:717`/`:723`）、`HitData.m_skillRaiseAmount:704`（默认 `1f`）、
    //   `Attack.FireProjectileBurst`（散布实现锚点：绕 `Vector3.up` 的偏航 + 绕 `Cross(dir, up)` 的俯仰各
    //   取 `Random.Range(-accuracy, accuracy)` 度 —— 本载体照此两轴抖动，见 `SpreadDegrees`）。
    // ============================================================================================

    /// <summary>
    /// 原版根刺弹幕载体参数档（m12）：prefab 名 / 连发数 / 连发间隔 / 初速 / 载体自带 ttl / 散布角。
    /// 发数、间隔、初速、ttl、散布全部按「原版保真」定档（取证结论，见文件头）；本档**无减速、无染色**字段
    /// （根刺两项都没有，不登记「值为 0 的可调项」以免被误当开关）。
    /// </summary>
    public readonly struct RootBarrageProfile
    {
        public RootBarrageProfile(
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

        /// <summary>是否启用原版根刺载体直放（false = 该 MechanicKey 保持旧 Volley 演出零变化）。</summary>
        public bool Enabled { get; }

        /// <summary>原版投射物 prefab 名（`ZNetScene.GetPrefab` 取件；空 = 不可用档）。</summary>
        public string PrefabName { get; }

        /// <summary>连发数（伤害总量按此均分，等值配平）。</summary>
        public int BurstCount { get; }

        /// <summary>连发间隔（秒，原版保真 0.1）。</summary>
        public float BurstIntervalSeconds { get; }

        /// <summary>初速（米/秒，原版保真 30）。</summary>
        public float Speed { get; }

        /// <summary>
        /// 载体自带 TTL（秒，prefab 自管理自毁）。
        /// <b>诊断/测试专用</b>：兜底销毁时长由 Core 常量 <see cref="BackupLifetimeSeconds"/> 单源派生
        /// （= <c>TtlSeconds + BackupLifetimeMarginSeconds</c>），**运行时不读本字段**（读取点只有
        /// <c>BackupLifetimeSeconds</c>），本字段只用于断言/日志对账与读出档内值。
        /// </summary>
        public float TtlSeconds { get; }

        /// <summary>单发散布角（度，正负对称抖动；原版 `Attack.m_projectileAccuracy` 同义）。</summary>
        public float SpreadDegrees { get; }

        /// <summary>借用 CSV 伤害计划的技能 id（运行时 `SkillPrimitiveRunner.TryGetPlan` 解析；只消费 damage 块）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档（旧 Volley 演出零变化）。</summary>
        public static readonly RootBarrageProfile Disabled =
            new RootBarrageProfile(false, "", 0, 0f, 0f, 0f, 0f, "");
    }

    /// <summary>
    /// 原版载体直放（m12 第二棒）的常量与参数真源：S02 古树长老真身槽 3 从「5 发扇形穿刺尖刺」
    /// 换成**原版根刺弹幕**（`gdking_root_projectile`，25 连发）。范式与契约全文见本文件头。
    /// </summary>
    public static class RootBarrageRules
    {
        // ---------- 原版保真定档（取证结论，禁随手动） ----------

        /// <summary>
        /// 原版根刺投射物 prefab 名（唯一的取件名，运行时零其它字面量）。
        /// <para>
        /// 取证实测：`ZNetScene.GetPrefab("gdking_root_projectile") = gdking_root_projectile`（已注册，
        /// 主路径取件成功，无需 gd_king 武器池兜底）。与「古树长老（gd_king）」身份天然对齐；
        /// 注意变体 `aspect_gdking_root_projectile`（aspect 版）与玩家法杖版 `staff_greenroots_projectile`
        /// **不是**本载体，勿替换。
        /// </para>
        /// <para>
        /// **刻意不入玩家可选白名单** <c>SkillVanillaProjectileCatalog</c>（那是 CSV `prefab=` 参数值域）；
        /// Boss 专属弹道走本机制表，两名表互不干涉。
        /// </para>
        /// </summary>
        public const string PrefabName = "gdking_root_projectile";

        /// <summary>连发数 = 伤害总量均分数（25，原版 `gd_king_shoot.m_projectileBursts`）。</summary>
        public const int BurstCount = 25;

        /// <summary>
        /// 伤害总量口径倍率（= 5）：新载体单发 = <b>5 × 计划总量 ÷ 25</b>。
        /// 出处：旧「根刺投射」是 5 发扇射、**每发各吃一份计划伤害** ⇒ 全中合计 5 份计划总量；
        /// 尘 2026-12-03 裁决 = 按旧演出实际吃掉的 5 份等值拆分（与 m11 光束 3 倍同法则）。
        /// 改这个值等于改 Boss 强度，属平衡面，须尘重新拍板。
        /// </summary>
        public const float TotalPlanMultiplier = 5f;

        /// <summary>连发间隔（秒，原版 `burstInterval=0.1`）。</summary>
        public const float BurstIntervalSeconds = 0.1f;

        /// <summary>初速（米/秒，原版 `gd_king_shoot.projectileVel=30`；`projectileVelMin=2` 是随机速度下界，本载体恒速不取）。</summary>
        public const float Speed = 30f;

        /// <summary>
        /// 起射点前移量（米，从施法者胸口沿射向）：避免第一发与施法者自身胶囊体相交（与 m11 同口径）。
        /// </summary>
        public const float LaunchOffsetMeters = 0.4f;

        /// <summary>载体自带 TTL（秒；prefab 自管理自毁，禁挂 TimedDestruction）。</summary>
        public const float TtlSeconds = 6f;

        /// <summary>兜底销毁余量（秒）：ttl + 1s，原版自毁为主，兜底只防「自毁没跑」的残余。</summary>
        public const float BackupLifetimeMarginSeconds = 1f;

        /// <summary>
        /// 兜底销毁时刻（秒）= 6 + 1 = <b>7s</b>。语义 = **恰好覆盖「ttl6 + `m_stayTTL`1」的极限 7s**
        /// （命中静态地形后还要停留 1s 才自毁，取证 ③）：早于 7s 会在「命中后停留」中途把孢子掐掉。
        /// 为什么不用「必须大于 stayTTL」那种写法：真正的约束是「ttl + stayTTL」这个**和**，不是单看 stayTTL；
        /// 另：即使原版自己已销毁、兜底又到点，**重复销毁调用本身是安全的**（`ZNetDestroyUtil.ScheduleDestroyTree`
        /// 对已销毁对象幂等），所以 7s 是「下限刚好、多一分也无害」的口径。
        /// </summary>
        public const float BackupLifetimeSeconds = TtlSeconds + BackupLifetimeMarginSeconds;

        /// <summary>
        /// 单发散布角（度，正负对称）：照原版 `<c>Attack.FireProjectileBurst</c>` 的两轴抖动
        /// （绕 `Vector3.up` 偏航 + 绕 `Cross(dir, up)` 俯仰，各取 `Random.Range(-a, a)`）。
        /// <para>
        /// **取值 = 10°，原版保真（尘 2026-12-03 裁决）**：端内探针实测原版 `gd_king_shoot` 的
        /// 有效散布角 = **10°** —— `m_projectileAccuracy = 10`、`m_projectileAccuracyMin = 20`、
        /// `m_skillAccuracy = False`（**不走`Lerp(accuracyMin, accuracy, skillFactor)`**，故有效角不是 20°）、
        /// `m_randomVelocity = False`（恒速 30 m/s）。四项实测 ⇒ 原版发射时的有效角就是 10° 原样。
        /// 本载体**直放不经过原版 `Attack`**，所以自己拿这个实测值作为抖动幅度 = 与原版同幅度。
        /// </para>
        /// <para>
        /// （历史：首波取 4° 是一个「待校准估值」，因为当时取证报告未 dump 该字段；微补单已按端内实测
        /// 校正为 10°。运行时零字面量，全部走本档，以后要改只改这一个常量。）
        /// </para>
        /// </summary>
        public const float SpreadDegrees = 10f;

        // ---------- 手感回填（取证实测的 prefab 值，单源） ----------

        /// <summary>命中的击退力（取证 `m_attackForce` **实测 0 = 无推力**；m11 光束是 40，**勿套用**）。</summary>
        public const float VanillaAttackForce = 0f;

        /// <summary>命中可被格挡（取证 `m_blockable` **实测 false**）。</summary>
        public const bool VanillaBlockable = false;

        /// <summary>命中可被闪避（取证 `m_dodgeable` **实测 false**）。</summary>
        public const bool VanillaDodgeable = false;

        /// <summary>背刺倍率（取证 `m_backstabBonus` 实测 4）。</summary>
        public const float VanillaBackstabBonus = 4f;

        /// <summary>
        /// 命中减速百分比（**决策常量，恒 0**：本载体**不挂 `m_onHit`** —— 尘裁决「无减速」，根刺只做穿刺伤害）。
        /// 运行时**无消费点**（没有 onHit 通路），声明于此只为让「无减速」由常量单源表达、可被测试与文档引用，
        /// 避免将来有人凭「m11 有减速」的印象给根刺补一条减速（那属新裁决）。
        /// </summary>
        public const float SlowPct = 0f;

        // ---------- 借用行语义 ----------

        /// <summary>借用行的技能 id（伤害计划的唯一来源）。
        /// <para>【S 系落库波 2026-12-07】`S06_A03` → <c>S06_A02a</c>：新库 #3 是蜂后觉醒（无伤害块），
        /// #2 蜂后震踏才是 pierce 伤害行（根刺投射要的就是纯穿刺伤害面）。</para></summary>
        public const string BorrowSkillId = "S06_A02a";

        /// <summary>本载体启用档的机制键（S02 古树长老槽 3）。</summary>
        public const string MechanicKey = "S02_volley";

        private static readonly Dictionary<string, RootBarrageProfile> s_profiles = BuildProfiles();

        /// <summary>
        /// 取某 Volley 机制键的原版根刺档；未登记 / 未知 / 空键回落 <see cref="RootBarrageProfile.Disabled"/>
        /// （该键保持旧 Volley 演出，零行为变化）。结构照 <see cref="VanillaBeamRules.BeamProfileFor"/> /
        /// <see cref="BossMechanicRules.VolleyFanProfileFor"/> 同构：表是唯一真源，取值只做原样透出
        /// （档内数值已是定档常量，运行时不再二次钳制，避免「两处各算一遍」）。
        /// </summary>
        public static RootBarrageProfile RootBarrageProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return RootBarrageProfile.Disabled;
            RootBarrageProfile p;
            return s_profiles.TryGetValue(mechanicKey, out p) ? p : RootBarrageProfile.Disabled;
        }

        /// <summary>
        /// 单发伤害 = 传入总量 ÷ 发数（尘裁决「总量等值」配平）。调用方传的是**已乘
        /// <see cref="TotalPlanMultiplier"/> 的有效总量**（5 × 计划总量）。
        /// <para>
        /// <b>m17 起本体委托单源内核 <see cref="VanillaCarrierDoseRules.PerDose"/></b>（六载体共用一份除法/除零/NaN 闸）：
        /// 本档只提供「回落发数 = <see cref="BurstCount"/>」与「倍率 1f（只做除法，乘 1.0 在 IEEE 下精确，位级不变）」。
        /// 位级相等由 <c>tests/VanillaCarrierDoseRulesTests</c> 锁住。
        /// </para>
        /// </summary>
        public static float PerShotDamage(float planTotal, int burstCount)
        {
            return VanillaCarrierDoseRules.PerDose(planTotal, burstCount, BurstCount, 1f, false);
        }

        // 原版载体档真源表：键 = Volley MechanicKey；本棒只启用 S02（m12 单点，其余键零变化）。
        // 与 VanillaBeamRules 的表**互斥**：同一个键不得同时命中两张表（否则 DispatchVolley 里 beam 分支
        // 在 rootBarrage 分支之前，后者永远走不到 = 「写了没人消费」；源码锁 `RootBarrage_KeyNotAlsoFan`）。
        private static Dictionary<string, RootBarrageProfile> BuildProfiles()
        {
            var l = new Dictionary<string, RootBarrageProfile>(StringComparer.Ordinal);
            // S02 古树长老：原版根刺弹幕直放（25 连发 × 0.1s / 30m/s / prefab 自带 6s ttl /
            // 2 轴 10° 小抖动（原版保真，端内实测有效角）；伤害总量借 S06_A03 穿刺计划，等值拆 25 发 ×5 倍；无减速、零染色）。
            l[MechanicKey] = new RootBarrageProfile(
                true, PrefabName, BurstCount, BurstIntervalSeconds, Speed, TtlSeconds,
                SpreadDegrees, BorrowSkillId);
            return l;
        }
    }
}
