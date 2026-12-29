using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // D-40 fix 追加批：写「生效条件」（trigger）后**反向清扫**不再生效的被动条件键。
    //
    //   缺陷：工坊被动层切 trigger 只改枚举（+ 派生 mode），不动 passive_condition；hp_pct 行的显示门
    //   是 `trigger = hp_below`，切走后整行不渲染 ⇒ 残留键让 lint 报红 passive_condition_value_invalid、
    //   保存永久置灰且面板无清理入口（玩家只能「切回 hp_below → 清空阈值 → 再切回」自救）。
    //
    //   口径（尘拍板①，decision-log「功能段收口五拍」+ review-report §1）：
    //     · 清扫面 = PassiveDefParamRules.SweepableConditionKeys（显式三键 hp_pct/tag/include_self）；
    //     · 🔴 **禁碰** ZeroConsumedConditionKeys（stack/distance/radius/duration）——任何 trigger 下都零消费，
    //       但属「历史行兼容词表」，必须原样保留（第 5 锁）；
    //     · 判据单源 = IsConditionKeyConsumed（禁另写 switch）。
    //
    // 本类全部为纯函数 / 读源码断言，不消费进程级静态账本 ⇒ 无需 [Collection]（与 ResidualS2WiringLockTests 同口径）。
    // ============================================================================================
    public sealed class D40ConditionSweepLockTests
    {
        private const string PassiveLayer = ForgeFieldMetaTable.LayerPassive;
        private const string TriggerField = "trigger";

        // ---------------- 夹具 ----------------

        /// <summary>最小合法被动定义（照 PassiveTriggerModeLinkTests 夹具），condition 由各用例自行预填。</summary>
        private static SkillDefV3 PassiveDef(PassiveMode mode, PassiveTrigger trigger)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_d40test",
                WuhunId = "W01",
                Name = "D40测试",
                PassiveMode = mode,
                PassiveTrigger = trigger,
            };
            def.PassiveEffects["damage_pct"] = "5";
            return def;
        }

        /// <summary>预填三个可被消费的条件键（hp_pct=30 / tag=dd_slow / include_self=0）。</summary>
        private static SkillDefV3 DefWithAllConsumedKeys(PassiveMode mode, PassiveTrigger trigger)
        {
            SkillDefV3 def = PassiveDef(mode, trigger);
            def.PassiveCondition["hp_pct"] = "30";
            def.PassiveCondition["tag"] = "dd_slow";
            def.PassiveCondition["include_self"] = "0";
            return def;
        }

        private static int CountIssueCode(SkillDefLintReport report, string code)
        {
            int hits = 0;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) hits++;
            }
            return hits;
        }

        // ============================================================================================
        // 锁 ①（第 ④ 锁并入）：写 trigger=none ⇒ hp_pct 被清 + lint 红消失 + mode 派生到 permanent
        // ============================================================================================

        [Fact]
        public void WriteTrigger_None_SweepsHpPct_AndLintRedDisappears()
        {
            // 前置反证（D-40 缺陷本体）：未清扫的同态定义（trigger=none 却残留 hp_pct）**必然**报红
            SkillDefV3 leaky = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None);
            leaky.PassiveCondition["hp_pct"] = "30";
            Assert.Equal(1, CountIssueCode(SkillDefV3Lint.LintSingle(leaky), SkillDefV3Lint.RPassiveConditionValueInvalid));

            // 真实路径：从条件型（hp_below + hp_pct=30）切到常驻
            SkillDefV3 def = PassiveDef(PassiveMode.Conditional, PassiveTrigger.HpBelow);
            def.PassiveCondition["hp_pct"] = "30";

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "none", out swept));

            Assert.False(def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.Single(swept);
            Assert.Equal("hp_pct", swept[0]);
            // 第 ④ 锁：清扫后红码不再出现（trigger=none 拒任何非空 condition，清空 ⇒ 判据自然过）
            Assert.Equal(0, CountIssueCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveConditionValueInvalid));
            // mode 派生未被清扫打乱（P2 甲案联动仍在）
            Assert.Equal(PassiveMode.Permanent, def.PassiveMode);
            Assert.Equal(PassiveTrigger.None, def.PassiveTrigger);
        }

        // ============================================================================================
        // 锁 ②：写 trigger=on_hit ⇒ 清 hp_pct / include_self，**保留 tag**（tag 只服务 on_hit）
        // ============================================================================================

        [Fact]
        public void WriteTrigger_OnHit_SweepsHpPctAndIncludeSelf_KeepsTag()
        {
            SkillDefV3 def = DefWithAllConsumedKeys(PassiveMode.Event, PassiveTrigger.OnHit);

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "on_hit", out swept));

            Assert.False(def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.False(def.PassiveCondition.ContainsKey(AuraPulseRules.IncludeSelfKey));
            Assert.True(def.PassiveCondition.ContainsKey("tag"));
            Assert.Equal("dd_slow", def.PassiveCondition["tag"]);
            // 被清清单 = 词表序 [hp_pct, include_self]（tag 保留 ⇒ 不在清单里）
            Assert.Equal(2, swept.Count);
            Assert.Equal("hp_pct", swept[0]);
            Assert.Equal(AuraPulseRules.IncludeSelfKey, swept[1]);
            Assert.Equal(0, CountIssueCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveConditionValueInvalid));
        }

        // ============================================================================================
        // 锁 ②b（同构反例）：写 trigger=ally_aura ⇒ **保留 include_self**，清 hp_pct / tag
        // ============================================================================================

        [Fact]
        public void WriteTrigger_AllyAura_KeepsIncludeSelf()
        {
            SkillDefV3 def = DefWithAllConsumedKeys(PassiveMode.Aura, PassiveTrigger.AllyAura);
            def.PassiveCondition[AuraPulseRules.IncludeSelfKey] = "1";

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "ally_aura", out swept));

            Assert.True(def.PassiveCondition.ContainsKey(AuraPulseRules.IncludeSelfKey));
            Assert.Equal("1", def.PassiveCondition[AuraPulseRules.IncludeSelfKey]);
            Assert.False(def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.False(def.PassiveCondition.ContainsKey("tag"));
            Assert.Equal(2, swept.Count);
        }

        // ============================================================================================
        // 锁 ③：写 trigger=hp_below ⇒ **保留 hp_pct**（且值不变）；tag/include_self 被清
        // ============================================================================================

        [Fact]
        public void WriteTrigger_HpBelow_KeepsHpPct()
        {
            SkillDefV3 def = DefWithAllConsumedKeys(PassiveMode.Conditional, PassiveTrigger.Backstab);

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "hp_below", out swept));

            Assert.True(def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.Equal("30", def.PassiveCondition["hp_pct"]);
            Assert.False(def.PassiveCondition.ContainsKey("tag"));
            Assert.False(def.PassiveCondition.ContainsKey(AuraPulseRules.IncludeSelfKey));
            // 被清清单 = 词表序 [tag, include_self]（hp_below 只消费 hp_pct ⇒ 另两键被清）
            Assert.Equal(2, swept.Count);
            Assert.Equal("tag", swept[0]);
            Assert.Equal(AuraPulseRules.IncludeSelfKey, swept[1]);
            // hp_below 保留 hp_pct ⇒ 值域判据仍过（不产生「必须给出 hp_pct」的新红）
            Assert.Equal(0, CountIssueCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveConditionValueInvalid));
        }

        // ============================================================================================
        // 锁 ⑤（边界锁）：**零消费四键不许被顺带清**
        //
        // 🔴 防误读（S-5 强制注释，禁删）：
        //   本锁 **不断言 lint 绿**。`stack/distance/radius/duration` 在任何 trigger 下都零消费，但按尘拍板①
        //   它们是「历史行兼容词表」，切 trigger 时**必须原样保留** ⇒ 若 condition 只剩这四键、trigger 切到 none，
        //   lint 仍会红 `passive_condition_value_invalid`（trigger=none 拒任何非空 condition）——这是**拍板保留的
        //   已知残差**（spec §13-1；随包数据 0 实例，仅手改库/历史库可触），不是本批漏修。
        //   🔴 因此：**禁止把本锁「修」成断言零红**（那会掩盖残差、或诱导把四键并进清扫面）。
        //   本锁只断言：四键全在且值不变 + 仅 hp_pct 消失。
        // ============================================================================================

        [Fact]
        public void WriteTrigger_None_DoesNotTouchZeroConsumedKeys()
        {
            SkillDefV3 def = PassiveDef(PassiveMode.Conditional, PassiveTrigger.HpBelow);
            def.PassiveCondition["stack"] = "2";
            def.PassiveCondition["distance"] = "3";
            def.PassiveCondition["radius"] = "4";
            def.PassiveCondition["duration"] = "5";
            def.PassiveCondition["hp_pct"] = "30";

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "none", out swept));

            // 四键全在且值不变（拍板①硬边界）
            Assert.Equal("2", def.PassiveCondition["stack"]);
            Assert.Equal("3", def.PassiveCondition["distance"]);
            Assert.Equal("4", def.PassiveCondition["radius"]);
            Assert.Equal("5", def.PassiveCondition["duration"]);
            // 只有被消费且不再被消费的 hp_pct 消失
            Assert.False(def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.Single(swept);
            Assert.Equal("hp_pct", swept[0]);
            // 🔴 不断言 lint 绿（见上方防误读注释：四键 under none 仍红属拍板保留的残差）
        }

        // ============================================================================================
        // 结构锁 1：清扫面必须**恰等于** ConditionKeyList − ZeroConsumedConditionKeys − {chance, icd}
        //   （显式表的安全网：词表一扩容、或有人把零消费键并进清扫面，本条立刻红）
        // ============================================================================================

        [Fact]
        public void SweepableKeySet_IsExactlyConditionKeysMinusZeroConsumedAndTopLevel()
        {
            var expected = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < PassiveDefParamRules.ConditionKeyList.Count; i++)
                expected.Add(PassiveDefParamRules.ConditionKeyList[i]);
            for (int i = 0; i < PassiveDefParamRules.ZeroConsumedConditionKeys.Count; i++)
                expected.Remove(PassiveDefParamRules.ZeroConsumedConditionKeys[i]);
            // 已顶层化：ConditionKeyList 本就已去掉这两键，这里再删一次是幂等防御（防将来有人改 ConditionKeyList 口径）
            expected.Remove(SkillParamRules.ChanceKey);
            expected.Remove(SkillParamRules.IcdKey);

            var actual = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < PassiveDefParamRules.SweepableConditionKeys.Count; i++)
                actual.Add(PassiveDefParamRules.SweepableConditionKeys[i]);

            Assert.Equal(3, actual.Count);          // 当前恰三键：hp_pct / tag / include_self
            Assert.Equal(expected.Count, actual.Count);
            foreach (string key in expected) Assert.Contains(key, actual);
            foreach (string key in actual) Assert.Contains(key, expected);
            // 零消费四键一个都不许在清扫面里
            for (int i = 0; i < PassiveDefParamRules.ZeroConsumedConditionKeys.Count; i++)
                Assert.DoesNotContain(PassiveDefParamRules.ZeroConsumedConditionKeys[i], actual);
        }

        // ============================================================================================
        // 结构锁 2：幂等 + 非 trigger 写不清扫
        // ============================================================================================

        [Fact]
        public void Sweep_IsIdempotent_AndEmptyWhenNothingToSweep()
        {
            SkillDefV3 def = DefWithAllConsumedKeys(PassiveMode.Event, PassiveTrigger.OnHit);

            IList<string> first;
            IList<string> second;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "none", out first));
            Assert.Equal(3, first.Count);                                   // hp_pct / tag / include_self
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, "none", out second));
            Assert.Empty(second);                                           // 幂等：无键可清

            // 非 trigger 写（写条件键本身 / 写被动效果）⇒ 被清清单恒空（禁出现「静默清扫无提示」的第二活路径）
            IList<string> onConditionWrite;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, "hp_pct", "40", out onConditionWrite));
            Assert.Empty(onConditionWrite);
            Assert.Equal("40", def.PassiveCondition["hp_pct"]);

            IList<string> onEffectWrite;
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerCommon, "cd", "5", out onEffectWrite));
            Assert.Empty(onEffectWrite);
        }

        // ============================================================================================
        // 矩阵（结构锁 3）：11 个 trigger 逐一比对消费表（与 spec §4 矩阵同源）
        // ============================================================================================

        [Theory]
        [InlineData("none", false, false, false)]
        [InlineData("hp_below", true, false, false)]
        [InlineData("backstab", false, false, false)]
        [InlineData("out_of_combat", false, false, false)]
        [InlineData("on_hit", false, true, false)]
        [InlineData("on_hit_taken", false, false, false)]
        [InlineData("on_kill", false, false, false)]
        [InlineData("on_block", false, false, false)]
        [InlineData("on_dodge", false, false, false)]
        [InlineData("ally_aura", false, false, true)]
        [InlineData("true_body_active", false, false, false)]
        public void Sweep_AllElevenTriggers_MatrixMatchesConsumptionTable(
            string triggerWire, bool keepsHpPct, bool keepsTag, bool keepsIncludeSelf)
        {
            SkillDefV3 def = DefWithAllConsumedKeys(PassiveMode.Permanent, PassiveTrigger.None);

            IList<string> swept;
            Assert.True(ForgePanelLayerMap.TryWrite(def, PassiveLayer, TriggerField, triggerWire, out swept),
                "写 trigger 失败：" + triggerWire);

            Assert.Equal(keepsHpPct, def.PassiveCondition.ContainsKey("hp_pct"));
            Assert.Equal(keepsTag, def.PassiveCondition.ContainsKey("tag"));
            Assert.Equal(keepsIncludeSelf, def.PassiveCondition.ContainsKey(AuraPulseRules.IncludeSelfKey));
            // 被清清单 = 3 − 保留数（词表序，不含零消费键）
            int kept = (keepsHpPct ? 1 : 0) + (keepsTag ? 1 : 0) + (keepsIncludeSelf ? 1 : 0);
            Assert.Equal(3 - kept, swept.Count);
        }

        // ============================================================================================
        // 源锁 1：面板接线（写 trigger 取被清清单 + 提示合并必须晚于 RebuildLint）
        // ============================================================================================

        [Fact]
        public void MetaEnumDropdown_MergesSweepNoticeAfterLint()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("out sweptConditionKeys", panel);
            Assert.Contains("SkillForgeEditing.SweptConditionKeysNotice(sweptConditionKeys)", panel);

            int dropdown = panel.IndexOf("private static void OpenMetaEnumDropdown", StringComparison.Ordinal);
            Assert.True(dropdown > 0, "OpenMetaEnumDropdown 不存在");
            int notice = panel.IndexOf("SkillForgeEditing.SweptConditionKeysNotice(", dropdown, StringComparison.Ordinal);
            Assert.True(notice > dropdown, "OpenMetaEnumDropdown 里缺清扫提示接线");
            int relint = panel.IndexOf("RebuildLint();", dropdown, StringComparison.Ordinal);
            Assert.True(relint > dropdown && relint < notice, "提示合并必须在 RebuildLint 之后（lint 文本拍完快照再拼）");
            int merge = panel.IndexOf("SkillForgeEditing.MergeLintAndNotice(lintText, sweepNotice)", dropdown, StringComparison.Ordinal);
            Assert.True(merge > notice, "提示必须经 MergeLintAndNotice 写回 s_lintText");
        }

        // ============================================================================================
        // 源锁 2：通知文案单源（标签走 ParamKeyWithWire、计数在前、（可撤销）恒尾；不锁整句 —— 文案属 D-38 可变面）
        // ============================================================================================

        [Fact]
        public void SweptNotice_IsLabelPlusWirePlusUndo()
        {
            Assert.Empty(SkillForgeEditing.SweptConditionKeysNotice(null));
            Assert.Empty(SkillForgeEditing.SweptConditionKeysNotice(new string[0]));

            string one = SkillForgeEditing.SweptConditionKeysNotice(new[] { "hp_pct" });
            Assert.Contains("已清空 1 个不再生效的条件键", one);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("hp_pct"), one);
            Assert.EndsWith("（可撤销）", one, StringComparison.Ordinal);

            string three = SkillForgeEditing.SweptConditionKeysNotice(
                new[] { "hp_pct", "tag", AuraPulseRules.IncludeSelfKey });
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("hp_pct"), three);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire("tag"), three);
            Assert.Contains(SkillForgeFieldLabels.ParamKeyWithWire(AuraPulseRules.IncludeSelfKey), three);
            // ≤3 键不截断：「等共」不出现（截断口径只在扩面后才有意义）
            Assert.DoesNotContain("等共", three);
            Assert.DoesNotContain("个不再生效的条件键：hp_pct", three);   // 禁裸键直出（必须带中文标签）
        }

        // ---------------- 源码读取（与 ResidualS2WiringLockTests 同口径） ----------------

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
