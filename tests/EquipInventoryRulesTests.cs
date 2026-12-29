using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-07 装备背包行为改造：哨兵位 / 受管装备类型 / 空格计数与准入 / 墓碑归一（纯核心规则锁定）
    [Collection("StaticRuntimeState")]
    public sealed class EquipInventoryRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public EquipInventoryRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static List<GridPos> Pos(params GridPos[] ps)
        {
            return new List<GridPos>(ps);
        }

        [Fact]
        public void IsSentinel_RecognizesOnlyThe255_255Coordinate()
        {
            Assert.True(EquipInventoryRules.IsSentinel(255, 255));
            Assert.False(EquipInventoryRules.IsSentinel(0, 0));
            Assert.False(EquipInventoryRules.IsSentinel(255, 0));
            Assert.False(EquipInventoryRules.IsSentinel(0, 255));
            Assert.True(EquipInventoryRules.IsSentinel(new GridPos(255, 255)));
        }

        [Theory]
        [InlineData(6)]   // Helmet
        [InlineData(7)]   // Chest
        [InlineData(11)]  // Legs
        [InlineData(17)]  // Shoulder
        [InlineData(18)]  // Utility
        public void IsManagedEquipType_AcceptsArmorBeltTypes(int itemType)
        {
            Assert.True(EquipInventoryRules.IsManagedEquipType(itemType));
        }

        [Fact]
        public void IsManagedEquipType_ShieldKeepsVanillaBackpack_NotHiddenNotSentinelNoUnequipGate()
        {
            // 尘拍板第二轮口径：盾牌（Shield=5）从受管集合剔除。
            // 原因：盾被迫卸下（如装双手武器顶掉盾）时若背包满，旧实现 AssignFreeSlot「无空格保持原样」
            // 会让盾滞留哨兵位=背包不可见（消失），故盾也加入「不隐藏」，保持原版占格行为。
            // 派生三点行为（IsManagedEquipType=false 是唯一门控）：
            //   ① 不隐藏：EquipItem 补丁不搬哨兵位，盾仍占真实背包格；
            //   ② 不哨兵：盾不会出现在 (255,255)；
            //   ③ 卸下无准入限制：装备列满包禁卸判定对盾跳过（盾卸下走原版无空位需求）。
            Assert.False(EquipInventoryRules.IsManagedEquipType(5));
        }

        [Theory]
        [InlineData(3)]   // OneHandedWeapon —— A 口径剔除：武器保持原版不隐藏
        [InlineData(4)]   // Bow —— A 口径剔除
        [InlineData(14)]  // TwoHandedWeapon —— A 口径剔除
        [InlineData(15)]  // Torch —— A 口径剔除
        [InlineData(22)]  // TwoHandedWeaponLeft —— A 口径剔除
        public void IsManagedEquipType_WeaponsKeepVanillaBackpack_NotHiddenNotSentinelNoUnequipGate(int itemType)
        {
            // 尘拍板 A 口径：武器类保持原版。IsManagedEquipType=false 是唯一门控，派生三点行为 ——
            //   ① 不隐藏：EquipItem 补丁不搬哨兵位，武器仍占真实背包格；
            //   ② 不哨兵：武器不会出现在 (255,255)；
            //   ③ 卸下无准入限制：装备列满包禁卸判定对武器跳过（武器卸下走原版无空位需求）。
            Assert.False(EquipInventoryRules.IsManagedEquipType(itemType));
        }

        [Theory]
        [InlineData(0)]   // None
        [InlineData(1)]   // Material
        [InlineData(2)]   // Consumable
        [InlineData(9)]   // Ammo
        [InlineData(10)]  // Customization
        [InlineData(12)]  // Hands
        [InlineData(13)]  // Trophy
        [InlineData(16)]  // Misc
        [InlineData(19)]  // Tool
        [InlineData(23)]  // AmmoNonEquipable
        [InlineData(24)]  // Trinket
        public void IsManagedEquipType_RejectsOutOfScopeTypes(int itemType)
        {
            Assert.False(EquipInventoryRules.IsManagedEquipType(itemType));
        }

        [Fact]
        public void IsInGrid_BoundsCheckIsInclusive()
        {
            Assert.True(EquipInventoryRules.IsInGrid(0, 0, 4, 8));
            Assert.True(EquipInventoryRules.IsInGrid(3, 7, 4, 8));
            Assert.False(EquipInventoryRules.IsInGrid(4, 0, 4, 8));
            Assert.False(EquipInventoryRules.IsInGrid(0, 8, 4, 8));
            Assert.False(EquipInventoryRules.IsInGrid(-1, 0, 4, 8));
            Assert.False(EquipInventoryRules.IsInGrid(255, 255, 4, 8));
        }

        [Fact]
        public void CountGridItems_IgnoresSentinelPositions()
        {
            var positions = Pos(new GridPos(0, 0), new GridPos(1, 0), new GridPos(255, 255), new GridPos(255, 255));
            Assert.Equal(2, EquipInventoryRules.CountGridItems(positions, 4, 8));
        }

        [Fact]
        public void HasFreeSlot_FalseWhenEveryRealSlotOccupied()
        {
            var full = Pos(new GridPos(0, 0), new GridPos(1, 0), new GridPos(0, 1), new GridPos(1, 1));
            Assert.False(EquipInventoryRules.HasFreeSlot(full, 2, 2));

            var empty = Pos();
            Assert.True(EquipInventoryRules.HasFreeSlot(empty, 2, 2));
        }

        [Fact]
        public void HasFreeSlot_EquippedSentinelItemsDoNotCountTowardFull()
        {
            // 3 个真实格 + 1 个哨兵装备，在 2x2 网格里仍有 1 个空格。
            var positions = Pos(new GridPos(0, 0), new GridPos(1, 0), new GridPos(0, 1), new GridPos(255, 255));
            Assert.True(EquipInventoryRules.HasFreeSlot(positions, 2, 2));
        }

        [Fact]
        public void FindFreeSlot_ReturnsFirstEmptyTopToBottom()
        {
            var occupied = Pos(new GridPos(0, 0), new GridPos(1, 0));
            var free = EquipInventoryRules.FindFreeSlot(occupied, 2, 2);
            Assert.Equal(0, free.X);
            Assert.Equal(1, free.Y);
        }

        [Fact]
        public void FindFreeSlot_ReturnsSentinelWhenFull()
        {
            var full = Pos(new GridPos(0, 0), new GridPos(1, 0), new GridPos(0, 1), new GridPos(1, 1));
            var free = EquipInventoryRules.FindFreeSlot(full, 2, 2);
            Assert.True(EquipInventoryRules.IsSentinel(free));
        }

        [Theory]
        [InlineData(1, 4, 8, 8)]   // 少量物品不缩行
        [InlineData(32, 4, 8, 8)]  // 恰好满不扩行
        [InlineData(33, 4, 8, 9)]  // 超出 1 件扩 1 行
        [InlineData(39, 4, 8, 10)] // 7 装备 + 32 满包 → 扩到 10 行
        [InlineData(0, 4, 8, 8)]   // 空墓碑保底现有高度
        public void RequiredGraveHeight_ExpandsOnlyWhenNeeded(int itemCount, int width, int current, int expected)
        {
            Assert.Equal(expected, EquipInventoryRules.RequiredGraveHeight(itemCount, width, current));
        }

        [Fact]
        public void InventoryFullMessage_IsBilingual()
        {
            L.UseEnglish = false;
            Assert.Equal("背包已满，无法卸下装备", EquipInventoryRules.InventoryFullMessage(false));
            L.UseEnglish = true;
            Assert.Equal("Inventory is full — cannot unequip", EquipInventoryRules.InventoryFullMessage(true));
            L.UseEnglish = false;
        }

        [Fact]
        public void ShouldDropToGround_AliveNotSwapNotQuest_Drops()
        {
            // 孤立卸下（非死亡/非交换/非任务物品）且无空位 → 落地，不滞留哨兵。
            Assert.True(EquipInventoryRules.ShouldDropToGround(isDead: false, inEquipSwap: false, isQuestItem: false));
        }

        [Fact]
        public void ShouldDropToGround_DeadNotDrop_GraveRelayouts()
        {
            // 死亡期间不落地：墓碑 MoveInventoryToGrave 会重排回填，提前落地会把装备撒在地上。
            Assert.False(EquipInventoryRules.ShouldDropToGround(isDead: true, inEquipSwap: false, isQuestItem: false));
        }

        [Fact]
        public void ShouldDropToGround_InEquipSwapNotDrop_ReassignLeftoversHomes()
        {
            // 装备交换期间不落地：新物品尚未让出格子，落地会抢跑；
            // EquipItem Postfix 的 ReassignLeftovers 会在新物品移到哨兵位后回填旧装备。
            Assert.False(EquipInventoryRules.ShouldDropToGround(isDead: false, inEquipSwap: true, isQuestItem: false));
        }

        [Fact]
        public void ShouldDropToGround_QuestItemNotDrop_OriginalForbidsDrop()
        {
            // 任务物品原版禁丢（Humanoid.DropItem 对 m_questItem 直接拒绝），不落地。
            Assert.False(EquipInventoryRules.ShouldDropToGround(isDead: false, inEquipSwap: false, isQuestItem: true));
        }

        [Fact]
        public void ShouldDropToGround_AnyExceptionFlagWins()
        {
            // 任一例外标志（死亡/交换/任务物品）都为 true 时不落地。
            Assert.False(EquipInventoryRules.ShouldDropToGround(isDead: true, inEquipSwap: true, isQuestItem: true));
        }
    }
}
