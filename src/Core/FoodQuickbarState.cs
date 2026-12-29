using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏容器状态机（Core 层，离线可测，纯 netstandard2.1）。
    //
    // 单一真相源 = 6 槽 FoodQuickbarSlotData[]（食物 0..2，箭矢 3..5 归 05）。
    // 宿主 FoodQuickbarRuntime 持有本状态机 + 一份 ItemData 活对象缓存，并在变更后经
    // FoodQuickbarCodec.Encode 写回 player.m_customData。
    //
    // 口径（本单）：食物区「放入」不合并同型堆叠——每槽独立物品（魂肴单格上限 1、原版食物
    // 多叠可占多槽）；合并堆叠留待 05 箭矢按需处理。
    // 移入/取回/吃/死亡掉落全部只改本状态机 + 活对象缓存，持久化与联机走原版 ZDO，无新 RPC。
    // ================================================================================================

    public sealed class FoodQuickbarState
    {
        private readonly FoodQuickbarSlotData[] _slots = new FoodQuickbarSlotData[FoodQuickbarRules.TotalSlotCount];

        /// <summary>读槽位快照（越界返回 null；空槽返回 null）。</summary>
        public FoodQuickbarSlotData GetSlot(int index)
        {
            if (index < 0 || index >= _slots.Length) return null;
            return _slots[index];
        }

        /// <summary>写槽位快照（空槽传 null；越界忽略；内部深拷贝，避免外部突变污染）。</summary>
        public void SetSlot(int index, FoodQuickbarSlotData data)
        {
            if (index < 0 || index >= _slots.Length) return;
            _slots[index] = (data != null && data.IsEmpty) ? null : (data != null ? data.Clone() : null);
        }

        /// <summary>槽内堆叠数（空槽 0）。</summary>
        public int Count(int index)
        {
            FoodQuickbarSlotData s = GetSlot(index);
            return (s == null || s.IsEmpty) ? 0 : Math.Max(1, s.Stack);
        }

        /// <summary>食物区第一个空槽索引；食物区已满返回 -1。</summary>
        public int FindEmptyFoodSlot()
        {
            for (int i = 0; i < FoodQuickbarRules.FoodSlotCount; i++)
            {
                if (_slots[i] == null || _slots[i].IsEmpty) return i;
            }
            return -1;
        }

        /// <summary>食物区空槽数。</summary>
        public int FreeFoodSlots()
        {
            int n = 0;
            for (int i = 0; i < FoodQuickbarRules.FoodSlotCount; i++)
            {
                if (_slots[i] == null || _slots[i].IsEmpty) n++;
            }
            return n;
        }

        /// <summary>箭矢区第一个空槽索引（3..5）；箭矢区已满返回 -1。</summary>
        public int FindEmptyArrowSlot()
        {
            for (int i = FoodQuickbarRules.ArrowSlotStart; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                if (_slots[i] == null || _slots[i].IsEmpty) return i;
            }
            return -1;
        }

        /// <summary>箭矢区空槽数。</summary>
        public int FreeArrowSlots()
        {
            int n = 0;
            for (int i = FoodQuickbarRules.ArrowSlotStart; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                if (_slots[i] == null || _slots[i].IsEmpty) n++;
            }
            return n;
        }

        /// <summary>
        /// 箭矢区可合并槽查找：返回与 incoming 同型（prefab+品质+世界等级一致）且堆叠未满的槽索引；
        /// 无可合并槽返回 -1。宿主侧把 maxStack 喂进来（每 prefab 不同）。
        /// </summary>
        public int FindMergeableArrowSlot(FoodQuickbarSlotData incoming, int maxStack)
        {
            if (incoming == null || incoming.IsEmpty || maxStack <= 0) return -1;
            for (int i = FoodQuickbarRules.ArrowSlotStart; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                FoodQuickbarSlotData cur = _slots[i];
                if (cur == null || cur.IsEmpty) continue;
                if (cur.Stack >= maxStack) continue;
                if (FoodQuickbarSlotData.SameType(cur, incoming)) return i;
            }
            return -1;
        }

        public bool IsEmpty()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] != null && !_slots[i].IsEmpty) return false;
            }
            return true;
        }

        public void Clear()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = null;
        }

        /// <summary>从槽内移除指定数量（count&gt;=堆叠则清槽）。返回是否发生变动。</summary>
        public bool TryRemove(int index, int count)
        {
            if (count <= 0) return false;
            FoodQuickbarSlotData cur = GetSlot(index);
            if (cur == null || cur.IsEmpty) return false;
            if (count >= cur.Stack)
            {
                _slots[index] = null;
                return true;
            }
            cur.Stack -= count;
            return true;
        }
    }
}
