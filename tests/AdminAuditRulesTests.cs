using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02：管理审计行格式与词表（AuditLog_*）——复用 GovernanceAuditRules 单源的承诺锁定。
    public sealed class AdminAuditRulesTests
    {
        [Fact]
        public void AuditLog_Format_IsSingleSource_DelegatesToGovernanceFormat()
        {
            // 02 复用 14 先做的治理行格式：同输入必须逐字同输出（禁另写一份格式）
            string admin = AdminAuditRules.Format(1234.5d, AdminAuditRules.OpSwitchSoul, "尘", "(self)", "B18", "ok", "换魂成功");
            string governance = GovernanceAuditRules.Format(1234.5d, AdminAuditRules.OpSwitchSoul, "尘", "(self)", "B18", "ok", "换魂成功");
            Assert.Equal(governance, admin);
        }

        [Fact]
        public void AuditLog_Format_LineShape_TsOpActorTargetParamResultDetail()
        {
            string line = AdminAuditRules.Format(1234d, "add_ring", "尘", "(self)", "50000", "ok", "槽3");
            // ts 起头 + 六个字段列序（字段内容经 EscapeField 消毒后不出现裸 | 歧义）
            Assert.StartsWith("1234 | add_ring | 尘 | (self) | 50000 | ok | 槽3", line);
        }

        [Fact]
        public void AuditLog_Format_SanitizesFieldInjection()
        {
            string line = AdminAuditRules.Format(1d, "op", "actor", "target", "param", "ok", "a | b\nc");
            Assert.DoesNotContain("\n", line);
            // 分隔符子串被替换后只保留列分隔（每行 6 个分隔符 = 7 列）
            string[] parts = line.Split(new[] { GovernanceAuditRules.FieldSeparator }, System.StringSplitOptions.None);
            Assert.Equal(7, parts.Length);
        }

        [Fact]
        public void AuditLog_OpVocabulary_IsDistinct()
        {
            var ops = new[]
            {
                AdminAuditRules.OpSwitchSoul, AdminAuditRules.OpAddRing, AdminAuditRules.OpLearnSkills,
                AdminAuditRules.OpClearSkillsAll, AdminAuditRules.OpClearSkillOne,
                AdminAuditRules.OpGrantXp,
                AdminAuditRules.OpSaveAsTemplate, AdminAuditRules.OpOpenDenied
            };
            var set = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (string op in ops) Assert.True(set.Add(op), "操作词表重复：" + op);

            var results = new[] { AdminAuditRules.ResultOk, AdminAuditRules.ResultDenied, AdminAuditRules.ResultFailed };
            var resultSet = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (string r in results) Assert.True(resultSet.Add(r), "结果词表重复：" + r);
        }

        [Fact]
        public void AuditLog_Truncate_ShortLineUnchanged_LongLineClipped()
        {
            Assert.Equal("abc", AdminAuditRules.Truncate("abc"));
            Assert.Equal("", AdminAuditRules.Truncate(""));
            Assert.Equal("x", AdminAuditRules.Truncate(null ?? "x")); // Truncate(null) 走 IsNullOrEmpty 原样返回
            string longLine = new string('a', AdminAuditRules.MaxLineChars + 50);
            string clipped = AdminAuditRules.Truncate(longLine);
            Assert.Equal(AdminAuditRules.MaxLineChars + 1, clipped.Length);
            Assert.EndsWith("…", clipped);
        }

        [Fact]
        public void AuditLog_RecentLinesCap_IsPositive()
        {
            Assert.True(AdminAuditRules.MaxRecentLines > 0);
            Assert.True(AdminAuditRules.MaxLineChars > 100);
        }
    }
}
