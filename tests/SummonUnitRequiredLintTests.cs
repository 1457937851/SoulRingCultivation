using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 3a（2026-12-09，设计待办 #19，覆盖 m13「空串=幻影」的工坊侧口径）：summon 块必须写 unit。
    //
    // 覆盖点：
    //   ① 红码常量逐字锁；
    //   ② 行为锁：缺键 / 空串 ⇒ 红；合法单位 ⇒ 不红；别的 kind 不受影响；
    //   ③ 容器扩扫：empower / empty_cast / toggle 里的召唤块同样要报（与写门同一张容器清单）；
    //   ④ 解析层旧语义不破：SummonParams 空串仍是 HasUnit=false（运行期幻影路径留给 Boss）。
    // ============================================================================================
    public sealed class SummonUnitRequiredLintTests
    {
        [Fact]
        public void SourceLock_RedCodeConstantExists()
        {
            string lint = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("public const string RSummonUnitRequired = \"summon_unit_required\";", lint);
            Assert.Contains("private static void CheckSummonUnitRequired(SkillDefV3 def, SkillDefLintReport report)", lint);
            string body = SourceLockKit.ExtractMethodBodyCode(lint,
                "private static void CheckSummonUnitRequired(SkillDefV3 def, SkillDefLintReport report)");
            Assert.Contains("SkillGovernanceRules.EnumerateAllPayloads", body);
            Assert.Contains("RSummonUnitRequired", body);
        }

        [Fact]
        public void MissingUnit_IsRed()
        {
            var def = DefWithPayload(SkillPayloadKind.Summon, ("count", "2"));
            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RSummonUnitRequired);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[].params", issue.Field);
            Assert.Contains(SkillEntityParamKeys.Unit, issue.Message);
        }

        [Fact]
        public void EmptyUnit_IsRed()
        {
            var def = DefWithPayload(SkillPayloadKind.Summon,
                ("count", "2"), (SkillEntityParamKeys.Unit, ""));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RSummonUnitRequired);
        }

        [Fact]
        public void LegalUnit_IsClean()
        {
            var def = DefWithPayload(SkillPayloadKind.Summon,
                ("count", "2"), (SkillEntityParamKeys.Unit, SkillSummonUnitCatalog.WritableOf(SkillSummonUnitCatalog.PrefabBlob)));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RSummonUnitRequired);
        }

        [Fact]
        public void NonSummonPayloads_AreNotAffected()
        {
            var damage = DefWithPayload(SkillPayloadKind.Damage, ("scale", "1"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(damage).Issues,
                i => i.Code == SkillDefV3Lint.RSummonUnitRequired);

            var heal = DefWithPayload(SkillPayloadKind.HealResource, ("resource", "hp"), ("value", "10"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(heal).Issues,
                i => i.Code == SkillDefV3Lint.RSummonUnitRequired);
        }

        [Fact]
        public void EmpowerContainer_IsAlsoScanned()
        {
            // 审察 M3：summon 可进 empower.attack_payload（SkillPayloadGovernanceSitesTests:234 实证）⇒ 那里缺 unit 同样红
            var def = BaseDef("CUST_3A_UNIT_EMPOWER");
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            p.Params["count"] = "1";
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = p };

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RSummonUnitRequired);
            Assert.NotNull(issue);
            Assert.Equal("empower.attack_payload.params", issue.Field);
        }

        [Fact]
        public void GovernanceGateRejects_PhantomSummon_AsLintRed()
        {
            // 写门口径：无 unit 的召唤块根本走不到治理 Limits（lint 红先拒），这正是「工坊不再有幻影」的落点
            var def = DefWithPayload(SkillPayloadKind.Summon, ("count", "2"));
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, SkillGovernanceLimitValues.Defaults);
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.LintRed, v.Code);
        }

        [Fact]
        public void ParseLayer_StillTreatsEmptyUnitAsPhantom_ForBossPath()
        {
            // 运行期幻影路径保留给 Boss：解析层空串 = 未设 = HasUnit=false（本次不动，零回归）
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(SkillParamMap.Empty, out p, out error), error);
            Assert.False(p.HasUnit);

            var map = SkillParamMap.FromDictionary(
                new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.Ordinal)
                {
                    { SkillEntityParamKeys.Unit, "" }
                }, "unit=");
            Assert.True(SummonParams.TryParse(map, out p, out error), error);
            Assert.False(p.HasUnit);
        }

        // ---- 小工具 ----

        private static SkillDefV3 BaseDef(string id)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "召唤单位必填",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
            };
        }

        private static SkillDefV3 DefWithPayload(SkillPayloadKind kind, params (string k, string v)[] pairs)
        {
            var def = BaseDef("CUST_3A_UNIT_" + SkillV2Enums.ToWire(kind));
            var p = new SkillDefPayloadV3 { Kind = kind };
            foreach (var kv in pairs) p.Params[kv.k] = kv.v;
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
