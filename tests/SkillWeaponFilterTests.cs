using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 3 · S3 · P1-13：`weapon_filter.hands`（any/one/two）与 `weapon_filter.skill_types`（10 词闭集逗号串）。
    ///
    /// 锁面（规格 §4.4 七例 + 兽武魂小片三例）：
    ///   ① hands=two 拒单手（战锤/长柄/戟只认 ItemType 14/22）；
    ///   ② skill_types=clubs 认单手锤 + 双手锤（clubs 只锁技能维，单双手由 hands 分支）；
    ///   ③ 三条件 AND（filter ∧ hands ∧ skill_types）；
    ///   ④ 全缺省 ⇒ 逐字节旧行为（IsAny + 与旧薄包装等价）；
    ///   ⑤ 徒手/无武器恒 false（Any 的「必须有武器」语义保持）；
    ///   ⑥ 旧枚举 × 2 手 × 无 skill_types 的等价表（新 Match 与旧 WeaponQualifies 逐格相等）；
    ///   ⑦ skill_types 非法词拒收（JSON 编译硬拒的同一单源）；
    ///   ⑧ **兽武魂小片**：显式 `unarmed` 才认徒手（Unarmed=11），不写/写别词仍拒；
    ///   ⑨ **兽武魂小片**：melee_only / bow_only 配 unarmed 恒 false（显式白名单不受徒手例外影响）；
    ///   ⑩ **兽武魂小片**：词表 10 词 + 词→位映射 1&lt;&lt;11 + JSON 往返。
    /// </summary>
    public sealed class SkillWeaponFilterTests
    {
        private static WeaponFilterSpec Spec(SkillDefWeaponFilter kind, SkillWeaponHands hands, string skillTypes)
        {
            return SkillWeaponFilterRules.Resolve(new SkillDefWeaponFilterV3
            {
                Filter = kind,
                Hands = hands,
                SkillTypes = skillTypes
            });
        }

        [Fact]
        public void Hands_Two_RejectsOneHanded()
        {
            var spec = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Two, "");
            int clubs = 3;
            // 双手近战（战锤/长柄斧/戟：ItemType 14 或 22）放行
            Assert.True(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            Assert.True(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeTwoHandedWeaponLeft));
            // 单手剑/锤（ItemType 3 / 火把 15）命中不携带
            Assert.False(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(spec, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
        }

        [Fact]
        public void SkillTypes_Clubs_AcceptsBothHammers()
        {
            var spec = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Any, "clubs");
            int clubs = 3;
            // clubs 只锁「锤类技能」：单手锤（ItemType 3）+ 双手锤（ItemType 14）都认
            Assert.True(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.True(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            // 剑/斧技能不认
            Assert.False(SkillWeaponFilterRules.Match(spec, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(spec, 7, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
        }

        [Fact]
        public void AndSemantics_ThreeConditions()
        {
            var spec = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Two, "clubs");
            int clubs = 3;
            // filter ∧ hands ∧ skill_types 三条件同时成立才携带
            Assert.True(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(spec, clubs, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));   // hands 门
            Assert.False(SkillWeaponFilterRules.Match(spec, 7, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));       // skill_types 门
            Assert.False(SkillWeaponFilterRules.Match(spec, 8, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));       // kind 门（弓不是近战）

            // filter=melee_only + skill_types=bows 恒 false（kind 门先拦，不用到 skill_types）
            var contradiction = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Any, "bows");
            Assert.False(SkillWeaponFilterRules.Match(contradiction, 8, 0));
        }

        [Fact]
        public void Unconfigured_SameAsAny()
        {
            var spec = SkillWeaponFilterRules.Resolve(null);
            Assert.True(spec.IsAny);
            Assert.False(spec.HasHands);
            Assert.False(spec.HasSkillTypes);
            // 旧行为：有武器即合格（排除 None/Unarmed）
            Assert.True(SkillWeaponFilterRules.Match(spec, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.True(SkillWeaponFilterRules.Match(spec, 8, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            Assert.True(SkillWeaponFilterRules.Match(spec, 5, 0));   // 技能=长矛但 itemType 未知也不拦（无 hands 门）
        }

        [Fact]
        public void Unarmed_RejectedForHandsAny()
        {
            var spec = SkillWeaponFilterRules.Resolve(null);
            // Any 的「必须有武器」语义保持：徒手（Unarmed=11）/无武器技能（None=0）不算「有武器的一击」
            Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed, 0));
            Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillNone, 0));
            // 徒手但手持单手武器（技能仍是 Unarmed 的怪异输入）也拒——kind 门看技能维
            Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed,
                SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
        }

        [Fact]
        public void Resolve_LegacyEnum_Equivalence()
        {
            // 穷举 3 enum × 技能维 × itemType（无 hands / 无 skill_types 时）：
            // 新 Match(LegacySpec(kind)) 与旧薄包装 WeaponQualifies(kind) 必须逐格相等。
            SkillDefWeaponFilter[] kinds =
            {
                SkillDefWeaponFilter.Any, SkillDefWeaponFilter.BowOnly, SkillDefWeaponFilter.MeleeOnly
            };
            int[] skills = { 0, 1, 2, 3, 4, 5, 7, 8, 11, 12, 14 };
            int[] itemTypes = { 0, 3, 14 };
            foreach (var kind in kinds)
            {
                foreach (int skill in skills)
                {
                    foreach (int itemType in itemTypes)
                    {
                        bool legacy = SkillEmpowerRules.WeaponQualifies(kind, skill);
                        bool modern = SkillWeaponFilterRules.Match(SkillWeaponFilterRules.LegacySpec(kind), skill, itemType);
                        Assert.True(legacy == modern,
                            "等价表漂移：kind=" + kind + " skill=" + skill + " itemType=" + itemType
                            + " legacy=" + legacy + " modern=" + modern);
                    }
                }
            }
        }

        [Fact]
        public void ParseSkillTypes_RejectsUnknown()
        {
            int mask;
            string error;
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("swords, axes", out mask, out error));
            Assert.Equal((1 << 1) | (1 << 7), mask);
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("  clubs , crossbows ", out mask, out error));
            Assert.Equal((1 << 3) | (1 << 14), mask);
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("", out mask, out error));
            Assert.Equal(0, mask);

            Assert.False(SkillWeaponFilterRules.TryParseSkillTypes("swords,nope", out mask, out error));
            Assert.NotNull(error);
            // 兽武魂小片：unarmed 已入闭集（词表 9 → 10），旧「拒收」基线随之翻牌
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes("unarmed", out mask, out error));
            Assert.Equal(1 << 11, mask);
            Assert.Null(error);
            Assert.False(SkillWeaponFilterRules.TryParseSkillTypes("elemental_magic", out mask, out error));
            Assert.False(SkillWeaponFilterRules.TryParseSkillTypes("claw", out mask, out error));
        }

        // ============================================================================================
        // 兽武魂赋能前置小片：skill_types 新增 unarmed（徒手/爪击）
        // ============================================================================================

        [Fact]
        public void SkillTypes_Unarmed_MatchesUnarmedHits()
        {
            // 兽武魂爪击：player.m_unarmedWeapon ⇒ hit.m_skill = Unarmed(11)（无装备武器 ⇒ itemType=0）。
            // 唯一能命中的写法 = filter 缺省/any + skill_types 显式写 unarmed。
            var spec = Spec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, "unarmed");
            Assert.True(spec.HasSkillTypes);
            Assert.True(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed, 0));
            // hands 门仍独立：写了 one/two 就按 itemType 判（徒手常驻 itemType=0 ⇒ 写 hands 会自己把徒手拦住）
            Assert.True(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed,
                SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            // skill_types 门反向：显式 unarmed 不放行武器技能
            Assert.False(SkillWeaponFilterRules.Match(spec, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(spec, 3, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            // None(0)：无技能来源（环境伤害等），unarmed 词不含 none ⇒ 恒拒
            Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillNone, 0));
        }

        [Fact]
        public void SkillTypes_WithoutUnarmed_StillRejectsUnarmed()
        {
            // 不写 unarmed（含缺省空串 / 只写武器词）⇒ 徒手恒 false：旧 Any「必须有武器」语义不动

            foreach (string types in new[] { "", "swords", "swords,clubs,pickaxes", "bows,crossbows" })
            {
                var spec = Spec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, types);
                Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed, 0));
                Assert.False(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed,
                    SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            }

            // 混合表：clubs + unarmed 两词都认，其余仍拒（词内集合语义而不是「有 unarmed 就全放行」）
            var mixed = Spec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, "clubs,unarmed");
            Assert.True(SkillWeaponFilterRules.Match(mixed, 3, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.True(SkillWeaponFilterRules.Match(mixed, SkillEmpowerRules.WeaponSkillUnarmed, 0));
            Assert.False(SkillWeaponFilterRules.Match(mixed, 1, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(mixed, 7, SkillWeaponFilterRules.ItemTypeTwoHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(mixed, SkillEmpowerRules.WeaponSkillNone, 0));
        }

        [Fact]
        public void Unarmed_UnderMeleeOrBowKind_StillDead()
        {
            // melee_only / bow_only 是显式白名单：unarmed 不在其中 ⇒ 配了恒不触发
            // （lint 红 weapon_filter_contradiction 用同一个 KindAllows 判据，见 SkillDefV3LintTests）。
            var meleeUnarmed = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Any, "unarmed");
            var bowUnarmed = Spec(SkillDefWeaponFilter.BowOnly, SkillWeaponHands.Any, "unarmed");
            Assert.False(SkillWeaponFilterRules.Match(meleeUnarmed, SkillEmpowerRules.WeaponSkillUnarmed, 0));
            Assert.False(SkillWeaponFilterRules.Match(bowUnarmed, SkillEmpowerRules.WeaponSkillUnarmed, 0));

            // 混合表：近战词照旧、徒手仍被 kind 门拦住（两门都要求）
            var meleeMixed = Spec(SkillDefWeaponFilter.MeleeOnly, SkillWeaponHands.Any, "clubs,unarmed");
            Assert.True(SkillWeaponFilterRules.Match(meleeMixed, 3, SkillWeaponFilterRules.ItemTypeOneHandedWeapon));
            Assert.False(SkillWeaponFilterRules.Match(meleeMixed, SkillEmpowerRules.WeaponSkillUnarmed, 0));

            // 旧三态薄包装（mask=0）逐字未变：Any 仍不算徒手「有武器」
            Assert.False(SkillEmpowerRules.WeaponQualifies(SkillDefWeaponFilter.Any, SkillEmpowerRules.WeaponSkillUnarmed));
            Assert.True(SkillEmpowerRules.WeaponQualifies(SkillDefWeaponFilter.Any, 3));

            // KindAllows 与 Match 同源（lint 拿的就是这份）
            Assert.False(SkillWeaponFilterRules.KindAllows(SkillDefWeaponFilter.MeleeOnly, 1 << 11, 11));
            Assert.True(SkillWeaponFilterRules.KindAllows(SkillDefWeaponFilter.Any, 1 << 11, 11));
            Assert.False(SkillWeaponFilterRules.KindAllows(SkillDefWeaponFilter.Any, 0, 11));
            Assert.False(SkillWeaponFilterRules.KindAllows(SkillDefWeaponFilter.Any, 1 << 11, 0));
        }

        [Fact]
        public void SkillTypeWordTable_Is10WordsWithUnarmedBit11()
        {
            // 词表基线：10 词（旧 9 词顺序不变，unarmed 追加在尾）
            Assert.Equal(10, SkillWeaponFilterRules.SkillTypeNames.Count);
            Assert.Equal(new[] { "swords", "knives", "clubs", "polearms", "spears", "axes", "pickaxes", "bows", "crossbows", "unarmed" },
                SkillWeaponFilterRules.SkillTypeNames);

            // 每个词都能映射到一个 SkillType 值，且 unarmed = 11
            foreach (string word in SkillWeaponFilterRules.SkillTypeNames)
            {
                int skillType;
                Assert.True(SkillWeaponFilterRules.TryMapSkillType(word, out skillType), word);
            }
            int unarmed;
            Assert.True(SkillWeaponFilterRules.TryMapSkillType("UNARMED", out unarmed));   // 宽容口径：大小写不敏感
            Assert.Equal(SkillEmpowerRules.WeaponSkillUnarmed, unarmed);
            Assert.Equal(11, unarmed);

            int mask; string error;
            Assert.True(SkillWeaponFilterRules.TryParseSkillTypes(" swords , unarmed ", out mask, out error));
            Assert.Equal((1 << 1) | (1 << 11), mask);
        }

        [Fact]
        public void WeaponFilterJson_Unarmed_RoundTrip()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "B01_A01a",
                WuhunId = "B01",
                School = "敏攻",
                Name = "撕咬",
                WeaponFilter = new SkillDefWeaponFilterV3
                {
                    Filter = SkillDefWeaponFilter.Any,
                    SkillTypes = "unarmed"
                }
            };

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"skill_types\":\"unarmed\"", json.Replace(" ", ""));

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.WeaponFilter);
            Assert.Equal("unarmed", back.WeaponFilter.SkillTypes);

            // 读侧硬拒（T6）：伪造的非词表词仍被拒
            string bad = json.Replace("\"skill_types\": \"unarmed\"", "\"skill_types\": \"claw\"")
                              .Replace("\"skill_types\":\"unarmed\"", "\"skill_types\":\"claw\"");
            Assert.False(SkillDefV3Json.TryDeserialize(bad, out back, out error));
            Assert.NotNull(error);
        }
    }
}
