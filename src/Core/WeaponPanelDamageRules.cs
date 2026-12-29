using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 器武魂「留包即可」波 · G 片 —— 属性面板「武魂武器面板伤害」的选源（纯 Core，零 Unity）。
    //
    // 旧口径（到 D 片为止）：`CraftingTabStatsView.ReadWeaponDamages` 只读 `Player.GetCurrentWeapon()`，
    // 再判它身上有没有 `dd_soulbound`。留包即可之后这条口径变成**误导**：
    // 玩家一旦换手普通铁剑（现在完全合法、且是常态），面板就显示「武魂武器面板伤害 0 / 未手持武魂武器」，
    // 而武魂加成照样全额生效（生效条件已改为背包有件）。玩家会以为武魂掉了。
    //
    // 新口径：按**背包**读 —— 背包里每一件「dd_soulbound + 手持类型」的件就是武魂武器，
    // 不看它此刻在不在手上。判定两要素各走既有单源，本类不新造谓词：
    //   · dd_soulbound  ⇒ 宿主用 `SkillSystem.IsSoulboundItem`（与施法门/HUD/光膜同一处）；
    //   · 手持类型       ⇒ `EquipDisciplineRules.IsHeldWeaponType`（含 Tool=19，排除护甲与盾）。
    //
    // 为什么把「选哪件」放在 Core 而不是宿主里写个循环：宿主 `CraftingTabStatsView` 是 Unity 层，
    // tests 工程只引用 Core ⇒ 写在那里的选源逻辑**无法离线验证**（只能源码锁字面）。放这里才能拿真值表钉住
    // 「护甲/盾不算」「非魂绑不算」「多件取最高」「全无 ⇒ 0」。宿主只负责把背包每件的三要素喂进来。
    // ============================================================================================

    /// <summary>
    /// 背包里一件候选物的面板伤害采样（宿主填，Core 判）。
    /// 刻意只三要素：Core 不认识 `ItemDrop.ItemData`（跨程序集会把 tests 工程拖进 Unity）。
    /// </summary>
    public struct PanelWeaponSample
    {
        /// <summary>`m_shared.m_damages.GetTotalDamage()`（与旧口径同式，面板显示的就是这个总面板值）。</summary>
        public float TotalDamage;
        /// <summary>是否带 `dd_soulbound`（宿主用 `SkillSystem.IsSoulboundItem` 填）。</summary>
        public bool Soulbound;
        /// <summary>是否是「手持武器/工具」类（宿主用 `EquipDisciplineRules.IsHeldWeaponType` 填）。</summary>
        public bool HandType;
    }

    /// <summary>属性面板「武魂武器面板伤害」选源（规格 §5-3）。</summary>
    public static class WeaponPanelDamageRules
    {
        /// <summary>
        /// 从背包全体样本里挑出武魂武器面板伤害：合格件 = 魂绑 **且** 手持类型；
        /// 多件时取**伤害最高**（正常一武魂只有一件，取最高只是给旧档/异常态一个确定性答案，不做平均值）。
        /// 无合格件 / 入参为 null ⇒ 0f（宿主据此回落「当前手持」，再不行就按 0 显示）。
        /// 纯函数：零状态、零分配、NaN/∞ 一律视为不合格（不让脏值把面板变成 NaN）。
        /// </summary>
        public static float SelectSoulWeaponDamage(IReadOnlyList<PanelWeaponSample> samples)
        {
            if (samples == null) return 0f;
            float best = 0f;
            for (int i = 0; i < samples.Count; i++)
            {
                PanelWeaponSample s = samples[i];
                if (!s.Soulbound || !s.HandType) continue;
                float d = s.TotalDamage;
                if (float.IsNaN(d) || float.IsInfinity(d)) continue;
                if (d > best) best = d;
            }
            return best;
        }
    }
}
