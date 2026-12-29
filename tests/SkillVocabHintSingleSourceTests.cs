using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R2-D2b（单源收敛批 b，批 2 收官）：四处「同语义两处各写」的收口锁。
    ///
    /// 来源：
    ///  - **H1**（`E:/tools/dd-backlog/m8-retro-audit/gate-r2-c.md` 观察项 O-2）：`cd_scope` / `cd_op` 的 lint hint
    ///    与计划编译期报错各自手抄一份散文「合法值：self / slot / school / tag / all」——判定确实单源（走
    ///    `TryParseScope` / `TryParseOp`），但**文案是手抄的**，而 `SkillCostRules` 当年只有 `ToWire`、没有
    ///    `Names`/清单成员可派生 ⇒ 词表将来扩容，文案静默漂移（玩家按提示写还是报错）。违反 docs §5.4
    ///    「lint 不持有任何词表副本」。`SkillPrimitivePlan` 那份还额外漏了 `shift` 别名（运行时与 lint 都认）。
    ///  - **H2**：`SkillForgeEditing` 的 kind → 属性词表分派以前写在两处（`BuildStatEnumOptions` 与
    ///    `StatEnumOptionsFor` 各判一次 `ApplyBuff`/`ApplyDebuff`）——改一处忘一处就是「下拉给的词与校验认的词不同」。
    ///  - **H3**：`SkillDefV3Lint.CheckParamValues` 的 8 个符号键分支各写一遍
    ///    `参数键「键（线名）」：<词表自己的错误>` 话术。
    ///  - **H4**（`gate-r2-d1.md`）：`SkillForgeFieldLabels.CooldownFlagLabel` 的 switch 按枚举分档给中文，
    ///    但 `default: return value` 会**静默回显英文** —— 词表加第五个别名而漏改标签，玩家看到的是 `new_alias` 原文，无任何锁。
    ///
    /// 本文件锁什么（每条都配「反证」注释，说明它抓的回退是什么）：
    ///  ① hint / 计划报错逐字等于词表派生的 `ScopeChoices` / `OpChoices`（加值不改文案必红）；
    ///  ② `Names` ↔ `TryParse` / `ToWire` 双向一致（加名进 `Names` 却漏改解析必红）；
    ///  ③ lint / 计划里不许再出现硬抄散文（源码锁，字面量回潮即红）；
    ///  ④ 属性词表分派只有一个 kind 判定点 + 行为等价；
    ///  ⑤ 符号键红话术只有一份定义，且 8 个分支全走它；
    ///  ⑥ 冷却 flag 的每个线名都必须有中文标签（回显英文即红）；
    ///  ⑦ **反向**：解析器 `switch` 认的 `case` 值 ⊆ 规范名表 + 别名表（往解析器加别名却不入表 ⇒ 红）。
    /// </summary>
    public sealed class SkillVocabHintSingleSourceTests
    {
        // ============================================================================================
        // H1 · cd_scope / cd_op 的提示文案从词表派生
        // ============================================================================================

        /// <summary>
        /// `cd_scope` 的 lint hint 必须**逐字等于**词表派生文案。
        /// 反证：若有人把散文抄回 hint（或往 `ScopeNames` 加了第六个值却没同步文案），
        /// 这条等值断言立刻红 —— 这正是「文案漂移」的抓点（存在性 `Contains` 抓不到）。
        /// </summary>
        [Fact]
        public void H1_CdScopeHint_IsDerivedFromVocabularyNames()
        {
            SkillDefLintIssue issue = SingleBadValue("cd_scope", "everyone");

            Assert.Equal("合法值：" + SkillCostRules.ScopeChoices, issue.Suggestion);
            foreach (string name in SkillCostRules.ScopeNames)
            {
                Assert.Contains(name, issue.Suggestion);
            }
            // 别名同样必须披露（group = tag）：玩家照 lint 提示写 `group` 不该再被红
            foreach (string alias in SkillCostRules.ScopeAliasNames)
            {
                Assert.Contains(alias, issue.Suggestion);
            }
        }

        /// <summary>`cd_op` 的 lint hint 同上（`add` 的别名 `shift` 由词表给出，不靠手抄括号）。</summary>
        [Fact]
        public void H1_CdOpHint_IsDerivedFromVocabularyNames()
        {
            SkillDefLintIssue issue = SingleBadValue("cd_op", "multiply");

            Assert.Equal("合法值：" + SkillCostRules.OpChoices, issue.Suggestion);
            foreach (string name in SkillCostRules.OpNames) Assert.Contains(name, issue.Suggestion);
            foreach (string alias in SkillCostRules.OpAliasNames) Assert.Contains(alias, issue.Suggestion);
        }

        /// <summary>
        /// `Names` 与解析器双向一致：每个线名都能解析回**同名同序**的枚举值，别名都能解析到规范名。
        /// 反证：往 `Names` 加一项却忘了给 `TryParseScope` / `ToWire` 加分支 —— 这里直接红（否则会出现
        /// 「提示里有这个值、写进去却报错」的反向假红）。
        /// </summary>
        [Fact]
        public void H1_NamesRoundTrip_AndAliasesMapToCanonical()
        {
            for (int i = 0; i < SkillCostRules.ScopeNames.Count; i++)
            {
                string name = SkillCostRules.ScopeNames[i];
                SkillCostRules.CdScope scope;
                Assert.True(SkillCostRules.TryParseScope(name, out scope), "cd_scope 词表项解析失败：" + name);
                Assert.Equal(i, (int)scope);                                   // 顺序与枚举一一对应
                Assert.Equal(name, SkillCostRules.ToWire(scope));              // 回了同名
            }
            for (int i = 0; i < SkillCostRules.OpNames.Count; i++)
            {
                string name = SkillCostRules.OpNames[i];
                SkillCostRules.CdOp op;
                Assert.True(SkillCostRules.TryParseOp(name, out op), "cd_op 词表项解析失败：" + name);
                Assert.Equal(i, (int)op);
                Assert.Equal(name, SkillCostRules.ToWire(op));
            }

            // 别名 → 规范名（`group`→`tag`、`shift`→`add`），且规范名本身在 Names 里
            foreach (string alias in SkillCostRules.ScopeAliasNames)
            {
                SkillCostRules.CdScope scope;
                Assert.True(SkillCostRules.TryParseScope(alias, out scope), "cd_scope 别名解析失败：" + alias);
                string canonical = SkillCostRules.ToWire(scope);
                Assert.Contains(canonical, SkillCostRules.ScopeNames);
                Assert.DoesNotContain(canonical, SkillCostRules.ScopeAliasNames);   // 规范名不许混进别名表
                Assert.Contains(canonical + " 也可写 " + alias, SkillCostRules.ScopeChoices);
            }
            foreach (string alias in SkillCostRules.OpAliasNames)
            {
                SkillCostRules.CdOp op;
                Assert.True(SkillCostRules.TryParseOp(alias, out op), "cd_op 别名解析失败：" + alias);
                string canonical = SkillCostRules.ToWire(op);
                Assert.Contains(canonical, SkillCostRules.OpNames);
                Assert.Contains(canonical + " 也可写 " + alias, SkillCostRules.OpChoices);
            }
        }

        /// <summary>
        /// **反向锁**（R2-D2b 判断项 J1）：解析器 `switch` 认的 `case` 值 ⊆ 规范名表 + 别名表。
        /// 正方向（表 → 解析器）由 <see cref="H1_NamesRoundTrip_AndAliasesMapToCanonical"/> 锁住；
        /// 反方向此前无锁：往 `TryParseScope` 加一行 `case "party":`（`tag` 的又一个别名）而不入
        /// `ScopeAliasNames`，玩家写得进去、lint hint 却不披露（玩法能写、提示不认）。
        /// 反证：解析器多认一个写法而别名表没跟 ⇒ 差集非空 ⇒ 红。
        /// 空串例外：`case "":` 是解析面专属（缺省即 self，空值由 `RParamValueEmpty` 另判红），不对外披露。
        /// </summary>
        [Fact]
        public void H1_ParserCaseAliases_AreAllDisclosedByAliasTables()
        {
            string costRules = ReadSource("src", "Core", "SkillCostRules.cs");

            AssertCasesDisclosed(costRules, "public static bool TryParseScope(",
                SkillCostRules.ScopeNames, SkillCostRules.ScopeAliasNames);
            AssertCasesDisclosed(costRules, "public static bool TryParseOp(",
                SkillCostRules.OpNames, SkillCostRules.OpAliasNames);
        }

        /// <summary>
        /// 源码锁：lint 与计划编译期都**不再持散文**（docs §5.4「lint 不持有任何词表副本」），
        /// 而是读 `SkillCostRules.ScopeChoices` / `OpChoices`。
        /// 反证：把「self/slot/school/tag/all」抄回去 —— 字面量回潮即红（此时词表扩容又会静默漂移）。
        /// </summary>
        [Fact]
        public void H1_LintAndPlan_HoldNoVocabularyProse()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("SkillCostRules.ScopeChoices", lint);
            Assert.Contains("SkillCostRules.OpChoices", lint);
            Assert.DoesNotContain("self / slot / school / tag / all", lint);
            Assert.DoesNotContain("set / reset / add", lint);
            Assert.DoesNotContain("self/slot/school/tag/all", lint);
            Assert.DoesNotContain("set/reset/add", lint);

            string plan = ReadSource("src", "Core", "SkillPrimitivePlan.cs");
            Assert.Contains("SkillCostRules.ScopeChoices", plan);
            Assert.Contains("SkillCostRules.OpChoices", plan);
            Assert.DoesNotContain("self/slot/school/tag/all", plan);
            Assert.DoesNotContain("set/reset/add", plan);       // 第三份散文漏了 shift 别名，已改为派生
        }

        /// <summary>
        /// 计划编译期（`SkillPrimitivePlan.TryBuildPayload`）的报错文案同样从词表派生 ——
        /// 且**必须带别名**：以前写「合法值：set/reset/add」漏了 `shift`（运行时与 lint 都认的写法）。
        /// </summary>
        [Fact]
        public void H1_PlanCompileError_DisclosesAliases()
        {
            string scopeError = CompileError("set_cooldown_or_flag:flag=set_cd,cooldown=12,cd_scope=everyone");
            Assert.Contains("合法值：" + SkillCostRules.ScopeChoices, scopeError);
            Assert.Contains("group", scopeError);

            string opError = CompileError("set_cooldown_or_flag:flag=set_cd,cooldown=12,cd_op=multiply");
            Assert.Contains("合法值：" + SkillCostRules.OpChoices, opError);
            Assert.Contains("shift", opError);
        }

        // ============================================================================================
        // H2 · kind → 属性词表分派收敛
        // ============================================================================================

        /// <summary>
        /// 分派只有一个 kind 判定点：`StatVocabularyFor`（下拉入口 / 合并兜底 / `stat2` 全调它）。
        /// 反证：有人在 `StatEnumOptionsFor` 里再写一遍 `if (payloadKind == ApplyBuff)` —— 计数即红。
        /// </summary>
        [Fact]
        public void H2_ForgeStatDispatch_HasSingleKindJudgment()
        {
            string editing = ReadSource("src", "Core", "SkillForgeEditing.cs");

            Assert.Equal(1, CountOf(editing, "private static IReadOnlyList<string> StatVocabularyFor("));
            Assert.Equal(1, CountOf(editing, "== SkillPayloadKind.ApplyBuff) return SkillBuffVocabulary.Names"));
            Assert.Equal(1, CountOf(editing, "== SkillPayloadKind.ApplyDebuff) return SkillDebuffVocabulary.Names"));
            Assert.DoesNotContain("BuildStatEnumOptions(", editing);     // 旧的双份分派函数已并入

            int at = editing.IndexOf("public static IReadOnlyList<string> StatEnumOptionsFor(", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到 StatEnumOptionsFor");
            string entry = editing.Substring(at, 400);
            Assert.Contains("StatVocabularyFor(payloadKind)", entry);
            Assert.DoesNotContain("SkillPayloadKind.Apply", entry);      // 入口自己不再判 kind
        }

        /// <summary>
        /// 收敛必须**行为等价**（缺省=旧行为）：增益/减益各给自己的词表本身、`stat2` 恒增益、
        /// 未知 kind 回两表合集（Ordinal 排序、条数 = 两表之和）。
        /// </summary>
        [Fact]
        public void H2_StatOptions_BehaviorEquivalence()
        {
            AssertSequence(SkillBuffVocabulary.Names, SkillForgeEditing.StatEnumOptionsFor(SkillPayloadKind.ApplyBuff));
            AssertSequence(SkillDebuffVocabulary.Names, SkillForgeEditing.StatEnumOptionsFor(SkillPayloadKind.ApplyDebuff));

            IReadOnlyList<string> merged = SkillForgeEditing.StatEnumOptionsFor(null);
            Assert.Equal(SkillBuffVocabulary.Names.Count + SkillDebuffVocabulary.Names.Count, merged.Count);
            for (int i = 1; i < merged.Count; i++)
            {
                // 仍是 Ordinal 序（旧口径 `Sort(StringComparer.Ordinal)` 的可见后果）
                Assert.True(StringComparer.Ordinal.Compare(merged[i - 1], merged[i]) <= 0,
                    "合并表不再是 Ordinal 序：" + merged[i - 1] + " -> " + merged[i]);
            }

            // 非增益/减益块（如 damage）与 null 同一条兜底分支
            AssertSequence(merged, SkillForgeEditing.StatEnumOptionsFor(SkillPayloadKind.Damage));

            // `stat2` 只被 apply_buff 消费 ⇒ 恒取增益词表（与带 kind 的 stat 同表）
            AssertSequence(SkillBuffVocabulary.Names, SkillForgeEditing.ParamEnumOptions("stat2"));
            AssertSequence(SkillForgeEditing.ParamEnumOptions("stat", SkillPayloadKind.ApplyBuff),
                SkillForgeEditing.ParamEnumOptions("stat2", SkillPayloadKind.ApplyBuff));
        }

        // ============================================================================================
        // H3 · 符号键红话术共享助手（AddSymbolRed）
        // ============================================================================================

        /// <summary>
        /// 话术只有一份定义、9 个分支全走它。
        /// 反证：任一分支把 `report.Issues.Add(Red(RParamValueSymbol, …))` 抄回去 —— 两个计数立刻红
        /// （话术前缀改了却漏改分支 = 两条口径不一的红，正是 R2-C/B3 那类「同语义两处各写」）。
        /// 计数 8→9（M8-R3-c-r3/G1）：新增的 `destination_mode` 词表外红也走同一个助手。
        /// </summary>
        [Fact]
        public void H3_SymbolRedPhrase_IsSingleSource()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");

            Assert.Equal(1, CountOf(lint, "private static void AddSymbolRed("));
            Assert.Equal(9, CountOf(lint, "AddSymbolRed(report, field, kv.Key, "));
            // 话术本体只剩助手那一行（键 + 线名 + 「」：+ 词表自己的错误 + 建议值）；
            // 其余红用的是别的后缀（「的取值「/「只在「/「未被任何…），与这份话术无关
            Assert.Equal(1, CountOf(lint, "ParamKeyWithWire(key) + \"」：\""));
            // 8 个分支里再没有手写这份话术（`… + error` 结尾）的
            Assert.Equal(1, CountOf(lint, "+ \"」：\" + error"));
        }

        /// <summary>
        /// 话术逐字不变（缺省=旧行为）：跨两个不同分支取红，前缀都必须等于
        /// `参数键「<键（线名）>」：` —— 同一个助手拼出来的，不可能一个带空格一个不带。
        /// </summary>
        [Fact]
        public void H3_SymbolRed_MessageFormatUnchangedAcrossBranches()
        {
            SkillDefLintIssue stat = Single(SkillDefV3Lint.LintSingle(
                Def(Payload(SkillPayloadKind.ApplyBuff, "stat", "slow", "value", "0.2", "duration", "5"))),
                SkillDefV3Lint.RParamValueSymbol);
            Assert.StartsWith("参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("stat") + "」：", stat.Message);
            Assert.Contains("不在增益词表内", stat.Message);

            SkillDefLintIssue scope = SingleBadValue("cd_scope", "everyone");
            Assert.StartsWith("参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("cd_scope") + "」：", scope.Message);
            Assert.Contains("不在冷却作用域词表内", scope.Message);
        }

        // ============================================================================================
        // H4 · 冷却 flag 标签：词表每个线名都必须有中文标签
        // ============================================================================================

        /// <summary>
        /// 按 `SkillCooldownFlagVocabulary.Names` 循环锁标签（R2-D1 遗留：`default: return value`
        /// 会静默回显英文）。反证：加第五个别名进 `Names` 却漏改 `CooldownFlagLabel` 的 switch ⇒
        /// 标签 == 线名（回显英文）⇒ 红；漏给枚举成员 ⇒ `TryParse` 失败 ⇒ 也红。
        /// </summary>
        [Fact]
        public void H4_CooldownFlagLabels_CoverEveryVocabularyName()
        {
            Assert.NotEmpty(SkillCooldownFlagVocabulary.Names);
            foreach (string wire in SkillCooldownFlagVocabulary.Names)
            {
                SkillCooldownFlag flag;
                Assert.True(SkillCooldownFlagVocabulary.TryParse(wire, out flag), "冷却 flag 词表项解析失败：" + wire);

                string label = SkillForgeFieldLabels.CooldownFlagLabel(wire);
                Assert.NotEqual(wire, label);                 // 回显英文 = 这一档漏了中文
                Assert.False(string.IsNullOrWhiteSpace(label));
                if (SkillCooldownFlagVocabulary.IsSet(flag))
                {
                    Assert.Contains("指定秒数", label);        // 三别名同义：都是「把冷却改成指定秒数」
                }
                else
                {
                    Assert.Contains("清空冷却", label);
                }
            }

            // 词表外的自由世界钩子标记名照旧原样回显（缺省=旧行为，不能被标签锁带歪）
            Assert.Equal("w15_ore_bonus", SkillForgeFieldLabels.CooldownFlagLabel("w15_ore_bonus"));
            Assert.Equal("", SkillForgeFieldLabels.CooldownFlagLabel(""));
        }

        /// <summary>
        /// 同族补锁（范围外但同款口子）：`CdOpLabel` 也是「词表线名 → 中文」的 switch，
        /// 同样带 `default: return value` —— 词表加了新动作/别名而漏改标签，玩家看到的就是英文原文。
        /// 反证：往 `OpNames` / `OpAliasNames` 加一项不改标签 ⇒ `label == wire` ⇒ 红。
        /// </summary>
        [Fact]
        public void H4_CdOpLabels_CoverEveryVocabularyNameAndAlias()
        {
            var wires = new List<string>();
            wires.AddRange(SkillCostRules.OpNames);
            wires.AddRange(SkillCostRules.OpAliasNames);
            Assert.NotEmpty(wires);
            foreach (string wire in wires)
            {
                string label = SkillForgeFieldLabels.CdOpLabel(wire);
                Assert.False(string.IsNullOrWhiteSpace(label), "冷却动作无中文标签：" + wire);
                Assert.NotEqual(wire, label);
            }

            Assert.Equal("", SkillForgeFieldLabels.CdOpLabel(""));   // 空值照旧原样回显
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>造一个「只带这个坏符号键」的最小定义并取它的 `param_value_symbol` 红。</summary>
        private static SkillDefLintIssue SingleBadValue(string key, string value)
        {
            SkillDefV3 def;
            if (key == "cd_scope" || key == "cd_op")
            {
                string[] kv = key == "cd_scope"
                    ? new[] { "flag", "set_cd", "cooldown", "3", "cd_scope", value }
                    : new[] { "flag", "set_cd", "cooldown", "3", "cd_op", value };
                def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, kv));
            }
            else
            {
                throw new ArgumentOutOfRangeException("key", key, "未覆盖的符号键");
            }
            return Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
        }

        /// <summary>跑计划编译期，返回报错文案（必须失败）。</summary>
        private static string CompileError(string payloads)
        {
            ActiveSkillRowV2 row = PayloadRow(payloads);
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error), "期望编译失败：" + payloads);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        /// <summary>最小可存定义（只测值域/文案规则，不夹带别的红）。</summary>
        private static SkillDefV3 Def(params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_R2D2B",
                WuhunId = "W01",
                School = "强攻",
                Name = "单源",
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

        private static SkillDefLintIssue Single(SkillDefLintReport report, string code)
        {
            var hits = report.Issues.Where(i => i.Code == code).ToList();
            Assert.Single(hits);
            return hits[0];
        }

        /// <summary>逐项比字符串序列（不用 <c>Assert.Equal(集合, 集合)</c>：xUnit 会选泛型引用相等重载）。</summary>
        private static void AssertSequence(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
        {
            Assert.NotNull(actual);
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++) Assert.Equal(expected[i], actual[i]);
        }

        /// <summary>最小 CSV 行（payload 串直接写，其余用固定值；与 SkillCostEconomyTests 同构）。</summary>
        private static ActiveSkillRowV2 PayloadRow(string payloads)
        {
            SkillParamMap tp;
            SkillParamMap dp;
            string err;
            Assert.True(SkillParamSyntax.TryParseParamMap("radius=5", out tp, out err), err);
            Assert.True(SkillParamSyntax.TryParseParamMap("", out dp, out err), err);
            List<SkillPayloadSpec> specs;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloads, out specs, out err), err);
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R2D2B",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "单源",
                School = "强攻",
                Cd = 10f,
                SpiritCost = 10f,
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = tp,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = dp,
                Payloads = specs
            };
        }

        /// <summary>
        /// 解析器 `switch` 段的每个 `case` 值都必须落在规范名表或别名表（空串放行，见上）。
        /// </summary>
        private static void AssertCasesDisclosed(string source, string signature,
            IReadOnlyList<string> names, IReadOnlyList<string> aliases)
        {
            List<string> cases = ParserCaseValues(source, signature);
            Assert.NotEmpty(cases);
            foreach (string value in cases)
            {
                if (value.Length == 0) continue;      // case ""：解析面专属，不披露
                if (names.Contains(value)) continue;  // 规范线名，已由 Names 披露
                Assert.True(aliases.Contains(value),
                    signature + " 认「" + value + "」，但规范名表与别名表都没有它 ⇒ lint hint 漏披露");
            }
        }

        /// <summary>取「方法签名 → 其后第一个 `default:`」这一段，抽出全部 `case "…":` 的字面值。</summary>
        private static List<string> ParserCaseValues(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at > 0, "找不到解析器签名：" + signature);
            int end = source.IndexOf("default:", at, StringComparison.Ordinal);
            Assert.True(end > at, "解析器 switch 里找不到 default 分支：" + signature);

            var values = new List<string>();
            foreach (Match m in Regex.Matches(source.Substring(at, end - at), "case \"([^\"]*)\":"))
            {
                values.Add(m.Groups[1].Value);
            }
            return values;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>不重叠计数（源码锁用：同一片段出现次数）。</summary>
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
