using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m14「S03 邪骨恶灵真身剩余技能原版对齐」片 4（纯 Core，零 Unity / BepInEx / Harmony / Jotunn）
    //
    // 范围：S03 真身**左键「骨刺」**（CSV 行 `S03_A03`，原版 `bonemass_attack_punch` 的形态替身）补上
    //       **原版重拳（punch）的起手音**，即范式 C「演出对齐」在「近战无视觉载体」这一情形下的最小实现。
    //
    // 为什么只有音效、没有视觉：
    //   取证（`E:/tools/dd-backlog/boss-attack-inventory.md` §S03）——原版 punch 的演出资产是
    //   `start=[sfx_Bonemass_punch_start]` + `hit=[sfx_MudDestroyed, vfx_MudDestroyed(off)]`，
    //   其中命中视觉 `vfx_MudDestroyed` 在 prefab 上**是关着的（off）**，动画走角色 Animator（`randAnim=2`）。
    //   ⇒ 原版重拳本来就只是「挥拳动画 + 起手音 + 命中音」，没有任何可见特效预制体可克隆。
    //
    // 三条纪律：
    //   ① **只实例化、不改原版资产**：prefab 走 `ZNetScene.GetPrefab` 现取，实例上工作。
    //   ② **音量/音高/空间化保留原版作者设定**：不经 `SkillSounds.PlayPrefab`（那个会把 AudioSource 覆写成表值），
    //      走「staging 实例化 → 剥离联网/限时/震屏 → 激活」范式（与 m10 吐息演出同款）。
    //   ③ **门控在 Core**：`(soulId, skillId)` 表是唯一判据，宿主只问「该不该放、放哪个」（防两处各写）。
    //
    // 剥离名单**复用** `DragonBreathFxRules.CloneStrippedComponentNames`（`ZNetView`/`ZSyncTransform`/
    // `TimedDestruction`/`CamShaker`——一份「玩家侧演出实例该剥什么」的单源），本文件不抄第二份，
    // 避免「剥了没剥」两套口径。
    //
    // 未做的事（如实登记，非疏漏）：
    //   * **命中音 `sfx_MudDestroyed` 不接**：mod 没有「本次挥击命中帧」的钩子（伤害在 `Character.Damage`
    //     原版管线上结算，机制位/CSV 技都不回调宿主），起手即播命中音会造成「没打到也响」的假反馈。
    //     要做需另开命中钩子单。
    //   * **不走动画**：真身左手挥击动画由 CSV `anim_spec`（`skill_presentation.csv` 的 `S03_A03`）驱动，
    //     改动画 = 改四表真源，本波零 CSV 改动（红线）。
    // ============================================================================================

    /// <summary>一条「原版近战演出」登记项：哪个武魂的哪个技能，起手放哪个原版音效 prefab。</summary>
    public sealed class BossMeleeSfxEntry
    {
        public BossMeleeSfxEntry(string soulId, string skillId, string castSfxPrefab, string source)
        {
            SoulId = soulId ?? "";
            SkillId = skillId ?? "";
            CastSfxPrefab = castSfxPrefab ?? "";
            Source = source ?? "";
        }

        /// <summary>武魂 id（Ordinal 精确匹配，不折叠大小写）。</summary>
        public string SoulId { get; }

        /// <summary>CSV 技能 id（真身左/右键或槽位挂的那一行）。</summary>
        public string SkillId { get; }

        /// <summary>起手音 prefab 名（原版资产名，禁手改大小写）。</summary>
        public string CastSfxPrefab { get; }

        /// <summary>取证来源（防「猜名」返工）。</summary>
        public string Source { get; }
    }

    /// <summary>
    /// 原版近战演出登记表（m14 S03 重拳）：`(soulId, skillId)` → 起手音 prefab。
    /// 纯表查询，无状态。
    /// </summary>
    public static class BossMeleeSfxRules
    {
        /// <summary>音效实例存活秒数（与 `SkillSounds.PlayPrefab` 的 4s 同口径；到期由安全销毁收尾）。</summary>
        public const float SfxLifetimeSeconds = 4f;

        private static readonly IReadOnlyList<BossMeleeSfxEntry> s_entries = new[]
        {
            new BossMeleeSfxEntry("S03", "S03_A03a", "sfx_Bonemass_punch_start",
                "boss-attack-inventory.md §S03（bonemass_attack_punch sharedFx.start）")
        };

        private static readonly Dictionary<string, BossMeleeSfxEntry> s_index = BuildIndex();

        private static Dictionary<string, BossMeleeSfxEntry> BuildIndex()
        {
            var map = new Dictionary<string, BossMeleeSfxEntry>(StringComparer.Ordinal);
            for (int i = 0; i < s_entries.Count; i++)
            {
                BossMeleeSfxEntry e = s_entries[i];
                if (string.IsNullOrEmpty(e.SoulId) || string.IsNullOrEmpty(e.SkillId)) continue;
                string key = KeyOf(e.SoulId, e.SkillId);
                if (!map.ContainsKey(key)) map[key] = e;
            }
            return map;
        }

        private static string KeyOf(string soulId, string skillId)
        {
            return (soulId ?? "").Trim() + "|" + (skillId ?? "").Trim();
        }

        /// <summary>登记表条目（只读；顺序即声明顺序，仅用于测试/文档遍历）。</summary>
        public static IReadOnlyList<BossMeleeSfxEntry> Entries { get { return s_entries; } }

        /// <summary>条目数。</summary>
        public static int Count { get { return s_entries.Count; } }

        /// <summary>
        /// 取该 (soulId, skillId) 的起手音 prefab；未登记返回空串（宿主据此跳过，不静默播放别名）。
        /// Ordinal 精确匹配 + 去首尾空白（不做大小写折叠：宁可「存档 id 不规范时不出声」，也不误伤借行武魂）。
        /// </summary>
        public static string CastSfxPrefabFor(string soulId, string skillId)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(skillId)) return "";
            BossMeleeSfxEntry e;
            return s_index.TryGetValue(KeyOf(soulId, skillId), out e) ? e.CastSfxPrefab : "";
        }

        /// <summary>本技能是否登记了原版近战演出（宿主门控唯一判据）。</summary>
        public static bool HasEntry(string soulId, string skillId)
        {
            return CastSfxPrefabFor(soulId, skillId).Length > 0;
        }
    }
}
