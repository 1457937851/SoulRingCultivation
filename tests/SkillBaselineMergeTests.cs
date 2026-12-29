using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 全面工坊化 · 波 0 · S2：内置基库 + 用户库合并层用例 B1–B8（规格 full-forge-wave0-spec.md §3.3 / §9.1 B 组）。
    ///
    /// 断言面全部是**行为**（纯 Core，无宿主类型）：
    /// · 内置在前（B1）、同名用户胜且计数（B2）、原位替换保序（B3）、零内置时逐位等价（B4/B5）；
    /// · Enabled=false 仍进合并结果、跳过是 Build 的事（B6，语义分层）；
    /// · 内置共享定义按 shared_for 展开进各引用武魂池（B7，合成夹具；波 0 无真实共享数据）；
    /// · **顺序铁律的行为面**（B8）：快照只滤用户库，内置永不被快照抹掉 —— 本条同时是变异 M1 的承重证据：
    ///   它不只算常量，而是**按 `SkillSystem.LoadCustomDefinitions` 源码里的真实先后顺序重放一遍**，
    ///   所以把过滤挪到合并之后时，本用例会当场红（消息描述「内置被整批抹掉」的后果）。
    ///
    /// B8 是规格 §9.1 B 组 7 条之外追加的第 8 条，理由：规格 §9.3 M1（快照过滤挪到 Merge 之后）的期望红里
    /// 写了「内置整批被滤」，而 G2 只是源码行号断言——行号锁能防误改，但**说不清后果**。B8 把后果写成可执行断言
    /// （报告已显式登记 +1）。
    /// </summary>
    public sealed class SkillBaselineMergeTests
    {
        // ---------- B1：内置在前，用户在后 ----------

        [Fact]
        public void Merge_BuiltinThenUser_BothPresent()
        {
            var builtin = new List<SkillDefV3> { Def("CUST_B1"), Def("CUST_B2") };
            var user = new List<SkillDefV3> { Def("CUST_U1") };

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(builtin, user, out overridden);

            Assert.Equal(new[] { "CUST_B1", "CUST_B2", "CUST_U1" }, Ids(merged));
            Assert.Equal(0, overridden);
            // 零同名时逐位搬运同一批引用（合并层不做克隆，两侧入库前已是深拷贝）
            Assert.Same(builtin[0], merged[0]);
            Assert.Same(builtin[1], merged[1]);
            Assert.Same(user[0], merged[2]);
        }

        // ---------- B2：同名用户胜 + overridden 计数 ----------

        [Fact]
        public void Merge_SameId_UserWins_CountsOverridden()
        {
            var builtinWinner = Def("CUST_SAME", "内置版");
            var builtin = new List<SkillDefV3> { Def("CUST_A"), builtinWinner };
            var userWinner = Def("CUST_SAME", "用户版");

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(builtin, new List<SkillDefV3> { userWinner }, out overridden);

            Assert.Equal(1, overridden);
            Assert.Equal(2, merged.Count);                       // 合并 = 替换，不是并集（不能出现两份同 id）
            Assert.Same(userWinner, merged[1]);                  // 用户胜
            Assert.Equal("用户版", merged[1].Name);
            Assert.DoesNotContain(builtinWinner, merged);        // 内置原件被原位换掉（Build 的 first-wins 若在起作用会留内置）
        }

        // ---------- B3：原位替换保序 ----------

        [Fact]
        public void Merge_SameId_UserWins_OrderStable()
        {
            var builtin = new List<SkillDefV3> { Def("CUST_X"), Def("CUST_Y"), Def("CUST_Z") };
            var userY = Def("CUST_Y", "用户Y");

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(builtin, new List<SkillDefV3> { userY }, out overridden);

            Assert.Equal(new[] { "CUST_X", "CUST_Y", "CUST_Z" }, Ids(merged));   // 顺序不变（原位，不是先删后加）
            Assert.Same(userY, merged[1]);
            Assert.Same(builtin[0], merged[0]);
            Assert.Same(builtin[2], merged[2]);
        }

        // ---------- B4：零内置（null）时逐位等价 + 用户库内重复不在这里吞 ----------

        [Fact]
        public void Merge_UserOnly_Unchanged()
        {
            var u1 = Def("CUST_D1");
            var u2 = Def("CUST_D2");
            var u1Again = Def("CUST_D1", "用户重复第二份");
            var user = new List<SkillDefV3> { u1, u2, u1Again };

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(null, user, out overridden);

            // 「逐位等价」= 条数、顺序、引用全同：合并层不得去重/排序/克隆（重复 id 的判据归 Build 的 seenIds）
            Assert.Equal(3, merged.Count);
            Assert.Same(u1, merged[0]);
            Assert.Same(u2, merged[1]);
            Assert.Same(u1Again, merged[2]);
            Assert.Equal(0, overridden);
            Assert.NotSame(user, merged);   // 返回新列表：调用方后续排序不得影响入参
        }

        // ---------- B5：空占位（空列表）⇒ 输出 == 输入 ----------

        [Fact]
        public void Merge_EmptyBuiltin_EqualsUser()
        {
            var user = new List<SkillDefV3> { Def("CUST_E1"), Def("CUST_E2") };

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(new List<SkillDefV3>(), user, out overridden);

            // 波 0 的**实际形态**（`{"skills":[],"version":1}` ⇒ LoadAll 返回空表）：用户库逐位原样
            Assert.Equal(Ids(user), Ids(merged));
            Assert.Equal(0, overridden);
            Assert.Same(user[0], merged[0]);
            Assert.Same(user[1], merged[1]);
        }

        // ---------- B6：Enabled=false 仍进合并结果，跳过是 Build 的事 ----------

        [Fact]
        public void Merge_DisabledKept_PoolSkips()
        {
            var disabledBuiltin = Def("CUST_OFF_BUILTIN");
            disabledBuiltin.Enabled = false;
            var enabledUser = Def("CUST_ON_USER");

            int overridden;
            List<SkillDefV3> merged = SkillBaselineMerge.Merge(
                new List<SkillDefV3> { disabledBuiltin }, new List<SkillDefV3> { enabledUser }, out overridden);

            // 语义分层：合并层不判 enabled（否则「用户覆盖后启用」这种组合会被静默吞掉）
            Assert.Equal(2, merged.Count);
            Assert.Contains(merged, d => d.SkillId == "CUST_OFF_BUILTIN");

            // 真正的跳过发生在入池门（Build 静默跳过 disabled，不算坏件）
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(merged);
            Assert.Single(built.Entries);
            Assert.Equal("CUST_ON_USER", built.Entries[0].SkillId);
            Assert.Empty(built.Diagnostics);
        }

        // ---------- B7：内置共享定义按 shared_for 展开进各引用武魂池（合成夹具） ----------

        [Fact]
        public void EntriesForWuhun_SharedBuiltin_ExpandsEachReferrer()
        {
            // 波 0 无真实共享数据（迁移单才补 shared_for），按规格 §9.1 B7 用合成夹具：
            // 一条哨兵 wuhun_id=shared 的定义，引用 W02/W05 两个武魂。
            var shared = SkillGrantEntry.FromFields(
                "CUST_SHARED_1", SkillDefV3Wire.SharedWuhunId, "active", "强攻", "共享技",
                0, 1, 0, 1f, 0, "", new List<string> { "W02", "W05" });
            var pool = new List<SkillGrantEntry> { shared };

            List<SkillGrantEntry> w02 = SkillCustomGrantRegistry.EntriesForWuhun("W02", pool);
            Assert.Single(w02);
            Assert.Equal("CUST_SHARED_1", w02[0].SkillId);
            Assert.Equal("W02", w02[0].WuhunId);          // T1：副本的 WuhunId 被覆写成引用武魂
            Assert.NotSame(shared, w02[0]);               // 每个引用武魂各得一份副本

            List<SkillGrantEntry> w05 = SkillCustomGrantRegistry.EntriesForWuhun("W05", pool);
            Assert.Single(w05);
            Assert.Equal("W05", w05[0].WuhunId);
            Assert.NotSame(w02[0], w05[0]);

            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun("W03", pool));                    // 未引用者不得
            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun(SkillDefV3Wire.SharedWuhunId, pool)); // 哨兵伪池恒空
        }

        // ---------- B8（追加）：快照只滤用户库，内置永不被快照抹掉（变异 M1 的行为面） ----------

        [Fact]
        public void Merge_SnapshotFiltersUserOnly_BuiltinNeverFiltered()
        {
            var builtin = new List<SkillDefV3> { Def("CUST_BUILTIN_1") };
            var user = new List<SkillDefV3> { Def("CUST_USER_1") };
            // 模拟联机态服务器注册表快照：**只含用户投稿 id**，恒不含内置 id（规格 §7.1：内置不进注册表）
            var snapshot = new HashSet<string>(StringComparer.Ordinal) { "CUST_USER_1" };

            // ① 语义面：正确顺序（先滤用户库、再与内置合并）⇒ 内置存活；反证（合并后再滤）⇒ 内置被抹掉。
            int overridden;
            List<SkillDefV3> correct = SkillBaselineMerge.Merge(
                builtin,
                SkillRegistryPlayRules.FilterDefsBySnapshot(user, snapshot),
                out overridden);
            Assert.Equal(new[] { "CUST_BUILTIN_1", "CUST_USER_1" }, Ids(correct));
            Assert.Equal(0, overridden);

            List<SkillDefV3> wrongOrder = SkillRegistryPlayRules.FilterDefsBySnapshot(
                SkillBaselineMerge.Merge(builtin, user, out overridden), snapshot);
            Assert.Equal(new[] { "CUST_USER_1" }, Ids(wrongOrder));
            Assert.DoesNotContain(wrongOrder, d => d.SkillId == "CUST_BUILTIN_1");

            // 单机（快照 null = 本地库权威）：两层都在，用户作品不受影响
            List<SkillDefV3> singlePlayer = SkillBaselineMerge.Merge(
                builtin,
                SkillRegistryPlayRules.FilterDefsBySnapshot(user, null),
                out overridden);
            Assert.Equal(new[] { "CUST_BUILTIN_1", "CUST_USER_1" }, Ids(singlePlayer));

            // ② 宿主真实顺序重放（变异 M1 的承重断言）：从 `SkillSystem.LoadCustomDefinitions` 体里读出
            //    「快照过滤」与「合并」的先后，按它们**实际出现的顺序**在 Core 上重演一遍。
            //    过滤先 ⇒ 内置存活；合并先 ⇒ 内置被快照整批抹掉（联机时 122 条内置技全没，单机却正常）。
            string host = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"))).Replace("\r\n", "\n");
            string body = SourceLockKit.ExtractMethodBody(host, "private static SkillCustomRegistryResult LoadCustomDefinitions(");
            int filterAt = body.IndexOf("FilterDefsBySnapshot(", StringComparison.Ordinal);
            int mergeAt = body.IndexOf("SkillBaselineMerge.Merge(", StringComparison.Ordinal);
            Assert.True(filterAt >= 0, "LoadCustomDefinitions 体内找不到快照过滤调用");
            Assert.True(mergeAt >= 0, "LoadCustomDefinitions 体内找不到合并调用");

            List<SkillDefV3> replayed;
            if (filterAt < mergeAt)
            {
                replayed = SkillBaselineMerge.Merge(
                    builtin, SkillRegistryPlayRules.FilterDefsBySnapshot(user, snapshot), out overridden);
            }
            else
            {
                // 宿主把顺序写反了：这里就是要它红，消息说明后果而不是只报下标。
                replayed = SkillRegistryPlayRules.FilterDefsBySnapshot(
                    SkillBaselineMerge.Merge(builtin, user, out overridden), snapshot);
            }
            Assert.Equal(new[] { "CUST_BUILTIN_1", "CUST_USER_1" }, Ids(replayed));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>最小合法主动定义（与 <c>SkillGrantFromRingTests.BuildDef</c> 同形，保证能过 Build 的入池门）。</summary>
        private static SkillDefV3 Def(string skillId, string name = null, string wuhunId = "W01")
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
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

        private static string[] Ids(IReadOnlyList<SkillDefV3> defs)
        {
            var ids = new string[defs.Count];
            for (int i = 0; i < defs.Count; i++) ids[i] = defs[i] == null ? "(null)" : defs[i].SkillId;
            return ids;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
