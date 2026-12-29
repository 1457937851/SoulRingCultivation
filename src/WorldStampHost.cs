using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // B6（2026-12-18，mp-world-store spec §5.3 / §5.4 / P2-a）：物品世界出生证宿主侧门与拒收留痕。
    //   · 三值判定本体在 Core ItemWorldStampRules（B1 已交付）；本类只做宿主接线：
    //     Mismatch / Unstamped 一律硬拒（P2-a，不降级、不洗白）＋ 人话节流提示 ＋ 日志 ＋ 审计。
    //   · 节流口径仿 SoulFoodRuntime.ShowThrottledDenyMsg（0.6s，禁刷每帧）。
    //   · 魂绑武器不走本门（P2-a：只盖章不强校验）。
    //   · 零 catch / 零 Task / 零 Thread / 零 async（Gate b 新文件额度 0 + spec §2.6）。
    // ============================================================================================
    public static class WorldStampHost
    {
        private const float RejectNoticeIntervalSeconds = 0.6f;
        private static float s_lastRejectNoticeTime = -99f;

        /// <summary>
        /// 使用入口门（吸收魂环 / 融合魂骨 / 食用魂肴 共用）：
        /// Match ⇒ true；Mismatch / Unstamped ⇒ 节流提示 + 日志 + 审计并返回 false（调用方必须硬拒）。
        /// 原版物品（无任何 mod 物品键）由 Core 判据直接返回 Match ⇒ 不受影响。
        /// <paramref name="notify"/>=false 时只清节流槽不弹提示（CanEat 的 showMessages 口径）。
        /// </summary>
        public static bool AllowUse(IDictionary<string, string> itemData, string itemKind, string itemLabel, bool notify = true)
        {
            long worldUid = ItemWorldStampRules.CurrentWorldUid();
            StampVerdict verdict = ItemWorldStampRules.Check(itemData, worldUid);
            if (verdict == StampVerdict.Match) return true;
            NotifyReject(verdict, itemKind, itemLabel, ItemWorldStampRules.ReadStampRaw(itemData), worldUid, notify);
            return false;
        }

        /// <summary>拒绝人话文本（供调用方写入回显/控制台 message；文案键单源 ItemWorldStampRules.RejectMessageKey）。</summary>
        public static string RejectMessageText(string itemKind, IDictionary<string, string> itemData)
        {
            StampVerdict verdict = ItemWorldStampRules.Check(itemData, ItemWorldStampRules.CurrentWorldUid());
            return L.T(ItemWorldStampRules.RejectMessageKey(verdict, itemKind));
        }

        private static void NotifyReject(StampVerdict verdict, string itemKind, string itemLabel, string itemStamp, long worldUid, bool notify)
        {
            if (UnityEngine.Time.unscaledTime - s_lastRejectNoticeTime < RejectNoticeIntervalSeconds) return;
            s_lastRejectNoticeTime = UnityEngine.Time.unscaledTime;
            string text = L.T(ItemWorldStampRules.RejectMessageKey(verdict, itemKind));
            if (notify) DouluoPlugin.ShowMsg(text);
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogInfo(ItemWorldStampRules.FormatRejectLog(itemLabel, verdict, itemStamp, worldUid));
            string stampText = string.IsNullOrEmpty(itemStamp) ? "-" : itemStamp;
            AdminAuditLog.Log(
                ItemWorldStampRules.AuditOpWorldStampReject,
                Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerName() : "local",
                itemKind + ":" + (itemLabel ?? ""),
                stampText,
                "denied",
                text + " (item=" + stampText + " world=" + worldUid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
        }
    }
}
