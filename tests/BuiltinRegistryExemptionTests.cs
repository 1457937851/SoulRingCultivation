using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // lbag-I：内置库技能被「服务器注册表闸」误判为自定义的修复 —— 判别面 + 宿主接线源码锁。
    //
    // 缺陷（端内实测）：内置定义（如 W04_A01a 突刺）施放恒报 lastFailureRaw=RegistryMissing，
    // 而 dd_skilldef id=W04_A01a found=1 src=builtin 证明定义确实在库。根因链：
    //   ① 加载期把「内置库 + 用户库」合并后的**全部** id 塞进 s_customSkillIds（SkillSystem.LoadCustomDefinitions）；
    //   ② 施放前的注册表闸用 IsCustomGrantSkill(skill) 判「是否自定义」；
    //   ③ 世界注册表快照 custom_skills.json **恒不含内置 id**（刻意设计，见 FilterDefsBySnapshot 上方口径）；
    //   ④ ⇒ 任何带自定义技能的世界里，内置整库被判 RegistryMissing（单机正常、一联机全废）。
    //
    // 修法：加载期另建「内置来源集合」（内置库 id **减去**用户库 id）+ 闸门改判
    // `SkillRegistryPlayRules.RequiresRegistry(looksCustom, fromBuiltin)`（Core 单源；宿主禁裸布尔组合）。
    //
    // 本文件三组：
    //   一、Core 真值表（RequiresRegistry 四组全组合 + 与 IsPlayable 的组合语义 = 缺陷复现靶）；
    //   二、内置来源集合（BuiltinSourceIds 的减法口径 = 「用户覆盖内置 ⇒ 来源判用户」）；
    //   三、宿主接线源码锁（闸门调 Core 判据 / 施放路径不新增深拷贝 / 加载期与 s_customSkillIds 同批清填 /
    //       内置库只取一次）。
    // 为什么必须用源码锁：tests 只 ProjectReference Core（宿主引 Unity，测试项目加载不了）⇒
    // 「加载期何时填集合、闸门读哪个集合」的行为面测不到，只能钉源码（本仓既有先例：
    // SkillBaselineWiringLockTests / PlayerBudgetRulesTests.CastGateWiredInvariant）。
    // ============================================================================================
    public sealed class BuiltinRegistryExemptionTests
    {
        // ---------- 一、Core 真值表 ----------

        [Theory]
        [InlineData(false, false, false)]   // 官方基线技：既非自定义、也非内置来源 ⇒ 不查注册表
        [InlineData(false, true, false)]    // 理论上不可达（内置来源必然也在自定义集合里），口径按「不查」收口
        [InlineData(true, false, true)]     // 用户自定义：必须查注册表（快照外 ⇒ 硬拒）
        [InlineData(true, true, false)]     // 内置来源：自定义但**豁免**（缺陷修复靶）
        public void RequiresRegistry_TruthTable(bool looksCustom, bool fromBuiltin, bool expected)
        {
            Assert.Equal(expected, SkillRegistryPlayRules.RequiresRegistry(looksCustom, fromBuiltin));
        }

        [Fact]
        public void RequiresRegistry_BuiltinSource_SkipsSnapshotCheck()
        {
            // 复现靶：快照里只有用户投稿 id、没有内置 id（这是世界注册表文件的真实形态，刻意设计）。
            var snapshot = new HashSet<string>(StringComparer.Ordinal) { "USER_ONLY" };

            // 内置定义：内置也进 s_customSkillIds（looksCustom=true），但来源判内置 ⇒ 不查快照 ⇒ 能放。
            Assert.False(SkillRegistryPlayRules.RequiresRegistry(true, true));
            // 直证「若不豁免会怎样」：IsPlayable 对快照外的 id 恒为假（本片不动它的语义）。
            Assert.False(SkillRegistryPlayRules.IsPlayable("W04_A01a", snapshot));

            // 用户自定义（含「用户覆盖内置」那一条）：照旧受闸。
            Assert.True(SkillRegistryPlayRules.RequiresRegistry(true, false));
            Assert.False(SkillRegistryPlayRules.IsPlayable("USER_ONLY_2", snapshot));
        }

        // ---------- 二、内置来源集合：减法口径 ----------

        [Fact]
        public void BuiltinSourceIds_SubtractsUserOverrides_KeepsUncoveredBuiltin()
        {
            var builtin = new List<SkillDefV3>
            {
                Def("W04_A01a"),   // 内置独有 ⇒ 豁免
                Def("B_UNCOVERED"),// 内置独有 ⇒ 豁免
                Def("B_OVERRIDDEN"),// 用户同名覆盖 ⇒ 来源判用户，**不得**进集合
            };
            var user = new List<SkillDefV3>
            {
                Def("B_OVERRIDDEN"),
                Def("USER_ONLY"),  // 用户独有 ⇒ 与内置集合无关
            };

            HashSet<string> ids = SkillRegistryPlayRules.BuiltinSourceIds(builtin, user);

            Assert.Contains("W04_A01a", ids);
            Assert.Contains("B_UNCOVERED", ids);
            Assert.DoesNotContain("B_OVERRIDDEN", ids);   // ← 本片最关键的一条：覆盖后必须继续受注册表闸约束
            Assert.DoesNotContain("USER_ONLY", ids);
            Assert.Equal(2, ids.Count);
            Assert.Equal(StringComparer.Ordinal, ids.Comparer);
        }

        [Fact]
        public void BuiltinSourceIds_NullAndBlankTolerated()
        {
            // 空 id / null 元素一律跳过（与 Build 的 seenIds 同口径：空 id 不参与任何同名判定）。
            var builtin = new List<SkillDefV3> { null, Def(""), Def("B1") };
            var user = new List<SkillDefV3> { null, Def(""), Def("  ") };

            HashSet<string> ids = SkillRegistryPlayRules.BuiltinSourceIds(builtin, user);
            Assert.Single(ids);
            Assert.Contains("B1", ids);

            // 空库/null（内置库文件缺失回落空库的形态）不得炸，也不得凭空造出豁免面。
            Assert.Empty(SkillRegistryPlayRules.BuiltinSourceIds(null, null));
            Assert.Empty(SkillRegistryPlayRules.BuiltinSourceIds(null, new List<SkillDefV3> { Def("A") }));
            Assert.Empty(SkillRegistryPlayRules.BuiltinSourceIds(new List<SkillDefV3>(), null));
        }

        [Fact]
        public void BuiltinSourceIds_ReturnsFreshSet_DoesNotTouchInputs()
        {
            var builtin = new List<SkillDefV3> { Def("A") };
            var user = new List<SkillDefV3> { Def("B") };

            HashSet<string> first = SkillRegistryPlayRules.BuiltinSourceIds(builtin, user);
            HashSet<string> second = SkillRegistryPlayRules.BuiltinSourceIds(builtin, user);

            // 返回新集合（不是共享静态）：调用方 Clear/UnionWith 不互相污染——宿主正是 Clear 后 UnionWith。
            Assert.NotSame(first, second);
            first.Clear();
            Assert.Single(SkillRegistryPlayRules.BuiltinSourceIds(builtin, user));
            // 入参不被改写（Merge 侧同口径：只读搬运引用）。
            Assert.Single(builtin);
            Assert.Single(user);
        }

        // ---------- 三、宿主接线源码锁 ----------

        [Fact]
        public void Lock_CastGate_RequiresRegistryAndBuiltinSource()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(
                host, "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");

            // ① 闸门条件必须是一个调用 Core 单源判据的表达式，两个入参 = 自定义判据 + 内置来源判据。
            Assert.Contains(
                "SkillRegistryPlayRules.RequiresRegistry(IsCustomGrantSkill(skill), IsBuiltinSkillId(skill.SkillId))",
                body);

            // ② 快照判定仍必须在，且必须被 RequiresRegistry 守卫包着（守卫写在判定后面 = 豁免失效）。
            int guardAt = body.IndexOf("SkillRegistryPlayRules.RequiresRegistry(", StringComparison.Ordinal);
            int playableAt = body.IndexOf("SkillRegistryPlayRules.IsPlayable(skill.SkillId, registrySnapshot)", StringComparison.Ordinal);
            Assert.True(guardAt >= 0, "施放闸缺 RequiresRegistry 守卫（内置豁免失效 ⇒ RegistryMissing 回归）");
            Assert.True(playableAt > guardAt, "世界注册表判定必须在 RequiresRegistry 守卫之内");
            Assert.Contains("SkillCastFailure.RegistryMissing", body);

            // ③ 施放路径禁 FindWithSource / 直调 LoadAll：两者都是整库深拷贝（P7 挂账热点），
            //    闸门按次调用等于每放一个技能就把内置 300+ 条定义反序列化一遍。
            Assert.DoesNotContain("FindWithSource", body);
            Assert.DoesNotContain("SkillBaselineLibrary.LoadAll()", body);
        }

        [Fact]
        public void Lock_BuiltinIdSet_SameBatchAsCustomIds_SingleLoadAll()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // 字段：与 s_customSkillIds 同型（Ordinal 集合），禁止第二套比较器口径。
            Assert.Contains(
                "private static readonly HashSet<string> s_builtinSkillIds = new HashSet<string>(StringComparer.Ordinal);",
                host);

            string body = SourceLockKit.ExtractMethodBody(
                host, "private static SkillCustomRegistryResult LoadCustomDefinitions(");

            // ④ 正常分支：两个 Clear 必须在同一方法体内，且内置集合的填充紧跟 s_customSkillIds 的填充（同批刷新）。
            int customClearAt = body.IndexOf("s_customSkillIds.Clear();", StringComparison.Ordinal);
            int builtinClearAt = body.IndexOf("s_builtinSkillIds.Clear();", StringComparison.Ordinal);
            Assert.True(customClearAt >= 0, "加载期缺 s_customSkillIds.Clear()（既有口径）");
            Assert.True(builtinClearAt > customClearAt, "内置来源集合必须与 s_customSkillIds 同批 Clear");
            int customFillAt = body.IndexOf("s_customSkillIds.Add(e.SkillId);", StringComparison.Ordinal);
            int builtinFillAt = body.IndexOf(
                "s_builtinSkillIds.UnionWith(SkillRegistryPlayRules.BuiltinSourceIds(builtinDefs, userDefs));",
                StringComparison.Ordinal);
            Assert.True(builtinFillAt > customFillAt, "内置来源集合必须在 s_customSkillIds 填充之后同点填充");

            // ⑤ 三处清场一个都不能少：空库分支（O-2）/ 正常分支 / 异常回落分支。
            Assert.Equal(3, CountOf(body, "s_builtinSkillIds.Clear();"));

            // ⑥ 内置库只取一次：同一份深拷贝既喂合并层、又算来源集合（禁为集合二次 LoadAll）。
            Assert.Equal(1, CountOf(body, "SkillBaselineLibrary.LoadAll()"));
            Assert.Contains("var builtinDefs = SkillBaselineLibrary.LoadAll();", body);
            Assert.Contains("SkillBaselineMerge.Merge(builtinDefs, userDefs, out overriddenBuiltin)", body);
        }

        [Fact]
        public void Lock_IsBuiltinSkillId_PureSetLookup()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(host, "private static bool IsBuiltinSkillId(string skillId)");

            // 薄封装只查集合：来源裁决在 Core（BuiltinSourceIds），这里再拼判据 = 第二套判据。
            Assert.Contains("s_builtinSkillIds.Contains(skillId)", body);
            Assert.DoesNotContain("FindWithSource", body);
            Assert.DoesNotContain("LoadAll", body);
            Assert.DoesNotContain("LooksCustom", body);
            Assert.DoesNotContain("SkillRegistryPlayRules", body);

            // 闸门之外不得有第二处消费点：全文件 `IsBuiltinSkillId(` = 定义 1 处 + 施放注册表闸 1 处
            //   + B3 授予池只读视图 `IsCustom = !IsBuiltinSkillId(e.SkillId)` 1 处（spec §6.4 逐字口径）。
            // [规格同步 · 2026-12-23 成长路线B3] 2 → 3：新增调用点在 `GrantPoolViewOf` 体内（只读展示用 IsCustom），
            //   判据仍只走本方法这一个单源（BuiltinSourceIds），未新开第二套比较；断言同时钉住它就在视图方法体内。
            Assert.Equal(3, CountOf(host, "IsBuiltinSkillId("));
            string viewBody = SourceLockKit.ExtractMethodBody(
                host, "public static bool GrantPoolViewOf(string wuhunId, out List<GrantPoolViewEntry> view)");
            Assert.Contains("!IsBuiltinSkillId(e.SkillId)", viewBody);
        }

        // ---------- 本地 helper（与 SkillBaselineWiringLockTests 同口径） ----------

        private static SkillDefV3 Def(string skillId)
        {
            return new SkillDefV3 { SkillId = skillId };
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
