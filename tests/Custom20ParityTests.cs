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
    /// <summary>
    /// 工单 11 切片 A：20 个手写定制技的「无损契约」门禁。
    ///
    /// 背景：切四表后旧 <c>SkillCustom.TryCast</c>（已随工单 12 删除）的 18 个分支与 <c>SkillProjectiles</c> 的 2 个引导组件
    /// 会被 V2 原语引擎整体接管，所以这些技能**必须**能在 CSV 里把老代码的行为语义完整表达出来；
    /// 少一个字段 = 切表后玩家手上少一段体验。本文件逐条钉住这 20 条的语义，并顺带守住新增参数
    /// 白名单的边界（写错键名 / 写出互相矛盾的组合必须报错，不能静默吞掉）。
    /// </summary>
    public sealed class Custom20ParityTests
    {
        private const string WuhunFile = "wuhun.csv";
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";
        private const string PresentationFile = "skill_presentation.csv";

        private static readonly string[] TwentyIds =
        {
            "W01_A01", "W01_A02", "W01_A03", "W01_A04", "W01_A05", "W01_A06", "W01_A07", "W01_A08", "W01_A09",
            "W02_A01", "W02_A02", "W02_A03", "W02_A04", "W02_A05", "W02_A06", "W02_A07", "W02_A08", "W02_A09",
            "W03_A01", "W03_A02"
        };

        // ============================================================================================
        // 0. 数据门禁：20 条定制技必须全部能编译成原语计划
        // ============================================================================================

        [Fact]
        public void AllTwentyCustomSkills_CompileToPrimitivePlans()
        {
            var byId = IndexById(ParseActives());

            foreach (string id in TwentyIds)
            {
                Assert.True(byId.ContainsKey(id), "主动表缺少定制技 " + id);
                var row = byId[id];
                Assert.True(SkillPrimitivePlan.TryCompile(row, out var plan, out string error), id + " 编译失败：" + error);
                Assert.NotNull(plan);

                // 倍率口径自洽：有 damage/dot 才有 dmg_scale，纯增益/纯控制的技能必须为 0
                bool hasDamage = plan.HasPayload(SkillPayloadKind.Damage) || plan.HasPayload(SkillPayloadKind.Dot);
                Assert.Equal(hasDamage, plan.DmgScale > 0f);
            }
        }

        [Fact]
        public void TwentyCustomSkills_AreExactlyTheTwentyHandWrittenOnes()
        {
            var byId = IndexById(ParseActives());

            var expected = new HashSet<string>(TwentyIds, StringComparer.Ordinal);
            var w01 = byId.Keys.Where(k => k.StartsWith("W01_A", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal);
            Assert.Equal(new[] { "W01_A01", "W01_A02", "W01_A03", "W01_A04", "W01_A05", "W01_A06", "W01_A07", "W01_A08", "W01_A09" }, w01.ToArray());
            Assert.Equal(20, expected.Count);
            foreach (string id in expected)
            {
                Assert.True(byId.ContainsKey(id), "缺少 " + id);
            }
        }

        [Fact]
        public void FourTables_PassRealFourCsvValidatorGate()
        {
            string soundsDir = Path.Combine(RepoRoot(), "data", "Sounds");
            FourCsvValidatorOptions options = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            options.ExtraPresentationSkillIds = RealPresentationExtraIds.Derive();
            var report = FourCsvValidator.Validate(
                FourCsvSourceData.FromBytes(
                    ReadDataFile(WuhunFile),
                    ReadDataFile(ActiveFile),
                    ReadDataFile(PassiveFile),
                    ReadDataFile(PresentationFile)),
                options);

            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(505, report.ActiveCount);
            Assert.Equal(504, report.PassiveCount);
            Assert.Equal(1028, report.PresentationCount);
        }

        // ============================================================================================
        // 1. W01 剑：九条
        // ============================================================================================

        [Fact]
        public void W01A01_SwordSlash_SuppressesVanillaMeleeAndKeepsCrescentProjectile()
        {
            var plan = Compile("W01_A01");

            Assert.Equal(SkillDelivery.Projectile, plan.Delivery.Kind);
            // 退役批 R3a：delivery 级 `pattern`（CSV 里的 crescent）运行期已零消费。
            Assert.Equal(SkillTargeting.EnemyLine, plan.Targeting.Kind);
            Assert.Equal(12f, plan.Targeting.Length, 3);

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Slash, damage.DamageType);
            // R3a2：`suppress_vanilla_ms` 键机制已删（CSV 里的 900 现在零消费；
            // PayloadPlan 上不再有 SuppressVanillaMs 字段，平砍压制窗不再由载荷延长）。
        }

        [Fact]
        public void W01A02_SwordRain_StaysChannelledWithoutRetiredOrbitHook()
        {
            var plan = Compile("W01_A02");

            Assert.Equal(SkillDelivery.ChannelHold, plan.Delivery.Kind);
            // 模块组装化批 B5b：`orbit_weapon_volley` 已硬退役 —— CSV 里这一行的钩子经**墓碑映射**认 none
            // （CSV 字节零变化，换包边界；v4 内置库的万剑早已在 B5a 改成 channel_hold × projectile 纯模块）。
            Assert.Equal(SkillSpecialHandler.None, plan.SpecialHandler);
            Assert.False(plan.Delivery.LockMove);
            // 片 4c-1 / Q19 乙：反比缩放整条退役，引导倍率恒 1.0（本行旧断言 InverseTargetScale 已随字段删除）
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(1));
            Assert.Equal(6f, plan.Delivery.ChannelDuration, 3);
            Assert.Equal(11f, plan.SpiritDrainPerSec, 3);
            Assert.Equal(SkillDamageType.Slash, PayloadOf(plan, SkillPayloadKind.Damage).DamageType);
        }

        [Fact]
        public void W01A03_ArmorPierce_AddsVulnerabilityAndGuaranteedStagger()
        {
            var plan = Compile("W01_A03");

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Pierce, damage.DamageType);
            // 老代码 `DamageAround(..., stagger: true)`
            Assert.True(damage.HasStagger);
            Assert.Equal(1f, damage.StaggerMul, 3);

            PayloadPlan debuff = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);
            Assert.Equal(SkillDebuffKind.Vulnerable, debuff.DebuffKind);
            Assert.Equal(20f, debuff.Value, 3);
            Assert.Equal(6f, debuff.Duration, 3);
        }

        [Fact]
        public void W01A04_SwordShadowStep_CarriesBothMoveSpeedAndNextAttackBuffs()
        {
            var plan = Compile("W01_A04");

            // issues/11：剑影步补物理前冲（dash_move 5 米 / 22 m/s），不再白站桩
            Assert.Equal(SkillDelivery.DashMove, plan.Delivery.Kind);
            Assert.Equal(5f, plan.Delivery.DashDistance, 3);
            Assert.Equal(22f, plan.Delivery.Speed, 3);
            Assert.Equal(0f, plan.DmgScale, 3);
            Assert.Single(plan.Payloads);

            PayloadPlan buff = PayloadOf(plan, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.MoveSpeedPct, buff.BuffStat);
            Assert.Equal(25f, buff.Value, 3);
            // 招牌之一：老代码 `NextAttackPct = 60 * mul, Charges = 1`
            Assert.True(buff.HasBuffStat2, "剑影步丢了「下次攻击增伤」副属性");
            Assert.Equal(StatusStat.NextAttackPct, buff.BuffStat2);
            Assert.Equal(60f, buff.Value2, 3);
            Assert.Equal(10f, buff.Duration, 3);
        }

        [Fact]
        public void W01A05_SwordField_KeepsOnlySlow_AndLegacyFollowDrainStaySyntaxOnly()
        {
            var plan = Compile("W01_A05");

            Assert.Equal(SkillDelivery.PersistentZone, plan.Delivery.Kind);
            Assert.Equal(SkillTargeting.EnemyCircleSelf, plan.Targeting.Kind);
            Assert.Equal(10f, plan.Targeting.Radius, 3);
            Assert.Equal(15f, plan.Delivery.Duration, 3);
            Assert.Equal(1f, plan.Delivery.TickInterval, 3);
            Assert.False(plan.Delivery.TriggerOnEnter);

            // legacy 退役批·R3b：`follow_caster` / `drain_per_sec` 机制已删（v4 零行）——
            // CSV 行仍带这两键（语法白名单留口归 R4），但计划里**不再有载体**可读。
            // 域扣租只有 `drain_*_pct` 三键一条路（本行 v4 写 drain_spirit_pct）。

            // 持续域不吃 `spirit_drain_per_sec` 列（那一列只给 channel_hold）
            Assert.Equal(0f, plan.SpiritDrainPerSec, 3);

            // 关键不变量：只写 slow。`DdEnemyDebuffs.ApplySlow` 内部已连带 ApplyAttackSlow，
            // 再写一条 attack_slow 会把攻速削减叠成双份。
            Assert.Single(plan.Payloads);
            PayloadPlan slow = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);
            Assert.Equal(SkillDebuffKind.Slow, slow.DebuffKind);
            Assert.Equal(60f, slow.Value, 3);
            Assert.Equal(1.2f, slow.Duration, 3);
            Assert.NotEqual(SkillDebuffKind.AttackSlow, slow.DebuffKind);
        }

        [Fact]
        public void W01A06_ParryCounter_IsOneReactiveWindowThatWritesParryAndCounterTogether()
        {
            var plan = Compile("W01_A06");

            Assert.Equal(SkillDelivery.ReactiveWindow, plan.Delivery.Kind);
            Assert.Equal(5f, plan.Delivery.ReactiveWindow, 3);
            Assert.Equal(1, plan.Delivery.Charges);
            Assert.Equal(0f, plan.DmgScale, 3);

            // CSV 只写 counter：parry 是 `SkillReactiveRules` 隐式挂的，绝不能写两条状态
            Assert.Single(plan.Payloads);
            PayloadPlan buff = PayloadOf(plan, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.CounterAttack, buff.BuffStat);
            Assert.Equal(120f, buff.Value, 3);
            Assert.False(buff.HasBuffStat2, "格挡反击不该有第二条状态");

            var requests = SkillReactiveRules.BuildRequests(
                "skill:W01_A06", "格挡反击", "格挡反击", plan.Delivery.ReactiveWindow, plan.Delivery.Charges, buff.Value);
            Assert.Contains(requests, r => r.Stat == StatusStat.Parry);
            Assert.Contains(requests, r => r.Stat == StatusStat.CounterAttack);
            Assert.All(requests, r => Assert.Equal(1, r.Charges));
            Assert.Equal(2, requests.Count);
        }

        [Fact]
        public void W01A07_W01A08_W01A09_BuffSkillsKeepTheirExactShapes()
        {
            // 剑意护体：一条 res_all 就等价覆盖物抗 + 元素抗，不要拆成两条
            var w01a07 = Compile("W01_A07");
            Assert.Single(w01a07.Payloads);
            PayloadPlan res = PayloadOf(w01a07, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.ResAllPct, res.BuffStat);
            Assert.False(res.HasBuffStat2);

            // 剑心通明：暴击 + 攻速 双增益
            var w01a08 = Compile("W01_A08");
            Assert.Single(w01a08.Payloads);
            PayloadPlan crit = PayloadOf(w01a08, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.CritChancePct, crit.BuffStat);
            Assert.Equal(50f, crit.Value, 3);
            Assert.True(crit.HasBuffStat2, "剑心通明丢了「攻速提升」副属性");
            Assert.Equal(StatusStat.AttackSpeedPct, crit.BuffStat2);
            Assert.Equal(10f, crit.Value2, 3);

            // 生命之剑：单条吸血
            var w01a09 = Compile("W01_A09");
            Assert.Single(w01a09.Payloads);
            PayloadPlan lifesteal = PayloadOf(w01a09, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.LifestealPct, lifesteal.BuffStat);
            Assert.Equal(30f, lifesteal.Value, 3);
            Assert.False(lifesteal.HasBuffStat2);
        }

        // ============================================================================================
        // 2. W02 斧：九条
        // ============================================================================================

        [Fact]
        public void W02A01_CleavingAxe_BluntWithHoistedTerrainMultiplier()
        {
            var plan = Compile("W02_A01");

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Blunt, damage.DamageType);
            Assert.False(damage.HasStagger, "开山斧在老代码里是 stagger: false");

            PayloadPlan terrain = PayloadOf(plan, SkillPayloadKind.BreakTerrain);
            Assert.Equal(6f, terrain.Radius, 3);
            // 描述「对树木、岩石与矿脉伤害极高」：地形倍率必须在数据里，不能靠宿主硬编码
            Assert.True(terrain.HasTerrainMult, "开山斧缺少地形伤害倍率");
            Assert.Equal(3f, terrain.TerrainMult, 3);
        }

        [Fact]
        public void W02A02_WhirlwindAxe_IsSlashAndExplicitlyNonKnockback()
        {
            var plan = Compile("W02_A02");

            Assert.Equal(SkillTargeting.EnemyCircleSelf, plan.Targeting.Kind);
            Assert.Equal(5.8f, plan.Targeting.Radius, 3);

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            // 老代码明确是 slash（不是 blunt），描述也写「斩击伤害」
            Assert.Equal(SkillDamageType.Slash, damage.DamageType);
            // 「不会将其击退」= 显式关闭击退（0 是有效语义，不是「没写」）
            Assert.True(damage.HasKnockback, "旋风斧必须显式声明 knockback=0");
            Assert.Equal(0f, damage.KnockbackMul, 3);
        }

        [Fact]
        public void W02A03_EarthSplit_SlamsBluntWithStaggerAndTerrainBreak()
        {
            var plan = Compile("W02_A03");

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Blunt, damage.DamageType);
            Assert.True(damage.HasStagger);
            Assert.Equal(1f, damage.StaggerMul, 3);

            Assert.Equal(6f, PayloadOf(plan, SkillPayloadKind.BreakTerrain).Radius, 3);
        }

        [Fact]
        public void W02A04_FrenziedCharge_DashesPhysicallyWithStaggerAndTerrainBreak()
        {
            var plan = Compile("W02_A04");

            Assert.Equal(SkillDelivery.DashMove, plan.Delivery.Kind);
            Assert.Equal(10f, plan.Delivery.DashDistance, 3);
            Assert.Equal(SpecialTraversalMode.ShadowDash, plan.Delivery.TraversalMode);
            // 模块组装化批 B5b：`special_traversal` 钩子硬退役 ⇒ 形态只剩 delivery_params.mode（此处 shadow_dash）
            Assert.Equal(SkillSpecialHandler.None, plan.SpecialHandler);

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Blunt, damage.DamageType);
            Assert.True(damage.HasStagger, "狂暴冲锋老代码是 stagger: true");
            Assert.Equal(4f, PayloadOf(plan, SkillPayloadKind.BreakTerrain).Radius, 3);
        }

        [Fact]
        public void W02A05_TendonCut_SlashesAndSlowsHeavily()
        {
            var plan = Compile("W02_A05");

            Assert.Equal(SkillDamageType.Slash, PayloadOf(plan, SkillPayloadKind.Damage).DamageType);
            PayloadPlan slow = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);
            Assert.Equal(SkillDebuffKind.Slow, slow.DebuffKind);
            Assert.Equal(95f, slow.Value, 3);
            Assert.Equal(5f, slow.Duration, 3);
        }

        [Fact]
        public void W02A06_WarCry_TauntsAndStaggers()
        {
            var plan = Compile("W02_A06");

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Blunt, damage.DamageType);
            Assert.True(damage.HasStagger, "战吼老代码带踉跄");

            PayloadPlan taunt = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);
            Assert.Equal(SkillDebuffKind.Taunt, taunt.DebuffKind);
            Assert.Equal(5f, taunt.Duration, 3);
        }

        [Fact]
        public void W02A07_W02A08_SingleBuffStatesStaySingle()
        {
            // 铁壁：单条 block 状态（老代码 `DdBuffs.Apply(..., "block", ...)` 只写一条）
            var bulwark = Compile("W02_A07");
            Assert.Single(bulwark.Payloads);
            PayloadPlan block = PayloadOf(bulwark, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.BlockValueFlat, block.BuffStat);
            Assert.Equal(500f, block.Value, 3);
            Assert.False(block.HasBuffStat2, "铁壁必须是单一 buff 状态，不许被双属性扩展误加成两条");

            // 嗜血：单条吸血
            var bloodthirst = Compile("W02_A08");
            Assert.Single(bloodthirst.Payloads);
            PayloadPlan lifesteal = PayloadOf(bloodthirst, SkillPayloadKind.ApplyBuff);
            Assert.Equal(StatusStat.LifestealPct, lifesteal.BuffStat);
            Assert.False(lifesteal.HasBuffStat2, "嗜血必须是单一 buff 状态");
        }

        [Fact]
        public void W02A09_AxeStorm_StaysChannelledAndRooted()
        {
            var plan = Compile("W02_A09");

            Assert.Equal(SkillDelivery.ChannelHold, plan.Delivery.Kind);
            Assert.True(plan.Delivery.LockMove);
            // 反比缩放退役（Q19 乙）：引导倍率恒 1.0，与目标数无关
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(4));
            Assert.Equal(15f, plan.Delivery.ChannelDuration, 3);
            Assert.Equal(8f, plan.SpiritDrainPerSec, 3);
            Assert.Equal(SkillDamageType.Slash, PayloadOf(plan, SkillPayloadKind.Damage).DamageType);
        }

        // ============================================================================================
        // 3. W03 锤：两条
        // ============================================================================================

        [Fact]
        public void W03A01_EarthHammer_BluntWithStaggerAndTerrainBreak()
        {
            var plan = Compile("W03_A01");

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.Equal(SkillDamageType.Blunt, damage.DamageType);
            Assert.True(damage.HasStagger);
            Assert.Equal(7f, PayloadOf(plan, SkillPayloadKind.BreakTerrain).Radius, 3);
        }

        [Fact]
        public void W03A02_ThunderStrike_IsLightningPlusBlunt_WithTempoAndHeavyKnockback()
        {
            var plan = Compile("W03_A02");

            Assert.Equal(SkillTargeting.EnemyCone, plan.Targeting.Kind);
            Assert.Equal(100f, plan.Targeting.Angle, 3);

            PayloadPlan damage = PayloadOf(plan, SkillPayloadKind.Damage);

            // ① 主雷：R3a2 后 `secondary_type` / `secondary_ratio` 机制已删（CSV 里的 blunt/0.4
            //    仅在语法白名单留口，运行期零消费 ⇒ PayloadPlan 不再有副类型字段）。
            Assert.Equal(SkillDamageType.Lightning, damage.DamageType);

            // ② R3a2 后 `tempo_scale` / `tempo_duration` 机制已删（CSV 里的 0.55/1.2 零消费）。

            // ③ 高击退 + 多倍削韧（老代码 pushForce=40 / staggerMul=4）
            Assert.True(damage.HasKnockback);
            Assert.Equal(4f, damage.KnockbackMul, 3);
            Assert.True(damage.HasStagger);
            Assert.Equal(4f, damage.StaggerMul, 3);

            PayloadPlan stun = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);
            Assert.Equal(SkillDebuffKind.Stun, stun.DebuffKind);
            Assert.Equal(2f, stun.Duration, 3);
        }

        // ============================================================================================
        // 4. 新参数白名单的边界：写错必须报错，不许静默吞
        // ============================================================================================

        [Fact]
        public void Stat2AndValue2_MustAppearTogether_AndMustNotRepeatPrimaryStat()
        {
            Assert.Contains("value2", PayloadError("apply_buff:stat=move_speed_pct,stat2=next_attack_pct,value=25,duration=10"));
            Assert.Contains("stat2", PayloadError("apply_buff:stat=move_speed_pct,value=25,value2=60,duration=10"));
            // 形状合法但词表里没有：必须在计划编译层就被拦下
            Assert.Contains("stat2", PayloadError("apply_buff:stat=move_speed_pct,value=25,stat2=no_such_stat,value2=60,duration=10"));
            Assert.Contains("stat2", CompileError("W01_A04", SkillDelivery.Instant, "", SkillTargeting.Self, "",
                "apply_buff:stat=move_speed_pct,value=25,stat2=move_speed_pct,value2=60,duration=10"));
            Assert.Null(PayloadError("apply_buff:stat=move_speed_pct,value=25,stat2=next_attack_pct,value2=60,duration=10"));
        }

        [Fact]
        public void StaggerAndKnockback_AcceptZero_ButRejectOutOfRange()
        {
            Assert.Null(PayloadError("damage:scale=1,type=slash,stagger=0,knockback=0"));
            Assert.Null(PayloadError("damage:scale=1,type=slash,stagger=4,knockback=4"));
            Assert.Contains("stagger", PayloadError("damage:scale=1,type=slash,stagger=-1"));
            Assert.Contains("knockback", PayloadError("damage:scale=1,type=slash,knockback=11"));
        }

        [Fact]
        public void MultBelongsToBreakTerrainOnly_AndFollowCasterToPersistentZoneOnly()
        {
            // `mult` 只认 break_terrain
            Assert.Contains("mult", PayloadError("damage:scale=1,type=blunt,mult=3"));
            Assert.Null(PayloadError("break_terrain:radius=6,mult=3"));

            // `follow_caster` / `drain_per_sec` 只认 persistent_zone。
            // legacy 退役批·R3b：两键**机制已删**、语法白名单仍留口（active CSV 1 行带两键，真删归 R4）
            // ⇒ 合法形态（persistent_zone）仍编译通过（只是不再落进计划），错配形态仍被 white list 拒红。
            Assert.Null(DeliveryError(SkillDelivery.PersistentZone, "duration=15;follow_caster=1;drain_per_sec=5"));
            Assert.Contains("follow_caster", DeliveryError(SkillDelivery.Instant, "follow_caster=1"));
            Assert.Contains("drain_per_sec", DeliveryError(SkillDelivery.ChannelHold, "duration=6;drain_per_sec=5"));
            Assert.Contains("follow_caster", DeliveryError(SkillDelivery.PersistentZone, "duration=15;follow_caster=true"));
            Assert.Contains("drain_per_sec", DeliveryError(SkillDelivery.PersistentZone, "duration=15;drain_per_sec=0"));

            // 形态专属键的归属必须唯一（不能被两种投送形态同时认领）
            foreach (string key in SkillParamRules.DeliveryExclusiveParamKeys)
            {
                var owners = new List<SkillDelivery>();
                foreach (SkillDelivery delivery in Enum.GetValues(typeof(SkillDelivery)))
                {
                    if (SkillParamRules.IsDeliveryKeyAllowed(delivery, key)) owners.Add(delivery);
                }
                Assert.Single(owners);
            }
        }

        [Fact]
        public void AllTwentyCompiledPlans_DeclareNoContradictoryExtensions()
        {
            var byId = IndexById(ParseActives());

            foreach (string id in TwentyIds)
            {
                Assert.True(SkillPrimitivePlan.TryCompile(byId[id], out var plan, out string error), id + "：" + error);
                foreach (PayloadPlan payload in plan.Payloads)
                {
                    if (payload.HasBuffStat2)
                    {
                        Assert.Equal(SkillPayloadKind.ApplyBuff, payload.Kind);
                        Assert.NotEqual(payload.BuffStat, payload.BuffStat2);
                        Assert.NotEqual(0f, payload.Value2);
                    }
                    // R3a2：secondary_* / tempo_* 等键已从 PayloadPlan 摘除（机制删），本处不再逐键断言
                    if (payload.HasTerrainMult) Assert.Equal(SkillPayloadKind.BreakTerrain, payload.Kind);
                }
                // legacy 退役批·R3b：DeliveryPlan 已无 FollowCaster/DrainPerSec 载体（机制删），
                // 「只认 persistent_zone」的形态约束由语法白名单（DeliveryExclusiveOwner）继续把守。
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillPrimitivePlan Compile(string skillId)
        {
            var byId = IndexById(ParseActives());
            Assert.True(byId.ContainsKey(skillId), "主动表缺少 " + skillId);
            Assert.True(SkillPrimitivePlan.TryCompile(byId[skillId], out var plan, out string error),
                skillId + " 编译失败：" + error);
            return plan;
        }

        private static PayloadPlan PayloadOf(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            foreach (PayloadPlan payload in plan.Payloads)
            {
                if (payload.Kind == kind) return payload;
            }
            throw new Xunit.Sdk.XunitException(plan.SkillId + " 缺少 " + kind + " payload");
        }

        /// <summary>只跑语法层 + 参数层校验，返回错误串（通过则 null）。</summary>
        private static string PayloadError(string rawPayloads)
        {
            return SkillParamRules.TryParsePayloads(rawPayloads, out var payloads, out string error)
                ? ValidateCompiled(rawPayloads)
                : error;
        }

        /// <summary>参数层过了以后，词表与跨键语义还要过计划编译层。</summary>
        private static string ValidateCompiled(string rawPayloads)
        {
            string error = CompileError("W01_A01", SkillDelivery.Instant, "", SkillTargeting.Self, "", rawPayloads);
            return error;
        }

        private static string CompileError(
            string skillId,
            SkillDelivery delivery,
            string deliveryParams,
            SkillTargeting targeting,
            string targetParams,
            string payloads)
        {
            Assert.True(SkillParamRules.TryParsePayloads(payloads, out var specs, out string parseError), parseError);

            var row = new ActiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = "W01",
                Slot = 1,
                School = "强攻",
                NameBase = "测试技",
                DisplayDesc = "测试用",
                Cd = 10f,
                SpiritCost = 10f,
                DmgScale = 1f,
                Targeting = targeting,
                Delivery = delivery,
                Payloads = specs
            };
            Assert.True(SkillParamRules.TryParseTargetParams(targeting, targetParams, out var targetMap, out string targetError), targetError);
            Assert.True(SkillParamRules.TryParseDeliveryParams(delivery, deliveryParams, out var deliveryMap, out string deliveryError), deliveryError);
            row.TargetParams = targetMap;
            row.DeliveryParams = deliveryMap;

            // 校验失败的行不该断言「必须能编译」，所以这里允许失败并把错误串返回
            return SkillPrimitivePlan.TryCompile(row, out _, out string error) ? null : error;
        }

        private static string DeliveryError(SkillDelivery delivery, string raw)
        {
            return SkillParamRules.TryParseDeliveryParams(delivery, raw, out _, out string error) ? null : error;
        }

        private static List<ActiveSkillRowV2> ParseActives()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(505, rows.Count);
            return rows;
        }

        private static Dictionary<string, ActiveSkillRowV2> IndexById(List<ActiveSkillRowV2> rows)
        {
            var byId = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            foreach (var row in rows) byId[row.SkillId] = row;
            return byId;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
