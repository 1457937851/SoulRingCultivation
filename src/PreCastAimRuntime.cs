using System;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G3（规格书 §5-G3）：长按瞄准 · 松手施法 —— **运行时**（会话账本 + 输入仲裁 + 预览驱动）。
    //
    // 分工：能不能施放/扣多少费全归 SkillSystem.Cast 原管线（本文件**不复制任何一道闸**，
    // 也**绝不**碰 SpendSpirit / SetCooldown / soul.Save —— 瞄准是施法前态，零代价零 CD）；
    // 本文件只做四件事：
    //   ① 账本：按 SoulState 挂「当前正在瞄准哪个槽」（ConditionalWeakTable，范式同 SkillCastStateRuntime
    //      src/SkillCastStateRuntime.cs:39-42；内存态不落存档，出世界清账）；
    //   ② 键按下（OnKeyDown）：判轻前置资格 → Arm 会话；不归瞄准管的（引导技 / 地图选点 / 被动 / 真身期）
    //      返回 false 让宿主当场回落逐字节旧路径；
    //   ③ 每帧（Tick）：取消源 > 资格失效 > 松手施法 > 显示阈值的优先级裁决（顺序真源在 Core
    //      PreCastAimRules.Decide，本文件只喂输入、执行动作）。**无键按下也要跑**（松手/取消都靠轮询）；
    //   ④ 预览：plan + mul 每帧重算，只有「几何/倍率真的变了」才重调 BeginPreview（幂等，驱动自己每帧刷新
    //      朝向与目标染色）。全仓战斗侧 BeginPreview 调用点**只此一处**（编辑器另有 1 处旧签名，禁第三处）。
    //
    // 为什么松手用 IsComboHeld 轮询而不是 Input.GetKeyUp：GetKeyUp(MainKey) 会漏「修饰键先松」，
    // 且与 ShortcutInput 的裸修饰键口径打架（ShortcutInput.cs:8-14 注释史）。IsComboHeld 把两个坑都填平了
    // （裸 Shift 冲刺不破坏按住态；任一已声明修饰键先松 = 已松手）——与引导链同一单源。
    //
    // 身份单源：槽 → 定义身份一律走 SkillSlotRebindRuntime.TryResolve（G44 层 1，与 SkillSystem.Cast
    // 入口 src/SkillSystem.cs:1961-1965 同款单源，源码锁钉两处配对）；计划最终形态再过 G41 变体（插点 B）
    // 与 G40 年份曲线（层 3）——与 CastSkill 的最终 plan 同链，保证「所见 = 所伤」。
    //
    // 出世界：Clear 同时挂在 SkillSystem.ResetOnExitWorld 链**与** DouluoDalu.Update 里那道
    // 「世界态跳变」检测（不被 CfgEnabled 早退门控的落点——m18 V5 教训：挂在那条被门控的链上，
    // 总开关一关就整链丢失 ⇒ 跨档残留一张指示器）。
    // ============================================================================================

    /// <summary>
    /// 长按瞄准 · 松手施法运行时（每名本地玩家至多一个会话；账本按 SoulState 弱引用挂载）。
    /// </summary>
    public static class PreCastAimRuntime
    {
        /// <summary>
        /// 一次瞄准会话。<c>ArmAt</c> = 按下时刻（Time.time）；<c>BaseSkill</c> = 槽扫描出的**原始**身份 A
        /// （每帧再叠 G44 重绑层得到 B，禁把 B 缓存成 BaseSkill —— 否则 15s 窗口过期后会一直用替身身份）。
        /// </summary>
        private sealed class AimSession
        {
            public int Slot;
            public float ArmAt;
            public PreCastAimState State = PreCastAimState.Pending;
            public ConfigEntry<KeyboardShortcut> Shortcut;
            public LearnedSkill BaseSkill;

            // ---- 计划缓存（键 = 身份 + 年份 + 真身窗口）：命中就复用实例，避免每帧重建/分配 ----
            public SkillPrimitivePlan Plan;
            public int PlanYear = int.MinValue;
            public bool PlanTrueBody;
            public string PlanSkillId = "";
            public string PlanWuhunId = "";
            public int PlanSlot = int.MinValue;

            // ---- 年份质量 cfg 三维（M1-b，规格 §1.3 M8）：这三维进缓存键 ----
            // 理由：总开关 / 步长 / 封顶任一变化都会改变质量重建结果；只按 year 缓存会让「改 cfg 后」
            // 的第一个会话继续用旧倍率的预览形状（cfg 本身无热重载，但同会话内改值不能让缓存假命中）。
            public bool PlanQualityEnabled;
            public float PlanQualityStep = float.NaN;
            public float PlanQualityCap = float.NaN;

            // ---- 最近一次喂给预览的几何签名（用于「变了才重调 BeginPreview」） ----
            public PreviewKey Key;
            public bool HasKey;
        }

        /// <summary>
        /// 预览几何签名：BeginPreview 只消费「缩放后形状 + 倍率」（锚点/朝向由驱动每帧实时读 caster.transform，
        /// 不在签名里）。逐字段近似相等 ⇒ 认为画面不会变 ⇒ 不重调（Begin 会引发一次目标射线查询，60fps 白跑没必要）。
        /// </summary>
        private struct PreviewKey : IEquatable<PreviewKey>
        {
            public SkillTargeting Kind;
            public bool HasAngle;
            public float Radius;
            public float Angle;
            public float Range;
            public float Length;
            public float Width;
            public float Mul;

            public static PreviewKey Of(SkillPrimitivePlan plan, float mul)
            {
                TargetingPlan t = plan != null ? plan.Targeting : null;
                return new PreviewKey
                {
                    Kind = t != null ? t.Kind : SkillTargeting.None,
                    HasAngle = t != null && t.HasAngle,
                    Radius = t != null ? t.Radius : 0f,
                    Angle = t != null ? t.Angle : 0f,
                    Range = t != null ? t.Range : 0f,
                    Length = t != null ? t.Length : 0f,
                    Width = t != null ? t.Width : 0f,
                    Mul = mul,
                };
            }

            public bool Equals(PreviewKey other)
            {
                return Kind == other.Kind
                    && HasAngle == other.HasAngle
                    && Mathf.Approximately(Radius, other.Radius)
                    && Mathf.Approximately(Angle, other.Angle)
                    && Mathf.Approximately(Range, other.Range)
                    && Mathf.Approximately(Length, other.Length)
                    && Mathf.Approximately(Width, other.Width)
                    && Mathf.Approximately(Mul, other.Mul);
            }

            public override bool Equals(object obj)
            {
                return obj is PreviewKey && Equals((PreviewKey)obj);
            }

            public override int GetHashCode()
            {
                return ((int)Kind * 397) ^ (int)(Radius * 1000f) ^ (int)(Mul * 1000f);
            }
        }

        private static readonly ConditionalWeakTable<SoulState, AimSession> s_sessions =
            new ConditionalWeakTable<SoulState, AimSession>();

        /// <summary>「施法瞄准模式」cfg 当前值（null = 未绑定 ⇒ 视为关，退回逐字节旧路径）。</summary>
        private static bool AimModeEnabled
        {
            get { return DouluoPlugin.CfgAimCastMode != null && DouluoPlugin.CfgAimCastMode.Value; }
        }

        /// <summary>当前是否持有活跃会话（HUD/调试与测试用）。</summary>
        public static bool IsAiming(SoulState soul)
        {
            AimSession s;
            return soul != null && s_sessions.TryGetValue(soul, out s);
        }

        /// <summary>当前会话的槽位（0 = 无会话）。</summary>
        public static int ActiveSlot(SoulState soul)
        {
            AimSession s;
            if (soul == null || !s_sessions.TryGetValue(soul, out s)) return 0;
            return s.Slot;
        }

        // ============================================================================================
        // ① 键按下：Arm（不进 CastSkill，零扣费零 CD）
        // ============================================================================================

        /// <summary>
        /// 技能键按下（宿主已过 typing/模态门禁）。返回 true = 本键归瞄准管（本帧**不得**直发 Cast）；
        /// false = 不归瞄准管，宿主当场回落旧直发路径（引导技互斥路由 / 地图选点 / 被动 / 真身期 / 取不到计划…）。
        /// </summary>
        public static bool OnKeyDown(SoulState soul, Player player, int slot, ConfigEntry<KeyboardShortcut> shortcut, bool typing)
        {
            if (soul == null || player == null || shortcut == null || slot <= 0) return false;
            if (typing) return false; // 宿主同帧已用 suppressGameHotkeys 门禁，这里是第二道（防未来调用点漏门）
            // 原版 UI 打开（背包/菜单/命名框…）：本次按键**不做瞄准**，回落旧直发（与 cfg 关读法一致，零行为漂移）。
            // 它与下面 Tick 的取消源用**同一个探针**（VanillaUiOpen）：一个管「不在 UI 里开场」，一个管「开场中进 UI 就收枪」。
            if (VanillaUiOpen()) return false;

            // 切槽口径：别的槽按下 ⇒ 旧会话收枪（**不施放**），再按新键自己的资格重新处理。
            // 判定本身是 Core 纯函数 PreCastAimRules.ShouldDisarmForOtherSlot（同槽 = false ⇒ 维持会话不重建；
            // 这里不再自己写 `existing.Slot == slot` 比较——两份判据分叉就会变成「同槽被收/切槽不收」）。
            AimSession existing;
            if (s_sessions.TryGetValue(soul, out existing))
            {
                // 会话 Slot 恒 > 0（本方法首行门禁 slot <= 0 就返回，会话只能由本方法用正槽位建立），
                // 所以纯函数的 activeSlot <= 0 分支在运行时不可达——两套判据对可达输入逐格等价。
                if (!PreCastAimRules.ShouldDisarmForOtherSlot(existing.Slot, slot)) return true;
                Disarm(soul, true);
            }

            // 轻前置资格：plan 存在 + 有投影形状 + 非引导 + 非地图选点 + 非真身槽 + 非被动 + 非真身期 + cfg 开
            LearnedSkill baseSkill;
            if (!TryResolveSlotSkill(soul, slot, out baseSkill)) return false;
            LearnedSkill skill = ApplyRebind(soul, slot, baseSkill);
            SkillPrimitivePlan plan;
            if (!TryResolvePlan(soul, skill, null, out plan)) return false;
            if (!EvaluateEligibility(slot, skill, plan)) return false;

            var session = new AimSession
            {
                Slot = slot,
                ArmAt = Time.time,
                State = PreCastAimState.Pending,
                Shortcut = shortcut,
                BaseSkill = baseSkill,
            };
            s_sessions.Remove(soul);
            s_sessions.Add(soul, session);
            return true;
        }

        // ============================================================================================
        // ② 每帧轮询：松手施法 / 取消源 / 指示器刷新（无键按下也要跑）
        // ============================================================================================

        /// <summary>
        /// 每帧调用（宿主在热键循环**之后**、<c>suppressGameHotkeys</c> 门禁**之外**调用）：
        /// 无会话时首行返回（零开销）；有会话时按 Core 真值表裁决，必要时 EndPreview。
        /// </summary>
        public static void Tick(SoulState soul, Player player, bool typing, bool suppressGameHotkeys)
        {
            AimSession s;
            if (soul == null || !s_sessions.TryGetValue(soul, out s)) return;
            if (player == null) { Disarm(soul, true); return; }

            bool comboHeld = s.Shortcut != null && ShortcutInput.IsComboHeld(s.Shortcut.Value, typing);
            float held = Time.time - s.ArmAt;
            bool cancelSource = IsCancelSource(player, typing, suppressGameHotkeys);

            // 每帧重解析身份/计划：G44 重绑窗口可能在会话期内到期、G41 真身变体窗口可能开/关、
            // 定义库可能被重载（ReloadCustomDefinitions）——任何一条变了，指示器就得跟着变（所见即所伤）。
            LearnedSkill skill = ApplyRebind(soul, s.Slot, s.BaseSkill);
            SkillPrimitivePlan plan = null;
            bool eligible = false;
            if (skill != null && TryResolvePlan(soul, skill, s, out plan))
            {
                eligible = EvaluateEligibility(s.Slot, skill, plan);
            }
            // 半径倍率每帧重算（G1 单源 PreviewRadiusMul：被动账本一到期，指示器当场缩回真实尺寸）
            float mul = eligible ? SkillPrimitiveRunner.PreviewRadiusMul(soul, plan, skill) : 1f;

            PreCastAimDecision decision = PreCastAimRules.Decide(
                s.State, new PreCastAimInputs(AimModeEnabled, eligible, comboHeld, held, cancelSource));
            s.State = decision.NextState;

            switch (decision.Action)
            {
                case PreCastAimAction.ShowPreview:
                    PushPreview(player, s, plan, mul, true);
                    break;

                case PreCastAimAction.None:
                    // 显示态里几何/mul 变了 ⇒ 幂等重调 BeginPreview（驱动自己每帧刷朝向/目标，无需逐帧调）
                    if (s.State == PreCastAimState.Aiming) PushPreview(player, s, plan, mul, false);
                    break;

                case PreCastAimAction.Cast:
                {
                    // 松手施法：先收指示器，再走 **SkillSystem.Cast 完整入口**
                    // （陨石输入锁 / 真身接管 / G44 重绑 / 激活判定 / 扣费 / CD / 充能 / 地图选点武装态 /
                    //  实体预算门 / 前置门 / 引导打断 cast_other —— 全部原样，本文件不复制任何一道）。
                    int slot = s.Slot;
                    Disarm(soul, true);
                    SkillSystem.Cast(soul, player, slot);
                    break;
                }

                case PreCastAimAction.Cancel:
                    // 取消 = 零扣费零 CD：只 EndPreview + 清账本（右键/Esc/模态窗/死亡/硬直/陨石锁/真身入场/切槽/cfg 关）
                    Disarm(soul, true);
                    break;
            }
        }

        /// <summary>出世界/退档清账：收指示器并移除会话（幂等；无会话时**不碰**预览——编辑器预览不受影响）。</summary>
        public static void Clear(SoulState soul)
        {
            Disarm(soul, true);
        }

        // ============================================================================================
        // ③ 内部：会话收枪 / 预览推送 / 取消源 / 身份与计划解析
        // ============================================================================================

        private static void Disarm(SoulState soul, bool endPreview)
        {
            if (soul == null) return;
            AimSession s;
            if (!s_sessions.TryGetValue(soul, out s)) return;
            s_sessions.Remove(soul);
            s.HasKey = false;
            s.State = PreCastAimState.Idle;
            if (endPreview) DdAimFeedbackPreview.EndPreview();
        }

        /// <summary>推预览：几何/倍率签名没变就不重调（BeginPreview 幂等，但每次要付一次目标射线查询）。</summary>
        private static void PushPreview(Player player, AimSession s, SkillPrimitivePlan plan, float mul, bool force)
        {
            if (player == null || plan == null) return;
            PreviewKey key = PreviewKey.Of(plan, mul);
            if (!force && s.HasKey && s.Key.Equals(key)) return;
            s.Key = key;
            s.HasKey = true;
            // 战斗路径唯一调用点（G1 新重载：吃与结算同源的缩放倍率与结算 forward；禁自建第二份预览）
            DdAimFeedbackPreview.BeginPreview(plan, mul, player);
        }

        /// <summary>
        /// 取消源（§5-G3 表）：任一成立即取消（零扣费零 CD）。仲裁口径全在 Core
        /// <see cref="PreCastAimRules.ResolveCancel"/>（本方法只负责把几个 Unity 探针装成 bool）。
        /// </summary>
        private static bool IsCancelSource(Player player, bool typing, bool suppressGameHotkeys)
        {
            // 右键 / Esc（模态窗占用时 Esc 不抢）——与引导链同一探针（ShortcutInput.ReadChannelCancelInputs）。
            // 翻滚**不作为瞄准的取消源**（§5-G3 有意偏差：瞄准是施法前态，边滚边瞄是合理诉求；
            // 引导里翻滚 = 脱身，语义不同）——第三个 out 直接 discard。
            bool rightClick, escape;
            ShortcutInput.ReadChannelCancelInputs(out rightClick, out escape, out _);
            PreCastAimCancel reason = PreCastAimRules.ResolveCancel(
                rightClick,
                escape,
                UiModalStack.IsAnyOpen,
                typing || suppressGameHotkeys, // 打字（控制台/聊天）/ 我方模态栈（HotkeyGatingRules 同一单源）
                VanillaUiOpen(),               // 原版背包/商店/暂停菜单/命名框/地图标记（G3 复验缺陷修正）
                player == null || player.IsDead(),
                player != null && player.IsStaggering(),
                MeteorDescentRuntime.IsLockingInput, // 与 SkillSystem.Cast 入口闸同一静态属性（禁第二份判定）
                TrueBodyInput.IsActive);
            return reason != PreCastAimCancel.None;
        }

        /// <summary>
        /// **原版 UI 打开**的唯一探针（全仓只此一处调这些 Valheim API；禁在渲染层/热键层另写第二份）。
        /// 判据本体在 Core <see cref="PreCastAimRules.IsVanillaUiOpen"/>（纯函数可单测），本方法只装五个 Unity 探针。
        ///
        /// 为什么必需（G3 端内复验缺陷，2026-12-04）：`suppressGameHotkeys` 的模态项是 <c>UiModalStack.IsAnyOpen</c>，
        /// 它只装**本 mod 自己的**弹窗（工坊/贼醒/管理面板）——**原版背包（Tab）不在里面**
        /// ⇒ 长按瞄瞄准中开背包时取消源恒不成立：指示器挂着、松手照样施放（实测 cd21.6 + 扣魂）。
        /// 五个探针的可见性均已对照反编译源确认（见 TrueBodyFlight.InputBlockedByUi 同一批取证注释，
        /// TrueBodyFlight.cs:540-570）；<c>Minimap.InTextInput</c> 自带空判断，Console/Chat 已在 IsTyping 里。
        ///
        /// **刻意不收 <c>Hud.IsPieceSelectionVisible()</c>**（不是忘了）：IL 取证 = <c>m_instance != null &amp;&amp;
        /// m_buildUi.gameObject.activeSelf</c>，而 `BuildUi.Update` 在 `Player.GetBuildTool() != null` 时就 `OpenBuildMenu()`
        /// ⇒ 手持锤子恒真；收进来会让「拿着锤子瞄技」永远收枪（假阳性）。
        /// </summary>
        private static bool VanillaUiOpen()
        {
            return PreCastAimRules.IsVanillaUiOpen(
                InventoryGui.IsVisible(),   // 背包 / 制作（Tab）——本题的靶子
                StoreGui.IsVisible(),       // 商人商店
                Menu.IsVisible(),           // Esc 暂停菜单
                TextInput.IsVisible(),      // 命名输入框（告示牌/传送门）
                Minimap.InTextInput());     // 地图标记命名框
        }

        /// <summary>槽扫描出原始身份 A（与 SkillSystem.Cast 的槽扫描同式：取该槽第一条已学记录）。</summary>
        private static bool TryResolveSlotSkill(SoulState soul, int slot, out LearnedSkill baseSkill)
        {
            baseSkill = null;
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] == null || learned[i].Slot != slot) continue;
                baseSkill = learned[i];
                break;
            }
            return baseSkill != null;
        }

        /// <summary>
        /// G44 层 1（槽 → 身份重绑）随动：**与 SkillSystem.Cast 入口同一单源**
        /// （SkillSlotRebindRuntime.TryResolve，src/SkillSystem.cs:1961-1965 同款；源码锁钉两处配对）。
        /// 只对主动技生效（与 Cast 的 <c>active != null</c> 前置同口径）。
        /// </summary>
        private static LearnedSkill ApplyRebind(SoulState soul, int slot, LearnedSkill baseSkill)
        {
            if (baseSkill == null) return null;
            if (!string.Equals(baseSkill.Type, SkillIdFormat.TypeActive, StringComparison.Ordinal)) return baseSkill;
            LearnedSkill rebound;
            if (SkillSlotRebindRuntime.TryResolve(soul, slot, out rebound) && rebound != null) return rebound;
            return baseSkill;
        }

        /// <summary>
        /// 最终计划解析（= CastSkill 的最终形态）；带缓存键（身份 + 年份曲线 + 真身窗口 + 年份质量 cfg 三维），
        /// 任一维没变才复用同一实例（G40 或质量层非中性时会 new 新计划，逐帧重建纯属白扔 GC）。
        /// </summary>
        private static bool TryResolvePlan(SoulState soul, LearnedSkill skill, AimSession cache, out SkillPrimitivePlan plan)
        {
            plan = null;
            if (skill == null) return false;

            int year = SkillSystem.EffectiveRingYear(soul, skill);
            bool trueBody = SkillTrueBodyState.IsActive(soul);
            // M1-b（规格 §1.3 M8）：质量层 cfg 三维进缓存键——改开关/步长/封顶后不得命中旧形状。
            bool qualityEnabled = SkillSystem.SkillQualityYearEnabled;
            float qualityStep = SkillSystem.SkillQualityStepPct;
            float qualityCap = SkillSystem.SkillQualityCapPct;
            if (cache != null && cache.Plan != null
                && cache.PlanYear == year && cache.PlanTrueBody == trueBody
                && cache.PlanQualityEnabled == qualityEnabled
                && cache.PlanQualityStep == qualityStep && cache.PlanQualityCap == qualityCap
                && cache.PlanSlot == skill.Slot
                && string.Equals(cache.PlanSkillId, skill.SkillId ?? "", StringComparison.Ordinal)
                && string.Equals(cache.PlanWuhunId, skill.WuhunId ?? "", StringComparison.Ordinal))
            {
                plan = cache.Plan;
                return true;
            }

            if (!TryResolveBasePlan(skill, out plan)) return false;
            // G41 插点 B（真身态变体）→ G40 层 3（年份曲线）→ M1 年份质量：与 CastSkill 同一顺序、同一单源
            plan = SkillTrueBodyVariantRegistry.Select(plan, trueBody);
            plan = SkillYearScalingRules.ScaleForYear(plan, year);
            // M1 年份质量（M1-b 插点 3/4）：预瞄几何与结算同一口径——半径吃质量后预览外圈 = 实际打击圈。
            plan = SkillRingQualityRules.ApplyForYear(plan, year, qualityStep, qualityCap, qualityEnabled);
            if (plan == null) return false;

            if (cache != null)
            {
                cache.Plan = plan;
                cache.PlanYear = year;
                cache.PlanTrueBody = trueBody;
                cache.PlanQualityEnabled = qualityEnabled;
                cache.PlanQualityStep = qualityStep;
                cache.PlanQualityCap = qualityCap;
                cache.PlanSkillId = skill.SkillId ?? "";
                cache.PlanWuhunId = skill.WuhunId ?? "";
                cache.PlanSlot = skill.Slot;
            }
            return true;
        }

        /// <summary>
        /// 基础计划（未叠 G41/G40）。身份有 id 时**只认精确 id**——与 CastSkill 第一跳同源；
        /// 差别只在「查不到时不猜」：<see cref="SkillPrimitiveRunner.TryGetPlan(LearnedSkill, out SkillPrimitivePlan)"/>
        /// 末级回落是「按武魂+类型+槽位拼基线 id 猜」，把自定义技猜成同槽基线技会画出一个**尺寸不同的假形状**
        /// ⇒ 预览宁可判「不可瞄准」回落旧直发，也绝不画错（禁静默谎报口径）。
        /// </summary>
        private static bool TryResolveBasePlan(LearnedSkill skill, out SkillPrimitivePlan plan)
        {
            plan = null;
            if (skill == null) return false;
            if (!string.IsNullOrEmpty(skill.SkillId))
            {
                return SkillPrimitiveRunner.TryGetPlan(skill.SkillId, out plan);
            }
            // 旧存档无 id：沿用 CastSkill 的非自定义回落链（LearnedSkill 三级 → resolved.SkillId）
            if (SkillPrimitiveRunner.TryGetPlan(skill, out plan)) return true;
            ResolvedSkill resolved = SkillSystem.Resolve(skill);
            return resolved != null && !string.IsNullOrEmpty(resolved.SkillId)
                && SkillPrimitiveRunner.TryGetPlan(resolved.SkillId, out plan);
        }

        /// <summary>轻前置资格（判据全部在 Core <see cref="PreCastAimRules.IsEligible"/>，此处只负责取量）。</summary>
        private static bool EvaluateEligibility(int slot, LearnedSkill skill, SkillPrimitivePlan plan)
        {
            if (skill == null || plan == null || plan.Targeting == null || plan.Delivery == null) return false;
            return PreCastAimRules.IsEligible(
                AimModeEnabled,
                true,
                plan.Targeting.Kind,
                plan.Delivery.IsChannel, // 引导技互斥路由：单源判据含 legacy ChannelHold 与引导修饰键（批 B3 修正）
                SkillMapPointRules.NeedsArming(plan.Targeting.MapPoint, SkillTargetProvider.HasMapPoint),
                SkillSlotRules.IsTrueBodySlot(slot, skill.Type),
                !SkillIdFormat.IsActiveType(skill.Type),
                TrueBodyInput.IsActive);
        }
    }
}
