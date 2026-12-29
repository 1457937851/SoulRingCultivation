using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 探针波 A · dd_skilldef 的**子键展平口径**（纯 Core：零 Unity / 零 BepInEx / 零 IO / 零状态）。
    //
    // 为什么展平（而不是只打印 JSON 全文）：
    //   ① 定义库 JSON 是规范化输出，**空块与缺块都写 `{}`**（SkillDefV3Json 对 null 容器一律输出 "{}"），
    //      光看 JSON 分不出「键不存在」与「键 = {}」；而 `Toggle != null` 才能区分——故本类显式给
    //      `toggle.present=0/1`（present=0 即「回 {}」的机器可判形态）。
    //   ② runbook 判据要断「具体值」（如「打开开关自动补 0.5s 窗口」⇒ `cast_queue.window=0.5`），
    //      正则挖 JSON 脆且易被格式细节骗过；逐键 `key=value` 行可直接 Assert.Contains。
    //
    // 单源声明：本类只**读**定义对象的字段并格式化，不做任何默认值填充/钳制/校验（那些单源在
    // SkillDefV3Json / SkillCastQueueRules / SkillToggleRules），因此探针输出 = 定义库真实内容。
    // ============================================================================================

    /// <summary>dd_skilldef 的「关键子键展平」格式化单源（xUnit 逐键值锁）。</summary>
    public static class SkillDefProbeFormat
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// 展平为若干行 <c>key=value</c>（顺序固定 = 机器可读 + 便于 diff）。
        /// null 定义 ⇒ 单行 <c>def=none</c>（调用方另有 not found 分支，这里只做兜底不放空）。
        /// </summary>
        public static List<string> Flatten(SkillDefV3 def)
        {
            var lines = new List<string>();
            if (def == null)
            {
                lines.Add("def=none");
                return lines;
            }

            // 身份 / 基础
            lines.Add("type=" + SkillDefV3Wire.KindToWire(def.Kind));
            lines.Add("name=" + (def.Name ?? ""));
            lines.Add("school=" + (def.School ?? ""));
            lines.Add("enabled=" + Bool(def.Enabled));
            lines.Add("cd=" + F(def.Cd));
            lines.Add("cost_spirit=" + F(def.CostSpirit));
            lines.Add("charges=" + def.Charges.ToString(Inv));
            lines.Add("payloads.count=" + (def.Payloads != null ? def.Payloads.Count : 0).ToString(Inv));

            // 块存在性（present=0 ⇔ JSON 里该块是 {}，见本文件头 ①）
            lines.Add("toggle.present=" + Bool(def.Toggle != null));
            lines.Add("empower.present=" + Bool(def.Empower != null));
            lines.Add("control_dr.present=" + Bool(def.ControlDr != null));
            lines.Add("finisher_window.present=" + Bool(def.FinisherWindow != null));

            // 引导（容器恒非 null，故报值而不是 present）
            SkillDefChannelV3 channel = def.Channel;
            if (channel != null)
            {
                lines.Add("channel.duration=" + F(channel.Duration));
                lines.Add("channel.min=" + F(channel.Min));
                lines.Add("channel.release_mode=" + (channel.ReleaseMode ?? ""));
            }

            // G45 开关
            SkillDefToggleV3 toggle = def.Toggle;
            if (toggle != null)
            {
                lines.Add("toggle.enabled=" + Bool(toggle.Enabled));
                lines.Add("toggle.drain_per_sec=" + F(toggle.DrainPerSec));
                lines.Add("toggle.drain_resource=" + SkillResourceVocabulary.ToWire(toggle.DrainResource));
                lines.Add("toggle.max_duration=" + F(toggle.MaxDuration));
                lines.Add("toggle.min_on=" + F(toggle.MinOnSeconds));
                lines.Add("toggle.off_cd_ratio=" + F(toggle.OffCdRatio));
                lines.Add("toggle.off_payloads.count=" + (toggle.OffPayloads != null ? toggle.OffPayloads.Count : 0).ToString(Inv));
            }

            return lines;
        }

        private static string Params(Dictionary<string, string> map)
        {
            if (map == null || map.Count == 0) return ProbeFormatRules.NoneToken;
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);   // 字典遍历序不可依赖 ⇒ 按 Ordinal 排序固定输出
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(keys[i]).Append('=').Append(map[keys[i]] ?? "");
            }
            return sb.ToString();
        }

        private static string Bool(bool value)
        {
            return value ? "1" : "0";
        }

        /// <summary>浮点原文（R = 可无损往返：0.5 打 0.5、0 打 0，与 JSON 规范化同口径）。</summary>
        private static string F(float value)
        {
            return value.ToString("R", Inv);
        }
    }
}
