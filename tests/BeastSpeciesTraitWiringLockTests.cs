using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 兽武魂「物种被动」接线源码锁：
    //   ① BeastForm.ApplyBonus 只留一处 Core helper 调用（在点数池写入之后、SyncMoveSpeed 之前），宿主无字面量表；
    //   ② 既有 6 条 ApplyBonus 约束（new StatusRequest 恰 1 / Duration = duration 恰 1 / 禁 StatusStat.MaxHpPct /
    //      禁白名单外 float 字面量）一条不放宽；
    //   ③ 前缀单源（form:beast:spp_ 只在 Core 规则文件出现，StatusGridFormatter 用常量不写第二份字面量）；
    //   ④ 撤销链仍按 BeastFormRules.SourcePrefix 整体清（Exit / ReapplyBonus / ResetOnExitWorld）；
    //   ⑤ 新文件零 catch、零 UnityEngine/BepInEx 依赖。
    public sealed class BeastSpeciesTraitWiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "源码不存在：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ApplyBonusBody()
        {
            return SourceLockKit.ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        [Fact]
        public void SourceLock_ApplyBonusWiresSpeciesTraitHelperOnceBetweenGrowthAndMoveSync()
        {
            string body = SourceLockKit.StripComments(ApplyBonusBody());

            Assert.Equal(1, CountOf(body, "BeastSpeciesTraitRules.WriteToLedger("));
            int growth = body.IndexOf("SoulGrowthRules.ApplyBonusToLedger(", StringComparison.Ordinal);
            int traits = body.IndexOf("BeastSpeciesTraitRules.WriteToLedger(", StringComparison.Ordinal);
            int syncMove = body.IndexOf("StatusRuntimeAdapter.SyncMoveSpeed(", StringComparison.Ordinal);
            Assert.True(growth >= 0, "缺少点数池写入调用");
            Assert.True(traits > growth, "物种特质写入必须排在点数池写入之后");
            Assert.True(syncMove > traits, "物种特质写入必须排在 SyncMoveSpeed（移速落地）之前");

            // 时长只能透传形参 duration（不是字面量），源键/账本/武魂 id 均取宿主既有真值。
            Assert.Contains("BeastSpeciesTraitRules.WriteToLedger(\n                soul.Ledger, soul.SoulId, duration, soul.SoulName, Time.time)", body.Replace("\r\n", "\n"));
            // 拒收（-1）不得静默：与点数池拒收同款的 LogError。
            Assert.Contains("if (traitsWritten < 0)", body);
            Assert.Contains("DouluoPlugin.Log.LogError", body);

            // 反向锁：宿主不得持有任何通道名 / 特质结构 / 字面量数组（表或数值回落宿主 = 双源漂移）。
            // 注：既有移速例外条（StatusStat.MoveSpeedPct）在改动前就已存在，故全身只允许这 1 处；
            // 本轮新增的物种特质调用块（WriteToLedger → SyncMoveSpeed 之前）内不得出现 StatusStat.*。
            Assert.Equal(1, CountOf(body, "StatusStat."));
            string speciesSegment = body.Substring(traits, syncMove - traits);
            Assert.DoesNotContain("StatusStat.", speciesSegment);
            Assert.DoesNotContain("SourceKey", speciesSegment);
            Assert.DoesNotContain("SpeciesTraitSpec", body);
            Assert.DoesNotContain("new[]", body);
            Assert.DoesNotContain("TraitsFor(", body);
        }

        [Fact]
        public void SourceLock_ExistingApplyBonusLocksStillHold()
        {
            // 既有 SoulGrowthRulesTests 的 6 条约束不许因本轮接线被放宽（同声重述一遍关键数字约束）。
            string body = SourceLockKit.StripComments(ApplyBonusBody());
            Assert.Equal(1, CountOf(body, "new StatusRequest"));
            Assert.Equal(1, CountOf(body, "Duration = duration"));
            Assert.DoesNotContain("float.PositiveInfinity", body);
            Assert.DoesNotContain("60f", body);
            Assert.DoesNotContain("StatusStat.MaxHpPct", body);
            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", body);

            // 新增物种特质调用块不得引入数值字面量（float 字面量白名单仍只有 0f/1f/Math.Max(0f）。
            var matches = Regex.Matches(body, @"(?<![0-9A-Za-z_.])(\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)f(?![0-9A-Za-z_.])");
            foreach (Match m in matches)
            {
                string literal = m.Groups[1].Value + "f";
                if (literal == "0f" || literal == "1f") continue;
                Assert.Fail("ApplyBonus 体内出现白名单外 float 字面量：" + literal);
            }
        }

        [Fact]
        public void SourceLock_SpeciesTraitPrefixLiteralOnlyInCoreRules()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            int namespaceLiteral = 0;
            string owner = "";
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                int hits = CountOf(code, "\"spp_\"");
                if (hits > 0)
                {
                    namespaceLiteral += hits;
                    owner = Path.GetFileName(file);
                }
                // 全仓禁写完整前缀字面量：必须由 BeastFormRules.SourcePrefix + TraitKeyNamespace 派生。
                Assert.Equal(0, CountOf(code, "\"form:beast:spp_\""));
            }
            Assert.Equal(1, namespaceLiteral);
            Assert.Equal("BeastSpeciesTraitRules.cs", owner);

            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "BeastSpeciesTraitRules.cs"));
            Assert.Contains("BeastFormRules.SourcePrefix + TraitKeyNamespace", core);
            Assert.Contains("SkillBuffVocabulary.ToWire(stat)", core);
        }

        [Fact]
        public void SourceLock_StatusGridFormatterSkipsSpeciesTraitsByPrefix()
        {
            string src = ReadSource("src", "Core", "StatusGridFormatter.cs");
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(src,
                "public static List<StatusGridCell> Format(IReadOnlyList<StatusHudEntry> entries)"));
            Assert.Equal(1, CountOf(body, "BeastSpeciesTraitRules.SourcePrefix"));
            Assert.Contains("StartsWith(BeastSpeciesTraitRules.SourcePrefix, StringComparison.Ordinal)) continue;", body);
            // 不得在格式化器写第二份前缀字面量。
            Assert.DoesNotContain("\"form:beast:", body);
            Assert.DoesNotContain("\"spp_\"", body);
        }

        [Fact]
        public void SourceLock_RevokeChainStillClearsByBeastFormPrefix()
        {
            string src = ReadSource("src", "BeastForm.cs");
            string exit = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(src,
                "public static void Exit(Player player, string reason)"));
            string reapply = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(src,
                "public static void ReapplyBonus(Player player, SoulState soul, SoulGrowthConfig config)"));
            string reset = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(src,
                "public static void ResetOnExitWorld(Player player)"));

            foreach (string body in new[] { exit, reapply, reset })
            {
                Assert.Equal(1, CountOf(body, "RemoveBySourcePrefix(BeastFormRules.SourcePrefix)"));
                Assert.DoesNotContain("RemoveBySource(", body);
                Assert.DoesNotContain("\"form:beast:", body);
            }
        }

        [Fact]
        public void SourceLock_SpeciesTraitCoreIsPureAndIntroducesNoCatch()
        {
            string core = ReadSource("src", "Core", "BeastSpeciesTraitRules.cs");
            string code = SourceLockKit.StripComments(core);
            Assert.DoesNotContain("catch", code);
            Assert.DoesNotContain("UnityEngine", code);
            Assert.DoesNotContain("BepInEx", code);
            Assert.DoesNotContain("using UnityEngine", core);
            Assert.DoesNotContain("using BepInEx", core);

            string beast = SourceLockKit.StripComments(ApplyBonusBody());
            Assert.DoesNotContain("catch", beast);
        }

        [Fact]
        public void SourceLock_CoreAllowedStatsBanPrefixExcludedAndConventionChannels()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "BeastSpeciesTraitRules.cs"));
            Assert.DoesNotContain("StatusStat.DamagePct", code);
            Assert.DoesNotContain("StatusStat.ResAllPct", code);
            Assert.DoesNotContain("StatusStat.DamageTakenFlat", code);
            Assert.DoesNotContain("StatusStat.DamageTakenPct", code);
            Assert.DoesNotContain("StatusStat.StaminaRegen,", code);
            Assert.DoesNotContain("StatusStat.ElemResPct", code);
            Assert.Contains("FiniteGuardRules.IsFinite", code);
            Assert.Contains("BeastFormRules.SourcePrefix", code);
        }
    }
}
