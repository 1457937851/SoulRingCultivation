using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊实时治理上限校验（SkillForgeLimitRules）：尘 2026-12-08「填超了当场红字，别等点保存被拒」。
    //
    // 覆盖点：
    //   ① 上限**单源**——每个语义槽都从传入的 SkillGovernanceLimitValues 实例取（换一份 limits 就跟着变）；
    //   ② 边界（== 上限不算超，> 上限才算）与三种"后果"措辞（保存被拒 / 施放被拒 / 运行期钳制）；
    //   ③ 键名→槽映射真值表（面板不自己写映射）；
    //   ④ 传送距离双档（敌 15 / 友 40 同表，只有敌方系目标才按敌军档提示）；
    //   ⑤ 源码锁：Core 文件内无上限字面量；面板侧「只显示不拦输入」、刷新接线到位、重建时清槽。
    // ============================================================================================
    public sealed class SkillForgeLimitRulesTests
    {
        private static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceLimitValues.Defaults.Clone();
        }

        /// <summary>
        /// 与 Defaults 逐字段都不同的上限表（每个数字都不撞默认值 ⇒ 任何"照抄默认值"的实现都会露馅）。
        /// </summary>
        private static SkillGovernanceLimitValues DistinctLimits()
        {
            return new SkillGovernanceLimitValues
            {
                MaxDmgScale = 3.5f,
                MaxRadiusMeters = 7.5f,
                MaxTargetsPerCastDefined = 5,
                MaxSummonsPerSkillCast = 2,
                MaxProjectilesPerCast = 4,
                FriendlyTeleportMaxMeters = 9.5f,
                EnemyTeleportMaxMeters = 6.25f,
                MaxChannelSeconds = 11f,
                MaxStaggerMul = 4.5f,
                MaxKnockbackMul = 6.5f,
            };
        }

        // ---- 语义槽全表（新增槽必须同时进本表与 Core，否则下面三条 Theory 不会覆盖它） ----

        public static TheoryData<string> AllFields()
        {
            return new TheoryData<string>
            {
                SkillForgeLimitRules.FieldDmgScale,
                SkillForgeLimitRules.FieldRadius,
                SkillForgeLimitRules.FieldSummonCount,
                SkillForgeLimitRules.FieldProjectileCount,
                SkillForgeLimitRules.FieldFriendlyTeleport,
                SkillForgeLimitRules.FieldEnemyTeleport,
                SkillForgeLimitRules.FieldChannelSeconds,
                SkillForgeLimitRules.FieldStagger,
                SkillForgeLimitRules.FieldKnockback,
            };
        }

        private static float ExpectedDefault(string field)
        {
            var d = SkillGovernanceLimitValues.Defaults;
            switch (field)
            {
                case SkillForgeLimitRules.FieldDmgScale: return d.MaxDmgScale;
                case SkillForgeLimitRules.FieldRadius: return d.MaxRadiusMeters;
                case SkillForgeLimitRules.FieldSummonCount: return d.MaxSummonsPerSkillCast;
                case SkillForgeLimitRules.FieldProjectileCount: return d.MaxProjectilesPerCast;
                case SkillForgeLimitRules.FieldFriendlyTeleport: return d.FriendlyTeleportMaxMeters;
                case SkillForgeLimitRules.FieldEnemyTeleport: return d.EnemyTeleportMaxMeters;
                case SkillForgeLimitRules.FieldChannelSeconds: return d.MaxChannelSeconds;
                case SkillForgeLimitRules.FieldStagger: return d.MaxStaggerMul;
                case SkillForgeLimitRules.FieldKnockback: return d.MaxKnockbackMul;
                default: throw new ArgumentException("未登记的语义槽：" + field);
            }
        }

        private static float ExpectedDistinct(string field)
        {
            var d = DistinctLimits();
            switch (field)
            {
                case SkillForgeLimitRules.FieldDmgScale: return d.MaxDmgScale;
                case SkillForgeLimitRules.FieldRadius: return d.MaxRadiusMeters;
                case SkillForgeLimitRules.FieldSummonCount: return d.MaxSummonsPerSkillCast;
                case SkillForgeLimitRules.FieldProjectileCount: return d.MaxProjectilesPerCast;
                case SkillForgeLimitRules.FieldFriendlyTeleport: return d.FriendlyTeleportMaxMeters;
                case SkillForgeLimitRules.FieldEnemyTeleport: return d.EnemyTeleportMaxMeters;
                case SkillForgeLimitRules.FieldChannelSeconds: return d.MaxChannelSeconds;
                case SkillForgeLimitRules.FieldStagger: return d.MaxStaggerMul;
                case SkillForgeLimitRules.FieldKnockback: return d.MaxKnockbackMul;
                default: throw new ArgumentException("未登记的语义槽：" + field);
            }
        }

        // ============================================================================================
        // ① 上限单源（变异「把某字段上限改成写死字面量」必红）
        // ============================================================================================

        [Theory]
        [MemberData(nameof(AllFields))]
        public void EveryField_TakesLimitFromGivenInstance(string field)
        {
            float limit;
            Assert.True(SkillForgeLimitRules.TryGetLimit(field, Limits(), out limit), "槽未登记：" + field);
            Assert.Equal(ExpectedDefault(field), limit, 4);

            Assert.True(SkillForgeLimitRules.TryGetLimit(field, DistinctLimits(), out limit), "槽未登记：" + field);
            Assert.Equal(ExpectedDistinct(field), limit, 4);
            Assert.NotEqual(ExpectedDefault(field), ExpectedDistinct(field));
        }

        [Theory]
        [MemberData(nameof(AllFields))]
        public void EveryField_CheckFollowsTheGivenInstance_NotHardcodedNumber(string field)
        {
            // 同一批数值在默认表下"刚好不超"，在收紧表下"必须超" ⇒ 判定确实跟着传入表走
            var tight = DistinctLimits();
            float tightLimit = ExpectedDistinct(field);

            float limit;
            string message;
            Assert.True(
                SkillForgeLimitRules.TryCheck(field, tightLimit + 1f, tight, out limit, out message),
                "收紧表下应判超限：" + field);
            Assert.Equal(tightLimit, limit, 4);
            Assert.NotEqual("", message);
        }

        [Fact]
        public void NullLimits_FallsBackToDefaults()
        {
            float limit;
            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldDmgScale, null, out limit));
            Assert.Equal(SkillGovernanceLimitValues.Defaults.MaxDmgScale, limit, 4);
        }

        [Fact]
        public void FinisherHpThresholdSlot_FollowsCfgSingleCap()
        {
            // 数值配置批 a1（spec §20 E9）：处决线槽的「绝对值域」= cfg 单体帽（不再读常量）
            float limit;
            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldFinisherHpThreshold, Limits(), out limit));
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, limit, 6);

            var raised = Limits();
            raised.MaxFinisherHpThresholdSingle = 0.9f;
            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldFinisherHpThreshold, raised, out limit));
            Assert.Equal(0.9f, limit, 6);
            Assert.False(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldFinisherHpThreshold, 0.85f, raised, out _, out _));
            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldFinisherHpThreshold, 0.85f, Limits(), out _, out _));
        }

        [Fact]
        public void UnknownField_HasNoLimit_AndNoMessage()
        {
            float limit;
            string message;
            Assert.False(SkillForgeLimitRules.TryGetLimit("not_a_governed_field", Limits(), out limit));
            Assert.False(SkillForgeLimitRules.TryCheck("not_a_governed_field", 9999f, Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        // ============================================================================================
        // ② 边界与措辞（三种"后果"不许混为一谈）
        // ============================================================================================

        [Fact]
        public void DmgScale_AtLimit_IsNotOver()
        {
            float limit;
            string message;
            string field = SkillForgeLimitRules.FieldDmgScale;
            Assert.False(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field), Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        [Fact]
        public void DmgScale_Over_ExactHumanSentence()
        {
            // 尘点名的字段与措辞（拍板原文：「超限就显示红字提示」+ 输入框给出上限与后果）
            // 数值配置批 a2（spec §20 E5）：dmg_scale 翻为**组合生效层**——写门拒 + 内置/历史值运行期按帽生效，
            // 尾句两句都要说（单源 TailOf，面板禁自拼）。
            float limit;
            string message;
            string field = SkillForgeLimitRules.FieldDmgScale;
            Assert.True(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field) + 0.01f, Limits(), out limit, out message));
            Assert.Equal(
                "超过治理上限 " + Num(ExpectedDefault(field)) + "，保存将被拒绝；内置与历史值运行期按 "
                    + Num(ExpectedDefault(field)) + " 生效",
                message);
        }

        [Theory]
        [MemberData(nameof(AllFields))]
        public void EveryField_MessageCarriesLimitAndItsUnit(string field)
        {
            float limit;
            string message;
            float over = ExpectedDefault(field) * 2f;
            Assert.True(SkillForgeLimitRules.TryCheck(field, over, Limits(), out limit, out message), "应判超限：" + field);
            Assert.Contains(Num(ExpectedDefault(field)), message, StringComparison.Ordinal);
            Assert.Contains(UnitSuffix(field), message, StringComparison.Ordinal);
        }

        [Theory]
        [MemberData(nameof(AllFields))]
        public void EveryField_HasOneOfThreeHonestTails(string field)
        {
            float limit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field) * 2f, Limits(), out limit, out message));
            switch (SkillForgeLimitRules.EnforcementOf(field))
            {
                case SkillForgeLimitEnforcement.SaveGate:
                    Assert.Contains("保存将被拒绝", message, StringComparison.Ordinal);
                    Assert.DoesNotContain("施放时", message, StringComparison.Ordinal);
                    break;
                case SkillForgeLimitEnforcement.RuntimeReject:
                    Assert.Contains("施放时将被拒绝", message, StringComparison.Ordinal);
                    Assert.DoesNotContain("保存将被拒绝", message, StringComparison.Ordinal);
                    break;
                case SkillForgeLimitEnforcement.RuntimeClamp:
                    Assert.Contains("钳到", message, StringComparison.Ordinal);
                    Assert.DoesNotContain("保存将被拒绝", message, StringComparison.Ordinal);
                    break;
                // 数值配置批 a2（spec §20 E5）：组合层两句都要在，且必须区分「保存」与「运行期」
                case SkillForgeLimitEnforcement.SaveGateAndRuntimeClamp:
                    Assert.Contains("保存将被拒绝", message, StringComparison.Ordinal);
                    Assert.Contains("运行期按", message, StringComparison.Ordinal);
                    Assert.Contains("生效", message, StringComparison.Ordinal);
                    break;
                default:
                    Assert.Fail("未知生效层：" + field);
                    break;
            }
        }

        [Fact]
        public void Enforcement_TableIsExplicit()
        {
            // 数值配置批 a2（spec §20 E5）翻面：a2 起运行期钳制逐键落地 ⇒ 六格从「只有写门拒」变「写门拒 + 运行期钳」；
            // 仍只有写门的：友军传送（运行期无钳）、削韧/击退（不在 E1 逐键表内）。
            foreach (string field in new[]
                     {
                         SkillForgeLimitRules.FieldDmgScale,
                         SkillForgeLimitRules.FieldRadius,
                         SkillForgeLimitRules.FieldSummonCount,
                         SkillForgeLimitRules.FieldProjectileCount,
                         SkillForgeLimitRules.FieldFinisherHpThreshold,
                     })
            {
                Assert.Equal(SkillForgeLimitEnforcement.SaveGateAndRuntimeClamp, SkillForgeLimitRules.EnforcementOf(field));
            }
            Assert.Equal(SkillForgeLimitEnforcement.SaveGate, SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldFriendlyTeleport));
            Assert.Equal(SkillForgeLimitEnforcement.SaveGate, SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldStagger));
            Assert.Equal(SkillForgeLimitEnforcement.SaveGate, SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldKnockback));
            Assert.Equal(SkillForgeLimitEnforcement.RuntimeReject, SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldEnemyTeleport));
            Assert.Equal(SkillForgeLimitEnforcement.RuntimeClamp, SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldChannelSeconds));
        }

        [Fact]
        public void NonFiniteValues_AreNotJudgedHere()
        {
            float limit;
            string message;
            string field = SkillForgeLimitRules.FieldDmgScale;
            Assert.False(SkillForgeLimitRules.TryCheck(field, float.NaN, Limits(), out limit, out message));
            Assert.False(SkillForgeLimitRules.TryCheck(field, float.PositiveInfinity, Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        /// <summary>
        /// 整数槽的小数与写门同口径：CheckLimits / ClampInPlace 对 max_targets / 召唤数 / 投射物数走 int.TryParse，
        /// 填 24.5 解析失败 ⇒ 写门不判不拒。面板若报「保存将被拒绝」就是假声明 ⇒ 小数不报。
        /// </summary>
        [Theory]
        [InlineData(SkillForgeLimitRules.FieldSummonCount)]
        [InlineData(SkillForgeLimitRules.FieldProjectileCount)]
        public void IntegerSlots_IgnoreFractionalValues_SameAsWriteGate(string field)
        {
            Assert.True(SkillForgeLimitRules.IsIntegerSlot(field));
            float limit;
            string message;
            Assert.False(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field) + 0.5f, Limits(), out limit, out message));
            Assert.Equal("", message);
            // 整数溢照报
            Assert.True(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field) + 1f, Limits(), out limit, out message));
        }

        [Fact]
        public void NonIntegerSlots_AreNotIntegerSlots()
        {
            Assert.False(SkillForgeLimitRules.IsIntegerSlot(SkillForgeLimitRules.FieldDmgScale));
            Assert.False(SkillForgeLimitRules.IsIntegerSlot(SkillForgeLimitRules.FieldRadius));
            Assert.False(SkillForgeLimitRules.IsIntegerSlot(SkillForgeLimitRules.FieldChannelSeconds));
            Assert.False(SkillForgeLimitRules.IsIntegerSlot("not_a_governed_field"));
        }

        [Fact]
        public void ZeroAndNegative_AreNotOver_ForCountFields()
        {
            // 计数类槽的 0 / 负值 = 不限（写门口径），面板不许把它当超限
            float limit;
            string message;
            Assert.False(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldSummonCount, -1f, Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        // ============================================================================================
        // ③ 键名 → 语义槽映射真值表（面板不自己写映射）
        // ============================================================================================

        [Fact]
        public void TargetParamKeys_MapToGovernedSlots()
        {
            Assert.Equal(SkillForgeLimitRules.FieldRadius, SkillForgeLimitRules.TargetParamField("radius"));
            // 退役批 R3a：max_targets 机制已删 ⇒ 该键不再映射任何治理槽
            Assert.Null(SkillForgeLimitRules.TargetParamField("max_targets"));
            Assert.Null(SkillForgeLimitRules.TargetParamField("range"));
            Assert.Null(SkillForgeLimitRules.TargetParamField("count"));
            Assert.Null(SkillForgeLimitRules.TargetParamField(""));
            Assert.Null(SkillForgeLimitRules.TargetParamField(null));
        }

        [Fact]
        public void DeliveryParamKeys_MapToGovernedSlots()
        {
            Assert.Equal(SkillForgeLimitRules.FieldRadius, SkillForgeLimitRules.DeliveryParamField("radius"));
            // splash_radius 与 radius 同表（写门也是同一张 MaxRadiusMeters）
            Assert.Equal(SkillForgeLimitRules.FieldRadius, SkillForgeLimitRules.DeliveryParamField("splash_radius"));
            Assert.Equal(SkillForgeLimitRules.FieldProjectileCount, SkillForgeLimitRules.DeliveryParamField("count"));
            Assert.Equal(SkillForgeLimitRules.FieldFriendlyTeleport, SkillForgeLimitRules.DeliveryParamField("distance"));
            Assert.Null(SkillForgeLimitRules.DeliveryParamField("speed"));
            Assert.Null(SkillForgeLimitRules.DeliveryParamField(null));
        }

        [Fact]
        public void PayloadParamKeys_MapToGovernedSlots()
        {
            Assert.Equal(SkillForgeLimitRules.FieldRadius, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Damage, "radius"));
            Assert.Equal(SkillForgeLimitRules.FieldSummonCount, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Summon, "count"));
            // 非召唤载荷的 count 不在治理表里（写门也不判它）⇒ 不校验
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Damage, "count"));
            // 积分-d 单 2（§8）：块内伤害倍率（damage / dot / launch_projectile）现在有治理槽，
            // 但槽是**独立字段** payload_scale（纯运行期钳），不是 FieldDmgScale（写门拒 + 钳）——
            // 写门不查块内 scale，映射到 FieldDmgScale 会产「保存将被拒绝」的假声明。
            Assert.Equal(SkillForgeLimitRules.FieldPayloadScale, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Damage, "scale"));
            Assert.Equal(SkillForgeLimitRules.FieldPayloadScale, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Dot, "scale"));
            Assert.Equal(SkillForgeLimitRules.FieldPayloadScale, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.LaunchProjectile, "scale"));
            // 其它 kind 的 scale 不经运行期块内钳（召唤 scale 是体型，不归这张尺）
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Summon, "scale"));
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.ApplyBuff, "scale"));
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Summon, null));
            // 片 3a（Q8）：削韧/击退只被 damage 消费（per-kind 放行表）⇒ 只在 damage 下挂槽
            Assert.Equal(SkillForgeLimitRules.FieldStagger, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Damage, "stagger"));
            Assert.Equal(SkillForgeLimitRules.FieldKnockback, SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Damage, "knockback"));
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Summon, "stagger"));
            Assert.Null(SkillForgeLimitRules.PayloadParamField(SkillPayloadKind.Dot, "knockback"));
        }

        [Fact]
        public void PayloadScaleSlot_IsRuntimeClampOnly_AndSaysTheTruth()
        {
            // §8 阻塞③：块内 scale 的生效层只能是「运行期钳」，尾句禁出现「保存将被拒绝」。
            Assert.Equal(SkillForgeLimitEnforcement.RuntimeClamp,
                SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldPayloadScale));
            Assert.NotEqual(SkillForgeLimitEnforcement.SaveGateAndRuntimeClamp,
                SkillForgeLimitRules.EnforcementOf(SkillForgeLimitRules.FieldPayloadScale));

            var limits = SkillGovernanceLimitValues.Defaults;
            float limit;
            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldPayloadScale, limits, out limit));
            Assert.Equal(limits.MaxDmgScale, limit, 4);   // 与 ClampPayloadScale 同一张尺

            float msgLimit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldPayloadScale,
                limit + 1f, limits, out msgLimit, out message));
            Assert.Contains("块内伤害倍率上限", message);
            Assert.Contains("运行期将被钳到", message);
            Assert.DoesNotContain("保存将被拒绝", message);

            // 未超帽不渲染；整数槽判据不适用于本槽（scale 是小数）
            Assert.False(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldPayloadScale,
                limit, limits, out msgLimit, out message));
            Assert.Equal("", message);
            Assert.False(SkillForgeLimitRules.IsIntegerSlot(SkillForgeLimitRules.FieldPayloadScale));
        }

        // ============================================================================================
        // ④ 传送距离双档（敌 15 / 友 40 同表）
        // ============================================================================================

        [Fact]
        public void Teleport_WithinEnemyCap_NoRed_EvenForEnemyTargeting()
        {
            float limit;
            string message;
            float enemyCap = SkillGovernanceLimitValues.Defaults.EnemyTeleportMaxMeters;
            Assert.False(SkillForgeLimitRules.TryCheckTeleportDistance(
                enemyCap, SkillTargeting.EnemyCone, Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        [Fact]
        public void Teleport_OverEnemyCap_EnemyTargeting_WarnsAboutCast()
        {
            float limit;
            string message;
            float enemyCap = SkillGovernanceLimitValues.Defaults.EnemyTeleportMaxMeters;
            Assert.True(SkillForgeLimitRules.TryCheckTeleportDistance(
                enemyCap + 1f, SkillTargeting.EnemyCone, Limits(), out limit, out message));
            Assert.Equal(enemyCap, limit, 4);
            Assert.Contains("敌军传送上限", message, StringComparison.Ordinal);
            Assert.Contains("施放时将被拒绝", message, StringComparison.Ordinal);
            Assert.DoesNotContain("保存将被拒绝", message, StringComparison.Ordinal);
        }

        [Fact]
        public void Teleport_OverEnemyCap_AllyTargeting_NoRed()
        {
            // 友军传送只吃写门 40m；20m 的队友传送是合法设计，不许报红
            float limit;
            string message;
            float enemyCap = SkillGovernanceLimitValues.Defaults.EnemyTeleportMaxMeters;
            Assert.False(SkillForgeLimitRules.TryCheckTeleportDistance(
                enemyCap + 5f, SkillTargeting.AlliesRadius, Limits(), out limit, out message));
            Assert.Equal("", message);
        }

        [Fact]
        public void Teleport_OverFriendlyCap_ReportsSaveGate_EvenForEnemyTargeting()
        {
            float limit;
            string message;
            float friendlyCap = SkillGovernanceLimitValues.Defaults.FriendlyTeleportMaxMeters;
            Assert.True(SkillForgeLimitRules.TryCheckTeleportDistance(
                friendlyCap + 5f, SkillTargeting.EnemyCone, Limits(), out limit, out message));
            Assert.Equal(friendlyCap, limit, 4);
            Assert.Contains("友军传送上限", message, StringComparison.Ordinal);
            Assert.Contains("保存将被拒绝", message, StringComparison.Ordinal);
        }

        [Fact]
        public void EnemySideTargeting_TableIsExplicit()
        {
            Assert.True(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.EnemyFrontSingle));
            Assert.True(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.EnemyCone));
            Assert.True(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.EnemyCircleSelf));
            Assert.True(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.EnemyCirclePoint));
            Assert.True(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.EnemyLine));
            Assert.False(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.Self));
            Assert.False(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.AlliesRadius));
            Assert.False(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.WorldTerrain));
            Assert.False(SkillForgeLimitRules.IsEnemySideTargeting(SkillTargeting.None));
        }

        // ============================================================================================
        // ⑤ 源码锁
        // ============================================================================================

        /// <summary>
        /// 「只在有 teleport_targets 载荷时才判 distance」门（与写门 HasTeleportBlock 同条件）：
        /// dash 的 distance 是位移距离，不许被传送上限误报。
        /// </summary>
        [Fact]
        public void TeleportDistanceGate_RequiresTeleportPayload()
        {
            Assert.False(SkillForgeLimitRules.HasTeleportTargetsPayload(null));

            var dash = new SkillDefV3 { SkillId = "CUST_DASH_ONLY" };
            dash.DeliveryParams["distance"] = "50";
            dash.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            Assert.False(SkillForgeLimitRules.HasTeleportTargetsPayload(dash));

            var teleport = new SkillDefV3 { SkillId = "CUST_TELEPORT_ONLY" };
            teleport.DeliveryParams["distance"] = "50";
            teleport.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.TeleportTargets });
            Assert.True(SkillForgeLimitRules.HasTeleportTargetsPayload(teleport));
        }

        /// <summary>面板侧同条件门必顶存在（否则冲刺 50m 会误报「保存将被拒绝」）。</summary>
        [Fact]
        public void SourceLock_TeleportProbeGatesOnTeleportPayload()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(panel, "private static Func<SkillDefV3, string> TeleportDistanceProbe(Func<SkillDefV3, string> readRaw)");
            Assert.Contains("SkillForgeLimitRules.HasTeleportTargetsPayload(def)", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 单源红线：Core 规则文件里**不许出现上限字面量**（10/30/24/3/12/15/40/1800 只能来自 limits 实例）。
        /// 变异「把某字段上限改成写死字面量」的静态兜底（数据侧兜底见 ①的收紧表用例）。
        /// </summary>
        [Fact]
        public void SourceLock_CoreRulesHaveNoHardcodedLimitLiterals()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeLimitRules.cs"));
            var forbidden = new Regex(@"(?<![0-9A-Za-z_.])(10|30|24|12|15|40|1800|3)[fF]?(?![0-9A-Za-z_.])");
            Match m = forbidden.Match(code);
            Assert.False(m.Success, "Core 规则文件出现上限字面量（必须从 limits 取）：" + m.Value);
        }

        /// <summary>
        /// 面板接线：实时校验行必须挂在既有刷新链上（AfterEdit ⇒ RefreshLimitHints），否则"改完不刷新"。
        /// </summary>
        [Fact]
        public void SourceLock_PanelRefreshesHintsOnEveryEdit()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void AfterEdit(SkillDefV3 def, string changedField)");
            Assert.Contains("RefreshLimitHints(def)", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 只显示不拦输入（工单红线 8）：校验行构造/刷新只读定义，绝不写回、绝不钳制。
        /// 变异「把输入时钳制加上」会让可执行代码里出现写入/钳制调用 ⇒ 本锁必红。
        /// </summary>
        [Fact]
        public void SourceLock_LimitHintRowsNeverWriteOrClamp()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string build = SourceLockKit.ExtractMethodBodyCode(panel, "private static void BuildLimitHintRow(");
            string refresh = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RefreshLimitHint(LimitHintRow slot, SkillDefV3 def)");

            foreach (string body in new[] { build, refresh })
            {
                Assert.DoesNotContain("SkillForgeFieldAccess.SetValue", body, StringComparison.Ordinal);
                Assert.DoesNotContain("SkillForgeEditing.Set", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Mathf.Clamp", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Math.Min", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Math.Max", body, StringComparison.Ordinal);
                Assert.DoesNotContain(".DmgScale =", body, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// 顶层数值提交通路不许被治理上限拦（玩家可以填 999，只是当场看到红字）。
        /// </summary>
        [Fact]
        public void SourceLock_InputCommitPathDoesNotGateOnGovernanceLimits()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(panel, "private static void OnControlCommit(ControlRow row, string rawValue)");
            Assert.Contains("SkillForgeFieldAccess.SetValue(def, row.Field, value)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeLimitRules", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Mathf.Clamp", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 单源：面板判定必须读 SkillGovernanceRules.RuntimeLimits（写门/编辑器 lint 同一实例），
        /// 不许自己 new 一份 limits 或另写数字。
        /// </summary>
        [Fact]
        public void SourceLock_PanelUsesRuntimeLimitsInstance()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(panel, "private static Func<SkillDefV3, string> LimitProbe(");
            Assert.Contains("SkillGovernanceRules.RuntimeLimits", body, StringComparison.Ordinal);
            Assert.DoesNotContain("new SkillGovernanceLimitValues", body, StringComparison.Ordinal);
        }

        /// <summary>面板重建时必须清槽（否则旧 TMP_Text 悬垂 + 行数无限累积）。</summary>
        [Fact]
        public void SourceLock_ParamPanelRebuildClearsHintSlots()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RebuildParamPanel()");
            Assert.Contains("s_limitHintRows.Clear();", body, StringComparison.Ordinal);
        }

        /// <summary>红字前缀与配色（超限才出现；正常时不渲染任何行）。</summary>
        [Fact]
        public void SourceLock_HintRowUsesWarnRedAndTrianglePrefix()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string refresh = SourceLockKit.ExtractMethodBody(panel, "private static void RefreshLimitHint(LimitHintRow slot, SkillDefV3 def)");
            Assert.Contains("\"⚠ \"", refresh, StringComparison.Ordinal);
            Assert.Contains("SetActive(", refresh, StringComparison.Ordinal);

            string build = SourceLockKit.ExtractMethodBody(panel, "private static void BuildLimitHintRow(");
            Assert.Contains("DdUiKit.NativePalette.WarnRed", build, StringComparison.Ordinal);
        }

        /// <summary>
        /// 基础档「大小」旋钮（c.Field = target_params.radius，走共享控件循环而非参数字典行）必须也有实时校验行：
        /// 基础档是默认档，漏了等于「最常用的那一档没有红字」。
        /// </summary>
        [Fact]
        public void SourceLock_BasicTierRadiusKnobRetired_RadiusLimitLivesOnTargetCard()
        {
            // 批 C P3a（单档化，翻面）：基础档 6 旋钮（含 target_params.radius）整条路径退役 ⇒
            // 半径实时上限红字的「基础档专用插点」也一并删除；半径改由目标卡的 LayerTarget meta 行承载。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            Assert.DoesNotContain("BasicRadiusLimitHint", panel, StringComparison.Ordinal);
            Assert.DoesNotContain("CollectBasicKnobs", panel, StringComparison.Ordinal);
            // 半径字段仍然在目标层 meta 表里（有落点、可编辑）
            Assert.Contains("LayerTarget, \"radius\"", ReadSource("src", "Core", "ForgeFieldMetaTable.cs"), StringComparison.Ordinal);
        }

        /// <summary>dmg_scale 行（三档共享控件循环）必须真挂上实时校验行。</summary>
        [Fact]
        public void SourceLock_DmgScaleRowHasLiveLimitHint()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            Assert.Contains("SkillForgeLimitRules.FieldDmgScale", panel, StringComparison.Ordinal);
            Assert.Contains("DmgScaleLimitHint", panel, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑥ 片 3a（Q8）：削韧/击退帽同源 + 米制显示换算
        // ============================================================================================

        [Fact]
        public void Knockback_DisplayCap_IsLimitTimesMetersPerMul_NotHardcoded()
        {
            // 同源点锁：显示帽 = TryGetLimit × KnockbackMetersPerMul（默认与收紧两张表都成立）。
            // 变异「把 100 米写死」在收紧表（6.5 倍 ⇒ 65 米）上必红。
            float limit;
            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldKnockback, Limits(), out limit));
            Assert.Equal(limit * SkillParamRules.KnockbackMetersPerMul,
                SkillForgeLimitRules.DisplayLimitOf(SkillForgeLimitRules.FieldKnockback, limit), 4);

            Assert.True(SkillForgeLimitRules.TryGetLimit(SkillForgeLimitRules.FieldKnockback, DistinctLimits(), out limit));
            Assert.Equal(limit * SkillParamRules.KnockbackMetersPerMul,
                SkillForgeLimitRules.DisplayLimitOf(SkillForgeLimitRules.FieldKnockback, limit), 4);
            Assert.NotEqual(SkillParamRules.MaxKnockbackMul * SkillParamRules.KnockbackMetersPerMul,
                SkillForgeLimitRules.DisplayLimitOf(SkillForgeLimitRules.FieldKnockback, limit), 4);

            // 其余字段显示值 = 上限本身（不偷乘量纲）
            Assert.Equal(7.5f, SkillForgeLimitRules.DisplayLimitOf(SkillForgeLimitRules.FieldRadius, 7.5f), 4);
        }

        [Fact]
        public void StaggerAndKnockback_MessageUsesOwnSubjectAndMeters()
        {
            float limit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldStagger,
                ExpectedDefault(SkillForgeLimitRules.FieldStagger) + 1f, Limits(), out limit, out message));
            Assert.Contains("削韧上限", message, StringComparison.Ordinal);
            Assert.Contains("倍", message, StringComparison.Ordinal);

            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldKnockback,
                ExpectedDefault(SkillForgeLimitRules.FieldKnockback) + 1f, Limits(), out limit, out message));
            Assert.Contains("击退上限", message, StringComparison.Ordinal);
            // 文案报米（倍率 × 换算系数），不是 wire 倍率
            Assert.Contains(Num(SkillParamRules.MaxKnockbackMul * SkillParamRules.KnockbackMetersPerMul) + " 米",
                message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(SkillForgeLimitRules.FieldStagger)]
        [InlineData(SkillForgeLimitRules.FieldKnockback)]
        public void StaggerKnockback_AtCapIsNotOver_OverByPointOneIsOver(string field)
        {
            float limit;
            string message;
            Assert.False(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field), Limits(), out limit, out message));
            Assert.Equal("", message);
            Assert.True(SkillForgeLimitRules.TryCheck(field, ExpectedDefault(field) + 0.01f, Limits(), out limit, out message));
            Assert.False(SkillForgeLimitRules.IsIntegerSlot(field));
        }

        [Fact]
        public void GovernanceDefaults_ReuseSyntaxLayerCaps_NoSecondNumber()
        {
            // 同源引用锁（禁造第二个数）：治理默认值就是语法层常量本身
            Assert.Equal(SkillParamRules.MaxStaggerMul, SkillGovernanceLimitValues.Defaults.MaxStaggerMul, 4);
            Assert.Equal(SkillParamRules.MaxKnockbackMul, SkillGovernanceLimitValues.Defaults.MaxKnockbackMul, 4);
            // 拍板值点锁：击退帽 100 米 = 倍率 10 × 换算 10（语法层零改动）
            Assert.Equal(100f,
                SkillGovernanceLimitValues.Defaults.MaxKnockbackMul * SkillParamRules.KnockbackMetersPerMul, 4);
        }

        [Fact]
        public void Sanitize_ConvergesDirtyStaggerKnockback_ToDefaults()
        {
            // 新增字段必须同时进 Sanitize（审察 s3）：NaN/0/负 ⇒ 回落默认，不能留下非法上限
            var v = new SkillGovernanceLimitValues { MaxStaggerMul = float.NaN, MaxKnockbackMul = 0f };
            v.Sanitize();
            Assert.Equal(SkillGovernanceLimitValues.Defaults.MaxStaggerMul, v.MaxStaggerMul, 4);
            Assert.Equal(SkillGovernanceLimitValues.Defaults.MaxKnockbackMul, v.MaxKnockbackMul, 4);
        }

        // ---- 小工具 ----

        private static string Num(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string UnitSuffix(string field)
        {
            switch (field)
            {
                case SkillForgeLimitRules.FieldRadius:
                case SkillForgeLimitRules.FieldFriendlyTeleport:
                case SkillForgeLimitRules.FieldEnemyTeleport:
                case SkillForgeLimitRules.FieldKnockback:
                    return " 米";
                case SkillForgeLimitRules.FieldSummonCount: return " 只";
                case SkillForgeLimitRules.FieldProjectileCount: return " 发";
                case SkillForgeLimitRules.FieldChannelSeconds: return " 秒";
                case SkillForgeLimitRules.FieldStagger: return " 倍";
                default: return "";
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
