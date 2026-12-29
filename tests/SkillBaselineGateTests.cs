using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S5b：内置技能库的**打包期门**（规格 full-forge-wave0-spec.md §9.1 F 组 / §12 S5b）。
    //
    // 定位：A 组（SkillBaselineFileTests）验的是「文件级三态 + 编解码」，B/C/D/E 组验的是机制纯函数，
    // 本组验的是**随包资产本身**——「这份将要发给朋友的 json，内容有没有问题」。它离线跑、零 Unity 依赖，
    // 因此可以进 Gate d（xUnit）而不必等端内。
    //
    // 计数口径（规格 F 组列 4 例，本片只 +3）：
    //   F1 `Builtin_ParsesAndVersionOk`（结构 + version）**折进既有 A1**（`Builtin_EmptyPlaceholder_ParsesZeroDefs`）
    //   —— 空占位下 F1 ≡ A1 的强化版（规格原话），单独立例就是同一条断言数两遍。折法见 SkillBaselineFileTests.A1
    //   新增的「结构 / version / skills 数组」三段断言；因此**不新增用例名、不占计数**。
    //   本文件落 F2 / F3 / F4 三条。
    //
    // 【2026-12-07 门禁增强片】F2 补「随包口径下 unknown_param_key 升红」双口径负控；本文件新增两条：
    //   F5 `Builtin_AllCastableDefinitions_CompileOk` —— 整库逐条编译成功升为**正式门**（此前只是三处测试的隐式兜底）；
    //   F6 `Builtin_YellowCountRegistry_NoDrift` —— 库级黄码计数登记簿（漂移即红）。
    //   两者都来自 C 波数据批 §8.2 的两个真实缺口（报告 `cwave-data-build-report.md`）：
    //   缺口 1 = F 门不抓「键名拼错 / 值域越界 / 词表越界」（实际兜底者是整库编译，名字与职责不符）；
    //   缺口 2 = 「漏改一条定义」全量零红（唯一信号是黄码回归，而黄码没有基线）。
    //
    // 【2026-12-07 D 波数据批】F7 `Builtin_DwaveW16Facts_Locked` —— D 波 7 条 W16 定义的**数据形状锁**。
    //   来源同样是实测：本批 6 条变异里 4 条「降级式」错误零红（漏一条 / desc_auto 漏 false / toggle 漏加 /
    //   双载荷并存）——F2-F6 的问法都是「这条定义合不合法」，没有一条问「这 7 条今天长什么样」。
    //
    // 空占位期的**真空真**（如实登记，不是遗漏）：波 0 随包内置库 = `{"skills":[],"version":1}`（122 条入库归
    // 紧随其后的数据迁移单）⇒ F2/F3/F4 的逐条循环今日跑 0 轮，必然真。为了让这三条门「现在就能证伪」，
    // 每条都带一个**反证自检**（负控）：同一条判据喂一个必须失败的合成输入，断言它确实出红/出 false。
    // 没有负控的循环门在空库期等于不存在——这是本片刻意加的（规格未要求，属实现加固，不新增用例计数）。
    //
    // 122 条真实内容的断言**归迁移单**（全量逐条 lint 红零、id 唯一、音效/动作存在等）：本文件的三条循环
    // 已经是那批断言的执行面，迁移单只需填数据、跑门，不需要再改本文件。
    // ============================================================================================
    public sealed class SkillBaselineGateTests
    {
        // ============================================================================================
        // F2：单条 lint 零红（内置口径 = 不开「禁基线 id 形态」，规格 §9.2 L6；本片起再 +1：未知参数键升红）
        // ============================================================================================

        // 内置库的 lint 方言**只从 Core 的单一工厂取**（`SkillDefV3Lint.PackagingGateOptions()`）——
        // 此前本用例手写 `new SkillDefLintOptions { RequireCustomSkillIdShape = false }`，与 F6 登记簿会各写一份；
        // 一份手写口径漂移，门禁就变成假背书。方言的三处差别与各自理由写在那个工厂的注释里。
        [Fact]
        public void Builtin_SingleLint_NoRed()
        {
            SkillDefLintOptions builtinOptions = SkillDefV3Lint.PackagingGateOptions();

            // 负控（防空转）：同一条 lint 口径必须能对一条坏定义出红，否则下面的循环证明不了任何事。
            var broken = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "", WuhunId = "", Name = "" };
            Assert.True(SkillDefV3Lint.LintSingle(broken, builtinOptions).RedCount > 0,
                "负控失效：内置 lint 口径对「空 skill_id」都没出红，说明本用例的判据是死的");

            // 负控 2（2026-12-07 新增）：随包口径下「谁都不读的参数键」必须**红**，作者面口径仍为**黄**。
            // 为什么需要这条：内置库今天 0 条 `unknown_param_key`（实测 515 条 / 143 黄全在另 7 个码上），
            // 光靠下面那条主循环，「升红」这件事在数据上永远证伪不了（空集恒真）。这条负控把判据本身钉住：
            // 一旦 `UnknownParamKeyIsRed` 被无视（或有人把严重度硬写回黄），这里立刻红。
            SkillDefV3 unknownKeyDef = UnknownParamKeyProbeDef();
            SkillDefLintReport gateReport = SkillDefV3Lint.LintSingle(unknownKeyDef, builtinOptions);
            Assert.Contains(gateReport.Issues, i =>
                i.Code == SkillDefV3Lint.YUnknownParamKey && i.Severity == SkillDefLintSeverity.Red);
            SkillDefLintReport authorReport = SkillDefV3Lint.LintSingle(unknownKeyDef,
                SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            Assert.Contains(authorReport.Issues, i =>
                i.Code == SkillDefV3Lint.YUnknownParamKey && i.Severity == SkillDefLintSeverity.Yellow);

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            foreach (SkillDefV3 def in defs)
            {
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, builtinOptions);
                Assert.True(report.RedCount == 0, Describe(def) + " 在内置库单条 lint 下有 " + report.RedCount + " 条红："
                    + IssuesText(report));
            }
        }

        // ============================================================================================
        // F3：库级 lint 零红（跨定义：变体组类型/共享引用/必定技撞组等）
        // ============================================================================================

        [Fact]
        public void Builtin_LibraryLint_NoRed()
        {
            // 负控（防空转）：同武魂同变体组的两个成员类型不一致 ⇒ 库级必有红（规格批 2 的 variant_group 判据）。
            var mixedGroup = new List<SkillDefV3>
            {
                new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_gate_a1", WuhunId = "W01", Name = "甲", VariantGroup = "gate_probe" },
                new SkillDefV3 { Kind = SkillDefKind.Passive, SkillId = "dd_gate_p1", WuhunId = "W01", Name = "乙", VariantGroup = "gate_probe" }
            };
            List<SkillLibraryIssue> probe = SkillDefV3Lint.LintLibrary(mixedGroup);
            bool probeHasRed = false;
            for (int i = 0; i < probe.Count; i++)
            {
                if (probe[i].Severity == SkillDefLintSeverity.Red) probeHasRed = true;
            }
            Assert.True(probeHasRed, "负控失效：库级 lint 对「同组混合类型」都没出红，说明本用例的判据是死的");

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintLibrary(defs);
            for (int i = 0; i < issues.Count; i++)
            {
                SkillLibraryIssue issue = issues[i];
                Assert.True(issue.Severity != SkillDefLintSeverity.Red,
                    "内置库库级 lint 出红：" + (issue.SkillId ?? "") + " / " + issue.Code + " / " + issue.Message);
            }
        }

        // ============================================================================================
        // F4：打包期内容硬校验（id 形态 / 值域 / 音效 / 动作）
        // ============================================================================================

        // 为什么这些不进 lint：它们是**随包资产与仓库其它真源的一致性**（wuhun.csv 值域、data/Sounds 音效、
        // Animator 动作基线），lint 属纯核心层、拿不到这些外部真源；打包期门才是它们的正确执行面。
        [Fact]
        public void Builtin_IdShapeAndCrossCheck()
        {
            // ---- 三份外部真源的「活性」自检（负控/前置）：真源读空了，下面的逐条循环会假绿 ----
            List<string> wuhunIds = ReadShippedWuhunIds();
            Assert.True(wuhunIds.Count >= 40, "data/wuhun.csv 值域读取异常：只解析出 " + wuhunIds.Count + " 个武魂 id");
            Assert.Contains("W01", wuhunIds);
            Assert.Contains("W22", wuhunIds); // W22 灵肴鼎不在退役集合内（规格 §13.2 P1），必须仍可被内置库引用

            string soundsDir = Path.Combine(RepoRoot(), "data", "Sounds");
            Assert.True(Directory.Exists(soundsDir), "找不到音效目录：" + soundsDir);

            Assert.True(PresentationResourceCatalog.IsKnownCastTrigger("swing_longsword0"),
                "负控失效：动作基线认不出 swing_longsword0");
            Assert.False(PresentationResourceCatalog.IsKnownCastTrigger("dd_gate_bogus_trigger"),
                "负控失效：动作基线把不存在的动作名也认了，F4 的 anim_spec 判据会假绿");
            Assert.Equal("", SkillIdFormat.NormalizeStrict("dd_gate_custom_a1"));
            Assert.NotEqual("", SkillIdFormat.NormalizeStrict("W01_A01")); // 反向：基线形态必须被认出来

            var wuhunSet = new HashSet<string>(wuhunIds, StringComparer.Ordinal);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            foreach (SkillDefV3 def in defs)
            {
                // ① id 必填 + 唯一（JSON 层同 id 会让注册表后写覆盖，静默丢一条）
                Assert.False(string.IsNullOrWhiteSpace(def.SkillId), "内置定义存在空 skill_id");
                Assert.True(seenIds.Add(def.SkillId), "内置库 skill_id 重复：" + def.SkillId);

                // ② 禁基线形态（规格分叉 D5）：内置 id 若能被归一化成基线 id，读档降型会与基线撞名
                Assert.Equal("", SkillIdFormat.NormalizeStrict(def.SkillId));

                // ③ wuhun_id 值域 = data/wuhun.csv 的 56 个 id ∪ 共享哨兵
                string wuhunId = def.WuhunId ?? "";
                bool isShared = string.Equals(wuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal);
                if (!isShared)
                {
                    Assert.True(wuhunSet.Contains(wuhunId), Describe(def) + " 的 wuhun_id「" + wuhunId + "」不在 data/wuhun.csv 值域内");
                }
                else
                {
                    // 共享哨兵必须带引用列表，且每一项都必须是真实武魂（哨兵自引用/拼错在 lint 里是红，这里再兜一次打包面）
                    Assert.True(def.SharedFor != null && def.SharedFor.Count > 0, Describe(def) + " 用了共享哨兵但 shared_for 为空");
                    for (int i = 0; i < def.SharedFor.Count; i++)
                    {
                        string item = (def.SharedFor[i] ?? "").Trim();
                        Assert.True(wuhunSet.Contains(item), Describe(def) + " 的 shared_for 项「" + item + "」不是 data/wuhun.csv 里的武魂 id");
                    }
                }

                // ④ 音效：sound_key 必须能归一化，且对应 .wav 真的随包（打错字 = 静默无声，Gate c 只管四表不管内置库）
                string wav = SkillCsvV2Parser.NormalizeSoundKey(def.SoundKey);
                Assert.False(string.IsNullOrEmpty(wav), Describe(def) + " 的 sound_key「" + (def.SoundKey ?? "") + "」无法解析成 .wav 文件名");
                Assert.True(File.Exists(Path.Combine(soundsDir, wav)), Describe(def) + " 的音效不存在：data/Sounds/" + wav);

                // ⑤ 动作：anim_spec 里每个动作 token 都必须在 Animator 基线内（打错字 = 角色静默不播动作）
                IReadOnlyList<string> tokens = SkillActionParser.ExtractTriggerTokens(def.AnimSpec);
                for (int i = 0; i < tokens.Count; i++)
                {
                    Assert.True(PresentationResourceCatalog.IsKnownCastTrigger(tokens[i]),
                        Describe(def) + " 的 anim_spec 动作「" + tokens[i] + "」不在动作基线内（anim_spec=" + (def.AnimSpec ?? "") + "）");
                }
            }
        }

        // ============================================================================================
        // F5（2026-12-07 新增）：整库逐条**编译成功**
        // ============================================================================================

        // 为何必须是正式门：C 波数据批 §8.2 实测——M1（键名拼错 `block_stunn`）/ M2（值域越界 `block_stun=-1`）/
        // M3（词表越界 `on_lethal_cleanse=1`）/ M4（无关定义被改 `window=-5`）四种错误下，
        // **F2/F3/F4 全绿**（它们只管 lint 与内容硬校验，值域/词表/形态拒收都在计划编译期）。
        // 那时真正抓住它们的是三处测试里的「整库编译」隐式兜底——名字与职责不符、也没人把它当门看。
        //
        // 与既有用例的分工（不重复断言计数）：
        //   · 条数口径（515 / 506 可施放）归 `SkillBaselineFileTests.A1` 与 `HookDurationRulesTests`；
        //   · 本用例只负责「每一条都能编译成功」，并调用与后者**同一段**遍历代码（BuiltinLibraryGateKit）。
        [Fact]
        public void Builtin_AllCastableDefinitions_CompileOk()
        {
            // 负控（防空转）：delivery=projectile 不写 speed ⇒ 编译链必须拒（实测错误文本：
            // 「delivery=projectile 缺少必需参数 'speed'」）。没有这条，下面的循环在「库空了」的情形下会假绿。
            var broken = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_gate_probe_uncompilable",
                WuhunId = "W01",
                School = "强攻",
                Name = "门禁负控探针",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Projectile,
                DefVersion = 3
            };
            BuiltinLibraryGateKit.CompileAllResult probe = BuiltinLibraryGateKit.CompileAllCastable(new[] { broken });
            Assert.Equal(1, probe.Castable);
            Assert.Single(probe.Failures);
            Assert.False(probe.Ok, "负控失效：编译链把「projectile 缺 speed」也放过了，说明本用例的判据是死的");

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            BuiltinLibraryGateKit.CompileAllResult result = BuiltinLibraryGateKit.CompileAllCastable(defs);

            // 遍历活性自检：总数必须等于库内条数、编译域不得为空（否则「全过」是空集恒真）
            Assert.Equal(defs.Count, result.Total);
            Assert.True(result.Castable > 0, "编译域为空（全部定义都被当成被动？），本用例什么都没证明");
            Assert.Equal(result.Total, result.Castable + result.Passive);

            Assert.True(result.Ok,
                "内置库有 " + result.Failures.Count + " 条定义编译失败（红 = 运行时该定义被静默丢弃）："
                + result.FailureText());
        }

        // ============================================================================================
        // F6（2026-12-07 新增）：库级黄码计数登记簿（漂移即红）
        // ============================================================================================

        // 为何需要：C 波数据批 §8.2 缺口 2 —— 变异 M5「漏改一条定义」（撤掉 W06_A09a 的三键）实测**全量零红**，
        // 唯一信号是黄码总数从 145 变 146，而黄码没有任何基线 ⇒ 这个信号没人看。
        //
        // 口径（三层，缺一不可）：
        //   ① 总数 == 登记值；⇐ 防「新增一个黄码」
        //   ② 分码计数表**逐码**相等；⇐ 防「一个码少了 2、另一码多了 2，总数不变」（总数是标量，掩盖换码）
        //   ③ 库级（LintLibrary）黄码 == 登记值（今天 0）。⇐ 库级黄码是另一条管道，不能漏登
        //
        // 数据批怎样才算「有意新增黄码」：同步改这里的登记值 + 在施工报告里写一行理由。
        // 这就是“漂移即红”的用法——红不是让你照着改数字，而是让你解释「为什么多了一条」。
        [Fact]
        public void Builtin_YellowCountRegistry_NoDrift()
        {
            SkillDefLintOptions options = SkillDefV3Lint.PackagingGateOptions();
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            IReadOnlyDictionary<string, int> registered = RegisteredBuiltinYellowByCode();
            var actual = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int singleYellowTotal = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(defs[i], options);
                singleYellowTotal += report.YellowCount;
                for (int j = 0; j < report.Issues.Count; j++)
                {
                    SkillDefLintIssue issue = report.Issues[j];
                    if (issue.Severity != SkillDefLintSeverity.Yellow) continue;
                    int n;
                    actual.TryGetValue(issue.Code, out n);
                    actual[issue.Code] = n + 1;
                }
            }

            int registeredTotal = 0;
            foreach (KeyValuePair<string, int> kv in registered) registeredTotal += kv.Value;

            // ② 逐码对账（先报差异，比只报总数好查）：新增码 / 消失码 / 计数变了，三种都单独报
            var diff = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in actual)
            {
                int want;
                if (!registered.TryGetValue(kv.Key, out want))
                {
                    diff.Append("  + 新黄码 ").Append(kv.Key).Append(" = ").Append(kv.Value)
                        .Append("（登记簿里没有这个码）\n");
                }
                else if (want != kv.Value)
                {
                    diff.Append("  ~ ").Append(kv.Key).Append(" 登记 ").Append(want)
                        .Append("，实际 ").Append(kv.Value).Append('\n');
                }
            }
            foreach (KeyValuePair<string, int> kv in registered)
            {
                if (!actual.ContainsKey(kv.Key))
                {
                    diff.Append("  - ").Append(kv.Key).Append(" 登记 ").Append(kv.Value)
                        .Append("，实际已消失\n");
                }
            }
            Assert.True(diff.Length == 0,
                "内置库黄码分码计数与登记簿不符（数据批要么漏闭合、要么有意新增——后者请同步修改登记值并在报告里说明）：\n"
                + diff);

            // ① 总数（逐码相等时必然相等；单独立例是防「登记表被删空 = 总数 0」这类人为破坏）
            Assert.Equal(BuiltinYellowCount, singleYellowTotal);
            Assert.Equal(BuiltinYellowCount, registeredTotal);

            // ③ 库级黄码（跨定义判据的另一条管道）
            List<SkillLibraryIssue> libIssues = SkillDefV3Lint.LintLibrary(defs);
            int libYellow = 0;
            for (int i = 0; i < libIssues.Count; i++)
            {
                if (libIssues[i].Severity == SkillDefLintSeverity.Yellow) libYellow++;
            }
            Assert.Equal(BuiltinLibraryYellowCount, libYellow);
        }

        // ============================================================================================
        // F6 登记值（口径：`SkillDefV3Lint.PackagingGateOptions()` 下逐条 LintSingle 的黄码）
        // ============================================================================================

        // 【2026-12-07 实测，库 = 515 条（506 active + 9 passive）】
        // 为何是 143 而不是历史报告里的 145：`cwave-data-build-report.md` §8.2 的 145 量的是 C 数据批时的
        // 506 条快照，且未登记方言（带预算口径会多 78 条 `budget_over`）；基准值必须「同一方言 + 同一快照」同时登记，
        // 否则每提一次数就变成拍脑袋。本行数字的方言 = 无预算注入的打包期口径（见 PackagingGateOptions 注释第 3 条）。
        //
        // 【D 波数据批 2026-12-07：143 → 144，唯一位移 = 新增码 `redirect_ratio_extreme` ×1】
        // 来源：`W16_A08a` 工坊领域（D7）落 `damage_redirect{to_buildings, ratio=0.9, radius=8, count=2, self_take_pct=0}`。
        // 为何是**有意新增**而不是漏闭合：① 该码只判值不判形态（`ratio ≥ MaxRatio(0.9)` 且没留自留），
        // 而「自己一点不吃、全转给建筑」正是 D7 的设计意图（d-wave-spec §7.2 G1「我扣 0」）；② 0.9 是
        // `DamageRedirectRules.MaxRatio` 的合法上界（写 1.0 会被同值钳回 0.9 并多一条「写更大的数不会更免伤」的误导）；
        // ③ 想闭合只能把 ratio 降到 <0.9（= 自己开始掉血）或给 self_take_pct>0 —— 两者都推翻 D7 的设计，故留黄并登记。
        // 其余 6 条 D 波定义（A01a/A03a/A04a/A05a/A06a/A07a）**未引入任何新黄码**（实测：换族 + 新增 toggle + 改旗标名都不触发）。
        // 【被动 504 批 · B 片 2026-12-07：142 → **252**，唯二位移 = 两个新码各 55】
        // 来源：CSV `passive_skill_defs.csv` 的 504 行被动落库（V3 侧 495 条本批 + S4 的 9 条），实测全量跑 F6 得：
        //   `name_too_long` × 55 —— 55 条被动名超 4 字（5 字 23 / 6 字 29 / 7 字 3）；尘已拍「保留长名不改名」
        //     （改名会同时牵动 `name` 与 300+ 条 CSV 显示表；实测同武魂内同名组数 = 0，改名零收益）；
        //   `scope_tag_without_modifier_slot` × 55 —— 55 条 `mode=true_body_link` 带 `scope_tag` 但效果里没有修饰槽
        //     （`damage_pct/stagger_pct/knockback_pct`）。**不是白写**：lint L9 只判「effect 里有没有修饰槽」，
        //     而 true_body_link 的 scope_tag 由真身光环（`PassiveTrueBodyAuraSpec.ScopeTag`）消费 ⇒ 语义层有读者，
        //     lint 不知道。两条路：登记（零源码改动，本批选它）或给 L9 加 `mode == TrueBodyLink` 豁免（动判据 + 补测试，另批）。
        //
        // 【口径勘误（必读，防下次重算）：派单写「142 → 197」是漏了 name_too_long 那 55 条】
        // A 片 §7-③ 只拿 scope_tag 的 55 算 197，但同一份普查里也写了 `name_too_long=55`，且 `PackagingGateOptions()`
        // 并不豁免名长判据（`SkillDefV3Lint.cs` 的 L-name 判据无条件跑）⇒ 真实总数 = 142 + 55 + 55 = **252**。
        // 本值以「实跑 F6 的 diff 输出」为准（本片实测原文：新黄码 name_too_long = 55 / scope_tag_without_modifier_slot = 55），
        // 不是拍脑袋：若硬按 197 登记，本用例会当场红在总数上。
        // 【D7 改开关型 2026-12-07：248 → **249**，唯一位移 = `toggle_unlimited_drain` 22 → 23】
        // 来源：`W16_A08a` 工坊领域加 `toggle{drain_per_sec=2, max_duration=0}`。
        // 为何是**有意新增**而不是漏闭合：① 该码字面就是「有持续消耗但无最长维持 = 预算只计 1s，系统性低估」，
        // 而尘拍板的口径就是「不设时限，只靠手动关/魂尽/死亡/换魂清零」——定时限就变成另一种技（定时法阵）；
        // ② 想闭合只能写 max_duration>0（推翻拍板）或 drain=0（变成零成本永久领域，被 `toggle_free_permanent`
        // 之外的另一条设计禁令盯上）；③ 低估是**已知且被 lint 诚实披露**的，不靠伪精确数字遮住。
        //
        // 【channel 缺省块清理批 2026-12-07：249 → **146**，唯一位移 = `channel_matrix_not_consumed_by_shape` 103 → 0】
        // 来源：内置库 1082 条里有 103 条**非引导形态**带一个逐键等于「迁移残留缺省形态」的 `channel` 块
        // （duration 0 / min 0 / move_policy locked / move_slow_mult 0 / turn_policy none /
        //  release_on_interrupt false / drain{linear,0,0} / release_mode **on_complete**）——
        // 103 条的块文本**逐字节同一份**，是当年序列化缺省值的残留（`release_mode` 字段初值在 e97770e9 是 `on_complete`，
        // 3ac369f6「M8-10-1 引导矩阵内核」才改成 `on_release`，数据没跟着重写）。
        // 为何可删而不是「有意声明」：矩阵只在 `channel_hold` 投送里被消费（判据单源 = `CheckChannelMatrixShapeConsumption`；
        // 唯一运行时读者 `DdPrimitiveChannel` 只在 `ActionType` 分派的 `case SkillDelivery.ChannelHold` 里创建）⇒
        // 在这 103 条上是**死键**。数据批按「缺省块不落盘」整块删除（字节级原位删，其他字节零改动）。
        // 为何不是改写成 `on_release` 留块：那只是把噪声换个值，与本批目标相反。
        // 未纳入本批的 10 条：`W22_A01a`~`W22_A10a` 的块 `release_mode=on_release`（= **现行**初值）⇒ 已被
        // `SkillChannelMatrix.IsLegacy` 判为未声明，今天零黄码；它们仍在盘上，归后续「空块不落盘」批（见施工报告挂账）。
        // 【数据级缺口清零批 2026-12-08：146 → **149**，两项位移 +3（`ally_charges_unsupported` 1→3、`empower_unlimited_window` 7→8）】
        // 来源：铁壁 `W02_A07a` / `W20_A07a` 的第三条 `apply_buff{damage_taken_pct}` 补上 `attack_charges=3`
        //（M5 已建「下次 N 次受击减伤」次数通道，数据此前只写成「12 秒减伤」）。为何是有意新增而不是漏闭合：
        // 该黄码的语义就是「带 `attack_charges` 的技只在自己身上生效」（盟友身上不核销），而铁壁本来就是自身减伤技，
        // 作者应当知道这个限制；闭合它只能删掉 `attack_charges`（= 退回占位）或给盟友补核销点（新机制，另批），
        // 故留黄并登记。其余码一字未动（含 `life_shield_pct` / `max_life_shield` / `root` / `flat` / `damage_redirect`
        // 各项本批新增载荷均实测不产生新黄码）。
        // 第二项位移：`W05_A05a` 缴械改 empower 开关承载（`window_type=either` + `window_count=0` + `window_time=0`
        //= 开关开着就一直有效）⇒ `empower_unlimited_window` 7 → 8；与 `W02_A05a`/`W20_A05a` 断筋同形状、同口径
        // （那三条本来就是这条黄码的登记成员），故留黄并登记。
        // 【小机制片 A 2026-12-08：149 → **150**，唯一位移 +1 = `ally_charges_unsupported` 3 → 4】
        // 来源：`W08_A02a` 连弩由 empower 占位（`empower.attack_payload:damage`）改成
        // `instant + self` + `apply_buff:attack_interval_pct{100, attack_charges=5}`（真间隔豁免，5 发）。
        // 为何是有意新增而不是漏闭合：该黄码的语义就是「带 `attack_charges` 的 buff 只在自己身上生效
        //（联机给队友时次数会丢，退化为按时长）」，而连弩的「接下来 5 发」本质是自身状态 buff，
        // 作者应当知道这条限制；闭合它只能删掉 `attack_charges`（= 退回「无限免间隔」占位，把本片机制又弄死）
        // 或扩联机 RPC 带次数（换包边界，另批）。其余码一字未动。
        // 【元素转换片 2026-12-08：149 → **154**，唯一位移 = `ally_charges_unsupported` 3 → 8（+5）】
        // 来源见下方登记表该码的条目：5 条次数型元素转换技带上 `attack_charges=4`（M5 次数通道），
        // 其余码一字未动（实测 F6 diff 只有这一行）。本批**未新增任何码**，也没有靠调阈值消黄。
        // 【合并 2026-12-08：小机制 A(+1) + 元素转换(+5) 叠加 ⇒ 149 → **155**。】
        // 【缺口清账波 3 2026-12-08：155 → **156**，唯一位移 = `ally_charges_unsupported` 9 → 10（+1）】
        // 来源：`W05_A04a`（突进）从 `apply_buff:stamina_cost_pct{-90, 8s}` 改成
        // `apply_buff:attack_stamina_cost_pct{-90, attack_charges=3, 8s}` —— 新 stat 走次数通道（出伤维核销），
        // 带 `attack_charges` ⇒ 同一条黄码。为何是有意新增不是漏闭合：该黄码的语义就是「带次数 buff 只对自己生效」
        //（队友侧次数会丢、退化为按时长），而突进的「接下来 3 次攻击」本质也是自身状态；闭合它只能删掉
        // `attack_charges`（= 退回「8 秒内无限次」与技能名字的不符）或扩联机 RPC 带次数（换包边界，另批）。
        // 其余码一字未动（实测 F6 diff 只有这一行）。
        //
        // 【片 4a-2 搬库 2026-12-09：156 → **132**（−24），唯一位移来自「随包库换成 v4 五层模型 + 适配器还原」】
        // 实跑 F6 diff 原文（不是预判值，以本机实跑为准）：
        //   - `toggle_unlimited_drain` 23 → **0（整码消失）**：v4 无 toggle 层，zone 层接管（B15：toggle 不重建），
        //     黄码判据读不到 toggle ⇒ 不触发；drain 由 zone 的 drain_spirit_pct 承载。
        //   - `empower_unlimited_window` 8 → **0（整码消失）**：v3 的 8 条 either/0 已在迁移时写成 time/count=20
        //     （Q12），适配器回填后两侧都非双不限 ⇒ 不再触发。
        //   - `air_jump_without_toggle` +1 / `platform_without_toggle` +2 / `craft_workshop_without_toggle` +4
        //     = **+7（首次触发，非 lint 新增）**：3 条 *_without_toggle 码 main 早已存在
        //     （SkillDefV3Lint:918/931/960），本片首次触发（原 toggle 压住判据），非 lint 新增。
        //     同一条 B15 根因——v4 没有 toggle 层，七行（W13_A09a / W13_A01a / W13_A04a /
        //     W16_A01a / A05a / A06a / A07a）的「开关期活性」由 zone 层 + `toggle_origin` 标记承载，
        //     域活性账本（4c-3）才把它接回 `SkillToggleRuntime` ⇒ 这几条黄码是**诚实的过渡信号**（不是漏闭合）：
        //     闭合它们只能把 toggle 重新重建（正好推翻 B15、并让 toggle_unlimited_drain 复活）或删标记键（断 4c-3 判据）。
        //   净额：−23 −8 +7 = **−24** ⇒ 156 → 132（无其它码漂移：ally_charges 10 / stamina 3 / pure_displacement 1 /
        //   redirect 1 / name_too_long 55 / scope_tag 55 全一字未动）。
        // 【预估值提醒】规格 §2 写的是「156 → 124（只减不增）」；实跑证伪该预估：empower 是 8→0 而非 8→0 且三码首次触发（码 main 早已存在，非 lint 新增）。
        // 以后照旧：**禁照预估改数，以实跑 diff 定案**。
        // 【标准分批 b 2026-12-10：132 → **131**，唯一位移 = `ally_charges_unsupported` 10 → 9】
        // 来源：`W18_A02a`（格挡）按尘拍「去 attack_charges99、改领域 8 秒 8 次弹反」删掉了
        // `apply_buff:parry{attack_charges=99}` 的次数键 ⇒ 该行不再触发「带次数的 buff 只对自己生效」黄码。
        // 其余码一字未动（实测 F6 diff 只有这一行）。
        // 【积分-d 单 1a · D1 2026-12-10：131 → **132**，唯一位移 = `ally_charges_unsupported` 9 → 10】
        // 来源：`W04_A07a`（格挡必弹反）补 `apply_buff:parry{attack_charges="1"}` 保「下一次弹反」次数语义
        // ⇒ 「带次数的 buff 只对自己生效」黄码首次为它触发（写 charges 即触发，不分目标）。
        // 其余码一字未动（实跑 diff 只有这一行）；同批 HasConsumer(Parry)=true ⇒ charges_without_consumer 不触发。
        private const int BuiltinYellowCount = 132;
        // 【积分片 b · 2026-12-10：132 → 133】新黄码 `finisher_threshold_group_cap` = 1（唯一成员 W05_A02a）。
        // 理由：处决线治理帽按单体/群体差异化（单体 0.3 / 群体 0.1，I4/C3 尘拍板）；W05_A02a 是 self+zone
        // （delivery=persistent_zone ⇒ 群体）却写了 hp_threshold 0.3 ⇒ 超出群体帽 0.1。内置历史行**绝不拒载**，
        // 只给黄字诊断；实际调值归标准分统一批（W05_A02a 0.3→0.1 已显式登记）。
        // 【标准分批 a · 2026-12-10：133 → 132】conform 已落地（源库 W05_A02a hp_threshold 0.1 = 群体帽）
        // ⇒ `finisher_threshold_group_cap` 整码消失（登记项已整条移除），计数回落 132。
        // 【P2 片 3 · 2026-12-07：144 → 142】W05_A02b / W06_A07a 声明 execute 并把 cost 0 → 15 ⇒
        // `finisher_cost_zero` 两条黄字消失（明细与理由见下表注释）。

        // 库级（LintLibrary）黄码：今天是 0（三色分档里库级只留了红/黄少数几条，内置库全不触发）。
        private const int BuiltinLibraryYellowCount = 0;

        /// <summary>
        /// 分码登记表（码名取 <see cref="SkillDefV3Lint"/> 的常量而非字面量：改码名时这里**编译期**就报错，
        /// 而不是静默变成「旧码消失 + 新码新增」两条 diff）。
        /// </summary>
        private static IReadOnlyDictionary<string, int> RegisteredBuiltinYellowByCode()
        {
            return new Dictionary<string, int>(StringComparer.Ordinal)
            {
                // 【channel 缺省块清理批 2026-12-07：`channel_matrix_not_consumed_by_shape` 103 → **0（整码消失）**】
                // 位移来源见下方 `BuiltinYellowCount` 的 146 段：103 条瞬发/其它非引导形态的**迁移残留缺省 channel 块**
                // 已从内置库删除（非降阈值、非豁免判据）。码本身保留在 SkillDefV3Lint（他窗后续数据批还可能再用）。
                // 登记项**整条移除而不是写 0**：本用例的 diff 判据是「登记了但实际已消失」也算红
                // （见上方 ② 逐码对账循环），写 0 同样会红，故此处不保留该码，由 diff 的「+ 新黄码」侧兜住复发。
                // 【D7 改开关型 2026-12-07：22 → 23（W16_A08a 无限维持 + 持续扣魂 2/s）】
                // 【片 4a-2 搬库 2026-12-09：23 → **0（整码消失）**】v4 无 toggle 层（B15：zone 层接管），
                // 判据读不到 toggle/drain ⇒ 本码在内置库上零触发。登记项**整条移除而不是写 0**（同
                // `channel_matrix_not_consumed_by_shape` 的处置），码本身保留在 lint，用户库 v3 仍可能触发。
                // 【片 4a-2 搬库 2026-12-09：8 → **0（整码消失）**】Q12 把 8 条 either/0 写成 time/count=20，
                // 适配器回填后两侧都非双不限（EmpowerCountAdvisoryMax=20 严格 > ⇒ 20 不触发新码）。
                { SkillDefV3Lint.YStaminaCostFloorClamped, 3 },
                // 【片 4a-2 搬库 2026-12-09：+7 首次触发（码 main 早已存在，非 lint 新增；B15 过渡的诚实信号，不是漏闭合）】
                // v4 把这三族的能力活性从 toggle 层搬到 zone 层 + `toggle_origin` 标记键；域活性账本（4c-3）
                // 才把活性接回 `SkillToggleRuntime` ⇒ 今天这三条黄码在说「活性判据缺载体」，与实情一致。
                // 闭合它们只能重建 toggle（推翻 B15、并让 toggle_unlimited_drain 复活）或删标记键（断 4c-3 判据）。
                { SkillDefV3Lint.YAirJumpWithoutToggle, 1 },          // W13_A09a（一次性多段跳）
                { SkillDefV3Lint.YPlatformWithoutToggle, 2 },         // W13_A01a（踏空板）/ W13_A04a（水上板）
                { SkillDefV3Lint.YCraftWorkshopWithoutToggle, 4 },    // W16_A01a/A05a/A06a/A07a（工坊四条）
                // 【P2 片 3 · 2026-12-07：144 → 142，唯一位移 = `finisher_cost_zero` 2 → 0】
                // W05_A02b / W06_A07a 本片声明 finisher_window.execute=true 并按即死地板把 cost 0 → 15
                // ⇒ 「multiplier>1 且 cost=0」两条黄字自然消失（不是靠调低阈值消黄）。
                // 其余码一字未动；新码 finisher_execute_cost_low 是**红**（数据已达标 ⇒ 0 条）。
                // 【小机制片 A：3 → 4，新增成员 = W08_A02a 连弩（5 发间隔豁免，自身 buff）】
                // 【元素转换片 2026-12-08：3 → **8**，唯一位移 = 5 条次数型元素转换技（W01_A10b / W02_A09b /
                // W02_A10b / W03_A10b / W03_A11b）的 `apply_buff{damage_convert_pct}` 带上 `attack_charges=4`】
                // 为何是**有意新增**而不是漏闭合：次数型的语义就是「接下来 4 次普攻都转换」，`attack_charges` 是唯一
                // 表达通道（M5 已建）；而该黄码的字面判据是「带 attack_charges 的技只在自己身上生效」——本批五条都是
                // 自身增益，作者应当知道队友侧会退化成按时长。闭合它只能删掉 attack_charges（= 退回「纯限时」，
                // 与技能名「剑连/斧连/锤连」的承诺不符）或给盟友补核销 RPC（换包边界，另批）。
                // 【合并 2026-12-08：3 + 1(A 连弩) + 5(元素转换次数型) = **9**】
                // 【缺口清账波 3 2026-12-08：9 → **10**，唯一新增成员 = `W05_A04a` 突进
                //（`apply_buff:attack_stamina_cost_pct{-90, attack_charges=3, 8s}`：接下来 3 次攻击体力消耗降 90%）】
                // 【标准分批 b 2026-12-10：10 → 9】W18_A02a 去 `attack_charges=99` ⇒ 退出本码成员。
                // 【积分-d 单 1a · D1 2026-12-10：9 → **10**，唯一新增成员 = `W04_A07a` 格挡必弹反
                //（`apply_buff:parry{attack_charges="1", duration=8}`：保「下一次弹反」次数语义）】
                // 为何有意新增不是漏闭合：该黄码语义 = 「带次数的 buff 只对自己生效」（队友侧丢次数），
                // W04 的「下一次格挡必弹反」本质是自身状态；闭合它只能删 charges（= 退回 duration-based 无限弹反，
                // 语义漂移）或扩联机 RPC 带次数（换包边界，另批）。
                { SkillDefV3Lint.YAllyChargesUnsupported, 10 },
                { SkillDefV3Lint.YPureDisplacement, 1 },
                // D 波数据批（D7 工坊领域）：设计意图就是「自己一点不吃、全转给建筑」⇒ 与「近乎白免伤」提示同义，留黄登记。
                { SkillDefV3Lint.YRedirectRatioExtreme, 1 },
                // 【被动 504 批 · B 片 2026-12-07】两个新码各 55（明细与理由见 `BuiltinYellowCount` 上方的勘误段）。
                { SkillDefV3Lint.YNameTooLong, 55 },
                { SkillDefV3Lint.YScopeTagWithoutModifierSlot, 55 },
                // 【积分片 b · 2026-12-10：新增码 = 1】处决线超群体/单体治理帽，成员 = W05_A02a（self+zone hp_threshold 0.3）。
                // 【标准分批 a · 2026-12-10：1 → 整条移除】W05_A02a conform：源库 hp_threshold 0.3 → 0.1（= 群体帽）
                // ⇒ 本码在内置库上**零触发**。与既有先例同处置（如 `channel_matrix_not_consumed_by_shape` /
                // `toggle_unlimited_drain`）：不写 0、整条移除，复发时由 diff 的「+ 新黄码」侧兵住。
                // 码本身保留在 SkillDefV3Lint（用户库自定义群体处决线仍可能触发）。
            };
        }

        // ============================================================================================
        // F7（2026-12-07 D 波数据批新增）：D 波 7 条 W16 定义的**数据形状锁**
        // ============================================================================================

        // 为何需要（本批变异实测证据，不是预防性担忧）：D 波数据批跑了 6 条变异，其中 4 条「降级式」错误
        // **全量零红**——M1 漏一条定义（W16_A07a 整条不动）/ M4 `desc_auto` 漏写 false / M5 `toggle` 漏加
        // （A03a 退回瞬发）/ M6 双载荷并存（A08a 把 apply_buff 加回来）。
        // 机理：F2/F3/F4/F5/F6 全部只管「定义**是否合法**」，没有一条断言「这 7 条今天长什么样」；
        // 而数据批交的正是**内容**（换族 / 改旗标名 / 加开关 / 换载荷 / 手写文案），内容没有执行面
        // ⇒ 下一个人把某条改回占位也没人知道。
        //
        // 口径：只锁 d-wave-spec §8 表格里被拍板的决策字段（不是全字段快照，防样式改动就红）：
        //   ① `special_handler`（4 条 craft_workshop / 2 条保持 valheim_world_hook / A08a 空）
        //   ② 载荷旗标名（七条 dd_pending_w16_* 全退役）与 A08a 的 5 枚 damage_redirect 键（含键数=5，
        //      `per_target_cap` 已被 R3 撤销，写回来当场红）
        //   ③ `toggle`（A01a/A05a/A06a/A07a 原有；**A03a/A04a 本条新增**）= enabled + 每秒魂力 + 最长秒数 + 退 CD 比
        //   ④ `desc_auto=false`（手写文案的前提：auto 会把内部旗标名/英文 wire 写进 tooltip）
        // 负控：把 A08a 拼回旧形态（allies_radius + apply_buff + 惰性旗标）⇒ 判据必须报错，否则这条锁是死的。
        [Fact]
        public void Builtin_DwaveW16Facts_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：旧形态必须被判据指出问题，否则下面的「七条零错」什么都没证明。
            List<string> stale = DwaveD7ShapeErrors(StaleA08aProbe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("targeting"));
            Assert.Contains(stale, e => e.Contains("payloads"));

            int seen = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = DwaveW16ShapeErrors(def);
                if (errors == null) continue;   // null = 本条不属 D 波 7 条
                seen++;
                Assert.True(errors.Count == 0,
                    def.SkillId + " 的 D 波数据形状不符合 d-wave-spec §8：\n  - " + string.Join("\n  - ", errors));
            }
            Assert.Equal(7, seen);   // 七条必须在库内真的存在（少一条 = 本锁空转）
        }

        /// <summary>七条 skill_id（与 <see cref="DwaveW16ShapeErrors"/> 的分支一一对应）。</summary>
        private static readonly string[] s_dwaveW16Ids =
        {
            "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a", "W16_A08a"
        };

        /// <summary>
        /// 对七条 D 波定义返回「形状不符项」（空表 = 符合）；不属这七条时返回 <c>null</c>（调用方据此计数）。
        /// 判据只读定义字段，不起运行时、不读外部真源。
        /// </summary>
        private static List<string> DwaveW16ShapeErrors(SkillDefV3 def)
        {
            if (def == null || def.SkillId == null) return null;
            bool inScope = false;
            for (int i = 0; i < s_dwaveW16Ids.Length; i++)
            {
                if (s_dwaveW16Ids[i] == def.SkillId) { inScope = true; break; }
            }
            if (!inScope) return null;

            if (def.SkillId == "W16_A08a") return DwaveD7ShapeErrors(def);

            var errors = new List<string>();

            // ① 处理族：A01a/A05a/A06a/A07a = craft_workshop；A03a/A04a = 保持 valheim_world_hook（D2/D3 走世界钩子）
            bool worldHook = def.SkillId == "W16_A03a" || def.SkillId == "W16_A04a";
            SkillSpecialHandler wantHandler = worldHook ? SkillSpecialHandler.ValheimWorldHook
                                                        : SkillSpecialHandler.CraftWorkshop;
            if (def.SpecialHandler != wantHandler)
            {
                errors.Add("special_handler = " + SkillV2Enums.ToWire(def.SpecialHandler)
                    + "，应为「" + SkillV2Enums.ToWire(wantHandler) + "」");
            }

            // ② 载荷旗标（世界钩子族两条保留各自的既有旗标在第一块）
            string[] wantFlags;
            switch (def.SkillId)
            {
                case "W16_A01a": wantFlags = new[] { CraftAutomationRules.FlagNoStation }; break;
                case "W16_A03a": wantFlags = new[] { "w16_repair_all", CraftAutomationRules.FlagDurabilityX2 }; break;
                case "W16_A04a": wantFlags = new[] { "w16_build", CraftAutomationRules.FlagCraftCostScale }; break;
                case "W16_A05a": wantFlags = new[] { CraftAutomationRules.FlagInstantCraft }; break;
                case "W16_A06a": wantFlags = new[] { CraftAutomationRules.FlagUpgradeCap }; break;
                default: wantFlags = new[] { CraftAutomationRules.FlagSelfGearMax }; break;
            }
            int payloads = def.Payloads == null ? 0 : def.Payloads.Count;
            if (payloads != wantFlags.Length)
            {
                errors.Add("payloads 有 " + payloads + " 块，应为 " + wantFlags.Length + " 块");
            }
            for (int i = 0; i < wantFlags.Length; i++)
            {
                if (i >= payloads) break;
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag)
                {
                    errors.Add("payloads[" + i + "] 不是 set_cooldown_or_flag");
                    continue;
                }
                string flag;
                p.Params.TryGetValue("flag", out flag);
                if (!string.Equals(flag, wantFlags[i], StringComparison.Ordinal))
                {
                    errors.Add("payloads[" + i + "].params.flag = 「" + (flag ?? "<缺失>")
                        + "」，应为「" + wantFlags[i] + "」（dd_pending_w16_* 已退役）");
                }
            }

            // ③ 开关期承载（片 4a-2 搬库后 = v4 的 zone 层；toggle 不重建是 B15 已登记的过渡，域活性账本/关域清场归 4c-3）：
            //    逐条锁「每秒魂力折 pct + 最长秒数 + toggle_origin 标记键」，语义与 v3 的 toggle 块一一对应
            //    （数值口径 = 迁移器 SpiritPoolForPct 327.5 折算：2/s → 0.6% / 3/s → 0.9% / 4/s → 1.2% / 5/s → 1.5%）。
            string wantDrainPct;
            string wantDuration;
            switch (def.SkillId)
            {
                case "W16_A01a": wantDrainPct = "0.6"; wantDuration = "30"; break;
                case "W16_A03a": wantDrainPct = "0.6"; wantDuration = "30"; break;
                case "W16_A04a": wantDrainPct = "0.6"; wantDuration = "30"; break;
                case "W16_A05a": wantDrainPct = "0.9"; wantDuration = "20"; break;
                case "W16_A06a": wantDrainPct = "1.2"; wantDuration = "20"; break;
                default: wantDrainPct = "1.5"; wantDuration = "15"; break;
            }
            if (def.Delivery != SkillDelivery.PersistentZone)
            {
                errors.Add("delivery = " + SkillV2Enums.ToWire(def.Delivery)
                    + "，应为 persistent_zone（开关期才是能力活性期，承载在 zone 层）");
            }
            if (def.DeliveryParams == null)
            {
                errors.Add("delivery_params 为 null（zone 层键全丢）");
            }
            else
            {
                string origin;
                if (!def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin)
                    || !string.Equals(origin, "1", StringComparison.Ordinal))
                {
                    errors.Add("delivery_params." + SkillParamRules.ToggleOriginParamKey + " = 「" + (origin ?? "<缺失>")
                        + "」，应为「1」（域活性账本判别依据，4c-3）");
                }
                // [规格同步 · 2026-12-26 恢复持续扣魂] 尘拍板恢复组合拳 Step1 清掉的开关期 drain ⇒ 重新要求落 drain_spirit_pct 键 = wantDrainPct
                string rawDrain;
                if (!def.DeliveryParams.TryGetValue("drain_spirit_pct", out rawDrain)
                    || !string.Equals(rawDrain, wantDrainPct, StringComparison.Ordinal))
                {
                    errors.Add("delivery_params.drain_spirit_pct = 「" + (rawDrain ?? "<缺失>")
                        + "」，应为「" + wantDrainPct + "」（开关期每秒扣魂力上限 %，2026-12-26 恢复）");
                }
                string rawDuration;
                if (!def.DeliveryParams.TryGetValue("duration", out rawDuration)
                    || !string.Equals(rawDuration, wantDuration, StringComparison.Ordinal))
                {
                    errors.Add("delivery_params.duration = 「" + (rawDuration ?? "<缺失>")
                        + "」，应为「" + wantDuration + "」（最长秒数，规格 §8 表）");
                }
            }

            // ④ 手写描述前提
            if (def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会把内部旗标名写进 tooltip）");
            return errors;
        }

        /// <summary>
        /// D7（W16_A08a）形状：单块 `damage_redirect{to_buildings}` + `targeting=self` + 空 target_params
        /// + **开关块（2026-12-07 改开关型）**。
        /// 键数锁 5：`per_target_cap` 已被 C 波 R3 撤销（禁以任何形式复活），写回来当場红。
        ///
        /// <para><b>为何开关块也进本判据</b>（与 F7 同一条“数据承载决策”教训）：本技的伤害面全在运行时档案里，
        /// 瞬发版施完就当場丢失——没有 toggle 则“开领域”这件事根本不存在；反之 toggle 写了却 drain=0/
        /// max_duration&gt;0 也是另一条决策（尘拍：持续扣魂、不设时限）。这些字段改错了 F2–F6 **全量零红**
        /// （定义依然合法），所以必须在此逐字锁。</para>
        /// </summary>
        private static List<string> DwaveD7ShapeErrors(SkillDefV3 def)
        {
            var errors = new List<string>();
            if (def == null) { errors.Add("定义为 null"); return errors; }

            if (def.SpecialHandler != SkillSpecialHandler.None)
                errors.Add("special_handler 应为空（D7 不挂钩子，走标准载荷）");
            if (def.DescAuto) errors.Add("desc_auto 仍为 true");
            if (def.Targeting != SkillTargeting.Self)
                errors.Add("targeting = " + SkillV2Enums.ToWire(def.Targeting) + "，应为 self");
            if (def.TargetParams != null && def.TargetParams.Count != 0)
                errors.Add("target_params 应为空（self 形态不接受任何瞄准参数）");

            // 开关型：cd/魂不变（改开关不是改价），投送位在 v4 是 zone 层（toggle 不重建 = B15 过渡，归 4c-3）：
            // 标记键 + 每秒魂力折 pct + duration=0（不设时限，只靠手动关/魂尽/死亡/换魂）。
            // [规格同步 · 2026-12-26 击杀节奏重设] cd/cost 回填（utility 档 cd 10 / spirit 15）
            if (Math.Abs(def.Cd - 10f) > 0.0001f)
                errors.Add("cd = " + def.Cd + "，应为 10（击杀节奏重设 utility 档）");
            if (Math.Abs(def.CostSpirit - 15f) > 0.0001f)
                errors.Add("cost_spirit = " + def.CostSpirit + "，应为 15（击杀节奏重设 utility 档）");
            if (def.Delivery != SkillDelivery.PersistentZone)
                errors.Add("delivery = " + SkillV2Enums.ToWire(def.Delivery) + "，应为 persistent_zone（开关期承载在 zone 层）");
            if (def.DeliveryParams == null)
            {
                errors.Add("delivery_params 为 null（本技的伤害面全在运行时档案里，无 zone 层 = “开领域”不存在）");
            }
            else
            {
                string origin;
                if (!def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin)
                    || !string.Equals(origin, "1", StringComparison.Ordinal))
                {
                    errors.Add("delivery_params." + SkillParamRules.ToggleOriginParamKey + " = 「" + (origin ?? "<缺失>")
                        + "」，应为「1」（域活性账本判别依据，4c-3）");
                }
                // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=2 ⇒ 落 drain_spirit_pct=0.6
                string rawDrain;
                if (!def.DeliveryParams.TryGetValue("drain_spirit_pct", out rawDrain)
                    || !string.Equals(rawDrain, "0.6", StringComparison.Ordinal))
                {
                    errors.Add("delivery_params.drain_spirit_pct = 「" + (rawDrain ?? "<缺失>") + "」，应为「0.6」（2026-12-26 恢复开关期扣魂）");
                }
                string rawDuration;
                if (!def.DeliveryParams.TryGetValue("duration", out rawDuration)
                    || !string.Equals(rawDuration, "0", StringComparison.Ordinal))
                {
                    errors.Add("delivery_params.duration = 「" + (rawDuration ?? "<缺失>")
                        + "」，应为「0」（不设时限，只靠手动关/魂尽/死亡/换魂）");
                }
            }

            int payloads = def.Payloads == null ? 0 : def.Payloads.Count;
            if (payloads != 1)
            {
                errors.Add("payloads 有 " + payloads + " 块，应为 1 块（旧 apply_buff 减伤块必须删干净）");
                return errors;
            }
            SkillDefPayloadV3 p = def.Payloads[0];
            if (p == null || p.Kind != SkillPayloadKind.DamageRedirect)
            {
                errors.Add("payloads[0] 不是 damage_redirect");
                return errors;
            }
            if (p.Params == null)
            {
                errors.Add("payloads[0].params 为 null");
                return errors;
            }
            if (p.Params.Count != 5)
            {
                errors.Add("damage_redirect 的键数 = " + p.Params.Count + "，应为 5（per_target_cap 已撤销）");
            }
            ExpectParam(p, DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToBuildingsWire, errors);
            ExpectParam(p, DamageRedirectRules.RatioKey, "0.9", errors);
            ExpectParam(p, DamageRedirectRules.RadiusKey, "28", errors);   // [规格同步 · 2026-12-25 组合拳批] radius 8→28
            ExpectParam(p, DamageRedirectRules.CountKey, "2", errors);
            ExpectParam(p, DamageRedirectRules.SelfTakePctKey, "0", errors);
            return errors;
        }

        private static void ExpectParam(SkillDefPayloadV3 p, string key, string want, List<string> errors)
        {
            string raw;
            if (!p.Params.TryGetValue(key, out raw))
            {
                errors.Add("payloads[0].params 缺「" + key + "」");
                return;
            }
            if (!string.Equals(raw, want, StringComparison.Ordinal))
            {
                errors.Add("payloads[0].params." + key + " = 「" + raw + "」，应为「" + want + "」");
            }
        }

        /// <summary>负控探针：A08a 的**旧形态**（allies_radius + apply_buff + 惰性旗标），必须被判据指出问题。</summary>
        private static SkillDefV3 StaleA08aProbe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W16_A08a",
                WuhunId = "W16",
                Name = "工坊领域",
                DescAuto = true,
                Targeting = SkillTargeting.AlliesRadius,
                SpecialHandler = SkillSpecialHandler.None
            };
            def.TargetParams["radius"] = "10";
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_taken_pct";
            buff.Params["value"] = "15";
            buff.Params["duration"] = "15";
            var flag = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            flag.Params["flag"] = "dd_pending_w16_damage_to_buildings";
            def.Payloads.Add(buff);
            def.Payloads.Add(flag);
            return def;
        }

        // ============================================================================================
        // F8（P2 波 · 片 1a 新增）：`W16_A02a`（眩晕锤）的**数据形状锁** —— P2-5 首条落地数据。
        // ============================================================================================

        // 为何需要（与本文件 F7 同一教训，不是预防性担忧）：P2-5 的数据面是「把三个块的语义拼成一条新机制」：
        // 块 3 必须是**带 condition 的 stun**、块 1/2 必须**无 condition**（否则减速自己满足自己/眩晕无条件），
        // 退役旗标必须清干净，`desc_auto` 必须翻 false（否则自动描述把手写的机制说明覆盖掉）。
        // 四种「降级式」错法在 F2-F6 下**全量零红**（定义仍然合法），只有本条能抓。
        // 负控：把 A02a 拼回旧形态（三块：damage + slow + 惰性旗标）⇒ 判据必须报错，否则本锁是死的。
        [Fact]
        public void Builtin_P25W16A02aShape_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：旧形态（块 3 = 惰性旗标、无条件、desc_auto=true）必须被判据指出问题
            List<string> stale = P25A02aShapeErrors(StaleA02aProbe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("condition"));
            Assert.Contains(stale, e => e.Contains("desc_auto"));

            int seen = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = P25A02aShapeErrors(def);
                if (errors == null) continue;   // null = 本条不是 W16_A02a
                seen++;
                Assert.True(errors.Count == 0,
                    "W16_A02a 的 P2-5 数据形状不符合 p2-wave-spec §4.3-6：\n  - " + string.Join("\n  - ", errors));
            }
            Assert.Equal(1, seen);   // 定义必须在库内真的存在（少一条 = 本锁空转）
        }

        /// <summary>
        /// `W16_A02a` 的 P2-5 形状判据（空表 = 符合；不属本条时返回 <c>null</c> 供调用方计数）。
        /// 只读定义字段，不起运行时。
        /// </summary>
        private static List<string> P25A02aShapeErrors(SkillDefV3 def)
        {
            if (def == null || !string.Equals(def.SkillId, "W16_A02a", StringComparison.Ordinal)) return null;
            var errors = new List<string>();

            // ① 三块，顺序钉死：钝击（无条件）→ 减速（无条件）→ 眩晕（带 target_debuff 条件）
            int payloads = def.Payloads == null ? 0 : def.Payloads.Count;
            if (payloads != 3)
            {
                errors.Add("payloads 有 " + payloads + " 块，应为 3 块（钝击 / 减速 / 条件眩晕）");
                return errors;
            }

            SkillDefPayloadV3 hit = def.Payloads[0];
            if (hit == null || hit.Kind != SkillPayloadKind.Damage)
            {
                errors.Add("payloads[0] 不是 damage（块 1 = 无条件钝击）");
            }
            else
            {
                ExpectPayloadParam(hit, "stagger", "2", "payloads[0]", errors);
                ExpectPayloadParam(hit, "type", "blunt", "payloads[0]", errors);
                if (hit.Condition != null) errors.Add("payloads[0] 不应带 condition（钝击是无条件主体）");
            }

            SkillDefPayloadV3 slow = def.Payloads[1];
            if (slow == null || slow.Kind != SkillPayloadKind.ApplyDebuff)
            {
                errors.Add("payloads[1] 不是 apply_debuff（块 2 = 无条件减速，同时是块 3 的判定源）");
            }
            else
            {
                ExpectPayloadParam(slow, "stat", "slow", "payloads[1]", errors);
                ExpectPayloadParam(slow, "value", "45", "payloads[1]", errors);
                ExpectPayloadParam(slow, "duration", "3", "payloads[1]", errors);
                // 关键：块 2 自己绝不能带条件（带了就变成「减速也要目标已减速」= 永远连不上）
                if (slow.Condition != null) errors.Add("payloads[1] 不应带 condition（减速是无条件前置）");
            }

            SkillDefPayloadV3 stun = def.Payloads[2];
            if (stun == null || stun.Kind != SkillPayloadKind.ApplyDebuff)
            {
                errors.Add("payloads[2] 不是 apply_debuff（块 3 = 已减速 → 眩晕，需带 condition）");
            }
            else
            {
                ExpectPayloadParam(stun, "stat", "stun", "payloads[2]", errors);
                ExpectPayloadParam(stun, "duration", "2", "payloads[2]", errors);
                if (stun.Condition == null)
                {
                    errors.Add("payloads[2] 缺 condition（P2-5 的全部意义在这个条件上）");
                }
                else
                {
                    if (stun.Condition.Kind != SkillDefConditionKind.TargetDebuff)
                        errors.Add("payloads[2].condition.kind =「" + SkillDefV3Wire.ConditionKindToWire(stun.Condition.Kind) + "」，应为 target_debuff");
                    if (stun.Condition.Negate)
                        errors.Add("payloads[2].condition.negate = true（应为 false：眩晕给已减速的目标）");
                    string name;
                    if (!stun.Condition.Params.TryGetValue("name", out name) || !string.Equals(name, "slow", StringComparison.Ordinal))
                        errors.Add("payloads[2].condition.params.name =「" + (name ?? "<缺失>") + "」，应为 slow");
                }
            }

            // ② 退役旗标必须清干净（D 波改名后此名已死；写回来 = 一条不生效的死旗标躺在库里）
            for (int i = 0; i < payloads; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                string flag;
                if (p.Params.TryGetValue("flag", out flag) && flag != null && flag.StartsWith("dd_pending_w16", StringComparison.Ordinal))
                    errors.Add("payloads[" + i + "].params.flag =「" + flag + "」（dd_pending_w16_* 已退役，不生效）");
            }

            // ③ 手写描述前提：desc_auto=true 会让 SkillForgeDescription 直接返回自动串，手写文案静默失效
            if (def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会覆盖手写的机制说明）");
            if (string.IsNullOrEmpty(def.DisplayDesc)) errors.Add("display_desc 为空");
            else if (def.DisplayDesc.Contains("待定") || def.DisplayDesc.Contains("待机制"))
                errors.Add("display_desc 仍含占位词（「待定」/「待机制」）");

            return errors;
        }

        private static void ExpectPayloadParam(SkillDefPayloadV3 p, string key, string want, string field, List<string> errors)
        {
            string raw;
            if (!p.Params.TryGetValue(key, out raw))
            {
                errors.Add(field + ".params 缺「" + key + "」");
                return;
            }
            if (!string.Equals(raw, want, StringComparison.Ordinal))
            {
                errors.Add(field + ".params." + key + " = 「" + raw + "」，应为「" + want + "」");
            }
        }

        /// <summary>负控探针：A02a 的**旧形态**（钝击 + 减速 + 惰性旗标，无 condition，desc_auto=true）。</summary>
        private static SkillDefV3 StaleA02aProbe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W16_A02a",
                WuhunId = "W16",
                Name = "眩晕锤",
                DescAuto = true,
                DisplayDesc = "【数值待定】眩晕锤：已减速转眩晕待机制。"
            };
            var hit = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            hit.Params["scale"] = "1";
            hit.Params["stagger"] = "2";
            hit.Params["type"] = "blunt";
            var slow = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            slow.Params["stat"] = "slow";
            slow.Params["value"] = "45";
            slow.Params["duration"] = "3";
            var flag = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            flag.Params["flag"] = "dd_pending_w16_slow_to_stun";
            def.Payloads.Add(hit);
            def.Payloads.Add(slow);
            def.Payloads.Add(flag);
            return def;
        }

        // ============================================================================================
        // F9（P2 波 · 片 1b 新增）：P2-9 / P2-8 的**数据形状锁**（9 条：8 随机元素 + 1 鹰眼）
        // ============================================================================================

        // 为何需要（F7/F8 同一条教训）：本片数据面只有三件事，且全部是「降级式」错法——
        //   ① `random_variant` 漏加（学到某条变体永远不随机）；② `desc_auto` 漏翻 false（手写文案静默无效）；
        //   ③ 顺手把别的载荷/数值改了（那会改玩法，不是加开关）。三种错在 F1-F8 下**全量零红**（定义仍然合法）。
        // 负控：拼一条「旧形态」（random_variant=false / desc_auto=true / 带缺占位词）⇒ 判据必须报错。
        [Fact]
        public void Builtin_P29P28DataShape_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：旧形态必须被判据指出问题
            List<string> stale = P29P28ShapeErrors(StaleP29Probe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("random_variant"));
            Assert.Contains(stale, e => e.Contains("desc_auto"));
            Assert.Contains(stale, e => e.Contains("缺口占位"));

            int random = 0;
            int eye = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = P29P28ShapeErrors(def);
                if (errors == null) continue;   // null = 不属于这 9 条
                if (string.Equals(def.SkillId, "W07_A05a", StringComparison.Ordinal)) eye++;
                else random++;
                Assert.True(errors.Count == 0,
                    Describe(def) + " 的 P2-9/P2-8 数据形状不符合 p2-wave-spec §7.3-4/§6.3-4：\n  - " + string.Join("\n  - ", errors));
            }
            Assert.Equal(8, random);   // 8 条必须全在库里（少一条 = 本锁半空转）
            Assert.Equal(1, eye);

            // 全库口径：本波只允许这 8 条带 random_variant（多标一条 = 未经拍板的玩法变更）
            int flagged = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.RandomVariant) flagged++;
            }
            Assert.Equal(8, flagged);
        }

        /// <summary>
        /// P2-9 / P2-8 的数据形状判据（空表 = 符合；不属这 9 条时返回 <c>null</c> 供调用方计数）。
        /// 只读定义字段，不起运行时。
        /// </summary>
        private static List<string> P29P28ShapeErrors(SkillDefV3 def)
        {
            if (def == null) return null;
            string id = def.SkillId ?? "";

            if (string.Equals(id, "W07_A05a", StringComparison.Ordinal))
            {
                var eyeErrors = new List<string>();
                // P2-8 零载荷改动：payloads 必须仍为空（高亮靠赋能窗口驱动，不靠旗标）
                if (def.Payloads != null && def.Payloads.Count > 0)
                    eyeErrors.Add("payloads 非空（P2-8 零载荷改动；往 empower 技塞载荷是永不执行的死路）");
                if (def.Empower == null || def.Empower.AttackPayload == null)
                    eyeErrors.Add("empower.attack_payload 缺失（P0-4 的破甲效果块）");
                else if (def.Empower.AttackPayload.Kind != SkillPayloadKind.ApplyDebuff)
                    eyeErrors.Add("empower.attack_payload 不是 apply_debuff");
                if (def.DescAuto) eyeErrors.Add("desc_auto 仍为 true（自动描述会覆盖手写的机制说明）");
                string desc = def.DisplayDesc ?? "";
                if (desc.Contains("缺口占位")) eyeErrors.Add("display_desc 仍含「缺口占位」");
                if (desc.Contains("无原语")) eyeErrors.Add("display_desc 仍含「无原语」话术");
                return eyeErrors;
            }

            string expectElement = P29ExpectedElement(id);
            if (expectElement == null) return null;

            var errors = new List<string>();
            if (!def.RandomVariant) errors.Add("random_variant 未置 true（每次施放随机的开关就靠它）");
            if (string.IsNullOrEmpty(def.VariantGroup)) errors.Add("variant_group 为空（随机只能在同组兄弟间取元素）");
            else
            {
                string expectGroup = id.Length >= 7 ? id.Substring(0, 7) : id;   // W10_A01 / W10_A05
                if (!string.Equals(def.VariantGroup, expectGroup, StringComparison.Ordinal))
                    errors.Add("variant_group =「" + def.VariantGroup + "」，应为「" + expectGroup + "」");
            }
            if (def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会覆盖手写文案）");
            string randomDesc = def.DisplayDesc ?? "";
            if (randomDesc.Contains("缺口占位")) errors.Add("display_desc 仍含「缺口占位」");
            if (randomDesc.Contains("无原语")) errors.Add("display_desc 仍含「无原语」话术");

            // 只加开关，不动载荷：仍恰 1 块 damage，且元素类型与「P2-9 前」一致（改了就成人造新玩法）
            int payloads = def.Payloads == null ? 0 : def.Payloads.Count;
            if (payloads != 1)
            {
                errors.Add("payloads 有 " + payloads + " 块，应为 1 块（P2-9 只加开关，不动载荷）");
                return errors;
            }
            SkillDefPayloadV3 p = def.Payloads[0];
            if (p == null || p.Kind != SkillPayloadKind.Damage) errors.Add("payloads[0] 不是 damage");
            else
            {
                string type;
                if (!p.Params.TryGetValue("type", out type) || !string.Equals(type, expectElement, StringComparison.Ordinal))
                    errors.Add("payloads[0].params.type =「" + (type ?? "<缺失>") + "」，应为「" + expectElement + "」（P2-9 不改定义自带元素）");
            }
            return errors;
        }

        /// <summary>8 条随机元素技各自的「定义自带元素」（P2-9 前的原值；a-d = 火/冰/雷/毒）。
        /// 负控：把 a 的元素写成 frost ⇒ 判据报错（证明这条锁不是空转）。</summary>
        private static string P29ExpectedElement(string id)
        {
            switch (id)
            {
                case "W10_A01a":
                case "W10_A05a": return "fire";
                case "W10_A01b":
                case "W10_A05b": return "frost";
                case "W10_A01c":
                case "W10_A05c": return "lightning";
                case "W10_A01d":
                case "W10_A05d": return "poison";
                default: return null;
            }
        }

        /// <summary>负控探针：W10_A01a 的**旧形态**（未标 random_variant、desc_auto=true、文案带缺占位词）。</summary>
        private static SkillDefV3 StaleP29Probe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W10_A01a",
                WuhunId = "W10",
                Name = "元素弹",   // 随 2026-12-08「随机元素技去元素前缀」改名同步；本 fixture 的非法性不来自 Name（判据不读它）
                VariantGroup = "W10_A01",
                RandomVariant = false,
                DescAuto = true,
                DisplayDesc = "射出一颗火属性元素弹。\u3010缺口占位\u3011「随机元素」无原语。",
            };
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1.0";
            dmg.Params["type"] = "fire";
            def.Payloads.Add(dmg);
            return def;
        }

        // ============================================================================================
        // F10（P2 波 · 片 2 新增）：P2-1 / P2-7 的**数据形状锁**（6 条：2 隐形/烟幕 + 4 天降预设）
        // ============================================================================================

        // 为何需要（F7-F9 同一条教训）：本片数据面是「旗标转正 + 补 cooldown + 挂 vfx_preset + 翻 desc_auto」，
        // 全部是「降级式」错法——旗标名回退 w06_*、cooldown 漏补、preset 回退 zone、desc_auto 漏翻 false，
        // 定义仍然合法，F1-F9 全量零红；只有本条能抓。
        // 负控：拼一条旧形态（w06_stealth + 无 cooldown + desc_auto=true + 占位词）⇒ 判据必须报错。
        [Fact]
        public void Builtin_P2S2ConcealAndSkyfallShape_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：旧形态必须被判据指出问题
            List<string> stale = P2S2ShapeErrors(StaleP2S2Probe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("flag"));
            Assert.Contains(stale, e => e.Contains("cooldown"));
            Assert.Contains(stale, e => e.Contains("desc_auto"));

            int seen = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = P2S2ShapeErrors(def);
                if (errors == null) continue;   // null = 不属于这 6 条
                seen++;
                Assert.True(errors.Count == 0,
                    Describe(def) + " 的 P2-1/P2-7 数据形状不符合 p2-wave-spec §1.3-⑥/§5.3-4：\n  - "
                    + string.Join("\n  - ", errors));
            }
            Assert.Equal(6, seen);   // 6 条必须全在库里（少一条 = 本锁半空转）

            // 全库口径：w06_* 旗标名全库 0 处（改名是转正的唯一标记）
            foreach (SkillDefV3 def in defs)
            {
                if (def.Payloads == null) continue;
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                    string flag;
                    if (p.Params.TryGetValue("flag", out flag) && flag != null && flag.Contains("w06_"))
                    {
                        Assert.Fail(def.SkillId + " 仍用旧旗标名「" + flag + "」（P2-1 已改名 dd_stealth / dd_smoke_conceal）");
                    }
                }
            }
        }

        /// <summary>
        /// P2-1 / P2-7 的数据形状判据（空表 = 符合；不属这 6 条时返回 <c>null</c> 供调用方计数）。
        /// 只读定义字段，不起运行时。
        /// </summary>
        private static List<string> P2S2ShapeErrors(SkillDefV3 def)
        {
            if (def == null) return null;
            string id = def.SkillId ?? "";

            string expectFlag = null;
            string expectPreset = null;
            if (string.Equals(id, "W06_A08a", StringComparison.Ordinal)) expectFlag = "dd_stealth";
            else if (string.Equals(id, "W06_A06a", StringComparison.Ordinal)) expectFlag = "dd_smoke_conceal";
            else if (string.Equals(id, "W10_A02a", StringComparison.Ordinal)) expectPreset = "meteor";
            else if (string.Equals(id, "W10_A03a", StringComparison.Ordinal)) expectPreset = "rain";
            else if (string.Equals(id, "W10_A04a", StringComparison.Ordinal)) expectPreset = "bolt";
            else if (string.Equals(id, "W07_A02a", StringComparison.Ordinal)) expectPreset = "arrow_rain";
            else return null;

            var errors = new List<string>();

            if (expectFlag != null)
            {
                // 旗标转正：载荷必须带 set_cooldown_or_flag，flag = dd_*，cooldown = 10（与 buff/域时长同步）
                SkillDefPayloadV3 flagPayload = null;
                int flagIdx = -1;
                for (int i = 0; i < (def.Payloads == null ? 0 : def.Payloads.Count); i++)
                {
                    if (def.Payloads[i] != null && def.Payloads[i].Kind == SkillPayloadKind.SetCooldownOrFlag)
                    {
                        flagPayload = def.Payloads[i];
                        flagIdx = i;
                        break;
                    }
                }
                if (flagPayload == null) errors.Add("缺 set_cooldown_or_flag 载荷（隐形/烟幕旗标转正的落点）");
                else
                {
                    string flag;
                    if (!flagPayload.Params.TryGetValue("flag", out flag)
                        || !string.Equals(flag, expectFlag, StringComparison.Ordinal))
                        errors.Add("payloads[" + flagIdx + "].params.flag =「" + (flag ?? "<缺失>") + "」，应为「" + expectFlag + "」");
                    string cooldown;
                    if (!flagPayload.Params.TryGetValue("cooldown", out cooldown)
                        || !string.Equals(cooldown, "10", StringComparison.Ordinal))
                        errors.Add("payloads[" + flagIdx + "].params.cooldown =「" + (cooldown ?? "<缺失>") + "」，应为「10」（否则旗标永久）");
                }
            }
            else if (expectPreset != null)
            {
                // 天降四预设：vfx_preset 必须是给定名（回退 zone = 旧观感，天降件不造）
                if (!string.Equals(def.VfxPreset, expectPreset, StringComparison.Ordinal))
                    errors.Add("vfx_preset =「" + (def.VfxPreset ?? "<缺失>") + "」，应为「" + expectPreset + "」");
            }

            // 两条描述改动的条目都必须 desc_auto=false（手写文案否则被自动描述覆盖，§0.7 M1）
            if (expectFlag != null && def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会覆盖手写的机制说明）");

            return errors;
        }

        /// <summary>负控探针：W06_A08a 的**旧形态**（w06_stealth、无 cooldown、desc_auto=true、占位词）。</summary>
        private static SkillDefV3 StaleP2S2Probe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W06_A08a",
                WuhunId = "W06",
                Name = "潜影疾行",
                DescAuto = true,
                DisplayDesc = "\u3010数值待定\u3011「进入隐形直到下一次攻击」无原语（惰性旗标 w06_stealth）。",
            };
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "move_speed_pct";
            buff.Params["value"] = "30";
            buff.Params["duration"] = "10";
            var flag = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            flag.Params["flag"] = "w06_stealth";
            def.Payloads.Add(buff);
            def.Payloads.Add(flag);
            return def;
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>
        /// F2 负控用的「结构干净 + 一个谁都不读的参数键」定义：
        /// `delivery_params.bogus_gate_probe_key` 故意不在 <see cref="SkillParamRules.DeliveryParamKeys"/> 里。
        /// 所有字段照 <see cref="SkillDefV3"/> 的有效形态填（注意 **不计较它能不能编译**——本用例只测 lint 严重度，
        /// 编译面归 F5；instant 形态对这个未知键在编译期本就该拒，那是另一条门的职责）。
        /// </summary>
        private static SkillDefV3 UnknownParamKeyProbeDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_gate_probe_unknown_key",
                WuhunId = "W01",
                School = "强攻",
                Name = "黄红口径探针技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.DeliveryParams["bogus_gate_probe_key"] = "1";
            return def;
        }

        // 随包内置库的**唯一**读取路径（与 A1 同源：文件名取 CoreTableCatalog，绝不在此写第二份字面量）。
        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        // data/wuhun.csv 第一列 = 武魂 id 值域（与 lint 的 `WuhunData.ById` 同源；此处读盘是为了让打包期门
        // 校验的是**将要发出去的那份 CSV**，而不是进程内嵌兜底表）。
        private static List<string> ReadShippedWuhunIds()
        {
            string path = Path.Combine(RepoRoot(), "data", "wuhun.csv");
            Assert.True(File.Exists(path), "找不到 data/wuhun.csv: " + path);

            var ids = new List<string>();
            string text = File.ReadAllText(path, new UTF8Encoding(false));
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                if (line.StartsWith("wuhun_id", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('|');
                if (parts.Length < 4) continue; // 与 WuhunData.ParseCsvLines 同口径：列数不足按坏行跳过
                string id = parts[0].Trim();
                if (id.Length > 0) ids.Add(id);
            }
            return ids;
        }

        // ============================================================================================
        // F11（P2 波 · 片 3 新增）：P2-3 / P2-4 的**数据形状锁**（4 条：2 斩杀 + 影袭 / 背刺）
        // ============================================================================================
        // 为何需要（F7-F10 同一条教训）：本片数据面全是「降级式」错法 —— execute 漏写（只吃倍率）、
        // cost 没抬到地板（白送即死）、desc_auto 漏翻 false（手写文案被自动描述吞掉）、
        // behind_target 写回 to_aim_point（影袭落点退回准星）、dd_force_backstab 漏挂（背刺变纯增伤）。
        // 全部零红可过其它门 ⇒ 这条锁是唯一「这 4 条今天长什么样」的断言。
        [Fact]
        public void Builtin_P2S3ExecuteAndBackstabShape_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：旧形态（execute 缺失 + cost=0 + desc_auto=true）必须被判据指出问题
            List<string> stale = P2S3ShapeErrors(StaleP2S3Probe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("execute"));
            Assert.Contains(stale, e => e.Contains("cost"));

            int seen = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = P2S3ShapeErrors(def);
                if (errors == null) continue;   // null = 不属于这 4 条
                seen++;
                Assert.True(errors.Count == 0,
                    Describe(def) + " 的 P2-3/P2-4 数据形状不符合 p2-wave-spec §2.3-5/§3.3-1：\n  - "
                    + string.Join("\n  - ", errors));
            }
            Assert.Equal(4, seen);   // 4 条必须全在库里（少一条 = 本锁半空转）

            // 全库口径：execute=true 恰 3 条（W05_A02a 开关型 + W05_A02b / W06_A07a 一次施放型）、
            // behind_target 恰 1 条、dd_force_backstab 恰 1 条
            int execute = 0, behind = 0, forceFlag = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.FinisherWindow != null && def.FinisherWindow.Execute) execute++;
                string mode;
                if (def.DeliveryParams != null && def.DeliveryParams.TryGetValue(SkillDisplacementRules.DestinationModeKey, out mode)
                    && string.Equals(mode, "behind_target", StringComparison.Ordinal)) behind++;
                if (def.Payloads == null) continue;
                foreach (SkillDefPayloadV3 p in def.Payloads)
                {
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                    string flag;
                    if (p.Params.TryGetValue("flag", out flag)
                        && string.Equals(flag, SkillBackstabRules.FlagForceBackstab, StringComparison.Ordinal)) forceFlag++;
                }
            }
            // 【P2 小机制片 B 2026-12-08：2 → 3】W05_A02a 声明 finisher_window.execute（开关期斩杀，
            // toggle × finisher_window 的开关态口径见 tests/ToggleFinisherTests.cs）
            Assert.Equal(3, execute);
            Assert.Equal(1, behind);
            Assert.Equal(1, forceFlag);
        }

        /// <summary>P2-3 / P2-4 的数据形状判据（空表 = 符合；不属这 4 条时返回 null 供调用方计数）。</summary>
        private static List<string> P2S3ShapeErrors(SkillDefV3 def)
        {
            if (def == null) return null;
            string id = def.SkillId ?? "";
            bool isZhanma = string.Equals(id, "W05_A02b", StringComparison.Ordinal);
            bool isMark = string.Equals(id, "W06_A07a", StringComparison.Ordinal);
            bool isYingxi = string.Equals(id, "W06_A01a", StringComparison.Ordinal);
            bool isBeici = string.Equals(id, "W06_A02a", StringComparison.Ordinal);
            if (!isZhanma && !isMark && !isYingxi && !isBeici) return null;

            var errors = new List<string>();
            if (def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会覆盖手写文案）");
            if ((def.DisplayDesc ?? "").Contains("缺口占位")) errors.Add("display_desc 仍含「缺口占位」");

            if (isZhanma || isMark)
            {
                SkillDefFinisherWindowV3 w = def.FinisherWindow;
                if (w == null || !w.Enabled) errors.Add("finisher_window 未启用");
                else
                {
                    if (!w.Execute) errors.Add("finisher_window.execute 未置 true（只吃乘率 = 没斩杀）");
                    if (w.Cost < SkillFinisherRules.ExecuteMinCost)
                        errors.Add("finisher_window.cost = " + w.Cost.ToString(CultureInfo.InvariantCulture)
                            + "，低于即死地板 " + SkillFinisherRules.ExecuteMinCost.ToString(CultureInfo.InvariantCulture));
                    if (w.Trigger != SkillFinisherTrigger.LowHp) errors.Add("finisher_window.trigger 不是 low_hp");
                    // 标准分批 b（2026-12-10）：斩马 0.3 → 0.15、致命标记 0.15 → 0.1
                    // [规格同步 · 2026-12-22 负分调值] 斩马 0.15 → 0.10（与致命标同线）
                    float expectHp = 0.1f;
                    if (Math.Abs(w.HpThreshold - expectHp) > 1e-4f)
                        errors.Add("finisher_window.hp_threshold = " + w.HpThreshold.ToString(CultureInfo.InvariantCulture)
                            + "，应为 " + expectHp.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (isYingxi)
            {
                string mode;
                if (!def.DeliveryParams.TryGetValue(SkillDisplacementRules.DestinationModeKey, out mode)
                    || !string.Equals(mode, "behind_target", StringComparison.Ordinal))
                    errors.Add("delivery_params.destination_mode 不是 behind_target（影袭落点退回准星）");
            }

            if (isBeici)
            {
                bool hasFlag = false;
                if (def.Payloads != null)
                {
                    foreach (SkillDefPayloadV3 p in def.Payloads)
                    {
                        if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                        string flag;
                        if (p.Params.TryGetValue("flag", out flag)
                            && string.Equals(flag, SkillBackstabRules.FlagForceBackstab, StringComparison.Ordinal)) hasFlag = true;
                    }
                }
                if (!hasFlag) errors.Add("缺 set_cooldown_or_flag flag=dd_force_backstab（背刺只是纯增伤）");
            }
            return errors;
        }

        /// <summary>负控探针：W05_A02b 的**旧形态**（execute 缺失、cost=0、desc_auto=true、文案带缺占位词）。</summary>
        private static SkillDefV3 StaleP2S3Probe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W05_A02b",
                WuhunId = "W05",
                Name = "斩马",
                DescAuto = true,
                DisplayDesc = "斩马。\u3010缺口占位\u3011斩杀无原语。",
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    HpThreshold = 0.3f,
                    Multiplier = 2f,
                    Cost = 0f,
                    Execute = false
                }
            };
            return def;
        }

        // ============================================================================================
        // F12（批 A · C 波数据 sketch 落库，2026-12-07 新增）：5 条定义的**数据形状锁**
        // ============================================================================================

        // 为何需要（与 F7–F11 同一条教训，本批变异实测坐实）：
        //   F2/F3/F4/F5/F6 只管「定义**是否合法**」，没有一条断言「这 5 条今天长什么样」。
        //   本批的错法全是**降级式**的：漏一条（整条形不动）/ 惰性旗标悄悄留一块 / `desc_auto` 没翻 false /
        //   `delivery` 忘改（位移分支永不进）/ `platform_mode` 漏写（缺省 air，水上行走变成空中漫步）。
        //   这些错法在 F2–F6 下**全绿**（唯一信号可能是黄码计数，而本批恰好零位移）。
        // 幂等前提：`LoadShippedDefs()` 读的是仓库里那一份随包 JSON（CallerFilePath 定位仓库根），
        //   所以这条锁咬的是「将要发出去的字节」，不是测试程序集里的副本。
        [Fact]
        public void Builtin_BatchACWaveSketchShape_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：两条「旧形态」必须被判据指出问题，否则下面「五条零错」什么都没证明。
            List<string> staleCastle = BatchACWaveShapeErrors(BatchACWaveStaleCastleProbe());
            Assert.NotEmpty(staleCastle);
            Assert.Contains(staleCastle, e => e.Contains("delivery"));
            Assert.Contains(staleCastle, e => e.Contains("targeting"));

            List<string> staleGuard = BatchACWaveShapeErrors(BatchACWaveStaleGuardProbe());
            Assert.NotEmpty(staleGuard);
            Assert.Contains(staleGuard, e => e.Contains("dd_pending_w18_guard_block"));

            int seen = 0;
            foreach (SkillDefV3 def in defs)
            {
                List<string> errors = BatchACWaveShapeErrors(def);
                if (errors == null) continue;   // null = 不属批 A 这 5 条
                seen++;
                Assert.True(errors.Count == 0,
                    Describe(def) + " 的批 A 数据形状不符合 c-wave-spec §4.3-5 / §5.3-5 / §6.3-3 / §7.3-1：\n  - "
                    + string.Join("\n  - ", errors));
            }
            Assert.Equal(5, seen);   // 5 条必须全在库里（少一条 = 本锁半空转）
        }

        /// <summary>批 A 的 5 条 skill_id（与 <see cref="BatchACWaveShapeErrors"/> 的分支一一对应）。</summary>
        private static readonly string[] s_batchACWaveIds =
        {
            "SHARED_CASTLE", "W18_A08a", "W13_A01a", "W13_A04a", "W13_A09a"
        };

        /// <summary>
        /// 对批 A 的 5 条返回「形状不符项」（空表 = 符合）；不属这 5 条时返回 <c>null</c>（调用方据此计数）。
        /// 只读定义字段，不起运行时、不读外部真源。
        /// </summary>
        private static List<string> BatchACWaveShapeErrors(SkillDefV3 def)
        {
            if (def == null || def.SkillId == null) return null;
            bool inScope = false;
            for (int i = 0; i < s_batchACWaveIds.Length; i++)
            {
                if (string.Equals(s_batchACWaveIds[i], def.SkillId, StringComparison.Ordinal)) { inScope = true; break; }
            }
            if (!inScope) return null;

            var errors = new List<string>();
            if (def.Kind != SkillDefKind.Active) errors.Add("不是 active 定义");

            // 手写文案前提（四条 instant/self 与两条位移技一致要求）：auto 会把内部键名写进 tooltip。
            if (def.DescAuto) errors.Add("desc_auto 仍为 true（自动描述会覆盖手写文案）");
            if ((def.DisplayDesc ?? "").Contains("缺口占位")) errors.Add("display_desc 仍含「缺口占位」");
            if (string.IsNullOrEmpty(def.DisplayDesc)) errors.Add("display_desc 为空");

            switch (def.SkillId)
            {
                case "SHARED_CASTLE":
                    if (def.Delivery != SkillDelivery.DashMove) errors.Add("delivery 不是 dash_move（换位根本不进位移分支）");
                    // 模块组装化批 B5a：战斗 handler 硬退役（数据面）⇒ 形态完全由 delivery=dash_move +
                    // delivery_params.mode/form 承载，special_handler 必须为空（枚举本身的摘除以 B5b 为准）。
                    if (def.SpecialHandler != SkillSpecialHandler.None)
                        errors.Add("special_handler 应为空（B5a 已退役该 handler；形态靠 delivery=dash_move + delivery_params.mode）");
                    if (def.Targeting != SkillTargeting.EnemyCircleSelf)
                        errors.Add("targeting 不是 enemy_circle_self（v4 把 allies_radius 重定义为 enemy_circle_self + creature_filter=friendly）");
                    if (!string.Equals(BatchAParam(def.TargetParams, "creature_filter"), "friendly", StringComparison.Ordinal))
                        errors.Add("target_params.creature_filter 不是 friendly（友军换位路径靠它，不是旧的 allies_radius）");
                    if (!string.Equals(BatchAParam(def.DeliveryParams, "mode"), "swap", StringComparison.Ordinal))
                        errors.Add("delivery_params.mode 不是 swap");
                    if (!string.Equals(BatchAParam(def.DeliveryParams, "distance"), "24", StringComparison.Ordinal))
                        errors.Add("delivery_params.distance 不是 24（swap 距离闸读它）");
                    if (!string.Equals(BatchAParam(def.TargetParams, "radius"), "12", StringComparison.Ordinal))
                        errors.Add("target_params.radius 不是 12（选友军半径）");
                    // 三块载荷（顺序即执行顺序）：护盾 → 减伤 → 嘲讽
                    if (def.Payloads == null || def.Payloads.Count != 3)
                    {
                        errors.Add("payloads 不是 3 块（护盾 / 减伤 / 嘲讽）");
                        break;
                    }
                    BatchAExpectPayload(ref errors, def.Payloads[0], SkillPayloadKind.ApplyBuff, "stat", "shield_hp");
                    BatchAExpectPayload(ref errors, def.Payloads[1], SkillPayloadKind.ApplyBuff, "stat", "damage_taken_pct");
                    BatchAExpectPayload(ref errors, def.Payloads[2], SkillPayloadKind.ApplyDebuff, "stat", "taunt");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, "radius"), "12", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.radius 不是 12（护盾覆盖半径）");
                    if (!string.Equals(def.AnimSpec ?? "", "none", StringComparison.Ordinal))
                        errors.Add("anim_spec 不是 none（七类动作表：dash_move 本身不参与分类，按 targeting 判定「allies_radius ⇒ none」；"
                            + "旧值 dodge;dash:12 已被 2026-12-07 的分类波覆盖）");
                    break;

                case "W18_A08a":
                    if (def.Delivery != SkillDelivery.DashMove) errors.Add("delivery 不是 dash_move（援护瞬移根本不进位移分支）");
                    // 模块组装化批 B5a：同上（handler 退役，形态靠 delivery_params.mode=ally_guard）。
                    if (def.SpecialHandler != SkillSpecialHandler.None)
                        errors.Add("special_handler 应为空（B5a 已退役该 handler；形态靠 delivery_params.mode）");
                    if (def.Targeting != SkillTargeting.EnemyCircleSelf) errors.Add("targeting 不是 enemy_circle_self");
                    if (!string.Equals(BatchAParam(def.TargetParams, "creature_filter"), "friendly", StringComparison.Ordinal))
                        errors.Add("target_params.creature_filter 不是 friendly（援护选友军靠它）");
                    if (!string.Equals(BatchAParam(def.DeliveryParams, "mode"), "ally_guard", StringComparison.Ordinal))
                        errors.Add("delivery_params.mode 不是 ally_guard（新 SpecialTraversal 模式）");
                    if (!string.Equals(BatchAParam(def.DeliveryParams, "distance"), "16", StringComparison.Ordinal))
                        errors.Add("delivery_params.distance 不是 16");
                    if (def.Payloads == null || def.Payloads.Count != 1)
                    {
                        errors.Add("payloads 不是 1 块（免疫层；旧 ally_damage_share + 惰性旗标必须退役）");
                        break;
                    }
                    BatchAExpectPayload(ref errors, def.Payloads[0], SkillPayloadKind.ApplyBuff, "stat", "hit_immune");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, "attack_charges"), "1", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.attack_charges 不是 1（不写 = 那一层永不生效）");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, "radius"), "4", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.radius 不是 4（覆盖「我 + 贴身队友」）");
                    break;

                case "W13_A01a":
                case "W13_A04a":
                {
                    string wantMode = def.SkillId == "W13_A01a" ? "air" : "water";
                    if (def.SpecialHandler != SkillSpecialHandler.FootPlatform) errors.Add("special_handler 不是 foot_platform");
                    // 片 4a-2 搬库后：v4 把三行从 instant 改成 zone 层承载（开关期 = 域存续），
                    // toggle 不重建是 B15 已登记的过渡（域活性账本/关域清场归 4c-3）。
                    if (def.Delivery != SkillDelivery.PersistentZone)
                        errors.Add("delivery 不是 persistent_zone（开关期承载在 zone 层）");
                    string origin;
                    if (def.DeliveryParams == null
                        || !def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin)
                        || !string.Equals(origin, "1", StringComparison.Ordinal))
                        errors.Add("delivery_params.toggle_origin 缺 / 不是 \"1\"（域活性账本判别依据，4c-3）");
                    if (def.Payloads == null || def.Payloads.Count != 1)
                    {
                        errors.Add("payloads 不是 1 块 foot_platform（旧 fall_dmg_reduce_pct / swim_speed_pct 近似必须退役）");
                        break;
                    }
                    BatchAExpectPayload(ref errors, def.Payloads[0], SkillPayloadKind.FootPlatform, "platform_mode", wantMode);
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, "platform_thickness"), "0.25", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.platform_thickness 不是 0.25");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, "descend_speed"), "3", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.descend_speed 不是 3");
                    break;
                }

                case "W13_A09a":
                {
                    if (def.SpecialHandler != SkillSpecialHandler.AirJump) errors.Add("special_handler 不是 air_jump");
                    // 同上：v4 zone 层承载 + toggle_origin 标记（B15 过渡，4c-3 接域活性账本）。
                    if (def.Delivery != SkillDelivery.PersistentZone) errors.Add("delivery 不是 persistent_zone");
                    string origin;
                    if (def.DeliveryParams == null
                        || !def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin)
                        || !string.Equals(origin, "1", StringComparison.Ordinal))
                        errors.Add("delivery_params.toggle_origin 缺 / 不是 \"1\"（域活性账本判别依据，4c-3）");
                    if (def.Payloads == null || def.Payloads.Count != 1)
                    {
                        errors.Add("payloads 不是 1 块 air_jump（旧省体力 + 减摔伤近似必须退役）");
                        break;
                    }
                    BatchAExpectPayload(ref errors, def.Payloads[0], SkillPayloadKind.AirJump, null, null);
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, AirJumpRules.CountKey), "2", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.air_jump_count 不是 2");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, AirJumpRules.SpiritKey), "20", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.air_jump_spirit 不是 20");
                    if (!string.Equals(BatchAParam(def.Payloads[0].Params, AirJumpRules.UpSpeedKey), "7", StringComparison.Ordinal))
                        errors.Add("payloads[0].params.air_jump_up_speed 不是 7");
                    break;
                }
            }

            // 惰性旗标全库退役锁（A5 撤销「代挡」后这块旗标没有消费方）：任何一块出现即红。
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    SkillDefPayloadV3 p = def.Payloads[i];
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                    string flag = BatchAParam(p.Params, "flag");
                    if (string.Equals(flag, "dd_pending_w18_guard_block", StringComparison.Ordinal))
                        errors.Add("payloads[" + i + "].params.flag = dd_pending_w18_guard_block（惰性旗标已退役：无 handler 消费）");
                }
            }

            return errors;
        }

        private static string BatchAParam(Dictionary<string, string> map, string key)
        {
            string v;
            if (map == null || key == null || !map.TryGetValue(key, out v)) return null;
            return v;
        }

        private static void BatchAExpectPayload(
            ref List<string> errors, SkillDefPayloadV3 payload, SkillPayloadKind kind, string key, string value)
        {
            if (payload == null || payload.Kind != kind)
            {
                errors.Add("效果块 kind = " + (payload == null ? "<null>" : SkillV2Enums.ToWire(payload.Kind))
                    + "，应为「" + SkillV2Enums.ToWire(kind) + "」");
                return;
            }
            if (key == null) return;
            string actual = BatchAParam(payload.Params, key);
            if (!string.Equals(actual, value, StringComparison.Ordinal))
            {
                errors.Add("效果块 params." + key + " = 「" + (actual ?? "<缺失>") + "」，应为「" + value + "」");
            }
        }

        /// <summary>负控探针：`SHARED_CASTLE` 的**旧形态**（instant + self + 只有护盾/减伤，没有嘲讽与换位）。</summary>
        private static SkillDefV3 BatchACWaveStaleCastleProbe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "SHARED_CASTLE",
                WuhunId = "shared",
                Name = "王车易位",
                School = "防御",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DescAuto = false,
                DisplayDesc = "旧形态",
                AnimSpec = "gpower"
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "shield_hp";
            def.Payloads[0].Params["value"] = "80";
            return def;
        }

        /// <summary>负控探针：`W18_A08a` 的**旧形态**（ally_damage_share + 惰性旗标 `dd_pending_w18_guard_block`）。</summary>
        private static SkillDefV3 BatchACWaveStaleGuardProbe()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W18_A08a",
                WuhunId = "W18",
                Name = "援护",
                School = "辅助",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.Instant,
                DescAuto = true,
                DisplayDesc = "旧形态"
            };
            var shared = new SkillDefPayloadV3 { Kind = SkillPayloadKind.AllyDamageShare };
            shared.Params["ratio"] = "0.5";
            def.Payloads.Add(shared);
            var flag = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            flag.Params["flag"] = "dd_pending_w18_guard_block";
            def.Payloads.Add(flag);
            return def;
        }

        // ============================================================================================
        // F13（DR 阶梯改造片，2026-12-07 新增）：7 条控制递减（control_dr）定义的**三数定档锁**
        // ============================================================================================

        // 为何需要（与 F7–F12 同一条教训）：本片数据面只有一件事 —— 把 7 条的 control_dr 从
        //   「乘性时代 0.5/4/3」改成**阶梯定档 0.5/3/6**（时长序列 1,1,1,1,0.5,0）。
        //   这种错法在 F2–F6 下**全绿**：0.5/4/3 本身就是合法配置（lint 零红、黄码零位移），
        //   漏改一条 / window 没跟着改 / immune_at 写成 5 的唯一信号是玩家在第 3 次就吃到半晕、第 4 次起完全免疫
        //   —— 这是端内手感问题，离线门看不见。故用一条「这 7 条今天长什么样」的锁钉死。
        [Fact]
        public void Builtin_DrLadderThreeNumbers_Locked()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：乘性时代的旧三数（0.5 / 4 / 3）必须被同一条判据指出来。
            List<string> stale = DrLadderErrors(DrLadderStaleProbe());
            Assert.NotEmpty(stale);
            Assert.Contains(stale, e => e.Contains("window"));
            Assert.Contains(stale, e => e.Contains("immune_at"));

            int seen = 0;
            int enabledAnywhere = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.ControlDr != null && def.ControlDr.Enabled) enabledAnywhere++;
                List<string> errors = DrLadderErrors(def);
                if (errors == null) continue;   // null = 不属阶梯 7 条之一
                seen++;
                Assert.True(errors.Count == 0,
                    Describe(def) + " 的 control_dr 三数不符合 DR 阶梯定档 0.5/3/6：\n  - " + string.Join("\n  - ", errors));
            }

            Assert.Equal(DrLadderSkillIds.Length, seen);   // 7 条必须全在库里（少一条 = 本锁半空转）
            // 全库只有这 7 条开着 DR（开启第二家 = 得先扩本条锁与 docs §8.6，不允许静默多一条慢递减）
            Assert.Equal(DrLadderSkillIds.Length, enabledAnywhere);
        }

        /// <summary>DR 阶梯定档覆盖的 7 条定义（spec：W11/W12/W15 的 A01a/b + W22_A09a）。</summary>
        private static readonly string[] DrLadderSkillIds =
        {
            "W11_A01a", "W11_A01b", "W12_A01a", "W12_A01b", "W15_A01a", "W15_A01b", "W22_A09a"
        };

        /// <summary>
        /// 定档判据（单源数值：ratio 0.5 / window 3 / immune_at 6 ⇒ 1,1,1,1,0.5,0）。
        /// 返回 null = 该定义不在 <see cref="DrLadderSkillIds"/> 里（不属本锁职责）；否则返回逐条错误（空 = 合格）。
        /// 注意：**先判身份再判脸** —— 7 条里哪条被关了或删了，这里会出「必须开着」而不是默默跳过。
        /// </summary>
        private static List<string> DrLadderErrors(SkillDefV3 def)
        {
            if (def == null) return null;
            bool listed = false;
            for (int i = 0; i < DrLadderSkillIds.Length; i++)
            {
                if (DrLadderSkillIds[i] == def.SkillId) { listed = true; break; }
            }
            if (!listed) return null;

            var errors = new List<string>();
            SkillDefControlDrV3 c = def.ControlDr;
            if (c == null || !c.Enabled)
            {
                errors.Add("control_dr 必须开着（enabled=true）：关掉等于这条定义不吃阶梯 DR");
                return errors;
            }
            if (Math.Abs(c.Ratio - 0.5f) > 1e-6f)
                errors.Add("ratio 必须是 0.5（半额档 = ×1−ratio = ×0.5），实际 " + c.Ratio.ToString(CultureInfo.InvariantCulture));
            if (Math.Abs(c.Window - 3f) > 1e-6f)
                errors.Add("window 必须是 3 秒（超时重置阶梯计数），实际 " + c.Window.ToString(CultureInfo.InvariantCulture));
            if (c.ImmuneAt != 6)
                errors.Add("immune_at 必须是 6（前 4 次全额 / 第 5 次半额 / 第 6 次起完全免疫），实际 " + c.ImmuneAt.ToString(CultureInfo.InvariantCulture));
            return errors;
        }

        /// <summary>负控探针：`W11_A01a` 的**乘性时代旧形态**（ratio 0.5 / window 4 / immune_at 3）。</summary>
        private static SkillDefV3 DrLadderStaleProbe()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "W11_A01a",
                WuhunId = "W11",
                Name = "震爆",
                ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.5f, Window = 4f, ImmuneAt = 3 }
            };
        }

        private static string Describe(SkillDefV3 def)
        {
            if (def == null) return "<null>";
            return "「" + (def.SkillId ?? "") + " / " + (def.Name ?? "") + "」";
        }

        private static string IssuesText(SkillDefLintReport report)
        {
            if (report == null || report.Issues.Count == 0) return "（无）";
            var sb = new StringBuilder();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue.Severity != SkillDefLintSeverity.Red) continue;
                if (sb.Length > 0) sb.Append("；");
                sb.Append(issue.Code).Append("：").Append(issue.Message);
            }
            return sb.ToString();
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
