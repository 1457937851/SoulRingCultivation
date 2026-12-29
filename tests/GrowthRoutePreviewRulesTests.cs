using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：预览数字 / 方向差值 / 富文本分段（spec §6.3 / §6.5 / §6.6）。
    // 挂 StaticRuntimeState：BuildMismatchDialog 读 SkillForgeIntegralRules.SlotCap（可能被并发注入型测试改）。
    [Collection("StaticRuntimeState")]
    public sealed class GrowthRoutePreviewRulesTests
    {
        private static SkillDefV3 Def(string name, int slot, params SkillDefPayloadV3[] payloads)
        {
            var d = new SkillDefV3
            {
                SkillId = "W01_A01a",
                WuhunId = "W01",
                Name = name,
                Slot = slot,
                DmgScale = 1f
            };
            if (payloads != null)
            {
                for (int i = 0; i < payloads.Length; i++) d.Payloads.Add(payloads[i]);
            }
            return d;
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        // ---------------- 1. 只转调单源（不写第二份公式） ----------------

        [Theory]
        [InlineData(10f)]
        [InlineData(423f)]
        [InlineData(764f)]
        [InlineData(5000f)]
        [InlineData(20000f)]
        [InlineData(1500000f)]
        [InlineData(1575000f)]
        public void YearCoefficient_DelegatesToArchetypeRules(float year)
        {
            Assert.Equal(ArchetypeRules.RingYearCoefficient(year), GrowthRoutePreviewRules.YearCoefficient(year));
        }

        [Theory]
        [InlineData(423f)]
        [InlineData(764f)]
        [InlineData(5000f)]
        [InlineData(1575000f)]
        public void QualityAndRange_DelegateToSkillRingQualityRules(float year)
        {
            Assert.Equal(SkillRingQualityRules.ValueMultiplier(year, 15f, 60f),
                GrowthRoutePreviewRules.ValueMultiplier(year, 15f, 60f));
            Assert.Equal(ArchetypeRules.RingYearMultiplier(year, 15f, 60f),
                GrowthRoutePreviewRules.ValueMultiplier(year, 15f, 60f));
            Assert.Equal(SkillRingQualityRules.RangeMultiplier(year, 15f, 60f),
                GrowthRoutePreviewRules.RangeMultiplier(year, 15f, 60f));
        }

        [Fact]
        public void Slot9_BonusYear1575000_CoefficientClampedToOne_ShowsOnePointZero()
        {
            float coeff = GrowthRoutePreviewRules.YearCoefficient(1575000f);
            Assert.Equal(1.0f, coeff);
            Assert.Equal("1.0", GrowthRoutePreviewRules.FormatCoefficient(coeff));
            Assert.DoesNotContain("1.004", GrowthRoutePreviewRules.FormatCoefficient(coeff));
            // 质量层天然封顶 ×1.6
            Assert.Equal(1.6f, GrowthRoutePreviewRules.ValueMultiplier(1575000f), 3);
            Assert.Equal("1.6", GrowthRoutePreviewRules.FormatQuality(GrowthRoutePreviewRules.ValueMultiplier(1575000f)));
        }

        // ---------------- 2. 方向与差值 ----------------

        [Theory]
        [InlineData(1f, 2f, GrowthDirection.Up)]
        [InlineData(2f, 1f, GrowthDirection.Down)]
        [InlineData(2f, 2f, GrowthDirection.Same)]
        public void DirectionOf_TruthTable(float preset, float target, GrowthDirection expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.DirectionOf(preset, target));
        }

        [Theory]
        [InlineData(1, 5, GrowthDirection.Up)]
        [InlineData(6, 3, GrowthDirection.Down)]
        [InlineData(2, 2, GrowthDirection.Same)]
        [InlineData(0, 1, GrowthDirection.Same)]   // 0 钳到 1
        [InlineData(12, 9, GrowthDirection.Same)]   // 12 钳到 9
        public void SlotDirection_TruthTable(int presetSlot, int targetSlot, GrowthDirection expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.SlotDirection(presetSlot, targetSlot));
        }

        [Fact]
        public void CompareYears_HighToLow_AllThreeCurvesDown()
        {
            GrowthYearCompare c = GrowthRoutePreviewRules.CompareYears(21000f, 1848f);
            Assert.False(c.IsSameYear);
            Assert.Equal(0.642f, c.PresetCoefficient, 3);
            Assert.Equal(0.438f, c.TargetCoefficient, 3);
            Assert.Equal(GrowthDirection.Down, c.CoefficientDirection);
            Assert.Equal(0.204f, c.CoefficientDelta, 3);
            Assert.Equal(1.498f, c.PresetQuality, 3);
            Assert.Equal(1.34f, c.TargetQuality, 3);
            Assert.Equal(GrowthDirection.Down, c.QualityDirection);
            Assert.Equal(0.158f, c.QualityDelta, 3);
            Assert.Equal(GrowthDirection.Down, c.RangeDirection);
        }

        [Fact]
        public void CompareYears_LowToHigh_Up()
        {
            GrowthYearCompare c = GrowthRoutePreviewRules.CompareYears(444f, 12600f);
            Assert.Equal(GrowthDirection.Up, c.CoefficientDirection);
            Assert.Equal("0.318", GrowthRoutePreviewRules.FormatCoefficient(c.PresetCoefficient));
            Assert.Equal("0.599", GrowthRoutePreviewRules.FormatCoefficient(c.TargetCoefficient));
            Assert.Equal(0.281f, c.CoefficientDelta, 3);
            Assert.Equal(GrowthDirection.Up, c.QualityDirection);
            Assert.Equal(GrowthDirection.Up, c.RangeDirection);
        }

        [Fact]
        public void CompareYears_SameYear_AllSameZeroDelta()
        {
            GrowthYearCompare c = GrowthRoutePreviewRules.CompareYears(802f, 802f);
            Assert.True(c.IsSameYear);
            Assert.Equal(GrowthDirection.Same, c.CoefficientDirection);
            Assert.Equal(GrowthDirection.Same, c.QualityDirection);
            Assert.Equal(GrowthDirection.Same, c.RangeDirection);
            Assert.Equal(0f, c.CoefficientDelta, 3);
            Assert.Equal(0f, c.QualityDelta, 3);
            Assert.Equal(0f, c.RangeDelta, 3);
        }

        [Fact]
        public void CompareYears_ClampedYear_DirectionSameEvenWhenYearDiffers()
        {
            // 1575000 与 1500000 的系数都被 clamp 到 1.0、质量层都封顶 1.6 ⇒ 显示同值无箭头
            GrowthYearCompare c = GrowthRoutePreviewRules.CompareYears(1500000f, 1575000f);
            Assert.False(c.IsSameYear);
            Assert.Equal(GrowthDirection.Same, c.CoefficientDirection);
            Assert.Equal(GrowthDirection.Same, c.QualityDirection);
            Assert.Equal(0f, c.CoefficientDelta, 3);
        }

        // ---------------- 3. 格式化（万 / 位小数） ----------------

        [Theory]
        [InlineData(423, "423 年")]
        [InlineData(802, "802 年")]
        [InlineData(84000, "84000 年")]
        [InlineData(1500000, "150 万年")]
        [InlineData(1575000, "157.5 万年")]
        public void FormatYear_ExpectedText(int year, string expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.FormatYear(year));
        }

        [Theory]
        [InlineData(38, "+38")]
        [InlineData(0, "+0")]
        [InlineData(-5, "-5")]
        [InlineData(4000, "+4000")]
        [InlineData(75000, "+7.5 万")]
        public void FormatBonus_ExpectedText(int bonus, string expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.FormatBonus(bonus));
        }

        [Theory]
        [InlineData(0.314f, "0.314")]
        [InlineData(0.368f, "0.368")]
        [InlineData(1f, "1.0")]
        public void FormatCoefficient_MinOneDecimalMaxThree(float v, string expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.FormatCoefficient(v));
        }

        [Theory]
        [InlineData(0.314f, "0.314")]
        [InlineData(0.52f, "0.52")]
        [InlineData(0.2f, "0.2")]
        public void FormatCoefficient_Boundaries(float v, string expected)
        {
            Assert.Equal(expected, GrowthRoutePreviewRules.FormatCoefficient(v));
        }

        // ---------------- 4. 上限行 runs（绿色只染数字） ----------------

        [Fact]
        public void BuildCapLineRuns_Slot2_GreenOnlyOnNumbers()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildCapLineRuns(764, 802);
            Assert.Equal("上限 802 年（体质加成 +38）", GrowthRoutePreviewRules.JoinText(runs));
            Assert.Equal(5, runs.Count);
            Assert.Equal("上限 ", runs[0].Text);
            Assert.Equal(GrowthTextStyle.Normal, runs[0].Style);
            Assert.Equal("802", runs[1].Text);
            Assert.Equal(GrowthTextStyle.YearNumberGreen, runs[1].Style);
            Assert.Equal(" 年（体质加成 ", runs[2].Text);
            Assert.Equal(GrowthTextStyle.Normal, runs[2].Style);
            Assert.Equal("+38", runs[3].Text);
            Assert.Equal(GrowthTextStyle.YearNumberGreen, runs[3].Style);
            Assert.Equal("）", runs[4].Text);
            Assert.Equal(GrowthTextStyle.Normal, runs[4].Style);
            // 反向锁：任何含「年」或「体质加成」的 run 不得是绿色（绿色只染数字）
            foreach (GrowthTextRun r in runs)
            {
                if (r.Style == GrowthTextStyle.YearNumberGreen)
                {
                    Assert.DoesNotContain("年", r.Text);
                    Assert.DoesNotContain("体质", r.Text);
                    Assert.DoesNotContain(" ", r.Text);
                }
            }
        }

        [Fact]
        public void BuildCapLineRuns_Slot9_WanUnitNotGreen()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildCapLineRuns(1500000, 1575000);
            Assert.Equal("上限 157.5 万年（体质加成 +7.5 万）", GrowthRoutePreviewRules.JoinText(runs));
            Assert.Equal("157.5", runs[1].Text);
            Assert.Equal(GrowthTextStyle.YearNumberGreen, runs[1].Style);
            Assert.Equal(" 万年（体质加成 ", runs[2].Text);
            Assert.Equal(GrowthTextStyle.Normal, runs[2].Style);
            Assert.Equal("+7.5", runs[3].Text);
            Assert.Equal(GrowthTextStyle.YearNumberGreen, runs[3].Style);
            Assert.Equal(" 万）", runs[4].Text);
            Assert.Equal(GrowthTextStyle.Normal, runs[4].Style);
        }

        [Fact]
        public void BuildCapLineRuns_NoBonus_ShowsPlusZero()
        {
            Assert.Equal("上限 764 年（体质加成 +0）", GrowthRoutePreviewRules.BuildCapLineText(764, 764));
        }

        // ---------------- 5. 主面板警示 / 提示行 ----------------

        [Fact]
        public void Advice_HighToLow_OrangeLineWithDownFlag()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRuns(
                "伤害倍率", GrowthPreviewValueKind.Multiplier, 1.85f, 1.26f, 6, 3);
            Assert.Equal("⚠ 高年技能放入低年槽：伤害倍率 1.85 → 1.26 ↓（预设第6档 → 本槽，降 0.59）",
                GrowthRoutePreviewRules.JoinText(runs));
            Assert.Equal(GrowthTextStyle.WarnOrange, runs[0].Style);
            Assert.Contains("⚠ 高年技能放入低年槽：", runs[0].Text);
            foreach (GrowthTextRun r in runs)
            {
                if (r.Style == GrowthTextStyle.Down)
                {
                    Assert.True(r.Text == "↓" || r.Text == "0.59" || r.Text.Contains("1.85 → 1.26"));
                }
                else
                {
                    Assert.Equal(GrowthTextStyle.WarnOrange, r.Style);
                }
            }
            Assert.Contains(runs, r => r.Text == "↓" && r.Style == GrowthTextStyle.Down);
            Assert.Contains(runs, r => r.Text == "0.59" && r.Style == GrowthTextStyle.Down);
        }

        [Fact]
        public void Advice_LowToHigh_BlueLineWithGreenUpFlag()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRuns(
                "伤害倍率", GrowthPreviewValueKind.Multiplier, 0.52f, 0.98f, 1, 5);
            Assert.Equal("ⓘ 低年技能放入高年槽：伤害倍率 0.52 → 0.98 ↑（预设第1档 → 本槽，升 0.46）",
                GrowthRoutePreviewRules.JoinText(runs));
            Assert.Equal(GrowthTextStyle.InfoBlue, runs[0].Style);
            Assert.Contains("ⓘ 低年技能放入高年槽：", runs[0].Text);
            Assert.Contains(runs, r => r.Text == "↑" && r.Style == GrowthTextStyle.Up);
            Assert.Contains(runs, r => r.Text == "0.46" && r.Style == GrowthTextStyle.Up);
            Assert.Contains(runs, r => r.Text == "0.52 → 0.98 " && r.Style == GrowthTextStyle.Up);
            foreach (GrowthTextRun r in runs)
            {
                if (r.Style == GrowthTextStyle.Up) continue;
                Assert.Equal(GrowthTextStyle.InfoBlue, r.Style);
            }
        }

        [Fact]
        public void Advice_SameSlot_ReturnsEmpty()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRuns(
                "伤害倍率", GrowthPreviewValueKind.Multiplier, 1.85f, 1.26f, 3, 3);
            Assert.Empty(runs);
        }

        [Fact]
        public void Advice_UnchangedValue_NoArrow()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRuns(
                "伤害倍率", GrowthPreviewValueKind.Multiplier, 1f, 1f, 4, 2);
            string text = GrowthRoutePreviewRules.JoinText(runs);
            Assert.Contains("不变", text);
            Assert.DoesNotContain("↑", text);
            Assert.DoesNotContain("↓", text);
            foreach (GrowthTextRun r in runs) Assert.NotEqual(GrowthTextStyle.Up, r.Style);
            foreach (GrowthTextRun r in runs) Assert.NotEqual(GrowthTextStyle.Down, r.Style);
        }

        [Fact]
        public void Advice_PercentKind_DeltaUsesDian()
        {
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRuns(
                "攻击速度", GrowthPreviewValueKind.Percent, 28.2f, 25.7f, 4, 2);
            Assert.Equal("⚠ 高年技能放入低年槽：攻击速度 +28.2% → +25.7% ↓（预设第4档 → 本槽，降 2.5 点）",
                GrowthRoutePreviewRules.JoinText(runs));
        }

        // ---------------- 6. 技能预览项（只做展示，不改数值公式） ----------------

        [Fact]
        public void SkillPreview_Damage_UsesYearCoefficient()
        {
            SkillDefV3 def = Def("格挡反击", 6, Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            def.DmgScale = 2.88f;
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 21000f, 1848f);
            Assert.Single(items);
            GrowthPreviewItem it = items[0];
            Assert.Equal("伤害倍率", it.Label);
            Assert.Equal(GrowthPreviewValueKind.Multiplier, it.Kind);
            Assert.Equal("1.85", it.PresetText);
            Assert.Equal("1.26", it.TargetText);
            Assert.Equal(GrowthDirection.Down, it.Direction);
            Assert.Equal("0.59", it.DeltaText);
        }

        [Fact]
        public void SkillPreview_EmpowerAttackPayload_DamageUsesYearCoefficient()
        {
            // B13 · 2026-12-23（尘端内反馈「主动技能没有效果预览」）：赋能/能量类主动技（trigger.kind=empower，剑气斩 等）
            // 载荷经 v4→v3 适配后落在 def.Empower.AttackPayload、def.Payloads 为空。预览必须把它折进伤害倍率。
            var def = new SkillDefV3 { SkillId = "W01_A01a", WuhunId = "W01", Name = "剑气斩", Slot = 1, DmgScale = 1f };
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = Payload(SkillPayloadKind.Damage, "scale", "0.64", "type", "slash") };
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
            GrowthPreviewItem it = Assert.Single(items);
            Assert.Equal("伤害倍率", it.Label);
            Assert.Equal(GrowthPreviewValueKind.Multiplier, it.Kind);
            Assert.Equal("0.2", it.PresetText);   // 0.64 × 0.318 = 0.2035 ⇒ 0.2
            Assert.Equal("0.24", it.TargetText);  // 0.64 × 0.368 = 0.2355 ⇒ 0.24
            Assert.Equal(GrowthDirection.Up, it.Direction);
            Assert.Equal("0.04", it.DeltaText);
        }

        [Fact]
        public void SkillPreview_EmpowerAttackPayload_ApplyDebuffUsesQualityLayer()
        {
            // 破军势（W01_A03a，empower 攻击载荷 = apply_debuff 破甲）—— 载荷在 Empower.AttackPayload 也要出预览。
            var def = new SkillDefV3 { SkillId = "W01_A03a", WuhunId = "W01", Name = "破军势", Slot = 3, DmgScale = 0f };
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = Payload(SkillPayloadKind.ApplyDebuff, "stat", "armor_break", "value", "11", "duration", "3.5") };
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 1848f, 802f);
            GrowthPreviewItem it = Assert.Single(items);
            Assert.Equal(GrowthPreviewValueKind.Flat, it.Kind);
            Assert.True(it.PresetValue > it.TargetValue);
            Assert.Equal(GrowthDirection.Down, it.Direction);
        }

        [Fact]
        public void SkillPreview_EmpowerAttackPayload_EveryDamageAndDot_InShippedV4Library_ProducesRow()
        {
            // 数据面锁：v4 库所有 empower 攻击载荷为 damage/dot 且 DmgScale>0 的主动技，预览必须产出「伤害倍率 /
            // 持续伤害倍率」行。DmgScale=0 的技（W05_A01a/W05_A01b）伤害为 0，按现规则不产伤害行。
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 500, "内置库条数异常：" + loaded.Defs.Count);
            int empWithPayload = 0, empDamage = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || def.Empower == null || def.Empower.AttackPayload == null) continue;
                empWithPayload++;
                SkillDefPayloadV3 p = def.Empower.AttackPayload;
                if ((p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && def.DmgScale > 0f)
                {
                    empDamage++;
                    List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
                    Assert.True(items.Count > 0
                        && (items[0].Label == GrowthRoutePreviewRules.DamageLabel || items[0].Label == GrowthRoutePreviewRules.DotLabel),
                        def.SkillId + " 的 empower 攻击载荷（damage/dot）没有产出伤害预览");
                }
            }
            Assert.True(empWithPayload >= 130, "v4 库 empower attack_payload 条目数异常：" + empWithPayload);
            Assert.True(empDamage >= 100, "v4 库 empower damage/dot（DmgScale>0）条目数异常：" + empDamage);
        }

        // ============================================================================================
        // B14 · 2026-12-23：赋能剑气（v4：delivery=projectile + trigger=empower + payloads=[damage]）经
        // ForgeToV3Adapter.ReverseLaunch 还原成 SkillPayloadKind.LaunchProjectile 的 empower.attack_payload
        // ⇒ B13 的 payload switch 缺这支，W01_A01a/W01_A01b/W19_A01a/W19_A01b 仍是空预览。
        // ============================================================================================

        private static SkillDefV3 ShippedDef(string skillId)
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def != null && string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            return null;
        }

        [Theory]
        [InlineData("W01_A01a", "0.64")]   // 剑气斩
        [InlineData("W01_A01b", "1.63")]   // 剑气连
        [InlineData("W19_A01a", "0.64")]
        [InlineData("W19_A01b", "1.63")]
        public void SkillPreview_EmpowerLaunchProjectile_RealAdapterShape_ProducesDamageRow(string skillId, string scaleRaw)
        {
            // 真实路径形状（不手造）：从 v4 库加载（经 SkillBaselineFile → ForgeToV3Adapter）的 empower 剑气行，
            // Payloads 为空、载荷落在 Empower.AttackPayload 且 Kind == LaunchProjectile。
            SkillDefV3 def = ShippedDef(skillId);
            Assert.NotNull(def);
            Assert.Empty(def.Payloads);
            Assert.NotNull(def.Empower);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Equal(scaleRaw, def.Empower.AttackPayload.Params["scale"]);

            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
            GrowthPreviewItem it = Assert.Single(items);
            Assert.Equal(GrowthRoutePreviewRules.DamageLabel, it.Label);
            Assert.Equal(GrowthPreviewValueKind.Multiplier, it.Kind);

            // 口径：弹体伤害 = DmgScale × scale（shots=1，内置 4 条 direction 缺省非环形），再吃伤害年系数。
            float scale = float.Parse(scaleRaw, NumberStyles.Float, CultureInfo.InvariantCulture);
            float expectPreset = (float)Math.Round((double)(def.DmgScale * scale * GrowthRoutePreviewRules.YearCoefficient(444f)), 2, MidpointRounding.AwayFromZero);
            float expectTarget = (float)Math.Round((double)(def.DmgScale * scale * GrowthRoutePreviewRules.YearCoefficient(802f)), 2, MidpointRounding.AwayFromZero);
            Assert.Equal(GrowthRoutePreviewRules.FormatValue(GrowthPreviewValueKind.Multiplier, expectPreset), it.PresetText);
            Assert.Equal(GrowthRoutePreviewRules.FormatValue(GrowthPreviewValueKind.Multiplier, expectTarget), it.TargetText);
            Assert.Equal(GrowthDirection.Up, it.Direction);
        }

        [Fact]
        public void SkillPreview_EmpowerLaunchProjectile_EmptyPayloadsNoLongerEmpty_AndRingCountsShots()
        {
            // Payloads 空的 empower + LaunchProjectile 不再返回 0 项；环形 direction=r 按 count 发折算（与积分层同口径）。
            var single = new SkillDefV3 { SkillId = "W01_A01a", WuhunId = "W01", Name = "剑气斩", Slot = 1, DmgScale = 1f };
            single.Empower = new SkillDefEmpowerV3 { AttackPayload = Payload(SkillPayloadKind.LaunchProjectile, "scale", "1", "type", "slash") };
            var ring = new SkillDefV3 { SkillId = "W01_A01a", WuhunId = "W01", Name = "剑气斩", Slot = 1, DmgScale = 1f };
            ring.Empower = new SkillDefEmpowerV3 { AttackPayload = Payload(SkillPayloadKind.LaunchProjectile, "scale", "1", "type", "slash", "direction", "r", "count", "8") };

            Assert.Equal(1, SkillLaunchProjectileRules.BudgetShotCount(single.Empower.AttackPayload.Params));
            Assert.Equal(8, SkillLaunchProjectileRules.BudgetShotCount(ring.Empower.AttackPayload.Params));

            GrowthPreviewItem a = Assert.Single(GrowthRoutePreviewRules.BuildSkillPreview(single, 444f, 802f));
            Assert.Equal(GrowthRoutePreviewRules.DamageLabel, a.Label);
            float expectA = (float)Math.Round((double)GrowthRoutePreviewRules.YearCoefficient(444f), 2, MidpointRounding.AwayFromZero);
            Assert.Equal(GrowthRoutePreviewRules.FormatValue(GrowthPreviewValueKind.Multiplier, expectA), a.PresetText);

            GrowthPreviewItem b = Assert.Single(GrowthRoutePreviewRules.BuildSkillPreview(ring, 444f, 802f));
            Assert.Equal(GrowthRoutePreviewRules.DamageLabel, b.Label);
            float expectB = (float)Math.Round((double)(8f * GrowthRoutePreviewRules.YearCoefficient(444f)), 2, MidpointRounding.AwayFromZero);
            Assert.Equal(GrowthRoutePreviewRules.FormatValue(GrowthPreviewValueKind.Multiplier, expectB), b.PresetText);
        }

        [Fact]
        public void SkillPreview_EmpowerLaunchProjectile_EveryInShippedV4Library_ProducesDamageRow()
        {
            // 数据面锁：v4 全库 empower 攻击载荷为 launch_projectile 且 DmgScale>0 的主动技，预览必须产出「伤害倍率」行。
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 500, "内置库条数异常：" + loaded.Defs.Count);
            int launchAll = 0, launchWithDamage = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || def.Empower == null || def.Empower.AttackPayload == null) continue;
                if (def.Empower.AttackPayload.Kind != SkillPayloadKind.LaunchProjectile) continue;
                launchAll++;
                if (def.DmgScale <= 0f) continue;
                launchWithDamage++;
                List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
                Assert.True(items.Count > 0 && items[0].Label == GrowthRoutePreviewRules.DamageLabel,
                    def.SkillId + " 的 empower launch_projectile 载荷没有产出伤害预览");
            }
            Assert.True(launchAll >= 4, "v4 库 empower launch_projectile 条目数异常：" + launchAll);
            Assert.True(launchWithDamage >= 4, "v4 库 empower launch_projectile（DmgScale>0）条目数异常：" + launchWithDamage);
        }

        [Fact]
        public void SkillPreview_SameTier_AllSameNoChange()
        {
            SkillDefV3 def = Def("同档", 2, Payload(SkillPayloadKind.Damage, "scale", "1.5"), Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "10"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 802f, 802f);
            Assert.Equal(2, items.Count);
            foreach (GrowthPreviewItem it in items)
            {
                Assert.Equal(GrowthDirection.Same, it.Direction);
                Assert.Equal(0f, it.Delta, 3);
                Assert.Equal(it.PresetText, it.TargetText);
            }
        }

        [Fact]
        public void SkillPreview_ApplyBuff_PercentValueAndDuration()
        {
            SkillDefV3 def = Def("剑影步", 4, Payload(SkillPayloadKind.ApplyBuff,
                "stat", "attack_speed_pct", "value", "20", "duration", "8"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 5250f, 802f);
            Assert.Equal(2, items.Count);
            Assert.Equal("攻击速度", items[0].Label);
            Assert.Equal(GrowthPreviewValueKind.Percent, items[0].Kind);
            Assert.Equal("+28.2%", items[0].PresetText);
            Assert.Equal("+25.7%", items[0].TargetText);
            Assert.Equal(GrowthDirection.Down, items[0].Direction);
            Assert.Equal("2.5 点", items[0].DeltaText);

            Assert.Equal("持续", items[1].Label);
            Assert.Equal(GrowthPreviewValueKind.DurationSeconds, items[1].Kind);
            Assert.Equal("11.3 秒", items[1].PresetText);
            Assert.Equal("10.3 秒", items[1].TargetText);
            Assert.Equal(GrowthDirection.Down, items[1].Direction);
            Assert.Equal("1 秒", items[1].DeltaText);
        }

        [Fact]
        public void SkillPreview_PassiveEffects_UseQualityMultiplier()
        {
            var def = new SkillDefV3 { SkillId = "W01_P01a", WuhunId = "W01", Name = "剑术精通", Slot = 1, DmgScale = 0f };
            def.PassiveEffects["damage_pct"] = "6";
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
            Assert.Single(items);
            Assert.Equal("伤害加成", items[0].Label);
            Assert.Equal(GrowthPreviewValueKind.Percent, items[0].Kind);
            Assert.Equal("+7.5%", items[0].PresetText);
            Assert.Equal("+7.7%", items[0].TargetText);
            Assert.Equal(GrowthDirection.Up, items[0].Direction);
            Assert.Equal("0.2 点", items[0].DeltaText);
        }

        [Fact]
        public void SkillPreview_Dot_UsesYearCoefficient_NotQuality()
        {
            SkillDefV3 def = Def("持续伤", 4, Payload(SkillPayloadKind.Dot, "scale", "0.4"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 5000f, 764f);
            Assert.Single(items);
            Assert.Equal("持续伤害倍率", items[0].Label);
            Assert.Equal("0.21", items[0].PresetText);
            Assert.Equal("0.15", items[0].TargetText);
            Assert.Equal(GrowthDirection.Down, items[0].Direction);
            Assert.Equal("0.06", items[0].DeltaText);
        }

        [Fact]
        public void SkillPreview_DebuffDot_UsesCoefficient_OtherDebuffUsesQuality_NoDurationRow()
        {
            SkillDefV3 dotDef = Def("腐蚀", 4, Payload(SkillPayloadKind.ApplyDebuff, "stat", "dot", "value", "0.5", "duration", "6"));
            List<GrowthPreviewItem> dotItems = GrowthRoutePreviewRules.BuildSkillPreview(dotDef, 5000f, 764f);
            Assert.Single(dotItems);
            Assert.Equal("持续伤害", dotItems[0].Label);
            Assert.Equal("0.26", dotItems[0].PresetText);
            Assert.Equal("0.18", dotItems[0].TargetText);

            SkillDefV3 slowDef = Def("迟缓", 4, Payload(SkillPayloadKind.ApplyDebuff, "stat", "slow", "value", "40", "duration", "6"));
            List<GrowthPreviewItem> slowItems = GrowthRoutePreviewRules.BuildSkillPreview(slowDef, 5000f, 764f);
            Assert.Single(slowItems);   // apply_debuff 的时长不吃质量层（与运行期 RescalePayloadForQuality 同口径）
            Assert.Equal("减速", slowItems[0].Label);
            Assert.Equal("+56.2%", slowItems[0].PresetText);
            Assert.Equal("+51.3%", slowItems[0].TargetText);
        }

        [Fact]
        public void SkillPreview_HealResourceAndRadius()
        {
            SkillDefV3 def = Def("治疗", 3, Payload(SkillPayloadKind.HealResource, "amount", "20", "radius", "6"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 5000f, 764f);
            Assert.Equal(2, items.Count);
            Assert.Equal("治疗量", items[0].Label);
            Assert.Equal("28.1", items[0].PresetText);      // 20 × 1.4048 = 28.096 ⇒ 28.1
            Assert.Equal("25.6", items[0].TargetText);     // 20 × 1.2825 = 25.65 ⇒ 25.6
            Assert.Equal(GrowthDirection.Down, items[0].Direction);
            Assert.Equal("半径", items[1].Label);
            Assert.Equal(GrowthPreviewValueKind.Meter, items[1].Kind);
        }

        [Fact]
        public void UnscaledItems_CdCostsAndDashDistance()
        {
            SkillDefV3 def = Def("冲刺", 4);
            def.Cd = 7f;
            def.CostSpirit = 15f;
            def.CostStamina = 10f;
            def.CostHp = 5f;
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "12";
            List<string> items = GrowthRoutePreviewRules.BuildUnscaledItems(def);
            Assert.Equal(new[] { "冷却 7 秒", "魂力 15", "体力 10", "生命 5", "冲刺距离 12 米" }, items);
            Assert.Empty(GrowthRoutePreviewRules.BuildUnscaledItems(null));
        }

        // ---------------- 7. 年份不匹配弹窗 ----------------

        [Fact]
        public void MismatchDialog_HighToLow_FieldsAndBanner()
        {
            SkillDefV3 def = Def("剑影步", 4, Payload(SkillPayloadKind.ApplyBuff, "stat", "attack_speed_pct", "value", "20", "duration", "8"));
            GrowthMismatchDialog d = GrowthRoutePreviewRules.BuildMismatchDialog(def, 2, 5250f, 802f);
            Assert.Equal("剑影步", d.SkillName);
            Assert.Equal(4, d.PresetSlot);
            Assert.Equal(2, d.TargetSlot);
            Assert.True(d.IsHighToLow);
            Assert.False(d.IsLowToHigh);
            Assert.Equal("", d.LowToHighHint);
            Assert.Equal("注意！你正在将原本 5250 年（第 4 档）的技能「剑影步」放入 第2魂技（上限 802 年）", d.BannerText);
            Assert.Equal("预演按本槽上限年 802 年（含体质加成 +38）", d.RightNoteText);
            Assert.Equal("预设第 4 档（5250 年）", d.HeaderPresetText);
            Assert.Equal("放入本槽（802 年）", d.HeaderTargetText);
            Assert.Equal("仅提示，不阻止放入", d.OnlyHintNoteZh);
            Assert.Equal("取消", d.CancelLabelZh);
            Assert.Equal("仍要放入", d.ConfirmLabelZh);
            Assert.NotEmpty(d.Rows);
            Assert.Contains("年份质量层", d.FootnoteText);
        }

        [Fact]
        public void MismatchDialog_LowToHigh_HasVerbatimYellowHint()
        {
            SkillDefV3 def = Def("剑气连", 1, Payload(SkillPayloadKind.Damage, "scale", "1.63"));
            GrowthMismatchDialog d = GrowthRoutePreviewRules.BuildMismatchDialog(def, 6, 444f, 21000f);
            Assert.True(d.IsLowToHigh);
            Assert.False(d.IsHighToLow);
            Assert.Equal("虽然数值会因年份系数放大，但设计额度仍是低档的——通常不如用本槽的更高额度另做一个技能", d.LowToHighHint);
            Assert.Equal(GrowthRoutePreviewRules.LowToHighHintZh, d.LowToHighHint);
            Assert.Equal("注意！你正在将原本 444 年（第 1 档）的技能「剑气连」放入 第6魂技（上限 21000 年）", d.BannerText);
            Assert.Single(d.Rows);
            Assert.Equal("0.52", d.Rows[0].PresetText);
            Assert.Equal("1.05", d.Rows[0].TargetText);      // 1.63 × 0.642 = 1.046 ⇒ 1.05
            Assert.Equal(GrowthDirection.Up, d.Rows[0].Direction);
            Assert.Equal("0.53", d.Rows[0].DeltaText);
        }

        [Fact]
        public void BuildSlotAdviceRunsForSkill_PicksFirstMetric_AndEmptyForSameTier()
        {
            SkillDefV3 def = Def("格挡反击", 6, Payload(SkillPayloadKind.Damage, "scale", "1"));
            def.DmgScale = 2.88f;
            IReadOnlyList<GrowthTextRun> runs = GrowthRoutePreviewRules.BuildSlotAdviceRunsForSkill(def, 3, 21000f, 1848f);
            Assert.Equal("⚠ 高年技能放入低年槽：伤害倍率 1.85 → 1.26 ↓（预设第6档 → 本槽，降 0.59）",
                GrowthRoutePreviewRules.JoinText(runs));
            Assert.Empty(GrowthRoutePreviewRules.BuildSlotAdviceRunsForSkill(def, 6, 21000f, 21000f));
            Assert.Empty(GrowthRoutePreviewRules.BuildSlotAdviceRunsForSkill(null, 3, 21000f, 1848f));
        }

        // ============================================================================================
        // B5 · m2（2026-12-23）：预览读 cfg「年份质量」总开关
        // ============================================================================================

        [Fact]
        public void SkillPreview_QualityDisabled_NoScaling_AndDefaultIsEnabled()
        {
            SkillDefV3 def = Def("血怒", 3, Payload(SkillPayloadKind.ApplyBuff, "stat", "attack_pct", "value", "20", "duration", "8", "radius", "5"));
            List<GrowthPreviewItem> on = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 84000f, 15f, 60f, true);
            List<GrowthPreviewItem> off = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 84000f, 15f, 60f, false);
            Assert.Equal(on.Count, off.Count);
            Assert.Contains(on, r => r.Direction != GrowthDirection.Same);
            foreach (GrowthPreviewItem it in off)
            {
                Assert.Equal(GrowthDirection.Same, it.Direction);
                Assert.Equal(it.PresetValue, it.TargetValue);
            }
            // 缺省参 = 开（既有调用/测试口径不变）
            List<GrowthPreviewItem> dflt = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 84000f, 15f, 60f);
            Assert.Equal(on.Count, dflt.Count);
            for (int i = 0; i < on.Count; i++) Assert.Equal(on[i].TargetValue, dflt[i].TargetValue);
            // 伤害年系数不受该开关影响（它不是「年份质量」层）
            SkillDefV3 dmg = Def("剑气", 1, Payload(SkillPayloadKind.Damage, "scale", "2"));
            List<GrowthPreviewItem> dmgOff = GrowthRoutePreviewRules.BuildSkillPreview(dmg, 444f, 21000f, 15f, 60f, false);
            GrowthPreviewItem row = Assert.Single(dmgOff);
            Assert.Equal(GrowthDirection.Up, row.Direction);
        }

        [Fact]
        public void MismatchDialog_QualityDisabled_FootnoteSaysNoScaling()
        {
            SkillDefV3 def = Def("血怒", 3, Payload(SkillPayloadKind.ApplyBuff, "stat", "attack_pct", "value", "20", "duration", "8"));
            GrowthMismatchDialog off = GrowthRoutePreviewRules.BuildMismatchDialog(def, 1, 84000f, 444f, 15f, 60f, false);
            Assert.Contains("服主已关闭「年份质量」", off.FootnoteText);
            Assert.Contains("不缩放", off.FootnoteText);
            Assert.DoesNotContain("×1.6", off.FootnoteText);
            GrowthMismatchDialog on = GrowthRoutePreviewRules.BuildMismatchDialog(def, 1, 84000f, 444f, 15f, 60f);
            Assert.Contains("年份质量层", on.FootnoteText);
            Assert.Contains("预设档 ×" + GrowthRoutePreviewRules.FormatQuality(
                GrowthRoutePreviewRules.ValueMultiplier(84000f, 15f, 60f)), on.FootnoteText);
        }

        // ============================================================================================
        // B5 · m3（2026-12-23）：补 4 类会被运行期缩放的字段
        // ============================================================================================

        [Fact]
        public void SkillPreview_SetCooldownOrFlag_ValueUsesQualityLayer()
        {
            SkillDefV3 def = Def("血怒料理", 1, Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "blood_sausage", "value", "2"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 21000f);
            GrowthPreviewItem row = Assert.Single(items);
            Assert.Equal(GrowthRoutePreviewRules.PayloadValueLabel, row.Label);
            Assert.Equal(GrowthPreviewValueKind.Flat, row.Kind);
            Assert.Equal(GrowthDirection.Up, row.Direction);
            Assert.Equal(2f, row.TargetValue / GrowthRoutePreviewRules.ValueMultiplier(21000f), 2);   // 本槽值 = 2 × 质量层
            Assert.True(row.TargetValue > row.PresetValue);
            Assert.Equal((float)Math.Round(2f * GrowthRoutePreviewRules.ValueMultiplier(444f), 1, MidpointRounding.AwayFromZero), row.PresetValue);
        }

        [Theory]
        [InlineData(SkillPayloadKind.AllyDamageShare)]
        [InlineData(SkillPayloadKind.DamageRedirect)]
        [InlineData(SkillPayloadKind.BreakTerrain)]
        public void SkillPreview_RadiusOnlyKinds_RadiusUsesRangeLayer(SkillPayloadKind kind)
        {
            SkillDefV3 def = Def("范围", 1, Payload(kind, "radius", "8"));
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 21000f);
            GrowthPreviewItem row = Assert.Single(items);
            Assert.Equal(GrowthRoutePreviewRules.RadiusLabel, row.Label);
            Assert.Equal(GrowthPreviewValueKind.Meter, row.Kind);
            Assert.Equal(GrowthDirection.Up, row.Direction);
        }

        [Fact]
        public void SkillPreview_CoversEveryScaledValueAndRadiusPayload_InShippedV4Library()
        {
            // 数据面锁：v4 全库逐条核 —— 运行期 RescalePayloadForQuality 会乘质量层的 SetCooldownOrFlag.Value
            // 与任何 radius>0 的载荷，预览必须有对应行（以后新加 kind 带 radius 会立刻红）。
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 500, "内置库条数异常：" + loaded.Defs.Count);
            int defsWithValue = 0, defsWithRadius = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || def.Payloads == null) continue;
                int expectValue = 0, expectRadius = 0;
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p == null || p.Params == null) continue;
                    if (p.Kind == SkillPayloadKind.SetCooldownOrFlag && PosOf(p, "value") > 0f) expectValue++;
                    if (PosOf(p, "radius") > 0f) expectRadius++;
                }
                if (expectValue == 0 && expectRadius == 0) continue;
                List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 21000f);
                int valueRows = 0, radiusRows = 0;
                foreach (GrowthPreviewItem it in items)
                {
                    if (it.Label == GrowthRoutePreviewRules.PayloadValueLabel) valueRows++;
                    if (it.Label == GrowthRoutePreviewRules.RadiusLabel) radiusRows++;
                }
                if (expectValue > 0)
                {
                    defsWithValue++;
                    Assert.True(valueRows == expectValue,
                        def.SkillId + " 的 set_cooldown_or_flag.value 预览行数不符：expect " + expectValue + " got " + valueRows);
                }
                if (expectRadius > 0)
                {
                    defsWithRadius++;
                    Assert.True(radiusRows == expectRadius,
                        def.SkillId + " 的 radius 预览行数不符（有 kind 未覆盖）：expect " + expectRadius + " got " + radiusRows);
                }
            }
            // 非空锁：v4 库确实有这两类条目（否则上面循环空转）
            Assert.True(defsWithValue >= 5, "v4 库 set_cooldown_or_flag.value 条目数异常：" + defsWithValue);
            Assert.True(defsWithRadius >= 10, "v4 库 radius>0 条目数异常：" + defsWithRadius);
        }

        // ============================================================================================
        // B7 · T4/N9（2026-12-23，对应 review-38max-b5 N9）：数据面锁收紧到「按运行期单源 ScalesValue 断言」
        // 旧锁只盯 set_cooldown_or_flag 的 value 与任何 kind 的 radius（硬写 kind 名）⇒ 其它 kind 带 value 漏检。
        // 新锁判据 = 转调运行期单源 SkillRingQualityRules.ScalesValue（SkillPrimitivePlan.RescalePayloadForQuality 同源）：
        // 若 ScalesValue 为真且 value/value2>0 ⇒ 预览必须有对应行。测法 = 差分：把该 params 值 x2，预览签名必须变
        // （预览没这根行就变不了 = 红），与 kind 名/标签无关。
        // ============================================================================================

        /// <summary>运行期单源 ScalesValue 的入参还原（与 SkillPrimitivePlan:1794-1835 同口径：ApplyDebuff 用 stat 词表解析）。</summary>
        private static bool PayloadScalesValue(SkillDefPayloadV3 p)
        {
            if (p == null) return false;
            if (p.Kind == SkillPayloadKind.ApplyDebuff)
            {
                string stat = "";
                if (p.Params != null) p.Params.TryGetValue("stat", out stat);
                SkillDebuffKind kind;
                if (SkillDebuffVocabulary.TryParse(stat ?? "", out kind))
                    return SkillRingQualityRules.ScalesValue(p.Kind, kind, true);
                return SkillRingQualityRules.ScalesValue(p.Kind, default(SkillDebuffKind), false);
            }
            return SkillRingQualityRules.ScalesValue(p.Kind, default(SkillDebuffKind), false);
        }

        private static string PreviewSignature(SkillDefV3 def)
        {
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 21000f);
            var sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
                sb.Append(items[i].Label).Append('=').Append(items[i].PresetValue.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            return sb.ToString();
        }

        /// <summary>null = 覆盖；非 null = 未覆盖原因（数据面锁与负控共用）。</summary>
        private static string UncoveredScaledValueReason(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null) return null;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Params == null) continue;
                if (!PayloadScalesValue(p)) continue;
                foreach (string key in new[] { "value", "value2" })
                {
                    string raw;
                    if (!p.Params.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) continue;
                    float v;
                    if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || !(v > 0f)) continue;
                    string before = PreviewSignature(def);
                    p.Params[key] = (v * 2f).ToString("R", CultureInfo.InvariantCulture);
                    string after;
                    try { after = PreviewSignature(def); }
                    finally { p.Params[key] = raw; }
                    if (string.Equals(before, after, StringComparison.Ordinal))
                        return def.SkillId + " payload[" + i + "] kind=" + p.Kind + " " + key + "=" + raw
                            + "：运行期 ScalesValue 会缩放，但预览无对应行（kind 未覆盖）";
                }
            }
            return null;
        }

        [Fact]
        public void SkillPreview_ScaledValueKinds_CoverRuntimeScalesValueSingleSource_InShippedV4Library()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 500, "内置库条数异常：" + loaded.Defs.Count);

            int cases = 0;
            var uncovered = new List<string>();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || def.Payloads == null) continue;
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p == null || p.Params == null) continue;
                    if (!PayloadScalesValue(p)) continue;
                    if (PosOf(p, "value") > 0f) cases++;
                    if (PosOf(p, "value2") > 0f) cases++;
                }
                string reason = UncoveredScaledValueReason(def);
                if (reason != null) uncovered.Add(reason);
            }
            Assert.True(uncovered.Count == 0,
                "v4 库存在「运行期 ScalesValue 会缩、预览无行」的载荷（共 " + uncovered.Count + " 条，首条）：" + (uncovered.Count > 0 ? uncovered[0] : ""));
            Assert.True(cases >= 300, "非空锁失效：v4 库 ScalesValue 且 value/value2>0 的载荷只有 " + cases + " 处");

            // 负控（防空转）：预览确实不覆盖的 kind 带 value ⇒ 判据必报未覆盖
            SkillDefV3 gap = Def("漏覆盖", 1, Payload(SkillPayloadKind.AllyDamageShare, "value", "5"));
            Assert.NotNull(UncoveredScaledValueReason(gap));
        }

        // ============================================================================================
        // B5 · M2：年份弹窗行区高度几何自检（与面板锚点同源）
        // ============================================================================================

        [Fact]
        public void MismatchRowsHeight_GrowsWithRowCount_AndCoversPitch()
        {
            Assert.Equal(GrowthRoutePreviewRules.MismatchRowsBaseHeight, GrowthRoutePreviewRules.MismatchRowsHeight(0));
            Assert.Equal(GrowthRoutePreviewRules.MismatchRowsBaseHeight, GrowthRoutePreviewRules.MismatchRowsHeight(6));
            for (int rows = 1; rows <= 20; rows++)
            {
                float h = GrowthRoutePreviewRules.MismatchRowsHeight(rows);
                Assert.True(h >= rows * GrowthRoutePreviewRules.MismatchRowPitch,
                    "行数 " + rows + " 的行区高度盖不住行距");
            }
            float h12 = GrowthRoutePreviewRules.MismatchRowsHeight(12);   // SHARED_WARCRY 11 行 + 不缩放行
            Assert.True(h12 > GrowthRoutePreviewRules.MismatchRowsBaseHeight);
            Assert.Equal(12 * 24f + 4f, h12, 1);
        }

        private static float PosOf(SkillDefPayloadV3 p, string key)
        {
            string raw;
            if (p.Params == null || !p.Params.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return 0f;
            float v;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0f;
            return v;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
