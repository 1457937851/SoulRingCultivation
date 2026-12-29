using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 经验浮字 + 升级飘字 + 升级音效去重门（尘 2026-12-19 拍板；2026-12-23 v3 拍板：取消升级视觉特效）
    //   ① 经验浮字：AddExp 每次获得经验 → 本地玩家头顶 +2.0m 弹金色「经验+N」。
    //      走原版 DamageText 的**本地** AddInworldText（反射 private），不走 ShowText（那是 RPC 广播入口），
    //      仅本地可见、无 RPC、无 ZDO、无 ZNetView；复用原版淡出/回收/屏外隐藏。
    //   ② 升级飘字（v3）：OnLevelUp → 本地玩家头顶 +3.2m 弹亮白金「升级！」（TextType.Bonus：1.5× 字号 + 3s 停留，
    //      再放大 1.2×）。与「经验+N」同一套本地 DamageText 路径，靠高度错开（+3.2m vs +2.0m）不叠字。
    //   ③ 升级音效去重门：连升多级同帧多次回调只放行一次 ⇒ 音效与「升级！」飘字各只出一次。
    //   ④ v3 起不再有任何程序化视觉特效（光筒/光丝/光环/金屑/余烬/暖光斑整套已删除），本文件只剩文字与去重门。
    // ============================================================================================

    /// <summary>经验浮字 + 升级飘字：本地玩家头顶文字（走原版 DamageText 本地路径，不广播）。</summary>
    internal static class DdXpFloatFx
    {
        private const float HeadOffsetMeters = 2f;              // 经验字：头顶 +2.0m（16 号、金色 #FFCE00）
        private const float LevelUpOffsetMeters = 3.2f;         // 升级字：头顶 +3.2m（与经验字错开 1.2m，不叠字）
        private const float LargeFontDistance = 2f;             // <= 原版 m_smallFontDistance(10) ⇒ 大号字
        private const float LevelUpFontScale = 1.2f;            // 升级字再放大 1.2×（Bonus 已 1.5×：16→24→~29）
        private static readonly Color s_levelUpColor = new Color(255f / 255f, 246f / 255f, 216f / 255f, 1f); // #FFF6D8 亮白金

        private static MethodInfo s_addInworldText;
        private static FieldInfo s_worldTextsField;
        private static FieldInfo s_textFieldField;
        private static bool s_warnedResolveFailed;

        /// <summary>AddExp 收口调用：仅本地玩家（<see cref="Player.m_localPlayer"/>）显示，金额为本次总获得经验。</summary>
        public static void ShowXp(Player player, float amount)
        {
            if (player == null || player != Player.m_localPlayer) return;
            if (amount <= 0f) return;
            string text = "经验+" + amount.ToString("0", CultureInfo.InvariantCulture);
            ShowLocalWorldText(player, HeadOffsetMeters, text, DamageText.TextType.Normal,
                DdUiKit.NativePaletteLegacy.Num, 1f, "[XpFloat]");
        }

        /// <summary>升级回调：仅本地玩家头顶 +3.2m 亮白金「升级！」（TextType.Bonus = 1.5× 字号 + 3s 停留，再放大 1.2×）。</summary>
        public static void ShowLevelUp(Player player)
        {
            if (player == null || player != Player.m_localPlayer) return;
            ShowLocalWorldText(player, LevelUpOffsetMeters, "升级！", DamageText.TextType.Bonus,
                s_levelUpColor, LevelUpFontScale, "[LevelUpText]");
        }

        /// <summary>
        /// 共用本地飘字核心：调原版 private AddInworldText（本地无广播），
        /// 取最后一条 m_worldTexts 的 m_textField 改色（保留当前 alpha）和可选放大字号。
        /// 全文件唯一 try/catch（日志告警，不崩、不沉默）。
        /// </summary>
        private static void ShowLocalWorldText(Player player, float offsetMeters, string text,
            DamageText.TextType type, Color color, float fontScale, string logTag)
        {
            try
            {
                DamageText dt = DamageText.instance;
                if (dt == null) return;
                if (!ResolveReflection()) return;

                IList list = s_worldTextsField.GetValue(dt) as IList;
                int before = list != null ? list.Count : -1;

                Vector3 pos = player.transform.position + Vector3.up * offsetMeters;
                // 本地路径：直接调原版 private AddInworldText（不经过 ShowText 的 RPC 广播）。
                s_addInworldText.Invoke(dt, new object[] { type, pos, LargeFontDistance, text, false });

                if (list == null || list.Count <= before) return;
                object item = list[list.Count - 1];
                if (item == null) return;

                FieldInfo tf = s_textFieldField;
                if (tf == null || tf.DeclaringType != item.GetType())
                {
                    tf = item.GetType().GetField("m_textField", BindingFlags.Public | BindingFlags.Instance);
                    s_textFieldField = tf;
                }
                TMP_Text textField = tf != null ? tf.GetValue(item) as TMP_Text : null;
                if (textField == null) return;

                Color current = textField.color;
                textField.color = new Color(color.r, color.g, color.b, current.a);
                if (fontScale > 1f) textField.fontSize = Mathf.RoundToInt(textField.fontSize * fontScale);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(logTag + " show failed: " + e.Message);
            }
        }

        private static bool ResolveReflection()
        {
            if (s_addInworldText == null)
            {
                s_addInworldText = typeof(DamageText).GetMethod("AddInworldText", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (s_worldTextsField == null)
            {
                s_worldTextsField = typeof(DamageText).GetField("m_worldTexts", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (s_addInworldText == null || s_worldTextsField == null)
            {
                if (!s_warnedResolveFailed)
                {
                    s_warnedResolveFailed = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[XpFloat] DamageText reflection resolve failed -> xp floating text disabled");
                }
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 升级反馈去重门（v3）：升级视觉已按尘拍板整套取消，只剩本地「升级！」飘字
    /// （<see cref="DdXpFloatFx.ShowLevelUp"/>）与本地音效（OnLevelUp 里 SkillSounds.PlayFile）。
    /// 连升多级时 SoulProgression.ApplyXp 同帧逐级回调 OnLevelUp ⇒ 本门保证音效与飘字各只出一次。
    /// </summary>
    internal static class DdLevelUpFx
    {
        private static int s_lastFanfareFrame = -1;       // 升级反馈去重：同一帧（同一次 ApplyXp 连升链）只放行一次

        /// <summary>
        /// 升级去重门：同一帧内仅首次返回 true，同帧后续调用返回 false（不叠加音效/不重复弹字）。
        /// </summary>
        public static bool BeginUpgradeChain()
        {
            if (s_lastFanfareFrame == Time.frameCount) return false;
            s_lastFanfareFrame = Time.frameCount;
            return true;
        }
    }
}
