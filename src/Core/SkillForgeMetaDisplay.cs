using System;

namespace DouluoDalu
{
    // ============================================================================================
    // fix 批 4 · D-09（甲案）显示层单源：**字典槽缺键时该显示什么**。
    //
    // 病根（spec §3.4）：显示层把「缺键」当「等于缺省」处理，而 lint 按**数据**判缺 ⇒ 同一行
    // 「红说缺 duration、框里却显示 8」；且行级提示宿主原本只到 Card，行上没有「缺：X」兜底 ⇒ 双重误导。
    //
    // 本类只回答两件事（面板与 xUnit 都只读这里，禁在面板里再写一份 if/else）：
    //   ① 哪些落点算**字典槽**（五类：target_params / delivery_params / payloads[].params /
    //      delivery.zone.radius 优先序 / passive_condition）——只有字典槽会「键不在 ⇒ 读不出」；
    //   ② 字典槽缺键时输入框的**占位文案**（「缺省 X（未设置）」/ 无缺省时「未设置」）。
    //
    // 判据为什么按「绑定落点」而不是按「有没有 def」：根层键（cd / charges）缺键时运行期真的按缺省跑，
    // 回填显示与有效值一致；字典槽缺键则是**数据没写**，lint 会红、编译会失败，显示缺省就是撒谎。
    // ============================================================================================

    /// <summary>fix 批 4 · D-09：字典槽判定 + 缺键占位的**唯一实现**（面板只读，禁第二份）。</summary>
    public static class SkillForgeMetaDisplay
    {
        /// <summary>有缺省值时的占位前缀（「缺省 」+ 值 + <see cref="MissingSuffix"/>）。</summary>
        public const string MissingPrefixWord = "缺省 ";

        /// <summary>有缺省值时的占位后缀（全角括号，与面板文案风格一致）。</summary>
        public const string MissingSuffix = "（未设置）";

        /// <summary>无缺省值时的占位（就一句话，不拼「缺省」）。</summary>
        public const string UnsetPlaceholder = "未设置";

        /// <summary>
        /// 该绑定落点是否是**字典槽**（键不存在 ⇒ 读不出、lint 按缺键判红）。
        /// <para>五类：<see cref="ForgeV3Slot.TargetParam"/> / <see cref="ForgeV3Slot.DeliveryParam"/> /
        /// <see cref="ForgeV3Slot.PayloadParam"/> / <see cref="ForgeV3Slot.ZoneRadiusPriority"/> /
        /// <see cref="ForgeV3Slot.PassiveCondition"/>。根层键 / 派生槽 / 复合槽 / 无落点一律 <c>false</c>
        /// （它们缺键时运行期按缺省生效，回填显示与有效值一致，不算撒谎）。</para>
        /// </summary>
        public static bool IsDictSlot(ForgeLayerBinding binding)
        {
            if (binding == null) return false;
            switch (binding.Slot)
            {
                case ForgeV3Slot.TargetParam:
                case ForgeV3Slot.DeliveryParam:
                case ForgeV3Slot.PayloadParam:
                case ForgeV3Slot.ZoneRadiusPriority:
                case ForgeV3Slot.PassiveCondition:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 字典槽缺键时空输入框的占位：有缺省 ⇒「缺省 X（未设置）」（X 逐字取 <see cref="ForgeFieldMeta.Default"/>，
        /// 不重排数字格式）；无缺省（null/空）⇒「未设置」。
        /// </summary>
        public static string MissingPlaceholder(ForgeFieldMeta meta)
        {
            if (meta == null || string.IsNullOrEmpty(meta.Default)) return UnsetPlaceholder;
            return MissingPrefixWord + meta.Default + MissingSuffix;
        }
    }
}
