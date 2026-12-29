using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线（Growth Route）· B1（2026-12-23）数据模型与不变量（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §2.1。
    //
    // 零 Unity / BepInEx / Harmony 引用；零 catch；纯数据 + 纯静态函数（无静态可变缓存）。
    //
    // 模型范围：一名玩家在世界档案里的「当前路线」＋ ≤6 个预设，只存 wuhunId 与 slot → skillId。
    // 不存年份 / 倍率 / 已获得状态（这些全部从 SoulState 现算，spec §2.1）。
    // 第 7 槽（武魂真身）永远不参与路线：编解码拒收、SetSlot 拒写、槽数组恒空。
    // 槽数组下标 = 槽号（1..9），下标 0 保留不使用（与 spec「string[] Slots = new string[10]」同形）。
    // ============================================================================================

    /// <summary>成长路线模型常量与不变量助手（纯函数）。</summary>
    public static class GrowthRouteRules
    {
        /// <summary>预设上限（下标 0..5 ↔ 预设 1..6）。</summary>
        public const int MaxPresets = 6;

        /// <summary>路线槽数：钉 <see cref="SkillSlotRules.DefaultMaxSlots"/> = 9（不吃 cfg MaxSlots，spec §2.1）。</summary>
        public const int SlotCount = SkillSlotRules.DefaultMaxSlots;

        /// <summary>槽数组长度：下标 0 保留，1..9 = 槽号。</summary>
        public const int SlotArrayLength = SlotCount + 1;

        /// <summary>第 7 槽固定留给武魂真身，不参与路线。</summary>
        public const int TrueBodySlot = SkillSlotRules.TrueBodySlot;

        /// <summary>skillId 长度上限（与定义写门 <see cref="SkillRegistryLimits.MaxSkillIdLength"/> 同源）。</summary>
        public const int MaxSkillIdLength = SkillRegistryLimits.MaxSkillIdLength;

        /// <summary>wuhunId 长度上限（现实 3 字符 W01/B04/S01；给足余量防未来自定义武魂，不另立第二套词表）。</summary>
        public const int MaxWuhunIdLength = 32;

        /// <summary>空路线（WuhunId 空 + 9 空槽 + 6 个空预设）。</summary>
        public static GrowthRouteState CreateEmptyState()
        {
            return new GrowthRouteState();
        }

        /// <summary>10 格空槽数组（每格都是空串而不是 null：模型不变量「空串 = 空槽」）。</summary>
        public static string[] CreateEmptySlotArray()
        {
            var slots = new string[SlotArrayLength];
            for (int i = 0; i < slots.Length; i++) slots[i] = "";
            return slots;
        }

        /// <summary>一个空预设（未占用）。</summary>
        public static GrowthRoutePreset CreateEmptyPreset()
        {
            return new GrowthRoutePreset();
        }

        /// <summary>6 个彼此独立的空预设实例（禁止共享同一引用）。</summary>
        public static GrowthRoutePreset[] CreateEmptyPresets()
        {
            var presets = new GrowthRoutePreset[MaxPresets];
            for (int i = 0; i < presets.Length; i++) presets[i] = new GrowthRoutePreset();
            return presets;
        }

        /// <summary>该槽号是否属于「可排路线的槽」（1..9 且 ≠ 7）。</summary>
        public static bool IsRouteSlot(int slot)
        {
            return slot >= 1 && slot <= SlotCount && slot != TrueBodySlot;
        }

        /// <summary>预设数组下标（0..5）是否合法。</summary>
        public static bool IsValidPresetIndex(int indexZeroBased)
        {
            return indexZeroBased >= 0 && indexZeroBased < MaxPresets;
        }

        /// <summary>读槽（null / 越界 / 空 → 空串；从不抛）。</summary>
        public static string GetSlot(string[] slots, int slot)
        {
            if (slots == null || slot < 1 || slot > SlotCount || slot >= slots.Length) return "";
            return slots[slot] ?? "";
        }

        /// <summary>
        /// 写槽：只接受 1..9 且 ≠ 7 的槽号；null skillId 归一成空串（清槽）。
        /// 槽号非法 / 数组过短 / 保留槽 ⇒ 返回 false 且不改任何格（绝不悄悄写第 7 槽）。
        /// </summary>
        public static bool SetSlot(string[] slots, int slot, string skillId)
        {
            if (slots == null || !IsRouteSlot(slot) || slot >= slots.Length) return false;
            slots[slot] = skillId ?? "";
            return true;
        }

        /// <summary>槽数组上是否有任何非空槽（不判 WuhunId；第 7 槽不计入路线语义但照实看值）。</summary>
        public static bool HasAnySlot(string[] slots)
        {
            if (slots == null) return false;
            for (int slot = 1; slot <= SlotCount && slot < slots.Length; slot++)
            {
                if (!string.IsNullOrEmpty(slots[slot])) return true;
            }
            return false;
        }

        /// <summary>已排技能数（统计 1..9 中非空且 ≠ 7 的槽）。</summary>
        public static int CountAssigned(string[] slots)
        {
            if (slots == null) return 0;
            int n = 0;
            for (int slot = 1; slot <= SlotCount && slot < slots.Length; slot++)
            {
                if (slot == TrueBodySlot) continue;
                if (!string.IsNullOrEmpty(slots[slot])) n++;
            }
            return n;
        }

        /// <summary>路线是否为空（无 WuhunId、无已排槽，或两者兼缺；与编解码「空串 = 无路线」同口径）。</summary>
        public static bool IsEmptyRoute(GrowthRouteState state)
        {
            if (state == null) return true;
            if (string.IsNullOrEmpty(state.WuhunId)) return true;
            return !HasAnySlot(state.Slots);
        }

        /// <summary>预设位是否未占用（无 WuhunId 或无已排槽）。</summary>
        public static bool IsEmptyPreset(GrowthRoutePreset preset)
        {
            if (preset == null) return true;
            if (string.IsNullOrEmpty(preset.WuhunId)) return true;
            return !HasAnySlot(preset.Slots);
        }

        /// <summary>武魂 id 合法性：非空、≤ 上限、首尾无空白、无控制字符。</summary>
        public static bool IsValidWuhunId(string wuhunId)
        {
            return IsValidTextId(wuhunId, MaxWuhunIdLength);
        }

        /// <summary>技能 id 合法性：非空、≤ 上限、首尾无空白、无控制字符。</summary>
        public static bool IsValidSkillId(string skillId)
        {
            return IsValidTextId(skillId, MaxSkillIdLength);
        }

        private static bool IsValidTextId(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length > maxLength) return false;
            if (!string.Equals(text, text.Trim(), StringComparison.Ordinal)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsControl(text[i]) || char.IsWhiteSpace(text[i])) return false;
            }
            return true;
        }

        /// <summary>
        /// 归一到模型不变量（返回新实例，不改入参）：
        ///   ① WuhunId 不合法 ⇒ 视作无路线（槽全清）；
        ///   ② 槽 0 与第 7 槽恒空；越界下标忽略；
        ///   ③ 预设串同样归一（含 6 个预设各一份独立实例）。
        /// 不变量：Slots.Length == SlotArrayLength、Slot[7] == ""、WuhunId 为空时无任何已排槽。
        /// </summary>
        public static GrowthRouteState Normalize(GrowthRouteState state)
        {
            var result = new GrowthRouteState();
            if (state == null) return result;
            string wuhun = IsValidWuhunId(state.WuhunId) ? state.WuhunId : "";
            result.WuhunId = wuhun;
            if (wuhun.Length > 0)
            {
                for (int slot = 1; slot <= SlotCount; slot++)
                {
                    if (slot == TrueBodySlot) continue;
                    string v = GetSlot(state.Slots, slot);
                    if (IsValidSkillId(v)) result.Slots[slot] = v;
                }
            }
            if (state.Presets != null)
            {
                for (int i = 0; i < MaxPresets && i < state.Presets.Length; i++)
                {
                    result.Presets[i] = NormalizePreset(state.Presets[i]);
                }
            }
            return result;
        }

        /// <summary>归一一个预设（返回新实例，不改入参）。</summary>
        public static GrowthRoutePreset NormalizePreset(GrowthRoutePreset preset)
        {
            var result = new GrowthRoutePreset();
            if (preset == null) return result;
            string wuhun = IsValidWuhunId(preset.WuhunId) ? preset.WuhunId : "";
            result.WuhunId = wuhun;
            if (wuhun.Length > 0)
            {
                for (int slot = 1; slot <= SlotCount; slot++)
                {
                    if (slot == TrueBodySlot) continue;
                    string v = GetSlot(preset.Slots, slot);
                    if (IsValidSkillId(v)) result.Slots[slot] = v;
                }
            }
            return result;
        }

        /// <summary>深拷一条路线（含 6 个预设）。</summary>
        public static GrowthRouteState Clone(GrowthRouteState state)
        {
            var copy = new GrowthRouteState();
            if (state == null) return copy;
            copy.WuhunId = state.WuhunId ?? "";
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (slot < state.Slots.Length) copy.Slots[slot] = state.Slots[slot] ?? "";
            }
            if (state.Presets != null)
            {
                for (int i = 0; i < MaxPresets && i < state.Presets.Length; i++)
                {
                    copy.Presets[i] = ClonePreset(state.Presets[i]);
                }
            }
            return copy;
        }

        /// <summary>深拷一个预设。</summary>
        public static GrowthRoutePreset ClonePreset(GrowthRoutePreset preset)
        {
            var copy = new GrowthRoutePreset();
            if (preset == null) return copy;
            copy.WuhunId = preset.WuhunId ?? "";
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (slot < preset.Slots.Length) copy.Slots[slot] = preset.Slots[slot] ?? "";
            }
            return copy;
        }
    }

    /// <summary>
    /// 当前路线（一名玩家在自己世界档案条目里的那一份，spec §2.1）。
    /// <see cref="WuhunId"/> 空 = 无路线；第 7 槽恒空（保留给武魂真身）。
    /// </summary>
    public sealed class GrowthRouteState
    {
        /// <summary>路线所属武魂；空 = 无路线。</summary>
        public string WuhunId = "";

        /// <summary>1..9 槽 → skillId；空串 = 空槽；下标 0 保留；第 7 槽恒空。</summary>
        public string[] Slots = GrowthRouteRules.CreateEmptySlotArray();

        /// <summary>下标 0..5 = 预设 1..6（与 UI「预设: 1 2 3 4」数字对应）；未占用 = WuhunId 空。</summary>
        public GrowthRoutePreset[] Presets = GrowthRouteRules.CreateEmptyPresets();
    }

    /// <summary>一个预设（spec §2.1）：{ wuhunId, slots }；空 = 该预设位未占用。</summary>
    public sealed class GrowthRoutePreset
    {
        /// <summary>预设所属武魂（可为空 = 未占用）。</summary>
        public string WuhunId = "";

        /// <summary>1..9 槽 → skillId；同 <see cref="GrowthRouteState.Slots"/> 形状。</summary>
        public string[] Slots = GrowthRouteRules.CreateEmptySlotArray();
    }
}
