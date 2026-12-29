using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 真身期长按真身键提前解除（尘 2026-12-07 拍板）：Core 纯规则 + 宿主接线源码锁。
    ///
    /// 两半：
    /// ① <see cref="TrueBodyHoldCancelRules"/> 的时长累计 / 阈值触发 / 非法值护栏 —— 全部可离线直测；
    /// ② 宿主 <c>src/TrueBodyHoldCancel.cs</c> 与主循环的接线锁 —— xUnit 工程只引用 Core（UnityEngine 进不来），
    ///    「读键走 ShortcutInput.IsHeld」「只有一处每帧调用」「Cast 两分支没被改」只能靠切片源码锁钉住。
    ///
    /// 关键语义（简报「实现要求」）：
    ///   · 短按（&lt; 1.5s）不触发；达阈值即触发（= 1.5s 也算）；
    ///   · 非真身期不累计、不触发；松开或真身结束 ⇒ 归零；
    ///   · 打字 / 模态窗打开 ⇒ 宿主拿到 keyHeld=false（IsHeld 的门），本层只认 keyHeld；
    ///   · 触发后宿主清零 ⇒ 按住不放不会连续调 EndTrueBody。
    /// </summary>
    public sealed class TrueBodyHoldCancelRulesTests
    {
        private const float Hold = TrueBodyHoldCancelRules.HoldSeconds;

        // ---------- ① Core 纯函数 ----------

        [Fact]
        public void HoldSeconds_IsTheAgreedOneAndAHalfSeconds()
        {
            // 阈值是拍板数（1.5s；尘 2026-12-07 二次拍板，从 0.6s 上调以免开身时多按一会儿就误关），
            // 改它必须同步本测试 —— 这就是「便于以后调整」的锚点。
            Assert.Equal(1.5f, TrueBodyHoldCancelRules.HoldSeconds);
        }

        [Fact]
        public void ShortPress_BelowThreshold_DoesNotCancel()
        {
            // 1.0s（2 × 0.5f，0.5/1.0 都是二进制精确值）仍不足阈值 1.5s
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, 0f, 0.5f);
            held = TrueBodyHoldCancelRules.Accumulate(true, true, held, 0.5f);
            Assert.Equal(1.0f, held, 3);
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, held, Hold));
        }

        [Fact]
        public void ExactThreshold_Cancels()
        {
            // 边界口径：>= 阈值即触发（1.5s 整点算「达阈值」）
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, Hold, Hold));
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, Hold + 0.0001f, Hold));
        }

        [Fact]
        public void AboveThreshold_Cancels_AndJustBelowDoesNot()
        {
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, Hold - 0.01f, Hold));
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, Hold + 0.01f, Hold));
            // 尘点名的边界数（1.49 不触发 / 1.51 触发）再显式钉一遍
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.49f, Hold));
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.51f, Hold));
        }

        [Fact]
        public void Accumulate_ReachesThreshold_OverThreeFramesOfHalfASecond()
        {
            // 3 × 0.5f 累加恰好落在 1.5f 这一格：端内同款「每帧 deltaTime」路径
            float held = 0f;
            for (int i = 0; i < 2; i++) held = TrueBodyHoldCancelRules.Accumulate(true, true, held, 0.5f);
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, held, Hold), "两帧（1.0s）不得触发");
            held = TrueBodyHoldCancelRules.Accumulate(true, true, held, 0.5f);
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, held, Hold), "三帧（1.5s）必须触发");
        }

        [Fact]
        public void NotTrueBodyActive_LongHold_NeverCancels()
        {
            // 非真身期：计时永远停在 0，长按也不触发（简报「非真身期不累计、不触发」）
            float held = 0f;
            for (int i = 0; i < 100; i++) held = TrueBodyHoldCancelRules.Accumulate(true, false, held, 0.2f);
            Assert.Equal(0f, held);
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(false, true, 999f, Hold));
        }

        [Fact]
        public void Release_ClearsAccumulatedTime()
        {
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, 0f, 0.5f);
            Assert.True(held > 0f);
            held = TrueBodyHoldCancelRules.Accumulate(false, true, held, 0.2f);
            Assert.Equal(0f, held);
            // 松手后再按必须从头累计：0.5s 进度不得残留成「瞬发」
            held = TrueBodyHoldCancelRules.Accumulate(true, true, held, 0.2f);
            Assert.Equal(0.2f, held, 3);
        }

        [Fact]
        public void TrueBodyEnds_ClearsAccumulatedTime()
        {
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, 0f, 0.5f);
            held = TrueBodyHoldCancelRules.Accumulate(true, false, held, 0.2f);
            Assert.Equal(0f, held);
        }

        [Fact]
        public void KeyNotHeld_DoesNotAccumulate_IsTheIsTypingGateShape()
        {
            // 宿主把「打字 / 模态窗打开」折成 IsHeld=false 传进来（Core 只认 keyHeld）：
            // 也就是 isTyping 期间本函数拿到的是 false ⇒ 不累计、进度归零（简报「isTyping 期间不累计」）。
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, 0f, 0.3f);
            float typed = TrueBodyHoldCancelRules.Accumulate(false, true, held, 5f);
            Assert.Equal(0f, typed);
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, false, 99f, Hold));
        }

        [Fact]
        public void TriggerSequence_HoldKeepsOn_FiresExactlyOnce_ThenTrueBodyIsGone()
        {
            // 端内真实序列：按住不放 → 1.5s（6 × 0.25f）触发一次 → 宿主清零 + EndTrueBody 把 TrueBodyUntil 归 0
            // ⇒ 后续帧 active=false，计时恒 0，绝不连发。
            float held = 0f;
            bool active = true;
            int fired = 0;
            for (int frame = 0; frame < 30; frame++)
            {
                held = TrueBodyHoldCancelRules.Accumulate(true, active, held, 0.25f);
                if (!TrueBodyHoldCancelRules.ShouldCancel(active, true, held, Hold)) continue;
                fired++;
                held = 0f;       // 宿主：触发即清零
                active = false;  // EndTrueBody 内 soul.TrueBodyUntil = 0f
            }
            Assert.Equal(1, fired);
            Assert.Equal(0f, held);
        }

        [Fact]
        public void TriggerThenReleaseThenHoldAgain_StartsFromZero()
        {
            // 反向锁：清零不是「按住了就永久失效」——松开再按（下一轮真身）必须能重新累计到阈值。
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, 0f, 1.5f);
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, held, Hold));
            held = 0f;
            held = TrueBodyHoldCancelRules.Accumulate(false, true, held, 0.2f);
            Assert.Equal(0f, held);
            for (int i = 0; i < 3; i++) held = TrueBodyHoldCancelRules.Accumulate(true, true, held, 0.5f);
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, held, Hold));
        }

        [Fact]
        public void InvalidDeltaTime_DoesNotPolluteAccumulatedTime()
        {
            float held = 0.3f;
            Assert.Equal(0.3f, TrueBodyHoldCancelRules.Accumulate(true, true, held, float.NaN), 3);
            Assert.Equal(0.3f, TrueBodyHoldCancelRules.Accumulate(true, true, held, float.PositiveInfinity), 3);
            Assert.Equal(0.3f, TrueBodyHoldCancelRules.Accumulate(true, true, held, float.NegativeInfinity), 3);
            Assert.Equal(0.3f, TrueBodyHoldCancelRules.Accumulate(true, true, held, 0f), 3);
            Assert.Equal(0.3f, TrueBodyHoldCancelRules.Accumulate(true, true, held, -1f), 3);
            // 非真身期 / 未按住时即使是非法 dt 也必须归零（优先级：状态门 > 护栏）
            Assert.Equal(0f, TrueBodyHoldCancelRules.Accumulate(true, false, held, float.NaN));
            Assert.Equal(0f, TrueBodyHoldCancelRules.Accumulate(false, true, held, float.NaN));
        }

        [Fact]
        public void NonFiniteOrNegativeCurrentHeld_IsSanitizedBeforeAccumulating()
        {
            Assert.Equal(0.1f, TrueBodyHoldCancelRules.Accumulate(true, true, float.NaN, 0.1f), 3);
            Assert.Equal(0.1f, TrueBodyHoldCancelRules.Accumulate(true, true, float.PositiveInfinity, 0.1f), 3);
            Assert.Equal(0.1f, TrueBodyHoldCancelRules.Accumulate(true, true, -5f, 0.1f), 3);
        }

        [Fact]
        public void Accumulate_ClampsAtMaxHeldSeconds()
        {
            float held = TrueBodyHoldCancelRules.Accumulate(true, true, TrueBodyHoldCancelRules.MaxHeldSeconds - 0.1f, 1f);
            Assert.Equal(TrueBodyHoldCancelRules.MaxHeldSeconds, held);
            Assert.Equal(TrueBodyHoldCancelRules.MaxHeldSeconds,
                TrueBodyHoldCancelRules.Accumulate(true, true, TrueBodyHoldCancelRules.MaxHeldSeconds, 0.2f));
        }

        [Fact]
        public void ShouldCancel_NonFiniteHeldSeconds_IsFalse()
        {
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, float.NaN, Hold));
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, float.PositiveInfinity, Hold));
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, -1f, Hold));
        }

        [Fact]
        public void ShouldCancel_InvalidThreshold_FallsBackToDefaultHoldSeconds()
        {
            // 护卫：阈值被上游传烂（NaN / 0 / 负）时不得变成「一按就关」，回落 1.5s 默认值
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.49f, float.NaN));
            Assert.True(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.5f, float.NaN));
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.49f, 0f));
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.49f, -1f));
            Assert.False(TrueBodyHoldCancelRules.ShouldCancel(true, true, 1.49f, float.PositiveInfinity));
        }

        // ---------- ② 宿主接线源码锁 ----------

        /// <summary>
        /// 宿主 Tick 必须：走 ShortcutInput.IsHeld（不自己造按键读取）、只读 slot7 的真身态口径、
        /// 调 SkillSystem.EndTrueBody、catch 内有 LogWarning 直调、出口前有幂等守卫。
        /// </summary>
        [Fact]
        public void SourceLock_HostTickReadsWithIsHeld_AndCallsEndTrueBodyWithIdempotenceGuard()
        {
            string host = StripComments(ReadSource("src", "TrueBodyHoldCancel.cs"));

            // 读键：唯一读法是 ShortcutInput.IsHeld（简报铁律：语义不符就上报，不许自造一套）
            Assert.Contains("ShortcutInput.IsHeld(DouluoPlugin.SlotShortcut(SkillSlotRules.TrueBodySlot), inputBlocked)", host);
            Assert.DoesNotContain("Input.GetKey", host);
            Assert.DoesNotContain("Input.GetKeyDown", host);
            Assert.DoesNotContain("Input.GetKeyUp", host);
            // 只用 slot7 那个键：不得出现第二个槽位常量
            Assert.DoesNotContain("TrueBodySlot + 1", host);
            Assert.DoesNotContain("SkillSlotRules.TrueBodySlot -", host);

            // 真身态唯一口径
            Assert.Contains("Time.time < soul.TrueBodyUntil", host);

            // 关闭入口 + 提示文案
            Assert.Contains("SkillSystem.EndTrueBody(soul, player)", host);
            Assert.Contains("真身已提前解除（进入冷却）", host);

            // 幂等守卫：EndTrueBody 不幂等（会重顶全 CD），调用前必须再核一次窗口
            int guard = host.IndexOf("if (Time.time >= soul.TrueBodyUntil) return;", StringComparison.Ordinal);
            int call = host.IndexOf("SkillSystem.EndTrueBody(soul, player)", StringComparison.Ordinal);
            Assert.True(guard > 0, "缺少幂等守卫：EndTrueBody 调用前必须再核真身窗口");
            Assert.True(call > guard, "幂等守卫必须排在 EndTrueBody 调用之前");

            // catch 体内必须有 LogWarning 直调（仓库硬约束）
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[TrueBody] hold-to-cancel", host);

            // 触发即清零（防连发）：清零赋值必须存在于 Tick 体内
            Assert.Contains("s_heldSeconds = cancel ? 0f : next;", host);

            // 不碰冷却 / 不写存档字段（提前结束只做「提前结束」）
            Assert.DoesNotContain("TrueBodyReady", host);
            Assert.DoesNotContain("Cooldowns", host);
        }

        /// <summary>
        /// 主循环只有一处每帧调用（两个施放分支都不各写一份）。
        /// </summary>
        [Fact]
        public void SourceLock_SingleCallSiteInUpdate()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));
            int sites = Regex.Matches(plugin, @"TrueBodyHoldCancel\.Tick\(player, soul, suppressGameHotkeys\);").Count;
            Assert.Equal(1, sites);

            // 调用必须紧跟 TrueBodyInput.Tick（同一 tick 区，且晚于 TickTrueBody 的到期收尾）
            int tickTrueBody = plugin.IndexOf("SkillSystem.TickTrueBody(soul, player);", StringComparison.Ordinal);
            int inputTick = plugin.IndexOf("TrueBodyInput.Tick(player, soul);", StringComparison.Ordinal);
            int holdTick = plugin.IndexOf("TrueBodyHoldCancel.Tick(player, soul, suppressGameHotkeys);", StringComparison.Ordinal);
            Assert.True(tickTrueBody > 0 && inputTick > tickTrueBody && holdTick > inputTick,
                "长按检测必须排在 TickTrueBody → TrueBodyInput.Tick 之后（读到诚实的真身窗口）");

            // 退世界清零（防跨档残留）
            Assert.Contains("TrueBodyHoldCancel.Reset();", plugin);
        }

        /// <summary>
        /// 短按行为不变：两处施放分支逐字未动，Cast 路由里的「持续中」提示也还在。
        /// </summary>
        [Fact]
        public void SourceLock_CastPathsUntouched()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            // 瞄准分支
            Assert.Contains("if (PreCastAimRuntime.OnKeyDown(soul, player, si + 1, CfgSkillSlotKeys[si], typing)) continue;", plugin);
            Assert.Contains("SkillSystem.Cast(soul, player, si + 1);", plugin);
            // 直发分支
            Assert.Contains("if (ShortcutInput.IsDown(CfgSkillSlotKeys[si], typing)) SkillSystem.Cast(soul, player, si + 1);", plugin);
            // 长按检测不得插进这两个循环（每帧量不能挂在「本帧刚按下」的边沿分支里）：
            // 用位置锁：唯一调用点必须排在**最后一个**分支之后（分支源码锁在上面四条里已逐字钉住）。
            int lastCast = plugin.LastIndexOf(
                "if (ShortcutInput.IsDown(CfgSkillSlotKeys[si], typing)) SkillSystem.Cast(soul, player, si + 1);",
                StringComparison.Ordinal);
            int holdTick = plugin.IndexOf("TrueBodyHoldCancel.Tick(player, soul, suppressGameHotkeys);", StringComparison.Ordinal);
            Assert.True(lastCast > 0, "找不到直发分支的 Cast 行");
            Assert.True(holdTick > lastCast, "长按检测必须排在两个施放分支之后，不得写进分支内");

            string skill = ReadSource("src", "SkillSystem.cs");
            Assert.Contains("if (Time.time < soul.TrueBodyUntil) { DouluoPlugin.ShowMsg(\"武魂真身持续中\"); return false; }", skill);
            Assert.Contains("if (slot == 7) return TrueBody(soul, player);", skill);
        }

        /// <summary>
        /// 阈值常量单源：Core 是数，宿主是转引（不许在两处各写 1.5f）。
        /// </summary>
        [Fact]
        public void SourceLock_ThresholdConstantSingleSource()
        {
            string core = StripComments(ReadSource("src", "Core", "TrueBodyHoldCancelRules.cs"));
            Assert.Contains("public const float HoldSeconds = 1.5f;", core);

            string host = StripComments(ReadSource("src", "TrueBodyHoldCancel.cs"));
            Assert.Contains("public const float HoldToCancelSeconds = TrueBodyHoldCancelRules.HoldSeconds;", host);
            Assert.DoesNotContain("1.5f", host);
        }

        /// <summary>
        /// 键位跟随（尘点名）：关闭用的键必须跟玩家改的 slot7 绑定走，绝不得写死 I。
        /// 变异自证：把宿主那行改成 <c>new KeyboardShortcut(KeyCode.I)</c> ⇒ 本用例必红。
        /// </summary>
        [Fact]
        public void SourceLock_KeyFollowsSlot7Binding_NeverHardcoded()
        {
            string host = StripComments(ReadSource("src", "TrueBodyHoldCancel.cs"));

            // 唯一正路：从魂技槽位真源取键（玩家改键位后自动跟随）
            Assert.Contains("SlotShortcut(SkillSlotRules.TrueBodySlot)", host);

            // 反向：不得出现任何 Unity 键码 / 快捷键字面量（写死 I、写死组合键都是错的）
            Assert.DoesNotContain("KeyCode.", host);
            Assert.DoesNotContain("KeyCode.I", host);
            Assert.DoesNotContain("new KeyboardShortcut(", host);
            // 字符串形式的键名同样禁止（ParseKeyCode("I") 式写死）
            Assert.DoesNotContain("\"I\"", host);
        }

        // ---------- 辅助 ----------

        private static string StripComments(string source)
        {
            return SourceLockKit.StripComments(source);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            // 仓库 src 文件是 CRLF，File.ReadAllText 不归一化换行，含换行的断言必须先归一化
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
