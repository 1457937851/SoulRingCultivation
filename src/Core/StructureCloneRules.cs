using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 伤害范围可视化波次 · G6b 片「实体障碍视觉原版化换皮」的**纯核心**真源（零 Unity，离线 xUnit 可锁）。
    //
    // 本片的路线是「整节点子树克隆」：原版世界道具/建筑件（IceBlocker 冰障、HugeRoot1 沼泽巨根）是多部件子树，
    // 不能走 SkillProjectiles.CloneRenderers 的逐网格路线——那条路会把每个部件的 localPosition/localRotation 归零
    // （单网格武器没问题，多部件建筑会被拍平到原点），本波已裁决**不动它**（它同时被 44 条投射物造型 + 78 条武器造型
    // 两条已回归链消费）。所以这里给「整节点实例化 → 剥组件 → 重新挂载」那条路提供两张纯数据表。
    //
    // ★ 为什么另立剥离名单，而不复用 DragonBreathFxRules.CloneStrippedComponentNames：
    //   那张表是**演出 fx** 的口径（ZNetView / ZSyncTransform / TimedDestruction / CamShaker，语义 = 一面演出不该建 ZDO、
    //   不该自毁、不该震屏），它的消费点已有三处（吐息冰雾 / 投射物造型克隆 / 真身 S01 fx），全部端内回归过。
    //   本片要克隆的是**世界里的建筑/道具**，多出来的语义是「不该被玩家拆、不该吃伤害、不该自己发声音、不该有物理」。
    //   把这些名字塞回 fx 表会连带改变 fx 那条链（例如吐息雾的剥离面突然变宽），零收益高风险 ⇒ 新表独立、各自有锁、互不污染。
    //
    // ★ Collider / Rigidbody 不按名字列：Unity 侧必须按**基类**判定才能覆盖 Box/Sphere/Mesh/Capsule 全部子类
    //   （与 SkillProjectiles.StripInteractiveComponents 同口径）；名单里写死 "Collider" 只会是一句永远不命中的死字符串。
    //   两者的剥离责任在运行时 VanillaStructureClone（源码锁钉住基类判定存在性），本表只管「按类型名剥」那一半。
    public static class StructureCloneRules
    {
        /// <summary>
        /// 整节点克隆时按**类型名**剥离的组件（建筑/世界道具侧语义，共 10 条）。
        /// 逐条理由：
        /// <list type="bullet">
        /// <item><c>Piece</c>：可放置建筑件的身份（建造/拆除 UI 面），克隆件不该是可拆的建筑。</item>
        /// <item><c>WearNTear</c>：建筑的支撑/塌陷/耐久系统，会把视觉件卷进结构结算。</item>
        /// <item><c>ZNetView</c>/<c>ZSyncTransform</c>：联网面。克隆件必须**零 ZDO**（本波零新 ZDO 键红线；
        ///   且非激活 staging 里同步剥掉，激活时这类组件的 Awake 已物理不存在）。</item>
        /// <item><c>TimedDestruction</c>：原版限时自毁，会和宿主的 TTL 打架。</item>
        /// <item><c>CamShaker</c>：原版震屏，玩家侧不震屏（与 fx 名单同口径，但本表自持一份）。</item>
        /// <item><c>Destructible</c>：原版可破坏面（冰障 HP10）——宿主障碍自己就有一个 Destructible，
        ///   视觉子节点再带一个 = 一次挥刀吃两遍伤害、两个血量不同步。</item>
        /// <item><c>ZSFX</c>：原版贴体音效（循环/受击音），视觉件不该自带声源。</item>
        /// <item><c>FootStep</c>：脚步音/落脚检测，建筑道具误带会随玩家经过乱响。</item>
        /// <item><c>StaticPhysics</c>：原版静态物体的贴地自检（IceBlocker/巨根都有），会自己往下沉或往上顶。</item>
        /// </list>
        /// </summary>
        public static readonly IReadOnlyList<string> CloneStrippedComponentNames = new[]
        {
            "Piece", "WearNTear", "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker",
            "Destructible", "ZSFX", "FootStep", "StaticPhysics"
        };

        private static readonly HashSet<string> s_stripped = BuildSet(CloneStrippedComponentNames);

        private static HashSet<string> BuildSet(IReadOnlyList<string> names)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                if (!string.IsNullOrEmpty(names[i])) set.Add(names[i]);
            }
            return set;
        }

        /// <summary>该组件类型名是否属「建筑/世界道具整节点克隆」的剥离面（大小写敏感，与 Unity 类型名逐字对齐）。</summary>
        public static bool IsCloneStripName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return false;
            return s_stripped.Contains(typeName);
        }

        /// <summary>
        /// 根须视觉的候选 prefab 名（按顺序取**第一个命中**的）。
        /// <para>
        /// 顺序固定 = 双端一致：本波确定性约束是「换皮必须是 (visual, size) 决定的确定性函数」，
        /// 双端各自重建必须一模一样 ⇒ <b>禁随机、禁按生物群系换皮、禁按世界种子挑件</b>。
        /// </para>
        /// <para>
        /// 首选 <c>HugeRoot1</c>（world/Props/SwampTree/ 沼泽巨型树根，竖向 trunk + 枝桠，语义与 S02 古树长老的
        /// 「根须」直接对应，符合 §0.2 选材语义原则）；备选 <c>HoleRock_rootWall1</c> 是同一族的根墙件，
        /// 只在首选这个名字在当前游戏版本取不到时启用（资源改名/版本漂移的自愈位，不是「哪个省事用哪个」）。
        /// 端内已确认项（尺寸/组件/LODGroup）待 G6b 端内目检签字，见交付报告「待端内确认项」。
        /// </para>
        /// </summary>
        public static readonly IReadOnlyList<string> RootSubtreePrefabCandidates = new[]
        {
            "HugeRoot1", "HoleRock_rootWall1"
        };
    }

    /// <summary>
    /// 整节点子树拟合结果（<b>纯数据</b>）：<see cref="Scale"/> = 克隆根的 localScale；
    /// <see cref="Offset"/> = 克隆根相对视觉根（<c>dd_obstacle_visual</c>）的 localPosition，作用是把子树**底边贴到 y=0**、
    /// 水平中心对齐到碰撞盒轴心。子树内部各部件相对 TRS 一律不动（整节点实例化天然保持）。
    /// </summary>
    public readonly struct StructureVisualFit
    {
        /// <summary>克隆根缩放（三轴，米/源单位）。</summary>
        public readonly DdVec3 Scale;

        /// <summary>克隆根相对视觉根的局部位移（米）；y 分量保证子树底边落在视觉根 y=0。</summary>
        public readonly DdVec3 Offset;

        /// <summary>false = 输入退化（NaN/0/负尺寸），调用方必须走回落，绝不静默用全 0 缩放生成一个看不见的实体。</summary>
        public readonly bool IsValid;

        public StructureVisualFit(DdVec3 scale, DdVec3 offset, bool isValid)
        {
            Scale = scale;
            Offset = offset;
            IsValid = isValid;
        }

        /// <summary>无效拟合（显式命名，防调用方把 <c>default</c> 当合法值用）。</summary>
        public static readonly StructureVisualFit Invalid = new StructureVisualFit(DdVec3.Zero, DdVec3.Zero, false);
    }

    /// <summary>
    /// 实体障碍换皮的**拟合数学单源**（纯函数，零 Unity）：把一棵原版子树塞进障碍碰撞盒
    /// （<c>1.1s × 2.0s × 1.1s</c>，s∈[0.5,3.0]，见 <see cref="BossMechanicRules.ClampObstacleSize"/>）。
    ///
    /// <para>
    /// <b>为什么逐轴拟合而不是统一比例</b>：碰撞盒是「所见即所伤」的唯一真源（玩家被拦住的地方就是盒子）。
    /// 统一比例（min 各轴）会让狭长源件（陨石岩块 4.21×4.49×7.18m）缩成比盒子小一半的疙瘩，
    /// 上方留出看不见的挡路空间；逐轴填满则保证视觉**恒等于**碰撞盒口径，与原程序化视觉同口径（旧实现按轴各乘一个系数）。
    /// </para>
    /// <para>
    /// <b>两道防线</b>：① 各轴缩放不得超出最小轴 <see cref="MaxAxisStretch"/> 倍（防薄片源件被吹成柱子）；
    /// ② 最小轴缩放不得超出 <see cref="MaxUniformScale"/>（防脏包围盒——装饰小件/空 Filter 量出厘米级尺寸——
    /// 被吹成巨型积木）。两者都只影响「填不填满」，不影响形状类型，且全部由（资产几何, s）决定 ⇒ 双端确定性不变。
    /// </para>
    /// </summary>
    public static class StructureVisualFitRules
    {
        /// <summary>障碍碰撞盒宽度/进深系数（米 × s）：与 <c>BossObstacleRuntime.ApplyObstacleShape</c> 的
        /// <c>box.size</c> 一行逐字对齐（有交叉锁，改一侧另一侧必红）。</summary>
        public const float ObstacleColliderWidthMeters = 1.1f;

        /// <summary>障碍碰撞盒高度系数（米 × s）。</summary>
        public const float ObstacleColliderHeightMeters = 2.0f;

        /// <summary>障碍碰撞盒中心高度系数（米 × s）：盒底贴地、盒顶在 2.0s。</summary>
        public const float ObstacleColliderCenterYMeters = 1.0f;

        /// <summary>单轴相对最小轴的拉伸上限（2.0 = 最扁的轴最多被拉到最小轴的 2 倍）。</summary>
        public const float MaxAxisStretch = 2.0f;

        /// <summary>最小轴缩放上限（源件几何小于约 0.25m 时按此封顶，防脏包围盒吹成巨型积木）。</summary>
        public const float MaxUniformScale = 8.0f;

        /// <summary>可测尺寸下限（米）：任一轴小于此值即视为退化（空 Filter / 单点网格），直接判无效。</summary>
        public const float MinMeasurableExtentMeters = 0.01f;

        /// <summary>
        /// 求拟合：<paramref name="boundsSize"/>/<paramref name="boundsCenter"/> = 源子树在**克隆根局部单位**下的
        /// 包围盒（用 MeshFilter.sharedMesh.bounds 累加，见运行时 <c>VanillaStructureVisual</c>）；
        /// <paramref name="boxSize"/> = 目标碰撞盒三轴尺寸（米，已乘 s）。
        /// 退化输入（NaN/Inf/非正）⇒ <see cref="StructureVisualFit.Invalid"/>（<b>禁静默全 0</b>）。
        /// </summary>
        public static StructureVisualFit Resolve(DdVec3 boundsSize, DdVec3 boundsCenter, DdVec3 boxSize)
        {
            if (!IsUsableExtent(boundsSize) || !IsUsableExtent(boxSize)) return StructureVisualFit.Invalid;
            if (!IsFinite(boundsCenter)) return StructureVisualFit.Invalid;

            float kx = boxSize.X / boundsSize.X;
            float ky = boxSize.Y / boundsSize.Y;
            float kz = boxSize.Z / boundsSize.Z;
            if (!IsFinite(kx) || !IsFinite(ky) || !IsFinite(kz)) return StructureVisualFit.Invalid;

            float kMin = Math.Min(kx, Math.Min(ky, kz));

            // ① 脏包围盒防线：源件小到厘米级时只缩不放（按同一比例压回去，形状类型不变）
            if (kMin > MaxUniformScale)
            {
                float shrink = MaxUniformScale / kMin;
                kx *= shrink;
                ky *= shrink;
                kz *= shrink;
                kMin = MaxUniformScale;
            }

            // ② 各轴拉伸上限：任何一轴都不得比最扁的轴放大更多（防薄片变柱子）
            float limit = kMin * MaxAxisStretch;
            float sx = Math.Min(kx, limit);
            float sy = Math.Min(ky, limit);
            float sz = Math.Min(kz, limit);
            if (!IsFinite(sx) || !IsFinite(sy) || !IsFinite(sz) || sx <= 0f || sy <= 0f || sz <= 0f)
            {
                return StructureVisualFit.Invalid;
            }

            // 水平中心对齐到碰撞盒轴心；y 让包围盒**底边**落在视觉根 y=0（障碍根原点就在地面吸附点上）
            float offsetX = -boundsCenter.X * sx;
            float offsetY = -(boundsCenter.Y - boundsSize.Y * 0.5f) * sy;
            float offsetZ = -boundsCenter.Z * sz;
            if (!IsFinite(offsetX) || !IsFinite(offsetY) || !IsFinite(offsetZ)) return StructureVisualFit.Invalid;

            return new StructureVisualFit(
                new DdVec3(sx, sy, sz),
                new DdVec3(offsetX, offsetY, offsetZ),
                true);
        }

        /// <summary>三轴尺寸是否可测（有限、正、且不小于 <see cref="MinMeasurableExtentMeters"/>）。</summary>
        private static bool IsUsableExtent(DdVec3 v)
        {
            return IsFinite(v)
                && v.X >= MinMeasurableExtentMeters
                && v.Y >= MinMeasurableExtentMeters
                && v.Z >= MinMeasurableExtentMeters;
        }

        private static bool IsFinite(DdVec3 v)
        {
            return IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);
        }

        private static bool IsFinite(float f)
        {
            return !float.IsNaN(f) && !float.IsInfinity(f);
        }
    }
}
