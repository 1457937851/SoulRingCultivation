using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // 武魂真身（70 级）三分类 canon 数值真源（零 Unity / BepInEx 依赖，可离线单测）。
    //
    // ADR-0007（M5-06 修订）：器=强化武器 / 辅助=团队增益 / 兽=变身专属。
    // 数值唯一真源 = m5-proposal-tables.md §H + 监工拍板 P1~P7；宿主（SkillSystem）禁止散写数字。
    // 所有账本源键一律 `form:truebody:<suffix>`，严禁 form:beast:（附体独立所有权，双算红线）。
    // 弹速/穿透/射程/食物效果数值真源在 TrueBodyProjectileRules（纯数学+scope）；本表登记武器字段通道（装填/格挡/弹数/Parry/魂耗/aura）+ 弹道/食物规格 archetype 分配（ProjectileSpecFor/FoodSpecFor）。

    /// <summary>单条真身账本增益规格：StatusStat 键 + 值 + 源键后缀 + 显示名。</summary>
    public readonly struct TrueBodyStatSpec
    {
        public TrueBodyStatSpec(StatusStat stat, float value, string sourceSuffix, string displayName)
        {
            Stat = stat;
            Value = value;
            SourceSuffix = sourceSuffix ?? "";
            DisplayName = displayName ?? "";
        }

        public StatusStat Stat { get; }
        public float Value { get; }
        public string SourceSuffix { get; }
        public string DisplayName { get; }

        /// <summary>完整账本源键（form:truebody:<suffix>）。</summary>
        public string SourceKey => BeastFormRules.TrueBodySourcePrefix + SourceSuffix;
    }

    /// <summary>武器字段通道因子（非 StatusLedger，走 RefreshSoulWeapon 重刷通道）。</summary>
    public readonly struct TrueBodyWeaponFactors
    {
        public TrueBodyWeaponFactors(float reloadMultiplier, float blockPowerMultiplier)
            : this(reloadMultiplier, blockPowerMultiplier, 0, false)
        {
        }

        public TrueBodyWeaponFactors(float reloadMultiplier, float blockPowerMultiplier,
            int projectilesExtra, bool forceDestroyPreviousProjectileFalse)
        {
            ReloadMultiplier = reloadMultiplier;
            BlockPowerMultiplier = blockPowerMultiplier;
            ProjectilesExtra = projectilesExtra;
            ForceDestroyPreviousProjectileFalse = forceDestroyPreviousProjectileFalse;
        }

        /// <summary>装填因子：1 = 无因子，0.5 = 装填 -50%。</summary>
        public float ReloadMultiplier { get; }

        /// <summary>格挡因子：1 = 无因子，1.5 = 格挡 +50%。</summary>
        public float BlockPowerMultiplier { get; }

        /// <summary>弹数加成（加法）：0 = 无，1 = 每 burst +1 发全额伤害（§H 弹数+1，法杖）。</summary>
        public int ProjectilesExtra { get; }

        /// <summary>真身期强制 m_destroyPreviousProjectile=false（多弹反自毁规避）；false = 不触碰原值。</summary>
        public bool ForceDestroyPreviousProjectileFalse { get; }
    }

    /// <summary>盾反窗口规格（真身期 Parry：窗口延长 + 开始授 N 层 charge）。</summary>
    public readonly struct TrueBodyParrySpec
    {
        public TrueBodyParrySpec(float windowExtensionSeconds, int initialCharges)
        {
            WindowExtensionSeconds = windowExtensionSeconds;
            InitialCharges = initialCharges;
        }

        public float WindowExtensionSeconds { get; }
        public int InitialCharges { get; }
    }

    /// <summary>辅助真身团队光环（走 PassiveAuraCodec RPC，channel=tb:support）。</summary>
    public readonly struct SupportAuraSpec
    {
        public SupportAuraSpec(float hpRegen, float spiritRegen, float staminaRegen, float resAllPct, float radius)
        {
            HpRegen = hpRegen;
            SpiritRegen = spiritRegen;
            StaminaRegen = staminaRegen;
            ResAllPct = resAllPct;
            Radius = radius;
        }

        public float HpRegen { get; }      // flat /s
        public float SpiritRegen { get; }  // flat /s
        public float StaminaRegen { get; } // 乘率百分点（StatusStat.StaminaRegen 通道）
        public float ResAllPct { get; }
        public float Radius { get; }
    }

    public static class TrueBodyRules
    {
        // ---------- 数值定档（m5-proposal-tables.md §H + 监工拍板 P1~P7） ----------
        public const float BaseDamagePct = 60f;             // 器/兽/Boss 真身基础增伤；辅助=0（P1）
        // 工单 truebody-cfg：以下两条是默认值真源（cfg 未绑定/玩家改坏值时兜底）；
        // 运行时实际取值由宿主经 cfg（[武魂] 真身持续秒数 / 真身冷却秒数）+ BalanceClampRules 消费，禁在业务代码直读。
        // T4-a（需求 truebody-v1 §B1/E5，尘 2026-12-07 拍板）：默认时长 25s -> **300s**（冷却 600s 不变，覆盖率 50%）。
        // 本常量是「cfg 未绑定/坏值」时的回落真源；运行时实际时长由宿主经 cfg + BalanceClampRules 解析后
        // **快照**进 TrueBodyInput（E5：机制 CD 与虚弱公式一律读快照，禁每拍现读 cfg）。
        public const float DurationSeconds = 300f;          // 真身持续时间默认值（账本 Duration 与 TrueBodyUntil 同源，禁散写）
        public const float CooldownSeconds = 600f;          // 真身自身冷却默认值（TrueBodyReady），M5-03 S2 下沉（拍板 5，原散写 600f）
        public const float OffenseAttackSpeedPct = 20f;
        public const float OffenseLifestealPct = 15f;       // P2 补档
        public const float OffenseCritChancePct = 40f;
        public const float ReloadMultiplier = 0.5f;         // 弓/弩装填 -50%（武器字段通道）
        public const float StaffSpiritCostPct = 50f;        // 法杖魂耗 -50%（消耗 ×0.5）
        public const float DefenseDamageTakenPct = 30f;     // 防御甲减伤（独立乘区，P3）
        public const float DefenseReflectPct = 20f;         // 防御甲反伤
        public const float BlockPowerMultiplier = 1.5f;     // 盾格挡 +50%（武器字段通道）
        public const float ParryWindowExtensionSeconds = 1f; // P5
        public const int ParryInitialCharges = 1;           // P5 开始授 1 层
        public const float BeastMaxHpPct = 50f;
        public const float BeastMoveSpeedPct = 30f;
        public const float KnockbackImmune = 1f;            // bool 语义：>0 免疫击退
        public const float AuraRadius = 8f;

        // ---------- 源键后缀（全部落在 form:truebody: 前缀内，禁 form:beast:） ----------
        public const string SuffixDamage = "dmg";           // 与 BeastFormRules.TrueBodySourceDamage 对齐
        public const string SuffixAttackSpeed = "atkspd";
        public const string SuffixLifesteal = "lifesteal";
        public const string SuffixCrit = "crit";
        public const string SuffixSpiritCost = "spiritcost";
        public const string SuffixDamageTaken = "dtaken";
        public const string SuffixReflect = "reflect";
        public const string SuffixHp = "hp";
        public const string SuffixMove = "move";
        public const string SuffixKnockbackImmune = "kbimm";

        // ---------- 魂耗折价纯数学（工单 06 切片 B；机制补齐波批 3 · P1-1 放开加价语义） ----------

        /// <summary>魂耗乘率的加价下界（百分点）：pct 钳到该值 ⇒ 最多 ×3（-200 ⇒ 1 − (-200)/100 = 3）。</summary>
        public const float SpiritCostSurchargeMinPct = -200f;

        /// <summary>魂耗乘率的折价上界（百分点）：pct 钳到该值 ⇒ ×0 = 免耗（沿用现网 pct=100 即可免耗的语义）。</summary>
        public const float SpiritCostDiscountMaxPct = 100f;

        /// <summary>
        /// 魂力消耗乘率（唯一公式）：<c>max(0, baseCost × (1 − clamp(pct, -200, 100)/100))</c>。
        /// <para>· pct=50 ⇒ ×0.5（-50%，真身法杖档）；pct=0/未声明 ⇒ ×1（逐位旧行为）；</para>
        /// <para>· **pct=-100 ⇒ ×2（+100% = 射击魂耗翻倍）**，pct=-999 钳到 -200 ⇒ ×3（不无限膨胀）；</para>
        /// <para>· pct≥100 钳到 100 ⇒ ×0（免耗）；baseCost≤0 ⇒ 0（零费不产生负消耗）。</para>
        /// <para><b>符号约定</b>：本维「正 pct = 减耗」（1 − pct/100）；体力维是「负 pct = 减耗」
        /// （1 + pct/100，见 <see cref="CombatPipeline.ComputeStaminaCost"/>）——同名字段两套方向，
        /// 任何「顺手统一符号」都会把全仓折扣反号，禁做（源码锁见 tests/TrueBodyRulesTests.cs）。</para>
        /// </summary>
        public static float SpiritCostAfterDiscount(float baseCost, float spiritCostPct)
        {
            float pct = Math.Clamp(spiritCostPct, SpiritCostSurchargeMinPct, SpiritCostDiscountMaxPct);
            return Math.Max(0f, baseCost * (1f - pct / 100f));
        }

        // ---------- M5-03 S2：真身结束全 CD + 怪物技伤害乘区（拍板 5/11） ----------

        /// <summary>真身结束全 CD 秒数：直接返回 CSV 原值、绝不套 CDR（拍板 5），负值钳 0（零 Unity，可单测）。</summary>
        public static float EndAllCooldownSeconds(float resolvedCd)
        {
            return resolvedCd < 0f ? 0f : resolvedCd;
        }

        /// <summary>怪物技伤害乘区（拍板 11）：真身期怪物技吃账本 DamagePct；返回 1 + pct/100（零 Unity，可单测）。</summary>
        public static float MonsterSkillDamageMultiplier(float damagePct)
        {
            if (damagePct <= 0f) return 1f;
            return 1f + damagePct / 100f;
        }

        /// <summary>按 Classify 11 档返回真身账本增益键集合（辅助档为空集）。</summary>
        public static IReadOnlyList<TrueBodyStatSpec> TrueBodyStatsFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.OffenseMelee:
                case WuhunArchetype.OffenseTwoHanded:
                    return MeleeStats();
                case WuhunArchetype.OffenseBow:
                case WuhunArchetype.OffenseCrossbow:
                    return RangedStats();
                case WuhunArchetype.OffenseStaff:
                    return StaffStats();
                case WuhunArchetype.DefenseArmor:
                    return ArmorStats();
                case WuhunArchetype.DefenseShield:
                    return ShieldStats();
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return EmptyStats();
                case WuhunArchetype.Beast:
                case WuhunArchetype.Boss:
                    return BeastStats();
                default:
                    return MeleeStats();
            }
        }

        /// <summary>真身基础增伤（器/兽/Boss=60，辅助=0）。</summary>
        public static float BaseDamagePctFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return 0f;
                default:
                    return BaseDamagePct;
            }
        }

        /// <summary>兽/Boss 真身生命上限加成（其余 0）。</summary>
        public static float BaseMaxHpPctFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.Beast:
                case WuhunArchetype.Boss:
                    return BeastMaxHpPct;
                default:
                    return 0f;
            }
        }

        /// <summary>武器字段通道因子（无因子的档返回 1/1；弹数/毁前弹走 §H：法杖弹数+1+强制 false）。</summary>
        public static TrueBodyWeaponFactors WeaponFactorsFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.OffenseBow:
                case WuhunArchetype.OffenseCrossbow:
                    return new TrueBodyWeaponFactors(ReloadMultiplier, 1f);
                case WuhunArchetype.OffenseStaff:
                    // 法杖弹数 +1（加法），并强制 m_destroyPreviousProjectile=false 防多弹反自毁（probe §3）
                    return new TrueBodyWeaponFactors(1f, 1f, TrueBodyProjectileRules.ProjectileCountExtra, true);
                case WuhunArchetype.DefenseShield:
                    return new TrueBodyWeaponFactors(1f, BlockPowerMultiplier);
                default:
                    return new TrueBodyWeaponFactors(1f, 1f);
            }
        }

        /// <summary>真身期弹道规格（§H：弓弩=弹速/穿透，法杖=射程）；无弹道强化的档返回 null。</summary>
        public static TrueBodyProjectileSpec? ProjectileSpecFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.OffenseBow:
                case WuhunArchetype.OffenseCrossbow:
                    return new TrueBodyProjectileSpec(
                        TrueBodyProjectileRules.ProjectileSpeedMultiplier,
                        1f,
                        TrueBodyProjectileRules.PierceTargetCount);
                case WuhunArchetype.OffenseStaff:
                    return new TrueBodyProjectileSpec(
                        1f,
                        TrueBodyProjectileRules.ProjectileTtlMultiplier,
                        0);
                default:
                    return null;
            }
        }

        /// <summary>辅助·食物档的食物数值规格（+25%，不含 regen）；其余档返回 null。</summary>
        public static TrueBodyFoodSpec? FoodSpecFor(string soulId, string category)
        {
            if (ArchetypeRules.Classify(soulId, category) == WuhunArchetype.SupportFood)
                return new TrueBodyFoodSpec(TrueBodyProjectileRules.FoodValueMultiplier);
            return null;
        }

        /// <summary>盾反规格（仅盾档返回，其余 null）。</summary>
        public static TrueBodyParrySpec? ParrySpecFor(string soulId, string category)
        {
            if (ArchetypeRules.Classify(soulId, category) == WuhunArchetype.DefenseShield)
                return new TrueBodyParrySpec(ParryWindowExtensionSeconds, ParryInitialCharges);
            return null;
        }

        /// <summary>辅助真身团队光环（仅辅助档返回，其余 null）。</summary>
        public static SupportAuraSpec? SupportAuraFor(string soulId, string category)
        {
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.SupportTool:
                    return new SupportAuraSpec(10f, 10f, 0f, 10f, AuraRadius);
                case WuhunArchetype.SupportFood:
                    // 食物效果 +25% 拆 M5-11；本档仅团队耐力回复 +15%（P6）
                    return new SupportAuraSpec(0f, 0f, 15f, 0f, AuraRadius);
                default:
                    return null;
            }
        }

        // ---------- 真身开启中央提示拼装（按类别自动全列当前真身全部增益；零 Unity，宿主只调本函数 + ShowMsg） ----------
        // 数据全部来自本类规格（TrueBodyStatsFor / SupportAuraFor / WeaponFactorsFor / ProjectileSpecFor /
        // ParrySpecFor / FoodSpecFor），标签取 TrueBodyStatSpec.DisplayName（去「真身·」前缀）——
        // 宿主（SkillSystem）禁止手写数字 / 类别表 / 第二份提示文本。
        // 格式：武魂真身！伤害+60% 攻速+20% …，<视觉档>（<秒数> 秒）（已收回手持件 N 件）

        /// <summary>提示抬头（宿主不再手写「武魂真身！」）。</summary>
        public const string OpenNoticeHead = "武魂真身！";

        // ---------- 真身视觉档词表（按武魂类别配词，单源；宿主禁手写第二份词表/switch） ----------
        // 尘拍板（2026-12-27）：护甲（DefenseArmor）真身没有光 ⇒ 提示里不显示视觉词这段（返回空串，
        // BuildOpenNotice 空词不写「，」段也不留空括号）；其余器档按手持物各自配词；辅具两档沿用「武魂覆刃」；
        // 兽/Boss 不变（morph 成功「化为本体」，morph 失败兜底「体型放大」）。

        /// <summary>视觉词：兽/Boss 真身 morph 成功（化形为本体）。</summary>
        public const string VisualWordMorph = "化为本体";

        /// <summary>视觉词：兽/Boss 真身 morph 失败兜底（旧行为零改动，不得静默丢反馈）。</summary>
        public const string VisualWordScale = "体型放大";

        /// <summary>视觉词：近战/双手（覆刃；辅助工具/食物两档沿用）。</summary>
        public const string VisualWordBlade = "武魂覆刃";

        /// <summary>视觉词：弓。</summary>
        public const string VisualWordBow = "武魂附弓";

        /// <summary>视觉词：弩。</summary>
        public const string VisualWordCrossbow = "武魂附弩";

        /// <summary>视觉词：法杖。</summary>
        public const string VisualWordStaff = "武魂附杖";

        /// <summary>视觉词：盾。</summary>
        public const string VisualWordShield = "武魂覆盾";

        /// <summary>
        /// 真身开启提示里的视觉档词（唯一真源，宿主 SkillSystem 只调本函数、禁手写词表/switch）。
        /// <para>优先序与旧宿主三选一一致：<paramref name="morph"/> 成功 ⇒ 化为本体（兽/Boss 运行时事实）；
        /// 非器档（兽/Boss 的 morph 失败兜底）⇒ 体型放大；器档按 <see cref="ArchetypeRules.Classify"/> 11 档配词：
        /// 近战/双手/辅助工具/辅助食物 ⇒ 武魂覆刃；弓 ⇒ 武魂附弓；弩 ⇒ 武魂附弩；法杖 ⇒ 武魂附杖；盾 ⇒ 武魂覆盾；
        /// <b>护甲（DefenseArmor）没有光 ⇒ 返回空串</b>（提示里不显示视觉词段）。</para>
        /// </summary>
        public static string VisualWordFor(string soulId, string category, bool morph)
        {
            if (morph) return VisualWordMorph;
            if (!BeastScaleRules.IsVesselArchetype(soulId, category)) return VisualWordScale;
            switch (ArchetypeRules.Classify(soulId, category))
            {
                case WuhunArchetype.OffenseMelee:
                case WuhunArchetype.OffenseTwoHanded:
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return VisualWordBlade;
                case WuhunArchetype.OffenseBow: return VisualWordBow;
                case WuhunArchetype.OffenseCrossbow: return VisualWordCrossbow;
                case WuhunArchetype.OffenseStaff: return VisualWordStaff;
                case WuhunArchetype.DefenseShield: return VisualWordShield;
                case WuhunArchetype.DefenseArmor: return "";
                default: return VisualWordBlade;
            }
        }

        /// <summary>TrueBodyStatSpec.DisplayName 的账本前缀（"真身·伤害" → 提示里写 "伤害"）。</summary>
        private const string OpenNoticeStatNamePrefix = "真身·";

        /// <summary>提示里秒数/数值的格式串（与旧宿主口径一致：整数不带小数点，小数最多一位）。</summary>
        private const string OpenNoticeNumberFormat = "0.#";

        private static string OpenNoticeNumber(float value)
        {
            return value.ToString(OpenNoticeNumberFormat, CultureInfo.InvariantCulture);
        }

        /// <summary>单条账本加成 → 提示段。魂耗（正 pct = 减耗）写「魂耗-N%」；减伤（正 pct = 减伤）写「减伤N%」；
        /// 免退是布尔语义只写名字；其余写「+N%」。数值一律取 TrueBodyStatSpec.Value。</summary>
        private static string OpenNoticeStatSegment(TrueBodyStatSpec spec)
        {
            string label = spec.DisplayName ?? "";
            if (label.StartsWith(OpenNoticeStatNamePrefix, StringComparison.Ordinal))
                label = label.Substring(OpenNoticeStatNamePrefix.Length);
            if (spec.Stat == StatusStat.KnockbackImmune) return label;
            if (spec.Stat == StatusStat.SpiritCostPct) return label + "-" + OpenNoticeNumber(spec.Value) + "%";
            if (spec.Stat == StatusStat.DamageTakenPct) return label + OpenNoticeNumber(spec.Value) + "%";
            return label + "+" + OpenNoticeNumber(spec.Value) + "%";
        }

        /// <summary>辅助团队光环段（半径 + 非零各项，全部来自 SupportAuraSpec）。</summary>
        private static void AppendOpenNoticeAura(List<string> parts, SupportAuraSpec aura)
        {
            parts.Add("团队光环" + OpenNoticeNumber(aura.Radius) + "m");
            if (aura.HpRegen > 0f) parts.Add("回血+" + OpenNoticeNumber(aura.HpRegen) + "/s");
            if (aura.SpiritRegen > 0f) parts.Add("回魂+" + OpenNoticeNumber(aura.SpiritRegen) + "/s");
            if (aura.StaminaRegen > 0f) parts.Add("耐力回复+" + OpenNoticeNumber(aura.StaminaRegen) + "%");
            if (aura.ResAllPct > 0f) parts.Add("全抗+" + OpenNoticeNumber(aura.ResAllPct) + "%");
        }

        /// <summary>武器字段通道 / 弹道 / 盾反 / 食物段：因子→百分点全部由规则表因子换算，禁写任何常数。</summary>
        private static void AppendOpenNoticeWeapon(List<string> parts, string soulId, string category)
        {
            var weapon = WeaponFactorsFor(soulId, category);
            if (weapon.ReloadMultiplier < 1f)
                parts.Add("装填-" + OpenNoticeNumber((1f - weapon.ReloadMultiplier) * 100f) + "%");
            if (weapon.BlockPowerMultiplier > 1f)
                parts.Add("格挡+" + OpenNoticeNumber((weapon.BlockPowerMultiplier - 1f) * 100f) + "%");
            if (weapon.ProjectilesExtra > 0)
                parts.Add("弹数+" + weapon.ProjectilesExtra.ToString(CultureInfo.InvariantCulture));

            var proj = ProjectileSpecFor(soulId, category);
            if (proj.HasValue)
            {
                if (proj.Value.SpeedMultiplier > 1f)
                    parts.Add("弹速+" + OpenNoticeNumber((proj.Value.SpeedMultiplier - 1f) * 100f) + "%");
                if (proj.Value.TtlMultiplier > 1f)
                    parts.Add("射程+" + OpenNoticeNumber((proj.Value.TtlMultiplier - 1f) * 100f) + "%");
                if (proj.Value.PierceTargetCount > 0)
                    parts.Add("穿透" + proj.Value.PierceTargetCount.ToString(CultureInfo.InvariantCulture) + "目标");
            }

            var parry = ParrySpecFor(soulId, category);
            if (parry.HasValue)
            {
                parts.Add("盾反窗口+" + OpenNoticeNumber(parry.Value.WindowExtensionSeconds) + "s");
                if (parry.Value.InitialCharges > 0)
                    parts.Add("起手" + parry.Value.InitialCharges.ToString(CultureInfo.InvariantCulture) + "层");
            }

            var food = FoodSpecFor(soulId, category);
            if (food.HasValue)
                parts.Add("食物数值+" + OpenNoticeNumber((food.Value.FoodValueMultiplier - 1f) * 100f) + "%");
        }

        /// <summary>
        /// 真身开启提示整句（唯一拼装点，可离线单测）：
        /// <c>武魂真身！&lt;本类别全部增益，空格分隔&gt;，&lt;视觉档&gt;（&lt;秒数&gt; 秒）（已收回手持件 N 件）</c>。
        /// 增益段按 ArchetypeRules.Classify 分档自动全列：账本键集（近战/远程/法杖/护甲/盾/兽/辅助）＋
        /// 辅助团队光环（工具/食物）＋武器字段通道＋弹道＋盾反＋食物数值。
        /// visualWord 由宿主用 <see cref="VisualWordFor"/> 按运行时 morph/类别配词后传入（护甲返回空串 ⇒ 不写视觉词段）；
        /// durationSeconds 必须是本次实际生效时长（cfg 可配，禁写死 25/300）；stowedHandItems&gt;0 才追加收回件数尾巴。
        /// </summary>
        public static string BuildOpenNotice(string soulId, string category, float durationSeconds, string visualWord, int stowedHandItems)
        {
            var parts = new List<string>();
            var stats = TrueBodyStatsFor(soulId, category);
            for (int i = 0; i < stats.Count; i++) parts.Add(OpenNoticeStatSegment(stats[i]));
            var aura = SupportAuraFor(soulId, category);
            if (aura.HasValue) AppendOpenNoticeAura(parts, aura.Value);
            AppendOpenNoticeWeapon(parts, soulId, category);

            var sb = new StringBuilder();
            sb.Append(OpenNoticeHead);
            if (parts.Count > 0) sb.Append(string.Join(" ", parts.ToArray()));
            if (!string.IsNullOrWhiteSpace(visualWord)) sb.Append("，").Append(visualWord);
            sb.Append("（").Append(OpenNoticeNumber(durationSeconds)).Append(" 秒）");
            if (stowedHandItems > 0) sb.Append("（已收回手持件 ").Append(stowedHandItems.ToString(CultureInfo.InvariantCulture)).Append(" 件）");
            return sb.ToString();
        }

        // ---------- 各档键集（均为静态只读，零分配负担可忽略） ----------

        private static readonly TrueBodyStatSpec[] s_meleeStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害"),
            new TrueBodyStatSpec(StatusStat.AttackSpeedPct, OffenseAttackSpeedPct, SuffixAttackSpeed, "真身·攻速"),
            new TrueBodyStatSpec(StatusStat.LifestealPct, OffenseLifestealPct, SuffixLifesteal, "真身·吸血"),
            new TrueBodyStatSpec(StatusStat.CritChancePct, OffenseCritChancePct, SuffixCrit, "真身·暴击")
        };

        private static readonly TrueBodyStatSpec[] s_rangedStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害")
        };

        private static readonly TrueBodyStatSpec[] s_staffStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害"),
            new TrueBodyStatSpec(StatusStat.SpiritCostPct, StaffSpiritCostPct, SuffixSpiritCost, "真身·魂耗")
        };

        private static readonly TrueBodyStatSpec[] s_armorStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害"),
            new TrueBodyStatSpec(StatusStat.DamageTakenPct, DefenseDamageTakenPct, SuffixDamageTaken, "真身·减伤"),
            new TrueBodyStatSpec(StatusStat.ReflectPct, DefenseReflectPct, SuffixReflect, "真身·反伤")
        };

        private static readonly TrueBodyStatSpec[] s_shieldStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害")
        };

        private static readonly TrueBodyStatSpec[] s_beastStats =
        {
            new TrueBodyStatSpec(StatusStat.DamagePct, BaseDamagePct, SuffixDamage, "真身·伤害"),
            new TrueBodyStatSpec(StatusStat.MaxHpPct, BeastMaxHpPct, SuffixHp, "真身·生命"),
            new TrueBodyStatSpec(StatusStat.MoveSpeedPct, BeastMoveSpeedPct, SuffixMove, "真身·移速"),
            new TrueBodyStatSpec(StatusStat.KnockbackImmune, KnockbackImmune, SuffixKnockbackImmune, "真身·免退")
        };

        private static readonly TrueBodyStatSpec[] s_emptyStats = Array.Empty<TrueBodyStatSpec>();

        private static IReadOnlyList<TrueBodyStatSpec> MeleeStats() => s_meleeStats;
        private static IReadOnlyList<TrueBodyStatSpec> RangedStats() => s_rangedStats;
        private static IReadOnlyList<TrueBodyStatSpec> StaffStats() => s_staffStats;
        private static IReadOnlyList<TrueBodyStatSpec> ArmorStats() => s_armorStats;
        private static IReadOnlyList<TrueBodyStatSpec> ShieldStats() => s_shieldStats;
        private static IReadOnlyList<TrueBodyStatSpec> BeastStats() => s_beastStats;
        private static IReadOnlyList<TrueBodyStatSpec> EmptyStats() => s_emptyStats;
    }
}
