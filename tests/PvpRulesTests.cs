using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14d PvP 总开关纯函数（8 组合真值表）+ 同意两档回落 + 门 3.5 顺序源码锁。
    // 宿主 IsPVPEnabled 读值离线不可测的部分走源码锁（见本文件尾）。
    // ============================================================================================
    public sealed class PvpRulesTests
    {
        // ============================================================================================
        // 8 组合真值表：开关关 ⇒ 恒非敌对/恒友军；开关开 ⇒ 原版双开关矩阵（含单开第三态）
        // ============================================================================================

        [Fact]
        public void FriendlyFireOff_AllPvpCombos_NotHostile()
        {
            for (int a = 0; a < 2; a++)
            {
                for (int b = 0; b < 2; b++)
                {
                    Assert.False(PvpRules.AreHostile(a == 1, b == 1, friendlyFire: false));
                }
            }
        }

        [Fact]
        public void FriendlyFireOff_AllPvpCombos_Friendly()
        {
            for (int a = 0; a < 2; a++)
            {
                for (int b = 0; b < 2; b++)
                {
                    Assert.True(PvpRules.AreFriendly(a == 1, b == 1, friendlyFire: false));
                }
            }
        }

        [Fact]
        public void FriendlyFireOn_HostileOnlyWhenBothPvp()
        {
            Assert.False(PvpRules.AreHostile(false, false, true));
            Assert.False(PvpRules.AreHostile(true, false, true));
            Assert.False(PvpRules.AreHostile(false, true, true));
            Assert.True(PvpRules.AreHostile(true, true, true));
        }

        [Fact]
        public void FriendlyFireOn_FriendlyOnlyWhenBothOff_ThirdStatePreserved()
        {
            Assert.True(PvpRules.AreFriendly(false, false, true));
            // 单开 PvP = 既非敌亦非友（第三态；取反会把它误归友军，改变 06 基线）
            Assert.False(PvpRules.AreFriendly(true, false, true));
            Assert.False(PvpRules.AreFriendly(false, true, true));
            Assert.False(PvpRules.AreFriendly(true, true, true));
        }

        // ============================================================================================
        // 同意两档解析（宿主 SkillGovernanceConfig 离线不可测 → 锁 Core 口径：坏 cfg 回落接受）
        // ============================================================================================

        [Fact]
        public void Consent_SourceLock_BadCfgFallsBackToAccept()
        {
            // 宿主判定逻辑源码锁：空/未知值必须回落「接受」（坏 cfg 不能把人锁死）
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillGovernanceConfig.cs"));
            int method = src.IndexOf("public static bool TeleportConsentRefuse", StringComparison.Ordinal);
            Assert.True(method >= 0, "缺同意档解析方法");
            string body = src.Substring(method, src.IndexOf('}', method) - method);
            Assert.Contains("ConsentRefuse", body);
            Assert.Contains("return false", body); // 非「拒绝」一律回落接受
        }

        [Fact]
        public void Consent_GateOrder_Gate3Point5BetweenGate3AndGate4()
        {
            // 门序锁：同意检查必须在「HasLocalDefinition（门 3）」之后、「LocalRecheckPasses（门 4）」之前
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            int gate3 = src.IndexOf("if (!HasLocalDefinition(data.SkillId))", StringComparison.Ordinal);
            int consent = src.IndexOf("TeleportConsentCheck", StringComparison.Ordinal);
            int gate4 = src.IndexOf("LocalRecheckPasses(target, dest,", StringComparison.Ordinal);
            Assert.True(gate3 >= 0 && consent > gate3 && gate4 > consent,
                "同意检查（门 3.5）必须位于门 3 与门 4 之间");
        }

        [Fact]
        public void Consent_DefaultNullMeansAllow_FallbackKept()
        {
            // 签字口径：null = 允许 = 旧行为；门 3.5 判定必须保留 null 检查（旧包/未初始化不误拒）
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillTeleportRuntime.cs"));
            int consentCheck = src.IndexOf("var consent = CoopSyncManager.TeleportConsentCheck", StringComparison.Ordinal);
            Assert.True(consentCheck >= 0, "门 3.5 缺同意检查调用");
            int window = src.IndexOf("LocalRecheckPasses", consentCheck);
            string gate = src.Substring(consentCheck, window - consentCheck);
            Assert.Contains("consent != null", gate); // null 检查 = 允许（旧行为）
        }

        [Fact]
        public void TeleportGoverned_EnemyCapTighter_ThanFriendly()
        {
            // 尘拍板：敌军 15m < 友军 40m（同一 limits 表，默认值直接锁）
            Assert.True(SkillGovernanceLimitValues.Defaults.EnemyTeleportMaxMeters
                < SkillGovernanceLimitValues.Defaults.FriendlyTeleportMaxMeters);
            Assert.True(SkillGovernanceLimitValues.Defaults.EnemyTeleportMaxTargets
                < SkillGovernanceLimitValues.Defaults.FriendlyTeleportMaxTargets);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
