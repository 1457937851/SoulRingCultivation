using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-04 食物快捷栏容器状态机：空槽落位 / 取回 / 吃 / 清空（本单不合并堆叠）
    public sealed class FoodQuickbarStateTests
    {
        private static FoodQuickbarSlotData Slot(string prefab, int stack)
        {
            return new FoodQuickbarSlotData
            {
                Prefab = prefab,
                Stack = stack,
                Quality = 1,
                WorldLevel = 0,
            };
        }

        [Fact]
        public void FindEmptyFoodSlot_ReturnsFirstFreeSlot()
        {
            var state = new FoodQuickbarState();
            Assert.Equal(0, state.FindEmptyFoodSlot());

            state.SetSlot(0, Slot("Honey", 1));
            Assert.Equal(1, state.FindEmptyFoodSlot());

            state.SetSlot(1, Slot("Meat", 1));
            Assert.Equal(2, state.FindEmptyFoodSlot());

            state.SetSlot(2, Slot("Neck", 1));
            Assert.Equal(-1, state.FindEmptyFoodSlot());
        }

        [Fact]
        public void SetSlot_PlacesIntoFoodAreaIndependently_NoMerge()
        {
            var state = new FoodQuickbarState();
            state.SetSlot(0, Slot("Honey", 10));
            state.SetSlot(1, Slot("Honey", 5)); // 同型不合并，各占一槽

            Assert.Equal(10, state.Count(0));
            Assert.Equal(5, state.Count(1));
            Assert.Equal(1, state.FreeFoodSlots()); // 已占 2 槽 → 剩 1 空槽
        }

        [Fact]
        public void TryRemove_DecrementsThenClears()
        {
            var state = new FoodQuickbarState();
            state.SetSlot(0, Slot("Honey", 3));

            Assert.True(state.TryRemove(0, 1));
            Assert.Equal(2, state.Count(0));

            Assert.True(state.TryRemove(0, 5)); // 超过堆叠则清槽
            Assert.Equal(0, state.Count(0));
            Assert.Null(state.GetSlot(0));

            Assert.False(state.TryRemove(0, 1)); // 空槽再取回无变动
        }

        [Fact]
        public void FreeFoodSlots_And_IsEmpty_And_Clear()
        {
            var state = new FoodQuickbarState();
            Assert.True(state.IsEmpty());
            Assert.Equal(3, state.FreeFoodSlots());

            state.SetSlot(0, Slot("Honey", 1));
            Assert.False(state.IsEmpty());
            Assert.Equal(2, state.FreeFoodSlots());

            state.Clear();
            Assert.True(state.IsEmpty());
            Assert.Equal(3, state.FreeFoodSlots());
        }

        [Fact]
        public void SetSlot_ClonesAndNormalizesEmpty()
        {
            var state = new FoodQuickbarState();
            state.SetSlot(0, Slot("Honey", 5));
            Assert.Equal(5, state.Count(0));

            // 快照深拷贝：外部改动不影响状态机
            var snap = Slot("Honey", 99);
            state.SetSlot(1, snap);
            snap.Stack = 0;
            Assert.Equal(99, state.Count(1));

            // 空快照（Stack 0）写回清槽
            state.SetSlot(0, Slot("Honey", 0));
            Assert.Equal(0, state.Count(0));

            // 越界忽略
            state.SetSlot(99, Slot("Honey", 5));
            state.SetSlot(-1, Slot("Honey", 5));
        }

        // ---- M6-05 箭矢区（槽 3..5）辅助 ----

        [Fact]
        public void FindEmptyArrowSlot_ReturnsFirstFreeArrowSlot()
        {
            var state = new FoodQuickbarState();
            Assert.Equal(3, state.FindEmptyArrowSlot());

            state.SetSlot(3, Slot("ArrowFlint", 50));
            Assert.Equal(4, state.FindEmptyArrowSlot());

            state.SetSlot(4, Slot("ArrowFlint", 50));
            Assert.Equal(5, state.FindEmptyArrowSlot());

            state.SetSlot(5, Slot("ArrowFlint", 50));
            Assert.Equal(-1, state.FindEmptyArrowSlot());
        }

        [Fact]
        public void FreeArrowSlots_CountsOnlyArrowArea()
        {
            var state = new FoodQuickbarState();
            Assert.Equal(3, state.FreeArrowSlots());

            state.SetSlot(3, Slot("ArrowFlint", 1));
            Assert.Equal(2, state.FreeArrowSlots());

            // 食物区占位不影响箭矢区空槽数
            state.SetSlot(0, Slot("Honey", 1));
            state.SetSlot(1, Slot("Honey", 1));
            state.SetSlot(2, Slot("Honey", 1));
            Assert.Equal(2, state.FreeArrowSlots());
        }

        [Fact]
        public void FindMergeableArrowSlot_SameTypeWithRoom()
        {
            var state = new FoodQuickbarState();
            Assert.Equal(-1, state.FindMergeableArrowSlot(Slot("ArrowFlint", 50), 100));

            state.SetSlot(3, Slot("ArrowFlint", 50));
            // 同型未满 → 命中槽 3
            Assert.Equal(3, state.FindMergeableArrowSlot(Slot("ArrowFlint", 50), 100));

            // 满栈 → 不可合并
            state.SetSlot(3, Slot("ArrowFlint", 100));
            Assert.Equal(-1, state.FindMergeableArrowSlot(Slot("ArrowFlint", 50), 100));

            // 异型 prefab → 不可合并
            state.SetSlot(3, Slot("ArrowFlint", 50));
            Assert.Equal(-1, state.FindMergeableArrowSlot(Slot("ArrowBronze", 50), 100));

            // 品质不同 → 不可合并
            var higherQuality = new FoodQuickbarSlotData { Prefab = "ArrowFlint", Stack = 50, Quality = 2, WorldLevel = 0 };
            Assert.Equal(-1, state.FindMergeableArrowSlot(higherQuality, 100));
        }
    }
}
