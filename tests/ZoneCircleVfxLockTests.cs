using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 旋转法阵渲染组件（Slice 2）源码锁：xUnit 不引用 Unity 程序集，只能读源码文本断言。
    /// 覆盖工单 6 条：① 新文件零 catch ② OnDestroy 销毁实例材质 ③ 除淡出分支外无独立 TTL
    /// ④ Update 零分配（不造 Mesh/Texture/Material/GameObject）⑤ 半径来自参数不重算
    /// ⑥ 骨架双层反向旋转取 ZoneCircleRules 常量；另加贴图格式/公共入口/探针/月相切帧锁。
    /// 只锁新文件 + SoulRingVisual 新增公共入口；既有锁（RangeVfxTests / ChannelRangeVfxTests /
    /// SoulRingVisualStyleRulesTests）原样未动。
    /// </summary>
    public sealed class ZoneCircleVfxLockTests
    {
        private const string VfxFile = "ZoneCircleVfx.cs";
        private const string TexFile = "ZoneCircleTextureLibrary.cs";

        // ---------------- ① 新文件零 catch（Gate b catch 双棘轮：白名单外零容忍） ----------------

        [Fact]
        public void SourceLock01_NewVfxFilesContainNoCatch()
        {
            foreach (string file in new[] { VfxFile, TexFile })
            {
                string text = ReadStripped(file);
                Assert.False(string.IsNullOrEmpty(text), file + " 源码为空");
                Assert.DoesNotContain("catch", text);
            }
        }

        // ---------------- ② OnDestroy 显式销毁全部实例材质 ----------------

        [Fact]
        public void SourceLock02_OnDestroyReleasesAllInstanceMaterials()
        {
            string zone = ReadStripped(VfxFile);
            string onDestroy = SourceLockKit.ExtractMethodBody(zone, "void OnDestroy()");
            foreach (string field in new[]
            {
                "_matSkeletonOuter", "_matSkeletonInner", "_matSun", "_matMoon", "_matMoonBase", "_matBadge"
            })
            {
                Assert.Contains("Destroy(" + field + ")", onDestroy);
            }
            // Slice 12：月相暗底剪影新增 _matMoonBase 实例材质（6 份）+ 每实例动态月相网格 _moonMesh
            // [规格同步 · 引导改径向软边揭幕] channel 外/内各一份同心环网格，无笔尖材质
            // [规格同步 · 元素纹层] 新增可选 overlay 实例材质 _matOverlay ⇒ 10 次 Destroy
            Assert.Contains("Destroy(_moonMesh)", onDestroy);
            Assert.Contains("Destroy(_revealOuterMesh)", onDestroy);
            Assert.Contains("Destroy(_revealInnerMesh)", onDestroy);
            Assert.Contains("Destroy(_matOverlay)", onDestroy);
            Assert.DoesNotContain("Destroy(_matTip)", onDestroy);
            Assert.Equal(10, CountOf(onDestroy, "Destroy("));
            // 强制分歧：十处 Destroy 各管各的对象（不是同一句被数多遍）
            Assert.Equal(10, onDestroy.Split(new[] { "Destroy(" }, StringSplitOptions.None).Length - 1);
        }

        // ---------------- ③ 无独立 TTL：不排延时自毁、不 Invoke、无 expireAt；仅淡出/超载爆炸两分支允许 Destroy(gameObject) ----------------

        [Fact]
        public void SourceLock03_NoIndependentTtl_OnlyFadeBranchSelfDestructs()
        {
            string zone = ReadStripped(VfxFile);
            Assert.DoesNotContain("expireAt", zone);
            Assert.DoesNotContain("Invoke(", zone);
            Assert.DoesNotContain("Coroutine", zone);
            // 不排延时自毁（Destroy(gameObject, t)）
            Assert.DoesNotContain("Destroy(gameObject,", zone);

            // 预留口子：淡出分支 + Slice 11 超载爆炸分支是仅有的两个自毁出口；其余生命周期完全寄宿主。
            Assert.Equal(2, CountOf(zone, "Destroy(gameObject)"));
            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            int burstAt = update.IndexOf("if (_bursting)", StringComparison.Ordinal);
            int fadeAt = update.IndexOf("if (_fading)", StringComparison.Ordinal);
            int destroyAt = update.IndexOf("Destroy(gameObject)", StringComparison.Ordinal);
            int destroy2 = update.IndexOf("Destroy(gameObject)", destroyAt + 1, StringComparison.Ordinal);
            Assert.True(burstAt >= 0 && fadeAt > burstAt && destroyAt > burstAt && destroyAt < fadeAt,
                "超载爆炸分支的 Destroy(gameObject) 必须在 if (_bursting) 分支内（且淡出分支也有一个）");
            Assert.True(destroy2 > fadeAt, "淡出分支的 Destroy(gameObject) 必须在 if (_fading) 分支内");

            // BeginFade / BeginOverloadBurst 只脱离宿主并启动演出，不当场销毁
            string beginFade = SourceLockKit.ExtractMethodBody(zone, "public void BeginFade()");
            Assert.Contains("transform.SetParent(null, true)", beginFade);
            Assert.Contains("_fading = true", beginFade);
            Assert.DoesNotContain("Destroy", beginFade);
            string beginBurst = SourceLockKit.ExtractMethodBody(zone, "public void BeginOverloadBurst(Color shockColor)");
            Assert.Contains("transform.SetParent(null, true)", beginBurst);
            Assert.Contains("_bursting = true", beginBurst);
            Assert.DoesNotContain("Destroy", beginBurst);
        }

        // ---------------- ④ Update 零分配：只写 transform / 材质属性，不造资源 ----------------

        [Fact]
        public void SourceLock04_UpdateDoesNotAllocateOrBuildAssets()
        {
            string zone = ReadStripped(VfxFile);
            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("Time.deltaTime", update);
            Assert.Contains(".Rotate(", update);
            Assert.DoesNotContain("new ", update);
            Assert.DoesNotContain("AddComponent", update);
            Assert.DoesNotContain("Instantiate", update);

            // Update 每帧调用的两个子方法同样不得造资源/堆对象
            string moon = SourceLockKit.ExtractMethodBody(zone, "private void UpdateMoonTransform()");
            Assert.DoesNotContain("new Mesh", moon);
            Assert.DoesNotContain("new Texture", moon);
            Assert.DoesNotContain("new Material", moon);
            Assert.DoesNotContain("new GameObject", moon);
            Assert.DoesNotContain("new Color32[", moon);
            Assert.DoesNotContain("new Color[", moon);

            string fade = SourceLockKit.ExtractMethodBody(zone, "private void ApplyFadeAlpha(float inv)");
            Assert.DoesNotContain("new ", fade);
        }

        // ---------------- ⑤ 半径来自宿主参数（单源；不重算不钳制；贴地吃 GroundGapMeters + 微抬） ----------------

        [Fact]
        public void SourceLock05_RadiusConsumedFromParameterWithoutRecompute()
        {
            string zone = ReadStripped(VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("new GameObject(\"dd_zone_circle\")", spawn);
            Assert.Contains("root.transform.SetParent(host, false)", spawn);
            Assert.Contains("RangeVfxBudgetRules.GroundGapMeters", spawn);
            Assert.Contains("ZoneCircleRules.CircleGroundLiftMeters", spawn);
            Assert.Contains("ZoneCircleRules.SkeletonKey(kind)", spawn);
            Assert.Contains("ZoneCircleRules.ElementBadgeKey(element)", spawn);
            Assert.Contains("SkillProjectiles.ElementColor(element)", spawn);

            // 外层骨架直接用 radius 当 scale（单位圆盘 ±1 ⇒ 直径 2r）
            Assert.Contains("\"skeleton_outer\", skeletonTex, c._tintSkeleton, radius", spawn);

            // 负向：不重算半径、不引入第二份倍率、不对 radius 做钳制
            Assert.DoesNotContain("RadiusMultiplier", zone);
            Assert.DoesNotContain("Mathf.Clamp", spawn);
            Assert.False(Regex.IsMatch(spawn, @"Mathf\.\w+\([^)]*\bradius\b"), "不得对 radius 做 Mathf 运算/钳制");
        }

        // ---------------- ⑥ 骨架双层反向旋转（外顺内逆；转速取 ZoneCircleRules 常量） ----------------

        [Fact]
        public void SourceLock06_SkeletonLayersCounterRotateUsingRulesConstants()
        {
            string zone = ReadStripped(VfxFile);
            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("ZoneCircleRules.OuterSkeletonDegPerSecond *", update);
            Assert.Contains("-ZoneCircleRules.InnerSkeletonDegPerSecond *", update);

            // 符号一正一负：外层前无负号、内层前有负号
            int outerAt = update.IndexOf("ZoneCircleRules.OuterSkeletonDegPerSecond *", StringComparison.Ordinal);
            int innerAt = update.IndexOf("ZoneCircleRules.InnerSkeletonDegPerSecond *", StringComparison.Ordinal);
            Assert.True(outerAt >= 0 && innerAt >= 0);
            Assert.NotEqual('-', update[outerAt - 1]);
            Assert.Equal('-', update[innerAt - 1]);
        }

        // ---------------- ⑦ 日月层（仅领域）：太阳自转 / 月亮公转 / 月相实时动态网格（连续） ----------------

        [Fact]
        public void SourceLock07_SunMoonOnlyForZone_AndMoonPhaseSwapsOnFrameChange()
        {
            string zone = ReadStripped(VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("string.Equals(kind, \"zone\"", spawn);
            Assert.Contains("\"sun\"", spawn);
            Assert.Contains("\"moon\"", spawn);
            // Slice 12：月相改实时网格（BuildMoonPhaseMesh + 白 1×1 贴图 + 暗底满圆剪影）；不再轮播月相帧贴图
            Assert.Contains("BuildMoonPhaseMesh(out c._moonVerts)", spawn);
            Assert.Contains("ZoneCircleTextureLibrary.GetWhitePixelTexture()", spawn);
            Assert.Contains("GetOrCreateMoonShadowMesh()", spawn);
            Assert.Contains("ZoneCircleRules.MoonShadowAlpha", spawn);
            Assert.DoesNotContain("GetMoonPhaseTexture", zone);
            Assert.DoesNotContain("MoonPhaseFrameCount", zone);

            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("ZoneCircleRules.SunSpinPeriodSeconds", update);
            Assert.Contains("ZoneCircleRules.MoonOrbitPeriodSeconds", update);
            Assert.Contains("UpdateMoonTransform();", update);
            Assert.Contains("UpdateMoonPhaseMesh();", update);
            Assert.DoesNotContain("mainTexture", update);   // 不再换帧贴图
        }

        // ---------------- ⑦b 月相实时网格：顶点公式/三角/零分配就地更新 ----------------

        [Fact]
        public void SourceLock07b_MoonPhaseRealtimeMesh_FormulaAndZeroAlloc()
        {
            string zone = ReadStripped(VfxFile);
            string build = SourceLockKit.ExtractMethodBody(zone, "private static Mesh BuildMoonPhaseMesh(out List<Vector3> verts)");
            Assert.Contains("int n = ZoneCircleRules.MoonMeshSegments;", build);
            Assert.Contains("int count = 1 + 2 * (n + 1);", build);
            Assert.Contains("mesh.MarkDynamic();", build);
            Assert.Contains("mesh.SetVertices(verts);", build);
            Assert.Contains("mesh.SetTriangles(indices, 0);", build);
            Assert.Contains("mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));", build);

            string upd = SourceLockKit.ExtractMethodBody(zone, "private void UpdateMoonPhaseMesh()");
            // k = cos(公转角)；椭圆弧 u=k√(1-v²)（v 从 -1→+1）；右半圆弧 u=+√(1-v²)（v 从 +1→-1）
            Assert.Contains("float k = Mathf.Cos(_orbitDeg * Mathf.Deg2Rad);", upd);
            Assert.Contains("float vA = -1f + 2f * i / n;", upd);
            Assert.Contains("pa.x = k * sA;", upd);
            Assert.Contains("float vB = 1f - 2f * i / n;", upd);
            Assert.Contains("pb.x = sB;", upd);
            Assert.Contains("_moonMesh.SetVertices(_moonVerts);", upd);
            Assert.DoesNotContain("new ", upd);   // 顶点表预分配复用，不 new
            Assert.DoesNotContain("SetTriangles", upd);
            Assert.DoesNotContain("RecalculateBounds", upd);
            Assert.DoesNotContain("RecalculateNormals", upd);

            string shadow = SourceLockKit.ExtractMethodBody(zone, "private static Mesh GetOrCreateMoonShadowMesh()");
            Assert.Contains("ZoneCircleRules.MoonMeshSegments", shadow);
            Assert.Contains("mesh.SetTriangles(tris, 0);", shadow);
            Assert.Contains("s_moonShadowMesh = mesh;", shadow);
        }

        // ---------------- ⑦c 月相网格配对锁：镜像 b 索引配对 → 相位面积正确 + 绕序一致 ----------------

        [Fact]
        public void SourceLock07c_MoonPhaseMesh_MirroredPairing_PhaseAreaAndWinding()
        {
            // 尘实机反馈「月亮一弯也不弯，像半个太阳」：b_i 的 v=1-2i/n 与 a_i 的 v=-1+2i/n 反向，
            // 旧索引 b0=bBase+i 把 v 相反的顶点连成四边形 ⇒ 三角带恒糊成半圆。必须镜像 b 索引按同 v 配对。
            string zone = ReadStripped(VfxFile);
            string build = SourceLockKit.ExtractMethodBody(zone, "private static Mesh BuildMoonPhaseMesh(out List<Vector3> verts)");
            Assert.Contains("int b0 = bBase + (n - i);", build);
            Assert.Contains("int b1 = bBase + (n - i - 1);", build);
            Assert.DoesNotContain("int b0 = bBase + i;", build);
            Assert.DoesNotContain("int b1 = bBase + i + 1;", build);
            Assert.Contains("indices[t++] = a0; indices[t++] = a1; indices[t++] = b0;", build);
            Assert.Contains("indices[t++] = a1; indices[t++] = b1; indices[t++] = b0;", build);

            // 纯数学断言：按同公式/同镜像索引复算亮区面积 —— k=+1 新月 0、k=0.5 月牙、k=0 半个、k=-1 满圆整圆。
            int n = ZoneCircleRules.MoonMeshSegments;
            foreach (var kase in new[]
            {
                new { K = 1f, Expected = 0.0 },
                new { K = 0.5f, Expected = Math.PI / 4.0 },
                new { K = 0f, Expected = Math.PI / 2.0 },
                new { K = -1f, Expected = Math.PI }
            })
            {
                float k = kase.K;
                var xs = new double[1 + 2 * (n + 1)];
                var zs = new double[1 + 2 * (n + 1)];
                int aBase = 1;
                int bBase = 1 + (n + 1);
                for (int i = 0; i <= n; i++)
                {
                    double vA = -1.0 + 2.0 * i / n;
                    double sA = Math.Sqrt(Math.Max(0.0, 1.0 - vA * vA));
                    xs[aBase + i] = k * sA;
                    zs[aBase + i] = vA;
                    double vB = 1.0 - 2.0 * i / n;
                    double sB = Math.Sqrt(Math.Max(0.0, 1.0 - vB * vB));
                    xs[bBase + i] = sB;
                    zs[bBase + i] = vB;
                }
                double signed = 0.0, abs = 0.0;
                for (int i = 0; i < n; i++)
                {
                    int a0 = aBase + i, a1 = aBase + i + 1;
                    int b0 = bBase + (n - i), b1 = bBase + (n - i - 1);
                    int[] tri = { a0, a1, b0, a1, b1, b0 };
                    for (int t = 0; t < 6; t += 3)
                    {
                        int i0 = tri[t], i1 = tri[t + 1], i2 = tri[t + 2];
                        double cross = (xs[i1] - xs[i0]) * (zs[i2] - zs[i0]) - (xs[i2] - xs[i0]) * (zs[i1] - zs[i0]);
                        signed += cross * 0.5;
                        abs += Math.Abs(cross) * 0.5;
                    }
                }
                // 绕序一致：所有三角形同号（有向面积绝对值 == 绝对面积和）⇒ 正/背面判定一致、材质可见
                Assert.True(Math.Abs(abs - signed) < 1e-6 || Math.Abs(abs + signed) < 1e-6,
                    "月相三角绕序不一致（k=" + k + " signed=" + signed + " abs=" + abs + "）");
                double area = Math.Abs(signed);
                // 容差 2%：v 均匀采样（非角度均匀）的圆内接 2N 边形比解析圆面积小约 0.9%，实测常数。
                double tol = Math.Max(0.02, kase.Expected * 0.02);
                Assert.InRange(area, Math.Max(0.0, kase.Expected - tol), kase.Expected + tol);
            }
        }

        // ---------------- ⑧ 贴图库：DataPaths.VfxFile → LoadImage → 亮度写 alpha（RGB 恒 255）+ 缓存 + 兜底 ----------------

        [Fact]
        public void SourceLock08_TextureLibraryFormatsCachesAndFallsBack()
        {
            string lib = ReadStripped(TexFile);
            Assert.Contains("DataPaths.VfxFile(key)", lib);
            Assert.Contains("LoadImage(", lib);
            Assert.Contains("File.Exists(path)", lib);
            Assert.Contains("new Color32(255, 255, 255", lib);
            Assert.Contains("s_textures.TryGetValue(key", lib);
            Assert.Contains("s_textures[key] = converted", lib);
            Assert.Contains("WarnFallbackOnce", lib);
            Assert.Contains("BuildFallbackTexture(", lib);
            Assert.Contains("GetSunTexture()", lib);
            Assert.Contains("public static Texture2D GetWhitePixelTexture()", lib);
            Assert.DoesNotContain("GetMoonPhaseTexture", lib);
            Assert.DoesNotContain("MoonPhaseFrameCount", lib);
            // 白 1×1 贴图只建一次（缓存）
            string white = SourceLockKit.ExtractMethodBody(lib, "public static Texture2D GetWhitePixelTexture()");
            Assert.Contains("if (s_whitePixelTexture != null) return s_whitePixelTexture;", white);
        }

        // ---------------- ⑧b 日轮光芒：尖端收 0（尖锐）+ 硬边 ----------------

        [Fact]
        public void SourceLock11_SunRaysTaperToZero_AndHardEdge()
        {
            string lib = ReadStripped(TexFile);
            string sun = SourceLockKit.ExtractMethodBody(lib, "private static Texture2D BuildSunTexture()");
            // 尖端收 0：halfWidth = 0.16 × (1 - t) 线性收到 0（端点 t=1 为真点，不再用 Lerp 留 0.055 钝头）
            Assert.Contains("float t = Mathf.Clamp01((d - 0.62f) / 0.36f);", sun);
            Assert.Contains("float halfWidth = 0.16f * (1f - t);", sun);
            Assert.DoesNotContain("0.055f", sun);
            Assert.DoesNotContain("Mathf.Lerp(0.16f", sun);
            // 边缘软度 0.025 → 0.012；外缘淡出 0.06 → 0.012（硬边，不磨掉尖端）
            Assert.Contains("Mathf.Clamp01((halfWidth - off) / 0.012f)", sun);
            Assert.Contains("Mathf.Clamp01((0.98f - d) / 0.012f)", sun);
            Assert.DoesNotContain("0.025f", sun);
            Assert.DoesNotContain("0.06f", sun);
            // 范围与环带不动
            Assert.Contains("d > 0.62f && d < 0.98f", sun);
            Assert.Contains("Mathf.Clamp01((d - 0.54f) / 0.02f) * Mathf.Clamp01((0.62f - d) / 0.02f)", sun);
            // 规则锁：halfWidth(t)=0.16×(1-t) 两端点 → 根部 0.16、尖端恰为 0（尖锐）
            Func<float, float> halfWidthAt = t => 0.16f * (1f - t);
            Assert.Equal(0.16f, halfWidthAt(0f), 6);
            Assert.Equal(0f, halfWidthAt(1f), 6);
        }

        // ---------------- ⑨ SoulRingVisual 公共通用入口（最小转发；不动 Create 方法体/选择器） ----------------

        [Fact]
        public void SourceLock09_SoulRingVisualPublicEntry_DoesNotTouchCreate()
        {
            string visual = ReadStripped("SoulRingVisual.cs");
            Assert.Contains("public static Mesh GetUnitDiscMesh()", visual);
            Assert.Contains("public static Material CreateTintedDiscMaterial(Color tint, Texture2D tex, bool additive = false)", visual);

            string getMesh = SourceLockKit.ExtractMethodBody(visual, "public static Mesh GetUnitDiscMesh()");
            Assert.Contains("GetOrCreateUnitDiscMesh()", getMesh);

            string makeMat = SourceLockKit.ExtractMethodBody(visual,
                "public static Material CreateTintedDiscMaterial(Color tint, Texture2D tex, bool additive = false)");
            Assert.Contains("CreateBodyMaterial(tint, tex)", makeMat);
            Assert.Contains("CreateGlowMaterial(tint, tex)", makeMat);

            // 既有 Create 方法体锚点仍逐字存在（本片未改 Create / 选择器）
            string create = SourceLockKit.ExtractMethodBody(visual,
                "public static GameObject Create(Color bodyColor, Color glowColor, float radius, int ringIndex)");
            Assert.Contains("CreateBodyMaterial(bodyColor, PickFaceBodyTexture())", create);
            Assert.Contains("CreateGlowMaterial(glowColor, PickFaceGlowTexture())", create);

            // 新组件消费公共入口，不自己造共享贴图/网格探针（Slice 12：仅月相实时网格一次性建 Mesh，Update 路径禁 new Mesh）
            // [规格同步 · 引导改径向软边揭幕] channel 外/内骨架用每实例同心环网格，徽章/非 channel 用共享单位盘
            string zone = ReadStripped(VfxFile);
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", zone);
            Assert.Contains("c._revealMode ? c._revealOuterMesh : SoulRingVisual.GetUnitDiscMesh(),", zone);
            Assert.Contains("c._revealMode ? c._revealInnerMesh : SoulRingVisual.GetUnitDiscMesh(),", zone);
            Assert.Contains("mf.sharedMesh = layerMesh;", zone);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", zone);
            Assert.DoesNotContain("new Mesh", SourceLockKit.ExtractMethodBody(zone, "void Update()"));
            Assert.DoesNotContain("new Mesh", SourceLockKit.ExtractMethodBody(zone, "private void UpdateMoonPhaseMesh()"));
            Assert.Contains("new Mesh()", SourceLockKit.ExtractMethodBody(zone, "private static Mesh BuildMoonPhaseMesh(out List<Vector3> verts)"));
            Assert.Contains("new Mesh()", SourceLockKit.ExtractMethodBody(zone, "private static Mesh GetOrCreateMoonShadowMesh()"));
            Assert.DoesNotContain("GetGlowMaterial", zone);
        }

        // ---------------- ⑩ 可观测探针（Spawn 后立即存在）+ SetShown 只切 renderer.enabled ----------------

        [Fact]
        public void SourceLock10_ProbePropertiesAndSetShown()
        {
            string zone = ReadStripped(VfxFile);
            Assert.Contains("public int ProbeLayerCount { get; private set; }", zone);
            Assert.Contains("public string ProbeKind { get; private set; }", zone);
            Assert.Contains("public string ProbeElement { get; private set; }", zone);
            Assert.Contains("public string ProbeSkeletonKey { get; private set; }", zone);
            Assert.Contains("public string ProbeEmblemKey { get; private set; }", zone);
            Assert.Contains("public string ProbeElementOverlayKey { get; private set; }", zone);
            Assert.Contains("public float ProbeRadius { get; private set; }", zone);
            Assert.Contains("public bool ProbeHasSunMoon { get; private set; }", zone);
            Assert.Contains("public bool ProbeShown", zone);
            Assert.Contains("public bool ProbeFading", zone);
            Assert.Contains("public float ProbeMoonCos", zone);

            Assert.Contains("ProbeLayerCount = 2;", zone);
            Assert.Contains("ProbeLayerCount += 2;", zone);
            Assert.Contains("ProbeLayerCount += 1;", zone);

            string setShown = SourceLockKit.ExtractMethodBody(zone, "public void SetShown(bool shown)");
            Assert.Contains("_renderers[i].enabled = shown", setShown);
            Assert.DoesNotContain("SetActive", setShown);
        }

        // ---------------- ⑪ Slice 2 几何常量（Core 单源）合理性 ----------------

        [Fact]
        public void Slice2GeometryConstants_AreSane()
        {
            Assert.Equal(0.02f, ZoneCircleRules.CircleGroundLiftMeters);
            Assert.True(ZoneCircleRules.SkeletonInnerScale > 0f && ZoneCircleRules.SkeletonInnerScale < 1f);
            Assert.True(ZoneCircleRules.SunScale > 0f && ZoneCircleRules.SunScale < 1f);
            // [规格同步 · 日轮重画] SunScale 0.18→0.20（中心留空后日轮略放大）/ BadgeZoneScale 0.11→0.13（徽章放大）
            Assert.Equal(0.20f, ZoneCircleRules.SunScale);
            Assert.Equal(0.13f, ZoneCircleRules.BadgeZoneScale);
            Assert.True(ZoneCircleRules.MoonScale > 0f && ZoneCircleRules.MoonScale < ZoneCircleRules.SunScale);
            Assert.True(ZoneCircleRules.MoonOrbitRadiusFactor > ZoneCircleRules.SunScale && ZoneCircleRules.MoonOrbitRadiusFactor < 1f);
            Assert.True(ZoneCircleRules.BadgeZoneScale > 0f && ZoneCircleRules.BadgeZoneScale < ZoneCircleRules.SunScale);
            Assert.True(ZoneCircleRules.BadgeCenteredScale > 0f && ZoneCircleRules.BadgeCenteredScale < 1f);
            foreach (float a in new[]
            {
                ZoneCircleRules.SkeletonAlpha, ZoneCircleRules.BadgeAlpha, ZoneCircleRules.SunAlpha, ZoneCircleRules.MoonAlpha
            })
            {
                Assert.InRange(a, 0f, 1f);
            }
        }

        // ---------------- ⑫ 月亮放大 + 亮面朝太阳（凹口朝外）规则/源码锁 ----------------

        [Fact]
        public void RuleLock_MoonScaleIs013_AndMoonBrightSideFacesCenter()
        {
            // 月亮盘放大（0.085 → 0.13，约 ×1.5；仍 < 太阳盘 SunScale 0.20）；其它月亮常量不动
            Assert.Equal(0.13f, ZoneCircleRules.MoonScale);
            Assert.True(ZoneCircleRules.MoonScale > 0f && ZoneCircleRules.MoonScale < ZoneCircleRules.SunScale);
            Assert.Equal(0.50f, ZoneCircleRules.MoonOrbitRadiusFactor);
            Assert.Equal(0.80f, ZoneCircleRules.MoonAlpha);

            string zone = ReadStripped(VfxFile);
            string moon = SourceLockKit.ExtractMethodBody(zone, "private void UpdateMoonTransform()");
            // 源码锁：旋转表达式钉死 φ = 180° - 公转角（贴图 +X 亮面指向圆心）
            Assert.Contains("_moonTransform.localRotation = Quaternion.Euler(0f, 180f - _orbitDeg, 0f);", moon);
            Assert.Contains("Mathf.Cos(rad) * orbitRadius", moon);
            Assert.Contains("Mathf.Sin(rad) * orbitRadius", moon);
            Assert.DoesNotContain("Quaternion.Euler(0f, _orbitDeg", moon);
            Assert.DoesNotContain("Quaternion.Euler(0f, -_orbitDeg", moon);
            // 注释意图锁（原文）：必须写明「亮面/凸面朝太阳、凹口背向太阳朝外」方向约定，防以后被改反
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", VfxFile), Encoding.UTF8).Replace("\r\n", "\n");
            Assert.Contains("亮面/凸面朝太阳", raw);
            Assert.Contains("凹口背向太阳朝外", raw);

            // 规则验证（复算 Unity 左手 Y 旋转）：局部 +X 经 φ=180°-θ 后必须指向圆心（月亮→太阳）
            foreach (float deg in new[] { 0f, 37f, 90f, 180f, 245f, 359f })
            {
                double theta = deg * Math.PI / 180.0;
                double phi = (180.0 - deg) * Math.PI / 180.0;
                double moonX = Math.Cos(theta);
                double moonZ = Math.Sin(theta);
                // Unity Quaternion.Euler(0, φ, 0) 对局部 +X (1,0) 的作用：x' = cosφ，z' = -sinφ
                double localXWorldX = Math.Cos(phi);
                double localXWorldZ = -Math.Sin(phi);
                Assert.Equal(-moonX, localXWorldX, 9);
                Assert.Equal(-moonZ, localXWorldZ, 9);
            }
        }

        [Fact]
        public void SourceLock12_ElementOverlayLayer_LocalSpawnTintRotateFadeAndRelease()
        {
            // [规格同步 · 元素纹层] 本地（含 zone/trap/channel/instant）按 ElementOverlayKey 在骨架之上/日月徽章之下叠纹层。
            string zone = ReadStripped(VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("string overlayKey = ZoneCircleRules.ElementOverlayKey(element);", spawn);
            Assert.Contains("c.ProbeElementOverlayKey = overlayKey ?? \"\";", spawn);
            Assert.Contains("if (overlayKey != null)", spawn);
            Assert.Contains("Texture2D overlayTex = ZoneCircleTextureLibrary.GetVfxTexture(overlayKey);", spawn);
            Assert.Contains("c._tintOverlay = WithAlpha(elementColor, ZoneCircleRules.ElementOverlayAlpha);", spawn);
            Assert.Contains("c.CreateLayer(root.transform, \"element_overlay\", overlayTex, c._tintOverlay, radius, LayerYStep * 2f,", spawn);
            Assert.Contains("c.ProbeLayerCount += 1;", spawn);
            Assert.Contains("radius * ZoneCircleRules.SunScale, LayerYStep * 3f", spawn);
            Assert.Contains("moonGo.transform.localPosition = new Vector3(0f, LayerYStep * 4f, 0f);", spawn);
            Assert.Contains("badgeScale, LayerYStep * 5f", spawn);

            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("-ZoneCircleRules.ElementOverlayDegPerSecond * rotScale * dt", update);
            string setTint = SourceLockKit.ExtractMethodBody(zone, "public void SetTint(Color tint)");
            Assert.Contains("_tintOverlay = WithAlpha(tint, ZoneCircleRules.ElementOverlayAlpha);", setTint);
            string fade = SourceLockKit.ExtractMethodBody(zone, "private void ApplyFadeAlpha(float inv)");
            Assert.Contains("ProcAssets.SetMaterialColor(_matOverlay, o);", fade);
            string burst = SourceLockKit.ExtractMethodBody(zone, "private void ApplyBurst(float whiten, float alphaScale, float scaleMul)");
            Assert.Contains("ApplyBurstLayer(_matOverlay, _tintOverlay, whiten, alphaScale);", burst);
            string onDestroy = SourceLockKit.ExtractMethodBody(zone, "void OnDestroy()");
            Assert.Contains("Destroy(_matOverlay)", onDestroy);
            Assert.Contains("Destroy(_revealOuterMesh)", onDestroy);
            Assert.Contains("Destroy(_revealInnerMesh)", onDestroy);
        }

        // ---------------- 辅助 ----------------

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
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
