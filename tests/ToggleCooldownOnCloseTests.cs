using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 开关技冷却改口径（尘 2026-12-21 拍板 A）+ HUD「关」提示。
    ///
    /// 锁面：
    ///   ① 开关技 ON（首按）成功**不写** CD / 冷却组（判据单源 <see cref="SkillToggleRules.IsTogglePlan"/>）；
    ///   ② 开关结束时才写**完整 CD**：手动关 / 自然到期 / 资源耗尽 ⇒ 写；死亡 / 换魂 / 定义卸载 / 出世界 ⇒ 不写
    ///      （判据单源 <see cref="SkillToggleRules.ShouldStartCooldownOnExit"/>；宿主写点单源
    ///      <c>SkillSystem.ApplyToggleEndCooldown</c> → 既有 <c>soul.SetCooldown(order, plan.Cd)</c> + <c>ApplyCooldownGroup</c>）；
    ///   ③ 宿主接线（SkillSystem / DdPersistentZone / DouluoHud / HudSlotInputBuilder）在 Unity 层，tests 只引用 Core ⇒ 源码锁；
    ///   ④ HUD 槽位状态机：开关开着 ⇒ <see cref="HudSlotState.ToggledOn"/>（槽中显示「关」、无冷却数字/遮罩）。
    /// </summary>
    // 静态面：管线用例真写 SkillToggleRuntime 全局账本（Enter/Exit/ClearAll）⇒ 归 StaticRuntimeState 串行域
    [Collection("StaticRuntimeState")]
    public sealed class ToggleCooldownOnCloseTests
    {
        // ============================================================================================
        // 一、Core 判据真值表
        // ============================================================================================

        [Theory]
        [InlineData(SkillToggleExitReason.Manual, true)]
        [InlineData(SkillToggleExitReason.Expired, true)]
        [InlineData(SkillToggleExitReason.Exhausted, true)]
        [InlineData(SkillToggleExitReason.None, false)]
        [InlineData(SkillToggleExitReason.Death, false)]
        [InlineData(SkillToggleExitReason.SoulChanged, false)]
        [InlineData(SkillToggleExitReason.DefinitionGone, false)]
        [InlineData(SkillToggleExitReason.WorldExit, false)]
        public void ShouldStartCooldownOnExit_OnlyManualExpiredExhausted(SkillToggleExitReason reason, bool expected)
        {
            Assert.Equal(expected, SkillToggleRules.ShouldStartCooldownOnExit(reason));
        }

        [Fact]
        public void ShouldStartCooldownOnExit_UnknownEnumValue_IsFalse()
        {
            Assert.False(SkillToggleRules.ShouldStartCooldownOnExit((SkillToggleExitReason)99));
        }

        [Fact]
        public void IsTogglePlan_ZoneToggleOrigin_IsTrue()
        {
            SkillPrimitivePlan plan = Compile(ZoneToggleDef("CUST_ZONE_TOGGLE"));
            Assert.True(plan.Delivery.ToggleOrigin);
            Assert.True(SkillToggleRules.IsTogglePlan(plan));
        }

        [Fact]
        public void IsTogglePlan_V3TrueToggle_IsTrue()
        {
            SkillPrimitivePlan plan = Compile(TrueToggleDef("CUST_V3_TOGGLE", enabled: true));
            Assert.True(SkillToggleRules.IsTogglePlan(plan));
        }

        [Fact]
        public void IsTogglePlan_DisabledToggle_And_PlainInstant_AreFalse()
        {
            Assert.False(SkillToggleRules.IsTogglePlan(Compile(TrueToggleDef("CUST_V3_TOGGLE_OFF", enabled: false))));
            Assert.False(SkillToggleRules.IsTogglePlan(Compile(ZoneDef("CUST_ZONE_PLAIN", toggleOrigin: false))));
            Assert.False(SkillToggleRules.IsTogglePlan(null));
        }

        // ============================================================================================
        // 二、Core 侧「开关结束原因」管线（账本 API + 判据串一遍：开⇒关/到期/耗尽写，死亡/换魂不写）
        // ============================================================================================

        [Fact]
        public void Pipeline_ExitReasonGatesCooldownWrite()
        {
            const int owner = 515151;
            const string skillId = "CUST_TOGGLE_CD_PIPE";
            try
            {
                Assert.True(SkillToggleRuntime.Enter(owner, skillId, 3, "W01", 100f));
                Assert.True(SkillToggleRuntime.IsActive(owner, skillId));
                Assert.True(SkillToggleRuntime.Exit(owner, skillId));

                // 手动关（Manual）⇒ 写完整 CD
                Assert.True(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.Manual));
                // 自然到期（Expired）⇒ 写
                Assert.True(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.Expired));
                // 资源耗尽（Exhausted）⇒ 写
                var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 4f,
                    MaxDuration = 30f,
                    DrainResource = SkillResourceKind.Spirit,
                });
                float drainSeconds;
                SkillToggleExitReason exhausted = SkillToggleRules.ResolveTick(spec, 100f, 101f, 101f, 0f, out drainSeconds);
                Assert.Equal(SkillToggleExitReason.Exhausted, exhausted);
                Assert.True(SkillToggleRules.ShouldStartCooldownOnExit(exhausted));
                // 自然到期（ResolveTick 路径）⇒ 写
                SkillToggleExitReason expired = SkillToggleRules.ResolveTick(spec, 100f, 101f, 130f, 50f, out drainSeconds);
                Assert.Equal(SkillToggleExitReason.Expired, expired);
                Assert.True(SkillToggleRules.ShouldStartCooldownOnExit(expired));
                // 死亡 / 换魂 / 定义消失 / 出世界 ⇒ 不写（避免怪状态）
                Assert.False(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.Death));
                Assert.False(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.SoulChanged));
                Assert.False(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.DefinitionGone));
                Assert.False(SkillToggleRules.ShouldStartCooldownOnExit(SkillToggleExitReason.WorldExit));
            }
            finally
            {
                SkillToggleRuntime.ClearAll();
            }
        }

        // ============================================================================================
        // 三、宿主接线源码锁（SkillSystem / 域载体）
        // ============================================================================================

        [Fact]
        public void Lock_CastSkill_SkipsCooldownOnToggleOnCast()
        {
            string body = Extract(Code("src", "SkillSystem.cs"), "public static bool CastSkill(");

            int toggleOn = body.IndexOf("bool toggleOnCast = castOk && SkillToggleRules.IsTogglePlan(v2Plan);", StringComparison.Ordinal);
            // 赋能·纯次数型（尘拍板）同批新增第二判据：施放时同样跳过写 CD（耗尽才写，见 EmpowerCountCooldownTests）
            int defer = body.IndexOf("bool empowerDeferCd = castOk && SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan);", StringComparison.Ordinal);
            int skip = body.IndexOf("bool skipCastCooldown = toggleOnCast || empowerDeferCd;", StringComparison.Ordinal);
            int guard = body.IndexOf("if (!skipCastCooldown)", StringComparison.Ordinal);
            int writeCd = body.IndexOf("soul.SetCooldown(skill.Order, v2Plan.Cd);", StringComparison.Ordinal);
            int group = body.IndexOf("ApplyCooldownGroup(soul, v2Plan, skill.Order);", StringComparison.Ordinal);

            Assert.True(toggleOn > 0, "CastSkill 缺开关技 ON 判据（SkillToggleRules.IsTogglePlan）");
            Assert.True(defer > toggleOn, "CastSkill 缺赋能推迟冷却判据（SkillEmpowerRules.ShouldDeferCooldownOnCast）");
            Assert.True(skip > defer, "skipCastCooldown 必须由 toggleOnCast 与 empowerDeferCd 合并得出");
            Assert.True(guard > skip, "写 CD 必须被 !skipCastCooldown 守卫（开关 ON 或赋能纯次数型 ⇒ 施放不写 CD）");
            Assert.True(writeCd > guard, "soul.SetCooldown 必须在守卫块内（施放跳写 CD）");
            Assert.True(group > guard, "ApplyCooldownGroup 必须被 !skipCastCooldown 守卫（跳冷却组同口径）");
            Assert.True(writeCd - guard < 400, "守卫与被守卫的写 CD 必须紧邻（防被裁成恒真/恒假）");
            // ON 进入开关态仍保留在 castOk 之后（既有相对顺序不变）
            Assert.Contains("SkillToggleRuntime.Enter(player.GetInstanceID(), v2Plan.SkillId, skill.Order, soul.SoulId, Time.time);", body);
            // 非开关技路径原样：退费分支必须早于写 CD
            int refund = body.IndexOf("castCtx.RefundOnReject", StringComparison.Ordinal);
            Assert.True(refund > 0 && refund < writeCd, "退费分支必须在写 CD 之前");
        }

        [Fact]
        public void Lock_ApplyToggleEndCooldown_SingleWritePoint()
        {
            string src = Code("src", "SkillSystem.cs");
            string body = Extract(src, "internal static bool ApplyToggleEndCooldown(");
            Assert.Contains("if (!SkillToggleRules.ShouldStartCooldownOnExit(reason)) return false;", body, StringComparison.Ordinal);
            Assert.Contains("soul.SetCooldown(order, plan.Cd);", body, StringComparison.Ordinal);
            Assert.Contains("ApplyCooldownGroup(soul, plan, order);", body, StringComparison.Ordinal);
            // 完整 CD 单点：禁 AfterCdr（不再按 ratio 退剩余、也不另写成品秒数）
            Assert.DoesNotContain("SetCooldownAfterCdr", body, StringComparison.Ordinal);
            Assert.DoesNotContain("RefundSeconds", body, StringComparison.Ordinal);
            Assert.DoesNotContain("RemainingAfterOff", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_ManualOffPaths_WriteFullCooldown_NoRefund()
        {
            string src = Code("src", "SkillSystem.cs");

            string v3Off = Extract(src, "private static bool TryHandleToggleOff(");
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, skill.Order, SkillToggleExitReason.Manual);", v3Off, StringComparison.Ordinal);
            Assert.DoesNotContain("RefundSeconds", v3Off, StringComparison.Ordinal);
            Assert.DoesNotContain("RemainingAfterOff", v3Off, StringComparison.Ordinal);
            Assert.DoesNotContain("SetCooldownAfterCdr", v3Off, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.SetCooldown(", v3Off, StringComparison.Ordinal);

            string zoneOff = Extract(src, "private static bool TryHandleZoneToggleOff(");
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, state.Order, SkillToggleExitReason.Manual);", zoneOff, StringComparison.Ordinal);
            Assert.DoesNotContain("RefundSeconds", zoneOff, StringComparison.Ordinal);
            Assert.DoesNotContain("SetCooldownAfterCdr", zoneOff, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.SetCooldown(", zoneOff, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_ForcedExitPaths_WriteCooldownOnlyViaReasonGate()
        {
            string src = Code("src", "SkillSystem.cs");

            // v3 真 toggle 强制退出：Expired/Exhausted 经 reason 门写；Death/SoulChanged/DefinitionGone 由 Core 判据拒写
            string force = Extract(src, "private static void ForceExitToggle(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)");
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, order, reason)", force, StringComparison.Ordinal);
            // order 必须在 Exit 之前从账本读出（Exit 之后读不到）
            int tryGet = force.IndexOf("SkillToggleRuntime.TryGet(player.GetInstanceID(), skillId, out state)", StringComparison.Ordinal);
            int exit = force.IndexOf("SkillToggleRuntime.Exit(player.GetInstanceID(), skillId)", StringComparison.Ordinal);
            Assert.True(tryGet > 0 && tryGet < exit, "CD 写回 order 必须在 Exit 之前取（否则恒 0）");

            // 钩子条目结束：Expired/Exhausted 经 reason 门写
            string hookEnd = Extract(src, "private static void EndHookZoneActivity(");
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, order, reason)", hookEnd, StringComparison.Ordinal);
            int hookGet = hookEnd.IndexOf("SkillZoneActivityRuntime.TryGet(ownerId, skillId, out state)", StringComparison.Ordinal);
            int hookExit = hookEnd.IndexOf("SkillZoneActivityRuntime.Exit(ownerId, skillId, 0)", StringComparison.Ordinal);
            Assert.True(hookGet > 0 && hookGet < hookExit, "钩子 order 必须在 Exit 之前取（否则恒 0）");

            // 换魂清场 / 定义卸载 / 出世界链绝不写 CD（无 ApplyToggleEndCooldown 调用）
            string soulChange = Extract(src, "internal static void ClearSkillOwnedStateForSoulChange(");
            Assert.DoesNotContain("ApplyToggleEndCooldown", soulChange, StringComparison.Ordinal);
            Assert.DoesNotContain("SetCooldown", soulChange, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_ZoneCarrier_EndReasonsAndOnDestroyWrite()
        {
            string src = Code("src", "SkillPrimitiveComponents.cs");
            string zone = src.Substring(src.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal));

            // 默认 None（不写 CD）；由各结束点写原因
            Assert.Contains("private SkillToggleExitReason _toggleExitReason = SkillToggleExitReason.None;", zone, StringComparison.Ordinal);

            string update = Extract(zone, "void Update()");
            // 到期/死亡分支：死亡 ⇒ Death（不写）；否则 ⇒ Expired（写）
            Assert.Contains("_toggleExitReason = (_ctx == null || _ctx.Caster == null || _ctx.Caster.IsDead())", update, StringComparison.Ordinal);
            Assert.Contains("? SkillToggleExitReason.Death", update, StringComparison.Ordinal);
            Assert.Contains(": SkillToggleExitReason.Expired;", update, StringComparison.Ordinal);
            // 资源耗尽 ⇒ Exhausted（写在自毁之前）
            int exhausted = update.IndexOf("_toggleExitReason = SkillToggleExitReason.Exhausted;", StringComparison.Ordinal);
            int failDestroy = update.IndexOf("BeginFadeAndDestroy();", exhausted >= 0 ? exhausted : 0, StringComparison.Ordinal);
            Assert.True(exhausted > 0 && failDestroy > exhausted, "drain 耗尽必须先记 Exhausted 再解散域");

            // 手动引爆 / 手动收回 ⇒ Manual
            string detonate = Extract(zone, "public void Detonate()");
            Assert.Contains("_toggleExitReason = SkillToggleExitReason.Manual;", detonate, StringComparison.Ordinal);
            string recall = Extract(zone, "public void Recall()");
            Assert.Contains("_toggleExitReason = SkillToggleExitReason.Manual;", recall, StringComparison.Ordinal);

            // OnDestroy：在既有「Exit 成功 ⇒ 清理」块内按 reason 写 CD（WorldExit/SoulChanged 时 Exit 返 false 不写）
            string destroy = Extract(zone, "void OnDestroy()");
            Assert.Contains("SkillSystem.ApplyToggleEndCooldown(_ctx.Soul, _ctx.Plan, order, _toggleExitReason)", destroy, StringComparison.Ordinal);
            int exitCheck = destroy.IndexOf("if (SkillZoneActivityRuntime.Exit(CasterInstanceId, ProbeSkillId, _zoneToken))", StringComparison.Ordinal);
            int cdWrite = destroy.IndexOf("SkillSystem.ApplyToggleEndCooldown(", StringComparison.Ordinal);
            Assert.True(exitCheck > 0 && cdWrite > exitCheck, "写 CD 必须在 Exit 成功块内（换魂/出世界已摘条目 ⇒ 不写）");
        }

        // ============================================================================================
        // 四、HUD 槽位状态机：开关开着 ⇒ ToggledOn（显示「关」，无冷却数字/遮罩）
        // ============================================================================================

        [Fact]
        public void ComputeSlot_ToggleOn_IsToggledOn_WithNoCooldownDisplay()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                KeyLabel = "2",
                SkillName = "不灭金身",
                Type = "active",
                IsToggleOn = true,
                RemainingCd = 0f,
                BaseCd = 12f,
                CdrPct = 0f,
            });
            Assert.Equal(HudSlotState.ToggledOn, view.State);
            Assert.Equal("", view.CooldownText);
            Assert.Equal(0f, view.CooldownFill);
            Assert.Equal("关", HudViewModel.ToggledOnMark);
            Assert.Equal("不灭金身", view.SkillName);
        }

        [Fact]
        public void ComputeSlot_ToggleOn_BeatsCooldownAndSpiritShortage()
        {
            // 即使残留 CD / 缺魂（开关开着时 next-press 是关，不是施放）⇒ 仍显示「关」且不带冷却数字/蓝底
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                SkillName = "不灭金身",
                Type = "active",
                IsToggleOn = true,
                RemainingCd = 5f,
                BaseCd = 12f,
                SpiritCost = 50f,
                CurrentSpirit = 0f,
            });
            Assert.Equal(HudSlotState.ToggledOn, view.State);
            Assert.Equal("", view.CooldownText);
            Assert.Equal(0f, view.CooldownFill);
            Assert.False(view.IsInsufficientSpirit);
        }

        [Fact]
        public void ComputeSlot_Locked_BeatsToggleOn()
        {
            var view = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                SkillName = "不灭金身",
                Type = "active",
                IsLocked = true,
                IsToggleOn = true,
            });
            Assert.Equal(HudSlotState.Locked, view.State);
        }

        [Fact]
        public void ComputeSlot_ToggleOff_FallsBackToReadyOrCooling()
        {
            // 开关关了（IsToggleOn=false）：无 CD ⇒ Ready；有 CD（结束时写的完整 CD）⇒ Cooling
            var ready = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                SkillName = "不灭金身",
                Type = "active",
                IsToggleOn = false,
                RemainingCd = 0f,
                BaseCd = 12f,
            });
            Assert.Equal(HudSlotState.Ready, ready.State);

            var cooling = HudViewModel.ComputeSlot(new HudSkillSlotInput
            {
                Slot = 2,
                SkillName = "不灭金身",
                Type = "active",
                IsToggleOn = false,
                RemainingCd = 6f,
                BaseCd = 12f,
                CdrPct = 0f,
            });
            Assert.Equal(HudSlotState.Cooling, cooling.State);
            Assert.NotEqual("", cooling.CooldownText);
        }

        [Fact]
        public void Lock_HudInputBuilder_FillsToggleOnFromAuthoritativeLedger()
        {
            string builder = Code("src", "HudSlotInputBuilder.cs");
            string fill = Extract(builder, "internal static void FillNormalSlot(");
            Assert.Contains("input.IsToggleOn = ToggleOnForHud(soul, found);", fill, StringComparison.Ordinal);

            string helper = Extract(builder, "private static bool ToggleOnForHud(SoulState soul, LearnedSkill found)");
            // 权威账本双源门面（内部委托 SkillZoneActivityRuntime.IsActive）；禁自造判据
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(found, out plan)", helper, StringComparison.Ordinal);
            Assert.Contains("SkillTrueBodyVariantRegistry.Select(plan, SkillTrueBodyState.IsActive(soul))", helper, StringComparison.Ordinal);
            Assert.Contains("SkillToggleRuntime.IsActive(player.GetInstanceID(), plan.SkillId)", helper, StringComparison.Ordinal);
            Assert.Contains("Player.m_localPlayer", helper, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_DouluoHud_RendersToggledOnAsGuanMark()
        {
            string hud = Code("src", "DouluoHud.cs");
            Assert.Contains("case HudSlotState.ToggledOn:", hud, StringComparison.Ordinal);
            Assert.Contains("slotCdText[i].text = HudViewModel.ToggledOnMark;", hud, StringComparison.Ordinal);
            // 显示「关」的分支不得回写冷却数字/遮罩高度
            string refresh = Extract(hud, "private void RefreshSkills(SoulState soul)");
            int caseAt = refresh.IndexOf("case HudSlotState.ToggledOn:", StringComparison.Ordinal);
            int breakAt = refresh.IndexOf("break;", caseAt, StringComparison.Ordinal);
            Assert.True(caseAt > 0 && breakAt > caseAt, "找不到 ToggledOn 渲染分支");
            string block = refresh.Substring(caseAt, breakAt - caseAt);
            Assert.Contains("slotName[i].gameObject.SetActive(false);", block, StringComparison.Ordinal);
            Assert.Contains("slotCdText[i].text = HudViewModel.ToggledOnMark;", block, StringComparison.Ordinal);
            Assert.Contains("(SlotSize - 2f, 0f)", block, StringComparison.Ordinal);
            Assert.DoesNotContain("view.CooldownFill", block, StringComparison.Ordinal);
            Assert.DoesNotContain("view.CooldownText", block, StringComparison.Ordinal);
        }

        [Fact]
        public void Data_AllBuiltinToggleOriginRows_AreTogglePlansByDataPredicate()
        {
            // 数据事实锁：v4 内置库 45 条 toggle_origin 行（35 Spawn + 9 钩子 + 1 荆棘领域 W12_A09a）都是 persistent_zone
            //（与 HookZoneActivityFeedingLockTests.L8 同源；此处只确认这批都落在 IsTogglePlan 的判据面上）
            string root = RepoRoot();
            string json = File.ReadAllText(Path.Combine(root, "data", "skill_baseline_v4.json"));
            using (System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json))
            {
                System.Text.Json.JsonElement rows = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? doc.RootElement : doc.RootElement.GetProperty("skills");
                int marked = 0;
                foreach (System.Text.Json.JsonElement row in rows.EnumerateArray())
                {
                    if (!row.TryGetProperty("delivery", out System.Text.Json.JsonElement delivery)) continue;
                    if (!delivery.TryGetProperty("kind", out System.Text.Json.JsonElement kindEl)
                        || !string.Equals(kindEl.GetString(), "persistent_zone", StringComparison.Ordinal)) continue;
                    if (!delivery.TryGetProperty("zone", out System.Text.Json.JsonElement zone)) continue;
                    if (!zone.TryGetProperty("toggle_origin", out System.Text.Json.JsonElement mark)
                        || !string.Equals(mark.GetString(), "1", StringComparison.Ordinal)) continue;
                    marked++;
                }
                Assert.Equal(45, marked);
            }
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 ZoneDef(string id, bool toggleOrigin, string duration = "0")
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "域开关",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.PersistentZone,
                Cd = 12f,
                CostSpirit = 10f,
                DefVersion = 3,
                Payloads = new List<SkillDefPayloadV3>(),
            };
            def.DeliveryParams["duration"] = duration;
            def.DeliveryParams["drain_spirit_pct"] = "0.6";
            if (toggleOrigin) def.DeliveryParams[SkillParamRules.ToggleOriginParamKey] = "1";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "damage_pct";
            payload.Params["value"] = "20";
            def.Payloads.Add(payload);
            return def;
        }

        private static SkillDefV3 ZoneToggleDef(string id)
        {
            return ZoneDef(id, toggleOrigin: true);
        }

        private static SkillDefV3 TrueToggleDef(string id, bool enabled)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "常驻",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3,
                Payloads = new List<SkillDefPayloadV3>(),
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "damage_pct";
            payload.Params["value"] = "20";
            def.Payloads.Add(payload);
            def.Toggle = new SkillDefToggleV3
            {
                Enabled = enabled,
                DrainPerSec = 2f,
                DrainResource = SkillResourceKind.Spirit,
                MaxDuration = 0f,
                OffCdRatio = 0.5f,
            };
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "定义编译失败：" + error);
            Assert.NotNull(plan);
            return plan;
        }

        private static string Code(string dir, string file)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), dir, file)));
        }

        private static string Extract(string text, string signature)
        {
            string body = SourceLockKit.ExtractMethodBody(text, signature);
            Assert.NotEmpty(body);
            return body;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
