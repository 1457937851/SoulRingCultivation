using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // S5b（2026-12-17）：工坊 `trigger.trigger_point` 接线 —— 「命中时 on_hit」/「挥砍时 on_swing_end」
    // 的纯规则面（零 Unity / 零状态 / 零时间源）。
    //
    // 方案 A（尘拍板）：不新增触发/投送枚举（DeliveryNames 仍 9 项、没有 swing_launch 投送）；
    // 仍走 v3 `delivery=empower` + `empower.attack_payload`，只在 empower 块加一个可选键
    // `trigger_point`（缺省/空/on_hit = 旧命中触发，逐字节不变；on_swing_end = 挥砍触发）。
    //   · on_hit      ：既有赋能命中链（Character.Damage Postfix → CollectCarryHits），S5a 恢复的
    //                   launch_projectile 命中链一字不动；
    //   · on_swing_end：施放仍只武装窗口（不发射）；之后每刀 `Attack.Stop` Postfix 触发窗口
    //                   （空砍也触发、也扣次；次数/either 型扣次、纯时间型不扣次）。
    //
    // 「挥砍释放」老语义的硬约束在这里延续（但类名用新名，旧类名 SkillSwingLaunchRules 仍属
    // LegacyRetireR5aLintHygieneTests 黑名单）：
    //   · 双不限窗口（既不限时也不限次）非法 —— lint 红 `swing_trigger_both_unlimited`，运行时拒武装；
    //   · 载荷只放行 launch_projectile（Stop 时刻没有命中目标，其它 kind 无法就地结算）；
    //   · 武器过滤缺省 melee_only（弓弩/法杖不释放挥砍剑气）。
    // ============================================================================================

    /// <summary>挥砍触发的纯规则面（键名/枚举值/可开闸/载荷白名单；零状态）。</summary>
    public static class SkillSwingTriggerRules
    {
        /// <summary>v4 trigger 层与 v3 empower 块共用的线键名。</summary>
        public const string TriggerPointKey = "trigger_point";
        /// <summary>命中时触发（缺省；既有 empower 命中链）。</summary>
        public const string TriggerPointOnHit = "on_hit";
        /// <summary>挥砍时触发（Attack.Stop 钩子；空砍也触发也扣次）。</summary>
        public const string TriggerPointOnSwingEnd = "on_swing_end";
        /// <summary>缺省触发时机（与原旧定义向后兼容）。</summary>
        public const string DefaultTriggerPoint = TriggerPointOnHit;

        /// <summary>线值归一：空/null ⇒ 缺省 on_hit（旧定义没有该键）。</summary>
        public static string NormalizeTriggerPoint(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return TriggerPointOnHit;
            return wire.Trim();
        }

        /// <summary>是否闭集内的触发时机线值（on_hit / on_swing_end）。</summary>
        public static bool IsKnownTriggerPoint(string wire)
        {
            string w = NormalizeTriggerPoint(wire);
            return string.Equals(w, TriggerPointOnHit, StringComparison.Ordinal)
                   || string.Equals(w, TriggerPointOnSwingEnd, StringComparison.Ordinal);
        }

        /// <summary>配置上的触发时机线值（缺省 on_hit）。</summary>
        public static string TriggerPointOf(SkillDefEmpowerV3 config)
        {
            return config == null ? TriggerPointOnHit : NormalizeTriggerPoint(config.TriggerPoint);
        }

        /// <summary>该 empower 配置是不是「挥砍时」触发。</summary>
        public static bool IsSwingTrigger(SkillDefEmpowerV3 config)
        {
            return config != null
                   && string.Equals(TriggerPointOf(config), TriggerPointOnSwingEnd, StringComparison.Ordinal);
        }

        /// <summary>定义级判据（必须仍是 delivery=empower）。</summary>
        public static bool IsSwingTrigger(SkillDefV3 def)
        {
            return def != null && def.Delivery == SkillDelivery.Empower && IsSwingTrigger(def.Empower);
        }

        /// <summary>
        /// 挥砍窗口能否武装：配置无脏值，且**不是双不限**（老 swing_launch 的
        /// `swing_launch_both_unlimited` 语义延续：消了永远到期的永久窗口）。
        /// </summary>
        public static bool IsOpenable(SkillEmpowerSpec spec)
        {
            return spec.Openable && !spec.UnlimitedWindow;
        }

        // ---------------- 载荷白名单（Stop 时刻无命中目标：只放行 launch_projectile） ----------------

        /// <summary>挥砍触发放行的载荷种类（闭集，单源）。</summary>
        public static readonly IReadOnlyList<SkillPayloadKind> AllowedPayloadKinds = new[]
        {
            SkillPayloadKind.LaunchProjectile
        };

        public static bool IsPayloadKindAllowed(SkillPayloadKind kind)
        {
            for (int i = 0; i < AllowedPayloadKinds.Count; i++)
            {
                if (AllowedPayloadKinds[i] == kind) return true;
            }
            return false;
        }

        /// <summary>定义层：empower.attack_payload 是否为放行的 launch_projectile。</summary>
        public static bool HasLaunchPayload(SkillDefEmpowerV3 config)
        {
            return config != null && config.AttackPayload != null && IsPayloadKindAllowed(config.AttackPayload.Kind);
        }

        /// <summary>计划层：编译后的 attack_payload 计划里至少有一块放行 kind。</summary>
        public static bool HasLaunchPayload(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && IsPayloadKindAllowed(p.Kind)) return true;
            }
            return false;
        }

        /// <summary>合法 kind 线名清单（报错文案单源）。</summary>
        public static string AllowedPayloadKindWireList
        {
            get
            {
                var sb = new System.Text.StringBuilder(32);
                for (int i = 0; i < AllowedPayloadKinds.Count; i++)
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(SkillV2Enums.ToWire(AllowedPayloadKinds[i]));
                }
                return sb.ToString();
            }
        }
    }
}
