using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 积分片 a 收口（D1/D2）：**玩家可见**预算措辞的积分口径锁。
    //
    // 为什么是源码锁而不是行为测试：这两处文案住在宿主程序集（src/SkillRegistryWriteService.cs 投稿/保存回执、
    // src/SkillLibraryAdminPanel.cs 管理库详情行），宿主引用 Unity/BepInEx，tests 项目只引用 Core ⇒ 载不进来。
    // 仓库既有先例 = 源码文本锁（AdminPanelWiringLockTests / PlayerBudgetRulesTests.SourceLock_*）。
    //
    // 【规格同步 · 2026-12-23 积分硬上限】尘拍板：剩余积分 < 0 从「黄：仅参考不影响施放、可存」改成**硬上限**
    // （保存 / 投稿 / 分享码导入三处拦截；施放不拦）。本锁随之翻口径：
    //   ① 写服务回执不再产「accepted_budget_over / 仅参考不影响施放」——BudgetOver 一律拒收 + 积分口径原因
    //      「余额不足：剩余积分 X（须 ≥ 0 才能保存）」；
    //   ② 管理库详情行余额不足 → 「不足（须 ≥ 0 才能保存）」（不再说「仅参考」）；
    //   ③ 旧 G28 措辞（超预算 / 预算净分 / 偏强 / 阈值内 / 可存非拦截）与旧软口径（仅参考 / 不影响施放）一律禁回声。
    //   ④ 判据仍是剩余积分 < 0（BudgetOver 字段同口径），禁在玩家可见文案里打印阈值比较。
    //
    // 断言前统一 StripComments（注释满足锁 = 假绿，先例 AimFeedbackRulesTests）；每条锁配变异自证负控。
    // ============================================================================================
    public sealed class ForgeIntegralPlayerTextLockTests
    {
        // ---------- D1：投稿 / 保存回执（玩家可见 + 进审计 detail） ----------

        [Fact]
        public void WriteReceipt_BudgetOver_RejectsWithIntegralWording()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "SkillRegistryWriteService.cs"));
            Assert.True(WriteReceiptInvariant(code),
                "投稿/保存回执必须把余额不足拒收（余额不足：剩余积分 X（须 ≥ 0 才能保存）），禁再产 accepted_budget_over / 仅参考不影响施放");
        }

        [Fact]
        public void WriteReceipt_BudgetOver_OldSoftWording_IsCaught()
        {
            // 变异：把拒收原因改回旧软口径「仅参考不影响施放」⇒ 锁必红
            string raw = ReadSource("src", "SkillRegistryWriteService.cs");
            string mutated = raw.Replace(
                "+ \"（须 ≥ 0 才能保存）\";",
                "+ \" 不足，仅参考不影响施放）\";");
            Assert.True(mutated != raw, "变异自证：回执文案锚未命中替换");
            Assert.False(WriteReceiptInvariant(SourceLockKit.StripComments(mutated)),
                "回执退回「仅参考不影响施放」旧措辞必须被锁判红");
        }

        [Fact]
        public void WriteReceipt_BudgetOver_ReintroducingAcceptedBudgetOver_IsCaught()
        {
            // 变异：把审计码改回 accepted_budget_over（余额不足照收）⇒ 锁必红
            string raw = ReadSource("src", "SkillRegistryWriteService.cs");
            string mutated = raw.Replace(
                "DdGovernanceAudit.Log(\"write_accepted\", \"-\", def.SkillId, def.SkillId, \"accepted\", \"\");",
                "DdGovernanceAudit.Log(\"write_accepted\", \"-\", def.SkillId, def.SkillId, \"accepted_budget_over\", \"\");");
            Assert.True(mutated != raw, "变异自证：审计码锚未命中替换");
            Assert.False(WriteReceiptInvariant(SourceLockKit.StripComments(mutated)),
                "审计码退回 accepted_budget_over 必须被锁判红");
        }

        private static bool WriteReceiptInvariant(string code)
        {
            return code.Contains("if (result.Verdict.BudgetOver)")
                // 2026-12-23 积分硬上限：拒收 + 积分口径原因
                && code.Contains("result.Accepted = false;")
                && code.Contains("result.FailureCode = SkillCastFailure.RegistryRejected;")
                && code.Contains("result.ReasonZh = \"余额不足：剩余积分 \"")
                && code.Contains("\"（须 ≥ 0 才能保存）\"")
                // 旧软口径 / 旧 G28 措辞 / 阈值比较一律禁（阈值只是退役身份标记）
                && !code.Contains("accepted_budget_over")
                && !code.Contains("BudgetNoteZh")
                && !code.Contains("仅参考")
                && !code.Contains("不影响施放")
                && !code.Contains("超预算")
                && !code.Contains("可存非拦截")
                && !code.Contains("BudgetThreshold");
        }

        // ---------- D2：管理库面板详情行 ----------
    // B32：木面底色改平涂木（185,160,119）⇒ 余额不足红字富文本 #FFA8A8 改深红 #6E1414（对比 5.05:1）；文案不变。

        [Fact]
        public void AdminLibraryDetail_BudgetRow_UsesIntegralWording()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "SkillLibraryAdminPanel.cs"));
            Assert.True(AdminDetailInvariant(code),
                "管理库详情行必须报剩余积分（不足 ⇒ 须 ≥ 0 才能保存），禁再报「预算净分 X 超阈值（偏强）」或旧「仅参考」");
        }

        [Fact]
        public void AdminLibraryDetail_BudgetRow_OldNetScoreWording_IsCaught()
        {
            string raw = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string mutated = raw.Replace(
                "s_detailBudget.text = \"<color=#6E1414>剩余积分 \"",
                "s_detailBudget.text = \"<color=#FFA8A8>预算净分 \"");
            Assert.True(mutated != raw, "变异自证：详情行文案锚未命中替换");
            Assert.False(AdminDetailInvariant(SourceLockKit.StripComments(mutated)),
                "详情行退回「预算净分」旧措辞必须被锁判红");
        }

        [Fact]
        public void AdminLibraryDetail_BudgetRow_OldSoftWording_IsCaught()
        {
            string raw = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string mutated = raw.Replace(
                "+ \" 不足（须 ≥ 0 才能保存）</color>\";",
                "+ \" 不足（仅参考）</color>\";");
            Assert.True(mutated != raw, "变异自证：详情行软口径锚未命中替换");
            Assert.False(AdminDetailInvariant(SourceLockKit.StripComments(mutated)),
                "详情行退回「仅参考」旧口径必须被锁判红");
        }

        private static bool AdminDetailInvariant(string code)
        {
            return code.Contains("else if (e.BudgetOver)")
                // 余额不足 ⇒ 剩余积分 + 须 ≥ 0 才能保存（余额不足 ≠ 偏强，也不再是「仅参考」）
                && code.Contains("s_detailBudget.text = \"<color=#6E1414>剩余积分 \"")
                && code.Contains("\" 不足（须 ≥ 0 才能保存）</color>\"")
                // 余额充足 ⇒ 只报剩余积分本身，不复述阈值
                && code.Contains("s_detailBudget.text = \"剩余积分 \" + e.BudgetScore.ToString(\"0.#\");")
                // 统计条同口径（列名 = 积分不足，不是超预算）
                && code.Contains("\" / 积分不足 \" + stats.OverBudget")
                // 旧 G28 措辞与旧软口径一律禁
                && !code.Contains("预算净分")
                && !code.Contains("偏强")
                && !code.Contains("阈值内")
                && !code.Contains("可存非拦截")
                && !code.Contains("仅参考")
                && !code.Contains("不影响施放");
        }

        // ---------- 工具 ----------

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到宿主源码：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
