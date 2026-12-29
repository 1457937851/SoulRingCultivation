using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身 · (魂,键) 保留清单 Core 表（纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 真源（施工单 BA5）：
    //   · `spec-boss-truebody-v1.1.md` §2.1.1（(魂,键) 保留清单分派）／§2.3（保留机制位零改动保留）
    //   · `decision-supplement-n1n2.md` K-B1（Boss 槽键不全废）／K-B13（保留清单定稿）
    //
    // ★职责单一：本表只回答「哪只 Boss 的哪个槽键继续占键走机制位」（保留键）。
    //   「退役哪个键」的谓词是 `MonsterAttackTemplateRules.RetiresKey`（消费本表）；
    //   「用不用怪物池」的谓词是 `MonsterAttackTemplateRules.AppliesTo`（BA5 已放开 Boss）。
    //   两个谓词不得混用（规格 §2.1.1 拆门设计）。
    //
    // ★机制键名不在本表抄第二份字面量：槽上挂的 MechanicKey 唯一真源是
    //   `TrueBodyInputRules` 映射表（SlotMechanicKey），本表只登记 (魂,槽) 对，
    //   键名经 `MechanicKeyFor` 从映射表解析 ⇒ 映射表改名时本表自动跟随，零漂移。
    //
    // K-B13 定稿清单（8 个保留槽键）：
    //   S01 无／S02 槽1Z 召根／S03 槽1Z 召软泥＋槽2B 混召／S04 无（Y 飞行＋拍翼被动不占机制键）／
    //   S05 无／S06 槽2B 召虫＋槽3N 闪烁（槽5K 酸液关闭移左键，K-B10）／
    //   S07 槽1Z 陨石雨（含友方灰烬，K-B13 甲）＋槽3N 陨石天降（CD300s）／S08 槽3N 召触手。
    //   中键全 Boss 无机制保留 ⇒ no-op；其余槽键 no-op；兽侧不变（兽除左键外全退役＝兽波终态）。
    // ============================================================================================

    /// <summary>一条「保留槽键」：某只 Boss 的某个槽（1-6）继续占键走机制位（键＝魂号＋槽号，Ordinal）。</summary>
    public struct BossRetainedMechanicKey
    {
        /// <summary>魂号（`S01`…`S08`）。</summary>
        public readonly string Soul;

        /// <summary>槽号（1-6，与 `TrueBodyInputRules.SlotBinding` 同口径）。</summary>
        public readonly int Slot;

        public BossRetainedMechanicKey(string soul, int slot)
        {
            Soul = soul;
            Slot = slot;
        }
    }

    /// <summary>
    /// Boss 保留机制键清单（K-B13 定稿，规格 §2.1.1）。**只有 8 条**（逐魂逐槽见类头注释）。
    /// <para>消费方：`MonsterAttackTemplateRules.RetiresKey`（退役门谓词 B）——
    /// Boss 槽键 ∈ 本表 ⇒ RetiresKey=false（照旧走 `CastMonsterMechanic` 机制路由）；
    /// ∉ 本表 ⇒ RetiresKey=true（静默 no-op 零消耗）。左键恒不退役（轮播）；中键恒退役。</para>
    /// <para>**兽侧零波及**：本表只含 S 系；兽的退役口径（除左键外全退役）由 RetiresKey 的
    /// 非 Boss 分支承担，与兽波终态逐字一致，不读本表。</para>
    /// </summary>
    public static class BossRetainedMechanicKeys
    {
        // K-B13 定稿（2026-12-19 早，尘「推荐来」＝采纳监工倾向甲＋S03 无异议）。
        // 顺序按魂号＋槽号稳定排列；条目数 8 由 OB-02 快照锁钉死。
        private static readonly BossRetainedMechanicKey[] s_entries =
        {
            new BossRetainedMechanicKey("S02", 1),   // 召根 S02_summon（TentaRoot×15 友方）
            new BossRetainedMechanicKey("S03", 1),   // 召软泥 S03_summon（纯友方召唤）
            new BossRetainedMechanicKey("S03", 2),   // 混召 S03_mixsummon（Skeleton/Blob 逐只随机）
            new BossRetainedMechanicKey("S06", 2),   // 召虫 S06_summon（伴生酸域）
            new BossRetainedMechanicKey("S06", 3),   // 闪烁 S06_teleport（纯位移零载荷）
            new BossRetainedMechanicKey("S07", 1),   // 陨石雨 S07_obstacle（含每波伴生 2 只友方 Charred）
            new BossRetainedMechanicKey("S07", 3),   // 陨石天降 S07_meteor（CD300s，两步操作）
            new BossRetainedMechanicKey("S08", 3),   // 召触手 S08_summon（Tendril×9 友方）
        };

        /// <summary>清单全量（只读视图；OB-02 快照锁消费）。</summary>
        public static IReadOnlyList<BossRetainedMechanicKey> Entries => s_entries;

        /// <summary>条目数（K-B13 定稿＝8）。</summary>
        public static int Count => s_entries.Length;

        /// <summary>
        /// (魂,槽) 是否在保留清单。魂 id 大小写敏感（Ordinal，与 AppliesTo/映射表同口径）；
        /// null/空白/未知魂/越界槽一律 false。槽号口径 1-6（与 SlotBinding 一致）。
        /// </summary>
        public static bool IsRetained(string soulId, int slot)
        {
            if (string.IsNullOrWhiteSpace(soulId)) return false;
            if (slot < 1 || slot > TrueBodyInputRules.MonsterSlotCount) return false;
            string id = soulId.Trim();
            for (int i = 0; i < s_entries.Length; i++)
            {
                if (s_entries[i].Slot == slot
                    && string.Equals(s_entries[i].Soul, id, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>某只 Boss 的保留槽号列表（升序；无保留 ⇒ 空列表，永不为 null）。</summary>
        public static IReadOnlyList<int> RetainedSlotsFor(string soulId)
        {
            var slots = new List<int>();
            if (string.IsNullOrWhiteSpace(soulId)) return slots;
            string id = soulId.Trim();
            for (int i = 0; i < s_entries.Length; i++)
            {
                if (string.Equals(s_entries[i].Soul, id, StringComparison.Ordinal)) slots.Add(s_entries[i].Slot);
            }
            slots.Sort();
            return slots;
        }

        /// <summary>
        /// 保留槽上挂的机制键名（唯一真源＝映射表 `TrueBodyInputRules.SlotMechanicKey`，本表不抄字面量）；
        /// 非保留槽 / 未映射 / 槽上非机制位 ⇒ null。
        /// </summary>
        public static string MechanicKeyFor(string soulId, int slot)
        {
            if (!IsRetained(soulId, slot)) return null;
            return TrueBodyInputRules.SlotMechanicKey(soulId, slot);
        }

        /// <summary>
        /// 机制键名是不是该 Boss 的保留键（BA8，T-B08 退役标记用）：按魂把保留槽上的机制键名
        /// （<see cref="MechanicKeyFor"/>＝映射表单源）逐个比对，Ordinal 精确匹配。
        /// 未知魂 / 空键 / 非保留机制键 ⇒ false。
        /// </summary>
        public static bool IsRetainedKey(string soulId, string mechanicKey)
        {
            if (string.IsNullOrWhiteSpace(soulId) || string.IsNullOrWhiteSpace(mechanicKey)) return false;
            string key = mechanicKey.Trim();
            var slots = RetainedSlotsFor(soulId);
            for (int i = 0; i < slots.Count; i++)
            {
                string k = MechanicKeyFor(soulId, slots[i]);
                if (!string.IsNullOrEmpty(k) && string.Equals(k, key, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}