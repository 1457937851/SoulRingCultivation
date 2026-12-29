using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 波 · B4：**作物系统数据批**的 xUnit 契约（规格 §3.3 片 5 + 拍板 #5 + 审察 B5 的铁律）。
    ///
    /// <para><b>这组锁守的是「旗标必须有消费者」这条链</b>：`WorldHookRuntime.Handle` 只有在定义写了
    /// <c>special_handler = valheim_world_hook</c> 时才会被调到（`SkillSpecialHooks` 注册 → `WorldHookRuntime.Handle`
    /// 按 SoulId 分派）；而就算调到了，`HandleW17` 开头的早退闸还会把「只带新旗标」的定义直接 `return`。
    /// 所以「数据补 handler」+「宿主消费旗标」必须**同批落地**，缺任一半都是玩家侧零变化的静默失败
    /// （审察 B5 的失效模式本身）。本文件锁数据那一半，宿主那一半在 <c>CropPatchRulesTests</c> 的六旗标锁里。</para>
    ///
    /// <para><b>为什么读库而不是读 C#</b>：内置库 `data/skill_baseline_v4.json` 是运行时真源（506 条），
    /// 定义文本流（CSV → JSON）不会出现在任何 C# 字面量里，只有真读 JSON 才锁得住。</para>
    /// </summary>
    public sealed class CropPatchDataTests
    {
        private const string BulkPlantFlag = "dd_pending_w17_bulk_plant";
        private const string SimplePlantFlag = "dd_pending_w17_simple_plant";

        // ============================================================================================
        // 一、两条定义必须带上 handler（片 5 的第一半）
        // ============================================================================================

        [Theory]
        [InlineData("W17_A04a")]
        [InlineData("W17_A07a")]
        public void TwoPlantSkills_HaveWorldHookHandler(string skillId)
        {
            SkillDefV3 def = FindDef(skillId);
            Assert.Equal(SkillSpecialHandler.ValheimWorldHook, def.SpecialHandler);
            Assert.Equal("W17", def.WuhunId);
        }

        [Fact]
        public void TwoPlantSkills_StillCarryTheirPendingFlags()
        {
            // 旗标名一个字符都不许改：它是宿主 `TryConsumeFlag` 的字面量锚点（改名 = 双面静默失效）
            Assert.Contains(BulkPlantFlag, FlagsOf(FindDef("W17_A04a")));
            Assert.Contains(SimplePlantFlag, FlagsOf(FindDef("W17_A07a")));
        }

        // ============================================================================================
        // 二、跨层铁律：W17 世界里「handler=世界钩子」的每条旗标都必须被 HandleW17 消费
        // ============================================================================================

        [Fact]
        public void EveryW17WorldHookFlag_IsConsumedByHandleW17()
        {
            // 这条锁比「逐条点名」强：将来谁给 W17 加一条 handler=world_hook 的定义、却没在 HandleW17 里
            // 加 TryConsumeFlag，这里立刻红——不用等下一个人再想一遍 B5 那次漏。
            HashSet<string> consumed = ConsumedFlagsOfHandleW17();

            int checkedDefs = 0;
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.SpecialHandler != SkillSpecialHandler.ValheimWorldHook) continue;
                if (def.WuhunId != "W17") continue;
                checkedDefs++;

                List<string> flags = FlagsOf(def);
                for (int j = 0; j < flags.Count; j++)
                {
                    Assert.True(consumed.Contains(flags[j]),
                        def.SkillId + " 的旗标 '" + flags[j] + "' 不在 HandleW17 的 TryConsumeFlag 名单里 ⇒ 施放零效果");
                }
            }

            // 用例前提：W17 至少要有 4 条世界钩子定义（A02a/A03a/A04a/A07a），否则「全绿」是空跑
            Assert.True(checkedDefs >= 4, "W17 世界钩子定义只有 " + checkedDefs + " 条，扫不到应有面");
        }

        [Fact]
        public void HandleW17_ConsumesExactlyTheSixKnownFlags()
        {
            // 反向：名单不许悄悄多出第七条（多出来的旗标没有数据生产者 = 死代码键）
            var expected = new HashSet<string>(StringComparer.Ordinal)
            {
                "w17_ripen", "w17_harvest", "w17_seed", "w17_fertile", BulkPlantFlag, SimplePlantFlag
            };
            HashSet<string> consumed = ConsumedFlagsOfHandleW17();
            Assert.Equal(expected.Count, consumed.Count);
            foreach (string flag in expected) Assert.Contains(flag, consumed);
        }

        // ============================================================================================
        // 三、玩家看到的句子（desc_auto=true ⇒ display_desc 不显示，生成器才是玩家面）
        // ============================================================================================

        [Theory]
        [InlineData("W17_A04a", "种子")]
        [InlineData("W17_A07a", "耕地")]
        public void PlayerFacingDescription_TellsResult_NotRawFlagName(string skillId, string mustMention)
        {
            SkillDefV3 def = FindDef(skillId);
            Assert.True(def.DescAuto, "用例前提：这两条是 desc_auto=true ⇒ 玩家读的是生成串");

            string shown = SkillForgeDescription.Resolve(def);
            Assert.Contains(mustMention, shown);
            Assert.DoesNotContain("dd_pending", shown);      // 讲结果不讲实现
            Assert.DoesNotContain("设置标记", shown);
            Assert.DoesNotContain("未实装", shown);
            Assert.DoesNotContain("待机制", shown);
        }

        [Fact]
        public void DisplayDesc_NoLongerClaimsUnimplemented()
        {
            // 两条定义同时有手工文案（工坊/管理面显示）与生成串（玩家面），两处都不能再写「待机制」。
            for (int i = 0; i < 2; i++)
            {
                SkillDefV3 def = FindDef(i == 0 ? "W17_A04a" : "W17_A07a");
                Assert.False(string.IsNullOrEmpty(def.DisplayDesc));
                Assert.DoesNotContain("待机制", def.DisplayDesc);
                Assert.DoesNotContain("未实装", def.DisplayDesc);
                Assert.DoesNotContain(BulkPlantFlag, def.DisplayDesc);
                Assert.DoesNotContain(SimplePlantFlag, def.DisplayDesc);
            }
        }

        [Fact]
        public void FertileAuraDescription_NowMentionsB4Exemptions()
        {
            // A02a 的光环在 B4 后真的带「无视地区/耕地/间距」⇒ 文案必须跟上（否则玩家以为只是长得快）。
            string shown = SkillForgeDescription.Resolve(FindDef("W17_A02a"));
            Assert.Contains("生长光环", shown);
            Assert.Contains("屋顶", shown);
            Assert.Contains("贴墙藤", shown);
            Assert.DoesNotContain("待 B4", shown);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>从宿主源码里抽 `HandleW17` 实际消费的旗标集合（跨层锁的「消费者」一侧）。</summary>
        private static HashSet<string> ConsumedFlagsOfHandleW17()
        {
            string path = Path.Combine(RepoRoot(), "src", "WorldHookRuntime.cs");
            Assert.True(File.Exists(path), "找不到宿主源码：" + path);
            string source = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            string body = SourceLockKit.ExtractMethodBody(source, "private static bool HandleW17(");

            var found = new HashSet<string>(StringComparer.Ordinal);
            MatchCollection matches = Regex.Matches(body, "TryConsumeFlag\\(ctx\\.Soul,\\s*\"([A-Za-z0-9_]+)\"");
            for (int i = 0; i < matches.Count; i++) found.Add(matches[i].Groups[1].Value);
            return found;
        }

        private static List<string> FlagsOf(SkillDefV3 def)
        {
            var flags = new List<string>();
            if (def == null || def.Payloads == null) return flags;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 payload = def.Payloads[i];
                if (payload == null || payload.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                string flag;
                if (payload.Params != null && payload.Params.TryGetValue("flag", out flag) && !string.IsNullOrEmpty(flag))
                {
                    flags.Add(flag.Trim());
                }
            }
            return flags;
        }

        private static SkillDefV3 FindDef(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && defs[i].SkillId == skillId) return defs[i];
            }
            Assert.Fail("内置库里找不到定义：" + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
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
