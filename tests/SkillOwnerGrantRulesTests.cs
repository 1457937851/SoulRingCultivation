using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// D26（2026-12-17）：自定义技能「仅自己拿」（owner-only grant）纯核心规则 xUnit 锁。
    ///
    /// 锁面：
    ///   ① <see cref="SkillOwnerGrantRules.IsGrantable"/>：owner 空恒可授 / 同 owner 可授 / 不同 owner 拒 / 本地身份空 fail-closed；
    ///   ② <see cref="SkillOwnerGrantRules.FilterForOwner"/>：过滤不删定义本体、不改输入列表；同环「自己的必定技」压过同环老共享必定技只对该玩家生效；
    ///   ③ 池条目 owner 传递：主动/被动条目 + CloneForWuhun + 基线条目 owner 空；
    ///   ④ 注册表同环必定技按 owner 分域（TryReserveFixedRing）：不同 owner 同环双收 / 同 owner 第二条拒 / 老空 owner 同环仍只收第一条；
    ///   ⑤ LintIdentityConflicts 同环键同口径（不同 owner 不红 / 同 owner 红 / 空 owner 红）。
    /// </summary>
    public sealed class SkillOwnerGrantRulesTests
    {
        // ============================================================================================
        // 一、IsGrantable
        // ============================================================================================

        [Fact]
        public void IsGrantable_LegacyEmptyOwner_AlwaysGrantable()
        {
            Assert.True(SkillOwnerGrantRules.IsGrantable("", ""));
            Assert.True(SkillOwnerGrantRules.IsGrantable("", "1001"));
            Assert.True(SkillOwnerGrantRules.IsGrantable(null, "1001"));
            Assert.True(SkillOwnerGrantRules.IsGrantable("", null));
        }

        [Fact]
        public void IsGrantable_OwnedOnlyBySameOwner()
        {
            Assert.True(SkillOwnerGrantRules.IsGrantable("1001", "1001"));
            Assert.False(SkillOwnerGrantRules.IsGrantable("1001", "2002"));
            Assert.False(SkillOwnerGrantRules.IsGrantable("1001", ""));
            Assert.False(SkillOwnerGrantRules.IsGrantable("1001", null));
        }

        // ============================================================================================
        // 二、FilterForOwner
        // ============================================================================================

        private static SkillGrantEntry Entry(string id, string wuhun, int fixedRing, string owner, string type = "active")
        {
            return SkillGrantEntry.FromFields(id, wuhun, type, "强攻", id, 0, 1, fixedRing, 1f, 0, "", null, owner);
        }

        [Fact]
        public void FilterForOwner_KeepsOwnAndLegacy_DropsOthers()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("legacy_random", "W01", 0, ""),
                Entry("mine_random", "W01", 0, "1001"),
                Entry("other_random", "W01", 0, "2002"),
                Entry("mine_fixed", "W01", 1, "1001"),
                Entry("other_fixed", "W01", 2, "2002"),
                Entry("legacy_fixed_other_ring", "W01", 3, ""),
            };
            List<SkillGrantEntry> mine = SkillOwnerGrantRules.FilterForOwner(pool, "1001");
            Assert.Equal(new[] { "legacy_random", "mine_random", "mine_fixed", "legacy_fixed_other_ring" },
                mine.Select(e => e.SkillId).ToArray());

            // 另一角色看自己池：自己的带 owner 保留，别人的剔除，老共享照旧
            List<SkillGrantEntry> other = SkillOwnerGrantRules.FilterForOwner(pool, "2002");
            Assert.Equal(new[] { "legacy_random", "other_random", "other_fixed", "legacy_fixed_other_ring" },
                other.Select(e => e.SkillId).ToArray());

            // 不改输入列表、不回传同一实例
            Assert.Equal(6, pool.Count);
            Assert.NotSame(pool, mine);
        }

        [Fact]
        public void FilterForOwner_LocalIdentityMissing_FailClosed_OnlyLegacySurvives()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("legacy", "W01", 0, ""),
                Entry("owned", "W01", 0, "1001"),
                Entry("legacy_fixed", "W01", 1, ""),
            };
            List<SkillGrantEntry> filtered = SkillOwnerGrantRules.FilterForOwner(pool, "");
            Assert.Equal(new[] { "legacy", "legacy_fixed" }, filtered.Select(e => e.SkillId).ToArray());
            Assert.Equal(new[] { "legacy", "legacy_fixed" }, SkillOwnerGrantRules.FilterForOwner(pool, null).Select(e => e.SkillId).ToArray());
        }

        [Fact]
        public void FilterForOwner_OwnFixedBeatsLegacySharedSameRing_OnlyForThatOwner()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("legacy_fixed_1", "W01", 1, ""),
                Entry("mine_fixed_1", "W01", 1, "1001"),
                Entry("legacy_fixed_2", "W01", 2, ""),
                Entry("mine_fixed_2_other_wuhun", "W02", 2, "1001"),
            };
            // 1001：W01 第 1 环有自己的必定 ⇒ 只剔同环的 legacy_fixed_1；W01 第 2 环无自己的 ⇒ 老共享保留
            List<SkillGrantEntry> mine = SkillOwnerGrantRules.FilterForOwner(pool, "1001");
            Assert.Equal(new[] { "mine_fixed_1", "legacy_fixed_2", "mine_fixed_2_other_wuhun" },
                mine.Select(e => e.SkillId).ToArray());

            // 2002 无自己的同环必定技 ⇒ 两条老共享照样拿（剔掉 1001 的）
            List<SkillGrantEntry> other = SkillOwnerGrantRules.FilterForOwner(pool, "2002");
            Assert.Equal(new[] { "legacy_fixed_1", "legacy_fixed_2" },
                other.Select(e => e.SkillId).ToArray());
        }

        [Fact]
        public void FilterForOwner_NullOrEmptyPool_ReturnsEmpty()
        {
            Assert.Empty(SkillOwnerGrantRules.FilterForOwner(null, "1001"));
            Assert.Empty(SkillOwnerGrantRules.FilterForOwner(new List<SkillGrantEntry>(), "1001"));
        }

        // ============================================================================================
        // 三、池条目 owner 传递 + 基线条目恒空
        // ============================================================================================

        private static SkillDefV3 ActiveDef(string skillId, string owner, int fixedRing = 0)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技",
                DescAuto = true,
                Enabled = true,
                AcquireMode = fixedRing >= 1 ? SkillDefAcquireMode.Fixed : SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = fixedRing,
                Weight = 1f,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
                OwnerId = owner
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static SkillDefV3 PassiveDef(string skillId, string owner)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = skillId,
                WuhunId = "W11",
                Slot = 0,
                Name = "测试被动",
                DisplayDesc = "测试用被动",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f,
                PassiveIcd = 0f,
                MinRing = 1,
                Weight = 1f,
                OwnerId = owner
            };
            def.PassiveEffects["hp_regen"] = "2";
            return def;
        }

        [Fact]
        public void FromFields_DefaultOwnerIsEmpty_BaselineUnaffected()
        {
            SkillGrantEntry entry = SkillGrantEntry.FromFields("W01_A01", "W01", "active", "强攻", "技", 1, 1, 0, 1f, 0);
            Assert.Equal("", entry.OwnerId);
            SkillGrantEntry explicitEmpty = SkillGrantEntry.FromFields("W01_A01", "W01", "active", "强攻", "技", 1, 1, 0, 1f, 0, "", null, null);
            Assert.Equal("", explicitEmpty.OwnerId);
        }

        [Fact]
        public void CloneForWuhun_CarriesOwner()
        {
            SkillGrantEntry shared = Entry("dd_custom_shared", "shared", 0, "1001");
            shared.SharedFor = new List<string> { "W02" };
            SkillGrantEntry copy = shared.CloneForWuhun("W02");
            Assert.Equal("W02", copy.WuhunId);
            Assert.Equal("1001", copy.OwnerId);
        }

        [Fact]
        public void Registry_OwnerId_CarriedToActiveAndPassiveEntries()
        {
            SkillDefV3 active = ActiveDef("dd_custom_owner_a1", "1001", 1);
            SkillDefV3 passive = PassiveDef("dd_custom_owner_p1", "1001");
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { active, passive });
            SkillGrantEntry activeEntry = Assert.Single(built.Entries);
            Assert.Equal("1001", activeEntry.OwnerId);
            SkillGrantEntry passiveEntry = Assert.Single(built.PassiveEntries);
            Assert.Equal("1001", passiveEntry.OwnerId);
        }

        [Fact]
        public void Registry_SameRing_DifferentOwners_BothAccepted()
        {
            var a = ActiveDef("dd_custom_same_a", "1001", 2);
            var b = ActiveDef("dd_custom_same_b", "2002", 2);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { a, b });
            Assert.Equal(2, built.Entries.Count);
            Assert.Empty(built.Diagnostics);
            Assert.Equal(new[] { "1001", "2002" }, built.Entries.Select(e => e.OwnerId).ToArray());
        }

        [Fact]
        public void Registry_SameRing_SameOwner_SecondRejected()
        {
            var a = ActiveDef("dd_custom_same_o1", "1001", 2);
            var b = ActiveDef("dd_custom_same_o2", "1001", 2);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { a, b });
            Assert.Single(built.Entries);
            Assert.Equal("dd_custom_same_o1", built.Entries[0].SkillId);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains("同环只收 1 个", built.Diagnostics[0]);
        }

        [Fact]
        public void Registry_SameRing_LegacyEmptyOwners_StillOnlyFirst()
        {
            var a = ActiveDef("dd_custom_same_l1", "", 2);
            var b = ActiveDef("dd_custom_same_l2", "", 2);
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { a, b });
            Assert.Single(built.Entries);
            Assert.Equal("dd_custom_same_l1", built.Entries[0].SkillId);
            Assert.Equal(1, built.SkippedCount);
        }

        // ============================================================================================
        // 四、LintIdentityConflicts 同环键同口径（与 TryReserveFixedRing 同域）
        // ============================================================================================

        [Fact]
        public void LintIdentityConflicts_DifferentOwnersSameRing_NoDuplicateFixed()
        {
            var a = ActiveDef("dd_custom_lint_a", "1001", 3);
            var b = ActiveDef("dd_custom_lint_b", "2002", 3);
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintIdentityConflicts(new[] { a, b });
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed);
        }

        [Fact]
        public void LintIdentityConflicts_SameOwnerSameRing_StillRed()
        {
            var a = ActiveDef("dd_custom_lint_c", "1001", 3);
            var b = ActiveDef("dd_custom_lint_d", "1001", 3);
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintIdentityConflicts(new[] { a, b });
            SkillLibraryIssue hit = Assert.Single(issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed);
            Assert.Equal("dd_custom_lint_d", hit.SkillId);
            Assert.Equal(SkillDefLintSeverity.Red, hit.Severity);
        }

        [Fact]
        public void LintIdentityConflicts_LegacyEmptyOwnersSameRing_StillRed()
        {
            var a = ActiveDef("dd_custom_lint_e", "", 3);
            var b = ActiveDef("dd_custom_lint_f", "", 3);
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintIdentityConflicts(new[] { a, b });
            Assert.Single(issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed);
        }
    }
}
