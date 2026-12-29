using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身重做 B14 加固 · 风暴放大器硬化（连续异常重试上限）离线锁。
    ///
    /// <para>锁四块：① Core 上限语义（ShouldRetry / OnAttemptStarted / OnAttemptSucceeded）；
    /// ② 模拟逐帧重试循环：坏招最坏只尝试上限次即停手（非无界逐帧重试）；
    /// ③ 变异反例（去掉上限 / 去掉成功归零 / 去掉计数前置 / 用 try-catch 吞异常必红）；
    /// ④ 宿主源码锁（Tick 结算段与 AdvanceBursts 补发两处都接上限；异常仍上抛不被吞；掉线告警可见）。</para>
    /// </summary>
    public sealed class MonsterAttackRetryRulesTests
    {
        private const string RuntimeRel = "src/BeastAttackRuntime.cs";
        private const string CoreRuleRel = "src/Core/MonsterAttackRetryRules.cs";

        // ============================================================================================
        // 一、Core 语义
        // ============================================================================================

        [Fact]
        public void B14_Hardening_上限常量与重试判据()
        {
            Assert.Equal(3, MonsterAttackRetryRules.MaxConsecutiveFailures);

            // 未到上限 ⇒ 可重试
            Assert.True(MonsterAttackRetryRules.ShouldRetry(0));
            Assert.True(MonsterAttackRetryRules.ShouldRetry(1));
            Assert.True(MonsterAttackRetryRules.ShouldRetry(2));
            // 达到/超过上限 ⇒ 停手
            Assert.False(MonsterAttackRetryRules.ShouldRetry(3));
            Assert.False(MonsterAttackRetryRules.ShouldRetry(4));
            Assert.False(MonsterAttackRetryRules.ShouldRetry(99));
            Assert.False(MonsterAttackRetryRules.ShouldRetry(int.MaxValue));
            // 负防御
            Assert.True(MonsterAttackRetryRules.ShouldRetry(-1));
            Assert.True(MonsterAttackRetryRules.ShouldRetry(int.MinValue));
        }

        [Fact]
        public void B14_Hardening_计数递增封顶与成功归零()
        {
            Assert.Equal(1, MonsterAttackRetryRules.OnAttemptStarted(0));
            Assert.Equal(2, MonsterAttackRetryRules.OnAttemptStarted(1));
            Assert.Equal(3, MonsterAttackRetryRules.OnAttemptStarted(2));
            // 封顶：不会无限涨
            Assert.Equal(3, MonsterAttackRetryRules.OnAttemptStarted(3));
            Assert.Equal(3, MonsterAttackRetryRules.OnAttemptStarted(4));
            Assert.Equal(3, MonsterAttackRetryRules.OnAttemptStarted(int.MaxValue - 1));
            // 负输入按 0 起步
            Assert.Equal(1, MonsterAttackRetryRules.OnAttemptStarted(-1));
            Assert.Equal(1, MonsterAttackRetryRules.OnAttemptStarted(int.MinValue));

            int c = 0;
            for (int i = 0; i < 100; i++) c = MonsterAttackRetryRules.OnAttemptStarted(c);
            Assert.Equal(MonsterAttackRetryRules.MaxConsecutiveFailures, c);

            // 成功一次即归零（偶发失败不会永久拖累后续段）
            Assert.Equal(0, MonsterAttackRetryRules.OnAttemptSucceeded());
        }

        // ============================================================================================
        // 二、逐帧重试模拟：坏招受上限截停（B14 实测 4189 条的放大链）
        // ============================================================================================

        [Fact]
        public void B14_Hardening_坏招逐帧重试_最坏只尝试上限次即停手()
        {
            int attempts;
            bool abandoned;
            SimulateAlwaysThrowingFire(10000, out attempts, out abandoned);
            // 真规则：上限 3 次尝试后下一帧停手（不是 10000 次）
            Assert.Equal(MonsterAttackRetryRules.MaxConsecutiveFailures, attempts);
            Assert.True(abandoned);
        }

        [Fact]
        public void B14_Hardening_变异反例_去掉上限_同模拟无界重试必红()
        {
            int attempts;
            bool abandoned;
            SimulateAlwaysThrowingFire(10000, out attempts, out abandoned);
            Assert.Equal(MonsterAttackRetryRules.MaxConsecutiveFailures, attempts);
            Assert.True(abandoned);

            // 变异①：ShouldRetry 恒真（去掉上限）⇒ 10000 帧重试 10000 次、永不放弃
            int mutantAttempts;
            bool mutantAbandoned;
            SimulateAlwaysThrowingFire(10000, out mutantAttempts, out mutantAbandoned,
                ignoreCap: true);
            Assert.Equal(10000, mutantAttempts);
            Assert.False(mutantAbandoned);
            Assert.NotEqual(attempts, mutantAttempts);
        }

        [Fact]
        public void B14_Hardening_变异反例_去掉成功归零_正常连续段被误杀()
        {
            // 模拟 3 段招：每段第一帧抛一次、第二帧成功（偶发失败）。
            // 真规则：每段成功后归零 ⇒ 3 段全部打完，不放弃。
            int fails = 0, done = 0;
            bool abandoned = false;
            for (int seg = 0; seg < 3 && !abandoned; seg++)
            {
                int tries = 0;
                while (tries < 2)
                {
                    if (!MonsterAttackRetryRules.ShouldRetry(fails)) { abandoned = true; break; }
                    fails = MonsterAttackRetryRules.OnAttemptStarted(fails);
                    tries++;
                    if (tries == 1) continue;          // 第一帧模拟抛异常（不归零）
                    fails = MonsterAttackRetryRules.OnAttemptSucceeded();
                    done++;
                }
            }
            Assert.False(abandoned);
            Assert.Equal(3, done);

            // 变异②：去掉成功归零 ⇒ 三次「第一帧失败」累积到上限，第三段开始被误杀
            int mFails = 0, mDone = 0;
            bool mAbandoned = false;
            for (int seg = 0; seg < 3 && !mAbandoned; seg++)
            {
                int tries = 0;
                while (tries < 2)
                {
                    if (!MonsterAttackRetryRules.ShouldRetry(mFails)) { mAbandoned = true; break; }
                    mFails = MonsterAttackRetryRules.OnAttemptStarted(mFails);   // 无归零
                    tries++;
                    if (tries == 1) continue;
                    mDone++;
                }
            }
            Assert.True(mAbandoned);
            Assert.Equal(1, mDone);
            Assert.NotEqual(done, mDone);
        }

        private static void SimulateAlwaysThrowingFire(int frames, out int attempts, out bool abandoned,
            bool ignoreCap = false)
        {
            const int segmentCount = 1;
            int nextSegment = 0;
            int failures = 0;
            attempts = 0;
            abandoned = false;
            for (int frame = 0; frame < frames && nextSegment < segmentCount; frame++)
            {
                while (nextSegment < segmentCount)
                {
                    if (!ignoreCap && !MonsterAttackRetryRules.ShouldRetry(failures))
                    {
                        abandoned = true;
                        break;
                    }
                    failures = MonsterAttackRetryRules.OnAttemptStarted(failures);
                    attempts++;
                    // 模拟 Fire 抛异常：OnAttemptSucceeded（归零）与 NextSegment++ 均被跳过
                    break;
                }
            }
        }

        // ============================================================================================
        // 三、宿主源码锁：两处重试都接上限；异常不吞；停手可见
        // ============================================================================================

        [Fact]
        public void B14_Hardening_SourceLock_Tick结算段接上限_异常仍上抛_停手告警可见()
        {
            string runtime = SourceLockKit.StripComments(ReadFile(RuntimeRel));
            string tick = SourceLockKit.ExtractMethodBody(runtime, "public static void Tick(Player player)");

            Assert.True(TickHasCappedRetry(tick), "Tick 结算循环必须接 Core 重试上限（查上限→计数前置→Fire→成功归零）");

            // 上限判据必须先于 Fire；计数前置先于 Fire；成功归零后于 Fire（顺序锁）
            int guardAt = tick.IndexOf("if (!MonsterAttackRetryRules.ShouldRetry(s_pending[i].ConsecutiveFailures))",
                StringComparison.Ordinal);
            int attemptAt = tick.IndexOf("MonsterAttackRetryRules.OnAttemptStarted(s_pending[i].ConsecutiveFailures)",
                StringComparison.Ordinal);
            int fireAt = tick.IndexOf("Fire(player, i);", StringComparison.Ordinal);
            int successAt = tick.IndexOf("MonsterAttackRetryRules.OnAttemptSucceeded()", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && attemptAt > guardAt && fireAt > attemptAt && successAt > fireAt);

            // 停手时：清该招 + 释放锁窗 + 告警（可见可判），且不再每帧 Fire
            Assert.Contains("TrueFormCastRuntime.ForceRelease();", tick, StringComparison.Ordinal);
            Assert.Contains("WarnOnce(\"segfail:\"", tick, StringComparison.Ordinal);

            // 不吞异常：本文件仍只有 ApplyOurDamage 一处 try/catch（带日志），Tick/Fire 均无 try/catch
            AssertEqualLineCount(1, runtime, "try");
            Assert.Equal(1, CountOf(runtime, "catch (Exception e)"));
            Assert.DoesNotContain("catch", tick, StringComparison.Ordinal);
            Assert.DoesNotContain("try\n", tick, StringComparison.Ordinal);
            string fireBody = SourceLockKit.ExtractMethodBody(runtime, "private static void Fire(Player player, int index)");
            Assert.DoesNotContain("catch", fireBody, StringComparison.Ordinal);
            Assert.DoesNotContain("try\n", fireBody, StringComparison.Ordinal);
            string applyBody = SourceLockKit.ExtractMethodBody(runtime,
                "private static void ApplyOurDamage(ItemDrop.ItemData weapon, SoulState soul, Attack atk)");
            Assert.Contains("catch (Exception e)", applyBody, StringComparison.Ordinal);
            Assert.Contains("DouluoPlugin.Log.LogWarning(", applyBody, StringComparison.Ordinal);

            // 变异③：去掉 Tick 重试上限守卫（改成 if (false)）⇒ 锁判假
            string noCap = tick.Replace(
                "if (!MonsterAttackRetryRules.ShouldRetry(s_pending[i].ConsecutiveFailures))",
                "if (false)");
            Assert.NotEqual(tick, noCap);
            Assert.False(TickHasCappedRetry(noCap), "去掉 Tick 重试上限必须被锁抓出");

            // 变异④：去掉计数前置（异常不会被计数 ⇒ 上限永不触发）⇒ 锁判假
            string noAttempt = tick.Replace(
                "s_pending[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptStarted(s_pending[i].ConsecutiveFailures);", "");
            Assert.NotEqual(tick, noAttempt);
            Assert.False(TickHasCappedRetry(noAttempt), "去掉计数前置必须被锁抓出");

            // 变异⑤：去掉成功归零（正常多段招被累计误杀）⇒ 锁判假
            string noReset = tick.Replace(
                "s_pending[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptSucceeded();", "");
            Assert.NotEqual(tick, noReset);
            Assert.False(TickHasCappedRetry(noReset), "去掉成功归零必须被锁抓出");

            // 变异⑥：用 try/catch 吞掉 Fire 异常（不可见）⇒ 源码锁必判假（try 行数变了）
            string swallowed = tick.Replace("Fire(player, i);",
                "try { Fire(player, i); } catch (Exception) { }");
            Assert.NotEqual(tick, swallowed);
            Assert.Contains("catch", swallowed, StringComparison.Ordinal);
            Assert.True(TickSwallowsException(tick) == false && TickSwallowsException(swallowed),
                "把 Fire 包进 try/catch 吞异常必须被锁抓出");
        }

        [Fact]
        public void B14_Hardening_SourceLock_AdvanceBursts补发同样接上限()
        {
            string runtime = SourceLockKit.StripComments(ReadFile(RuntimeRel));
            string advance = SourceLockKit.ExtractMethodBody(runtime, "private static void AdvanceBursts(Player player)");

            Assert.True(BurstHasCappedRetry(advance), "AdvanceBursts 补发循环必须接 Core 重试上限");

            int guardAt = advance.IndexOf("if (!MonsterAttackRetryRules.ShouldRetry(s_bursts[i].ConsecutiveFailures))",
                StringComparison.Ordinal);
            int attemptAt = advance.IndexOf(
                "MonsterAttackRetryRules.OnAttemptStarted(s_bursts[i].ConsecutiveFailures)", StringComparison.Ordinal);
            int invokeAt = advance.IndexOf("InvokeFireProjectileBurst(s_bursts[i].Payload)", StringComparison.Ordinal);
            int successAt = advance.IndexOf("MonsterAttackRetryRules.OnAttemptSucceeded()", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && attemptAt > guardAt && invokeAt > attemptAt && successAt > invokeAt);
            Assert.Contains("WarnOnce(\"burstfail:\"", advance, StringComparison.Ordinal);
            Assert.Contains("ClearBurst(i);", advance, StringComparison.Ordinal);

            // 变异⑦：去掉补发上限守卫 ⇒ 锁判假
            string noCap = advance.Replace(
                "if (!MonsterAttackRetryRules.ShouldRetry(s_bursts[i].ConsecutiveFailures))", "if (false)");
            Assert.NotEqual(advance, noCap);
            Assert.False(BurstHasCappedRetry(noCap), "去掉补发重试上限必须被锁抓出");
        }

        [Fact]
        public void B14_Hardening_SourceLock_Core规则零Unity零Harmony零catch()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRuleRel));
            Assert.Contains("public const int MaxConsecutiveFailures = 3;", core, StringComparison.Ordinal);
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            Assert.DoesNotContain("HarmonyLib", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
            Assert.DoesNotContain("BepInEx", core, StringComparison.Ordinal);
        }

        private static bool TickHasCappedRetry(string tickBody)
        {
            int guardAt = tickBody.IndexOf(
                "if (!MonsterAttackRetryRules.ShouldRetry(s_pending[i].ConsecutiveFailures))", StringComparison.Ordinal);
            int attemptAt = tickBody.IndexOf(
                "MonsterAttackRetryRules.OnAttemptStarted(s_pending[i].ConsecutiveFailures)", StringComparison.Ordinal);
            int fireAt = tickBody.IndexOf("Fire(player, i);", StringComparison.Ordinal);
            int successAt = tickBody.IndexOf("MonsterAttackRetryRules.OnAttemptSucceeded()", StringComparison.Ordinal);
            return guardAt >= 0 && attemptAt > guardAt && fireAt > attemptAt && successAt > fireAt;
        }

        private static bool BurstHasCappedRetry(string advanceBody)
        {
            int guardAt = advanceBody.IndexOf(
                "if (!MonsterAttackRetryRules.ShouldRetry(s_bursts[i].ConsecutiveFailures))", StringComparison.Ordinal);
            int attemptAt = advanceBody.IndexOf(
                "MonsterAttackRetryRules.OnAttemptStarted(s_bursts[i].ConsecutiveFailures)", StringComparison.Ordinal);
            int invokeAt = advanceBody.IndexOf("InvokeFireProjectileBurst(s_bursts[i].Payload)", StringComparison.Ordinal);
            int successAt = advanceBody.IndexOf("MonsterAttackRetryRules.OnAttemptSucceeded()", StringComparison.Ordinal);
            return guardAt >= 0 && attemptAt > guardAt && invokeAt > attemptAt && successAt > invokeAt;
        }

        private static bool TickSwallowsException(string tickBody)
        {
            return tickBody.Contains("catch", StringComparison.Ordinal)
                || CountCodeLine(tickBody, "try") > 0;
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static void AssertEqualLineCount(int expected, string text, string line)
        {
            Assert.Equal(expected, CountCodeLine(text, line));
        }

        private static int CountCodeLine(string text, string line)
        {
            int n = 0;
            foreach (string raw in text.Split('\n'))
            {
                if (raw.Trim() == line) n++;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadFile(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                n++;
                at = hit + needle.Length;
            }
            return n;
        }
    }
}
