using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 工坊被动属性行的**写侧帽判据（单源；被动平衡批 6 · D1/D3）**：面板「新增行」与「改已有行」共用一套语义，
    /// 全部转调 <see cref="PassiveSlotKeys.TryGetDeclaredCap"/>（= 基础帽 × 键数系数 f(n)；2026-12-25 尘拍板 F2：
    /// 百分比类基础帽恒 <see cref="PassiveSlotKeys.PercentDeclaredCapBase"/>（100），定值类 = 内置最大值 ×
    /// <see cref="PassiveSlotKeys.FlatDeclaredCapMultiplier"/>（10）），禁面板自写第二份帽算术。
    ///
    /// <para>**为什么下沉到 Core**（D3 的直接动因）：面板是宿主类，tests 只引用 Core ⇒ 判据留在面板里时，
    /// 只能用「源码 token 锁」看着（token 还在、判据被 `+1e9` 之类改坏仍然绿，整块删才红）。
    /// 下沉成纯函数后可以用**行为锁**钉住「加行后已有行越帽必须拒」这类语义，变异当场红。</para>
    ///
    /// <para>**D1 的核心语义**：加一行会让 f(n) 变小 ⇒ 已有行的帽**一起变紧**。只在新增行上判帽（f 取 1）
    /// 会造出「面板写得进、入池被拒收」的超帽态：先写 `damage_pct=100`（1 行，百分比类帽 100 合法）再加 `hp_max_pct=5`
    /// （2 行 ⇒ 百分比类帽除 0.6 降到 60，100 越帽）。所以新增时必须：① 新行按 `CountFactor(count+1)` 判；
    /// ② **回查全部已有行**在 `count+1` 键的帽内，越帽就整笔拒（保持原状，不半写）。</para>
    /// </summary>
    public static class PassiveWriteCapRules
    {
        /// <summary>校验结论（调用方据此选人话文案；禁把状态静默当 Ok）。</summary>
        public enum Status
        {
            /// <summary>可写。</summary>
            Ok,
            /// <summary>输入不成立（定义空 / 属性键空）。</summary>
            InvalidInput,
            /// <summary>属性行数会超过 <see cref="SkillParamRules.MaxPassiveEffects"/>。</summary>
            RowLimit,
            /// <summary>本次要写的这一行越帽。</summary>
            RowOverCap,
            /// <summary>写进去以后**已有行**会越帽（D1：必须一起拦）。</summary>
            ExistingRowOverCap
        }

        /// <summary>
        /// 校验「新增一行」：新行按加行后的键数 `count+1` 判帽，并回查已有行是否在同一个帽内。
        /// <para>越帽理由通过 <paramref name="cap"/>（生效帽）、<paramref name="offendingWire"/> /
        /// <paramref name="offendingValue"/>（越帽的那一行，可能是已有行）返回，供面板原地报错。</para>
        /// </summary>
        public static Status ValidateAdd(SkillDefV3 def, string wire, float value,
                                         out float cap, out string offendingWire, out float offendingValue)
        {
            cap = 0f;
            offendingWire = "";
            offendingValue = 0f;
            if (def == null || string.IsNullOrEmpty(wire)) return Status.InvalidInput;

            int existing = def.PassiveEffects == null ? 0 : def.PassiveEffects.Count;
            if (existing >= SkillParamRules.MaxPassiveEffects) return Status.RowLimit;

            int newCount = existing + 1;
            // 属性键不在被动槽表里（白名单外）：解析层另拦，本层按「无帽」放行（不在这里造第二套白名单）
            if (!PassiveSlotKeys.TryGetDeclaredCap(wire, newCount, out cap)) return Status.Ok;

            if (Math.Abs(value) > cap)
            {
                offendingWire = wire;
                offendingValue = value;
                return Status.RowOverCap;
            }

            // D1：加行后 f(n) 变小 ⇒ 已有行可能越帽，必须回查（越帽就整笔拒，不半写）
            if (def.PassiveEffects != null)
            {
                foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
                {
                    float raw;
                    if (!SkillParamSyntax.TryParseNumber(kv.Value, out raw)) continue;   // 非法值由解析层报，本层不重复
                    float rowCap;
                    if (!PassiveSlotKeys.TryGetDeclaredCap(kv.Key, newCount, out rowCap)) continue;
                    if (Math.Abs(raw) > rowCap)
                    {
                        cap = rowCap;
                        offendingWire = kv.Key;
                        offendingValue = raw;
                        return Status.ExistingRowOverCap;
                    }
                }
            }
            return Status.Ok;
        }

        /// <summary>
        /// 校验「改已有行数值」：按当前键数 `count` 判帽（与解析层同一判据）。
        /// <para>行数越界（0 或 &gt; 上限）一律拒：那是存量超键数被动，先删行再编辑，不给它「改一个值就绕过」的路。</para>
        /// </summary>
        public static Status ValidateEdit(SkillDefV3 def, string wire, float value, out float cap)
        {
            cap = 0f;
            if (def == null || string.IsNullOrEmpty(wire)) return Status.InvalidInput;
            int count = def.PassiveEffects == null ? 0 : def.PassiveEffects.Count;
            if (count < 1) return Status.InvalidInput;
            if (count > SkillParamRules.MaxPassiveEffects) return Status.RowLimit;
            if (!PassiveSlotKeys.TryGetDeclaredCap(wire, count, out cap)) return Status.Ok;
            return Math.Abs(value) > cap ? Status.RowOverCap : Status.Ok;
        }

        /// <summary>
        /// 帽的人话后缀（面板行内报错用；如 `(百分比类上限 100 × 键数系数 0.6)` /
        /// `（定值类上限 = 内置最大值 × 10 × 键数系数 0.6）`；规则文案与数字现取单源）。
        /// </summary>
        public static string CapHint(string wire, int effectCount)
        {
            return "（" + PassiveSlotKeys.DeclaredCapRuleText(wire) + " " + PassiveSlotKeys.CountFactor(effectCount).ToString("0.###",
                System.Globalization.CultureInfo.InvariantCulture) + "）";
        }
    }
}
