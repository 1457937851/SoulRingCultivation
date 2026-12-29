using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // F2 片（附体增伤条件化，2026-12-06 尘拍板）：`form:beast:dmg` 只在**空手**时计入攻击乘区，
    // 手持非徒手武器时这部分增伤不计入，换回空手立即恢复；账本写入与属性面板/HUD 显示一律保持原样。
    //
    // 本文件锁四件事：
    //   ① StatusLedger 新增「排除来源前缀取 stat」与 GetStat 语义等价（到期自洽 / 层数口径 / 上限函数**同一实现**）；
    //   ② EvaluatePlayerAttackMultiplier 缺省（null）与改动前逐位等价；传前缀时 = 「总量减去该前缀」；
    //   ③ Core 判定 ShouldExcludeFormDamage 真值表；
    //   ④ 源码锁：排除只在 CombatPatches 唯一调用点、账本写入仍在、上限口径单源、面板/HUD/执行器未接排除查询。
    public sealed class BeastFormDamageConditionTests
    {
        // ---------- 锚：排除前缀必须就是账本写入用的那一串（常量被改名/改值，本锚先红） ----------

        [Fact]
        public void Anchor_FormPrefixConstants_AreStable()
        {
            Assert.Equal("form:beast:", BeastFormRules.SourcePrefix);
            Assert.Equal("form:beast:dmg", BeastFormRules.SourceDamage);
            Assert.StartsWith(BeastFormRules.SourcePrefix, BeastFormRules.SourceDamage);
        }

        // ---------- ① StatusLedger：排除前缀查询 ----------

        [Fact]
        public void ExcludingPrefix_NullOrEmpty_IsEquivalentToGetStat()
        {
            // 语义约定：前缀为 null/空串 ⇒ 逐位等价 GetStat（宿主默认路径，禁用「空前缀匹配全部」那种危险语义）。
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);

            float total = ledger.GetStat(StatusStat.DamagePct, 2f);
            Assert.Equal(30f, total, 5);
            Assert.Equal(total, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, null, 2f));
            Assert.Equal(total, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, "", 2f));
        }

        [Fact]
        public void ExcludingPrefix_SkipsEveryEntryOfThatPrefixOnly()
        {
            // 同一前缀多条全跳过；其它前缀（魂骨 / 真身 / 限时爪 / 技能 buff）一条不少。
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);
            ApplyPermanent(ledger, BeastFormRules.SourcePrefix + "extra", StatusStat.DamagePct, 5f);
            ApplyPermanent(ledger, "bone:claw:dmg", StatusStat.DamagePct, 7f);
            ApplyPermanent(ledger, BeastFormRules.TrueBodySourceDamage, StatusStat.DamagePct, 9f);
            ApplyPermanent(ledger, BeastFormRules.ClawSourceDamage, StatusStat.DamagePct, 3f);

            Assert.Equal(54f, ledger.GetStat(StatusStat.DamagePct, 2f), 5);
            // 排除 form:beast: ⇒ 12 + 7 + 9 + 3（真身/限时爪与附体是独立所有权，双算红线不越界）
            Assert.Equal(31f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 2f), 5);
            // 前缀是 Ordinal 前缀匹配（不是整串相等）：短一截的前缀照样命中；
            Assert.Equal(31f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, "form:beas", 2f), 5);
            // 大小写敏感（与 GetStatBySourcePrefix / RemoveBySourcePrefix 同口径）⇒ 大写前缀一条都不命中。
            Assert.Equal(54f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, "FORM:BEAST:", 2f), 5);
            // 没有该前缀的账本 ⇒ 与全量合计一致
            Assert.Equal(54f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, "passive:perm:", 2f), 5);
        }

        [Fact]
        public void ExcludingPrefix_AppliesTheSameCapsAsGetStat()
        {
            // 上限语义等价：排除后的结果必须等于「本来就没这条」的对照账本，而不是「先钳后减」。
            var caps = new StatusCaps { AttackSpeedCapPct = 50f };
            var withBeast = new StatusLedger();
            ApplyPermanent(withBeast, "skill:W01:as", StatusStat.AttackSpeedPct, 40f);
            ApplyPermanent(withBeast, BeastFormRules.SourcePrefix + "as", StatusStat.AttackSpeedPct, 30f);
            var control = new StatusLedger();
            ApplyPermanent(control, "skill:W01:as", StatusStat.AttackSpeedPct, 40f);

            Assert.Equal(50f, withBeast.GetStat(StatusStat.AttackSpeedPct, 2f, caps), 5);          // min(70, 50)
            float excluded = withBeast.GetStatExcludingSourcePrefix(StatusStat.AttackSpeedPct, BeastFormRules.SourcePrefix, 2f, caps);
            Assert.Equal(40f, excluded, 5);
            Assert.Equal(control.GetStat(StatusStat.AttackSpeedPct, 2f, caps), excluded, 5);

            // 默认 caps（不传）与传 StatusCaps.Default 同一口径
            Assert.Equal(excluded, withBeast.GetStatExcludingSourcePrefix(StatusStat.AttackSpeedPct, BeastFormRules.SourcePrefix, 2f, StatusCaps.Default), 5);
        }

        [Fact]
        public void ExcludingPrefix_TicksFirst_SameExpiryAsGetStat()
        {
            // 到期自洽同口径：排除查询先 Tick(now)，过期条目不参与合计（不会把死条目算回来）。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "skill:W01:dmg", Stat = StatusStat.DamagePct, Value = 12f, Duration = 5f }, 0f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);

            Assert.Equal(30f, ledger.GetStat(StatusStat.DamagePct, 1f), 5);
            Assert.Equal(12f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 1f), 5);
            // t=6：技能条目过期 ⇒ 全量只剩附体 18；排除附体 ⇒ 0
            Assert.Equal(18f, ledger.GetStat(StatusStat.DamagePct, 6f), 5);
            Assert.Equal(0f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 6f), 5);
        }

        [Fact]
        public void ExcludingPrefix_RealBeastBonusWrittenByProductionHelper_IsFullyExcluded()
        {
            // 生产写入路径（SoulGrowthRules.ApplyBonusToLedger，兽模板）仍写 DamagePct：
            // ① GetStat 看得到（属性面板/HUD 口径不变）；② 排除该前缀后一分不留；③ 其它维度不受影响。
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = SoulGrowthRules.Compute("B02", "beast", 100, new SoulGrowthConfig());
            int written = SoulGrowthRules.ApplyBonusToLedger(ledger, bonus, BeastFormRules.SourcePrefix,
                float.PositiveInfinity, "石甲熊", 1f);
            Assert.True(written > 0, "兽模板必须至少写入一条账本条目");
            Assert.True(bonus.DamagePct > 0f, "兽模板必须带伤害维（否则本片无靶子）");

            Assert.Equal(bonus.DamagePct, ledger.GetStat(StatusStat.DamagePct, 2f), 5);
            Assert.Equal(bonus.DamagePct, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 2f), 5);
            Assert.Equal(0f, ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 2f), 5);
            // 其它维度照旧：生命定值维完全不受伤害维排除影响
            Assert.Equal(bonus.MaxHpFlat, ledger.GetStat(StatusStat.MaxHpFlat, 2f), 5);
        }

        // ---------- ② 攻击乘区：缺省等价 / 传前缀即扣该前缀 ----------

        [Fact]
        public void AttackMultiplier_DefaultAndNullPrefix_AreBitIdentical()
        {
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);

            float withDefault = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 20f, isSuppressed: false, now: 2f, out float c1);
            float withNull = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 20f, isSuppressed: false, now: 2f, out float c2,
                excludeSourcePrefix: null);

            Assert.Equal(withDefault, withNull);   // 逐位相等：缺省路径就是 GetStat 原路径
            Assert.Equal(1.5f, withDefault, 5);     // 20 + 12 + 18 = +50%
            Assert.Equal(0f, c1, 5);
            Assert.Equal(0f, c2, 5);
        }

        [Fact]
        public void AttackMultiplier_WithBeastPrefix_EqualsTotalMinusBeastContribution()
        {
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);
            ApplyPermanent(ledger, "bone:claw:dmg", StatusStat.DamagePct, 7f);

            float excluded = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 20f, isSuppressed: false, now: 2f, out float consumed,
                excludeSourcePrefix: BeastFormRules.SourcePrefix);

            float total = ledger.GetStat(StatusStat.DamagePct, 2f);
            float beast = ledger.GetStatBySourcePrefix(StatusStat.DamagePct, BeastFormRules.SourcePrefix, 2f);
            float expected = Math.Max(0.05f, 1f + (20f + total - beast) / 100f);
            Assert.Equal(expected, excluded, 5);
            // 20 + 12 + 7 = +39%（附体 18 被扣掉）
            Assert.Equal(1.39f, excluded, 5);
            Assert.Equal(0f, consumed, 5);
        }

        [Fact]
        public void AttackMultiplier_NoBeastEntries_PrefixArgIsBitIdentical_BehaviourEquivalenceLock()
        {
            // 行为等价锁：非兽形（账本里根本没有 form:beast:*）或手持徒手武器时宿主传 null；
            // 即便有人误传了前缀，结果也必须与改动前**逐位一致**——这是「不会顺手削掉别的伤害」的机械保证。
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "bone:claw:dmg", StatusStat.DamagePct, 9f);
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);

            float plain = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 15f, isSuppressed: false, now: 3f, out float c1);
            float withPrefix = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 15f, isSuppressed: false, now: 3f, out float c2,
                excludeSourcePrefix: BeastFormRules.SourcePrefix);
            Assert.Equal(plain, withPrefix);
            Assert.Equal(c1, c2);
            Assert.Equal(1.36f, plain, 5);   // 15 + 9 + 12
        }

        [Fact]
        public void AttackMultiplier_ExclusionTouchesDamagePctOnly_ChargeConsumptionUnchanged()
        {
            // 其余维度与核销链一律不受排除影响：next_attack_pct 照常取值 + 扣次（先取值后扣次，本发仍吃）。
            var ledger = new StatusLedger();
            ApplyPermanent(ledger, "skill:W01:dmg", StatusStat.DamagePct, 12f);
            ApplyPermanent(ledger, BeastFormRules.SourceDamage, StatusStat.DamagePct, 18f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W02:next",
                Stat = StatusStat.NextAttackPct,
                Value = 50f,
                Duration = 8f,
                Charges = 1
            }, 1f);

            float mul = CombatPipeline.EvaluatePlayerAttackMultiplier(ledger, 0f, isSuppressed: false, now: 2f, out float consumed,
                excludeSourcePrefix: BeastFormRules.SourcePrefix);

            Assert.Equal(50f, consumed, 5);          // 核销链不受排除影响
            Assert.Equal(1.62f, mul, 5);             // 12 + 50（附体 18 不计入）
            Assert.False(ledger.HasActiveCharge(StatusStat.NextAttackPct, 2f));
        }

        // ---------- ③ Core 判定真值表 ----------

        [Theory]
        [InlineData(true, true, true)]      // 附体中 + 手持武器 ⇒ 排除
        [InlineData(true, false, false)]    // 附体中 + 空手（拳/爪）⇒ 计入
        [InlineData(false, true, false)]    // 非附体 + 手持武器 ⇒ 无附体加值可排，照常
        [InlineData(false, false, false)]   // 非附体 + 空手 ⇒ 照常
        public void ShouldExcludeFormDamage_TruthTable(bool beastActive, bool wieldingNonUnarmedWeapon, bool expected)
        {
            Assert.Equal(expected, BeastFormRules.ShouldExcludeFormDamage(beastActive, wieldingNonUnarmedWeapon));
        }

        // ---------- ④ 源码锁 ----------

        [Fact]
        public void SourceLock_ExclusionIsJudgedOnlyAtTheSingleAttackMultiplierCallSite()
        {
            string patches = ReadSource("src", "CombatPatches.cs");

            // 乘区调用点全仓唯一（本地玩家攻击者分支）
            Assert.Equal(1, CountOccurrences(patches, "CombatPipeline.EvaluatePlayerAttackMultiplier("));
            // 排除前缀参数只在这一次调用里出现，且只吃 Core 常量（禁在这写死 "form:beast:" 别名）
            Assert.Equal(1, CountOccurrences(patches, "excludeSourcePrefix:"));
            Assert.Equal(1, CountOccurrences(patches, "BeastFormRules.SourcePrefix"));
            Assert.Equal(0, CountOccurrences(patches, "\"form:beast:"));
            // 判定走 Core 纯函数（宿主禁自写 beastActive && 武器 的组合式）
            Assert.Equal(1, CountOccurrences(patches, "BeastFormRules.ShouldExcludeFormDamage("));
            Assert.Equal(1, CountOccurrences(patches, "BeastForm.Active, IsWieldingNonUnarmedWeapon(attackerPlayer));"));
            // 徒手判定只此一份：1 处定义 + 1 处调用
            Assert.Equal(2, CountOccurrences(patches, "IsWieldingNonUnarmedWeapon("));
            Assert.Contains("ItemDrop.ItemData unarmed = player.m_unarmedWeapon != null ? player.m_unarmedWeapon.m_itemData : null;", patches);
            Assert.Contains("return !ReferenceEquals(current, unarmed);", patches);
            // 宿主不得绕过乘区函数直连账本排除查询
            Assert.Equal(0, CountOccurrences(patches, "GetStatExcludingSourcePrefix"));
        }

        [Fact]
        public void SourceLock_ExclusionQueryHasExactlyTwoConsumers_NoneIsUiExecutorOrPanel()
        {
            // 「唯一消费点」机械锁：排除查询只许出现在 StatusLedger（定义）与 CombatPipeline（攻击乘区）；
            // 面板 / HUD / 技能执行器 / 被动引擎一律不许接（否则同一加值会在别处被二次扣除）。
            var consumers = new List<string>();
            foreach (string path in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(path);
                if (text.Contains("GetStatExcludingSourcePrefix")) consumers.Add(Path.GetFileName(path));
            }
            consumers.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "CombatPipeline.cs", "StatusLedger.cs" }, consumers);

            Assert.DoesNotContain("GetStatExcludingSourcePrefix", ReadSource("src", "Core", "CharStatsViewModel.cs"));
            Assert.DoesNotContain("ShouldExcludeFormDamage", ReadSource("src", "Core", "CharStatsViewModel.cs"));
            Assert.DoesNotContain("GetStatExcludingSourcePrefix", ReadSource("src", "CraftingTabStatsView.cs"));
            Assert.DoesNotContain("ShouldExcludeFormDamage", ReadSource("src", "CraftingTabStatsView.cs"));
            Assert.DoesNotContain("GetStatExcludingSourcePrefix", ReadSource("src", "SkillPayloadExecutor.cs"));
        }

        [Fact]
        public void SourceLock_CapsStaySingleSourced_AndBeastDamageWriteIsIntact()
        {
            string ledger = ReadSource("src", "Core", "StatusLedger.cs");
            // 上限口径单源：GetStat 与排除查询共用 ApplyStatCaps，switch 只许有一份
            Assert.Equal(1, CountOccurrences(ledger, "var c = caps ?? StatusCaps.Default;"));
            Assert.Equal(1, CountOccurrences(ledger, "case StatusStat.AttackSpeedPct:"));
            Assert.Equal(2, CountOccurrences(ledger, "return ApplyStatCaps(stat, sum, caps);"));
            Assert.Equal(1, CountOccurrences(ledger, "public float GetStat(StatusStat stat, float now, StatusCaps caps = null)"));
            Assert.Equal(1, CountOccurrences(ledger, "public float GetStatExcludingSourcePrefix("));

            // 账本写入与撤销**不得**因本片被删：兽附体仍写 form:beast:*，退出仍按前缀整体清
            string beast = ReadSource("src", "BeastForm.cs");
            Assert.Equal(1, CountOccurrences(beast, "SoulGrowthRules.ApplyBonusToLedger("));
            Assert.Contains("BeastFormRules.SourcePrefix", beast);
            Assert.Contains("RemoveBySourcePrefix(", beast);
        }

        // ---------- helpers ----------

        private static void ApplyPermanent(StatusLedger ledger, string sourceKey, StatusStat stat, float value)
        {
            ledger.Apply(new StatusRequest
            {
                SourceKey = sourceKey,
                Stat = stat,
                Value = value,
                Duration = 60f
            }, 0f);
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
