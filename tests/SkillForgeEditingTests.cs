using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——编辑器默认 lint 选项
    /// <see cref="SkillForgeEditing.BudgetLintOptions"/> 读 <c>SkillGovernanceRules.RuntimeLimits</c> 并注入
    /// <c>SkillForgeBudget.Score</c>（→ 额度四键 + 槽帽 resolver），本类还直调 <c>Estimate</c>
    /// ⇒ 必须挂 StaticRuntimeState 串行（写者 = SkillIntegralQuotaConfigTests / SkillGovernanceRuntimeClampTests）。
    /// <para>
    /// 05b2：零件编辑器纯核心层（字段访问真源 / 效果块增删排序 / 四区编辑 / lint 三色 / 另存为）xUnit 契约。
    /// </para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeEditingTests
    {
        // ============================================================================================
        // 字段访问真源：顶层标量/枚举 ↔ 字符串
        // ============================================================================================

        [Fact]
        public void FieldAccess_GetSet_IdentityFields()
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeFieldAccess.SetValue(def, "name", "流星落"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "school", "强攻"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "skill_id", "CUST_A"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "cd", "3.5"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "type", "passive"));

            Assert.Equal("流星落", SkillForgeFieldAccess.GetValue(def, "name"));
            Assert.Equal("强攻", SkillForgeFieldAccess.GetValue(def, "school"));
            Assert.Equal("CUST_A", SkillForgeFieldAccess.GetValue(def, "skill_id"));
            Assert.Equal("3.5", SkillForgeFieldAccess.GetValue(def, "cd"));
            Assert.Equal("passive", SkillForgeFieldAccess.GetValue(def, "type"));
            Assert.Equal(SkillDefKind.Passive, def.Kind);
            Assert.Equal(3.5f, def.Cd);
        }

        [Fact]
        public void FieldAccess_Enum_Invalid_ReturnsFalse()
        {
            var def = new SkillDefV3();
            Assert.False(SkillForgeFieldAccess.SetValue(def, "targeting", "not_a_targeting"));
            Assert.Equal(SkillTargeting.Self, def.Targeting); // 未变
        }

        [Fact]
        public void FieldAccess_Number_Invalid_ReturnsFalse()
        {
            var def = new SkillDefV3 { Cd = 1f };
            Assert.False(SkillForgeFieldAccess.SetValue(def, "cd", "abc"));
            Assert.Equal(1f, def.Cd);
        }

        [Fact]
        public void FieldAccess_ParamSubkey_GetSet()
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeFieldAccess.SetValue(def, "target_params", "5", "radius"));
            Assert.Equal("5", SkillForgeFieldAccess.GetValue(def, "target_params", "radius"));
            Assert.Equal("5", SkillForgeFieldAccess.GetValue(def, "target_params.radius"));
            Assert.Equal("5", def.TargetParams["radius"]);
        }

        [Fact]
        public void FieldAccess_UnsupportedField_ReturnsEmptyAndFalse()
        {
            var def = new SkillDefV3();
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "payloads"));      // 复合字段走专用编辑器
            Assert.False(SkillForgeFieldAccess.SetValue(def, "payloads", "x"));     // 不静默
        }

        // ============================================================================================
        // 效果块增删排序
        // ============================================================================================

        [Fact]
        public void Payload_AddRemoveMove()
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage));
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.Dot));
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.ApplyBuff));
            Assert.Equal(3, def.Payloads.Count);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);

            Assert.True(SkillForgeEditing.MovePayload(def, 0, 2));
            Assert.Equal(SkillPayloadKind.Dot, def.Payloads[0].Kind);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[1].Kind);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[2].Kind);

            Assert.True(SkillForgeEditing.RemovePayload(def, 1));
            Assert.Equal(2, def.Payloads.Count);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[1].Kind);
        }

        [Fact]
        public void Payload_MoveRemove_OutOfRange_ReturnsFalse()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            Assert.False(SkillForgeEditing.MovePayload(def, 0, 5));
            Assert.False(SkillForgeEditing.RemovePayload(def, 5));
            Assert.Single(def.Payloads);
        }

        [Fact]
        public void ClearPayloads_EmptiesAll_AndUndoRestores()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Dot);
            Assert.Equal(2, def.Payloads.Count);

            // 清空前基线快照入撤销栈（模拟面板 AfterEdit 前快照）
            var history = new SkillForgeHistory();
            history.Reset(def);

            Assert.True(SkillForgeEditing.ClearPayloads(def));
            Assert.Empty(def.Payloads);

            // 清空后快照入栈，撤销恢复到清空前（2 个效果块）
            history.Record(def);
            SkillDefV3 restored;
            Assert.True(history.Undo(out restored));
            Assert.Equal(2, restored.Payloads.Count);
            Assert.Equal(SkillPayloadKind.Damage, restored.Payloads[0].Kind);
            Assert.Equal(SkillPayloadKind.Dot, restored.Payloads[1].Kind);
        }

        [Fact]
        public void ClearPayloads_Empty_ReturnsFalse()
        {
            Assert.False(SkillForgeEditing.ClearPayloads(new SkillDefV3())); // 空 payload 不动作
            Assert.False(SkillForgeEditing.ClearPayloads(null));
        }

        // ============================================================================================
        // 四区编辑 + 参数
        // ============================================================================================

        [Fact]
        public void FourZone_SetTargetingDeliveryHandlerPayloadKind()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            SkillForgeEditing.SetTargeting(def, SkillTargeting.EnemyCone);
            SkillForgeEditing.SetDelivery(def, SkillDelivery.Projectile);
            // 模块组装化批 B5b：`death_ward_seal` 已硬退役，本锁改用留存钩子（spawn_obstacle）继续钉
            // 「四区 SetHandler 能写入并被读到」这一行为（与具体钩子无关）。
            SkillForgeEditing.SetHandler(def, SkillSpecialHandler.SpawnObstacle);
            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.Dot));

            Assert.Equal(SkillTargeting.EnemyCone, def.Targeting);
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal(SkillSpecialHandler.SpawnObstacle, def.SpecialHandler);
            Assert.Equal(SkillPayloadKind.Dot, def.Payloads[0].Kind);
        }

        [Fact]
        public void PayloadParam_SetAndRemove()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            Assert.True(SkillForgeEditing.SetPayloadParam(def, 0, "scale", "1.5"));
            Assert.Equal("1.5", def.Payloads[0].Params["scale"]);
            Assert.True(SkillForgeEditing.SetPayloadParam(def, 0, "scale", null));
            Assert.False(def.Payloads[0].Params.ContainsKey("scale"));
        }

        // ============================================================================================
        // lint 三色（身份/获取校验 = 04 lint UI 化；主动缺流派红、fixed_ring=7 红）
        // ============================================================================================

        [Fact]
        public void LintForEdit_ActiveMissingSchool_Red()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_A",
                WuhunId = "W01",
                Name = "测",
            };
            var report = SkillForgeEditing.LintForEdit(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RActiveSchoolRequired && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintForEdit_FixedRing7_Red()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_A",
                WuhunId = "W01",
                Name = "测",
                School = "强攻",
                FixedRing = 7,
            };
            var report = SkillForgeEditing.LintForEdit(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RFixedRing7 && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void LintForEdit_ValidIdentity_CanSave()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_A",
                WuhunId = "W01",
                Name = "测",
                School = "强攻",
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（零耗 0 CD 现为红码 zero_cost_no_pressure）
            };
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            var report = SkillForgeEditing.LintForEdit(def);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void FormatSuggestion_StripsLeading建议_NoDuplicate()
        {
            Assert.Equal("（建议：改到 1-6 或 8-9）", SkillForgeEditing.FormatSuggestion("建议改到 1-6 或 8-9"));
            Assert.Equal("（建议：设为 1..9）", SkillForgeEditing.FormatSuggestion("建议设为 1..9"));
            Assert.Equal("（建议：起一个 4 字以内的名字）", SkillForgeEditing.FormatSuggestion("建议起一个 4 字以内的名字"));
            Assert.Equal("", SkillForgeEditing.FormatSuggestion(""));
            Assert.Equal("", SkillForgeEditing.FormatSuggestion(null));
        }

        // ============================================================================================
        // 另存为模板（04d 单一真源）
        // ============================================================================================

        [Fact]
        public void SaveAsTemplate_DerivesTMPLId_AndMarksSaveAs()
        {
            var def = new SkillDefV3 { SkillId = "CUST_NOVA", Name = "新星" };
            string error;
            var existing = new HashSet<string>(System.StringComparer.Ordinal);
            var t = SkillForgeEditing.SaveAsTemplate(def, existing, out error);
            Assert.Null(error);
            Assert.NotNull(t);
            Assert.Equal("TMPL_NOVA", t.Id);
            Assert.Equal(SkillTemplateSource.SaveAs, t.Source);
            Assert.Same(def, t.Definition);
        }

        [Fact]
        public void SaveAsTemplate_Collision_Suffixes()
        {
            var def = new SkillDefV3 { SkillId = "CUST_NOVA", Name = "新星" };
            var existing = new HashSet<string>(System.StringComparer.Ordinal) { "TMPL_NOVA" };
            string error;
            var t = SkillForgeEditing.SaveAsTemplate(def, existing, out error);
            Assert.NotNull(t);
            Assert.Equal("TMPL_NOVA_2", t.Id);
        }

        [Fact]
        public void SaveAsTemplate_MissingSkillId_ReturnsNull()
        {
            var def = new SkillDefV3 { Name = "无名" };
            string error;
            var t = SkillForgeEditing.SaveAsTemplate(def, new HashSet<string>(), out error);
            Assert.Null(t);
            Assert.NotNull(error);
        }

        // ============================================================================================
        // 已存自定义包装（WrapCustomForCatalog）：预算接 G28 真值 + 预览走 Resolve（尊重手改）
        // ============================================================================================

        [Fact]
        public void WrapCustomForCatalog_SetsG28BudgetTrueValue()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_NOVA", School = "强攻", DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params["type"] = "fire";

            string error;
            var t = SkillForgeEditing.WrapCustomForCatalog(def, new HashSet<string>(System.StringComparer.Ordinal), out error);
            Assert.Null(error);
            Assert.NotNull(t);
            Assert.Equal(SkillForgeIntegralRules.Estimate(def).Total, t.Meta.Budget, 3);
            Assert.Contains("火焰", t.Meta.Preview);
        }

        [Fact]
        public void WrapCustomForCatalog_PreviewRespectsManualDesc()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_NOVA", School = "强攻", DescAuto = false, DisplayDesc = "手改描述" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";

            string error;
            var t = SkillForgeEditing.WrapCustomForCatalog(def, new HashSet<string>(System.StringComparer.Ordinal), out error);
            Assert.NotNull(t);
            Assert.Equal("手改描述", t.Meta.Preview); // desc_auto=false → 取手改 display_desc
        }

        // ============================================================================================
        // 撞名（baseline 碰撞）+ 多段 + 效果块参数展开
        // ============================================================================================

        [Fact]
        public void LintForEdit_BaselineCollision_Red()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W01_1_1",
                WuhunId = "W01",
                Name = "测",
                School = "强攻",
            };
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            var baseline = new HashSet<string>(System.StringComparer.Ordinal) { "W01_1_1" };
            var report = SkillForgeEditing.LintForEdit(def, baseline);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdCollision && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void PayloadParam_GetKeysSorted_AndGetValue()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            SkillForgeEditing.SetPayloadParam(def, 0, "type", "fire");
            SkillForgeEditing.SetPayloadParam(def, 0, "scale", "1.5");
            var keys = SkillForgeEditing.GetPayloadParamKeys(def, 0);
            Assert.Equal(new[] { "scale", "type" }, keys); // Ordinal 升序
            Assert.Equal("fire", SkillForgeEditing.GetPayloadParam(def, 0, "type"));
            Assert.Equal(SkillPayloadKind.Damage, SkillForgeEditing.GetPayloadKind(def, 0));
        }

        [Fact]
        public void InterceptionMessage_RedReport_ReturnsHumanMessage()
        {
            var report = new SkillDefLintReport();
            report.Issues.Add(new SkillDefLintIssue("X", SkillDefLintSeverity.Yellow, "cd", "可能过强", "调低"));
            report.Issues.Add(new SkillDefLintIssue("Y", SkillDefLintSeverity.Red, "fixed_ring", "第7环保留真身，不能设为7", "改 1..6 或 8..9"));
            string msg = SkillForgeEditing.InterceptionMessage(report);
            Assert.StartsWith("保存被拦截：", msg);
            Assert.Contains("第7环", msg);
            Assert.Contains("建议：", msg);
        }

        [Fact]
        public void InterceptionMessage_SaveableOrNull_ReturnsEmpty()
        {
            Assert.Equal("", SkillForgeEditing.InterceptionMessage(null));
            var ok = new SkillDefLintReport();
            ok.Issues.Add(new SkillDefLintIssue("Z", SkillDefLintSeverity.Yellow, "cd", "可能过强", null));
            Assert.Equal("", SkillForgeEditing.InterceptionMessage(ok));
        }

        // ============================================================================================
        // 23 单：卡片选中组切换 / 参数前缀读写 / 排序边界置灰 / 选中下标重映射 / 相位钩子编辑
        // ============================================================================================

        [Fact]
        public void ParamGroupOf_MapsFiveCardKinds()
        {
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.TargetingParams, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Targeting));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.DeliveryParams, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Delivery));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.Payload, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Payload));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.SpecialHandler, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Handler));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.PhaseHooks, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Phase));
        }

        [Fact]
        public void StageMainEnumFieldOf_MapsTargetingDelivery()
        {
            // D3：固定阶段卡主枚举分派——点瞄准卡先渲染 targeting 下拉，点投送卡先渲染 delivery 下拉。
            Assert.Equal("targeting", SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Targeting));
            Assert.Equal("delivery", SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Delivery));
            Assert.Null(SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Payload));
            Assert.Null(SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Handler));
            Assert.Null(SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Phase));
        }

        [Fact]
        public void StageParamGroup_Content_TargetingHasEnumAndDict()
        {
            // D3：参数组内容——瞄准组 = targeting 主枚举 + target_params 字典；投送组 = delivery 主枚举 + delivery_params 字典。
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.TargetingParams, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Targeting));
            Assert.Equal("targeting", SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Targeting));
            Assert.Equal("target_params.", SkillForgeEditing.ParamDictPrefixOf(SkillForgeCardKind.Targeting));

            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.DeliveryParams, SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Delivery));
            Assert.Equal("delivery", SkillForgeEditing.StageMainEnumFieldOf(SkillForgeCardKind.Delivery));
            Assert.Equal("delivery_params.", SkillForgeEditing.ParamDictPrefixOf(SkillForgeCardKind.Delivery));
        }

        [Fact]
        public void IsStageMainEnumField_OnlyTargetingDelivery()
        {
            // D3：切换主枚举后需刷新参数字典区的判定（targeting/delivery 才为 true）。
            Assert.True(SkillForgeEditing.IsStageMainEnumField("targeting"));
            Assert.True(SkillForgeEditing.IsStageMainEnumField("delivery"));
            Assert.False(SkillForgeEditing.IsStageMainEnumField("school"));
            Assert.False(SkillForgeEditing.IsStageMainEnumField(""));
            Assert.False(SkillForgeEditing.IsStageMainEnumField(null));
        }

        [Fact]
        public void ParamEnumOptions_AndChineseLabels()
        {
            // 26b：枚举式参数键 → 选项词表 + 中文映射（填写式枚举改真下拉框的选项真源）
            var dmg = SkillForgeEditing.ParamEnumOptions("type");
            Assert.Equal(10, dmg.Count);
            Assert.Equal("雷电", SkillForgeFieldLabels.ParamValue("type", "lightning"));
            Assert.Equal("减速", SkillForgeFieldLabels.ParamValue("stat", "slow"));

            var pat = SkillForgeEditing.ParamEnumOptions("pattern");
            Assert.Equal(5, pat.Count);
            Assert.Equal("月牙", SkillForgeFieldLabels.ParamValue("pattern", "crescent"));

            Assert.Equal(3, SkillForgeEditing.ParamEnumOptions("resource").Count);
            Assert.Equal("魂力", SkillForgeFieldLabels.ParamValue("resource", "spirit"));

            // M8-08 b 片：位移模式由 4 态扩到 9 态（跳跃/冲撞/换位/拉拽/传送门），选项真源跟随 TraversalRules.ModeWireNames
            Assert.Equal(Enum.GetValues(typeof(SpecialTraversalMode)).Length, SkillForgeEditing.ParamEnumOptions("mode").Count);
            Assert.Equal("凌空俯冲", SkillForgeFieldLabels.ParamValue("mode", "sky_dive"));

            // 非枚举键返回 null（走 Number/Text 输入）
            Assert.Null(SkillForgeEditing.ParamEnumOptions("radius"));
            Assert.Null(SkillForgeEditing.ParamEnumOptions(null));
        }

        [Fact]
        public void IsNumericAndFlagParamKey_AreSingleSourceAndDisjoint()
        {
            // 27i refine：数值键与 flag 键单一真源且不重叠；符号键两者均否
            Assert.True(SkillParamRules.IsNumericParamKey("radius"));
            Assert.True(SkillParamRules.IsNumericParamKey("weapon_scale"));
            Assert.True(SkillParamRules.IsNumericParamKey("scale"));
            Assert.False(SkillParamRules.IsNumericParamKey("stat"));
            Assert.False(SkillParamRules.IsNumericParamKey("pattern"));

            Assert.True(SkillParamRules.IsFlagParamKey("lock_move"));
            Assert.True(SkillParamRules.IsFlagParamKey("follow_caster"));
            Assert.False(SkillParamRules.IsFlagParamKey("radius"));
            Assert.False(SkillParamRules.IsFlagParamKey("pattern"));

            // 两集不重叠：flag 键不是数值键，反之亦然
            Assert.False(SkillParamRules.IsNumericParamKey("lock_move"));
            Assert.False(SkillParamRules.IsFlagParamKey("radius"));
        }

        [Fact]
        public void IsNumericAndFlagParamKey_AreMutuallyExclusiveAcrossAllWhitelistKeys()
        {
            // 27i refine：遍历 target/delivery/payload 三字典白名单键，任一键不得同入数值键集与 flag 键集
            var all = new List<string>();
            all.AddRange(SkillParamRules.TargetParamKeys);
            all.AddRange(SkillParamRules.DeliveryParamKeys);
            all.AddRange(SkillParamRules.PayloadParamKeys);
            foreach (string key in all)
            {
                Assert.False(SkillParamRules.IsNumericParamKey(key) && SkillParamRules.IsFlagParamKey(key),
                    "键 '" + key + "' 同时落入数值键集与 flag 键集");
            }
        }

        [Fact]
        public void TryAddParamDictEntry_CommitDuplicateAndEmpty()
        {
            // D4：字典添加键值行 commit / 空 key 拒绝 / 重复 key 拒绝不覆盖
            var def = new SkillDefV3();
            var kind = SkillForgeCardKind.Targeting;
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyKey, SkillForgeEditing.TryAddParamDictEntry(def, kind, "", "1"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyKey, SkillForgeEditing.TryAddParamDictEntry(def, kind, null, "1"));

            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added, SkillForgeEditing.TryAddParamDictEntry(def, kind, "radius", "5"));
            Assert.Equal("5", def.TargetParams["radius"]);

            Assert.Equal(SkillForgeEditing.ParamDictAddResult.DuplicateKey, SkillForgeEditing.TryAddParamDictEntry(def, kind, "radius", "9"));
            Assert.Equal("5", def.TargetParams["radius"]); // 重复不覆盖

            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added, SkillForgeEditing.TryAddParamDictEntry(def, SkillForgeCardKind.Delivery, "duration", "4"));
            Assert.Equal("4", def.DeliveryParams["duration"]);

            Assert.Equal(SkillForgeEditing.ParamDictAddResult.InvalidKind, SkillForgeEditing.TryAddParamDictEntry(def, SkillForgeCardKind.Payload, "x", "1"));

            // 27i：禁写空值——未填不入（空/纯空格拒绝，不落空串进字典）
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyValue, SkillForgeEditing.TryAddParamDictEntry(def, kind, "range", ""));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyValue, SkillForgeEditing.TryAddParamDictEntry(def, kind, "range", "  "));
            Assert.False(def.TargetParams.ContainsKey("range"));
        }

        [Fact]
        public void TryAddPayloadParam_CommitDuplicateAndEmpty()
        {
            // 26b：#5 payload 添加与字典添加同构（空 key / 重复 key 拒绝 / 成功）
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyKey, SkillForgeEditing.TryAddPayloadParam(def, 0, "", "1"));
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added, SkillForgeEditing.TryAddPayloadParam(def, 0, "scale", "1.5"));
            Assert.Equal("1.5", def.Payloads[0].Params["scale"]);
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.DuplicateKey, SkillForgeEditing.TryAddPayloadParam(def, 0, "scale", "2.0"));
            Assert.Equal("1.5", def.Payloads[0].Params["scale"]); // 重复不覆盖
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.InvalidKind, SkillForgeEditing.TryAddPayloadParam(def, 5, "x", "1"));

            // 27i：禁写空值——未填不入
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyValue, SkillForgeEditing.TryAddPayloadParam(def, 0, "ratio", ""));
            Assert.False(def.Payloads[0].Params.ContainsKey("ratio"));
        }

        [Fact]
        public void SeedParamDefaults_ChannelHoldAndEmpower()
        {
            // D3 真修：主枚举→参数字典种子映射（不锁总数量，防后续加键把测试改脆）
            var ch = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "channel_hold");
            Assert.Equal("4", ch["duration"]);
            Assert.Equal("1", ch["lock_move"]);
            // 片 4c-1（Q19 乙/B18）：反比缩放退役 ⇒ `inverse_target_scale` **不再落种**
            // （落它 = 给每张新建引导卡出厂一个零消费死键；旧卡已存的值仍可编译，白名单留口）。
            Assert.False(ch.ContainsKey("inverse_target_scale"));
            // 28 单 C36（F3 方案 A）：引导态 count **不再落种**——通用引导不读它，读者只在部分 special_handler
            // 钩子里（单源判据 SkillParamRules.IsDeliveryCountConsumedBy，此处不抄名单）；
            // 旧种子 count=12 让新建引导卡出厂就带一个「键在、没人读」的参数；现改为保留键（SeedCarryOverKeys）。
            Assert.False(ch.ContainsKey("count"));
            Assert.Contains("count", SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "channel_hold"));
            // R1c/D3 残余键：充能次数 1 = 旧行为（全形态共享键）
            Assert.Equal("1", ch["charges"]);

            // empower 状态机在顶层 Empower 对象，delivery_params 无种子键
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "empower"));
            // 未知值返回空集合
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "not_a_targeting"));
        }

        [Fact]
        public void RebuildParamDictFor_SwitchDelivery_ClearsAndSeeds()
        {
            // D3 真修：切换主枚举后字典键集变化（清旧键 + 种子新键，兼容键保留）
            var def = new SkillDefV3();
            def.DeliveryParams["duration"] = "4";
            def.DeliveryParams["lock_move"] = "1";
            def.DeliveryParams["inverse_target_scale"] = "1";

            bool changed = SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "persistent_zone");
            Assert.True(changed);
            Assert.Equal("4", def.DeliveryParams["duration"]); // 兼容键保留原值
            Assert.Equal("1", def.DeliveryParams["tick_interval"]);
            Assert.Equal("5", def.DeliveryParams["radius"]);
            // R1c/D3 残余键：持续域专属键落种 = 旧行为缺省（不踩踏触发）+ 全形态 charges=1
            Assert.Equal("0", def.DeliveryParams["trigger_on_enter"]);
            // 区域跟随恢复批（zone-follow，2026-12-20）：`follow_caster` 已恢复现役（meta 行「跟随施法者」），
            // 但落种策略同 toggle_origin = 默认关不落种（开才写 "1"）⇒ 断言不变；切主枚举后它不属于
            // 任何形态的种子/保留集（SeedCarryOverKeys 不含）⇒ 若原本带着会被清掉（spec §10 待确认 1）。
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
            Assert.Equal("1", def.DeliveryParams["charges"]);
            // 不属于新投送形态的键仍然清掉（切换主枚举的本意）
            Assert.False(def.DeliveryParams.ContainsKey("lock_move"));
            Assert.False(def.DeliveryParams.ContainsKey("inverse_target_scale"));
        }

        [Fact]
        public void RebuildParamDictFor_SwitchTargeting_ClearsAndSeeds()
        {
            var def = new SkillDefV3();
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "20";

            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_line");
            // M8-06：瞄准扩展键落种后，enemy_line 的种子键集（不锁数量，防后续加键把测试改脆）
            var seeded = new List<string>(def.TargetParams.Keys);
            seeded.Sort(string.CompareOrdinal);
            // 26973 #5：targeting_phase 只在持续引导形态落种，本 def 是 instant（非引导）⇒ 不写
            // 退役批 R3a：offset / max_height_diff / hover_unit 随不使用 pile 机制退役，不再落种
            Assert.Equal(
                new[]
                {
                    "creature_filter", "include_players", "length", "line_of_sight",
                    "sort_by", "width",
                },
                seeded);
            Assert.False(def.TargetParams.ContainsKey("targeting_phase"));
            Assert.Equal("12", def.TargetParams["length"]);
            Assert.Equal("2", def.TargetParams["width"]);
            Assert.False(def.TargetParams.ContainsKey("radius"));
            Assert.False(def.TargetParams.ContainsKey("range"));
        }

        [Fact]
        public void RebuildParamDictFor_SameEnum_NoChange()
        {
            var def = new SkillDefV3();
            // 先按同一主枚举落满种子键（R1c 后种子集会随缺省键增多，直接断言 3 键会改脆）
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "channel_hold");
            int seeded = def.DeliveryParams.Count;
            Assert.False(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "channel_hold"));
            Assert.Equal(seeded, def.DeliveryParams.Count);
        }

        [Fact]
        public void SeedParamKeys_AndPayloadParamKeyCandidates_Sorted()
        {
            // D4：添加行下拉候选（种子键/白名单，有序）
            var stage = SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "channel_hold");
            // R1c：+ charges（全形态）/ count（引导态蓄剑上限）/ delay（保留键也进候选，才加得进来），仍为 Ordinal 升序
            Assert.Equal(new[] { "charges", "count", "delay", "duration", "lock_move" }, stage);
            Assert.Empty(SkillForgeEditing.SeedParamKeys(SkillForgeCardKind.Delivery, "empower"));

            var payload = SkillForgeEditing.PayloadParamKeyCandidates(SkillPayloadKind.Damage);
            Assert.Contains("scale", payload);
            Assert.Contains("type", payload);
            // R3a2：`falloff` 已从全局表摘除 ⇒ damage 候选里不再有它
            Assert.DoesNotContain("falloff", payload);
            Assert.Contains("composition", payload);
            // 有序（kind 过滤版仍是升序；全白名单计数不再经无参版断言，收口片已删该死代码）
            for (int i = 1; i < payload.Count; i++)
            {
                Assert.True(string.CompareOrdinal(payload[i - 1], payload[i]) <= 0);
            }
        }

        [Fact]
        public void IsParamKeyVisibleInTier_SingleTierShowsEverything()
        {
            // 批 C P3a（2026-12-11 单档化，翻面）：D6 的「基础档只显高频键」已随三档切换器退役。
            // 唯一一档 = 全参数可见（尘拍「全参数可见 = 计价面 + 诚实闸门」）⇒ 函数恒 true，
            // 连过去基础/高级都藏的专家键也必须可见。
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("radius"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("duration"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("scale"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("lock_move"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("inverse_target_scale"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier("window_type"));
            Assert.True(SkillForgeEditing.IsParamKeyVisibleInTier(""));
            // 归属语义：legacy 退役批 R3b-2b swing_launch 真删 ⇒ 专家档键原仅 swing 窗口四键
            // （SkillSwingLaunchRules.WindowType/Time/Count/Repeat），源随文件整删 ⇒ s_expertParamKeys 空表，
            // window_type 不再是专家档 delivery 键（empower 的 window_type 在顶层 Empower 对象，另域）。
            Assert.False(SkillForgeEditing.IsExpertParamKey("window_type"));
            Assert.False(SkillForgeEditing.IsExpertParamKey("lock_move"));
        }

        [Fact]
        public void DropdownSortingTarget_AbovePreviewBand()
        {
            // D3：下拉浮层排序随 InventoryGui 抬升（预览带之上），不写死 600 被面板/预览卡压住
            int invGui = 551;
            int dropdown = SkillForgeEditing.DropdownSortingTarget(invGui);
            int preview = PhantomChoiceSorting.Raise(invGui,
                PhantomChoiceSorting.Margin + PhantomChoiceSorting.PreviewBandDelta,
                PhantomChoiceSorting.Fallback + PhantomChoiceSorting.PreviewBandDelta);
            Assert.True(dropdown > preview); // 下拉 > 预览卡
            Assert.Equal(641, dropdown); // 551+90
            // 写死 600 会被预览 631 压住（回归断言）
            Assert.True(dropdown > 631);
        }

        [Fact]
        public void ParamDictPrefixOf_AndKeys_SortedOrdinal()
        {
            Assert.Equal("target_params.", SkillForgeEditing.ParamDictPrefixOf(SkillForgeCardKind.Targeting));
            Assert.Equal("delivery_params.", SkillForgeEditing.ParamDictPrefixOf(SkillForgeCardKind.Delivery));
            Assert.Null(SkillForgeEditing.ParamDictPrefixOf(SkillForgeCardKind.Payload));

            var def = new SkillDefV3();
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "20";
            var keys = SkillForgeEditing.GetParamDictKeys(def, SkillForgeCardKind.Targeting);
            Assert.Equal(new[] { "radius", "range" }, keys); // Ordinal 升序
        }

        [Fact]
        public void FieldAccess_DeliveryParamsPrefix_GetSetAndRemove()
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery_params.speed", "10"));
            Assert.Equal("10", SkillForgeFieldAccess.GetValue(def, "delivery_params.speed"));
            Assert.Equal("10", def.DeliveryParams["speed"]);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery_params.speed", null));
            Assert.False(def.DeliveryParams.ContainsKey("speed"));
        }

        [Fact]
        public void CanMovePayload_BoundaryAndSingle()
        {
            var def = new SkillDefV3();
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            // 单载荷：左移右移均不可
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, -1));
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, 1));

            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Dot);
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.ApplyBuff);
            // 头不可左移、尾不可右移，中间双向可
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, -1));
            Assert.True(SkillForgeEditing.CanMovePayload(def, 0, 1));
            Assert.True(SkillForgeEditing.CanMovePayload(def, 1, -1));
            Assert.True(SkillForgeEditing.CanMovePayload(def, 1, 1));
            Assert.False(SkillForgeEditing.CanMovePayload(def, 2, 1));
            // 非法方向 / 越界
            Assert.False(SkillForgeEditing.CanMovePayload(def, 0, 0));
            Assert.False(SkillForgeEditing.CanMovePayload(def, 5, 1));
        }

        [Fact]
        public void RemapSelectedIndex_MoveLeftAndRight()
        {
            // 右移（0→2）：[0] 到 2；中间 [1..2] 左移一位
            Assert.Equal(2, SkillForgeEditing.RemapSelectedIndex(0, 0, 2));
            Assert.Equal(0, SkillForgeEditing.RemapSelectedIndex(1, 0, 2));
            Assert.Equal(1, SkillForgeEditing.RemapSelectedIndex(2, 0, 2));
            Assert.Equal(3, SkillForgeEditing.RemapSelectedIndex(3, 0, 2)); // 不动
            // 左移（2→0）：[2] 到 0；中间 [0..1] 右移一位
            Assert.Equal(0, SkillForgeEditing.RemapSelectedIndex(2, 2, 0));
            Assert.Equal(1, SkillForgeEditing.RemapSelectedIndex(0, 2, 0));
            Assert.Equal(2, SkillForgeEditing.RemapSelectedIndex(1, 2, 0));
            Assert.Equal(3, SkillForgeEditing.RemapSelectedIndex(3, 2, 0)); // 不动
            // 未选中（-1）不变
            Assert.Equal(-1, SkillForgeEditing.RemapSelectedIndex(-1, 0, 2));
        }

        [Fact]
        public void PhaseHooks_AddRemoveAndEdit()
        {
            var def = new SkillDefV3();
            Assert.Equal(0, SkillForgeEditing.GetPhaseHookCount(def));
            Assert.True(SkillForgeEditing.AddPhaseHook(def));
            Assert.True(SkillForgeEditing.AddPhaseHook(def));
            Assert.Equal(2, SkillForgeEditing.GetPhaseHookCount(def));
            Assert.Equal("cast", SkillForgeEditing.GetPhaseHookPhase(def, 0));
            Assert.True(SkillForgeEditing.SetPhaseHookPhase(def, 0, "impact"));
            Assert.Equal("impact", SkillForgeEditing.GetPhaseHookPhase(def, 0));
            Assert.True(SkillForgeEditing.SetPhaseHookDelay(def, 0, 1.5f));
            Assert.True(SkillForgeEditing.SetPhaseHookTick(def, 0, 0.25f));
            Assert.Equal(1.5f, SkillForgeEditing.GetPhaseHookDelay(def, 0));
            Assert.Equal(0.25f, SkillForgeEditing.GetPhaseHookTick(def, 0));
            Assert.False(SkillForgeEditing.SetPhaseHookDelay(def, 0, -1f)); // 负值拒绝
            Assert.True(SkillForgeEditing.RemovePhaseHook(def, 0));
            Assert.Equal(1, SkillForgeEditing.GetPhaseHookCount(def));
            Assert.False(SkillForgeEditing.RemovePhaseHook(def, 5)); // 越界
        }
    }
}
