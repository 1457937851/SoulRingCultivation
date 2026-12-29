using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 引导型旋转法阵（Slice 4b）源码锁：
    ///   ① 仅 Circle 几何 spawn 法阵并隐藏旧内圈；Cone/Line 保留旧内圈（ApplyInner 不动）；
    ///   ② 进度→径向软边揭幕走 ZoneCircleRules.ScaleForProgress 单源（SetReveal，不缩放）；外圈 ApplyOuter 不碰 progress；
    ///   ③ D14：外圈吃 outerColor（挂接点 EffectiveRingYear → TryOuterRingColor → 回退表现色单源）；
    ///   ④ 结束/打断：ChannelFinished/NotifyHostFinished/OnDestroy（带 ZNetScene 卸载守卫）→ BeginFade；
    ///   ⑤ ChannelRangeVfx.cs 硬锁 token 仍无新增（expireAt/Destroy(gameObject/Invoke(/Coroutine/SetParent(null/DontDestroyOnLoad）；
    ///   ⑥ ZoneCircleVfx 新增外部驱动 SetReveal/SetAlpha（channel 径向软边揭幕不缩放；SetScaleFactor 保留给 zone/trap/instant）。
    /// </summary>
    public sealed class ZoneCircleChannelLockTests
    {
        private const string IndicatorFile = "ChannelRangeVfx.cs";
        private const string ProjectilesFile = "SkillProjectiles.cs";

        // ---------------- ① 仅 Circle 几何 spawn 法阵 + 隐藏旧内圈 ----------------

        [Fact]
        public void SourceLock01_CircleOnlySpawnsCircleVfx_AndHidesLegacyInnerRing()
        {
            string ind = ReadStripped(IndicatorFile);
            string update = SourceLockKit.ExtractMethodBody(ind, "void Update()");
            Assert.Contains("if (shape.Kind == AimShapeKind.Circle)", update);
            Assert.Contains("DriveCircle(shape, caster, hasAim, aimPoint, _host.ChannelProgress01);", update);
            Assert.Contains("ApplyInner(shape, caster, forward, hasAim, aimPoint, _host.ChannelProgress01);", update);

            // 法阵只在 DriveCircle 里懒生（不在 Spawn/其它地方生成），且 kind = "channel"
            Assert.Equal(1, CountOf(ind, "ZoneCircleVfx.Spawn("));
            string spawn = SourceLockKit.ExtractMethodBody(ind,
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");
            Assert.DoesNotContain("ZoneCircleVfx.Spawn(", spawn);
            string drive = SourceLockKit.ExtractMethodBody(ind,
                "private void DriveCircle(AimShapeSpec shape, Vector3 caster, bool hasAim, Vector3 aimPoint, float progress01)");
            Assert.Contains("_innerRenderer.enabled = false", drive);
            Assert.Contains("_circle = ZoneCircleVfx.Spawn(_host.transform, shape.Radius, \"channel\", _element);", drive);
            // 法阵与真实外圈同心（圆心口径同 ApplyOuter）
            Assert.Contains("CircleCenter(shape.Anchor, caster, hasAim, aimPoint)", drive);

            // 原 ApplyInner 保留（Cone/Line 旧行为）与单源钳制
            string inner = SourceLockKit.ExtractMethodBody(ind, "private void ApplyInner(");
            Assert.Contains("ChannelRangeRules.Clamp01(progress01)", inner);
            Assert.True(CountOf(inner, "* k") >= 3);
        }

        // ---------------- ② 进度单源 + 外部驱动方法 ----------------

        [Fact]
        public void SourceLock02_ProgressUsesScaleForProgressSingleSource()
        {
            string ind = ReadStripped(IndicatorFile);
            string drive = SourceLockKit.ExtractMethodBody(ind,
                "private void DriveCircle(AimShapeSpec shape, Vector3 caster, bool hasAim, Vector3 aimPoint, float progress01)");
            Assert.Contains("float grow = ZoneCircleRules.ScaleForProgress(progress01);", drive);
            // [规格同步 · 引导改径向软边揭幕] 本地引导从缩放改成 360° 径向软边揭幕；grow 单源不动。
            Assert.Contains("_circle.SetReveal(grow);", drive);
            Assert.DoesNotContain("SetScaleFactor", drive);
            Assert.Contains("ZoneCircleRules.ChannelCircleFadeInMinAlpha", drive);
            Assert.DoesNotContain("ChannelRangeRules.Clamp01(", drive);   // 圆路径不另写第二套钳制
            // 外圈恒真锁：ApplyOuter 仍不碰 progress
            string outer = SourceLockKit.ExtractMethodBody(ind, "private void ApplyOuter(");
            Assert.DoesNotContain("progress", outer.ToLowerInvariant());

            string circle = ReadStripped("ZoneCircleVfx.cs");
            string setScale = SourceLockKit.ExtractMethodBody(circle, "public void SetScaleFactor(float factor)");
            Assert.Contains("ZoneCircleRules.ScaleForProgress(factor)", setScale);
            Assert.Contains("transform.localScale = new Vector3(f, f, f);", setScale);
            string setReveal = SourceLockKit.ExtractMethodBody(circle, "public void SetReveal(float reveal01)");
            Assert.Contains("if (!_revealMode || _revealOuterMesh == null || _revealInnerMesh == null) return;", setReveal);
            Assert.Contains("ZoneCircleRules.ScaleForProgress(reveal01)", setReveal);
            Assert.Contains("UpdateChannelRevealMesh(p);", setReveal);
            Assert.DoesNotContain("localScale", setReveal);
            string setAlpha = SourceLockKit.ExtractMethodBody(circle, "public void SetAlpha(float alpha01)");
            Assert.Contains("ZoneCircleRules.ScaleForProgress(alpha01)", setAlpha);
            Assert.Contains("ApplyFadeAlpha(1f)", setAlpha);
            string fade = SourceLockKit.ExtractMethodBody(circle, "private void ApplyFadeAlpha(float inv)");
            Assert.Contains("_externalAlpha * inv", fade);
        }

        [Fact]
        public void SourceLock02b_ChannelReveal_UsesDynamicFanMesh_ZeroAlloc_AndNoScaleFactor()
        {
            // [规格同步 · 引导改径向软边揭幕] 同心环网格（rings×seg）、UV 全图映射、顶点色 alpha=clip((p-r)/soft)；
            // 360° 由内向外无角度扫掠、无亮白前环、无笔尖；预分配零分配、不缩放。
            string circle = ReadStripped("ZoneCircleVfx.cs");
            string spawn = SourceLockKit.ExtractMethodBody(circle,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("bool isChannel = string.Equals(kind, \"channel\", System.StringComparison.Ordinal);", spawn);
            Assert.Contains("c._revealMode = isChannel;", spawn);
            Assert.Contains("c._revealOuterMesh = BuildRevealRingMesh(out c._revealOuterColors);", spawn);
            Assert.Contains("c._revealInnerMesh = BuildRevealRingMesh(out c._revealInnerColors);", spawn);
            Assert.Contains("c._revealMode ? c._revealOuterMesh : SoulRingVisual.GetUnitDiscMesh(),", spawn);
            Assert.Contains("c._revealMode ? c._revealInnerMesh : SoulRingVisual.GetUnitDiscMesh(),", spawn);
            // 徽章不参与径向渐变：仍是共享单位盘
            string badgeCall = spawn.Substring(spawn.IndexOf("CreateLayer(root.transform, \"emblem\"", StringComparison.Ordinal));
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", badgeCall);

            string create = SourceLockKit.ExtractMethodBody(circle,
                "private Transform CreateLayer(Transform parent, string name, Texture2D tex, Color tint, float scale, float yOffset, Mesh layerMesh,");
            Assert.Contains("mf.sharedMesh = layerMesh;", create);

            string build = SourceLockKit.ExtractMethodBody(circle,
                "private static Mesh BuildRevealRingMesh(out Color32[] colors)");
            Assert.Contains("int rings = ZoneCircleRules.ChannelRevealRings;", build);
            Assert.Contains("int seg = ZoneCircleRules.ChannelRevealSegments;", build);
            Assert.Contains("int vertCount = 1 + rings * seg;", build);
            Assert.Contains("colors = new Color32[vertCount];", build);
            Assert.Contains("var tris = new int[(seg + (rings - 1) * seg * 2) * 3];", build);
            Assert.Contains("float x = Mathf.Cos(phi) * r;", build);
            Assert.Contains("float z = Mathf.Sin(phi) * r;", build);
            Assert.Contains("verts[idx] = new Vector3(x, 0f, z);", build);
            Assert.Contains("uvs[idx] = new Vector2(0.5f + 0.5f * x, 0.5f + 0.5f * z);", build);
            Assert.Contains("colors[idx] = c;", build);
            Assert.Contains("mesh.MarkDynamic();", build);
            Assert.Contains("mesh.colors32 = colors;", build);
            Assert.Contains("mesh.triangles = tris;", build);
            Assert.Contains("mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));", build);
            Assert.Contains("ZoneCircleRules.ChannelRevealVertexAlpha(p, r)", SourceLockKit.ExtractMethodBody(circle, "private static Color32 RevealVertexColor(float p, float r)"));

            string update = SourceLockKit.ExtractMethodBody(circle, "private void UpdateChannelRevealMesh(float p)");
            Assert.Contains("UpdateRevealColors(_revealOuterMesh, _revealOuterColors, p);", update);
            Assert.Contains("UpdateRevealColors(_revealInnerMesh, _revealInnerColors, p);", update);
            Assert.Contains("float badge = ZoneCircleRules.ChannelBadgeRevealAlpha(p);", update);
            Assert.Contains("_badgeRevealAlpha = badge;", update);
            Assert.Contains("ApplyFadeAlpha(1f);", update);
            Assert.DoesNotContain("Sweep", update);
            Assert.DoesNotContain("Tip", update);

            string colors = SourceLockKit.ExtractMethodBody(circle, "private static void UpdateRevealColors(Mesh mesh, Color32[] colors, float p)");
            Assert.Contains("int rings = ZoneCircleRules.ChannelRevealRings;", colors);
            Assert.Contains("int seg = ZoneCircleRules.ChannelRevealSegments;", colors);
            Assert.Contains("colors[0] = RevealVertexColor(p, 0f);", colors);
            Assert.Contains("for (int j = 0; j < seg; j++) colors[baseIdx + j] = c;", colors);
            Assert.Contains("mesh.colors32 = colors;", colors);
            // 每帧零分配：不建 Mesh/数组/对象，不改索引/bounds
            Assert.DoesNotContain("new Mesh", colors);
            Assert.DoesNotContain("new List", colors);
            Assert.DoesNotContain("new GameObject", colors);
            Assert.DoesNotContain("new Vector3[", colors);
            Assert.DoesNotContain("new Vector2[", colors);
            Assert.DoesNotContain("new Color32[", colors);
            Assert.DoesNotContain("new int[", colors);
            Assert.DoesNotContain("mesh.triangles", colors);
            Assert.DoesNotContain("RecalculateBounds", colors);
            Assert.DoesNotContain("SetScaleFactor", colors);
            Assert.DoesNotContain("localScale", colors);

            // 徽章延迟淡入；无扫掠/无笔尖/无亮白前环
            string fade = SourceLockKit.ExtractMethodBody(circle, "private void ApplyFadeAlpha(float inv)");
            Assert.Contains("b.a *= m * _badgeRevealAlpha;", fade);
            Assert.DoesNotContain("_matTip", circle);
            Assert.DoesNotContain("CreateRevealTip", circle);
            Assert.DoesNotContain("UpdateRevealTips", circle);
            Assert.DoesNotContain("BuildSweepMesh", circle);
            Assert.DoesNotContain("UpdateSweepMesh", circle);
            Assert.DoesNotContain("reveal_tip", circle);
            Assert.DoesNotContain("ChannelRevealTipRadiusMeters", circle);

            string onDestroy = SourceLockKit.ExtractMethodBody(circle, "void OnDestroy()");
            Assert.Contains("Destroy(_revealOuterMesh)", onDestroy);
            Assert.Contains("Destroy(_revealInnerMesh)", onDestroy);
            Assert.DoesNotContain("_matTip", onDestroy);

            // 负锁：channel 两处驱动都不再调 SetScaleFactor；SetScaleFactor 本体保留给其它 kind/instant 闪。
            Assert.DoesNotContain("SetScaleFactor", ReadStripped("ChannelRangeVfx.cs"));
            string area = ReadStripped("RemoteCastAreaRuntime.cs");
            string growCls = SourceLockKit.ExtractBracedBlockAfter(area,
                "private sealed class DdRemoteChannelGrow : MonoBehaviour", "远端引导揭幕组件类体");
            Assert.DoesNotContain("SetScaleFactor", growCls);
            string setScale = SourceLockKit.ExtractMethodBody(circle, "public void SetScaleFactor(float factor)");
            Assert.Contains("transform.localScale = new Vector3(f, f, f);", setScale);
        }

        // ---------------- ③ D14：外圈魂环年份色 + 元素单源 ----------------

        [Fact]
        public void SourceLock03_OuterRingUsesRingYearColor_AndElementSingleSource()
        {
            string ind = ReadStripped(IndicatorFile);
            string spawn = SourceLockKit.ExtractMethodBody(ind,
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");
            Assert.Contains("c._outerMat = ProcAssets.GetRangeWireMaterial(WithAlpha(outerColor, ChannelRangeRules.OuterAlpha));", spawn);
            Assert.Contains("c._innerMat = ProcAssets.GetRangeWireMaterial(WithAlpha(color, ChannelRangeRules.InnerAlpha));", spawn);
            Assert.Contains("host.BindRangeIndicator(c);", spawn);

            string sp = ReadStripped(ProjectilesFile);
            string outerFn = SourceLockKit.ExtractMethodBody(sp,
                "private static Color ResolveChannelOuterRingColor(SkillExecutionContext ctx, Color fallback)");
            Assert.Contains("SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill)", outerFn);
            Assert.Contains("ZoneCircleRules.TryOuterRingColor(year", outerFn);
            Assert.Contains("return fallback;", outerFn);
            string elemFn = SourceLockKit.ExtractMethodBody(sp,
                "private static string ResolveChannelCircleElement(SkillExecutionContext ctx)");
            Assert.Contains("!string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan)", elemFn);

            string prim = SourceLockKit.ExtractMethodBody(sp, "public static void BeginPrimitiveChannel(SkillExecutionContext ctx)");
            string swords = SourceLockKit.ExtractMethodBody(sp, "public static void BeginChargedSwordsFromContext(SkillExecutionContext ctx)");
            foreach (string mount in new[] { prim, swords })
            {
                Assert.Contains("SoulSkillFx.ResolvePresentationColor(ctx)", mount);
                Assert.Contains("ResolveChannelOuterRingColor(ctx, channelColor)", mount);
                Assert.Contains("ResolveChannelCircleElement(ctx)", mount);
            }
            Assert.Contains("DdChannelRangeIndicator.Spawn(comp, channelColor,", prim);
            Assert.Contains("DdChannelRangeIndicator.Spawn(c, channelColor,", swords);
        }

        // ---------------- ④ 结束/打断淡出 + 宿主兜底 ----------------

        [Fact]
        public void SourceLock04_ChannelFinishFadesCircle_WithHostOnDestroyFallback()
        {
            string ind = ReadStripped(IndicatorFile);
            string update = SourceLockKit.ExtractMethodBody(ind, "void Update()");
            string finishedBranch = SourceLockKit.ExtractBracedBlockAfter(update,
                "if (_host == null || _host.ChannelFinished)", "ChannelFinished 分支");
            Assert.Contains("SetShown(false);", finishedBranch);
            Assert.Contains("_circle.BeginFade()", finishedBranch);

            string notify = SourceLockKit.ExtractMethodBody(ind, "public void NotifyHostFinished()");
            Assert.Contains("SetShown(false);", notify);
            Assert.Contains("if (_circle != null) _circle.BeginFade();", notify);

            string onDestroy = SourceLockKit.ExtractMethodBody(ind, "void OnDestroy()");
            int guardAt = onDestroy.IndexOf("ZNetScene.instance != null", StringComparison.Ordinal);
            int fadeAt = onDestroy.IndexOf("_circle.BeginFade()", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && fadeAt > guardAt, "OnDestroy 兜底必须先过卸载守卫再 BeginFade");
            // 既有双材质释放原样（Destroy( 2）+ [规格同步 · Slice 6] 新增圆外圈地面窄槽环带材质 _outerBandMat ⇒ 3
            Assert.Contains("Destroy(_outerMat)", onDestroy);
            Assert.Contains("Destroy(_innerMat)", onDestroy);
            Assert.Contains("Destroy(_outerBandMat)", onDestroy);
            Assert.Equal(3, CountOf(onDestroy, "Destroy("));

            string sp = ReadStripped(ProjectilesFile);
            string release = SourceLockKit.ExtractMethodBody(sp, "public virtual void Release()");
            string cancel = SourceLockKit.ExtractMethodBody(sp, "public virtual void Cancel()");
            Assert.Contains("if (_rangeIndicator != null) _rangeIndicator.NotifyHostFinished();", release);
            Assert.Contains("if (_rangeIndicator != null) _rangeIndicator.NotifyHostFinished();", cancel);
            Assert.Contains("internal void BindRangeIndicator(DdChannelRangeIndicator indicator)", sp);
            // 非圆/无效几何不 spawn 法阵（懒生在 DriveCircle，Update 的无效分支直接 return）
            string geoFail = SourceLockKit.ExtractBracedBlockAfter(update,
                "if (geo == null || !geo.IsValid || geo.Shape.Kind == AimShapeKind.None)", "几何无效分支");
            Assert.DoesNotContain("DriveCircle(", geoFail);
            Assert.DoesNotContain("ZoneCircleVfx.Spawn(", geoFail);
        }

        // ---------------- ⑤b 法阵显隐恢复（Slice 5 B） ----------------

        [Fact]
        public void SourceLock06_CircleVisibilityRecoversAfterInvalidGeometry()
        {
            string ind = ReadStripped(IndicatorFile);
            string update = SourceLockKit.ExtractMethodBody(ind, "void Update()");
            // 无效几何分支隐藏已存在的法阵
            string geoFail = SourceLockKit.ExtractBracedBlockAfter(update,
                "if (geo == null || !geo.IsValid || geo.Shape.Kind == AimShapeKind.None)", "几何无效分支");
            Assert.Contains("if (_circle != null) _circle.SetShown(false);", geoFail);
            // 非圆几何分支隐藏法阵（若先前闪过），并照旧走 ApplyInner
            Assert.Contains("if (_circle != null) _circle.SetShown(false);", update);
            // 每次 DriveCircle 幂等恢复可见（几何 invalid 后恢复不再永久隐形）
            string drive = SourceLockKit.ExtractMethodBody(ind,
                "private void DriveCircle(AimShapeSpec shape, Vector3 caster, bool hasAim, Vector3 aimPoint, float progress01)");
            Assert.Contains("_circle.SetShown(true);", drive);
        }

        // ---------------- ⑤ ChannelRangeVfx.cs 硬锁 token 无新增 ----------------

        [Fact]
        public void SourceLock05_ChannelRangeVfxStillCarriesNoForbiddenTokens()
        {
            string ind = ReadStripped(IndicatorFile);
            Assert.DoesNotContain("expireAt", ind);
            Assert.DoesNotContain("Destroy(gameObject", ind);
            Assert.DoesNotContain("Invoke(", ind);
            Assert.DoesNotContain("Coroutine", ind);
            Assert.DoesNotContain("SetParent(null", ind);
            Assert.DoesNotContain("DontDestroyOnLoad", ind);
            Assert.DoesNotContain("CreatePrimitive", ind);
            Assert.DoesNotContain("new Mesh(", ind);
            Assert.DoesNotContain("new Mesh()", ind);
            Assert.DoesNotContain("MeshCollider", ind);
            Assert.DoesNotContain("RadiusMultiplier", ind);
            Assert.DoesNotContain("MeleeFxHeight", ind);

            string spawn = SourceLockKit.ExtractMethodBody(ind,
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");
            Assert.Equal(2, CountOf(spawn, "ProcAssets.GetRangeWireMaterial("));
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", spawn);
            // 法阵元素只经 ZoneCircleVfx 单源取色（ChannelRangeVfx 不自建色表）
            Assert.DoesNotContain("ElementColor", ind);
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
