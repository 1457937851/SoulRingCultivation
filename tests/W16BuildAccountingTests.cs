using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // W16 天工锤建造实耗记账：只减普通木石、每项至少扣 1（禁止零材白嫖）、实耗写进 ZDO 供拆毁等量返还
    public sealed class W16BuildAccountingTests
    {
        [Theory]
        [InlineData("Wood")]
        [InlineData("FineWood")]
        [InlineData("RoundLog")]
        [InlineData("CoreWood")]
        [InlineData("ElderBark")]
        [InlineData("YggdrasilWood")]
        [InlineData("Ashwood")]
        [InlineData("Stone")]
        [InlineData("Flint")]
        [InlineData("BlackMarble")]
        [InlineData("Grausten")]
        public void PlainWoodAndStone_AreDiscountable(string prefab)
        {
            Assert.True(W16BuildAccounting.IsWoodOrStoneMaterial(prefab));
        }

        [Theory]
        [InlineData("Bronze")]
        [InlineData("Iron")]
        [InlineData("Copper")]
        [InlineData("Tin")]
        [InlineData("Silver")]
        [InlineData("BlackMetal")]
        [InlineData("Flametal")]
        [InlineData("SurtlingCore")]
        [InlineData("Crystal")]
        [InlineData("Obsidian")]
        [InlineData("Amber")]
        [InlineData("BoneFragments")]
        [InlineData("")]
        [InlineData(null)]
        public void MetalOreCoreAndGem_AreNeverDiscounted(string prefab)
        {
            Assert.False(W16BuildAccounting.IsWoodOrStoneMaterial(prefab));
        }

        [Fact]
        public void WoodAndStoneNames_AreCaseInsensitive()
        {
            Assert.True(W16BuildAccounting.IsWoodOrStoneMaterial("wood"));
            Assert.True(W16BuildAccounting.IsWoodOrStoneMaterial("STONE"));
        }

        [Fact]
        public void Discount_HalvesWoodCost_RoundedDown()
        {
            // 10 × 0.5 = 5；7 × 0.5 = 3.5 → 向下取整 3
            Assert.Equal(5, W16BuildAccounting.ComputeActualCost("Wood", 10, true, 0.5f));
            Assert.Equal(3, W16BuildAccounting.ComputeActualCost("Wood", 7, true, 0.5f));
        }

        [Fact]
        public void Discount_NeverGoesToZero()
        {
            // 1 块材料减半后必须是 1（至少扣 1），否则就是零材白嫖
            Assert.Equal(1, W16BuildAccounting.ComputeActualCost("Wood", 1, true, 0.5f));
            Assert.Equal(1, W16BuildAccounting.ComputeActualCost("Stone", 2, true, 0.1f));
        }

        [Fact]
        public void MetalCost_IsUntouched_EvenDuringDiscount()
        {
            Assert.Equal(4, W16BuildAccounting.ComputeActualCost("Iron", 4, true, 0.5f));
            Assert.Equal(8, W16BuildAccounting.ComputeActualCost("Bronze", 8, true, 0.1f));
        }

        [Fact]
        public void DiscountInactive_ReturnsOriginalAmount()
        {
            Assert.Equal(10, W16BuildAccounting.ComputeActualCost("Wood", 10, false, 0.5f));
            Assert.Equal(3, W16BuildAccounting.ComputeActualCost("Stone", 3, false, 0.1f));
        }

        [Fact]
        public void ZeroOrNegativeAmount_StaysZero()
        {
            Assert.Equal(0, W16BuildAccounting.ComputeActualCost("Wood", 0, true, 0.5f));
            Assert.Equal(0, W16BuildAccounting.ComputeActualCost("Wood", -5, true, 0.5f));
        }

        [Fact]
        public void Scale_IsClampedToTenthThroughFull()
        {
            // scale 上限 1.0（不允许省材反而加价）；下限 0.1（防止调表写出近乎免材）
            Assert.Equal(10, W16BuildAccounting.ComputeActualCost("Wood", 10, true, 3f));
            Assert.Equal(1, W16BuildAccounting.ComputeActualCost("Wood", 10, true, 0f));
            Assert.Equal(1, W16BuildAccounting.ComputeActualCost("Wood", 10, true, -1f));
        }

        [Fact]
        public void Serialize_WritesSortedPrefabColonAmountPairs()
        {
            var spent = new Dictionary<string, int> { { "Stone", 2 }, { "Wood", 1 } };

            Assert.Equal("Stone:2;Wood:1", W16BuildAccounting.SerializeSpentResources(spent));
        }

        [Fact]
        public void Serialize_SkipsZeroAndNegativeEntries()
        {
            var spent = new Dictionary<string, int> { { "Wood", 1 }, { "Stone", 0 }, { "Iron", -3 } };

            Assert.Equal("Wood:1", W16BuildAccounting.SerializeSpentResources(spent));
        }

        [Fact]
        public void Serialize_EmptyOrNull_IsEmptyString()
        {
            Assert.Equal("", W16BuildAccounting.SerializeSpentResources(null));
            Assert.Equal("", W16BuildAccounting.SerializeSpentResources(new Dictionary<string, int>()));
        }

        [Fact]
        public void Parse_RoundTripsSerializeOutput()
        {
            var spent = new Dictionary<string, int> { { "Wood", 5 }, { "Stone", 3 }, { "Iron", 4 } };
            string raw = W16BuildAccounting.SerializeSpentResources(spent);

            var parsed = W16BuildAccounting.ParseSpentResources(raw);

            Assert.Equal(3, parsed.Count);
            Assert.Equal(5, parsed["Wood"]);
            Assert.Equal(3, parsed["Stone"]);
            Assert.Equal(4, parsed["Iron"]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(";")]
        [InlineData(";;")]
        public void Parse_MalformedOrEmptyInput_ReturnsEmptyDictionary(string raw)
        {
            Assert.Empty(W16BuildAccounting.ParseSpentResources(raw));
        }

        [Fact]
        public void Parse_SkipsMalformedSegments_ButKeepsValidOnes()
        {
            var parsed = W16BuildAccounting.ParseSpentResources("Wood:3;garbage;Stone:x;Iron:2;:5;Copper:0");

            Assert.Equal(2, parsed.Count);
            Assert.Equal(3, parsed["Wood"]);
            Assert.Equal(2, parsed["Iron"]);
        }

        [Fact]
        public void Parse_IsCultureInvariant()
        {
            // 德语/法语区域下 int.Parse 的默认行为差异不能影响 ZDO 解码
            var parsed = W16BuildAccounting.ParseSpentResources("Wood:12");

            Assert.Equal(12, parsed["Wood"]);
        }

        [Fact]
        public void DemolishReturns_ExactlyWhatWasSpent_NotTheFullRecipe()
        {
            // 省材建造：配方 10 木 + 4 铁，实扣 5 木 + 4 铁（铁不打折）
            var printed = new Dictionary<string, int> { { "Wood", 10 }, { "Stone", 0 }, { "Iron", 4 } };
            var spent = new Dictionary<string, int>();
            foreach (var kv in printed)
            {
                int actual = W16BuildAccounting.ComputeActualCost(kv.Key, kv.Value, true, 0.5f);
                if (actual > 0) spent[kv.Key] = actual;
            }

            string zdo = W16BuildAccounting.SerializeSpentResources(spent);
            var refund = W16BuildAccounting.ParseSpentResources(zdo);

            Assert.Equal("Iron:4;Wood:5", zdo);
            Assert.Equal(5, refund["Wood"]);
            Assert.Equal(4, refund["Iron"]);
            Assert.False(refund.ContainsKey("Stone"));
            // 返还永远不可能超过实际扣除（拆造循环不产生净收益）
            Assert.True(refund["Wood"] < printed["Wood"]);
        }

        [Fact]
        public void CrossReentryRefund_IsStableAcrossSerializeParseCycles()
        {
            // 跨重进防刷：ZDO 字符串反复往返必须字节级一致，且返还数量恒定
            var spent = new Dictionary<string, int> { { "Wood", 5 }, { "Stone", 5 } };

            string first = W16BuildAccounting.SerializeSpentResources(spent);
            string second = W16BuildAccounting.SerializeSpentResources(W16BuildAccounting.ParseSpentResources(first));
            string third = W16BuildAccounting.SerializeSpentResources(W16BuildAccounting.ParseSpentResources(second));

            Assert.Equal("Stone:5;Wood:5", first);
            Assert.Equal(first, second);
            Assert.Equal(first, third);
        }

        [Fact]
        public void ZdoKey_IsTheAgreedContract()
        {
            Assert.Equal("dd_spent_res", W16BuildAccounting.SpentResourcesKey);
        }

        [Fact]
        public void ComputeRecoverableSpent_NonW16OrInactive_NeverRecords()
        {
            var reqs = new[]
            {
                new BuildRequirementSnapshot("Wood", 10, recover: true),
                new BuildRequirementSnapshot("Stone", 4, recover: true),
            };

            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(reqs, discountActive: false, woodStoneScale: 0.5f, out shouldRecord);

            Assert.False(shouldRecord);
            Assert.Empty(spent);
        }

        [Fact]
        public void ComputeRecoverableSpent_NoActualDiscount_NeverRecords()
        {
            // 仅耗铁或每项均为 1 块木头（未发生省材减免）时，不写 dd_spent_res，交由原版拆毁返还
            var reqs = new[]
            {
                new BuildRequirementSnapshot("Wood", 1, recover: true),
                new BuildRequirementSnapshot("Iron", 4, recover: true),
            };

            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(reqs, discountActive: true, woodStoneScale: 0.5f, out shouldRecord);

            Assert.False(shouldRecord);
            Assert.Empty(spent);
        }

        [Fact]
        public void ComputeRecoverableSpent_ExcludesNonRecoverableMaterials()
        {
            var reqs = new[]
            {
                new BuildRequirementSnapshot("Wood", 10, recover: true),
                new BuildRequirementSnapshot("Resin", 4, recover: false),
                new BuildRequirementSnapshot("Stone", 6, recover: false),
                new BuildRequirementSnapshot("Iron", 2, recover: true),
            };

            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(reqs, discountActive: true, woodStoneScale: 0.5f, out shouldRecord);

            Assert.True(shouldRecord);
            Assert.Equal(5, spent["Wood"]);
            Assert.Equal(2, spent["Iron"]);
            Assert.False(spent.ContainsKey("Resin"));
            Assert.False(spent.ContainsKey("Stone"));
        }

        [Fact]
        public void ComputeRecoverableSpent_AllNonRecoverable_DoesNotRecord()
        {
            var reqs = new[]
            {
                new BuildRequirementSnapshot("Wood", 10, recover: false),
            };

            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(reqs, discountActive: true, woodStoneScale: 0.5f, out shouldRecord);

            Assert.False(shouldRecord);
            Assert.Empty(spent);
        }

        [Fact]
        public void ComputeRecoverableSpent_AggregatesDuplicateMaterialRowsAfterDiscount()
        {
            var reqs = new[]
            {
                new BuildRequirementSnapshot("Wood", 3, recover: true),   // Floor(1.5)=1
                new BuildRequirementSnapshot("wood", 4, recover: true),   // Floor(2.0)=2 -> total Wood=3
                new BuildRequirementSnapshot("", 5, recover: true),       // skipped
                new BuildRequirementSnapshot("Stone", 5, recover: true),  // Floor(2.5)=2
            };

            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(reqs, discountActive: true, woodStoneScale: 0.5f, out shouldRecord);

            Assert.True(shouldRecord);
            Assert.Equal(2, spent.Count);
            Assert.Equal(3, spent["Wood"]);
            Assert.Equal(2, spent["Stone"]);
        }

        // ---- S1：省材判据认任意源键的 build_cost_scale_pct（队友光环 RPC 透传的源键同样生效） ----

        [Fact]
        public void ResolveBuildDiscount_RecognizesAllyAuraSourceKey()
        {
            // 队友端收到 W16_A09 光环后，账本源键是透传的 skill:W16_A09:build_cost_scale_pct，
            // 不再要求源键 == skill:W16:build（W16 本人主动技专属源键）。
            var entries = new List<StatusHudEntry>
            {
                new StatusHudEntry { SourceKey = "skill:W16_A09:build_cost_scale_pct", Stat = StatusStat.BuildCostScalePct, Value = 50f, RemainingSeconds = 12f }
            };

            float pct, remaining;
            Assert.True(W16BuildAccounting.ResolveBuildDiscount(entries, out pct, out remaining));
            Assert.Equal(50f, pct, 3);
            Assert.Equal(12f, remaining, 3);
        }

        [Fact]
        public void ResolveBuildDiscount_TakesMaxValue_NotSum()
        {
            // 同屏两条 BuildCostScalePct（A03 apply_buff + 主动技兜底）时取最大值，绝不能求和叠加成 90%。
            var entries = new List<StatusHudEntry>
            {
                new StatusHudEntry { SourceKey = "skill:W16_A03:build_cost_scale_pct", Stat = StatusStat.BuildCostScalePct, Value = 50f, RemainingSeconds = 20f },
                new StatusHudEntry { SourceKey = "skill:W16:build", Stat = StatusStat.BuildCostScalePct, Value = 50f, RemainingSeconds = 20f },
            };

            float pct, remaining;
            Assert.True(W16BuildAccounting.ResolveBuildDiscount(entries, out pct, out remaining));
            Assert.Equal(50f, pct, 3);
        }

        [Fact]
        public void ResolveBuildDiscount_IgnoresNonBuildCostStats()
        {
            var entries = new List<StatusHudEntry>
            {
                new StatusHudEntry { SourceKey = "skill:W15_A06:carry_weight", Stat = StatusStat.CarryWeight, Value = 150f, RemainingSeconds = 30f },
                new StatusHudEntry { SourceKey = "skill:W16_A09:build_cost_scale_pct", Stat = StatusStat.BuildCostScalePct, Value = 50f, RemainingSeconds = 15f },
            };

            float pct, remaining;
            Assert.True(W16BuildAccounting.ResolveBuildDiscount(entries, out pct, out remaining));
            Assert.Equal(50f, pct, 3);
            Assert.Equal(15f, remaining, 3);
        }

        [Fact]
        public void ResolveBuildDiscount_EmptyOrNullOrZeroValue_ReturnsFalse()
        {
            float pct, remaining;
            Assert.False(W16BuildAccounting.ResolveBuildDiscount(null, out pct, out remaining));
            Assert.False(W16BuildAccounting.ResolveBuildDiscount(new List<StatusHudEntry>(), out pct, out remaining));

            var zeroEntry = new List<StatusHudEntry>
            {
                new StatusHudEntry { SourceKey = "skill:W16:build", Stat = StatusStat.BuildCostScalePct, Value = 0f, RemainingSeconds = 5f }
            };
            Assert.False(W16BuildAccounting.ResolveBuildDiscount(zeroEntry, out pct, out remaining));
        }
    }
}
