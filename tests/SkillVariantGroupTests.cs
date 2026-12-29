using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-1：变体组（`variant_group`）同组互斥 —— 授予判据的 xUnit 契约（13 例）。
    ///
    /// 规格：`mechanism-wave-batch2-spec.md` R2 §1.2（T1-T13）/ §1.3③ / §1.6。
    /// 覆盖四条轴：
    /// 1) **组占用派生经已学门**（B1 修法）：`BlockedGroupsOf` 走 `SkillLearnedGate.Classify`，
    ///    改名保名（id 不同、名字相同）与旧档无 id 两种情形都必须占组；纯 id 回查会漏（用例 2 的判别点）。
    /// 2) **四处扫描同源**：三层回退（系别 → 同类型 → 任意）+ 招牌分支全部走同一个 `Selectable`（用例 4/5）。
    /// 3) **计划内组累积**：必定技不受组互斥但占组，同组招牌在补发计划内被挡（用例 7/8）。
    /// 4) **零基线变化**：`blockedGroups == null` 时逐位等价旧行为（用例 6），组空/集合空恒不拦（用例 1）。
    /// 组身份只认字段，**不认 id 形态**（用例 9/10 的夹具与 id 形态故意错位：这是 R2 审察 m5 的判别面）。
    /// </summary>
    public sealed class SkillVariantGroupTests
    {
        private static readonly List<string> EmptyIds = new List<string>();

        // ============================================================================================
        // 一、单源谓词与派生（用例 1-3）
        // ============================================================================================

        /// <summary>用例 1：空组 / null 集合 / 空集合 / 不交集集合一律不拦（505 基线全短路的根）。</summary>
        [Fact]
        public void InBlockedGroup_EmptyOrNull_Noop()
        {
            Assert.False(SkillGrantRules.InBlockedGroup(null, new HashSet<string> { "w01_slash" }));

            var noGroup = Entry("W01_A02a", "无组技", "");
            // 空组 ≠ 任意组：集合里即便混进空串也不得把「不分组」条目拦掉
            Assert.False(SkillGrantRules.InBlockedGroup(noGroup, new HashSet<string> { "" }));
            Assert.False(SkillGrantRules.InBlockedGroup(noGroup, new HashSet<string> { "w01_slash" }));

            var member = Entry("W01_A01b", "斩·变", "w01_slash");
            Assert.False(SkillGrantRules.InBlockedGroup(member, null));                 // null = 旧调用口径
            Assert.False(SkillGrantRules.InBlockedGroup(member, new HashSet<string>())); // 空集合
            Assert.False(SkillGrantRules.InBlockedGroup(member, new HashSet<string> { "other" }));
            Assert.True(SkillGrantRules.InBlockedGroup(member, new HashSet<string> { "w01_slash" }));
        }

        /// <summary>
        /// 用例 2（B1 核心例）：组占用派生必须走已学门的同一判据 `SkillLearnedGate.Classify`。
        /// 两子场景都必须占组：(a) 改名保名（池条目 id 与已学键 id 不同、名字相同）；
        /// (b) 旧档无 id（已学键 `SkillId` 为空只有名字）。
        /// 判别点：夹具里**没有**任何池条目 id 等于已学键 id ⇒ 任何「按 skill_id 回查池条目」的实现都会返回空集合。
        /// </summary>
        [Fact]
        public void BlockedGroupsOf_UsesLearnedGate()
        {
            var renamed = Entry("dd_custom_slash_a", "剑气斩", "w01_slash");   // 定义改名保名后的池条目
            var sibling = Entry("W01_A01b", "剑气斩·变", "w01_slash");
            var pool = new List<SkillGrantEntry> { renamed, sibling };

            // (a) 旧存档只记了旧 id（W01_A01a）与新名字；池里只有改名后的 dd_custom_slash_a
            var learnedByOldId = new List<LearnedSkillKey> { Key("W01_A01a", "剑气斩") };
            Assert.DoesNotContain(pool, e => string.Equals(e.SkillId, "W01_A01a", StringComparison.Ordinal));
            Assert.Equal(LearnedGateOutcome.LearnedByNameDifferentId,
                SkillLearnedGate.Classify(renamed, learnedByOldId));
            Assert.Equal(new[] { "w01_slash" }, ToArray(SkillGrantRules.BlockedGroupsOf(pool, learnedByOldId)));

            // (b) 更旧的存档连 id 都没写（SkillId 空、只有名字）
            var learnedByNameOnly = new List<LearnedSkillKey> { Key("", "剑气斩") };
            Assert.Equal(LearnedGateOutcome.LearnedByName,
                SkillLearnedGate.Classify(renamed, learnedByNameOnly));
            Assert.Equal(new[] { "w01_slash" }, ToArray(SkillGrantRules.BlockedGroupsOf(pool, learnedByNameOnly)));

            // 反证：已学键改成完全不同的名字/ id ⇒ 组不被占（不是「有组就算占」）
            var unrelated = new List<LearnedSkillKey> { Key("W01_Z99", "毫不相干") };
            Assert.Empty(SkillGrantRules.BlockedGroupsOf(pool, unrelated));
        }

        /// <summary>
        /// 用例 3（T8）：定义已被删除（id 不在池）⇒ 组无从判定 ⇒ fail-open（允许再抽），且**不伪造**成已学。
        /// </summary>
        [Fact]
        public void BlockedGroupsOf_UnknownLearnedId_FailOpen()
        {
            var a = Entry("W01_A01a", "斩·原", "w01_slash", school: "强攻");
            var b = Entry("W01_A01b", "斩·变", "w01_slash", school: "强攻");
            var pool = new List<SkillGrantEntry> { a, b };

            var deleted = new List<LearnedSkillKey> { Key("DELETED_DD_SKILL", "已删的技") };
            var blocked = SkillGrantRules.BlockedGroupsOf(pool, deleted);
            Assert.Empty(blocked);

            // fail-open 的实际后果：同组兄弟照常可抽（不伪造成「已学」，也不硬挡）
            var candidates = SkillGrantRules.BuildRandomCandidates(
                pool, true, "强攻", Learned(deleted), 3, false, blocked);
            Assert.Equal(new[] { "W01_A01a", "W01_A01b" }, Ids(candidates));

            // 入参边界：池 / 已学键缺失 ⇒ 空集合（不得抛）
            Assert.Empty(SkillGrantRules.BlockedGroupsOf(null, deleted));
            Assert.Empty(SkillGrantRules.BlockedGroupsOf(pool, null));
        }

        // ============================================================================================
        // 二、四处扫描（用例 4-6）
        // ============================================================================================

        /// <summary>
        /// 用例 4（T3）：三层回退全部生效 —— 组内兄弟即使换了系别，也不得在任一兜底层被捡回来。
        /// 三层分别指：①系别命中；②同类型兜底（忽略系别）；③任意类型兜底。
        /// 每层都给一个「前一层必空」的池，让该层真正跑起来，逐层断言。
        /// </summary>
        [Fact]
        public void RandomCandidates_ThreeTiers_AllFiltered()
        {
            var a = Entry("W01_A01a", "斩·原", "w01_slash", school: "强攻", slot: 1);
            var b = Entry("W01_A01b", "斩·变", "w01_slash", school: "敏攻", slot: 1); // 同组不同系别（T3 前提）
            var learned = new List<LearnedSkillKey> { Key("W01_A01a", "斩·原") };
            var blocked = SkillGrantRules.BlockedGroupsOf(new List<SkillGrantEntry> { a, b }, learned);
            Assert.Equal(new[] { "w01_slash" }, ToArray(blocked));

            // ① 第一层（系别命中）：对照组证明 B 本来会被抽到；带组后只剩无组的 C1
            var c1 = Entry("W01_A03a", "无组敏攻", "", school: "敏攻", slot: 2);
            var pool1 = new List<SkillGrantEntry> { a, b, c1 };
            Assert.Equal(new[] { "W01_A01b", "W01_A03a" }, Ids(SkillGrantRules.BuildRandomCandidates(
                pool1, true, "敏攻", Learned(learned), 3, false, null)));
            Assert.Equal(new[] { "W01_A03a" }, Ids(SkillGrantRules.BuildRandomCandidates(
                pool1, true, "敏攻", Learned(learned), 3, false, blocked)));

            // ② 第二层（同类型兜底）：第一层被组清空后，第二层忽略系别也不得捡回 B
            var c2 = Entry("W01_A04a", "无组控制", "", school: "控制", slot: 2);
            var pool2 = new List<SkillGrantEntry> { a, b, c2 };
            Assert.Equal(new[] { "W01_A04a" }, Ids(SkillGrantRules.BuildRandomCandidates(
                pool2, true, "敏攻", Learned(learned), 3, false, blocked)));

            // ③ 第三层（任意类型兜底）：前两层全空，第三层也不得捡回 B（只剩无组被动）
            var passive = Entry("W01_P01", "无组被动", "", type: "passive", school: "", slot: 0);
            var pool3 = new List<SkillGrantEntry> { a, b, passive };
            Assert.Equal(new[] { "W01_P01" }, Ids(SkillGrantRules.BuildRandomCandidates(
                pool3, true, "敏攻", Learned(learned), 3, false, blocked)));
        }

        /// <summary>
        /// 用例 5（T4）：招牌分支也吃组互斥 —— 招牌名额仍欠时不得发同组的 slot1 兄弟（招牌不是互斥豁免证）。
        /// 对照组（不传组集合）证明招牌分支本来会发 B。
        /// </summary>
        [Fact]
        public void RandomCandidates_Signature_SkipsSibling()
        {
            var a = Entry("W01_A01a", "斩·原", "w01_slash", school: "强攻", slot: 1);
            var b = Entry("W01_A01b", "斩·变", "w01_slash", school: "敏攻", slot: 1);
            var pool = new List<SkillGrantEntry> { a, b };
            var learned = new List<LearnedSkillKey> { Key("W01_A01a", "斩·原") };
            var blocked = SkillGrantRules.BlockedGroupsOf(pool, learned);

            // 对照组：招牌名额仍欠 ⇒ 招牌分支清空候选并塞入 B（旧口径）
            Assert.Equal(new[] { "W01_A01b" }, Ids(SkillGrantRules.BuildRandomCandidates(
                pool, true, "强攻", Learned(learned), 3, true, null)));
            // 带组：招牌分支同样被挡 ⇒ 无候选（不是「先发招牌再判组」）
            Assert.Empty(SkillGrantRules.BuildRandomCandidates(
                pool, true, "强攻", Learned(learned), 3, true, blocked));
        }

        /// <summary>
        /// 用例 6（T10）：`blockedGroups == null` / 空集 / 不交集集合 ⇒ 候选序列逐位等价（带组数据也不缩条）。
        /// </summary>
        [Fact]
        public void RandomCandidates_NullBlocked_BitIdentical()
        {
            var baselineActive = Entry("W01_A01", "基线主动", "", wuhun: "W01", type: "active", school: "强攻", slot: 1);
            var groupedA = Entry("dd_custom_a", "自定义甲", "grp", school: "强攻", slot: 2);
            var groupedB = Entry("dd_custom_b", "自定义乙", "grp", school: "强攻", slot: 3);
            var pool = new List<SkillGrantEntry> { baselineActive, groupedA, groupedB };
            var learned = new List<LearnedSkillKey>();

            var reference = Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 5, false));
            Assert.Equal(new[] { "W01_A01", "dd_custom_a", "dd_custom_b" }, reference); // 三层第一层就命中三条，带组数据也不该少
            Assert.Equal(reference, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 5, false, null)));
            Assert.Equal(reference, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 5, false, new HashSet<string>())));
            Assert.Equal(reference, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 5, false, new HashSet<string> { "other" })));
        }

        // ============================================================================================
        // 三、补发计划（用例 7-8）
        // 2026-12-08 现状注记：D1 补发已下线（洗练终态 = 普通武魂技能 0 条），PlanRerollSupplement
        // 当前无生产调用方（片 4 路径 A：规则载体保留、只撤分派调用）。本节用例测的是
        // 「载体一旦接回任何入口必须仍然成立」的组互斥规则，不是线上路径（类头机制描述同理适用于授予链）。
        // ============================================================================================

        /// <summary>
        /// 用例 7（T6）：计划内组累积 —— 必定技先收（它占组），同组招牌在计划内不再收；无组招牌照常补。
        /// 对照组（不传组集合）证明旧口径会同时收下同组两条。
        /// </summary>
        [Fact]
        public void PlanReroll_SameGroup_FixedThenSignature_Deduped()
        {
            var fixedMember = Entry("W01_F01", "必定·斩", "w01_slash", school: "强攻", slot: 0, fixedRing: 2);
            var groupedSignature = Entry("W01_A01a", "招牌·斩", "w01_slash", school: "强攻", slot: 1);
            var freeSignature = Entry("W01_A02a", "招牌·无组", "", school: "强攻", slot: 1);
            var pool = new List<SkillGrantEntry> { fixedMember, groupedSignature, freeSignature };
            var fixedIds = new List<string> { "W01_F01" };

            // 带组：必定技先进计划并占组 ⇒ 同组招牌被挡，改补无组的那条
            var plan = SkillGrantRules.PlanRerollSupplement(
                pool, 3, 9, null, EmptyIds, fixedIds, null, null, new HashSet<string>());
            Assert.Equal(new[] { "W01_F01", "W01_A02a" }, Ids(plan));

            // 对照：不传组集合（旧调用口径）⇒ 同组两条同时进计划（今天的缺陷形态）
            var legacy = SkillGrantRules.PlanRerollSupplement(pool, 3, 9, null, EmptyIds, fixedIds);
            Assert.Equal(new[] { "W01_F01", "W01_A01a" }, Ids(legacy));
        }

        /// <summary>
        /// 用例 8（T5）：必定技**不**受组互斥 —— 即使它所在的组已被占，到环照常直授。
        /// </summary>
        [Fact]
        public void PlanReroll_FixedMember_NotGroupFiltered()
        {
            var learnedMember = Entry("W01_A01a", "斩·已学", "w01_slash", school: "强攻", slot: 0);
            var fixedMember = Entry("W01_F01", "必定·斩", "w01_slash", school: "强攻", slot: 0, fixedRing: 2);
            var pool = new List<SkillGrantEntry> { learnedMember, fixedMember };
            var learned = new List<LearnedSkillKey> { Key("W01_A01a", "斩·已学") };
            var blocked = SkillGrantRules.BlockedGroupsOf(pool, learned);
            Assert.Equal(new[] { "w01_slash" }, ToArray(blocked));   // 组确实已被占（前置条件）

            var plan = SkillGrantRules.PlanRerollSupplement(
                pool, 3, 9, Learned(learned), EmptyIds, new List<string> { "W01_F01" }, null, null, blocked);
            Assert.Equal(new[] { "W01_F01" }, Ids(plan));
        }

        // ============================================================================================
        // 四、组身份只有一套（用例 9-10）与 JSON（用例 11-12）、端到端（用例 13）
        // ============================================================================================

        /// <summary>
        /// 用例 9：两组互不干扰，且组身份只认 `VariantGroup` 字段、**不认 id 形态**。
        /// 夹具刻意让字段与 id 前缀错位（同前缀分属两组）⇒ 任何「按 id 去尾字母推组」的实现都会给出不同序列。
        /// </summary>
        [Fact]
        public void TwoGroups_Independent()
        {
            var a = Entry("W01_A01a", "月·原", "moon", school: "强攻");
            var b = Entry("W01_A01b", "日·变", "sun", school: "强攻");   // 与 a 同 id 前缀，但属另一组
            var c = Entry("W01_A02a", "月·二", "moon", school: "强攻");
            var d = Entry("W01_A02b", "日·二", "sun", school: "强攻");
            var pool = new List<SkillGrantEntry> { a, b, c, d };
            var learned = new List<LearnedSkillKey> { Key("W01_A01a", "月·原") };

            var blocked = SkillGrantRules.BlockedGroupsOf(pool, learned);
            Assert.Equal(new[] { "moon" }, ToArray(blocked));   // 只占 moon；sun 不受牵连

            var candidates = SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", Learned(learned), 3, false, blocked);
            Assert.Equal(new[] { "W01_A01b", "W01_A02b" }, Ids(candidates));
        }

        /// <summary>
        /// 用例 10（T9）：同名组跨武魂互不影响 —— 组占用在**池内**比较，A 武魂的已学不得锁 W02 池。
        /// 夹具让两池的同名组成员共享 id 前缀 ⇒ 「按已学 id 推组」的实现会把 W02 池也挡掉（判别点）。
        /// </summary>
        [Fact]
        public void SameGroupName_DifferentPool_NoCrosstalk()
        {
            var w01a = Entry("dd_slash_a", "剑气斩", "slash", wuhun: "W01", school: "强攻");
            var w01b = Entry("dd_slash_b", "剑气斩·变", "slash", wuhun: "W01", school: "强攻");
            var w02c = Entry("dd_slash_c", "劈砍", "slash", wuhun: "W02", school: "强攻");
            var w02d = Entry("dd_slash_d", "劈砍·变", "slash", wuhun: "W02", school: "强攻");
            var w01Pool = new List<SkillGrantEntry> { w01a, w01b };
            var w02Pool = new List<SkillGrantEntry> { w02c, w02d };
            var learned = new List<LearnedSkillKey> { Key("dd_slash_a", "剑气斩") };

            Assert.Equal(new[] { "slash" }, ToArray(SkillGrantRules.BlockedGroupsOf(w01Pool, learned)));
            // 同一份已学键对 W02 池派生：组名虽同为 slash，但占用必须为空（跨魂不串）
            Assert.Empty(SkillGrantRules.BlockedGroupsOf(w02Pool, learned));
            var w02Candidates = SkillGrantRules.BuildRandomCandidates(
                w02Pool, true, "强攻", Learned(learned), 3, false, SkillGrantRules.BlockedGroupsOf(w02Pool, learned));
            Assert.Equal(new[] { "dd_slash_c", "dd_slash_d" }, Ids(w02Candidates));
        }

        /// <summary>用例 11：`variant_group` JSON 往返逐字（键进序列化 ⇒ 参与定义哈希）。</summary>
        [Fact]
        public void Json_RoundTrip_VariantGroup()
        {
            var def = new SkillDefV3
            {
                SkillId = "dd_custom_slash_a",
                WuhunId = "W01",
                Name = "剑气斩",
                VariantGroup = "w01_slash"
            };
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"variant_group\":\"w01_slash\"", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal("w01_slash", back.VariantGroup);
            Assert.Equal(SkillDefV3Hash.ComputeSha256(def), SkillDefV3Hash.ComputeSha256(back));
        }

        /// <summary>用例 12：缺省也写键（空串），且键序在 `type` 之后（`TopLevelFieldNames` 单源）。</summary>
        [Fact]
        public void Json_KeyAlwaysWritten()
        {
            string json = SkillDefV3Json.Serialize(new SkillDefV3());
            Assert.Contains("\"variant_group\":\"\"", json);

            var names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int idxType = IndexOf(names, "type");
            int idxGroup = IndexOf(names, "variant_group");
            int idxVfx = IndexOf(names, "vfx_color");
            Assert.True(idxType >= 0 && idxGroup >= 0 && idxVfx >= 0);
            Assert.True(idxType < idxGroup && idxGroup < idxVfx, "variant_group 键序必须在 type 与 vfx_color 之间");
        }

        /// <summary>
        /// 用例 13（T13）：改名保名的端到端 —— 两轮「`BlockedGroupsOf` → `BuildRandomCandidates`」，
        /// 旧存档（旧 id + 原名）与改名后的定义逐字对不上 id，但同组兄弟仍必须被挡。
        /// </summary>
        [Fact]
        public void RenamedIdSameName_StillBlocksSibling()
        {
            var renamed = Entry("dd_custom_slash_a", "剑气斩", "w01_slash", school: "强攻", slot: 1);
            var sibling = Entry("W01_A01b", "剑气斩·变", "w01_slash", school: "敏攻", slot: 1);
            var free = Entry("W01_A05a", "无关技", "", school: "强攻", slot: 2);
            var pool = new List<SkillGrantEntry> { renamed, sibling, free };
            // 旧档：改名前的 id + 原名（定义侧早已改成 dd_custom_slash_a）
            var learned = new List<LearnedSkillKey> { Key("W01_A01a", "剑气斩") };

            for (int round = 0; round < 2; round++)
            {
                var blocked = SkillGrantRules.BlockedGroupsOf(pool, learned);
                Assert.Contains("w01_slash", blocked);
                var candidates = SkillGrantRules.BuildRandomCandidates(pool, true, "敏攻", Learned(learned), 3, false, blocked);
                Assert.DoesNotContain("W01_A01b", Ids(candidates));
                if (round == 0) Assert.Contains("W01_A05a", Ids(candidates));
                // 第二轮：把本轮会授出去的无关技记成已学，重跑同一条链（模拟下一次吸环）
                learned.Add(Key("W01_A05a", "无关技"));
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillGrantEntry Entry(string skillId, string name, string variantGroup, string wuhun = "W01",
            string type = "active", string school = "强攻", int slot = 0, int fixedRing = 0, int minRing = 1)
        {
            return SkillGrantEntry.FromFields(skillId, wuhun, type, school, name, slot, minRing, fixedRing, 1f, 0, variantGroup);
        }

        private static LearnedSkillKey Key(string skillId, string name)
        {
            return new LearnedSkillKey { SkillId = skillId, Name = name };
        }

        /// <summary>宿主 <c>IsLearnedEntry</c> 的同构视图（同一判据 SkillLearnedGate.Classify，不带诊断）。</summary>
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

        private static string[] ToArray(ICollection<string> set)
        {
            var list = new List<string>(set);
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        private static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }
}
