using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B4 · 演出锁（K5/P10）离线锁（规格 v2.2 §2.2/§6.1 O-03/04/05）。
    ///
    /// <para>
    /// 三道防护（阻断级，缺一不可）：
    /// ① 速度有效性门：测量帧同时读 Animator.speed，speed≤0.05（含 NaN/Inf）⇒ 整次测量作废走兜底（不是钳）；
    /// ② 坏值门：measured&gt;MaxLockSeconds(10.0，B23 修·§45 由 8.0 抬来) ⇒ 判 Fallback 走兜底（不再判 Clamped 钳到上限）；
    /// ③ 六安全阀：死亡/受击硬直/传送/过场/退真身/真身到期 ⇒ 强制解锁＋清缓冲。
    /// 另：锁窗上限与轮换抑制窗解耦（O-04）、length 不再被除倍率（O-05）、模板招开锁入口不重打 trigger（T-05）、
    /// dd_trueanim 摘要回显测量帧 speed 与质量（M-3，零新增 catch）。
    /// </para>
    /// <para>
    /// 宿主侧（引用 Unity/BepInEx）只能源码锁：每条先 StripComments 再匹配，并配「变异真红」判据。
    /// </para>
    /// </summary>
    public sealed class TrueBodyReworkB4CastLockTests
    {
        private const string BodyInputSignature = "public static void Tick(Player player, SoulState soul)";
        private const string CastTemplateSignature =
            "private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)";
        private const string MeasureSignature = "private void UpdateCastLockMeasurement()";
        private const string MeasuredSignature =
            "public static void OnAnimLengthMeasured(Player source, float measuredSeconds, float animatorSpeed)";
        private const string LockEntrySignature = "public static void LockAfterTriggerFired(Player player, string trigger)";
        private const string ForceReleaseSignature = "public static void ForceRelease()";
        private const string ValveSignature = "private static void EnforceCastLockSafetyValves(Player player)";
        private const string SummarySignature = "public string GetSummaryLine()";
        private const string RuntimeTickSignature = "public static void Tick(Player player)";

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadCode(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            string raw = File.ReadAllText(path).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static string Body(string code, string signature)
        {
            return SourceLockKit.ExtractMethodBody(code, signature);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }

        // ============================================================================================
        // O-03 ① 速度有效性门（阻断级）
        // ============================================================================================

        [Fact]
        public void O03_SpeedAtOrBelowThreshold_InvalidatesEntireMeasurement_FallsBack_NotClamp()
        {
            Assert.Equal(0.05f, TrueFormCastAnimRules.MinTrustedAnimatorSpeed);
            float fallback = 1.0f;
            float[] untrusted = { 0f, 0.05f, 0.049f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            for (int i = 0; i < untrusted.Length; i++)
            {
                int q;
                float value = TrueFormCastAnimRules.ResolveLockSeconds(2.5f, fallback, untrusted[i], out q);
                Assert.Equal(fallback, value, 4);
                Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
            }
            // ★阻断级反例：端内实测 speed=0 时 len 爆成 15277.78 ⇒ 整次测量作废走兜底（≤兜底且 <2s，禁锁死）
            int q2;
            float doom = TrueFormCastAnimRules.ResolveLockSeconds(15277.78f, fallback, 0f, out q2);
            Assert.Equal(fallback, doom, 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q2);
            Assert.True(doom <= fallback + 0.0001f && doom < 2f, "speed=0/15277.78 不得把玩家锁死（<2s）");
            // 速度门独立有牙：测量值看着正常（1.2s）但 speed=0 也必须判废（不是只看 measured 是否超上限）
            int q3;
            float normalButSlow = TrueFormCastAnimRules.ResolveLockSeconds(1.2f, fallback, 0f, out q3);
            Assert.Equal(fallback, normalButSlow, 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q3);
            // 正例：speed 刚好在阈值上方（0.06）⇒ 读数可信，按实测锁
            int q4;
            Assert.Equal(2.5f, TrueFormCastAnimRules.ResolveLockSeconds(2.5f, fallback, 0.06f, out q4), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q4);
        }

        [Fact]
        public void O03_OverMaxWithTrustedSpeed_IsFallback_NotClamped_NeverLocksToCap()
        {
            int q;
            float value = TrueFormCastAnimRules.ResolveLockSeconds(15277.78f, 1.0f, 1.0f, out q);
            Assert.Equal(1.0f, value, 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
            Assert.NotEqual(TrueFormCastAnimRules.LockQualityClamped, q);
            Assert.True(value < 2f, "超上限不得按 8s 上限锁（旧 Clamped 行为是事故）");

            // 边界（B23 阈值修复·§45：8.0→10.0）：10.0 整属于可信；10.0001 判废走兜底
            Assert.Equal(10.0f, TrueFormCastAnimRules.ResolveLockSeconds(10.0f, 0.45f, 1.0f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q);
            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(10.0001f, 0.45f, 1.0f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
            // 最长 clip 6.333s（B27 attack_back_slam）在新上限内 ⇒ 按实测锁（证明 10.0 覆盖最长招）
            Assert.Equal(6.333f, TrueFormCastAnimRules.ResolveLockSeconds(6.333f, 1.0f, 1.0f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q);
        }

        [Fact]
        public void O03_B23Breath_8p571_TrustedAfterThresholdRaised_OldCap8WouldReject()
        {
            // B23 吐息（口径卡 §44.3/§45）：clip 6.0 ÷ 状态自带倍率 0.7 = 8.571s 是**真实墙钟状态时长**
            // （C-09：AnimatorStateInfo.length 已折算状态倍率、禁再除；B11 端内实测 castlen=8.57 castspeed=1.00）
            float breath = 6.0f / 0.7f; // ≈ 8.5714
            Assert.True(breath > 8.0f && breath <= TrueFormCastAnimRules.MaxLockSeconds);
            int q;
            float lockSeconds = TrueFormCastAnimRules.ResolveLockSeconds(breath, 1.0f, 1.0f, out q);
            Assert.Equal(breath, lockSeconds, 4);                        // 锁窗≈8.57（不再回落 0.9/1.0）
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q);   // 判 Runtime/可信（非 Fallback）
            // 对照旧口径（上限 8.0）：8.571 > 8.0 ⇒ 旧门判 Fallback 走兜底 1.0（B11 端内 castlock=0.94 的由来）
            Assert.True(breath > 8.0f, "变异体自证：旧上限 8.0 会把吐息 8.571 判为超上限坏值");
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, LegacyGateQuality(breath, 8.0f));
            Assert.Equal(1.0f, LegacyGateSeconds(breath, 1.0f, 8.0f), 4);
            // 防护不变：15277.78 仍判废走兜底（<2s）
            Assert.Equal(1.0f, TrueFormCastAnimRules.ResolveLockSeconds(15277.78f, 1.0f, 1.0f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
        }

        [Fact]
        public void O03_MaxLockThreshold_SourceLock_AndMutantBackTo8IsCaught()
        {
            string core = ReadCode("src/Core/TrueFormCastAnimRules.cs");
            Assert.Equal(10.0f, TrueFormCastAnimRules.MaxLockSeconds);
            Assert.True(MaxLockCoversWorstWallClockInvariant(core),
                "MaxLockSeconds 必须覆盖最长有效墙钟：最长 clip 6.333 ÷ 最小状态倍率 0.7 ≈ 9.05s（含吐息 8.571s）");
            // 变异反例：把上限写回 8.0（旧「只按 clip 6.333 推、未计状态倍率」的口径）⇒ 吐息 8.571 被拒，锁必须判红
            string backTo8 = core.Replace("public const float MaxLockSeconds = 10.0f;", "public const float MaxLockSeconds = 8.0f;");
            Assert.NotEqual(core, backTo8);
            Assert.False(MaxLockCoversWorstWallClockInvariant(backTo8), "MaxLockSeconds 写回 8.0 后覆盖锁必须判红");
        }

        [Fact]
        public void O03_Mutation_SpeedGateRemoved_IsCaught()
        {
            // 速度门「去判废」变异体：只留坏值门（忽略 animatorSpeed）⇒ 1.2s 这类「看着正常」的读数被放行；
            // 真规则必须判 Fallback（速度门独立有牙，不是只看 measured 是否超上限）
            int qReal;
            float real = TrueFormCastAnimRules.ResolveLockSeconds(1.2f, 0.45f, 0f, out qReal);
            Assert.Equal(0.45f, real, 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, qReal);
            float mutant = MutantResolveLockSeconds_NoSpeedGate(1.2f, 0.45f);
            Assert.Equal(1.2f, mutant, 4);
            Assert.NotEqual(real, mutant);
            // 15277.78 在变异体里仍被坏值门挡住 ⇒ 速度门的存在意义由 1.2s 这类读数区分（变异体可被真值表抓出）
            Assert.Equal(0.45f, MutantResolveLockSeconds_NoSpeedGate(15277.78f, 0.45f), 4);
        }

        private static int LegacyGateQuality(float measured, float legacyCap)
        {
            if (float.IsNaN(measured) || float.IsInfinity(measured) || measured <= 0f || measured > legacyCap)
                return TrueFormCastAnimRules.LockQualityFallback;
            return TrueFormCastAnimRules.LockQualityRuntime;
        }

        private static float LegacyGateSeconds(float measured, float fallback, float legacyCap)
        {
            return LegacyGateQuality(measured, legacyCap) == TrueFormCastAnimRules.LockQualityFallback ? fallback : measured;
        }

        private static float MutantResolveLockSeconds_NoSpeedGate(float measured, float fallback)
        {
            if (float.IsNaN(measured) || float.IsInfinity(measured) || measured <= 0f
                || measured > TrueFormCastAnimRules.MaxLockSeconds)
                return fallback;
            return measured;
        }

        private static bool MaxLockCoversWorstWallClockInvariant(string coreCode)
        {
            const string prefix = "public const float MaxLockSeconds = ";
            int at = coreCode.IndexOf(prefix, StringComparison.Ordinal);
            if (at < 0) return false;
            int start = at + prefix.Length;
            int end = coreCode.IndexOf('f', start);
            if (end <= start) return false;
            float cap;
            if (!float.TryParse(coreCode.Substring(start, end - start),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cap))
                return false;
            // 最长 clip 6.333 ÷ 最小状态倍率 0.7 ≈ 9.047；现役最坏吐息 6.0÷0.7=8.571
            return cap >= 6.333f / 0.7f && cap >= 6.0f / 0.7f;
        }

        [Fact]
        public void O03_OldOverloads_BehaveAsTrustedSpeed_AndStillApplyBadValueGate()
        {
            Assert.Equal(1.07f, TrueFormCastAnimRules.ResolveLockSeconds(1.07f, 0.45f), 4);
            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(10.5f, 0.45f), 4);
            int q;
            Assert.Equal(1.07f, TrueFormCastAnimRules.ResolveLockSeconds(1.07f, 0.45f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q);
            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(10.5f, 0.45f, out q), 4);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
        }

        [Fact]
        public void O03_BlockingMutant_LegacyClampOnly_WouldStillLockPlayerFor8Seconds()
        {
            // 变异反例（语义自证）：旧「忽略 speed + 超上限钳到 MaxLockSeconds」的算法，
            // 喂 speed=0 / len=15277.78 会锁 8 秒（≥2s = 仍属事故）；正体必须判废走兜底 <2s。
            float legacyLock = Math.Min(15277.78f, TrueFormCastAnimRules.MaxLockSeconds);
            Assert.True(legacyLock >= 2f, "变异体自证：旧的钳到上限行为会锁 ≥2 秒");

            int q;
            float actual = TrueFormCastAnimRules.ResolveLockSeconds(15277.78f, 1.0f, 0f, out q);
            Assert.True(actual <= 1.0f + 0.0001f && actual < 2f);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
        }

        // ============================================================================================
        // O-03 ③ 六安全阀（Core 判据）
        // ============================================================================================

        [Fact]
        public void O03_ShouldForceReleaseCastLock_TruthTable_CoversAllSixValves()
        {
            // 正常态（真身激活＋无异常）不触发
            Assert.False(TrueFormCastAnimRules.ShouldForceReleaseCastLock(false, false, false, false, true));
            // 五条异常输入各单独成立都要触发（死亡/受击硬直/传送/过场/真身不在=到期或收身）
            Assert.True(TrueFormCastAnimRules.ShouldForceReleaseCastLock(true, false, false, false, true));
            Assert.True(TrueFormCastAnimRules.ShouldForceReleaseCastLock(false, true, false, false, true));
            Assert.True(TrueFormCastAnimRules.ShouldForceReleaseCastLock(false, false, true, false, true));
            Assert.True(TrueFormCastAnimRules.ShouldForceReleaseCastLock(false, false, false, true, true));
            Assert.True(TrueFormCastAnimRules.ShouldForceReleaseCastLock(false, false, false, false, false));
            // 穷举 32 组合：结果 == 任一原因成立
            for (int mask = 0; mask < 32; mask++)
            {
                bool dead = (mask & 1) != 0;
                bool stagger = (mask & 2) != 0;
                bool tp = (mask & 4) != 0;
                bool cut = (mask & 8) != 0;
                bool active = (mask & 16) != 0;
                bool expected = dead || stagger || tp || cut || !active;
                Assert.Equal(expected, TrueFormCastAnimRules.ShouldForceReleaseCastLock(dead, stagger, tp, cut, active));
            }
        }

        private static bool ValveWiringInvariant(string inputCode, string runtimeCode, string runtimeHostCode)
        {
            string valve = Body(inputCode, ValveSignature);
            string tick = Body(inputCode, BodyInputSignature);
            string force = Body(runtimeCode, ForceReleaseSignature);
            string runtimeTick = Body(runtimeHostCode, RuntimeTickSignature);

            bool readsAllSignals = valve.Contains("player.IsDead()")
                && valve.Contains("player.IsStaggering()")
                && valve.Contains("player.IsTeleporting()")
                && valve.Contains("player.InCutscene()")
                && valve.Contains("TrueFormCastAnimRules.ShouldForceReleaseCastLock(");
            bool guard = valve.Contains("if (!TrueFormCastRuntime.IsLocking(player) && !s_combo.HasBufferedPress) return;");
            bool forcesUnlock = valve.Contains("TrueFormCastRuntime.ForceRelease();");
            bool clearsBuffer = valve.Contains(
                "MonsterAttackComboRules.OnActionInterrupted(ref s_combo.ActionEndAt, ref s_combo.HasBufferedPress, Time.time);");
            bool calledFromTickBeforeEarlyReturn = tick.IndexOf("EnforceCastLockSafetyValves(player);", StringComparison.Ordinal) > 0
                && tick.IndexOf("EnforceCastLockSafetyValves(player);", StringComparison.Ordinal)
                    < tick.IndexOf("if (player == null || soul == null || !IsActive) return;", StringComparison.Ordinal);
            // ForceRelease 必须作废待测量回传（否则下一帧回传把锁拉长 = 解锁失效）
            bool forceReleaseIsIrreversible = force.Contains("s_pendingMeasure = false;")
                && force.Contains("s_lockUntil = 0f;")
                && force.Contains("s_rotationUntil = 0f;");
            // 真身到期：BeastAttackRuntime 丢弃未结算招时锁窗一起清
            bool expiryClearsLock = runtimeTick.Contains("TrueFormCastRuntime.ForceRelease();");
            return readsAllSignals && guard && forcesUnlock && clearsBuffer
                && calledFromTickBeforeEarlyReturn && forceReleaseIsIrreversible && expiryClearsLock;
        }

        private static bool ResetClearsLockInvariant(string inputCode, string runtimeCode)
        {
            string reset = Body(inputCode, "public static void Reset()");
            string runtimeReset = Body(runtimeCode, "public static void Reset()");
            return reset.Contains("TrueFormCastRuntime.Reset();")
                && runtimeReset.Contains("s_caster = null;")
                && runtimeReset.Contains("s_lockUntil = 0f;")
                && runtimeReset.Contains("s_rotationUntil = 0f;")
                && runtimeReset.Contains("s_pendingMeasure = false;");
        }

        [Fact]
        public void O03_SixSafetyValves_HostWiringComplete_WithMutantsCaught()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string runtime = ReadCode("src/TrueFormCastRuntime.cs");
            string runtimeHost = ReadCode("src/BeastAttackRuntime.cs");

            Assert.True(ValveWiringInvariant(input, runtime, runtimeHost),
                "六安全阀接线不完整：硬直/传送/过场/到期必须与死亡共用 ForceRelease＋OnActionInterrupted，且 ForceRelease 必须作废待测量回传");
            // 退真身/切魂/退世界（既有清点）仍经 Reset → TrueFormCastRuntime.Reset
            Assert.True(ResetClearsLockInvariant(input, runtime));

            // 变异反例：删掉受击硬直信号 ⇒ 锁必须红
            string noStagger = input.Replace("player.IsStaggering()", "false");
            Assert.DoesNotContain("player.IsStaggering()", noStagger);
            Assert.False(ValveWiringInvariant(noStagger, runtime, runtimeHost), "去掉受击硬直安全阀后锁必须判红");

            // 变异反例：删掉传送信号 ⇒ 锁必须红
            string noTeleport = input.Replace("player.IsTeleporting()", "false");
            Assert.DoesNotContain("player.IsTeleporting()", noTeleport);
            Assert.False(ValveWiringInvariant(noTeleport, runtime, runtimeHost), "去掉传送安全阀后锁必须判红");

            // 变异反例：删掉过场信号 ⇒ 锁必须红
            string noCutscene = input.Replace("player.InCutscene()", "false");
            Assert.DoesNotContain("player.InCutscene()", noCutscene);
            Assert.False(ValveWiringInvariant(noCutscene, runtime, runtimeHost), "去掉过场安全阀后锁必须判红");

            // 变异反例：ForceRelease 漏清 s_pendingMeasure（下一帧测量回传会把锁拉长）⇒ 锁必须红
            string forceBody = Body(runtime, ForceReleaseSignature);
            string pendingMutated = forceBody.Replace("s_pendingMeasure = false;", "");
            Assert.DoesNotContain("s_pendingMeasure = false;", pendingMutated);
            string pendingNotCleared = runtime.Replace(forceBody, pendingMutated);
            Assert.False(ValveWiringInvariant(input, pendingNotCleared, runtimeHost), "ForceRelease 不作废待测量回传后锁必须判红");

            // 变异反例：安全阀不清缓冲（去掉 OnActionInterrupted）⇒ 锁必须红
            string noClear = input.Replace(
                "MonsterAttackComboRules.OnActionInterrupted(ref s_combo.ActionEndAt, ref s_combo.HasBufferedPress, Time.time);", "");
            Assert.DoesNotContain("OnActionInterrupted(ref s_combo.ActionEndAt", noClear);
            Assert.False(ValveWiringInvariant(noClear, runtime, runtimeHost), "安全阀不清缓冲后锁必须判红");

            // 变异反例：BeastAttackRuntime 到期丢弃分支不清锁 ⇒ 锁必须红
            string noExpiry = runtimeHost.Replace("TrueFormCastRuntime.ForceRelease();", "");
            Assert.DoesNotContain("TrueFormCastRuntime.ForceRelease();", Body(noExpiry, RuntimeTickSignature));
            Assert.False(ValveWiringInvariant(input, runtime, noExpiry), "真身到期丢弃分支清锁被删后锁必须判红");
        }

        // ============================================================================================
        // O-03 宿主测量通道（speed 一起发布＋判据在 Core＋探针回显 M-3）
        // ============================================================================================

        private static bool MeasurementSpeedWiringInvariant(string animCode, string runtimeCode)
        {
            string measure = Body(animCode, MeasureSignature);
            string measured = Body(runtimeCode, MeasuredSignature);

            int speedRead = measure.IndexOf("float animatorSpeed = _anim.speed;", StringComparison.Ordinal);
            int publish = measure.IndexOf("PublishMeasuredAttackLength(length);", StringComparison.Ordinal);
            int report = measure.IndexOf("TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);", StringComparison.Ordinal);
            bool readsAtMeasureFrame = speedRead > 0 && publish > 0 && report > 0 && speedRead < report && publish < report;
            bool coreDecides = measured.Contains(
                "TrueFormCastAnimRules.ResolveLockSeconds(measuredSeconds, s_pendingFallbackSeconds, animatorSpeed, out quality)");
            bool hostNoSelfJudge = !measured.Contains("MinTrustedAnimatorSpeed")
                && !measured.Contains("MaxLockSeconds")
                && !measured.Contains("IsNaN")
                && !measured.Contains("IsInfinity");
            bool recordsSpeed = measured.Contains("s_lastMeasuredSpeed = animatorSpeed;");
            return readsAtMeasureFrame && coreDecides && hostNoSelfJudge && recordsSpeed;
        }

        [Fact]
        public void O03_HostMeasurement_PublishesSpeedWithLength_AndCoreDecides()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string runtime = ReadCode("src/TrueFormCastRuntime.cs");
            Assert.True(MeasurementSpeedWiringInvariant(anim, runtime),
                "测量帧必须同时读 _anim.speed 并随长度一起回传；速度门/坏值门判据必须在 Core（宿主禁自判）");
            // L-11：PublishMeasuredAttackLength(length); 原句保留（P2 排程消费同一次测量）
            Assert.Contains("PublishMeasuredAttackLength(length);", anim);

            // 变异反例：回传时把速度写死 1f（绕过速度门）⇒ 锁必须红
            string forced = anim.Replace(
                "TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);",
                "TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, 1f);");
            Assert.DoesNotContain("OnAnimLengthMeasured(Source, length, animatorSpeed);", forced);
            Assert.False(MeasurementSpeedWiringInvariant(forced, runtime), "宿主绕过速度门后锁必须判红");

            // 变异反例：宿主在 OnAnimLengthMeasured 里自己判 speed（违「判据在 Core」）⇒ 锁必须红
            string selfJudge = runtime.Replace(
                "s_lastMeasuredLength = measuredSeconds;",
                "s_lastMeasuredLength = measuredSeconds;\n            if (animatorSpeed <= TrueFormCastAnimRules.MinTrustedAnimatorSpeed) { }");
            Assert.False(MeasurementSpeedWiringInvariant(anim, selfJudge), "宿主自判速度门后锁必须判红");
        }

        private static bool ProbeInvariant(string summaryBody, string runtimeCode)
        {
            return summaryBody.Contains("\" castspeed=\"")
                && summaryBody.Contains("\" castsrc=\"")
                && runtimeCode.Contains("public static string LastMeasuredSpeedText()")
                && runtimeCode.Contains("s_lastMeasuredSpeed = animatorSpeed;");
        }

        [Fact]
        public void O03_ProbeSummary_EchoesMeasuredSpeedAndQuality_ZeroNewCatch()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string runtime = ReadCode("src/TrueFormCastRuntime.cs");
            string summary = Body(anim, SummarySignature);
            Assert.True(ProbeInvariant(summary, runtime),
                "M-3：dd_trueanim 摘要必须回显测量帧 speed（castspeed=）与判废质量（castsrc=），供 G-04 记录 speed≤0.05 判废");
            // 零新增 catch（Gate b 基线之外不许加 try/catch；两个宿主文件本来就 0 catch）
            Assert.DoesNotContain("catch", anim);
            Assert.DoesNotContain("catch", runtime);

            // 变异反例：去掉 castspeed 字段 ⇒ 锁必须红
            string mutated = summary.Replace("\" castspeed=\"", "\" speed=\"");
            Assert.DoesNotContain(" castspeed=", mutated);
            Assert.False(ProbeInvariant(mutated, runtime), "去掉 castspeed 后探针锁必须判红");
        }

        // ============================================================================================
        // T-05 模板招开锁入口（不重打 trigger）
        // ============================================================================================

        private static bool LockEntryInvariant(string runtimeCode, string inputCode)
        {
            string entry = Body(runtimeCode, LockEntrySignature);
            string cast = Body(inputCode, CastTemplateSignature);

            bool preconditions = entry.Contains("if (player == null) return;");
            bool callsBeginLock = entry.Contains(
                "BeginLock(player, trigger, MonsterAttackTimingRules.FallbackAttackLengthSeconds);");
            bool noRetrigger = !entry.Contains("TriggerForSource")
                && !entry.Contains("TryPlayCastTrigger")
                && !entry.Contains("SetTrigger")
                && !entry.Contains("Play(");
            int exec = cast.IndexOf(
                "if (!BeastAttackRuntime.TryExecute(player, soul.SoulId, slotIndex, out string animTrigger)) return false;",
                StringComparison.Ordinal);
            int lockAt = cast.IndexOf("TrueFormCastRuntime.LockAfterTriggerFired(player, animTrigger);", StringComparison.Ordinal);
            bool afterSuccess = exec > 0 && lockAt > exec;
            bool singleSite = CountOf(inputCode, "TrueFormCastRuntime.LockAfterTriggerFired(") == 1;
            return preconditions && callsBeginLock && noRetrigger && afterSuccess && singleSite;
        }

        [Fact]
        public void O03_TemplateCastOpensLockWindow_WithoutRetriggering_AndBossPathsUntouched()
        {
            string runtime = ReadCode("src/TrueFormCastRuntime.cs");
            string input = ReadCode("src/TrueBodyInput.cs");
            Assert.True(LockEntryInvariant(runtime, input),
                "K5/T-05：模板招成功后必须开一次锁窗（LockAfterTriggerFired 直调 BeginLock，不重打 trigger；兜底 1.0s 单源）");

            // Boss 旧路径不受波及：CastMonsterAttack / CastMonsterMechanic 的 Play 接线原样保留，且都不调 LockAfterTriggerFired
            string attack = Body(input,
                "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,");
            string mechanic = Body(input,
                "private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)");
            Assert.DoesNotContain("LockAfterTriggerFired", attack);
            Assert.DoesNotContain("LockAfterTriggerFired", mechanic);
            Assert.Contains("TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,", attack);
            Assert.Contains("TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey,", mechanic);

            // 变异反例：删掉锁窗入口调用（= 模板招退回今天「从不开锁」的状态）⇒ 锁必须红
            string removed = input.Replace("TrueFormCastRuntime.LockAfterTriggerFired(player, animTrigger);", "");
            Assert.DoesNotContain("LockAfterTriggerFired(player, animTrigger);", removed);
            Assert.False(LockEntryInvariant(runtime, removed), "删掉模板招开锁调用后锁必须判红");

            // 变异反例：入口改成调 Play（会再打一次 trigger = 双打）⇒ 锁必须红
            string doubleTrigger = runtime.Replace(
                "BeginLock(player, trigger, MonsterAttackTimingRules.FallbackAttackLengthSeconds);",
                "Play(player, \"\", trigger, MonsterAttackTimingRules.FallbackAttackLengthSeconds);");
            Assert.Contains("Play(player,", Body(doubleTrigger, LockEntrySignature));
            Assert.False(LockEntryInvariant(doubleTrigger, input), "开锁入口改调 Play（双打 trigger）后锁必须判红");
        }

        // ============================================================================================
        // O-04 锁窗上限与轮换抑制窗解耦
        // ============================================================================================

        [Fact]
        public void O04_RotationSuppress_IsDecoupledFromMaxLock_StaysAtOnePointFive()
        {
            Assert.Equal(10.0f, TrueFormCastAnimRules.MaxLockSeconds);
            Assert.Equal(1.5f, TrueFormCastAnimRules.RotationSuppressSeconds);
            Assert.NotEqual(TrueFormCastAnimRules.MaxLockSeconds, TrueFormCastAnimRules.RotationSuppressSeconds);
            // 10s 锁窗的抑制窗只能到 1.5s（不是 10s；解耦常量不随 Max 抬）
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(10.0f));
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(8.0f));
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(6.333f));
            // 短锁窗仍拿自身（消 1.5s 死区，既有语义不变）
            Assert.Equal(0.9f, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(0.9f));
        }

        [Fact]
        public void O04_Mutation_RecouplingRotationSuppressToMaxLock_IsCaught()
        {
            string core = ReadCode("src/Core/TrueFormCastAnimRules.cs");
            const string decoupled = "public const float RotationSuppressSeconds = 1.5f;";
            Assert.Contains(decoupled, core);
            Assert.DoesNotContain("public const float RotationSuppressSeconds = MaxLockSeconds;", core);

            // 变异：改回一物两用 (= MaxLockSeconds) ⇒ 解耦锁必须判红
            string recoupled = core.Replace(decoupled, "public const float RotationSuppressSeconds = MaxLockSeconds;");
            Assert.Contains("RotationSuppressSeconds = MaxLockSeconds;", recoupled);
            Assert.False(DecoupleInvariant(recoupled), "改回 = MaxLockSeconds 后解耦锁必须判红");
        }

        private static bool DecoupleInvariant(string coreCode)
        {
            return coreCode.Contains("public const float RotationSuppressSeconds = 1.5f;")
                && !coreCode.Contains("RotationSuppressSeconds = MaxLockSeconds");
        }

        // ============================================================================================
        // O-05 length 不再被除倍率（含新增 speed 读数不破坏该锁）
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
            {
                if (code.Contains(bad[i])) return false;
            }
            return true;
        }

        [Fact]
        public void O05_MeasurementReadsAnimatorSpeed_ButNeverDividesLength()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string measure = Body(anim, MeasureSignature);
            // 新口径：测量帧读 speed 只为「速度有效性门」判据，绝不拿它除 length（length 已折算状态自带倍率）
            Assert.Contains("_anim.speed", measure);
            Assert.True(LengthNotDividedInvariant(measure), "UpdateCastLockMeasurement 不得把 length 再除倍率/速度");

            // 变异反例：加上 length / animatorSpeed ⇒ O-05 锁必须判红
            string mutated = measure.Replace(
                "float animatorSpeed = _anim.speed;",
                "float animatorSpeed = _anim.speed;\n            length = length / animatorSpeed;");
            Assert.Contains("length / animatorSpeed", mutated);
            Assert.False(LengthNotDividedInvariant(mutated), "读 length 再除速度的写法必须被 O-05 锁抓出");
        }

        // ============================================================================================
        // 消费点复核（改锁窗 = 改三处行为；顺序/不碰 jump 保持）
        // ============================================================================================

        [Fact]
        public void O03_ThreeConsumptionPoints_StillConsumeIsLocking_AndRootOrderKept()
        {
            string root = ReadCode("src/SkillChannelRoot.cs");
            string flight = ReadCode("src/TrueBodyFlight.cs");
            string input = ReadCode("src/TrueBodyInput.cs");

            Assert.Contains("if (TrueFormCastRuntime.IsLocking(__instance))", root);
            Assert.Contains("TrueFormCastRuntime.IsLocking(player)", flight);
            Assert.Contains("if (!TrueFormCastRuntime.IsLocking(player))", input);

            // SkillChannelRoot 第三锁源顺序禁改：陨石 → 施法锁 → slow 减速门 → 引导 root
            // （先切类：文件里另有一个同名开头的方法）
            int cls = root.IndexOf("public static class PatchChannelRootControls", StringComparison.Ordinal);
            Assert.True(cls > 0, "未找到 PatchChannelRootControls");
            string prefix = SourceLockKit.ExtractMethodBody(root.Substring(cls),
                "static void Prefix(Player __instance, ref Vector3 movedir");
            int meteor = prefix.IndexOf("if (MeteorDescentRuntime.IsLockingInput)", StringComparison.Ordinal);
            int cast = prefix.IndexOf("if (TrueFormCastRuntime.IsLocking(__instance))", StringComparison.Ordinal);
            int slow = prefix.IndexOf("SkillProjectiles.IsSlowRooting", StringComparison.Ordinal);
            int rooting = prefix.IndexOf("if (!SkillProjectiles.IsRooting) return;", StringComparison.Ordinal);
            Assert.True(meteor > 0 && cast > meteor && slow > cast && rooting > slow,
                "施法锁必须排在陨石之后、slow 减速门之前（顺序禁改）");

            // 飞行让权只抹前进/奔跑，不碰 jump 通道（Q6）
            string blocked = Body(flight, "private static bool InputBlockedByUi(Player player)");
            Assert.Contains("TrueFormCastRuntime.IsLocking(player)", blocked);
            Assert.DoesNotContain("jump", blocked);
            Assert.DoesNotContain("Jump", blocked);
        }
    }
}
