using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // 魂骨物品视觉（名字）重建纯规则（「魂骨跨重登视觉回模板」修复，债⑪ 同族）：
    // 名字口径与历史生成点内联逐字对齐（裸数字年份、禁千分位、特殊增益段只在有定义时追加），
    // 全部无 Unity 依赖，供 xUnit 离线真值表与 SoulBone.TryRebuildItemVisual（Unity 组装层）共用。
    // 部位中文名走 SoulBoneRules.SlotName 单源（含 L.T 本地化），特殊增益名走 BoneSpecial.Get(...).Name 单源。
    // 禁止在此文件引入 UnityEngine / Valheim 类型（Core 项目硬约束）。
    public static class BoneVisualRules
    {
        // 名字基干：「魂骨·<部位>·<年>年」。年份必须是裸数字（dev/regression.ps1 断言「魂骨·右腿骨」子串，
        // 且历史生成点即裸数字），禁改千分位。部位名不存在时 SoulBoneRules.SlotName 原样回传 slot。
        public static string BaseName(string slot, int year)
        {
            return "魂骨·" + SoulBoneRules.SlotName(slot) + "·" + year + "年";
        }

        // 完整显示名 = 基干 +（特殊增益有定义 ? "·" + 名称 : ""）。
        // 特殊增益名直接取 def.Name（与历史 SoulBone.DisplayName 逐字一致，不走 L 的英文分支，避免行为变更）。
        public static string DisplayName(string slot, int year, string affix)
        {
            string name = BaseName(slot, year);
            var def = BoneSpecial.Get(affix);
            if (def != null) name += "·" + def.Name;
            return name;
        }

        // 幂等判定：当前显示名已等于目标名 → 无需重建（生成时已定制 / 上次载入已重建）。
        // 名字不同（模板默认「魂骨」/ 换部位 / 换年份 / 特殊增益变化 / 空名）都需重建；
        // string.Equals 对 null 安全：目标名恒非空，null/空名 → 不相等 → 重建。
        public static bool NeedsNameRebuild(string currentName, string slot, int year, string affix)
        {
            return !string.Equals(currentName, DisplayName(slot, year, affix), StringComparison.Ordinal);
        }

        // 年份键可用性判定（视觉重建门禁，R1）：魂骨 codec 对「缺键 / 空白 / 非数字 / <=0」一律静默回落 10000
        // （SoulSaveCodec.TryReadBoneItemData），若照读出的 Year 重建，会把假年份「10000年」显示给玩家。
        // 故重建前必须自己确认「存档里真有一个可用年份值」。本判定只读不写、不改 codec 语义（改 codec 会波及
        // 融合链 SkillSystem.AbsorbBone 与 IsBoneItem，属行为面扩大，须另立拍板）。
        public static bool HasUsableYearKey(IDictionary<string, string> customData)
        {
            if (customData == null) return false;
            string raw;
            if (!customData.TryGetValue(SoulSaveCodec.KeyBoneYear, out raw)) return false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            int year;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out year) && year > 0;
        }
    }
}
