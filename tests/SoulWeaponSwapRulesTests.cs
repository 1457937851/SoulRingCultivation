using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // F2（换档位静默丢手持 · 产品侧方案 A）：RefreshSoulWeapon 换预制体分支的纯规则真值表。
    // 规则真源：src/Core/SoulWeaponSwapRules.cs；宿主消费点：src/SkillSystem.cs RefreshSoulWeapon。
    public sealed class SoulWeaponSwapRulesTests
    {
        [Theory]
        // 全空 ⇒ 旧件不在手上（空手/背包里没装备/兽真身已收手）
        [InlineData(false, false, false, false, false)]
        // 四槽任一命中即算手持（右手 / 左手 / 隐藏右 / 隐藏左）
        [InlineData(true, false, false, false, true)]
        [InlineData(false, true, false, false, true)]
        [InlineData(false, false, true, false, true)]
        [InlineData(false, false, false, true, true)]
        public void IsOldItemHeld_AnyOfFourSlots_IsHeld(bool right, bool left, bool hiddenRight, bool hiddenLeft, bool expected)
        {
            Assert.Equal(expected, SoulWeaponSwapRules.IsOldItemHeld(right, left, hiddenRight, hiddenLeft));
        }

        [Theory]
        [InlineData(true, true, false, false)]
        [InlineData(false, false, true, true)]
        [InlineData(true, true, true, true)]
        [InlineData(true, false, false, true)]
        public void IsOldItemHeld_MultipleSlots_StillHeld(bool right, bool left, bool hiddenRight, bool hiddenLeft)
        {
            Assert.True(SoulWeaponSwapRules.IsOldItemHeld(right, left, hiddenRight, hiddenLeft));
        }

        [Theory]
        // equip=false 且旧件不手持（60 帧 reconciler / 真身的常态）⇒ 不装新件（行为不变）
        [InlineData(false, false, false)]
        // 原本手持（方案 A 主路径）⇒ 即使 equip=false 也把新件继续拿在手上
        [InlineData(false, true, true)]
        // 显式请求装备（U 召唤 / ActivateSoulWeapon equip=true）⇒ 一律装（行为不变）
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public void ShouldEquipReplacement_TruthTable(bool equipRequested, bool oldWasHeld, bool expected)
        {
            Assert.Equal(expected, SoulWeaponSwapRules.ShouldEquipReplacement(equipRequested, oldWasHeld));
        }

        [Theory]
        // 旧件未手持也未装备 ⇒ 不调 UnequipItem（不制造多余调用）
        [InlineData(false, false, false)]
        // 原本手持（含隐藏槽：m_equipped=false 但槽里仍有引用）⇒ 必须先 UnequipItem 清引用再删
        [InlineData(false, true, true)]
        // 旧件 m_equipped=true（装新失败仍手持等）⇒ 维持旧行为先卸再删
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public void ShouldUnequipOldBeforeRemove_TruthTable(bool oldEquipped, bool oldWasHeld, bool expected)
        {
            Assert.Equal(expected, SoulWeaponSwapRules.ShouldUnequipOldBeforeRemove(oldEquipped, oldWasHeld));
        }

        [Fact]
        public void ShouldEquipReplacement_NeverEquipsWhenNotRequestedAndNotHeld()
        {
            // 反例护栏：两条输入都为 false 时必须是 false（防止写成恒 true 把空手场景也自动装上）
            Assert.False(SoulWeaponSwapRules.ShouldEquipReplacement(false, false));
        }

        [Fact]
        public void IsOldItemHeld_HiddenSlotAloneCountsAsHeld()
        {
            // 隐藏槽（原版 HideHandItems：工作台/床/游泳/进食）必须算手持，否则换档删旧会留悬空引用
            Assert.True(SoulWeaponSwapRules.IsOldItemHeld(false, false, false, true));
            Assert.True(SoulWeaponSwapRules.IsOldItemHeld(false, false, true, false));
        }
    }
}
