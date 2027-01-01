using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 数值配置批 a1 · Core 层契约锁（spec-forge-ui-integral-2026-12-10 §19 / §20 E6/E7/E8/E10）：
    /// <para>① 额度数值 cfg resolver（基础分 / 正常年份基数 / 超限基数 / 档位权重缩放）——常量降缺省 fallback；
    /// ② 档位权重缩放键保「R ≤ 1 ⇒ 0」结构，四档百分比为**固定定价阶梯**（2026-12-30 起与震荡伤害 f(R) 脱钩，见 spec §8 O-1）；
    /// ③ 三套 provisional 预设 + ComparePreset 派生标签 + 批量写逐键 cfg 摊平；
    /// ④ 全局主倍率字段（≤0 回落 1.0）且**引擎不读**（不计积分）；
    /// ⑤ E6：处决计价帽随 <see cref="SkillGovernanceRules.RuntimeLimits"/>（与写门同源，防低计价洞）。</para>
    /// <para><b>串行口径</b>：本类写进程级静态（<see cref="SkillForgeIntegralRules.QuotaResolver"/> /
    /// <see cref="SkillGovernanceRules.RuntimeLimits"/>），一律 try/finally 还原并挂 <c>StaticRuntimeState</c> 集合
    /// （与 SkillForgeIntegralRulesTests / SkillForgeDesignYearRulesTests 同族）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralQuotaConfigTests
    {
        // ============================================================================================
        // ① 额度缺省 = Core 常量（禁造第二个数）
        // ============================================================================================

        [Fact]
        public void Defaults_AreTheCoreRateConstants()
        {
            SkillIntegralQuotaValues d = SkillIntegralQuotaValues.Defaults;
            Assert.Equal(SkillIntegralRates.BasicScore, d.BasicScore, 6);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, d.NormalYearQuotaBase, 6);
            Assert.Equal(SkillIntegralRates.OverQuotaBase, d.OverQuotaBase, 6);
            Assert.Equal(1f, d.OverQuotaWeightScale, 6);
            Assert.Null(SkillForgeIntegralRules.QuotaResolver);
            Assert.Same(d, SkillForgeIntegralRules.QuotaValues());
        }

        [Fact]
        public void NotInjected_QuotaBreakdown_MatchesConstantFormula()
        {
            // 未注入 ⇒ 2026-12-22 年份额度公式（基础分 8 + 6.5 × T(年)，T = MonsterScalingRules.HpMult×DmgMult 单源）
            // + 第 5 批方案 A 超限阶梯（over = 超限基数 20 × 档位权重，R = design/cap）：
            //   design ≤ cap ⇒ year = 6.5 × T(design)，over = 0（R ≤ 1 ⇒ 权重 0）；
            //   design > cap ⇒ year = 6.5 × T(cap)，over = 20 × OverQuotaWeight(design/cap)。
            for (int slot = 1; slot <= 9; slot++)
            {
                int cap = SkillForgeIntegralRules.SlotCap(slot);
                for (int year = 0; year <= 3 * cap; year += 17)
                {
                    float b, y, o;
                    SkillForgeIntegralRules.QuotaBreakdown(slot, year, out b, out y, out o);
                    int designYear = year > 0 ? year : cap;
                    float tCap = SkillForgeIntegralRules.YearQuotaFactor(cap);
                    Assert.Equal(SkillIntegralRates.BasicScore, b, 5);
                    if (designYear <= cap)
                    {
                        Assert.Equal(SkillIntegralRates.NormalYearQuotaBase * SkillForgeIntegralRules.YearQuotaFactor(designYear), y, 5);
                    }
                    else
                    {
                        Assert.Equal(SkillIntegralRates.NormalYearQuotaBase * tCap, y, 5);
                    }
                    float ratio = cap > 0 ? (float)designYear / cap : 1f;
                    Assert.Equal(SkillIntegralRates.OverQuotaBase * SkillIntegralRates.OverQuotaWeight(ratio), o, 5);
                }
            }
        }

        [Fact]
        public void ExplicitOverload_UsesGivenValues_NotTheResolver()
        {
            var raised = new SkillIntegralQuotaValues
            {
                BasicScore = 30f,
                NormalYearQuotaBase = 4.5f,
                OverQuotaBase = 30f,
            };
            float b, y, o;
            SkillForgeIntegralRules.QuotaBreakdown(9, 0, raised, out b, out y, out o);
            Assert.Equal(30f, b, 6);
            Assert.Equal(4.5f * SkillForgeIntegralRules.YearQuotaFactor(SkillForgeIntegralRules.SlotCap(9)), y, 4);
            Assert.Equal(0f, o, 6); // 设计年份 = 槽上限 ⇒ design ≤ cap ⇒ 无超限

            // 显式重载不读静态注入点（注入被忽略）
            var saved = SkillForgeIntegralRules.QuotaResolver;
            try
            {
                SkillForgeIntegralRules.QuotaResolver = () => raised;
                float b2;
                SkillForgeIntegralRules.QuotaBreakdown(9, 0, SkillIntegralQuotaValues.Defaults, out b2, out _, out _);
                Assert.Equal(SkillIntegralRates.BasicScore, b2, 6);
            }
            finally
            {
                SkillForgeIntegralRules.QuotaResolver = saved;
            }
        }

        [Fact]
        public void ResolverInjection_IsUsedByEngine()
        {
            var saved = SkillForgeIntegralRules.QuotaResolver;
            try
            {
                SkillForgeIntegralRules.QuotaResolver = () => new SkillIntegralQuotaValues { BasicScore = 42f };
                Assert.Equal(42f, SkillForgeIntegralRules.QuotaValues().BasicScore, 6);

                SkillDefV3 def = SimpleDamageDef();
                SkillIntegralEstimate raised = SkillForgeIntegralRules.Estimate(def);

                SkillForgeIntegralRules.QuotaResolver = null;
                SkillIntegralEstimate plain = SkillForgeIntegralRules.Estimate(def);
                Assert.Equal(42f - SkillIntegralRates.BasicScore, raised.Total - plain.Total, 3);
            }
            finally
            {
                SkillForgeIntegralRules.QuotaResolver = saved;
            }
        }

        // ============================================================================================
        // ② 档位权重缩放键（E10 第四键）
        // ============================================================================================

        [Fact]
        public void OverQuotaWeight_ScaleMultiplies_AndZeroAtRatioNotAboveOne()
        {
            Assert.Equal(SkillIntegralRates.OverQuotaWeight(2f), SkillIntegralRates.OverQuotaWeight(2f, 1f), 6);
            Assert.Equal(SkillIntegralRates.OverQuotaWeight(2f) * 2f, SkillIntegralRates.OverQuotaWeight(2f, 2f), 6);
            // scale 0 = 超限不计权重（合法）
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(2f, 0f), 6);
            // 负/脏 scale ⇒ 回落 1（现役口径）
            Assert.Equal(SkillIntegralRates.OverQuotaWeight(2f), SkillIntegralRates.OverQuotaWeight(2f, -1f), 6);
            Assert.Equal(SkillIntegralRates.OverQuotaWeight(2f), SkillIntegralRates.OverQuotaWeight(2f, float.NaN), 6);
            // 结构锁：R ≤ 1 ⇒ 0（任何 scale 都成立）
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(1f, 5f), 6);
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(0.9f, 5f), 6);
        }

        [Fact]
        public void OverQuotaWeight_TiersAreFixedPricingStair_DecoupledFromShock()
        {
            // 2026-12-30（spec §8 O-1 已裁决 = 甲）：灵魂震荡改成 H(槽位)×f(R) 连续分段（SoulShockRules.DamageRatio）后，
            // 工坊超限额外积分的四档阶梯**保持不变**（积分零变化，导出文本冻结）⇒ 不再与 SoulShock 对拍，
            // 改为「四档阶梯常量守恒」：权重 × 55 == 13 / 21 / 31 / 55，且 R ≤ 1 ⇒ 0。
            float[] probes = { 1.2f, 1.5f, 1.8f, 2.0f };
            float[] expectedPct = { 13f, 21f, 31f, 55f };
            for (int i = 0; i < probes.Length; i++)
            {
                float weight = SkillIntegralRates.OverQuotaWeight(probes[i]);
                Assert.Equal(expectedPct[i], weight * 55f, 3);
            }
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(1f), 6);
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(0.99f), 6);
        }

        // ============================================================================================
        // ③ 额度 Sanitize（E8 语义：0 合法 / 负脏值回落）
        // ============================================================================================

        [Fact]
        public void QuotaSanitize_AllowsZeroWhereMeaningful_FallsBackOtherwise()
        {
            var v = new SkillIntegralQuotaValues
            {
                BasicScore = 0f,             // 0 合法（无基础分）
                OverQuotaBase = 0f,          // 0 合法（超限不额外给分）
                OverQuotaWeightScale = 0f,   // 0 合法（不计档位权重）
                NormalYearQuotaBase = 0f,    // 非法：成长线基数必须 > 0
            };
            v.Sanitize();
            Assert.Equal(0f, v.BasicScore, 6);
            Assert.Equal(0f, v.OverQuotaBase, 6);
            Assert.Equal(0f, v.OverQuotaWeightScale, 6);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, v.NormalYearQuotaBase, 6);

            var dirty = new SkillIntegralQuotaValues
            {
                BasicScore = -1f,
                NormalYearQuotaBase = float.NaN,
                OverQuotaBase = float.PositiveInfinity,
                OverQuotaWeightScale = -2f,
            };
            dirty.Sanitize();
            Assert.Equal(SkillIntegralRates.BasicScore, dirty.BasicScore, 6);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, dirty.NormalYearQuotaBase, 6);
            Assert.Equal(SkillIntegralRates.OverQuotaBase, dirty.OverQuotaBase, 6);
            Assert.Equal(1f, dirty.OverQuotaWeightScale, 6);
        }

        // ============================================================================================
        // ④ 预设表 + ComparePreset + 批量写
        // ============================================================================================

        [Fact]
        public void StandardPreset_IsTheFactoryValue()
        {
            SkillIntegralPresetProfile standard = SkillIntegralPresets.Standard;
            Assert.Equal(SkillIntegralPreset.Standard, standard.Preset);
            Assert.Equal(SkillIntegralRates.BasicScore, standard.Quota.BasicScore, 6);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, standard.Quota.NormalYearQuotaBase, 6);
            Assert.Equal(SkillIntegralRates.OverQuotaBase, standard.Quota.OverQuotaBase, 6);
            Assert.Equal(1f, standard.Quota.OverQuotaWeightScale, 6);

            // 标准档 = 现分母（五组乘数全 1）
            var groups = (ForgeStatGroup[])Enum.GetValues(typeof(ForgeStatGroup));
            for (int i = 0; i < groups.Length; i++)
            {
                Assert.Equal(1f, standard.DenominatorMultiplier(groups[i]), 6);
            }

            // 三套档位齐全、Custom 不可套用
            Assert.Equal(3, SkillIntegralPresets.All.Count);
            Assert.Null(SkillIntegralPresets.Of(SkillIntegralPreset.Custom));
            Assert.Same(standard, SkillIntegralPresets.Of(SkillIntegralPreset.Standard));
            Assert.Equal("自定义", SkillIntegralPresets.Name(SkillIntegralPreset.Custom));
            Assert.Equal("标准", SkillIntegralPresets.Name(SkillIntegralPreset.Standard));
        }

        [Fact]
        public void LenientIsCheaper_StrictIsPricier_ThanStandard()
        {
            // 分母越大越便宜（引擎 ÷ 分母）⇒ 宽松档乘数 > 1、严格档 < 1；额度方向相反
            var groups = (ForgeStatGroup[])Enum.GetValues(typeof(ForgeStatGroup));
            for (int i = 0; i < groups.Length; i++)
            {
                Assert.True(SkillIntegralPresets.Lenient.DenominatorMultiplier(groups[i]) > 1f);
                Assert.True(SkillIntegralPresets.Strict.DenominatorMultiplier(groups[i]) < 1f);
            }
            Assert.True(SkillIntegralPresets.Lenient.Quota.BasicScore > SkillIntegralPresets.Standard.Quota.BasicScore);
            Assert.True(SkillIntegralPresets.Strict.Quota.BasicScore < SkillIntegralPresets.Standard.Quota.BasicScore);
            Assert.True(SkillIntegralPresets.Lenient.Quota.NormalYearQuotaBase > SkillIntegralPresets.Standard.Quota.NormalYearQuotaBase);
            Assert.True(SkillIntegralPresets.Strict.Quota.NormalYearQuotaBase < SkillIntegralPresets.Standard.Quota.NormalYearQuotaBase);
        }

        [Fact]
        public void ComparePreset_DerivesLabelFromCurrentValues()
        {
            // 出厂额度 ⇒ 标准
            Assert.Equal(SkillIntegralPreset.Standard, SkillIntegralPresets.ComparePreset(SkillIntegralQuotaValues.Defaults));
            // 换成宽松额度 ⇒ 宽松；严格 ⇒ 严格
            Assert.Equal(SkillIntegralPreset.Lenient, SkillIntegralPresets.ComparePreset(SkillIntegralPresets.Lenient.Quota));
            Assert.Equal(SkillIntegralPreset.Strict, SkillIntegralPresets.ComparePreset(SkillIntegralPresets.Strict.Quota));
            // 只改一个数 ⇒ 自定义
            var tweaked = SkillIntegralQuotaValues.Defaults.Clone();
            tweaked.BasicScore += 1f;
            Assert.Equal(SkillIntegralPreset.Custom, SkillIntegralPresets.ComparePreset(tweaked));
            // 权重缩放不是任何预设的值（出厂 1）⇒ 改它就是自定义（第 5 批方案 A：超限两键恢复参与比较）
            var scaleTweaked = SkillIntegralQuotaValues.Defaults.Clone();
            scaleTweaked.OverQuotaWeightScale = 0.5f;
            Assert.Equal(SkillIntegralPreset.Custom, SkillIntegralPresets.ComparePreset(scaleTweaked));
            var overTweaked = SkillIntegralQuotaValues.Defaults.Clone();
            overTweaked.OverQuotaBase = 99f;
            Assert.Equal(SkillIntegralPreset.Custom, SkillIntegralPresets.ComparePreset(overTweaked));
            // 改正常年份基数 ⇒ 自定义
            var liveTweaked = SkillIntegralQuotaValues.Defaults.Clone();
            liveTweaked.NormalYearQuotaBase += 0.5f;
            Assert.Equal(SkillIntegralPreset.Custom, SkillIntegralPresets.ComparePreset(liveTweaked));
            Assert.Equal(SkillIntegralPreset.Custom, SkillIntegralPresets.ComparePreset(null));
        }

        [Fact]
        public void ComparePreset_WithDenominatorProbe_ChecksStatDenominatorsToo()
        {
            // 额度 = 标准、分母 = 现分母 ⇒ 标准
            Assert.Equal(SkillIntegralPreset.Standard,
                SkillIntegralPresets.ComparePreset(SkillIntegralQuotaValues.Defaults, _ => null));

            // 额度 = 标准但分母被调成宽松乘数 ⇒ 自定义（单看额度会误报「标准」）
            Func<string, float?> lenientDenominators = wire =>
            {
                ForgeStatEntry entry = FindEntry(wire);
                return entry == null ? null : entry.Denominator * 1.3f;
            };
            Assert.Equal(SkillIntegralPreset.Custom,
                SkillIntegralPresets.ComparePreset(SkillIntegralQuotaValues.Defaults, lenientDenominators));

            // 额度 + 分母都换成宽松档 ⇒ 宽松
            Assert.Equal(SkillIntegralPreset.Lenient,
                SkillIntegralPresets.ComparePreset(SkillIntegralPresets.Lenient.Quota, lenientDenominators));

            // 脏/未绑定分母（≤0）按 Core 缺省算 ⇒ 与标准档一致
            Assert.Equal(SkillIntegralPreset.Standard,
                SkillIntegralPresets.ComparePreset(SkillIntegralQuotaValues.Defaults, _ => 0f));
        }

        [Fact]
        public void PresetWrites_SpreadFourQuotaKeysPlusBoundDenominators()
        {
            IReadOnlyList<SkillIntegralPresetWrite> writes = SkillIntegralPresets.Writes(SkillIntegralPresets.Standard);
            // 4 个额度键（基础分 / 正常年份基数 / 超限基数 / 档位权重缩放）+ 54 个已绑定分母键
            // （2026-12-26 四条 Unpriced 转正：分母绑定键 50 → 54）
            Assert.Equal(4, BoundQuotaWrites(writes));
            Assert.Equal(SkillIntegralPresets.BoundDenominatorCount(), writes.Count - 4);
            Assert.Equal(54, SkillIntegralPresets.BoundDenominatorCount());

            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < writes.Count; i++) Assert.True(keys.Add(writes[i].Key), "键重复：" + writes[i].Key);

            Assert.Contains(SkillIntegralQuotaValues.KeyBasicScore, keys);
            Assert.Contains(SkillIntegralQuotaValues.KeyNormalYearQuotaBase, keys);
            // 第 5 批方案 A：超限基数 / 档位权重缩放恢复参与计分 ⇒ 四键全写
            Assert.Contains(SkillIntegralQuotaValues.KeyOverQuotaBase, keys);
            Assert.Contains(SkillIntegralQuotaValues.KeyOverQuotaWeightScale, keys);

            // 标准档写 = 现值（额度 = 常量，分母 = 词表缺省）
            for (int i = 0; i < writes.Count; i++)
            {
                Assert.True(writes[i].Value > 0f, "写值必须为正：" + writes[i].Key);
                if (!writes[i].IsDenominator) continue;
                ForgeStatEntry entry = FindEntry(writes[i].Key);
                Assert.NotNull(entry);
                Assert.Equal(entry.Denominator.Value, writes[i].Value, 4);
            }
        }

        [Fact]
        public void PresetWrites_FollowGroupMultiplier()
        {
            IReadOnlyList<SkillIntegralPresetWrite> writes = SkillIntegralPresets.Writes(SkillIntegralPresets.Strict);
            for (int i = 0; i < writes.Count; i++)
            {
                if (!writes[i].IsDenominator) continue;
                ForgeStatEntry entry = FindEntry(writes[i].Key);
                Assert.Equal(entry.Denominator.Value * 0.8f, writes[i].Value, 4);
            }
            // 空档位 / Custom ⇒ 空表（不炸）
            Assert.Empty(SkillIntegralPresets.Writes(null));
        }

        // ============================================================================================
        // ⑤ 全局主倍率（Core resolver 字段；a2 注伤害；引擎不计积分）
        // ============================================================================================

        [Fact]
        public void GlobalDamageMultiplier_DefaultsToOne_SanitizeFallsBackOnZeroOrNegative()
        {
            Assert.Equal(1f, SkillGovernanceLimitValues.Defaults.GlobalSkillDamageMultiplier, 6);

            var v = new SkillGovernanceLimitValues { GlobalSkillDamageMultiplier = 2.5f };
            v.Sanitize();
            Assert.Equal(2.5f, v.GlobalSkillDamageMultiplier, 6);

            var zero = new SkillGovernanceLimitValues { GlobalSkillDamageMultiplier = 0f };
            zero.Sanitize();
            Assert.Equal(1f, zero.GlobalSkillDamageMultiplier, 6);

            var negative = new SkillGovernanceLimitValues { GlobalSkillDamageMultiplier = -3f };
            negative.Sanitize();
            Assert.Equal(1f, negative.GlobalSkillDamageMultiplier, 6);

            var dirty = new SkillGovernanceLimitValues { GlobalSkillDamageMultiplier = float.NaN };
            dirty.Sanitize();
            Assert.Equal(1f, dirty.GlobalSkillDamageMultiplier, 6);
        }

        [Fact]
        public void GlobalDamageMultiplier_IsNotReadByIntegralEngine()
        {
            SkillDefV3 def = SimpleDamageDef();
            SkillIntegralEstimate before = SkillForgeIntegralRules.Estimate(def);

            var saved = SkillGovernanceRules.RuntimeLimits;
            try
            {
                var raised = SkillGovernanceLimitValues.Defaults.Clone();
                raised.GlobalSkillDamageMultiplier = 3f;
                SkillGovernanceRules.RuntimeLimits = raised;

                SkillIntegralEstimate after = SkillForgeIntegralRules.Estimate(def);
                Assert.Equal(before.Total, after.Total, 4);
                Assert.Equal(before.Quota, after.Quota, 4);
                Assert.Equal(before.Cost, after.Cost, 4);
            }
            finally
            {
                SkillGovernanceRules.RuntimeLimits = saved;
            }
        }

        // ============================================================================================
        // ⑥ E6：处决计价帽随 cfg（与写门同源，防「帽上调、计价仍按旧 0.3」的低计价洞）
        // ============================================================================================

        [Fact]
        public void PricedFinisherThreshold_FollowsRuntimeLimits()
        {
            SkillDefV3 def = ExecuteDef(0.6f);
            var saved = SkillGovernanceRules.RuntimeLimits;
            try
            {
                SkillGovernanceRules.RuntimeLimits = SkillGovernanceLimitValues.Defaults.Clone();
                float defaultCost = SkillForgeIntegralRules.Estimate(def).Cost;

                var raised = SkillGovernanceLimitValues.Defaults.Clone();
                raised.MaxFinisherHpThresholdSingle = 0.6f;
                SkillGovernanceRules.RuntimeLimits = raised;
                float raisedCost = SkillForgeIntegralRules.Estimate(def).Cost;

                // 0.3 → 0.6 = 多 6 档 × 每档 1 分（HpThresholdStep 0.05 / 每档 1 分）
                Assert.Equal(6f, raisedCost - defaultCost, 3);
            }
            finally
            {
                SkillGovernanceRules.RuntimeLimits = saved;
            }
        }

        // ---- 工具 ----

        private static int BoundQuotaWrites(IReadOnlyList<SkillIntegralPresetWrite> writes)
        {
            int count = 0;
            for (int i = 0; i < writes.Count; i++)
            {
                if (!writes[i].IsDenominator) count++;
            }
            return count;
        }

        private static ForgeStatEntry FindEntry(string wire)
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Wire, wire, StringComparison.Ordinal)) return all[i];
            }
            return null;
        }

        private static SkillDefV3 SimpleDamageDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_QUOTA_PROBE",
                WuhunId = "W01",
                School = "强攻",
                Name = "额度探针",
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
            };
            var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            block.Params["scale"] = "1.5";
            block.Params["type"] = "slash";
            def.Payloads.Add(block);
            return def;
        }

        private static SkillDefV3 ExecuteDef(float hpThreshold)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_EXEC_PROBE",
                WuhunId = "W01",
                School = "强攻",
                Name = "处决探针",
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    Execute = true,
                    HpThreshold = hpThreshold,
                    Multiplier = 2f,
                    Cost = 15f,
                },
            };
            var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            block.Params["scale"] = "1";
            block.Params["type"] = "slash";
            block.Params["execute"] = "1";
            block.Params["hp_threshold"] = hpThreshold.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            def.Payloads.Add(block);
            return def;
        }
    }
}
