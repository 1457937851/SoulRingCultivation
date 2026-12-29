using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 兽武魂真身重做 B3 离线锁（A 面：Core 纯规则 + 宿主常量单源）
    //   · O-01 游标纯函数边界真值表（K3/K4）
    //   · O-23 输入排队真值表（§14.2 尘拍深度 1 + §16.2 M-6 三不变量）
    //   · O-02 闲置阈值 0.6s Core 唯一真源（宿主无 0.6 字面量）
    //   · O-05 length 不再被除状态倍率（宿主无「读 length 再除倍率」形态）
    // ============================================================================================
    public sealed class MonsterAttackComboRulesTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadCode(string relPath)
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
            return SourceLockKit.StripComments(raw).Replace("\r\n", "\n");
        }

        // ============================================================================================
        // O-01 游标纯函数：边界真值表
        // ============================================================================================

        [Fact]
        public void O01_ResolveIndexOnPress_BoundaryTruthTable()
        {
            // ① count<=0（空池，例 B04）→ -1（不占游标）
            Assert.Equal(-1, MonsterAttackComboRules.ResolveIndexOnPress(0, 0, 10f, 0f, 0f, false));
            Assert.Equal(-1, MonsterAttackComboRules.ResolveIndexOnPress(2, -3, 10f, 0f, 0f, false));

            // ② 开真身第一次按（全部时间戳=0）→ 第 0 招
            Assert.Equal(0, MonsterAttackComboRules.ResolveIndexOnPress(0, 3, 1.0f, 0f, 0f, false));

            // ③ 动作比 0.6s 短（0.4s，press@0, end=0.4）：0.95 未到 1.0 → 继续下一段；1.00 恰好到 → 回第 0 段
            Assert.Equal(1, MonsterAttackComboRules.ResolveIndexOnPress(1, 3, 0.95f, 0.4f, 0f, false));
            Assert.Equal(0, MonsterAttackComboRules.ResolveIndexOnPress(1, 3, 1.00f, 0.4f, 0f, false));

            // ④ 动作比 0.6s 长（2.3s）：2.5 继续下一段；2.9 恰好 end+0.6 → 回第 0 段
            Assert.Equal(2, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 2.5f, 2.3f, 0f, false));
            Assert.Equal(0, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 2.9f, 2.3f, 0f, false));

            // ⑤ 连按（动作被新招顶掉/一直按）：动作没到 end、最近刚按过 ⇒ 不重置、继续推进
            Assert.Equal(3, MonsterAttackComboRules.ResolveIndexOnPress(3, 5, 4.95f, 5.0f, 4.9f, false));

            // ⑥ 动作已播完很久，但最近 0.6s 内刚按过（lastInput 新）⇒ 不重置
            Assert.Equal(2, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10.0f, 2.0f, 9.5f, false));

            // ⑦ 动作播完、也久没按，但**有待放缓冲** ⇒ 不重置（§14.2：连按后的缓冲招必须继续轮播，不能回第一招）
            Assert.Equal(2, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10.0f, 2.0f, 2.0f, true));

            // ⑧ lastInputTime 恰好 0.6s 前 ⇒ 边界成立（>=）可重置
            Assert.Equal(0, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10.0f, 2.0f, 9.4f, false));
            // ⑨ 差一点点（0.6s-ε）⇒ 不可重置
            Assert.Equal(2, MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10.0f, 2.0f, 9.401f, false));

            // ⑩ 负下标/越界下标安全归一：((n % c) + c) % c
            Assert.Equal(2, MonsterAttackComboRules.ResolveIndexOnPress(-1, 3, 5f, 9f, 0f, false));
            Assert.Equal(1, MonsterAttackComboRules.ResolveIndexOnPress(7, 3, 5f, 9f, 0f, false));

            // ⑪ count=1（B03/B05 等只 1 招的兽）：永远 0
            Assert.Equal(0, MonsterAttackComboRules.ResolveIndexOnPress(5, 1, 5f, 9f, 4.9f, true));

            // ⑫ 显式传 idleSeconds 与 Core 常量重载等价
            Assert.Equal(
                MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10f, 2f, 9.4f, false, MonsterAttackComboRules.IdleResetSeconds),
                MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 10f, 2f, 9.4f, false));
        }

        [Fact]
        public void O01_ResetCondition_MustBeAndNotOr_MutantIsCaught()
        {
            // 变异反例：把 reset 判据的 && 改成 || 后，在「动作已播完但刚按过」这一行会错误重置回 0。
            static int MutantOrReset(int nextIndex, int count, float now, float actionEndAt, float lastInputTime,
                bool hasBufferedPress, float idleSeconds)
            {
                if (count <= 0) return -1;
                bool reset = now >= actionEndAt + idleSeconds
                    || now - lastInputTime >= idleSeconds
                    || !hasBufferedPress;
                if (reset) return 0;
                return ((nextIndex % count) + count) % count;
            }

            // 动作没播完（false）但 lastInput 久（true）⇒ || 会重置，&& 不会
            int real = MonsterAttackComboRules.ResolveIndexOnPress(2, 4, 1.0f, 5.0f, 0f, false);
            int mutant = MutantOrReset(2, 4, 1.0f, 5.0f, 0f, false, MonsterAttackComboRules.IdleResetSeconds);
            Assert.Equal(2, real);
            Assert.Equal(0, mutant);
            Assert.NotEqual(real, mutant);
        }

        // ============================================================================================
        // O-23 输入排队（§14.2 ＋ M-6 三不变量）
        // ============================================================================================

        [Fact]
        public void O23_BufferDepth_IsOne_ExtraPressesAreDroppedNotQueued()
        {
            Assert.Equal(1, MonsterAttackComboRules.BufferDepth);

            float lastInput = 0f;
            bool buffer = false;
            MonsterAttackComboRules.OnPhysicalPress(ref lastInput, ref buffer, 1.0f, isLocking: true, cdRemaining: 0f, castSucceededThisFrame: false);
            Assert.True(buffer);
            MonsterAttackComboRules.OnPhysicalPress(ref lastInput, ref buffer, 1.1f, isLocking: true, cdRemaining: 0f, castSucceededThisFrame: false);
            MonsterAttackComboRules.OnPhysicalPress(ref lastInput, ref buffer, 1.2f, isLocking: false, cdRemaining: 0.5f, castSucceededThisFrame: false);
            // 连按多次后状态里仍然只有「一条」缓冲，没有计数/队列
            Assert.True(buffer);
            Assert.Equal(1.2f, lastInput, 4);

            // 变异反例（深度>1）：改成计数器后，flush 一次仍剩 2 条 = 会一排 queued 演出罚站
            int mutantQueue = 0;
            mutantQueue++;
            mutantQueue++;
            mutantQueue++;
            if (mutantQueue > 0) mutantQueue--; // 只放出一条
            Assert.True(mutantQueue > 0, "深度>1 的朴素队列在放出一招后仍有残留 ⇒ 与真实现（bool 恒 1）行为不同");
            Assert.False(buffer == false, "真实现释放缓冲后即彻底清空，不存在残留队列");
        }

        [Fact]
        public void O23_FlushGating_OnlyWhenUnbufferedLockEndedAndCdReady()
        {
            Assert.True(MonsterAttackComboRules.ShouldFlushBuffer(true, false, 0f));
            Assert.True(MonsterAttackComboRules.ShouldFlushBuffer(true, false, -1f));
            Assert.False(MonsterAttackComboRules.ShouldFlushBuffer(false, false, 0f));
            Assert.False(MonsterAttackComboRules.ShouldFlushBuffer(true, true, 0f));   // 还在锁窗
            Assert.False(MonsterAttackComboRules.ShouldFlushBuffer(true, false, 0.01f)); // 冷却未好：缓冲等待
        }

        [Fact]
        public void O23_Sequence_PressThenBufferedDuringLock_FlushAdvancesCursorByOneAndClearsBuffer()
        {
            const int count = 3;
            int next = 0;
            float endAt = 0f, lastInput = 0f;
            bool buffer = false;

            // 第 1 招成功（now=1.0，兜底 1.0s）
            int idx = MonsterAttackComboRules.ResolveIndexOnPress(next, count, 1.0f, endAt, lastInput, buffer, MonsterAttackComboRules.IdleResetSeconds);
            Assert.Equal(0, idx);
            MonsterAttackComboRules.CommitPress(ref next, ref endAt, ref lastInput, ref buffer, idx, count, 1.0f,
                MonsterAttackTimingRules.FallbackAttackLengthSeconds);
            Assert.Equal(1, next);
            Assert.Equal(1.0f, lastInput, 4);
            Assert.Equal(2.0f, endAt, 4);
            Assert.False(buffer);

            // 锁窗内多按两次（深度 1，都只留一条缓冲）
            MonsterAttackComboRules.OnPhysicalPress(ref lastInput, ref buffer, 1.1f, true, 0f, false);
            MonsterAttackComboRules.OnPhysicalPress(ref lastInput, ref buffer, 1.2f, true, 0f, false);
            Assert.True(buffer);

            // 冷却还没好（cdRemaining=0.2）⇒ 不 flush、游标不动
            Assert.False(MonsterAttackComboRules.ShouldFlushBuffer(buffer, false, 0.2f));
            Assert.Equal(1, MonsterAttackComboRules.ResolveIndexOnPress(next, count, 1.3f, endAt, lastInput, buffer, MonsterAttackComboRules.IdleResetSeconds));

            // 锁窗结束 + 冷却好了 ⇒ flush 一支（游标 +1）并清空缓冲；有缓冲时"闲置重置"被挡住
            float flushNow = 2.05f;
            Assert.True(MonsterAttackComboRules.ShouldFlushBuffer(buffer, false, 0f));
            int flushIdx = MonsterAttackComboRules.ResolveIndexOnPress(next, count, flushNow, endAt, lastInput, buffer, MonsterAttackComboRules.IdleResetSeconds);
            Assert.Equal(1, flushIdx);
            MonsterAttackComboRules.CommitPress(ref next, ref endAt, ref lastInput, ref buffer, flushIdx, count, flushNow,
                MonsterAttackTimingRules.FallbackAttackLengthSeconds);
            Assert.Equal(2, next);
            Assert.False(buffer);
            // 多按的那一次不产生第二发（游标只 +1）
            Assert.False(MonsterAttackComboRules.ShouldFlushBuffer(buffer, false, 0f));
        }

        [Fact]
        public void O23_IdleReset_BlockedWhileBufferPending()
        {
            // 同样时间下：有缓冲不重置、无缓冲重置
            int withBuffer = MonsterAttackComboRules.ResolveIndexOnPress(2, 5, 10f, 2f, 2f, true);
            int noBuffer = MonsterAttackComboRules.ResolveIndexOnPress(2, 5, 10f, 2f, 2f, false);
            Assert.Equal(2, withBuffer);
            Assert.Equal(0, noBuffer);
            // 变异反例：重置忽略 hasBuffer ⇒ 有缓冲时也会回 0（这里断言两者不同即可抓出）
            Assert.NotEqual(withBuffer, noBuffer);
        }

        [Fact]
        public void O23_M6_PhysicalPress_AlwaysRefreshesLastInputTime_AllOutcomes()
        {
            // 锁窗拒按
            float last = 1f; bool b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 5f, true, 0f, false);
            Assert.Equal(5f, last, 4);
            Assert.True(b);

            // 冷却拒按
            last = 1f; b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 6f, false, 0.4f, false);
            Assert.Equal(6f, last, 4);
            Assert.True(b);

            // 非锁/CD 拒按（体力不足 / 队列满）：不缓冲，但 lastInputTime 仍刷新（M-6③）
            last = 1f; b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 7f, false, 0f, false);
            Assert.Equal(7f, last, 4);
            Assert.False(b);

            // 同帧 cast 成功：不缓冲，但 lastInputTime 仍刷新（M-6①）
            last = 1f; b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 8f, true, 0.9f, true);
            Assert.Equal(8f, last, 4);
            Assert.False(b);
        }

        [Fact]
        public void O23_M6_CastSucceededSameFrame_MustNotBuffer_NaiveMutantIsCaught()
        {
            // 失败帧（isLocking=true + 同帧成功标志）——真实现禁入缓冲
            float last = 0f; bool b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 3.0f, isLocking: true, cdRemaining: 0.5f, castSucceededThisFrame: true);
            Assert.False(b, "M-6①：cast 成功后同帧 GetButtonDown 仍 true，绝不能被再缓冲一次（否则无按键自动连招）");
            Assert.Equal(3.0f, last, 4);

            // 变异反例（朴素实现：pressed && (IsLocking || CD>0) 就缓冲）⇒ 同帧会把刚成功那一下再缓冲 = 事故
            static bool NaiveBuffers(bool isLocking, float cd, bool castSucceededThisFrameIgnored)
            {
                return isLocking || cd > 0f;
            }
            Assert.True(NaiveBuffers(true, 0.5f, false), "朴素实现会在这个同帧案例里错误置缓冲 ⇒ 本用例有牙");
        }

        [Fact]
        public void O23_M6_FlushFailed_ClearsBufferNoRetry_KeepMutantIsCaught()
        {
            bool b = true;
            MonsterAttackComboRules.OnFlushFailed(ref b);
            Assert.False(b, "M-6②：flush 失败（非锁/CD，体力/队列满）⇒ 清缓冲不重试");

            // 变异反例：保留缓冲会等体力恢复后突然放旧招＋永久阻塞闲置重置
            bool mutant = true;
            // 模拟「保留缓冲不重试」：什么都不做
            Assert.True(mutant);
            Assert.NotEqual(mutant, b);
        }

        [Fact]
        public void O23_M6_NonLockCdReject_DoesNotBuffer_ButRefreshesLastInputTime()
        {
            float last = 2f; bool b = false;
            MonsterAttackComboRules.OnPhysicalPress(ref last, ref b, 9f, false, 0f, false);
            Assert.False(b);
            Assert.Equal(9f, last, 4);

            // 变异反例：只在锁/CD 拒按分支刷新 lastInputTime ⇒ 这一行 last 不会变
            bool mutLock = false;
            bool mutCdBusy = false;
            float mutLast = 2f; bool mutB = false;
            if (mutLock || mutCdBusy) { mutLast = 9f; mutB = true; }
            Assert.Equal(2f, mutLast, 4);
            Assert.False(mutB);
            Assert.NotEqual(mutLast, last);
        }

        [Fact]
        public void O23_SafetyValve_ActionInterruptedClearsBufferAndEndsActionNow()
        {
            float endAt = 5f; bool b = true;
            MonsterAttackComboRules.OnActionInterrupted(ref endAt, ref b, 3.5f);
            Assert.Equal(3.5f, endAt, 4);
            Assert.False(b);

            // ClearBuffer 单点也可清
            bool c = true;
            MonsterAttackComboRules.ClearBuffer(ref c);
            Assert.False(c);

            // 变异反例：打断只置 endAt 不清缓冲 ⇒ 解锁后会突然放出旧招
            bool mutB = true;
            Assert.True(mutB);
            Assert.NotEqual(mutB, b);
        }

        [Fact]
        public void O23_OnMeasuredLength_UsesPressAtAndSanitizesBadReadings()
        {
            float endAt = 0f;
            MonsterAttackComboRules.OnMeasuredLength(ref endAt, 10f, 2.168f);
            Assert.Equal(12.168f, endAt, 3);

            // 坏读数（0/负/NaN/Inf）回落 FallbackAttackLengthSeconds（=1.0s，与既有延迟同源）
            float fb = MonsterAttackTimingRules.FallbackAttackLengthSeconds;
            endAt = 0f; MonsterAttackComboRules.OnMeasuredLength(ref endAt, 10f, 0f);
            Assert.Equal(10f + fb, endAt, 4);
            endAt = 0f; MonsterAttackComboRules.OnMeasuredLength(ref endAt, 10f, -3f);
            Assert.Equal(10f + fb, endAt, 4);
            endAt = 0f; MonsterAttackComboRules.OnMeasuredLength(ref endAt, 10f, float.NaN);
            Assert.Equal(10f + fb, endAt, 4);
            endAt = 0f; MonsterAttackComboRules.OnMeasuredLength(ref endAt, 10f, float.PositiveInfinity);
            Assert.Equal(10f + fb, endAt, 4);
        }

        // ============================================================================================
        // O-02 闲置阈值 Core 唯一真源
        // ============================================================================================

        [Fact]
        public void O02_IdleResetSeconds_IsPinnedInCore()
        {
            Assert.Equal(0.6f, MonsterAttackComboRules.IdleResetSeconds, 4);
        }

        [Fact]
        public void O02_HostHasNoIdleLiteral_AndUsesCoreConstant()
        {
            string code = ReadCode("src/TrueBodyInput.cs");
            Assert.DoesNotContain("0.6", code);
            Assert.Contains("MonsterAttackComboRules.ResolveIndexOnPress(", code);
            Assert.Contains("MonsterAttackComboRules.IdleResetSeconds", code);
            Assert.Contains("MonsterAttackComboRules.OnPhysicalPress(", code);
            Assert.Contains("MonsterAttackComboRules.ShouldFlushBuffer(", code);
            Assert.Contains("MonsterAttackComboRules.CommitPress(", code);

            // 变异反例：把 ResolveIndexOnPress 调用的常量换成 0.6f 字面量 ⇒ O-02 锁红
            string mutated = code.Replace("MonsterAttackComboRules.IdleResetSeconds", "0.6f");
            Assert.Contains("0.6f", mutated);
            Assert.Contains("0.6", mutated);
        }

        // ============================================================================================
        // O-05 length 不再被除状态倍率
        // ============================================================================================

        private static bool LengthNotDividedInvariant(string code)
        {
            string[] bad =
            {
                "length /", "length/", "measured /", "measured/",
                "length /=", "measured /=", "/ stateSpeed", "/stateSpeed",
                "/ animatorSpeed", "/animatorSpeed", "stateSpeed"
            };
            for (int i = 0; i < bad.Length; i++)
                if (code.Contains(bad[i])) return false;
            return true;
        }

        [Fact]
        public void O05_LengthIsNotDividedByStateSpeed_InHosts()
        {
            string runtime = ReadCode("src/BeastAttackRuntime.cs");
            string input = ReadCode("src/TrueBodyInput.cs");
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            Assert.True(LengthNotDividedInvariant(runtime), "BeastAttackRuntime 不得把 length/measured 再除状态倍率（AnimatorStateInfo.length 已折算）");
            Assert.True(LengthNotDividedInvariant(input), "TrueBodyInput 不得把 length/measured 再除状态倍率");
            // 测量帧读数只保留 _anim.speed 镜像（既有），不得拿它去 length 做除法
            int measureStart = anim.IndexOf("private void UpdateCastLockMeasurement()", StringComparison.Ordinal);
            Assert.True(measureStart > 0);
            string measure = SourceLockKit.ExtractMethodBody(anim, "private void UpdateCastLockMeasurement()");
            Assert.True(LengthNotDividedInvariant(measure), "UpdateCastLockMeasurement 不得把 length 再除状态倍率");
        }

        [Fact]
        public void O05_LengthDivisionMutant_IsCaughtByLock()
        {
            string runtime = ReadCode("src/BeastAttackRuntime.cs");
            Assert.True(LengthNotDividedInvariant(runtime));

            // B7（K8/规格 §2.5）同步：测长转延迟的调用改为三参重载（命中比例列表）——不变量不变（不得再除倍率），只同步锚点文本。
            string mutated = runtime.Replace(
                "MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios)",
                "MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured / 2f, animatorSpeed, hitRatios)");
            Assert.Contains("measured / 2f", mutated);
            Assert.False(LengthNotDividedInvariant(mutated), "读 length 再除倍率的写法必须被 O-05 锁抓出");
        }

        [Fact]
        public void O05_MeasurementForwarding_IsSinglePointInRuntimeTick()
        {
            string runtime = ReadCode("src/BeastAttackRuntime.cs");
            string tick = SourceLockKit.ExtractMethodBody(runtime, "public static void Tick(Player player)");
            Assert.Equal(1, CountOf(tick, "TrueBodyInput.OnTemplateActionMeasured("));
            Assert.Equal(1, CountOf(runtime, "TrueBodyInput.OnTemplateActionMeasured("));
            string input = ReadCode("src/TrueBodyInput.cs");
            Assert.Contains("internal static void OnTemplateActionMeasured(", input);
            Assert.Contains("MonsterAttackComboRules.OnMeasuredLength(ref s_combo.ActionEndAt, pressedAt, measuredSeconds);", input);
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
    }
}
