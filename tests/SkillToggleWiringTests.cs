using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G45 开关技 · G27-C1 片：**宿主接线**的锁（Core 真值表在 SkillToggleRulesTests / RuntimeTests）。
    ///
    /// 为什么这一片用源码锁而不是跑真机：宿主入口在 Unity 层（Player/SoulState/Time），tests 工程只引用
    /// Douluo.Dalu.Core；跑不了就**锁结构**——与 G36 P1-1「豁免必须在门内/门前可达」、G24 C4-3、
    /// G45 C0 同款做法（可达性锁 + 单源锁 + 禁止第二份公式）。
    ///
    /// 锁面：
    ///   ① OFF 必须在冷却门**之前**且**早于**一切门禁/扣费（可达性 + 绕过语义）；
    ///   ② 开关技 ON 不写 CD；关闭时写完整 CD（尘 2026-12-21 拍板 A；禁旧「退剩余 CD×ratio」）；ticker 自己永不直写 CD；
    ///   ③ ON 在 castOk 之后 Enter；
    ///   ④ ticker 挂点紧跟 BeastForm.Tick；四类强制退出原因全部在案；
    ///   ⑤ 账本/旁表清场点与定义库/退世界链同源（旁表不随退世界清，否则重生后关闭效果永久失效）；
    ///   ⑥ 缺省（未声明 toggle）三个入口全部首行早退 ⇒ 旧瞬发路径逐字节不变；
    ///   ⑦ 增益前缀单源（禁宿主手写 "skill:" + id + ":"）。
    /// </summary>
    // 静态面：六、Core 侧管线两例真写 SkillToggleRuntime 全局账本（Enter/Exit/TryCollectDrain/ClearAll）
    // ⇒ 归 "StaticRuntimeState" 串行域（merger M-N1：无属性时与 RuntimeTests 并行曾复现 Dictionary 竞态红）。
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleWiringTests
    {
        private const string SkillSystemPath = "src/SkillSystem.cs";

        private static string SkillSystemSource()
        {
            return StripComments(ReadSource(SkillSystemPath));
        }

        // ============================================================================================
        // 一、OFF 可达性（必须在门之前）+ 绕过门禁/扣费
        // ============================================================================================


        [Fact]
        public void Off_RequiresEnabledToggleAndActiveState()
        {
            string body = SourceLockKit.ExtractMethodBodyCode(SkillSystemSource(), "private static bool TryHandleToggleOff");
            Assert.Contains("SkillToggleRules.ToConfig(", body, StringComparison.Ordinal);
            Assert.Contains("!spec.Openable", body, StringComparison.Ordinal);
            // 不是（v3）开关技 ⇒ 交到域载体关域入口（片 4c-3 C2：v4 无 extras.toggle，开关期由 zone 层承载）
            Assert.Contains("TryHandleZoneToggleOff(", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleRuntime.TryGet(", body, StringComparison.Ordinal); // 未开启 ⇒ 交回 ON 全链/域入口
            Assert.Contains("!SkillToggleRules.ShouldAllowOff(", body, StringComparison.Ordinal); // 0.4s 守卫
        }

        // ============================================================================================
        // 二、退 CD 口径（只 SetCooldownAfterCdr；ticker 不退）
        // ============================================================================================

        [Fact]
        public void Off_WritesFullCooldown_NoRefund()
        {
            string body = SourceLockKit.ExtractMethodBodyCode(SkillSystemSource(), "private static bool TryHandleToggleOff");
            // 尘 2026-12-21 拍板 A（新口径同步）：旧「退剩余 CD × off_cd_ratio 走 SetCooldownAfterCdr」已废——
            // ON 不写 CD，关闭这一刻写**完整 CD**（单源写点 ApplyToggleEndCooldown → soul.SetCooldown 吃 CDR+精调乘区）
            Assert.DoesNotContain("SkillToggleRules.RefundSeconds(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillToggleRules.RemainingAfterOff(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.SetCooldownAfterCdr(", body, StringComparison.Ordinal);
            // 禁手写 remaining*(1-ratio) 第二份公式
            Assert.DoesNotContain("1f - ", body, StringComparison.Ordinal);
            Assert.DoesNotContain("1f-", body, StringComparison.Ordinal);
            // 完整 CD 经单源写点（不在 OFF 体内裸写 SetCooldown）
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, skill.Order, SkillToggleExitReason.Manual);", body, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.SetCooldown(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Off_RemovesOwnBuffsBeforeOffPayloads()
        {
            // M3（规格 §3.3/§3.7）：摘除口径已收口到 RemoveToggleOwnedState（增益前缀 + empower 窗口一份实现）。
            // 本锁保留两件事：①「先摘后跑 off 载荷」的顺序；②前缀禁宿主手写。
            string body = SourceLockKit.ExtractMethodBodyCode(SkillSystemSource(), "private static bool TryHandleToggleOff");
            int remove = body.IndexOf("RemoveToggleOwnedState(", StringComparison.Ordinal);
            int payload = body.IndexOf("ExecuteToggleOffPayloads(", StringComparison.Ordinal);
            Assert.True(remove >= 0 && payload > remove, "必须先摘本技增益（及其 empower 窗口）再跑关闭载荷（否则会抹掉 off 载荷刚挂的增益）");
            Assert.DoesNotContain("RemoveBySourcePrefix(", body, StringComparison.Ordinal);   // 前缀摘除已收口到 helper（禁在 OFF 体内另写一份）
            Assert.DoesNotContain("\"skill:\"", body, StringComparison.Ordinal);   // 前缀单源，禁宿主手写
            Assert.Contains("SkillToggleRuntime.Exit(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Ticker_HandlesFourForcedExits_AndNeverWritesCooldownDirectly()
        {
            string body = SourceLockKit.ExtractMethodBodyCode(SkillSystemSource(), "public static void TickToggles");
            Assert.DoesNotContain("SetCooldown", body, StringComparison.Ordinal);      // ticker 自己不直写 CD
            // 尘 2026-12-21 拍板 A（新口径同步）：自然到期/资源尽由 ForceExitToggle 按 reason 门写完整 CD
            //（Core 判据 ShouldStartCooldownOnExit；死亡/换魂/定义卸载不写）
            Assert.Contains("ForceExitToggle(player, soul, snap.SkillId, verdict);", body, StringComparison.Ordinal);
            Assert.Contains("player.IsDead()", body, StringComparison.Ordinal);         // 死亡
            Assert.Contains("SkillToggleExitReason.SoulChanged", body, StringComparison.Ordinal);      // 换魂
            Assert.Contains("SkillToggleExitReason.DefinitionGone", body, StringComparison.Ordinal);   // 定义消失
            Assert.Contains("SkillToggleRules.ResolveTick(", body, StringComparison.Ordinal);          // 到期/资源尽裁决
            // 付得起与否的单源在 ResolveTick 内部（调 SkillToggleRules.CanAfford）⇒ 这里只锁裁决入口
            Assert.DoesNotContain("available - ", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleRuntime.TryCollectDrain(", body, StringComparison.Ordinal);
            Assert.Contains("PayToggleDrain(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Ticker_DrainPaysHpClampedToMinHpRemain()
        {
            string body = SourceLockKit.ExtractMethodBodyCode(SkillSystemSource(), "private static void PayToggleDrain");
            Assert.Contains("SkillCostRules.MinHpRemain", body, StringComparison.Ordinal);
            Assert.Contains("player.SetHealth(", body, StringComparison.Ordinal);
            Assert.Contains("player.UseStamina(", body, StringComparison.Ordinal);
            Assert.Contains("soul.Spirit", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 三、ON 进入点 + ticker 挂点
        // ============================================================================================

        [Fact]
        public void On_EntersLedgerAfterCastOk_NotBeforeChargeSettlement()
        {
            string src = SkillSystemSource();
            int enter = src.IndexOf("SkillToggleRuntime.Enter(player.GetInstanceID(), v2Plan.SkillId, skill.Order, soul.SoulId, Time.time)", StringComparison.Ordinal);
            Assert.True(enter >= 0, "CastSkill 里没有 ON 进入账本");
            int chargeSettle = src.IndexOf("if (castOk && SkillCastStateRuntime.ConsumeCharge(", StringComparison.Ordinal);
            Assert.True(chargeSettle > 0 && chargeSettle < enter, "ON 必须在扣层/结算之后（尘 2026-12-21 拍板：开关技 ON 不写 CD，改在开关结束时写）");
            // 必须被 castOk 守卫（失败/取消不进开关态）
            string window = src.Substring(enter - 260, 260);
            Assert.Contains("if (castOk)", window, StringComparison.Ordinal);
            Assert.Contains("toggleSpec != null && toggleSpec.Openable", window, StringComparison.Ordinal);
        }

        [Fact]
        public void Ticker_IsHookedNextToBeastFormTick()
        {
            string ddp = StripComments(ReadSource("src/DouluoDalu.cs"));
            int beast = ddp.IndexOf("BeastForm.Tick(player, soul);", StringComparison.Ordinal);
            int hook = ddp.IndexOf("SkillSystem.TickToggles(player, soul);", StringComparison.Ordinal);
            Assert.True(beast >= 0 && hook > beast, "ticker 必须挂在 BeastForm.Tick 之后（同一每帧块）");
            Assert.True(hook - beast < 400, "ticker 应紧邻 BeastForm.Tick（别挂到别的 Update 块里）");
        }

        // ============================================================================================
        // 四、清场链（账本随退世界；旁表随定义库，不随退世界）
        // ============================================================================================

        [Fact]
        public void ClearChain_LedgerOnWorldExit_RegistryOnDefinitionReload()
        {
            string src = SkillSystemSource();
            string reset = SourceLockKit.ExtractMethodBodyCode(src, "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("SkillToggleRuntime.ClearAll();", reset, StringComparison.Ordinal);
            // 旁表不能随退世界清：重生不重载定义 ⇒ 清了会让关闭效果永久失效
            Assert.DoesNotContain("SkillTogglePayloadRegistry.Clear()", reset, StringComparison.Ordinal);

            // 定义库两条链（空库 + 异常回落）各清一次旁表与账本，且与 empower 同批（索引同一段）
            int firstClear = src.IndexOf("SkillTogglePayloadRegistry.Clear();", StringComparison.Ordinal);
            Assert.True(firstClear > 0, "定义库空库链缺旁表清场");
            Assert.True(src.IndexOf("SkillTogglePayloadRegistry.Clear();", firstClear + 1, StringComparison.Ordinal) > firstClear,
                "定义库异常回落链缺旁表清场");
            Assert.Contains("SkillTogglePayloadRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);", src, StringComparison.Ordinal);
            // 账本清场共三处：空库链 / 异常回落链 / ResetOnExitWorld（注释已被 StripComments 剔掉，按出现次数锁）
            int ledgerClears = 0;
            for (int at = src.IndexOf("SkillToggleRuntime.ClearAll();", StringComparison.Ordinal); at >= 0;
                 at = src.IndexOf("SkillToggleRuntime.ClearAll();", at + 1, StringComparison.Ordinal))
            {
                ledgerClears++;
            }
            Assert.Equal(3, ledgerClears);
        }

        // ============================================================================================
        // 五、缺省契约（未声明 toggle ⇒ 三个入口全部首行早退）
        // ============================================================================================

        [Fact]
        public void DefaultPath_AllThreeEntryPointsShortCircuit()
        {
            string src = SkillSystemSource();
            string off = SourceLockKit.ExtractMethodBodyCode(src, "private static bool TryHandleToggleOff");
            // 第一段就判 spec（null 或未开 ⇒ 交回旧施放链，或交到域载体关域入口 —— 片 4c-3 C2）
            int nullCheck = off.IndexOf("if (spec == null || !spec.Openable) return TryHandleZoneToggleOff(", StringComparison.Ordinal);
            Assert.True(nullCheck >= 0 && nullCheck < 200, "OFF 入口必须首段判 toggle 声明，未声明立刻交回旧链/域入口");
            Assert.Contains("plan.Extras != null ? plan.Extras.Toggle : null", off, StringComparison.Ordinal);

            string tick = SourceLockKit.ExtractMethodBodyCode(src, "public static void TickToggles");
            Assert.StartsWith("{", tick);
            // 片 4c-3（四审 A-new-4 R2）：执法点只 tick 真 toggle（域条目进 TickToggles 会被 v4 的
            // DefinitionGone 判据秒杀）；账本空 ⇒ 仍零开销。
            Assert.Contains("if (SkillToggleRuntime.CountTogglesOnly == 0) return;", tick, StringComparison.Ordinal);

            // ON：只有 spec.Openable 才 Enter（enabled=false 的显式声明同样不进开关态）
            int enter = src.IndexOf("SkillToggleRuntime.Enter(player.GetInstanceID()", StringComparison.Ordinal);
            string onWindow = src.Substring(enter - 320, 320);
            Assert.Contains("toggleSpec.Openable", onWindow, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、Core 侧「宿主时序」真值表（把 OFF 的三闸用账本 API 串一遍）
        // ============================================================================================

        [Fact]
        public void PipelineOnThenOff_HonorsGuardAndRefundGate()
        {
            const int owner = 424242;
            const string skillId = "CUST_TOGGLE_PIPE";
            try
            {
                var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, OffCdRatio = 0.5f });
                const float onAt = 1000f;

                // 首按 = ON：进账本
                Assert.True(SkillToggleRuntime.Enter(owner, skillId, 3, "W01", onAt));
                Assert.True(SkillToggleRuntime.IsActive(owner, skillId));

                // 同帧再按（0.1s）：守卫内 ⇒ 不许关，且不退 CD
                float onSeconds = onAt + 0.1f - onAt;
                Assert.False(SkillToggleRules.ShouldAllowOff(onSeconds));
                Assert.Equal(0f, SkillToggleRules.RefundSeconds(12f, spec.OffCdRatio, onSeconds));
                Assert.True(SkillToggleRuntime.IsActive(owner, skillId));

                // 0.5s 再按：可关但**不退**（MinOnSeconds 未到）
                onSeconds = 0.5f;
                Assert.True(SkillToggleRules.ShouldAllowOff(onSeconds));
                Assert.Equal(0f, SkillToggleRules.RefundSeconds(12f, spec.OffCdRatio, onSeconds));

                // 2s 再按：可关且退一半（12 × 0.5 = 6，写回 6）
                onSeconds = 2f;
                float refund = SkillToggleRules.RefundSeconds(12f, spec.OffCdRatio, onSeconds);
                Assert.Equal(6f, refund);
                Assert.Equal(6f, SkillToggleRules.RemainingAfterOff(12f, refund));

                // 关闭后账本必须空（否则下一按会被当成 OFF 而不是 ON）
                Assert.True(SkillToggleRuntime.Exit(owner, skillId));
                Assert.False(SkillToggleRuntime.IsActive(owner, skillId));
            }
            finally
            {
                SkillToggleRuntime.ClearAll();
            }
        }

        [Fact]
        public void PipelineTicker_ExpiresAndExhaustsWithoutRefund()
        {
            const int owner = 424243;
            const string skillId = "CUST_TOGGLE_TICK";
            try
            {
                var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 4f,
                    MaxDuration = 3f,
                    DrainResource = SkillResourceKind.Spirit,
                });
                Assert.True(SkillToggleRuntime.Enter(owner, skillId, 1, "W01", 100f));
                float sec;

                // 1s 拍子：够扣 ⇒ 收租 1s
                SkillToggleExitReason v = SkillToggleRules.ResolveTick(spec, 100f, 101f, 101f, 40f, out sec);
                Assert.Equal(SkillToggleExitReason.None, v);
                Assert.Equal(1f, sec);
                Assert.True(SkillToggleRuntime.TryCollectDrain(owner, skillId, 101f, out sec));

                // 资源不足一拍的量 ⇒ 强制退出（不退 CD，也不白扣这一拍）
                v = SkillToggleRules.ResolveTick(spec, 100f, 102f, 102f, 3.9f, out sec);
                Assert.Equal(SkillToggleExitReason.Exhausted, v);
                Assert.Equal(0f, sec);

                // 到期优先于收租
                v = SkillToggleRules.ResolveTick(spec, 100f, 103f, 103f, 40f, out sec);
                Assert.Equal(SkillToggleExitReason.Expired, v);
                Assert.Equal(0f, sec);
            }
            finally
            {
                SkillToggleRuntime.ClearAll();
            }
        }

        // ============================================================================================
        // 七、M3 · 关闭联退 empower 窗口（摘除点单源 + 单键口径）
        // ============================================================================================

        [Fact]
        public void ToggleOwnedStateRemoval_HasExactlyOnePrefixSite_AndTwoCallers()
        {
            string src = SkillSystemSource();

            // 锁① 本技增益前缀的摘除全仓恰 1 处，且在 helper 内（禁 OFF/ticker/强制退出各写一份）
            Assert.Equal(1, CountOccurrences(AllSrcText(), "RemoveBySourcePrefix(SkillToggleRules.BuffSourcePrefix("));
            string helper = SourceLockKit.ExtractMethodBodyCode(src, "private static void RemoveToggleOwnedState");
            Assert.Contains("RemoveBySourcePrefix(SkillToggleRules.BuffSourcePrefix(skillId))", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("\"skill:\"", helper, StringComparison.Ordinal);   // 前缀单源，禁手写

            // 锁② 摘除点调用恰 3：手动关断 + 强制退出 + 域/钩子条目结束的统一清理链
            //（片 4c-3③：CleanupSkillOwnedState；死亡/换魂/定义消失/资源尽仍共用同一份）
            Assert.Equal(3, CountOccurrences(src, "RemoveToggleOwnedState(player, soul, skillId)"));
        }

        [Fact]
        public void ToggleOwnedStateRemoval_ClearsEmpowerWindowOfThatSkillOnly()
        {
            string src = SkillSystemSource();
            string helper = SourceLockKit.ExtractMethodBodyCode(src, "private static void RemoveToggleOwnedState");

            // 锁③ empower 窗口走**单键** Remove；ClearOwner/ClearAll 会误杀同玩家其它技的在窗赋能态
            Assert.Contains("SkillEmpowerRuntime.Remove(player.GetInstanceID(), skillId)", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("ClearOwner", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("ClearAll", helper, StringComparison.Ordinal);
            // 全仓该单键调用恰 1 处（本 helper）；多一处就是旁路第二份口径
            Assert.Equal(1, CountOccurrences(AllSrcText(), "SkillEmpowerRuntime.Remove("));

            // 强制退出必须同用一份（否则死亡后窗口仍在：M3-3 变异守护）
            string force = SourceLockKit.ExtractMethodBodyCode(src, "private static void ForceExitToggle");
            Assert.Contains("RemoveToggleOwnedState(player, soul, skillId)", force, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string FileText(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return FileText(path);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>全仓 `src/**.cs` 原文拼接（全仓计数锁用；文件顺序确定 ⇒ 失败信息可复现）。</summary>
        private static string AllSrcText()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(srcRoot), "找不到源码根：" + srcRoot);
            var sb = new StringBuilder();
            string[] files = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                sb.Append(new UTF8Encoding(false).GetString(File.ReadAllBytes(files[i]))).Append('\n');
            }
            return SourceLockKit.StripComments(sb.ToString());
        }

        /// <summary>非重叠计数（锁「恰 N 处」用；不引入正则，免得踩转义与多行语义）。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            {
                count++;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
