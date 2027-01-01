using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // S16（2026-12-17 尘拍板 08:1x）：
    //   ① 洗错方向回退——S11 误加的【清空武魂】按钮/回调/枚举/探针分支全部删除（【洗练】按钮回居中）；
    //   ② 【洗练】改造为洗练 v2：清技能（含 slot7 真身槽）+ 清魂环 + 随机换武魂 + 契合减半 + 洗练次数+1
    //      + 等级钳到 10（>10 变 10、<10 不变）+ 先退真身再洗（不再真身期拒绝）+ 二次确认文案逐项更新；
    //   ③ 「已吸环不可洗练」门禁解除（cfg 键 `吸环后允许洗练` 保留绑定且注释标已弃用）。
    //
    // tests 工程不引用插件程序集（Unity 侧跑不了）⇒ 宿主/面板侧只能源码锁；纯规则层另在
    // AwakenRerollRulesTests / SoulResetRulesTests 里行为锁。
    public sealed class RerollV2LockTests
    {
        // ============================================================================================
        // 一、按钮回退：清空武魂零残留
        // ============================================================================================

        [Fact]
        public void Src_NoClearSoulButtonHandlersOrRulesRemain_ActiveCode()
        {
            string[] forbidden =
            {
                "BtnClearSoul", "btnClearSoul", "OnClearSoulClick", "ConfirmClearSoul",
                "ConfirmPurpose.ClearSoul", "ClearSoulRules", "SoulClearOperation",
                "ClearSoulHintZh", "ClearSoulHintEn", "\"clearsoul\"", "清空武魂"
            };

            string srcRoot = Path.Combine(RepoRoot(), "src");
            var hits = new List<string>();
            foreach (string path in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = path.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
                foreach (string token in forbidden)
                {
                    if (code.IndexOf(token, StringComparison.Ordinal) >= 0)
                        hits.Add(norm + " :: " + token);
                }
            }
            Assert.True(hits.Count == 0, "清空武魂残留命中（去注释后）：" + string.Join("；", hits.ToArray()));

            // 被删的两个 S11 源文件不得再存在
            Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "Core", "ClearSoulRules.cs")));
            Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "SoulClearOperation.cs")));
        }

        [Fact]
        public void Panel_ConfirmPurposeEnum_OnlyNoneRerollPoolCard_ProbeHasNoClearSoul()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string enumBlock = ExtractBracedBlock(src, "private enum ConfirmPurpose");
            Assert.Contains("None", enumBlock);
            Assert.Contains("Reroll", enumBlock);
            Assert.Contains("PoolCard", enumBlock);
            Assert.DoesNotContain("ClearSoul", enumBlock);

            string probe = SourceLockKit.ExtractMethodBody(src, "public string ProbeConfirmPurposeName");
            Assert.Contains("case ConfirmPurpose.Reroll: return \"reroll\";", probe);
            Assert.Contains("case ConfirmPurpose.PoolCard: return \"poolcard\";", probe);
            Assert.DoesNotContain("clearsoul", probe);
            Assert.DoesNotContain("ClearSoul", probe);
        }

        // ============================================================================================
        // 二、面板：洗练按钮回居中、就一颗按钮、确认正文换 v2、确认前不执行
        // ============================================================================================

        [Fact]
        public void Panel_RerollButtonCenteredAgain_AndOnlyButtonInAwakenedState()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "private void BuildStateAwakened(Transform parent)");

            // S11 把洗练左移到 x=-168 给清空武魂腾位置；按钮删后必须恢复居中 (0, -244)
            Assert.Contains("btnReroll = DdUiKit.NewGlassButton(stateAwakened.transform, \"BtnReroll\", new Vector2(0f, -244f),", body);
            Assert.DoesNotContain("-168f", body);
            // 已觉醒态只剩【洗练】一颗 GlassButton（清空武魂按钮已删）
            Assert.Equal(1, CountOf(body, "NewGlassButton(stateAwakened.transform"));
            Assert.DoesNotContain("BtnClearSoul", body);
        }

        [Fact]
        public void Panel_RerollClick_OnlyRequestsConfirm_WithV2Body_NeverRerollsDirectly()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string click = SourceLockKit.ExtractMethodBody(src, "private void OnRerollClick()");

            Assert.Contains("confirmFlow.RequestConfirm()", click);
            Assert.Contains("confirmPurpose = ConfirmPurpose.Reroll", click);
            Assert.Contains("ShowConfirmOverlay(L.T(\"reroll_confirm_title\"), AwakenRerollRules.ConfirmBodyV2, L.T(\"reroll_confirm_yes\"))", click);
            // 点按钮只挂起确认：不得直接扣料/洗练
            Assert.DoesNotContain("s.Reroll(", click);
            Assert.DoesNotContain(".Reroll(", click);
        }

        [Fact]
        public void Panel_OnConfirmYes_GateAndCommitBeforeReroll_CancelNeverRerolls()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string yes = SourceLockKit.ExtractMethodBody(src, "private void OnConfirmYes()");
            string no = SourceLockKit.ExtractMethodBody(src, "private void OnConfirmNo()");

            // 确认瞬间按最新读数重过门禁，confirmFlow.Confirm(gate) 之后才调 Reroll
            int gateAt = yes.IndexOf("AwakenRerollRules.CanReroll(true, s.IsReadOnly, s.RingsAbsorbed, allowAfterRing, wood, stone, out reason)", StringComparison.Ordinal);
            int confirmAt = yes.IndexOf("if (!confirmFlow.Confirm(gate))", StringComparison.Ordinal);
            int rerollAt = yes.IndexOf("s.Reroll(\"random\")", StringComparison.Ordinal);
            Assert.True(gateAt >= 0, "确认路径缺门禁重算");
            Assert.True(confirmAt > gateAt, "confirmFlow.Confirm(gate) 必须晚于门禁重算");
            Assert.True(rerollAt > confirmAt, "s.Reroll 必须在二次确认提交之后");

            // 取消路径：只 Cancel，绝不触发洗练
            Assert.Contains("confirmFlow.Cancel()", no);
            Assert.DoesNotContain(".Reroll", no);
            Assert.DoesNotContain("Reroll(", no);
        }

        // ============================================================================================
        // 三、宿主 Reroll：6 个 catch 全部记日志转 false（含背包读失败）、补偿齐全、失败不落盘
        // ============================================================================================

        [Fact]
        public void Host_Reroll_EveryCatchLogsAndReturnsFalse_NoSilentOrSuccessCatch()
        {
            string body = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string reroll = SourceLockKit.ExtractMethodBody(body, "public bool Reroll(string category)");
            var catches = ExtractCatchBlocks(reroll);

            // 洗练 v2：1（读背包）+ 4（退附体/收魂绑/结束真身/清槽重绑）+ 1（保存）= 6
            Assert.Equal(6, catches.Count);
            for (int i = 0; i < catches.Count; i++)
            {
                string c = catches[i];
                Assert.Contains("LogWarning(", c);
                Assert.Contains("return false;", c);
                Assert.DoesNotContain("return true", c);
                Assert.DoesNotContain("throw", c);
                Assert.True(CountOf(c, ";") >= 2, "catch 块过短，疑似空 catch：" + c);
            }
        }

        [Fact]
        public void Host_Reroll_CompensateRestoresAllFieldsIncludingLevelExp_AndRefundsMaterials()
        {
            string body = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string reroll = SourceLockKit.ExtractMethodBody(body, "public bool Reroll(string category)");

            string comp = SourceLockKit.ExtractBracedBlockAfter(reroll, "CompensateHandler = (failedStep) =>", "补偿步");
            string[] restore =
            {
                "SoulId = prevId;", "SoulCategory = prevCategory;", "ModelTier = prevTier;",
                "Mastery = prevMastery;", "RerollCount = prevRerolls;", "Level = prevLevel;", "Exp = prevExp;",
                "LearnedSkills = prevSkills;", "TuneTable = prevTune;", "Rings = prevRings;", "Cooldowns = prevCooldowns;"
            };
            for (int i = 0; i < restore.Length; i++) Assert.Contains(restore[i], comp);
            // 洗练失败退还已扣材料
            Assert.Contains("GivePrefab(inv, AwakenRerollRules.RerollWoodPrefab, AwakenRerollRules.RerollWoodCost)", comp);
            Assert.Contains("GivePrefab(inv, AwakenRerollRules.RerollStonePrefab, AwakenRerollRules.RerollStoneCost)", comp);

            // 快照必须在 BuildPlan 之前取自当前字段（无快照 = 还原成默认值）
            int planAt = reroll.IndexOf("var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll);", StringComparison.Ordinal);
            Assert.True(planAt > 0, "缺 BuildPlan 锚点");
            string beforePlan = reroll.Substring(0, planAt);
            string[] snapshot =
            {
                "string prevId = SoulId;", "string prevCategory = SoulCategory;", "int prevTier = ModelTier;",
                "float prevMastery = Mastery;", "int prevRerolls = RerollCount;", "int prevLevel = Level;",
                "float prevExp = Exp;", "string prevSkills = LearnedSkills;", "string prevTune = TuneTable;",
                "List<AbsorbedRingRecord> prevRings = Rings;", "Dictionary<int, float> prevCooldowns = Cooldowns;"
            };
            for (int i = 0; i < snapshot.Length; i++) Assert.Contains(snapshot[i], beforePlan);
        }

        [Fact]
        public void Host_Reroll_FailureBranchDoesNotRetrySaveOrReportSuccess()
        {
            string body = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string reroll = SourceLockKit.ExtractMethodBody(body, "public bool Reroll(string category)");
            int exec = reroll.IndexOf("var result = SoulResetRules.Execute(plan, actions, new SoulResetAuditLog());", StringComparison.Ordinal);
            Assert.True(exec >= 0, "缺少核心序列执行点");
            string after = reroll.Substring(exec);
            string failBlock = SourceLockKit.ExtractBracedBlockAfter(after, "if (!result.Success)", "失败分支");
            Assert.Contains("LogWarning(", failBlock);
            Assert.Contains("ShowMsg(", failBlock);
            Assert.Contains("return false;", failBlock);
            Assert.DoesNotContain("Save(", failBlock);
            Assert.DoesNotContain("return true", failBlock);
            // 落盘仍在末尾 save 步唯一一处（Save() 计数锁另见 SoulResetRoutingLockTests）
            Assert.Equal(1, CountOf(reroll, "Save()"));
        }

        // ============================================================================================
        // 四、门禁解除 + cfg 死键保留绑定 + 规则层无环数拦截残留
        // ============================================================================================

        [Fact]
        public void Rules_CanRerollReader_NoRingGateRemnant()
        {
            string src = StripComments(ReadSource("src", "Core", "AwakenRerollRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "public static bool CanReroll(");
            Assert.DoesNotContain("ringsAbsorbed > 0", body);
            Assert.DoesNotContain("!allowAfterRing", body);
            Assert.DoesNotContain("ReasonRingAbsorbedZh", src);
            // 保留：只读 / 未觉醒 / 材料不足 三道
            Assert.Contains("if (isReadOnly)", body);
            Assert.Contains("if (!isAwakened)", body);
            Assert.Contains("woodCount < RerollWoodCost || stoneCount < RerollStoneCost", body);
        }

        [Fact]
        public void CfgKey_DeprecatedButBindingRetained_BindCountsUnchanged()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            const string bindLine = "CfgAllowRerollAfterRing = BindRule(\"武魂洗练\", \"吸环后允许洗练\", false,";
            int idx = plugin.IndexOf(bindLine, StringComparison.Ordinal);
            Assert.True(idx >= 0, "cfg 键 `吸环后允许洗练` 的绑定被误删（尘拍板：保留绑定不删）");
            // 绑定行前必须有「已弃用」注释（洗练 v2 起恒允许已吸环玩家洗练）
            string before = plugin.Substring(Math.Max(0, idx - 500), Math.Min(500, idx));
            Assert.Contains("已弃用", before);

            // Bind 计数按预留口子同步到合并后终值：140 BindRule + 53 BindLocal = 193
            // （终值来自 admin 链：S17/S19 新键 + S18 八新键 + S20/A14 十一键 BindRule→BindLocal + Slice 4a 领域法阵粒子 1 键
            //   + F13 伤害数字分色 1 键，均尘拍板；S16 本单自身不增删任何 Bind 行——弃用键绑定行保留与「已弃用」注释断言原样不动）
            //   + 2026-12-18 小地图年份显示 1 键（BindLocal，纯本机视觉默认开）⇒ 140 + 54 = 194
            //   + 2026-12-19 前期升级经验折扣 2 键（BindRule，[成长] 前期等级阈值 / 前期经验倍率，房主规则锁）
            //   ⇒ 142 + 54 = 196（展开 208）；⚠ 按预留口子同步的预期增长，不是为过关放宽。
            //   + 2026-12-20 采集经验 4 键（BindRule，[成长] 砍树经验 / 采石经验 / 矿脉经验 / 采摘经验）⇒ 146 + 54 = 200（展开 212）；
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            //   + W13 裤腿体力模板 1 键（BindRule，[武魂成长] 比例·甲·裤腿，房主规则锁）⇒ 147 + 54 = 201（展开 213）；
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            Assert.Equal(147, CountOf(plugin, "BindRule("));
            Assert.Equal(54, CountOf(plugin, "BindLocal("));

            // ConfigLocalizationRules 未动：映射仍在（本单不碰该文件，避免与 S17 未合并分支冲突）
            string cfgLoc = ReadSource("src", "Core", "ConfigLocalizationRules.cs");
            Assert.Contains("new ConfigLocalizationMapping(\"Awaken\", \"AllowRerollAfterRing\", \"武魂洗练\", \"吸环后允许洗练\")", cfgLoc);
        }

        // ============================================================================================
        // 五、本地化键计数与现态一致（当前 522 键；base 514 键[含 P3 ② charsheet_absorb_level_gate]＋main 小地图年份行 biome_year_hud_line 1 键＋B6 world_stamp_* 4 键＋F-4 world_profile_* 3 键；文案走字面量常量，不改 Localization.cs）
        // ============================================================================================

        [Fact]
        public void Localization_KeyCount_MatchesRealData_AndNoClearSoulKeys()
        {
            string loc = ReadSource("src", "Core", "Localization.cs");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(loc, "\\{\\s*\"([^\"]+)\",\\s*new\\[\\]\\s*\\{"))
                keys.Add(m.Groups[1].Value);

            // 汇合终值（2026-12-18 D29，merger 实算；2026-12-19 F-4 / issue 28 增补）：base 514 ＋ main biome_year_hud_line 1
            // ＋ B6 world_stamp_* 4 ＋ F-4 world_profile_readonly/conflict/timeout 3
            // ⇒ 514 + 1 + 4 + 3 = 522。键集并集实算自证：worktree 键集 == base∪(main-base)∪(branch-base)，无重复无丢失。
            // 2026-12-25 被动累进批：撤 L11b 黄码 passive_effect_over_builtin_max，同时删除它两条本地化键
            //（forge_passive_effect_over_builtin_max / _hint）⇒ 522 → **520**（无其它键漂移）。
            // forge-audit §4.9：forge_perm_no_create 死键退役删除 ⇒ 520 → **519**（语义删除，非放宽；详见 ConfigHostReviewMigrationTests）。
            // forge-audit §4.6：审核页签 UI 文案 +31 键（admin_tab_audit / admin_audit_*）⇒ 519 → **550**。
            // forge-audit §4.7：玩家侧保存按钮/完成文案 + 「我的投稿」折叠区 +10 键（forge_save_submit_* / forge_my_submit_*）⇒ 550 → **560**。
            // 2026-12-30 第二批（魂骨被动/同源套装 UI 展示，尘拍板样图真源 .scratch/mp-bone-passive-ui/）：
            // 新增 13 键（bone_tip_passive / bone_tip_syn_progress / bone_tip_syn_active / bone_tip_syn_over /
            // bone_syn_pair / bone_syn_pair_sep / bone_syn_groups / bone_syn_over / bone_syn_over_badge /
            // bone_syn_group_line / bone_syn_hint / bone_card_src_badge / bone_card_passive）⇒ 560 → **573**。
            // 2026-12-30 全抗同层相加+属性页上限说明行（尘拍板）：新增 1 键
            //（char_res_cap_note 抗性上限说明行）⇒ 573 → **574**。
            // ⚠ 按新拍板同步的预期增长，不是为过关放宽（无任何既有键被删改）。
            Assert.Equal(574, keys.Count);
            foreach (string k in keys)
            {
                Assert.DoesNotContain("clear_soul", k);
                Assert.DoesNotContain("clearSoul", k);
            }
            Assert.DoesNotContain("清空武魂", loc);
            // 洗练 v2 正文走 Core 字面量常量（AwakenRerollRules.ConfirmBodyV2，zh/en 两份 const），不新增键
            string rules = ReadSource("src", "Core", "AwakenRerollRules.cs");
            Assert.Contains("public const string ConfirmBodyV2Zh =", rules);
            Assert.Contains("public const string ConfirmBodyV2En =", rules);
            Assert.Contains("public static string ConfirmBodyV2", rules);
            Assert.Contains("L.UseEnglish ? ConfirmBodyV2En : ConfirmBodyV2Zh", rules);
        }

        [Fact]
        public void Docs_TotalWiring_134_Synced()
        {
            // A06-e 给经验（2026-12-17 尘需求）：AdminPanel +1 注册点（xpBtn|OnGrantXp）⇒ TotalWiring 133→134，
            // 文档计数按预留口子同步。
            // F11（2026-12-17 12 项链第六）：SkillForgePanel +2 注册点 ⇒ TotalWiring 134→136，文档计数按预留口子同步。
            // B7（world-store 客机只读缓存）：SkillForgePanel +1 注册点（左栏保存到本地钮）⇒ TotalWiring 136→137。
            // world-profiles-ui（2026-12-20）：AdminPanel +9 注册点（第 3 页签「世界档案」）⇒ 文档计数
            // 由旧值 137 一并改成实值 148（与 UiProbeWiringLockTests.TotalWiringEntries() 两边统一）。
            string doc = ReadSource("docs", "项目交接.md");
            Assert.Contains("接线条目 TotalWiring 149／", doc);
            Assert.DoesNotContain("接线条目 TotalWiring 137／", doc);
            Assert.DoesNotContain("接线条目 TotalWiring 136／", doc);
        }

        // ---------- helpers ----------

        private static string ExtractBracedBlock(string code, string anchor)
        {
            int at = code.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到锚点：" + anchor);
            int open = SourceLockKit.IndexOfCodeBrace(code, at);
            Assert.True(open > at, "锚点后缺 '{'：" + anchor);
            int end = SourceLockKit.FindMatchingBrace(code, open);
            Assert.True(end > open, "花括号不配平：" + anchor);
            return code.Substring(at, end - at + 1);
        }

        private static List<string> ExtractCatchBlocks(string code)
        {
            var blocks = new List<string>();
            foreach (Match m in Regex.Matches(code, @"\bcatch\s*(\([^)]*\))?\s*\{"))
            {
                int open = m.Index + m.Length - 1;
                int end = SourceLockKit.FindMatchingBrace(code, open);
                Assert.True(end > open, "catch 块花括号不配平");
                blocks.Add(code.Substring(m.Index, end - m.Index + 1));
            }
            return blocks;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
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
