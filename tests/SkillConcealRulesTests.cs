using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // P2 波 · 片 2 · P2-1「隐形 / 烟幕遮蔽」——Core 纯规则 10 例 + 六条源码锁（p2-wave-spec §1.6）。
    // 规则单源 = SkillConcealRules（零 Unity、零宿主依赖）；宿主的 ZDO 读写与 Harmony 补丁由源码锁钉住。
    public sealed class SkillConcealRulesTests
    {
        // ---------------- 行为用例（10） ----------------

        [Fact]
        public void BlocksSight_OutsideObserverFalse()
        {
            // 观察者在圆外 ⇒ 看不见（BlocksSight = true）
            Assert.True(SkillConcealRules.BlocksSight(10f, 0f, 0f, 0f, 5f));
            Assert.True(SkillConcealRules.BlocksSight(0f, 10f, 0f, 0f, 5f));
        }

        [Fact]
        public void BlocksSight_InsideObserverTrue()
        {
            // 观察者在圆内 ⇒ 看得见（幕内互见，T4；不做绝对隐身）
            Assert.False(SkillConcealRules.BlocksSight(0f, 0f, 0f, 0f, 5f));
            Assert.False(SkillConcealRules.BlocksSight(3f, 4f, 0f, 0f, 5f));   // 距离恰为 5，圆周算内
        }

        [Fact]
        public void BlocksSight_RadiusEdgeCountsInside()
        {
            // 圆周上（dx²+dz² == r²）算内（防边界抖动，与 T4 同向）
            Assert.False(SkillConcealRules.BlocksSight(5f, 0f, 0f, 0f, 5f));
            Assert.False(SkillConcealRules.BlocksSight(3f, 4f, 0f, 0f, 5f));
            // 绝对隐形（radius<=0）无面积概念 ⇒ BlocksSight 恒 false（那是 GetStealthFactor 的活）
            Assert.False(SkillConcealRules.BlocksSight(0f, 0f, 0f, 0f, 0f));
            Assert.False(SkillConcealRules.BlocksSight(0f, 0f, 0f, 0f, -1f));
        }

        [Fact]
        public void IsAbsolute_ZeroAndNegative()
        {
            Assert.True(SkillConcealRules.IsAbsolute(0f));
            Assert.True(SkillConcealRules.IsAbsolute(-2f));
            Assert.False(SkillConcealRules.IsAbsolute(0.01f));
        }

        [Fact]
        public void ResolveSelf_StealthWinsOverSmoke()
        {
            // 隐形优先于自己造的幕（更强语义：任何距离不可见）；结果必须是绝对隐形态（radius=0）
            var own = new List<ConcealCircle>
            {
                new ConcealCircle(0f, 0f, 5f, 100f)
            };
            ConcealSelfState st = SkillConcealRules.ResolveSelf(true, 0f, 0f, 10f, 1.5f, own, null);
            Assert.True(st.Concealed);
            Assert.True(st.IsAbsolute);
            Assert.Equal(0f, st.Radius);
            Assert.Equal(11.5f, st.UntilAt, 3);
        }

        [Fact]
        public void ResolveSelf_AdoptsContainingCircle()
        {
            // 自己在幕内 ⇒ 抄 (x,z,r) 并刷新租约（发布端采用自己的域）
            var own = new List<ConcealCircle>
            {
                new ConcealCircle(10f, 10f, 4f, 100f)
            };
            ConcealSelfState st = SkillConcealRules.ResolveSelf(false, 8f, 8f, 10f, 1.5f, own, null);
            Assert.True(st.Concealed);
            Assert.False(st.IsAbsolute);
            Assert.Equal(10f, st.Cx);
            Assert.Equal(10f, st.Cz);
            Assert.Equal(4f, st.Radius);
            Assert.Equal(11.5f, st.UntilAt, 3);
        }

        [Fact]
        public void ResolveSelf_OutsideAll_Clears()
        {
            // 无隐形、无包含我的圆 ⇒ 立即清（until=0，不留残影，T5 离开幕即恢复）
            var own = new List<ConcealCircle>
            {
                new ConcealCircle(10f, 10f, 2f, 100f)   // 不含 (0,0)
            };
            ConcealSelfState st = SkillConcealRules.ResolveSelf(false, 0f, 0f, 10f, 1.5f, own, null);
            Assert.False(st.Concealed);
            Assert.Equal(0f, st.UntilAt);
        }

        [Fact]
        public void Adoption_SelfSustains_AfterCasterLeaves()
        {
            // T10：幕主离开后，只要还有人在幕内并再发布，别人就能从队友 ZDO 采纳到同一个圆
            var peers = new List<ConcealCircle>
            {
                new ConcealCircle(5f, 5f, 6f, 100f)
            };
            ConcealSelfState st = SkillConcealRules.ResolveSelf(false, 5f, 5f, 90f, 1.5f, null, peers);
            Assert.True(st.Concealed);
            Assert.Equal(5f, st.Cx);
            Assert.Equal(5f, st.Cz);
            Assert.Equal(6f, st.Radius);
        }

        [Fact]
        public void Lease_ExpiresAfter1_5s()
        {
            // 右开区间：now == UntilAt 即失效（与「到点即灭」同口径）；租约 1.5s 由发布端常量提供
            Assert.True(SkillConcealRules.IsLeaseActive(11.5f, 10f));
            Assert.False(SkillConcealRules.IsLeaseActive(10f, 10f));
            Assert.False(SkillConcealRules.IsLeaseActive(9.9f, 10f));

            // 过期圆不被采用（T7 脏值自失效）
            var own = new List<ConcealCircle>
            {
                new ConcealCircle(0f, 0f, 5f, 10f)   // now=10 已到期
            };
            ConcealSelfState st = SkillConcealRules.ResolveSelf(false, 0f, 0f, 10f, 1.5f, own, null);
            Assert.False(st.Concealed);
        }

        [Fact]
        public void FlagAndKeyNames_NoLegacyW06Prefix()
        {
            string[] names =
            {
                SkillConcealRules.FlagStealth, SkillConcealRules.FlagSmokeConceal,
                SkillConcealRules.KeyUntil, SkillConcealRules.KeyCx,
                SkillConcealRules.KeyCz, SkillConcealRules.KeyRadius
            };
            foreach (string n in names)
            {
                Assert.False(string.IsNullOrEmpty(n));
                Assert.DoesNotContain("w06_", n, StringComparison.Ordinal);
            }
        }

        // ---------------- 源码锁（p2-wave-spec §1.6 ①-⑥） ----------------

        [Fact]
        public void Lock_PatchSurfaces_OneEach()
        {
            string allSrc = ReadAllSources();

            // ① Player.GetStealthFactor 的 Harmony Postfix 1 处
            Assert.Equal(1, CountOccurrences(allSrc, "[HarmonyPatch(typeof(Player), \"GetStealthFactor\")]"));
            // ② Character.GetNoiseRange 的 Postfix 1 处
            Assert.Equal(1, CountOccurrences(allSrc, "[HarmonyPatch(typeof(Character), \"GetNoiseRange\")]"));
            // ③ 静态 CanSeeTarget(Transform…) 补丁 1 处（实例重载内部转调它 ⇒ 一处覆盖两条路径）
            Assert.Equal(1, CountOccurrences(allSrc,
                "new Type[] { typeof(Transform), typeof(Vector3), typeof(float), typeof(float), typeof(bool), typeof(bool), typeof(Character) }"));
        }

        [Fact]
        public void Lock_ZdoKeyLiterals_OnlyInRulesFile()
        {
            // ④ dd_conceal_ 字面量只在 SkillConcealRules.cs（宿主一律引常量）
            var sb = new StringBuilder();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name == "SkillConcealRules.cs") continue;
                sb.Append(File.ReadAllText(file)).Append('\n');
            }
            Assert.Equal(0, CountOccurrences(sb.ToString(), "dd_conceal_"));

            string rules = ReadSource("src", "Core", "SkillConcealRules.cs");
            Assert.Equal(4, CountOccurrences(rules, "\"dd_conceal_"));
        }

        [Fact]
        public void Lock_PeekFlag_SingleDefinition()
        {
            // ⑤ PeekFlag( 定义 1 处（宿主 SkillPrimitiveRunner；只读查询，不删条目）
            string allSrc = ReadAllSources();
            Assert.Equal(1, CountOccurrences(allSrc, "public static bool PeekFlag("));
        }

        [Fact]
        public void Lock_Runtime_NoHardcodedCadenceLiterals()
        {
            // ⑥ SkillConcealRuntime.cs 内 1.5f / 0.5f 计数 0（常量单源在 SkillConcealRules）
            string runtime = ReadSource("src", "SkillConcealRuntime.cs");
            Assert.Equal(0, CountOccurrences(runtime, "1.5f"));
            Assert.Equal(0, CountOccurrences(runtime, "0.5f"));
            Assert.True(CountOccurrences(runtime, "SkillConcealRules.LeaseSeconds") >= 1);
            Assert.True(CountOccurrences(runtime, "SkillConcealRules.PublishIntervalSeconds") >= 1);
        }

        // ---------------- 助手 ----------------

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
