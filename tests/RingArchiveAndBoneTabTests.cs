using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 05：五页签「魂环与魂技 (N/9)」逐环档案与「魂骨 (N/6)」同框管理页的纯核心层。
    // 纯 netstandard2.1，零 Unity 依赖，供离线 xUnit 锁定行为：
    //   1) 页签动态标题 `魂环与魂技 (N/9)` / `魂骨 (N/6)`；
    //   2) `dd_rings`（SoulSaveCodec.KeyRings 存档键）逐环档案：真实年份、年份色档位、
    //      全部继承怪物词缀明细、所授主动/被动技名称；
    //   3) 9 槽真实数值：主动经 CombatPipeline.ComputeCooldownWithCdr 折算真实冷却；
    //      被动经 PassiveEngine（年份倍率 × 双衰减）算出真实数值与「真身联动」说明，零乱码字符；
    //   4) 魂骨 6 部位对比：背包最佳增量、一键融合最佳判定、满包禁剥离、「5s」部位锁倒计时、
    //      顶部金色「↑」角标增消。
    [Collection("StaticRuntimeState")]
    public sealed class RingArchiveAndBoneTabTests : IDisposable
    {
        private readonly bool _origEnglish;

        public RingArchiveAndBoneTabTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------- 动态页签标题 ----------

        [Theory]
        [InlineData(0, "魂环与魂技 (0/9)")]
        [InlineData(3, "魂环与魂技 (3/9)")]
        [InlineData(9, "魂环与魂技 (9/9)")]
        public void RingsTabTitle_ReflectsAbsorbedCount(int absorbed, string expected)
        {
            Assert.Equal(expected, RingArchiveRules.RingsTabTitle(absorbed));
        }

        [Theory]
        [InlineData(0, "魂骨 (0/6)")]
        [InlineData(2, "魂骨 (2/6)")]
        [InlineData(6, "魂骨 (6/6)")]
        public void BonesTabTitle_ReflectsEquippedCount(int equipped, string expected)
        {
            Assert.Equal(expected, BoneCompareRules.BonesTabTitle(equipped));
        }

        // 计数绝不越界（异常存档防御）：> 上限钳制到上限，< 0 钳制到 0
        [Fact]
        public void TabTitles_ClampCounts_ToSlotLimits()
        {
            Assert.Equal("魂环与魂技 (9/9)", RingArchiveRules.RingsTabTitle(12));
            Assert.Equal("魂环与魂技 (0/9)", RingArchiveRules.RingsTabTitle(-1));
            Assert.Equal("魂骨 (6/6)", BoneCompareRules.BonesTabTitle(99));
            Assert.Equal("魂骨 (0/6)", BoneCompareRules.BonesTabTitle(-3));
        }

        // ---------- 逐环档案：年份档位与颜色 ----------

        // 六档边界（R6 尘拍：旧亮色副本 YearColor 已删，年份色统一走 S19 本体色单源 MonsterYearColorRules；
        // 现经由 BuildRingRow 输出到 RingArchiveRow.YearHex，新六档 E0EDFF/F5CC1A/941ACC/09060F/E00508/A96F16；
        // 百万年 2026-12-24 由 #FFCC1F 改古铜金 #A96F16）
        [Theory]
        [InlineData(10, "十年", "E0EDFF")]
        [InlineData(99, "十年", "E0EDFF")]
        [InlineData(100, "百年", "F5CC1A")]
        [InlineData(999, "百年", "F5CC1A")]
        [InlineData(1000, "千年", "941ACC")]
        [InlineData(9999, "千年", "941ACC")]
        [InlineData(10000, "万年", "09060F")]
        [InlineData(99999, "万年", "09060F")]
        [InlineData(100000, "十万年", "E00508")]
        [InlineData(999999, "十万年", "E00508")]
        [InlineData(1000000, "百万年", "A96F16")]
        public void BuildRingRow_YearHex_MapsSixTiers_WithBoundaries(int year, string tier, string hex)
        {
            var row = RingArchiveRules.BuildRingRow(new AbsorbedRingRecord { Slot = 1, Year = year }, Affix.ById);
            Assert.Equal(hex, row.YearHex);
            Assert.Equal(tier, RingArchiveRules.TierName(year));
        }

        [Fact]
        public void YearText_UsesInvariantGroupedFormat()
        {
            Assert.Equal("18,000年", RingArchiveRules.YearText(18000));
            Assert.Equal("258年", RingArchiveRules.YearText(258));
        }

        // ---------- 逐环档案：词缀明细（names 参数按尘 D3/J10 移除，不再有「所授魂技」段） ----------

        [Fact]
        public void AffixInheritText_ListsAllInheritedEffects_WithDotSeparator()
        {
            var stout = Affix.ById("stout");   // RingHp 15 + 体质
            Assert.Equal("壮硕（生命+15%·体质）", RingArchiveRules.AffixInheritText(stout));

            var flame = Affix.ById("flame");   // 火焰抗性 +5%
            Assert.Equal("烈焰（火焰抗性+5%）", RingArchiveRules.AffixInheritText(flame));

            var keen = Affix.ById("keen");     // 无继承效果：只留词缀名，不挂空括号
            Assert.Equal("敏锐", RingArchiveRules.AffixInheritText(keen));
        }

        [Fact]
        public void BuildRingRow_FormatsYearColorAndAffixDetails()
        {
            var ring = new AbsorbedRingRecord
            {
                Slot = 1,
                Year = 258,
                AffixIds = new List<string> { "stout", "flame" }
            };

            var row = RingArchiveRules.BuildRingRow(ring, Affix.ById);

            Assert.True(row.HasRing);
            Assert.Equal(1, row.Slot);
            Assert.Equal(258, row.Year);
            Assert.Equal("百年", row.TierName);
            Assert.Equal("F5CC1A", row.YearHex);
            Assert.Equal(2, row.AffixDetails.Count);
            Assert.Equal("壮硕（生命+15%·体质）", row.AffixDetails[0]);
            Assert.Equal("烈焰（火焰抗性+5%）", row.AffixDetails[1]);

            // 富文本行：第X环 + 真实年份色年份 + 词缀明细，零乱码字符；不再拼「所授魂技」段
            Assert.Contains("第1环", row.LineText);
            Assert.Contains("<color=#F5CC1A>258年（百年）</color>", row.LineText);
            Assert.Contains("继承词缀：壮硕（生命+15%·体质） · 烈焰（火焰抗性+5%）", row.LineText);
            Assert.DoesNotContain("所授魂技", row.LineText);
        }

        // :138 本测原为 BuildRingRow_UnknownAffixIds_AreSkippedWithoutGarbledText（旧签第三参传 null）。
        // 第三参 names 按尘 D3/J10 已移除；但本测断的是「未知词缀 ID 跳过、不产生乱码」，不是 names 专属判据，
        // 按「禁放宽语义」迁为两参形保留（仅删第三参、hex 随 R6 换 09060F）；names 专属的 NoSkills 测见下方删除处注。
        [Fact]
        public void BuildRingRow_UnknownAffixIds_AreSkippedWithoutGarbledText()
        {
            var ring = new AbsorbedRingRecord
            {
                Slot = 2,
                Year = 12000,
                AffixIds = new List<string> { "no_such_affix", "sharp" }
            };
            var row = RingArchiveRules.BuildRingRow(ring, Affix.ById);
            Assert.True(row.HasRing);
            Assert.Single(row.AffixDetails);
            Assert.Equal("锋利（伤害+10%）", row.AffixDetails[0]);
            Assert.Contains("<color=#09060F>12,000年（万年）</color>", row.LineText);
            Assert.DoesNotContain("no_such_affix", row.LineText);
        }

        // 原 BuildRingRow_NoSkills_OmitsSkillSection（断言 BuildRingRow(ring, Affix.ById, new List<string>())
        // 不拼「所授魂技」段）已删除：names 参数按尘 D3/J10 移除，原判据已由 TrueBodyDisplayDefectFixTests:99
        // 负向锁接管（技能页档案整块撤除、不再拼所授魂技）；BuildRingRow 已无 names 入参 ⇒ 「无名单就无该段」成结构保证。

        [Fact]
        public void EmptyRingRow_ShowsSlotAndEmptyMarker()
        {
            var row = RingArchiveRules.EmptyRingRow(5);
            Assert.False(row.HasRing);
            Assert.Equal(5, row.Slot);
            Assert.Equal("第5环  空", row.LineText);
        }

        // ---------- 9 槽真实数值：主动冷却折算 ----------

        [Fact]
        public void ActiveLine_ComputesRealCooldownWithCdr_AndShowsCdrNote()
        {
            // 15s × (1 - 20%) = 12.0s
            Assert.Equal("Z 剑气斩（主动）  冷却 12.0s（CDR20%）  耗魂 25",
                SkillTableRules.ActiveLine("Z", "剑气斩", 15f, 20f, 25f));
        }

        [Fact]
        public void ActiveLine_ZeroCdr_OmitsCdrNote()
        {
            Assert.Equal("B 破空击（主动）  冷却 15.0s  耗魂 18",
                SkillTableRules.ActiveLine("B", "破空击", 15f, 0f, 18f));
        }

        [Fact]
        public void ActiveLine_ClampsCdrLikeCombatPipeline()
        {
            // CDR 200% 与 50% 同值（管道硬封顶 50%）：15s → 7.5s
            Assert.Equal("N 强击（主动）  冷却 7.5s（CDR50%）  耗魂 10",
                SkillTableRules.ActiveLine("N", "强击", 15f, 200f, 10f));
        }

        [Fact]
        public void EmptySlotLine_ShowsKeyAndEmptyMarker()
        {
            Assert.Equal("J  空", SkillTableRules.EmptyLine("J"));
        }

        // ---------- 9 槽真实数值：被动年份倍率 × 双衰减 + 真身联动 ----------

        // 独立真源：damage_pct=10，千年（×1.30）× 词缀衰减 0.7^(2-1)=0.7 = 9.1
        [Fact]
        public void PassivePreview_UsesRingYearMultiplierAndAffixDiminish()
        {
            var row = Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10");
            var ctx = new PassiveContext
            {
                SoulId = "W01",
                ValueScale = 1f,
                TypeDiminish = 0.7f,
                AffixDiminish = 0.7f,
                ResistCapPct = 60f,
            };
            string text = SkillTableRules.PassivePreviewText(row, 1000f, 2, ctx);
            Assert.Contains("伤害加成+9.1%", text);
        }

        // 真身联动：平时 ×1，真身期间 ×2（20 × 1.15 × 2 = 46.0）
        [Fact]
        public void PassivePreview_TrueBodyLink_DoublesWhileActive_AndShowsLinkNote()
        {
            var row = Row("W01_P01", PassiveMode.TrueBodyLink, PassiveTrigger.None, "damage_pct=20");
            var ctx = new PassiveContext
            {
                SoulId = "W01",
                IsTrueBodyActive = true,
                ValueScale = 1f,
                TypeDiminish = 0.7f,
                AffixDiminish = 0.7f,
                ResistCapPct = 60f,
            };
            string text = SkillTableRules.PassivePreviewText(row, 100f, 1, ctx);
            Assert.Contains("伤害加成+46.0%", text);

            // 说明文本与「真身联动」状态挂钩：开启 → ×2；未开启 → 提示 70 级真身
            string on = SkillTableRules.TrueBodyLinkNote(row, "W01", true);
            string idle = SkillTableRules.TrueBodyLinkNote(row, "W01", false);
            Assert.Contains("真身联动", on);
            Assert.Contains("×2", on);
            Assert.Contains("真身联动", idle);
            Assert.DoesNotContain("真身期间", idle);

            // W22（灵肴鼎）不支持真身联动：无说明
            Assert.Equal("", SkillTableRules.TrueBodyLinkNote(row, "W22", true));
        }

        [Fact]
        public void PassivePreview_NonLinkRows_HaveNoTrueBodyNote()
        {
            var row = Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=5");
            Assert.Equal("", SkillTableRules.TrueBodyLinkNote(row, "W01", true));
            Assert.Equal("", SkillTableRules.TrueBodyLinkNote(null, "W01", true));
        }

        [Fact]
        public void PassivePreview_TriggerRows_ShowTriggeredValues()
        {
            var row = Row("W01_P03", PassiveMode.Conditional, PassiveTrigger.HpBelow, "damage_pct=10", condition: "hp_pct=30");
            var ctx = new PassiveContext { SoulId = "W01", HpRatio = 0.9f, ResistCapPct = 60f };
            // 预览强制半血触发：10 × 1.00 × 1.0 = 10.0
            string text = SkillTableRules.PassivePreviewText(row, 10f, 1, ctx);
            Assert.Contains("伤害加成+10.0%", text);
        }

        [Fact]
        public void PassivePreview_NullRow_ReturnsEmpty()
        {
            Assert.Equal("", SkillTableRules.PassivePreviewText(null, 10f, 1, new PassiveContext()));
        }

        // 工单 10：流派 scope_tag 显示必须用中文领域名，内部英文代号（slash/blunt 等）绝不进 UI
        [Theory]
        [InlineData("slash", "斩击")]
        [InlineData("blunt", "钝击")]
        [InlineData("pierce", "穿刺")]
        [InlineData("fire", "烈焰")]
        [InlineData("poison", "剧毒")]
        [InlineData("all", "全系")]
        public void PassivePreview_ScopeTag_ShowsChineseLabel_NotRawEnglishCode(string tag, string label)
        {
            var row = Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", scopeTag: tag);
            var ctx = new PassiveContext
            {
                SoulId = "W01",
                ValueScale = 1f,
                TypeDiminish = 0.7f,
                AffixDiminish = 0.7f,
                ResistCapPct = 60f,
            };
            string text = SkillTableRules.PassivePreviewText(row, 1000f, 2, ctx);
            Assert.Contains(label + "伤+", text);
            Assert.DoesNotContain(tag + "伤+", text);
            Assert.DoesNotContain(tag, text);
        }

        // 工单 10 完备性互锁：PassiveScopeTags.AllTags 全 18 标签逐一过 PassivePreviewText 双语渲染——
        // 16 个伤害通道标签显示 L.T 双语流派名（中文模式绝不出现纯英文代号、英文模式绝不漏中文标签），
        // aoe/control 走范围/控制通道文案；任何模式绝不出现小写原始蛇形代号（two_handed/projectile/channel）
        [Fact]
        public void PassivePreview_AllScopeTags_RenderLocalizedLabels_InBothLanguages()
        {
            var ctx = new PassiveContext
            {
                SoulId = "W01",
                ValueScale = 1f,
                TypeDiminish = 0.7f,
                AffixDiminish = 0.7f,
                ResistCapPct = 60f,
            };

            Assert.Equal(18, PassiveScopeTags.AllTags.Count);

            for (int i = 0; i < PassiveScopeTags.AllTags.Count; i++)
            {
                string tag = PassiveScopeTags.AllTags[i];
                var row = Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", scopeTag: tag);

                L.UseEnglish = false;
                string zh = SkillTableRules.PassivePreviewText(row, 1000f, 2, ctx);
                Assert.DoesNotContain(tag, zh); // 中文模式不出现纯英文代号
                Assert.DoesNotContain("two_handed", zh);
                Assert.DoesNotContain("projectile", zh);
                Assert.DoesNotContain("channel", zh);

                L.UseEnglish = true;
                string en;
                try { en = SkillTableRules.PassivePreviewText(row, 1000f, 2, ctx); }
                finally { L.UseEnglish = false; }

                Assert.DoesNotContain(tag, en); // 英文模式不出现小写原始蛇形代号
                Assert.DoesNotContain("two_handed", en);
                Assert.DoesNotContain("projectile", en);
                Assert.DoesNotContain("channel", en);

                // aoe/control 经 EvaluateScopeModifier 走范围/控制通道文案（不经 ScopeLabel）
                if (tag == PassiveScopeTags.Aoe) { Assert.Contains("范围+", zh); continue; }
                if (tag == PassiveScopeTags.Control) { Assert.Contains("控制+", zh); continue; }

                string zhLabel = ExpectedScopeLabel(tag, false);
                string enLabel = ExpectedScopeLabel(tag, true);
                Assert.Contains(zhLabel + "伤+", zh);
                Assert.DoesNotContain(enLabel + "伤+", zh);
                Assert.Contains(enLabel + "伤+", en);
                Assert.DoesNotContain(zhLabel + "伤+", en); // 英文模式不漏中文标签
            }
        }

        // 与实现独立的期望表：18 标签双语领域名（互锁 L.T 词条与 ScopeLabel 映射不得漂移）
        private static string ExpectedScopeLabel(string tag, bool english)
        {
            switch (tag)
            {
                case PassiveScopeTags.All: return english ? "All" : "全系";
                case PassiveScopeTags.Slash: return english ? "Slash" : "斩击";
                case PassiveScopeTags.Blunt: return english ? "Blunt" : "钝击";
                case PassiveScopeTags.Pierce: return english ? "Pierce" : "穿刺";
                case PassiveScopeTags.Fire: return english ? "Flame" : "烈焰";
                case PassiveScopeTags.Frost: return english ? "Frost" : "冰霜";
                case PassiveScopeTags.Lightning: return english ? "Lightning" : "雷电";
                case PassiveScopeTags.Poison: return english ? "Poison" : "剧毒";
                case PassiveScopeTags.Shield: return english ? "Shield" : "护盾";
                case PassiveScopeTags.Heal: return english ? "Heal" : "治疗";
                case PassiveScopeTags.Projectile: return english ? "Projectile" : "投射";
                case PassiveScopeTags.Channel: return english ? "Channel" : "引导";
                case PassiveScopeTags.Dash: return english ? "Dash" : "突进";
                case PassiveScopeTags.Ranged: return english ? "Ranged" : "远程";
                case PassiveScopeTags.TwoHanded: return english ? "Two-Handed" : "双手";
                case PassiveScopeTags.Undead: return english ? "Undead" : "亡灵";
                default: return "??";
            }
        }

        [Fact]
        public void PassiveLine_AppendsTrueBodyNote_WithoutGarbledSeparators()
        {
            string line = SkillTableRules.PassiveLine("J", "治愈之光", "生命回复+2.0/s", "真身联动：真身期间 ×2");
            Assert.Equal("J 治愈之光（被动）  生命回复+2.0/s · 真身联动：真身期间 ×2", line);
        }

        // ---------- 魂骨 6 部位对比与增量 ----------

        [Fact]
        public void BestBagLine_UpgradeShowsDiffWithArrow()
        {
            var s = new BoneSlotSnapshot { Slot = "head", EquippedYear = 12000, BestBagYear = 18000 };
            Assert.Equal("背包最佳：18,000年（+6,000 ↑）", BoneCompareRules.BestBagLine(s));
            Assert.Equal("+6,000 ↑", BoneCompareRules.DiffText(12000, 18000));
        }

        [Fact]
        public void BestBagLine_EmptySlotShowsEquippable()
        {
            var s = new BoneSlotSnapshot { Slot = "armL", EquippedYear = 0, BestBagYear = 18000 };
            Assert.Equal("背包最佳：18,000年（可装备 ↑）", BoneCompareRules.BestBagLine(s));
        }

        [Fact]
        public void BestBagLine_NotStrictlyBetter_ShowsPlainYearWithoutArrow()
        {
            var s = new BoneSlotSnapshot { Slot = "torso", EquippedYear = 20000, BestBagYear = 18000 };
            Assert.Equal("背包最佳：18,000年", BoneCompareRules.BestBagLine(s));
            // 同年也不升级（必须严格高于）
            var same = new BoneSlotSnapshot { Slot = "torso", EquippedYear = 18000, BestBagYear = 18000 };
            Assert.Equal("背包最佳：18,000年", BoneCompareRules.BestBagLine(same));
        }

        [Fact]
        public void BestBagLine_NoBagBone_ReturnsEmpty()
        {
            var s = new BoneSlotSnapshot { Slot = "legR", EquippedYear = 9000, BestBagYear = 0 };
            Assert.Equal("", BoneCompareRules.BestBagLine(s));
        }

        // ---------- 一键融合最佳判定 ----------

        [Fact]
        public void CanUpgrade_OnlyWhenBagBestExists_AndStrictlyHigherOrEmptySlot()
        {
            Assert.True(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 0, BestBagYear = 10000 }));
            Assert.True(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 9000, BestBagYear = 10000 }));
            Assert.False(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 10000, BestBagYear = 10000 }));
            Assert.False(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 12000, BestBagYear = 10000 }));
            Assert.False(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 9000, BestBagYear = 0 }));
            Assert.False(BoneCompareRules.CanUpgrade(new BoneSlotSnapshot { EquippedYear = 0, BestBagYear = 0 }));
        }

        [Fact]
        public void FuseAll_DisabledWithReason_WhenNoBetterBoneExists()
        {
            var slots = new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 20000, BestBagYear = 18000 },
                new BoneSlotSnapshot { Slot = "torso", EquippedYear = 0, BestBagYear = 0 },
            };
            bool enabled;
            string label = BoneCompareRules.FuseAllText(slots, out enabled);
            Assert.False(enabled);
            Assert.Equal("无更优魂骨可融合", label);
            Assert.Equal(0, BoneCompareRules.FusableCount(slots));
        }

        [Fact]
        public void FuseAll_Enabled_WhenAnySlotUpgradable()
        {
            var slots = new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 20000, BestBagYear = 18000 },
                new BoneSlotSnapshot { Slot = "armR", EquippedYear = 9000, BestBagYear = 15000 },
            };
            bool enabled;
            string label = BoneCompareRules.FuseAllText(slots, out enabled);
            Assert.True(enabled);
            Assert.Equal("一键融合最佳魂骨", label);
            Assert.Equal(1, BoneCompareRules.FusableCount(slots));
        }

        // ---------- 满包禁剥离 ----------

        [Fact]
        public void Strip_BlockedWhenBagFull_WithExplicitReasonText()
        {
            var req = new BoneStripRequest
            {
                HasSoul = true,
                ReadOnly = false,
                SlotOccupied = true,
                HasInventory = true,
                HaveEmptySlot = false,
            };
            Assert.Equal(BoneStripOutcome.BlockNoSpace, BoneStripRules.Evaluate(req));
            Assert.Equal("背包已满，无法剥离退回", BoneCompareRules.StripFullBagText());
        }

        [Fact]
        public void Strip_AllowedOnlyWhenOccupiedAndBagHasSpace()
        {
            var full = new BoneStripRequest { HasSoul = true, SlotOccupied = true, HasInventory = true, HaveEmptySlot = false };
            Assert.Equal(BoneStripOutcome.BlockNoSpace, BoneStripRules.Evaluate(full));

            var emptySlot = new BoneStripRequest { HasSoul = true, SlotOccupied = false, HasInventory = true, HaveEmptySlot = true };
            Assert.Equal(BoneStripOutcome.BlockNoSlot, BoneStripRules.Evaluate(emptySlot));

            var ready = new BoneStripRequest { HasSoul = true, SlotOccupied = true, HasInventory = true, HaveEmptySlot = true };
            Assert.Equal(BoneStripOutcome.Proceed, BoneStripRules.Evaluate(ready));
        }

        // ---------- 5s 剥离部位锁倒计时 ----------

        [Theory]
        [InlineData(4.3f, "剥离锁 4.3s")]
        [InlineData(0.2f, "剥离锁 0.2s")]
        [InlineData(5.0f, "剥离锁 5.0s")]
        public void StripLockText_FormatsOneDecimalCountdown(float remaining, string expected)
        {
            Assert.Equal(expected, BoneCompareRules.StripLockText(remaining));
        }

        // ---------- 顶部金色 ↑ 角标增消 ----------

        [Fact]
        public void HasUpgradeBadge_TrueOnlyWhenStrictlyBetterOrEmptyEquippable()
        {
            Assert.True(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 0, BestBagYear = 10000 },
            }));

            Assert.True(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 9000, BestBagYear = 10000 },
            }));

            Assert.False(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 10000, BestBagYear = 10000 },
            }));

            Assert.False(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 12000, BestBagYear = 10000 },
            }));

            Assert.False(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "head", EquippedYear = 0, BestBagYear = 0 },
            }));

            Assert.False(BoneCompareRules.HasUpgradeBadge(new List<BoneSlotSnapshot>()));
        }

        // 角标增消闭环：融合（背包最佳入槽、背包清空）或移出后立即返回 false
        [Fact]
        public void Badge_Disappears_AfterFuseOrBagRemoval()
        {
            var slots = new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "armL", EquippedYear = 8000, BestBagYear = 16000 },
            };
            Assert.True(BoneCompareRules.HasUpgradeBadge(slots));

            // 融合：已装备 = 背包最佳，背包不再有更优 → false
            var afterFuse = new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "armL", EquippedYear = 16000, BestBagYear = 0 },
            };
            Assert.False(BoneCompareRules.HasUpgradeBadge(afterFuse));

            // 移出背包：背包无骨 → false
            var afterMoveOut = new List<BoneSlotSnapshot>
            {
                new BoneSlotSnapshot { Slot = "armL", EquippedYear = 8000, BestBagYear = 0 },
            };
            Assert.False(BoneCompareRules.HasUpgradeBadge(afterMoveOut));
        }

        // ---------- 测试行构造（与 PassiveEngineTests 同款真实解析路径） ----------

        private static PassiveSkillRowV2 Row(
            string skillId,
            PassiveMode mode,
            PassiveTrigger trigger,
            string effects,
            string condition = "",
            string scopeTag = "",
            int slot = 1)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(effects, out effectMap, out error), "effects 非法：" + error);

            SkillParamMap conditionMap;
            Assert.True(SkillParamRules.TryParseCondition(trigger, condition, out conditionMap, out error), "condition 非法：" + error);

            return new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = skillId.Length >= 3 ? skillId.Substring(0, 3) : skillId,
                Slot = slot,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = mode,
                Trigger = trigger,
                Condition = conditionMap,
                ScopeTag = scopeTag,
                Effects = effectMap,
            };
        }
    }
}
