using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// M8-R2-C：**参数值域红**（C15 stat / C23 target 枚举残余 / C25 符号键残余）+ 两条清理锁（B3 共享助手、O1/O2 注释数字）。
    ///
    /// 背景（`E:/tools/dd-backlog/m8-retro-audit/98b-recheck-c53ef31.md`）：
    ///  1. **C15**：`stat`/`stat2` 的下拉跨 kind 合并、lint 全文件 0 处引用 `SkillBuffVocabulary`
    ///     ⇒ `apply_buff` 能存进 `stat=slow`、`apply_debuff` 能存进 44 维增益，lint 全绿，直到试放才报「不在词表内」；
    ///  2. **C23**：`target_params` 的六个枚举键（center/sort_by/targeting_phase/over_range/creature_filter/include_players）
    ///     在 lint 无值域分支 ⇒ 导入 JSON 写 `center="pint"` lint 全绿、编译期才红；
    ///     `include_players` 更是第三态（既不在 flag 集也不在枚举集）；
    ///  3. **C25**：`resource`/`mask`/`falloff`/`cd_scope*` 只有机制同源、没有值域红 ⇒ 坏值一路到试放/静默 0 匹配。
    ///
    /// 本文件锁六件事：
    ///  ① 三个域逐键坏值必红（人话 + 建议值），好值/别名不红（别名口径 = 运行期解析器口径，不另立标准）；
    ///  ② 单源纪律：值域判定全部复用既有词表的 TryParse（源码锁，禁止第二套名单）；
    ///  ③ `include_players` 第三态归位：不是 0/1 开关键、不是数值键，而是与另外五个同类的枚举键；
    ///  ④ `composition` 的值域红只有一处（既有 `composition_invalid`），不因本批出第二条；
    ///  ⑤ 基线零变化：505 行 CSV + 14 模板不因新规则出现新红（缺省=旧行为）；
    ///  ⑥ 清理项：B3 两域共享同一段「必需键缺失」话术骨架；O1/O2 注释里的行数 = CSV 实测行数。
    /// </summary>
    public sealed class SkillDefLintValueDomainTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // C15 · stat / stat2 按效果块 kind 分供词表
        // ============================================================================================

        [Fact]
        public void C15_ApplyBuff_WithDebuffWord_IsRed()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyBuff, "stat", "slow", "value", "0.2", "duration", "5"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在增益词表内", issue.Message);
            Assert.Contains("damage_pct", issue.Suggestion);   // 建议值来自增益词表本身（不是第二份名单）
        }

        [Fact]
        public void C15_ApplyDebuff_WithBuffWord_IsRed()
        {
            var def = Def(Payload(SkillPayloadKind.ApplyDebuff, "stat", "damage_pct", "value", "0.2", "duration", "5"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在减益词表内", issue.Message);
            Assert.Contains("slow", issue.Suggestion);
        }

        [Fact]
        public void C15_Stat2_IsJudgedByBuffVocabulary()
        {
            // stat2 只被 apply_buff 消费（副属性也是增益），写减益词同样红
            var def = Def(Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "stat2", "vuln", "value", "0.1", "value2", "0.1", "duration", "5"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在增益词表内", issue.Message);
        }

        [Fact]
        public void C15_CorrectPairs_AreGreen()
        {
            var def = Def(
                Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct", "value", "0.2", "duration", "5"),
                Payload(SkillPayloadKind.ApplyDebuff, "stat", "stun", "value", "1", "duration", "2"));
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.True(report.CanSave);
        }

        [Fact]
        public void C15_EveryVocabularyWord_IsAccepted_ForItsOwnKind()
        {
            // 逐词遍历两张词表：各自 kind 下全部放行（防止值域集合比词表窄 = 把合法值判红）
            foreach (string word in SkillBuffVocabulary.Names)
            {
                var def = Def(Payload(SkillPayloadKind.ApplyBuff, "stat", word, "value", "0.1", "duration", "5"));
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
            foreach (string word in SkillDebuffVocabulary.Names)
            {
                var def = Def(Payload(SkillPayloadKind.ApplyDebuff, "stat", word, "value", "0.1", "duration", "5"));
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
        }

        [Fact]
        public void C15_ForgeOptions_AreSplitByKind()
        {
            IReadOnlyList<string> buff = SkillForgeEditing.StatEnumOptionsFor(SkillPayloadKind.ApplyBuff);
            IReadOnlyList<string> debuff = SkillForgeEditing.StatEnumOptionsFor(SkillPayloadKind.ApplyDebuff);
            IReadOnlyList<string> legacy = SkillForgeEditing.StatEnumOptionsFor(null);

            Assert.Equal(SkillBuffVocabulary.Names, buff);      // 单源：直接就是增益词表本身
            Assert.Equal(SkillDebuffVocabulary.Names, debuff);
            foreach (string w in buff) Assert.DoesNotContain(w, SkillDebuffVocabulary.Names);
            Assert.Equal(SkillBuffVocabulary.Names.Count + SkillDebuffVocabulary.Names.Count, legacy.Count);

            // 带 kind 的入口：stat 按 kind 分供；stat2 恒取增益（只有 apply_buff 消费它）
            Assert.Equal(SkillDebuffVocabulary.Names, SkillForgeEditing.ParamEnumOptions("stat", SkillPayloadKind.ApplyDebuff));
            Assert.Equal(SkillBuffVocabulary.Names, SkillForgeEditing.ParamEnumOptions("stat", SkillPayloadKind.ApplyBuff));
            Assert.Equal(SkillBuffVocabulary.Names, SkillForgeEditing.ParamEnumOptions("stat2", SkillPayloadKind.ApplyBuff));
            // 本处两组取值恰好同表（**不等于**「这两键与 kind 无关」）：`type` 是三条 kind 分供键之一，
            // 只在 break_terrain / cleanse 才分供，此处 apply_buff 落进 TypeEnumOptionsFor 的 default 伤害表
            // ⇒ 与单参（kind=null）同表；`mask` 才是与 kind 无关的全局单表。本断言只证明「这两组输入同表」，
            // 防的是分供改造把别的键带歪（换成 BreakTerrain 断 `type` 立刻不等）。
            Assert.Equal(SkillForgeEditing.ParamEnumOptions("type"), SkillForgeEditing.ParamEnumOptions("type", SkillPayloadKind.ApplyBuff));
            Assert.Equal(SkillForgeEditing.ParamEnumOptions("mask"), SkillForgeEditing.ParamEnumOptions("mask", SkillPayloadKind.BreakTerrain));
        }

        // 批 C P3c（撤专家 raw）：原 C15_PanelPayloadRow_PassesPayloadKindToEnumOptions **整条退役**——
        // 它锁的宿主方法 `BuildPayloadParamRow`（效果块「已有参数行」，旧字典编辑器里的枚举值下拉按块 kind 分供）
        // 已随专家 raw 整簇删除。撤掉之后工坊不再有「任意参数行」这个入口：效果块的参数面就是 meta 表那些行，
        // 枚举值来自 meta.EnumValues（本身按块种类定稿，不存在「两表合集」的错配面）。
        // API 侧（SkillForgeEditing.ParamEnumOptions 的 kind 重载）仍由本文件上方的 C15 分供锁覆盖，未留空档。

        /// <summary>
        /// R2-C-r2/C15 反向锁：投送/目标两个字典行**故意**不带 kind——这两张字典的键白名单里根本没有
        /// `stat`/`stat2`（真源 `SkillParamRules.DeliveryParamKeys` / `TargetParamKeys`），而 `BuildDictParamRow`
        /// 还会枚举用户手写进 JSON 的自定义键。所以这里保持单参 = 「旧行为兑底」，不是「忘了接」。
        /// 一旦有人把 stat 塞进字典键表，本锁先红，提醒把 kind 一起接过去。
        /// </summary>
        [Fact]
        public void C15_StatKeys_ArePayloadParams_NotDeliveryOrTargetParams()
        {
            // 批 C P3c：原锁的「BuildDictParamRow 保持单参」面板半边随专家 raw 退役（方法已删）；
            // 留下的核心事实仍然要守：stat/stat2 只属效果块参数，投送/目标参数白名单里没有它们
            //（真源 = SkillParamRules.*ParamKeys，词表漂了这条先红）。
            Assert.Contains("stat", SkillParamRules.PayloadParamKeys);
            Assert.Contains("stat2", SkillParamRules.PayloadParamKeys);
            Assert.DoesNotContain("stat", SkillParamRules.DeliveryParamKeys);
            Assert.DoesNotContain("stat2", SkillParamRules.DeliveryParamKeys);
            Assert.DoesNotContain("stat", SkillParamRules.TargetParamKeys);
            Assert.DoesNotContain("stat2", SkillParamRules.TargetParamKeys);
        }

        // ============================================================================================
        // C23 · target_params 六个枚举键的值域红
        // ============================================================================================

        [Theory]
        [InlineData("center", "pint")]
        [InlineData("sort_by", "farthest")]
        [InlineData("targeting_phase", "later")]
        [InlineData("over_range", "drop")]
        // `boss` 已改成合法派系词（M8-R4-a/C26），坏值样本改用永不会是派系的词
        [InlineData("creature_filter", "not_a_faction")]
        [InlineData("include_players", "maybe")]
        public void C23_TargetEnum_EachKey_RejectsBadValue(string key, string bad)
        {
            var def = DefWithTarget(key, bad);
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在", issue.Message);
            Assert.Contains("词表内", issue.Message);
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
        }

        [Theory]
        [InlineData("center", "auto")]
        [InlineData("center", "aim")]              // 别名 aim = point（运行期口径，lint 不许比它更窄）
        [InlineData("sort_by", "lowest_hp")]
        [InlineData("targeting_phase", "on_cast")] // 别名 on_cast = cast
        [InlineData("over_range", "reject")]
        [InlineData("creature_filter", "tamed")]
        [InlineData("include_players", "auto")]
        [InlineData("include_players", "1")]
        [InlineData("include_players", "0")]
        [InlineData("include_players", "always")]  // 别名 always = 1
        public void C23_TargetEnum_EachKey_AcceptsGoodValueAndAliases(string key, string good)
        {
            var def = DefWithTarget(key, good);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C23_IncludePlayers_ThirdStateIsEnumKey_NotFlagNorNumber()
        {
            // 第三态归位：它跟另外五个一样是「词表键」（auto/1/0 + 别名），
            // 不是 0/1 开关键（IsFlagParamKey 不收），也不是数值键 —— 所以值域红只能落在枚举分支里。
            Assert.False(SkillParamRules.IsFlagParamKey("include_players"));
            Assert.False(SkillParamRules.IsNumericParamKey("include_players"));
            Assert.Contains("auto", SkillTargetVocabulary.IncludePlayersNames);
            Assert.Contains("1", SkillTargetVocabulary.IncludePlayersNames);
            Assert.Contains("0", SkillTargetVocabulary.IncludePlayersNames);
        }

        // ============================================================================================
        // C25 · 符号键逐键值域红（stat 归 C15、flag/type 归 R2-D，本批不碰）
        // ============================================================================================

        [Theory]
        [InlineData("resource", "mana")]
        [InlineData("mask", "lava")]
        // R3a2：`falloff` 机制已删（连同其值域红）⇒ 本行撤除
        [InlineData("cd_scope", "party")]
        [InlineData("cd_op", "multiply")]
        public void C25_SymbolKey_EachKey_RejectsBadValue(string key, string bad)
        {
            var def = DefForSymbolKey(key, bad);
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains(bad, issue.Message);          // 坏值原样回显，玩家知道改哪个值
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
        }

        [Theory]
        [InlineData("resource", "hp")]
        [InlineData("resource", "spirit")]
        [InlineData("mask", "tree")]
        [InlineData("mask", "31")]          // 位掩码写法（0..31）同样合法
        [InlineData("falloff", "linear")]
        [InlineData("falloff", "1")]        // 0/1/2 数字写法
        [InlineData("cd_scope", "school")]
        [InlineData("cd_scope", "group")]   // 别名 group = tag
        [InlineData("cd_op", "add")]        // 规范名
        [InlineData("cd_op", "shift")]      // 别名
        public void C25_SymbolKey_EachKey_AcceptsGoodValueAndAliases(string key, string good)
        {
            var def = DefForSymbolKey(key, good);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C25_CdScopeValue_SchoolTypo_IsRed_BecauseItMatchesNothingAtRuntime()
        {
            // cd_scope=school 时 ScopeMatches 是逐字节比较 ⇒ 流派名写错 = 改了 0 个技能，运行时零提示
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3",
                "cd_scope", "school", "cd_scope_value", "火系"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在六系内", issue.Message);
            Assert.Contains("强攻", issue.Suggestion);
        }

        [Fact]
        public void C25_CdScopeValue_SlotMustBePositiveInteger()
        {
            var bad = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3",
                "cd_scope", "slot", "cd_scope_value", "第二槽"));
            Assert.Contains(SkillDefV3Lint.LintSingle(bad).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);

            var good = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3",
                "cd_scope", "slot", "cd_scope_value", "2"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(good).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C25_CdScopeValue_TagIsFreeLabel_NoVocabularyRed()
        {
            var def = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3",
                "cd_scope", "tag", "cd_scope_value", "火系连招"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void C25_Composition_KeepsSingleRedFromExistingRule()
        {
            // composition 的值域红已由收口片的 composition_invalid 覆盖；本批**故意不重复判**，
            // 否则同一个坏值会出两条红（这就是「同语义两处各写」的典型症状）。
            var def = Def(Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash", "composition", "fire@0.5+bogus@0.5"));
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RCompositionInvalid);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void R2D1_FlagFreeFormHookName_StaysFree_ButCdTyposAreRed()
        {
            // R2-C 时这里锁的是「flag / type 的值域该 R2-D 另批做」；R2-D1 已做完，锁的语义随之升级为：
            //  ① 自由世界钩子标记名（不含 cd/cooldown 字样）**永远不报值域红**（基线 15 行靠这条不回归）；
            //  ② 形似冷却 flag 的拼错值现在真的报红了（详细逐值用例在 SkillPayloadVocabDisclosureTests）。
            var freeForm = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "totally_made_up_flag", "cooldown", "3"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(freeForm).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);

            var typo = Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd2", "cooldown", "3"));
            Assert.Contains(SkillDefV3Lint.LintSingle(typo).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        // ============================================================================================
        // 单源纪律（源码锁）：值域判定必须复用既有词表，禁止第二套名单
        // ============================================================================================

        [Fact]
        public void SingleSource_LintCallsExistingVocabularyParsers()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            // C15
            Assert.Contains("SkillBuffVocabulary.TryParse(", lint);
            Assert.Contains("SkillDebuffVocabulary.TryParse(", lint);
            // C23
            Assert.Contains("SkillTargetVocabulary.TryParseCenter(", lint);
            Assert.Contains("SkillTargetVocabulary.TryParseSortBy(", lint);
            Assert.Contains("SkillTargetVocabulary.TryParseOverRange(", lint);
            Assert.Contains("SkillTargetVocabulary.TryParseTargetingPhase(", lint);
            Assert.Contains("SkillTargetVocabulary.TryParseCreatureFilter(", lint);
            Assert.Contains("SkillTargetVocabulary.TryParseIncludePlayers(", lint);
            // C25
            Assert.Contains("SkillResourceVocabulary.TryParse(", lint);
            Assert.Contains("SkillTerrainMaskRules.TryParse(", lint);
            // R3a2：falloff 词表红已随机制删（SkillDamageFalloff 整类删除）
            Assert.Contains("SkillCostRules.TryParseScope(", lint);
            Assert.Contains("SkillCostRules.TryParseOp(", lint);
        }

        [Fact]
        public void SingleSource_LintHoldsNoSecondVocabularyList()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            // 词表字面量只许活在词表类里：lint 里出现这些成员名的数组初始化就等于第二套名单
            Assert.DoesNotContain("new[] { \"nearest\"", lint);
            Assert.DoesNotContain("new[] { \"clamp\"", lint);
            Assert.DoesNotContain("new[] { \"slow\"", lint);
            Assert.DoesNotContain("new[] { \"damage_pct\"", lint);
            Assert.DoesNotContain("\"rock_big\"", lint);
            Assert.DoesNotContain("\"smooth\"", lint);
        }

        [Fact]
        public void SingleSource_ForgeStatOptionsComeFromVocabularyFields()
        {
            string editing = ReadSource("src", "Core", "SkillForgeEditing.cs");
            // R2-D2b/H2：kind → 属性词表的分派收敛成**单一函数**（旧的双份实现 BuildStatEnumOptions 已并入）；
            // 本锁钉「分派处直取词表本身」，不另抄名单（详细的分派单点锁见 SkillVocabHintSingleSourceTests.H2_*）
            int at = editing.IndexOf("private static IReadOnlyList<string> StatVocabularyFor(", StringComparison.Ordinal);
            Assert.True(at > 0, "SkillForgeEditing 里找不到 StatVocabularyFor");
            string body = editing.Substring(at, 500);
            Assert.Contains("SkillBuffVocabulary.Names", body);
            Assert.Contains("SkillDebuffVocabulary.Names", body);
        }

        // ============================================================================================
        // 缺省=旧行为：基线 505 行 + 模板库不得因新值域红变红
        // ============================================================================================

        [Fact]
        public void Baseline_505Rows_NoNewValueDomainRed()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
        }

        [Fact]
        public void Templates_NoNewValueDomainRed()
        {
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            Assert.Equal(14, archetypes.Count);
            foreach (var t in archetypes)
            {
                if (t == null || t.Definition == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(t.Definition).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
            foreach (var t in SkillDefV3TemplateSeeds.BuildModuleTemplates())
            {
                if (t == null || t.Definition == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(t.Definition).Issues,
                    i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            }
        }

        // ============================================================================================
        // B3 · 两域「必需键缺失」共用一段话术骨架（清理项）
        // ============================================================================================

        [Fact]
        public void B3_TwoDomains_ShareOneMissingKeyPhrase_Behavior()
        {
            // delivery 域：dash_move 缺 distance（R4a：multi_hit 已真删，改用位移形态取证同一句骨架）
            var deliveryDef = Def();
            deliveryDef.Delivery = SkillDelivery.DashMove;
            deliveryDef.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
            var deliveryIssue = Single(SkillDefV3Lint.LintSingle(deliveryDef), SkillDefV3Lint.RDeliveryRequiredKeyMissing);
            Assert.Contains("缺少必需参数", deliveryIssue.Message);
            Assert.False(string.IsNullOrEmpty(deliveryIssue.Suggestion));   // 建议值来自单源表

            // payload 域：dot 缺 duration
            var payloadDef = Def(Payload(SkillPayloadKind.Dot, "scale", "1", "type", "slash", "interval", "1"));
            var payloadIssue = Single(SkillDefV3Lint.LintSingle(payloadDef), SkillDefV3Lint.RPayloadRequiredKeyMissing);
            Assert.Contains("缺少必需参数", payloadIssue.Message);

            // 共享骨架的两端证据：同一条尾巴 + 同一句后果
            Assert.EndsWith("」，技能会编译失败、运行时加载不出", deliveryIssue.Message);
            Assert.EndsWith("」，技能会编译失败、运行时加载不出", payloadIssue.Message);
        }


        // ============================================================================================
        // O1 / O2 · 注释里的基线行数 = CSV 实测行数（清理项）
        // ============================================================================================

        [Fact]
        public void O1_O2_TableCommentsQuoteMeasuredBaselineRowCounts()
        {
            var rows = LoadActiveRows();
            int projectile = rows.Count(r => r.Delivery == SkillDelivery.Projectile);
            int persistentZone = rows.Count(r => r.Delivery == SkillDelivery.PersistentZone);
            int dashMove = rows.Count(r => r.Delivery == SkillDelivery.DashMove);

            Assert.Equal(21, projectile);   // 技能名实对齐波单1：W11_A04 改自身护盾，projectile 22→21
            Assert.Equal(38, persistentZone);
            Assert.Equal(39, dashMove);     // 技能名实对齐波单1：补 6 行 dash_move distance=6，32 行→38 行；M9 P0-1 补 S06_A08，38 行→39 行

            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("基线 " + projectile + " 行 projectile", lint);
            Assert.Contains("基线 " + persistentZone + " 行持续区域", lint);
            Assert.Contains("基线 " + dashMove + " 行 dash_move", lint);
            Assert.DoesNotContain("基线 35 行 projectile", lint);
            Assert.DoesNotContain("基线 37 行持续区域", lint);
        }

        // ============================================================================================
        // O2b · dash_move 的「基线 N 行」口径跨文件锁（测试硬化批 A2）
        // ============================================================================================

        /// <summary>
        /// O2b（测试硬化批 A2）：**所有**写「基线 N 行 dash_move」的注释都必须等于 CSV 实测行数。
        /// 缺陷回顾：技能名实对齐波单1 把 dash_move 从 32 行扩到 38 行，只改了 lint 注释（`SkillDefV3Lint.cs`），
        /// 同口径另有 5 处仍写 32（`SkillPrimitiveComponents.cs` 1 处 + 本文件 1 处 + `TraversalLandingSafetyTests.cs` 3 处）——
        /// 只因 O1/O2 锁只盯 lint 文件、且当时没覆盖 dash_move，才会一边绿一边漂。
        /// 本锁逐文件逐处比对：任何一处写错数字必红；`Equal(6)` 防「注释被删光后本锁变成空转」。
        /// </summary>
        [Fact]
        public void O2b_EveryDashMoveBaselineCommentMatchesMeasuredRowCount()
        {
            int dashMove = LoadActiveRows().Count(r => r.Delivery == SkillDelivery.DashMove);

            // 允许 kind 被反引号包住（`TraversalLandingSafetyTests` 的文档注释里写的是带反引号的 `dash_move`）。
            var caliber = new Regex(@"基线\s*([0-9]+)\s*行\s*`?dash_move`?", RegexOptions.CultureInvariant);

            string[][] sites =
            {
                new[] { "src", "Core", "SkillDefV3Lint.cs" },
                new[] { "src", "SkillPrimitiveComponents.cs" },
                new[] { "tests", "SkillDefLintValueDomainTests.cs" },
                new[] { "tests", "TraversalLandingSafetyTests.cs" },
            };

            int seen = 0;
            foreach (string[] parts in sites)
            {
                string site = string.Join("/", parts);
                string text = ReadSource(parts);
                foreach (Match m in caliber.Matches(text))
                {
                    seen++;
                    Assert.True(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) == dashMove,
                        "口径漂了：" + site + " 写「" + m.Value + "」，CSV 实测 dash_move 共 " + dashMove + " 行");
                }
            }

            // 已知口径点：lint 1 + SkillPrimitiveComponents 1 + 本文件 1 + TraversalLandingSafetyTests 3。
            // 数字变了就说明加了/删了注释，必须人工确认后再改这里（防静默漂）。
            Assert.Equal(6, seen);
        }

        // ============================================================================================
        // B5 · 文档层口径（投送必需键单源表 + lint 红）已同步
        // ============================================================================================

        [Fact]
        public void B5_Doc_DeliveryRequiredKeysLayerIsDocumented()
        {
            // 文档不同步 = 「代码挡了、没人知道为什么」：参数契约 §5.3 必须能查到
            // 落种表 ↔ lint 红 ↔ 语法层真源 这三层关系（R2-0 引入，R2-C 补文档）。
            string doc = ReadSource("docs", "参数契约.md");
            Assert.Contains("delivery_required_key_missing", doc);
            Assert.Contains("payload_required_key_missing", doc);
            Assert.Contains("DeliveryRequiredKeys.ForShape", doc);
            Assert.Contains("PayloadRequiredKeys.ForKind", doc);
            Assert.Contains("5.3 必需键单源表", doc);
            Assert.Contains("5.4 值域红", doc);
            // G-1（R2-C-r3）：内容**过时**比缺失更难发现——r2 已把面板 payload 两个调用点接上 kind，
            // 文档却仍写着「两个调用点仍走单参 / 改传 kind 属另一批」。所以这里不只 Contains 存在性，
            // 还要反查「已被现实推翻的旧口径」不在。
            Assert.DoesNotContain("边界不含 SkillForgePanel", doc);
            Assert.DoesNotContain("属另一批", doc);
            Assert.DoesNotContain("两个调用点仍走", doc);
            Assert.Contains("BuildPayloadParamRow", doc);
            Assert.Contains("BuildAddKeyValueRow", doc);
        }

        /// <summary>
        /// O-3（R2-C-r3）：§5.3 表里 payload 域的「落种」格必须写真入口 `ApplyPayloadKindSeedDefaults`
        /// （`SkillForgeEditing.cs` 的 private 成员，新建/切 kind 补必需键）；`SeedParamDefaults` 只管
        /// 目标/投送两字典（它枚举的是 `SkillForgeCardKind`），写错入口 = 排查时抓错函数。
        /// </summary>
        [Fact]
        public void O3_Doc_PayloadSeedColumn_NamesApplyPayloadKindSeedDefaults()
        {
            string doc = ReadSource("docs", "参数契约.md");
            string payloadRow = DocTableRow(doc, "PayloadRequiredKeys.ForKind");
            string deliveryRow = DocTableRow(doc, "DeliveryRequiredKeys.ForShape");

            Assert.Contains("ApplyPayloadKindSeedDefaults", payloadRow);
            Assert.DoesNotContain("SeedParamDefaults", payloadRow);

            // 投送落种仍是 SeedParamDefaults 的 Delivery 分支：两域入口不同，文档也得写清（不许再「同上」含糊）。
            Assert.Contains("SeedParamDefaults", deliveryRow);
            Assert.DoesNotContain("ApplyPayloadKindSeedDefaults", deliveryRow);
            Assert.DoesNotContain("同上", deliveryRow);
        }

        // 批 C P3c（撤专家 raw）：原 O1_ForgeAddRow_ValueDropdownIsAlsoSplitByKind **整条退役**——
        // 效果块「添加任意参数」行（BuildAddKeyValueRow / ResolveAddValue）随旧字典编辑器删除，
        // 连带「添加路径绕过 kind 分供」这个缺陷面一起消失（现在根本没有新增参数行的入口）。
        // 防止将来有人把加行入口加回来却不接 kind：下面这把反向锁钉住「不存在加行入口」本身。
        [Fact]
        public void O1_ForgeAddRow_Withdrawn_NoArbitraryParamAddEntry()
        {
            string source = ReadSource("src", "SkillForgePanel.cs");
            Assert.DoesNotContain("BuildAddKeyValueRow", source);
            Assert.DoesNotContain("ResolveAddValue", source);
            Assert.DoesNotContain("TryAddPayloadParam", source);
            Assert.DoesNotContain("TryAddParamDictEntry", source);
        }

        // ============================================================================================
        // M8-R3-c-r3/G1 · destination_mode 的词表外值必须红（此前假绿）
        // ============================================================================================

        [Fact]
        public void G1_DestinationMode_OutsideVocabulary_IsRed()
        {
            // G1（闸门 gate-r3-c.md）：`CheckParamValues` 此前没有 destination_mode 分支，
            // 语法层拒「to_moon」但 lint 全绿（假绿）；且 `SkillDefV3Lint:1451` 注释谎称「已由值域红负责」。
            var def = Def(Payload(SkillPayloadKind.TeleportTargets, "destination_mode", "to_moon", "radius", "5"));
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            // 话术取自 TryResolveTeleportDestinationMode（与语法层/传送目标红同一函数，禁第二份名单）
            Assert.Contains("不在四态内", issue.Message);
            Assert.Contains("to_aim_point", issue.Suggestion);
        }

        [Fact]
        public void G1_DestinationMode_InDeliveryParams_OutsideVocabulary_IsRed()
        {
            // 常用路径：dash_move 的 destination_mode 写在 delivery_params（基线 39 行 dash_move 全走未写两键，
            // 但 forge 里手写/CSV 导入写错值就是这条）——此前同样 0 红。
            var def = Def();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillDisplacementRules.DestinationModeKey, "to_moon" }
            };
            var issue = Single(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不在四态内", issue.Message);
        }

        [Fact]
        public void G1_DestinationMode_NoneStaysLegalInDelivery_AndTeleportSemanticRedIsNotDuplicated()
        {
            // 缺省=旧行为的一半：`none` 在 delivery 层是合法值（SkillDisplacementRules.TryResolve 收它，语法层也收），
            // 不能因为 G1 的分支把它误红。
            var delivery = Def();
            delivery.Delivery = SkillDelivery.DashMove;
            delivery.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillDisplacementRules.DestinationModeKey, "none" }
            };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(delivery).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);

            // teleport_targets 拒 none 是**另一条**语义红（带效果块前缀），仍只报一条 —— 两处互斥不双报。
            var teleport = Def(Payload(SkillPayloadKind.TeleportTargets, "destination_mode", "none", "radius", "5"));
            SkillDefLintIssue only = Single(SkillDefV3Lint.LintSingle(teleport), SkillDefV3Lint.RParamValueSymbol);
            Assert.Contains("不能是 none", only.Message);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>取 markdown 表格里包含某标记的那一张表行（文档内容锁用）。</summary>
        private static string DocTableRow(string doc, string marker)
        {
            string[] lines = doc.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("|", StringComparison.Ordinal) && lines[i].Contains(marker)) return lines[i];
            }
            Assert.Fail("文档表格里找不到标记行：" + marker);
            return null;
        }

        /// <summary>最小可存定义（只测值域规则，不夹带别的红）。</summary>
        private static SkillDefV3 Def(params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_R2C",
                WuhunId = "W01",
                School = "强攻",
                Name = "值域",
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

        private static SkillDefV3 DefWithTarget(string key, string value)
        {
            var def = Def();
            def.TargetParams = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "radius", "5" },
                { key, value }
            };
            return def;
        }

        /// <summary>按符号键所属的最小合法效果块造定义（resource→heal_resource、mask→break_terrain、其余→damage/set_cooldown）。</summary>
        private static SkillDefV3 DefForSymbolKey(string key, string value)
        {
            switch (key)
            {
                case "resource":
                    return Def(Payload(SkillPayloadKind.HealResource, "resource", value, "amount", "10"));
                case "mask":
                    return Def(Payload(SkillPayloadKind.BreakTerrain, "radius", "6", "mask", value));
                case "falloff":
                    return Def(Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash", "falloff", value));
                case "cd_scope":
                    return Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3", "cd_scope", value));
                case "cd_op":
                    return Def(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "set_cd", "cooldown", "3", "cd_op", value));
                default:
                    throw new ArgumentOutOfRangeException("key", key, "未覆盖的符号键");
            }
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

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>取文件里某个方法声明起始到下一个成员声明之前的整段源码（源码锁切片用）。</summary>
        private static string MethodBody(string source, string anchor)
        {
            int start = source.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(start >= 0, "源码里找不到方法：" + anchor);
            int next = source.IndexOf("\n        private static ", start + anchor.Length, StringComparison.Ordinal);
            Assert.True(next > start, "找不到方法体边界：" + anchor);
            return source.Substring(start, next - start);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>不重叠计数（源码锁用：同一字面量出现次数）。</summary>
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
    }
}
