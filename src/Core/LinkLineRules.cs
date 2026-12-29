using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B 波 · B3：**生命链接绿色连线（DdLinkLine）的米制口径与生命期判据单源**（纯数字 + 纯函数，零 Unity）。
    //
    // 为什么需要这一只 Core 文件：
    //   · 机制本来完整（`ally_damage_share` 分摊链路早已落地），缺的是「玩家能看见自己被链接」的表现；
    //     表现层的两个老坑都在**口径**上而不是在渲染 API 上——
    //       ① 宽度吃表现行 VfxScale ⇒ 同一招换个人物尺寸就变宽（visual4 ④ 的「白板」根因，见 LineStreakFxRules）；
    //       ② alpha 起手 1.0 ⇒ legacy 粒子片元 2× 加色直接过曝（尘 2026-12-05 拍板「alpha ≤ 0.35」）。
    //   · 一次性光带（DdLineStreakVfx）不能拿来做链接：它固定长度、单向、播完自销毁；
    //     链接要的是「两点之间持续跟随的两端拉伸」，所以另起 DdLinkLine，但**网格与材质仍复用 ProcAssets**
    //     （GetOrCreateLineRibbonMesh / GetRangeWireMaterial），宽度换算也复用 LineStreakFxRules.RibbonMeshFullWidth，
    //     不新增第三份网格全宽常量。
    //
    // 本文件**只放**可以离线真跑的东西：米宽、alpha、端点高度、条数上限、呼吸曲线、
    // 以及「这条线该不该继续画」的生命期纯函数。渲染与 Transform 摆位全在宿主 src/LinkLineVfx.cs。
    // ============================================================================================

    /// <summary>生命链接连线（<c>DdLinkLine</c>）的长度/透明度口径与生命期判据：纯数字与纯函数，零 Unity。</summary>
    public static class LinkLineRules
    {
        /// <summary>
        /// 连线横向世界宽度（米，**固定**，不吃表现行 VfxScale）：0.06m。
        /// 取 0.06 的理由：链接是「常驻细线」而不是「一次性剑气」——线光带（0.18m）在同屏 8 条时会糊成一片绿幕，
        /// 0.06m 在 12~16m 的链接半径上读作「一根看得见但不挡视线的绿丝」。
        /// </summary>
        public const float WidthMeters = 0.06f;

        /// <summary>连线宽度合法区间下限（米）：低于它几乎不可见（端内 1080p 上 &lt;2px）。</summary>
        public const float WidthMinMeters = 0.04f;

        /// <summary>连线宽度合法区间上限（米）：高于它又回到「绿幕/白板」，与 LineStreakFxRules 同族纪律。</summary>
        public const float WidthMaxMeters = 0.12f;

        /// <summary>
        /// 呼吸基线 alpha（0~1）：**起点**而不是峰值。0.30 起手已经不刺眼，
        /// 再叠加一次 2× 加色混合后仍是「淡绿丝」，符合尘 2026-12-05「alpha ≤ 0.35」口径。
        /// </summary>
        public const float AlphaStart = 0.30f;

        /// <summary>呼吸峰值 alpha：与尘拍板上限 0.35 同值（<see cref="AlphaStart"/> ≤ 本值 ≤ 0.35 由常量锁钉住）。</summary>
        public const float AlphaMax = 0.35f;

        /// <summary>
        /// 端点高度（米，自角色脚底竖直上抬）：1.15m ≈ 胸口。
        /// 与生命链接 RPC 结算时用的「胸口挂点」同高，端内读起来才像「从胸口连出去」。
        /// </summary>
        public const float EndpointHeightMeters = 1.15f;

        /// <summary>
        /// 同屏最多画几条线：8。超出只画最早的 8 条，其余**不画也不报错**（链接本身照旧生效）。
        /// 上限存在的原因：每人一次施法就能连 8 人，多人混战里 30+ 条线纯属视觉噪音。
        /// </summary>
        public const int MaxLines = 8;

        /// <summary>呼吸周期（秒）：1.6s 一次宽/亮起伏，慢到不抢注意力，快过「像是卡住了」的直觉。</summary>
        public const float PulsePeriodSeconds = 1.6f;

        /// <summary>宽度呼吸振幅（相对值，±15%）：只做手感，不为让玩家数清像素。</summary>
        public const float PulseWidthAmplitude = 0.15f;

        /// <summary>连线主色（#4DFF8A：偏青的荧光绿，与 <see cref="ColorR"/>/<see cref="ColorG"/>/<see cref="ColorB"/> 同源）。</summary>
        public const string ColorHex = "#4DFF8A";

        /// <summary>主色 R 分量（= 0x4D / 255）。</summary>
        public const float ColorR = 0x4D / 255f;

        /// <summary>主色 G 分量（= 0xFF / 255）。</summary>
        public const float ColorG = 0xFF / 255f;

        /// <summary>主色 B 分量（= 0x8A / 255）。</summary>
        public const float ColorB = 0x8A / 255f;

        /// <summary>
        /// 两端重合的容差（米）：比这更短就当作「没有方向」直接摘线，
        /// 否则 <c>Quaternion.LookRotation</c> 会拿到零向量并报警/摆成随机朝向。
        /// </summary>
        public const float MinSegmentLengthMeters = 0.05f;

        /// <summary>连线宽度是否在拍板区间内（纯函数；NaN 一律 false）。</summary>
        public static bool IsWidthInBand(float widthMeters)
        {
            if (float.IsNaN(widthMeters)) return false;
            return widthMeters >= WidthMinMeters && widthMeters <= WidthMaxMeters;
        }

        /// <summary>alpha 是否守拍板上限（含 0；NaN/负数一律 false）。</summary>
        public static bool IsAlphaInBand(float alpha)
        {
            if (float.IsNaN(alpha)) return false;
            return alpha >= 0f && alpha <= AlphaMax;
        }

        /// <summary>
        /// 目标米宽 → 线带网格 localScale.x/y。
        /// **转调** <see cref="LineStreakFxRules.MeshScaleFor"/>：网格横向全宽（±0.45）只有一个单源常量，
        /// 任何人改网格几何都必须连带该常量，本函数不另抄一份。
        /// </summary>
        public static float MeshScaleFor(float widthMeters)
        {
            return LineStreakFxRules.MeshScaleFor(widthMeters);
        }

        /// <summary>
        /// 呼吸宽度倍率（× 基准 localScale）：1 + 0.15·sin(2πt/1.6)。
        /// 非法输入（NaN/∞）回 1.0（＝不呼吸），绝不把 NaN 写进 Transform。
        /// </summary>
        public static float WidthScaleAt(float elapsedSeconds)
        {
            if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds)) return 1f;
            return 1f + PulseWidthAmplitude * MathF.Sin(Phase(elapsedSeconds));
        }

        /// <summary>
        /// 呼吸 alpha：在 [<see cref="AlphaStart"/>, <see cref="AlphaMax"/>] 之间正弦往返（中值出发）。
        /// 非法输入回 <see cref="AlphaStart"/>（＝最淡的合法值），永不越过 <see cref="AlphaMax"/>。
        /// </summary>
        public static float AlphaAt(float elapsedSeconds)
        {
            if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds)) return AlphaStart;
            float mid = (AlphaStart + AlphaMax) * 0.5f;
            float half = (AlphaMax - AlphaStart) * 0.5f;
            float alpha = mid + half * MathF.Sin(Phase(elapsedSeconds));
            // 正弦值域已在 [-1,1]，这里的钳制只为兜住浮点舍入（保证 AlphaAt 恒 ≤ AlphaMax，常量锁依赖该性质）
            if (alpha > AlphaMax) return AlphaMax;
            if (alpha < AlphaStart) return AlphaStart;
            return alpha;
        }

        /// <summary>
        /// **这条线该不该继续画**（生命期判据唯一实现：施法端与受术端共用，禁第二套判据）。
        /// 四条断线条件与 <see cref="AllyDamageShareRuntime"/> 的账本/分摊口径逐条对应：
        ///   ① 到期（<paramref name="now"/> ≥ <paramref name="expireAt"/>）——受术端该值直接取自账本 <c>LinkRecord.ExpireAt</c>；
        ///   ② 保护者（施法者）死亡；
        ///   ③ 队友死亡 / 双方任意一方开了 PvP / 出半径——全部转调 <see cref="AllyDamageShareRules.IsEligibleAlly"/>，
        ///      与伤害分摊用的是同一个谓词（这里绝不重写一遍「距离 &gt; 半径」）。
        /// </summary>
        public static bool ShouldKeepLine(
            bool protectorPvpEnabled,
            bool protectorDead,
            bool allyPvpEnabled,
            bool allyDead,
            float distanceMeters,
            float radiusMeters,
            float now,
            float expireAt)
        {
            if (float.IsNaN(now) || float.IsNaN(expireAt)) return false;
            if (float.IsInfinity(now) || float.IsInfinity(expireAt)) return false;
            if (now >= expireAt) return false;
            if (protectorDead) return false;
            return AllyDamageShareRules.IsEligibleAlly(protectorPvpEnabled, allyPvpEnabled, allyDead, distanceMeters, radiusMeters);
        }

        /// <summary>
        /// 纯几何：两端点 → 中点 / 单位方向 / 长度。
        /// 返回 false 的三种情况（宿主一律摘线，不许拿半个结果去 LookRotation）：
        /// 入参含 NaN/∞、两点重合（长度 &lt; <see cref="MinSegmentLengthMeters"/>）。
        /// </summary>
        public static bool TrySegment(DdVec3 a, DdVec3 b, out DdVec3 midPoint, out DdVec3 direction, out float lengthMeters)
        {
            midPoint = DdVec3.Zero;
            direction = new DdVec3(0f, 0f, 1f);
            lengthMeters = 0f;

            if (!IsFinite(a) || !IsFinite(b)) return false;

            DdVec3 delta = b - a;
            float length = delta.Length3D;
            if (float.IsNaN(length) || float.IsInfinity(length) || length < MinSegmentLengthMeters) return false;

            midPoint = a + delta * 0.5f;
            direction = delta * (1f / length);
            lengthMeters = length;
            return true;
        }

        /// <summary>
        /// 解析 <c>#RRGGBB</c>（可省 <c>#</c>）为 0~1 分量：仅供常量锁核对「颜色字面量 ↔ 分量常量」同源。
        /// 非法输入返回 false 并清零输出，不抛异常。
        /// </summary>
        public static bool TryParseHexColor(string hex, out float r, out float g, out float b)
        {
            r = 0f;
            g = 0f;
            b = 0f;
            if (string.IsNullOrEmpty(hex)) return false;

            string text = hex.Trim();
            if (text.Length > 0 && text[0] == '#') text = text.Substring(1);
            if (text.Length != 6) return false;

            if (!TryParseHexByte(text, 0, out int red)) return false;
            if (!TryParseHexByte(text, 2, out int green)) return false;
            if (!TryParseHexByte(text, 4, out int blue)) return false;

            r = red / 255f;
            g = green / 255f;
            b = blue / 255f;
            return true;
        }

        private static float Phase(float elapsedSeconds)
        {
            float period = PulsePeriodSeconds;
            float normal = elapsedSeconds - period * MathF.Floor(elapsedSeconds / period);
            return (2f * MathF.PI * normal) / period;
        }

        private static bool TryParseHexByte(string text, int start, out int value)
        {
            value = 0;
            for (int i = 0; i < 2; i++)
            {
                int digit = HexDigit(text[start + i]);
                if (digit < 0) return false;
                value = (value << 4) | digit;
            }
            return true;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        private static bool IsFinite(DdVec3 v)
        {
            return !float.IsNaN(v.X) && !float.IsInfinity(v.X)
                && !float.IsNaN(v.Y) && !float.IsInfinity(v.Y)
                && !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);
        }
    }
}
