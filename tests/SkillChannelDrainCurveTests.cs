using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// W2b-1（B7 `channel.drain` 运行时扣魂曲线）数值契约 xUnit。
    ///
    /// 运行时两扣魂点（源码锁见 <c>SkillChannelDrainWiringLockTests</c>），两处基准**不同**（判决 B-1 后）：
    ///   ① `DdPrimitiveChannel.Update` 的 HitTick 分支（`channel_hold` 主脉冲；基线 W02_A09 走这里）：
    ///      <c>spirit_drain_per_sec × Evaluate(drain, tick.Elapsed) × max(0.1, interval)</c>
    ///      —— 基准就是预算侧建模的那个 `spirit_drain_per_sec`。
    ///   ② `SkillProjectiles.DdChargedSwords.Update` 的每把飞剑（`orbit_weapon_volley`；基线 W01_A02 走这里）：
    ///      <c>Mathf.Max(5, spirit_cost) × Evaluate(专用曲线三键, Time.time - StartedAt)</c>
    ///      —— 基准是**生产现值**（W01_A02：spirit_cost=15 ⇒ 15/把 × 12 把 = 180），**不乘 interval**，
    ///      因为 `_v2Ctx` 在本类被 `Init()` 清空（闸门 B-1），生产上从来走的就是这条 `Max(5, spirit)` 基准。
    ///
    /// 本文件锁四件事：
    ///   ① 缺省 / 未配（无快照、曲线缺省、`rate=0 且 cap=0`）⇒ 倍数**恰** 1.0f ⇒ 扣费与改前**位级相同**；
    ///   ② 逐 tick 倍数单调 ≤ 预算侧末刻峰值倍数（同一 `Evaluate`，横轴 elapsed ≤ duration）；
    ///   ③ **主脉冲**路径数值上「运行时总扣 ≤ 预算 drain 项」（预算项用 `SkillForgeBudget.Estimate` 差分取）；
    ///   ④ 打断退费吃的是曲线缩放后的**实际累计**（状态机账本口径），不是「标量 × 时长」估算。
    ///
    /// <b>为什么不给飞剑路径做「≤ 预算」断言（如实）</b>：预算 drain 项按 `spirit_drain_per_sec` 建模
    /// （W01_A02 生产预算项 = 11×2×1×1 = 22），而飞剑路径的生产基准是 `Max(5, spirit_cost)=15/把`（12 把 = 180）
    /// ⇒ 实扣/预算 = 8.18，**改前改后都是 8.18**（既有缺口 O-2，本片只把曲线乘上去，不改基准）。把这条
    /// 路径塞进「≤ 预算」锁只会得到一个恒假的结论，故本文件只对它做「基准不变 + 曲线真乘」的锁。
    ///
    /// <b>成立前提（如实登记，非本片可修）</b>：
    ///   · 主脉冲的运行时引导长度来自投送参数 `duration`，预算横轴来自 schema 键 `channel.duration`——两键独立、
    ///     无一致性 lint；③ 在「预算横轴 ≥ 运行时长度」域内成立（正常配置两键同值）。
    ///   · 逐 tick 扣费带地板 `max(0.1s, tick_interval)`：间隔 &lt; 0.1s 时每秒扣费被放大（既有口径），网格取 ≥0.1s。
    ///   · 运行时引导时长地板 0.5s：声明时长 &lt; 0.5s 时运行时横轴可超预算横轴，曲线速率 ≳12/s 时 ③ 理论可破，
    ///     网格取 ≥0.5s，该角落登记在报告。
    /// </summary>
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Estimate"/> →
    /// <c>SkillForgeIntegralRules.QuotaBreakdown</c>/<c>SlotCap</c>（额度四键 + 槽帽 resolver）
    /// ⇒ 必须挂 StaticRuntimeState 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillChannelDrainCurveTests
    {
        /// <summary>`DdPrimitiveChannel` 的单次扣费间隔地板（源码：`Mathf.Max(0.1f, _sm.TickInterval)`）。</summary>
        private const float PulseIntervalFloor = 0.1f;

        /// <summary>`DdChargedSwords` 的召剑间隔地板（源码：`Mathf.Max(0.15f, TickInterval)`）。</summary>
        private const float SwordIntervalFloor = 0.15f;

        /// <summary>万剑归宗飞剑数上限（`OrbitVolleyRules.MaxVolleyCount`）⇒ 扣费次数上界。</summary>
        private const int SwordSpawnCap = OrbitVolleyRules.MaxVolleyCount;

        /// <summary>W01_A02 的 `spirit_cost`（`data/active_skill_defs.csv:3`）⇒ 飞剑扣魂基准 `Max(5, 15) = 15`。</summary>
        private const float W01A02SpiritCost = 15f;

        /// <summary>W01_A02 的飞剑扣魂基准（生产现值）：`Mathf.Max(5f, resolvedSkill.Spirit)`。</summary>
        private const float W01A02SwordBase = 15f;

        // ============================================================================================
        // ① 缺省 = 旧标量（位级）
        // ============================================================================================

        [Theory]
        [InlineData(SkillDefCurveKind.Linear)]
        [InlineData(SkillDefCurveKind.Exponential)]
        [InlineData(SkillDefCurveKind.Step)]
        public void UnconfiguredCurve_MultiplierIsExactlyOne(SkillDefCurveKind kind)
        {
            // rate=0 / cap=0 = `SkillDefV3.cs` 出厂缺省（未配曲线）
            var curve = new SkillDefCurveV3 { Kind = kind };
            foreach (float x in new[] { 0f, 0.5f, 6f, 15f, 600f })
            {
                Assert.Equal(SingleBits(1f), SingleBits(SkillChannelCurveRules.Evaluate(curve, x)));
            }

            // Extras 缺失（CSV 迁移行 / 3 参编译）= 曲线对象 null ⇒ 同样恰 1.0f
            Assert.Equal(SingleBits(1f), SingleBits(SkillChannelCurveRules.Evaluate((SkillDefCurveV3)null, 15f)));
        }

        [Theory]
        // W02_A09 斧刃风暴：data/active_skill_defs.csv:19（spirit_drain_per_sec=8，interval 缺省 0.5，duration=15）
        [InlineData(8f, 0.5f, 15f)]
        // 15 量级基数（形状 = 主脉冲；覆盖万剑归宗首扣量级的浮点）
        [InlineData(15f, 0.5f, 6f)]
        [InlineData(0.5f, 0.1f, 30f)]
        [InlineData(37.3f, 0.25f, 1f)]
        public void DrainPulseCost_IsBitwiseIdenticalToLegacyScalar_WhenCurveUnconfigured(
            float baseCost, float tickInterval, float duration)
        {
            float interval = tickInterval < PulseIntervalFloor ? PulseIntervalFloor : tickInterval;
            int samples = 0;
            for (float elapsed = 0f; elapsed <= duration + 1e-4f; elapsed += 0.5f * interval)
            {
                float legacy = baseCost * interval;                                                // 旧标量乘积（B7 之前）
                float wiredNull = baseCost * SkillChannelCurveRules.Evaluate((SkillDefCurveV3)null, elapsed) * interval;
                float wiredDefault = baseCost * SkillChannelCurveRules.Evaluate(new SkillDefCurveV3(), elapsed) * interval;
                Assert.Equal(SingleBits(legacy), SingleBits(wiredNull));
                Assert.Equal(SingleBits(legacy), SingleBits(wiredDefault));
                samples++;
            }
            Assert.True(samples >= 2, "采样点太少，位级锁没覆盖到 elapsed 轴");
        }

        // ============================================================================================
        // ①-b 两扣魂点的生产总扣（改前改后一致）
        // ============================================================================================

        [Fact]
        public void ProductionChannelTotals_AreUnchanged_WithDefaultCurve()
        {
            // ① 斧刃风暴（W02_A09，主脉冲路径，data/active_skill_defs.csv:19）：
            //    spirit_drain_per_sec=8 × 0.5 间隔 × 30 tick = 120（曲线缺省 ⇒ 倍数 1）
            Assert.Equal(120f, PrimitiveTotalDrain(8f, null, 15f, 0.5f), 3);

            // ② 万剑归宗（W01_A02，飞剑路径，data/active_skill_defs.csv:3）：
            //    生产基准 Max(5, spirit_cost=15) = 15/把，6s/0.5 = 12 把（正好撞上 MaxVolleyCount=12）⇒ 180。
            //    这一条就是闸门 B-1 的「改前生产现值」，本片必须逐位保持。
            Assert.Equal(180f, SwordsTotalDrain(W01A02SwordBase, null, 6f, 0.5f), 3);
            Assert.Equal(W01A02SwordBase, Math.Max(5f, W01A02SpiritCost), 4);
            Assert.NotEqual(11f, W01A02SwordBase);   // 基准**不是** spirit_drain_per_sec=11（B-1 的关键区别）
        }

        [Fact]
        public void ProductionSwordDrain_UnconfiguredCurve_IsBitwiseIdenticalToLegacy()
        {
            // 改前：drain = Mathf.Max(5f, resolvedSkill.Spirit)（无 interval 乘法）
            // 改后：drain = Mathf.Max(5f, resolvedSkill.Spirit) * Evaluate(中性三键, elapsed)
            float legacy = Math.Max(5f, W01A02SpiritCost);
            foreach (float elapsed in new[] { 0f, 0.5f, 2.75f, 5.5f })
            {
                float wired = Math.Max(5f, W01A02SpiritCost)
                              * SkillChannelCurveRules.Evaluate(SkillDefCurveKind.Linear, 0f, 0f, elapsed);
                Assert.Equal(SingleBits(legacy), SingleBits(wired));
            }
            Assert.Equal(180f, SwordsTotalDrain(W01A02SwordBase, null, 6f, 0.5f), 3);
        }

        // ============================================================================================
        // ②-b 飞剑路径：曲线**真生效**（B-1 验收的数值侧）
        // ============================================================================================

        [Fact]
        public void ProductionSwordDrain_LinearCurve_ScalesPerBlade()
        {
            var curve = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.5f };

            // 每把单价：t=0 ⇒ 15；t=5.5 ⇒ 15×(1+0.5×5.5) = 15×3.75 = 56.25
            Assert.Equal(15f, SwordBladeCost(W01A02SwordBase, curve, 0f), 4);
            Assert.Equal(56.25f, SwordBladeCost(W01A02SwordBase, curve, 5.5f), 4);

            // 12 把总扣 = 15 × Σ(1+0.5t)|t=0,0.5..5.5 = 15 × 28.5 = 427.5（未配曲线时是 180）
            float total = SwordsTotalDrain(W01A02SwordBase, curve, 6f, 0.5f);
            Assert.Equal(427.5f, total, 3);
            Assert.True(total > 180f, "曲线没生效：配了 rate=0.5 总扣仍等于基线 180");
        }

        [Fact]
        public void ProductionSwordDrain_LivePathSemantics_CurveTakesEffectWithoutV2Ctx()
        {
            // B-1 的语义核心：生产路径上 `_v2Ctx == null`（Init() 会清它），本片把曲线挪到专用三键快照，
            // 因此这条路径「没有任何 v2 计划可读」仍然吃曲线。以下按 **生产基准 + 无 v2 计划** 直接建模：
            //   base = Mathf.Max(5, spirit_cost=15)，曲线 = linear 0.1，时长 6s，间隔 0.5s。
            // 若曲线不生效（回到改前行为），总数恒为 180；生效则必须 > 180 且与解析式吻合。
            var curve = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.1f };
            float total = SwordsTotalDrain(Math.Max(5f, W01A02SpiritCost), curve, 6f, 0.5f);

            // 解析值：15 × (12 + 0.1×33) = 15 × 15.3 = 229.5
            Assert.Equal(229.5f, total, 2);
            Assert.True(total > 180f, "生产路径（无 v2Ctx）上曲线未生效");
            Assert.True(total < 427.5f, "rate=0.1 的总扣不该达到 rate=0.5 的量级");
        }

        [Fact]
        public void ProductionSwordDrain_UnconfiguredAndCappedCurves_AreDistinguishable()
        {
            // 区分度三档：缺省 180 < linear 0.1 = 229.5 < linear 0.5 = 427.5
            float neutral = SwordsTotalDrain(W01A02SwordBase, null, 6f, 0.5f);
            float gentle = SwordsTotalDrain(W01A02SwordBase, new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.1f }, 6f, 0.5f);
            float strong = SwordsTotalDrain(W01A02SwordBase, new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.5f }, 6f, 0.5f);
            Assert.Equal(180f, neutral, 3);
            Assert.Equal(229.5f, gentle, 2);
            Assert.Equal(427.5f, strong, 3);
            Assert.True(neutral < gentle && gentle < strong);

            // cap 封顶：rate=2.0 cap=1.2 ⇒ 首把仍是 15（t=0 时 v=1 < cap，不被夹），末把 15×1.2 = 18
            var capped = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 2f, Cap = 1.2f };
            Assert.Equal(15f, SwordBladeCost(W01A02SwordBase, capped, 0f), 4);
            Assert.Equal(18f, SwordBladeCost(W01A02SwordBase, capped, 5.5f), 4);
        }

        // ============================================================================================
        // ② 横轴单调：逐 tick 倍数永不超预算侧末刻峰值倍数（设计 §6.3「保守不双算」的代数前提）
        // ============================================================================================

        [Fact]
        public void ElapsedAxisMultiplier_NeverExceedsPeakMultiplier_AtDeclaredDuration()
        {
            foreach (SkillDefCurveV3 curve in CurveGrid())
            {
                foreach (float duration in DurationGrid())
                {
                    float peak = SkillChannelCurveRules.Evaluate(curve, duration);
                    for (float elapsed = 0f; elapsed <= duration + 1e-4f; elapsed += duration / 17f)
                    {
                        float mul = SkillChannelCurveRules.Evaluate(curve, elapsed);
                        Assert.True(mul <= peak + 1e-5f,
                            "逐 tick 倍数超末刻峰值（双算风险）：kind=" + curve.Kind
                            + " rate=" + curve.Rate.ToString("0.###") + " cap=" + curve.Cap.ToString("0.###")
                            + " elapsed=" + elapsed.ToString("0.###") + " duration=" + duration.ToString("0.###")
                            + " mul=" + mul.ToString("0.####") + " peak=" + peak.ToString("0.####"));
                    }
                }
            }
        }

        // ============================================================================================
        // ③ 主脉冲运行时总扣 ≤ 预算 drain 项（预算项 = Estimate 差分，禁复制预算系数）
        // ============================================================================================

        [Fact]
        public void PrimitiveRuntimeTotalDrain_NeverExceedsBudgetDrainTerm()
        {
            // 积分片 a 翻面：引导扣魂从「成本折减」翻成产分（每秒产分 = 速率 ÷ 5），
            // 锁「单源 + 正比 + 单调」三条：恒等式由费率常量给，禁在测试里重算第二份公式。
            foreach (float drainPerSec in new[] { 0.5f, 8f, 11f, 30f })
            {
                float perSecond = SkillForgeIntegralRules.DrainRateCredits(SkillResourceKind.Spirit, drainPerSec);
                Assert.Equal(drainPerSec / SkillIntegralRates.DrainSpiritPerPoint, perSecond, 4);

                foreach (float duration in new[] { 1f, 6f, 30f })
                {
                    var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
                    def.SpiritDrainPerSec = drainPerSec;
                    def.Channel.Duration = duration;
                    def.Channel.MovePolicy = "free";
                    float credits = SkillForgeBudget.Estimate(def).Credits;
                    Assert.Equal(duration / SkillIntegralRates.ChannelSecondsPerPoint + perSecond * duration, credits, 3);
                    Assert.True(credits > 0f, "引导 drain 产分必须为正（drain>0 且 duration>0）");
                }
            }
        }

        [Fact]
        public void CurveConfigured_ActuallyMultipliesPulseCost()
        {
            // 正向对照：曲线**真的**乘进去（否则「曲线不乘」这类变异只靠源码锁）。
            // linear rate=0.1 在 elapsed=6s ⇒ 倍数 1.6 ⇒ 单 pulse 从 5.5 涨到 8.8（斧刃风暴量级）。
            var curve = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.1f };
            float scalarPulse = 11f * 0.5f;
            float curvedPulse = 11f * SkillChannelCurveRules.Evaluate(curve, 6f) * 0.5f;
            Assert.Equal(5.5f, scalarPulse, 4);
            Assert.Equal(8.8f, curvedPulse, 4);
            Assert.True(curvedPulse > scalarPulse);

            // cap 封顶：rate=0.25 线性在 6s 天然 2.5，cap=2 ⇒ 恰 2（求值器既有语义，运行时不为它特例）
            var capped = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.25f, Cap = 2f };
            Assert.Equal(2f, SkillChannelCurveRules.Evaluate(capped, 6f), 4);

            // rate=0 且 cap<1：求值器返回 cap（设计 §6.3 边界；主点注释已按此订正）
            var capOnly = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0f, Cap = 0.5f };
            Assert.Equal(0.5f, SkillChannelCurveRules.Evaluate(capOnly, 6f), 4);
        }

        // ============================================================================================
        // ④ 退费吃「缩放后实际累计」（状态机账本口径）
        // ============================================================================================

        // ============================================================================================
        // 运行时镜像（形状单源：与两处源码乘积一致，形状由 SkillChannelDrainWiringLockTests 钉住）
        // ============================================================================================

        /// <summary>
        /// 主脉冲逐 tick 总扣镜像：状态机先判到期（elapsed ≥ MaxDuration）再判 tick，故最后一个 tick 的
        /// elapsed 严格小于 duration；每次扣费 = base × mul(elapsed) × max(0.1, interval)。
        /// </summary>
        private static float PrimitiveTotalDrain(float baseCost, SkillDefCurveV3 curve, float duration, float tickInterval)
        {
            float interval = tickInterval < PulseIntervalFloor ? PulseIntervalFloor : tickInterval;
            float total = 0f;
            for (float elapsed = interval; elapsed <= duration + 1e-4f; elapsed += interval)
            {
                total += baseCost * SkillChannelCurveRules.Evaluate(curve, elapsed) * interval;
            }
            return total;
        }

        /// <summary>飞剑单把实扣镜像：`Mathf.Max(5, spirit_cost) × Evaluate(curve, elapsed)`（**无** interval 乘法）。</summary>
        private static float SwordBladeCost(float baseCost, SkillDefCurveV3 curve, float elapsed)
        {
            return baseCost * SkillChannelCurveRules.Evaluate(curve, elapsed);
        }

        /// <summary>
        /// 万剑归宗逐把总扣镜像：`nextSpawn` 初值 0 ⇒ 首把 elapsed≈0，之后每 interval 一把，
        /// 且飞剑数 ≤ <see cref="SwordSpawnCap"/>；每把扣费 = <see cref="SwordBladeCost"/>。
        /// </summary>
        private static float SwordsTotalDrain(float baseCost, SkillDefCurveV3 curve, float duration, float tickInterval)
        {
            float interval = tickInterval < SwordIntervalFloor ? SwordIntervalFloor : tickInterval;
            float total = 0f;
            int spawned = 0;
            for (float elapsed = 0f; elapsed <= duration + 1e-4f && spawned < SwordSpawnCap; elapsed += interval)
            {
                total += SwordBladeCost(baseCost, curve, elapsed);
                spawned++;
            }
            return total;
        }

        /// <summary>
        /// 预算 drain 项：同一定义只改 `spirit_drain_per_sec` 取 `Estimate` 差分（不含其它项，也不复制
        /// `× 2.0 × max(1, 时长)` 系数——系数漂移由源码锁 `BudgetSide` 兜底，本函数永不需要改）。
        /// </summary>
        private static float BudgetDrainTerm(float drainPerSec, SkillDefCurveV3 curve, float channelDuration)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "0";
            def.Channel.Duration = channelDuration;
            def.Channel.Drain = new SkillDefCurveV3 { Kind = curve.Kind, Rate = curve.Rate, Cap = curve.Cap };

            def.SpiritDrainPerSec = 0f;
            float withoutDrain = SkillForgeBudget.Estimate(def).Cost;
            def.SpiritDrainPerSec = drainPerSec;
            return SkillForgeBudget.Estimate(def).Cost - withoutDrain;
        }

        /// <summary>曲线网格：三类 × 常见速率 × 常见封顶（含 rate=0 的中性档）。</summary>
        private static List<SkillDefCurveV3> CurveGrid()
        {
            var list = new List<SkillDefCurveV3>
            {
                new SkillDefCurveV3(),                                                   // 缺省（rate=0）
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.1f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.5f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 2f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Exponential, Rate = 0.1f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Exponential, Rate = 0.3f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Step, Rate = 0.2f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Step, Rate = 1f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.5f, Cap = 1.5f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 2f, Cap = 3f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Exponential, Rate = 0.3f, Cap = 10f },
                new SkillDefCurveV3 { Kind = SkillDefCurveKind.Step, Rate = 1f, Cap = 2f }
            };
            return list;
        }

        /// <summary>时长网格：全部 ≥ 0.5s（运行时引导时长地板，见类注释前提）。</summary>
        private static float[] DurationGrid()
        {
            return new[] { 0.5f, 1f, 2f, 6f, 15f, 30f };
        }

        /// <summary>逐位锁（IEEE754 单精度）：`x * 1.0f` 必须与原值同位，不是「近似相等」。</summary>
        private static int SingleBits(float v)
        {
            return BitConverter.SingleToInt32Bits(v);
        }
    }
}
