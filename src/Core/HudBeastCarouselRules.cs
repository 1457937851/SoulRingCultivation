using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B9 · **兽真身 HUD 单行轮播文案**（T-04 · P3＝A 新叫法落地）
    //
    // 口径真源（`.scratch/mp-a13-keys/decision-card-truebody-rework.md`）：
    //   · K1  兽真身只剩鼠标左键（轮播整池）＋ Y（飞行）；中键与 Z/B/N/J/K/L 六槽键全废；
    //   · P3  新叫法「普攻键（鼠标左键，轮播整池）」；兽真身语境「重击键/槽1~6/槽N/第N招」整体退役；
    //   · T-04（规格 §2.10/§8）：兽真身下六槽环隐藏，改单行「普攻键＝轮播（当前第N/共M招）」；
    //           Boss 六槽环保留；Core HUD 规则函数（HudTrueBodyAttackSlotRules 的
    //           TemplateIndexForHudSlot/ResolveName/ResolveBaseCdSeconds）与 FillTemplateSlot 原句保留不删
    //           （全 beast-only、Boss 从不消费，M-4）。
    //
    // 本类只做「这一行怎么拼」的纯函数（零 UnityEngine / 零 BepInEx / 零 catch）：
    //   宿主（DouluoHud）与探针（ConsoleCommands.dd_trueinput）都只读消费，禁在自己那边再拼一份字符串
    //   （否则 HUD 与探针的叫法会分叉成两份）。
    //   N = 下一次按普攻键将出的那一招（游标 NextIndex 归一化到 1..count）；M = 池招数。
    //   count <= 0 ⇒ 空串（调用方据此隐藏该行；池空回落/Boss/回退开关关都不显示本行）。
    // ============================================================================================

    /// <summary>兽真身 HUD 单行轮播文案（B9/T-04）：唯一真源，宿主不得自己拼。</summary>
    public static class HudBeastCarouselRules
    {
        /// <summary>新叫法的短头（P3 定稿「普攻键（鼠标左键，轮播整池）」的「普攻键」三字）。</summary>
        public const string KeyShortLabel = "普攻键";

        /// <summary>
        /// 游标序号（1..count；count &lt;= 0 ⇒ 0）：<paramref name="nextIndex"/> = 下一条该出的池下标（0 基，
        /// `TrueBodyInput.ComboNextIndex`）；负数/越界按取模归一（与 `MonsterAttackComboRules.ResolveIndexOnPress` 同口径）。
        /// </summary>
        public static int NormalizedOrdinal(int nextIndex, int count)
        {
            if (count <= 0) return 0;
            return ((nextIndex % count) + count) % count + 1;
        }

        /// <summary>
        /// 单行轮播文案：<c>普攻键＝轮播（当前第N/共M招）</c>。
        /// <para><paramref name="count"/> &lt;= 0 ⇒ 空串（不显示本行）。</para>
        /// </summary>
        public static string FormatLine(int nextIndex, int count)
        {
            if (count <= 0) return string.Empty;
            int n = NormalizedOrdinal(nextIndex, count);
            return KeyShortLabel + "＝轮播（当前第" + n.ToString(CultureInfo.InvariantCulture)
                + "/共" + count.ToString(CultureInfo.InvariantCulture) + "招）";
        }
    }
}
