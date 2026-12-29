using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G41 层 2（12 单 d 片）：真身态变体旁表 + 施放期选择 xUnit 锁定（schema §2.4/§3 组合矩阵真身格/§10 R5-R8）。
    /// 组合矩阵真身格口径：器/辅助武魂真身态（TrueBodyUntil 窗口，唯一真源口径，schema §1.4 第一行）；
    /// 兽/Boss 真身期不可达（第 0 层输入接管使控制流到不了插点 B），非 G41 失效（schema §3 注 1）。
    /// 本文件只测 Core 纯层（时间显式传参）；宿主插点 B 的接线走 SkillTrueBodyVariantWiringTests 源码锁。
    /// </summary>
    // 测试隔离（记债板 flaky 债根治）：SkillTrueBodyVariantRegistry 是**跨类共享静态注册表**（Register/Clear/Select），
    // 与 SkillYearScalingRulesTests 并行跑时会发生“本类刚 Register 完、对面 Dispose 里 Clear 了”的互踩，
    // 表现为首跑红、复跑绿。xUnit 同一 Collection 内的类串行执行 ⇒ 同一 [Collection("TrueBodyVariantRegistry")]
    // 即可隔离，无需 fixture；持类 Dispose 的 Clear 语义不变。
    [Collection("TrueBodyVariantRegistry")]
    public sealed class SkillTrueBodyVariantRegistryTests : System.IDisposable
    {
        /// <summary>O-3（测试卫生）：旁表是跨类共享静态状态——每个用例后清场，防与其它测试类并行竞态。</summary>
        public void Dispose()
        {
            SkillTrueBodyVariantRegistry.Clear();
        }
        // ============================================================================================
        // 注册：全量重建 / 缺省跳过 / 失败诊断（R5/R6）
        // ============================================================================================

        [Fact]
        public void Register_SkipsDefaultAndDisabledVariants()
        {
            var noVariant = MainDef("CUST_NO");
            var disabled = MainDef("CUST_OFF");
            disabled.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = false };
            var enabled = MainDef("CUST_ON");
            enabled.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            enabled.TrueBodyVariant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });

            var diagnostics = new List<string>();
            int applied = SkillTrueBodyVariantRegistry.Register(new[] { noVariant, disabled, enabled }, diagnostics);

            Assert.Equal(1, applied);
            Assert.Equal(1, SkillTrueBodyVariantRegistry.Count);
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_ON", out _));
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_NO", out _));
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_OFF", out _));
        }

        [Fact]
        public void Register_RebuildDropsRemovedVariants()
        {
            var a = VariantDef("CUST_A");
            var b = VariantDef("CUST_B");
            var diagnostics = new List<string>();

            Assert.Equal(2, SkillTrueBodyVariantRegistry.Register(new[] { a, b }, diagnostics));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_A", out _));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_B", out _));

            // 全量重建：第二批删掉 B ⇒ B 的变体不能靠旧表残留继续生效（R5）
            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { a }, diagnostics));
            Assert.Equal(1, SkillTrueBodyVariantRegistry.Count);
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_A", out _));
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_B", out _));
        }

        [Fact]
        public void Register_BadVariantPlan_ReportsDiagnosticWithSkillId_AndSkips()
        {
            var bad = MainDef("CUST_BAD");
            bad.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            bad.TrueBodyVariant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            bad.TrueBodyVariant.DeliveryParams["bogus_key"] = "1";   // 白名单外键 ⇒ TryCompile 必失败

            var diagnostics = new List<string>();
            int applied = SkillTrueBodyVariantRegistry.Register(new[] { bad }, diagnostics);

            Assert.Equal(0, applied);                                          // R6：失败项不进表
            Assert.Equal(0, SkillTrueBodyVariantRegistry.Count);
            Assert.Contains(diagnostics, d => d.Contains("CUST_BAD"));         // 诊断含 skill_id，不静默
            Assert.Contains(diagnostics, d => d.Contains("bogus_key"));
        }

        [Fact]
        public void Register_ClearRemovesAll()
        {
            var a = VariantDef("CUST_A");
            SkillTrueBodyVariantRegistry.Register(new[] { a }, new List<string>());
            SkillTrueBodyVariantRegistry.Clear();
            Assert.Equal(0, SkillTrueBodyVariantRegistry.Count);
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_A", out _));
        }

        [Fact]
        public void Register_VariantPlanCarriesVfxPreset_MainPlanDefaultsEmpty()
        {
            var def = VariantDef("CUST_VFX");
            def.TrueBodyVariant.VfxPreset = "meteor";

            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { def }, new List<string>()));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_VFX", out SkillPrimitivePlan variantPlan));
            Assert.Equal("meteor", variantPlan.VfxPreset);            // S8 透传位（Execute → ctx.PresVfxOverride）

            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan mainPlan, out string err), err);
            Assert.Equal("", mainPlan.VfxPreset);                     // 主计划恒 "" = 不覆盖（旧行为）
        }

        [Fact]
        public void Register_VariantWithoutVfx_MainDefVfxNotLeaked()
        {
            // P2-1：主定义 VfxPreset 不进本地演出链（schema §1.5）——变体自身没声明 vfx 时，
            // 真身窗口本地演出必须回落 row/infer（""），不得把主定义的 VfxPreset 漏进来
            var def = VariantDef("CUST_NOVFX");
            def.VfxPreset = "main";
            def.TrueBodyVariant.VfxPreset = "";

            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { def }, new List<string>()));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_NOVFX", out SkillPrimitivePlan variantPlan));
            Assert.Equal("", variantPlan.VfxPreset);
        }

        [Fact]
        public void Register_VariantPlan_CostAndCd_EqualToMainPlan()
        {
            var def = VariantDef("CUST_COST");
            def.CostSpirit = 10f;
            def.Cd = 5f;

            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { def }, new List<string>()));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_COST", out SkillPrimitivePlan variantPlan));
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan mainPlan, out string err), err);

            Assert.Equal(mainPlan.Cd, variantPlan.Cd);                // R8：变体不偷改费/CD
            Assert.Equal(mainPlan.SpiritCost, variantPlan.SpiritCost);
        }

        // ============================================================================================
        // 组合矩阵真身格（schema §3）：窗口内走变体 / 窗口外走原版 / 替身身份用 B 的变体 / 互不影响
        // ============================================================================================

        [Fact]
        public void Select_InsideTrueBodyWindow_UsesVariantPayloads()
        {
            var a = VariantDef("CUST_A");
            SkillTrueBodyVariantRegistry.Register(new[] { a }, new List<string>());
            Assert.True(SkillDefV3Migrator.TryCompile(a, out SkillPrimitivePlan mainPlan, out string err), err);
            Assert.Single(mainPlan.Payloads);                                   // 主计划 payload=1 块

            SkillPrimitivePlan selected = SkillTrueBodyVariantRegistry.Select(mainPlan, 10f, 20f);   // 10 < 20：窗口内

            Assert.NotNull(selected);
            Assert.Equal(2, selected.Payloads.Count);                           // 走变体 payload（大范围版）
        }

        [Fact]
        public void Select_OutsideTrueBodyWindow_KeepsMainPlan()
        {
            var a = VariantDef("CUST_A");
            SkillTrueBodyVariantRegistry.Register(new[] { a }, new List<string>());
            Assert.True(SkillDefV3Migrator.TryCompile(a, out SkillPrimitivePlan mainPlan, out string err), err);

            Assert.Same(mainPlan, SkillTrueBodyVariantRegistry.Select(mainPlan, 21f, 20f));   // 21 >= 20：窗口外 = 原版
            Assert.Same(mainPlan, SkillTrueBodyVariantRegistry.Select(mainPlan, 20f, 20f));   // 边界：到期即原版
        }

        [Fact]
        public void Select_NoVariantRegistered_KeepsMainPlan_EvenInWindow()
        {
            var c = MainDef("CUST_NOVAR");          // 未注册任何变体（B 没配变体，schema 格 6）
            Assert.True(SkillDefV3Migrator.TryCompile(c, out SkillPrimitivePlan plan, out string err), err);

            Assert.Same(plan, SkillTrueBodyVariantRegistry.Select(plan, 10f, 20f));   // 真身开照常执行主计划
        }

        [Fact]
        public void Select_SubstituteIdentity_UsesItsOwnVariant_NotTheOriginalSkills()
        {
            var a = VariantDef("CUST_A");
            var b = VariantDef("CUST_B");
            SkillTrueBodyVariantRegistry.Register(new[] { a, b }, new List<string>());
            Assert.True(SkillDefV3Migrator.TryCompile(a, out SkillPrimitivePlan planA, out string errA), errA);
            Assert.True(SkillDefV3Migrator.TryCompile(b, out SkillPrimitivePlan planB, out string errB), errB);

            // 格 8：替身身份（G44 已换）解析出的 plan 是 B 的主计划 ⇒ 查表键 = B 的 id ⇒ 用 B 的变体
            SkillPrimitivePlan selected = SkillTrueBodyVariantRegistry.Select(planB, 10f, 20f);
            Assert.NotNull(selected);
            Assert.Equal(2, selected.Payloads.Count);
            Assert.Equal("CUST_B", selected.SkillId);

            // A 的变体与 B 的变体互不影响（格 4：B 的变体表对放 A 零影响）
            SkillPrimitivePlan selectedA = SkillTrueBodyVariantRegistry.Select(planA, 10f, 20f);
            Assert.Equal("CUST_A", selectedA.SkillId);
            Assert.NotSame(selected, selectedA);
        }

        [Fact]
        public void Select_VariantAndMainPlans_AreDistinctObjects()
        {
            var a = VariantDef("CUST_A");
            SkillTrueBodyVariantRegistry.Register(new[] { a }, new List<string>());
            Assert.True(SkillDefV3Migrator.TryCompile(a, out SkillPrimitivePlan mainPlan, out string err), err);

            SkillPrimitivePlan selected = SkillTrueBodyVariantRegistry.Select(mainPlan, 10f, 20f);
            Assert.NotSame(mainPlan, selected);                    // 变体是旁表编译的独立计划，主计划表零改动
            Assert.Equal("CUST_A", selected.SkillId);             // 身份键不变：CD 桶/魂力仍按主技能身份
        }

        [Fact]
        public void Select_BoolOverload_MatchesWindowOverload()
        {
            // P2-2：bool 重载是唯一语义核（宿主插点走 SkillTrueBodyState.IsActive），浮点重载仅供 xUnit
            var a = VariantDef("CUST_A");
            SkillTrueBodyVariantRegistry.Register(new[] { a }, new List<string>());
            Assert.True(SkillDefV3Migrator.TryCompile(a, out SkillPrimitivePlan mainPlan, out string err), err);

            Assert.Same(
                SkillTrueBodyVariantRegistry.Select(mainPlan, true),
                SkillTrueBodyVariantRegistry.Select(mainPlan, 10f, 20f));   // 窗口内：两重载同结果
            Assert.Same(mainPlan, SkillTrueBodyVariantRegistry.Select(mainPlan, false));   // 非真身：恒主计划
            Assert.Same(mainPlan, SkillTrueBodyVariantRegistry.Select(mainPlan, 20f, 20f));
        }

        // ============================================================================================
        // P2-3：旁表注册面 = 池接受面（built.Plans 的 id 集合；同批重复保留第一份，与池同口径）
        // ============================================================================================

        [Fact]
        public void Register_OnlyLoadsPoolAcceptedIds()
        {
            var a = VariantDef("CUST_A");
            var b = VariantDef("CUST_B");
            var accepted = new HashSet<string> { "CUST_A" };   // B 被 Build 8 道门拒收（enabled=false 等）

            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { a, b }, new List<string>(), accepted));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_A", out _));
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_B", out _));   // 被拒定义不得劫持旁表
        }

        [Fact]
        public void Register_DuplicateId_KeepsFirst_MatchesPool()
        {
            var first = VariantDef("CUST_DUP");                    // 第一份：变体 payload 2 块
            var second = VariantDef("CUST_DUP");                   // 第二份：变体 payload 3 块
            second.TrueBodyVariant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            var diagnostics = new List<string>();

            Assert.Equal(1, SkillTrueBodyVariantRegistry.Register(new[] { first, second }, diagnostics));
            Assert.True(SkillTrueBodyVariantRegistry.TryGet("CUST_DUP", out SkillPrimitivePlan plan));
            Assert.Equal(2, plan.Payloads.Count);                  // 保留第一份（与 Build 同口径，不做「后者覆盖」）
            Assert.Contains(diagnostics, d => d.Contains("CUST_DUP") && d.Contains("重复"));
        }

        [Fact]
        public void Register_SecondDuplicateVariant_NotLeaked_WhenFirstHasNoVariant()
        {
            // 「口径相反」防回归：池第一份无变体、第二份带变体 ⇒ 旁表不得装第二份的变体
            // （否则主窗口放第一份、真身窗口放第二份——正是 P2-3 要消灭的分叉）
            var first = MainDef("CUST_ORD");                       // 无变体
            var second = VariantDef("CUST_ORD");                   // 带变体（3 块）
            second.TrueBodyVariant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            var accepted = new HashSet<string> { "CUST_ORD" };
            var diagnostics = new List<string>();

            Assert.Equal(0, SkillTrueBodyVariantRegistry.Register(new[] { first, second }, diagnostics, accepted));
            Assert.False(SkillTrueBodyVariantRegistry.TryGet("CUST_ORD", out _));
            Assert.Contains(diagnostics, d => d.Contains("重复"));   // 第二份被忽略且留痕
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>无变体的最小主定义（编译可过）。</summary>
        private static SkillDefV3 MainDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        /// <summary>带启用的真身态变体（payload 覆盖为 2 块 = 大范围版）的最小主定义。</summary>
        private static SkillDefV3 VariantDef(string skillId)
        {
            var def = MainDef(skillId);
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3
            {
                Enabled = true,
                Payloads = new List<SkillDefPayloadV3>
                {
                    new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage },
                    new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
                }
            };
            return def;
        }
    }
}
