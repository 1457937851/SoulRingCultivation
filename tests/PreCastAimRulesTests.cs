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
    /// 伤害范围可视化波次 G3（§5-G3）「长按瞄准 · 松手施法」回归锁。
    ///
    /// 规格书把本片定为 §10-R1「新最大风险」：cfg 开时全部可瞄准瞬时技的施放时点从 KeyDown 移到 KeyUp，
    /// 轻点 / 亚帧轻点 / 修饰键先松 / 取消源与松手同帧竞争，任何一格判错都是「按不出技能 / 误发射 /
    /// 取消却扣费」级手感事故。因此本文件按「行为锁优先」组织：
    ///
    /// <list type="number">
    /// <item><b>状态机真值表</b>（<see cref="PreCastAimRules.Decide"/>）：Idle/Pending/Aiming × 取消/松手/按住 ×
    ///   阈值两侧 × 垃圾时钟，逐格断言；**每例强制分歧断言**（配错版变异体必须与真实决策不等，
    ///   否则该例没有鉴别力）。</item>
    /// <item><b>取消源表</b>（<see cref="PreCastAimRules.ResolveCancel"/>）：七个源各占一格 + 优先级链；
    ///   翻滚**结构性不在表内**（函数没有该形参）。</item>
    /// <item><b>资格真值表</b>（<see cref="PreCastAimRules.IsEligible"/>）：八条排除判据逐条 + 可投影形态白名单；
    ///   同样每例配「忽略该判据的变异体」。</item>
    /// <item><b>接线锁</b>（源码文本，先剔注释）：热键循环 cfg 分流双路 + cfg 关逐字节旧行；
    ///   Tick 在 suppressGameHotkeys 门禁之外（祖先块断言）；取消先于松手的顺序锁；
    ///   BeginPreview 全仓计数（编辑器 1 + 战斗 1，禁第三处）；EndPreview 取消路径；
    ///   零代价负向锁；引导技互斥路由（Delivery.Kind 单源，禁按中文名）；G44 重绑单源配对；
    ///   半径倍率单源（PreviewRadiusMul，禁第二份 scope 公式）；账本失效追链（不被 CfgEnabled 门控的落点）。</item>
    /// </list>
    ///
    /// 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core ⇒ 读源码文本断言（禁注释满足锁）。
    /// </summary>
    public sealed class PreCastAimRulesTests
    {
        // ============================================================================================
        // 组 0：常量与文档口径
        // ============================================================================================

        [Fact]
        public void AimShowDelay_Is012Seconds()
        {
            Assert.Equal(0.12f, PreCastAimRules.AimShowDelay, 6);
        }

        [Fact]
        public void AimShowDelay_IsIndependentFromChannelGuardWindow()
        {
            // 常量隔离（§5-G3 硬要求）：一个是「按住多久才画指示器」，一个是「多短算点按」。
            // 变异：把两者接成同一个值（复用 GuardSeconds）⇒ 本断言立刻红。
            Assert.NotEqual(ChannelInputRules.GuardSeconds, PreCastAimRules.AimShowDelay);
            Assert.True(Math.Abs(ChannelInputRules.GuardSeconds - PreCastAimRules.AimShowDelay) > 0.2f,
                "两个常量语义不同，必须明显分离（0.12s 显示阈值 vs 0.4s 引导防误触窗）");
        }

        [Fact]
        public void AimShowDelay_IsNotCfg_AndHasSingleConsumer()
        {
            // 非 cfg：规则层零配置依赖（端内手感调参只动 Core 一处，文档表归 G5 §17）
            string rules = StripComments(ReadSrc("src", "Core", "PreCastAimRules.cs"));
            Assert.DoesNotContain("ConfigEntry", rules);
            Assert.DoesNotContain("DouluoPlugin", rules);
            // 单消费点：阈值只在 Core 里读，宿主/运行时不得各写一份
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string plugin = StripComments(ReadSrc("src", "DouluoDalu.cs"));
            Assert.DoesNotContain("AimShowDelay", runtime);
            Assert.DoesNotContain("AimShowDelay", plugin);
            Assert.Equal(1, CountOccurrences(ReadSrc("src", "Core", "PreCastAimRules.cs"), "AimShowDelay ="));
        }

        // ============================================================================================
        // 组 1：状态机真值表（每例配错版变异体）
        // ============================================================================================

        // ---------- Idle ----------

        [Fact]
        public void Idle_ReleaseDoesNotCast()
        {
            var inputs = new PreCastAimInputs(true, true, false, 0.5f, false); // 松手 + 资格齐全 + cfg 开
            PreCastAimDecision d = PreCastAimRules.Decide(PreCastAimState.Idle, inputs);
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Idle, "无会话时松手绝不该发射");
            // 变异：Idle 也看松手就施放 ⇒ 必须被判红（证明本格有鉴别力）
            Assert.NotEqual(d.Action, MutantIdleCastsOnRelease(PreCastAimState.Idle, inputs).Action);
        }

        [Fact]
        public void Idle_CancelSourceIsNoOp()
        {
            var inputs = new PreCastAimInputs(true, true, true, 0.5f, true); // 取消源也成立
            PreCastAimDecision d = PreCastAimRules.Decide(PreCastAimState.Idle, inputs);
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Idle, "无会话时取消源无事可做（不得报 Cancel 骗日志）");
            Assert.NotEqual(d.Action, MutantCancelAlways(PreCastAimState.Idle, inputs).Action);
        }

        // ---------- Pending：显示阈值两侧 ----------

        [Fact]
        public void Pending_BeforeThreshold_KeepsPendingWithoutPreview()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, 0.119f, false));
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Pending, "0.119s 还没到显示阈值");
            // 变异：阈值放宽 50ms ⇒ 这一格会误弹指示器
            Assert.NotEqual(d.Action, MutantEarlyThreshold(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, true, 0.119f, false)).Action);
        }

        [Fact]
        public void Pending_ExactlyAtThreshold_ShowsPreview()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, PreCastAimRules.AimShowDelay, false));
            AssertAction(d, PreCastAimAction.ShowPreview, PreCastAimState.Aiming, "≥ 阈值（含等号）即显示");
            // 变异：阈值写成严格大于 ⇒ 恰好 0.12s 这一帧不画（阈值抖动 1 帧）
            Assert.NotEqual(d.Action, MutantStrictThreshold(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, true, PreCastAimRules.AimShowDelay, false)).Action);
        }

        [Fact]
        public void Pending_HeldLonger_ShowsPreview()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, 2.5f, false));
            AssertAction(d, PreCastAimAction.ShowPreview, PreCastAimState.Aiming, "按住 2.5s 必须显示");
            // 变异：只在「恰好等于阈值」那一帧显示（把 >= 写成 ==）⇒ 持续按住反而永不显示
            Assert.NotEqual(d.Action, MutantExactThresholdOnly(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, true, 2.5f, false)).Action);
        }

        // ---------- Aiming：不重复 ShowPreview ----------

        [Fact]
        public void Aiming_HeldKeepsAimingWithoutRepeatedShow()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(true, true, true, 9f, false));
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Aiming, "已在显示态不再重复 ShowPreview");
            // 变异：每帧都 ShowPreview ⇒ 每帧白付一次目标射线查询
            Assert.NotEqual(d.Action, MutantShowEveryFrame(PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, true, 9f, false)).Action);
        }

        // ---------- 轻点 / 亚帧轻点 / 松手施法 ----------

        [Fact]
        public void Pending_ReleasedInsideWindow_IsInstantCast()
        {
            // 轻点秒发：窗内松手 ⇒ 指示器从未显示、直接 Cast（无人为延迟）
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, false, 0.05f, false));
            AssertAction(d, PreCastAimAction.Cast, PreCastAimState.Idle, "0.05s 内松手 = 轻点秒发");
            // 变异：必须进过 Aiming 才允许施法 ⇒ 轻点直接废掉（玩家点了没反应）
            Assert.NotEqual(d.Action, MutantNeedAimingToCast(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, false, 0.05f, false)).Action);
        }

        [Fact]
        public void Pending_SubFrameTap_CastsImmediately()
        {
            // 亚帧轻点：Arm 当帧 IsComboHeld 已假（键在帧内已松）⇒ 当帧立即按轻点路径 Cast
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, false, 0f, false));
            AssertAction(d, PreCastAimAction.Cast, PreCastAimState.Idle, "亚帧轻点必须当帧施放");
            Assert.NotEqual(d.Action, MutantNeedAimingToCast(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, false, 0f, false)).Action);
        }

        [Fact]
        public void Aiming_Released_Casts()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(true, true, false, 1.3f, false));
            AssertAction(d, PreCastAimAction.Cast, PreCastAimState.Idle, "长按后松手 = 施法");
            Assert.NotEqual(d.Action, MutantReleaseAsCancel(PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, false, 1.3f, false)).Action);
        }

        // ---------- 同帧优先级：取消先于松手 ----------

        [Fact]
        public void SameFrame_CancelBeatsRelease_FromPending()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, false, 0.05f, true));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "同帧取消优先于松手（镜像 TickChannelInput）");
            // 变异：松手优先 ⇒ 玩家想放弃却打出去一发（真实事故级）
            Assert.NotEqual(d.Action, MutantReleaseFirst(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, false, 0.05f, true)).Action);
        }

        [Fact]
        public void SameFrame_CancelBeatsRelease_FromAiming()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(true, true, false, 2f, true));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "同帧取消优先（显示态同理）");
            Assert.NotEqual(d.Action, MutantReleaseFirst(PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, false, 2f, true)).Action);
        }

        [Fact]
        public void CancelWhileHeld_CancelsWithoutCast()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(true, true, true, 1f, true));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "取消源成立即收枪（与是否松手无关）");
            Assert.NotEqual(d.Action, MutantIgnoreCancel(PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, true, 1f, true)).Action);
        }

        // ---------- 会话前提失效 ----------

        [Fact]
        public void CfgTurnedOff_CancelsWithoutCast()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(false, true, true, 1f, false));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "cfg 关 ⇒ 收枪，绝不补发一次施法");
            Assert.NotEqual(d.Action, MutantIgnorePrecondition(PreCastAimState.Aiming,
                new PreCastAimInputs(false, true, true, 1f, false)).Action);
        }

        [Fact]
        public void EligibilityLost_CancelsWithoutCast()
        {
            // 例：技能被卸下 / 进了真身 / 换成了引导技 → 资格失效，只收枪不施放
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, false, true, 0.3f, false));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "资格失效 ⇒ 收枪（零扣费零 CD）");
            Assert.NotEqual(d.Action, MutantIgnorePrecondition(PreCastAimState.Pending,
                new PreCastAimInputs(true, false, true, 0.3f, false)).Action);
        }

        // ---------- 垃圾时钟 ----------

        [Fact]
        public void GarbageHeldSeconds_NaN_TreatedAsZero()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, float.NaN, false));
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Pending, "NaN 不得被当成「按住很久」弹出指示器");
            Assert.Equal(0f, PreCastAimRules.SanitizeHeldSeconds(float.NaN));
            // 变异：阈值判据写成 !(held < delay) —— NaN「不小于阈值」⇒ 时钟跳变那一帧突然弹指示器
            Assert.NotEqual(d.Action, MutantNotLessThanThreshold(PreCastAimState.Pending,
                new PreCastAimInputs(true, true, true, float.NaN, false)).Action);
        }

        [Fact]
        public void GarbageHeldSeconds_Negative_TreatedAsZero()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, -5f, false));
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Pending, "负数时钟回 0");
            Assert.Equal(0f, PreCastAimRules.SanitizeHeldSeconds(-5f));
        }

        [Fact]
        public void GarbageHeldSeconds_Infinity_TreatedAsZero()
        {
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, true, float.PositiveInfinity, false));
            AssertAction(d, PreCastAimAction.None, PreCastAimState.Pending, "Infinity 回 0（禁静默放大）");
            Assert.Equal(0f, PreCastAimRules.SanitizeHeldSeconds(float.PositiveInfinity));
        }

        // ---------- 修饰键 / 冲刺 ----------

        [Fact]
        public void ModifierReleasedFirst_CountsAsReleased()
        {
            // 组合键先松修饰键 = 已松手（IsComboHeld 单源），此时按下主键还在也没用 ⇒ 走施法
            bool comboHeld = ChannelInputRules.IsComboHeld(true /* 主键仍按住 */, 2 /* 声明 2 个修饰键 */, 1 /* 只按住 1 个 */);
            Assert.False(comboHeld, "任一已声明修饰键先松就必须算已松手（防卡死）");
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(true, true, comboHeld, 1.4f, false));
            AssertAction(d, PreCastAimAction.Cast, PreCastAimState.Idle, "修饰键先松 = 松手 = 施法");
        }

        [Fact]
        public void SprintShift_DoesNotBreakHold()
        {
            // 无声明修饰键的裸键：按住 Shift 冲刺不破坏按住态（IsComboHeld 与 IsHeld 的关键差别）
            bool comboHeld = ChannelInputRules.IsComboHeld(true, 0, 0);
            Assert.True(comboHeld, "裸键 + 手上按着 Shift 仍算按住（冲刺不打断瞄准）");
            PreCastAimDecision under = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, comboHeld, 0.05f, false));
            AssertAction(under, PreCastAimAction.None, PreCastAimState.Pending, "冲刺中按住 0.05s 仍不显示");
            PreCastAimDecision over = PreCastAimRules.Decide(
                PreCastAimState.Pending, new PreCastAimInputs(true, true, comboHeld, 0.2f, false));
            AssertAction(over, PreCastAimAction.ShowPreview, PreCastAimState.Aiming, "冲刺中按住 0.2s 正常显示");
            // 变异：用 IsHeld 口径（裸修饰键排除）⇒ 冲刺时按住被判成松手，一冲就发射
            Assert.False(MutantStrictHeld(true, 0), "IsHeld 口径在裸修饰键按下时恒 false —— 正是不能用它的原因");
        }

        // ============================================================================================
        // 组 2：取消源表（八个源 + 优先级链；翻滚结构性不在表内）
        // ============================================================================================

        /// <summary>取消源调用的命名助手（九参默假：每格只点亮被测那一个源，禁位置参数串味）。</summary>
        private static PreCastAimCancel Cancel(
            bool rightClick = false,
            bool escape = false,
            bool escapeBlockedByModal = false,
            bool suppressed = false,
            bool vanillaUi = false,
            bool dead = false,
            bool staggering = false,
            bool meteor = false,
            bool trueBody = false)
        {
            return PreCastAimRules.ResolveCancel(rightClick, escape, escapeBlockedByModal, suppressed, vanillaUi, dead, staggering, meteor, trueBody);
        }

        [Fact]
        public void Cancel_NoneWhenNoSource()
        {
            Assert.Equal(PreCastAimCancel.None, Cancel());
        }

        [Fact]
        public void Cancel_RightClick()
        {
            Assert.Equal(PreCastAimCancel.RightClick, Cancel(rightClick: true));
            Assert.NotEqual(PreCastAimCancel.RightClick, MutantCancelIgnoring(PreCastAimCancel.RightClick));
        }

        [Fact]
        public void Cancel_EscapeWhenNotBlockedByModal()
        {
            Assert.Equal(PreCastAimCancel.Escape, Cancel(escape: true));
            Assert.NotEqual(PreCastAimCancel.Escape, MutantCancelIgnoring(PreCastAimCancel.Escape));
        }

        [Fact]
        public void Cancel_EscapeBlockedByModal_FallsThroughToModal()
        {
            // Esc 被模态窗占用时不抢（ChannelInputRules.ShouldCancel 同词汇）⇒ 落到模态窗源
            Assert.Equal(PreCastAimCancel.ModalWindow, Cancel(escape: true, escapeBlockedByModal: true, suppressed: true));
        }

        [Fact]
        public void Cancel_ModalWindow()
        {
            Assert.Equal(PreCastAimCancel.ModalWindow, Cancel(suppressed: true));
            Assert.NotEqual(PreCastAimCancel.ModalWindow, MutantCancelIgnoring(PreCastAimCancel.ModalWindow));
        }

        // ---------- G3 端内复验缺陷修正（2026-12-04）：原版背包/菜单打开必须取消瞄准 ----------

        [Fact]
        public void Cancel_VanillaUiOpen_IsItsOwnSource()
        {
            // 端内复验 FAIL 的靶子：长按瞄瞄准中按 Tab ⇒ 背包真开但指示器不灭、松手还施放（cd21.6 + 挽魂）。
            // 根因 = suppressGameHotkeys 的模态项是 UiModalStack（**只装本 mod 自己的**弹窗），原版背包不在里面。
            // 修法 = 原版 UI 打开自成一格取消源（MenuOpen）。
            Assert.Equal(PreCastAimCancel.MenuOpen, Cancel(vanillaUi: true));
            // 变异：把「原版 UI 打开」并进模态窗那一格 / 整格丢失 ⇒ 本格必红
            Assert.NotEqual(PreCastAimCancel.MenuOpen, MutantCancelIgnoring(PreCastAimCancel.MenuOpen));
        }

        [Fact]
        public void Cancel_VanillaUiOpen_DoesNotHideBehindModalOrHotkeySuppression()
        {
            // 背包打开时 suppressGameHotkeys 仍为假（抑制项只有打字与我方模态栈）⇒ 这一格必须自己成立，
            // 不能靠 suppressed 顺带兜住。若实现把 MenuOpen 分支写成 `if (suppressed && vanillaUiOpen)` 就红。
            Assert.Equal(PreCastAimCancel.MenuOpen, Cancel(vanillaUi: true, suppressed: false));
            Assert.Equal(PreCastAimCancel.ModalWindow, Cancel(vanillaUi: true, suppressed: true));
        }

        [Fact]
        public void Cancel_Dead()
        {
            Assert.Equal(PreCastAimCancel.Dead, Cancel(dead: true));
            Assert.NotEqual(PreCastAimCancel.Dead, MutantCancelIgnoring(PreCastAimCancel.Dead));
        }

        [Fact]
        public void Cancel_Staggering()
        {
            Assert.Equal(PreCastAimCancel.Staggering, Cancel(staggering: true));
            Assert.NotEqual(PreCastAimCancel.Staggering, MutantCancelIgnoring(PreCastAimCancel.Staggering));
        }

        [Fact]
        public void Cancel_MeteorInputLock()
        {
            Assert.Equal(PreCastAimCancel.MeteorLock, Cancel(meteor: true));
            Assert.NotEqual(PreCastAimCancel.MeteorLock, MutantCancelIgnoring(PreCastAimCancel.MeteorLock));
        }

        [Fact]
        public void Cancel_TrueBodyEntry()
        {
            Assert.Equal(PreCastAimCancel.TrueBody, Cancel(trueBody: true));
            Assert.NotEqual(PreCastAimCancel.TrueBody, MutantCancelIgnoring(PreCastAimCancel.TrueBody));
        }

        [Fact]
        public void Cancel_PriorityChain_RightClickThenEscapeThenModalThenVanillaUiThenState()
        {
            // 全部成立时右键赢；去掉右键 Esc 赢；被模态挡住则模态赢；再往下原版 UI / 死亡 / 硬直 / 陨石 / 真身依次
            Assert.Equal(PreCastAimCancel.RightClick, Cancel(true, true, false, true, true, true, true, true, true));
            Assert.Equal(PreCastAimCancel.Escape, Cancel(false, true, false, true, true, true, true, true, true));
            Assert.Equal(PreCastAimCancel.ModalWindow, Cancel(false, false, false, true, true, true, true, true, true));
            Assert.Equal(PreCastAimCancel.MenuOpen, Cancel(false, false, false, false, true, true, true, true, true));
            Assert.Equal(PreCastAimCancel.Dead, Cancel(false, false, false, false, false, true, true, true, true));
            Assert.Equal(PreCastAimCancel.Staggering, Cancel(false, false, false, false, false, false, true, true, true));
            Assert.Equal(PreCastAimCancel.MeteorLock, Cancel(false, false, false, false, false, false, false, true, true));
            Assert.Equal(PreCastAimCancel.TrueBody, Cancel(false, false, false, false, false, false, false, false, true));
        }

        [Fact]
        public void Cancel_DodgeIsStructurallyAbsent()
        {
            // 翻滚不作为取消源（§5-G3 有意偏差）：函数**没有** dodge 形参 —— 传错 false 就静默失效的口子不存在。
            string signature = "public static PreCastAimCancel ResolveCancel(";
            string body = ExtractMethodBody(StripComments(ReadSrc("src", "Core", "PreCastAimRules.cs")), signature);
            // 方法体（含签名段）到第一个 '{' 之前的参数表里不得出现 dodge / 翻滚变量
            int open = body.IndexOf('{');
            string parameters = body.Substring(0, open > 0 ? open : 0);
            Assert.DoesNotContain("dodge", parameters);
            Assert.DoesNotContain("jump", parameters);
            Assert.DoesNotContain("Jump", parameters);
        }

        // ============================================================================================
        // 组 2b：原版 UI 判据本体（IsVanillaUiOpen，五个探针逐格）
        // ============================================================================================

        [Fact]
        public void VanillaUi_AllClosedIsFalse()
        {
            Assert.False(PreCastAimRules.IsVanillaUiOpen(false, false, false, false, false));
        }

        [Fact]
        public void VanillaUi_EachProbeIsIndividuallyDecisive()
        {
            // 六格逐一点亮：哪一格漏接，对应的原版界面开着时瞄准就不会收枪（背包那格正是本次实锤的 FAIL）
            var probes = new (string name, bool[] flags)[]
            {
                ("背包/制作", new[] { true, false, false, false, false }),
                ("商店", new[] { false, true, false, false, false }),
                ("暂停菜单", new[] { false, false, true, false, false }),
                ("命名输入框", new[] { false, false, false, true, false }),
                ("地图标记命名", new[] { false, false, false, false, true }),
            };
            Assert.Equal(5, probes.Length);
            foreach ((string name, bool[] f) in probes)
            {
                Assert.True(PreCastAimRules.IsVanillaUiOpen(f[0], f[1], f[2], f[3], f[4]),
                    "判据「" + name + "」打开时 IsVanillaUiOpen 必须为真");
            }
        }

        [Fact]
        public void VanillaUi_AllProbesTogetherStayTrue()
        {
            Assert.True(PreCastAimRules.IsVanillaUiOpen(true, true, true, true, true));
        }

        [Fact]
        public void VanillaUi_OnlyInventoryMutantWouldMissTheOtherFive()
        {
            // 变异：只认背包（首版最自然的错解「补一个 InventoryGui 就完事」）⇒ 商店/菜单/命名框/建造选材四格全裸奔
            Assert.True(PreCastAimRules.IsVanillaUiOpen(false, true, false, false, false));
            Assert.False(MutantVanillaOnlyInventory(false, true, false, false, false), "只认背包的错版必须在商店那格与真实结论不等");
            Assert.True(MutantVanillaOnlyInventory(true, false, false, false, false), "同错版在背包那格恒真（证明它确实只认背包）");
        }

        // ---------- 取消源命中后的整机语义：同一帧「开背包 + 松手」⇒ 取消而不是施放 ----------

        [Fact]
        public void SameFrame_VanillaUiOpenBeatsRelease()
        {
            // 真实事故形状：按住 Z 瞄准 → Tab 开背包（背包已开）→ 同一帧松手 ⇒ 必须 Cancel（零扣费零 CD）。
            PreCastAimCancel reason = Cancel(vanillaUi: true);
            Assert.NotEqual(PreCastAimCancel.None, reason);
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, false /* 松手 */, 1.5f, reason != PreCastAimCancel.None));
            AssertAction(d, PreCastAimAction.Cancel, PreCastAimState.Idle, "开背包同帧松手 ⇒ 取消，绝不施放");
            // 变异：把这一格错排到松手之后 ⇒ 同帧会打出去一发（正是复验看到的 cd21.6 + 扣魂）
            Assert.NotEqual(d.Action, MutantReleaseFirst(
                PreCastAimState.Aiming,
                new PreCastAimInputs(true, true, false, 1.5f, reason != PreCastAimCancel.None)).Action);
        }

        // ============================================================================================
        // 组 3：资格真值表（八条排除判据 + 可投影形态）
        // ============================================================================================

        private static bool Eligible(bool cfg = true, bool hasPlan = true, SkillTargeting kind = SkillTargeting.EnemyCone,
            bool channelHold = false, bool needsArming = false, bool trueBodySlot = false, bool passive = false, bool trueBody = false)
        {
            return PreCastAimRules.IsEligible(cfg, hasPlan, kind, channelHold, needsArming, trueBodySlot, passive, trueBody);
        }

        [Fact]
        public void Eligible_AllClear_IsTrue()
        {
            Assert.True(Eligible());
            // 变异：任何一条误挡 ⇒ 瞄准模式对这些技能整体失效（最危险的静默退化）
            Assert.False(Eligible(cfg: false));
        }

        [Fact]
        public void Eligible_CfgOff_IsFalse()
        {
            Assert.False(Eligible(cfg: false));
            // 变异（忽略 cfg 判据）必须与真实结论不等
            Assert.True(Eligible(cfg: true), "cfg 判据有鉴别力：只有 cfg 变化就能翻结论");
        }

        [Fact]
        public void Eligible_NoPlan_IsFalse()
        {
            Assert.False(Eligible(hasPlan: false));
            Assert.True(Eligible(hasPlan: true));
        }

        [Fact]
        public void Eligible_SelfTargeting_IsFalse()
        {
            Assert.False(Eligible(kind: SkillTargeting.Self));
            Assert.True(Eligible(kind: SkillTargeting.EnemyCone), "形态判据有鉴别力");
        }

        [Fact]
        public void Eligible_NoneTargeting_IsFalse()
        {
            Assert.False(Eligible(kind: SkillTargeting.None));
            Assert.True(Eligible(kind: SkillTargeting.EnemyLine));
        }

        [Fact]
        public void Eligible_ChannelHold_IsFalse()
        {
            // 引导技互斥路由：引导自己的「按住=引导、松手=结算」语义更强，不得包进瞄准态
            Assert.False(Eligible(channelHold: true));
            Assert.True(Eligible(channelHold: false));
        }

        [Fact]
        public void Eligible_MapPointArmingRequired_IsFalse()
        {
            // 地图选点技保留既有武装态（交互重做归 21 单）
            Assert.False(Eligible(needsArming: true));
            Assert.True(Eligible(needsArming: false));
        }

        [Fact]
        public void Eligible_TrueBodySlot_IsFalse()
        {
            Assert.False(Eligible(trueBodySlot: true));
            Assert.True(Eligible(trueBodySlot: false));
        }

        [Fact]
        public void Eligible_PassiveSkill_IsFalse()
        {
            Assert.False(Eligible(passive: true));
            Assert.True(Eligible(passive: false));
        }

        [Fact]
        public void Eligible_TrueBodyInputActive_IsFalse()
        {
            Assert.False(Eligible(trueBody: true));
            Assert.True(Eligible(trueBody: false));
        }

        [Fact]
        public void Eligible_AllEightCriteriaAreIndividuallyDecisive()
        {
            // 每条判据单独翻转都必须把结论从 true 翻到 false（防某条被判据表漏接）
            var probes = new (string name, Func<bool> probe)[]
            {
                ("cfg", () => Eligible(cfg: false)),
                ("hasPlan", () => Eligible(hasPlan: false)),
                ("shape", () => Eligible(kind: SkillTargeting.Self)),
                ("channelHold", () => Eligible(channelHold: true)),
                ("needsArming", () => Eligible(needsArming: true)),
                ("trueBodySlot", () => Eligible(trueBodySlot: true)),
                ("passive", () => Eligible(passive: true)),
                ("trueBodyInput", () => Eligible(trueBody: true)),
            };
            Assert.Equal(8, probes.Length);
            foreach ((string name, Func<bool> probe) in probes)
            {
                Assert.False(probe(), "判据「" + name + "」单独成立时资格必须为假");
            }
        }

        [Theory]
        [InlineData(SkillTargeting.AlliesRadius, true)]
        [InlineData(SkillTargeting.EnemyCone, true)]
        [InlineData(SkillTargeting.EnemyFrontSingle, true)]
        [InlineData(SkillTargeting.EnemyCircleSelf, true)]
        [InlineData(SkillTargeting.EnemyCirclePoint, true)]
        [InlineData(SkillTargeting.EnemyLine, true)]
        [InlineData(SkillTargeting.WorldTerrain, true)]
        [InlineData(SkillTargeting.Self, false)]
        [InlineData(SkillTargeting.None, false)]
        public void HasProjectableShape_CoversAllTargetingKinds(SkillTargeting kind, bool expected)
        {
            Assert.Equal(expected, PreCastAimRules.HasProjectableShape(kind));
            // 变异（白名单一律放行）在 false 格上必须与真实结论不等 ⇒ 这三格不是陪跑
            if (!expected) Assert.True(MutantShapeAlwaysTrue(kind), "false 格具备鉴别力");
        }

        [Fact]
        public void HasProjectableShape_MatchesAimFeedbackShapeOf()
        {
            // 形态白名单与渲染层形状派生同源（同一份 Core 规则）：除 Self/None 外，
            // ShapeOf 给出非 None 形状 ⇔ 本判据为真。防两处各写一套形态表后漂移。
            foreach (SkillTargeting kind in Enum.GetValues(typeof(SkillTargeting)))
            {
                var targeting = new TargetingPlan(kind, 5f, 90f, true, 8f, 6f, 2.6f);
                bool hasShape = AimFeedbackRules.ShapeOf(targeting).Kind != AimShapeKind.None;
                Assert.Equal(hasShape, PreCastAimRules.HasProjectableShape(kind));
            }
        }

        // ============================================================================================
        // 组 4：切槽口径
        // ============================================================================================

        [Fact]
        public void ShouldDisarmForOtherSlot_Matrix()
        {
            Assert.False(PreCastAimRules.ShouldDisarmForOtherSlot(0, 3), "无会话 ⇒ 没有可收的枪");
            Assert.False(PreCastAimRules.ShouldDisarmForOtherSlot(-1, 3), "负槽位（会话 Slot 恒 > 0 的运行时不变量）= 没有可收的枪");
            Assert.False(PreCastAimRules.ShouldDisarmForOtherSlot(3, 3), "同槽重复按下 ⇒ 维持会话");
            Assert.True(PreCastAimRules.ShouldDisarmForOtherSlot(3, 5), "切到别的槽 ⇒ 旧会话收枪不施放");
            Assert.False(PreCastAimRules.ShouldDisarmForOtherSlot(3, 0), "非法槽位不得触发收枪");
        }

        // ============================================================================================
        // 组 5：接线锁（源码文本；先剔注释）
        // ============================================================================================

        [Fact]
        public void Wire_SlotSwitchConsumesCorePureFunction_NoSecondJudgement()
        {
            // O-1（G5 收口）：切槽判定原先是运行时自己写的 `existing.Slot == slot`，成了与 Core 纯函数
            // PreCastAimRules.ShouldDisarmForOtherSlot 分叉的第二份判据（纯函数当时全仓零消费 = 死代码）。
            // 本锁同时钉两件事：① 纯函数**真被消费**（存在性 + 全仓只此一处）；② 运行时不许再写回旧比较（负向）。
            string runtime = ReadSrc("src", "PreCastAimRuntime.cs");
            string body = ExtractMethodBody(runtime,
                "public static bool OnKeyDown(SoulState soul, Player player, int slot, ConfigEntry<KeyboardShortcut> shortcut, bool typing)");
            Assert.Contains("PreCastAimRules.ShouldDisarmForOtherSlot(existing.Slot, slot)", body);
            Assert.Contains("if (!PreCastAimRules.ShouldDisarmForOtherSlot(existing.Slot, slot)) return true;", body);
            Assert.Equal(1, CountOccurrences(runtime, "PreCastAimRules.ShouldDisarmForOtherSlot("));

            // 负向：旧比较写回来就变成「两份判据」（分叉后要么同槽被收、要么切槽不收）
            Assert.DoesNotContain("existing.Slot == slot", body);
            Assert.DoesNotContain("existing.Slot != slot", body);

            // 顺序锁：必须先问纯函数、再 Disarm（顺序颠倒 = 同槽重复按下也会收枪）
            int ask = body.IndexOf("ShouldDisarmForOtherSlot(", StringComparison.Ordinal);
            int disarm = body.IndexOf("Disarm(soul, true);", StringComparison.Ordinal);
            Assert.True(ask >= 0 && disarm > ask, "Disarm 必须在切槽判定之后（否则同槽重复按下也会收枪）");
        }

        [Fact]
        public void Wire_HotkeyLoopSplitsOnCfgIntoTwoPaths()
        {
            string plugin = HostSource();
            Assert.Contains("if (CfgAimCastMode != null && CfgAimCastMode.Value)", plugin);
            Assert.Contains("PreCastAimRuntime.OnKeyDown(soul, player, si + 1, CfgSkillSlotKeys[si], typing)", plugin);
            // 瞄准路：OnKeyDown 接管 ⇒ continue（绝不再补一次直发）
            Assert.Contains("if (PreCastAimRuntime.OnKeyDown(soul, player, si + 1, CfgSkillSlotKeys[si], typing)) continue;", plugin);
        }

        [Fact]
        public void Wire_CfgOffPathIsByteIdenticalLegacyOneLiner()
        {
            // cfg 关回归锁：旧路径必须逐字节是原来那一行（回归面最小 = 一字不改）
            string plugin = HostSource();
            Assert.Contains("if (ShortcutInput.IsDown(CfgSkillSlotKeys[si], typing)) SkillSystem.Cast(soul, player, si + 1);", plugin);
        }

        [Fact]
        public void Wire_TickRunsOutsideSuppressHotkeysGuardAndAfterKeyLoop()
        {
            string plugin = HostSource();
            int guard = plugin.IndexOf("if (!suppressGameHotkeys && CfgSkillSlotKeys != null)", StringComparison.Ordinal);
            Assert.True(guard > 0, "找不到魂技热键门禁");
            int guardOpen = plugin.IndexOf('{', guard);
            Assert.True(guardOpen > guard, "门禁缺方法体");
            int guardClose = SourceLockKit.FindMatchingBrace(plugin, guardOpen);
            Assert.True(guardClose > guardOpen, "门禁块花括号不闭合");

            int tick = plugin.IndexOf("PreCastAimRuntime.Tick(soul, player, typing, suppressGameHotkeys);", StringComparison.Ordinal);
            Assert.True(tick > 0, "找不到每帧 Tick 调用");
            Assert.Equal(1, CountOccurrences(plugin, "PreCastAimRuntime.Tick("));

            // ① 不在门禁块内（否则打字/开背包这类取消源会被门控吞掉 ⇒ 指示器残留到关窗之后）
            Assert.False(tick > guardOpen && tick < guardClose, "Tick 必须在 suppressGameHotkeys 门禁之外");
            // ② 也不得被**任何**条件块包裹（包括 `if (!suppressGameHotkeys) Tick(...)` 这种换个包法的变体）：
            //     逐一审每个祖先块的花括号头——只有 try / 方法体 / 类体才行，带 if/else/while/for/switch 即判红
            //     （范式同 SummonYearRulesTests.SourceLock_PurgeCallNotInsideConditionalWrapper）
            int[] openers = SourceLockKit.EnclosingBlockOpeners(plugin, tick);
            Assert.NotEmpty(openers);
            foreach (int open in openers)
            {
                string header = BlockHeaderBefore(plugin, open);
                Assert.False(IsConditionalHeader(header), "Tick 被条件块包裹（取消源会在某条件下静默失效）：" + header);
            }
            Assert.DoesNotContain(guardOpen, openers);
            // 同样防「无花括号包裹」：`if (!suppressGameHotkeys) Tick(...)` 单行包裹不会被块头审察抓到，
            // 所以再钉一条——Tick 必须是本行的第一个 token（前面不得有任何条件式）
            string tickLine = LineOf(plugin, tick).Trim();
            Assert.StartsWith("PreCastAimRuntime.Tick(", tickLine);
            Assert.DoesNotContain("if (", tickLine);
            // ③ 在按键循环之后（同一帧「Arm + 松手」才能当帧施放 —— 亚帧轻点）
            int keyDown = plugin.IndexOf("PreCastAimRuntime.OnKeyDown(", StringComparison.Ordinal);
            Assert.True(keyDown > 0 && keyDown < tick, "Tick 必须排在键按下处理之后");
        }

        [Fact]
        public void Wire_BeginPreviewHasExactlyTwoCallSites()
        {
            // G1 闸门裁定③硬项：全仓 BeginPreview 调用点 = 编辑器 1 + 战斗 1，禁第三处
            int forge = CountOccurrences(StripComments(ReadSrc("src", "SkillForgePanel.cs")), "DdAimFeedbackPreview.BeginPreview(");
            int runtime = CountOccurrences(StripComments(ReadSrc("src", "PreCastAimRuntime.cs")), "DdAimFeedbackPreview.BeginPreview(");
            Assert.Equal(1, forge);
            Assert.Equal(1, runtime);

            int total = 0;
            foreach (string file in SourceFiles("src"))
            {
                total += CountOccurrences(StripComments(File.ReadAllText(file, Encoding.UTF8)), "DdAimFeedbackPreview.BeginPreview(");
            }
            Assert.Equal(2, total);
            // 负向：运行时那条必须是**战斗重载**（吃 mul），不得退回编辑器旧签名
            string runtimeSource = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            Assert.Contains("DdAimFeedbackPreview.BeginPreview(plan, mul, player);", runtimeSource);
            Assert.DoesNotContain("DdAimFeedbackPreview.BeginPreview(plan, player)", runtimeSource);
        }

        [Fact]
        public void Wire_EndPreviewIsTheOnlyDisarmExit()
        {
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string disarm = ExtractMethodBody(runtime, "private static void Disarm(SoulState soul, bool endPreview)");
            Assert.Contains("DdAimFeedbackPreview.EndPreview();", disarm);
            Assert.Contains("s_sessions.Remove(soul);", disarm);
            // 取消除 Disarm 外不得另写一条 EndPreview（防绕过账本单点）
            Assert.Equal(1, CountOccurrences(runtime, "DdAimFeedbackPreview.EndPreview()"));
            // 取消路径 ≥5 路：取消源枚举（除 None 外）必须 ≥5，且真值表已逐源断言（组 2）
            Assert.True(Enum.GetValues(typeof(PreCastAimCancel)).Length - 1 >= 5, "取消源必须 ≥5 路");
        }

        [Fact]
        public void Wire_CancelIsCheckedBeforeRelease()
        {
            // 同帧优先级顺序锁：Decide 体内「取消源」判定必须排在「松手」判定之前
            string rules = StripComments(ReadSrc("src", "Core", "PreCastAimRules.cs"));
            string body = ExtractMethodBody(rules, "public static PreCastAimDecision Decide(");
            int cancel = body.IndexOf("inputs.CancelSource", StringComparison.Ordinal);
            int release = body.IndexOf("!inputs.ComboHeld", StringComparison.Ordinal);
            Assert.True(cancel > 0, "Decide 必须读取消源");
            Assert.True(release > 0, "Decide 必须读松手");
            Assert.True(cancel < release, "取消源判定必须先于松手施法（镜像 TickChannelInput 取消优先级）");
            // 变异：把两个标记对调后的文本上同一比较必须翻面（自证这段断言真的在比位置）
            string swapped = body.Replace("inputs.CancelSource", "\u0001")
                .Replace("!inputs.ComboHeld", "inputs.CancelSource")
                .Replace("\u0001", "!inputs.ComboHeld");
            Assert.True(swapped.IndexOf("inputs.CancelSource", StringComparison.Ordinal)
                > swapped.IndexOf("!inputs.ComboHeld", StringComparison.Ordinal), "顺序断言具备鉴别力");
        }

        [Fact]
        public void Wire_AimPathsNeverPayCosts()
        {
            // 零代价锁：Arm / Disarm / Tick 全程禁扣魂、禁写 CD、禁存档（瞄准 = 施法前态）
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string rules = StripComments(ReadSrc("src", "Core", "PreCastAimRules.cs"));
            foreach (string forbidden in new[] { "SpendSpirit", "SetCooldown", "soul.Save", "SoulSaveCodec", "SetCooldownGroup" })
            {
                Assert.DoesNotContain(forbidden, runtime);
                Assert.DoesNotContain(forbidden, rules);
            }
        }

        [Fact]
        public void Wire_ChannelHoldRouteConsumesDeliveryKindOnly()
        {
            // 互斥路由锁：引导判定只认运行期引导单源判据（含工坊自定义），禁按中文技名判引导。
            // 批 B3 翻面：旧写法 `plan.Delivery.Kind == SkillDelivery.ChannelHold` 只认 legacy 无载体引导，
            // B2 新编码（载体=projectile + channel_hold="1"）会被当成普通投射物走弹道预瞄 ⇒ 改成
            // `plan.Delivery.IsChannel`（它就是 legacy Kind==ChannelHold 与引导修饰键的统一判据，仍禁中文名）。
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            Assert.Contains("plan.Delivery.IsChannel", runtime);
            Assert.DoesNotContain("plan.Delivery.Kind == SkillDelivery.ChannelHold", runtime);
            Assert.DoesNotContain("万剑归宗", runtime);
            Assert.DoesNotContain("斧刃风暴", runtime);
            Assert.DoesNotContain("NameBase ==", runtime);
            // 引导技不进瞄准态的另一半：OnKeyDown 返回 false ⇒ 宿主当帧直发 Cast（旧语义逐字节不变）
            Assert.Contains("SkillSystem.Cast(soul, player, si + 1);", HostSource());
        }

        [Fact]
        public void Wire_RebindIdentityComesFromTheSameSingleSourceAsCast()
        {
            // G44 层 1：预览身份解析与 Cast 入口同一单源（SkillSlotRebindRuntime.TryResolve），两处配对
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string castEntry = ExtractMethodBody(StripComments(ReadSrc("src", "SkillSystem.cs")),
                "public static bool Cast(SoulState soul, Player player, int slot)");
            Assert.Contains("SkillSlotRebindRuntime.TryResolve(soul, slot, out", castEntry);
            string rebind = ExtractMethodBody(runtime, "private static LearnedSkill ApplyRebind(SoulState soul, int slot, LearnedSkill baseSkill)");
            // 断言到**语句级**（不是「函数里出现了这串字符」）：删掉/短路掉这一行（如 `if (false && ...)`）必须被判红
            Assert.Contains("if (SkillSlotRebindRuntime.TryResolve(soul, slot, out rebound) && rebound != null) return rebound;", rebind);
            Assert.DoesNotContain("false &&", rebind);
            Assert.Equal(1, CountOccurrences(runtime, "SkillSlotRebindRuntime.TryResolve("));
        }

        [Fact]
        public void Wire_RadiusMulComesFromPreviewRadiusMulSingleSource()
        {
            // mul 单源：预览只许调 G1 暴露的 PreviewRadiusMul，禁第二份 scope 公式
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            Assert.Equal(1, CountOccurrences(runtime, "PreviewRadiusMul("));
            Assert.DoesNotContain("EvaluateScopeModifier", runtime);
            Assert.DoesNotContain("RadiusMult", runtime);
        }

        [Fact]
        public void Wire_SessionBookIsClearedOnExitWorldEvenWhenMasterSwitchOff()
        {
            // 账本失效锁（m18 V5 教训）：Clear 必须落在**不被 CfgEnabled 早退门控**的地方
            string plugin = HostSource();
            int gate = plugin.IndexOf("if (!CfgEnabled.Value) return;", StringComparison.Ordinal);
            Assert.True(gate > 0, "找不到总开关早退门（锚点被改就会连带打红三条既有接线锁）");

            int clearAt = plugin.IndexOf("PreCastAimRuntime.Clear(SoulState.Local);", StringComparison.Ordinal);
            Assert.True(clearAt > 0, "Update 里找不到瞄准会话清账");
            Assert.True(clearAt < gate, "清账必须落在 CfgEnabled 早退门之前（否则总开关关掉整链丢失）");

            // 触发条件必须含「总开关关」这一支，且同时覆盖「退世界」：两者都是会话失效点
            string line = LineOf(plugin, clearAt);
            Assert.Contains("PreCastAimRuntime.Clear(SoulState.Local);", line);
            Assert.Contains("!inWorld", line);
            Assert.Contains("!CfgEnabled.Value", line);
            // 不变式：那行门控本身必须仍是旧字面量（三条既有锁按它锚定早退位置，不得动）
            Assert.Contains("if (!CfgEnabled.Value) return;", plugin);

            // 链上冗余保险：SkillSystem.ResetOnExitWorld 也清一份（且**不许**当成唯一落点 —— 它在门控之后）
            string chain = ExtractMethodBody(StripComments(ReadSrc("src", "SkillSystem.cs")),
                "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("PreCastAimRuntime.Clear(soul);", chain);
        }

        [Fact]
        public void Wire_TickIsIdempotentAndSessionBookUsesWeakTable()
        {
            // 总开关中途被 F1 关掉时的第二道口：Tick 本身也把「cfg 关」映射到 Cancel（零扣费零 CD）
            PreCastAimDecision d = PreCastAimRules.Decide(
                PreCastAimState.Aiming, new PreCastAimInputs(false, true, true, 1f, false));
            Assert.True(d.ShouldCancel, "cfg 中途关掉 ⇒ 收枪，绝不补发施法");
            // 且 Clear 幂等：无会话时 Disarm 直接返回（不碰预览——编辑器预览不受影响）
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string clear = ExtractMethodBody(runtime, "public static void Clear(SoulState soul)");
            Assert.Contains("Disarm(soul, true);", clear);
        }

        [Fact]
        public void Wire_CfgKeyIsBoundLocalDefaultOnWithLocalizationMapping()
        {
            // 新 cfg 键：节名/键名必须是字面量（ConfigLocalizationRules 两把源码锁按字面量匹配），默认开、每人本地
            string plugin = HostSource();
            Assert.Contains("CfgAimCastMode = BindLocal(\"范围可视化\", \"施法瞄准模式\", true,", plugin);
            bool mapped = false;
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (mapping.NewSection == "范围可视化" && mapping.NewKey == "施法瞄准模式") mapped = true;
            }
            Assert.True(mapped, "新键必须在 ConfigLocalizationRules 映射表里（否则「映射表覆盖全部 Bind」锁红）");
        }

        [Fact]
        public void Wire_SessionBookUsesWeakTableLikeSkillCastStateRuntime()
        {
            // 账本形态：ConditionalWeakTable（内存态、不落存档、SoulState 回收即失效）
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            Assert.Contains("ConditionalWeakTable<SoulState, AimSession>", runtime);
            Assert.DoesNotContain("[Serializable]", runtime);
        }

        // ============================================================================================
        // 组 5b：原版 UI 取消源接线锁（G3 端内复验缺陷修正）
        // ============================================================================================

        [Fact]
        public void Wire_VanillaUiProbeIsTheSingleSourceAndLivesInOneMethod()
        {
            // 探针接线锁：六个原版 API 只在 VanillaUiOpen() 里各出现一次（禁在渲染层/热键层另写第二份判据）
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            string probe = ExtractMethodBody(runtime, "private static bool VanillaUiOpen()");
            Assert.Equal(1, CountOccurrences(runtime, "InventoryGui.IsVisible()"));
            Assert.Equal(1, CountOccurrences(runtime, "StoreGui.IsVisible()"));
            Assert.Equal(1, CountOccurrences(runtime, "Menu.IsVisible()"));
            Assert.Equal(1, CountOccurrences(runtime, "TextInput.IsVisible()"));
            Assert.Equal(1, CountOccurrences(runtime, "Minimap.InTextInput()"));
            // 刻意排除项的反向锁：`Hud.IsPieceSelectionVisible` 恒等于「手持建造工具」（IL 取证），
            // 收进取消源会让拿锤子的玩家永远收枪——运行时不得出现它
            Assert.DoesNotContain("Hud.IsPieceSelectionVisible", runtime);
            foreach (string api in new[]
                     {
                         "InventoryGui.IsVisible()", "StoreGui.IsVisible()", "Menu.IsVisible()",
                         "TextInput.IsVisible()", "Minimap.InTextInput()",
                     })
            {
                Assert.Contains(api, probe);
            }
            // 判据本体必须是 Core 纯函数（不在探针里现算 || 链）
            Assert.Contains("PreCastAimRules.IsVanillaUiOpen(", probe);
        }

        [Fact]
        public void Wire_VanillaUiProbeHasExactlyTwoConsumers()
        {
            // 两个消费点、同一个探针：
            //   ① IsCancelSource（开场中进 UI ⇒ 收枪） ② OnKeyDown（UI 里按键 ⇒ 不做瞄准，回落旧直发）
            string runtime = StripComments(ReadSrc("src", "PreCastAimRuntime.cs"));
            Assert.Equal(1, CountOccurrences(runtime, "private static bool VanillaUiOpen()")); // 定义只此一份
            // 总出现 = 1 定义 + 2 消费点；再多的调用点意味着多出一条判据分支
            Assert.Equal(3, CountOccurrences(runtime, "VanillaUiOpen()"));

            string cancel = ExtractMethodBody(runtime, "private static bool IsCancelSource(Player player, bool typing, bool suppressGameHotkeys)");
            Assert.Contains("VanillaUiOpen(),", cancel);
            // 取消源必须作为 ResolveCancel 的实参传入（与其它源同层级），而不是在 Tick/Disarm 里另判
            Assert.Contains("PreCastAimRules.ResolveCancel(", cancel);
            Assert.True(cancel.IndexOf("VanillaUiOpen(),", StringComparison.Ordinal)
                        > cancel.IndexOf("PreCastAimRules.ResolveCancel(", StringComparison.Ordinal),
                "探针必须是 ResolveCancel 的实参（同在 Eight 源表里仲裁），不是在 ResolveCancel 之后追加判断");

            string onKeyDown = ExtractMethodBody(runtime,
                "public static bool OnKeyDown(SoulState soul, Player player, int slot, ConfigEntry<KeyboardShortcut> shortcut, bool typing)");
            Assert.Contains("if (VanillaUiOpen()) return false;", onKeyDown);
            // 且必须在 Arm 之前（在 UI 里按键不开场）
            Assert.True(onKeyDown.IndexOf("if (VanillaUiOpen()) return false;", StringComparison.Ordinal)
                        < onKeyDown.IndexOf("s_sessions.Add(soul, session);", StringComparison.Ordinal));
        }

        [Fact]
        public void Wire_VanillaUiProbeIsNotDuplicatedInOtherLayers()
        {
            // 负向锁：其它层不得自建「背包/菜单打开」判据（否则两份判据分叉 = 下次复验又漏一格）。
            // 只查**本缺陷新引入**的两项（Menu.IsVisible / TextInput.IsVisible / Minimap.InTextInput 是 m8 飞行链
            // 的既有合法调用，全仓多处在用，不能一刀切禁）；注释不参与（已剔）。
            foreach (string file in SourceFiles("src"))
            {
                string name = Path.GetFileName(file);
                if (name == "PreCastAimRuntime.cs") continue;
                string code = StripComments(File.ReadAllText(file, Encoding.UTF8));
                Assert.DoesNotContain("Hud.IsPieceSelectionVisible()", code);
                Assert.DoesNotContain("StoreGui.IsVisible()", code);
            }
        }

        [Fact]
        public void Wire_CancelSourceTableHasTheVanillaUiSlot()
        {
            // 取消源枚举必须真有 MenuOpen 这一格（不是把原版 UI 假装成 ModalWindow）
            Assert.True(Enum.IsDefined(typeof(PreCastAimCancel), PreCastAimCancel.MenuOpen));
            Assert.Equal(PreCastAimCancel.MenuOpen, Cancel(vanillaUi: true));
            Assert.Equal(PreCastAimCancel.ModalWindow, Cancel(suppressed: true));
            // 两格不得同值（否则日志/目检无法区分「我方弹窗」与「原版背包」）
            Assert.NotEqual((int)PreCastAimCancel.MenuOpen, (int)PreCastAimCancel.ModalWindow);
        }

        // ============================================================================================
        // 变异体（错版实现）：只在本文件里存在，用于「每例强制分歧断言」
        // ============================================================================================

        /// <summary>变异：Idle 也按松手施放（无会话发射）。</summary>
        private static PreCastAimDecision MutantIdleCastsOnRelease(PreCastAimState state, PreCastAimInputs i)
        {
            if (state == PreCastAimState.Idle)
            {
                return new PreCastAimDecision(i.ComboHeld ? PreCastAimAction.None : PreCastAimAction.Cast, PreCastAimState.Idle);
            }
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：任何状态都先报取消（Idle 也报）。</summary>
        private static PreCastAimDecision MutantCancelAlways(PreCastAimState state, PreCastAimInputs i)
        {
            if (i.CancelSource) return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：显示阈值放宽 50ms。</summary>
        private static PreCastAimDecision MutantEarlyThreshold(PreCastAimState state, PreCastAimInputs i)
        {
            if (state == PreCastAimState.Pending && i.ComboHeld && !i.CancelSource && i.CfgEnabled && i.Eligible
                && PreCastAimRules.SanitizeHeldSeconds(i.HeldSeconds) >= PreCastAimRules.AimShowDelay - 0.05f)
            {
                return new PreCastAimDecision(PreCastAimAction.ShowPreview, PreCastAimState.Aiming);
            }
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：显示阈值写成严格大于（丢掉等号那一帧）。</summary>
        private static PreCastAimDecision MutantStrictThreshold(PreCastAimState state, PreCastAimInputs i)
        {
            return MutantPendingTail(state, i, PreCastAimRules.SanitizeHeldSeconds(i.HeldSeconds) > PreCastAimRules.AimShowDelay);
        }

        /// <summary>变异：显示阈值写成恰好等于（把 >= 写成 ==）⇒ 持续按住反而永不显示。</summary>
        private static PreCastAimDecision MutantExactThresholdOnly(PreCastAimState state, PreCastAimInputs i)
        {
            return MutantPendingTail(state, i, PreCastAimRules.SanitizeHeldSeconds(i.HeldSeconds) == PreCastAimRules.AimShowDelay);
        }

        /// <summary>变异：阈值判据写成 !(held &lt; delay) —— NaN 会「不小于阈值」。</summary>
        private static PreCastAimDecision MutantNotLessThanThreshold(PreCastAimState state, PreCastAimInputs i)
        {
            return MutantPendingTail(state, i, !(i.HeldSeconds < PreCastAimRules.AimShowDelay));
        }

        /// <summary>错版 Pending 尾段：除「是否显示」以外的分支照真实实现，只把阈值判据换成调用方给的错版。</summary>
        private static PreCastAimDecision MutantPendingTail(PreCastAimState state, PreCastAimInputs i, bool shows)
        {
            if (state == PreCastAimState.Idle) return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Idle);
            if (i.CancelSource || !i.CfgEnabled || !i.Eligible) return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            if (!i.ComboHeld) return new PreCastAimDecision(PreCastAimAction.Cast, PreCastAimState.Idle);
            if (state == PreCastAimState.Aiming) return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Aiming);
            return shows
                ? new PreCastAimDecision(PreCastAimAction.ShowPreview, PreCastAimState.Aiming)
                : new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Pending);
        }

        /// <summary>变异：已在显示态仍每帧要求 ShowPreview（白付目标查询）。</summary>
        private static PreCastAimDecision MutantShowEveryFrame(PreCastAimState state, PreCastAimInputs i)
        {
            if (state == PreCastAimState.Aiming && i.ComboHeld && !i.CancelSource && i.CfgEnabled && i.Eligible)
            {
                return new PreCastAimDecision(PreCastAimAction.ShowPreview, PreCastAimState.Aiming);
            }
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：必须进过 Aiming 才允许施法（轻点直接废掉）。</summary>
        private static PreCastAimDecision MutantNeedAimingToCast(PreCastAimState state, PreCastAimInputs i)
        {
            if (state == PreCastAimState.Pending && !i.ComboHeld && !i.CancelSource && i.CfgEnabled && i.Eligible)
            {
                return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Idle);
            }
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：把「松手」误当成「取消」（按不出技能）。</summary>
        private static PreCastAimDecision MutantReleaseAsCancel(PreCastAimState state, PreCastAimInputs i)
        {
            if (!i.ComboHeld) return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：松手优先于取消（同帧双结算 / 想放弃却打出去）。</summary>
        private static PreCastAimDecision MutantReleaseFirst(PreCastAimState state, PreCastAimInputs i)
        {
            if (state != PreCastAimState.Idle)
            {
                if (!i.ComboHeld) return new PreCastAimDecision(PreCastAimAction.Cast, PreCastAimState.Idle);
                if (i.CancelSource) return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            }
            return PreCastAimRules.Decide(state, i);
        }

        /// <summary>变异：完全忽略取消源。</summary>
        private static PreCastAimDecision MutantIgnoreCancel(PreCastAimState state, PreCastAimInputs i)
        {
            return PreCastAimRules.Decide(state, new PreCastAimInputs(i.CfgEnabled, i.Eligible, i.ComboHeld, i.HeldSeconds, false));
        }

        /// <summary>变异：忽略「cfg 关 / 资格失效」∈ 前提失效判据。</summary>
        private static PreCastAimDecision MutantIgnorePrecondition(PreCastAimState state, PreCastAimInputs i)
        {
            return PreCastAimRules.Decide(state, new PreCastAimInputs(true, true, i.ComboHeld, i.HeldSeconds, i.CancelSource));
        }

        /// <summary>变异：时钟不做垃圾钳制，且阈值判据用 !(held &lt; delay)（NaN 会「不小于阈值」）。</summary>
        private static PreCastAimDecision MutantNoSanitize(PreCastAimState state, PreCastAimInputs i)
        {
            return MutantNotLessThanThreshold(state, i);
        }

        /// <summary>变异：IsHeld 口径（裸修饰键排除）—— 冲刺一按就被判成松手。</summary>
        private static bool MutantStrictHeld(bool mainKeyHeld, int declaredModifiers)
        {
            return ShortcutModifierRules.BareModifierBlocks(declaredModifiers, true) == false && mainKeyHeld;
        }

        /// <summary>变异：取消源表整格丢失（不识别指定那一个源）。</summary>
        private static PreCastAimCancel MutantCancelIgnoring(PreCastAimCancel ignored)
        {
            // 「忘了这一个源」的错版 = 该源分支被删，单独触发时只剩 None
            return PreCastAimRules.ResolveCancel(false, false, false, false, false, false, false, false, false);
        }

        /// <summary>变异：原版 UI 判据只认背包（漏商店/菜单/命名框/地图标记）。</summary>
        private static bool MutantVanillaOnlyInventory(bool inventory, bool store, bool menu, bool textInput, bool minimapText)
        {
            return inventory;
        }

        /// <summary>变异：形态白名单一律放行。</summary>
        private static bool MutantShapeAlwaysTrue(SkillTargeting kind)
        {
            return true;
        }

        // ============================================================================================
        // 断言与 IO 助手
        // ============================================================================================

        private static void AssertAction(PreCastAimDecision decision, PreCastAimAction action, PreCastAimState nextState, string why)
        {
            Assert.True(action == decision.Action,
                "期望动作 " + action + "，实得 " + decision.Action + "（" + why + "）");
            Assert.True(nextState == decision.NextState,
                "期望后续状态 " + nextState + "，实得 " + decision.NextState + "（" + why + "）");
        }

        private static readonly Lazy<string> s_pluginRaw = new Lazy<string>(() => ReadSrcRaw("src", "DouluoDalu.cs"));
        private static readonly Lazy<string> s_plugin = new Lazy<string>(() => StripComments(ReadSrcRaw("src", "DouluoDalu.cs")));

        /// <summary>DouluoDalu.cs 源码（已剔注释：接线锁一律跑在这上面，禁注释满足锁）。</summary>
        private static string HostSource()
        {
            return s_plugin.Value;
        }

        /// <summary>取 <paramref name="index"/> 所在的整行（已剔注释文本；同行断言用）。</summary>
        /// <summary>取某花括号块的「块头」：上一个 <c>; { }</c> 之后到该 <c>{</c> 之前的文本（空白归一）。</summary>
        private static string BlockHeaderBefore(string text, int openIndex)
        {
            int i = openIndex - 1;
            while (i >= 0)
            {
                char c = text[i];
                if (c == ';' || c == '{' || c == '}') break;
                i--;
            }
            return NormalizeWhitespace(text.Substring(i + 1, openIndex - i - 1));
        }

        /// <summary>块头是否是条件/循环/异常捕获（这些包裹会让语句变成「有条件执行」）。</summary>
        private static bool IsConditionalHeader(string header)
        {
            if (string.IsNullOrEmpty(header)) return false;
            return header.Contains("if (") || header.Contains("else") || header.Contains("while (")
                || header.Contains("for (") || header.Contains("switch (") || header.Contains("catch")
                || header.Contains("foreach (");
        }

        private static string NormalizeWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool lastSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    if (!lastSpace) sb.Append(' ');
                    lastSpace = true;
                    continue;
                }
                lastSpace = false;
                sb.Append(text[i]);
            }
            return sb.ToString().Trim();
        }

        private static string LineOf(string text, int index)
        {
            if (string.IsNullOrEmpty(text) || index < 0 || index >= text.Length) return "";
            int start = text.LastIndexOf('\n', Math.Max(0, index - 1));
            start = start < 0 ? 0 : start + 1;
            int end = text.IndexOf('\n', index);
            if (end < 0) end = text.Length;
            return text.Substring(start, end - start);
        }

        private static List<string> SourceFiles(string relative)
        {
            var list = new List<string>();
            CollectSourceFiles(Path.Combine(RepoRoot(), relative), list);
            return list;
        }

        private static void CollectSourceFiles(string dir, List<string> sink)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.GetFiles(dir, "*.cs")) sink.Add(file);
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (name == "bin" || name == "obj") continue;
                CollectSourceFiles(sub, sink);
            }
        }

        private static string ReadSrc(params string[] parts)
        {
            return StripComments(ReadSrcRaw(parts));
        }

        private static string ReadSrcRaw(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
