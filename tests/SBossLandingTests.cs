using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // S 系 Boss 落库波（2026-12-07）的不变量锁。
    //
    // 本片把 S01–S08 的 72 条主动技以 `Sxx_A0ya` 写进内置库（1010 → 1082），并把 8 只 Boss 的旧 CSV
    // 主动行整批运行时退役。随之有三条**结构性铁律**必须由测试钉住（改错任一 = 运行时静默失效）：
    //
    //   ① **id 形态**：真身映射与所有机制借用行的 id 必须是内置库形态 `Sxx_A0ya`。
    //      漏加 `a` 会落到已退役的 CSV id 上 ⇒ `TryGetPlan` 返回 false ⇒ 施放时报「伤害载体未解析」。
    //   ② **不绑 empower**：新库 #1（攻击触发）与 #7（流血触发）是 `delivery=empower`，
    //      payloads 为空（载荷在 empower.attack_payload 里），且 empower 账本键 = **本地玩家 instance id**
    //      （`CombatPatches` 命中钩子只认 `hit.GetAttacker() == Player.m_localPlayer`）⇒ 怪物侧（真身克隆）
    //      施放只扣 CD、零效果。真身槽与借用一律不得落在两条 empower 技上。
    //   ③ **借用必须有伤害块**：新库 #3/#5/#6/#9 是纯 `apply_buff`（觉醒/铁皮/嗜血/光环），
    //      借来当机制载体 = 机制伤害恒 0（比报错更难查）。借用行必须含 `damage` payload。
    //
    // 三条都从**内置库定义本身**取判据（delivery / payloads），不手抄槽号清单 ⇒ 生成器换数值不会误红，
    // 只有「绑错行」才红。
    // ============================================================================================
    public sealed class SBossLandingTests
    {
        /// <summary>S 系九个槽位里允许被真身绑定的（#1/#7 是 empower，已排除）。</summary>
        private static readonly string[] SlotIds =
        {
            "A01", "A02", "A03", "A04", "A05", "A06", "A07", "A08", "A09"
        };

        [Fact]
        public void TrueBodyMapping_SBoss_EverySkillIdIsLibraryForm()
        {
            int checkedBindings = 0;
            foreach (string soul in SortedSBosses())
            {
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                Assert.NotNull(map);

                foreach (TrueBodyInputBinding b in AllBindings(map))
                {
                    if (string.IsNullOrEmpty(b.SkillId)) continue; // 缺口位 / 不借计划的机制位
                    // S04 冰晶弹幕借 `W10_A03`（豁免行留池，非 S 系）—— 唯一允许的例外，见 ExemptSkillIds。
                    if (b.SkillId == "W10_A03") { checkedBindings++; continue; }
                    // 形态 = 内置库 id（`Sxx_A0ya`）。借用位允许**跨武魂**借用（S02 根刺借蜂后穿刺行
                    // `S06_A02a` 是既有设计），故前缀只校「S 系 + 两位编号」，同武魂约束只对非机制位加。
                    Assert.Matches("^S0[1-8]_A0[1-9]a$", b.SkillId);
                    if (!b.IsMechanic)
                    {
                        Assert.StartsWith(soul + "_", b.SkillId);
                    }
                    Assert.True(BorrowedRowProbe.IsLibraryId(b.SkillId),
                        soul + " 的绑定 " + b.SkillId + " 不在内置库（漏加 a 后缀 = 落到已退役的 CSV id）");
                    checkedBindings++;
                }
            }
            // 25 条 S 段引用全部过形态检（11 条 B() + 8 条机制借用 + 4 条改绑位 + 2 条 S04 借用关系之外的常量位）。
            Assert.True(checkedBindings >= 20, "S 段绑定计数异常：" + checkedBindings);
        }

        [Fact]
        public void TrueBodyMapping_SBoss_NeverBindsEmpowerRows()
        {
            // ② 铁律：empower 载荷在 `empower.attack_payload` 里，`payloads` 是空的；怪物侧账本键不成立 ⇒ 零效果。
            foreach (string soul in SortedSBosses())
            {
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                foreach (TrueBodyInputBinding b in AllBindings(map))
                {
                    if (string.IsNullOrEmpty(b.SkillId)) continue;
                    Assert.False(BorrowedRowProbe.IsEmpower(b.SkillId),
                        soul + " 的绑定 " + b.SkillId + " 是 empower 技（真身怪物侧天然无效，必须改绑）");
                }
            }
        }

        [Fact]
        public void TrueBodyMapping_SBoss_MechanicBorrowsCarryDamagePayload()
        {
            // ③ 铁律：机制位的借用行必须有 damage 块（纯 buff 行借来 = 机制伤害恒 0）。
            int borrows = 0;
            foreach (string soul in SortedSBosses())
            {
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                foreach (TrueBodyInputBinding b in AllBindings(map))
                {
                    if (!b.IsMechanic || string.IsNullOrEmpty(b.SkillId)) continue;
                    if (b.SkillId == "W10_A03") continue; // S04 冰晶弹幕借豁免行（CSV 保留，非 S 系）
                    Assert.True(BorrowedRowProbe.HasDamagePayload(b.SkillId),
                        soul + " 的机制借用行 " + b.SkillId + " 没有 damage 块（借了等于零伤害）");
                    borrows++;
                }
            }
            // 14 = S01 齐射 1 / S02 根刺 1 / S03 毒雾 1 / S05 新星+光束 2 / S06 穿刺+酸液 2 / S07 天降 1
            // + S08 六招 6（冰晶弹幕借 W10_A03 不计）。
            Assert.Equal(14, borrows);
        }

        [Fact]
        public void MechanismBorrowConstants_NeverPointAtEmpowerOrNonDamageRows()
        {
            // 同一铁律覆盖「档内常量」这一路（BossMechanicRuntime 自己 TryGetPlan 的借用）：
            // 这里列全六张档的借用常量；漏改一处就会在运行时才报「伤害载体未解析」。
            var borrows = new List<(string Owner, string Id)>
            {
                ("QueenSkillRules.PierceBorrowSkillId", QueenSkillRules.PierceBorrowSkillId),
                ("QueenSkillRules.SpitBorrowSkillId", QueenSkillRules.SpitBorrowSkillId),
                ("RootBarrageRules.BorrowSkillId", RootBarrageRules.BorrowSkillId),
                ("VanillaAoeCloudRules.BorrowSkillId", VanillaAoeCloudRules.BorrowSkillId),
                ("VanillaBeamRules.BorrowSkillId", VanillaBeamRules.BorrowSkillId),
                ("VanillaNovaRules.BorrowSkillId", VanillaNovaRules.BorrowSkillId),
                ("FrozenKingSkillRules.WhirlBorrowSkillId", FrozenKingSkillRules.WhirlBorrowSkillId),
                ("FrozenKingSkillRules.PunchBorrowSkillId", FrozenKingSkillRules.PunchBorrowSkillId),
                ("FrozenKingSkillRules.FlurryBorrowSkillId", FrozenKingSkillRules.FlurryBorrowSkillId),
                ("FrozenKingSkillRules.RushBorrowSkillId", FrozenKingSkillRules.RushBorrowSkillId),
                ("FrozenKingSkillRules.SweepBorrowSkillId", FrozenKingSkillRules.SweepBorrowSkillId),
                ("FrozenKingSkillRules.SpikeBorrowSkillId", FrozenKingSkillRules.SpikeBorrowSkillId),
                ("FrozenKingSkillRules.ChainSlamSkillId", FrozenKingSkillRules.ChainSlamSkillId),
                ("BossMechanicRules.S05_obstacle", BossMechanicRules.MeteorProfileFor("S05_obstacle").BorrowSkillId),
                ("BossMechanicRules.S07_obstacle", BossMechanicRules.MeteorProfileFor("S07_obstacle").BorrowSkillId),
            };

            foreach (var (owner, id) in borrows)
            {
                Assert.False(string.IsNullOrEmpty(id), owner + " 借行为空");
                Assert.Matches("^S0[1-8]_A0[1-9]a$", id);
                Assert.True(BorrowedRowProbe.IsLibraryId(id), owner + " 的借行 " + id + " 不在内置库");
                Assert.False(BorrowedRowProbe.IsEmpower(id), owner + " 借了 empower 行（无 payloads 块）：" + id);
                Assert.True(BorrowedRowProbe.HasDamagePayload(id), owner + " 的借行没有 damage 块：" + id);
            }
        }

        [Fact]
        public void ReassignedActionNameRegistry_MatchesActualBindings()
        {
            // 改绑登记表（`SBossReassignedActionName`）是「避开 empower 的改动清单」的可机读形态：
            // 每个键都必须真的落在对应武魂的绑定上，且登记名等于该绑定的动作名 —— 防「表里写了、映射没改」。
            var expected = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "S01|S01_A02a", "雷角冲撞" },
                { "S02|S02_A02a", "森林领域" },
                { "S05|S05_A08a", "灼烧" },
                { "S07|S07_A08a", "青焰吐息" },
            };

            foreach (var kv in expected)
            {
                string soul = kv.Key.Substring(0, 3);
                string skillId = kv.Key.Substring(4);
                Assert.Equal(kv.Value, TrueBodyInputRules.SBossReassignedActionName(soul, skillId));

                bool found = false;
                foreach (TrueBodyInputBinding b in AllBindings(TrueBodyInputRules.MappingFor(soul)))
                {
                    // 只比**非机制位**：同一行走廊可以被机制位同时借用（S05 右键与槽 1/槽 3 都指 `S05_A08a`），
                    // 机制位的动作名是机制自己的名字（火焰新星/火焰光束），不参与真身叫法登记。
                    if (b.IsMechanic) continue;
                    if (!string.Equals(b.SkillId, skillId, StringComparison.Ordinal)) continue;
                    Assert.Equal(kv.Value, b.ActionName);
                    found = true;
                }
                Assert.True(found, soul + " 的映射里找不到登记为改绑位的 " + skillId);
            }
        }

        // ---------- helpers ----------

        private static IEnumerable<string> SortedSBosses()
        {
            var souls = new List<string>();
            foreach (string s in TrueBodyInputRules.MappedSouls)
            {
                if (s.StartsWith("S", StringComparison.Ordinal)) souls.Add(s);
            }
            souls.Sort(StringComparer.Ordinal);
            return souls;
        }

        private static IEnumerable<TrueBodyInputBinding> AllBindings(TrueBodyInputMap map)
        {
            Assert.NotNull(map);
            yield return map.Left;
            yield return map.Right;
            for (int i = 0; i < map.Slots.Length; i++) yield return map.Slots[i];
        }
    }
}
