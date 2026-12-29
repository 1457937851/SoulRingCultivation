using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G2（R1 主体 / D3 落地）——渲染层。
    //
    // 三层分治（规格书 §4）：本文件属「真实几何层」，与演出层（DdConeSweepVfx / DdSealVfx /
    // DdNovaRing，本波次**零改动**）互不重叠：
    //   · 演出层 = 风格化瞬时特效（可钳制、可缩放、一闪而过）；
    //   · 真实几何层（本文件）= 真实结算几何的线框轮廓，**禁钳制**、尺寸逐字段来自单源：
    //       - 领域边界：宿主 `DdPersistentZone._radius`（已含 mul）——**禁再乘、禁钳制**；
    //       - 瞬时余留：G1 `RangeGeometry.Shape`（扇 = Range×mul / 圆 = Radius×mul / 线 = Length×mul & Width×mul）。
    //   · 输入辅助层 = DdAimFeedbackPreview（瞄准会话，本片零改动）。
    //
    // 禁令边界（规格书 §0.2 / §5-G2-4）：G2 两个组件仍**不新拼任何立体物**（禁 CreatePrimitive / 禁 new Mesh / 禁 MeshCollider）。
    //   · DdRangeLingerVfx：仍用 ProcAssets 现成网格 + GetRangeWireMaterial（UV 无关线框材质）。
    //   · DdZoneBoundaryVfx（Slice 6 起）：外圈改魂环同款地面窄槽花纹环带，改用 SoulRingVisual 共享单位圆盘 +
    //     GetOrCreateGroundBodyTexture（最窄桶 3）+ CreateTintedDiscMaterial（body 工厂，alpha 混合 + 0.5 补偿）；
    //     本条是对旧的「只许 ProcAssets + GetGlowMaterial」的 Slice 6 豁免注（仍禁新拼立体物，非放宽禁令）。
    // P2-7 天降件（DdSkyfallPiece/DdSkyfallVfx）是**另一个系统**（演出层，不是真实几何层），不受本条禁令约束；
    // 但它受 UV 纪律约束（GetGlowMaterial 只喂有 UV 的网格 ⇒ 用 Cube 图元，禁 LanceTip/LineRibbon 等无 UV 程序网格）。
    //
    // 材质纪律（规格书 §2.6 / R7 防泄漏）：每个实例材质（GetGlowMaterial / GetRangeWireMaterial / CreateTintedDiscMaterial
    // 各自 new）都必须在 OnDestroy 显式 Destroy 自己那份，否则长局持续施放会漏材质。
    // ============================================================================================

    /// <summary>
    /// 领域 / 陷阱常驻边界（`persistent_zone` 的真实半径边界；Slice 6 起为魂环同款地面窄槽花纹环带，非线框）。
    ///
    /// 生命周期完全寄生在宿主 <see cref="DdPersistentZone"/> 上（规格书 §5-G2-1）：
    ///   · 宿主 Init 末尾作为**子节点**生成 ⇒ follow_caster 自动跟随、宿主 Destroy 自动销毁；
    ///   · 挂起期（施法者 &gt; 64m）由宿主 `SetActive(false)`，恢复自动显——本组件**不自判挂起**
    ///     （显隐消费宿主那一份 ShouldSuspend 判定，禁在本文件再算一次距离/阈值）；
    ///   · **无独立 TTL**：本文件不写 expireAt / 不自毁（R7：常驻视觉泄漏的主因就是「以为自己有表」）。
    ///   · 尺寸 = 宿主传入的 `_radius`（已含 mul）：本文件不做任何乘法/钳制（三层分治铁律）。
    /// </summary>
    public sealed class DdZoneBoundaryVfx : MonoBehaviour
    {
        // 地面窄槽花纹选桶（Slice 6 单一真源 = ZoneCircleRules.BoundaryRingBucketIndex = 6）：
        // SoulRingGroundBandRules.BucketOf(6) == 桶 3（最窄桶 HalfWidth=0.02850）；固定取该桶、不走 Pick*（不随玩家 cfg 显示风格切换）。

        private Material _mat;
        private Color _baseTint;
        private string _tintProp;
        private float _phase;
        private float _t0;

        /// <summary>
        /// 生成边界环（宿主在 `DdPersistentZone.Init` 末尾调用；陷阱与领域同等待遇，边界 = 引爆/作用半径）。
        /// Slice 6：外圈 = 魂环同款地面窄槽花纹带（带心对齐真实半径），颜色仍 = 调用方传入的年份色（D14）。
        /// </summary>
        /// <param name="host">宿主 transform（zone/trap 的 GameObject；子节点随宿主移动、随宿主销毁）。</param>
        /// <param name="radius">真实半径（= 宿主 `_radius` 字段，已含 mul）。原样吃，禁再乘禁钳制。</param>
        /// <param name="color">外圈颜色（= 宿主算好的年份色 `_boundaryColor`，D14）。</param>
        public static DdZoneBoundaryVfx Spawn(Transform host, float radius, Color color)
        {
            if (host == null) return null;
            var go = new GameObject("dd_zone_boundary");
            go.transform.SetParent(host, false);
            // 贴地：单位圆盘 + 地面窄槽花纹贴图（带心归一 0.90）按 radius/0.90 放大 ⇒ 半径 R 处 = 带心
            // （所见半径 = 圆心到带心）；抬 GroundGapMeters 防 z-fighting。
            go.transform.localPosition = new Vector3(0f, RangeVfxBudgetRules.GroundGapMeters, 0f);
            go.transform.localRotation = Quaternion.identity;
            float scale = radius / SoulRingVisual.GroundBandCenterNorm;
            go.transform.localScale = new Vector3(scale, scale, scale);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = SoulRingVisual.GetUnitDiscMesh();
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            // 外圈颜色语义不变（D14 年份色）；材质走魂环同款 body（alpha 混合 + 0.5 补偿），
            // 贴图固定取地面窄槽花纹最窄桶 3（不走 Pick*）。
            Color bodyColor = color;
            bodyColor.a = RangeVfxBudgetRules.BoundaryAlpha;
            Texture2D bandTex = SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex);
            Material mat = SoulRingVisual.CreateTintedDiscMaterial(bodyColor, bandTex);
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdZoneBoundaryVfx>();
            c._mat = mat;
            if (mat != null)
            {
                // 写色约定照 SoulRingVisual body 那套：材质 _TintColor 已内置 0.5 补偿，
                // Update 只在这份基准上乘呼吸系数（绝不重写未补偿值导致双倍）。
                if (mat.HasProperty("_TintColor")) c._tintProp = "_TintColor";
                else if (mat.HasProperty("_Color")) c._tintProp = "_Color";
                c._baseTint = !string.IsNullOrEmpty(c._tintProp) ? mat.GetColor(c._tintProp) : bodyColor;
            }
            else
            {
                c._baseTint = bodyColor;
            }
            // 相位按宿主实例打散：同屏多个领域不同步呼吸，看起来像「活着的圈」而不是整屏一起闪。
            c._phase = (Mathf.Abs(host.GetInstanceID()) % 1000) / 1000f * Mathf.PI * 2f;
            c._t0 = Time.time;
            return c;
        }

        /// <summary>挂起联动（宿主唯一调用点）：挂起期隐藏、恢复自动显。幂等（同值不重复 SetActive）。</summary>
        public void SetShown(bool shown)
        {
            if (gameObject.activeSelf != shown) gameObject.SetActive(shown);
        }

        void Update()
        {
            if (_mat == null || string.IsNullOrEmpty(_tintProp)) return;
            // Slice 10：外圈魂环环带反向自转（与骨架外层正向相反；localScale 不变 ⇒ 带心半径不变）
            transform.Rotate(0f, -ZoneCircleRules.BoundaryRingDegPerSecond * Time.deltaTime, 0f, Space.Self);
            // 恒定 alpha 呼吸 ±10%（曲线在 Core 单源；本处只把结果写进材质，不改幅度）
            float alpha = RangeVfxBudgetRules.BoundaryAlphaAt(Time.time - _t0, _phase);
            float ratio = alpha / RangeVfxBudgetRules.BoundaryAlpha;
            Color c = _baseTint;
            c.a = _baseTint.a * ratio;
            if (_mat.HasProperty(_tintProp)) _mat.SetColor(_tintProp, c);
        }

        void OnDestroy()
        {
            // 实例材质必须显式释放（CreateTintedDiscMaterial 每次 new；不释放 = 长局泄漏）
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }
    }

    // ============================================================================================
    // P2 波 · 片 2 · P2-7「落雨 / 落雷」天降件（渲染层，纯本地：零 ZDO / 零 RPC / 零碰撞 / 零伤害）。
    //
    // 造型族 / 节拍 / 件数 / 下落时长 / 并发上限的**数字单源**在 Core SkyfallRules（preset 名 ↔ SkyfallKind
    // 映射、IntervalOf / CountOf / FallDurationOf / SpawnHeightFor / MaxConcurrent）；本文件只做
    // 「按给到的 kind 在 host 上方造小块 → 匀速落到底 → 落地火花 → 自毁」。
    // **本文件不写四个 preset 名**（源码锁：preset 名只出现在 PresentationResourceCatalog 与
    // SoulSkillFx.SpawnPresetVfx 的 case 标签）。
    //
    // 材质纪律与 DdZoneBoundaryVfx 同一条：每件一个 GetGlowMaterial 实例材质、OnDestroy 显式 Destroy。
    // 与 RangeVfxBudgetRules（范围残留轮廓）**不复用数字**：那是另一个系统（可数短命件 vs 每拍新生落物）。
    // ============================================================================================

    /// <summary>
    /// 单块落物（由 <see cref="DdSkyfallVfx"/> 周期生成，或 <see cref="DdSkyfallVfx.Burst"/> 施放瞬间批量生成）。
    /// 匀速下落（速度 = 出生高度 / 下落时长，不做重力加速），落地触发一次 <c>vfx_HitSparks</c> 后自毁。
    /// </summary>
    public sealed class DdSkyfallPiece : MonoBehaviour
    {
        /// <summary>全局部同屏存活落物计数（并发帽在 <see cref="SkyfallRules.MaxConcurrent"/>，
        /// 出生前由调用方查、本件 OnDestroy 释放；静态共享，所有域同用一个帽）。</summary>
        public static int LiveCount;

        private Vector3 _start;
        private float _targetY;
        private float _fallSeconds;
        private float _t0;
        private Material _mat;

        /// <summary>造一块落物（并发帽外返回 null；颜色乘 0.8 防透明材质叠加发白，spec §5.8）。
        /// UV 纪律（RangeVfxWiringLockTests 白名单锁）：GetGlowMaterial 只喂有 UV 的网格 ⇒ 全部用 Cube 图元；
        /// LanceTip/LineRibbon 等无 UV 程序网格配它整件隐形（已实读锁注），不在候选。Cube 自带的碰撞体立即拆（零碰撞红线）。</summary>
        public static DdSkyfallPiece Spawn(Vector3 start, float targetY, SkyfallKind kind, Color color)
        {
            if (LiveCount >= SkyfallRules.MaxConcurrent) return null;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "dd_skyfall_piece";
            go.transform.position = start;
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);

            Vector3 scale;
            Quaternion rot;
            switch (kind)
            {
                case SkyfallKind.Meteor:
                    // 火块/陨石：中等方块 + 随机自旋。
                    scale = new Vector3(0.5f, 0.5f, 0.5f);
                    rot = Quaternion.Euler(37f, 71f, 23f);
                    break;
                case SkyfallKind.Bolt:
                    // 闪电柱：高瘦发光柱。
                    scale = new Vector3(0.22f, 2.4f, 0.22f);
                    rot = Quaternion.identity;
                    break;
                case SkyfallKind.ArrowRain:
                    // 箭矢：细长斜向下扎。
                    scale = new Vector3(0.1f, 0.7f, 0.1f);
                    rot = Quaternion.Euler(55f, 0f, 0f);
                    break;
                default:
                    // 冰锥：细长竖直下插（视觉密度最高）。
                    scale = new Vector3(0.12f, 1.1f, 0.12f);
                    rot = Quaternion.identity;
                    break;
            }
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            Material mat = ProcAssets.GetGlowMaterial(SoftenedColor(color));
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdSkyfallPiece>();
            c._start = start;
            c._targetY = targetY;
            c._fallSeconds = SkyfallRules.FallDurationOf(kind);
            c._t0 = Time.time;
            c._mat = mat;
            LiveCount++;
            return c;
        }

        private static Color SoftenedColor(Color c)
        {
            return new Color(c.r * 0.8f, c.g * 0.8f, c.b * 0.8f, c.a);
        }

        void Update()
        {
            float t = SkyfallRules.ProgressAt(Time.time - _t0, _fallSeconds);
            if (t >= 1f)
            {
                SkillSystem.SpawnVfx("vfx_HitSparks", new Vector3(_start.x, _targetY + 0.05f, _start.z));
                Destroy(gameObject);
                return;
            }
            transform.position = new Vector3(_start.x, Mathf.Lerp(_start.y, _targetY, t), _start.z);
        }

        void OnDestroy()
        {
            LiveCount = Mathf.Max(0, LiveCount - 1);
            // 实例材质必须显式释放（GetGlowMaterial 每次 new；不释放 = 长局泄漏）
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }
    }

    /// <summary>
    /// 天降件周期生成器（<see cref="DdPersistentZone"/> 的子节点，生命周期完全寄生在宿主上）：
    /// 每 <c>interval</c> 拍在域内随机水平点上方 12~18m 造 <see cref="SkyfallRules.CountOf"/> 块落物。
    /// 挂起期由宿主 <see cref="SetShown"/> 关 GameObject（与边界环同一份 suspended 布尔，本组件不自判挂起）。
    /// </summary>
    public sealed class DdSkyfallVfx : MonoBehaviour
    {
        private SkyfallKind _kind;
        private float _radius;
        private Color _color;
        private float _interval;
        private float _nextAt;

        /// <summary>
        /// 领域内周期天降件的唯一挂点（spec §5.3-3：全仓仅 <see cref="DdPersistentZone.Init"/> 调本方法）。
        /// </summary>
        public static DdSkyfallVfx Spawn(Transform host, float radius, Color color, SkyfallKind kind, float interval)
        {
            if (host == null || kind == SkyfallKind.None) return null;
            var go = new GameObject("dd_skyfall");
            go.transform.SetParent(host, false);
            go.transform.localPosition = Vector3.zero;
            var c = go.AddComponent<DdSkyfallVfx>();
            c._kind = kind;
            c._radius = Mathf.Max(0.5f, radius);
            c._color = color;
            c._interval = SkyfallRules.ClampInterval(interval);
            c._nextAt = Time.time + 0.05f;
            return c;
        }

        /// <summary>挂起联动（宿主唯一调用点）：挂起期隐藏（子节点 SetActive 后 Update 不再跑），恢复自动显。</summary>
        public void SetShown(bool shown)
        {
            if (gameObject.activeSelf != shown) gameObject.SetActive(shown);
        }

        /// <summary>
        /// 施放瞬间的一次性爆发（<c>SoulSkillFx.SpawnPresetVfx</c> 的四个天降 case 唯一调用点）：
        /// 「咒起即见」一波落物，与后续周期件互补；仍受 <see cref="SkyfallRules.MaxConcurrent"/> 并发帽。
        /// </summary>
        public static void Burst(Vector3 center, float radius, Color color, SkyfallKind kind)
        {
            if (kind == SkyfallKind.None) return;
            int count = SkyfallRules.CountOf(kind, UnityEngine.Random.Range(int.MinValue, int.MaxValue));
            for (int i = 0; i < count; i++)
            {
                SpawnPiece(center, radius, color, kind, UnityEngine.Random.Range(int.MinValue, int.MaxValue));
            }
        }

        void Update()
        {
            if (Time.time < _nextAt) return;
            _nextAt = Time.time + _interval;
            int count = SkyfallRules.CountOf(_kind, UnityEngine.Random.Range(int.MinValue, int.MaxValue));
            for (int i = 0; i < count; i++)
            {
                SpawnPiece(transform.position, _radius, _color, _kind, UnityEngine.Random.Range(int.MinValue, int.MaxValue));
            }
        }

        private static void SpawnPiece(Vector3 center, float radius, Color color, SkyfallKind kind, int roll)
        {
            if (DdSkyfallPiece.LiveCount >= SkyfallRules.MaxConcurrent) return;
            // 落点：域内随机水平点（半径打 9 折，避免长期贴着边界外缘）；roll 纯用于确定性打散
            float a = (roll & 0xFFFF) / 65535f * Mathf.PI * 2f;
            float rr = Mathf.Max(0.05f, radius * 0.9f * ((roll >> 16) & 0xFFFF) / 65535f);
            Vector3 basePos = center + new Vector3(Mathf.Cos(a) * rr, 0f, Mathf.Sin(a) * rr);
            float height = SkyfallRules.SpawnHeightFor(roll);
            DdSkyfallPiece.Spawn(basePos + Vector3.up * height, basePos.y, kind, color);
        }
    }

    /// <summary>
    /// 瞬时技「真实范围余留轮廓」（规格书 §5-G2-2）：
    /// 施放瞬间按 G1 <see cref="RangeGeometry"/> 快照画一次真实几何线框（扇/圆/线），
    /// 前 70% 恒亮、后 30% 线性淡出，到时自毁；并发帽 FIFO（最旧的先淘汰）。
    ///
    /// ⚠ 已停用：尘拍板去掉旧线框余留（改由立体范围特效/法阵即闪承担）。
    /// 类体保留供历史测试/兼容（不再有任何调用点：本地 SpawnPresentationVfx 与远端 PlayRemoteCastVisual 已删调用；
    /// 载荷 linger 字段仍保留作协议兼容与线宽载体）。
    ///
    /// 不画的东西：引导技（<see cref="SkillDelivery.ChannelHold"/>，归 G4 双层指示器）、
    /// 领域/陷阱（<see cref="SkillDelivery.PersistentZone"/>，已有常驻边界本体，叠环冗余且 follow_caster 会留鬼影）、
    /// 无投影形态（Self/None）、几何退化（IsValid=false ⇒ 一次告警 + 不画假形状）。
    /// </summary>
    public sealed class DdRangeLingerVfx : MonoBehaviour
    {
        // 线带网格（垂直十字）造型常量单源：AimFeedbackRules.LineCrossHalfSpan / LineYSquash
        // （G5 三份合一，禁在本类再存一份字面量——抬升量 = 贴地间隙 + 十字下半高，保证下缘不陷地）。

        private static readonly RangeVfxLingerWindow s_window = new RangeVfxLingerWindow();
        private static readonly Dictionary<int, DdRangeLingerVfx> s_live = new Dictionary<int, DdRangeLingerVfx>();
        private static bool s_warnedInvalid;

        private Material _mat;
        private Color _color;
        private float _duration;
        private float _t0;
        private int _handle;

        /// <summary>当前活跃余留轮廓数（长局探针/测试用；淘汰策略在 Core 并发窗口里）。</summary>
        public static int LiveCount { get { return s_live.Count; } }

        /// <summary>
        /// 施放瞬间挂接点（<see cref="SoulSkillFx.SpawnPresentationVfx"/> 内单 hunk）：
        /// 几何吃 G1 快照（origin/forward 都是**施放瞬间**的值，不跟随后续移动——瞬时技已经打完了）。
        /// </summary>
        /// <param name="ctx">施放上下文（只读 Plan/Origin/Forward/AimPoint/RadiusMultiplier/Selection）。</param>
        /// <param name="color">表现色（挂接点已解析的 row 色，不另取一份）。</param>
        /// <param name="impactPoint">结算落点（挂接点已算好的 impactPos：圆域 = 选择球心/落点）。</param>
        public static void SpawnFor(SkillExecutionContext ctx, Color color, Vector3 impactPoint)
        {
            if (ctx == null || ctx.Plan == null) return;
            float seconds = SkillGovernanceConfig.RangeLingerSeconds();
            if (!RangeVfxBudgetRules.ShouldSpawnLinger(ctx.Plan.Delivery.Kind, ctx.Plan.Delivery.IsChannel, seconds)) return;

            Vector3 origin = ctx.Origin;
            Vector3 forward = ctx.Forward;
            RangeGeometry geo = RangeGeometryRules.Build(
                ctx.Plan.Targeting,
                ctx.RadiusMultiplier,
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(forward.x, forward.y, forward.z));
            if (!geo.IsValid)
            {
                // 退化只告警一次（不刷屏、不画假形状——与瞄准预览同纪律）
                if (!s_warnedInvalid && DouluoPlugin.Log != null)
                {
                    s_warnedInvalid = true;
                    DouluoPlugin.Log.LogWarning("[RangeVfx] 范围几何退化，跳过余留轮廓：" + geo.InvalidReason);
                }
                return;
            }

            AimShapeSpec shape = geo.Shape;
            Vector3 casterAnchor = origin;
            float lift = RangeVfxBudgetRules.GroundGapMeters;
            switch (shape.Kind)
            {
                case AimShapeKind.Circle:
                {
                    // 圆域：半径 = 缩放后 radius（geo.Shape.Radius = radius×mul，禁再乘）；
                    // 圆心口径同结算/预览三态：point ⇒ 结算落点、target ⇒ 选中目标（拿不到回退落点）、self ⇒ 自身锚点。
                    Vector3 center = CircleCenter(shape.Anchor, casterAnchor, impactPoint, ctx.Selection);
                    Emit(AimShapeKind.Circle, ProcAssets.GetOrCreateUnitTorusMesh(),
                        center + Vector3.up * lift, Quaternion.identity,
                        Vector3.one * shape.Radius, color, seconds);
                    break;
                }
                case AimShapeKind.Cone:
                {
                    // 扇：径向长度 = 缩放后 range（geo.Shape.Range = range×mul）；无限距锥按预览同款
                    // ProjectionDepthOf 兜底（基线 range>0 不触发，工坊 range=0 才走钳），张角不乘 mul。
                    float depth = AimFeedbackRules.ProjectionDepthOf(shape, HorizontalDistance(casterAnchor, ctx.AimPoint));
                    Emit(AimShapeKind.Cone, ProcAssets.GetOrCreateConeSectorMesh(shape.AngleDeg),
                        casterAnchor + Vector3.up * lift, FacingRotation(forward),
                        new Vector3(depth, 1f, depth), color, seconds);
                    break;
                }
                case AimShapeKind.Line:
                {
                    // 线：长度/宽度分别吃缩放后 length/width（Shape 已是 length×mul、width×mul），朝向 = 施放瞬间 forward
                    Emit(AimShapeKind.Line, ProcAssets.GetOrCreateLineRibbonMesh(),
                        casterAnchor + Vector3.up * (lift
                            + AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * shape.Width),
                        FacingRotation(forward),
                        new Vector3(shape.Width, shape.Width * AimFeedbackRules.LineYSquash, shape.Length), color, seconds);
                    break;
                }
                default:
                    return;   // 无投影形态：不画（不静默画假形状）
            }
        }

        /// <summary>
        /// A02（联机视觉 Tier 1）：把本地施放上下文折算成「线上可传的余留形状」（发送侧唯一出口）。
        /// 判据/几何与 <see cref="SpawnFor"/> 同源（同一 ShouldSpawnLinger 谓词 + 同一 RangeGeometryRules.Build +
        /// 同一几何字段）；本方法不画任何东西。返回 false = 本地也不会画（引导/领域/秒数≤0/几何退化/无投影形态）。
        /// </summary>
        public static bool TryBuildRemoteShape(SkillExecutionContext ctx, Vector3 impactPoint,
            out AimShapeKind kind, out DdVec3 position, out float a, out float b, out float seconds)
        {
            kind = AimShapeKind.None;
            position = DdVec3.Zero;
            a = 0f;
            b = 0f;
            seconds = 0f;
            if (ctx == null || ctx.Plan == null) return false;
            float sec = SkillGovernanceConfig.RangeLingerSeconds();
            if (!RangeVfxBudgetRules.ShouldSpawnLinger(ctx.Plan.Delivery.Kind, ctx.Plan.Delivery.IsChannel, sec)) return false;
            if (!(sec > 0f)) return false;

            Vector3 origin = ctx.Origin;
            Vector3 forward = ctx.Forward;
            RangeGeometry geo = RangeGeometryRules.Build(
                ctx.Plan.Targeting,
                ctx.RadiusMultiplier,
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(forward.x, forward.y, forward.z));
            if (!geo.IsValid) return false;

            AimShapeSpec shape = geo.Shape;
            switch (shape.Kind)
            {
                case AimShapeKind.Circle:
                {
                    Vector3 center = CircleCenter(shape.Anchor, origin, impactPoint, ctx.Selection);
                    if (!(shape.Radius > 0f)) return false;
                    kind = AimShapeKind.Circle;
                    position = new DdVec3(center.x, center.y, center.z);
                    a = shape.Radius;
                    b = 0f;
                    seconds = sec;
                    return true;
                }
                case AimShapeKind.Cone:
                {
                    float depth = AimFeedbackRules.ProjectionDepthOf(shape, HorizontalDistance(origin, ctx.AimPoint));
                    if (!(depth > 0f) || !(shape.AngleDeg > 0f)) return false;
                    kind = AimShapeKind.Cone;
                    position = new DdVec3(origin.x, origin.y, origin.z);
                    a = depth;
                    b = shape.AngleDeg;
                    seconds = sec;
                    return true;
                }
                case AimShapeKind.Line:
                {
                    if (!(shape.Length > 0f) || !(shape.Width > 0f)) return false;
                    kind = AimShapeKind.Line;
                    position = new DdVec3(origin.x, origin.y, origin.z);
                    a = shape.Length;
                    b = shape.Width;
                    seconds = sec;
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// A02（联机视觉 Tier 1）：远端余留圈唯一入口（只吃线上传回的显式形态参数，不需要施放上下文）。
        /// 摆位/尺寸口径与 <see cref="SpawnFor"/> 同源（同一 Core 常量/同一网格/同一 Emit 并发帽与 TTL 自毁）。
        /// seconds ≤ 0 或形状/尺寸非法 ⇒ 不生成（绝不留下残留圈）。返回是否生成了余留圈。
        /// </summary>
        public static bool SpawnRemote(AimShapeKind kind, Vector3 position, float yawDeg, float a, float b,
            Color color, float seconds)
        {
            if (!(seconds > 0f) || float.IsNaN(seconds) || float.IsInfinity(seconds)) return false;
            if (!(a > 0f) || float.IsNaN(a) || float.IsInfinity(a)) return false;
            if (float.IsNaN(position.x) || float.IsInfinity(position.x)
                || float.IsNaN(position.y) || float.IsInfinity(position.y)
                || float.IsNaN(position.z) || float.IsInfinity(position.z)) return false;
            float lift = RangeVfxBudgetRules.GroundGapMeters;
            Vector3 fwd = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
            switch (kind)
            {
                case AimShapeKind.Circle:
                    Emit(AimShapeKind.Circle, ProcAssets.GetOrCreateUnitTorusMesh(),
                        position + Vector3.up * lift, Quaternion.identity,
                        Vector3.one * a, color, seconds);
                    return true;
                case AimShapeKind.Cone:
                    if (!(b > 0f) || float.IsNaN(b) || float.IsInfinity(b)) return false;
                    Emit(AimShapeKind.Cone, ProcAssets.GetOrCreateConeSectorMesh(b),
                        position + Vector3.up * lift, FacingRotation(fwd),
                        new Vector3(a, 1f, a), color, seconds);
                    return true;
                case AimShapeKind.Line:
                    if (!(b > 0f) || float.IsNaN(b) || float.IsInfinity(b)) return false;
                    Emit(AimShapeKind.Line, ProcAssets.GetOrCreateLineRibbonMesh(),
                        position + Vector3.up * (lift
                            + AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * b),
                        FacingRotation(fwd),
                        new Vector3(b, b * AimFeedbackRules.LineYSquash, a), color, seconds);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 生成一个余留轮廓并按并发帽淘汰最旧的（淘汰策略单源 = Core 并发窗口 FIFO）。
        /// 材质走 <see cref="ProcAssets.GetRangeWireMaterial"/>（UV 无关线框材质）：扇面/线带网格不写 UV，
        /// 用带贴图的兜底粒子材质会整体采到透明纹素而「看不见」（G2 端内回归根因，详见该函数注释）。
        /// </summary>
        private static void Emit(AimShapeKind kind, Mesh mesh, Vector3 position, Quaternion rotation, Vector3 scale, Color color, float seconds)
        {
            if (mesh == null) return;
            int cap = SkillGovernanceConfig.RangeLingerMaxConcurrent();
            int handle = s_window.Acquire(cap, out int evicted);
            if (evicted > 0 && s_live.TryGetValue(evicted, out DdRangeLingerVfx oldest))
            {
                s_live.Remove(evicted);
                if (oldest != null) Object.Destroy(oldest.gameObject);
            }

            var go = new GameObject("dd_range_linger");
            go.transform.position = position;
            go.transform.rotation = rotation;
            go.transform.localScale = scale;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Material mat = ProcAssets.GetRangeWireMaterial(color);
            if (mat != null) mr.sharedMaterial = mat;

            var c = go.AddComponent<DdRangeLingerVfx>();
            c._mat = mat;
            c._color = color;
            c._duration = seconds;
            c._t0 = Time.time;
            c._handle = handle;
            s_live[handle] = c;
            if (mat != null) ProcAssets.SetMaterialColor(mat, WithAlpha(color, RangeVfxBudgetRules.LingerAlphaAt(0f)));
            // 诊断留痕（每发一行，与 [Choreo]/[Glow] 同量级）：端内复验若仍看不见，先看这里的 pos/scale 是否合理
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[RangeVfx] linger kind=" + kind + " pos=" + position.ToString("F2")
                    + " scale=" + scale.ToString("F2") + " life=" + seconds.ToString("F1") + "s mesh="
                    + (mesh != null ? mesh.name : "null")
                    + " bounds=" + (mesh != null ? mesh.bounds.size.ToString("F2") : "n/a")
                    + " mat=" + (mat != null && mat.shader != null ? mat.shader.name : "null"));
            }
        }

        void Update()
        {
            float t = (Time.time - _t0) / Mathf.Max(0.01f, _duration);
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            if (_mat != null)
            {
                ProcAssets.SetMaterialColor(_mat, WithAlpha(_color, RangeVfxBudgetRules.LingerAlphaAt(t)));
            }
        }

        void OnDestroy()
        {
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
            if (_handle > 0)
            {
                s_window.Release(_handle);
                s_live.Remove(_handle);
                _handle = 0;
            }
        }

        // ---------- 摆位辅助（与预览层 PlaceArea 同口径；尺寸一律来自 geo.Shape，禁二次换算） ----------

        private static Vector3 CircleCenter(AimAnchorKind anchorKind, Vector3 casterAnchor, Vector3 impactPoint, SkillTargetSelection selection)
        {
            switch (anchorKind)
            {
                case AimAnchorKind.AimPoint:
                    return impactPoint;
                case AimAnchorKind.Target:
                    // 结算圆心 = 选中目标位置；拿不到（选中列表空/非球查询）回退结算落点，与预览同口径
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

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }
    }
}
