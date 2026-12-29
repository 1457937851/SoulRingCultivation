using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 范围技能「立体范围特效」（2.2m 元素幕）源码锁（xUnit 不引用 Unity 程序集，只读源码文本断言）：
    /// ① 零 catch + OnDestroy 只 Destroy 自己实例化的材质（共享缓存网格不销毁）
    /// ② 只本地玩家 + 只瞬时（排除引导/响应式）且挂点在 InstantRangeVfx.Spawn、不动地面法阵即闪
    /// ③ 三形状（线/圆/扇）立幕网格 + 尺寸逐字段吃 Shape（不重算不钳制）+ 高 2.2m
    /// ④ UV 映射：环纹角度 → 水平方向、半径带 0.60~1.00 → 高度（三形状共用 RangeVolumeRingUv）
    /// ⑤ 四元素动法分支（火/冰/雷/毒）+ 中性兜底通用微光幕
    /// ⑥ Update 零堆分配（只改 transform / 材质属性 / 预分配数组）
    /// ⑦ 无 ParticleSystem（小光点/电弧 = 预分配 quad 手推）
    /// ⑧ 材质走 SoulRingVisual.CreateTintedDiscMaterial + 自建网格静态缓存（除缓存首次不 new Mesh）
    /// ⑨ 拖尾 + 地面余焰 + 上下边缘羽化 + 总寿命自毁
    /// ⑩ 圆/扇禁整图 UV 偏移（SetTextureOffset 会把极坐标环带采样点移出半径带）——改绕本地 Y 轴旋转/摆动。
    /// </summary>
    public sealed class RangeVolumeVfxLockTests
    {
        private const string VfxFile = "RangeVolumeVfx.cs";
        private const string InstantFile = "InstantRangeVfx.cs";
        private const string TexLibFile = "ZoneCircleTextureLibrary.cs";

        [Fact]
        public void SourceLock01_NoCatch_AndOnDestroyReleasesOnlyOwnMaterials()
        {
            string src = ReadStripped("src", VfxFile);
            Assert.False(string.IsNullOrEmpty(src));
            Assert.DoesNotContain("catch", src);

            string onDestroy = SourceLockKit.ExtractMethodBody(src, "void OnDestroy()");
            foreach (string field in new[] { "_matCurtain", "_matTrail", "_matSpark", "_matEmber" })
            {
                Assert.Contains("Destroy(" + field + ")", onDestroy);
                Assert.Contains(field + " = null", onDestroy);
            }
            // 共享缓存网格不销毁
            Assert.DoesNotContain("Destroy(s_", onDestroy);
            Assert.DoesNotContain("s_circleMesh", onDestroy);
            Assert.DoesNotContain("s_lineMesh", onDestroy);
            Assert.DoesNotContain("s_coneMeshes", onDestroy);
        }

        [Fact]
        public void SourceLock02_LocalOnly_InstantOnly_HookedInInstantRangeVfxSpawn()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static RangeVolumeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter, AimShapeSpec shape,");
            Assert.Contains("ctx.Caster != Player.m_localPlayer", spawn);
            Assert.Contains("ctx.Plan.Delivery.Kind != SkillDelivery.Instant", spawn);
            Assert.Contains("ctx.Plan.Delivery.IsChannel", spawn);
            Assert.Contains("ctx.Plan.Delivery.IsReactive", spawn);
            // 不触及其他 delivery
            Assert.DoesNotContain("PersistentZone", spawn);
            Assert.DoesNotContain("ChannelHold", spawn);

            // 挂点：立即在 InstantRangeVfx.Spawn 内（与地面法阵即闪并存，不改地面即闪）
            string instant = ReadStripped("src", InstantFile);
            string instantSpawn = SourceLockKit.ExtractMethodBody(instant,
                "public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)");
            Assert.Contains("RangeVolumeVfx.Spawn(ctx, impactCenter, shape, origin, forward, elementColor, element);", instantSpawn);
            Assert.Contains("RangeGeometryRules.Build(", instantSpawn);
            // 既有的地面即闪三形状分派仍在（未被替换/删除）
            Assert.Contains("return SpawnCircleFlash(center, shape.Radius, elementColor, element);", instantSpawn);
            Assert.Contains("return SpawnLineFlash(origin, forward, shape.Length, shape.Width, elementColor);", instantSpawn);
            Assert.Contains("return SpawnConeFlash(origin, forward, shape.Range, shape.AngleDeg, elementColor);", instantSpawn);
        }

        [Fact]
        public void SourceLock03_ThreeShapes_ConsumeShapeFields_NoRecomputeNoClamp()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static RangeVolumeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter, AimShapeSpec shape,");
            // 本地入口只算圆心锚点并转共享核心 BuildVolume（远端 SpawnRemote 也走同一核心）
            Assert.Contains("CircleCenter(shape.Anchor, origin, impactCenter, ctx.Selection)", spawn);
            Assert.Contains("return BuildVolume(shape, anchorPos, forward, tint, element);", spawn);
            string build = SourceLockKit.ExtractMethodBody(src,
                "private static RangeVolumeVfx BuildVolume(AimShapeSpec shape, Vector3 anchorPos, Vector3 forward, Color tint, string element)");
            Assert.Contains("shape.Kind == AimShapeKind.Circle", build);
            Assert.Contains("shape.Radius", build);
            Assert.Contains("shape.Kind == AimShapeKind.Line", build);
            Assert.Contains("shape.Length", build);
            Assert.Contains("shape.Width", build);
            Assert.Contains("shape.Kind == AimShapeKind.Cone", build);
            Assert.Contains("shape.Range", build);
            Assert.Contains("shape.AngleDeg", build);
            Assert.Contains("ZoneCircleRules.RangeVolumeHeight", build);
            // 三形状分别取缓存网格
            Assert.Contains("GetOrCreateCircleMesh()", build);
            Assert.Contains("GetOrCreateLineMesh()", build);
            Assert.Contains("GetOrCreateConeMesh(angleDeg)", build);
            Assert.Contains("FacingRotation(forward)", build);

            // 不重算尺寸、不钳制形状尺寸
            Assert.DoesNotContain("RadiusMultiplier", src);
            Assert.DoesNotContain("Mathf.Clamp(shape.", src);
            Assert.DoesNotContain("Mathf.Clamp01(shape.", src);

            // 三形状的幕墙生成都读高度与尺寸（竖幕：y 由 RowHeight 铺 0..1，localScale 乘高度）
            string apply = SourceLockKit.ExtractMethodBody(src, "private void ApplyGeometry(float growT, float trailGrowT)");
            Assert.Contains("_lengthOrRadius * growT", apply);
            Assert.Contains("_width, _height, 1f", apply);
            Assert.Contains("new Vector3(r, _height, r)", apply);
            Assert.Contains("_lengthOrRadius * trailGrowT", apply);

            // 直线沿施法方向推进（localPosition.z = 长度 × 进度）；圆/扇半径从 0 涨开（localScale = r × 高度 × r）
            Assert.Contains("_curtainTr.localPosition = new Vector3(0f, 0f, _lengthOrRadius * growT);", apply);
        }

        [Fact]
        public void SourceLock04_UvMapping_AngleToHorizontal_RadiusBandToHeight()
        {
            string src = ReadStripped("src", VfxFile);
            // 三形状网格都用统一极坐标 UV 映射（角度→水平、高度 0..1→半径带）
            Assert.Equal(3, CountOf(src, "ZoneCircleRules.RangeVolumeRingUv("));

            string circle = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateCircleMesh()");
            Assert.Contains("RangeVolumeRingUv(angDeg, y, out u, out v)", circle);
            Assert.Contains("360f * j / seg", circle);
            Assert.Contains("new Color32(255, 255, 255, a)", circle);
            Assert.Contains("RowHeight(r, rows, feather)", circle);
            Assert.Contains("RowAlpha(r, rows)", circle);

            string line = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateLineMesh()");
            Assert.Contains("RangeVolumeLineArcDeg", line);
            Assert.Contains("-arc * 0.5f + arc * f", line);
            Assert.Contains("new Vector3(f - 0.5f, y, 0f)", line);
            Assert.Contains("RangeVolumeRingUv(-arc * 0.5f + arc * f, y, out u, out v)", line);

            string cone = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateConeMesh(float angleDeg)");
            Assert.Contains("-half + angleDeg * f", cone);
            Assert.Contains("RangeVolumeRingUv(angDeg, y, out u, out v)", cone);
            Assert.Contains("s_coneMeshes[angleDeg] = mesh;", cone);

            // 规则层：半径带常量 0.60~1.00 与极坐标公式
            string rules = ReadStripped("src", "Core/ZoneCircleRules.cs");
            Assert.Contains("public const float RangeVolumeUvRadiusMin = 0.60f;", rules);
            Assert.Contains("public const float RangeVolumeUvRadiusMax = 1.00f;", rules);
            string ringUv = SourceLockKit.ExtractMethodBody(rules,
                "public static void RangeVolumeRingUv(float angleDeg, float height01, out float u, out float v)");
            Assert.Contains("RangeVolumeUvRadiusMin + (RangeVolumeUvRadiusMax - RangeVolumeUvRadiusMin) * h", ringUv);
            Assert.Contains("* 0.5f", ringUv);
            Assert.Contains("0.5f + (float)Math.Cos(rad) * radius", ringUv);
            Assert.Contains("0.5f + (float)Math.Sin(rad) * radius", ringUv);
        }

        [Fact]
        public void SourceLock05_FourElementMotions_AndNeutralFallback()
        {
            string src = ReadStripped("src", VfxFile);
            string update = SourceLockKit.ExtractMethodBody(src, "void Update()");
            string spin = SourceLockKit.ExtractMethodBody(src, "private void UpdateCurtainSpin(float dt)");
            // 四元素动法分支都在 Update（亮度）/ UpdateCurtainSpin（旋转·摆动）里
            Assert.Contains("case Motion.Fire:", update);
            Assert.Contains("case Motion.Frost:", update);
            Assert.Contains("case Motion.Lightning:", update);
            Assert.Contains("case Motion.Poison:", update);
            Assert.Contains("UpdateCurtainSpin(dt);", update);
            Assert.Contains("_motion == Motion.Lightning", spin);   // 雷的跳角分支（其余四元素在 CircleSpinDegPerSec/ConeSwing）
            // 中性兜底：旋转角速度/摆动参数 helper 的默认回退 + 主幕初始亮度 1（中性稳态）
            string circleSpin = SourceLockKit.ExtractMethodBody(src, "private static float CircleSpinDegPerSec(Motion motion)");
            Assert.Contains("return ZoneCircleRules.RangeVolumeSpinNeutralDegPerSec;", circleSpin);
            string coneSwing = SourceLockKit.ExtractMethodBody(src, "private static void ConeSwing(Motion motion, out float ampDeg, out float hz)");
            Assert.Contains("ampDeg = ZoneCircleRules.RangeVolumeConeSwingNeutralDeg;", coneSwing);
            Assert.Contains("hz = ZoneCircleRules.RangeVolumeConeSwingNeutralHz;", coneSwing);
            // 火：拖尾角度错开 + 高频亮度抖动
            Assert.Contains("RangeVolumeTrailAngleOffsetDeg", spin);
            Assert.Contains("RangeVolumeFlickerFireMin", update);
            Assert.Contains("RangeVolumeFlickerFireMax", update);
            // 冰：慢转 + 低频呼吸
            Assert.Contains("RangeVolumeSpinFrostDegPerSec", src);
            Assert.Contains("RangeVolumeConeSwingFrostDeg", src);
            Assert.Contains("RangeVolumeFrostBreathHz", update);
            Assert.Contains("RangeVolumeFrostBreathDepth", update);
            // 雷：随机短促旋转/摆动跳变 + 强频闪
            Assert.Contains("RangeVolumeLightningJumpMinSeconds", spin);
            Assert.Contains("RangeVolumeLightningJumpMaxSeconds", spin);
            Assert.Contains("RangeVolumeFlickerLightningMin", update);
            Assert.Contains("RangeVolumeFlickerLightningMax", update);
            Assert.Contains("Random.Range(0f, 360f)", spin);
            Assert.Contains("RangeVolumeConeSwingLightningDeg", spin);
            // 圆幕：四元素各自旋转角速度（雷走随机跳角）+ 扇面：各元素摆动幅度/频率
            Assert.Contains("CircleSpinDegPerSec(_motion)", spin);
            Assert.Contains("ConeSwing(_motion, out ampDeg, out hz)", spin);
            Assert.Contains("RangeVolumeSpinFireDegPerSec", src);
            Assert.Contains("RangeVolumeSpinFrostDegPerSec", src);
            Assert.Contains("RangeVolumeSpinPoisonDegPerSec", src);
            Assert.Contains("RangeVolumeSpinNeutralDegPerSec", src);
            Assert.Contains("RangeVolumeConeSwingFireDeg", src);
            Assert.Contains("RangeVolumeConeSwingFireHz", src);
            Assert.Contains("RangeVolumeConeSwingFrostDeg", src);
            Assert.Contains("RangeVolumeConeSwingFrostHz", src);
            Assert.Contains("RangeVolumeConeSwingPoisonDeg", src);
            Assert.Contains("RangeVolumeConeSwingPoisonHz", src);
            Assert.Contains("RangeVolumeConeSwingNeutralDeg", src);
            Assert.Contains("RangeVolumeConeSwingNeutralHz", src);
            // 亮度只写材质颜色
            string applyTint = SourceLockKit.ExtractMethodBody(src, "private void ApplyTint(Material mat, float alphaScale, float brightness)");
            Assert.Contains("ProcAssets.SetMaterialColor(mat, c)", applyTint);
            Assert.Contains("c.r *= brightness;", applyTint);
            // 三形状网格 UV 用同一极坐标纯函数
            Assert.Equal(3, CountOf(src, "RangeVolumeRingUv("));

            // 元素动法映射与贴图键在 Core 规则层单源
            string rules = ReadStripped("src", "Core/ZoneCircleRules.cs");
            string motion = SourceLockKit.ExtractMethodBody(rules, "public static string RangeVolumeMotion(string element)");
            Assert.Contains("case \"fire\": return RangeVolumeMotionFire;", motion);
            Assert.Contains("case \"frost\": return RangeVolumeMotionFrost;", motion);
            Assert.Contains("case \"lightning\": return RangeVolumeMotionLightning;", motion);
            Assert.Contains("case \"poison\": return RangeVolumeMotionPoison;", motion);
            Assert.Contains("return RangeVolumeMotionNeutral;", motion);
            string texKey = SourceLockKit.ExtractMethodBody(rules, "public static string RangeVolumeTextureKey(string element, AimShapeKind shape)");
            Assert.Contains("ElementOverlayKey(element)", texKey);
            Assert.Contains("case AimShapeKind.Circle: return SkeletonZoneKey;", texKey);
            Assert.Contains("case AimShapeKind.Line: return SkeletonLineKey;", texKey);
            Assert.Contains("case AimShapeKind.Cone: return SkeletonConeKey;", texKey);
        }

        [Fact]
        public void SourceLock06_UpdateZeroHeapAlloc()
        {
            string src = ReadStripped("src", VfxFile);
            foreach (string sig in new[]
            {
                "void Update()",
                "private void UpdateCurtainSpin(float dt)",
                "private static float CircleSpinDegPerSec(Motion motion)",
                "private static void ConeSwing(Motion motion, out float ampDeg, out float hz)",
                "private void ApplyGeometry(float growT, float trailGrowT)",
                "private void ApplyTint(Material mat, float alphaScale, float brightness)",
                "private void UpdateSparks(float dt, float mainEnv)",
                "private void UpdateArc(float dt, float growT, float mainEnv, float brightness)",
                "private void PlaceArc(float growT)",
                "private void PlaceArcSegment(int index, Vector3 p0, Vector3 p1, Vector3 normal)",
                "private static void ComputeSparkVelocity(Motion motion, Vector3 pos, out Vector3 vel)",
            })
            {
                string body = SourceLockKit.ExtractMethodBody(src, sig);
                Assert.DoesNotContain("new Mesh", body);
                Assert.DoesNotContain("new Material", body);
                Assert.DoesNotContain("new Texture", body);
                Assert.DoesNotContain("new GameObject", body);
                Assert.DoesNotContain("new List", body);
                Assert.DoesNotContain("new Color32[", body);
                Assert.DoesNotContain("new float[", body);
                Assert.DoesNotContain("new Vector3[", body);
                Assert.DoesNotContain("new Transform[", body);
                Assert.DoesNotContain("AddComponent", body);
                Assert.DoesNotContain("Instantiate", body);
                Assert.DoesNotContain("GetComponent", body);
            }
            // Update 里用预分配数组就地更新位置/缩放，不重建资源
            string update = SourceLockKit.ExtractMethodBody(src, "void Update()");
            Assert.Contains("Time.deltaTime", update);
            Assert.Contains("ApplyGeometry(growT, trailGrowT);", update);
            Assert.Contains("UpdateSparks(dt, mainEnv);", update);
            Assert.Contains("UpdateArc(dt, growT, mainEnv, brightness);", update);
            Assert.Contains("Destroy(gameObject)", update);
        }

        [Fact]
        public void SourceLock07_NoParticleSystem_SparksAndArcUsePreallocatedQuads()
        {
            string src = ReadStripped("src", VfxFile);
            // 不用 Unity 粒子系统（源码无 AddComponent<ParticleSystem> / new ParticleSystem）
            Assert.DoesNotContain("ParticleSystem", src);
            Assert.DoesNotContain("ParticleSystemRenderer", src);
            // 小光点 = 共享粒子光点贴图 + 共享单位圆盘网格 + 预分配槽位
            string build = SourceLockKit.ExtractMethodBody(src,
                "private static RangeVolumeVfx BuildVolume(AimShapeSpec shape, Vector3 anchorPos, Vector3 forward, Color tint, string element)");
            Assert.Contains("ZoneCircleTextureLibrary.GetParticleDotTexture()", build);
            Assert.Contains("ZoneCircleRules.RangeVolumeSparkCountFor(element)", build);
            Assert.Contains("comp.InitSparks(go.transform, sparkCount);", build);
            Assert.Contains("comp.InitArc(go.transform);", build);

            string initSparks = SourceLockKit.ExtractMethodBody(src, "private void InitSparks(Transform parent, int count)");
            Assert.Contains("new Transform[count]", initSparks);
            Assert.Contains("new MeshRenderer[count]", initSparks);
            Assert.Contains("new Vector3[count]", initSparks);
            Assert.Contains("new float[count]", initSparks);
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", initSparks);
            Assert.Contains("_sparkTransforms[i] = tr;", initSparks);

            // 雷：锯齿电弧折线 = RangeVolumeArcSegments 段预分配细 quad + 随机折线高度
            string initArc = SourceLockKit.ExtractMethodBody(src, "private void InitArc(Transform parent)");
            Assert.Contains("ZoneCircleRules.RangeVolumeArcSegments", initArc);
            Assert.Contains("mr.enabled = false;", initArc);
            string placeArc = SourceLockKit.ExtractMethodBody(src, "private void PlaceArc(float growT)");
            Assert.Contains("PlaceArcSegment(", placeArc);
            string updateArc = SourceLockKit.ExtractMethodBody(src, "private void UpdateArc(float dt, float growT, float mainEnv, float brightness)");
            Assert.Contains("RangeVolumeLightningArcLifeSeconds", updateArc);
            string seg = SourceLockKit.ExtractMethodBody(src, "private void PlaceArcSegment(int index, Vector3 p0, Vector3 p1, Vector3 normal)");
            Assert.Contains("Quaternion.LookRotation(delta / len, normal)", seg);
            Assert.Contains("RangeVolumeArcThicknessMeters", seg);
            // 小光点按动法差别（火上升/外迸、冰冷飘、毒慢浮）
            string vel = SourceLockKit.ExtractMethodBody(src, "private static void ComputeSparkVelocity(Motion motion, Vector3 pos, out Vector3 vel)");
            Assert.Contains("motion == Motion.Frost", vel);
            Assert.Contains("motion == Motion.Poison", vel);
            Assert.Contains("outward", vel);
        }

        [Fact]
        public void SourceLock08_MaterialsViaSoulRingVisual_MeshesCachedByShape()
        {
            string src = ReadStripped("src", VfxFile);
            Assert.DoesNotContain("new Material", src);
            Assert.DoesNotContain("CreateBodyMaterial", src);
            Assert.DoesNotContain("CreateGlowMaterial", src);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", src);
            string build = SourceLockKit.ExtractMethodBody(src,
                "private static RangeVolumeVfx BuildVolume(AimShapeSpec shape, Vector3 anchorPos, Vector3 forward, Color tint, string element)");
            Assert.Contains("ZoneCircleTextureLibrary.GetTilingVfxTexture(texKey)", build);

            // 贴图库 Repeat 变体入口（UV 滚动不平铺会被 Clamp 拖边）
            string lib = ReadStripped("src", TexLibFile);
            string tiling = SourceLockKit.ExtractMethodBody(lib, "public static Texture2D GetTilingVfxTexture(string key)");
            Assert.Contains("s_tilingTextures.TryGetValue(key", tiling);
            Assert.Contains("TextureWrapMode.Repeat", tiling);

            // 自建网格静态缓存：只有 BuildCurtainMesh 一处 new Mesh()（除缓存首次不 new）
            Assert.Equal(1, CountOf(src, "new Mesh()"));
            Assert.Contains("private static Mesh s_circleMesh;", src);
            Assert.Contains("private static Mesh s_lineMesh;", src);
            Assert.Contains("private static readonly Dictionary<float, Mesh> s_coneMeshes", src);
            string circle = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateCircleMesh()");
            Assert.Contains("if (s_circleMesh != null) return s_circleMesh;", circle);
            Assert.Contains("s_circleMesh = BuildCurtainMesh(", circle);
            string line = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateLineMesh()");
            Assert.Contains("if (s_lineMesh != null) return s_lineMesh;", line);
            string cone = SourceLockKit.ExtractMethodBody(src, "private static Mesh GetOrCreateConeMesh(float angleDeg)");
            Assert.Contains("s_coneMeshes.TryGetValue(angleDeg, out cached)", cone);
            Assert.Contains("s_coneMeshes[angleDeg] = mesh;", cone);
            Assert.DoesNotContain("new Mesh", build);
        }

        [Fact]
        public void SourceLock09_TrailEmberFeather_AndTimelineConstants()
        {
            string src = ReadStripped("src", VfxFile);
            // 拖尾：第二层同网格低 alpha + 滞后进度
            string build = SourceLockKit.ExtractMethodBody(src,
                "private static RangeVolumeVfx BuildVolume(AimShapeSpec shape, Vector3 anchorPos, Vector3 forward, Color tint, string element)");
            Assert.Contains("comp._trailTr = CreateQuadLayer(go.transform, \"volume_trail\", curtainMesh, matTrail, out ignoredTrail);", build);
            Assert.Contains("ZoneCircleRules.RangeVolumeTrailAlpha", build);
            string update = SourceLockKit.ExtractMethodBody(src, "void Update()");
            Assert.Contains("ZoneCircleRules.RangeVolumeTrailLagSeconds", update);
            Assert.Contains("float trailGrowT =", update);

            // 地面余焰：主幕淡出起点起渐隐 → 到时自毁
            Assert.Contains("_emberRenderer", src);
            Assert.Contains("ZoneCircleRules.RangeVolumeEmberAlpha", update);
            Assert.Contains("ZoneCircleRules.RangeVolumeEmberSeconds", update);
            Assert.Contains("if (_elapsed >= _totalSeconds)", update);
            Assert.Equal(1, CountOf(src, "Destroy(gameObject)"));
            Assert.DoesNotContain("Destroy(gameObject,", src);
            Assert.DoesNotContain("Invoke(", src);
            Assert.DoesNotContain("Coroutine", src);

            // 上下边缘羽化：顶点色 alpha（底/顶行 0、内行 255）
            Assert.Contains("mesh.colors32 = cols;", src);
            string rowAlpha = SourceLockKit.ExtractMethodBody(src, "private static byte RowAlpha(int row, int rows)");
            Assert.Contains("if (row <= 0 || row >= rows - 1) return 0;", rowAlpha);
            Assert.Contains("return 255;", rowAlpha);
            Assert.Contains("ZoneCircleRules.RangeVolumeEdgeFeather01", src);
            Assert.Equal(3, CountOf(src, "new Color32(255, 255, 255, a)"));

            // 起手涨开/保持/淡出常量都在 Update 消费
            Assert.Contains("ZoneCircleRules.RangeVolumeGrowSeconds", update);
            Assert.Contains("ZoneCircleRules.RangeVolumeHoldSeconds", update);
            Assert.Contains("ZoneCircleRules.RangeVolumeFadeSeconds", update);
            Assert.Contains("ZoneCircleRules.RangeVolumeGrowStartAlpha", update);
            Assert.Contains("RangeVolumeTotalSeconds()", build);
        }

        [Fact]
        public void SourceLock10_RemoteEntryAndWiring_NoDuplicateLocalTrigger()
        {
            string src = ReadStripped("src", VfxFile);
            // 远端公共入口：与本地共用 BuildVolume（同款三形状/四元素动法/拖尾余焰），不带本地玩家闸门
            string remote = SourceLockKit.ExtractMethodBody(src,
                "public static RangeVolumeVfx SpawnRemote(Vector3 anchorPos, Vector3 forward, AimShapeSpec shape, Color tint, string element)");
            Assert.Contains("if (shape.Kind == AimShapeKind.None) return null;", remote);
            Assert.Contains("return BuildVolume(shape, anchorPos, forward, tint, element);", remote);
            Assert.DoesNotContain("Player.m_localPlayer", remote);

            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static RangeVolumeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter, AimShapeSpec shape,");
            Assert.Contains("ctx.Caster != Player.m_localPlayer", spawn);
            Assert.Contains("ctx.Plan.Delivery.Kind != SkillDelivery.Instant", spawn);

            // 接收侧：PlayRemoteCastVisual 在 preset 闪之后调 RangeVolumeVfx.SpawnRemote（仅 CastGeometry + 圆/线/锥）
            string coop = ReadStripped("src", "CoopSyncManager.cs");
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            Assert.Contains("if (range != null && range.HasCastGeometry)", play);
            Assert.Contains("RangeVolumeRemoteRules.TryBuildShape(range, spec.Targeting, out volumeShape)", play);
            Assert.Contains("RangeVolumeVfx.SpawnRemote(volumeAnchor, forward, volumeShape, color, range.Element ?? \"\");", play);
            int presetAt = play.IndexOf("SoulSkillFx.SpawnPresetVfx(caster, preset, color, spec.VfxScale,", StringComparison.Ordinal);
            int volumeAt = play.IndexOf("RangeVolumeVfx.SpawnRemote(", StringComparison.Ordinal);
            Assert.True(presetAt >= 0 && volumeAt > presetAt, "远端立体范围特效必须在既有 preset 闪之后触发");
            // 远端路径绝不调本地入口（本机施放只走 InstantRangeVfx 挂点 → 不重复触发）
            Assert.DoesNotContain("RangeVolumeVfx.Spawn(ctx", play);
            Assert.DoesNotContain("InstantRangeVfx.Spawn(", play);
            // 本机不重播守卫仍在（RPC 层 isLocalCaster 早退）
            string rpc = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_SkillCastVisualEx(");
            Assert.Contains("if (isLocalCaster) return;", rpc);
            // 本地挂点仍只调本地入口
            string instant = ReadStripped("src", InstantFile);
            Assert.Contains("RangeVolumeVfx.Spawn(ctx, impactCenter, shape, origin, forward, elementColor, element);", instant);
            Assert.DoesNotContain("RangeVolumeVfx.SpawnRemote(", instant);

            // 发送侧：载荷 Element 元素单源（ctx.Element 优先，空走 InferElementFromPlan，与本地同一链）
            string builder = ReadStripped("src", "RemoteCastPayloadBuilder.cs");
            Assert.Contains("string castElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);", builder);
            Assert.Contains("payload.Element = SkillCastRangeRules.NormalizeCastElement(castElement);", builder);
        }

        [Fact]
        public void SourceLock11_PolarUvShapes_NeverShiftWholeTexture_RotateInstead()
        {
            string src = ReadStripped("src", VfxFile);
            // 整图 UV 偏移（SetTextureOffset）会把极坐标环带采样点（贴图中心半径带 0.30~0.50）移出环带 ⇒ 圆/扇看不见；
            // 全文件禁止再出现主贴图偏移（含 _uvMain/_uvTrail 偏移状态）。
            Assert.DoesNotContain("SetTextureOffset", src);
            Assert.DoesNotContain("_MainTex", src);
            Assert.DoesNotContain("_uvMain", src);
            Assert.DoesNotContain("_uvTrail", src);
            // 已退场的无界滚动常量不得再被立体幕消费（禁止 -elapsed*speed 式累积偏移回来）
            Assert.DoesNotContain("RangeVolumeScrollFire", src);
            Assert.DoesNotContain("RangeVolumeScrollFireSecond", src);
            Assert.DoesNotContain("RangeVolumeScrollFrost", src);
            Assert.DoesNotContain("RangeVolumeScrollPoison", src);
            Assert.DoesNotContain("RangeVolumePoisonDrift", src);
            Assert.DoesNotContain("RangeVolumeScrollNeutral", src);

            // 圆/扇改绕本地 Y 轴旋转/摆动：只写 localRotation，三角形顶点 UV 与网格不动（环带采样点始终在带内）
            string spin = SourceLockKit.ExtractMethodBody(src, "private void UpdateCurtainSpin(float dt)");
            Assert.Contains("if (_shapeKind == AimShapeKind.Line) return;", spin);   // 直线不转（靠位置前移）
            Assert.Contains("bool circle = _shapeKind == AimShapeKind.Circle;", spin);
            Assert.Contains("_curtainTr.localRotation = Quaternion.Euler(0f, _spinMainDeg, 0f);", spin);
            Assert.Contains("_trailTr.localRotation = Quaternion.Euler(0f, _spinTrailDeg, 0f);", spin);
            Assert.DoesNotContain("localScale", spin);
            Assert.DoesNotContain("localPosition", spin);
            Assert.DoesNotContain("SetTexture", spin);
            // 有界性：圆 = elapsed × 恒定角速度（度/秒常量，非无量纲 UV 速度）；扇 = 有界 sin 摆动（幅度常量）
            Assert.Contains("_elapsed * CircleSpinDegPerSec(_motion)", spin);
            Assert.Contains("Mathf.Sin(_elapsed * hz * 2f * Mathf.PI) * ampDeg", spin);
            Assert.Contains("_spinMainDeg = swing;", spin);
            Assert.Contains("_spinTrailDeg = -swing;", spin);   // 扇面拖尾反相（相位错开）
            Assert.Contains("_spinTrailDeg = _spinMainDeg - ZoneCircleRules.RangeVolumeTrailAngleOffsetDeg;", spin);
            Assert.DoesNotContain("RangeVolumeRingUv", spin);   // 旋转不得改动顶点 UV 映射
            string circleSpin = SourceLockKit.ExtractMethodBody(src, "private static float CircleSpinDegPerSec(Motion motion)");
            Assert.Contains("case Motion.Fire: return ZoneCircleRules.RangeVolumeSpinFireDegPerSec;", circleSpin);
            Assert.Contains("case Motion.Frost: return ZoneCircleRules.RangeVolumeSpinFrostDegPerSec;", circleSpin);
            Assert.Contains("case Motion.Poison: return ZoneCircleRules.RangeVolumeSpinPoisonDegPerSec;", circleSpin);
            Assert.Contains("return ZoneCircleRules.RangeVolumeSpinNeutralDegPerSec;", circleSpin);
            string coneSwing = SourceLockKit.ExtractMethodBody(src, "private static void ConeSwing(Motion motion, out float ampDeg, out float hz)");
            Assert.Contains("ampDeg = ZoneCircleRules.RangeVolumeConeSwingFireDeg;", coneSwing);
            Assert.Contains("hz = ZoneCircleRules.RangeVolumeConeSwingFireHz;", coneSwing);
            Assert.Contains("ampDeg = ZoneCircleRules.RangeVolumeConeSwingFrostDeg;", coneSwing);
            Assert.Contains("ampDeg = ZoneCircleRules.RangeVolumeConeSwingPoisonDeg;", coneSwing);
            Assert.Contains("ampDeg = ZoneCircleRules.RangeVolumeConeSwingNeutralDeg;", coneSwing);
            Assert.Contains("hz = ZoneCircleRules.RangeVolumeConeSwingNeutralHz;", coneSwing);

            // 直线：位置前移保留不动（直线流动态靠 localPosition.z，非贴图偏移）
            string apply = SourceLockKit.ExtractMethodBody(src, "private void ApplyGeometry(float growT, float trailGrowT)");
            Assert.Contains("_curtainTr.localPosition = new Vector3(0f, 0f, _lengthOrRadius * growT);", apply);
            Assert.Contains("_trailTr.localPosition = new Vector3(0f, 0f, _lengthOrRadius * trailGrowT);", apply);

            // 规则层：旋转/摆动/角度错开常量钉在 ZoneCircleRules（数值有界，不随时间累积）
            string rules = ReadStripped("src", "Core/ZoneCircleRules.cs");
            Assert.Contains("public const float RangeVolumeSpinFireDegPerSec = 48f;", rules);
            Assert.Contains("public const float RangeVolumeSpinFrostDegPerSec = 26f;", rules);
            Assert.Contains("public const float RangeVolumeSpinPoisonDegPerSec = 20f;", rules);
            Assert.Contains("public const float RangeVolumeSpinNeutralDegPerSec = 16f;", rules);
            Assert.Contains("public const float RangeVolumeTrailAngleOffsetDeg = 14f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingFireDeg = 4.5f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingFireHz = 3.0f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingFrostDeg = 2.5f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingFrostHz = 0.9f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingPoisonDeg = 3.0f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingPoisonHz = 1.5f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingNeutralDeg = 2.0f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingNeutralHz = 0.8f;", rules);
            Assert.Contains("public const float RangeVolumeConeSwingLightningDeg = 5f;", rules);
            Assert.Contains("public const float RangeVolumeLineArcDeg = 120f;", rules);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string subDir, string fileName)
        {
            string path = Path.Combine(RepoRoot(), subDir, fileName);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                int found = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (found < 0) break;
                count++;
                idx = found + needle.Length;
            }
            return count;
        }
    }
}
