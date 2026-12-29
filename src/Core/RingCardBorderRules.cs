using System;

namespace DouluoDalu
{
    // ================================================================================================
    // 技能页 9 详情卡边框色（mp-ui-relayout T4′b · J2/Y3 尘拍）：万年档边框可读性提亮下限。
    //   照 ZoneCircleRules.FortuneOuterFloor*（D14+Q6 先例，src/Core/ZoneCircleRules.cs:238-273）范式：
    //     · 唯一颜色真源仍是 MonsterYearColorRules.RingBodyRgb（S19 六档本体色，本表不另存色表）；
    //     · 其余五档逐位等于本体色（零观感变化）；
    //     · 只有万年档（MonsterScalingRules.RingTierIndex(year) == 3，本体墨黑 #09060F 在暗底不可读）
    //       按「每通道 max(本体色, 下限)」抬到暗紫灰下限（只提亮不改相，只增不减）；
    //     · year <= 0（空槽 / 无关联魂环）返回 false 且 r=g=b=0 —— 调用方必须走 J3 灰卡灰边，
    //       禁把 0 传进 RingBodyRgb（0 落 tier0 E0EDFF 十年近白，会把空槽画成十年环＝比错色更坏的假信息）。
    //   数值沿用 Q6 的暗紫灰三通道（0.36 / 0.28 / 0.50）；与 ZoneCircleRules 独立成常量（卡边框与外圈环
    //   可分别端内目检调值，不互相耦合）。视图层禁硬编码色值，一律经本类取 RGB（禁视图层 new Color 色字面量）。
    //   离线锁：tests/RingCardBorderRulesTests.cs（五档逐位等于本体 / 万年逐通道 max / 自证本体暗于下限 / year<=0 守卫）。
    // ================================================================================================
    public static class RingCardBorderRules
    {
        /// <summary>万年档的 RingTierIndex（MonsterScalingRules.RingTierIndex：10000 ≤ year &lt; 100000）。</summary>
        public const int ReadableTierIndex = 3;

        /// <summary>
        /// 万年档详情卡边框提亮下限（J2/Y3 尘拍：万年本体墨黑不可读，暗底专用提亮暗紫灰，数值同 Q6 先例）。
        /// 只放宽「万年档边框」一处，其余五档原样用 RingBodyRgb。
        /// </summary>
        public const float CardBorderFloorR = 0.36f;
        public const float CardBorderFloorG = 0.28f;
        public const float CardBorderFloorB = 0.50f;

        /// <summary>
        /// 解析详情卡边框色：year &gt; 0 时走 <see cref="MonsterYearColorRules.RingBodyRgb"/>（六档本体色单源，
        /// 不复制色表）；万年档（tier 3）每通道取 max(本体色, 下限)；其余五档逐位等于本体色。
        /// year &lt;= 0（空槽 / 未知）返回 <c>false</c> 且 r=g=b=0（调用方走 J3 灰卡灰边，禁把 0 传进 RingBodyRgb）。
        /// </summary>
        public static bool TryCardBorderRgb(int year, out float r, out float g, out float b)
        {
            if (year <= 0)
            {
                r = 0f;
                g = 0f;
                b = 0f;
                return false;
            }
            MonsterYearColorRules.RingBodyRgb(year, out r, out g, out b);
            if (MonsterScalingRules.RingTierIndex(year) == ReadableTierIndex)
            {
                if (r < CardBorderFloorR) r = CardBorderFloorR;
                if (g < CardBorderFloorG) g = CardBorderFloorG;
                if (b < CardBorderFloorB) b = CardBorderFloorB;
            }
            return true;
        }
    }
}
