using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    [Collection("StaticRuntimeState")]
    public sealed class SoulBoneRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public SoulBoneRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void SlotsAndSlotWeights_MatchSixPartDesign()
        {
            Assert.Equal(new[] { "head", "torso", "armL", "armR", "legL", "legR" }, SoulBoneRules.Slots);

            // Head favors HP; Arms favor DMG
            Assert.Equal(6f, SoulBoneRules.SlotHp("head"));
            Assert.Equal(1f, SoulBoneRules.SlotDmg("head"));
            Assert.Equal(2f, SoulBoneRules.SlotHp("armL"));
            Assert.Equal(5f, SoulBoneRules.SlotDmg("armL"));
            Assert.Equal(4f, SoulBoneRules.SlotHp("torso"));
            Assert.Equal(3f, SoulBoneRules.SlotHp("legR"));

            L.UseEnglish = false;
            Assert.Equal("头骨", SoulBoneRules.SlotName("head"));
            L.UseEnglish = true;
            Assert.Equal("Skull", SoulBoneRules.SlotName("head"));
            Assert.Equal("customSlot", SoulBoneRules.SlotName("customSlot"));
        }

        [Fact]
        public void BoneEntryBonuses_ScaleBySlotAndYearWithCaps()
        {
            var head = new BoneEntry { Slot = "head", Year = 30000, Affix = "iron" };
            Assert.Equal(13.5f, head.CalcHpPct(), 3);
            Assert.Equal(6.1f, head.CalcDmgPct(), 3);

            // Year caps at +20% HP and +16% DMG
            var arm = new BoneEntry { Slot = "armL", Year = 100000 };
            Assert.Equal(22.0f, arm.CalcHpPct(), 3);
            Assert.Equal(21.0f, arm.CalcDmgPct(), 3);
        }

        [Fact]
        public void ParseSaveGetAndTotals_RoundtripValidBonesAndFilterInvalidEntries()
        {
            var source = new List<BoneEntry>
            {
                new BoneEntry { Slot = "head", Year = 30000, Affix = "soul" },
                new BoneEntry { Slot = "armL", Year = 100000, Affix = "fire" },
            };

            string csv = SoulBoneRules.Save(source);
            Assert.Equal("head:30000:soul;armL:100000:fire", csv);

            var parsed = SoulBoneRules.Parse(csv + ";badentry;legL:0:wind;legR:-5:iron");
            Assert.Equal(2, parsed.Count);
            Assert.Equal("soul", SoulBoneRules.Get(parsed, "head").Affix);
            Assert.Null(SoulBoneRules.Get(parsed, "torso"));

            Assert.Equal(35.5f, SoulBoneRules.TotalHp(parsed), 2);
            Assert.Equal(27.1f, SoulBoneRules.TotalDmg(parsed), 2);
        }

        [Fact]
        public void TotalHpAndDmg_AcceptExplicitConfigParameters()
        {
            var list = new List<BoneEntry>
            {
                new BoneEntry { Slot = "head", Year = 20000 }, // slotHp 6 * (8/4) + min(20, 20000*0.0005)=12+10=22
            };

            Assert.Equal(22f, SoulBoneRules.TotalHp(list, 8f, 0.0005f), 2);
            Assert.Equal(12f, SoulBoneRules.TotalDmg(list, 6f, 0.0005f), 2); // 1*(6/3)+10=12
        }
    }
}
