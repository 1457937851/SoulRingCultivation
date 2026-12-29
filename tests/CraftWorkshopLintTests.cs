using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 制作系统波 D · S1（共享骨架）——新增 4 个 lint 码的**执行面**（禁出「永不触发的码」）。
    //
    // 四个码的判据全部读 Core 单源（CraftAutomationRules 的旗标名单与族归属），宿主登记用同一张表：
    //   红 craft_workshop_dead_payload   ：钩子独占 ⇒ 非 set_cooldown_or_flag 的载荷一个字都不会执行
    //   黄 craft_workshop_wrong_family   ：挂了世界钩子族的两条旗标（只由 HandleW16 消费）
    //   黄 craft_workshop_no_feature     ：一条可识别的制作能力旗标都没有
    //   黄 craft_workshop_without_toggle ：不是开关技 ⇒ 活性判据（开关态）永远为假
    // 每个码都配「命中 / 不命中」两向锚（不命中的反例必须是**只差这一处**的同一份定义），
    // 最后一条把**随包内置库**整份跑一遍：今天四个码零命中（库内尚无 craft_workshop 定义），
    // 数据片落库后若写错会在这里立刻见红 —— 这就是「码不是死的」的库级证据。
    // ============================================================================================
    public sealed class CraftWorkshopLintTests
    {
        private const string CraftSkillId = "dd_custom_craft_probe";

        // ============================================================================================
        // 一、红：craft_workshop_dead_payload
        // ============================================================================================

        [Fact]
        public void DeadPayload_Hit()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_no_bench"), DamagePayload() }, withToggle: true);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RCraftWorkshopDeadPayload);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[1]", issue.Field);
            Assert.False(string.IsNullOrEmpty(issue.Suggestion));
            Assert.False(report.CanSave);
        }

        [Fact]
        public void DeadPayload_Miss_OnlyFlagPayloads()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_no_bench") }, withToggle: true);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RCraftWorkshopDeadPayload);

            // 反向锚第二式：同样的 damage 载荷挂在**没有** craft_workshop 的定义上不亮（证明判据挂在钩子上，
            // 不是「凡 damage 都报」）。
            SkillDefV3 plain = PlainDef();
            plain.Payloads.Add(DamagePayload());
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(plain).Issues, i => i.Code == SkillDefV3Lint.RCraftWorkshopDeadPayload);
        }

        // ============================================================================================
        // 二、黄：craft_workshop_no_feature
        // ============================================================================================

        [Fact]
        public void NoFeature_Hit_RetiredFlag()
        {
            // 数据侧最容易犯的错：钩子换成了 craft_workshop，旗标还留着退役的 dd_pending_* 旧名。
            SkillDefV3 def = CraftDef(new[] { FlagPayload("dd_pending_w16_no_bench") }, withToggle: true);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopNoFeature);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("w16_no_bench", issue.Suggestion, StringComparison.Ordinal);
            Assert.True(report.CanSave);   // 黄不拦保存
        }

        [Fact]
        public void NoFeature_Miss_WithRecognisedFlag()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_no_bench") }, withToggle: true);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopNoFeature);
        }

        // ============================================================================================
        // 三、黄：craft_workshop_wrong_family
        // ============================================================================================

        [Fact]
        public void WrongFamily_Hit_WorldHookFlagOnCraftHandler()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_durability_x2") }, withToggle: true);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopWrongFamily);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
        }

        [Fact]
        public void WrongFamily_Miss_WorldHookFlagOnWorldHookHandler()
        {
            // 同一个旗标挂在 valheim_world_hook 上完全合法（那本来就是它的消费方）
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_durability_x2") }, withToggle: true);
            def.SpecialHandler = SkillSpecialHandler.ValheimWorldHook;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopWrongFamily);
        }

        // ============================================================================================
        // 四、黄：craft_workshop_without_toggle
        // ============================================================================================

        [Fact]
        public void WithoutToggle_Hit()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_instant_craft") }, withToggle: false);

            var report = SkillDefV3Lint.LintSingle(def);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopWithoutToggle);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("toggle", issue.Field);
        }

        [Fact]
        public void WithoutToggle_Miss_WithToggle()
        {
            SkillDefV3 def = CraftDef(new[] { FlagPayload("w16_instant_craft") }, withToggle: true);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YCraftWorkshopWithoutToggle);
        }

        // ============================================================================================
        // 五、库级执行面：随包内置库今天四个码零命中（零漂移证据 + 数据片写错就红）
        // ============================================================================================

        [Fact]
        public void ShippedLibrary_NoCraftWorkshopIssue()
        {
            var builtinOptions = new SkillDefLintOptions { RequireCustomSkillIdShape = false };
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            // 负控（防空转）：用同一份 lint 口径喂一份**故意写坏**的 craft_workshop 定义，必须出红/黄；
            // 否则下面的空循环证明不了任何事。
            var broken = CraftDef(new[] { FlagPayload("dd_pending_w16_no_bench"), DamagePayload() }, withToggle: false);
            SkillDefLintReport brokenReport = SkillDefV3Lint.LintSingle(broken, builtinOptions);
            Assert.True(brokenReport.Issues.Exists(i => i.Code == SkillDefV3Lint.RCraftWorkshopDeadPayload), "负控失效：坏定义没出 dead_payload");
            Assert.True(brokenReport.Issues.Exists(i => i.Code == SkillDefV3Lint.YCraftWorkshopNoFeature), "负控失效：坏定义没出 no_feature");
            Assert.True(brokenReport.Issues.Exists(i => i.Code == SkillDefV3Lint.YCraftWorkshopWithoutToggle), "负控失效：坏定义没出 without_toggle");

            // 片 4a-2 搬库（B15 过渡）：v4 没有 toggle 层，四条 craft_workshop 定义的「开关活性」改由
            // zone 层 + `toggle_origin` 标记承载，域活性账本 4c-3 才接回 SkillToggleRuntime ⇒
            // `craft_workshop_without_toggle` 在随包库上**必然命中 4 次**（W16_A01a/A05a/A06a/A07a）。
            // 这是已登记的诚实过渡信号（分码表见 SkillBaselineGateTests），不是漏闭合；其余三个 craft 码仍零命中。
            // 用「恰好 4 条 + 集合固定」锁住它，防无声扩大。
            var withoutToggle = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, builtinOptions);
                foreach (SkillDefLintIssue issue in report.Issues)
                {
                    if (string.Equals(issue.Code, SkillDefV3Lint.YCraftWorkshopWithoutToggle, StringComparison.Ordinal))
                    {
                        withoutToggle.Add(def.SkillId);
                        continue;
                    }
                    Assert.False(IsCraftCode(issue.Code),
                        "内置库定义 " + def.SkillId + " 命中制作工坊码 " + issue.Code + "：" + issue.Message);
                }
            }
            withoutToggle.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W16_A01a", "W16_A05a", "W16_A06a", "W16_A07a" }, withoutToggle.ToArray());
        }

        private static bool IsCraftCode(string code)
        {
            return string.Equals(code, SkillDefV3Lint.RCraftWorkshopDeadPayload, StringComparison.Ordinal)
                || string.Equals(code, SkillDefV3Lint.YCraftWorkshopNoFeature, StringComparison.Ordinal)
                || string.Equals(code, SkillDefV3Lint.YCraftWorkshopWrongFamily, StringComparison.Ordinal)
                || string.Equals(code, SkillDefV3Lint.YCraftWorkshopWithoutToggle, StringComparison.Ordinal);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ============================================================================================
        // 定义构造（最小合法主动技 + 只差被测的那一处）
        // ============================================================================================

        private static SkillDefV3 PlainDef()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = CraftSkillId,
                WuhunId = "W16",
                School = "辅助",
                Name = "工坊探针",
                DescAuto = true,
                Enabled = true,
                AcquireMode = SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = 0,
                Weight = 1f,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 0f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        private static SkillDefV3 CraftDef(SkillDefPayloadV3[] payloads, bool withToggle)
        {
            SkillDefV3 def = PlainDef();
            def.SpecialHandler = SkillSpecialHandler.CraftWorkshop;
            for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            if (withToggle)
            {
                def.Toggle = new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 2f,
                    MaxDuration = 30f,
                    OffCdRatio = 0.5f
                };
            }
            return def;
        }

        private static SkillDefPayloadV3 FlagPayload(string flag)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            p.Params["flag"] = flag;
            return p;
        }

        private static SkillDefPayloadV3 DamagePayload()
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            p.Params["type"] = "blunt";
            return p;
        }
    }
}
