using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Stage E/E2（2026-12-20）全武魂旧 vfx 预设批量换新法阵系源码锁：
    ///   · InstantRangeVfx 公共入口 SpawnCircleFlash/LineFlash/ConeFlash（任意色相、零 catch、自毁释放）；
    ///   · Stage E2：SpawnPresetVfx 不再 24-case 分写，改为 Core 映射表 PresentationPresetShapes + 统一圆/线/扇入口；
    ///     只保留 cone/shield 门控与 chain/wall/beam 真特例；旧 Vfx 类/旧 prefab/SpawnChainArc/Skyfall.Burst 全清零；
    ///   · 统一数值口径与特例口径逐项钉；旧视觉类类体、SpawnChainArc、DdRangeLingerVfx 余留均保留。
    /// </summary>
    public sealed class PresetVfxStageETests
    {
        [Fact]
        public void InstantFlash_PublicEntries_Exist_AndUseTintOrSkeletonSources()
        {
            string src = ReadStripped("src", "InstantRangeVfx.cs");
            Assert.DoesNotContain("catch", src);

            string circle = ExtractMethodBody(src,
                "public static InstantRangeVfx SpawnCircleFlash(Vector3 center, float radius, Color tint)");
            Assert.Contains("return SpawnCircleFlash(center, radius, tint, \"\");", circle);
            string circleInternal = ExtractMethodBody(src,
                "private static InstantRangeVfx SpawnCircleFlash(Vector3 center, float radius, Color tint, string element)");
            Assert.Contains("ZoneCircleVfx.Spawn(host.transform, radius, \"instant\", element ?? \"\")", circleInternal);
            Assert.Contains("_circle.SetTint(tint)", circleInternal);
            Assert.Contains("InstantFlashStartScale", circleInternal);
            Assert.Contains("InstantFlashStartAlpha", circleInternal);

            string line = ExtractMethodBody(src,
                "public static InstantRangeVfx SpawnLineFlash(Vector3 origin, Vector3 dir, float length, float width, Color tint)");
            Assert.Contains("if (!(length > 0f) || !(width > 0f)) return null;", line);
            Assert.Contains("return SpawnLineOrCone(origin, dir, AimShapeKind.Line, width, length, 0f, tint);", line);

            string cone = ExtractMethodBody(src,
                "public static InstantRangeVfx SpawnConeFlash(Vector3 origin, Vector3 dir, float radius, float angleDeg, Color tint)");
            Assert.Contains("if (!(radius > 0f) || !(angleDeg > 0f)) return null;", cone);
            Assert.Contains("return SpawnLineOrCone(origin, dir, AimShapeKind.Cone, 0f, radius, angleDeg, tint);", cone);

            string shared = ExtractMethodBody(src,
                "private static InstantRangeVfx SpawnLineOrCone(Vector3 origin, Vector3 direction, AimShapeKind shapeKind,");
            Assert.Contains("ZoneCircleRules.SkeletonLineKey", shared);
            Assert.Contains("ZoneCircleRules.SkeletonConeKey", shared);
            Assert.Contains("ZoneCircleTextureLibrary.GetVfxTexture(texKey)", shared);
            Assert.Contains("Color baseTint = WithAlpha(tint, ZoneCircleRules.SkeletonAlpha);", shared);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(baseTint, tex)", shared);
            Assert.Contains("BuildLineMesh()", shared);
            Assert.Contains("BuildConeMesh(angleDeg)", shared);
            // 更新/释放纪律不变
            string update = ExtractMethodBody(src, "void Update()");
            Assert.DoesNotContain("new ", update);
            string onDestroy = ExtractMethodBody(src, "private void OnDestroy()");
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("Destroy(_mesh)", onDestroy);

            string zone = ReadStripped("src", "ZoneCircleVfx.cs");
            Assert.Contains("public void SetTint(Color tint)", zone);
            Assert.Contains("_tintSkeleton = WithAlpha(tint, ZoneCircleRules.SkeletonAlpha);", zone);
        }

        [Fact]
        public void SpawnPresetSwitch_UsesShapeMap_AndHasNoLegacyCalls()
        {
            string fx = ReadStripped("src", "SoulSkillFx.cs");
            string body = ExtractMethodBody(fx, "public static void SpawnPresetVfx(");

            foreach (string legacy in new[]
            {
                "DdSealVfx", "DdConeSweepVfx", "DdNovaRing", "DdImpactBurstVfx", "DdSlashArcVfx",
                "DdOrbitAuraVfx", "DdPhantomVfx", "DdCauldronVfx", "DdShieldVfx", "DdLineStreakVfx",
                "DdPierceThrustVfx", "DdSpikeWallVfx", "DdBeamVfx", "DdRisingMotesVfx", "DdChainArcVfx",
                "DdSkyfallVfx", "SpawnChainArc(", "SkillSystem.SpawnVfx("
            })
            {
                Assert.DoesNotContain(legacy, body);
            }

            // Stage E2：形状映射表 + 统一入口；只留 cone/shield 门控与 chain/wall/beam 三个特例 case。
            Assert.Contains("PresentationPresetShapes.NormalizePreset(preset)", body);
            Assert.Contains("PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle", body);
            Assert.Contains("if (p == \"cone\" && !PresentationVfxGateRules.ShouldDrawCone(presentationKey, targeting)) return;", body);
            Assert.Contains("if (p == \"shield\" && !PresentationVfxGateRules.ShouldDrawShield(presentationKey, targeting)) return;", body);
            Assert.Contains("SpawnPresetCircleFlash(impactPos, radius, s, color);", body);
            Assert.Contains("SpawnPresetLineFlash(origin, fwd, length, s, color);", body);
            Assert.Contains("SpawnPresetConeFlash(origin, fwd, radius, angle, s, color);", body);
            Assert.Contains("SpawnPresetChain(origin, fwd, impactPos, radius, s, color);", body);
            Assert.Contains("SpawnPresetWall(origin, fwd, impactPos, s, hasObstacleHook, color);", body);
            Assert.Contains("SpawnPresetBeam(origin, fwd, impactPos, radius, length, s, directionalLine, color);", body);

            // 24 个 preset 不再各自一个 case：特例 switch 只允许 chain/wall/beam 三枚。
            foreach (string preset in PresentationResourceCatalog.VfxPresetNames)
            {
                if (preset == "chain" || preset == "wall" || preset == "beam") continue;
                Assert.DoesNotContain("case \"" + preset + "\":", body);
            }
            Assert.Equal(3, CountOf(body, "case \""));

            // 三入口与特例 helper 实际调 InstantRangeVfx 公开入口
            string circle = ExtractMethodBody(fx, "private static void SpawnPresetCircleFlash(Vector3 center, float radius, float s, Color color)");
            string line = ExtractMethodBody(fx, "private static void SpawnPresetLineFlash(Vector3 origin, Vector3 fwd, float length, float s, Color color)");
            string cone = ExtractMethodBody(fx, "private static void SpawnPresetConeFlash(Vector3 origin, Vector3 fwd, float radius, float angle, float s, Color color)");
            Assert.Contains("InstantRangeVfx.SpawnCircleFlash(center, PresetCircleRadius(radius, s), color);", circle);
            Assert.Contains("InstantRangeVfx.SpawnLineFlash(origin, fwd, PresetLineLength(length), PresetLineWidth(s), color);", line);
            Assert.Contains("InstantRangeVfx.SpawnConeFlash(origin, fwd, PresetConeRadius(radius, s), PresetConeAngle(angle), color);", cone);

            // 旧视觉类类体保留、公开 SpawnChainArc 保留（别处仍在用）
            Assert.Contains("public sealed class DdConeSweepVfx", fx);
            Assert.Contains("public sealed class DdSealVfx", fx);
            Assert.Contains("public sealed class DdLineStreakVfx", fx);
            Assert.Contains("public static void SpawnChainArc(Vector3 fromPos, Vector3 toPos, Color color, float duration = 0.35f)", fx);

            // [规格同步 · 尘拍板去掉旧线框余留] SpawnPresentationVfx 不再调 DdRangeLingerVfx.SpawnFor（改由法阵即闪/立体范围特效承担）
            string presentation = ExtractMethodBody(fx, "public static void SpawnPresentationVfx(");
            Assert.DoesNotContain("DdRangeLingerVfx", presentation);
        }

        [Fact]
        public void SpawnPresetMappings_UnifiedShapeFormulas_AndSpecialCases()
        {
            string fx = ReadStripped("src", "SoulSkillFx.cs");

            // 形状统一口径（每个形状只此一处）
            Assert.Contains("return Mathf.Clamp(radius, 2.4f, 10f) * (0.85f + 0.15f * s);",
                ExtractMethodBody(fx, "private static float PresetCircleRadius(float radius, float s)"));
            Assert.Contains("return Mathf.Clamp(length, 4f, 16f);",
                ExtractMethodBody(fx, "private static float PresetLineLength(float length)"));
            Assert.Contains("return Mathf.Clamp(0.45f * s, 0.25f, 1.2f);",
                ExtractMethodBody(fx, "private static float PresetLineWidth(float s)"));
            Assert.Contains("return Mathf.Clamp(radius, 3.2f, 8.5f) * (0.75f + 0.25f * s);",
                ExtractMethodBody(fx, "private static float PresetConeRadius(float radius, float s)"));
            Assert.Contains("return angle > 5f ? angle : 80f;",
                ExtractMethodBody(fx, "private static float PresetConeAngle(float angle)"));

            // 真特例值保留：chain 3 递减圆 / wall 侧向条带 / beam 方向线+落点圆
            string chain = ExtractMethodBody(fx, "private static void SpawnPresetChain(Vector3 origin, Vector3 fwd, Vector3 impactPos, float radius, float s, Color color)");
            Assert.Contains("Vector3 pos = Vector3.Lerp(arcStart, arcEnd, i / 2f);", chain);
            Assert.Contains("InstantRangeVfx.SpawnCircleFlash(pos, (2.4f - 0.8f * i) * s, color);", chain);

            string wall = ExtractMethodBody(fx, "private static void SpawnPresetWall(Vector3 origin, Vector3 fwd, Vector3 impactPos, float s, bool hasObstacleHook, Color color)");
            Assert.Contains("Vector3 wallDir = new Vector3(-fwd.z, 0f, fwd.x);", wall);
            Assert.Contains("float wallLength = (hasObstacleHook ? 3.2f : 2.8f) * s;", wall);
            Assert.Contains("InstantRangeVfx.SpawnLineFlash(wallPos, wallDir, wallLength, 1.2f * s, color);", wall);

            string beam = ExtractMethodBody(fx, "private static void SpawnPresetBeam(Vector3 origin, Vector3 fwd, Vector3 impactPos, float radius, float length, float s, bool directionalLine, Color color)");
            Assert.Contains("InstantRangeVfx.SpawnLineFlash(origin, fwd, Mathf.Clamp(length, 8f, 18f), 0.38f * s, color);", beam);
            Assert.Contains("InstantRangeVfx.SpawnCircleFlash(impactPos, Mathf.Clamp(radius * 0.75f, 2.5f, 7f), color);", beam);
        }

        [Fact]
        public void SelfCircle_SupportPreset_NoFlashSpawned_2026_12_22()
        {
            // [2026-12-22 尘拍板·去自身法阵闪] support → PresetShapeKind.SelfCircle 分支**不再生成任何特效**
            // （脚下地面法阵闪与脚底常驻魂环撞位置）；枚举/映射/skeleton_self 资源与低层入口保留（不清数据）。
            // support 的施放反应交由既有魂环浮起演出（SpiritRingFloat）。
            string fx = ReadStripped("src", "SoulSkillFx.cs");
            string body = ExtractMethodBody(fx, "public static void SpawnPresetVfx(");
            Assert.Contains("else if (shape == PresetShapeKind.SelfCircle)", body);
            string branch = SourceLockKit.ExtractBracedBlockAfter(body, "else if (shape == PresetShapeKind.SelfCircle)", "SelfCircle 分支体");
            Assert.Contains("return;", branch);
            // 负锁：分支体内零特效调用（无 Spawn*/InstantRangeVfx/Flash/参数换算）
            Assert.DoesNotContain("Spawn", branch);
            Assert.DoesNotContain("InstantRangeVfx", branch);
            Assert.DoesNotContain("Flash", branch);
            Assert.DoesNotContain("ZoneCircle", branch);
            Assert.DoesNotContain("SelfCircleRadius", branch);
            // 旧 helper 已删除（死代码不留守）；分支也不再引用它
            Assert.DoesNotContain("SpawnPresetSelfCircleFlash", fx);
            Assert.DoesNotContain("SpawnSelfCircleFlash", body);

            // 低层入口与资源保留不动（不清数据）：InstantRangeVfx.SpawnSelfCircleFlash 原样存在、仍经 kind="self" 进 ZoneCircleVfx
            string src = ReadStripped("src", "InstantRangeVfx.cs");
            string entry = ExtractMethodBody(src, "public static InstantRangeVfx SpawnSelfCircleFlash(Vector3 center, float radius, Color tint, string element)");
            Assert.Contains("if (!(radius > 0f)) return null;", entry);
            Assert.Contains("ZoneCircleVfx.Spawn(host.transform, radius, \"self\", element ?? \"\")", entry);
            Assert.Contains("_circle.SetTint(tint)", entry);
            Assert.Contains("InstantFlashStartScale", entry);
            Assert.Contains("InstantFlashStartAlpha", entry);
            Assert.DoesNotContain("catch", src);
            // 仍由 ZoneCircleVfx 的 kind=="zone" 门控日月："self" 进不了日月分支
            string zone = ReadStripped("src", "ZoneCircleVfx.cs");
            string zoneSpawn = ExtractMethodBody(zone, "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("string.Equals(kind, \"zone\"", zoneSpawn);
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
            int at = 0;
            while (true)
            {
                int found = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (found < 0) return count;
                count++;
                at = found + needle.Length;
            }
        }
    }
}
