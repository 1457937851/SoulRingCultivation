using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 数值配置批 b · 面板规则层契约锁（spec-forge-ui-integral-2026-12-10 §19 四 / §20 E5+E7+E11）：
    /// <para>① 治理帽 9 行清单（标签/单位/值域/步长/整数槽）+ 读值与值域收敛（只从入参 limits 读）；
    /// ② 额度 4 键 + 主倍率 5 行（读值走 QuotaValues/limits，脏值由 Effective* 收敛）；
    /// ③ 预设可套 3 档 + 派生标签（自定义切换文案）；
    /// ④ 属性分母按 <see cref="ForgeStatGroup"/> 分 5 组、合计 54 键，判据与预设一键套用**同源**；
    /// ⑤ 超帽尾句单源（<see cref="SkillForgeLimitRules.RuntimeEffectiveClause"/>）：规则层与面板**禁自拼**
    ///    「运行期按 X 生效」这半句（源码锁，变异靶：自拼 ⇒ 红）；
    /// ⑥ 上下界原因句（<see cref="SkillForgeDesignYearRules.OverQuotaReasonNote"/>）与 QuotaNote 尾接；
    /// ⑦ 面板接线锁（源码文本）：预设下拉/9 滑条/额度/分母编辑必须落到宿主唯一写面。</para>
    /// <para><b>串行口径</b>：本类写进程级静态（<see cref="SkillForgeIntegralRules.QuotaResolver"/> /
    /// <see cref="SkillForgeIntegralRules.StatDenominatorResolver"/> / <see cref="SkillGovernanceRules.RuntimeLimits"/>），
    /// 一律 try/finally 还原并挂 <c>StaticRuntimeState</c> 集合（与 SkillIntegralQuotaConfigTests 同族）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralBalanceRulesTests
    {
        // ============================================================================================
        // 一、治理帽 9 行清单
        // ============================================================================================

        [Fact]
        public void LimitRows_AreNineAndCoverEveryFieldInEnumOrder()
        {
            // spec §19 一：8 个治理上限里 hp_threshold 分单体/群体 ⇒ 面板 9 行（§20 E10 已纠正键数口径）。
            Assert.Equal(9, SkillIntegralBalanceRules.LimitRowCount);
            IReadOnlyList<SkillBalanceLimitSpec> rows = SkillIntegralBalanceRules.LimitRows;
            Assert.Equal(9, rows.Count);
            var seen = new HashSet<SkillBalanceLimit>();
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.True(seen.Add(rows[i].Field), "重复语义槽：" + rows[i].Field);
                Assert.Equal((SkillBalanceLimit)i, rows[i].Field); // 声明序 = 面板显示序 = 枚举序
                Assert.False(string.IsNullOrEmpty(rows[i].Label), "行标签为空：" + rows[i].Field);
                Assert.False(string.IsNullOrEmpty(rows[i].LimitField), "行缺 SkillForgeLimitRules 语义槽：" + rows[i].Field);
                Assert.True(rows[i].Min < rows[i].Max, "值域倒挂：" + rows[i].Field);
                Assert.True(rows[i].Step > 0f, "步长必须为正：" + rows[i].Field);
            }
            Assert.Equal(9, seen.Count);
        }

        [Fact]
        public void LimitRows_IntegerSlotsAreOnlySummonAndProjectile()
        {
            // 整数槽与写门 int.TryParse 同口径（SkillForgeLimitRules.IsIntegerSlot 的同一批键）。
            Assert.True(SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.SummonCount).IntegerOnly);
            Assert.True(SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.ProjectileCount).IntegerOnly);
            foreach (SkillBalanceLimit field in new[]
                     {
                         SkillBalanceLimit.DmgScale, SkillBalanceLimit.Radius, SkillBalanceLimit.EnemyTeleportMeters,
                         SkillBalanceLimit.FriendlyTeleportMeters, SkillBalanceLimit.ChannelSeconds,
                         SkillBalanceLimit.FinisherHpSingle, SkillBalanceLimit.FinisherHpGroup,
                     })
            {
                Assert.False(SkillIntegralBalanceRules.LimitSpec(field).IntegerOnly, "非整数槽：" + field);
            }
            // 两行处决线共用同一 SkillForgeLimitRules 语义槽（帽差异化由 limits 分类决定，面板不自分类）。
            Assert.Equal(SkillForgeLimitRules.FieldFinisherHpThreshold,
                SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.FinisherHpSingle).LimitField);
            Assert.Equal(SkillForgeLimitRules.FieldFinisherHpThreshold,
                SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.FinisherHpGroup).LimitField);
        }

        [Fact]
        public void ReadLimit_ComesFromTheGivenInstanceOnly()
        {
            var limits = new SkillGovernanceLimitValues();
            Assert.Equal(limits.MaxDmgScale, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.DmgScale, limits), 6);
            Assert.Equal(limits.MaxRadiusMeters, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.Radius, limits), 6);
            Assert.Equal(limits.MaxSummonsPerSkillCast, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.SummonCount, limits), 6);
            Assert.Equal(limits.MaxProjectilesPerCast, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.ProjectileCount, limits), 6);
            Assert.Equal(limits.EnemyTeleportMaxMeters, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.EnemyTeleportMeters, limits), 6);
            Assert.Equal(limits.FriendlyTeleportMaxMeters, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.FriendlyTeleportMeters, limits), 6);
            Assert.Equal(limits.MaxChannelSeconds, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.ChannelSeconds, limits), 6);
            Assert.Equal(limits.MaxFinisherHpThresholdSingle, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.FinisherHpSingle, limits), 6);
            Assert.Equal(limits.MaxFinisherHpThresholdGroup, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.FinisherHpGroup, limits), 6);

            // 改实例 ⇒ 读值跟着变（禁把默认值写死在读值里）。
            limits.MaxDmgScale = 12.5f;
            limits.MaxFinisherHpThresholdGroup = 0.45f;
            Assert.Equal(12.5f, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.DmgScale, limits), 6);
            Assert.Equal(0.45f, SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.FinisherHpGroup, limits), 6);

            // null ⇒ 缺省快照（不炸、不返回 0）。
            Assert.Equal(SkillGovernanceLimitValues.Defaults.MaxRadiusMeters,
                SkillIntegralBalanceRules.ReadLimit(SkillBalanceLimit.Radius, null), 6);
        }

        [Fact]
        public void TrySanitizeLimit_ClampsRoundsAndRejectsDirty()
        {
            float v;
            // 整数槽取整（面板「+」连点不会写出 24.7 这种写门看不懂的值）
            Assert.True(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.SummonCount, 18.7f, out v));
            Assert.Equal(19f, v, 6);
            // 值域钳制（面板安全顶 = spec 的 Max，不是治理语义）
            SkillBalanceLimitSpec dmg = SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.DmgScale);
            Assert.True(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.DmgScale, 9999f, out v));
            Assert.Equal(dmg.Max, v, 6);
            Assert.True(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.DmgScale, 0f, out v));
            Assert.Equal(dmg.Min, v, 6);
            // 比例两行 0 合法（= 禁用该档处决线），下界就是 0
            Assert.True(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.FinisherHpGroup, 0f, out v));
            Assert.Equal(0f, v, 6);
            // 脏值 ⇒ false（调用方按「不改」处理）
            Assert.False(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.Radius, float.NaN, out v));
            Assert.False(SkillIntegralBalanceRules.TrySanitizeLimit(SkillBalanceLimit.Radius, float.PositiveInfinity, out v));
        }

        [Fact]
        public void StepLimit_MovesOneStepAndStopsAtBounds()
        {
            float baseRadius = SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.Radius).Min;
            Assert.Equal(baseRadius + 1f, SkillIntegralBalanceRules.StepLimit(SkillBalanceLimit.Radius, baseRadius, 1), 6);
            Assert.Equal(baseRadius, SkillIntegralBalanceRules.StepLimit(SkillBalanceLimit.Radius, baseRadius, -1), 6);
            float max = SkillIntegralBalanceRules.LimitSpec(SkillBalanceLimit.Radius).Max;
            Assert.Equal(max, SkillIntegralBalanceRules.StepLimit(SkillBalanceLimit.Radius, max, 1), 6);
            // 处决线步长 0.05：0 → 0.05 → 0.1（浮点比较用 4 位容差）
            Assert.Equal(0.05f, SkillIntegralBalanceRules.StepLimit(SkillBalanceLimit.FinisherHpSingle, 0f, 1), 4);
        }

        [Fact]
        public void FormatLimit_ShowsPercentForThresholdsAndTrimmedNumbersOtherwise()
        {
            Assert.Equal("0.3（30%）", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.FinisherHpSingle, 0.3f));
            Assert.Equal("0.1（10%）", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.FinisherHpGroup, 0.1f));
            Assert.Equal("12", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.SummonCount, 12f));
            Assert.Equal("10", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.DmgScale, 10f));
            Assert.Equal("1800", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.ChannelSeconds, 1800f));
            Assert.Equal("2.5", SkillIntegralBalanceRules.FormatLimit(SkillBalanceLimit.Radius, 2.5f));
        }

        // ============================================================================================
        // 二、额度 4 键 + 全局主倍率
        // ============================================================================================

        [Fact]
        public void QuotaRows_AreFiveAndIncludeGlobalMultiplier()
        {
            Assert.Equal(5, SkillIntegralBalanceRules.QuotaRowCount);
            IReadOnlyList<SkillBalanceQuotaSpec> rows = SkillIntegralBalanceRules.QuotaRows;
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.Equal((SkillBalanceQuota)i, rows[i].Field);
                Assert.False(string.IsNullOrEmpty(rows[i].Label), "额度行标签为空：" + rows[i].Field);
                Assert.True(rows[i].Min <= rows[i].Max, "值域倒挂：" + rows[i].Field);
                Assert.True(rows[i].Step > 0f, "步长必须为正：" + rows[i].Field);
            }
            // 主倍率的行标签必须自曝「不计积分」（spec §18 三：主倍率乘所有技能伤害但不计积分）。
            Assert.Contains("不计积分", SkillIntegralBalanceRules.QuotaSpec(SkillBalanceQuota.GlobalDamageMultiplier).Label);
        }

        [Fact]
        public void ReadQuota_UsesInjectedValuesAndMainMultiplierFromLimits()
        {
            Func<SkillIntegralQuotaValues> oldResolver = SkillForgeIntegralRules.QuotaResolver;
            SkillGovernanceLimitValues oldLimits = SkillGovernanceRules.RuntimeLimits;
            try
            {
                SkillForgeIntegralRules.QuotaResolver = delegate
                {
                    return new SkillIntegralQuotaValues { BasicScore = 33f, NormalYearQuotaBase = 4.5f, OverQuotaBase = 7f, OverQuotaWeightScale = 0.5f };
                };
                var limits = new SkillGovernanceLimitValues { GlobalSkillDamageMultiplier = 1.75f };
                Assert.Equal(33f, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.BasicScore, limits), 6);
                Assert.Equal(4.5f, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.NormalYearQuotaBase, limits), 6);
                Assert.Equal(7f, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.OverQuotaBase, limits), 6);
                Assert.Equal(0.5f, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.OverQuotaWeightScale, limits), 6);
                Assert.Equal(1.75f, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.GlobalDamageMultiplier, limits), 6);

                // 脏值（负基础分 / 0 正常基数）⇒ Effective* 回落缺省（收敛单源在额度实例，本层不重复判）
                SkillForgeIntegralRules.QuotaResolver = delegate
                {
                    return new SkillIntegralQuotaValues { BasicScore = -5f, NormalYearQuotaBase = 0f };
                };
                Assert.Equal(SkillIntegralRates.BasicScore, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.BasicScore, limits), 6);
                Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, SkillIntegralBalanceRules.ReadQuota(SkillBalanceQuota.NormalYearQuotaBase, limits), 6);
            }
            finally
            {
                SkillForgeIntegralRules.QuotaResolver = oldResolver;
                SkillGovernanceRules.RuntimeLimits = oldLimits;
            }
        }

        [Fact]
        public void TrySanitizeQuota_ClampsAndRejectsDirty()
        {
            float v;
            SkillBalanceQuotaSpec basic = SkillIntegralBalanceRules.QuotaSpec(SkillBalanceQuota.BasicScore);
            Assert.True(SkillIntegralBalanceRules.TrySanitizeQuota(SkillBalanceQuota.BasicScore, -10f, out v));
            Assert.Equal(basic.Min, v, 6);
            Assert.True(SkillIntegralBalanceRules.TrySanitizeQuota(SkillBalanceQuota.BasicScore, 9999f, out v));
            Assert.Equal(basic.Max, v, 6);
            Assert.False(SkillIntegralBalanceRules.TrySanitizeQuota(SkillBalanceQuota.BasicScore, float.NaN, out v));
            // 主倍率下界 0.1（0 = 关掉伤害没有语义；真脏值由 Limits().Sanitize 回落 1.0）
            Assert.True(SkillIntegralBalanceRules.TrySanitizeQuota(SkillBalanceQuota.GlobalDamageMultiplier, 0f, out v));
            Assert.Equal(0.1f, v, 6);
        }

        [Fact]
        public void StepQuota_MovesOneStep()
        {
            Assert.Equal(21f, SkillIntegralBalanceRules.StepQuota(SkillBalanceQuota.BasicScore, 20f, 1), 6);
            Assert.Equal(19f, SkillIntegralBalanceRules.StepQuota(SkillBalanceQuota.BasicScore, 20f, -1), 6);
            Assert.Equal(3.5f, SkillIntegralBalanceRules.StepQuota(SkillBalanceQuota.NormalYearQuotaBase, 3.4f, 1), 4);
        }

        // ============================================================================================
        // 三、预设档与派生标签（自定义切换）
        // ============================================================================================

        [Fact]
        public void SelectablePresets_AreThreeAndLabelsComeFromSingleSource()
        {
            IReadOnlyList<SkillIntegralPreset> presets = SkillIntegralBalanceRules.SelectablePresets;
            Assert.Equal(3, presets.Count);
            Assert.Equal(SkillIntegralPreset.Lenient, presets[0]);
            Assert.Equal(SkillIntegralPreset.Standard, presets[1]);
            Assert.Equal(SkillIntegralPreset.Strict, presets[2]);
            foreach (SkillIntegralPreset p in presets)
            {
                Assert.Equal(SkillIntegralPresets.Name(p), SkillIntegralBalanceRules.PresetButtonLabel(p));
                Assert.NotNull(SkillIntegralPresets.Of(p)); // 三档都必须真能套（Of ≠ null）
            }
            Assert.Equal("宽松", SkillIntegralBalanceRules.PresetButtonLabel(SkillIntegralPreset.Lenient));
            Assert.Equal("标准", SkillIntegralBalanceRules.PresetButtonLabel(SkillIntegralPreset.Standard));
            Assert.Equal("严格", SkillIntegralBalanceRules.PresetButtonLabel(SkillIntegralPreset.Strict));
        }

        [Fact]
        public void DerivedPresetLabel_ExplainsCustomMode()
        {
            string standard = SkillIntegralBalanceRules.DerivedPresetLabel(SkillIntegralPreset.Standard);
            Assert.Contains("当前模式：标准", standard);
            Assert.DoesNotContain("自定义", standard);
            string custom = SkillIntegralBalanceRules.DerivedPresetLabel(SkillIntegralPreset.Custom);
            Assert.Contains("当前模式：自定义", custom);
            Assert.Contains("一键套回", custom); // 自定义不是死胡同：告诉玩家怎么回去
        }

        [Fact]
        public void PresetWrites_AppliedToResolvers_DeriveThatPresetLabel()
        {
            // 端到端（不碰 cfg）：把某档的「批量写逐键」摊平表喂进两个注入点 ⇒ ComparePreset 应派生该档；
            // 再改一个分母 ⇒ 立刻变「自定义」。这条链覆盖「一键套用 ⇒ 派生标签」的判定侧。
            Func<SkillIntegralQuotaValues> oldQuota = SkillForgeIntegralRules.QuotaResolver;
            Func<string, float?> oldDen = SkillForgeIntegralRules.StatDenominatorResolver;
            var denValues = new Dictionary<string, float>(StringComparer.Ordinal);
            var quota = new SkillIntegralQuotaValues();
            try
            {
                foreach (SkillIntegralPresetProfile profile in SkillIntegralPresets.All)
                {
                    denValues.Clear();
                    foreach (SkillIntegralPresetWrite write in SkillIntegralPresets.Writes(profile))
                    {
                        if (write.IsDenominator) denValues[write.Key] = write.Value;
                        else ApplyQuotaWrite(quota, write.Key, write.Value);
                    }
                    SkillIntegralQuotaValues snapshot = quota.Clone();
                    SkillForgeIntegralRules.QuotaResolver = delegate { return snapshot; };
                    SkillForgeIntegralRules.StatDenominatorResolver = delegate (string wire)
                    {
                        float d;
                        return denValues.TryGetValue(wire, out d) ? (float?)d : null;
                    };
                    Assert.Equal(profile.Preset,
                        SkillIntegralPresets.ComparePreset(SkillForgeIntegralRules.QuotaValues(), SkillForgeIntegralRules.StatDenominatorResolver));
                }

                // 自定义切换：只改一个分母 ⇒ 不再匹配任何档
                string firstWire = null;
                foreach (KeyValuePair<string, float> pair in denValues)
                {
                    firstWire = pair.Key;
                    break;
                }
                Assert.NotNull(firstWire);
                denValues[firstWire] = denValues[firstWire] * 1.37f;
                Assert.Equal(SkillIntegralPreset.Custom,
                    SkillIntegralPresets.ComparePreset(SkillForgeIntegralRules.QuotaValues(), SkillForgeIntegralRules.StatDenominatorResolver));
            }
            finally
            {
                SkillForgeIntegralRules.QuotaResolver = oldQuota;
                SkillForgeIntegralRules.StatDenominatorResolver = oldDen;
            }
        }

        private static void ApplyQuotaWrite(SkillIntegralQuotaValues quota, string key, float value)
        {
            if (key == SkillIntegralQuotaValues.KeyBasicScore) quota.BasicScore = value;
            else if (key == SkillIntegralQuotaValues.KeyNormalYearQuotaBase) quota.NormalYearQuotaBase = value;
            else if (key == SkillIntegralQuotaValues.KeyOverQuotaBase) quota.OverQuotaBase = value;
            else if (key == SkillIntegralQuotaValues.KeyOverQuotaWeightScale) quota.OverQuotaWeightScale = value;
            else Assert.Fail("未知额度键：" + key);
        }

        // ============================================================================================
        // 四、属性分母 54 键 / 5 组
        // ============================================================================================

        [Fact]
        public void DenominatorGroups_AreFiveWithLabelsFromVocabulary()
        {
            IReadOnlyList<ForgeStatGroup> groups = SkillIntegralBalanceRules.Groups;
            Assert.Equal(5, groups.Count);
            var labels = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < groups.Count; i++)
            {
                Assert.Equal((ForgeStatGroup)i, groups[i]);
                string label = SkillIntegralBalanceRules.GroupLabel(groups[i]);
                Assert.False(string.IsNullOrEmpty(label));
                Assert.True(labels.Add(label), "分组中文名重复：" + label);
                Assert.Equal(ForgeStatVocabulary.GroupLabel(groups[i]), label); // 单一真源（禁面板另写一份）
            }
        }

        [Fact]
        public void DenominatorRows_TotalFiftyFourAndMatchPresetWriteSurface()
        {
            // 判据与预设一键套用同源：能显示 = 能套写 = 能编辑（防「套了 54 键、面板只显示 52 键」漂移）。
            Assert.Equal(SkillIntegralPresets.BoundDenominatorCount(), SkillIntegralBalanceRules.BoundDenominatorTotal());
            // 2026-12-26 四条 Unpriced 转正：50 → 54（Percent 38 + Flat 12 + OneShot 4）
            Assert.Equal(54, SkillIntegralBalanceRules.BoundDenominatorTotal());

            int sum = 0;
            var wires = new HashSet<string>(StringComparer.Ordinal);
            for (int g = 0; g < SkillIntegralBalanceRules.Groups.Count; g++)
            {
                IReadOnlyList<SkillBalanceDenominatorRow> rows = SkillIntegralBalanceRules.DenominatorRows(SkillIntegralBalanceRules.Groups[g]);
                Assert.True(rows.Count > 0, "分组无行：" + SkillIntegralBalanceRules.Groups[g]);
                for (int i = 0; i < rows.Count; i++)
                {
                    Assert.False(string.IsNullOrEmpty(rows[i].Wire));
                    Assert.False(string.IsNullOrEmpty(rows[i].Label));
                    Assert.True(rows[i].CoreDefault > 0f);
                    Assert.True(wires.Add(rows[i].Wire), "分母 wire 跨组重复：" + rows[i].Wire);
                    sum++;
                }
            }
            Assert.Equal(SkillIntegralBalanceRules.BoundDenominatorTotal(), sum);
        }

        [Fact]
        public void DenominatorOf_FollowsResolverAndFallsBackOnDirty()
        {
            Func<string, float?> oldDen = SkillForgeIntegralRules.StatDenominatorResolver;
            try
            {
                string wire = SkillIntegralBalanceRules.DenominatorRows(ForgeStatGroup.Damage)[0].Wire;
                float coreDefault = SkillForgeIntegralRules.Denominator(wire);
                SkillForgeIntegralRules.StatDenominatorResolver = delegate { return 7.5f; };
                Assert.Equal(7.5f, SkillIntegralBalanceRules.DenominatorOf(wire), 6);
                // ≤ 0 / 非有限 ⇒ 回落出厂（引擎口径单源，本层不自己判）
                SkillForgeIntegralRules.StatDenominatorResolver = delegate { return -1f; };
                Assert.Equal(coreDefault, SkillIntegralBalanceRules.DenominatorOf(wire), 6);
            }
            finally
            {
                SkillForgeIntegralRules.StatDenominatorResolver = oldDen;
            }
        }

        [Fact]
        public void TrySanitizeDenominator_RejectsNonPositive()
        {
            float v;
            Assert.False(SkillIntegralBalanceRules.TrySanitizeDenominator(0f, out v));
            Assert.False(SkillIntegralBalanceRules.TrySanitizeDenominator(-3f, out v));
            Assert.False(SkillIntegralBalanceRules.TrySanitizeDenominator(float.NaN, out v));
            Assert.True(SkillIntegralBalanceRules.TrySanitizeDenominator(2.5f, out v));
            Assert.Equal(2.5f, v, 6);
            Assert.True(SkillIntegralBalanceRules.TrySanitizeDenominator(1e9f, out v));
            Assert.Equal(10000f, v, 6);
        }

        // ============================================================================================
        // 五、超帽尾句单源（E5）与查看已实装技能提示
        // ============================================================================================

        [Fact]
        public void RuntimeEffectiveClause_IsTheSameHalfSentenceAsTheWriteGateTail()
        {
            // 单源锁：写门整句 == 前段 + 「内置与历史值」 + 同一半句（改半句必两边一起动）。
            string field = SkillForgeLimitRules.FieldDmgScale;
            var limits = new SkillGovernanceLimitValues();
            float limit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(field, limits.MaxDmgScale + 1f, limits, out limit, out message));
            Assert.Equal("保存将被拒绝；内置与历史值" + SkillForgeLimitRules.RuntimeEffectiveClause(field, limit), message.Substring(message.IndexOf("，", StringComparison.Ordinal) + 1));
        }

        [Fact]
        public void LimitRuntimeHint_UsesTheSingleSourceClause()
        {
            // 面板 9 行右侧提示必须由 Core 半句拼出（禁自拼）；变异靶：改自拼 ⇒ 本断言与源码锁双红。
            SkillGovernanceLimitValues oldLimits = SkillGovernanceRules.RuntimeLimits;
            try
            {
                var limits = new SkillGovernanceLimitValues { MaxRadiusMeters = 22f };
                SkillGovernanceRules.RuntimeLimits = limits;
                string hint = SkillIntegralBalanceRules.LimitRuntimeHint(SkillBalanceLimit.Radius);
                Assert.Equal(SkillForgeLimitRules.RuntimeEffectiveClause(SkillForgeLimitRules.FieldRadius, 22f) + " 米", hint);
                Assert.Contains("运行期按 22 米 生效", hint);
            }
            finally
            {
                SkillGovernanceRules.RuntimeLimits = oldLimits;
            }
        }

        [Fact]
        public void InstalledOverCapNote_SaysWorldCapAndRuntimeValue()
        {
            var limits = new SkillGovernanceLimitValues();
            string note = SkillForgeLimitRules.InstalledOverCapNote(SkillForgeLimitRules.FieldRadius, limits.MaxRadiusMeters + 4f, limits);
            Assert.NotNull(note);
            Assert.StartsWith("当前世界帽 ", note);
            Assert.Contains("你设定 ", note);
            Assert.Contains("超出，", note);
            Assert.Contains(SkillForgeLimitRules.RuntimeEffectiveClause(SkillForgeLimitRules.FieldRadius, limits.MaxRadiusMeters), note);

            // 未超帽 / 未登记 / 整数槽小数 ⇒ null（零噪声；与写门同一批排除条件）
            Assert.Null(SkillForgeLimitRules.InstalledOverCapNote(SkillForgeLimitRules.FieldRadius, limits.MaxRadiusMeters, limits));
            Assert.Null(SkillForgeLimitRules.InstalledOverCapNote("not_a_governed_field", 9999f, limits));
            Assert.Null(SkillForgeLimitRules.InstalledOverCapNote(SkillForgeLimitRules.FieldSummonCount, limits.MaxSummonsPerSkillCast + 0.5f, limits));
        }

        // ============================================================================================
        // 六、上下界超额原因句（E11）
        // ============================================================================================

        [Fact]
        public void OverQuotaReasonNote_ExplainsLowerAndUpperWorldCaps()
        {
            // 下界位面（设计年份 > 本世界槽上限）⇒ 超额额外 +N
            int cap = SkillForgeIntegralRules.SlotCap(3);
            int over = (int)(cap * 1.2f) + 1;
            string lower = SkillForgeDesignYearRules.OverQuotaReasonNote(3, over);
            Assert.Contains("当前世界第 3 环位年限上限 " + cap + " 年", lower);
            Assert.Contains("低于你设定时 " + over + " 年", lower);
            Assert.Contains("超额额外 +", lower);
            // fix 批 2 · D-15（尘拍板）：下界句尾的「（下界）」连括号删除（程序内部语不进玩家文案）。
            Assert.DoesNotContain("（下界）", lower);
            // 防「整句删」：句尾仍以超限额外积分的数值收尾（与生产端同一 0.## 四舍五入口径）。
            float expectedOverQuota;
            float ignoredBase, ignoredYear;
            SkillForgeIntegralRules.QuotaBreakdown(3, over, out ignoredBase, out ignoredYear, out expectedOverQuota);
            double tailValue = Math.Round((double)expectedOverQuota, 2, MidpointRounding.AwayFromZero);
            Assert.EndsWith(tailValue.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), lower);

            // 上界位面（设计年份 ≤ 本世界槽上限）⇒ 无超额额外
            string upper = SkillForgeDesignYearRules.OverQuotaReasonNote(3, Math.Max(1, cap - 1));
            Assert.Contains("不低于你设定时", upper);
            Assert.Contains("无超额额外（上界", upper);

            // 没填（0）⇒ 文案区分：恒不超限，不是被削（第 2 轮术语统一：「缺省设计年份」→「没填超限年份」）
            string dflt = SkillForgeDesignYearRules.OverQuotaReasonNote(3, 0);
            Assert.Contains("没填超限年份", dflt);
            Assert.Contains("恒无超额额外", dflt);
            Assert.DoesNotContain("设计年份", dflt);
        }

        [Fact]
        public void QuotaNote_AppendsReasonSentence_AndKeepsLegacyCoreWording()
        {
            // 断言口径（第 2 轮术语统一后：没填超限年份 / 正常年份积分 / 超限额外积分 / 只能用来买额外强化项）
            // 必须保留——面板同屏多行共用（按新口径同步，不是放宽）。
            string dflt = SkillForgeDesignYearRules.QuotaNote(3, 0);
            Assert.Contains("没填超限年份", dflt);
            Assert.Contains("正常年份积分", dflt);
            Assert.Contains("超限额外积分", dflt);
            Assert.Contains("只能用来买额外强化项", dflt);
            Assert.Contains("恒无超额额外", dflt); // 新尾句

            int cap = SkillForgeIntegralRules.SlotCap(3);
            int design = (int)(cap * 1.2f);
            string note = SkillForgeDesignYearRules.QuotaNote(3, design);
            Assert.Contains("超限年份 " + design + " 年", note);
            // fix 批 2 · D-15：QuotaNote 尾接的下界句同样不再带「（下界）」。
            Assert.DoesNotContain("（下界）", note);
            Assert.Contains("超额额外 +", note);
            Assert.EndsWith(SkillForgeDesignYearRules.OverQuotaReasonNote(3, design), note);
        }

        // ============================================================================================
        // 六之二、已实装技能超帽扫描（管理库详情消费面）
        // ============================================================================================

        [Fact]
        public void InstalledOverCapNotes_SaysWorldCapForBuiltinOverAgedRows()
        {
            var limits = new SkillGovernanceLimitValues();
            // 缺省帽下完全合规的小技能 ⇒ 空表（不渲染，零噪声）
            var clean = new SkillDefV3 { SkillId = "dd_probe_clean", DmgScale = 1f, Payloads = new List<SkillDefPayloadV3>() };
            Assert.Empty(SkillIntegralBalanceRules.InstalledOverCapNotes(clean, limits));
            Assert.Empty(SkillIntegralBalanceRules.InstalledOverCapNotes(null, limits));

            // dmg_scale 超帽 ⇒ 一句「当前世界帽 X，你设定 Y 超出，运行期按 X 生效」
            var heavy = new SkillDefV3 { SkillId = "dd_probe_heavy", DmgScale = limits.MaxDmgScale + 3f, Payloads = new List<SkillDefPayloadV3>() };
            IReadOnlyList<string> notes = SkillIntegralBalanceRules.InstalledOverCapNotes(heavy, limits);
            Assert.Single(notes);
            Assert.StartsWith("当前世界帽 ", notes[0]);
            Assert.Contains("运行期按 ", notes[0]);
            Assert.Contains("生效", notes[0]);

            // 几何半径（target_params.radius）超帽 ⇒ 也报（键→槽映射走 TargetParamField 单源）
            var wide = new SkillDefV3 { SkillId = "dd_probe_wide", DmgScale = 1f, Payloads = new List<SkillDefPayloadV3>() };
            wide.TargetParams["radius"] = (limits.MaxRadiusMeters + 2f).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Single(SkillIntegralBalanceRules.InstalledOverCapNotes(wide, limits));

            // 处决线：群体形态 0.3 撞缺省群体帽 0.1 ⇒ 走 TryCheckFinisherThreshold 的内置尾句（含「运行期按」）
            // F12（D27 item11）：超帽扫描改看 Enabled && Execute，且自定义判定按 skill_id 形态实判
            // （内置基线形态 W05_A02a 仍走「内置定义只提示不拦载，运行期按…生效」尾句）。
            var finisher = new SkillDefV3
            {
                SkillId = "W05_A02a",
                DmgScale = 1f,
                Payloads = new List<SkillDefPayloadV3>(),
                // 无载荷 ⇒ 分类为单体（帽 0.3）⇒ 用 0.5 才真超帽（0.3 撞的是群体帽，那是另一种分类）
                FinisherWindow = new SkillDefFinisherWindowV3 { Enabled = true, Execute = true, HpThreshold = 0.5f },
            };
            IReadOnlyList<string> finisherNotes = SkillIntegralBalanceRules.InstalledOverCapNotes(finisher, limits);
            Assert.Single(finisherNotes);
            Assert.Contains("处决线上限", finisherNotes[0]);
            Assert.Contains("运行期按", finisherNotes[0]);

            // 自定义形态 id ⇒ 尾句据实写「保存将被拒绝」，不再误写「内置定义只提示不拦载」
            var customFinisher = new SkillDefV3
            {
                SkillId = "dd_probe_finisher",
                DmgScale = 1f,
                Payloads = new List<SkillDefPayloadV3>(),
                FinisherWindow = new SkillDefFinisherWindowV3 { Enabled = true, Execute = true, HpThreshold = 0.5f },
            };
            IReadOnlyList<string> customNotes = SkillIntegralBalanceRules.InstalledOverCapNotes(customFinisher, limits);
            Assert.Single(customNotes);
            Assert.Contains("保存将被拒绝", customNotes[0]);
            Assert.DoesNotContain("内置定义只提示不拦载", customNotes[0]);

            // 关掉即死（含旧残留 Enabled=true/Execute=false）⇒ 不再出超帽行
            var residual = new SkillDefV3
            {
                SkillId = "dd_probe_residual",
                DmgScale = 1f,
                Payloads = new List<SkillDefPayloadV3>(),
                FinisherWindow = new SkillDefFinisherWindowV3 { Enabled = true, Execute = false, HpThreshold = 0.5f },
            };
            Assert.Empty(SkillIntegralBalanceRules.InstalledOverCapNotes(residual, limits));
        }

        [Fact]
        public void SourceLock_DetailPanelConsumesInstalledOverCapSingleSource()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillLibraryAdminPanel.cs"));
            // ① 超帽句必须来自 Core 扫描（禁面板自拼「当前世界帽 X…运行期按 Y 生效」）
            Assert.Contains("SkillIntegralBalanceRules.InstalledOverCapNotes(", panel);
            Assert.DoesNotContain("运行期按", panel);
            // ② 内置段也要报超帽（旧行为是「不跑治理闸评估」一句了事 ⇒ 漏掉 W05_A02a 这类 0.3→0.1 的典型）
            Assert.Contains("超帽（内置只读段不跑治理闸", panel);
            // ③ 切回技能库页必须重算剩余积分（重读定义 + 重跑治理闸），否则「换了预设分数不变」是假实时
            string switchBody = SourceLockKit.ExtractMethodBody(panel, "private static void SwitchPage(SkillLibPage page)");
            Assert.Contains("LoadEntries();", switchBody);
            Assert.Contains("Refresh();", switchBody);
        }

        // ============================================================================================
        // 七、实时重算预览
        // ============================================================================================

        [Fact]
        public void QuotaPreviewLine_FollowsQuotaResolverImmediately()
        {
            Func<SkillIntegralQuotaValues> oldQuota = SkillForgeIntegralRules.QuotaResolver;
            try
            {
                SkillForgeIntegralRules.QuotaResolver = null;
                string before = SkillIntegralBalanceRules.QuotaPreviewLine(9, 0);
                Assert.Contains("额度合计", before);
                Assert.Contains("基础 ", before);
                Assert.Contains("正常年份 ", before);
                Assert.Contains("超限额外 ", before);

                SkillForgeIntegralRules.QuotaResolver = delegate { return new SkillIntegralQuotaValues { BasicScore = 99f }; };
                string after = SkillIntegralBalanceRules.QuotaPreviewLine(9, 0);
                Assert.NotEqual(before, after);   // 改额度 ⇒ 预览立刻变（「实时重算」的判据面）
                Assert.Contains("基础 99", after);

                // 数值与公式同源（不抄系数）：合计 == QuotaBreakdown 三段之和
                float b, y, o;
                SkillForgeIntegralRules.QuotaBreakdown(9, 0, out b, out y, out o);
                Assert.Contains("额度合计 " + (b + y + o).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), after);
            }
            finally
            {
                SkillForgeIntegralRules.QuotaResolver = oldQuota;
            }
        }

        // ============================================================================================
        // 八、源码锁：面板禁自拼尾句 + 必须落到宿主唯一写面（变异靶三枚的检出面）
        // ============================================================================================

        [Fact]
        public void SourceLock_BalanceRulesDoNotComposeTheRuntimeClause()
        {
            string code = SourceLockKit.StripComments(Src("src", "Core", "SkillIntegralBalanceRules.cs"));
            Assert.Contains("SkillForgeLimitRules.RuntimeEffectiveClause(", code);
            // 禁自拼：本文件不得出现「运行期按」字面（那是 TailOf/RuntimeEffectiveClause 的私有措辞）
            Assert.DoesNotContain("运行期按", code);
        }

        [Fact]
        public void SourceLock_PanelConsumesCoreSingleSources()
        {
            string view = SourceLockKit.StripComments(Src("src", "IntegralBalanceView.cs"));
            Assert.True(PanelWiringHolds(view),
                "积分平衡页接线锁不符（预设入口 / 写面 / 提示单源 / 分组单源 / 实时预览 至少一项缺失）");
        }

        /// <summary>
        /// 积分平衡页接线判据（提成纯函数：源码锁与变异靶共用同一把尺，禁两处各写一份）。
        /// <para>五项：① 预设入口真接线（D4：批量写 + 派生标签）；② 三类编辑全走宿主唯一写面且面板不直写 cfg；
        /// ③ 提示文案取 Core 单源（零自拼「运行期按」）；④ 分母分组走 Core 单源；⑤ 实时重算预览。</para>
        /// </summary>
        private static bool PanelWiringHolds(string view)
        {
            if (view == null) return false;
            // ① 预设入口真接线（D4）
            if (!view.Contains("SkillGovernanceConfig.ApplyPresetAndRefresh(")) return false;
            if (!view.Contains("SkillGovernanceConfig.CurrentIntegralPreset(")) return false;
            if (!view.Contains("SkillIntegralBalanceRules.DerivedPresetLabel(")) return false;
            // ② 唯一写面（面板直写 ConfigEntry = 绕过 Sanitize + 快照刷新）
            if (!view.Contains("SkillGovernanceConfig.WriteLimit(")) return false;
            if (!view.Contains("SkillGovernanceConfig.WriteQuota(")) return false;
            if (!view.Contains("SkillGovernanceConfig.WriteStatDenominator(")) return false;
            if (view.Contains(".CfgMaxDmgScale.Value")) return false;
            if (view.Contains(".CfgGlobalSkillDamageMultiplier.Value")) return false;
            // ③ 事实句单源（禁自拼半句）
            if (view.Contains("运行期按")) return false;
            if (!view.Contains("SkillIntegralBalanceRules.LimitRuntimeHint(")) return false;
            // ④ 分组单源
            if (!view.Contains("SkillIntegralBalanceRules.DenominatorRows(")) return false;
            if (!view.Contains("SkillIntegralBalanceRules.GroupLabel(")) return false;
            // ⑤ 实时重算预览
            if (!view.Contains("SkillIntegralBalanceRules.QuotaPreviewLine(")) return false;
            return true;
        }

        // ============================================================================================
        // 八之二、变异靶（内存字符串替换，不落盘；断言同一把锁在副本上判红）
        // ============================================================================================

        [Fact]
        public void Mutation_FourWiringTargets_TurnTheirLocksRed()
        {
            string view = SourceLockKit.StripComments(Src("src", "IntegralBalanceView.cs"));
            Assert.True(PanelWiringHolds(view), "基线必须先绿，否则变异无法证明检出面");

            // M1（D4）：预设入口去接线 —— 不再调宿主批量写（只留派生标签显示）
            string m1 = view.Replace("SkillGovernanceConfig.ApplyPresetAndRefresh(", "NoopApply(");
            Assert.NotEqual(view, m1);
            Assert.False(PanelWiringHolds(m1), "M1 存活：预设入口去掉批量写后锁没抓住");

            // M2（E5）：超帽提示自拼 —— 用字面「运行期按 X 生效」替掉 Core 单源调用
            string m2 = view.Replace("SkillIntegralBalanceRules.LimitRuntimeHint(field)",
                "\"运行期按 \" + value + \" 生效\"");
            Assert.NotEqual(view, m2);
            Assert.False(PanelWiringHolds(m2), "M2 存活：自拼尾句后单源锁没抓住");

            // M3（§19 一）：治理帽编辑去 cfg 写 —— 只刷界面不写配置
            string m3 = view.Replace("SkillGovernanceConfig.WriteLimit(field, next);", "next = next;");
            Assert.NotEqual(view, m3);
            Assert.False(PanelWiringHolds(m3), "M3 存活：去掉 cfg 写后锁没抓住");

            // M4（§19 五）：实时重算去 —— 不再重算额度预览
            string m4 = view.Replace("SkillIntegralBalanceRules.QuotaPreviewLine(SkillForgeDesignYearRules.SlotCount, 0)", "\"\"");
            Assert.NotEqual(view, m4);
            Assert.False(PanelWiringHolds(m4), "M4 存活：去掉实时预览后锁没抓住");
        }

        [Fact]
        public void SourceLock_HostWriteSurfaceCoversAllNineLimitSlots()
        {
            string cfg = SourceLockKit.StripComments(Src("src", "SkillGovernanceConfig.cs"));
            string body = SourceLockKit.ExtractMethodBody(cfg, "public static bool WriteLimit(SkillBalanceLimit field, float value)");
            // 9 个语义槽一个都不能漏（漏一个 ⇒ 面板滑条点了没反应，且锁仍绿 ⇒ 必须逐槽断言）
            for (int i = 0; i < SkillIntegralBalanceRules.LimitRowCount; i++)
            {
                string name = ((SkillBalanceLimit)i).ToString();
                Assert.Contains("case SkillBalanceLimit." + name + ":", body);
            }
            // 每笔写后必须刷运行期快照（否则面板改值与写门/运行期钳制口径分叉）
            Assert.Contains("RefreshRuntimeSnapshot();", body);
            // 预设套用必须复用 Core 批量写（禁面板/宿主另写一份预设表）
            string presetBody = SourceLockKit.ExtractMethodBody(cfg, "public static int ApplyPresetAndRefresh(SkillIntegralPreset preset)");
            Assert.Contains("ApplyIntegralPreset(preset)", presetBody);
            Assert.Contains("RefreshRuntimeSnapshot();", presetBody);
        }

        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }
    }
}
