using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 被动行骨架助手（legacy 退役批·R2：G31 `passive_link` 机制删除后，原 PassiveLinkRegistry
    // 里的**通用**被动行合成/概率归一两函数迁到这里——它们服务保留系统「被动入池波 S2」的
    // 效果型被动（PassiveDefRows.TryBuild），与联动通道无关，故随机制删除一并摘下原文件后单独立户。
    // 口径与删除前逐字节一致（身份 + mode/trigger + chance/icd + 可选 passive_condition 容器）。
    // ============================================================================================

    /// <summary>被动 def → 运行时被动行的骨架合成与 chance 归一（原 PassiveLinkRegistry 两函数原样迁移）。</summary>
    public static class PassiveRowShape
    {
        /// <summary>
        /// 被动 def → 运行时被动行的**骨架**：身份（skill_id/wuhun_id/slot/name/desc）+ `mode`/`trigger` +
        /// 条件（`chance` 百分比，与 CSV 口径一致；`icd` &gt;0 才写；可选 `passive_condition` 容器）+ `special_handler` 透传。
        /// Effects / ScopeTag 一律留缺省（Empty / 空串）；效果行由 <see cref="PassiveDefRows.TryBuild"/> 追加两字段。
        /// <paramref name="extraCondition"/> 的条件键**不做二次判据**：值域/键域单源在
        /// <see cref="PassiveDefParamRules.TryValidateCondition"/>，调用方必须先过那道门。
        /// </summary>
        public static PassiveSkillRowV2 SynthesizeBase(SkillDefV3 def, float chancePct, IDictionary<string, string> extraCondition)
        {
            if (def == null) return null;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            bool hasExtra = false;
            if (extraCondition != null)
            {
                foreach (KeyValuePair<string, string> kv in extraCondition)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    values[kv.Key] = kv.Value ?? "";
                    hasExtra = true;
                }
            }
            // 顶层字段权威（chance 恒写；icd 只在 >0 时写，否则摘掉容器里可能残留的同名项）
            values["chance"] = chancePct.ToString("0.####", CultureInfo.InvariantCulture);
            if (def.PassiveIcd > 0f) values["icd"] = def.PassiveIcd.ToString("0.####", CultureInfo.InvariantCulture);
            else values.Remove("icd");
            return new PassiveSkillRowV2
            {
                SkillId = (def.SkillId ?? "").Trim(),
                WuhunId = (def.WuhunId ?? "").Trim(),
                Slot = def.Slot,
                NameBase = def.Name ?? "",
                DisplayDesc = def.DisplayDesc ?? "",
                Mode = def.PassiveMode,
                Trigger = def.PassiveTrigger,
                // 无条件容器 ⇒ Raw 恒空串；效果行才带规范化折叠串。
                Condition = SkillParamMap.FromDictionary(values, hasExtra ? SkillDefV3ParamCodec.BuildRaw(values) : ""),
                ScopeTag = "",
                Effects = SkillParamMap.Empty,
                SpecialHandler = def.SpecialHandler,
                Line = 0
            };
        }

        /// <summary>
        /// chance（V3 = 0..1 比例，CSV = 0..100 百分比）→ 百分比。脏值（NaN/±Inf）与 ≤0 一律归 0
        /// （永不触发，宁可不触发也不把未声明概率当成必中）；≥1 归 100。
        /// </summary>
        public static float ChancePct(float chance01)
        {
            if (float.IsNaN(chance01) || float.IsInfinity(chance01)) return 0f;
            if (chance01 <= 0f) return 0f;
            if (chance01 >= 1f) return 100f;
            return chance01 * 100f;
        }
    }
}
