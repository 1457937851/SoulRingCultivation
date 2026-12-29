using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 伤害定档波 III（2026-12-08）· **全库「待定」摘标（口径甲）形状锁**
    //
    // 本波只动 `data/skill_baseline_v4.json` 的文案字段：
    //   · 439 处「【数值待定】」前缀全局删除（desc_auto 377 true / 62 false 一行不翻，口径甲）；
    //   · 18 行变体 display_desc 整值换成定稿（旧话术含乘性时代 DR 政策，属**重写**不是清理）。
    //
    // 为什么必须新锁：
    //   · 既有 GapClear* 禁用词扫描是**白名单制**（TouchedIds 21 id），本波 457 行不在内；
    //   · 既有 DR 锁（Builtin_DrLadderThreeNumbers_Locked）与 BudgetWaveScoringTests 只读 payload/desc_auto，
    //     不读前缀与定稿文案；
    //   · 纯数据改动没有编译期可见性 ⇒ 谁把「待定」写回来、谁顺手改一个字，只有这里会红。
    //
    // 读**随包内置库原文**（`CoreTableCatalog.BuiltinLibraryFiles[0]`），不读 C# 字面量。
    // 纯数据读锁、不消费进程级静态账本 ⇒ 按既有先例不挂 Collection。
    // ============================================================================================
    public sealed class DmgFinalDescShapeTests
    {
        /// <summary>波 III 变体定稿 18 行：skill_id → 逐字定稿文案（监工定稿，禁施工自由裁量）。</summary>
        private static readonly Dictionary<string, string> FinalizedDescriptions = new()
        {
            { "W11_A01a", "开启后 8 秒内每次普攻命中都把目标撞晕 0.528 秒，附加钝击伤害由普攻本身承担。眩晕吃控制递减（3 秒窗口：前 4 次全额、第 5 次减半、第 6 次起免疫）。" },
            { "W11_A01b", "接下来 4 次普攻命中把目标撞晕 1.239 秒，钝击由普攻本身承担。眩晕吃控制递减（3 秒窗口：前 4 次全额、第 5 次减半、第 6 次起免疫）。同组只授一条。" },
            { "W11_A03a", "坚毅凝视：10 秒内自身物理抗性 +27.208%，同时把准星处 2 米内目标的移速压低 30%、持续 3 秒。" },
            // B19（2026-12-23）手写数字滞后修复：以下 4 条的「每秒耗魂 N 点」按数据真源回写为 drain_spirit_pct（W11_A03b 0.9% / W11_A08b 0.6% / W12_A06b 0.6% / W13_A08a 0.6%）
            { "W11_A03b", "开启后自身物理抗性 +30%，开启瞬间把准星处 2 米内目标减速 30%（3 秒）；每秒消耗魂力上限的 0.9%、最多 25 秒。开关型的减速只在开的那一下结算，持续压制需反复施放。" },
            { "W11_A05a", "半径 10 米内友军（含自己）伤害 +30%，持续 15 秒。" },
            { "W11_A07a", "自身受到的伤害降低 30%，同时周身 10 米内敌人移速 -30%，持续 8 / 3 秒。减伤走独立乘区，消费端封顶 50%。" },
            { "W11_A08a", "8 秒内受到的伤害降低 20%（消费端封顶 50%）。同组只授一条。" },
            { "W11_A08b", "开启期间受到的伤害降低 20%（消费端封顶 50%）；每秒消耗魂力上限的 0.6%、最多维持 30 秒。" },
            { "W12_A01a", "8 秒内每次普攻命中把目标震晕 0.529 秒，附加钝击由普攻本身承担。眩晕吃控制递减（3 秒窗口：前 4 次全额、第 5 次减半、第 6 次起免疫）。" },
            { "W12_A01b", "接下来 4 次普攻命中把目标震晕 1.239 秒，钝击由普攻本身承担。眩晕吃控制递减（3 秒窗口：前 4 次全额、第 5 次减半、第 6 次起免疫）。同组只授一条。" },
            { "W12_A03a", "朝准星方向冲锋 12 米，落地获得 120 点护盾、持续 12 秒。" },
            { "W12_A06a", "10 秒内物理抗性 +36%。同组只授一条。" },
            { "W12_A06b", "开启后物理抗性 +36%；每秒消耗魂力上限的 0.6%、最多维持 35 秒。" },
            { "W13_A02a", "瞬步：朝当前移动输入方向瞬移 16 米（没有移动输入时按当前朝向），落地后移速 +30%、持续 3 秒。" },
            { "W13_A03a", "10 秒内移速 +44%。" },
            { "W13_A07a", "解除自身全部负面状态、移速 +40% 持续 5 秒，并回满体力。" },
            { "W13_A08a", "开启后移速 +24%、体力上限 +25；每秒消耗魂力上限的 0.6%、最多 40 秒。" },
            { "SHARED_CLEANSE", "净化：半径 30 米内友军（含自己）净化最多 2 个负面状态。W11 头盔 / W12 胸甲共用同一份定义。" },
        };

        /// <summary>变体行禁用话术：摘标后这几个词一个都不许留。</summary>
        private static readonly string[] ForbiddenWording =
        {
            "待定", "尘裁决", "裁决", "gap-register", "N5", "可直接做",
        };

        // ---------------------------------------------------------------- 1. 全库锁：desc 与 raw 文本「待定」双归零
        [Fact]
        public void Library_HasNoPendingWording()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);

            var offenders = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                string desc = defs[i].DisplayDesc ?? string.Empty;
                if (desc.Contains("待定", StringComparison.Ordinal)) offenders.Add(defs[i].SkillId);
            }
            Assert.True(offenders.Count == 0,
                "以下行的 display_desc 仍含「待定」（波 III 已摘标）：" + string.Join(",", offenders));

            // raw 断言覆盖非 desc 字段与未来新增行：文件里一个「待定」都不许留
            string raw = File.ReadAllText(LibraryPath(), Encoding.UTF8);
            Assert.True(CountOf(raw, "待定") == 0, "内置库原文仍含「待定」：" + CountOf(raw, "待定"));
            Assert.True(CountOf(raw, "【数值待定】") == 0, "内置库原文仍有【数值待定】前缀");
        }

        // ---------------------------------------------------------------- 2. 18 行逐字锁
        [Theory]
        [MemberData(nameof(FinalizedIdCases))]
        public void FinalizedRow_MatchesSpecTextVerbatim(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            string expected = FinalizedDescriptions[skillId];
            Assert.Equal(expected, def.DisplayDesc);
            Assert.False(string.IsNullOrWhiteSpace(def.DisplayDesc), skillId + " 的 display_desc 为空");
            foreach (string word in ForbiddenWording)
            {
                Assert.False(def.DisplayDesc.Contains(word, StringComparison.Ordinal),
                    skillId + " 的 display_desc 含禁用话术「" + word + "」：" + def.DisplayDesc);
            }
        }

        // ---------------------------------------------------------------- 3. 口径甲：18 行 desc_auto 一律保持 false
        [Theory]
        [MemberData(nameof(FinalizedIdCases))]
        public void FinalizedRow_KeepsDescAutoFalse(string skillId)
        {
            // 口径甲 = 只删标不翻 desc_auto：翻 true 会让生成串覆盖手写定稿（生成器不认识这些措辞）
            Assert.False(Find(skillId).DescAuto, skillId + " 的 desc_auto 被翻成 true（口径甲禁翻）");
        }

        public static IEnumerable<object[]> FinalizedIdCases()
        {
            foreach (string id in FinalizedDescriptions.Keys) yield return new object[] { id };
        }

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }

        // ============================================================================================
        // 夹具（与 GapClear2DescShapeTests 同口径）
        // ============================================================================================
        private static SkillDefV3 Find(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static string LibraryPath()
        {
            return Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = LibraryPath();
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
