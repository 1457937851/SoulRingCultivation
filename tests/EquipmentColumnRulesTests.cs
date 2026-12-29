using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-03 装备列：7 槽顺序 / 字段映射 / 部位名 / 武器盾左右手归位（纯核心规则锁定）
    [Collection("StaticRuntimeState")]
    public sealed class EquipmentColumnRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public EquipmentColumnRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void SlotOrder_HasSevenSlotsInFixedOrder()
        {
            Assert.Equal(7, EquipmentColumnRules.SlotCount);
            Assert.Equal(7, EquipmentColumnRules.SlotOrder.Length);
            Assert.Equal(
                new[]
                {
                    EquipSlotRole.Helmet,
                    EquipSlotRole.Chest,
                    EquipSlotRole.Legs,
                    EquipSlotRole.Shoulder,
                    EquipSlotRole.Weapon,
                    EquipSlotRole.Shield,
                    EquipSlotRole.Utility,
                },
                EquipmentColumnRules.SlotOrder);
        }

        [Fact]
        public void FieldName_MapsSingleFieldSlotsToHumanoidProtectedFields()
        {
            Assert.Equal("m_helmetItem", EquipmentColumnRules.FieldName(EquipSlotRole.Helmet));
            Assert.Equal("m_chestItem", EquipmentColumnRules.FieldName(EquipSlotRole.Chest));
            Assert.Equal("m_legItem", EquipmentColumnRules.FieldName(EquipSlotRole.Legs));
            Assert.Equal("m_shoulderItem", EquipmentColumnRules.FieldName(EquipSlotRole.Shoulder));
            Assert.Equal("m_utilityItem", EquipmentColumnRules.FieldName(EquipSlotRole.Utility));
        }

        [Fact]
        public void FieldName_ReturnsEmptyForWeaponAndShield_BecauseTheyResolveAcrossHands()
        {
            Assert.Equal("", EquipmentColumnRules.FieldName(EquipSlotRole.Weapon));
            Assert.Equal("", EquipmentColumnRules.FieldName(EquipSlotRole.Shield));
        }

        [Theory]
        [InlineData(EquipSlotRole.Helmet, "头盔", "Helmet")]
        [InlineData(EquipSlotRole.Chest, "胸甲", "Chest")]
        [InlineData(EquipSlotRole.Legs, "腿甲", "Legs")]
        [InlineData(EquipSlotRole.Shoulder, "披风", "Cape")]
        [InlineData(EquipSlotRole.Weapon, "武器", "Weapon")]
        [InlineData(EquipSlotRole.Shield, "盾", "Shield")]
        [InlineData(EquipSlotRole.Utility, "腰带", "Utility")]
        public void DisplayName_IsBilingual(EquipSlotRole role, string zh, string en)
        {
            L.UseEnglish = false;
            Assert.Equal(zh, EquipmentColumnRules.DisplayName(role, false));
            L.UseEnglish = true;
            Assert.Equal(en, EquipmentColumnRules.DisplayName(role, true));
            L.UseEnglish = false;
        }

        [Fact]
        public void ColumnTitle_IsBilingual()
        {
            L.UseEnglish = false;
            Assert.Equal("装备", EquipmentColumnRules.ColumnTitle(false));
            L.UseEnglish = true;
            Assert.Equal("Equipment", EquipmentColumnRules.ColumnTitle(true));
            L.UseEnglish = false;
        }

        [Fact]
        public void EmptyHint_MentionsSlotNameAndEquipSource()
        {
            L.UseEnglish = false;
            Assert.Equal("空头盔槽\n从背包右键穿戴", EquipmentColumnRules.EmptyHint(EquipSlotRole.Helmet, false));
            L.UseEnglish = true;
            Assert.Equal("Empty Helmet slot\nEquip from the backpack right-click menu", EquipmentColumnRules.EmptyHint(EquipSlotRole.Helmet, true));
            L.UseEnglish = false;
        }

        [Fact]
        public void UnequipHint_IsBilingual()
        {
            L.UseEnglish = false;
            Assert.Equal("点击卸下回背包", EquipmentColumnRules.UnequipHint(false));
            L.UseEnglish = true;
            Assert.Equal("Click to unequip", EquipmentColumnRules.UnequipHint(true));
            L.UseEnglish = false;
        }

        [Fact]
        public void WeaponHand_PrefersRightThenLeftThenNone()
        {
            Assert.Equal(EquipHand.Right, EquipmentColumnRules.WeaponHand(true, true));
            Assert.Equal(EquipHand.Right, EquipmentColumnRules.WeaponHand(true, false));
            Assert.Equal(EquipHand.Left, EquipmentColumnRules.WeaponHand(false, true));
            Assert.Equal(EquipHand.None, EquipmentColumnRules.WeaponHand(false, false));
        }

        [Fact]
        public void ShieldHand_OnlyEverResolvesLeftHandShield()
        {
            Assert.Equal(EquipHand.Left, EquipmentColumnRules.ShieldHand(true));
            Assert.Equal(EquipHand.None, EquipmentColumnRules.ShieldHand(false));
        }

        [Theory]
        [InlineData(true, false, true)]   // 曾展示物品 + 现已空 → 隐藏
        [InlineData(true, true, false)]   // 曾展示物品 + 仍有物品 → 不隐藏
        [InlineData(false, false, false)] // 展示的是空槽提示 + 已空 → 不隐藏（空槽提示不该被清）
        [InlineData(false, true, false)]  // 展示的是空槽提示 + 现有物品 → 不隐藏
        public void ShouldHideTooltipOnEmpty_OnlyWhenItemDisappeared(bool wasShowingItem, bool nowHasItem, bool expect)
        {
            Assert.Equal(expect, EquipmentColumnRules.ShouldHideTooltipOnEmpty(wasShowingItem, nowHasItem));
        }
    }
}
