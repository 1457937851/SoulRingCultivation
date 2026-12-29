using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「技能名实对齐波」端内回归发现的两条显示缺陷锁（2026-12-01）：
    /// 1) 真身审计误报：SkillSystem.AuditMissingCustomDefinitionOnResolve 对 Type=truebody 条目报
    ///    「定义已不在定义库」——真身本来就是 fallback（不在四表 CSV 池内，Catalog.Resolve 短路透传），
    ///    这是正常态，判定必须排除真身条目；
    /// 2) 环档案「所授魂技」错位：真身由第 7 环授予，但 Order 只是学习序号，按 Order 归环会把第 7 环
    ///    授予的真身显示到第 2 环下。归环口径收口到 Core（RingArchiveRules.SkillBelongsToRing）。
    /// 行为断言直测 Core 纯函数；宿主侧（Unity 依赖，离线不可加载）用源码锁 + 顺序锁兜住「写了没人调」。
    /// </summary>
    public sealed class TrueBodyDisplayDefectFixTests
    {
        private const string SkillSystemFile = "SkillSystem.cs";
        private const string BoneViewFile = "CraftingTabBoneView.cs";
        private const string AppearanceViewFile = "CraftingTabAppearanceView.cs";
        private const string ArchiveRulesFile = "RingArchiveAndBoneTabRules.cs";

        // ---------- 1. 环档案归环：真身恒挂第 7 环（行为） ----------

        // 真身不管第几个学到（Order 1..10，含迁移补授的 max+1 / 8、9 环档的 9、10）都只在第 7 环出现
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(10)]
        public void SkillBelongsToRing_TrueBody_AlwaysSeventhRing(int order)
        {
            Assert.True(RingArchiveRules.SkillBelongsToRing(SkillSlotRules.TrueBodyType, order, SkillSlotRules.TrueBodySlot));
        }

        // 反向锁：真身绝不出现在 Order 对应的那一环下（缺陷本体：Order=2 的真身显示在第 2 环）
        [Fact]
        public void SkillBelongsToRing_TrueBody_NeverFollowsOrder()
        {
            for (int ring = 1; ring <= SkillSlotRules.DefaultMaxSlots; ring++)
            {
                if (ring == SkillSlotRules.TrueBodySlot) continue;
                Assert.False(RingArchiveRules.SkillBelongsToRing(SkillSlotRules.TrueBodyType, 2, ring));
                Assert.False(RingArchiveRules.SkillBelongsToRing(SkillSlotRules.TrueBodyType, ring, ring));
            }
        }

        // 普通技能映射零改动：仍按 Order 原样比较（1 起），Order 缺失（0）→ 任何环都不归属（旧口径）
        [Fact]
        public void SkillBelongsToRing_NormalSkill_KeepsOrderMapping()
        {
            Assert.True(RingArchiveRules.SkillBelongsToRing("active", 3, 3));
            Assert.False(RingArchiveRules.SkillBelongsToRing("active", 3, 7));
            Assert.True(RingArchiveRules.SkillBelongsToRing("passive", 1, 1));
            Assert.True(RingArchiveRules.SkillBelongsToRing("active", 9, 9));
            for (int ring = 1; ring <= SkillSlotRules.DefaultMaxSlots; ring++)
            {
                Assert.False(RingArchiveRules.SkillBelongsToRing("active", 0, ring));
            }
        }

        // 边界：环号 < =0 永不归属；空/缺 Type 不走真身分支（Ordinal 严判，不靠大小写/前后缀猜）
        [Fact]
        public void SkillBelongsToRing_EdgeCases()
        {
            Assert.False(RingArchiveRules.SkillBelongsToRing(SkillSlotRules.TrueBodyType, 7, 0));
            Assert.False(RingArchiveRules.SkillBelongsToRing(SkillSlotRules.TrueBodyType, 7, -1));
            Assert.False(RingArchiveRules.SkillBelongsToRing(null, 0, SkillSlotRules.TrueBodySlot));
            Assert.False(RingArchiveRules.SkillBelongsToRing("", 0, SkillSlotRules.TrueBodySlot));
            Assert.False(RingArchiveRules.SkillBelongsToRing("TrueBody", 2, SkillSlotRules.TrueBodySlot));
        }

        // ---------- 2. Core 判据单源：常量引用而非手抄字面量（源码锁） ----------

        [Fact]
        public void SkillBelongsToRing_UsesConstants_NeverLiterals()
        {
            string rules = StripComments(ReadSource("src", "Core", ArchiveRulesFile));
            string body = ExtractMethodBody(rules, "public static bool SkillBelongsToRing(string type, int order, int ringNo)");

            // 必须真消费两个单源常量（防「抽了没人用」：真身第几环 / 真身 Type 都不得在本函数里再写一份）
            Assert.Contains("SkillSlotRules.TrueBodyType", body);
            Assert.Contains("SkillSlotRules.TrueBodySlot", body);
            // 反向锁：方法体不得手抄 truebody 字面量，也不得硬编码 7（顺序号比较以外的裸 7 即断环）
            Assert.DoesNotContain("\"truebody\"", body);
            Assert.DoesNotContain("= 7", body);
        }

        // ---------- 3. 宿主环档案页：真的调用了判据（防「写了没人调」） ----------

        // J10（尘 12-18 01:2x 补拍）：技能页魂环档案整块撤除（只留 9 槽网格 + 9 详情卡），RefreshRingArchive 已删；
        // 原「RefreshRingArchive 必须经 Core 判据归环」正向锁随之转负向锁——技能页全文件不得再出现档案方法、
        // 也不得再自行归环（环预览 tooltip 的 ShowRingTooltip 成为归环口径唯一正向证据，见下一条测试）。
        [Fact]
        public void SkillPage_HasNoRingArchive_AndNoRingAssignmentInBoneView()
        {
            string view = StripComments(ReadSource("src", BoneViewFile));

            Assert.DoesNotContain("RefreshRingArchive", view);
            Assert.DoesNotContain("SkillBelongsToRing", view);
            // 缺陷本体：旧实现直接拿学习序号当环号
            Assert.DoesNotContain("l.Order != slot", view);
        }

        // ---------- 3b. 外观页环 tooltip：BuildRingRow 的第二消费点（T3 回炉补） ----------

        // 外观页悬停 tooltip 自己拼一份「所授魂技」名单（与魂骨页各拼各的），两处都是 BuildRingRow 的
        // 消费点。只修魂骨页 = 改一半：Order=2 的真身在外观页悬停依旧显示到第 2 环下。
        [Fact]
        public void ShowRingTooltip_MapsThroughCoreRule_NotRawOrder()
        {
            string view = StripComments(ReadSource("src", AppearanceViewFile));
            string body = ExtractMethodBody(view, "private void ShowRingTooltip(int slot)");

            Assert.Contains("RingArchiveRules.SkillBelongsToRing(l.Type, l.Order, slot)", body);
            // 缺陷本体：旧实现直接拿学习序号当环号
            Assert.DoesNotContain("l.Order != slot", body);
            // 空条目守卫必须保留（判据只看 Type/Order，不解引用 null）
            Assert.Contains("if (l == null) continue;", body);
            // 本方法内环档案行只有这一处消费点（再添一处必须一并接单源）
            Assert.Equal(1, CountOccurrences(body, BuildRingRowCall));
        }

        // T4′（J10）：技能页魂环档案撤除后，BuildRingRow 消费点从 2（魂骨页 + 外观页）降为 1（只剩外观页环悬停
        // ShowRingTooltip）；CraftingTabBoneView 不再调 BuildRingRow、也不再自行归环（负向锁）。
        // 未来谁新增第二个消费点，本断言立即变红逼他一起接线，而不是默默把真身又错归到 Order 环下。
        [Fact]
        public void BuildRingRow_HasExactlyOneConsumer_AfterArchiveRemoval()
        {
            Assert.Equal("CraftingTabAppearanceView.cs x1", NamedCallSites(BuildRingRowCall));
            Assert.Contains("RingArchiveRules.SkillBelongsToRing(", StripComments(ReadSource("src", AppearanceViewFile)));
            Assert.DoesNotContain("RingArchiveRules.SkillBelongsToRing(", StripComments(ReadSource("src", BoneViewFile)));
        }

        // ---------- 4. 真身审计误报：判定必须排除真身条目（源码锁） ----------

        [Fact]
        public void AuditMissingCustomDefinition_ExcludesTrueBodyEntries()
        {
            string skills = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(skills, "private static void AuditMissingCustomDefinitionOnResolve(LearnedSkill skill, ResolvedSkill resolved)");

            // 真身排除用单源常量（禁手抄 "truebody"），且必须是 Ordinal 严判
            Assert.Contains("string.Equals(skill.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)", body);
            Assert.DoesNotContain("\"truebody\"", body);

            // 顺序锁：排除必须排在去重与告警之前（放到后面等于告警已经写进日志了）
            int excludeAt = body.IndexOf("SkillSlotRules.TrueBodyType", StringComparison.Ordinal);
            int dedupeAt = body.IndexOf("s_auditedMissingResolveDefs.Add", StringComparison.Ordinal);
            int warnAt = body.IndexOf("AuditWarn(", StringComparison.Ordinal);
            Assert.True(excludeAt >= 0, "审计方法体缺少真身排除判据");
            Assert.True(dedupeAt > excludeAt, "真身排除必须排在去重之前");
            Assert.True(warnAt > excludeAt, "真身排除必须排在告警之前");
        }

        // 排除不得扩大成「凡 fallback 都不告警」：自定义定义真的丢了仍必须告警（判据只看真身 Type 这一条）
        [Fact]
        public void AuditMissingCustomDefinition_StillWarnsForGenuineMissingDefinitions()
        {
            string skills = StripComments(ReadSource("src", SkillSystemFile));
            string body = ExtractMethodBody(skills, "private static void AuditMissingCustomDefinitionOnResolve(LearnedSkill skill, ResolvedSkill resolved)");

            Assert.Contains("!resolved.IsFallback) return;", body);
            Assert.Contains("if (!IsCustomGrantSkill(skill) && !SkillDefRefRules.IsNonBaselineId(id)) return;", body);
            Assert.Contains("的定义已不在定义库", body);
        }

        // ---------- helpers ----------

        // 「消费点」口径：Core 里的声明写作 "BuildRingRow("，带类名前缀的才是调用点。
        private const string BuildRingRowCall = "RingArchiveRules.BuildRingRow(";

        /// <summary>扫 src 下全部 .cs（剔注释、跳生成的 obj/bin），返回「文件名 x次数」有序清单。</summary>
        private static string NamedCallSites(string needle)
        {
            string[] files = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            var parts = new List<string>();
            for (int i = 0; i < files.Length; i++)
            {
                string normalized = files[i].Replace('\\', '/');
                if (normalized.IndexOf("/obj/", StringComparison.Ordinal) >= 0) continue;
                if (normalized.IndexOf("/bin/", StringComparison.Ordinal) >= 0) continue;
                int n = CountOccurrences(StripComments(File.ReadAllText(files[i]).Replace("\r\n", "\n")), needle);
                if (n > 0) parts.Add(Path.GetFileName(files[i]) + " x" + n);
            }
            return string.Join(", ", parts);
        }

        /// <summary>子串出现次数（重叠不重复计）；needle 为空直接失败，防止假通过。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            Assert.False(string.IsNullOrEmpty(needle), "计数 needle 不能为空");
            int count = 0;
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
            }
            return count;
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
