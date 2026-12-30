using DouluoDalu;
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 世界唯一魂环掉落物状态机：30s 归属保护 + 一键放弃 + 吸收占用互斥锁 + 120s 消散暂停与打断宽限
    public sealed class CoopLootStateMachineTests
    {
        private const long OwnerPeerId = 1001L;
        private const long OtherPeerId = 2002L;
        private const long StrangerPeerId = 3003L;

        private static CoopLootStateMachine NewLoot(float spawnTime = 0f)
        {
            return new CoopLootStateMachine(OwnerPeerId, "唐三", spawnTime);
        }

        [Fact]
        public void CanInteract_BlocksOthersDuringThirtySecondOwnershipProtection()
        {
            var loot = NewLoot();

            Assert.False(loot.CanInteract(OtherPeerId, 25f, out string reason));
            Assert.Contains("魂环归属保护中", reason);
            Assert.Contains("归属：唐三", reason);
            Assert.Contains("剩余 5 秒", reason);
            Assert.Equal(5f, loot.ProtectionRemainingSeconds(25f), 3);
        }

        [Fact]
        public void CanInteract_RoundsRemainingSecondsUpInBlockMessage()
        {
            var loot = NewLoot();

            Assert.False(loot.CanInteract(OtherPeerId, 24.2f, out string reason));

            // 剩余 5.8s 向上取整提示为 6 秒，避免显示「剩余 5 秒」却仍被拦
            Assert.Contains("剩余 6 秒", reason);
        }

        [Fact]
        public void CanInteract_AllowsOwnerThroughoutProtection()
        {
            var loot = NewLoot();

            Assert.True(loot.CanInteract(OwnerPeerId, 0f, out string atSpawn));
            Assert.Equal("", atSpawn);
            Assert.True(loot.CanInteract(OwnerPeerId, 29.99f, out string nearEnd));
            Assert.Equal("", nearEnd);

            // 归属者自己不受保护期限制，但保护期对他人依然有效
            Assert.False(loot.CanInteract(OtherPeerId, 29.99f, out _));
        }

        [Fact]
        public void CanInteract_UnlocksExactlyAtThirtySeconds()
        {
            var loot = NewLoot();

            Assert.False(loot.CanInteract(OtherPeerId, 29.999f, out _));
            Assert.True(loot.CanInteract(OtherPeerId, 30f, out string reason));
            Assert.Equal("", reason);
            Assert.Equal(0f, loot.ProtectionRemainingSeconds(30f));
        }

        [Fact]
        public void TryAbandonOwnership_LetsOwnerShareEarly_ButRejectsNonOwner()
        {
            var loot = NewLoot();

            Assert.False(loot.TryAbandonOwnership(OtherPeerId));
            Assert.False(loot.IsAbandoned);
            Assert.False(loot.CanInteract(OtherPeerId, 5f, out _));

            Assert.True(loot.TryAbandonOwnership(OwnerPeerId));
            Assert.True(loot.IsAbandoned);
            Assert.True(loot.CanInteract(OtherPeerId, 5f, out string reason));
            Assert.Equal("", reason);
            Assert.Equal(0f, loot.ProtectionRemainingSeconds(5f));
            Assert.False(loot.IsProtectedFor(OtherPeerId, 5f));
        }

        [Fact]
        public void TryAbandonOwnership_IsSingleShot_AndNoOpWithoutOwner()
        {
            var loot = NewLoot();
            Assert.True(loot.TryAbandonOwnership(OwnerPeerId));
            Assert.False(loot.TryAbandonOwnership(OwnerPeerId));

            var publicLoot = new CoopLootStateMachine(0L, "", 0f);
            Assert.False(publicLoot.TryAbandonOwnership(0L));
            Assert.False(publicLoot.IsAbandoned);
            Assert.True(publicLoot.CanInteract(StrangerPeerId, 0f, out string reason));
            Assert.Equal("", reason);
        }

        [Fact]
        public void TryBeginOccupy_BlocksOtherPeersInteractionWhileAbsorbing()
        {
            var loot = NewLoot();

            Assert.True(loot.TryBeginOccupy(OtherPeerId, "小舞", 40f, out string beginFail));
            Assert.Equal("", beginFail);
            Assert.Equal(OtherPeerId, loot.OccupiedByPeerId);
            Assert.Equal("小舞", loot.OccupiedByName);

            Assert.False(loot.CanInteract(StrangerPeerId, 60f, out string blockReason));
            Assert.Contains("该魂环正被 小舞 吸收占用中", blockReason);
            Assert.False(loot.TryBeginOccupy(StrangerPeerId, "戴沐白", 60f, out string occupyFail));
            Assert.Contains("吸收占用中", occupyFail);
            Assert.Equal(OtherPeerId, loot.OccupiedByPeerId);

            // 占用者自己可以继续推进吸收
            Assert.True(loot.CanInteract(OtherPeerId, 60f, out string selfReason));
            Assert.Equal("", selfReason);
        }

        [Fact]
        public void TryBeginOccupy_FallsBackToGenericAllyLabel_WhenOccupierNameUnknown()
        {
            var loot = NewLoot();
            Assert.True(loot.TryBeginOccupy(OtherPeerId, "", 40f, out _));

            Assert.False(loot.CanInteract(StrangerPeerId, 41f, out string reason));
            Assert.Contains("该魂环正被 队友 吸收占用中", reason);
        }

        [Fact]
        public void TryBeginOccupy_RejectsZeroPeerIdAsInvalidActor()
        {
            var loot = NewLoot();

            Assert.False(loot.TryBeginOccupy(0L, "无名", 40f, out string reason));
            Assert.Equal("无效的交互身份", reason);
            Assert.Equal(0L, loot.OccupiedByPeerId);
        }

        [Fact]
        public void Advance_AndShouldDespawn_PauseDuringOccupySoRingSurvivesPast150s()
        {
            var loot = NewLoot();

            // 占用前已在地面 40 秒（保护期已过）
            Assert.True(loot.TryBeginOccupy(OtherPeerId, "小舞", 40f, out _));
            Assert.Equal(40f, loot.ElapsedGroundSeconds);

            // 占用期间流逝 150 秒（40 -> 190），地面计时冻结
            Assert.False(loot.ShouldDespawn(190f));
            Assert.Equal(40f, loot.ElapsedGroundSeconds);
            Assert.Equal(OtherPeerId, loot.OccupiedByPeerId);

            // 释放后计时恢复：再放 80 秒才满 120 秒
            loot.ReleaseOccupy(OtherPeerId, 190f);
            Assert.Equal(40f, loot.ElapsedGroundSeconds);
            Assert.False(loot.ShouldDespawn(269f));
            Assert.True(loot.ShouldDespawn(270f));
        }

        [Fact]
        public void ReleaseOccupy_KeepsFiveSecondGrace_WhenRemainingIsBelowGrace()
        {
            var loot = NewLoot();

            // 117s 时地面计时仍有 3s，短于 5s 宽限
            Assert.True(loot.TryBeginOccupy(OtherPeerId, "小舞", 117f, out _));
            Assert.Equal(117f, loot.ElapsedGroundSeconds);

            loot.ReleaseOccupy(OtherPeerId, 118f);

            Assert.Equal(0L, loot.OccupiedByPeerId);
            Assert.Equal("", loot.OccupiedByName);
            // 打断后回拨到 120 - 5 = 115，保留 5 秒救场时间
            Assert.Equal(115f, loot.ElapsedGroundSeconds);
            Assert.False(loot.ShouldDespawn(122f));
            Assert.True(loot.ShouldDespawn(123f));
        }

        [Fact]
        public void ReleaseOccupy_KeepsOriginalRemaining_WhenAboveGrace()
        {
            var loot = NewLoot();

            Assert.True(loot.TryBeginOccupy(OwnerPeerId, "唐三", 100f, out _));
            Assert.Equal(100f, loot.ElapsedGroundSeconds);

            loot.ReleaseOccupy(OwnerPeerId, 105f);

            // 剩余 20s 大于 5s 宽限，不额外补贴时间
            Assert.Equal(100f, loot.ElapsedGroundSeconds);
            Assert.False(loot.ShouldDespawn(124f));
            Assert.True(loot.ShouldDespawn(125f));
        }

        [Fact]
        public void ReleaseOccupy_IgnoresStrangerButHonorsZeroAsServerForceRelease()
        {
            var loot = NewLoot();
            Assert.True(loot.TryBeginOccupy(OtherPeerId, "小舞", 40f, out _));

            loot.ReleaseOccupy(StrangerPeerId, 45f);
            Assert.Equal(OtherPeerId, loot.OccupiedByPeerId);

            loot.ReleaseOccupy(0L, 45f);
            Assert.Equal(0L, loot.OccupiedByPeerId);
            Assert.Equal("", loot.OccupiedByName);
        }

        [Fact]
        public void ReleaseOccupy_WithoutOccupation_IsHarmlessNoOp()
        {
            var loot = NewLoot();
            loot.Advance(50f);

            loot.ReleaseOccupy(OtherPeerId, 50f);

            Assert.Equal(0L, loot.OccupiedByPeerId);
            Assert.Equal(50f, loot.ElapsedGroundSeconds);
        }

        [Fact]
        public void SyncExternalState_RestoresLateJoinView_IncludingOccupationFreeze()
        {
            var loot = new CoopLootStateMachine(0L, "", 0f);

            loot.SyncExternalState(
                ownerPeerId: OwnerPeerId,
                ownerName: "唐三",
                spawnTime: 100f,
                isAbandoned: false,
                occupiedByPeerId: OtherPeerId,
                occupiedByName: "小舞",
                elapsedGroundSeconds: 90f,
                now: 500f);

            Assert.Equal(OwnerPeerId, loot.OwnerPeerId);
            Assert.Equal("唐三", loot.OwnerName);
            Assert.Equal(OtherPeerId, loot.OccupiedByPeerId);
            Assert.Equal(90f, loot.ElapsedGroundSeconds);
            // 归属保护按 SpawnTime 重新计算：500 - 100 早已超时
            Assert.False(loot.IsProtectedFor(StrangerPeerId, 500f));
            // 占用中：他人被锁、计时冻结
            Assert.False(loot.CanInteract(StrangerPeerId, 600f, out string reason));
            Assert.Contains("小舞", reason);
            Assert.False(loot.ShouldDespawn(600f));
            Assert.Equal(90f, loot.ElapsedGroundSeconds);
        }

        [Fact]
        public void Constructor_ClampsProtectAndDespawnSecondsToSaneMinimums()
        {
            var loot = new CoopLootStateMachine(OwnerPeerId, "唐三", 0f, protectSeconds: -10f, despawnSeconds: 0f);

            Assert.Equal(0f, loot.ProtectSeconds);
            Assert.Equal(1f, loot.DespawnSeconds);
            Assert.True(loot.CanInteract(OtherPeerId, 0f, out _));
            Assert.False(loot.ShouldDespawn(0.5f));
            Assert.True(loot.ShouldDespawn(1f));
        }

        // ---------- 聚环瓶 / 储环器封装决策 ----------

        [Fact]
        public void EvaluatePackage_PrefersStorageDevice_WhenCarryingBoth()
        {
            var decision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: true,
                bottleCount: 3,
                hasInventorySlot: true,
                canInteractLoot: true,
                lootBlockReasonZh: "");

            Assert.True(decision.Allowed);
            Assert.Equal(RingPackageAction.UseStorageDevice, decision.Action);
            Assert.Equal("", decision.MessageZh);
        }

        [Fact]
        public void EvaluatePackage_UsesBottle_WhenOnlyBottleAvailable()
        {
            var decision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: false,
                bottleCount: 1,
                hasInventorySlot: true,
                canInteractLoot: true,
                lootBlockReasonZh: "");

            Assert.True(decision.Allowed);
            Assert.Equal(RingPackageAction.UseBottle, decision.Action);
            Assert.Equal("", decision.MessageZh);
        }

        [Fact]
        public void EvaluatePackage_RejectsBareHandedPickup_WithoutAnyContainer()
        {
            var decision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: false,
                bottleCount: 0,
                hasInventorySlot: true,
                canInteractLoot: true,
                lootBlockReasonZh: "");

            Assert.False(decision.Allowed);
            Assert.Equal(RingPackageAction.None, decision.Action);
            Assert.Contains("不可裸手拾取", decision.MessageZh);
            Assert.Contains("按 H 原地吸收", decision.MessageZh);
            Assert.Contains("聚环瓶/储环器", decision.MessageZh);
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 5)]
        public void EvaluatePackage_RejectsFullInventory_WithoutConsumingContainers(bool hasStorageDevice, int bottleCount)
        {
            var decision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: hasStorageDevice,
                bottleCount: bottleCount,
                hasInventorySlot: false,
                canInteractLoot: true,
                lootBlockReasonZh: "");

            Assert.False(decision.Allowed);
            Assert.Equal(RingPackageAction.None, decision.Action);
            Assert.Contains("背包空间不足", decision.MessageZh);
            Assert.Contains("未消耗容器", decision.MessageZh);
        }

        [Fact]
        public void EvaluatePackage_PassesThroughOwnershipProtectionReason()
        {
            var loot = NewLoot();
            Assert.False(loot.CanInteract(OtherPeerId, 12f, out string reason));

            var decision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: true,
                bottleCount: 2,
                hasInventorySlot: true,
                canInteractLoot: false,
                lootBlockReasonZh: reason);

            Assert.False(decision.Allowed);
            Assert.Equal(RingPackageAction.None, decision.Action);
            Assert.Contains("归属保护", decision.MessageZh);
            Assert.Contains("剩余 18 秒", decision.MessageZh);
        }

        [Fact]
        public void EvaluatePackage_RejectsWhileAnotherPeerHoldsOccupyLock_ButAllowsOccupier()
        {
            var loot = NewLoot();
            Assert.True(loot.TryBeginOccupy(OtherPeerId, "小舞", 30f, out _));

            Assert.False(loot.CanInteract(StrangerPeerId, 31f, out string blocked));
            var blockedDecision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: true, bottleCount: 1, hasInventorySlot: true, canInteractLoot: false, lootBlockReasonZh: blocked);
            Assert.False(blockedDecision.Allowed);
            Assert.Contains("吸收占用中", blockedDecision.MessageZh);
            Assert.Contains("小舞", blockedDecision.MessageZh);

            Assert.True(loot.CanInteract(OtherPeerId, 31f, out string allowed));
            var allowedDecision = RingContainerRules.EvaluatePackage(
                hasStorageDevice: true, bottleCount: 1, hasInventorySlot: true, canInteractLoot: true, lootBlockReasonZh: allowed);
            Assert.True(allowedDecision.Allowed);
            Assert.Equal(RingPackageAction.UseStorageDevice, allowedDecision.Action);
        }

        // ---------- 魂骨三段掉率（万年 3% / 十万年必掉 / 魂兽王 10%，取最大档非叠加）----------
        // 拍板③（怪物年份二期 spec §1）：严格落地设计文档「万年+ 怪 3%、十万年必掉、魂兽王（3–4 词缀精英）10%」。
        // 档位边界不在本文件另写常量：一律以 MonsterScalingRules.RingTierIndex 为 oracle（单源自证见 TierOracle 用例）。

        // 用例 1（改写自旧 ShouldDropBone_UsesLowRateFor9kAndBaseRateFor10k）：三段边界 + 含等号语义
        [Theory]
        [InlineData(9999, 0f, false)]        // 千年档顶格：门槛从 9000 收紧到 10000 ⇒ 永不掉
        [InlineData(9999, 0.005f, false)]    // 旧 9 千档 0.5% 彻底退役（同一个 roll 旧代码会掉）
        [InlineData(10000, 0f, true)]        // 万年档起点
        [InlineData(10000, 0.03f, true)]     // 含等号（沿旧代码 <= 语义）
        [InlineData(10000, 0.0301f, false)]
        [InlineData(99999, 0.03f, true)]     // 万年档顶格仍是 3%
        [InlineData(99999, 0.99f, false)]
        [InlineData(100000, 1f, true)]       // 十万年档起点：必掉（含等号）
        [InlineData(100000, 0.5f, true)]
        [InlineData(1500000, 1f, true)]      // 波 A 极北精英新上限
        public void ShouldDropBone_ThreeTierBoundaries(int monsterYear, float roll01, bool expected)
        {
            Assert.Equal(expected, RingContainerRules.ShouldDropBone(monsterYear, false, 0, roll01));
        }

        // 用例 2：魂兽王档 = 精英 且 3..4 词缀，**无年份门槛**（设计稿/拍板字面，spec §9.2）
        [Theory]
        [InlineData(500, true, 3, 0.05f, true)]      // 千年精英 3 词缀就掉 10%：前期魂骨来源
        [InlineData(500, true, 3, 0.10f, true)]      // 含等号
        [InlineData(500, true, 3, 0.11f, false)]
        [InlineData(500, true, 4, 0.10f, true)]      // 上界 4
        [InlineData(500, true, 2, 0.05f, false)]     // 低于下界
        [InlineData(500, true, 5, 0.05f, false)]     // 高于上界
        [InlineData(500, false, 3, 0.05f, false)]    // 非精英不是魂兽王
        [InlineData(0, true, 4, 0.10f, true)]        // 无年份 floor 的字面后果：年份为 0 也不影响魂兽王档
        public void ShouldDropBone_BeastKing_EliteWith3or4Affixes(int monsterYear, bool elite, int affixCount, float roll01, bool expected)
        {
            Assert.Equal(expected, RingContainerRules.ShouldDropBone(monsterYear, elite, affixCount, roll01));
        }

        // 用例 3：多档命中取 max，**非叠加**
        [Fact]
        public void ShouldDropBone_MaxNotSum()
        {
            // 15000 年精英 3 词缀同时命中万年档(0.03) 与魂兽王档(0.10)：取 max = 0.10
            Assert.True(RingContainerRules.ShouldDropBone(15000, true, 3, 0.05f));
            Assert.True(RingContainerRules.ShouldDropBone(15000, true, 3, 0.10f));
            Assert.False(RingContainerRules.ShouldDropBone(15000, true, 3, 0.11f));   // 若误写成 0.13 叠加，这里会变 true
            // 十万年必掉档盖过魂兽王档
            Assert.True(RingContainerRules.ShouldDropBone(100000, true, 3, 0.5f));
            Assert.True(RingContainerRules.ShouldDropBone(100000, true, 3, 1f));
        }

        // 用例 4（改写自旧 ShouldDropBone_HonorsCustomThresholds）：服主自定义非单调值时仍取最大适用档
        [Fact]
        public void ShouldDropBone_CustomNonMonotonic_TakesMaxApplicable()
        {
            // rate10k=0.5 / rate100k=0.1：十万年怪同时命中两档，按字面取 max = 0.5（不静默改互斥）
            Assert.True(RingContainerRules.ShouldDropBone(100000, false, 0, 0.3f, 0.5f, 0.1f));
            Assert.True(RingContainerRules.ShouldDropBone(100000, false, 0, 0.5f, 0.5f, 0.1f));
            Assert.False(RingContainerRules.ShouldDropBone(100000, false, 0, 0.51f, 0.5f, 0.1f));
            // 万年档顶格只命中万年档 ⇒ 仍是 0.5
            Assert.True(RingContainerRules.ShouldDropBone(99999, false, 0, 0.5f, 0.5f, 0.1f));
            Assert.False(RingContainerRules.ShouldDropBone(99999, false, 0, 0.51f, 0.5f, 0.1f));
        }

        // 用例 5（改写自旧 ShouldDropBone_ClampsRatesIntoZeroToOne）：三率一律钳 [0,1]
        [Fact]
        public void ShouldDropBone_ClampsAllThreeRates()
        {
            // rateBeastKing=5 → 钳 1
            Assert.True(RingContainerRules.ShouldDropBone(500, true, 3, 1f, 0.03f, 1.0f, 5f));
            // rate100k=-1 → 钳 0（把万年率也压到 0，否则十万年怪还能吃万年档）
            Assert.False(RingContainerRules.ShouldDropBone(100000, false, 0, 0.0001f, 0f, -1f, 0.10f));
            // rate10k=2 → 钳 1
            Assert.True(RingContainerRules.ShouldDropBone(10000, false, 0, 1f, 2f));
            // rate10k=-1 → 钳 0 ⇒ 除非 roll 恰好为 0（含等号语义，沿旧代码，概率上不可能）否则永不掉
            Assert.False(RingContainerRules.ShouldDropBone(10000, false, 0, 0.5f, -1f));
        }

        // 用例 6：档位单源自证——判据的生效/失效切换点必须与 RingTierIndex 的档切换点逐一重合
        [Fact]
        public void ShouldDropBone_TierOracle_RingTierIndex()
        {
            Assert.Equal(2, MonsterScalingRules.RingTierIndex(9999));
            Assert.Equal(3, MonsterScalingRules.RingTierIndex(10000));
            Assert.Equal(3, MonsterScalingRules.RingTierIndex(99999));
            Assert.Equal(4, MonsterScalingRules.RingTierIndex(100000));
            Assert.Equal(5, MonsterScalingRules.RingTierIndex(1500000));

            // roll 0：只有 tier>=3 才掉 ⇒ 切换点恰在 10000
            Assert.False(RingContainerRules.ShouldDropBone(9999, false, 0, 0f));
            Assert.True(RingContainerRules.ShouldDropBone(10000, false, 0, 0f));
            // roll 0.5：万年档 0.03 不够、十万年档 1.0 够 ⇒ 切换点恰在 100000
            Assert.False(RingContainerRules.ShouldDropBone(99999, false, 0, 0.5f));
            Assert.True(RingContainerRules.ShouldDropBone(100000, false, 0, 0.5f));
        }

        // 用例 6b（年份 issue03②）：decade 全扫描 + 档边界邻域逐点对账
        // oracle 单源 = MonsterScalingRules.RingTierIndex（本用例不写任何 10000/100000 字面量）。
        [Fact]
        public void ShouldDropBone_DecadeSweepAndBoundaryNeighborhoods_MatchRingTierOracle()
        {
            var years = new System.Collections.Generic.List<int>();
            // decade 网格：d×10^k（d=1..9, k=1..7）；邻域从网格点派生，故 10^4/10^5 的 ±1/±10 自然入集
            for (int k = 1; k <= 7; k++)
            {
                long decade = 1;
                for (int i = 0; i < k; i++) decade *= 10;
                for (int d = 1; d <= 9; d++)
                {
                    long y = d * decade;
                    if (y <= int.MaxValue) years.Add((int)y);
                }
            }
            // 每个网格点 ±1/±10（含 9999/10001/9990/10010 与 99999/100001/99990/100010 等边界邻域）
            int gridCount = years.Count;
            int[] offsets = { -10, -1, 1, 10 };
            for (int i = 0; i < gridCount; i++)
            {
                foreach (int off in offsets)
                {
                    long v = (long)years[i] + off;
                    if (v >= 1 && v <= int.MaxValue) years.Add((int)v);
                }
            }
            years.Add(1500000);   // 波 A 极北精英上限（既有用例 1/10 已锁，这里纳入扫描面）

            var seen = new System.Collections.Generic.HashSet<int>();
            var tiersSeen = new System.Collections.Generic.HashSet<int>();
            foreach (int year in years)
            {
                if (!seen.Add(year)) continue;
                int tier = MonsterScalingRules.RingTierIndex(year);
                tiersSeen.Add(tier);

                // 三个判据点全由 tier 推导（默认三率：万年 0.03 / 十万年 1.0 / 魂兽王 0.10）：
                // ① roll 0.99 非精英 ⇒ 只有 tier>=4（必掉档）能过
                Assert.Equal(tier >= 4, RingContainerRules.ShouldDropBone(year, false, 0, 0.99f));
                // ② roll 0.02 非精英 ⇒ tier>=3（万年档 3%）即过
                Assert.Equal(tier >= 3, RingContainerRules.ShouldDropBone(year, false, 0, 0.02f));
                // ③ roll 0.11 精英 3 词缀 ⇒ tier<3/tier=3 的 max 率（0.10）都不够，只有 tier>=4 必掉
                Assert.Equal(tier >= 4, RingContainerRules.ShouldDropBone(year, true, 3, 0.11f));
            }

            // 扫描面自检：必须真覆盖到 tier 2/3/4/5（防“年份集合写窄了仍然全绿”）
            Assert.Contains(2, tiersSeen);
            Assert.Contains(3, tiersSeen);
            Assert.Contains(4, tiersSeen);
            Assert.Contains(5, tiersSeen);
            Assert.True(seen.Count > 200, "扫描面过窄：" + seen.Count);
        }

        // 用例 7（改写自旧 ShouldDropBone_IsAlwaysFalseBelowMinYear_EvenOnPerfectRoll）：9000-9999 永不掉
        [Fact]
        public void ShouldDropBone_NineKRetired()
        {
            Assert.False(RingContainerRules.ShouldDropBone(9000, false, 0, 0f));
            Assert.False(RingContainerRules.ShouldDropBone(9500, false, 0, 0f));
            Assert.False(RingContainerRules.ShouldDropBone(9999, false, 0, -1f));
        }

        // 用例 8：Core 默认参 == cfg 默认值 == 设计稿 3% / 必掉 / 10%（行为对账 + 源码锁单源派生）
        [Fact]
        public void CfgDefaults_MatchCoreDefaults()
        {
            int[] years = { 0, 9999, 10000, 50000, 99999, 100000, 1000000, 1500000 };
            float[] rolls = { 0f, 0.03f, 0.0301f, 0.10f, 0.11f, 0.5f, 1f };
            foreach (int year in years)
            {
                foreach (float roll in rolls)
                {
                    Assert.Equal(
                        RingContainerRules.ShouldDropBone(year, true, 3, roll, 0.03f, 1.0f, 0.10f),
                        RingContainerRules.ShouldDropBone(year, true, 3, roll));
                }
            }

            // 出厂默认值锁（数值真值：改数值必须同步设计稿与文档）
            Assert.Equal(0.03f, RingContainerRules.BoneDropRate10kDefault, 6);
            Assert.Equal(1.0f, RingContainerRules.BoneDropRate100kDefault, 6);
            Assert.Equal(0.10f, RingContainerRules.BoneDropRateBeastKingDefault, 6);

            // 单源派生锁（年份 issue03① 拍板）：默认参引用常量，禁再写第二份字面量；
            // 宿主 null 回退与 cfg 绑定默认值同理（全部指向 Core 常量）。
            string core = ReadSource("src", "Core", "CoopLootStateMachine.cs");
            Assert.Contains("float rate10k = BoneDropRate10kDefault, float rate100k = BoneDropRate100kDefault", core);
            Assert.Contains("float rateBeastKing = BoneDropRateBeastKingDefault, bool lateBiome = false)", core);
            Assert.Contains("public const float BoneDropRate10kDefault = 0.03f;", core);
            Assert.Contains("public const float BoneDropRate100kDefault = 1.0f;", core);
            Assert.Contains("public const float BoneDropRateBeastKingDefault = 0.10f;", core);

            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("BindRule(\"魂骨\", \"万年掉落率\", RingContainerRules.BoneDropRate10kDefault", plugin);
            Assert.Contains("BindRule(\"魂骨\", \"十万年掉落率\", RingContainerRules.BoneDropRate100kDefault", plugin);
            Assert.Contains("BindRule(\"魂骨\", \"魂兽王掉落率\", RingContainerRules.BoneDropRateBeastKingDefault", plugin);
            // 反向锁：BindRule 三个键不得再出现硬编码默认字面量
            Assert.DoesNotContain("BindRule(\"魂骨\", \"万年掉落率\", 0.03f", plugin);
            Assert.DoesNotContain("BindRule(\"魂骨\", \"十万年掉落率\", 1.0f", plugin);
            Assert.DoesNotContain("BindRule(\"魂骨\", \"魂兽王掉落率\", 0.10f", plugin);
        }

        // 用例 8b（年份 issue03① 拍板）：三率非有限值（NaN/±Inf）→ 回落**该档出厂默认**
        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void SanitizeDropRate_NonFiniteFallsBackToTierDefault(float bad)
        {
            Assert.Equal(RingContainerRules.BoneDropRate10kDefault,
                RingContainerRules.SanitizeDropRate(bad, RingContainerRules.BoneDropRate10kDefault));
            Assert.Equal(RingContainerRules.BoneDropRate100kDefault,
                RingContainerRules.SanitizeDropRate(bad, RingContainerRules.BoneDropRate100kDefault));
            Assert.Equal(RingContainerRules.BoneDropRateBeastKingDefault,
                RingContainerRules.SanitizeDropRate(bad, RingContainerRules.BoneDropRateBeastKingDefault));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.03f)]
        [InlineData(0.5f)]
        [InlineData(1f)]
        [InlineData(-5f)] // 有限负值不得被洗成默认（仍交给 Clamp 钳 0，语义分开）
        [InlineData(5f)]  // 有限越界值同理（Clamp 钳 1）
        public void SanitizeDropRate_FiniteValuesPassThroughUnchanged(float v)
        {
            Assert.Equal(v, RingContainerRules.SanitizeDropRate(v, 0.42f));
        }

        [Theory]
        [InlineData(10000, 0.02f)]   // 万年档
        [InlineData(10000, 0.5f)]
        [InlineData(100000, 0.5f)]   // 十万年必掉档
        [InlineData(1500000, 0.99f)]
        [InlineData(500, 0.05f)]     // 无年份档（精英魂兽王才适用）
        [InlineData(9999, 0.5f)]     // 千年永不掉
        public void ShouldDropBone_NonFiniteRatesBehaveExactlyLikeDefaults(int year, float roll)
        {
            // 反例面：NaN 直接进 Math.Clamp 会得 NaN（比较全 false ⇒ 永不掉），必须靠洗白才能回落默认。
            bool expected = RingContainerRules.ShouldDropBone(year, true, 3, roll);
            Assert.Equal(expected, RingContainerRules.ShouldDropBone(year, true, 3, roll,
                float.NaN, float.NaN, float.NaN));
            // ±Inf 混输入同理（洗白后与默认参逐位同结果）
            Assert.Equal(expected, RingContainerRules.ShouldDropBone(year, true, 3, roll,
                float.PositiveInfinity, float.NegativeInfinity, float.NaN));
        }

        [Fact]
        public void SourceLock_BoneRatesUseCoreConstantsAndWarnOnceOnNonFinite()
        {
            string bone = ReadSource("src", "SoulBone.cs");
            string drop = ExtractMethodBody(bone,
                "public static void DropBone(int year, Vector3 pos, string monsterName, long ownerPeerId = 0L, string ownerName = \"\",");

            // 宿主 null 回退必须用 Core 常量（禁第二份字面量）
            Assert.Contains("RingContainerRules.BoneDropRate10kDefault", drop);
            Assert.Contains("RingContainerRules.BoneDropRate100kDefault", drop);
            Assert.Contains("RingContainerRules.BoneDropRateBeastKingDefault", drop);
            Assert.DoesNotContain("0.03f", drop);
            Assert.DoesNotContain("0.10f", drop);

            // 一次性告警接线：调用点存在 + 辅助内「已告警就返回」与「置位」两点俱全
            Assert.Contains("WarnNonFiniteBoneRatesOnce(rate10k, rate100k, rateBeastKing);", drop);
            string warn = ExtractMethodBody(bone, "private static void WarnNonFiniteBoneRatesOnce(float rate10k, float rate100k, float rateBeastKing)");
            Assert.Contains("if (s_boneRateNonFiniteWarned) return;", warn);
            Assert.Contains("s_boneRateNonFiniteWarned = true;", warn);
            Assert.Contains("LogWarning(", warn);
            Assert.DoesNotContain("throw ", warn);
        }

        // 用例 10：百万年（tier 5）落在十万年必掉档内（拍板④确认锁，与用例 1 末行互证）
        [Fact]
        public void ShouldDropBone_MillionYear_Guaranteed()
        {
            Assert.Equal(5, MonsterScalingRules.RingTierIndex(1000000));
            Assert.True(RingContainerRules.ShouldDropBone(1000000, false, 0, 1f));
            Assert.True(RingContainerRules.ShouldDropBone(1500000, false, 0, 1f));   // 波 A 极北精英上限
        }

        // 用例 10b（2026-12-30 尘拍板）：晚生态（灰烬之地 Ashlands / 极北之地 DeepNorth）覆盖年份档 ——
        //   普通怪 = 3%（rate10k）、精英 = 100%（rate100k）；普通怪不再按「十万年+必掉」。
        [Theory]
        // 普通怪：8000 / 10000 / 100000 / 1500000 年一律 3%（含等号 <=）
        [InlineData(8000, false, 0, 0.03f, true)]
        [InlineData(10000, false, 0, 0.03f, true)]
        [InlineData(100000, false, 0, 0.03f, true)]      // 关键：十万年普通怪不再必掉（原本 1.0）
        [InlineData(1500000, false, 0, 0.03f, true)]
        [InlineData(100000, false, 0, 0.0301f, false)]
        [InlineData(1500000, false, 0, 0.5f, false)]
        // 精英：不论年份 / 词缀数一律 100%（含等号）
        [InlineData(8000, true, 0, 1f, true)]
        [InlineData(10000, true, 0, 1f, true)]
        [InlineData(100000, true, 0, 0.99f, true)]
        [InlineData(1500000, true, 2, 0.99f, true)]      // 非魂兽王词缀数也 100%（精英档压过年份与词缀）
        [InlineData(10000, true, 3, 1f, true)]
        public void ShouldDropBone_LateBiome_Normal3Pct_Elite100Pct(int monsterYear, bool elite, int affixCount, float roll01, bool expected)
        {
            Assert.Equal(expected, RingContainerRules.ShouldDropBone(monsterYear, elite, affixCount, roll01,
                lateBiome: true));
        }

        [Fact]
        public void ShouldDropBone_LateBiome_OverridesYearTier_ButNonLateBiomeUnchanged()
        {
            // 反向对照：同一个（150 万年普通怪，roll 0.5）在普通生态 = 必掉（tier>=4），在晚生态 = 不掉（3%）
            Assert.True(RingContainerRules.ShouldDropBone(1500000, false, 0, 0.5f, lateBiome: false));
            Assert.False(RingContainerRules.ShouldDropBone(1500000, false, 0, 0.5f, lateBiome: true));
            // 低年普通怪：普通生态永不掉（9999 tier2），晚生态 3% 可掉（晚生态不看年份）
            Assert.False(RingContainerRules.ShouldDropBone(9999, false, 0, 0.02f, lateBiome: false));
            Assert.True(RingContainerRules.ShouldDropBone(9999, false, 0, 0.02f, lateBiome: true));

            // 晚生态仍吃三率出厂默认常量、同样洗白非有限值 + 钳 [0,1]（不另写 0.03/1.0 字面量）
            Assert.Equal(RingContainerRules.BoneDropRate10kDefault,
                RingContainerRules.BoneDropRate10kDefault, 6);
            Assert.True(RingContainerRules.ShouldDropBone(1500000, false, 0, 0.03f, float.NaN, float.NaN, float.NaN, lateBiome: true));
            Assert.False(RingContainerRules.ShouldDropBone(1500000, false, 0, 0.0301f, float.NaN, float.NaN, float.NaN, lateBiome: true));
            Assert.True(RingContainerRules.ShouldDropBone(1500000, true, 0, 1f, float.NaN, float.NaN, float.NaN, lateBiome: true));
            // 自定义非有限/越界：rate100k=2 钳 1（精英仍必掉）；rate10k=-1 钳 0（普通怪不掉）
            Assert.True(RingContainerRules.ShouldDropBone(10000, true, 0, 1f, 0.03f, 2f, 0.10f, lateBiome: true));
            Assert.False(RingContainerRules.ShouldDropBone(10000, false, 0, 0.5f, -1f, 1.0f, 0.10f, lateBiome: true));
        }

        [Theory]
        [InlineData("Ashlands", true)]
        [InlineData("DeepNorth", true)]
        [InlineData("Meadows", false)]
        [InlineData("BlackForest", false)]
        [InlineData("Swamp", false)]
        [InlineData("Mountain", false)]
        [InlineData("Plains", false)]
        [InlineData("Mistlands", false)]
        [InlineData("Ocean", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("ashlands", false)]     // 只认 MonsterYear.BiomeKey 表键精确字面（大小写不符不猜）
        [InlineData("AshLands", false)]
        public void IsLateBiomeKey_OnlyAshlandsAndDeepNorth(string key, bool expected)
        {
            Assert.Equal(expected, RingContainerRules.IsLateBiomeKey(key));
        }

        [Fact]
        public void SourceLock_LateBiomeConstantsMatchBiomeKeyTable_AndRewardKillPassesBiomeKey()
        {
            string core = ReadSource("src", "Core", "CoopLootStateMachine.cs");
            Assert.Contains("public const string LateBiomeAshlands = \"Ashlands\";", core);
            Assert.Contains("public const string LateBiomeDeepNorth = \"DeepNorth\";", core);

            // 表键单源：两个字面量必须与 MonsterYear.BiomeKey 的表键逐字一致（改表键时这里先红）
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("Heightmap.Biome.AshLands, \"Ashlands\"", monsterYear);
            Assert.Contains("Heightmap.Biome.DeepNorth, \"DeepNorth\"", monsterYear);

            // 宿主传的是 info.BiomeKey（EnsureInfo 按怪物坐标缓存），不在这里重算 Heightmap.FindBiome
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("RingContainerRules.IsLateBiomeKey(info.BiomeKey)", plugin);
            string bone = ReadSource("src", "SoulBone.cs");
            Assert.Contains("bool lateBiome = false)", bone);
            Assert.Contains("rate10k, rate100k, rateBeastKing, lateBiome)", bone);
        }

        // 用例 11：RewardKill 必须把真实精英位与有效词缀数交下来（魂兽王档的唯一数据来源）
        [Fact]
        public void SourceLock_RewardKillPassesEliteAndAffixCount()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(plugin, "SoulBone.DropBone("));
            Assert.Contains("SoulBone.DropBone(info.Year, victim.transform.position, victim.m_name, killerPeerId, killerName,", plugin);
            Assert.Contains("info.Elite, Affix.FromCsv(info.AffixCsv).Count, RingContainerRules.IsLateBiomeKey(info.BiomeKey));", plugin);
        }

        // 用例 12：旧键彻底退役，但孤儿清理链不能跟着被删（删了旧键会永远留在玩家 cfg 里）
        [Fact]
        public void SourceLock_OldCfgKeysRetired()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.DoesNotContain("CfgBoneDropMinYear", plugin);
            Assert.DoesNotContain("CfgBoneDropRate9k", plugin);
            Assert.DoesNotContain("掉落最低年份", plugin);
            Assert.DoesNotContain("九千年掉落率", plugin);
            Assert.Contains("PruneOrphanedConfigEntries();", plugin);
            Assert.Contains("private void PruneOrphanedConfigEntries()", plugin);
        }

        // 用例 13：掷骰点唯一（全 src 恰 1 个调用点），掉骨仍只在 owner 端 RewardKill 单次结算，防双掉
        [Fact]
        public void SourceLock_DropRollOnceOnOwner()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            int total = 0;
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                total += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "ShouldDropBone(");
            }
            // 恰好 2 处文本：1 处声明（Core）+ 1 处调用（SoulBone）；多一处就是有人加了第二个掷骰点
            Assert.Equal(2, total);
            Assert.Equal(1, CountOf(ReadSource("src", "SoulBone.cs"), "ShouldDropBone("));

            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(plugin, "SoulBone.DropBone("));
            Assert.Equal(1, CountOf(plugin, "SoulRing.DropRing("));   // 环/骨同点结算，防有人把掉骨挪到别处再掉一次
        }

        // ---------------- 帮助器 ----------------

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs
            return SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(text), signature);
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
