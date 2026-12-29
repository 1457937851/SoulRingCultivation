using DouluoDalu;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 批（D-43）· `next_attack_pct` 次数型**双算**修复的回归锁族。
    ///
    /// <para><b>缺陷</b>：`CombatPipeline.EvaluatePlayerAttackMultiplier` 曾「先 <c>ConsumeCharge</c> 取值、
    /// 后 <c>GetStat</c> 汇总」，而扣掉 1 层之后剩余层仍留在账本里 ⇒ 同一条目被算两遍：
    /// <c>Charges=3 / Value=60</c> 实测 220 → 220 → 160 → 100（正解 160 × 3 → 100）。
    /// <c>damage_pct</c> 因顺序相反（先读汇总、后扣次且丢弃返回值）从不双算。</para>
    ///
    /// <para><b>修法（甲案）</b>：把 <c>GetStat(NextAttackPct)</c> 上移到 <c>ConsumeCharge</c> 之前，
    /// `totalPct` 不再包含核销返回值 ⇒ 与 `damage_pct` 完全同序（M5·P0-7「先取值、后扣次 ⇒ 本发仍吃加成」）。
    /// 核销返回值降级为**纯诊断**（唯一生产调用点声明后不使用它）。</para>
    ///
    /// <para><b>锁族构成（29 例）</b>：行为 A/B/C/D/E/F（22 例逐发 Theory）+ G/H/I/J（4 Fact）+ 源锁 K/L/M（3 Fact）。
    /// 断言值 = 规格 §4.1/§4.2 拍板值，**禁改期望凑绿**。</para>
    ///
    /// <para><b>为什么不用 <c>[Collection("StaticRuntimeState")]</c></b>：本族只碰 <see cref="StatusLedger"/>
    /// 实例与 <see cref="CombatPipeline"/> 纯函数（`SkillChargeRules.TryConsumeFor` 无进程级静态账本），
    /// 不读不写任何静态状态 ⇒ 与并行无关</para>
    /// </summary>
    public sealed class NextAttackChargeDoubleCountTests
    {
        // 基础伤害按 100 计 ⇒ 乘区 m 对应伤害 m × 100。
        private const float Base = 100f;

        // ---------------- 构造助手 ----------------

        private static void AddEntry(
            StatusLedger ledger, string sourceKey, StatusStat stat, float value,
            float duration, int charges = 0, int maxStacks = 1)
        {
            ledger.Apply(new StatusRequest
            {
                SourceKey = sourceKey,
                DisplayName = "回归锁",
                SourceLabel = "D-43",
                Stat = stat,
                Value = value,
                MaxStacks = maxStacks,
                Duration = duration,
                Charges = charges
            }, 1f);
        }

        /// <summary>连打 <paramref name="hits"/> 发，返回**第 hits 发**的乘区（now 逐发递增，避免 Tick 干扰）。</summary>
        private static float MultiplierAtHit(StatusLedger ledger, int hits, float baseBonusPct = 0f)
        {
            float mul = 1f;
            for (int hit = 1; hit <= hits; hit++)
            {
                mul = CombatPipeline.EvaluatePlayerAttackMultiplier(
                    ledger, baseBonusPct, isSuppressed: false, now: hit, out _);
            }
            return mul;
        }

        private static StatusLedger LedgerWithChargedNextAttack(int charges, float value)
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "probe:next", StatusStat.NextAttackPct, value, duration: 100f, charges: charges);
            return ledger;
        }

        // ---------------- A：次数型 3 层 / 60 ⇒ 1.60 × 3 → 1.00（缺陷态为 2.20 / 2.20 / 1.60） ----------------

        [Theory]
        [InlineData(1, 1.60f)]
        [InlineData(2, 1.60f)]
        [InlineData(3, 1.60f)]
        [InlineData(4, 1.00f)]
        public void A_NextAttackPct_ThreeCharges_AppliesOncePerHit(int hit, float expected)
        {
            float mul = MultiplierAtHit(LedgerWithChargedNextAttack(charges: 3, value: 60f), hit);
            Assert.Equal(expected, mul, 3);
            // 逐发折算成伤害，便于端内「木桩差值」口径对读：1.60 ⇒ 160，1.00 ⇒ 100
            Assert.Equal(expected * Base, mul * Base, 1);
        }

        // ---------------- B：单层回归（一次性形态不得被本次修复改变） ----------------

        [Theory]
        [InlineData(1, 1.60f)]
        [InlineData(2, 1.00f)]
        public void B_NextAttackPct_SingleCharge_Regression(int hit, float expected)
        {
            float mul = MultiplierAtHit(LedgerWithChargedNextAttack(charges: 1, value: 60f), hit);
            Assert.Equal(expected, mul, 3);
        }

        // ---------------- C：damage_pct 不变锁（顺序本就正确） ----------------

        [Theory]
        [InlineData(1, 1.30f)]
        [InlineData(2, 1.30f)]
        [InlineData(3, 1.00f)]
        public void C_DamagePct_TwoCharges_Unchanged(int hit, float expected)
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "probe:dmg", StatusStat.DamagePct, 30f, duration: 100f, charges: 2);
            Assert.Equal(expected, MultiplierAtHit(ledger, hit), 3);
        }

        // ---------------- D：两条次数型条目各扣 1 层、每发只求和一次 ----------------

        [Theory]
        [InlineData(1, 1.27f)]
        [InlineData(2, 1.27f)]
        [InlineData(3, 1.18f)]
        [InlineData(4, 1.00f)]
        public void D_NextAttackPct_TwoChargeEntries_EachConsumedOne_SummedOnce(int hit, float expected)
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "probe:next:18", StatusStat.NextAttackPct, 18f, duration: 100f, charges: 3);
            AddEntry(ledger, "probe:next:9", StatusStat.NextAttackPct, 9f, duration: 100f, charges: 2);
            Assert.Equal(expected, MultiplierAtHit(ledger, hit), 3);
        }

        // ---------------- E：被动常驻（Charges=0 + 永久）每发都吃、永不消耗 ----------------

        [Theory]
        [InlineData(1, 1.18f)]
        [InlineData(2, 1.18f)]
        [InlineData(3, 1.18f)]
        [InlineData(4, 1.18f)]
        [InlineData(5, 1.18f)]
        public void E_NextAttackPct_PermanentPassive_AppliesEveryHit(int hit, float expected)
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "passive:W04_P06", StatusStat.NextAttackPct, 18f, duration: float.PositiveInfinity);
            Assert.Equal(expected, MultiplierAtHit(ledger, hit), 3);
            Assert.False(ledger.HasActiveCharge(StatusStat.NextAttackPct, hit),
                "常驻条目不是次数型 ⇒ 永远不该有可核销层");
        }

        // ---------------- F：常驻 + 次数型共存时互不吞噬 ----------------

        [Theory]
        [InlineData(1, 1.78f)]
        [InlineData(2, 1.78f)]
        [InlineData(3, 1.78f)]
        [InlineData(4, 1.18f)]
        public void F_NextAttackPct_PermanentPlusCharged_NoMutualSwallow(int hit, float expected)
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "passive:perm", StatusStat.NextAttackPct, 18f, duration: float.PositiveInfinity);
            AddEntry(ledger, "probe:next", StatusStat.NextAttackPct, 60f, duration: 100f, charges: 3);
            Assert.Equal(expected, MultiplierAtHit(ledger, hit), 3);
        }

        // ---------------- G：GetStat 仍是「全量合计」且读取不消耗（HUD/面板/探针口径不变） ----------------

        [Fact]
        public void G_Ledger_GetStat_StillFullSum_IncludesChargedEntry_AndReadDoesNotConsume()
        {
            var ledger = new StatusLedger();
            AddEntry(ledger, "probe:next", StatusStat.NextAttackPct, 60f, duration: 100f, charges: 2);
            AddEntry(ledger, "aura:timed_next", StatusStat.NextAttackPct, 10f, duration: 100f);

            Assert.Equal(70f, ledger.GetStat(StatusStat.NextAttackPct, 2f, StatusCaps.Default), 3);
            Assert.Equal(70f, ledger.GetStat(StatusStat.NextAttackPct, 2f, StatusCaps.Default), 3);
            Assert.True(ledger.HasActiveCharge(StatusStat.NextAttackPct, 2f),
                "GetStat 只读 ⇒ 不得核销任何一层");
        }

        // ---------------- H：核销返回值仍如实上报，但**不入乘区**（观测值 vs 入账值分离） ----------------

        [Fact]
        public void H_OutParam_ReportsConsumedValue_ButIsNotAddedToMultiplier()
        {
            var ledger = LedgerWithChargedNextAttack(charges: 3, value: 60f);

            float mul = CombatPipeline.EvaluatePlayerAttackMultiplier(
                ledger, 0f, isSuppressed: false, now: 1f, out float consumedNextPct);

            Assert.Equal(60f, consumedNextPct, 3);   // 诊断值照旧
            Assert.Equal(1.60f, mul, 3);             // 乘区只吃一次（加回即双算 ⇒ 会变 2.20）
            Assert.Equal(60f, ledger.GetStat(StatusStat.NextAttackPct, 1f, StatusCaps.Default), 3); // 余 2 层仍在账
            Assert.True(ledger.HasActiveCharge(StatusStat.NextAttackPct, 1f));
        }

        // ---------------- I：抑制态（试放/挥空面）不消费、不返乘区 ----------------

        [Fact]
        public void I_Suppressed_DoesNotConsume_AndReturnsOne()
        {
            var ledger = LedgerWithChargedNextAttack(charges: 3, value: 80f);

            float mul = CombatPipeline.EvaluatePlayerAttackMultiplier(
                ledger, 20f, isSuppressed: true, now: 1f, out float consumedNextPct);

            Assert.Equal(1f, mul, 3);
            Assert.Equal(0f, consumedNextPct, 3);
            Assert.True(ledger.HasActiveCharge(StatusStat.NextAttackPct, 1f),
                "抑制态提前 return ⇒ 一层都不许扣");
        }

        // ---------------- J：无账本（ledger=null）只吃外部基础加成 ----------------

        [Fact]
        public void J_NullLedger_BaseBonusOnly()
        {
            float mul = CombatPipeline.EvaluatePlayerAttackMultiplier(
                null, 20f, isSuppressed: false, now: 1f, out float consumedNextPct);

            Assert.Equal(1.20f, mul, 3);
            Assert.Equal(0f, consumedNextPct, 3);
        }

        // ---------------- K：源锁 —— 读值必须在扣次之前（改回倒序即红） ----------------

        [Fact]
        public void K_SourceLock_NextAttackPct_ReadBeforeConsume()
        {
            string body = SourceLockKit.ExtractMethodBody(
                ReadSource("src/Core/CombatPipeline.cs"),
                "public static float EvaluatePlayerAttackMultiplier(");

            int read = body.IndexOf("ledger.GetStat(StatusStat.NextAttackPct, now)", StringComparison.Ordinal);
            int consume = body.IndexOf("ConsumeCharge(StatusStat.NextAttackPct, now)", StringComparison.Ordinal);

            Assert.True(read >= 0, "必须存在 NextAttackPct 的 GetStat 汇总读值");
            Assert.True(consume >= 0, "必须存在 NextAttackPct 的 ConsumeCharge 核销");
            Assert.True(read < consume,
                "读值必须在扣次之前（M5·P0-7 本发仍吃加成；顺序反过来即恢复双算）");
        }

        // ---------------- L：源锁 —— totalPct 行不得包含核销返回值（加回即双算） ----------------

        [Fact]
        public void L_SourceLock_TotalPctLine_ExcludesConsumedNextPct()
        {
            string body = SourceLockKit.ExtractMethodBody(
                ReadSource("src/Core/CombatPipeline.cs"),
                "public static float EvaluatePlayerAttackMultiplier(");

            int start = body.IndexOf("float totalPct =", StringComparison.Ordinal);
            Assert.True(start >= 0, "必须存在 totalPct 汇总行");

            int end = body.IndexOf(';', start);
            Assert.True(end > start, "totalPct 行必须以分号结束");

            string totalLine = body.Substring(start, end - start);
            Assert.DoesNotContain("consumedNextPct", totalLine);
            Assert.Contains("nextAtkPct", totalLine);
        }

        // ---------------- M：源锁 —— NextAttackPct 的消费点全仓唯一 + 本函数调用点唯一 ----------------

        [Fact]
        public void M_SourceLock_SingleConsumeSite_AndSingleCallSite()
        {
            var files = new List<string>();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            files.AddRange(Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories));

            int consumeSites = 0;
            foreach (string file in files)
            {
                string text = File.ReadAllText(file, new UTF8Encoding(false));
                consumeSites += CountOccurrences(text, "ConsumeCharge(StatusStat.NextAttackPct");
            }
            Assert.Equal(1, consumeSites);

            string combatPatches = ReadSource("src/CombatPatches.cs");
            Assert.Equal(1, CountOccurrences(combatPatches, "CombatPipeline.EvaluatePlayerAttackMultiplier("));
        }

        // ---------------- 基础助手（读源码 / 计数） ----------------

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
