using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 魂技工坊 UI 重构 · 第二片（Core 词表）xUnit 锁面
    // 唯一依据 = E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w2-vocab-2026-12-09.md §5（v1.0 定稿）。
    //
    // 锁面编号：
    //   V1 计数/暴露    All=56 / ActiveOptions=35 / PassiveOptions=35 / 合法不暴露 7（逐 wire 集）
    //   V2 真源并集     56 wire 集 == SkillBuffVocabulary.Names(54) ∪ SkillParamRules.EffectKeys(36)
    //                   双向相等（54+36−重叠 34=56）；任何一侧加键不改另一侧即红
    //   V3 标签         全表 Label 非空、≠wire、全表唯一（hp_max_pct vs hp_max_flat 去重锁）
    //   V4 分母点锁     拍板值 17 条（≤18 上限；含 Q7 五条）
    //   V5 造型目录     6/44/78=128；逐条 == 真源派生；crescent 序 == Codes 去 R 原序；wire 族内唯一小写；
    //                   crescent 禁含 r；Orientation 按族 null/0/−90；DefaultWire="h" 在 crescent 族
    //   V6 矩阵         28 格 / 6 禁格字面集合 / 22 通；目标 7 与投送 4 == meta 表枚举（跨表锁）
    //   V7 派生防回潮   meta 表 apply_buff.stat / stat2、passive effects.stat 枚举 == 词表过滤派生逐字
    //   V8 特例归属     attack_pct / hit_slow_pct / block_stun 三个特例的归属与标记
    //
    // 本类只读（不写盘、不碰静态账本），不挂 [Collection]（与范本 ForgeSchemaExporterTests 同口径）。
    // ============================================================================================
    public class ForgeVocabularyTests
    {
        // ---- V1 计数/暴露 ----

        private static readonly string[] ActiveWireExpected =
        {
            "damage_pct", "hp_max_pct", "hp_max_flat", "res_all_pct", "phys_res_pct",
            "lifesteal_pct", "crit_chance_pct", "attack_speed_pct", "move_speed_pct", "next_attack_pct",
            "shield_hp", "stamina_max", "stamina_regen", "stamina_cost_pct", "carry_weight",
            "stagger_pct", "knockback_pct", "hp_regen", "armor_flat", "block_value", "swim_speed_pct",
            "death_ward", "hit_immune", "counter_attack", "parry",
            "damage_convert_pct", "damage_convert_type", "attack_interval_pct", "damage_taken_pct",
            "ore_weight_pct", "spirit_cost_pct", "life_shield_pct", "reflect_pct",
            "stamina_regen_flat", "attack_stamina_cost_pct"
        };

        private static readonly string[] PassiveWireExpected =
        {
            "damage_pct", "hp_max_pct", "hp_max_flat", "res_all_pct", "phys_res_pct",
            "lifesteal_pct", "crit_chance_pct", "attack_speed_pct", "move_speed_pct", "next_attack_pct",
            "shield_hp", "stamina_max", "stamina_regen", "stamina_cost_pct", "carry_weight",
            "stagger_pct", "knockback_pct", "hp_regen", "armor_flat", "block_value", "swim_speed_pct",
            "affinity", "cooldown_pct", "crit_damage_pct", "elem_res_pct",
            "fire_res_pct", "frost_res_pct", "lightning_res_pct", "poison_res_pct",
            "spirit_max", "spirit_regen", "fall_dmg_reduce_pct", "hit_slow_pct",
            "armor_pct", "block_reduce_pct"
        };

        private static readonly string[] HiddenWireExpected =
        {
            "attack_pct", "hp_regen_pct", "spirit_regen_pct", "build_cost_scale_pct",
            "knockback_immune", "damage_taken_flat", "block_stun"
        };

        [Fact]
        public void V1_Counts_And_Exposure()
        {
            Assert.Equal(56, ForgeStatVocabulary.All.Count);
            Assert.Equal(21 + 14 + 14 + 7, ForgeStatVocabulary.All.Count);

            var active = ForgeStatVocabulary.ActiveOptions();
            Assert.Equal(35, active.Count);
            Assert.Equal(ActiveWireExpected.OrderBy(w => w, StringComparer.Ordinal).ToArray(),
                active.Select(e => e.Wire).OrderBy(w => w, StringComparer.Ordinal).ToArray());

            var passive = ForgeStatVocabulary.PassiveOptions();
            Assert.Equal(35, passive.Count);
            Assert.Equal(PassiveWireExpected.OrderBy(w => w, StringComparer.Ordinal).ToArray(),
                passive.Select(e => e.Wire).OrderBy(w => w, StringComparer.Ordinal).ToArray());

            // 合法不暴露 7：两下拉均不出现
            var hidden = ForgeStatVocabulary.All
                .Where(e => !e.ActiveExpose && !e.PassiveExpose)
                .Select(e => e.Wire)
                .OrderBy(w => w, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(HiddenWireExpected.OrderBy(w => w, StringComparer.Ordinal).ToArray(), hidden);
            Assert.Equal(7, hidden.Length);

            // 暴露标记与过滤助手互不矛盾（ActiveOptions 恒 == All 里 ActiveExpose 的项，声明序）
            Assert.Equal(ForgeStatVocabulary.All.Where(e => e.ActiveExpose).ToArray(), active.ToArray());
            Assert.Equal(ForgeStatVocabulary.All.Where(e => e.PassiveExpose).ToArray(), passive.ToArray());
        }

        // ---- V2 真源并集 ----

        [Fact]
        public void V2_WireSet_Equals_Union_Of_Live_Vocabularies()
        {
            var mine = new HashSet<string>(ForgeStatVocabulary.All.Select(e => e.Wire), StringComparer.Ordinal);
            var buff = new HashSet<string>(SkillBuffVocabulary.Names, StringComparer.Ordinal);
            var effects = new HashSet<string>(SkillParamRules.EffectKeys, StringComparer.Ordinal);

            Assert.Equal(54, SkillBuffVocabulary.Names.Count);
            Assert.Equal(36, SkillParamRules.EffectKeys.Count);

            var union = new HashSet<string>(buff, StringComparer.Ordinal);
            union.UnionWith(effects);

            // 双向相等：一侧加键不改另一侧 ⇒ 双向差集非空即红
            Assert.Equal(union.OrderBy(w => w, StringComparer.Ordinal).ToArray(),
                mine.OrderBy(w => w, StringComparer.Ordinal).ToArray());
            Assert.Empty(mine.Except(union, StringComparer.Ordinal));
            Assert.Empty(union.Except(mine, StringComparer.Ordinal));

            // 54 + 36 − 重叠 34 = 56
            Assert.Equal(34, buff.Intersect(effects, StringComparer.Ordinal).Count());
            Assert.Equal(56, buff.Count + effects.Count - buff.Intersect(effects, StringComparer.Ordinal).Count());
        }

        // ---- V3 标签 ----

        [Fact]
        public void V3_Labels_NonEmpty_DifferFromWire_And_Unique()
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in ForgeStatVocabulary.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(e.Label), "空标签：" + e.Wire);
                Assert.NotEqual(e.Wire, e.Label);
                string other;
                Assert.False(seen.TryGetValue(e.Label, out other),
                    "标签重复：「" + e.Label + "」同时用于 " + (other ?? "") + " 与 " + e.Wire);
                seen[e.Label] = e.Wire;
            }
            // 同名歧义双项各走各的标签（片 1 债清偿点）
            Assert.Equal("生命上限 +%", Wire("hp_max_pct").Label);
            Assert.Equal("生命上限 +", Wire("hp_max_flat").Label);
        }

        // ---- V4 分母点锁（拍板值 17 条，≤18 上限）----

        [Fact]
        public void V4_Denominator_Point_Locks()
        {
            Assert.Equal(5f, Wire("lifesteal_pct").Denominator.Value);
            Assert.Equal(5f, Wire("reflect_pct").Denominator.Value);
            Assert.Equal(5f, Wire("life_shield_pct").Denominator.Value);
            Assert.Equal(25f, Wire("shield_hp").Denominator.Value);
            Assert.Equal(3f, Wire("hit_immune").Denominator.Value);
            Assert.Equal(3f, Wire("death_ward").Denominator.Value);
            Assert.Equal(1.5f, Wire("parry").Denominator.Value);
            Assert.Equal(200f, Wire("armor_flat").Denominator.Value);
            Assert.Equal(400f, Wire("stamina_regen_flat").Denominator.Value);
            Assert.Equal(20f, Wire("damage_pct").Denominator.Value);
            Assert.Equal(20f, Wire("damage_taken_pct").Denominator.Value);
            Assert.Equal(80f, Wire("move_speed_pct").Denominator.Value);

            // Q7 拍板五条（2026-12-09 尘「按建议」）
            Assert.Equal(20f, Wire("hp_max_pct").Denominator.Value);
            Assert.Equal(20f, Wire("crit_chance_pct").Denominator.Value); // 2026-12-22 第 3 批增益归一化：10 → 20
            Assert.Equal(40f, Wire("knockback_pct").Denominator.Value);
            Assert.Equal(200f, Wire("hp_regen").Denominator.Value);
            Assert.Equal(200f, Wire("spirit_regen").Denominator.Value);

            // Selector / Unpriced 恒无分母；OneShot 分母是「每次分」不是秒（序列化由 pricing 判别）
            Assert.Null(Wire("damage_convert_type").Denominator);
            Assert.Equal(ForgeStatPricing.Selector, Wire("damage_convert_type").Pricing);
            Assert.Equal(ForgeStatPricing.OneShot, Wire("parry").Pricing);

            // 词表现存唯一 Unpriced = 弃用键 block_stun（显式免费 0，分母 null）
            Assert.Equal(ForgeStatPricing.Unpriced, Wire(SkillReactiveRules.BlockStunKey).Pricing);
            Assert.Null(Wire(SkillReactiveRules.BlockStunKey).Denominator);

            // 4 条原 provisional Unpriced 已转正（2026-12-26 尘拍板）：正式 pricing + 分母/每次分，数值逐位不改
            Assert.Equal(ForgeStatPricing.Percent, Wire("hit_slow_pct").Pricing);
            Assert.Equal(40f, Wire("hit_slow_pct").Denominator.Value);
            Assert.Equal(ForgeStatPricing.Percent, Wire("attack_pct").Pricing);
            Assert.Equal(20f, Wire("attack_pct").Denominator.Value);
            Assert.Equal(ForgeStatPricing.OneShot, Wire("knockback_immune").Pricing);
            Assert.Equal(3f, Wire("knockback_immune").Denominator.Value);
            Assert.Equal(ForgeStatPricing.Flat, Wire("damage_taken_flat").Pricing);
            Assert.Equal(200f, Wire("damage_taken_flat").Denominator.Value);

            // 对齐锚（防后续调价时各写各的）：同类正式费率 / 同类分母 / 一次性防御每次分
            Assert.Equal(SkillIntegralRates.DebuffSlowDenominator, Wire("hit_slow_pct").Denominator.Value);
            Assert.Equal(Wire("damage_pct").Denominator.Value, Wire("attack_pct").Denominator.Value);
            Assert.Equal(SkillIntegralRates.OneShotDefenseCostPerUse, Wire("knockback_immune").Denominator.Value);
            Assert.Equal(Wire("armor_flat").Denominator.Value, Wire("damage_taken_flat").Denominator.Value);
        }

        // ---- V5 造型目录 ----

        [Fact]
        public void V5_ShapeCatalog_Derived_From_Live_Sources()
        {
            var all = ForgeShapeCatalog.All;
            Assert.Equal(128, all.Count);
            Assert.Equal(6 + 44 + 78, all.Count);

            var crescent = ForgeShapeCatalog.OfKind(ForgeShapeCatalog.KindCrescent).ToArray();
            var vanilla = ForgeShapeCatalog.OfKind(ForgeShapeCatalog.KindVanilla).ToArray();
            var weapon = ForgeShapeCatalog.OfKind(ForgeShapeCatalog.KindWeapon).ToArray();
            Assert.Equal(6, crescent.Length);
            Assert.Equal(44, vanilla.Length);
            Assert.Equal(78, weapon.Length);
            Assert.Equal(all.Take(6).ToArray(), crescent);

            // crescent：序 == Codes 去 R 原序；wire=码小写；sourceRef=码原文
            var expectedCodes = SkillQiGeometryRules.Codes
                .Where(c => !string.Equals(c, SkillQiGeometryRules.CodeR, StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(expectedCodes.Length, crescent.Length);
            for (int i = 0; i < expectedCodes.Length; i++)
            {
                Assert.Equal(expectedCodes[i].ToLowerInvariant(), crescent[i].Wire);
                Assert.Equal(expectedCodes[i], crescent[i].SourceRef);
                Assert.Null(crescent[i].OrientationFixDeg);
            }
            Assert.DoesNotContain(crescent, e => string.Equals(e.Wire, "r", StringComparison.OrdinalIgnoreCase));

            // vanilla：逐条 == 现役目录派生（wire=Prefab 小写 / label=Alias / sourceRef=Prefab 精确名）
            var projEntries = SkillVanillaProjectileCatalog.Entries;
            Assert.Equal(projEntries.Count, vanilla.Length);
            for (int i = 0; i < projEntries.Count; i++)
            {
                Assert.Equal(ForgeShapeCatalog.KindVanilla, vanilla[i].Kind);
                Assert.Equal(projEntries[i].Prefab.ToLowerInvariant(), vanilla[i].Wire);
                Assert.Equal(projEntries[i].Alias, vanilla[i].Label);
                Assert.Equal(projEntries[i].Prefab, vanilla[i].SourceRef);
                Assert.Equal(0f, vanilla[i].OrientationFixDeg.Value);
            }

            // weapon：逐条 == 现役目录派生（wire=WritableOf 公开单源 / label=Alias / sourceRef=Prefab）
            var weaponEntries = SkillVanillaWeaponCatalog.Entries;
            Assert.Equal(weaponEntries.Count, weapon.Length);
            for (int i = 0; i < weaponEntries.Count; i++)
            {
                Assert.Equal(ForgeShapeCatalog.KindWeapon, weapon[i].Kind);
                Assert.Equal(SkillVanillaWeaponCatalog.WritableOf(weaponEntries[i].Prefab), weapon[i].Wire);
                Assert.Equal(weaponEntries[i].Alias, weapon[i].Label);
                Assert.Equal(weaponEntries[i].Prefab, weapon[i].SourceRef);
                Assert.Equal(-90f, weapon[i].OrientationFixDeg.Value);
            }

            // wire 族内唯一 + 全小写；sourceRef 全非空
            foreach (var family in new[] { crescent, vanilla, weapon })
            {
                var wires = family.Select(e => e.Wire).ToArray();
                Assert.Equal(wires.Length, wires.Distinct(StringComparer.Ordinal).Count());
                foreach (var e in family)
                {
                    Assert.False(string.IsNullOrEmpty(e.Wire), "空 wire：" + e.SourceRef);
                    Assert.Equal(e.Wire.ToLowerInvariant(), e.Wire);
                    Assert.False(string.IsNullOrEmpty(e.SourceRef), "空 sourceRef：" + e.Wire);
                }
            }

            // DefaultWire = 月牙·横，且在 crescent 族内
            Assert.Equal("h", ForgeShapeCatalog.DefaultWire);
            Assert.Contains(crescent, e => string.Equals(e.Wire, ForgeShapeCatalog.DefaultWire, StringComparison.Ordinal));
            Assert.Equal("月牙·横", crescent.Single(e => e.Wire == "h").Label);
        }

        // ---- V6 矩阵 ----

        [Fact]
        public void V6_Matrix_35_Cells_Six_Blocked()
        {
            var targets = ForgeTargetDeliveryMatrix.Targets;
            var deliveries = ForgeTargetDeliveryMatrix.Deliveries;
            Assert.Equal(7, targets.Count);
            // 模块组装化批 B4：投送 4 → 5（恢复「自身位移」）⇒ 7×5 = 35 格
            Assert.Equal(5, deliveries.Count);
            Assert.Equal(35, targets.Count * deliveries.Count);

            // 目标 7 值 == meta 表 target.kind 枚举；投送 5 值 == meta 表 delivery.common.kind 枚举（跨表锁）
            Assert.Equal(EnumWires("target", "kind").ToArray(), targets.ToArray());
            Assert.Equal(EnumWires(ForgeFieldMetaTable.LayerDeliveryCommon, "kind").ToArray(), deliveries.ToArray());

            // 6 禁格字面集合
            var blocked = ForgeTargetDeliveryMatrix.Blocked
                .Select(b => b.Target + "|" + b.Delivery)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToArray();
            var expected = new[]
            {
                "enemy_cone|projectile", "enemy_cone|persistent_zone", "enemy_cone|chain_jump",
                "enemy_line|projectile", "enemy_line|persistent_zone", "enemy_line|chain_jump"
            }.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            Assert.Equal(expected, blocked);
            Assert.Equal(6, ForgeTargetDeliveryMatrix.Blocked.Count);

            // 每格谓词与禁格表一致；29 通
            int allowed = 0;
            foreach (var t in targets)
            {
                foreach (var d in deliveries)
                {
                    bool blockedHere = expected.Contains(t + "|" + d, StringComparer.Ordinal);
                    Assert.Equal(!blockedHere, ForgeTargetDeliveryMatrix.Allows(t, d));
                    Assert.Equal(blockedHere ? 1 : 0, ForgeTargetDeliveryMatrix.ReasonForBlock(t, d) == null ? 0 : 1);
                    if (!blockedHere) allowed++;
                }
            }
            Assert.Equal(29, allowed);
            Assert.Equal(29, ForgeTargetDeliveryMatrix.AllowedCellCount);

            // 禁因文案非空且能说清是哪条规矩（三种口径各出现两次）
            foreach (var b in ForgeTargetDeliveryMatrix.Blocked)
            {
                Assert.False(string.IsNullOrWhiteSpace(b.Reason), "空禁因：" + b.Target + "|" + b.Delivery);
            }

            // 未知 wire 必须抛（禁静默放行 / 禁静默判禁）
            Assert.Throws<ArgumentOutOfRangeException>(() => ForgeTargetDeliveryMatrix.Allows("nope", "instant"));
            Assert.Throws<ArgumentOutOfRangeException>(() => ForgeTargetDeliveryMatrix.Allows("self", "nope"));
            Assert.Throws<ArgumentOutOfRangeException>(() => ForgeTargetDeliveryMatrix.ReasonForBlock("", "instant"));
        }

        // ---- V7 派生防回潮 ----

        [Fact]
        public void V7_Meta_Stat_Enums_Are_Derived_Not_Handwritten()
        {
            // 批 C P1（2026-12-11）：下拉 = 词表暴露面 − 已摘元值（单源 = ForgeFieldMetaTable.RetiredStatDropdownWires），
            // 不再是 ActiveOptions 逐字拷贝；期望值仍从词表派生，只是多一道摘除闸（禁手写第二份名单）。
            var activeExpected = ForgeStatVocabulary.ActiveOptions()
                .Where(e => !ForgeFieldMetaTable.IsStatDropdownRetired(e.Wire))
                .Select(e => e.Wire + "=" + e.Label).ToArray();
            // C 平衡批 C2（2026-12-14）：被动下拉同理多一道**暂锁**闸（单源 PassiveLockedStatRules，
            // 与主动的「退役」名单并列但语义不同：暂锁将来会开放）。期望仍全派生，禁手写第二份名单。
            var passiveExpected = ForgeStatVocabulary.PassiveOptions()
                .Where(e => !PassiveLockedStatRules.IsLockedStatWire(e.Wire))
                .Select(e => e.Wire + "=" + e.Label).ToArray();

            Assert.Equal(activeExpected, EnumPairs("effect.apply_buff", "stat"));
            Assert.Equal(activeExpected, EnumPairs("effect.apply_buff", "stat2"));
            Assert.Equal(passiveExpected, EnumPairs("passive", "effects.stat"));
        }

        // ---- V8 特例归属 ----

        [Fact]
        public void V8_Special_Cases_Ownership()
        {
            // attack_pct：被动合法（在 EffectKeys）但不进下拉
            var attackPct = Wire("attack_pct");
            Assert.False(attackPct.ActiveExpose);
            Assert.False(attackPct.PassiveExpose);
            Assert.Contains("attack_pct", SkillParamRules.EffectKeys, StringComparer.Ordinal);
            Assert.DoesNotContain("attack_pct", SkillBuffVocabulary.Names, StringComparer.Ordinal);

            // hit_slow_pct：被动专用（进下拉），不在 buff 词表
            var hitSlow = Wire("hit_slow_pct");
            Assert.True(hitSlow.PassiveExpose);
            Assert.False(hitSlow.ActiveExpose);
            Assert.DoesNotContain("hit_slow_pct", SkillBuffVocabulary.Names, StringComparer.Ordinal);
            Assert.Contains("hit_slow_pct", SkillParamRules.EffectKeys, StringComparer.Ordinal);

            // block_stun：弃用标记（迁 apply_debuff stat=stun），wire 仍合法
            var blockStun = Wire(SkillReactiveRules.BlockStunKey);
            Assert.Contains("弃用", blockStun.Notes ?? "");
            Assert.Contains("block_stun", SkillBuffVocabulary.Names, StringComparer.Ordinal);
            Assert.False(blockStun.ActiveExpose);
            Assert.False(blockStun.PassiveExpose);
        }

        // ---- 工具 ----

        private static ForgeStatEntry Wire(string wire)
        {
            var found = ForgeStatVocabulary.All.FirstOrDefault(e => string.Equals(e.Wire, wire, StringComparison.Ordinal));
            Assert.True(found != null, "词表缺 wire：" + wire);
            return found;
        }

        private static string[] EnumPairs(string layer, string field)
        {
            var meta = Field(layer, field);
            return meta.EnumValues.Select(o => o.Wire + "=" + o.Label).ToArray();
        }

        private static IEnumerable<string> EnumWires(string layer, string field)
        {
            return Field(layer, field).EnumValues.Select(o => o.Wire);
        }

        private static ForgeFieldMeta Field(string layer, string field)
        {
            var found = ForgeFieldMetaTable.ForLayer(layer)
                .FirstOrDefault(m => string.Equals(m.Field, field, StringComparison.Ordinal));
            Assert.True(found != null, "元数据表缺行：" + layer + " / " + field);
            return found;
        }
    }
}
