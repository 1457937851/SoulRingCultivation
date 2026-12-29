using System;

namespace DouluoDalu
{
    // 武魂祭坛「蓝化守护石＋六环」建模规则单源（纯常量/纯函数，零 UnityEngine / BepInEx / Jotunn 依赖，离线可测）。
    // 2026-12-24 尘拍板：祭坛中心模型改成 Valheim 原版「守护石」(guard_stone) 蓝化克隆，六环水平同轴套在守护石外，
    // 且全部环不高于守护石本身（石高 1.613m）；旧中心水晶（FormMeshes.Crystal）已整体删除。
    // 规格样图：.scratch/mp-altar-rings/guardstone-altar-preview.png + guardstone-altar-preview-notes.md。
    //
    // 口径：
    //   · 六档本体/光晕色全部取全局真源 MonsterYear.RingBodyColor / RingGlowColor（Unity 层取），本类不存任何环色值：
    //     2026-12-24 尘拍板全局百万年本体改古铜金 #A96F16、光晕亮线 #FFD86B ⇒ 祭坛不再需要专用白金，六档统一真源。
    //   · 几何表从下到上（索引 0..5）= 十年 → 百万年；按守护石高度重排（最高环顶 1.49 < 石高 1.613）。
    //   · 动效纯本地视觉（无 RPC、无存档字段）：绕中心 Y 轴自转（2026-12-25 尘拍板：每档独立转速、越往上越慢、各转各的不同步；同日选项 C 追加：相邻环转向正负交替，下标偶数 +、奇数 −，幅值仍严格递减 36/30/24/18/12/6 度/秒）+ 六环同相位轻微上下浮沉（浮沉相位/幅度不变）。
    public static class AltarRingTowerRules
    {
        public const int TierCount = 6;

        // 六档年代表值（索引 0=十年 … 5=百万年）
        public static readonly int[] TierYears = { 10, 100, 1000, 10000, 100000, 1000000 };

        // 环带中心半径 R(m)（自下而上递增，最上最大；同轴套在守护石外，不穿石身）
        public static readonly float[] RingRadii = { 0.58f, 0.64f, 0.70f, 0.77f, 0.84f, 0.92f };

        // 环心高度 y(m)（相对祭坛根节点；档距 0.26m）
        public static readonly float[] RingHeights = { 0.16f, 0.42f, 0.68f, 0.94f, 1.20f, 1.46f };

        // 环带竖向半高（m）：环顶 = 环心 + 半高；最高环顶 1.46 + 0.03 = 1.49 < 守护石高 1.613（含浮沉峰顶 1.505 仍 < 1.613）
        public const float RingBandHalfHeight = 0.03f;

        // 动效参数（纯本地视觉）
        // 2026-12-25 尘拍板：六档各自独立转速幅值（度/秒），从十年（最快）到百万年（最慢）严格递减、六档两两不等
        // ⇒ 各环转速不同、时间一长自然错开相位（不再统一 18°/s 同步旋转）。误差列等差 −6。
        // 本表只存「幅值」；实际转向由 SpinDirectionAt 按下标奇偶交替（选项 C：相邻环反向，参考角色身周魂环正负交替）。
        public static readonly float[] RingSpinDegreesPerSecond = { 36f, 30f, 24f, 18f, 12f, 6f };
        public const float BobAmplitude = 0.015f;
        public const float BobPeriodSeconds = 3f;

        // 魂环显示风格热切巡检周期（cfg [魂环] 显示风格切换后 ≤0.5s 生效；复用 SoulRingVisual.RefreshFaceStyleOnModel）
        public const float StyleRefreshIntervalSeconds = 0.5f;

        // 交互碰撞（2026-12-25 尘拍板）：改成原版守护石（guard_stone）同款碰撞——把原版
        // `guard_stone/new/default` 节点上的 MeshCollider 照抄到守护石视觉子物体 `altar_guardstone` 上
        // （同一个共享网格 sharedMesh、凸包 convex=true（复核原版 guard_stone prefab：其 MeshCollider 字段
        // m_Convex=True 是凸包，不是非凸）、非 trigger；节点 localScale 0.6 与原版同口径，
        // 见 AltarGuardstoneVisual.TryBuild）。环是纯视觉不参与交互。
        // 天然祭坛与自建祭坛的交互/放置碰撞都走这块凸包 MeshCollider（自建祭坛移除 clone 自带 Collider，
        // 见 JotunnItems.EnsureAltarPiece；凸包可被原版放置幽灵落位/ComputePenetration 正常处理）。
        // 原版 `guard_stone/PlayerBase` 的 SphereCollider(r=20) 是守护领域触发球，**不抄**。
        // 下列 BoxCollider 常量降级为「兜底盒」：仅当守护石 prefab 取件/构建失败（视觉里没有任何 Collider）
        // 时，BuildAltarVisuals 才退回旧盒子保证天然祭坛仍可悬停/按 E 交互。
        public const float FallbackColliderCenterY = 0.85f;
        public const float FallbackColliderSizeXZ = 1.3f;
        public const float FallbackColliderSizeY = 1.7f;

        // 点光源挂点
        public const float LightLocalY = 0.80f;

        // ---------- 守护石模型（Valheim 原版 guard_stone 蓝化克隆） ----------
        // 子物体名（DescribeState 的 model= 字段与端内查验锚点）
        public const string GuardstoneObjectName = "altar_guardstone";
        // 原版 prefab 名（运行时 ZNetScene.instance.GetPrefab("guard_stone") 可查）
        public const string GuardstonePrefabName = "guard_stone";
        // 原版守护石网格节点（guard_stone/new/default）的 localScale；本 mod 的守护石视觉子物体按同一缩放建出
        // （见 AltarGuardstoneVisual.TryBuild 逐级相乘读取），碰撞 MeshCollider 挂在这个节点上 ⇒ 与原版同大小同形状。
        public const float GuardstoneNodeScale = 0.6f;
        // 符文发光材质名特征（submesh 0 = Guardstone_OdenGlow_mat；其余按石身处理）
        public const string GuardstoneGlowMaterialToken = "OdenGlow";
        // 世界尺寸（prefab 节点 guard_stone/new/default localScale 0.6 × 网格包围盒；原点在底部）
        public const float GuardstoneHeight = 1.613f;
        public const float GuardstoneWidth = 1.031f;
        public const float GuardstoneDepth = 0.785f;

        // 石身蓝化基色（去色贴图按平均亮度归一化后乘该蓝；贴图不可读时退回落 _Color 乘此蓝）
        public const float StoneBlueR = 0.42f;
        public const float StoneBlueG = 0.62f;
        public const float StoneBlueB = 1.00f;

        // 符文发光蓝（_EmissionColor 参考值，分量过 1 提亮）
        public const float RuneEmissionR = 0.25f;
        public const float RuneEmissionG = 0.60f;
        public const float RuneEmissionB = 1.40f;

        // 祭坛点光（保留；位置改石身中部 y≈0.80，蓝色 (0.45, 0.85, 1.0)）
        public const float LightColorR = 0.45f;
        public const float LightColorG = 0.85f;
        public const float LightColorB = 1.00f;
        public const float LightRange = 8f;
        public const float NaturalLightIntensity = 1.4f;
        public const float PieceLightIntensity = 1.0f;

        public static int YearAt(int tierIndex)
        {
            return TierYears[tierIndex];
        }

        public static float RadiusAt(int tierIndex)
        {
            return RingRadii[tierIndex];
        }

        public static float HeightAt(int tierIndex)
        {
            return RingHeights[tierIndex];
        }

        // 六环同相位浮沉：当前时间相对基高的偏移（m）
        public static float BobOffsetAt(float timeSeconds)
        {
            return (float)(Math.Sin(timeSeconds * (2.0 * Math.PI / BobPeriodSeconds)) * BobAmplitude);
        }

        // 第 tierIndex 档环的自转角速度「幅值」（度/秒，恒为正）；越往上（index 越大）越慢
        public static float SpinDegreesPerSecondAt(int tierIndex)
        {
            return RingSpinDegreesPerSecond[tierIndex];
        }

        // 第 tierIndex 档环的转向（2026-12-25 选项 C：相邻环正负交替，下标偶数 +1、奇数 −1；tierIndex=0 十年为 +）
        public static int SpinDirectionAt(int tierIndex)
        {
            return (tierIndex % 2 == 0) ? 1 : -1;
        }

        // 第 tierIndex 档环绕 Y 轴自转角（带符号度数；elapsedSeconds 为相对环塔启动的累计时间，起点 0° 不跳变）
        // 方向 = SpinDirectionAt(tierIndex)（+ − + − + −），幅值 = RingSpinDegreesPerSecond[tierIndex]
        public static float SpinAngleAt(int tierIndex, float elapsedSeconds)
        {
            return elapsedSeconds * RingSpinDegreesPerSecond[tierIndex] * SpinDirectionAt(tierIndex);
        }
    }
}
