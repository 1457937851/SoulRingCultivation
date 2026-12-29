using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B5 · 修多发投射物「一发不发」（规格 v2.2 §2.8 / §6.1 / 口径卡 K10）离线锁。
    ///
    /// <para>本文件两部分：</para>
    /// <list type="number">
    /// <item>Core 排程真值表（`MonsterAttackBurstRules`）：三类判别（非投射物不看 bursts / 投射物单发原样 /
    ///   投射物多发排程 / 投射物 bursts≤0 维持 0 发）、三条被救回元素招的原版资产事实
    ///   （B05#0 3 发·0.3s、B20#0 2 发·0.7s、B23#0 3 发·0.2s）、间隔清洗、偏移秒；</item>
    /// <item>宿主 `BeastAttackRuntime` 接线源码锁：Core 单一真源、不改原版 Attack、走原版 FireProjectileBurst
    ///   逐发入口、Tick 推进＋真身结束丢弃＋Reset 清队列、**不碰 MaxPending/HardDropSeconds**（T-08 留 B7）、
    ///   Boss 零波及（调度只挂在 TryExecute 之后的 Fire 里）。</item>
    /// </list>
    /// <para>变异反例（发数写死 1 必红／排程间隔改错必红／去掉投射物闸必红）既在内存替身里断言，
    /// 也在 build-report-b5.md 里附真改源码实跑记录。</para>
    /// </summary>
    public sealed class TrueBodyReworkB5MultiBurstTests
    {
        private const int Projectile = MonsterAttackKind.Projectile;
        private const int Horizontal = MonsterAttackKind.Horizontal;
        private const int Vertical = MonsterAttackKind.Vertical;
        private const int None = MonsterAttackKind.None;
        private const int Area = MonsterAttackKind.Area;
        private const int TriggerProjectile = MonsterAttackKind.TriggerProjectile;

        private const string FireSignature = "private static void Fire(Player player, int index)";
        private const string ScheduleSignature =
            "private static void ScheduleExtraBursts(string soulId, string trigger, Attack payload,";
        private const string AdvanceSignature = "private static void AdvanceBursts(Player player)";
        private const string InvokeSignature = "private static bool InvokeFireProjectileBurst(Attack payload)";
        private const string TickSignature = "public static void Tick(Player player)";
        private const string ResetSignature = "public static void Reset()";

        // ============================================================================================
        // 一、Core 排程真值表（MonsterAttackBurstRules）
        // ============================================================================================

        [Fact]
        public void Core_Classify_TruthTable_ProjectileBursts_ZeroOneMany()
        {
            // 投射物：≤0 ⇒ ZeroBursts（原版条件恒假，不凭空造弹）
            Assert.Equal(MonsterAttackBurstKind.ZeroBursts, MonsterAttackBurstRules.Classify(Projectile, 0));
            Assert.Equal(MonsterAttackBurstKind.ZeroBursts, MonsterAttackBurstRules.Classify(Projectile, -1));
            Assert.Equal(MonsterAttackBurstKind.ZeroBursts, MonsterAttackBurstRules.Classify(Projectile, -99));
            // 投射物：==1 ⇒ 既有单发路径原样（不排程）
            Assert.Equal(MonsterAttackBurstKind.NotScheduled, MonsterAttackBurstRules.Classify(Projectile, 1));
            // 投射物：>=2 ⇒ 多发排程
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, MonsterAttackBurstRules.Classify(Projectile, 2));
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, MonsterAttackBurstRules.Classify(Projectile, 3));
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, MonsterAttackBurstRules.Classify(Projectile, 16));

            // 总发数：投射物按原值（≤0 ⇒ 0）
            Assert.Equal(0, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, 0));
            Assert.Equal(0, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, -1));
            Assert.Equal(1, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, 1));
            Assert.Equal(2, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, 2));
            Assert.Equal(3, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, 3));
            Assert.Equal(16, MonsterAttackBurstRules.ResolveTotalBursts(Projectile, 16));
        }

        [Fact]
        public void Core_Classify_TruthTable_NonProjectile_NeverReadsBursts()
        {
            // ★B20#2 震地 gjall_attack_shake 的真实形态：area + m_projectileBursts=4。
            // 原版 DoAreaAttack 从不读 bursts ⇒ 绝不许被排成多发（去掉投射物闸必红）。
            int[] nonProjectileKinds = { Horizontal, Vertical, None, Area, TriggerProjectile };
            int[] burstsValues = { 0, 1, 2, 3, 4, 16 };
            for (int k = 0; k < nonProjectileKinds.Length; k++)
            {
                for (int b = 0; b < burstsValues.Length; b++)
                {
                    Assert.Equal(MonsterAttackBurstKind.NotScheduled,
                        MonsterAttackBurstRules.Classify(nonProjectileKinds[k], burstsValues[b]));
                    Assert.Equal(1, MonsterAttackBurstRules.ResolveTotalBursts(nonProjectileKinds[k], burstsValues[b]));
                }
            }
            // 具体负例：B20#2 形态
            var b20Shake = new MonsterAttackBurstSpec(Area, 4, 0.5f, 1, 10f);
            MonsterAttackBurstPlan p = MonsterAttackBurstRules.Resolve(in b20Shake);
            Assert.Equal(MonsterAttackBurstKind.NotScheduled, p.Kind);
            Assert.Equal(1, p.TotalBursts);
            Assert.Equal(0, p.ExtraBursts);
            Assert.False(p.SchedulesExtra);
        }

        [Fact]
        public void Core_DataFacts_ThreeRescuedElementalMoves_ScheduleMatchesAssetValues()
        {
            // 原版资产事实（UnityPy 读 bundle c4210710，2026-12-18 B5 实测）：
            // B05#0 hatchling_spit_cold : projectile bursts=3 interval=0.3 projectiles=1 vel=15
            var b05 = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 3, 0.3f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, b05.Kind);
            Assert.True(b05.SchedulesExtra);
            Assert.Equal(3, b05.TotalBursts);
            Assert.Equal(2, b05.ExtraBursts);
            Assert.Equal(0.3f, b05.IntervalSeconds, 4);
            Assert.Equal(1, b05.ProjectilesPerBurst);
            Assert.Equal(15f, b05.ProjectileVelocity, 4);
            Assert.Equal(0f, b05.OffsetSeconds(0), 4);
            Assert.Equal(0.3f, b05.OffsetSeconds(1), 4);
            Assert.Equal(0.6f, b05.OffsetSeconds(2), 4);

            // B20#0 gjall_attack_spit : projectile bursts=2 interval=0.7 projectiles=1 vel=15（弹体 m_aoe=4.0）
            var b20 = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 2, 0.7f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, b20.Kind);
            Assert.True(b20.SchedulesExtra);
            Assert.Equal(2, b20.TotalBursts);
            Assert.Equal(1, b20.ExtraBursts);
            Assert.Equal(0.7f, b20.IntervalSeconds, 4);
            Assert.Equal(1, b20.ProjectilesPerBurst);
            Assert.Equal(15f, b20.ProjectileVelocity, 4);
            Assert.Equal(0f, b20.OffsetSeconds(0), 4);
            Assert.Equal(0.7f, b20.OffsetSeconds(1), 4);

            // B23#0 BonemawSerpent_spit : projectile bursts=3 interval=0.2 projectiles=1 vel=20
            var b23 = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 3, 0.2f, 1, 20f));
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, b23.Kind);
            Assert.True(b23.SchedulesExtra);
            Assert.Equal(3, b23.TotalBursts);
            Assert.Equal(2, b23.ExtraBursts);
            Assert.Equal(0.2f, b23.IntervalSeconds, 4);
            Assert.Equal(1, b23.ProjectilesPerBurst);
            Assert.Equal(20f, b23.ProjectileVelocity, 4);
            Assert.Equal(0f, b23.OffsetSeconds(0), 4);
            Assert.Equal(0.2f, b23.OffsetSeconds(1), 4);
            Assert.Equal(0.4f, b23.OffsetSeconds(2), 4);
        }

        [Fact]
        public void Core_SingleBurstProjectile_TrollThrow_Unchanged_NoExtraSchedule()
        {
            // B08#2 troll_throw：projectile bursts=1（今天正常出弹，禁回归破坏）；
            // B17 自 F-23 映射 TrollFrost，投掷 trollsnow_throw 是 m_projectileBursts=2 × 4 枚（MultiBurst 路径），
            // 本用例只锁「单发（bursts==1）绝不排第二发」口径本身。
            var tollThrow = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 1, 0f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.NotScheduled, tollThrow.Kind);
            Assert.Equal(1, tollThrow.TotalBursts);
            Assert.Equal(0, tollThrow.ExtraBursts);
            Assert.False(tollThrow.SchedulesExtra);
            // 即使数据里单发顺带写了 interval，也绝不排第二发
            var withInterval = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 1, 0.7f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.NotScheduled, withInterval.Kind);
            Assert.False(withInterval.SchedulesExtra);
        }

        [Fact]
        public void Core_ZeroAndNegativeBursts_ProduceZeroProjectiles_NotInvented()
        {
            MonsterAttackBurstPlan zero = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, 0, 0.5f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.ZeroBursts, zero.Kind);
            Assert.Equal(0, zero.TotalBursts);
            Assert.Equal(0, zero.ExtraBursts);
            Assert.False(zero.SchedulesExtra);
            Assert.Equal(0f, zero.OffsetSeconds(1), 4);

            MonsterAttackBurstPlan negative = MonsterAttackBurstRules.Resolve(new MonsterAttackBurstSpec(Projectile, -5, 0.5f, 1, 15f));
            Assert.Equal(MonsterAttackBurstKind.ZeroBursts, negative.Kind);
            Assert.Equal(0, negative.TotalBursts);
            Assert.False(negative.SchedulesExtra);
        }

        [Fact]
        public void Core_IntervalSanitization_AndOffsetFormula()
        {
            // 有限正间隔原样
            Assert.Equal(0.25f, MonsterAttackBurstRules.ResolveIntervalSeconds(0.25f), 4);
            Assert.Equal(1.0f, MonsterAttackBurstRules.BurstOffsetSeconds(4, 0.25f), 4);
            // 0 / 负数 / NaN / ±Infinity 一律清洗为 0（不卡死、不拖出长延迟）
            float[] bad = { 0f, -0.5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            for (int i = 0; i < bad.Length; i++)
            {
                Assert.Equal(0f, MonsterAttackBurstRules.ResolveIntervalSeconds(bad[i]), 4);
                Assert.Equal(0f, MonsterAttackBurstRules.BurstOffsetSeconds(3, bad[i]), 4);
            }
            // index <= 0 恒 0（首发偏移恒 0）
            Assert.Equal(0f, MonsterAttackBurstRules.BurstOffsetSeconds(0, 2.5f), 4);
            Assert.Equal(0f, MonsterAttackBurstRules.BurstOffsetSeconds(-2, 2.5f), 4);
        }

        // ============================================================================================
        // 二、变异反例（内存替身）：发数写死 1 / 排程间隔改错 / 去掉投射物闸
        // ============================================================================================

        [Fact]
        public void Mutant_BurstCountHardcodedToOne_IsCaughtByTruthTable()
        {
            // 变异体：发数写死 1（= 旧行为「克隆路径只当场发 1 发」）⇒ 三条被救招的发数/补发数全对不上
            int mutantTotal = 1;
            int mutantExtra = 0;
            var moves = new[]
            {
                new MonsterAttackBurstSpec(Projectile, 3, 0.3f, 1, 15f), // B05#0
                new MonsterAttackBurstSpec(Projectile, 2, 0.7f, 1, 15f), // B20#0
                new MonsterAttackBurstSpec(Projectile, 3, 0.2f, 1, 20f), // B23#0
            };
            for (int i = 0; i < moves.Length; i++)
            {
                MonsterAttackBurstPlan p = MonsterAttackBurstRules.Resolve(in moves[i]);
                Assert.True(p.SchedulesExtra, "三条被救招必须进入多发补发");
                Assert.NotEqual(mutantTotal, p.TotalBursts);
                Assert.NotEqual(mutantExtra, p.ExtraBursts);
                Assert.Equal(moves[i].ProjectileBursts, p.TotalBursts);
                Assert.Equal(moves[i].ProjectileBursts - 1, p.ExtraBursts);
            }
        }

        [Fact]
        public void Mutant_BurstIntervalWrong_IsCaughtByScheduleTable()
        {
            // 变异体①：间隔用错（×2）⇒ 三条招的所有补发偏移都与真值表不符
            var moves = new[]
            {
                new MonsterAttackBurstSpec(Projectile, 3, 0.3f, 1, 15f),
                new MonsterAttackBurstSpec(Projectile, 2, 0.7f, 1, 15f),
                new MonsterAttackBurstSpec(Projectile, 3, 0.2f, 1, 20f),
            };
            for (int m = 0; m < moves.Length; m++)
            {
                MonsterAttackBurstPlan p = MonsterAttackBurstRules.Resolve(in moves[m]);
                for (int i = 1; i < p.TotalBursts; i++)
                {
                    float expected = i * moves[m].BurstInterval;
                    float wrongDouble = i * (moves[m].BurstInterval * 2f);
                    Assert.Equal(expected, p.OffsetSeconds(i), 4);
                    Assert.True(Math.Abs(p.OffsetSeconds(i) - wrongDouble) > 0.01f,
                        "间隔改错（×2）必须与真值表偏移不同");
                }
                // 变异体②：忽略间隔（全 0）⇒ 第 1 发偏移也不符
                Assert.True(Math.Abs(p.OffsetSeconds(1) - 0f) > 0.01f, "非零间隔不能被当成 0");
            }
        }

        [Fact]
        public void Mutant_RemoveProjectileKindGate_IsCaughtByAreaCounterexample()
        {
            // 变异体：去掉「先看是不是投射物」的闸，只看 bursts 数值判定
            int MutantKind(int attackType, int bursts)
            {
                if (bursts <= 0) return (int)MonsterAttackBurstKind.ZeroBursts;
                if (bursts == 1) return (int)MonsterAttackBurstKind.NotScheduled;
                return (int)MonsterAttackBurstKind.MultiBurst;
            }
            // B20#2 震地：Area + bursts=4 的真实形态
            Assert.Equal((int)MonsterAttackBurstKind.NotScheduled, (int)MonsterAttackBurstRules.Classify(Area, 4));
            Assert.NotEqual((int)MonsterAttackBurstRules.Classify(Area, 4), MutantKind(Area, 4));
            // 近战/None/TriggerProjectile 同样
            Assert.NotEqual((int)MonsterAttackBurstRules.Classify(Horizontal, 4), MutantKind(Horizontal, 4));
            Assert.NotEqual((int)MonsterAttackBurstRules.Classify(None, 16), MutantKind(None, 16));
            Assert.NotEqual((int)MonsterAttackBurstRules.Classify(TriggerProjectile, 4), MutantKind(TriggerProjectile, 4));
        }

        // ============================================================================================
        // 三、宿主接线源码锁（BeastAttackRuntime.cs）
        // ============================================================================================

        private static bool MultiBurstHostInvariant(string code)
        {
            string fire = SourceLockKit.ExtractMethodBody(code, FireSignature);
            string schedule = SourceLockKit.ExtractMethodBody(code, ScheduleSignature);
            string advance = SourceLockKit.ExtractMethodBody(code, AdvanceSignature);
            string invoke = SourceLockKit.ExtractMethodBody(code, InvokeSignature);
            string tick = SourceLockKit.ExtractMethodBody(code, TickSignature);
            string reset = SourceLockKit.ExtractMethodBody(code, ResetSignature);

            // ① Fire 只喂克隆 Attack 的四个原始事实，判据在 Core（宿主不自算发数/间隔）
            bool feedsCore = fire.Contains("new MonsterAttackBurstSpec((int)payload.m_attackType, payload.m_projectileBursts,")
                && fire.Contains("payload.m_burstInterval, payload.m_projectiles, payload.m_projectileVel);")
                && fire.Contains("MonsterAttackBurstRules.Resolve(in burstSpec)")
                && !fire.Contains("m_projectileBursts =");

            // ② 原版单发路径仍在（不改原版 Attack、仍只一处 StartWithoutAnimation）：
            //    多发时 StartWithoutAnimation 之后还要当场调 FireProjectileBurst 并排其余发（不再只靠原版那条单发路径）
            int startAt = fire.IndexOf("payload.StartWithoutAnimation(", StringComparison.Ordinal);
            int firstBurstAt = fire.IndexOf("InvokeFireProjectileBurst(payload)", StringComparison.Ordinal);
            int scheduleAt = fire.IndexOf("ScheduleExtraBursts(soulId, trigger, payload, burstPlan, Time.time);",
                StringComparison.Ordinal);
            bool firesFirstThenSchedules = startAt >= 0 && firstBurstAt > startAt && scheduleAt > firstBurstAt
                && fire.Contains("if (burstPlan.SchedulesExtra)");

            // ③ 补发走原版 FireProjectileBurst（唯一反射入口、不写 Attack 字段）
            bool invokeIsVanillaEntry = code.Contains(
                    "HarmonyLib.AccessTools.Method(typeof(Attack), \"FireProjectileBurst\")")
                && invoke.Contains("HarmonyLib.MethodInvoker.GetHandler(method)")
                && invoke.Contains("s_fireProjectileBurst(payload,")
                && invoke.Contains("if (payload == null) return false;")
                && !code.Contains("m_projectileBursts =")
                && !code.Contains("m_burstInterval =");

            // ④ 补发队列：满则立即补完不丢伤害；Tick 推进；真身结束/死亡丢弃；Reset 清空
            bool scheduleKeepsDamage = schedule.Contains("plan.ExtraBursts <= 0") && schedule.Contains("AllocateBurst()")
                && schedule.Contains("InvokeFireProjectileBurst(payload)")
                && schedule.Contains("s_bursts[slot].Plan = plan;");
            bool tickAdvances = tick.Contains("AdvanceBursts(player);");
            bool advanceGuards = advance.Contains("player == null || player.IsDead()")
                && advance.Contains("TrueBodyInput.ActiveSoulId")
                && advance.Contains("ClearBurst(i);")
                && advance.Contains("s_bursts[i].Plan.OffsetSeconds(next)")
                && advance.Contains("InvokeFireProjectileBurst(s_bursts[i].Payload)");
            bool resetClears = reset.Contains("for (int i = 0; i < s_bursts.Length; i++) ClearBurst(i);")
                && reset.Contains("BeastAttackPool.Reset();");

            return feedsCore && firesFirstThenSchedules && invokeIsVanillaEntry
                && scheduleKeepsDamage && tickAdvances && advanceGuards && resetClears;
        }

        [Fact]
        public void Host_MultiBurst_WiringInvariant_Holds()
        {
            string runtime = ReadCode(RuntimeRel);
            Assert.True(MultiBurstHostInvariant(runtime),
                "B5 多发排程宿主接线不完整：Core 单源 / 原版 FireProjectileBurst 入口 / Tick 推进 / 真身结束丢弃 / Reset 清队列");
            // 「bursts≠1 不再走 StartWithoutAnimation 单发路径」：调用点仍只有 1 处（既有铁律），
            // 但多发分支必须在它之后调原版 FireProjectileBurst 并排程其余发
            Assert.Equal(1, CountOf(runtime, "payload.StartWithoutAnimation("));
            Assert.Equal(1, CountOf(runtime, "MonsterAttackBurstRules.Resolve("));
            Assert.Equal(1, CountOf(runtime, "HarmonyLib.AccessTools.Method(typeof(Attack), \"FireProjectileBurst\")"));
            Assert.Equal(1, CountOf(runtime, "AdvanceBursts(player);"));
            // 既有禁反射源码锁的硬约束：本文件不许出现那个反射命名空间串（只用 HarmonyLib 类型）
            Assert.DoesNotContain("System.Reflection", ReadRaw(RuntimeRel), StringComparison.Ordinal);
        }

        [Fact]
        public void Host_MultiBurst_Mutants_AreCaughtByInvariant()
        {
            string runtime = ReadCode(RuntimeRel);
            Assert.True(MultiBurstHostInvariant(runtime));

            // 变异①：多发分支不再当场发第 0 发（删掉 InvokeFireProjectileBurst(payload) 调用）⇒ 必红
            string noFirst = runtime.Replace("if (!InvokeFireProjectileBurst(payload))", "if (false)");
            Assert.NotEqual(runtime, noFirst);
            Assert.False(MultiBurstHostInvariant(noFirst), "删掉第 0 发补调必须被锁抓出");

            // 变异②：不再排其余发（删掉 ScheduleExtraBursts 调用）⇒ 必红
            string noSchedule = runtime.Replace(
                "ScheduleExtraBursts(soulId, trigger, payload, burstPlan, Time.time);", "");
            Assert.NotEqual(runtime, noSchedule);
            Assert.False(MultiBurstHostInvariant(noSchedule), "删掉其余发排程必须被锁抓出");

            // 变异③：Tick 不再推进补发 ⇒ 必红
            string noTick = runtime.Replace("AdvanceBursts(player);", "");
            Assert.NotEqual(runtime, noTick);
            Assert.False(MultiBurstHostInvariant(noTick), "删掉 Tick 补发推进必须被锁抓出");

            // 变异④：补发不再看 Core 排程（直接把 SchedulesExtra 判成 false）⇒ 必红
            string noGate = runtime.Replace("if (burstPlan.SchedulesExtra)", "if (false)");
            Assert.NotEqual(runtime, noGate);
            Assert.False(MultiBurstHostInvariant(noGate), "绕开 Core 排程闸必须被锁抓出");
        }

        [Fact]
        public void Host_MultiBurst_DoesNotTouchMaxPendingOrHardDropSeconds()
        {
            // B5 当时的 T-08 约定：B5 只发弹不动 pending 语义（待 B7 统一重议）。
            // B7（T-08/规格 §2.5/O-22）已重议：MaxPending 4→8、HardDropSeconds 2.5→MaxLockSeconds+0.5（B23 后=10.5），
            // 且两者派生自 Core 单源 ⇒ 本锁按新口径同步：禁旧字面量回来，必须引用 Core 常量。
            string raw = ReadRaw(RuntimeRel);
            Assert.Equal(1, CountOf(raw, "private const int MaxPending = MonsterAttackTimingRules.MaxPendingAttacks;"));
            Assert.Equal(1, CountOf(raw, "private const float HardDropSeconds = MonsterAttackTimingRules.HardDropSeconds;"));
            Assert.Equal(0, CountOf(raw, "private const int MaxPending = 4;"));
            Assert.Equal(0, CountOf(raw, "private const float HardDropSeconds = 2.5f;"));
            Assert.Contains("private const int MaxBurstTracks = 4;", raw, StringComparison.Ordinal);
            // 补发队列与 pending 队列各自独立清点（不共用 MaxPending）
            Assert.Contains("private static readonly PendingBurst[] s_bursts = new PendingBurst[MaxBurstTracks];",
                raw, StringComparison.Ordinal);
        }

        [Fact]
        public void Host_MultiBurst_SchedulerOnlyReachableFromTemplateFire()
        {
            // BA5（K-B1）起 Boss 可达：调度入口只挂在 Fire（Fire 只由 TryExecute 排上的 pending 触发；TryExecute 第一道门是 AppliesTo，已放开 Boss）。
            string code = ReadCode(RuntimeRel);
            Assert.Contains("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;", code,
                StringComparison.Ordinal);
            Assert.Equal(1, CountOf(code, "MonsterAttackBurstRules.Resolve("));
            Assert.Equal(1, CountOf(code, "ScheduleExtraBursts(soulId, trigger, payload, burstPlan, Time.time);"));
            Assert.Equal(1, CountOf(code, "AdvanceBursts(player);"));
            // 非投射物（近战 / 震地 Area）从不进入补发：分类器已由 Core 测钉死，这里钉宿主只认 SchedulesExtra
            Assert.Equal(1, CountOf(code, "if (burstPlan.SchedulesExtra)"));
            // Fire 里的场景只可能是 TryExecute 分配的 pending（AppliesTo BA5 起含 S 系）：源码上 Resolve 在 Fire 体里
            string fire = SourceLockKit.ExtractMethodBody(code, FireSignature);
            Assert.Contains("MonsterAttackBurstRules.Resolve(in burstSpec)", fire, StringComparison.Ordinal);
            // BA5 新增：Boss 多发可达锁——全 8 只 Boss 过 TryExecute 第一道门（多发排程对 Boss 可达；具体 Boss 多发案例归 BA7）
            foreach (string soul in new[] { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" })
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul), soul + " Boss 必须可达多发排程（进池门）");
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private const string RuntimeRel = "src/BeastAttackRuntime.cs";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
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
    }
}
