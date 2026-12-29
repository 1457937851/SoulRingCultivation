using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-10 消耗 / 冷却经济 xUnit：四类消耗判定（含生命底线）、充能层数、冷却组共享、
    /// 跨技冷却作用域（G37 三键四链）、同技多段（G42 段数/窗口/超时重置）、施放前置门（G39）。
    /// </summary>
    public sealed class SkillCostEconomyTests
    {
        // ============================================================================================
        // 1. 消耗账单（四类）与判定顺序
        // ============================================================================================

        [Fact]
        public void Cost_NullExtras_IsSpiritOnly()
        {
            SkillCostBundle b = SkillCostRules.Resolve(null, 15f);
            Assert.Equal(15f, b.Spirit, 3);
            Assert.Equal(0f, b.Stamina, 3);
            Assert.Equal(0f, b.Hp, 3);
            Assert.False(b.ConsumesItem);
            Assert.Equal(SkillCostKind.None, SkillCostRules.Missing(b, 15f, 0f, 1f, 0));
        }

        [Fact]
        public void Cost_ResolveCarriesAllFour()
        {
            var extras = new SkillRuntimeExtras
            {
                CostStamina = 8f,
                CostHp = 4f,
                CostItem = new SkillDefCostItemV3 { Prefab = "ArrowFire", Count = 2 }
            };
            SkillCostBundle b = SkillCostRules.Resolve(extras, 12f);
            Assert.Equal(12f, b.Spirit, 3);
            Assert.Equal(8f, b.Stamina, 3);
            Assert.Equal(4f, b.Hp, 3);
            Assert.True(b.ConsumesItem);
            Assert.Equal(2, b.ItemCount);
            Assert.False(b.IsFree);
        }

        [Theory]
        [InlineData(10f, 100f, 100f, 10, SkillCostKind.None)]      // 全够
        [InlineData(9.9f, 100f, 100f, 10, SkillCostKind.Spirit)]    // 魂力差 0.1
        [InlineData(10f, 4f, 100f, 10, SkillCostKind.Stamina)]      // 体力 4 < 5
        [InlineData(10f, 100f, 6f, 10, SkillCostKind.None)]          // 生命 6-5=1 恰好留 1 点 ⇒ 允许
        [InlineData(10f, 100f, 5.5f, 10, SkillCostKind.Hp)]         // 生命 5.5-5=0.5 < 1 底线
        [InlineData(10f, 100f, 100f, 1, SkillCostKind.Item)]        // 物品 1 < 2
        public void Cost_MissingOrderAndHpFloor(float spirit, float stamina, float hp, int items, SkillCostKind expected)
        {
            var extras = new SkillRuntimeExtras
            {
                CostStamina = 5f,
                CostHp = 5f,
                CostItem = new SkillDefCostItemV3 { Prefab = "ArrowFire", Count = 2 }
            };
            SkillCostBundle b = SkillCostRules.Resolve(extras, 10f);
            Assert.Equal(expected, SkillCostRules.Missing(b, spirit, stamina, hp, items));
        }

        [Fact]
        public void Cost_HpExactlyLeavesOnePoint_IsAllowed()
        {
            var extras = new SkillRuntimeExtras { CostHp = 5f };
            SkillCostBundle b = SkillCostRules.Resolve(extras, 0f);
            Assert.Equal(SkillCostKind.None, SkillCostRules.Missing(b, 0f, 0f, 6f, 0));
            Assert.Equal(SkillCostKind.Hp, SkillCostRules.Missing(b, 0f, 0f, 5.9f, 0));
        }

        [Fact]
        public void Cost_HalfConfiguredItemIsNotCharged()
        {
            // prefab 空但写了 count：半配置不生效（不能白扣 2 个空气）
            var extras = new SkillRuntimeExtras { CostItem = new SkillDefCostItemV3 { Prefab = "", Count = 2 } };
            SkillCostBundle b = SkillCostRules.Resolve(extras, 0f);
            Assert.False(b.ConsumesItem);
            Assert.True(b.IsFree);
        }

        // ============================================================================================
        // 2. 充能层数（charges）
        // ============================================================================================

        [Fact]
        public void Charges_DefaultsToOne()
        {
            Assert.Equal(1, SkillCostRules.MaxChargesOf(null));
            Assert.Equal(1, SkillCostRules.MaxChargesOf(new SkillRuntimeExtras()));
            Assert.Equal(3, SkillCostRules.MaxChargesOf(new SkillRuntimeExtras { Charges = 3 }));
            Assert.Equal(SkillCostRules.MaxCharges, SkillCostRules.MaxChargesOf(new SkillRuntimeExtras { Charges = 100000 }));
        }

        [Fact]
        public void Charges_ConsumeAndCooldownOnlyWhenExhausted()
        {
            Assert.Equal(2, SkillCostRules.ConsumeCharge(3, 3));
            Assert.Equal(1, SkillCostRules.ConsumeCharge(2, 3));
            Assert.Equal(0, SkillCostRules.ConsumeCharge(1, 3));
            Assert.False(SkillCostRules.ShouldStartCooldown(1));
            Assert.True(SkillCostRules.ShouldStartCooldown(0));

            // 旧行为：单层技每次施放都进冷却
            Assert.Equal(0, SkillCostRules.ConsumeCharge(1, 1));
            Assert.True(SkillCostRules.ShouldStartCooldown(0));
            Assert.Equal(3, SkillCostRules.RefillCharges(3));
        }

        // ============================================================================================
        // 3. 冷却组（cooldown_group）
        // ============================================================================================

        [Fact]
        public void CooldownGroup_NormalizeAndShare()
        {
            Assert.Equal("shared", SkillCostRules.NormalizeGroup("  Shared "));
            Assert.Equal("", SkillCostRules.NormalizeGroup(null));
            Assert.True(SkillCostRules.SharesGroup("Shared", "shared"));
            Assert.False(SkillCostRules.SharesGroup("", ""));
            Assert.False(SkillCostRules.SharesGroup("a", "b"));
            Assert.False(SkillCostRules.SharesGroup("", "a"));
        }

        // ============================================================================================
        // 4. 跨技冷却作用域（G37）
        // ============================================================================================

        [Fact]
        public void CdScope_WireRoundTrip()
        {
            foreach (SkillCostRules.CdScope scope in Enum.GetValues(typeof(SkillCostRules.CdScope)))
            {
                SkillCostRules.CdScope back;
                Assert.True(SkillCostRules.TryParseScope(SkillCostRules.ToWire(scope), out back));
                Assert.Equal(scope, back);
            }
            foreach (SkillCostRules.CdOp op in Enum.GetValues(typeof(SkillCostRules.CdOp)))
            {
                SkillCostRules.CdOp back;
                Assert.True(SkillCostRules.TryParseOp(SkillCostRules.ToWire(op), out back));
                Assert.Equal(op, back);
            }
            SkillCostRules.CdScope ignored;
            Assert.False(SkillCostRules.TryParseScope("everyone", out ignored));
            SkillCostRules.CdOp ignoredOp;
            Assert.False(SkillCostRules.TryParseOp("multiply", out ignoredOp));
        }

        [Fact]
        public void CdScope_MatchesPerScope()
        {
            // self = 只命中施法技自己的 Order
            Assert.True(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Self, "", 2, 2, "强攻", "g"));
            Assert.False(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Self, "", 2, 3, "强攻", "g"));

            // slot = 按槽位号
            Assert.True(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Slot, "3", 2, 3, "", ""));
            Assert.False(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Slot, "3", 2, 4, "", ""));
            Assert.False(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Slot, "abc", 2, 3, "", ""));

            // school = 按流派
            Assert.True(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.School, "强攻", 2, 5, "强攻", ""));
            Assert.False(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.School, "强攻", 2, 5, "辅助", ""));

            // tag = 按冷却组
            Assert.True(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Tag, "Shared", 2, 5, "", "shared"));
            Assert.False(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.Tag, "Shared", 2, 5, "", "other"));

            // all = 全命中
            Assert.True(SkillCostRules.ScopeMatches(SkillCostRules.CdScope.All, "", 2, 9, "", ""));
        }

        [Fact]
        public void CdOp_ApplySemantics()
        {
            Assert.Equal(20f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Set, 20f, 5f), 3);
            Assert.Equal(-1f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Reset, 20f, 5f), 3);  // <0 = 清掉
            Assert.Equal(8f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Shift, 3f, 5f), 3);
            Assert.Equal(2f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Shift, -3f, 5f), 3);
            Assert.Equal(0f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Shift, -30f, 5f), 3); // 夹到 0
            Assert.Equal(0f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Set, -5f, 5f), 3);
        }

        // ============================================================================================
        // 5. G37 三键四链（白名单 / per-kind / 解析 / 中文标签）
        // ============================================================================================

        [Theory]
        [InlineData("cd_scope")]
        [InlineData("cd_scope_value")]
        [InlineData("cd_op")]
        public void CdScopeKeys_RegisteredInWhitelistAndPerKind(string key)
        {
            bool inWhitelist = false;
            for (int i = 0; i < SkillParamRules.PayloadParamKeys.Count; i++)
            {
                if (SkillParamRules.PayloadParamKeys[i] == key) { inWhitelist = true; break; }
            }
            Assert.True(inWhitelist, key + " 不在 payload 参数白名单");
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.SetCooldownOrFlag, key));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, key));
            Assert.NotEqual(key, SkillForgeFieldLabels.ParamKeyWithWire(key));
        }

        [Fact]
        public void CdPayload_ParsesIntoPlan()
        {
            // 作用域取值走小写标识符（语法层口径）：tag = 冷却组名
            var row = PayloadRow("set_cooldown_or_flag:flag=set_cd,cooldown=12,cd_scope=tag,cd_scope_value=shared");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.Equal(SkillCostRules.CdScope.Tag, plan.Payloads[0].CdScope);
            Assert.Equal("shared", plan.Payloads[0].CdScopeValue);

            // slot 作用域写槽位号
            var slotRow = PayloadRow("set_cooldown_or_flag:flag=reset_cd,cd_scope=slot,cd_scope_value=3");
            Assert.True(SkillPrimitivePlan.TryCompile(slotRow, out plan, out error), error);
            Assert.Equal(SkillCostRules.CdScope.Slot, plan.Payloads[0].CdScope);
            Assert.Equal("3", plan.Payloads[0].CdScopeValue);
        }

        [Fact]
        public void CdPayload_InvalidScopeOrMissingValue_IsCompileError()
        {
            var bad = PayloadRow("set_cooldown_or_flag:flag=set_cd,cooldown=12,cd_scope=everyone");
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(bad, out plan, out error));
            Assert.Contains("cd_scope", error);

            var missing = PayloadRow("set_cooldown_or_flag:flag=set_cd,cooldown=12,cd_scope=slot");
            Assert.False(SkillPrimitivePlan.TryCompile(missing, out plan, out error));
            Assert.Contains("cd_scope_value", error);
        }

        [Fact]
        public void CdPayload_ScopeOnWrongKind_IsRejected()
        {
            // per-kind 硬白名单：cd_scope 只能写在 set_cooldown_or_flag 上
            var row = PayloadRow("damage:scale=1,cd_scope=all");
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("cd_scope", error);
        }

        // ============================================================================================
        // 6. 同技多段（G42）
        // ============================================================================================

        // ============================================================================================
        // 7. 施放前置门（G39）
        // ============================================================================================

        // ============================================================================================
        // 8. 基线零变化：extras 缺失时经济面全为旧行为
        // ============================================================================================

        // ============================================================================================
        // 9. refine#2 缺口断言（闸门 29113）
        // ============================================================================================

        [Fact]
        public void Charges_P0_1_ExhaustThenCooldownElapsed_RefillsAndAllowsAgain()
        {
            // charges=2：第一发用掉 → 剩 1（不进 CD）；第二发用掉 → 剩 0（进 CD）
            int remaining;
            Assert.False(SkillCostRules.SettleCharge(2, 2, true, out remaining));
            Assert.Equal(1, remaining);
            Assert.True(SkillCostRules.SettleCharge(remaining, 2, true, out remaining));
            Assert.Equal(0, remaining);

            // 死锁点：CD 未到期时门看到 0 层 —— 必须被拒（而不是回层）
            Assert.Equal(0, SkillCostRules.ChargesAvailable(0, 2, 3f));

            // CD 到期 ⇒ 回满，可再施放（P0-1 修的正是这条）
            Assert.Equal(2, SkillCostRules.ChargesAvailable(0, 2, 0f));
            Assert.Equal(2, SkillCostRules.ChargesAvailable(0, 2, -1f));

            // 单层技（旧行为）：门恒 1，不受 CD 影响
            Assert.Equal(1, SkillCostRules.ChargesAvailable(0, 1, 5f));
            Assert.Equal(1, SkillCostRules.ChargesAvailable(0, 1, 0f));
        }

        [Fact]
        public void Charges_P0_2_InterruptDoesNotConsume_SettleConsumes()
        {
            int remaining;
            // 打断/取消（consumed=false）：不扣层
            Assert.False(SkillCostRules.SettleCharge(3, 3, false, out remaining));
            Assert.Equal(3, remaining);
            // 成功结算：扣 1 层
            Assert.False(SkillCostRules.SettleCharge(3, 3, true, out remaining));
            Assert.Equal(2, remaining);
            // 最后一层成功结算：耗尽 ⇒ 进 CD
            Assert.True(SkillCostRules.SettleCharge(1, 3, true, out remaining));
            Assert.Equal(0, remaining);
            // 已经空层还去取消：维持「耗尽」口径（保留旧 CD 行为），不会白回层
            Assert.True(SkillCostRules.SettleCharge(0, 3, false, out remaining));
            Assert.Equal(0, remaining);
        }

        [Fact]
        public void Matrix_P1_4_DefaultIsLegacy_ZeroChange()
        {
            // 未声明 channel / interrupt_matrix ⇒ 旧行为矩阵：不打断、松手即结算、无最短时长
            SkillChannelMatrix legacy = SkillChannelMatrix.FromV3(new SkillDefChannelV3());
            Assert.True(legacy.IsLegacy);
            Assert.Equal(SkillChannelReleaseMode.OnRelease, legacy.ReleaseMode);
            Assert.Equal(0f, legacy.MinSeconds, 4);
            foreach (SkillChannelInterruptSource src in Enum.GetValues(typeof(SkillChannelInterruptSource)))
            {
                Assert.False(SkillChannelMatrixRules.InterruptsOn(legacy, src));
            }
            // 松手 = 旧行为（发终段）；到期也发终段
            Assert.True(SkillChannelMatrixRules.ResolveSettle(legacy.ReleaseMode, legacy.MinSeconds, 1f, true, false).EmitFinal);
            Assert.True(SkillChannelMatrixRules.ResolveSettle(legacy.ReleaseMode, legacy.MinSeconds, 6f, false, true).EmitFinal);
        }

        [Fact]
        public void CdOp_P2_7_SetIsAbsolute_NotAffectedByCurrentRemaining()
        {
            // set = 写绝对值（不叠加、不再过 CDR）；reset = 清掉；add = 在剩余上加减
            Assert.Equal(12f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Set, 12f, 0f), 3);
            Assert.Equal(12f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Set, 12f, 7.5f), 3);
            Assert.Equal(12f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Set, 12f, 99f), 3);
            Assert.Equal(-1f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Reset, 12f, 7.5f), 3);
            Assert.Equal(9.5f, SkillCostRules.ApplyCdOp(SkillCostRules.CdOp.Shift, 2f, 7.5f), 3);
        }

        // ---------------- 帮助器 ----------------

        private static ActiveSkillRowV2 PayloadRow(string payloads)
        {
            SkillParamMap tp;
            SkillParamMap dp;
            string err;
            Assert.True(SkillParamSyntax.TryParseParamMap("radius=5", out tp, out err), err);
            Assert.True(SkillParamSyntax.TryParseParamMap("", out dp, out err), err);
            List<SkillPayloadSpec> specs;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloads, out specs, out err), err);
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_ECON",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "经济",
                School = "强攻",
                Cd = 10f,
                SpiritCost = 10f,
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = tp,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = dp,
                Payloads = specs
            };
        }
    }
}
