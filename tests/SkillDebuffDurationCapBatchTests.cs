using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 施工单 F7 · D27 item10（2026-12-17）：slow / vuln / armor_break 时长硬帽 10s。
    /// 锁面：常量与纯钳表、运行期双钳源码锁（SkillPayloadExecutor 分支 + DdBuffs 尾门）、lint 黄码且不做红码。
    /// </summary>
    public sealed class SkillDebuffDurationCapBatchTests
    {
        [Fact]
        public void Caps_SlowVulnArmorBreak_AreTenSeconds()
        {
            Assert.Equal(10f, SkillControlDurationCaps.MaxSlowSeconds, 3);
            Assert.Equal(10f, SkillControlDurationCaps.MaxVulnSeconds, 3);
            Assert.Equal(10f, SkillControlDurationCaps.MaxArmorBreakSeconds, 3);

            // 域内透传 / 超帽压到帽 / 非有限与 ≤0 ⇒ 0
            Assert.Equal(9.9f, SkillControlDurationCaps.ClampSlow(9.9f), 3);
            Assert.Equal(10f, SkillControlDurationCaps.ClampSlow(10f), 3);
            Assert.Equal(10f, SkillControlDurationCaps.ClampSlow(600f), 3);
            Assert.Equal(10f, SkillControlDurationCaps.ClampVuln(1e10f), 3);
            Assert.Equal(10f, SkillControlDurationCaps.ClampArmorBreak(10.01f), 3);
            Assert.Equal(0f, SkillControlDurationCaps.ClampSlow(float.NaN), 3);
            Assert.Equal(0f, SkillControlDurationCaps.ClampVuln(float.PositiveInfinity), 3);
            Assert.Equal(0f, SkillControlDurationCaps.ClampArmorBreak(-1f), 3);
        }

        [Fact]
        public void SourceLock_RuntimeClampsAtExecutorAndDdBuffsTail()
        {
            string executor = SourceLockKit.StripComments(ReadSource("src", "SkillPayloadExecutor.cs"));
            string body = SourceLockKit.ExtractMethodBody(executor, "private static int ExecuteApplyDebuff(");
            Assert.Contains("SkillControlDurationCaps.ClampSlow(targetDur)", body);
            Assert.Contains("SkillControlDurationCaps.ClampVuln(dur)", body);
            Assert.Contains("SkillControlDurationCaps.ClampArmorBreak(dur)", body);

            // DdBuffs 尾门（直接调用 / RPC 源头都从这里走）：三函数方法体内各有同源钳调用。
            string buffs = SourceLockKit.StripComments(ReadSource("src", "DdBuffs.cs"));
            Assert.Contains("SkillControlDurationCaps.ClampSlow(",
                SourceLockKit.ExtractMethodBodyCode(buffs, "public static void ApplySlow(Character c, float slowPct, float seconds)"));
            Assert.Contains("SkillControlDurationCaps.ClampVuln(",
                SourceLockKit.ExtractMethodBodyCode(buffs, "public static void ApplyVulnerability(Character c, float pct, float seconds)"));
            Assert.Contains("SkillControlDurationCaps.ClampArmorBreak(",
                SourceLockKit.ExtractMethodBodyCode(buffs, "public static void ApplyArmorBreak(Character c, float pct, float seconds)"));
        }

        [Fact]
        public void Lint_ControlCapOf_IsSharedWithLintYellow_AndNotRed()
        {
            // lint 黄码（不是红码）：防止 RejectLintRed 把老自定义技能从池里剔除。
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_F7_CAP_YELLOW",
                WuhunId = "W01",
                School = "强攻",
                Name = "时长帽黄码测试",
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
                DmgScale = 1f,
            };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = "slow";
            p.Params["duration"] = "1e10";
            p.Params["value"] = "40";
            def.Payloads.Add(p);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            SkillDefLintIssue over = null;
            foreach (SkillDefLintIssue i in report.Issues)
            {
                if (i.Code == SkillDefV3Lint.YControlDurationOverCap) over = i;
            }
            Assert.NotNull(over);
            Assert.Equal(SkillDefLintSeverity.Yellow, over.Severity);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap && i.Severity == SkillDefLintSeverity.Red);
        }

        // ---- 小工具 ----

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
