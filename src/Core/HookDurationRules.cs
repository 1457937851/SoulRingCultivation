using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 世界钩子 / 障碍窗**时长单源解析**（B 波 · D 片）。
    ///
    /// 为什么需要它（现状裂缝）：W15_A07a（矿物加产窗口）/ W17_A02a-A03a（丰饶光环）/ W17_A09a（藤蔓墙）
    /// 三条技的时长此前**没有合法载体**——`delivery=instant` 的投送参数必须为空
    /// （<see cref="SkillParamRules.AcceptsNoDeliveryParams"/>），于是三个宿主读点只能各自写死一个兜底秒数
    /// （12 / 25 / <see cref="BoneWallRules.DefaultLifetimeSeconds"/>），作者想改时长只能改代码。
    /// 本片在载荷域放行 `duration`（按 kind 放行，见 `SkillParamRules.AllowedPayloadKeys` 的
    /// `set_cooldown_or_flag` 分支），并由本函数把它与投送时长合成**唯一一条解析链**。
    ///
    /// 优先级（**对齐 C14 `ally_damage_share` 先例，禁造第二套口径**）：
    /// 投送时长 &gt; 首个「带 duration 的 `set_cooldown_or_flag` 载荷」&gt; 调用方兜底 &gt; 最后 clamp(min,max)。
    /// 为什么 delivery 优先：`ally_damage_share` 的 C14 先例就是「delivery.Duration 优先 → payload.Duration 兜底」
    /// （<see cref="SkillPayloadKind.AllyDamageShare"/> 放行表注释 + `AllyDamageShareRuntime` 两个入口）。
    /// 本片服务的四条技全是 `instant`（投送时长恒 0）⇒ **两种优先级在单机下结果完全相同**，
    /// 那就该对齐先例，不新增第二套口径；将来若世界钩子改用带时长的投送形态，作者显式声明的那个赢。
    ///
    /// **只认 `set_cooldown_or_flag`**：别的效果块也可能写 `duration`（apply_buff 的持续、dot 的跳数窗口…），
    /// 那些是各自体系的时长，拿来当世界钩子窗口会让「写在哪块生效」变得不可预测（同一个键两个语义入口）。
    ///
    /// 无 Unity / BepInEx 依赖（纯核心层），因此可离线 xUnit 直测。
    /// </summary>
    public static class HookDurationRules
    {
        /// <summary>
        /// 世界钩子窗口秒数下限（1 秒）。为什么不是 0：0 在这些消费点等于「未声明 ⇒ 用兜底」，
        /// 写 0 已被载荷正数校验（`s_payloadPositive`）在编译期拒掉；这里只是再兜一层脏值。
        /// </summary>
        public const float MinWindowSeconds = 1f;

        /// <summary>
        /// 世界钩子窗口秒数上限（600 秒）。防御性天花板：旗标窗口没有上限时，一个手写错的
        /// `duration=99999` 会把增益窗口钉死到退出世界（`set_cooldown_or_flag` 的旗标 TTL 与窗口同源）。
        /// 现状数据最大 25 秒，离上限两个数量级 ⇒ **零现状影响**；这是"拦住笔误"，不是"削弱设计"。
        /// </summary>
        public const float MaxWindowSeconds = 600f;

        /// <summary>
        /// 解析世界钩子/障碍窗的**生效时长（秒）**。
        /// </summary>
        /// <param name="deliveryDuration">投送层时长（`delivery_params.duration`；`instant` 形态恒 0）。</param>
        /// <param name="payloads">本发技能的全部效果块计划（只认 `set_cooldown_or_flag` 上的 `duration`）。</param>
        /// <param name="fallback">调用方既有兜底秒数（三者都没有时逐位沿用旧行为）。</param>
        /// <param name="min">生效下限（含）。调用方传自己的规则常量；**判据不在本函数另写一份**。</param>
        /// <param name="max">生效上限（含）。</param>
        /// <returns>已钳制的秒数；三者都未声明且兜底也非法时返回 0（调用方沿用旧兜底语义）。</returns>
        public static float Resolve(
            float deliveryDuration,
            IReadOnlyList<PayloadPlan> payloads,
            float fallback,
            float min,
            float max)
        {
            float chosen = deliveryDuration;
            if (!IsDeclared(chosen)) chosen = FirstDeclaredPayloadDuration(payloads);
            if (!IsDeclared(chosen)) chosen = fallback;

            // 三者皆非法（兜底写错/未给）：保持「未声明」语义，不假装钳到 min——否则脏兜底会变成设计值。
            if (!IsDeclared(chosen)) return 0f;

            float lo = min;
            float hi = max;
            if (hi < lo)
            {
                lo = max;
                hi = min;
            }
            if (hi < lo) return chosen; // 两端都是 NaN 之类：不做无意义钳制
            return Math.Clamp(chosen, lo, hi);
        }

        /// <summary>
        /// 首个「带合法 duration 的 `set_cooldown_or_flag` 载荷」的时长；没有则返 0。
        /// **确定性**：按载荷数组顺序取第一条，不比较大小（同技两个 flag 载荷都写 duration 时取首个，
        /// 作者面另有 lint 黄 <see cref="SkillDefV3Lint.YHookDurationMultiFlag"/> 提示这种写法有歧义）。
        /// </summary>
        public static float FirstDeclaredPayloadDuration(IReadOnlyList<PayloadPlan> payloads)
        {
            if (payloads == null) return 0f;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                if (IsDeclared(p.Duration)) return p.Duration;
            }
            return 0f;
        }

        /// <summary>
        /// 作者是否真的声明了一个可用秒数：NaN / ±∞ / 0 / 负数都不算（`float.NaN &gt; 0` 为 false，
        /// 但显式写出来是为了让「为什么 NaN 走兜底」在代码里可读，而不是靠比较运算的副作用）。
        /// </summary>
        public static bool IsDeclared(float seconds)
        {
            return !float.IsNaN(seconds) && !float.IsInfinity(seconds) && seconds > 0f;
        }
    }
}
