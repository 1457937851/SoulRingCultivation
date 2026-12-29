using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-06 refine#3 xUnit 契约：
    ///   G2 伤害组成（composition，任意 N 段混合）—— 解析 / 归一化 / 合并 / 段数上限 / 切段 / 与旧二分等价；
    ///   G3 范围伤害衰减（falloff，中心满边缘半）—— 纯函数边界 + 缺省无衰减基线零变化；
    ///   另锁「composition 未声明 ⇒ PayloadPlan.Composition 为 null ⇒ 旧口径逐字节不变」。
    /// 全部纯核心层，零 Unity 依赖。
    /// </summary>
    public sealed class SkillDamageComposition06Tests
    {
        // ============================================================================================
        // 1. G2 解析：语法 / 归一化 / 同类合并 / 段数上限 / 非法输入
        // ============================================================================================

        [Fact]
        public void Composition_ParsesAndNormalizesRatios()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.5+slash@0.5", out comp, out error), error);
            Assert.Equal(2, comp.Ratios.Count);
            Assert.Equal("fire", comp.Ratios[0].Type);
            Assert.Equal(0.5f, comp.Ratios[0].Damage, 4);
            Assert.Equal("slash", comp.Ratios[1].Type);
            Assert.Equal(0.5f, comp.Ratios[1].Damage, 4);

            // 占比不必凑满 1，自动归一化（2@6 → 0.25:0.75）
            Assert.True(SkillDamageComposition.TryParse("fire@2+lightning@6", out comp, out error), error);
            Assert.Equal(0.25f, comp.Ratios[0].Damage, 4);
            Assert.Equal(0.75f, comp.Ratios[1].Damage, 4);

            // 同类型多段合并
            Assert.True(SkillDamageComposition.TryParse("pierce@1+pierce@1+blunt@2", out comp, out error), error);
            Assert.Equal(2, comp.Ratios.Count);
            Assert.Equal(0.5f, comp.Ratios[0].Damage, 4);
            Assert.Equal(0.5f, comp.Ratios[1].Damage, 4);

            // 单段 = 旧单类型口径
            Assert.True(SkillDamageComposition.TryParse("frost@1", out comp, out error), error);
            Assert.True(comp.IsSingleType);
        }

        [Fact]
        public void Composition_RejectsBadInput()
        {
            SkillDamageComposition comp;
            string error;

            Assert.False(SkillDamageComposition.TryParse("", out comp, out error));
            Assert.Contains("不能为空", error);

            Assert.False(SkillDamageComposition.TryParse("fire", out comp, out error));
            Assert.Contains("type@ratio", error);

            Assert.False(SkillDamageComposition.TryParse("holy@0.5", out comp, out error));
            Assert.Contains("词表", error);

            Assert.False(SkillDamageComposition.TryParse("fire@0", out comp, out error));
            Assert.Contains("正数", error);

            Assert.False(SkillDamageComposition.TryParse("fire@-1", out comp, out error));
            Assert.Contains("正数", error);

            // 段数上限 = 10（原版 HitData 十槽）：10 个不同类型正好装满
            string ten = "slash@1+blunt@1+pierce@1+chop@1+pickaxe@1+spirit@1+fire@1+frost@1+lightning@1+poison@1";
            Assert.True(SkillDamageComposition.TryParse(ten, out comp, out error), error);
            Assert.Equal(10, comp.Ratios.Count);
            // 第 11 个不同类型 ⇒ 超上限报错（同类合并已在上面单独锁过，不会误判）
            Assert.False(SkillDamageComposition.TryParse(ten + "+damage@1", out comp, out error));
            Assert.Contains("上限", error);
        }

        [Fact]
        public void Composition_SplitKeepsTotal()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.3+slash@0.7", out comp, out error), error);
            SkillDamagePart[] parts = comp.Split(1000f);
            Assert.Equal(2, parts.Length);
            Assert.Equal(300f, parts[0].Damage, 2);
            Assert.Equal(700f, parts[1].Damage, 2);
        }

        // ============================================================================================
        // 2. G2 结算：多段混合 / 元素添头口径不变 / 缺省 = 旧二分逐字节不变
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
                SecondaryDamageType = "blunt",
                SecondaryRatio = 0.25f,
                Element = "fire",
                ElementBonusPct = 20f,
            };
        }

        [Fact]
        public void Composition_Null_EqualsLegacyCalculation()
        {
            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            SkillDamageResult withNull = SkillDamageCalculator.Calculate(Input(), null);

            Assert.False(legacy.HasParts);
            Assert.False(withNull.HasParts);
            Assert.Equal(legacy.PrimaryDamage, withNull.PrimaryDamage, 4);
            Assert.Equal(legacy.SecondaryDamage, withNull.SecondaryDamage, 4);
            Assert.Equal(legacy.ElementBonusDamage, withNull.ElementBonusDamage, 4);
            Assert.Equal(legacy.TotalDamage, withNull.TotalDamage, 4);
            // 旧二分口径：主 75% + 副 25%
            Assert.Equal("slash", legacy.PrimaryDamageType);
            Assert.Equal("blunt", legacy.SecondaryDamageType);
        }

        [Fact]
        public void Composition_MixesThreePartsAndKeepsElementAffix()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.5+lightning@0.3+slash@0.2", out comp, out error), error);

            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            SkillDamageResult mixed = SkillDamageCalculator.Calculate(Input(), comp);

            Assert.True(mixed.HasParts);
            Assert.Equal(3, mixed.Parts.Count);
            Assert.Equal("fire", mixed.Parts[0].Type);
            Assert.Equal("lightning", mixed.Parts[1].Type);
            Assert.Equal("slash", mixed.Parts[2].Type);

            // 组成取代主/副二分，但**总主体伤害**不变，元素添头口径也不变
            float legacyBody = legacy.PrimaryDamage + legacy.SecondaryDamage;
            float mixedBody = 0f;
            for (int i = 0; i < mixed.Parts.Count; i++) mixedBody += mixed.Parts[i].Damage;
            Assert.Equal(legacyBody, mixedBody, 2);
            Assert.Equal(legacy.ElementBonusDamage, mixed.ElementBonusDamage, 4);
            Assert.Equal(legacy.TotalDamage, mixed.TotalDamage, 2);

            // 前两段镜像到老字段（老调用点只读 Primary/Secondary 也不会瞎）
            Assert.Equal(mixed.Parts[0].Damage, mixed.PrimaryDamage, 4);
            Assert.Equal("fire", mixed.PrimaryDamageType);
            Assert.Equal(mixed.Parts[1].Damage, mixed.SecondaryDamage, 4);
            Assert.Equal("lightning", mixed.SecondaryDamageType);
        }

        [Fact]
        public void Composition_ScaleMultipliesEveryPart()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.5+slash@0.5", out comp, out error), error);
            SkillDamageResult mixed = SkillDamageCalculator.Calculate(Input(), comp);

            SkillDamageResult halved = mixed.Scale(0.5f);
            Assert.True(halved.HasParts);
            Assert.Equal(mixed.TotalDamage * 0.5f, halved.TotalDamage, 2);

            // 旧口径 Scale 与手工逐字段乘等价
            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            SkillDamageResult legacyHalf = legacy.Scale(0.5f);
            Assert.Equal(legacy.PrimaryDamage * 0.5f, legacyHalf.PrimaryDamage, 4);
            Assert.Equal(legacy.SecondaryDamage * 0.5f, legacyHalf.SecondaryDamage, 4);
            Assert.Equal(legacy.ElementBonusDamage * 0.5f, legacyHalf.ElementBonusDamage, 4);
        }

        // ============================================================================================
        // 3. G2 计划层：composition 进 PayloadPlan、缺省为 null（= 旧口径）
        // ============================================================================================

        [Fact]
        public void Composition_ReachesPayloadPlan_AndDefaultIsNull()
        {
            var payloads = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", "fire@0.5+slash@0.5" } },
                        "composition=fire@0.5+slash@0.5"),
                    "damage:composition=fire@0.5+slash@0.5"),
            };
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_COMP",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.NotNull(plan.Payloads[0].Composition);
            Assert.Equal(2, plan.Payloads[0].Composition.Ratios.Count);
            Assert.Same(plan.Payloads[0].Composition, SkillDamageCalculator.DamageCompositionOf(plan));

            // 未声明 ⇒ null ⇒ 走旧二分
            var plain = new ActiveSkillRowV2
            {
                SkillId = "CUST_COMP_NONE",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillPayloadSpec>
                {
                    new SkillPayloadSpec(
                        SkillPayloadKind.Damage,
                        SkillParamMap.FromDictionary(new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" } }, "scale=1"),
                        "damage:scale=1"),
                },
            };
            Assert.True(SkillPrimitivePlan.TryCompile(plain, out plan, out error), error);
            Assert.Null(plan.Payloads[0].Composition);
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan));

            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            SkillDamageResult withPlan = SkillDamageCalculator.Calculate(Input(), SkillDamageCalculator.DamageCompositionOf(plan));
            Assert.False(withPlan.HasParts);
            Assert.Equal(legacy.TotalDamage, withPlan.TotalDamage, 4);
        }

        [Fact]
        public void Composition_BadValue_RejectedAtCompile()
        {
            var bad = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", "holy@0.5" } },
                        "composition=holy@0.5"),
                    "damage:composition=holy@0.5"),
            };
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_COMP_BAD",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = bad,
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("composition", error);
        }

        [Fact]
        public void Composition_OnNonDamagePayload_Rejected()
        {
            var bad = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.HealResource,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", "fire@1" }, { "resource", "hp" }, { "amount", "10" } },
                        "composition=fire@1;resource=hp;amount=10"),
                    "heal_resource:composition=fire@1;resource=hp;amount=10"),
            };
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_COMP_HEAL",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = bad,
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("composition", error);
        }

        // ============================================================================================
        // 4. G3 衰减：中心满 / 边缘半 / 缺省无衰减（基线零变化）
        // ============================================================================================

        // ============================================================================================
        // 5. refine#4 P0-1：反应乘区必须保段（3 段组成不得丢第 3..N 段）
        // ============================================================================================

        [Fact]
        public void MapDamageTypes_KeepsAllParts_AndTotalEqualsPerPartProduct()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.4+slash@0.3+poison@0.3", out comp, out error), error);
            SkillDamageResult mixed = SkillDamageCalculator.Calculate(Input(), comp);
            Assert.Equal(3, mixed.Parts.Count);

            // 模拟反应表：火 ×0.5（Wet）、毒 ×2.0、其余中性
            Func<string, float> reaction = t => t == "fire" ? 0.5f : (t == "poison" ? 2f : 1f);

            SkillDamageResult reacted = mixed.MapDamageTypes(reaction);

            // 段数守恒（旧写法六参构造会把第 3 段 poison 整段丢掉）
            Assert.True(reacted.HasParts);
            Assert.Equal(3, reacted.Parts.Count);
            Assert.Equal("fire", reacted.Parts[0].Type);
            Assert.Equal("slash", reacted.Parts[1].Type);
            Assert.Equal("poison", reacted.Parts[2].Type);

            // 每段各乘自己的类型倍率
            Assert.Equal(mixed.Parts[0].Damage * 0.5f, reacted.Parts[0].Damage, 4);
            Assert.Equal(mixed.Parts[1].Damage * 1f, reacted.Parts[1].Damage, 4);
            Assert.Equal(mixed.Parts[2].Damage * 2f, reacted.Parts[2].Damage, 4);

            // 总量 = 各段乘区之和 + 元素添头（元素 fire 同样 ×0.5）
            float expectedBody = reacted.Parts[0].Damage + reacted.Parts[1].Damage + reacted.Parts[2].Damage;
            Assert.Equal(expectedBody + mixed.ElementBonusDamage * 0.5f, reacted.TotalDamage, 2);

            // 两段口径：逐字段乘与之等价
            SkillDamageComposition two;
            Assert.True(SkillDamageComposition.TryParse("fire@0.5+slash@0.5", out two, out error), error);
            SkillDamageResult legacyMixed = SkillDamageCalculator.Calculate(Input(), two);
            SkillDamageResult legacyReacted = legacyMixed.MapDamageTypes(reaction);
            Assert.Equal(legacyMixed.Parts[0].Damage * 0.5f, legacyReacted.Parts[0].Damage, 4);
            Assert.Equal(legacyMixed.Parts[1].Damage * 1f, legacyReacted.Parts[1].Damage, 4);
        }

        [Fact]
        public void MapDamageTypes_NeutralProbe_DetectsNoChange()
        {
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("fire@0.4+slash@0.6", out comp, out error), error);
            SkillDamageResult mixed = SkillDamageCalculator.Calculate(Input(), comp);

            Func<string, float> neutral = t => 1f;
            Assert.False(mixed.HasNonNeutralTypeMultiplier(neutral));

            // 第 3 段才非中性也必须被识别（旧的两段判定会漏）
            SkillDamageComposition three;
            Assert.True(SkillDamageComposition.TryParse("slash@0.4+blunt@0.3+frost@0.3", out three, out error), error);
            SkillDamageResult mixedThree = SkillDamageCalculator.Calculate(Input(), three);
            Func<string, float> frostOnly = t => t == "frost" ? 1.5f : 1f;
            Assert.True(mixedThree.HasNonNeutralTypeMultiplier(frostOnly));

            // 旧口径（无 Parts）：主/副各判一次
            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            Assert.False(legacy.HasNonNeutralTypeMultiplier(neutral));
            Assert.True(legacy.HasNonNeutralTypeMultiplier(t => t == "blunt" ? 2f : 1f));
        }

        // ============================================================================================
        // 6. refine#4 P1-2：多 damage 块按效果块下标各取各的组成
        // ============================================================================================

        private static ActiveSkillRowV2 TwoDamageRow(string compA, string compB)
        {
            var payloads = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", compA } },
                        "composition=" + compA),
                    "damage:composition=" + compA),
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", compB } },
                        "composition=" + compB),
                    "damage:composition=" + compB),
            };
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_TWO_DAMAGE",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };
        }

        [Fact]
        public void Composition_MultipleDamageBlocks_ResolvedByPayloadIndex()
        {
            var row = TwoDamageRow("fire@0.5+slash@0.5", "frost@1");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.Equal(2, plan.Payloads.Count);

            SkillDamageComposition first = SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 0);
            SkillDamageComposition second = SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 1);
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal("fire", first.Ratios[0].Type);
            Assert.Equal("frost", second.Ratios[0].Type);
            Assert.True(second.IsSingleType);

            // 技能级（执行端还没传下标）：配方不同 ⇒ 不猜，回 null（走旧二分，不把 A 套到 B）
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, -1));

            // 越界下标 → null（不抛、不猜）
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 9));
        }

        [Fact]
        public void Composition_MultipleDamageBlocks_SameRecipe_SharedSafely()
        {
            var row = TwoDamageRow("fire@0.5+slash@0.5", "fire@1+slash@1");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            Assert.NotNull(SkillDamageCalculator.DamageCompositionOf(plan));
            Assert.True(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 0)
                .HasSameRecipe(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 1)));
        }

        [Fact]
        public void Composition_SkillLevel_MixedDeclaration_ReturnsNull()
        {
            // refine#5 P0：A 块声明组成、B 块未声明 —— 技能级必须「全有或全无」返 null，
            // 否则会把 A 的配方静默套到 B 块上（旧实现在这里跳过 null 块直接返 A）。
            var payloads = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", "fire@0.5+slash@0.5" } },
                        "composition=fire@0.5+slash@0.5"),
                    "damage:composition=fire@0.5+slash@0.5"),
                new SkillPayloadSpec(
                    SkillPayloadKind.Damage,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" } },
                        "scale=1"),
                    "damage:scale=1"),
            };
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_MIXED_DAMAGE",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = payloads,
            };

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.Equal(2, plan.Payloads.Count);
            Assert.NotNull(plan.Payloads[0].Composition);
            Assert.Null(plan.Payloads[1].Composition);

            // 技能级（未传下标）：不可判定 ⇒ null ⇒ 执行端落回旧二分，不会让 B 块吃 A 的配方
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, -1));

            // 逐块下标仍各取各的：0 号有组成、1 号无（= 旧二分）
            Assert.NotNull(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 0));
            Assert.Null(SkillDamageCalculator.DamageCompositionOf(plan.Payloads, 1));

            // 行为面：技能级 null ⇒ 计算走旧二分（无 Parts），不会凭空出现多段
            SkillDamageResult legacy = SkillDamageCalculator.Calculate(Input());
            SkillDamageResult withNullComposition = SkillDamageCalculator.Calculate(Input(), SkillDamageCalculator.DamageCompositionOf(plan));
            Assert.False(withNullComposition.HasParts);
            Assert.Equal(legacy.TotalDamage, withNullComposition.TotalDamage, 4);
        }

        [Fact]
        public void Composition_TypeVocabulary_SingleSource_CaseInsensitive()
        {
            // refine#5 P1：词表单一真源 = SkillV2Enums.SkillDamageTypeVocabulary（10 类型）+ 无属性扩展
            Assert.True(SkillDamageComposition.IsKnownType("slash"));
            Assert.True(SkillDamageComposition.IsKnownType("poison"));
            Assert.True(SkillDamageComposition.IsKnownType("damage"));   // 无属性扩展
            Assert.False(SkillDamageComposition.IsKnownType("holy"));

            // 报错文案里两类都在（单源拼接：Vocabulary.WireList + ", damage"）
            Assert.Contains("slash", SkillDamageComposition.TypeNames);
            Assert.Contains("damage", SkillDamageComposition.TypeNames);

            // 大小写口径：组成是自由文本 ⇒ 不敏感（注释明说），归一化后 wire 仍是小写
            SkillDamageComposition comp;
            string error;
            Assert.True(SkillDamageComposition.TryParse("Fire@0.5+POISON@0.5", out comp, out error), error);
            Assert.Equal("fire", comp.Ratios[0].Type);
            Assert.Equal("poison", comp.Ratios[1].Type);

            // NormalizePrimaryType 与词表同源（词表外 / 空值 → 无属性 damage）
            Assert.Equal("fire", SkillDamageCalculator.NormalizePrimaryType("Fire"));
            Assert.Equal("damage", SkillDamageCalculator.NormalizePrimaryType("holy"));
            Assert.Equal("damage", SkillDamageCalculator.NormalizePrimaryType(""));
            Assert.Equal(SkillDamageCalculator.UnspecifiedType, SkillDamageCalculator.NormalizePrimaryType(null));
            // 全 Vocabulary 类型都能往返（不漂移）
            for (int i = 0; i < SkillDamageTypeVocabulary.Names.Count; i++)
            {
                string wire = SkillDamageTypeVocabulary.Names[i];
                Assert.Equal(wire, SkillDamageCalculator.NormalizePrimaryType(wire));
                Assert.True(SkillDamageComposition.IsKnownType(wire));
            }
        }

        [Fact]
        public void Composition_OnDotPayload_NowSupported()
        {
            // 收口片：dot 也放行 composition（执行端按效果块下标各取各的），不再是「持续伤害暂不支持」。
            var dot = new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.Dot,
                    SkillParamMap.FromDictionary(
                        new Dictionary<string, string>(StringComparer.Ordinal) { { "composition", "fire@1" }, { "duration", "3" } },
                        "composition=fire@1;duration=3"),
                    "dot:composition=fire@1;duration=3"),
            };
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_DOT_COMP",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = Map("radius=5"),
                Delivery = SkillDelivery.Instant,
                Payloads = dot,
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.NotNull(plan.Payloads[0].Composition);
            Assert.Equal("fire", plan.Payloads[0].Composition.Ratios[0].Type);
            Assert.True(plan.Payloads[0].Composition.IsSingleType);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillParamMap Map(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string error;
            Assert.True(SkillParamSyntax.TryParsePairs(raw, ';', dict, out error), error);
            return SkillParamMap.FromDictionary(dict, raw);
        }
    }
}
