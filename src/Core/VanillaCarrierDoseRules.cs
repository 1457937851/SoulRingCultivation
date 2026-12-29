using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // m17「泛化债收敛」· 伤害注入链内核（片 1：纯 Core，零 Unity / BepInEx / Harmony / Jotunn 引用）
    //
    // 背景（必读）：m11 光束 / m12 根刺 / m14 酸液 / m16 冰刺雨 / m14 毒云 / m14 新星 六条载体各自抄了一份
    // 「借用计划算伤害 → 求和得计划总量 → 摊成单发/单跳 → 按块等比还原 → 写 HitData」的链（六份逐行同构，
    // 只差 ① 拆分口径（发数 / 跳数）② 平衡倍率乘的位置（调用方外乘 / 函数内乘）③ 告警词）。
    // 本文件把这条链收成**一份纯函数内核**，六份宿主只留一次调用（插件侧薄胶水 `DdVanillaCarrierDamage`），
    // 从此「CSV 属性链改动须六处同改」这条维护成本归零 —— 属性链现在只有一处。
    //
    // **本波只收伤害链**：FireShot / Update / Spawn / 激活时序、BuildHitData、散布、染色、剥 m_spawnOnHit、
    // m_onHit 减速…… 一行不动。`BuildHitData` 的四份 Projectile 等价锁
    // （`tests/RootBarrageWiringLockTests.cs:740` / `tests/QueenWaveWiringLockTests.cs:485`）与两份 Aoe 的差异面
    // 本波**刻意不收敛**（差异大于共性）。
    //
    // ---- 三条铁律（改前必读） ----
    //   ① **位级保序**：单发/单跳 = 总量与倍率的浮点运算次序**逐位不变**。
    //      五份（beam / root / spit / spike / cloud）= `(总量 ÷ 份数) × 倍率`（DivideThenMultiply）；
    //      新星 = `(总量 × 倍率) ÷ 份数`（MultiplyThenDivide）。
    //      `float` 乘除不可交换（`(a/b)*c != a*c/b` 在 ULP 级不同），所以保序参数是**布尔**
    //      `multiplyBeforeDivide`（尘裁决：严格零新枚举类型 —— 布尔自解释，且不许为它立 enum）。
    //      两份路径的**闸门次序**也逐一照抄旧实现：新星先在「有效总量」上过 NaN/±Inf/≤0 闸再除（旧
    //      `VanillaNovaRules.PerTickDamage(effective, ticks)` 内部那道闸），五份只在入参总量上过闸。
    //   ② **失败必须点名**：无效果块 / 算不出正伤害 / 单发为 0 三条失败路径的**告警键与文案逐字复刻**六份
    //      旧实现（含全角冒号、全角括号），由 `VanillaCarrierDoseNaming` 单源给出分歧词（单发/每跳/单跳、
    //      发数/跳数、per-shot-zero/per-tick-zero）；宿主侧只负责「用本文件的 key/message 打一条 WarnOnce」。
    //   ③ **业务差异留在宿主**：元素/伤害类型、系数、ComputeSkillDamage 的调用形态（交付倍率恒 1）在插件侧
    //      胶水，本文件只吃 `Func<PayloadPlan,int,SkillDamageResult>` 委托 —— 因为 `CombatDamageApplier`
    //      （Unity 侧）不能被 Core 引用。委托返回 `TotalDamage <= 0` 的效果块即「这一块不算」，与旧
    //      `continue` 完全等价（含「非 damage 块」「系数 ≤0」两种跳过，判定在胶水内）。
    //
    // 位级相等证据：`tests/VanillaCarrierDoseRulesTests.cs` 用**独立照抄的旧公式**（不是调本文件）作 oracle，
    // 六档 × 2000 随机 + 边界用例逐例断言 `BitConverter.SingleToInt32Bits` 相等（守 ULP）。
    // ============================================================================================
    public static class VanillaCarrierDoseRules
    {
        /// <summary>
        /// 单发 / 单跳伤害（六份旧实现的**唯一**实现，位级保序）。
        /// <para>
        /// 五份（DivideThenMultiply，<paramref name="multiplyBeforeDivide"/> = false）：`(总量 ÷ 份数) × 倍率`；
        /// 新星（MultiplyThenDivide，true）：`(总量 × 倍率) ÷ 份数`，且**先在有效总量上过闸**（旧
        /// `PerTickDamage(effective, ticks)` 的闸门次序，照抄不合并 —— 合并会让 `总量 × 倍率` 溢出成 ±Inf 时
        /// 从「0 + 告警」变成「±Inf 伤害」，属静默行为变更）。
        /// </para>
        /// <para>
        /// 边界（逐条对齐旧实现）：总量 NaN / ±Inf / ≤0 ⇒ 0（不掷出 NaN 伤害）；
        /// 份数 ≤0 ⇒ 回落 <paramref name="fallbackDoses"/>（档内表值是唯一真源，调用方传 0 不退化成除零）；
        /// 回落值仍 ≤0 ⇒ 0（不可达，保留除零闸）。纯函数零 Unity，xUnit 直接锁边界与位级相等。
        /// </para>
        /// </summary>
        public static float PerDose(float planTotal, int doses, int fallbackDoses, float multiplier, bool multiplyBeforeDivide)
        {
            if (float.IsNaN(planTotal) || float.IsInfinity(planTotal) || planTotal <= 0f) return 0f;
            int n = doses > 0 ? doses : fallbackDoses;
            if (n <= 0) return 0f;

            if (multiplyBeforeDivide)
            {
                // 旧新星：`effective = planTotal × 倍率` ⇒ `PerTickDamage(effective, ticks)` 内的闸 + 除法。
                float effective = planTotal * multiplier;
                if (float.IsNaN(effective) || float.IsInfinity(effective) || effective <= 0f) return 0f;
                return effective / n;
            }

            // 旧五份：`PerShotDamage/PerTickDamage(planTotal, n)` 先除，倍率由调用方（或毒云函数内）后乘。
            return planTotal / n * multiplier;
        }

        /// <summary>
        /// 六份旧链的**共同主体**（收为一份）：遍历效果块 → 委托算伤 → 跳过非正伤害块 → 累加计划总量 →
        /// 摊成单发/单跳 → 每块按「单发 ÷ 计划总量」等比缩放还原（保伤害类型组成）。
        /// <para>
        /// **数值逐位保序**：累加次序、缩放公式、缩放次数与六份旧实现完全一致（旧实现的区别只在摊分口径与
        /// 倍率位置，均由 <paramref name="multiplyBeforeDivide"/> / <paramref name="multiplier"/> 表达）。
        /// </para>
        /// <para>
        /// <paramref name="compute"/> 返回 <c>TotalDamage &lt;= 0</c> 的效果块会被跳过（= 旧 `continue`），
        /// 「非 damage 块」「payload 系数 ≤0」的判定在胶水侧完成 —— 本文件不认识 CSV 语义，只做算术。
        /// 成功返回 true 并给出 <paramref name="scaledParts"/>（按效果块顺序，供胶水逐块 `WriteDamage` 累加）；
        /// 失败返回 false 并给出 <paramref name="failureKey"/> / <paramref name="failureMessage"/>
        /// （null = 成功），键与文案由本文件单源生成，宿主只原样交给自己那条 `WarnOnce`。
        /// </para>
        /// </summary>
        public static bool TryBuildScaledParts(
            IReadOnlyList<PayloadPlan> payloads,
            Func<PayloadPlan, int, SkillDamageResult> compute,
            string skillId,
            int doses,
            int fallbackDoses,
            float multiplier,
            bool multiplyBeforeDivide,
            VanillaCarrierDoseNaming naming,
            out List<SkillDamageResult> scaledParts,
            out float planTotal,
            out float perDose,
            out string failureKey,
            out string failureMessage)
        {
            scaledParts = null;
            planTotal = 0f;
            perDose = 0f;
            failureKey = null;
            failureMessage = null;

            if (payloads == null || payloads.Count == 0)
            {
                failureKey = NoPayloadWarnKey;
                failureMessage = NoPayloadWarning(skillId);
                return false;
            }

            var results = new List<SkillDamageResult>(payloads.Count);
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDamageResult r = compute != null ? compute(payloads[i], i) : default(SkillDamageResult);
                if (r.TotalDamage <= 0f) continue;
                planTotal += r.TotalDamage;
                results.Add(r);
            }

            if (results.Count == 0 || planTotal <= 0f)
            {
                failureKey = NoDamageWarnKey;
                failureMessage = NoDamageWarning(skillId);
                return false;
            }

            perDose = PerDose(planTotal, doses, fallbackDoses, multiplier, multiplyBeforeDivide);
            if (perDose <= 0f)
            {
                failureKey = naming != null ? naming.ZeroWarnKey : VanillaCarrierDoseNaming.PerShot.ZeroWarnKey;
                failureMessage = VanillaCarrierDoseNaming.ZeroWarning(naming, skillId);
                return false;
            }

            // 每块按「单发 / 计划总量」等比缩放后由胶水写进同一份 HitData —— WriteDamage 对同类型是累加，
            // 满发数求和 = 倍率 × 计划总量，且伤害类型组成比例不变。
            float splitScale = perDose / planTotal;
            scaledParts = new List<SkillDamageResult>(results.Count);
            for (int i = 0; i < results.Count; i++)
            {
                scaledParts.Add(results[i].Scale(splitScale));
            }
            return true;
        }

        // ---------- 失败文案单源（逐字复刻六份旧实现，禁在宿主里手写第二份） ----------

        /// <summary>「借用计划无可执行效果块」告警键（六份旧实现逐字相同）。</summary>
        public const string NoPayloadWarnKey = "plan-no-payload";

        /// <summary>「借用计划算不出正伤害」告警键（六份旧实现逐字相同）。</summary>
        public const string NoDamageWarnKey = "plan-no-damage";

        /// <summary>无效果块告警文案（全角冒号，逐字复刻）。</summary>
        public static string NoPayloadWarning(string skillId)
        {
            return "借用计划无可执行效果块：" + skillId;
        }

        /// <summary>算不出正伤害告警文案（全角括号，逐字复刻）。</summary>
        public static string NoDamageWarning(string skillId)
        {
            return "借用计划算不出正伤害（缺 damage 块或系数为 0）：" + skillId;
        }
    }

    /// <summary>
    /// 六份旧链里**唯三**的词面差异（其余文案逐字相同）：计量单位词（单发 / 每跳 / 单跳）、
    /// 除数单位词（发数 / 跳数）、告警键（per-shot-zero / per-tick-zero）。
    /// <para>
    /// 存在的意义：换成内核后文案仍要**逐字**与旧实现一致（端内按日志 key 检索/告警频次都可能被人肉比对），
    /// 所以差异集中到本类三份常量，不许宿主各写一份字符串拼接。
    /// </para>
    /// </summary>
    public sealed class VanillaCarrierDoseNaming
    {
        /// <summary>计量单位词：单发 / 每跳 / 单跳。</summary>
        public readonly string DoseWord;

        /// <summary>除数单位词：发数 / 跳数。</summary>
        public readonly string CountWord;

        /// <summary>零伤害告警键：per-shot-zero / per-tick-zero。</summary>
        public readonly string ZeroWarnKey;

        public VanillaCarrierDoseNaming(string doseWord, string countWord, string zeroWarnKey)
        {
            DoseWord = doseWord ?? "";
            CountWord = countWord ?? "";
            ZeroWarnKey = zeroWarnKey ?? "";
        }

        /// <summary>光束 / 根刺 / 酸液 / 冰刺雨（按「发」摊分）。</summary>
        public static readonly VanillaCarrierDoseNaming PerShot =
            new VanillaCarrierDoseNaming("单发", "发数", "per-shot-zero");

        /// <summary>毒云（按「跳」摊分，词面用「每跳」）。</summary>
        public static readonly VanillaCarrierDoseNaming PerTick =
            new VanillaCarrierDoseNaming("每跳", "跳数", "per-tick-zero");

        /// <summary>新星（按「跳」摊分，但词面用「单跳」—— 与毒云不同，逐字保留）。</summary>
        public static readonly VanillaCarrierDoseNaming SingleTick =
            new VanillaCarrierDoseNaming("单跳", "跳数", "per-tick-zero");

        /// <summary>零伤害告警文案单源（全角括号逐字复刻）：`单发伤害换算为 0（总量/发数非法）：{skillId}`。</summary>
        public static string ZeroWarning(VanillaCarrierDoseNaming naming, string skillId)
        {
            VanillaCarrierDoseNaming n = naming ?? PerShot;
            return n.DoseWord + "伤害换算为 0（总量/" + n.CountWord + "非法）：" + skillId;
        }
    }
}
