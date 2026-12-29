using System;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>空中跳被拒绝的原因（提示文案与测试断言的目标；<see cref="None"/> = 允许）。</summary>
    public enum AirJumpDenyReason
    {
        /// <summary>允许（不是拒绝原因）。</summary>
        None = 0,
        /// <summary>剩余次数为 0（`air_jump_count` 用尽，落地才回满）。</summary>
        NoCharges = 1,
        /// <summary>魂力不足（`air_jump_spirit` 付不起）。</summary>
        NoSpirit = 2,
    }

    /// <summary>
    /// 一次空中跳的裁决结果（唯一构造口 = <see cref="AirJumpRules.ResolveAirJump"/>）：
    /// 允许时给出应付魂力与**新的竖直速度**；拒绝时只给原因（零消耗）。
    /// </summary>
    public sealed class AirJumpDecision
    {
        /// <summary>是否允许本次空中跳。</summary>
        public bool Allowed;

        /// <summary>应付魂力（允许时 = 归一后的 `air_jump_spirit`；拒绝时 = 0）。</summary>
        public float SpendSpirit;

        /// <summary>允许时写进刚体的竖直速度；拒绝时 = 0（不参与）。</summary>
        public float NewVerticalVel;

        /// <summary>拒绝原因（允许时为 <see cref="AirJumpDenyReason.None"/>）。</summary>
        public AirJumpDenyReason Reason = AirJumpDenyReason.None;
    }

    /// <summary>
    /// C 波 · S6 · C7（多段跳）**纯规则单源**：键名/值域/裁决/次数回满门/按键边沿门。
    ///
    /// <para><b>职责边界</b>：本类只算「这一下能不能跳、跳多高、扣多少」；读输入、写刚体、播动画、
    /// 扣魂力余额全部归宿主 <c>AirJumpRuntime</c>。裁决是零 Unity 依赖的算术，放 Core 才能被 xUnit 直测
    /// （规格 §7.6 的必做变异「竖直速度取 max 改成直接赋值」正落在这里）。</para>
    ///
    /// <para><b>键族（R2 已定：参数走载荷块 params）</b>：<c>air_jump_count</c>（默认 2，钳 1~5）/
    /// <c>air_jump_spirit</c>（默认 20，≥0，0 = 免费）/ <c>air_jump_up_speed</c>（默认 7.0，钳 3~12）。
    /// 三个键都带 `air_jump_` 前缀 ⇒ 与投送域 `count`（多目标数）不同名，不引入同键名双域。</para>
    ///
    /// <para><b>成本口径（A7 已裁决）</b>：每次空中跳 = 扣 `air_jump_spirit` 魂力 **+ 走原版体力**
    /// （<c>ForceJump → OnJump</c> 扣 `m_jumpStaminaUsage`）。双重扣费是设计口径不是 bug：体力是原版跳跃成本，
    /// 魂力是这次「空中再蹬一脚」的额外成本。</para>
    /// </summary>
    public static class AirJumpRules
    {
        // ---------------- 键名（禁裸字面量第二源） ----------------

        /// <summary>`air_jump_count`：开关开启期间**最多几次空中跳**（落地回满）。</summary>
        public const string CountKey = "air_jump_count";

        /// <summary>`air_jump_spirit`：每次空中跳的魂力成本（0 = 免费）。</summary>
        public const string SpiritKey = "air_jump_spirit";

        /// <summary>`air_jump_up_speed`：每次空中跳给的竖直速度（米/秒）。</summary>
        public const string UpSpeedKey = "air_jump_up_speed";

        // ---------------- 缺省与值域 ----------------

        /// <summary>次数缺省（A7 裁决）：默认 2 段。</summary>
        public const int DefaultCount = 2;

        /// <summary>次数下界：0 段等于没配这条技能，语法层已拒；这里只兜脏值。</summary>
        public const int MinCount = 1;

        /// <summary>次数上界：5 段已是「空中飞行」量级；超过就是误填（lint 红 `air_jump_bad_count`）。</summary>
        public const int MaxCount = 5;

        /// <summary>魂力成本缺省（A7 裁决）：每次 20 点。</summary>
        public const float DefaultSpiritCost = 20f;

        /// <summary>竖直速度缺省（A7 裁决）：7.0 m/s（原版地面跳的初速量级，能上一级台阶）。</summary>
        public const float DefaultUpSpeed = 7f;

        /// <summary>竖直速度下界（米/秒）：3 以下连膝盖高的坎都上不去，写出来只会让人以为技能没生效。</summary>
        public const float MinUpSpeed = 3f;

        /// <summary>竖直速度上界（米/秒）：12 已接近「跳跃式起飞」，再高就是位移技而不是多段跳。</summary>
        public const float MaxUpSpeed = 12f;

        /// <summary>
        /// 两次空中跳的最小间隔（秒）：**按住**跳跃键时原版每帧都会调 <c>Jump()</c>，
        /// 若只靠次数闸门，一次按压会在几帧内把 2 次全烧掉。0.15s 远大于一帧、又短于人的连按间隔，
        /// 配合 `ZInput.GetButtonDown` 的边沿门（<see cref="IsPressAllowed"/>）确保「一次按压 = 一次空中跳」。
        /// </summary>
        public const float MinPressIntervalSeconds = 0.15f;

        // ---------------- 归一 ----------------

        /// <summary>次数归一：≤0（含未声明哨兵 0）⇒ 缺省；越界 ⇒ 钳到 [<see cref="MinCount"/>, <see cref="MaxCount"/>]。</summary>
        public static int EffectiveCount(int raw)
        {
            if (raw <= 0) return DefaultCount;
            if (raw < MinCount) return MinCount;
            if (raw > MaxCount) return MaxCount;
            return raw;
        }

        /// <summary>魂力成本归一：NaN/±Inf ⇒ 缺省；负值 ⇒ 0（免费）。**不设上限**（耗魂是作者语义）。</summary>
        public static float EffectiveSpiritCost(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultSpiritCost;
            return raw < 0f ? 0f : raw;
        }

        /// <summary>竖直速度归一：NaN/±Inf ⇒ 缺省；越界 ⇒ 钳到 [<see cref="MinUpSpeed"/>, <see cref="MaxUpSpeed"/>]。</summary>
        public static float EffectiveUpSpeed(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultUpSpeed;
            if (raw < MinUpSpeed) return MinUpSpeed;
            if (raw > MaxUpSpeed) return MaxUpSpeed;
            return raw;
        }

        // ---------------- 裁决 ----------------

        /// <summary>
        /// 空中跳裁决（G1 / G2 的算术单源）。
        /// <list type="number">
        /// <item>剩余次数 ≤ 0 ⇒ 拒绝 <see cref="AirJumpDenyReason.NoCharges"/>（不扣任何资源）；</item>
        /// <item>魂力读数脏 ⇒ 拒绝 <see cref="AirJumpDenyReason.NoSpirit"/>；</item>
        /// <item>`spiritNow &lt; cost` ⇒ 拒绝 <see cref="AirJumpDenyReason.NoSpirit"/>；</item>
        /// <item>允许 ⇒ <c>NewVerticalVel = max(当前竖直速度, upSpeed)</c> —— **绝不叠加**，
        ///   否则连跳会让竖直速度线性累加（规格 R2：连跳无限升高）。</item>
        /// </list>
        /// </summary>
        /// <param name="spiritNow">当前魂力（`SoulState.Spirit`）。</param>
        /// <param name="spiritCost">本次成本（调用方已按折扣算好，见宿主注释）。</param>
        /// <param name="chargesLeft">剩余空中跳次数。</param>
        /// <param name="upSpeedRaw">`air_jump_up_speed` 原文（由本函数归一）。</param>
        /// <param name="currentVerticalVel">当前刚体竖直速度（`m_body.linearVelocity.y`）。</param>
        public static AirJumpDecision ResolveAirJump(
            float spiritNow,
            float spiritCost,
            int chargesLeft,
            float upSpeedRaw,
            float currentVerticalVel)
        {
            var decision = new AirJumpDecision();
            if (chargesLeft <= 0)
            {
                decision.Reason = AirJumpDenyReason.NoCharges;
                return decision;
            }

            float cost = EffectiveSpiritCost(spiritCost);
            if (float.IsNaN(spiritNow) || float.IsInfinity(spiritNow) || spiritNow < cost)
            {
                decision.Reason = AirJumpDenyReason.NoSpirit;
                return decision;
            }

            float up = EffectiveUpSpeed(upSpeedRaw);
            float vy = float.IsNaN(currentVerticalVel) || float.IsInfinity(currentVerticalVel) ? 0f : currentVerticalVel;

            decision.Allowed = true;
            decision.SpendSpirit = cost;
            decision.NewVerticalVel = vy > up ? vy : up;
            decision.Reason = AirJumpDenyReason.None;
            return decision;
        }

        // ---------------- 门 ----------------

        /// <summary>
        /// 按键边沿门：**必须是本帧新按下**（`ZInput.GetButtonDown`）且距上一次空中跳 ≥
        /// <see cref="MinPressIntervalSeconds"/>。两条同时成立才放行 —— 这是「一次按压只花一段」的唯一保证。
        /// </summary>
        /// <param name="buttonDown">本帧跳跃键是否刚按下（边沿，不是按住）。</param>
        /// <param name="now">当前时刻（`Time.time`）。</param>
        /// <param name="lastAirJumpAt">上一次空中跳成功的时刻（从未失跳过 ⇒ 传 <see cref="float.NegativeInfinity"/>）。</param>
        public static bool IsPressAllowed(bool buttonDown, float now, float lastAirJumpAt)
        {
            if (!buttonDown) return false;
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;
            if (float.IsNaN(lastAirJumpAt) || float.IsInfinity(lastAirJumpAt)) return true;
            return now - lastAirJumpAt >= MinPressIntervalSeconds;
        }

        /// <summary>
        /// 次数回满门（G3，m24）：**由每帧 ticker 判**，不是「按跳时惰性判」。
        /// <para>为什么：惰性判（只在按下跳跃时看 IsOnGround）会漏掉「落地后走下边缘」——玩家落地时没按跳跃，
        /// 走出悬崖才发现次数没回，于是第二段跳在空中失效。</para>
        /// <para>水面（游泳）/ 附着（船、梯、坐骑）都算「落地」：这些状态下原版跳跃本来就另有分支。</para>
        /// </summary>
        public static bool ShouldResetCharges(bool onGround, bool swimming, bool attached, bool attachedToShip)
        {
            return onGround || swimming || attached || attachedToShip;
        }

        /// <summary>说明文案（拒绝提示用；`{}` 已填好人话数字）。</summary>
        public static string DenyReasonText(AirJumpDenyReason reason)
        {
            switch (reason)
            {
                case AirJumpDenyReason.NoCharges: return "空中跳次数已用完（落地回满）";
                case AirJumpDenyReason.NoSpirit: return "魂力不足，无法再次空中跳";
                default: return "";
            }
        }
    }

    /// <summary>
    /// 一次施放的多段跳规格（归一化后；**唯一构造口 = <see cref="AirJumpPayload.Resolve"/>**）。
    /// </summary>
    public sealed class AirJumpSpec
    {
        /// <summary>空中跳次数（已归一）。</summary>
        public int Count = AirJumpRules.DefaultCount;

        /// <summary>每次空中跳的魂力成本（已归一，0 = 免费）。</summary>
        public float SpiritCost = AirJumpRules.DefaultSpiritCost;

        /// <summary>每次空中跳的竖直速度（已归一）。</summary>
        public float UpSpeed = AirJumpRules.DefaultUpSpeed;
    }

    /// <summary>
    /// 多段跳规格的**载荷读取单源**：从计划里挑出 `air_jump` 载荷并解析三键。
    /// </summary>
    public static class AirJumpPayload
    {
        /// <summary>在计划里找第一个 `air_jump` 效果块（找不到 ⇒ false）。</summary>
        public static bool TryFind(SkillPrimitivePlan plan, out PayloadPlan payload)
        {
            payload = null;
            if (plan == null || plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.AirJump) { payload = p; return true; }
            }
            return false;
        }

        /// <summary>解析三键（全键有缺省：不写 = 2 段 / 20 魂 / 7.0 m/s）。</summary>
        public static AirJumpSpec Resolve(PayloadPlan payload)
        {
            var spec = new AirJumpSpec();
            SkillParamMap map = payload != null ? (payload.RawParams ?? SkillParamMap.Empty) : SkillParamMap.Empty;
            spec.Count = AirJumpRules.EffectiveCount(ReadInt(map, AirJumpRules.CountKey, 0));
            spec.SpiritCost = AirJumpRules.EffectiveSpiritCost(
                map.GetFloat(AirJumpRules.SpiritKey, AirJumpRules.DefaultSpiritCost));
            spec.UpSpeed = AirJumpRules.EffectiveUpSpeed(
                map.GetFloat(AirJumpRules.UpSpeedKey, AirJumpRules.DefaultUpSpeed));
            return spec;
        }

        /// <summary>计划 → 规格（找不到载荷 ⇒ 全缺省规格）。</summary>
        public static AirJumpSpec ResolveFromPlan(SkillPrimitivePlan plan)
        {
            PayloadPlan payload;
            return TryFind(plan, out payload) ? Resolve(payload) : new AirJumpSpec();
        }

        private static int ReadInt(SkillParamMap map, string key, int fallback)
        {
            string raw = map != null ? map.GetRaw(key) : null;
            int value;
            if (string.IsNullOrEmpty(raw)) return fallback;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }
    }
}
