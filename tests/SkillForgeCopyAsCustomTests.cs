using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 换皮片 2′（2026-12-07，规格 §片 2.1 + §8 P0-6）：「复制为自定义」身份改写规则的执行面锁。
    ///
    /// 本文件锁三件事：
    ///   ① slug / id 生成规则（来源优先级 / 字符清洗 / 防撞 / 长度）——玩家看得懂、且**不会**造出冒牌基线 id；
    ///   ② 身份三件改写（skill_id / 清 variant_group+shared_for / enabled=false）——尤其 enabled=false 必须
    ///      真的把这条定义挡在抽签池外（变异「改成 true」必须红）；
    ///   ③ 面板接线纪律（复制动作**不写盘**、**不新增第 5 处 LintForEdit**）——两条都是本片的红线。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeCopyAsCustomTests
    {
        // P7 短码注入点是有状态的静态字段：测试期间临时替换，用 finally 还原（同 MaxRingsParameterizationTests 先例）。
        private static string WithShortCodeFunc(string code, Func<string> body)
        {
            Func<string> saved = SkillForgeCopyAsCustom.ShortCodeProvider;
            try
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = () => code;
                return body();
            }
            finally
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = saved;
            }
        }

        private static void WithShortCode(string code, Action body)
        {
            WithShortCodeFunc(code, () => { body(); return (string)null; });
        }

        private static bool IsBase36(string s)
        {
            if (s == null) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z'))) return false;
            }
            return true;
        }

        private static bool HasShortCodeSuffix(string id, string code)
        {
            return id.Length >= 1 + code.Length && id.EndsWith("_" + code, StringComparison.Ordinal)
                && IsBase36(code) && code.Length == SkillForgeCopyAsCustom.ShortCodeLength;
        }

        // ============================================================================================
        // 一、slug 清洗（字符规则）
        // ============================================================================================

        [Fact]
        public void SanitizeSlug_LatinDigits_UppercasedAndSeparatorsCollapsed()
        {
            Assert.Equal("fire_ball_2", SkillForgeCopyAsCustom.SanitizeSlug("Fire Ball-2"));
            Assert.Equal("a_b", SkillForgeCopyAsCustom.SanitizeSlug("a__b"));
            Assert.Equal("w01_a01a", SkillForgeCopyAsCustom.SanitizeSlug("W01_A01a"));
            // 首尾分隔符一律丢掉（下划线/标点/空格都算分隔符）
            Assert.Equal("ab", SkillForgeCopyAsCustom.SanitizeSlug(" _ab_ "));
            Assert.Equal("ab", SkillForgeCopyAsCustom.SanitizeSlug("!ab!!!"));
        }

        [Fact]
        public void SanitizeSlug_ChineseAndPunctuationOnly_BecomesEmpty()
        {
            // 中文整体丢弃（无拼音表、禁新增依赖）⇒ 纯中文名提不出 slug，由调用方换下一级来源
            Assert.Equal("", SkillForgeCopyAsCustom.SanitizeSlug("火球术"));
            Assert.Equal("", SkillForgeCopyAsCustom.SanitizeSlug("火球 术！"));
            Assert.Equal("", SkillForgeCopyAsCustom.SanitizeSlug("「」——"));
            Assert.Equal("", SkillForgeCopyAsCustom.SanitizeSlug(null));
            Assert.Equal("", SkillForgeCopyAsCustom.SanitizeSlug(""));
            // 中英混写：只留能留下的部分（中文两侧的分隔符折叠成一个 '_'）
            Assert.Equal("fire_bolt", SkillForgeCopyAsCustom.SanitizeSlug("烈焰Fire Bolt"));
        }

        // ============================================================================================
        // 二、id 生成：来源优先级 / 兜底序号 / 防撞 / 长度
        // ============================================================================================

        [Fact]
        public void BuildSkillId_PrefersName_ThenSourceId_ThenSerial()
        {
            // P7（§7.5.4/§7.5.6）：新格式 = dd_custom_<slug>_<8 位 base36 短码>。固定桩只用于格式锁。
            WithShortCode("aaaaaaaa", () =>
            {
                // ① 名字可用 ⇒ 直接用名字
                Assert.Equal("dd_custom_flame_slash_aaaaaaaa",
                    SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", null));
                // ② 名字是中文 ⇒ 回退模板 id（来源 id 是可用 ascii）
                Assert.Equal("dd_custom_w01_a01a_aaaaaaaa",
                    SkillForgeCopyAsCustom.BuildSkillId("烈焰斩", "W01_A01a", null));
                // ③ 两级都提不出 ⇒ 基名兜底 + 短码（不再是 dd_custom_skill_1）
                Assert.Equal("dd_custom_skill_aaaaaaaa",
                    SkillForgeCopyAsCustom.BuildSkillId("烈焰斩", "火球", null));
            });
        }

        [Fact]
        public void BuildSkillId_CollisionAppendsUnderscoreNumber_LikeTemplateSaveAs()
        {
            // 语义变了：先重抽短码（上限 MaxShortCodeRetries），桩短码恒定且已占用 ⇒ 重抽耗尽后追加序号
            WithShortCode("aaaaaaaa", () =>
            {
                var existing = new HashSet<string>(StringComparer.Ordinal) { "dd_custom_flame_slash_aaaaaaaa" };
                Assert.Equal("dd_custom_flame_slash_2",
                    SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", existing));

                existing.Add("dd_custom_flame_slash_2");
                Assert.Equal("dd_custom_flame_slash_3",
                    SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", existing));

                // 兜底基名路径同样防撞：短码候选被占 ⇒ 重抽耗尽后回落旧序号口径 skill_1/skill_2
                var serial = new HashSet<string>(StringComparer.Ordinal) { "dd_custom_skill_aaaaaaaa" };
                Assert.Equal("dd_custom_skill_1",
                    SkillForgeCopyAsCustom.BuildSkillId("火球术", "火球", serial));
            });
        }

        [Fact]
        public void BuildSkillId_DoesNotDoubleOwnPrefix()
        {
            // 来源 id 自己已经是 dd_custom_* （复制副本）时不得叠成 dd_custom_dd_custom_x（判据保留，加短码）
            WithShortCode("aaaaaaaa", () =>
            {
                Assert.Equal("dd_custom_body_training_aaaaaaaa",
                    SkillForgeCopyAsCustom.BuildSkillId("火球术", "dd_custom_body_training", null));
            });
        }

        [Fact]
        public void BuildSkillId_IsClampedTo64_AndSuffixStaysIntact()
        {
            // 上限 = min(写门 80, 联机演出载荷截断 64) = 64（口径写在常量注释里，这里锁死数字防漂移）
            Assert.Equal(64, SkillForgeCopyAsCustom.MaxSkillIdLength);
            Assert.Equal("dd_custom_", SkillForgeCopyAsCustom.SkillIdPrefix);
            Assert.Equal(8, SkillForgeCopyAsCustom.ShortCodeLength);

            WithShortCode("aaaaaaaa", () =>
            {
                var longName = new string('a', 200);
                string id = SkillForgeCopyAsCustom.BuildSkillId(longName, null, null);
                Assert.Equal(SkillForgeCopyAsCustom.MaxSkillIdLength, id.Length);
                Assert.StartsWith("dd_custom_", id, StringComparison.Ordinal);
                // 短码完整可见（§7.5.6：改判「末 9 字符 = _ + 8 位 base36」，截断只吃 slug）
                Assert.True(HasShortCodeSuffix(id, "aaaaaaaa"), "短码被截断：" + id);
                Assert.DoesNotContain("__", id.Substring("dd_custom_".Length)); // 截断处不得留双下划线
                Assert.False(id.EndsWith("_", StringComparison.Ordinal));

                // 桩短码恒定 + 首候选被占 ⇒ 重抽耗尽后回落 _2 序号分支（后缀同样完整可见）
                var taken = new HashSet<string>(StringComparer.Ordinal) { id };
                string second = SkillForgeCopyAsCustom.BuildSkillId(longName, null, taken);
                Assert.Equal(SkillForgeCopyAsCustom.MaxSkillIdLength, second.Length);
                Assert.EndsWith("_2", second, StringComparison.Ordinal);
            });
        }

        [Fact]
        public void BuildSkillId_IsNotDeterministic_AndNeverCollidesWithItself()
        {
            // ★这不是放宽：确定性正是本轮拍板（P7 / spec §7.5）要打破的性质 ——
            // 原实现「同输入同输出」让两个玩家各自复制同一条模板得到同一个 dd_custom_* id（跨玩家必撞）；
            // 改用 CSPRNG 短码后，本测试断言「5 次产出互不相同且都符合格式」，并**删除**旧的「同输入同输出」断言。
            Func<string> saved = SkillForgeCopyAsCustom.ShortCodeProvider;
            try
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = null;   // 真随机源
                var existing = new HashSet<string>(StringComparer.Ordinal);
                var produced = new List<string>();
                for (int i = 0; i < 5; i++)
                {
                    string id = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", existing);
                    Assert.True(existing.Add(id), "同一防撞面上产出了重复 id：" + id);
                    produced.Add(id);
                }
                Assert.Equal(5, produced.Count);
                for (int i = 0; i < produced.Count; i++)
                {
                    string id = produced[i];
                    Assert.StartsWith("dd_custom_flame_slash_", id, StringComparison.Ordinal);
                    string code = id.Substring("dd_custom_flame_slash_".Length);
                    Assert.Equal(SkillForgeCopyAsCustom.ShortCodeLength, code.Length);
                    Assert.True(IsBase36(code), "短码不是 base36 小写：" + code);
                }
                for (int i = 0; i < produced.Count; i++)
                {
                    for (int j = i + 1; j < produced.Count; j++)
                    {
                        Assert.NotEqual(produced[i], produced[j]);
                    }
                }
            }
            finally
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = saved;
            }
        }

        // ============================================================================================
        // 三、身份三件改写 + 池收录（变异「enabled=true」必须红）
        // ============================================================================================

        private static SkillDefV3 ArchetypeActive(string id)
        {
            SkillDefV3 def = SkillDefV3TemplateSeeds.BuildArchetypes()[0].Definition;
            def.SkillId = id;
            def.WuhunId = "W01";
            def.Name = "烈焰斩";        // 中文名 ⇒ slug 走「来源 id」这一级
            def.Enabled = true;
            def.VariantGroup = "legacy_group";
            def.SharedFor = new List<string> { "W02", "W05" };
            return def;
        }

        [Fact]
        public void ApplyCustomIdentity_RewritesId_ClearsGroupAndSharedFor_AndDisables()
        {
            SkillDefV3 def = ArchetypeActive("source");
            string id = WithShortCodeFunc("aaaaaaaa", () => SkillForgeCopyAsCustom.ApplyCustomIdentity(def, null));

            Assert.Equal("dd_custom_source_aaaaaaaa", id);
            Assert.Equal("dd_custom_source_aaaaaaaa", def.SkillId);
            Assert.Equal("", def.VariantGroup);                 // §8 P0-6-4：不得加入基线变体组抽签
            Assert.NotNull(def.SharedFor);
            Assert.Empty(def.SharedFor);                        // §8 P0-6-4：副本是单魂技，不继承共享引用
            Assert.False(def.Enabled);                          // §8 P0-6-3：缺省不启用
            Assert.Equal("烈焰斩", def.Name);                   // 名字不动（玩家自己改名；只换身份）
        }

        [Fact]
        public void ApplyCustomIdentity_DisabledCopy_StaysOutOfGrantPool()
        {
            // 正向：enabled=false ⇒ 入池门整条跳过（SkillCustomGrantRegistry.Build 的「服主有意停用」分支）
            SkillDefV3 copy = ArchetypeActive("source");
            string copyId = WithShortCodeFunc("aaaaaaaa", () => SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, null));
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { copy });
            Assert.Empty(built.Entries);
            Assert.Empty(built.Plans);

            // 反证（让上一条断言有牙）：同一条定义打开 enabled 就必须真进池
            copy.Enabled = true;
            SkillCustomRegistryResult enabled = SkillCustomGrantRegistry.Build(new[] { copy });
            Assert.True(enabled.Entries.Count == 1, "启用后应恰好进池 1 条，实际 " + enabled.Entries.Count + " 条");
            Assert.True(enabled.Entries[0].SkillId == copyId, "进池条目的 skill_id 应为复制后的 id，实际=" + enabled.Entries[0].SkillId);
        }

        [Fact]
        public void ApplyCustomIdentity_GeneratedId_PassesUserLibraryIdShapeLint()
        {
            // 用户库口径（单参 LintOptions = 两道 id 形态红全开）：生成的 id 必须两道都过
            SkillDefLintOptions options = SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits);

            foreach (var pair in new[]
            {
                // ① 中文名 + 基线带后缀 id ⇒ 落在「来源 id」这一级：dd_custom_w01_a01a_<短码>
                Tuple.Create("烈焰斩", "W01_A01a", "dd_custom_w01_a01a_aaaaaaaa"),
                // ② 英文名 ⇒ 名字级：dd_custom_flame_slash_<短码>
                Tuple.Create("Flame Slash", "W01_A01a", "dd_custom_flame_slash_aaaaaaaa"),
                // ③ 两级都提不出 ⇒ 基名兜底：dd_custom_skill_<短码>
                Tuple.Create("火球术", "火球", "dd_custom_skill_aaaaaaaa"),
            })
            {
                SkillDefV3 def = ArchetypeActive("source");
                def.Name = pair.Item1;
                def.SkillId = pair.Item2;   // 复制来源的 id（第三级就用它提 slug）
                string id = WithShortCodeFunc("aaaaaaaa", () => SkillForgeCopyAsCustom.ApplyCustomIdentity(def, null));
                def.Enabled = true;   // 形态红与 enabled 无关；打开它只是不让「未启用」干扰本用例的判断面

                Assert.Equal(pair.Item3, id);
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, options);
                Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineShape), "生成 id 撞了基线形态：" + def.SkillId);
                Assert.False(HasCode(report, SkillDefV3Lint.RSkillIdBaselineVariantShape), "生成 id 撞了基线变体形态：" + def.SkillId);
                Assert.StartsWith("dd_custom_", def.SkillId, StringComparison.Ordinal);
            }
        }

        private static bool HasCode(SkillDefLintReport report, string code)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 四、面板接线纪律（复制动作不写盘 / 不新增第 5 处 LintForEdit）
        // ============================================================================================

        [Fact]
        public void PanelLock_CopyAction_NeverWritesAndNeverLints()
        {
            string panel = PanelSource();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OnCopyAsCustom()");

            // 红线（本片派单第 4 条）：复制动作绝不直接走写服务 / 绝不新增 LintForEdit 调用
            Assert.DoesNotContain("SkillRegistryWriteService", body);
            Assert.DoesNotContain("SkillForgeLibraryStore.Save(", body);
            Assert.DoesNotContain("LintForEdit", body);
            Assert.DoesNotContain("TryAuthorizeCreation", body);
            // 身份改写必须走 Core 单源（禁在面板里手写第二套 slug/字段清空）
            Assert.Contains("SkillForgeCopyAsCustom.ApplyCustomIdentity(", body);
            // 落编辑区必须走换定义复位通路（与选模板同一套）
            Assert.Contains("ApplyEditorDefinition(copy)", body);
            Assert.Contains("ResetEditorForDefinition(copy)", body);
        }

        [Fact]
        public void PanelLock_CopyButton_IsWiredAndProbed()
        {
            string panel = PanelSource();
            Assert.Contains("s_copyCustomBtn.onClick.AddListener(OnCopyAsCustom);", panel);
            // 探针可寻址（目录条目 + 访问器 case 双面）
            Assert.Contains("case \"forge.copycustom\": return s_copyCustomBtn;", panel);
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains("\"forge.copycustom\"", catalog);
        }

        private static string PanelSource()
        {
            return ReadSource("src", "SkillForgePanel.cs");
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile), ".."));
        }
    }
}
