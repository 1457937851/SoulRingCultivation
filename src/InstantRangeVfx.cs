using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 瞬时范围技能「法阵即闪」（Slice 13，Stage B）——渲染组件。
    //
    // 口径：
    //   · 仅本地玩家、仅 SkillDelivery.Instant（引导 IsChannel / 响应窗口 IsReactive / 领域 / 陷阱均不触发；
    //     off_payloads 直构 ctx 不走本入口）；
    //   · 几何单源 = Core `RangeGeometryRules.Build(ctx.Plan.Targeting, ctx.RadiusMultiplier, origin, forward)`，
    //     形状经 `ZoneCircleRules.InstantSkeletonKind(shape.Kind)` 分流：
    //       A. Circle → 复用 ZoneCircleVfx.Spawn(host, shape.Radius, "instant", element)
    //          （kind="instant" 经 ZoneCircleRules.SkeletonKey 取 skeleton_zone；无日月层 / 无粒子 / 无外圈边界）；
    //       B. Line → skeleton_line 贴图 + 带 UV 线带网格（起点 = 施法者，沿 forward 展开，长度/宽度吃 Shape 字段）；
    //       C. Cone → skeleton_cone 贴图 + 带 UV 扇面网格（顶点 = 扇心/施法者，半径=Shape.Range、张角=Shape.AngleDeg）。
    //   · 尺寸逐字段吃 Shape 字段（Radius / Length×Width / Range×AngleDeg）：不重算、不乘第二份倍率、不钳制；
    //   · 颜色单源 = SkillProjectiles.ElementColor（元素词 ctx.Element 优先，空值走 SoulSkillFx.InferElementFromPlan）；
    //   · 动画常量全部来自 ZoneCircleRules：展开（圆/扇 0.20s 0.15→1、线 0.15s 长度 0→1；alpha 0.5→1）
    //     → 停留 1.0s（2026-12-22 尘拍板 0.10→1.0）→ 0.5s 淡出；总时长圆/扇 1.7s、线 1.65s，宿主 GO 自建自毁；
    //   · 自身法阵闪（SpawnSelfCircleFlash，2026-12-22：support 预设 → SelfCircle）：同圆闪动画/生命周期，
    //     里层 ZoneCircleVfx.Spawn(host, radius, "self", element)（skeleton_self 双层反向转 + 居中元素徽章(0.30R)
    //     + 有元素时叠元素纹层；无日月/无粒子/无外圈，由 ZoneCircleVfx 的 kind=="zone" 门控自然如此）；
    //   · 零 catch；Update 零堆分配；线/扇实例材质与网格归本组件，OnDestroy 显式 Destroy；
    //     圆法阵的材质归子组件 ZoneCircleVfx（由其 OnDestroy 释放），本组件只销毁自己的宿主 GO。
    // ============================================================================================
    public sealed class InstantRangeVfx : MonoBehaviour
    {
        // 扇面网格弧段数（程序化单位扇，仅 Spawn 时建一次）。
        private const int ConeSegments = 24;

        // 贴图内容 UV 映射（选「能看清纹样」的映射：不让方形贴图黑边把纹样压得太细）。
        // skeleton_line.png（1024²，横带居中）：纹样横向铺满 U；V 取带区 0.38~0.62（带本体检出约 0.426~0.576）。
        private const float LineUvVMin = 0.38f;
        private const float LineUvVMax = 0.62f;
        // skeleton_cone.png（1024²，约 90° 扇面，扇心在下方中央）：内容 bbox x 53..972 / y 135..875（顶部 y=0），
        // 转 Unity UV（底部 v=0）即 U 0.052~0.950、V 0.145~0.868；扇心=u 0.5 / vMin，弧边=vMax。
        private const float ConeUvUMin = 0.052f;
        private const float ConeUvUMax = 0.950f;
        private const float ConeUvVMin = 0.145f;
        private const float ConeUvVMax = 0.868f;
        private const float ConeUvCenterU = 0.5f;

        private AimShapeKind _shapeKind;
        private ZoneCircleVfx _circle;
        private Material _mat;
        private Mesh _mesh;
        private Color _baseTint;
        private float _baseWidth;
        private float _baseLengthOrRadius;
        private float _elapsed;
        private bool _fadeStarted;

        /// <summary>
        /// Stage E 公共入口：圆形法阵闪（中心点 + 世界半径 + 任意色相）。
        /// 内部走 ZoneCircleVfx kind="instant"（复用领域骨架，无日月/粒子/外圈；中性徽章 + SetTint(tint)），
        /// 展开-停留-淡出后宿主自毁；零 catch；圆材质归子组件 ZoneCircleVfx OnDestroy 释放。
        /// </summary>
        public static InstantRangeVfx SpawnCircleFlash(Vector3 center, float radius, Color tint)
        {
            return SpawnCircleFlash(center, radius, tint, "");
        }

        // Stage B 内部重载：保留元素串 → 元素徽章映射（tint=元素色），行为与 Slice 13 一致。
        private static InstantRangeVfx SpawnCircleFlash(Vector3 center, float radius, Color tint, string element)
        {
            if (!(radius > 0f)) return null;
            var host = new GameObject("dd_instant_range");
            host.transform.position = center;
            var circleVfx = host.AddComponent<InstantRangeVfx>();
            circleVfx._shapeKind = AimShapeKind.Circle;
            circleVfx._circle = ZoneCircleVfx.Spawn(host.transform, radius, "instant", element ?? "");
            if (circleVfx._circle == null)
            {
                Destroy(host);
                return null;
            }
            circleVfx._circle.SetTint(tint);
            circleVfx._elapsed = 0f;
            circleVfx._circle.SetScaleFactor(ZoneCircleRules.InstantFlashStartScale);
            circleVfx._circle.SetAlpha(ZoneCircleRules.InstantFlashStartAlpha);
            return circleVfx;
        }

        /// <summary>
        /// 2026-12-22 公共入口：自身法阵闪（support 预设 → PresetShapeKind.SelfCircle）。
        /// 动画/生命周期与 <see cref="SpawnCircleFlash(Vector3, float, Color)"/> 完全同款（0.20s 展开 → 1.0s 停留 → 0.5s 淡出处），
        /// 里层走 ZoneCircleVfx.Spawn(host, radius, "self", element)：骨架 skeleton_self（双层反向转）+ 居中元素徽章（0.30R）
        /// + 有元素时叠元素纹层/元素色；无日月层/无粒子/无外圈（ZoneCircleVfx 的 isZone = kind=="zone" 判据自然如此）。
        /// 零 catch；圆材质归子组件 ZoneCircleVfx OnDestroy 释放。
        /// </summary>
        public static InstantRangeVfx SpawnSelfCircleFlash(Vector3 center, float radius, Color tint, string element)
        {
            if (!(radius > 0f)) return null;
            var host = new GameObject("dd_instant_range");
            host.transform.position = center;
            var circleVfx = host.AddComponent<InstantRangeVfx>();
            circleVfx._shapeKind = AimShapeKind.Circle;
            circleVfx._circle = ZoneCircleVfx.Spawn(host.transform, radius, "self", element ?? "");
            if (circleVfx._circle == null)
            {
                Destroy(host);
                return null;
            }
            circleVfx._circle.SetTint(tint);
            circleVfx._elapsed = 0f;
            circleVfx._circle.SetScaleFactor(ZoneCircleRules.InstantFlashStartScale);
            circleVfx._circle.SetAlpha(ZoneCircleRules.InstantFlashStartAlpha);
            return circleVfx;
        }

        /// <summary>
        /// Stage E 公共入口：直线法阵闪（起点 + 方向 + 长度/宽度 + 任意色相）。
        /// 内部走带 UV 线带 + skeleton_line 贴图（贴地展开-停留-淡出自毁）；零 catch；实例材质/网格 OnDestroy 释放。
        /// </summary>
        public static InstantRangeVfx SpawnLineFlash(Vector3 origin, Vector3 dir, float length, float width, Color tint)
        {
            if (!(length > 0f) || !(width > 0f)) return null;
            return SpawnLineOrCone(origin, dir, AimShapeKind.Line, width, length, 0f, tint);
        }

        /// <summary>
        /// Stage E 公共入口：扇形法阵闪（扇心/起点 + 方向 + 半径/张角 + 任意色相）。
        /// 内部走带 UV 扇面 + skeleton_cone 贴图（贴地展开-停留-淡出自毁）；零 catch；实例材质/网格 OnDestroy 释放。
        /// </summary>
        public static InstantRangeVfx SpawnConeFlash(Vector3 origin, Vector3 dir, float radius, float angleDeg, Color tint)
        {
            if (!(radius > 0f) || !(angleDeg > 0f)) return null;
            return SpawnLineOrCone(origin, dir, AimShapeKind.Cone, 0f, radius, angleDeg, tint);
        }

        private static InstantRangeVfx SpawnLineOrCone(Vector3 origin, Vector3 direction, AimShapeKind shapeKind,
            float width, float lengthOrRadius, float angleDeg, Color tint)
        {
            float lift = RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters;
            string texKey = shapeKind == AimShapeKind.Line
                ? ZoneCircleRules.SkeletonLineKey
                : ZoneCircleRules.SkeletonConeKey;
            Texture2D tex = ZoneCircleTextureLibrary.GetVfxTexture(texKey);
            Color baseTint = WithAlpha(tint, ZoneCircleRules.SkeletonAlpha);
            Material mat = SoulRingVisual.CreateTintedDiscMaterial(baseTint, tex);
            if (mat == null) return null;

            Mesh mesh = shapeKind == AimShapeKind.Line
                ? BuildLineMesh()
                : BuildConeMesh(angleDeg);

            var go = new GameObject("dd_instant_range");
            go.transform.position = origin + Vector3.up * lift;
            go.transform.rotation = FacingRotation(direction);
            var comp = go.AddComponent<InstantRangeVfx>();
            comp._shapeKind = shapeKind;
            comp._mat = mat;
            comp._mesh = mesh;
            comp._baseTint = baseTint;
            comp._baseWidth = width;
            comp._baseLengthOrRadius = lengthOrRadius;
            comp._elapsed = 0f;
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = mat;
            comp.ApplyNonCircle(
                shapeKind == AimShapeKind.Line ? 0f : ZoneCircleRules.InstantFlashStartScale,
                ZoneCircleRules.InstantFlashStartAlpha);
            return comp;
        }

        /// <summary>
        /// 瞬时范围技能挂点（<see cref="SkillPrimitiveRunner"/> case SkillDelivery.Instant 内调用；仅本地玩家）。
        /// 返回 null = 不画（非本地玩家 / 非瞬时 / 引导或响应式 / 几何退化 / Self·None / 缺尺寸）。
        /// </summary>
        /// <param name="ctx">施放上下文（只读 Plan/Origin/Forward/Element/RadiusMultiplier/Selection）。</param>
        /// <param name="impactCenter">结算落点（Execute 已算好的 impactCenter；圆域 aim_point 兜底用）。</param>
        public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)
        {
            if (ctx == null || ctx.Plan == null || ctx.Caster == null) return null;
            if (ctx.Caster != Player.m_localPlayer) return null;
            if (ctx.Plan.Delivery == null) return null;
            if (ctx.Plan.Delivery.Kind != SkillDelivery.Instant) return null;
            if (ctx.Plan.Delivery.IsChannel || ctx.Plan.Delivery.IsReactive) return null;

            Vector3 origin = ctx.Origin;
            Vector3 forward = ctx.Forward;
            RangeGeometry geo = RangeGeometryRules.Build(
                ctx.Plan.Targeting,
                ctx.RadiusMultiplier,
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(forward.x, forward.y, forward.z));
            if (!geo.IsValid) return null;

            AimShapeSpec shape = geo.Shape;
            string kind = ZoneCircleRules.InstantSkeletonKind(shape.Kind);
            if (kind == null) return null;   // Self / None 无范围，不画假形状

            string element = !string.IsNullOrEmpty(ctx.Element)
                ? ctx.Element
                : SoulSkillFx.InferElementFromPlan(ctx.Plan);
            Color elementColor = SkillProjectiles.ElementColor(element);

            // 立体元素幕（2.2m 高、本地瞬时三形状；与地面法阵即闪并存，不改动下方地面即闪）
            RangeVolumeVfx.Spawn(ctx, impactCenter, shape, origin, forward, elementColor, element);

            // 几何单源：尺寸逐字段吃 Shape（不重算、不钳制）；公共入口保持 Slice 13 行为不变。
            if (shape.Kind == AimShapeKind.Circle)
            {
                if (!(shape.Radius > 0f)) return null;
                Vector3 center = CircleCenter(shape.Anchor, origin, impactCenter, ctx.Selection);
                return SpawnCircleFlash(center, shape.Radius, elementColor, element);
            }
            if (shape.Kind == AimShapeKind.Line)
            {
                if (!(shape.Length > 0f) || !(shape.Width > 0f)) return null;
                return SpawnLineFlash(origin, forward, shape.Length, shape.Width, elementColor);
            }
            if (shape.Kind == AimShapeKind.Cone)
            {
                if (!(shape.Range > 0f) || !(shape.AngleDeg > 0f)) return null;
                return SpawnConeFlash(origin, forward, shape.Range, shape.AngleDeg, elementColor);
            }
            return null;
        }

        /// <summary>带 UV 的单位线带网格：X∈[-0.5,0.5] 为宽、Z∈[0,1] 为长（起点在施法者）；U 沿长度、V 取横带区。</summary>
        private static Mesh BuildLineMesh()
        {
            var mesh = new Mesh();
            mesh.name = "dd_instant_line";
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 0f),
                new Vector3(-0.5f, 0f, 1f),
                new Vector3( 0.5f, 0f, 1f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, LineUvVMin),
                new Vector2(0f, LineUvVMax),
                new Vector2(1f, LineUvVMin),
                new Vector2(1f, LineUvVMax),
            };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>带 UV 的单位扇面网格：顶点在原点（扇心）、半径 1、张角 angleDeg 沿 +Z 对称展开；UV 贴合 skeleton_cone 纹样。</summary>
        private static Mesh BuildConeMesh(float angleDeg)
        {
            int n = ConeSegments;
            var vertices = new Vector3[n + 2];
            var uvs = new Vector2[n + 2];
            var triangles = new int[n * 3];

            vertices[0] = new Vector3(0f, 0f, 0f);
            uvs[0] = new Vector2(ConeUvCenterU, ConeUvVMin);

            float half = angleDeg * 0.5f;
            for (int i = 0; i <= n; i++)
            {
                float f = (float)i / n;
                float theta = (-half + angleDeg * f) * Mathf.Deg2Rad;
                vertices[i + 1] = new Vector3(Mathf.Sin(theta), 0f, Mathf.Cos(theta));
                uvs[i + 1] = new Vector2(
                    Mathf.Lerp(ConeUvUMin, ConeUvUMax, f),
                    ConeUvVMax);
            }
            for (int i = 0; i < n; i++)
            {
                int t = i * 3;
                triangles[t] = 0;
                triangles[t + 1] = i + 1;
                triangles[t + 2] = i + 2;
            }

            var mesh = new Mesh();
            mesh.name = "dd_instant_cone";
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        void Update()
        {
            _elapsed += Time.deltaTime;
            float inDur = _shapeKind == AimShapeKind.Line
                ? ZoneCircleRules.InstantLineExpandSeconds
                : ZoneCircleRules.InstantFlashInSeconds;
            float holdEnd = inDur + ZoneCircleRules.InstantFlashHoldSeconds;
            float total = holdEnd + ZoneCircleRules.FadeOutSeconds;

            if (_shapeKind == AimShapeKind.Circle)
            {
                if (_circle != null)
                {
                    if (_elapsed < inDur)
                    {
                        float u = inDur > 0f ? _elapsed / inDur : 1f;
                        _circle.SetScaleFactor(Mathf.Lerp(ZoneCircleRules.InstantFlashStartScale, 1f, u));
                        _circle.SetAlpha(Mathf.Lerp(ZoneCircleRules.InstantFlashStartAlpha, 1f, u));
                    }
                    else if (_elapsed < holdEnd)
                    {
                        _circle.SetScaleFactor(1f);
                        _circle.SetAlpha(1f);
                    }
                    else if (!_fadeStarted)
                    {
                        _fadeStarted = true;
                        _circle.SetScaleFactor(1f);
                        _circle.SetAlpha(1f);
                        _circle.BeginFade();
                    }
                }
            }
            else
            {
                float reveal;
                float alpha;
                if (_elapsed < inDur)
                {
                    float u = inDur > 0f ? _elapsed / inDur : 1f;
                    reveal = _shapeKind == AimShapeKind.Line
                        ? u
                        : Mathf.Lerp(ZoneCircleRules.InstantFlashStartScale, 1f, u);
                    alpha = Mathf.Lerp(ZoneCircleRules.InstantFlashStartAlpha, 1f, u);
                }
                else if (_elapsed < holdEnd)
                {
                    reveal = 1f;
                    alpha = 1f;
                }
                else
                {
                    float k = ZoneCircleRules.FadeOutSeconds > 0f
                        ? (_elapsed - holdEnd) / ZoneCircleRules.FadeOutSeconds
                        : 1f;
                    reveal = 1f;
                    alpha = 1f - k;
                }
                if (alpha < 0f) alpha = 0f;
                ApplyNonCircle(reveal, alpha);
            }

            if (_elapsed >= total)
            {
                Destroy(gameObject);
            }
        }

        private void ApplyNonCircle(float reveal, float alpha)
        {
            if (_shapeKind == AimShapeKind.Line)
            {
                transform.localScale = new Vector3(_baseWidth, 1f, _baseLengthOrRadius * reveal);
            }
            else
            {
                transform.localScale = new Vector3(
                    _baseLengthOrRadius * reveal, 1f, _baseLengthOrRadius * reveal);
            }
            if (_mat != null)
            {
                Color c = _baseTint;
                c.a = _baseTint.a * alpha;
                ProcAssets.SetMaterialColor(_mat, c);
            }
        }

        private void OnDestroy()
        {
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
            if (_mesh != null)
            {
                Destroy(_mesh);
                _mesh = null;
            }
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
    }
}
