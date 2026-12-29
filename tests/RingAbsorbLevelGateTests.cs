using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // P2-27「魂环吸收等级门槛」：吸收第 N 环需先练到 10N 级（= 当前等级上限，首环 Lv.10、第 9 环 Lv.90）。
    //
    // 本类只测纯 Core 判据 + 源码锁（tests 工程只引用 DouluoDalu.Core，不引用宿主 DLL）：
    // 真机「等级不足时 H 键/地面吸收被拒且魂环不被吞」属端内回归项，见交付简报端内清单。
    //
    // 设计口径（判据等价性）：因「角色等级 ≤ LevelCap 恒成立」（SoulProgression.ApplyXp 与读档钳制都把等级压在
    // LevelCap 之下），判据 level >= LevelCap(ringsAbsorbed) 恰好等价于「必须练满当前上限才能吸下一环」，
    // 因此本单**不写第二份 10*N 常量**，一律复用 LevelCap。
    // 期望值在测试里以显式折线表写出（而非再算一遍公式），避免「测试照抄实现」的假绿。
    [Collection("StaticRuntimeState")]
    public sealed class RingAbsorbLevelGateTests
    {
        // rings=0..9 在默认 maxLevel=99 下的所需等级（= min(10*(rings+1), 99)）：
        // 吸第 1 环需 Lv.10 … 吸第 9 环需 Lv.90；rings=9 已是满环态，派生值封顶在 99。
        private static readonly int[] RequiredByRingsAt99 = new int[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 99 };

        // ---------- 1. 真值表：rings × (required-1 / required / maxLevel) ----------

        [Fact]
        public void RequiredLevelForNextRing_DefaultMaxLevel_MatchesDesignTenPerRing()
        {
            for (int rings = 0; rings < RequiredByRingsAt99.Length; rings++)
            {
                Assert.Equal(RequiredByRingsAt99[rings], SoulProgression.RequiredLevelForNextRing(rings));
            }
        }

        [Fact]
        public void CanAbsorbRingAtLevel_TrueOnlyAtOrAboveRequirement()
        {
            for (int rings = 0; rings < RequiredByRingsAt99.Length; rings++)
            {
                int required = RequiredByRingsAt99[rings];
                Assert.False(
                    SoulProgression.CanAbsorbRingAtLevel(required - 1, rings),
                    "少一级必须拒绝：rings=" + rings + " level=" + (required - 1));
                Assert.True(
                    SoulProgression.CanAbsorbRingAtLevel(required, rings),
                    "恰好达标必须放行：rings=" + rings + " level=" + required);
                Assert.True(
                    SoulProgression.CanAbsorbRingAtLevel(99, rings),
                    "满级必须放行：rings=" + rings);
            }
        }

        [Theory]
        [InlineData(0, 99, 10)]
        [InlineData(1, 99, 20)]
        [InlineData(4, 99, 50)]
        [InlineData(7, 99, 80)]
        [InlineData(8, 99, 90)]      // 第 9 环 = Lv.90（设计文档 §4.3 的收尾档）
        [InlineData(9, 99, 99)]      // 满环态派生值封顶 99（10*10=100 > 99）
        [InlineData(3, 50, 40)]
        [InlineData(4, 50, 50)]      // 10*5=50 恰好触顶
        public void RequiredLevelForNextRing_TruthTable(int rings, int maxLevel, int expected)
        {
            Assert.Equal(expected, SoulProgression.RequiredLevelForNextRing(rings, maxLevel));
        }

        // ---------- 2. maxLevel 钳制不死锁 ----------

        [Fact]
        public void MaxLevelClamp_NeverRequiresMoreThanConfiguredMax()
        {
            // maxLevel=50：第 6~9 环的派生要求恒为 50（钳制），玩家练到 50 即满足全部后续环 → 不死锁。
            for (int rings = 5; rings <= 8; rings++)
            {
                Assert.Equal(50, SoulProgression.RequiredLevelForNextRing(rings, 50));
                Assert.True(
                    SoulProgression.CanAbsorbRingAtLevel(50, rings, 50),
                    "maxLevel 触顶后必须仍可吸环（否则 50 级玩家永久卡死）：rings=" + rings);
                Assert.False(
                    SoulProgression.CanAbsorbRingAtLevel(49, rings, 50),
                    "未触顶前仍要拦：rings=" + rings);
            }
        }

        // ---------- 3. 防御口径 ----------

        [Theory]
        [InlineData(0, 0)]
        [InlineData(-1, 0)]
        [InlineData(9, 0)]
        [InlineData(19, 1)]
        public void CanAbsorbRingAtLevel_RejectsWhenLevelBelowFirstRingRequirement(int level, int rings)
        {
            // 1 级玩家连吸 9 个高年份环的原始缺陷（code_review P2-27）在这一层就被挡住。
            Assert.False(SoulProgression.CanAbsorbRingAtLevel(level, rings));
        }

        [Fact]
        public void NegativeRingsAreClampedToZeroLikeLevelCap()
        {
            // rings < 0 由 LevelCap 内的 Math.Max(0, rings) 收敛，与等级上限派生同源（不另判一次）。
            Assert.Equal(SoulProgression.LevelCap(0), SoulProgression.RequiredLevelForNextRing(-1));
            Assert.Equal(SoulProgression.LevelCap(-5), SoulProgression.RequiredLevelForNextRing(-5));
            Assert.True(SoulProgression.CanAbsorbRingAtLevel(10, -3));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(-7)]
        public void DegenerateMaxLevelFallsBackToTwo(int maxLevel)
        {
            // 与仓内 NextTenLevelsTotalXp 的「maxLevel < 2 退化为 2」范式一致：不崩、不要求 1 级以下。
            Assert.Equal(2, SoulProgression.RequiredLevelForNextRing(0, maxLevel));
            Assert.False(SoulProgression.CanAbsorbRingAtLevel(1, 0, maxLevel));
            Assert.True(SoulProgression.CanAbsorbRingAtLevel(2, 0, maxLevel));
        }

        [Fact]
        public void RequirementIsAlwaysExactlyLevelCap()
        {
            // 单源锁：所需等级必须恒等于 LevelCap（防后续改动另立一份 10*N 公式造成口径分叉）。
            int[] maxLevels = new int[] { 2, 10, 50, 99, 120 };
            foreach (int maxLevel in maxLevels)
            {
                for (int rings = -1; rings <= 10; rings++)
                {
                    Assert.Equal(
                        SoulProgression.LevelCap(rings, maxLevel),
                        SoulProgression.RequiredLevelForNextRing(rings, maxLevel));
                }
            }
        }

        // ---------- 4. 源码锁：宿主四道闸必须存在且顺序正确 ----------

        [Fact]
        public void SourceLock_CoreRequiredLevelReusesLevelCapWithoutSecondConstant()
        {
            string core = ReadSource("src", "Core", "SoulProgression.cs");

            Assert.Contains("public static int RequiredLevelForNextRing(int ringsAbsorbed, int maxLevel = 99)", core);
            Assert.Contains("public static bool CanAbsorbRingAtLevel(int level, int ringsAbsorbed, int maxLevel = 99)", core);

            string body = ExtractMethodBody(core, "public static int RequiredLevelForNextRing(");
            Assert.Contains("LevelCap(", body);
            // 不得出现第二份 10*N 常量（"10 *" / "10*"）
            Assert.DoesNotContain("10 *", body);
            Assert.DoesNotContain("10*", body);
        }

        [Fact]
        public void SourceLock_AllFourHostGatesCallTheSamePredicate()
        {
            string source = ReadSource("src", "SoulRing.cs");

            // 方法体尾部锚点：花括号配平若因字符串/注释内的花括号提前截断，尾部语句就会缺失——
            // 把「静默截断」变成显式红（ExtractMethodBody 的已知假设，见 §8.5 记债 GAP-2）。
            // 尾部锚点必须是「方法体后半段」里才出现的串：前半段任一句都能满的锁挡不住截断。
            AssertGateBody(source, "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)",
                "absorb failed: ");
            AssertGateBody(source, "private static bool AbsorbGroundDropInner(Player p, SoulState soul, ItemDrop drop)",
                "release occupy after failed ground absorb failed");
            AssertGateBody(source, "public static bool AbsorbYear(Player p, SoulState soul, int year, string affixCsv)",
                "absorb year failed: ");
            AssertGateBody(source, "private static bool StartShock(",
                "return true;");
        }

        [Fact]
        public void SourceLock_InventoryGateRunsBeforeRemoveItem()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string body = ExtractMethodBody(source, "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)");

            int idxGate = body.IndexOf("SoulProgression.CanAbsorbRingAtLevel(", StringComparison.Ordinal);
            int idxRemove = body.IndexOf("inv.RemoveItem(ring, 1)", StringComparison.Ordinal);
            int idxAbsorbYear = body.IndexOf("return AbsorbYear(", StringComparison.Ordinal);
            int idxStartShock = body.IndexOf("return StartShock(", StringComparison.Ordinal);

            Assert.True(idxGate >= 0, "Absorb 缺少等级闸（背包路径可越级连吸）");
            Assert.True(idxRemove >= 0, "Absorb 不再 RemoveItem，源码锁失效，需同步更新本测试");
            Assert.True(idxAbsorbYear >= 0, "Absorb 不再调 AbsorbYear，源码锁失效，需同步更新本测试");
            Assert.True(idxStartShock >= 0, "Absorb 不再调 StartShock，源码锁失效，需同步更新本测试");
            // 位置红线：先拦等级、再动物品——顺序颠倒 = 先扣物后拒绝 = 吞环事故。
            Assert.True(idxGate < idxRemove, "等级闸必须在 inv.RemoveItem 之前（否则先消费后校验会吞环）");
            Assert.True(idxGate < idxAbsorbYear, "等级闸必须在 AbsorbYear 之前");
            Assert.True(idxGate < idxStartShock, "等级闸必须在 StartShock 之前（不让玩家白扛 4 轮震荡）");
        }

        [Fact]
        public void SourceLock_GroundGateRunsBeforeOccupyAndConsume()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string body = ExtractMethodBody(source, "private static bool AbsorbGroundDropInner(Player p, SoulState soul, ItemDrop drop)");

            int idxGate = body.IndexOf("SoulProgression.CanAbsorbRingAtLevel(", StringComparison.Ordinal);
            int idxOccupy = body.IndexOf("sm.TryBeginOccupy(", StringComparison.Ordinal);
            int idxConsume = body.IndexOf("ConsumeAndDestroyGroundDrop(drop)", StringComparison.Ordinal);

            Assert.True(idxGate >= 0, "AbsorbGroundDropInner 缺少等级闸（地面路径可越级连吸）");
            Assert.True(idxOccupy >= 0, "地面路径不再抢占用锁，源码锁失效，需同步更新本测试");
            Assert.True(idxConsume >= 0, "地面路径不再销毁掉落，源码锁失效，需同步更新本测试");
            Assert.True(idxGate < idxOccupy, "等级闸必须在占用锁之前（等级不足不该抢锁/不该白扛震荡）");
            Assert.True(idxGate < idxConsume, "等级闸必须在销毁地面魂环之前");
        }

        [Fact]
        public void SourceLock_StartShockGateRunsBeforeSessionCreation()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string body = ExtractMethodBody(source, "private static bool StartShock(");

            int idxGate = body.IndexOf("SoulProgression.CanAbsorbRingAtLevel(", StringComparison.Ordinal);
            int idxSession = body.IndexOf("s_shock = session;", StringComparison.Ordinal);

            Assert.True(idxGate >= 0, "StartShock 缺少等级闸（玩家会白扛 4 轮伤害后才失败）");
            Assert.True(idxSession >= 0, "StartShock 不再建立震荡会话，源码锁失效，需同步更新本测试");
            Assert.True(idxGate < idxSession, "等级闸必须在建立震荡会话之前");
        }

        [Fact]
        public void SourceLock_HostGatesDoNotHardcodeMaxLevel()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string[] signatures = new string[]
            {
                "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)",
                "private static bool AbsorbGroundDropInner(Player p, SoulState soul, ItemDrop drop)",
                "public static bool AbsorbYear(Player p, SoulState soul, int year, string affixCsv)",
                "private static bool StartShock("
            };
            foreach (string signature in signatures)
            {
                string body = ExtractMethodBody(source, signature);
                // 判据的第三个实参必须是配置单点（SoulState.ConfiguredMaxLevel），不得硬编码 99 或另读一份配置。
                Assert.Contains("SoulProgression.CanAbsorbRingAtLevel(", body);
                Assert.Contains("SoulState.ConfiguredMaxLevel", body);
                AssertThirdArgIsConfiguredMaxLevel(body, signature);
            }
        }

        // ---------- 4b. 调试加环（dd_absorb）震荡闸（等级闸波 advisory①） ----------

        [Fact]
        public void SourceLock_DebugAbsorbRejectsDuringShockWithFormalSentence()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            string debug = ExtractMethodBody(host, "public bool DebugAbsorbRing(int year)");

            // 震荡闸必须在 Rings.Add 之前：先加环后拒绝 = 环已入库但提示失败（典型“宣称≠现实”）
            int idxShock = debug.IndexOf("SoulRing.IsShocking", StringComparison.Ordinal);
            int idxAdd = debug.IndexOf("Rings.Add(new AbsorbedRingRecord", StringComparison.Ordinal);
            Assert.True(idxShock >= 0, "DebugAbsorbRing 缺震荡闸（震荡中仍可塞环 → TickShock 结算槽位与记录错位）");
            Assert.True(idxAdd > idxShock, "震荡闸必须在 Rings.Add 之前");

            // 提示文案复用正式 H 键路径同一句（禁另写一句）：先证明正式路径用的是这句，再要求调试路径同句
            string formal = ExtractMethodBody(ReadSource("src", "SoulRing.cs"), "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)");
            Assert.Contains("灵魂震荡尚未平息，无法再次吸收魂环", formal);
            Assert.Contains("灵魂震荡尚未平息，无法再次吸收魂环", debug);
            Assert.Equal(1, CountOf(debug, "灵魂震荡尚未平息"));

            // 车道也同（闸门 N-4）：正式路径 SoulRing.Msg = MessageHud.TopLeft，调试入口拒绝必须走**同一个单点**，
            // 禁止退回 Center（DouluoPlugin.ShowMsg）——否则同句提示在两条入口以不同车道出现，玩家对比会困惑。
            Assert.Contains("SoulRing.Msg(\"灵魂震荡尚未平息，无法再次吸收魂环\")", debug);
            Assert.DoesNotContain("DouluoPlugin.ShowMsg", debug);
            Assert.Contains("internal static void Msg(string text)", ReadSource("src", "SoulRing.cs"));

            // 等级旁路口径不变：调试指令仍**不**校验等级门槛（否则调试堆环手感会变）
            Assert.DoesNotContain("CanAbsorbRingAtLevel", debug);

            // 返回值必须被两个调用点消费（禁“拒绝但不报”）：dd_absorb 与控制台可见行 / 管理面板 detail
            string cmd = ExtractMethodBody(ReadSource("src", "ConsoleCommands.cs"), "private static void DdAbsorb(");
            Assert.Contains("if (!s.DebugAbsorbRing(year))", cmd);
            Assert.Contains("吸收被拒", cmd);
            string ops = ExtractMethodBody(ReadSource("src", "AdminOps.cs"), "public static bool AddRing(SoulState soul, int year, out string detail)");
            Assert.Contains("if (!soul.DebugAbsorbRing(year))", ops);
            Assert.Contains("加环被拒", ops);
        }

        // ---------- 5. UI：地面环 tooltip 等级要求（formatter 不另算 10*N） ----------

        [Fact]
        public void FormatCapLine_WithoutCollectedLevel_KeepsLegacyText()
        {
            // Level 缺省 -1 = 未采集：旧调用点/旧测试文案不变（不引入无数据的假提示）。
            var input = NewRingInput(5);
            string line = GroundLootHoverFormatter.FormatCapLine(input);

            Assert.Contains("安全", line);
            Assert.DoesNotContain("需 Lv.", line);
        }

        [Fact]
        public void FormatCapLine_LevelMet_ShowsRequirementSatisfied()
        {
            var input = NewRingInput(10);
            input.Year = 100;
            input.NextRingCap = 764f;
            string line = GroundLootHoverFormatter.FormatCapLine(input);

            Assert.Contains("需 Lv.10", line);
            Assert.Contains("已满足", line);
        }

        [Fact]
        public void FormatCapLine_LevelTooLow_ShowsExplicitRefusalReason()
        {
            var input = NewRingInput(5);
            input.Year = 100;
            input.NextRingCap = 764f;
            string line = GroundLootHoverFormatter.FormatCapLine(input);

            Assert.Contains("需先升到 Lv.10 才能吸收第 1 环", line);
            Assert.Contains("当前 Lv.5", line);
        }

        // ---------- 5b. 满环悬停：等级尾注整段不渲染（年份波 A 端内回归记债②） ----------

        [Fact]
        public void FormatCapLine_FullRings_TruthTextOmitsLevelHintEntirely()
        {
            // 满环（RingsAbsorbed = MaxSlots）+ 等级远低于派生要求：旧实现会追加
            // 「· 需先升到 Lv.XX 才能吸收第 9 环（当前 Lv.5）」——对一个永远吸不进的槽的假提示。
            // 方案①：满环整段不渲染 ⇒ 整行真值只剩上限判定段。
            // 颜色字面量 = 调色板真值（#7FE27F = ColorGreen），改调色板必须同步本用例。
            var input = NewRingInput(5);
            input.RingsAbsorbed = SkillSlotRules.MaxSlots;
            input.Year = 100;
            input.NextRingCap = 764f;

            Assert.Equal(
                "<color=#7FE27F>安全：100 年 ≤ 第 " + SkillSlotRules.MaxSlots + " 环上限 764 年</color>",
                GroundLootHoverFormatter.FormatCapLine(input));
            Assert.DoesNotContain("需 Lv.", GroundLootHoverFormatter.FormatCapLine(input));
            Assert.DoesNotContain("需先升到", GroundLootHoverFormatter.FormatCapLine(input));
        }

        [Fact]
        public void FormatCapLine_NotFullRings_StillRendersLevelHint()
        {
            // 防「一刀切删尾注」：非满环（MaxSlots - 1）同输入必须仍渲染等级要求。
            var input = NewRingInput(5);
            input.RingsAbsorbed = SkillSlotRules.MaxSlots - 1;
            input.Year = 100;
            input.NextRingCap = 764f;

            string line = GroundLootHoverFormatter.FormatCapLine(input);
            Assert.Contains("需先升到 Lv." + SoulProgression.RequiredLevelForNextRing(input.RingsAbsorbed, input.MaxLevel), line);
            Assert.Contains("才能吸收第 " + SkillSlotRules.MaxSlots + " 环", line);
        }

        private static GroundLootHoverInput NewRingInput(int level)
        {
            return new GroundLootHoverInput
            {
                Year = 100,
                RingAffixCsv = "",
                NextRingCap = 764f,
                RingsAbsorbed = 0,
                Level = level,
                MaxLevel = 99,
                AbsorbKeyLabel = "H",
                InteractKeyLabel = "E",
                AbandonKeyLabel = "-",
            };
        }

        // ---------- 6. 起步闸（按 H 即挡）：宿主 HandleAbsorbKeyPress 前置等级闸 ----------
        //
        // 与上面 4 节的区别：那四道是**结算闸**（读到条尾/落地瞬间才拦），本节钉的是**起步闸**——
        // 等级不足按 H 必须当场拒绝并 return：不起 3 秒读条、不抢地面环占用锁、不进越级确认。
        // 判据与提示都必须与结算闸同源（SoulProgression.CanAbsorbRingAtLevel + MsgRingLevelLocked），
        // 否则玩家会看到「先弹开始吸收、再弹等级不足」的分叉体验。

        private const string HostAbsorbPressSignature = "private void HandleAbsorbKeyPress(Player player, SoulState soul)";

        /// <summary>取出宿主起步方法的「前置闸 if 分支」整块（含首尾花括号）；闸被删/挪出方法体一律判红。</summary>
        private static string ExtractStartGateBranch(string body)
        {
            return SourceLockKit.ExtractBracedBlockAfter(body, "if (!SoulProgression.CanAbsorbRingAtLevel(", "前置闸");
        }

        [Fact]
        public void SourceLock_StartGateExistsExactlyOnceInAbsorbKeyPress()
        {
            string body = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), HostAbsorbPressSignature);

            // 恰一次：既防「根本没闸」（现状缺陷），也防「多写一份判据」造成口径分叉。
            Assert.Equal(1, CountOf(body, "SoulProgression.CanAbsorbRingAtLevel("));
            // 第三实参必须是配置单点（防硬编码 99）：与四道结算闸复用同一份助手。
            AssertThirdArgIsConfiguredMaxLevel(body, HostAbsorbPressSignature);
        }

        [Fact]
        public void SourceLock_StartGateRunsBeforeEvaluateAndOccupyAndReadBar()
        {
            string body = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), HostAbsorbPressSignature);

            int idxGate = body.IndexOf("if (!SoulProgression.CanAbsorbRingAtLevel(", StringComparison.Ordinal);
            int idxEvaluate = body.IndexOf("EvaluatePress(", StringComparison.Ordinal);
            int idxOccupy = body.IndexOf("TryOccupyGround(", StringComparison.Ordinal);
            int idxReadBar = body.IndexOf("开始吸收", StringComparison.Ordinal);
            int idxBone = body.IndexOf("AbsorbBone", StringComparison.Ordinal);

            Assert.True(idxGate >= 0, "HandleAbsorbKeyPress 缺少等级前置闸（等级不足仍会起读条/抢占用锁）");
            Assert.True(idxEvaluate >= 0, "方法不再调用 EvaluatePress，源码锁失效，需同步更新本测试");
            Assert.True(idxOccupy >= 0, "方法不再调用 TryOccupyGround，源码锁失效，需同步更新本测试");
            Assert.True(idxReadBar >= 0, "方法不再弹「开始吸收」，源码锁失效，需同步更新本测试");
            Assert.True(idxBone >= 0, "方法不再走魂骨兜底，源码锁失效，需同步更新本测试");

            // 起步闸必须在状态机评估之前：一旦先评估，越级确认相/读条相就已经被推进了。
            Assert.True(idxGate < idxEvaluate, "等级闸必须在 EvaluatePress 之前（否则状态机已被推进）");
            Assert.True(idxGate < idxOccupy, "等级闸必须在 TryOccupyGround 之前（等级不足不该抢地面占用锁）");
            Assert.True(idxGate < idxReadBar, "等级闸必须在「开始吸收」提示之前（否则会出现先开始后拒绝的分叉）");
            // 魂骨兜底路径不受本闸影响（year <= 0 分支在闸之前就已 return）。
            Assert.True(idxGate > idxBone, "等级闸必须留在魂骨兜底之后（魂骨吸收不看魂环等级）");
        }

        [Fact]
        public void SourceLock_StartGateRefusesViaTopLeftSingleSource()
        {
            string body = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), HostAbsorbPressSignature);
            string branch = ExtractStartGateBranch(body);

            Assert.Contains("MsgRingLevelLocked(soul)", branch);
            Assert.Contains("return;", branch);
            // 拒绝必须走 SoulRing.Msg（MessageHud.TopLeft）单源：禁 Center 车道、禁直写 HUD。
            Assert.DoesNotContain("DouluoPlugin.ShowMsg", branch);
            Assert.DoesNotContain("MessageHud.instance.ShowMessage", branch);
            Assert.DoesNotContain("ShowMessage(", branch);
            // 也不许自己在闸里拼文案（文案真源在 L.F("ring_level_locked") 一处）。
            Assert.DoesNotContain("L.F(", branch);
        }

        [Fact]
        public void SourceLock_StartGateBranchStartsNothing()
        {
            string body = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), HostAbsorbPressSignature);
            string branch = ExtractStartGateBranch(body);

            // 假修复防线：拦了但照样起读条/占锁/进确认相 = 玩家照样被抓进 3 秒读条。
            Assert.DoesNotContain("EvaluatePress", branch);
            Assert.DoesNotContain("BeginNormal", branch);
            Assert.DoesNotContain("TryOccupyGround", branch);
            Assert.DoesNotContain("Absorb(", branch);
            Assert.DoesNotContain("s_absorb", branch);
            // 裁决记账：闸在评估之前，被挡玩家进不了任何相，无需（也不许）复位状态机。
            Assert.DoesNotContain("Reset(", branch);
        }

        [Fact]
        public void SourceLock_MsgRingLevelLockedIsInternalForHostStartGate()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string block = SourceLockKit.ExtractMethodBlockIncludingSignature(source, "internal static void MsgRingLevelLocked(SoulState soul)");

            // 可见性锁：宿主起步闸要复用同一拒绝单源，回改 private 会直接编译断链（DouluoDalu 调不到）。
            Assert.Contains("internal static void MsgRingLevelLocked(SoulState soul)", source);
            Assert.DoesNotContain("private static void MsgRingLevelLocked", source);
            // 方法体本身不动：仍走 Localization 键 + Msg 单点，null 兜底保留。
            Assert.Contains("ring_level_locked", block);
            Assert.Contains("Msg(", block);
            Assert.Contains("soul == null", block);
            Assert.EndsWith("}", block);
        }

        [Fact]
        public void SourceLock_StartGateDoesNotTouchAbsorbStateMachineReset()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            string body = ExtractMethodBody(host, HostAbsorbPressSignature);
            string branch = ExtractStartGateBranch(body);

            // 状态机复位只允许出现在既有分支（魂骨兜底/确认窗口过期/占锁失败）：闸里复位会误清在途状态。
            Assert.Contains("s_absorbMachine.Reset()", body);
            Assert.DoesNotContain("s_absorbMachine.Reset()", branch);
            // EvaluatePress 签名不动（27 处测试调用钉住）：本单只加闸，不改状态机契约。
            Assert.Contains("EvaluatePress(Time.time, dist, year, cap, isGround)", body);
        }

        // ---------- helpers ----------

        private static void AssertGateBody(string source, string signature, string tailMarker)
        {
            string body = ExtractMethodBody(source, signature);
            Assert.False(string.IsNullOrEmpty(body), "方法体提取为空：" + signature);
            Assert.EndsWith("}", body);
            // 尾部锚点 = 强制配平结果覆盖到方法真实结尾（防花括号错配导致的静默截断）：
            // ① 必须出现；② 必须落在方法体后半段——否则「前半段就能命中」的串挡不住截断。
            Assert.Contains(tailMarker, body);
            Assert.True(
                body.LastIndexOf(tailMarker, StringComparison.Ordinal) > body.Length / 2,
                "尾部锚点必须出现在方法体后半段（前半段命中 = 截断到前半段仍会绿）：" + signature + " / " + tailMarker);
            Assert.Equal(1, CountOf(body, "SoulProgression.CanAbsorbRingAtLevel("));
        }

        /// <summary>
        /// 等级闸判据的第三个实参必须是配置单点：切出 CanAbsorbRingAtLevel( … ) 的括号内实参，
        /// 按顶层逗号切分后比对第 3 个实参文本（不依赖空格形态，`99`/`,99)`/多行换行一律判红）。
        /// 旧写法 Assert.DoesNotContain(", 99)") 只能挡住「逗号+空格+99+右括号」这一种形态。
        /// </summary>
        private static void AssertThirdArgIsConfiguredMaxLevel(string body, string signature)
        {
            const string call = "SoulProgression.CanAbsorbRingAtLevel(";
            int from = 0;
            int calls = 0;
            while (true)
            {
                int at = body.IndexOf(call, from, StringComparison.Ordinal);
                if (at < 0) break;
                calls++;
                int open = at + call.Length - 1;
                int close = FindMatchingParen(body, open);
                Assert.True(close > open, "判据调用的实参括号不配平（源码锁失效）：" + signature);
                string args = body.Substring(open + 1, close - open - 1);
                var parts = SplitTopLevelArgs(args);
                Assert.True(parts.Count == 3, "判据必须恰三个实参（等级 / 已吸环数 / 上限配置单点）：" + signature + " 实际 " + parts.Count);
                Assert.Equal("SoulState.ConfiguredMaxLevel", parts[2].Trim());
                from = close;
            }
            Assert.Equal(1, calls);
        }

        [Fact]
        public void AssertThirdArg_ToleratesComparisonOperatorInFirstArg()
        {
            // 闸门 N-6 的回归用例：第一实参里出现比较运算符（> <）时，旧版（把 <> 计入深度）会把实参数算错。
            string body = "if (SoulProgression.CanAbsorbRingAtLevel(soul.Level > 0 ? soul.Level : 0, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel)) return;";
            AssertThirdArgIsConfiguredMaxLevel(body, "synthetic-comparison");

            // 反向：第三实参不是配置单点时仍必须判红（防本条用例变成“只看不判”）
            string bad = "if (SoulProgression.CanAbsorbRingAtLevel(soul.Level > 0 ? 1 : 0, soul.RingsAbsorbed, 99)) return;";
            Assert.ThrowsAny<Exception>(() => AssertThirdArgIsConfiguredMaxLevel(bad, "synthetic-bad"));
        }

        private static int FindMatchingParen(string text, int openIndex)
        {
            int depth = 0;
            for (int i = openIndex; i < text.Length; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static System.Collections.Generic.List<string> SplitTopLevelArgs(string args)
        {
            // 闸门 N-6：只按**括号**计深度（圆/方/花）。旧版把 < > 也当深度，遇到比较运算符
            // （如 level > 0 ? … : …）会把深度算负、后续逗号不再切分 → 实参数错。
            // 代价：泛型实参内的逗号（Foo<int, string>）不在本锁语料内（判据实参恒为三个简单项）；
            // 若将来出现泛型实参，需换成真正的 token 扫描，不得靠字符猜。
            var list = new System.Collections.Generic.List<string>();
            int depth = 0;
            int start = 0;
            for (int i = 0; i < args.Length; i++)
            {
                char c = args[i];
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 0)
                {
                    list.Add(args.Substring(start, i - start));
                    start = i + 1;
                }
            }
            list.Add(args.Substring(start));
            return list;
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
