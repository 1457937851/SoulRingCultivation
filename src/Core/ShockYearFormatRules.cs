using System;
using System.Globalization;

namespace DouluoDalu
{
    // 角色面板「可吸收魂环」行（上限 / 动态可扛）的年份显示单源（2026-12-30 尘拍板，真源 .scratch/mp-shock-dynamic-cap/spec.md §3.7 / §3.9）：
    //   · 年份 ≥ 10000 转「万」（÷10000 保留 1 位，MidpointRounding.AwayFromZero）；数字段与单位段分离，
    //     便于视图层只给数字段染绿（#B8EBB8），单位段不拆开。
    //   · 阈值 ≥ 10000（与 GrowthRoutePreviewRules.BonusNumberText 同口径），**不复用** YearNumberText/FormatYear（那是 ≥ 100 万）。
    //   · 单源口径（防「150.0万 年」双单位）：单位段自带前导空格且把「万」与「年」连写 ——
    //     数字 + 单位 = 「423 年」/「150 万年」/「1.3 万年」；本地化键值里**不再写「年」字**，单位一律由本类给。
    public static class ShockYearFormatRules
    {
        public const int WanThreshold = 10000;

        public static bool IsWan(int year)
        {
            return year >= WanThreshold;
        }

        // 数字段（< 10000 原数；≥ 10000 除万后 0.#）。
        public static string NumberText(int year)
        {
            int y = year < 0 ? 0 : year;
            if (y >= WanThreshold)
            {
                double wan = Math.Round(y / 10000.0, 1, MidpointRounding.AwayFromZero);
                return wan.ToString("0.#", CultureInfo.InvariantCulture);
            }
            return y.ToString(CultureInfo.InvariantCulture);
        }

        // 单位段（含前导空格）：「 年」/「 万年」。
        public static string UnitText(int year)
        {
            int y = year < 0 ? 0 : year;
            return y >= WanThreshold ? " 万年" : " 年";
        }

        // 整段年份显示（`423 年` / `150 万年` / `1.3 万年`）。
        public static string Text(int year)
        {
            return NumberText(year) + UnitText(year);
        }

        // 上限/动态上限的 float 年份 → 显示用整数年：**一律向下取整**（2026-12-30 审察第 1 轮必须改）：
        //   · 样图 B/C 与 spec §3.7 代表例「槽 1 +50%」E = 423×1.5 = 634.5 显示 **634**（不是 635）；
        //   · 「当前可扛」被有效上限钳住时向上取整会多报 1 年——吸那一年必触发震荡（池小时还会震死），
        //     与 O-2(b)「临界年不可承受」同向：宁可少报，绝不虚报。
        // 非有限 / ≤ 0 ⇒ 0。
        public static int CapYearToInt(float year)
        {
            if (!float.IsFinite(year) || year <= 0f) return 0;
            return (int)Math.Floor((double)year);
        }
    }
}
