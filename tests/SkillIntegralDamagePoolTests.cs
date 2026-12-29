using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-22 第 2 批 · 伤害当量池统一 + 赋能窗口 10 次硬封。
    ///
    /// <para><b>伤害当量 D 口径</b>：一次施放对同一目标的总伤害 ÷「标准一击」。
    /// 瞬发 damage = scale（含根 dmg_scale）；DoT = 每跳倍率×跳数×0.9；赋能攻击载荷 = 载荷 D×触发次数×(1+弹射)；
    /// launch_projectile = scale×shots。整技能各通道合并后**只过一次**免费档：
    /// 前 <see cref="SkillIntegralRates.DamageFreeEquivalent"/> 当量免费，之后每 1.0 当量 −
    /// <see cref="SkillIntegralRates.DamageCostPerEquivalent"/> 分。</para>
    ///
    /// <para><b>赋能运行期硬封</b>：同一 empower 窗口最多携带 <see cref="SkillEmpowerRules.EmpowerBudgetCountCap"/> 次
    /// （与预算同源同一常量）——count 窗口武装时钳剩余次数；所有窗口都记 Triggered，达帽即耗尽。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralDamagePoolTests
    {
        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
        }

        private static SkillDefPayloadV3 Damage(string scale, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static SkillDefPayloadV3 Dot(string scale, string duration, string interval = "1")
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            p.Params["scale"] = scale;
            p.Params["duration"] = duration;
            p.Params["interval"] = interval;
            return p;
        }

        private static SkillDefV3 EmpowerDef(float scale, int count, int bounceCount = 0, float bounceRadius = 0f)
        {
            var def = Def();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = count,
                BounceCount = bounceCount,
                BounceRadius = bounceRadius,
                AttackPayload = Damage(scale.ToString(System.Globalization.CultureInfo.InvariantCulture))
            };
            return def;
        }

        // ============================================================================================
        // 一、常量 + 题目给的 5 个例子（逐条锁死）
        // ============================================================================================

        [Fact]
        public void Constants_AreFreeOneCostFourDotDiscountNineTenths()
        {
            Assert.Equal(1f, SkillIntegralRates.DamageFreeEquivalent, 6);
            Assert.Equal(4f, SkillIntegralRates.DamageCostPerEquivalent, 6);
            Assert.Equal(0.9f, SkillIntegralRates.DotEquivalentDiscount, 6);
            // 纯函数：1.0 以内 0 分；之后线性每 1.0 当量 4 分
            Assert.Equal(0f, SkillForgeIntegralRules.DamageEquivalentCost(0f), 6);
            Assert.Equal(0f, SkillForgeIntegralRules.DamageEquivalentCost(1f), 6);
            Assert.Equal(4f, SkillForgeIntegralRules.DamageEquivalentCost(2f), 6);
            Assert.Equal(36f, SkillForgeIntegralRules.DamageEquivalentCost(10f), 6);
        }

        [Fact]
        public void Example_InstantDamage2_IsFourPoints()
        {
            var def = Def();
            def.Payloads.Add(Damage("2.0"));
            Assert.Equal(4f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Example_DotHalfFiveTicks_IsFivePoints()
        {
            // D = 0.5 × 5 跳 × 0.9 = 2.25 ⇒ (2.25 − 1) × 4 = 5
            var def = Def();
            def.Payloads.Add(Dot("0.5", "5"));
            Assert.Equal(5f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Example_EmpowerOneTimesTen_IsThirtySixPoints()
        {
            // D = 1.0 × 10 次 = 10 ⇒ (10 − 1) × 4 = 36
            var def = EmpowerDef(1f, 10);
            Assert.Equal(36f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Example_EmpowerHalfTimesFive_IsSixPoints()
        {
            // D = 0.5 × 5 次 = 2.5 ⇒ (2.5 − 1) × 4 = 6
            var def = EmpowerDef(0.5f, 5);
            Assert.Equal(6f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Example_Damage2PlusDotHalfFiveTicks_IsThirteenPoints()
        {
            // 合并后 D = 2.0 + 2.25 = 4.25 ⇒ (4.25 − 1) × 4 = 13（只免一次免费档）
            var def = Def();
            def.Payloads.Add(Damage("2.0"));
            def.Payloads.Add(Dot("0.5", "5"));
            Assert.Equal(13f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        // ============================================================================================
        // 二、各通道折算 + 共享免费档 + 口径边界
        // ============================================================================================

        [Fact]
        public void DotAndInstantShareSingleFreeTier_NotPerChannel()
        {
            // 分开放两次计费会得到：damage 0.6 → 0 + dot D=1.08 → 0.32 ⇒ 总 0.32；
            // 合并计费：D = 1.68 ⇒ (1.68−1)×4 = 2.72 （证明只过一次免费档）。
            var def = Def();
            def.Payloads.Add(Damage("0.6"));
            def.Payloads.Add(Dot("0.4", "3"));   // 0.4×3×0.9 = 1.08
            Assert.Equal(SkillForgeIntegralRules.DamageEquivalentCost(0.6f + 1.08f),
                SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
            Assert.Equal(2.72f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void LaunchProjectile_IsScaleTimesShots_InPool()
        {
            // scale 1 × shots 4（ring）⇒ D=4 ⇒ 12；与 damage 2 合并 ⇒ D=6 ⇒ 20
            var def = Def();
            var launch = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            launch.Params["direction"] = "r";
            launch.Params["count"] = "4";
            launch.Params["scale"] = "1";
            def.Payloads.Add(launch);
            Assert.Equal(12f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);

            var both = Def();
            both.Payloads.Add(Damage("2"));
            var launch2 = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            launch2.Params["direction"] = "r";
            launch2.Params["count"] = "4";
            launch2.Params["scale"] = "1";
            both.Payloads.Add(launch2);
            Assert.Equal(20f, SkillForgeIntegralRules.Estimate(both).EffectCost, 3);
        }

        [Fact]
        public void Empower_BounceMultipliesHits_IntoPool()
        {
            // 载荷 0.5 × 触发 2 × (1+弹射 1) = 2.0 当量 ⇒ (2−1)×4 = 4
            var def = EmpowerDef(0.5f, 2, bounceCount: 1, bounceRadius: 8f);
            Assert.Equal(4f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Empower_CountAboveCap_IsClampedByBudgetTriggerCount()
        {
            // 写了 20 次：预算单源 BudgetTriggerCount 已钳 10 ⇒ D = 1×10 = 10 ⇒ 36（不是 20 次 76）
            var def = EmpowerDef(1f, 20);
            Assert.Equal(36f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
            Assert.Equal(SkillEmpowerRules.EmpowerBudgetCountCap, SkillEmpowerRules.BudgetTriggerCount(def.Empower));
        }

        [Fact]
        public void DamageExtras_StayOutOfEquivalentPool()
        {
            // 削韧 2（=2 分）不并入当量：damage 0.5 在免费档内（0）+ 削韧 2 = 2
            var def = Def();
            def.Payloads.Add(Damage("0.5", "stagger", "2"));
            Assert.Equal(2f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void ProjectileDelivery_AppliesStrengthFactorToPool()
        {
            // 投送强度系数仍乘效果块总耗分：scale 2 ⇒ 4 × 0.8 = 3.2（与旧口径对纯瞬发投射物逐位一致）
            var projectile = Def();
            projectile.Delivery = SkillDelivery.Projectile;
            projectile.Payloads.Add(Damage("2"));
            var instant = Def();
            instant.Payloads.Add(Damage("2"));
            Assert.Equal(SkillForgeIntegralRules.Estimate(instant).EffectCost * SkillIntegralRates.ProjectileStrengthFactor,
                SkillForgeIntegralRules.Estimate(projectile).EffectCost, 3);
            Assert.Equal(3.2f, SkillForgeIntegralRules.Estimate(projectile).EffectCost, 3);
        }

        [Fact]
        public void DebuffDot_StaysLegacyPayloadCost_NotInPool()
        {
            // 非伤害块 apply_debuff:stat=dot 仍走原 PayloadCost：总倍率 2×3=6 × 4 = 24（九折/免费档都不参与）
            var def = Def();
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = "dot";
            p.Params["scale"] = "2";
            p.Params["duration"] = "6";
            p.Params["interval"] = "2";
            def.Payloads.Add(p);
            Assert.Equal(24f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void FinisherWindow_PeakDeltaJoinsPool_ThresholdStaysFixed()
        {
            // damage 1.0 + 窗口倍率 2（峰值当量增量 = base 1 × (2−1) = 1）⇒ D = 2 ⇒ 4；阈值 0.1 ⇒ 2 ⇒ 合计 6
            var def = Def();
            def.Payloads.Add(Damage("1"));
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true, Execute = true, HpThreshold = 0.1f, Multiplier = 2f,
                Trigger = SkillFinisherTrigger.LowHp, Cost = SkillFinisherRules.ExecuteMinCost
            };
            Assert.Equal(6f, SkillForgeIntegralRules.Estimate(def).EffectCost, 3);
        }

        // ============================================================================================
        // 三、赋能运行期 10 次硬封（Core 规则真值表）
        // ============================================================================================

        private static SkillDefV3 PlanSource()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_CAP_PLAN",
                WuhunId = "W01",
                School = "强攻",
                Name = "硬封夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static SkillPrimitivePlan Compile()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(PlanSource(), out plan, out error), "夹具计划编译失败：" + error);
            return plan;
        }

        [Fact]
        public void Runtime_TimeOnlyWindow_StopsCarryingAfterTenTriggers()
        {
            const int owner = 96101;
            const string id = "CUST_CAP_TIME";
            var config = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Time, WindowTime = 30f, Repeat = SkillDefRepeatMode.Refresh };
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);
            Assert.True(SkillEmpowerRuntime.Arm(owner, id, 1, config, Compile(), filter, 10f));
            try
            {
                for (int i = 0; i < SkillEmpowerRules.EmpowerBudgetCountCap; i++)
                {
                    SkillEmpowerState used;
                    Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 10.1f + i * 0.01f, out used),
                        "第 " + (i + 1) + " 次应可携带");
                    Assert.Equal(i, used.Triggered);
                }
                SkillEmpowerState after;
                Assert.False(SkillEmpowerRuntime.TryConsume(owner, id, 20f, out after));   // 第 11 次不再携带
                SkillEmpowerState peek;
                Assert.False(SkillEmpowerRuntime.TryPeek(owner, id, 20f, out peek));      // 达帽即回收
            }
            finally
            {
                SkillEmpowerRuntime.ClearOwner(owner);
            }
        }

        [Fact]
        public void Runtime_CountWindow_TwentyConfigured_StillOnlyTenCarries()
        {
            const int owner = 96102;
            const string id = "CUST_CAP_COUNT";
            var config = new SkillDefEmpowerV3 { WindowType = SkillDefWindowType.Count, WindowCount = 20, Repeat = SkillDefRepeatMode.Refresh };
            var filter = new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);
            Assert.True(SkillEmpowerRuntime.Arm(owner, id, 1, config, Compile(), filter, 10f));
            try
            {
                SkillEmpowerState peek;
                Assert.True(SkillEmpowerRuntime.TryPeek(owner, id, 10f, out peek));
                Assert.Equal(10, peek.Remaining);   // 武装时即钳到 10
                for (int i = 0; i < SkillEmpowerRules.EmpowerBudgetCountCap; i++)
                {
                    SkillEmpowerState used;
                    Assert.True(SkillEmpowerRuntime.TryConsume(owner, id, 10f, out used));
                    Assert.Equal(i < SkillEmpowerRules.EmpowerBudgetCountCap - 1,
                        !SkillEmpowerRules.IsFinalCountConsume(used));
                }
                SkillEmpowerState after;
                Assert.False(SkillEmpowerRuntime.TryConsume(owner, id, 10f, out after));
            }
            finally
            {
                SkillEmpowerRuntime.ClearOwner(owner);
            }
        }

        [Fact]
        public void Rules_CountWindow_TenCarriesThenExhausted_LastIsFinalCountConsume()
        {
            var spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 20, Repeat = SkillDefRepeatMode.Refresh
            });
            SkillEmpowerState s = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 0f, "CUST_CAP_RULE", 1, SkillDefWeaponFilter.Any, Compile());
            Assert.Equal(SkillEmpowerRules.EmpowerBudgetCountCap, s.Remaining);
            Assert.Equal(s.Remaining, SkillEmpowerRules.BudgetTriggerCount(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count, WindowCount = 20
            }));

            for (int i = 0; i < SkillEmpowerRules.EmpowerBudgetCountCap; i++)
            {
                SkillEmpowerState next;
                Assert.True(SkillEmpowerRules.Consume(s, 1f, out next));
                if (i == SkillEmpowerRules.EmpowerBudgetCountCap - 1)
                {
                    Assert.True(SkillEmpowerRules.IsFinalCountConsume(s));   // 扣前 Remaining=1 ⇒ 耗尽写 CD 点
                }
                else
                {
                    Assert.False(SkillEmpowerRules.IsFinalCountConsume(s));
                }
                Assert.Equal(i + 1, next.Triggered);
                s = next;
            }
            Assert.False(SkillEmpowerRules.IsActive(s, 1f));
            SkillEmpowerState exhausted;
            Assert.False(SkillEmpowerRules.Consume(s, 1f, out exhausted));
        }

        [Fact]
        public void SourceLock_BothRuntimeLedgers_GoThroughSkillEmpowerRulesConsume()
        {
            // 宿主侧不能绕开统一扣次点：命中账本与挥砍触发账本都只调 SkillEmpowerRules.Consume。
            string runtime = ReadSource("src/Core", "SkillEmpowerRuntime.cs");
            string swing = ReadSource("src/Core", "SkillSwingTriggerRuntime.cs");
            string rules = ReadSource("src/Core", "SkillEmpowerRules.cs");
            Assert.Contains("SkillEmpowerRules.Consume(stored, now, out next)", runtime);
            Assert.Contains("SkillEmpowerRules.Consume(stored, now, out next)", swing);
            Assert.Contains("if (state.Triggered >= EmpowerBudgetCountCap) return false;", rules);
            Assert.Contains("remaining = EffectiveWindowCount(spec.WindowCount);", rules);
            Assert.Equal(1, CountOf(rules, "state.Triggered + 1"));
        }

        private static string ReadSource(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }
    }
}
