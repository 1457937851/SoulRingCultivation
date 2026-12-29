using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 04b 片：SkillDefV3 校验 lint 的 xUnit 契约。
    /// 覆盖：每条红规则触发/不触发、三色判定、人话消息含建议值、机读 range 数值校验、基线 505 行 lint 无误杀。
    /// </summary>
    public sealed class SkillDefV3LintTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // 机读 range 元数据（卫生债⑤部分清偿）
        // ============================================================================================

        [Fact]
        public void Meta_RangeSpec_IsMachineReadable()
        {
            SkillDefFieldMeta minRing;
            Assert.True(SkillDefFieldMetaTable.TryGet("min_ring", out minRing));
            Assert.Equal(1f, minRing.RangeSpec.Min);
            Assert.Equal(9f, minRing.RangeSpec.Max);
            Assert.Equal(1f, minRing.RangeSpec.Step);

            SkillDefFieldMeta fixedRing;
            Assert.True(SkillDefFieldMetaTable.TryGet("fixed_ring", out fixedRing));
            Assert.Equal(0f, fixedRing.RangeSpec.Min);
            Assert.Equal(9f, fixedRing.RangeSpec.Max);

            SkillDefFieldMeta chance;
            Assert.True(SkillDefFieldMetaTable.TryGet("chance", out chance));
            Assert.Equal(0f, chance.RangeSpec.Min);
            Assert.Equal(1f, chance.RangeSpec.Max);

            SkillDefFieldMeta school;
            Assert.True(SkillDefFieldMetaTable.TryGet("school", out school));
            Assert.Equal(new[] { "强攻", "敏攻", "控制", "防御", "辅助", "治疗" }, school.RangeSpec.Allowed);
        }

        [Fact]
        public void Meta_FieldListSelfCheck_Empty()
        {
            // 字段清单自检：CheckedRangeFields 须恰好覆盖 schema 顶层带数值范围的字段，漏字段/写错名都会红
            Assert.Empty(SkillDefV3Lint.SelfCheck());
        }

        [Fact]
        public void Meta_EnumAllowed_MatchesWireOutputs()
        {
            // 消费 Allowed 的接线自检：强类型枚举 ToWire 输出集合须与对应字段 Allowed 一致（防漏接/错接）
            AssertWireEqualsAllowed<SkillTargeting>("targeting", v => SkillV2Enums.ToWire(v));
            AssertWireEqualsAllowed<SkillDelivery>("delivery", v => SkillV2Enums.ToWire(v));
            AssertWireEqualsAllowed<SkillPayloadKind>("payloads[].kind", v => SkillV2Enums.ToWire(v));
            AssertWireEqualsAllowed<PassiveMode>("mode", v => SkillV2Enums.ToWire(v));
            AssertWireEqualsAllowed<PassiveTrigger>("trigger", v => SkillV2Enums.ToWire(v));
        }

        // ============================================================================================
        // 红规则：逐条触发 / 不触发
        // ============================================================================================

        [Fact]
        public void Lint_FixedRing7_Red()
        {
            var def = ValidActive();
            def.FixedRing = 7;
            def.AcquireMode = SkillDefAcquireMode.Fixed;

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFixedRing7 && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_FixedRing5_NotFired()
        {
            var def = ValidActive();
            def.FixedRing = 5;
            def.AcquireMode = SkillDefAcquireMode.Fixed;

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RFixedRing7);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_MinRingOutOfRange_Red()
        {
            var def = ValidActive();
            def.MinRing = 10;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RMinRingRange && i.Severity == SkillDefLintSeverity.Red);

            def.MinRing = 0;
            report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RMinRingRange);
        }

        [Fact]
        public void Lint_MinRingInRange_Ok()
        {
            var def = ValidActive();
            def.MinRing = 5;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RMinRingRange);
        }

        [Fact]
        public void Lint_FixedRingOutOfRange_Red()
        {
            var def = ValidActive();
            def.FixedRing = 10;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFixedRingRange && i.Severity == SkillDefLintSeverity.Red);

            def.FixedRing = -1;
            report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFixedRingRange);
        }

        [Fact]
        public void Lint_ActiveMissingSchool_Red()
        {
            var def = ValidActive();
            def.School = "";
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RActiveSchoolRequired && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_ActiveSchoolPresent_Ok()
        {
            var def = ValidActive();
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RActiveSchoolRequired);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RSchoolInvalid);
        }

        [Fact]
        public void Lint_SchoolInvalid_Red()
        {
            var def = ValidActive();
            def.School = "魔法";
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSchoolInvalid && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_RequiredSkillId_Message_IsCopyGuidance_WithEmptySuggestion()
        {
            // UX 批 D-27（2026-12-15 尘拍原话）：空白态红字改指路，建议句退役（不再带「（建议：…）」尾巴）。
            var def = ValidActive();
            def.SkillId = "";
            var issue = SkillDefV3Lint.LintSingle(def).Issues.First(i => i.Code == SkillDefV3Lint.RRequiredSkillId);
            Assert.Equal("技能 ID 缺失，如果想要保存技能请点击复制", issue.Message);
            Assert.Equal("", issue.Suggestion);
        }

        [Fact]
        public void Lint_RequiredFields_Red()
        {
            var def = ValidActive();
            def.SkillId = "";
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RRequiredSkillId);

            def = ValidActive();
            def.WuhunId = "";
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RRequiredWuhunId);

            def = ValidActive();
            def.Name = "";
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RRequiredName);
        }

        [Fact]
        public void Lint_RangeViolation_Red()
        {
            var def = ValidActive();
            def.Weight = -1f;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "weight" && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_RangeViolation_MachineReadable_Nested()
        {
            var def = ValidActive();
            def.PassiveChance = 2f;                       // 0..1 越界
            def.Channel.MoveSlowMult = 5f;         // 0..1 越界
            def.Charges = 0;                       // >=1 越界

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "chance");
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "channel.move_slow_mult");
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "charges");
        }

        [Fact]
        public void Lint_UnknownParamKey_Yellow()
        {
            var def = ValidActive();
            // 夹具形态要能合法收参数：instant 会先吃 `delivery_params_rejected_by_shape` 红，
            // 这条用例测的是「未知键只黄不拦」⇒ 换 projectile + 必需键 speed
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.TargetParams["bogus_key"] = "1";
            def.DeliveryParams["typo_key"] = "2";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["wrong_key"] = "3";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey && i.Field == "target_params" && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey && i.Field == "delivery_params");
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey && i.Field == "payloads[].params");
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_ParamValueEmpty_Red()
        {
            // 27i：参数值空串一律红（空值无法解析，试放前拦截「必须是数字」）
            var def = ValidActive();
            def.TargetParams["range"] = "";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueEmpty && i.Field == "target_params" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_ParamValueNotNumber_Red()
        {
            // 27i：数值键非数字红（说人话 + 建议值）
            var def = ValidActive();
            def.TargetParams["range"] = "abc";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueNotNumber && i.Field == "target_params" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_ParamValueNumeric_NoRed()
        {
            // 27i：合法数值不触发参数值红
            var def = ValidActive();
            def.TargetParams["range"] = "20";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueEmpty);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueNotNumber);
        }

        [Fact]
        public void Lint_ParamValueFlag_Red()
        {
            // 27i refine：flag 键（lock_move 等）只能是 0/1，试放前拦截
            var def = ValidActive();
            def.DeliveryParams["lock_move"] = "abc";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueFlag && i.Field == "delivery_params" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_ParamValueFlag01_Ok()
        {
            // 27i refine：合法 0/1 不触发 flag 红
            var def = ValidActive();
            def.DeliveryParams["lock_move"] = "1";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueFlag);
        }

        // ============================================================================================
        // M8-04c 语义扩展字段 lint：嵌套深度/禁环 + 新字段枚举/范围
        // ============================================================================================

        [Fact]
        public void Lint_NestedDepthOver2_Red()
        {
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "CUST_SUB", MaxDepth = 3 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RNestedDepth && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_NestedDepthAt2_Ok()
        {
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "CUST_SUB", MaxDepth = 2 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RNestedDepth);
        }

        [Fact]
        public void Lint_NestedSelfCycle_Red()
        {
            var def = ValidActive();
            def.SkillId = "CUST_SELF";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "CUST_SELF", MaxDepth = 1, DisallowCycles = true };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RNestedCycle && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        // ============================================================================================
        // R3-b/C07：两条零测试规则的契约锁
        //   nested_ref_missing —— 嵌套块在、skill_id 空（可构造，走 LintSingle 端到端）
        //   internal_error     —— 元数据缺失/字段名写错的程序缺陷路径（不可构造，见下）
        // ============================================================================================

        [Fact]
        public void Lint_NestedRefMissing_EmptySkillId_Red()
        {
            // 触发条件：payloads[].nested 块存在但 skill_id 是空串 → 无法解析被嵌套触发的子技能
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "", MaxDepth = 1 };

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.RNestedRefMissing);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);           // 红拦截：不可存
            Assert.Equal("payloads[].nested.skill_id", issue.Field);          // 落点精确到嵌套引用键
            Assert.Contains("skill_id", issue.Message);                      // 人话点出缺什么
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));            // 三色铁律：红必须带建议值
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_NestedRefMissing_NullSkillId_Red()
        {
            // 显式 null：SkillDefNestedSkillV3.SkillId 默认是空串，不赋 null 就只是 EmptySkillId 用例的重复
            // string.IsNullOrEmpty 判据不被 null 绕过（判据若改成 Length == 0 这类 null 不安全写法，本用例必红）
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = null, MaxDepth = 1 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RNestedRefMissing && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void Lint_NestedRefMissing_NoFalsePositive()
        {
            // 反断言：无 nested 块、或 nested.skill_id 有值 → 不得误报
            var noNested = ValidActive();
            noNested.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(noNested).Issues, i => i.Code == SkillDefV3Lint.RNestedRefMissing);

            var withNested = ValidActive();
            withNested.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            withNested.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "CUST_SUB", MaxDepth = 1 };
            var report = SkillDefV3Lint.LintSingle(withNested);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RNestedRefMissing);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_InternalError_NotRaisedOnHealthyDef()
        {
            // 反断言：元数据齐全时 normal 定义绝不出现内部错误（内部错误=程序缺陷，不是用户写错）
            var def = ValidActive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Nested = new SkillDefNestedSkillV3 { SkillId = "CUST_SUB", MaxDepth = 2 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RInternalError);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Meta_NestedDepthMax_Readable_ElseInternalErrorFires()
        {
            // internal_error 的唯一生产触发点是「payloads[].nested.max_depth 缺 Ints(0,2) 元数据」
            // （SkillDefV3Lint.CheckNestedSemantics → TryReadIntMax 失败 → AddInternalError）。
            // 这条锁住触发条件的前置：元数据一旦被删/改名，CheckNestedSemantics 立刻对每个嵌套定义报红，
            // 本测试同时会红并指向 RInternalError，避免「悄悄降级为不校验」。
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("payloads[].nested.max_depth", out meta));
            Assert.True(meta.RangeSpec.HasNumericBounds);
            Assert.Equal(0f, meta.RangeSpec.Min);
            Assert.Equal(2f, meta.RangeSpec.Max);
        }

        [Fact]
        public void Lint_InternalError_Contract_RedBlocking()
        {
            // internal_error 是程序缺陷路径：唯一入口是私有的 AddInternalError，无任何用户输入可构造，
            // 元数据表是 static readonly（改它需要动全局静态态，会污染并行跑的同进程其它测试）。
            // 因此这里直接反射该私有方法，锁住规则的对外契约：红 + 原样回显字段名 + 说清是程序缺陷 + 带建议值。
            var method = typeof(SkillDefV3Lint).GetMethod("AddInternalError", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);

            var report = new SkillDefLintReport();
            method.Invoke(null, new object[] { report, "payloads[].nested.max_depth" });

            Assert.Single(report.Issues);
            var issue = report.Issues[0];
            Assert.Equal(SkillDefV3Lint.RInternalError, issue.Code);
            Assert.Equal("internal_error", issue.Code);                 // 规则码字符串本身也是对外契约（UI 稳定引用）
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);     // 红拦截：绝不静默吞掉漏校验
            Assert.Equal("payloads[].nested.max_depth", issue.Field);   // 字段名原样回显（便于定位元数据遗漏）
            Assert.Contains("内部错误", issue.Message);
            Assert.Contains("payloads[].nested.max_depth", issue.Message);
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_EmpowerDelivery_WithoutPayload_Red()
        {
            var def = ValidActive();
            def.Delivery = SkillDelivery.Empower;

            var report = SkillDefV3Lint.LintSingle(def);
            // W2b-5b：命中钩子已实装 ⇒ 旧黄码 `empower_not_wired` 已删；空赋能改为红（施放只上状态、无载荷可携带）
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.REmpowerNoPayload && i.Severity == SkillDefLintSeverity.Red);
            Assert.DoesNotContain(report.Issues, i => i.Code == "empower_not_wired");
            Assert.False(report.CanSave);
        }

        // ============================================================================================
        // 跨定义规则
        // ============================================================================================

        [Fact]
        public void LintSet_DuplicateSkillId_Red()
        {
            var a = ValidActive(); a.SkillId = "CUST_DUP";
            var b = ValidActive(); b.SkillId = "CUST_DUP";
            var report = SkillDefV3Lint.LintSet(new[] { a, b });
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateSkillId && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintSet_DuplicateSkillId_NotFired()
        {
            var a = ValidActive(); a.SkillId = "CUST_A";
            var b = ValidActive(); b.SkillId = "CUST_B";
            var report = SkillDefV3Lint.LintSet(new[] { a, b });
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateSkillId);
        }

        [Fact]
        public void LintSet_CollisionBaseline_Red()
        {
            var custom = ValidActive();
            custom.SkillId = "W01_A01"; // 撞基线
            var baseline = new HashSet<string>(StringComparer.Ordinal) { "W01_A01" };
            var report = SkillDefV3Lint.LintSet(new[] { custom }, baseline);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdCollision && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintSet_CollisionBaseline_NotFired()
        {
            var custom = ValidActive();
            custom.SkillId = "CUST_NEW";
            var baseline = new HashSet<string>(StringComparer.Ordinal) { "W01_A01" };
            var report = SkillDefV3Lint.LintSet(new[] { custom }, baseline);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdCollision);
        }

        [Fact]
        public void LintSet_OneShotEnumerator_CollisionStillDetected()
        {
            // 一次性枚举器：二次遍历返回空，须在入口物化，否则漏 baseline 撞名
            var custom = ValidActive();
            custom.SkillId = "W01_A01";
            var baseline = new HashSet<string>(StringComparer.Ordinal) { "W01_A01" };
            var oneShot = new OneShotEnumerable(new[] { custom });
            var report = SkillDefV3Lint.LintSet(oneShot, baseline);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdCollision && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintSet_DuplicateFixed_Red()
        {
            var a = ValidActive(); a.SkillId = "CUST_F1"; a.WuhunId = "W01"; a.AcquireMode = SkillDefAcquireMode.Fixed; a.FixedRing = 3;
            var b = ValidActive(); b.SkillId = "CUST_F2"; b.WuhunId = "W01"; b.AcquireMode = SkillDefAcquireMode.Fixed; b.FixedRing = 3;
            var report = SkillDefV3Lint.LintSet(new[] { a, b });
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintSet_DuplicateFixed_NotFired()
        {
            var a = ValidActive(); a.SkillId = "CUST_F1"; a.WuhunId = "W01"; a.AcquireMode = SkillDefAcquireMode.Fixed; a.FixedRing = 3;
            var b = ValidActive(); b.SkillId = "CUST_F2"; b.WuhunId = "W01"; b.AcquireMode = SkillDefAcquireMode.Fixed; b.FixedRing = 4;
            var report = SkillDefV3Lint.LintSet(new[] { a, b });
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed);
        }

        // ============================================================================================
        // 三色判定 + 人话 + 建议值
        // ============================================================================================

        [Fact]
        public void Lint_ValidDef_IsGreen()
        {
            var report = SkillDefV3Lint.LintSingle(ValidActive());
            Assert.True(report.CanSave);
            Assert.Equal(0, report.RedCount);
            Assert.Equal(0, report.YellowCount);
            Assert.Equal(SkillDefLintSeverity.Green, report.Worst);
        }

        [Fact]
        public void Lint_Yellow_DmgScaleHigh_DoesNotBlock()
        {
            var def = ValidActive();
            def.DmgScale = 15f;
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YDmgScaleHigh && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.True(report.CanSave);
            Assert.Equal(SkillDefLintSeverity.Yellow, report.Worst);
        }

        [Fact]
        public void Lint_Yellow_DmgScaleHigh_SaysSaveWillBeRejected()
        {
            // UI 诚实度批（2026-12-08）：写门 SkillGovernanceRules.CheckLimits 对 dmg_scale>上限 是**硬拒保存**，
            // 旧文案「偏大，可能过强 / 建议不超过 X」把硬门说成建议 ⇒ 必须明写「保存将被拒绝」，且上限值跟 options 单源走。
            var def = ValidActive();
            def.DmgScale = 15f;
            var options = new SkillDefLintOptions { MaxDmgScale = 7f };
            var issue = SkillDefV3Lint.LintSingle(def, options).Issues
                .Find(i => i.Code == SkillDefV3Lint.YDmgScaleHigh);
            Assert.NotNull(issue);
            Assert.Contains("超过治理上限 7", issue.Message); // 上限取自 options（= 治理运行期限），非字面量
            Assert.Contains("保存将被拒绝", issue.Message);
            Assert.DoesNotContain("建议", issue.Message);
            Assert.DoesNotContain("可能过强", issue.Message);
            Assert.Equal("", issue.Suggestion);
        }

        [Fact]
        public void Lint_Yellow_RadiusHigh_SaysSaveWillBeRejected()
        {
            // 同上：radius / splash_radius 四处在这个上限上都是硬拒保存（写门同表）
            var def = ValidActive();
            def.TargetParams["radius"] = "40";
            var options = new SkillDefLintOptions { MaxRadius = 25f };
            var issue = SkillDefV3Lint.LintSingle(def, options).Issues
                .Find(i => i.Code == SkillDefV3Lint.YRadiusHigh);
            Assert.NotNull(issue);
            Assert.Contains("半径 40 米超过治理上限 25", issue.Message);
            Assert.Contains("保存将被拒绝", issue.Message);
            Assert.DoesNotContain("建议不超过", issue.Message);
            Assert.DoesNotContain("可能过强", issue.Message);
            Assert.Equal("", issue.Suggestion);
        }

        [Fact]
        public void Lint_Yellow_RadiusHigh_DoesNotBlock()
        {
            var def = ValidActive();
            def.TargetParams["radius"] = "40";
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YRadiusHigh && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_Yellow_SplashRadiusHigh_DoesNotBlock()
        {
            var def = ValidActive();
            // splash_radius 只属 projectile；且 instant 不收参数 ⇒ 形态必须显式给 projectile
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["splash_radius"] = "40";
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YRadiusHigh && i.Field == "splash_radius" && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.True(report.CanSave);
        }

        // [规格同步 · 2026-12-23 积分硬上限] 尘拍板：剩余积分 < 0 原「黄：仅参考不影响施放」作废 ⇒ 现为**红**
        // （budget_over）：保存 / 投稿 / 分享码导入三处拦截（CanSave=false），施放仍不拦（见 BudgetHardCapTests）。
        [Fact]
        public void Lint_Red_BudgetOver_BlocksSave()
        {
            var options = new SkillDefLintOptions { BudgetEstimator = d => -5f };
            var report = SkillDefV3Lint.LintSingle(ValidActive(), options);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YBudgetOver && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);

            var healthy = new SkillDefLintOptions { BudgetEstimator = d => 5f };
            var healthyReport = SkillDefV3Lint.LintSingle(ValidActive(), healthy);
            Assert.DoesNotContain(healthyReport.Issues, i => i.Code == SkillDefV3Lint.YBudgetOver);
            Assert.True(healthyReport.CanSave);
        }

        [Fact]
        public void Lint_Red_BudgetOver_MessageAndSuggestion()
        {
            var options = new SkillDefLintOptions { BudgetEstimator = d => -5f };
            var issue = SkillDefV3Lint.LintSingle(ValidActive(), options).Issues
                .Find(i => i.Code == SkillDefV3Lint.YBudgetOver);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            // [规格同步 · 2026-12-23 积分硬上限] 必含 ——「剩余积分」「须 ≥ 0 才能保存」；
            Assert.Contains("剩余积分", issue.Message);
            Assert.Contains("须 ≥ 0 才能保存", issue.Message);
            // 旧口径三 substring 里的「仅参考不影响施放」已作废，禁回声（负锁）
            Assert.DoesNotContain("仅参考", issue.Message);
            Assert.DoesNotContain("不影响施放", issue.Message);
            Assert.DoesNotContain("复杂度", issue.Message);
            Assert.DoesNotContain("超阈值", issue.Message);
            Assert.DoesNotContain("派生预算", issue.Message);
            // 红码必须带人话建议（怎么改：加 CD/魂力或体力、缩射程/张角、降倍率）
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            Assert.Contains("CD", issue.Suggestion);
            Assert.Contains("降伤害倍率", issue.Suggestion);
        }

        [Fact]
        public void Lint_Yellow_NameTooLong_DoesNotBlock()
        {
            var def = ValidActive();
            def.Name = "超长技能名";
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YNameTooLong && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_RedIssue_HasHumanMessageAndSuggestion()
        {
            var def = ValidActive();
            def.FixedRing = 7;
            def.AcquireMode = SkillDefAcquireMode.Fixed;
            var issue = SkillDefV3Lint.LintSingle(def).Issues.First(i => i.Code == SkillDefV3Lint.RFixedRing7);
            Assert.False(string.IsNullOrEmpty(issue.Message));
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            Assert.Contains("真身", issue.Message);
        }

        // ============================================================================================
        // 基线 505 行 lint 无误杀
        // ============================================================================================

        [Fact]
        public void Lint_Baseline505_NoRed()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            var baselineIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows) baselineIds.Add(row.SkillId);

            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                var report = SkillDefV3Lint.LintSingle(def);
                Assert.True(report.CanSave, row.SkillId + " 基线被误杀：" +
                    string.Join("；", report.Issues.Where(i => i.Severity == SkillDefLintSeverity.Red).Select(i => i.Code)));
                Assert.Equal(0, report.RedCount);
            }

            // 自定义库为空时跨定义校验无任何结论
            var setReport = SkillDefV3Lint.LintSet(new SkillDefV3[0], baselineIds);
            Assert.Empty(setReport.Issues);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        // ============================================================================================
        // C32 控制递减（control_dr）：W2b-2 运行时已接线 ⇒ 原「未实装」黄 control_dr_not_wired 永久退场
        // （常量已删，本组锁「合法配置零黄零红」+ 四条新判据：非有限 ratio/window 红、无效果/满块黄）。
        // ============================================================================================

        [Fact]
        public void Lint_ControlDrEnabled_NoNotWiredYellow_Anymore()
        {
            // 旧黄已销账：合法递减配置在 enabled=true 下**不得**任何 control_dr.* 报告（运行时真会递减）。
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.5f, Window = 6f, ImmuneAt = 3 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Field.StartsWith("control_dr", StringComparison.Ordinal));
            // 旧码字符串彻底不存在（防后人复辟「未实装」谎报；常量已删 + 字面量零残留）
            Assert.DoesNotContain(report.Issues, i => i.Code == "control_dr_not_wired");
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_ControlDrDefaultOff_NoIssue()
        {
            // 缺省零变化：未配置 / 对象存在但 enabled=false 都不出任何 control_dr.* 报告（存量定义不受影响；
            // 嵌套数值键的既有 CheckRange 红仍在原轨（见 Lint_ControlDrOutOfRange_Red），与本规则无关）。
            var def = ValidActive();
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Field.StartsWith("control_dr", StringComparison.Ordinal));

            def.ControlDr = new SkillDefControlDrV3 { Ratio = 0.4f, Window = 6f, ImmuneAt = 3 };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Field.StartsWith("control_dr", StringComparison.Ordinal));
        }

        [Fact]
        public void Lint_ControlDrNoEffect_Yellow()
        {
            // 开了但 ratio=0 且 immune_at=0（既不递减也不会免控）= 等价于关
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0f, Window = 6f, ImmuneAt = 0 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YControlDrNoEffect
                && i.Severity == SkillDefLintSeverity.Yellow
                && i.Field == "control_dr.enabled");
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_ControlDrRatioFullBlock_Yellow()
        {
            // ratio=1：第 2 次起时长 0（软免控）与 immune_at 硬免控重叠 ⇒ 黄提示
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 1f, Window = 6f, ImmuneAt = 0 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YControlDrRatioFullBlock
                && i.Severity == SkillDefLintSeverity.Yellow
                && i.Field == "control_dr.ratio");
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YControlDrNoEffect);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void Lint_ControlDrRatioNotFinite_Red()
        {
            // NaN 能绕过 SkillDefFieldRange.Contains（两向比较恒假）⇒ 必须由本规则单独红
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = float.NaN };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RControlDrRatioNotFinite
                && i.Severity == SkillDefLintSeverity.Red
                && i.Field == "control_dr.ratio");
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_ControlDrWindowNotFinite_Red()
        {
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.5f, Window = float.PositiveInfinity };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RControlDrWindowNotFinite
                && i.Severity == SkillDefLintSeverity.Red
                && i.Field == "control_dr.window");
            Assert.False(report.CanSave);
        }

        // ============================================================================================
        // M8-R4-c-r2 / G1：control_dr 三数值键值域（元数据声明 Unit()/MinOnly(0) ⇒ 必须有人执行）
        // 背景：本组在工坊面板是 Group 控件（只画禁用的「专用编辑器」占位按钮、无子键输入行）
        //      ⇒ 手改 JSON 是唯一入口，lint 的 range 校验就是唯一防线；嵌套键不在 SelfCheck 顶层覆盖内。
        // ============================================================================================
        [Fact]
        public void Lint_ControlDrOutOfRange_Red()
        {
            var def = ValidActive();
            def.ControlDr = new SkillDefControlDrV3 { Ratio = 5f, Window = -3f, ImmuneAt = -2 };

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "control_dr.ratio" && i.Severity == SkillDefLintSeverity.Red);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "control_dr.window" && i.Severity == SkillDefLintSeverity.Red);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation
                && i.Field == "control_dr.immune_at" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave); // 红拦存

            // 合法值反断言（证明真读元数据值域，不是恒定红）：常规值 + 边界值 0/1
            def.ControlDr = new SkillDefControlDrV3 { Ratio = 0.4f, Window = 6f, ImmuneAt = 3 };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i =>
                i.Code == SkillDefV3Lint.RRangeViolation && i.Field.StartsWith("control_dr", StringComparison.Ordinal));

            def.ControlDr = new SkillDefControlDrV3 { Ratio = 1f, Window = 0f, ImmuneAt = 0 };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i =>
                i.Code == SkillDefV3Lint.RRangeViolation && i.Field.StartsWith("control_dr", StringComparison.Ordinal));
        }

        // ============================================================================================
        // 兽武魂赋能前置小片：weapon_filter.skill_types 新增 unarmed（徒手/爪击）的 lint 判据
        // ============================================================================================

        [Fact]
        public void Lint_WeaponFilter_UnarmedKindMatrix()
        {
            // ① any（含缺省）+ unarmed = 兽武魂爪击的唯一合法写法 ⇒ 无 contradiction 红
            var anyUnarmed = ValidActive();
            anyUnarmed.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.Any,
                SkillTypes = "unarmed"
            };
            var report = SkillDefV3Lint.LintSingle(anyUnarmed);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction);

            // ② melee_only + unarmed：徒手不是近战武器技能（闭集无 11）⇒ 恒不触发 ⇒ 红
            var meleeUnarmed = ValidActive();
            meleeUnarmed.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.MeleeOnly,
                SkillTypes = "unarmed"
            };
            report = SkillDefV3Lint.LintSingle(meleeUnarmed);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction
                && i.Severity == SkillDefLintSeverity.Red);

            // ③ bow_only + unarmed：同上（旧 bow_only 分支迭代全词表，新词自动入判）
            var bowUnarmed = ValidActive();
            bowUnarmed.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.BowOnly,
                SkillTypes = "unarmed"
            };
            report = SkillDefV3Lint.LintSingle(bowUnarmed);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction);

            // ④ 既有基线不回归：melee_only + bows 仍红；melee_only + clubs 不红
            var meleeBows = ValidActive();
            meleeBows.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.MeleeOnly,
                SkillTypes = "bows,crossbows"
            };
            report = SkillDefV3Lint.LintSingle(meleeBows);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction);

            var meleeClubs = ValidActive();
            meleeClubs.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.MeleeOnly,
                SkillTypes = "clubs,swords,pickaxes"
            };
            report = SkillDefV3Lint.LintSingle(meleeClubs);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction);

            // ⑤ enabled=false ⇒ 全哑（死配置不哨人，与既有闸门同口径）
            var disabled = ValidActive();
            disabled.Enabled = false;
            disabled.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.MeleeOnly,
                SkillTypes = "unarmed"
            };
            report = SkillDefV3Lint.LintSingle(disabled);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RWeaponFilterContradiction);
        }

        private static SkillDefV3 ValidActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（探针统一 CD 5）
                SkillId = "CUST_TEST",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技"
            };
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        // ============================================================================================
        // 辅助：枚举白名单接线自检 + 一次性枚举器
        // ============================================================================================

        private static void AssertWireEqualsAllowed<T>(string field, Func<T, string> toWire)
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet(field, out meta), field);
            var wires = new List<string>();
            foreach (T v in Enum.GetValues(typeof(T))) wires.Add(toWire(v));
            Assert.Equal(Sorted(wires), Sorted(meta.RangeSpec.Allowed));
        }

        private static string[] Sorted(IEnumerable<string> src)
        {
            return src.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }

        // 只可枚举一遍的序列：第二次 GetEnumerator 返回空（复现 LintSet 双重遍历漏撞的缺陷）
        private sealed class OneShotEnumerable : IEnumerable<SkillDefV3>
        {
            private readonly SkillDefV3[] _items;
            private bool _consumed;
            public OneShotEnumerable(SkillDefV3[] items) { _items = items; }
            public IEnumerator<SkillDefV3> GetEnumerator()
            {
                if (_consumed) yield break;
                _consumed = true;
                for (int i = 0; i < _items.Length; i++) yield return _items[i];
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }
    }

    /// <summary>
    /// W2b-8a：本片新接线的 lint 真值表 —— segments 段覆盖四条 / lifetime 值域与软诊断 / passive_link 引用与媒介 /
    /// empower×扩展钩子（R-K8）/ 空放 fallback 补面（闸门 N-b）。每码至少两例（触发 + 不触发），
    /// 并逐码覆盖 enabled=false 全哑（关着的定义是死配置，与 control_dr/empty_cast/empower 同口径）。
    /// </summary>
    public sealed class SkillDefV3LintW2b8aTests
    {
        private static SkillDefV3 Active()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（探针统一 CD 5）
                SkillId = "dd_custom_w2b8a",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技"
            };
        }

        private static Dictionary<string, string> P(params string[] kv)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) map[kv[i]] = kv[i + 1];
            return map;
        }

        private static IEnumerable<SkillDefLintIssue> WithCode(SkillDefLintReport report, string code)
        {
            return report.Issues.Where(i => i.Code == code);
        }

        // ============================================================================================
        // 一、segments.segments[].params（W2b-4 §7.3 闸门裁定口径）
        // ============================================================================================

        // ============================================================================================
        // 二、lifetime「数值或枚举」：词表外红 + 非弹道形态数值黄
        // ============================================================================================

        [Fact]
        public void Lifetime_NumericIgnored_Yellow_OnZoneAndDash_NotOnProjectile()
        {
            // 弹道是数值 lifetime 的唯一消费者 ⇒ 不报
            var projectile = Active();
            projectile.Delivery = SkillDelivery.Projectile;
            projectile.DeliveryParams["lifetime"] = "3";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(projectile).Issues, i => i.Code == SkillDefV3Lint.YLifetimeNumericIgnored);

            // 持续区域 / 位移只认 whileChanneling token ⇒ 数值没人读 ⇒ 黄
            foreach (SkillDelivery shape in new[] { SkillDelivery.PersistentZone, SkillDelivery.DashMove })
            {
                var def = Active();
                def.Delivery = shape;
                def.DeliveryParams["lifetime"] = "3";
                var hits = WithCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YLifetimeNumericIgnored).ToList();
                Assert.Single(hits);
                Assert.Equal(SkillDefLintSeverity.Yellow, hits[0].Severity);
                // 占位符必须被真填（L.F 格式化失败会静默回落键名文本，留下裸 {0}/{1}）
                Assert.DoesNotContain("{", hits[0].Message);
                Assert.Contains("whileChanneling", hits[0].Message);

                var tokenDef = Active();
                tokenDef.Delivery = shape;
                tokenDef.DeliveryParams["lifetime"] = "whileChanneling";
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(tokenDef).Issues, i => i.Code == SkillDefV3Lint.YLifetimeNumericIgnored);
            }

            // enabled=false ⇒ 全哑
            var off = Active();
            off.Enabled = false;
            off.Delivery = SkillDelivery.PersistentZone;
            off.DeliveryParams["lifetime"] = "3";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(off).Issues, i => i.Code == SkillDefV3Lint.YLifetimeNumericIgnored);
        }

        // ============================================================================================
        // 三、passive_link：dangling（跨定义红）+ 媒介撞名（黄）
        // ============================================================================================

        // ============================================================================================
        // 四、F3（R-K8）：delivery=empower × special_handler
        // ============================================================================================

        // ============================================================================================
        // 五、空放 fallback 载荷的 lint 面补齐（闸门 W2b-3 N-b）
        // ============================================================================================

    }
}
