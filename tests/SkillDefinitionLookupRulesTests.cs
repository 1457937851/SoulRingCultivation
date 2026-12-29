using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 全面工坊化 · 波 0 · S2：统一定义回查的**纯规则**用例 D1–D4（规格 full-forge-wave0-spec.md §4.3 / §9.1 D 组）。
    ///
    /// D1–D3 锁「用户胜」优先级（分叉 D2）：用户命中即用户、用户缺席回落内置、两边都空给 null；
    /// D4 锁归一化查表**委派单源**：行为上「大写库 id + 小写查询键」能命中，源码上不得出现第二份
    /// Trim/ToLowerInvariant 实现（否则归一化等价关系会在两处漂移，且行为用例可能因夹具同大小写而假绿）。
    ///
    /// 宿主包装 `SkillDefinitionLookup`（引 BepInEx/Unity）不在本文件断言范围（tests 只引用 Core），
    /// 其接线由源码锁 G7 覆盖。
    /// </summary>
    public sealed class SkillDefinitionLookupRulesTests
    {
        // ---------- D1：用户胜 ----------

        [Fact]
        public void Lookup_UserWins()
        {
            var user = Def("CUST_LOOKUP_1", "用户版");
            var builtin = Def("CUST_LOOKUP_1", "内置版");

            SkillDefV3 picked = SkillDefinitionLookupRules.Prefer(user, builtin);

            Assert.Same(user, picked);
            Assert.Equal("用户版", picked.Name);
        }

        // ---------- D2：用户缺席回落内置 ----------

        [Fact]
        public void Lookup_UserNull_FallsBackBuiltin()
        {
            var builtin = Def("CUST_LOOKUP_2", "内置版");

            SkillDefV3 picked = SkillDefinitionLookupRules.Prefer(null, builtin);

            Assert.Same(builtin, picked);
            Assert.Equal("内置版", picked.Name);
        }

        // ---------- D3：两边都空给 null（且来源标记不冒充内置） ----------

        [Fact]
        public void Lookup_BothNull_ReturnsNull()
        {
            Assert.Null(SkillDefinitionLookupRules.Prefer(null, null));

            bool fromBuiltin;
            Assert.Null(SkillDefinitionLookupRules.Prefer(null, null, out fromBuiltin));
            Assert.False(fromBuiltin, "两边都没有定义时不该被标成「来自内置」（GM 展示会误报来源）");
        }

        // ---------- D4：归一化形能命中内置，且委派 ProbeFormatRules（不写第二份） ----------

        [Fact]
        public void Lookup_Normalized_FindsBuiltin()
        {
            // 库内保留原大小写（与 CSV/自定义定义同口径），查询键取归一小写 —— 两侧不同形才算真测到归一化
            var defs = new List<SkillDefV3> { Def("CUST_B_Case"), Def("CUST_B_Other") };

            SkillDefV3 hit = SkillDefinitionLookupRules.FindByNormalized(defs, "cust_b_case");
            Assert.NotNull(hit);
            Assert.Equal("CUST_B_Case", hit.SkillId);

            // 首尾空白同样归一（账本写入侧 Key.NormalizeSkill = Trim + ToLowerInvariant）
            Assert.Same(defs[0], SkillDefinitionLookupRules.FindByNormalized(defs, "  CUST_B_CASE  "));

            // 未命中不得误报（空查询键/空表/null 表均返回 null）
            Assert.Null(SkillDefinitionLookupRules.FindByNormalized(defs, "cust_b_missing"));
            Assert.Null(SkillDefinitionLookupRules.FindByNormalized(defs, ""));
            Assert.Null(SkillDefinitionLookupRules.FindByNormalized(new List<SkillDefV3>(), "cust_b_case"));
            Assert.Null(SkillDefinitionLookupRules.FindByNormalized(null, "cust_b_case"));

            // 源码面：匹配判据必须委派单源（ProbeFormatRules），且本文件不得自带第二份归一化实现。
            string code = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillDefinitionLookupRules.cs")));
            Assert.Equal(1, CountOf(code, "ProbeFormatRules.IndexOfSkillIdNormalized("));
            Assert.DoesNotContain("ToLowerInvariant", code);
            Assert.DoesNotContain(".Trim(", code);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 Def(string skillId, string name = null)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = name ?? ("名_" + skillId),
                DescAuto = true,
                Enabled = true,
                AcquireMode = SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = 0,
                Weight = 1f,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
