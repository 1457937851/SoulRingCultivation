using System;

namespace DouluoDalu
{
    // 魂环物品视觉重建纯规则（「跨重登琥珀化」修复，D-1 丢档波延伸缺陷）：
    // 名称口径与生成点单源对齐（未封存=裸数字、封存=YearText 千分位），全部无 Unity 依赖，
    // 供 xUnit 离线真值表与 SoulRing.TryRebuildItemVisual（Unity 组装层）共用。
    // 禁止在此文件引入 UnityEngine / Valheim 类型（Core 项目硬约束）。
    public static class RingVisualRules
    {
        // 未封存环显示名：与掉落路径（SoulRing.DropRingItem 既有口径）一致，裸数字无千分位。
        public static string RawRingName(int year)
        {
            return "魂环·" + year + "年";
        }

        // 封存环显示名：与封存路径（SoulRing.TryPackageGroundRing 既有口径）一致（MonsterScalingRules.YearText 千分位）。
        public static string SealedRingName(int year)
        {
            return "封存魂环·" + MonsterScalingRules.YearText(year, false);
        }

        public static string DisplayName(int year, bool isSealed)
        {
            return isSealed ? SealedRingName(year) : RawRingName(year);
        }

        // 幂等判定：当前显示名已等于目标名 → 无需重建（生成时已定制 / 上次载入已重建）。
        // 名字不同（模板默认「魂环」/ 旧口径千分位 / 空名）才需要重建；
        // string.Equals 对 null 安全：目标名恒非空，null/空名 → 不相等 → 重建（无需额外短路分支）。
        public static bool NeedsNameRebuild(string currentName, int year, bool isSealed)
        {
            return !string.Equals(currentName, DisplayName(year, isSealed), StringComparison.Ordinal);
        }
    }
}
