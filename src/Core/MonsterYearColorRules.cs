using System;
using System.Globalization;

namespace DouluoDalu
{
    // 六档年份配色单源（S19 ③，2026-12-17 尘拍板「怪物头顶的 xxx 年限字体颜色应该要和他掉落的魂环颜色一致」）：
    //   唯一真源 = 魂环本体色（原 MonsterYear.RingBodyColor 的六组浮点，逐字搬入本表作单源）。
    //   消费方：① 魂环本体（MonsterYear.RingBodyColor 从本表取）；
    //           ② 头顶年份文字（MonsterYear.HudTierColor 保留函数壳、转调 RingBodyColor）；
    //           ③ 地面悬浮年份标签（RingItemVisual → HudTierColor，同上）；
    //           ④ 地面掉落物悬浮名（GroundLootHoverFormatter.TierHex → 本表 RingBodyHex）。
    //   背包图标 TierColor 其余五档有意独立不动；百万年档已按 2026-12-24 尘拍板改古铜金亮色变体 (0.85, 0.63, 0.28)
    //   （保 #A96F16 色相，见 src/MonsterYear.cs::TierColor）；
    //   光晕 RingGlowColor 六档独立一套，但百万年档光晕亮线已按 2026-12-24 尘拍板改 #FFD86B（见 src/MonsterYear.cs）。
    //   2026-12-24 尘拍板：百万年档本体色改「古铜金」#A96F16（RGB 169,111,22），全局生效（头顶字/悬浮名/魂环本体/
    //   角色面板/祭坛环塔全走本表，alpha 沿用原 0.95）。
    //   档位边界复用 MonsterScalingRules.RingTierIndex（100 / 1000 / 10000 / 100000 / 1000000）。
    //   ⚠ 可读性风险：万年档本体是墨黑 #09060F，头顶墨黑字在暗背景上可能难读（旧代码明写「万年不再用近黑」就是为可读性）；
    //   尘拍板要一致 ⇒ 按字面执行，端内验收单列「万年怪头顶字可读性」再定要不要加描边/亮度下限。
    public static class MonsterYearColorRules
    {
        // 六档本体色（RGB 0..1 + Alpha），索引 = MonsterScalingRules.RingTierIndex：
        // 0 十年 冷玉白 / 1 百年 正黄 / 2 千年 正紫 / 3 万年 墨黑 / 4 十万年 正深红 / 5 百万年 古铜金（#A96F16）
        private static readonly float[] BodyR = { 0.88f, 0.96f, 0.58f, 0.035f, 0.88f, 0.663f };
        private static readonly float[] BodyG = { 0.93f, 0.80f, 0.10f, 0.022f, 0.02f, 0.435f };
        private static readonly float[] BodyB = { 1.00f, 0.10f, 0.80f, 0.060f, 0.03f, 0.086f };
        private static readonly float[] BodyA = { 0.92f, 0.94f, 0.95f, 0.96f, 0.96f, 0.95f };

        public static void RingBodyRgba(int year, out float r, out float g, out float b, out float a)
        {
            int tier = MonsterScalingRules.RingTierIndex(year);
            r = BodyR[tier];
            g = BodyG[tier];
            b = BodyB[tier];
            a = BodyA[tier];
        }

        public static void RingBodyRgb(int year, out float r, out float g, out float b)
        {
            RingBodyRgba(year, out r, out g, out b, out _);
        }

        // 本体色 hex（与 Unity ColorUtility.ToHtmlStringRGB 同一舍入口径：Color→Color32 四舍五入到偶数）
        public static string RingBodyHex(int year)
        {
            RingBodyRgb(year, out float r, out float g, out float b);
            return Hex(r) + Hex(g) + Hex(b);
        }

        private static string Hex(float v)
        {
            double scaled = Math.Clamp((double)v, 0.0, 1.0) * 255.0;
            int i = (int)Math.Round(scaled, MidpointRounding.ToEven);
            if (i < 0) i = 0;
            if (i > 255) i = 255;
            return i.ToString("X2", CultureInfo.InvariantCulture);
        }
    }
}
