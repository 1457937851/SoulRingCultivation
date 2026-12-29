using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 缺口清账波 2（2026-12-08）· **已落地原语的纯数据补丁形状锁**
    //
    // 本波零代码零 schema，只动 5 行数据：束缚对（W07_A04a / W08_A05a）slow→root 真定身、
    // 头槌突进（W11_A02a）落点圆→走廊扫掠、守魄对（W03_A05a / W21_A05a）补 crowd 敌数缩放双键。
    // 三处的原语（root 词表 / EnemyLine 走廊分支 / crowd 两键）**早已全链落地**，所以风险正是
    // 「数据没改到位或又被人改回去、而没有任何既有测试在看内容」：
    //   · `SkillDefV3Lint.CheckRootSemantics` 只扫 `def.Payloads`，**不扫 `empower.attack_payload`**（死区）
    //     ⇒ 把 value 写回 70/75 会让 root 悄悄退化成减速（SkillRootRules：≥100 才进清零组件），无人红；
    //   · 头槌的 `targeting` 与 `target_params` 没有任何一条既有锁盯着内容（预期位移锁只看 delivery）；
    //   · 守魄两块的 `crowd_*` 键是纯新增键，删掉 = 静默回到「不缩放」旧行为；
    //   · 五行 desc 都是手写文案，`desc_auto` 一旦翻 true 自动串会把内部键名写进 tooltip。
    // 故本文件把「本波拍板后的长相」逐条钉住。
    //
    // 口径与 GapClearDataShapeTests / GapClear2DescShapeTests 相同：读**随包内置库原文**
    // （`CoreTableCatalog.BuiltinLibraryFiles[0]`），不读 C# 字面量。纯数据读锁、不消费任何
    // 进程级静态账本 ⇒ 按既有先例不挂 Collection。
    // ============================================================================================
    public sealed class GapClear2DataShapeTests
    {
        /// <summary>本波 5 行（文案禁用词共用）。</summary>
        private static readonly string[] TouchedIds =
        {
            "W07_A04a", "W08_A05a", "W11_A02a", "W03_A05a", "W21_A05a",
        };

        /// <summary>禁用词表：逐字沿用 GapClearDataShapeTests 的 ForbiddenWording 口径（禁第二份词表）。</summary>
        private static readonly string[] ForbiddenWording =
        {
            "缺口", "占位", "部分支持", "待定", "未落", "未实装", "待机制", "惰性",
        };

        public static IEnumerable<object[]> TouchedIdCases()
        {
            foreach (string id in TouchedIds) yield return new object[] { id };
        }

        // ---------------------------------------------------------------- 1. 束缚对：empower 攻击位已是真定身
        [Theory]
        [InlineData("W07_A04a")]
        [InlineData("W08_A05a")]
        public void RootPair_EmpowerAttackPayloadIsTrueRoot(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            // 窗口语义原样（改动减益语义不该顺手改次数/续期）
            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.Equal(4, def.Empower.WindowCount);
            Assert.Equal(SkillDefRepeatMode.Refresh, def.Empower.Repeat);

            SkillDefPayloadV3 onHit = def.Empower.AttackPayload;
            Assert.NotNull(onHit);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, onHit.Kind);
            // 真定身的三件套：stat 必须是 root、value 必须 **100**（≥100 才进 DdEnemyRoot 清零组件；
            // 写回 70/75 就退化成「强减速近似」，而 lint 的 CheckRootSemantics 恰好扫不到 empower ⇒ 本条是唯一防线）
            Assert.Equal("root", onHit.Params["stat"]);
            Assert.Equal("100", onHit.Params["value"]);
            // [规格同步 · 2026-12-25 组合拳批] 本 theory 两行里只有 W08_A05a 被改了 duration（2.5→2.72）；
            // W07_A04a 未改（仍 2.5）⇒ 逐 id 锁实值。
            Assert.Equal(skillId == "W08_A05a" ? "2.72" : "2.5", onHit.Params["duration"]);
            // 尘拍板：束缚对命中即定身，**不加任何前置条件**（与藤蔓缠绕的「先减速后定身」不同）
            Assert.True(onHit.Condition == null || onHit.Condition.Params.Count == 0 && onHit.Condition.Kind == SkillDefConditionKind.StatusEffect,
                skillId + " 的 empower 攻击位被挂了前置条件（拍板为无条件定身）");
            // 赋能技零主载荷是正确形态：把块塞回 payloads 立刻红
            Assert.Empty(def.Payloads);
            // 文案必须同步（desc_auto 翻 true = 自动串覆盖手写文案，玩家看到内部键名）
            Assert.False(def.DescAuto, skillId + " 的 desc_auto 被翻成 true");
            Assert.Contains(skillId == "W08_A05a" ? "2.72 秒" : "2.5 秒", def.DisplayDesc);
        }

        // ---------------------------------------------------------------- 2. 头槌突进：走廊扫掠 + 投送逐字不变
        [Fact]
        public void W11_A02a_DashTargetsCorridorNotLandingCircle()
        {
            SkillDefV3 def = Find("W11_A02a");
            // 落点圆（radius/range）→ 走廊线（length/width）：EnemyLine 分支才走 ApplyDashPayloads 的走廊扫掠
            Assert.Equal(SkillTargeting.EnemyLine, def.Targeting);
            Assert.Equal("8", def.TargetParams["length"]);
            Assert.Equal("2.6", def.TargetParams["width"]);
            Assert.False(def.TargetParams.ContainsKey("radius"), "旧的落点圆参数 radius 必须删除");
            Assert.False(def.TargetParams.ContainsKey("range"), "旧的落点圆参数 range 必须删除");

            // 投送与位移参数**逐字不变**（ExpectedMove 名单锁按 delivery 判，动它就会破锁）
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.Equal(3, def.DeliveryParams.Count);
            Assert.Equal("12", def.DeliveryParams["distance"]);
            Assert.Equal("aim_point", def.DeliveryParams["distance_mode"]);
            Assert.Equal("18", def.DeliveryParams["speed"]);

            // stun 载荷原样；尘拍板：不限目标数、不加控制递减（补 max_targets / control_dr 即红）
            SkillDefPayloadV3 stun = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, stun.Kind);
            Assert.Equal("stun", stun.Params["stat"]);
            Assert.Equal("1", stun.Params["value"]);
            Assert.Equal("5", stun.Params["duration"]);        // [规格同步 · 2026-12-25 组合拳批] Step2 1.5→5（顶 stun 帽 5s）

            Assert.False(def.DescAuto);
            // 文案里的两个数字必须是锁值：走廊宽 2.6 米、突进 12 米
            Assert.Contains("2.6 米宽", def.DisplayDesc);
            Assert.Contains("12 米", def.DisplayDesc);
        }

        // ---------------------------------------------------------------- 3. 守魄对：甲静态 ×1.3（A11 落定）
        // legacy 退役批·R1b（A11 = 甲静态 ×1.3 · 尘签）：`crowd_scale_pct/crowd_max_pct` 双键（各 2 块）退役，
        // 值取典型群敌等效 ×1.3 ⇒ shield_hp 40→52 / damage_taken_pct 20→26，W03 = W21 同值。
        // 行为差（已签）：单敌/Boss 战 +30% 增强、满帽 AoE −19% 削弱。
        [Theory]
        [InlineData("W03_A05a")]
        [InlineData("W21_A05a")]
        public void ShoupoPair_BothPayloadsCarryStaticX13Values(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(2, def.Payloads.Count);

            SkillDefPayloadV3 shield = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyBuff, shield.Kind);
            Assert.Equal("shield_hp", shield.Params["stat"]);
            Assert.Equal("104", shield.Params["value"]);       // [规格同步 · 2026-12-25 组合拳批] Step2 52→104（翻倍放大）
            Assert.Equal("10", shield.Params["duration"]);
            // crowd 两键已随 A11 静态化退役（回添 = 双重缩放，群战强度回到动态口径）
            Assert.False(shield.Params.ContainsKey("crowd_scale_pct"));
            Assert.False(shield.Params.ContainsKey("crowd_max_pct"));
            // 半径不写 = 静态值不再依赖敌数快照（写 radius 已无消费）
            Assert.False(shield.Params.ContainsKey("radius"));

            SkillDefPayloadV3 reduce = def.Payloads[1];
            Assert.Equal(SkillPayloadKind.ApplyBuff, reduce.Kind);
            Assert.Equal("damage_taken_pct", reduce.Params["stat"]);
            Assert.Equal("26", reduce.Params["value"]);        // A11 甲静态 ×1.3（20×1.3）
            Assert.Equal("10", reduce.Params["duration"]);
            Assert.False(reduce.Params.ContainsKey("crowd_scale_pct"));
            Assert.False(reduce.Params.ContainsKey("crowd_max_pct"));
            Assert.False(reduce.Params.ContainsKey("radius"));

            // 手写文案（静态值必须与载荷逐字一致，禁残留人群缩放口径）
            Assert.False(def.DescAuto, skillId + " 的 desc_auto 被翻成 true");
            Assert.Contains("104", def.DisplayDesc);   // [规格同步 · 2026-12-25 组合拳批] 描述同步 52→104
            Assert.Contains("26", def.DisplayDesc);
            Assert.DoesNotContain("15%", def.DisplayDesc);
            Assert.DoesNotContain("60%", def.DisplayDesc);
        }

        // ---------------------------------------------------------------- 4. 文案：禁用话术归零（五行）
        [Theory]
        [MemberData(nameof(TouchedIdCases))]
        public void TouchedDescription_HasNoPlaceholderWording(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.False(string.IsNullOrWhiteSpace(def.DisplayDesc), skillId + " 的 display_desc 为空");
            foreach (string word in ForbiddenWording)
            {
                Assert.False(def.DisplayDesc.Contains(word),
                    skillId + " 的 display_desc 仍含缺口话术「" + word + "」：" + def.DisplayDesc);
            }
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================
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
