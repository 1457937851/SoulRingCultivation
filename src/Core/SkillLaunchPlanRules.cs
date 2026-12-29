using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillLaunchPlanRules：`launch_projectile` 的**子伤害计划合成器**（melee-empower-qi S2 片；
    // 纯核心层，零 Unity / BepInEx 引用）。
    //
    // 为什么需要合成一份子计划（spec §3.1.4）：
    //   赋能命中时执行的载体计划里含 launch 块本身 —— 弹体命中若重放它就会再发射一把剑气，
    //   无限递归。所以弹体命中执行的是**只有单 Damage 块**的子计划：
    //     Delivery = Projectile（投送参数只带 speed/distance/radius/pierce —— 供弹体组件读）
    //     Payloads = [ 单个 Damage 块（scale/ratio/type/secondary_*/stagger/knockback） ]
    //     Targeting = Self（选敌由弹体扫掠几何决定，不走 targeting 层）
    //     DmgScale / Extras = 承接主定义（与 SkillEmpowerRules.TryCompilePayloadPlan 同构）
    //
    // 结构性承诺（写成白名单，不靠人记）：
    //   * 子计划**永不**含 launch 块（Payloads 恒一枚 Damage）⇒ 递归在构造上不可达；
    //   * 子计划**永不**含 `suppress_vanilla_ms` / `tempo_*`（伤害键白名单里没有它们）⇒ 压制反馈环不可达
    //     （spec §3.1.6 情形 C：剑气命中绝不延平砍压制窗，否则等于静默自废）；
    //   * 合成后**必须**走 <see cref="SkillPrimitivePlan.TryCompile"/> 同一条编译链（禁旁路）：
    //     <see cref="TryCompileChildPlan"/> 是唯一出口，别处不许自己 new 一个计划。
    //
    // targeting 为什么是 Self 而不是 None：
    //   spec 原文写 `Targeting = none`，但语法层 `SkillParamRules.TryValidateTargetParams` 对
    //   `SkillTargeting.None` **硬拒**（「瞄准阶段缺失，卡片流不完整」）——子计划要过同一条编译链就只能取
    //   语义等价的 `Self`（自身锚点、不选敌、零参数）。这是**实现口径**而非设计变更：
    //   子计划从不会被 runner 施放，targeting 位只是编译门的通行证（spec §3.1.4「不走 targeting 层」✱）。
    // ============================================================================================

    public static class SkillLaunchPlanRules
    {
        /// <summary>
        /// 子计划承接的**伤害键白名单**（5 枚；S5a 适配：R4a 已把 `secondary_type` / `secondary_ratio`
        /// 连同机制与白名单一起真删，当前 `damage` 载荷合法键只剩这 5 枚）。
        /// 子计划只允许出现这 5 个键 —— `suppress_vanilla_ms` / `tempo_scale` / `tempo_duration` /
        /// `launch_projectile` 自身结构性地进不来（spec §3.1.6 情形 B/C 的构造性保证）。
        /// 白名单外键（含 secondary_* / suppress / tempo / launch 键）在合成时被逐键过滤掉。
        /// </summary>
        public static readonly IReadOnlyList<string> ChildDamageKeys = new[]
        {
            "scale", "ratio", "type", "stagger", "knockback"
        };

        /// <summary>`scale` 缺省（spec §3.1.2：launch 自带伤害参数的缺省值 = 1）。</summary>
        public const float DefaultDamageScale = 1f;

        /// <summary>`type` 缺省（spec §3.1.2：剑气主伤害类型 = 挥砍 slash）。</summary>
        public static string DefaultDamageType { get { return SkillDamageTypeVocabulary.Names[(int)SkillDamageType.Slash]; } }

        /// <summary>
        /// 该键是否属于「子计划伤害白名单」（供测试与后续片自查；别处禁再写一份名单）。
        /// </summary>
        public static bool IsChildDamageKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < ChildDamageKeys.Count; i++)
            {
                if (string.Equals(ChildDamageKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 合成子伤害行的 17 列视图（spec §3.1.4 伪码）。<paramref name="template"/> 是**主定义承接位**
        /// （降型后的主定义行：只承接 SkillId/DmgScale 等身份与倍率），其 Delivery/Payloads/Targeting 被本方法覆盖。
        /// <paramref name="payloadParams"/> 是 launch 块的参数原文（伤害键从它逐键复制；launch 自有键在此无用）。
        /// 返回 false 时 <paramref name="error"/> 是可直接进构建诊断的中文说明。
        /// </summary>
        public static bool TryBuildChildRow(
            SkillLaunchParams launch,
            SkillParamMap payloadParams,
            ActiveSkillRowV2 template,
            out ActiveSkillRowV2 row,
            out string error)
        {
            row = null;
            error = null;

            if (launch == null)
            {
                error = "launch 参数包为空";
                return false;
            }
            if (launch.Dirty)
            {
                // 中性方向（spec §3.1.11）：宁可这一发没有剑气，也不回落「0 = 不限」白送强度
                error = "launch 参数含脏值（NaN/±Inf/负值/闭集外枚举），拒绝合成子伤害计划";
                return false;
            }

            var damage = BuildDamageParams(payloadParams);

            string deliveryRaw = BuildDeliveryRaw(launch);
            var deliveryDict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillLaunchParams.SpeedKey, SkillParamSyntax.Fmt(launch.Speed) },
                { SkillLaunchParams.DistanceKey, SkillParamSyntax.Fmt(launch.Distance) },
                { SkillLaunchParams.RadiusKey, SkillParamSyntax.Fmt(launch.Radius) },
                { SkillLaunchParams.PierceKey, launch.Pierce ? "1" : "0" },
            };

            var child = new ActiveSkillRowV2
            {
                // 身份位承接主定义（诊断日志/表现行解析都读 SkillId）
                SkillId = template != null ? template.SkillId ?? "" : "",
                WuhunId = template != null ? template.WuhunId ?? "" : "",
                Slot = template != null ? template.Slot : 0,
                School = template != null ? template.School ?? "" : "",
                NameBase = template != null ? template.NameBase ?? "" : "",
                TemplateRef = template != null ? template.TemplateRef ?? "" : "",
                // 子计划不是一次施放：冷却/魂力零值（永不进 CastSkill，防未来有人拿它当施放载体）
                Cd = 0f,
                SpiritCost = 0f,
                SpiritDrainPerSec = 0f,
                // 伤害倍率承接主定义（弹体伤害 = 主定义倍率 × 本块 scale，与载体计划同口径）
                DmgScale = template != null ? template.DmgScale : 0f,
                // targeting 位：自身锚点 + 零参数（见文件头「为什么是 Self 而不是 None」）
                Targeting = SkillTargeting.Self,
                TargetParams = SkillParamMap.Empty,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = SkillParamMap.FromDictionary(deliveryDict, deliveryRaw),
                Payloads = new List<SkillPayloadSpec>(1)
                {
                    new SkillPayloadSpec(SkillPayloadKind.Damage, damage, "damage")
                },
                // special_handler 不承接：子计划不经 runner，任何钩子位都只会是死配置
                Line = template != null ? template.Line : 0
            };

            row = child;
            return true;
        }

        /// <summary>
        /// 合成 + 编译（**唯一出口**）：<see cref="TryBuildChildRow"/> 之后立刻走
        /// <see cref="SkillPrimitivePlan.TryCompile"/>（白名单/值域/必需键与主计划完全同一条，零第二份校验）。
        /// </summary>
        public static bool TryCompileChildPlan(
            SkillLaunchParams launch,
            SkillParamMap payloadParams,
            ActiveSkillRowV2 template,
            SkillRuntimeExtras extras,
            out SkillPrimitivePlan plan,
            out string error)
        {
            plan = null;
            error = null;

            ActiveSkillRowV2 row;
            if (!TryBuildChildRow(launch, payloadParams, template, out row, out error)) return false;

            SkillPrimitivePlan compiled;
            if (!SkillPrimitivePlan.TryCompile(row, extras, out compiled, out error)) return false;
            if (compiled == null)
            {
                error = "子伤害计划编译结果为空";
                return false;
            }

            // 结构性复核（防未来改动让白名单失守）：单块 Damage + Projectile 投送
            if (compiled.Payloads == null || compiled.Payloads.Count != 1
                || compiled.Payloads[0] == null
                || compiled.Payloads[0].Kind != SkillPayloadKind.Damage)
            {
                error = "子伤害计划必须只含恰好一个 damage 块（合成器结构失守）";
                return false;
            }
            if (compiled.Delivery == null || compiled.Delivery.Kind != SkillDelivery.Projectile)
            {
                error = "子伤害计划的投送必须是 projectile（合成器结构失守）";
                return false;
            }

            plan = compiled;
            return true;
        }

        // ---------------- 内部：伤害键复制（白名单 + 缺省种子） ----------------

        private static SkillParamMap BuildDamageParams(SkillParamMap payloadParams)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            SkillParamMap src = payloadParams ?? SkillParamMap.Empty;

            // 1) 白名单内逐键复制原文（值保真；词表/成对规则已在语法层校验过 launch 块）
            for (int i = 0; i < ChildDamageKeys.Count; i++)
            {
                string key = ChildDamageKeys[i];
                if (!src.Has(key)) continue;
                string raw = src.GetRaw(key);
                if (string.IsNullOrEmpty(raw)) continue;
                dict[key] = raw;
            }

            // 2) 缺省种子（spec §3.1.2：scale 缺省 1 / type 缺省 slash）。
            //    只在作者没写时补，写了就一字不改（作者值优先，含显式 0）。
            if (!dict.ContainsKey("scale")) dict["scale"] = SkillParamSyntax.Fmt(DefaultDamageScale);
            if (!dict.ContainsKey("type")) dict["type"] = DefaultDamageType;

            return SkillParamMap.FromDictionary(dict, BuildRaw(dict));
        }

        private static string BuildDeliveryRaw(SkillLaunchParams launch)
        {
            var sb = new StringBuilder();
            AppendPair(sb, SkillLaunchParams.SpeedKey, SkillParamSyntax.Fmt(launch.Speed));
            AppendPair(sb, SkillLaunchParams.DistanceKey, SkillParamSyntax.Fmt(launch.Distance));
            AppendPair(sb, SkillLaunchParams.RadiusKey, SkillParamSyntax.Fmt(launch.Radius));
            AppendPair(sb, SkillLaunchParams.PierceKey, launch.Pierce ? "1" : "0");
            return sb.ToString();
        }

        private static void AppendPair(StringBuilder sb, string key, string value)
        {
            if (sb.Length > 0) sb.Append(SkillParamSyntax.PairSeparator);
            sb.Append(key).Append('=').Append(value);
        }

        private static string BuildRaw(Dictionary<string, string> dict)
        {
            // 确定性顺序（key 升序）：与 SkillDefV3ParamCodec.BuildRaw 同口径，便于对账/快照
            var keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (sb.Length > 0) sb.Append(SkillParamSyntax.PairSeparator);
                sb.Append(keys[i]).Append('=').Append(dict[keys[i]]);
            }
            return sb.ToString();
        }

        /// <summary>诊断用一句话（弹数 × 方向码 × 伤害键），日志里说人话而非甩结构体。</summary>
        public static string Describe(SkillLaunchParams launch)
        {
            if (launch == null) return "launch=null";
            return "direction=" + launch.Direction
                   + " shots=" + launch.BudgetShotCount.ToString(CultureInfo.InvariantCulture)
                   + " speed=" + SkillParamSyntax.Fmt(launch.Speed)
                   + " distance=" + SkillParamSyntax.Fmt(launch.Distance)
                   + " min_distance=" + SkillParamSyntax.Fmt(launch.MinDistance)
                   + " radius=" + SkillParamSyntax.Fmt(launch.Radius)
                   + " pierce=" + (launch.Pierce ? 1 : 0);
        }
    }
}
