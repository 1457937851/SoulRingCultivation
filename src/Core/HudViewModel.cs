using System;
using System.Globalization;

namespace DouluoDalu
{
    // ---------- 魂技槽输入快照（槽数 = 最大魂环数，M8-17）：插件层每 0.15s 构建一次，纯数据、零 Unity 依赖 ----------

    public sealed class HudSkillSlotInput
    {
        /// <summary>槽位（1~MaxSlots）。</summary>
        public int Slot = 1;

        /// <summary>热键缩写（ShortcutFormatter.Format 的结果，实时读 [按键]）。</summary>
        public string KeyLabel = "-";

        /// <summary>魂技名（用于槽内展示，长名由展示层截断）。</summary>
        public string SkillName = "";

        /// <summary>active / passive。</summary>
        public string Type = "active";

        /// <summary>未觉醒或未开启武魂 → 灰暗锁态。</summary>
        public bool IsLocked;

        /// <summary>该槽技能当前正在引导。</summary>
        public bool IsCharging;

        /// <summary>当前魂力。</summary>
        public float CurrentSpirit;

        /// <summary>技能实际魂力消耗。</summary>
        public float SpiritCost;

        /// <summary>剩余冷却秒数。</summary>
        public float RemainingCd;

        /// <summary>数据表原始冷却秒数（未折算 CDR，遮罩分母的输入）。</summary>
        public float BaseCd;

        /// <summary>当前冷却缩减 %（越界值由 CombatPipeline 钳制到 0~50）。</summary>
        public float CdrPct;

        /// <summary>
        /// 开关技当前是否处于「开着」（尘 2026-12-21）：判据来自既有权威账本双源门面
        /// <see cref="SkillToggleRuntime.IsActive"/>（v3 真 toggle ∨ v4 域/钩子活性）。
        /// true ⇒ 槽中居中显示「关」（再按一次即关），不显示冷却数字/遮罩。
        /// </summary>
        public bool IsToggleOn;
    }

    public enum HudSlotState
    {
        /// <summary>未学习技能。</summary>
        Empty,

        /// <summary>被动魂技（「被」标记 + 灰蓝底）。</summary>
        Passive,

        /// <summary>引导中（金框）。</summary>
        Charging,

        /// <summary>灰暗锁态（未觉醒或未开启武魂），与缺魂蓝底互斥且优先级更高。</summary>
        Locked,

        /// <summary>冷却遮罩 + 秒数（分母 = CDR 折算后真实总冷却）。</summary>
        Cooling,

        /// <summary>开关技开着（槽中居中显示「关」提示再按一次关闭；不显示冷却数字/遮罩）。</summary>
        ToggledOn,

        /// <summary>可施放。</summary>
        Ready
    }

    public sealed class HudSkillSlotView
    {
        public int Slot;
        public string KeyLabel = "-";
        public string SkillName = "";
        public HudSlotState State = HudSlotState.Empty;

        /// <summary>缺魂半透明蓝底警示：魂力低于实际消耗。灰锁态恒为 false（互斥优先级：锁 &gt; 蓝底）。</summary>
        public bool IsInsufficientSpirit;

        /// <summary>冷却遮罩填充比例 0~1（分母 = CDR 折算后真实总冷却）。</summary>
        public float CooldownFill;

        /// <summary>槽中冷却秒数文本（"3" / "0.8"，无冷却为空串）。</summary>
        public string CooldownText = "";
    }

    // ---------- U 徽章 + slot7 方槽（真身，Y 别名已随 M5-07 移除） ----------

    public enum SoulActivateBadgeState
    {
        /// <summary>未觉醒。</summary>
        Unawakened,

        /// <summary>已觉醒但未开启武魂（器武魂未持有 / 兽武魂未附体）。</summary>
        Inactive,

        /// <summary>武魂已开启。</summary>
        Active
    }

    public sealed class SoulActivateBadgeView
    {
        public string KeyLabel = "-";
        public SoulActivateBadgeState State;
    }

    public enum TrueBodyBadgeState
    {
        /// <summary>魂力等级未满 70，真身锁定。</summary>
        LockedBelow70,

        /// <summary>就绪。</summary>
        Ready,

        /// <summary>真身持续中（倒计时）。</summary>
        ActiveCountdown,

        /// <summary>真身冷却中（剩余秒数）。</summary>
        Cooldown
    }

    public sealed class TrueBodyBadgeView
    {
        public string KeyLabel = "-";
        public TrueBodyBadgeState State;
        public float RemainingSeconds;
    }

    // ---------- 纯核心视图模型：主 HUD 全部状态判定收敛于此，供 UGUI 层直接消费 ----------

    public static class HudViewModel
    {
        /// <summary>HUD 个人缩放下限（防极端失真）。</summary>
        public const float MinScale = 0.5f;

        /// <summary>HUD 个人缩放上限。</summary>
        public const float MaxScale = 2.0f;

        /// <summary>HUD 偏移下限（像素）。</summary>
        public const float MinOffset = -1000f;

        /// <summary>HUD 偏移上限（像素）。</summary>
        public const float MaxOffset = 1000f;

        /// <summary>原版埃达条或肾上腺素条出现时魂力条自动上抬的像素（38px，消掉与右上灰胶囊的 7px 碰撞重叠）。</summary>
        public const float SpiritBarEitrLift = 38f;

        /// <summary>魂力回满后自动隐藏的延迟秒数。</summary>
        public const float SpiritBarHideAfterRefillSeconds = 1.5f;

        /// <summary>魂力条「正在消耗」判定的回满容差。</summary>
        public const float SpiritBarRefillThreshold = 0.5f;

        /// <summary>武魂真身解锁等级。</summary>
        public const int TrueBodyLevel = 70;

        /// <summary>魂技槽名最大显示字数（长名截断；DouluoHud.ShortName 与 lint 黄警告同源）。</summary>
        public const int SkillNameMaxChars = 4;

        /// <summary>开关技开着时槽中居中的提示字（尘 2026-12-21 指定：「关」= 再按一次即关）。单源常量，禁展示层另写字面量。</summary>
        public const string ToggledOnMark = "关";

        /// <summary>缩放钳制：越界（含 NaN）安全收敛，不崩溃不极端失真。</summary>
        public static float ClampScale(float scale)
        {
            if (float.IsNaN(scale)) return 1f;
            return Clamp(scale, MinScale, MaxScale);
        }

        /// <summary>偏移钳制：越界（含 NaN）安全收敛。</summary>
        public static float ClampOffset(float offset)
        {
            if (float.IsNaN(offset)) return 0f;
            return Clamp(offset, MinOffset, MaxOffset);
        }

        /// <summary>冷却遮罩分母：按当前 CDR 折算后的真实总冷却（与 SoulState.SetCooldown 同源公式）。</summary>
        public static float EffectiveCooldown(float baseCd, float cdrPct)
        {
            return CombatPipeline.ComputeCooldownWithCdr(baseCd, cdrPct);
        }

        /// <summary>冷却秒数文本：≥1s 取整，&lt;1s 保留一位小数。</summary>
        public static string FormatCooldownText(float remaining)
        {
            if (remaining <= 0f) return "";
            float r = Math.Max(0f, remaining);
            return r >= 1f
                ? r.ToString("0", CultureInfo.InvariantCulture)
                : r.ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 魂技槽状态判定（槽数 = 最大魂环数）。优先级：未学（Empty）→ 被动（Passive）→ 引导（Charging）→
        /// 灰锁（Locked）→ 缺魂蓝底（IsInsufficientSpirit 与灰锁互斥）→ 冷却（Cooling）/ 就绪（Ready）。
        /// </summary>
        public static HudSkillSlotView ComputeSlot(HudSkillSlotInput input)
        {
            var view = new HudSkillSlotView();
            if (input == null) return view;

            view.Slot = input.Slot;
            view.KeyLabel = string.IsNullOrEmpty(input.KeyLabel) ? ShortcutFormatter.EmptyLabel : input.KeyLabel;
            view.SkillName = input.SkillName ?? "";

            if (string.IsNullOrEmpty(input.SkillName) || string.IsNullOrEmpty(input.Type))
            {
                view.State = HudSlotState.Empty;
                return view;
            }

            if (!string.Equals(input.Type, "active", StringComparison.Ordinal))
            {
                view.State = HudSlotState.Passive;
                return view;
            }

            if (input.IsCharging)
            {
                view.State = HudSlotState.Charging;
                return view;
            }

            if (input.IsLocked)
            {
                view.State = HudSlotState.Locked;
                return view;
            }

            // 开关技开着（尘 2026-12-21）：槽中提示「关」（再按一次关闭）；开启期间不写 CD
            // ⇒ 不显示冷却数字/遮罩/缺魂蓝底（开了就是开了，下一步动作只有关）。
            if (input.IsToggleOn)
            {
                view.State = HudSlotState.ToggledOn;
                return view;
            }

            // 缺魂蓝底：已解锁且未在引导时，魂力低于技能实际消耗（与灰锁互斥，锁优先）
            if (input.SpiritCost > 0f && input.CurrentSpirit < input.SpiritCost)
            {
                view.IsInsufficientSpirit = true;
            }

            float remaining = input.RemainingCd;
            if (remaining <= 0f)
            {
                view.State = HudSlotState.Ready;
                return view;
            }

            view.State = HudSlotState.Cooling;
            float total = EffectiveCooldown(input.BaseCd, input.CdrPct);
            view.CooldownFill = total < 0.0001f ? 0f : Clamp(remaining / total, 0f, 1f);
            view.CooldownText = FormatCooldownText(remaining);
            return view;
        }

        /// <summary>U 徽章：未觉醒 / 未激活 / 已激活。</summary>
        public static SoulActivateBadgeView ComputeSoulActivateBadge(bool awakened, bool soulActive, string keyLabel)
        {
            return new SoulActivateBadgeView
            {
                KeyLabel = string.IsNullOrEmpty(keyLabel) ? ShortcutFormatter.EmptyLabel : keyLabel,
                State = !awakened ? SoulActivateBadgeState.Unawakened
                    : !soulActive ? SoulActivateBadgeState.Inactive
                    : SoulActivateBadgeState.Active
            };
        }

        /// <summary>slot7 方槽（真身）：未满 70 锁定 / 就绪 / 持续倒计时 / 冷却秒数。</summary>
        public static TrueBodyBadgeView ComputeTrueBodyBadge(int level, float trueBodyUntil, float trueBodyReady, string keyLabel, float now)
        {
            var view = new TrueBodyBadgeView
            {
                KeyLabel = string.IsNullOrEmpty(keyLabel) ? ShortcutFormatter.EmptyLabel : keyLabel,
                State = TrueBodyBadgeState.Ready,
                RemainingSeconds = 0f
            };
            if (level < TrueBodyLevel)
            {
                view.State = TrueBodyBadgeState.LockedBelow70;
                return view;
            }
            if (trueBodyUntil > now)
            {
                view.State = TrueBodyBadgeState.ActiveCountdown;
                view.RemainingSeconds = Math.Max(0f, trueBodyUntil - now);
                return view;
            }
            if (trueBodyReady > now)
            {
                view.State = TrueBodyBadgeState.Cooldown;
                view.RemainingSeconds = Math.Max(0f, trueBodyReady - now);
                return view;
            }
            return view;
        }

        /// <summary>
        /// 魂力条显隐：常驻开关优先；默认「消耗显形 + 回满 1.5s 后自动隐藏」。
        /// 展示层的职责：每当 spirit &lt; max - 容差 时把 showUntil 刷新为 now + 1.5s。
        /// </summary>
        public static bool ComputeSpiritBarShow(bool alwaysShow, bool awakened, float spirit, float spiritMax, float showUntil, float now)
        {
            if (!awakened) return false;
            if (alwaysShow) return true;
            if (spirit < spiritMax - SpiritBarRefillThreshold) return true;
            return now < showUntil;
        }

        /// <summary>魂力条底部 Y：基础高度 + 个人垂直偏移 + 原版埃达条或肾上腺素条任一显现时上抬 38px。</summary>
        public static float ComputeSpiritBarBottomY(float baseBottom, float offsetY, bool vanillaBarShown)
        {
            return baseBottom + offsetY + (vanillaBarShown ? SpiritBarEitrLift : 0f);
        }

        /// <summary>未觉醒柔和提示：未觉醒且存活时显示，觉醒成功立即隐藏。</summary>
        public static bool ComputeUnawakenedHintVisible(bool awakened, bool alive)
        {
            return !awakened && alive;
        }

        // ---------- 工单 03：准星下方极简引导计数（严禁出现任何按键指引字样） ----------

        /// <summary>准星引导计数视图。</summary>
        public sealed class ChannelCounterView
        {
            public string Text = "";
            public bool IsCountMode;
        }

        /// <summary>
        /// 引导魂技准星计数纯格式化：有最大数量时输出「已聚{名} k/n」计数态，
        /// 否则输出「{名} e.es/m.es」持续秒数态；空名/非法时长输出空串（隐藏）。
        /// 本函数绝不输出任何按键指引字样。
        /// </summary>
        public static ChannelCounterView FormatChannelCounter(string displayName, int count, int maxCount, float elapsed, float maxDuration)
        {
            var view = new ChannelCounterView();
            string name = (displayName ?? "").Trim();
            if (name.Length == 0) return view;

            if (maxCount > 0)
            {
                int c = Math.Max(0, count);
                int m = Math.Max(1, maxCount);
                if (c > m) c = m;
                view.IsCountMode = true;
                view.Text = "已聚" + name + " " + c.ToString(CultureInfo.InvariantCulture) + "/" + m.ToString(CultureInfo.InvariantCulture);
                return view;
            }

            if (float.IsNaN(elapsed) || float.IsNaN(maxDuration) || maxDuration <= 0f) return view;
            float e = Clamp(elapsed, 0f, maxDuration);
            view.IsCountMode = false;
            view.Text = name + " " + e.ToString("0.0", CultureInfo.InvariantCulture) + "s/" + maxDuration.ToString("0.0", CultureInfo.InvariantCulture) + "s";
            return view;
        }

        /// <summary>
        /// 屏幕中下吸收读条标签：震荡态标注「灵魂震荡 第 k/4 轮」，常规态输出剩余秒数。
        /// 同样绝不包含按键指引字样。
        /// </summary>
        public static string FormatAbsorbBarLabel(bool isShock, int round, int totalRounds, float elapsed, float maxDuration)
        {
            if (isShock)
            {
                int r = Math.Max(1, round);
                int t = Math.Max(1, totalRounds);
                if (r > t) r = t;
                return "灵魂震荡 第 " + r.ToString(CultureInfo.InvariantCulture) + "/" + t.ToString(CultureInfo.InvariantCulture) + " 轮";
            }
            if (float.IsNaN(elapsed) || float.IsNaN(maxDuration) || maxDuration <= 0f) return "";
            float e = Clamp(elapsed, 0f, maxDuration);
            return "吸收中 " + e.ToString("0.0", CultureInfo.InvariantCulture) + "s / " + maxDuration.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        }

        // ---------- 工单 03：原版血条金黄 ShieldHP 覆盖层纯函数 ----------

        /// <summary>金盾覆盖比例：shieldHp / maxHealth 钳制到 [0, 1]；盾/血非正或 NaN 一律为 0（隐藏）。</summary>
        public static float ShieldFillRatio(float shieldHp, float maxHealth)
        {
            if (float.IsNaN(shieldHp) || float.IsNaN(maxHealth) || maxHealth <= 0f) return 0f;
            float shield = Math.Max(0f, shieldHp);
            return Clamp(shield / maxHealth, 0f, 1f);
        }

        /// <summary>剩余盾值整数文本（四舍五入）；盾值非正或 NaN 返回空串（彻底隐藏）。</summary>
        public static string FormatShieldText(float shieldHp)
        {
            if (float.IsNaN(shieldHp) || shieldHp <= 0f) return "";
            return Math.Max(0f, shieldHp).ToString("0", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 原版血条金盾叠加层视图（显隐 / 填充比例 / 盾值文本三件套）。
        /// 关键不变量：Visible=false 时 Text 恒为空串——展示层只要在隐藏分支里消费本结构，
        /// 就不会再出现「条已隐藏、数字还残留上一次数值」的缺陷。
        /// </summary>
        public struct ShieldHudView
        {
            /// <summary>金框/薄纱/数字整体是否显示。</summary>
            public bool Visible;

            /// <summary>填充比例 0~1（盾宽 = 原版血条容器宽 × 本值）。</summary>
            public float FillRatio;

            /// <summary>显示用盾值整数文本（Visible=false 时恒为空串）。</summary>
            public string Text;
        }

        /// <summary>
        /// 金盾叠加层单源判定：盾值 &lt;1（含 ≤0 / NaN / ±∞），或血量非正 / NaN / ±∞ → Visible=false 且 Text=""；
        /// 否则 Visible=true、FillRatio=ShieldFillRatio、Text=FormatShieldText。
        /// 比例与文本均从既有单源函数派生，不另写一份算式。
        /// 盾值阈值取 1 而非 0：条宽不足 1px 时 FormatShieldText 会把余量四舍五入成「0」（0&lt;盾&lt;0.5）
        /// 或「1」，条本身肉眼不可见、却仍留一个孤零零的数字框——残留数字 60 的同类缺陷，整层判隐才干净。
        /// </summary>
        public static ShieldHudView ComputeShieldHud(float shieldHp, float maxHealth)
        {
            var view = new ShieldHudView { Visible = false, FillRatio = 0f, Text = string.Empty };
            // 显隐门禁与数值门禁同一条判据（不拆成「比例算完再看文本」两处，避免两处口径漂移）：
            // 比较运算符天然排除 NaN；±∞ 单独显式排除（+∞ ≥1f 为真、+∞ >0f 为真，会让比例变成 1 而文本溢出）。
            bool shieldReadable = shieldHp >= 1f && !float.IsInfinity(shieldHp);
            bool healthReadable = maxHealth > 0f && !float.IsInfinity(maxHealth);
            if (!shieldReadable || !healthReadable) return view;

            view.Visible = true;
            view.FillRatio = ShieldFillRatio(shieldHp, maxHealth);
            view.Text = FormatShieldText(shieldHp);
            return view;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
