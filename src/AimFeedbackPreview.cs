using System;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 21 工坊瞄准反馈预览（05d 片，G14①② + G16 联动 + C27 越界可视化框架）——渲染层。
    //
    // 编辑器预览与运行时瞄准共用同一渲染通路（工单硬要求）：
    //   唯一入口 = DdAimFeedbackPreview.BeginPreview / EndPreview，唯一驱动 = DdAimFeedbackDriver
    //   （本文件内唯一 MonoBehaviour）。编辑器（SkillForgePanel）与 G16 PreCast 持续态
    //   （10 单接线，挂接点见 BeginPreview 注释）都只经此通路，不各写一套预览。
    //
    // 范围投影（G14①，Stage C 2026-12-20 换新法阵皮肤）：统一走 skeleton 纹样贴图 + body 混合材质：
    //   圆 = 共享单位盘（SoulRingVisual.GetUnitDiscMesh）+ skeleton_zone；
    //   线 = ProcAssets 带 UV 线带网格（GetOrCreateAimPreviewLineMesh）+ skeleton_line；
    //   锥 = ProcAssets 按角度缓存的带 UV 扇面网格（GetOrCreateAimPreviewConeMesh）+ skeleton_cone；
    //   材质统一 SoulRingVisual.CreateTintedDiscMaterial(tint, tex)，投影 alpha 单源 AimFeedbackRules.ProjectionSkeletonAlpha，
    //   颜色仍走现有 AimTint→Color 取色链（目标绿 / 超距红 / 中性）；旧 torus/扇面/光带只留给其它系统（ProcAssets 不删）。
    //   由本驱动做生命周期管理（创建/换形/销毁，实例材质 OnDestroy/换形时显式释放——范式同 DdSealVfx）。
    //   零 Projector/Decal、零 Boss telegraph（validation R1 口径）。
    //
    // 目标有效性高亮（G14②）：新造零件 = 目标脚底光环（材质染色路线，DdUiKit.Outline 是 UI Text
    //   组件不适用）：有效射程内绿、超距红；判定纯函数在 Core.AimFeedbackRules，本层只查询与染色。
    //
    // C27 越界可视化（retro 补片，本单 = 可视化框架 + 判定接口钩子）：IAimBoundsProbe 接口 +
    //   AimBoundsProbeRegistry（默认宽容探针恒 Ok = 零判定占位，判定纯函数归 06 补片 R2 接线，
    //   勿在此重复造判定）。判定结果 + 拒绝原因入参（Core.AimBoundsVerdict），越界 → 全反馈转红
    //   + 投影隐藏（不穿透误导），原因写日志（人话 UI 提示归 15 单）。
    //
    // raycastTarget 铁律（20c 先例：交互面与视觉面分治）：本驱动全部视觉件 = 纯 MeshRenderer 且
    //   零碰撞体、零 UI Graphic——不拦 UI 射线、不干扰原版悬停/交互，视觉面与交互面完全分离。
    //
    // 范围可视化追加片（所见即所落）：
    //   ④ 最大释放范围圈（第 4 视觉槽 _rangeGo）：只给「战斗路径 + enemy_circle_point + 射程 > 0」画，
    //     圆心 = caster.transform.position（同结算 origin，**禁 CasterAnchor()**——那里含 Offset），
    //     半径 = 缩放后射程（几何快照 Shape.Range，禁再乘倍率）。Stage C 起网格用魂环同款窄槽花纹环带
    //     （单位盘 + GroundBandCenterNorm 归一缩放），取代旧瘦管径 torus。
    //   ⑤ 落点预览钳制：点选圆域的预览圆心先过结算同口径的水平钳制（Core AimFeedbackRules.ClampPointToRange）
    //     再摆位——所见即所落。锥/线/自身锚定圆域不走这段（宿主结算也不走）。
    // ============================================================================================

    /// <summary>
    /// C27 越界判定接口（归 06 补片接线，R2 待派）。本单只提供可视化框架与钩子，不实现判定。
    /// </summary>
    public interface IAimBoundsProbe
    {
        /// <summary>判定瞄准点是否越界（地牢穹顶/区域边界）；结果含拒绝原因。</summary>
        AimBoundsVerdict Probe(Vector3 aimPoint);
    }

    /// <summary>
    /// C27 越界判定注册表（单一消费点 = DdAimFeedbackDriver.RefreshVisuals）：
    /// 06 补片交付后 <see cref="SetProbe"/> 接真实判定即全通路生效；未接线（现状）走默认宽容探针
    /// 恒 Ok，瞄准反馈行为与旧口径零变化。判定失败按宽容失败处理（不阻断瞄准反馈）。
    /// </summary>
    public static class AimBoundsProbeRegistry
    {
        private static IAimBoundsProbe s_probe;
        private static bool s_probeWarned; // 探针异常告警 once 闩：首次告警、恢复后复位（禁 60 次/秒刷屏）

        /// <summary>默认宽容探针：恒 Ok。判定纯函数留空占位——归 06 补片接线，勿在此重复造判定。</summary>
        private static readonly IAimBoundsProbe Permissive = new PermissiveBoundsProbe();

        public static AimBoundsVerdict Probe(Vector3 aimPoint)
        {
            IAimBoundsProbe probe = s_probe ?? Permissive;
            try
            {
                AimBoundsVerdict verdict = probe.Probe(aimPoint);
                s_probeWarned = false; // 恢复正常 → 闩复位，下次再失败再报一次
                return verdict;
            }
            catch (Exception e)
            {
                if (!s_probeWarned)
                {
                    s_probeWarned = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[AimFeedback] bounds probe failed: " + e.Message);
                }
                return AimBoundsVerdict.Ok;
            }
        }

        /// <summary>06 补片接线点：替换真实判定；传 null 回到默认宽容探针。</summary>
        public static void SetProbe(IAimBoundsProbe probe)
        {
            s_probe = probe;
        }

        /// <summary>退回默认宽容探针（06 判定卸载/重置）。</summary>
        public static void ResetProbe()
        {
            s_probe = null;
        }

        private sealed class PermissiveBoundsProbe : IAimBoundsProbe
        {
            public AimBoundsVerdict Probe(Vector3 aimPoint)
            {
                return AimBoundsVerdict.Ok;
            }
        }
    }

    /// <summary>
    /// 瞄准反馈预览门面（编辑器与运行时共用同一渲染通路入口，工单硬要求）。
    /// G16 PreCast 挂接点（10 单接线）：按住瞄准进入 PreCast/Aim 持续态时调用战斗重载（见下），
    /// 每帧由驱动自更新（无需逐帧调）；松手/打断调用 EndPreview()。
    /// 两路入口（严禁第三处自建预览）：
    ///   - 编辑器（工坊面板改参实时预览）：<c>BeginPreview(plan, caster)</c>——原始 plan，零行为变动；
    ///   - 战斗（G1 新增重载，G3 长按瞄准/PreCast 消费）：<c>BeginPreview(plan, radiusMul, caster)</c>
    ///     —— 吃与结算同源的缩放倍率（SkillPrimitiveRunner.PreviewRadiusMul），尺寸=真实几何、朝向=结算 forward。
    /// 施法模式消费端（松手打准星 Cast）归 10 单/ G3，本门面只做预览呈现。
    /// </summary>
    public static class DdAimFeedbackPreview
    {
        private static DdAimFeedbackDriver s_driver;
        private static GameObject s_root;

        /// <summary>当前是否有活动预览会话。</summary>
        public static bool IsActive
        {
            get { return s_driver != null && s_driver.SessionActive; }
        }

        /// <summary>开始/刷新瞄准反馈预览（幂等；plan 或 caster 为 null 等价 EndPreview）。</summary>
        public static void BeginPreview(SkillPrimitivePlan plan, Player caster)
        {
            if (plan == null || caster == null)
            {
                EndPreview();
                return;
            }
            EnsureDriver();
            if (s_driver != null) s_driver.Begin(plan, caster);
        }

        /// <summary>
        /// **G1/D5a 战斗路径重载**：吃原始 plan + **与结算同源的缩放倍率**（调用方经
        /// <c>SkillPrimitiveRunner.PreviewRadiusMul</c> 取，禁自算），内部派生
        /// <see cref="RangeGeometry"/>（缩放后几何 + 锚点/朝向快照）并交给驱动。
        /// 与旧签名的差别：① 尺寸 = 缩放后几何（含被动 RadiusMult，不再少乘）；
        /// ② 锥/线朝向改吃结算 forward（水平化）；③ 形状/合法性来自几何快照（退化 → 不画假形状，只告警一次）。
        /// 旧签名 <c>BeginPreview(plan, caster)</c> 保留给工坊编辑器（SkillForgePanel 零改动，编辑器无结算语义）。
        /// 幂等：mul/形状变化时重调即可（驱动按形状换网格，不逐帧建销毁）。
        /// </summary>
        public static void BeginPreview(SkillPrimitivePlan plan, float radiusMul, Player caster)
        {
            if (plan == null || caster == null)
            {
                EndPreview();
                return;
            }
            Vector3 origin = caster.transform.position;
            Vector3 forward = caster.transform.forward;
            RangeGeometry geometry = RangeGeometryRules.Build(
                plan.Targeting,
                radiusMul,
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(forward.x, forward.y, forward.z));
            EnsureDriver();
            if (s_driver != null) s_driver.Begin(geometry, caster);
        }

        /// <summary>结束预览（编辑器关面板 / G16 PreCast 松手打断）。</summary>
        public static void EndPreview()
        {
            if (s_driver != null) s_driver.End();
        }

        private static void EnsureDriver()
        {
            if (s_driver != null) return;
            if (s_root == null)
            {
                s_root = new GameObject("DdAimFeedbackRoot");
                UnityEngine.Object.DontDestroyOnLoad(s_root);
            }
            s_driver = s_root.AddComponent<DdAimFeedbackDriver>();
        }
    }

    /// <summary>
    /// 瞄准反馈驱动（本文件唯一 MonoBehaviour）：持有投影/目标光环/落点环/最大释放范围圈四个视觉槽，
    /// 每帧重算瞄准点/目标/越界判定并统一染色。生命周期 = 会话制（Begin 创建与换形、End 全销毁）。
    /// 全部视觉件挂在 DDOL 根下，场景切换不丢；纯 MeshRenderer 零碰撞体（raycastTarget 铁律）。
    /// </summary>
    public sealed class DdAimFeedbackDriver : MonoBehaviour
    {
        // ---------- 会话态 ----------
        private SkillPrimitivePlan _plan;
        private Player _caster;
        /// <summary>
        /// G1 战斗路径几何快照（null = 编辑器旧签名会话）。非 null 即「战斗路径」：
        /// 锥/线朝向吃结算 forward（D5a），尺寸/形状均来自缩放后几何。
        /// </summary>
        private RangeGeometry _geometry;
        private AimShapeSpec _shape;
        private bool _active;

        // ---------- 视觉槽（圆/锥/线共用投影槽，换形即换网格与贴图） ----------
        // Stage C（2026-12-20）：三形状统一改成 skeleton 纹样皮肤（不再用 visual4 的描边件/透空闸，
        // 旧 visual4 口径由本皮肤取代）：
        //   · _areaGo = 投影件：圆 = 单位盘 + skeleton_zone；线 = UV 线带 + skeleton_line；扇 = UV 扇面 + skeleton_cone；
        //     材质统一 body 混合（SoulRingVisual.CreateTintedDiscMaterial），低 alpha 单源；
        //   · 每把会话/换形由 SwapAreaMesh 换网格与贴图（旧材质即时 Destroy，防编辑器反复换形泄漏）。
        private GameObject _areaGo;
        private MeshFilter _areaFilter;
        private Material _areaMat;
        private MeshRenderer _areaRenderer;
        private string _areaTexKey = "";

        private GameObject _targetGo;   // G14② 新造：目标脚底光环（材质染色）
        private MeshFilter _targetFilter;
        private Material _targetMat;

        private GameObject _aimGo;      // 落点环（准星落点提示 + C27 越界转红载体）
        private MeshFilter _aimFilter;
        private Material _aimMat;

        // 最大释放范围圈（追加片 A）：点选技的「能放多远」界限，圆心吃施法者 transform.position（同结算 origin）。
        // 显隐三条件全在 Core（AimFeedbackRules.ShouldShowRangeRing）：战斗路径 + enemy_circle_point + 射程 > 0。
        // Stage C 起材质 = 魂环窄槽花纹环带（CreateTintedDiscMaterial），非旧线框材质。
        private GameObject _rangeGo;
        private MeshFilter _rangeFilter;
        private Material _rangeMat;

        private bool _lastBoundsOut;
        private string _lastBoundsReason = "";
        private bool _warnedInvalidShape;
        private bool _warnedHoverQuery;  // 准星查询异常 once 闩：首次告警、恢复后复位（禁 60 次/秒刷屏）

        // ---------- 调色板（单一真源：AimTint → Color 唯一映射点，禁在别处再写一份色表） ----------
        private static readonly Color TintGreen = new Color(0.30f, 1f, 0.35f, 0.85f);
        private static readonly Color TintRed = new Color(1f, 0.30f, 0.22f, 0.85f);
        private static readonly Color TintNeutral = new Color(0.55f, 0.80f, 1f, 0.70f);

        private static Color ColorOf(AimTint tint)
        {
            switch (tint)
            {
                case AimTint.Green: return TintGreen;
                case AimTint.Red: return TintRed;
                default: return TintNeutral;
            }
        }

        private const float GroundLift = 0.05f;
        private const float TargetMarkerRadius = 1.4f;
        private const float AimMarkerRadius = 0.5f;

        public bool SessionActive
        {
            get { return _active; }
        }

        /// <summary>开始/刷新会话（编辑器旧签名：原始 plan + 相机落点朝向；零行为改动）。</summary>
        public void Begin(SkillPrimitivePlan plan, Player caster)
        {
            _geometry = null;
            _plan = plan;
            BeginSession(AimFeedbackRules.ShapeOf(plan != null ? plan.Targeting : null), caster);
        }

        /// <summary>
        /// 开始/刷新会话（G1 战斗路径：缩放后几何 + 结算 forward）。形状/合法性取 geometry.Shape 单源，
        /// 不再从 plan 现推；退化几何（IsValid=false）照样开会话——RefreshVisuals 的一次告警闩会报一次且不画投影。
        /// </summary>
        public void Begin(RangeGeometry geometry, Player caster)
        {
            _geometry = geometry;
            _plan = null; // 战斗路径以几何快照为准，不持原始 plan（避免拿未缩放计划二次推算尺寸）
            BeginSession(geometry != null ? geometry.Shape : AimShapeSpec.None, caster);
        }

        private void BeginSession(AimShapeSpec shape, Player caster)
        {
            _caster = caster;
            EnsureVisuals();
            // G2 端内回归修复：**每次开会话都换网格**（不再只按「形状是否变化」懒换）。
            // 旧写法漏了「End() 销毁视觉件后 _shape 仍留着上一把的值」这一格：下一把同形状会话
            // 会复用 EnsureVisuals 新建的、sharedMesh == null 的投影件 ⇒ 投影永远不可见（第 2 把起全瞎）。
            // SwapAreaMesh 同网格重复赋值是廉价的，不做优化换正确性。
            SwapAreaMesh(shape);
            _shape = shape;
            _active = true;
            _warnedInvalidShape = false;
            _warnedHoverQuery = false;
            RefreshVisuals();
        }

        /// <summary>结束会话：全视觉槽销毁，材料实例释放（范式同 DdSealVfx OnDestroy）。</summary>
        public void End()
        {
            _active = false;
            _plan = null;
            _caster = null;
            _geometry = null;
            // 形状态随视觉件一起归零：保留下一次会话的网格必定被重新装配（与 BeginSession 的强制换网格双保险）
            _shape = AimShapeSpec.None;
            DestroyVisuals();
        }

        void Update()
        {
            if (!_active) return;
            if (_caster == null || _caster.IsDead() || Player.m_localPlayer != _caster)
            {
                End();
                return;
            }
            RefreshVisuals();
        }

        void OnDestroy()
        {
            DestroyVisuals();
        }

        // ---------- 每帧刷新：瞄准点 → 越界判定 → 目标查询 → 呈现裁决 → 统一染色摆位 ----------

        private void RefreshVisuals()
        {
            // 编辑器（模态面板开）只投范围投影、不查目标（射线会穿过面板命中世界，标错目标）；
            // 运行时 PreCast（面板关）才查准星目标。目标查询 = 单条相机射线 + GetComponentInParent。
            bool queryTarget = !UiModalStack.IsAnyOpen;
            Vector3 aimPoint = SkillProjectiles.AimPoint(_caster);
            Vector3 casterAnchor = CasterAnchor();
            AimBoundsVerdict bounds = AimBoundsProbeRegistry.Probe(aimPoint); // 判定吃原始射线点，不吃吸附后的视觉点

            Character target = null;
            if (queryTarget)
            {
                target = ResolveHoverTarget();
            }

            // G14② 判定距离原点与真实结算同口径（SkillTargetQuery）：圆域 = 圆心（ResolveCenter 语义，
            // self=自身锚点含 offset / point=落点 / target=准星目标，拿不到回退落点），
            // 锥/线 = 自身锚点（origin + dir×Offset）。
            Vector3 judgeOrigin = _shape.Kind == AimShapeKind.Circle
                ? CircleCenter(aimPoint, casterAnchor, target)
                : casterAnchor;
            float dist = target != null ? HorizontalDistance(judgeOrigin, target.transform.position) : 0f;
            AimTargetVerdict verdict = AimFeedbackRules.TargetVerdict(
                AimFeedbackRules.EffectiveRangeOf(_shape), target != null, dist);
            AimPresentation pres = AimFeedbackRules.PresentationOf(verdict, bounds.OutOfBounds);
            ApplyTint(ColorOf(pres.Tint));

            bool hasShape = _shape.Kind != AimShapeKind.None && _shape.IsValid;
            // 贴地投影：视觉锚点向下吸附地面（编辑器回退落点悬空 1.15m，运行时射线可能打墙半腰）；
            // 越界/深度判定仍用原始 aimPoint，吸附只作用于视觉摆位。
            Vector3 visualAim = SnapToGround(aimPoint);
            if (_areaGo != null)
            {
                _areaGo.SetActive(hasShape && pres.ShowProjection);
                if (hasShape && pres.ShowProjection) PlaceArea(visualAim, casterAnchor, target);
            }
            if (_aimGo != null)
            {
                _aimGo.SetActive(hasShape);
                if (hasShape) _aimGo.transform.position = visualAim + Vector3.up * GroundLift;
            }
            if (_targetGo != null)
            {
                _targetGo.SetActive(target != null);
                if (target != null) _targetGo.transform.position = target.transform.position + Vector3.up * GroundLift;
            }

            // A 最大释放范围圈（第 4 视觉槽）：只给「点选技的战斗路径」画，编辑器（_geometry == null）零变化。
            // 显隐/口径全部走 Core 纯函数；越界时投影会藏但这个圈照显——它表达的是「施法者能放多远」，
            // 与落点是否越界无关（颜色仍随 Tint 一起变红）。
            if (_rangeGo != null)
            {
                SkillTargeting rangeKind = _geometry != null ? _geometry.Kind : SkillTargeting.None;
                bool showRange = _caster != null
                    && AimFeedbackRules.ShouldShowRangeRing(_geometry != null, rangeKind, _shape.Range);
                _rangeGo.SetActive(showRange);
                if (showRange)
                {
                    // 圆心 = caster.transform.position（与结算 origin = overrideOrigin ?? caster.transform.position 同源）；
                    // **禁 CasterAnchor()**——它含 TargetingPlan.Offset（自身锚点前向偏移），点选技的射程不是从偏移点量的。
                    _rangeGo.transform.position = _caster.transform.position + Vector3.up * GroundLift;
                    _rangeGo.transform.rotation = Quaternion.identity;
                    // Stage C：窄槽环带贴图带心归一 GroundBandCenterNorm=0.90 ⇒ scale = 射程 / 0.90 使带心恰好在射程上；
                    // 尺寸仍只吃已缩放的 _shape.Range（禁再乘倍率、禁钳制）。
                    float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;
                    _rangeGo.transform.localScale = new Vector3(bandScale, bandScale, bandScale);
                }
            }

            // 无效形状只告警一次/会话（编辑器改参中途常见，不刷屏）
            if (!hasShape && _shape.Kind != AimShapeKind.None && !_warnedInvalidShape)
            {
                _warnedInvalidShape = true;
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[AimFeedback] 瞄准投影参数退化（半径/张角/长度缺失），跳过预览（不静默画假形状）");
            }

            // C27 越界状态变化才写日志（拒绝原因供日志与 15 单 UI 提示消费）
            if (bounds.OutOfBounds != _lastBoundsOut || !string.Equals(bounds.Reason, _lastBoundsReason, StringComparison.Ordinal))
            {
                _lastBoundsOut = bounds.OutOfBounds;
                _lastBoundsReason = bounds.Reason;
                if (bounds.OutOfBounds && DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[AimFeedback] 瞄准点越界：" + (string.IsNullOrEmpty(bounds.Reason) ? "未给原因" : bounds.Reason));
                }
            }
        }

        // ---------- 摆位（形状几何与 SkillTargetQuery 同口径） ----------

        private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)
        {
            switch (_shape.Kind)
            {
                case AimShapeKind.Circle:
                {
                    // B 所见即所落：点选技的预览圆心先过结算同口径的射程钳制（Core 纯函数）再摆位。
                    // 锥/线不走这段：它们的结算不吃「落点钳制」（锥吃 range 选敌闸、线吃 length 矩形带）。
                    Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));
                    _areaGo.transform.position = center + Vector3.up * GroundLift;
                    _areaGo.transform.rotation = Quaternion.identity;
                    _areaGo.transform.localScale = new Vector3(_shape.Radius, _shape.Radius, _shape.Radius);
                    break;
                }
                case AimShapeKind.Cone:
                {
                    // 半径 = 缩放后 Range（无限距锥走单源 ProjectionDepthOf 钳后的瞄准距离，不另算）。
                    float depth = AimFeedbackRules.ProjectionDepthOf(_shape, HorizontalDistance(casterAnchor, aimPoint));
                    _areaGo.transform.position = casterAnchor + Vector3.up * GroundLift;
                    _areaGo.transform.rotation = Quaternion.LookRotation(AreaForward(aimPoint, casterAnchor), Vector3.up);
                    _areaGo.transform.localScale = new Vector3(depth, 1f, depth);
                    break;
                }
                case AimShapeKind.Line:
                {
                    // 带 UV 的 skeleton_line 线带平铺地面：长轴 z: 0→Length、宽轴 x: ±Width/2，起点在施法者。
                    _areaGo.transform.position = casterAnchor + Vector3.up * GroundLift;
                    _areaGo.transform.rotation = Quaternion.LookRotation(AreaForward(aimPoint, casterAnchor), Vector3.up);
                    _areaGo.transform.localScale = new Vector3(_shape.Width, 1f, _shape.Length);
                    break;
                }
            }
        }

        /// <summary>
        /// 锥/线朝向单点决策（两路，各不相同）：
        ///   战斗路径（G1 新重载，_geometry != null）→ <see cref="SettlementForward"/> = 结算 forward（D5a）；
        ///   编辑器旧路（_geometry == null）→ 相机落点方向（工坊面板无结算语义，零行为改动）。
        /// </summary>
        private Vector3 AreaForward(Vector3 aimPoint, Vector3 casterAnchor)
        {
            return _geometry != null ? SettlementForward() : HorizontalDir(casterAnchor, aimPoint);
        }

        /// <summary>
        /// D5a：结算 forward（**每帧实时**读、水平化）。真源 = SkillTargetProvider 结算侧
        /// `overrideForward ?? caster.transform.forward`（运行期 ctx.Forward = player.transform.forward），
        /// 预览读同一 transform ⇒ 松手那一刻与实际命中方向同源（横移不跑偏）。
        /// </summary>
        private Vector3 SettlementForward()
        {
            Vector3 fwd = _caster != null ? _caster.transform.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) return Vector3.forward;
            return fwd.normalized;
        }

        /// <summary>
        /// B 落点预览钳制：把点选圆域的**预览圆心**挪到结算真正会落的位置（所见即所落）。
        /// 闸 = Core 纯函数 <see cref="AimFeedbackRules.ShouldClampPointToRange"/>（战斗路径 + enemy_circle_point
        /// + 圆心锚点 = 落点 + 缩放后射程 &gt; 0）；原点吃 `_caster.transform.position`（宿主 ClampToRange 的实参
        /// = overrideOrigin ?? caster.transform.position），**不用 CasterAnchor()**——它含 TargetingPlan.Offset。
        /// 编辑器会话（_geometry == null）与锥/线/自身锚定圆域一律原样返回（零行为变化）。
        /// </summary>
        private Vector3 ClampCircleCenter(Vector3 center)
        {
            if (_caster == null) return center;
            SkillTargeting kind = _geometry != null ? _geometry.Kind : SkillTargeting.None;
            if (!AimFeedbackRules.ShouldClampPointToRange(_geometry != null, kind, _shape.Anchor, _shape.Range)) return center;
            Vector3 origin = _caster.transform.position;
            DdVec3 clamped = AimFeedbackRules.ClampPointToRange(
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(center.x, center.y, center.z),
                _shape.Range);
            return new Vector3(clamped.X, clamped.Y, clamped.Z);
        }

        private Vector3 CircleCenter(Vector3 aimPoint, Vector3 casterAnchor, Character target)
        {
            switch (_shape.Anchor)
            {
                case AimAnchorKind.AimPoint: return aimPoint;
                case AimAnchorKind.Target:
                    // center=target 拿不到准星目标时回退落点（与 SkillTargetQuery.ResolveCenter 同口径）
                    return target != null ? target.transform.position : aimPoint;
                default: return casterAnchor;
            }
        }

        /// <summary>自身锚点 = 施法者位置。</summary>
        private Vector3 CasterAnchor()
        {
            if (_caster == null) return Vector3.zero;
            return _caster.transform.position;
        }

        private static Vector3 HorizontalDir(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) return Vector3.forward;
            return d.normalized;
        }

        /// <summary>视觉锚点向下吸附地面（24m 探测，范式同 BossMechanicRuntime.SnapToGround）；未命中保持原样不硬钳。</summary>
        private static Vector3 SnapToGround(Vector3 point)
        {
            RaycastHit hit;
            if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out hit, 24f))
            {
                return hit.point;
            }
            return point;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ---------- 目标查询（G14② 消费输入；单条相机射线，不干扰原版悬停） ----------

        private Character ResolveHoverTarget()
        {
            Character result = null;
            try
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    RaycastHit hit;
                    if (Physics.Raycast(ray, out hit, 80f))
                    {
                        var ch = hit.collider != null ? hit.collider.GetComponentInParent<Character>() : null;
                        if (ch != null && ch != _caster && !ch.IsDead()) result = ch;
                    }
                }
            }
            catch (Exception e)
            {
                if (!_warnedHoverQuery)
                {
                    _warnedHoverQuery = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[AimFeedback] hover target query failed: " + e.Message);
                }
                return null;
            }
            _warnedHoverQuery = false; // 本轮查询未抛异常 → 闩复位，下次再失败再报一次
            return result;
        }

        // ---------- 视觉零件创建/换形/染色/销毁（生命周期驱动，范式同既有 Vfx） ----------

        private void EnsureVisuals()
        {
            if (_areaGo == null)
            {
                // 投影件材质由 SwapAreaMesh 按形状创建（body 混合 + skeleton 贴图）；此处只建无材质壳。
                _areaGo = NewBareVisual("Area", out _areaFilter, out _areaRenderer);
                _areaMat = null;
                _areaTexKey = "";
            }
            if (_targetGo == null)
            {
                _targetGo = NewVisual("Target", out _targetFilter, out _targetMat, TintGreen);
                _targetFilter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();
                _targetGo.transform.localScale = new Vector3(TargetMarkerRadius, TargetMarkerRadius, TargetMarkerRadius);
                _targetGo.SetActive(false);
            }
            if (_aimGo == null)
            {
                _aimGo = NewVisual("Aim", out _aimFilter, out _aimMat, TintNeutral);
                _aimFilter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();
                _aimGo.transform.localScale = new Vector3(AimMarkerRadius, AimMarkerRadius, AimMarkerRadius);
            }
            if (_rangeGo == null)
            {
                // Stage C：最大释放范围圈改魂环同款地面窄槽花纹环带（单位盘 + 最窄桶贴图 + body 混合材质）。
                // 颜色沿用原射程圈取色链（ApplyTint 写 tint）；贴地摆放与缩放由 RefreshVisuals 每帧更新。
                _rangeGo = NewBareVisual("Range", out _rangeFilter, out MeshRenderer rangeRenderer);
                Texture2D bandTex = SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex);
                _rangeMat = SoulRingVisual.CreateTintedDiscMaterial(TintNeutral, bandTex);
                _rangeFilter.sharedMesh = SoulRingVisual.GetUnitDiscMesh();
                if (_rangeMat != null) rangeRenderer.sharedMaterial = _rangeMat;
                _rangeGo.SetActive(false); // 显隐由 RefreshVisuals 每帧判定（先关防一帧脏显示）
            }
        }

        private void SwapAreaMesh(AimShapeSpec shape)
        {
            if (_areaFilter == null) return;
            Mesh mesh;
            string texKey;
            switch (shape.Kind)
            {
                case AimShapeKind.Circle:
                    mesh = SoulRingVisual.GetUnitDiscMesh();
                    texKey = ZoneCircleRules.SkeletonZoneKey;
                    break;
                case AimShapeKind.Cone:
                    mesh = ProcAssets.GetOrCreateAimPreviewConeMesh(shape.AngleDeg);
                    texKey = ZoneCircleRules.SkeletonConeKey;
                    break;
                case AimShapeKind.Line:
                    mesh = ProcAssets.GetOrCreateAimPreviewLineMesh();
                    texKey = ZoneCircleRules.SkeletonLineKey;
                    break;
                default:
                    mesh = null;
                    texKey = "";
                    break;
            }
            _areaFilter.sharedMesh = mesh;
            if (!string.Equals(texKey, _areaTexKey, StringComparison.Ordinal))
            {
                if (_areaMat != null)
                {
                    UnityEngine.Object.Destroy(_areaMat); // 换形换贴图：旧实例材质即时释放，防编辑器反复切换泄漏
                    _areaMat = null;
                }
                if (mesh != null)
                {
                    Texture2D tex = ZoneCircleTextureLibrary.GetVfxTexture(texKey);
                    _areaMat = SoulRingVisual.CreateTintedDiscMaterial(
                        WithAlpha(TintNeutral, AimFeedbackRules.ProjectionSkeletonAlpha), tex);
                    if (_areaRenderer != null) _areaRenderer.sharedMaterial = _areaMat;
                }
                _areaTexKey = texKey;
            }
        }

        /// <summary>新视觉壳（挂 DDOL 根下）：纯 MeshRenderer，零碰撞体零 UI Graphic（raycastTarget 铁律）；材质由调用方装配。</summary>
        private GameObject NewBareVisual(string name, out MeshFilter filter, out MeshRenderer renderer)
        {
            var go = new GameObject("dd_aim_" + name.ToLowerInvariant());
            go.transform.SetParent(transform, false);
            filter = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        /// <summary>线框材质视觉件（目标光环 / 落点环，行为不变）：torus 网格有 UV，走 GetRangeWireMaterial。</summary>
        private GameObject NewVisual(string name, out MeshFilter filter, out Material mat, Color color)
        {
            MeshRenderer renderer;
            GameObject go = NewBareVisual(name, out filter, out renderer);
            mat = ProcAssets.GetRangeWireMaterial(color);
            if (mat != null) renderer.sharedMaterial = mat;
            return go;
        }

        /// <summary>同色改 alpha（投影件低 alpha 与目标/落点/射程圈原 alpha 共用一份 tint 色相）。</summary>
        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }

        private void ApplyTint(Color tint)
        {
            // 投影件：同色但低 alpha（AimFeedbackRules.ProjectionSkeletonAlpha 单源）；
            // 目标环 / 落点环 / 射程圈：吃绿/红/中性原 alpha（颜色语义不变）。
            if (_areaMat != null) ProcAssets.SetMaterialColor(_areaMat, WithAlpha(tint, AimFeedbackRules.ProjectionSkeletonAlpha));
            if (_targetMat != null) ProcAssets.SetMaterialColor(_targetMat, tint);
            if (_aimMat != null) ProcAssets.SetMaterialColor(_aimMat, tint);
            if (_rangeMat != null) ProcAssets.SetMaterialColor(_rangeMat, tint); // 射程圈随绿/红/中性一起变
        }

        private void DestroyVisuals()
        {
            DestroyVisual(ref _areaGo, ref _areaMat, ref _areaFilter);
            DestroyVisual(ref _targetGo, ref _targetMat, ref _targetFilter);
            DestroyVisual(ref _aimGo, ref _aimMat, ref _aimFilter);
            DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter); // 实例材质显式释放（CreateTintedDiscMaterial 每次 new）
            _areaRenderer = null;
            _areaTexKey = "";
        }

        private static void DestroyVisual(ref GameObject go, ref Material mat, ref MeshFilter filter)
        {
            filter = null;
            if (mat != null)
            {
                UnityEngine.Object.Destroy(mat); // 实例材质显式释放（范式同 DdSealVfx.OnDestroy）
                mat = null;
            }
            if (go != null)
            {
                UnityEngine.Object.Destroy(go);
                go = null;
            }
        }
    }
}
