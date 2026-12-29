using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Slice 13 瞬时范围「法阵即闪」源码锁（xUnit 不引用 Unity 程序集）：
    /// ① 零 catch / OnDestroy 释放线扇材质与网格 ② 仅本地玩家 + 仅 Instant（排除引导/响应式）
    /// ③ 几何单源 RangeGeometryRules.Build 且不重算不钳制 ④ 圆复用领域骨架 kind="instant"（无日月/粒子/边界）
    /// ⑤ 线/扇带 UV 网格 + skeleton_line/skeleton_cone 贴图 ⑥ 动画常量走 ZoneCircleRules、Update 零堆分配、
    /// 圆淡出走 BeginFade、宿主超时自毁 ⑦ SkillPrimitiveRunner Instant 分支唯一挂点且不触及其他 delivery。
    /// </summary>
    public sealed class InstantRangeVfxLockTests
    {
        private const string VfxFile = "InstantRangeVfx.cs";
        private const string RunnerFile = "SkillPrimitiveRunner.cs";

        [Fact]
        public void SourceLock01_NoCatch_AndOnDestroyReleasesMaterialAndMesh()
        {
            string src = ReadStripped("src", VfxFile);
            Assert.False(string.IsNullOrEmpty(src));
            Assert.DoesNotContain("catch", src);

            string onDestroy = SourceLockKit.ExtractMethodBody(src, "private void OnDestroy()");
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("Destroy(_mesh)", onDestroy);
            Assert.Contains("_mat = null", onDestroy);
            Assert.Contains("_mesh = null", onDestroy);
        }

        [Fact]
        public void SourceLock02_OnlyLocalPlayer_OnlyInstant_NeverChannelOrReactive()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)");
            Assert.Contains("ctx.Caster != Player.m_localPlayer", spawn);
            Assert.Contains("ctx.Plan.Delivery.Kind != SkillDelivery.Instant", spawn);
            Assert.Contains("ctx.Plan.Delivery.IsChannel", spawn);
            Assert.Contains("ctx.Plan.Delivery.IsReactive", spawn);
            // 不触发其他 delivery（领域/陷阱/引导全不走本组件）
            Assert.DoesNotContain("PersistentZone", spawn);
            Assert.DoesNotContain("ChannelHold", spawn);
        }

        [Fact]
        public void SourceLock03_HookOnlyInInstantBranch_OfSkillPrimitiveRunner()
        {
            string runner = ReadStripped("src", RunnerFile);
            Assert.Equal(1, CountOf(runner, "InstantRangeVfx.Spawn(ctx, impactCenter)"));
            string branch = CaseBody(runner, "case SkillDelivery.Instant:");
            int execAt = branch.IndexOf("SkillPayloadExecutor.ExecutePayloads(", StringComparison.Ordinal);
            int spawnAt = branch.IndexOf("InstantRangeVfx.Spawn(ctx, impactCenter);", StringComparison.Ordinal);
            Assert.True(execAt >= 0 && spawnAt > execAt, "InstantRangeVfx.Spawn 必须落在 Instant 分支内且在范围结算之后");
            // 不落在 PersistentZone / ChannelHold 分支里
            foreach (string other in new[] { "case SkillDelivery.PersistentZone:", "case SkillDelivery.ChannelHold:" })
            {
                string otherBranch = CaseBody(runner, other);
                Assert.DoesNotContain("InstantRangeVfx", otherBranch);
            }
        }

        [Fact]
        public void SourceLock04_GeometryFromSingleSource_NoRecomputeNoClamp()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)");
            Assert.Contains("RangeGeometryRules.Build(", spawn);
            Assert.Contains("ctx.Plan.Targeting", spawn);
            Assert.Contains("ctx.RadiusMultiplier", spawn);
            Assert.Contains("ZoneCircleRules.InstantSkeletonKind(shape.Kind)", spawn);
            Assert.Contains("shape.Radius", spawn);
            Assert.Contains("shape.Length", spawn);
            Assert.Contains("shape.Width", spawn);
            Assert.Contains("shape.Range", spawn);
            Assert.Contains("shape.AngleDeg", spawn);
            // 颜色单源 + 元素词单源推断（不建第二份色表）
            Assert.Contains("SkillProjectiles.ElementColor(element)", spawn);
            Assert.Contains("SoulSkillFx.InferElementFromPlan(ctx.Plan)", spawn);
            Assert.Equal(1, CountOf(src, "ElementColor("));
            Assert.DoesNotContain("new Color(1f,", src);
            // 不重算不钳制
            Assert.DoesNotContain("Mathf.Clamp", src);
            Assert.DoesNotContain("RadiusMultiplier *", src);
        }

        [Fact]
        public void SourceLock05_CircleReusesZoneSkeleton_NoSunMoonParticlesOrBoundary()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)");
            // [规格同步 · Stage E] 三形状公共入口抽出后，Spawn 转调 SpawnCircleFlash；
            // 圆仍走 ZoneCircleVfx kind="instant"（在共享圆入口里）。锁的意图（圆复用骨架、无日月/粒子/外圈）不变。
            Assert.Contains("return SpawnCircleFlash(center, shape.Radius, elementColor, element);", spawn);
            string circleHelper = SourceLockKit.ExtractMethodBody(src,
                "private static InstantRangeVfx SpawnCircleFlash(Vector3 center, float radius, Color tint, string element)");
            Assert.Contains("ZoneCircleVfx.Spawn(host.transform, radius, \"instant\", element ?? \"\")", circleHelper);
            Assert.Contains("_circle.SetTint(tint)", circleHelper);
            // 无粒子、无外圈边界、无超载爆炸（均属领域/陷阱枝）
            Assert.DoesNotContain("ZoneCircleParticles", src);
            Assert.DoesNotContain("DdZoneBoundaryVfx", src);
            Assert.DoesNotContain("BeginOverloadBurst", src);
            Assert.DoesNotContain("ProbeHasSunMoon", src);
            // 复用骨架仍由 ZoneCircleVfx 的 kind=="zone" 门控日月：instant 不进入日月分支
            string zone = ReadStripped("src", "ZoneCircleVfx.cs");
            string zoneSpawn = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("string.Equals(kind, \"zone\"", zoneSpawn);
        }

        [Fact]
        public void SourceLock06_LineAndConeMeshesHaveUv_AndCorrectTextures()
        {
            string src = ReadStripped("src", VfxFile);
            string spawn = SourceLockKit.ExtractMethodBody(src,
                "public static InstantRangeVfx Spawn(SkillExecutionContext ctx, Vector3 impactCenter)");
            // [规格同步 · Stage E] 线/扇网格与贴图抽取到公共入口 SpawnLineOrCone；Spawn 只传 Shape 字段。
            Assert.Contains("return SpawnLineFlash(origin, forward, shape.Length, shape.Width, elementColor);", spawn);
            Assert.Contains("return SpawnConeFlash(origin, forward, shape.Range, shape.AngleDeg, elementColor);", spawn);
            string lineCone = SourceLockKit.ExtractMethodBody(src,
                "private static InstantRangeVfx SpawnLineOrCone(Vector3 origin, Vector3 direction, AimShapeKind shapeKind,");
            Assert.Contains("ZoneCircleRules.SkeletonLineKey", lineCone);
            Assert.Contains("ZoneCircleRules.SkeletonConeKey", lineCone);
            Assert.Contains("ZoneCircleTextureLibrary.GetVfxTexture(texKey)", lineCone);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(baseTint, tex)", lineCone);

            string line = SourceLockKit.ExtractMethodBody(src, "private static Mesh BuildLineMesh()");
            Assert.Contains("mesh.uv = new[]", line);
            Assert.Contains("new Vector2(0f, LineUvVMin)", line);
            Assert.Contains("new Vector2(1f, LineUvVMax)", line);
            Assert.Contains("new Vector3(-0.5f, 0f, 0f)", line);
            Assert.Contains("new Vector3(-0.5f, 0f, 1f)", line);
            // 沿长度 U=0..1（起点 z=0、终点 z=1），V 取横带区让纹样填满宽度
            Assert.Equal(1, CountOf(line, "new Mesh()"));

            string cone = SourceLockKit.ExtractMethodBody(src, "private static Mesh BuildConeMesh(float angleDeg)");
            Assert.Contains("mesh.uv = uvs", cone);
            Assert.Contains("vertices[0] = new Vector3(0f, 0f, 0f)", cone);
            Assert.Contains("uvs[0] = new Vector2(ConeUvCenterU, ConeUvVMin)", cone);
            Assert.Contains("Mathf.Sin(theta)", cone);
            Assert.Contains("Mathf.Cos(theta)", cone);
            Assert.Contains("ConeUvUMin", cone);
            Assert.Contains("ConeUvUMax", cone);
            Assert.Contains("ConeUvVMax", cone);
            Assert.Equal(1, CountOf(cone, "new Mesh()"));
            Assert.Equal(2, CountOf(src, "new Mesh()"));
        }

        [Fact]
        public void SourceLock07_AnimationUsesZoneCircleRulesConstants_ZeroAlloc_AndSelfDestroys()
        {
            string src = ReadStripped("src", VfxFile);
            string update = SourceLockKit.ExtractMethodBody(src, "void Update()");
            Assert.Contains("Time.deltaTime", update);
            Assert.Contains("ZoneCircleRules.InstantFlashInSeconds", update);
            Assert.Contains("ZoneCircleRules.InstantFlashHoldSeconds", update);
            Assert.Contains("ZoneCircleRules.InstantLineExpandSeconds", update);
            Assert.Contains("ZoneCircleRules.InstantFlashStartScale", update);
            Assert.Contains("ZoneCircleRules.InstantFlashStartAlpha", update);
            Assert.Contains("ZoneCircleRules.FadeOutSeconds", update);
            Assert.Contains("_circle.BeginFade()", update);
            Assert.Contains("Destroy(gameObject)", update);
            // 无延时自毁 / 无协程 / 无 Invoke
            Assert.DoesNotContain("Destroy(gameObject,", src);
            Assert.DoesNotContain("Invoke(", src);
            Assert.DoesNotContain("Coroutine", src);
            Assert.Equal(1, CountOf(src, "Destroy(gameObject)"));

            // Update / ApplyNonCircle 零堆分配（无 new 资源/对象）
            foreach (string body in new[]
            {
                update,
                SourceLockKit.ExtractMethodBody(src, "private void ApplyNonCircle(float reveal, float alpha)")
            })
            {
                Assert.DoesNotContain("new Mesh", body);
                Assert.DoesNotContain("new Material", body);
                Assert.DoesNotContain("new GameObject", body);
                Assert.DoesNotContain("new Texture", body);
                Assert.DoesNotContain("new Color", body);
                Assert.DoesNotContain("new List", body);
                Assert.DoesNotContain("AddComponent", body);
                Assert.DoesNotContain("Instantiate", body);
            }

            // 线展开 0→1、圆/扇 0.15→1 的画法都在 Update 里消费单源常量
            Assert.Contains("AimShapeKind.Line", update);
            Assert.Contains("Mathf.Lerp(", update);
            // ApplyNonCircle 只吃传入的 baseWidth / baseLengthOrRadius，不重算形状
            string apply = SourceLockKit.ExtractMethodBody(src, "private void ApplyNonCircle(float reveal, float alpha)");
            Assert.Contains("_baseWidth", apply);
            Assert.Contains("_baseLengthOrRadius", apply);
            Assert.Contains("ProcAssets.SetMaterialColor(_mat, c)", apply);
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

        private static string CaseBody(string text, string caseLabel)
        {
            int at = text.IndexOf(caseLabel, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到 case 标签：" + caseLabel);
            int brk = text.IndexOf("break;", at, StringComparison.Ordinal);
            Assert.True(brk > at, "case 标签后找不到 break;：" + caseLabel);
            return text.Substring(at, brk - at);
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
