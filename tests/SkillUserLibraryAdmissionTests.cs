using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 2026-12-07 片 1′ · §8 P0-1 修正 2 第二半：**用户库合并前 lint 准入**（SkillUserLibraryAdmission）。
    //
    // 要防的事故（灾难级）：合并层是「同名 skill_id 用户胜 + 原位替换」，一条冒牌 id（把内置
    // `W01_A01a` 原样写成用户定义）会顶掉随包内置的同名真技能；而 `SkillCustomGrantRegistry.Build`
    // 的 lint 选项**不开** `RejectBaselineVariantShape`（开了会把内置 1082 条带后缀 id 整批拒载 ⇒ 池清零），
    // 所以 Build 看不见这一面，只能在合并前拦（§8 P0-1 修正 5：按 id 给 Build 豁免集会连冒牌货一起豁免）。
    //
    // 本文件的口径：`tests` 只引用 Core ⇒ 宿主 `LoadCustomDefinitions` 内的接线本身用源码锁钉
    // （见 SkillBaselineWiringLockTests.Lock_MergeSinglePoint_AndOrder 里的「预检行号 < Merge 行号」），
    // 而**判定逻辑**在这里做行为面全量覆盖。
    // ============================================================================================
    public sealed class SkillUserLibraryAdmissionTests
    {
        /// <summary>最小可入池的主动定义（与 SkillGovernanceRulesTests.BaseDef 同形，但 id 可换）。</summary>
        private static SkillDefV3 ActiveDef(string id, string wuhun = "W01")
        {
            var def = new SkillDefV3
            {
                SkillId = id,
                WuhunId = wuhun,
                Name = "准入测试技 " + id,
                School = "强攻",
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "12";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        private static string[] Ids(IEnumerable<SkillDefV3> defs)
        {
            var ids = new List<string>();
            foreach (SkillDefV3 def in defs) ids.Add(def == null ? "<null>" : def.SkillId);
            return ids.ToArray();
        }

        // -----------------------------------------------------------------------------------------
        // 一、核心判据：冒牌 id 被拒、正常自定义 id 放行
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void RejectLintRed_DropsBaselineVariantId_KeepsCustomId()
        {
            var impostor = ActiveDef("W01_A01a");            // 内置 id + 变体后缀（剥后缀 = W01_A01）
            var custom = ActiveDef("dd_custom_admit_ok");    // 正常自定义形态
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();

            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(new[] { impostor, custom }, rejected);

            Assert.Equal(new[] { "dd_custom_admit_ok" }, Ids(kept));
            Assert.Single(rejected);
            Assert.Equal("W01_A01a", rejected[0].SkillId);
            Assert.Equal(SkillDefV3Lint.RSkillIdBaselineVariantShape, rejected[0].Code);
            Assert.Contains("W01_A01a", rejected[0].ReasonZh);
            // 日志文案必须能让人直接照做（含建议修法里的合法形态示例）
            Assert.Contains("dd_custom", rejected[0].ReasonZh);
        }

        [Fact]
        public void RejectLintRed_PlainBaselineIdIsAlsoDropped_WithBaselineShapeCode()
        {
            // 无后缀的裸基线 id（W01_A03）走的是另一条红（skill_id_baseline_shape），这条今天 Build 也拦，
            // 本层一并拦 ⇒ 断言拒收原因仍标出正确红码（不是套用变体那条）。
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();
            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(new[] { ActiveDef("W01_A03") }, rejected);

            Assert.Empty(kept);
            Assert.Single(rejected);
            Assert.Equal(SkillDefV3Lint.RSkillIdBaselineShape, rejected[0].Code);
        }

        [Fact]
        public void RejectLintRed_OtherRedIsDroppedWithItsOwnCode()
        {
            // 非 id 面的红（缺 wuhun_id ⇒ required_wuhun_id）也在本层拒收：选项与 Build 缺省同源同值，
            // 这类红件本来也进不去池，只是把诊断提前到合并前。
            var noWuhun = ActiveDef("dd_custom_no_wuhun", wuhun: "");
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();

            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(new[] { noWuhun }, rejected);

            Assert.Empty(kept);
            Assert.Single(rejected);
            Assert.Equal(SkillDefV3Lint.RRequiredWuhunId, rejected[0].Code);
        }

        // -----------------------------------------------------------------------------------------
        // 二、不制造假拒收：null / 空 id / 停用 三条跳过路径
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void RejectLintRed_SkipsNullEmptyIdAndDisabled_WithoutRecordingRejections()
        {
            var disabledImpostor = ActiveDef("W01_A01a");
            disabledImpostor.Enabled = false;             // 服主有意停用：本来就不进池，报「被拒」会误导
            var noId = ActiveDef("");
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();

            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(
                new SkillDefV3[] { null, noId, disabledImpostor }, rejected);

            Assert.Equal(new[] { "<null>", "", "W01_A01a" }, Ids(kept));
            Assert.Empty(rejected);
        }

        // -----------------------------------------------------------------------------------------
        // 三、端到端：拒收后合并层不再被顶掉、Build 池里也没有冒牌条目
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void ImpostorDroppedBeforeMerge_DoesNotOverrideBuiltin_AndNeverEntersPool()
        {
            // 内置库侧代表：真·W01_A01a（随包带后缀形态，刻意与冒牌同 id）
            SkillDefV3 builtin = ActiveDef("W01_A01a");
            builtin.Name = "内置真技能";

            var impostor = ActiveDef("W01_A01a");
            impostor.Name = "冒牌货";
            var custom = ActiveDef("dd_custom_admit_merge");

            var userDefs = new List<SkillDefV3> { impostor, custom };

            // 阴性对照（证明「必须消灭的那条路」真实存在）：不过本层，冒牌定义真的会顶掉内置同名。
            int overriddenWithoutGate;
            List<SkillDefV3> mergedWithoutGate = SkillBaselineMerge.Merge(new[] { builtin }, userDefs, out overriddenWithoutGate);
            Assert.Equal(1, overriddenWithoutGate);
            Assert.Equal(new[] { "W01_A01a", "dd_custom_admit_merge" }, Ids(mergedWithoutGate));
            Assert.Equal("冒牌货", mergedWithoutGate[0].Name);

            // 过本层（= 宿主 LoadCustomDefinitions 的真实顺序：快照过滤 → **本层** → Merge）：
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();
            List<SkillDefV3> admitted = SkillUserLibraryAdmission.RejectLintRed(userDefs, rejected);
            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(new[] { builtin }, admitted, out overridden);

            Assert.Equal(0, overridden);                                        // 内置没有被覆盖
            Assert.Equal("内置真技能", merged[0].Name);                          // 合并层保住真技能
            Assert.Equal(new[] { "W01_A01a", "dd_custom_admit_merge" }, Ids(merged));

            // 最终池：内置真技能进场、冒牌货不在条目里（同 id 只有一份，且是内置那份）
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(merged);
            var poolIds = new List<string>();
            var poolNames = new List<string>();
            for (int i = 0; i < built.Entries.Count; i++)
            {
                poolIds.Add(built.Entries[i].SkillId);
                poolNames.Add(built.Entries[i].Name);
            }
            Assert.Contains("W01_A01a", poolIds);
            Assert.Contains("dd_custom_admit_merge", poolIds);
            Assert.Single(poolIds.FindAll(id => id == "W01_A01a"));
            Assert.Empty(poolNames.FindAll(n => n == "冒牌货"));   // 冒牌条目一个字都不进池
            Assert.Single(poolNames.FindAll(n => n == "内置真技能"));
        }

        // -----------------------------------------------------------------------------------------
        // 四、选项单源：本层必定开变体形态旗标；Build 缺省必不开（否则内置 1082 条会被整批拒载）
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void UserLibraryLintOptions_EnablesVariantShape_WhileBuildDefaultDoesNot()
        {
            SkillDefLintOptions userOptions = SkillUserLibraryAdmission.UserLibraryLintOptions();
            Assert.True(userOptions.RejectBaselineVariantShape);
            Assert.True(userOptions.RequireCustomSkillIdShape);

            // Build 缺省（双参形态 + requireCustomSkillIdShape: true）**不开**变体旗标：
            // 这是「内置 1082 条带后缀 id 能进池」的前提，改它等于全武魂技能池清零。
            SkillDefLintOptions buildOptions = SkillGovernanceRules.LintOptions(
                SkillGovernanceRules.RuntimeLimits, requireCustomSkillIdShape: true);
            Assert.False(buildOptions.RejectBaselineVariantShape);

            // 行为面差异：同一条 W01_A01a 在两种口径下的结论必须不同（否则本层的存在没有意义）
            Assert.True(SkillDefV3Lint.LintSingle(ActiveDef("W01_A01a"), userOptions).CanSave == false);
            Assert.True(SkillDefV3Lint.LintSingle(ActiveDef("W01_A01a"), buildOptions).CanSave);
        }

        [Fact]
        public void RejectLintRed_WithExplicitNarrowOption_KeepsVariantShapeId()
        {
            // 显式传「Build 口径」选项时本层不做形态判（供 xUnit 注入窄阈值用）——证明判据确实来自选项，
            // 不是本层另写了一份 id 形态判据（单一真源在 SkillDefV3Lint）。
            var rejected = new List<SkillUserLibraryAdmission.Rejection>();
            SkillDefLintOptions buildOptions = SkillGovernanceRules.LintOptions(
                SkillGovernanceRules.RuntimeLimits, requireCustomSkillIdShape: true);

            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(
                new[] { ActiveDef("W01_A01a") }, buildOptions, rejected);

            Assert.Equal(new[] { "W01_A01a" }, Ids(kept));
            Assert.Empty(rejected);
        }

        [Fact]
        public void RejectLintRed_NullInput_ReturnsEmptyList()
        {
            Assert.Empty(SkillUserLibraryAdmission.RejectLintRed(null));
            Assert.Empty(SkillUserLibraryAdmission.RejectLintRed(null, new List<SkillUserLibraryAdmission.Rejection>()));
        }
    }
}
