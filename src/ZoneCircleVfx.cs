using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 常驻领域 / 陷阱 / 引导 · 旋转法阵特效（Slice 2）—— 法阵渲染组件本体。
    // 只做组件与贴图库，不接宿主 / 引导 / 粒子 / cfg / 远端广播（Slice 3 起再接）。
    //
    // 层序（自下而上，设计定稿 §3）：
    //   ① 骨架双层（同一骨架贴图两份，外顺内逆反向旋转，转速取 ZoneCircleRules 常量，元素色 tint）
    //   ② 日月层（仅 slot kind=="zone" 领域）：太阳居中自转 + 月亮绕太阳公转 + 月相实时动态网格
    //      （Slice 12：弃 16 帧贴图轮播，每帧只改顶点 u → 连续高帧率；暗底满圆剪影保留）
    //   ③ 元素徽章（领域 = 叠在太阳中心；陷阱 / 引导 = 居中；图案按元素取 ZoneCircleRules.ElementBadgeKey）
    //   ④ 贴地：高度 = RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters（防与边界 torus 相交）
    //
    // 材质混合口径（审察 B5）：边界材质实为 alpha 混合；骨架/徽章/太阳走 body 型（SoulRingVisual 的
    // AlphaBlended 模板 + LegacyParticleDouble 0.5 补偿，图案锐利）—— 经 SoulRingVisual.CreateTintedDiscMaterial 公共入口，
    // 不在本文件复制探针（Gate b catch 双棘轮：本文件零 catch）。
    //
    // 尺寸单源（P1）：世界半径原样吃宿主传的 radius（单位圆盘 ±1 语义：localScale=radius ⇒ 直径 2r），
    // 本文件不做任何 RadiusMultiplier 再算、不钳制。
    //
    // 生命周期：
    //   · 宿主子节点 ⇒ 宿主销毁自动连坐；无独立 TTL（不排 Destroy(gameObject, t)、不 Invoke、不 expireAt）。
    //   · SetShown(bool)：宿主挂起时显隐（Slice 3 消费宿主同一份 suspended 布尔，禁第二份距离判定）。
    //   · BeginFade()：唯一例外 —— 淡出 0.5s：脱离宿主（SetParent(null)）→ alpha 1→0 + 转速衰减 → 自毁。
    //   · OnDestroy：显式销毁自己全部实例材质（共享贴图/圆盘网格为只读缓存，不销毁）。
    //   · Update 零堆分配：只写 transform / 材质属性 / 复用顶点表（Mesh.SetVertices）。
    // ============================================================================================

    /// <summary>旋转法阵渲染组件（宿主子节点）。工厂 <see cref="Spawn"/> 造层；生命周期 API 见类头注释。</summary>
    public sealed class ZoneCircleVfx : MonoBehaviour
    {
        /// <summary>层间微抬（世界米，防同高平面 z-fighting；root 未缩放，子层 localPosition.y 即世界米）。</summary>
        private const float LayerYStep = 0.001f;
        /// <summary>满圆暗底剪影比月相网格低一点（防同高平面 z-fighting）。</summary>
        private const float MoonShadowYOffset = 0.0004f;
        private static Mesh s_moonShadowMesh;

        private Material _matSkeletonOuter;
        private Material _matSkeletonInner;
        private Material _matOverlay;
        private Material _matSun;
        private Material _matMoon;
        private Material _matMoonBase;
        private Material _matBadge;

        private Transform _outerTransform;
        private Transform _innerTransform;
        private Transform _overlayTransform;
        private Transform _sunTransform;
        private Transform _moonTransform;
        private MeshRenderer _moonRenderer;
        private Transform _moonShadowTransform;
        private MeshRenderer _moonShadowRenderer;
        private Mesh _moonMesh;
        private List<Vector3> _moonVerts;
        private Mesh _revealOuterMesh;
        private Mesh _revealInnerMesh;
        private Color32[] _revealOuterColors;
        private Color32[] _revealInnerColors;
        private bool _revealMode;
        private float _reveal = 1f;
        private float _badgeRevealAlpha = 1f;
        private MeshRenderer[] _renderers;

        private Color _tintSkeleton;
        private Color _tintOverlay;
        private Color _tintBadge;
        private Color _tintSun;
        private Color _tintMoon;
        private Color _tintMoonBase;

        private bool _shown = true;
        private bool _fading;
        private float _fadeElapsed;
        private float _fadeDuration;
        private float _rotScale = 1f;
        private float _externalAlpha = 1f;
        private float _orbitDeg;
        private float _moonCos = 1f;
        // Slice 11：超载爆炸（陷阱引爆）状态
        private bool _bursting;
        private bool _burstExploded;
        private float _burstElapsed;
        private float _burstBaseScale = 1f;
        private Color _burstShockColor;

        // ---- 只读探针（供验收/源码锁/后续 Slice 观测；Spawn 后立即有效）----
        public int ProbeLayerCount { get; private set; }
        public string ProbeKind { get; private set; }
        public string ProbeElement { get; private set; }
        public string ProbeSkeletonKey { get; private set; }
        public string ProbeEmblemKey { get; private set; }
        public string ProbeElementOverlayKey { get; private set; }
        public float ProbeRadius { get; private set; }
        public bool ProbeHasSunMoon { get; private set; }
        public bool ProbeShown { get { return _shown; } }
        public bool ProbeFading { get { return _fading; } }
        public bool ProbeBursting { get { return _bursting; } }
        public float ProbeMoonCos { get { return _moonCos; } }

        /// <summary>
        /// 生成法阵（宿主在挂点处调用；本片不接宿主）。返回 null = 宿主为空 / 半径非正 / 类型未知（不冒充某族）。
        /// </summary>
        /// <param name="host">宿主 transform（法阵作为其子节点，随宿主销毁连坐）。</param>
        /// <param name="radius">世界真实半径（原样吃宿主真实半径；不另算不钳制；单位圆盘 ⇒ 直径 2×radius）。</param>
        /// <param name="kind">宿主类型：zone / trap / channel（经 ZoneCircleRules.SkeletonKey 映射骨架）。</param>
        /// <param name="element">元素词（经 ZoneCircleRules.ElementBadgeKey 映射徽章；元素色走 SkillProjectiles.ElementColor 单源）。</param>
        public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)
        {
            if (host == null) return null;
            if (radius <= 0f) return null;
            string skeletonKey = ZoneCircleRules.SkeletonKey(kind);
            if (skeletonKey == null) return null;

            string emblemKey = ZoneCircleRules.ElementBadgeKey(element);
            Color elementColor = SkillProjectiles.ElementColor(element);

            var root = new GameObject("dd_zone_circle");
            root.transform.SetParent(host, false);
            root.transform.localPosition = new Vector3(0f, RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters, 0f);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            var c = root.AddComponent<ZoneCircleVfx>();
            c.ProbeKind = kind;
            c.ProbeElement = element ?? "";
            c.ProbeSkeletonKey = skeletonKey;
            c.ProbeEmblemKey = emblemKey;
            string overlayKey = ZoneCircleRules.ElementOverlayKey(element);
            c.ProbeElementOverlayKey = overlayKey ?? "";
            c.ProbeRadius = radius;

            // 引导（kind=="channel"）径向软边揭幕：骨架外/内层改用同心环网格（真实尺寸不缩放，
            // SetReveal 就地改顶点色 alpha：从内向外软边显现；徽章等到 70% 后淡入）；
            // zone/trap/instant 仍用共享单位盘 + SetScaleFactor。
            bool isChannel = string.Equals(kind, "channel", System.StringComparison.Ordinal);
            c._revealMode = isChannel;
            if (isChannel)
            {
                c._revealOuterMesh = BuildRevealRingMesh(out c._revealOuterColors);
                c._revealInnerMesh = BuildRevealRingMesh(out c._revealInnerColors);
                c._reveal = 1f;
                c._badgeRevealAlpha = 1f;
            }

            // ① 骨架双层：外层 = 真实半径（直径 2r），内层同贴图缩小并反向旋转；元素色 tint。
            Texture2D skeletonTex = ZoneCircleTextureLibrary.GetVfxTexture(skeletonKey);
            c._tintSkeleton = WithAlpha(elementColor, ZoneCircleRules.SkeletonAlpha);
            c._outerTransform = c.CreateLayer(root.transform, "skeleton_outer", skeletonTex, c._tintSkeleton, radius, 0f,
                c._revealMode ? c._revealOuterMesh : SoulRingVisual.GetUnitDiscMesh(),
                out MeshRenderer outerRenderer, out c._matSkeletonOuter);
            c._innerTransform = c.CreateLayer(root.transform, "skeleton_inner", skeletonTex, c._tintSkeleton, radius * ZoneCircleRules.SkeletonInnerScale, LayerYStep,
                c._revealMode ? c._revealInnerMesh : SoulRingVisual.GetUnitDiscMesh(),
                out MeshRenderer innerRenderer, out c._matSkeletonInner);
            c.ProbeLayerCount = 2;

            // ①b 元素纹层（仅本地自己视角，element 非四元素为 null 不叠）：骨架层之上、日月/徽章之下，
            // 元素色 tint、scale=radius、反向旋转（-ElementOverlayDegPerSecond）。channel 揭示时共用外层同心环网格自动同款揭示。
            MeshRenderer overlayRenderer = null;
            if (overlayKey != null)
            {
                Texture2D overlayTex = ZoneCircleTextureLibrary.GetVfxTexture(overlayKey);
                c._tintOverlay = WithAlpha(elementColor, ZoneCircleRules.ElementOverlayAlpha);
                Mesh overlayMesh = c._revealMode ? c._revealOuterMesh : SoulRingVisual.GetUnitDiscMesh();
                c._overlayTransform = c.CreateLayer(root.transform, "element_overlay", overlayTex, c._tintOverlay, radius, LayerYStep * 2f,
                    overlayMesh, out overlayRenderer, out c._matOverlay);
                c.ProbeLayerCount += 1;
            }

            // ② 日月层：只给领域（zone）；陷阱 / 引导无日月层。
            bool isZone = string.Equals(kind, "zone", System.StringComparison.Ordinal);
            c.ProbeHasSunMoon = isZone;
            MeshRenderer sunRenderer = null;
            if (isZone)
            {
                Texture2D sunTex = ZoneCircleTextureLibrary.GetSunTexture();
                c._tintSun = WithAlpha(elementColor, ZoneCircleRules.SunAlpha);
                c._sunTransform = c.CreateLayer(root.transform, "sun", sunTex, c._tintSun, radius * ZoneCircleRules.SunScale, LayerYStep * 3f,
                    SoulRingVisual.GetUnitDiscMesh(),
                    out sunRenderer, out c._matSun);

                // 月相实时动态网格（Slice 12）：MeshFilter+MeshRenderer 自建，不用单位盘/不轮播贴图
                c._tintMoon = WithAlpha(elementColor, ZoneCircleRules.MoonAlpha);
                c._orbitDeg = 0f;
                Texture2D whiteTex = ZoneCircleTextureLibrary.GetWhitePixelTexture();
                float moonScale = radius * ZoneCircleRules.MoonScale;
                var moonGo = new GameObject("moon");
                moonGo.transform.SetParent(root.transform, false);
                moonGo.transform.localPosition = new Vector3(0f, LayerYStep * 4f, 0f);
                moonGo.transform.localRotation = Quaternion.identity;
                moonGo.transform.localScale = new Vector3(moonScale, moonScale, moonScale);
                var moonFilter = moonGo.AddComponent<MeshFilter>();
                c._moonMesh = BuildMoonPhaseMesh(out c._moonVerts);
                moonFilter.sharedMesh = c._moonMesh;
                c._moonRenderer = moonGo.AddComponent<MeshRenderer>();
                c._moonRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                c._moonRenderer.receiveShadows = false;
                c._matMoon = SoulRingVisual.CreateTintedDiscMaterial(c._tintMoon, whiteTex);
                if (c._matMoon != null) c._moonRenderer.sharedMaterial = c._matMoon;
                c._moonTransform = moonGo.transform;
                // 静态满圆暗底剪影（旧贴图 0.08 底盘的等价物：新月仍留淡剪影）：共享圆网格 + 独立实例材质 alpha×0.08
                c._tintMoonBase = WithAlpha(elementColor, ZoneCircleRules.MoonAlpha * ZoneCircleRules.MoonShadowAlpha);
                var shadowGo = new GameObject("moon_shadow");
                shadowGo.transform.SetParent(root.transform, false);
                shadowGo.transform.localPosition = new Vector3(0f, LayerYStep * 4f - MoonShadowYOffset, 0f);
                shadowGo.transform.localRotation = Quaternion.identity;
                shadowGo.transform.localScale = new Vector3(moonScale, moonScale, moonScale);
                var shadowFilter = shadowGo.AddComponent<MeshFilter>();
                shadowFilter.sharedMesh = GetOrCreateMoonShadowMesh();
                c._moonShadowRenderer = shadowGo.AddComponent<MeshRenderer>();
                c._moonShadowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                c._moonShadowRenderer.receiveShadows = false;
                c._matMoonBase = SoulRingVisual.CreateTintedDiscMaterial(c._tintMoonBase, whiteTex);
                if (c._matMoonBase != null) c._moonShadowRenderer.sharedMaterial = c._matMoonBase;
                c._moonShadowTransform = shadowGo.transform;
                c.UpdateMoonTransform();
                c.UpdateMoonPhaseMesh();
                c.ProbeLayerCount += 2;
            }

            // ③ 元素徽章：领域 = 叠在太阳中心（小尺寸）；陷阱/引导 = 居中（大尺寸）。
            float badgeScale = isZone ? radius * ZoneCircleRules.BadgeZoneScale : radius * ZoneCircleRules.BadgeCenteredScale;
            Texture2D badgeTex = ZoneCircleTextureLibrary.GetVfxTexture(emblemKey);
            c._tintBadge = WithAlpha(elementColor, ZoneCircleRules.BadgeAlpha);
            c.CreateLayer(root.transform, "emblem", badgeTex, c._tintBadge, badgeScale, LayerYStep * 5f,
                SoulRingVisual.GetUnitDiscMesh(),
                out MeshRenderer badgeRenderer, out c._matBadge);
            c.ProbeLayerCount += 1;

            c._renderers = new[] { outerRenderer, innerRenderer, overlayRenderer, sunRenderer, c._moonRenderer, c._moonShadowRenderer, badgeRenderer };
            return c;
        }

        /// <summary>
        /// 远端（队友端）青蓝简化入口（2026-12-20 尘拍板）：只画类型骨架双层反向转
        /// （zone/trap/channel 各自 SkeletonKey）+ 青蓝 tint（TeammateColorR/G/B）；
        /// 无元素纹层、无元素徽章、无日月、无粒子。channel 仍走 SetReveal 软边揭幕；本地 Spawn 行为/层序不变。
        /// </summary>
        public static ZoneCircleVfx SpawnTeammate(Transform host, float radius, string kind)
        {
            if (host == null) return null;
            if (radius <= 0f) return null;
            string skeletonKey = ZoneCircleRules.SkeletonKey(kind);
            if (skeletonKey == null) return null;

            var root = new GameObject("dd_zone_circle_teammate");
            root.transform.SetParent(host, false);
            root.transform.localPosition = new Vector3(0f, RangeVfxBudgetRules.GroundGapMeters + ZoneCircleRules.CircleGroundLiftMeters, 0f);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            var c = root.AddComponent<ZoneCircleVfx>();
            Color teammateColor = new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f);
            c.ProbeKind = kind;
            c.ProbeElement = "";
            c.ProbeSkeletonKey = skeletonKey;
            c.ProbeEmblemKey = "";
            c.ProbeElementOverlayKey = "";
            c.ProbeRadius = radius;
            c.ProbeHasSunMoon = false;
            bool isChannel = string.Equals(kind, "channel", System.StringComparison.Ordinal);
            c._revealMode = isChannel;
            if (isChannel)
            {
                c._revealOuterMesh = BuildRevealRingMesh(out c._revealOuterColors);
                c._revealInnerMesh = BuildRevealRingMesh(out c._revealInnerColors);
                c._reveal = 1f;
                c._badgeRevealAlpha = 1f;
            }
            Texture2D skeletonTex = ZoneCircleTextureLibrary.GetVfxTexture(skeletonKey);
            c._tintSkeleton = WithAlpha(teammateColor, ZoneCircleRules.SkeletonAlpha);
            c._outerTransform = c.CreateLayer(root.transform, "skeleton_outer", skeletonTex, c._tintSkeleton, radius, 0f,
                c._revealMode ? c._revealOuterMesh : SoulRingVisual.GetUnitDiscMesh(),
                out MeshRenderer outerRenderer, out c._matSkeletonOuter);
            c._innerTransform = c.CreateLayer(root.transform, "skeleton_inner", skeletonTex, c._tintSkeleton, radius * ZoneCircleRules.SkeletonInnerScale, LayerYStep,
                c._revealMode ? c._revealInnerMesh : SoulRingVisual.GetUnitDiscMesh(),
                out MeshRenderer innerRenderer, out c._matSkeletonInner);
            c.ProbeLayerCount = 2;
            c._renderers = new[] { outerRenderer, innerRenderer };
            return c;
        }

        /// <summary>
        /// 外部驱动（引导从内往外长）：整体缩放倍率。内部再走单源 <see cref="ZoneCircleRules.ScaleForProgress"/>（即
        /// ChannelRangeRules.Clamp01），不另写第二套判据；不重算半径（半径仍是 Spawn 传入的单源值）。
        /// </summary>
        public void SetScaleFactor(float factor)
        {
            float f = ZoneCircleRules.ScaleForProgress(factor);
            transform.localScale = new Vector3(f, f, f);
        }

        /// <summary>
        /// 引导径向软边揭幕（替代 channel 的 SetScaleFactor）：世界尺度不变（localScale 恒 1），
        /// 骨架外/内层各用同心环网格，每帧按 p（ScaleForProgress 单源）改顶点色 alpha：
        /// alpha(r)=clip((p-r)/soft,0,1)（soft=ChannelRevealSoftness），360° 从内向外软边渐变显现（无亮白前环）；
        /// 徽章不参与径向渐变，扫到 ChannelBadgeRevealStart 后淡入；非 channel（_revealMode=false）忽略。
        /// </summary>
        public void SetReveal(float reveal01)
        {
            if (!_revealMode || _revealOuterMesh == null || _revealInnerMesh == null) return;
            float p = ZoneCircleRules.ScaleForProgress(reveal01);
            if (_reveal == p) return;
            _reveal = p;
            UpdateChannelRevealMesh(p);
        }

        /// <summary>
        /// 外部驱动：整体透明度倍率 0..1（乘在各层基准 alpha 上；不新建/不增加材质，只改现有材质颜色）。
        /// </summary>
        public void SetAlpha(float alpha01)
        {
            float a = ZoneCircleRules.ScaleForProgress(alpha01);
            if (_externalAlpha == a) return;
            _externalAlpha = a;
            ApplyFadeAlpha(1f);
        }

        /// <summary>
        /// Stage E：外部色相覆盖（保留各层基准 alpha 与当前透明度倍率；用于通用预设换皮的法阵闪）。
        /// 不新建材质，只改现有实例层颜色。
        /// </summary>
        public void SetTint(Color tint)
        {
            _tintSkeleton = WithAlpha(tint, ZoneCircleRules.SkeletonAlpha);
            _tintOverlay = WithAlpha(tint, ZoneCircleRules.ElementOverlayAlpha);
            _tintBadge = WithAlpha(tint, ZoneCircleRules.BadgeAlpha);
            if (ProbeHasSunMoon)
            {
                _tintSun = WithAlpha(tint, ZoneCircleRules.SunAlpha);
                _tintMoon = WithAlpha(tint, ZoneCircleRules.MoonAlpha);
                _tintMoonBase = WithAlpha(tint, ZoneCircleRules.MoonAlpha * ZoneCircleRules.MoonShadowAlpha);
            }
            ApplyFadeAlpha(1f);
        }

        /// <summary>挂起联动（宿主唯一调用点）：幂等；只切渲染器 enabled，不销毁/不重建（材质仍是本组件实例）。</summary>
        public void SetShown(bool shown)
        {
            if (_shown == shown) return;
            _shown = shown;
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null) _renderers[i].enabled = shown;
            }
        }

        /// <summary>
        /// 开始淡出（唯一离场出口；幂等）：立即脱离宿主（SetParent(null)），0.5s 内 alpha 1→0 + 转速衰减 → 自毁。
        /// 淡出期间材质仍归本组件所有，由 OnDestroy 释放。
        /// </summary>
        public void BeginFade()
        {
            if (_fading) return;
            _fading = true;
            _fadeElapsed = 0f;
            _fadeDuration = ZoneCircleRules.FadeOutSeconds;
            transform.SetParent(null, true);
        }

        /// <summary>
        /// Slice 11：法阵「超载爆炸」演出（陷阱引爆；幂等）：立即脱离宿主（SetParent(null)），
        /// 蓄闪 0.28s（快闪 + 渐白）→ 过曝白闪 0.12s（纯白 + 触发爆炸演出）→ 爆散 0.22s（alpha→0、scale→1.35）→ 自毁。
        /// 参数 shockColor = 冲击波色（调用方用元素色单源/回退年份色）；全程零分配零 catch。
        /// </summary>
        public void BeginOverloadBurst(Color shockColor)
        {
            if (_bursting || _fading) return;
            _bursting = true;
            _burstExploded = false;
            _burstElapsed = 0f;
            _burstShockColor = shockColor;
            _burstBaseScale = transform.localScale.x > 0.0001f ? transform.localScale.x : 1f;
            transform.SetParent(null, true);
        }

        // 层工厂：单位圆盘（±1 方形平面）× scale（外层 = radius ⇒ 直径 2r），共享网格/动态网格 + 共享贴图 + 本层实例材质
        private Transform CreateLayer(Transform parent, string name, Texture2D tex, Color tint, float scale, float yOffset, Mesh layerMesh,
            out MeshRenderer renderer, out Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, yOffset, 0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(scale, scale, scale);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = layerMesh;
            renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            mat = SoulRingVisual.CreateTintedDiscMaterial(tint, tex);
            if (mat != null) renderer.sharedMaterial = mat;
            return go.transform;
        }



        void Update()
        {
            float dt = Time.deltaTime;
            float rotScale = _rotScale;

            // ① 骨架双层反向旋转（外顺内逆；转速单源 ZoneCircleRules 常量，符号在这里区分方向）
            if (_outerTransform != null) _outerTransform.Rotate(0f, ZoneCircleRules.OuterSkeletonDegPerSecond * rotScale * dt, 0f, Space.Self);
            if (_innerTransform != null) _innerTransform.Rotate(0f, -ZoneCircleRules.InnerSkeletonDegPerSecond * rotScale * dt, 0f, Space.Self);
            if (_overlayTransform != null) _overlayTransform.Rotate(0f, -ZoneCircleRules.ElementOverlayDegPerSecond * rotScale * dt, 0f, Space.Self);

            // ② 日月层（仅领域）：太阳自转 + 月亮公转 + 月相动态网格（每帧连续）
            if (ProbeHasSunMoon)
            {
                if (_sunTransform != null) _sunTransform.Rotate(0f, (360f / ZoneCircleRules.SunSpinPeriodSeconds) * rotScale * dt, 0f, Space.Self);
                _orbitDeg += (360f / ZoneCircleRules.MoonOrbitPeriodSeconds) * rotScale * dt;
                if (_orbitDeg >= 360f) _orbitDeg -= 360f;
                UpdateMoonTransform();
                UpdateMoonPhaseMesh();
            }

            // 超载爆炸（Slice 11：陷阱引爆；三阶段，结束后自毁）
            if (_bursting)
            {
                _burstElapsed += dt;
                if (DriveOverloadBurst())
                {
                    Destroy(gameObject);
                    return;
                }
                return;
            }

            // 淡出尾巴（唯一例外：0.5s 离场尾，允许自毁）
            if (_fading)
            {
                _fadeElapsed += dt;
                float k = _fadeDuration > 0f ? _fadeElapsed / _fadeDuration : 1f;
                if (k >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
                _rotScale = 1f - k;
                ApplyFadeAlpha(1f - k);
            }
        }

        /// <summary>
        /// 超载爆炸三阶段驱动（返回 true = 总时长已到，应自毁）：
        /// ① 蓄闪：方波 alpha 0.35↔1.0 + tint 向白混 0→0.6 + 轻微缩放脉动；
        /// ② 过曝白闪：tint 纯白、alpha=1、scale 1→1.10；本段起点触发一次 DdNovaRing + fx_dynamite_explosion；
        /// ③ 爆散：alpha 1→0、scale →1.35。零分配。
        /// </summary>
        private bool DriveOverloadBurst()
        {
            float charge = ZoneCircleRules.OverloadBurstChargeSeconds;
            float flash = ZoneCircleRules.OverloadBurstFlashSeconds;
            float scatter = ZoneCircleRules.OverloadBurstScatterSeconds;
            float chargeEnd = charge;
            float flashEnd = charge + flash;
            float total = flashEnd + scatter;
            float t = _burstElapsed;

            // 闪白时刻（第 2 段起点）才出爆炸演出：即使帧步长跳段也必须补发一次
            if (t >= chargeEnd && !_burstExploded)
            {
                _burstExploded = true;
                Vector3 center = transform.position;
                DdNovaRing.Spawn(center, _burstShockColor, ProbeRadius, ZoneCircleRules.OverloadBurstShockwaveSeconds);
                SkillSystem.SpawnVfx("fx_dynamite_explosion", center + Vector3.up * 0.3f);
            }

            if (t < chargeEnd)
            {
                float u = charge > 0f ? t / charge : 1f;
                float flicker = Mathf.Repeat(t * ZoneCircleRules.OverloadBurstFlickerHz, 1f) < 0.5f
                    ? 1f : ZoneCircleRules.OverloadBurstFlickerMinAlpha;
                float whiten = ZoneCircleRules.OverloadBurstWhiteningMax * u;
                float pulse = 1f + ZoneCircleRules.OverloadBurstChargeScalePulse * Mathf.Sin(t * 160f);
                ApplyBurst(whiten, flicker, pulse);
                return false;
            }
            if (t < flashEnd)
            {
                float u = flash > 0f ? (t - chargeEnd) / flash : 1f;
                float scale = 1f + (ZoneCircleRules.OverloadBurstFlashScale - 1f) * u;
                ApplyBurst(1f, 1f, scale);
                return false;
            }
            if (t < total)
            {
                float u = scatter > 0f ? (t - flashEnd) / scatter : 1f;
                float alpha = 1f - u;
                float scale = ZoneCircleRules.OverloadBurstFlashScale
                    + (ZoneCircleRules.OverloadBurstScatterScale - ZoneCircleRules.OverloadBurstFlashScale) * u;
                ApplyBurst(1f, alpha, scale);
                return false;
            }
            return true;
        }

        /// <summary>超载爆炸：把各层 tint 向白混 whiten、alpha 乘 alphaScale、整体缩放乘 scaleMul（零分配）。</summary>
        private void ApplyBurst(float whiten, float alphaScale, float scaleMul)
        {
            ApplyBurstLayer(_matSkeletonOuter, _tintSkeleton, whiten, alphaScale);
            ApplyBurstLayer(_matSkeletonInner, _tintSkeleton, whiten, alphaScale);
            ApplyBurstLayer(_matOverlay, _tintOverlay, whiten, alphaScale);
            ApplyBurstLayer(_matBadge, _tintBadge, whiten, alphaScale);
            if (ProbeHasSunMoon)
            {
                ApplyBurstLayer(_matSun, _tintSun, whiten, alphaScale);
                ApplyBurstLayer(_matMoon, _tintMoon, whiten, alphaScale);
                ApplyBurstLayer(_matMoonBase, _tintMoonBase, whiten, alphaScale);
            }
            Vector3 s = transform.localScale;
            s.x = _burstBaseScale * scaleMul;
            s.y = _burstBaseScale * scaleMul;
            s.z = _burstBaseScale * scaleMul;
            transform.localScale = s;
        }

        private static void ApplyBurstLayer(Material mat, Color baseTint, float whiten, float alphaScale)
        {
            if (mat == null) return;
            Color c = baseTint;
            c.r = Mathf.Lerp(baseTint.r, 1f, whiten);
            c.g = Mathf.Lerp(baseTint.g, 1f, whiten);
            c.b = Mathf.Lerp(baseTint.b, 1f, whiten);
            c.a = baseTint.a * alphaScale;
            ProcAssets.SetMaterialColor(mat, c);
        }

        // 月亮沿圆轨道公转（轨道半径 = 宿主真实半径 × MoonOrbitRadiusFactor）；暗底剪影与月相网格同轨。
        // 月相：亮面恒在网格/贴图 +X 侧、暗缺在 -X 侧（实时网格边界 = 椭圆弧 u=k√(1-v²) 与右半圆之间）。
        // Unity 左手系：Quaternion.Euler(0, φ, 0) 把局部 (x,z) 旋到 x' = x·cosφ + z·sinφ、z' = -x·sinφ + z·cosφ；
        // 局部 +X 变成 (cosφ, -sinφ)。取 φ = 180° - 公转角 θ 得 (-cosθ, -sinθ)，恰是从月亮位置 (cosθ, sinθ)
        // 指向圆心太阳的方向 ⇒ 亮面/凸面朝太阳、凹口背向太阳朝外（尘拍板；勿改成 φ = -θ 或 +θ）。
        private void UpdateMoonTransform()
        {
            if (_moonTransform == null) return;
            float rad = _orbitDeg * Mathf.Deg2Rad;
            float orbitRadius = ProbeRadius * ZoneCircleRules.MoonOrbitRadiusFactor;
            _moonTransform.localPosition = new Vector3(Mathf.Cos(rad) * orbitRadius, LayerYStep * 4f, Mathf.Sin(rad) * orbitRadius);
            _moonTransform.localRotation = Quaternion.Euler(0f, 180f - _orbitDeg, 0f);
            if (_moonShadowTransform != null)
            {
                _moonShadowTransform.localPosition = new Vector3(Mathf.Cos(rad) * orbitRadius, LayerYStep * 4f - MoonShadowYOffset, Mathf.Sin(rad) * orbitRadius);
            }
        }

        /// <summary>
        /// 实时月相网格（Slice 12）：亮面条件 u &gt; k·√(1-v²) ⇒ 亮区边界 = 椭圆弧 u=k√(1-v²) 与右半圆 u=+√(1-v²)
        /// 之间的带状区域；k=+1 新月面积 0、k=-1 满月整圆。顶点 0 为中心占位，索引 1..N+1 = 椭圆弧
        /// （v 从 -1 到 +1），索引 1+(N+1).. = 右半圆弧（v 从 +1 到 -1）；三角索引一次写死。
        /// 配对必须按**同一 v**：b_i 的 v = 1-2i/n = -v(a_i) 与 a_i 反向 ⇒ 第 i 个四边形取
        /// b0 = bBase + (n - i)、b1 = bBase + (n - i - 1)（镜像 b 索引），否则 a 与 v 相反的 b 相连会把
        /// 月相糊成恒半圆。
        /// </summary>
        private static Mesh BuildMoonPhaseMesh(out List<Vector3> verts)
        {
            int n = ZoneCircleRules.MoonMeshSegments;
            int count = 1 + 2 * (n + 1);
            verts = new List<Vector3>(count);
            for (int i = 0; i < count; i++) verts.Add(Vector3.zero);
            var indices = new int[n * 6];
            int aBase = 1;
            int bBase = 1 + (n + 1);
            int t = 0;
            for (int i = 0; i < n; i++)
            {
                int a0 = aBase + i;
                int a1 = aBase + i + 1;
                int b0 = bBase + (n - i);
                int b1 = bBase + (n - i - 1);
                indices[t++] = a0; indices[t++] = a1; indices[t++] = b0;
                indices[t++] = a1; indices[t++] = b1; indices[t++] = b0;
            }
            var mesh = new Mesh();
            mesh.name = "dd_vfx_moon_phase";
            mesh.MarkDynamic();
            mesh.SetVertices(verts);
            mesh.SetTriangles(indices, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));
            return mesh;
        }

        /// <summary>每帧更新月相顶点（零 new/零分配）：k=cos(公转角)，只改 u，连续高帧率。不 RecalculateBounds。</summary>
        private void UpdateMoonPhaseMesh()
        {
            if (_moonMesh == null || _moonVerts == null) return;
            float k = Mathf.Cos(_orbitDeg * Mathf.Deg2Rad);
            _moonCos = k;
            int n = ZoneCircleRules.MoonMeshSegments;
            int bBase = 1 + (n + 1);
            for (int i = 0; i <= n; i++)
            {
                float vA = -1f + 2f * i / n;
                float sA = Mathf.Sqrt(Mathf.Max(0f, 1f - vA * vA));
                Vector3 pa = _moonVerts[1 + i];
                pa.x = k * sA; pa.y = 0f; pa.z = vA;
                _moonVerts[1 + i] = pa;
                float vB = 1f - 2f * i / n;
                float sB = Mathf.Sqrt(Mathf.Max(0f, 1f - vB * vB));
                Vector3 pb = _moonVerts[bBase + i];
                pb.x = sB; pb.y = 0f; pb.z = vB;
                _moonVerts[bBase + i] = pb;
            }
            _moonMesh.SetVertices(_moonVerts);
        }

        // 静态满圆暗底网格（共享只读缓存，不随实例销毁）：XZ 平面单位圆 ±1，N 段三角扇
        private static Mesh GetOrCreateMoonShadowMesh()
        {
            if (s_moonShadowMesh != null) return s_moonShadowMesh;
            int n = ZoneCircleRules.MoonMeshSegments;
            var verts = new List<Vector3>(n + 2);
            verts.Add(Vector3.zero);
            for (int i = 0; i <= n; i++)
            {
                float a = (Mathf.PI * 2f * i) / n;
                verts.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
            }
            var tris = new int[n * 3];
            for (int i = 0; i < n; i++)
            {
                tris[i * 3] = 0;
                tris[i * 3 + 1] = 1 + ((i + 1) % n);
                tris[i * 3 + 2] = 1 + i;
            }
            var mesh = new Mesh();
            mesh.name = "dd_vfx_moon_shadow";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));
            s_moonShadowMesh = mesh;
            return mesh;
        }

        private void ApplyFadeAlpha(float inv)
        {
            float m = _externalAlpha * inv;
            Color c = _tintSkeleton;
            c.a *= m;
            ProcAssets.SetMaterialColor(_matSkeletonOuter, c);
            ProcAssets.SetMaterialColor(_matSkeletonInner, c);

            if (_matOverlay != null)
            {
                Color o = _tintOverlay;
                o.a *= m;
                ProcAssets.SetMaterialColor(_matOverlay, o);
            }

            Color b = _tintBadge;
            b.a *= m * _badgeRevealAlpha;
            ProcAssets.SetMaterialColor(_matBadge, b);

            if (ProbeHasSunMoon)
            {
                Color s = _tintSun;
                s.a *= m;
                ProcAssets.SetMaterialColor(_matSun, s);
                Color mo = _tintMoon;
                mo.a *= m;
                ProcAssets.SetMaterialColor(_matMoon, mo);
                Color mb = _tintMoonBase;
                mb.a *= m;
                ProcAssets.SetMaterialColor(_matMoonBase, mb);
            }
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            return new Color(c.r, c.g, c.b, alpha);
        }

        // 引导径向软边揭幕同心环扇形网格：ringCount × seg，UV 全图映射 (0.5+0.5x, 0.5+0.5z)；
        // 顶点位置/索引/bounds 一次写死，顶点色数组预分配；每帧由 SetReveal 只改顶点 alpha（Mesh.colors32，零分配）。
        private static Mesh BuildRevealRingMesh(out Color32[] colors)
        {
            int rings = ZoneCircleRules.ChannelRevealRings;
            int seg = ZoneCircleRules.ChannelRevealSegments;
            int vertCount = 1 + rings * seg;
            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            colors = new Color32[vertCount];
            verts[0] = Vector3.zero;
            uvs[0] = new Vector2(0.5f, 0.5f);
            colors[0] = RevealVertexColor(1f, 0f);
            for (int ring = 1; ring <= rings; ring++)
            {
                float r = ring / (float)rings;
                Color32 c = RevealVertexColor(1f, r);
                int baseIdx = 1 + (ring - 1) * seg;
                for (int j = 0; j < seg; j++)
                {
                    float phi = (2f * Mathf.PI * j) / seg;
                    float x = Mathf.Cos(phi) * r;
                    float z = Mathf.Sin(phi) * r;
                    int idx = baseIdx + j;
                    verts[idx] = new Vector3(x, 0f, z);
                    uvs[idx] = new Vector2(0.5f + 0.5f * x, 0.5f + 0.5f * z);
                    colors[idx] = c;
                }
            }
            var normals = new Vector3[vertCount];
            for (int i = 0; i < vertCount; i++) normals[i] = Vector3.up;
            var tris = new int[(seg + (rings - 1) * seg * 2) * 3];
            int t = 0;
            for (int j = 0; j < seg; j++)
            {
                int a = 1 + j;
                int b = 1 + ((j + 1) % seg);
                tris[t++] = 0; tris[t++] = b; tris[t++] = a;
            }
            for (int ring = 1; ring < rings; ring++)
            {
                int innerBase = 1 + (ring - 1) * seg;
                int outerBase = 1 + ring * seg;
                for (int j = 0; j < seg; j++)
                {
                    int jn = (j + 1) % seg;
                    int a = innerBase + j;
                    int c = innerBase + jn;
                    int b = outerBase + j;
                    int d = outerBase + jn;
                    tris[t++] = a; tris[t++] = c; tris[t++] = d;
                    tris[t++] = a; tris[t++] = d; tris[t++] = b;
                }
            }
            var mesh = new Mesh();
            mesh.name = "dd_channel_reveal_ring";
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = normals;
            mesh.colors32 = colors;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));
            return mesh;
        }

        private static Color32 RevealVertexColor(float p, float r)
        {
            float a = ZoneCircleRules.ChannelRevealVertexAlpha(p, r);
            return new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
        }

        private void UpdateChannelRevealMesh(float p)
        {
            UpdateRevealColors(_revealOuterMesh, _revealOuterColors, p);
            UpdateRevealColors(_revealInnerMesh, _revealInnerColors, p);
            float badge = ZoneCircleRules.ChannelBadgeRevealAlpha(p);
            if (_badgeRevealAlpha != badge)
            {
                _badgeRevealAlpha = badge;
                ApplyFadeAlpha(1f);
            }
        }

        private static void UpdateRevealColors(Mesh mesh, Color32[] colors, float p)
        {
            if (mesh == null || colors == null) return;
            int rings = ZoneCircleRules.ChannelRevealRings;
            int seg = ZoneCircleRules.ChannelRevealSegments;
            colors[0] = RevealVertexColor(p, 0f);
            for (int ring = 1; ring <= rings; ring++)
            {
                float r = ring / (float)rings;
                Color32 c = RevealVertexColor(p, r);
                int baseIdx = 1 + (ring - 1) * seg;
                for (int j = 0; j < seg; j++) colors[baseIdx + j] = c;
            }
            mesh.colors32 = colors;
        }

        void OnDestroy()
        {
            // 实例材质必须显式释放（每层一份 CreateTintedDiscMaterial 实例；共享贴图/圆盘网格不销毁）
            if (_matSkeletonOuter != null) { Destroy(_matSkeletonOuter); _matSkeletonOuter = null; }
            if (_matSkeletonInner != null) { Destroy(_matSkeletonInner); _matSkeletonInner = null; }
            if (_matSun != null) { Destroy(_matSun); _matSun = null; }
            if (_matMoon != null) { Destroy(_matMoon); _matMoon = null; }
            if (_matMoonBase != null) { Destroy(_matMoonBase); _matMoonBase = null; }
            if (_matOverlay != null) { Destroy(_matOverlay); _matOverlay = null; }
            if (_matBadge != null) { Destroy(_matBadge); _matBadge = null; }
            // 月相动态网格为每实例一次性建（共享圆盘/暗底网格不销毁）
            if (_moonMesh != null) { Destroy(_moonMesh); _moonMesh = null; }
            // 引导径向软边揭幕同心环网格（外/内各一份；非 channel 为 null）
            if (_revealOuterMesh != null) { Destroy(_revealOuterMesh); _revealOuterMesh = null; }
            if (_revealInnerMesh != null) { Destroy(_revealInnerMesh); _revealInnerMesh = null; }
        }
    }
}
