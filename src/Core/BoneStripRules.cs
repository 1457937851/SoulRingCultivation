using System;

namespace DouluoDalu
{
    // 魂骨剥离（Unequip）前置校验 + 退包事务状态机（Bug #1）
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    // 核心不变量：
    //   1) 背包没有空格 => 直接拒绝剥离，soul.Bones 一个字节都不动，也不触发 5 秒锁定 / 5 秒超重；
    //   2) 退包物品必须先成功 AddItem 进背包，才允许从 soul.Bones 删除原魂骨；
    //   3) AddItem 失败 => 回滚，魂骨依旧留在槽位（绝不销毁、绝不掉地）。
    public enum BoneStripOutcome
    {
        Proceed = 0,
        BlockNoSoul,        // 魂骨存档对象缺失
        BlockReadOnly,      // 只读保护模式（存档版本过高）
        BlockNoSlot,        // 该部位没有已融合的魂骨
        BlockNoInventory,   // 本地玩家 / 背包不可用
        BlockNoSpace,       // 背包已满：拒绝剥离，绝不销毁
    }

    public struct BoneStripRequest
    {
        public bool HasSoul;
        public bool ReadOnly;
        public bool SlotOccupied;
        public bool HasInventory;
        public bool HaveEmptySlot;
    }

    // 退包事务阶段：Stored 之前一律不允许改动 soul.Bones
    public enum BoneStripStage
    {
        None = 0,
        Pending,      // 前置校验通过，准备构造退回物品（soul.Bones 未动）
        ItemReady,    // 退回物品构造成功（soul.Bones 未动）
        Stored,       // 退回物品已成功进背包（此时才可以删除 soul.Bones 中的魂骨）
        Committed,    // 槽位已清除 + 已存档 + 已施加 5 秒锁定 / 超重
        Aborted,      // 任一步失败，状态保持原样
    }

    public sealed class BoneStripTransaction
    {
        public BoneStripStage Stage { get; private set; }
        public string Slot { get; private set; }
        public int Year { get; private set; }
        public string Affix { get; private set; }

        public BoneStripTransaction()
        {
            Stage = BoneStripStage.None;
            Slot = "";
            Affix = "";
        }

        public bool Begin(string slot, int year, string affix)
        {
            if (Stage != BoneStripStage.None && Stage != BoneStripStage.Aborted) return false;
            Slot = slot ?? "";
            Year = year;
            Affix = affix ?? "";
            Stage = BoneStripStage.Pending;
            return true;
        }

        public bool MarkItemReady()
        {
            if (Stage != BoneStripStage.Pending) return false;
            Stage = BoneStripStage.ItemReady;
            return true;
        }

        public bool MarkStored()
        {
            if (Stage != BoneStripStage.ItemReady) return false;
            Stage = BoneStripStage.Stored;
            return true;
        }

        public bool MarkEquippedRemoved()
        {
            if (Stage != BoneStripStage.Stored) return false;
            Stage = BoneStripStage.Committed;
            return true;
        }

        public void Abort()
        {
            Stage = BoneStripStage.Aborted;
        }

        // 只有退包物品确实进了背包，才允许从 soul.Bones 删除原魂骨
        public bool CanRemoveEquipped { get { return Stage == BoneStripStage.Stored; } }

        // 只有槽位已经清除，才施加 5 秒部位锁定 + 5 秒超重
        public bool ShouldApplyPenalty { get { return Stage == BoneStripStage.Committed; } }

        // 物品已安全落入背包：此阶段之后的任何失败都不能再销毁它
        public bool ItemReturnedToBag
        {
            get { return Stage == BoneStripStage.Stored || Stage == BoneStripStage.Committed; }
        }
    }

    public static class BoneStripRules
    {
        // 前置校验顺序：存档 -> 只读 -> 槽位 -> 背包可用 -> 背包空格
        public static BoneStripOutcome Evaluate(BoneStripRequest req)
        {
            if (!req.HasSoul) return BoneStripOutcome.BlockNoSoul;
            if (req.ReadOnly) return BoneStripOutcome.BlockReadOnly;
            if (!req.SlotOccupied) return BoneStripOutcome.BlockNoSlot;
            if (!req.HasInventory) return BoneStripOutcome.BlockNoInventory;
            if (!req.HaveEmptySlot) return BoneStripOutcome.BlockNoSpace;
            return BoneStripOutcome.Proceed;
        }

        // 前置校验失败时的中文/英文提示；Proceed 返回空串
        public static string Message(BoneStripOutcome outcome, string slotName)
        {
            switch (outcome)
            {
                case BoneStripOutcome.BlockNoSoul: return L.T("strip_no_soul");
                case BoneStripOutcome.BlockReadOnly: return L.T("strip_readonly");
                case BoneStripOutcome.BlockNoSlot: return L.F("strip_no_slot", slotName ?? "");
                case BoneStripOutcome.BlockNoInventory: return L.T("strip_no_player");
                case BoneStripOutcome.BlockNoSpace: return L.T("strip_no_space");
            }
            return "";
        }

        // 剥离成功提示（魂骨已退回背包）
        public static string SuccessMessage(string slotName, int year)
        {
            return L.F("strip_done_bag", slotName ?? "", year);
        }

        // 退包物品构造失败 / AddItem 失败时的提示：魂骨仍保留在槽位
        public static string AbortMessage()
        {
            return L.T("strip_incomplete");
        }
    }

    public static class BoneItemText
    {
        // 空来源（新剥离的魂骨 dd_bone_src 为空）返回空串，
        // 避免物品 Tooltip 渲染出难看的空“来源：”行
        public static string SourceLine(string source)
        {
            if (source == null) return "";
            string s = source.Trim();
            return s.Length == 0 ? "" : L.F("bone_tip_src", s);
        }
    }
}
