using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G4（R3 / D4「双层诚实指示」）—— 渲染层。
    //
    // 三层分治（规格书 §4）：本文件属「真实几何层」，与演出层（DdPrimitiveChannel 的每脉冲 0.85R
    // 膨胀环、DdNovaRing、万剑归宗的环绕飞剑）**零重叠**：演出层本片未动一行。
    //
    // 双层语义（D4 拍板，规格书 §1 / §5-G4）：
    //   · **外圈 = 恒真范围边界**：尺寸逐字段来自 G1 <see cref="RangeGeometry"/>（**已含 mul**），
    //     无任何 progress 因子、无钳制、无第二份尺寸换算 ——「所见即所伤」的那一层，越稳定越可信。
    //   · **内圈 = 成长填充**：外圈尺寸 × <see cref="DdChannelBase.ChannelProgress01"/>（钳 [0,1]）。
    //     万剑归宗吃计数态（SwordCount / MaxSwordCount），其余吃秒数态（elapsed / maxDuration）。
    //   不做「真实范围随引导成长」的机制（D4 明确不承诺）：内圈永远 ≤ 外圈。
    //
    // 生命周期纪律（规格书 §5-G4-2 / R7 防泄漏）：
    //   · 以 **dd_channel GameObject 为父**的子节点 ⇒ 宿主 Release / Cancel / 打断 / OnDestroy 自动继承；
    //   · **无独立 TTL**：本文件不写 `expireAt` / 不排 `Destroy(gameObject, …)` / 不用 `Invoke`；
    //     宿主 `Destroy(gameObject, 2f)` 的 2s 尾巴里靠 <see cref="DdChannelBase.ChannelFinished"/> 立刻隐；
    //   · `GetGlowMaterial` / 工厂 每次 new 一份实例材质 ⇒ OnDestroy 必须显式 Destroy 自己那三份
    //     （外线框 / 内线框 / Slice 6 圆外圈环带）。
    //
    // 禁令边界（规格书 §0.2 / §5-G2-4）：不新拼任何立体物（禁 CreatePrimitive / 禁 new Mesh / 禁 MeshCollider）。
    // 旧线框仍用 ProcAssets 现成网格 + GetRangeWireMaterial；Slice 6 起圆外圈环带改用 SoulRingVisual 共享单位圆盘 +
    // GetOrCreateGroundBodyTexture（最窄桶 3）+ CreateTintedDiscMaterial（body 工厂）；属规格豁免、仍禁新拼立体物。
    //
    // 几何来源：**禁在渲染侧判子类**（G43 教训：`as DdChargedSwords` 对新引导子类静默失效），
    // 一律经 <see cref="DdChannelBase.ChannelGeometry"/> / <see cref="DdChannelBase.ChannelProgress01"/> /
    // <see cref="DdChannelBase.TryGetChannelAimPoint"/> 三个只读访问器。
    // ============================================================================================

    /// <summary>
    /// 引导期双层范围指示器（规格书 §5-G4-2）：挂在 `dd_channel` 下的纯视觉子节点，每帧读宿主访问器。
    /// </summary>
    public sealed class DdChannelRangeIndicator : MonoBehaviour
    {
        /// <summary>贴地间隙（米）：与领域边界/瞬时余留共用同一常量，同屏线框抬同高。</summary>
        private const float Lift = RangeVfxBudgetRules.GroundGapMeters;

        private DdChannelBase _host;

        private GameObject _outerRing;
        private GameObject _innerRing;
        private MeshFilter _outerFilter;
        private MeshFilter _innerFilter;
        private MeshRenderer _outerRenderer;
        private MeshRenderer _innerRenderer;
        private Material _outerMat;
        private Material _innerMat;
        // Slice 6：圆引导的「最大范围外圈」地面窄槽花纹环带（带心对齐真实半径）
        private GameObject _outerBand;
        private MeshRenderer _outerBandRenderer;
        private Material _outerBandMat;

        private AimShapeKind _meshKind = AimShapeKind.None;
        private float _meshAngle;
        private string _element = "";
        private ZoneCircleVfx _circle;

        /// <summary>
        /// 挂接点唯一入口：两个 ctx 引导创建点（<see cref="SkillProjectiles.BeginPrimitiveChannel"/> /
        /// <see cref="SkillProjectiles.BeginChargedSwordsFromContext"/>）在通道组件初始化之后调用。
        /// 旧兜底路径 <see cref="SkillProjectiles.BeginChannel"/> 不接——那条路径的几何恒 IsValid=false，本组件会自己隐藏。
        /// </summary>
        /// <param name="host">宿主引导组件（必须是 `dd_channel` 上的那个；指示器作为它的子节点）。</param>
        /// <param name="color">表现色（挂接点已解析的 presentation 色，与宿主脉冲环同色，不另取一份；供内圈/旧行为）。</param>
        /// <param name="outerColor">外圈真实边界色（D14 Slice 4b：魂环年份色；挂接点按 year→ZoneCircleRules.TryOuterRingColor，year&lt;=0 回退表现色）。</param>
        /// <param name="element">元素词（供圆引导法阵：由 ZoneCircleVfx 走 SkillProjectiles.ElementColor 单源）。</param>
        public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)
        {
            if (host == null) return null;

            // 以 dd_channel GO 为父：宿主销毁即连带销毁，本组件不自建生命周期（R7 防泄漏的主防线）
            var go = new GameObject("dd_channel_range");
            go.transform.SetParent(host.transform, false);

            var c = go.AddComponent<DdChannelRangeIndicator>();
            c._host = host;
            c._element = element ?? "";
            // D14（Slice 4b）：外圈真实边界吃挂接点传进来的魂环年份色（outerColor）；内圈仍旧表现色 color。
            c._outerMat = ProcAssets.GetRangeWireMaterial(WithAlpha(outerColor, ChannelRangeRules.OuterAlpha));
            c._innerMat = ProcAssets.GetRangeWireMaterial(WithAlpha(color, ChannelRangeRules.InnerAlpha));
            c._outerRing = CreateRing(go.transform, "dd_channel_outer_boundary", c._outerMat,
                out c._outerFilter, out c._outerRenderer);
            c._innerRing = CreateRing(go.transform, "dd_channel_inner_progress", c._innerMat,
                out c._innerFilter, out c._innerRenderer);
            // Slice 6：圆引导外圈改魂环同款「地面窄槽花纹环带」（颜色仍 outerColor 年份色）。
            // 固定取最窄桶 3（SoulRingGroundBandRules.BucketOf(6)==3），不走 Pick*（不随玩家 cfg 显示风格漂移）；
            // 带心对齐真实半径由 ApplyOuter 的 scale = R / GroundBandCenterNorm 保证。
            c._outerBandMat = SoulRingVisual.CreateTintedDiscMaterial(WithAlpha(outerColor, ChannelRangeRules.OuterAlpha),
                SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex));
            c._outerBand = CreateBand(go.transform, "dd_channel_outer_band", c._outerBandMat, out c._outerBandRenderer);
            host.BindRangeIndicator(c);
            return c;
        }

        /// <summary>
        /// Slice 4b：宿主结束/打断时的统一通知（幂等）：外圈立即隐，旋转法阵走 0.5s 淡出。
        /// 由 <see cref="DdChannelBase.Release"/> / <see cref="DdChannelBase.Cancel"/> 调用（Cancel 同帧 Destroy 也来得及先脱离宿主）。
        /// </summary>
        public void NotifyHostFinished()
        {
            SetShown(false);
            if (_circle != null) _circle.BeginFade();
        }

        void Update()
        {
            // 宿主已结算/取消/打断（含 Destroy 延迟期）⇒ 立刻收摊，不留 2s 鬼影
            if (_host == null || _host.ChannelFinished)
            {
                SetShown(false);
                // Slice 4b：外圈当帧隐；法阵走 0.5s 淡出（BeginFade 幂等）
                if (_circle != null) _circle.BeginFade();
                return;
            }

            RangeGeometry geo = _host.ChannelGeometry;
            if (geo == null || !geo.IsValid || geo.Shape.Kind == AimShapeKind.None)
            {
                // 无 ctx 的旧兜底路径 / 几何退化 ⇒ 不画（宁可不画，不画假形状）
                SetShown(false);
                if (_circle != null) _circle.SetShown(false);
                return;
            }

            AimShapeSpec shape = geo.Shape;
            Vector3 caster = ToVector(geo.Origin);
            Vector3 forward = ToVector(geo.Forward);
            Vector3 aimPoint;
            bool hasAim = _host.TryGetChannelAimPoint(out aimPoint);

            EnsureMesh(shape.Kind, shape.AngleDeg);
            SetShown(true);
            ApplyOuter(shape, caster, forward, hasAim, aimPoint);
            if (shape.Kind == AimShapeKind.Circle)
            {
                // Slice 4b（Q4）：仅 Circle 几何用旋转法阵替换旧内圈成长填充（Cone/Line 保留旧内圈行为）
                DriveCircle(shape, caster, hasAim, aimPoint, _host.ChannelProgress01);
            }
            else
            {
                // 非圆几何：不画法阵（若先前的圆几何闪过则隐藏）；旧内圈行为照旧
                if (_circle != null) _circle.SetShown(false);
                ApplyInner(shape, caster, forward, hasAim, aimPoint, _host.ChannelProgress01);
            }
        }

        /// <summary>
        /// 圆引导法阵（径向揭幕，替换旧内圈成长填充）：真实尺寸不缩放（localScale 恒 1），
        /// 从圆心向外逐渐显现（SetReveal），并保留淡入（SetAlpha）；进度单源
        /// <see cref="ZoneCircleRules.ScaleForProgress"/>（内部即 ChannelRangeRules.Clamp01，禁第二套判据）；
        /// 进度 1 → 外圈真实最大范围。外圈真实最大范围始终在（ApplyOuter 不碰 progress）。
        /// </summary>
        private void DriveCircle(AimShapeSpec shape, Vector3 caster, bool hasAim, Vector3 aimPoint, float progress01)
        {
            if (_innerRenderer != null) _innerRenderer.enabled = false;   // 圆：旧内圈成长填充隐藏（不删代码/材质，Cone/Line 仍用）
            if (_host == null) return;
            if (_circle == null)
            {
                _circle = ZoneCircleVfx.Spawn(_host.transform, shape.Radius, "channel", _element);
                if (_circle == null) return;
            }
            // Slice 5（B）：几何短暂 invalid 后恢复时重新显式（SetShown 幂等）；否则曾被隐的法阵会永久隐形。
            _circle.SetShown(true);
            // 法阵与真实外圈同心（圆半径 = 真实圆半径；圆心口径同 ApplyOuter 的 CircleCenter）
            Vector3 center = CircleCenter(shape.Anchor, caster, hasAim, aimPoint);
            _circle.transform.position = center + Vector3.up * (RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters);
            float grow = ZoneCircleRules.ScaleForProgress(progress01);
            _circle.SetReveal(grow);
            _circle.SetAlpha(ZoneCircleRules.ChannelCircleFadeInMinAlpha + (1f - ZoneCircleRules.ChannelCircleFadeInMinAlpha) * grow);
        }

        // ------------------------------------------------------------------------------------------
        // 外圈：恒真范围边界（本方法**不接触 progress**，签名里也没有它——外层恒真锁的锚点）
        // ------------------------------------------------------------------------------------------

        private void ApplyOuter(AimShapeSpec shape, Vector3 caster, Vector3 forward, bool hasAim, Vector3 aimPoint)
        {
            if (_outerBandRenderer != null) _outerBandRenderer.enabled = false;
            switch (shape.Kind)
            {
                case AimShapeKind.Circle:
                {
                    // 圆：半径 = geo.Shape.Radius（= radius×mul，已含缩放；禁再乘、禁钳制）
                    Vector3 center = CircleCenter(shape.Anchor, caster, hasAim, aimPoint);
                    // Slice 6：外圈 = 魂环同款地面窄槽花纹环带；带心对齐真实半径 ⇒ scale = R / GroundBandCenterNorm
                    //（所见半径 = 圆心到带心，带宽由贴图自带）；旧线框外圈仅 Cone/Line 继续使用。
                    _outerRenderer.enabled = false;
                    if (_outerBand != null)
                    {
                        float bandScale = shape.Radius / SoulRingVisual.GroundBandCenterNorm;
                        // Slice 10：外圈环带反向自转（与骨架外层正向相反；只转环带，不转内圈/外线框；
                        // 每帧基于上一帧朝向累积，Place 不再重置为 identity）
                        Quaternion bandRot = _outerBand.transform.rotation
                            * Quaternion.Euler(0f, -ZoneCircleRules.BoundaryRingDegPerSecond * Time.deltaTime, 0f);
                        Place(_outerBand, center + Vector3.up * Lift, bandRot, new Vector3(bandScale, bandScale, bandScale));
                        if (_outerBandRenderer != null) _outerBandRenderer.enabled = true;
                    }
                    break;
                }
                case AimShapeKind.Cone:
                {
                    // 扇：径向长度 = 缩放后 range（无限距 range=0 用预览同款深度钳，不拉成 80m）
                    float depth = ConeDepth(shape, caster, forward, hasAim, aimPoint);
                    Place(_outerRing, caster + Vector3.up * Lift,
                        FacingRotation(forward), new Vector3(depth, 1f, depth));
                    break;
                }
                case AimShapeKind.Line:
                {
                    // 线：length/width 分别吃缩放后字段（不另乘）
                    Vector3 anchor = caster;
                    Place(_outerRing, anchor + Vector3.up * (Lift + AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * shape.Width),
                        FacingRotation(forward), new Vector3(shape.Width, shape.Width * AimFeedbackRules.LineYSquash, shape.Length));
                    break;
                }
                default:
                    _outerRenderer.enabled = false;
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------
        // 内圈：成长填充（× progress01；永远 ≤ 外圈）
        // ------------------------------------------------------------------------------------------

        private void ApplyInner(AimShapeSpec shape, Vector3 caster, Vector3 forward, bool hasAim, Vector3 aimPoint, float progress01)
        {
            // 进度再钳一次只为抵挡宿主实现漂移：钳制单源 ChannelRangeRules（不在此写第二份除法/夹紧）
            float k = ChannelRangeRules.Clamp01(progress01);
            Vector3 anchor = caster + Vector3.up * Lift;
            switch (shape.Kind)
            {
                case AimShapeKind.Circle:
                {
                    // 自身进度环：圆心 = 施法者锚点（万剑归宗的落点圆在外圈，这一圈只报「聚了多少」）
                    float radius = shape.Radius * k;
                    Place(_innerRing, anchor, Quaternion.identity, new Vector3(radius, radius, radius));
                    break;
                }
                case AimShapeKind.Cone:
                {
                    float depth = ConeDepth(shape, caster, forward, hasAim, aimPoint) * k;
                    Place(_innerRing, anchor, FacingRotation(forward), new Vector3(depth, 1f, depth));
                    break;
                }
                case AimShapeKind.Line:
                {
                    float length = shape.Length * k;
                    Place(_innerRing,
                        anchor + Vector3.up * (AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * shape.Width),
                        FacingRotation(forward),
                        new Vector3(shape.Width, shape.Width * AimFeedbackRules.LineYSquash, length));
                    break;
                }
                default:
                    _innerRenderer.enabled = false;
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------
        // 摆位辅助（尺寸一律来自 geo.Shape，禁二次换算；与预览层/余留轮廓同口径）
        // ------------------------------------------------------------------------------------------

        /// <summary>摆一根线框。父链（dd_channel → 本组件）恒 identity TRS，故世界坐标直接可用。</summary>
        private static void Place(GameObject ring, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (ring == null) return;
            ring.transform.position = position;
            ring.transform.rotation = rotation;
            ring.transform.localScale = scale;
        }

        /// <summary>锥/线投影深度：圆域不消费；无限距锥按预览同款钳（基线 channel 技 range 均 &gt; 0 不触发）。</summary>
        private static float ConeDepth(AimShapeSpec shape, Vector3 caster, Vector3 forward, bool hasAim, Vector3 aimPoint)
        {
            Vector3 anchor = caster;
            float aimDistance = hasAim ? HorizontalDistance(anchor, aimPoint) : 0f;
            return AimFeedbackRules.ProjectionDepthOf(shape, aimDistance);
        }

        private static Vector3 CircleCenter(AimAnchorKind anchorKind, Vector3 casterAnchor, bool hasAim, Vector3 aimPoint)
        {
            // 三态同结算/预览口径：AimPoint ⇒ 准星落点（拿不到就退回自身锚点，绝不退回原点画错地方）
            if (anchorKind == AimAnchorKind.AimPoint) return hasAim ? aimPoint : casterAnchor;
            return casterAnchor;   // Caster / Target（引导期无选定目标，目标态退回自身锚点）
        }

        private static Quaternion FacingRotation(Vector3 forward)
        {
            Vector3 fwd = forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            return Quaternion.LookRotation(fwd.normalized, Vector3.up);
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Vector3 ToVector(DdVec3 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }

        // ------------------------------------------------------------------------------------------
        // 网格 / 显隐 / 释放
        // ------------------------------------------------------------------------------------------

        private void EnsureMesh(AimShapeKind kind, float angleDeg)
        {
            if (_meshKind == kind && Mathf.Abs(_meshAngle - angleDeg) < 0.01f) return;
            Mesh mesh;
            switch (kind)
            {
                // Slice 6：圆引导外圈已改魂环地面窄槽花纹环带（单独 GO），不再用 torus；
                // 此处赋魂环共享单位圆盘作网格槽占位（该 GO 在 Circle 时恒隐：旧线框外圈被 ApplyOuter 隐、旧内圈被 DriveCircle 隐）。
                case AimShapeKind.Circle: mesh = SoulRingVisual.GetUnitDiscMesh(); break;
                case AimShapeKind.Cone: mesh = ProcAssets.GetOrCreateConeSectorMesh(angleDeg); break;
                case AimShapeKind.Line: mesh = ProcAssets.GetOrCreateLineRibbonMesh(); break;
                default: mesh = null; break;
            }
            if (mesh == null) return;
            if (_outerFilter != null) _outerFilter.sharedMesh = mesh;
            if (_innerFilter != null) _innerFilter.sharedMesh = mesh;
            _meshKind = kind;
            _meshAngle = angleDeg;
        }

        private void SetShown(bool shown)
        {
            if (_outerRenderer != null) _outerRenderer.enabled = shown;
            if (_innerRenderer != null) _innerRenderer.enabled = shown;
            if (_outerBandRenderer != null) _outerBandRenderer.enabled = shown;
        }

        private static GameObject CreateBand(Transform parent, string name, Material mat, out MeshRenderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = SoulRingVisual.GetUnitDiscMesh();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.enabled = false;   // 首帧 ApplyOuter 摆好位置与缩放后再打开
            return go;
        }

        private static GameObject CreateRing(Transform parent, string name, Material mat,
            out MeshFilter filter, out MeshRenderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            filter = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.enabled = false;   // 首帧 EnsureMesh 摆好形状后再打开（不在原点闪一个未缩放的圈）
            return go;
        }

        void OnDestroy()
        {
            // Slice 4b：未走结束通知的销毁路径（宿主被直接销毁）兜底让法阵淡出；卸载守卫：退世界/切场景不淡出。
            if (_circle != null && ZNetScene.instance != null) _circle.BeginFade();
            // 实例材质必须显式释放（GetGlowMaterial 每次 new；不释放 = 长局泄漏，R7）
            if (_outerMat != null)
            {
                Destroy(_outerMat);
                _outerMat = null;
            }
            if (_innerMat != null)
            {
                Destroy(_innerMat);
                _innerMat = null;
            }
            if (_outerBandMat != null)
            {
                Destroy(_outerBandMat);
                _outerBandMat = null;
            }
        }
    }
}
