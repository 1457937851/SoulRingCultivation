using System;

namespace DouluoDalu
{
    // 身周魂环「落回脚下」常驻态（地面环带）的径向带宽预算真源：纯静态、零 UnityEngine/BepInEx 依赖，离线可测。
    //
    // 唯一真源（设计稿 .scratch/ring-ground-visual/design.md §2.2/§2.3/§2.4/§6.2）：
    //   - 常驻环带贴图带心恒定 GroundBandCenterNorm = 0.90（单位盘按 1/0.90 放大 → 传入半径即世界带心半径）；
    //   - 带宽只在「桶半宽 w」上动：世界带宽 W = 2·w·R / 0.90，故 w = W目标·0.90 / (2·R_max,b)
    //     （取该桶内最大环半径反算，保证同桶全环都不越预算）；
    //   - 4 桶分桶：桶 0 i=0 / 桶 1 i<=2 / 桶 2 i<=5 / 桶 3 i>=6（桶宽随半径递减，抵消 R 放大的带宽）；
    //   - 8.8cm 方案（尘精修 2 拍板「圈不变，先试宽带」）：W目标 0.088m → w = 0.08800 / 0.06092 / 0.04168 / 0.02850
    //     （桶 3 被预算②钳住，不按目标反算，见 HalfWidthOf）。
    //
    // 带宽选型的两轮取舍（写清楚为什么变过，防止后人以为 7.5cm 才是「设计值」）：
    //   7.5cm（精修 1）最小草地缝 28.0mm，桶 3 texel 只比 8.8cm 差 27.6 vs 29.2；
    //   8.8cm（精修 2）最小缝只剩 16.6mm（i=4/i=5，带:缝 ≈ 5.3:1），有复现工单 10「地面一坨」的风险。
    //   尘看过 7.5cm 端内效果后拍板「先试宽带」——所以本类默认值现在是 8.8cm，
    //   退回 7.5cm 只需要把 TargetWorldBandWidthMeters 与 HalfWidthOf 四个值同步改回（预算断言会同步报警）。
    //
    // 三条硬预算（本类把「先算后写」变成 CI 红绿灯；tests/SoulRingGroundBandRulesTests.cs 9 环全遍历锁定）：
    //   ① 贴图外缘：0.90 + w_b < 0.995（贴图 1024² 的可见上限，防裁到盘边）；
    //   ② 世界外缘：(0.90 + w_b)·R / 0.90 <= 1.29m（常驻盘直径上限预算，8.8cm 下余量只剩 0.4mm）；
    //   ③ 草地缝：next_neighbor_gap = 0.10 − (W_i + W_i+1)/2 >= 0.015m（最小 16.6mm，留 1.6mm 余量）。
    //
    // 同名语义两处各写是本仓三大断环根因之一：SoulRingVisual.GroundRingBucketOf / GroundHalfWidth 一律
    // 转发到本类，Unity 层不得再各写一份桶宽表；桶内最大环半径也由 PersistentRadius 派生，不再硬编码第二份半径表。
    //
    // 量纲护栏（返修 D1 事故根因；精修 1/2 重构后仍适用）：贴图上的径向尺寸一律「先按 texel 定义」，再按桶换算回 nu
    // （TexelThicknessToNu：8.8cm 下桶 0 每 nu=45.1 texel、桶 3 每 nu=14.6 texel，同一 texel 厚度在桶的 nu 值相差 3.1 倍）。
    // 若把 nu 量直接当成「带内局部 / 归一化形状空间」的量用，就会像 D1 那样把像素宽度悄打成固定倍数（曾是 0.44，现在是半跨距）。
    // 精修 1 删掉了旧 96 扇区铭文带（其 m=(nu-0.40)/0.44 量纲桥随之退役）；精修 2 又把双细线+剑刺+底板换成实心主环+圆节点；
    // 精修 3 换成「串珠的绳」（24 圆润胶囊节点 + 0.24nu 软绳带）；精修 4（尘换参考图为日式 AR 魔法阵、尖刺回归）
    // 再换成「32 锐星芒/鸢尾饰 + 8 大锚 + 双平行 2texel 锐线」，阶次语言从四次超椭圆改回线性 |u|+|v| 菱形/三角。
    // 但「径向边宽按 texel 定（TexelThicknessToNu）」与「进归一化圆形空间再除径向半长（BandEdgeSoftnessNormalized）」这两级台阶原封不动，
    // 故仍由单测 + 源码锁双钉。切向尺寸按角度定义：r=0.90 处 1° = 8.04 texel，与桶无关，不需要逐桶换算。
    public static class SoulRingGroundBandRules
    {
        // 常驻环带带心归一化纹理半径：必须与 SoulRingVisual.GroundBandCenterNorm 同值（0.90，红线项，本单不改）。
        public const float BandCenterNorm = 0.90f;
        // 4 桶（与 GroundRingBucketOf 的分桶数一致）
        public const int BucketCount = 4;
        // 常驻态环数上限：i=0..8（R=0.45m..1.25m，逐环 gap=0.10m）
        public const int RingCount = 9;
        // 8.8cm 方案（尘 2026 精修 2 拍板「先试宽带」）的目标世界带宽（米）：桶 0/1/2 的最大环恰好打满该值；
        // 桶 3 打不满 —— 它被「世界外缘 ≤ 1.29m」钳住，取 w=0.02850（W=79.2mm），详见 HalfWidthOf。
        public const float TargetWorldBandWidthMeters = 0.088f;
        // 预算①'：世界带宽硬顶（米）——0.088m 是设计稿 §2.4「8.8cm 备选方案」的边界，超此即属越界放大
        public const float MaxWorldBandWidthMeters = 0.088f;
        // 预算①：贴图外缘上限（r >= 0.995 严格归零）
        public const float TextureOuterLimitNorm = 0.995f;
        // 预算②：世界外缘上限（米）
        public const float WorldOuterRadiusBudgetMeters = 1.29f;
        // 预算③：相邻环草地缝下限（米）。8.8cm 方案下最小缝 0.0166m（i=4/i=5），下限取 0.015 留 1.6mm 余量；
        // 7.5cm 时代这个下限是 0.025（最小缝 28.0mm）——改宽带换来的必然权衡，端内重点看是否「地面一坨」。
        public const float MinGrassGapMeters = 0.015f;
        // 断言容差（米）：吸收 float 单精度与 5 位小数桶宽的舍入
        public const float ToleranceMeters = 0.0001f;
        // 单位盘半径 1.0 对应贴图半径 1.0 → 1024² 贴图径向 512 texel / 单位半径
        public const float TexelsPerTextureUnit = 512f;

        // 环序 → 桶（桶 0：i<=0 / 桶 1：i<=2 / 桶 2：i<=5 / 桶 3：i>=6；负索引钳到桶 0）
        public static int BucketOf(int ringIndex)
        {
            if (ringIndex <= 0) return 0;
            if (ringIndex <= 2) return 1;
            if (ringIndex <= 5) return 2;
            return 3;
        }

        // 桶索引钳位（越界语义显式定义，配合 HalfWidthOf 的 D4 返修）：任何 int 桶索引都钳回最近合法桶 0..3，
        // 既不返回 0 宽度（会让贴图退化成空带、把调用方 bug 静默吃掉），也不抛异常（渲染路径不容忍崩溃）。
        public static int ClampBucket(int bucket)
        {
            if (bucket < 0) return 0;
            if (bucket >= BucketCount) return BucketCount - 1;
            return bucket;
        }

        // 桶 → 环带归一化半宽 w（带心两侧各 w；世界带宽 = 2w·R/0.90）。
        // 数值 = W目标 0.088 × 0.90 / (2 × 桶内最大环半径)，见文件头算式；5 位小数即贴图分辨率下的精度上限。
        // 桶 3 例外：不按目标反算（0.03168），而是被世界外缘钉子钳到 0.02850
        //   （0.03168 时 (0.90+0.03168)×1.25/0.90 = 1.294m > 1.29m 预算；取 0.02850 → 1.2896m，余量 0.4mm）。
        // 越界桶语义：bucket < 0 → 桶 0 的 0.08800；bucket >= 4 → 桶 3 的 0.02850（钳位，见 ClampBucket）。
        public static float HalfWidthOf(int bucket)
        {
            switch (ClampBucket(bucket))
            {
                case 0: return 0.08800f;
                case 1: return 0.06092f;
                case 2: return 0.04168f;
                default: return 0.02850f;
            }
        }

        // 常驻环半径（米）：与 SoulRingOrbitTimeline 的常驻半径常量同源，不另写一份
        public static float PersistentRadius(int ringIndex)
        {
            int i = ringIndex < 0 ? 0 : ringIndex;
            return SoulRingOrbitTimeline.PersistentRadiusBaseMeters
                 + i * SoulRingOrbitTimeline.PersistentRadiusStepMeters;
        }

        // 桶内最大环序（桶 0→i=0 / 桶 1→i=2 / 桶 2→i=5 / 桶 3→i=8）：桶分界真源，也是三条预算的瓶颈环来源。
        // 桶宽反算 w = W目标·0.90/(2·R_max,b) 里的 R_max,b 就取本方法的环序，不另抄一份半径表。
        public static int BucketMaxRingIndex(int bucket)
        {
            switch (ClampBucket(bucket))
            {
                case 0: return 0;
                case 1: return 2;
                case 2: return 5;
                default: return RingCount - 1;
            }
        }

        // 桶内最大环半径（米）：由 PersistentRadius 派生（i=0/2/5/8 → 0.45/0.65/0.95/1.25m）。
        // 曾经这里硬编码了第二份半径表（死代码且与时间轴常量各写一遍），现改为派生，半径只有一个真源。
        public static float BucketMaxRadius(int bucket)
        {
            return PersistentRadius(BucketMaxRingIndex(bucket));
        }

        // 世界带宽（米）：W = 2w·R/0.90
        public static float WorldBandWidth(float halfWidth, float radiusMeters)
        {
            return 2f * halfWidth * radiusMeters / BandCenterNorm;
        }

        // 世界外缘（米）：(0.90 + w)·R / 0.90 —— 环带最外沿落到世界的半径
        public static float WorldOuterEdge(float halfWidth, float radiusMeters)
        {
            return (BandCenterNorm + halfWidth) * radiusMeters / BandCenterNorm;
        }

        // 贴图外缘（归一化）：0.90 + w，须 < TextureOuterLimitNorm
        public static float TextureOuterEdge(float halfWidth)
        {
            return BandCenterNorm + halfWidth;
        }

        // 单个环序在自身桶宽下的世界带宽（米）
        public static float PersistentWorldBandWidth(int ringIndex)
        {
            return WorldBandWidth(HalfWidthOf(BucketOf(ringIndex)), PersistentRadius(ringIndex));
        }

        // 单个环序的环带世界外缘（米）
        public static float PersistentWorldOuterEdge(int ringIndex)
        {
            return WorldOuterEdge(HalfWidthOf(BucketOf(ringIndex)), PersistentRadius(ringIndex));
        }

        // 相邻两环的草地缝（米）：0.10 − (W_i + W_i+1)/2；带外索引返回 RingStepMeters（无相邻环即整段为缝）
        public static float NeighborGrassGap(int ringIndex)
        {
            if (ringIndex < 0 || ringIndex >= RingCount - 1) return SoulRingOrbitTimeline.PersistentRadiusStepMeters;
            float wSelf = PersistentWorldBandWidth(ringIndex);
            float wNext = PersistentWorldBandWidth(ringIndex + 1);
            return SoulRingOrbitTimeline.PersistentRadiusStepMeters - (wSelf + wNext) * 0.5f;
        }

        // 1 nu（带内归一化径向单位）= 多少 texel：半带宽 w 对应 512·w texel（桶 0 = 38.4、桶 3 = 13.8）。
        // 层厚按 texel 定义再换算 nu，取代旧「k = w(桶0)/w(桶)」线性经验补偿（那是近似值、不是精确解）。
        public static float TexelsPerNu(int bucket)
        {
            return TexelsPerTextureUnit * HalfWidthOf(bucket);
        }

        // texel 厚度 → nu 厚度（层厚先按 texel 定义、再按桶换算，保证各桶贴图像素宽度一致不被 mipmap 抹平）。
        // 语义（显式，D4 返修一并定义）：thicknessTexels <= 0 返回 0（防负厚度反相成负笔画）。
        // 除数恒为 14.59~45.06 texel/nu（桶 3 最薄、HalfWidthOf 已钳位到 0.02850）→ 不可能除零，旧 1e-4 兜底分支已删（那是测不到的死分支）。
        public static float TexelThicknessToNu(float thicknessTexels, int bucket)
        {
            if (thicknessTexels <= 0f) return 0f;
            return thicknessTexels / TexelsPerNu(bucket);
        }

        // 角向 texel 密度：槽心 r=0.90 处周长 = 2π·0.90·512 = 2895.3 texel，÷360 = 8.0425 texel/度。
        // 与桶无关（4 桶的槽心半径相同）——所以切向尺寸用角度定义时不需要逐桶换算，这条是「径向要换算、切向不要」的根据。
        public const float AngularTexelsPerDegree = 8.0425f;

        // 角向 texel 宽度 → 半角（度）：细针/点列等「按 texel 定义宽度」的角向元素用它换算。
        public static float AngularTexelWidthToDegrees(float widthTexels)
        {
            if (widthTexels <= 0f) return 0f;
            return widthTexels / AngularTexelsPerDegree;
        }

        // 归一化形状空间的边宽：texel → nu（按桶）→ 归一化（÷半跨距）。
        // 大菱形/剑刺都在「u = nu / 径向半长、v = 弧度 / 切向半角」的归一化空间里做 SDF，
        // 想让边宽在各桶都恒为同样的 texel 数，就必须把 nu 边宽再除一次半跨距——
        // 漏除就是 D1 同类台阶：1.6 texel 的柔边会被压成 1.6×半跨距 = 1.18 texel（圆节点半长 0.74）/ 0.64 texel（旧剑刺 0.40），
        // 即柔边被缩到 1/0.74 ~ 1/0.40，四个桶全变硬像素锯齿。
        public static float BandEdgeSoftnessNormalized(float edgeTexels, float halfSpanNu, int bucket)
        {
            if (halfSpanNu <= 0f) return 0f;
            return TexelThicknessToNu(edgeTexels, bucket) / halfSpanNu;
        }

        // ---------- 图案密度真源（精修 4：尘新参考图「日式 AR 魔法阵·尖锐四芒星/鸢尾饰密排」的硬契约） ----------
        // 演变线：精修 1（96 扇区 → 8 底板/8 菱形/4 剑刺，20 元素）
        //       → 精修 2（实心宽主环 + 8 圆节点，9 元素）
        //       → 精修 3（串珠的绳：24 圆润胶囊节点 + 8 三瓣花簇，带体退成细绳）
        //       → 精修 4（尖刺回归：32 锐星芒/鸢尾饰 + 8 大锚，双平行 2texel 锐线夹饰件）。
        // 精修 4 的核心比例：星芒主体径向 1.20 nu（±0.60），贯穿径向长针再跨 −0.40..+0.96（1.36 nu ≈ 带宽 68%）
        //   → 剪影锋利、长针纵向贯通整个带宽并捅向外护边（精修 3 的「节点/绳 5:1 串珠比」随软绳带一起退役）。
        // 两档节奏：32 颗锐星芒（11.25°）+ 8 个大锚（45°，更大更亮）。45° = 4 × 11.25°，
        //   故大锚**正落在每第 4 颗星上**（不是精修 3 那样的半格错位）——读作「四颗一组的重音」，两档节奏不打架。
        // 密度随半径桶递进（桶是半径桶、不是年份档，颜色仍由 MonsterYear 决定、纹样不做年份差异化）：
        //   桶 0 = 护边 + 双平行锐线 + 32 星芒（小环，细节看不清，保持干净）；
        //   桶 1 += 点列 + 3 条 hairline + 三角齿；桶 2 += 切向横臂（四芒星）；桶 3 += 8 大锚（只在最大的环上放）。
        public const int StarCount = 32;         // 锐星芒个数（11.25° 均布）
        public const int AnchorCount = 8;        // 大锚个数（45° 均布，仅桶 3；45° = 4×11.25° → 落在每第 4 颗星上）
        // 角向节距（度）：星芒 11.25° / 大锚 45°。
        // 硬契约：每个饰件族的「角向最远触达」（SoulRingVisual.GroundStarReachDeg / GroundStarBarReachDeg /
        //   GroundAnchorReachDeg）必须 ≤ 对应半节距，否则相邻饰件互相切角或需多节点合成。
        //   半节距：星芒 5.625°（reach 3.60 / bar 4.30，均 < 5.625 ✓）、大锚 22.5°（reach 7.00 ✓）。
        //   该前提由 tests/SoulRingGroundBandRulesTests.cs 用本常量反向锁住（reach 超限立刻红）。
        public const float StarPitchDegrees = 11.25f;
        public const float StarHalfPitchDegrees = 5.625f;
        public const float AnchorPitchDegrees = 45f;

        // ---------- 常驻 glow 加色层参数（设计稿 .scratch/ring-ground-visual/design.md §4 变体二） ----------
        // rim 必须与带宽心同值（BandCenterNorm = 0.90）：地面盘按 1/0.90 放大，rim=0.90 才落在世界带心；
        //   若沿用面纹 0.778，会落在 0.778/0.90 = 0.864R（偏内 13.6%），肉眼读成「双锐线里侧多出一条亮线」。
        public const float GroundGlowPeak = 0.12f;               // 纹理峰值（与面纹同语义强度）
        public const float GroundGlowSigmaPerHalfWidth = 0.25f;  // σ_b = 0.25·w_b（世界半高 ≈ 0.125·带宽）
        public const float GroundGlowSigmaFloorNorm = 0.0078f;   // σ 下限 = 512² 下 2 texel（桶 3 的 0.007125 被抬到它，防 mip1 洗掉）

        // 常驻 glow 的高斯 σ（归一化纹理半径）：max(0.25·w_b, 0.0078)
        public static float GroundGlowSigma(int bucket)
        {
            float s = GroundGlowSigmaPerHalfWidth * HalfWidthOf(bucket);
            return s < GroundGlowSigmaFloorNorm ? GroundGlowSigmaFloorNorm : s;
        }

        // 常驻 glow 的硬切半径：带外沿 0.90 + w_b（带外直接归零，绝不外溢成光晕裙；与面纹 r>=0.820 同纪律）
        public static float GroundGlowHardCut(int bucket)
        {
            return BandCenterNorm + HalfWidthOf(bucket);
        }
    }
}
