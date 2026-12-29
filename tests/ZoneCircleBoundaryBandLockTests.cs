using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Slice 6 源码锁：外圈边界环从纯色线框（torus + GetGlowMaterial）改为「魂环同款地面窄槽花纹环带」
    /// （颜色仍 = 魂环年份色）：
    ///   ① DdZoneBoundaryVfx：GetOrCreateGroundBodyTexture(最窄桶 3 / ringIndex 6) + GetUnitDiscMesh +
    ///      CreateTintedDiscMaterial + 缩放 radius / GroundBandCenterNorm；无 torus/GetGlowMaterial 残留；
    ///      Update 呼吸写色照 SoulRingVisual body 约定（_TintColor 基准乘 alpha 比例）。
    ///   ② DdChannelRangeIndicator：圆外圈同样用地面窄槽花纹环带（outerColor 年份色）；
    ///      Spawn 仍保留 2 份旧线框材质（Cone/Line 用），无 torus/GetGlowMaterial 残留；OnDestroy 释放环带材质。
    /// </summary>
    public sealed class ZoneCircleBoundaryBandLockTests
    {
        private const string RangeVfxFile = "RangeVfx.cs";
        private const string IndicatorFile = "ChannelRangeVfx.cs";

        // ---------------- ① 本地/远端共用边界 DdZoneBoundaryVfx ----------------

        [Fact]
        public void SourceLock01_ZoneBoundaryUsesRingGroundBandTexture_NoTorusOrGlow()
        {
            string src = ReadStripped(RangeVfxFile);
            string body = ExtractClassBody(src, "public sealed class DdZoneBoundaryVfx");

            // 选桶：Core 单源常量 = 6 ⇒ 最窄桶 3（ringIndex 6）；固定桶不走 Pick*（不随玩家 cfg 显示风格漂移）
            // [规格同步 · B-5] 本地字面常量提为 Core 单源 ZoneCircleRules.BoundaryRingBucketIndex（两处共用）
            Assert.Equal(6, ZoneCircleRules.BoundaryRingBucketIndex);
            Assert.Equal(3, SoulRingGroundBandRules.BucketOf(ZoneCircleRules.BoundaryRingBucketIndex));
            Assert.Contains("SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex)", body);
            Assert.DoesNotContain("private const int BoundaryRingBucketIndex", body);
            Assert.DoesNotContain("PickFace", body);
            Assert.DoesNotContain("PickGround", body);

            // 网格/材质/缩放：单位圆盘 + 魂环同款 body 材质 + 带心对齐真实半径
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", body);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(bodyColor, bandTex)", body);
            Assert.Contains("float scale = radius / SoulRingVisual.GroundBandCenterNorm;", body);
            Assert.Contains("new Vector3(scale, scale, scale)", body);

            // 无旧路径残留（torus / GetGlowMaterial）
            Assert.DoesNotContain("GetOrCreateUnitTorusMesh", body);
            Assert.DoesNotContain("GetGlowMaterial", body);

            // 呼吸仍走 Core 曲线，写色照 SoulRingVisual body 约定（_TintColor 基准 × alpha 比例，不重写未补偿色）
            string update = SourceLockKit.ExtractMethodBody(body, "void Update()");
            Assert.Contains("RangeVfxBudgetRules.BoundaryAlphaAt(", update);
            Assert.Contains("RangeVfxBudgetRules.BoundaryAlpha", update);
            Assert.Contains("_mat.SetColor(_tintProp, c)", update);
            Assert.Contains("\"_TintColor\"", body);

            // 实例材质显式释放
            string onDestroy = SourceLockKit.ExtractMethodBody(body, "void OnDestroy()");
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("_mat = null", onDestroy);
        }

        // ---------------- ② 引导最大范围外圈（圆几何）----------------

        [Fact]
        public void SourceLock02_ChannelOuterCircleUsesRingGroundBand_NoTorusOrGlow()
        {
            string ind = ReadStripped(IndicatorFile);
            string spawn = SourceLockKit.ExtractMethodBody(ind,
                "public static DdChannelRangeIndicator Spawn(DdChannelBase host, Color color, Color outerColor, string element)");

            // 环带材质：颜色 = outerColor（年份色）；贴图固定最窄桶 3（Core 单源常量）；网格走魂环单位圆盘
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(WithAlpha(outerColor, ChannelRangeRules.OuterAlpha)", spawn);
            Assert.Contains("SoulRingVisual.GetOrCreateGroundBodyTexture(ZoneCircleRules.BoundaryRingBucketIndex)", spawn);
            Assert.DoesNotContain("GetOrCreateGroundBodyTexture(6)", spawn);
            Assert.Contains("CreateBand(go.transform, \"dd_channel_outer_band\", c._outerBandMat, out c._outerBandRenderer)", spawn);
            Assert.Contains("filter.sharedMesh = SoulRingVisual.GetUnitDiscMesh()", ind);

            // 圆外圈摆位：带心对齐真实半径（scale = R / GroundBandCenterNorm），并开关环带/旧线框
            string outer = SourceLockKit.ExtractMethodBody(ind, "private void ApplyOuter(");
            Assert.Contains("float bandScale = shape.Radius / SoulRingVisual.GroundBandCenterNorm;", outer);
            Assert.Contains("new Vector3(bandScale, bandScale, bandScale)", outer);
            Assert.Contains("_outerBandRenderer.enabled = true", outer);
            Assert.Contains("_outerRenderer.enabled = false", outer);
            // 外圈恒真锁仍成立：ApplyOuter 不碰 progress / 禁钳制
            Assert.DoesNotContain("progress", outer.ToLowerInvariant());
            Assert.DoesNotContain("ChannelProgress01", outer);
            Assert.DoesNotContain("Mathf.Clamp", outer);

            // 全指示器无 torus / GetGlowMaterial 残留（引用 / 负向）
            Assert.DoesNotContain("GetOrCreateUnitTorusMesh", ind);
            Assert.DoesNotContain("GetGlowMaterial", ind);

            // 实例材质释放：旧双材质 + 环带材质共 3 份
            string onDestroy = SourceLockKit.ExtractMethodBody(ind, "void OnDestroy()");
            Assert.Contains("Destroy(_outerBandMat)", onDestroy);
            Assert.Equal(3, CountOf(onDestroy, "Destroy("));
        }

        // ---------------- ③ 环带显隐三把防护锁（B-1：防 Cone/Line 鬼影环 / Circle 白盘闪帧 / 结束残留） ----------------

        [Fact]
        public void SourceLock03_OuterBandVisibilityGuards_PreventGhostAndFlash()
        {
            string ind = ReadStripped(IndicatorFile);

            // ① ApplyOuter 首行无条件隐环带：Cone/Line 不得被 SetShown(true) 留在上一次 Circle 位置（鬼影环）
            string outer = SourceLockKit.ExtractMethodBody(ind, "private void ApplyOuter(");
            int open = outer.IndexOf('{');
            Assert.True(open >= 0);
            string firstStmt = outer.Substring(open + 1).TrimStart();
            Assert.StartsWith("if (_outerBandRenderer != null) _outerBandRenderer.enabled = false;", firstStmt);
            Assert.Equal(1, CountOf(outer, "_outerBandRenderer.enabled = false"));
            // 负锁：环带只在 Circle 分支开（恰 1 次，且在 Circle 与 Cone 分支之间）
            Assert.Equal(1, CountOf(outer, "_outerBandRenderer.enabled = true"));
            int circleAt = outer.IndexOf("case AimShapeKind.Circle:", StringComparison.Ordinal);
            int coneAt = outer.IndexOf("case AimShapeKind.Cone:", StringComparison.Ordinal);
            int enableAt = outer.IndexOf("_outerBandRenderer.enabled = true", StringComparison.Ordinal);
            Assert.True(circleAt >= 0 && coneAt > circleAt && enableAt > circleAt && enableAt < coneAt,
                "环带开启只允许落在 Circle 分支内，Cone/Line 不得开环带（鬼影环）");

            // ② Update 每帧同帧时序：SetShown(true) 必须在 ApplyOuter 之前（否则 Circle 旧线框 GO 被重新打开 = 白盘闪帧）
            string update = SourceLockKit.ExtractMethodBody(ind, "void Update()");
            int shownAt = update.IndexOf("SetShown(true);", StringComparison.Ordinal);
            int applyOuterAt = update.IndexOf("ApplyOuter(shape, caster, forward, hasAim, aimPoint);", StringComparison.Ordinal);
            Assert.True(shownAt >= 0 && applyOuterAt > shownAt,
                "Update 必须在同一帧先 SetShown(true) 再 ApplyOuter（否则渲染前没有机会纠正 renderer 开关）");
            Assert.Equal(1, CountOf(update, "SetShown(true);"));
            Assert.Equal(1, CountOf(update, "ApplyOuter("));

            // ③ SetShown 必须同时开关环带 renderer（结束/几何 invalid 后不残留 2s 鬼影环）
            string setShown = SourceLockKit.ExtractMethodBody(ind, "private void SetShown(bool shown)");
            Assert.Contains("if (_outerRenderer != null) _outerRenderer.enabled = shown;", setShown);
            Assert.Contains("if (_innerRenderer != null) _innerRenderer.enabled = shown;", setShown);
            Assert.Contains("if (_outerBandRenderer != null) _outerBandRenderer.enabled = shown;", setShown);
            Assert.DoesNotContain("SetActive", setShown);
        }

        // ---------------- ③ 外圈环带反向自转（Slice 10） ----------------

        [Fact]
        public void SourceLock04_BoundaryRingRotatesReverseOnlyOnBand()
        {
            // 本地/远端共用边界组件：Update 反向自转（-BoundaryRingDegPerSecond），呼吸写色仍在
            string range = ReadStripped(RangeVfxFile);
            string boundary = ExtractClassBody(range, "public sealed class DdZoneBoundaryVfx");
            string update = SourceLockKit.ExtractMethodBody(boundary, "void Update()");
            Assert.Contains("transform.Rotate(0f, -ZoneCircleRules.BoundaryRingDegPerSecond * Time.deltaTime, 0f, Space.Self);", update);
            Assert.Contains("RangeVfxBudgetRules.BoundaryAlphaAt(", update);

            // 引导圆外圈环带：仅环带转（ApplyOuter 内基于上一帧 rotation 累积），内圈/旧外线框不转
            string ind = ReadStripped(IndicatorFile);
            string outer = SourceLockKit.ExtractMethodBody(ind, "private void ApplyOuter(");
            Assert.Contains("Quaternion.Euler(0f, -ZoneCircleRules.BoundaryRingDegPerSecond * Time.deltaTime, 0f)", outer);
            Assert.Contains("_outerBand.transform.rotation", outer);
            Assert.Equal(1, CountOf(outer, "ZoneCircleRules.BoundaryRingDegPerSecond"));
            Assert.DoesNotContain("_outerRing.transform.Rotate", ind);
            Assert.DoesNotContain("_innerRing.transform.Rotate", ind);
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

        private static string ExtractClassBody(string source, string classHeader)
        {
            return SourceLockKit.ExtractBracedBlockAfter(source, classHeader, "类体");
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
