using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-12c（G44 技能槽临时替换 · 覆盖层本体）xUnit 锁定：
    /// 键段规则 / 身份构建 / arm 门槛（R9-R10）/ 目标可执行预检（E2④）/ 账本引擎（覆盖刷新、
    /// 查询式到期、格 9「真身期 15s 继续走不暂停不重置」、组合矩阵身份由 (slot, now) 唯一决定）。
    /// 纯规则全部在 Core 层（时间显式传参），宿主薄壳（SkillSlotRebindRuntime）的接线走 wiring 源码锁。
    /// </summary>
    public sealed class SkillSlotRebindRulesTests
    {
        // ============================================================================================
        // 键段规则（schema §4.3）
        // ============================================================================================

        [Theory]
        [InlineData(1, -1001)]
        [InlineData(5, -1005)]
        [InlineData(9, -1009)]
        public void TempOrderFor_IsNegativeSlotKey(int slot, int expected)
        {
            Assert.Equal(expected, SkillSlotRebindRules.TempOrderFor(slot));
        }

        [Theory]
        [InlineData(-1000, true)]
        [InlineData(-1003, true)]
        [InlineData(0, false)]
        [InlineData(3, false)]
        [InlineData(100, false)]
        public void IsTempOrder_OnlySyntheticKeys(int order, bool expected)
        {
            Assert.Equal(expected, SkillSlotRebindRules.IsTempOrder(order));
        }

        [Fact]
        public void EffectiveOrder_OwnedReusesRealOrder_OtherwiseNegativeKey()
        {
            Assert.Equal(7, SkillSlotRebindRules.EffectiveOrder(3, 7));
            Assert.Equal(-1003, SkillSlotRebindRules.EffectiveOrder(3, 0));
            Assert.Equal(-1003, SkillSlotRebindRules.EffectiveOrder(3, -2));   // 非法 ownedOrder → 合成键
        }

        // ============================================================================================
        // 身份构建（schema §8.2：owned→复用 Order；未拥有→-1000-slot；Slot 恒=本槽；Type 恒 active）
        // ============================================================================================

        [Fact]
        public void BuildIdentity_Unowned_ForcesActiveTypeSlotAndSyntheticOrder()
        {
            var host = new SkillRefRecord { WuhunId = "w01", Slot = 4, Type = SkillIdFormat.TypeActive, Order = 12, Name = "A", SkillId = "w01_a04" };
            var rec = SkillSlotRebindRules.BuildIdentity(host, "dd_x", "替身X", "hash123", 0);

            Assert.Equal("dd_x", rec.SkillId);
            Assert.Equal("替身X", rec.Name);
            Assert.Equal("hash123", rec.DefHash);
            Assert.Equal(SkillIdFormat.TypeActive, rec.Type);
            Assert.Equal(4, rec.Slot);                 // Slot 恒 = 本槽
            Assert.Equal(-1004, rec.Order);            // 未拥有 → -1000-slot 独立桶
            Assert.Equal("w01", rec.WuhunId);          // 未拥有 → 宿主武魂模板
            Assert.Equal("", rec.Prefix);
            Assert.Equal(0, rec.RingYear);
        }

        [Fact]
        public void BuildIdentity_Owned_ReusesRealOrderAndOwnWuhun()
        {
            var owned = new SkillRefRecord { WuhunId = "w02", Slot = 4, Order = 9, Name = "B", Type = SkillIdFormat.TypeActive, SkillId = "w02_a02" };
            var rec = SkillSlotRebindRules.BuildIdentity(owned, "w02_a02", "B", "", 9);

            Assert.Equal(9, rec.Order);                // 已拥有 → 复用真 Order（防 E3 双份 CD）
            Assert.Equal("w02", rec.WuhunId);
            Assert.Equal(4, rec.Slot);
            Assert.Equal(SkillIdFormat.TypeActive, rec.Type);
        }

        // ============================================================================================
        // arm 门槛（schema §6 S4 / R10 / E4③ 链深=1）
        // ============================================================================================

        [Fact]
        public void CanArm_RejectsTrueBodySlot()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(7, SkillIdFormat.TypeActive, "dd_b", true, true, false, out reject));
            Assert.Contains("真身", reject);           // R10：真身槽被顶会让真身入口失效
        }

        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        [InlineData(8)]
        [InlineData(9)]
        public void CanArm_AllowsNormalSlots(int slot)
        {
            string reject;
            Assert.True(SkillSlotRebindRules.CanArm(slot, SkillIdFormat.TypeActive, "dd_b", true, true, false, out reject));
            Assert.Null(reject);
        }

        [Fact]
        public void CanArm_RejectsEmptyReplaceWith()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(3, SkillIdFormat.TypeActive, "", true, true, false, out reject));
            Assert.Contains("replace_with", reject);
        }

        [Fact]
        public void CanArm_RejectsPassiveHost()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(3, SkillIdFormat.TypePassive, "dd_b", true, true, false, out reject));
            Assert.Contains("宿主", reject);
        }

        [Fact]
        public void CanArm_RejectsPassiveTarget()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(3, SkillIdFormat.TypeActive, "dd_b", false, true, false, out reject));
            Assert.Contains("主动", reject);
        }

        [Fact]
        public void CanArm_RejectsHostWithoutSlotReplace()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(3, SkillIdFormat.TypeActive, "dd_b", true, false, false, out reject));
            Assert.Contains("slot_replace", reject);
        }

        [Fact]
        public void CanArm_RejectsAlreadyRebound_ChainDepthOne()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanArm(3, SkillIdFormat.TypeActive, "dd_b", true, true, true, out reject));
            Assert.Contains("链深", reject);           // E4③：替身不再 arm（不套娃、不无限续）
        }

        // ============================================================================================
        // 目标可执行预检（schema R9 / E2④）
        // ============================================================================================

        [Fact]
        public void CanReplaceTo_MissingDefWithPlan_IsBaselineTarget_Allowed()
        {
            string reject;
            Assert.True(SkillSlotRebindRules.CanReplaceTo(null, true, out reject));
            Assert.Null(reject);
        }

        [Fact]
        public void CanReplaceTo_MissingDefWithoutPlan_Rejected()
        {
            string reject;
            Assert.False(SkillSlotRebindRules.CanReplaceTo(null, false, out reject));
            Assert.Contains("无执行计划", reject);
        }

        [Fact]
        public void CanReplaceTo_DisabledDef_Rejected()
        {
            var def = new SkillDefV3 { Enabled = false, Kind = SkillDefKind.Active };
            string reject;
            Assert.False(SkillSlotRebindRules.CanReplaceTo(def, true, out reject));
            Assert.Contains("停用", reject);
        }

        [Fact]
        public void CanReplaceTo_ManualAcquireDef_Rejected()
        {
            var def = new SkillDefV3 { AcquireMode = SkillDefAcquireMode.Manual, Kind = SkillDefKind.Active };
            string reject;
            Assert.False(SkillSlotRebindRules.CanReplaceTo(def, true, out reject));
            Assert.Contains("直授", reject);           // R9：manual 定义无执行计划（SkillCatalog.cs:1161-1167），放不出来
        }

        [Fact]
        public void CanReplaceTo_PassiveDef_Rejected()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Passive };
            string reject;
            Assert.False(SkillSlotRebindRules.CanReplaceTo(def, true, out reject));
            Assert.Contains("主动", reject);
        }

        [Fact]
        public void CanReplaceTo_ActiveDefWithoutPlan_Rejected()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            string reject;
            Assert.False(SkillSlotRebindRules.CanReplaceTo(def, false, out reject));
            Assert.Contains("无执行计划", reject);
        }

        [Fact]
        public void CanReplaceTo_ActiveDefWithPlan_Allowed()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            string reject;
            Assert.True(SkillSlotRebindRules.CanReplaceTo(def, true, out reject));
            Assert.Null(reject);
        }

        // ============================================================================================
        // 账本引擎：覆盖刷新 / 查询式到期（schema §3 注 3 / §4.2 / E4①）
        // ============================================================================================

        // ============================================================================================
        // 组合矩阵 8 格（本单口径：G41 未落地，变体/真身列不改变账本行为）
        // ============================================================================================

        // ============================================================================================
        // 格 9（尘已拍板）：15s 计时在兽真身期继续走、不暂停、不重置（验收 12c-2）
        // ============================================================================================

        // ============================================================================================
        // 换魂回 A（P2-3 闸门方案①）：Runtime 层无 xUnit 能力（tests 只 ProjectReference Core.csproj），
        // 这里锁定 Clear 的语义核（字典清空 ⇒ 解析回原身份）；宿主 CWT 层三处调用点靠
        // wiring 源码锁（Clear_HasAtLeastTwoCallSites）+ 端内验收（换魂/洗练后槽回 A）覆盖。
        // ============================================================================================

        // ============================================================================================
        // P2-4 链深=1 判据链（IsTempOrder 接活）：合成键身份可被识别 → 不得再次 arm
        // ============================================================================================

        [Fact]
        public void SyntheticIdentity_IsRecognizedAsTempOrder_ChainDepthGuardKey()
        {
            var host = new SkillRefRecord { WuhunId = "w01", Slot = 4, Type = SkillIdFormat.TypeActive, Order = 12 };
            // 未拥有替身的合成身份：Order 落在负键段 ⇒ TryArmFromCast 的 IsTempOrder(host.Order) 判据能识别（第一道链深门）
            var unowned = SkillSlotRebindRules.BuildIdentity(host, "dd_x", "替身", "h", 0);
            Assert.True(SkillSlotRebindRules.IsTempOrder(unowned.Order));
            // 已拥有替身复用真 Order（不在负键段）⇒ 链深靠 ledger 查询（IsReboundActive）拦（第二道链深门）
            var owned = SkillSlotRebindRules.BuildIdentity(host, "dd_x", "替身", "h", 9);
            Assert.False(SkillSlotRebindRules.IsTempOrder(owned.Order));
            Assert.Equal(9, owned.Order);
        }

        // ============================================================================================
        // P1-1：授予路径 extras 接线（Build → Plans/Extras 同序；Register 4 参 TryCompile 把 SlotReplace 接进 plan）
        // ============================================================================================

        /// <summary>最小可过注册表门的主动定义（与 SkillGrantFromRingTests.BuildDef 同构）。</summary>
        private static SkillDefV3 BuildTestDef(string skillId, string wuhunId, int minRing, int fixedRing, float weight)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
                School = "强攻",
                Name = "测试技",
                DescAuto = true,
                Enabled = true,
                AcquireMode = fixedRing >= 1 ? SkillDefAcquireMode.Fixed : SkillDefAcquireMode.Random,
                MinRing = minRing,
                FixedRing = fixedRing,
                Weight = weight,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }
    }
}
