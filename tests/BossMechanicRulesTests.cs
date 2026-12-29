using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-04 切片 S1：Boss 机制垄断真源表契约。
    // 锁 8 Boss（S01..S08）各 ≥1 维垄断、§P4 逐行对表、机制类型/参数、
    // 普通兽无垄断、MechanicKey 规格（TrueBodyInputBinding 可空挂接）、纯函数钳制。
    public sealed class BossMechanicRulesTests
    {
        // ============================================================================================
        // 1. 8 Boss 各 ≥1 维垄断 + §P4 逐行对表
        // ============================================================================================

        [Fact]
        public void BossSouls_AreExactlyS01ToS08()
        {
            string[] expected = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };
            Assert.Equal(expected.OrderBy(x => x), BossMechanicRules.BossSouls.OrderBy(x => x));
        }

        [Theory]
        [InlineData("S01")]
        [InlineData("S02")]
        [InlineData("S03")]
        [InlineData("S04")]
        [InlineData("S05")]
        [InlineData("S06")]
        [InlineData("S07")]
        [InlineData("S08")]
        public void EveryBoss_HasAtLeastOneMonopolyDimension(string soulId)
        {
            Assert.True(BossMechanicRules.HasMonopoly(soulId));
            Assert.NotEmpty(BossMechanicRules.MechanicFor(soulId));
        }

        [Fact]
        public void S01_ChixueLingLu_VolleyLightningOnly()
        {
            var specs = BossMechanicRules.MechanicFor("S01");
            Assert.Single(specs);
            var s = specs[0];
            Assert.Equal("S01_volley", s.Key);
            Assert.Equal(BossMechanicKind.Volley, s.Kind);
            Assert.Equal(5, s.VolleyCount);
            Assert.Equal(BossMechanicRules.ShakeLight, s.ShakeStrength);
        }

        [Fact]
        public void S02_GushuZhanglao_ObstacleSummonAndSpikeVolley()
        {
            var specs = BossMechanicRules.MechanicFor("S02");
            Assert.Equal(3, specs.Count);
            Assert.Contains(specs, x => x.Key == "S02_obstacle" && x.Kind == BossMechanicKind.Obstacle);
            // 尘平衡裁决 B1：召根上限放宽到原版 15（吃常量单源，G3）
            Assert.Contains(specs, x => x.Key == "S02_summon" && x.Kind == BossMechanicKind.Summon
                && x.SummonCap == BossMechanicRules.ElderRootSpawnPerCastCount);
            // P0 片 3：槽3 根刺投射（扇形穿刺尖刺连发，5 发）
            Assert.Contains(specs, x => x.Key == "S02_volley" && x.Kind == BossMechanicKind.Volley && x.VolleyCount == 5);
        }

        [Fact]
        public void S03_XieguEling_SummonZoneAndM14VanillaAlignment()
        {
            var specs = BossMechanicRules.MechanicFor("S03");
            // m14 S03 波：+骷髅混合召（Summon）与 +毒云（Volley 原版 bonemass_aoe 载体直放）
            Assert.Equal(4, specs.Count);
            Assert.Contains(specs, x => x.Key == "S03_summon" && x.Kind == BossMechanicKind.Summon && x.SummonCap == 3);
            Assert.Contains(specs, x => x.Key == "S03_zone" && x.Kind == BossMechanicKind.Zone);
            Assert.Contains(specs, x => x.Key == "S03_mixsummon" && x.Kind == BossMechanicKind.Summon
                && x.SummonCap == BossMechanicRules.MixedSummonCap);
            Assert.Contains(specs, x => x.Key == "S03_aoe" && x.Kind == BossMechanicKind.Volley && x.VolleyCount == 1);
        }

        [Fact]
        public void S04_BingshuangLongmu_FlightVolleyObstacle()
        {
            var specs = BossMechanicRules.MechanicFor("S04");
            // m14 片 1：4 = Flight + Volley + Obstacle + 咆哮（原版 dragon_taunt，挂 Shake 载体、不震屏）
            Assert.Equal(4, specs.Count);
            Assert.Contains(specs, x => x.Key == "S04_flight" && x.Kind == BossMechanicKind.Flight);
            Assert.Contains(specs, x => x.Key == "S04_volley" && x.Kind == BossMechanicKind.Volley && x.VolleyCount == 7);
            Assert.Contains(specs, x => x.Key == "S04_obstacle" && x.Kind == BossMechanicKind.Obstacle);
            Assert.Contains(specs, x => x.Key == BossRoarRules.DragonRoarKey
                && x.Kind == BossMechanicKind.Shake
                && x.ShakeStrength == BossMechanicRules.ShakeNone);
        }

        [Fact]
        public void S05_Yagelusi_NovaVolleyAndObstacleNova()
        {
            // m14：槽 1 新增「火焰新星」原版 Aoe 载体直放（Nova），槽 2 陨石新星 / 槽 3 火焰光束原样保留
            var specs = BossMechanicRules.MechanicFor("S05");
            Assert.Equal(3, specs.Count);
            Assert.Contains(specs, x => x.Key == "S05_nova" && x.Kind == BossMechanicKind.Nova
                && x.ShakeStrength == BossMechanicRules.ShakeLight);
            Assert.Contains(specs, x => x.Key == "S05_volley" && x.Kind == BossMechanicKind.Volley && x.VolleyCount == 3);
            Assert.Contains(specs, x => x.Key == "S05_obstacle" && x.Kind == BossMechanicKind.Obstacle
                && x.ShakeStrength == BossMechanicRules.ShakeHeavy);
        }

        [Fact]
        public void S06_Fenghou_SummonZoneAndThreeVanillaAlignedSkills()
        {
            // m14-s06-queen：蜂后原版 7 招对齐后槽 3/4/5 补三招 ⇒ 机制数 2 → 5
            var specs = BossMechanicRules.MechanicFor("S06");
            Assert.Equal(5, specs.Count);
            Assert.Contains(specs, x => x.Key == "S06_summon" && x.Kind == BossMechanicKind.Summon && x.SummonCap == 5);
            Assert.Contains(specs, x => x.Key == "S06_zone" && x.Kind == BossMechanicKind.Zone);

            // 酸液弹幕：Volley 维度（落点数 = 1 个瞄准点；20 连发来自载体档 BurstCount）；屏震留 ShakeNone
            Assert.Contains(specs, x => x.Key == QueenSkillRules.SpitMechanicKey
                                          && x.Kind == BossMechanicKind.Volley
                                          && x.VolleyCount == 1
                                          && x.ShakeStrength == BossMechanicRules.ShakeNone);

            // 闪烁：Teleport 维度，屏震 ShakeNone（位移不出声不震屏）
            Assert.Contains(specs, x => x.Key == QueenSkillRules.TeleportMechanicKey
                                          && x.Kind == BossMechanicKind.Teleport
                                          && x.ShakeStrength == BossMechanicRules.ShakeNone);

            // 穿刺地面：PierceArea 维度，屏震 ShakeNone（原版 prefab 自带双 CamShaker，防两处各震一次）
            Assert.Contains(specs, x => x.Key == QueenSkillRules.PierceMechanicKey
                                          && x.Kind == BossMechanicKind.PierceArea
                                          && x.ShakeStrength == BossMechanicRules.ShakeNone);
        }

        [Fact]
        public void S07_QingyanLongwang_ObstacleMeteorShowerAndMeteorDescent()
        {
            // m8-s07-meteor 片 4：槽 3 新增「陨石天降」传送机制（MeteorDescent），陨石雨 Obstacle 原样保留
            var specs = BossMechanicRules.MechanicFor("S07");
            Assert.Equal(2, specs.Count);
            var shower = specs[0];
            Assert.Equal("S07_obstacle", shower.Key);
            Assert.Equal(BossMechanicKind.Obstacle, shower.Kind);
            Assert.Equal(BossMechanicRules.ShakeHeavy, shower.ShakeStrength);

            var descent = specs[1];
            Assert.Equal("S07_meteor", descent.Key);
            Assert.Equal(BossMechanicKind.MeteorDescent, descent.Kind);
            // 屏震在演出落地帧由控制器直接调 ShakeScreen ⇒ 机制档里留 ShakeNone，防两处各震一次
            Assert.Equal(BossMechanicRules.ShakeNone, descent.ShakeStrength);
        }

        [Fact]
        public void TryGetSpec_FindsByKeyOrFails()
        {
            // 片 4：DispatchByKey 与真身槽 CD 口径共用的单一查找
            BossMechanicSpec spec;
            Assert.True(BossMechanicRules.TryGetSpec("S07", "S07_meteor", out spec));
            Assert.Equal(BossMechanicKind.MeteorDescent, spec.Kind);
            Assert.True(BossMechanicRules.TryGetSpec("S07", "S07_obstacle", out spec));
            Assert.Equal(BossMechanicKind.Obstacle, spec.Kind);
            // 别的武魂的同名/异名键不得被蹭到
            Assert.False(BossMechanicRules.TryGetSpec("S05", "S07_meteor", out spec));
            Assert.False(BossMechanicRules.TryGetSpec("S07", "S05_obstacle", out spec));
            Assert.False(BossMechanicRules.TryGetSpec("S07", "", out spec));
            Assert.False(BossMechanicRules.TryGetSpec("S07", null, out spec));
            Assert.False(BossMechanicRules.TryGetSpec(null, "S07_meteor", out spec));
        }

        [Fact]
        public void CommitsCooldownBeforeDispatch_MeteorDescentAndTeleportWaitForResult()
        {
            // 片 4：陨石天降是两步操作（选点→施放），武装/拒绝都不算施放 ⇒ 必须在分派后才记 CD。
            // m14 微补片 G4（尘裁决）：闪烁是位移技，被拒（太近/未探索/被挡/骑乘/死）不花 CD ⇒ 同样延后记账。
            // 其余机制保持旧行为（先记 CD 再分派，防重入）。
            foreach (BossMechanicKind kind in Enum.GetValues(typeof(BossMechanicKind)))
            {
                // 注意方向：判据名是「在分派**之前**就记 CD」，所以要等结果的两种返回 **false**。
                bool commitsBeforeDispatch = kind != BossMechanicKind.MeteorDescent && kind != BossMechanicKind.Teleport;
                Assert.True(commitsBeforeDispatch == BossMechanicRules.CommitsCooldownBeforeDispatch(kind),
                    "kind=" + kind + "(" + (int)kind + ") 期望先记账=" + commitsBeforeDispatch
                    + "，实际=" + BossMechanicRules.CommitsCooldownBeforeDispatch(kind));
            }
        }

        [Fact]
        public void S08_FrozenKing_MechTableIsSevenMoves()
        {
            var specs = BossMechanicRules.MechanicFor("S08");
            Assert.Equal(7, specs.Count);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.SweepMechanicKey && x.Kind == BossMechanicKind.PierceArea);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.WhirlMechanicKey && x.Kind == BossMechanicKind.PierceArea);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.PunchMechanicKey && x.Kind == BossMechanicKind.PierceArea);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.FlurryMechanicKey && x.Kind == BossMechanicKind.PierceArea);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.RushMechanicKey && x.Kind == BossMechanicKind.PierceArea);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.SpikeRainMechanicKey && x.Kind == BossMechanicKind.Volley && x.VolleyCount == 1);
            Assert.Contains(specs, x => x.Key == FrozenKingSkillRules.SummonTendrilMechanicKey && x.Kind == BossMechanicKind.Summon);
        }

        // ============================================================================================
        // 2. 机制类型/参数锁 + §P4 维度统计
        // ============================================================================================

        [Fact]
        public void MonopolyDimensions_CountPerBoss_MatchP4()
        {
            // §P4 机制垄断维：S01=1、S02=3（P0 片 3 补根刺投射）、S03=4（m14 补骷髅混合召 + 毒云载体直放）、
            // S04=4（m14 S04 片 1 补咆哮槽）、S05=3（m14 S05 波补槽 1 火焰新星）、
            // S06=5（m14-s06-queen 补闪烁/穿刺/酸液）、S07=2（片 4 补陨石天降）、S08=7（m16 满配 8 招：右键 + 槽 1~6）
            Assert.Single(BossMechanicRules.MechanicFor("S01"));
            Assert.Equal(3, BossMechanicRules.MechanicFor("S02").Count);
            Assert.Equal(4, BossMechanicRules.MechanicFor("S03").Count);
            Assert.Equal(4, BossMechanicRules.MechanicFor("S04").Count);
            Assert.Equal(3, BossMechanicRules.MechanicFor("S05").Count);
            Assert.Equal(5, BossMechanicRules.MechanicFor("S06").Count);
            Assert.Equal(2, BossMechanicRules.MechanicFor("S07").Count);
            Assert.Equal(7, BossMechanicRules.MechanicFor("S08").Count);
        }

        [Fact]
        public void HasMechanic_KindDispatch_MatchesP4()
        {
            Assert.True(BossMechanicRules.HasMechanic("S01", BossMechanicKind.Volley));
            Assert.True(BossMechanicRules.HasMechanic("S02", BossMechanicKind.Obstacle));
            Assert.True(BossMechanicRules.HasMechanic("S02", BossMechanicKind.Summon));
            Assert.True(BossMechanicRules.HasMechanic("S02", BossMechanicKind.Volley)); // P0 片 3：根刺投射
            Assert.True(BossMechanicRules.HasMechanic("S03", BossMechanicKind.Summon));
            Assert.True(BossMechanicRules.HasMechanic("S03", BossMechanicKind.Zone));
            Assert.True(BossMechanicRules.HasMechanic("S03", BossMechanicKind.Volley)); // m14：毒云载体直放
            Assert.True(BossMechanicRules.HasMechanic("S04", BossMechanicKind.Flight));
            Assert.True(BossMechanicRules.HasMechanic("S04", BossMechanicKind.Volley));
            Assert.True(BossMechanicRules.HasMechanic("S04", BossMechanicKind.Obstacle));
            Assert.True(BossMechanicRules.HasMechanic("S04", BossMechanicKind.Shake)); // m14 片 1：咆哮槽载体
            Assert.True(BossMechanicRules.HasMechanic("S05", BossMechanicKind.Volley));
            Assert.True(BossMechanicRules.HasMechanic("S05", BossMechanicKind.Obstacle));
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.Summon));
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.Zone));
            // m14-s06-queen：蜂后补三维（闪烁 / 穿刺 / 酸液弹幕）
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.Teleport));
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.PierceArea));
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.Volley));
            // 反方向：Teleport 目前只属于蜂后；PierceArea m16 起属于蜂后 + 冰霜之王（S08）
            foreach (string other in new[] { "S01", "S02", "S03", "S04", "S05", "S07" })
            {
                Assert.False(BossMechanicRules.HasMechanic(other, BossMechanicKind.Teleport), other + " 不应有 Teleport 维度");
                Assert.False(BossMechanicRules.HasMechanic(other, BossMechanicKind.PierceArea), other + " 不应有 PierceArea 维度");
            }
            Assert.True(BossMechanicRules.HasMechanic("S07", BossMechanicKind.Obstacle));
            Assert.True(BossMechanicRules.HasMechanic("S07", BossMechanicKind.MeteorDescent)); // 片 4：真身槽 3 陨石天降
            // m16 S08：旧冰吐息 Volley / 冰柱 Obstacle 退役，换 PierceArea×5 + 冰刺雨 Volley + 召触手 Summon
            Assert.True(BossMechanicRules.HasMechanic("S08", BossMechanicKind.PierceArea));
            Assert.True(BossMechanicRules.HasMechanic("S08", BossMechanicKind.Volley));
            Assert.True(BossMechanicRules.HasMechanic("S08", BossMechanicKind.Summon));
            Assert.False(BossMechanicRules.HasMechanic("S08", BossMechanicKind.Obstacle));
        }

        [Fact]
        public void ObstacleTtl_AllBossObstacles_WithinSixToEightSeconds()
        {
            foreach (string soulId in BossMechanicRules.BossSouls)
            {
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(soulId))
                {
                    if (spec.Kind != BossMechanicKind.Obstacle) continue;
                    Assert.InRange(spec.ObstacleTtlSeconds, BossMechanicRules.MinObstacleTtlSeconds, BossMechanicRules.MaxObstacleTtlSeconds);
                }
            }
        }

        [Fact]
        public void SummonCaps_AllBossSummons_WithinThreeToFive_ExceptElderRootsPerRulingB1()
        {
            // 尘平衡裁决 B1（2026-12-04）：召根放宽为原版 15 只 ⇒ S02_summon 是本表唯一例外，
            // 其余 Boss 召唤仍必须落在幻影治理闸 3~5 内（放宽只对召根特例生效，不许借机放宽别人）。
            foreach (string soulId in BossMechanicRules.BossSouls)
            {
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(soulId))
                {
                    if (spec.Kind != BossMechanicKind.Summon) continue;
                    if (string.Equals(spec.Key, BossMechanicRules.SummonMechanicKeyElderRoots, System.StringComparison.Ordinal))
                    {
                        Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, spec.SummonCap);
                        continue;
                    }
                    if (string.Equals(spec.Key, BossMechanicRules.SummonMechanicKeyFrozenKingTendrils, System.StringComparison.Ordinal))
                    {
                        Assert.Equal(BossMechanicRules.FrozenKingTendrilSpawnPerCastCount, spec.SummonCap);
                        continue;
                    }
                    Assert.InRange(spec.SummonCap, BossMechanicRules.MinSummonCap, BossMechanicRules.MaxSummonCap);
                }
            }
        }

        [Theory]
        [InlineData("S02_summon", 15)]
        [InlineData("S03_summon", 3)]
        [InlineData("S06_summon", 5)]
        [InlineData("S08_summon", 9)]
        [InlineData("S03_zone", 3)]
        [InlineData("", 3)]
        [InlineData(null, 3)]
        public void SummonUnitCapFor_ElderRootsUsesGroupGate_OthersStayInPhantomGate(string key, int expected)
        {
            // spec 自己声明的上限（S03=3 / S06=5）经各自闸换算；召根走成组闸特例 = 15
            int specCap = 0;
            if (key == "S03_summon") specCap = 3;
            else if (key == "S06_summon") specCap = 5;
            else if (key == "S08_summon") specCap = FrozenKingSkillRules.TendrilPerCastCount;
            Assert.Equal(expected, BossMechanicRules.SummonUnitCapFor(key, specCap));
        }

        [Fact]
        public void SummonUnitCapFor_ElderRootsIsAtLeastPerCast_ElseSelfEviction()
        {
            // 同源上限必须 ≥ 每次施放数，否则一次 15 只会互相挤掉（M8-09 refine#2 教训的镜像约束）
            int cap = BossMechanicRules.SummonUnitCapFor(BossMechanicRules.SummonMechanicKeyElderRoots,
                BossMechanicRules.ElderRootSpawnPerCastCount);
            Assert.True(cap >= BossMechanicRules.ElderRootSpawnPerCastCount,
                "召根同源上限 " + cap + " 小于每次施放数 " + BossMechanicRules.ElderRootSpawnPerCastCount);
            // 幻影闸域未被本波放宽（3~5 恒定）
            Assert.Equal(3, BossMechanicRules.MinSummonCap);
            Assert.Equal(5, BossMechanicRules.MaxSummonCap);
        }

        // ============================================================================================
        // 3. 普通兽无 Boss 垄断（B01..B28）；P8 甲（B8）废兽机制位后普通兽全部零机制
        // ============================================================================================

        [Theory]
        [InlineData("B01")]
        [InlineData("B04")]
        [InlineData("B05")]
        [InlineData("B15")]
        [InlineData("B20")]
        [InlineData("B27")]
        [InlineData("B28")]
        public void NormalBeasts_HaveNoMonopoly(string soulId)
        {
            Assert.False(BossMechanicRules.HasMonopoly(soulId));
        }

        [Fact]
        public void AllBeastSouls_B01ToB28_HaveNoMonopoly()
        {
            for (int i = 1; i <= 28; i++)
            {
                string soulId = "B" + i.ToString("D2");
                Assert.False(BossMechanicRules.HasMonopoly(soulId), soulId + " 不应有 Boss 机制垄断");
            }
        }

        [Fact]
        public void AllBeasts_B01ToB28_HaveNoMechanics()
        {
            // P8 甲（B8）：原 4 条兽缺口机制（B04/B15/B20/B27）整表删除 ⇒ 28 只普通兽 MechanicFor 恒空。
            for (int i = 1; i <= 28; i++)
            {
                string soulId = "B" + i.ToString("D2");
                Assert.Empty(BossMechanicRules.MechanicFor(soulId));
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("W01")]
        [InlineData("unknown")]
        public void UnknownOrNonBoss_ReturnsFalseAndEmpty(string soulId)
        {
            Assert.False(BossMechanicRules.HasMonopoly(soulId));
            Assert.Empty(BossMechanicRules.MechanicFor(soulId));
        }

        // ============================================================================================
        // 3b. P8 甲（B8）：兽缺口机制（原 M5-12 B04/B15/B20/B27）已整表删除；Boss 机制不动
        // ============================================================================================

        [Fact]
        public void BeastMechanicsTable_Removed_NoBeastHasMechanics()
        {
            string[] removed = { "B04", "B15", "B20", "B27" };
            foreach (string soul in removed)
            {
                Assert.False(BossMechanicRules.HasMonopoly(soul));
                Assert.Empty(BossMechanicRules.MechanicFor(soul));
            }
            // Boss 机制垄断不受影响：8 只 Boss 恰 29 条（S01 1/S02 3/S03 4/S04 4/S05 3/S06 5/S07 2/S08 7）
            Assert.Equal(8, BossMechanicRules.BossSouls.Count);
            int total = 0;
            foreach (string s in new[] { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" })
                total += BossMechanicRules.MechanicFor(s).Count;
            Assert.Equal(29, total);
        }

        // ============================================================================================
        // 4. MechanicKey 规格：TrueBodyInputBinding 可空挂接（S4 映射接入留接口）
        // ============================================================================================

        [Fact]
        public void TrueBodyInputBinding_LegacyConstructor_LeavesMechanicKeyNull()
        {
            var b = new TrueBodyInputBinding("S01_A05", "闪电链", false);
            Assert.Null(b.MechanicKey);
            Assert.False(b.IsMechanic);
            Assert.False(b.IsGap);
        }

        [Fact]
        public void TrueBodyInputBinding_MechanicConstructor_SetsMechanicKey()
        {
            var b = new TrueBodyInputBinding(null, "", false, "S02_summon");
            Assert.Equal("S02_summon", b.MechanicKey);
            Assert.True(b.IsMechanic);
            Assert.True(b.IsGap); // 无 CSV 载体，仍是缺口位，S4 由 MechanicKey 分派
        }

        [Fact]
        public void TrueBodyInputBinding_GapFactory_LeavesMechanicKeyNull()
        {
            // 通过映射表验证：现有缺口位（如 S02 槽1 召根）仍为纯缺口、无 MechanicKey（S4 才挂接）
            var binding = TrueBodyInputRules.SlotSkill("S02", 1);
            Assert.Null(binding); // SlotSkill 对缺口位返回 null（现状不变）
        }

        // ============================================================================================
        // 5. 纯函数钳制（召唤上限 3~5 / 障碍 TTL 6~8s）
        // ============================================================================================

        [Theory]
        [InlineData(3, 3)]
        [InlineData(5, 5)]
        [InlineData(4, 4)]
        [InlineData(1, 3)]   // 低于下限 → 抬到 3
        [InlineData(2, 3)]
        [InlineData(9, 5)]   // 高于上限 → 压到 5
        [InlineData(0, 3)]   // 未配置 → 默认 3
        [InlineData(-7, 3)]  // 非法负值 → 默认 3
        public void ClampSummonCap_IsHardClampedIntoThreeToFive(int requested, int expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampSummonCap(requested));
        }

        [Theory]
        [InlineData(6f, 6f)]
        [InlineData(8f, 8f)]
        [InlineData(7f, 7f)]
        [InlineData(2f, 6f)]  // 低于下限 → 抬到 6
        [InlineData(30f, 8f)] // 高于上限 → 压到 8
        [InlineData(0f, 7f)]  // 未配置 → 默认 7
        [InlineData(-3f, 7f)] // 非法负值 → 默认 7
        public void ClampObstacleTtl_IsHardClampedIntoSixToEightSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampObstacleTtl(requested), 3);
        }

        [Fact]
        public void ClampObstacleTtl_NaNOrInfinityNeverEscapesTheWindow()
        {
            Assert.Equal(7f, BossMechanicRules.ClampObstacleTtl(float.NaN), 3);
            Assert.Equal(8f, BossMechanicRules.ClampObstacleTtl(float.PositiveInfinity), 3);
            Assert.Equal(7f, BossMechanicRules.ClampObstacleTtl(float.NegativeInfinity), 3);
        }

        // ============================================================================================
        // 6. Boss 机制运行时数值唯一真源锁定（M5-13：宿主 const 收编 Core，防漂移）
        // ============================================================================================

        [Fact]
        public void SummonRuntimeConstants_AreLocked()
        {
            Assert.Equal(1.0f, BossMechanicRules.SummonTickInterval, 3);
            Assert.Equal(3.5f, BossMechanicRules.SummonRadius, 3);
            Assert.Equal(0.35f, BossMechanicRules.SummonDamageCoeff, 3);
            Assert.Equal(1.0f, BossMechanicRules.SummonVisualScale, 3);
        }

        [Fact]
        public void ZoneRuntimeConstants_AreLocked()
        {
            Assert.Equal(0.5f, BossMechanicRules.ZoneTickInterval, 3);
            Assert.Equal(4f, BossMechanicRules.ZoneRadius, 3);
            Assert.Equal(0.30f, BossMechanicRules.ZoneDamageCoeff, 3);
            Assert.Equal(6f, BossMechanicRules.ZoneDurationSeconds, 3);
        }

        [Fact]
        public void MechanicRuntimeConstants_AreLocked()
        {
            Assert.Equal(6f, BossMechanicRules.MechanicCdSeconds, 3);
            Assert.Equal(30f, BossMechanicRules.ShakeRadius, 3);
        }

        // ============================================================================================
        // 7. 实体障碍站入 tick 参数档（P0 片 1b：S02 根须启用，其余纯实体）
        // ============================================================================================

        [Fact]
        public void TickProfileFor_S02Root_IsEnabledWithReconApprox()
        {
            BossObstacleTickProfile p = BossMechanicRules.TickProfileFor("S02_obstacle");
            Assert.True(p.Enabled);
            Assert.Equal(0.20f, p.DamageCoeff, 3);
            Assert.Equal(50f, p.SlowPct, 3);
            Assert.Equal(1.0f, p.TickIntervalSeconds, 3);
            Assert.Equal(2.8f, p.RadiusMeters, 3);
        }

        [Fact]
        public void TickProfileFor_S02Root_ConsumesRuntimeConstantsSingleSource()
        {
            // 参数档与 BossMechanicRules 常量单源同值：校准改常量，档与测试一起动
            BossObstacleTickProfile p = BossMechanicRules.TickProfileFor("S02_obstacle");
            Assert.Equal(BossMechanicRules.ObstacleTickDamageCoeff, p.DamageCoeff, 3);
            Assert.Equal(BossMechanicRules.ObstacleSlowPct, p.SlowPct, 3);
            Assert.Equal(BossMechanicRules.ObstacleTickInterval, p.TickIntervalSeconds, 3);
            Assert.Equal(BossMechanicRules.ObstacleTickRadius, p.RadiusMeters, 3);
        }

        [Theory]
        [InlineData("S04_obstacle")]
        [InlineData("S05_obstacle")]
        [InlineData("S07_obstacle")]
        [InlineData("S08_spikerain")]
        [InlineData("S06_teleport")]
        public void TickProfileFor_OtherObstacles_AreDisabledThisSlice(string key)
        {
            // S05/S07 已改天降陨石驱动（BuildMeteorProfiles），不经本 tick；S04/S08 冰柱等本片保持纯实体
            // （原兽侧 B27_root 已随 P8 甲（B8）废除）
            Assert.False(BossMechanicRules.TickProfileFor(key).Enabled);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("S01_volley")]
        [InlineData("unknown")]
        public void TickProfileFor_UnknownOrNonObstacle_IsDisabled(string key)
        {
            BossObstacleTickProfile p = BossMechanicRules.TickProfileFor(key);
            Assert.False(p.Enabled);
            Assert.Equal(0f, p.DamageCoeff, 3);
            Assert.Equal(0f, p.SlowPct, 3);
        }

        [Theory]
        [InlineData(0.2f, 0.2f)]
        [InlineData(3f, 3f)]
        [InlineData(0f, 0f)]   // 非正 → 0（纯减速）
        [InlineData(-1f, 0f)]  // 非法负值 → 0
        [InlineData(9f, 3f)]   // 高于上限 → 压到 3
        public void ClampTickDamageCoeff_IsHardClampedIntoZeroToThree(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampTickDamageCoeff(requested), 3);
        }

        [Theory]
        [InlineData(50f, 50f)]
        [InlineData(95f, 95f)]
        [InlineData(0f, 0f)]    // 非正 → 0（无减速）
        [InlineData(-10f, 0f)]  // 非法负值 → 0
        [InlineData(120f, 95f)] // 高于上限 → 压到 95
        public void ClampTickSlowPct_IsHardClampedIntoZeroToNinetyFive(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampTickSlowPct(requested), 3);
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0.25f, 0.25f)]
        [InlineData(3f, 3f)]
        [InlineData(0f, 1f)]   // 未配置 → 默认 1
        [InlineData(-1f, 1f)]  // 非法负值 → 默认 1
        [InlineData(10f, 3f)]  // 高于上限 → 压到 3
        public void ClampTickInterval_IsHardClampedIntoQuarterToThreeSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampTickInterval(requested), 3);
        }

        [Theory]
        [InlineData(2.8f, 2.8f)]
        [InlineData(1f, 1f)]
        [InlineData(8f, 8f)]
        [InlineData(0f, 2.8f)]  // 未配置 → 默认 2.8
        [InlineData(-2f, 2.8f)] // 非法负值 → 默认 2.8
        [InlineData(50f, 8f)]   // 高于上限 → 压到 8
        public void ClampTickRadius_IsHardClampedIntoOneToEightMeters(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampTickRadius(requested), 3);
        }

        [Fact]
        public void ClampTickParams_NaNOrInfinityNeverEscapesBounds()
        {
            Assert.Equal(0f, BossMechanicRules.ClampTickDamageCoeff(float.NaN), 3);
            Assert.Equal(3f, BossMechanicRules.ClampTickDamageCoeff(float.PositiveInfinity), 3);
            Assert.Equal(0f, BossMechanicRules.ClampTickSlowPct(float.NaN), 3);
            Assert.Equal(95f, BossMechanicRules.ClampTickSlowPct(float.PositiveInfinity), 3);
            Assert.Equal(1f, BossMechanicRules.ClampTickInterval(float.NaN), 3);
            Assert.Equal(3f, BossMechanicRules.ClampTickInterval(float.PositiveInfinity), 3);
            Assert.Equal(2.8f, BossMechanicRules.ClampTickRadius(float.NaN), 3);
            Assert.Equal(8f, BossMechanicRules.ClampTickRadius(float.PositiveInfinity), 3);
        }

        // ============================================================================================
        // 8. S01 雷电齐射「自上而下落雷」演出键门与常量（P0 片 1b，纯演出）
        // ============================================================================================

        [Fact]
        public void VolleyUsesLightningStrike_OnlyS01Volley()
        {
            Assert.True(BossMechanicRules.VolleyUsesLightningStrike("S01_volley"));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike("S04_volley"));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike("S05_volley"));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike("S08_spikerain"));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike("S02_volley"));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(null));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(""));
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike("S01_Volley")); // 大小写敏感，防键漂移
        }

        [Fact]
        public void LightningStrikeConstants_AreLockedAndSane()
        {
            Assert.Equal(0.6f, BossMechanicRules.LightningStrikeTelegraphSeconds, 3);
            Assert.Equal(0.25f, BossMechanicRules.LightningStrikeStaggerSeconds, 3);
            Assert.Equal(16f, BossMechanicRules.LightningStrikeHeightMeters, 3);
            Assert.Equal(0.3f, BossMechanicRules.LightningStrikeBoltSeconds, 3);
            Assert.True(BossMechanicRules.LightningStrikeTelegraphSeconds > 0f);
            Assert.True(BossMechanicRules.LightningStrikeStaggerSeconds >= 0f);
            Assert.True(BossMechanicRules.LightningStrikeHeightMeters > 2f);
            Assert.True(BossMechanicRules.LightningStrikeBoltSeconds > 0f);
        }

        // ============================================================================================
        // 9. 天降陨石多波驱动参数档（P0 片 2：S05 单波新星 / S07 多波雨，其余旧路径）
        // ============================================================================================

        [Fact]
        public void MeteorProfileFor_S05Nova_IsSingleWaveFiveRocks()
        {
            BossMeteorProfile p = BossMechanicRules.MeteorProfileFor("S05_obstacle");
            Assert.True(p.Enabled);
            Assert.Equal(1, p.Waves);            // 单波齐射，保留「新星」语义
            Assert.Equal(5, p.PerWaveCount);     // 原 5 根岩柱数量语义
            Assert.Equal(3.5f, p.SpreadRadiusMeters, 3);
            Assert.Equal(0.8f, p.FallSeconds, 3);
            Assert.False(p.SpawnResidual);       // 原版砸坑不留岩柱实体
            Assert.Equal("S05_A08a", p.BorrowSkillId); // S 系落库波：新库 #8 亚格焰息（唯一 fire damage 行）
        }

        [Fact]
        public void MeteorProfileFor_S07Rain_IsMultiWaveFourRocks()
        {
            BossMeteorProfile p = BossMechanicRules.MeteorProfileFor("S07_obstacle");
            Assert.True(p.Enabled);
            Assert.Equal(3, p.Waves);            // 多波持续「雨」
            Assert.Equal(4, p.PerWaveCount);
            Assert.Equal(4.5f, p.SpreadRadiusMeters, 3);
            Assert.Equal(1.2f, p.WaveIntervalSeconds, 3);
            Assert.Equal(0.7f, p.FallSeconds, 3);
            Assert.False(p.SpawnResidual);
            Assert.Equal("S07_A08a", p.BorrowSkillId); // S 系落库波：新库 #8 龙王焰息（唯一 fire damage 行）
        }

        [Theory]
        [InlineData("S02_obstacle")]
        [InlineData("S04_obstacle")]
        [InlineData("S08_spikerain")]
        [InlineData("S03_zone")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("S01_volley")]
        [InlineData("unknown")]
        public void MeteorProfileFor_NonMeteorKeys_AreDisabled(string key)
        {
            BossMeteorProfile p = BossMechanicRules.MeteorProfileFor(key);
            Assert.False(p.Enabled);
            Assert.Equal(0, p.Waves);
            Assert.Equal(0, p.PerWaveCount);
            Assert.Equal("", p.BorrowSkillId);
        }

        [Fact]
        public void MeteorBorrowSkillIds_ExistInPlanSource()
        {
            // 借计划 id 必须真实存在于**计划源**（CSV ∪ 内置库；S 系落库波后 S05/S07 借行已迁到内置库），
            // 否则 DispatchMeteor 运行时解析失败 → 机制无法释放。
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(
                Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"))),
                "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows) ids.Add(row.SkillId ?? "");
            foreach (string key in new[] { "S05_obstacle", "S07_obstacle" })
            {
                BossMeteorProfile p = BossMechanicRules.MeteorProfileFor(key);
                Assert.True(p.Enabled, key + " 应为陨石档");
                Assert.True(ids.Contains(p.BorrowSkillId) || BorrowedRowProbe.IsLibraryId(p.BorrowSkillId),
                    key + " 的借行既不在 active 表也不在内置库：" + p.BorrowSkillId);
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(5, 5)]
        [InlineData(3, 3)]
        [InlineData(0, 1)]  // 未配置 → 回落 1
        [InlineData(-2, 1)] // 非法负值 → 回落 1
        [InlineData(9, 5)]  // 高于上限 → 压到 5
        public void ClampMeteorWaves_IsHardClampedIntoOneToFive(int requested, int expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampMeteorWaves(requested));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(8, 8)]
        [InlineData(4, 4)]
        [InlineData(0, 3)]  // 未配置 → 回落 3
        [InlineData(-1, 3)] // 非法负值 → 回落 3
        [InlineData(20, 8)] // 高于上限 → 压到 8
        public void ClampMeteorPerWave_IsHardClampedIntoOneToEight(int requested, int expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampMeteorPerWave(requested));
        }

        [Theory]
        [InlineData(1.2f, 1.2f)]
        [InlineData(0.6f, 0.6f)]
        [InlineData(4f, 4f)]
        [InlineData(0f, 1.2f)]  // 未配置 → 默认 1.2
        [InlineData(-1f, 1.2f)] // 非法负值 → 默认 1.2
        [InlineData(10f, 4f)]   // 高于上限 → 压到 4
        public void ClampMeteorWaveInterval_IsHardClampedIntoZeroPointSixToFourSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampMeteorWaveInterval(requested), 3);
        }

        [Theory]
        [InlineData(0.7f, 0.7f)]
        [InlineData(0.3f, 0.3f)]
        [InlineData(2f, 2f)]
        [InlineData(0f, 0.7f)]  // 未配置 → 默认 0.7
        [InlineData(-1f, 0.7f)] // 非法负值 → 默认 0.7
        [InlineData(5f, 2f)]    // 高于上限 → 压到 2
        public void ClampMeteorFall_IsHardClampedIntoZeroPointThreeToTwoSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampMeteorFall(requested), 3);
        }

        [Fact]
        public void ClampMeteorParams_NaNOrInfinityNeverEscapesBounds()
        {
            Assert.Equal(1.2f, BossMechanicRules.ClampMeteorWaveInterval(float.NaN), 3);
            Assert.Equal(4f, BossMechanicRules.ClampMeteorWaveInterval(float.PositiveInfinity), 3);
            Assert.Equal(0.7f, BossMechanicRules.ClampMeteorFall(float.NaN), 3);
            Assert.Equal(2f, BossMechanicRules.ClampMeteorFall(float.PositiveInfinity), 3);
        }

        [Fact]
        public void MeteorVisualConstants_AreLockedAndSane()
        {
            Assert.Equal(14f, BossMechanicRules.MeteorStartHeightMeters, 3);
            Assert.Equal(0.2f, BossMechanicRules.MeteorPerRockStaggerSeconds, 3);
            Assert.Equal(60f, BossMechanicRules.MeteorWavePhaseStepDegrees, 3);
            Assert.Equal(8f, BossMechanicRules.MeteorResidualTtlSeconds, 3);
            Assert.True(BossMechanicRules.MeteorStartHeightMeters > 2f);
            Assert.True(BossMechanicRules.MeteorPerRockStaggerSeconds >= 0f);
            Assert.True(BossMechanicRules.MeteorResidualTtlSeconds > 0f);
        }

        [Fact]
        public void ComputeObstacleOffsets_PhaseRotatesRingWithoutChangingRadius()
        {
            // P0 片 2：多波落点相位错开 —— 同数量同半径下，phase=60 与 phase=0 各点均不相重（半径恒等）
            IReadOnlyList<DdVec3> base0 = BossMechanicRules.ComputeObstacleOffsets(4, 4f, 0f);
            IReadOnlyList<DdVec3> base60 = BossMechanicRules.ComputeObstacleOffsets(4, 4f, 60f);
            Assert.Equal(base0.Count, base60.Count);
            for (int i = 0; i < base0.Count; i++)
            {
                Assert.Equal(4f, base0[i].LengthHorizontal, 3);
                Assert.Equal(4f, base60[i].LengthHorizontal, 3);
            }
            for (int i = 0; i < base0.Count; i++)
            {
                for (int j = 0; j < base60.Count; j++)
                {
                    float dx = base0[i].X - base60[j].X;
                    float dz = base0[i].Z - base60[j].Z;
                    Assert.True(dx * dx + dz * dz > 1e-4f, "相位 0 与 60 度落点不应重叠（波间落点错开）");
                }
            }
        }

        [Fact]
        public void ComputeObstacleOffsets_DefaultPhaseZero_KeepsOldBehaviour()
        {
            // 默认参数与旧两参调用逐点一致（P0 片 2 相位为可选参，旧行为零变化）
            IReadOnlyList<DdVec3> a = BossMechanicRules.ComputeObstacleOffsets(6, 3f);
            IReadOnlyList<DdVec3> b = BossMechanicRules.ComputeObstacleOffsets(6, 3f, 0f);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].X, b[i].X, 6);
                Assert.Equal(a[i].Z, b[i].Z, 6);
            }
        }

        // ============================================================================================
        // 10. Volley 空中扇形散射参数档（P0 片 3：S02 根刺投射 / S04 冰晶弹幕，其余原演出）
        // ============================================================================================

        [Fact]
        public void VolleyFanProfileFor_S02Spike_IsRetiredToRootBarrage()
        {
            // m12：S02 根刺投射已从「空中扇形档」改成「原版根刺弹幕直放」（gdking_root_projectile 25 连发，
            // 见 RootBarrageRules），扇形档**必须**退出本表 —— 否则同一键命中两套演出，且 DispatchVolley 的
            // rootBarrage 分支排在 fan 之前，本表这一条将永不执行（「写了没人消费」断环）。
            BossVolleyFanProfile p = BossMechanicRules.VolleyFanProfileFor("S02_volley");
            Assert.False(p.Enabled, "S02_volley 已改原版根刺弹幕直放，不得再启用空中扇形档");
            Assert.Equal(0f, p.SpreadDegrees, 3);
            Assert.Equal("", p.ProjectilePrefab);
            // 正面锁：新的承接者确实启用（防止「删了没人接」）
            Assert.True(RootBarrageRules.RootBarrageProfileFor("S02_volley").Enabled);
        }

        [Fact]
        public void VolleyFanProfileFor_S04Barrage_IsEnabled()
        {
            BossVolleyFanProfile p = BossMechanicRules.VolleyFanProfileFor("S04_volley");
            Assert.True(p.Enabled);
            Assert.Equal(50f, p.SpreadDegrees, 3); // 7 发冰晶扇射
            Assert.Equal(14f, p.AimDistanceMeters, 3);
            // m10：冰晶弹幕投射物造型换成原版龙霜吐息（白名单内的精确 prefab 名）
            Assert.Equal("dragon_ice_projectile", p.ProjectilePrefab);
            Assert.True(SkillVanillaProjectileCatalog.IsWhitelisted(p.ProjectilePrefab));
        }

        [Theory]
        [InlineData("Dragon_Ice_Projectile")] // 大写不是可写入形式（delivery_params 语法层同口径）
        [InlineData("dragon_ice_projectile_typo")]
        [InlineData("vfx_dragon_ice")]           // 看着像真名、白名单里没有（原版特效名不收）
        [InlineData("不存在的造型")]
        [InlineData("")]
        [InlineData(null)]
        public void VolleyFanProjectilePrefab_OutsideWritableForm_FallsBackToEmpty(string raw)
        {
            // 表构造期的唯一归一收口：白名单外 / 不可写入形式 / 空值 一律回落 ""（程序化造型），
            // 防「表里 typo 静默拿脏值去 ZNetScene.GetPrefab」；同时锁死 S02 那种「不指定造型」的语义。
            Assert.Equal("", BossMechanicRules.ResolveVolleyFanProjectilePrefab(raw));
        }

        [Fact]
        public void VolleyFanProjectilePrefab_WritableWhitelistedName_IsNormalizedToExactPrefab()
        {
            // 反方向锁：与 CSV `prefab=` 同一条归一链（小写 wire 名 → 白名单精确名）
            Assert.Equal("dragon_ice_projectile", BossMechanicRules.ResolveVolleyFanProjectilePrefab("dragon_ice_projectile"));
            Assert.Equal("hatchling_cold_projectile", BossMechanicRules.ResolveVolleyFanProjectilePrefab("hatchling_cold_projectile"));
        }

        [Theory]
        [InlineData("S01_volley")]  // S01 走落雷键门，不扇射
        [InlineData("S05_volley")]
        [InlineData("S08_spikerain")]
        [InlineData("S03_aoe")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("unknown")]
        public void VolleyFanProfileFor_OtherKeys_AreDisabled(string key)
        {
            BossVolleyFanProfile p = BossMechanicRules.VolleyFanProfileFor(key);
            Assert.False(p.Enabled);
            Assert.Equal(0f, p.SpreadDegrees, 3);
            Assert.Equal(0f, p.AimDistanceMeters, 3);
            Assert.Equal("", p.ProjectilePrefab); // 未登记键不得带出任何造型覆写
        }

        [Theory]
        [InlineData(40f, 40f)]
        [InlineData(0f, 40f)]   // 未配置 → 默认 40
        [InlineData(-10f, 40f)] // 非法负值 → 默认 40
        [InlineData(90f, 90f)]
        [InlineData(120f, 90f)] // 高于上限 → 压到 90
        public void ClampFanSpreadDeg_IsHardClampedIntoZeroToNinety(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampFanSpreadDeg(requested), 3);
        }

        [Theory]
        [InlineData(14f, 14f)]
        [InlineData(6f, 6f)]
        [InlineData(30f, 30f)]
        [InlineData(0f, 14f)]   // 未配置 → 默认 14
        [InlineData(-1f, 14f)]  // 非法负值 → 默认 14
        [InlineData(60f, 30f)]  // 高于上限 → 压到 30
        public void ClampFanAimDistance_IsHardClampedIntoSixToThirtyMeters(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampFanAimDistance(requested), 3);
        }

        [Fact]
        public void ClampFanParams_NaNOrInfinityNeverEscapesBounds()
        {
            Assert.Equal(40f, BossMechanicRules.ClampFanSpreadDeg(float.NaN), 3);
            Assert.Equal(90f, BossMechanicRules.ClampFanSpreadDeg(float.PositiveInfinity), 3);
            Assert.Equal(14f, BossMechanicRules.ClampFanAimDistance(float.NaN), 3);
            Assert.Equal(30f, BossMechanicRules.ClampFanAimDistance(float.PositiveInfinity), 3);
        }

        [Fact]
        public void VolleyFanConstants_AreLockedAndSane()
        {
            Assert.Equal(0.07f, BossMechanicRules.VolleyFanStaggerSeconds, 3);
            Assert.True(BossMechanicRules.VolleyFanStaggerSeconds > 0f);
        }

        // ============================================================================================
        // 11. 真单位召唤定档（P0 片 4：S03/S06 幻影换真 AI 单位、S07 灰烬并入陨石雨）
        // ============================================================================================

        [Fact]
        public void SummonUnitPrefabWhitelist_IsCatalogPlusBossOnlyExtras()
        {
            // m16 合并后：安全锁 = 工坊怪池 5 只（S03 波 +Skeleton）∪ Boss 独占 2 只（TentaRoot + Tendril，
            // S02 召根 / S08 召触手）。精确锁（不是「至少包含」）：多一只/少一只都必须红。
            string[] expected = { "Blob", "Seeker", "Charred_Melee_Fader", "Charred_Archer_Fader", "Skeleton", "TentaRoot", "Tendril" };
            Assert.Equal(expected.OrderBy(x => x), BossMechanicRules.SummonUnitPrefabWhitelist.OrderBy(x => x));
        }

        [Fact]
        public void BossOnlySummonUnitPrefabs_AreExactlyTentaRootAndTendril()
        {
            // Boss 独占项单列（不进工坊怪池）：改这里 = 扩 Boss 面，不扩玩家可选面
            Assert.Equal(new[] { "TentaRoot", "Tendril" }, BossMechanicRules.BossOnlySummonUnitPrefabs.ToArray());
            Assert.Equal("TentaRoot", BossMechanicRules.SummonUnitPrefabTentaRoot);
            Assert.Equal("Tendril", BossMechanicRules.SummonUnitPrefabTendril);
            // 独占项确实进了安全锁（生成器消费 BossOnlySummonUnitPrefabs，不手抄）
            foreach (string prefab in BossMechanicRules.BossOnlySummonUnitPrefabs)
            {
                Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(prefab), prefab + " 必须在安全锁内");
                // 工坊可选面必须**没有**被扩：TentaRoot 不许出现在怪池 / 下拉
                Assert.False(SkillSummonUnitCatalog.IsWhitelisted(prefab), prefab + " 不许进工坊怪池");
                Assert.False(SkillSummonUnitCatalog.ParamOptions.Contains(prefab.ToLowerInvariant()),
                    prefab + " 不许进编辑器下拉");
            }
        }

        [Theory]
        [InlineData("Blob", true)]
        [InlineData("Seeker", true)]
        [InlineData("Charred_Melee_Fader", true)]
        [InlineData("Charred_Archer_Fader", true)]
        [InlineData("Skeleton", true)]
        [InlineData("TentaRoot", true)]
        [InlineData("tentaroot", false)]      // 安全锁区分大小写，输入须先归一化
        [InlineData("Tendril", true)]        // m16 S08 召触手：Boss 独佔白名单（不进工坊可选怪池）
        [InlineData("BlobElite", false)]
        [InlineData("SeekerBrood", false)]
        [InlineData("Charred_Twitcher_Summoned", false)]
        [InlineData("Skeleton_Friendly", false)] // 变体不是载体引用的那一只（原版 bonemass_spawn 用 Skeleton 本体）
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsAllowedSummonUnitPrefab_OnlyWhitelistedNamesPass(string prefabName, bool expected)
        {
            Assert.Equal(expected, BossMechanicRules.IsAllowedSummonUnitPrefab(prefabName));
        }

        // ---------- m14 S03 波：混合召（原版 bonemass_spawn = Skeleton/Blob 逐只独立随机） ----------

        [Fact]
        public void MixedSummonPool_S03_IsSkeletonThenBlob()
        {
            Assert.Equal(new[] { "Skeleton", "Blob" }, BossMechanicRules.MixedSummonPrefabsFor("S03_mixsummon"));
            Assert.True(BossMechanicRules.MixedSummonUsesRealUnits("S03_mixsummon"));
        }

        [Theory]
        [InlineData("S03_summon")]
        [InlineData("S06_summon")]
        [InlineData("S07_obstacle")]
        [InlineData("")]
        [InlineData(null)]
        public void MixedSummonPool_NonMixedKeys_AreEmpty(string key)
        {
            Assert.Empty(BossMechanicRules.MixedSummonPrefabsFor(key));
            Assert.False(BossMechanicRules.MixedSummonUsesRealUnits(key));
            Assert.Equal("", BossMechanicRules.MixedSummonPrefabAt(key, 0));
        }

        [Theory]
        [InlineData(0, "Skeleton")]
        [InlineData(1, "Blob")]
        [InlineData(2, "Skeleton")]
        [InlineData(7, "Blob")]
        [InlineData(-1, "Blob")]   // 负 roll 取模回落（不抛、不返回 null）
        [InlineData(-2, "Skeleton")]
        public void MixedSummonPrefabAt_WrapsRollAroundPool(int roll, string expected)
        {
            Assert.Equal(expected, BossMechanicRules.MixedSummonPrefabAt("S03_mixsummon", roll));
        }

        [Fact]
        public void MixedSummonPerCast_RespectsGovernanceAndVanillaReference()
        {
            // K-B14（2026-12-19 尘拍板「每次施放直接召满上限」）：混合召每次施放 = 同源上限 MixedSummonCap（4）。
            // 旧口径「mod 治理闸下取 2（单次 ≤3）」已作废。
            Assert.Equal(BossMechanicRules.MixedSummonCap, BossMechanicRules.MixedSummonPerCast);
            Assert.Equal(4, BossMechanicRules.MixedSummonCap);
            Assert.Equal(BossMechanicRules.MixedSummonCap, BossMechanicRules.ClampSummonCap(BossMechanicRules.MixedSummonCap));
        }

        [Fact]
        public void MixedSummonPool_AllNamesAreWhitelisted()
        {
            // 池里每个名字都必须过运行时安全锁（否则真单位生成会被白名单拒）
            foreach (string prefab in BossMechanicRules.MixedSummonPrefabsFor("S03_mixsummon"))
            {
                Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(prefab), prefab + " 不在真单位白名单");
            }
        }

        [Fact]
        public void SummonUnitPrefabFor_S02TentaRoot_S03Blob_S06Seeker()
        {
            // m14 S02：原版 gd_king rootspawn 的实召单位 = TentaRoot（取证 boss-carrier-forensics.md §二）
            Assert.Equal("TentaRoot", BossMechanicRules.SummonUnitPrefabFor("S02_summon"));
            Assert.Equal("Blob", BossMechanicRules.SummonUnitPrefabFor("S03_summon"));
            Assert.Equal("Seeker", BossMechanicRules.SummonUnitPrefabFor("S06_summon"));
        }

        [Theory]
        [InlineData("S02_obstacle")]
        [InlineData("S02_volley")]
        [InlineData("S07_obstacle")]
        [InlineData("S03_zone")]
        [InlineData("")]
        [InlineData(null)]
        public void SummonUnitPrefabFor_NonRealUnitKeys_ReturnNull(string key)
        {
            Assert.Null(BossMechanicRules.SummonUnitPrefabFor(key));
        }

        [Theory]
        [InlineData("S02_summon", true)]
        [InlineData("S03_summon", true)]
        [InlineData("S06_summon", true)]
        [InlineData("S02_obstacle", false)]
        [InlineData("S02_volley", false)]
        [InlineData("S07_obstacle", false)]
        [InlineData("S03_zone", false)]
        [InlineData(" S02_summon ", true)]   // 首尾空白容忍（与 SummonUnitPerCastFor 同口径）
        [InlineData("", false)]
        [InlineData(null, false)]
        public void SummonUsesRealUnits_S02S03S06(string key, bool expected)
        {
            Assert.Equal(expected, BossMechanicRules.SummonUsesRealUnits(key));
        }

        // ---------- m14 S02：每次施放数量 / 散布半径（与同屏上限严格区分） ----------

        [Fact]
        public void ElderRootSpawnPerCast_IsVanillaFifteen_PerRulingB1()
        {
            // 尘平衡裁决 B1：放宽为原版 15 只（原版 SpawnAbility minToSpawn=maxToSpawn=15）
            Assert.Equal(15, BossMechanicRules.ElderRootSpawnPerCastCount);
            // 走**成组闸**（1~30）而不是幻影闸（3~5）——两者分域，禁互相借用
            Assert.InRange(BossMechanicRules.ElderRootSpawnPerCastCount, 1, BossMechanicRules.MaxSummonGroupCount);
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount,
                BossMechanicRules.ClampSummonGroupCount(BossMechanicRules.ElderRootSpawnPerCastCount));
            // 机制表里的召根上限 = 同一常量（G3：单源，不写第二份字面量）
            int specCap = BossMechanicRules.MechanicFor("S02").First(m => m.Kind == BossMechanicKind.Summon).SummonCap;
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, specCap);
        }

        [Fact]
        public void SummonGroupGate_ClampsCountAndRadius()
        {
            Assert.Equal(30, BossMechanicRules.MaxSummonGroupCount);
            Assert.Equal(20f, BossMechanicRules.MaxSummonGroupRadiusMeters, 3);
            Assert.Equal(1, BossMechanicRules.ClampSummonGroupCount(0));
            Assert.Equal(1, BossMechanicRules.ClampSummonGroupCount(-5));
            Assert.Equal(15, BossMechanicRules.ClampSummonGroupCount(15));
            Assert.Equal(30, BossMechanicRules.ClampSummonGroupCount(999));
            Assert.Equal(0f, BossMechanicRules.ClampSummonGroupRadius(0f), 3);
            Assert.Equal(0f, BossMechanicRules.ClampSummonGroupRadius(float.NaN), 3);
            Assert.Equal(15f, BossMechanicRules.ClampSummonGroupRadius(15f), 3);
            Assert.Equal(20f, BossMechanicRules.ClampSummonGroupRadius(999f), 3);
        }

        [Fact]
        public void ComputeSummonGroupOffsets_FillsDiscWithinRadius()
        {
            int n = BossMechanicRules.ElderRootSpawnPerCastCount;
            float radius = BossMechanicRules.ElderRootSpawnSpreadRadiusMeters;
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeSummonGroupOffsets(n, radius);

            Assert.Equal(n, offsets.Count);
            for (int i = 0; i < offsets.Count; i++)
            {
                float len = (float)Math.Sqrt(offsets[i].X * offsets[i].X + offsets[i].Z * offsets[i].Z);
                Assert.True(len <= radius + 0.001f, "第 " + i + " 个点越界：" + len);
                Assert.Equal(0f, offsets[i].Y, 3);
            }
            float firstLen = (float)Math.Sqrt(offsets[0].X * offsets[0].X + offsets[0].Z * offsets[0].Z);
            float lastLen = (float)Math.Sqrt(offsets[n - 1].X * offsets[n - 1].X + offsets[n - 1].Z * offsets[n - 1].Z);
            // 向日葵分布解析值：r_i = R·√((i+0.5)/n) ⇒ 首个点 = R·√(0.5/n) ≈ 0.18R，末点 = R·√((n-0.5)/n) ≈ 0.98R
            Assert.True(firstLen < radius * 0.3f, "第一个点应贴近内圈（实际 " + firstLen + "）");
            Assert.True(lastLen > radius * 0.9f, "最后一个点应贴近外圈（实际 " + lastLen + "）");

            // 单只 / 零半径：恒为原点 ⇒ S03/S06 旧落点零变化
            IReadOnlyList<DdVec3> single = BossMechanicRules.ComputeSummonGroupOffsets(1, 15f);
            Assert.Single(single);
            Assert.Equal(0f, single[0].X, 3);
            Assert.Equal(0f, single[0].Z, 3);
            IReadOnlyList<DdVec3> zeroRadius = BossMechanicRules.ComputeSummonGroupOffsets(5, 0f);
            Assert.Equal(5, zeroRadius.Count);
            for (int i = 0; i < zeroRadius.Count; i++) Assert.Equal(0f, zeroRadius[i].X, 3);
        }

        [Theory]
        [InlineData("S02_summon", 15)]
        [InlineData("S02_obstacle", 1)]
        [InlineData("S03_summon", 3)]
        [InlineData("S03_mixsummon", 4)]
        [InlineData("S06_summon", 5)]
        [InlineData("S08_summon", 9)]
        [InlineData("S07_obstacle", 1)]
        [InlineData("S03_zone", 1)]
        [InlineData("", 1)]
        [InlineData(null, 1)]
        public void SummonUnitPerCastFor_EqualsCapPerKey(string key, int expected)
        {
            // K-B14「每次施放直接召满上限」：5 个 Summon 键 PerCast = 同源 cap；非召唤键/空键回落 1 不变。
            Assert.Equal(expected, BossMechanicRules.SummonUnitPerCastFor(key));
        }

        [Theory]
        [InlineData("S02_summon", 15f)]
        [InlineData("S03_summon", 1.2f)]
        [InlineData("S03_mixsummon", 1.2f)]
        [InlineData("S06_summon", 1.2f)]
        [InlineData("S08_summon", 15f)]
        [InlineData("", 0f)]
        [InlineData(null, 0f)]
        public void SummonUnitSpreadRadiusFor_HasSpreadPerKeySpec(string key, float expected)
        {
            // T-B11：S03/S06/混召 召满 3/4/5 只默认复用混召散布 MixedSummonSpreadRadiusMeters=1.2f（防同点挤推）。
            Assert.Equal(1.2f, BossMechanicRules.MixedSummonSpreadRadiusMeters, 3);
            Assert.Equal(expected, BossMechanicRules.SummonUnitSpreadRadiusFor(key), 3);
        }

        [Fact]
        public void ElderRootSpawnSpreadRadius_IsVanillaFifteen_InsideGroupGate()
        {
            // 尘裁决 B1：原版 spawnRadius=15 ⇒ 落点改走成组盘面分布（ComputeSummonGroupOffsets），
            // 不再经障碍环钳制（ClampObstacleSpread 只有 1~6，会把 15 静默压成 6）
            Assert.Equal(15f, BossMechanicRules.ElderRootSpawnSpreadRadiusMeters, 3);
            Assert.Equal(15f,
                BossMechanicRules.ClampSummonGroupRadius(BossMechanicRules.ElderRootSpawnSpreadRadiusMeters), 3);
            // 反证：障碍闸仍只到 6（本波没放宽它，避免波及 S02 根须地刺等障碍）
            Assert.Equal(BossMechanicRules.MaxObstacleSpread,
                BossMechanicRules.ClampObstacleSpread(BossMechanicRules.ElderRootSpawnSpreadRadiusMeters), 3);
        }

        [Fact]
        public void ElderRootSpawnOffsets_DoNotGoThroughObstacleRing()
        {
            // 反证锁：障碍环（ComputeObstacleOffsets）会把 15 只/15m 压成 8 只/6m，
            // 所以召根**必须**用成组盘面分布——这里把两侧差异钉住，防后来人「顺手复用障碍环」
            IReadOnlyList<DdVec3> obstacleRing = BossMechanicRules.ComputeObstacleOffsets(
                BossMechanicRules.ElderRootSpawnPerCastCount, BossMechanicRules.ElderRootSpawnSpreadRadiusMeters);
            Assert.NotEqual(BossMechanicRules.ElderRootSpawnPerCastCount, obstacleRing.Count);   // 被钳到 8
            Assert.Equal(BossMechanicRules.MaxObstacleCount, obstacleRing.Count);
            float ringLen = (float)Math.Sqrt(obstacleRing[0].X * obstacleRing[0].X + obstacleRing[0].Z * obstacleRing[0].Z);
            Assert.Equal(BossMechanicRules.MaxObstacleSpread, ringLen, 2);                        // 半径被钳到 6

            IReadOnlyList<DdVec3> group = BossMechanicRules.ComputeSummonGroupOffsets(
                BossMechanicRules.ElderRootSpawnPerCastCount, BossMechanicRules.ElderRootSpawnSpreadRadiusMeters);
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, group.Count);               // 15 只保住
        }

        [Fact]
        public void MeteorAshlandPrefabs_AreFaderFightPair()
        {
            string[] prefabs = BossMechanicRules.MeteorAshlandPrefabs();
            Assert.Equal(new[] { "Charred_Melee_Fader", "Charred_Archer_Fader" }, prefabs);
        }

        [Fact]
        public void MeteorAshlandCountFor_S07IsTwo_OthersZero()
        {
            Assert.Equal(2, BossMechanicRules.MeteorAshlandCountFor("S07_obstacle"));
            Assert.Equal(0, BossMechanicRules.MeteorAshlandCountFor("S05_obstacle"));
            Assert.Equal(0, BossMechanicRules.MeteorAshlandCountFor(""));
            Assert.Equal(0, BossMechanicRules.MeteorAshlandCountFor(null));
        }

        [Fact]
        public void MeteorAshlandPerWave_IsLockedAtTwo()
        {
            Assert.Equal(2, BossMechanicRules.MeteorAshlandPerWave);
        }

        [Fact]
        public void MeteorAshlandSpreadRadius_IsLockedAndWithinClampBounds()
        {
            Assert.Equal(1.2f, BossMechanicRules.MeteorAshlandSpreadRadiusMeters, 3);
            Assert.Equal(1.2f, BossMechanicRules.ClampObstacleSpread(BossMechanicRules.MeteorAshlandSpreadRadiusMeters), 3);
        }

        [Fact]
        public void EveryRealUnitPrefab_IsWhitelisted()
        {
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(BossMechanicRules.SummonUnitPrefabBlob));
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(BossMechanicRules.SummonUnitPrefabSeeker));
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(BossMechanicRules.SummonUnitPrefabCharredMeleeFader));
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(BossMechanicRules.SummonUnitPrefabCharredArcherFader));
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(BossMechanicRules.SummonUnitPrefabTentaRoot));
            foreach (string prefab in BossMechanicRules.MeteorAshlandPrefabs())
            {
                Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(prefab));
            }
        }

        // ============================================================================================
        // 12. 真单位召唤裁决收口源码锁（2026-12-03 尘裁决：零掉落 / 全域清扫器）
        // ============================================================================================

        [Fact]
        public void SourceLock_SpawnUnitDisablesCharacterDropsAfterCharacterCheck()
        {
            string body = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SummonUnitRuntime.cs")).Replace("\r\n", "\n");

            // 零掉落（裁决 1）：SetDropsEnabled(false) 调用点 ≥1，且必须位于 Character 获取与判空之后；
            // N-1 加固：尸体消散链（Ragdoll SpawnLoot）不读 m_dropsEnabled，须同位置清空 m_drops 两链归零
            Assert.True(CountOf(body, "SetDropsEnabled(false)") >= 1);
            Assert.True(CountOf(body, "m_drops.Clear()") >= 1);
            int idxChar = body.IndexOf("Character character = go.GetComponent<Character>()", StringComparison.Ordinal);
            int idxCharNull = body.IndexOf("if (character != null)", StringComparison.Ordinal);
            int idxDrop = body.IndexOf("SetDropsEnabled(false)", StringComparison.Ordinal);
            int idxClear = body.IndexOf("m_drops.Clear()", StringComparison.Ordinal);
            Assert.True(idxChar >= 0 && idxCharNull > idxChar, "生成函数必须存在 Character 获取与判空");
            Assert.True(idxDrop > idxCharNull, "SetDropsEnabled(false) 必须发生在 Character 判空之后");
            Assert.True(idxClear > idxDrop, "m_drops.Clear() 必须紧跟在 SetDropsEnabled(false) 之后（同一处两链堵死）");
        }

        [Fact]
        public void SourceLock_SweeperJudgesByZdoKeyOnly()
        {
            string body = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SummonUnitRuntime.cs")).Replace("\r\n", "\n");

            // 清扫器判据全来自 ZDO：到期键读取 + 本端 IsOwner + 非玩家 + 单位未死；命中走原版 Destroy
            Assert.Contains("class DdBossSummonSweeper", body);
            Assert.Contains("public const float SweepIntervalSeconds = 2f;", body);
            // m13 微补 G5：限定符正名为 SummonUnitRuntime（原来为迁就旧文本写的 BossSummonUnitRuntime. 已消）；锁强度不变
            Assert.Contains("zdo.GetFloat(SummonUnitRuntime.ZdoExpireNetKey, 0f)", body);
            Assert.Contains("c is Player", body);
            Assert.Contains("nv.IsOwner()", body);
            // 先收集后销毁：Destroy 只出现在收集后的第二阶段（condemned），遍历体内不直接 Destroy
            Assert.Contains("condemned.Add(nv)", body);
            Assert.Contains("condemned[i]", body);
        }

        [Fact]
        public void SourceLock_SweeperAttachedFromPluginAwake()
        {
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DouluoDalu.cs")).Replace("\r\n", "\n");
            Assert.Contains("DdBossSummonSweeper.EnsureAttached()", host);
        }

        // ---- m13 片 3：召唤抽象搬迁（通用服务 + 薄适配层 + 仅工坊登记）源码锁 ----

        [Fact]
        public void SourceLock_GenericSummonRuntimeHoldsSingleKeyLiteral_AndKeepsLegacyNames()
        {
            // m13 裁决 B（彻底搬迁）：通用部分整文件搬进 src/SummonUnitRuntime.cs；
            // 两个组件类名沿用旧名以降接线改动面（命名债登记 §8.5「名字遗留、功能通用」）。
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SummonUnitRuntime.cs")).Replace("\r\n", "\n");
            Assert.Contains("public static class SummonUnitRuntime", runtime);
            Assert.Contains("class DdBossSummonUnit", runtime);
            Assert.Contains("class DdBossSummonSweeper", runtime);

            // 到期键字面量全仓唯一：Boss 适配层只做常量转发，禁第二份字面量（换包边界单源）
            string srcDir = Path.Combine(RepoRoot(), "src");
            int literalCount = 0;
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                literalCount += CountOf(File.ReadAllText(file), "\"dd_summon_unit_expire_net\"");
            }
            Assert.Equal(1, literalCount);
        }

        [Fact]
        public void SourceLock_BossAdapterIsThinForwarder_WindowOnLedgerOff()
        {
            // Boss 适配层只留三件 Boss 专用事：机制键映射 / 陨石雨构成 / 真身窗口语义。
            // 来源开关 = 窗口开 + 账本关（尘裁决「账本仅工坊登记」，不改 Boss 真身手感）。
            // **先剔注释**（三审 F2，SourceLockKit 单源）：适配层头/行内注释里也写着 `bindTrueBodyWindow: true` /
            // `registerInLedger: false`，不剔注释就会被注释满足（假绿）；剔完只剩真实调用开关能命中 → 翻面必红。
            string adapter = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "BossSummonUnitRuntime.cs")).Replace("\r\n", "\n"));
            Assert.Contains("public const string ZdoExpireNetKey = SummonUnitRuntime.ZdoExpireNetKey;", adapter);
            Assert.Contains("SummonUnitRuntime.Spawn(", adapter);
            Assert.True(CountOf(adapter, "bindTrueBodyWindow: true") >= 1, "Boss 必须保持真身窗口语义");
            Assert.True(CountOf(adapter, "registerInLedger: false") >= 1, "Boss 召唤不进实体账本");
            Assert.DoesNotContain("registerInLedger: true", adapter);

            // 防「搬了一半」：生成/零掉落/年份墓碑三件事不得残留第二份实现
            Assert.DoesNotContain("MakeTame()", adapter);
            Assert.DoesNotContain("SetDropsEnabled(false)", adapter);
            Assert.DoesNotContain("NeutralizeYear", adapter);
        }

        [Fact]
        public void SourceLock_WorkshopSummonUsesGenericRuntime_NoWindow_LedgerOn()
        {
            // 工坊侧：同一通用生成入口，窗口关（只按 TTL）+ 账本开（MaxSummonsPerPlayer 才看得见真单位）
            // **先剔注释**（三审 F2，SourceLockKit 单源）：ExecuteSummon 头注释里也写着 `bindTrueBodyWindow: false`，
            // 不剔注释就会被注释满足（假绿）；剔完只剩真实调用能命中 → 翻面必红。
            string exec = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs")).Replace("\r\n", "\n"));
            Assert.Contains("SummonUnitRuntime.Spawn(", exec);
            Assert.Contains("bindTrueBodyWindow: false", exec);
            Assert.Contains("registerInLedger: true", exec);
            // 分叉判据 = HasUnit（有 unit 走真单位，否则原幻影路径零回归）
            Assert.Contains("if (summon.HasUnit)", exec);
            Assert.Contains("BossMechanicRuntime.SpawnSummons(", exec);
            // 非法 unit 必须打警告并明确回落幻影（不静默、也不整块放弃）
            Assert.Contains("SkillSummonUnitCatalog.RejectMessage(", exec);
        }

        [Fact]
        public void SourceLock_SummonUnitImplementsLedgerTarget_AndUnregistersOnDestroy()
        {
            // 账本接口实现（只支持收回：真单位不引爆、不迁移）+ OnDestroy 反登记
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SummonUnitRuntime.cs")).Replace("\r\n", "\n");
            Assert.Contains("class DdBossSummonUnit : MonoBehaviour, IEntityOpTarget", runtime);
            Assert.Contains("public DdEntityOpMask SupportedOps { get { return DdEntityOpMask.Recall; } }", runtime);
            Assert.Contains("DdEntityHandleRuntime.Register(", runtime);
            Assert.Contains("DdEntityHandleRuntime.Unregister(_handle)", runtime);
            Assert.Contains("DdEntityKind.Summon", runtime);
            // 真身窗口判定必须受来源开关管（Boss 传 true / 工坊传 false）
            Assert.Contains("if (_bindTrueBodyWindow && _hadWindowAtSpawn)", runtime);
        }

        [Fact]
        public void SourceLock_SummonUnitParamKeyIsSharedWithEntityKeys()
        {
            // m13 微补 F1/G3：catalog.ParamKey 不得写第二份 "unit" 字面量（转发实体键单源）
            Assert.Equal("unit", SkillEntityParamKeys.Unit);
            Assert.Equal(SkillEntityParamKeys.Unit, SkillSummonUnitCatalog.ParamKey);

            string catalog = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillSummonUnitCatalog.cs")).Replace("\r\n", "\n"));
            Assert.Contains("public const string ParamKey = SkillEntityParamKeys.Unit;", catalog);
            Assert.DoesNotContain("ParamKey = \"unit\"", catalog);
        }

        [Fact]
        public void SourceLock_ExecuteSummonReadsRawParams_NotBundleSummon()
        {
            // m13 微补 G4：ExecuteSummon 必须直读 RawParams——只有这样才能拿到 UnitRaw，
            // 保留「打警告 + 回落幻影，不整块放弃」语义；改读 bundle.Summon 会静默落 Default 丢语义。
            string exec = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs")).Replace("\r\n", "\n"));
            Assert.Contains("SummonParams.TryParse(p.RawParams", exec);
            Assert.Contains("summon.UnitRaw", exec);
            Assert.DoesNotContain(").Summon", exec);

            // 生产侧零消费：全 src 只允许定义处（SkillEntityParams.cs）出现 bundle.Summon 的写入/读取
            string srcDir = Path.Combine(RepoRoot(), "src");
            int consumers = 0;
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.EndsWith("SkillEntityParams.cs", StringComparison.Ordinal)) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                consumers += CountOf(code, ").Summon");
                consumers += CountOf(code, ".Summon =");
            }
            Assert.Equal(0, consumers);
        }


        // ============================================================================================
        // 13. m10 片 1 造型链路接线锁（三审 G2）：机制档覆写要真的逐发传到 SpawnSingle
        // ============================================================================================

        [Fact]
        public void SourceLock_VolleyFanFireShot_PassesPrefabOverrideToOverloadWithContext()
        {
            string runtime = ReadHostSource("BossMechanicRuntime.cs");
            string fireShot = ExtractMethodBody(runtime, "private void FireShot(int index)");

            // ① 逐发把机制档造型覆写透传给**带 ctx 出参**的 8 参重载（5 参便捷重载没有该参数）
            Assert.Contains("SkillPrimitiveRunner.Execute(_caster, _soul, _plan, null, out _, aimPoint, 0f, _prefabOverride);", fireShot);
            // 覆写值来自 profile（表构造期已白名单归一），不是运行时临时拼的字符串
            Assert.Contains("c._prefabOverride = profile.ProjectilePrefab ?? \"\";", runtime);
        }

        [Fact]
        public void SourceLock_RunnerContext_CarriesProjectilePrefabOverride()
        {
            string runner = ReadHostSource("SkillPrimitiveRunner.cs");

            // ② 唯一编排入口（8 参重载）显式接收覆写，并原样落进 ctx（null/"" = 不覆写 = 旧行为）
            Assert.Contains("string projectilePrefabOverride = null)", runner);
            Assert.Contains("ProjectilePrefabOverride = projectilePrefabOverride ?? \"\",", runner);
            // 5 参便捷重载不得自行改写造型（保持旧缺省，调用面零改动）
            Assert.Contains("return Execute(player, soul, plan, skill, out unused, overrideAimPoint);", runner);
        }

        [Fact]
        public void SourceLock_SpawnSingle_VisualPriorityIsCsvThenMechanicThenWeaponThenProcedural()
        {
            string components = ReadHostSource("SkillPrimitiveComponents.cs");
            string body = ExtractMethodBody(components, "private static bool SpawnSingle(");
            string builder = ReadHostSource("SkillProjectileVisualBuilder.cs");

            // ③ 四级优先级顺序（顺序类缺陷只能靠相对位置钉死）
            // 随动记录（联机表现 C · Wave 2 批 B）：原版造型 Attach 段抽到单源 SkillProjectileVisualBuilder；
            // SpawnSingle 仍独有「CSV prefab → 机制档覆写」选择与来源记账，builder 负责「投射物造型 → 武器造型 → 程序化」。
            int csv = body.IndexOf("if (extras.HasPrefab)", StringComparison.Ordinal);
            int mechanic = body.IndexOf("else if (!string.IsNullOrEmpty(ctx.ProjectilePrefabOverride))", StringComparison.Ordinal);
            int build = body.IndexOf("SkillProjectileVisualBuilder.BuildProjectileVisual(go, visualSpec, out mat, out viaPrefab, out viaWeapon)", StringComparison.Ordinal);
            int attachFailedBranch = body.IndexOf("if (visualPrefab.Length > 0 && !viaPrefab)", StringComparison.Ordinal);
            int fallbackReset = attachFailedBranch >= 0
                ? body.IndexOf("visualSource = VisualSourceProcedural;", attachFailedBranch, StringComparison.Ordinal)
                : -1;
            int weapon = body.IndexOf("if (!viaPrefab && viaWeapon)", StringComparison.Ordinal);
            int log = body.IndexOf("LogVisualSourceOnce(visualSource, visualPrefab);", StringComparison.Ordinal);

            Assert.True(csv >= 0, "缺少 CSV prefab 分支");
            Assert.True(mechanic > csv, "机制档覆写必须排在 CSV 之后（CSV 优先）");
            Assert.True(build > mechanic, "取到造型名后才去建造型（builder 内再依次投 prefab → weapon）");
            Assert.True(fallbackReset > build, "Attach 失败要如实回记 procedural");
            Assert.True(weapon > fallbackReset, "weapon_prefab 兜底排在投射物造型之后");
            Assert.True(log > weapon, "造型来源日志必须在全部四级判定之后才打（否则账记的是半成品）");

            // builder 内部顺序：原版投射物 → 原版武器 → 程序化（仅借模型，不带 gameplay）
            int attachPrefab = builder.IndexOf("SkillProjectiles.AttachVanillaProjectileVisual(", StringComparison.Ordinal);
            int attachWeapon = builder.IndexOf("SkillProjectiles.AttachVanillaWeaponVisual(", StringComparison.Ordinal);
            Assert.True(attachPrefab > 0 && attachWeapon > attachPrefab, "builder 内投射物造型必须优先于武器造型");

            // visualSource 记账三档都在（csv / mechanic / procedural），且 weapon 命中仍记 csv（它是一个 CSV 键）
            Assert.Contains("visualSource = VisualSourceMechanic;", body);
            Assert.Contains("visualSource = VisualSourceCsv;", body);
        }

        private static string ReadHostSource(string fileName)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", fileName)).Replace("\r\n", "\n");
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（三审 S1 同族：别再本地抄一份裸配平版）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int found = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (found < 0) return count;
                count++;
                at = found + needle.Length;
            }
        }
    }
}
