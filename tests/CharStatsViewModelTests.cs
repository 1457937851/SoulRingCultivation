using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M4 工单 04 切片 C：属性页纯核心聚合 ViewModel 离线锁定。
    // 覆盖：8 系抗性全 0 不跳过 + F11 格式正则匹配、5 主卡 + 3 次卡 + 3 组明细非空、
    // 工单 07 新增 HpRegenPct / SpiritRegenPct / StaminaRegen 真实展示、InvariantCulture 抗区域逗号保护。
    [Collection("StaticRuntimeState")]
    public sealed class CharStatsViewModelTests : IDisposable
    {
        private static readonly Regex ResistCurCapRegex = new Regex(@"\d+\.\d% / \d+%", RegexOptions.Compiled);
        private readonly bool _origEnglish;

        public CharStatsViewModelTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void ResistCards_AllZero_OutputsAllEightInFixedOrder_NeverSkipsZero()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 10,
                ResistCapPct = 60f,
                Resists = new ResistTotals(),
            });

            Assert.Equal("抗性（当前总值 / 上限）", vm.ResistSectionTitle);
            Assert.Equal(8, vm.ResistCards.Length);

            string[] expectedNames =
            {
                "钝击抗性", "斩击抗性", "穿刺抗性", "砍击抗性",
                "烈焰抗性", "冰霜抗性", "雷电抗性", "剧毒抗性",
            };
            for (int i = 0; i < 8; i++)
            {
                var card = vm.ResistCards[i];
                Assert.Equal(expectedNames[i], card.Name);
                Assert.Equal("0.0%", card.CurrentText);
                Assert.Equal(" / 60%", card.CapText);
                Assert.Equal("0.0% / 60%", card.CombinedText);
                Assert.Matches(ResistCurCapRegex, card.CombinedText);
                Assert.False(string.IsNullOrEmpty(card.ShortTag));
            }

            // 次卡 2（全抗汇总）脚注同步保持 \d+\.\d% / \d+% 供 F11 直接命中
            Assert.Matches(ResistCurCapRegex, vm.SecondaryCards[1].NoteText);
        }

        [Fact]
        public void ResistCards_NonZeroAndCustomCap70_FormatsAccurately()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 70,
                ResistCapPct = 70f,
                ResAllPct = 15f,
                Resists = new ResistTotals
                {
                    Blunt = 12.5f,
                    Slash = 0f,
                    Pierce = 8.25f,
                    Chop = 3f,
                    Fire = 45.6f,
                    Frost = 0f,
                    Lightning = 22.1f,
                    Poison = 60f,
                },
            });

            Assert.Equal("12.5%", vm.ResistCards[0].CurrentText);
            Assert.Equal(" / 70%", vm.ResistCards[0].CapText);
            Assert.Equal("12.5% / 70%", vm.ResistCards[0].CombinedText);

            Assert.Equal("0.0%", vm.ResistCards[1].CurrentText);
            Assert.Equal(" / 70%", vm.ResistCards[1].CapText);

            Assert.Equal("60.0%", vm.ResistCards[7].CurrentText);
            Assert.Contains("60.0% / 70%", vm.SecondaryCards[1].NoteText);
        }

        [Fact]
        public void CardsAndThreeDetailGroups_AreNonEmpty_AndIncludeTicket07Vitals()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 42,
                LevelCap = 50,
                SoulName = "蓝银皇",
                IsAwakened = true,
                RingsAbsorbed = 4,
                BonesEquipped = 3,
                MasteryPct = 68.5f,
                Hp = 210f,
                HpMax = 320f,
                Spirit = 120f,
                SpiritMax = 180f,
                SpiritRegenPerSecond = 6.9f,
                Stamina = 140f,
                StaminaMax = 160f,
                StaminaMaxFlatBonus = 40f,
                ShieldHp = 45f,
                ShieldMaxCap = 256f,
                HpRegenPct = 30f,
                HpRegenFlat = 1.5f,
                SpiritRegenPct = 15f,
                SpiritRegenFlat = 0.5f,
                StaminaRegenPct = 20f,
                AtkSpeedPct = 25f,
                CdrPct = 18f,
                BodyArmor = 84.5f,
                ArmorFlat = 20f,
                ArmorPct = 12f,
                TotalDamagePct = 48f,
                BlockValueFlat = 65f,
                BlockReducePct = 15f,
                ResistCapPct = 60f,
            });

            Assert.Equal("Lv.42 · 魂宗", vm.LevelTitleLine);
            Assert.Equal(3, vm.HeaderClusters.Length);
            Assert.Equal("4/9", vm.HeaderClusters[0].ValueText);
            Assert.Equal("3/6", vm.HeaderClusters[1].ValueText);
            Assert.Equal("68.5%", vm.HeaderClusters[2].ValueText);

            Assert.Equal(5, vm.PrimaryCards.Length);
            for (int i = 0; i < vm.PrimaryCards.Length; i++)
            {
                Assert.False(string.IsNullOrWhiteSpace(vm.PrimaryCards[i].Label));
                Assert.False(string.IsNullOrWhiteSpace(vm.PrimaryCards[i].ValueText));
            }

            Assert.Equal(3, vm.SecondaryCards.Length);
            for (int i = 0; i < vm.SecondaryCards.Length; i++)
            {
                Assert.False(string.IsNullOrWhiteSpace(vm.SecondaryCards[i].Label));
                Assert.False(string.IsNullOrWhiteSpace(vm.SecondaryCards[i].ValueText));
                Assert.False(string.IsNullOrWhiteSpace(vm.SecondaryCards[i].NoteText));
            }

            Assert.NotEmpty(vm.DamageDetails);
            Assert.NotEmpty(vm.DefenseDetails);
            Assert.NotEmpty(vm.OtherDetails);
            Assert.Same(vm.DamageDetails, vm.DetailsFor(CharDetailTab.Damage));
            Assert.Same(vm.DefenseDetails, vm.DetailsFor(CharDetailTab.Defense));
            Assert.Same(vm.OtherDetails, vm.DetailsFor(CharDetailTab.Other));

            AssertAllRowsNonEmpty(vm.DamageDetails);
            AssertAllRowsNonEmpty(vm.DefenseDetails);
            AssertAllRowsNonEmpty(vm.OtherDetails);

            // 工单 07 新增维度的真实数值核对
            Assert.Contains(vm.OtherDetails, d => d.Label.Contains("生命回复") && d.Value == "+30%" && d.Note.Contains("×1.30"));
            Assert.Contains(vm.OtherDetails, d => d.Label.Contains("魂力回复") && d.Value == "+15%" && d.Note.Contains("6.9/s") && d.Note.Contains("×1.15"));
            Assert.Contains(vm.OtherDetails, d => d.Label.Contains("体力回复") && d.Value == "×1.20" && d.Note.Contains("+20%"));
        }

        [Fact]
        public void Formatting_UsesInvariantCulture_EvenUnderCommaDecimalLocale()
        {
            var prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

                var vm = CharStatsViewModel.Build(new CharStatsInput
                {
                    Level = 35,
                    MasteryPct = 42.5f,
                    BodyArmor = 102.7f,
                    TotalDamagePct = 33.5f,
                    AtkSpeedPct = 12.5f,
                    CdrPct = 15.5f,
                    CritChancePct = 22.5f,
                    CritDamagePct = 35.5f,
                    HpRegenPct = 25.5f,
                    SpiritRegenPct = 12.5f,
                    StaminaRegenPct = 15.5f,
                    ResAllPct = 5.5f,
                    Resists = new ResistTotals { Blunt = 12.5f, Fire = 24.5f },
                    ResistCapPct = 60f,
                });

                AssertNoDecimalComma(vm.HeaderClusters);
                AssertNoDecimalComma(vm.PrimaryCards);
                AssertNoDecimalComma(vm.SecondaryCards);
                foreach (var r in vm.ResistCards)
                {
                    Assert.DoesNotContain(",", r.CurrentText);
                    Assert.DoesNotContain(",", r.CapText);
                }
                AssertNoDecimalComma(vm.DamageDetails);
                AssertNoDecimalComma(vm.DefenseDetails);
                AssertNoDecimalComma(vm.OtherDetails);

                Assert.Equal("12.5%", vm.ResistCards[0].CurrentText);
                Assert.Equal("102.7", vm.SecondaryCards[0].ValueText);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        [Fact]
        public void NonFiniteInputs_AreSanitizedWithoutThrowing()
        {
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = -3,
                MasteryPct = float.NaN,
                Hp = float.PositiveInfinity,
                HpMax = float.NegativeInfinity,
                BodyArmor = float.NaN,
                CdrPct = 999f,
                HpRegenPct = float.NaN,
                SpiritRegenPct = float.PositiveInfinity,
                StaminaRegenPct = float.NegativeInfinity,
                Resists = new ResistTotals { Blunt = float.NaN, Fire = -10f },
                ResistCapPct = float.NaN,
            });

            Assert.Equal("Lv.1 · 魂士", vm.LevelTitleLine);
            Assert.Equal("50%", vm.PrimaryCards[4].ValueText); // CDR 硬上限钳制为 50%
            Assert.Equal("0.0%", vm.ResistCards[0].CurrentText);
            Assert.Equal("0.0%", vm.ResistCards[4].CurrentText);
            Assert.Equal(8, vm.ResistCards.Length);
        }

        [Fact]
        public void EnglishLocale_ProducesNonEmptyCardsDetailsAndValidResistFormat()
        {
            L.UseEnglish = true;
            var vm = CharStatsViewModel.Build(new CharStatsInput
            {
                Level = 20,
                ResistCapPct = 60f,
                Resists = new ResistTotals { Fire = 18.5f },
            });

            Assert.Equal(5, vm.PrimaryCards.Length);
            Assert.Equal(3, vm.SecondaryCards.Length);
            Assert.Equal(8, vm.ResistCards.Length);
            Assert.Matches(ResistCurCapRegex, vm.ResistCards[4].CombinedText);
            Assert.Matches(ResistCurCapRegex, vm.SecondaryCards[1].NoteText);
            AssertAllRowsNonEmpty(vm.DamageDetails);
            AssertAllRowsNonEmpty(vm.DefenseDetails);
            AssertAllRowsNonEmpty(vm.OtherDetails);
        }

        private static void AssertAllRowsNonEmpty(IReadOnlyList<CharStatDetailItem> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.False(string.IsNullOrWhiteSpace(rows[i].Label));
                Assert.False(string.IsNullOrWhiteSpace(rows[i].Value));
            }
        }

        private static void AssertNoDecimalComma(CharHeaderClusterItem[] items)
        {
            for (int i = 0; i < items.Length; i++)
            {
                Assert.DoesNotContain(",", items[i].ValueText);
            }
        }

        private static void AssertNoDecimalComma(CharStatCardItem[] items)
        {
            for (int i = 0; i < items.Length; i++)
            {
                Assert.DoesNotContain(",", items[i].ValueText);
                if (!string.IsNullOrEmpty(items[i].NoteText))
                    Assert.DoesNotContain(",", items[i].NoteText);
            }
        }

        private static void AssertNoDecimalComma(IReadOnlyList<CharStatDetailItem> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                Assert.DoesNotContain(",", items[i].Value);
                Assert.DoesNotContain(",", items[i].Note);
            }
        }
    }
}
