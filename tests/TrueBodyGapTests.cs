using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 单4「真身逻辑缺口」回归锁（spec: skill-realignment §1.5-8 / §5）：
    ///   1) EnsureTrueBody 判据真值表（环数 &lt;7 / =7 / &gt;7、已有真身、MaxSlots&lt;7、满位 9 不补）；
    ///   2) 迁移（MigrateSlot7）与读档自愈（SkillSystem.EnsureTrueBody）**同一个** Core 判据函数（单源源码锁）；
    ///   3) 换位 slot7 守卫：状态机 0-based 索引 6 全拒（真行为断言）+ SkillSystem.SwapSlots 服务端守卫源码锁；
    ///   4) Order 修正：迁移补授不再写 Order=0（行为断言）+ 读档自愈订正 Order=0 的源码锁。
    /// 宿主层（SkillSystem.cs 依赖 UnityEngine）无法被 net8 xUnit 直接引用，只能源码锁 —— 与本仓既有做法一致。
    /// </summary>
    // SkillSlotRules.ConfiguredMaxSlots / SkillSlotSwapState.SlotCount 是共享静态，与其余读 MaxSlots 的类串行
    [Collection("StaticRuntimeState")]
    public sealed class TrueBodyGapTests
    {
        // ---------- 1) EnsureTrueBody 真值表 ----------

        [Fact]
        public void ShouldEnsureTrueBody_RingsBelowSeventh_NoGrant()
        {
            // 未达第 7 环：真身属于「还没到时候」，不是缺口
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(6, 9, false, 6));
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(0, 9, false, 0));
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(5, 9, false, 5));
        }

        [Fact]
        public void ShouldEnsureTrueBody_SeventhRing_NoTrueBody_Grants()
        {
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(7, 9, false, 6));
            // 实测口径：7 环时正常已有 6 条普通技能（slot7 空着等真身）
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(7, 9, false, 0));
        }

        [Fact]
        public void ShouldEnsureTrueBody_EighthNinthRing_AlsoGrants_SelfHealIsNotTiedToExactRing()
        {
            // 与 ShouldGrantTrueBody（==7 的授予时点闸）不同：自愈判据是 >=7，第 8/9 环发现丢了也补
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(8, 9, false, 7));
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(9, 9, false, 8));
            Assert.False(SkillSlotRules.ShouldGrantTrueBody(8, false), "授予时点闸仍是 ==7，两者不混");
        }

        [Fact]
        public void ShouldEnsureTrueBody_AlreadyHasTrueBody_NoGrant()
        {
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(7, 9, true, 6));
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(9, 9, true, 8));
        }

        [Fact]
        public void ShouldEnsureTrueBody_MaxSlotsBelowSeven_NoGrant()
        {
            // M8-17：MaxSlots<7 时真身位超出有效槽位域（吸收闸也挡住第 7 环），自愈同样不补
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(9, 6, false, 5));
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(7, 1, false, 0));
            // 边界：MaxSlots 恰为 7 → 第 7 位仍在域内，可补
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(7, 7, false, 6));
        }

        [Fact]
        public void ShouldEnsureTrueBody_FullSlots_NoGrant_D3DebtNotFixed()
        {
            // D3 拍板（记债不修）：满位不挤占玩家已学技能，宁可缺真身
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(7, 9, false, 9));
            Assert.False(SkillSlotRules.ShouldEnsureTrueBody(9, 9, false, 9));
            // 差一格（8/9）仍补
            Assert.True(SkillSlotRules.ShouldEnsureTrueBody(9, 9, false, 8));
        }

        // ---------- 2) Order 单源（NextOrder） ----------

        [Fact]
        public void NextOrder_IsMaxPlusOne()
        {
            Assert.Equal(1, SkillSlotRules.NextOrder(null));
            Assert.Equal(1, SkillSlotRules.NextOrder(new List<int>()));
            Assert.Equal(1, SkillSlotRules.NextOrder(new List<int> { 0 }));
            Assert.Equal(1, SkillSlotRules.NextOrder(new List<int> { 0, 0, 0 }));
            Assert.Equal(8, SkillSlotRules.NextOrder(new List<int> { 1, 2, 3, 5, 7 }));
            Assert.Equal(4, SkillSlotRules.NextOrder(new List<int> { 3, 1, 2 }));
        }

        [Fact]
        public void MigrateSlot7_GrantedTrueBody_HasNonZeroOrder_MaxPlusOne()
        {
            // 单4 §1.5-8 行为断言：迁移补授的真身绝不能再是 Order=0（那会渲染成悬停标题「魂技0」）
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 7; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i, i));

            var result = SkillSlotRules.MigrateSlot7(skills, 7, "W01");

            var tb = Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.Equal(8, tb.Order);          // 入参序号 1..7 的 max+1
            Assert.NotEqual(0, tb.Order);
            // 被摘到 8 位的普通技能各自保号，不与被摘前的槽位混淆
            Assert.Equal(7, Assert.Single(result.Skills, s => s.Name == "技能7").Order);
        }

        [Fact]
        public void MigrateSlot7_AllZeroOrders_GrantedTrueBody_OrderIsOne()
        {
            // 老档 Order 全 0：补授真身序号退回口径起点 1（不再是 0）
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 6; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i, 0));

            var result = SkillSlotRules.MigrateSlot7(skills, 7, "W01");

            var tb = Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.Equal(1, tb.Order);
        }

        [Fact]
        public void MigrateSlot7_FullNineNine_StillGrants_MigrationBehaviorPreserved()
        {
            // 迁移分支行为保持：9/9 满位档仍是「退还 slot7 普通技能 + 补授真身」（与既有
            // SkillSlotRulesTests.MigrateSlot7_FullNineNine_RefundsSlot7NormalSkill_AndGrantsTrueBody 同口径，
            // 这里补锁「共用 ShouldEnsureTrueBody 后仍成立」这一事实）
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 9; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i, i));

            var result = SkillSlotRules.MigrateSlot7(skills, 9, "W01");

            Assert.True(result.Refunded);
            Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType && s.Slot == SkillSlotRules.TrueBodySlot);
            Assert.Equal(10, Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType).Order);
        }

        // ---------- 2b) 真身年限回退（单4 回炉：RingYear 回退连带） ----------

        [Fact]
        public void RingYearFallbackOrder_TrueBody_AlwaysSeventhRing()
        {
            // 真身恒由第 7 环授予：Order 记成什么（迁移补授的 max+1）都不看，只回退第 7 环
            Assert.Equal(SkillSlotRules.TrueBodySlot, SkillSlotRules.RingYearFallbackOrder(SkillSlotRules.TrueBodyType, 8, 7));
            Assert.Equal(SkillSlotRules.TrueBodySlot, SkillSlotRules.RingYearFallbackOrder(SkillSlotRules.TrueBodyType, 9, 7));
            Assert.Equal(SkillSlotRules.TrueBodySlot, SkillSlotRules.RingYearFallbackOrder(SkillSlotRules.TrueBodyType, 10, 7));
            Assert.Equal(SkillSlotRules.TrueBodySlot, SkillSlotRules.RingYearFallbackOrder(SkillSlotRules.TrueBodyType, 0, 7));
            // 坏存档：Slot 不在 7 也照样回退第 7 环（不信任被改坏的槽位）
            Assert.Equal(SkillSlotRules.TrueBodySlot, SkillSlotRules.RingYearFallbackOrder(SkillSlotRules.TrueBodyType, 3, 5));
        }

        [Fact]
        public void RingYearFallbackOrder_NormalSkill_OrderFirstThenSlot()
        {
            // 普通技能回退口径不变（0.99 既有行为）：Order>0 用 Order，旧档无 Order 退 Slot
            Assert.Equal(3, SkillSlotRules.RingYearFallbackOrder("active", 3, 9));
            Assert.Equal(9, SkillSlotRules.RingYearFallbackOrder("active", 0, 9));
            Assert.Equal(1, SkillSlotRules.RingYearFallbackOrder("passive", 1, 1));
            Assert.Equal(0, SkillSlotRules.RingYearFallbackOrder("active", 0, 0));   // 什么都缺 → 未关联魂环
            // Type 空/null 不得误判成真身（Ordinal 严判）
            Assert.Equal(4, SkillSlotRules.RingYearFallbackOrder("", 4, 2));
            Assert.Equal(4, SkillSlotRules.RingYearFallbackOrder(null, 4, 2));
        }

        [Fact]
        public void MigrateSlot7_EightRingArchive_TrueBodyYearIsSeventhRing()
        {
            // 8 环迁移档：真身 Order = 8 条旧技的 max+1 = 9（按 Order 回退会索引到第 9 环——8 环档只有 8 项 → 越界得 0）
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 8; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i, i));

            var result = SkillSlotRules.MigrateSlot7(skills, 8, "W01");
            var tb = Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.Equal(9, tb.Order);

            Assert.Equal(7, SkillSlotRules.RingYearFallbackOrder(tb.Type, tb.Order, tb.Slot));
            Assert.Equal(50000, ResolveYear(EightRingYears, tb.Type, tb.Order, tb.Slot));
            // 变异自证：旧回退（Order/Slot 减一）给不出第 7 环年份
            Assert.NotEqual(50000, YearAtIndex(EightRingYears, (tb.Order > 0 ? tb.Order : tb.Slot) - 1));
        }

        [Fact]
        public void MigrateSlot7_NineRingArchive_TrueBodyYearIsSeventhRing()
        {
            // 9 环迁移档：真身 Order = 10；读档归一可能把它改成首个空闲序号 9——两种都要回退第 7 环
            var skills = new List<SkillRefRecord>();
            for (int i = 1; i <= 9; i++) skills.Add(Skill("W01_A" + i.ToString("00"), "技能" + i, "active", i, i));

            var result = SkillSlotRules.MigrateSlot7(skills, 9, "W01");
            var tb = Assert.Single(result.Skills, s => s.Type == SkillSlotRules.TrueBodyType);
            Assert.Equal(10, tb.Order);

            Assert.Equal(50000, ResolveYear(NineRingYears, tb.Type, tb.Order, tb.Slot));   // 迁移直出 Order=10
            Assert.Equal(50000, ResolveYear(NineRingYears, tb.Type, 9, tb.Slot));          // 读档归一后 Order=9
            Assert.Equal(50000, ResolveYear(NineRingYears, tb.Type, 8, tb.Slot));          // 极端：Order 撞到第 8
            // 变异自证：旧回退（Order 减一）会取到第 8/9 环年份
            Assert.NotEqual(50000, YearAtIndex(NineRingYears, 9 - 1));
            Assert.NotEqual(50000, YearAtIndex(NineRingYears, 10 - 1));
        }

        [Fact]
        public void EffectiveRingYear_Fallback_IsCoreSingleSource()
        {
            // 宿主层只转调 Core，禁另写一份回退算式（旧写法：Order＞0 ? Order : Slot 减一）
            string host = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(host, "public static int EffectiveRingYear(");
            Assert.Contains("SkillSlotRules.RingYearFallbackOrder(skill.Type, skill.Order, skill.Slot)", body);
            Assert.DoesNotContain("(skill.Order > 0 ? skill.Order : skill.Slot)", body);
        }

        // ---------- 3) 单源源码锁：迁移与自愈同一函数 ----------

        [Fact]
        public void MigrateSlot7_UsesSharedEnsureRule_NotLocalCopy()
        {
            string core = ReadSource("src", "Core", "SkillSlotRules.cs");
            string body = ExtractMethodBody(core, "public static Slot7MigrationResult MigrateSlot7(");
            Assert.Contains("ShouldEnsureTrueBody(ringsAbsorbed, MaxSlots, hasTrueBody, result.Skills.Count)", body);
            Assert.Contains("tb.Order = NextOrder(OrdersOf(skills));", body);
            // 禁本地再写一份同语义判据（单4 §5.1「消灭同语义两处各写」）
            Assert.DoesNotContain("ringsAbsorbed >= TrueBodySlot", body);
            Assert.DoesNotContain("TrueBodySlot <= MaxSlots", body);
        }

        [Fact]
        public void EnsureTrueBody_UsesSameCoreRule_AndNextOrder()
        {
            string host = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(host, "private static LearnedSkill EnsureTrueBody(");
            Assert.Contains("SkillSlotRules.ShouldEnsureTrueBody(soul.RingsAbsorbed, MaxSkills, hasTrueBody, learned.Count)", body);
            Assert.Contains("SkillSlotRules.NextOrder(", body);
            // 判据不得在宿主层复写：既不能另用「恰在第 7 环」的授予时点闸，也不能自己写满位判据
            Assert.DoesNotContain("ShouldGrantTrueBody(", body);
            Assert.DoesNotContain("learned.Count < MaxSkills", body);
        }

        [Fact]
        public void EnsureTrueBody_OrderFixPath_CorrectsZeroOrder()
        {
            // §1.5-8：存量 Order≤0 的真身仍要有订正分支。
            // 如实说明：这条分支**读档路径不可达**（SoulSaveCodec.DecodeSkillRecord 回填 order≤0→slot，
            // NormalizeLearned 序号归一又先跑），它是给直授入口的防御性兜底 —— 本测试只锁「分支还在」，
            // 不等于「读档会遇到 Order=0」（后者锁法是 SoulSaveCodec 解码测试）。
            string host = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(host, "private static LearnedSkill EnsureTrueBody(");
            Assert.Contains("existing.Order > 0", body);
            Assert.Contains("OrdersOf(learned, tbIndex)", body);
        }

        [Fact]
        public void EnsureTrueBody_IsWiredAtThreeChokePoints()
        {
            string host = ReadSource("src", "SkillSystem.cs");

            // ① 读档：NormalizeLearned 内（含空表早退分支）
            string normalize = ExtractMethodBody(host, "public static void NormalizeLearned(");
            Assert.Equal(2, CountOf(normalize, "EnsureTrueBody(soul);"));

            // ② 授予：GrantFromRing 4 参重载（四条吸收宿主 + dd_absorb 的唯一收口）在 Core 调用后自愈
            // [规格同步 · 2026-12-23 成长路线B3] GrantFromRing 拆成「两条公开重载 → GrantFromRingWithHealth 共用壳」：
            //   4 参（吸环）传 applyRoute=true、3 参（管理员随机直授）传 false；GrantFromRingCore 调用与 EnsureTrueBody
            //   自愈都在共用壳里。本锁锚到共用壳，并追加两条重载各自委托的断言（更严，未放宽）。
            string shell = ExtractMethodBody(host, "private static LearnedSkill GrantFromRingWithHealth(");
            Assert.Contains("GrantFromRingCore(", shell);
            Assert.Contains("EnsureTrueBody(soul);", shell);
            string grant = ExtractMethodBody(host, "public static LearnedSkill GrantFromRing(SoulState soul, string affixCsv, string forceType, int ringYear)");
            Assert.Contains("GrantFromRingWithHealth(soul, affixCsv, forceType, ringYear, true)", grant);
            string grantAdmin = ExtractMethodBody(host, "public static LearnedSkill GrantFromRing(SoulState soul, string affixCsv, string forceType)");
            Assert.Contains("GrantFromRingWithHealth(soul, affixCsv, forceType, 0, false)", grantAdmin);

            // ③ 旧洗练入口：EnsureTrueBodyAfterReroll（规则载体保留、方法体仍调 EnsureTrueBody；
            //    S16 洗练 v2〔2026-12-17 尘拍板〕起环/技能全清，宿主不再接线该钩子——见 SoulResetRoutingLockTests；
            //    旧载体 SupplementAfterReroll 已无生产调用方，不再算 choke point）
            string reroll = ExtractMethodBody(host, "public static int EnsureTrueBodyAfterReroll(");
            Assert.Contains("EnsureTrueBody(soul);", reroll);
        }

        [Fact]
        public void GrantFromRing_TrueBodyBranch_EmitsAuditAndUsesSharedOrder()
        {
            string host = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(host, "private static LearnedSkill GrantFromRingCore(");
            Assert.Contains("[Grant] 真身授槽 slot", body);
            Assert.Contains("SkillSlotRules.NextOrder(OrdersOf(learned))", body);
            // 禁本地 max 循环复写序号口径
            Assert.DoesNotContain("int tbOrder", body);
        }

        // ---------- 4) 换位 slot7 守卫 ----------

        [Fact]
        public void SwapSlots_RejectsSlot7_BeforeAnyWrite()
        {
            string host = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(host, "public static bool SwapSlots(");
            Assert.Contains("if (SkillSlotRules.IsReservedSlot(slotA) || SkillSlotRules.IsReservedSlot(slotB))", body);
            // 闸必须在写入槽位之前（顺序类缺陷口径：闸 < 消费动作）
            int gate = body.IndexOf("IsReservedSlot(slotA)", StringComparison.Ordinal);
            int write = body.IndexOf("a.Slot = slotB", StringComparison.Ordinal);
            Assert.True(gate >= 0 && write > gate, "slot7 守卫必须早于换位写入");
            // 闸体自身必须 return false + 留审计（不是只算个布尔就往下跑）
            string guard = body.Substring(gate, write - gate);
            Assert.Contains("return false;", guard);
            Assert.Contains("Audit(", guard);   // 静默 + 审计日志，不新增 Localization 键
        }

        [Fact]
        public void SwapState_ClickOnSlot7_Rejected_AndClearsSelection()
        {
            // 状态机是 0-based：索引 6 = 1-based 第 7 位 = 真身固定位
            var sw = new SkillSlotSwapState();
            Assert.False(sw.TryClick(6).IsValid);
            Assert.Equal(-1, sw.Selected);

            // 先选中普通位再点真身位：不发换位请求，且半截选中态被清掉
            Assert.False(sw.TryClick(2).IsValid);
            Assert.Equal(2, sw.Selected);
            Assert.False(sw.TryClick(6).IsValid);
            Assert.Equal(-1, sw.Selected);
        }

        [Fact]
        public void SwapState_DragToOrFromSlot7_Rejected()
        {
            var sw = new SkillSlotSwapState();
            // 真身位不可作为拖拽源
            Assert.False(sw.TryBeginDrag(6));
            Assert.Equal(-1, sw.DragSource);
            // 真身位不可作为落点，且拒绝后不悬挂拖拽源
            Assert.True(sw.TryBeginDrag(0));
            Assert.False(sw.TryDrop(6).IsValid);
            Assert.Equal(-1, sw.DragSource);
        }

        [Fact]
        public void SwapState_NeighborSlots_StillSwappable()
        {
            // 守卫只吃真身位，不误伤相邻普通位（索引 5 / 7 = 第 6 / 第 8 位）
            var sw = new SkillSlotSwapState();
            Assert.False(sw.TryClick(5).IsValid);
            var req = sw.TryClick(7);
            Assert.True(req.IsValid);
            Assert.Equal(5, req.SlotA);
            Assert.Equal(7, req.SlotB);

            var sw2 = new SkillSlotSwapState();
            Assert.True(sw2.TryBeginDrag(7));
            var drop = sw2.TryDrop(0);
            Assert.True(drop.IsValid);
            Assert.Equal(7, drop.SlotA);
            Assert.Equal(0, drop.SlotB);
        }

        [Fact]
        public void SwapState_ReservedIndexGuard_IsDerivedFromCoreRule()
        {
            // 守卫索引由 Core 的 1-based 规则 +1 换算而来，禁在状态机里硬编码 6
            string core = ReadSource("src", "Core", "CraftingTabState.cs");
            string body = ExtractMethodBody(core, "private static bool IsReservedSlotIndex(");
            Assert.Contains("SkillSlotRules.IsReservedSlot(index + 1)", body);
            // 三个入口都真调这个守卫（不能只定义不调用；也不允许用别的索引口径）
            Assert.Contains("if (IsReservedSlotIndex(slot))", ExtractMethodBody(core, "public SlotSwapRequest TryClick("));
            Assert.Contains("IsReservedSlotIndex(slot)) return false;", ExtractMethodBody(core, "public bool TryBeginDrag("));
            Assert.Contains("if (IsReservedSlotIndex(targetSlot))", ExtractMethodBody(core, "public SlotSwapRequest TryDrop("));
        }

        // ---------- 辅助 ----------

        // 环年份真值（各不相同，错索引必现形）：第 7 环 = 50000
        private static readonly int[] EightRingYears = { 10, 100, 500, 1000, 5000, 10000, 50000, 80000 };
        private static readonly int[] NineRingYears = { 10, 100, 500, 1000, 5000, 10000, 50000, 80000, 90000 };

        // 镜像宿主 EffectiveRingYear 的落索引口径（Core 给序号 + 越界当未关联），宿主层那行本身由源码锁看着
        private static int ResolveYear(int[] ringYears, string type, int order, int slot)
        {
            return YearAtIndex(ringYears, SkillSlotRules.RingYearFallbackOrder(type, order, slot) - 1);
        }

        private static int YearAtIndex(int[] ringYears, int idx)
        {
            if (idx < 0 || idx >= ringYears.Length) return 0;
            return ringYears[idx];
        }

        private static SkillRefRecord Skill(string skillId, string name, string type, int slot, int order)
        {
            return new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = skillId,
                Name = name,
                Type = type,
                Slot = slot,
                Order = order,
                RingYear = 0,
                Element = "",
                AffixCount = 1,
                Prefix = ""
            };
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
