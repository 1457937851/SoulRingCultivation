using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 3a（2026-12-09，Q9 尘拍板 stun 5 / root 5 / taunt 15 秒）：控制时长帽双面同源。
    //
    // 覆盖点（照 BlockStunTests 范式）：
    //   ① 拍板值点锁（三常量）；
    //   ② 纯钳制表（NaN/∞/≤0 ⇒ 0；域内透传；超帽压到帽）；
    //   ③ lint 黄 control_duration_over_cap：严重度 / 字段 / 文案带帽值且说「钳」/ 边界不报 / 错形态不报；
    //   ④ 容器扩扫（empower.attack_payload 也要报，禁只扫 def.Payloads）；
    //   ⑤ root value<100 排除（走 ApplySlow 同通道，归 root_value_not_full）；
    //   ⑥ 源码锁：三个组件 Apply 入口都调 Core 钳函数（executor 与 RPC 两路径共用同一个钳点）。
    // ============================================================================================
    public sealed class SkillControlDurationCapTests
    {
        // ============================================================================================
        // 一、拍板值点锁 + 纯钳制表
        // ============================================================================================

        [Fact]
        public void Caps_AreDecidedValues()
        {
            Assert.Equal(5f, SkillControlDurationCaps.MaxStunSeconds, 3);
            Assert.Equal(5f, SkillControlDurationCaps.MaxRootSeconds, 3);
            Assert.Equal(15f, SkillControlDurationCaps.MaxTauntSeconds, 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(-1f, 0f)]
        [InlineData(4.9f, 4.9f)]
        [InlineData(5f, 5f)]
        [InlineData(5.01f, 5f)]
        [InlineData(600f, 5f)]
        // 审察 M2 被动推过帽例：裸值 4 ≤ 帽 5，被动乘区 ×2 把最终值推到 8 ⇒ 链尾仍钳到 5
        // （钳点在组件 Apply = baseDur×被动×DR 之后的 targetDur；executor 内 baseDur×被动 顺序不动）
        [InlineData(8f, 5f)]
        public void ClampStun_Table(float requested, float expected)
        {
            Assert.Equal(expected, SkillControlDurationCaps.ClampStun(requested), 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(6f, 5f)]
        [InlineData(2.5f, 2.5f)]
        // 审察 M2 同构例（root）：裸值 4 ≤ 帽 5，被动 ×2 ⇒ 最终 8 ⇒ 钳到 5
        [InlineData(8f, 5f)]
        public void ClampRoot_Table(float requested, float expected)
        {
            Assert.Equal(expected, SkillControlDurationCaps.ClampRoot(requested), 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(14f, 14f)]
        [InlineData(15f, 15f)]
        [InlineData(15.5f, 15f)]
        [InlineData(999f, 15f)]
        // 审察 M2 同构例（taunt）：裸值 10 ≤ 帽 15，被动 ×2 ⇒ 最终 20 ⇒ 钳到 15
        [InlineData(20f, 15f)]
        public void ClampTaunt_Table(float requested, float expected)
        {
            Assert.Equal(expected, SkillControlDurationCaps.ClampTaunt(requested), 3);
        }

        [Fact]
        public void Clamp_NonFinite_IsZero_NotInfinity()
        {
            Assert.Equal(0f, SkillControlDurationCaps.ClampStun(float.NaN), 3);
            Assert.Equal(0f, SkillControlDurationCaps.ClampTaunt(float.PositiveInfinity), 3);
            Assert.Equal(0f, SkillControlDurationCaps.ClampRoot(float.NegativeInfinity), 3);
        }

        // ============================================================================================
        // 二、lint 黄：控制时长超帽
        // ============================================================================================

        [Fact]
        public void Lint_StunOverCap_IsYellowAndSaysItWillBeClamped()
        {
            SkillDefV3 def = DebuffDef("CUST_3A_STUN_CAP", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Stun), "600", null);

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YControlDurationOverCap);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[].params", issue.Field);
            Assert.Contains("5", issue.Message);        // 帽值来自单源常量
            Assert.Contains("钳", issue.Suggestion);    // 「写了不会更久」必须说清
        }

        [Fact]
        public void Lint_TauntOverCap_ReportsFifteen()
        {
            SkillDefV3 def = DebuffDef("CUST_3A_TAUNT_CAP", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Taunt), "60", null);
            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
            Assert.NotNull(issue);
            Assert.Contains("15", issue.Message);
        }

        [Theory]
        [InlineData("5")]       // 恰好上限：运行行为与作者预期一致 ⇒ 不报
        [InlineData("3.5")]
        [InlineData("0.5")]
        public void Lint_StunAtOrUnderCap_NoYellow(string duration)
        {
            SkillDefV3 def = DebuffDef("CUST_3A_STUN_OK", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Stun), duration, null);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Fact]
        public void Lint_StunJustOverCap_Reports()
        {
            SkillDefV3 def = DebuffDef("CUST_3A_STUN_EDGE", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Stun), "5.01", null);
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Fact]
        public void Lint_NonControlStats_NotReported()
        {
            // D27 item10（2026-12-17 拍板）：slow / vuln / armor_break 已加 10s 硬帽（见下一条及新锁文件）；
            // attack_slow 不在本码范围（仍无帽，不许误报）。
            SkillDefV3 def = DebuffDef("CUST_3A_NONCTRL_" + SkillDebuffKind.AttackSlow,
                SkillDebuffVocabulary.ToWire(SkillDebuffKind.AttackSlow), "600", null);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Theory]
        [InlineData("slow")]
        [InlineData("vuln")]
        [InlineData("armor_break")]
        public void Lint_SlowVulnArmorBreakOverCap_IsYellowTen(string wire)
        {
            // D27 item10：三类新帽 10s 同码黄（不做红码）。
            SkillDefV3 over = DebuffDef("CUST_3A_DEBUFF_OVER_" + wire, wire, "10.01", null);
            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(over).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("10", issue.Message);
            Assert.Contains("钳", issue.Suggestion);

            SkillDefV3 atCap = DebuffDef("CUST_3A_DEBUFF_OK_" + wire, wire, "10", null);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(atCap).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Fact]
        public void Lint_RootBelowFullValue_IsExcluded_AndPointsToRootValueNotFull()
        {
            // value<100 走 ApplySlow 同通道、不经 DdEnemyRoot ⇒ 钳不到，本码不许报（归 root_value_not_full）
            SkillDefV3 def = DebuffDef("CUST_3A_ROOT_SLOW", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Root), "600", "50");
            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
            Assert.Contains(issues, i => i.Code == SkillDefV3Lint.YRootValueNotFull);
        }

        [Fact]
        public void Lint_RootFullValue_OverCap_Reports()
        {
            // value=100（或缺省）= 满值组件路径 ⇒ 报
            SkillDefV3 withValue = DebuffDef("CUST_3A_ROOT_FULL", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Root), "600", "100");
            Assert.Contains(SkillDefV3Lint.LintSingle(withValue).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);

            SkillDefV3 withoutValue = DebuffDef("CUST_3A_ROOT_DEFAULT", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Root), "600", null);
            Assert.Contains(SkillDefV3Lint.LintSingle(withoutValue).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Fact]
        public void Lint_MissingDuration_NotReported()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_3A_NO_DURATION",
                WuhunId = "W01",
                School = "强攻",
                Name = "无时长控制",
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = SkillDebuffVocabulary.ToWire(SkillDebuffKind.Stun);
            def.Payloads.Add(p);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
        }

        [Fact]
        public void Lint_EmpowerContainer_IsAlsoScanned()
        {
            // 审察 M3：禁只扫 def.Payloads — empower.attack_payload 里的减益块同样是真配置
            var def = BaseDef("CUST_3A_CAP_CONTAINER");
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = SkillDebuffVocabulary.ToWire(SkillDebuffKind.Stun);
            p.Params["duration"] = "600";
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = p };

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YControlDurationOverCap);
            Assert.NotNull(issue);
            Assert.Equal("empower.attack_payload.params", issue.Field);
        }

        // ============================================================================================
        // 三、源码锁（钳点必须在组件 Apply 入口；黄码常量逐字存在）
        // ============================================================================================

        [Fact]
        public void SourceLock_YellowCodeConstantExists()
        {
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("public const string YControlDurationOverCap = \"control_duration_over_cap\";", lint);
            Assert.Contains("SkillGovernanceRules.EnumerateAllPayloads", lint);
        }

        [Fact]
        public void SourceLock_ComponentsClampAtApplyEntry()
        {
            // 组件 Apply 是 executor 直调与 CoopSyncManager 两条 RPC 直调的**共同入口** ⇒ 钳在这里覆盖两路径
            string components = SourceLockKit.StripComments(ReadSource("src", "DdEnemyTaunt.cs"));
            Assert.Contains("SkillControlDurationCaps.ClampStun(",
                SourceLockKit.ExtractMethodBodyCode(components,
                    "public static bool Apply(Character target, Vector3 staggerDir, float durationSeconds)"));
            Assert.Contains("SkillControlDurationCaps.ClampTaunt(",
                SourceLockKit.ExtractMethodBodyCode(components,
                    "public static bool Apply(Character target, Character taunter, float durationSeconds)"));
            Assert.Contains("SkillControlDurationCaps.ClampRoot(",
                SourceLockKit.ExtractMethodBodyCode(components, "public void Apply(float seconds)"));

            // 源头施加口（ZDO/RPC 之前的那个值）也必须被钳，否则 ZDO 到期键写的是原值
            string buffs = SourceLockKit.StripComments(ReadSource("src", "DdBuffs.cs"));
            Assert.Contains("SkillControlDurationCaps.ClampRoot(",
                SourceLockKit.ExtractMethodBodyCode(buffs, "public static void ApplyRoot(Character c, float pct, float seconds)"));
        }

        // ---- 小工具 ----

        private static SkillDefV3 BaseDef(string id)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "控制帽测试",
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params["stagger"] = "1";
            def.Payloads.Add(dmg);
            return def;
        }

        private static SkillDefV3 DebuffDef(string id, string statWire, string duration, string value)
        {
            var def = BaseDef(id);
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = statWire;
            p.Params["duration"] = duration;
            if (value != null) p.Params["value"] = value;
            def.Payloads.Add(p);
            return def;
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
