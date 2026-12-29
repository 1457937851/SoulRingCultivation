using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeUniqueSkillCatalog：20 条**独特技**（Q13：不开放修改 / 复制 / 导出）的显式清单 + 判定
    //
    // 依据：spec-forge-ui-w5-panel-2026-12-10.md §7 H10（实读定源）+ §8 复审（M2）
    //   清单来源（2+8+5+5 = 20，逐条实读，**禁谓词派生**——谓词版本会随数据漂移，且漏掉 handler 为空的行）：
    //     W15 矿物系 2：A06a 矿脉震击 / A07a 矿物精华
    //     W16 天工系 8：A01a 无台制作 / A03a 天工造物 / A04a 省材建造 / A05a 夺天巧技
    //                  A06a 超限锻造 / A07a 匠神附体 / A08a 工坊领域 / A10a 修复
    //     W17 种植系 5：A02a 熟练种植 / A03a 丰收领域 / A04a 批量种植 / A07a 简易种植 / A09a 藤蔓墙
    //     W22 食疗系 5：A01a 血肉肠羹 / A02a 耐力酥点 / A03a 回魂炖菜 / A04a 瞬回灵饮 / A05a 爆发战饮
    //   为何不能谓词派生（本片审察钉死）：
    //     · special_handler 非空 = 31 ≠ 20（含 W16_A08a 等 handler 为空的行）；
    //     · wuhun_id ∈ {W15,W16,W17,W22} 会误纳这些武魂的战斗技；
    //     · 设计 §37.2「26 不可造」= 20 独特 + W06×3 + W13×3 + W18 飞盾 − 工坊领域（Q13 后补）⇒ 26−7+1=20 自洽。
    //
    // 拦截点（片 5c 面板接线，本片只落判定面）：
    //   · 修改/保存：<see cref="ForgePermission.Evaluate(bool,bool,bool,bool,string)"/> 源 skill_id 命中即拒；
    //   · 复制为自定义：复制**前**判源 id（新 id 是 dd_custom_，按新 id 判会漏）；
    //   · 导出分享码：同拦（Q13 不开放修改/复制涵盖导出）；
    //   · 左栏：只读标记（非隐藏——隐藏会改「共 X 条」计数与目录锁）。
    //
    // 铁律：显式字面锁 + 计数锁（禁谓词）；纯核心层零依赖；零 catch（Gate b 棘轮）。
    // ============================================================================================

    /// <summary>独特技清单（20 条，显式字面量；改清单必须同时改计数锁测试）。</summary>
    public static class ForgeUniqueSkillCatalog
    {
        /// <summary>拒绝原因本地化键（UI 经 L.T 落文案；与 ForgePermission 拒绝键同族）。</summary>
        public const string LockReasonKey = "forge_perm_unique_locked";

        /// <summary>清单条数（计数锁：与 <see cref="Ids"/> 实际条数互锁）。</summary>
        public const int Count = 20;

        /// <summary>20 条独特技 id（声明序：W15 → W16 → W17 → W22；禁重排与后缀变体）。</summary>
        public static readonly IReadOnlyList<string> Ids = new[]
        {
            // W15 矿物系（2）
            "W15_A06a", "W15_A07a",
            // W16 天工系（8）
            "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a",
            "W16_A06a", "W16_A07a", "W16_A08a", "W16_A10a",
            // W17 种植系（5）
            "W17_A02a", "W17_A03a", "W17_A04a", "W17_A07a", "W17_A09a",
            // W22 食疗系（5）
            "W22_A01a", "W22_A02a", "W22_A03a", "W22_A04a", "W22_A05a"
        };

        /// <summary>是否独特技（ordinal 精确匹配；null/空串一律 false）。</summary>
        public static bool IsUnique(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            for (int i = 0; i < Ids.Count; i++)
            {
                if (string.Equals(Ids[i], skillId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>拒绝原因（人话；面板与权限层共用这一句）。</summary>
        public static string LockReasonText()
        {
            return "这是独特技（内置限定机制），工坊不开放修改、复制与导出；其他技能仍可正常编辑";
        }
    }
}
