using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机同步修复批（G-4 attack_slow / G-5 slow / G-1 stun）· Core 纯函数与键名单源：`EnemyDebuffSyncRules`。
    ///
    /// 口径：5 个 ZDO 键的字面量**只**在 <c>src/Core/EnemyDebuffSyncRules.cs</c> 出现一次（src 其它文件 0 处裸字面量）；
    /// 读点合并（本端优先 → ZDO 兜底取大）与到期判定（fail-closed）都是纯函数，宿主只喂数据不各写一份。
    /// 规格 = .scratch/mp-coop-sync-fix/design/spec.md §5.1（1-11 条）。
    /// </summary>
    public sealed class EnemyDebuffSyncRulesTests
    {
        // ============================================================================================
        // ① 键名常量逐字 + 字面量单源
        // ============================================================================================

        [Fact]
        public void Keys_AreExactLiterals_AndSoleLiteralHome()
        {
            Assert.Equal("dd_debuff_slow", EnemyDebuffSyncRules.SlowPctKey);
            Assert.Equal("dd_debuff_slow_until", EnemyDebuffSyncRules.SlowUntilKey);
            Assert.Equal("dd_debuff_atslow", EnemyDebuffSyncRules.AttackSlowPctKey);
            Assert.Equal("dd_debuff_atslow_until", EnemyDebuffSyncRules.AttackSlowUntilKey);
            Assert.Equal("dd_debuff_stun_until", EnemyDebuffSyncRules.StunUntilKey);
            Assert.Equal(95f, EnemyDebuffSyncRules.MaxDebuffSlowPct);

            // 字面量单源：src 其它文件（除 Core 本文件）对三个键前缀的裸字面量必须 0 处
            string owner = Path.GetFullPath(Path.Combine(RepoRoot(), "src", "Core", "EnemyDebuffSyncRules.cs"));
            string[] needles = { "\"dd_debuff_slow", "\"dd_debuff_atslow", "\"dd_debuff_stun_until\"" };
            var hits = new List<string>();
            foreach (string file in SrcCsFiles())
            {
                if (string.Equals(Path.GetFullPath(file), owner, StringComparison.OrdinalIgnoreCase)) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                foreach (string needle in needles)
                {
                    if (CountOf(code, needle) > 0) hits.Add(Path.GetFileName(file) + ":" + needle);
                }
            }
            Assert.True(hits.Count == 0, "新 ZDO 键名只许在 Core EnemyDebuffSyncRules 出现字面量；命中：" + string.Join(" | ", hits));
            // 本文件恰是字面量宿主
            string core = SourceLockKit.StripComments(File.ReadAllText(owner));
            Assert.Equal(1, CountOf(core, "\"dd_debuff_slow\""));
            Assert.Equal(1, CountOf(core, "\"dd_debuff_slow_until\""));
            Assert.Equal(1, CountOf(core, "\"dd_debuff_atslow\""));
            Assert.Equal(1, CountOf(core, "\"dd_debuff_atslow_until\""));
            Assert.Equal(1, CountOf(core, "\"dd_debuff_stun_until\""));
            // Core 零 catch（Gate b 基线外的新文件不得加 catch）
            Assert.Equal(0, CountOf(core, "catch"));
        }

        // ============================================================================================
        // ② 幅度钳制
        // ============================================================================================

        [Fact]
        public void ClampSlowPct_NonFiniteOrNonPositive_Zero_Over95_Clamped()
        {
            Assert.Equal(0f, EnemyDebuffSyncRules.ClampSlowPct(float.NaN));
            Assert.Equal(0f, EnemyDebuffSyncRules.ClampSlowPct(float.PositiveInfinity));
            Assert.Equal(0f, EnemyDebuffSyncRules.ClampSlowPct(float.NegativeInfinity));
            Assert.Equal(0f, EnemyDebuffSyncRules.ClampSlowPct(-1f));
            Assert.Equal(0f, EnemyDebuffSyncRules.ClampSlowPct(0f));
            Assert.Equal(50f, EnemyDebuffSyncRules.ClampSlowPct(50f));
            Assert.Equal(95f, EnemyDebuffSyncRules.ClampSlowPct(95f));
            Assert.Equal(95f, EnemyDebuffSyncRules.ClampSlowPct(150f));
            Assert.Equal(0.001f, EnemyDebuffSyncRules.ClampSlowPct(0.001f), 5);
        }

        // ============================================================================================
        // ③④⑤ 读点合并（本端优先 → ZDO 兜底取大；fail-closed）
        // ============================================================================================

        [Fact]
        public void ReadActivePct_ZdoExpiredOrMissing_ReturnsLocal()
        {
            // until == now（已到期）→ 不看 ZDO
            Assert.Equal(30f, EnemyDebuffSyncRules.ReadActivePct(30f, 60f, 10f, 10f));
            // until == 0（无键）→ 不看 ZDO
            Assert.Equal(30f, EnemyDebuffSyncRules.ReadActivePct(30f, 60f, 0f, 10f));
            // now > until
            Assert.Equal(12f, EnemyDebuffSyncRules.ReadActivePct(12f, 60f, 9.5f, 10f));
            // 无本端值且已过期 → 0
            Assert.Equal(0f, EnemyDebuffSyncRules.ReadActivePct(0f, 60f, 5f, 10f));
        }

        [Fact]
        public void ReadActivePct_ZdoActive_TakesMax()
        {
            Assert.Equal(60f, EnemyDebuffSyncRules.ReadActivePct(30f, 60f, 15f, 10f));
            Assert.Equal(70f, EnemyDebuffSyncRules.ReadActivePct(70f, 60f, 15f, 10f));
            Assert.Equal(40f, EnemyDebuffSyncRules.ReadActivePct(0f, 40f, 15f, 10f));
        }

        [Fact]
        public void ReadActivePct_NonFinite_FailClosed()
        {
            Assert.Equal(25f, EnemyDebuffSyncRules.ReadActivePct(25f, float.NaN, 15f, 10f));
            Assert.Equal(25f, EnemyDebuffSyncRules.ReadActivePct(25f, float.PositiveInfinity, 15f, 10f));
            Assert.Equal(25f, EnemyDebuffSyncRules.ReadActivePct(25f, 60f, float.NaN, 10f));
            Assert.Equal(25f, EnemyDebuffSyncRules.ReadActivePct(25f, 60f, float.PositiveInfinity, 10f));
            // local 非有限 ⇒ 视作 0；ZDO 也无效 ⇒ 0
            Assert.Equal(0f, EnemyDebuffSyncRules.ReadActivePct(float.NaN, 0f, 0f, 10f));
            Assert.Equal(0f, EnemyDebuffSyncRules.ReadActivePct(float.NegativeInfinity, float.NaN, float.NaN, 10f));
            // local 非有限但 ZDO 有效 ⇒ 取 ZDO
            Assert.Equal(45f, EnemyDebuffSyncRules.ReadActivePct(float.NaN, 45f, 15f, 10f));
            // local 负值 ⇒ 视作 0
            Assert.Equal(0f, EnemyDebuffSyncRules.ReadActivePct(-5f, 0f, 0f, 10f));
            // now 非有限 ⇒ 不看 ZDO（fail-closed）
            Assert.Equal(20f, EnemyDebuffSyncRules.ReadActivePct(20f, 60f, 15f, float.NaN));
        }

        // ============================================================================================
        // ⑥⑦⑧⑨ 写点合并（幅度取强 + 到期取晚）
        // ============================================================================================

        [Fact]
        public void MergePctAndUntil_TakesMaxPctAndLaterUntil()
        {
            float until;
            // prev 30 @ until 15；incoming 50 / 3s @ now 10 → pct 50、until 取晚 = 15
            Assert.Equal(50f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, 50f, 3f, 10f, out until));
            Assert.Equal(15f, until);
            // prev 30 @ until 15；incoming 20 / 8s @ now 10 → pct 30、until = 18
            Assert.Equal(30f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, 20f, 8f, 10f, out until));
            Assert.Equal(18f, until);
        }

        [Fact]
        public void MergePctAndUntil_ExpiredPrev_Replaces()
        {
            float until;
            // prev until 5 < now 10（已过期）⇒ 取 incoming
            Assert.Equal(40f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 5f, 40f, 3f, 10f, out until));
            Assert.Equal(13f, until);
            // prev 无键（until 0）
            Assert.Equal(25f, EnemyDebuffSyncRules.MergePctAndUntil(0f, 0f, 25f, 4f, 10f, out until));
            Assert.Equal(14f, until);
        }

        [Fact]
        public void MergePctAndUntil_MatchesCombatPipeline()
        {
            // 代表输入（全有限、incoming 在 1..95）下必须与既有单源 CombatPipeline.MergeDebuffPctAndExpiry 同值
            float[] prevPcts = { 0f, 30f, 70f, 95f };
            float[] prevUntils = { 0f, 5f, 15f, 100f };
            float[] incomes = { 10f, 50f, 95f };
            float[] secs = { 0.5f, 3f, 10f };
            float[] nows = { 10f, 20f };
            foreach (float pp in prevPcts)
            foreach (float pu in prevUntils)
            foreach (float ip in incomes)
            foreach (float sec in secs)
            foreach (float now in nows)
            {
                float expectUntil;
                float expect = CombatPipeline.MergeDebuffPctAndExpiry(pp, pu, ip, sec, now, out expectUntil);
                float actualUntil;
                float actual = EnemyDebuffSyncRules.MergePctAndUntil(pp, pu, ip, sec, now, out actualUntil);
                Assert.Equal(expect, actual);
                Assert.Equal(expectUntil, actualUntil);
            }
        }

        [Fact]
        public void MergePctAndUntil_NonFiniteInputs_KeepPrevAndBaseUntil()
        {
            float until;
            // incoming NaN / ≤0 ⇒ 原值、nextUntil = baseUntil
            Assert.Equal(30f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, float.NaN, 5f, 10f, out until));
            Assert.Equal(15f, until);
            Assert.Equal(30f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, 0f, 5f, 10f, out until));
            Assert.Equal(15f, until);
            // seconds NaN / ≤0 ⇒ 原值、nextUntil = baseUntil
            Assert.Equal(30f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, 40f, float.NaN, 10f, out until));
            Assert.Equal(15f, until);
            Assert.Equal(30f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 15f, 40f, -1f, 10f, out until));
            Assert.Equal(15f, until);
            // prev 已过期且 incoming 非法 ⇒ 0 / 0
            Assert.Equal(0f, EnemyDebuffSyncRules.MergePctAndUntil(30f, 5f, float.NaN, 5f, 10f, out until));
            Assert.Equal(0f, until);
            // prev 非有限（脏 ZDO）⇒ 视作 0 后再合并
            Assert.Equal(40f, EnemyDebuffSyncRules.MergePctAndUntil(float.NaN, float.NaN, 40f, 3f, 10f, out until));
            Assert.Equal(13f, until);
        }

        // ============================================================================================
        // ⑩ 到期取晚（stun 单键）
        // ============================================================================================

        [Fact]
        public void MergeUntil_LaterOf_AndGuards()
        {
            Assert.Equal(20f, EnemyDebuffSyncRules.MergeUntil(20f, 5f, 10f));   // 旧 until 更晚 ⇒ 保持
            Assert.Equal(15f, EnemyDebuffSyncRules.MergeUntil(12f, 5f, 10f));   // 新候选更晚 ⇒ 取新
            Assert.Equal(15f, EnemyDebuffSyncRules.MergeUntil(0f, 5f, 10f));    // 无旧值
            Assert.Equal(20f, EnemyDebuffSyncRules.MergeUntil(20f, float.NaN, 10f));
            Assert.Equal(20f, EnemyDebuffSyncRules.MergeUntil(20f, 0f, 10f));
            Assert.Equal(20f, EnemyDebuffSyncRules.MergeUntil(20f, -1f, 10f));
            Assert.Equal(15f, EnemyDebuffSyncRules.MergeUntil(float.NaN, 5f, 10f));   // prev NaN ⇒ 视作 0
            Assert.Equal(0f, EnemyDebuffSyncRules.MergeUntil(float.NaN, 0f, 10f));    // prev NaN + seconds 非法 ⇒ 0
            Assert.Equal(0f, EnemyDebuffSyncRules.MergeUntil(float.PositiveInfinity, float.NaN, 10f));
        }

        // ============================================================================================
        // ⑪ 到期判定（fail-closed）
        // ============================================================================================

        [Fact]
        public void IsActive_StrictLess_AndFailClosed()
        {
            Assert.True(EnemyDebuffSyncRules.IsActive(11f, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(10f, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(9f, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(0f, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(float.NaN, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(float.PositiveInfinity, 10f));
            Assert.False(EnemyDebuffSyncRules.IsActive(11f, float.NaN));
            Assert.False(EnemyDebuffSyncRules.IsActive(11f, float.PositiveInfinity));
            Assert.True(EnemyDebuffSyncRules.IsFinite(1f));
            Assert.False(EnemyDebuffSyncRules.IsFinite(float.NaN));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IEnumerable<string> SrcCsFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string sep = Path.DirectorySeparatorChar.ToString();
                if (file.Contains(sep + "bin" + sep) || file.Contains(sep + "obj" + sep)) continue;
                yield return file;
            }
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }
    }
}
