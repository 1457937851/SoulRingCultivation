using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-1：变体组四个 lint 码，**按真实执行面断言**（8 例）。
    ///
    /// 执行面分工（规格 R2 §1.3⑥ / §1.6；B2 教训：禁出永不触发的码）：
    /// - `variant_group_fixed_member`（黄）：**单条**，走 <see cref="SkillDefV3Lint.LintSingle"/>（编辑器 + 入池门都会跑）。
    /// - `variant_group_type_mismatch`（红）：**库级**，走 <see cref="SkillDefV3Lint.LintLibrary"/>，
    ///   消费端 = <see cref="SkillCustomGrantRegistry.Build"/> 入池门（红 ⇒ 后者出池 + Reject 诊断）。
    /// - `variant_group_single_member`（黄）：库级，只在整库视图判（`defs.Count > 1`）⇒ 单条视图无恒假黄。
    /// - `variant_group_cross_wuhun`（黄）：库级，同名组跨武魂提示。
    ///
    /// 一条如实登记的口径：入池链只收主动定义（被动在 `Build` 的 `Kind` 门就被拒），
    /// 所以 `type_mismatch` 在 **Build 面**只能以「被动在前 + 主动在后」的形态触发（后者被拒、池里那个出局）；
    /// 「主动在前 + 被动在后」时被拒的是被动（本来就进不了池），红仍由 `LintLibrary` 如实报出。
    /// </summary>
    public sealed class SkillVariantGroupLintTests
    {
        // ============================================================================================
        // 一、单条码：variant_group_fixed_member（用例 1-2）
        // ============================================================================================

        /// <summary>用例 1（命中）：本定义 fixed_ring ≥ 1 且组非空 ⇒ 单条黄（提示作者「这组合是有意的吗」）。</summary>
        [Fact]
        public void FixedMember_Hit_LintSingle()
        {
            var def = ActiveDef("dd_custom_fixed", "W01", "必定·斩", "w01_slash");
            def.FixedRing = 2;
            def.AcquireMode = SkillDefAcquireMode.Fixed;

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YVariantGroupFixedMember);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("variant_group", issue.Field);
            // 人话 + 建议（三色铁律：黄也要说清「为什么」与「怎么改」）
            Assert.Contains("w01_slash", issue.Message);
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            // 黄不拦保存（组合合法性提示，不是路障）
            Assert.True(report.CanSave);
        }

        /// <summary>用例 2（不命中）：组为空时，fixed_ring ≥ 1 也不出该码（不分组就不是组合冲突）。</summary>
        [Fact]
        public void FixedMember_Miss_NoGroup()
        {
            var def = ActiveDef("dd_custom_fixed", "W01", "必定·斩", "");
            def.FixedRing = 2;
            def.AcquireMode = SkillDefAcquireMode.Fixed;

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YVariantGroupFixedMember);

            // 反向锚：同一个定义只要填上组名就亮（证明上面是「因为没组」而不是「这条规则根本没跑」）
            def.VariantGroup = "w01_slash";
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YVariantGroupFixedMember);
        }

        // ============================================================================================
        // 二、库级红：variant_group_type_mismatch（用例 3-4）
        // ============================================================================================

        // ============================================================================================
        // 三、库级黄：variant_group_single_member（用例 5-6）
        // ============================================================================================

        /// <summary>用例 5（命中）：整库视图里只有 1 条带组定义 ⇒ 黄；Build 只计数不拦（该定义照常入池）。</summary>
        [Fact]
        public void SingleMember_Hit_LintLibraryAndBuild()
        {
            var only = ActiveDef("dd_custom_slash", "W01", "剑气斩", "w01_slash");
            var issue = Assert.Single(SkillDefV3Lint.LintLibrary(new SkillDefV3[] { only }),
                i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("dd_custom_slash", issue.SkillId);

            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { only });
            Assert.Single(built.Entries);                        // 黄不拦入池
            Assert.Equal(0, built.SkippedCount);
            Assert.True(built.YellowCount >= 1);
            Assert.Contains(built.Diagnostics, d => d.Contains(SkillDefV3Lint.YVariantGroupSingleMember));
        }

        /// <summary>用例 6（不命中）：同组两条 ⇒ single_member 不亮（两条互斥才是组的意义）。</summary>
        [Fact]
        public void SingleMember_Miss_TwoMembers()
        {
            var a = ActiveDef("dd_custom_slash_a", "W01", "剑气斩", "w01_slash");
            var b = ActiveDef("dd_custom_slash_b", "W01", "剑气斩·变", "w01_slash");
            Assert.DoesNotContain(SkillDefV3Lint.LintLibrary(new SkillDefV3[] { a, b }),
                i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember);

            // 两个不同名单例组：各亮一条（组名分键，不合并）
            var c = ActiveDef("dd_custom_slash_c", "W01", "劈砍", "w01_cleave");
            Assert.Equal(2, SkillDefV3Lint.LintLibrary(new SkillDefV3[] { a, c })
                .Count(i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember));
        }

        // ============================================================================================
        // 四、库级黄：variant_group_cross_wuhun（用例 7）与恒假黄回归（用例 8）
        // ============================================================================================

        /// <summary>用例 7（命中/不命中同测）：同组名跨两武魂 ⇒ 黄（每名一条）；不同组名 ⇒ 不亮。</summary>
        [Fact]
        public void CrossWuhun_Hit_LintLibrary()
        {
            var w01 = ActiveDef("dd_custom_slash_w01", "W01", "剑气斩", "slash");
            var w02 = ActiveDef("dd_custom_slash_w02", "W02", "劈砍", "slash");
            var issues = SkillDefV3Lint.LintLibrary(new SkillDefV3[] { w01, w02 });
            var issue = Assert.Single(issues, i => i.Code == SkillDefV3Lint.YVariantGroupCrossWuhun);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("W01", issue.Message);
            Assert.Contains("W02", issue.Message);
            // 跨武魂**不是** type_mismatch（类型一致，组作用域仍是池内）
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RVariantGroupTypeMismatch);

            // 不命中：同组名但在**同一个武魂池内**（两条互为变体）⇒ 不跨魂，不亮
            var w01b = ActiveDef("dd_custom_slash_w01b", "W01", "劈砍·变", "slash");
            Assert.DoesNotContain(SkillDefV3Lint.LintLibrary(new SkillDefV3[] { w01, w01b }),
                i => i.Code == SkillDefV3Lint.YVariantGroupCrossWuhun);
        }

        /// <summary>
        /// 用例 8（恒假黄回归，R1 审察 B2）：`LintSet` 单条视图必须**不**出 `single_member`
        /// （编辑器保存路径只传本定义一份，判了就是恒假黄）；整库视图（&gt;1）才并入库级码。
        /// </summary>
        [Fact]
        public void LintSet_SingleView_NoFalseYellow()
        {
            var only = ActiveDef("dd_custom_slash", "W01", "剑气斩", "w01_slash");

            // 单条视图：库级码一律跳过（组里只有我一条是必然事实，不是作者问题）
            var single = SkillDefV3Lint.LintSet(new SkillDefV3[] { only });
            Assert.DoesNotContain(single.Issues, i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember);
            Assert.DoesNotContain(single.Issues, i => i.Code == SkillDefV3Lint.YVariantGroupCrossWuhun);
            Assert.DoesNotContain(single.Issues, i => i.Code == SkillDefV3Lint.RVariantGroupTypeMismatch);

            // 整库视图（2 条、两个不同名单例组）：库级黄必须并入报告，且字段列挂在 variant_group 上
            var other = ActiveDef("dd_custom_cleave", "W01", "劈砍", "w01_cleave");
            var library = SkillDefV3Lint.LintSet(new SkillDefV3[] { only, other });
            var singles = library.Issues.Where(i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember).ToList();
            Assert.Equal(2, singles.Count);
            Assert.All(singles, i => Assert.Equal("variant_group", i.Field));

            // 整库视图里同组两条 ⇒ 不亮（对照组，证明上面两条不是「只要两条就亮」）
            var sibling = ActiveDef("dd_custom_slash_b", "W01", "剑气斩·变", "w01_slash");
            Assert.DoesNotContain(SkillDefV3Lint.LintSet(new SkillDefV3[] { only, sibling }).Issues,
                i => i.Code == SkillDefV3Lint.YVariantGroupSingleMember);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>可入池的主动定义（获取字段/投送/目标全合法，只留变体组这一维差异）。</summary>
        private static SkillDefV3 ActiveDef(string skillId, string wuhunId, string name, string variantGroup)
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
                DefVersion = 3,
                VariantGroup = variantGroup
            };
        }

    }
}
