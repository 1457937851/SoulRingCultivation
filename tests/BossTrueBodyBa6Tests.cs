using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// BA6 · 演出锁串联状态机离线锁（规格 v1.1 §2.1.3／K-B6／T-B06／OB-13）。
    /// <para>真源：`forensics-boss-anim-events.md` §3.3-B（N1 第一手）＋`decision-supplement-n1n2.md` K-B6
    /// ＋`spec-boss-truebody-v1.1.md` §2.1.3／§6 OB-13／§7 T-B06。</para>
    /// <para>锁面：① 烘焙表快照（2 条 N1 数值＋状态短名 hash 来自 FrozenKing_animator 资产 m_TOS）；
    /// ② ResolveChainedLockAndSegments 真值表（锁≈4.628／段[1.429, 2.763]／下游复算一致／旧单状态口径早放≈0.96s）；
    /// ③ 未命中/第二状态/坏读数守卫（其余 45 条不变）；④ 宿主测量检测接线（Core 单源、零散写字面量）；
    /// ⑤ 变异反例（缺一条表行／锁仍用第一状态长度／段数只算 1）。</para>
    /// </summary>
    public sealed class BossTrueBodyBa6Tests
    {
        // N1 第一手数值（forensics-boss-anim-events.tsv:41-42 / state_graph.txt:160-163）
        private const int FirstHashL = unchecked((int)3928477076);   // 'attack Chain Slam L Double First'
        private const int FirstHashR = 1192141944;                  // 'attack Chain Slam R Double First'
        private const int SecondHashL = unchecked((int)3020608576); // 'attack Chain Slam L Double Second'
        private const int SecondHashR = 488330106;                  // 'attack Chain Slam R Double Second'
        private const float FirstStateLen = 3.6666667f;             // clip 3.6666667 / 倍率 1.0
        private const float ExpectedLock = 4.6281f;                 // N1 总墙钟 ≈4.628
        private const float ExpectedFirstHit = 1.42857f;            // N1 第一段 ≈1.429
        private const float ExpectedSecondHit = 2.76303f;           // N1 第二段 ≈2.763
        private const string MeasureSignature = "private void UpdateCastLockMeasurement()";

        // ============================================================================================
        // ① OB-13 · 烘焙表快照（2 条 N1）
        // ============================================================================================

        [Fact]
        public void OB13_BakedTable_HasExactlyTwoRows_MatchingN1()
        {
            Assert.Equal(2, MonsterAttackChainRules.Count);
            Assert.Equal(2, MonsterAttackChainRules.Descriptors.Count);

            var l = MonsterAttackChainRules.Descriptors[0];
            Assert.Equal("S08", l.SoulId);
            Assert.Equal("attack_chain_slamL_double", l.TriggerName);
            Assert.Equal("attack Chain Slam L Double First", l.FirstStateName);
            Assert.Equal(FirstHashL, l.FirstStateHash);
            Assert.Equal("Attack Chain Slam L", l.FirstClipName);
            Assert.Equal(3.6666667f, l.FirstClipLength, 4);
            Assert.Equal(1.0f, l.FirstStateSpeed, 4);
            Assert.Equal(1.4285715f, l.FirstHitClipTime, 4);
            Assert.Equal("attack Chain Slam L Double Second", l.SecondStateName);
            Assert.Equal(SecondHashL, l.SecondStateHash);
            Assert.Equal("Attack Chain Slam R", l.SecondClipName);
            Assert.Equal(3.6666667f, l.SecondClipLength, 4);
            Assert.Equal(1.2f, l.SecondStateSpeed, 4);
            Assert.Equal(1.4285715f, l.SecondHitClipTime, 4);
            Assert.Equal(0.56f, l.ExitTimeRatio, 4);
            Assert.Equal(0.4f, l.TransitionDurationSeconds, 4);
            Assert.Equal(0.1573458f, l.DestinationOffsetRatio, 5);

            var r = MonsterAttackChainRules.Descriptors[1];
            Assert.Equal("S08", r.SoulId);
            Assert.Equal("attack_chain_slamR_double", r.TriggerName);
            Assert.Equal("attack Chain Slam R Double First", r.FirstStateName);
            Assert.Equal(FirstHashR, r.FirstStateHash);
            Assert.Equal("Attack Chain Slam R", r.FirstClipName);
            Assert.Equal(3.6666667f, r.FirstClipLength, 4);
            Assert.Equal(1.0f, r.FirstStateSpeed, 4);
            Assert.Equal(1.4285715f, r.FirstHitClipTime, 4);
            Assert.Equal("attack Chain Slam R Double Second", r.SecondStateName);
            Assert.Equal(SecondHashR, r.SecondStateHash);
            Assert.Equal("Attack Chain Slam L", r.SecondClipName);
            Assert.Equal(3.6666667f, r.SecondClipLength, 4);
            Assert.Equal(1.2f, r.SecondStateSpeed, 4);
            Assert.Equal(1.4285715f, r.SecondHitClipTime, 4);
            Assert.Equal(0.56f, r.ExitTimeRatio, 4);
            Assert.Equal(0.4f, r.TransitionDurationSeconds, 4);
            Assert.Equal(0.1573458f, r.DestinationOffsetRatio, 5);

            // 两个第一状态 hash 互异（表行不重复）
            Assert.NotEqual(l.FirstStateHash, r.FirstStateHash);
            Assert.NotEqual(l.FirstStateHash, l.SecondStateHash);
            Assert.NotEqual(r.FirstStateHash, r.SecondStateHash);
        }

        [Fact]
        public void OB13_TableHashes_OnlyTwoFirstStates_EverythingElseMisses()
        {
            Assert.True(MonsterAttackChainRules.IsChainFirstState(FirstHashL));
            Assert.True(MonsterAttackChainRules.IsChainFirstState(FirstHashR));

            // 同一控制器的近邻状态（m_TOS 同批取证）与第二状态hash 都不得误命中：
            //   'attack Chain Slam L' 2442884484／'attack Chain Slam R' 1804880103／
            //   'attack Double Sweep' 1140434272／'attack_chain_flurry' 1283911265／
            //   'attack_chain_slamL' 1602244373／'attack_chain_slamR' 2777641590
            int[] neighbours =
            {
                unchecked((int)2442884484), 1804880103, SecondHashL, SecondHashR,
                1140434272, 1283911265, 1602244373, unchecked((int)2777641590),
                0, -1, int.MinValue, int.MaxValue,
            };
            for (int i = 0; i < neighbours.Length; i++)
            {
                Assert.False(MonsterAttackChainRules.IsChainFirstState(neighbours[i]),
                    "非串联第一状态 hash 不得命中: " + neighbours[i]);
                var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(neighbours[i], FirstStateLen);
                Assert.False(res.Chained);
                Assert.Equal(0f, res.LockSeconds, 4);
                Assert.Empty(res.SegmentSeconds);
                Assert.Empty(res.SegmentHitRatios);
            }
        }

        // ============================================================================================
        // ② OB-13 · ResolveChainedLockAndSegments 真值表
        // ============================================================================================

        [Theory]
        [InlineData(FirstHashL)]
        [InlineData(FirstHashR)]
        public void OB13_TruthTable_LockEqualsWholeChain_TwoMergedSegments(int stateHash)
        {
            var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(stateHash, FirstStateLen);

            Assert.True(res.Chained);
            // 锁窗＝整链总墙钟≈4.628（不是第一状态 3.667）
            Assert.Equal(ExpectedLock, res.LockSeconds, 2);
            Assert.True(res.LockSeconds - FirstStateLen > 0.9f,
                "联动锁窗必须比第一状态长 ≈0.96s（早放≈0.96s 即必红）");
            // 两段命中合并：[1.429, 2.763]
            Assert.Equal(2, res.SegmentSeconds.Length);
            Assert.Equal(ExpectedFirstHit, res.SegmentSeconds[0], 3);
            Assert.Equal(ExpectedSecondHit, res.SegmentSeconds[1], 2);
            Assert.True(res.SegmentSeconds[1] > res.SegmentSeconds[0]);
            Assert.True(res.SegmentSeconds[1] < res.LockSeconds);
            // 比例派生：段时刻 ÷ 锁窗；下游既有「实测长度 × 比例」复算必须精确回到两段时刻
            Assert.Equal(2, res.SegmentHitRatios.Length);
            Assert.Equal(res.SegmentSeconds[0] / res.LockSeconds, res.SegmentHitRatios[0], 5);
            Assert.Equal(res.SegmentSeconds[1] / res.LockSeconds, res.SegmentHitRatios[1], 5);

            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(
                res.LockSeconds, 1.0f, res.SegmentHitRatios);
            Assert.Equal(2, delays.Length);
            Assert.Equal(res.SegmentSeconds[0], delays[0], 3);
            Assert.Equal(res.SegmentSeconds[1], delays[1], 3);

            // 对照旧单状态口径：锁=3.667、只排 1 段 1.429（漏第二段、早放≈0.96s）
            float[] oldDelays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(
                FirstStateLen, 1.0f, new[] { 1.4285715f / FirstStateLen });
            Assert.Single(oldDelays);
            Assert.Equal(1.4285715f, oldDelays[0], 3);
            int quality;
            float oldLock = TrueFormCastAnimRules.ResolveLockSeconds(FirstStateLen, 1f, 1f, out quality);
            Assert.Equal(FirstStateLen, oldLock, 3);
            Assert.True(res.LockSeconds - oldLock > 0.9f);
        }

        [Fact]
        public void OB13_MeasuredLengthScalesChain_AndBadReadingFallsBackToBaked()
        {
            // 实测第一状态减半 ⇒ 整链按同一系数减半（animator.speed/状态倍率折算一致）
            var half = MonsterAttackChainRules.ResolveChainedLockAndSegments(FirstHashL, FirstStateLen * 0.5f);
            Assert.True(half.Chained);
            Assert.Equal(ExpectedLock * 0.5f, half.LockSeconds, 2);
            Assert.Equal(2, half.SegmentSeconds.Length);
            Assert.Equal(ExpectedFirstHit * 0.5f, half.SegmentSeconds[0], 3);
            Assert.Equal(ExpectedSecondHit * 0.5f, half.SegmentSeconds[1], 2);

            // 坏读数（NaN/Inf/≤0）⇒ 回退烘焙长度（scale=1），绝不产出 NaN
            float[] bad = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f };
            for (int i = 0; i < bad.Length; i++)
            {
                var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(FirstHashR, bad[i]);
                Assert.True(res.Chained);
                Assert.False(float.IsNaN(res.LockSeconds) || float.IsInfinity(res.LockSeconds));
                Assert.Equal(ExpectedLock, res.LockSeconds, 2);
                Assert.Equal(2, res.SegmentSeconds.Length);
                Assert.Equal(ExpectedSecondHit, res.SegmentSeconds[1], 2);
            }
        }

        // ============================================================================================
        // ③ OB-13 · 宿主测量检测接线（Core 单源／零散写字面量／复用 AppliesTo）
        // ============================================================================================

        [Fact]
        public void OB13_HostMeasurement_DetectsChainFirstState_AndFollowsThroughCore()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string core = ReadCode("src/Core/MonsterAttackChainRules.cs");
            string measure = SourceLockKit.ExtractMethodBody(anim, MeasureSignature);

            Assert.True(HostChainFollowInvariant(measure, core),
                "测量帧必须查 Core 串联表（状态短名 hash），命中即把 length 换成整链总墙钟、命中比例换成链合并两段");
            // 状态身份：ReadNext 读 next 状态短名 hash，ReadCurrent 读 current 状态短名 hash
            Assert.Contains("int settledStateHash = settle == TrueFormCastMeasureRules.MeasureSettleReadNext", measure);
            Assert.Contains("_anim.GetNextAnimatorStateInfo(0).shortNameHash", measure);
            Assert.Contains("current.shortNameHash", measure);
            // 超预算回落分支不查表（保持「超预算送 0f 无效读数交 Core 坏值门」的既有口径）
            int fallbackGuard = measure.IndexOf("if (settle != TrueFormCastMeasureRules.MeasureSettleFallback)", StringComparison.Ordinal);
            int chainCall = measure.IndexOf("MonsterAttackChainRules.ResolveChainedLockAndSegments(settledStateHash, length)", StringComparison.Ordinal);
            Assert.True(fallbackGuard > 0 && chainCall > fallbackGuard,
                "串联表查询必须被「非 Fallback」守卫包住");

            // 单源纪律：宿主测量体不得散写烘焙数值/状态 hash（烘焙值只在 Core 表）
            string[] forbidden =
            {
                "4.628", "4.63", "2.763", "1.429", "3.666", "3.667", "0.56", "0.157",
                "3928477076", "1192141944", "-366490220", "Chain Slam L Double First", "Chain Slam R Double First",
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], measure);
                Assert.DoesNotContain(forbidden[i], anim);
            }
            Assert.DoesNotContain("GetTransition", measure);
            Assert.DoesNotContain("AnimatorController", measure);

            // 复用 BA5 已放开的 AppliesTo：S08 过模板门（Boss 进链路 ⇒ 走同一测量通道）
            Assert.True(MonsterAttackTemplateRules.AppliesTo("S08"));
            string runtime = ReadCode("src/BeastAttackRuntime.cs");
            Assert.Contains("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;", runtime);
        }

        [Fact]
        public void OB13_TemplateScheduling_ConsumesChainedLockAndRatios_EndToEndFormula()
        {
            // 验证现有下游链路（不改一行下游）在拿到串联测量后怎么落：
            // 锁窗 ResolveLockSeconds(4.628, fallback, speed=1) ⇒ runtime 4.628；
            // 命中排程 ResolveStrikeDelaySeconds(4.628, speed, ratios) ⇒ [1.429, 2.763] 两段。
            var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(FirstHashL, FirstStateLen);
            int quality;
            float lockSeconds = TrueFormCastAnimRules.ResolveLockSeconds(
                res.LockSeconds, MonsterAttackTimingRules.FallbackAttackLengthSeconds, 1.0f, out quality);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, quality);
            Assert.Equal(ExpectedLock, lockSeconds, 2);
            Assert.True(lockSeconds <= TrueFormCastAnimRules.MaxLockSeconds);

            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(lockSeconds, 1.0f, res.SegmentHitRatios);
            Assert.Equal(2, delays.Length);
            Assert.Equal(ExpectedFirstHit, delays[0], 3);
            Assert.Equal(ExpectedSecondHit, delays[1], 2);
            Assert.True(delays[1] < MonsterAttackTimingRules.HardDropSeconds);

            // 速度门失效时诚实回落（由 Core 判据决定，不是串联表绕过速度门）：锁回分档兜底、单段
            float fallbackLock = TrueFormCastAnimRules.ResolveLockSeconds(
                res.LockSeconds, MonsterAttackTimingRules.FallbackAttackLengthSeconds, 0.0f, out quality);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, quality);
            Assert.Equal(MonsterAttackTimingRules.FallbackAttackLengthSeconds, fallbackLock, 3);
        }

        // ============================================================================================
        // ④ 变异反例（源码层，自证变异发生 + 谓词判红）
        // ============================================================================================

        private static bool HostChainFollowInvariant(string measureBody, string coreCode)
        {
            int retry = measureBody.IndexOf("if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return;", StringComparison.Ordinal);
            int readNext = measureBody.IndexOf(
                "if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;",
                StringComparison.Ordinal);
            int readCurrent = measureBody.IndexOf(
                "else if (settle == TrueFormCastMeasureRules.MeasureSettleReadCurrent) length = current.length;",
                StringComparison.Ordinal);
            int chainCall = measureBody.IndexOf(
                "MonsterAttackChainRules.ResolveChainedLockAndSegments(settledStateHash, length)", StringComparison.Ordinal);
            int lockAssign = measureBody.IndexOf("length = chain.LockSeconds;", StringComparison.Ordinal);
            int ratioAssign = measureBody.IndexOf("_castMeasureHitRatios = chain.SegmentHitRatios;", StringComparison.Ordinal);
            int clearFrame = measureBody.IndexOf("_castMeasureFrame = -1;", StringComparison.Ordinal);
            int publish = measureBody.IndexOf("PublishMeasuredAttackLength(length);", StringComparison.Ordinal);
            int report = measureBody.IndexOf("TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);", StringComparison.Ordinal);

            bool hostOrder = retry > 0 && readNext > retry && readCurrent > readNext
                && chainCall > readCurrent && lockAssign > chainCall && ratioAssign > lockAssign
                && clearFrame > ratioAssign && publish > clearFrame && report > publish;
            return hostOrder && ChainTableInvariant(coreCode);
        }

        private static bool ChainTableInvariant(string coreCode)
        {
            return CountOf(coreCode, "new MonsterAttackChainDescriptor(") == 2
                && coreCode.Contains("\"attack Chain Slam L Double First\"")
                && coreCode.Contains("\"attack Chain Slam R Double First\"")
                && coreCode.Contains("private const int FirstHashL = unchecked((int)3928477076);")
                && coreCode.Contains("private const int FirstHashR = unchecked((int)1192141944);")
                && coreCode.Contains("float[] segments = new float[2];")
                && coreCode.Contains("segments[0] = firstSegment;")
                && coreCode.Contains("segments[1] = secondSegment;");
        }

        [Fact]
        public void OB13_Mutation_MissingTableRow_S08L_NoLongerChains_IsCaught()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string core = ReadCode("src/Core/MonsterAttackChainRules.cs");
            string measure = SourceLockKit.ExtractMethodBody(anim, MeasureSignature);
            Assert.True(HostChainFollowInvariant(measure, core), "正本必须先是绿的");

            // 变异①：烘焙表缺 S08#0 一条（删掉第一行 new MonsterAttackChainDescriptor 整块）⇒ 表完整性锁必红
            int row0 = core.IndexOf("new MonsterAttackChainDescriptor(", StringComparison.Ordinal);
            int row1 = core.IndexOf("new MonsterAttackChainDescriptor(", row0 + 1, StringComparison.Ordinal);
            Assert.True(row0 > 0 && row1 > row0, "定位两条描述符行失败");
            string missingRow = core.Remove(row0, row1 - row0);
            Assert.NotEqual(core, missingRow);
            Assert.False(HostChainFollowInvariant(measure, missingRow), "烘焙表缺一条后锁必须判红");

            // 行为后果（缺 S08#0 ⇒ 不链 ⇒ 锁只算第一状态 3.667、段只 1 段 1.429）：
            // 用未命中路径等价演示：Chained=false ⇒ 调用方留旧口径
            var fallback = MonsterAttackChainRules.ResolveChainedLockAndSegments(0, FirstStateLen);
            Assert.False(fallback.Chained);
            int quality;
            Assert.Equal(FirstStateLen, TrueFormCastAnimRules.ResolveLockSeconds(FirstStateLen, 1f, 1f, out quality), 3);
        }

        [Fact]
        public void OB13_Mutation_LockStillUsesFirstStateLength_EarlyRelease_IsCaught()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string core = ReadCode("src/Core/MonsterAttackChainRules.cs");
            string measure = SourceLockKit.ExtractMethodBody(anim, MeasureSignature);

            // 变异②：锁窗仍用第一状态长度（去掉 length = chain.LockSeconds）⇒ 早放≈0.96s，接线锁必红
            string mutated = measure.Replace("length = chain.LockSeconds;", "");
            Assert.NotEqual(measure, mutated);
            Assert.False(HostChainFollowInvariant(mutated, core), "锁窗退回第一状态长度后锁必须判红");
            Assert.True(ExpectedLock - FirstStateLen > 0.9f, "早放量必须 >0.9s（≈0.96s）");
        }

        [Fact]
        public void OB13_Mutation_OnlyOneSegment_MissesSecondHit_IsCaught()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string core = ReadCode("src/Core/MonsterAttackChainRules.cs");
            string measure = SourceLockKit.ExtractMethodBody(anim, MeasureSignature);

            // 变异③：段数只算 1（Core 表把 segments 改成单元素）⇒ 表/段完整性锁必红
            string mutated = core.Replace("float[] segments = new float[2];", "float[] segments = new float[1];");
            Assert.NotEqual(core, mutated);
            Assert.False(HostChainFollowInvariant(measure, mutated), "段数只算 1 后锁必须判红");

            // 行为后果：漏掉第二段（只剩第一段 1.429）⇒ 真值表判据必红
            var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(FirstHashL, FirstStateLen);
            float[] onlyFirst = { res.SegmentSeconds[0] };
            Assert.False(TruthTableInvariant(res.LockSeconds, onlyFirst), "单段（漏 2.763 第二段）必须被判红");
            Assert.True(TruthTableInvariant(res.LockSeconds, res.SegmentSeconds));
        }

        private static bool TruthTableInvariant(float lockSeconds, float[] segments)
        {
            return segments != null && segments.Length == 2
                && Math.Abs(lockSeconds - ExpectedLock) < 0.01f
                && Math.Abs(segments[0] - ExpectedFirstHit) < 0.01f
                && Math.Abs(segments[1] - ExpectedSecondHit) < 0.01f;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ReadCode(string relPath)
        {
            return SourceLockKit.StripComments(ReadRaw(relPath)).Replace("\r\n", "\n");
        }

        private static string ReadRaw(string relPath)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
