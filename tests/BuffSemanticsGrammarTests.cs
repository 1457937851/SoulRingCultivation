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
    /// M8-11 refine#5（找茬 23176 #4/#5/#6）xUnit：
    ///  P0-#4 cleanse_tag 的 `+` 别名文法真生效（语法层豁免 + 语义层逐段校验 + lint 同口径 + 往返）；
    ///  P0-#5 切效果块种类：清不属于新 kind 的旧键 + 补新 kind 缺省种子 + 保留合法旧值；
    ///  P1-#6 文档口径（falloff 消费边界）与实现一致的文字锁。
    /// </summary>
    public sealed class BuffSemanticsGrammarTests
    {
        // ============================================================================================
        // P0-#4 语法层：仅 cleanse_tag 享受 `+` 别名豁免
        // ============================================================================================

        [Fact]
        public void Syntax_PlusAliasText_AcceptsIdentifiersAndAll_RejectsJunk()
        {
            Assert.True(SkillParamSyntax.IsPlusAliasText("burn"));
            Assert.True(SkillParamSyntax.IsPlusAliasText("burn+slow"));
            Assert.True(SkillParamSyntax.IsPlusAliasText("burn+slow+poison"));
            Assert.True(SkillParamSyntax.IsPlusAliasText("all"));
            Assert.True(SkillParamSyntax.IsPlusAliasText("burn+all"));

            Assert.False(SkillParamSyntax.IsPlusAliasText("Burn"));      // 大写
            Assert.False(SkillParamSyntax.IsPlusAliasText("burn+Slow")); // 段内大写
            Assert.False(SkillParamSyntax.IsPlusAliasText("burn+"));     // 空段
            Assert.False(SkillParamSyntax.IsPlusAliasText("+burn"));     // 空段
            Assert.False(SkillParamSyntax.IsPlusAliasText("burn++slow"));// 中空段
            Assert.False(SkillParamSyntax.IsPlusAliasText("burn slow")); // 空格
            Assert.False(SkillParamSyntax.IsPlusAliasText(""));
        }

        [Fact]
        public void Syntax_OtherKeys_StillRejectPlus()
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamSyntax.TryParseParamMap("mark=lei+yin", out map, out error));
            Assert.Contains("不是有限数字也不是小写标识符", error);

            Assert.False(SkillParamSyntax.TryParseParamMap("reaction=wet+frost", out map, out error));
        }

        [Fact]
        public void Syntax_CompositionExemptionStillWorks()
        {
            // 回归：给 cleanse_tag 开豁免不得踩掉 composition 的专用豁免
            var map = Parse("composition=fire@0.5+slash@0.5");
            Assert.Equal("fire@0.5+slash@0.5", map.GetRaw("composition"));
        }

        // ============================================================================================
        // P0-#4 lint 值校验同口径（经单源 PayloadSemanticsKeys；lint 文件本片不动）
        // ============================================================================================

        // ============================================================================================
        // P0-#5 切效果块种类：清旧键 + 补种子 + 留合法值
        // ============================================================================================

        [Fact]
        public void SwitchKind_ClearsKeysNotConsumedByNewKind()
        {
            var def = DefWithPayload(SkillPayloadKind.Damage);
            var p = def.Payloads[0];
            p.Params["stat"] = "damage_pct";        // apply_buff 消费 → 必须保留（damage 上它是垃圾，但本用例只验切走）
            p.Params["composition"] = "fire@1";    // damage 专属（切到 apply_buff 后 = 垃圾）
            p.Params["scale"] = "1";               // damage 专属（apply_buff 不读 scale）

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff));

            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.False(def.Payloads[0].Params.ContainsKey("composition"));
            Assert.False(def.Payloads[0].Params.ContainsKey("scale")); // apply_buff 不消费 scale → 一并清
            Assert.Equal("damage_pct", def.Payloads[0].Params["stat"]); // 新 kind 消费 → 用户数据不丢
        }

        [Fact]
        public void SwitchKind_SeedsNewKindDefaults()
        {
            var def = DefWithPayload(SkillPayloadKind.Damage);
            def.Payloads[0].Params["scale"] = "1";

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff));

            // R3a2：语义种子表已空（唯一键 mark 的缺省 = 不落键）⇒ 切 kind 不再自动落语义键
            Assert.False(def.Payloads[0].Params.ContainsKey("mark"));
            Assert.False(def.Payloads[0].Params.ContainsKey("stack_mode"));

            // 再切到实体面（summon）：不被 summon 消费的语义键已清；09 实体键**不自动预填**
            // （refresh/shatter 的合法性依赖同块其他键，无条件落会写红 → 归 09/面板填）
            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.Summon));
            var summon = def.Payloads[0];
            Assert.False(summon.Params.ContainsKey("stack_mode"));
            Assert.False(summon.Params.ContainsKey(SkillEntityParamKeys.Formation));
            Assert.False(summon.Params.ContainsKey(SkillEntityParamKeys.Refresh));
        }

        [Fact]
        public void SwitchKind_DoesNotOverwriteExistingValues()
        {
            var def = DefWithPayload(SkillPayloadKind.ApplyDebuff);
            def.Payloads[0].Params["stat"] = "slow";
            def.Payloads[0].Params["mark"] = "leiyin"; // 服主自己改过（apply_debuff 消费）

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyDebuff)); // 同 kind 重设
            Assert.Equal("leiyin", def.Payloads[0].Params["mark"]);

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.Cleanse));
            // apply_debuff→cleanse：stat 合法保留（mark 归 apply_debuff，cleanse 不消费 → 清）
            Assert.False(def.Payloads[0].Params.ContainsKey("mark"));
        }

        [Fact]
        public void SwitchKind_ThenCompiles_AndSeededKeysAreLegal()
        {
            var def = DefWithPayload(SkillPayloadKind.Damage);
            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff));
            def.Payloads[0].Params["stat"] = "damage_pct";
            def.Payloads[0].Params["value"] = "10";
            def.Payloads[0].Params["duration"] = "5";

            // 切换后的键集必须能过 per-kind 校验与计划编译（种子不许是非法值）
            var spec = new SkillPayloadSpec(SkillPayloadKind.ApplyBuff, MapOf(def.Payloads[0].Params), "");
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(spec, out error), error);

            ActiveSkillRowV2 row;
            SkillRuntimeExtras extras;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out extras, out error), error);
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
        }

        // ============================================================================================
        // P1-#6 文档口径与实现一致（文字锁）
        // ============================================================================================

        // ============================================================================================
        // refine#6 nit#2：清键不静默 —— 清单真的带出被清键，通知文案人话可读
        // ============================================================================================

        [Fact]
        public void SwitchKind_ReportsRemovedKeysInSortedOrder()
        {
            var def = DefWithPayload(SkillPayloadKind.Damage);
            var p = def.Payloads[0];
            p.Params["mask"] = "tree";            // break_terrain 专属（apply_buff 不消费）
            p.Params["composition"] = "fire@1";
            p.Params["scale"] = "1";
            p.Params["stat"] = "damage_pct";      // 共有（apply_buff 消费）→ 不该出现在清单里

            IList<string> removed;
            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed));

            Assert.Equal(new[] { "composition", "mask", "scale" }, removed); // Ordinal 排序，确定性
            Assert.DoesNotContain("stat", removed);
        }

        [Fact]
        public void SwitchKind_NoRemoval_ReturnsEmptyList()
        {
            var def = DefWithPayload(SkillPayloadKind.ApplyBuff);
            def.Payloads[0].Params["stat"] = "damage_pct";

            IList<string> removed;
            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed)); // 同 kind
            Assert.Empty(removed);

            Assert.True(SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed)); // 幂等
            Assert.Empty(removed);
        }

        [Fact]
        public void SwitchKind_NoticeIsHumanReadable()
        {
            var def = DefWithPayload(SkillPayloadKind.Damage);
            def.Payloads[0].Params["mask"] = "tree";
            def.Payloads[0].Params["composition"] = "fire@1";

            IList<string> removed;
            SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed);
            string notice = SkillForgeEditing.RemovedPayloadKeysNotice(removed);

            Assert.Contains("切换种类将移除 2 个不消费键", notice);
            Assert.Contains("（可撤销）", notice);
            // 人话：列出中文键名 + 原文键名（ParamKeyWithWire 口径），不是裸 key 列表
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("mask"), notice);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("composition"), notice);
            Assert.Empty(SkillForgeEditing.RemovedPayloadKeysNotice(new string[0]));
            Assert.Empty(SkillForgeEditing.RemovedPayloadKeysNotice(null));
        }

        [Fact]
        public void Notice_LongList_TruncatesToLimitKeepingCountAndUndo()
        {
            // > 上限：前 3 键逐个列出 + 「等共 N 键」+（可撤销）恒在（单行 Ellipsis 下关键信息不丢）
            var keys = new List<string> { "composition", "falloff", "scale", "type", "ratio" };
            string notice = SkillForgeEditing.RemovedPayloadKeysNotice(keys);

            Assert.Contains("切换种类将移除 5 个不消费键", notice);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("composition"), notice);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("falloff"), notice);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("scale"), notice);
            Assert.Contains("等共 5 键", notice);
            Assert.Contains("（可撤销）", notice);
            // 第 4/5 个键不逐个列（否则单行会被截断）
            Assert.DoesNotContain(SkillForgeFieldLabels.ParamKeyWithWire("ratio"), notice);
            Assert.EndsWith("（可撤销）", notice);
        }

        [Fact]
        public void Notice_AtOrBelowLimit_ListsEveryKey()
        {
            var three = new List<string> { "composition", "falloff", "scale" };
            string notice3 = SkillForgeEditing.RemovedPayloadKeysNotice(three);
            Assert.DoesNotContain("等共", notice3);
            for (int i = 0; i < three.Count; i++)
            {
                Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire(three[i]), notice3);
            }
            Assert.EndsWith("（可撤销）", notice3);

            string notice1 = SkillForgeEditing.RemovedPayloadKeysNotice(new List<string> { "falloff" });
            Assert.Contains("移除 1 个不消费键", notice1);
            Assert.DoesNotContain("等共", notice1);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("falloff"), notice1);
        }

        [Fact]
        public void Notice_LimitIsSingleSourceAndPanelUsesIt()
        {
            Assert.Equal(3, SkillForgeEditing.RemovedKeysNoticeListLimit);
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeEditing.RemovedPayloadKeysNotice(removed)", panel);
        }

        [Fact]
        public void Panel_ShowsRemovalNoticeThroughLintChannel()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeEditing.SetPayloadKind(def, idx, k, out removed)", panel);
            Assert.Contains("SkillForgeEditing.RemovedPayloadKeysNotice(removed)", panel);
            // refine#8 P1-#6：通知不再单写同通道，改为与 lint 文本合并
            Assert.Contains("SkillForgeEditing.MergeLintAndNotice(lintText, notice)", panel);
            // 顺序契约：先入撤销快照（可撤销话术的依据），再刷新，最后写通知
            int after = panel.IndexOf("AfterEdit(def, null);", panel.IndexOf("RemovedPayloadKeysNotice(removed)", StringComparison.Ordinal) - 900, StringComparison.Ordinal);
            Assert.True(after > 0, "面板种类切换处必须先 AfterEdit（撤销快照）");
        }

        // ============================================================================================
        // refine#6 nit#3：cleanse_tag `+` 别名的 JSON / 模板种子往返
        // ============================================================================================

        // ============================================================================================
        // refine#8 P0-#2：标签注册表多标签集（同源 burn+slow 全登记，任一命中即算）
        // ============================================================================================

        [Fact]
        public void TagRegistry_MultiTagSet_KeepsEveryTag()
        {
            var ledger = new StatusLedger();
            BuffTagRegistry.Register(ledger, "skill:W01_A01:damage_pct", new[] { "burn", "slow" });

            var tags = BuffTagRegistry.TagsOf(ledger, "skill:W01_A01:damage_pct");
            Assert.Equal(2, tags.Count);
            Assert.Contains("burn", tags);
            Assert.Contains("slow", tags);

            // 驱散端任一命中即算（旧实现只留最后一个标签，burn 会漏）
            Assert.True(BuffTagRegistry.Matches(ledger, "skill:W01_A01:damage_pct", CleanseTagRules.Parse("burn")));
            Assert.True(BuffTagRegistry.Matches(ledger, "skill:W01_A01:damage_pct", CleanseTagRules.Parse("slow")));
            Assert.False(BuffTagRegistry.Matches(ledger, "skill:W01_A01:damage_pct", CleanseTagRules.Parse("poison")));
        }

        [Fact]
        public void TagRegistry_RegisterIsReplacing_NoStaleTagLeft()
        {
            var ledger = new StatusLedger();
            BuffTagRegistry.Register(ledger, "k", new[] { "burn", "slow" });
            BuffTagRegistry.Register(ledger, "k", new[] { "poison" });

            var tags = BuffTagRegistry.TagsOf(ledger, "k");
            Assert.Single(tags);
            Assert.Contains("poison", tags);
            Assert.False(BuffTagRegistry.Matches(ledger, "k", CleanseTagRules.Parse("burn")));
        }

        [Fact]
        public void TagRegistry_NormalizesAndDedupes()
        {
            var ledger = new StatusLedger();
            BuffTagRegistry.Register(ledger, "k", new[] { "Burn", "burn", " all ", "" });
            var tags = BuffTagRegistry.TagsOf(ledger, "k");
            Assert.Equal(2, tags.Count); // burn + 通配
            Assert.Contains("burn", tags);
            Assert.Contains(CleanseTagRules.Wildcard, tags); // all → 内部通配
        }

        // ============================================================================================
        // refine#8 P0-#4：忘标补全 —— 过期/移除后不继承旧标签
        // ============================================================================================

        [Fact]
        public void TagRegistry_Prune_DropsEntriesMissingFromLedger()
        {
            var ledger = new StatusLedger();
            BuffTagRegistry.Register(ledger, "gone", new[] { "burn" });
            BuffTagRegistry.Register(ledger, "alive", new[] { "slow" });

            Assert.Equal(1, BuffTagRegistry.Prune(ledger, new HashSet<string>(StringComparer.Ordinal) { "alive" }));
            Assert.Empty(BuffTagRegistry.TagsOf(ledger, "gone"));
            Assert.Single(BuffTagRegistry.TagsOf(ledger, "alive"));
        }

        [Fact]
        public void TagRegistry_ExpiredEntryThenReapply_DoesNotInheritOldTag()
        {
            var ledger = new StatusLedger();
            const string key = "skill:W01_A09:damage_pct";

            // 1) 先挂一个带 burn 标签的短命状态
            ledger.Apply(new StatusRequest { SourceKey = key, DisplayName = "旧", Stat = StatusStat.DamagePct, Value = 10f, Duration = 1f }, 0f);
            BuffTagRegistry.Register(ledger, key, new[] { "burn" });
            Assert.True(BuffTagRegistry.Matches(ledger, key, CleanseTagRules.Parse("burn")));

            // 2) 自然过期（账本 Tick 到期）→ 懒清理后登记必须消失
            Assert.Empty(ledger.GetHudEntries(10f));
            Assert.Equal(1, BuffTagRegistry.Prune(ledger, new HashSet<string>(StringComparer.Ordinal)));
            Assert.Empty(BuffTagRegistry.TagsOf(ledger, key));

            // 3) 同名 sourceKey 再施加（本次不带标签）→ 绝不继承旧 burn
            ledger.Apply(new StatusRequest { SourceKey = key, DisplayName = "新", Stat = StatusStat.DamagePct, Value = 20f, Duration = 30f }, 10f);
            BuffTagRegistry.Register(ledger, key, null);
            Assert.Empty(BuffTagRegistry.TagsOf(ledger, key));
            Assert.False(BuffTagRegistry.Matches(ledger, key, CleanseTagRules.Parse("burn")));
            Assert.Single(ledger.GetHudEntries(10f)); // 新条目本身还在
        }

        [Fact]
        public void TagRegistry_RegisterNullTags_ClearsRegistration()
        {
            var ledger = new StatusLedger();
            BuffTagRegistry.Register(ledger, "k", new[] { "burn" });
            BuffTagRegistry.Register(ledger, "k", null);
            Assert.Empty(BuffTagRegistry.TagsOf(ledger, "k"));
            Assert.False(BuffTagRegistry.Matches(ledger, "k", CleanseTagRules.Parse("burn")));
        }

        // ============================================================================================
        // refine#9 观察 1：替换语义锁 —— 同 sourceKey 的无标签再施加必须清掉旧标签
        // ============================================================================================

        [Fact]
        public void TagRegistry_ReapplyWithoutTags_ReplacesOldTags()
        {
            var ledger = new StatusLedger();
            const string key = "skill:W01_A01:damage_pct";

            // 本次施加带 burn → 登记 burn
            ledger.Apply(new StatusRequest { SourceKey = key, DisplayName = "一", Stat = StatusStat.DamagePct, Value = 10f, Duration = 30f }, 0f);
            BuffTagRegistry.Register(ledger, key, new[] { "burn" });
            Assert.Single(BuffTagRegistry.TagsOf(ledger, key));

            // 同键再施加（本次 payload 没写 cleanse_tag → 传 null）→ 旧 burn 必须被清（替换语义）
            ledger.Apply(new StatusRequest { SourceKey = key, DisplayName = "二", Stat = StatusStat.DamagePct, Value = 12f, Duration = 30f }, 1f);
            BuffTagRegistry.Register(ledger, key, null);

            Assert.Empty(BuffTagRegistry.TagsOf(ledger, key));
            Assert.False(BuffTagRegistry.Matches(ledger, key, CleanseTagRules.Parse("burn")));
            // 状态本体仍在（只清标签，不动账本条目）
            Assert.Single(ledger.GetHudEntries(1f));
        }

        // ============================================================================================
        // refine#8 P1-#6：lint 红 + 切种类通知共存（不再互相覆盖）
        // ============================================================================================

        [Fact]
        public void MergeLintAndNotice_KeepsRedAndAppendsNotice()
        {
            const string red = "<color=#E06C6C>[红] 参数键「属性（stat）」缺失</color>";
            IList<string> removed;
            var def = DefWithPayload(SkillPayloadKind.Damage);
            def.Payloads[0].Params["mask"] = "tree";
            SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed);
            string notice = SkillForgeEditing.RemovedPayloadKeysNotice(removed);

            string merged = SkillForgeEditing.MergeLintAndNotice(red, notice);
            Assert.Contains("缺失", merged);            // 必需键红仍在
            Assert.Contains(notice, merged);            // 通知也在
            Assert.Contains("；", merged);
            // refine#10 ①：通知**前置**（多行控件 + Ellipsis 下，末尾会被截掉）→ 通知索引必须小于 lint 索引
            Assert.True(merged.IndexOf("切换种类", StringComparison.Ordinal) < merged.IndexOf("缺失", StringComparison.Ordinal));
            Assert.StartsWith("切换种类将移除", merged);

            Assert.Equal("", SkillForgeEditing.MergeLintAndNotice(null, null));
            Assert.Equal(notice, SkillForgeEditing.MergeLintAndNotice("", notice));
            Assert.Equal(red, SkillForgeEditing.MergeLintAndNotice(red, ""));
        }

        [Fact]
        public void Panel_MergesNoticeInsteadOfOverwriting()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeEditing.MergeLintAndNotice(lintText, notice)", panel);
            // 旧写法（直接把通知赋给同通道盖掉红字）必须已消失
            Assert.DoesNotContain("if (notice.Length > 0 && s_lintText != null) s_lintText.text = notice;", panel);
        }

        // ============================================================================================
        // refine#11 A1：反应 ICD 中性不扣额度
        // ============================================================================================

        // ============================================================================================
        // refine#12 新1：ShouldConsume 看全部段（与 HasNonNeutral 单源）
        // ============================================================================================

        // ============================================================================================
        // refine#12 C5 / 新2 / 新3
        // ============================================================================================

        [Fact]
        public void LintGeneration_ShowsAllIssues_NoTruncationNoOverflowNote()
        {
            // fix 批 1b · D-17（甲案）：lint 区改**框内滚动 + 全量显示** ⇒ 生成端不再截尾、不再追加计数行。
            // 源码断言一律剥注释（注释里会提到被删机制的旧名，属说明文字不算实现）。
            string panel = SourceLockKit.StripComments(ReadSource("src/SkillForgePanel.cs"));
            Assert.DoesNotContain("FitLintIssueLines", panel);
            Assert.DoesNotContain("LintOverflowNote", panel);
            Assert.DoesNotContain("maxVisibleLines", panel);
            Assert.DoesNotContain("另有", panel);
            // 全量：按红→黄→绿顺序逐条铺开（无预算 break），incomplete 仍排在 issue 行之后。
            int loop = panel.IndexOf("for (int i = 0; i < ordered.Count; i++)", StringComparison.Ordinal);
            Assert.True(loop > 0, "生成端全量铺开循环缺失");
            int incomplete = panel.IndexOf("lines.Add(incomplete);", StringComparison.Ordinal);
            Assert.True(incomplete > loop, "incomplete 必须在红/黄/绿行之后追加");
        }

        [Fact]
        public void LintGeneration_WritesThroughSingleSetter_NoDirectAppend()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src/SkillForgePanel.cs"));
            // 计数行机制已退役；判据保留「不得绕过唯一写入点直接拼 text」（旧实现是 += 假显示）。
            Assert.DoesNotContain("s_lintText.text += ", panel);
            // 唯一写入点口径（审察 B-1b-2）：**setter 体内恰 1 处**（真赋值），setter 之外零裸赋值；
            // setter 内禁自调用（否则 = 无限递归 StackOverflow）。
            Assert.Contains("private static void SetLintText(string text)", panel);
            string setter = SourceLockKit.ExtractMethodBody(panel, "private static void SetLintText(string text)");
            Assert.Contains("s_lintText.text = text ?? \"\";", setter);
            Assert.DoesNotContain("SetLintText(text", setter);
            int writes = 0, at = 0;
            while ((at = panel.IndexOf("s_lintText.text = ", at, StringComparison.Ordinal)) >= 0) { writes++; at += 1; }
            Assert.Equal(1, writes);
            Assert.DoesNotContain("s_lintText.text = ", panel.Replace(setter, string.Empty));
        }

        [Fact]
        public void CountWrappedLines_StripsRichTextOnBothEnds()
        {
            // P1-#3：生产端与自检同剥富文本 —— 带 color 标签的行估行必须与纯文本一致
            const string colored = "<color=#E06C6C>[红] stat 缺失</color>";
            const string plain = "[红] stat 缺失";
            Assert.Equal(SkillForgeEditing.StripRichText(colored), SkillForgeEditing.StripRichText(plain));
            Assert.Equal(
                SkillForgeEditing.CountWrappedLines(plain, SkillForgeEditing.LintCharsPerLine),
                SkillForgeEditing.CountWrappedLines(colored, SkillForgeEditing.LintCharsPerLine));

            // 公开单源：测试侧折行辅助必须走同一个剥函数（源码锁）
            Assert.Contains("public static string StripRichText(string line)", ReadSource("src/Core/SkillForgeEditing.cs"));
        }

        [Fact]
        public void LintOrder_RedThenYellowThenGreenThenIncomplete()
        {
            // fix 批 1b · D-17：折叠/行预算退役后，顺序契约仍钉在**代码**上（不是注释措辞）：
            // RebuildLint 按 红 → 黄 → 绿 三段收集，incomplete 在全部 issue 行之后追加；
            // 通知仍由 MergeLintAndNotice 置于最前（前缀不变）。
            string panel = SourceLockKit.StripComments(ReadSource("src/SkillForgePanel.cs"));
            string rebuild = SourceLockKit.ExtractMethodBody(panel, "private static void RebuildLint()");
            int red = rebuild.IndexOf("SkillDefLintSeverity.Red", StringComparison.Ordinal);
            int yellow = rebuild.IndexOf("SkillDefLintSeverity.Yellow", StringComparison.Ordinal);
            int green = rebuild.IndexOf("SkillDefLintSeverity.Green", StringComparison.Ordinal);
            Assert.True(red >= 0 && red < yellow && yellow < green, "收集顺序必须是 红 → 黄 → 绿");
            int loop = rebuild.IndexOf("for (int i = 0; i < ordered.Count; i++)", StringComparison.Ordinal);
            int incomplete = rebuild.IndexOf("lines.Add(incomplete);", StringComparison.Ordinal);
            Assert.True(loop >= 0 && incomplete > loop, "incomplete 必须排在 issue 行之后");
            Assert.StartsWith("切换种类将移除", SkillForgeEditing.MergeLintAndNotice("[红] x", "切换种类将移除 1 键"));
        }

        [Fact]
        public void CapWarned_ResetsAcrossWorld()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            int clearAll = executor.IndexOf("public static void ClearAll()", StringComparison.Ordinal);
            Assert.True(clearAll >= 0);
            int reset = executor.IndexOf("s_capWarned = false;", clearAll, StringComparison.Ordinal);
            Assert.True(reset > clearAll, "ClearAll（退世界链）必须复位 s_capWarned");
        }

        [Fact]
        public void ClearAppliedDots_UsesDestroyImmediateOnWorldExit()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            int method = executor.IndexOf("public static int ClearAppliedDots()", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int immediate = executor.IndexOf("UnityEngine.Object.DestroyImmediate(dots[k]);", method, StringComparison.Ordinal);
            Assert.True(immediate > method, "退世界清场必须同帧 DestroyImmediate");
            Assert.Contains("UnityEngine.Object.Destroy(evicted[i].gameObject);", executor); // 运行时淘汰仍 Destroy
            Assert.Contains("s_pending.Remove(this);", executor);
        }

        // ============================================================================================
        // refine#11 B3：cap 淘汰人话日志（只吵一次）
        // ============================================================================================

        [Fact]
        public void DeferredDot_EvictionWarnsOnce()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("同一目标+来源的待起跳项超过上限", executor);
            Assert.Contains("s_capWarned", executor);
            // 节流：只在第一次打，后续不刷屏
            Assert.Contains("if (evicted.Count > 0 && !s_capWarned)", executor);
        }

        // ============================================================================================
        // refine#11 B4 第二半：已 Apply 的 DoT 组件也走退世界清场
        // ============================================================================================

        [Fact]
        public void ResetOnExitWorld_ClearsAppliedDotsToo()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("public static int ClearAppliedDots()", executor);
            Assert.Contains("c.GetComponents<DdPrimitiveDot>()", executor);
            Assert.Contains("ClearAppliedDots();", executor); // ClearAll 内部也调

            string runner = ReadSource("src/SkillPrimitiveRunner.cs");
            int reset = runner.IndexOf("public static void ResetOnExitWorld()", StringComparison.Ordinal);
            Assert.True(reset >= 0);
            Assert.True(runner.IndexOf("DdDeferredDot.ClearAll();", reset, StringComparison.Ordinal) > reset);
        }

        // ============================================================================================
        // refine#11 C5：lint 生成行数按可视 3 行截断（红优先保）
        // ============================================================================================

        [Fact]
        public void MergeOrder_NoticeThenRedThenYellow_FirstRedStillVisible()
        {
            const string notice = "切换种类将移除 5 个不消费键：范围伤害衰减（falloff）、伤害组成（composition）、规模（scale） 等共 5 键（可撤销）";
            const string red1 = "[红] 参数键「属性（stat）」缺失";
            const string yellow = "[黄] 半径偏大";

            string merged = SkillForgeEditing.MergeLintAndNotice(red1 + "\n" + yellow, notice);
            Assert.StartsWith("切换种类将移除", merged);
            Assert.True(merged.IndexOf(notice, StringComparison.Ordinal) < merged.IndexOf("[红]", StringComparison.Ordinal));
            Assert.True(merged.IndexOf("[红]", StringComparison.Ordinal) < merged.IndexOf("[黄]", StringComparison.Ordinal));

            // fix 批 1b · D-17：可视行数常量已退役（全量显示）⇒ 此处只保留顺序契约断言。
        }

        // ============================================================================================
        // refine#10 ①：通知可见性（前置 + 控件可容纳 red2+notice1）
        // ============================================================================================

        [Fact]
        public void Notice_IsPrependedSoEllipsisCannotEatIt()
        {
            const string red = "<color=#E06C6C>[红] 参数键「属性（stat）」缺失</color>";
            IList<string> removed;
            var def = DefWithPayload(SkillPayloadKind.Damage);
            def.Payloads[0].Params["mask"] = "tree";
            SkillForgeEditing.SetPayloadKind(def, 0, SkillPayloadKind.ApplyBuff, out removed);
            string notice = SkillForgeEditing.RemovedPayloadKeysNotice(removed);

            string merged = SkillForgeEditing.MergeLintAndNotice(red, notice);
            int noticeAt = merged.IndexOf("切换种类将移除", StringComparison.Ordinal);
            int lintAt = merged.IndexOf("缺失", StringComparison.Ordinal);
            Assert.True(noticeAt == 0, "通知必须在最前（首行）");
            Assert.True(noticeAt < lintAt, "通知索引必须小于 lint 索引");
        }

        [Fact]
        public void LintControl_IsScrollBox_KeepsGeometry_AndShowsAllLines()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            // 位置/高度契约不变（506 / 高 48；下方 554 起的算术由 SkillForgePanelViewportEmptyStateTests 逐项锁）。
            Assert.Contains("DdUiKit.NativeScrollBox(s_panelRoot, \"LintScroll\", new Vector2(RightX, 506f), new Vector2(RightW, 72f)", panel);
            Assert.DoesNotContain("new Vector2(RightW, 36f)", panel);
            // 内容 TMP 进 scroll content（不再直接挂 panelRoot），且不再限行数、不再 Ellipsis 截断。
            Assert.Contains("DdUiKit.NativeText(lintContent, \"LintText\"", panel);
            Assert.DoesNotContain("\"LintText\", new Vector2(RightX,", panel);
            Assert.DoesNotContain("maxVisibleLines", panel);
            Assert.Contains("s_lintText.overflowMode = TextOverflowModes.Overflow;", panel);
        }

        // ============================================================================================
        // refine#10 ③：DdDeferredDot 待起跳队列（上限淘最老 / 提前回收 / 退世界清场）
        // ============================================================================================

        [Fact]
        public void DeferredDotQueue_OverCap_EvictsOldestSameKeyOnly()
        {
            var queue = new DeferredDotQueue<string>();
            Assert.Empty(queue.Enqueue("A|dot", "a1", 2));
            Assert.Empty(queue.Enqueue("B|dot", "b1", 2)); // 别的键不受影响
            Assert.Empty(queue.Enqueue("A|dot", "a2", 2));

            var evicted = queue.Enqueue("A|dot", "a3", 2); // A 超上限（3 > 2）→ 淘最老 a1
            Assert.Equal(new[] { "a1" }, evicted);
            Assert.Equal(3, queue.Count);                  // b1 + a2 + a3

            Assert.Equal(new[] { "a2" }, queue.Enqueue("A|dot", "a4", 2)); // 继续淘最老
            Assert.Equal(3, queue.Count);

            var drained = queue.Clear();
            Assert.Equal(new[] { "b1", "a3", "a4" }, drained); // B 的项始终没被残杀
            Assert.Equal(0, queue.Count);
        }

        [Fact]
        public void DeferredDotQueue_Clear_DrainsEverything()
        {
            var queue = new DeferredDotQueue<string>();
            queue.Enqueue("A|k", "x", 3);
            queue.Enqueue("B|k", "y", 3);
            var drained = queue.Clear();
            Assert.Equal(2, drained.Count);
            Assert.Equal(0, queue.Count);              // 退世界后零残留（队列口径）
            Assert.Empty(queue.Clear());               // 幂等
        }

        [Fact]
        public void DeferredDotQueue_Remove_IsIdentityBased()
        {
            var queue = new DeferredDotQueue<string>();
            queue.Enqueue("A|k", "x", 3);
            queue.Enqueue("A|k", "y", 3);
            Assert.True(queue.Remove("x"));
            Assert.False(queue.Remove("x"));           // 已移除
            Assert.Equal(1, queue.Count);
        }

        [Fact]
        public void DeferredDotRules_CapIsFixed_DeadClampsRemoved()
        {
            // refine#11 B4：CapFor + MinCap/MaxCap 是死钳（无外部调用点）→ 删除，cap 固定 DefaultCap
            Assert.Equal(3, DeferredDotRules.DefaultCap);

            var queue = new DeferredDotQueue<string>();
            Assert.Empty(queue.Enqueue("A|k", "a1", 0));   // cap<=0 → 按缺省 3
            Assert.Empty(queue.Enqueue("A|k", "a2", 0));
            Assert.Empty(queue.Enqueue("A|k", "a3", 0));
            Assert.Equal(new[] { "a1" }, queue.Enqueue("A|k", "a4", 0)); // 第 4 个 → 淘最老
            Assert.Equal(3, queue.Count);

            // 源码锁：死钳常量与 CapFor 不得复活
            string core = ReadSource("src/Core/DeferredDotQueue.cs");
            Assert.DoesNotContain("MinCap", core);
            Assert.DoesNotContain("MaxCap", core);
            Assert.DoesNotContain("CapFor", core);
        }

        [Theory]
        [InlineData(false, true, true, true)]   // 目标引用失效
        [InlineData(true, false, true, true)]   // 目标已死
        [InlineData(true, true, false, true)]   // 施法者引用失效
        [InlineData(true, true, true, false)]   // 都健康 → 不提前回收
        public void DeferredDotRules_RecycleEarly_TruthTable(bool targetAvailable, bool targetAlive, bool attackerAvailable, bool expected)
        {
            Assert.Equal(expected, DeferredDotRules.ShouldRecycleEarly(targetAvailable, targetAlive, attackerAvailable));
        }

        [Fact]
        public void DeferredDot_SourceWired_ForCleanupAndEviction()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("private static readonly DeferredDotQueue<DdDeferredDot> s_pending", executor);
            Assert.Contains("DeferredDotRules.ShouldRecycleEarly(", executor);       // 失效提前回收
            Assert.Contains("s_pending.Enqueue(key, comp, 0)", executor); // cap=0 = 按 DefaultCap 淘最老
            Assert.Contains("public static void ClearAll()", executor);
            Assert.Contains("void OnDestroy()", executor);                          // 悬空兜底

            // 退世界清场挂在既有清场链上（SkillPrimitiveRunner.ResetOnExitWorld 单源）
            string runner = ReadSource("src/SkillPrimitiveRunner.cs");
            int reset = runner.IndexOf("public static void ResetOnExitWorld()", StringComparison.Ordinal);
            Assert.True(reset >= 0);
            int call = runner.IndexOf("DdDeferredDot.ClearAll();", reset, StringComparison.Ordinal);
            Assert.True(call > reset, "ResetOnExitWorld 必须调 DdDeferredDot.ClearAll()");
        }

        // ============================================================================================
        // refine#8 P1-#7：'*' 通配死宣称清除 + 文档两处补正
        // ============================================================================================

        [Fact]
        public void Docs_CompositionRuntimeSemantics_Documented()
        {
            string docs = ReadDoc();
            int at = docs.IndexOf("`composition` 的运行时语义", StringComparison.Ordinal);
            Assert.True(at >= 0, "docs 缺少 composition 运行时语义小节");
            string section = docs.Substring(at, Math.Min(1200, docs.Length - at));
            Assert.Contains("逐段", section);
            Assert.Contains("MapDamageTypes", section);
            Assert.Contains("元素添头是技能级 scalar", section);
            Assert.Contains("元素亲和按「整发」烙印", section);
            Assert.Contains("pickaxe", section);
            Assert.Contains("blunt", section);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillParamMap Parse(string raw)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(raw, out map, out error), raw + " → " + error);
            return map;
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        private static SkillPayloadSpec Payload(string raw)
        {
            List<SkillPayloadSpec> list;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(raw, out list, out error), raw + " → " + error);
            Assert.Single(list);
            return list[0];
        }

        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            SkillParamMap tp;
            SkillParamMap dp;
            Assert.True(SkillParamSyntax.TryParseParamMap("radius=5", out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap("", out dp, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_GRAMMAR",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "文法",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = tp,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = dp,
                Payloads = payloads
            };
        }

        private static SkillDefV3 DefWithPayload(SkillPayloadKind kind)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_KIND_SWITCH",
                WuhunId = "W01",
                Name = "切种类",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = kind });
            return def;
        }

        private static SkillDefV3 DefWithPayloadParam(string key, string value)
        {
            var def = DefWithPayload(SkillPayloadKind.Cleanse);
            def.Payloads[0].Params["type"] = "custom";
            def.Payloads[0].Params[key] = value;
            return def;
        }

        private static SkillDamageResult Dmg(string primaryType)
        {
            return new SkillDamageResult(100f, primaryType, 0f, "");
        }

        private static SkillDamageResult ThreePartDmg(string a, string b, string c)
        {
            var parts = new[]
            {
                new SkillDamagePart(a, 100f),
                new SkillDamagePart(b, 100f),
                new SkillDamagePart(c, 100f)
            };
            return new SkillDamageResult(parts, 0f, "");
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadDoc()
        {
            string path = Path.Combine(RepoRoot(), "docs", "参数契约.md");
            Assert.True(File.Exists(path), "找不到 docs/参数契约.md：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
