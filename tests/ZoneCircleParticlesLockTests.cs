using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 旋转法阵 Slice 4a · 飘落粒子层 + cfg 开关源码锁：
    ///   ① 零 catch / 不用 Unity ParticleSystem；② OnDestroy 释放实例材质 + 活动账本出表；
    ///   ③ Update/Respawn/ApplyQuota 零分配；④ 无独立 TTL；⑤ SetShown 存在且只切 renderer.enabled；
    ///   ⑥ 配额走 Core 单源 + 本类自己的静态活动账本（不动 DdPersistentZone.s_live）；
    ///   ⑦ 仅领域（!_triggerOnEnter）挂粒子 + 同一份 suspended 驱动显隐；
    ///   ⑧ cfg 默认开 + BindLocal + 本地化映射 + 配置说明文档行。
    /// </summary>
    public sealed class ZoneCircleParticlesLockTests
    {
        private const string ParticlesFile = "ZoneCircleParticles.cs";
        private const string ComponentsFile = "SkillPrimitiveComponents.cs";

        // ---------------- ① 零 catch + 不用 ParticleSystem ----------------

        [Fact]
        public void SourceLock01_ParticlesHaveNoCatchAndNoUnityParticleSystem()
        {
            string text = ReadStripped(ParticlesFile);
            Assert.False(string.IsNullOrEmpty(text));
            Assert.DoesNotContain("catch", text);
            Assert.DoesNotContain("ParticleSystem", text);
            Assert.DoesNotContain("AddComponent<ParticleSystem>", text);
        }

        // ---------------- ② OnDestroy 释放实例材质 + 出活动账本 ----------------

        [Fact]
        public void SourceLock02_OnDestroyReleasesMaterialAndLeavesLedger()
        {
            string text = ReadStripped(ParticlesFile);
            string onDestroy = SourceLockKit.ExtractMethodBody(text, "void OnDestroy()");
            Assert.Contains("s_live.Remove(this);", onDestroy);
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("_mat = null", onDestroy);
            // 全文件唯一 Destroy 调用 = OnDestroy 里释放实例材质（没有别的销毁；剔除 OnDestroy( 方法名自身）
            Assert.Equal(1, CountOf(text, "Destroy(") - CountOf(text, "OnDestroy("));
        }

        // ---------------- ③ Update 零分配（不 new 数组/对象/List，不 foreach） ----------------

        [Fact]
        public void SourceLock03_UpdateAndHelpersDoNotAllocate()
        {
            string text = ReadStripped(ParticlesFile);
            string update = SourceLockKit.ExtractMethodBody(text, "void Update()");
            Assert.DoesNotContain("new ", update);
            Assert.DoesNotContain("foreach", update);
            Assert.DoesNotContain("AddComponent", update);
            Assert.DoesNotContain("Instantiate", update);

            string respawn = SourceLockKit.ExtractMethodBody(text, "private void Respawn(int i)");
            Assert.DoesNotContain("new ", respawn);
            Assert.DoesNotContain("new float[", respawn);
            Assert.DoesNotContain("new Transform[", respawn);

            string applyQuota = SourceLockKit.ExtractMethodBody(text, "private void ApplyQuota(int quota)");
            Assert.DoesNotContain("new ", applyQuota);
            Assert.DoesNotContain("foreach", applyQuota);
        }

        // ---------------- ④ 无独立 TTL（宿主销毁即亡） ----------------

        [Fact]
        public void SourceLock04_NoIndependentTtl()
        {
            string text = ReadStripped(ParticlesFile);
            Assert.DoesNotContain("expireAt", text);
            Assert.DoesNotContain("Invoke(", text);
            Assert.DoesNotContain("Coroutine", text);
            Assert.DoesNotContain("Destroy(gameObject", text);
        }

        // ---------------- ⑤ SetShown 存在且只切 renderer.enabled ----------------

        [Fact]
        public void SourceLock05_SetShownTogglesRendererEnabledOnly()
        {
            string text = ReadStripped(ParticlesFile);
            string setShown = SourceLockKit.ExtractMethodBody(text, "public void SetShown(bool shown)");
            Assert.Contains("_shown = shown;", setShown);
            Assert.Contains("_renderers[i].enabled = on", setShown);
            Assert.DoesNotContain("SetActive", setShown);
            Assert.Contains("public bool ProbeShown", text);
            Assert.Contains("public int ProbeActiveQuota", text);
        }

        // ---------------- ⑥ 配额走 Core 单源 + 本类自己的静态账本 ----------------

        [Fact]
        public void SourceLock06_QuotaUsesCoreSingleSourceAndOwnLedger()
        {
            string text = ReadStripped(ParticlesFile);
            Assert.Contains("ZoneCircleRules.PerZoneParticleCount(s_live.Count)", text);
            Assert.Contains("private static readonly List<ZoneCircleParticles> s_live", text);
            Assert.Contains("s_live.Add(c);", text);
            // 不动 DdPersistentZone.s_live / 不依赖 DdPersistentZone
            Assert.DoesNotContain("DdPersistentZone", text);
            // 生成/回收全部复用同一份共享网格与贴图
            Assert.Contains("SoulRingVisual.GetUnitDiscMesh()", text);
            Assert.Contains("ZoneCircleTextureLibrary.GetParticleDotTexture()", text);
            Assert.Contains("SoulRingVisual.CreateTintedDiscMaterial(", text);
        }

        // ---------------- ⑦ 仅领域挂粒子 + 挂起联动（同一份 suspended） ----------------

        [Fact]
        public void SourceLock07_ParticlesOnlyForZone_AndSharedSuspendedBool()
        {
            string zone = ZoneClassBody();
            Assert.Contains("private ZoneCircleParticles _particles;", zone);
            string init = SourceLockKit.ExtractMethodBody(zone, "private void Init(");
            Assert.Contains("if (!_triggerOnEnter && SkillGovernanceConfig.ZoneCircleParticlesVisible())", init);
            // [规格同步 · 设计 §3.5] 粒子 tint = 元素色单源（与法阵同色），不再是表现色 _vfxColor
            Assert.Contains("_particles = ZoneCircleParticles.Spawn(transform, _radius, SkillProjectiles.ElementColor(zoneElement));", init);
            Assert.DoesNotContain("ZoneCircleParticles.Spawn(transform, _radius, _vfxColor)", init);
            Assert.Equal(1, CountOf(zone, "ZoneCircleParticles.Spawn("));

            string update = SourceLockKit.ExtractMethodBody(zone, "void Update()");
            Assert.Contains("if (_particles != null) _particles.SetShown(!suspended);", update);
            Assert.Equal(1, CountOf(update, "DdEntityLifecycleRules.ShouldSuspend("));
            Assert.Equal(1, CountOf(update, "CasterDistanceMeters()"));
            // 顺序：声明 suspended → 边界 → 法阵 → 粒子 → 挂起早退
            int decl = update.IndexOf("bool suspended =", StringComparison.Ordinal);
            int visible = update.IndexOf("SetBoundaryVisible(!suspended)", StringComparison.Ordinal);
            int circle = update.IndexOf("_circle.SetShown(!suspended)", StringComparison.Ordinal);
            int particles = update.IndexOf("_particles.SetShown(!suspended)", StringComparison.Ordinal);
            int earlyReturn = update.IndexOf("if (suspended)", StringComparison.Ordinal);
            Assert.True(decl < visible && visible < circle && circle < particles && particles < earlyReturn,
                "同一 suspended 顺序应为：声明 → 边界 → 法阵 → 粒子 → 挂起早退");

            // 粒子光点贴图缓存入口
            string texLib = ReadStripped("ZoneCircleTextureLibrary.cs");
            Assert.Contains("public static Texture2D GetParticleDotTexture()", texLib);
            Assert.Contains("BuildParticleDotTexture()", texLib);
            Assert.DoesNotContain("catch", texLib);
        }

        // ---------------- ⑧ cfg 开关：默认开 + BindLocal + 映射 + 配置说明 ----------------

        [Fact]
        public void SourceLock08_ParticlesCfgDefaultsTrue_BoundLocal_MappedAndDocumented()
        {
            Assert.True(RangeVfxBudgetRules.DefaultParticlesEnabled);
            Assert.Equal("范围可视化", RangeVfxBudgetRules.CfgSection);

            string gov = ReadStripped("SkillGovernanceConfig.cs");
            Assert.Contains("public static ConfigEntry<bool> CfgZoneCircleParticles;", gov);
            Assert.Contains("public static bool ZoneCircleParticlesVisible()", gov);
            Assert.Contains("CfgZoneCircleParticles == null ? RangeVfxBudgetRules.DefaultParticlesEnabled : CfgZoneCircleParticles.Value", gov);

            string plugin = ReadStripped("DouluoDalu.cs");
            Assert.Contains("SkillGovernanceConfig.CfgZoneCircleParticles = BindLocal(\"范围可视化\", \"领域法阵粒子\", RangeVfxBudgetRules.DefaultParticlesEnabled,", plugin);
            Assert.DoesNotContain("BindRule(\"范围可视化\", \"领域法阵粒子\"", plugin);

            bool mapped = false;
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (mapping.NewSection == "范围可视化" && mapping.NewKey == "领域法阵粒子")
                {
                    mapped = true;
                    Assert.False(string.IsNullOrEmpty(mapping.OldSection));
                    Assert.False(string.IsNullOrEmpty(mapping.OldKey));
                }
            }
            Assert.True(mapped, "本地化映射表缺少 [范围可视化] 领域法阵粒子");

            string doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "配置说明.md"), Encoding.UTF8).Replace("\r\n", "\n");
            Assert.Contains("| 领域法阵粒子 | true |", doc);
            Assert.DoesNotContain("纯本地，朋友看不到你的圈", doc);
        }

        // ---------------- 辅助 ----------------

        private static string ZoneClassBody()
        {
            string src = ReadStripped(ComponentsFile);
            int start = src.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 DdPersistentZone");
            int end = src.IndexOf("public static class SkillDashSweep", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 DdPersistentZone 的类尾锚点");
            return src.Substring(start, end - start);
        }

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
