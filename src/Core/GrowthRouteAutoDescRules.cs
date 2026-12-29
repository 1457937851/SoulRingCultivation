using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B18（2026-12-23 尘拍板）：「自动描述（desc_auto）按本槽数值重生成」。
    //
    // ⚠ B20（2026-12-23 尘改口径）：选技层详情**不再放介绍文案**（只放徽章 + 数值明细）⇒ **面板已不再调用本类**。
    // ⚠ B24（2026-12-26）：无任何调用点的 `BuildSlotDescription` 已删（含其专用 `NoNull`）；保留的只有
    //   `ScaleForYear` / `CloneForDescription` 两个纯函数（按本槽年份克隆缩放定义，单元测试仍覆盖）。
    //
    // 问题（尘截图实证）：内置 439 条 desc_auto=true 的定义，其自动描述写的是**未缩放的原始数值**
    //   （例：W01_A05a 剑阵束缚 描述「减速 +60，持续 1.2 秒」），而选技层「本槽生效数值」行与运行期
    //   都按**本槽上限年**缩放（同一条落在第 1 魂技 423 年槽 ⇒ 减速 +74.6%）⇒ 介绍与实际效果不符。
    // 口径（尘拍板）：**只改自动描述**（手写 desc_auto=false 原样不动）；悬停/点选时**即时**算（不预生成、
    //   不跨槽缓存）；随「年份质量」cfg 总开关联动（宿主传 SkillSystem.SkillQuality* 同一套）。
    //
    // 数值缩放与运行期/预览**同一份单源**（本文件不写第二份公式，只调既有函数）：
    //   · 倍率：GrowthRoutePreviewRules.YearCoefficient → ArchetypeRules.RingYearCoefficient（伤害侧年系数）
    //           GrowthRoutePreviewRules.ValueMultiplier / RangeMultiplier → SkillRingQualityRules（质量层 / 范围层）
    //   · 「哪类载荷的 Value/Value2 吃质量层」= SkillRingQualityRules.ScalesValue（与运行期 RescalePayloadForQuality 同判据）
    //   · 逐键缩放面与 运行期 SkillPrimitivePlan.RescalePayloadForQuality / BuildSkillPreview 对齐：
    //       value / value2（ScalesValue 为真时）                                    × quality
    //       apply_debuff:stat=dot 的 value（同 BuildSkillPreview 该支）              × coeff
    //       amount（仅 heal_resource）                                              × quality
    //       radius（>0 才缩，同运行期 `p.Radius > 0 && !authorRange`）              × range
    //       duration（仅 apply_buff；apply_debuff 时长运行期不缩）                   × quality
    //       scale（damage / dot / launch_projectile，及 apply_debuff:stat=dot）     × coeff
    //     **不缩**：cd / 魂力·体力·生命消耗 / 层数 / 攻击次数 / 间隔 / 削韧 / 击退 / 投送几何 / 目标几何
    //               / apply_buff:stat2=damage_convert_type 的 value2（那是**元素编号**不是数值，缩了就变成
    //                 FromCode 认不出的非整数 ⇒ 元素转换句整句消失）
    //   · qualityEnabled=false（服主关掉 cfg「年份质量」总开关）：质量层/范围层取 1（运行期 ApplyForYear(false)
    //     同口径）；伤害侧年系数**不受**该开关影响（与 BuildSkillPreview 一致）。
    //
    // 拷贝边界（CloneForDescription）：
    //   · **新建对象**：SkillDefV3 顶层（逐字段照抄，见下 62 个字段）、Payloads 列表与每个 SkillDefPayloadV3
    //     （Params 字典逐键复制 —— 只有它会被写缩放值）、Empower（逐字段照抄 + AttackPayload 换成克隆件）。
    //   · **共享引用（Generate 只读、本文件绝不改）**：TargetParams / DeliveryParams / PassiveEffects /
    //     PassiveCondition / SharedFor / PhaseHooks / Channel / CostItem / WeaponFilter / TrueBodyVariant /
    //     ControlDr / FinisherWindow / Toggle / payload 的 ScaleByChannel / Nested / Condition。
    //   · 克隆保真由 xUnit 数据面锁钉住：全部内置定义 `Generate(Clone(def)) == Generate(def)`。
    //
    // 已知边界（非本批引入）：被动（Kind=Passive）的 desc_auto 行**不缩** —— 运行期被动走 PassiveEngine 的
    //   YearMultiplier × 多属性/多词缀衰减 × 上限封顶，描述层（GeneratePassive）按原值渲染且带超帽提示，
    //   整套口径不在本片范围；内置 504 条被动**全部** desc_auto=false（实读 v4），本批零影响。
    // ============================================================================================
    public static class GrowthRouteAutoDescRules
    {
        /// <summary>
        /// B18：克隆一份定义并按 <paramref name="targetCapYear"/> 的年份倍率缩放其载荷参数（不改原定义）。
        /// 倍率单源：<see cref="GrowthRoutePreviewRules.YearCoefficient"/> / <see cref="GrowthRoutePreviewRules.ValueMultiplier"/> /
        /// <see cref="GrowthRoutePreviewRules.RangeMultiplier"/>。
        /// </summary>
        public static SkillDefV3 ScaleForYear(
            SkillDefV3 def,
            float targetCapYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct,
            float capPct = ArchetypeRules.DefaultYearMaxPct,
            bool qualityEnabled = true)
        {
            if (def == null) return null;
            float coeff = GrowthRoutePreviewRules.YearCoefficient(targetCapYear);
            float quality = qualityEnabled ? GrowthRoutePreviewRules.ValueMultiplier(targetCapYear, stepPct, capPct) : 1f;
            float range = qualityEnabled ? GrowthRoutePreviewRules.RangeMultiplier(targetCapYear, stepPct, capPct) : 1f;
            SkillDefV3 copy = CloneForDescription(def);
            if (copy.Payloads != null)
            {
                for (int i = 0; i < copy.Payloads.Count; i++) ScalePayload(copy.Payloads[i], coeff, quality, range);
            }
            if (copy.Empower != null && copy.Empower.AttackPayload != null)
                ScalePayload(copy.Empower.AttackPayload, coeff, quality, range);
            return copy;
        }

        // ---------------- 载荷参数缩放（照 RescalePayloadForQuality / BuildSkillPreview 的同一张面） ----------------

        private static void ScalePayload(SkillDefPayloadV3 payload, float coeff, float quality, float range)
        {
            if (payload == null || payload.Params == null) return;
            Dictionary<string, string> p = payload.Params;
            bool debuffDot = payload.Kind == SkillPayloadKind.ApplyDebuff
                && string.Equals(ParamTrim(p, "stat"), "dot", StringComparison.OrdinalIgnoreCase);

            // 伤害侧年系数：damage / dot / launch_projectile 的 scale（+ apply_debuff:stat=dot 的 damage 系数）
            if (payload.Kind == SkillPayloadKind.Damage || payload.Kind == SkillPayloadKind.Dot
                || payload.Kind == SkillPayloadKind.LaunchProjectile)
            {
                ScaleKey(p, "scale", coeff, false);
            }
            if (debuffDot)
            {
                ScaleKey(p, "value", coeff, false);
                ScaleKey(p, "scale", coeff, false);
            }
            else
            {
                SkillDebuffKind debuffKind = SkillDebuffKind.Slow;
                bool hasDebuffKind = payload.Kind == SkillPayloadKind.ApplyDebuff
                    && SkillDebuffVocabulary.TryParse(ParamTrim(p, "stat"), out debuffKind);
                if (SkillRingQualityRules.ScalesValue(payload.Kind, debuffKind, hasDebuffKind))
                {
                    ScaleKey(p, "value", quality, false);
                    // 元素转换行：stat2 = damage_convert_type 时 value2 是**元素编号**（1/2），不是数值 ⇒ 不缩。
                    if (!string.Equals(ParamTrim(p, "stat2"), SkillBuffVocabulary.ToWire(StatusStat.DamageConvertType), StringComparison.OrdinalIgnoreCase))
                        ScaleKey(p, "value2", quality, false);
                }
            }
            if (payload.Kind == SkillPayloadKind.HealResource) ScaleKey(p, "amount", quality, false);
            if (payload.Kind == SkillPayloadKind.ApplyBuff) ScaleKey(p, "duration", quality, false);
            ScaleKey(p, "radius", range, true);
        }

        private static void ScaleKey(Dictionary<string, string> p, string key, float multiplier, bool positiveOnly)
        {
            if (p == null) return;
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier == 1f) return;
            string raw;
            if (!p.TryGetValue(key, out raw) || raw == null) return;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return;
            float v;
            if (!float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return;
            if (float.IsNaN(v) || float.IsInfinity(v)) return;
            if (positiveOnly && v <= 0f) return;
            float scaled = v * multiplier;
            if (float.IsNaN(scaled) || float.IsInfinity(scaled)) return;
            p[key] = scaled.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string ParamTrim(Dictionary<string, string> p, string key)
        {
            if (p == null || key == null) return "";
            string raw;
            if (!p.TryGetValue(key, out raw) || raw == null) return "";
            return raw.Trim();
        }

        // ---------------- 克隆（拷贝边界见类头；本文件只写 payload Params） ----------------

        public static SkillDefV3 CloneForDescription(SkillDefV3 def)
        {
            if (def == null) return null;
            var copy = new SkillDefV3();
            copy.Kind = def.Kind;
            copy.SkillId = def.SkillId;
            copy.WuhunId = def.WuhunId;
            copy.School = def.School;
            copy.Name = def.Name;
            copy.DisplayDesc = def.DisplayDesc;
            copy.DescAuto = def.DescAuto;
            copy.Icon = def.Icon;
            copy.AcquireMode = def.AcquireMode;
            copy.MinRing = def.MinRing;
            copy.FixedRing = def.FixedRing;
            copy.MinYear = def.MinYear;
            copy.Weight = def.Weight;
            copy.VariantGroup = def.VariantGroup;
            copy.RandomVariant = def.RandomVariant;
            copy.SharedFor = def.SharedFor;
            copy.Targeting = def.Targeting;
            copy.TargetParams = def.TargetParams;
            copy.Delivery = def.Delivery;
            copy.DeliveryParams = def.DeliveryParams;
            copy.Payloads = ClonePayloads(def.Payloads);
            copy.SpecialHandler = def.SpecialHandler;
            copy.PhaseHooks = def.PhaseHooks;
            copy.CostSpirit = def.CostSpirit;
            copy.CostStamina = def.CostStamina;
            copy.CostHp = def.CostHp;
            copy.CostItem = def.CostItem;
            copy.Cd = def.Cd;
            copy.CooldownGroup = def.CooldownGroup;
            copy.Charges = def.Charges;
            copy.GcdEnabled = def.GcdEnabled;
            copy.Channel = def.Channel;
            copy.AnimSpec = def.AnimSpec;
            copy.SoundKey = def.SoundKey;
            copy.Volume = def.Volume;
            copy.Pitch = def.Pitch;
            copy.VfxPreset = def.VfxPreset;
            copy.VfxColor = def.VfxColor;
            copy.VfxScale = def.VfxScale;
            copy.Enabled = def.Enabled;
            copy.Author = def.Author;
            copy.OwnerId = def.OwnerId;
            copy.DefVersion = def.DefVersion;
            copy.ClampProfile = def.ClampProfile;
            copy.PassiveMode = def.PassiveMode;
            copy.PassiveTrigger = def.PassiveTrigger;
            copy.PassiveChance = def.PassiveChance;
            copy.PassiveIcd = def.PassiveIcd;
            copy.PassiveEffects = def.PassiveEffects;
            copy.PassiveCondition = def.PassiveCondition;
            copy.ScopeTag = def.ScopeTag;
            copy.BoostKind = def.BoostKind;
            copy.BoostPoints = def.BoostPoints;
            copy.OverAbsorbYear = def.OverAbsorbYear;
            copy.Slot = def.Slot;
            copy.TemplateRef = def.TemplateRef;
            copy.SpiritDrainPerSec = def.SpiritDrainPerSec;
            copy.DmgScale = def.DmgScale;
            copy.WeaponFilter = def.WeaponFilter;
            copy.Empower = CloneEmpower(def.Empower);
            copy.TrueBodyVariant = def.TrueBodyVariant;
            copy.ControlDr = def.ControlDr;
            copy.FinisherWindow = def.FinisherWindow;
            copy.Toggle = def.Toggle;
            return copy;
        }

        private static List<SkillDefPayloadV3> ClonePayloads(List<SkillDefPayloadV3> source)
        {
            var list = new List<SkillDefPayloadV3>();
            if (source == null) return list;
            for (int i = 0; i < source.Count; i++) list.Add(ClonePayload(source[i]));
            return list;
        }

        private static SkillDefPayloadV3 ClonePayload(SkillDefPayloadV3 p)
        {
            if (p == null) return null;
            var copy = new SkillDefPayloadV3();
            copy.Kind = p.Kind;
            copy.Params = CloneParams(p.Params);
            copy.ScaleByChannel = p.ScaleByChannel;
            copy.Nested = p.Nested;
            copy.Condition = p.Condition;
            copy.Timing = p.Timing;
            return copy;
        }

        private static Dictionary<string, string> CloneParams(Dictionary<string, string> source)
        {
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            if (source == null) return copy;
            foreach (KeyValuePair<string, string> kv in source) copy[kv.Key] = kv.Value;
            return copy;
        }

        private static SkillDefEmpowerV3 CloneEmpower(SkillDefEmpowerV3 e)
        {
            if (e == null) return null;
            var copy = new SkillDefEmpowerV3();
            copy.WindowType = e.WindowType;
            copy.WindowTime = e.WindowTime;
            copy.WindowCount = e.WindowCount;
            copy.Repeat = e.Repeat;
            copy.AttackPayload = ClonePayload(e.AttackPayload);
            copy.HitRadius = e.HitRadius;
            copy.BounceCount = e.BounceCount;
            copy.BounceRadius = e.BounceRadius;
            copy.TerrainMult = e.TerrainMult;
            copy.Homing = e.Homing;
            copy.TriggerPoint = e.TriggerPoint;
            return copy;
        }
    }
}
