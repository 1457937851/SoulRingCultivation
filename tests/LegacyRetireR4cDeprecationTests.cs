using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// legacy 退役批·R4c（尘拍 2026-12-12 乙路线：永久留口 + 全标已废弃）的形状锁。
    /// 覆盖三件事：
    ///   ① 7 个已删机制的留口键 + `launch_projectile` 的**标签**都带「（已废弃）」，且 `pattern` 两域分说；
    ///   ② 活键（mark / refresh / max_stacks / scale / heal·cleanse radius / condition）**绝不**被标废弃（尘拍 a）；
    ///   ③ 写留口键 ⇒ lint 黄码 `legacy_key_deprecated`（黄不红：语法仍合法，冻结件/旧库必须能编译）。
    /// 这几条是「标废弃」批的验收锚：标签一被误改回活的措辞、或 lint 把活键也吞进来，本文件立刻红。
    /// </summary>
    public sealed class LegacyRetireR4cDeprecationTests
    {
        private const string Suffix = "（已废弃）";

        private static SkillDefV3 Active()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_R4C_PROBE",
                WuhunId = "W01",
                School = "强攻",
                Name = "留口键探针",
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static int CountCode(SkillDefLintReport report, string code)
        {
            int n = 0;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        // ============================================================================================
        // ① 留口键标签标「（已废弃）」
        // ============================================================================================

        [Theory]
        [InlineData("pattern")]
        [InlineData("inverse_target_scale")]
        public void DeprecatedDeliveryKeys_LabelCarriesDeprecatedSuffix(string key)
        {
            string label = SkillForgeFieldLabels.ParamKey(key);
            Assert.Contains(Suffix, label);
            // ParamKeyWithWire 是 lint/画布/回弹的统一展示口径，必须跟着带标记（否则黄码文案自相矛盾）
            Assert.Contains(Suffix, SkillForgeFieldLabels.ParamKeyWithWire(key));
        }

        [Theory]
        [InlineData("flat")]
        [InlineData("crowd_scale_pct")]
        [InlineData("crowd_max_pct")]
        [InlineData("zone_duration")]
        public void DeprecatedPayloadKeys_LabelCarriesDeprecatedSuffix(string key)
        {
            Assert.Contains(Suffix, SkillForgeFieldLabels.ParamKey(key));
            Assert.Contains(Suffix, SkillForgeFieldLabels.PayloadParamKey(key));
        }

        [Fact]
        public void LaunchProjectileKind_LabelIsLive_AndRuntimeWiringIsStricter()
        {
            // S5a（尘 2026-12-17 08:1x「现在做」）：launch_projectile 运行期已恢复 ⇒ 「（已废弃）」后缀按拍板去掉。
            // 旧口径（R4c：运行期已删、纯解析别名）作废；本锁改为钉「活标签 + 运行期接线完整」的更严新锁。
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.PayloadKind("launch_projectile"));
            Assert.Equal("发射投射物", SkillForgeFieldLabels.PayloadKind("launch_projectile"));
            // 活 kind 不许被一并标废（误标活域 ⇒ 本断言红）
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.PayloadKind("damage"));
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.PayloadKind("apply_buff"));

            // 接线完整性（比旧锁严格：旧锁只锁标签）：
            // ① 执行器有 LaunchProjectile 分支并接真运行期单入口
            string executor = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs"));
            Assert.Contains("case SkillPayloadKind.LaunchProjectile:", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.Execute(ctx, p);", executor);
            // ② 运行期单入口文件在（宿主入口 + 远程闸 + 几何 + 限流）
            string runtime = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillLaunchProjectileRuntime.cs"));
            Assert.Contains("public static int Execute(SkillExecutionContext ctx, PayloadPlan payload)", runtime);
            Assert.Contains("MeleeQiMapRules.IsRangedHitExcluded(ctx.HitWasRanged)", runtime);
            Assert.Contains("SkillQiGeometryRules.ResolveShots(", runtime);
            Assert.Contains("DdPrimitiveProjectile.SpawnLaunched(", runtime);
            // ③ 赋能子伤害计划旁表在（加载期预编译 + 命中取子计划）
            string empower = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "Core", "SkillEmpowerRules.cs"));
            Assert.Contains("s_launchChildren", empower);
            Assert.Contains("TryCompileLaunchChildPlan(", empower);
            Assert.Contains("SkillLaunchPlanRules.TryCompileChildPlan(", empower);
            // ④ 月牙造型判定不再写死 false（SpawnLaunched 的真判定已接回）
            string components = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillPrimitiveComponents.cs"));
            Assert.Contains("bool isCrescent = shot != null && shot.Crescent;", components);
            Assert.Contains("public static bool SpawnLaunched(", components);
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }

        // ============================================================================================
        // ② pattern 两域分说（投送域：自动散开；载荷域：仅旧库 launch_projectile 解析）
        // ============================================================================================

        [Fact]
        public void PatternLabel_SplitsByDomain()
        {
            string delivery = SkillForgeFieldLabels.ParamKey("pattern");
            string payload = SkillForgeFieldLabels.PayloadParamKey("pattern");

            // 投送域 pattern（五值弹道预设）随 R3a 退役 ⇒ 仍标「已废弃」。
            // 载荷域 pattern 只属于 launch_projectile（crescent/lance）⇒ S5a 恢复运行期后是活键
            // （旧口径「已废弃：仅旧库 launch_projectile 解析」随 S5a 拍板作废）。
            Assert.Contains("已废弃", delivery);
            Assert.DoesNotContain("已废弃", payload);
            // 两域文案必须不同
            Assert.NotEqual(delivery, payload);
            Assert.Contains("月牙", payload);
            Assert.Contains("枪尖", payload);
            // 投送域只带统一后缀（散开角细节在 lint 黄码文案里讲，标签保持短）
            Assert.Equal("弹道" + Suffix, delivery);
        }

        [Fact]
        public void PayloadParamKey_DoesNotLeakIntoLiveKeys()
        {
            // 载荷域标签方法只对共享键 `pattern` 特判，其余键逐字回退 ParamKey（禁第二份词表）
            Assert.Equal(SkillForgeFieldLabels.ParamKey("scale"), SkillForgeFieldLabels.PayloadParamKey("scale"));
            Assert.Equal(SkillForgeFieldLabels.ParamKey("radius"), SkillForgeFieldLabels.PayloadParamKey("radius"));
            Assert.Equal(SkillForgeFieldLabels.ParamKey("refresh"), SkillForgeFieldLabels.PayloadParamKey("refresh"));
            Assert.Equal(SkillForgeFieldLabels.ParamKey("mark"), SkillForgeFieldLabels.PayloadParamKey("mark"));
        }

        // ============================================================================================
        // ③ 活键负锁：尘拍 a 案（R3 刻意保留的活机制）绝不许标废弃
        // ============================================================================================

        [Theory]
        [InlineData("mark")]
        [InlineData("refresh")]
        [InlineData("max_stacks")]
        [InlineData("scale")]
        [InlineData("radius")]
        public void LiveMechanismKeys_LabelStaysLive(string key)
        {
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.ParamKey(key));
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.ParamKeyWithWire(key));
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.PayloadParamKey(key));
        }

        [Fact]
        public void LiveMechanismKeys_LintNeverReportsDeprecation()
        {
            // apply_debuff:mark=（标记族根键）+ apply_buff:refresh=（护盾刷新）+ max_stacks/scale 都是活机制
            SkillDefV3 def = Active();
            def.DeliveryParams["duration"] = "4";
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "poison", "mark", "w06_poison", "max_stacks", "5", "scale", "0.5"));
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "shield_hp", "refresh", "overwrite"));
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(0, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
        }

        // ============================================================================================
        // ④ lint 黄码：写留口键 ⇒ legacy_key_deprecated（黄不红）
        // ============================================================================================

        [Fact]
        public void Lint_DeprecatedDeliveryKeys_AreYellowNotRed()
        {
            string[] keys = { "pattern", "inverse_target_scale" };
            for (int i = 0; i < keys.Length; i++)
            {
                SkillDefV3 def = Active();
                def.DeliveryParams["speed"] = "20";
                def.DeliveryParams[keys[i]] = keys[i] == "pattern" ? "linear" : "1";

                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                Assert.Equal(1, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
                SkillDefLintIssue issue = report.Issues.First(j => j.Code == SkillDefV3Lint.YLegacyKeyDeprecated);
                Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
                Assert.Equal("delivery_params", issue.Field);
                Assert.Contains(Suffix, issue.Message);
                Assert.True(report.CanSave);
            }
        }

        [Fact]
        public void Lint_DeprecatedPayloadKeys_AreYellowAndNameTheKey()
        {
            SkillDefV3 def = Active();
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct",
                "flat", "15", "crowd_scale_pct", "15", "crowd_max_pct", "60"));
            def.Payloads.Add(Payload(SkillPayloadKind.HealResource, "stat", "hp", "amount", "10", "zone_duration", "8"));

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(4, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
            Assert.All(report.Issues.Where(j => j.Code == SkillDefV3Lint.YLegacyKeyDeprecated),
                j => Assert.Equal(SkillDefLintSeverity.Yellow, j.Severity));
            // 四条文案各自点名对应键 + 都带「已废弃」
            string[] expect = { "flat", "crowd_scale_pct", "crowd_max_pct", "zone_duration" };
            for (int i = 0; i < expect.Length; i++)
            {
                string key = expect[i];
                Assert.Contains(report.Issues, j => j.Code == SkillDefV3Lint.YLegacyKeyDeprecated
                    && j.Message.Contains(SkillForgeFieldLabels.ParamKeyWithWire(key))
                    && j.Message.Contains("已废弃"));
            }
        }

        [Fact]
        public void Lint_DeprecatedKeysAlsoScannedInEmpowerAttackPayload()
        {
            // 冻结件里 flat / zone_duration 落在根 empower.attack_payload.params ⇒ 判据必须覆盖这一层
            SkillDefV3 def = Active();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                AttackPayload = Payload(SkillPayloadKind.Damage, "scale", "1", "flat", "15")
            };
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(1, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
            Assert.Contains(report.Issues, j => j.Code == SkillDefV3Lint.YLegacyKeyDeprecated
                && j.Field == "empower.attack_payload.params");
        }

        [Fact]
        public void Lint_LaunchPayload_KeepsKindLevelSignalOutOfLint()
        {
            // 设计口径：launch_projectile 的废弃信号只走**标签/文档**（PayloadKind → 「发射投射物（已废弃）」），
            // 不开 kind 级黄码。理由：内置库 v4 有 4 条 enable 剑气行（W01_A01a/b、W19_A01a/b）的
            // empower.attack_payload.kind 就是它 ⇒ 开黄会把随包内置库的黄码登记簿（F6）推高 4 条，
            // 而「launch 数据行要不要下线」是另一批的裁决（R4c 只标废弃）。
            SkillDefV3 def = Active();
            def.DeliveryParams["speed"] = "20";
            def.Payloads.Add(Payload(SkillPayloadKind.LaunchProjectile, "speed", "20", "pattern", "crescent"));
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(0, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
            // S5a：launch_projectile 运行期已恢复 ⇒ 不再是「废弃信号只走标签」，也不开 kind 级黄
            //（内置 4 条剑气行是活功能 ⇒ 不开黄码保持 BuiltinYellow=132 计数锁不动）。
            Assert.DoesNotContain(Suffix, SkillForgeFieldLabels.PayloadKind("launch_projectile"));
        }

        [Fact]
        public void Lint_CleanDef_HasNoDeprecationYellow()
        {
            SkillDefV3 def = Active();
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["count"] = "1";
            def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(0, CountCode(report, SkillDefV3Lint.YLegacyKeyDeprecated));
        }

        [Fact]
        public void Lint_DisabledDef_IsNotNagged()
        {
            // 闸门沿用 CheckReactiveLegacySurfaces 口径：关着的定义是死配置，不哨人
            SkillDefV3 def = Active();
            def.Enabled = false;
            def.DeliveryParams["pattern"] = "linear";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YLegacyKeyDeprecated));
        }

        // ============================================================================================
        // ⑤ 留口语法负锁：7 键 + launch 枚举**禁真删**（真删 ⇒ 冻结件整库解析/编译红）
        // ============================================================================================

        [Fact]
        public void Whitelists_StillHoldEveryRetiredKey()
        {
            // 投送域
            Assert.Contains("pattern", SkillParamRules.DeliveryParamKeys);
            Assert.Contains("inverse_target_scale", SkillParamRules.DeliveryParamKeys);
            Assert.Contains("follow_caster", SkillParamRules.DeliveryParamKeys);
            // 载荷域
            Assert.Contains(PayloadSemanticsKeys.Flat, SkillParamRules.PayloadParamKeys);
            Assert.Contains(PayloadSemanticsKeys.CrowdScalePct, SkillParamRules.PayloadParamKeys);
            Assert.Contains(PayloadSemanticsKeys.CrowdMaxPct, SkillParamRules.PayloadParamKeys);
            Assert.Contains(SkillEntityParamKeys.ZoneDuration, SkillParamRules.PayloadParamKeys);
            // 枚举：launch_projectile 保留为纯解析别名（PayloadKindNames 15 项不动）
            Assert.Contains("launch_projectile", SkillV2Enums.PayloadKindNames);
            SkillPayloadKind launchKind;
            Assert.True(SkillV2Enums.TryParsePayloadKind("launch_projectile", out launchKind));
            Assert.Equal(SkillPayloadKind.LaunchProjectile, launchKind);
        }

        // ============================================================================================
        // ⑥ verbatim 表：区分活键 / 废弃键
        // ============================================================================================

        private static ForgeVerbatimKey Verbatim(string owner, string key)
        {
            return ForgePanelLayerMap.VerbatimExtraKeys.First(k =>
                string.Equals(k.Owner, owner, StringComparison.Ordinal)
                && string.Equals(k.Key, key, StringComparison.Ordinal));
        }

        [Theory]
        [InlineData("apply_debuff", "mark_blast_flat")]
        [InlineData("delivery_params", "block_stun")]
        [InlineData("payload", "scale_by_channel")]
        [InlineData("payload", "nested")]
        public void Verbatim_DeprecatedKeys_SayDeprecated(string owner, string key)
        {
            Assert.Contains("已废弃", Verbatim(owner, key).Why);
        }

        [Theory]
        [InlineData("apply_buff", "refresh")]
        [InlineData("apply_debuff", "mark")]
        [InlineData("apply_debuff", "max_stacks")]
        [InlineData("apply_debuff", "scale")]
        [InlineData("heal_resource", "radius")]
        [InlineData("cleanse", "radius")]
        [InlineData("payload", "condition")]
        public void Verbatim_LiveKeys_StayLive(string owner, string key)
        {
            Assert.DoesNotContain("已废弃", Verbatim(owner, key).Why);
        }

        [Fact]
        public void Verbatim_CountUnchanged()
        {
            // 标废弃只改文案，不动条目数（11；方法名里的 Thirteen 是历史残留，R5 收口）
            Assert.Equal(11, ForgePanelLayerMap.VerbatimExtraKeys.Count);
        }
    }
}
