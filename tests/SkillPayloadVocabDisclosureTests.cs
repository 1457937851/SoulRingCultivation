using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R2-D1（工单 28 批二）：**词表披露批** —— C18 `break_terrain:type` 封词表 / C19 `flag` 四字面量单源 /
    /// C20 `mark` 子语义披露 / C25 `flag`+`type` 值域红（R2-C 显式留白的 portion）。
    ///
    /// 三条断环（修复前实测）：
    ///  1. **C19**：`set_cd`/`override_cd`/`cooldown`/`reset_cd` 只活在消费点与描述层各自的字符串比较里
    ///     ⇒ 无词表、无下拉、lint 不查；拼错 = 静默存了个没人读的标记（技能照存、试放零提示）。
    ///  2. **C18**：`SkillPrimitivePlan.TryBuildPayload` 没有 BreakTerrain 分支 ⇒ 编译期不校验；
    ///     而地形消费端只认 4 值 + `default: blunt`，于是 `type=fire` 静默变成钝击（合法伤害类型、无效破土类型）。
    ///  3. **C20**：`mark` 的阈值/每击层数/引爆倍率分别读 `max_stacks`/`amount`/`scale`（通用键换义），
    ///     描述层 0 处 mark 文案 ⇒ 玩家把 `max_stacks` 当「叠加上限」填，永远等不到引爆。
    ///
    /// 本文件锁五件事：
    ///  ① 四个词表值（4 个 flag / 4 个破土类型）逐值可用，且与消费端/编辑器/种子同源（源码锁 + 行为锁）；
    ///     —— 但 `flag` **值行不进下拉**（R2-D1-r2：闭环下拉会封死新建世界钩子旗标，违「缺省=旧行为」），
    ///     词表只供 lint / 描述 / 中文标签 / 落种；
    ///  ② 坏值必红（人话 + 建议值），自由世界钩子旗标照旧放行（缺省=旧行为，基线 15 行零命中）；
    ///  ③ `mark` 描述文案讲结果（叠 N 层引爆 / 只累积不引爆 / 未配引爆伤害），lint 两条黄字到位；
    ///  ④ 单源纪律：字面量只许活在词表类里（消费端/描述层出现引号字面量即红）；
    ///  ⑤ 文档同步：参数契约 §5.4 不再写「flag/type 归 R2-D 另批」。
    /// </summary>
    public sealed class SkillPayloadVocabDisclosureTests
    {
        // ============================================================================================
        // C19 · flag 四字面量单源
        // ============================================================================================

        [Fact]
        public void C19_FlagVocabulary_HasExactlyFourWireNamesAndRoundTrips()
        {
            Assert.Equal(4, SkillCooldownFlagVocabulary.Names.Count);
            Assert.Equal(new[] { "set_cd", "override_cd", "cooldown", "reset_cd" },
                SkillCooldownFlagVocabulary.Names.ToArray());

            foreach (string wire in SkillCooldownFlagVocabulary.Names)
            {
                SkillCooldownFlag flag;
                Assert.True(SkillCooldownFlagVocabulary.TryParse(wire, out flag), wire);
                Assert.Equal(wire, SkillCooldownFlagVocabulary.ToWire(flag));   // 线名单源 = Names 下标
            }

            // 两档语义：设 CD 三别名 / 清 CD 一值
            Assert.True(SkillCooldownFlagVocabulary.IsSet(SkillCooldownFlag.SetCd));
            Assert.True(SkillCooldownFlagVocabulary.IsSet(SkillCooldownFlag.OverrideCd));
            Assert.True(SkillCooldownFlagVocabulary.IsSet(SkillCooldownFlag.Cooldown));
            Assert.True(SkillCooldownFlagVocabulary.IsReset(SkillCooldownFlag.ResetCd));
            Assert.False(SkillCooldownFlagVocabulary.IsSet(SkillCooldownFlag.ResetCd));
            Assert.Equal(SkillCostRules.CdOp.Set, SkillCooldownFlagVocabulary.ImpliedCdOp(SkillCooldownFlag.SetCd));
            Assert.Equal(SkillCostRules.CdOp.Reset, SkillCooldownFlagVocabulary.ImpliedCdOp(SkillCooldownFlag.ResetCd));

            // 大小写敏感：运行期是精确比较，校验不得比运行时宽
            SkillCooldownFlag ignored;
            Assert.False(SkillCooldownFlagVocabulary.TryParse("SET_CD", out ignored));
            Assert.False(SkillCooldownFlagVocabulary.TryParse("", out ignored));
        }

        [Theory]
        [InlineData("set_cd2")]
        [InlineData("setcd")]
        [InlineData("reset_cds")]
        [InlineData("overide_cd")]
        [InlineData("set_cooldown")]
        [InlineData("cooldwon")]
        [InlineData("CD")]
        public void C19_Lint_CdFlagTypo_IsRed(string typo)
        {
            // 这就是「拼错静默变成 0 效果」的入口：运行期精确比较，拼错既不报错也不生效
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", typo, "cooldown", "12"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("形似冷却 flag 但不在词表内", issue.Message);
            Assert.Contains("set_cd", issue.Suggestion);      // 建议值来自词表本身（不是第二份名单）
            Assert.Contains("reset_cd", issue.Suggestion);
            Assert.Contains("世界钩子", issue.Suggestion);    // 告诉玩家自由标记名的合法出路
        }

        [Theory]
        [InlineData("set_cd")]
        [InlineData("override_cd")]
        [InlineData("cooldown")]
        [InlineData("reset_cd")]
        public void C19_Lint_EachVocabularyName_IsNotRed(string wire)
        {
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", wire, "cooldown", "12"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Theory]
        [InlineData("w15_ore_bonus")]
        [InlineData("w16_repair_all")]
        [InlineData("w17_harvest")]
        [InlineData("blood_sausage")]
        [InlineData("totally_made_up_flag")]
        public void C19_Lint_FreeWorldHookFlag_StaysGreen_LegacyZeroChange(string hook)
        {
            // 基线 15 行 set_cooldown_or_flag 全是世界钩子旗标：词表不能收成封闭枚举去拦一切取值。
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", hook, "value", "1"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C19_FlagValue_RedOnlyInSetCooldownBlock()
        {
            // flag 只被 set_cooldown_or_flag 消费：其它 kind 写 flag 由 per-kind 白名单拒红（不叠第二条值域红）
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, "flag"));
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.SetCooldownOrFlag, "flag"));
        }

        [Fact]
        public void C19_FlagValueRow_IsFreeText_NotClosedDropdown()
        {
            // R2-D1-r2（refine#2）：flag 值行**恢复自由文本**——flag 双重用途（冷却四值 + 自由世界钩子标记名），
            // 返回 null ⇒ 面板走 else 分支渲染 InputField（旧行为），新建钩子旗标能直接手打。
            Assert.Null(SkillForgeEditing.ParamEnumOptions("flag"));
            Assert.Null(SkillForgeEditing.ParamEnumOptions("flag", SkillPayloadKind.SetCooldownOrFlag));

            // 反断言（缺省=旧行为）：自由钩子名不经下拉候选集，就没有「被选项集拦住」这条路径——
            // 它仍然是可输入的值，且 lint 照旧放行（拼错冷却才会红，见 C25）。
            foreach (string hook in new[] { "w15_ore_bonus", "w16_repair_all", "w17_harvest", "blood_sausage", "totally_made_up_flag" })
            {
                Assert.Null(SkillForgeEditing.ParamEnumOptions("flag"));          // 无下拉 = 无候选集可拦
                var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", hook, "value", "1"));
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }

            // 源码锁正反：编辑器侧 flag 绝不再返回词表（单词表本体不动，仍供 lint/描述/中文标签/落种）
            string editing = ReadSource("src", "Core", "SkillForgeEditing.cs");
            Assert.Contains("case \"flag\": return null;", editing);
            Assert.DoesNotContain("case \"flag\": return SkillCooldownFlagVocabulary.Names;", editing);
            Assert.DoesNotContain("case \"flag\": return SkillCooldownFlagVocabulary", editing);
            // 批 C P3c（撤专家 raw）：原面板接线锁的两条改为一条——
            // `var enumOpts = SkillForgeEditing.ParamEnumOptions(key, …)` 住在已删的「添加参数行」里，
            // 现在**没有任何按 key 现造枚举下拉的入口**（meta 行的枚举值来自 meta.EnumValues，不带自由文本键）。
            // 留下的那条 InputField 分支仍要存在：flag 值是不可枚举的自由文本，meta 侧只能给输入框（不能给下拉）。
            string panel = ReadSource("src", "SkillForgePanel.cs");
            Assert.Contains("row.Input = BuildControlInput(row.Root, \"Input\",", panel);
            Assert.DoesNotContain("ParamEnumOptions(key,", panel);

            // 词表仍单源供 lint / 描述 / 中文标签（本单不动这四条链）
            Assert.Equal(4, SkillCooldownFlagVocabulary.Names.Count);
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", ReadSource("src", "Core", "SkillForgeDescription.cs"));
            Assert.Equal("立即清空冷却", SkillForgeFieldLabels.ParamValue("flag", "reset_cd"));
            Assert.Equal("冷却改为指定秒数", SkillForgeFieldLabels.ParamValue("flag", "set_cd"));
            Assert.Equal("w15_ore_bonus", SkillForgeFieldLabels.ParamValue("flag", "w15_ore_bonus"));
        }

        [Fact]
        public void C19_SeedDefault_ComesFromVocabulary()
        {
            // 四链④：落种缺省值也必须是词表成员（不是手写线名）
            var seeds = PayloadRequiredKeys.ForKind(SkillPayloadKind.SetCooldownOrFlag);
            Assert.Single(seeds);
            Assert.Equal("flag", seeds[0].Key);
            Assert.Contains(seeds[0].DefaultValue, SkillCooldownFlagVocabulary.Names);
        }

        [Fact]
        public void C19_SingleSource_ConsumerAndDescriptionHoldNoLiteral()
        {
            // 「同语义两处各写」反证锁：四个线名只许活在词表类里（注释里的裸词不算，这里查带引号的字面量）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.DoesNotContain("\"set_cd\"", executor);
            Assert.DoesNotContain("\"override_cd\"", executor);
            Assert.DoesNotContain("\"reset_cd\"", executor);
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", executor);
            Assert.Contains("SkillCooldownFlagVocabulary.IsSet(", executor);
            Assert.Contains("SkillCooldownFlagVocabulary.IsReset(", executor);

            string description = ReadSource("src", "Core", "SkillForgeDescription.cs");
            Assert.DoesNotContain("\"set_cd\"", description);
            Assert.DoesNotContain("\"reset_cd\"", description);
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", description);

            string labels = ReadSource("src", "Core", "SkillForgeFieldLabels.cs");
            Assert.DoesNotContain("\"set_cd\"", labels);
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", labels);

            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.DoesNotContain("\"set_cd\"", lint);
            Assert.Contains("SkillCooldownFlagVocabulary.LooksLikeCooldownAttempt(", lint);
        }

        [Fact]
        public void C19_Description_StillNamesCooldownResult()
        {
            // 描述层改读词表后，四种 flag 的结果文案不变（讲结果：设为 N 秒 / 立即结束 / 自由标记回显）
            Assert.Contains("冷却时间设为 12 秒", SkillForgeDescription.Generate(CooldownDef("set_cd", "12")));
            Assert.Contains("冷却立即结束", SkillForgeDescription.Generate(CooldownDef("reset_cd", null)));
            Assert.Contains("冷却时间设为 7 秒", SkillForgeDescription.Generate(CooldownDef("override_cd", "7")));
            Assert.Contains("设置标记「w15_ore_bonus」", SkillForgeDescription.Generate(CooldownDef("w15_ore_bonus", null)));
        }

        // ============================================================================================
        // C18 · break_terrain:type 封词表
        // ============================================================================================

        [Fact]
        public void C18_Vocabulary_ExposesExactlyFourAcceptedTypes()
        {
            Assert.Equal(4, SkillBreakTerrainTypeVocabulary.Names.Count);
            foreach (string wire in SkillBreakTerrainTypeVocabulary.Names)
            {
                SkillDamageType type;
                Assert.True(SkillBreakTerrainTypeVocabulary.TryParse(wire, out type), wire);
                Assert.Equal(wire, SkillBreakTerrainTypeVocabulary.ToWire(type));
            }
            Assert.True(SkillBreakTerrainTypeVocabulary.TryParse("CHOP", out _));   // 大小写不敏感 = 消费端 ToLowerInvariant 口径

            // 其余伤害类型会被消费端当成钝击（RejectedWireList 由「伤害类型词表 ∖ 接受集」现算，不是手抄名单）
            string rejected = SkillBreakTerrainTypeVocabulary.RejectedWireList;
            foreach (string wire in new[] { "blunt", "spirit", "fire", "frost", "lightning", "poison" })
            {
                SkillDamageType parsed;
                Assert.False(SkillBreakTerrainTypeVocabulary.TryParse(wire, out parsed), wire);
                Assert.Contains(wire, rejected);
            }
        }

        [Fact]
        public void C18_Consumer_AcceptsExactlyTheFourVocabularyValues()
        {
            // 接受集与消费端 switch 双向锁：词表里每一项消费端必须有分支；消费端不许有词表外的分支
            string provider = ReadSource("src", "SkillTargetProvider.cs");
            int at = provider.IndexOf("private static HitData BuildTerrainHit(", StringComparison.Ordinal);
            Assert.True(at > 0, "SkillTargetProvider 里找不到 BuildTerrainHit");
            string body = provider.Substring(at, 1200);

            foreach (string wire in SkillBreakTerrainTypeVocabulary.Names)
            {
                Assert.Contains("case \"" + wire + "\":", body);
            }
            foreach (string wire in new[] { "blunt", "spirit", "fire", "frost", "lightning", "poison" })
            {
                Assert.DoesNotContain("case \"" + wire + "\":", body);
            }
            Assert.Contains("default:", body);   // 兜底分支（未写 type / 无 type 时按材质默认走）
        }

        [Theory]
        [InlineData("fire")]
        [InlineData("frost")]
        [InlineData("blunt")]
        [InlineData("spirit")]
        [InlineData("lightning")]
        [InlineData("poison")]
        public void C18_Lint_NonTerrainType_IsRed(string bad)
        {
            var def = Def(Payload(SkillPayloadKind.BreakTerrain, "radius", "6", "type", bad));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在破土类型词表内", issue.Message);
            Assert.Contains("chop", issue.Suggestion);
            Assert.Contains("钝击", issue.Suggestion);
        }

        [Theory]
        [InlineData("chop")]
        [InlineData("pickaxe")]
        [InlineData("slash")]
        [InlineData("pierce")]
        public void C18_Plan_Compile_AcceptsEachVocabularyValue(string wire)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row("break_terrain:radius=6,type=" + wire), out plan, out error), wire + " → " + error);
            PayloadPlan p = FindPayload(plan, SkillPayloadKind.BreakTerrain);
            Assert.Equal(wire, p.TypeRaw);
        }

        [Fact]
        public void C18_Plan_Compile_RejectsNonTerrainType()
        {
            // 修复前：TryBuildPayload 无 BreakTerrain 分支 ⇒ type=fire 编译通过、运行时静默落钝击
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(Row("break_terrain:radius=6,type=fire"), out plan, out error));
            Assert.Contains("不在破土类型词表内", error);
            Assert.Contains("chop", error);
        }

        [Fact]
        public void C18_Plan_Compile_AbsentType_KeepsLegacyBehavior()
        {
            // 缺省 = 不写 type = 旧行为（消费端按材质默认：树 chop / 矿 pickaxe / 其它 blunt）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row("break_terrain:radius=6"), out plan, out error), error);
            Assert.Null(FindPayload(plan, SkillPayloadKind.BreakTerrain).TypeRaw);
        }

        [Fact]
        public void C18_EditorDropdown_SplitsByPayloadKind()
        {
            // 以前 type 下拉不分 kind，一律 10 个伤害类型 ⇒ break_terrain 里 6 个选项是「写了没人读」
            Assert.Equal(SkillBreakTerrainTypeVocabulary.Names,
                SkillForgeEditing.ParamEnumOptions("type", SkillPayloadKind.BreakTerrain));
            Assert.Equal(SkillCleanseVocabulary.Names,
                SkillForgeEditing.ParamEnumOptions("type", SkillPayloadKind.Cleanse));
            Assert.Equal(SkillDamageTypeVocabulary.Names,
                SkillForgeEditing.ParamEnumOptions("type", SkillPayloadKind.Damage));
            Assert.Equal(SkillDamageTypeVocabulary.Names, SkillForgeEditing.ParamEnumOptions("type"));   // 无 kind = 旧行为
            // R4a：`secondary_type` 键已真删 ⇒ 连下拉分供都没有了（非枚举键一律返回 null）
            Assert.Null(SkillForgeEditing.ParamEnumOptions("secondary_type"));
        }

        [Fact]
        public void C18_SingleSource_ReusesDamageTypeVocabulary()
        {
            // 不新造第二套伤害类型表：解析走 SkillDamageTypeVocabulary，本类只声明 4 项接受集
            string vocab = ReadSource("src", "Core", "SkillPayloadVocabularies.cs");
            Assert.Contains("SkillDamageTypeVocabulary.TryParse(", vocab);
            Assert.Contains("SkillDamageTypeVocabulary.Names", vocab);
        }

        // ============================================================================================
        // C20 · mark 子语义披露
        // ============================================================================================

        [Fact]
        public void C20_Description_DisclosesThresholdStackAndBlast()
        {
            // 阈值=max_stacks / 每击层数=amount / 引爆=scale（倍率）—— 三个通用键在标记上换了含义，必须讲出来
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "duration", "8",
                "mark", "burn", "max_stacks", "5", "amount", "2", "scale", "2"));
            string desc = SkillForgeDescription.Generate(def);

            Assert.Contains("「burn」标记", desc);
            Assert.Contains("每击 2 层", desc);
            Assert.Contains("叠到 5 层引爆", desc);
            Assert.Contains("2×", desc);              // 引爆倍率（武器伤害）
        }

        [Fact]
        public void C20_Description_MarkWithoutThreshold_SaysAccumulateOnly()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "value", "30"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("只累积不引爆", desc);
            Assert.Contains("每击 1 层", desc);        // amount 缺省 = 1（与运行期 Math.Max(1, …) 同口径）
            Assert.DoesNotContain("引爆：", desc);
        }

        [Fact]
        public void C20_Description_MarkWithoutBlast_SaysNoDamage()
        {
            // 注：`value` 在 apply_debuff 上同时是减益自身的数值与引爆固定伤害（共用一个键，见 docs §7.3），
            // 所以「未配引爆伤害」只可能出现在 scale/value 都没写的定义上。
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "mark", "burn", "max_stacks", "4"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("叠到 4 层引爆", desc);
            Assert.Contains("未配引爆伤害", desc);
        }

        [Fact]
        public void C20_Description_FixedBlastValue_IsSpokenAsFlatDamage()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "3", "value", "50"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("额外造成 50 点伤害", desc);
        }

        [Fact]
        public void C20_Description_NoMark_LeavesDebuffLineUnchanged()
        {
            // 缺省=旧行为：没有 mark 的减益行一个字都不许多
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff, "stat", "vuln", "value", "0.2", "duration", "5"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.DoesNotContain("标记", desc);
            Assert.DoesNotContain("引爆", desc);
        }

        [Fact]
        public void C20_Lint_MarkWithoutThreshold_IsYellow()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "scale", "2"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YMarkWithoutThreshold);
            Assert.Contains("没有引爆阈值", issue.Message);
            Assert.Contains("max_stacks", issue.Message);
            Assert.Contains("max_stacks", issue.Suggestion);
        }

        [Fact]
        public void C20_Lint_MarkWithoutBlast_IsYellow()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "mark", "burn", "max_stacks", "4"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YMarkWithoutBlast);
            Assert.Contains("引爆时不会造成任何伤害", issue.Message);
            Assert.Contains("scale", issue.Suggestion);
        }

        [Fact]
        public void C20_Lint_MarkWithValueOnly_IsNotWarned_BecauseValueDoublesAsFlatBlast()
        {
            // 边界：`value` 在 apply_debuff 上就是减益数值，同时被 TryParseMark 当成引爆固定伤害
            // （BlastFlat = value）——所以有 value 时不算「没配引爆伤害」，否则每个带数值的标记减益出厂即黄。
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "4"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);
        }

        [Fact]
        public void C20_Lint_CompleteMark_NoMarkWarning()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "4", "scale", "2"));
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutThreshold);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);
        }

        [Fact]
        public void C20_Baseline_HasNoMarkPayload_SoNoNewWarning()
        {
            // 为什么新黄字对存量零影响：基线四张 CSV 一笔 mark= 都没有（实测 0 命中）
            Assert.Equal(0, CountOf(ReadSource("data", "active_skill_defs.csv"), "mark="));
        }

        // ============================================================================================
        // M8-R4-d/C16 · 引爆双义拆分：新键 mark_blast_flat / mark_blast_scale（旧 value 兼容 + 黄字提示）
        // ============================================================================================

        [Fact]
        public void C16_Description_UsesDedicatedBlastKey_WhileValueStaysDebuffMagnitude()
        {
            // value 仍是减益幅度（0.2 = 20% 易伤），引爆固伤改由专用键给 ⇒ 两者可以分别调
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "4", "mark_blast_flat", "50"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("额外造成 50 点伤害", desc);
            Assert.DoesNotContain("额外造成 0.2", desc);
        }

        [Fact]
        public void C16_Description_LegacyValueAlone_StillReadsAsBlastFlat()
        {
            // 存量定义零变化：只写 value 时描述仍报「额外造成 40 点伤害」（拆分前逐字节同文）
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "40", "mark", "burn", "max_stacks", "4"));
            Assert.Contains("额外造成 40 点伤害", SkillForgeDescription.Generate(def));
        }

        [Fact]
        public void C16_Lint_LegacyValueOnly_GetsDualMeaningYellow_ButNotBlastMissing()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "4"));
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Single(report, SkillDefV3Lint.YMarkValueDualMeaning);
            Assert.Contains("value", issue.Message);
            Assert.Contains("mark_blast_flat", issue.Suggestion);
            // 旧写法仍兼容：有 value ⇒ 依旧不算「没配引爆伤害」（不双黄）
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);
        }

        [Fact]
        public void C16_Lint_DedicatedBlastKey_SilencesDualMeaningYellow()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "4", "mark_blast_flat", "50"));
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkValueDualMeaning);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);
        }

        [Fact]
        public void C16_Lint_MissingBlastSuggestion_UsesDedicatedKeys()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff, "stat", "vuln", "mark", "burn", "max_stacks", "4"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YMarkWithoutBlast);
            // 旧文案教人写 `scale` —— 而 scale 在减益块上会被 per-kind 白名单硬拒（教了就红）
            Assert.Contains("mark_blast_scale", issue.Message);
            Assert.Contains("mark_blast_flat", issue.Suggestion);
        }

        // ============================================================================================
        // R2-D2a · mark 单源收敛（H-1/O-1/O-4）+ 死代码删（H-2）+ 文案失真修
        // ============================================================================================

        [Fact]
        public void D2a_Mark_ThresholdAboveCap_ClampsToRuntimeMax()
        {
            // O-1：运行期 `max_stacks` 被钳到 MarkRules.MaxThreshold（99），描述以前原样打印 150 ⇒ 漂移。
            // 接公开入口后描述必须报钳后值，并把「为什么不是 150」说出来。
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "150", "scale", "2"));
            string desc = SkillForgeDescription.Generate(def);

            Assert.Contains("叠到 " + MarkRules.MaxThreshold + " 层引爆", desc);
            Assert.DoesNotContain("叠到 150 层", desc);
            Assert.Contains("超过上限 " + MarkRules.MaxThreshold + " 按上限计", desc);

            // 钳子不是描述层自己拧的：直接拿运行期公开入口的解析结果对照
            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(
                SkillParamMap.FromDictionary(def.Payloads[0].Params, ""), out sem, out error), error);
            Assert.Equal(MarkRules.MaxThreshold, sem.Mark.Threshold);
        }

        [Fact]
        public void D2a_Mark_ConsumesParsedSemantics_NumbersMirrorPublicEntry()
        {
            // H-1 行为锁：阈值/每击层数/引爆三口径全部照抄 PayloadSemantics.TryParse 的结果
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "mark", "burn", "max_stacks", "7", "amount", "3", "value", "40"));
            string desc = SkillForgeDescription.Generate(def);

            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(
                SkillParamMap.FromDictionary(def.Payloads[0].Params, ""), out sem, out error), error);
            Assert.Contains("每击 " + sem.Mark.StacksPerHit + " 层", desc);
            Assert.Contains("叠到 " + sem.Mark.Threshold + " 层引爆", desc);
            Assert.Contains("额外造成 " + SkillParamSyntax.Fmt(sem.Mark.BlastFlat) + " 点伤害", desc);
        }

        [Fact]
        public void D2a_Mark_SingleSource_NoLocalRecomputeLeft()
        {
            // H-1 源码锁：两处都只吃公开入口；各自重算阈值/引爆的旧代码痕迹必须消失（反证锁）
            string desc = ReadSource("src", "Core", "SkillForgeDescription.cs");
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("PayloadSemantics.TryParse(", desc);
            Assert.Contains("PayloadSemantics.TryParse(", lint);

            Assert.DoesNotContain("HasNum(maxStacks)", desc);                    // 描述层不再自算阈值
            Assert.DoesNotContain("int perHit = HasNum(amount)", desc);          // 也不自算每击层数
            Assert.DoesNotContain("HasNum(scale) && ParseNum(scale) > 0f", desc); // 也不自算引爆伤害
            Assert.DoesNotContain("TryParseNumber(rawBlast", lint);               // lint 不再自算引爆
            Assert.DoesNotContain("TryParseNumber(rawThreshold", lint);           // lint 不再自算阈值

            // 每击层数下限 1 / 阈值封顶 99 都只在运行期实现里：描述层不得自带常量
            Assert.DoesNotContain("if (perHit < 1)", desc);
            Assert.Contains("MarkRules.MaxThreshold", desc);   // 只用于「超过上限」文案，不再用于钳值
        }

        [Fact]
        public void D2a_Mark_ExplicitZeroMaxStacks_DoesNotSayUnwritten()
        {
            // O-4 文案：显式写 0 却报「未写 max_stacks」是失真（描述层与 lint 两处都修）
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "0", "scale", "2"));
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("max_stacks=0，阈值需为正数", desc);
            Assert.DoesNotContain("未写 max_stacks", desc);

            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YMarkWithoutThreshold);
            Assert.Contains("max_stacks=0，阈值需为正数", issue.Message);   // R2-D2a-r2：与描述层同一句（单源）
            Assert.DoesNotContain("未写", issue.Message);
        }

        [Fact]
        public void D2a_Mark_BothHalvesMissing_OnlyOneYellow()
        {
            // O-4：阈值都没有（引爆永远不会发生），再说「引爆不掉血」是重复唠叨 ⇒ 不双黄齐发
            var both = Def(Payload(SkillPayloadKind.ApplyDebuff, "stat", "vuln", "mark", "burn"));
            var report = SkillDefV3Lint.LintSingle(both);
            Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutThreshold);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);

            // 对照（旧行为不变）：阈值有、引爆没写 ⇒ 只黄 2
            var thresholdOnly = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "mark", "burn", "max_stacks", "4"));
            var report2 = SkillDefV3Lint.LintSingle(thresholdOnly);
            Assert.DoesNotContain(report2.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutThreshold);
            Assert.Single(report2.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutBlast);
        }

        [Fact]
        public void D2a_r2_Mark_NonNumericMaxStacks_YieldsRedOnly_DescStaysSilent()
        {
            // 实测口径（推翻工单假设，R2-D2a-r2 核实）：`max_stacks=abc` 会让 `PayloadSemantics.TryParse`
            // **整体失败** —— 它开头有显式的数值键守卫（`map.TryGetFloat("max_stacks")` 失败 ⇒ error +
            // return false，早于 `TryParseMark` 的 `GetFloat("max_stacks", 0f)` fallback）。所以这条路径上：
            //   ① lint 只有红 `param_value_not_number`、**不发黄**（黄字前 `TryParse` 失败就 continue）；
            //   ② 描述层不解释阈值（只说命中叠加什么标记）——原因已由红字说明，不重复吐。
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "abc", "scale", "2"));

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("命中叠加「burn」标记", desc);
            Assert.DoesNotContain("只累积不引爆", desc);   // 语义未知，不猜
            Assert.DoesNotContain("未写 max_stacks", desc);  // 更不能说「未写」

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueNotNumber);   // 红发
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YMarkWithoutThreshold);  // 黄不发

            // 解析入口确实失败（不是靠文案猜的）
            PayloadSemantics sem;
            string error;
            Assert.False(PayloadSemantics.TryParse(
                SkillParamMap.FromDictionary(def.Payloads[0].Params, ""), out sem, out error));

            // 单源解释器自身对「写了但不是数字」也有准说法（API 自洽锁；主路径上由红字负责）
            Assert.Equal("max_stacks=abc，取值无效（不是数字）", MarkRules.DescribeThresholdProblem("abc"));
        }

        [Fact]
        public void D2a_r2_Mark_FractionalMaxStacks_SaysRoundedToZero()
        {
            // 0.4 填的是**正数**，说「阈值需为正数」是失真：真因是 Math.Round(0.4)=0 圆整归零。
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff,
                "stat", "vuln", "value", "0.2", "mark", "burn", "max_stacks", "0.4", "scale", "2"));

            const string reason = "max_stacks=0.4，圆整后为 0（阈值需 ≥1 层）";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains(reason, desc);
            Assert.DoesNotContain("阈值需为正数", desc);
            Assert.Contains(reason, Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YMarkWithoutThreshold).Message);

            // 换算单源（运行期解析与文案共用）：先 >0、再四舍五入、最后封顶 99
            Assert.Equal(0, MarkRules.ComputeThreshold(0.4f));
            Assert.Equal(1, MarkRules.ComputeThreshold(0.6f));
            Assert.Equal(MarkRules.MaxThreshold, MarkRules.ComputeThreshold(150f));
            Assert.Equal(0, MarkRules.ComputeThreshold(-3f));
        }

        [Fact]
        public void D2a_r2_Mark_ThresholdProblemText_HasSingleSource()
        {
            // O-4 单源：描述层与 lint 都调同一个 MarkRules.DescribeThresholdProblem，
            // 文案只许活在 BuffSemanticsRules（两侧不得自带「阈值需为正数」等字样）
            string desc = ReadSource("src", "Core", "SkillForgeDescription.cs");
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            string rules = ReadSource("src", "Core", "BuffSemanticsRules.cs");

            Assert.Contains("MarkRules.DescribeThresholdProblem(", desc);
            Assert.Contains("MarkRules.DescribeThresholdProblem(", lint);
            Assert.Contains("public static string DescribeThresholdProblem(", rules);

            Assert.DoesNotContain("阈值需为正数", desc);
            Assert.DoesNotContain("阈值需为正数", lint);
            Assert.DoesNotContain("FmtLintNum", lint);                       // lint 侧二次格式化已删
            Assert.DoesNotContain("ContainsKey(\"max_stacks\")", desc);      // 描述层 ContainsKey 判据已删
            Assert.Contains("MarkRules.ComputeThreshold(", rules);           // 阈值换算调单源
        }

        [Fact]
        public void D2a_DeadCode_IsSupportedRemoved_ImpliedCdOpIsActuallyCalled()
        {
            // H-2：两处「写了没人调」
            string vocab = ReadSource("src", "Core", "SkillPayloadVocabularies.cs");
            Assert.DoesNotContain("IsSupported", vocab);   // 全仓 0 调用的死方法已删

            string desc = ReadSource("src", "Core", "SkillForgeDescription.cs");
            Assert.Contains("SkillCooldownFlagVocabulary.ImpliedCdOp(", desc);   // 注释指向的真 API 被调用
            Assert.DoesNotContain("IsReset(cdFlag) ? ", desc);                  // 自写的第二套已删

            // 行为锁（缺省=旧行为）：显式 cd_op 优先、空 cd_op 交给 flag 推、add 档读 value
            Assert.Contains("冷却时间设为 9 秒", SkillForgeDescription.Generate(FlagDef(
                "flag", "reset_cd", "cooldown", "9", "cd_op", "set")));
            Assert.Contains("冷却立即结束", SkillForgeDescription.Generate(FlagDef("flag", "reset_cd")));
            Assert.Contains("冷却剩余增加 5 秒", SkillForgeDescription.Generate(FlagDef(
                "flag", "set_cd", "cd_op", "shift", "value", "5")));
        }

        [Fact]
        public void D2a_FlagHint_SaysFillOneOf_NotDropdown()
        {
            // flag 值行已是自由文本（ParamEnumOptions("flag") 返 null、面板渲染 InputField），
            // hint 还说「从下拉里选一个」是失真
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd2", "cooldown", "3"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("填以下之一：", issue.Suggestion);
            Assert.DoesNotContain("下拉", issue.Suggestion);
        }

        [Fact]
        public void D2a_O3_Typo_Fixed()
        {
            // O-3：「兑底」→「兜底」（SkillForgeEditing 全文）、「不再返·返词表」的多字订正为「不再返回词表」
            Assert.DoesNotContain("兑底", ReadSource("src", "Core", "SkillForgeEditing.cs"));
            Assert.Contains("旧行为兜底", ReadSource("src", "Core", "SkillForgeEditing.cs"));
            Assert.Contains("绝不再返回词表", ReadSource("tests", "SkillPayloadVocabDisclosureTests.cs"));
        }

        // ============================================================================================
        // C25 · flag / type 值域红（R2-C 显式留白的 portion）
        // ============================================================================================

        [Theory]
        [InlineData("set_cd2")]
        [InlineData("reset_cd_x")]
        public void C25_FlagKey_BadValue_IsRed(string bad)
        {
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", bad, "cooldown", "3"));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Theory]
        [InlineData(SkillPayloadKind.BreakTerrain, "fire")]
        [InlineData(SkillPayloadKind.Damage, "physical")]
        [InlineData(SkillPayloadKind.Dot, "bogus")]
        [InlineData(SkillPayloadKind.Cleanse, "fire")]
        public void C25_TypeKey_BadValue_IsRed_PerKind(SkillPayloadKind kind, string bad)
        {
            var def = Def(Payload(kind, "radius", "6", "scale", "1", "type", bad));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Theory]
        [InlineData(SkillPayloadKind.BreakTerrain, "pickaxe")]
        [InlineData(SkillPayloadKind.Damage, "fire")]
        [InlineData(SkillPayloadKind.Dot, "poison")]
        [InlineData(SkillPayloadKind.Cleanse, "all")]
        public void C25_TypeKey_GoodValue_IsNotRed_PerKind(SkillPayloadKind kind, string good)
        {
            var def = Def(Payload(kind, "radius", "6", "scale", "1", "duration", "5", "interval", "1", "type", good));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C25_Lint_ReusesVocabularyParsers_NoSecondList()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            // 值域判定全部走词表 TryParse（第二套名单的反证锁）
            Assert.Contains("SkillCooldownFlagVocabulary.TryParse(", lint);
            Assert.Contains("SkillBreakTerrainTypeVocabulary.TryParse(", lint);
            Assert.Contains("SkillCleanseVocabulary.TryParse(", lint);
            Assert.Contains("SkillDamageTypeVocabulary.TryParse(", lint);
            // 词表字面量不许在 lint 里被重新罗列
            Assert.DoesNotContain("new[] { \"set_cd\"", lint);
            Assert.DoesNotContain("new[] { \"chop\"", lint);
        }

        [Fact]
        public void C25_BaselineAndTemplates_GetNoNewFlagOrTypeRed()
        {
            // 缺省=旧行为：505 行基线 + 14 模板不因本批新增的 flag/type 值域红变红
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.Equal(14, archetypes.Count);
            foreach (var template in archetypes)
            {
                if (template == null || template.Definition == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(template.Definition).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
        }

        // ============================================================================================
        // 文档层（参数契约 §5.4 / §8.3）
        // ============================================================================================

        [Fact]
        public void Docs_Section54_NoLongerSaysFlagTypeIsOutOfScope()
        {
            string doc = ReadSource("docs", "参数契约.md");
            Assert.DoesNotContain("不属 R2-C 范围", doc);
            Assert.DoesNotContain("值域归 R2-D 另批", doc);
            Assert.Contains("SkillCooldownFlagVocabulary", doc);
            Assert.Contains("SkillBreakTerrainTypeVocabulary", doc);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 CooldownDef(string flag, string cooldown)
        {
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            payload.Params["flag"] = flag;
            if (cooldown != null) payload.Params["cooldown"] = cooldown;
            return Def(payload);
        }

        /// <summary>`set_cooldown_or_flag` 任选参数搭一个最小定义（flag/cd_op/value 组合用）。</summary>
        private static SkillDefV3 FlagDef(params string[] kv)
        {
            return Def(Payload(SkillPayloadKind.SetCooldownOrFlag, kv));
        }

        /// <summary>最小可存定义（只测值域/文案规则，不夹带别的红）。</summary>
        private static SkillDefV3 Def(params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_R2D1",
                WuhunId = "W01",
                School = "强攻",
                Name = "词表",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0,
                Payloads = new List<SkillDefPayloadV3>()
            };
            if (payloads != null)
            {
                for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            }
            return def;
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        /// <summary>语法层可编译的一行（计划编译期链路用）。</summary>
        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), payloadRaw + " → " + error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R2D1",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "词表",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = SkillParamMap.FromDictionary(
                    new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5"),
                Delivery = SkillDelivery.Instant,
                DeliveryParams = SkillParamMap.Empty,
                Payloads = payloads
            };
        }

        private static PayloadPlan FindPayload(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i] != null && plan.Payloads[i].Kind == kind) return plan.Payloads[i];
            }
            Assert.Fail("计划里找不到 payload 种类 " + kind);
            return null;
        }

        private static SkillDefLintIssue Single(SkillDefLintReport report, string code)
        {
            var hits = report.Issues.Where(i => i.Code == code).ToList();
            Assert.Single(hits);
            return hits[0];
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
