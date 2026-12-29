using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B24（2026-12-26 尘拍板）：「选技详情数值明细」的**显示规则表 = 工坊参数全集逐键归属**。
    //
    // 尘拍板口径：未列出项 = **规则覆盖全部工坊参数**，但**技能真用了这个参数才显示**；不能按「v4 内置库有没有人用」
    //   来筛（否则玩家新建技能用了某个参数却不显示 = 缺信息），并且以后工坊新增参数要能同步。
    //
    // 全集单源 = `ForgeFieldMetaTable.All`（魂技工坊五层模型参数元数据表，131 键；其导出物 dev/ai-schema-pack/forge-schema.json
    //   同为 131 fields）。本表逐键登记「显示（数值型/开关，有值才出）或 不显示（写明原因）」——
    //   **覆盖锁**（tests/GrowthDetailFieldRulesB24Tests.cs）读 ForgeFieldMetaTable.All 逐键断言归属，
    //   新增工坊参数没登记 ⇒ 测试红。
    //   另附 1 条**表外主旋钮** `common.dmg_scale`（ForgePanelLayerMap 有绑定、ForgeFieldMetaTable 未登记：
    //   「全局伤害系数」，已乘进段① 的伤害倍率 ⇒ 归不显示·段①）。
    //
    // 显示顺序 = 本表声明序（不按层排：先把「消耗/冷却 → 位移 → 效果块 → 引导/窗口 → 领域 → 目标层 → 投射物 → 被动」
    //   的既有 B20/B21 顺序保住，新增项就近挂在同类之后）。
    //
    // 措辞只取既有词源单源（禁造新词）：
    //   · SkillForgeFieldLabels.ParamKey / Stat / Field（参数键中文标签）
    //   · SkillForgeDescription（引导段 ChannelDurationText、叠层 MaxStacksZh、核销次数 AttackCharges、区域半径 ZoneRadius）
    //   · ForgeFieldMetaTable 的字段标签（工坊参数中文名：弹射次数/齐射间隔/天降/处决线/即死…）
    //   · SkillBoostRules.Describe / SkillEmpowerRules.Resolve / SkillReactiveRules / SkillChannelCarrierRules /
    //     SkillVolleyLayoutRules.ResolveSpeed / SkillZoneTimingRules.ResolveTickInterval / SkillProjectileExtras.ResolveWeaponScale /
    //     SummonParams.TryParse / RedirectParams.TryParse（运行期同源消毒值，不写第二份解析/钳制）
    // 零 Unity / BepInEx 依赖；零 catch；纯静态无状态。
    // ============================================================================================

    /// <summary>工坊参数键在「选技详情数值明细」里的不显示原因（显示项由 <see cref="GrowthDetailFieldRule.Shown"/> 表达）。</summary>
    public enum GrowthDetailHideReason
    {
        /// <summary>不是隐藏项（Shown=true 时恒 None）。</summary>
        None = 0,
        /// <summary>段①「本槽生效数值」已列（随年份缩放的项，带方向箭头）。</summary>
        ScaledSectionOne = 1,
        /// <summary>枚举 / 下拉选择（非数值；自动描述句已覆盖该选择）。</summary>
        EnumChoice = 2,
        /// <summary>开关 / 旗标（非数值；纯视觉或由其它项体现）。</summary>
        Flag = 3,
        /// <summary>运行期零消费 / 无 wire 载体 / 已退役。</summary>
        RuntimeZero = 4,
        /// <summary>身份 / 元数据 / 设计侧配置（非战斗数值）。</summary>
        MetaOrDesign = 5
    }

    /// <summary>一条工坊参数键的显示规则（不可变；<see cref="Key"/> = 层名 + "." + 字段名，与 ForgeFieldMetaTable 同键）。</summary>
    public sealed class GrowthDetailFieldRule
    {
        public GrowthDetailFieldRule(string layer, string field, bool shown, GrowthDetailHideReason hideReason, string reasonZh,
            Func<SkillDefV3, List<string>> emit)
        {
            Layer = layer ?? "";
            Field = field ?? "";
            Shown = shown;
            HideReason = hideReason;
            ReasonZh = reasonZh ?? "";
            Emit = emit;
        }

        /// <summary>层名（= <see cref="ForgeFieldMeta.Layer"/>，如 `delivery.zone`）。</summary>
        public string Layer { get; }

        /// <summary>字段名（= <see cref="ForgeFieldMeta.Field"/>，如 `drain_spirit_pct`）。</summary>
        public string Field { get; }

        /// <summary>全键（层名.字段名）。</summary>
        public string Key { get { return Layer + "." + Field; } }

        /// <summary>true = 显示（有值才出）；false = 不显示（<see cref="ReasonZh"/> 写原因）。</summary>
        public bool Shown { get; }

        /// <summary>不显示原因码（Shown=true 时恒 <see cref="GrowthDetailHideReason.None"/>）。</summary>
        public GrowthDetailHideReason HideReason { get; }

        /// <summary>不显示的人话原因（Shown=true 时是显示口径说明，可为空串）。</summary>
        public string ReasonZh { get; }

        /// <summary>显示项的取值/格式化器（有值返回非空文本，无值返回空；Shown=false 时恒 null）。</summary>
        public Func<SkillDefV3, List<string>> Emit { get; }
    }

    /// <summary>
    /// B24：选技详情「不缩放数值明细」的**唯一显示规则表**（键 → 显示规则）。
    /// 覆盖 ForgeFieldMetaTable 全部 131 键 + 表外主旋钮 dmg_scale；新增工坊参数必须在此登记（覆盖锁）。
    /// </summary>
    public static class GrowthDetailFieldRules
    {
        // ---- 措辞常量（沿用 B20/B21 既有词形；改文案只改这里） ----
        public const string CooldownPrefixZh = "冷却 ";
        public const string SecondsSuffixZh = " 秒";
        public const string MeterSuffixZh = " 米";
        public const string CostSpiritPrefixZh = "魂力 ";
        public const string CostStaminaPrefixZh = "体力 ";
        public const string CostHpPrefixZh = "生命 ";
        public const string ChargesPrefixZh = "充能 ";
        public const string ChargesSuffixZh = " 次";
        public const string DashDistancePrefixZh = "冲刺距离 ";
        public const string DashSpeedPrefixZh = "冲刺速度 ";
        public const string UnscaledDurationPrefixZh = "持续 ";
        public const string UnscaledDurationSuffixZh = " 秒";
        public const string AttackChargesPrefixZh = "可用 ";
        public const string AttackChargesSuffixZh = " 次";
        public const string ReactiveWindowPrefixZh = "反击窗口 ";
        public const string ReactiveChargesPrefixZh = "可反击 ";
        public const string EmpowerWindowPrefixZh = "赋能窗口 ";
        public const string EmpowerHitRadiusPrefixZh = "波及半径 ";
        public const string ZoneRadiusPrefixZh = "区域半径 ";
        public const string ZoneDurationPrefixZh = "区域持续 ";
        public const string TargetRadiusPrefixZh = "半径范围 ";
        public const string VolleyCountPrefixZh = "数量 ";
        public const string VolleyCountSuffixZh = " 发";
        public const string FlightSpeedPrefixZh = "飞行速度 ";
        public const string StaggerPrefixZh = "削韧 ×";
        public const string KnockbackPrefixZh = "击退 ×";
        public const string HealPctPrefixZh = "免死回血 ";
        public const string LethalCooldownPrefixZh = "免死冷却 ";
        public const string HpThresholdPrefixZh = "处决线 ";
        public const string PassiveHpBelowPrefixZh = "生命低于 ";
        public const string SummonCountPrefixZh = "召唤 ";
        public const string SummonCountSuffixZh = " 只";
        public const string SummonDurationPrefixZh = "存续 ";
        public const string SummonScalePrefixZh = "体型 ";
        public const string SummonScaleSuffixZh = " 倍";
        public const string AllyShareRatioPrefixZh = "分担比例 ";
        public const string CleanseCountPrefixZh = "最多清 ";
        public const string CleanseCountSuffixZh = " 个";
        public const string RedirectRatioPrefixZh = "转移比例 ";
        public const string RedirectCountPrefixZh = "最多转给 ";
        public const string RedirectCountSuffixZh = " 个";
        public const string RedirectSelfTakePrefixZh = "自己仍承受 ";
        public const string TeleportCountPrefixZh = "最多传 ";
        public const string TeleportCountSuffixZh = " 个";
        public const string HealExtraPctPrefixZh = "额外百分比 ";
        public const string ChainCountPrefixZh = "跳数 ";
        public const string ChainRadiusPrefixZh = "搜索半径 ";
        public const string AnglePrefixZh = "张角 ";
        public const string AngleSuffixZh = "°";
        public const string ProjectileIntervalPrefixZh = "齐射间隔 ";
        public const string SpawnHeightPrefixZh = "出生高度 ";
        public const string ModelScalePrefixZh = "模型放大 ";
        public const string ModelScaleSuffixZh = " 倍";
        public const string BounceCountPrefixZh = "弹射 ";
        public const string BounceRadiusPrefixZh = "弹射半径 ";
        public const string TerrainMultPrefixZh = "对岩石/矿石伤害 ×";
        public const string HomingPrefixZh = "追踪转向 ";
        public const string HomingSuffixZh = "°/秒";
        public const string ZoneTickPrefixZh = "每跳间隔 ";
        public const string FollowCasterLabelZh = "跟随施法者";
        public const string TriggerOnEnterLabelZh = "进入触发";
        public const string PierceLabelZh = "穿透";
        public const string FallLabelZh = "天降";
        public const string ChargeReleaseLabelZh = "蓄力齐放";
        public const string BlinkPierceLabelZh = "闪烁穿怪";
        public const string ExecuteLabelZh = "即死";

        /// <summary>表外主旋钮键（ForgePanelLayerMap 有绑定、ForgeFieldMetaTable 未登记）。</summary>
        public const string ExtraDmgScaleKey = "common.dmg_scale";

        /// <summary>全部规则（声明序 = 显示输出序；覆盖锁逐键比对 ForgeFieldMetaTable.All）。</summary>
        public static IReadOnlyList<GrowthDetailFieldRule> All { get { return s_all; } }

        private static readonly GrowthDetailFieldRule[] s_all = BuildAll();

        /// <summary>按 (层, 字段) 查规则；不在表内 ⇒ null。</summary>
        public static GrowthDetailFieldRule Find(string layer, string field)
        {
            string key = (layer ?? "") + "." + (field ?? "");
            for (int i = 0; i < s_all.Length; i++)
            {
                if (string.Equals(s_all[i].Key, key, StringComparison.Ordinal)) return s_all[i];
            }
            return null;
        }

        /// <summary>
        /// B24 覆盖锁查询：给定工坊参数元数据清单，返回「未在本表登记」的键（层名.字段名）。
        /// 传入 <see cref="ForgeFieldMetaTable.All"/> 必须为空（新增工坊参数未登记 ⇒ 测试红）。
        /// </summary>
        public static List<string> FindUnregisteredKeys(IReadOnlyList<ForgeFieldMeta> meta)
        {
            var missing = new List<string>();
            if (meta == null) return missing;
            for (int i = 0; i < meta.Count; i++)
            {
                ForgeFieldMeta m = meta[i];
                if (m == null) continue;
                if (Find(m.Layer, m.Field) == null) missing.Add(m.Layer + "." + m.Field);
            }
            return missing;
        }

        /// <summary>
        /// 按规则表拼「不缩放数值明细」：按声明序遍历，只调 <see cref="GrowthDetailFieldRule.Shown"/> 的规则；
        /// 规则返回空/无值 ⇒ 不出项；同文去重（同一条文案只出一次）。def 为空 ⇒ 空表。
        /// </summary>
        public static List<string> BuildItems(SkillDefV3 def)
        {
            var list = new List<string>();
            if (def == null) return list;
            for (int i = 0; i < s_all.Length; i++)
            {
                GrowthDetailFieldRule rule = s_all[i];
                if (!rule.Shown || rule.Emit == null) continue;
                List<string> texts = rule.Emit(def);
                if (texts == null) continue;
                for (int j = 0; j < texts.Count; j++) AddUnique(list, texts[j]);
            }
            return list;
        }

        /// <summary>
        /// 年份不匹配弹窗的「不缩放项」列（`GrowthRoutePreviewRules.BuildUnscaledItems` 的单一实现）：
        /// 只取基础五项（冷却 / 魂力 / 体力 / 生命 / 冲刺距离）的**同一份规则**（口径不另写第二份文案）。
        /// </summary>
        public static List<string> BuildCoreUnscaledItems(SkillDefV3 def)
        {
            var list = new List<string>();
            if (def == null) return list;
            AppendRule(def, list, ForgeFieldMetaTable.LayerCommon, "cd");
            AppendRule(def, list, ForgeFieldMetaTable.LayerCommon, "cost_spirit");
            AppendRule(def, list, ForgeFieldMetaTable.LayerCommon, "cost_stamina");
            AppendRule(def, list, ForgeFieldMetaTable.LayerCommon, "cost_hp");
            AppendRule(def, list, ForgeFieldMetaTable.LayerEffectDash, "distance");
            return list;
        }

        private static void AppendRule(SkillDefV3 def, List<string> list, string layer, string field)
        {
            GrowthDetailFieldRule rule = Find(layer, field);
            if (rule == null || !rule.Shown || rule.Emit == null) return;
            List<string> texts = rule.Emit(def);
            if (texts == null) return;
            for (int j = 0; j < texts.Count; j++) AddUnique(list, texts[j]);
        }

        // ============================================================================================
        // 表构建
        // ============================================================================================

        private static GrowthDetailFieldRule[] BuildAll()
        {
            var list = new List<GrowthDetailFieldRule>(140);

            // ---- 1) 消耗与冷却（common）：既有 B20 顺序（冷却 → 魂力 → 体力 → 生命）----
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "cd",
                def => def.Cd > 0f ? CooldownPrefixZh + F(def.Cd) + SecondsSuffixZh : ""));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "cost_spirit",
                def => def.CostSpirit > 0f ? CostSpiritPrefixZh + F(def.CostSpirit) : ""));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "cost_stamina",
                def => def.CostStamina > 0f ? CostStaminaPrefixZh + F(def.CostStamina) : ""));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "cost_hp",
                def => def.CostHp > 0f ? CostHpPrefixZh + F(def.CostHp) : ""));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "cost_item", CostItemText));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "charges",
                def => def.Charges > 1 ? ChargesPrefixZh + def.Charges.ToString(CultureInfo.InvariantCulture) + ChargesSuffixZh : ""));
            // 积分加成项（kind + 分）：两句同一份 SkillBoostRules.Describe 文案（去重后只出「伤害 ×1.15（15 分）」一条）
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "boost_kind", BoostText));
            list.Add(Show(ForgeFieldMetaTable.LayerCommon, "boost_points", BoostText));
            list.Add(Hide(ForgeFieldMetaTable.LayerCommon, "type", GrowthDetailHideReason.MetaOrDesign,
                "技能类型（主动/被动）是身份属性，标题徽章已显示"));
            list.Add(Hide(ForgeFieldMetaTable.LayerCommon, "cooldown_group", GrowthDetailHideReason.MetaOrDesign,
                "共冷却组名是字符串分组（非数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerCommon, "boost_total", GrowthDetailHideReason.MetaOrDesign,
                "派生行（不入定义 JSON，无 wire 载体）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerCommon, "over_absorb_year", GrowthDetailHideReason.MetaOrDesign,
                "超限年份是设计年份口径（只参与加成项牵制系数，非直接战斗数值）"));
            list.Add(new GrowthDetailFieldRule(ForgeFieldMetaTable.LayerCommon, "dmg_scale", false,
                GrowthDetailHideReason.ScaledSectionOne,
                "全局伤害系数（表外主旋钮）：已乘进段① 的伤害倍率（DmgScale×scale）", null));

            // ---- 2) 位移（DashMove）：冲刺距离 / 冲刺速度（原 B20 紧跟在消耗之后）----
            list.Add(Show(ForgeFieldMetaTable.LayerEffectDash, "distance", DashDistanceText));
            list.Add(Show(ForgeFieldMetaTable.LayerEffectDash, "speed", DashSpeedText));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDash, "mode", GrowthDetailHideReason.EnumChoice,
                "移动方式（step/instant）是枚举选择；冲撞/幽影等形态由自动描述句写明"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDash, "distance_mode", GrowthDetailHideReason.EnumChoice,
                "朝哪移动是枚举选择；自动描述句已写明方向"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDash, "destination_mode", GrowthDetailHideReason.EnumChoice,
                "传送到哪是枚举选择；自动描述句已写明落点"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDash, "form", GrowthDetailHideReason.EnumChoice,
                "特殊形态是枚举选择；自动描述句已写明形态名"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDash, "return_window", GrowthDetailHideReason.RuntimeZero,
                "v3 无载体（delivery_params 白名单无 return_window），运行期零消费"));

            // ---- 3) 效果块（payload）不缩放项 ----
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyDebuff, "duration", DebuffDurationTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDot, "duration", DotDurationTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, "max_stacks", MaxStacksTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, SkillParamRules.AttackChargesKey, AttackChargesTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, BlinkOnHitRules.BlinkDistanceKey, BlinkDistanceTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, BlinkOnHitRules.BlinkPierceKey, BlinkPierceTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, DeathWardSaveRules.OnLethalHealPctKey, OnLethalHealTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectApplyBuff, DeathWardSaveRules.OnLethalCooldownKey, OnLethalCooldownTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDamage, "stagger", StaggerTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDamage, "knockback", KnockbackTexts));
            list.Add(Show(ForgeFieldMetaTable.LayerEffectDamage, "hp_threshold", HpThresholdText));
            list.Add(Show(ForgeFieldMetaTable.LayerEffectDamage, "execute", ExecuteText));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectHealResource, "ratio", HealRatioTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectCleanse, "count", CleanseCountTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectAllyDamageShare, "ratio", AllyShareRatioTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectAllyDamageShare, "duration", AllyShareDurationTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDamageRedirect, "ratio", RedirectRatioTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDamageRedirect, "count", RedirectCountTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectDamageRedirect, "self_take_pct", RedirectSelfTakeTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectSummon, "count", SummonCountTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectSummon, "duration", SummonDurationTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectSummon, "scale", SummonScaleTexts));
            list.Add(ShowMany(ForgeFieldMetaTable.LayerEffectTeleportTargets, "count", TeleportCountTexts));

            // ---- 4) 引导 / 蓄力齐放 / 赋能窗口 / 反击窗口（既有 B21 顺序）----
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "duration", ChannelText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "drain_per_sec", ChannelDrainText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, SkillChannelCarrierRules.ChargeReleaseParamKey, ChargeReleaseText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "window_count", EmpowerWindowCountText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "window_time", EmpowerWindowTimeText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "hit_radius", EmpowerHitRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "bounce_count", EmpowerBounceCountText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "bounce_radius", EmpowerBounceRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "terrain_mult", EmpowerTerrainMultText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "homing", EmpowerHomingText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "window", ReactiveWindowText));
            list.Add(Show(ForgeFieldMetaTable.LayerTrigger, "charges", ReactiveChargesText));

            // ---- 5) 领域（persistent_zone）----
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "radius", ZoneRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "duration", ZoneDurationText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "tick_interval", ZoneTickIntervalText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "drain_spirit_pct", ZoneDrainSpiritText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "drain_hp_pct", ZoneDrainHpText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "drain_stamina_pct", ZoneDrainStaminaText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, ZoneFollowRules.ParamKey, ZoneFollowCasterText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryZone, "trigger_on_enter", ZoneTriggerOnEnterText));
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, GrowthDetailHideReason.MetaOrDesign,
                "开关型迁移隐藏标记键（v4 开关技靠它承载活性；非玩家可调参数，开关语义由自动描述句承担）"));

            // ---- 6) 连锁（chain_jump）----
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryChain, "count", ChainCountText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryChain, "radius", ChainRadiusText));

            // ---- 7) 目标层几何（既有顺序：半径范围 → 射程 → 长度 → 宽度，再补张角）----
            list.Add(Show(ForgeFieldMetaTable.LayerTarget, "radius", TargetRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerTarget, "range", TargetRangeText));
            list.Add(Show(ForgeFieldMetaTable.LayerTarget, "length", TargetLengthText));
            list.Add(Show(ForgeFieldMetaTable.LayerTarget, "width", TargetWidthText));
            list.Add(Show(ForgeFieldMetaTable.LayerTarget, "angle", TargetAngleText));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "kind", GrowthDetailHideReason.EnumChoice,
                "目标类型是枚举选择；半径/射程/张角等几何项与自动描述句已覆盖"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "sort_by", GrowthDetailHideReason.EnumChoice,
                "命中方式（优先打谁）是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "targeting_phase", GrowthDetailHideReason.EnumChoice,
                "选目标时机是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "over_range", GrowthDetailHideReason.EnumChoice,
                "超距行为是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "creature_filter", GrowthDetailHideReason.EnumChoice,
                "生物过滤是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "include_players", GrowthDetailHideReason.EnumChoice,
                "是否含玩家（PvP）是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "map_point", GrowthDetailHideReason.Flag,
                "地图远点释放是目标层开关（非数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "center", GrowthDetailHideReason.EnumChoice,
                "中心点是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTarget, "line_of_sight", GrowthDetailHideReason.Flag,
                "需要视线是目标层开关（非数值）"));

            // ---- 8) 投射物 ----
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "speed", ProjectileSpeedText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "count", ProjectileCountText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "hit_radius", ProjectileHitRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "splash_radius", ProjectileSplashRadiusText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "interval", ProjectileIntervalText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "pierce", ProjectilePierceText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "fall", ProjectileFallText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "spawn_height", ProjectileSpawnHeightText));
            list.Add(Show(ForgeFieldMetaTable.LayerDeliveryProjectile, "scale", ProjectileScaleText));
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryProjectile, "shape_kind", GrowthDetailHideReason.EnumChoice,
                "造型类别是枚举选择（造型名由自动描述句写明）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryProjectile, "shape", GrowthDetailHideReason.EnumChoice,
                "造型是枚举选择（造型名由自动描述句写明）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryProjectile, SkillChannelCarrierRules.GuideOrbitParamKey, GrowthDetailHideReason.Flag,
                "引导环绕是纯视觉开关（不影响数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryProjectile, SkillChannelCarrierRules.OrbitFacingParamKey, GrowthDetailHideReason.EnumChoice,
                "环绕朝向是纯视觉枚举选择"));

            // ---- 9) 被动条件 ----
            list.Add(Show(ForgeFieldMetaTable.LayerPassive, "hp_pct", PassiveHpPctText));

            // ---- 10) 其余不显示项（枚举 / 开关 / 段① 已列 / 零消费 / 元数据）----
            // trigger 层
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "kind", GrowthDetailHideReason.EnumChoice,
                "触发方式是枚举选择（赋能/引导/反击/瞬时由对应窗口项体现）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "drain_resource", GrowthDetailHideReason.MetaOrDesign,
                "隐藏自动字段：v3 只有根 spirit_drain_per_sec 一个载体 ⇒ 恒魂力"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "move_policy", GrowthDetailHideReason.EnumChoice,
                "移动限制是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "release_mode", GrowthDetailHideReason.EnumChoice,
                "引导结算方式是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "trigger_point", GrowthDetailHideReason.EnumChoice,
                "赋能触发点（命中/挥砍结束）是枚举选择"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "window_type", GrowthDetailHideReason.EnumChoice,
                "窗口模式是枚举选择（时间/次数由赋能窗口项体现）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerTrigger, "hit_timing", GrowthDetailHideReason.EnumChoice,
                "受击时机是枚举选择"));
            // delivery.common
            list.Add(Hide(ForgeFieldMetaTable.LayerDeliveryCommon, "kind", GrowthDetailHideReason.EnumChoice,
                "投送方式是枚举选择（几何/窗口项与形态徽章已覆盖）"));
            // effect.common
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectCommon, "kind", GrowthDetailHideReason.EnumChoice,
                "效果块类型是枚举选择（段① 用其中文标签显示属性/类别）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectCommon, "timing", GrowthDetailHideReason.EnumChoice,
                "效果块触发时机是枚举选择"));
            // effect.apply_buff（段① 已列 / 枚举）
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "stat", GrowthDetailHideReason.EnumChoice,
                "属性名是枚举选择（段① 用其中文属性标签显示数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "value", GrowthDetailHideReason.ScaledSectionOne,
                "随年份质量层缩放：段①「本槽生效数值」已列（带方向箭头）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "duration", GrowthDetailHideReason.ScaledSectionOne,
                "apply_buff 时长随年份质量层缩放：段① 已列"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "stat2", GrowthDetailHideReason.EnumChoice,
                "第二属性名是枚举选择（段① 用其中文属性标签显示数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "value2", GrowthDetailHideReason.ScaledSectionOne,
                "第二数值随年份质量层缩放：段① 已列"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, "radius", GrowthDetailHideReason.ScaledSectionOne,
                "扩散范围随年份范围层缩放：段① 已列（半径）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyBuff, DeathWardSaveRules.OnLethalCleanseKey, GrowthDetailHideReason.EnumChoice,
                "致死时清负面是枚举选择（驱散范围由自动描述句写明）"));
            // effect.damage（段① 已列 / 枚举）
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDamage, "scale", GrowthDetailHideReason.ScaledSectionOne,
                "伤害倍率随年份系数缩放：段①「伤害倍率」已列"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDamage, "type", GrowthDetailHideReason.EnumChoice,
                "伤害类型是枚举选择（自动描述句已写明）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDamage, "composition", GrowthDetailHideReason.EnumChoice,
                "伤害拆散是复合元素占比选择（非单一数值；自动描述句已写明各元素占比）"));
            // effect.apply_debuff
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyDebuff, "stat", GrowthDetailHideReason.EnumChoice,
                "减益类型是枚举选择（段① 用其中文标签显示幅度）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectApplyDebuff, "value", GrowthDetailHideReason.ScaledSectionOne,
                "减益幅度随年份质量层缩放：段① 已列（带方向箭头）"));
            // effect.dot
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDot, "scale", GrowthDetailHideReason.ScaledSectionOne,
                "持续伤害倍率随年份系数缩放：段①「持续伤害倍率」已列"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDot, "type", GrowthDetailHideReason.EnumChoice,
                "伤害类型是枚举选择（自动描述句已写明）"));
            // effect.heal_resource
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectHealResource, "resource", GrowthDetailHideReason.EnumChoice,
                "资源类型是枚举选择（自动描述句已写明回复哪种资源）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectHealResource, "amount", GrowthDetailHideReason.ScaledSectionOne,
                "固定回复量随年份质量层缩放：段①「治疗量」已列"));
            // effect.cleanse
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectCleanse, "type", GrowthDetailHideReason.EnumChoice,
                "驱散分类是枚举选择（自动描述句已写明清除哪类）"));
            // effect.ally_damage_share
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectAllyDamageShare, "radius", GrowthDetailHideReason.ScaledSectionOne,
                "范围半径随年份范围层缩放：段① 已列（半径）"));
            // effect.damage_redirect
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDamageRedirect, "radius", GrowthDetailHideReason.ScaledSectionOne,
                "范围半径随年份范围层缩放：段① 已列（半径）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectDamageRedirect, "redirect_mode", GrowthDetailHideReason.EnumChoice,
                "转给谁（敌人/建筑）是枚举选择（自动描述句已写明）"));
            // effect.summon
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectSummon, "unit", GrowthDetailHideReason.EnumChoice,
                "召唤单位是目录选择（自动描述句已写明召哪种）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectSummon, "formation", GrowthDetailHideReason.EnumChoice,
                "排布形态是枚举选择（自动描述句已写明）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectSummon, "radius", GrowthDetailHideReason.ScaledSectionOne,
                "散布半径随年份范围层缩放 ⇒ 归段①（本批不动段①；内置库无 summon 行，登记缺口）"));
            // effect.teleport_targets
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectTeleportTargets, "destination_mode", GrowthDetailHideReason.EnumChoice,
                "送到哪（近点/标记点）是枚举选择（自动描述句已写明）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerEffectTeleportTargets, "radius", GrowthDetailHideReason.ScaledSectionOne,
                "搜索范围随年份范围层缩放 ⇒ 归段①（本批不动段①；内置库无 teleport_targets 行，登记缺口）"));
            // passive
            list.Add(Hide(ForgeFieldMetaTable.LayerPassive, "trigger", GrowthDetailHideReason.EnumChoice,
                "被动生效条件是枚举选择（自动描述句的句首已写明触发时机）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerPassive, "effects.stat", GrowthDetailHideReason.EnumChoice,
                "被动词条属性名是枚举选择（段① 用其中文属性标签显示数值）"));
            list.Add(Hide(ForgeFieldMetaTable.LayerPassive, "effects.value", GrowthDetailHideReason.ScaledSectionOne,
                "被动效果数值随年份质量层缩放：段① 已列（按属性逐项）"));
            // 2026-12-23：光环「也给自己」开关（include_self 0/1）——非数值，不进详情文本
            list.Add(Hide(ForgeFieldMetaTable.LayerPassive, "include_self", GrowthDetailHideReason.Flag,
                "光环是否含自己是开关（非数值；自动描述句已写「也给自己」类语义不进成长详情）"));

            return list.ToArray();
        }

        private static GrowthDetailFieldRule Show(string layer, string field, Func<SkillDefV3, string> one)
        {
            return new GrowthDetailFieldRule(layer, field, true, GrowthDetailHideReason.None, "",
                def =>
                {
                    string text = one != null ? one(def) : "";
                    return string.IsNullOrEmpty(text) ? null : new List<string> { text };
                });
        }

        private static GrowthDetailFieldRule ShowMany(string layer, string field, Func<SkillDefV3, List<string>> many)
        {
            return new GrowthDetailFieldRule(layer, field, true, GrowthDetailHideReason.None, "", many);
        }

        private static GrowthDetailFieldRule Hide(string layer, string field, GrowthDetailHideReason reason, string reasonZh)
        {
            return new GrowthDetailFieldRule(layer, field, false, reason, reasonZh, null);
        }

        // ============================================================================================
        // 小工具（读参 / 格式化 / 去重）
        // ============================================================================================

        private static string F(float v) { return GrowthRoutePreviewRules.FormatFixed(v, 1); }

        private static string F2(float v) { return GrowthRoutePreviewRules.FormatFixed(v, 2); }

        private static void AddUnique(List<string> list, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!list.Contains(text)) list.Add(text);
        }

        private static string Raw(Dictionary<string, string> p, string key)
        {
            if (p == null || key == null) return "";
            string v;
            if (!p.TryGetValue(key, out v) || v == null) return "";
            return v.Trim();
        }

        private static bool TryNum(Dictionary<string, string> p, string key, out float value)
        {
            value = 0f;
            string raw = Raw(p, key);
            if (raw.Length == 0) return false;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            return true;
        }

        private static float Num(Dictionary<string, string> p, string key)
        {
            float v;
            return TryNum(p, key, out v) ? v : 0f;
        }

        private static bool IsOn(Dictionary<string, string> p, string key)
        {
            return string.Equals(Raw(p, key), "1", StringComparison.Ordinal);
        }

        private static List<SkillDefPayloadV3> AllPayloads(SkillDefV3 def)
        {
            var list = new List<SkillDefPayloadV3>();
            if (def == null) return list;
            if (def.Payloads != null) list.AddRange(def.Payloads);
            if (def.Empower != null && def.Empower.AttackPayload != null) list.Add(def.Empower.AttackPayload);
            return list;
        }

        private static List<string> One(string text)
        {
            var list = new List<string>();
            AddUnique(list, text);
            return list;
        }

        /// <summary>百分比标签：ParamKey 自带尾 `%` 的标签里去掉尾 `%`，再拼「 数值%」（不出现「%%」）。</summary>
        private static string PctItem(string paramKey, float value)
        {
            string label = SkillForgeFieldLabels.ParamKey(paramKey);
            if (label.EndsWith("%", StringComparison.Ordinal)) label = label.Substring(0, label.Length - 1);
            return label + " " + F(value) + "%";
        }

        /// <summary>秒数标签：ParamKey 自带尾「秒」的标签里去掉尾「秒」，再拼「 数值 秒」（不出现「秒 60 秒」）。</summary>
        private static string SecondsItem(string paramKey, float value)
        {
            string label = SkillForgeFieldLabels.ParamKey(paramKey);
            if (label.EndsWith("秒", StringComparison.Ordinal)) label = label.Substring(0, label.Length - 1);
            return label + " " + F(value) + SecondsSuffixZh;
        }

        // ============================================================================================
        // common 层取值
        // ============================================================================================

        private static string CostItemText(SkillDefV3 def)
        {
            SkillDefCostItemV3 item = def != null ? def.CostItem : null;
            if (item == null) return "";
            string prefab = (item.Prefab ?? "").Trim();
            if (prefab.Length == 0 || item.Count <= 0) return "";
            return SkillForgeFieldLabels.Field("cost_item") + " " + prefab + "×" + item.Count.ToString(CultureInfo.InvariantCulture);
        }

        private static string BoostText(SkillDefV3 def)
        {
            if (def == null || !SkillBoostRules.IsActive(def)) return "";
            return SkillBoostRules.Describe(def);
        }

        // ============================================================================================
        // effect.dash 层取值
        // ============================================================================================

        private static string DashDistanceText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.DashMove) return "";
            float distance = Num(def.DeliveryParams, "distance");
            return distance > 0f ? DashDistancePrefixZh + F(distance) + MeterSuffixZh : "";
        }

        private static string DashSpeedText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.DashMove) return "";
            float speed = Num(def.DeliveryParams, "speed");
            return speed > 0f ? DashSpeedPrefixZh + F(speed) : "";
        }

        // ============================================================================================
        // payload 层取值
        // ============================================================================================

        private static List<string> DebuffDurationTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.ApplyDebuff) continue;
                float dur;
                if (!TryNum(p.Params, "duration", out dur) || dur <= 0f) continue;
                string stat = Raw(p.Params, "stat");
                string label = stat.Length > 0 ? SkillForgeFieldLabels.Stat(stat) : "";
                AddUnique(list, label.Length > 0
                    ? label + " " + UnscaledDurationPrefixZh + F(dur) + UnscaledDurationSuffixZh
                    : UnscaledDurationPrefixZh + F(dur) + UnscaledDurationSuffixZh);
            }
            return list;
        }

        private static List<string> DotDurationTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Dot) continue;
                float dur;
                if (!TryNum(p.Params, "duration", out dur) || dur <= 0f) continue;
                AddUnique(list, UnscaledDurationPrefixZh + F(dur) + UnscaledDurationSuffixZh);
            }
            return list;
        }

        private static List<string> MaxStacksTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                AddUnique(list, SkillForgeDescription.MaxStacksZh(p));
            }
            return list;
        }

        private static List<string> AttackChargesTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                int charges = SkillForgeDescription.AttackCharges(payloads[i]);
                if (charges > 0) AddUnique(list, AttackChargesPrefixZh + charges.ToString(CultureInfo.InvariantCulture) + AttackChargesSuffixZh);
            }
            return list;
        }

        private static bool IsHitImmuneBuff(SkillDefPayloadV3 p)
        {
            return p != null && p.Kind == SkillPayloadKind.ApplyBuff
                && string.Equals(Raw(p.Params, "stat"), BlinkOnHitRules.HitImmuneWireName, StringComparison.Ordinal);
        }

        private static bool IsDeathWardBuff(SkillDefPayloadV3 p)
        {
            return p != null && p.Kind == SkillPayloadKind.ApplyBuff
                && string.Equals(Raw(p.Params, "stat"), SkillBuffVocabulary.ToWire(StatusStat.DeathWard), StringComparison.Ordinal);
        }

        private static List<string> BlinkDistanceTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                if (!IsHitImmuneBuff(payloads[i])) continue;
                float d;
                if (!TryNum(payloads[i].Params, BlinkOnHitRules.BlinkDistanceKey, out d) || d <= 0f) continue;
                AddUnique(list, SkillForgeFieldLabels.ParamKey(BlinkOnHitRules.BlinkDistanceKey) + " " + F(d) + MeterSuffixZh);
            }
            return list;
        }

        private static List<string> BlinkPierceTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                if (!IsHitImmuneBuff(payloads[i])) continue;
                if (!IsOn(payloads[i].Params, BlinkOnHitRules.BlinkPierceKey)) continue;
                AddUnique(list, SkillForgeFieldLabels.ParamKey(BlinkOnHitRules.BlinkPierceKey));
            }
            return list;
        }

        private static List<string> OnLethalHealTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                if (!IsDeathWardBuff(payloads[i])) continue;
                float v;
                if (!TryNum(payloads[i].Params, DeathWardSaveRules.OnLethalHealPctKey, out v) || v <= 0f) continue;
                AddUnique(list, HealPctPrefixZh + F(v) + "%");
            }
            return list;
        }

        private static List<string> OnLethalCooldownTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                if (!IsDeathWardBuff(payloads[i])) continue;
                float v;
                if (!TryNum(payloads[i].Params, DeathWardSaveRules.OnLethalCooldownKey, out v) || v <= 0f) continue;
                AddUnique(list, LethalCooldownPrefixZh + F(v) + SecondsSuffixZh);
            }
            return list;
        }

        private static List<string> StaggerTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Damage) continue;
                float v;
                // 与描述层同口径（SkillForgeDescription.AppendHitExtras）：stagger=1 是中性、≤1 不出句
                if (!TryNum(p.Params, "stagger", out v) || v <= 1f) continue;
                AddUnique(list, StaggerPrefixZh + F2(v));
            }
            return list;
        }

        private static List<string> KnockbackTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Damage) continue;
                float v;
                if (!TryNum(p.Params, "knockback", out v) || v <= 0f) continue;
                AddUnique(list, KnockbackPrefixZh + F2(v));
            }
            return list;
        }

        private static string ExecuteText(SkillDefV3 def)
        {
            SkillDefFinisherWindowV3 w = def != null ? def.FinisherWindow : null;
            if (w == null || !w.Enabled || !w.Execute) return "";
            return ExecuteLabelZh;
        }

        private static string HpThresholdText(SkillDefV3 def)
        {
            SkillDefFinisherWindowV3 w = def != null ? def.FinisherWindow : null;
            if (w == null || !w.Enabled) return "";
            float hp = w.HpThreshold;
            if (float.IsNaN(hp) || float.IsInfinity(hp) || hp <= 0f) return "";
            // 与描述层同口径（FinisherHpText）：0..1 是比例写法 ×100；1..100 视为已写百分比
            float pct = hp <= 1f ? hp * 100f : hp;
            return HpThresholdPrefixZh + F(pct) + "%";
        }

        private static List<string> HealRatioTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.HealResource) continue;
                float r;
                if (!TryNum(p.Params, "ratio", out r) || r <= 0f) continue;
                AddUnique(list, HealExtraPctPrefixZh + F(r * 100f) + "%");
            }
            return list;
        }

        private static List<string> CleanseCountTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Cleanse) continue;
                int n = (int)Math.Round(Num(p.Params, "count"), MidpointRounding.AwayFromZero);
                if (n <= 0) continue;
                AddUnique(list, CleanseCountPrefixZh + n.ToString(CultureInfo.InvariantCulture) + CleanseCountSuffixZh);
            }
            return list;
        }

        private static List<string> AllyShareRatioTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.AllyDamageShare) continue;
                float r;
                if (!TryNum(p.Params, "ratio", out r) || r <= 0f) continue;
                AddUnique(list, AllyShareRatioPrefixZh + F(r * 100f) + "%");
            }
            return list;
        }

        private static List<string> AllyShareDurationTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.AllyDamageShare) continue;
                float d;
                if (!TryNum(p.Params, "duration", out d) || d <= 0f) continue;
                AddUnique(list, UnscaledDurationPrefixZh + F(d) + UnscaledDurationSuffixZh);
            }
            return list;
        }

        private static List<string> RedirectRatioTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.DamageRedirect) continue;
                RedirectParams parsed;
                string error;
                if (!RedirectParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out parsed, out error)) continue;
                if (!HasKey(p, DamageRedirectRules.RatioKey)) continue;
                if (parsed.Ratio <= 0f) continue;
                AddUnique(list, RedirectRatioPrefixZh + F(parsed.Ratio * 100f) + "%");
            }
            return list;
        }

        private static List<string> RedirectCountTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.DamageRedirect) continue;
                RedirectParams parsed;
                string error;
                if (!RedirectParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out parsed, out error)) continue;
                if (!HasKey(p, "count") || parsed.Count <= 0) continue;
                AddUnique(list, RedirectCountPrefixZh + parsed.Count.ToString(CultureInfo.InvariantCulture) + RedirectCountSuffixZh);
            }
            return list;
        }

        private static List<string> RedirectSelfTakeTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.DamageRedirect) continue;
                RedirectParams parsed;
                string error;
                if (!RedirectParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out parsed, out error)) continue;
                if (parsed.SelfTakePct <= 0f) continue;
                AddUnique(list, RedirectSelfTakePrefixZh + F(parsed.SelfTakePct * 100f) + "%");
            }
            return list;
        }

        private static bool HasKey(SkillDefPayloadV3 p, string key)
        {
            return p != null && p.Params != null && p.Params.ContainsKey(key) && Raw(p.Params, key).Length > 0;
        }

        private static SummonParams ParseSummon(SkillDefPayloadV3 p)
        {
            SummonParams summon;
            string error;
            SummonParams.TryParse(SkillParamMap.FromDictionary(p != null ? p.Params : null, ""), out summon, out error);
            return summon;
        }

        private static List<string> SummonCountTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Summon) continue;
                SummonParams summon = ParseSummon(p);
                if (!summon.HasCount) continue;
                AddUnique(list, SummonCountPrefixZh + summon.EffectiveCount.ToString(CultureInfo.InvariantCulture) + SummonCountSuffixZh);
            }
            return list;
        }

        private static List<string> SummonDurationTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Summon) continue;
                SummonParams summon = ParseSummon(p);
                if (!summon.HasLifetime) continue;
                // 与描述层同源：真单位走工坊域（6~30 秒），幻影/回落域走 6~8 秒
                float ttl = summon.HasUnit ? summon.EffectiveLifetimeWorkshop : summon.EffectiveLifetime;
                AddUnique(list, SummonDurationPrefixZh + F(ttl) + SecondsSuffixZh);
            }
            return list;
        }

        private static List<string> SummonScaleTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Summon) continue;
                SummonParams summon = ParseSummon(p);
                if (!summon.HasScale) continue;
                float scale = summon.EffectiveScale;
                if (Math.Abs(scale - 1f) <= 0.001f) continue;
                AddUnique(list, SummonScalePrefixZh + F2(scale) + SummonScaleSuffixZh);
            }
            return list;
        }

        private static List<string> TeleportCountTexts(SkillDefV3 def)
        {
            var list = new List<string>();
            List<SkillDefPayloadV3> payloads = AllPayloads(def);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.TeleportTargets) continue;
                float v;
                if (!TryNum(p.Params, "count", out v) || v <= 0f) continue;
                AddUnique(list, TeleportCountPrefixZh + ((int)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture) + TeleportCountSuffixZh);
            }
            return list;
        }

        // ============================================================================================
        // trigger 层取值（引导 / 赋能窗口 / 反击窗口）
        // ============================================================================================

        private static string ChannelText(SkillDefV3 def)
        {
            if (def == null) return "";
            if (def.Delivery != SkillDelivery.ChannelHold && !SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams)) return "";
            return SkillForgeDescription.ChannelDurationText(def);
        }

        private static string ChannelDrainText(SkillDefV3 def)
        {
            if (def == null) return "";
            if (def.Delivery != SkillDelivery.ChannelHold && !SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams)) return "";
            string full = SkillForgeDescription.ChannelDurationText(def);
            if (full.Length > 0) return full;   // 与 trigger.duration 合成同一行（去重后只出一次）
            if (def.SpiritDrainPerSec > 0f) return "每秒消耗 " + F(def.SpiritDrainPerSec) + " 魂力";
            return "";
        }

        private static string ChargeReleaseText(SkillDefV3 def)
        {
            if (def == null || !SkillChannelCarrierRules.IsChargeReleaseOn(def.DeliveryParams)) return "";
            return SkillForgeFieldLabels.ParamKey(SkillChannelCarrierRules.ChargeReleaseParamKey);
        }

        private static bool TryEmpowerSpec(SkillDefV3 def, out SkillEmpowerSpec spec)
        {
            spec = default(SkillEmpowerSpec);
            if (def == null || def.Delivery != SkillDelivery.Empower || def.Empower == null) return false;
            spec = SkillEmpowerRules.Resolve(def.Empower);
            return spec.Enabled;
        }

        private static string EmpowerWindowCountText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (!spec.CountLimited || spec.WindowCount <= 0) return "";
            return EmpowerWindowPrefixZh + spec.WindowCount.ToString(CultureInfo.InvariantCulture) + ChargesSuffixZh;
        }

        private static string EmpowerWindowTimeText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (!spec.TimeLimited || spec.WindowTime <= 0f) return "";
            return EmpowerWindowPrefixZh + F(spec.WindowTime) + SecondsSuffixZh;
        }

        private static string EmpowerHitRadiusText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (spec.HitRadius <= 0f) return "";
            return EmpowerHitRadiusPrefixZh + F(spec.HitRadius) + MeterSuffixZh;
        }

        private static string EmpowerBounceCountText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (spec.BounceCount <= 0) return "";
            return BounceCountPrefixZh + spec.BounceCount.ToString(CultureInfo.InvariantCulture) + ChargesSuffixZh;
        }

        private static string EmpowerBounceRadiusText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (spec.BounceRadius <= 0f) return "";
            return BounceRadiusPrefixZh + F(spec.BounceRadius) + MeterSuffixZh;
        }

        private static string EmpowerTerrainMultText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (spec.TerrainMult <= 1f) return "";
            return TerrainMultPrefixZh + F2(spec.TerrainMult);
        }

        private static string EmpowerHomingText(SkillDefV3 def)
        {
            SkillEmpowerSpec spec;
            if (!TryEmpowerSpec(def, out spec)) return "";
            if (spec.Homing <= 0f) return "";
            return HomingPrefixZh + F2(spec.Homing) + HomingSuffixZh;
        }

        private static string ReactiveWindowText(SkillDefV3 def)
        {
            if (def == null) return "";
            Dictionary<string, string> dp = def.DeliveryParams;
            if (!SkillReactiveRules.IsReactiveRow(def.Delivery, dp)) return "";
            float window;
            if (!TryNum(dp, "window", out window)) return "";
            return ReactiveWindowPrefixZh + F(SkillReactiveRules.SanitizeWindow(window)) + SecondsSuffixZh;
        }

        private static string ReactiveChargesText(SkillDefV3 def)
        {
            if (def == null) return "";
            Dictionary<string, string> dp = def.DeliveryParams;
            if (!SkillReactiveRules.IsReactiveRow(def.Delivery, dp)) return "";
            if (Raw(dp, "charges").Length == 0) return "";
            int chargeCount = (int)Math.Round(Num(dp, "charges"), MidpointRounding.AwayFromZero);
            if (chargeCount <= 0) chargeCount = 1;
            return ReactiveChargesPrefixZh + chargeCount.ToString(CultureInfo.InvariantCulture) + ChargesSuffixZh;
        }

        // ============================================================================================
        // delivery.zone / delivery.chain 层取值
        // ============================================================================================

        private static string ZoneRadiusText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            return ZoneRadiusPrefixZh + F(SkillForgeDescription.ZoneRadius(def)) + MeterSuffixZh;
        }

        private static string ZoneDurationText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            float d = Num(def.DeliveryParams, "duration");
            return d > 0f ? ZoneDurationPrefixZh + F(d) + SecondsSuffixZh : "";
        }

        private static string ZoneTickIntervalText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            float raw;
            if (!TryNum(def.DeliveryParams, "tick_interval", out raw)) return "";
            float effective = SkillZoneTimingRules.ResolveTickInterval(raw);
            if (Math.Abs(effective - 1f) <= 1e-4f) return "";   // 缺省 1 秒不出句（同自动描述层口径）
            return ZoneTickPrefixZh + F(effective) + SecondsSuffixZh;
        }

        private static string ZoneDrainText(SkillDefV3 def, string key)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            float v;
            if (!TryNum(def.DeliveryParams, key, out v) || v <= 0f) return "";
            return PctItem(key, v);
        }

        private static string ZoneDrainSpiritText(SkillDefV3 def) { return ZoneDrainText(def, "drain_spirit_pct"); }

        private static string ZoneDrainHpText(SkillDefV3 def) { return ZoneDrainText(def, "drain_hp_pct"); }

        private static string ZoneDrainStaminaText(SkillDefV3 def) { return ZoneDrainText(def, "drain_stamina_pct"); }

        private static string ZoneFollowCasterText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            if (!ZoneFollowRules.IsFollowOn(def.DeliveryParams)) return "";
            return FollowCasterLabelZh;
        }

        private static string ZoneTriggerOnEnterText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.PersistentZone) return "";
            if (!IsOn(def.DeliveryParams, "trigger_on_enter")) return "";
            return TriggerOnEnterLabelZh;
        }

        private static string ChainCountText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.ChainJump) return "";
            float v;
            if (!TryNum(def.DeliveryParams, "count", out v)) return "";
            int n = (int)Math.Round(v, MidpointRounding.AwayFromZero);
            if (n <= 1) return "";
            return ChainCountPrefixZh + n.ToString(CultureInfo.InvariantCulture);
        }

        private static string ChainRadiusText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.ChainJump) return "";
            float v = Num(def.DeliveryParams, "radius");
            return v > 0f ? ChainRadiusPrefixZh + F(v) + MeterSuffixZh : "";
        }

        // ============================================================================================
        // target 层几何（与 B21 同口径：赋能行不列目标层几何；领域行半径归区域半径）
        // ============================================================================================

        private static bool TargetGeometryVisible(SkillDefV3 def, bool skipZone)
        {
            if (def == null) return false;
            if (def.Delivery == SkillDelivery.Empower) return false;   // 赋能行的目标层几何是迁移草稿残留、运行期不读
            if (skipZone && def.Delivery == SkillDelivery.PersistentZone) return false;
            return true;
        }

        private static string TargetRadiusText(SkillDefV3 def)
        {
            if (!TargetGeometryVisible(def, true)) return "";
            float v = Num(def.TargetParams, "radius");
            return v > 0f ? TargetRadiusPrefixZh + F(v) + MeterSuffixZh : "";
        }

        private static string TargetRangeText(SkillDefV3 def)
        {
            if (!TargetGeometryVisible(def, false)) return "";
            float v = Num(def.TargetParams, "range");
            return v > 0f ? SkillForgeFieldLabels.ParamKey("range") + " " + F(v) + MeterSuffixZh : "";
        }

        private static string TargetLengthText(SkillDefV3 def)
        {
            if (!TargetGeometryVisible(def, true)) return "";
            float v = Num(def.TargetParams, "length");
            return v > 0f ? SkillForgeFieldLabels.ParamKey("length") + " " + F(v) + MeterSuffixZh : "";
        }

        private static string TargetWidthText(SkillDefV3 def)
        {
            if (!TargetGeometryVisible(def, true)) return "";
            float v = Num(def.TargetParams, "width");
            return v > 0f ? SkillForgeFieldLabels.ParamKey("width") + " " + F(v) + MeterSuffixZh : "";
        }

        private static string TargetAngleText(SkillDefV3 def)
        {
            if (!TargetGeometryVisible(def, true)) return "";
            float v = Num(def.TargetParams, "angle");
            return v > 0f ? AnglePrefixZh + F(v) + AngleSuffixZh : "";
        }

        // ============================================================================================
        // delivery.projectile 层取值
        // ============================================================================================

        private static string ProjectileSpeedText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float speed;
            if (!TryNum(def.DeliveryParams, "speed", out speed) || speed <= 0f) return "";
            return FlightSpeedPrefixZh + F(SkillVolleyLayoutRules.ResolveSpeed(speed));
        }

        private static string ProjectileCountText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            int count = (int)Math.Round(Num(def.DeliveryParams, "count"), MidpointRounding.AwayFromZero);
            if (count <= 1) return "";
            return VolleyCountPrefixZh + count.ToString(CultureInfo.InvariantCulture) + VolleyCountSuffixZh;
        }

        private static string ProjectileHitRadiusText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float v = Num(def.DeliveryParams, "hit_radius");
            return v > 0f ? SkillForgeFieldLabels.ParamKey("hit_radius") + " " + F(v) + MeterSuffixZh : "";
        }

        private static string ProjectileSplashRadiusText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float v = Num(def.DeliveryParams, "splash_radius");
            return v > 0f ? SkillForgeFieldLabels.ParamKey("splash_radius") + " " + F(v) + MeterSuffixZh : "";
        }

        private static string ProjectileIntervalText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float v;
            if (!TryNum(def.DeliveryParams, "interval", out v) || v <= 0f) return "";
            return ProjectileIntervalPrefixZh + F(v) + SecondsSuffixZh;
        }

        private static string ProjectilePierceText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            return IsOn(def.DeliveryParams, "pierce") ? PierceLabelZh : "";
        }

        private static string ProjectileFallText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            return IsOn(def.DeliveryParams, "fall") ? FallLabelZh : "";
        }

        private static string ProjectileSpawnHeightText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float v = Num(def.DeliveryParams, "spawn_height");
            return v > 0f ? SpawnHeightPrefixZh + F(v) + MeterSuffixZh : "";
        }

        private static string ProjectileScaleText(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Projectile) return "";
            float raw;
            if (!TryNum(def.DeliveryParams, "weapon_scale", out raw) || raw <= 0f) return "";
            float scale = SkillProjectileExtras.ResolveWeaponScale(raw);
            if (Math.Abs(scale - 1f) <= 1e-4f) return "";
            return ModelScalePrefixZh + F2(scale) + ModelScaleSuffixZh;
        }

        // ============================================================================================
        // passive 层取值
        // ============================================================================================

        private static string PassiveHpPctText(SkillDefV3 def)
        {
            if (def == null) return "";
            float v;
            if (!TryNum(def.PassiveCondition, "hp_pct", out v) || v <= 0f) return "";
            return PassiveHpBelowPrefixZh + F(v) + "%";
        }
    }
}
