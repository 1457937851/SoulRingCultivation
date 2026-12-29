using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // C 平衡批 C2（2026-12-14）· 工坊被动卡「暂锁」属性单源
    //
    // 与 ForgeFieldMetaTable.RetiredStatDropdownWires（**退役**：counter_attack 已不生效 ⇒ 永不开放）
    // 的区别：这里是**暂锁**（temporarily locked）——被动 proc 机制完成后会开放（登记池 G-2）。
    //
    // 为什么只锁 UI 面、不进 lint（spec-c-balance §3.2.2）：
    //   内置库对 1082 条跑全量 lint（SkillBaselineLibrary.ApplyLintAdmission），
    //   新黄码 ⇒ 内置黄 132 → 133；新红码 ⇒ W04_P06a 被整条拒载（灾难）。
    //   ⇒ 唯一安全落点 = 工坊编辑面（下拉摘除 + 存量只读 + 提示）；**费率/帽/积分/存档格式全不动**。
    //
    // 语义边界（防后人「修好心的 bug」）：
    //   · 值仍合法、仍计价（JSON 导入 / 旧档带 next_attack_pct 的定义照常加载、照常计费）；
    //   · 不可新增（下拉无此项）、不可改值（只读）、可删除（O-11=(a)）；
    //   · 内置 W04_P06 本身不受影响（内置卡只读面本来不编辑；复制面走本锁）。
    // ============================================================================================
    public static class PassiveLockedStatRules
    {
        /// <summary>
        /// 暂锁的被动属性 wire（下拉面摘除 + 存量行只读）。词表本体（<see cref="ForgeStatVocabulary.PassiveOptions"/>）
        /// **不动**：它还被 docs / 注释 / 词表总表引用，且值域仍是 35 合法键。
        /// </summary>
        public static readonly IReadOnlyList<string> LockedPassiveStatWires = new[]
        {
            "next_attack_pct"
        };

        /// <summary>该 wire 是否暂锁（单源；禁在面板/元数据表各写一份字面）。</summary>
        public static bool IsLockedStatWire(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return false;
            for (int i = 0; i < LockedPassiveStatWires.Count; i++)
            {
                if (string.Equals(LockedPassiveStatWires[i], wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 面板提示文案（O-8 裁定 = L-a 定稿）：「暂锁定：被动 proc 机制完成后开放」。
        /// 单源 = Localization 键 <c>forge_passive_stat_locked_hint</c>（zh/en 两份，中文≠英文）。
        /// </summary>
        public static string HintText
        {
            get { return L.T("forge_passive_stat_locked_hint"); }
        }
    }
}
