using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // B8（mp-world-store spec §4.3 B / §8-B8）：19 条直接写魂数据的管理命令「请求链」路由纯规则直测。
    public sealed class AdminWorldCommandRulesTests
    {
        [Fact]
        public void WorldDataCommandNames_ExactlyThe19FromSpec()
        {
            string[] expected =
            {
                "dd_xp", "dd_absorb", "dd_awaken", "dd_reroll", "dd_mastery", "dd_tune", "dd_absorbring",
                "dd_moveskill", "dd_spiritfull", "dd_learnbyname", "dd_clearcd", "dd_setspirit",
                "dd_setsoul", "dd_clearsoul", "dd_learnskill", "dd_clearskills", "dd_w16test", "dd_w16ally",
                "dd_trimrings"
            };
            Assert.Equal(19, AdminWorldCommandRules.WorldDataCommandCount);
            Assert.Equal(expected.Length, AdminWorldCommandRules.WorldDataCommandNames.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Contains(expected[i], AdminWorldCommandRules.WorldDataCommandNames);
                Assert.True(seen.Add(expected[i]), "命令名不得重复：" + expected[i]);
                Assert.StartsWith("dd_", expected[i]);
                Assert.True(AdminWorldCommandRules.IsWorldDataCommand(expected[i]));
            }
            foreach (string n in AdminWorldCommandRules.WorldDataCommandNames)
            {
                Assert.Contains(n, expected);
            }
        }

        [Fact]
        public void IsWorldDataCommand_RejectsOtherAndNullOrEmpty()
        {
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand(null));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand(""));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand("dd_state"));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand("dd_worldprofiles"));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand("dd_worldunbind"));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand("dd_worldpurge"));
            Assert.False(AdminWorldCommandRules.IsWorldDataCommand("dd_xp "));
            Assert.True(AdminWorldCommandRules.IsWorldDataCommand("dd_xp"));
        }

        [Fact]
        public void DecideRoute_ServerProcessDirect_ElseClientMutation()
        {
            Assert.Equal(AdminWorldCommandRoute.ServerDirect, AdminWorldCommandRules.DecideRoute(true));
            Assert.Equal(AdminWorldCommandRoute.ClientMutation, AdminWorldCommandRules.DecideRoute(false));
        }

        [Fact]
        public void ShouldFlushAfterServerCommand_OnlyServerAndWritable()
        {
            Assert.True(AdminWorldCommandRules.ShouldFlushAfterServerCommand(true, true));
            Assert.False(AdminWorldCommandRules.ShouldFlushAfterServerCommand(true, false));
            Assert.False(AdminWorldCommandRules.ShouldFlushAfterServerCommand(false, true));
            Assert.False(AdminWorldCommandRules.ShouldFlushAfterServerCommand(false, false));
        }

        [Fact]
        public void MapOp_MatchesB5OpTable_AllMappedAreServerAllowed()
        {
            Assert.Equal(WorldMutationOps.OpAddExp, AdminWorldCommandRules.MapOp("dd_xp"));
            Assert.Equal(WorldMutationOps.OpAbsorbRing, AdminWorldCommandRules.MapOp("dd_absorb"));
            Assert.Equal(WorldMutationOps.OpAbsorbRing, AdminWorldCommandRules.MapOp("dd_absorbring"));
            Assert.Equal(WorldMutationOps.OpAwaken, AdminWorldCommandRules.MapOp("dd_awaken"));
            Assert.Equal(WorldMutationOps.OpReroll, AdminWorldCommandRules.MapOp("dd_reroll"));
            Assert.Equal(WorldMutationOps.OpSwitchSoul, AdminWorldCommandRules.MapOp("dd_setsoul"));
            Assert.Equal(WorldMutationOps.OpClearSkillsAll, AdminWorldCommandRules.MapOp("dd_clearskills"));
            Assert.Equal(WorldMutationOps.OpMoveSkillSlot, AdminWorldCommandRules.MapOp("dd_moveskill"));
            Assert.Equal(WorldMutationOps.OpGrantSkill, AdminWorldCommandRules.MapOp("dd_learnskill"));
            Assert.Equal(WorldMutationOps.OpGrantSkill, AdminWorldCommandRules.MapOp("dd_learnbyname"));
            Assert.Equal(WorldMutationOps.OpTuneSet, AdminWorldCommandRules.MapOp("dd_tune"));
            Assert.Equal(WorldMutationOps.OpClearCooldowns, AdminWorldCommandRules.MapOp("dd_clearcd"));
            Assert.Equal(WorldMutationOps.OpSetSpirit, AdminWorldCommandRules.MapOp("dd_setspirit"));
            Assert.Equal(WorldMutationOps.OpSetSpirit, AdminWorldCommandRules.MapOp("dd_spiritfull"));
            // B9（O9）：dd_mastery -> OpSetMastery / dd_trimrings -> OpRemoveRing; 3 debug cmds stay 0.
            Assert.Equal(WorldMutationOps.OpSetMastery, AdminWorldCommandRules.MapOp("dd_mastery"));
            Assert.Equal(WorldMutationOps.OpRemoveRing, AdminWorldCommandRules.MapOp("dd_trimrings"));
            Assert.Equal(0, AdminWorldCommandRules.MapOp("dd_clearsoul"));
            Assert.Equal(0, AdminWorldCommandRules.MapOp("dd_w16test"));
            Assert.Equal(0, AdminWorldCommandRules.MapOp("dd_w16ally"));
            Assert.Equal(0, AdminWorldCommandRules.MapOp("dd_state"));
            Assert.True(AdminWorldCommandRules.IsWorldDataCommand("dd_worldprofiles") == false);

            // 映射到的 op 必须都在 B5 服务器白名单里（否则客机发的意图会被八步准入 OpNotAllowed 拒）
            foreach (string name in AdminWorldCommandRules.WorldDataCommandNames)
            {
                int op = AdminWorldCommandRules.MapOp(name);
                if (op == 0) continue;
                Assert.True(WorldMutationOps.IsKnownOp(op), "op 必须是 B5 已知 op：" + name);
                Assert.True(WorldMutationOps.IsServerAllowed(op), "op 必须在服务器白名单：" + name);
            }
        }

        [Fact]
        public void HasMutationOp_And_WeakOp_Classification()
        {
            int withOp = 0, without = 0;
            foreach (string name in AdminWorldCommandRules.WorldDataCommandNames)
            {
                if (AdminWorldCommandRules.HasMutationOp(name)) withOp++; else without++;
            }
            // B9: 16 with op / 3 without (debug only).
            Assert.Equal(16, withOp);
            Assert.Equal(3, without);
            string[] noOp = AdminWorldCommandRules.CommandsWithoutMutationOp();
            Assert.Equal(3, noOp.Length);
            Assert.Contains("dd_clearsoul", noOp);
            Assert.Contains("dd_w16test", noOp);
            Assert.Contains("dd_w16ally", noOp);
            Assert.DoesNotContain("dd_mastery", noOp);
            Assert.DoesNotContain("dd_trimrings", noOp);

            // P9-a 弱权威：Spirit / Cooldowns 命令
            Assert.True(AdminWorldCommandRules.IsWeakOpForCommand("dd_setspirit"));
            Assert.True(AdminWorldCommandRules.IsWeakOpForCommand("dd_spiritfull"));
            Assert.True(AdminWorldCommandRules.IsWeakOpForCommand("dd_clearcd"));
            Assert.False(AdminWorldCommandRules.IsWeakOpForCommand("dd_xp"));
            Assert.False(AdminWorldCommandRules.IsWeakOpForCommand("dd_mastery"));
            Assert.False(AdminWorldCommandRules.IsWeakOpForCommand("dd_state"));
        }
    }
}
