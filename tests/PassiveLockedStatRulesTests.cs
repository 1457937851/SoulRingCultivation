using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // C 平衡批 C2（2026-12-14）· 被动「下一击加成」暂锁（面板级只读）
    //
    // 为什么这是**面板级**锁而不是 lint 码（spec-c-balance §3.2.2）：
    //   内置库对 1082 条跑全量 lint；新黄码 ⇒ 内置黄 132→133；新红码 ⇒ W04_P06a 被整条拒载。
    //   ⇒ 锁只落在「下拉可达性 + 存量行只读」这一层，费率/帽/积分/存档格式全不动。
    //
    // 本类是纯 Core 面锁（面板渲染在宿主层，只能做 token 锁，判据在此被逐条钉住）：
    //   ① 暂锁名单单源；② 与「退役」名单语义分离；③ 词表本体仍 35 键；
    //   ④ 复制提示会带出「暂锁」人话（防玩家以为复制丢了东西）。
    // ============================================================================================
    public sealed class PassiveLockedStatRulesTests
    {
        [Fact]
        public void LockedWires_SingleSource_IsNextAttackPctOnly()
        {
            Assert.Single(PassiveLockedStatRules.LockedPassiveStatWires);
            Assert.Equal("next_attack_pct", PassiveLockedStatRules.LockedPassiveStatWires[0]);
            Assert.True(PassiveLockedStatRules.IsLockedStatWire("next_attack_pct"));
            Assert.False(PassiveLockedStatRules.IsLockedStatWire("damage_pct"));
            Assert.False(PassiveLockedStatRules.IsLockedStatWire(""));
            Assert.False(PassiveLockedStatRules.IsLockedStatWire(null));
        }

        [Fact]
        public void RetiredAndLocked_AreDifferentSets()
        {
            // 退役（counter_attack）＝永不开放、主动面；暂锁（next_attack_pct）＝将来开放、被动面。
            Assert.True(ForgeFieldMetaTable.IsStatDropdownRetired("counter_attack"));
            Assert.False(PassiveLockedStatRules.IsLockedStatWire("counter_attack"));
            Assert.False(ForgeFieldMetaTable.IsStatDropdownRetired("next_attack_pct"));
        }

        [Fact]
        public void VocabularyStillExposes35_OnlyDropdownIsNarrowed()
        {
            // 值域不动：35 键全部仍合法、仍计价、仍进导出词表（Localization hint「35 个效果键」也因此不改）。
            Assert.Equal(35, ForgeStatVocabulary.PassiveOptions().Count);
            Assert.Contains(ForgeStatVocabulary.PassiveOptions(), e => e.Wire == "next_attack_pct");
            // 下拉面收窄（34 且不含该键）由 ForgeFieldMetaTableTests 第 18 条断言（读导出枚举值，走真实元数据表）。
        }

        [Fact]
        public void CopyNotice_MentionsLockedRow_OnlyWhenPresent()
        {
            var withLocked = new SkillDefV3 { Kind = SkillDefKind.Passive };
            withLocked.PassiveEffects["next_attack_pct"] = "18";
            Assert.True(SkillForgeCopyAsCustom.HasLockedPassiveStat(withLocked));

            var without = new SkillDefV3 { Kind = SkillDefKind.Passive };
            without.PassiveEffects["damage_pct"] = "10";
            Assert.False(SkillForgeCopyAsCustom.HasLockedPassiveStat(without));
            Assert.False(SkillForgeCopyAsCustom.HasLockedPassiveStat(null));

            string plain = SkillForgeCopyAsCustom.CopySuccessNotice("dd_custom_x", false, false);
            string noted = SkillForgeCopyAsCustom.CopySuccessNotice("dd_custom_x", false, true);
            Assert.DoesNotContain("暂锁定", plain);
            Assert.Contains("暂锁定", noted);
            Assert.Contains("下一次攻击加成", noted);
            // 成功句不因追加而丢失（AppendLintNotice 的同一条纪律）
            Assert.Contains("已复制为 dd_custom_x", noted);
        }
    }
}
