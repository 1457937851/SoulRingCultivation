using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 批 C P5（2026-12-11 下拉统一 · 百科全书 §4.4 建议 5）：**「根层 dmg_scale」与「效果块 scale」互指文案单源**。
    //
    // 为什么需要它：这两个旋钮**刻意分开**（C4 拍板「伤害纯效果块内配置」），但玩家的真实误读是
    // 「我改了根层伤害，为什么技能不疼 / 我改了块内倍率，为什么总和不对」——因为它们不是同一个 wire，
    // 改一个**不会同步另一个**。所以两处行尾各留一句互指，让作者在任一处都看得见「还有另一处」。
    //
    // 为什么放 Core：面板进不了 xUnit 进程 ⇒ 文案若只写在面板里，「删掉互指句」这种回归没有测试能拦；
    // 放这里后文案是可断言的常量（互指关系用 Contains 双向断言），面板只负责在对应行旁调 BuildHintRow。
    // ============================================================================================

    /// <summary>两个伤害倍率旋钮的互指提示（单源；面板禁另写一份字面量）。</summary>
    public static class SkillForgeFieldCrossRef
    {
        /// <summary>
        /// 基础卡根层 <c>dmg_scale</c> 行尾：指向效果块的「满档伤害倍率」。
        /// <para>措辞要点：①「两处旋钮」②「改一处不会同步另一处」③「新技能请配在效果块」——三点缺一就又会误导。</para>
        /// </summary>
        public const string RootDmgScale =
            "根层「伤害」与效果块的「满档伤害倍率」是两处旋钮：改一处不会同步另一处（新技能的伤害请配在效果块里）";

        /// <summary>
        /// 效果块 <c>effect.damage.scale</c> 行尾（存量根层倍率 = 1 的常态）：说明本块倍率的真实口径。
        /// </summary>
        public const string BlockDmgScaleDefault =
            "「满档伤害倍率」＝本块倍率；最终伤害 = 本块倍率 × 环系数（装在第几环就按第几环缩放）；"
            + "根层「伤害」是另一处旋钮，默认 1.0 = 不叠加";

        /// <summary>
        /// 效果块 <c>effect.damage.scale</c> 行尾（存量根层倍率 ≠ 1 的 legacy 技能）：两处相乘，点明不是同一个旋钮。
        /// </summary>
        public const string BlockDmgScaleLegacyRoot =
            "「满档伤害倍率」＝本块倍率（与根层遗留的「技能伤害系数」相乘，两者不是同一个旋钮）";

        /// <summary>按「根层倍率是否 legacy（≠1）」挑效果块那句互指文案。</summary>
        public static string BlockDmgScale(bool legacyRoot)
        {
            return legacyRoot ? BlockDmgScaleLegacyRoot : BlockDmgScaleDefault;
        }

        /// <summary>
        /// 两处文案是否确实互指（根层句必须提到「效果块」、效果块句必须提到「根层」）。
        /// <para>「互指」不是修辞要求：只写一侧就等于没写——作者只会看到他先点开的那一处。</para>
        /// </summary>
        public static bool IsMutual(string rootText, string blockText)
        {
            if (string.IsNullOrEmpty(rootText) || string.IsNullOrEmpty(blockText)) return false;
            return rootText.IndexOf("效果块", StringComparison.Ordinal) >= 0
                   && blockText.IndexOf("根层", StringComparison.Ordinal) >= 0;
        }
    }
}
