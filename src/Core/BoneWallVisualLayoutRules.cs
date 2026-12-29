using System;

namespace DouluoDalu
{
    /// <summary>
    /// 骨墙骨件拼装件的「长轴目标朝向」（G6a）。
    /// 原版骨件 prefab 的网格长轴在哪一根轴上由 prefab 自身决定（本项目离线取不到）——
    /// 所以代码不在表里硬写欧拉角，而是**先量再对齐**：
    /// <see cref="BoneWallVisualLayoutRules.ResolveLongestAxisIndex"/> 量出最长轴，
    /// 再由 <see cref="BoneWallVisualLayoutRules.ResolveAxisFix"/> 给出把这根轴转到目标方向所需的 90° 修正。
    /// </summary>
    public enum BoneWallVisualAxisMode
    {
        /// <summary>不改朝向：件怎么长就怎么摆（头骨这类近等轴件）。</summary>
        Natural = 0,

        /// <summary>长轴转成水平（沿骨墙宽度 X）：底座骨列 / 中层骨列。</summary>
        Horizontal = 1,

        /// <summary>长轴转成竖直（沿 Y）：骨柱 / 骨刺点缀。</summary>
        Vertical = 2
    }

    /// <summary>
    /// 把骨件长轴转到目标方向所需的那一次 90° 修正（G6a，纯枚举不碰 Unity）。
    /// 与 <see cref="BoneWallVisualLayoutRules.ResolveAxisFix"/> 一一对应，Unity 侧只做
    /// 「枚举 → <c>Quaternion</c>」的翻译（<c>src/BoneWallRuntime.cs</c> 的 <c>AxisFixToRotation</c>）。
    /// </summary>
    public enum BoneWallVisualAxisFix
    {
        /// <summary>不用转。</summary>
        None = 0,

        /// <summary>绕 Z 轴 +90°：X ↔ Y 互换（把长轴在 X 的件立起来，或把长轴在 Y 的件放平）。</summary>
        RollPlus90 = 1,

        /// <summary>绕 Y 轴 +90°：Z ↔ X 互换（把长轴在 Z 的件转成水平沿墙宽）。</summary>
        YawPlus90 = 2,

        /// <summary>绕 X 轴 −90°：Z → Y（把长轴在 Z 的件立起来）。</summary>
        PitchMinus90 = 3
    }

    /// <summary>
    /// 骨墙视觉的一件摆位（G6a）：**一个原版骨 prefab 的一次克隆 + 一个 holder 摆位**。
    /// 坐标是骨墙 prefab 的本地坐标（原点 = 墙体底面中心，+X = 墙宽方向，+Z = 墙厚方向）。
    /// <para>
    /// 刻意不带 Unity 类型（<c>Vector3</c>/<c>Quaternion</c>）：Core 项目零 UnityEngine 引用是硬约束，
    /// 而摆位表要能被离线 xUnit 直接断言（见 <c>tests/BoneWallVanillaVisualTests.cs</c>）。
    /// </para>
    /// </summary>
    public readonly struct BoneWallVisualPiece
    {
        /// <summary>原版 prefab 名（<c>VanillaAssetLookup.Resolve</c> 三级取件用；见 <see cref="BoneWallVisualLayoutRules.PrefabLargeBone"/> 一族）。</summary>
        public readonly string PrefabName;

        /// <summary>本地 X（米，+ = 墙宽右向）。</summary>
        public readonly float X;

        /// <summary>本地 Y（米，0 = 地面）。</summary>
        public readonly float Y;

        /// <summary>本地 Z（米，+ = 墙厚前向）。</summary>
        public readonly float Z;

        /// <summary>长轴目标朝向（量完再对齐，见 <see cref="BoneWallVisualAxisMode"/>）。</summary>
        public readonly BoneWallVisualAxisMode AxisMode;

        /// <summary>装饰性俯仰（度），叠在长轴修正之后。</summary>
        public readonly float PitchDegrees;

        /// <summary>装饰性偏航（度），叠在长轴修正之后。</summary>
        public readonly float YawDegrees;

        /// <summary>装饰性滚转（度），叠在长轴修正之后。</summary>
        public readonly float RollDegrees;

        /// <summary>这一件归一化后的**最长边目标长度**（米）：与 <see cref="BoneWallVisualLayoutRules.ResolvePieceFitScale"/> 配对使用。</summary>
        public readonly float TargetLongestMeters;

        /// <summary>true = 魂力染色（头骨冠），false = 骨色。</summary>
        public readonly bool SoulTint;

        public BoneWallVisualPiece(
            string prefabName,
            float x,
            float y,
            float z,
            BoneWallVisualAxisMode axisMode,
            float pitchDegrees,
            float yawDegrees,
            float rollDegrees,
            float targetLongestMeters,
            bool soulTint)
        {
            PrefabName = prefabName;
            X = x;
            Y = y;
            Z = z;
            AxisMode = axisMode;
            PitchDegrees = pitchDegrees;
            YawDegrees = yawDegrees;
            RollDegrees = rollDegrees;
            TargetLongestMeters = targetLongestMeters;
            SoulTint = soulTint;
        }
    }

    /// <summary>
    /// 物理骨墙（`special_handler = spawn_obstacle`，B10 / B28）的**视觉拼装**纯规则（G6a）。
    ///
    /// <para>
    /// <b>为什么要这一层</b>：骨墙外形从「代码自拼几何体」改成「原版骨件拼装」后，摆位表如果散落在
    /// Unity 侧代码里，端内调尺寸就得改运行时逻辑、也没法离线断言「拼装件确实填满碰撞盒」。
    /// 这里把**尺寸口径与摆位**收成一张纯数据表 + 三个纯函数，Unity 侧只负责
    /// 「量克隆体的包围盒 → 调这里算缩放/朝向 → 摆 holder」。
    /// </para>
    ///
    /// <para>
    /// <b>尺寸单源</b>：<see cref="BoneLongestMeters"/> / <see cref="SkullLongestMeters"/> 是**目标米数**（不是相对倍率）——
    /// 克隆后量一次包围盒，把最长边归一到目标米数（端内只需调这两个常量）。归一化而非固定倍率的理由：
    /// 原版件模型尺度各版本可能不同，固定倍率会把「墙」写成「一排米粒」或「一排柱子」。
    /// </para>
    ///
    /// <para>
    /// <b>端内实测标定（2026-12-04 第 1 轮端内确认，块 C 资产表）</b>：<c>LargeBone</c> ≈ 1.0–1.3m 长骨（棒/股骨状，
    /// spawn 默认竖立）、<c>Skull1</c> ≈ 0.35–0.45m 小头骨、<c>Skull2</c> ≈ **2.5–3m 巨头骨**（缩到骨墙尺度需 scale≈0.14，
    /// 细节全丢 ⇒ **本表不用**）。这三个数就是下面两个目标米的标定依据。
    /// </para>
    ///
    /// <para>
    /// <b>第 1 轮端内 FAIL 的教训（面密度）</b>：初版 21 件是「5+4+3 根横骨交叠 + 2 斜撑 + 2 骨刺 + 5 颗 0.42 小头骨」，
    /// 端内实测面密度只有 ~40–50%、宽只到盒宽 70–80%（「骨栏」而非「墙」）。本轮按实测重排为
    /// **4 排 × 3 根 1.3m 端接横骨（每排覆盖 3.9m / 4.2m）+ 两端骨柱 ±2.0 + 骨刺 + 7 颗 0.55 头骨闭冠**，
    /// 并把「每排覆盖 ≥ 盒宽 90%」做成 xUnit 不变量（<c>Assembly_EveryRowSpansTheWallWidth</c>），
    /// 防止后人再把手感调回稀疏。
    /// </para>
    ///
    /// <para>
    /// <b>选材（§0.2 语义原则）</b>：骨墙只用骨件——<c>LargeBone</c>（长骨）+ <c>Skull1</c>（小头骨冠）。
    /// 石墙件不挪用（留作未来「石墙技能」皮肤候选）；<c>Skull2</c>（巨头骨）与 <c>HugeRoot1</c>（6–8m 巨根）
    /// 端内实测尺度不合骨墙，**不入表**。清单来自本地资产清单
    /// <c>valheim_Data/StreamingAssets/SoftRef/manifest_extended</c>：<c>Assets/world/Props/Bones/</c> 下**只有**
    /// <c>Skull1.prefab</c> / <c>Skull2.prefab</c> 两个 prefab（另两张 <c>darkland_skull1/2.mat</c>），
    /// 物品骨件 <c>Assets/GameElements/Items/misc/LargeBone.prefab</c>。
    /// </para>
    /// </summary>
    public static class BoneWallVisualLayoutRules
    {
        // ============================================================================================
        // ① 视觉填充参考值（只用于摆位；碰撞盒真源在 BoneWallRuntime.ConfigurePrefabComponents）
        // ============================================================================================

        /// <summary>视觉填充半宽（米）：与碰撞盒宽度 4.2 对齐。</summary>
        public const float WallHalfWidthMeters = 2.1f;

        /// <summary>视觉填充高度（米）：与碰撞盒高度 2.6 对齐。</summary>
        public const float WallHeightMeters = 2.6f;

        /// <summary>视觉填充半厚（米）：与碰撞盒深度 0.9 对齐。</summary>
        public const float WallHalfDepthMeters = 0.45f;

        // ============================================================================================
        // ② 尺寸目标（端内可调的唯一旋钮：把最长边归一到这些米数）
        // ============================================================================================

        /// <summary>
        /// 长骨（<c>LargeBone</c>）归一化后的最长边（米）：端内实测原件 ≈1.0–1.3m，取 1.3 = 原生尺寸上限（scale≈1，
        /// 不放大不糊）。一排 3 根端接 ⇒ 3.9m，覆盖盒宽 4.2m 的 93%。
        /// </summary>
        public const float BoneLongestMeters = 1.3f;

        /// <summary>头骨（<c>Skull1</c>）归一化后的最长边（米）：原件 ≈0.35–0.45m，取 0.55 让 7 颗闭冠（scale≈1.3）。</summary>
        public const float SkullLongestMeters = 0.55f;

        // ============================================================================================
        // ③ 选材清单（原版 prefab 名；注册名已端内实命）
        // ============================================================================================

        /// <summary>长骨：<c>Assets/GameElements/Items/misc/LargeBone.prefab</c>（物品骨件，单网格）。</summary>
        public const string PrefabLargeBone = "LargeBone";

        /// <summary>头骨 1：<c>Assets/world/Props/Bones/Skull1.prefab</c>（世界道具，小头骨，单网格）。</summary>
        public const string PrefabSkull1 = "Skull1";

        /// <summary>
        /// 头骨 2：<c>Assets/world/Props/Bones/Skull2.prefab</c>。**本表不用**——端内实测 ≈2.5–3m 巨头骨，
        /// 缩到 0.55 需 scale≈0.2（细节全丢），且会盖住整面墙；保留常量只为「已知骨件」判据与将来别的骨类皮肤。
        /// </summary>
        public const string PrefabSkull2 = "Skull2";

        /// <summary>
        /// 拼装件总数（4 排 × 3 根横骨 = 12 + 骨柱 2 + 骨刺 2 + 头骨冠 7）。
        /// 单独暴露给 Unity 侧与 xUnit 共用（两侧各写一份 = 断环根因）。
        /// </summary>
        public const int PieceCount = 23;

        /// <summary>主骨列排数（每排 <see cref="RowBonesPerRow"/> 根端接横骨）：面密度不变量按这个口径断言。</summary>
        public const int RowCount = 4;

        /// <summary>每排横骨根数：3 × <see cref="BoneLongestMeters"/> = 3.9m，覆盖 4.2m 盒宽的 93%。</summary>
        public const int RowBonesPerRow = 3;

        /// <summary>头骨冠件数：7 颗 × 0.55m ≈ 4.1m，横向闭冠。</summary>
        public const int CrownSkullCount = 7;

        // ============================================================================================
        // ④ 摆位表（4 排骨列 → 两端骨柱 → 骨刺 → 头骨冠）
        // ============================================================================================

        /// <summary>
        /// 生成摆位表（每次返回**新数组**：调用方随便改不会污染下一次，端内热调不会串味）。
        /// 表按「面密度优先」排布：每排 3 根 1.3m 横骨端接铺满墙宽，四排自下而上叠到 2.6m，
        /// 两端各一根竖骨柱收边，冠部 7 颗头骨闭冠。装饰角度只是初值：长轴对齐由 <see cref="ResolveAxisFix"/> 兜底。
        /// </summary>
        public static BoneWallVisualPiece[] BuildAssembly()
        {
            return new[]
            {
                // —— 第 1 排（贴地，z 靠后）：3 根 1.3m 横骨端接 ——
                Bone(PrefabLargeBone, -1.45f, 0.32f, -0.14f, BoneWallVisualAxisMode.Horizontal, 0f, 4f, 0f),
                Bone(PrefabLargeBone, 0.00f, 0.32f, -0.10f, BoneWallVisualAxisMode.Horizontal, 0f, -3f, 0f),
                Bone(PrefabLargeBone, 1.45f, 0.32f, -0.14f, BoneWallVisualAxisMode.Horizontal, 0f, 3f, 0f),

                // —— 第 2 排（z 靠前，与第 1 排错开厚度）——
                Bone(PrefabLargeBone, -1.45f, 0.90f, 0.14f, BoneWallVisualAxisMode.Horizontal, 0f, -5f, 0f),
                Bone(PrefabLargeBone, 0.00f, 0.90f, 0.10f, BoneWallVisualAxisMode.Horizontal, 0f, 4f, 0f),
                Bone(PrefabLargeBone, 1.45f, 0.90f, 0.14f, BoneWallVisualAxisMode.Horizontal, 0f, -4f, 0f),

                // —— 第 3 排 ——
                Bone(PrefabLargeBone, -1.45f, 1.46f, -0.12f, BoneWallVisualAxisMode.Horizontal, 0f, 6f, 0f),
                Bone(PrefabLargeBone, 0.00f, 1.46f, -0.08f, BoneWallVisualAxisMode.Horizontal, 0f, -5f, 0f),
                Bone(PrefabLargeBone, 1.45f, 1.46f, -0.12f, BoneWallVisualAxisMode.Horizontal, 0f, 5f, 0f),

                // —— 第 4 排（收顶，z 微前倾，把冠部托起来）——
                Bone(PrefabLargeBone, -1.45f, 1.94f, 0.10f, BoneWallVisualAxisMode.Horizontal, -4f, -6f, 0f),
                Bone(PrefabLargeBone, 0.00f, 1.94f, 0.14f, BoneWallVisualAxisMode.Horizontal, -3f, 4f, 0f),
                Bone(PrefabLargeBone, 1.45f, 1.94f, 0.10f, BoneWallVisualAxisMode.Horizontal, -4f, 6f, 0f),

                // —— 两端骨柱（竖骨收边，端内已定谳「两端竖立长骨」形态，柱位按实测拉到 ±2.0）——
                Bone(PrefabLargeBone, -2.00f, 1.30f, 0.00f, BoneWallVisualAxisMode.Vertical, 0f, 12f, 4f),
                Bone(PrefabLargeBone, 2.00f, 1.30f, 0.00f, BoneWallVisualAxisMode.Vertical, 0f, -12f, -4f),

                // —— 骨刺点缀（从第 4 排里探出的竖骨，打破横平竖直）——
                Bone(PrefabLargeBone, -0.72f, 1.95f, -0.02f, BoneWallVisualAxisMode.Vertical, 0f, 16f, 6f),
                Bone(PrefabLargeBone, 0.72f, 1.95f, -0.02f, BoneWallVisualAxisMode.Vertical, 0f, -16f, -6f),

                // —— 头骨冠（7 颗 Skull1 闭冠，魂力染色；横向 4.1m，只在中间两颗略高形成微拱）——
                Skull(PrefabSkull1, -1.77f, 2.26f, 0.00f, 14f),
                Skull(PrefabSkull1, -1.18f, 2.28f, -0.04f, 8f),
                Skull(PrefabSkull1, -0.59f, 2.30f, 0.02f, -4f),
                Skull(PrefabSkull1, 0.00f, 2.32f, -0.02f, 2f),
                Skull(PrefabSkull1, 0.59f, 2.30f, 0.02f, -6f),
                Skull(PrefabSkull1, 1.18f, 2.28f, -0.04f, 10f),
                Skull(PrefabSkull1, 1.77f, 2.26f, 0.00f, -14f)
            };
        }

        /// <summary>长骨一族的摆位（<see cref="BoneLongestMeters"/> 单源，避免每行各写一次目标米数）。</summary>
        private static BoneWallVisualPiece Bone(
            string prefabName, float x, float y, float z,
            BoneWallVisualAxisMode axisMode, float pitch, float yaw, float roll)
        {
            return new BoneWallVisualPiece(prefabName, x, y, z, axisMode, pitch, yaw, roll, BoneLongestMeters, false);
        }

        /// <summary>头骨一族的摆位（<see cref="SkullLongestMeters"/> 单源 + 恒魂力染色）。</summary>
        private static BoneWallVisualPiece Skull(string prefabName, float x, float y, float z, float yaw)
        {
            return new BoneWallVisualPiece(prefabName, x, y, z, BoneWallVisualAxisMode.Natural, 0f, yaw, 0f, SkullLongestMeters, true);
        }

        // ============================================================================================
        // ⑤ 纯函数：归一化缩放 + 长轴探测 + 长轴对齐（Unity 侧只做翻译）
        // ============================================================================================

        private const float MinMeasuredExtent = 1e-3f;

        /// <summary>
        /// 归一化缩放：把件的**最长边**缩到 <paramref name="targetLongestMeters"/>。
        /// 退化输入（非有限 / 量不出尺寸 / 目标非法）一律返回 <c>1f</c>（= 不缩放，保持原尺寸）——
        /// 宁可露出一根原尺寸骨件，也不产出 NaN 缩放（NaN 会让整个 holder 从渲染里消失，静默隐身）。
        /// </summary>
        public static float ResolvePieceFitScale(float sizeX, float sizeY, float sizeZ, float targetLongestMeters)
        {
            if (float.IsNaN(targetLongestMeters) || float.IsInfinity(targetLongestMeters) || targetLongestMeters <= 0f) return 1f;
            if (!IsFinite(sizeX) || !IsFinite(sizeY) || !IsFinite(sizeZ)) return 1f;

            float longest = Math.Max(Math.Abs(sizeX), Math.Max(Math.Abs(sizeY), Math.Abs(sizeZ)));
            if (longest <= MinMeasuredExtent) return 1f;
            return targetLongestMeters / longest;
        }

        /// <summary>
        /// 量出的最长边在哪根轴上：<c>0</c>=X、<c>1</c>=Y、<c>2</c>=Z。
        /// 并列时优先 Y（骨件的长轴更常见是「竖着的」Y；并列意味着这是个近等轴件，取谁都一样）。
        /// 非有限 / 全零 ⇒ 返回 <c>1</c>（同一条 Y 缺省），由调用方按「不改朝向」处理。
        /// </summary>
        public static int ResolveLongestAxisIndex(float sizeX, float sizeY, float sizeZ)
        {
            if (!IsFinite(sizeX) || !IsFinite(sizeY) || !IsFinite(sizeZ)) return 1;
            float ax = Math.Abs(sizeX), ay = Math.Abs(sizeY), az = Math.Abs(sizeZ);
            if (ay >= ax && ay >= az) return 1;
            if (ax >= az) return 0;
            return 2;
        }

        /// <summary>
        /// 求出「把最长轴转到 <paramref name="mode"/> 要求的方向」所需的那一次 90° 修正。
        /// <para>表（3 mode × 3 轴）：Horizontal 要长轴沿 X、Vertical 要长轴沿 Y、Natural 不转。</para>
        /// 未知枚举值按 Natural 处理（不抛，视觉退化但绝不空手）。
        /// </summary>
        public static BoneWallVisualAxisFix ResolveAxisFix(BoneWallVisualAxisMode mode, int longestAxisIndex)
        {
            if (mode == BoneWallVisualAxisMode.Natural) return BoneWallVisualAxisFix.None;

            if (mode == BoneWallVisualAxisMode.Horizontal)
            {
                // 长轴已在 X ⇒ 不动；在 Y ⇒ 绕 Z +90°（Y→X）；在 Z ⇒ 绕 Y +90°（Z→X）
                if (longestAxisIndex == 0) return BoneWallVisualAxisFix.None;
                if (longestAxisIndex == 1) return BoneWallVisualAxisFix.RollPlus90;
                return BoneWallVisualAxisFix.YawPlus90;
            }

            if (mode == BoneWallVisualAxisMode.Vertical)
            {
                // 长轴已在 Y ⇒ 不动；在 X ⇒ 绕 Z +90°（X→Y）；在 Z ⇒ 绕 X −90°（Z→Y）
                if (longestAxisIndex == 1) return BoneWallVisualAxisFix.None;
                if (longestAxisIndex == 0) return BoneWallVisualAxisFix.RollPlus90;
                return BoneWallVisualAxisFix.PitchMinus90;
            }

            return BoneWallVisualAxisFix.None;
        }

        /// <summary>拼装件是否只用了本次背书的原版骨件（防后人顺手塞一个石墙件/拼块进来）。</summary>
        public static bool IsKnownBonePrefab(string prefabName)
        {
            return string.Equals(prefabName, PrefabLargeBone, StringComparison.Ordinal)
                || string.Equals(prefabName, PrefabSkull1, StringComparison.Ordinal)
                || string.Equals(prefabName, PrefabSkull2, StringComparison.Ordinal);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
