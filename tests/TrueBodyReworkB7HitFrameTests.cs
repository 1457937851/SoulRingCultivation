using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B7 · 命中帧同步（K8）＋多段按段结算（K6）＋dd_trueanim events（P9甲）离线锁。
    /// 规格真源：spec-truebody-rework-v2.md §2.5 / §6.1（O-06/07/08/19/22）/ §8（T-08）；口径卡 K6/K8/P9。
    ///
    /// <para>本文件两部分：</para>
    /// <list type="number">
    /// <item>Core 真值表（`MonsterAttackTimingRules`）：命中事件函数名判据、命中比例换算、新重载延迟
    ///   （上限按招给=实测长度，不再 0.75 封顶）、三条多段招真实资产时刻、无事件/坏值回落旧中点、
    ///   速度门/坏值门与 K5 同源、旧签名旧真值表一字不动（L-04）、非攻击 kind 不结算（O-08）、
    ///   MaxPending=8 与 HardDropSeconds=MaxLockSeconds+0.5 派生单源（O-22）；</item>
    /// <item>宿主 `BeastTrueFormAnim` / `BeastAttackRuntime` / `ConsoleCommands` 源码锁：
    ///   同一次测量帧读 clip.events 并随 length/speed 发布、PendingAttack 时刻列表逐段结算、
    ///   非攻击 kind 不排结算、MaxPending/HardDrop 无第二份字面量、dd_trueanim events 子命令零新增 catch。</item>
    /// </list>
    /// <para>离线只能锁「比例/排程规则」；运行时 clip.events 可读性（G-17）与三段真掉 3 次血（G-07）
    /// 是端内项，不冒充已验。</para>
    /// </summary>
    public sealed class TrueBodyReworkB7HitFrameTests
    {
        // ---------- 真实资产事实（forensics-anim-events.md 第一手，62/62 命中事件表） ----------
        private const float B20ShakeLength = 3.333f;
        private static readonly float[] B20ShakeEvents = { 2.016f, 2.168f, 2.364f };
        private const float B27HeavyLength = 4.867f;
        private static readonly float[] B27HeavyEvents = { 1.009f, 2.459f };
        private const float B27WhipLength = 5.0f;
        private static readonly float[] B27WhipEvents = { 1.532f, 2.258f, 3.072f };

        // ============================================================================================
        // O-06 命中帧延迟真值表
        // ============================================================================================

        [Fact]
        public void O06_HitEventFunctionNames_AreHitOrOnAttackTrigger_Only()
        {
            Assert.True(MonsterAttackTimingRules.IsHitEventFunctionName("Hit"));
            Assert.True(MonsterAttackTimingRules.IsHitEventFunctionName("OnAttackTrigger"));
            Assert.False(MonsterAttackTimingRules.IsHitEventFunctionName("Effect"));
            Assert.False(MonsterAttackTimingRules.IsHitEventFunctionName("Speed"));
            Assert.False(MonsterAttackTimingRules.IsHitEventFunctionName("hit"));
            Assert.False(MonsterAttackTimingRules.IsHitEventFunctionName(""));
            Assert.False(MonsterAttackTimingRules.IsHitEventFunctionName(null));
        }

        [Fact]
        public void O06_ResolveHitEventRatios_FiltersNamesSortsAndScales()
        {
            // 乱序 + 混入非命中事件（Effect/Speed）+ 坏时刻：只留命中事件并按比例升序
            float[] times = { 2.0f, 0.5f, 1.0f, 1.5f, float.NaN, -1f };
            string[] names = { "Hit", "Speed", "OnAttackTrigger", "Hit", "Hit", "Hit" };
            float[] ratios = MonsterAttackTimingRules.ResolveHitEventRatios(times, names, 4.0f);
            Assert.Equal(3, ratios.Length);
            Assert.Equal(0.250f, ratios[0], 4); // OnAttackTrigger@1.0 / 4.0
            Assert.Equal(0.375f, ratios[1], 4); // Hit@1.5 / 4.0
            Assert.Equal(0.500f, ratios[2], 4); // Hit@2.0 / 4.0

            // 无有效事件 / clip 长度非法 ⇒ 空数组（调用方回落旧中点）
            Assert.Empty(MonsterAttackTimingRules.ResolveHitEventRatios(null, names, 4.0f));
            Assert.Empty(MonsterAttackTimingRules.ResolveHitEventRatios(times, null, 4.0f));
            Assert.Empty(MonsterAttackTimingRules.ResolveHitEventRatios(new[] { 1f }, new[] { "Effect" }, 4.0f));
            Assert.Empty(MonsterAttackTimingRules.ResolveHitEventRatios(new[] { 1f }, new[] { "Hit" }, 0f));
            Assert.Empty(MonsterAttackTimingRules.ResolveHitEventRatios(new[] { 1f }, new[] { "Hit" }, float.NaN));
        }

        [Fact]
        public void O06_MedianExample_Ratio042_Of2168_IsAbout091_NotCappedAt075()
        {
            // 规格 §2.5 点名案例：ratio=0.42 / len=2.168 ⇒ ≈0.91（旧中点 0.75 封顶会把命中时刻钳死）
            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f, new[] { 0.42f });
            Assert.Single(delays);
            Assert.Equal(0.91056f, delays[0], 3);
            Assert.True(delays[0] > MonsterAttackTimingRules.MaxStrikeDelaySeconds,
                "新重载延迟不得再被旧 0.75s 封顶钳住（T-08 上限按招给=实测长度）");
        }

        [Fact]
        public void O06_UpperClamp_IsMeasuredLength_PerAttack_NotGlobal075()
        {
            // 上限按招给：ratio=1.0 ⇒ delay == 实测长度（6.333s 长招不再钳到 0.75）
            float[] full = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(6.333f, 1.0f, new[] { 1.0f });
            Assert.Equal(6.333f, full[0], 4);
            // ratio 过半：0.5 × 6.333 = 3.1665（远超 0.75）
            float[] half = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(6.333f, 1.0f, new[] { 0.5f });
            Assert.Equal(3.1665f, half[0], 3);
            // ratio > 1 的脏数据被上限钳到实测长度（不越界）
            float[] over = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.0f, 1.0f, new[] { 1.5f });
            Assert.Equal(2.0f, over[0], 4);
        }

        [Fact]
        public void O06_LowerClamp_IsMinStrikeDelaySeconds()
        {
            // 极短动作：len=0.1 × ratio=0.05 = 0.005 → 下限 0.05（不是 0 / 负）
            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0.1f, 1.0f, new[] { 0.05f });
            Assert.Equal(MonsterAttackTimingRules.MinStrikeDelaySeconds, delays[0], 4);
        }

        [Fact]
        public void O06_ThreeMultiHitAttacks_TrueAssetTimes_AreReproducedFromRatios()
        {
            // 第一手资产：B20#2 震地 3 次 2.016/2.168/2.364（长 3.333）
            float[] r20 = MonsterAttackTimingRules.ResolveHitEventRatios(B20ShakeEvents,
                new[] { "Hit", "Hit", "Hit" }, B20ShakeLength);
            float[] d20 = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(B20ShakeLength, 1.0f, r20);
            Assert.Equal(3, d20.Length);
            Assert.Equal(2.016f, d20[0], 2);
            Assert.Equal(2.168f, d20[1], 2);
            Assert.Equal(2.364f, d20[2], 2);

            // B27#0 重挥 2 次 1.009/2.459（长 4.867）
            float[] r27h = MonsterAttackTimingRules.ResolveHitEventRatios(B27HeavyEvents,
                new[] { "Hit", "Hit" }, B27HeavyLength);
            float[] d27h = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(B27HeavyLength, 1.0f, r27h);
            Assert.Equal(2, d27h.Length);
            Assert.Equal(1.009f, d27h[0], 2);
            Assert.Equal(2.459f, d27h[1], 2);

            // B27#2 鞭连 3 次 1.532/2.258/3.072（长 5.0）
            float[] r27w = MonsterAttackTimingRules.ResolveHitEventRatios(B27WhipEvents,
                new[] { "Hit", "Hit", "Hit" }, B27WhipLength);
            float[] d27w = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(B27WhipLength, 1.0f, r27w);
            Assert.Equal(3, d27w.Length);
            Assert.Equal(1.532f, d27w[0], 2);
            Assert.Equal(2.258f, d27w[1], 2);
            Assert.Equal(3.072f, d27w[2], 2);
        }

        [Fact]
        public void O06_NoEventsOrAllBadRatios_FallsBackToLegacyMidpoint()
        {
            // 无事件 → 回落旧中点：len=2.168 有效但无事件 ⇒ clamp(2.168*0.5,0.05,0.75)=0.75，单段
            float[] noEvents = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f, null);
            Assert.Single(noEvents);
            Assert.Equal(MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f), noEvents[0], 4);
            Assert.Equal(0.75f, noEvents[0], 4);

            float[] empty = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f, Array.Empty<float>());
            Assert.Single(empty);
            Assert.Equal(0.75f, empty[0], 4);

            // 比例全坏值（NaN / 负 / Inf / 0）⇒ 同样回落旧中点
            float[] allBad = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f,
                new[] { float.NaN, -0.5f, float.PositiveInfinity, 0f });
            Assert.Single(allBad);
            Assert.Equal(0.75f, allBad[0], 4);

            // 短招无事件：len=1.0 → 0.5
            float[] shortNoEvents = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.0f, 1.0f, null);
            Assert.Single(shortNoEvents);
            Assert.Equal(0.5f, shortNoEvents[0], 4);
        }

        [Fact]
        public void O06_BadRatiosFiltered_ValidOnesKept()
        {
            float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.0f, 1.0f,
                new[] { float.NaN, 0.5f, -1f, float.PositiveInfinity });
            Assert.Single(delays);
            Assert.Equal(1.0f, delays[0], 4);

            // 乱序输入 → 升序输出（段序按时间）
            float[] unsorted = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(4.0f, 1.0f, new[] { 0.75f, 0.25f });
            Assert.Equal(2, unsorted.Length);
            Assert.Equal(1.0f, unsorted[0], 4);
            Assert.Equal(3.0f, unsorted[1], 4);
        }

        [Fact]
        public void O06_BadLengthOrUntrustedSpeed_GateFallsBackToHalfSecond()
        {
            float[] ratios = { 0.42f };
            float fallback = MonsterAttackTimingRules.FallbackStrikeDelaySeconds;
            Assert.Equal(0.5f, fallback, 4);

            // 速度门（与 K5 的 MinTrustedAnimatorSpeed 同源）：<=0.05（含 NaN/Inf）⇒ 整次测量作废，回落单段 0.5
            foreach (float badSpeed in new[] { 0f, 0.05f, -1f, float.NaN, float.PositiveInfinity })
            {
                float[] d = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, badSpeed, ratios);
                Assert.Single(d);
                Assert.Equal(fallback, d[0], 4);
            }
            // 速度刚过门（0.06）⇒ 正常按比例算
            float[] ok = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 0.06f, ratios);
            Assert.Single(ok);
            Assert.Equal(0.91056f, ok[0], 3);

            // 长度坏值门：NaN/Inf/<=0/> MaxLockSeconds(10.0，B23 修·§45 由 8.0 抬来) ⇒ 回落 0.5
            foreach (float badLen in new[] { 0f, -2f, float.NaN, float.PositiveInfinity, 10.01f, 15277.78f })
            {
                float[] d = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(badLen, 1.0f, ratios);
                Assert.Single(d);
                Assert.Equal(fallback, d[0], 4);
            }
            // B23 吐息（clip 6.0 ÷ 状态倍率 0.7 = 8.571s；Hit@2.513 / clip 6.0 = 0.4188）：
            // 上限 10.0 下长度可信 ⇒ 延迟 = 8.571 × 0.4188 ≈ 3.59s（旧上限 8.0 时整次测量判废回落 0.5s）
            float breath = 6.0f / 0.7f;
            float[] breathDelays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(breath, 1.0f, new[] { 2.513f / 6.0f });
            Assert.Single(breathDelays);
            Assert.Equal(3.59f, breathDelays[0], 2);
        }

        [Fact]
        public void O06_LegacyOverloadAndTruthTable_Untouched_L04()
        {
            // L-04：旧签名旧真值表一字不动（中点口径与 0.75 封顶原样保留）
            Assert.Equal(0.5f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.0f), 4);
            Assert.Equal(0.2f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0.4f), 4);
            Assert.Equal(0.4f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0.8f), 4);
            Assert.Equal(0.05f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0.02f), 4);
            Assert.Equal(0.7f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.4f), 4);
            Assert.Equal(0.75f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(1.5f), 4);
            Assert.Equal(0.75f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(10f), 4);
            Assert.Equal(0.5f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(0f), 4);
            Assert.Equal(0.5f, MonsterAttackTimingRules.ResolveStrikeDelaySeconds(float.NaN), 4);
            Assert.Equal(0.5f, MonsterAttackTimingRules.FallbackStrikeDelaySeconds, 4);
        }

        [Fact]
        public void O06_Mutant_CapAt075_IsCaughtByTruthTable()
        {
            // 内存变异替身：把上限写死 0.75（旧口径复刻）⇒ 必须被真值表抓出
            float mutant = MutantCappedAt075(2.168f, 0.42f);
            Assert.Equal(0.75f, mutant, 4);
            Assert.NotEqual(0.91056f, mutant, 3);
            // 真规则给 0.91056 ⇒ 与变异体可区分（真值表有牙）
            float real = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f, new[] { 0.42f })[0];
            Assert.Equal(0.91056f, real, 3);
            Assert.True(Math.Abs(real - mutant) > 0.15f, "0.75 封顶变异体必须与真规则拉开可判定差距");

            // 内存变异替身：去掉速度门（speed=0 仍按比例算）⇒ 必须与真值表可区分
            float noGate = 2.168f * 0.42f;
            float realGate = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 0f, new[] { 0.42f })[0];
            Assert.Equal(0.5f, realGate, 4);
            Assert.True(Math.Abs(noGate - realGate) > 0.2f, "去速度门变异体必须被真值表抓出");
        }

        // ============================================================================================
        // O-07 多段排程（B20#2 三段 / B27#0 两段 / B27#2 三段；宿主逐段结算）
        // ============================================================================================

        [Fact]
        public void O07_ThreeMultiHitAttacks_ScheduleSegmentCounts_3_2_3()
        {
            Assert.Equal(3, DelayCount(B20ShakeLength, B20ShakeEvents, "Hit"));
            Assert.Equal(2, DelayCount(B27HeavyLength, B27HeavyEvents, "Hit"));
            Assert.Equal(3, DelayCount(B27WhipLength, B27WhipEvents, "Hit"));
            // 单段招（首命中 42%）：仍恰 1 段，时刻 = 比例×长度
            float[] single = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(2.168f, 1.0f,
                MonsterAttackTimingRules.ResolveHitEventRatios(new[] { 0.91056f }, new[] { "OnAttackTrigger" }, 2.168f));
            Assert.Single(single);
            Assert.Equal(0.91056f, single[0], 3);
        }

        [Fact]
        public void O07_Host_PendingAttack_IsDeliverTimeList_WithPerSegmentFireLoop()
        {
            string code = ReadCode(RuntimeRel);
            Assert.Contains("public float[] DeliverAt;", code);
            Assert.Contains("public int SegmentCount;", code);
            Assert.Contains("public int NextSegment;", code);
            string tick = SourceLockKit.ExtractMethodBody(code, TickSignature);
            int loop = tick.IndexOf("while (s_pending[i].NextSegment < s_pending[i].SegmentCount", StringComparison.Ordinal);
            int fire = tick.IndexOf("Fire(player, i);", StringComparison.Ordinal);
            int advance = tick.IndexOf("s_pending[i].NextSegment++;", StringComparison.Ordinal);
            Assert.True(PendingMultiSegmentInvariant(tick),
                "K6：Tick 必须按命中时刻列表逐段结算（while 循环内 Fire＋NextSegment++），不得退回单次 Fire");
            Assert.True(loop >= 0 && fire > loop && advance > fire);

            // 变异反例：段数写死 1（退回旧「单次按键只结算 1 次」）⇒ 锁必须判红
            string singleFire = ReplaceMultiSegmentLoopWithSingleFire(tick);
            Assert.NotEqual(tick, singleFire);
            Assert.False(PendingMultiSegmentInvariant(singleFire), "退回单次 Fire 后锁必须判红");
        }

        [Fact]
        public void O07_Host_MeasurementBuildsDeliverTimesFromCoreHitRatios()
        {
            string code = ReadCode(RuntimeRel);
            Assert.Contains("MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios)", code);
            string tick = SourceLockKit.ExtractMethodBody(code, TickSignature);
            Assert.Contains("deliverAt[seg] = s_pending[i].TriggeredAt + delays[seg];", tick);
            Assert.Contains("s_pending[i].SegmentCount = deliverAt.Length;", tick);
            Assert.Contains("s_pending[i].NextSegment = 0;", tick);
            // 测量通道必须消费三出参重载（命中比例列表＋速度一起取）
            Assert.Contains("out measured, out animatorSpeed, out hitRatios)", tick);

            // 变异反例：丢掉命中比例参数（退回旧单值中点）⇒ 锁必须判红
            string noRatios = code.Replace(
                "MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios)",
                "new[] { MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured) }");
            Assert.NotEqual(code, noRatios);
            Assert.DoesNotContain("ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios)", noRatios);
        }

        [Fact]
        public void O07_Host_DeliverTimes_AreTriggeredAtPlusCoreDelays_SingleSource()
        {
            string code = ReadCode(RuntimeRel);
            string tick = SourceLockKit.ExtractMethodBody(code, TickSignature);
            Assert.Equal(1, CountOf(tick, "MonsterAttackTimingRules.ResolveStrikeDelaySeconds("));
            Assert.Equal(1, CountOf(tick, "TrueBodyInput.OnTemplateActionMeasured("));
            Assert.Equal(1, CountOf(code, "TrueBodyInput.OnTemplateActionMeasured("));
        }

        // ============================================================================================
        // O-08 非攻击 kind 不结算
        // ============================================================================================

        [Fact]
        public void O08_AttackKindTruthTable_OnlyDamagingKindsSettle()
        {
            Assert.True(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.Horizontal));
            Assert.True(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.Vertical));
            Assert.True(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.Area));
            Assert.True(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.Projectile));
            // 原版 None → DoNonAttack 无伤（B06#1 taunt 的 Rawr 也有 Hit 事件，但不得结算）
            Assert.False(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.None));
            // 原版零消费 / 未知值 ⇒ 与原版 switch 无分支同口径，不结算
            Assert.False(MonsterAttackTimingRules.AttackKindSettlesDamage(MonsterAttackKind.TriggerProjectile));
            Assert.False(MonsterAttackTimingRules.AttackKindSettlesDamage(-1));
            Assert.False(MonsterAttackTimingRules.AttackKindSettlesDamage(99));
        }

        [Fact]
        public void O08_Host_ChecksKindBeforeScheduling_AndMutantRemovedIsCaught()
        {
            string code = ReadCode(RuntimeRel);
            Assert.True(KindGateInvariant(code), "O-08：模板招排结算前必须先调 Core 的 AttackKindSettlesDamage");
            Assert.Equal(1, CountOf(code, "MonsterAttackTimingRules.AttackKindSettlesDamage("));

            // 变异反例：去掉 kind 判定（见 Hit 就结算）⇒ 锁必须判红
            string mutated = code.Replace(
                "if (!MonsterAttackTimingRules.AttackKindSettlesDamage(template.AttackType))",
                "if (false)");
            Assert.NotEqual(code, mutated);
            Assert.False(KindGateInvariant(mutated), "去掉 kind 判定后锁必须判红");
        }

        // ============================================================================================
        // O-19 探针零新增 catch（dd_trueanim events 子命令；命令数不变）
        // ============================================================================================

        [Fact]
        public void O19_Probe_EventsSubcommand_ZeroNewCatch_AndNoNewCommand()
        {
            string console = ReadRaw(ConsoleRel);
            string consoleCode = SourceLockKit.StripComments(console);
            Assert.Contains("[dump|mb|src|trigger <name>|events]", consoleCode);
            string ddTrueAnim = SourceLockKit.ExtractMethodBody(consoleCode,
                "private static void DdTrueAnim(Terminal.ConsoleEventArgs args)");
            Assert.Contains("sub == \"events\"", ddTrueAnim);
            Assert.Contains("DumpCurrentClipEvents()", ddTrueAnim);
            Assert.DoesNotContain("catch", ddTrueAnim);
            // 子命令不是新命令：注册行仍只有一条 dd_trueanim（命令总数锁不在本文件改）
            Assert.Equal(1, CountOf(consoleCode, "\"dd_trueanim\""));

            string anim = ReadCode(AnimRel);
            string dump = SourceLockKit.ExtractMethodBody(anim, "public string[] DumpCurrentClipEvents()");
            Assert.Contains("GetCurrentAnimatorClipInfo(0)", dump);
            Assert.DoesNotContain("catch", dump);
            string append = SourceLockKit.ExtractMethodBody(anim,
                "private static void AppendClipEventLines(List<string> lines, string tag, AnimatorClipInfo[] clipInfos)");
            Assert.Contains("clip.events", append);
            Assert.Contains("IsHitEventFunctionName", append);
            Assert.DoesNotContain("catch", append);
            // 驱动整文件零 catch（B4 同款硬约束）
            Assert.DoesNotContain("catch", anim);
            // catch 基线 md5 不变（Gate b md5 5628e0d4...；禁 -UpdateBaseline）
            Assert.Equal("5628e0d4af45fad5036d44a2167a3825", Md5Of(RepoRoot(), "dev/baselines/catch_baseline.json"));

            // 变异反例：DdTrueAnim 里塞一个 try/catch ⇒ 锁必须判红
            string mutated = ddTrueAnim.Replace("var evLines = driver.DumpCurrentClipEvents();",
                "try { var evLines = driver.DumpCurrentClipEvents(); } catch { }");
            Assert.NotEqual(ddTrueAnim, mutated);
            Assert.Contains("catch", mutated);
            Assert.DoesNotContain("catch", ddTrueAnim);
        }

        // ============================================================================================
        // O-22 MaxPending 8 / HardDropSeconds 10.5（MaxLockSeconds 10.0 + 0.5，B23 后随动）派生自 Core 单源（无第二份字面量）
        // ============================================================================================

        [Fact]
        public void O22_CoreConstants_AreDerivedSingles()
        {
            Assert.Equal(8, MonsterAttackTimingRules.MaxPendingAttacks);
            Assert.Equal(0.5f, MonsterAttackTimingRules.HardDropGraceSeconds, 4);
            Assert.Equal(10.5f, MonsterAttackTimingRules.HardDropSeconds, 4);
            Assert.Equal(TrueFormCastAnimRules.MaxLockSeconds + MonsterAttackTimingRules.HardDropGraceSeconds,
                MonsterAttackTimingRules.HardDropSeconds, 4);
            // HardDrop 覆盖最长招 6.333s、B23 吐息墙钟 6.0/0.7=8.571s 与最晚命中事件 3.072s
            Assert.True(MonsterAttackTimingRules.HardDropSeconds > 6.333f);
            Assert.True(MonsterAttackTimingRules.HardDropSeconds > 6.0f / 0.7f);
            Assert.True(MonsterAttackTimingRules.HardDropSeconds > 3.072f);
            // 派生方向单源：HardDrop 引用的是 MaxLockSeconds（不是写成字面量 10.5f）
            string core = ReadCode("src/Core/MonsterAttackTiming.cs");
            Assert.Contains("public const float HardDropSeconds = TrueFormCastAnimRules.MaxLockSeconds + HardDropGraceSeconds;", core);
            Assert.DoesNotContain("HardDropSeconds = 10.5f", core);
        }

        [Fact]
        public void O22_Host_PendingConstants_ComeFromCore_NoSecondLiteral()
        {
            string raw = ReadRaw(RuntimeRel);
            string code = ReadCode(RuntimeRel);
            Assert.True(PendingConstantsDerivedInvariant(raw),
                "O-22：宿主 MaxPending/HardDropSeconds 必须引用 Core 常量（禁 4 / 2.5f 字面量）");
            Assert.Contains("private const int MaxPending = MonsterAttackTimingRules.MaxPendingAttacks;", code);
            Assert.Contains("private const float HardDropSeconds = MonsterAttackTimingRules.HardDropSeconds;", code);
            Assert.Contains("private static readonly PendingAttack[] s_pending = new PendingAttack[MaxPending];", code);

            // 变异反例：把任一常量改写回字面量 ⇒ 锁必须判红
            string litPending = raw.Replace(
                "private const int MaxPending = MonsterAttackTimingRules.MaxPendingAttacks;",
                "private const int MaxPending = 4;");
            Assert.NotEqual(raw, litPending);
            Assert.False(PendingConstantsDerivedInvariant(litPending), "MaxPending 写死 4 后锁必须判红");

            string litHardDrop = raw.Replace(
                "private const float HardDropSeconds = MonsterAttackTimingRules.HardDropSeconds;",
                "private const float HardDropSeconds = 2.5f;");
            Assert.NotEqual(raw, litHardDrop);
            Assert.False(PendingConstantsDerivedInvariant(litHardDrop), "HardDropSeconds 写死 2.5f 后锁必须判红");
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private const string RuntimeRel = "src/BeastAttackRuntime.cs";
        private const string AnimRel = "src/BeastTrueFormAnim.cs";
        private const string ConsoleRel = "src/ConsoleCommands.cs";
        private const string TickSignature = "public static void Tick(Player player)";

        private static float[] DelaysOf(float length, float[] hitTimes, string functionName)
        {
            string[] names = new string[hitTimes.Length];
            for (int i = 0; i < names.Length; i++) names[i] = functionName;
            float[] ratios = MonsterAttackTimingRules.ResolveHitEventRatios(hitTimes, names, length);
            return MonsterAttackTimingRules.ResolveStrikeDelaySeconds(length, 1.0f, ratios);
        }

        private static int DelayCount(float length, float[] hitTimes, string functionName)
        {
            return DelaysOf(length, hitTimes, functionName).Length;
        }

        // 内存变异替身（旧口径：0.75 封顶）
        private static float MutantCappedAt075(float length, float ratio)
        {
            float delay = length * ratio;
            if (delay < MonsterAttackTimingRules.MinStrikeDelaySeconds) delay = MonsterAttackTimingRules.MinStrikeDelaySeconds;
            if (delay > MonsterAttackTimingRules.MaxStrikeDelaySeconds) delay = MonsterAttackTimingRules.MaxStrikeDelaySeconds;
            return delay;
        }

        private static bool PendingMultiSegmentInvariant(string tickBody)
        {
            int loop = tickBody.IndexOf("while (s_pending[i].NextSegment < s_pending[i].SegmentCount", StringComparison.Ordinal);
            if (loop < 0) return false;
            int open = SourceLockKit.IndexOfCodeBrace(tickBody, loop);
            if (open < 0) return false;
            int close = SourceLockKit.FindMatchingBrace(tickBody, open);
            if (close < open) return false;
            string loopBody = tickBody.Substring(open, close - open + 1);
            return loopBody.Contains("Fire(player, i);")
                && loopBody.Contains("s_pending[i].NextSegment++;")
                && tickBody.Contains("now >= s_pending[i].DeliverAt[s_pending[i].NextSegment]");
        }

        private static string ReplaceMultiSegmentLoopWithSingleFire(string tickBody)
        {
            int loop = tickBody.IndexOf("while (s_pending[i].NextSegment < s_pending[i].SegmentCount", StringComparison.Ordinal);
            if (loop < 0) return tickBody;
            int open = SourceLockKit.IndexOfCodeBrace(tickBody, loop);
            int close = SourceLockKit.FindMatchingBrace(tickBody, open);
            if (close < open) return tickBody;
            // 变异：把整段 while 循环替换成旧式「到点单次 Fire + Clear」形态
            return tickBody.Substring(0, loop) + "if (now >= s_pending[i].DeliverAt[0]) { Fire(player, i); }\n" + tickBody.Substring(close + 1);
        }

        private static bool KindGateInvariant(string runtimeCode)
        {
            int gate = runtimeCode.IndexOf("if (!MonsterAttackTimingRules.AttackKindSettlesDamage(template.AttackType))", StringComparison.Ordinal);
            if (gate < 0) return false;
            string block = SourceLockKit.ExtractBracedBlockAfter(runtimeCode, "if (!MonsterAttackTimingRules.AttackKindSettlesDamage(template.AttackType))", "非攻击 kind 判定");
            int clear = block.IndexOf("Clear(slot);", StringComparison.Ordinal);
            int ret = block.IndexOf("return true;", StringComparison.Ordinal);
            if (clear < 0 || ret < clear) return false;
            // 动作名先交回调用方（动作照播），再判不结算
            int animTrigger = runtimeCode.IndexOf("animTrigger = anim;", StringComparison.Ordinal);
            return animTrigger > 0 && animTrigger < gate;
        }

        private static bool PendingConstantsDerivedInvariant(string raw)
        {
            return raw.Contains("private const int MaxPending = MonsterAttackTimingRules.MaxPendingAttacks;")
                && raw.Contains("private const float HardDropSeconds = MonsterAttackTimingRules.HardDropSeconds;")
                && !raw.Contains("private const int MaxPending = 4;")
                && !raw.Contains("private const float HardDropSeconds = 2.5f;");
        }

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadCode(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
        }

        private static string Md5Of(string root, string rel)
        {
            string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            using (var md5 = System.Security.Cryptography.MD5.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = md5.ComputeHash(stream);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
