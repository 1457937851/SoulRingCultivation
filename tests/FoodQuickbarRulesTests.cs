using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-04 食物快捷栏纯规则：槽数 / 食物判定 / Alt+左键拦截决策 / 主键重复告警
    public sealed class FoodQuickbarRulesTests
    {
        [Fact]
        public void SlotConstants_SixTotal_ThreeFood_ThreeArrowReserved()
        {
            Assert.Equal(3, FoodQuickbarRules.FoodSlotCount);
            Assert.Equal(3, FoodQuickbarRules.ArrowSlotCount);
            Assert.Equal(6, FoodQuickbarRules.TotalSlotCount);
            Assert.Equal(3, FoodQuickbarRules.ArrowSlotStart);
        }

        [Fact]
        public void IsFoodSlot_TrueOnlyForZeroToTwo()
        {
            Assert.True(FoodQuickbarRules.IsFoodSlot(0));
            Assert.True(FoodQuickbarRules.IsFoodSlot(1));
            Assert.True(FoodQuickbarRules.IsFoodSlot(2));
            Assert.False(FoodQuickbarRules.IsFoodSlot(3));
            Assert.False(FoodQuickbarRules.IsFoodSlot(5));
            Assert.False(FoodQuickbarRules.IsFoodSlot(-1));
        }

        [Fact]
        public void IsQuickbarFood_MealOrConsumable()
        {
            // 原版正餐：m_food > 0
            Assert.True(FoodQuickbarRules.IsQuickbarFood(10f, false));
            // 蜜酒/特饮：m_food == 0 但 m_consumeStatusEffect 非空
            Assert.True(FoodQuickbarRules.IsQuickbarFood(0f, true));
            // 正餐 + 消耗效果兼有
            Assert.True(FoodQuickbarRules.IsQuickbarFood(10f, true));
            // 非食物（材料/武器/护甲）
            Assert.False(FoodQuickbarRules.IsQuickbarFood(0f, false));
        }

        [Theory]
        // 食物格（0..2）只收可食用/可饮用：itemType=Consumable(2) + isFood=true → 放行
        [InlineData(0, 2, true, true)]
        [InlineData(1, 2, true, true)]
        [InlineData(2, 2, true, true)]
        // 食物格拒收箭（双保险）：Ammo(9)/AmmoNonEquipable(23) 即使 isFood=true 也拒
        [InlineData(0, 9, false, false)]
        [InlineData(0, 9, true, false)]
        [InlineData(2, 23, true, false)]
        // 食物格拒收非食物：Consumable(2) 但 isFood=false → 拒
        [InlineData(1, 2, false, false)]
        // 箭矢格（3..5）只收 Ammo/AmmoNonEquipable
        [InlineData(3, 9, false, true)]
        [InlineData(4, 23, false, true)]
        [InlineData(5, 9, true, true)]
        // 箭矢格拒收食物（混装）：Consumable(2) 且 isFood=true → 拒
        [InlineData(3, 2, true, false)]
        [InlineData(4, 2, true, false)]
        [InlineData(5, 2, true, false)]
        // 箭矢格拒收非法 itemType：Bow(4)/None(0)
        [InlineData(3, 4, false, false)]
        [InlineData(5, 0, false, false)]
        // 非法槽：越界
        [InlineData(-1, 2, true, false)]
        [InlineData(6, 9, false, false)]
        public void CanPlaceInSlot_EnforcesCategoryGate(int slot, int itemType, bool isFood, bool expected)
        {
            Assert.Equal(expected, FoodQuickbarRules.CanPlaceInSlot(slot, itemType, isFood));
        }

        [Theory]
        [InlineData(true, true, false, true, FoodQuickbarDecision.MoveToQuickbar)]
        [InlineData(true, true, false, false, FoodQuickbarDecision.PassThrough)]
        [InlineData(true, false, false, true, FoodQuickbarDecision.PassThrough)]
        [InlineData(true, true, true, true, FoodQuickbarDecision.PassThrough)]
        [InlineData(false, true, false, true, FoodQuickbarDecision.PassThrough)]
        public void DecideMove_OnlyInterceptsFoodInOwnInventoryWithAltAndNoDrag(
            bool isFood, bool inside, bool dragging, bool alt, FoodQuickbarDecision expected)
        {
            Assert.Equal(expected, FoodQuickbarRules.DecideMove(isFood, inside, dragging, alt));
        }

        [Fact]
        public void FindDuplicateKeys_ReturnsRepeatedNamesCaseInsensitive()
        {
            var dups = FoodQuickbarRules.FindDuplicateKeys(new[] { "F1", "F1", "F2" });
            Assert.Single(dups);
            Assert.Contains("F1", dups);
        }

        [Fact]
        public void FindDuplicateKeys_IgnoresEmptyAndNone()
        {
            var dups = FoodQuickbarRules.FindDuplicateKeys(new[] { "F1", "", "None", "F2", "None", "f1" });
            // "None" 出现两次但被忽略；"F1"/"f1" 大小写不敏感计为重复
            Assert.Single(dups);
            Assert.Contains("F1", dups);
        }

        [Fact]
        public void FindDuplicateKeys_NoDuplicatesReturnsEmpty()
        {
            Assert.Empty(FoodQuickbarRules.FindDuplicateKeys(new[] { "F1", "F2", "F3" }));
            Assert.Empty(FoodQuickbarRules.FindDuplicateKeys(new string[] { }));
            Assert.Empty(FoodQuickbarRules.FindDuplicateKeys(null));
        }

        [Theory]
        [InlineData(true, false, true)]   // 曾展示物品 + 现已空 → 隐藏
        [InlineData(true, true, false)]   // 曾展示物品 + 仍有物品 → 不隐藏
        [InlineData(false, false, false)] // 展示的是空槽提示 + 已空 → 不隐藏（空槽提示不该被清）
        [InlineData(false, true, false)]  // 展示的是空槽提示 + 现有物品 → 不隐藏
        public void ShouldHideTooltipOnEmpty_OnlyWhenItemDisappeared(bool wasShowingItem, bool nowHasItem, bool expect)
        {
            Assert.Equal(expect, FoodQuickbarRules.ShouldHideTooltipOnEmpty(wasShowingItem, nowHasItem));
        }

        [Fact]
        public void CountText_ShowsStackOverMax_WhenStackable()
        {
            Assert.Equal("5/20", FoodQuickbarRules.CountText(5, 20));
            Assert.Equal("1/10", FoodQuickbarRules.CountText(1, 10));
            Assert.Equal("100/100", FoodQuickbarRules.CountText(100, 100));
        }

        [Fact]
        public void CountText_NullForNonStackableOrInvalidMax()
        {
            // maxStackSize <= 1 → 单格物品不显示角标（对齐原版 m_amount 只在 maxStackSize > 1 时启用）
            Assert.Null(FoodQuickbarRules.CountText(1, 1));
            Assert.Null(FoodQuickbarRules.CountText(5, 0));
            Assert.Null(FoodQuickbarRules.CountText(5, -1));
        }

        [Fact]
        public void CountText_NullForNonPositiveStack()
        {
            // 纯函数自守：宿主已保证 stack > 0，此处兜底非正 stack 亦返回 null（不显 "0/20" 噪声）
            Assert.Null(FoodQuickbarRules.CountText(0, 20));
            Assert.Null(FoodQuickbarRules.CountText(-1, 20));
        }
    }
}
