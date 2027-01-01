using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-30 尘最终拍板（全抗性那批只保留两项，其余保持回退态）：
    ///  ① 全抗并入八系同层相加（删旧「全抗独立乘区」ScaleAll 层），一起相加后只吃一道 ResCap 封顶（60% / 护甲·盾 70%）；
    ///  ② 属性页八系抗性卡数值显示「未封顶合计」（含全抗），右侧「 / X%」仍为上限；
    ///  ③ 卡阵下方一行「※ 抗性上限 X%：超过的部分不生效。」（X 随武魂动态）；
    ///  ④ 「全抗性」次卡保持回退原样（Label「全抗性」/「All Resist」、note「最高单系 X% / cap%」，不追加其它文案）；
    ///  ⑤ 抗性写账本前的预钳仍在（PassiveEngine.ApplyCaps 钳 7 个抗性槽 + RingAffixCalculator.AddResistance Math.Min(cap)）；
    ///  ⑥ 布局预算：说明行盒高 18（13 时 TMP 不渲染），不得与八系卡阵 / 子页签挤叠（垂直摆位单源 CharSheetLayoutRules）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ResistSameLayerTests : IDisposable
    {
        private readonly bool _origEnglish;

        public ResistSameLayerTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------------- ① 战斗公式：同层相加 + 统一封顶 ----------------

        [Fact]
        public void Combat_AllResist_AddsIntoEverySeries_SameLayer_ThenUnifiedCap()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "skill:resall", Stat = StatusStat.ResAllPct, Value = 30f, Duration = 10f }, 10f);
            var profile = new PlayerDefenseProfile
            {
                ResBluntPct = 40f,
                ResSlashPct = 60f,
                ResFirePct = 10f,
                ResistCapPct = 60f,
            };

            var d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f, Slash = 100f, Fire = 100f, Frost = 100f },
                ledger, profile, isBlocking: false, now: 11f, out bool parried, out _);

            Assert.False(parried);
            // Blunt：40 + 30 = 70 → cap 60 ⇒ 剩 40
            Assert.Equal(40f, d.Blunt, 3);
            // Slash：60 + 30 = 90 → cap 60 ⇒ 剩 40
            Assert.Equal(40f, d.Slash, 3);
            // Fire：10 + 30 = 40（未触顶）⇒ 剩 60
            Assert.Equal(60f, d.Fire, 3);
            // Frost：0 + 30 = 30 ⇒ 剩 70（全抗也加到原本为 0 的系）
            Assert.Equal(70f, d.Frost, 3);
        }

        [Fact]
        public void Combat_AllResist_IsNoLongerAnIndependentMultiplierLayer()
        {
            // 旧口径：单系 60 + 全抗 30 ⇒ 1-(1-0.6)(1-0.3)=72% 免伤 ⇒ 剩 28（超过 60% 上限）；
            // 新口径：同层 60+30=90 → 封顶 60 ⇒ 剩 40。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "skill:resall", Stat = StatusStat.ResAllPct, Value = 30f, Duration = 10f }, 10f);
            var profile = new PlayerDefenseProfile { ResBluntPct = 60f, ResistCapPct = 60f };

            var d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f }, ledger, profile, isBlocking: false, now: 11f, out _, out _);

            Assert.Equal(40f, d.Blunt, 3);
        }

        [Fact]
        public void Combat_AllResist_BonePlusStatus_SumsThenCaps()
        {
            // 魂骨全抗（PassiveOrBoneResAllPct=10）+ 账本全抗（20）+ 单系（40）= 70 → 封顶 60 ⇒ 剩 40
            // 单系 25 的一侧：25 + 10 + 20 = 55（未触顶）⇒ 剩 45
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "skill:resall", Stat = StatusStat.ResAllPct, Value = 20f, Duration = 10f }, 10f);
            var profile = new PlayerDefenseProfile
            {
                ResBluntPct = 40f,
                ResChopPct = 25f,
                PassiveOrBoneResAllPct = 10f,
                ResistCapPct = 60f,
            };

            var d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f, Chop = 100f }, ledger, profile, isBlocking: false, now: 11f, out _, out _);

            Assert.Equal(40f, d.Blunt, 3);
            Assert.Equal(45f, d.Chop, 3);
        }

        [Fact]
        public void Combat_DefenseArchetype_Cap70_LetsCombinedResistReachSeventy()
        {
            // 上限随武魂：W11~W13 护甲 / W18 盾 = 默认 60 + 10 = 70；其余 60
            Assert.Equal(70f, ArchetypeRules.ResistCapPct("W11", 60f), 3);
            Assert.Equal(70f, ArchetypeRules.ResistCapPct("W12", 60f), 3);
            Assert.Equal(70f, ArchetypeRules.ResistCapPct("W13", 60f), 3);
            Assert.Equal(70f, ArchetypeRules.ResistCapPct("W18", 60f), 3);
            Assert.Equal(60f, ArchetypeRules.ResistCapPct("W01", 60f), 3);

            // 同一组输入（单系 60 + 全抗 44.6 = 104.6）在 70 上限下 ⇒ 封顶 70 ⇒ 剩 30；在 60 上限下 ⇒ 剩 40
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "skill:resall", Stat = StatusStat.ResAllPct, Value = 44.6f, Duration = 10f }, 10f);
            var cap70 = new PlayerDefenseProfile { ResFirePct = 60f, ResistCapPct = 70f };
            var cap60 = new PlayerDefenseProfile { ResFirePct = 60f, ResistCapPct = 60f };

            var d70 = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Fire = 100f }, ledger, cap70, isBlocking: false, now: 11f, out _, out _);
            var d60 = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Fire = 100f }, ledger, cap60, isBlocking: false, now: 11f, out _, out _);

            Assert.Equal(30f, d70.Fire, 3);
            Assert.Equal(40f, d60.Fire, 3);
        }

        // ---------------- ② 账本未封顶读法（属性页显示专用） ----------------

        [Fact]
        public void Ledger_GetStatUncapped_ReturnsRawSum_WhileGetStatStillCaps()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "s1:fire", Stat = StatusStat.FireResPct, Value = 60f, Duration = 30f }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "s2:fire", Stat = StatusStat.FireResPct, Value = 30f, Duration = 30f }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "s3:all", Stat = StatusStat.ResAllPct, Value = 44.6f, Duration = 30f }, 1f);
            var caps = new StatusCaps { ResistCapPct = 60f };

            // 封顶口径（战斗/结算走这条）不变：60
            Assert.Equal(60f, ledger.GetStat(StatusStat.FireResPct, 11f, caps), 3);
            // 未封顶合计：60 + 30 = 90
            Assert.Equal(90f, ledger.GetStatUncapped(StatusStat.FireResPct, 11f), 3);
            // 未触顶的 stat 两种读法一致
            Assert.Equal(44.6f, ledger.GetStatUncapped(StatusStat.ResAllPct, 11f), 3);
            Assert.Equal(44.6f, ledger.GetStat(StatusStat.ResAllPct, 11f, caps), 3);
        }

        [Fact]
        public void Ledger_GetStatUncapped_HonorsExpiry_AndIsZeroForMissingStat()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "s1:fire", Stat = StatusStat.FireResPct, Value = 75f, Duration = 5f }, 1f);
            Assert.Equal(75f, ledger.GetStatUncapped(StatusStat.FireResPct, 2f), 3);
            Assert.Equal(0f, ledger.GetStatUncapped(StatusStat.FireResPct, 7f), 3);   // 过期
            Assert.Equal(0f, ledger.GetStatUncapped(StatusStat.PoisonResPct, 2f), 3); // 无条目
        }

        // ---------------- ③ 属性页显示：未封顶合计 + 动态上限 + 说明行 ----------------

        [Fact]
        public void ViewModel_ResistCards_ShowUncappedTotals_AndSecondaryCardStaysOriginal()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 80,
                ResistCapPct = 60f,
                ResAllPct = 44.6f,
                Resists = new ResistTotals { Blunt = 44.6f, Fire = 104.6f, Frost = 74.6f },
            });

            // 单系 60 + 全抗 44.6 的超上限合计原样显示，不加括号/小字/警示
            Assert.Equal("104.6%", vm.ResistCards[4].CurrentText);
            Assert.Equal(" / 60%", vm.ResistCards[4].CapText);
            Assert.Equal("104.6% / 60%", vm.ResistCards[4].CombinedText);
            Assert.Equal("74.6%", vm.ResistCards[5].CurrentText);
            Assert.Equal("44.6%", vm.ResistCards[0].CurrentText);

            // 全抗性次卡保持回退原样：Label 仍是「全抗性」、note 仍是「最高单系 X% / cap%」（不得追加「已加到每一系」）
            Assert.Equal("全抗性", vm.SecondaryCards[1].Label);
            Assert.Equal("+44.6%", vm.SecondaryCards[1].ValueText);
            Assert.Equal("最高单系 104.6% / 60%", vm.SecondaryCards[1].NoteText);
            Assert.DoesNotContain("已加到每一系", vm.SecondaryCards[1].NoteText);

            // 卡阵下方说明行（上限用动态值，新文案）
            Assert.Equal("※ 抗性上限 60%：超过的部分不生效。", vm.ResistCapNote);
        }

        [Fact]
        public void ViewModel_ResistCapNote_AndCapLabel_FollowArchetypeCap_60_vs_70()
        {
            float capNormal = ArchetypeRules.ResistCapPct("W01", 60f);
            float capArmor = ArchetypeRules.ResistCapPct("W11", 60f);
            float capShield = ArchetypeRules.ResistCapPct("W18", 60f);

            var normal = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 80,
                ResistCapPct = capNormal,
                Resists = new ResistTotals { Blunt = 104.6f },
            });
            var armor = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 80,
                ResistCapPct = capArmor,
                Resists = new ResistTotals { Blunt = 104.6f },
            });
            var shield = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 80,
                ResistCapPct = capShield,
                Resists = new ResistTotals { Blunt = 104.6f },
            });

            Assert.Equal("※ 抗性上限 60%：超过的部分不生效。", normal.ResistCapNote);
            Assert.Equal("※ 抗性上限 70%：超过的部分不生效。", armor.ResistCapNote);
            Assert.Equal("※ 抗性上限 70%：超过的部分不生效。", shield.ResistCapNote);
            Assert.Equal(" / 60%", normal.ResistCards[0].CapText);
            Assert.Equal(" / 70%", armor.ResistCards[0].CapText);
            Assert.Equal(" / 70%", shield.ResistCards[0].CapText);
            Assert.Equal("最高单系 104.6% / 70%", armor.SecondaryCards[1].NoteText);

            L.UseEnglish = true;
            var en = CharStatsViewModel.Build(new CharStatsInput { Level = 80, ResistCapPct = 70f });
            Assert.Contains("Resist cap 70%", en.ResistCapNote);
            Assert.Contains("does not apply", en.ResistCapNote);
            Assert.Equal("All Resist", en.SecondaryCards[1].Label);
            Assert.Equal("Peak 0.0% / 70%", en.SecondaryCards[1].NoteText);
        }

        // ---------------- ④ 抗性写账本前的预钳仍在（回退态，未随本批去掉） ----------------

        [Fact]
        public void PreClamp_PassiveResistSlots_StillCappedBeforeLedger()
        {
            var entry = BuildPassiveEntry("W11_P01",
                "res_all_pct=200;phys_res_pct=200;elem_res_pct=200;"
                + "fire_res_pct=200;frost_res_pct=200;lightning_res_pct=200;poison_res_pct=200");

            var result = PassiveEngine.Compute(new List<PassiveSkillEntry> { entry }, new PassiveContext { SoulId = "W11" });

            // W11 上限 70%：7 个抗性槽在进账本前已被 ApplyCaps 钳到 70（不是 200）
            Assert.Equal(70f, result.ResAllPct, 3);
            Assert.Equal(70f, result.PhysResPct, 3);
            Assert.Equal(70f, result.ElemResPct, 3);
            Assert.Equal(70f, result.FireResPct, 3);
            Assert.Equal(70f, result.FrostResPct, 3);
            Assert.Equal(70f, result.LightningResPct, 3);
            Assert.Equal(70f, result.PoisonResPct, 3);
        }

        [Fact]
        public void PreClamp_RingAffixAddResistance_StillMathMinCap()
        {
            var rings = new List<AbsorbedRingRecord>
            {
                new AbsorbedRingRecord { Slot = 1, Year = 400, AffixIds = new List<string> { "ironwall", "plated" } },
            };

            // ironwall + plated = ResBlunt 10；cap 8 ⇒ 仍被 AddResistance 的 Math.Min(cap, ...) 钳到 8
            var bonus = RingAffixCalculator.Compute(rings, 8f);
            Assert.Equal(8f, bonus.ResBlunt, 3);
        }

        // ---------------- ⑤ 布局预算：说明行不挤叠 ----------------

        [Fact]
        public void Layout_ResistCapNoteRow_FitsBetweenResistGridAndDetailTabs()
        {
            // 卡阵底 = 顶 + 2 行卡高 + 1 行缝（4×2 卡阵）
            Assert.Equal(
                CharSheetLayoutRules.ResistCardsTopY + CharSheetLayoutRules.ResistCardHeight * 2f + CharSheetLayoutRules.ResistRowGap,
                CharSheetLayoutRules.ResistCardsBottomY, 3);
            Assert.True(CharSheetLayoutRules.ResistNoteTopY > CharSheetLayoutRules.ResistCardsBottomY);
            // 盒高必须够 TMP 单行渲染（实测 13 时整行不显示）
            Assert.True(CharSheetLayoutRules.ResistNoteHeight >= 16f);
            // 关键不挤叠：说明行底 ≤ 子页签顶
            Assert.True(CharSheetLayoutRules.ResistNoteBottomY <= CharSheetLayoutRules.ResistDetailTabY,
                "说明行与子页签挤叠：" + CharSheetLayoutRules.ResistNoteBottomY + " > " + CharSheetLayoutRules.ResistDetailTabY);
            // 子页签底（Y 297 + H 28 = 325）仍在明细区顶（329）之上
            Assert.True(CharSheetLayoutRules.ResistDetailTabY + 28f < CharSheetLayoutRules.DetailTopY);
            // 说明行不得顶到抗性区标题：标题 y=166 + 高 18 = 184 < 卡阵顶 187
            Assert.True(CharSheetLayoutRules.ResistTitleY + 18f < CharSheetLayoutRules.ResistCardsTopY);
        }

        // ---------------- ⑥ 宿主接线源码锁 ----------------

        [Fact]
        public void Host_Wiring_UsesUncappedReads_AddsAllResistIntoEverySeries_AndUsesProfileCap()
        {
            string view = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabStatsView.cs"))).Replace("\r\n", "\n");
            // 八系与物理/元素通道都读未封顶（DdBuffs.Get 会按抗性帽钳）
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.PhysResPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.ElemResPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.ResAllPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.FireResPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.FrostResPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.LightningResPct)", view);
            Assert.Contains("DdBuffs.GetUncapped(soul, StatusStat.PoisonResPct)", view);
            // 全抗同层加进八系每一系
            Assert.Contains("Blunt = profile.ResBluntPct + physStatus + resAllRaw,", view);
            Assert.Contains("Fire = profile.ResFirePct + elemStatus + DdBuffs.GetUncapped(soul, StatusStat.FireResPct) + resAllRaw,", view);
            // 上限走 profile 动态值（禁写死 60）
            Assert.Contains("ResistCapPct = profile.ResistCapPct,", view);
            Assert.DoesNotContain("ResistCapPct = 60", view);
            // 说明行接线
            Assert.Contains("_resistCapNoteLabel.text = vm.ResistCapNote", view);
            Assert.Contains("CharSheetLayoutRules.ResistNoteTopY", view);

            string combat = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "CombatPipeline.cs"))).Replace("\r\n", "\n");
            // 旧「全抗独立乘区」已删
            Assert.DoesNotContain("totalResAllFrac", combat);
            Assert.Contains("float resAllTotal = p.PassiveOrBoneResAllPct + statusResAll;", combat);
            Assert.Contains("(p.ResBluntPct + statusPhysRes + resAllTotal) / 100f", combat);
            Assert.Contains("(p.ResFirePct + statusElemRes + statusFireRes + resAllTotal) / 100f", combat);

            // 回退态锁：全抗次卡不改名、不追加「已加到每一系」；本地化里也不得有 char_res_all_added
            string vm = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "CharStatsViewModel.cs"))).Replace("\r\n", "\n");
            Assert.Contains("Label = en ? \"All Resist\" : \"全抗性\",", vm);
            Assert.DoesNotContain("char_res_all_added", vm);
            Assert.DoesNotContain("全抗性加成", vm);
            string loc = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "Localization.cs"));
            Assert.DoesNotContain("char_res_all_added", loc);

            // 回退态锁：预钳仍在（未去掉 ApplyCaps 抗性钳 / AddResistance Math.Min）
            string passive = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "PassiveEngine.cs"))).Replace("\r\n", "\n");
            Assert.Contains("if (raw[index] > resistCapPct) raw[index] = resistCapPct;", passive);
            string ring = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "RingAffixRules.cs"))).Replace("\r\n", "\n");
            Assert.Contains("bonus.ResBlunt = Math.Min(cap, bonus.ResBlunt + pct);", ring);
        }

        private static PassiveSkillEntry BuildPassiveEntry(string skillId, string effects)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(effects, out effectMap, out error), "effects 线语法非法：" + error);
            SkillParamMap conditionMap;
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.None, "", out conditionMap, out error), "condition 非法：" + error);
            var row = new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = skillId.Length >= 3 ? skillId.Substring(0, 3) : skillId,
                Slot = 1,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = PassiveMode.Permanent,
                Trigger = PassiveTrigger.None,
                Condition = conditionMap,
                ScopeTag = "",
                Effects = effectMap
            };
            return new PassiveSkillEntry(row, 10f, 1);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
