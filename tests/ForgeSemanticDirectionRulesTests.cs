using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 语义荒谬收紧批（S1 / S2 / S3 / S4 / S9）—— 规则单源 + lint 集成：
    //   · S1 self × 敌对方向（有效立即投送）          ⇒ 黄 self_target_hostile_effect
    //   · S2 allies_radius × 敌对方向（有效立即投送）  ⇒ 红 allies_target_hostile_effect（尘拍板）
    //   · S3 敌方选区（非 friendly/all/tamed 过滤）× 纯友方方向 ⇒ 黄 enemy_target_friendly_effect
    //   · S4 apply_debuff 归敌对方向 ⇒ 复用 S1/S2 两码；teleport_targets 中性不报
    //   · S9 完全相同效果块重复                        ⇒ 黄 duplicate_payload_block
    //   每组：正例 + 反向锁 + 逃逸口反例（empower / reactive_window（含 v3 修饰键形态）/ dash_move /
    //         persistent_zone / projectile / creature_filter=friendly / 混合战吼）。
    // ============================================================================================
    public sealed class ForgeSemanticDirectionRulesTests
    {
        // ---------------- 构造帮手 ----------------

        private static SkillDefV3 Def(SkillTargeting targeting, SkillDelivery delivery, params SkillPayloadKind[] kinds)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_semdir",
                WuhunId = "W01",
                School = "强攻",
                Name = "语义方向样本",
                CostSpirit = 10f,
                Cd = 5f,
                Targeting = targeting,
                Delivery = delivery
            };
            foreach (SkillPayloadKind kind in kinds)
            {
                def.Payloads.Add(Block(kind));
            }
            return def;
        }

        private static SkillDefPayloadV3 Block(SkillPayloadKind kind)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            switch (kind)
            {
                case SkillPayloadKind.Damage:
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                    break;
                case SkillPayloadKind.Dot:
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                    p.Params["duration"] = "3";
                    break;
                case SkillPayloadKind.ApplyBuff:
                    p.Params["stat"] = "damage_pct";
                    p.Params["value"] = "10";
                    p.Params["duration"] = "5";
                    break;
                case SkillPayloadKind.ApplyDebuff:
                    p.Params["stat"] = "slow";
                    p.Params["value"] = "20";
                    p.Params["duration"] = "3";
                    break;
                case SkillPayloadKind.HealResource:
                    p.Params["value"] = "10";
                    break;
                case SkillPayloadKind.Summon:
                    p.Params["unit"] = "dummy";
                    break;
                default:
                    break;
            }
            return p;
        }

        private static List<SkillDefLintIssue> Lint(SkillDefV3 def)
        {
            return SkillDefV3Lint.LintSingle(def).Issues;
        }

        private static bool Has(List<SkillDefLintIssue> issues, string code)
        {
            return issues.Any(i => i.Code == code);
        }

        // ============================================================================================
        // 一、单源表：效果方向 / 敌方选区 / creature_filter 旁路 / 有效立即投送
        // ============================================================================================

        [Fact]
        public void PayloadDirection_Table_IsExhaustiveOverAllKinds()
        {
            var hostile = new[] { SkillPayloadKind.Damage, SkillPayloadKind.Dot, SkillPayloadKind.ApplyDebuff };
            var friendly = new[] { SkillPayloadKind.ApplyBuff, SkillPayloadKind.HealResource, SkillPayloadKind.Cleanse };
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                SkillEffectDirection dir = SkillTargetEffectDirectionRules.PayloadDirection(kind);
                if (hostile.Contains(kind)) Assert.Equal(SkillEffectDirection.Hostile, dir);
                else if (friendly.Contains(kind)) Assert.Equal(SkillEffectDirection.Friendly, dir);
                else Assert.Equal(SkillEffectDirection.Neutral, dir);
            }
            // teleport_targets 方向中性（S4 明确「位移不荒谬」）
            Assert.Equal(SkillEffectDirection.Neutral, SkillTargetEffectDirectionRules.PayloadDirection(SkillPayloadKind.TeleportTargets));
        }

        [Fact]
        public void IsEnemyTargeting_IsExhaustiveOverAllTargetings()
        {
            var enemy = new[]
            {
                SkillTargeting.EnemyFrontSingle, SkillTargeting.EnemyCone, SkillTargeting.EnemyCircleSelf,
                SkillTargeting.EnemyCirclePoint, SkillTargeting.EnemyLine
            };
            foreach (SkillTargeting t in Enum.GetValues(typeof(SkillTargeting)))
            {
                Assert.Equal(enemy.Contains(t), SkillTargetEffectDirectionRules.IsEnemyTargeting(t));
            }
        }

        [Fact]
        public void FriendlyFacingCreatureFilter_OnlyThreeWordsBypass()
        {
            Assert.True(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("friendly")));
            Assert.True(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("all")));
            Assert.True(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("tamed")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("enemy")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("auto")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("monsters")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("undead")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(Filter("not_a_word")));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(null));
            Assert.False(SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(new Dictionary<string, string>()));
        }

        [Fact]
        public void ImmediateDelivery_OnlyPlainInstantWithoutReactiveOrChannelModifier()
        {
            Assert.True(SkillTargetEffectDirectionRules.IsImmediateDelivery(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage)));
            foreach (SkillDelivery d in Enum.GetValues(typeof(SkillDelivery)))
            {
                if (d == SkillDelivery.Instant) continue;
                Assert.False(SkillTargetEffectDirectionRules.IsImmediateDelivery(
                    Def(SkillTargeting.Self, d, SkillPayloadKind.Damage)), "非 Instant 投送必须算逃逸：" + d);
            }

            // v3 修饰键形态：Delivery 仍是 Instant，但带受击 / 引导修饰键 ⇒ 不算「立即」
            SkillDefV3 reactive = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage);
            reactive.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            Assert.False(SkillTargetEffectDirectionRules.IsImmediateDelivery(reactive));

            SkillDefV3 channel = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage);
            channel.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            Assert.False(SkillTargetEffectDirectionRules.IsImmediateDelivery(channel));

            // 修饰键只认字面 "1"（与运行期同口径）：写 "true" 不算受击
            SkillDefV3 notFlag = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage);
            notFlag.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "true";
            Assert.True(SkillTargetEffectDirectionRules.IsImmediateDelivery(notFlag));

            Assert.False(SkillTargetEffectDirectionRules.IsImmediateDelivery(null));
        }

        [Fact]
        public void HasOnlyFriendlyPayload_RejectsMixedWarcry()
        {
            Assert.True(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(new List<SkillDefPayloadV3> { Block(SkillPayloadKind.ApplyBuff) }));
            // 中性载荷不阻断
            Assert.True(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(
                new List<SkillDefPayloadV3> { Block(SkillPayloadKind.ApplyBuff), Block(SkillPayloadKind.Summon) }));
            // 混合战吼（减益敌人 + 增益友军）⇒ 不算纯友方
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(
                new List<SkillDefPayloadV3> { Block(SkillPayloadKind.ApplyDebuff), Block(SkillPayloadKind.ApplyBuff) }));
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(
                new List<SkillDefPayloadV3> { Block(SkillPayloadKind.Damage), Block(SkillPayloadKind.HealResource) }));
            // 纯敌对 / 纯中性 / 空 / null
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(new List<SkillDefPayloadV3> { Block(SkillPayloadKind.Damage) }));
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(new List<SkillDefPayloadV3> { Block(SkillPayloadKind.Summon) }));
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(new List<SkillDefPayloadV3>()));
            Assert.False(SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(null));
        }

        [Fact]
        public void HasDamageOrDotPayload_OnlyDamageAndDot_NeverApplyDebuff()
        {
            // 第 2 轮补口：只认 damage / dot；apply_debuff 刻意排除（内置换位技「王车易位」带 taunt）
            Assert.True(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(new List<SkillDefPayloadV3> { Block(SkillPayloadKind.Damage) }));
            Assert.True(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(new List<SkillDefPayloadV3> { Block(SkillPayloadKind.Dot) }));
            Assert.True(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(
                new List<SkillDefPayloadV3> { Block(SkillPayloadKind.ApplyBuff), Block(SkillPayloadKind.Damage) }));
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                if (kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.Dot) continue;
                Assert.False(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(new List<SkillDefPayloadV3> { Block(kind) }),
                    "HasDamageOrDotPayload 不得把 " + kind + " 算进来");
            }
            Assert.False(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(new List<SkillDefPayloadV3>()));
            Assert.False(SkillTargetEffectDirectionRules.HasDamageOrDotPayload(null));
        }

        // ============================================================================================
        // 二、S1 self × 敌对方向（黄）
        // ============================================================================================

        [Fact]
        public void S1_SelfInstantHostile_IsYellow_ForAllHostileKinds()
        {
            foreach (SkillPayloadKind kind in new[] { SkillPayloadKind.Damage, SkillPayloadKind.Dot, SkillPayloadKind.ApplyDebuff })
            {
                List<SkillDefLintIssue> issues = Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, kind));
                SkillDefLintIssue issue = issues.SingleOrDefault(i => i.Code == SkillDefV3Lint.YSelfTargetHostileEffect);
                Assert.NotNull(issue);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("targeting", issue.Field);
                Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));
                Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect);
            }
        }

        [Fact]
        public void S1_ReverseCases_NoCode()
        {
            // self × 友方方向：不报
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.HealResource)), SkillDefV3Lint.YSelfTargetHostileEffect));
            // self × 中性（teleport_targets / summon）：不报（S4 明确不算荒谬）
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.TeleportTargets)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Summon)), SkillDefV3Lint.YSelfTargetHostileEffect));
            // 敌方选区 × 伤害：不报 S1
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
        }

        [Fact]
        public void S1_EscapeDoors_NoCode()
        {
            // ① 投送逃逸（重定向）：empower / reactive_window / dash_move / persistent_zone / projectile / chain_jump
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Empower, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.ReactiveWindow, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.DashMove, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.PersistentZone, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Projectile, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.ChainJump, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.ChannelHold, SkillPayloadKind.Damage)), SkillDefV3Lint.YSelfTargetHostileEffect));

            // ② v3 修饰键形态的受击（Delivery=Instant + delivery_params.reactive_window=1）：内置 4 条受击反击的真实形态
            SkillDefV3 reactiveMod = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage);
            reactiveMod.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            reactiveMod.DeliveryParams[SkillReactiveRules.HitTimingParamKey] = SkillReactiveRules.HitTimingOnBlock;
            reactiveMod.DeliveryParams["window"] = "3";
            reactiveMod.DeliveryParams["charges"] = "1";
            Assert.False(Has(Lint(reactiveMod), SkillDefV3Lint.YSelfTargetHostileEffect));

            // ③ v3 修饰键形态的引导（Delivery=Instant + channel_hold=1）
            SkillDefV3 channelMod = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.Damage);
            channelMod.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            channelMod.DeliveryParams["duration"] = "2";
            Assert.False(Has(Lint(channelMod), SkillDefV3Lint.YSelfTargetHostileEffect));
        }

        // ============================================================================================
        // 三、S2 allies_radius × 敌对方向（红，尘拍板）
        // ============================================================================================

        [Fact]
        public void S2_AlliesRadiusInstantHostile_IsRed_ForAllHostileKinds()
        {
            foreach (SkillPayloadKind kind in new[] { SkillPayloadKind.Damage, SkillPayloadKind.Dot, SkillPayloadKind.ApplyDebuff })
            {
                SkillDefV3 def = Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, kind);
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                SkillDefLintIssue issue = report.Issues.SingleOrDefault(i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect);
                Assert.NotNull(issue);
                Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
                Assert.Equal("targeting", issue.Field);
                Assert.False(string.IsNullOrWhiteSpace(issue.Message));
                Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));
                Assert.False(report.CanSave);
                // 不双报 S1 的黄
                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YSelfTargetHostileEffect);
            }
        }

        [Fact]
        public void S2_ReverseCases_NoCode()
        {
            // 友方半径 × 友方/中性方向：合法治疗/增益
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.HealResource)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.Cleanse)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.TeleportTargets)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            // 敌方选区 × 伤害：不报 S2
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));
        }

        [Fact]
        public void S2_EscapeDoors_NoCode()
        {
            // 设计口径：S2 也只判「有效立即投送」（其余投送归 S6 矩阵单，不在本 lint）
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Projectile, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.ChainJump, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.Empower, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.PersistentZone, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.AlliesRadius, SkillDelivery.DashMove, SkillPayloadKind.Damage)), SkillDefV3Lint.RAlliesTargetHostileEffect));

            SkillDefV3 reactiveMod = Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.Damage);
            reactiveMod.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            Assert.False(Has(Lint(reactiveMod), SkillDefV3Lint.RAlliesTargetHostileEffect));
        }

        // ---- 第 2 轮补口（尘拍板）：敌选区 + 生物过滤翻成友方 + 伤害类 ⇒ 同判红 allies_target_hostile_effect（仅 damage/dot） ----

        [Fact]
        public void S2_EnemyTargetingFriendlyFilter_DamageOrDot_IsRed()
        {
            foreach (SkillTargeting t in new[]
                     {
                         SkillTargeting.EnemyFrontSingle, SkillTargeting.EnemyCone, SkillTargeting.EnemyCircleSelf,
                         SkillTargeting.EnemyCirclePoint, SkillTargeting.EnemyLine
                     })
            {
                foreach (string cf in new[] { "friendly", "all", "tamed" })
                {
                    foreach (SkillPayloadKind kind in new[] { SkillPayloadKind.Damage, SkillPayloadKind.Dot })
                    {
                        SkillDefV3 def = Def(t, SkillDelivery.Instant, kind);
                        def.TargetParams["creature_filter"] = cf;
                        SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                        SkillDefLintIssue issue = report.Issues.SingleOrDefault(i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect);
                        Assert.NotNull(issue);
                        Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
                        Assert.Equal("target_params", issue.Field);
                        Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));
                        Assert.False(report.CanSave);
                        // 不再叠报 S3 的黄
                        Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect);
                    }
                }
            }

            // 沙包搭头（apply_buff + damage）也要红：有真伤害就算打队友
            SkillDefV3 mixed = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff, SkillPayloadKind.Damage);
            mixed.TargetParams["creature_filter"] = "friendly";
            Assert.True(Has(Lint(mixed), SkillDefV3Lint.RAlliesTargetHostileEffect));
        }

        [Fact]
        public void S2_EnemyTargetingFriendlyFilter_ApplyDebuffOnly_NoRed()
        {
            // 王车易位形（嘲讽 taunt）：apply_debuff 不在本分支内 ⇒ 不红
            SkillDefV3 taunt = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.ApplyDebuff);
            taunt.TargetParams["creature_filter"] = "friendly";
            taunt.TargetParams["radius"] = "12";
            taunt.Payloads[0].Params["stat"] = "taunt";
            taunt.Payloads[0].Params["value"] = "1";
            List<SkillDefLintIssue> issues = Lint(taunt);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YSelfTargetHostileEffect);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect);

            // 纯友方（apply_buff / heal / cleanse）在 friendly 过滤下是合法友军光环 ⇒ 不红也不黄
            SkillDefV3 buff = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
            buff.TargetParams["creature_filter"] = "friendly";
            Assert.DoesNotContain(Lint(buff), i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect);
            Assert.DoesNotContain(Lint(buff), i => i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect);
        }

        [Fact]
        public void S2_EnemyTargetingFriendlyFilter_EscapeDoors_NoRed()
        {
            // ① creature_filter 缺省 / auto / enemy / 派系词：选区不是友军 ⇒ 本分支不适用
            foreach (string cf in new[] { null, "auto", "enemy", "undead" })
            {
                SkillDefV3 def = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.Damage);
                if (cf != null) def.TargetParams["creature_filter"] = cf;
                Assert.False(Has(Lint(def), SkillDefV3Lint.RAlliesTargetHostileEffect), "creature_filter=" + (cf ?? "<缺省>") + " 不得红");
            }

            // ② 非立即投送（投送枚举 / 受击修饰键）⇒ 不判方向
            Assert.False(Has(Lint(FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Empower, SkillPayloadKind.Damage))), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Projectile, SkillPayloadKind.Damage))), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.PersistentZone, SkillPayloadKind.Damage))), SkillDefV3Lint.RAlliesTargetHostileEffect));
            Assert.False(Has(Lint(FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.DashMove, SkillPayloadKind.Damage))), SkillDefV3Lint.RAlliesTargetHostileEffect));

            SkillDefV3 reactiveMod = FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.Damage));
            reactiveMod.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            Assert.False(Has(Lint(reactiveMod), SkillDefV3Lint.RAlliesTargetHostileEffect));

            SkillDefV3 channelMod = FriendlyFilter(Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.Damage));
            channelMod.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            Assert.False(Has(Lint(channelMod), SkillDefV3Lint.RAlliesTargetHostileEffect));

            // ③ allies_radius 带 friendly 过滤（双重写法）仍走原 allies_radius 路径红
            SkillDefV3 doubleWrite = Def(SkillTargeting.AlliesRadius, SkillDelivery.Instant, SkillPayloadKind.Damage);
            doubleWrite.TargetParams["creature_filter"] = "friendly";
            Assert.True(Has(Lint(doubleWrite), SkillDefV3Lint.RAlliesTargetHostileEffect));
        }

        private static SkillDefV3 FriendlyFilter(SkillDefV3 def)
        {
            def.TargetParams["creature_filter"] = "friendly";
            return def;
        }

        // ============================================================================================
        // 四、S3 敌方选区 × 纯友方方向（黄）
        // ============================================================================================

        [Fact]
        public void S3_EnemyTargetPureFriendly_IsYellow_ForAllEnemyTargetings()
        {
            foreach (SkillTargeting t in new[]
                     {
                         SkillTargeting.EnemyFrontSingle, SkillTargeting.EnemyCone, SkillTargeting.EnemyCircleSelf,
                         SkillTargeting.EnemyCirclePoint, SkillTargeting.EnemyLine
                     })
            {
                SkillDefV3 def = Def(t, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
                SkillDefLintIssue issue = Lint(def).SingleOrDefault(i => i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect);
                Assert.NotNull(issue);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("target_params", issue.Field);
                Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));
            }

            // 三种友方载荷都命中
            Assert.True(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.HealResource)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            Assert.True(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Cleanse)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            // 中性载荷搭头不阻断：apply_buff + summon 仍是给敌人上增益
            Assert.True(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff, SkillPayloadKind.Summon)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            // 显式 enemy 过滤（仍是敌方）：命中
            SkillDefV3 explicitEnemy = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
            explicitEnemy.TargetParams["creature_filter"] = "enemy";
            Assert.True(Has(Lint(explicitEnemy), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
        }

        [Fact]
        public void S3_EscapeDoors_CreatureFilterFriendly_AndMixedWarcry_NoCode()
        {
            // ① creature_filter 旁路（内置 40+ 条友军光环的真实写法）
            foreach (string cf in new[] { "friendly", "all", "tamed" })
            {
                SkillDefV3 def = Def(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
                def.TargetParams["creature_filter"] = cf;
                Assert.False(Has(Lint(def), SkillDefV3Lint.YEnemyTargetFriendlyEffect), "creature_filter=" + cf + " 必须旁路");
            }

            // ② 混合战吼（减益敌人 + 增益友军）：有敌方向载荷 ⇒ 不算纯友方
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.ApplyDebuff, SkillPayloadKind.ApplyBuff)),
                SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage, SkillPayloadKind.ApplyBuff)),
                SkillDefV3Lint.YEnemyTargetFriendlyEffect));

            // ③ 投送逃逸：empower（内置 W08_A09a 的真实形态）/ reactive 修饰键 / zone / dash
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Empower, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.PersistentZone, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.DashMove, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));

            SkillDefV3 reactiveMod = Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
            reactiveMod.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            Assert.False(Has(Lint(reactiveMod), SkillDefV3Lint.YEnemyTargetFriendlyEffect));

            // ④ 非友方方向（纯伤害）：不报 S3
            Assert.False(Has(Lint(Def(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, SkillPayloadKind.Damage)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
            // ⑤ self × 增益：不报 S3
            Assert.False(Has(Lint(Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff)), SkillDefV3Lint.YEnemyTargetFriendlyEffect));
        }

        // ============================================================================================
        // 六、S10 锁：本批不碰 apply_buff stat==stat2（386ce5b5 已是红码 param_value_symbol）
        // ============================================================================================

        [Fact]
        public void S10_RemainsRedViaParamValueSymbol_NotOurNewCode()
        {
            SkillDefV3 def = Def(SkillTargeting.Self, SkillDelivery.Instant, SkillPayloadKind.ApplyBuff);
            def.Payloads[0].Params["stat2"] = "damage_pct";
            def.Payloads[0].Params["value2"] = "5";
            List<SkillDefLintIssue> issues = Lint(def);
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol && i.Severity == SkillDefLintSeverity.Red);
            // 本批新增四码里没有任何一条去管 stat==stat2
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RAlliesTargetHostileEffect
                                              || i.Code == SkillDefV3Lint.YSelfTargetHostileEffect
                                              || i.Code == SkillDefV3Lint.YEnemyTargetFriendlyEffect);
        }

        private static Dictionary<string, string> Filter(string w)
        {
            return new Dictionary<string, string> { { SkillTargetEffectDirectionRules.CreatureFilterParamKey, w } };
        }
    }
}
