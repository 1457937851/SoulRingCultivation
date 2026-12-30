using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 兽武魂「物种被动」（附体期先天特质）纯 Core 行为锁：
    //   · 36 只全覆盖（对齐 PhantomRules.KnownSoulIds 的 B/S 段）
    //   · 每只 ≥1 条正面 + 恰好 1 条小负面（禁全正面）
    //   · 通道白名单（禁 DamagePct / ResAllPct / DamageTaken* / StaminaRegen）、数值域/有限性/抗性帽余量
    //   · 源键与既有 10 条 form:beast: 键零交集；写入账本 GetStat 生效；按前缀撤销生效；HUD 状态格过滤
    public sealed class BeastSpeciesTraitRulesTests
    {
        [Fact]
        public void KnownSoulIds_CoversBeastAndBossSegmentExactly()
        {
            var expected = PhantomRules.KnownSoulIds
                .Where(id => id.StartsWith("B", StringComparison.Ordinal) || id.StartsWith("S", StringComparison.Ordinal))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            var actual = BeastSpeciesTraitRules.AllSoulIds.OrderBy(id => id, StringComparer.Ordinal).ToList();
            Assert.Equal(36, expected.Count);
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// 2026-12-30 尘拍板：带翅膀翼兽补一条坠落减伤物种被动 FallDmgReducePct 20（原 50% 方案取消）——
        /// 这 4 只从「2 正面 + 1 负面 = 3 条」变为「3 正面 + 1 负面 = 4 条」；
        /// B13 夜蝠（20）/ S04 冰霜龙母（28）原本已有不动；无翼的其余 4 只不加。
        /// </summary>
        private static readonly string[] s_wingedFallTraitAdded = { "B05", "B16", "B20", "B26" };

        [Fact]
        public void EverySoul_HasAtLeastOneBeneficialAndExactlyOneDownside()
        {
            foreach (string id in PhantomRules.KnownSoulIds)
            {
                if (!(id.StartsWith("B", StringComparison.Ordinal) || id.StartsWith("S", StringComparison.Ordinal))) continue;
                bool winged = s_wingedFallTraitAdded.Contains(id, StringComparer.Ordinal);
                int maxTraits = winged ? 4 : 3;
                int maxBeneficial = winged ? 3 : 2;
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                Assert.True(specs.Count >= 2 && specs.Count <= maxTraits, id + " 特质条数应在 2~" + maxTraits + "（含 1 负面）：" + specs.Count);

                int beneficial = 0;
                int downside = 0;
                for (int i = 0; i < specs.Count; i++)
                {
                    if (BeastSpeciesTraitRules.IsBeneficial(specs[i].Stat, specs[i].Value)) beneficial++;
                    else downside++;
                }
                Assert.True(beneficial >= 1, id + " 缺少正面特质");
                Assert.True(beneficial <= maxBeneficial, id + " 正面特质超过 " + maxBeneficial + " 条：" + beneficial);
                Assert.Equal(1, downside);   // 恰好 1 条小负面：不允许任何一只「全正面」

                // 只有这批拍板白名单允许 4 条 / 3 正面（防以后靠改白名单变相全正面）。
                if (specs.Count == 4 || beneficial == 3) Assert.True(winged, id + " 不在翼兽白名单却超过 3 条 / 2 正面");
            }
            // 白名单本身必须是 4 只，且每只真的带 FallDmgReducePct 20（拍板值）。
            Assert.Equal(4, s_wingedFallTraitAdded.Length);
            foreach (string id in s_wingedFallTraitAdded)
            {
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                SpeciesTraitSpec fall = specs.Single(s => s.Stat == StatusStat.FallDmgReducePct);
                Assert.Equal(20f, fall.Value, 3);
                Assert.True(BeastSpeciesTraitRules.IsBeneficial(fall.Stat, fall.Value));
            }
        }

        [Fact]
        public void WithinSpecies_NoDuplicateStat_AndAllSoulsHaveDistinctSignature()
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in BeastSpeciesTraitRules.AllSoulIds)
            {
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                var stats = new HashSet<StatusStat>();
                var parts = new List<string>();
                for (int i = 0; i < specs.Count; i++)
                {
                    Assert.True(stats.Add(specs[i].Stat), id + " 内出现重复通道：" + specs[i].Stat);
                    parts.Add(specs[i].Stat + "=" + specs[i].Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                }
                parts.Sort(StringComparer.Ordinal);
                string signature = string.Join("|", parts);
                Assert.True(signatures.Add(signature), id + " 与其它武魂的特质组合完全相同：" + signature);
            }
            Assert.Equal(36, signatures.Count);
        }

        [Fact]
        public void Channels_AreWhitelisted_AndForbiddenChannelsNeverUsed()
        {
            var forbidden = new HashSet<StatusStat>
            {
                StatusStat.DamagePct,      // form:beast: 前缀持械时整段排除 => 同前缀物种增伤会静默失效
                StatusStat.ResAllPct,      // 独立乘区叠太强
                StatusStat.DamageTakenFlat,
                StatusStat.DamageTakenPct,
                StatusStat.StaminaRegen    // 唯一的体力回复乘率通道，本表不用
            };
            foreach (string id in BeastSpeciesTraitRules.AllSoulIds)
            {
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                for (int i = 0; i < specs.Count; i++)
                {
                    StatusStat stat = specs[i].Stat;
                    Assert.True(BeastSpeciesTraitRules.IsAllowedStat(stat), id + " 使用了白名单外通道：" + stat);
                    Assert.Contains(stat, BeastSpeciesTraitRules.AllowedStats);
                    Assert.False(forbidden.Contains(stat), id + " 使用了禁用通道：" + stat);
                }
            }
            Assert.DoesNotContain(StatusStat.DamagePct, BeastSpeciesTraitRules.AllowedStats);
            Assert.DoesNotContain(StatusStat.ResAllPct, BeastSpeciesTraitRules.AllowedStats);
            Assert.DoesNotContain(StatusStat.DamageTakenFlat, BeastSpeciesTraitRules.AllowedStats);
            Assert.DoesNotContain(StatusStat.DamageTakenPct, BeastSpeciesTraitRules.AllowedStats);
            Assert.DoesNotContain(StatusStat.StaminaRegen, BeastSpeciesTraitRules.AllowedStats);
        }

        [Fact]
        public void Values_AreFiniteAndWithinChannelDomains_AndBelowResistCap()
        {
            float maxResist = 0f;
            foreach (string id in BeastSpeciesTraitRules.AllSoulIds)
            {
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                for (int i = 0; i < specs.Count; i++)
                {
                    SpeciesTraitSpec s = specs[i];
                    Assert.True(FiniteGuardRules.IsFinite(s.Value), id + " " + s.Stat + " 非有限值");
                    Assert.NotEqual(0f, s.Value);

                    float min, max;
                    DomainOf(s.Stat, out min, out max);
                    Assert.True(s.Value >= min && s.Value <= max,
                        id + " " + s.Stat + "=" + s.Value + " 超出域 [" + min + "," + max + "]");

                    if (IsResist(s.Stat))
                    {
                        if (id.StartsWith("B", StringComparison.Ordinal))
                            Assert.True(s.Value >= 15f && s.Value <= 25f, id + " 兽单系抗应在 15~25：" + s.Value);
                        else
                            Assert.True(s.Value >= 25f && s.Value <= 35f, id + " Boss 单系抗应在 25~35：" + s.Value);
                        if (s.Value > maxResist) maxResist = s.Value;
                    }
                    if (s.Stat == StatusStat.KnockbackImmune)
                        Assert.Equal(BeastSpeciesTraitRules.KnockbackImmuneValue, s.Value, 3);
                }
            }
            // 抗性帽余量：最高 35% 离 60% 帽（StatusCaps.Default.ResistCapPct）还有一半以上空间，不会把上限占满。
            Assert.True(maxResist <= 35f);
            Assert.True(StatusCaps.Default.ResistCapPct >= 60f);
            Assert.True(maxResist < StatusCaps.Default.ResistCapPct);
        }

        private static bool IsResist(StatusStat stat)
        {
            return stat == StatusStat.PhysResPct || stat == StatusStat.FireResPct || stat == StatusStat.FrostResPct
                || stat == StatusStat.LightningResPct || stat == StatusStat.PoisonResPct;
        }

        private static void DomainOf(StatusStat stat, out float min, out float max)
        {
            switch (stat)
            {
                case StatusStat.MoveSpeedPct: min = -10f; max = 10f; return;
                case StatusStat.AttackSpeedPct: min = -8f; max = 8f; return;
                case StatusStat.CritChancePct: min = 0.01f; max = 12f; return;
                case StatusStat.CritDamagePct: min = 0.01f; max = 15f; return;
                case StatusStat.LifestealPct: min = 0.01f; max = 5f; return;
                case StatusStat.ArmorFlat: min = -6f; max = 12f; return;
                case StatusStat.ArmorPct: min = 0.01f; max = 10f; return;
                case StatusStat.PhysResPct:
                case StatusStat.FireResPct:
                case StatusStat.FrostResPct:
                case StatusStat.LightningResPct:
                case StatusStat.PoisonResPct: min = 15f; max = 35f; return;
                case StatusStat.CarryWeight: min = 1f; max = 80f; return;
                case StatusStat.SwimSpeedPct: min = -15f; max = 20f; return;
                case StatusStat.StaminaMax: min = 1f; max = 20f; return;
                case StatusStat.StaminaCostPct: min = -10f; max = 12f; return;
                case StatusStat.StaggerPct: min = 0.01f; max = 12f; return;
                case StatusStat.KnockbackPct: min = 0.01f; max = 12f; return;
                case StatusStat.KnockbackImmune: min = 1f; max = 1f; return;
                case StatusStat.FallDmgReducePct: min = 0.01f; max = 30f; return;
                case StatusStat.MaxHpFlat: min = -20f; max = 30f; return;
                case StatusStat.MaxHpPct: min = 0.01f; max = 10f; return;
                case StatusStat.HpRegen: min = 0.01f; max = 1f; return;
                case StatusStat.HpRegenPct: min = 0.01f; max = 10f; return;
                case StatusStat.SpiritMaxFlat: min = 1f; max = 20f; return;
                case StatusStat.SpiritRegenPct: min = 0.01f; max = 12f; return;
                case StatusStat.SpiritCostPct: min = 0.01f; max = 12f; return;
                case StatusStat.CooldownPct: min = 0.01f; max = 10f; return;
                default: Assert.Fail("未登记数值域定义：" + stat); min = 0f; max = 0f; return;
            }
        }

        [Fact]
        public void SignConvention_MatchesDownsideSemantics()
        {
            // 多数通道：正=正面 / 负=负面；例外：StaminaCostPct 正=更费体力=负面、SpiritCostPct 负=加价=负面。
            Assert.True(BeastSpeciesTraitRules.IsBeneficial(StatusStat.MoveSpeedPct, 5f));
            Assert.False(BeastSpeciesTraitRules.IsBeneficial(StatusStat.MoveSpeedPct, -5f));
            Assert.True(BeastSpeciesTraitRules.IsBeneficial(StatusStat.StaminaCostPct, -8f));
            Assert.False(BeastSpeciesTraitRules.IsBeneficial(StatusStat.StaminaCostPct, 8f));
            Assert.True(BeastSpeciesTraitRules.IsBeneficial(StatusStat.SpiritCostPct, 9f));
            Assert.False(BeastSpeciesTraitRules.IsBeneficial(StatusStat.SpiritCostPct, -9f));

            // B03 的 StaminaCostPct +8 必须被判为负面（防止只按 Value<0 判负面的错误口径）。
            IReadOnlyList<SpeciesTraitSpec> b03 = BeastSpeciesTraitRules.TraitsFor("B03");
            SpeciesTraitSpec cost = b03.Single(s => s.Stat == StatusStat.StaminaCostPct);
            Assert.Equal(8f, cost.Value, 3);
            Assert.True(BeastSpeciesTraitRules.IsDownside(cost));
        }

        [Fact]
        public void SourceKeys_UseSppNamespace_AndNeverCollideWithExistingBeastFormKeys()
        {
            var existing = new HashSet<string>(StringComparer.Ordinal)
            {
                BeastFormRules.SourceDamage, BeastFormRules.SourceArmor, BeastFormRules.SourceHp,
                BeastFormRules.SourceStaminaMax, BeastFormRules.SourceStaminaRegen, BeastFormRules.SourceHpRegen,
                BeastFormRules.SourceSpirit, BeastFormRules.SourceSpiritRegen, BeastFormRules.SourceBlock,
                BeastFormRules.SourceMove
            };
            Assert.Equal(10, existing.Count);
            Assert.Equal("form:beast:spp_", BeastSpeciesTraitRules.SourcePrefix);
            Assert.StartsWith(BeastFormRules.SourcePrefix, BeastSpeciesTraitRules.SourcePrefix);
            Assert.Equal("form:beast:spp_move_speed_pct", BeastSpeciesTraitRules.SourceKeyFor(StatusStat.MoveSpeedPct));

            foreach (string id in BeastSpeciesTraitRules.AllSoulIds)
            {
                var perSoul = new HashSet<string>(StringComparer.Ordinal);
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                for (int i = 0; i < specs.Count; i++)
                {
                    SpeciesTraitSpec s = specs[i];
                    Assert.Equal("form:beast:spp_" + SkillBuffVocabulary.ToWire(s.Stat), s.SourceKey);
                    Assert.Equal(BeastSpeciesTraitRules.SourceKeyFor(s.Stat), s.SourceKey);
                    Assert.StartsWith("form:beast:", s.SourceKey);
                    Assert.StartsWith(BeastSpeciesTraitRules.SourcePrefix, s.SourceKey);
                    Assert.DoesNotContain(s.SourceKey, existing);
                    Assert.True(perSoul.Add(s.SourceKey), id + " 内源键重复：" + s.SourceKey);
                }
            }
        }

        [Fact]
        public void UnknownOrEmptySoulId_ReturnsEmpty_AndWritesNothing()
        {
            Assert.Empty(BeastSpeciesTraitRules.TraitsFor(null));
            Assert.Empty(BeastSpeciesTraitRules.TraitsFor(""));
            Assert.Empty(BeastSpeciesTraitRules.TraitsFor("W01"));
            Assert.Empty(BeastSpeciesTraitRules.TraitsFor("B99"));
            Assert.Empty(BeastSpeciesTraitRules.TraitsFor("S09"));

            var ledger = new StatusLedger();
            Assert.Equal(0, BeastSpeciesTraitRules.WriteToLedger(ledger, null, float.PositiveInfinity, "x", 1f));
            Assert.Equal(0, BeastSpeciesTraitRules.WriteToLedger(ledger, "", float.PositiveInfinity, "x", 1f));
            Assert.Equal(0, BeastSpeciesTraitRules.WriteToLedger(ledger, "W01", float.PositiveInfinity, "x", 1f));
            Assert.Equal(0, BeastSpeciesTraitRules.WriteToLedger(null, "B01", float.PositiveInfinity, "x", 1f));
            Assert.Empty(ledger.GetHudEntries(2f));
        }

        [Fact]
        public void WriteToLedger_B01_Permanent_RoundTripsThroughGetStat()
        {
            var ledger = new StatusLedger();
            int written = BeastSpeciesTraitRules.WriteToLedger(ledger, "B01", float.PositiveInfinity, "疾风狼", 10f);
            Assert.Equal(3, written);
            Assert.Equal(7f, ledger.GetStat(StatusStat.MoveSpeedPct, 100f), 3);
            Assert.Equal(5f, ledger.GetStat(StatusStat.AttackSpeedPct, 100f), 3);
            Assert.Equal(-10f, ledger.GetStat(StatusStat.MaxHpFlat, 100f), 3);
            // 账本里确实是 3 条（HUD 过滤发生在 StatusGridFormatter，不在账本层）。
            Assert.Equal(3, ledger.GetHudEntries(100f).Count);
            foreach (StatusHudEntry e in ledger.GetHudEntries(100f))
            {
                Assert.StartsWith(BeastSpeciesTraitRules.SourcePrefix, e.SourceKey);
                Assert.True(e.IsPermanent);
            }
        }

        [Fact]
        public void WriteToLedger_FiniteDuration_ExpiresWithRemainingDuration()
        {
            var ledger = new StatusLedger();
            float dur = BeastFormRules.RemainingDuration(20f, 10f);   // = 10 秒
            Assert.Equal(3, BeastSpeciesTraitRules.WriteToLedger(ledger, "B01", dur, "疾风狼", 10f));
            Assert.Equal(7f, ledger.GetStat(StatusStat.MoveSpeedPct, 19.9f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MoveSpeedPct, 20.01f), 3);
            Assert.Empty(ledger.GetHudEntries(20.01f));
        }

        [Fact]
        public void WriteToLedger_ZeroDuration_WritesNothingAndReportsZero()
        {
            var ledger = new StatusLedger();
            Assert.Equal(0, BeastSpeciesTraitRules.WriteToLedger(ledger, "B01", 0f, "疾风狼", 10f));
            Assert.Empty(ledger.GetHudEntries(10f));
        }

        [Fact]
        public void RemoveByBeastFormPrefix_RevokesAllSpeciesTraits()
        {
            var ledger = new StatusLedger();
            Assert.Equal(3, BeastSpeciesTraitRules.WriteToLedger(ledger, "B08", float.PositiveInfinity, "山岳巨魔", 10f));
            Assert.Equal(6f, ledger.GetStat(StatusStat.ArmorPct, 20f), 3);
            Assert.Equal(1f, ledger.GetStat(StatusStat.KnockbackImmune, 20f), 3);
            Assert.Equal(-6f, ledger.GetStat(StatusStat.MoveSpeedPct, 20f), 3);

            int removed = ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
            Assert.Equal(3, removed);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ArmorPct, 20f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.KnockbackImmune, 20f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MoveSpeedPct, 20f), 3);
            Assert.Empty(ledger.GetHudEntries(20f));
        }

        [Fact]
        public void AllThirtySixSouls_RoundTripThroughLedger_AndRevokeCleanly()
        {
            foreach (string id in BeastSpeciesTraitRules.AllSoulIds)
            {
                IReadOnlyList<SpeciesTraitSpec> specs = BeastSpeciesTraitRules.TraitsFor(id);
                var ledger = new StatusLedger();
                int written = BeastSpeciesTraitRules.WriteToLedger(ledger, id, float.PositiveInfinity, id, 10f);
                Assert.Equal(specs.Count, written);

                // 单条逐一 GetStat 核验（同一只内无重复通道 ⇒ 期望值 = 该条值本身；抗性/暴击等均远离上限）。
                for (int i = 0; i < specs.Count; i++)
                {
                    Assert.Equal(specs[i].Value, ledger.GetStat(specs[i].Stat, 20f), 3);
                }

                Assert.Equal(written, ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix));
                for (int i = 0; i < specs.Count; i++)
                {
                    Assert.Equal(0f, ledger.GetStat(specs[i].Stat, 20f), 3);
                }
            }
        }

        [Fact]
        public void HudStatusGrid_HidesSpeciesTraits_ButKeepsBeastFormEntries()
        {
            var entries = new List<StatusHudEntry>
            {
                new StatusHudEntry
                {
                    SourceKey = BeastSpeciesTraitRules.SourceKeyFor(StatusStat.MoveSpeedPct),
                    DisplayName = "物种·迅足",
                    SourceLabel = "疾风狼",
                    Stat = StatusStat.MoveSpeedPct,
                    Value = 7f,
                    Stacks = 1,
                    RemainingSeconds = float.PositiveInfinity,
                    IsPermanent = true
                },
                new StatusHudEntry
                {
                    SourceKey = BeastFormRules.SourceMove,
                    DisplayName = "附体移速",
                    SourceLabel = "疾风狼",
                    Stat = StatusStat.MoveSpeedPct,
                    Value = 10f,
                    Stacks = 1,
                    RemainingSeconds = float.PositiveInfinity,
                    IsPermanent = true
                }
            };

            var cells = StatusGridFormatter.Format(entries);
            Assert.Single(cells);
            Assert.Equal(BeastFormRules.SourceMove, cells[0].SourceKey);

            // 属性面板路径（账本汇总）仍同时计入物种特质：7 + 10 = 17。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.SourceMove, Stat = StatusStat.MoveSpeedPct, Value = 10f, Duration = float.PositiveInfinity }, 1f);
            BeastSpeciesTraitRules.WriteToLedger(ledger, "B01", float.PositiveInfinity, "疾风狼", 1f);
            Assert.Equal(17f, ledger.GetStat(StatusStat.MoveSpeedPct, 2f), 3);
            // HUD 网格只显示附体移速那 1 条（账本共 4 条：附体移速 1 + 物种特质 3，物种 3 条全被过滤）。
            Assert.Equal(4, ledger.GetHudEntries(2f).Count);
            Assert.Single(StatusGridFormatter.Format(ledger.GetHudEntries(2f)));
        }
    }
}
