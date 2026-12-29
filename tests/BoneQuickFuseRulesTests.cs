using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // Bug #2：背包魂骨防单击误融合
    // 单击放行；只有「同一魂骨 <= 0.35s 双击」或「Shift/Alt + 左键」才快捷融合；
    // 箱子等外部容器网格一律放行；Ctrl 不参与融合，保留原版 Ctrl+左键快捷存箱。
    [Collection("StaticRuntimeState")]
    public sealed class BoneQuickFuseRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public BoneQuickFuseRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static class Key
        {
            public static readonly string Head = BoneQuickFuseRules.ItemKey("head", 30000, "soul", 0, 0);
            public static readonly string HeadOtherCell = BoneQuickFuseRules.ItemKey("head", 30000, "soul", 1, 0);
            public static readonly string Arm = BoneQuickFuseRules.ItemKey("armL", 20000, "fire", 2, 1);
        }

        [Fact]
        public void Window_Is035Seconds()
        {
            Assert.Equal(0.35f, BoneQuickFuseRules.DoubleClickWindow, 3);
            Assert.Equal(0.35f, BoneDoubleClickTracker.WindowSeconds, 3);
        }

        [Fact]
        public void SingleClick_PassesThroughToVanilla()
        {
            var tracker = new BoneDoubleClickTracker();
            bool doubleClick = tracker.Register(Key.Head, 100f);
            Assert.False(doubleClick);
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, false, false, false, doubleClick));
        }

        [Fact]
        public void SameItemDoubleClickWithinWindow_FusesAndResetsTracker()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));

            // 真实游戏中首击放行后原版已设置 m_dragItem == item，第二下 ConfirmDoubleClick 命中并复位
            bool hit = tracker.ConfirmDoubleClick(Key.Head, 10.35f);
            Assert.True(hit);
            Assert.Equal(BoneFuseDecision.QuickFuse, BoneQuickFuseRules.Decide(true, true, true, true, false, hit));

            // 触发后重置：第 3 下不会被当成又一次双击
            Assert.False(tracker.HasPendingClick);
            Assert.False(tracker.Register(Key.Head, 10.60f));
            Assert.True(tracker.Register(Key.Head, 10.90f));
        }

        [Fact]
        public void ConfirmDoubleClick_WhenExpired_MissesAndResetsWithoutPrimingNextClick()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));
            // 拖着同一件魂骨超过 0.35s 再点击原格放回：不触发融合，也不把“放回动作”记为新首击
            Assert.False(tracker.ConfirmDoubleClick(Key.Head, 12.00f));
            Assert.False(tracker.HasPendingClick);
            Assert.False(tracker.Register(Key.Head, 12.10f));
        }

        [Fact]
        public void SameItemSlowerThanWindow_PassesThrough()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));
            Assert.False(tracker.Register(Key.Head, 10.36f));
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, false, false, false, false));
        }

        [Fact]
        public void DifferentItemsWithinWindow_PassThrough()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));
            Assert.False(tracker.Register(Key.Arm, 10.1f));
            Assert.Equal(BoneFuseDecision.PassThrough,
                BoneQuickFuseRules.Decide(true, true, false, false, false, false));
        }

        [Fact]
        public void SameAppearanceBonesAtDifferentGridCellsWithinWindow_DoNotTriggerQuickFuse()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.NotEqual(Key.Head, Key.HeadOtherCell);
            Assert.False(tracker.Register(Key.Head, 10f));
            // 同部位/同年限/同词缀的两颗魂骨在 0.35s 内跨格换位：因格位坐标不同，严禁误融第二颗
            Assert.False(tracker.ConfirmDoubleClick(Key.HeadOtherCell, 10.15f));
            Assert.Equal(BoneFuseDecision.PassThrough,
                BoneQuickFuseRules.Decide(true, true, true, false, false, false));
        }

        [Fact]
        public void TimeGoingBackwards_DoesNotCountAsDoubleClick()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));
            Assert.False(tracker.Register(Key.Head, 9.9f));
        }

        [Fact]
        public void ItemKey_IncludesGridCoordinatesAlongsideSlotYearAffix()
        {
            Assert.Equal(BoneQuickFuseRules.ItemKey("head", 30000, "soul", 0, 0), Key.Head);
            Assert.NotEqual(BoneQuickFuseRules.ItemKey("head", 30000, "fire", 0, 0), Key.Head);
            Assert.NotEqual(BoneQuickFuseRules.ItemKey("head", 30000, "soul", 1, 0), Key.Head);
            Assert.NotEqual(BoneQuickFuseRules.ItemKey("head", 30000, "soul", 0, 1), Key.Head);
            Assert.Equal("|0||0,0", BoneQuickFuseRules.ItemKey(null, 0, null, 0, 0));
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        [InlineData(false, false, false)]
        public void ShiftOrAlt_AlwaysTriggerFuseWhenNotDragging(bool shift, bool alt, bool expected)
        {
            Assert.Equal(expected, BoneQuickFuseRules.IsFuseModifier(shift, alt));
            Assert.Equal(expected ? BoneFuseDecision.QuickFuse : BoneFuseDecision.PassThrough,
                BoneQuickFuseRules.Decide(true, true, false, false, BoneQuickFuseRules.IsFuseModifier(shift, alt), false));
        }

        [Fact]
        public void ModifierFuse_WorksInsidePlayerBagWithoutDoubleClickWhenNotDragging()
        {
            Assert.Equal(BoneFuseDecision.QuickFuse, BoneQuickFuseRules.Decide(true, true, false, false, true, false));
        }

        [Fact]
        public void DraggingAnyItem_BlocksModifierFuseAndOtherItemDoubleClick_AllowsNormalSwapOrDrop()
        {
            // 正在拖拽其他物品时：即便按住 Shift/Alt 或刚点过，都不得劫持为快捷融合
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, true, false, true, false));
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, true, false, false, true));
            // 即便拖拽的正是同一颗魂骨，Shift/Alt 放回也应走原版逻辑，不劫持
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, true, true, true, false));
        }

        [Fact]
        public void CtrlClickWithChestOpen_PassesThroughSoVanillaQuickStackWorks()
        {
            // Ctrl 不在融合修饰键之列：箱子开着时 Ctrl+左键 仍然走原版快捷存箱
            bool ctrlOnly = BoneQuickFuseRules.IsFuseModifier(false, false);
            Assert.False(ctrlOnly);
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, true, false, false, ctrlOnly, false));
        }

        [Fact]
        public void ExternalContainerGrid_AlwaysPassesThrough()
        {
            // 箱子里的魂骨：双击 / Shift / Alt 都不拦截，保证存箱与拿取正常
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, false, false, false, false, true));
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, false, false, false, true, false));
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(true, false, false, false, true, true));
        }

        [Fact]
        public void NonBoneItem_AlwaysPassesThrough()
        {
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(false, true, false, false, true, true));
            Assert.Equal(BoneFuseDecision.PassThrough, BoneQuickFuseRules.Decide(false, false, false, false, false, false));
        }

        [Fact]
        public void Reset_ClearsPendingClick()
        {
            var tracker = new BoneDoubleClickTracker();
            Assert.False(tracker.Register(Key.Head, 10f));
            Assert.True(tracker.HasPendingClick);
            tracker.Reset();
            Assert.False(tracker.HasPendingClick);
            Assert.Equal("", tracker.LastKey);
            Assert.False(tracker.Register(Key.Head, 10.1f));
        }
    }
}
