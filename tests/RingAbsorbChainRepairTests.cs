using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 端内回归实锤的两个存量宿主缺陷修复锁（背包魂环吸收链）：
    //   B2 吞环 —— Absorb / CompleteShock 用「m_stack 未下降」判 RemoveItem 成败，而原版整栈移除不归零 m_stack，
    //              成功路径因此被判失败：环已离包 + 拒绝吸收 = 吞环（docs/参数契约.md §8.11 O1 根因）。
    //   B1 秒断 —— TickAbsorbMachine 的 else-if 中断分支在「地面引用为空」时无条件中断，背包 H 键读条第一帧即断。
    //
    // 测试分层：
    //   * B1 的「目标引用丢失」判定已下沉 Core（SoulAbsorbTargetRules），离线真值表可直接测语义；
    //   * B2 的判定本质是「引擎 RemoveItem 返回值直通」，提纯成 Core 函数只会得到恒等包装（不产生新语义），
    //     因此以源码锁为准——锁「旧 m_stack 判据不得复活」+「返回值判据必须存在」。
    [Collection("StaticRuntimeState")]
    public sealed class RingAbsorbChainRepairTests
    {
        // ---------- 1. Core 判据：读条期目标引用丢失（B1） ----------

        [Theory]
        [InlineData(true, true, false, false)]   // 地面吸收 + 仍持有地面引用（背包引用可残留）→ 不中断
        [InlineData(true, false, true, true)]    // 地面吸收 + 地面引用丢失（即使背包引用在）→ 中断
        [InlineData(false, false, true, false)]  // 背包吸收 + 仍持有背包环引用（地面引用恒空）→ 不中断（B1 修复点）
        [InlineData(false, true, false, true)]   // 背包吸收 + 背包环引用丢失（即使地面引用残留）→ 中断
        public void TargetLost_TruthTable_DistinguishesGroundAndInventorySources(
            bool isGroundLoot, bool hasGroundDropReference, bool hasInventoryRingReference, bool expectedLost)
        {
            Assert.Equal(expectedLost, SoulAbsorbTargetRules.TargetLost(
                isGroundLoot, hasGroundDropReference, hasInventoryRingReference));
        }

        [Fact]
        public void TargetLost_InventoryReadWithoutGroundReference_IsNotInterrupted()
        {
            // B1 端内实锤的精确形状：背包吸收全程 s_absorbGroundDrop == null。
            // 旧宿主只看地面引用 → 判定「丢目标」→ 读条第一帧中断；修复后必须保持读条。
            Assert.False(SoulAbsorbTargetRules.TargetLost(false, false, true));
        }

        [Fact]
        public void TargetLost_GroundDropVanishedWhileInventoryReferenceLingers_IsInterrupted()
        {
            // 反向不可漏：地面环被他人收取/销毁时，残留的背包环引用不得掩盖地面目标丢失（避免读条空转）。
            Assert.True(SoulAbsorbTargetRules.TargetLost(true, false, true));
        }

        // ---------- 2. 源码锁 B2：RemoveItem 成败判据（Absorb + CompleteShock 同口径） ----------

        [Fact]
        public void SourceLock_SoulRingNeverJudgesRemoveSuccessByStackDelta()
        {
            string source = ReadSource("src", "SoulRing.cs");

            // 病灶形态一网打尽：不再允许任何「移除前快照 + 比较前值」的堆叠差判据存在于此文件。
            Assert.DoesNotContain("stackBefore", source);
            Assert.DoesNotContain("m_stack >=", source);
        }

        [Fact]
        public void SourceLock_AbsorbInventoryPathUsesRemoveItemReturnValue()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string body = ExtractMethodBody(source, "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)");

            Assert.Contains("!inv.RemoveItem(ring, 1)", body);
            // 失败文案保留（玩家可见口径不变），且只能出现在「返回值 false ⇒ 环仍在包内」这一条通道上
            Assert.Contains("移除魂环失败，请重试", body);
            Assert.DoesNotContain("stackBefore", body);
            Assert.DoesNotContain("m_stack >=", body);

            int idxRemove = body.IndexOf("!inv.RemoveItem(ring, 1)", StringComparison.Ordinal);
            int idxAbsorbYear = body.IndexOf("return AbsorbYear(", StringComparison.Ordinal);
            Assert.True(idxRemove >= 0 && idxAbsorbYear >= 0, "Absorb 的移除/吸收调用结构变了，源码锁失效，需同步更新本测试");
            // 顺序红线：先移除（可失败则退）再吸收
            Assert.True(idxRemove < idxAbsorbYear, "必须先判定移除结果再 AbsorbYear（否则失败路径仍会白涨环）");
        }

        [Fact]
        public void SourceLock_CompleteShockUsesSameRemoveItemReturnCriterion()
        {
            string source = ReadSource("src", "SoulRing.cs");
            string body = ExtractMethodBody(source, "private static void CompleteShock(Player p, SoulState soul)");

            Assert.Contains("if (!inv.RemoveItem(ring, 1))", body);
            Assert.Contains("AbortShock(\"移除魂环失败\", p)", body);
            Assert.DoesNotContain("stackBefore", body);
            Assert.DoesNotContain("m_stack >=", body);

            int idxRemove = body.IndexOf("if (!inv.RemoveItem(ring, 1))", StringComparison.Ordinal);
            int idxClear = body.IndexOf("ClearShockState();", StringComparison.Ordinal);
            Assert.True(idxRemove >= 0 && idxClear >= 0, "CompleteShock 的移除/清态结构变了，源码锁失效，需同步更新本测试");
            // 移除失败必须走 AbortShock（保留震荡会话的清理），成功才 ClearShockState + AbsorbYear
            Assert.True(idxRemove < idxClear, "移除判定必须在 ClearShockState 之前（否则失败路径会先清掉会话再报错）");
        }

        // ---------- 3. 源码锁 B1：读条中断分支必须按吸收源判定 ----------

        [Fact]
        public void SourceLock_TickAbsorbMachineInterruptBranchChecksAbsorbSource()
        {
            string source = ReadSource("src", "DouluoDalu.cs");
            string body = ExtractMethodBody(source, "private void TickAbsorbMachine(Player player, SoulState soul, bool forceInterrupt)");

            // 锁条件原文：分支必须把「吸收源 + 背包环引用」一起交给 Core 判据（不得只看地面引用）。
            Assert.Contains("SoulAbsorbTargetRules.TargetLost(s_absorbMachine.IsGroundLoot, s_absorbGroundDrop != null, s_absorbRing != null)", body);

            string branch = ExtractElseIfBranch(body);
            Assert.False(string.IsNullOrEmpty(branch), "找不到读条期目标丢失的 else-if 分支，源码锁失效，需同步更新本测试");
            Assert.Contains("SoulAbsorbTargetRules.TargetLost(", branch);
            Assert.Contains("s_absorbRing != null", branch);
            Assert.Contains("s_absorbMachine.IsGroundLoot", branch);
            // 该分支内只允许一处中断赋值，且必须位于判据之后（防「先无条件中断再补判据」式的假修复）
            Assert.Equal(1, CountOf(branch, "interrupted = true"));
            Assert.True(
                branch.IndexOf("SoulAbsorbTargetRules.TargetLost(", StringComparison.Ordinal)
                    < branch.IndexOf("interrupted = true", StringComparison.Ordinal),
                "中断赋值不得先于目标丢失判据");
        }

        [Fact]
        public void SourceLock_TickAbsorbMachineStillInterruptsOnGroundDropConsumed()
        {
            string source = ReadSource("src", "DouluoDalu.cs");
            string body = ExtractMethodBody(source, "private void TickAbsorbMachine(Player player, SoulState soul, bool forceInterrupt)");

            // 地面/中断原语义不得因 B1 修复被削弱：掉落被他人收取仍立即中断。
            Assert.Contains("if (SoulRing.IsGroundDropConsumed(s_absorbGroundDrop)) interrupted = true;", body);
            Assert.Contains("bool interrupted = forceInterrupt || player.IsDead() || cancel || player.InDodge() || player.IsStaggering() || player.InMinorAction();", body);
            // 全方法里「置中断」只剩这两处：硬中断组合 + 地面掉落失效；其余一律经 Core 判据。
            Assert.Equal(2, CountOf(body, "interrupted = true"));
        }

        // ---------- helpers ----------

        private const string ReadBranchSignature = "else if (phase == SoulAbsorbPhase.NormalAbsorb || phase == SoulAbsorbPhase.ShockAbsorb)";

        // 截取「读条期目标引用丢失」else-if 的整段分支体（从签名到 SoulAbsorbTick tick = 之间）
        /// <summary>锚点切块委托 tests/SourceLockKit.cs 单源（配平跳过字面量/注释花括号；未找到锚点或未闭合照旧显式失败）。</summary>
        private static string ExtractElseIfBranch(string methodBody)
        {
            return SourceLockKit.ExtractBracedBlockAfter(methodBody, ReadBranchSignature, "else-if 分支体");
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
