using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // P2 波 · 片 2 · P2-7「落雨 / 落雷表现」——Core 纯规则（SkyfallRules）+ 源码锁（p2-wave-spec §5.6）。
    // 目录断言（19→23）在 PresentationResourceCatalogTests；本文件补造型族映射/节奏/件数/下落进度用例与锁。
    public sealed class SkyfallRulesTests
    {
        // ---------------- 行为用例 ----------------

        [Fact]
        public void SkyfallKindRoundTrip()
        {
            // preset 名 ↔ 造型族双向映射；大小写/首尾空白不敏感；未知名/空串 ⇒ None，绝不抛
            Assert.Equal(SkyfallKind.Rain, SkyfallRules.KindOf("rain"));
            Assert.Equal(SkyfallKind.Meteor, SkyfallRules.KindOf("meteor"));
            Assert.Equal(SkyfallKind.Bolt, SkyfallRules.KindOf("bolt"));
            Assert.Equal(SkyfallKind.ArrowRain, SkyfallRules.KindOf("arrow_rain"));
            Assert.Equal(SkyfallKind.Rain, SkyfallRules.KindOf("  RAIN "));
            Assert.Equal(SkyfallKind.None, SkyfallRules.KindOf(""));
            Assert.Equal(SkyfallKind.None, SkyfallRules.KindOf(null));
            Assert.Equal(SkyfallKind.None, SkyfallRules.KindOf("zone"));
            Assert.Equal(SkyfallKind.None, SkyfallRules.KindOf("drizzle"));

            Assert.Equal("rain", SkyfallRules.Wire(SkyfallKind.Rain));
            Assert.Equal("meteor", SkyfallRules.Wire(SkyfallKind.Meteor));
            Assert.Equal("bolt", SkyfallRules.Wire(SkyfallKind.Bolt));
            Assert.Equal("arrow_rain", SkyfallRules.Wire(SkyfallKind.ArrowRain));
            Assert.Equal("", SkyfallRules.Wire(SkyfallKind.None));
            Assert.Equal("", SkyfallRules.Wire((SkyfallKind)999));

            Assert.True(SkyfallRules.IsSkyfallPreset("meteor"));
            Assert.False(SkyfallRules.IsSkyfallPreset("zone"));
            Assert.False(SkyfallRules.IsSkyfallPreset(""));
        }

        [Fact]
        public void SkyfallIntervalFloor()
        {
            // 任何造型族的默认节拍都 >= 0.4s 地板；None 不排拍（0）
            Assert.True(SkyfallRules.IntervalOf(SkyfallKind.Rain) >= SkyfallRules.MinIntervalSeconds);
            Assert.True(SkyfallRules.IntervalOf(SkyfallKind.ArrowRain) >= SkyfallRules.MinIntervalSeconds);
            Assert.True(SkyfallRules.IntervalOf(SkyfallKind.Meteor) >= SkyfallRules.MinIntervalSeconds);
            Assert.True(SkyfallRules.IntervalOf(SkyfallKind.Bolt) >= SkyfallRules.MinIntervalSeconds);
            Assert.Equal(0f, SkyfallRules.IntervalOf(SkyfallKind.None));

            Assert.Equal(0.4f, SkyfallRules.ClampInterval(0.4f));
            Assert.Equal(0.4f, SkyfallRules.ClampInterval(0.1f));
            Assert.Equal(0.4f, SkyfallRules.ClampInterval(0f));
            Assert.Equal(0.4f, SkyfallRules.ClampInterval(-1f));
            Assert.Equal(0.4f, SkyfallRules.ClampInterval(float.NaN));
            Assert.Equal(5f, SkyfallRules.ClampInterval(5f));
        }

        [Fact]
        public void SkyfallCountOf_GwtRanges()
        {
            // GWT 口径（spec §5.2）：火雨 3~6 块 / 冰锥 4~8 根 / 落雷 1~2 道 / 箭雨 3~5 支；None = 0
            AssertInRange(SkyfallKind.Meteor, 3, 6);
            AssertInRange(SkyfallKind.Rain, 4, 8);
            AssertInRange(SkyfallKind.Bolt, 1, 2);
            AssertInRange(SkyfallKind.ArrowRain, 3, 5);
            Assert.Equal(0, SkyfallRules.CountOf(SkyfallKind.None, 123));
        }

        private static void AssertInRange(SkyfallKind kind, int lo, int hi)
        {
            for (int roll = -100; roll <= 100; roll++)
            {
                int n = SkyfallRules.CountOf(kind, roll);
                Assert.True(n >= lo && n <= hi,
                    "CountOf(" + kind + ", " + roll + ") = " + n + " 不在 [" + lo + ", " + hi + "]");
            }
        }

        [Fact]
        public void SkyfallFallDuration_OrderedAndPositive()
        {
            // 闪电最快、箭雨最慢；None 回落 0.5
            Assert.Equal(0.22f, SkyfallRules.FallDurationOf(SkyfallKind.Bolt));
            Assert.Equal(0.5f, SkyfallRules.FallDurationOf(SkyfallKind.Rain));
            Assert.Equal(0.55f, SkyfallRules.FallDurationOf(SkyfallKind.Meteor));
            Assert.Equal(0.65f, SkyfallRules.FallDurationOf(SkyfallKind.ArrowRain));
            Assert.Equal(0.5f, SkyfallRules.FallDurationOf(SkyfallKind.None));
        }

        [Fact]
        public void SkyfallProgressAt_Clamped()
        {
            Assert.Equal(0f, SkyfallRules.ProgressAt(0f, 1f));
            Assert.Equal(1f, SkyfallRules.ProgressAt(1f, 1f));
            Assert.Equal(1f, SkyfallRules.ProgressAt(2f, 1f));
            Assert.Equal(0f, SkyfallRules.ProgressAt(-1f, 1f));
            Assert.Equal(0f, SkyfallRules.ProgressAt(float.NaN, 1f));
            Assert.Equal(1f, SkyfallRules.ProgressAt(0.5f, 0f));   // fallSeconds<=0 ⇒ 已落地
        }

        [Fact]
        public void SkyfallSpawnHeight_InBounds()
        {
            for (int roll = -100; roll <= 100; roll++)
            {
                float h = SkyfallRules.SpawnHeightFor(roll);
                Assert.True(h >= SkyfallRules.SpawnHeightMin && h <= SkyfallRules.SpawnHeightMax,
                    "SpawnHeightFor(" + roll + ") = " + h + " 越界");
            }
        }

        // ---------------- 源码锁（p2-wave-spec §5.6 ①-③） ----------------

        [Fact]
        public void Lock_SkyfallSpawn_SingleCallSite()
        {
            // ① DdSkyfallVfx.Spawn( 调用 2 处：
            //   · 本地 DdPersistentZone.Init（P2-7 原单点）；
            //   · [规格同步 · Wave 1 #34] 远端领域重建 RemoteCastAreaRuntime（零协议改动，按同一 Core 单源判据
            //     SkyfallRules.KindOf(preset) 补周期天降）—— 两处吃同一份 SkyfallRules 单源，非第二套实现。
            // [规格同步 · 远端青蓝简化] 远端领域不再造周期天降（只画青蓝骨架+外圈），DdSkyfallVfx.Spawn
            // 现仅本地 DdPersistentZone.Init 一处；Burst 仍 0（预设走统一圆闪）。
            string allSrc = ReadAllSources();
            Assert.Equal(1, CountOccurrences(allSrc, "DdSkyfallVfx.Spawn("));
            Assert.Equal(0, CountOccurrences(allSrc, "DdSkyfallVfx.Burst("));
            foreach (string preset in new[] { "rain", "meteor", "bolt", "arrow_rain" })
            {
                Assert.Equal(PresetShapeKind.Circle, PresentationPresetShapes.ShapeOf(preset).Value);
            }
        }

        [Fact]
        public void Lock_PresetNames_OnlySwitchAndRules()
        {
            // ①b [规格同步 · Stage E2] 预设名不再散在 SoulSkillFx 的 24 个 case 里，
            // 四个天降名只出现在 Core 形状映射表（PresentationPresetShapes）与 SkyfallRules.PresetNames；
            // SoulSkillFx 不再有这些 case 标签，入口段与目录段也不得出现。
            string shapes = ReadSource("src", "Core", "PresentationPresetShapes.cs");
            foreach (string name in new[] { "rain", "meteor", "bolt", "arrow_rain" })
            {
                Assert.Contains("\"" + name + "\"", shapes);
            }

            string fx = ReadSource("src", "SoulSkillFx.cs");
            string sw = SpanBetween(fx, "public static void SpawnPresetVfx", "public static void SpawnChainArc");
            Assert.Equal(0, CountOccurrences(sw, "case \"rain\":"));
            Assert.Equal(0, CountOccurrences(sw, "case \"meteor\":"));
            Assert.Equal(0, CountOccurrences(sw, "case \"bolt\":"));
            Assert.Equal(0, CountOccurrences(sw, "case \"arrow_rain\":"));

            string entry = SpanBetween(fx, "public static void SpawnPresentationVfx", "public static void SpawnPresetVfx");
            Assert.Equal(0, CountOccurrences(entry, "\"rain\""));
            Assert.Equal(0, CountOccurrences(entry, "\"meteor\""));
            Assert.Equal(0, CountOccurrences(entry, "\"bolt\""));
            Assert.Equal(0, CountOccurrences(entry, "\"arrow_rain\""));

            string catalog = ReadSource("src", "Core", "PresentationResourceCatalog.cs");
            // 目录文件只负责拼接顺序（真源 SkyfallRules.PresetNames）；不得出现任何预设 case 标签
            Assert.Equal(0, CountOccurrences(catalog, "case \"rain\":"));
            Assert.Equal(0, CountOccurrences(catalog, "case \"meteor\":"));
            Assert.Equal(0, CountOccurrences(catalog, "case \"bolt\":"));
            Assert.Equal(0, CountOccurrences(catalog, "case \"arrow_rain\":"));
        }

        [Fact]
        public void Lock_SpawnSwitch_CoversAllCatalogNames()
        {
            // [规格同步 · Stage E2] 收敛后不再要求 SoulSkillFx 有 24 个 case：
            // 完备性由 Core 映射表保证（每个目录名都有形状），SpawnPresetVfx 统一经 ShapeOf 分流。
            foreach (string name in PresentationResourceCatalog.VfxPresetNames)
            {
                Assert.True(PresentationPresetShapes.ShapeOf(name).HasValue, "preset 缺形状映射：" + name);
            }
            Assert.Equal(PresentationResourceCatalog.VfxPresetNames.Count, PresentationPresetShapes.MappedPresets.Count);
            string fx = ReadSource("src", "SoulSkillFx.cs");
            string sw = SpanBetween(fx, "public static void SpawnPresetVfx", "public static void SpawnChainArc");
            Assert.Contains("PresentationPresetShapes.ShapeOf(p)", sw);
        }

        [Fact]
        public void Lock_SkyfallMaterialDestroyPaired_AndNoDamage()
        {
            string vfx = ReadSource("src", "RangeVfx.cs");
            string skySpan = SpanBetween(vfx, "class DdSkyfallPiece", "class DdRangeLingerVfx");

            // ② GetGlowMaterial( 与材质释放 Destroy(_mat) 配对计数相等（材质纪律，仿 BuffHaloRuntime；
            // 件本身的自毁 Destroy(gameObject) 不算材质释放，不计入配对）
            int glow = CountOccurrences(skySpan, "GetGlowMaterial(");
            int matDestroy = CountOccurrences(skySpan, "Destroy(_mat)");
            Assert.True(glow >= 1, "天降件里应有 GetGlowMaterial 调用");
            Assert.Equal(glow, matDestroy);

            // ③ 天降件内 Damage( 计数 0（禁伤害；纯视觉红线）
            Assert.Equal(0, CountOccurrences(skySpan, "Damage("));
        }

        // ---------------- 助手 ----------------

        private static string SpanBetween(string text, string startMarker, string endMarker)
        {
            int s = text.IndexOf(startMarker, StringComparison.Ordinal);
            int e = text.IndexOf(endMarker, s + startMarker.Length, StringComparison.Ordinal);
            Assert.True(s >= 0 && e > s, "切片标记找不到：" + startMarker + " / " + endMarker);
            return text.Substring(s, e - s);
        }

        private static string ReadAllSources()
        {
            var sb = new StringBuilder();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                sb.Append(File.ReadAllText(file)).Append('\n');
            }
            return sb.ToString();
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
