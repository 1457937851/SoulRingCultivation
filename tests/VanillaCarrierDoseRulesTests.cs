using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m17「泛化债收敛」内核测试（片 1）：<see cref="VanillaCarrierDoseRules"/> / <see cref="VanillaCarrierDoseNaming"/>。
    /// <para>
    /// 核心是**位级相等**：六份旧链（beam / root / spit / spike / cloud / nova）合并成一份内核后，单发/单跳的
    /// 浮点运算次序必须逐位不变（`float` 乘除不可交换，`(a/b)*c != a*c/b` 在 ULP 级不同）。
    /// 因此本文件用**独立照抄的旧公式**当 oracle（不调被测实现，防自证循环），六档 × 2000 随机 + 边界用例逐例
    /// 断言 <c>BitConverter.SingleToInt32Bits</c> 相等。
    /// </para>
    /// <para>
    /// 另有三类锁：① 闸门次序（新星先在「有效总量」上过 NaN/±Inf/≤0 闸再除，五份只在入参总量上过闸）；
    /// ② 两序真分歧（自证「保序」不是空话：同一组输入在两种次序下 ULP 不同）；
    /// ③ 失败文案逐字（键 + 全角括号/冒号，与六份旧实现逐字一致，端内按日志 key 检索）。
    /// </para>
    /// </summary>
    public sealed class VanillaCarrierDoseRulesTests
    {
        // ============================================================================================
        // 位级相等 oracle：**独立照抄**六份旧实现（旧 PerShotDamage/PerTickDamage + 调用方/函数内倍率）
        // 禁改成「调 VanillaCarrierDoseRules」—— 那就变成自己跟自己比，ULP 漂移永远抓不到。
        // ============================================================================================

        /// <summary>
        /// 旧五份（beam / root / spit / spike / cloud）：
        /// `PerShotDamage(planTotal, n)` / `PerTickDamage(planTotal, n)` 内部先除，倍率后乘
        /// （cloud 是函数内乘、其余是调用方外乘 —— 运算次序同为「先除后乘」）。
        /// </summary>
        private static float LegacyDivideThenMultiply(float planTotal, int doses, int fallbackDoses, float multiplier)
        {
            if (float.IsNaN(planTotal) || float.IsInfinity(planTotal) || planTotal <= 0f) return 0f;
            int n = doses > 0 ? doses : fallbackDoses;
            if (n <= 0) return 0f;
            return planTotal / n * multiplier;
        }

        /// <summary>旧新星：`effective = planTotal × 倍率` ⇒ `PerTickDamage(effective, ticks)`（闸在 effective 上）。</summary>
        private static float LegacyMultiplyThenDivide(float planTotal, int doses, int fallbackDoses, float multiplier)
        {
            if (float.IsNaN(planTotal) || float.IsInfinity(planTotal) || planTotal <= 0f) return 0f;
            int n = doses > 0 ? doses : fallbackDoses;
            if (n <= 0) return 0f;
            float effective = planTotal * multiplier;
            if (float.IsNaN(effective) || float.IsInfinity(effective) || effective <= 0f) return 0f;
            return effective / n;
        }

        private static int Bits(float v)
        {
            return BitConverter.SingleToInt32Bits(v);
        }

        private static string Hex(float v)
        {
            return "0x" + Bits(v).ToString("X8");
        }

        /// <summary>六载体组合（份数 / 回落份数 / 倍率 / 次序 全部取各自 Core 单一真源，禁写字面量）。</summary>
        public static IEnumerable<object[]> SixCarrierCombos()
        {
            // ① 光束 S05：20 发 × 3（外乘），DivideThenMultiply
            yield return new object[] { "beam", VanillaBeamRules.BurstCount, VanillaBeamRules.BurstCount, VanillaBeamRules.TotalPlanMultiplier, false };
            // ② 根刺 S02：25 发 × 5（外乘），DivideThenMultiply
            yield return new object[] { "root", RootBarrageRules.BurstCount, RootBarrageRules.BurstCount, RootBarrageRules.TotalPlanMultiplier, false };
            // ③ 酸液 S06：20 发 × 1（外乘），DivideThenMultiply
            yield return new object[] { "spit", QueenSkillRules.SpitBurstCount, QueenSkillRules.SpitBurstCount, QueenSkillRules.SpitTotalPlanMultiplier, false };
            // ④ 冰刺雨 S08：20 发 × 1（外乘），DivideThenMultiply
            yield return new object[] { "spike", FrozenKingSkillRules.SpikeShotCount, FrozenKingSkillRules.SpikeShotCount, FrozenKingSkillRules.SpikeTotalPlanMultiplier, false };
            // ⑤ 毒云 S03：15 跳 × 8（函数内乘），DivideThenMultiply
            yield return new object[] { "cloud", VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TotalPlanMultiplier, false };
            // ⑥ 新星 S05：10 跳 × 5.2（先乘后除），MultiplyThenDivide —— 唯一的 true
            yield return new object[]
            {
                "nova",
                VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds),
                VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds),
                VanillaNovaRules.TotalPlanMultiplier,
                true
            };
        }

        /// <summary>边界输入（0 / 负数 / -0 / NaN / ±Inf / 次正规 / 精度溢出 / 乘后溢出锚点）。</summary>
        private static readonly float[] Boundaries =
        {
            0f, -0f, -1f, -1e-7f,
            float.NaN, float.PositiveInfinity, float.NegativeInfinity,
            float.Epsilon, 1e-45f,
            1f, 2f, 3f, 10f, 20f, 25f, 100f,
            12345.678f, 1e7f, 16777217f, 1e18f, 1e30f,
            6.6e37f, 1e38f, 3.4e38f
        };

        // ============================================================================================
        // ① 位级相等：六档 × 2000 随机 + 边界
        // ============================================================================================

        [Theory]
        [MemberData(nameof(SixCarrierCombos))]
        public void PerDose_IsBitIdenticalToLegacyChain_For2000RandomAndBoundaries(
            string carrier, int doses, int fallbackDoses, float multiplier, bool multiplyBeforeDivide)
        {
            var rng = new Random(20261203);
            int compared = 0;

            for (int i = 0; i < 2000; i++)
            {
                // 数量级横跨 1e-38 ~ 1e38（含正规模与次正规），外加少量脏值（NaN/±Inf/负/零）。
                int pick = rng.Next(100);
                float planTotal;
                if (pick < 3) planTotal = float.NaN;
                else if (pick < 6) planTotal = rng.Next(2) == 0 ? float.PositiveInfinity : float.NegativeInfinity;
                else if (pick < 12) planTotal = -rng.Next(1, 1000) * 0.37f;
                else if (pick < 16) planTotal = 0f;
                else
                {
                    double mantissa = 1.0 + rng.NextDouble() * 9.0;
                    int exp = rng.Next(-38, 38);
                    planTotal = (float)(mantissa * Math.Pow(10.0, exp));
                }

                // 份数：多数取档内值，少数取 0 / 负数（走回落）与越界值。
                int seenDoses = rng.Next(10) == 0 ? rng.Next(-2, 0) : doses;
                float expected = multiplyBeforeDivide
                    ? LegacyMultiplyThenDivide(planTotal, seenDoses, fallbackDoses, multiplier)
                    : LegacyDivideThenMultiply(planTotal, seenDoses, fallbackDoses, multiplier);
                float actual = VanillaCarrierDoseRules.PerDose(planTotal, seenDoses, fallbackDoses, multiplier, multiplyBeforeDivide);

                Assert.Equal(Bits(expected), Bits(actual));
                compared++;
            }

            foreach (float planTotal in Boundaries)
            {
                float expected = multiplyBeforeDivide
                    ? LegacyMultiplyThenDivide(planTotal, doses, fallbackDoses, multiplier)
                    : LegacyDivideThenMultiply(planTotal, doses, fallbackDoses, multiplier);
                float actual = VanillaCarrierDoseRules.PerDose(planTotal, doses, fallbackDoses, multiplier, multiplyBeforeDivide);
                Assert.True(Bits(expected) == Bits(actual),
                    carrier + " 边界位级漂移：planTotal=" + planTotal + " 期望 " + Hex(expected) + " 实际 " + Hex(actual));
                compared++;
            }

            // 自证真的跑了，不是循环空转
            Assert.True(compared >= 2000 + Boundaries.Length, "位级相等用例数不足：" + compared);
        }

        [Fact]
        public void PerDose_SixCombosHaveTheExpectedArithmeticShape()
        {
            // 档组合期望表（六载体 × 次序）：150 总量在六档下的单发/单跳（数值口径的「人眼锚点」，
            // 与位级锁互补 —— 位级锁抓 ULP，本表抓「换算公式整体被换掉」这种粗漂移）。
            Assert.Equal(22.5f, VanillaCarrierDoseRules.PerDose(150f, VanillaBeamRules.BurstCount, VanillaBeamRules.BurstCount, VanillaBeamRules.TotalPlanMultiplier, false));
            Assert.Equal(30f, VanillaCarrierDoseRules.PerDose(150f, RootBarrageRules.BurstCount, RootBarrageRules.BurstCount, RootBarrageRules.TotalPlanMultiplier, false));
            Assert.Equal(7.5f, VanillaCarrierDoseRules.PerDose(150f, QueenSkillRules.SpitBurstCount, QueenSkillRules.SpitBurstCount, QueenSkillRules.SpitTotalPlanMultiplier, false));
            Assert.Equal(7.5f, VanillaCarrierDoseRules.PerDose(150f, FrozenKingSkillRules.SpikeShotCount, FrozenKingSkillRules.SpikeShotCount, FrozenKingSkillRules.SpikeTotalPlanMultiplier, false));
            Assert.Equal(80f, VanillaCarrierDoseRules.PerDose(150f, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TotalPlanMultiplier, false));
            int novaTicks = VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds);
            Assert.Equal(78f, VanillaCarrierDoseRules.PerDose(150f, novaTicks, novaTicks, VanillaNovaRules.TotalPlanMultiplier, true));
        }

        // ============================================================================================
        // ② 两序真分歧（保序参数不是摆设）
        // ============================================================================================

        [Fact]
        public void PerDose_TwoOrders_ReallyDivergeAtUlp()
        {
            // 选一组 a/b*c 与 a*c/b 在 float 下确实不同的输入（自证「保序」这句话有实际约束力：
            // 如果把 nova 的 true 写成 false（或反之），位级锁必须能抓到 ULP 级差异）。
            float total = 5074358f;
            const int ticks = 10;
            const float mul = 5.2f;

            float divideFirst = VanillaCarrierDoseRules.PerDose(total, ticks, ticks, mul, false);
            float multiplyFirst = VanillaCarrierDoseRules.PerDose(total, ticks, ticks, mul, true);

            Assert.NotEqual(Bits(divideFirst), Bits(multiplyFirst));
            Assert.Equal(Bits(LegacyDivideThenMultiply(total, ticks, ticks, mul)), Bits(divideFirst));
            Assert.Equal(Bits(LegacyMultiplyThenDivide(total, ticks, ticks, mul)), Bits(multiplyFirst));
        }

        [Fact]
        public void PerDose_TwoOrders_DivergenceIsProven_NotAssumed()
        {
            // 同一变异方向的反证：把 nova 的次序改错后，位级对照必须判红（用 oracle 直接验，不依赖被测实现）。
            const float total = 374957.5625f;
            const int ticks = 10;
            const float mul = 5.2f;

            float correct = LegacyMultiplyThenDivide(total, ticks, ticks, mul);
            float drifted = LegacyDivideThenMultiply(total, ticks, ticks, mul);
            Assert.NotEqual(Bits(correct), Bits(drifted));

            Assert.Equal(Bits(correct), Bits(VanillaCarrierDoseRules.PerDose(total, ticks, ticks, mul, true)));
        }

        // ============================================================================================
        // ③ 闸门次序（除零 / NaN / 溢出单源）
        // ============================================================================================

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        public void PerDose_NonPositiveTotal_IsZero(float total)
        {
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(total, 20, 20, 3f, false));
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(total, 10, 10, 5.2f, true));
        }

        [Fact]
        public void PerDose_NegativeZeroTotal_IsZero()
        {
            // -0f 与 0f 在 xUnit InlineData 里相等（会被判重复），故单独立一条：`-0f <= 0f` 为真。
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(-0f, 20, 20, 3f, false));
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(-0f, 10, 10, 5.2f, true));
        }

        [Fact]
        public void PerDose_NaNAndInfinityTotals_AreZero()
        {
            foreach (float dirty in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(dirty, 20, 20, 3f, false));
                Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(dirty, 10, 10, 5.2f, true));
            }
        }

        [Fact]
        public void PerDose_NonPositiveDoses_FallsBackToTableValue()
        {
            Assert.Equal(5f, VanillaCarrierDoseRules.PerDose(100f, 0, 20, 1f, false));
            Assert.Equal(5f, VanillaCarrierDoseRules.PerDose(100f, -3, 20, 1f, false));
            Assert.Equal(10f, VanillaCarrierDoseRules.PerDose(100f, 0, 10, 1f, true));
        }

        [Fact]
        public void PerDose_ZeroDosesAndZeroFallback_IsZero_NoDivideByZero()
        {
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(100f, 0, 0, 3f, false));
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(100f, -1, 0, 3f, true));
        }

        [Fact]
        public void PerDose_MultiplyBeforeDivide_GuardsOverflowOnEffectiveTotal()
        {
            // 新星：`总量 × 倍率` 溢出成 +Inf 时必须是 0（旧 PerTickDamage(effective,…) 那道闸），
            // 不许长出 Inf 伤害。同一输入走「先除后乘」不会溢出 —— 次序差异是**语义级**的，不只是 ULP。
            const float huge = 3.4e38f;
            Assert.Equal(0f, VanillaCarrierDoseRules.PerDose(huge, 10, 10, 5.2f, true));
            Assert.True(VanillaCarrierDoseRules.PerDose(huge, 20, 20, 1f, false) > 0f);
        }

        [Fact]
        public void PerDose_DivideThenMultiply_KeepsLegacyPermissiveBehaviour()
        {
            // 五份旧实现**没有**「乘后过闸」这一步：planTotal/份数 × 倍率 溢出时旧行为就是 Inf（不可达：
            // 档内份数 ≥15、倍率 ≤8，float 最大值下也乘不出 Inf）。保序 = 保留旧行为，禁顺手加闸改变行为。
            Assert.Equal(Bits(LegacyDivideThenMultiply(3.4e38f, 1, 1, 8f)),
                Bits(VanillaCarrierDoseRules.PerDose(3.4e38f, 1, 1, 8f, false)));
        }

        // ============================================================================================
        // ④ TryBuildScaledParts：主体链（累加 / 跳过 / 等比还原 / 失败文案）
        // ============================================================================================

        /// <summary>
        /// 内核只吃「效果块 + 委托」，不认识 CSV 语义 ⇒ 用 null 占位块 + 下标驱动假委托即可完整覆盖算术面
        /// （真实 PayloadPlan 构造在插件侧胶水锁里验，不在 Core 单测里造重对象）。
        /// </summary>
        private static List<PayloadPlan> Blocks(int count)
        {
            var list = new List<PayloadPlan>(count);
            for (int i = 0; i < count; i++) list.Add(null);
            return list;
        }

        private static SkillDamageResult Part(float primary, string type)
        {
            return new SkillDamageResult(primary, type, 0f, "");
        }

        [Fact]
        public void TryBuildScaledParts_SplitsPlanTotalAndRestoresProportionally()
        {
            // 三块：40 slash + 60 pierce + 0（跳过）⇒ 总量 100；beam 档 20 发 × 3 = 15 单发。
            var payloads = Blocks(3);
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                payloads,
                (p, i) => i == 2 ? default(SkillDamageResult) : (i == 0 ? Part(40f, "slash") : Part(60f, "pierce")),
                "S_T",
                VanillaBeamRules.BurstCount,
                VanillaBeamRules.BurstCount,
                VanillaBeamRules.TotalPlanMultiplier,
                false,
                VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.True(ok);
            Assert.Null(key);
            Assert.Null(message);
            Assert.Equal(100f, planTotal, 4);
            Assert.Equal(15f, perDose, 4);
            Assert.Equal(2, scaled.Count);                       // 第 3 块（0 伤害）被跳过
            Assert.Equal(6f, scaled[0].TotalDamage, 4);          // 40 × 15/100
            Assert.Equal(9f, scaled[1].TotalDamage, 4);          // 60 × 15/100
            Assert.Equal("slash", scaled[0].PrimaryDamageType);
            Assert.Equal("pierce", scaled[1].PrimaryDamageType);
            // 类型组成守恒：两份比例仍是 4:6
            Assert.Equal(40f / 60f, scaled[0].TotalDamage / scaled[1].TotalDamage, 4);
        }

        [Fact]
        public void TryBuildScaledParts_AccumulatesInPayloadOrder_NoReordering()
        {
            // 累加次序 = 效果块次序（旧实现是顺序 +=）。用 0.1 这种二进制不精确值放大换序误差。
            var payloads = Blocks(4);
            var amounts = new[] { 0.1f, 0.2f, 0.3f, 0.7f };
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                payloads, (p, i) => Part(amounts[i], "slash"), "S_T",
                VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount,
                VanillaAoeCloudRules.TotalPlanMultiplier, false,
                VanillaCarrierDoseNaming.PerTick,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.True(ok);
            float expectedTotal = 0f;
            for (int i = 0; i < amounts.Length; i++) expectedTotal += amounts[i];
            Assert.Equal(Bits(expectedTotal), Bits(planTotal));
            Assert.Equal(Bits(LegacyDivideThenMultiply(expectedTotal, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TotalPlanMultiplier)), Bits(perDose));
            Assert.Equal(4, scaled.Count);
        }

        [Fact]
        public void TryBuildScaledParts_PassesPayloadIndexThrough_SoCompositionStaysPerBlock()
        {
            var payloads = Blocks(3);
            var seen = new List<int>();
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                payloads,
                (p, i) => { seen.Add(i); return Part(10f, "slash"); },
                "S_T", 20, 20, 1f, false, VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.True(ok);
            Assert.Equal(new[] { 0, 1, 2 }, seen);
            Assert.Equal(3, scaled.Count);
        }

        [Fact]
        public void TryBuildScaledParts_NoPayload_FailsWithLegacyMessage()
        {
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                new List<PayloadPlan>(), (p, i) => Part(1f, "slash"), "S05_A04",
                20, 20, 3f, false, VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.False(ok);
            Assert.Null(scaled);
            Assert.Equal("plan-no-payload", key);
            Assert.Equal("借用计划无可执行效果块：S05_A04", message);
        }

        [Fact]
        public void TryBuildScaledParts_NoPositiveDamage_FailsWithLegacyMessage()
        {
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                Blocks(2), (p, i) => default(SkillDamageResult), "S02_volley",
                25, 25, 5f, false, VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.False(ok);
            Assert.Equal("plan-no-damage", key);
            Assert.Equal("借用计划算不出正伤害（缺 damage 块或系数为 0）：S02_volley", message);
        }

        [Fact]
        public void TryBuildScaledParts_ZeroDose_FailsWithNamingSpecificWording()
        {
            // 每跳（毒云）
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                Blocks(1), (p, i) => Part(50f, "poison"), "S03_A02",
                0, 0, 8f, false, VanillaCarrierDoseNaming.PerTick,
                out scaled, out planTotal, out perDose, out key, out message);
            Assert.False(ok);
            Assert.Equal("per-tick-zero", key);
            Assert.Equal("每跳伤害换算为 0（总量/跳数非法）：S03_A02", message);

            // 单跳（新星）
            ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                Blocks(1), (p, i) => Part(50f, "fire"), "S05_A06",
                0, 0, 5.2f, true, VanillaCarrierDoseNaming.SingleTick,
                out scaled, out planTotal, out perDose, out key, out message);
            Assert.False(ok);
            Assert.Equal("per-tick-zero", key);
            Assert.Equal("单跳伤害换算为 0（总量/跳数非法）：S05_A06", message);

            // 单发（光束/根刺/酸液/冰刺雨）
            ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                Blocks(1), (p, i) => Part(50f, "slash"), "S06_A03",
                0, 0, 1f, false, VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);
            Assert.False(ok);
            Assert.Equal("per-shot-zero", key);
            Assert.Equal("单发伤害换算为 0（总量/发数非法）：S06_A03", message);
        }

        [Fact]
        public void TryBuildScaledParts_NullCompute_IsTreatedAsNoDamage_NotThrow()
        {
            List<SkillDamageResult> scaled;
            float planTotal, perDose;
            string key, message;
            bool ok = VanillaCarrierDoseRules.TryBuildScaledParts(
                Blocks(1), null, "S_T", 20, 20, 1f, false, VanillaCarrierDoseNaming.PerShot,
                out scaled, out planTotal, out perDose, out key, out message);

            Assert.False(ok);
            Assert.Equal("plan-no-damage", key);
        }

        // ============================================================================================
        // ⑤ 命名/文案单源
        // ============================================================================================

        [Fact]
        public void Naming_ThreeVariants_CarryTheLegacyWording()
        {
            Assert.Equal("单发", VanillaCarrierDoseNaming.PerShot.DoseWord);
            Assert.Equal("发数", VanillaCarrierDoseNaming.PerShot.CountWord);
            Assert.Equal("per-shot-zero", VanillaCarrierDoseNaming.PerShot.ZeroWarnKey);

            Assert.Equal("每跳", VanillaCarrierDoseNaming.PerTick.DoseWord);
            Assert.Equal("跳数", VanillaCarrierDoseNaming.PerTick.CountWord);
            Assert.Equal("per-tick-zero", VanillaCarrierDoseNaming.PerTick.ZeroWarnKey);

            Assert.Equal("单跳", VanillaCarrierDoseNaming.SingleTick.DoseWord);
            Assert.Equal("跳数", VanillaCarrierDoseNaming.SingleTick.CountWord);
            Assert.Equal("per-tick-zero", VanillaCarrierDoseNaming.SingleTick.ZeroWarnKey);

            // 毒云 vs 新星：同为「跳数」但单位词不同（旧实现逐字如此，禁统一）
            Assert.NotEqual(VanillaCarrierDoseNaming.PerTick.DoseWord, VanillaCarrierDoseNaming.SingleTick.DoseWord);
        }

        [Fact]
        public void Naming_NullVariant_FallsBackToPerShot_NoThrowNoEmptyMessage()
        {
            Assert.Equal("单发伤害换算为 0（总量/发数非法）：X", VanillaCarrierDoseNaming.ZeroWarning(null, "X"));
        }

        [Fact]
        public void WarningKeys_AreTheLegacyConstants()
        {
            Assert.Equal("plan-no-payload", VanillaCarrierDoseRules.NoPayloadWarnKey);
            Assert.Equal("plan-no-damage", VanillaCarrierDoseRules.NoDamageWarnKey);
            // 文案必须是全角冒号/括号（端内日志检索与人工比对都按原文；半角化属静默改文案）
            Assert.Contains("：", VanillaCarrierDoseRules.NoPayloadWarning("S"));
            Assert.Contains("（", VanillaCarrierDoseRules.NoDamageWarning("S"));
            Assert.Contains("）", VanillaCarrierDoseRules.NoDamageWarning("S"));
        }

        // ============================================================================================
        // ⑦ 委托化验真（P6/P7）：Core 公开 PerShot/PerTick 包装函数 = 内核 + 旧公式，三者位级相等
        // ============================================================================================

        [Fact]
        public void CorePerShotWrappers_StayBitIdenticalToLegacyOracle_AndToKernel()
        {
            // m17 片6：beam / root / spit / spike 四处 PerShotDamage 本体已委托内核（倍率 1f = 只做除法）。
            // 本测试同时钉三件事：包装函数 == 旧公式（回归口径不变）、包装函数 == 内核（委托真的发生）、
            // 以及份数 0/负数 走档内落回。
            var rng = new Random(20261204);
            for (int i = 0; i < 400; i++)
            {
                float total;
                int pick = rng.Next(100);
                if (pick < 4) total = rng.Next(2) == 0 ? float.NaN : float.PositiveInfinity;
                else if (pick < 10) total = -rng.Next(1, 500) * 0.13f;
                else if (pick < 14) total = 0f;
                else total = (float)((1.0 + rng.NextDouble() * 9.0) * Math.Pow(10.0, rng.Next(-20, 20)));

                int doses = rng.Next(12) == 0 ? rng.Next(-2, 1) : 20;

                Assert.Equal(Bits(LegacyDivideThenMultiply(total, doses, VanillaBeamRules.BurstCount, 1f)),
                    Bits(VanillaBeamRules.PerShotDamage(total, doses)));
                Assert.Equal(Bits(VanillaCarrierDoseRules.PerDose(total, doses, VanillaBeamRules.BurstCount, 1f, false)),
                    Bits(VanillaBeamRules.PerShotDamage(total, doses)));

                Assert.Equal(Bits(LegacyDivideThenMultiply(total, doses, RootBarrageRules.BurstCount, 1f)),
                    Bits(RootBarrageRules.PerShotDamage(total, doses)));
                Assert.Equal(Bits(VanillaCarrierDoseRules.PerDose(total, doses, RootBarrageRules.BurstCount, 1f, false)),
                    Bits(RootBarrageRules.PerShotDamage(total, doses)));

                Assert.Equal(Bits(LegacyDivideThenMultiply(total, doses, QueenSkillRules.SpitBurstCount, 1f)),
                    Bits(QueenSkillRules.SpitPerShotDamage(total, doses)));
                Assert.Equal(Bits(VanillaCarrierDoseRules.PerDose(total, doses, QueenSkillRules.SpitBurstCount, 1f, false)),
                    Bits(QueenSkillRules.SpitPerShotDamage(total, doses)));

                Assert.Equal(Bits(LegacyDivideThenMultiply(total, doses, FrozenKingSkillRules.SpikeShotCount, 1f)),
                    Bits(FrozenKingSkillRules.SpikePerShotDamage(total, doses)));
                Assert.Equal(Bits(VanillaCarrierDoseRules.PerDose(total, doses, FrozenKingSkillRules.SpikeShotCount, 1f, false)),
                    Bits(FrozenKingSkillRules.SpikePerShotDamage(total, doses)));
            }
        }

        [Fact]
        public void CorePerShotWrappers_NonPositiveDosesFallBackToTableCount()
        {
            Assert.Equal(50f, VanillaBeamRules.PerShotDamage(1000f, 0));
            Assert.Equal(40f, RootBarrageRules.PerShotDamage(1000f, -3));
            Assert.Equal(50f, QueenSkillRules.SpitPerShotDamage(1000f, 0));
            Assert.Equal(50f, FrozenKingSkillRules.SpikePerShotDamage(1000f, 0));
            // P7：两份 Aoe 的同名包装（毒云落回 TickCount，新星落回 TickCountFor 派生）
            Assert.Equal(200f, VanillaAoeCloudRules.PerTickDamage(375f, 0));   // 375/15*8
            int derived = VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds);
            Assert.Equal(100f, VanillaNovaRules.PerTickDamage(1000f, derived));
        }

        [Fact]
        public void CorePerTickWrappers_StayBitIdenticalToLegacyOracle_AndToKernel()
        {
            // m17 片7：cloud / nova 两处 PerTickDamage 已委托内核。毒云是「先除后乘 + 倍率 8」，
            // 新星是「先乘后除 + 倍率 1f（调用方先乘）」，两条路径都必须逐位对得上旧公式。
            var rng = new Random(20261205);
            int cloudTicks = VanillaAoeCloudRules.TickCount;
            int novaTicks = VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds);
            for (int i = 0; i < 400; i++)
            {
                float total;
                int pick = rng.Next(100);
                if (pick < 4) total = rng.Next(2) == 0 ? float.NaN : float.NegativeInfinity;
                else if (pick < 10) total = -rng.Next(1, 900) * 0.7f;
                else if (pick < 14) total = 0f;
                else total = (float)((1.0 + rng.NextDouble() * 9.0) * Math.Pow(10.0, rng.Next(-25, 25)));

                int ticks = rng.Next(9) == 0 ? rng.Next(-2, 0) : cloudTicks;

                Assert.Equal(Bits(LegacyDivideThenMultiply(total, ticks, cloudTicks, VanillaAoeCloudRules.TotalPlanMultiplier)),
                    Bits(VanillaAoeCloudRules.PerTickDamage(total, ticks)));
                Assert.Equal(
                    Bits(VanillaCarrierDoseRules.PerDose(total, ticks, cloudTicks, VanillaAoeCloudRules.TotalPlanMultiplier, false)),
                    Bits(VanillaAoeCloudRules.PerTickDamage(total, ticks)));

                int novaSeen = rng.Next(9) == 0 ? rng.Next(-2, 0) : novaTicks;
                Assert.Equal(Bits(LegacyDivideThenMultiply(total, novaSeen, novaTicks, 1f)),
                    Bits(VanillaNovaRules.PerTickDamage(total, novaSeen)));
                Assert.Equal(Bits(VanillaCarrierDoseRules.PerDose(total, novaSeen, novaTicks, 1f, true)),
                    Bits(VanillaNovaRules.PerTickDamage(total, novaSeen)));
            }
        }

        [Fact]
        public void CorePerShotWrappers_IllegalTotalsAreZero()
        {
            foreach (float dirty in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f })
            {
                Assert.Equal(0f, VanillaBeamRules.PerShotDamage(dirty, 20));
                Assert.Equal(0f, RootBarrageRules.PerShotDamage(dirty, 25));
                Assert.Equal(0f, QueenSkillRules.SpitPerShotDamage(dirty, 20));
                Assert.Equal(0f, FrozenKingSkillRules.SpikePerShotDamage(dirty, 20));
                Assert.Equal(0f, VanillaAoeCloudRules.PerTickDamage(dirty, VanillaAoeCloudRules.TickCount));
                Assert.Equal(0f, VanillaNovaRules.PerTickDamage(dirty, 10));
            }
        }

        // ============================================================================================
        // ⑥ 顺序锁（六载体 × 档组合）：谁走 DivideThenMultiply、谁走 MultiplyThenDivide，逐宿主钉死
        // ============================================================================================

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>
        /// 读宿主源码（**注释不进断言靶面**）：走全仓单源 <see cref="SourceLockKit.StripComments"/>，
        /// 不再本地自建「裸读 + 换行归一」—— 否则注释里写一句 `false, VanillaCarrierDoseNaming.PerShot`
        /// 就能让顺序锁假绿（这正是 V6 指出的问题）。换行先归一成 LF（StripComments 按 `\n` 收注释）。
        /// </summary>
        private static string HostCode(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            return SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        /// <summary>胶水源码（去注释），供合成字段锁取证。</summary>
        private static string GlueCode()
        {
            return HostCode("DdVanillaCarrierDamage.cs");
        }

        /// <summary>
        /// 顺序锁谓词：宿主传给内核的「倍率 + 次序 + 命名」三元组必须与档组合期望表逐字一致。
        /// 为什么这条锁不能省：`false` / `true` 只差一个字符但位级不同（`(a/b)*c` vs `(a*c)/b`），
        /// 写反了单测全绿（数值近似相等）、端内只是伤害少一个 ULP —— 不合法但极难目测的漂移。
        /// </summary>
        private static bool OrderingDeclaredInvariant(string hostCode, string expectedTriple)
        {
            if (string.IsNullOrEmpty(hostCode) || string.IsNullOrEmpty(expectedTriple)) return false;
            return hostCode.Contains("DdVanillaCarrierDamage.TryBuildDose(")
                && hostCode.Contains(expectedTriple);
        }

        [Fact]
        public void SixCarriers_DeclareTheExpectedOrderingAndNaming()
        {
            // ① 光束 S05：20 发 × 3（旧：PerShotDamage 外乘 3）⇒ DivideThenMultiply + 「单发」
            Assert.True(OrderingDeclaredInvariant(HostCode("VanillaBeamRuntime.cs"),
                "VanillaBeamRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot"));
            // ② 根刺 S02：25 发 × 5（旧：外乘 5）⇒ DivideThenMultiply + 「单发」
            Assert.True(OrderingDeclaredInvariant(HostCode("RootBarrageRuntime.cs"),
                "RootBarrageRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot"));
            // ③ 酸液 S06：20 发 × 1（旧：外乘 SpitTotalPlanMultiplier）⇒ DivideThenMultiply + 「单发」
            Assert.True(OrderingDeclaredInvariant(HostCode("QueenSpitRuntime.cs"),
                "QueenSkillRules.SpitTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot"));
            // ④ 冰刺雨 S08：20 发 × 1（旧：外乘 SpikeTotalPlanMultiplier）⇒ DivideThenMultiply + 「单发」
            Assert.True(OrderingDeclaredInvariant(HostCode("FrozenKingSpikeRuntime.cs"),
                "FrozenKingSkillRules.SpikeTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot"));
            // ⑤ 毒云 S03：15 跳 × 8（旧：PerTickDamage 函数内乘）⇒ DivideThenMultiply + 「每跳」
            Assert.True(OrderingDeclaredInvariant(HostCode("VanillaAoeCloudRuntime.cs"),
                "VanillaAoeCloudRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerTick"));
            // ⑥ 新星 S05：10 跳 × 5.2（旧：effective = 总量 × 倍率 后除）⇒ **MultiplyThenDivide** + 「单跳」
            Assert.True(OrderingDeclaredInvariant(HostCode("VanillaNovaRuntime.cs"),
                "totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick"));
        }

        [Fact]
        public void SixCarriers_OrderingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把新星那一处 true 写成 false（= 与其余五份同形，但位级不同）⇒ 次序锁必须判红
            string nova = HostCode("VanillaNovaRuntime.cs");
            string mutated = nova.Replace(
                "totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick",
                "totalPlanMultiplier, false, VanillaCarrierDoseNaming.SingleTick");

            Assert.DoesNotContain("totalPlanMultiplier, true,", mutated);   // 自证变异真的发生
            Assert.False(OrderingDeclaredInvariant(mutated,
                "totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick"),
                "次序写反必须被次序锁判红");
        }

        [Fact]
        public void SixCarriers_NamingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把毒云的「每跳」改成「单跳」（文案静默改词，端内日志就对不上了）
            string cloud = HostCode("VanillaAoeCloudRuntime.cs");
            string mutated = cloud.Replace(
                "VanillaAoeCloudRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerTick",
                "VanillaAoeCloudRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.SingleTick");

            Assert.DoesNotContain("VanillaCarrierDoseNaming.PerTick", mutated);   // 自证变异真的发生
            Assert.False(OrderingDeclaredInvariant(mutated,
                "VanillaAoeCloudRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerTick"),
                "命名写错必须被次序锁判红");
        }

        [Fact]
        public void SixCarriers_FallbackDoses_ComeFromTableNotLiterals()
        {
            // 回落份数必须取档内单一真源（传 0 不退化成除零），逐宿主钉住「形参 → 档内常量」这一对
            Assert.Contains("burstCount, VanillaBeamRules.BurstCount,", HostCode("VanillaBeamRuntime.cs"));
            Assert.Contains("burstCount, RootBarrageRules.BurstCount,", HostCode("RootBarrageRuntime.cs"));
            Assert.Contains("burstCount, QueenSkillRules.SpitBurstCount,", HostCode("QueenSpitRuntime.cs"));
            Assert.Contains("shotCount, FrozenKingSkillRules.SpikeShotCount,", HostCode("FrozenKingSpikeRuntime.cs"));
            Assert.Contains("VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount,",
                HostCode("VanillaAoeCloudRuntime.cs"));
            // 新星没有「档内常量跳数」：回落必须走派生单源 TickCountFor(ttl, interval)
            Assert.Contains("VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds)",
                HostCode("VanillaNovaRuntime.cs"));
        }

        // ============================================================================================
        // ⑧ 胶水「合成 LearnedSkill / 类型口径」字段锁（V10 / Spec G1）
        //
        // 为什么这几行必须逐字锁：它们不是“搭头”，而是**六个载体的年份乘区入口**。
        // `SkillSystem.EffectiveRingYear` 按 `skill.Type / Order / Slot` 回退取环年份，
        // `SkillSystem.SkillYearMultiplier` 再拿它乘进 `ComputeSkillDamage` 的 YearMultiplier ——
        // 也就是说 Type/Order/Slot 任一字段写错，六份载体的**全部伤害**会静默乘上错误年份，
        // 而单发换算/位级相等/次序锁**全部仍然绿**（它们只盖算术，盖不到合成）。
        // secondaryRatio 同理：写死 0 会让复合伤害块的副类型整块消失（类型组成静默变少，总量不变）。
        // ============================================================================================

        /// <summary>
        /// 胶水合成形状谓词：六字段 + 两行 ToWire + secondaryRatio 三元式逐字存在，
        /// 且 Slot/Order 必须**同时**取自同一三元式（计数 == 2，少一处即判红）。
        /// </summary>
        private static bool SynthesizedSkillShapeInvariant(string glueCode)
        {
            if (string.IsNullOrEmpty(glueCode)) return false;
            return glueCode.Contains("WuhunId = plan.WuhunId,")
                && glueCode.Contains("SkillId = plan.SkillId,")
                && glueCode.Contains("Name = plan.NameBase,")
                && glueCode.Contains("Type = \"active\",")
                && CountOf(glueCode, "plan.Slot > 0 ? plan.Slot : 1") == 2   // Slot + Order 两处同源
                && glueCode.Contains("Order = plan.Slot > 0 ? plan.Slot : 1")
                && glueCode.Contains("p.HasDamageType ? SkillDamageTypeVocabulary.ToWire(p.DamageType) : SkillDamageCalculator.UnspecifiedType")
                // R3a2：`secondary_type` / `secondary_ratio` 键机制已删 ⇒ 载体胶水不再有副类型两行
                && !glueCode.Contains("HasSecondaryDamageType");
        }

        /// <summary>字符串计数（本文件不引其他锁定文件的私有助手，单源一份）。</summary>
        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        [Fact]
        public void Glue_SynthesizedSkillAndTypeShape_IsLocked()
        {
            Assert.True(SynthesizedSkillShapeInvariant(GlueCode()));
            // 自证不是空对空：胶水必须真的是被锁的那份实现（含属性链与写伤害口）
            Assert.Contains("DdVanillaCarrierDamage", HostCode("DdVanillaCarrierDamage.cs"));
            Assert.Contains("CombatDamageApplier.WriteDamage(scratch, parts[i])", GlueCode());
        }

        [Fact]
        public void Glue_SkillTypeDrift_Mutation_IsCaughtByLock()
        {
            // 变异：Type 从 "active" 改成别的（EffectiveRingYear 按 Type 回退 ⇒ 六载体年份乘区静默改）
            string mutated = GlueCode().Replace("Type = \"active\",", "Type = \"boss\",");

            Assert.DoesNotContain("Type = \"active\",", mutated);   // 自证变异真的发生
            Assert.False(SynthesizedSkillShapeInvariant(mutated), "技能类型漂移必须被合成字段锁判红");
        }

        [Fact]
        public void Glue_SlotOrderDrift_Mutation_IsCaughtByLock()
        {
            // 变异：Order 不再跟随 Slot（两个字段各算一份 = 环年份回退口径错位）
            string mutated = GlueCode().Replace("Order = plan.Slot > 0 ? plan.Slot : 1", "Order = 1");

            Assert.Contains("Order = 1", mutated);                        // 自证变异真的发生
            Assert.False(SynthesizedSkillShapeInvariant(mutated), "Order 漂移必须被合成字段锁判红");
        }

    }
}
