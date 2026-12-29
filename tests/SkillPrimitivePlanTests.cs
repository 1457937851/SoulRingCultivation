using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 原语计划编译：一行 `|`-CSV 主动魂技 ⇒ 不可变强类型计划。
    // 这里从 CSV 真实入口（SkillCsvV2Parser）喂行，保证「解析 → 编译」是同一条缝。
    public sealed class SkillPrimitivePlanTests
    {
        private static string CsvRow(
            string skillId,
            string targeting,
            string targetParams,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler = "")
        {
            return string.Join("|", new[]
            {
                skillId, "W01", "1", "强攻", "测试技", "说明文本", "tpl_blade",
                "10", "20", "0", "1.2", targeting, targetParams, delivery, deliveryParams, payloads, handler
            });
        }

        private static ActiveSkillRowV2 Row(
            string targeting,
            string targetParams,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler = "")
        {
            string row = CsvRow("W01_A01", targeting, targetParams, delivery, deliveryParams, payloads, handler);
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(SkillV2Fixture.ActiveHeader + "\n" + row + "\n", "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);
            return rows[0];
        }

        private static SkillPrimitivePlan Compile(
            string targeting,
            string targetParams,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler = "")
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(targeting, targetParams, delivery, deliveryParams, payloads, handler), out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        private static string CompileError(
            string targeting,
            string targetParams,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler = "")
        {
            SkillPrimitivePlan plan;
            string error;
            bool ok = SkillPrimitivePlan.TryCompile(Row(targeting, targetParams, delivery, deliveryParams, payloads, handler), out plan, out error);
            Assert.False(ok);
            Assert.Null(plan);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        // ---------------- 元数据透传 ----------------

        [Fact]
        public void Compile_CarriesRowMetadata()
        {
            SkillPrimitivePlan plan = Compile("self", "", "instant", "", "damage:scale=1.4,type=slash");
            Assert.Equal("W01_A01", plan.SkillId);
            Assert.Equal("W01", plan.WuhunId);
            Assert.Equal(1, plan.Slot);
            Assert.Equal("强攻", plan.School);
            Assert.Equal(10f, plan.Cd);
            Assert.Equal(20f, plan.SpiritCost);
            Assert.Equal(0f, plan.SpiritDrainPerSec);
            Assert.Equal(1.2f, plan.DmgScale);
            Assert.True(plan.HasPayload(SkillPayloadKind.Damage));
            Assert.Single(plan.Payloads);
        }

        // ---------------- channel_hold 引导 ----------------

        [Fact]
        public void ChannelHold_CompilesDurationLockMoveAndInverseScale()
        {
            SkillPrimitivePlan plan = Compile(
                "enemy_circle_self", "radius=6.5", "channel_hold",
                "duration=20;interval=0.5;lock_move=1;inverse_target_scale=1;radius=5.5",
                "damage:scale=0.55");
            Assert.Equal(SkillDelivery.ChannelHold, plan.Delivery.Kind);
            Assert.Equal(20f, plan.Delivery.ChannelDuration);
            Assert.Equal(0.5f, plan.Delivery.TickInterval);
            Assert.True(plan.Delivery.LockMove);
            Assert.Equal(5.5f, plan.Delivery.Radius);
        }

        [Fact]
        public void ChannelHold_InverseScaleKeyNoLongerHasAFieldToLandIn()
        {
            // 片 4c-1 / Q19 乙：`inverse_target_scale` 整键退役（旧字段 InverseTargetScale 同批删除）。
            // 旧数据带不带这个键，编译结果都一样（引导倍率恒 1.0）；此处锁住「编译不因此报错」+
            // 「类型上已无该字段」（反射断言，防止有人把字段静默改回来）。
            SkillPrimitivePlan withKey = Compile("self", "", "channel_hold",
                "duration=15;inverse_target_scale=1", "damage:scale=0.5");
            SkillPrimitivePlan withoutKey = Compile("self", "", "channel_hold",
                "duration=15", "damage:scale=0.5");
            Assert.Equal(SkillDelivery.ChannelHold, withKey.Delivery.Kind);
            Assert.Equal(SkillDelivery.ChannelHold, withoutKey.Delivery.Kind);
            Assert.Null(typeof(DeliveryPlan).GetField("InverseTargetScale"));
            // lock_move 缺省是不锁移动
            Assert.False(withoutKey.Delivery.LockMove);
        }

        // ---------------- persistent_zone 踩踏陷阱 ----------------

        [Fact]
        public void PersistentZone_CompilesTriggerOnEnterAndTickInterval()
        {
            SkillPrimitivePlan trap = Compile(
                "enemy_circle_point", "radius=3", "persistent_zone",
                "duration=6;radius=3;trigger_on_enter=1;tick_interval=1.5",
                "damage:scale=1,type=frost");
            Assert.Equal(SkillDelivery.PersistentZone, trap.Delivery.Kind);
            Assert.True(trap.Delivery.TriggerOnEnter);
            Assert.Equal(1.5f, trap.Delivery.TickInterval);
            Assert.Equal(6f, trap.Delivery.Duration);

            // 没写 tick_interval 时回退到通用 interval（脉冲域的老写法继续可用）
            SkillPrimitivePlan pulse = Compile(
                "enemy_circle_self", "radius=5", "persistent_zone",
                "duration=8;radius=5;interval=2",
                "damage:scale=1");
            Assert.False(pulse.Delivery.TriggerOnEnter);
            Assert.Equal(2f, pulse.Delivery.TickInterval);
        }

        // ---------------- projectile 弹道预设（退役批 R3a：pattern / spread_deg 机制已删） ----------------

        [Fact]
        public void Projectile_PatternKeyIsToleratedButNotConsumed_SpreadIsGone()
        {
            // 语法白名单留口（active CSV 仍有 pattern 行；R4c 乙案永久留口），
            // 但运行期已零消费：编译照样通过，只是键被忽略。
            SkillPrimitivePlan crescent = Compile(
                "enemy_front_single", "range=12", "projectile",
                "speed=22;pattern=crescent", "damage:scale=1.1,type=slash");
            Assert.Equal(22f, crescent.Delivery.Speed);
            Assert.Equal(0f, crescent.Delivery.SplashRadius);

            // R4a：`spread_deg` 已真删（CSV 3 行改写 + 语法白名单摘除）⇒ 现在写它是**编译红**，
            // 不再是「静默忽略」——这正是「真删」与「留口」的区别。
            SkillParamMap rejected;
            string spreadError;
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=22;pattern=crescent;spread_deg=45", out rejected, out spreadError));
            Assert.Contains("spread_deg", spreadError);

            SkillPrimitivePlan splash = Compile(
                "enemy_circle_point", "radius=4", "projectile",
                "speed=20;splash_radius=2.5", "damage:scale=1");
            Assert.Equal(2.5f, splash.Delivery.SplashRadius);

            SkillPrimitivePlan pierce = Compile(
                "enemy_line", "length=14", "projectile",
                "speed=30;pierce=1", "damage:scale=1");
            Assert.True(pierce.Delivery.Pierce);
        }

        [Fact]
        public void Projectile_DefaultsDoNotPierceOrSplash()
        {
            SkillPrimitivePlan plan = Compile("enemy_front_single", "range=10", "projectile", "speed=20", "damage:scale=1");
            Assert.False(plan.Delivery.Pierce);
            Assert.Equal(0f, plan.Delivery.SplashRadius);
        }

        // ---------------- 其余投送的强类型别名 ----------------

        [Fact]
        public void ChainJump_CompilesChainCount()
        {
            SkillPrimitivePlan plan = Compile("enemy_circle_self", "radius=6", "chain_jump", "count=4;radius=7;interval=0.15", "damage:scale=0.9,type=lightning");
            Assert.Equal(4, plan.Delivery.ChainCount);
            Assert.Equal(7f, plan.Delivery.Radius);
            Assert.Equal(0.15f, plan.Delivery.Interval);
        }

        [Fact]
        public void DashMove_CompilesDashDistance()
        {
            SkillPrimitivePlan plan = Compile("enemy_line", "length=6", "dash_move", "distance=8", "damage:scale=1.2");
            Assert.Equal(8f, plan.Delivery.DashDistance);
        }

        [Fact]
        public void ReactiveWindow_CompilesWindowAndCharges()
        {
            SkillPrimitivePlan plan = Compile("self", "", "reactive_window", "window=1.2;charges=2", "cleanse:type=all");
            Assert.Equal(1.2f, plan.Delivery.ReactiveWindow);
            Assert.Equal(2, plan.Delivery.Charges);
        }

        [Fact]
        public void Instant_HasNoDeliveryKnobs()
        {
            SkillPrimitivePlan plan = Compile("self", "", "instant", "", "apply_buff:stat=damage_pct,value=20,duration=10");
            Assert.Equal(SkillDelivery.Instant, plan.Delivery.Kind);
            Assert.Equal(0, plan.Delivery.Count);
            Assert.False(plan.Delivery.LockMove);
            Assert.False(plan.Delivery.TriggerOnEnter);
        }

        // ---------------- 选敌计划收敛 ----------------

        [Fact]
        public void TargetingPlan_OnlyKeepsKeysOwnedByThatTargeting()
        {
            // 白名单全局放行，但 enemy_cone 不读 radius，否则会出现两种解释
            SkillPrimitivePlan cone = Compile(
                "enemy_cone", "angle=90;range=8;radius=5", "instant", "", "damage:scale=1");
            Assert.Equal(SkillTargeting.EnemyCone, cone.Targeting.Kind);
            Assert.Equal(90f, cone.Targeting.Angle);
            Assert.True(cone.Targeting.HasAngle);
            Assert.Equal(8f, cone.Targeting.Range);
            Assert.Equal(0f, cone.Targeting.Radius);
            Assert.False(cone.Targeting.IsSphereQuery);
        }

        [Fact]
        public void TargetingPlan_FrontSingleCarriesRangeAndNoAngle()
        {
            // 退役批 R3a：目标上限 max_targets 机制已删；「单体只取 1 个」由 SkillTargetQuery 的单体族闸
            // （singleOnly）收口，计划层不再带目标数字段。
            SkillPrimitivePlan plan = Compile("enemy_front_single", "range=6", "instant", "", "damage:scale=1");
            Assert.False(plan.Targeting.HasAngle);
            Assert.Equal(6f, plan.Targeting.Range);
        }

        [Fact]
        public void TargetingPlan_LineDefaultsToDamageLineWidth()
        {
            SkillPrimitivePlan dflt = Compile("enemy_line", "length=10", "instant", "", "damage:scale=1");
            Assert.Equal(SkillTargetQuery.DefaultLineWidth, dflt.Targeting.Width);
            Assert.Equal(10f, dflt.Targeting.Length);

            SkillPrimitivePlan narrow = Compile("enemy_line", "length=10;width=1.5", "instant", "", "damage:scale=1");
            Assert.Equal(1.5f, narrow.Targeting.Width);
        }

        [Fact]
        public void TargetingPlan_WorldTerrainIsASphereQuery()
        {
            SkillPrimitivePlan plan = Compile("world_terrain", "radius=4.5;range=12", "instant", "", "break_terrain:radius=4.5");
            Assert.True(plan.Targeting.IsSphereQuery);
            Assert.Equal(4.5f, plan.Targeting.Radius);
            Assert.Equal(12f, plan.Targeting.Range);
        }

        [Fact]
        public void TargetingPlan_EnemyCirclePointPreservesRange()
        {
            SkillPrimitivePlan plan = Compile("enemy_circle_point", "radius=5;range=14", "instant", "", "damage:scale=1");
            Assert.Equal(5f, plan.Targeting.Radius);
            Assert.Equal(14f, plan.Targeting.Range);
        }

        // ---------------- 四个符号键落成闭集 ----------------

        [Fact]
        public void DebuffStat_IsMappedToTheClosedSet()
        {
            SkillPrimitivePlan plan = Compile("enemy_circle_self", "radius=6", "instant", "", "apply_debuff:stat=taunt,duration=3");
            PayloadPlan payload = plan.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyDebuff, payload.Kind);
            Assert.True(payload.HasDebuffKind);
            Assert.Equal(SkillDebuffKind.Taunt, payload.DebuffKind);
            Assert.Equal(3f, payload.Duration);
        }

        [Fact]
        public void DebuffStat_UnknownSymbolFailsCompile()
        {
            string error = CompileError("enemy_circle_self", "radius=6", "instant", "", "apply_debuff:stat=banana,duration=3");
            Assert.Contains("减益词表", error);
            Assert.Contains("taunt", error);
        }

        [Fact]
        public void HealResource_RequiresKnownResource()
        {
            SkillPrimitivePlan plan = Compile("allies_radius", "radius=10", "instant", "", "heal_resource:resource=spirit,amount=25");
            Assert.True(plan.Payloads[0].HasResource);
            Assert.Equal(SkillResourceKind.Spirit, plan.Payloads[0].Resource);
            Assert.Equal(25f, plan.Payloads[0].Amount);

            Assert.Contains("资源词表", CompileError("allies_radius", "radius=10", "instant", "", "heal_resource:resource=mana,amount=25"));
        }

        [Fact]
        public void CleanseScope_ParsesAndDefaultsToAll()
        {
            SkillPrimitivePlan vanilla = Compile("self", "", "instant", "", "cleanse:type=vanilla,count=2");
            Assert.True(vanilla.Payloads[0].HasCleanseScope);
            Assert.Equal(SkillCleanseScope.Vanilla, vanilla.Payloads[0].CleanseScope);
            Assert.Equal(2, vanilla.Payloads[0].Count);

            // 不写 type ⇒ 全清（自定义 + 原版），这是最保守的语义
            SkillPrimitivePlan all = Compile("self", "", "instant", "", "cleanse");
            Assert.False(all.Payloads[0].HasCleanseScope);
            Assert.Equal(SkillCleanseScope.All, all.Payloads[0].CleanseScope);

            Assert.Contains("净化词表", CompileError("self", "", "instant", "", "cleanse:type=poison"));
        }

        [Fact]
        public void DamageType_IsMappedToTheClosedSet()
        {
            SkillPrimitivePlan plan = Compile("enemy_circle_self", "radius=8", "instant", "", "damage:scale=1.5,type=frost");
            Assert.True(plan.Payloads[0].HasDamageType);
            Assert.Equal(SkillDamageType.Frost, plan.Payloads[0].DamageType);
            Assert.Equal(1.5f, plan.Payloads[0].Scale);

            // 没写 type ⇒ 交给宿主按武魂默认元素决定
            SkillPrimitivePlan noType = Compile("enemy_circle_self", "radius=8", "instant", "", "damage:scale=1.5");
            Assert.False(noType.Payloads[0].HasDamageType);

            Assert.Contains("伤害类型词表", CompileError("enemy_circle_self", "radius=8", "instant", "", "damage:scale=1.5,type=holy"));
        }

        [Fact]
        public void BuffStat_IsMappedToLedgerStatusStat()
        {
            SkillPrimitivePlan plan = Compile("allies_radius", "radius=12", "instant", "", "apply_buff:stat=attack_speed_pct,value=25,duration=8,max_stacks=2");
            PayloadPlan payload = plan.Payloads[0];
            Assert.True(payload.HasBuffStat);
            Assert.Equal(StatusStat.AttackSpeedPct, payload.BuffStat);
            Assert.Equal(25f, payload.Value);
            Assert.Equal(8f, payload.Duration);
            Assert.Equal(2, payload.MaxStacks);
            Assert.False(payload.HasDebuffKind);

            Assert.Contains("增益词表", CompileError("allies_radius", "radius=12", "instant", "", "apply_buff:stat=atk_speed,value=25"));
        }

        [Fact]
        public void SetCooldownOrFlag_KeepsFreeFormFlagName()
        {
            SkillPrimitivePlan plan = Compile("self", "", "instant", "", "set_cooldown_or_flag:flag=w16_build,cooldown=8,value=50");
            Assert.Equal("w16_build", plan.Payloads[0].FlagRaw);
            Assert.Equal(8f, plan.Payloads[0].Cooldown);
            Assert.Equal(50f, plan.Payloads[0].Value);
        }

        [Fact]
        public void AllyDamageShare_KeepsRatioAndRadius_WithEmptyHandlerCell()
        {
            // 退役批 R4b：`special_handler=ally_damage_share` 一档已从 CSV **真改清空**（写回即解析硬错），
            // 而 **载荷 kind `ally_damage_share` 仍然开放**（分摊能力由载荷驱动），ratio/radius 一字不动。
            SkillPrimitivePlan plan = Compile(
                "allies_radius", "radius=14", "reactive_window", "window=2;charges=1",
                "ally_damage_share:ratio=0.3,radius=14");
            Assert.Equal(SkillSpecialHandler.None, plan.SpecialHandler);
            Assert.Equal(0.3f, plan.Payloads[0].Ratio);
            Assert.Equal(14f, plan.Payloads[0].Radius);
        }

        [Fact]
        public void SpecialHandler_IsPassedThrough()
        {
            SkillPrimitivePlan plan = Compile("world_terrain", "radius=6", "instant", "", "break_terrain:radius=6", "valheim_world_hook");
            Assert.Equal(SkillSpecialHandler.ValheimWorldHook, plan.SpecialHandler);
        }

        // ---------------- 编译期守门 ----------------

        [Fact]
        public void Compile_RejectsConcreteDeliveryKeyOnAnotherDelivery()
        {
            // CSV 解析阶段会先报错；这里验证「手搓行绕过解析器」时计划编译仍然守得住形态归属
            List<SkillPayloadSpec> payloads;
            string payloadError;
            Assert.True(SkillParamRules.TryParsePayloads("damage:scale=1", out payloads, out payloadError), payloadError);

            var row = new ActiveSkillRowV2
            {
                SkillId = "W01_X02",
                Targeting = SkillTargeting.EnemyCirclePoint,
                TargetParams = SkillParamMap.FromDictionary(new Dictionary<string, string> { { "radius", "3" } }, "radius=3"),
                Delivery = SkillDelivery.PersistentZone,
                DeliveryParams = SkillParamMap.FromDictionary(
                    new Dictionary<string, string> { { "duration", "6" }, { "pattern", "linear" } },
                    "duration=6;pattern=linear"),
                Payloads = payloads
            };

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("pattern", error);
            Assert.Contains("projectile", error);
        }

        [Fact]
        public void Compile_RejectsEmptyPayloadListAndNullRow()
        {
            var row = new ActiveSkillRowV2
            {
                SkillId = "W01_X01",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillPayloadSpec>()
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("payloads", error);

            Assert.False(SkillPrimitivePlan.TryCompile(null, out plan, out error));
            Assert.Null(plan);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Compile_ErrorMentionsSkillIdAndLine()
        {
            string error = CompileError("enemy_circle_self", "radius=6", "instant", "", "apply_debuff:stat=banana,duration=3");
            Assert.Contains("W01_A01", error);
            Assert.Contains("第 2 行", error);
        }

        // ---------------- 不可变性 ----------------

        [Fact]
        public void CompiledPlan_IsAnImmutableSnapshot()
        {
            ActiveSkillRowV2 row = Row("enemy_circle_self", "radius=8", "instant", "", "damage:scale=1.5,type=fire");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            // 编译完成后再改源行，计划里的一切都不受影响
            row.Payloads.Clear();
            row.DeliveryParams = SkillParamMap.Empty;
            row.SkillId = "MUTATED";

            Assert.Equal("W01_A01", plan.SkillId);
            Assert.Single(plan.Payloads);
            Assert.Equal(SkillDamageType.Fire, plan.Payloads[0].DamageType);
            Assert.NotNull(plan.Targeting);
            Assert.NotNull(plan.Delivery);
        }
    }
}
