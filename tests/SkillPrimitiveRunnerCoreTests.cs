using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SkillPrimitiveRunnerCoreTests
    {
        private static SkillPrimitivePlan CompilePlan(
            string targeting,
            string targetParams,
            string delivery,
            string deliveryParams,
            string payloads,
            string school = "强攻",
            string handler = "")
        {
            string csv = string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                + string.Join("|", new[]
                {
                    "W01_T01", "W01", "1", school, "测试原语技", "描述", "tpl",
                    "10", "20", delivery == "channel_hold" ? "8" : "0", "2.0",
                    targeting, targetParams, delivery, deliveryParams, payloads, handler
                }) + "\n";

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "test.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(rows[0], out plan, out error), error);
            return plan;
        }

        private static PassiveSkillEntry PassiveRow(string skillId, string scopeTag, string effects, float year = 10f)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(effects, out effectMap, out error), error);
            var row = new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = "W01",
                Slot = 1,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = PassiveMode.Permanent,
                Trigger = PassiveTrigger.None,
                Condition = SkillParamMap.Empty,
                ScopeTag = scopeTag,
                Effects = effectMap
            };
            return new PassiveSkillEntry(row, year, 1);
        }

        // ---------------- 1. reactive_window + StatusLedger + CombatPipeline 真实管线 ----------------

        [Fact]
        public void ReactiveWindow_WritesParryAndCounterIntoLedger_AndParriesInPipeline()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:W01_A02", "格挡反击", "格挡反击", 1.5f, 2, 180f);
            Assert.Equal(2, reqs.Count);

            for (int i = 0; i < reqs.Count; i++)
            {
                ledger.Apply(reqs[i], 10f);
            }

            Assert.True(ledger.HasActiveCharge(StatusStat.Parry, 10.5f));
            Assert.True(ledger.HasActiveCharge(StatusStat.CounterAttack, 10.5f));

            var packet = new IncomingDamagePacket { Blunt = 100f };
            bool parried;
            float counterDmg;
            var mitigated1 = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, new PlayerDefenseProfile(), isBlocking: true, now: 10.5f, out parried, out counterDmg);

            Assert.True(parried);
            Assert.Equal(180f, counterDmg, 3);
            Assert.Equal(0f, mitigated1.TotalDamage, 3);

            // 第二次充能仍可用（charges=2）
            Assert.True(ledger.HasActiveCharge(StatusStat.Parry, 11.0f));
            var mitigated2 = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, new PlayerDefenseProfile(), isBlocking: true, now: 11.0f, out parried, out counterDmg);
            Assert.True(parried);
            Assert.Equal(180f, counterDmg, 3);
            Assert.Equal(0f, mitigated2.TotalDamage, 3);

            // 两次消耗后不再触发弹反
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 11.1f));
        }

        [Fact]
        public void ReactiveWindow_ExpiresAfterWindowSeconds()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:W18_A01", "盾反", "盾反", 0.8f, 1, 0f);
            Assert.Single(reqs);
            ledger.Apply(reqs[0], 5f);

            Assert.True(ledger.HasActiveCharge(StatusStat.Parry, 5.79f));
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 5.81f));
        }

        [Theory]
        [InlineData(1.5f, 0f, 1.5f)]
        [InlineData(1.5f, 1f, 2.5f)]
        [InlineData(0.8f, 1f, 1.8f)]
        [InlineData(0f, 1f, 1f)]
        [InlineData(-2f, 1f, 1f)]
        [InlineData(1.5f, -1f, 1.5f)]
        public void ComputeReactiveWindow_ExtendsByTrueBodyExtensionOnly(float baseWindow, float ext, float expected)
        {
            Assert.Equal(expected, SkillReactiveRules.ComputeReactiveWindow(baseWindow, ext), 3);
        }

        // ---------------- 2. scope_tag 标签收口 + PassiveEngine 联动 ----------------

        [Fact]
        public void ScopeTagRules_CollectsDeliveryTargetingPayloadAndArchetypeTags()
        {
            SkillPrimitivePlan plan = CompilePlan(
                "enemy_circle_self", "radius=6",
                "channel_hold", "duration=15;interval=0.5;lock_move=1",
                "damage:scale=0.6,type=slash;apply_debuff:stat=slow,value=40,duration=3",
                school: "控制");

            IReadOnlyList<string> tags = SkillScopeTagRules.CollectTags(plan, "fire", "slash", WuhunArchetype.OffenseTwoHanded);

            Assert.Contains("fire", tags);
            Assert.Contains("slash", tags);
            Assert.Contains(PassiveScopeTags.Channel, tags);
            Assert.Contains(PassiveScopeTags.Aoe, tags);
            Assert.Contains(PassiveScopeTags.Control, tags);
            Assert.Contains(PassiveScopeTags.TwoHanded, tags);

            var passives = new List<PassiveSkillEntry>
            {
                PassiveRow("W01_P01", PassiveScopeTags.Channel, "damage_pct=20"),
                PassiveRow("W01_P02", PassiveScopeTags.Aoe, "damage_pct=20"),
                PassiveRow("W01_P03", PassiveScopeTags.Control, "damage_pct=20")
            };

            PassiveScopeModifier mod = PassiveEngine.EvaluateScopeModifier(passives, new PassiveContext { SoulId = "W01" }, "control", tags);
            // 三条均写了 damage_pct 槽位，按 PassiveEngine 双衰减口径分别乘 1.0 / 0.7 / 0.49
            // 三行同取 20（≤ 单键写侧帽 40 = damage_pct 内置 max 10 × 4）：20×1.0 / 20×0.7 / 20×0.49
            Assert.Equal(1.20f, mod.DamageMult, 3);
            Assert.Equal(1.14f, mod.RadiusMult, 3);
            Assert.Equal(1.098f, mod.ControlDurationMult, 3);
        }

        [Fact]
        public void ScopeTagRules_RecognizesProjectileDashShieldAndHealTags()
        {
            SkillPrimitivePlan proj = CompilePlan("enemy_front_single", "range=14", "projectile", "speed=22;pattern=crescent", "damage:scale=1.2");
            Assert.Contains(PassiveScopeTags.Projectile, SkillScopeTagRules.CollectTags(proj, "", "damage", WuhunArchetype.OffenseBow));
            Assert.Contains(PassiveScopeTags.Ranged, SkillScopeTagRules.CollectTags(proj, "", "damage", WuhunArchetype.OffenseBow));

            SkillPrimitivePlan dash = CompilePlan("self", "", "dash_move", "distance=8", "apply_buff:stat=shield_hp,value=100,duration=5");
            IReadOnlyList<string> dashTags = SkillScopeTagRules.CollectTags(dash, "", "damage", WuhunArchetype.OffenseMelee);
            Assert.Contains(PassiveScopeTags.Dash, dashTags);
            Assert.Contains(PassiveScopeTags.Shield, dashTags);

            SkillPrimitivePlan heal = CompilePlan("allies_radius", "radius=10", "instant", "", "heal_resource:resource=hp,ratio=0.2");
            Assert.Contains(PassiveScopeTags.Heal, SkillScopeTagRules.CollectTags(heal, "", "damage", WuhunArchetype.SupportTool));
        }

        [Fact]
        public void ScopeTagRules_NormalizesPickaxeDamageToBluntScope()
        {
            // W15 三把镐技 type=pickaxe：归一为 blunt 后，W15_P03/P08 的 scope_tag=blunt 才能命中。
            SkillPrimitivePlan pick = CompilePlan("enemy_front_single", "range=3.5", "instant", "", "damage:scale=1,type=pickaxe", school: "强攻");
            IReadOnlyList<string> tags = SkillScopeTagRules.CollectTags(pick, "", "damage", WuhunArchetype.SupportTool);

            Assert.Contains(PassiveScopeTags.Blunt, tags);
            Assert.DoesNotContain("pickaxe", tags);

            var passives = new List<PassiveSkillEntry>
            {
                PassiveRow("W15_P03", PassiveScopeTags.Blunt, "damage_pct=6")
            };
            PassiveScopeModifier mod = PassiveEngine.EvaluateScopeModifier(passives, new PassiveContext { SoulId = "W15" }, "强攻", tags);
            Assert.True(mod.DamageMult > 1f);
        }

        // ---------------- 3. dash_move 物理碰撞与防掉虚空纯规则 ----------------

        [Fact]
        public void DashPhysicsRules_StepCountAndSafeAdvanceClampCorrectly()
        {
            Assert.Equal(0, SkillDashPhysicsRules.ComputeStepCount(0f));
            Assert.Equal(1, SkillDashPhysicsRules.ComputeStepCount(0.3f));
            Assert.Equal(16, SkillDashPhysicsRules.ComputeStepCount(8.0f));

            Assert.Equal(0f, SkillDashPhysicsRules.ComputeSafeAdvance(0.1f));
            Assert.Equal(2.75f, SkillDashPhysicsRules.ComputeSafeAdvance(3.0f), 3);
            Assert.Equal(0f, SkillDashPhysicsRules.ComputeSafeAdvance(float.NaN));
        }

        [Fact]
        public void DashPhysicsRules_WalkableSlopeAndVoidCliffChecks()
        {
            Assert.True(SkillDashPhysicsRules.IsWalkableTerrainSlope(true, 0.85f));
            Assert.False(SkillDashPhysicsRules.IsWalkableTerrainSlope(true, 0.45f));
            Assert.False(SkillDashPhysicsRules.IsWalkableTerrainSlope(false, 0.99f));

            Assert.True(SkillDashPhysicsRules.IsGroundStepSafe(true, 10f, 11.2f));
            Assert.True(SkillDashPhysicsRules.IsGroundStepSafe(true, 10f, 5.0f));
            // 无地面（虚空边缘）必须阻止推进
            Assert.False(SkillDashPhysicsRules.IsGroundStepSafe(false, 10f, 10f));
            // 超过爬升上限 / 跌落悬崖上限必须阻止推进
            Assert.False(SkillDashPhysicsRules.IsGroundStepSafe(true, 10f, 12.5f));
            Assert.False(SkillDashPhysicsRules.IsGroundStepSafe(true, 10f, 2.0f));
        }

        // ---------------- 4. 负载倍率 + 全 44 StatusStat 编译直通 ----------------

        [Fact]
        public void PayloadScaleRules_ComputesFallbackAndMultipliers()
        {
            Assert.Equal(1f, SkillPayloadScaleRules.ComputePayloadCoeff(0f, 0f, 1f), 4);
            Assert.Equal(0.35f, SkillPayloadScaleRules.ComputePayloadCoeff(0f, 0f, 1f, SkillPayloadScaleRules.DefaultDotTickScale), 4);
            Assert.Equal(1.2f * 0.5f * 0.85f, SkillPayloadScaleRules.ComputePayloadCoeff(1.2f, 0.5f, 0.85f), 4);
        }

        [Fact]
        public void ApplyBuff_EveryStatusStatCompilesThroughSkillPrimitivePlan()
        {
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                string wire = SkillBuffVocabulary.ToWire(stat);
                SkillPrimitivePlan plan = CompilePlan(
                    "self", "", "instant", "",
                    "apply_buff:stat=" + wire + ",value=12,duration=6");
                Assert.Single(plan.Payloads);
                Assert.True(plan.Payloads[0].HasBuffStat);
                Assert.Equal(stat, plan.Payloads[0].BuffStat);
                Assert.Equal(12f, plan.Payloads[0].Value);
                Assert.Equal(6f, plan.Payloads[0].Duration);
            }
        }
    }
}
