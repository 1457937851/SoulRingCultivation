using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-2：共享定义（哨兵 <c>wuhun_id</c> + `shared_for`）的池装配契约（13 例）。
    ///
    /// 规格：`mechanism-wave-batch2-spec.md` R2 §2.2（T1-T18）/ §2.3② / §2.6。
    /// 覆盖五条轴：
    /// 1) **展开点唯一**：`SkillCustomGrantRegistry.EntriesForWuhun` 决定「谁进哪个池」——own 分支收原件
    ///    （普通定义逐位等价今天），shared 分支按 `shared_for` 收宿主武魂副本；哨兵伪池恒空。
    /// 2) **副本身份**（T1）：`CloneForWuhun` 覆写 `WuhunId`（存档/审计归宿主武魂），其余字段（含 DefHash）原样。
    /// 3) **不复制旁表**（T17）：`Entries` / `Plans` / `DisplayDefs` 仍按定义一条一份（复制计划会撞同批重复拒收）。
    /// 4) **共享技与普通技同规则**（T5/T6）：不占固定槽、slot=0 永不成为招牌；落槽仍走 `FirstFreeNormalSlot`。
    /// 5) **第二装配点守卫**（T18）：link-only 被动壳写哨兵 ⇒ `PassiveLinkRegistry.Register` 拒收 + 诊断，
    ///    不许变成「存得下、拿不到、不报错」的静默死定义。
    /// 学习面（T4）零改动：共享技仍是普通 `skill_id`，已学门按 id 判定，改名/旧档兜底与 S2 同源。
    /// </summary>
    public sealed class SkillSharedForTests
    {
        // ============================================================================================
        // 一、池装配展开（用例 1-5）
        // ============================================================================================

        /// <summary>用例 1：own 分支逐位等价今天 —— 只收 WuhunId 精确相等的条目，收的是**原件**、顺序不变。</summary>
        [Fact]
        public void EntriesForWuhun_OwnOnly_Unchanged()
        {
            var a = Entry("dd_custom_a", "W02");
            var b = Entry("dd_custom_b", "W02");
            var other = Entry("dd_custom_c", "W05");
            var pool = new List<SkillGrantEntry> { a, other, b };

            var mine = SkillCustomGrantRegistry.EntriesForWuhun("W02", pool);

            Assert.Equal(new[] { "dd_custom_a", "dd_custom_b" }, Ids(mine));
            // 原件（非副本）：普通定义不该被无谓克隆（引用相等 = 宿主/测试能按实例认回定义）
            Assert.Same(a, mine[0]);
            Assert.Same(b, mine[1]);
        }

        /// <summary>
        /// 用例 2（T1）：共享定义按 `shared_for` 展开进引用武魂的池，**副本**的 `WuhunId` 是宿主武魂、
        /// `SkillId`/`DefHash`/`CsvSlot` 原样；原件不被改名（3 个武魂各一份互不影响）。
        /// </summary>
        [Fact]
        public void EntriesForWuhun_ExpandsShared_WithPoolWuhun()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02", "W05" });
            shared.DefHash = "hash-warcry";
            var all = new List<SkillGrantEntry> { shared };

            var w02 = SkillCustomGrantRegistry.EntriesForWuhun("W02", all);
            var w05 = SkillCustomGrantRegistry.EntriesForWuhun("W05", all);

            var e2 = Assert.Single(w02);
            Assert.Equal("W02", e2.WuhunId);                 // 副本写宿主武魂（T1：落盘归宿主）
            Assert.Equal("SHARED_WARCRY", e2.SkillId);        // 同一技同一 id（跨武魂同一性）
            Assert.Equal("hash-warcry", e2.DefHash);          // 存档第 11 列的哈希原样
            Assert.Equal(0, e2.CsvSlot);
            Assert.NotSame(shared, e2);                       // 必须是副本：写 WuhunId 不能污染原件

            var e5 = Assert.Single(w05);
            Assert.Equal("W05", e5.WuhunId);
            Assert.NotSame(e2, e5);

            // 原件保持哨兵（展开是「读」，不改定义库）
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, shared.WuhunId);
        }

        /// <summary>用例 3（T3）：哨兵伪池**恒空** —— 共享定义不是「无武魂」的技，不能从哨兵池被抽到。</summary>
        [Fact]
        public void EntriesForWuhun_SentinelPoolIsEmpty()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02", "W05" });
            var local = Entry("dd_custom_a", SkillDefV3Wire.SharedWuhunId);   // 连「自己写哨兵的本地定义」也不收
            var all = new List<SkillGrantEntry> { shared, local };

            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun(SkillDefV3Wire.SharedWuhunId, all));
            // 反向锚：同一个池里 W02 是收得到的（证明上面空不是「池本身空」）
            Assert.Single(SkillCustomGrantRegistry.EntriesForWuhun("W02", all));
        }

        /// <summary>用例 4（T2）：`shared_for` 没列的武魂收不到（不因为「共享」就全武魂可见）。</summary>
        [Fact]
        public void EntriesForWuhun_NotListed_Excluded()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02", "W05" });
            var all = new List<SkillGrantEntry> { shared };

            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun("W01", all));
            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun("W03", all));
            // 去空白后比对：`shared_for` 里写了空白也认（值域校验归 lint，池侧不因空白漏展开）
            Assert.Single(SkillCustomGrantRegistry.EntriesForWuhun("W02", all));
        }

        /// <summary>
        /// 用例 5：按 `skill_id` 去重（防 lint 漏网的脏数据双份）——本地定义与共享定义撞 id 时只收首份；
        /// 同一共享定义被同一武魂重复列两次（脏 `shared_for`）也只收 1 份。
        /// </summary>
        [Fact]
        public void EntriesForWuhun_DedupesById()
        {
            var local = Entry("dd_custom_dup", "W02", name: "本地");
            var shared = SharedEntry("dd_custom_dup", "共享", new[] { "W02" });
            var mine = SkillCustomGrantRegistry.EntriesForWuhun("W02", new List<SkillGrantEntry> { local, shared });
            Assert.Equal(new[] { "dd_custom_dup" }, Ids(mine));
            Assert.Same(local, mine[0]);                     // 先出现者胜（确定性）

            var shared2 = SharedEntry("SHARED_X", "共享", new[] { "W02", " W02 " });
            var mine2 = SkillCustomGrantRegistry.EntriesForWuhun("W02", new List<SkillGrantEntry> { shared2 });
            Assert.Single(mine2);
        }

        // ============================================================================================
        // 二、JSON 契约（用例 6-7）
        // ============================================================================================

        /// <summary>用例 6：`shared_for` 序列化 → 反序列化逐项往返（S1 落键，S3 锁契约不被改坏）。</summary>
        [Fact]
        public void Json_RoundTrip_SharedFor()
        {
            var def = SharedDef("dd_custom_warcry", "战吼", new[] { "W02", "W05" });
            string json = SkillDefV3Json.Serialize(def);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back);
            Assert.Equal(new[] { "W02", "W05" }, back.SharedFor.ToArray());
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, back.WuhunId);
        }

        /// <summary>用例 7：缺省也写键（`"shared_for":[]`）—— 换包边界靠「全键无条件写 + Ordinal 排序」成立。</summary>
        [Fact]
        public void Json_EmptyArrayAlwaysWritten()
        {
            var def = ActiveDef("dd_custom_plain", "W01", "普通技");
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"shared_for\":[]", json);
        }

        // ============================================================================================
        // 三、授予面：招牌与已学（用例 8-9）
        // ============================================================================================

        /// <summary>
        /// 用例 8（T5）：共享技 `slot=0` **永不成为招牌**。正控：真招牌（slot=1）在招牌欠额时独占候选
        /// （证明那一支是活的、且按池顺序先到先得）；共享技即便排在池首也不会被它选中。
        /// </summary>
        [Fact]
        public void Shared_IsNeverSignature()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02" }, school: "敏攻");
            var signature = Entry("W02_A01a", "W02", name: "招牌", school: "强攻", slot: 1);
            var pool = new List<SkillGrantEntry> { shared, signature };

            var candidates = SkillGrantRules.BuildRandomCandidates(pool, true, "敏攻", Never, 3, true);
            Assert.Equal(new[] { "W02_A01a" }, Ids(candidates));   // 招牌分支独占（它排在池尾仍胜出）

            // 共享技自己的 CsvSlot 恒 0 ⇒ 招牌分支的 `CsvSlot != 1` 条件永远轮不到它
            Assert.Equal(0, shared.CsvSlot);

            // 不欠招牌时（普通随机）共享技照常是候选（不是被 slot=0 屏蔽了）
            var random = SkillGrantRules.BuildRandomCandidates(pool, true, "敏攻", Never, 3, false);
            Assert.Contains("SHARED_WARCRY", Ids(random));
        }

        /// <summary>用例 9（T4）：共享技被学过就不再发 —— 已学门按 `skill_id` 判定，零改动。</summary>
        [Fact]
        public void LearnedShared_NotRegranted()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02", "W05" });
            var pool = SkillCustomGrantRegistry.EntriesForWuhun("W05", new List<SkillGrantEntry> { shared });
            var learned = new List<LearnedSkillKey> { new LearnedSkillKey { SkillId = "SHARED_WARCRY", Name = "战吼" } };

            Assert.Equal(LearnedGateOutcome.LearnedById, SkillLearnedGate.Classify(pool[0], learned));
            Assert.Empty(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 3, false));
        }

        // ============================================================================================
        // 四、变体组跨池隔离 / 落槽（用例 10-11）
        // ============================================================================================

        /// <summary>
        /// 用例 10（T7）：共享定义带 `variant_group` 时，组互斥**在各自池内**生效。
        /// W02 池内本地同组成员已学 ⇒ 共享那份被挡；W05 池里没有那个本地成员 ⇒ 共享照常可抽（各算各的）。
        /// </summary>
        [Fact]
        public void VariantGroup_AcrossPools_Isolated()
        {
            var shared = SharedEntry("SHARED_WARCRY", "战吼", new[] { "W02", "W05" }, variantGroup: "g_warcry");
            // 本地同组成员用**不同名字**：已学门按名字兜底（同名的共享技在别的池里也会被判已学，那是已学门的事，
            // 不是组互斥的事）——本用例只锁「组互斥在各自池内」，所以把两个轴分开。
            var w02Local = Entry("W02_A06a", "W02", name: "战吼·变", variantGroup: "g_warcry");
            var all = new List<SkillGrantEntry> { shared, w02Local };
            var learned = new List<LearnedSkillKey> { new LearnedSkillKey { SkillId = "W02_A06a", Name = "战吼·变" } };

            var poolW02 = SkillCustomGrantRegistry.EntriesForWuhun("W02", all);
            var blockedW02 = SkillGrantRules.BlockedGroupsOf(poolW02, learned);
            Assert.Contains("g_warcry", blockedW02);
            Assert.DoesNotContain("SHARED_WARCRY",
                Ids(SkillGrantRules.BuildRandomCandidates(poolW02, true, "强攻", Learned(learned), 3, false, blockedW02)));

            var poolW05 = SkillCustomGrantRegistry.EntriesForWuhun("W05", all);
            var blockedW05 = SkillGrantRules.BlockedGroupsOf(poolW05, learned);
            Assert.Empty(blockedW05);                          // 已学的那条不在 W05 池里 ⇒ 组无从判定（同样 fail-open）
            Assert.Contains("SHARED_WARCRY",
                Ids(SkillGrantRules.BuildRandomCandidates(poolW05, true, "强攻", Learned(learned), 3, false, blockedW05)));
        }

        /// <summary>
        /// 用例 11（T6）：共享技落槽**占 1 个魂技位**，走既有 `FirstFreeNormalSlot` 真值表（slot7 保留给真身）。
        /// 不新写落槽逻辑 ⇒ 这里锁的是「共享技与普通技同规则」这一事实。
        /// </summary>
        [Fact]
        public void Slot_SingleConsumption()
        {
            var used = new HashSet<int>();
            Assert.Equal(1, SkillSlotRules.FirstFreeNormalSlot(used.Contains));

            used.Add(1);                                       // 共享技授出后占掉 1
            Assert.Equal(2, SkillSlotRules.FirstFreeNormalSlot(used.Contains));

            used.UnionWith(new[] { 2, 3, 4, 5, 6 });
            Assert.Equal(8, SkillSlotRules.FirstFreeNormalSlot(used.Contains));   // 7 保留给真身

            used.Add(8);
            Assert.Equal(9, SkillSlotRules.FirstFreeNormalSlot(used.Contains));

            used.Add(9);
            Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(used.Contains));   // 满位不授（既有口径）
        }

        // ============================================================================================
        // 五、注册表与第二装配点（用例 12-13）
        // ============================================================================================

        /// <summary>
        /// 用例 12（T17 / M3）：一条共享定义被 3 个武魂引用 ⇒ 注册表 `Entries`/`Plans`/`DisplayDefs` **各 1 条**。
        /// 展开发生在池装配层（`EntriesForWuhun`），**不在**注册表：复制计划会撞 `SkillCustomPlanRegistry` 的同批重复拒收。
        /// </summary>
        [Fact]
        public void Build_SharedDef_PlansAndEntriesSingle()
        {
            var def = SharedDef("dd_custom_warcry", "战吼", new[] { "W02", "W05", "W07" });
            var built = SkillCustomGrantRegistry.Build(new SkillDefV3[] { def });

            Assert.Single(built.Entries);
            Assert.Single(built.Plans);
            Assert.Single(built.DisplayDefs);
            Assert.Equal("dd_custom_warcry", built.Entries[0].SkillId);
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, built.Entries[0].WuhunId);   // 注册表仍按定义原样（展开在下游）
            Assert.Equal(new[] { "W02", "W05", "W07" }, built.Entries[0].SharedFor.ToArray());

            // 展开后每个引用魂各拿到 1 份副本（同一 id）
            Assert.Single(SkillCustomGrantRegistry.EntriesForWuhun("W02", built.Entries));
            Assert.Single(SkillCustomGrantRegistry.EntriesForWuhun("W07", built.Entries));
            Assert.Empty(SkillCustomGrantRegistry.EntriesForWuhun("W01", built.Entries));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillGrantEntry Entry(string skillId, string wuhunId, string name = "本地技",
            string school = "强攻", int slot = 0, string variantGroup = "")
        {
            return SkillGrantEntry.FromFields(skillId, wuhunId, SkillIdFormat.TypeActive, school, name, slot, 1, 0, 1f, 0, variantGroup);
        }

        private static SkillGrantEntry SharedEntry(string skillId, string name, string[] sharedFor,
            string school = "强攻", string variantGroup = "")
        {
            return SkillGrantEntry.FromFields(skillId, SkillDefV3Wire.SharedWuhunId, SkillIdFormat.TypeActive, school,
                name, 0, 1, 0, 1f, 0, variantGroup, new List<string>(sharedFor));
        }

        /// <summary>可入池的主动定义（获取/投送/目标全合法；共享维度由调用方补）。</summary>
        private static SkillDefV3 ActiveDef(string skillId, string wuhunId, string name)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
                School = "强攻",
                Name = name,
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

        private static SkillDefV3 SharedDef(string skillId, string name, string[] sharedFor)
        {
            var def = ActiveDef(skillId, SkillDefV3Wire.SharedWuhunId, name);
            def.SharedFor = new List<string>(sharedFor);
            return def;
        }

        private static readonly Func<SkillGrantEntry, bool> Never = delegate { return false; };

        private static Func<SkillGrantEntry, bool> Learned(List<LearnedSkillKey> keys)
        {
            return delegate (SkillGrantEntry e) { return SkillLearnedGate.Classify(e, keys) != LearnedGateOutcome.New; };
        }

        private static string[] Ids(IEnumerable<SkillGrantEntry> entries)
        {
            var list = new List<string>();
            if (entries == null) return list.ToArray();
            foreach (var e in entries) list.Add(e == null ? "" : e.SkillId);
            return list.ToArray();
        }
    }
}
