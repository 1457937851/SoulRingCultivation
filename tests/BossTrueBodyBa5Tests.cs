using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// BA5 · ★开门＋(魂,键) 拆门离线锁（规格 v1.1 §2.1.1/2.1.2/2.3＋§6.1 OB-01~05/20）。
    /// <para>真源：`spec-boss-truebody-v1.1.md` §2.1.1（拆门最小改法）／§2.3（保留机制位零改动）／
    /// `decision-supplement-n1n2.md` K-B1（Boss 槽键不全废）／K-B13（保留清单定稿 8 条）。</para>
    /// <para>锁六块：① OB-01 RetiresKey 真值表（兽全退役除左键/Boss 保留清单 false 其余 true/中键恒 true）；
    /// ② OB-02 BossRetainedMechanicKeys 表快照（K-B13 逐魂逐槽 8 条＋机制键名单源映射表）；
    /// ③ OB-03 保留 Boss 槽键路由 CastMonsterMechanic（行为＋源码＋变异「守卫吞保留键」）；
    /// ④ OB-04 退役键/中键 no-op 零消耗（守卫先于一切消耗点＋变异）；
    /// ⑤ OB-05 ★兽侧反向守卫（兽 AppliesTo 22 true/兽池 55 锁在位/兽 RetiresKey 不变/兽 HUD 单行）；
    /// ⑥ OB-20 保留机制位本体零改动（CastMonsterMechanic 分派链/机制表 29/映射不动）＋Boss rotation disabled。</para>
    /// <para>反转 5 把与同步锁在各自既有文件（B3Wiring/HudSlotRules/TemplateRules/FlagsProbe/GroundslamAoe），
    /// 本文件不重复；GroundslamAoe aoe_nova 行 BA3 已反转（本批实跑核实绿）。</para>
    /// </summary>
    public sealed class BossTrueBodyBa5Tests
    {
        private static readonly string[] SBosses = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };

        /// <summary>K-B13 定稿保留清单快照（魂,槽,机制键）——测试侧期望值字面量（快照锁的本职）。</summary>
        private static readonly (string soul, int slot, string key)[] RetainedExpected =
        {
            ("S02", 1, "S02_summon"),
            ("S03", 1, "S03_summon"),
            ("S03", 2, "S03_mixsummon"),
            ("S06", 2, "S06_summon"),
            ("S06", 3, "S06_teleport"),
            ("S07", 1, "S07_obstacle"),
            ("S07", 3, "S07_meteor"),
            ("S08", 3, "S08_summon"),
        };

        private const string SkillGuardLiteral =
            "if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;";
        private const string AttackGateFragment =
            "&& MonsterAttackTemplateRules.RetiresKey(soul.SoulId, key)) return false;";
        private const string MechanicBranchLiteral = "if (binding != null && binding.Value.IsMechanic)";

        // ============================================================================================
        // ① OB-01 · RetiresKey 真值表
        // ============================================================================================

        [Theory]
        // —— Boss 保留槽键（K-B13 清单）⇒ false（不退役，照旧走机制位）——
        [InlineData("S02", 1, false)]   // 召根
        [InlineData("S03", 1, false)]   // 召软泥
        [InlineData("S03", 2, false)]   // 混召
        [InlineData("S06", 2, false)]   // 召虫
        [InlineData("S06", 3, false)]   // 闪烁
        [InlineData("S07", 1, false)]   // 陨石雨（含友方灰烬）
        [InlineData("S07", 3, false)]   // 陨石天降（CD300s）
        [InlineData("S08", 3, false)]   // 召触手
        // —— Boss 退役机制槽键 ⇒ true（no-op）——
        [InlineData("S01", 1, true)]    // S01_volley 雷电齐射
        [InlineData("S02", 3, true)]    // S02_volley 根刺投射
        [InlineData("S04", 1, true)]    // S04_volley 冰晶弹幕
        [InlineData("S04", 3, true)]    // S04_obstacle 冰锥
        [InlineData("S04", 4, true)]    // S04_roar 龙吼（K-B9 废）
        [InlineData("S05", 1, true)]    // S05_nova
        [InlineData("S05", 2, true)]    // S05_obstacle
        [InlineData("S05", 3, true)]    // S05_volley
        [InlineData("S06", 4, true)]    // S06_pierce
        [InlineData("S06", 5, true)]    // S06_volley 酸液（K-B10 关闭移左键）
        [InlineData("S08", 1, true)]    // S08_whirl
        [InlineData("S08", 2, true)]    // S08_spikerain
        [InlineData("S08", 4, true)]    // S08_punch
        [InlineData("S08", 5, true)]    // S08_flurry
        [InlineData("S08", 6, true)]    // S08_rush（K-B4 删）
        // —— Boss 退役 CSV 行槽键/缺口位 ⇒ true ——
        [InlineData("S01", 2, true)]    // 雷域（CSV 行）
        [InlineData("S01", 3, true)]    // 缺口
        [InlineData("S02", 2, true)]    // 森林领域（CSV 行）
        [InlineData("S03", 3, true)]    // 缺口
        [InlineData("S04", 2, true)]    // 霜翼俯冲（CSV 行）
        [InlineData("S07", 2, true)]    // 龙尾扫（CSV 行）
        public void OB01_RetiresKey_BossSlotTruth(string soulId, int slot, bool expected)
        {
            Assert.Equal(expected, MonsterAttackTemplateRules.RetiresKey(soulId, slot));
        }

        [Fact]
        public void OB01_RetiresKey_AllBosses_ExhaustiveSlotsAndMouseKeys()
        {
            foreach (string soul in SBosses)
            {
                // 左键恒不退役（轮播）；中键恒退役（K-B13 中键全 Boss 无机制保留）
                Assert.False(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.LeftKey),
                    soul + " 左键必须走轮播");
                Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.HeavyKey),
                    soul + " 中键必须退役（含今天绑机制的 S02/S03/S08）");
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                {
                    bool retained = false;
                    foreach (var r in RetainedExpected)
                        if (r.soul == soul && r.slot == slot) retained = true;
                    Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, slot) == !retained,
                        soul + " 槽" + slot + " 退役结论必须与 K-B13 清单逐字一致");
                }
            }
        }

        [Fact]
        public void OB01_RetiresKey_BeastSide_AllKeysExceptLeftRetired()
        {
            // 兽波终态逐字一致：除左键外所有键恒 true（零行为变）
            foreach (string soul in MappedBeasts())
            {
                Assert.False(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.LeftKey));
                Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.HeavyKey));
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                    Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, slot),
                        soul + " 兽槽" + slot + " 必须退役（兽波终态）");
            }
        }

        [Fact]
        public void OB01_RetiresKey_NonBossNonBeastAndDegenerateInputs_TotalPredicate()
        {
            // 器/辅助/未知魂：谓词全定义（宿主只在 template=true 时消费，这里钉口径防第二套解释）
            foreach (string soul in new[] { "W01", "W07", "BXX", "s02", "b01", "", "   ", null })
            {
                Assert.False(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.LeftKey));
                Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.HeavyKey));
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                    Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, slot));
            }
            // 越界键一律 true（防御；左/中键常量除外）
            foreach (int key in new[] { 0, 7, -3, int.MinValue, int.MaxValue })
                Assert.True(MonsterAttackTemplateRules.RetiresKey("S02", key));
        }

        [Fact]
        public void OB01_Mutant_RetainedJudgedRetired_RetiredJudgedPassed_MiddlePassed_ContradictTrueRule()
        {
            // 变异①：保留键误判退役（Boss 分支恒 true）⇒ 召根被吞，与真规则相反
            Func<string, int, bool> mutantAllRetired = (soul, key) =>
                key == MonsterAttackTimingRules.LeftKey ? false : true;
            Assert.False(MonsterAttackTemplateRules.RetiresKey("S02", 1));
            Assert.True(mutantAllRetired("S02", 1));
            Assert.NotEqual(MonsterAttackTemplateRules.RetiresKey("S02", 1), mutantAllRetired("S02", 1));

            // 变异②：退役键仍放行（Boss 分支恒 false）⇒ S01_volley 仍触发，与真规则相反
            Func<string, int, bool> mutantAllPassed = (soul, key) => false;
            Assert.True(MonsterAttackTemplateRules.RetiresKey("S01", 1));
            Assert.False(mutantAllPassed("S01", 1));
            Assert.NotEqual(MonsterAttackTemplateRules.RetiresKey("S01", 1), mutantAllPassed("S01", 1));

            // 变异③：中键仍触发（HeavyKey 判 false）⇒ 与真规则相反
            Func<string, int, bool> mutantMiddlePassed = (soul, key) =>
                key == MonsterAttackTimingRules.HeavyKey ? false : MonsterAttackTemplateRules.RetiresKey(soul, key);
            Assert.True(MonsterAttackTemplateRules.RetiresKey("S02", MonsterAttackTimingRules.HeavyKey));
            Assert.False(mutantMiddlePassed("S02", MonsterAttackTimingRules.HeavyKey));
        }

        // ============================================================================================
        // ② OB-02 · BossRetainedMechanicKeys 表快照（K-B13 逐魂逐槽）
        // ============================================================================================

        [Fact]
        public void OB02_TableSnapshot_EightEntries_PerSoulPerSlot_KeysFromMappingSingleSource()
        {
            Assert.Equal(8, BossRetainedMechanicKeys.Count);
            Assert.Equal(RetainedExpected.Length, BossRetainedMechanicKeys.Entries.Count);
            for (int i = 0; i < RetainedExpected.Length; i++)
            {
                var e = BossRetainedMechanicKeys.Entries[i];
                Assert.Equal(RetainedExpected[i].soul, e.Soul);
                Assert.Equal(RetainedExpected[i].slot, e.Slot);
                // 机制键名单源映射表（本表不抄字面量）：解析值 == 期望键名 == SlotMechanicKey
                Assert.Equal(RetainedExpected[i].key, BossRetainedMechanicKeys.MechanicKeyFor(e.Soul, e.Slot));
                Assert.Equal(RetainedExpected[i].key, TrueBodyInputRules.SlotMechanicKey(e.Soul, e.Slot));
                // 保留槽必须真是机制位（否则路由到不了 CastMonsterMechanic）
                var binding = TrueBodyInputRules.SlotBinding(e.Soul, e.Slot);
                Assert.NotNull(binding);
                Assert.True(binding.Value.IsMechanic, e.Soul + " 槽" + e.Slot + " 必须是机制位");
            }
        }

        [Fact]
        public void OB02_RetainedSlotsFor_PerSoulSnapshot_AndNegatives()
        {
            Assert.Empty(BossRetainedMechanicKeys.RetainedSlotsFor("S01"));
            Assert.Equal(new[] { 1 }, BossRetainedMechanicKeys.RetainedSlotsFor("S02"));
            Assert.Equal(new[] { 1, 2 }, BossRetainedMechanicKeys.RetainedSlotsFor("S03"));
            Assert.Empty(BossRetainedMechanicKeys.RetainedSlotsFor("S04"));   // Y 飞行＋拍翼被动不占机制键
            Assert.Empty(BossRetainedMechanicKeys.RetainedSlotsFor("S05"));
            Assert.Equal(new[] { 2, 3 }, BossRetainedMechanicKeys.RetainedSlotsFor("S06"));
            Assert.Equal(new[] { 1, 3 }, BossRetainedMechanicKeys.RetainedSlotsFor("S07"));
            Assert.Equal(new[] { 3 }, BossRetainedMechanicKeys.RetainedSlotsFor("S08"));

            // 负例：明确被废/关闭的键不在清单（K-B9 龙吼/K-B10 酸液/K-B4 冲撞）＋兽/器/空/越界/小写
            Assert.False(BossRetainedMechanicKeys.IsRetained("S04", 4));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S06", 5));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S08", 6));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S01", 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S05", 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained("B01", 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained("W01", 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained(null, 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained("", 1));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S02", 0));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S02", 7));
            Assert.False(BossRetainedMechanicKeys.IsRetained("s02", 1));   // 大小写敏感（口径单源）
            Assert.Null(BossRetainedMechanicKeys.MechanicKeyFor("S06", 5));
            Assert.Null(BossRetainedMechanicKeys.MechanicKeyFor("B01", 1));
        }

        [Fact]
        public void OB02_SourceLock_CoreTable_EightEntries_PureCore_AndDropEntryMutationCaught()
        {
            string core = ReadCode("src/Core/BossRetainedMechanicKeys.cs");
            Assert.True(RetainedTableSourceInvariant(core), "K-B13 清单 8 条字面量必须在 Core 表单源");
            Assert.DoesNotContain("using UnityEngine", core);
            Assert.DoesNotContain("using BepInEx", core);
            Assert.DoesNotContain("catch (", core);
            // 机制键名不抄第二份字面量（单源映射表）：表文件里不得出现机制键名字面量
            Assert.DoesNotContain("\"S02_summon\"", core);
            Assert.DoesNotContain("\"S08_summon\"", core);

            // 变异：少一保留键（删 S02 槽1 条目）⇒ 快照源码锁必红
            string mutated = core.Replace("new BossRetainedMechanicKey(\"S02\", 1),", "");
            Assert.NotEqual(core, mutated);
            Assert.False(RetainedTableSourceInvariant(mutated));
        }

        private static bool RetainedTableSourceInvariant(string core)
        {
            foreach (var r in RetainedExpected)
            {
                string literal = "new BossRetainedMechanicKey(\"" + r.soul + "\", " + r.slot + ")";
                if (!core.Contains(literal)) return false;
            }
            return true;
        }

        // ============================================================================================
        // ③ OB-03 · 保留 Boss 槽键路由 CastMonsterMechanic（行为＋源码）
        // ============================================================================================

        [Fact]
        public void OB03_RetainedKeys_ReachMechanicRouting_BehaviorAndSource()
        {
            // 行为：8 个保留键 RetiresKey=false ∧ 槽绑定是机制位 ∧ 键名吻合 ⇒ 守卫放行后必落机制路由
            foreach (var r in RetainedExpected)
            {
                Assert.False(MonsterAttackTemplateRules.RetiresKey(r.soul, r.slot),
                    r.soul + " 槽" + r.slot + " 保留键被吞（RetiresKey 误判退役）");
                var binding = TrueBodyInputRules.SlotBinding(r.soul, r.slot);
                Assert.NotNull(binding);
                Assert.True(binding.Value.IsMechanic);
                Assert.Equal(r.key, binding.Value.MechanicKey);
            }

            // 源码：CastMonsterSkill 守卫（template ∧ RetiresKey）在机制路由之前，机制路由原句仍在
            string input = ReadCode("src/TrueBodyInput.cs");
            string skill = SourceLockKit.ExtractMethodBody(input,
                "public static bool CastMonsterSkill(Player player, SoulState soul, int slot)");
            Assert.True(SkillGuardRoutingInvariant(skill), "保留键必须能到达 CastMonsterMechanic（守卫条件化且在机制路由前）");

            // 源码：CastMonsterAttack 退役门在机制优先分支之前（保留键过门后机制仍优先）
            string attack = SourceLockKit.ExtractMethodBody(input,
                "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,");
            Assert.True(AttackGateBeforeMechanicInvariant(attack), "退役门必须在机制优先分支之前");

            // 变异：守卫退回无条件 template（保留键被吞）⇒ 路由不变量必红
            string mutated = skill.Replace(SkillGuardLiteral, "if (template) return false;");
            Assert.NotEqual(skill, mutated);
            Assert.False(SkillGuardRoutingInvariant(mutated));
        }

        private static bool SkillGuardRoutingInvariant(string skillBody)
        {
            int guard = skillBody.IndexOf(SkillGuardLiteral, StringComparison.Ordinal);
            int mechanic = skillBody.IndexOf(MechanicBranchLiteral, StringComparison.Ordinal);
            int call = skillBody.IndexOf("return CastMonsterMechanic(player, soul, slot, binding.Value);", StringComparison.Ordinal);
            return guard >= 0 && mechanic > guard && call > mechanic;
        }

        private static bool AttackGateBeforeMechanicInvariant(string attackBody)
        {
            int gate = attackBody.IndexOf(AttackGateFragment, StringComparison.Ordinal);
            int mechanic = attackBody.IndexOf(MechanicBranchLiteral, StringComparison.Ordinal);
            return gate >= 0 && mechanic > gate;
        }

        // ============================================================================================
        // ④ OB-04 · 退役键/中键 no-op 零消耗（守卫先于一切消耗点）
        // ============================================================================================

        [Fact]
        public void OB04_RetiredKeysAndMiddle_NoOpZeroCost_GuardsBeforeAnyConsumption()
        {
            string input = ReadCode("src/TrueBodyInput.cs");

            // CastMonsterSkill：守卫先于提示/机制路由/旧路径调用（退役键无任何提示与消耗）
            string skill = SourceLockKit.ExtractMethodBody(input,
                "public static bool CastMonsterSkill(Player player, SoulState soul, int slot)");
            Assert.True(SkillNoCostInvariant(skill), "退役槽键守卫必须先于 ShowMsg/机制路由/CastMonsterAttack");

            // CastMonsterAttack：退役门先于机制优先/耐力/CD/Execute/提示（中键绑机制也不触发）
            string attack = SourceLockKit.ExtractMethodBody(input,
                "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,");
            Assert.True(AttackNoCostInvariant(attack), "退役门必须先于机制优先与一切消耗点");

            // 变异 A：删 CastMonsterAttack 退役门 ⇒ 必红（中键机制仍触发）
            int gateAt = attack.IndexOf(AttackGateFragment, StringComparison.Ordinal);
            Assert.True(gateAt >= 0);
            // 整段守卫两行一起删（从 if 开头到 return false; 结尾）
            int gateStart = attack.LastIndexOf("if (UseTemplateAttacks", gateAt, StringComparison.Ordinal);
            int gateEnd = gateAt + AttackGateFragment.Length;
            string removed = attack.Remove(gateStart, gateEnd - gateStart);
            Assert.False(AttackNoCostInvariant(removed));

            // 变异 B：守卫挪到机制优先之后 ⇒ 必红（退役中键先走机制位）
            string guardText = attack.Substring(gateStart, gateEnd - gateStart);
            string without = attack.Remove(gateStart, gateEnd - gateStart);
            int mechanicAt2 = without.IndexOf(MechanicBranchLiteral, StringComparison.Ordinal);
            int mechanicOpen2 = SourceLockKit.IndexOfCodeBrace(without, mechanicAt2);
            int mechanicClose2 = SourceLockKit.FindMatchingBrace(without, mechanicOpen2);
            string moved = without.Insert(mechanicClose2 + 1, "\n            " + guardText);
            Assert.False(AttackNoCostInvariant(moved));
        }

        private static bool SkillNoCostInvariant(string skillBody)
        {
            int guard = skillBody.IndexOf(SkillGuardLiteral, StringComparison.Ordinal);
            if (guard < 0) return false;
            int msg = skillBody.IndexOf("DouluoPlugin.ShowMsg(", StringComparison.Ordinal);
            int mechanic = skillBody.IndexOf(MechanicBranchLiteral, StringComparison.Ordinal);
            int attack = skillBody.IndexOf("return CastMonsterAttack(player, soul, slot, 0f, binding, costStamina: false);", StringComparison.Ordinal);
            return msg > guard && mechanic > guard && attack > guard;
        }

        private static bool AttackNoCostInvariant(string attackBody)
        {
            int gate = attackBody.IndexOf(AttackGateFragment, StringComparison.Ordinal);
            if (gate < 0) return false;
            int mechanic = attackBody.IndexOf(MechanicBranchLiteral, StringComparison.Ordinal);
            int stamina = attackBody.IndexOf("player.UseStamina(AttackStaminaCost)", StringComparison.Ordinal);
            int cd = attackBody.IndexOf("s_cdUntil[key] = Time.time", StringComparison.Ordinal);
            int execute = attackBody.IndexOf("SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx)", StringComparison.Ordinal);
            int msg = attackBody.IndexOf("DouluoPlugin.ShowMsg(", StringComparison.Ordinal);
            return mechanic > gate && stamina > gate && cd > gate && execute > gate && msg > gate;
        }

        // ============================================================================================
        // ⑤ OB-05 · ★兽侧反向守卫（兽波已发布 1.1.1，任何兽侧行为变＝阻断级）
        // ============================================================================================

        [Fact]
        public void OB05_BeastSide_AppliesTo22True_RetiresKeyUnchanged_Pool55LocksInPlace_HudSingleLine()
        {
            // ⑴ 兽 AppliesTo 22 true（名单＝映射表 B 段，与兽波终态一致）＋黑名单 6 只仍 false
            var beasts = MappedBeasts();
            Assert.Equal(22, beasts.Count);
            foreach (string soul in beasts)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul), soul + " 兽侧 AppliesTo 被误改");
            foreach (string soul in new[] { "B09", "B12", "B13", "B21", "B22", "B24" })
                Assert.False(MonsterAttackTemplateRules.AppliesTo(soul), soul + " 黑名单兽不得进池门");

            // ⑵ 兽 RetiresKey 不变（除左键外全退役＝兽波终态）
            foreach (string soul in beasts)
            {
                Assert.False(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.LeftKey));
                Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, MonsterAttackTimingRules.HeavyKey));
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                    Assert.True(MonsterAttackTemplateRules.RetiresKey(soul, slot));
            }

            // ⑶ 兽池 57：行为锁在位（O-12 主快照＋五把变异锁＋CnName 全池规模锁，防被删/放宽）
            //    —— B17 缺口补（2026-12-20）：B17 按 TrollFrost 实际池订正 3→5（投掷剥离后保留）⇒ 兽池 55→57；
            //    此处只同步字面量（仍 `Assert.Contains` 逐条硬锁），非放宽。
            string poolTests = ReadRaw("tests/BeastAttackPoolFilterRulesTests.cs");
            Assert.Contains("Assert.Equal(57, kept);", poolTests);
            Assert.Contains("Assert.Equal(57, expectedSum);", poolTests);
            Assert.Contains("Assert.Equal(59, CountKept(mutant));", poolTests);
            Assert.Contains("Assert.Equal(61, CountKept(mutant));", poolTests);
            Assert.Contains("Assert.Equal(53, CountKept(mutant));", poolTests);
            string cnTests = ReadRaw("tests/MonsterAttackCnNameRulesTests.cs");
            Assert.Contains("全池规模锁_21只兽57条招名", cnTests);
            Assert.Contains("Assert.Equal(57, PoolAttacks.Length);", cnTests);

            // ⑷ 兽 HUD 单行轮播字面量不动（B9 兽侧分支；Boss 第三形态归 BA8）
            string hud = ReadCode("src/DouluoHud.cs");
            Assert.Contains("bool beastCarousel = TrueBodyInput.IsActive && carouselPool != null;", hud);
            Assert.Contains("HudBeastCarouselRules.FormatLine(TrueBodyInput.ComboNextIndex, carouselPool.Count)", hud);
            Assert.Contains("i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length", hud);

            // ⑸ AppliesTo 源码门仍在（Classify 挡黑名单/器辅助 ∧ 映射非空）——变异去 Classify 门 ⇒ 必红
            string core = ReadCode("src/Core/MonsterAttackTemplate.cs");
            Assert.True(AppliesToSourceGateInvariant(core), "AppliesTo 两道判据（Classify ∧ 映射）缺一不可");
            string mutated = core.Replace(
                "if (kind != WuhunArchetype.Beast && kind != WuhunArchetype.Boss) return false;", "");
            Assert.NotEqual(core, mutated);
            Assert.False(AppliesToSourceGateInvariant(mutated));
        }

        private static bool AppliesToSourceGateInvariant(string core)
        {
            return core.Contains("if (kind != WuhunArchetype.Beast && kind != WuhunArchetype.Boss) return false;")
                && core.Contains("return TrueBodyInputRules.MappingFor(id) != null;");
        }

        // ============================================================================================
        // ⑥ OB-20 · 保留机制位本体零改动（BA5 面：分派链/机制表/映射不动）＋Boss rotation disabled
        // ============================================================================================

        [Fact]
        public void OB20_MechanicDispatchChain_Untouched_ByBA5()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string mechanic = SourceLockKit.ExtractMethodBody(input,
                "private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)");
            Assert.True(MechanicBodyInvariant(mechanic), "机制分派链（CD/借行/分派/演出/广播）一行不动");

            // 机制表 29 条逐只（映射不动 ⇒ 与 O17/TrueBodyInputMechanicTests 同口径）
            var expected = new Dictionary<string, int>
            {
                { "S01", 1 }, { "S02", 3 }, { "S03", 4 }, { "S04", 4 },
                { "S05", 3 }, { "S06", 5 }, { "S07", 2 }, { "S08", 7 },
            };
            int total = 0;
            foreach (string soul in SBosses)
            {
                int n = BossMechanicRules.MechanicFor(soul).Count;
                Assert.Equal(expected[soul], n);
                total += n;
            }
            Assert.Equal(29, total);

            // 变异：删分派调用（机制位空壳）⇒ 必红
            string mutated = mechanic.Replace(
                "BossMechanicDispatchResult outcome = BossMechanicRuntime.DispatchByKeyDetailed(",
                "BossMechanicDispatchResult outcome = default; // (");
            Assert.NotEqual(mechanic, mutated);
            Assert.False(MechanicBodyInvariant(mutated));
        }

        private static bool MechanicBodyInvariant(string mechanicBody)
        {
            return mechanicBody.Contains("if (RemainingCd(key) > 0f)")
                && mechanicBody.Contains("SkillPrimitiveRunner.TryGetPlan(binding.SkillId, out volleyPlan)")
                && mechanicBody.Contains("BossMechanicRules.TryGetSpec(soul.SoulId, binding.MechanicKey, out spec)")
                && mechanicBody.Contains("BossMechanicRules.CommitsCooldownBeforeDispatch(spec.Kind)")
                && mechanicBody.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)")
                && mechanicBody.Contains("BossMechanicDispatchResult outcome = BossMechanicRuntime.DispatchByKeyDetailed(")
                && mechanicBody.Contains("player, soul, binding.MechanicKey, volleyPlan);")
                && mechanicBody.Contains("TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey, TrueFormCastAnimRules.MechanicFallbackSeconds);")
                && mechanicBody.Contains("CoopSyncManager.SendTrueBodyCastVisual(player, key);");
        }

        [Fact]
        public void OB_RotationDisabled_BossAlsoStopped_SourceAndBehavior()
        {
            // 行为：全 8 只 Boss 进池门 ⇒ 上升沿轮播守卫对 Boss 生效（停用）
            foreach (string soul in SBosses)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul));

            // 源码：守卫字面量保留，位置在抑窗守卫之后、SetTrigger 之前
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string update = SourceLockKit.ExtractMethodBody(anim, "private void Update()");
            int rotation = update.IndexOf("_anim.SetTrigger(_validAttackTriggers[idx]);", StringComparison.Ordinal);
            int gate = update.IndexOf("!RotationSuppressed()", StringComparison.Ordinal);
            int templateGuard = update.IndexOf("!MonsterAttackTemplateRules.AppliesTo(SoulId)", StringComparison.Ordinal);
            Assert.True(rotation >= 0 && gate >= 0 && gate < rotation && templateGuard > gate && templateGuard < rotation,
                "Boss rotation disabled：模板魂停用守卫必须在抑窗后、trigger 前（字面量保留随 AppliesTo 覆盖 Boss）");

            // 变异：去模板魂停用守卫（Boss/兽上升沿轮播复活）⇒ 必红
            string mutated = update.Replace("&& !MonsterAttackTemplateRules.AppliesTo(SoulId)", "");
            Assert.NotEqual(update, mutated);
            int rotation2 = mutated.IndexOf("_anim.SetTrigger(_validAttackTriggers[idx]);", StringComparison.Ordinal);
            int gate2 = mutated.IndexOf("!RotationSuppressed()", StringComparison.Ordinal);
            int templateGuard2 = mutated.IndexOf("!MonsterAttackTemplateRules.AppliesTo(SoulId)", StringComparison.Ordinal);
            Assert.False(rotation2 >= 0 && gate2 >= 0 && gate2 < rotation2 && templateGuard2 > gate2 && templateGuard2 < rotation2);
        }

        [Fact]
        public void OB_TwoPredicates_NotConflated_PoolGateAndRetireGateIndependent()
        {
            // 拆门不得混用：Boss 进池门（AppliesTo=true）但退役槽键仍 no-op（RetiresKey=true）；
            // 兽同样进池门且槽键全退役。两道门各自独立回答。
            Assert.True(MonsterAttackTemplateRules.AppliesTo("S01"));
            Assert.True(MonsterAttackTemplateRules.RetiresKey("S01", 1));
            Assert.True(MonsterAttackTemplateRules.AppliesTo("S02"));
            Assert.False(MonsterAttackTemplateRules.RetiresKey("S02", 1));
            Assert.True(MonsterAttackTemplateRules.RetiresKey("S02", MonsterAttackTimingRules.HeavyKey));
            Assert.True(MonsterAttackTemplateRules.AppliesTo("B01"));
            Assert.True(MonsterAttackTemplateRules.RetiresKey("B01", 1));
            Assert.False(MonsterAttackTemplateRules.RetiresKey("B01", MonsterAttackTimingRules.LeftKey));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static List<string> MappedBeasts()
        {
            var beasts = new List<string>();
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (soul != null && soul.StartsWith("B", StringComparison.Ordinal)) beasts.Add(soul);
            }
            return beasts;
        }

        private static string ReadCode(string relPath)
        {
            return SourceLockKit.StripComments(ReadRaw(relPath)).Replace("\r\n", "\n");
        }

        private static string ReadRaw(string relPath)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}