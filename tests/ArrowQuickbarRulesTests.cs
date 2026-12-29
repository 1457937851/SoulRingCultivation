using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-05 箭矢快捷栏纯规则：槽归属 / 箭矢类判定 / Alt+左键拦截决策 / 弹药类型匹配 / 切箭决策 / 合并量 / 同型判定
    public sealed class ArrowQuickbarRulesTests
    {
        [Fact]
        public void IsArrowSlot_TrueOnlyForThreeToFive()
        {
            Assert.False(ArrowQuickbarRules.IsArrowSlot(0));
            Assert.False(ArrowQuickbarRules.IsArrowSlot(2));
            Assert.True(ArrowQuickbarRules.IsArrowSlot(3));
            Assert.True(ArrowQuickbarRules.IsArrowSlot(4));
            Assert.True(ArrowQuickbarRules.IsArrowSlot(5));
            Assert.False(ArrowQuickbarRules.IsArrowSlot(6));
            Assert.False(ArrowQuickbarRules.IsArrowSlot(-1));
        }

        [Fact]
        public void IsArrowItemType_AmmoAndAmmoNonEquipableOnly()
        {
            Assert.True(ArrowQuickbarRules.IsArrowItemType(9));   // Ammo
            Assert.True(ArrowQuickbarRules.IsArrowItemType(23));  // AmmoNonEquipable
            Assert.False(ArrowQuickbarRules.IsArrowItemType(0));  // None
            Assert.False(ArrowQuickbarRules.IsArrowItemType(2));  // Consumable
            Assert.False(ArrowQuickbarRules.IsArrowItemType(4));  // Bow
        }

        [Theory]
        [InlineData(true, true, false, true, ArrowQuickbarDecision.MoveToQuickbar)]
        [InlineData(true, true, false, false, ArrowQuickbarDecision.PassThrough)]
        [InlineData(true, false, false, true, ArrowQuickbarDecision.PassThrough)]
        [InlineData(true, true, true, true, ArrowQuickbarDecision.PassThrough)]
        [InlineData(false, true, false, true, ArrowQuickbarDecision.PassThrough)]
        public void DecideMove_OnlyInterceptsArrowInOwnInventoryWithAltAndNoDrag(
            bool isArrow, bool inside, bool dragging, bool alt, ArrowQuickbarDecision expected)
        {
            Assert.Equal(expected, ArrowQuickbarRules.DecideMove(isArrow, inside, dragging, alt));
        }

        [Fact]
        public void AmmoTypeMatches_BothNonEmptyAndOrdinalEqual()
        {
            Assert.True(ArrowQuickbarRules.AmmoTypeMatches("$ammo_arrows", "$ammo_arrows"));
            Assert.True(ArrowQuickbarRules.AmmoTypeMatches("$ammo_bolts", "$ammo_bolts"));
            Assert.False(ArrowQuickbarRules.AmmoTypeMatches("$ammo_arrows", "$ammo_bolts"));
            Assert.False(ArrowQuickbarRules.AmmoTypeMatches("", "$ammo_arrows"));
            Assert.False(ArrowQuickbarRules.AmmoTypeMatches("$ammo_arrows", ""));
            Assert.False(ArrowQuickbarRules.AmmoTypeMatches("", ""));
            Assert.False(ArrowQuickbarRules.AmmoTypeMatches(null, "$ammo_arrows"));
        }

        [Theory]
        [InlineData(false, "$ammo_arrows", "$ammo_arrows", ArrowSwitchDecision.EmptySlot)]
        [InlineData(true, "$ammo_arrows", "$ammo_arrows", ArrowSwitchDecision.Switch)]
        [InlineData(true, "$ammo_bolts", "$ammo_arrows", ArrowSwitchDecision.TypeMismatch)]
        [InlineData(true, "", "$ammo_arrows", ArrowSwitchDecision.NoAmmoType)]
        [InlineData(true, null, "$ammo_arrows", ArrowSwitchDecision.NoAmmoType)]
        public void ResolveSwitch_CoversEmptyMismatchAndNoWeapon(
            bool slotHasArrow, string weaponAmmoType, string arrowAmmoType, ArrowSwitchDecision expected)
        {
            Assert.Equal(expected, ArrowQuickbarRules.ResolveSwitch(slotHasArrow, weaponAmmoType, arrowAmmoType));
        }

        [Theory]
        [InlineData(0, 100, 50, 50)]    // 空栈可并入 50
        [InlineData(99, 100, 50, 1)]    // 只剩 1 格空间
        [InlineData(100, 100, 50, 0)]   // 已满
        [InlineData(50, 100, 0, 0)]     // 无入栈
        [InlineData(50, 0, 30, 0)]      // maxStack 非法
        [InlineData(50, 100, 30, 30)]   // 正常
        public void MergeAmount_CapsAtMaxStack(int existingStack, int maxStack, int incomingStack, int expected)
        {
            Assert.Equal(expected, ArrowQuickbarRules.MergeAmount(existingStack, maxStack, incomingStack));
        }

        [Fact]
        public void SameStack_MatchesPrefabQualityWorldLevel()
        {
            Assert.True(ArrowQuickbarRules.SameStack("ArrowFlint", 1, 0, "ArrowFlint", 1, 0));
            Assert.True(ArrowQuickbarRules.SameStack("ArrowFlint", 1, 0, "arrowflint", 1, 0)); // prefab 名大小写不敏感
            Assert.False(ArrowQuickbarRules.SameStack("ArrowFlint", 1, 0, "ArrowBronze", 1, 0));
            Assert.False(ArrowQuickbarRules.SameStack("ArrowFlint", 1, 0, "ArrowFlint", 2, 0));
            Assert.False(ArrowQuickbarRules.SameStack("ArrowFlint", 1, 0, "ArrowFlint", 1, 1));
        }
    }
}
