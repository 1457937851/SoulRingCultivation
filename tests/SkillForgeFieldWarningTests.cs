using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4b（2026-12-08）：六条字段级诚实提示 + 值域「无官方范例」下拉标注。
    ///
    /// 面板渲染不可在本进程测 ⇒ 双保险：
    ///   ① **文案单源锁**：六条文案在 src 全树只允许出现一次（在 Core 常量里），面板只能引用标识符——
    ///      「面板里另抄一份文案」与「删掉某条警告」都会在这里判红；
    ///   ② **挂载点锁**：共享控件循环 / 专用编辑器各处的调用形态逐条断言（挂错字段 = 作者看不到真话）。
    /// 零范例后缀另加「闭框值不带后缀」锁（SkillForgeDropdownText 的透传契约），
    /// 以及「Core 标签函数未被污染」锁（源码字面锁会抓，这里先自证）。
    /// 2026-12-21 基础卡文案批（FINAL-copy-spec §2/§4）：WeaponFilterHands / VolumePitch / MinYear 三条按新口径
    /// 改写（keyword 断言同步改 = 改口径不是放宽）；新增逐字段说明走 SkillForgeFieldHints（独立文件，见其测试）。
    /// </summary>
    public sealed class SkillForgeFieldWarningTests
    {
        // ============================================================================================
        // 一、六条文案：存在、互异、只出现一次（单一真源）
        // ============================================================================================

        [Fact]
        public void Warnings_SixDistinctTexts()
        {
            Assert.Equal(6, SkillForgeFieldWarnings.All.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < SkillForgeFieldWarnings.All.Count; i++)
            {
                string text = SkillForgeFieldWarnings.All[i];
                Assert.False(string.IsNullOrEmpty(text), "第 " + (i + 1) + " 条警告文案为空");
                Assert.True(seen.Add(text), "重复的警告文案：" + text);
            }
        }

        [Fact]
        public void Warnings_TextAppearsExactlyOnceInWholeSourceTree()
        {
            // 单源锁：文案若在面板里被「再抄一份」，这里立刻红（改口径时只改一处才可能全绿）
            string[] files = SourceFiles();
            for (int i = 0; i < SkillForgeFieldWarnings.All.Count; i++)
            {
                string text = SkillForgeFieldWarnings.All[i];
                int hits = 0;
                string where = "";
                for (int f = 0; f < files.Length; f++)
                {
                    int n = CountOf(File.ReadAllText(files[f]), text);
                    if (n == 0) continue;
                    hits += n;
                    where += Path.GetFileName(files[f]) + "×" + n + " ";
                }
                Assert.Equal(1, hits);
                Assert.Contains("SkillForgeFieldWarnings.cs", where);
            }
        }

        [Fact]
        public void Warnings_TextOf_MapsFieldsToTheRightWarning()
        {
            Assert.Equal(SkillForgeFieldWarnings.ChannelDuration, SkillForgeFieldWarnings.TextOf("channel"));
            Assert.Equal(SkillForgeFieldWarnings.WeaponFilterHands, SkillForgeFieldWarnings.TextOf("weapon_filter"));
            Assert.Equal(SkillForgeFieldWarnings.VolumePitch, SkillForgeFieldWarnings.TextOf("volume"));
            // 基础卡文案批（FINAL-copy-spec §2）：音调高低改挂 SkillForgeFieldHints.Pitch（独立一行），
            // TextOf("pitch") 按新口径保持 null（与 TextOf("cd") 同款断言面）——按新口径同步，不是放宽。
            Assert.Null(SkillForgeFieldWarnings.TextOf("pitch"));
            Assert.Equal(SkillForgeFieldHints.Pitch, SkillForgeFieldHints.ControlTextOf("pitch"));
            Assert.Equal(SkillForgeFieldWarnings.MinYear, SkillForgeFieldWarnings.TextOf("min_year"));
            Assert.Equal(SkillForgeFieldWarnings.AttackPct, SkillForgeFieldWarnings.TextOf("passive_effects"));
            // targeting 是条件式（面板直用常量），不进制表；未登记字段返回 null
            Assert.Null(SkillForgeFieldWarnings.TextOf("targeting"));
            Assert.Null(SkillForgeFieldWarnings.TextOf("cd"));
            Assert.Null(SkillForgeFieldWarnings.TextOf(null));
        }

        // ============================================================================================
        // 二、挂载点：六条各自的落点（少一条 = 作者看不到真话）
        // ============================================================================================

        [Fact]
        public void Warnings_SixTextsMatchSpecWording()
        {
            // 规格 §4.2 修正版逐条关键词（防「文案被悄悄改软」）：只钉每条的关键约束词
            Assert.Contains("不影响实际引导时长", SkillForgeFieldWarnings.ChannelDuration);
            Assert.Contains("投送参数的 duration", SkillForgeFieldWarnings.ChannelDuration);
            Assert.Contains("预算估算", SkillForgeFieldWarnings.ChannelDuration);

            // 基础卡文案批（FINAL-copy-spec §2/§4）：去 hands/one/two/挥砍释放 黑话 → 按新口径同步关键词
            Assert.Contains("指定武器", SkillForgeFieldWarnings.WeaponFilterHands);
            Assert.Contains("「任意」", SkillForgeFieldWarnings.WeaponFilterHands);
            Assert.Contains("单双手限制目前只能在 JSON 里改", SkillForgeFieldWarnings.WeaponFilterHands);

            Assert.Contains("静默无效果", SkillForgeFieldWarnings.TargetingNone);
            Assert.Contains("自身", SkillForgeFieldWarnings.TargetingNone);

            // 基础卡文案批（FINAL-copy-spec §4）：保留「内置以表现表为准 / 自定义才吃这里」事实，换大白话
            Assert.Contains("音量", SkillForgeFieldWarnings.VolumePitch);
            Assert.Contains("1 = 原样不用动", SkillForgeFieldWarnings.VolumePitch);
            Assert.Contains("内置技能", SkillForgeFieldWarnings.VolumePitch);
            Assert.Contains("表现表", SkillForgeFieldWarnings.VolumePitch);
            Assert.Contains("自定义技能", SkillForgeFieldWarnings.VolumePitch);

            // D-39（文案批翻面）：措辞改成「同一条属性／叠加／后计入只按 70% 计（默认可配置）／固定顺序」
            Assert.Contains("attack_pct", SkillForgeFieldWarnings.AttackPct);
            Assert.Contains("damage_pct", SkillForgeFieldWarnings.AttackPct);
            Assert.Contains("叠加", SkillForgeFieldWarnings.AttackPct);
            Assert.Contains("70%", SkillForgeFieldWarnings.AttackPct);
            Assert.Contains("默认", SkillForgeFieldWarnings.AttackPct);
            Assert.Contains("固定顺序", SkillForgeFieldWarnings.AttackPct);

            // 基础卡文案批（FINAL-copy-spec §2/§4/§8）：去「静默跳过/前期永远不出现」→ 新口径关键词
            Assert.Contains("魂环年份下限", SkillForgeFieldWarnings.MinYear);
            Assert.Contains("跳过这条技能", SkillForgeFieldWarnings.MinYear);
            Assert.Contains("改抽随机技", SkillForgeFieldWarnings.MinYear);
            Assert.Contains("默认不设限", SkillForgeFieldWarnings.MinYear);
            Assert.DoesNotContain("静默跳过", SkillForgeFieldWarnings.MinYear);
        }

        // ============================================================================================
        // D-39（文案批）：AttackPct 提示改「条件渲染」——只有真写了 attack_pct 才出段头提示
        // ============================================================================================

        [Fact]
        public void D39_AttackPctHint_RendersOnlyWhenAttackPctWritten()
        {
            string panel = new System.Text.UTF8Encoding(false).GetString(
                File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs")));
            int call = panel.IndexOf("BuildFieldWarningRow(content, \"passive_effects\")", StringComparison.Ordinal);
            Assert.True(call > 0, "缺 BuildFieldWarningRow(\"passive_effects\") 调用");
            int guard = panel.LastIndexOf("ContainsKey(PassiveSlotKeys.AttackPctWire)", call, StringComparison.Ordinal);
            Assert.True(guard > 0 && guard < call, "D-39：该提示必须被 ContainsKey(PassiveSlotKeys.AttackPctWire) 守卫");
            Assert.Contains("SkillForgeFieldWarnings.TextOf", panel);
        }

        // ============================================================================================
        // 三、零范例标注：谓词表 + 后缀只挂展开列表
        // ============================================================================================

        [Fact]
        public void ZeroExample_TableCoversAllRegisteredPairs()
        {
            Assert.Equal(7, SkillForgeZeroExampleRules.AllFields.Count);
            var expected = new[]
            {
                ("special_handler", "death_ward_seal"),
                ("payload_kind", "summon"), ("payload_kind", "teleport_targets"),
                ("trigger", "on_kill"), ("trigger", "on_block"), ("trigger", "on_dodge"),
                ("targeting", "enemy_cone"), ("targeting", "none"),
                ("delivery", "chain_jump"), ("delivery", "swing_launch"),
                ("scope_tag", "projectile"), ("scope_tag", "channel"),
                ("passive_effects", "attack_pct"),
            };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.True(SkillForgeZeroExampleRules.IsZeroExample(expected[i].Item1, expected[i].Item2),
                    "零范例漏项：" + expected[i].Item1 + "=" + expected[i].Item2);
            }
            // 非零范例取值一律 false（后缀不能糊到常规选项上）
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("targeting", "self"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("delivery", "instant"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("trigger", "on_hit"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("scope_tag", "aoe"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("payload_kind", "damage"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("not_a_field", "none"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample(null, "none"));
            Assert.False(SkillForgeZeroExampleRules.IsZeroExample("targeting", null));
        }

        [Fact]
        public void ZeroExample_SuffixOnlyForRegisteredWireValues()
        {
            // UI 诚实度批（2026-12-08）：后缀口径改「内置库无范例，看展示模板」——
            // 展示模板已拓到 33 条（12 对已有工坊范例），但内置 1082 条确实零范例，所以 14 对登记全部保留。
            Assert.Equal("（内置库无范例，看展示模板）", SkillForgeZeroExampleRules.Suffix);
            // 旧措辞「无官方范例」已过时（玩家在下拉看到它、左栏却躺着同类模板）
            Assert.DoesNotContain("无官方范例", SkillForgeZeroExampleRules.Suffix);
            Assert.Contains("展示模板", SkillForgeZeroExampleRules.Suffix);
            Assert.Equal("挥砍释放" + SkillForgeZeroExampleRules.Suffix,
                SkillForgeZeroExampleRules.OptionLabel("挥砍释放", "delivery", "swing_launch"));
            Assert.Equal("瞬间", SkillForgeZeroExampleRules.OptionLabel("瞬间", "delivery", "instant"));
            // field 为空（其余 39 个未传上下文的调用点）⇒ 原样返回
            Assert.Equal("指定点圆形", SkillForgeZeroExampleRules.OptionLabel("指定点圆形", null, "enemy_circle_point"));
        }

        [Fact]
        public void ZeroExample_CoreLabelFunctionsStayClean()
        {
            // 禁改红线：Core 标签函数不得带后缀（源码字面锁 + 卡片标题/自动描述同批消费）
            foreach (string wire in new[] { "none", "enemy_cone" })
            {
                string label = SkillForgeFieldLabels.EnumValue("targeting", wire);
                Assert.False(string.IsNullOrEmpty(label));
                Assert.DoesNotContain(SkillForgeZeroExampleRules.Suffix, label);
            }
            foreach (string wire in new[] { "projectile", "channel" })
            {
                string label = SkillForgeFieldLabels.ParamValue("scope_tag", wire);
                Assert.False(string.IsNullOrEmpty(label));
                Assert.DoesNotContain(SkillForgeZeroExampleRules.Suffix, label);
            }
            // 闭框值经 ClosedBoxValue 透传，永不带后缀（SkillForgeDropdownTextTests 的透传锁同样覆盖）
            string closed = SkillForgeDropdownText.ClosedBoxValue(SkillForgeFieldLabels.EnumValue("delivery", "swing_launch"));
            Assert.DoesNotContain(SkillForgeZeroExampleRules.Suffix, closed);
            Assert.False(SkillForgeDropdownText.HasCaretSuffix(closed));
        }

        // ============================================================================================
        // 基础设施
        // ============================================================================================

        private static string[] SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            var list = new List<string>(Directory.GetFiles(root, "*.cs", SearchOption.TopDirectoryOnly));
            list.AddRange(Directory.GetFiles(Path.Combine(root, "Core"), "*.cs", SearchOption.TopDirectoryOnly));
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        private static string MethodBody(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int next = text.IndexOf("\n        private static", start + signature.Length, StringComparison.Ordinal);
            int alt = text.IndexOf("\n        public static", start + signature.Length, StringComparison.Ordinal);
            if (alt >= 0 && (next < 0 || alt < next)) next = alt;
            if (next < 0) next = text.Length;
            return text.Substring(start, next - start);
        }
    }
}
