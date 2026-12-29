using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 瞬时范围技能「立体范围特效」——2.2m 高元素幕（仅本地玩家、仅 SkillDelivery.Instant、圆/线/扇）。
    //
    // 口径：
    //   · 挂点 = InstantRangeVfx.Spawn（本地玩家、瞬时、非引导/非响应式；与既有贴地「法阵即闪」并存，不改地面即闪）；
    //   · 三形状（3D 立幕，不是贴地平面），尺寸逐字段吃 RangeGeometryRules 的 AimShapeSpec（不重算不钳制）：
    //       A. Line   → 竖直元素幕墙（宽 = Width，高 = 2.2m），整体沿施法方向从脚下 0 推进到远端 Length；
    //       B. Circle → 竖直元素环幕（半径 = Radius，高 = 2.2m），半径从 0 向外涨开到 Radius；
    //       C. Cone   → 竖直元素弧幕（半径 = Range、跨角 = AngleDeg，高 = 2.2m），从脚下向外涨开。
    //   · 贴图 UV 映射：元素环纹贴图（element_fire/frost/lightning/poison）的「环纹角度 → 幕墙水平方向」、
    //     「环纹半径带 0.60~1.00 → 幕墙高度 0→2.2m」（纯函数 ZoneCircleRules.RangeVolumeRingUv）；
    //     直线墙把宽度方向映射到环纹的一段角度弧（±RangeVolumeLineArcDeg/2）。无元素/中性回退骨架贴图 +
    //     低调用淡色（通用微光幕）。
    //   · 流动表现（2026-12-22 修：禁用整图 UV 偏移 SetTextureOffset——极坐标采样点落在贴图中心半径带，
    //     整图平移会把采样点移出环带（采到透明区）⇒ 圆/扇几乎不可见）：
    //       · 圆幕 = 整圈绕本地 Y 轴慢转（旋转不改动顶点 UV，环带采样点始终留在带内）；
    //       · 扇面 = 小幅摆动（不整体慢转，避免弧幕偏离实际瞄准扇形）；
    //       · 直线 = 靠 localPosition.z 沿施放方向前移体现流动（不走贴图偏移）；
    //       · 拖尾层 = 角度/相位错开 + 低 alpha + 进度滞后（代替原 _uvTrail 偏移）。
    //   · 四元素差异化动法（全在 Update/UpdateCurtainSpin 里按 motion 分支，零堆分配）：
    //       fire      → 圆幕转得稍快（扇面小幅快摆）+ 拖尾角度错开；每帧亮度随机 0.7~1.3 抖动；少量向上火星；
    //       frost     → 圆幕慢转（扇面慢摆）+ 低频呼吸明暗（缓闪不抖）；少量慢速雪屑亮点；
    //       lightning → 每 0.06~0.1s 随机跳旋转/摆动角 + 每帧强频闪 0.4~1.3 + 偶发锯齿电弧折线（细 quad 段）；
    //       poison    → 圆幕慢转（扇面中速摆）+ 轻呼吸；少量毒泡向上慢浮；
    //       neutral   → 通用微光幕：慢转 + 低 alpha（无小光点）。
    //   · 不要突兀：起手 0.18s 涨开/推出（alpha 0.35→1）→ 保持 0.50s（=淡出时长，尘拍板）→ 0.5s 淡出；上下边缘顶点色 alpha 羽化；
    //     主线身后 1 层淡化残影（同网格、低 alpha、滞后退）；主幕淡出起主范围地面留一层贴地残光
    //     （0.7s 渐隐）→ 自毁；总寿命约 1.38s。
    //   · 不用 Unity ParticleSystem：小光点/电弧全部是预分配的少量 quad（共享单位圆盘网格 + 共享粒子光点贴图），
    //     自建幕墙网格按形状静态缓存复用（首次建，之后共享，不随实例销毁）；实例材质走
    //     SoulRingVisual.CreateTintedDiscMaterial（body alpha 混合），OnDestroy 只 Destroy 自己实例化的材质。
    //   · 本文件零异常捕获块；Update 零堆分配；仅本地（不广播、不新增 RPC、不动载荷）。
    // ============================================================================================

    /// <summary>瞬时范围技能「立体范围特效」渲染组件（每发一个宿主 GO，到时自毁）。</summary>
    public sealed class RangeVolumeVfx : MonoBehaviour
    {
        private enum Motion
        {
            Neutral = 0,
            Fire = 1,
            Frost = 2,
            Lightning = 3,
            Poison = 4,
        }

        // 自建幕墙网格静态缓存（按形状复用；锥形按张角精确值缓存）。共享只读，不随实例销毁。
        private static Mesh s_circleMesh;
        private static Mesh s_lineMesh;
        private static readonly Dictionary<float, Mesh> s_coneMeshes = new Dictionary<float, Mesh>(8);

        private AimShapeKind _shapeKind;
        private Motion _motion;
        private Color _elementColor;
        private float _lengthOrRadius;
        private float _width;
        private float _angleDeg;
        private float _height;
        private float _baseAlpha;
        private float _totalSeconds;

        private Material _matCurtain;
        private Material _matTrail;
        private Material _matSpark;
        private Material _matEmber;

        private Transform _curtainTr;
        private Transform _trailTr;
        private MeshRenderer _emberRenderer;

        private Transform[] _sparkTransforms;
        private MeshRenderer[] _sparkRenderers;
        private Vector3[] _sparkPos;
        private Vector3[] _sparkVel;
        private float[] _sparkLife;
        private float[] _sparkLifeMax;
        private float[] _sparkScale;
        private int _sparkCount;

        private Transform[] _arcTransforms;
        private MeshRenderer[] _arcRenderers;
        private Vector3[] _arcPoints;
        private float _arcTimer;
        private float _arcLife;

        private float _elapsed;
        private float _spinMainDeg;
        private float _spinTrailDeg;
        private float _lightningJumpTimer;

        /// <summary>探测用：本实例是否已进入自毁尾（仅供源码锁/后续观测）。</summary>
        public float ProbeElapsed { get { return _elapsed; } }

        /// <summary>
        /// 立体范围特效入口（由 <see cref="InstantRangeVfx.Spawn"/> 在本地玩家 + 瞬时分支内调用，与地面法阵即闪并存）。
        /// 返回 null = 非本地玩家 / 非瞬时 / 引导或响应式 / 形状退化 / 缺尺寸 / 贴图键未知。
        /// </summary>
        /// <param name="ctx">施放上下文（只读 Plan/Caster/Selection）。</param>
        /// <param name="impactCenter">结算落点（圆域 AimPoint 兜底用）。</param>
        /// <param name="shape">几何单源 RangeGeometryRules 派生的形状规格（逐字段吃，不重算不钳制）。</param>
        /// <param name="origin">施法者锚点（世界坐标）。</param>
        /// <param name="forward">施法朝向（未水平化；本组件自行水平化）。</param>
        /// <param name="tint">元素色（单源 SkillProjectiles.ElementColor）。</param>
        /// <param name="element">元素词（fire/frost/lightning/poison/空/其它）。</param>
        public static RangeVolumeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter, AimShapeSpec shape,
            Vector3 origin, Vector3 forward, Color tint, string element)
        {
            if (ctx == null || ctx.Plan == null || ctx.Caster == null) return null;
            if (ctx.Caster != Player.m_localPlayer) return null;
            if (ctx.Plan.Delivery == null) return null;
            if (ctx.Plan.Delivery.Kind != SkillDelivery.Instant) return null;
            if (ctx.Plan.Delivery.IsChannel || ctx.Plan.Delivery.IsReactive) return null;
            if (shape.Kind == AimShapeKind.None) return null;
            Vector3 anchorPos = shape.Kind == AimShapeKind.Circle
                ? CircleCenter(shape.Anchor, origin, impactCenter, ctx.Selection)
                : origin;
            return BuildVolume(shape, anchorPos, forward, tint, element);
        }

        /// <summary>
        /// 远端队友端入口（<see cref="CoopSyncManager.PlayRemoteCastVisual"/> 在既有 preset 闪之后调用）：
        /// 与本地 <see cref="Spawn"/> 共用同一 <see cref="BuildVolume"/>（同款三形状/四元素动法/拖尾余焰）。
        /// 本机不重播由 RPC 层 isLocalCaster 早退兜底，且本地挂点 <see cref="InstantRangeVfx.Spawn"/> 只服务本地玩家 ⇒ 不重复触发。
        /// 元素为载荷第 34 段（空 ⇒ 中性微光幕）；颜色用载荷 VfxRgb（同本地元素色来源）。
        /// </summary>
        public static RangeVolumeVfx SpawnRemote(Vector3 anchorPos, Vector3 forward, AimShapeSpec shape, Color tint, string element)
        {
            if (shape.Kind == AimShapeKind.None) return null;
            return BuildVolume(shape, anchorPos, forward, tint, element);
        }

        private static RangeVolumeVfx BuildVolume(AimShapeSpec shape, Vector3 anchorPos, Vector3 forward, Color tint, string element)
        {
            if (shape.Kind == AimShapeKind.None) return null;
            string motionName = ZoneCircleRules.RangeVolumeMotion(element);
            string texKey = ZoneCircleRules.RangeVolumeTextureKey(element, shape.Kind);
            if (texKey == null) return null;

            float height = ZoneCircleRules.RangeVolumeHeight;
            float lift = RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters;

            float lengthOrRadius;
            float width = 0f;
            float angleDeg = 0f;
            Mesh curtainMesh;
            if (shape.Kind == AimShapeKind.Circle)
            {
                if (!(shape.Radius > 0f)) return null;
                lengthOrRadius = shape.Radius;
                curtainMesh = GetOrCreateCircleMesh();
            }
            else if (shape.Kind == AimShapeKind.Line)
            {
                if (!(shape.Length > 0f) || !(shape.Width > 0f)) return null;
                lengthOrRadius = shape.Length;
                width = shape.Width;
                curtainMesh = GetOrCreateLineMesh();
            }
            else if (shape.Kind == AimShapeKind.Cone)
            {
                if (!(shape.Range > 0f) || !(shape.AngleDeg > 0f)) return null;
                lengthOrRadius = shape.Range;
                angleDeg = shape.AngleDeg;
                curtainMesh = GetOrCreateConeMesh(angleDeg);
            }
            else
            {
                return null;
            }
            if (curtainMesh == null) return null;

            Motion motion = ParseMotion(motionName);
            Texture2D tex = ZoneCircleTextureLibrary.GetTilingVfxTexture(texKey);
            if (tex == null) return null;
            float baseAlpha = ZoneCircleRules.RangeVolumeBaseAlphaFor(element);

            Material matCurtain = SoulRingVisual.CreateTintedDiscMaterial(WithAlpha(tint, baseAlpha), tex);
            if (matCurtain == null) return null;
            Material matTrail = SoulRingVisual.CreateTintedDiscMaterial(
                WithAlpha(tint, baseAlpha * ZoneCircleRules.RangeVolumeTrailAlpha), tex);
            if (matTrail == null)
            {
                Destroy(matCurtain);
                return null;
            }
            Material matEmber = SoulRingVisual.CreateTintedDiscMaterial(
                WithAlpha(tint, baseAlpha * ZoneCircleRules.RangeVolumeEmberAlpha), tex);
            if (matEmber == null)
            {
                Destroy(matCurtain);
                Destroy(matTrail);
                return null;
            }

            int sparkCount = ZoneCircleRules.RangeVolumeSparkCountFor(element);
            Material matSpark = null;
            if (sparkCount > 0 || motion == Motion.Lightning)
            {
                matSpark = SoulRingVisual.CreateTintedDiscMaterial(WithAlpha(tint, 1f),
                    ZoneCircleTextureLibrary.GetParticleDotTexture());
                if (matSpark == null) sparkCount = 0;
            }

            var go = new GameObject("dd_range_volume");
            go.transform.position = new Vector3(anchorPos.x, anchorPos.y + lift, anchorPos.z);
            go.transform.rotation = FacingRotation(forward);
            var comp = go.AddComponent<RangeVolumeVfx>();
            comp._shapeKind = shape.Kind;
            comp._motion = motion;
            comp._elementColor = WithAlpha(tint, 1f);
            comp._lengthOrRadius = lengthOrRadius;
            comp._width = width;
            comp._angleDeg = angleDeg;
            comp._height = height;
            comp._baseAlpha = baseAlpha;
            comp._totalSeconds = ZoneCircleRules.RangeVolumeTotalSeconds();
            comp._matCurtain = matCurtain;
            comp._matTrail = matTrail;
            comp._matEmber = matEmber;
            comp._matSpark = matSpark;

            // 主线元素幕（MeshFilter + MeshRenderer，共享缓存网格 + 实例材质）。
            MeshRenderer ignoredCurtain;
            MeshRenderer ignoredTrail;
            comp._curtainTr = CreateQuadLayer(go.transform, "volume_curtain", curtainMesh, matCurtain, out ignoredCurtain);
            comp._trailTr = CreateQuadLayer(go.transform, "volume_trail", curtainMesh, matTrail, out ignoredTrail);

            // 地面余焰（贴地残光）：圆=整盘（单位圆盘 + 环纹贴图），线=线幕网格平铺，扇=弧幕压扁成地面弧带。
            Mesh emberMesh;
            Quaternion emberRot = Quaternion.identity;
            Vector3 emberScale;
            if (shape.Kind == AimShapeKind.Circle)
            {
                emberMesh = SoulRingVisual.GetUnitDiscMesh();
                emberScale = new Vector3(lengthOrRadius, 1f, lengthOrRadius);
            }
            else if (shape.Kind == AimShapeKind.Line)
            {
                emberMesh = curtainMesh;
                emberRot = Quaternion.Euler(90f, 0f, 0f);
                emberScale = new Vector3(width, lengthOrRadius, 1f);
            }
            else
            {
                emberMesh = curtainMesh;
                emberScale = new Vector3(lengthOrRadius, 0.02f, lengthOrRadius);
            }
            var emberGo = new GameObject("volume_ember");
            emberGo.transform.SetParent(go.transform, false);
            emberGo.transform.localPosition = Vector3.zero;
            emberGo.transform.localRotation = emberRot;
            emberGo.transform.localScale = emberScale;
            var emberFilter = emberGo.AddComponent<MeshFilter>();
            emberFilter.sharedMesh = emberMesh;
            comp._emberRenderer = emberGo.AddComponent<MeshRenderer>();
            comp._emberRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            comp._emberRenderer.receiveShadows = false;
            comp._emberRenderer.sharedMaterial = matEmber;
            comp._emberRenderer.enabled = false;

            if (sparkCount > 0)
            {
                comp.InitSparks(go.transform, sparkCount);
            }
            if (motion == Motion.Lightning && matSpark != null)
            {
                comp.InitArc(go.transform);
            }

            comp._lightningJumpTimer = Random.Range(
                ZoneCircleRules.RangeVolumeLightningJumpMinSeconds,
                ZoneCircleRules.RangeVolumeLightningJumpMaxSeconds);
            comp._arcTimer = Random.Range(
                ZoneCircleRules.RangeVolumeLightningArcMinSeconds,
                ZoneCircleRules.RangeVolumeLightningArcMaxSeconds);
            comp.ApplyGeometry(0f, 0f);
            comp.ApplyTint(comp._matCurtain, baseAlpha * ZoneCircleRules.RangeVolumeGrowStartAlpha, 1f);
            comp.ApplyTint(comp._matTrail, baseAlpha * ZoneCircleRules.RangeVolumeTrailAlpha * ZoneCircleRules.RangeVolumeGrowStartAlpha, 1f);
            return comp;
        }

        private static Transform CreateQuadLayer(Transform parent, string name, Mesh mesh, Material mat, out MeshRenderer renderer)
        {
            var layerGo = new GameObject(name);
            layerGo.transform.SetParent(parent, false);
            layerGo.transform.localPosition = Vector3.zero;
            layerGo.transform.localRotation = Quaternion.identity;
            var filter = layerGo.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            renderer = layerGo.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = mat;
            return layerGo.transform;
        }

        private void InitSparks(Transform parent, int count)
        {
            _sparkCount = count;
            _sparkTransforms = new Transform[count];
            _sparkRenderers = new MeshRenderer[count];
            _sparkPos = new Vector3[count];
            _sparkVel = new Vector3[count];
            _sparkLife = new float[count];
            _sparkLifeMax = new float[count];
            _sparkScale = new float[count];
            Mesh quadMesh = SoulRingVisual.GetUnitDiscMesh();
            float baseScale = ZoneCircleRules.RangeVolumeSparkScaleMeters;
            for (int i = 0; i < count; i++)
            {
                Vector3 pos;
                Vector3 vel;
                if (_shapeKind == AimShapeKind.Line)
                {
                    pos = new Vector3(
                        Random.Range(-_width * 0.5f, _width * 0.5f),
                        Random.Range(0.15f, _height * 0.75f),
                        Random.Range(0f, _lengthOrRadius));
                }
                else
                {
                    float half = _shapeKind == AimShapeKind.Cone ? _angleDeg * 0.5f : 180f;
                    float angDeg = Random.Range(-half, half);
                    float dist = Mathf.Sqrt(Random.value) * _lengthOrRadius * 0.9f;
                    float rad = angDeg * Mathf.Deg2Rad;
                    pos = new Vector3(Mathf.Sin(rad) * dist, Random.Range(0.15f, _height * 0.75f), Mathf.Cos(rad) * dist);
                }
                ComputeSparkVelocity(_motion, pos, out vel);
                _sparkPos[i] = pos;
                _sparkVel[i] = vel;
                float life = Random.Range(ZoneCircleRules.RangeVolumeSparkLifeMinSeconds, ZoneCircleRules.RangeVolumeSparkLifeMaxSeconds);
                _sparkLife[i] = life;
                _sparkLifeMax[i] = life;
                float scale = baseScale * Random.Range(0.6f, 1.25f);
                if (_motion == Motion.Poison) scale *= 1.3f;
                _sparkScale[i] = scale;

                var slotGo = new GameObject("spark" + i);
                var tr = slotGo.transform;
                tr.SetParent(parent, false);
                tr.localPosition = pos;
                tr.localRotation = Quaternion.identity;
                tr.localScale = new Vector3(scale, scale, scale);
                var filter = slotGo.AddComponent<MeshFilter>();
                filter.sharedMesh = quadMesh;
                var mr = slotGo.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sharedMaterial = _matSpark;
                mr.enabled = true;
                _sparkTransforms[i] = tr;
                _sparkRenderers[i] = mr;
            }
        }

        private static void ComputeSparkVelocity(Motion motion, Vector3 pos, out Vector3 vel)
        {
            float horizontal = Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z);
            float outX = horizontal > 0.01f ? pos.x / horizontal : 0f;
            float outZ = horizontal > 0.01f ? pos.z / horizontal : 0f;
            if (motion == Motion.Frost)
            {
                vel = new Vector3(Random.Range(-0.08f, 0.08f), Random.Range(-0.15f, 0.12f), Random.Range(-0.08f, 0.08f));
            }
            else if (motion == Motion.Poison)
            {
                vel = new Vector3(Random.Range(-0.05f, 0.05f), Random.Range(0.18f, 0.4f), Random.Range(-0.05f, 0.05f));
            }
            else
            {
                float outward = Random.Range(0.05f, 0.35f);
                vel = new Vector3(outX * outward + Random.Range(-0.1f, 0.1f), Random.Range(0.6f, 1.4f),
                    outZ * outward + Random.Range(-0.1f, 0.1f));
            }
        }

        private void InitArc(Transform parent)
        {
            int segCount = ZoneCircleRules.RangeVolumeArcSegments;
            _arcTransforms = new Transform[segCount];
            _arcRenderers = new MeshRenderer[segCount];
            _arcPoints = new Vector3[segCount + 1];
            Mesh quadMesh = SoulRingVisual.GetUnitDiscMesh();
            for (int i = 0; i < segCount; i++)
            {
                var segGo = new GameObject("arc" + i);
                var tr = segGo.transform;
                tr.SetParent(parent, false);
                tr.localPosition = Vector3.zero;
                tr.localRotation = Quaternion.identity;
                var filter = segGo.AddComponent<MeshFilter>();
                filter.sharedMesh = quadMesh;
                var mr = segGo.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sharedMaterial = _matSpark;
                mr.enabled = false;
                _arcTransforms[i] = tr;
                _arcRenderers[i] = mr;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _elapsed += dt;
            float grow = ZoneCircleRules.RangeVolumeGrowSeconds;
            float hold = ZoneCircleRules.RangeVolumeHoldSeconds;
            float fade = ZoneCircleRules.RangeVolumeFadeSeconds;
            float emberSeconds = ZoneCircleRules.RangeVolumeEmberSeconds;

            float growT = grow > 0f ? Mathf.Clamp01(_elapsed / grow) : 1f;
            float lag = ZoneCircleRules.RangeVolumeTrailLagSeconds;
            float trailGrowT = grow > 0f ? Mathf.Clamp01((_elapsed - lag) / grow) : 1f;
            float fadeStart = grow + hold;
            float fadeT = _elapsed <= fadeStart || fade <= 0f ? 0f : Mathf.Clamp01((_elapsed - fadeStart) / fade);
            float mainEnv = (1f - fadeT) * Mathf.Lerp(ZoneCircleRules.RangeVolumeGrowStartAlpha, 1f, growT);
            float trailEnv = (1f - fadeT) * Mathf.Lerp(ZoneCircleRules.RangeVolumeGrowStartAlpha, 1f, trailGrowT);

            ApplyGeometry(growT, trailGrowT);

            // 纹样动法：圆/扇改绕本地 Y 轴旋转/摆动（不碰极坐标 UV 环带），直线靠位置前移（零堆分配）。
            UpdateCurtainSpin(dt);

            // 亮度动法（火/雷高频抖动，冰低频呼吸，毒轻呼吸，中性稳态）。
            float brightness = 1f;
            switch (_motion)
            {
                case Motion.Fire:
                    brightness = Random.Range(
                        ZoneCircleRules.RangeVolumeFlickerFireMin,
                        ZoneCircleRules.RangeVolumeFlickerFireMax);
                    break;
                case Motion.Frost:
                    brightness = 1f + Mathf.Sin(_elapsed * ZoneCircleRules.RangeVolumeFrostBreathHz * 2f * Mathf.PI)
                        * ZoneCircleRules.RangeVolumeFrostBreathDepth;
                    break;
                case Motion.Lightning:
                    brightness = Random.Range(
                        ZoneCircleRules.RangeVolumeFlickerLightningMin,
                        ZoneCircleRules.RangeVolumeFlickerLightningMax);
                    break;
                case Motion.Poison:
                    brightness = 1f + 0.08f * Mathf.Sin(_elapsed * 4.5f);
                    break;
            }
            ApplyTint(_matCurtain, _baseAlpha * mainEnv, brightness);
            ApplyTint(_matTrail, _baseAlpha * ZoneCircleRules.RangeVolumeTrailAlpha * trailEnv, brightness);

            // 地面余焰（主幕淡出起点起渐隐；结束自毁）。
            if (_emberRenderer != null)
            {
                float emberEnv = _elapsed <= fadeStart || emberSeconds <= 0f
                    ? 0f
                    : 1f - Mathf.Clamp01((_elapsed - fadeStart) / emberSeconds);
                if (emberEnv > 0f)
                {
                    if (!_emberRenderer.enabled) _emberRenderer.enabled = true;
                    ApplyTint(_matEmber, _baseAlpha * ZoneCircleRules.RangeVolumeEmberAlpha * emberEnv, 1f);
                }
                else if (_emberRenderer.enabled)
                {
                    _emberRenderer.enabled = false;
                }
            }

            UpdateSparks(dt, mainEnv);
            UpdateArc(dt, growT, mainEnv, brightness);

            if (_elapsed >= _totalSeconds)
            {
                Destroy(gameObject);
            }
        }

        // 圆幕 = 整圈绕本地 Y 轴旋转；扇面 = 小幅摆动（不整体慢转，避免偏离实际瞄准扇形）；直线不转。
        // 旋转改的是 transform.localRotation，顶点 UV 不动 ⇒ 极坐标环带采样点始终留在环带内（禁用 SetTextureOffset）。
        // 拖尾层 = 角度/相位错开（低 alpha 与进度滞后已在别处保留）。零堆分配。
        private void UpdateCurtainSpin(float dt)
        {
            if (_shapeKind == AimShapeKind.Line) return;
            bool circle = _shapeKind == AimShapeKind.Circle;
            if (_motion == Motion.Lightning)
            {
                _lightningJumpTimer -= dt;
                if (_lightningJumpTimer <= 0f)
                {
                    if (circle)
                    {
                        _spinMainDeg = Random.Range(0f, 360f);
                        _spinTrailDeg = _spinMainDeg - ZoneCircleRules.RangeVolumeTrailAngleOffsetDeg;
                    }
                    else
                    {
                        _spinMainDeg = Random.Range(
                            -ZoneCircleRules.RangeVolumeConeSwingLightningDeg,
                            ZoneCircleRules.RangeVolumeConeSwingLightningDeg);
                        _spinTrailDeg = -_spinMainDeg;
                    }
                    _lightningJumpTimer = Random.Range(
                        ZoneCircleRules.RangeVolumeLightningJumpMinSeconds, ZoneCircleRules.RangeVolumeLightningJumpMaxSeconds);
                }
            }
            else if (circle)
            {
                _spinMainDeg = _elapsed * CircleSpinDegPerSec(_motion);
                _spinTrailDeg = _spinMainDeg - ZoneCircleRules.RangeVolumeTrailAngleOffsetDeg;
            }
            else
            {
                float ampDeg;
                float hz;
                ConeSwing(_motion, out ampDeg, out hz);
                float swing = Mathf.Sin(_elapsed * hz * 2f * Mathf.PI) * ampDeg;
                _spinMainDeg = swing;
                _spinTrailDeg = -swing;   // 拖尾反相（相位错开，代替原 _uvTrail 角度偏移）
            }
            if (_curtainTr != null) _curtainTr.localRotation = Quaternion.Euler(0f, _spinMainDeg, 0f);
            if (_trailTr != null) _trailTr.localRotation = Quaternion.Euler(0f, _spinTrailDeg, 0f);
        }

        private static float CircleSpinDegPerSec(Motion motion)
        {
            switch (motion)
            {
                case Motion.Fire: return ZoneCircleRules.RangeVolumeSpinFireDegPerSec;
                case Motion.Frost: return ZoneCircleRules.RangeVolumeSpinFrostDegPerSec;
                case Motion.Poison: return ZoneCircleRules.RangeVolumeSpinPoisonDegPerSec;
            }
            return ZoneCircleRules.RangeVolumeSpinNeutralDegPerSec;
        }

        private static void ConeSwing(Motion motion, out float ampDeg, out float hz)
        {
            switch (motion)
            {
                case Motion.Fire:
                    ampDeg = ZoneCircleRules.RangeVolumeConeSwingFireDeg;
                    hz = ZoneCircleRules.RangeVolumeConeSwingFireHz;
                    return;
                case Motion.Frost:
                    ampDeg = ZoneCircleRules.RangeVolumeConeSwingFrostDeg;
                    hz = ZoneCircleRules.RangeVolumeConeSwingFrostHz;
                    return;
                case Motion.Poison:
                    ampDeg = ZoneCircleRules.RangeVolumeConeSwingPoisonDeg;
                    hz = ZoneCircleRules.RangeVolumeConeSwingPoisonHz;
                    return;
            }
            ampDeg = ZoneCircleRules.RangeVolumeConeSwingNeutralDeg;
            hz = ZoneCircleRules.RangeVolumeConeSwingNeutralHz;
        }

        private void ApplyGeometry(float growT, float trailGrowT)
        {
            if (_curtainTr != null)
            {
                if (_shapeKind == AimShapeKind.Line)
                {
                    _curtainTr.localPosition = new Vector3(0f, 0f, _lengthOrRadius * growT);
                    _curtainTr.localScale = new Vector3(_width, _height, 1f);
                }
                else
                {
                    _curtainTr.localPosition = Vector3.zero;
                    float r = _lengthOrRadius * growT;
                    _curtainTr.localScale = new Vector3(r, _height, r);
                }
            }
            if (_trailTr != null)
            {
                if (_shapeKind == AimShapeKind.Line)
                {
                    _trailTr.localPosition = new Vector3(0f, 0f, _lengthOrRadius * trailGrowT);
                    _trailTr.localScale = new Vector3(_width, _height, 1f);
                }
                else
                {
                    _trailTr.localPosition = Vector3.zero;
                    float r = _lengthOrRadius * trailGrowT;
                    _trailTr.localScale = new Vector3(r, _height, r);
                }
            }
        }

        private void ApplyTint(Material mat, float alphaScale, float brightness)
        {
            if (mat == null) return;
            Color c = _elementColor;
            c.r *= brightness;
            c.g *= brightness;
            c.b *= brightness;
            c.a = Mathf.Clamp01(alphaScale);
            ProcAssets.SetMaterialColor(mat, c);
        }

        private void UpdateSparks(float dt, float mainEnv)
        {
            if (_sparkCount <= 0 || _sparkTransforms == null) return;
            ApplyTint(_matSpark, 0.95f * Mathf.Clamp01(mainEnv + 0.15f), 1f);
            for (int i = 0; i < _sparkCount; i++)
            {
                float life = _sparkLife[i] - dt;
                if (life <= 0f)
                {
                    if (_sparkLife[i] > 0f)
                    {
                        _sparkLife[i] = 0f;
                        MeshRenderer mr = _sparkRenderers[i];
                        if (mr != null) mr.enabled = false;
                    }
                    continue;
                }
                _sparkLife[i] = life;
                Vector3 pos = _sparkPos[i] + _sparkVel[i] * dt;
                _sparkPos[i] = pos;
                Transform tr = _sparkTransforms[i];
                if (tr != null)
                {
                    tr.localPosition = pos;
                    float k = _sparkLifeMax[i] > 0f ? life / _sparkLifeMax[i] : 0f;
                    float s = _sparkScale[i] * Mathf.Clamp01(k * 2.2f);
                    tr.localScale = new Vector3(s, s, s);
                }
            }
        }

        private void UpdateArc(float dt, float growT, float mainEnv, float brightness)
        {
            if (_motion != Motion.Lightning || _arcTransforms == null) return;
            ApplyTint(_matSpark, 0.95f * Mathf.Clamp01(mainEnv + 0.1f), brightness);
            _arcTimer -= dt;
            if (_arcTimer <= 0f)
            {
                PlaceArc(growT);
                _arcTimer = Random.Range(
                    ZoneCircleRules.RangeVolumeLightningArcMinSeconds,
                    ZoneCircleRules.RangeVolumeLightningArcMaxSeconds);
                _arcLife = ZoneCircleRules.RangeVolumeLightningArcLifeSeconds;
                for (int i = 0; i < _arcRenderers.Length; i++)
                {
                    if (_arcRenderers[i] != null) _arcRenderers[i].enabled = true;
                }
            }
            if (_arcLife > 0f)
            {
                _arcLife -= dt;
                if (_arcLife <= 0f)
                {
                    for (int i = 0; i < _arcRenderers.Length; i++)
                    {
                        if (_arcRenderers[i] != null) _arcRenderers[i].enabled = false;
                    }
                }
            }
        }

        private void PlaceArc(float growT)
        {
            int segCount = ZoneCircleRules.RangeVolumeArcSegments;
            if (_shapeKind == AimShapeKind.Line)
            {
                float wallDist = _lengthOrRadius * growT;
                float halfW = _width * 0.5f;
                float startX = Random.Range(-halfW, halfW) * 0.6f;
                float spanX = Random.Range(0.5f, 1f) * halfW;
                float sign = Random.value < 0.5f ? -1f : 1f;
                for (int i = 0; i <= segCount; i++)
                {
                    float f = (float)i / segCount;
                    float high = (i & 1) == 0 ? Random.Range(0.15f, 0.45f) : Random.Range(0.55f, 0.85f);
                    _arcPoints[i] = new Vector3(startX + sign * spanX * f, _height * high, wallDist);
                }
                for (int s = 0; s < segCount; s++)
                {
                    PlaceArcSegment(s, _arcPoints[s], _arcPoints[s + 1], Vector3.forward);
                }
                return;
            }

            float maxSpan = Mathf.Min(_angleDeg > 0f ? _angleDeg : 360f, 360f);
            float spanDeg = Random.Range(30f, 70f);
            if (spanDeg > maxSpan) spanDeg = maxSpan;
            float centerDeg;
            if (_shapeKind == AimShapeKind.Cone)
            {
                float half = _angleDeg * 0.5f;
                float margin = half - spanDeg * 0.5f;
                centerDeg = margin > 0f ? Random.Range(-margin, margin) : 0f;
            }
            else
            {
                centerDeg = Random.Range(0f, 360f);
            }
            float r = _lengthOrRadius * growT * 1.03f;
            for (int i = 0; i <= segCount; i++)
            {
                float f = (float)i / segCount;
                float angDeg = centerDeg + spanDeg * (f - 0.5f);
                float rad = angDeg * Mathf.Deg2Rad;
                float high = (i & 1) == 0 ? Random.Range(0.15f, 0.45f) : Random.Range(0.55f, 0.85f);
                _arcPoints[i] = new Vector3(Mathf.Sin(rad) * r, _height * high, Mathf.Cos(rad) * r);
            }
            for (int s = 0; s < segCount; s++)
            {
                float midAng = (centerDeg + spanDeg * (((float)s + 0.5f) / segCount - 0.5f)) * Mathf.Deg2Rad;
                Vector3 normal = new Vector3(Mathf.Sin(midAng), 0f, Mathf.Cos(midAng));
                PlaceArcSegment(s, _arcPoints[s], _arcPoints[s + 1], normal);
            }
        }

        private void PlaceArcSegment(int index, Vector3 p0, Vector3 p1, Vector3 normal)
        {
            Transform tr = _arcTransforms[index];
            if (tr == null) return;
            Vector3 delta = p1 - p0;
            float len = delta.magnitude;
            if (len < 0.0001f) return;
            tr.localPosition = (p0 + p1) * 0.5f;
            tr.localRotation = Quaternion.LookRotation(delta / len, normal);
            tr.localScale = new Vector3(
                ZoneCircleRules.RangeVolumeArcThicknessMeters * 0.5f, 1f, len * 0.5f);
        }

        // ---------------- 静态网格缓存（按形状复用；首次建，之后共享） ----------------

        private static Mesh GetOrCreateCircleMesh()
        {
            if (s_circleMesh != null) return s_circleMesh;
            int seg = ZoneCircleRules.RangeVolumeSegments;
            int rows = ZoneCircleRules.RangeVolumeRows;
            int count = seg * rows;
            var verts = new Vector3[count];
            var uvs = new Vector2[count];
            var cols = new Color32[count];
            var tris = new int[seg * (rows - 1) * 6];
            float feather = ZoneCircleRules.RangeVolumeEdgeFeather01;
            for (int r = 0; r < rows; r++)
            {
                float y = RowHeight(r, rows, feather);
                byte a = RowAlpha(r, rows);
                for (int j = 0; j < seg; j++)
                {
                    float angDeg = 360f * j / seg;
                    float rad = angDeg * Mathf.Deg2Rad;
                    int idx = r * seg + j;
                    verts[idx] = new Vector3(Mathf.Sin(rad), y, Mathf.Cos(rad));
                    float u, v;
                    ZoneCircleRules.RangeVolumeRingUv(angDeg, y, out u, out v);
                    uvs[idx] = new Vector2(u, v);
                    cols[idx] = new Color32(255, 255, 255, a);
                }
            }
            int t = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int j = 0; j < seg; j++)
                {
                    int jn = (j + 1) % seg;
                    int a0 = r * seg + j;
                    int b0 = r * seg + jn;
                    int a1 = (r + 1) * seg + j;
                    int b1 = (r + 1) * seg + jn;
                    tris[t++] = a0; tris[t++] = a1; tris[t++] = b0;
                    tris[t++] = b0; tris[t++] = a1; tris[t++] = b1;
                }
            }
            s_circleMesh = BuildCurtainMesh("dd_range_volume_circle", verts, uvs, cols, tris);
            return s_circleMesh;
        }

        private static Mesh GetOrCreateLineMesh()
        {
            if (s_lineMesh != null) return s_lineMesh;
            int seg = ZoneCircleRules.RangeVolumeSegments;
            int rows = ZoneCircleRules.RangeVolumeRows;
            int colsCount = seg + 1;
            int count = colsCount * rows;
            var verts = new Vector3[count];
            var uvs = new Vector2[count];
            var cols = new Color32[count];
            var tris = new int[seg * (rows - 1) * 6];
            float feather = ZoneCircleRules.RangeVolumeEdgeFeather01;
            float arc = ZoneCircleRules.RangeVolumeLineArcDeg;
            for (int r = 0; r < rows; r++)
            {
                float y = RowHeight(r, rows, feather);
                byte a = RowAlpha(r, rows);
                for (int j = 0; j < colsCount; j++)
                {
                    float f = (float)j / seg;
                    int idx = r * colsCount + j;
                    verts[idx] = new Vector3(f - 0.5f, y, 0f);
                    float u, v;
                    ZoneCircleRules.RangeVolumeRingUv(-arc * 0.5f + arc * f, y, out u, out v);
                    uvs[idx] = new Vector2(u, v);
                    cols[idx] = new Color32(255, 255, 255, a);
                }
            }
            int t = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int j = 0; j < seg; j++)
                {
                    int a0 = r * colsCount + j;
                    int b0 = r * colsCount + j + 1;
                    int a1 = (r + 1) * colsCount + j;
                    int b1 = (r + 1) * colsCount + j + 1;
                    tris[t++] = a0; tris[t++] = a1; tris[t++] = b0;
                    tris[t++] = b0; tris[t++] = a1; tris[t++] = b1;
                }
            }
            s_lineMesh = BuildCurtainMesh("dd_range_volume_line", verts, uvs, cols, tris);
            return s_lineMesh;
        }

        private static Mesh GetOrCreateConeMesh(float angleDeg)
        {
            Mesh cached;
            if (s_coneMeshes.TryGetValue(angleDeg, out cached) && cached != null) return cached;
            int seg = ZoneCircleRules.RangeVolumeSegments;
            int rows = ZoneCircleRules.RangeVolumeRows;
            int colsCount = seg + 1;
            int count = colsCount * rows;
            var verts = new Vector3[count];
            var uvs = new Vector2[count];
            var cols = new Color32[count];
            var tris = new int[seg * (rows - 1) * 6];
            float feather = ZoneCircleRules.RangeVolumeEdgeFeather01;
            float half = angleDeg * 0.5f;
            for (int r = 0; r < rows; r++)
            {
                float y = RowHeight(r, rows, feather);
                byte a = RowAlpha(r, rows);
                for (int j = 0; j < colsCount; j++)
                {
                    float f = (float)j / seg;
                    float angDeg = -half + angleDeg * f;
                    float rad = angDeg * Mathf.Deg2Rad;
                    int idx = r * colsCount + j;
                    verts[idx] = new Vector3(Mathf.Sin(rad), y, Mathf.Cos(rad));
                    float u, v;
                    ZoneCircleRules.RangeVolumeRingUv(angDeg, y, out u, out v);
                    uvs[idx] = new Vector2(u, v);
                    cols[idx] = new Color32(255, 255, 255, a);
                }
            }
            int t = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int j = 0; j < seg; j++)
                {
                    int a0 = r * colsCount + j;
                    int b0 = r * colsCount + j + 1;
                    int a1 = (r + 1) * colsCount + j;
                    int b1 = (r + 1) * colsCount + j + 1;
                    tris[t++] = a0; tris[t++] = a1; tris[t++] = b0;
                    tris[t++] = b0; tris[t++] = a1; tris[t++] = b1;
                }
            }
            Mesh mesh = BuildCurtainMesh("dd_range_volume_cone", verts, uvs, cols, tris);
            s_coneMeshes[angleDeg] = mesh;
            return mesh;
        }

        private static Mesh BuildCurtainMesh(string name, Vector3[] verts, Vector2[] uvs, Color32[] cols, int[] tris)
        {
            var mesh = new Mesh();
            mesh.name = name;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors32 = cols;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(3f, 2f, 3f));
            return mesh;
        }

        // 高度行位置（归一化 0..1）：首行 0、末行 1，中间行在羽化带内/外（rows=4 ⇒ 0 / feather / 1-feather / 1）。
        private static float RowHeight(int row, int rows, float feather)
        {
            if (row <= 0) return 0f;
            if (row >= rows - 1) return 1f;
            float span = 1f - 2f * feather;
            return feather + span * ((float)(row - 1) / (rows - 2));
        }

        // 顶点色 alpha：底/顶行 0（上下淡出羽化），内部行 255。
        private static byte RowAlpha(int row, int rows)
        {
            if (row <= 0 || row >= rows - 1) return 0;
            return 255;
        }

        private static Motion ParseMotion(string motionName)
        {
            switch (motionName)
            {
                case ZoneCircleRules.RangeVolumeMotionFire: return Motion.Fire;
                case ZoneCircleRules.RangeVolumeMotionFrost: return Motion.Frost;
                case ZoneCircleRules.RangeVolumeMotionLightning: return Motion.Lightning;
                case ZoneCircleRules.RangeVolumeMotionPoison: return Motion.Poison;
            }
            return Motion.Neutral;
        }

        private static Vector3 CircleCenter(AimAnchorKind anchorKind, Vector3 casterAnchor, Vector3 impactPoint, SkillTargetSelection selection)
        {
            switch (anchorKind)
            {
                case AimAnchorKind.AimPoint:
                    return impactPoint;
                case AimAnchorKind.Target:
                    return selection != null && selection.EnemyCharacters.Count > 0
                        ? selection.EnemyCharacters[0].transform.position
                        : impactPoint;
                default:
                    return casterAnchor;
            }
        }

        private static Quaternion FacingRotation(Vector3 forward)
        {
            Vector3 fwd = forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            return Quaternion.LookRotation(fwd.normalized, Vector3.up);
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }

        void OnDestroy()
        {
            // 只销毁本组件实例化的材质（共享缓存贴图/幕墙网格为只读缓存，不销毁）。
            if (_matCurtain != null) { Destroy(_matCurtain); _matCurtain = null; }
            if (_matTrail != null) { Destroy(_matTrail); _matTrail = null; }
            if (_matSpark != null) { Destroy(_matSpark); _matSpark = null; }
            if (_matEmber != null) { Destroy(_matEmber); _matEmber = null; }
        }
    }
}
