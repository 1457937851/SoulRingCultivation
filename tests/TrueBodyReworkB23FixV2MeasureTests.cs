using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做波 · **B23fix-v2 测量加固锁**（口径卡 §51 修缺陷 B；裁决 adjudication-b11-rerun §1.3/§2.1；spec v2 §2.2/§2.5/§6.1）。
    ///
    /// <para>
    /// 缺陷 B（裁决 §1.3）：宿主 <c>UpdateCastLockMeasurement</c> 只等固定 2 帧、且**不校验**读到的状态是不是本次
    /// trigger 的攻击态 ⇒ 状态机晚切就读到 Idle（B23 吐息 2.667÷0.1=26.67s &gt; 上限 ⇒ 判废回落 1.0s）或
    /// locomotion blend（无命中事件 ⇒ 伤害回落旧中点 0.75s）。B23 吐息 5/5 fallback、whip_slam/punch/slam_drive
    /// 伤害早到都是这一条缺口（B7 命中帧因此没真正落地）。
    /// </para>
    /// <para>
    /// 修法：Core 纯判据 <see cref="TrueFormCastMeasureRules.ResolveSettleDecision"/>（身份＝要读的状态 tagHash
    /// 全等「攻击态」tag，复用驱动已有的 <c>_attackTagHash</c>）＋有界重试（≤10 帧）＋超预算回落（宿主送无效读数 0f，
    /// 由 Core 坏值门判 Fallback 走兜底，绝不读错值硬算）。
    /// </para>
    /// <para>
    /// 锁面：① Core 真值表（settled 重试＋身份判据＋预算边界＋B23 吐息 settled 8.571 判 Runtime）；
    /// ② 宿主源码锁（调 Core 判据、复用 _attackTagHash、Retry 早退仍在测、超预算送 0f、旧 2 帧计数器已撤、L-11 原句原签名不动）；
    /// ③ 变异反例（去重试 ⇒ 旧式读错 clip 红／去身份判据 ⇒ Idle 误读红／超预算不回落红）。
    /// **三道防护（速度门 0.05／坏值门 &gt;10.0／六安全阀）、乐观锁 BeginLock、Core ResolveLockSeconds 一字未动**（下方 Core 守卫锁钉住）。
    /// </para>
    /// </summary>
    public sealed class TrueBodyReworkB23FixV2MeasureTests
    {
        // 判据只做相等比较，不依赖 Unity 的 Animator.StringToHash ⇒ 用任意稳定假哈希
        private const int AttackTag = 0x0ACC;
        private const int IdleTag = 0x1D1E;
        private const int LocomotionTag = 0x10C0;
        private const int OtherTag = 0x0ACD;

        // B23 吐息真值（口径卡 §45/§46；B11 裁决 §1）：clip 6.0s、状态自带倍率 0.7 ⇒ 墙钟 8.5714s
        private const float BreathClipSeconds = 6.0f;
        private const float BreathStateSpeed = 0.7f;
        private const float BreathSettledLength = BreathClipSeconds / BreathStateSpeed;
        // 旧缺陷读数：读 Idle（BonemawSerpent Idle clip 2.667 ÷ 状态 0.1）= 26.6667（读错 clip 的样本）
        private const float IdleWrongLength = 26.6667f;

        private const string AnimRel = "src/BeastTrueFormAnim.cs";
        private const string MeasureSignature = "private void UpdateCastLockMeasurement()";
        private const string TryPlaySignature = "public bool TryPlayCastTrigger(string name)";
        private const string UpdateSignature = "private void Update()";

        // ============================================================================================
        // ① Core 真值表：settled 重试＋攻击态身份判据（B23fix-v2 唯一判据）
        // ============================================================================================

        [Fact]
        public void Settle_TransitionIntoAttackState_ReadsNext_AndIgnoresOldCurrent()
        {
            // 过渡期：当前还是旧 Idle，next 是攻击态 ⇒ 读 next 长度（口径与 BeastAnimRules.MatchesAttackTag 同源）
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadNext,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, AttackTag, false, AttackTag, 1));
            // 过渡期结论只看 next tag：stateChanged 真/假、第 10 帧都不影响「目标是攻击态」这件事
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadNext,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, AttackTag, true, AttackTag,
                    TrueFormCastMeasureRules.MeasureSettleMaxFrames));
            // 攻击态 A → 攻击态 B 的过渡同样读 next（本次 trigger 的目标状态）
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadNext,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, OtherTag, AttackTag, false, AttackTag, 2));
        }

        [Fact]
        public void Settle_TransitionTargetNotAttack_IsNotSettled()
        {
            // 过渡期目标不是攻击态（如攻击结束回 Idle 的过渡、locomotion blend）⇒ 不算 settle
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, IdleTag, true, AttackTag, 1));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, AttackTag, IdleTag, true, AttackTag, 3));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, LocomotionTag, LocomotionTag, true, AttackTag, 4));
            // 身份按 tagHash **全等**（不是「非零 / 非 Idle」）：别的 tag 一律不算
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, OtherTag, false, AttackTag, 2));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, OtherTag, 0, true, AttackTag, 2));
        }

        [Fact]
        public void Settle_NonTransitionAttackStateWithStateChanged_ReadsCurrent()
        {
            // 非过渡 + 当前 tag == 攻击态 + 短名已变（本次 trigger 新切进来的那个状态）⇒ 读 current
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, true, AttackTag, 1));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, true, AttackTag,
                    TrueFormCastMeasureRules.MeasureSettleMaxFrames));
            // 非过渡期宿主不传 next（0）不影响结论
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, IdleTag, true, AttackTag, 2));
        }

        [Fact]
        public void Settle_IdleOrBlendOrUnchangedOldState_IsBlockedByIdentityAndRetried()
        {
            // ★缺陷 B 主线：读到 Idle（tag 不是 attack）⇒ 不读、重试（旧代码这里直接读 26.67 判废）
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, false, AttackTag, 1));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, true, AttackTag, 2));
            // ★locomotion blend（`clipInfos[0]` 无命中事件那类）同样被身份判据拦下
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, LocomotionTag, 0, true, AttackTag, 2));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, LocomotionTag, 0, false, AttackTag, 3));
            // 当前状态 tag 已是攻击态、但短名还是打 trigger 前那个（上一招没切走 / 本次还没切进来）⇒ 不能当本次读数
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, false, AttackTag, 1));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, false, AttackTag, 5));
        }

        [Fact]
        public void Settle_BudgetBoundary_RetriesUntilNinthFrame_FallsBackAtTenth()
        {
            Assert.Equal(10, TrueFormCastMeasureRules.MeasureSettleMaxFrames);
            // 预算内（第 1~9 帧）仍未 settle ⇒ 继续等（有界重试）
            for (int frames = 1; frames < TrueFormCastMeasureRules.MeasureSettleMaxFrames; frames++)
            {
                Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                    TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, false, AttackTag, frames));
                Assert.Equal(TrueFormCastMeasureRules.MeasureSettleRetry,
                    TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, LocomotionTag, false, AttackTag, frames));
            }
            // 到上限（第 10 帧）仍未 settle ⇒ 回落（保「绝不卡死」；绝不拿错 clip 硬算）
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleFallback,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, false, AttackTag,
                    TrueFormCastMeasureRules.MeasureSettleMaxFrames));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleFallback,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, LocomotionTag, true, AttackTag, 25));
            // 预算只卡「没 settle」：settle 了（哪怕已是第 10 帧/更晚）照样读，不因为等久了丢有效读数
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, true, AttackTag, 10));
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadNext,
                TrueFormCastMeasureRules.ResolveSettleDecision(true, IdleTag, AttackTag, false, AttackTag, 12));
        }

        [Fact]
        public void Breath_SettledAttackState_Reads8571_Runtime_AndIdleMisreadWouldFallback()
        {
            // ★新增离线断言：B23 吐息 settled（攻击态身份成立）后测长 = clip 6.0 ÷ 状态倍率 0.7 = 8.5714 ⇒ 判 Runtime
            int decision = TrueFormCastMeasureRules.ResolveSettleDecision(false, AttackTag, 0, true, AttackTag, 2);
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent, decision);
            int q;
            float lockSeconds = TrueFormCastAnimRules.ResolveLockSeconds(BreathSettledLength, 1.0f, 1.0f, out q);
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, q);
            Assert.Equal(8.5714f, lockSeconds, 3);
            Assert.True(lockSeconds <= TrueFormCastAnimRules.MaxLockSeconds, "吐息 8.571 必须落在 10.0 上限内（B23fix 阈值不动）");
            // 命中帧同步（B7 真正落地）：命中事件 Hit@2.513 / clip 6.0 ⇒ 延迟 8.571×(2.513/6.0)≈3.59s
            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(BreathSettledLength, 1.0f, new[] { 2.513f / 6.0f });
            Assert.Single(delays);
            Assert.Equal(3.59f, delays[0], 2);

            // 读 Idle（26.67）不会被本判据放行（决策=Retry，不读）—— 旧口径把 26.67 送进 Core 必判废回落 1.0：
            Assert.NotEqual(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, true, AttackTag, 2));
            int qIdle;
            float idleLock = TrueFormCastAnimRules.ResolveLockSeconds(IdleWrongLength, 1.0f, 1.0f, out qIdle);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, qIdle);
            Assert.Equal(1.0f, idleLock, 4);

            // 反例（= 去掉身份判据的变异）：把「攻击 tag」误传成当前 tag ⇒ Idle 也会被判成「本次攻击态」而读数
            Assert.Equal(TrueFormCastMeasureRules.MeasureSettleReadCurrent,
                TrueFormCastMeasureRules.ResolveSettleDecision(false, IdleTag, 0, true, IdleTag, 2));
        }

        [Fact]
        public void BudgetFallback_HostSendsInvalidZero_CoreBadValueGateDecidesFallback()
        {
            // 超预算时宿主送 0f（无效读数）⇒ Core 坏值门自行判 Fallback 走分档兜底（宿主不自判、不读错值硬算）
            int q;
            float template = TrueFormCastAnimRules.ResolveLockSeconds(0f, MonsterAttackTimingRules.FallbackAttackLengthSeconds, 1.0f, out q);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
            Assert.Equal(MonsterAttackTimingRules.FallbackAttackLengthSeconds, template, 4);

            // Boss 三档兜底同理（0.45 / 0.75 / 0.9 原样走 ResolveLockSeconds 的回落，数值判据一字未动）
            foreach (float fallback in new[]
            {
                TrueFormCastAnimRules.LeftFallbackSeconds,
                TrueFormCastAnimRules.HeavyFallbackSeconds,
                TrueFormCastAnimRules.MechanicFallbackSeconds
            })
            {
                int qf;
                float value = TrueFormCastAnimRules.ResolveLockSeconds(0f, fallback, 1.0f, out qf);
                Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, qf);
                Assert.Equal(fallback, value, 4);
            }

            // 命中帧消费侧同源回落：长度 0（+ 空比例）⇒ Core 判坏值走单段 0.5s（不会拿错 clip 比例算）
            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0f, 1.0f, Array.Empty<float>());
            Assert.Single(delays);
            Assert.Equal(MonsterAttackTimingRules.FallbackStrikeDelaySeconds, delays[0], 4);
        }

        [Fact]
        public void DefectA_SpeedContamination_StaysFallback_GuardsUntouched()
        {
            // 缺陷 A（速度污染；②b 待尘拍）不在本单范围：克隆 speed=0.65 时的 13.19 仍被 Core 坏值门判 Fallback
            // —— 证明本单没动三道防护/上限（防护照旧有牙）。
            int q;
            float value = TrueFormCastAnimRules.ResolveLockSeconds(BreathSettledLength / 0.65f, 1.0f, 0.65f, out q);
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, q);
            Assert.Equal(1.0f, value, 4);

            // 三个常量与派生关系一字未动（B23fix 10.0 / 速度门 0.05 / 抑制窗 1.5 解耦 / HardDrop 10.5）
            Assert.Equal(10.0f, TrueFormCastAnimRules.MaxLockSeconds);
            Assert.Equal(0.05f, TrueFormCastAnimRules.MinTrustedAnimatorSpeed);
            Assert.Equal(1.5f, TrueFormCastAnimRules.RotationSuppressSeconds);
            Assert.Equal(10.5f, MonsterAttackTimingRules.HardDropSeconds, 4);
        }

        [Fact]
        public void CoreGuards_ResolveLockSecondsAndValves_AreUntouched()
        {
            // 本单只加新判据文件；三道防护／乐观锁／六安全阀的源代码原文一字未动（源码锁钉住）
            string core = ReadCode("src/Core/TrueFormCastAnimRules.cs");
            string resolve = SourceLockKit.ExtractMethodBody(core,
                "public static float ResolveLockSeconds(float measuredSeconds, float fallbackSeconds, float animatorSpeed, out int quality)");
            Assert.Contains("animatorSpeed > MinTrustedAnimatorSpeed", resolve);   // 防护①速度门（≤0.05 判废）
            Assert.Contains("!float.IsNaN(value) && !float.IsInfinity(value) && value > 0f", resolve); // 防护②读数可用
            Assert.Contains("value > MaxLockSeconds", resolve);                     // 防护②坏值门（>10.0 判 Fallback）
            Assert.Contains("quality = LockQualityFallback;", resolve);
            Assert.Contains("quality = LockQualityRuntime;", resolve);
            string valve = SourceLockKit.ExtractMethodBody(core,
                "public static bool ShouldForceReleaseCastLock(bool dead, bool staggering, bool teleporting, bool cutscene, bool trueBodyActive)");
            Assert.Contains("return dead || staggering || teleporting || cutscene || !trueBodyActive;", valve); // 防护③六安全阀

            string runtime = ReadCode("src/TrueFormCastRuntime.cs");
            Assert.Contains("private static void BeginLock(Player player, string trigger, float fallbackSeconds)", runtime); // 乐观锁入口名不动
            Assert.Contains("s_pendingFallbackSeconds = fallbackSeconds;", runtime);
        }

        // ============================================================================================
        // ② 宿主源码锁（BeastTrueFormAnim.UpdateCastLockMeasurement）
        // ============================================================================================

        [Fact]
        public void Host_Measurement_RetriesUntilAttackStateSettled_ThroughCoreDecision()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);
            string update = SourceLockKit.ExtractMethodBody(code, UpdateSignature);
            string tryPlay = SourceLockKit.ExtractMethodBody(code, TryPlaySignature);

            Assert.True(SettledRetryHostInvariant(measure),
                "测量必须先过 Core 判据（身份＝_attackTagHash＋stateChanged）再读数；未 settle 早退重试（≤10 帧）；"
                + "超预算送 0f 无效读数交 Core 坏值门判 Fallback；Publish/OnAnimLengthMeasured 仍在其后");

            // 身份判据复用驱动已有的 _attackTagHash（与驱动攻击检测同一 hash，不新造字符串）
            Assert.Contains("_attackTagHash = Animator.StringToHash(\"attack\");", code);
            // 读「next 长度」只此一处、读「current 长度」只此一处（不允许第二处偷偷读错 clip）
            Assert.Equal(1, CountOf(measure, "GetNextAnimatorStateInfo(0).length"));
            Assert.Equal(1, CountOf(measure, "current.length"));
            // 旧「固定 2 帧」上限已撤（_castStateWaitFrames 从驱动里消失 ⇒ 重试由 Core 判据的帧预算管）
            Assert.DoesNotContain("_castStateWaitFrames", code);
            // 排程与预状态 hash 仍照旧记（状态短名比对依赖 _castPreStateHash；帧预算依赖 _castMeasureFrame）
            Assert.Contains("_castMeasureFrame = Time.frameCount;", tryPlay);
            Assert.Contains("_castPreStateHash = _anim.GetCurrentAnimatorStateInfo(0).shortNameHash;", tryPlay);
            // 重试期间测量窗不关：Retry 早退必须在清 _castMeasureFrame 之前（否则只测一次就不可能有重试）
            int retryGuard = measure.IndexOf("if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return;", StringComparison.Ordinal);
            int clearFrame = measure.IndexOf("_castMeasureFrame = -1;", StringComparison.Ordinal);
            Assert.True(retryGuard > 0 && retryGuard < clearFrame, "Retry 必须早退在清 _castMeasureFrame 之前");
            // 每帧都会进 UpdateCastLockMeasurement（有重试才可能等得到 settle）
            Assert.Contains("if (_castMeasureFrame >= 0) UpdateCastLockMeasurement();", update);
            // 驱动整文件零 catch（Gate b 硬约束）
            Assert.DoesNotContain("catch", code);
        }

        [Fact]
        public void Host_Measurement_FallbackSendsInvalidReading_AndNoWrongClipRatios()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);

            // 超预算回落：length 默认 0f（无效读数），只有 ReadNext/ReadCurrent 两个分支才赋值
            Assert.Contains("float length = 0f;", measure);
            Assert.Contains("if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;", measure);
            Assert.Contains("else if (settle == TrueFormCastMeasureRules.MeasureSettleReadCurrent) length = current.length;", measure);
            // 回落时不给命中比例（空数组），绝不拿错 clip 的事件硬排（Core 判坏值 → 单段 0.5s）
            Assert.Contains("settle == TrueFormCastMeasureRules.MeasureSettleFallback", measure);
            Assert.Contains("ReadCurrentClipHitRatios(settle == TrueFormCastMeasureRules.MeasureSettleReadNext)", measure);

            // 变异反例：超预算不回落（把默认长度改成直接读 current.length，= 读错 clip 硬算）⇒ 锁必须红
            string mutated = measure.Replace("float length = 0f;", "float length = current.length;");
            Assert.Contains("float length = current.length;", mutated);              // 自证变异真的发生
            Assert.False(SettledRetryHostInvariant(mutated), "超预算直接读错 clip 后，测量加固锁必须判红");
        }

        [Fact]
        public void Host_L11_PublishSentenceAndConsumeSignature_Untouched()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);
            // L-11：PublishMeasuredAttackLength(length) 原句仍在测量方法里（重试是测量内部，发布接口不变）
            Assert.Contains("PublishMeasuredAttackLength(length);", measure);
            // L-11：TryConsumeMeasuredAttackLength 两个重载签名逐字保留
            Assert.Contains("public static bool TryConsumeMeasuredAttackLength(Player source, string triggerName, out float length)", code);
            Assert.Contains("out float animatorSpeed, out float[] hitRatios)", code);
            // 本机回传签名未动
            Assert.Contains("TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);", measure);
        }

        // ============================================================================================
        // ③ 变异反例（谓词共用：正本绿 / 变异红 + 自证变异真的发生）
        // ============================================================================================

        private static bool SettledRetryHostInvariant(string measureBody)
        {
            int frameGuard = measureBody.IndexOf("if (frameDelta < 1) return;", StringComparison.Ordinal);
            int identityCall = measureBody.IndexOf("TrueFormCastMeasureRules.ResolveSettleDecision(", StringComparison.Ordinal);
            if (frameGuard < 0 || identityCall < frameGuard) return false;

            int callEnd = measureBody.IndexOf(';', identityCall);
            if (callEnd < identityCall) return false;
            string call = measureBody.Substring(identityCall, callEnd - identityCall);
            bool passesIdentityInputs = call.Contains("current.tagHash") && call.Contains("nextTagHash")
                && call.Contains("stateChanged") && call.Contains("_attackTagHash");

            int retryGuard = measureBody.IndexOf("if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return;", StringComparison.Ordinal);
            int sentinel = measureBody.IndexOf("float length = 0f;", StringComparison.Ordinal);
            int readNext = measureBody.IndexOf(
                "if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;",
                StringComparison.Ordinal);
            int readCurrent = measureBody.IndexOf(
                "else if (settle == TrueFormCastMeasureRules.MeasureSettleReadCurrent) length = current.length;",
                StringComparison.Ordinal);
            int clearFrame = measureBody.IndexOf("_castMeasureFrame = -1;", StringComparison.Ordinal);
            int publish = measureBody.IndexOf("PublishMeasuredAttackLength(length);", StringComparison.Ordinal);
            int report = measureBody.IndexOf("TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);", StringComparison.Ordinal);

            return passesIdentityInputs
                && retryGuard > identityCall && retryGuard < clearFrame
                && sentinel > retryGuard && sentinel < readNext && readNext < readCurrent
                && readCurrent < clearFrame && clearFrame < publish && publish < report;
        }

        [Fact]
        public void Mutation_RemoveSettleRetry_RevertsToOldReadWrongClip_IsCaught()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);
            Assert.True(SettledRetryHostInvariant(measure), "正本必须先是绿的");

            // 变异①：删掉 Retry 早退（未 settle 也继续往下走，读到 Idle/blend 的错 clip —— 缺陷 B 原貌）
            string noRetry = measure.Replace("if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return;", "");
            Assert.DoesNotContain("MeasureSettleRetry) return;", noRetry);          // 自证变异真的发生
            Assert.False(SettledRetryHostInvariant(noRetry), "去掉有界重试后，测量加固锁必须判红");

            // 变异②：整体退回旧「固定 2 帧、不校验身份、直接读 next/current」形态（缺陷 B 的原始代码）
            string legacy = measure
                .Replace("if (settle == TrueFormCastMeasureRules.MeasureSettleRetry) return;", "")
                .Replace("float length = 0f;", "")
                .Replace("if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;", "")
                .Replace("else if (settle == TrueFormCastMeasureRules.MeasureSettleReadCurrent) length = current.length;",
                    "float length = inTransition ? _anim.GetNextAnimatorStateInfo(0).length : current.length;");
            Assert.Contains("float length = inTransition ? _anim.GetNextAnimatorStateInfo(0).length : current.length;", legacy);
            Assert.False(SettledRetryHostInvariant(legacy), "退回旧「固定 2 帧不校验身份」读法后，测量加固锁必须判红");
        }

        [Fact]
        public void Mutation_RemoveIdentityCheck_IdleMisread_IsCaught()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);
            Assert.True(SettledRetryHostInvariant(measure), "正本必须先是绿的");

            // 变异：身份判据失去牙——把「攻击态 tag」参数换成当前状态 tag（等价于永远「身份成立」，Idle 也会被读）
            string mutated = measure.Replace(
                "inTransition, current.tagHash, nextTagHash, stateChanged, _attackTagHash, frameDelta);",
                "inTransition, current.tagHash, nextTagHash, stateChanged, current.tagHash, frameDelta);");
            Assert.DoesNotContain("stateChanged, _attackTagHash, frameDelta);", mutated); // 自证变异真的发生
            Assert.False(SettledRetryHostInvariant(mutated), "去掉攻击态身份判据后（Idle 会被误读成攻击态），测量加固锁必须判红");
        }

        [Fact]
        public void Mutation_RemoveBudgetFallback_DefaultReadsWrongClip_IsCaught()
        {
            string code = ReadCode(AnimRel);
            string measure = SourceLockKit.ExtractMethodBody(code, MeasureSignature);
            Assert.True(SettledRetryHostInvariant(measure), "正本必须先是绿的");

            // 变异：超预算不回落——默认长度改成读当前 clip（未 settle 也会把 Idle/blend 长度发布出去）
            string mutated = measure.Replace("float length = 0f;", "float length = current.length;");
            Assert.Contains("float length = current.length;", mutated);              // 自证变异真的发生
            Assert.False(SettledRetryHostInvariant(mutated), "超预算不回落（直接读错 clip）后，测量加固锁必须判红");
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadCode(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
