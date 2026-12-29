using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // M8「武魂加值点数池」波（m8-vitalgrowth，2026-12-01 尘拍板，取代工单 07 的五档常量表）。
    //
    // 机制（唯一数值真源，零 Unity / BepInEx 依赖，可离线单测）：
    //   点数池 = 基础点数 × (1 + 成长率 × max(0, 等级))          // 只随等级，环数不进公式
    //   某维实发 = 点数池 × (该维比例 ÷ 该模板比例总和) × 该维兑换率  // 比例归一化
    //
    // 设计要点（全部已拍板，禁止在宿主散写数字）：
    //   - 基础点数：器武魂 10 / 兽 10 / Boss 12；成长率默认 0.02（Lv100 = 3 倍），钳位 [0, 0.05]。
    //   - 大型兽（B08/B11/B17/B27）：额外点数 2（随同级成长），**全部加在护甲**，叠加在模板分配之上。
    //   - 生命值一律走**定值**通道（MaxHpFlat），弃用 MaxHpPct 作为开武魂/附体加值；真身层（form:truebody:）不动。
    //   - 移速固定：兽/Boss 附体 +10%（MoveSpeedPct，不进池不成长）；器武魂无移速；真身 +30% 不动。
    //   - 回复类走乘率通道（StaminaRegen / SpiritRegenPct / HpRegenPct，Rested 式：只放大已有回复）。
    //   - 兽模板按 wuhun.csv 的 profile 列分派（profile 列复活为分配真源），B05/B20 显式微调优先。
    //
    // 与旧口径的关系：旧的 ArchetypeVitalBonus 五档表（40/30/18/25… 常量）已整体下线，
    // ArchetypeRules.VitalBonusFor / BeastFormRules.BonusFor 改为本域的「点数池出口」薄壳。

    /// <summary>
    /// 可分配维度：顺序稳定，用于比例字符串逐格对齐与模板维度序（不是 cfg 顺序，别混）。
    /// <para>**顺序即契约**：SoulGrowthConfig.CfgSgExchangeRate 按下标存 cfg 条目，中途插入维度会静默错位，
    /// 因此顺序由 tests/SoulGrowthRulesTests 的 EnumOrder_* 显式整数值锁住（新维度只能追加到末尾）。</para>
    /// </summary>
    public enum SoulGrowthDim
    {
        /// <summary>生命值上限（定值 MaxHpFlat，每 1 点换多少血由兑换率决定）。</summary>
        Hp,
        /// <summary>体力上限（StaminaMax）。</summary>
        StaminaMax,
        /// <summary>魂力上限（SpiritMaxFlat）。</summary>
        SpiritMax,
        /// <summary>护甲（ArmorFlat）。</summary>
        Armor,
        /// <summary>伤害百分比（DamagePct）。</summary>
        DamagePct,
        /// <summary>格挡值（BlockValueFlat）。</summary>
        BlockValue,
        /// <summary>体力回复速率（StaminaRegen，乘率百分点）。</summary>
        StaminaRegen,
        /// <summary>魂力回复速率（SpiritRegenPct，乘率百分点）。</summary>
        SpiritRegen,
        /// <summary>生命回复速率（HpRegenPct，乘率百分点）。</summary>
        HpRegen,
        /// <summary>
        /// 弹反倍率（加性，单位 = 倍率而不是百分比）：**只有弹反底座的 W18 盾模板使用**。
        /// <para>**本维不进账本**：消费走「武器字段通道」——SkillSystem.ApplySoulStats 把池值直接加到
        /// ItemDrop.ItemData.m_timedBlockBonus（底座原值 + 池弹反值），与「武器字段通道不进账本」契约一致
        /// （docs/魂技伤害公式.md:77）。<see cref="SoulGrowthRules.IsLedgerDim"/> 明确剔除本维、WriteSpecs 不产条目。</para>
        /// <para>禁止改走 StatusLedger：原版链上 StatusStat.Parry 是**充能窗口**语义
        /// （CombatPipeline 的 HasActiveCharge/ConsumeCharge），把倍率写进去会把盾变成「一次性招架充能」。</para>
        /// </summary>
        Parry,
        /// <summary>
        /// 固定减伤（定值，单位 = 每次受击抵扣的伤害点数）：**只有甲类三件（W11-W13）与 W18 两套盾模板使用**。
        /// <para>**本维进账本**（与弹反维相反）：<see cref="SoulGrowthRules.IsLedgerDim"/> 放行、WriteSpecs 产正常条目，
        /// 由开武魂条目承载 ⇒ 开关式（收武魂/死亡/退世界按 form:weapon: 前缀整体撤销）。</para>
        /// <para>消费点 = <see cref="CombatPipeline.ApplyDefenseMitigationBeforeShield"/> 的**步骤 1**：在任何抗性/护甲/格挡
        /// 之前先按点数抵扣总伤，再按 scale = max(0, 总伤−N)/max(总伤, ε) 等比缩放全部分量（保伤害分布）；
        /// 总伤 ≤ N ⇒ 整份伤害归零。台账语义见 StatusStat.DamageTakenFlat。</para>
        /// <para>定位「前期稍高、成长较低」：Lv1 甲类 6.12 点、弹反盾 3.4 点、无弹反盾 6.28 点；
        /// Lv100 分别 18 / 10 / 18.46 点（兑换率 2/点，锚点见 tests/SoulGrowthRulesTests）。</para>
        /// </summary>
        DamageTakenFlat
    }

    /// <summary>
    /// 20 个模板（器 6 + 甲·裤腿 1 + 盾·弹反底座 1 + 兽模板 6 + B05/B20 微调 2 + Boss 4）。比例键与之一一对应。
    /// <para>**顺序即契约**：CfgSgRatios 按下标存 cfg 条目，见 tests/SoulGrowthRulesTests 的 EnumOrder_* 锁。</para>
    /// </summary>
    public enum SoulGrowthTemplate
    {
        WeaponMelee,
        WeaponBow,
        WeaponStaff,
        /// <summary>W11 头盔 / W12 胸甲：生命:固定减伤:护甲:生命回复 = 5:3:1:1（W13 裤腿改用 <see cref="WeaponArmorLegs"/>）。</summary>
        WeaponArmor,
        WeaponShield,
        WeaponSupport,
        BeastAgile,
        BeastTank,
        BeastCaster,
        BeastVenom,
        BeastFlyer,
        BeastMobile,
        /// <summary>B05 霜龙微调（profile=法伤AOE，被显式微调覆写）。</summary>
        BeastFrostDragon,
        /// <summary>B20 壁虱后微调（profile=坦克，被显式微调覆写）。</summary>
        BeastGjall,
        BossAgile,
        BossTank,
        BossFlyer,
        BossCaster,
        /// <summary>
        /// 盾·弹反底座模板（W18 的 10 个弹反档：0,1,2,4,6,7,10,11,12,13）：血:减伤:格挡:弹反 = 5:2:2:3。
        /// <para>**只能追加在末尾**：CfgSgRatios 按下标存 cfg 条目，插到 WeaponShield 后面会让其后
        /// 13 个模板（WeaponSupport + 8 兽 + 4 Boss）的比例键静默错位（见 tests/SoulGrowthRulesTests 的 EnumOrder_* 锁）。</para>
        /// <para>它不是「一个魂的模板」：同一个 W18 的模板随**当前底座**（SoulModels.EffectiveTier）分流，
        /// 由 <see cref="SoulGrowthRules.ShieldTemplateFor"/> 单源决定；<see cref="SoulGrowthRules.TemplateFor"/> 本身
        /// 对 W18 仍返回 WeaponShield（无弹反老口径），宿主要拿新模板必须传底座（tierIndex）。</para>
        /// </summary>
        WeaponShieldParry,
        /// <summary>
        /// 甲·裤腿模板（W13 裤腿专用：生命维换成体力维）：体力:固定减伤:护甲:生命回复 = 5:3:1:1
        /// （与 WeaponArmor 同位序同比例，仅首维 Hp → StaminaMax）。
        /// <para>**只能追加在末尾**：CfgSgRatios 按下标存 cfg 条目，插到中间会让其后模板的比例键静默错位
        /// （见 tests/SoulGrowthRulesTests 的 EnumOrder_* 锁）。</para>
        /// </summary>
        WeaponArmorLegs
    }

    /// <summary>
    /// 点数池参数快照（宿主每次重算/每次签名比对从 cfg 现读后传入，Core 不读 cfg）。
    /// 用可变类而非 32 参构造：测试只改关心的一两项。
    /// **默认值全部从 SoulGrowthRules 的出厂常量/DefaultRatiosFor 派生**（单源），本类内不写第二份数字或比例串。
    /// </summary>
    public sealed class SoulGrowthConfig
    {
        // ---------- 池 ----------
        public float WeaponBasePoints = SoulGrowthRules.DefaultWeaponBasePoints;
        public float BeastBasePoints = SoulGrowthRules.DefaultBeastBasePoints;
        public float BossBasePoints = SoulGrowthRules.DefaultBossBasePoints;
        public float LargeBeastExtraPoints = SoulGrowthRules.DefaultLargeBeastExtraPoints;
        public float GrowthPerLevel = SoulGrowthRules.DefaultGrowthPerLevel;

        // ---------- 兑换率（每 1 点换多少目标单位）----------
        public float HpPerPoint = SoulGrowthRules.DefaultHpPerPoint;
        public float StaminaPerPoint = SoulGrowthRules.DefaultStaminaPerPoint;
        public float SpiritPerPoint = SoulGrowthRules.DefaultSpiritPerPoint;
        public float ArmorPerPoint = SoulGrowthRules.DefaultArmorPerPoint;
        public float DamagePerPoint = SoulGrowthRules.DefaultDamagePerPoint;
        public float BlockPerPoint = SoulGrowthRules.DefaultBlockPerPoint;
        public float StaminaRegenPerPoint = SoulGrowthRules.DefaultStaminaRegenPerPoint;
        public float SpiritRegenPerPoint = SoulGrowthRules.DefaultSpiritRegenPerPoint;
        public float HpRegenPerPoint = SoulGrowthRules.DefaultHpRegenPerPoint;
        /// <summary>弹反兑换率（每 1 点换多少弹反倍率；0.05 ⇒ Lv100 池 30×3/12=7.5 点 ⇒ +0.375x）。</summary>
        public float ParryPerPoint = SoulGrowthRules.DefaultParryPerPoint;

        /// <summary>固定减伤兑换率（每 1 点换多少减伤点数，定值：默认 2 ⇒ 甲类 Lv100 池 9 点 = −18 伤/次）。</summary>
        public float DamageReductionPerPoint = SoulGrowthRules.DefaultDamageReductionPerPoint;

        // ---------- 盾底座（W18）----------
        /// <summary>无弹反底座（骨塔盾/铁塔盾/黑金属塔盾/蛇鳞盾）的 m_blockPower 底座系数，钳 [1,3]；弹反底座恒 1.0。</summary>
        public float NoParryBlockMultiplier = SoulGrowthRules.DefaultNoParryBlockMultiplier;

        // ---------- 比例键（字符串顺序 = 该模板维度顺序，归一化按串内数值等比）----------
        // 初值一律取 DefaultRatiosFor（唯一字面量真源），不在此处再抄一份串。
        public string RatioWeaponMelee = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponMelee);
        public string RatioWeaponBow = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponBow);
        public string RatioWeaponStaff = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponStaff);
        public string RatioWeaponArmor = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmor);
        /// <summary>W13 裤腿模板比例（体力:固定减伤:护甲:生命回复，默认 5:3:1:1）。</summary>
        public string RatioWeaponArmorLegs = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs);
        public string RatioWeaponShield = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShield);
        public string RatioWeaponShieldParry = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShieldParry);
        public string RatioWeaponSupport = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponSupport);

        public string RatioBeastAgile = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastAgile);
        public string RatioBeastTank = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastTank);
        public string RatioBeastCaster = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastCaster);
        public string RatioBeastVenom = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastVenom);
        public string RatioBeastFlyer = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastFlyer);
        public string RatioBeastMobile = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastMobile);
        public string RatioBeastFrostDragon = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastFrostDragon);
        public string RatioBeastGjall = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BeastGjall);

        public string RatioBossAgile = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossAgile);
        public string RatioBossTank = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossTank);
        public string RatioBossFlyer = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossFlyer);
        public string RatioBossCaster = SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.BossCaster);

        // 钳位后的工作副本：宿主传入的原始快照不做就地修改（避免把手改坏的 cfg 值写回配置对话框）。
        // 用 MemberwiseClone 而非逐字段重建：少写 32 行副本＝少一处「漏拷一个字段就静默回默认」的隐患。
        public SoulGrowthConfig Sanitized()
        {
            var c = (SoulGrowthConfig)MemberwiseClone();
            c.WeaponBasePoints = Bounded(c.WeaponBasePoints, SoulGrowthRules.DefaultWeaponBasePoints);
            c.BeastBasePoints = Bounded(c.BeastBasePoints, SoulGrowthRules.DefaultBeastBasePoints);
            c.BossBasePoints = Bounded(c.BossBasePoints, SoulGrowthRules.DefaultBossBasePoints);
            c.LargeBeastExtraPoints = Bounded(c.LargeBeastExtraPoints, SoulGrowthRules.DefaultLargeBeastExtraPoints);
            c.GrowthPerLevel = SoulGrowthRules.ClampGrowth(c.GrowthPerLevel);
            c.HpPerPoint = Bounded(c.HpPerPoint, SoulGrowthRules.DefaultHpPerPoint);
            c.StaminaPerPoint = Bounded(c.StaminaPerPoint, SoulGrowthRules.DefaultStaminaPerPoint);
            c.SpiritPerPoint = Bounded(c.SpiritPerPoint, SoulGrowthRules.DefaultSpiritPerPoint);
            c.ArmorPerPoint = Bounded(c.ArmorPerPoint, SoulGrowthRules.DefaultArmorPerPoint);
            c.DamagePerPoint = Bounded(c.DamagePerPoint, SoulGrowthRules.DefaultDamagePerPoint);
            c.BlockPerPoint = Bounded(c.BlockPerPoint, SoulGrowthRules.DefaultBlockPerPoint);
            c.StaminaRegenPerPoint = Bounded(c.StaminaRegenPerPoint, SoulGrowthRules.DefaultStaminaRegenPerPoint);
            c.SpiritRegenPerPoint = Bounded(c.SpiritRegenPerPoint, SoulGrowthRules.DefaultSpiritRegenPerPoint);
            c.HpRegenPerPoint = Bounded(c.HpRegenPerPoint, SoulGrowthRules.DefaultHpRegenPerPoint);
            c.ParryPerPoint = Bounded(c.ParryPerPoint, SoulGrowthRules.DefaultParryPerPoint);
            // 固定减伤同属「标量兑换率」族：钳 [0,1000]（定值通道，量级失控会把角色变成免疫；默认 2 的百倍余量足够调）
            c.DamageReductionPerPoint = Bounded(c.DamageReductionPerPoint, SoulGrowthRules.DefaultDamageReductionPerPoint);
            // 底座格挡系数不走上钳 1000：它乘在 m_blockPower 上，量级失控会把盾变成无敌，故单独钳 [1,3]。
            c.NoParryBlockMultiplier = SoulGrowthRules.ClampNoParryBlockMultiplier(c.NoParryBlockMultiplier);
            return c;
        }

        // 钳位口径（M8 点数池清尾波 N2）：NaN/Inf → 出厂默认；其余夹到 [0, MaxConfigMagnitude]。
        // 上钳不是限制 admin，而是给「手改 1e30 / 3.4e38」封顶：防点数池×兑换率乘出 Inf ⇒ 脏值进账本。
        private static float Bounded(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return Math.Clamp(value, 0f, SoulGrowthRules.MaxConfigMagnitude);
        }
    }

    /// <summary>单次计算产物：11 维实发值（10 账本维 + 弹反维）+ 池/模板/等级等诊断元信息 + 比例回退诊断串。</summary>
    public readonly struct SoulGrowthBonus
    {
        public SoulGrowthBonus(
            float maxHpFlat, float staminaMax, float spiritMaxFlat, float armorFlat, float damagePct,
            float blockValueFlat, float staminaRegenPct, float spiritRegenPct, float hpRegenPct,
            float parryBonus, float damageTakenFlat,
            float pool, SoulGrowthTemplate template, int level, string fallbackNote)
        {
            MaxHpFlat = maxHpFlat;
            StaminaMax = staminaMax;
            SpiritMaxFlat = spiritMaxFlat;
            ArmorFlat = armorFlat;
            DamagePct = damagePct;
            BlockValueFlat = blockValueFlat;
            StaminaRegenPct = staminaRegenPct;
            SpiritRegenPct = spiritRegenPct;
            HpRegenPct = hpRegenPct;
            ParryBonus = parryBonus;
            DamageTakenFlat = damageTakenFlat;
            Pool = pool;
            Template = template;
            Level = level;
            FallbackNote = fallbackNote ?? "";
        }

        public float MaxHpFlat { get; }
        public float StaminaMax { get; }
        public float SpiritMaxFlat { get; }
        public float ArmorFlat { get; }
        public float DamagePct { get; }
        public float BlockValueFlat { get; }
        public float StaminaRegenPct { get; }
        public float SpiritRegenPct { get; }
        public float HpRegenPct { get; }
        /// <summary>弹反倍率加值（加到底座 m_timedBlockBonus 上，单位 = 倍率）；无弹反底座恒 0。</summary>
        public float ParryBonus { get; }
        /// <summary>固定减伤点数（受击管道步骤 1 消费：先于抗性/护甲/格挡抵扣）。非甲类/非盾模板恒 0。</summary>
        public float DamageTakenFlat { get; }

        /// <summary>本次点数池总值（Lv100 器/兽 30、Boss 36）；诊断与锚点断言用。</summary>
        public float Pool { get; }
        public SoulGrowthTemplate Template { get; }
        public int Level { get; }

        /// <summary>比例串非法时的回退诊断（空串 = 全部合法）；宿主据此打一次告警日志。</summary>
        public string FallbackNote { get; }

        public float Value(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return MaxHpFlat;
                case SoulGrowthDim.StaminaMax: return StaminaMax;
                case SoulGrowthDim.SpiritMax: return SpiritMaxFlat;
                case SoulGrowthDim.Armor: return ArmorFlat;
                case SoulGrowthDim.DamagePct: return DamagePct;
                case SoulGrowthDim.BlockValue: return BlockValueFlat;
                case SoulGrowthDim.StaminaRegen: return StaminaRegenPct;
                case SoulGrowthDim.SpiritRegen: return SpiritRegenPct;
                case SoulGrowthDim.HpRegen: return HpRegenPct;
                case SoulGrowthDim.Parry: return ParryBonus;
                case SoulGrowthDim.DamageTakenFlat: return DamageTakenFlat;
                default: return 0f;
            }
        }
    }

    /// <summary>比例串解析结果：非法即整体回退默认（绝不半格生效），并带人类可读原因供宿主告警。</summary>
    public readonly struct SoulRatioParseResult
    {
        public SoulRatioParseResult(float[] ratios, bool usedFallback, string reason)
        {
            Ratios = ratios ?? Array.Empty<float>();
            UsedFallback = usedFallback;
            Reason = reason ?? "";
        }

        /// <summary>长度恒 = 模板维度数；UsedFallback=true 时内容 = 出厂默认比例。</summary>
        public float[] Ratios { get; }
        public bool UsedFallback { get; }
        public string Reason { get; }
    }

    /// <summary>
    /// 单维账本写入口径：宿主拿到它就能“无脑循环”——维度值由 SoulGrowthBonus.Value(dim) 取，
    /// Stat/源键/显示名全在 Core 定下（器/兽两套前缀由模板类别自动选）。
    /// </summary>
    public readonly struct SoulGrowthWriteSpec
    {
        public SoulGrowthWriteSpec(SoulGrowthDim dim, StatusStat stat, string sourceKey, string displayName)
        {
            Dim = dim;
            Stat = stat;
            SourceKey = sourceKey ?? "";
            DisplayName = displayName ?? "";
        }

        public SoulGrowthDim Dim { get; }
        public StatusStat Stat { get; }
        public string SourceKey { get; }
        public string DisplayName { get; }
    }

    public static class SoulGrowthRules
    {
        // 点池/兑换率的量级上钳（M8 点数池清尾波 N2）：基础点数与 11 个兑换率统一钳到 [0, 1000]。
        // 依据：最大池 1000×6（成长率顶 0.05、Lv100）= 6000 点 × 兑换率 1000 = 6e6，float 内有限无 Inf；
        // admin 自由度仍极大（默认值 10/12 的 100 倍），但再大就不可能静默溢出成 Inf/NaN 进账本。
        public const float MaxConfigMagnitude = 1000f;

        // 成长率钳位上限：0.05（Lv100 = 6 倍）是「再高就破坏等级收益曲线」的硬顶；
        // 下限 0 = 完全退化成固定基础池（单测用它验「成长率=0 ⇒ 各维 = 基础池×比例×兑换率」）。
        public const float MaxGrowthPerLevel = 0.05f;
        public const float DefaultGrowthPerLevel = 0.02f;

        // ---------- 出厂默认值（唯一字面量真源）----------
        // SoulGrowthConfig 的字段初值、Sanitized 的 NaN/Inf 兜底、cfg 绑定默认值全部从这些常量取，
        // 保证「池/兑换率」的数字只在本处出现一次；比例串的字面量真源是 DefaultRatiosFor。
        public const float DefaultWeaponBasePoints = 10f;
        public const float DefaultBeastBasePoints = 10f;
        public const float DefaultBossBasePoints = 12f;
        public const float DefaultLargeBeastExtraPoints = 2f;

        public const float DefaultHpPerPoint = 10f;
        // 格挡兑换率：8 → 40（2026-12-02 尘拍板）。m8-flatmitigation 起盾模板又改份额（弹反 2/12、无弹反 2/13）：
        // Lv100 弹反底座 = 池 30×2/12×40 = +200（cut ≈ 16.7%）、无弹反底座 = 30×2/13×40 = +184.6（cut ≈ 15.6%）；
        // 按 cut = v/(v+1000)（旧的兑换率 8 ⇒ +48 ⇒ 约 4.6%，体感偏弱，故上调）。
        public const float DefaultStaminaPerPoint = 6f;
        public const float DefaultSpiritPerPoint = 4f;
        public const float DefaultArmorPerPoint = 5f;
        public const float DefaultDamagePerPoint = 5f;
        public const float DefaultBlockPerPoint = 40f;
        public const float DefaultStaminaRegenPerPoint = 10f;
        public const float DefaultSpiritRegenPerPoint = 10f;
        public const float DefaultHpRegenPerPoint = 10f;
        /// <summary>弹反兑换率默认值：每 1 点换 0.05 弹反倍率（弹反底座 Lv100：池 30×3/12=7.5 点 ⇒ +0.375x）。</summary>
        public const float DefaultParryPerPoint = 0.05f;

        // ---------- 固定减伤维（m8-flatmitigation，2026-12-02 尘拍板）----------
        /// <summary>
        /// 固定减伤兑换率默认值：每 1 点换 **2 点减伤**（定值）。
        /// <para>锚点（甲类 5:3:1:1 / 弹反盾 5:2:2:3 / 无弹反盾 5:4:2:2，比例和分别为 10 / 12 / 13）：</para>
        /// <para>· 甲类（W11/W12 走 WeaponArmor、W13 走 WeaponArmorLegs，两者同 5:3:1:1 同减伤份额 3/10）Lv100 池 30 × 3/10 = 9 点 ⇒ **18**；Lv1 池 10.2 × 0.3 = 3.06 点 ⇒ **6.12**</para>
        /// <para>· 弹反盾 Lv100 30 × 2/12 = 5 点 ⇒ **10**；Lv1 10.2 × 1/6 = 1.7 点 ⇒ **3.4**</para>
        /// <para>· 无弹反盾 Lv100 30 × 4/13 = 9.2308 点 ⇒ **18.46**；Lv1 10.2 × 4/13 = 3.1385 点 ⇒ **6.28**</para>
        /// </summary>
        public const float DefaultDamageReductionPerPoint = 2f;

        // ---------- 盾底座（W18）单源（m8-shieldparry，2026-12-02 尘拍板）----------
        // 底座 = 觉醒时随机定死（SoulModels.ModelTier），不随等级变 ⇒ 弹反能力也终生固定。
        // 「无弹反底座」= 原版 m_timedBlockBonus ≤ 1 的四档：骨塔盾 / 铁塔盾 / 黑金属塔盾 / 蛇鳞盾，
        // 它们的 m_timedBlockBonus 恒 0（塔盾不弹反）；其余 10 档圆盾 1.5 / buckler 2.5 可弹反。
        // T3 自 2026-12-02 起由铁方盾换为骨塔盾 ShieldBoneTower（仍属无弹反底座）。
        // **口径：白名单聚合（fail-closed）** —— 只有名单内的 10 个 prefab 才算弹反底座；
        // 名单外 / 越界 / 未知一律 false（无弹反）。这样“底座表新增一档但忘了进名单”的结果是
        // 保守的“不会弹反”，而不是静默白送弹反倍率与弹反模板（旧版黑名单是 fail-open：新增档默认变弹反）。
        private static readonly string[] ParryShieldPrefabs =
        {
            "ShieldWood", "ShieldBanded", "ShieldBronzeBuckler", "ShieldIronBuckler",
            "ShieldSilver", "ShieldBlackmetal", "ShieldCarapace", "ShieldCarapaceBuckler",
            "ShieldFlametal", "ShieldGold"
        };

        /// <summary>无弹反底座的 m_blockPower 系数默认值（塔盾换来的高盾值）。</summary>
        public const float DefaultNoParryBlockMultiplier = 1.5f;
        public const float MinNoParryBlockMultiplier = 1f;
        public const float MaxNoParryBlockMultiplier = 3f;
        /// <summary>弹反底座的 m_blockPower 系数（恒 1.0，不读 cfg：弹反盾的强度已经用在弹反上了）。</summary>
        public const float ParryBaseBlockMultiplier = 1f;

        /// <summary>无弹反底座的移速惩罚（归一原版混杂 -20%/-10%/-5%）。</summary>
        public const float MoveModNoParryBase = -0.10f;
        /// <summary>弹反底座的移速惩罚（轻盾轻惩罚）。</summary>
        public const float MoveModParryBase = -0.05f;

        /// <summary>「底座未知」（调用方没传 tierIndex）——盾按无弹反老口径处理（保守：绝不凭空给弹反倍率）。</summary>
        public const int UnknownTierIndex = -1;

        /// <summary>模板总数（= 枚举项数，= [武魂成长] 节的比例键数）；Signature 与 cfg 数组长都从它派生。</summary>
        public const int TemplateCount = (int)SoulGrowthTemplate.WeaponArmorLegs + 1;

        /// <summary>维度总数（= 枚举项数，= [武魂成长] 节的兑换率键数）；宿主 cfg 数组长从它派生。
        /// <para>= 11（10 账本维 + 弹反维）。**新维只能追加到枚举末尾**，否则 CfgSgExchangeRate 按下标存的条目错位。</para></summary>
        public const int DimCount = (int)SoulGrowthDim.DamageTakenFlat + 1;

        // 移速例外：兽/Boss 附体恒 +10%，不进池、不随等级成长（器武魂无移速）。
        public const float BeastFormMoveSpeedPct = 10f;

        // 大型兽名单（B08 山岳巨魔 / B11 石魔哥伦 / B17 冰霜巨魔 / B27 灰巨人）：额外点数全加护甲。
        // 与 BeastFormRules.FormScale 的大体型判定共用同一份真源（那边直接转调本方法）。
        public static bool IsLargeBeast(string soulId)
        {
            string id = NormalizeId(soulId);
            return id == "B08" || id == "B11" || id == "B17" || id == "B27";
        }

        // 成长率钳位：NaN/Inf → 默认 0.02；越界一律夹到 [0, MaxGrowthPerLevel]
        public static float ClampGrowth(float growthPerLevel)
        {
            if (float.IsNaN(growthPerLevel) || float.IsInfinity(growthPerLevel)) return DefaultGrowthPerLevel;
            return Math.Clamp(growthPerLevel, 0f, MaxGrowthPerLevel);
        }

        public static bool IsWeaponTemplate(SoulGrowthTemplate template)
        {
            // 注意：WeaponShieldParry / WeaponArmorLegs 追加在枚举**末尾**（大于 BossCaster），不能用区间判，否则会被归成兽/Boss，
            // 直接拿错基础点数与兽侧账本前缀。
            return (template >= SoulGrowthTemplate.WeaponMelee && template <= SoulGrowthTemplate.WeaponSupport)
                || template == SoulGrowthTemplate.WeaponShieldParry
                || template == SoulGrowthTemplate.WeaponArmorLegs;
        }

        public static bool IsBossTemplate(SoulGrowthTemplate template)
        {
            // 同理必须有上界：否则末尾追加的 WeaponShieldParry 会被当成 Boss 模板（Boss 基础点数 12）。
            return template >= SoulGrowthTemplate.BossAgile && template <= SoulGrowthTemplate.BossCaster;
        }

        // ---------- 盾底座分类（W18 十四档，单源）----------

        /// <summary>
        /// 该底座（= SoulModels.EffectiveTier 的返回值）是否可弹反。
        /// <para>判据取**当前档位的 prefab 名**而不是写死下标：底座表的真实语义在 prefab 上，
        /// 下标只是表位置；tests 逐档锁 14 档 prefab 全表 + 分组布尔，两边漂移任一边立红。</para>
        /// <para>**fail-closed**：越界/未知/名单外一律当**无弹反底座**（宁可少给弹反，
        /// 绝不把塔盾静默变成弹反盾；底座表新增一档也不会白送弹反，必须人工进白名单）。</para>
        /// </summary>
        public static bool ShieldBaseIsParry(int tierIndex)
        {
            string[] tiers = SoulWeaponTiers.WeaponFor(ShieldSoulId);
            if (tiers == null || tierIndex < 0 || tierIndex >= tiers.Length) return false;
            string prefab = tiers[tierIndex];
            for (int i = 0; i < ParryShieldPrefabs.Length; i++)
            {
                if (string.Equals(ParryShieldPrefabs[i], prefab, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>盾模板分流（唯一入口）：弹反底座 ⇒ 5:2:2:3（带弹反维），无弹反底座 ⇒ 5:4:2:2（带减伤维）。</summary>
        public static SoulGrowthTemplate ShieldTemplateFor(int tierIndex)
        {
            return ShieldBaseIsParry(tierIndex)
                ? SoulGrowthTemplate.WeaponShieldParry
                : SoulGrowthTemplate.WeaponShield;
        }

        /// <summary>无弹反底座格挡系数钳位：NaN/Inf → 出厂默认；其余夹到 [1,3]。上钳=防手改 1e30 把盾变无敌。</summary>
        public static float ClampNoParryBlockMultiplier(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultNoParryBlockMultiplier;
            return Math.Clamp(raw, MinNoParryBlockMultiplier, MaxNoParryBlockMultiplier);
        }

        /// <summary>
        /// m_blockPower 的底座系数（真身 BlockPowerMultiplier 在它之后乘，顺序即“底座系数×真身因子”）。
        /// 无弹反底座 ×cfg（钳 [1,3]）、弹反底座 ×1.0。
        /// </summary>
        public static float ShieldBlockMultiplierFor(int tierIndex, float noParryMultiplier)
        {
            return ShieldBaseIsParry(tierIndex)
                ? ParryBaseBlockMultiplier
                : ClampNoParryBlockMultiplier(noParryMultiplier);
        }

        /// <summary>移速归一（覆盖原版混杂值）：无弹反底座 -10%、弹反底座 -5%（禁 cfg，手感常量单源）。</summary>
        public static float ShieldMoveModifierFor(int tierIndex)
        {
            return ShieldBaseIsParry(tierIndex) ? MoveModParryBase : MoveModNoParryBase;
        }

        /// <summary>盾弹反只属于 W18：底座表名（SoulWeaponTiers 的键）。</summary>
        public const string ShieldSoulId = "W18";

        // ---------- 维度 → 账本通道 ----------

        /// <summary>维度 → StatusStat（器/兽共用同一套通道；回复类一律乘率百分点）。</summary>
        public static StatusStat StatFor(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return StatusStat.MaxHpFlat;
                case SoulGrowthDim.StaminaMax: return StatusStat.StaminaMax;
                case SoulGrowthDim.SpiritMax: return StatusStat.SpiritMaxFlat;
                case SoulGrowthDim.Armor: return StatusStat.ArmorFlat;
                case SoulGrowthDim.DamagePct: return StatusStat.DamagePct;
                case SoulGrowthDim.BlockValue: return StatusStat.BlockValueFlat;
                // 体力回复用既有 StaminaRegen 乘率通道（工单 07 红线：严禁新建 StaminaRegenPct）
                case SoulGrowthDim.StaminaRegen: return StatusStat.StaminaRegen;
                case SoulGrowthDim.SpiritRegen: return StatusStat.SpiritRegenPct;
                case SoulGrowthDim.HpRegen: return StatusStat.HpRegenPct;
                // 弹反维：只为 switch 完备性而存在。本维**永不写账本**（见 IsLedgerDim / WriteSpecs 剔除），
                // 消费走武器字段 m_timedBlockBonus。切勿因此就把它当账本通道用：
                // StatusStat.Parry 在原版链上是充能窗口语义（CombatPipeline.HasActiveCharge）。
                case SoulGrowthDim.Parry: return StatusStat.Parry;
                // 固定减伤维（m8-flatmitigation）：**进账本**（与弹反维相反），由开武魂条目承载，
                // 消费点 = CombatPipeline.ApplyDefenseMitigationBeforeShield 步骤 1（先于抗性/护甲/格挡）。
                case SoulGrowthDim.DamageTakenFlat: return StatusStat.DamageTakenFlat;
                default: return StatusStat.DamagePct;
            }
        }

        /// <summary>
        /// 单维写入账本的唯一门禁（器/兽两侧宿主共用，禁止再内联 value<=0f 这类判据）。
        /// <para>必须用 `!(value > 0f)` 语义而不是 `value <= 0f`：NaN<=0 为 false，旧写法会把 NaN
        /// 当成「有加值」静默写进账本（N1 缺陷）；+Inf 同样不得入库。</para>
        /// </summary>
        public static bool ShouldWriteDimension(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            return value > 0f;
        }

        /// <summary>
        /// 该维度是否走账本通道。**弹反维恒 false**：它属于「武器字段通道不进账本」那一类
        /// （docs/魂技伤害公式.md:77），由宿主直接写 m_timedBlockBonus。
        /// <para>固定减伤维（DamageTakenFlat）**恒 true**：它就是要进账本、由受击管道步骤 1 消费的一维。
        /// 两个新维方向相反，因此门禁写成「只剔弹反」而不是白名单——新增维默认进账本（漏做会立即表现为
        /// 「账本无条目、减伤不生效」，比默认静默剔账更显性）。</para>
        /// <para>抽成函数的动机：让「不得入库」是 Core 的**行为**而不是宿主的自觉——WriteSpecs 过滤本谓词，
        /// ApplyBonusToLedger 又只走 WriteSpecs，所以哪怕 cfg 里把弹反比例调到 100，账本也不会多出一条招架充能。</para>
        /// </summary>
        public static bool IsLedgerDim(SoulGrowthDim dim)
        {
            return dim != SoulGrowthDim.Parry;
        }

        /// <summary>
        /// 点数池加值写账本的**唯一入口**（器/兽两侧宿主各调一次，宿主自己不再逐维写 StatusRequest）。
        /// <para>抽出动机（M8 点数池护栏波 m8-vitalguard）：「0 / NaN / ±Inf 不入库」（变异 D 靶子）与
        /// 「器侧条目必须永久 Duration = PositiveInfinity」（变异 C 靶子）原先只靠宿主源码文本锁守护，
        /// 行为测试是在测试里**复刻**那段循环——复刻体会跟着测试一起改，锁不住生产代码。现在生产路径
        /// 与行为测试共用本函数，变异直接打在行为断言上。</para>
        /// <para>口径（全部沿用既有真源，零数值变化）：</para>
        /// <para>· 逐维取 <see cref="SoulGrowthBonus.Value"/>，门禁 = <see cref="ShouldWriteDimension"/>（0/NaN/±Inf/负一律不写）；</para>
        /// <para>· 维度集合 = <see cref="WriteSpecs"/>（StatusStat / 源键 / 显示名全在 Core 定下）；</para>
        /// <para>· <c>sourcePrefix</c> 只能是两套形态前缀之一（器 = ArchetypeRules.WeaponSourcePrefix，
        ///   兽/Boss = BeastFormRules.SourcePrefix），且每条 spec.SourceKey 必须落在该前缀内：前缀/模板
        ///   串档（如器模板配兽前缀）会让宿主「按前缀整体撤销」漏掉这些条目（切魂/退世界后残留），
        ///   属**配置错误**，整次拒绝写入并返回 -1，绝不静默少写；</para>
        /// <para>· 器侧条目恒永久：duration 必须是 <see cref="float.PositiveInfinity"/>，否则整次拒绝
        ///   （返回 -1）——「helper 不接受器侧有限时长」钉成 Core 行为，不再只靠宿主文本锁；
        ///   兽侧传附体**剩余时长**（BeastFormRules.RemainingDuration 的产物，永久附体即 +∞）。</para>
        /// <para>本函数不清场（RemoveBySourcePrefix 留在宿主，且必须发生在调用之前：先清后写是顺序红线）。</para>
        /// <para>移速不在此处：兽/Boss 附体恒 +10%、不进池不成长，留在宿主自行写入。</para>
        /// <para>零 Unity / BepInEx 依赖（StatusLedger 本在 Core），可离线单测直接喂给生产 helper。</para>
        /// </summary>
        /// <returns>实际写入条数；0 = 全部维度被门禁跳过；-1 = 前缀/时长/模板口径不符（拒绝写入）。</returns>
        public static int ApplyBonusToLedger(StatusLedger ledger, SoulGrowthBonus bonus,
            string sourcePrefix, float duration, string sourceLabel, float now)
        {
            if (ledger == null) return 0;
            string prefix = sourcePrefix ?? "";
            // 形态前缀白名单：本 helper 只管点数池加值（器/兽两套）；其它前缀（真身/爪击/被动）串进来
            // 一律拒绝——否则「按前缀整体撤销」的配套关系被绕过，条目会在退形态后残留。
            bool weaponSide = prefix == ArchetypeRules.WeaponSourcePrefix;
            bool beastSide = prefix == BeastFormRules.SourcePrefix;
            if (!weaponSide && !beastSide) return -1;
            // 器侧条目恒永久（变异 C 的行为靶子）：有限时长（如 60f）一律整次拒绝，不写半条。
            if (weaponSide && !float.IsPositiveInfinity(duration)) return -1;
            IReadOnlyList<SoulGrowthWriteSpec> specs = WriteSpecs(bonus.Template);

            // 先做整次校验再写：半清半写会让账本处于「条目不全」的中间态，比整次不写更难排查。
            for (int i = 0; i < specs.Count; i++)
            {
                string key = specs[i].SourceKey;
                if (string.IsNullOrEmpty(key) || !key.StartsWith(prefix, StringComparison.Ordinal)) return -1;
            }

            int written = 0;
            for (int i = 0; i < specs.Count; i++)
            {
                SoulGrowthWriteSpec spec = specs[i];
                float value = bonus.Value(spec.Dim);
                if (!ShouldWriteDimension(value)) continue;
                ledger.Apply(new StatusRequest
                {
                    SourceKey = spec.SourceKey,
                    DisplayName = spec.DisplayName,
                    SourceLabel = sourceLabel,
                    Stat = spec.Stat,
                    Value = value,
                    Duration = duration
                }, now);
                written++;
            }
            return written;
        }

        /// <summary>
        /// 该模板要写入账本的逐维口径（顺序 = DimsFor 顺序，便于与比例串对照排查）。
        /// 只列本模板真正用到的维度，不是把 11 维全上；且弹反维（Parry）经 IsLedgerDim 显式剔除，不进账本：
        /// 器武魂 = 体力上限 / 魂力上限 / 生命 / 护甲 / 格挡 **加三条回复维**（体力回复 / 魂力回复 / 生命回复）+ 体力上限；
        /// 兽与 Boss = 伤害 / 生命 / 护甲 / 体力上限 / 魂力上限 / 格挡 **加三条回复维**（体力回复 / 魂力回复 / 生命回复）。
        /// 具体每模板用到哪几维，看 DimsFor（唯一真源）。
        /// </summary>
        public static IReadOnlyList<SoulGrowthWriteSpec> WriteSpecs(SoulGrowthTemplate template)
        {
            SoulGrowthDim[] dims = DimsFor(template);
            bool weapon = IsWeaponTemplate(template);
            var list = new List<SoulGrowthWriteSpec>(dims.Length);
            for (int i = 0; i < dims.Length; i++)
            {
                SoulGrowthDim dim = dims[i];
                // 弹反维走武器字段通道（m_timedBlockBonus），不进账本——见 IsLedgerDim 的说明。
                if (!IsLedgerDim(dim)) continue;
                string key = weapon ? ArchetypeRules.WeaponSourceKeyFor(dim) : BeastFormRules.SourceKeyFor(dim);
                string name = weapon ? ArchetypeRules.WeaponDisplayNameFor(dim) : BeastFormRules.BeastDisplayNameFor(dim);
                list.Add(new SoulGrowthWriteSpec(dim, StatFor(dim), key, name));
            }
            return list;
        }

        // ---------- 模板归属（profile 列为分配真源，ID 兜底，B05/B20 显式微调最优先）----------

        /// <summary>从 wuhun.csv 的 profile 列取模板；CSV 未加载/缺失时回落 ID 表。</summary>
        public static SoulGrowthTemplate TemplateFor(string soulId, string category)
        {
            // 与仓内其余三处 Core 调 WuhunData.ById（BeastFormRules.TintFor / SoulModels / AwakenRerollRules）同口径：
            // ById 内部 EnsureLoaded 自包含，不包 try/catch（Core 不得堆吞异常的口子）。
            WuhunDef def = WuhunData.ById(NormalizeId(soulId));
            string profile = def != null ? def.Profile : "";
            return TemplateFor(soulId, category, profile);
        }

        public static SoulGrowthTemplate TemplateFor(string soulId, string category, string profile)
        {
            string id = NormalizeId(soulId);

            // 1) 显式微调最优先（B05 霜龙=法伤AOE / B20 壁虱后=坦克，两者都不走 profile 通用映射）
            if (id == "B05") return SoulGrowthTemplate.BeastFrostDragon;
            if (id == "B20") return SoulGrowthTemplate.BeastGjall;

            // 2) 器武魂按 ID（器武魂 CSV profile 列必须留空，见 FourCsvValidator）
            switch (id)
            {
                case "W01": case "W02": case "W03": case "W04": case "W05": case "W06":
                case "W19": case "W20": case "W21":
                    return SoulGrowthTemplate.WeaponMelee;
                case "W07": case "W08": return SoulGrowthTemplate.WeaponBow;
                case "W10": return SoulGrowthTemplate.WeaponStaff;
                // W13 裤腿专用模板（生命维→体力维）；W11 头盔 / W12 胸甲仍走 WeaponArmor（5:3:1:1 生命版）
                case "W11": case "W12": return SoulGrowthTemplate.WeaponArmor;
                case "W13": return SoulGrowthTemplate.WeaponArmorLegs;
                case "W18": return SoulGrowthTemplate.WeaponShield;
                case "W15": case "W16": case "W17": case "W22": return SoulGrowthTemplate.WeaponSupport;
            }

            bool bossLike = IsBossLike(id, category);

            // 3) profile → 模板（Boss 前缀优先，剩余归兽）
            string p = (profile ?? "").Trim();
            switch (p)
            {
                case "Boss敏攻":
                case "Boss敏攻穿刺":
                    return SoulGrowthTemplate.BossAgile;
                case "Boss坦克":
                    return SoulGrowthTemplate.BossTank;
                case "Boss飞行":
                    return SoulGrowthTemplate.BossFlyer;
                case "Boss法伤":
                    return SoulGrowthTemplate.BossCaster;
            }

            if (bossLike)
            {
                // Boss 的 profile 缺失/异常：按 ID 兜底（与上表同口径）
                switch (id)
                {
                    case "S01": case "S06": return SoulGrowthTemplate.BossAgile;
                    case "S04": return SoulGrowthTemplate.BossFlyer;
                    case "S05": case "S07": return SoulGrowthTemplate.BossCaster;
                    case "S02": case "S03": case "S08": return SoulGrowthTemplate.BossTank;
                    default: return SoulGrowthTemplate.BossAgile;
                }
            }

            switch (p)
            {
                case "敏攻":
                case "敏攻冲锋":
                case "敏攻穿刺":
                case "火冲锋":
                    return SoulGrowthTemplate.BeastAgile;
                case "坦克":
                    return SoulGrowthTemplate.BeastTank;
                case "法伤":
                case "法伤AOE":   // 法伤AOE 正常只出现在 B05（已被上面显式微调拦住），这里只作未知魂兜底
                    return SoulGrowthTemplate.BeastCaster;
                case "毒虫":
                    return SoulGrowthTemplate.BeastVenom;
                case "特殊飞行":
                    return SoulGrowthTemplate.BeastFlyer;
                case "特殊机动":
                    return SoulGrowthTemplate.BeastMobile;
            }

            // 4) profile 缺失/未知：按 ID 兜底（36 兽/Boss 全部在表内；未登记 ID 再按 category 兜底）
            switch (id)
            {
                case "B01": case "B03": case "B10": case "B12": case "B16": case "B18": case "B19":
                    return SoulGrowthTemplate.BeastAgile;
                case "B02": case "B07": case "B24": case "B25": case "B28":
                case "B08": case "B11": case "B17": case "B27":   // 大型兽：同坦克模板 + 额外甲
                    return SoulGrowthTemplate.BeastTank;
                case "B09": case "B14": case "B22":
                    return SoulGrowthTemplate.BeastCaster;
                case "B06": case "B15": case "B21": case "B23":
                    return SoulGrowthTemplate.BeastVenom;
                case "B13": case "B26":
                    return SoulGrowthTemplate.BeastFlyer;
                case "B04":
                    return SoulGrowthTemplate.BeastMobile;
            }

            return bossLike
                ? SoulGrowthTemplate.BossAgile
                : (IsWeaponCategory(id, category) ? SoulGrowthTemplate.WeaponMelee : SoulGrowthTemplate.BeastAgile);
        }

        /// <summary>模板的维度顺序（与比例串逐格对齐，顺序即契约）。</summary>
        public static SoulGrowthDim[] DimsFor(SoulGrowthTemplate template)
        {
            switch (template)
            {
                case SoulGrowthTemplate.WeaponMelee:
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.StaminaRegen };
                case SoulGrowthTemplate.WeaponBow:
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.SpiritMax, SoulGrowthDim.SpiritRegen };
                case SoulGrowthTemplate.WeaponStaff:
                    return new[] { SoulGrowthDim.SpiritMax, SoulGrowthDim.SpiritRegen };
                case SoulGrowthTemplate.WeaponArmor:
                    // m8-flatmitigation：本波新增「固定减伤」维（位置 2，与 cfg 串 "5:3:1:1" 逐格对齐）
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen };
                case SoulGrowthTemplate.WeaponArmorLegs:
                    // W13 裤腿：与 WeaponArmor 同位序同比例，仅首维 Hp → StaminaMax（体力:固定减伤:护甲:生命回复 = 5:3:1:1）
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen };
                case SoulGrowthTemplate.WeaponShield:
                    // m8-flatmitigation：无弹反底座（"5:4:2:2"）：生命:减伤:护甲:格挡
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.BlockValue };
                case SoulGrowthTemplate.WeaponShieldParry:
                    // 弹反底座（"5:2:2:3"）：生命:减伤:格挡:弹反——甲维已弃（旧串里的 0 档一并下线，不再占位）。
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.BlockValue, SoulGrowthDim.Parry };
                case SoulGrowthTemplate.WeaponSupport:
                    return new[] { SoulGrowthDim.SpiritMax, SoulGrowthDim.SpiritRegen, SoulGrowthDim.StaminaMax };

                case SoulGrowthTemplate.BeastAgile:
                    return new[] { SoulGrowthDim.DamagePct, SoulGrowthDim.StaminaMax, SoulGrowthDim.StaminaRegen, SoulGrowthDim.Hp };
                case SoulGrowthTemplate.BeastTank:
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.Armor, SoulGrowthDim.DamagePct, SoulGrowthDim.StaminaMax };
                case SoulGrowthTemplate.BeastCaster:
                    return new[] { SoulGrowthDim.SpiritMax, SoulGrowthDim.SpiritRegen, SoulGrowthDim.DamagePct, SoulGrowthDim.Hp };
                case SoulGrowthTemplate.BeastVenom:
                    return new[] { SoulGrowthDim.DamagePct, SoulGrowthDim.Hp, SoulGrowthDim.Armor, SoulGrowthDim.SpiritMax };
                case SoulGrowthTemplate.BeastFlyer:
                    // 飞行：体力:伤害:生命:体力回复 4:3:2:1
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.DamagePct, SoulGrowthDim.Hp, SoulGrowthDim.StaminaRegen };
                case SoulGrowthTemplate.BeastMobile:
                    // 机动：体力:生命:伤害:体力回复 4:3:2:1（与飞行不同序：机动重生命、飞行重伤害）
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.Hp, SoulGrowthDim.DamagePct, SoulGrowthDim.StaminaRegen };
                case SoulGrowthTemplate.BeastFrostDragon:
                    return new[] { SoulGrowthDim.SpiritMax, SoulGrowthDim.StaminaMax, SoulGrowthDim.DamagePct, SoulGrowthDim.Hp };
                case SoulGrowthTemplate.BeastGjall:
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.Armor, SoulGrowthDim.DamagePct, SoulGrowthDim.SpiritMax };

                case SoulGrowthTemplate.BossAgile:
                    return new[] { SoulGrowthDim.DamagePct, SoulGrowthDim.StaminaMax, SoulGrowthDim.StaminaRegen, SoulGrowthDim.Hp };
                case SoulGrowthTemplate.BossTank:
                    return new[] { SoulGrowthDim.Hp, SoulGrowthDim.Armor, SoulGrowthDim.DamagePct, SoulGrowthDim.StaminaMax };
                case SoulGrowthTemplate.BossFlyer:
                    return new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.DamagePct, SoulGrowthDim.Hp, SoulGrowthDim.StaminaRegen };
                case SoulGrowthTemplate.BossCaster:
                    return new[] { SoulGrowthDim.SpiritMax, SoulGrowthDim.SpiritRegen, SoulGrowthDim.DamagePct, SoulGrowthDim.Hp };
                default:
                    return Array.Empty<SoulGrowthDim>();
            }
        }

        /// <summary>出厂默认比例串（= 施工简报第三节定稿表；也是非法 cfg 的回落值）。</summary>
        public static string DefaultRatiosFor(SoulGrowthTemplate template)
        {
            switch (template)
            {
                case SoulGrowthTemplate.WeaponMelee: return "7:3";
                case SoulGrowthTemplate.WeaponBow: return "9:9:2";
                case SoulGrowthTemplate.WeaponStaff: return "7:3";
                case SoulGrowthTemplate.WeaponArmor: return "5:3:1:1";
                case SoulGrowthTemplate.WeaponArmorLegs: return "5:3:1:1";
                // m8-flatmitigation：盾两套模板都新增固定减伤维（弹反盾的甲维已弃，改由减伤维占位）
                case SoulGrowthTemplate.WeaponShield: return "5:4:2:2";
                case SoulGrowthTemplate.WeaponShieldParry: return "5:2:2:3";
                case SoulGrowthTemplate.WeaponSupport: return "5:3:2";

                case SoulGrowthTemplate.BeastAgile: return "3:3:2:2";
                case SoulGrowthTemplate.BeastTank: return "5:3:1:1";
                case SoulGrowthTemplate.BeastCaster: return "4:2:3:1";
                case SoulGrowthTemplate.BeastVenom: return "3:3:2:2";
                case SoulGrowthTemplate.BeastFlyer: return "4:3:2:1";
                case SoulGrowthTemplate.BeastMobile: return "4:3:2:1";
                case SoulGrowthTemplate.BeastFrostDragon: return "3:3:3:1";
                case SoulGrowthTemplate.BeastGjall: return "3:2:2:3";

                case SoulGrowthTemplate.BossAgile: return "4:4:2:2";
                case SoulGrowthTemplate.BossTank: return "6:4:1:1";
                case SoulGrowthTemplate.BossFlyer: return "5:4:2:1";
                case SoulGrowthTemplate.BossCaster: return "5:3:3:1";
                default: return "";
            }
        }

        /// <summary>cfg 键名（[武魂成长] 节内的中文键；配置说明.md 与本表必须一一对应）。</summary>
        public static string CfgKeyFor(SoulGrowthTemplate template)
        {
            switch (template)
            {
                case SoulGrowthTemplate.WeaponMelee: return "比例·近战";
                case SoulGrowthTemplate.WeaponBow: return "比例·弓弩";
                case SoulGrowthTemplate.WeaponStaff: return "比例·法杖";
                case SoulGrowthTemplate.WeaponArmor: return "比例·甲";
                case SoulGrowthTemplate.WeaponArmorLegs: return "比例·甲·裤腿";
                case SoulGrowthTemplate.WeaponShield: return "比例·盾";
                case SoulGrowthTemplate.WeaponShieldParry: return "比例·盾·弹反";
                case SoulGrowthTemplate.WeaponSupport: return "比例·辅助";

                case SoulGrowthTemplate.BeastAgile: return "比例·兽敏攻";
                case SoulGrowthTemplate.BeastTank: return "比例·兽坦克";
                case SoulGrowthTemplate.BeastCaster: return "比例·兽法伤";
                case SoulGrowthTemplate.BeastVenom: return "比例·兽毒虫";
                case SoulGrowthTemplate.BeastFlyer: return "比例·兽飞行";
                case SoulGrowthTemplate.BeastMobile: return "比例·兽机动";
                case SoulGrowthTemplate.BeastFrostDragon: return "比例·B05霜龙";
                case SoulGrowthTemplate.BeastGjall: return "比例·B20壁虱后";

                case SoulGrowthTemplate.BossAgile: return "比例·Boss敏攻";
                case SoulGrowthTemplate.BossTank: return "比例·Boss坦克";
                case SoulGrowthTemplate.BossFlyer: return "比例·Boss飞行";
                case SoulGrowthTemplate.BossCaster: return "比例·Boss法伤";
                default: return "";
            }
        }

        /// <summary>模板 → cfg 里的比例串（未知模板回落出厂默认）。</summary>
        public static string RatiosFromConfig(SoulGrowthConfig config, SoulGrowthTemplate template)
        {
            SoulGrowthConfig c = config ?? new SoulGrowthConfig();
            switch (template)
            {
                case SoulGrowthTemplate.WeaponMelee: return c.RatioWeaponMelee;
                case SoulGrowthTemplate.WeaponBow: return c.RatioWeaponBow;
                case SoulGrowthTemplate.WeaponStaff: return c.RatioWeaponStaff;
                case SoulGrowthTemplate.WeaponArmor: return c.RatioWeaponArmor;
                case SoulGrowthTemplate.WeaponArmorLegs: return c.RatioWeaponArmorLegs;
                case SoulGrowthTemplate.WeaponShield: return c.RatioWeaponShield;
                case SoulGrowthTemplate.WeaponShieldParry: return c.RatioWeaponShieldParry;
                case SoulGrowthTemplate.WeaponSupport: return c.RatioWeaponSupport;

                case SoulGrowthTemplate.BeastAgile: return c.RatioBeastAgile;
                case SoulGrowthTemplate.BeastTank: return c.RatioBeastTank;
                case SoulGrowthTemplate.BeastCaster: return c.RatioBeastCaster;
                case SoulGrowthTemplate.BeastVenom: return c.RatioBeastVenom;
                case SoulGrowthTemplate.BeastFlyer: return c.RatioBeastFlyer;
                case SoulGrowthTemplate.BeastMobile: return c.RatioBeastMobile;
                case SoulGrowthTemplate.BeastFrostDragon: return c.RatioBeastFrostDragon;
                case SoulGrowthTemplate.BeastGjall: return c.RatioBeastGjall;

                case SoulGrowthTemplate.BossAgile: return c.RatioBossAgile;
                case SoulGrowthTemplate.BossTank: return c.RatioBossTank;
                case SoulGrowthTemplate.BossFlyer: return c.RatioBossFlyer;
                case SoulGrowthTemplate.BossCaster: return c.RatioBossCaster;
                default: return "";
            }
        }

        // ---------- 比例解析 ----------

        /// <summary>
        /// 解析 "7:3" 形式的比例串：分隔符接受半角/全角冒号与逗号；值域要求「个数对得上 + 全部 ≥0 + 至少一项 >0」。
        /// 任一不满足即**整串**回退出厂默认（绝不半格生效——半格会让归一化分母错而静默改强度），并带原因。
        /// </summary>
        public static SoulRatioParseResult ParseRatios(string raw, SoulGrowthTemplate template)
        {
            SoulGrowthDim[] dims = DimsFor(template);
            if (dims.Length == 0)
            {
                // 真未知模板：无维度可言，返回空比例（避免除零），不算回退（无默认可退）
                return new SoulRatioParseResult(Array.Empty<float>(), false, "");
            }

            string fallbackRaw = DefaultRatiosFor(template);
            float[] fallback = ParseStrict(fallbackRaw, dims.Length, out _);
            if (fallback == null)
            {
                // 出厂默认表自身坏了（开发者改坏 DefaultRatiosFor）：必须显式报错，不能静默返回全 0——
                // 全 0 会让所有维度静默变成 0 加值（玩家看到「开武魂没加值」但日志一片安静）。
                return new SoulRatioParseResult(Array.Empty<float>(), true,
                    "出厂默认比例串损坏（模板 " + template + "，维数需 " + dims.Length + "，实际 '" + fallbackRaw + "'）");
            }

            string normalized = NormalizeSeparators(raw);
            if (string.IsNullOrEmpty(normalized))
            {
                return new SoulRatioParseResult(fallback, true, "空比例串（模板 " + template + "），已回退默认 " + fallbackRaw);
            }

            string[] parts = normalized.Split(':');
            if (parts.Length != dims.Length)
            {
                return new SoulRatioParseResult(fallback, true,
                    "比例维数不符（模板 " + template + " 需 " + dims.Length + " 项，实测 '" + raw + "'），已回退默认 " + fallbackRaw);
            }

            var ratios = new float[parts.Length];
            float sum = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                float v;
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                    || float.IsNaN(v) || float.IsInfinity(v))
                {
                    return new SoulRatioParseResult(fallback, true,
                        "比例含非数字项（模板 " + template + " 第 " + (i + 1) + " 项 '" + parts[i].Trim() + "'），已回退默认 " + fallbackRaw);
                }
                if (v < 0f)
                {
                    return new SoulRatioParseResult(fallback, true,
                        "比例含负值（模板 " + template + " 第 " + (i + 1) + " 项 " + v.ToString("0.###", CultureInfo.InvariantCulture) + "），已回退默认 " + fallbackRaw);
                }
                ratios[i] = v;
                sum += v;
            }

            if (float.IsInfinity(sum) || float.IsNaN(sum))
            {
                // 单项各自有限但总和溢出（如 "3.4e38:3.4e38" ⇒ 6.8e38 = +Inf）：
                // 不能落到下面 sum<=0 分支（Inf 不小于 0 ⇒ 会带着非有限总和去归一化，输出全 NaN 静默入库）。
                // 照 M3 不变量「禁静默失败」：整串回退出厂默认并带原因。
                return new SoulRatioParseResult(fallback, true,
                    "比例总和溢出（模板 " + template + " 实测 '" + raw + "' 总和非有限），已回退默认 " + fallbackRaw);
            }

            if (sum <= 0f)
            {
                return new SoulRatioParseResult(fallback, true, "比例总和为 0（模板 " + template + "），已回退默认 " + fallbackRaw);
            }

            return new SoulRatioParseResult(ratios, false, "");
        }

        // ---------- 计算 ----------

        /// <summary>点数池 = 基础点数 × (1 + 成长率 × max(0, 等级))；等级负值按 0，成长率钳 [0, 0.05]。</summary>
        public static float PoolFor(SoulGrowthTemplate template, int level, SoulGrowthConfig config)
        {
            SoulGrowthConfig c = (config ?? new SoulGrowthConfig()).Sanitized();
            float basePoints = IsWeaponTemplate(template)
                ? c.WeaponBasePoints
                : (IsBossTemplate(template) ? c.BossBasePoints : c.BeastBasePoints);
            return basePoints * (1f + c.GrowthPerLevel * Math.Max(0, level));
        }

        /// <summary>大型兽额外点数池（同样随等级成长；全部加护甲）。非大型兽模板恒 0。</summary>
        public static float LargeBeastExtraPoolFor(SoulGrowthTemplate template, int level, SoulGrowthConfig config)
        {
            if (template != SoulGrowthTemplate.BeastTank) return 0f;
            SoulGrowthConfig c = (config ?? new SoulGrowthConfig()).Sanitized();
            if (c.LargeBeastExtraPoints <= 0f) return 0f;
            return c.LargeBeastExtraPoints * (1f + c.GrowthPerLevel * Math.Max(0, level));
        }

        /// <summary>移速（不进池、不成长）：兽/Boss 附体恒 10%，器武魂 0。</summary>
        public static float MoveSpeedPctFor(SoulGrowthTemplate template)
        {
            return IsWeaponTemplate(template) ? 0f : BeastFormMoveSpeedPct;
        }

        /// <summary>按魂 ID 计算（含大型兽额外甲）。宿主唯一入口。</summary>
        public static SoulGrowthBonus Compute(string soulId, string category, int level, SoulGrowthConfig config)
        {
            return Compute(soulId, category, level, UnknownTierIndex, config);
        }

        /// <summary>
        /// 按魂 ID + **当前底座**计算。盾（W18）的模板随底座分流（弹反底座 5:2:2:3 / 无弹反底座 5:4:2:2），
        /// 其余魂的底座不影响模板（beast/boss 传什么都不变）。
        /// <para>tierIndex 必须传 SoulModels.EffectiveTier(soul)；传 UnknownTierIndex 会落到无弹反老口径
        /// （保守：不知道底座就不给弹反），所以宿主漏传不会凭空造出弹反加成，只会少给。</para>
        /// </summary>
        public static SoulGrowthBonus Compute(string soulId, string category, int level, int tierIndex, SoulGrowthConfig config)
        {
            SoulGrowthTemplate template = TemplateFor(soulId, category);
            if (template == SoulGrowthTemplate.WeaponShield) template = ShieldTemplateFor(tierIndex);
            return ComputeCore(template, level, config, IsLargeBeast(soulId) && template == SoulGrowthTemplate.BeastTank);
        }

        /// <summary>按模板计算（无大型兽额外甲；比例/兑换率单测走这里）。</summary>
        public static SoulGrowthBonus ComputeForTemplate(SoulGrowthTemplate template, int level, SoulGrowthConfig config)
        {
            return ComputeCore(template, level, config, false);
        }

        private static SoulGrowthBonus ComputeCore(SoulGrowthTemplate template, int level, SoulGrowthConfig config, bool largeBeastExtra)
        {
            SoulGrowthConfig c = (config ?? new SoulGrowthConfig()).Sanitized();
            int lv = Math.Max(0, level);
            float pool = PoolFor(template, lv, c);
            SoulGrowthDim[] dims = DimsFor(template);
            if (dims.Length == 0) return new SoulGrowthBonus(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, pool, template, lv, "");

            SoulRatioParseResult parsed = ParseRatios(RatiosFromConfig(c, template), template);
            float[] ratios = parsed.Ratios;
            float sum = 0f;
            for (int i = 0; i < ratios.Length; i++) sum += ratios[i];
            if (sum <= 0f) return new SoulGrowthBonus(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, pool, template, lv, parsed.Reason);

            float hp = 0f, stamina = 0f, spirit = 0f, armor = 0f, damage = 0f, block = 0f, stamRegen = 0f, spiritRegen = 0f, hpRegen = 0f, parry = 0f, flat = 0f;
            for (int i = 0; i < dims.Length; i++)
            {
                float points = pool * ratios[i] / sum;   // 归一化：比例总和不必是 10
                switch (dims[i])
                {
                    case SoulGrowthDim.Hp: hp = points * c.HpPerPoint; break;
                    case SoulGrowthDim.StaminaMax: stamina = points * c.StaminaPerPoint; break;
                    case SoulGrowthDim.SpiritMax: spirit = points * c.SpiritPerPoint; break;
                    case SoulGrowthDim.Armor: armor = points * c.ArmorPerPoint; break;
                    case SoulGrowthDim.DamagePct: damage = points * c.DamagePerPoint; break;
                    case SoulGrowthDim.BlockValue: block = points * c.BlockPerPoint; break;
                    case SoulGrowthDim.StaminaRegen: stamRegen = points * c.StaminaRegenPerPoint; break;
                    case SoulGrowthDim.SpiritRegen: spiritRegen = points * c.SpiritRegenPerPoint; break;
                    case SoulGrowthDim.HpRegen: hpRegen = points * c.HpRegenPerPoint; break;
                    case SoulGrowthDim.Parry: parry = points * c.ParryPerPoint; break;
                    // 固定减伤：定值点数（每点 2 点伤害），进账本、由受击管道步骤 1 消费
                    case SoulGrowthDim.DamageTakenFlat: flat = points * c.DamageReductionPerPoint; break;
                }
            }

            if (largeBeastExtra)
            {
                // 大型兽：额外点数池（随同级成长）全部叠加在护甲维度上（模板分配之上）
                armor += LargeBeastExtraPoolFor(template, lv, c) * c.ArmorPerPoint;
            }

            return new SoulGrowthBonus(hp, stamina, spirit, armor, damage, block, stamRegen, spiritRegen, hpRegen,
                parry, flat, pool, template, lv, parsed.Reason);
        }

        // ---------- 重算守卫（reconciler）----------

        /// <summary>
        /// cfg 快照签名：全 37 个 [武魂成长] 键值拼串（5 池 + 11 兑换率 + 20 比例 + 1 盾底座格挡系数）。
        /// reconciler 用它判断「房主改过配置 ⇒ 下次重算用新值」。
        /// 比例串按原串参与（手改坏值也会变 ⇒ 重算一次并回退默认，不会静默沿用旧值）。
        /// </summary>
        public static string Signature(SoulGrowthConfig config)
        {
            SoulGrowthConfig c = (config ?? new SoulGrowthConfig()).Sanitized();
            var sb = new StringBuilder(320);
            sb.Append(F(c.WeaponBasePoints)).Append('|');
            sb.Append(F(c.BeastBasePoints)).Append('|');
            sb.Append(F(c.BossBasePoints)).Append('|');
            sb.Append(F(c.LargeBeastExtraPoints)).Append('|');
            sb.Append(F(c.GrowthPerLevel)).Append('|');
            sb.Append(F(c.HpPerPoint)).Append('|');
            sb.Append(F(c.StaminaPerPoint)).Append('|');
            sb.Append(F(c.SpiritPerPoint)).Append('|');
            sb.Append(F(c.ArmorPerPoint)).Append('|');
            sb.Append(F(c.DamagePerPoint)).Append('|');
            sb.Append(F(c.BlockPerPoint)).Append('|');
            sb.Append(F(c.StaminaRegenPerPoint)).Append('|');
            sb.Append(F(c.SpiritRegenPerPoint)).Append('|');
            sb.Append(F(c.HpRegenPerPoint)).Append('|');
            sb.Append(F(c.ParryPerPoint)).Append('|');
            sb.Append(F(c.DamageReductionPerPoint)).Append('|');
            sb.Append(F(c.NoParryBlockMultiplier)).Append('|');
            for (int i = 0; i < TemplateCount; i++)
            {
                sb.Append((RatiosFromConfig(c, (SoulGrowthTemplate)i) ?? "").Trim()).Append('|');
            }
            return sb.ToString();
        }

        /// <summary>
        /// reconciler 判据：等级 / 已吸环数 / **底座** / cfg 快照任一变化才重算（都未变 ⇒ 零动作，防每 60 帧无谓清写账本）。
        /// hasLast=false（首次）恒重算。环数不进池公式，但爪击伤害按环数算（爪快照债），故一并纳入守卫。
        /// <para>底座（ModelTier）为什么必须进守卫：塔盾 ↔ 圆盾互换时等级与环数都可以没变，但模板
        /// （5:2:2:3 vs 5:4:2:2）、格挡系数、移速、弹反倍率全要跟着换；不纳入会一直用旧底座的加值与武器字段。</para>
        /// </summary>
        public static bool ShouldRecompute(bool hasLast, int lastLevel, int lastRings, int lastTier, string lastSignature,
            int level, int rings, int tier, string signature)
        {
            if (!hasLast) return true;
            if (level != lastLevel) return true;
            if (rings != lastRings) return true;
            if (tier != lastTier) return true;
            return !string.Equals(lastSignature ?? "", signature ?? "", StringComparison.Ordinal);
        }

        private static string F(float v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static float[] ParseStrict(string raw, int count, out string reason)
        {
            reason = "";
            if (count <= 0) return null;
            string normalized = NormalizeSeparators(raw);
            if (string.IsNullOrEmpty(normalized)) return null;
            string[] parts = normalized.Split(':');
            if (parts.Length != count) return null;
            var ratios = new float[count];
            for (int i = 0; i < count; i++)
            {
                float v;
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return null;
                if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return null;
                ratios[i] = v;
            }
            return ratios;
        }

        // 手改 cfg 常见全角冒号/逗号：先归一化再切分，避免「看起来对却整串回退」。
        // 归一化口径（刻意宽松，不是宽恕错误）：
        //   · 分隔符集合 `:` `：` `,` `，` `;` `；` 一律当一个冒号；
        //   · 首尾空白与**首尾多余分隔符**修剪（`:7:3:` → `7:3`），因为手改时很容易多打一个冒号；
        //   · 中间空项（如 `7::3`）**不**宽恕 —— 会落到「非数字项」分支整串回退默认并告警（真错值不进）。
        // 其余分隔（如空格 `7 3`）不识别，同样走「维数不符」回退。
        private static string NormalizeSeparators(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == '：' || ch == ',' || ch == '，' || ch == ';' || ch == '；') sb.Append(':');
                else sb.Append(ch);
            }
            return sb.ToString().Trim().Trim(':');
        }

        private static string NormalizeId(string soulId)
        {
            return (soulId ?? "").Trim().ToUpperInvariant();
        }

        private static bool IsBossLike(string id, string category)
        {
            if (!string.IsNullOrEmpty(id) && id.StartsWith("S0", StringComparison.Ordinal)) return true;
            string cat = (category ?? "").Trim();
            return string.Equals(cat, "boss", StringComparison.OrdinalIgnoreCase);
        }

        // 未知魂的最后兜底：显式 category=weapon，或 ID 以 W 开头（器武魂号段），一律按器武魂近战处理；
        // 否则才按兽处理（B 号段/无号段的 beast）——器武魂误落进兽模板会直接拿到伤害/生命维，属严重串档。
        private static bool IsWeaponCategory(string id, string category)
        {
            string cat = (category ?? "").Trim();
            if (string.Equals(cat, "weapon", StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrEmpty(id) && id.StartsWith("W", StringComparison.Ordinal);
        }
    }
}
