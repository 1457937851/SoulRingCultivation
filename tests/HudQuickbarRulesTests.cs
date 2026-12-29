using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-11 HUD 六格半透明快捷栏纯规则：槽位归属 / 组内下标 / 显隐 / 数量文本 / 快捷键文案
    public sealed class HudQuickbarRulesTests
    {
        [Fact]
        public void SlotValidity_SixSlotsInclusive()
        {
            Assert.True(HudQuickbarRules.IsValidSlot(0));
            Assert.True(HudQuickbarRules.IsValidSlot(5));
            Assert.False(HudQuickbarRules.IsValidSlot(-1));
            Assert.False(HudQuickbarRules.IsValidSlot(6));
        }

        [Fact]
        public void SlotGroups_FoodZeroToTwo_ArrowThreeToFive()
        {
            Assert.True(HudQuickbarRules.IsFoodSlot(0));
            Assert.True(HudQuickbarRules.IsFoodSlot(2));
            Assert.False(HudQuickbarRules.IsFoodSlot(3));
            Assert.False(HudQuickbarRules.IsFoodSlot(5));

            Assert.True(HudQuickbarRules.IsArrowSlot(3));
            Assert.True(HudQuickbarRules.IsArrowSlot(5));
            Assert.False(HudQuickbarRules.IsArrowSlot(0));
            Assert.False(HudQuickbarRules.IsArrowSlot(2));
        }

        [Fact]
        public void GroupIndex_FoodIsSlot_ArrowIsOffset()
        {
            Assert.Equal(0, HudQuickbarRules.GroupIndex(0));
            Assert.Equal(2, HudQuickbarRules.GroupIndex(2));
            Assert.Equal(0, HudQuickbarRules.GroupIndex(3));
            Assert.Equal(2, HudQuickbarRules.GroupIndex(5));
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(-3, false)]
        [InlineData(1, true)]
        [InlineData(100, true)]
        public void IsVisible_StackPositiveOnly(int stack, bool expected)
        {
            Assert.Equal(expected, HudQuickbarRules.IsVisible(stack));
        }

        [Theory]
        [InlineData(0, "")]
        [InlineData(1, "1")]
        [InlineData(57, "57")]
        public void FormatCount_EmptyWhenZero(int stack, string expected)
        {
            Assert.Equal(expected, HudQuickbarRules.FormatCount(stack));
        }

        [Theory]
        [InlineData(null, "-")]
        [InlineData("", "-")]
        [InlineData("F1", "F1")]
        [InlineData("LeftShift+E", "LeftShift+E")]
        public void FormatKeyLabel_FallbackDash(string bound, string expected)
        {
            Assert.Equal(expected, HudQuickbarRules.FormatKeyLabel(bound));
        }

        [Fact]
        public void ComputeCell_BindsPositionVisibilityKeyAndCount()
        {
            // 槽 1 空（stack 0，occupied false）、槽 4 满（stack 42，occupied true）；其余全满验紧凑前后一致
            var occupied = new[] { true, false, true, true, true, true };

            var empty = HudQuickbarRules.ComputeCell(occupied, 1, 0, "F2");
            Assert.False(empty.Visible);
            Assert.Equal(38f, empty.X); // 空槽回原语义列 X（宿主隐藏不摆位）
            Assert.Equal(38f, empty.Y);
            Assert.Equal("F2", empty.KeyLabel);
            Assert.Equal("", empty.CountText);

            var filled = HudQuickbarRules.ComputeCell(occupied, 4, 42, "F5");
            Assert.True(filled.Visible);
            Assert.Equal(38f, filled.X);
            Assert.Equal(0f, filled.Y);
            Assert.Equal("F5", filled.KeyLabel);
            Assert.Equal("42", filled.CountText);
        }

        [Fact]
        public void ComputeCell_UnboundKeyFallsBackToDash()
        {
            var occupied = new[] { false, false, false, true, false, false };
            var v = HudQuickbarRules.ComputeCell(occupied, 3, 3, "");
            Assert.True(v.Visible);
            Assert.Equal(0f, v.X); // 箭矢行仅槽 3 有物 → 视觉列 0
            Assert.Equal(0f, v.Y);
            Assert.Equal("-", v.KeyLabel);
            Assert.Equal("3", v.CountText);
        }

        [Fact]
        public void Layout_TwoRowsThreeColumns_110x72()
        {
            Assert.Equal(110f, HudQuickbarRules.BarWidth);
            Assert.Equal(72f, HudQuickbarRules.BarHeight);
            Assert.Equal(3, HudQuickbarRules.CellColumns);
            Assert.Equal(2, HudQuickbarRules.CellRows);
        }

        [Fact]
        public void Anchor_FixedPosition_Left500_Bottom130()
        {
            // M6-16 尘拍板：血条吸附自上线起静默空转，兜底位 (500,130) 观感完美 → 定为正式固定锚点（CanvasScaler 参考系）
            Assert.Equal(500f, HudQuickbarRules.AnchorLeftX);
            Assert.Equal(130f, HudQuickbarRules.AnchorBottomY);
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(2, 0, 2)]
        [InlineData(3, 1, 0)]
        [InlineData(5, 1, 2)]
        public void RowColumn_FoodTopArrowBottom(int slot, int row, int col)
        {
            Assert.Equal(row, HudQuickbarRules.RowOf(slot));
            Assert.Equal(col, HudQuickbarRules.ColumnOf(slot));
        }

        [Theory]
        [InlineData(0, 0f, 38f)]
        [InlineData(1, 38f, 38f)]
        [InlineData(2, 76f, 38f)]
        [InlineData(3, 0f, 0f)]
        [InlineData(4, 38f, 0f)]
        [InlineData(5, 76f, 0f)]
        public void CellPosition_TwoRowsThreeColumns(int slot, float x, float y)
        {
            Assert.Equal(x, HudQuickbarRules.CellX(slot));
            Assert.Equal(y, HudQuickbarRules.CellY(slot));
        }

        // ---------- M6-15 行内紧凑：同 row 有物格从左往右排、空槽不占位；视觉位移动、语义槽位不变 ----------

        [Fact]
        public void CompactColumn_EmptyOrInvalidSlot_ReturnsNegative()
        {
            var occupied = new[] { true, false, true, true, false, true };
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, 1)); // 空槽
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, 4)); // 空槽
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, -1)); // 非法
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, 6)); // 非法
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(null, 0)); // null
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(new bool[5], 0)); // 长度不足
        }

        [Fact]
        public void CompactColumn_FoodOnlyFirstAndThird_VisualZeroOne()
        {
            var occupied = new[] { true, false, true, false, false, false };
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 0));
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, 1)); // 空
            Assert.Equal(1, HudQuickbarRules.CompactColumn(occupied, 2)); // 第 3 格显示在第 2 位
        }

        [Fact]
        public void CompactColumn_ArrowOnlyFirstAndThird_VisualZeroOne()
        {
            var occupied = new[] { false, false, false, true, false, true };
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 3));
            Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, 4));
            Assert.Equal(1, HudQuickbarRules.CompactColumn(occupied, 5));
        }

        [Fact]
        public void CompactColumn_Full_ZeroOneTwoPerRow()
        {
            var occupied = new[] { true, true, true, true, true, true };
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 0));
            Assert.Equal(1, HudQuickbarRules.CompactColumn(occupied, 1));
            Assert.Equal(2, HudQuickbarRules.CompactColumn(occupied, 2));
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 3));
            Assert.Equal(1, HudQuickbarRules.CompactColumn(occupied, 4));
            Assert.Equal(2, HudQuickbarRules.CompactColumn(occupied, 5));
        }

        [Fact]
        public void CompactColumn_AllEmpty_AllNegative()
        {
            var occupied = new bool[6];
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(-1, HudQuickbarRules.CompactColumn(occupied, i));
            }
        }

        [Fact]
        public void CompactColumn_SingleMiddleCell_VisualZero()
        {
            var occupied = new[] { false, false, true, false, false, false };
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 2)); // 行内唯一有物格 → 视觉列 0
        }

        [Fact]
        public void CompactColumn_FoodArrowIndependent()
        {
            // 食物行 1/3 有物、箭矢行仅第 2 格有物：两行各自紧凑互不影响
            var occupied = new[] { true, false, true, false, true, false };
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 0));
            Assert.Equal(1, HudQuickbarRules.CompactColumn(occupied, 2));
            Assert.Equal(0, HudQuickbarRules.CompactColumn(occupied, 4)); // 箭矢行仅槽 4 → 视觉列 0
        }

        [Fact]
        public void CompactCellX_FoodOneThree_Adjacent()
        {
            var occupied = new[] { true, false, true, false, false, false };
            Assert.Equal(0f, HudQuickbarRules.CompactCellX(occupied, 0));
            Assert.Equal(38f, HudQuickbarRules.CompactCellX(occupied, 2)); // 与槽 0 相邻（视觉列 1）
        }

        [Fact]
        public void ComputeCell_SemanticSlotUnchanged_KeyCountFollowOriginalSlot()
        {
            // 食物行仅槽 0 与槽 2 有物：槽 2 视觉列 1（X=38），但 KeyLabel/CountText 仍按槽 2 数据
            var occupied = new[] { true, false, true, false, false, false };
            var v = HudQuickbarRules.ComputeCell(occupied, 2, 9, "Ctrl+3");
            Assert.True(v.Visible);
            Assert.Equal(38f, v.X); // 视觉第 2 位
            Assert.Equal(38f, v.Y);
            Assert.Equal("Ctrl+3", v.KeyLabel); // 语义仍是第 3 格绑定键
            Assert.Equal("9", v.CountText);
        }

        [Theory]
        [InlineData(null, 9)]
        [InlineData("", 9)]
        [InlineData("F1", 9)]
        [InlineData("Alt+1", 9)]
        [InlineData("Ctrl+1", 8)]
        [InlineData("Shift+1", 7)]
        [InlineData("Ctrl+Shift+1", 6)]
        public void KeyFontSize_ShrinksForLongLabels(string label, int fontSize)
        {
            Assert.Equal(fontSize, HudQuickbarRules.KeyFontSize(label));
        }

        [Theory]
        [InlineData("LeftControl", "Ctrl")]
        [InlineData("RightControl", "Ctrl")]
        [InlineData("LeftShift", "Shift")]
        [InlineData("RightShift", "Shift")]
        [InlineData("LeftAlt", "Alt")]
        [InlineData("RightAlt", "Alt")]
        public void FormatModifierCompact_NoLeftRightDistinction(string keyName, string expected)
        {
            Assert.Equal(expected, ShortcutFormatter.FormatModifierCompact(keyName));
        }

        [Fact]
        public void FormatCompact_CtrlPlusDigit_ShortLabel()
        {
            Assert.Equal("Ctrl+1", ShortcutFormatter.FormatCompact("Alpha1", new[] { "LeftControl" }));
            Assert.Equal("Ctrl+6", ShortcutFormatter.FormatCompact("Alpha6", new[] { "RightControl" }));
            Assert.Equal("Shift+1", ShortcutFormatter.FormatCompact("Alpha1", new[] { "LeftShift" }));
            Assert.Equal("Alt+1", ShortcutFormatter.FormatCompact("Alpha1", new[] { "RightAlt" }));
        }

        [Fact]
        public void FormatCompact_MultipleModifiers_KeepOrderCompact()
        {
            Assert.Equal("Ctrl+Shift+1", ShortcutFormatter.FormatCompact("Alpha1", new[] { "LeftControl", "LeftShift" }));
        }
    }
}
