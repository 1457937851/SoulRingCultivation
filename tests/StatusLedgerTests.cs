using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class StatusLedgerTests
    {
        [Fact]
        public void Apply_SameSourceKey_RefreshesDurationAndStacksUpToMaxStacks_AndExpires()
        {
            var ledger = new StatusLedger();

            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:focus:dmg",
                DisplayName = "剑意",
                Stat = StatusStat.DamagePct,
                Value = 15f,
                Duration = 10f,
                MaxStacks = 3
            }, 100f);

            Assert.Equal(15f, ledger.GetStat(StatusStat.DamagePct, 100f, StatusCaps.Default), 3);

            // Re-apply same SourceKey at t=105 -> refreshes duration to 115, stacks to 2
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:focus:dmg",
                DisplayName = "剑意",
                Stat = StatusStat.DamagePct,
                Value = 15f,
                Duration = 10f,
                MaxStacks = 3
            }, 105f);

            Assert.Equal(30f, ledger.GetStat(StatusStat.DamagePct, 105f, StatusCaps.Default), 3);

            // Re-apply twice more -> capped at MaxStacks=3 (45f)
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:focus:dmg",
                DisplayName = "剑意",
                Stat = StatusStat.DamagePct,
                Value = 15f,
                Duration = 10f,
                MaxStacks = 3
            }, 106f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:focus:dmg",
                DisplayName = "剑意",
                Stat = StatusStat.DamagePct,
                Value = 15f,
                Duration = 10f,
                MaxStacks = 3
            }, 107f);

            Assert.Equal(45f, ledger.GetStat(StatusStat.DamagePct, 116.5f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamagePct, 117.1f, StatusCaps.Default), 3);
        }

        [Fact]
        public void GetStat_AccumulatesDifferentSources_AndEnforcesGlobalCaps()
        {
            var ledger = new StatusLedger();
            var caps = new StatusCaps
            {
                AttackSpeedCapPct = 80f,
                CooldownCapPct = 90f, // Hard max is still 50f
                ResistCapPct = 60f,
                CritChanceCapPct = 75f
            };

            ledger.Apply(new StatusRequest { SourceKey = "s1:atk", Stat = StatusStat.AttackSpeedPct, Value = 50f, Duration = 10f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "s2:atk", Stat = StatusStat.AttackSpeedPct, Value = 45f, Duration = 10f }, 10f);
            Assert.Equal(80f, ledger.GetStat(StatusStat.AttackSpeedPct, 10f, caps), 3);

            ledger.Apply(new StatusRequest { SourceKey = "s1:cdr", Stat = StatusStat.CooldownPct, Value = 35f, Duration = 10f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "s2:cdr", Stat = StatusStat.CooldownPct, Value = 30f, Duration = 10f }, 10f);
            Assert.Equal(50f, ledger.GetStat(StatusStat.CooldownPct, 10f, caps), 3);

            ledger.Apply(new StatusRequest { SourceKey = "s1:pres", Stat = StatusStat.PhysResPct, Value = 40f, Duration = 10f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "s2:pres", Stat = StatusStat.PhysResPct, Value = 35f, Duration = 10f }, 10f);
            Assert.Equal(60f, ledger.GetStat(StatusStat.PhysResPct, 10f, caps), 3);

            ledger.Apply(new StatusRequest { SourceKey = "s1:eres", Stat = StatusStat.ElemResPct, Value = 70f, Duration = 10f }, 10f);
            Assert.Equal(60f, ledger.GetStat(StatusStat.ElemResPct, 10f, caps), 3);

            ledger.Apply(new StatusRequest { SourceKey = "s1:rall", Stat = StatusStat.ResAllPct, Value = 80f, Duration = 10f }, 10f);
            Assert.Equal(60f, ledger.GetStat(StatusStat.ResAllPct, 10f, caps), 3);

            ledger.Apply(new StatusRequest { SourceKey = "s1:crit", Stat = StatusStat.CritChancePct, Value = 50f, Duration = 10f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "s2:crit", Stat = StatusStat.CritChancePct, Value = 40f, Duration = 10f }, 10f);
            Assert.Equal(75f, ledger.GetStat(StatusStat.CritChancePct, 10f, caps), 3);
        }

        [Fact]
        public void ConsumeCharge_OnlyConsumesChargeBasedEntries_AndNeverTimeBasedEntries()
        {
            var ledger = new StatusLedger();

            // Charge-based NextAttackPct (2 charges) + another source (1 charge)
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:step:next",
                DisplayName = "下一次攻击",
                Stat = StatusStat.NextAttackPct,
                Value = 60f,
                Duration = 10f,
                Charges = 2
            }, 20f);

            // Time-based NextAttackPct (Charges = 0) should NOT be consumed by ConsumeCharge
            ledger.Apply(new StatusRequest
            {
                SourceKey = "aura:timed_next",
                DisplayName = "持续强化",
                Stat = StatusStat.NextAttackPct,
                Value = 10f,
                Duration = 10f,
                Charges = 0
            }, 20f);

            // GetStat reads without consuming
            Assert.Equal(70f, ledger.GetStat(StatusStat.NextAttackPct, 21f, StatusCaps.Default), 3);
            Assert.Equal(70f, ledger.GetStat(StatusStat.NextAttackPct, 21f, StatusCaps.Default), 3);

            // First consume: consumes 1 charge of 60f (1 left), leaves timed 10f untouched
            float first = ledger.ConsumeCharge(StatusStat.NextAttackPct, 22f);
            Assert.Equal(60f, first, 3);
            Assert.Equal(70f, ledger.GetStat(StatusStat.NextAttackPct, 22f, StatusCaps.Default), 3);

            // Second consume: consumes last charge of 60f -> removed, leaves only timed 10f
            float second = ledger.ConsumeCharge(StatusStat.NextAttackPct, 23f);
            Assert.Equal(60f, second, 3);
            Assert.Equal(10f, ledger.GetStat(StatusStat.NextAttackPct, 23f, StatusCaps.Default), 3);

            // Third consume: no charge entries left -> returns 0, timed 10f still untouched
            float third = ledger.ConsumeCharge(StatusStat.NextAttackPct, 24f);
            Assert.Equal(0f, third, 3);
            Assert.Equal(10f, ledger.GetStat(StatusStat.NextAttackPct, 24f, StatusCaps.Default), 3);
        }

        [Fact]
        public void ShieldHp_CapsAddedPool_AndAbsorbsEarliestExpiringFirst_BeforeReturningRemainder()
        {
            var ledger = new StatusLedger();
            float maxHp = 200f;
            float cap = 0.8f * maxHp; // 160f

            // Apply 100 ShieldHP expiring at t=15
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:s1:shield",
                DisplayName = "魂盾",
                Stat = StatusStat.ShieldHP,
                Value = 100f,
                Duration = 5f,
                ShieldMaxCap = cap
            }, 10f);

            // Apply another 100 ShieldHP from another skill expiring at t=20 -> capped at 160 total (adds 60)
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:s2:shield",
                DisplayName = "强护盾",
                Stat = StatusStat.ShieldHP,
                Value = 100f,
                Duration = 10f,
                ShieldMaxCap = cap
            }, 10f);

            Assert.Equal(160f, ledger.GetStat(StatusStat.ShieldHP, 10f, StatusCaps.Default), 3);

            // Hit for 120: absorbs all 100 from earliest-expiring (t=15) and 20 from t=20; 40 remaining
            var r1 = ledger.AbsorbWithShield(120f, 11f);
            Assert.Equal(120f, r1.Absorbed, 3);
            Assert.Equal(0f, r1.RemainingDamage, 3);
            Assert.Equal(40f, r1.RemainingShield, 3);

            // Hit for 90: absorbs remaining 40, leaves 50 penetrating damage, 0 shield left
            var r2 = ledger.AbsorbWithShield(90f, 12f);
            Assert.Equal(40f, r2.Absorbed, 3);
            Assert.Equal(50f, r2.RemainingDamage, 3);
            Assert.Equal(0f, r2.RemainingShield, 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ShieldHP, 12f, StatusCaps.Default), 3);
        }

        [Fact]
        public void GetHudEntries_PrunesExpiredAndDepleted_AndShowsSingleIronWallAndPermanentFormUntilRemoved()
        {
            var ledger = new StatusLedger();

            // Permanent beast form buff
            ledger.Apply(new StatusRequest
            {
                SourceKey = "form:beast:dmg",
                DisplayName = "武魂附体",
                SourceLabel = "疾风狼",
                Stat = StatusStat.DamagePct,
                Value = 35f,
                Duration = float.PositiveInfinity
            }, 10f);

            // Iron wall re-applied twice -> strictly 1 entry in HUD
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W02:铁壁:block",
                DisplayName = "格挡值",
                SourceLabel = "铁壁",
                Stat = StatusStat.BlockValueFlat,
                Value = 500f,
                Duration = 10f
            }, 10f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W02:铁壁:block",
                DisplayName = "格挡值",
                SourceLabel = "铁壁",
                Stat = StatusStat.BlockValueFlat,
                Value = 520f,
                Duration = 10f
            }, 12f);

            var hudAt12 = ledger.GetHudEntries(12f);
            Assert.Equal(2, hudAt12.Count);
            Assert.Single(hudAt12, e => e.DisplayName == "格挡值" && e.Stat == StatusStat.BlockValueFlat && e.Value == 520f);
            Assert.Single(hudAt12, e => e.SourceKey == "form:beast:dmg" && e.IsPermanent);

            // At t=25, Iron wall expired (12 + 10 = 22), permanent form remains
            var hudAt25 = ledger.GetHudEntries(25f);
            Assert.Single(hudAt25);
            Assert.Equal("form:beast:dmg", hudAt25[0].SourceKey);

            // RemoveBySource removes permanent form
            Assert.True(ledger.RemoveBySource("form:beast:dmg"));
            Assert.Empty(ledger.GetHudEntries(25f));
        }
    }
}
