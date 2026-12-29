using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G1（D1a 数据定谳 + D5a 朝向口径）：**真实几何单源**。
    // 纯核心层：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // 三层分治（规格书 §4）：
    //   演出层（SoulSkillFx / ProcAssets 既有预设）——风格化，可钳制；本波次零改动；
    //   **真实几何层（本文件）**——尺寸 = 真实结算几何，逐字段单源派生，**禁钳制**；
    //   输入辅助层（DdAimFeedbackPreview 瞄准会话）——消费本快照，不再自己拿原始 plan 画。
    // 消费方（G2 lingering / G3 瞄准 / G4 引导指示器）共用同一份几何，禁各写一份尺寸换算。
    //
    // 缩放口径**逐字段镜像**宿主 `SkillTargetProvider.ScalePlan`（src/SkillTargetProvider.cs:594）：
    //   m = Max(0.1f, mul)；Approximately(m, 1f) ⇒ 早退原样；
    //   Radius / Range / Length / Width / InnerRadius > 0 时 ×m（InnerRadius ≤ 0 时保持原值，同宿主写法）；
    //   Angle / HasAngle / MaxTargets / Offset 不乘；TargetingOptions 全字段原样带过。
    // 同一性由 tests/RangeGeometryRulesTests.cs 的「ScalePlan 源码提取镜像锁 + 每例强制分歧断言」钉住：
    // 宿主改了缩放口径而本文件不同步，锁立刻红（不是静默漂移）。
    //
    // 退化口径：NaN / Infinity / mul ≤ 0 / 形状参数缺失 / 本形态无投影几何 ⇒ **IsValid=false**，
    // 且 Shape 一并置退化（渲染层不画假形状、只告警一次）。禁把坏数据静默全 0 谎报合法。
    // ============================================================================================

    /// <summary>
    /// 真实范围几何快照：缩放后的 <see cref="TargetingPlan"/> + 锚点/朝向 + 实际乘子 + 派生投影规格。
    /// 纯数据（不可变），由 <see cref="RangeGeometryRules.Build"/> 生成；IsValid=false 时消费方不得绘制。
    /// </summary>
    public sealed class RangeGeometry
    {
        /// <summary>缩放后的选敌计划（与结算同口径；形状派生/选敌直接消费它，禁再拿原始 plan 换算）。</summary>
        public readonly TargetingPlan Plan;

        /// <summary>锚点快照（施法者位置，世界坐标；D5a：锥/线起点）。</summary>
        public readonly DdVec3 Origin;

        /// <summary>朝向快照（施法者 forward，**未水平化**；消费方按 D5a 自行水平化——Y 轴只影响地形球形查询）。</summary>
        public readonly DdVec3 Forward;

        /// <summary>实际乘子 m（= Max(0.1f, mul)，与 ScalePlan 同式；原始 mul 由调用方持有）。</summary>
        public readonly float Mul;

        /// <summary>
        /// 投影规格（<see cref="AimFeedbackRules.ShapeOf"/> 派生 = 形状派生单源）；几何退化时已置 IsValid=false。
        /// 渲染层只读这一个形状字段，不再自己从 plan 推形状。
        /// </summary>
        public readonly AimShapeSpec Shape;

        /// <summary>几何是否可用于绘制/结算派生（false ⇒ 消费方禁画，且不得静默当成合法全 0 几何）。</summary>
        public readonly bool IsValid;

        /// <summary>退化原因（人读；IsValid=true 时为空串）。</summary>
        public readonly string InvalidReason;

        internal RangeGeometry(TargetingPlan plan, DdVec3 origin, DdVec3 forward, float mul, AimShapeSpec shape, string invalidReason)
        {
            Plan = plan;
            Origin = origin;
            Forward = forward;
            Mul = mul;
            Shape = shape;
            InvalidReason = invalidReason ?? "";
            IsValid = InvalidReason.Length == 0;
        }

        /// <summary>选敌形态（缩放不改变形态）。</summary>
        public SkillTargeting Kind { get { return Plan != null ? Plan.Kind : SkillTargeting.None; } }

        /// <summary>缩放后半径（米；0 = 本形态不适用）。</summary>
        public float Radius { get { return Plan != null ? Plan.Radius : 0f; } }

        /// <summary>扇形总张角（度；不随 mul 变化）。</summary>
        public float Angle { get { return Plan != null ? Plan.Angle : 0f; } }

        /// <summary>`angle` 是否被显式声明（不随 mul 变化）。</summary>
        public bool HasAngle { get { return Plan != null && Plan.HasAngle; } }

        /// <summary>缩放后射程（米；0 = 不限制）。</summary>
        public float Range { get { return Plan != null ? Plan.Range : 0f; } }

        /// <summary>缩放后直线长度（米）。</summary>
        public float Length { get { return Plan != null ? Plan.Length : 0f; } }

        /// <summary>缩放后直线宽度（米）。</summary>
        public float Width { get { return Plan != null ? Plan.Width : 0f; } }

        /// <summary>缩放后环带内径（米；0 = 实心）。</summary>


        /// <summary>最多选几个目标（不随 mul 变化）。</summary>


        /// <summary>锚点前向偏移（米；不随 mul 变化）。</summary>

    }

    /// <summary>
    /// 真实几何派生规则（纯函数、零状态）：TargetingPlan + mul + 锚点/朝向 → <see cref="RangeGeometry"/>。
    /// 缩放实现 = 宿主 ScalePlan 的镜像（本文件是唯一 Core 侧实现；宿主那份仍是结算真源）。
    /// </summary>
    public static class RangeGeometryRules
    {
        /// <summary>缩放下限（米/倍率）。与宿主 `SkillTargetProvider.ScalePlan` 的 `Mathf.Max(0.1f, mul)` 同值单源。</summary>
        public const float MinMul = 0.1f;

        /// <summary>
        /// 生成几何快照。plan 为 null ⇒ IsValid=false（无几何）；mul 非有限数或 ≤ 0 ⇒ 字段按镜像照算但 IsValid=false
        /// （不静默改判成合法）；形状参数缺失（半径/张角/长度退化）或本形态无投影几何 ⇒ IsValid=false。
        /// </summary>
        public static RangeGeometry Build(TargetingPlan plan, float mul, DdVec3 origin, DdVec3 forward)
        {
            if (plan == null)
            {
                return new RangeGeometry(null, origin, forward, 0f, AimShapeSpec.None, "选敌计划为空（无几何可派生）");
            }

            float m = ClampMul(mul);
            TargetingPlan scaled = ScalePlan(plan, m);
            AimShapeSpec shape = AimFeedbackRules.ShapeOf(scaled);

            string reason = null;
            if (!IsFinite(mul)) reason = "缩放倍率不是有限数（NaN/Infinity）";
            else if (mul <= 0f) reason = "缩放倍率 ≤ 0（几何尺寸无意义）";
            else if (!IsFinite(origin)) reason = "锚点不是有限数（NaN/Infinity）";
            else if (!IsFinite(forward)) reason = "朝向不是有限数（NaN/Infinity）";
            else if (shape.Kind == AimShapeKind.None) reason = "该选敌形态无投影几何（Self/None）";
            else if (!shape.IsValid) reason = "几何参数退化（半径/张角/长度缺失或非有限）";

            if (reason != null) shape = AimFeedbackRules.Degenerated(shape);
            return new RangeGeometry(scaled, origin, forward, m, shape, reason);
        }

        /// <summary>
        /// 缩放乘子镜像：`Mathf.Max(0.1f, mul)`（NaN 透传——宿主 Mathf.Max 对 NaN 也返回 NaN，
        /// 由 <see cref="Build"/> 的 IsValid=false 拦下，绝不在此悄悄修正成合法值）。
        /// </summary>
        public static float ClampMul(float mul)
        {
            if (float.IsNaN(mul)) return float.NaN;
            return mul > MinMul ? mul : MinMul;
        }

        /// <summary>
        /// `Mathf.Approximately(m, 1f)` 的 Core 镜像（Unity 实现 = 双精度差 &lt; Max(1e-6·max(|a|,|b|), ε·8)）。
        /// 早退语义必须与宿主一致：m≈1 时字段**原样**返回（不做 ×1 的浮点往返）。
        /// </summary>
        public static bool ApproximatelyOne(float m)
        {
            double diff = Math.Abs((double)1f - m);
            double scale = Math.Max(1e-06f * Math.Max(Math.Abs(m), 1f), 1.401298E-45f * 8f);
            return diff < scale;
        }

        /// <summary>
        /// 逐字段缩放（**宿主 SkillTargetProvider.ScalePlan 的镜像**；两者同一性由源码提取锁钉住）。
        /// m≈1 早退返回原计划（同宿主 `if (Mathf.Approximately(m, 1f)) return p;`）。
        /// </summary>
        public static TargetingPlan ScalePlan(TargetingPlan p, float mul)
        {
            if (p == null) return null;
            float m = ClampMul(mul);
            if (ApproximatelyOne(m)) return p;
            // 06 扩展选项全字段带过（漏一个就把环形/排序/过滤/时机悄悄丢回旧行为）；
            // InnerRadius 与宿主同式：> 0 才乘，≤ 0 保持原值（未声明时语义 = 实心）。
            var options = new TargetingOptions(
                p.Center,
                p.SortBy,
                p.CreatureFilter,
                p.IncludePlayers,
                p.LineOfSight,
                p.MapPoint,
                p.TargetingPhase,
                p.OverRange,
                p.HasOverRange);
            return new TargetingPlan(
                p.Kind,
                p.Radius > 0f ? p.Radius * m : 0f,
                p.Angle,
                p.HasAngle,
                p.Range > 0f ? p.Range * m : 0f,
                p.Length > 0f ? p.Length * m : 0f,
                p.Width > 0f ? p.Width * m : 0f,
                options);
        }

        /// <summary>向量三分量全部有限（NaN/Infinity 一律判坏，禁静默回 0 冒充合法锚点）。</summary>
        public static bool IsFinite(DdVec3 v)
        {
            return IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);
        }

        /// <summary>标量有限性（Core 侧不引 UnityEngine 的 float.IsFinite，统一走这里）。</summary>
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
