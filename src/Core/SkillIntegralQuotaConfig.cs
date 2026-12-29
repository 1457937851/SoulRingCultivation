using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 积分数值配置批 · a1 Core 层（spec-forge-ui-integral-2026-12-10 §19 / §20 E7+E10）
    //
    // 本文件只做三件事，全部是纯数据 + 纯函数（零 Unity / BepInEx）：
    //   ① SkillIntegralQuotaValues：积分**额度**四键（基础分 / 正常年份基数 / 超限基数 / 档位权重缩放）的
    //      cfg 载体；Core 常量（SkillIntegralRates.BasicScore 等）**降为缺省 fallback**，字段初值引用常量
    //      ⇒ 不注入时与历史逐位一致（费率结构仍拍板固定不 cfg，spec §19 三）。
    //      【2026-12-22 年份额度改造】前两键语义：基础分 / 正常年份基数（8 / 6.5，正常年份基数的语义改为 T(年) 的系数）；
    //      后两键（超限基数 / 档位权重缩放）于第 5 批「方案 A」恢复生效（超限额外 = 超限基数 × 四档阶梯权重）。
    //   ② SkillIntegralPresets：宽松 / 标准 / 严格三套 **provisional** 预设（标准 ≈ 现 20/3.4/20 + 现分母），
    //      外加 ComparePreset 派生模式标签（当前值 == 某套预设 ⇒ 该档，否则「自定义」）。
    //   ③ 预设 = **批量写逐键 cfg** 语义（spec §20 E7）：Writes() 把「4 个额度键 + 每属性分母键」摊平成
    //      一张待写表，宿主（数值-a2）逐键写进 cfg 并触发 OnConfigSynced 刷新；本文件**不写 cfg**、不碰宿主。
    //
    // 红线对齐（spec §20 施工顺序「数值-a1」）：
    //   · 零数据改动（不改 data/，不改内置 1082 定义的任何值）；
    //   · 费率常量（SkillIntegralRates.*）一字不动，只是「额度」这三+一个数换成可注入值；
    //   · 分母分组词表 ForgeStatGroup 早已存在（ForgeStatVocabulary.cs）⇒ 预设的分组分母**零新工**；
    //   · 引擎只读「额度」，**不读**主倍率（主倍率字段在 SkillGovernanceLimitValues，乘伤害不计积分）。
    // ============================================================================================

    /// <summary>
    /// 积分额度数值（cfg 可调四键；Core 常量降缺省 fallback）。
    /// <para>读值口径：引擎走 <see cref="EffectiveBasicScore"/> 一族的**收敛读值**（脏 cfg 回落缺省，单源在本类），
    /// 宿主/测试可直接调 <see cref="Sanitize"/> 把实例就地收敛。</para>
    /// </summary>
    public sealed class SkillIntegralQuotaValues
    {
        /// <summary>基础分 cfg 键名（数值-a2 宿主 Bind 用；Core 只给契约，不写 cfg）。</summary>
        public const string KeyBasicScore = "integral_basic_score";

        /// <summary>正常年份基数 cfg 键名。</summary>
        public const string KeyNormalYearQuotaBase = "integral_normal_year_base";

        /// <summary>超限基数 cfg 键名。</summary>
        public const string KeyOverQuotaBase = "integral_over_quota_base";

        /// <summary>档位权重缩放 cfg 键名（超限额外积分的档位权重乘数；1 = 现役口径）。</summary>
        public const string KeyOverQuotaWeightScale = "integral_over_quota_weight_scale";

        /// <summary>基础分（缺省 = <see cref="SkillIntegralRates.BasicScore"/> 8；**0 合法** = 无基础分）。</summary>
        public float BasicScore = SkillIntegralRates.BasicScore;

        /// <summary>正常年份基数（= T 的系数；缺省 = <see cref="SkillIntegralRates.NormalYearQuotaBase"/> 6.5；**必须 &gt; 0**，0/负/脏值回落缺省）。</summary>
        public float NormalYearQuotaBase = SkillIntegralRates.NormalYearQuotaBase;

        /// <summary>超限基数（缺省 = <see cref="SkillIntegralRates.OverQuotaBase"/> 20；**0 合法** = 超限不额外给分）。</summary>
        public float OverQuotaBase = SkillIntegralRates.OverQuotaBase;

        /// <summary>档位权重缩放（缺省 1 = 现役口径；**0 合法** = 超限不计档位权重；负/脏值回落 1）。</summary>
        public float OverQuotaWeightScale = 1f;

        /// <summary>全默认（= 出厂口径；构造时即全部合法值）。</summary>
        public static readonly SkillIntegralQuotaValues Defaults = new SkillIntegralQuotaValues();

        public SkillIntegralQuotaValues Clone()
        {
            return (SkillIntegralQuotaValues)MemberwiseClone();
        }

        /// <summary>基础分收敛读值：0 合法（无基础分）；负/NaN/±Inf 回落缺省。</summary>
        public float EffectiveBasicScore
        {
            get { return SanAllowZero(BasicScore, SkillIntegralRates.BasicScore); }
        }

        /// <summary>正常年份基数收敛读值：必须 &gt; 0，否则回落缺省（成长线不能被坏 cfg 改成 0）。</summary>
        public float EffectiveNormalYearQuotaBase
        {
            get { return SanPositive(NormalYearQuotaBase, SkillIntegralRates.NormalYearQuotaBase); }
        }

        /// <summary>超限基数收敛读值：0 合法（超限不额外给分）；负/脏值回落缺省。</summary>
        public float EffectiveOverQuotaBase
        {
            get { return SanAllowZero(OverQuotaBase, SkillIntegralRates.OverQuotaBase); }
        }

        /// <summary>档位权重缩放收敛读值：0 合法；负/脏值回落 1（= 现役口径）。</summary>
        public float EffectiveOverQuotaWeightScale
        {
            get { return SanAllowZero(OverQuotaWeightScale, 1f); }
        }

        /// <summary>就地收敛（宿主 Bind 后 / 测试断言前用；读值面与 Effective* 同一套判定）。</summary>
        public void Sanitize()
        {
            BasicScore = EffectiveBasicScore;
            NormalYearQuotaBase = EffectiveNormalYearQuotaBase;
            OverQuotaBase = EffectiveOverQuotaBase;
            OverQuotaWeightScale = EffectiveOverQuotaWeightScale;
        }

        private static float SanAllowZero(float v, float d)
        {
            return float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? d : v;
        }

        private static float SanPositive(float v, float d)
        {
            return float.IsNaN(v) || float.IsInfinity(v) || v <= 0f ? d : v;
        }
    }

    /// <summary>积分平衡预设档（Custom = 不匹配任何内置档 ⇒ 逐键自定义；派生值，不是可写档位）。</summary>
    public enum SkillIntegralPreset
    {
        /// <summary>自定义（当前值与三套预设都对不上）。</summary>
        Custom = 0,

        /// <summary>宽松（额度更高 + 分母更大 ⇒ 同一设计更便宜；provisional）。</summary>
        Lenient = 1,

        /// <summary>标准（= 现役出厂：8 / 6.5 + 现分母；provisional 基准档）。</summary>
        Standard = 2,

        /// <summary>严格（额度更低 + 分母更小 ⇒ 同一设计更贵；provisional）。</summary>
        Strict = 3,
    }

    /// <summary>
    /// 一套预设档：额度四键 + **分组分母乘数**（分组单源 = <see cref="ForgeStatGroup"/>，5 组，零新工）。
    /// <para>分母语义提醒：引擎是 <c>value × duration ÷ 分母</c>，**分母越大越便宜**。故「宽松」档分母乘数 &gt; 1、
    /// 「严格」档 &lt; 1。</para>
    /// </summary>
    public sealed class SkillIntegralPresetProfile
    {
        private readonly float[] m_denominatorMul;

        public SkillIntegralPresetProfile(
            SkillIntegralPreset preset,
            float basicScore,
            float normalYearQuotaBase,
            float overQuotaBase,
            float overQuotaWeightScale,
            float damageMul,
            float defenseMul,
            float resourceMul,
            float movementMul,
            float combatMul)
        {
            Preset = preset;
            Quota = new SkillIntegralQuotaValues
            {
                BasicScore = basicScore,
                NormalYearQuotaBase = normalYearQuotaBase,
                OverQuotaBase = overQuotaBase,
                OverQuotaWeightScale = overQuotaWeightScale,
            };
            m_denominatorMul = new float[ForgeStatGroupCount];
            m_denominatorMul[(int)ForgeStatGroup.Damage] = damageMul;
            m_denominatorMul[(int)ForgeStatGroup.Defense] = defenseMul;
            m_denominatorMul[(int)ForgeStatGroup.Resource] = resourceMul;
            m_denominatorMul[(int)ForgeStatGroup.Movement] = movementMul;
            m_denominatorMul[(int)ForgeStatGroup.Combat] = combatMul;
        }

        /// <summary>分组枚举基数（单源：ForgeStatGroup.Combat 是最后一项；新增分组必须同步本文件与预设表）。</summary>
        internal const int ForgeStatGroupCount = 5;

        /// <summary>档位（Custom 永远不会出现在预设表实例里）。</summary>
        public SkillIntegralPreset Preset { get; }

        /// <summary>本档的额度四键（Core 常量口径的绝对数值，不是乘数）。</summary>
        public SkillIntegralQuotaValues Quota { get; }

        /// <summary>该分组的**分母乘数**（1 = 现分母；&gt;1 更便宜；&lt;1 更贵）。脏值/越界回落 1。</summary>
        public float DenominatorMultiplier(ForgeStatGroup group)
        {
            int index = (int)group;
            if (index < 0 || index >= m_denominatorMul.Length) return 1f;
            float v = m_denominatorMul[index];
            return float.IsNaN(v) || float.IsInfinity(v) || v <= 0f ? 1f : v;
        }
    }

    /// <summary>预设批量写的一条（Key 语义由 <see cref="IsDenominator"/> 区分）。</summary>
    public sealed class SkillIntegralPresetWrite
    {
        public SkillIntegralPresetWrite(string key, float value, bool isDenominator)
        {
            Key = key ?? "";
            Value = value;
            IsDenominator = isDenominator;
        }

        /// <summary>额度键 = <see cref="SkillIntegralQuotaValues"/> 的 Key* 常量；分母键 = 属性 wire。</summary>
        public string Key { get; }

        /// <summary>要写进 cfg 的**绝对值**（不是乘数：宿主直接 <c>Bind(...).Value = Value</c>）。</summary>
        public float Value { get; }

        /// <summary>true = 属性分母键（落「治理-积分分母」段，Key = wire）；false = 额度键。</summary>
        public bool IsDenominator { get; }
    }

    /// <summary>
    /// 三套 provisional 预设 + 派生模式标签 + 批量写摊平（spec §20 E7）。
    /// <para><b>provisional 声明</b>：宽松/严格两档的数值**未经尘调平衡**（标准档 = 现役出厂值，是唯一有实测依据的档）。
    /// 改这几个数字只影响「一键套用」的默认，不影响任何已实装技能（预设只写 cfg）。</para>
    /// </summary>
    public static class SkillIntegralPresets
    {
        /// <summary>预设比较容差（cfg 手改/浮点往返都可能有 1e-6 级误差；相对容差 + 绝对下限）。</summary>
        public const float CompareTolerance = 1e-4f;

        private static readonly SkillIntegralPresetProfile s_standard = new SkillIntegralPresetProfile(
            SkillIntegralPreset.Standard,
            SkillIntegralRates.BasicScore,
            SkillIntegralRates.NormalYearQuotaBase,
            SkillIntegralRates.OverQuotaBase,
            1f,
            1f, 1f, 1f, 1f, 1f);

        // 宽松（provisional 待尘调）：额度更高 + 分母 ×1.3（更便宜）
        private static readonly SkillIntegralPresetProfile s_lenient = new SkillIntegralPresetProfile(
            SkillIntegralPreset.Lenient,
            10f,
            8.0f,
            30f,
            1f,
            1.3f, 1.3f, 1.3f, 1.3f, 1.3f);

        // 严格（provisional 待尘调）：额度更低 + 分母 ×0.8（更贵）
        private static readonly SkillIntegralPresetProfile s_strict = new SkillIntegralPresetProfile(
            SkillIntegralPreset.Strict,
            6f,
            5.0f,
            15f,
            1f,
            0.8f, 0.8f, 0.8f, 0.8f, 0.8f);

        private static readonly SkillIntegralPresetProfile[] s_all = { s_lenient, s_standard, s_strict };

        /// <summary>标准档（= 现役出厂：8 / 6.5 + 现分母）。</summary>
        public static SkillIntegralPresetProfile Standard { get { return s_standard; } }

        /// <summary>宽松档（provisional）。</summary>
        public static SkillIntegralPresetProfile Lenient { get { return s_lenient; } }

        /// <summary>严格档（provisional）。</summary>
        public static SkillIntegralPresetProfile Strict { get { return s_strict; } }

        /// <summary>三套预设（宽松 / 标准 / 严格；声明序）。</summary>
        public static IReadOnlyList<SkillIntegralPresetProfile> All { get { return s_all; } }

        /// <summary>按档位取实例；<see cref="SkillIntegralPreset.Custom"/> 或未知档 ⇒ null（自定义不是可套用档）。</summary>
        public static SkillIntegralPresetProfile Of(SkillIntegralPreset preset)
        {
            for (int i = 0; i < s_all.Length; i++)
            {
                if (s_all[i].Preset == preset) return s_all[i];
            }
            return null;
        }

        /// <summary>档位中文名（面板/日志拼装单源；Custom 也是合法结果）。</summary>
        public static string Name(SkillIntegralPreset preset)
        {
            switch (preset)
            {
                case SkillIntegralPreset.Lenient: return "宽松";
                case SkillIntegralPreset.Standard: return "标准";
                case SkillIntegralPreset.Strict: return "严格";
                default: return "自定义";
            }
        }

        /// <summary>
        /// 派生模式标签（**只比额度四键**）：当前额度值 == 某套预设 ⇒ 该档，否则 <see cref="SkillIntegralPreset.Custom"/>。
        /// <para>只比额度时**不**看分母 ⇒ 分母被改过也会显示某个档位。要完整判定（UI 单一读路径）请用带分母探针的重载。</para>
        /// </summary>
        public static SkillIntegralPreset ComparePreset(SkillIntegralQuotaValues quota)
        {
            return ComparePreset(quota, null);
        }

        /// <summary>
        /// 派生模式标签（完整判定）：额度四键 + 每个属性的分母都要与某套预设一致才认该档。
        /// <paramref name="denominatorOf"/> = 当前 cfg 里的分母（wire → 值；null = 未绑定 ⇒ 按 Core 缺省分母），
        /// 传 null 表示「本次不判分母」（等价于只比额度）。
        /// </summary>
        public static SkillIntegralPreset ComparePreset(SkillIntegralQuotaValues quota, Func<string, float?> denominatorOf)
        {
            if (quota == null) return SkillIntegralPreset.Custom;
            for (int i = 0; i < s_all.Length; i++)
            {
                SkillIntegralPresetProfile profile = s_all[i];
                if (!QuotaMatches(quota, profile.Quota)) continue;
                if (denominatorOf != null && !DenominatorsMatch(profile, denominatorOf)) continue;
                return profile.Preset;
            }
            return SkillIntegralPreset.Custom;
        }

        /// <summary>
        /// 预设 = 批量写逐键 cfg（spec §20 E7）：摊平成「额度 4 键 + 每个带分母属性的 1 键」的绝对值表。
        /// <para>2026-12-22 第 5 批「方案 A」：超限基数 / 档位权重缩放恢复生效 ⇒ 四个额度键全部写入（与预设四键比较同口径）。</para>
        /// <para>分母键的 Key 取属性 wire（与宿主 <c>BindIntegralDenominators</c> 的键名逐字一致）；
        /// 只摊开**真绑定的**那些（带分母且计价口径不是 Selector / Unpriced）——与宿主绑定条件同源。</para>
        /// </summary>
        public static IReadOnlyList<SkillIntegralPresetWrite> Writes(SkillIntegralPresetProfile profile)
        {
            if (profile == null) return new SkillIntegralPresetWrite[0];
            var list = new List<SkillIntegralPresetWrite>(4 + BoundDenominatorCount());
            SkillIntegralQuotaValues q = profile.Quota;
            list.Add(new SkillIntegralPresetWrite(SkillIntegralQuotaValues.KeyBasicScore, q.EffectiveBasicScore, false));
            list.Add(new SkillIntegralPresetWrite(SkillIntegralQuotaValues.KeyNormalYearQuotaBase, q.EffectiveNormalYearQuotaBase, false));
            list.Add(new SkillIntegralPresetWrite(SkillIntegralQuotaValues.KeyOverQuotaBase, q.EffectiveOverQuotaBase, false));
            list.Add(new SkillIntegralPresetWrite(SkillIntegralQuotaValues.KeyOverQuotaWeightScale, q.EffectiveOverQuotaWeightScale, false));

            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeStatEntry entry = all[i];
                if (!HasBoundDenominator(entry)) continue;
                float value = entry.Denominator.Value * profile.DenominatorMultiplier(entry.Group);
                list.Add(new SkillIntegralPresetWrite(entry.Wire, value, true));
            }
            return list;
        }

        /// <summary>带分母且真绑定的属性条数（宿主 54 键；本方法只数不建键）。</summary>
        public static int BoundDenominatorCount()
        {
            int count = 0;
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (HasBoundDenominator(all[i])) count++;
            }
            return count;
        }

        /// <summary>
        /// 宿主绑定条件单源镜像（带分母 + 计价口径不是 Selector/Unpriced）。
        /// <para>数值配置批 b：本方法由 <c>private</c> 改 <c>public</c>——面板「属性分母」区要用它决定
        /// 「能显示的键」；与 <see cref="Writes"/>（能一键套写的键）**必须同一判据**，否则会出现
        /// 「套用写了 50 键、面板只显示 48 键」的静默漂移。</para>
        /// </summary>
        public static bool HasBoundDenominator(ForgeStatEntry entry)
        {
            if (entry == null || !entry.Denominator.HasValue) return false;
            if (entry.Pricing == ForgeStatPricing.Selector || entry.Pricing == ForgeStatPricing.Unpriced) return false;
            return entry.Denominator.Value > 0f;
        }

        private static bool QuotaMatches(SkillIntegralQuotaValues current, SkillIntegralQuotaValues expected)
        {
            return NearlyEqual(current.EffectiveBasicScore, expected.EffectiveBasicScore)
                && NearlyEqual(current.EffectiveNormalYearQuotaBase, expected.EffectiveNormalYearQuotaBase)
                && NearlyEqual(current.EffectiveOverQuotaBase, expected.EffectiveOverQuotaBase)
                && NearlyEqual(current.EffectiveOverQuotaWeightScale, expected.EffectiveOverQuotaWeightScale);
        }

        private static bool DenominatorsMatch(SkillIntegralPresetProfile profile, Func<string, float?> denominatorOf)
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeStatEntry entry = all[i];
                if (!HasBoundDenominator(entry)) continue;
                float expected = entry.Denominator.Value * profile.DenominatorMultiplier(entry.Group);
                float actual = entry.Denominator.Value; // 未绑定 / 脏值 ⇒ 引擎回落 Core 缺省（同口径）
                float? injected = denominatorOf(entry.Wire);
                if (injected.HasValue && injected.Value > 0f && !float.IsNaN(injected.Value) && !float.IsInfinity(injected.Value))
                {
                    actual = injected.Value;
                }
                if (!NearlyEqual(actual, expected)) return false;
            }
            return true;
        }

        private static bool NearlyEqual(float a, float b)
        {
            if (float.IsNaN(a) || float.IsNaN(b)) return false;
            float scale = Math.Abs(b) > 1f ? Math.Abs(b) : 1f;
            return Math.Abs(a - b) <= CompareTolerance * scale;
        }
    }
}
