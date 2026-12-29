using System;

namespace DouluoDalu
{
    // ============================================================================================
    // visual4 ④：**施放时线光带（DdLineStreakVfx）的米制口径单源**。
    //
    // 为什么需要单独一只 Core 文件：
    //   · 端内（图 1/图 3 同批截图）那条「从玩家向前延伸、收成尖的亮白宽楔」实测定性 = 施放瞬间的
    //     线光带（line / dash 表现行的 DdLineStreakVfx）：网格是 ProcAssets.GetOrCreateLineRibbonMesh
    //     （横向菱形 + 竖向十字刃，z∈[0,1]），摆位在施法者胸高、沿 forward 拉长；
    //   · 它的宽度原先吃 `0.7f × vfxScale`（vfxScale = 表现行 VfxScale，钳 [0.5, 2.5]）
    //     ⇒ 宽度 = 0.35~1.75m 的整块白板，且同一招换个人物尺寸就变宽；
    //   · alpha 原先 `Lerp(1f, 0f, t)`，再乘 legacy 粒子片元的 2×
    //     ⇒ 起手就是过曝白（这正是「亮白」的来源）。
    // 本文件把「固定米宽 + alpha 上限」收敛成单源常量（纯数字，零 Unity），渲染层只消费。
    // ============================================================================================

    /// <summary>线光带（施放演出）口径：固定世界米宽 + alpha 上限。</summary>
    public static class LineStreakFxRules
    {
        /// <summary>
        /// 光带横向世界宽度（米，**固定**）：不再乘表现行 VfxScale。
        /// 取 0.18m 的理由：旧值 0.9 × 0.7 × vfxScale 在缺省 vfxScale=1 时是 0.63m，
        /// 端内读作「一块白板」；收窄到 0.18m 才能读成「一道剑气带走的光带」。
        /// </summary>
        public const float WidthMeters = 0.18f;

        /// <summary>
        /// 光带横向宽度的合法区间（米）：低于下限看不见、高于上限又回到白板（常量锁用它判回归）。
        /// </summary>
        public const float WidthMinMeters = 0.05f;

        /// <summary>光带横向宽度上限（米），配套 <see cref="WidthMinMeters"/>。</summary>
        public const float WidthMaxMeters = 0.30f;

        /// <summary>
        /// 线光带网格（ProcAssets.GetOrCreateLineRibbonMesh）的横向**全宽**（网格单位，= ±0.45）。
        /// 唯一换算因子：网格 localScale.x = 目标米宽 ÷ 本值。改动该网格的 ±0.45 必须同步本常量
        /// （源码锁 tests/RangeVfxCrescentIndicatorTests 钉同一条）。
        /// </summary>
        public const float RibbonMeshFullWidth = 0.9f;

        /// <summary>起手 alpha（0~1）：过曝白楔的根因是 1.0 起步，收到 0.32 后仍清晰但不再刺眼。</summary>
        public const float AlphaStart = 0.32f;

        /// <summary>收尾 alpha：线性淡出到 0。</summary>
        public const float AlphaEnd = 0f;

        /// <summary>alpha 拍板上限：尘 2026-12-05 口径「alpha ≤ 0.35」。</summary>
        public const float AlphaMax = 0.35f;

        /// <summary>光带宽度是否在拍板区间内（纯函数，供常量锁与改值时自检）。</summary>
        public static bool IsWidthInBand(float widthMeters)
        {
            return widthMeters >= WidthMinMeters && widthMeters <= WidthMaxMeters;
        }

        /// <summary>alpha 是否守拍板上限（含 0；负值/NaN 一律 false）。</summary>
        public static bool IsAlphaInBand(float alpha)
        {
            if (float.IsNaN(alpha)) return false;
            return alpha >= 0f && alpha <= AlphaMax;
        }

        /// <summary>目标米宽 → 线光带网格的 localScale.x/y（横向菱形全宽 = <see cref="RibbonMeshFullWidth"/>）。</summary>
        public static float MeshScaleFor(float widthMeters)
        {
            if (float.IsNaN(widthMeters) || widthMeters <= 0f) return 0f;
            return widthMeters / RibbonMeshFullWidth;
        }
    }
}
