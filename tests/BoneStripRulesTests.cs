using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // Bug #1：魂骨剥离须「先退包、后清槽」，背包满直接拦截（不删骨、不锁定、不超重）
    [Collection("StaticRuntimeState")]
    public sealed class BoneStripRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public BoneStripRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static BoneStripRequest Ready()
        {
            return new BoneStripRequest
            {
                HasSoul = true,
                ReadOnly = false,
                SlotOccupied = true,
                HasInventory = true,
                HaveEmptySlot = true,
            };
        }

        [Fact]
        public void Evaluate_ProceedsWhenSlotOccupiedAndBagHasSpace()
        {
            Assert.Equal(BoneStripOutcome.Proceed, BoneStripRules.Evaluate(Ready()));
            Assert.Equal("", BoneStripRules.Message(BoneStripOutcome.Proceed, "头骨"));
        }

        [Theory]
        [InlineData("noSoul")]
        [InlineData("readOnly")]
        [InlineData("emptySlot")]
        [InlineData("noInventory")]
        [InlineData("fullBag")]
        public void Evaluate_BlocksOnEachPrecondition(string fault)
        {
            var req = Ready();
            switch (fault)
            {
                case "noSoul": req.HasSoul = false; break;
                case "readOnly": req.ReadOnly = true; break;
                case "emptySlot": req.SlotOccupied = false; break;
                case "noInventory": req.HasInventory = false; break;
                case "fullBag": req.HaveEmptySlot = false; break;
            }

            Assert.NotEqual(BoneStripOutcome.Proceed, BoneStripRules.Evaluate(req));
        }

        [Fact]
        public void Evaluate_FullBagIsBlockedEvenWhenEveryOtherCheckPasses()
        {
            var req = Ready();
            req.HaveEmptySlot = false;

            Assert.Equal(BoneStripOutcome.BlockNoSpace, BoneStripRules.Evaluate(req));
            Assert.Equal("背包已满，无法剥离魂骨（未销毁）", BoneStripRules.Message(BoneStripOutcome.BlockNoSpace, "头骨"));

            L.UseEnglish = true;
            Assert.Equal("Bag is full: cannot strip the soul bone (kept)", BoneStripRules.Message(BoneStripOutcome.BlockNoSpace, "Skull"));
            L.UseEnglish = false;
        }

        [Fact]
        public void Message_CoversSlotReadOnlyAndInventoryFaults()
        {
            Assert.Equal("左臂骨槽位没有魂骨", BoneStripRules.Message(BoneStripOutcome.BlockNoSlot, "左臂骨"));
            Assert.Equal("只读保护模式：当前存档版本过高，无法剥离魂骨，请先升级 Mod", BoneStripRules.Message(BoneStripOutcome.BlockReadOnly, "头骨"));
            Assert.Equal("不在世界中或背包不可用，无法剥离魂骨", BoneStripRules.Message(BoneStripOutcome.BlockNoInventory, "头骨"));
            Assert.Equal("武魂数据未就绪，无法剥离魂骨", BoneStripRules.Message(BoneStripOutcome.BlockNoSoul, "头骨"));
        }

        [Fact]
        public void Transaction_ClearsSlotOnlyAfterItemLandedInBag()
        {
            var tx = new BoneStripTransaction();
            Assert.True(tx.Begin("head", 30000, "fire"));
            Assert.False(tx.CanRemoveEquipped);
            Assert.False(tx.ShouldApplyPenalty);

            Assert.True(tx.MarkItemReady());
            Assert.False(tx.CanRemoveEquipped);
            Assert.False(tx.ItemReturnedToBag);

            Assert.True(tx.MarkStored());
            Assert.True(tx.CanRemoveEquipped);
            Assert.True(tx.ItemReturnedToBag);
            Assert.False(tx.ShouldApplyPenalty);

            Assert.True(tx.MarkEquippedRemoved());
            Assert.Equal(BoneStripStage.Committed, tx.Stage);
            Assert.True(tx.ShouldApplyPenalty);
            Assert.True(tx.ItemReturnedToBag);
            Assert.Equal("head", tx.Slot);
            Assert.Equal(30000, tx.Year);
        }

        [Fact]
        public void Transaction_AddItemFailureRollsBackAndKeepsBoneEquipped()
        {
            var tx = new BoneStripTransaction();
            tx.Begin("torso", 12000, "iron");
            tx.MarkItemReady();

            // AddItem 返回 false：不 MarkStored，直接回滚
            tx.Abort();

            Assert.Equal(BoneStripStage.Aborted, tx.Stage);
            Assert.False(tx.CanRemoveEquipped);
            Assert.False(tx.ShouldApplyPenalty);
            Assert.False(tx.ItemReturnedToBag);
            Assert.Equal("剥离中断：退回背包失败，魂骨仍保留在槽位（未销毁）", BoneStripRules.AbortMessage());
        }

        [Fact]
        public void Transaction_FullBagBlockLeavesStageUntouched()
        {
            var req = Ready();
            req.HaveEmptySlot = false;
            Assert.Equal(BoneStripOutcome.BlockNoSpace, BoneStripRules.Evaluate(req));

            // 前置拦截时事务根本不会开启：状态不变、无锁、无超重
            var tx = new BoneStripTransaction();
            Assert.Equal(BoneStripStage.None, tx.Stage);
            Assert.False(tx.CanRemoveEquipped);
            Assert.False(tx.ShouldApplyPenalty);
        }

        [Fact]
        public void Transaction_RejectsIllegalStageJumps()
        {
            var tx = new BoneStripTransaction();
            Assert.False(tx.MarkItemReady());
            Assert.False(tx.MarkStored());
            Assert.False(tx.MarkEquippedRemoved());

            tx.Begin("legL", 8000, "");
            Assert.False(tx.MarkStored());
            Assert.False(tx.MarkEquippedRemoved());
            Assert.False(tx.Begin("legR", 9000, ""));   // 事务进行中不允许重入
        }

        [Fact]
        public void Transaction_CanRestartAfterAbort()
        {
            var tx = new BoneStripTransaction();
            tx.Begin("head", 10000, "");
            tx.Abort();
            Assert.True(tx.Begin("head", 10000, ""));
            Assert.True(tx.MarkItemReady());
            Assert.True(tx.MarkStored());
            Assert.True(tx.MarkEquippedRemoved());
            Assert.True(tx.ShouldApplyPenalty);
        }

        [Fact]
        public void SuccessMessage_MentionsYearAndBagReturn()
        {
            Assert.Equal("已剥离头骨（30000 年），魂骨已退回背包", BoneStripRules.SuccessMessage("头骨", 30000));
        }

        [Fact]
        public void SourceLine_ReturnsEmptyForBlankSourceToAvoidBareLabel()
        {
            Assert.Equal("", BoneItemText.SourceLine(null));
            Assert.Equal("", BoneItemText.SourceLine(""));
            Assert.Equal("", BoneItemText.SourceLine("   "));
            Assert.Equal("来源：鬼魅", BoneItemText.SourceLine("鬼魅"));

            L.UseEnglish = true;
            Assert.Equal("Source: Wraith", BoneItemText.SourceLine(" Wraith "));
            L.UseEnglish = false;
        }
    }
}
