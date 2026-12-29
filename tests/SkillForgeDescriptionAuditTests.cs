using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 自动描述生成器审计批（2026-12-22）：模板与运行期同源（Resolve / Parse / Effective*），
    // 保证任何合法甚至自相矛盾的输入组合都不会生成前后矛盾/假话描述。
    //
    // 口径（尘拍板）：先用运行期同一份 Resolve 求出结算后的规格，再用结算结果造句 ——
    //   · 运行期忽略的字段（如 time 窗下的 WindowCount / stun 的 value）不出句；
    //   · 运行期钳制/回落的字段（≤0 的时长/间隔/倍率/幅度、越界枚举）按生效值造句，不印原脏值；
    //   · 运行期整块拒绝的脏输入（launch Dirty / redirect 解析失败 / teleport 目的地非法）不出「生效」假句。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeDescriptionAuditTests
    {
        private static SkillDefV3 ActiveDef()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static SkillDefV3 WithPayload(SkillPayloadKind kind, params string[] kv)
        {
            var def = ActiveDef();
            def.Payloads.Add(Payload(kind, kv));
            return def;
        }

        // ============================================================================================
        // ① 赋能窗口：time 同时给 WindowCount / count=0 / 负值脏配置
        // ============================================================================================

        [Fact]
        public void Empower_TimeWindow_IgnoresWindowCount_AndCountZeroIsUnlimited()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 6f, WindowCount = 9 };
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("进入赋能状态，持续 6 秒", desc);
            Assert.DoesNotContain("接下来", desc);
            Assert.DoesNotContain("9 次", desc);

            def.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowTime = 0f, WindowCount = 0 };
            string unlimited = SkillForgeDescription.Generate(def);
            Assert.Contains("进入赋能状态", unlimited);
            Assert.DoesNotContain("接下来", unlimited);
            Assert.DoesNotContain("0 次", unlimited);
            Assert.DoesNotContain("持续", unlimited);
        }

        [Fact]
        public void Empower_DirtyConfig_RuntimeRefusesToArm_NoEnterSentence()
        {
            // 负时间 / 负次数 / 越界枚举 / 非法 repeat ⇒ SkillEmpowerRules.Resolve 置 Dirty ⇒ Openable=false（不武装）。
            var dirtyCases = new[]
            {
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = -1f },
                new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = -2 },
                new SkillDefEmpowerV3 { WindowType = (SkillDefWindowType)99, WindowTime = 5f },
            };
            foreach (SkillDefEmpowerV3 emp in dirtyCases)
            {
                var def = ActiveDef();
                def.Delivery = SkillDelivery.Empower;
                def.Empower = emp;
                string desc = SkillForgeDescription.Generate(def);
                Assert.Equal("赋能配置无效，不会生效", desc);
                Assert.DoesNotContain("进入赋能状态", desc);
                Assert.DoesNotContain("-1 秒", desc);
                Assert.DoesNotContain("-2", desc);
            }

            // time 模式不消费 WindowCount ⇒ 负 count 不连坐（不置 Dirty）：仍按时间窗生效
            var ignore = ActiveDef();
            ignore.Delivery = SkillDelivery.Empower;
            ignore.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f, WindowCount = -3 };
            string ok = SkillForgeDescription.Generate(ignore);
            Assert.Contains("进入赋能状态，持续 5 秒", ok);
            Assert.DoesNotContain("-3", ok);
        }

        [Fact]
        public void Empower_HitRadiusAndTerrainMult_UseResolvedSpecClamp_AndWeaponGateUsesAnd()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 5f,
                HitRadius = 999f,
                TerrainMult = 9f,
            };
            def.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.MeleeOnly,
                Hands = SkillWeaponHands.One,
                SkillTypes = "swords",
            };
            string desc = SkillForgeDescription.Generate(def);
            Assert.DoesNotContain("999", desc);
            Assert.Contains("波及目标周围 " + SkillParamSyntax.Fmt(SkillEmpowerRules.HitRadiusMax) + " 米内的敌人", desc);
            Assert.Contains("对岩石/矿石伤害 ×3", desc);
            Assert.DoesNotContain("×9", desc);
            // 三条件 AND：词间必须「且」，不再是「或」
            Assert.Contains("仅近战武器且剑且单手武器命中时触发", desc);
            Assert.DoesNotContain("近战武器或", desc);

            // 非法 skill_types 词：运行期 Resolve 整维丢弃（不按种类过滤）⇒ 描述不得回显英文脏词
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.MeleeOnly, SkillTypes = "bogus" };
            string dropped = SkillForgeDescription.Generate(def);
            Assert.Contains("仅近战武器命中时触发", dropped);
            Assert.DoesNotContain("bogus", dropped);
        }

        // ============================================================================================
        // ② apply_buff / apply_debuff：≤0 时长/幅度回落运行期默认、越界钳帽、忽略字段不出句
        // ============================================================================================

        [Fact]
        public void Buff_ZeroOrNegativeValueAndDuration_UseRuntimeFallback()
        {
            var zero = WithPayload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "0", "duration", "0");
            string d0 = SkillForgeDescription.Generate(zero);
            Assert.Contains("伤害加成 +10%，持续 10 秒", d0);
            Assert.DoesNotContain("+0%", d0);
            Assert.DoesNotContain("持续 0 秒", d0);

            var neg = WithPayload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct", "value", "-20", "duration", "-3");
            string dn = SkillForgeDescription.Generate(neg);
            Assert.Contains("移动速度 -20%，持续 10 秒", dn);
            Assert.DoesNotContain("-3 秒", dn);

            // 缺 duration 不编「10 秒」（开关技缺省=跟随开关），但 value 走运行期缺省
            var noDur = WithPayload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "0");
            string nd = SkillForgeDescription.Generate(noDur);
            Assert.Contains("伤害加成 +10%", nd);
            Assert.DoesNotContain("持续", nd);
        }

        [Fact]
        public void Buff_ReactiveDelivery_ZeroDurationFollowsReactiveWindowDefault()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.ReactiveWindow;
            def.DeliveryParams["window"] = "4";
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "10", "duration", "0"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("伤害加成 +10%，持续 4 秒", desc);
            Assert.DoesNotContain("0 秒", desc);
        }

        [Fact]
        public void Debuff_DefaultsCapsAndIgnoredValue()
        {
            string slowZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "slow", "value", "0", "duration", "0"));
            Assert.Contains("减速 +40，持续 4 秒", slowZero);
            Assert.DoesNotContain("+0", slowZero);
            Assert.DoesNotContain("0 秒", slowZero);

            string slowCap = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "slow", "value", "50", "duration", "99"));
            Assert.Contains("减速 +50，持续 10 秒", slowCap);
            Assert.DoesNotContain("99 秒", slowCap);

            // stun 运行期不消费 value；时长缺省 2 / 硬帽 5
            string stun = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "stun", "value", "0", "duration", "0"));
            Assert.Contains("眩晕，持续 2 秒", stun);
            Assert.DoesNotContain("+0", stun);

            string stunCap = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "stun", "value", "99", "duration", "50"));
            Assert.Contains("眩晕，持续 5 秒", stunCap);
            Assert.DoesNotContain("+99", stunCap);

            string tauntCap = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "taunt", "duration", "50"));
            Assert.Contains("嘲讽，持续 15 秒", tauntCap);

            // root：标签中文「束缚」；value≥100 走组件路径（root 帽 5s）；value<100 退化为减速通道（慢速帽 10s）
            string rootFull = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "root", "value", "100", "duration", "50"));
            Assert.Contains("束缚 +100，持续 5 秒", rootFull);
            Assert.DoesNotContain("root", rootFull);
            string rootSlow = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "root", "value", "50", "duration", "50"));
            Assert.Contains("束缚 +50，持续 10 秒", rootSlow);

            // attack_slow 无时长帽（运行期不钳）
            string attackSlow = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "attack_slow", "value", "0", "duration", "50"));
            Assert.Contains("降低攻击速度 +35，持续 50 秒", attackSlow);

            // dot 减益读 scale 不读 value：value 不出句（既有「未写 scale」登记不修项保持）
            string dot = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "dot", "value", "0", "duration", "1", "scale", "0.5"));
            Assert.DoesNotContain("+0", dot);
            Assert.DoesNotContain("dot", dot);
        }

        // ============================================================================================
        // ③ dot / damage / 投射物 / 领域 / 冲刺 / 反击窗口
        // ============================================================================================

        [Fact]
        public void Dot_ZeroOrNegativeParams_UseRuntimeDefaults()
        {
            string desc = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Dot, "type", "fire", "scale", "0", "interval", "0", "duration", "-3"));
            Assert.Contains("每 1 秒造成 0.35× 武器伤害", desc);
            Assert.Contains("持续 4 秒", desc);
            Assert.DoesNotContain("0 秒", desc);
            Assert.DoesNotContain("-3", desc);
            Assert.DoesNotContain("每 0 秒", desc);

            // 正但过小的间隔钳到 0.2；负值 scale 同样回落 0.35
            string clamped = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Dot, "type", "poison", "scale", "-2", "interval", "0.05", "duration", "6"));
            Assert.Contains("每 0.2 秒造成 0.35× 武器伤害", clamped);
            Assert.DoesNotContain("-2×", clamped);
        }

        [Fact]
        public void Damage_NonPositiveScale_UsesRuntimeFallbackOne()
        {
            string zero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Damage, "scale", "0", "type", "slash"));
            Assert.Contains("造成 1× 武器伤害", zero);
            Assert.DoesNotContain("0×", zero);

            string neg = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Damage, "scale", "-2", "type", "slash"));
            Assert.Contains("造成 1× 武器伤害", neg);
            Assert.DoesNotContain("-2×", neg);
        }

        [Fact]
        public void Projectile_ZeroSpeedSplashCount_NotEchoed()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "0";
            def.DeliveryParams["splash_radius"] = "0";
            def.DeliveryParams["count"] = "0";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("飞行速度 1", desc);
            Assert.DoesNotContain("飞行速度 0", desc);
            Assert.DoesNotContain("命中范围", desc);
            Assert.DoesNotContain(" 发", desc);
        }

        [Fact]
        public void Zone_TickInterval_UsesResolvedClamp()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams["duration"] = "10";
            def.DeliveryParams["tick_interval"] = "0.05";
            Assert.Contains("每 0.1 秒结算一次", SkillForgeDescription.Generate(def));

            def.DeliveryParams["tick_interval"] = "-2";
            string neg = SkillForgeDescription.Generate(def);
            Assert.DoesNotContain("结算一次", neg);
            Assert.DoesNotContain("-2 秒", neg);

            // 负 duration 运行期吃 0.5 秒地板（0 才是无限存续）
            def.DeliveryParams["tick_interval"] = "1";
            def.DeliveryParams["duration"] = "-5";
            string negDur = SkillForgeDescription.Generate(def);
            Assert.Contains("持续 0.5 秒", negDur);
            Assert.DoesNotContain("-5", negDur);
            Assert.DoesNotContain("无限存续", negDur);
        }

        [Fact]
        public void Dash_NonPositiveDistance_NotEchoed_OverMaxClamped()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "-5";
            string neg = SkillForgeDescription.Generate(def);
            Assert.DoesNotContain("-5", neg);
            Assert.DoesNotContain("米", neg);

            def.DeliveryParams["distance"] = "99";
            Assert.Contains(" 40 米", SkillForgeDescription.Generate(def));
        }

        [Fact]
        public void ReactiveWindow_ZeroOrNegative_UsesSanitizedDefaults()
        {
            var def = ActiveDef();
            def.Delivery = SkillDelivery.ReactiveWindow;
            def.DeliveryParams["window"] = "0";
            def.DeliveryParams["charges"] = "0";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("持续 5 秒", desc);
            Assert.Contains("窗口内可反击 1 次", desc);
            Assert.DoesNotContain("0 秒", desc);
            Assert.DoesNotContain("0 次", desc);
        }

        // ============================================================================================
        // ④ set_cooldown / 标记旗标 / 世界钩子
        // ============================================================================================

        [Fact]
        public void SetCooldown_NonPositiveCooldown_AndFlagNonPositiveDuration_NotEchoed()
        {
            string setZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "0"));
            Assert.DoesNotContain("设为", setZero);
            Assert.DoesNotContain("0 秒", setZero);

            string setNeg = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "-5"));
            Assert.DoesNotContain("-5", setNeg);
            Assert.DoesNotContain("设为", setNeg);

            // SetFlag：ttl ≤0 ⇒ 永不过期（无限）⇒ 不出「持续 0/-5 秒」
            string flagZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.SetCooldownOrFlag, "flag", "my_switch", "duration", "0"));
            Assert.Contains("设置标记「my_switch」", flagZero);
            Assert.DoesNotContain("持续", flagZero);

            string flagNeg = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.SetCooldownOrFlag, "flag", "my_switch", "duration", "-5"));
            Assert.DoesNotContain("-5 秒", flagNeg);

            string harvestZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.SetCooldownOrFlag, "flag", "w17_harvest", "duration", "0"));
            Assert.Contains("半径内作物一次全熟", harvestZero);
            Assert.DoesNotContain("0 秒", harvestZero);
            Assert.DoesNotContain("采集增产", harvestZero);
        }

        // ============================================================================================
        // ⑤ summon / air_jump / teleport / redirect / heal / cone / launch / finisher
        // ============================================================================================

        [Fact]
        public void Summon_OutOfRangeAndInvalidInputs_FollowSummonParamsResolve()
        {
            // count=0 ⇒ SummonParams.TryParse 拒收 ⇒ 运行期落 Default（1 只 / 7 秒）
            string countZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Summon, "count", "0"));
            Assert.Contains("召唤 1 只", countZero);
            Assert.Contains("存续 7 秒", countZero);
            Assert.DoesNotContain("0 只", countZero);

            // count=9 ⇒ 钳 MaxSummonCap(5)；duration=100 幻影 ⇒ 钳 8；scale=9 ⇒ 钳 2；radius=20 ⇒ 钳 8
            string capped = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Summon, "count", "9", "duration", "100", "scale", "9",
                "formation", "circle", "radius", "20"));
            Assert.Contains("召唤 5 只", capped);
            Assert.Contains("存续 8 秒", capped);
            Assert.Contains("体型 2 倍", capped);
            Assert.Contains("半径 8 米", capped);
            Assert.DoesNotContain("9 只", capped);
            Assert.DoesNotContain("100 秒", capped);

            // count=1 + formation=circle：运行期 n<=1 直接单点落位（阵型不生效）⇒ 描述不提「环绕」
            string single = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Summon, "count", "1", "formation", "circle"));
            Assert.DoesNotContain("环绕", single);

            // 真单位 TTL 走工坊域（6~30）：duration=100 ⇒ 30；scale 不消费 ⇒ 不提体型；duration=0 ⇒ 落 Default 7
            string real = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Summon, "count", "2", SkillEntityParamKeys.Unit, "charred_melee_fader",
                "duration", "100", "scale", "1.5"));
            Assert.Contains("召唤 2 只真单位（灰烬战士）", real);
            Assert.Contains("存续 30 秒", real);
            Assert.DoesNotContain("体型", real);

            string realZero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.Summon, SkillEntityParamKeys.Unit, "charred_melee_fader", "duration", "0"));
            Assert.Contains("存续 7 秒", realZero);
            Assert.DoesNotContain("0 秒", realZero);
        }

        [Fact]
        public void AirJump_DefaultsAndClamps_FollowAirJumpRules()
        {
            string missing = SkillForgeDescription.Generate(WithPayload(SkillPayloadKind.AirJump));
            Assert.Equal("空中可再跳 2 段，每段消耗 20 魂力", missing);

            string zero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.AirJump, AirJumpRules.CountKey, "0", AirJumpRules.SpiritKey, "0"));
            Assert.Equal("空中可再跳 2 段", zero);

            string negSpirit = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.AirJump, AirJumpRules.CountKey, "9", AirJumpRules.SpiritKey, "-5"));
            Assert.Contains("空中可再跳 5 段", negSpirit);
            Assert.DoesNotContain("消耗", negSpirit);
            Assert.DoesNotContain("-5", negSpirit);

            string badCount = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.AirJump, AirJumpRules.CountKey, "abc"));
            Assert.Contains("空中可再跳 2 段", badCount);
        }

        [Fact]
        public void TeleportTargets_InvalidModeOrNonPositiveFields_NotEchoed()
        {
            // 缺/非法目的地：运行期 TryResolve 失败整块放弃 ⇒ 描述不出句
            Assert.Equal("", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.TeleportTargets, "count", "3", "radius", "6")));
            Assert.Equal("", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.TeleportTargets, "destination_mode", "to_nowhere")));

            string clamped = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.TeleportTargets, "count", "0", "radius", "-3", "destination_mode", "to_caster"));
            Assert.Contains("把范围内目标传送走到身边落点", clamped);
            Assert.DoesNotContain("至多", clamped);
            Assert.DoesNotContain("半径", clamped);
            Assert.DoesNotContain("-3", clamped);
        }

        [Fact]
        public void DamageRedirect_FollowsRedirectParamsClampAndDefaults()
        {
            string zeroRatio = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.DamageRedirect, "redirect_mode", "to_enemies", "ratio", "0"));
            Assert.Equal("不转移受到的伤害", zeroRatio);
            Assert.DoesNotContain("0%", zeroRatio);

            // ratio 上钳 0.9；radius≤0 回落 8；count 0→1、99→8；默认值缺键照运行期（0.5 / 8 / 2 / 0）
            string clamped = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.DamageRedirect, "redirect_mode", "to_enemies",
                "ratio", "2", "radius", "-5", "count", "0"));
            Assert.Equal("把受到的伤害转移 90%，分给半径 8 米内、至多 1 个敌人", clamped);
            Assert.DoesNotContain("-5", clamped);

            string defaults = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.DamageRedirect, "redirect_mode", "to_buildings"));
            Assert.Equal("把受到的伤害转移 50%，转嫁给半径 8 米内、至多 2 个己方建筑（自身仍承受 0%）", defaults);

            string countCap = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.DamageRedirect, "redirect_mode", "to_enemies", "count", "99"));
            Assert.Contains("至多 8 个敌人", countCap);
            Assert.DoesNotContain("99 个", countCap);

            // 缺/非法 redirect_mode：运行期 TryParse 失败不登记 ⇒ 描述不出句
            Assert.Equal("", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.DamageRedirect, "redirect_mode", "to_moon")));
        }

        [Fact]
        public void Heal_NonPositiveAmount_NotEchoed()
        {
            string zero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.HealResource, "resource", "hp", "amount", "0"));
            Assert.Equal("回复生命", zero);
            Assert.DoesNotContain("0", zero);

            string neg = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.HealResource, "resource", "spirit", "amount", "-5"));
            Assert.Equal("回复魂力", neg);
            Assert.DoesNotContain("-5", neg);
        }

        [Fact]
        public void ConeAngle_NonPositiveAngle_NoConeSentence_AndRadiusIgnored()
        {
            var bad = ActiveDef();
            bad.Targeting = SkillTargeting.EnemyCone;
            bad.TargetParams["angle"] = "-30";
            bad.TargetParams["radius"] = "5";
            bad.TargetParams["range"] = "10";
            Assert.Equal("", SkillForgeDescription.Generate(bad));

            var good = ActiveDef();
            good.Targeting = SkillTargeting.EnemyCone;
            good.TargetParams["angle"] = "60";
            good.TargetParams["radius"] = "5";
            good.TargetParams["range"] = "10";
            string desc = SkillForgeDescription.Generate(good);
            Assert.Equal("影响正前方锥形（张角 60°、射程 10 米）内的敌人", desc);
            Assert.DoesNotContain("半径", desc);
        }

        [Fact]
        public void LaunchProjectile_DirtyInputs_NoSentence_SpeedClamped()
        {
            // 负速度 / 非 0-1 pierce ⇒ SkillLaunchParams.Dirty ⇒ 运行期整块拒发射
            Assert.Equal("", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.LaunchProjectile, "scale", "1.5", "type", "slash", "speed", "-5")));
            Assert.Equal("", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.LaunchProjectile, "scale", "1.5", "type", "slash", "pierce", "true")));
            // speed=0：ReadClamped(minInclusive=true) 钳到 MinSpeed=1（非脏值）⇒ 运行期以 1 m/s 发射
            Assert.Contains("飞行速度 1", SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.LaunchProjectile, "scale", "1.5", "type", "slash", "speed", "0")));

            string clamped = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.LaunchProjectile, "scale", "1.5", "type", "slash", "speed", "999", "pierce", "1"));
            Assert.Contains("飞行速度 60", clamped);
            Assert.Contains("可穿透目标", clamped);
            Assert.DoesNotContain("999", clamped);

            string low = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.LaunchProjectile, "scale", "1.5", "type", "slash", "speed", "0.5"));
            Assert.Contains("飞行速度 1", low);
        }

        [Fact]
        public void Finisher_InvalidMultiplierOrThreshold_NoFalseSentence()
        {
            var def = ActiveDef();
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = 0.3f,
                Multiplier = 0f,
                Execute = false,
            };
            Assert.Equal("", SkillForgeDescription.Generate(def));

            // execute 仍可独立生效（不因 multiplier 脏值丢致死句），但不出「伤害提高 ×0」
            def.FinisherWindow.Multiplier = 0f;
            def.FinisherWindow.Execute = true;
            string exec = SkillForgeDescription.Generate(def);
            Assert.Contains("直接致死", exec);
            Assert.DoesNotContain("×0", exec);

            // LowHp 阈值脏（≤0）⇒ 运行期残血分支永不成立 ⇒ 整窗不出句
            def.FinisherWindow.Multiplier = 2f;
            def.FinisherWindow.Execute = true;
            def.FinisherWindow.HpThreshold = -1f;
            Assert.Equal("", SkillForgeDescription.Generate(def));

            // Either + 阈值脏 ⇒ 只剩失衡半句，不提血量
            def.FinisherWindow.Trigger = SkillFinisherTrigger.Either;
            string either = SkillForgeDescription.Generate(def);
            Assert.Contains("目标处于失衡（削韧硬直）时", either);
            Assert.DoesNotContain("血量低于", either);
            Assert.DoesNotContain("-1", either);

            // 未知 trigger 枚举：运行期 Evaluate 的 switch default = staggered ⇒ 描述同路，不再误说成残血
            var unknown = ActiveDef();
            unknown.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = (SkillFinisherTrigger)99,
                HpThreshold = 0.3f,
                Multiplier = 2f,
                Execute = false,
            };
            string u = SkillForgeDescription.Generate(unknown);
            Assert.Contains("目标处于失衡（削韧硬直）时伤害提高 ×2（不致死）", u);
            Assert.DoesNotContain("血量低于", u);
        }

        // ============================================================================================
        // ⑥ 模式性质型「不能出现」断言（矛盾输入 + 全库 auto 行）
        // ============================================================================================

        [Fact]
        public void ContradictoryInputs_NeverEmitForbiddenContradictionPatterns()
        {
            var cases = new List<SkillDefV3>
            {
                WithPayload(SkillPayloadKind.Dot, "type", "fire", "scale", "0", "interval", "0", "duration", "0"),
                WithPayload(SkillPayloadKind.Dot, "type", "fire", "scale", "-1", "interval", "-2", "duration", "-3"),
                WithPayload(SkillPayloadKind.Damage, "scale", "0", "type", "slash"),
                WithPayload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "0", "duration", "0"),
                WithPayload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct", "value", "-20", "duration", "-1"),
                WithPayload(SkillPayloadKind.ApplyDebuff, "stat", "slow", "value", "0", "duration", "0"),
                WithPayload(SkillPayloadKind.ApplyDebuff, "stat", "stun", "value", "0", "duration", "0"),
                WithPayload(SkillPayloadKind.HealResource, "resource", "hp", "amount", "0"),
                WithPayload(SkillPayloadKind.HealResource, "resource", "spirit", "amount", "-5"),
                WithPayload(SkillPayloadKind.Summon, "count", "0", "duration", "0"),
                WithPayload(SkillPayloadKind.Summon, "count", "9", "duration", "100"),
                WithPayload(SkillPayloadKind.AirJump, AirJumpRules.CountKey, "0", AirJumpRules.SpiritKey, "0"),
                WithPayload(SkillPayloadKind.AirJump, AirJumpRules.CountKey, "9", AirJumpRules.SpiritKey, "-5"),
                WithPayload(SkillPayloadKind.TeleportTargets, "count", "0", "radius", "-3", "destination_mode", "to_caster"),
                WithPayload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "0"),
                WithPayload(SkillPayloadKind.SetCooldownOrFlag, "flag", "my_switch", "duration", "-5"),
                WithPayload(SkillPayloadKind.DamageRedirect, "redirect_mode", "to_enemies", "ratio", "0"),
                WithPayload(SkillPayloadKind.DamageRedirect, "redirect_mode", "to_enemies", "ratio", "2", "radius", "0", "count", "0"),
            };

            // 赋能矛盾窗口
            var emp = ActiveDef();
            emp.Delivery = SkillDelivery.Empower;
            emp.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 6f, WindowCount = 3 };
            cases.Add(emp);
            var empZero = ActiveDef();
            empZero.Delivery = SkillDelivery.Empower;
            empZero.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowTime = 0f, WindowCount = 0 };
            cases.Add(empZero);

            // 投射物 / 领域 / 冲刺 / 反击窗口矛盾形态
            var proj = ActiveDef();
            proj.Delivery = SkillDelivery.Projectile;
            proj.DeliveryParams["speed"] = "0";
            proj.DeliveryParams["splash_radius"] = "-1";
            proj.DeliveryParams["count"] = "0";
            cases.Add(proj);
            var zone = ActiveDef();
            zone.Delivery = SkillDelivery.PersistentZone;
            zone.DeliveryParams["duration"] = "5";
            zone.DeliveryParams["tick_interval"] = "0";
            cases.Add(zone);
            var dash = ActiveDef();
            dash.Delivery = SkillDelivery.DashMove;
            dash.DeliveryParams["distance"] = "-5";
            cases.Add(dash);
            var reactive = ActiveDef();
            reactive.Delivery = SkillDelivery.ReactiveWindow;
            reactive.DeliveryParams["window"] = "0";
            reactive.DeliveryParams["charges"] = "0";
            cases.Add(reactive);

            string[] forbidden =
            {
                "持续 0 秒", "持续 -", "每 0 秒", "造成 0×", "+0%", "+0，", "召唤 0 只", "存续 0 秒",
                "飞行速度 0", "飞行速度 -", "命中范围 0", "命中范围 -", "反击 0 次", "0 次", "0 只",
                "转移 0%", "设为 0 秒", "设为 -", "-1 秒", "-2 秒", "-3 秒", "-5 秒",
                "张角 0°", "张角 -", "0 米", "-3 米", "-5 米",
            };
            foreach (SkillDefV3 def in cases)
            {
                string desc = SkillForgeDescription.Generate(def);
                foreach (string bad in forbidden)
                {
                    Assert.False(desc.Contains(bad, StringComparison.Ordinal),
                        "矛盾输入生成了禁用片段「" + bad + "」：" + desc);
                }
            }
        }

        [Fact]
        public void ShippedAutoDescriptions_NeverContainZeroOrNegativeContradictions()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            int auto = 0;
            string[] forbidden =
            {
                "持续 0 秒", "每 0 秒", "造成 0×", "召唤 0 只", "存续 0 秒", "飞行速度 0",
                "反击 0 次", "转移 0%", "张角 0°", "设为 0 秒", "命中范围 0",
            };
            foreach (SkillDefV3 def in defs)
            {
                if (!def.DescAuto) continue;
                auto++;
                string desc = SkillForgeDescription.Generate(def);
                Assert.Equal(def.DisplayDesc, desc);
                foreach (string bad in forbidden)
                {
                    Assert.False(desc.Contains(bad, StringComparison.Ordinal),
                        def.SkillId + " 生成串含禁用矛盾片段「" + bad + "」：" + desc);
                }
            }
            Assert.Equal(439, auto);
        }

        // ============================================================================================
        // ⑦ 四条「登记不修」项修复（2026-12-22）：冲撞措辞 / 光环半径去重 / debuff-dot 倍率 / 缺省武器门
        // ============================================================================================

        [Fact]
        public void Dash_ChargeForm_SaysChargeNotTeleport_OtherFormsUnchanged()
        {
            // 正例：form=charge（运行期是突进撞人，不是传送）⇒ 动词「冲撞」，不再写「瞬移（冲撞）」
            var charge = ActiveDef();
            charge.Delivery = SkillDelivery.DashMove;
            charge.DeliveryParams["distance"] = "8";
            charge.DeliveryParams["distance_mode"] = "fixed";
            charge.DeliveryParams["mode"] = "charge";
            string chargeDesc = SkillForgeDescription.Generate(charge);
            Assert.Equal("向前冲撞 8 米", chargeDesc);
            Assert.DoesNotContain("瞬移", chargeDesc);
            Assert.DoesNotContain("（冲撞）", chargeDesc);

            // 负例 1：非 charge 的形态照旧（幽影闪袭仍是瞬移 + 形态括注）
            var shadow = ActiveDef();
            shadow.Delivery = SkillDelivery.DashMove;
            shadow.DeliveryParams["distance"] = "7";
            shadow.DeliveryParams["distance_mode"] = "input_direction";
            shadow.DeliveryParams["mode"] = "shadow_dash";
            Assert.Equal("沿移动输入方向瞬移 7 米（幽影闪袭）", SkillForgeDescription.Generate(shadow));

            // 负例 2：有 speed 的普通冲刺不受影响（仍说冲刺）
            var sprint = ActiveDef();
            sprint.Delivery = SkillDelivery.DashMove;
            sprint.DeliveryParams["distance"] = "6";
            sprint.DeliveryParams["distance_mode"] = "aim_point";
            sprint.DeliveryParams["speed"] = "20";
            Assert.Equal("向鼠标所指方向冲刺 6 米", SkillForgeDescription.Generate(sprint));

            // 内置实例：W04_A01a 突刺
            string shipped = SkillForgeDescription.Generate(FindShipped(LoadShippedDefs(), "W04_A01a"));
            Assert.Contains("向前冲撞 16 米", shipped);
            Assert.DoesNotContain("瞬移", shipped);
        }

        [Fact]
        public void Buff_AuraRadius_DeduplicatedOnlyWhenTargetLayerSaysSameAllyCircle()
        {
            // 正例：目标层 = 同半径友军圈 ⇒ 效果行不再重复「（半径 N 米内友军生效）」，半径只在目标层说一次
            var same = ActiveDef();
            same.Targeting = SkillTargeting.EnemyCircleSelf;
            same.TargetParams["creature_filter"] = "friendly";
            same.TargetParams["radius"] = "8";
            same.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff,
                "stat", "shield_hp", "value", "180", "duration", "12", "radius", "8"));
            string sameDesc = SkillForgeDescription.Generate(same);
            Assert.Contains("护盾 +180，持续 12 秒", sameDesc);
            Assert.Contains("影响以自身为中心、半径 8 米内的友军", sameDesc);
            Assert.DoesNotContain("米内友军生效", sameDesc);
            Assert.Equal(1, CountOccurrences(sameDesc, "半径 8 米"));

            // 负例 1：载荷半径（4）≠ 目标圈半径（8）⇒ 两处各自分说（不能吞掉光环半径）
            var diff = ActiveDef();
            diff.Targeting = SkillTargeting.EnemyCircleSelf;
            diff.TargetParams["creature_filter"] = "friendly";
            diff.TargetParams["radius"] = "8";
            diff.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff,
                "stat", "shield_hp", "value", "180", "duration", "12", "radius", "4"));
            string diffDesc = SkillForgeDescription.Generate(diff);
            Assert.Contains("（半径 4 米内友军生效）", diffDesc);
            Assert.Contains("影响以自身为中心、半径 8 米内的友军", diffDesc);

            // 负例 2：目标层是敌人圈（非友军圈）⇒ 同值也不能去重（SHARED_WARCRY 型：敌人减速圈 + 友军光环）
            var enemy = ActiveDef();
            enemy.Targeting = SkillTargeting.EnemyCircleSelf;
            enemy.TargetParams["radius"] = "10";
            enemy.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff,
                "stat", "damage_pct", "value", "20", "duration", "8", "radius", "10"));
            string enemyDesc = SkillForgeDescription.Generate(enemy);
            Assert.Contains("（半径 10 米内友军生效）", enemyDesc);
            Assert.Contains("影响以自身为中心、半径 10 米内的敌人", enemyDesc);

            // 内置实例：W10_A06a / W10_A08a 去重；SHARED_WARCRY 保留
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            string w10 = SkillForgeDescription.Generate(FindShipped(defs, "W10_A06a"));
            Assert.DoesNotContain("米内友军生效", w10);
            Assert.Equal(1, CountOccurrences(w10, "半径 8 米"));
            string w10b = SkillForgeDescription.Generate(FindShipped(defs, "W10_A08a"));
            Assert.DoesNotContain("米内友军生效", w10b);
            Assert.Equal(1, CountOccurrences(w10b, "半径 8 米"));
            string warcry = SkillForgeDescription.Generate(FindShipped(defs, "SHARED_WARCRY"));
            Assert.Contains("半径 10 米内友军生效", warcry);
        }

        [Fact]
        public void DebuffDot_SaysRuntimeScale_FallbackAndNoPhantomStacks()
        {
            // 正例：W06_A03a 同形（scale=0.5, max_stacks=5, duration=1）⇒ 每跳倍率按运行期真读到的 scale 渲染
            var dot = WithPayload(SkillPayloadKind.ApplyDebuff,
                "stat", "dot", "scale", "0.5", "max_stacks", "5", "duration", "1");
            string desc = SkillForgeDescription.Generate(dot);
            Assert.Equal("持续伤害，每 1 秒造成 0.5× 武器伤害，持续 1 秒", desc);
            // 运行期 ExecuteApplyDebuff 的 Dot 支零消费 max_stacks（DdPrimitiveDot 按 SourceKey 刷新不叠层）
            Assert.DoesNotContain("层", desc);
            Assert.DoesNotContain("最多", desc);

            // 负例：未写 scale / scale≤0 ⇒ 走运行期回落 DefaultDotTickScale=0.35，不印 0× / 负值
            string missing = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "dot", "duration", "1"));
            Assert.Equal("持续伤害，每 1 秒造成 0.35× 武器伤害，持续 1 秒", missing);
            string zero = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "dot", "scale", "0", "duration", "1"));
            Assert.Contains("每 1 秒造成 0.35× 武器伤害", zero);
            Assert.DoesNotContain("0×", zero);
            string neg = SkillForgeDescription.Generate(WithPayload(
                SkillPayloadKind.ApplyDebuff, "stat", "dot", "scale", "-2", "duration", "1"));
            Assert.Contains("每 1 秒造成 0.35× 武器伤害", neg);
            Assert.DoesNotContain("-2×", neg);

            // 内置实例：W06_A03a 毒刃
            string shipped = SkillForgeDescription.Generate(FindShipped(LoadShippedDefs(), "W06_A03a"));
            Assert.Contains("持续伤害，每 1 秒造成 0.5× 武器伤害，持续 1 秒", shipped);
            Assert.DoesNotContain("层", shipped);
        }

        [Fact]
        public void Empower_DefaultWeaponFilter_SaysNonUnarmedGate_ExplicitFiltersNotDuplicated()
        {
            // 正例：weapon_filter 缺省（IsAny）≠ 无限制——运行期 KindMatches(Any) 仍拒徒手/无武器
            WeaponFilterSpec any = SkillWeaponFilterRules.Resolve(null);
            Assert.False(SkillWeaponFilterRules.Match(any, SkillEmpowerRules.WeaponSkillUnarmed, 0));
            Assert.True(SkillWeaponFilterRules.Match(any, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));

            var def = ActiveDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 5f };
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("进入赋能状态，持续 5 秒，仅非徒手武器命中时触发，期间每次合格攻击附带效果", desc);
            Assert.DoesNotContain("仅徒手", desc);

            // 负例 1：显式 unarmed ⇒ 照旧「仅徒手或爪击命中时触发」，不得再叠加「非徒手」
            def.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.Any,
                SkillTypes = "unarmed",
            };
            string unarmed = SkillForgeDescription.Generate(def);
            Assert.Contains("仅徒手或爪击命中时触发", unarmed);
            Assert.DoesNotContain("非徒手", unarmed);

            // 负例 2：显式 melee_only ⇒ 只出近战门，不叠默认门
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.MeleeOnly };
            string melee = SkillForgeDescription.Generate(def);
            Assert.Contains("仅近战武器命中时触发", melee);
            Assert.DoesNotContain("非徒手", melee);

            // 内置实例：W05_A05a（缺省门）与 B01_A01a（显式徒手）
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            string w05 = SkillForgeDescription.Generate(FindShipped(defs, "W05_A05a"));
            Assert.Contains("仅非徒手武器命中时触发", w05);
            string b01 = SkillForgeDescription.Generate(FindShipped(defs, "B01_A01a"));
            Assert.Contains("仅徒手或爪击命中时触发", b01);
            Assert.DoesNotContain("非徒手", b01);
        }

        private static SkillDefV3 FindShipped(IReadOnlyList<SkillDefV3> defs, string id)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, id, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int n = 0, idx = 0;
            while (true)
            {
                int hit = haystack.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                idx = hit + needle.Length;
            }
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "v4 内置库载入失败：" + result.Status + " " + result.Error);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
