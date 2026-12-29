using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Stage C（2026-12-20）瞄准预览新法阵皮肤源码锁（xUnit 不引用 Unity 程序集）：
    ///   · 圆 = 共享单位盘 + skeleton_zone、线 = 带 UV 线带 + skeleton_line、扇 = 按角度缓存带 UV 扇面 + skeleton_cone；
    ///     统一 SoulRingVisual.CreateTintedDiscMaterial(body 混合) + 低透明度单源 AimFeedbackRules.ProjectionSkeletonAlpha；
    ///   · 最大释放范围圈 = 魂环窄槽花纹环带（单位盘 + GetOrCreateGroundBodyTexture + GroundBandCenterNorm 缩放）；
    ///   · 目标高亮 / 越界转红并隐藏投影 / 落点钳制 / 无效形状告警 / 所见即所落 均保留；
    ///   · 零新增 catch（沿用既有两处 once 闩 catch）、Update/每帧刷新零堆分配、四槽实例材质释放；
    ///   · 旧 ProcAssets torus/coneSector/lineRibbon 仍保留（其它系统仍在用）。
    /// </summary>
    public sealed class AimPreviewSkinTests
    {
        [Fact]
        public void ProjectionSkeletonAlpha_IsInPlantedBand()
        {
            Assert.Equal(0.42f, AimFeedbackRules.ProjectionSkeletonAlpha);
            Assert.Equal(0.35f, AimFeedbackRules.ProjectionSkeletonAlphaMin);
            Assert.Equal(0.5f, AimFeedbackRules.ProjectionSkeletonAlphaMax);
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(AimFeedbackRules.ProjectionSkeletonAlpha));
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.35f));
            Assert.True(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.5f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.34f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(0.51f));
            Assert.False(AimFeedbackRules.IsProjectionSkeletonAlphaInBand(float.NaN));
        }

        [Fact]
        public void Preview_UsesSkeletonTexturesAndTintedDiscMaterialForAllThreeShapes()
        {
            string preview = ReadStripped("src", "AimFeedbackPreview.cs");
            string swap = ExtractMethodBody(preview, "private void SwapAreaMesh(AimShapeSpec shape)");

            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", swap);
            Assert.Contains("ZoneCircleRules.SkeletonZoneKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonLineKey", swap);
            Assert.Contains("ZoneCircleRules.SkeletonConeKey", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewLineMesh()", swap);
            Assert.Contains("ProcAssets.GetOrCreateAimPreviewConeMesh(shape.AngleDeg)", swap);
            Assert.Contains("ZoneCircleTextureLibrary.GetVfxTexture(texKey)", swap);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", swap);

            // 旧预览网格不再消费（旧 ProcAssets 函数本身保留给其它系统）
            Assert.DoesNotContain("GetOrCreateUnitTorusMesh", swap);
            Assert.DoesNotContain("GetOrCreateConeSectorMesh", swap);
            Assert.DoesNotContain("GetOrCreateLineRibbonMesh", swap);
            Assert.DoesNotContain("_areaRenderer.enabled", swap);
            Assert.DoesNotContain("SetOutlineMesh", preview);

            string applyTint = ExtractMethodBody(preview, "private void ApplyTint(Color tint)");
            Assert.Contains("WithAlpha(tint, AimFeedbackRules.ProjectionSkeletonAlpha)", applyTint);
            Assert.DoesNotContain("ProjectionFillAlpha", preview);
        }

        [Fact]
        public void Preview_UvMeshesAreCachedAndUvMapped()
        {
            string assets = ReadStripped("src", "ProcAssets.cs");
            string line = ExtractMethodBody(assets, "public static Mesh GetOrCreateAimPreviewLineMesh()");
            string cone = ExtractMethodBody(assets, "public static Mesh GetOrCreateAimPreviewConeMesh(float totalAngleDeg)");

            Assert.Contains("SetUVs(0, uvs)", line);
            Assert.Contains("if (s_aimPreviewLineMesh != null) return s_aimPreviewLineMesh;", line);
            Assert.Contains("s_aimPreviewLineMesh = mesh;", line);
            Assert.Contains("new Vector3(-0.5f, 0f, 0f)", line);
            Assert.Contains("new Vector3(-0.5f, 0f, 1f)", line);
            Assert.Contains("uvs.Add(new Vector2(0f, 0.38f))", line);
            Assert.Contains("uvs.Add(new Vector2(1f, 0.62f))", line);
            Assert.DoesNotContain("catch", line);

            Assert.Contains("SetUVs(0, uvs)", cone);
            Assert.Contains("if (s_aimPreviewConeMeshes.TryGetValue(bucket, out cached) && cached != null) return cached;", cone);
            Assert.Contains("Mathf.RoundToInt(totalAngleDeg / 5f) * 5", cone);
            Assert.Contains("s_aimPreviewConeMeshes[bucket] = mesh;", cone);
            Assert.Contains("verts.Add(Vector3.zero)", cone);
            Assert.Contains("uMin", cone);
            Assert.Contains("uMax", cone);
            Assert.Contains("vMin", cone);
            Assert.Contains("vMax", cone);
            Assert.Contains("Mathf.Sin(t)", cone);
            Assert.Contains("Mathf.Cos(t)", cone);
            Assert.DoesNotContain("catch", cone);

            // 旧资产不删（其它系统仍在用）
            Assert.Contains("public static Mesh GetOrCreateUnitTorusMesh()", assets);
            Assert.Contains("public static Mesh GetOrCreateUnitTorusThinMesh()", assets);
            Assert.Contains("public static Mesh GetOrCreateConeSectorMesh(float totalAngleDeg)", assets);
            Assert.Contains("public static Mesh GetOrCreateLineRibbonMesh()", assets);
        }

        [Fact]
        public void RangeRing_UsesGroundBandSkin_WithCenterNormScale()
        {
            string preview = ReadStripped("src", "AimFeedbackPreview.cs");
            string ensure = ExtractMethodBody(preview, "private void EnsureVisuals()");
            int rangeAt = ensure.IndexOf("if (_rangeGo == null)", StringComparison.Ordinal);
            Assert.True(rangeAt >= 0);
            string rangeCreate = ensure.Substring(rangeAt);
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", rangeCreate);
            Assert.Contains("SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex)", rangeCreate);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(TintNeutral, bandTex)", rangeCreate);
            Assert.DoesNotContain("GetOrCreateUnitTorusThinMesh", rangeCreate);
            Assert.DoesNotContain("GetOrCreateUnitTorusMesh", rangeCreate);

            string refresh = ExtractMethodBody(preview, "private void RefreshVisuals()");
            int blockAt = refresh.IndexOf("if (_rangeGo != null)", StringComparison.Ordinal);
            Assert.True(blockAt >= 0);
            string rangeBlock = SourceLockKit.ExtractBracedBlockAfter(refresh, "if (_rangeGo != null)", "射程圈刷新块");
            Assert.Contains("float bandScale = _shape.Range / SoulRingVisual.GroundBandCenterNorm;", rangeBlock);
            Assert.Contains("_rangeGo.transform.localScale = new Vector3(bandScale, bandScale, bandScale);", rangeBlock);
            Assert.Contains("AimFeedbackRules.ShouldShowRangeRing(_geometry != null, rangeKind, _shape.Range)", rangeBlock);
            Assert.Contains("_caster.transform.position", rangeBlock);
            Assert.DoesNotContain("CasterAnchor", rangeBlock);
            Assert.DoesNotContain("RadiusMultiplier", rangeBlock);
        }

        [Fact]
        public void Preview_PreservesTargetHighlight_BoundsHide_Clamp_InvalidWarning()
        {
            string preview = ReadStripped("src", "AimFeedbackPreview.cs");
            string ensure = ExtractMethodBody(preview, "private void EnsureVisuals()");
            string refresh = ExtractMethodBody(preview, "private void RefreshVisuals()");
            string place = ExtractMethodBody(preview, "private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)");
            string clamp = ExtractMethodBody(preview, "private Vector3 ClampCircleCenter(Vector3 center)");

            // 目标高亮绿/红环（功能性）仍走原 torus + 线框材质与 AimTint 取色链
            Assert.Contains("_targetGo = NewVisual(\"Target\", out _targetFilter, out _targetMat, TintGreen);", ensure);
            Assert.Contains("_targetFilter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();", ensure);
            Assert.Contains("_aimFilter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();", ensure);
            Assert.Contains("ApplyTint(ColorOf(pres.Tint));", refresh);
            Assert.Equal(1, CountOf(preview, "private static readonly Color TintGreen"));
            Assert.Equal(1, CountOf(preview, "private static readonly Color TintRed"));
            Assert.Equal(1, CountOf(preview, "private static readonly Color TintNeutral"));

            // 越界转红并隐藏投影
            Assert.Contains("AimBoundsProbeRegistry.Probe(", refresh);
            Assert.Contains("AimFeedbackRules.PresentationOf(", refresh);
            Assert.Contains("_areaGo.SetActive(hasShape && pres.ShowProjection);", refresh);

            // 落点钳制（所见即所落）
            Assert.Contains("Vector3 center = ClampCircleCenter(CircleCenter(aimPoint, casterAnchor, target));", place);
            Assert.Contains("AimFeedbackRules.ShouldClampPointToRange(_geometry != null, kind, _shape.Anchor, _shape.Range)", clamp);
            Assert.Contains("AimFeedbackRules.ClampPointToRange(", clamp);

            // 无效形状告警 once 闩不动
            Assert.Contains("if (!hasShape && _shape.Kind != AimShapeKind.None && !_warnedInvalidShape)", refresh);
            Assert.Contains("[AimFeedback] 瞄准投影参数退化", refresh);

            // 几何数值单源：预览层不得自己乘倍率/钳制
            Assert.DoesNotContain("RadiusMultiplier", preview);
        }

        [Fact]
        public void Preview_NoNewCatch_UpdateZeroAlloc_AndMaterialsReleased()
        {
            string preview = ReadStripped("src", "AimFeedbackPreview.cs");

            // 零新增 catch：全文件仅既有两处（越界探针 + 准星查询，均带 once 闩）
            Assert.Equal(2, CountOf(preview, "catch (Exception e)"));

            // Update 零 new；每帧刷新路径（Positioning/Tint）零堆分配
            string update = ExtractMethodBody(preview, "void Update()");
            Assert.DoesNotContain("new ", update);
            foreach (string body in new[]
            {
                ExtractMethodBody(preview, "private void RefreshVisuals()"),
                ExtractMethodBody(preview, "private void PlaceArea(Vector3 aimPoint, Vector3 casterAnchor, Character target)"),
                ExtractMethodBody(preview, "private void ApplyTint(Color tint)")
            })
            {
                Assert.DoesNotContain("new GameObject", body);
                Assert.DoesNotContain("new Mesh", body);
                Assert.DoesNotContain("new Material", body);
                Assert.DoesNotContain("new Texture", body);
                Assert.DoesNotContain("new List", body);
                Assert.DoesNotContain("new Color", body);
                Assert.DoesNotContain("new string", body);
            }

            // 四槽实例材质释放 + 换形换贴图释放旧投影材质
            string destroy = ExtractMethodBody(preview, "private void DestroyVisuals()");
            Assert.Contains("DestroyVisual(ref _areaGo, ref _areaMat, ref _areaFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _targetGo, ref _targetMat, ref _targetFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _aimGo, ref _aimMat, ref _aimFilter);", destroy);
            Assert.Contains("DestroyVisual(ref _rangeGo, ref _rangeMat, ref _rangeFilter);", destroy);
            string swap = ExtractMethodBody(preview, "private void SwapAreaMesh(AimShapeSpec shape)");
            Assert.Contains("UnityEngine.Object.Destroy(_areaMat);", swap);
            string destroyVisual = ExtractMethodBody(preview, "private static void DestroyVisual(ref GameObject go, ref Material mat, ref MeshFilter filter)");
            Assert.Contains("UnityEngine.Object.Destroy(mat);", destroyVisual);
        }

        [Fact]
        public void SkeletonPreviewKeys_ExistInVfxCatalog()
        {
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonZoneKey));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonLineKey));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonConeKey));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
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
