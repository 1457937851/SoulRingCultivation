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
    // 缺口清账波 1（2026-12-08）· **纯文案清账形状锁**
    //
    // 本波只动 4 行 `display_desc`（W08_A03a 破甲弩摘【缺口占位】/ W12_A05a 生命链接摘缺口标+修事实错 /
    // W12_A02b·W12_A02a 荆棘甲 N3 销账），**零行为变更**。风险正好反过来：因为只改字符串，
    // 任何「顺手把数值也改了」「话术又被谁写回去」都不会被既有测试发现——
    //   · GapClearDataShapeTests 的禁用词扫描是白名单制（TouchedIds 21 个 id），本波 4 行不在内；
    //   · 定义编译/黄码分码都不看文案内容；
    //   · 数值没有任何一条既有锁盯着这 4 行。
    // 所以这里把「本波拍板后的长相」逐条钉住：话术写回去、desc_auto 翻 true、数值被顺手改、
    // 「合计封顶 100%」被误删，都会在这里各红一次。
    //
    // 口径与 GapClearDataShapeTests 相同：读**随包内置库原文**（`CoreTableCatalog.BuiltinLibraryFiles[0]`），
    // 不读 C# 字面量。纯数据读锁、不消费任何进程级静态账本 ⇒ 按既有先例不挂 Collection。
    // ============================================================================================
    public sealed class GapClear2DescShapeTests
    {
        /// <summary>本波改动的 4 行（只准动 display_desc）。</summary>
        private static readonly string[] TouchedIds =
        {
            "W08_A03a", "W12_A05a", "W12_A02b", "W12_A02a",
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

        // ---------------------------------------------------------------- 1. 文案：禁用话术归零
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

        // ---------------------------------------------------------------- 2. 手写文案：desc_auto 保持 false
        [Theory]
        [MemberData(nameof(TouchedIdCases))]
        public void TouchedDescription_KeepsDescAutoFalse(string skillId)
        {
            // 玩家读的就是 display_desc；desc_auto 翻 true 会让自动生成串把内部键名写进 tooltip ⇒ 本波一律 false
            Assert.False(Find(skillId).DescAuto, skillId + " 的 desc_auto 被翻成 true（自动串会覆盖手写文案）");
        }

        // ---------------------------------------------------------------- 3. 破甲弩（W08_A03a）：数值 + 空主载荷不动
        [Fact]
        public void W08_A03a_ArmorBreakPayloadUnchanged()
        {
            SkillDefV3 def = Find("W08_A03a");
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, def.Empower.AttackPayload.Kind);
            Assert.Equal("armor_break", def.Empower.AttackPayload.Params["stat"]);
            // 标准分批 b 调值：破甲 30%/6s → 20%/4.5s
            Assert.Equal("20", def.Empower.AttackPayload.Params["value"]);
            Assert.Equal("4.5", def.Empower.AttackPayload.Params["duration"]);
            // 赋能技零主载荷是**正确形态**（payloads 里塞块 = 死路）：谁填回来这里立刻红
            Assert.Empty(def.Payloads);
        }

        // ---------------------------------------------------------------- 4. 破甲弩文案与单源常量一致（禁第二份措辞）
        [Fact]
        public void W08_A03a_DescriptionReusesArmorBreakNote()
        {
            // 描述层与 lint 黄码共用 ArmorBreakRules.ConvertsToVulnNote；文案另写一套就红
            Assert.Contains(ArmorBreakRules.ConvertsToVulnNote, Find("W08_A03a").DisplayDesc);
        }

        // ---------------------------------------------------------------- 5. 生命链接（W12_A05a）：联机链路字段全不动
        [Fact]
        public void W12_A05a_AllyDamageSharePayloadUnchanged()
        {
            SkillDefV3 def = Find("W12_A05a");
            // 模块组装化批 B5a：ally_damage_share handler 退役（效果块本就在，等价性由 W17_A08a 生产反证）。
            // 载荷逐位不变是本锁的本体；handler 从 AllyDamageShare 变 None 是本批的意图变更。
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.Single(def.Payloads);
            SkillDefPayloadV3 p = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.AllyDamageShare, p.Kind);
            Assert.Equal("0.35", p.Params["ratio"]);
            Assert.Equal("14", p.Params["radius"]);
            Assert.Equal("10", p.Params["duration"]);
        }

        // ---------------------------------------------------------------- 6. 荆棘甲开关型（W12_A02b）：反伤 + 耗魂/时长不动
        [Fact]
        public void W12_A02b_ReflectAndToggleUnchanged()
        {
            SkillDefV3 def = Find("W12_A02b");
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.Equal("reflect_pct", def.Payloads[0].Params["stat"]);
            Assert.Equal("40", def.Payloads[0].Params["value"]);   // [规格同步 · 2026-12-25 组合拳批] Step2 20→40
            // 片 4a-2 搬库：开关期承载搬到 zone 层（v4 无 toggle 层）。
            //   耗魂 2/s → drain_spirit_pct 0.6（÷327.5 折算）/ 时长 30 秒 → zone.duration=30。
            Assert.Null(def.Toggle);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W12_A02b 缺 toggle_origin=1（开关型身份丢了）");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=2 ⇒ 落 drain_spirit_pct=0.6
            Assert.Equal("0.6", def.DeliveryParams["drain_spirit_pct"]);
            string duration;
            Assert.Equal("30", def.DeliveryParams.TryGetValue("duration", out duration) ? duration : null);
        }

        // ---------------------------------------------------------------- 7. 荆棘甲前身（W12_A02a）：反伤 + 时长不动
        [Fact]
        public void W12_A02a_ReflectAndDurationUnchanged()
        {
            SkillDefV3 def = Find("W12_A02a");
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.Equal("reflect_pct", def.Payloads[0].Params["stat"]);
            // 标准分批 b 调值：反射 20%/8s → 10%/4s（五五开）；[规格同步 · 2026-12-25 组合拳批] Step2 10→20
            Assert.Equal("20", def.Payloads[0].Params["value"]);
            Assert.Equal("4", def.Payloads[0].Params["duration"]);
        }

        // ---------------------------------------------------------------- 8. 封顶声明必须留在文案里（审察修订 1）
        [Fact]
        public void W12_A02b_DescriptionKeepsReflectCap()
        {
            // CombatPipeline.CombineReflectPct 有 Math.Min(100f, total)，帽真实存在：
            // 这句话被谁当「缺口话术」顺手删掉，就是在制造文案失实 ⇒ 单独钉住
            Assert.Contains("封顶 100%", Find("W12_A02b").DisplayDesc);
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
