using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // G21 削韧处决窗口 · C3-5 片：专用编辑器 + 专家档披露 + Entries 移除 + 编辑 API 的 xUnit 契约。
    //
    // 锁面（对应设计 forge-editor-g21-g24-design.md §5.1 / §5.2 / §5.4 / §6.3）：
    //   ① 分派形状锁（W1 M5/M6 口径）：Group 条件 + 字段字面量 + 紧接 Build*Editor + continue，四件缺一即红；
    //   ② 收集锁：finisher_window 在顶层收集列表里**能被收出来**（单档化后无档可判；档位锁随
    //      vestigial SkillForgeTier 类型在退役批·R2b 清）；
    //   ③ Entries 移除锁：条目彻底消失（不是换表面），清单总数 14→13（C4-5 再减一项 → 12，本行锁随动）；
    //   ④ 编辑 API：缺省零残留（不落空壳）/ 逐项改回默认归 null / JSON 往返字节稳定 / 脏值与值域分层；
    //   ⑤ 行输入判定真值表（红类拒收、黄类放行）；
    //   ⑥ 本地化：forge_finisher_note 中英成对 + 必含「非即死」「与改造槽硬直标签重叠」两句语义；
    //   ⑦ 源码锁：面板不写第二份词表/标签/区间/算术（全部转调 Core 单源）。
    //
    // [Collection]（2026-12-04 监工 P0 热修）：本类用例会翻转进程级全局 L.UseEnglish（虽然每个用例都 try/finally 还原），
    // 但 xUnit 默认「一类一集合并行」——不归队就会与 SkillModifierLintTests 的「钳」中文断言交错（读英文 = 偶发假红，
    // merger 实证全量 4 跑 1 红、两类定向对跑 6 中 2 红）。全仓凡碰 L.UseEnglish 的类都必须同属 StaticRuntimeState 集合
    // 串行跑（先例：AffixTests / ConfigDefaultMigrationRulesTests / SkillModifierLocalizationTests）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class FinisherWindowEditorTests
    {
        private const string Field = "finisher_window";

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_FIN_EDITOR", WuhunId = "W01", Name = "处决编辑测试" };
        }

        // ============================================================================================
        // 一、分派形状锁（Group 条件 + 字段字面量 + Build*Editor + continue；先剔注释再锚）
        // ============================================================================================

        // ============================================================================================
        // 二、收集锁（单档化：顶层收集列表必须收出处决窗口这一行）
        // ============================================================================================

        [Fact]
        public void FinisherWindow_CollectedTopLevel_NotSwallowedByAnyNameList()
        {
            // 反向锁（防误删）：本字段若落进隐藏/只读/默认值隐藏任一名单，专用编辑器就永远画不出来。
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi(Field));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyDisplay(Field));
            Assert.False(SkillForgeFieldLayering.IsDefaultValueHidden(Field));
            Assert.False(SkillForgeFieldLayering.IsHandledByRootSection(Field));
            var collected = SkillForgeFieldControls.CollectTopLevel(Def(), null);
            Assert.Contains(collected, c => string.Equals(c.Field, Field, StringComparison.Ordinal));
        }

        // ============================================================================================
        // 三、Entries 移除锁（13→12；不是换表面，是彻底消失）
        // ============================================================================================

        [Fact]
        public void UnimplementedEntries_FinisherWindowRemoved_EntriesEmpty()
        {
            Assert.Equal(SkillForgeEditing.SkillForgeUnimplementedSurface.None,
                SkillForgeEditing.SkillForgeUnimplemented.SurfaceOf(Field));

            var entries = SkillForgeEditing.SkillForgeUnimplemented.Entries;
            // 8→4→3→2→1→0：toggle（G45 C2c）/ cast_queue（G27）/ resource_convert（G26 C9）先后随专用编辑器落地移除，subchannel 随尘 2026-12-04 夜拍板取消 ⇒ 清单已空（Entries 终态 0）
            Assert.Empty(entries);
            Assert.DoesNotContain(entries, e => string.Equals(e.Field, Field, StringComparison.Ordinal));
            // 同批邻居未误删（防「顺手删多一行」；combo_window 已随 C4-5 移除、subchannel 随拍板取消 ⇒ 清单一条不剩）
            Assert.DoesNotContain(entries, e => string.Equals(e.Field, "subchannel", StringComparison.Ordinal));
            // 无重复登记
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.True(seen.Add(entries[i].Field), "清单重复字段：" + entries[i].Field);
            }
        }

        // ============================================================================================
        // 四、编辑 API：缺省零残留 / 归 null / 往返 / 脏值分层
        // ============================================================================================

        [Fact]
        public void EditApi_Defaults_NoObject()
        {
            var def = Def();
            Assert.Null(SkillForgeEditing.GetFinisherWindow(def));
            Assert.False(SkillForgeEditing.GetFinisherWindowEnabled(def));
            Assert.Equal("staggered", SkillForgeEditing.GetFinisherWindowTrigger(def));
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, SkillForgeEditing.GetFinisherWindowHpThreshold(def));
            Assert.Equal(SkillFinisherRules.NeutralFactor, SkillForgeEditing.GetFinisherWindowMultiplier(def));
            Assert.Equal(0f, SkillForgeEditing.GetFinisherWindowCost(def));
            Assert.True(SkillForgeEditing.IsDefaultFinisherWindow(null));
            Assert.Contains("\"finisher_window\":{}", SkillDefV3Json.Serialize(def));

            // 关→关：无对象可关 ⇒ 不凭空造对象（与 true_body_variant 同款）
            Assert.False(SkillForgeEditing.SetFinisherWindowEnabled(def, false));
            Assert.Null(def.FinisherWindow);
            // 空定义一律不抛、不落盘
            Assert.False(SkillForgeEditing.SetFinisherWindowEnabled(null, true));
            Assert.False(SkillForgeEditing.SetFinisherWindowTrigger(null, "low_hp"));
            Assert.False(SkillForgeEditing.SetFinisherWindowHpThreshold(null, 0.5f));
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(null, 2f));
            Assert.False(SkillForgeEditing.SetFinisherWindowCost(null, 1f));
            Assert.False(SkillForgeEditing.SetFinisherWindow(null, true, "either", 0.5f, 2f, 1f));
        }

        [Fact]
        public void EditApi_BackToDefaults_DropsObject()
        {
            // 逐项改回默认 ⇒ 对象归 null（不落空壳；与未编辑定义序列化逐字节等价）
            var def = Def();
            Assert.True(SkillForgeEditing.SetFinisherWindowEnabled(def, true));
            Assert.NotNull(def.FinisherWindow);
            Assert.True(SkillForgeEditing.SetFinisherWindowEnabled(def, false));
            Assert.Null(def.FinisherWindow);

            Assert.True(SkillForgeEditing.SetFinisherWindowTrigger(def, "low_hp"));
            Assert.NotNull(def.FinisherWindow);       // 非默认 trigger 保留（不许把用户选择吞掉）
            Assert.False(SkillForgeEditing.GetFinisherWindowEnabled(def)); // 配 trigger 不改 Enabled
            Assert.True(SkillForgeEditing.SetFinisherWindowTrigger(def, "staggered"));
            Assert.Null(def.FinisherWindow);

            Assert.True(SkillForgeEditing.SetFinisherWindowHpThreshold(def, 0.6f));
            Assert.NotNull(def.FinisherWindow);
            Assert.True(SkillForgeEditing.SetFinisherWindowHpThreshold(def, SkillFinisherRules.DefaultHpThreshold));
            Assert.Null(def.FinisherWindow);

            Assert.True(SkillForgeEditing.SetFinisherWindowMultiplier(def, 2f));
            Assert.NotNull(def.FinisherWindow);
            Assert.True(SkillForgeEditing.SetFinisherWindowMultiplier(def, SkillFinisherRules.NeutralFactor));
            Assert.Null(def.FinisherWindow);

            Assert.True(SkillForgeEditing.SetFinisherWindowCost(def, 4f));
            Assert.NotNull(def.FinisherWindow);
            Assert.True(SkillForgeEditing.SetFinisherWindowCost(def, 0f));
            Assert.Null(def.FinisherWindow);

            // P2-3：execute 不是默认态 ⇒ 单独勾上时对象不得被归一吞掉（否则手写的即死配置静默失效）
            Assert.False(SkillForgeEditing.GetFinisherWindowExecute(def));
            Assert.True(SkillForgeEditing.SetFinisherWindowExecute(def, true));
            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Execute);
            Assert.True(SkillForgeEditing.SetFinisherWindowExecute(def, false));
            Assert.Null(def.FinisherWindow);
        }

        [Fact]
        public void EditApi_Edits_SurviveJsonRoundTrip_BytesStable()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.SetFinisherWindowEnabled(def, true));
            Assert.True(SkillForgeEditing.SetFinisherWindowTrigger(def, "low_hp"));
            Assert.True(SkillForgeEditing.SetFinisherWindowHpThreshold(def, 0.45f));
            Assert.True(SkillForgeEditing.SetFinisherWindowMultiplier(def, 2.5f));
            Assert.True(SkillForgeEditing.SetFinisherWindowCost(def, 7.5f));

            string json = SkillDefV3Json.Serialize(def);
            // 子键序 Ordinal 升序（cost < enabled < hp_threshold < multiplier < trigger），值与编辑器写入逐字一致
            Assert.Contains(
                "\"finisher_window\":{\"cost\":7.5,\"enabled\":true,\"execute\":false,\"hp_threshold\":0.45,\"multiplier\":2.5,\"trigger\":\"low_hp\"}",
                json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.True(SkillForgeEditing.GetFinisherWindowEnabled(back));
            Assert.Equal("low_hp", SkillForgeEditing.GetFinisherWindowTrigger(back));
            Assert.Equal(0.45f, SkillForgeEditing.GetFinisherWindowHpThreshold(back));
            Assert.Equal(2.5f, SkillForgeEditing.GetFinisherWindowMultiplier(back));
            Assert.Equal(7.5f, SkillForgeEditing.GetFinisherWindowCost(back));
            Assert.Equal(json, SkillDefV3Json.Serialize(back)); // 规范化字节稳定（往返不变形）

            // 归 null 的一侧：未编辑定义往返也逐字节稳定（{} ⇒ null ⇒ {}）
            var plain = Def();
            string plainJson = SkillDefV3Json.Serialize(plain);
            SkillDefV3 plainBack;
            Assert.True(SkillDefV3Json.TryDeserialize(plainJson, out plainBack, out error), error);
            Assert.Null(plainBack.FinisherWindow);
            Assert.Equal(plainJson, SkillDefV3Json.Serialize(plainBack));
        }

        [Fact]
        public void EditApi_RejectsDirtyAndOutOfRange()
        {
            // 红类（lint 红）一律拒收，一个字段都不落盘
            var def = Def();
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(def, float.NaN));
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(def, float.NegativeInfinity));
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(def, 0f));
            Assert.False(SkillForgeEditing.SetFinisherWindowMultiplier(def, -1f));
            Assert.False(SkillForgeEditing.SetFinisherWindowHpThreshold(def, -0.01f));
            Assert.False(SkillForgeEditing.SetFinisherWindowHpThreshold(def, 1.01f));
            Assert.False(SkillForgeEditing.SetFinisherWindowHpThreshold(def, float.NaN));
            Assert.False(SkillForgeEditing.SetFinisherWindowHpThreshold(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetFinisherWindowCost(def, -0.01f));
            Assert.False(SkillForgeEditing.SetFinisherWindowCost(def, float.NaN));
            Assert.False(SkillForgeEditing.SetFinisherWindowCost(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetFinisherWindowTrigger(def, "nope"));
            Assert.False(SkillForgeEditing.SetFinisherWindowTrigger(def, ""));
            Assert.False(SkillForgeEditing.SetFinisherWindowTrigger(def, null));
            Assert.Null(def.FinisherWindow); // 全被拒 ⇒ 零残留

            // 边界值可落盘（0 / 1 是声明域端点，不是脏值）
            Assert.True(SkillForgeEditing.SetFinisherWindowHpThreshold(def, 0f));
            Assert.True(SkillForgeEditing.SetFinisherWindowHpThreshold(def, 1f));
            // 黄类（lint 黄 = advisory）放行：[0.5,3.0] 之外的有限正值由运行时钳端点 + lint 黄字提示
            Assert.True(SkillForgeEditing.SetFinisherWindowMultiplier(def, 0.25f));
            Assert.Equal(0.25f, SkillForgeEditing.GetFinisherWindowMultiplier(def));
            Assert.True(SkillForgeEditing.SetFinisherWindowMultiplier(def, 5f));
            Assert.Equal(5f, SkillForgeEditing.GetFinisherWindowMultiplier(def));
        }

        [Fact]
        public void EditApi_AtomicSet_NoPartialWrite()
        {
            var def = Def();
            Assert.True(SkillForgeEditing.SetFinisherWindow(def, true, "either", 0.25f, 2f, 3f));
            Assert.True(SkillForgeEditing.GetFinisherWindowEnabled(def));
            Assert.Equal("either", SkillForgeEditing.GetFinisherWindowTrigger(def));
            Assert.Equal(0.25f, SkillForgeEditing.GetFinisherWindowHpThreshold(def));
            Assert.Equal(2f, SkillForgeEditing.GetFinisherWindowMultiplier(def));
            Assert.Equal(3f, SkillForgeEditing.GetFinisherWindowCost(def));

            // 任一项非法 ⇒ 整体拒写，既有值一字不改（不留半改状态）
            Assert.False(SkillForgeEditing.SetFinisherWindow(def, false, "low_hp", 0.9f, 0f, 9f));   // multiplier 非法
            Assert.False(SkillForgeEditing.SetFinisherWindow(def, false, "low_hp", 1.5f, 1.5f, 9f)); // threshold 越界
            Assert.False(SkillForgeEditing.SetFinisherWindow(def, false, "bogus", 0.9f, 1.5f, 9f));  // trigger 词表外
            Assert.False(SkillForgeEditing.SetFinisherWindow(def, false, "low_hp", 0.9f, 1.5f, -1f)); // cost 负
            Assert.Equal("either", SkillForgeEditing.GetFinisherWindowTrigger(def));
            Assert.True(SkillForgeEditing.GetFinisherWindowEnabled(def));
            Assert.Equal(0.25f, SkillForgeEditing.GetFinisherWindowHpThreshold(def));
            Assert.Equal(2f, SkillForgeEditing.GetFinisherWindowMultiplier(def));
            Assert.Equal(3f, SkillForgeEditing.GetFinisherWindowCost(def));

            // 原子写也能把整窗写回默认 ⇒ 归一去对象
            Assert.True(SkillForgeEditing.SetFinisherWindow(def, false, "staggered", SkillFinisherRules.DefaultHpThreshold,
                SkillFinisherRules.NeutralFactor, 0f));
            Assert.Null(def.FinisherWindow);
        }

        // ============================================================================================
        // 五、行输入判定真值表（面板 onEndEdit 消费；红类拒收、黄类放行）
        // ============================================================================================

        [Theory]
        [InlineData("0", null)]
        [InlineData("0.3", null)]
        [InlineData("1", null)]
        [InlineData("1.5", "err")]     // > 1 越界 = lint 红 range_violation
        [InlineData("-0.1", "err")]
        [InlineData("abc", "err")]
        [InlineData("NaN", "err")]     // 解析器拒 NaN/±Inf（SkillParamSyntax.TryParseNumber）
        [InlineData("", "err")]
        public void RowError_HpThreshold_TruthTable(string raw, string expect)
        {
            float parsed;
            string err = SkillForgeEditing.FinisherHpThresholdRowError(raw, out parsed);
            Assert.Equal(expect == null, err == null);
            if (err != null) Assert.Equal(0f, parsed); // 非法输入解析值归 0（面板回弹分支不用它落盘）
            else Assert.True(parsed >= 0f && parsed <= 1f);
        }

        [Theory]
        [InlineData("0.5", null)]      // 端点合法
        [InlineData("1", null)]
        [InlineData("3", null)]
        [InlineData("5", null)]        // 黄类：越出 0.5..3 仍放行（lint 黄字 advisory）
        [InlineData("0.1", null)]      // 低于下限同样放行
        [InlineData("0", "err")]       // 0/负 = 脏值红（运行时会回落中性）
        [InlineData("-2", "err")]
        [InlineData("abc", "err")]
        [InlineData("Infinity", "err")]
        public void RowError_Multiplier_TruthTable(string raw, string expect)
        {
            float parsed;
            string err = SkillForgeEditing.FinisherMultiplierRowError(raw, out parsed);
            Assert.Equal(expect == null, err == null);
            if (err == null) Assert.True(parsed > 0f);
        }

        [Theory]
        [InlineData("0", null)]
        [InlineData("12.5", null)]
        [InlineData("-1", "err")]
        [InlineData("abc", "err")]
        [InlineData("", "err")]
        public void RowError_Cost_TruthTable(string raw, string expect)
        {
            float parsed;
            string err = SkillForgeEditing.FinisherCostRowError(raw, out parsed);
            Assert.Equal(expect == null, err == null);
        }

        // ============================================================================================
        // 六、本地化（forge_finisher_note：中英成对 + 必含两句语义）
        // ============================================================================================

        [Fact]
        public void Note_IsPaired_BothLanguages_AndCarriesBothSemantics()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string zh = L.T("forge_finisher_note");
                Assert.NotEqual("forge_finisher_note", zh);  // 缺键 ⇒ L.T 回落键名本身
                Assert.Contains("即死", zh);                  // ①条件倍率不是即死
                Assert.Contains("硬直", zh);                  // ②与改造槽 staggered tag 功能重叠
                Assert.Contains("3.0", zh);                   // ②合并受同一个总帽

                L.UseEnglish = true;
                string en = L.T("forge_finisher_note");
                Assert.NotEqual("forge_finisher_note", en);
                Assert.Contains("instant kill", en);
                Assert.Contains("staggered", en);
                Assert.Contains("3.0", en);

                Assert.NotEqual(zh, en); // 中英不同文（防「英文串复制了中文」假成对）
                Assert.Equal(PlaceholderCount(zh), PlaceholderCount(en)); // 占位符数两侧一致
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        [Fact]
        public void SwitchKeys_UsedByEditor_AreTranslated()
        {
            // 开关行复用既有键（禁为处决窗口复制新键）
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.NotEqual("forge_switch_on", L.T("forge_switch_on"));
                Assert.NotEqual("forge_switch_off", L.T("forge_switch_off"));
                L.UseEnglish = true;
                Assert.NotEqual("forge_switch_on", L.T("forge_switch_on"));
                Assert.NotEqual("forge_switch_off", L.T("forge_switch_off"));
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        // ============================================================================================
        // 七、源码锁：面板不写第二份词表/标签/区间/算术（全转调 Core 单源）
        // ============================================================================================

        // ============================================================================================
        // 辅助（照 tests/AdminPanelWiringLockTests / EditorControlsTests 范式；单源实现在 SourceLockKit）
        // ============================================================================================

        private static int PlaceholderCount(string text)
        {
            int n = 0;
            foreach (Match m in Regex.Matches(text ?? "", @"\{\d+\}")) n++;
            return n;
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
