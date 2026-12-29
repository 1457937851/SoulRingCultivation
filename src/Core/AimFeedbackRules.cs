using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 21 工坊瞄准反馈预览（05d 片，G14①② + G16 联动 + C27 越界可视化框架）：纯核心状态机。
    // 纯核心层：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // 分工（与渲染层 src/AimFeedbackPreview.cs 的切割线）：
    //   - 本文件：形状派生（TargetingPlan → AimShapeSpec）、有效射程/投影深度、目标有效性判定、
    //     越界×距离的呈现状态机（染色 + 投影显隐）、越界判定结果数据契约（AimBoundsVerdict）。
    //     全部纯函数、零状态。
    //   - 渲染层：零件摆位/换形/染色/销毁（生命周期驱动），越界判定**接口**（IAimBoundsProbe）——
    //     判定纯函数归 06 补片（R2 待派）接线，本单只做可视化框架与钩子，不重复造判定。
    //
    // 口径说明：
    //   - 形状几何与选敌语义对齐 SkillTargetQuery（EnemyCone 半角 = angle/2、EnemyLine 矩形带
    //     length×width、圆域半径 = radius、EnemyFrontSingle 未声明 angle 时正前方 90° 半角 =
    //     总张角 180°）。投影是**预览提示**，真实选敌仍由 SkillTargetQuery 结算（06 单口径）。
    //   - 目标有效性高亮（G14②）判定与真实结算同口径（SkillTargetQuery）：圆域 = 圆心→目标 ≤ radius
    //     （圆域结算从不消费 range）；锥 = 自身锚点→目标 ≤ range（0 = 不限距永不红）；线 = 自身锚点
    //     →目标 ≤ length。判定距离原点（圆心/自身锚点含 offset）由渲染层按此口径取。
    //   - 越界（C27）：越界 → 全反馈转红 + 投影隐藏（不穿透误导）；判定结果与拒绝原因由
    //     AimBoundsVerdict 承载（reason 给日志与 15 单 UI 人话提示消费）。
    // ============================================================================================

    /// <summary>投影形状种类（渲染侧只认这三种；None = 本瞄准形态无投影）。</summary>
    public enum AimShapeKind
    {
        None = 0,
        Circle = 1,
        Cone = 2,
        Line = 3,
    }

    /// <summary>投影锚点（圆心/锥线起点由谁决定；Target 拿不到时渲染层回退落点，与 ResolveCenter 同口径）。</summary>
    public enum AimAnchorKind
    {
        Caster = 0,   // 施法者位置
        AimPoint = 1, // 相机射线落点（运行时）或正前方回退点（编辑器模态期）
        Target = 2,   // 准星单位位置（center=target；拿不到回退 AimPoint）
    }

    /// <summary>目标有效性判定结论。</summary>
    public enum AimTargetVerdict
    {
        NoTarget = 0,
        InRange = 1,
        OutOfRange = 2,
    }

    /// <summary>瞄准反馈染色（渲染层唯一映射点见 DdAimFeedbackDriver.ColorOf，禁再各写一份色表）。</summary>
    public enum AimTint
    {
        Neutral = 0,
        Green = 1,
        Red = 2,
    }

    /// <summary>
    /// 瞄准反馈投影规格：由 <see cref="TargetingPlan"/> 派生的纯数据。
    /// IsValid = false 表示参数退化（半径/张角/长度缺失或 NaN）——渲染层不得静默画假形状。
    /// </summary>
    public readonly struct AimShapeSpec
    {
        public readonly AimShapeKind Kind;
        public readonly AimAnchorKind Anchor;
        /// <summary>圆半径（米）。</summary>
        public readonly float Radius;
        /// <summary>锥总张角（度）。</summary>
        public readonly float AngleDeg;
        /// <summary>线长（米）。</summary>
        public readonly float Length;
        /// <summary>线宽（米）。</summary>
        public readonly float Width;
        /// <summary>射程；0 = 不限制（与 TargetingPlan.Range 同口径）。圆域结算不消费（仅锥判定/投影消费）。</summary>
        public readonly float Range;
        /// <summary>参数是否有效（退化 → 渲染层不画投影，不静默全 0 谎报合法）。</summary>
        public readonly bool IsValid;

        public AimShapeSpec(
            AimShapeKind kind,
            AimAnchorKind anchor,
            float radius,
            float angleDeg,
            float length,
            float width,
            float range,
            bool isValid)
        {
            Kind = kind;
            Anchor = anchor;
            Radius = radius;
            AngleDeg = angleDeg;
            Length = length;
            Width = width;
            Range = range;
            IsValid = isValid;
        }

        public static readonly AimShapeSpec None =
            new AimShapeSpec(AimShapeKind.None, AimAnchorKind.Caster, 0f, 0f, 0f, 0f, 0f, false);
    }

    /// <summary>呈现状态（染色 + 投影显隐），一次裁决三个投影槽共用（射程圈只跟染色，显隐另判）。</summary>
    public readonly struct AimPresentation
    {
        public readonly AimTint Tint;
        /// <summary>投影是否显示；false = 越界（不穿透误导）。</summary>
        public readonly bool ShowProjection;

        public AimPresentation(AimTint tint, bool showProjection)
        {
            Tint = tint;
            ShowProjection = showProjection;
        }
    }

    /// <summary>
    /// C27 越界判定结果（判定纯函数归 06 补片接线；本单只定义数据契约与可视化消费）。
    /// Reason = 拒绝原因（给日志与 15 单 UI 人话提示），非空即可读。
    /// </summary>
    public readonly struct AimBoundsVerdict
    {
        public readonly bool OutOfBounds;
        public readonly string Reason;

        public AimBoundsVerdict(bool outOfBounds, string reason)
        {
            OutOfBounds = outOfBounds;
            Reason = reason ?? "";
        }

        /// <summary>宽容缺省：未接线（06 补片交付前）恒 Ok，瞄准反馈行为零变化。</summary>
        public static readonly AimBoundsVerdict Ok = new AimBoundsVerdict(false, "");
    }

    /// <summary>瞄准反馈纯状态机（零状态；渲染层每帧现算）。</summary>
    public static class AimFeedbackRules
    {
        /// <summary>
        /// enemy_front_single 未声明 angle：只要求「在正前方」（90° 半角）→ 总张角 180°。
        /// 真源 = 真实结算 SkillTargetQuery.Select 的 EnemyFrontSingle 分支缺省半角 90f（本常量 = 2× 半角）；
        /// 同一性由测试锁 FrontSingleDefault_MirrorsRealSettlement 钉住（从 SkillTargetQuery 源码提取真实
        /// 缺省半角字面量后断言 2× 相等），禁两份硬编码分叉。
        /// </summary>
        public const float FrontSingleDefaultAngleDeg = 180f;

        /// <summary>无限距锥（range=0）的投影深度钳制下限（米）：瞄准点太近时也画出一段可读的锥。</summary>
        public const float PreviewDepthMin = 6f;

        /// <summary>无限距锥（range=0）的投影深度钳制上限（米）：不把预览拉到 80m 相机硬顶。</summary>
        public const float PreviewDepthMax = 25f;

        // ---------------- ③ 线带网格（line ribbon）造型常量：**全仓唯一真源** ----------------
        //
        // 消费点三处，全部是「同一种线带造型」，一律引用这里、禁再各写一份字面量（G5 三份合一）：
        //   ① 瞄准预览 src/AimFeedbackPreview.cs（按住期间的地面投影）
        //   ② 瞬时技余留轮廓 src/RangeVfx.cs（DdRangeLingerVfx 的线形分支）
        //   ③ 引导双层指示器 src/ChannelRangeVfx.cs（外圈/内圈的线形分支）
        // 落点理由：三处消费方本来就都吃本文件的 AimShapeSpec/AimFeedbackRules（形状词汇表的归属地），
        // 常量与 AimShapeKind.Line 同族放一处，避免「瞄准预览反过来依赖引导规则」的错层依赖。
        // 迁址记录：这两值原先在 AimFeedbackPreview / RangeVfx / ChannelRangeRules 各有一份（值恒等），
        // 2026-12-04 G5 收敛为本文件的单一 const；负向锁见 tests/RangeVfxParamsContractTests。

        /// <summary>
        /// 线带网格的竖向压扁系数：线带网格是「垂直十字」造型（宽度方向立起来一堵薄墙），
        /// 贴地呈现时把 y 轴压扁到本比例（水平带宽保持 Width 不压），读作一条贴地的带而不是一堵墙。
        /// </summary>
        public const float LineYSquash = 0.25f;

        /// <summary>
        /// 线带网格的横向半跨（网格单位）：抬升量 = 贴地间隙 + 本值 × 压扁系数 × 带宽，
        /// 保证十字下缘刚好不陷进地面（三处载体抬同高才不会被看成一高一低）。
        /// </summary>
        public const float LineCrossHalfSpan = 0.38f;

        // --------------------------------------------------------------------------------------------
        // Stage C（2026-12-20）：瞄准预览新法阵皮肤 —— 投影低透明度单源
        // （旧 visual3/visual4「描边实色 + 内部透空 alpha=0」口径作废）
        // --------------------------------------------------------------------------------------------
        //
        // 旧口径针对无贴图的线框材质（实心色块 → 描边件+填充件 → 锥/线内部完全透空）。
        // Stage C 起三形状统一改画 skeleton 纹样贴图（圆 = skeleton_zone 共享圆盘，线 = skeleton_line 带 UV 线带，
        // 扇 = skeleton_cone 带 UV 扇面），纹样自身就是透空线稿，只需一个统一的低透明度单源：
        //   · 投影（_areaMat）alpha = ProjectionSkeletonAlpha，颜色仍走现有 AimTint→Color 取色链（绿/红/中性）；
        //   · 目标环 / 落点环 / 射程圈继续吃各自原 alpha，不套本常量。

        /// <summary>瞄准预览 skeleton 投影的 alpha（0~1；低透明度 0.35~0.50 拍板区间内）。</summary>
        public const float ProjectionSkeletonAlpha = 0.42f;

        /// <summary>skeleton 投影 alpha 合法区间下限。</summary>
        public const float ProjectionSkeletonAlphaMin = 0.35f;

        /// <summary>skeleton 投影 alpha 合法区间上限。</summary>
        public const float ProjectionSkeletonAlphaMax = 0.5f;

        /// <summary>skeleton 投影 alpha 是否在拍板区间内（纯函数，供常量锁与改值时自检）。</summary>
        public static bool IsProjectionSkeletonAlphaInBand(float alpha)
        {
            return alpha >= ProjectionSkeletonAlphaMin && alpha <= ProjectionSkeletonAlphaMax;
        }

        // ---------------- 投影描边线宽：**固定世界米宽**（2026-12-05 尘拍板；visual4 旧描边网格工具保留，Stage C 预览不再消费） ----------------
        //
        // 旧实现是「半径比例带」（网格单位 0.02 × 投影深度）：4.5m 半径的锥 ⇒ 前缘弧带宽 9cm，
        // 端内看是一条粗白边，且同一个技能换个瞄准距离粗细就变。改成**固定世界米宽**：
        // 网格按真实米数生成（ProcAssets 侧），与投影深度/长度解耦。

        /// <summary>投影描边（前缘弧 + 直边 + 菱形四条边）的世界线宽（米）。</summary>
        public const float IndicatorEdgeWidthMeters = 0.04f;

        /// <summary>描边线宽合法区间下限（米）：细到看不见的回归会在这里红。</summary>
        public const float IndicatorEdgeWidthMin = 0.02f;

        /// <summary>描边线宽合法区间上限（米）：粗成「白边」的回归会在这里红。</summary>
        public const float IndicatorEdgeWidthMax = 0.06f;

        /// <summary>描边线宽是否在拍板区间内（纯函数，供常量锁与改值时自检）。</summary>
        public static bool IsEdgeWidthInBand(float widthMeters)
        {
            return widthMeters >= IndicatorEdgeWidthMin && widthMeters <= IndicatorEdgeWidthMax;
        }

        /// <summary>
        /// TargetingPlan → 投影规格。参数退化（半径/张角/长度 ≤ 0 或 NaN）→ Kind 保留但 IsValid=false
        /// （渲染层不画投影；编辑器改参中途常见，不报错不谎报）。
        /// </summary>
        public static AimShapeSpec ShapeOf(TargetingPlan t)
        {
            if (t == null) return AimShapeSpec.None;
            switch (t.Kind)
            {
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.WorldTerrain:
                    return CircleSpec(t, ResolveCircleAnchor(t));
                case SkillTargeting.EnemyCone:
                    return ConeSpec(t.Angle, t.Range);
                case SkillTargeting.EnemyFrontSingle:
                    return ConeSpec(t.HasAngle ? t.Angle : FrontSingleDefaultAngleDeg, t.Range);
                case SkillTargeting.EnemyLine:
                    return LineSpec(t.Length, t.Width);
                default:
                    // Self / None：不选敌，无投影
                    return AimShapeSpec.None;
            }
        }

        // 圆域中心三态（与 SkillTargetQuery.ResolveCenter 同口径）：Legacy = 点选用落点、其余用自身锚点；
        // Self/Point/Target 显式三态。Target 拿不到时由渲染层回退落点（ResolveCenter 同语义）。
        private static AimAnchorKind ResolveCircleAnchor(TargetingPlan t)
        {
            switch (t.Center)
            {
                case SkillTargetCenterMode.Self: return AimAnchorKind.Caster;
                case SkillTargetCenterMode.Point: return AimAnchorKind.AimPoint;
                case SkillTargetCenterMode.Target: return AimAnchorKind.Target;
                default:
                    return t.Kind == SkillTargeting.EnemyCirclePoint ? AimAnchorKind.AimPoint : AimAnchorKind.Caster;
            }
        }

        private static AimShapeSpec CircleSpec(TargetingPlan t, AimAnchorKind anchor)
        {
            bool valid = t.Radius > 0f && !float.IsNaN(t.Radius) && !float.IsInfinity(t.Radius);
            // range 仅透传元数据：圆域真实结算（SkillTargetQuery.SelectByDistance）从不消费 range
            // （编译允许 enemy_circle_point 声明 range，但判定/投影均不用它——G14② 高亮只认 radius）。
            return new AimShapeSpec(AimShapeKind.Circle, anchor, t.Radius, 0f, 0f, 0f, t.Range, valid);
        }

        private static AimShapeSpec ConeSpec(float angleDeg, float range)
        {
            bool valid = angleDeg > 0f && angleDeg <= 360f
                && !float.IsNaN(angleDeg) && !float.IsInfinity(angleDeg);
            return new AimShapeSpec(AimShapeKind.Cone, AimAnchorKind.Caster, 0f, angleDeg, 0f, 0f, range, valid);
        }

        private static AimShapeSpec LineSpec(float length, float width)
        {
            bool valid = length > 0f && !float.IsNaN(length) && !float.IsInfinity(length)
                && width > 0f && !float.IsNaN(width) && !float.IsInfinity(width);
            return new AimShapeSpec(AimShapeKind.Line, AimAnchorKind.Caster, 0f, 0f, length, width, 0f, valid);
        }

        /// <summary>
        /// 目标有效性判定用的有效射程（米），与真实结算口径逐形态对齐（SkillTargetQuery）：
        ///   圆域 = radius——真实结算 SelectByDistance 从圆心量距离且从不消费 range
        ///   （Range 只被锥 SelectCone 与 G11 SelectHover 消费；预览高亮对齐形状结算口径）；
        ///   线 = length——SelectLine 矩形带无射程闸，沿向越出长度即不可命中；
        ///   锥 = range，0 = 不限距 → 永不因距离判红；无效形状 → 0。
        /// </summary>
        public static float EffectiveRangeOf(AimShapeSpec s)
        {
            if (!s.IsValid) return 0f;
            switch (s.Kind)
            {
                case AimShapeKind.Circle: return s.Radius;
                case AimShapeKind.Line: return s.Length;
                case AimShapeKind.Cone: return s.Range;
                default: return 0f;
            }
        }

        /// <summary>
        /// 投影深度（米）：圆 = 半径；线 = 线长；锥 = 射程，无限距锥用钳制后的瞄准距离
        /// （不把预览拉到相机 80m 硬顶，也不因瞄准点贴脚而塌成一点）。
        /// </summary>
        public static float ProjectionDepthOf(AimShapeSpec s, float aimDistance)
        {
            if (!s.IsValid) return 0f;
            switch (s.Kind)
            {
                case AimShapeKind.Circle: return s.Radius;
                case AimShapeKind.Line: return s.Length;
                case AimShapeKind.Cone: return s.Range > 0f ? s.Range : ClampAimDepth(aimDistance);
                default: return 0f;
            }
        }

        /// <summary>
        /// 退化标记（G1 真实几何单源用）：保留形状身份与已派生字段，但 IsValid=false ⇒ 渲染层不画投影。
        /// 用途：<see cref="RangeGeometryRules.Build"/> 在缩放倍率非法 / 锚点朝向非有限数时，
        /// 形状参数本身可能仍然「看着合法」（例：mul=0 被钳到 0.1 后半径 5→0.5 仍 &gt; 0），
        /// 此时必须由几何层把合法性一票否决，禁止画出尺寸谎报的假形状。
        /// </summary>
        public static AimShapeSpec Degenerated(AimShapeSpec s)
        {
            if (!s.IsValid) return s;
            return new AimShapeSpec(s.Kind, s.Anchor, s.Radius, s.AngleDeg, s.Length, s.Width, s.Range, false);
        }

        /// <summary>无限距锥的瞄准距离钳制（纯函数）：钳到 [PreviewDepthMin, PreviewDepthMax]；垃圾输入回落下限。</summary>
        public static float ClampAimDepth(float aimDistance)
        {
            if (float.IsNaN(aimDistance) || float.IsInfinity(aimDistance) || aimDistance <= 0f) return PreviewDepthMin;
            if (aimDistance < PreviewDepthMin) return PreviewDepthMin;
            if (aimDistance > PreviewDepthMax) return PreviewDepthMax;
            return aimDistance;
        }

        /// <summary>
        /// 目标有效性判定（纯函数）：无目标 → NoTarget；有效射程 ≤ 0（不限距）→ 恒 InRange 永不红；
        /// 距离为垃圾输入 → 保守红（OutOfRange，绝不把坏数据谎报成合法）。
        /// </summary>
        public static AimTargetVerdict TargetVerdict(float effectiveRange, bool hasTarget, float distance)
        {
            if (!hasTarget) return AimTargetVerdict.NoTarget;
            if (effectiveRange <= 0f) return AimTargetVerdict.InRange;
            if (float.IsNaN(distance) || float.IsInfinity(distance)) return AimTargetVerdict.OutOfRange;
            return distance <= effectiveRange ? AimTargetVerdict.InRange : AimTargetVerdict.OutOfRange;
        }

        /// <summary>
        /// 呈现状态机（越界 × 距离一次裁决）：
        ///   越界（C27）→ 红 + 投影隐藏（不穿透误导）；
        ///   目标超距 → 红 + 投影照常；范围内 → 绿 + 投影照常；无目标 → 中性 + 投影照常。
        /// 注：射程圈（<see cref="ShouldShowRangeRing"/>）的显隐**不吃本裁决**——它表达的是
        /// 「施法者最大可达距离」，与落点是否越界无关；只跟染色（Tint）。
        /// </summary>
        public static AimPresentation PresentationOf(AimTargetVerdict target, bool outOfBounds)
        {
            if (outOfBounds) return new AimPresentation(AimTint.Red, false);
            switch (target)
            {
                case AimTargetVerdict.InRange: return new AimPresentation(AimTint.Green, true);
                case AimTargetVerdict.OutOfRange: return new AimPresentation(AimTint.Red, true);
                default: return new AimPresentation(AimTint.Neutral, true);
            }
        }

        // ============================================================================================
        // ④ 点选技「最大释放范围圈」+「落点预览钳制」（范围可视化追加片，所见即所落）
        //
        // 口径三源（全部按源码回读核实，改宿主必须同步本文件，锁见 tests/RangeCirclePreviewTests）：
        //   ① 射程已缩放：驱动手里的 <see cref="AimShapeSpec.Range"/> 来自 <see cref="RangeGeometryRules"/>
        //      （宿主 ScalePlan 的镜像，Range &gt; 0 时 ×Max(0.1f, mul)），与结算
        //      `maxRange = targeting.Range * Mathf.Max(0.1f, radiusMultiplier)` 同值 ⇒ 预览**不再乘倍率**。
        //   ② 结算钳制（SkillTargetProvider.SelectTargets）：`origin = overrideOrigin ?? caster.transform.position`；
        //      `Kind == EnemyCirclePoint && overridePoint == null && targeting.Range > 0` ⇒ 静默 ClampToRange
        //      （水平钳进射程、**保留落点原高度**、距离 ≤ 1e-4f 视为重合原样返回）。
        //   ③ 预览只服务玩家的点选技：Boss 机制 / 组件波次走 overridePoint 显式给点，**宿主那段钳制对它们不生效**，
        //      预览也不对那条路径生效（Boss 不建本驱动会话）。锁注释里写死这条口径，防止将来有人把
        //      「预览钳制」误当成「结算也钳」而删掉宿主守卫。
        // ============================================================================================

        /// <summary>钳制重合判定阈值（米）：与宿主 `ClampToRange` 的 `1e-4f` 同值（镜像锁逐字钉住）。</summary>
        public const float ClampDistanceEpsilon = 1e-4f;

        /// <summary>
        /// 最大释放范围圈是否可见（纯函数，三条件 + 有限性）：
        ///   <paramref name="combatPath"/>：战斗路径（驱动持有 <see cref="RangeGeometry"/> 才为 true）。
        ///     编辑器旧签名会话恒 false ⇒ **工坊面板零变化**（面板里没有「施法者真实射程」语义）。
        ///   <paramref name="kind"/>：只认 enemy_circle_point——锥/线的射程是选敌闸而非「释放距离」，
        ///     自身圆域/友方圆域根本没有射程概念（画圈会误导）。
        ///   <paramref name="range"/>：缩放后射程；0 = 不限制（不画）、NaN/±Inf 不画
        ///     （禁把坏数据画成天大地大/永不出现的圈）。
        /// </summary>
        public static bool ShouldShowRangeRing(bool combatPath, SkillTargeting kind, float range)
        {
            if (!combatPath) return false;
            if (kind != SkillTargeting.EnemyCirclePoint) return false;
            if (!(range > 0f)) return false;          // NaN / 0 / 负 一律不画
            if (float.IsInfinity(range)) return false;
            return true;
        }

        /// <summary>
        /// 预览落点钳制闸（纯函数）：
        ///   战斗路径 && enemy_circle_point && 圆心锚点 = 落点（center 缺省或显式 point）&& 射程 &gt; 0 且有限。
        /// 为什么排除 center=self / center=target 两种圆域：宿主是先钳 aimPoint 再 ResolveCenter，
        /// 自身/目标锚定的圆心本来就不是落点，钳它会把预览圈挪到结算根本不会落的位置。
        /// 为什么不吃 over_range（G14③）：宿主超距分支里只有 `Reject` 会「不钳制」（直接拒施、一个目标都不选），
        /// 而拒施时根本没有落点可看；`Clamp` 模式钳制口径与本函数一致。现存四表**零行**声明 over_range
        /// （RangeCirclePreviewTests 有数据锁），故预览统一按「会钳制」呈现。
        /// </summary>
        public static bool ShouldClampPointToRange(bool combatPath, SkillTargeting kind, AimAnchorKind anchor, float range)
        {
            if (!ShouldShowRangeRing(combatPath, kind, range)) return false;
            return anchor == AimAnchorKind.AimPoint;
        }

        /// <summary>
        /// 水平（XZ）把落点沿 origin→aim 方向钳进 <paramref name="range"/> 米，**保留落点原高度**
        /// —— 逐字镜像宿主 `SkillTargetProvider.ClampToRange`。
        /// 宿主实参对照：origin = `overrideOrigin ?? caster.transform.position`（**不是**含 Offset 的自身锚点）；
        /// maxRange = 缩放后射程（= <see cref="AimShapeSpec.Range"/>）。
        /// 本层比宿主多两道**预览守卫**（宿主靠调用点前置条件保证，这里自己做，双保险）：
        ///   ① range 非正/非有限 ⇒ 原样返回（防手改 cfg / 被动倍率产的坏值送进缩放）；
        ///   ② 水平距离已在射程内 ⇒ 原样返回（宿主是 `if (dist > maxRange)` 才调钳制；
        ///      预览每帧无脑调，少了这道闸会把圈「反向放大」到射程外，所见即所落就破了）。
        /// </summary>
        public static DdVec3 ClampPointToRange(DdVec3 origin, DdVec3 aim, float range)
        {
            if (float.IsNaN(range) || float.IsInfinity(range) || range <= 0f) return aim;
            float dx = aim.X - origin.X;
            float dz = aim.Z - origin.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (float.IsNaN(dist) || dist <= ClampDistanceEpsilon) return aim;
            if (dist <= range) return aim;
            float s = range / dist;
            // y 保持 aim 的（宿主：clampedPoint.y = aimPoint.y）——钳制只作用于水平面
            return new DdVec3(origin.X + dx * s, aim.Y, origin.Z + dz * s);
        }
    }
}
