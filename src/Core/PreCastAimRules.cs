using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G3（规格书 §5-G3）：「长按瞄准 · 松手施法」（LoL 式技能指示器）的
    // **纯状态机核心**。零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // 为什么独立成一个 Core 规则层（而不是把判断塞进宿主的 Update）：
    //   §10-R1 把 G3 定为「新最大风险」——cfg 开时全部可瞄准瞬时技的**施放时点从 KeyDown 移到 KeyUp**，
    //   轻点/亚帧轻点/修饰键先松/取消源与松手同帧竞争，任何一格判错都是「按不出技能 / 误发射 /
    //   取消却扣费」级手感事故。这类格子必须能在离线环境逐格枚举断言（真值表），
    //   不能靠端内手点碰运气（本仓纪律：文本存在性锁 ≠ 行为锁，行为锁优先纯函数 + 真值表）。
    //
    // 状态机（四格）：
    //   Idle    —— 无会话（按键直发的旧世界；Arm 由宿主的 OnKeyDown 单独负责，见 PreCastAimRuntime）
    //   Pending —— 已 Arm、指示器**尚未**显示（已按秒数 < AimShowDelay）
    //   Aiming  —— 指示器已显示（驱动每帧自更新，本层只在「几何/mul 变了」时要求重调 BeginPreview）
    //   Cast / Cancel 是一次性的**动作**（不是驻留态）：执行后会话回到 Idle。
    //
    // 同帧优先级（镜像引导链 DdChannelBase.TickChannelInput「取消优先级高于松手结算」的既定口径，
    // src/SkillProjectiles.cs:1240-1250）：**取消源 > 会话前提失效 > 松手施法 > 显示阈值**。
    // 顺序由 tests/PreCastAimRulesTests.cs 的顺序锁钉死（文本位置锁 + 行为真值表双保险）。
    //
    // 常量隔离（§5-G3 硬要求）：AimShowDelay（0.12s，本类唯一真源）与 ChannelInputRules.GuardSeconds
    // （0.4s，引导防误触窗）**语义不同、各自独立**——一个是「按住多久才画指示器」，
    // 一个是「多短算点按」。禁复用、禁耦合、禁在宿主另写第二份字面量。
    //
    // 文档归口：G5 的 docs/参数契约.md §17 常量表收录 0.12s；本片（G3）只负责「Core 常量单源 +
    // 源码锁」，不新建章号（章号语义撞车即使 hunk 不重叠也会炸，见规格书 §9）。
    // ============================================================================================

    /// <summary>
    /// 瞄准会话状态。<see cref="Idle"/> = 无会话（既没 Arm 也没预览）；
    /// <see cref="Pending"/> = 已 Arm、指示器未显示；<see cref="Aiming"/> = 指示器已显示。
    /// </summary>
    public enum PreCastAimState
    {
        Idle = 0,
        Pending = 1,
        Aiming = 2,
    }

    /// <summary>每帧决策产出的**动作**（一次性；不是驻留态）。</summary>
    public enum PreCastAimAction
    {
        /// <summary>本帧什么都不做（继续按住、未到显示阈值 / 已在显示态且几何未变）。</summary>
        None = 0,
        /// <summary>进入显示态：调 DdAimFeedbackPreview.BeginPreview 画指示器。</summary>
        ShowPreview = 1,
        /// <summary>松手施法：先 EndPreview，再走 SkillSystem.Cast 完整入口（扣费/CD/预算门全在原管线）。</summary>
        Cast = 2,
        /// <summary>取消会话：零扣费零 CD，只 EndPreview + 清账本（取消源 / 前提失效）。</summary>
        Cancel = 3,
    }

    /// <summary>
    /// 一次决策的完整结果：<see cref="Action"/> = 本帧要做的事，<see cref="NextState"/> = 做完之后的状态
    /// （Cast/Cancel ⇒ <see cref="PreCastAimState.Idle"/>）。
    /// </summary>
    public readonly struct PreCastAimDecision
    {
        public readonly PreCastAimAction Action;
        public readonly PreCastAimState NextState;

        public PreCastAimDecision(PreCastAimAction action, PreCastAimState nextState)
        {
            Action = action;
            NextState = nextState;
        }

        public bool ShouldCast { get { return Action == PreCastAimAction.Cast; } }
        public bool ShouldCancel { get { return Action == PreCastAimAction.Cancel; } }
        public bool ShouldShowPreview { get { return Action == PreCastAimAction.ShowPreview; } }

        public override string ToString()
        {
            return Action + "/" + NextState;
        }
    }

    /// <summary>
    /// 取消源（§5-G3「取消路径」表）。枚举而不是布尔：端内目检/日志要能回答「到底哪个源把瞄准收掉的」，
    /// 且每个源在真值表里各占一格（禁把它们合成一个 bool 后只能测「有一个源」）。
    /// </summary>
    public enum PreCastAimCancel
    {
        None = 0,
        /// <summary>右键（明确放弃）。</summary>
        RightClick = 1,
        /// <summary>Esc（模态窗占用时不抢，与 ChannelInputRules.ShouldCancel 同词汇）。</summary>
        Escape = 2,
        /// <summary>
        /// 我方模态栈打开（UiModalStack.IsAnyOpen：工坊/贼醒面板/管理面板…）或打字中（控制台/聊天）。
        /// <b>注意：这项不含原版背包/菜单</b>——它们不在 UiModalStack 语义内（那是**本 mod 自己的**弹窗栈），
        /// 原版 UI 归 <see cref="MenuOpen"/>（G3 端内复验缺陷修正，2026-12-04）。
        /// </summary>
        ModalWindow = 3,
        /// <summary>死亡。</summary>
        Dead = 4,
        /// <summary>硬直。</summary>
        Staggering = 5,
        /// <summary>陨石俯冲输入锁（MeteorDescentRuntime.IsLockingInput）。</summary>
        MeteorLock = 6,
        /// <summary>真身入场（TrueBodyInput.IsActive）。</summary>
        TrueBody = 7,
        /// <summary>
        /// **原版 UI 打开**：背包/制作（Tab）、商店、Esc 暂停菜单、命名输入框、地图标记命名。
        /// 为什么必须单独占一格（而不是并进 <see cref="ModalWindow"/>）：`UiModalStack` 只装**本 mod 自己的**弹窗，
        /// 原版背包根本不在里面 ⇒ 复验实测「长按瞄瞄准中按 Tab ⇒ 指示器不消失、松手仍施放」（cd21.6 + 扣魂）。
        /// 判据单源 = <see cref="PreCastAimRules.IsVanillaUiOpen"/>（禁在渲染层/热键层另写第二份）。
        /// </summary>
        MenuOpen = 8,
    }

    /// <summary>
    /// 一帧的输入快照（全部由宿主算好喂进来，本层不读 Unity 输入）：
    /// <see cref="CfgEnabled"/> = 「施法瞄准模式」cfg；<see cref="Eligible"/> = 轻前置资格（见 <see cref="PreCastAimRules.IsEligible"/>）；
    /// <see cref="ComboHeld"/> = 组合键是否**仍完整按住**（ShortcutInput.IsComboHeld 单源：裸 Shift 不破坏、修饰键先松算已松手）；
    /// <see cref="HeldSeconds"/> = 已按住秒数（现在 - ArmAt，本层会做垃圾输入钳制）；
    /// <see cref="CancelSource"/> = 任一取消源成立（右键/Esc/模态窗/死亡/硬直/陨石输入锁/真身入场/切槽）。
    /// </summary>
    public readonly struct PreCastAimInputs
    {
        public readonly bool CfgEnabled;
        public readonly bool Eligible;
        public readonly bool ComboHeld;
        public readonly float HeldSeconds;
        public readonly bool CancelSource;

        public PreCastAimInputs(bool cfgEnabled, bool eligible, bool comboHeld, float heldSeconds, bool cancelSource)
        {
            CfgEnabled = cfgEnabled;
            Eligible = eligible;
            ComboHeld = comboHeld;
            HeldSeconds = heldSeconds;
            CancelSource = cancelSource;
        }
    }

    /// <summary>
    /// 长按瞄准·松手施法的纯规则层（零状态；会话状态由宿主 <see cref="PreCastAimRuntime"/> 持有）。
    /// </summary>
    public static class PreCastAimRules
    {
        /// <summary>
        /// 指示器显示阈值（秒）：按住持续 ≥ 本值才 <c>BeginPreview</c>。
        /// <b>唯一真源</b>（宿主与测试都读这里）；不是 cfg（端内手感调参只动这一处，文档表归 G5 §17）。
        /// 与 <see cref="ChannelInputRules.GuardSeconds"/>（0.4s 引导防误触窗）语义无关，**禁复用禁耦合**。
        /// 轻点秒发口径：本值同时也是「点按 vs 长按」的分界——窗内松手 = 指示器从未显示 + 直接 Cast，
        /// 人手感受到的延迟 = 手指物理停留时长，本层不加任何人造延迟。
        /// </summary>
        public const float AimShowDelay = 0.12f;

        /// <summary>
        /// 每帧决策（总函数：任何状态 + 任何输入都有确定输出，绝不抛、绝不返回歧义值）。
        ///
        /// 判定顺序（与引导链同一优先级口径，禁调换）：
        /// <list type="number">
        /// <item>Idle ⇒ 无会话，任何输入都不施放（Arm 由宿主 OnKeyDown 负责；防「无会话却发射」）。</item>
        /// <item>取消源 ⇒ Cancel（**先于松手**：同帧右键/模态窗/死亡不该变成一次施法）。</item>
        /// <item>cfg 关 / 资格失效 ⇒ Cancel（技能被卸下、进真身、切了引导技…都只收枪不施放）。</item>
        /// <item>组合键已松 ⇒ Cast（轻点、过阈值松手、修饰键先松都走这一格；**零人为延迟**）。</item>
        /// <item>仍按住：已 Aiming 保持；未到阈值 Pending；到阈值 ShowPreview ⇒ Aiming。</item>
        /// </list>
        /// </summary>
        public static PreCastAimDecision Decide(PreCastAimState state, PreCastAimInputs inputs)
        {
            if (state == PreCastAimState.Idle)
            {
                // 无会话 ⇒ 本层无事可做。绝不在这里「看到松手就施放」：没有 Arm 过就不该有 Cast。
                return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Idle);
            }

            // ① 取消源优先（同帧取消 vs 松手 ⇒ 取消赢；镜像 TickChannelInput，防同帧双结算）
            if (inputs.CancelSource)
            {
                return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            }

            // ② 会话前提失效（cfg 被关 / 资格不再成立）⇒ 收枪，不施放（零扣费零 CD 的唯一出口）
            if (!inputs.CfgEnabled || !inputs.Eligible)
            {
                return new PreCastAimDecision(PreCastAimAction.Cancel, PreCastAimState.Idle);
            }

            // ③ 松手 ⇒ 施法（轻点/长按无差别：指示器显不显示都不影响施放时点）
            if (!inputs.ComboHeld)
            {
                return new PreCastAimDecision(PreCastAimAction.Cast, PreCastAimState.Idle);
            }

            // ④ 仍按住：已在显示态就不再重复 ShowPreview（驱动每帧自更新，重复 Begin 只是白付一次目标查询）
            if (state == PreCastAimState.Aiming)
            {
                return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Aiming);
            }
            if (SanitizeHeldSeconds(inputs.HeldSeconds) >= AimShowDelay)
            {
                return new PreCastAimDecision(PreCastAimAction.ShowPreview, PreCastAimState.Aiming);
            }
            return new PreCastAimDecision(PreCastAimAction.None, PreCastAimState.Pending);
        }

        /// <summary>
        /// 已按住秒数的垃圾输入钳制：NaN / Infinity / 负数一律回 0（**禁静默当成「按住很久」**——
        /// 那会让指示器在时钟跳变帧突然弹出；也禁当成负数让阈值永远不过）。解析失败禁静默口径同 §8。
        /// </summary>
        public static float SanitizeHeldSeconds(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return 0f;
            return seconds > 0f ? seconds : 0f;
        }

        /// <summary>
        /// 本形态是否有可画的范围投影（cone / circle 三态 / line / point / front_single）。
        /// 真源 = <see cref="AimFeedbackRules.ShapeOf"/> 的形状派生（同一份 Core 规则）：
        /// 这里只做「有没有形状」的布尔收口，不另写一套形态白名单（防两处漂移）。
        /// <see cref="SkillTargeting.Self"/> / <see cref="SkillTargeting.None"/> ⇒ false（无选敌 = 无可指示）。
        /// </summary>
        public static bool HasProjectableShape(SkillTargeting kind)
        {
            switch (kind)
            {
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyFrontSingle:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.EnemyLine:
                case SkillTargeting.WorldTerrain:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 「轻前置」资格判据（§5-G3 施工面 §4）：**只判能不能进瞄准态**，
        /// 完整扣费 / CD / 充能 / 预算 / 前置门一律留在松手后的 <c>SkillSystem.CastSkill</c> 原管线
        /// （本层判得越多，与真管线漂移的面就越大——这是刻意的最小化）。
        ///
        /// 全部为假才允许 Arm；任一为真即「不归瞄准管」，宿主当场回落旧直发（逐字节等价旧行为）：
        /// <paramref name="cfgEnabled"/> 关、「施法瞄准模式」cfg 关；
        /// <paramref name="hasPlan"/> 假：取不到执行计划（数据缺失 / 自定义定义未注册）；
        /// <paramref name="kind"/> 无投影形状：<see cref="SkillTargeting.Self"/> / <see cref="SkillTargeting.None"/>；
        /// <paramref name="isChannelHold"/> 真：引导技互斥路由（引导自己的「按住=引导、松手=结算」语义更强，
        ///   包进瞄准态会破坏 W01_A02「松手齐射」既定手感，见规格书 §5-G3 调和段）；
        /// <paramref name="needsArming"/> 真：地图选点技保留既有武装态（交互重做归 21 单）；
        /// <paramref name="isTrueBodySlot"/> 真：slot7 武魂真身不是魂技；
        /// <paramref name="passiveSkill"/> 真：被动技无施法动作，指示器无从挂接；
        /// <paramref name="trueBodyInputActive"/> 真：真身期怪物技输入接管（第 0 层），不走普通魂技链。
        /// </summary>
        public static bool IsEligible(
            bool cfgEnabled,
            bool hasPlan,
            SkillTargeting kind,
            bool isChannelHold,
            bool needsArming,
            bool isTrueBodySlot,
            bool passiveSkill,
            bool trueBodyInputActive)
        {
            if (!cfgEnabled) return false;
            if (!hasPlan) return false;
            if (!HasProjectableShape(kind)) return false;
            if (isChannelHold) return false;
            if (needsArming) return false;
            if (isTrueBodySlot) return false;
            if (passiveSkill) return false;
            if (trueBodyInputActive) return false;
            return true;
        }

        /// <summary>
        /// 取消源仲裁（纯函数，§5-G3「取消路径」表的唯一实现）：返回**获胜的源**（None = 无取消）。
        ///
        /// 优先级：右键（明确放弃）&gt; Esc（模态窗占用时不抢）&gt; 我方模态/打字 &gt; **原版 UI（背包/菜单）** &gt;
        /// 死亡 &gt; 硬直 &gt; 陨石输入锁 &gt; 真身入场。为什么用枚举而不是 bool：端内目检要能回答「哪个源把瞄准收掉的」，
        /// 且每个源在真值表里各占一格（合成一个 bool 就只能测「有一个源」，等于五个源裸奔）。
        ///
        /// <b>翻滚不在此列</b>（§5-G3 有意与引导偏差）：瞄准是施法前态，边滚边瞄是合理诉求；
        /// 引导里翻滚 = 脱身（语义不同）。本函数**没有 dodge 形参**——“涻动不取消”是结构性的，
        /// 不靠调用方传 false（传错就静默失效）。
        /// </summary>
        public static PreCastAimCancel ResolveCancel(
            bool rightClick,
            bool escape,
            bool escapeBlockedByModal,
            bool suppressedHotkeys,
            bool vanillaUiOpen,
            bool dead,
            bool staggering,
            bool meteorLock,
            bool trueBodyActive)
        {
            if (rightClick) return PreCastAimCancel.RightClick;
            if (escape && !escapeBlockedByModal) return PreCastAimCancel.Escape;
            if (suppressedHotkeys) return PreCastAimCancel.ModalWindow;
            if (vanillaUiOpen) return PreCastAimCancel.MenuOpen;
            if (dead) return PreCastAimCancel.Dead;
            if (staggering) return PreCastAimCancel.Staggering;
            if (meteorLock) return PreCastAimCancel.MeteorLock;
            if (trueBodyActive) return PreCastAimCancel.TrueBody;
            return PreCastAimCancel.None;
        }

        /// <summary>
        /// 原版 UI 是否打开（必须让瞄准收枪的唯一判据）：背包/制作、商店、Esc 暂停菜单、命名输入框、
        /// 地图标记命名 —— 任一为真即「玩家正在看界面，不是在瞄」；此时按住的那把键
        /// **已不再表达瞄准意图**，必须立即收枪（零扣费零 CD）且**先于松手施法**判定。
        ///
        /// 为什么不在 <see cref="HotkeyGatingRules.SuppressGameHotkeys"/> 里加（更彻底的修法）而只做取消源：
        /// 那条门禁是全 mod 共用的（魂技/食物/箭矢/U/H/Y 全吃），动它 = 把「背包开着时所有热键失效」这个
        /// 新语义推给所有功能，远超本缺陷（瞄准不取消）的范围，与 cfg 关旧路也会不一致。
        /// 本函数只管「瞄准态的取消判定」一格，不改变其它功能的按键语义。
        ///
        /// 刻意不收的项（IL 取证后的取舍，不是省略）：
        /// <c>Hud.IsPieceSelectionVisible()</c> —— 反编译 `assembly_valheim.dll` 得：
        /// 方法体 = <c>m_instance != null &amp;&amp; m_buildUi.gameObject.activeSelf</c>，而 `BuildUi.Update` 在
        /// <c>Player.GetBuildTool() != null</c>（手持锤子等建造工具）时就调 `OpenBuildMenu()` ⇒ **手持锤子恒真**。
        /// 收进来会变成「拿着锤子瞄技永远收枪」（假阳性），比漏判更坏。
        /// <c>PlayerCustomizaton.IsBarberGuiVisible()</c> 同排除（理发店只能在基地按钮打开，与战斗无交集；
        /// 同 <see cref="TrueBodyFlight"/> 飞行让权名单的取舍口径）。
        /// </summary>
        public static bool IsVanillaUiOpen(
            bool inventoryVisible,
            bool storeVisible,
            bool menuVisible,
            bool textInputVisible,
            bool minimapTextInput)
        {
            return inventoryVisible || storeVisible || menuVisible || textInputVisible || minimapTextInput;
        }

        /// <summary>
        /// 切槽口径（§5-G3 取消路径末行）：按下的槽位 ≠ 当前会话槽位 ⇒ 旧会话**收枪不施放**。
        /// 为什么不是 v1 推荐的「切换瞄准」：长按语义下会变成「松哪个键发射哪个技」的归属歧义
        /// （两个键同时按住时归属不可预期），取消 + 新键按自身资格重新处理才是唯一可预期的行为。
        /// </summary>
        public static bool ShouldDisarmForOtherSlot(int activeSlot, int pressedSlot)
        {
            if (activeSlot <= 0) return false;
            return pressedSlot > 0 && pressedSlot != activeSlot;
        }
    }
}
