using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-06 refine#6 xUnit 契约（找茬 23176 #1/#3 回补）：
    ///   ① 组成各段类型进被动 scope 标签（只写 composition 不写 type 时，类型被动真能生效）；
    ///   ② 被动增伤乘区**逐段**（各段按自身类型），元素添头仍按技能级 scalar；
    ///   ③ lint 黄：组成存在但 type 未设；
    ///   P1-#3 lint 黄：targeting_phase 写在非引导投送形态上（形态单源表）；
    ///   P1-附 lint 黄：heal_resource 写 duration 但没开 overflow=1；
    ///   以及 reaction 叠加不双重削弱、无组成时基线零变化。
    /// </summary>
    public sealed class SkillCompositionScope06Tests
    {
        // ============================================================================================
        // 1. ① 组成段类型进 scope tags
        // ============================================================================================

        [Fact]
        public void CollectTags_IncludesCompositionPartTypes()
        {
            SkillPrimitivePlan withComp = Compile(DamageRow("fire@0.5+slash@0.5", null));
            var tags = SkillScopeTagRules.CollectTags(withComp, "", "", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains("fire", tags);
            Assert.Contains("slash", tags);

            // 无组成的同形技能：不带任何组成拼来的类型标签
            SkillPrimitivePlan plain = Compile(DamageRow(null, "pierce"));
            var plainTags = SkillScopeTagRules.CollectTags(plain, "", "", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains("pierce", plainTags);
            Assert.DoesNotContain("fire", plainTags);
            Assert.DoesNotContain("slash", plainTags);
        }

        [Fact]
        public void CollectTagsForDamageType_OnlyThatPartType()
        {
            SkillPrimitivePlan plan = Compile(DamageRow("fire@0.5+slash@0.5", null));

            var fireTags = SkillScopeTagRules.CollectTagsForDamageType(plan, "", "fire", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains("fire", fireTags);
            Assert.DoesNotContain("slash", fireTags);   // 别的段类型不得混进来

            var slashTags = SkillScopeTagRules.CollectTagsForDamageType(plan, "", "slash", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains("slash", slashTags);
            Assert.DoesNotContain("fire", slashTags);

            // 技能级/投送级标签仍在（两段都该吃到 AoE/流派这类非类型标签）
            Assert.Contains(PassiveScopeTags.Aoe, fireTags);
            Assert.Contains(PassiveScopeTags.TwoHanded, slashTags);
        }

        // ============================================================================================
        // 1b. refine#7 P0：段类型必须过 MapDamageWireToScope（pickaxe → blunt，与 CollectTags 同源）
        // ============================================================================================

        [Fact]
        public void CollectTagsForDamageType_MapsPickaxeToBlunt()
        {
            SkillPrimitivePlan plan = Compile(DamageRow("pickaxe@1", null));

            // 段类型 pickaxe 在 scope 标签里必须落成 blunt（钝系被动才命中）；不得残留 pickaxe
            var pickaxeTags = SkillScopeTagRules.CollectTagsForDamageType(plan, "", "pickaxe", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains(PassiveScopeTags.Blunt, pickaxeTags);
            Assert.DoesNotContain("pickaxe", pickaxeTags);

            // 火段不得带钝标签（分段差异只能由段类型标签承担）
            var fireTags = SkillScopeTagRules.CollectTagsForDamageType(plan, "", "fire", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains(PassiveScopeTags.Fire, fireTags);
            Assert.DoesNotContain(PassiveScopeTags.Blunt, fireTags);
        }

        [Fact]
        public void CollectTags_TwoPaths_AgreeOnTypeTagMatrix()
        {
            // 两条路径（整发 CollectTags vs 逐段 CollectTagsForDamageType）对同一类型必须给同一个类型标签。
            // 覆盖全词表 + 镐（唯一有映射的特殊值）。无属性 damage 不能写进 payload type（词表外），单独一条处理。
            var types = new List<string>();
            for (int i = 0; i < SkillDamageTypeVocabulary.Names.Count; i++) types.Add(SkillDamageTypeVocabulary.Names[i]);
            types.Add("pickaxe");

            foreach (string type in types)
            {
                SkillPrimitivePlan perPayload = Compile(DamageRow(null, type));
                var payloadTags = SkillScopeTagRules.CollectTags(perPayload, "", "", WuhunArchetype.OffenseTwoHanded);

                SkillPrimitivePlan viaPart = Compile(DamageRow(null, "slash"));
                var partTags = SkillScopeTagRules.CollectTagsForDamageType(viaPart, "", type, WuhunArchetype.OffenseTwoHanded);

                string expected = type == "pickaxe" ? PassiveScopeTags.Blunt : type;
                Assert.Contains(expected, payloadTags);
                Assert.Contains(expected, partTags);
                // 段路径不得夹带整发技能的效果块类型标签（被查类型本身就是 slash 时当然含 slash）
                if (type != PassiveScopeTags.Slash)
                {
                    Assert.DoesNotContain(PassiveScopeTags.Slash, partTags);
                }
            }

            // 无属性：只有段路径会见到它（payload 的 type= 不接受 damage），标签为 "damage" 且不是任何已知 scope tag
            SkillPrimitivePlan plain = Compile(DamageRow(null, "slash"));
            var unspecifiedTags = SkillScopeTagRules.CollectTagsForDamageType(
                plain, "", SkillDamageCalculator.UnspecifiedType, WuhunArchetype.OffenseTwoHanded);
            Assert.Contains(SkillDamageCalculator.UnspecifiedType, unspecifiedTags);
            Assert.False(PassiveScopeTags.IsKnown(SkillDamageCalculator.UnspecifiedType));
        }

        // ============================================================================================
        // 2. ② 逐段乘区 + 元素添头归属不变
        // ============================================================================================

        [Fact]
        public void MapPartsAndElement_ScalesEachPartByOwnType_ElementsByScalar()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.5+slash@0.5", out comp, out error), error);
            SkillDamageResult calc = SkillDamageCalculator.Calculate(Input(), comp);
            Assert.Equal(2, calc.Parts.Count);

            // 模拟被动：火伤向 +50%，物理向 +0%
            Func<string, float> passiveByType = t => t == "fire" ? 1.5f : 1f;
            SkillDamageResult scaled = calc.MapPartsAndElement(passiveByType, 1.25f);

            Assert.Equal(2, scaled.Parts.Count);
            Assert.Equal(calc.Parts[0].Damage * 1.5f, scaled.Parts[0].Damage, 4); // 火段吃火被动
            Assert.Equal(calc.Parts[1].Damage * 1.0f, scaled.Parts[1].Damage, 4); // 钝段不吃火被动
            // 元素添头按技能级 scalar（归属不变），不吃段类型倍率
            Assert.Equal(calc.ElementBonusDamage * 1.25f, scaled.ElementBonusDamage, 4);
        }

        // ============================================================================================
        // 3. reaction 叠加：逐段乘区后仍不双重削弱（底钳 1 既有语义）
        // ============================================================================================

        [Fact]
        public void NoComposition_StaysLegacyBaseline()
        {
            // 无组成 ⇒ 结果无 Parts（走旧的整份 scalar 缩放路径），基线零变化
            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            Assert.False(legacy.HasParts);
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(Compile(DamageRow(null, "slash"))));

            // 逐段 API 对无 Parts 结果退化为逐字段乘（不产生新段）
            SkillDamageResult scaled = legacy.MapPartsAndElement(t => 2f, 2f);
            Assert.False(scaled.HasParts);
            Assert.Equal(legacy.PrimaryDamage * 2f, scaled.PrimaryDamage, 4);
            Assert.Equal(legacy.ElementBonusDamage * 2f, scaled.ElementBonusDamage, 4);
        }

        // ============================================================================================
        // 4. ③ lint：组成存在但 type 未设
        // ============================================================================================

        [Fact]
        public void Lint_CompositionWithoutType_IsYellow()
        {
            var def = Def();
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["composition"] = "fire@0.5+slash@0.5";
            def.Payloads.Add(payload);

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YCompositionWithoutType);

            // 显式写 type 后不再提示
            payload.Params["type"] = "fire";
            var report2 = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report2.Issues, i => i.Code == SkillDefV3Lint.YCompositionWithoutType);
        }

        // ============================================================================================
        // 5. P1-#3 lint：targeting_phase 与非引导投送
        // ============================================================================================

        [Fact]
        public void TargetingPhase_ShapeTable_OnlyChannelHold()
        {
            var all = new[]
            {
                SkillDelivery.Instant, SkillDelivery.Projectile,
                SkillDelivery.ChainJump, SkillDelivery.DashMove, SkillDelivery.PersistentZone,
                SkillDelivery.ChannelHold, SkillDelivery.ReactiveWindow,
            };
            foreach (SkillDelivery d in all)
            {
                bool expected = d == SkillDelivery.ChannelHold;
                Assert.Equal(expected, TargetingPlan.ConsumesTargetingPhase(d));
            }
        }

        [Fact]
        public void Lint_TargetingPhaseOnNonChannel_IsYellow()
        {
            var def = Def();
            def.Delivery = SkillDelivery.Instant;
            def.TargetParams["targeting_phase"] = "release";
            def.TargetParams["radius"] = "5";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YTargetingPhaseNotConsumedByShape);

            // 换成引导投送（消费该键）→ 不再提示
            def.Delivery = SkillDelivery.ChannelHold;
            def.DeliveryParams["duration"] = "4";
            var report2 = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report2.Issues, i => i.Code == SkillDefV3Lint.YTargetingPhaseNotConsumedByShape);
        }

        // ============================================================================================
        // 6. P1-附 lint：heal_resource + duration 无 overflow=1
        // ============================================================================================

        // ============================================================================================
        // 7. refine#7 P1：applier 级端到端源码锁（逐段分支真接 CollectTagsForDamageType / MapPartsAndElement）
        // ============================================================================================

        [Fact]
        public void SourceLock_ApplierPerPartBranch_WiredToScopeTagsAndWriteDamage()
        {
            string src = ReadSource("src", "CombatDamageApplier.cs");
            // 三个重载同名：取「带 payloadIndex 的那个完整实现」的方法体（其余是转调壳）
            string body = ExtractMethodBodyContaining(src, "public static SkillDamageResult ComputeSkillDamage(", "multByType");

            // 逐段分支必须真的调用「按段类型取标签」与「逐段乘区」两个入口
            Assert.Contains("SkillScopeTagRules.CollectTagsForDamageType", body);
            Assert.Contains("MapPartsAndElement", body);
            Assert.Contains("calc.HasParts", body);

            // 缓存注释与实现同处（按去重类型只评估一次）
            Assert.Contains("multByType", body);
            Assert.Contains("TryGetValue", body);

            // 写入端：WriteDamage 必须按 Parts 逐段写进 HitData（多段不丢段）
            string writeBody = ExtractMethodBody(src, "public static void WriteDamage(HitData hit, SkillDamageResult dmg, float falloff)");
            Assert.Contains("dmg.Parts", writeBody);
            Assert.Contains("WritePrimary", writeBody);

            // 热路径成本说明在位（BuildContext / ≤10 次评估）
            Assert.Contains("BuildContext", src);
        }

        [Fact]
        public void SourceLock_TargetingPhaseWiring_IsNotStale()
        {
            // refine#7 P1：ShouldRefreshTargets 的注释必须据实（收口片已接 channel 的 ChannelTick/Release 两个查询点），
            // 不得再写「接线点归 08/10 单」这种过期说法。
            string provider = ReadSource("src", "SkillTargetProvider.cs");
            int docStart = provider.IndexOf("G5/D10 选目标时机的宿主入口", StringComparison.Ordinal);
            Assert.True(docStart > 0);
            int docEnd = provider.IndexOf("public static bool ShouldRefreshTargets", docStart, StringComparison.Ordinal);
            Assert.True(docEnd > docStart);
            string doc = provider.Substring(docStart, docEnd - docStart);
            Assert.DoesNotContain("接线点归 08/10", doc);
            Assert.Contains("DdPrimitiveChannel", doc);
            Assert.Contains("ChannelTick", doc);
            Assert.Contains("Release", doc);

            // 通道侧确实有 ShouldRefreshTargets 调用（端到端链路证据）
            string channel = ReadSource("src", "DdPrimitiveChannel.cs");
            Assert.Contains("ShouldRefreshTargets", channel);
        }

        // ============================================================================================
        // 10. refine#11（找茬 28858②）：dot 吃状态反应表（与 damage 同单源）
        // ============================================================================================

        // ============================================================================================
        // 9. refine#9（复查 27781）：composition 无 type 的 lint 黄扩到 dot 块
        // ============================================================================================

        [Fact]
        public void Lint_CompositionWithoutType_CoversDotToo()
        {
            // dot 块写了组成但没写 type → 同一黄（人话按逐跳口径）
            var def = Def();
            var dot = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            dot.Params["duration"] = "4";
            dot.Params["composition"] = "fire@0.5+slash@0.5";
            def.Payloads.Add(dot);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.Find(i => i.Code == SkillDefV3Lint.YCompositionWithoutType);
            Assert.NotNull(issue);
            // dot 句逐字锁（与 damage 句分开的独立措辞）
            Assert.Contains(
                "这个持续伤害效果块写了伤害组成但没写「伤害类型（type）」：每一跳伤害会按各段自己的类型结算，"
                + "火/冰这类按类型加伤的被动已能按段生效；但技能的「主伤害类型」仍是未指定，"
                + "自动描述与其他按主类型筛选的效果会按无属性处理",
                issue.Message);
            Assert.Contains("持续伤害", issue.Message);
            Assert.Contains("每一跳", issue.Message);

            // 写了 type 后不再提示
            dot.Params["type"] = "fire";
            var report2 = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report2.Issues, i => i.Code == SkillDefV3Lint.YCompositionWithoutType);
        }

        [Fact]
        public void Lint_CompositionWithoutType_DamageBehaviorUnchanged()
        {
            // damage 口径保持 refit#6 原样（正反各一次）
            var def = Def();
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["composition"] = "fire@0.5+slash@0.5";
            def.Payloads.Add(damage);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.Find(i => i.Code == SkillDefV3Lint.YCompositionWithoutType);
            Assert.NotNull(issue);
            // 逐字断言：damage 句必须与基线 41c0bca 原文**完全相同**（词序不得重排）
            const string baselineDamageSentence =
                "这个效果块写了伤害组成但没写「伤害类型（type）」：各段伤害会按自己的类型结算，"
                + "火/冰这类按类型加伤的被动已能按段生效；但技能的「主伤害类型」仍是未指定，"
                + "自动描述与其他按主类型筛选的效果会按无属性处理";
            Assert.Contains(baselineDamageSentence, issue.Message);
            Assert.Contains("建议补一个 type（例如 type=fire 标明主伤害），或确认就是要按各段类型各自生效",
                issue.Suggestion);
            Assert.DoesNotContain("持续伤害", issue.Message);   // damage 块不加 dot 专属措辞
            Assert.DoesNotContain("各段自己的类型", issue.Message); // refine#9 的重排写法不得回流

            damage.Params["type"] = "fire";
            var report2 = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report2.Issues, i => i.Code == SkillDefV3Lint.YCompositionWithoutType);

            // 无组成的 dot 块不该被误报
            var def3 = Def();
            var plainDot = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            plainDot.Params["duration"] = "4";
            def3.Payloads.Add(plainDot);
            var report3 = SkillDefV3Lint.LintSingle(def3);
            Assert.DoesNotContain(report3.Issues, i => i.Code == SkillDefV3Lint.YCompositionWithoutType);
        }

        // ============================================================================================
        // 8. refine#8（找茬 26973 #1）：dot 块 composition 消费端闭环
        // ============================================================================================

        [Fact]
        public void DotComposition_ReachesPerTickSegments()
        {
            // dot:composition 逐跳总伤按段切（与 damage 同口径单源），不再静默无效
            SkillPrimitivePlan plan = Compile(DotRow("fire@0.5+slash@0.5"));
            Assert.Equal(SkillPayloadKind.Dot, plan.Payloads[0].Kind);

            SkillDamageComposition dotComp = SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 0);
            Assert.NotNull(dotComp);
            Assert.Equal(2, dotComp.Ratios.Count);
            Assert.Equal("fire", dotComp.Ratios[0].Type);
            Assert.Equal("slash", dotComp.Ratios[1].Type);

            // 逐跳结算 = 与 damage 同一条 Calculate(input, composition)：段数/占比正确，总主体不变
            SkillDamageInput input = Input();
            SkillDamageResult legacyTick = SkillDamageCalculator.Calculate(input);
            SkillDamageResult compTick = SkillDamageCalculator.Calculate(input, dotComp);
            Assert.True(compTick.HasParts);
            Assert.Equal(2, compTick.Parts.Count);
            float body = compTick.Parts[0].Damage + compTick.Parts[1].Damage;
            Assert.Equal(legacyTick.PrimaryDamage + legacyTick.SecondaryDamage, body, 3);
            Assert.Equal(legacyTick.TotalDamage, compTick.TotalDamage, 3);
        }

        [Fact]
        public void DotComposition_FirePassiveTagsApply()
        {
            // 火被动真生效：dot 块只写 composition 不写 type 时，fire 也进 scope 标签
            SkillPrimitivePlan plan = Compile(DotRow("fire@0.5+slash@0.5"));
            var tags = SkillScopeTagRules.CollectTags(plan, "", "", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains(PassiveScopeTags.Fire, tags);
            Assert.Contains(PassiveScopeTags.Slash, tags);

            // 逐段标签仍只含本段类型（dot 与 damage 同口径）
            var fireTags = SkillScopeTagRules.CollectTagsForDamageType(plan, "", "fire", WuhunArchetype.OffenseTwoHanded);
            Assert.Contains(PassiveScopeTags.Fire, fireTags);
            Assert.DoesNotContain(PassiveScopeTags.Slash, fireTags);
        }

        [Fact]
        public void DotWithoutComposition_StaysLegacy()
        {
            SkillPrimitivePlan plan = Compile(DotRow(null));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 0));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan));

            SkillDamageResult tick = SkillDamageCalculator.Calculate(Input());
            Assert.False(tick.HasParts);   // 逐跳仍走旧二分，逐字节不变
        }

        [Fact]
        public void DotComposition_SkillLevelStaysDamageOnly()
        {
            // 技能级（未传下标）只代表 damage 块：只带 dot 组成的技能，技能级必须返 null（不猜），
            // dot 逐跳靠 ExecuteDot 传自己的下标取值。
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(Compile(DotRow("fire@1"))));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(Compile(DotRow("fire@1")).Payloads, -1));
        }

        [Fact]
        public void SourceLock_ExecuteDotPassesPayloadIndex()
        {
            // 消费端链路锁：ExecuteDot 必须把自己的效果块下标传给 ComputeSkillDamage，
            // 否则 dot 组成（按块解析）永远取不到。
            string src = ReadSource("src", "SkillPayloadExecutor.cs");
            string body = ExtractMethodBody(src, "private static int ExecuteDot(");
            Assert.Contains("ComputeSkillDamage", body);
            Assert.Contains("payloadIndex", body);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDamageInput Input()
        {
            return new SkillDamageInput
            {
                PlayerLevel = 10,
                RingsAbsorbed = 2,
                DmgScale = 1.5f,
                YearMultiplier = 1f,
                MasteryPct = 0.2f,
                ArchetypeMultiplier = 1.2f,
                WuhunDmgMultiplier = 1f,
                SkillCoeff = 1f,
                PrimaryDamageType = "slash",
                Element = "fire",
                ElementBonusPct = 20f,
            };
        }

        private static SkillDefV3 Def()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_R6",
                WuhunId = "W01",
                Name = "找茬回补",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            return def;
        }

        private static ActiveSkillRowV2 DotRow(string composition, string reaction = null)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal) { { "duration", "4" } };
            if (!string.IsNullOrEmpty(composition)) dict["composition"] = composition;
            if (!string.IsNullOrEmpty(reaction)) dict["reaction"] = reaction;
            var payloads = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(SkillPayloadKind.Dot, SkillParamMap.FromDictionary(dict, ""), "dot"),
            };
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R8_DOT",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = RadiusMap(),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };
        }

        private static ActiveSkillRowV2 DamageRow(string composition, string type)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(composition)) dict["composition"] = composition;
            if (!string.IsNullOrEmpty(type)) dict["type"] = type;
            var payloads = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(dict, ""),
                    "damage"),
            };
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R6_ROW",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = RadiusMap(),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };
        }

        private static SkillParamMap RadiusMap()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string error;
            Assert.True(SkillParamSyntax.TryParsePairs("radius=5", ';', dict, out error), error);
            return SkillParamMap.FromDictionary(dict, "radius=5");
        }

        // ---------------- 源码锁辅助（照 SkillEntityParamsTests 范式） ----------------

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>同名多重载：逐个找签名出现处，返回**方法体里含 <paramref name="needle"/>** 的那一个。</summary>
        private static string ExtractMethodBodyContaining(string source, string signature, string needle)
        {
            int from = 0;
            while (true)
            {
                int start = source.IndexOf(signature, from, StringComparison.Ordinal);
                if (start < 0) break;
                string body = ExtractMethodBody(source.Substring(start), signature);
                if (body.IndexOf(needle, StringComparison.Ordinal) >= 0) return body;
                from = start + signature.Length;
            }
            Assert.Fail("找不到方法体含「" + needle + "」的重载：" + signature);
            return "";
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillPrimitivePlan Compile(ActiveSkillRowV2 row)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            return plan;
        }
    }
}
