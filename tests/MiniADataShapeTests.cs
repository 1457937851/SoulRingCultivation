using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 小机制片 A · 数据形状锁（三条机制各自落到内置库四条定义上的「长相」）
    //
    // 为什么必须有这组锁：F2–F6 只管「定义能不能编译 / 黄码计数」，而本片交的是**数据内容**
    // —— `ore_weight_pct` 挂没挂上、`attack_interval_pct` 的 5 次有没有写、`empower` 块有没有清干净、
    // 开关技的 desc 还写不写「关闭不解散」。把任何一个键删掉/写回旧值，全量测试都不会红。
    // 本文件把四条定义拍板后的形状逐条钉住（沿 GapClearDataShapeTests 的同一口径）。
    // ============================================================================================
    public sealed class MiniADataShapeTests
    {
        private static readonly string[] ForbiddenWording =
        {
            "缺口", "占位", "部分支持", "待定", "未落", "未实装", "待机制", "惰性",
        };

        private static readonly string[] TouchedIds = { "W03_A08a", "W08_A02a", "W15_A08a", "W21_A08a" };

        public static IEnumerable<object[]> TouchedIdCases()
        {
            foreach (string id in TouchedIds) yield return new object[] { id };
        }

        // ---------------------------------------------------------------- 1. ①矿物重量减半（W15_A08a）
        [Fact]
        public void W15A08a_CarriesOreWeightHalfBuff_NextToCarryWeight()
        {
            SkillDefV3 def = Find("W15_A08a");
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.Equal(SkillTargeting.Self, def.Targeting);
            Assert.NotNull(def.Payloads);
            // 两块：负荷上限 +150（原有）+ 矿石重量减半（本片新增）。少一块 = 「矿物重量减半」这句又变空话。
            Assert.Equal(2, def.Payloads.Count);

            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.Equal("carry_weight", def.Payloads[0].Params["stat"]);
            Assert.Equal("300", def.Payloads[0].Params["value"]);   // [规格同步 · 2026-12-25 组合拳批] carry_weight 150→300

            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[1].Kind);
            Assert.Equal("ore_weight_pct", def.Payloads[1].Params["stat"]);
            Assert.Equal("50", def.Payloads[1].Params["value"]);
            Assert.Equal("30", def.Payloads[1].Params["duration"]);
            // 不是次数型（常驻满 30 秒），写 attack_charges 反而会把时长语义改成「用几次就没」
            Assert.False(def.Payloads[1].Params.ContainsKey("attack_charges"));
            // 旧死旗标不许复活（「惰性占位」的老毛病）
            AssertLibraryHasNoText("dd_pending_w15_ore_weight_half");
        }

        [Fact]
        public void W15A08a_CompilesToOreWeightPctPayload()
        {
            SkillDefV3 def = Find("W15_A08a");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "W15_A08a 编译失败：" + error);
            Assert.Equal(2, plan.Payloads.Count);
            Assert.True(plan.Payloads[1].HasBuffStat);
            Assert.Equal(StatusStat.OreWeightPct, plan.Payloads[1].BuffStat);
            Assert.Equal(50f, plan.Payloads[1].Value, 4);
            Assert.Equal(30f, plan.Payloads[1].Duration, 4);
            Assert.Equal(0, plan.Payloads[1].AttackCharges);
        }

        // ---------------------------------------------------------------- 2. ②连弩间隔豁免（W08_A02a）
        [Fact]
        public void W08A02a_IsRealIntervalExemption_NotEmpowerPlaceholder()
        {
            SkillDefV3 def = Find("W08_A02a");
            // 真机制 = 开火时豁免 `s_crossbowNext`（stat=attack_interval_pct 的唯一消费点）。
            // empower 交付**永不执行 payloads**（SkillPrimitiveRunner 的 Empower 分支刻意不调 ExecutePayloads），
            // 所以只要 delivery 还是 empower，这条 buff 就是死数据 ⇒ 必须改成 instant 自增益。
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.Null(def.Empower);
            Assert.Equal(SkillTargeting.Self, def.Targeting);
            Assert.Empty(def.TargetParams);
            // 武器过滤在非 empower/swing 投送上没有消费点（lint 黄 weapon_filter_not_consumed）
            Assert.True(def.WeaponFilter == null || def.WeaponFilter.Filter == SkillDefWeaponFilter.Any,
                "instant 自增益不该再挂 bow_only 过滤");

            Assert.NotNull(def.Payloads);
            Assert.Single(def.Payloads);
            var p = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyBuff, p.Kind);
            Assert.Equal("attack_interval_pct", p.Params["stat"]);
            Assert.Equal("147.734", p.Params["value"]);      // [规格同步 · 2026-12-25 组合拳批] 100→147.734（仍远大于 100 ⇒ 连发语义不变）
            Assert.Equal("5", p.Params["attack_charges"]);   // 5 发（lint 黄 attack_interval_without_charges 的硬要求）
            Assert.Equal("10", p.Params["duration"]);
        }

        [Fact]
        public void W08A02a_CompilesToFiveShotIntervalExemption()
        {
            SkillDefV3 def = Find("W08_A02a");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "W08_A02a 编译失败：" + error);
            Assert.Single(plan.Payloads);
            Assert.True(plan.Payloads[0].HasBuffStat);
            Assert.Equal(StatusStat.AttackIntervalPct, plan.Payloads[0].BuffStat);
            Assert.Equal(5, plan.Payloads[0].AttackCharges);
            // 与真实消费口径对齐：100% ⇒ CombatPipeline 算出 0 间隔（本发不写 s_crossbowNext）
            Assert.Equal(0f, CombatPipeline.ComputeAttackInterval(1.25f, plan.Payloads[0].Value), 4);
        }

        [Fact]
        public void W08A02a_LintHasNoRedAndNoUnconsumedFilterWarning()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(Find("W08_A02a"));
            Assert.Equal(0, report.RedCount);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YAttackIntervalWithoutCharges);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YWeaponFilterNotConsumed);
        }

        // ---------------------------------------------------------------- 3. ③领域关闭即解散（W03_A08a / W21_A08a）
        [Theory]
        [InlineData("W03_A08a")]
        [InlineData("W21_A08a")]
        public void ZoneToggleSkills_StayTogglesWithPersistentZoneDelivery(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            // 片 4a-2 搬库：v4 没有 toggle 块，开关身份改由 zone 层的隐藏标记键承载
            // （域活性账本判别依据，4c-3 接回 SkillToggleRuntime）。
            Assert.Null(def.Toggle);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                skillId + " 缺 toggle_origin=1（开关型持续域身份丢了）");
            // 关闭动作由宿主自动解散域（DdPersistentZone.RecallOwnedBy），不靠 off_payloads 手写；
            // v4 侧同样不得出现「关闭时执行载荷」的第二条路。
            Assert.False(def.DeliveryParams.ContainsKey("off_payloads"), "v4 不应有 off_payloads 承载");
            // 域内减速 40% / 8 米 / 每秒 1 tick 的既有口径不许被顺手改掉
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, def.Payloads[0].Kind);
            Assert.Equal("slow", def.Payloads[0].Params["stat"]);
            Assert.Equal("40", def.Payloads[0].Params["value"]);
        }

        // ---------------------------------------------------------------- 4. 四条定义共同面：话术 + 可编译
        [Theory]
        [MemberData(nameof(TouchedIdCases))]
        public void TouchedDefinition_HasNoPlaceholderWording(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.False(string.IsNullOrWhiteSpace(def.DisplayDesc), skillId + " 的 display_desc 为空");
            foreach (string word in ForbiddenWording)
            {
                Assert.False(def.DisplayDesc.Contains(word),
                    skillId + " 的 display_desc 仍含缺口话术「" + word + "」：" + def.DisplayDesc);
            }
            // 域解散这条必须在开关技文案里说清楚（否则玩家永远不知道「再按一次会立刻关掉」）
            if (skillId == "W03_A08a" || skillId == "W21_A08a")
            {
                Assert.Contains("解散", def.DisplayDesc);
            }
        }

        [Theory]
        [MemberData(nameof(TouchedIdCases))]
        public void TouchedDefinition_CompilesAndLintsClean(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), skillId + " 编译失败：" + error);
            Assert.NotNull(plan);
            Assert.Equal(0, SkillDefV3Lint.LintSingle(def).RedCount);
        }

        // ---------------------------------------------------------------- 工具
        private static SkillDefV3 Find(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static void AssertLibraryHasNoText(string needle)
        {
            string text = File.ReadAllText(LibraryPath(), Encoding.UTF8);
            Assert.DoesNotContain(needle, text);
        }

        private static string LibraryPath()
        {
            return Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = LibraryPath();
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
