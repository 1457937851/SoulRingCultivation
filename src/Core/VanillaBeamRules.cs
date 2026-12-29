using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m11「原版载体直放」试点（片 1：纯 Core，零 Unity / BepInEx / Harmony / Jotunn 引用）
    //
    // 范式：不再自造弹道，直接**实例化原版投射物 prefab**（`projectile_beam`），命中判定/飞行/销毁
    //       全部交给原版 `Projectile`；武魂伤害走「HitData 注入」（`Projectile.Setup(..., hitData, ...)`
    //       把伤害抄进实例字段），只填实例字段、**不改原版资产**（不写 prefab、不进 CSV、不加枚举）。
    //
    // 四条契约（尘 2026-12 拍板 + 取证结论，改前必读，禁止顺手「补」）：
    //   ① **发射时刻算伤害**：借用行计划总量的 <see cref="TotalPlanMultiplier"/> 倍（=3，保旧 3 落点重叠 DPS）
    //      在施放瞬间算好，等值拆成 `BurstCount` 发（<see cref="PerShotDamage"/>）；
    //      20 发共用同一份数值，不逐发重算（防同一次施放内属性/账本漂移导致总量不等值）。
    //   ② **不吃真身增伤乘区**：机制位伤害按现行刻意口径**不**乘 `TrueBodyRules` 真身乘区。
    //      精确说法（别混成同一件事）：真身乘区由 `CombatDamageApplier.ComputeSkillDamage` 内的
    //      `TrueBodyInput.IsMonsterSkillCastActive` 门控（只有怪物技施放期置真）；机制位从不置该标记 ⇒ 恒 1。
    //      而本文件/运行时里「交付倍率恒 1」指的是**另一条**：`SkillPayloadScaleRules.ComputePayloadCoeff(…, 1f, 1f)`
    //      只吃计划自己的 scale×ratio（+ 引导曲线），不额外乘交付层倍率。两者都=1，但来源与开关不同。
    //      这是既有口径的继承，不是本试点的疏漏——**禁顺手补**乘区。
    //   ③ **根 ZNetView 绝不能剥**：剥掉根的 ZNetView ⇒ 没有 ZDO ⇒ `Projectile.FixedUpdate` 直返回，
    //      投射物原地不动、永不命中（m8-s07 片 5.1 踩过的坑）。生成走 `ZNetScene.GetPrefab` +
    //      非激活暂存实例化（拿到 ZDO 同步 ⇒ 队友也能看见），销毁一律 `ZNetDestroyUtil.ScheduleDestroyTree`
    //      （禁裸 `UnityEngine.Object.Destroy` / 裸 `ZNetScene.Destroy`）。
    //   ④ **借用行禁声明 `suppress_vanilla_ms`**：命中帧的平砍压制门（`CombatPatches.PatchCombatDamageGate`）
    //      依赖 `SkillHitScope.IsActive`，而 `SkillHitScope` **不跨帧**——光束命中在若干帧之后才发生，
    //      此时 scope 早已退出 ⇒ 压制窗内命中会被整发拦掉（0 伤害）。当前借用行 `S05_A04` 未声明该键，
    //      本口径由 `tests/VanillaBeamRulesTests.cs` 的数据锁钉住（declared ⇒ 红）。
    //
    // 另外两条实现口径（与「原版保真」直接相关）：
    //   · **ttl / 连发间隔 / 初速原版保真**：ttl 由 prefab 自带（3s，自管理自毁），**禁挂 `TimedDestruction`**
    //     （摘/挂都会改变原版节奏）；连发间隔 0.1s、初速 40m/s，20 连发命中即毁（不改 `m_stayAfterHit*` /
    //     `m_hitMidFlight`）；`ScheduleDestroyTree` 只是 ttl+1s 的兜底（原版自毁为主）。
    //   · **减速走 `m_onHit` 后置补挂**：`Projectile.m_onHit`（public 委托 `OnProjectileHit`）在命中结算后触发，
    //     补挂 `DdEnemyDebuffs.ApplySlow`（借用行 `apply_debuff:stat=slow,value=50,duration=3` 的语义），
    //     不改原版 prefab 的 `m_statusEffect`（那是原版自己的状态效果通道）。
    //     减速时长**固定取借用行 3s**，不吃 `ControlDurationMultiplier` 被动（尘裁决钉死：机制位控场时长不随
    //     玩家被动膨胀，与「机制位不吃真身乘区」同一条思路）。
    //
    // 取证来源（反编译副本 = assembly_valheim 1.0.21 / ilspy，行号供复核；本单内已逐条核对）：
    //   `Projectile.Setup` 408-461（命中数据抄入实例字段：m_damage/m_skill/m_raiseSkillAmount …，抄写点 :434）、
    //   `Projectile.FixedUpdate` 255 起（:257 `if (!m_nview.IsValid()) return;` ⇒ 剥根网络面 = 永不飞行）、
    //   `Projectile.OnHit` 570 起（m_onHit 触发 :691、玩家命中涨技能 :698、命中即毁 = :717/:723 两处
    //     `ZNetScene.instance.Destroy`，分别对应动态刚体与非刚体命中）、
    //   `Projectile.m_onHit` 字段 :146、`HitData.m_skillRaiseAmount` 704（默认 1f）。
    // ============================================================================================

    /// <summary>
    /// 原版光束载体参数档（m11 试点）：prefab 名 / 连发数 / 连发间隔 / 初速 / 载体自带 ttl / 补挂减速。
    /// 发数、间隔、初速、ttl 全部按「原版保真」定档（取证结论，见文件头）；减速值借借用行的 apply_debuff 语义。
    /// </summary>
    public readonly struct VanillaBeamProfile
    {
        public VanillaBeamProfile(
            bool enabled,
            string prefabName,
            int burstCount,
            float burstIntervalSeconds,
            float speed,
            float ttlSeconds,
            float slowPct,
            float slowSeconds,
            string borrowSkillId)
        {
            Enabled = enabled;
            PrefabName = prefabName ?? "";
            BurstCount = burstCount;
            BurstIntervalSeconds = burstIntervalSeconds;
            Speed = speed;
            TtlSeconds = ttlSeconds;
            SlowPct = slowPct;
            SlowSeconds = slowSeconds;
            BorrowSkillId = borrowSkillId ?? "";
        }

        /// <summary>是否启用原版载体直放（false = 该 MechanicKey 保持旧 Volley 演出零变化）。</summary>
        public bool Enabled { get; }

        /// <summary>原版投射物 prefab 名（`ZNetScene.GetPrefab` 取件；空 = 不可用档）。</summary>
        public string PrefabName { get; }

        /// <summary>连发数（伤害总量按此均分，等值配平）。</summary>
        public int BurstCount { get; }

        /// <summary>连发间隔（秒，原版保真 0.1）。</summary>
        public float BurstIntervalSeconds { get; }

        /// <summary>初速（米/秒，原版保真 40）。</summary>
        public float Speed { get; }

        /// <summary>载体自带 TTL（秒，prefab 自管理自毁；本档只读来算兜底销毁时刻，**不写入 prefab**）。</summary>
        public float TtlSeconds { get; }

        /// <summary>命中补挂的减速百分比（借用行 apply_debuff slow 语义）。</summary>
        public float SlowPct { get; }

        /// <summary>命中补挂的减速持续秒数。</summary>
        public float SlowSeconds { get; }

        /// <summary>借用 CSV 伤害/减速计划的技能 id（运行时 `SkillPrimitiveRunner.TryGetPlan` 解析）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档（旧 Volley 演出零变化）。</summary>
        public static readonly VanillaBeamProfile Disabled =
            new VanillaBeamProfile(false, "", 0, 0f, 0f, 0f, 0f, 0f, "");
    }

    /// <summary>
    /// 原版载体直放（m11 试点）的常量与参数真源：S05 亚格鲁斯槽 3 从「火球连（3 个地面火圈）」
    /// 换成**原版火焰光束**（`projectile_beam`）。范式与契约全文见本文件头。
    /// </summary>
    public static class VanillaBeamRules
    {
        // ---------- 原版保真定档（取证结论，禁随手动） ----------

        /// <summary>
        /// 原版火焰光束投射物 prefab 名（唯一的取件名，运行时零其它字面量）。
        /// <para>
        /// 取证出处：<c>Assets/Characters/GoblinKing/attacks/projectile_beam.prefab</c>（资产清单 manifest_extended，
        /// 监工三审取证；本单未自行复核资产包）。它与「亚格鲁斯（GoblinKing）」身份天然对齐。
        /// </para>
        /// <para>
        /// **刻意不入玩家可选白名单** <c>SkillVanillaProjectileCatalog</c>（那是 CSV `prefab=` 参数的值域，
        /// 玩家侧可选造型必须可安全驱用）；Boss 专属弹道走本机制表而非玩家参数面，两名表互不干涉。
        /// </para>
        /// </summary>
        public const string PrefabName = "projectile_beam";

        /// <summary>连发数 = 伤害总量均分数（20）。</summary>
        public const int BurstCount = 20;

        /// <summary>
        /// 伤害总量口径倍率（= 3）：新光束单发 = <b>3 × 计划总量 ÷ 发数</b>。
        /// 出处：旧「火球连」演出是 3 个地面火圈**落点重叠**，重叠区实际吃 3 份计划伤害；
        /// 尘 2026-12-03 平衡裁决 = **保旧 DPS**，故新载体按 3 倍计划总量等值拆分（不是 1 倍）。
        /// 改这个值等于改 Boss 强度，属平衡面，须尘重新拍板。
        /// </summary>
        public const float TotalPlanMultiplier = 3f;

        /// <summary>连发间隔（秒）。</summary>
        public const float BurstIntervalSeconds = 0.1f;

        /// <summary>初速（米/秒）。</summary>
        public const float BeamSpeed = 40f;

        /// <summary>
        /// 起射点前移量（米，从施法者胸口沿射向）：避免光束第一帧与施法者自身胶囊体相交（原版法杖类同为前移发射）。
        /// 从运行时散写收编至此（V11），改值只此一处。
        /// </summary>
        public const float LaunchOffsetMeters = 0.4f;

        /// <summary>载体自带 TTL（秒；prefab 自管理自毁，禁挂 TimedDestruction）。</summary>
        public const float TtlSeconds = 3f;

        /// <summary>兜底销毁余量（秒）：ttl + 1s，原版自毁为主，兜底只防「自毁没跑」的残余。</summary>
        public const float BackupLifetimeMarginSeconds = 1f;

        /// <summary>兜底销毁时刻（秒）= <see cref="TtlSeconds"/> + <see cref="BackupLifetimeMarginSeconds"/>。</summary>
        public const float BackupLifetimeSeconds = TtlSeconds + BackupLifetimeMarginSeconds;

        // ---------- 点光火橙（尘微补裁决 2，端内回归后拍板） ----------
        // 说明：Core 项目**不允许引用 UnityEngine**（csproj 硬约束）⇒ 这里不能直接声明 Color，
        // 改为 RGBA 四个 float 常量作单一真源，运行时在 VanillaBeamRuntime.TintPointLights 里组装成 Color。

        /// <summary>点光颜色 · 红（**尘裁决：调火橙，偏离原版资产**）。原版 `projectile_beam` 点光是品红
        /// RGBA(1, 0.154, 0.312)，与 S05「熔岩/火焰」身份违和；运行时只改**实例**的 Light.color，不动 prefab 资产。</summary>
        public const float BeamLightColorR = 1f;

        /// <summary>点光颜色 · 绿。取值与仓内火系主色同值：`SoulSkillFx.ElementColor("fire")` 与
        /// `SkillProjectiles.ElementColor("fire")` 两处独立出处均为 (1, 0.55, 0.2) —— 光束点光与其它火系演出同色系。</summary>
        public const float BeamLightColorG = 0.55f;

        /// <summary>点光颜色 · 蓝（同上，与仓内 fire 元素色同值）。</summary>
        public const float BeamLightColorB = 0.2f;

        /// <summary>点光颜色 · 透明度（Light.color 的 alpha 不参与渲染，保留完整 RGBA 只为与原版色值对照）。</summary>
        public const float BeamLightColorA = 1f;

        // ---------- 借用行语义（减速补挂） ----------

        /// <summary>命中补挂减速百分比（= 借用行 `apply_debuff:stat=slow,value=50`）。</summary>
        public const float SlowPct = 50f;

        /// <summary>命中补挂减速秒数（= 借用行 `duration=3`）。</summary>
        public const float SlowSeconds = 3f;

        /// <summary>借用行的技能 id（伤害计划 + 减速语义的唯一来源）。
        /// <para>【S 系落库波 2026-12-07】`S05_A04` → <c>S05_A08a</c>：新库 #4「亚格咆哮」damage scale 只有 0.4
        /// （光束会被砍成四成）、且不是 fire 专行；#8「亚格焰息」是 S05 唯一 fire damage 行（scale=1）。</para></summary>
        public const string BorrowSkillId = "S05_A08a";

        /// <summary>本试点启用档的机制键（S05 亚格鲁斯槽 3）。</summary>
        public const string MechanicKey = "S05_volley";

        private static readonly Dictionary<string, VanillaBeamProfile> s_profiles = BuildProfiles();

        /// <summary>
        /// 取某 Volley 机制键的原版载体档；未登记 / 未知 / 空键回落 <see cref="VanillaBeamProfile.Disabled"/>
        /// （该键保持旧 Volley 演出，零行为变化）。结构照 <see cref="BossMechanicRules.VolleyFanProfileFor"/> 同构：
        /// 表是唯一真源，取值只做原样透出（档内数值已是定档常量，运行时不再二次钳制，避免「两处各算一遍」）。
        /// </summary>
        public static VanillaBeamProfile BeamProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return VanillaBeamProfile.Disabled;
            VanillaBeamProfile p;
            return s_profiles.TryGetValue(mechanicKey, out p) ? p : VanillaBeamProfile.Disabled;
        }

        /// <summary>
        /// 单发伤害 = 传入总量 ÷ 发数（尘裁决「总量等值」配平）。调用方传的是**已乘
        /// <see cref="TotalPlanMultiplier"/> 的有效总量**（3 × 计划总量）。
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

        // 原版载体档真源表：键 = Volley MechanicKey；本试点只启用 S05（m11 单点，其余键零变化）。
        private static Dictionary<string, VanillaBeamProfile> BuildProfiles()
        {
            var l = new Dictionary<string, VanillaBeamProfile>(StringComparer.Ordinal);
            // S05 亚格鲁斯：原版火焰光束直放（20 连发 × 0.1s / 40m/s / prefab 自带 3s ttl；
            // 伤害总量借 S05_A04 熔岩计划，等值拆 20 发；命中补挂 50% / 3s 减速）。
            l[MechanicKey] = new VanillaBeamProfile(
                true, PrefabName, BurstCount, BurstIntervalSeconds, BeamSpeed, TtlSeconds,
                SlowPct, SlowSeconds, BorrowSkillId);
            return l;
        }
    }
}
