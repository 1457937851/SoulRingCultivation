using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 越级强吸（灵魂震荡）2026-12-30 重构：每轮 = H(槽位) × f(R)，R = 魂环年份 ÷ 正常槽位上限 B（不含体质）；
    // 不再乘玩家最大生命、无固定真伤项（真源 .scratch/mp-shock-dynamic-cap/spec.md v2 §2 / §5）。
    public sealed class SoulShockRulesTests
    {
        // ---------- §5.1 DamageRatio 分段 ----------

        [Theory]
        [InlineData(0.5f, 0f)]
        [InlineData(1.0f, 0f)]
        [InlineData(1.25f, 0.13f)]
        [InlineData(1.55f, 0.21f)]
        [InlineData(1.85f, 0.31f)]
        [InlineData(2.0f, 0.3654f)]
        [InlineData(2.5f, 0.55f)]
        [InlineData(3.0f, 0.7346f)]
        [InlineData(10.0f, 3.3192f)]
        public void DamageRatio_IsPiecewiseLinear_AcrossAnchors(float r, float expected)
        {
            Assert.Equal(expected, SoulShockRules.DamageRatio(r), 4);
        }

        [Theory]
        [InlineData(1.0001f, 0f)]
        [InlineData(1.2501f, 0.13f)]
        [InlineData(1.5501f, 0.21f)]
        [InlineData(1.8501f, 0.31f)]
        public void DamageRatio_JustAboveAnchor_KeepsRising(float r, float floor)
        {
            // 只判方向（浮点临界不比逐位）：刚过折点必须严格大于该折点锚值
            Assert.True(SoulShockRules.DamageRatio(r) > floor);
        }

        // ---------- §5.2 连续 + 单调 ----------

        [Fact]
        public void DamageRatio_IsContinuousAtAnchors_AndStrictlyIncreasing()
        {
            Assert.Equal(SoulShockRules.DamageRatio(1.25f - 1e-6f), SoulShockRules.DamageRatio(1.25f + 1e-6f), 5);
            Assert.Equal(SoulShockRules.DamageRatio(1.55f - 1e-6f), SoulShockRules.DamageRatio(1.55f + 1e-6f), 5);
            Assert.Equal(SoulShockRules.DamageRatio(1.85f - 1e-6f), SoulShockRules.DamageRatio(1.85f + 1e-6f), 5);
            Assert.True(SoulShockRules.DamageRatio(3.2999f) < SoulShockRules.DamageRatio(3.3000f));
            // 2.5 不是折点（段 4 与 R > 2.5 斜率相同）：两侧增量同量级
            float up = SoulShockRules.DamageRatio(2.5f + 1e-3f) - SoulShockRules.DamageRatio(2.5f);
            float down = SoulShockRules.DamageRatio(2.5f) - SoulShockRules.DamageRatio(2.5f - 1e-3f);
            Assert.Equal(up, down, 5);
        }

        // ---------- §5.3 防御 ----------

        [Fact]
        public void DamageRatio_ReturnsZero_ForNonFiniteOrNotAboveOne()
        {
            Assert.Equal(0f, SoulShockRules.DamageRatio(float.NaN));
            Assert.Equal(0f, SoulShockRules.DamageRatio(float.PositiveInfinity));
            Assert.Equal(0f, SoulShockRules.DamageRatio(float.NegativeInfinity));
            Assert.Equal(0f, SoulShockRules.DamageRatio(1f));
            Assert.Equal(0f, SoulShockRules.DamageRatio(0.5f));
            // (int, float) 重载：B ≤ 0 / NaN / y ≤ 0 ⇒ 0
            Assert.Equal(0f, SoulShockRules.DamageRatio(2000, 0f));
            Assert.Equal(0f, SoulShockRules.DamageRatio(2000, -5f));
            Assert.Equal(0f, SoulShockRules.DamageRatio(2000, float.NaN));
            Assert.Equal(0f, SoulShockRules.DamageRatio(0, 1000f));
            Assert.Equal(0f, SoulShockRules.DamageRatio(-10, 1000f));
        }

        [Theory]
        [InlineData(1000f, 0f, false)]     // R = 1.00：刚好等于上限，不震荡
        [InlineData(1010f, 1000f, true)]   // R = 1.01
        [InlineData(1250f, 1000f, true)]
        [InlineData(0f, 1000f, false)]
        [InlineData(-500f, 1000f, false)]
        public void RequiresShock_UnchangedByRefactor(float ringYear, float slotCap, bool expected)
        {
            Assert.Equal(expected, SoulShockRules.RequiresShock((int)ringYear, slotCap));
        }

        // ---------- §5.4 H 表硬锁 ----------

        [Fact]
        public void ShockHpBase_IsHardcodedNineSlotTable_AndClampsSlot()
        {
            Assert.Equal(9, SoulProgression.ShockHpBase.Length);
            float[] expected = { 180f, 270f, 350f, 400f, 460f, 540f, 600f, 760f, 1000f };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], SoulProgression.ShockHpBase[i], 4);
                Assert.Equal(expected[i], SoulProgression.ShockHpBaseForSlot(i + 1), 4);
            }
            Assert.Equal(180f, SoulProgression.ShockHpBaseForSlot(0), 4);
            Assert.Equal(1000f, SoulProgression.ShockHpBaseForSlot(10), 4);
        }

        // ---------- §5.5 PerRoundDamage(y, B, slot) ----------

        [Theory]
        [InlineData(1010, 1000f, 1, 0.936f)]       // 180 × 0.52×0.01
        [InlineData(1250, 1000f, 1, 23.4f)]        // 180 × 0.13
        [InlineData(1250, 1000f, 9, 130f)]         // 1000 × 0.13
        [InlineData(1500, 1000f, 3, 68.8333f)]     // 350 × 0.1966667
        [InlineData(1850, 1000f, 5, 142.6f)]       // 460 × 0.31
        [InlineData(2000, 1000f, 9, 365.3846f)]    // 1000 × 0.3653846
        [InlineData(3000, 1000f, 9, 734.6154f)]    // 1000 × 0.7346154
        public void PerRoundDamage_MatchesSpecSamples(int year, float baseCap, int slot, float expected)
        {
            Assert.Equal(expected, SoulShockRules.PerRoundDamage(year, baseCap, slot), 4);
        }

        [Fact]
        public void PerRoundDamage_Defensive_AndClampsSlot()
        {
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(2000, 0f, 1), 4);
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(2000, float.NaN, 1), 4);
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(0, 1000f, 1), 4);
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(-5, 1000f, 1), 4);
            // 槽位钳制同 ShockHpBaseForSlot：0 → 1、10 → 9
            Assert.Equal(SoulShockRules.PerRoundDamage(1250, 1000f, 1), SoulShockRules.PerRoundDamage(1250, 1000f, 0), 4);
            Assert.Equal(SoulShockRules.PerRoundDamage(1250, 1000f, 9), SoulShockRules.PerRoundDamage(1250, 1000f, 10), 4);
            // 未越级（R ≤ 1）不震荡
            Assert.Equal(0f, SoulShockRules.PerRoundDamage(1000, 1000f, 9), 4);
        }

        [Fact]
        public void PerRoundDamage_SourceLock_DoesNotReadMaxHealth()
        {
            // 新公式的决定性不变量：PerRoundDamage 方法体内不得出现 maxHealth / maxHp / GetMaxHealth
            string src = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulShockRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "public static float PerRoundDamage(int ringYear, float baseSlotCap, int ringSlot)");
            Assert.DoesNotContain("maxHealth", body);
            Assert.DoesNotContain("maxHp", body);
            Assert.DoesNotContain("GetMaxHealth", body);
            // 也不能来自旧 API：DamagePct / FixedDamagePerRound 已删除
            Assert.DoesNotContain("DamagePct", body);
            Assert.DoesNotContain("FixedDamagePerRound", body);
        }

        // ---------- §5.6 TotalDamage ----------

        [Theory]
        [InlineData(1250, 1000f, 1)]
        [InlineData(2000, 1000f, 9)]
        [InlineData(3000, 1000f, 5)]
        public void TotalDamage_IsPerRoundTimesRoundCount(int year, float baseCap, int slot)
        {
            Assert.Equal(4, SoulShockRules.RoundCount);
            Assert.Equal(SoulShockRules.PerRoundDamage(year, baseCap, slot) * SoulShockRules.RoundCount,
                SoulShockRules.TotalDamage(year, baseCap, slot), 4);
        }

        // ---------- §5.7 MaxSurvivableRatio ----------

        [Fact]
        public void MaxSurvivableRatio_Defensive_ReturnsOne()
        {
            Assert.Equal(1.0f, SoulShockRules.MaxSurvivableRatio(0f, 1), 4);
            Assert.Equal(1.0f, SoulShockRules.MaxSurvivableRatio(-100f, 1), 4);
            Assert.Equal(1.0f, SoulShockRules.MaxSurvivableRatio(float.NaN, 1), 4);
            Assert.Equal(1.0f, SoulShockRules.MaxSurvivableRatio(float.NegativeInfinity, 1), 4);
        }

        [Theory]
        [InlineData(0.13f, 1.25f)]
        [InlineData(0.21f, 1.55f)]
        [InlineData(0.31f, 1.85f)]
        [InlineData(0.55f, 2.50f)]
        public void MaxSurvivableRatio_HitsAnchorRatiosAtBoundaries(float anchorF, float expectedR)
        {
            for (int slot = 1; slot <= 9; slot++)
            {
                float pool = SoulShockRules.RoundCount * SoulProgression.ShockHpBaseForSlot(slot) * anchorF;
                Assert.Equal(expectedR, SoulShockRules.MaxSurvivableRatio(pool, slot), 4);
            }
        }

        [Fact]
        public void MaxSurvivableRatio_InsideSegment1_IsLinear()
        {
            // t = 0.065（< F1）⇒ R = 1.0 + 0.065 / 0.52 = 1.125
            float pool = SoulShockRules.RoundCount * SoulProgression.ShockHpBaseForSlot(5) * 0.065f;
            Assert.Equal(1.125f, SoulShockRules.MaxSurvivableRatio(pool, 5), 4);
        }

        [Theory]
        [InlineData(1.05f)]
        [InlineData(1.25f)]
        [InlineData(1.4f)]
        [InlineData(1.55f)]
        [InlineData(1.7f)]
        [InlineData(1.85f)]
        [InlineData(2.2f)]
        [InlineData(2.5f)]
        [InlineData(3.5f)]
        public void MaxSurvivableRatio_RoundTripsWithDamageRatio(float r0)
        {
            for (int slot = 1; slot <= 9; slot += 4)
            {
                float pool = SoulShockRules.RoundCount * SoulProgression.ShockHpBaseForSlot(slot) * SoulShockRules.DamageRatio(r0);
                float back = SoulShockRules.MaxSurvivableRatio(pool, slot);
                Assert.True(MathfAbs(back - r0) < 1e-4f, "r0=" + r0 + " slot=" + slot + " back=" + back);
            }
        }

        [Fact]
        public void MaxSurvivableRatio_IsMonotonicInPool()
        {
            float prev = 0f;
            for (int i = 0; i <= 50; i++)
            {
                float pool = i * 100f;
                float r = SoulShockRules.MaxSurvivableRatio(pool, 7);
                Assert.True(r >= prev);
                prev = r;
            }
        }

        [Fact]
        public void MaxSurvivableRatio_BigBaseCap_Slot9_DoublePrecision()
        {
            // slot 9, H=1000, B=1500000, pool=2200（= 4·1000·0.55）⇒ R_max == 2.5；
            // 再进 SurvivableYear 时等号命中严格验算（等号即 0 血 = 死）⇒ 3749999（不是 3750000）。
            Assert.Equal(2.5f, SoulShockRules.MaxSurvivableRatio(2200f, 9), 4);
            Assert.Equal(3749999, SoulShockRules.SurvivableYear(2200f, 9, 1500000f));
            // pool=2200.1 ⇒ R_max ≈ 2.5000677、×1.5e6 = 3750101.55 → floor 3750101、验算 2200.099 < 2200.1 通过
            Assert.Equal(3750101, SoulShockRules.SurvivableYear(2200.1f, 9, 1500000f));
        }

        // ---------- §5.8 SurvivableYear ----------

        [Fact]
        public void SurvivableYear_Defensive_AndPoolNotPositiveReturnsBaseCap()
        {
            Assert.Equal(0, SoulShockRules.SurvivableYear(1000f, 1, 0f));
            Assert.Equal(0, SoulShockRules.SurvivableYear(1000f, 1, -423f));
            Assert.Equal(0, SoulShockRules.SurvivableYear(1000f, 1, float.NaN));
            // 严格验算豁免（M4）：pool ≤ 0 ⇒ floor(1.0 × B) = B，**不得**减 1
            Assert.Equal(423, SoulShockRules.SurvivableYear(0f, 1, 423f));
            Assert.Equal(1760, SoulShockRules.SurvivableYear(-5f, 3, 1760f));
            Assert.Equal(1500000, SoulShockRules.SurvivableYear(float.NaN, 9, 1500000f));
        }

        [Fact]
        public void SurvivableYear_SpecSample_542()
        {
            // B=423, slot 1, pool=100 ⇒ t=100/720 → R_max=1.2833333 → floor(542.85)=542
            // 验算 720 × f(542/423) = 99.61 < 100 ⇒ 保持 542（不得减）
            Assert.Equal(542, SoulShockRules.SurvivableYear(100f, 1, 423f));
        }

        [Fact]
        public void SurvivableYear_StrictBoundary_AtExactAnchor_StepsDownOneYear()
        {
            // slot 1, B=1000, pool=93.6（= 4·180·0.13）⇒ R_max = 1.25 → floor 1250 → 等号命中严格验算 ⇒ 1249（= 1250−1）
            Assert.Equal(1249, SoulShockRules.SurvivableYear(93.6f, 1, 1000f));
        }

        // ---------- §5.9 DynamicAbsorbCap ----------

        [Fact]
        public void DynamicAbsorbCap_IsMaxOfEffectiveCapAndSurvivableYear()
        {
            // pool ≤ 0 ⇒ 退回 effCap（SurvivableYear = B ≤ effCap）
            Assert.Equal(423f, SoulShockRules.DynamicAbsorbCap(423f, 0f, 1, 423f), 4);
            // 无加成、pool 足够大 ⇒ 超过 B（100 血 ⇒ 542 年）
            Assert.Equal(542f, SoulShockRules.DynamicAbsorbCap(423f, 100f, 1, 423f), 4);
            // 体质加成把 E 抬到 5000 ⇒ 永不为「小于 effCap」
            Assert.Equal(5000f, SoulShockRules.DynamicAbsorbCap(5000f, 100f, 1, 423f), 4);
            for (int i = 0; i < 20; i++)
            {
                float pool = i * 50f;
                Assert.True(SoulShockRules.DynamicAbsorbCap(634f, pool, 3, 423f) >= 634f);
            }
        }

        [Fact]
        public void DynamicAbsorbCap_ClampsBackToEffectiveCap_WhenSurvivableYearStepsBelow()
        {
            // 两层分开锁：SurvivableYear 减 1 年落到 < E 时，DynamicAbsorbCap 的 max 会兜回 E
            // slot1 / B=1000 / pool=93.6 ⇒ SurvivableYear = 1249；E = 1300 ⇒ 动态上限 = 1300
            Assert.Equal(1249, SoulShockRules.SurvivableYear(93.6f, 1, 1000f));
            Assert.Equal(1300f, SoulShockRules.DynamicAbsorbCap(1300f, 93.6f, 1, 1000f), 4);
        }

        [Fact]
        public void DynamicAbsorbCap_NegativePhysiqueBonusDegenerate_ReturnsBaseCap_LockedAsIs()
        {
            // S4：负体质属非法 cfg（房主手改）——行为未定义，锁现状不再修：
            //   E = B×0.8、pool ≤ 0 ⇒ SurvivableYear = B ⇒ max(E, B) = B
            Assert.Equal(423f, SoulShockRules.DynamicAbsorbCap(423f * 0.8f, 0f, 1, 423f), 4);
        }

        // ---------- §5.10 SoulShockSession ----------

        [Fact]
        public void Session_RecordsBaseAndEffectiveCap_AndDamageIsIndependentOfMaxHealth()
        {
            var session = new SoulShockSession(1100, 1000f, 1300f, 1, "stout,sharp", SoulShockSource.Inventory, 0f);

            Assert.Equal(1100, session.RingYear);
            Assert.Equal(1000f, session.BaseSlotCap, 4);
            Assert.Equal(1300f, session.SlotCap, 4);
            Assert.Equal(1, session.TargetSlot);
            Assert.Equal("stout,sharp", session.AffixCsv);
            Assert.Equal(SoulShockSource.Inventory, session.SourceType);
            Assert.Equal(SoulShockRules.RoundCount, session.TotalRounds);
            Assert.Equal(4, session.TotalRounds);
            Assert.Equal(0, session.CurrentRound);
            Assert.Equal(1.0f, session.NextTickAt, 4);
            Assert.False(session.IsComplete);
            Assert.Equal(4, session.RemainingRounds);
            // 每轮 = H(1)=180 × f(1.1)=0.52×0.1=0.052 ⇒ 9.36（与玩家血量无关：会话里根本没有血量输入）
            Assert.Equal(9.36f, session.PerRoundDamage(), 4);

            Assert.Equal(0, session.Advance(0.99f));
            Assert.Equal(1, session.Advance(1.0f));
            Assert.Equal(1, session.CurrentRound);
            Assert.Equal(2.0f, session.NextTickAt, 4);
            Assert.Equal(0, session.Advance(1.9f));
            Assert.Equal(1, session.Advance(2.0f));
            Assert.Equal(1, session.Advance(3.0f));
            Assert.Equal(3, session.CurrentRound);
            Assert.Equal(1, session.Advance(4.0f));
            Assert.Equal(4, session.CurrentRound);
            Assert.True(session.IsComplete);
            Assert.Equal(0, session.RemainingRounds);
            Assert.Equal(0, session.Advance(100f));
            Assert.Equal(4, session.CurrentRound);
        }

        [Fact]
        public void Session_AdvancesAllFourRounds_OnSingleLateTick()
        {
            var session = new SoulShockSession(2000, 423f, 423f, 2, "", SoulShockSource.GroundDrop, 100f);
            Assert.Equal(101.0f, session.NextTickAt, 4);
            Assert.Equal(4, session.Advance(200f));
            Assert.Equal(4, session.CurrentRound);
            Assert.True(session.IsComplete);
            Assert.Equal(SoulShockSource.GroundDrop, session.SourceType);
        }

        // ---------- §5.11 宿主源码锁（单源：B 进会话 / TickShock 不带 maxHp） ----------

        [Fact]
        public void SourceLock_SoulRing_PassesBaseCapAndEffectiveCapIntoSession()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SoulRing.cs"));
            string startBody = SourceLockKit.ExtractMethodBody(src, "private static bool StartShock(");
            Assert.Contains("DouluoPlugin.CapForSlot(", startBody);          // B（R 的分母）
            Assert.Contains("new SoulShockSession(", startBody);
            Assert.Contains("slotCap", startBody);                            // E（形参）仍进会话
            Assert.Contains("s_shock = session;", startBody);
            Assert.DoesNotContain("GetMaxHealth", startBody);                 // 开震荡不再读玩家血量

            string tickBody = SourceLockKit.ExtractMethodBody(src, "public static void TickShock(");
            Assert.Contains("PerRoundDamage()", tickBody);
            Assert.DoesNotContain("PerRoundDamage(maxHp", tickBody);
            Assert.DoesNotContain("PerRoundDamage(p.GetMaxHealth", tickBody);

            // SoulRing.cs 内不得出现「GetMaxHealth() 与 PerRoundDamage( 同一行」
            string[] lines = src.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("GetMaxHealth()") && lines[i].Contains("PerRoundDamage("))
                {
                    Assert.Fail("SoulRing.cs 第 " + (i + 1) + " 行同时出现 GetMaxHealth() 与 PerRoundDamage(：" + lines[i]);
                }
            }
            // 直接 SetHealth 真伤行与死亡中止文案保留（DeathHitGuardLockTests 同锁，此处做邻接提醒）
            Assert.Contains("p.SetHealth(", tickBody);
            Assert.Contains("震荡中阵亡，魂环未被吸收", src);
        }

        [Fact]
        public void SourceLock_RatioDenominatorIsBaseCap_AndShockJudgeUsesEffectiveCap()
        {
            // 两条语义红线（spec §7.5）：R 分母 = B（会话 BaseSlotCap）；「是否震荡」判据 = E（RequiresShock(year, cap)）
            string ring = SourceLockKit.StripComments(ReadSource("src", "SoulRing.cs"));
            Assert.Contains("SoulShockRules.RequiresShock(year, cap)", ring);
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulShockRules.cs"));
            string sesBody = SourceLockKit.ExtractMethodBody(rules, "public float PerRoundDamage()");
            Assert.Contains("RingYear, BaseSlotCap, TargetSlot", sesBody);
            Assert.DoesNotContain("SlotCap, TargetSlot", sesBody.Replace("BaseSlotCap, TargetSlot", ""));
        }

        // ---- helpers ----

        private static float MathfAbs(float v) { return v < 0f ? -v : v; }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path, System.Text.Encoding.UTF8).Replace("\r\n", "\n");
        }
    }
}
