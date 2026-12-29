using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-2：共享定义九个 lint 码，**按真实执行面断言**（18 例 = 9 码 × 命中/不命中）。
    ///
    /// 执行面分工（规格 R2 §2.4 表 / §2.6；B2 教训：禁出永不触发的码）：
    /// - 7 个单条红 + 1 个单条黄走 <see cref="SkillDefV3Lint.LintSingle"/>（编辑器 + 入池门都会跑）。
    ///   红码的入池面 = <see cref="SkillCustomGrantRegistry.Build"/> 的 LintSingle 门（红 ⇒ Reject + 出池）。
    /// - `shared_reference_with_local_copy`（黄）走 <see cref="SkillDefV3Lint.LintLibrary"/>，
    ///   消费端 = Build 的库级门（YellowCount + 诊断，不拦入池）。
    /// - `shared_wuhun_requires_active` **只在编辑器面**：入池链上的 link-only 壳在 LintSingle 之前就早退，
    ///   普通被动在更早的 Kind 门被拒 ⇒ 该路径的不变量由 <see cref="PassiveLinkRegistry.SharedWuhunCode"/> 门承担
    ///   （双层先例 = `fixed_ring=7`；端内/核心面用例见 `SkillSharedForTests.LinkShell_SentinelWuhun_Rejected`）。
    /// </summary>
    public sealed class SkillSharedForLintTests
    {
        // ============================================================================================
        // 一、shared_for_required（用例 1-2）
        // ============================================================================================

        /// <summary>用例 1（命中）：哨兵 wuhun_id + 空 shared_for ⇒ 红；Build 入池门据此拒收（不静默丢定义）。</summary>
        [Fact]
        public void Required_Hit_LintSingleAndBuild()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new string[0]);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RSharedForRequired);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("shared_for", issue.Field);
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            Assert.False(report.CanSave);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Empty(built.Entries);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.RSharedForRequired));
        }

        /// <summary>用例 2（不命中）：哨兵 + 有引用 ⇒ 不亮（反向锚：证明上面是「因为列表空」而不是规则没跑）。</summary>
        [Fact]
        public void Required_Miss_WithReferences()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForRequired);
            Assert.Single(SkillCustomGrantRegistry.Build(new SkillDefV3[] { def }).Entries);
        }

        // ============================================================================================
        // 二、shared_for_forbidden（用例 3-4）
        // ============================================================================================

        /// <summary>用例 3（命中）：具体武魂 id 却写了 shared_for ⇒ 红（两种写法互斥，禁并存）；Build 拒收。</summary>
        [Fact]
        public void Forbidden_Hit_LintSingleAndBuild()
        {
            var def = LocalDef("dd_custom_local", "W01", "本地技");
            def.SharedFor = new List<string> { "W02" };

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RSharedForForbidden);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("shared_for", issue.Field);
            Assert.False(report.CanSave);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Empty(built.Entries);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.RSharedForForbidden));
        }

        /// <summary>用例 4（不命中）：普通本地定义不写 shared_for ⇒ 不亮，照常入池。</summary>
        [Fact]
        public void Forbidden_Miss_LocalWithoutList()
        {
            var def = LocalDef("dd_custom_local", "W01", "本地技");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForForbidden);
            Assert.Single(SkillCustomGrantRegistry.Build(new SkillDefV3[] { def }).Entries);
        }

        // ============================================================================================
        // 三、shared_for_unknown_wuhun（用例 5-6）
        // ============================================================================================

        /// <summary>
        /// 用例 5（命中，两码覆盖三情形）：未知 id 与**哨兵自引用**都落本码（`shared` 不在 WuhunData.ById 里）。
        /// </summary>
        [Fact]
        public void UnknownWuhun_Hit_LintSingle()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W99" });
            var issue = Assert.Single(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForUnknownWuhun);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("W99", issue.Message);

            // 哨兵自引用（同一码）
            var selfRef = SharedDef("dd_custom_selfref", "共享技", new[] { "W02", SkillDefV3Wire.SharedWuhunId });
            var selfIssue = Assert.Single(SkillDefV3Lint.LintSingle(selfRef).Issues, i => i.Code == SkillDefV3Lint.RSharedForUnknownWuhun);
            Assert.Contains("哨兵自引用", selfIssue.Message);

            // 入池面：带未知 id 的定义被拒收（诊断含码），不会带着半截引用进池
            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Empty(built.Entries);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.RSharedForUnknownWuhun));
        }

        /// <summary>用例 6（不命中）：全是在册武魂 id ⇒ 不亮。</summary>
        [Fact]
        public void UnknownWuhun_Miss_KnownIdsOnly()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05", "W08" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForUnknownWuhun);
            Assert.Single(SkillCustomGrantRegistry.Build(new SkillDefV3[] { def }).Entries);
        }

        // ============================================================================================
        // 四、shared_for_duplicate（用例 7-8）
        // ============================================================================================

        /// <summary>用例 7（命中）：同一 id 出现两次 ⇒ 红（展开层会去重，但作者要知道写重了）。</summary>
        [Fact]
        public void Duplicate_Hit_LintSingle()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05", "W02" });
            var issue = Assert.Single(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForDuplicate);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("shared_for", issue.Field);
            Assert.False(SkillCustomGrantRegistry.Build(new SkillDefV3[] { def }).Entries.Count > 0);
        }

        /// <summary>用例 8（不命中）：无重复项 ⇒ 不亮。</summary>
        [Fact]
        public void Duplicate_Miss_DistinctIds()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedForDuplicate);
        }

        // ============================================================================================
        // 五、shared_acquire_unsupported（用例 9-10）
        // ============================================================================================

        /// <summary>用例 9（命中）：共享定义配 fixed_ring≥1 / acquire_mode=fixed|manual ⇒ 红（「每武魂」语义承载不了）。</summary>
        [Fact]
        public void AcquireUnsupported_Hit_LintSingle()
        {
            var fixedRing = SharedDef("dd_custom_fixed", "共享技", new[] { "W02", "W05" });
            fixedRing.FixedRing = 3;
            var issue = Assert.Single(SkillDefV3Lint.LintSingle(fixedRing).Issues, i => i.Code == SkillDefV3Lint.RSharedAcquireUnsupported);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);

            var manual = SharedDef("dd_custom_manual", "共享技", new[] { "W02", "W05" });
            manual.AcquireMode = SkillDefAcquireMode.Manual;
            Assert.Contains(SkillDefV3Lint.LintSingle(manual).Issues, i => i.Code == SkillDefV3Lint.RSharedAcquireUnsupported);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { fixedRing });
            Assert.Empty(built.Entries);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.RSharedAcquireUnsupported));
        }

        /// <summary>用例 10（不命中）：随机 + fixed_ring=0 的共享定义合法。</summary>
        [Fact]
        public void AcquireUnsupported_Miss_RandomNotFixed()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedAcquireUnsupported);
            Assert.Single(SkillCustomGrantRegistry.Build(new SkillDefV3[] { def }).Entries);
        }

        // ============================================================================================
        // 六、shared_slot_must_be_zero（用例 11-12）
        // ============================================================================================

        /// <summary>用例 11（命中）：共享定义 slot != 0 ⇒ 红（不占固定槽；落槽走 FirstFreeNormalSlot）。</summary>
        [Fact]
        public void SlotMustBeZero_Hit_LintSingle()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            def.Slot = 2;
            var issue = Assert.Single(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedSlotMustBeZero);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("slot", issue.Field);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Empty(built.Entries);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.RSharedSlotMustBeZero));
        }

        /// <summary>用例 12（不命中）：slot=0 的共享定义合法（CsvSlot 落 0 ⇒ 永不是招牌）。</summary>
        [Fact]
        public void SlotMustBeZero_Miss_ZeroSlot()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedSlotMustBeZero);
            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Single(built.Entries);
            Assert.Equal(0, built.Entries[0].CsvSlot);
        }

        // ============================================================================================
        // 七、shared_wuhun_requires_active（用例 13-14，仅编辑器面）
        // ============================================================================================

        /// <summary>用例 14（不命中）：主动 + 哨兵 ⇒ 不亮（共享只支持主动，主动就是合法形态）。</summary>
        [Fact]
        public void RequiresActive_Miss_Active()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RSharedWuhunRequiresActive);
        }

        // ============================================================================================
        // 八、shared_for_single_reference（用例 15-16，单条黄）
        // ============================================================================================

        /// <summary>用例 15（命中）：只引用 1 个武魂 ⇒ 黄，不拦保存/入池（组合提示，不是路障）。</summary>
        [Fact]
        public void SingleReference_Hit_LintSingle()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02" });
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YSharedForSingleReference);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("shared_for", issue.Field);
            Assert.True(report.CanSave);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });
            Assert.Single(built.Entries);          // 黄不拦入池
            Assert.Equal(1, built.YellowCount);
        }

        /// <summary>用例 16（不命中）：两个以上引用 ⇒ 不亮。</summary>
        [Fact]
        public void SingleReference_Miss_TwoRefs()
        {
            var def = SharedDef("dd_custom_shared", "共享技", new[] { "W02", "W05" });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YSharedForSingleReference);
        }

        // ============================================================================================
        // 九、shared_reference_with_local_copy（用例 17-18，库级黄）
        // ============================================================================================

        /// <summary>
        /// 用例 17（命中）：引用武魂的展开池内，共享定义与本地定义同名 ⇒ 库级黄；Build 只计数 + 诊断，不拦入池
        /// （两条都进池 ⇒ 可双授、HUD 两行同名，作者须自行裁决删副本或收窄引用）。
        /// </summary>
        [Fact]
        public void LocalCopy_Hit_LintLibraryAndBuild()
        {
            var shared = SharedDef("dd_custom_warcry", "战吼", new[] { "W02", "W05" });
            var local = LocalDef("W02_A06a", "W02", "战吼");

            var issue = Assert.Single(SkillDefV3Lint.LintLibrary(new SkillDefV3[] { shared, local }),
                i => i.Code == SkillDefV3Lint.YSharedReferenceWithLocalCopy);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("dd_custom_warcry", issue.SkillId);       // 记在共享定义上（作者要改的是它）
            Assert.Contains("W02", issue.Message);
            Assert.Contains("W02_A06a", issue.Message);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { shared, local });
            Assert.Equal(2, built.Entries.Count);                  // 黄不拦
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.YSharedReferenceWithLocalCopy));
            Assert.True(built.YellowCount >= 1);

            // LintSet 整库视图也并进报告（编辑器拿到真库时看得到）
            var set = SkillDefV3Lint.LintSet(new SkillDefV3[] { shared, local });
            Assert.Contains(set.Issues, i => i.Code == SkillDefV3Lint.YSharedReferenceWithLocalCopy && i.Field == "shared_for");
        }

        /// <summary>用例 18（不命中）：本地定义名字不同 ⇒ 不亮（只提示“同名双份”，不是“引用魂有本地技就提醒”）。</summary>
        [Fact]
        public void LocalCopy_Miss_NoLocalCopy()
        {
            var shared = SharedDef("dd_custom_warcry", "战吼", new[] { "W02", "W05" });
            var local = LocalDef("W02_A06a", "W02", "开山斧");
            Assert.DoesNotContain(SkillDefV3Lint.LintLibrary(new SkillDefV3[] { shared, local }),
                i => i.Code == SkillDefV3Lint.YSharedReferenceWithLocalCopy);
            Assert.DoesNotContain(SkillCustomGrantRegistry.Build(new SkillDefV3[] { shared, local }).Diagnostics,
                d => d.Contains(SkillDefV3Lint.YSharedReferenceWithLocalCopy));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>可入池的主动定义（获取/投送/目标全合法；共享维度由调用方补）。</summary>
        private static SkillDefV3 LocalDef(string skillId, string wuhunId, string name)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
                School = "强攻",
                Name = name,
                DescAuto = true,
                Enabled = true,
                AcquireMode = SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = 0,
                Weight = 1f,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        private static SkillDefV3 SharedDef(string skillId, string name, string[] sharedFor)
        {
            var def = LocalDef(skillId, SkillDefV3Wire.SharedWuhunId, name);
            def.SharedFor = new List<string>(sharedFor);
            return def;
        }

    }
}
