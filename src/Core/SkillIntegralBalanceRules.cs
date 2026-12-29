using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 积分数值配置批 · b Core 层（spec-forge-ui-integral-2026-12-10 §19 四 / §20 E5+E7+E11）
    //
    // 本文件是「面板积分平衡页」的**纯规则层**：行清单 / 标签 / 单位 / 步长 / 值域 / 显示格式 /
    // 派生标签 / 分组分母 / 文案（尾句与上下界原因）。零 Unity、零 BepInEx、零 cfg 写——宿主只负责
    // 「按这里给的行去读 cfg、写 cfg、上屏」。
    //
    // 为什么要有这一层（与 SkillForgeLimitRules 同一纪律）：
    //   · 面板跑在 Unity 进程里，xUnit 进不去 ⇒ 行数、单位、步长、值域写死在面板里就只剩源码字面量可锁；
    //   · 治理帽 9 项 / 额度 5 项 / 分母 54 键，**三份清单必须各只有一份**，否则「改了 UI 忘了改校验」；
    //   · 超帽尾句与上下界原因属**事实**，单源在 Core ⇒ 面板禁自拼（spec §20 E5/E11 明文红线）。
    //
    // 与相邻单源的关系（禁在本文件另立第二份数字）：
    //   · 治理帽**当前值** ⇒ 入参 SkillGovernanceLimitValues（宿主 Limits() 现读 cfg 的同一实例）；
    //   · 超帽尾句        ⇒ SkillForgeLimitRules.RuntimeEffectiveClause（TailOf 的「运行期按 X 生效」同源）；
    //   · 额度公式        ⇒ SkillForgeIntegralRules.QuotaBreakdown（不抄系数）；
    //   · 预设档名/档表   ⇒ SkillIntegralPresets（不抄宽松/标准/严格的名字）；
    //   · 分母真绑定判据  ⇒ SkillIntegralPresets.HasBoundDenominator（与预设一键套用的写面**同源**，
    //                        否则「套用写了 54 键、面板只显示 52 键」这种漂移没人能发现）；
    //   · 分组中文名      ⇒ ForgeStatVocabulary.GroupLabel（分组枚举的唯一真源在那边）。
    // ============================================================================================

    /// <summary>
    /// 治理帽 9 项的**面板语义槽**（数值配置批 b · spec §19 一/§20 E10 实为 9 项：hp 单/群各一）。
    /// <para>声明序 = 面板显示序；每项对应一条房主锁 cfg 键（宿主 Switch 到具体 ConfigEntry，本层不碰 cfg）。</para>
    /// </summary>
    public enum SkillBalanceLimit
    {
        /// <summary>伤害倍率上限（wire <c>dmg_scale</c>；cfg [治理-参数钳制] 伤害倍率上限）。</summary>
        DmgScale = 0,

        /// <summary>范围半径上限·米（四处半径共用同一帽）。</summary>
        Radius,

        /// <summary>单次召唤数量上限。</summary>
        SummonCount,

        /// <summary>单次投射物数量上限。</summary>
        ProjectileCount,

        /// <summary>敌军传送距离上限·米。</summary>
        EnemyTeleportMeters,

        /// <summary>友军传送距离上限·米。</summary>
        FriendlyTeleportMeters,

        /// <summary>引导时长上限·秒。</summary>
        ChannelSeconds,

        /// <summary>单体形态处决线（hp_threshold）上限·比例。</summary>
        FinisherHpSingle,

        /// <summary>群体形态处决线（hp_threshold）上限·比例。</summary>
        FinisherHpGroup,
    }

    /// <summary>
    /// 一行治理帽的面板元数据：标签 / 单位 / 值域 / 步长 / 是否整数槽 / 关联的
    /// <see cref="SkillForgeLimitRules"/> 语义槽（超帽尾句单源）。
    /// </summary>
    public sealed class SkillBalanceLimitSpec
    {
        public SkillBalanceLimitSpec(SkillBalanceLimit field, string label, string unit,
                                     float min, float max, float step, bool integerOnly, string limitField)
        {
            Field = field;
            Label = label ?? "";
            Unit = unit ?? "";
            Min = min;
            Max = max;
            Step = step;
            IntegerOnly = integerOnly;
            LimitField = limitField ?? "";
        }

        /// <summary>本行对应的语义槽。</summary>
        public SkillBalanceLimit Field { get; }

        /// <summary>面板行标签（中文，含量纲说明）。</summary>
        public string Label { get; }

        /// <summary>值的单位后缀（已带前导空格，如 <c>" 米"</c>；比例类带 <c>"（比例）"</c>）。</summary>
        public string Unit { get; }

        /// <summary>滑条/步进下界（**写门自己的下限**，不是治理语义：这里只是「别让人填到没意义的值」）。</summary>
        public float Min { get; }

        /// <summary>滑条/步进上界（面板自身的安全顶：防止手抖把帽改成 1e6 之后整服无上限）。</summary>
        public float Max { get; }

        /// <summary>一次 +/− 的步长。</summary>
        public float Step { get; }

        /// <summary>true = 整数值域（召唤数 / 投射物数）：显示与写回都取整，与写门 int.TryParse 同口径。</summary>
        public bool IntegerOnly { get; }

        /// <summary>关联的 <see cref="SkillForgeLimitRules"/> 语义槽（处决线两行共用 <c>hp_threshold</c> 槽）。</summary>
        public string LimitField { get; }
    }

    /// <summary>
    /// 积分额度（含全局主倍率）的**面板语义槽**（4 额度键 + 1 主倍率 = 5 行；spec §19 三）。
    /// </summary>
    public enum SkillBalanceQuota
    {
        /// <summary>基础分（cfg integral_basic_score；0 合法；2026-12-22 起缺省 8）。</summary>
        BasicScore = 0,

        /// <summary>正常年份基数（= T 的系数；cfg integral_normal_year_base；必须 &gt; 0；2026-12-22 起缺省 6.5）。</summary>
        NormalYearQuotaBase,

        /// <summary>超限基数（cfg integral_over_quota_base；0 合法）。</summary>
        OverQuotaBase,

        /// <summary>档位权重缩放（cfg integral_over_quota_weight_scale；0 合法，1 = 现役口径）。</summary>
        OverQuotaWeightScale,

        /// <summary>全局技能伤害主倍率（cfg [治理-参数钳制] 技能伤害主倍率；乘所有技能伤害，**不计积分**）。</summary>
        GlobalDamageMultiplier,
    }

    /// <summary>一行积分额度/主倍率的面板元数据（值域 + 步长 + 格式）。</summary>
    public sealed class SkillBalanceQuotaSpec
    {
        public SkillBalanceQuotaSpec(SkillBalanceQuota field, string label, float min, float max, float step)
        {
            Field = field;
            Label = label ?? "";
            Min = min;
            Max = max;
            Step = step;
        }

        public SkillBalanceQuota Field { get; }
        public string Label { get; }
        public float Min { get; }
        public float Max { get; }
        public float Step { get; }
    }

    /// <summary>一条可调分母（wire + 中文标签 + 出厂分母）；面板按分组折叠渲染。</summary>
    public sealed class SkillBalanceDenominatorRow
    {
        public SkillBalanceDenominatorRow(string wire, string label, float coreDefault)
        {
            Wire = wire ?? "";
            Label = label ?? "";
            CoreDefault = coreDefault;
        }

        /// <summary>cfg 键名（= 属性 wire，与宿主 <c>BindIntegralDenominators</c> 逐字一致）。</summary>
        public string Wire { get; }

        /// <summary>中文标签（真源 = <see cref="ForgeStatVocabulary"/> 的 Label）。</summary>
        public string Label { get; }

        /// <summary>出厂分母（未注入 / 脏值回落值；引擎口径在 <see cref="SkillForgeIntegralRules.Denominator"/>）。</summary>
        public float CoreDefault { get; }
    }

    /// <summary>
    /// 平衡面板「被动费率」区的一行（批 5 新区，**不走 <see cref="SkillIntegralBalanceRules.DenominatorRows"/>**）。
    /// <para>为何必须新区：分母是「主动属性计价的分母（越小越贵）」，被动费率是「每单位属性值多少分」——
    /// 两者语义相反、键集不同（分母 54 键 / 被动费率 35 槽）、可写面向不同 cfg 段（治理-积分分母 / 治理-被动费率），
    /// 并在一起会让人拿分母去改被动价。零共用 = 零误操作。</para>
    /// </summary>
    public sealed class SkillBalancePassiveRateRow
    {
        public SkillBalancePassiveRateRow(string wire, string label, float coreRate, float effectiveRate, float doseMaxBuiltin)
        {
            Wire = wire ?? "";
            Label = label ?? "";
            CoreRate = coreRate;
            EffectiveRate = effectiveRate;
            DoseMaxBuiltin = doseMaxBuiltin;
        }

        /// <summary>cfg 键名（= 费率行规范 wire，与宿主 <c>BindPassiveRates</c> 逐字一致）。</summary>
        public string Wire { get; }

        /// <summary>中文标签（真源 = <see cref="ForgeStatVocabulary.LabelOf"/>）。</summary>
        public string Label { get; }

        /// <summary>表值（α=1.00 校准；<see cref="PassiveEffectRates.DefaultRate"/>）。</summary>
        public float CoreRate { get; }

        /// <summary>当前生效费率（含 cfg 覆盖与 α；<see cref="PassiveEffectRates.Rate(string)"/>）。</summary>
        public float EffectiveRate { get; }

        /// <summary>内置最大用量（校准锚，只作说明）。</summary>
        public float DoseMaxBuiltin { get; }
    }

    /// <summary>面板积分平衡页的规则单源（纯数据 + 纯函数）。</summary>
    public static class SkillIntegralBalanceRules
    {
        // ============================================================================================
        // 一、治理帽 9 行
        // ============================================================================================

        private static readonly SkillBalanceLimitSpec[] s_limitRows =
        {
            // 值域说明（**面板安全顶，不是治理语义**）：帽是「天花板的天花板」，允许服主放宽到下面这些数，
            // 再往上就没有「治理」意义了（100 倍伤害 / 200 米半径 / 1 小时引导）。
            new SkillBalanceLimitSpec(SkillBalanceLimit.DmgScale, "伤害倍率上限（dmg_scale）", "", 0.5f, 100f, 0.5f, false,
                SkillForgeLimitRules.FieldDmgScale),
            new SkillBalanceLimitSpec(SkillBalanceLimit.Radius, "范围半径上限（四处半径）", " 米", 1f, 200f, 1f, false,
                SkillForgeLimitRules.FieldRadius),
            new SkillBalanceLimitSpec(SkillBalanceLimit.SummonCount, "召唤数量上限（单次）", " 只", 1f, 20f, 1f, true,
                SkillForgeLimitRules.FieldSummonCount),
            new SkillBalanceLimitSpec(SkillBalanceLimit.ProjectileCount, "投射物数量上限（单次）", " 发", 1f, 50f, 1f, true,
                SkillForgeLimitRules.FieldProjectileCount),
            new SkillBalanceLimitSpec(SkillBalanceLimit.EnemyTeleportMeters, "敌军传送距离上限", " 米", 1f, 100f, 1f, false,
                SkillForgeLimitRules.FieldEnemyTeleport),
            new SkillBalanceLimitSpec(SkillBalanceLimit.FriendlyTeleportMeters, "友军传送距离上限", " 米", 1f, 100f, 1f, false,
                SkillForgeLimitRules.FieldFriendlyTeleport),
            new SkillBalanceLimitSpec(SkillBalanceLimit.ChannelSeconds, "引导时长上限", " 秒", 1f, 3600f, 30f, false,
                SkillForgeLimitRules.FieldChannelSeconds),
            // 处决线两行的值域是**比例全值域 0..1**（spec §20 E2 已把 meta max 抬到 1.0）；0 = 禁用该档处决线，合法。
            new SkillBalanceLimitSpec(SkillBalanceLimit.FinisherHpSingle, "单体处决线上限（hp_threshold）", "（比例，0 = 禁用）",
                0f, 1f, 0.05f, false, SkillForgeLimitRules.FieldFinisherHpThreshold),
            new SkillBalanceLimitSpec(SkillBalanceLimit.FinisherHpGroup, "群体处决线上限（hp_threshold）", "（比例，0 = 禁用）",
                0f, 1f, 0.05f, false, SkillForgeLimitRules.FieldFinisherHpThreshold),
        };

        /// <summary>治理帽 9 行（声明序 = 面板显示序）。</summary>
        public static IReadOnlyList<SkillBalanceLimitSpec> LimitRows { get { return s_limitRows; } }

        /// <summary>治理帽行数（9；xUnit 锁这条数，改行必同批改测试与面板）。</summary>
        public static int LimitRowCount { get { return s_limitRows.Length; } }

        /// <summary>按语义槽取行元数据（未知槽 ⇒ null）。</summary>
        public static SkillBalanceLimitSpec LimitSpec(SkillBalanceLimit field)
        {
            for (int i = 0; i < s_limitRows.Length; i++)
            {
                if (s_limitRows[i].Field == field) return s_limitRows[i];
            }
            return null;
        }

        /// <summary>
        /// 读当前生效的帽值（**只从入参实例读**，不碰 cfg、不读常量）：宿主传
        /// <c>SkillGovernanceConfig.Limits()</c>，面板传同一实例 ⇒ 面板显示值与写门/运行期钳制同源。
        /// </summary>
        public static float ReadLimit(SkillBalanceLimit field, SkillGovernanceLimitValues limits)
        {
            SkillGovernanceLimitValues v = limits ?? SkillGovernanceLimitValues.Defaults;
            switch (field)
            {
                case SkillBalanceLimit.DmgScale: return v.MaxDmgScale;
                case SkillBalanceLimit.Radius: return v.MaxRadiusMeters;
                case SkillBalanceLimit.SummonCount: return v.MaxSummonsPerSkillCast;
                case SkillBalanceLimit.ProjectileCount: return v.MaxProjectilesPerCast;
                case SkillBalanceLimit.EnemyTeleportMeters: return v.EnemyTeleportMaxMeters;
                case SkillBalanceLimit.FriendlyTeleportMeters: return v.FriendlyTeleportMaxMeters;
                case SkillBalanceLimit.ChannelSeconds: return v.MaxChannelSeconds;
                case SkillBalanceLimit.FinisherHpSingle: return v.MaxFinisherHpThresholdSingle;
                case SkillBalanceLimit.FinisherHpGroup: return v.MaxFinisherHpThresholdGroup;
                default: return 0f;
            }
        }

        /// <summary>
        /// 把用户输入/步进结果收敛进面板值域：NaN/±Inf ⇒ 不改（返回 false）；整数槽取整；
        /// 结果按 <see cref="SkillBalanceLimitSpec.Min"/>/<see cref="SkillBalanceLimitSpec.Max"/> 钳制。
        /// <para>注意：**这不是治理语义**（治理口径的收敛单源仍是 <see cref="SkillGovernanceLimitValues.Sanitize"/>，
        /// 那一层管「脏 cfg 回落缺省」）。这里只管「面板别写进越界值」。</para>
        /// </summary>
        public static bool TrySanitizeLimit(SkillBalanceLimit field, float value, out float result)
        {
            result = 0f;
            SkillBalanceLimitSpec spec = LimitSpec(field);
            if (spec == null) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            float v = value;
            if (spec.IntegerOnly) v = (float)Math.Round((double)v, MidpointRounding.AwayFromZero);
            if (v < spec.Min) v = spec.Min;
            if (v > spec.Max) v = spec.Max;
            // 比例两行的显示精度 = 百分比整数（滑条步长 0.05），不做额外取整：0.05 的倍数本来就能精确表示。
            result = v;
            return true;
        }

        /// <summary>步进一格：<paramref name="direction"/> &gt; 0 加、&lt; 0 减；越界按值域钳。</summary>
        public static float StepLimit(SkillBalanceLimit field, float current, int direction)
        {
            SkillBalanceLimitSpec spec = LimitSpec(field);
            if (spec == null) return current;
            float delta = spec.Step * (direction < 0 ? -1f : 1f);
            float next;
            if (!TrySanitizeLimit(field, current + delta, out next)) return current;
            return next;
        }

        /// <summary>
        /// 显示格式：比例两行按「0.###（NN%）」双写（玩家对百分数更敏感），其余按整数槽/三位小数显示。
        /// <para>不带单位——单位由 <see cref="SkillBalanceLimitSpec.Unit"/> 由面板追加（一处拼一次）。</para>
        /// </summary>
        public static string FormatLimit(SkillBalanceLimit field, float value)
        {
            SkillBalanceLimitSpec spec = LimitSpec(field);
            if (spec != null && spec.IntegerOnly) return Fmt((float)Math.Round((double)value, MidpointRounding.AwayFromZero));
            if (field == SkillBalanceLimit.FinisherHpSingle || field == SkillBalanceLimit.FinisherHpGroup)
            {
                return Fmt(value) + "（" + Fmt((float)Math.Round((double)value * 100d, 2, MidpointRounding.AwayFromZero)) + "%）";
            }
            return Fmt(value);
        }

        /// <summary>
        /// 单行「这帽在运行期意味着什么」提示（**尾句单源 = <see cref="SkillForgeLimitRules.RuntimeEffectiveClause"/>**，
        /// 面板禁自拼「运行期按 X 生效」这半句——它是事实陈述，两处写法一分叉就会骗人）。
        /// </summary>
        public static string LimitRuntimeHint(SkillBalanceLimit field)
        {
            SkillBalanceLimitSpec spec = LimitSpec(field);
            if (spec == null) return "";
            float limit = ReadLimit(field, SkillGovernanceRules.RuntimeLimits);
            return SkillForgeLimitRules.RuntimeEffectiveClause(spec.LimitField, limit)
                + UnitSuffixOf(spec);
        }

        /// <summary>提示行里的单位后缀（比例行不追加「（比例，0 = 禁用）」，那半句只属于输入框标题）。</summary>
        private static string UnitSuffixOf(SkillBalanceLimitSpec spec)
        {
            if (spec.Field == SkillBalanceLimit.FinisherHpSingle || spec.Field == SkillBalanceLimit.FinisherHpGroup) return "";
            return spec.Unit;
        }

        // ============================================================================================
        // 二、积分额度 4 键 + 全局主倍率 1 键
        // ============================================================================================

        private static readonly SkillBalanceQuotaSpec[] s_quotaRows =
        {
            // 值域：额度是「设计预算」，给到 500 分已经远超现役量级；主倍率 0.1~10。
            new SkillBalanceQuotaSpec(SkillBalanceQuota.BasicScore, "基础分", 0f, 500f, 1f),
            new SkillBalanceQuotaSpec(SkillBalanceQuota.NormalYearQuotaBase, "正常年份基数（年额 = 本值 × T(年)）", 0.1f, 50f, 0.1f),
            new SkillBalanceQuotaSpec(SkillBalanceQuota.OverQuotaBase, "超限基数", 0f, 500f, 1f),
            new SkillBalanceQuotaSpec(SkillBalanceQuota.OverQuotaWeightScale, "档位权重缩放（1 = 现役）", 0f, 5f, 0.1f),
            new SkillBalanceQuotaSpec(SkillBalanceQuota.GlobalDamageMultiplier, "全局技能伤害主倍率（不计积分）", 0.1f, 10f, 0.1f),
        };

        /// <summary>额度/主倍率 5 行（声明序 = 面板显示序）。</summary>
        public static IReadOnlyList<SkillBalanceQuotaSpec> QuotaRows { get { return s_quotaRows; } }

        /// <summary>额度行数（5 = 额度 4 键 + 主倍率 1 键）。</summary>
        public static int QuotaRowCount { get { return s_quotaRows.Length; } }

        /// <summary>按语义槽取行元数据（未知槽 ⇒ null）。</summary>
        public static SkillBalanceQuotaSpec QuotaSpec(SkillBalanceQuota field)
        {
            for (int i = 0; i < s_quotaRows.Length; i++)
            {
                if (s_quotaRows[i].Field == field) return s_quotaRows[i];
            }
            return null;
        }

        /// <summary>
        /// 读当前额度值：额度 4 键走 <see cref="SkillForgeIntegralRules.QuotaValues"/>（cfg 注入的**收敛读值**，
        /// 脏值已回落缺省）；主倍率走 <paramref name="limits"/>（与运行期乘算同一实例）。
        /// </summary>
        public static float ReadQuota(SkillBalanceQuota field, SkillGovernanceLimitValues limits)
        {
            SkillIntegralQuotaValues q = SkillForgeIntegralRules.QuotaValues();
            switch (field)
            {
                case SkillBalanceQuota.BasicScore: return q.EffectiveBasicScore;
                case SkillBalanceQuota.NormalYearQuotaBase: return q.EffectiveNormalYearQuotaBase;
                case SkillBalanceQuota.OverQuotaBase: return q.EffectiveOverQuotaBase;
                case SkillBalanceQuota.OverQuotaWeightScale: return q.EffectiveOverQuotaWeightScale;
                case SkillBalanceQuota.GlobalDamageMultiplier:
                    SkillGovernanceLimitValues v = limits ?? SkillGovernanceLimitValues.Defaults;
                    return v.GlobalSkillDamageMultiplier;
                default: return 0f;
            }
        }

        /// <summary>额度值收敛进面板值域（NaN/±Inf ⇒ false；越界钳到 Min/Max）。</summary>
        public static bool TrySanitizeQuota(SkillBalanceQuota field, float value, out float result)
        {
            result = 0f;
            SkillBalanceQuotaSpec spec = QuotaSpec(field);
            if (spec == null) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            float v = value;
            if (v < spec.Min) v = spec.Min;
            if (v > spec.Max) v = spec.Max;
            result = v;
            return true;
        }

        /// <summary>额度步进一格（越界钳）。</summary>
        public static float StepQuota(SkillBalanceQuota field, float current, int direction)
        {
            SkillBalanceQuotaSpec spec = QuotaSpec(field);
            if (spec == null) return current;
            float delta = spec.Step * (direction < 0 ? -1f : 1f);
            float next;
            if (!TrySanitizeQuota(field, current + delta, out next)) return current;
            return next;
        }

        /// <summary>额度值显示（三位小数、去尾零）。</summary>
        public static string FormatQuota(SkillBalanceQuota field, float value)
        {
            return Fmt(value);
        }

        // ============================================================================================
        // 三、预设档（宽松 / 标准 / 严格 ⇒ 一键套；自定义 = 派生，不是可套档）
        // ============================================================================================

        private static readonly SkillIntegralPreset[] s_selectablePresets =
        {
            SkillIntegralPreset.Lenient,
            SkillIntegralPreset.Standard,
            SkillIntegralPreset.Strict,
        };

        /// <summary>可套用的预设档（3 档；<see cref="SkillIntegralPreset.Custom"/> 不在此列——自定义是派生结果）。</summary>
        public static IReadOnlyList<SkillIntegralPreset> SelectablePresets { get { return s_selectablePresets; } }

        /// <summary>预设按钮文案（档名单源 = <see cref="SkillIntegralPresets.Name"/>）。</summary>
        public static string PresetButtonLabel(SkillIntegralPreset preset)
        {
            return SkillIntegralPresets.Name(preset);
        }

        /// <summary>
        /// 当前模式标签（**单读路径**：面板只调本方法，不自己比数字）。派生值由
        /// <c>SkillGovernanceConfig.IntegralPresetLabel()</c> 算出后传进来——本层不读 cfg。
        /// </summary>
        public static string DerivedPresetLabel(SkillIntegralPreset current)
        {
            string name = SkillIntegralPresets.Name(current);
            if (current == SkillIntegralPreset.Custom)
            {
                return "当前模式：自定义（已逐键改过；点上面任一档可一键套回）";
            }
            return "当前模式：" + name + "（与「" + name + "」预设逐键一致）";
        }

        // ============================================================================================
        // 四、属性分母（54 键按 ForgeStatGroup 分组折叠）
        // ============================================================================================

        private static readonly ForgeStatGroup[] s_groups =
        {
            ForgeStatGroup.Damage,
            ForgeStatGroup.Defense,
            ForgeStatGroup.Resource,
            ForgeStatGroup.Movement,
            ForgeStatGroup.Combat,
        };

        /// <summary>分母分组（5 组；分组单源 = <see cref="ForgeStatGroup"/>）。</summary>
        public static IReadOnlyList<ForgeStatGroup> Groups { get { return s_groups; } }

        /// <summary>分组中文名（转调 <see cref="ForgeStatVocabulary.GroupLabel"/>，禁在本层另写一份）。</summary>
        public static string GroupLabel(ForgeStatGroup group)
        {
            return ForgeStatVocabulary.GroupLabel(group);
        }

        /// <summary>
        /// 某分组下的**真绑定**分母行（声明序 = 词表声明序）。
        /// <para>判据与预设一键套用**同源**（<see cref="SkillIntegralPresets.HasBoundDenominator"/>）：
        /// 能套用 = 能显示 = 能编辑，三面一张表。</para>
        /// </summary>
        public static IReadOnlyList<SkillBalanceDenominatorRow> DenominatorRows(ForgeStatGroup group)
        {
            var list = new List<SkillBalanceDenominatorRow>(12);
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeStatEntry entry = all[i];
                if (!SkillIntegralPresets.HasBoundDenominator(entry)) continue;
                if (entry.Group != group) continue;
                list.Add(new SkillBalanceDenominatorRow(entry.Wire, entry.Label, entry.Denominator.Value));
            }
            return list;
        }

        /// <summary>全部分组的绑定分母行数（现役 54 = Percent 38 + Flat 12 + OneShot 4；词表 56 条中 Selector 1 + Unpriced 1（block_stun）无分母不绑；xUnit 锁）。</summary>
        public static int BoundDenominatorTotal()
        {
            return SkillIntegralPresets.BoundDenominatorCount();
        }

        /// <summary>
        /// 单条分母的**当前生效值**（引擎口径：cfg 注入值合法就取注入，否则回落出厂分母——
        /// 转调 <see cref="SkillForgeIntegralRules.Denominator"/>，不自己写回落逻辑）。
        /// </summary>
        public static float DenominatorOf(string wire)
        {
            return SkillForgeIntegralRules.Denominator(wire);
        }

        /// <summary>分母值收敛进「正数」域（分母 ≤ 0 / NaN ⇒ false；上限 10000 防手抖）。</summary>
        public static bool TrySanitizeDenominator(float value, out float result)
        {
            result = 0f;
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return false;
            float v = value > 10000f ? 10000f : value;
            result = v;
            return true;
        }

        /// <summary>分母显示（三位小数去尾零）。</summary>
        public static string FormatDenominator(float value)
        {
            return Fmt(value);
        }

        // ============================================================================================
        // 四-b、被动费率（批 5 新区；真源 = PassiveEffectRates 单源表 + 其 cfg 覆盖层）
        //   **不复用 DenominatorRows**：分母是主动属性计价的分母（越小越贵），被动费率是每单位多少分，
        //   语义相反、键集不同（分母 54 键 / 被动费率 35 槽）、落不同 cfg 段。
        // ============================================================================================

        /// <summary>被动费率行（35 行，声明序 = <see cref="PassiveEffectRates.All"/>；无分组合并）。</summary>
        public static IReadOnlyList<SkillBalancePassiveRateRow> PassiveRateRows()
        {
            IReadOnlyList<PassiveEffectRate> all = PassiveEffectRates.All;
            var list = new List<SkillBalancePassiveRateRow>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                PassiveEffectRate row = all[i];
                list.Add(new SkillBalancePassiveRateRow(
                    row.Wire,
                    ForgeStatVocabulary.LabelOf(row.Wire),
                    row.RatePerUnit,
                    PassiveEffectRates.Rate(row.Wire),
                    row.DoseMaxBuiltin));
            }
            return list;
        }

        /// <summary>被动费率区的 α 行文案（现读生效 α；与引擎同一个 <see cref="PassiveEffectRates.Alpha"/>）。</summary>
        public static string PassiveRateAlphaText()
        {
            return "全局系数 α = " + Fmt(PassiveEffectRates.Alpha)
                + "（缺省 " + Fmt(PassiveEffectRates.DefaultAlpha) + " = 校准值；改它同时缩放 35 键费率）";
        }

        /// <summary>被动费率区的口径注记（**只读展示区**：改价走 cfg [治理-被动费率]，房主锁、联机双方同值）。</summary>
        /// <summary>
        /// 平衡面板「被动费率」区注记。
        /// <para>2026-12-23：公式补上触发几率；2026-12-25：公式改「分段累进计费」（非 static const：文案现读
        /// <see cref="PassiveEffectRates.ProgressiveRuleText"/> / <see cref="PassiveEffectRates.TriggerDiscountText"/>，
        /// 数字与计费同源，禁在文案里另写一份折扣/累进数字）。</para>
        /// </summary>
        public static readonly string PassiveRateSectionHint =
            "被动按属性行计分（单源 PassiveEffectRates；分 = 分段累进计费 × 触发折扣 × 触发几率 × 作用域折扣）。"
            + PassiveEffectRates.ProgressiveRuleText() + "。"
            + PassiveEffectRates.TriggerDiscountText() + "。" + PassiveEffectRates.ChanceDiscountText() + "。"
            + "本区只读：逐键费率与 α 在 BepInEx 配置 [治理-被动费率] 修改（房主锁，联机双方必须同值）。"
            // 批 6（D2）：玩家说明的**第三落点**必须落尘拍原文（与工坊两行 notes、工坊面板提示行同一个单源常量）
            + PassiveEffectRates.PlayerGrowthFreeNote;

        // ============================================================================================
        // 五、实时重算预览（额度/分母一改，下一行立刻变——「实时」的判据面）
        // ============================================================================================

        /// <summary>
        /// 额度预览行：现读 cfg（<see cref="SkillForgeIntegralRules.QuotaBreakdown"/>）算某个魂技位的
        /// 额度合计与三段拆分。面板每次重绘都调本方法 ⇒ 改完额度/预设立刻可见（不需要重开面板）。
        /// </summary>
        public static string QuotaPreviewLine(int slot, int designYear)
        {
            int s = SkillForgeDesignYearRules.ClampSlot(slot);
            int cap = SkillForgeIntegralRules.SlotCap(s);
            int year = designYear > 0 ? designYear : cap;
            float baseScore, yearQuota, overQuota;
            SkillForgeIntegralRules.QuotaBreakdown(s, designYear, out baseScore, out yearQuota, out overQuota);
            return "预览：第 " + s.ToString(CultureInfo.InvariantCulture) + " 档（上限 "
                + cap.ToString(CultureInfo.InvariantCulture) + " 年，超限年份 " + year.ToString(CultureInfo.InvariantCulture)
                + " 年）额度合计 " + Fmt(baseScore + yearQuota + overQuota)
                + " = 基础 " + Fmt(baseScore) + " + 正常年份 " + Fmt(yearQuota)
                + " + 超限额外 " + Fmt(overQuota);
        }

        private static string Fmt(float v)
        {
            if (!float.IsFinite(v)) return "0";
            double rounded = Math.Round((double)v, 3, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // 六、查看已实装 / 内置技能的「超帽」清单（spec §19 五）
        //
        // 为什么需要它：内置与历史定义不写门拒也不被 L2 净化（ClampInPlace 只碰 channel_seconds 等少数键，
        // hp_threshold 是数值-a2 才进的运行期钳层）⇒ 光看 ClampPreviews 会**漏报最典型的一例**
        // （W05_A02a 的 hp 0.3 撞缺省群体帽 0.1）。本表逐位用**同一张 limits** 问一遍，尾句全取
        // SkillForgeLimitRules 单源（InstalledOverCapNote / TryCheckFinisherThreshold），面板禁自拼。
        //
        // 覆盖位（与写门 CheckLimits 同一张键→槽映射，禁另写一份）：顶层 dmg_scale / target_params
        // （radius、max_targets）/ delivery_params（radius、splash_radius、count、传送 distance）/ 每个载荷位
        // （radius、召唤 count；stagger/knockback 不在面板 9 行内故不收）/ 处决线（单体/群体分类走 Core 分类单源）。
        // ============================================================================================

        /// <summary>
        /// 某一定义在当前世界帽下的超帽项（人话整句，声明序；无超帽 ⇒ 空表）。
        /// <para>纯展示：不拦输入、不钳定义；调用方（管理库详情）只拼成一行文本。</para>
        /// <para><b>不改传定义</b>：只读；不用 RuntimeClamp（那是运行期生效层，不用于展示）。</para>
        /// </summary>
        public static IReadOnlyList<string> InstalledOverCapNotes(SkillDefV3 def, SkillGovernanceLimitValues limits)
        {
            var notes = new List<string>(4);
            if (def == null) return notes;
            SkillGovernanceLimitValues v = limits ?? SkillGovernanceLimitValues.Defaults;

            AddNote(notes, SkillForgeLimitRules.FieldDmgScale, def.DmgScale, v);

            Dictionary<string, string> target = def.TargetParams;
            if (target != null)
            {
                AddDictNotes(notes, target, SkillForgeLimitRules.TargetParamField, v, def.Targeting, def);
            }
            Dictionary<string, string> delivery = def.DeliveryParams;
            if (delivery != null)
            {
                AddDictNotes(notes, delivery, SkillForgeLimitRules.DeliveryParamField, v, def.Targeting, def);
            }

            // 载荷位：写门/置字段映射的唯一真源 = SkillForgeLimitRules.PayloadParamField(kind, key)
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Params == null || !site.Kind.HasValue) continue;
                SkillPayloadKind kind = site.Kind.Value;
                AddDictNotes(notes, site.Params, delegate (string key) { return SkillForgeLimitRules.PayloadParamField(kind, key); }, v, null, null);
            }

            // 处决线：分类单源（单体/群体帽不同）；F12（D27 item11）：只对 Enabled && Execute 的即死窗口报，
            // 关掉即死的（含旧残留 Enabled=true/Execute=false）不再出超帽行；自定义判定按 skill_id 形态实判
            // （非基线形态 ⇒ 自定义 ⇒ 尾句「保存将被拒绝」；内置/历史行 仍写「内置定义只提示不拦载」）。
            SkillDefFinisherWindowV3 window = def.FinisherWindow;
            if (window != null && window.Enabled && window.Execute && window.HpThreshold > 0f)
            {
                float limit;
                string message;
                bool isCustomDefinition = !SkillUserLibraryAdmission.IsBaselineIdShape(def.SkillId);
                if (SkillForgeLimitRules.TryCheckFinisherThreshold(def, window.HpThreshold, v, isCustomDefinition, out limit, out message))
                {
                    notes.Add(message);
                }
            }
            return notes;
        }

        private static void AddDictNotes(List<string> notes, Dictionary<string, string> map,
                                         Func<string, string> fieldOf, SkillGovernanceLimitValues limits,
                                         SkillTargeting? targeting, SkillDefV3 def)
        {
            if (map == null || fieldOf == null) return;
            foreach (KeyValuePair<string, string> pair in map)
            {
                string field = fieldOf(pair.Key);
                if (string.IsNullOrEmpty(field)) continue;
                float value;
                if (!SkillParamSyntax.TryParseNumber(pair.Value, out value)) continue;
                // 传送距离：写门只有在「含 teleport_targets 载荷」时判，且敌/友两档都要看
                if (string.Equals(field, SkillForgeLimitRules.FieldFriendlyTeleport, StringComparison.Ordinal))
                {
                    if (!targeting.HasValue || def == null) continue;
                    if (!SkillForgeLimitRules.HasTeleportTargetsPayload(def)) continue;
                    float limit;
                    string message;
                    if (SkillForgeLimitRules.TryCheckTeleportDistance(value, targeting.Value, limits, out limit, out message)) notes.Add(message);
                    continue;
                }
                AddNote(notes, field, value, limits);
            }
        }

        private static void AddNote(List<string> notes, string field, float value, SkillGovernanceLimitValues limits)
        {
            string note = SkillForgeLimitRules.InstalledOverCapNote(field, value, limits);
            if (!string.IsNullOrEmpty(note)) notes.Add(note);
        }
    }
}
