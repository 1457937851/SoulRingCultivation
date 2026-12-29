using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S5b（2026-12-17）：工坊 `trigger.trigger_point` 接活 —— 「命中时 on_hit」/「挥砍时 on_swing_end」。
    ///
    /// 锁四层：
    ///   ① 写侧/线契约：默认 on_hit 不写键（旧定义逐字节兼容）；on_swing_end 往返；非法值硬拒；
    ///      工坊写读 + 编译 + 逆分解不丢 trigger_point；
    ///   ② 挥砍窗口语义（纯规则 + 账本）：次数/either 型 Attack.Stop 扣次（空砍也扣也发）、纯时间型不扣次；
    ///      窗口到期/次数耗尽停发；双不限/非 launch 载荷/非 on_swing_end 拒武装；与 empower 命中账本互不可见；
    ///   ③ lint：双不限红（on_swing_end 专属）/ 非 launch 载荷红 / 非法枚举红；on_hit 仍走旧黄；
    ///   ④ 源码锁 + 负锁：Attack.Stop 钩子只吃挥砍账本；HUD 徽章；runner 只按 on_swing_end 分流；
    ///      DeliveryNames 仍 9、无 dd_swinglaunch、18 个 swing 文案键仍封存、R5a 旧类名仍禁、数据红线/指纹不变。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillSwingTriggerTests : IDisposable
    {
        public void Dispose()
        {
            SkillSwingTriggerRuntime.ClearAll();
            SkillEmpowerRuntime.ClearAll();
            SkillEmpowerPayloadRegistry.Clear();
        }

        // ============================================================================================
        // ① 触发时机线契约（默认 on_hit / 往返 / 非法值 / 写侧保存→编译→逆分解）
        // ============================================================================================

        [Fact]
        public void TriggerPoint_DefaultIsOnHit_AndOldDefinitionsSerializeWithoutKey()
        {
            var def = MakeDef("CUST_SW5B_DEF", SkillDefWindowType.Count, 3, onSwingEnd: false);
            Assert.Equal("on_hit", SkillSwingTriggerRules.TriggerPointOf(def.Empower));
            Assert.False(SkillSwingTriggerRules.IsSwingTrigger(def));
            string json = SkillDefV3Json.Serialize(def);
            Assert.DoesNotContain("trigger_point", json, StringComparison.Ordinal);
            // 缺键读取 = 缺省 on_hit（旧定义安全）
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal("", back.Empower.TriggerPoint ?? "");
            Assert.Equal("on_hit", SkillSwingTriggerRules.TriggerPointOf(back.Empower));
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void Json_OnSwingEnd_RoundTrips_AndRejectsUnknownValue()
        {
            var def = MakeDef("CUST_SW5B_JSON", SkillDefWindowType.Time, 5, onSwingEnd: true);
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"trigger_point\":\"on_swing_end\"", json, StringComparison.Ordinal);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal("on_swing_end", back.Empower.TriggerPoint);
            Assert.True(SkillSwingTriggerRules.IsSwingTrigger(back));
            Assert.Equal(json, SkillDefV3Json.Serialize(back));

            string bad = json.Replace("on_swing_end", "on_cast", StringComparison.Ordinal);
            SkillDefV3 ignored;
            Assert.False(SkillDefV3Json.TryDeserialize(bad, out ignored, out error));
            Assert.Contains("trigger_point", error);
        }

        [Fact]
        public void ForgeWriteSide_TriggerPoint_WriteRead_Compile_AndDecomposeKeepsIt()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_SW5B_WRITE",
                WuhunId = "W01",
                School = "强攻",
                Name = "挥砍写法夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Count,
                    WindowCount = 3,
                    Repeat = SkillDefRepeatMode.Refresh
                }
            };
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1.5";
            dmg.Params["type"] = "slash";
            def.Payloads.Add(dmg);

            // 工坊写侧：触发时机选「挥砍时」+ 投送选投射物（逆合成 launch_projectile）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", "on_swing_end"));
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);

            string tp;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", out tp));
            Assert.Equal("on_swing_end", tp);
            Assert.True(ForgePanelLayerNav.IsEmpowerLaunchCarrier(def));

            // 保存 → 线序列化 → 反序列化 → 编译：编译后的 Extras 仍带 trigger_point
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"trigger_point\":\"on_swing_end\"", json, StringComparison.Ordinal);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            SkillPrimitivePlan plan;
            Assert.True(SkillDefV3Downcast.TryCompile(back, out plan, out error), error);
            Assert.NotNull(plan.Extras);
            Assert.NotNull(plan.Extras.Empower);
            Assert.Equal("on_swing_end", plan.Extras.Empower.TriggerPoint);

            // 逆分解回 instant：damage 块回来，trigger_point 不被逆分解抹掉（触发时机独立于载体）
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(back, "instant"));
            Assert.Null(back.Empower.AttackPayload);
            Assert.Single(back.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, back.Payloads[0].Kind);
            Assert.Equal("on_swing_end", back.Empower.TriggerPoint);
            Assert.Equal("on_swing_end", ReadForge(back, "trigger_point"));
        }

        [Fact]
        public void ForgeWriteSide_InvalidTriggerPoint_IsRejected()
        {
            var def = MakeDef("CUST_SW5B_BAD", SkillDefWindowType.Count, 3, onSwingEnd: false);
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTrigger, "trigger_point", "on_cast"));
            Assert.Equal("on_hit", SkillSwingTriggerRules.TriggerPointOf(def.Empower));
        }

        [Fact]
        public void Adapter_V4OnSwingEnd_ReachesV3_AndDefaultStaysKeyless()
        {
            ForgeJsonValue shipped = ShippedRow("W01_A01a");
            SkillDefV3 plain;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(shipped.Clone(), out plain, out error), error);
            Assert.Same("", plain.Empower.TriggerPoint ?? "");
            Assert.DoesNotContain("trigger_point", SkillDefV3Json.Serialize(plain), StringComparison.Ordinal);

            ForgeJsonValue swingNode = shipped.Clone();
            swingNode.Member("trigger").SetString("trigger_point", "on_swing_end");
            SkillDefV3 swing;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(swingNode, out swing, out error), error);
            Assert.Equal("on_swing_end", swing.Empower.TriggerPoint);
            SkillPrimitivePlan plan;
            Assert.True(SkillDefV3Downcast.TryCompile(swing, out plan, out error), error);
            Assert.Equal("on_swing_end", plan.Extras.Empower.TriggerPoint);
        }

        // ============================================================================================
        // ② 挥砍窗口语义（空砍也触发也扣次 / 纯时间不扣 / either 先到期 / 双不限拒武装 / 账本隔离）
        // ============================================================================================

        [Fact]
        public void SwingTrigger_CountWindow_EmptySwingsConsumeAndEmit_ThenStop()
        {
            const int owner = 9501;
            var def = MakeDef("CUST_SW5B_COUNT", SkillDefWindowType.Count, 2, onSwingEnd: true);
            SkillPrimitivePlan payloadPlan = RegisterPayload(def);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 10f));

            var launches = new List<SkillEmpowerState>();
            // 每一刀 Attack.Stop 都算一次（与是否命中无关）：第 1 刀、第 2 刀各发一道并扣次
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 11f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 12f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 13f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(0, SkillSwingTriggerRuntime.Count);

            // HUD 徽章与账本同源（BadgeText 单源）
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, "CUST_SW5B_BADGE", 2, def.Empower, payloadPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 20f));
            SkillEmpowerState st;
            Assert.True(SkillSwingTriggerRuntime.TryPeek(owner, "CUST_SW5B_BADGE", 20.5f, out st));
            Assert.Equal("×2", SkillEmpowerRules.BadgeText(st, 20.5f));
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 21f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.True(SkillSwingTriggerRuntime.TryPeek(owner, "CUST_SW5B_BADGE", 21.5f, out st));
            Assert.Equal("×1", SkillEmpowerRules.BadgeText(st, 21.5f));
        }

        [Fact]
        public void SwingTrigger_PureTimeWindow_DoesNotConsumeCount_AndStopsAtExpiry()
        {
            const int owner = 9502;
            var def = MakeDef("CUST_SW5B_TIME", SkillDefWindowType.Time, 0, onSwingEnd: true);
            def.Empower.WindowTime = 5f;
            def.Empower.WindowCount = 0;
            SkillPrimitivePlan payloadPlan = RegisterPayload(def);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 100f));

            var launches = new List<SkillEmpowerState>();
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 100.5f + i * 0.5f, SkillEmpowerRules.WeaponSkillSwords, launches));
                Assert.False(launches[0].CountLimited);   // 纯时间窗次数不扣（仍是不限）
            }
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 105.1f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(0, SkillSwingTriggerRuntime.Count);
        }

        [Fact]
        public void SwingTrigger_EitherWindow_WhicheverExpiresFirstStops()
        {
            const int owner = 9503;
            var def = MakeDef("CUST_SW5B_EITHER", SkillDefWindowType.Either, 2, onSwingEnd: true);
            def.Empower.WindowTime = 5f;
            SkillPrimitivePlan payloadPlan = RegisterPayload(def);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 200f));

            var launches = new List<SkillEmpowerState>();
            // 次数先到：2 次后停
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 200.5f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 201f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 201.5f, SkillEmpowerRules.WeaponSkillSwords, launches));

            // 时间先到：T=2 N=5 ⇒ 2s 后停（即使次数还剩）
            var timeFirst = MakeDef("CUST_SW5B_EITHER2", SkillDefWindowType.Either, 5, onSwingEnd: true);
            timeFirst.Empower.WindowTime = 2f;
            SkillPrimitivePlan payloadPlan2 = RegisterPayload(timeFirst);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, timeFirst.SkillId, 2, timeFirst.Empower, payloadPlan2,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 300f));
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 300.5f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 302.1f, SkillEmpowerRules.WeaponSkillSwords, launches));
        }

        [Fact]
        public void SwingTrigger_WeaponFilter_DefaultsMeleeOnly_AndBowIsRejected()
        {
            const int owner = 9504;
            var def = MakeDef("CUST_SW5B_WEAPON", SkillDefWindowType.Count, 2, onSwingEnd: true);
            SkillPrimitivePlan payloadPlan = RegisterPayload(def);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 0f));
            var launches = new List<SkillEmpowerState>();
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 1f, SkillEmpowerRules.WeaponSkillBows, launches));
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 2f, SkillEmpowerRules.WeaponSkillSwords, launches));
        }

        [Fact]
        public void SwingTrigger_ArmRejects_BothUnlimited_OnHit_NoLaunchPayload_AndKeepsLedgersIsolated()
        {
            const int owner = 9505;
            var both = MakeDef("CUST_SW5B_BOTH", SkillDefWindowType.Either, 0, onSwingEnd: true);
            both.Empower.WindowTime = 0f;
            SkillPrimitivePlan plan = RegisterPayload(both);
            Assert.False(SkillSwingTriggerRules.IsOpenable(SkillEmpowerRules.Resolve(both.Empower)));
            Assert.False(SkillSwingTriggerRuntime.Arm(owner, both.SkillId, 1, both.Empower, plan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 0f));

            // on_hit 配置不得打进挥砍账本
            var hit = MakeDef("CUST_SW5B_ONHIT", SkillDefWindowType.Count, 3, onSwingEnd: false);
            SkillPrimitivePlan hitPlan = RegisterPayload(hit);
            Assert.False(SkillSwingTriggerRuntime.Arm(owner, hit.SkillId, 1, hit.Empower, hitPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 0f));

            // 载荷不是 launch_projectile 不得武装
            var bad = MakeDef("CUST_SW5B_BADPL", SkillDefWindowType.Count, 3, onSwingEnd: true);
            bad.Empower.AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            Assert.False(SkillSwingTriggerRuntime.Arm(owner, bad.SkillId, 1, bad.Empower, hitPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 0f));
            Assert.Equal(0, SkillSwingTriggerRuntime.Count);

            // 账本隔离：挥砍窗口只进挥砍账本 ⇒ 命中钩子快照看不见它（反之亦然）
            var swing = MakeDef("CUST_SW5B_ISO", SkillDefWindowType.Count, 2, onSwingEnd: true);
            SkillPrimitivePlan swingPlan = RegisterPayload(swing);
            Assert.True(SkillSwingTriggerRuntime.Arm(owner, swing.SkillId, 1, swing.Empower, swingPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 10f));
            var carry = new List<SkillEmpowerState>();
            Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(owner, 11f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
            var launches = new List<SkillEmpowerState>();
            Assert.Equal(1, SkillSwingTriggerRuntime.CollectStopLaunches(owner, 11f, SkillEmpowerRules.WeaponSkillSwords, launches));

            // 反向：命中赋能账本条目不会被挥砍钩子看到（换 owner，避免上面那条挥砍窗口在窗）
            const int owner2 = 9506;
            var onHit = MakeDef("CUST_SW5B_ISO2", SkillDefWindowType.Count, 2, onSwingEnd: false);
            SkillPrimitivePlan onHitPlan = RegisterPayload(onHit);
            Assert.True(SkillEmpowerRuntime.Arm(owner2, onHit.SkillId, 2, onHit.Empower, onHitPlan,
                (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly, 20f));
            Assert.Equal(0, SkillSwingTriggerRuntime.CollectStopLaunches(owner2, 21f, SkillEmpowerRules.WeaponSkillSwords, launches));
            Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(owner2, 21f, SkillEmpowerRules.WeaponSkillSwords, 0, carry));
        }

        // ============================================================================================
        // ③ lint：双不限红（挥砍专属）/ 非 launch 载荷红 / 非法枚举红；on_hit 仍走旧黄
        // ============================================================================================

        [Fact]
        public void Lint_SwingTrigger_BothUnlimited_IsRed_OnHitStaysYellow()
        {
            var swing = MakeDef("CUST_SW5B_LINT_BOTH", SkillDefWindowType.Either, 0, onSwingEnd: true);
            swing.Empower.WindowTime = 0f;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(swing);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSwingTriggerBothUnlimited
                                                && i.Severity == SkillDefLintSeverity.Red);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YEmpowerUnlimitedWindow);

            var onHit = MakeDef("CUST_SW5B_LINT_BOTH_HIT", SkillDefWindowType.Either, 0, onSwingEnd: false);
            onHit.Empower.WindowTime = 0f;
            SkillDefLintReport hitReport = SkillDefV3Lint.LintSingle(onHit);
            Assert.Contains(hitReport.Issues, i => i.Code == SkillDefV3Lint.YEmpowerUnlimitedWindow
                                                   && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.DoesNotContain(hitReport.Issues, i => i.Code == SkillDefV3Lint.RSwingTriggerBothUnlimited);
        }

        [Fact]
        public void Lint_SwingTrigger_RequiresLaunchPayload_AndValidEnum()
        {
            var badPayload = MakeDef("CUST_SW5B_LINT_PL", SkillDefWindowType.Count, 3, onSwingEnd: true);
            badPayload.Empower.AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(badPayload);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RSwingTriggerRequiresLaunchPayload
                                                && i.Severity == SkillDefLintSeverity.Red);

            var badEnum = MakeDef("CUST_SW5B_LINT_ENUM", SkillDefWindowType.Count, 3, onSwingEnd: true);
            badEnum.Empower.TriggerPoint = "on_cast";
            SkillDefLintReport enumReport = SkillDefV3Lint.LintSingle(badEnum);
            Assert.Contains(enumReport.Issues, i => i.Code == SkillDefV3Lint.REnumInvalid
                                                    && i.Field == "empower.trigger_point"
                                                    && i.Severity == SkillDefLintSeverity.Red);
        }

        // ============================================================================================
        // ④ 源码锁 + 负锁
        // ============================================================================================

        [Fact]
        public void SourceLock_AttackStopHook_OnlyConsumesSwingLedger_AndIsWired()
        {
            string hook = ReadSource("src", "SkillSwingTriggerPatches.cs");
            Assert.Contains("[HarmonyPatch(typeof(Attack), \"Stop\")]", hook);
            Assert.Contains("SkillSwingTriggerRuntime.Count == 0", hook);
            Assert.Contains("SkillSwingTriggerRuntime.CollectStopLaunches(", hook);
            Assert.Contains("if (!__state.WasInAttack) return;", hook);
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(", hook);
            Assert.Contains("AttackInstance = attack", hook);
            Assert.DoesNotContain("SkillEmpowerRuntime.", hook);
            Assert.DoesNotContain("catch (", hook);

            string runner = ReadSource("src", "SkillPrimitiveRunner.cs");
            Assert.Contains("if (SkillSwingTriggerRules.IsSwingTrigger(empowerConfig))", runner);
            Assert.Contains("SkillSwingTriggerRuntime.Arm(", runner);
            Assert.Contains("SkillEmpowerRuntime.Arm(", runner);
            Assert.Contains("SkillSwingTriggerRuntime.ClearAll();", runner);
            Assert.Contains("PatchSwingTriggerStop.ResetOnExitWorld();", runner);

            string launch = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.Contains("ctx.AttackInstance != null", launch);
            Assert.Contains("MeleeActionTracker.TryReadInstance(", launch);

            string hud = ReadSource("src", "DouluoHud.cs");
            Assert.Contains("SkillSwingTriggerRuntime.Count > 0", hud);
            Assert.Contains("SkillSwingTriggerRuntime.TryPeek(", hud);
            Assert.Contains("SkillEmpowerRules.BadgeText(swingState, now)", hud);

            string map = ReadSource("src", "Core", "ForgePanelLayerMap.cs");
            Assert.Contains("EmpowerTriggerPoint", map);
            Assert.Contains("ForgeV3Slot.EmpowerTriggerPoint, SkillSwingTriggerRules.TriggerPointKey", map);

            string nav = ReadSource("src", "Core", "ForgePanelLayerNav.cs");
            Assert.DoesNotContain("\"trigger_point\"", nav.Substring(
                nav.IndexOf("NoSlotFields = new[]", StringComparison.Ordinal),
                nav.IndexOf("};", nav.IndexOf("NoSlotFields = new[]", StringComparison.Ordinal)) - nav.IndexOf("NoSlotFields = new[]", StringComparison.Ordinal)));

            // meta 表原有 trigger_point 行：默认 on_hit / 两值 on_hit + on_swing_end / visible when kind=empower
            ForgeFieldMeta meta = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTrigger)
                .First(m => m.Field == "trigger_point");
            Assert.Equal("on_hit", meta.Default);
            Assert.Equal("kind = empower", meta.VisibleWhen);
            Assert.Contains(meta.EnumValues, o => o.Wire == "on_hit");
            Assert.Contains(meta.EnumValues, o => o.Wire == "on_swing_end");
        }

        [Fact]
        public void NegativeLock_SwingLaunchDeliveryRemainsSealed_AndOldNamesStayGone()
        {
            Assert.Equal(9, SkillV2Enums.DeliveryNames.Count);
            Assert.DoesNotContain("swing_launch", SkillV2Enums.DeliveryNames);
            Assert.Equal(9, Enum.GetValues(typeof(SkillDelivery)).Length);

            string console = ReadSource("src", "ConsoleCommands.cs");
            Assert.DoesNotContain("dd_swinglaunch", console);
            Assert.DoesNotContain("dd_attackfact", console);

            string loc = ReadSource("src", "Core", "Localization.cs");
            Assert.DoesNotContain("forge_swing_launch_", loc);

            string regression = ReadSource("dev", "regression.ps1");
            int at = regression.IndexOf("foreach ($deadCmd in @(", StringComparison.Ordinal);
            int end = regression.IndexOf(")) {", at, StringComparison.Ordinal);
            Assert.True(at > 0 && end > at);
            Assert.Equal(15, CountOccurrences(regression.Substring(at, end - at), "'dd_"));

            Assembly asm = typeof(SkillV2Enums).Assembly;
            Assert.Null(asm.GetType("DouluoDalu.SkillSwingLaunchRules", false));
            Assert.Null(asm.GetType("DouluoDalu.SkillSwingLaunchRuntime", false));
            Assert.Null(asm.GetType("DouluoDalu.SkillSwingLaunchPatches", false));
            Assert.NotNull(asm.GetType("DouluoDalu.SkillSwingTriggerRules", false));
            Assert.NotNull(asm.GetType("DouluoDalu.SkillSwingTriggerRuntime", false));
            // PatchSwingTriggerStop 在插件程序集（tests 不引用插件）⇒ 由上面 SourceLock 源码锁覆盖
        }

        [Fact]
        public void DataRedlines_AndFingerprint_Unchanged()
        {
            // [规格同步 · 2026-12-29 wuhun.csv 删三列] 用户拍板删除写了但没实装的 tri_speed/tri_atkspd/tri_armor（14 列 → 11 列）
            AssertMd5("data/wuhun.csv", "f4978520169fdd988985970b8d7177e8");
            AssertMd5("data/active_skill_defs.csv", "4039f8f5a08e284b00e1c58e97a20c6d");
            AssertMd5("data/passive_skill_defs.csv", "204b94b46ac7ef1d9cc6a97e71d48f16");
            // [规格同步 · 2026-12-22 预设按形状重配] 全主动 vfx_preset 重配 ⇒ 5c8e8faf… → eada3ecc…（被动 504 行未动）。
            // [规格同步 · 2026-12-25 表现表描述同步批] 17 条 v4-only 表现行 effect_text 按 v4 新 display_desc 对齐 ⇒ 2daa154e… → 66cc8fb0…。
            AssertMd5("data/skill_presentation.csv", "0885ab792d75e4f8861fcfc9551b2fa3");
            // D21 生命诀 B（F9，尘批准）：v4 4 条 persistent_zone.duration 0→10 ⇒ v4 字节 a59a481f… → 420af28711c3426cec02932b875043bf
            // D22/F10（万剑归宗蓄力齐放）：v4 2 条 projectile 加 charge_release=true + W01_A02a display_desc 回写
            // ⇒ v4 字节 420af287… → 5946ad5ca4ca1359caa3af0810cd0df4
            // 区域跟随恢复批（zone-follow）：v4 10 条 zone 加 follow_caster="1" + 3 条 auto display_desc 回写
            // ⇒ v4 字节 5946ad5c… → cd36b6aa12f77f9e293aa0a686471d39
            // 荆棘领域改开关型（2026-12-21）：v4 W12_A09a instant→persistent_zone + toggle_origin=1 + timing
            // ⇒ v4 字节 cd36b6aa… → 079f3250ffced450eba0915a340aa02a
            // 区域半径对齐 + 跟随施法者（2026-12-21）：v4 W12_A09a / W16_A08a zone 加 radius=8 + follow_caster="1"
            // ⇒ v4 字节 079f3250… → 3695d3da8f8039d7f0ca287faf9695c8
            // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v4 W12_A09a target_params.radius 10→8 + 两条 desc 补句
            // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v4 W12_A09a target_params.radius 10→8 + 两条 desc 补句
            // ⇒ v4 字节 3695d3da… → 64495a7e8a701b613ea2ef6e2d22e42c
            // 赋能描述模板按 window_type 分支（2026-12-22）：v4 87 条 auto 赋能行 display_desc 回写新句式
            // ⇒ v4 字节 64495a7e… → 6505b1d67c3bbe1dc86c0d2bbbb1f4bd
            // 自动描述四条登记不修项（2026-12-22）：冲撞措辞/光环半径去重/毒刃 dot 倍率/缺省武器门 ⇒ 5 条 auto 行 display_desc 变
            // ⇒ v4 字节 6505b1d6… → 07c5a637f1f52f1a66ce2de2540f0f8b
            // [规格同步 · 2026-12-22 位移距离全翻倍] 17 条 dash_move distance ×2 + 14 条 desc 距离数字回写
            // ⇒ v4 字节 07c5a637… → 6d5a19690365a929c48d5a91195561c8
            // [规格同步 · 2026-12-22 负分调值] 55 条负分内置技调值 + 44 条 auto 描述回写
            // ⇒ v4 字节 6d5a1969… → **f33c22209a344003c2121765b0ed0369**
            // [规格同步 · 2026-12-22 影袭描述对齐] v4 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
            // ⇒ v4 字节 f33c2220… → **9185b14b1133836326c25ac40f4823d7**
            // B19（2026-12-23）手写数字滞后修复：v4 44 条手写 display_desc 回写 ⇒ v4 字节 9185b14b… → **ab392321b0ac401d1ad6a14cdae6da7c**
            // B24（2026-12-26）：damage_taken_pct 自动描述「受伤增幅」→「减伤」（39 条 auto display_desc 回写，v4 同批重生）
            // ⇒ v4 字节 ab392321… → **a21ac85550bd453a8ff24ffc4da26cc0**
            // [规格同步 · 2026-12-24 槽位重排] v4 282 条 slot 改 + 剑心诀 2 条 30→27 秒 + W01_A08b 描述重生成
            // ⇒ v4 字节 a21ac855… → **b58965ee0a5c7fecf4644edaae639c43**
            // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] ⇒ v4 字节 b58965ee… → **9d653ba6c30fe2d9a7652639a57e3e4a**
            // [规格同步 · 2026-12-25 组合拳批] v4 字节 9d653ba6… → **0491d0157b6fe5d9a26f5ba66b6a8a46**
            // [规格同步 · 2026-12-25 W22_P07a 差异化] v4 1 条被动换属性 hp_regen→stamina_regen ＋ desc 变
            // ⇒ v4 字节 0491d015… → **cf52122b67dcd306b4c2e7c83af5dd84**
            // [规格同步 · 2026-12-25 条件型被动扩充批] v4 新增 480 条 v4-only 条件被动 + 9 处旧同档同键修补
            // ⇒ v4 md5 cf52122b… → **a19e7eb9fbacbaf878387ddca9e1ffda**
            // [规格同步 · 2026-12-26 击杀节奏重设] v4 507 条主动 cd/cost_spirit 回填 + damage scale 重设 ⇒ 6eaa89a9… → 68997649…
            AssertMd5("data/skill_baseline_v4.json", "8da4e6d113695cf96b633d61cfabaa26");
            // D21 生命诀 B（F9，尘批准）：v3 源 4 条 toggle.max_duration 0→10 ⇒ 源字节 faeb91be… → ff94664348cb71a035676cdb537ea609
            // D22/F10：v3 源 2 条加 charge_release="1" + W01 描述回写 ⇒ 84d4f7cbc8a5144bfa379156b9a55473
            // 区域跟随恢复批（zone-follow）：v3 源 10 条加 follow_caster="1" + 3 条 desc 回写 ⇒ cd36b6aa… 无关；v3 字节 → 9b102667…
            // 荆棘领域改开关型（2026-12-21）：v3 源 W12_A09a 加 toggle 块 + desc 尾句改开关说法
            // ⇒ v3 字节 9b102667… → 010793174d5be38e9faf948347052394
            // 区域半径对齐 + 跟随施法者（2026-12-21）：v3 源 W12_A09a / W16_A08a delivery_params 加 radius="8" + follow_caster="1"
            // ⇒ v3 字节 01079317… → 7ce2ee61c5e316b718d4aca66114a9f4
            // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v3 源 W12_A09a target_params.radius 10→8 + 两条 desc 补句
            // ⇒ v3 字节 7ce2ee61… → c53986e54241a746d4dd866438b2eeb8
            // 赋能描述模板按 window_type 分支（2026-12-22）：v3 源 87 条 auto 赋能行 display_desc 同步回写
            // ⇒ v3 字节 c53986e5… → c681cd2549309420abde160760c526b1
            // 自动描述四条登记不修项（2026-12-22）：冲撞措辞/光环半径去重/毒刃 dot 倍率/缺省武器门 ⇒ 5 条 auto 行 display_desc 变
            // ⇒ v3 字节 c681cd25… → b1265b01e2c56c26df411dd135750bc7
            // [规格同步 · 2026-12-22 位移距离全翻倍] v3 源 17 条 dash_move distance ×2 + 14 条 desc 距离数字回写
            // ⇒ v3 字节 b1265b01… → 26e4bf4bfdd6aa867d3b63c038b4d50b
            // [规格同步 · 2026-12-22 负分调值] v3 源 55 条调值 + 44 条 auto 描述回写
            // ⇒ v3 字节 26e4bf4b… → **b8cd7f2e77e3ce0f5e22b2473a4dbb16**
            // [规格同步 · 2026-12-22 影袭描述对齐] v3 源 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
            // ⇒ v3 字节 b8cd7f2e… → **3a1ddeb564a9265f2588f8f59d4a1eb5**
            // B19：v3 源同批 44 条手写 display_desc 回写 ⇒ v3 字节 3a1ddeb5… → **f177af84d7ca168a1a8a5a00b780f48c**
            // B24：v3 源 39 条 auto display_desc「受伤增幅」→「减伤」⇒ v3 字节 f177af84… → **61239307eb27a52ac1a84398a62692b7**
            // [规格同步 · 2026-12-24 槽位重排] v3 源同上 ⇒ v3 字节 61239307… → **892593ccb2e2f22be8eec59aea264df4**
            // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] ⇒ v3 字节 892593cc… → **76cf2c3aaa48fad785b309756d7bc8fa**
            // [规格同步 · 2026-12-25 组合拳批] v3 源字节 76cf2c3a… → **2b6ace52d2f02899d234fc3dd127b4e2**
            // [规格同步 · 2026-12-25 W22_P07a 差异化] v3 源 W22_P07a hp_regen 9.902 → stamina_regen 10.593 ＋ desc 回写
            // ⇒ v3 源字节 2b6ace52… → **d96d64fe8399e6b1c5355abb02c95d14**（冻结件 da5f5dc8… 仍未动）
            // [规格同步 · 2026-12-25 条件型被动扩充批] v3 源追加 480 条新被动 + 9 处旧同档同键修补
            // ⇒ v3 源字节 d96d64fe… → **fb21b1b184343caedfde18e918340357**（冻结件 da5f5dc8… 仍未动）
            // [规格同步 · 2026-12-26 击杀节奏重设] v3 源 507 条主动 cd/cost_spirit 回填 + scale 重设 ⇒ 9e31e90e… → 2a8bae96…
            AssertMd5("dev/migration/skill_baseline_v3.json", "eeb052549aef1ebba53a124d75db654e");
            AssertMd5("dev/migration/golden/skill_baseline_v3_frozen.json", "da5f5dc88985ea7c4e9075583bc07152");
            AssertMd5("dev/baselines/catch_baseline.json", "5628e0d4af45fad5036d44a2167a3825");

            string[] files =
            {
                "data/wuhun.csv", "data/active_skill_defs.csv", "data/passive_skill_defs.csv",
                "data/skill_presentation.csv", "data/skill_baseline_v4.json"
            };
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (string rel in files)
            {
                string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
                string name = Path.GetFileName(path).ToLowerInvariant();
                string content = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
                pairs.Add(new KeyValuePair<string, string>(name, content));
            }
            pairs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            var sb = new StringBuilder();
            for (int i = 0; i < pairs.Count; i++)
            {
                sb.Append(pairs[i].Key).Append('\n').Append(pairs[i].Value).Append("\n---\n");
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) hex.Append(hash[i].ToString("x2"));
                // D22/F10（万剑归宗蓄力齐放）：v4 变 ⇒ 指纹 d496a1f8… → 2773c3e8e4cdfe8ef4a97536802a7905c75b10ab9a2947eaf6bd00756e58b5c6
                // 区域跟随恢复批（zone-follow）：v4 变 ⇒ 指纹 2773c3e8… → ee7a01e3c96d81f01ab303b2722378ddef2865005582632f1d9f77a63b8731a7
                // 荆棘领域改开关型（2026-12-21）：v4 变 ⇒ 指纹 ee7a01e3… → b9af1a27b34359166763491ec047f3de2ec02c868b196c344f46f8c996baa03a
                // 区域半径对齐 + 跟随施法者（2026-12-21）：v4 变 ⇒ 指纹 b9af1a27… → 4c20d25f70ccaf9c2c0ae19d866eae02271da31ba2c7ff5e797877af67852eba
                // 半径残留清理 + 描述补句（2026-12-21 第 2 轮）：v4 变 ⇒ 指纹 4c20d25f… → c1833c87c2eaa21004c68ae408c1fa730eb5ed926b1c78b82d74548c1738b7a6
                // [规格同步 · 2026-12-22 预设按形状重配] 仅 skill_presentation.csv 变（v4 未动）⇒ 指纹 c1833c87… → 477dcb76003b826c39a4785638a69461d34d30dbccd8d7f972a1c9ae1ba6eaa4
                // [规格同步 · 2026-12-22 赋能描述模板] v4 87 条 auto 描述变 ⇒ 指纹 477dcb76… → d86590e17e2d928da42238bd12080f32e3bfc73f2d7a429eeff0bdb9c8439919
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // [规格同步 · 2026-12-22 自动描述四条登记不修项] v4 5 条 auto 描述变 ⇒ 指纹 d86590e1… → 9e6f7ce39efe2650a5e8b6a38ae235607ac6637fbf630296546e6ce3de2ca6c5
                // [规格同步 · 2026-12-22 位移距离全翻倍] v4 17 条 dash_move distance ×2（含 desc 回写）
                // ⇒ 指纹 9e6f7ce3… → eefbff212e612eb1762bb84946f4b97c7d26ecf2cd8d6d94fc7599f817f7d5a3
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // [规格同步 · 2026-12-22 负分调值] v4 55 条调值（含 44 条 auto 描述回写）
                // ⇒ 指纹 eefbff21… → 70529c6f7f68341a44b5b33dc136974499432b745373c0b990899be00790db87
                // [规格同步 · 2026-12-22 影袭描述对齐] v4 1 条手写 desc 数字（W06_A01a 3.0 倍→3.75 倍）
                // ⇒ 指纹 70529c6f… → e486fce184b56f0a9a384f12e4d84fed0ca714312832e1c2ec7b49c47590b7c0
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（否则与旧包握手不拒、行为不同）
                // B19（2026-12-23）手写数字滞后修复：v4 44 条手写 desc 变 ⇒ 指纹 e486fce1… → c7783c6a86345f69dc78118f8d440beca5db998b7310455df90a7d4f87d3045c
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // B24（2026-12-26）damage_taken_pct 描述改「减伤」：v4 39 条 auto 描述变 ⇒ 指纹 c7783c6a… → 777176da42484942136385d22da7a66aeaaf5c5190a985ab2286003dfaa9bece
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-24 器武魂音效批] skill_presentation.csv 变（168 行 sound_key/volume/pitch 回写 + 追加 19 条 v4-only 表现行；v4 未动）
                // ⇒ 指纹 777176da… → 71510a0ef2a5889a1bdb3f75bc20e288f14d57691c289bb4aabc1b3dda942571
                // [规格同步 · 2026-12-24 兽/首领音效批] skill_presentation.csv 324 条 B*/S* 主动行 sound_key 改原版 prefab 名（v4 未动）
                // ⇒ 指纹 71510a0e… → 7d961683048d2768fe5972ba38d99f7ede40bcd372581ab379e8830d4e019e88；md5 316de1d6… → 2daa154e…
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-24 槽位重排] v4 变 ⇒ 指纹 7d961683… → **4a8d2f50108e98fcc60f67cfceb420ddc76f796569d17800663d8ade2259abd2**
                // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] v4 再变 ⇒ 指纹 4a8d2f50… → **0a11d68f220843a735f468017691125789de80dddaa6aef5d7c3a840a793a3c3**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-25 组合拳批] v4 变 ⇒ 进房指纹 0a11d68f… → **957c765448f1537c2a4d8f1bd0ace01c2782f59f50d8031872cd8b7014a81be0**
                // [规格同步 · 2026-12-25 表现表描述同步批] skill_presentation.csv 17 行 effect_text 变（v4 未动）
                // ⇒ 进房指纹 957c7654… → **481a82298fefab3444ba520420f44b80e3fc2a3f090ab19f6e328d4015c9bec8**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-25 W22_P07a 差异化] v4 1 条被动换键（hp_regen→stamina_regen）＋ desc 变
                // ⇒ 进房指纹 481a8229… → **f0068588fc49137188b069251559e54ca86bd37f9d2e659aaec8bd5fbff14fd6**
                // [规格同步 · 2026-12-25 条件型被动扩充批] v4 变（+480 条新被动 + 9 处旧同档同键修补）
                // ⇒ 进房指纹 f0068588… → **a5ff3846d9b2adc93eb5b4e520f063cf52a32590f6f8eba04ca8cb6472e233fc**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                // [规格同步 · 2026-12-26 击杀节奏重设] v4 507 条 cd/cost_spirit + scale 变 ⇒ 指纹 1306f2eb… → **e696262e1634088a209a194ebfed417336d7bb846fea6d9533f704efd9fa4886**
                // [规格同步 · 2026-12-29 wuhun.csv 删三列] 四表之一 wuhun.csv 14 列 → 11 列 ⇒ 进房指纹 e696262e… → **8bb75565c84e5fc7aa2921c7e04f2e8991829bb3f0b7d9734993d297f3d7203c**
                // ⚠ 指纹已变 ⇒ 发包必须 bump 版本号（本轮不 bump，发布批单独走）
                Assert.Equal("8bb75565c84e5fc7aa2921c7e04f2e8991829bb3f0b7d9734993d297f3d7203c", hex.ToString());
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 MakeDef(string id, SkillDefWindowType windowType, int count, bool onSwingEnd)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "挥砍触发夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            payload.Params["direction"] = "auto";
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = windowType,
                WindowTime = windowType == SkillDefWindowType.Either ? 5f : (windowType == SkillDefWindowType.Time ? 5f : 0f),
                WindowCount = count,
                Repeat = SkillDefRepeatMode.Refresh,
                TriggerPoint = onSwingEnd ? "on_swing_end" : "",
                AttackPayload = payload
            };
            // on_hit 夹具（需要命中载荷计划时也走 empower 旁表，但这里 Payloads 留空走 empower 放行）
            return def;
        }

        private static SkillPrimitivePlan RegisterPayload(SkillDefV3 def)
        {
            SkillEmpowerPayloadRegistry.Clear();
            var diag = new List<string>();
            int n = SkillEmpowerPayloadRegistry.Register(new[] { def }, diag);
            Assert.True(n == 1, "旁表注册失败：" + string.Join(" | ", diag));
            SkillPrimitivePlan plan = SkillEmpowerPayloadRegistry.PlanOf(def.SkillId);
            Assert.NotNull(plan);
            Assert.True(SkillSwingTriggerRules.HasLaunchPayload(plan));
            return plan;
        }

        private static string ReadForge(SkillDefV3 def, string field)
        {
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerTrigger, field, out value));
            return value;
        }

        private static ForgeJsonValue ShippedRow(string skillId)
        {
            string path = Path.Combine(RepoRoot(), ForgeSkillMigrator.StagedRelativePath.Replace('/', Path.DirectorySeparatorChar));
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<ForgeJsonValue> skills;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out skills, out version, out error), error);
            for (int i = 0; i < skills.Count; i++)
            {
                if (string.Equals(skills[i].StringOr("skill_id", ""), skillId, StringComparison.Ordinal))
                    return skills[i].Clone();
            }
            Assert.Fail("v4 库里找不到 " + skillId);
            return null;
        }

        private static void AssertMd5(string relativePath, string expected)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到文件：" + path);
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(File.ReadAllBytes(path));
                var sb = new StringBuilder();
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                Assert.Equal(expected, sb.ToString());
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += token.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
