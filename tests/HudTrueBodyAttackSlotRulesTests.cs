using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 真身攻击模板 · **HUD 说真话**锚（尘 2026-12-07 端内实测拍板）。
    ///
    /// <para>被锁的缺陷原貌（截图确认）：巨魔真身 HUD 三个槽写着旧映射表的名字
    /// 「Z 震地 / B 抓取 / N 山崩」（`B08_A03a` / `B08_A07a` / `B08_A08a`），但**执行**走的是怪物 prefab
    /// 攻击池：槽 1 → 池第 3 招 `troll_throw`（放得出），槽 2/3 → 池第 4/5 招**不存在**（提示「没有技能」）。
    /// 玩家看到三个技能、点下去两个是空的 —— HUD 与实际执行是两套东西。</para>
    ///
    /// <para>本文件两半：**前半**是 Core 纯函数的离线行为锁（可直接构造池，能真正跑起来）；
    /// **后半**是宿主面源码锁（`DouluoHud` 带 Unity 依赖跑不了行为，只能钉文本不变量）。</para>
    /// </summary>
    public sealed class HudTrueBodyAttackSlotRulesTests
    {
        // ============================================================================================
        // 一、Core 映射：HUD 槽位 → 池下标
        // ============================================================================================

        /// <summary>造一条模板（只有名字与下标对本单有意义，其余给典型近战值）。</summary>
        private static MonsterAttackTemplate Atk(string weapon, int index)
        {
            return new MonsterAttackTemplate(weapon, index, "attack" + index, 2f, 0.6f, 90f, 0f,
                false, MonsterAttackKind.Horizontal, 0, 0);
        }

        /// <summary>按给定武器名造一整池（下标自增，与 `BeastAttackPool` 的产出同形）。</summary>
        private static IReadOnlyList<MonsterAttackTemplate> Pool(params string[] weapons)
        {
            var list = new MonsterAttackTemplate[weapons.Length];
            for (int i = 0; i < weapons.Length; i++) list[i] = Atk(weapons[i], i);
            return list;
        }

        /// <summary>
        /// **派单要求核实的那条**：左键占池下标 0、右键占 1 ⇒ HUD 槽 N = 池下标 N+1。
        /// 与执行侧同一把尺（`MonsterAttackTimingRules.SlotIndexForKey`：-1→0、-2→1、槽 N→2+(N-1)）。
        /// </summary>
        [Fact]
        public void HudSlot_MapsToPoolIndex_OffsetByLeftAndRightMouse()
        {
            // 正向量：槽 1..6 → 2..7
            for (int slot = 1; slot <= 6; slot++)
            {
                Assert.Equal(slot + 1, HudTrueBodyAttackSlotRules.TemplateIndexForHudSlot(slot));
            }

            // 交叉核实（防两侧各写一套偏移）：同一个「槽 N」在**执行侧**算出来的池下标必须与 HUD 侧相等。
            for (int slot = 1; slot <= 6; slot++)
            {
                Assert.Equal(
                    MonsterAttackTimingRules.SlotIndexForKey(slot),
                    HudTrueBodyAttackSlotRules.TemplateIndexForHudSlot(slot));
            }

            // 左/右键确实占掉了 0 与 1（所以槽 1 不是第 1 招而是第 3 招）
            Assert.Equal(0, MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.LeftKey));
            Assert.Equal(1, MonsterAttackTimingRules.SlotIndexForKey(MonsterAttackTimingRules.HeavyKey));
            Assert.Equal(MonsterAttackTemplateRules.FirstSlotAttackIndex,
                HudTrueBodyAttackSlotRules.TemplateIndexForHudSlot(1));
        }

        /// <summary>越界槽位 → -1（**不许**兜底成 0：兜底会给空槽显示第 1 招的名字，正是本单要消灭的假话）。</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(int.MinValue)]
        [InlineData(int.MaxValue)]
        public void TemplateIndex_OutOfRange_ReturnsMinusOne(int slot)
        {
            Assert.Equal(-1, HudTrueBodyAttackSlotRules.TemplateIndexForHudSlot(slot));
        }

        // ============================================================================================
        // 二、Core 取名：招数不够就如实留空（不补不凑）
        // ============================================================================================

        /// <summary>
        /// **复刻尘的巨魔现场**：池只有 3 招 ⇒ 槽 1 显示池第 3 招真名，槽 2/3 返回 null（落空槽）。
        /// 这正是「三个槽里两个点下去是空的」在数据层的形状。
        /// </summary>
        [Fact]
        public void TrollScenario_ThreeMoves_Slot1NamedRestEmpty()
        {
            var pool = Pool("troll_punch", "troll_groundslam", "troll_throw");

            Assert.Equal("troll_throw", HudTrueBodyAttackSlotRules.ResolveName(pool, 1));
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(pool, 2)); // 池第 4 招不存在
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(pool, 3)); // 池第 5 招不存在
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(pool, 4));
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(pool, 5));
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(pool, 6));
        }

        /// <summary>满池 8 招：槽 1..6 各自取到池下标 2..7 的真名，逐条对齐。</summary>
        [Fact]
        public void FullPool_SixSlotsNamedFromPoolTail()
        {
            var pool = Pool("m0", "m1", "m2", "m3", "m4", "m5", "m6", "m7");

            Assert.Equal("m2", HudTrueBodyAttackSlotRules.ResolveName(pool, 1));
            Assert.Equal("m3", HudTrueBodyAttackSlotRules.ResolveName(pool, 2));
            Assert.Equal("m4", HudTrueBodyAttackSlotRules.ResolveName(pool, 3));
            Assert.Equal("m5", HudTrueBodyAttackSlotRules.ResolveName(pool, 4));
            Assert.Equal("m6", HudTrueBodyAttackSlotRules.ResolveName(pool, 5));
            Assert.Equal("m7", HudTrueBodyAttackSlotRules.ResolveName(pool, 6));
        }

        /// <summary>名字一律来自 `SourceName`（武器名），**不是**动画名：动画名是 "attackN"，取错就会全池同形。</summary>
        [Fact]
        public void ResolveName_UsesSourceName_NotAnimation()
        {
            var pool = Pool("troll_throw");
            // 池只有 1 招 ⇒ 槽 1 需要下标 2，拿不到；这里改从下标 0 的直接对照说明来源
            Assert.NotEqual("attack0", pool[0].SourceName);
            Assert.Equal(0, pool[0].Index);
            Assert.Equal("troll_throw", pool[0].SourceName);
            Assert.Equal("attack0", pool[0].AnimationBase);
        }

        /// <summary>池为 null / 空池 → null（宿主先短路，Core 也不许抛）。</summary>
        [Fact]
        public void ResolveName_NullOrEmptyPool_ReturnsNull()
        {
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(null, 1));
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(new MonsterAttackTemplate[0], 1));
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(Pool("a", "b"), 1));
        }

        /// <summary>
        /// 名字空白 ⇒ 也按空槽（`MonsterAttackTemplate` 构造会把 null 归一成空串；空串进 HUD 与
        /// 「有招但无名」难以区分，宁可显示空槽也不显示一格什么都没有的「技能」）。
        /// </summary>
        [Fact]
        public void ResolveName_BlankSourceName_TreatedAsEmpty()
        {
            var pool = new MonsterAttackTemplate[]
            {
                Atk("", 0), Atk("   ", 1), Atk("real", 2)
            };
            Assert.Equal("real", HudTrueBodyAttackSlotRules.ResolveName(pool, 1));
            // 把 real 换成空白，槽 1 必须变空
            var blankTail = new MonsterAttackTemplate[]
            {
                Atk("a", 0), Atk("b", 1), Atk("   ", 2)
            };
            Assert.Null(HudTrueBodyAttackSlotRules.ResolveName(blankTail, 1));
        }

        // ============================================================================================
        // 三、Core CD 分母：必须与执行侧记账同源
        // ============================================================================================

        /// <summary>
        /// 槽 1..6 的冷却分母 = `MonsterAttackTimingRules.CooldownSecondsForSlot(池下标)`（左键节奏 0.9s）。
        /// 交叉核实写法：**不写死 0.9**，而是拿执行侧同一个函数的输出对齐 —— 将来谁调了节奏，这条自动跟随，
        /// 只有「HUD 另读一份数」才会红。
        /// </summary>
        [Fact]
        public void BaseCd_MatchesExecutionLedger()
        {
            for (int slot = 1; slot <= 6; slot++)
            {
                int index = HudTrueBodyAttackSlotRules.TemplateIndexForHudSlot(slot);
                Assert.Equal(MonsterAttackTimingRules.CooldownSecondsForSlot(index),
                    HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(slot));
            }
            // 槽位恒走「左键节奏」而不是右键重击节奏（3.0s）：槽技不是重击
            Assert.Equal(TrueBodyInputRules.ActionCdLeftSeconds, HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(1));
            Assert.NotEqual(TrueBodyInputRules.ActionCdHeavySeconds, HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(2));
        }

        /// <summary>越界槽位分母 → 0（调用方本就该早退；抛异常会把 HUD 刷新整帧打断）。</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(7)]
        [InlineData(-5)]
        public void BaseCd_OutOfRange_ReturnsZero(int slot)
        {
            Assert.Equal(0f, HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(slot));
        }

        // ============================================================================================
        // 四、Core 三重门
        // ============================================================================================

        /// <summary>三重门：回退开关 && 适用范围 && 池非空，缺一即回落旧名。</summary>
        [Theory]
        [InlineData(true, true, 3, true)]     // 正常兽系 + 有池 ⇒ 池名
        [InlineData(false, true, 3, false)]   // **回退开关关** ⇒ 旧名（必须真的能回退）
        [InlineData(true, false, 3, false)]   // 黑名单兽 / 器 / 辅助 ⇒ 旧名（Boss BA5 起 appliesTo=true，纯函数口径不变）
        [InlineData(true, true, 0, false)]    // **池空 ⇒ 整魂回落旧路径** ⇒ 旧名
        [InlineData(false, false, 0, false)]
        public void ShowsPoolName_ThreeWayGate(bool useTemplateAttacks, bool appliesTo, int count, bool expected)
        {
            Assert.Equal(expected, HudTrueBodyAttackSlotRules.ShowsPoolName(useTemplateAttacks, appliesTo, count));
        }

        /// <summary>适用范围门的实名核对（BA5 反转：Boss 进池门；22 兽 true 不变；空/小写仍 false）。</summary>
        [Fact]
        public void AppliesTo_BossTrueBeastTrue()
        {
            Assert.True(MonsterAttackTemplateRules.AppliesTo("B08"));   // 巨魔
            Assert.True(MonsterAttackTemplateRules.AppliesTo("S01"));   // BA5（K-B1）：Boss 进池门
            Assert.False(MonsterAttackTemplateRules.AppliesTo(""));
            Assert.False(MonsterAttackTemplateRules.AppliesTo("b08"));  // 小写不做兜底（口径单源）
        }
    }

    /// <summary>
    /// 宿主面源码锁：`DouluoHud` 与 `ConsoleCommands` 带 Unity 依赖，离线跑不了行为 ⇒ 钉文本不变量。
    /// 锁的是「本单改的那一条接入点」与「明确不许动的那一处」。
    /// </summary>
    public sealed class HudTrueBodyAttackSlotHostLockTests
    {
        /// <summary>
        /// 锁①：真身期取名处**真的**接了模板分支，且分支在旧映射表之前（后写的赋值会覆盖先写的 ⇒
        /// 顺序错了就等于没接）。锚定的是 `FillTemplateSlot(input, templatePool, slot);` 与
        /// 紧随其后的 `else if (binding != null && (binding.Value.IsMechanic || !binding.Value.IsGap))`。
        /// </summary>
        [Fact]
        public void SourceLock01_HudNamesSlotsFromPoolBeforeLegacyMapping()
        {
            string hud = ReadSource("src", "DouluoHud.cs");

            Assert.Contains("BeastAttackPoolSet templatePool = TemplateAttackPoolForHud(soul);", hud, System.StringComparison.Ordinal);
            Assert.Contains("FillTemplateSlot(input, templatePool, slot);", hud, System.StringComparison.Ordinal);

            int call = hud.IndexOf("TemplateAttackPoolForHud(soul);", System.StringComparison.Ordinal);
            int fill = hud.IndexOf("FillTemplateSlot(input, templatePool, slot);", System.StringComparison.Ordinal);
            int legacy = hud.IndexOf("input.SkillName = binding.Value.ActionName;", System.StringComparison.Ordinal);

            Assert.True(call > 0, "必须调用 TemplateAttackPoolForHud");
            Assert.True(fill > call, "FillTemplateSlot 必须在取池之后");
            Assert.True(legacy > fill, "旧映射表取名必须在模板分支之后（否则覆盖关系反了）");
        }

        /// <summary>
        /// 锁②：**双门**（去重后是三重门）必须都在。
        /// 宿主侧只允许经 `HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, applies, count)`
        /// 一次问清 —— 三个 `&&` 散在 HUD 里迟早被谁改成两个。
        /// </summary>
        [Fact]
        public void SourceLock02_GateIsSingleCallWithBothSwitches()
        {
            string hud = ReadSource("src", "DouluoHud.cs");

            Assert.Contains(
                "if (!HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, applies, count)) return null;",
                hud, System.StringComparison.Ordinal);
            // 回退开关与适用范围门逐字在场（防被替换成等价但不带开关的写法）
            Assert.Contains("TrueBodyInput.UseTemplateAttacks", hud, System.StringComparison.Ordinal);
            Assert.Contains("MonsterAttackTemplateRules.AppliesTo(soul.SoulId)", hud, System.StringComparison.Ordinal);

            string rules = ReadSource("src", "Core", "HudTrueBodyAttackSlotRules.cs");
            Assert.Contains("return useTemplateAttacks && appliesTo && templateCount > 0;", rules, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁③：**不适用就不问池**。字面量 `applies ? Get : null` 保留（BA5 起 Boss applies=true 问池正是所需，
        /// 过渡态兽侧单行暂代 Boss 第三形态，第三形态归 BA8）；否则不适用魂也会触发一遍 prefab 读池（性能与归因都是坑）。
        /// </summary>
        [Fact]
        public void SourceLock03_PoolNotQueriedWhenNotApplicable()
        {
            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("BeastAttackPoolSet pool = applies ? BeastAttackPool.Get(soul.SoulId) : null;",
                hud, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁④：**槽 7（真身本身）渲染未动**。真身方槽必须在模板分支之前早退，且只出现一处。
        /// </summary>
        [Fact]
        public void SourceLock04_TrueBodySlotSevenRenderUntouched()
        {
            string hud = ReadSource("src", "DouluoHud.cs");

            Assert.Equal(1, CountOf(hud, "RenderTrueBodySlot(i, slot, soul);"));
            Assert.Contains("if (TrueBodyInput.IsActive && slot != 7)", hud, System.StringComparison.Ordinal);

            int slot7 = hud.IndexOf("RenderTrueBodySlot(i, slot, soul);", System.StringComparison.Ordinal);
            int fill = hud.IndexOf("FillTemplateSlot(input, templatePool, slot);", System.StringComparison.Ordinal);
            Assert.True(slot7 > 0 && slot7 < fill, "槽 7 的方槽渲染必须在模板取名之前早退（不被本单覆盖）");
            // 真身方槽的 Core 判定只存在一处（本单只读地验证它没被拆成两份）
            Assert.Equal(1, CountOf(hud, "HudViewModel.ComputeTrueBodyBadge("));
        }

        /// <summary>
        /// 锁⑤：**空槽走既有 Empty 渲染**，不是本单另画一套灰格：`ComputeSlot` 的空名分支原样在场，
        /// 且 HUD 的 Empty 分支仍然把名字文本清空。
        /// </summary>
        [Fact]
        public void SourceLock05_EmptySlotStillUsesExistingComputeSlotBranch()
        {
            string core = ReadSource("src", "Core", "HudViewModel.cs");
            Assert.Contains("if (string.IsNullOrEmpty(input.SkillName) || string.IsNullOrEmpty(input.Type))",
                core, System.StringComparison.Ordinal);
            Assert.Contains("view.State = HudSlotState.Empty;", core, System.StringComparison.Ordinal);

            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("case HudSlotState.Empty:", hud, System.StringComparison.Ordinal);

            // 模板分支**不写空名占位**（写 \"\" 也算写了 ⇒ 必须靠「什么都不写」保持调用方初值）
            string rules = ReadSource("src", "Core", "HudTrueBodyAttackSlotRules.cs");
            Assert.DoesNotContain("input.SkillName", rules, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑥：**回退开关真的能回退**。旧映射表那条赋值必须还在（本单是「加分支」，不是「换实现」），
        /// 且模板分支的开关就是同一颗 `TrueBodyInput.UseTemplateAttacks`（不是另立一颗影子开关）。
        /// </summary>
        [Fact]
        public void SourceLock06_LegacyNamingKeptForRollback()
        {
            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("input.SkillName = binding.Value.ActionName;", hud, System.StringComparison.Ordinal);
            Assert.Contains("TrueBodyInput.BaseCdSeconds(soul.SoulId, slot);", hud, System.StringComparison.Ordinal);
            // 全仓只有一处定义 UseTemplateAttacks（禁影子开关）
            Assert.Equal(1, CountOf(ReadSource("src", "TrueBodyInput.cs"), "static readonly bool UseTemplateAttacks"));
        }

        /// <summary>
        /// 锁⑦：CD 环分母**不得**再用旧映射的 CSV cd 配模板招名。
        /// 模板格必须读 `HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds`，而该函数内部只允许走
        /// `MonsterAttackTimingRules.CooldownSecondsForSlot`（执行侧记账的同一函数）。
        /// </summary>
        [Fact]
        public void SourceLock07_TemplateSlotCooldownDenominatorSharesLedgerSource()
        {
            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("input.BaseCd = HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(slot);",
                hud, System.StringComparison.Ordinal);

            string rules = ReadSource("src", "Core", "HudTrueBodyAttackSlotRules.cs");
            Assert.Contains("MonsterAttackTimingRules.CooldownSecondsForSlot(TemplateIndexForHudSlot(slot))",
                rules, System.StringComparison.Ordinal);
            // Core 侧零 Unity / 零 BepInEx（本仓 Core 工程铁律）：钉 using，不钉注释（注释里会提到这些名字）
            Assert.DoesNotContain("using UnityEngine", rules, System.StringComparison.Ordinal);
            Assert.DoesNotContain("using BepInEx", rules, System.StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", rules, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑧（B9/P3 同步 · M-4 生死线）：ConsoleCommands 的**兽侧**真身回显改「普攻键轮播整池」，判据仍走 Core 单源。
        /// <para>为什么不再钉 `SlotIndexForKey(key)`（M-4）：B9 后兽侧回显逐条遍历池下标、不再做「按键→池下标」换算，
        /// `SlotIndexForKey` 在全仓已**零活调用点**（B3 游标接管了那层换算，T-01 只留函数本体不删）——继续要求
        /// 它出现在 ConsoleCommands 等于逼施工方留一个假调用点。故本条按新形态重钉：①回显逐条遍历池下标、取招
        /// 走 Core `ResolveForSlot`；②新叫法取 Core 常量 `BeastAttackKeyLabel`；③真身门回显仍消费 Core 三态判据
        /// （`Decide`/`ToWire`，N-08 同源）；④负向锁：ConsoleCommands 活代码里不得再出现 `SlotIndexForKey`。</para>
        /// </summary>
        [Fact]
        public void SourceLock08_TrueBodyProbeEchoesCarouselFromCore_NoSlotIndexForKey()
        {
            string cmd = ReadSource("src", "ConsoleCommands.cs");
            string code = SourceLockKit.StripComments(cmd);
            Assert.True(ConsoleCarouselEchoInvariant(code),
                "B9：dd_truebody/dd_trueinput 兽侧必须按池下标轮播回显（PoolCarouselText＋PoolMoveName(pool, i)＋Core ResolveForSlot），"
                + "且不得再调 SlotIndexForKey");
            // 实质保护保留：真身门回显仍消费 Core 三态判据（与 Prefix 同源，N-08）
            Assert.Contains("TrueBodyAttackGateRules.ToWire(", code, System.StringComparison.Ordinal);
            Assert.Contains("TrueBodyAttackGateRules.Decide(", code, System.StringComparison.Ordinal);
            // 新叫法单源在 Core（探针不得自己写一遍字面量）
            Assert.Contains("MonsterAttackTimingRules.BeastAttackKeyLabel", code, System.StringComparison.Ordinal);
            // 负向锁：M-4 —— 全仓零活调用点，禁为过锁补假调用点
            Assert.DoesNotContain("SlotIndexForKey", code, System.StringComparison.Ordinal);

            // 变异反例 A：回显改回按按键写死单招（不再逐条遍历池下标）⇒ 不变量判红
            string mutatedA = code.Replace("PoolMoveName(pool, i)", "PoolMoveName(pool, MonsterAttackTimingRules.LeftKey)");
            Assert.False(ConsoleCarouselEchoInvariant(mutatedA), "变异 A：写死键位而不是逐条遍历池 ⇒ 必须抓出");
            // 变异反例 B：取招改回经 SlotIndexForKey（M-4 假调用点）⇒ 负向锁必须抓出
            string mutatedB = code.Replace("MonsterAttackTemplateRules.ResolveForSlot(pool.Templates, index)",
                "MonsterAttackTemplateRules.ResolveForSlot(pool.Templates, MonsterAttackTimingRules.SlotIndexForKey(index))");
            Assert.False(ConsoleCarouselEchoInvariant(mutatedB), "变异 B：补回 SlotIndexForKey 假调用点 ⇒ 必须抓出");
        }

        /// <summary>锁⑧的判据体（提成纯函数：真实源码必真、变异字符串必假）。</summary>
        private static bool ConsoleCarouselEchoInvariant(string code)
        {
            return code.Contains("PoolCarouselText(pool)", System.StringComparison.Ordinal)
                && code.Contains("PoolCarouselText(beastPool)", System.StringComparison.Ordinal)
                && code.Contains("PoolMoveName(pool, i)", System.StringComparison.Ordinal)
                && code.Contains("MonsterAttackTemplateRules.ResolveForSlot(pool.Templates, index)", System.StringComparison.Ordinal)
                && !code.Contains("SlotIndexForKey", System.StringComparison.Ordinal);
        }

        // ---------- 辅助 ----------

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, System.StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
