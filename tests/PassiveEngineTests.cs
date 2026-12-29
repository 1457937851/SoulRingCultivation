using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 07：结构化被动引擎（年份定档、双衰减、封顶、scope_tag 修饰、7 触发器、真身联动、假标签收实）
    public sealed class PassiveEngineTests
    {
        // ============================ 年份定档：十年 ×1.00 ~ 十万年 ×1.60 ============================

        // 独立真源：spec §「每 10 倍 +15%，封顶 +60%」→ 1.00 / 1.15 / 1.30 / 1.45 / 1.60
        [Theory]
        [InlineData(10f, 1.00f)]
        [InlineData(100f, 1.15f)]
        [InlineData(1000f, 1.30f)]
        [InlineData(10000f, 1.45f)]
        [InlineData(100000f, 1.60f)]
        [InlineData(1000000f, 1.60f)]
        [InlineData(1f, 1.00f)]
        public void YearMultiplier_TiersFromTenYearToHundredThousandYear_ArePinned(float ringYear, float expected)
        {
            Assert.Equal(expected, PassiveEngine.YearMultiplier(ringYear), 3);
        }

        // 被动数值必须严格按「吸收当刻的魂环年份」定档：十年 10 / 万年 14.5 / 十万年 16
        [Theory]
        [InlineData(10f, 10f)]
        [InlineData(100f, 11.5f)]
        [InlineData(1000f, 13f)]
        [InlineData(10000f, 14.5f)]
        [InlineData(100000f, 16f)]
        public void Compute_ScalesBaseValueByRingYearOnly(float ringYear, float expectedDamagePct)
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", ringYear: ringYear)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(expectedDamagePct, result.DamagePct, 3);
        }

        // 回归护栏：被动绝不随人物等级再生长（同一批条目在 Lv.1 与 Lv.99 必须逐字段相同）
        [Fact]
        public void Compute_IgnoresPlayerLevel_Entirely()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10;hp_max_pct=5"),
                Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "crit_chance_pct=4", slot: 2)
            };

            var low = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", PlayerLevel = 1 });
            var high = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", PlayerLevel = 99 });

            Assert.Equal(low.DamagePct, high.DamagePct, 4);
            Assert.Equal(low.HpMaxPct, high.HpMaxPct, 4);
            Assert.Equal(low.CritChancePct, high.CritChancePct, 4);
            Assert.Equal(10f, high.DamagePct, 3);
        }

        // ============================ 双衰减：多属性类型出现次序 + 多词缀 ============================

        // 同一槽位第 1 次按 1.0、第 2 次 ×0.7、第 3 次 ×0.49（7 + 4.9 + 3.43 = 15.33）
        [Fact]
        public void Compute_MultiTypeDiminish_FollowsOccurrenceOrderWithinSameSlot()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=10", slot: 1),
                Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=10", slot: 2),
                Row("W01_P03", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=10", slot: 3)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(10f + 7f + 4.9f, result.HpMaxPct, 3);
        }

        // 不同槽位互不衰减：一条被动同时写 3 个不同类型，当次全部按 1.0
        [Fact]
        public void Compute_MultiTypeDiminish_DoesNotPenalizeDifferentSlots()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 3 键 ⇒ 键数系数 0.5：hp_max_pct 帽 6 / armor_flat 帽 3 / carry_weight 帽 30
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=6;armor_flat=3;carry_weight=10")
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(6f, result.HpMaxPct, 3);
            Assert.Equal(3f, result.ArmorFlat, 3);
            Assert.Equal(10f, result.CarryWeight, 3);
        }

        // 多词缀衰减：affixDiminish^(AffixCount-1) → 1 条 10 / 2 条 ×0.7 / 3 条 ×0.49
        [Theory]
        [InlineData(1, 10f)]
        [InlineData(2, 7f)]
        [InlineData(3, 4.9f)]
        public void Compute_MultiAffixDiminish_UsesAffixCount(int affixCount, float expected)
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", affixCount: affixCount)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(expected, result.DamagePct, 3);
        }

        // 双衰减与年份倍率相乘：10 × 1.30（千年）× 0.7（第二次出现）× 0.7（三词缀）
        [Fact]
        public void Compute_YearMultiplierAndBothDiminish_Multiply()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", ringYear: 1000f, slot: 1),
                Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", ringYear: 1000f, affixCount: 3, slot: 2)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(13f + 13f * 0.7f * 0.49f, result.DamagePct, 3);
        }

        // valueScale 是全局倍率，默认 1.0（不影响基线）
        [Fact]
        public void Compute_ValueScale_MultipliesEverything()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10")
            };

            var scaled = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", ValueScale = 1.5f });

            Assert.Equal(15f, scaled.DamagePct, 3);
        }

        // ============================ 封顶：CDR 50% / 抗性 60%~70% ============================

        [Theory]
        [InlineData(30f, 30f)]
        [InlineData(50f, 50f)]
        [InlineData(80f, 50f)]
        public void Compute_CooldownPct_IsHardCappedAtFifty(float raw, float expected)
        {
            var entries = new List<PassiveSkillEntry>
            {
                RowRaw("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "cooldown_pct=" + raw.ToString("0.##"))
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(expected, result.CooldownPct, 3);
            Assert.Equal(50f, result.AppliedCooldownCapPct, 3);
        }

        // 冷却缩减跨条目累加后再封顶：30 + 40 = 70 → 50
        [Fact]
        public void Compute_CooldownPct_CapsAfterSummingAllSources()
        {
            var entries = new List<PassiveSkillEntry>
            {
                RowRaw("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "cooldown_pct=30", slot: 1),
                RowRaw("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "cooldown_pct=40", slot: 2)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(50f, result.CooldownPct, 3);
        }

        [Theory]
        [InlineData("W01", 60f)]
        [InlineData("W07", 60f)]
        [InlineData("W22", 60f)]
        [InlineData("B01", 60f)]
        [InlineData("S01", 60f)]
        [InlineData("W11", 70f)]
        [InlineData("W12", 70f)]
        [InlineData("W13", 70f)]
        [InlineData("W18", 70f)]
        public void Compute_ResistCap_FollowsArchetype(string soulId, float expectedCap)
        {
            var entries = new List<PassiveSkillEntry>
            {
                RowRaw(soulId + "_P01", PassiveMode.Permanent, PassiveTrigger.None, "res_all_pct=95")
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = soulId });

            Assert.Equal(expectedCap, result.AppliedResistCapPct, 3);
            Assert.Equal(expectedCap, result.ResAllPct, 3);
        }

        // 7 个抗性槽位逐个封顶，互不串味
        [Fact]
        public void Compute_EveryResistSlot_IsCappedIndependently()
        {
            var entries = new List<PassiveSkillEntry>
            {
                RowRaw("W11_P01", PassiveMode.Permanent, PassiveTrigger.None,
                    "res_all_pct=200;phys_res_pct=200;elem_res_pct=200;"
                    + "fire_res_pct=200;frost_res_pct=200;lightning_res_pct=200;poison_res_pct=200")
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W11" });

            Assert.Equal(70f, result.ResAllPct, 3);
            Assert.Equal(70f, result.PhysResPct, 3);
            Assert.Equal(70f, result.ElemResPct, 3);
            Assert.Equal(70f, result.FireResPct, 3);
            Assert.Equal(70f, result.FrostResPct, 3);
            Assert.Equal(70f, result.LightningResPct, 3);
            Assert.Equal(70f, result.PoisonResPct, 3);
        }

        // 显式传入的 ResistCapPct 优先于武魂流派推导
        [Fact]
        public void Compute_ExplicitResistCap_OverridesArchetypeDefault()
        {
            var entries = new List<PassiveSkillEntry>
            {
                RowRaw("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "fire_res_pct=90")
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", ResistCapPct = 45f });

            Assert.Equal(45f, result.FireResPct, 3);
        }

        // 魂力回复必须走独立槽位：真实加速回蓝，绝不再折算成魂力上限
        [Fact]
        public void Compute_SpiritRegen_IsIndependentFromSpiritMax()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "spirit_regen=2.5", slot: 1),
                Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None, "spirit_max=30", slot: 2)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(2.5f, result.SpiritRegen, 3);
            Assert.Equal(30f, result.SpiritMax, 3);
        }

        // ============================ 36 个 wire 键 / 35 个槽位零静默丢失 ============================

        // 白名单里的每一个 effects 键都必须被引擎认领（含工单 07 新增的 10 个维度）
        [Fact]
        public void Compute_HandlesEveryWhitelistedEffectKey()
        {
            var coveredSlots = new HashSet<PassiveSlot>();
            foreach (string key in SkillParamRules.EffectKeys)
            {
                SkillParamMap effects;
                string error;
                Assert.True(SkillParamRules.TryParseEffects(key + "=1", out effects, out error), key + "：" + error);

                PassiveSlot slot;
                Assert.True(PassiveSlotKeys.TryResolve(key, out slot), "引擎未认领白名单键：" + key);
                coveredSlots.Add(slot);

                var entries = new List<PassiveSkillEntry>
                {
                    new PassiveSkillEntry(new PassiveSkillRowV2
                    {
                        SkillId = "W01_P01",
                        WuhunId = "W01",
                        Slot = 1,
                        Mode = PassiveMode.Permanent,
                        Effects = effects
                    }, 10f, 1)
                };

                var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

                float value;
                Assert.True(result.TryGet(key, out value), "结果缺少键：" + key);
                Assert.True(value != 0f, "槽位未真实生效：" + key);
            }

            Assert.Equal(PassiveSlotKeys.SlotCount, coveredSlots.Count);
            // 35 槽 = 34 个自用槽 + 1 个对敌槽（hit_slow_pct，生效面在 on_hit，本用例只锁「落槽不丢」）
            Assert.Equal(35, PassiveSlotKeys.SlotCount);
            Assert.Equal(36, SkillParamRules.EffectKeys.Count);
        }

        // 工单 07 明确新增的 10 个维度键必须进白名单且能被解析（绝不移除既有键）
        [Theory]
        [InlineData("attack_pct")]
        [InlineData("hp_max_flat")]
        [InlineData("block_reduce_pct")]
        [InlineData("knockback_pct")]
        [InlineData("stamina_cost_pct")]
        [InlineData("fall_dmg_reduce_pct")]
        [InlineData("fire_res_pct")]
        [InlineData("frost_res_pct")]
        [InlineData("lightning_res_pct")]
        [InlineData("poison_res_pct")]
        public void EffectKeys_WhitelistContainsNewDimensions(string key)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(key + "=5", out map, out error), error);
            Assert.True(map.Has(key));
        }

        // 既有 25 个键一个都不能丢
        [Theory]
        [InlineData("damage_pct")]
        [InlineData("crit_chance_pct")]
        [InlineData("crit_damage_pct")]
        [InlineData("attack_speed_pct")]
        [InlineData("move_speed_pct")]
        [InlineData("armor_pct")]
        [InlineData("armor_flat")]
        [InlineData("phys_res_pct")]
        [InlineData("elem_res_pct")]
        [InlineData("res_all_pct")]
        [InlineData("block_value")]
        [InlineData("lifesteal_pct")]
        [InlineData("spirit_max")]
        [InlineData("spirit_regen")]
        [InlineData("hp_regen")]
        [InlineData("hp_max_pct")]
        [InlineData("cooldown_pct")]
        [InlineData("next_attack_pct")]
        [InlineData("shield_hp")]
        [InlineData("stamina_max")]
        [InlineData("stamina_regen")]
        [InlineData("carry_weight")]
        [InlineData("swim_speed_pct")]
        [InlineData("stagger_pct")]
        [InlineData("affinity")]
        public void EffectKeys_ExistingKeysAreNeverRemoved(string key)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(key + "=1", out map, out error), error);
            Assert.True(map.Has(key));
        }

        // ============================ scope_tag 流派修饰器 ============================

        // 命中标签 → 伤害放大（20 × 1.30 千年 = 26 → ×1.26）
        [Fact]
        public void EvaluateScopeModifier_MatchingTagScalesDamage()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=20", scopeTag: "fire", ringYear: 1000f)
            };

            var modifier = PassiveEngine.EvaluateScopeModifier(entries, new PassiveContext { SoulId = "W01" }, null, new[] { "fire", "aoe" });

            Assert.Equal(1.26f, modifier.DamageMult, 3);
            Assert.Equal(1f, modifier.RadiusMult, 3);
            Assert.Equal(1f, modifier.ControlDurationMult, 3);
            Assert.Equal(1f, modifier.StaggerMult, 3);
        }

        // 不匹配的技能绝不误放大
        [Fact]
        public void EvaluateScopeModifier_NonMatchingTagIsNeutral()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=20", scopeTag: "fire")
            };

            var modifier = PassiveEngine.EvaluateScopeModifier(entries, new PassiveContext { SoulId = "W01" }, "frost", new[] { "frost", "slash" });

            Assert.True(modifier.IsNeutral);
            Assert.Equal(1f, modifier.DamageMult, 3);
        }

        // `all` 标签匹配任何技能；`skillSchool` 也是匹配面
        [Fact]
        public void EvaluateScopeModifier_AllTagAndSchoolBothMatch()
        {
            var all = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", scopeTag: "all")
            };
            var bySchool = new List<PassiveSkillEntry>
            {
                Row("B01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", scopeTag: "slash")
            };

            Assert.Equal(1.10f, PassiveEngine.EvaluateScopeModifier(all, new PassiveContext { SoulId = "W01" }, "frost", new[] { "frost" }).DamageMult, 3);
            Assert.Equal(1.10f, PassiveEngine.EvaluateScopeModifier(bySchool, new PassiveContext { SoulId = "B01" }, "slash", new string[0]).DamageMult, 3);
        }

        // `aoe` 标签走范围通道，不污染伤害
        [Fact]
        public void EvaluateScopeModifier_AoeTagScalesRadiusOnly()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=20", scopeTag: "aoe")
            };

            var modifier = PassiveEngine.EvaluateScopeModifier(entries, new PassiveContext { SoulId = "W01" }, null, new[] { "aoe" });

            Assert.Equal(1f, modifier.DamageMult, 3);
            Assert.Equal(1.20f, modifier.RadiusMult, 3);
        }

        // `control` 标签走控制时长通道；带 scope_tag 的削韧（stagger_pct）进独立削韧乘区，绝不再污染控制时长
        [Fact]
        public void EvaluateScopeModifier_ControlTagScalesDuration_AndScopedStaggerScalesStaggerMult()
        {
            var byTag = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=15", scopeTag: "control")
            };
            var bySlot = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "stagger_pct=12", scopeTag: "blunt")
            };

            Assert.Equal(1.15f, PassiveEngine.EvaluateScopeModifier(byTag, new PassiveContext { SoulId = "W01" }, null, new[] { "control" }).ControlDurationMult, 3);
            PassiveScopeModifier bySlotMod = PassiveEngine.EvaluateScopeModifier(bySlot, new PassiveContext { SoulId = "W01" }, null, new[] { "blunt" });
            Assert.Equal(1f, bySlotMod.ControlDurationMult, 3);
            Assert.Equal(1f, bySlotMod.DamageMult, 3);
            Assert.Equal(1.12f, bySlotMod.StaggerMult, 3);
        }

        // scope_tag 行的修饰槽位不进常驻汇总：同一行绝不被算两遍
        [Fact]
        public void Compute_DoesNotDoubleCountScopeTaggedModifierSlots()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 2 键 ⇒ 键数系数 0.6：damage_pct 帽 12 / hp_max_pct 帽 7.2
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=12;hp_max_pct=5", scopeTag: "fire")
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });

            Assert.Equal(0f, result.DamagePct, 3);
            Assert.Equal(5f, result.HpMaxPct, 3);
        }

        // 权威标签表：18 个已知标签，未知标签一律视为非法
        [Fact]
        public void ScopeTags_WhitelistIsAuthoritative()
        {
            Assert.Equal(18, PassiveScopeTags.AllTags.Count);
            Assert.True(PassiveScopeTags.IsKnown("slash"));
            Assert.True(PassiveScopeTags.IsKnown("pierce"));
            Assert.True(PassiveScopeTags.IsKnown("blunt"));
            Assert.True(PassiveScopeTags.IsKnown("fire"));
            Assert.True(PassiveScopeTags.IsKnown("poison"));
            Assert.True(PassiveScopeTags.IsKnown("aoe"));
            Assert.True(PassiveScopeTags.IsKnown("control"));
            Assert.True(PassiveScopeTags.IsKnown("all"));
            Assert.True(PassiveScopeTags.IsKnown("  Frost "));
            Assert.False(PassiveScopeTags.IsKnown("玄学标签"));
            Assert.False(PassiveScopeTags.IsKnown(""));
        }

        // ============================ 7 种事件/条件触发器 ============================

        // 1) hp_below：生命比例 ≤ hp_pct/100
        [Theory]
        [InlineData(0.49f, true)]
        [InlineData(0.50f, true)]
        [InlineData(0.51f, false)]
        public void EvaluateHpBelow_FiresOnlyAtOrBelowThreshold(float hpRatio, bool expected)
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Conditional, PassiveTrigger.HpBelow, "damage_pct=20", condition: "hp_pct=50")
            };

            var result = PassiveEngine.EvaluateTrigger(entries, new PassiveContext { SoulId = "W01", HpRatio = hpRatio }, PassiveTrigger.HpBelow, null);

            Assert.Equal(expected, result.Triggered);
            Assert.Equal(expected ? 20f : 0f, result.Effects.DamagePct, 3);
        }

        // 2) out_of_combat：脱战才生效
        [Fact]
        public void EvaluateOutOfCombat_FiresOnlyWhenOutOfCombat()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Conditional, PassiveTrigger.OutOfCombat, "hp_regen=2")
            };

            var calm = PassiveEngine.EvaluateOutOfCombat(entries, new PassiveContext { SoulId = "W01", IsOutOfCombat = true });
            var fight = PassiveEngine.EvaluateOutOfCombat(entries, new PassiveContext { SoulId = "W01", IsOutOfCombat = false });

            Assert.True(calm.Triggered);
            Assert.Equal(2f, calm.Effects.HpRegen, 3);
            Assert.False(fight.Triggered);
            Assert.Equal(0f, fight.Effects.HpRegen, 3);
        }

        // 3) ally_aura：非 PvP 队友在场才触发，默认半径 12m，显式 radius 覆盖
        [Fact]
        public void EvaluateAllyAura_ReturnsAllyPackageWithDefaultRadius()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W13_P09", PassiveMode.Aura, PassiveTrigger.AllyAura, "res_all_pct=10", slot: 9)
            };

            var withAlly = PassiveEngine.EvaluateAllyAura(entries, new PassiveContext { SoulId = "W13", HasFriendlyAlliesInAura = true });
            var alone = PassiveEngine.EvaluateAllyAura(entries, new PassiveContext { SoulId = "W13", HasFriendlyAlliesInAura = false });

            Assert.True(withAlly.Triggered);
            Assert.Equal(12f, withAlly.Radius, 3);
            Assert.Equal(10f, withAlly.Effects.ResAllPct, 3);
            Assert.False(alone.Triggered);
        }

        [Fact]
        public void EvaluateAllyAura_ExplicitConditionRadiusIsRetired_FallsBackToDefault()
        {
            // a2 纯报废（legacy 退役批·R1a）：condition.radius 已退役（引擎零读点）→ 写了也恒缺省 12。
            // 键仍留在 ConditionKeys 词表（CSV 历史行兼容），值域不拦，但运行期不再读。
            var entries = new List<PassiveSkillEntry>
            {
                Row("W13_P09", PassiveMode.Aura, PassiveTrigger.AllyAura, "armor_flat=6", condition: "radius=18", slot: 9)
            };

            var result = PassiveEngine.EvaluateAllyAura(entries, new PassiveContext { SoulId = "W13", HasFriendlyAlliesInAura = true });

            Assert.True(result.Triggered);
            Assert.Equal(PassiveEngineRules.DefaultAuraRadius, result.Radius, 3);
            Assert.Equal(6f, result.Effects.ArmorFlat, 3);
        }

        // 4) true_body_active：平时小额常驻 + 真身期专属增量与领域光环
        [Fact]
        public void EvaluateTrueBodyActive_SplitsPermanentBaseFromTrueBodyAura()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P07", PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, "damage_pct=10", slot: 7)
            };

            var idle = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", IsTrueBodyActive = false });
            var active = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", IsTrueBodyActive = true });
            var trigger = PassiveEngine.EvaluateTrueBodyActive(entries, new PassiveContext { SoulId = "W01", IsTrueBodyActive = true });

            // 平时基础常驻不废槽位
            Assert.Equal(10f, idle.DamagePct, 3);
            Assert.Empty(idle.TrueBodyAuras);

            // 真身期全额 ×2（即再叠加一份 10）
            Assert.Equal(20f, active.DamagePct, 3);
            Assert.True(trigger.Triggered);
            Assert.Equal(10f, trigger.Effects.DamagePct, 3);

            // 专属领域光环规格（a2 纯报废：condition.radius/duration 退役 ⇒ 半径恒缺省 12、持续无脉冲）
            Assert.Single(active.TrueBodyAuras);
            Assert.Equal("W01_P07", active.TrueBodyAuras[0].SkillId);
            Assert.Equal(PassiveEngineRules.DefaultAuraRadius, active.TrueBodyAuras[0].Radius, 3);
            Assert.Equal(10f, active.TrueBodyAuras[0].Delta.DamagePct, 3);
        }

        [Fact]
        public void EvaluateTrueBodyActive_DoesNotFireWhenTrueBodyIsOff()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P07", PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, "damage_pct=10", slot: 7)
            };

            var result = PassiveEngine.EvaluateTrueBodyActive(entries, new PassiveContext { SoulId = "W01", IsTrueBodyActive = false });

            Assert.False(result.Triggered);
            Assert.Equal(0f, result.Effects.DamagePct, 3);
        }

        // W22 灵肴鼎：第 7~9 槽专注团队魂肴，零真身联动（消除 55/56 歧义）
        [Fact]
        public void TrueBodyLink_IsDisabledForFoodSoulW22()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W22_P07", PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, "damage_pct=10", slot: 7)
            };

            var ctx = new PassiveContext { SoulId = "W22", IsTrueBodyActive = true };
            var aggregate = PassiveEngine.Compute(entries, ctx);
            var trigger = PassiveEngine.EvaluateTrueBodyActive(entries, ctx);

            Assert.False(PassiveEngineRules.SupportsTrueBodyLink("W22"));
            Assert.True(PassiveEngineRules.SupportsTrueBodyLink("W01"));
            Assert.Equal(0f, aggregate.DamagePct, 3);
            Assert.Empty(aggregate.TrueBodyAuras);
            Assert.False(trigger.Triggered);
        }

        // 5) backstab：dot(targetForward, attackDir) > 0.5 或显式背击标记
        [Theory]
        [InlineData(0.51f, false, true)]
        [InlineData(0.50f, false, false)]
        [InlineData(-0.8f, false, false)]
        [InlineData(-0.8f, true, true)]
        public void EvaluateBackstab_UsesFacingDotAndExplicitFlag(float dot, bool flag, bool expected)
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W06_P03", PassiveMode.Conditional, PassiveTrigger.Backstab, "crit_damage_pct=20", slot: 3)
            };

            var result = PassiveEngine.EvaluateBackstab(entries, new PassiveContext { SoulId = "W06" }, new PassiveEventInput
            {
                TargetFacingDot = dot,
                HasBackstabFlag = flag
            });

            Assert.Equal(expected, result.Triggered);
            Assert.Equal(expected ? 20f : 0f, result.Effects.CritDamagePct, 3);
        }

        // 6) on_hit：命中时给出自用增益包 + 命中回魂点数
        [Fact]
        public void EvaluateOnHit_ReturnsSpiritRestoreAndBuffPackage()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 2 键 ⇒ 0.6：spirit_regen 帽 2.4 / move_speed_pct 帽 8.4
                // a2 纯报废（legacy 退役批·R1a）：condition.duration 已退役 ⇒ 事件包时长恒 0（宿主按路径回填缺省秒数）。
                Row("W01_P05", PassiveMode.Event, PassiveTrigger.OnHit, "spirit_regen=2;move_speed_pct=5", condition: "chance=40", slot: 5)
            };

            var hit = PassiveEngine.EvaluateOnHit(entries, new PassiveContext { SoulId = "W01" }, new PassiveEventInput { HasHit = true });
            var miss = PassiveEngine.EvaluateOnHit(entries, new PassiveContext { SoulId = "W01" }, new PassiveEventInput { HasHit = false });

            Assert.True(hit.Triggered);
            Assert.Equal(2f, hit.SpiritRestore, 3);
            Assert.Equal(5f, hit.Effects.MoveSpeedPct, 3);
            Assert.Equal(40f, hit.ChancePct, 3);
            Assert.Equal(0f, hit.DurationSeconds, 3);   // a2：duration 键退役 ⇒ 引擎不再出面时长
            Assert.False(miss.Triggered);
        }

        // 7) on_hit_taken：受击时给出反伤/护盾触发包
        [Fact]
        public void EvaluateOnHitTaken_ReturnsReflectAndShieldPackage()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 2 键 ⇒ 0.6：damage_pct 帽 12 / shield_hp 帽 24
                Row("W18_P07", PassiveMode.Event, PassiveTrigger.OnHitTaken, "damage_pct=12;shield_hp=24", slot: 7)
            };

            var taken = PassiveEngine.EvaluateOnHitTaken(entries, new PassiveContext { SoulId = "W18" }, new PassiveEventInput { HasIncomingHit = true });
            var safe = PassiveEngine.EvaluateOnHitTaken(entries, new PassiveContext { SoulId = "W18" }, new PassiveEventInput { HasIncomingHit = false });

            Assert.True(taken.Triggered);
            Assert.Equal(12f, taken.ReflectPct, 3);
            Assert.Equal(24f, taken.Effects.ShieldHp, 3);
            Assert.False(safe.Triggered);
        }

        // 常驻汇总的边界：conditional / event / aura 条目不得混进常驻
        [Fact]
        public void Compute_ExcludesConditionalEventAndAuraRows()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", slot: 1),
                Row("W01_P02", PassiveMode.Conditional, PassiveTrigger.HpBelow, "damage_pct=12", condition: "hp_pct=50", slot: 2),
                Row("W01_P03", PassiveMode.Event, PassiveTrigger.OnHit, "damage_pct=15", slot: 3),
                Row("W01_P04", PassiveMode.Aura, PassiveTrigger.AllyAura, "damage_pct=18", slot: 4)
            };

            var result = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01", HpRatio = 0.1f, IsOutOfCombat = true, HasFriendlyAlliesInAura = true });

            Assert.Equal(10f, result.DamagePct, 3);
        }

        // ============================ 5 类玄学假标签收实映射 ============================

        [Fact]
        public void FakeLabelMap_CoversFiveCategoriesAcrossSixRows()
        {
            Assert.Equal(5, PassiveFakeLabelMap.Rules.Count);
            Assert.Equal(6, PassiveFakeLabelMap.SkillIds.Count);
        }

        [Theory]
        [InlineData("B14_P02", "幽魂轻身")]
        [InlineData("B05_P02", "龙翼轻身")]
        [InlineData("B13_P05", "夜蝠洞察")]
        [InlineData("B26_P05", "夜蝠洞察")]
        [InlineData("W15_P01", "矿脉削韧")]
        [InlineData("B16_P01", "蛛步敏捷")]
        public void FakeLabelMap_ResolvesRealAbilityName(string skillId, string expectedRealName)
        {
            string realName;
            Assert.True(PassiveFakeLabelMap.TryResolveRealName(skillId, out realName));
            Assert.Equal(expectedRealName, realName);
        }

        [Theory]
        [InlineData("短暂穿墙")]
        [InlineData("短距滑翔")]
        [InlineData("夜视")]
        [InlineData("寻矿")]
        [InlineData("攀爬")]
        public void FakeLabelMap_FlagsFakeLabelNames(string fakeLabel)
        {
            Assert.True(PassiveFakeLabelMap.IsFakeLabel(fakeLabel));
        }

        [Theory]
        [InlineData("幽魂轻身")]
        [InlineData("龙翼轻身")]
        [InlineData("夜蝠洞察")]
        [InlineData("矿脉削韧")]
        [InlineData("蛛步敏捷")]
        [InlineData("")]
        public void FakeLabelMap_DoesNotFlagRealAbilityNames(string nameBase)
        {
            Assert.False(PassiveFakeLabelMap.IsFakeLabel(nameBase));
        }

        // 「龙翼轻身」必须落到坠落减伤真实数值上（这就是 `fall_dmg_reduce_pct` 新增的原因）
        [Fact]
        public void FakeLabelMap_SuggestsRealSlotsForGlideAndClimb()
        {
            PassiveFakeLabelRule glide = PassiveFakeLabelMap.Rules[1];
            PassiveFakeLabelRule climb = PassiveFakeLabelMap.Rules[4];

            Assert.Equal("龙翼轻身", glide.RealName);
            Assert.Contains(PassiveSlot.FallDmgReducePct, glide.SuggestedSlots);
            Assert.Equal("蛛步敏捷", climb.RealName);
            Assert.Contains(PassiveSlot.StaminaCostPct, climb.SuggestedSlots);
        }

        // ============================ 辅助 ============================

        private static PassiveSkillEntry Row(
            string skillId,
            PassiveMode mode,
            PassiveTrigger trigger,
            string effects,
            string condition = "",
            string scopeTag = "",
            float ringYear = 10f,
            int affixCount = 1,
            int slot = 1)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(effects, out effectMap, out error), "effects 非法：" + error);
            return RowFromMap(skillId, mode, trigger, effectMap, condition, scopeTag, ringYear, affixCount, slot);
        }

        /// <summary>
        /// **运行期汇总帽专用**行构造：effects 只走线语法（<see cref="SkillParamSyntax.TryParseParamMap"/>），
        /// 不过解析层的键数上限 / 单键值域帽。
        /// <para>为什么允许这样做：<see cref="PassiveEngine.ApplyCaps"/> 的汇总帽（CDR 50% / 抗性 60~70%）
        /// 自被动平衡重设计批 1 起已**无法**从正常写入路径到达——写侧单键帽最大只有 24，多行同槽叠加收敛于
        /// 帽/(1−0.7) ≈ 3.3×帽 也低于 50/60/70，因此「raw 80 → 封顶 50」这类用例只能直接构造行对象来锁。
        /// 本助手**不复制任何值域或帽表**（禁的是造第二套值域），只在测试内旁路一次写侧门，不进任何生产路径。</para>
        /// </summary>
        private static PassiveSkillEntry RowRaw(
            string skillId,
            PassiveMode mode,
            PassiveTrigger trigger,
            string effects,
            string condition = "",
            string scopeTag = "",
            float ringYear = 10f,
            int affixCount = 1,
            int slot = 1)
        {
            SkillParamMap effectMap;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(effects, out effectMap, out error), "effects 线语法非法：" + error);
            return RowFromMap(skillId, mode, trigger, effectMap, condition, scopeTag, ringYear, affixCount, slot);
        }

        private static PassiveSkillEntry RowFromMap(
            string skillId,
            PassiveMode mode,
            PassiveTrigger trigger,
            SkillParamMap effectMap,
            string condition,
            string scopeTag,
            float ringYear,
            int affixCount,
            int slot)
        {
            SkillParamMap conditionMap;
            string error;
            Assert.True(SkillParamRules.TryParseCondition(trigger, condition, out conditionMap, out error), "condition 非法：" + error);

            var row = new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = skillId.Length >= 3 ? skillId.Substring(0, 3) : skillId,
                Slot = slot,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = mode,
                Trigger = trigger,
                Condition = conditionMap,
                ScopeTag = scopeTag,
                Effects = effectMap
            };

            return new PassiveSkillEntry(row, ringYear, affixCount);
        }
    }
}
