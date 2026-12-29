using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 武魂洗练规则：固定消耗 木材×10 + 石头×10。
    // 洗练 v2（2026-12-17 尘拍板）：「已吸环不可洗练」门禁解除（被吸环玩家正是目标用户）。
    // 工单 06 起新增：三档觉醒奖池卡片规格、洗练材料实时对比、二次确认状态转移、
    // 「武魂降临结果卡」数据组装、祭坛悬停文案组装与离坛/阵亡自动关闭纯判定。
    [Collection("StaticRuntimeState")]
    public sealed class AwakenRerollRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public AwakenRerollRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------- 既有：洗练门禁 ----------

        [Fact]
        public void Cost_IsTenWoodAndTenStone()
        {
            Assert.Equal(10, AwakenRerollRules.RerollWoodCost);
            Assert.Equal(10, AwakenRerollRules.RerollStoneCost);
            Assert.Equal("Wood", AwakenRerollRules.RerollWoodPrefab);
            Assert.Equal("Stone", AwakenRerollRules.RerollStonePrefab);
        }

        [Fact]
        public void AwakenedReadOnlySoul_CannotReroll()
        {
            string reason;
            bool ok = AwakenRerollRules.CanReroll(true, true, 0, false, 99, 99, out reason);

            Assert.False(ok);
            Assert.Contains("只读", reason);
        }

        [Fact]
        public void NotAwakened_CannotReroll()
        {
            string reason;
            bool ok = AwakenRerollRules.CanReroll(false, false, 0, false, 99, 99, out reason);

            Assert.False(ok);
            Assert.Contains("尚未觉醒", reason);
        }

        [Fact]
        public void RingAbsorbed_NoLongerBlocksReroll_GateLifted()
        {
            // 洗练 v2（2026-12-17 尘拍板）：已吸环玩家可洗（无论旧 cfg `吸环后允许洗练` 开或关）
            string reason;
            Assert.True(AwakenRerollRules.CanReroll(true, false, 1, false, 99, 99, out reason));
            Assert.Equal("", reason);
            Assert.True(AwakenRerollRules.CanReroll(true, false, 9, false, 10, 10, out reason));
            Assert.Equal("", reason);
            // 反向：材料不足仍拒（且不给环保留旧原因的文案）
            Assert.False(AwakenRerollRules.CanReroll(true, false, 9, false, 9, 10, out reason));
            Assert.Contains("材料不足", reason);
            Assert.DoesNotContain("已吸收魂环", reason);
        }

        [Fact]
        public void RingAbsorbed_Allowed_WhenHostUnlockedTheRule()
        {
            string reason;
            Assert.True(AwakenRerollRules.CanReroll(true, false, 3, true, 10, 10, out reason));
            Assert.Equal("", reason);
        }

        [Fact]
        public void NotEnoughWood_BlocksReroll_WithMaterialReason()
        {
            string reason;
            bool ok = AwakenRerollRules.CanReroll(true, false, 0, false, 9, 10, out reason);

            Assert.False(ok);
            Assert.Contains("材料不足", reason);
            Assert.Contains("木材×10", reason);
            Assert.Contains("石头×10", reason);
        }

        [Fact]
        public void NotEnoughStone_BlocksReroll()
        {
            string reason;
            Assert.False(AwakenRerollRules.CanReroll(true, false, 0, false, 10, 9, out reason));
            Assert.Contains("材料不足", reason);
        }

        [Fact]
        public void ExactlyTenAndTen_IsEnough()
        {
            string reason;
            Assert.True(AwakenRerollRules.CanReroll(true, false, 0, false, 10, 10, out reason));
            Assert.Equal("", reason);
        }

        [Fact]
        public void ReadOnlyWinsOverRingGate()
        {
            // 只读保护是最高优先级：即使环数与材料都满足也必须拒绝，避免未来版本档被写坏
            string reason;
            Assert.False(AwakenRerollRules.CanReroll(true, true, 0, true, 999, 999, out reason));
            Assert.Contains("只读", reason);
        }

        [Fact]
        public void CostText_MatchesTheAdvertisedPrice()
        {
            Assert.Equal("木材×10 + 石头×10", AwakenRerollRules.CostTextZh);
        }

        // ---------- 工单 06：洗练材料实时对比 ----------

        [Fact]
        public void MaterialCheck_EnoughAtExactlyTenAndTen()
        {
            var check = AwakenRerollRules.CompareMaterials(10, 10);

            Assert.True(check.IsEnough);
            Assert.Equal(0, check.WoodMissing);
            Assert.Equal(0, check.StoneMissing);
            Assert.Equal("木材 10/10、石头 10/10", check.CompareTextZh);
            Assert.Equal("", check.ShortageTextZh);
        }

        [Fact]
        public void MaterialCheck_ShortageComputesExactMissingAmounts()
        {
            var check = AwakenRerollRules.CompareMaterials(7, 9);

            Assert.False(check.IsEnough);
            Assert.Equal(3, check.WoodMissing);
            Assert.Equal(1, check.StoneMissing);
            Assert.Equal("木材 7/10、石头 9/10", check.CompareTextZh);
            Assert.Equal("还差 木材×3、石头×1", check.ShortageTextZh);
        }

        [Fact]
        public void MaterialCheck_SingleShortage_ListsOnlyThatMaterial()
        {
            Assert.Equal("还差 木材×4", AwakenRerollRules.CompareMaterials(6, 10).ShortageTextZh);
            Assert.Equal("还差 石头×2", AwakenRerollRules.CompareMaterials(10, 8).ShortageTextZh);
        }

        [Fact]
        public void MaterialCheck_OverflowCounts_ShowAsIsAndStayClickable()
        {
            // 超出需求数量的持有也要如实展示（如 15/10），且不影响可点状态
            var check = AwakenRerollRules.CompareMaterials(15, 12);

            Assert.True(check.IsEnough);
            Assert.Equal("木材 15/10、石头 12/10", check.CompareTextZh);
        }

        // ---------- 工单 06：二次确认状态转移 ----------

        [Fact]
        public void ConfirmFlow_RequestThenCancel_ReturnsIdleWithZeroCommit()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            Assert.True(flow.RequestConfirm());
            Assert.True(flow.IsPending);

            Assert.True(flow.Cancel()); // 取消：零消耗，状态复位

            Assert.Equal(AwakenRerollRules.RerollConfirmFlow.Stage.Idle, flow.Current);
            Assert.False(flow.IsPending);
        }

        [Fact]
        public void ConfirmFlow_RequestThenConfirmWithGatePassed_Commits()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            flow.RequestConfirm();
            Assert.True(flow.Confirm(true));

            Assert.Equal(AwakenRerollRules.RerollConfirmFlow.Stage.Committed, flow.Current);
            Assert.False(flow.IsPending);
        }

        [Fact]
        public void ConfirmFlow_GateFailed_ResetsToIdleAndDoesNotCommit()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            flow.RequestConfirm();
            Assert.False(flow.Confirm(false));

            Assert.Equal(AwakenRerollRules.RerollConfirmFlow.Stage.Idle, flow.Current);
        }

        [Fact]
        public void ConfirmFlow_NoActionAllowedWithoutPending()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            Assert.False(flow.Cancel());
            Assert.False(flow.Confirm(true));
            Assert.Equal(AwakenRerollRules.RerollConfirmFlow.Stage.Idle, flow.Current);
        }

        [Fact]
        public void ConfirmFlow_DoubleRequest_IsRejectedWhilePending()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            Assert.True(flow.RequestConfirm());
            Assert.False(flow.RequestConfirm()); // 已挂起时不允许重复挂起
        }

        [Fact]
        public void ConfirmFlow_Reset_ClearsCommittedStateForNextReroll()
        {
            var flow = new AwakenRerollRules.RerollConfirmFlow();

            flow.RequestConfirm();
            flow.Confirm(true);
            flow.Reset();

            Assert.Equal(AwakenRerollRules.RerollConfirmFlow.Stage.Idle, flow.Current);
            Assert.True(flow.RequestConfirm()); // 下次洗练可再次进入确认
        }

        // ---------- 工单 06：三档觉醒奖池卡片规格 ----------

        [Fact]
        public void PoolSpecs_RandomPoolCovers49NonBlacklistedSouls()
        {
            var spec = AwakenRerollRules.AwakenPoolSpecs.RandomPool;

            Assert.Equal(49, spec.Total);
            Assert.Equal(20, spec.WeaponCount);
            Assert.Equal(21, spec.BeastCount);
            Assert.Equal(8, spec.BossCount);
            Assert.Equal(spec.Total, spec.WeaponCount + spec.BeastCount + spec.BossCount);
        }

        [Fact]
        public void PoolSpecs_BeastPoolTotals21NoBoss()
        {
            var spec = AwakenRerollRules.AwakenPoolSpecs.BeastPool;

            Assert.Equal(21, spec.Total);
            Assert.Equal(21, spec.BeastCount);
            Assert.Equal(0, spec.BossCount);
            Assert.Equal("beast", spec.CategoryArg);
        }

        [Fact]
        public void PoolSpecs_WeaponPoolTotals20()
        {
            var spec = AwakenRerollRules.AwakenPoolSpecs.WeaponPool;

            Assert.Equal(20, spec.Total);
            Assert.Equal(20, spec.WeaponCount);
            Assert.Equal(0, spec.BeastCount);
            Assert.Equal(0, spec.BossCount);
        }

        [Fact]
        public void PoolSpecs_RandomPoolWeighting_SumsTo100()
        {
            int sum = AwakenRerollRules.AwakenPoolSpecs.RandomWeaponPct
                + AwakenRerollRules.AwakenPoolSpecs.RandomBeastPct
                + AwakenRerollRules.AwakenPoolSpecs.RandomBossPct;

            Assert.Equal(100, sum);
        }

        [Fact]
        public void PoolSpecs_WeaponTierNote_StatesOneTimeRollAtAwakening()
        {
            string note = AwakenRerollRules.AwakenPoolSpecs.WeaponTierNoteZh;

            Assert.Contains("一次性随机确定", note);
            Assert.Contains("觉醒", note);
        }

        [Fact]
        public void PoolSpecs_PickCategoryForDirectPools_PassesThroughCategoryArg()
        {
            Assert.Equal("random", AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(
                AwakenRerollRules.AwakenPoolSpecs.RandomPool, 42));
            Assert.Equal("beast", AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(
                AwakenRerollRules.AwakenPoolSpecs.BeastPool, 7));
            Assert.Equal("weapon", AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(
                AwakenRerollRules.AwakenPoolSpecs.WeaponPool, 5));
        }

        [Fact]
        public void PoolSpecs_Cards_ExposeAllThreeTiersInOrder()
        {
            var cards = AwakenRerollRules.AwakenPoolSpecs.Cards;

            Assert.Equal(3, cards.Length);
            Assert.Equal("random", cards[0].PoolId);
            Assert.Equal("beast", cards[1].PoolId);
            Assert.Equal("weapon", cards[2].PoolId);
        }

        // ---------- 工单 10：定向兽池去 Boss 契约（尘拍板：键 2 纯兽 21，永不出 S01~S08） ----------

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(7)]
        [InlineData(21)]
        public void PoolSpecs_BeastPool_NeverPicksBossCategory_Over8000Draws(int uniformIndex)
        {
            var spec = AwakenRerollRules.AwakenPoolSpecs.BeastPool;
            var rng = new Random(20261125 + uniformIndex);

            // 契约一：卡片抽取索引永远直传为 beast 类别（物理上不可能出 boss 桶）
            for (int i = 0; i < 8000; i++)
            {
                string category = AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(
                    spec, rng.Next(spec.Total));
                Assert.Equal("beast", category);
            }

            // 契约二：beast 类别实抽 8000 次，Category 恒 beast，且永不命中 S01~S08 Boss 武魂
            var bossIds = new HashSet<string>(StringComparer.Ordinal) { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };
            for (int i = 0; i < 8000; i++)
            {
                var def = WuhunData.Roll("beast", () => 0f, n => rng.Next(n));
                Assert.NotNull(def);
                Assert.Equal("beast", def.Category);
                Assert.False(bossIds.Contains(def.Id), def.Id + " 不应从定向兽池抽出 Boss 武魂");
            }
        }

        // ---------- 工单 06：武魂降临结果卡数据组装 ----------

        [Fact]
        public void ResultCard_WeaponSoul_ShowsSoulNameAndFixedVisualTier()
        {
            var card = AwakenRerollRules.AwakenResultCard.Build("W01", "weapon", 2);

            Assert.NotNull(card);
            Assert.Equal("铁剑", card.SoulName);
            Assert.Equal("weapon", card.SoulCategory);
            Assert.Equal("器武魂", card.CategoryNameZh);
            Assert.Equal("铁剑", card.VisualTierNameZh);
            Assert.Contains("一次性随机确定", card.TierNoteZh);
        }

        [Fact]
        public void ResultCard_BeastSoul_UsesSoulBodyAsVisual_WithNoTierNote()
        {
            var card = AwakenRerollRules.AwakenResultCard.Build("B01", "beast", 0);

            Assert.NotNull(card);
            Assert.Equal("疾风狼", card.SoulName);
            Assert.Equal("兽武魂", card.CategoryNameZh);
            Assert.Equal("疾风狼", card.VisualTierNameZh);
            Assert.Equal("", card.TierNoteZh);
        }

        [Fact]
        public void ResultCard_BossSoul_ShowsBossCategory()
        {
            var card = AwakenRerollRules.AwakenResultCard.Build("S01", "boss", 0);

            Assert.NotNull(card);
            Assert.Equal("赤血灵鹿", card.SoulName);
            Assert.Equal("Boss 兽武魂", card.CategoryNameZh);
            Assert.Equal("赤血灵鹿", card.VisualTierNameZh);
        }

        [Fact]
        public void ResultCard_EmptySoulId_ReturnsNull()
        {
            Assert.Null(AwakenRerollRules.AwakenResultCard.Build("", "weapon", 0));
            Assert.Null(AwakenRerollRules.AwakenResultCard.Build(null, "beast", 0));
        }

        [Fact]
        public void ResultCard_EmptyCategory_FallsBackToCsvCategory()
        {
            var card = AwakenRerollRules.AwakenResultCard.Build("W01", "", 0);

            Assert.NotNull(card);
            Assert.Equal("weapon", card.SoulCategory);
            Assert.Equal("木剑", card.SoulName);
            Assert.Equal("木剑", card.VisualTierNameZh);
        }

        // ---------- 工单 06：祭坛世界悬停文案组装（含 $KEY_Use 占位） ----------

        [Fact]
        public void AltarHover_NotAwakened_ShowsKeyUsePlaceholder()
        {
            string text = AwakenRerollRules.ComposeAltarHoverText(false, false, 0, false, 0, 0);

            Assert.Contains("$KEY_Use", text);
            // S13：显示名单源统一为「武魂祭坛」（尘 2026-12-17 拍板）；旧名不得再出现
            Assert.Contains("武魂祭坛", text);
            Assert.DoesNotContain("觉醒祭坛", text);
        }

        [Fact]
        public void AltarHover_Awakened_MentionsWuhunAltarAndRerollV2Hint()
        {
            // S16（2026-12-17 尘拍板）：【清空武魂】按钮已删，悬停改提洗练 v2 后果（不得再提旧按钮）。
            string canReroll = AwakenRerollRules.ComposeAltarHoverText(true, false, 0, false, 7, 9);
            Assert.Contains("武魂祭坛", canReroll);
            Assert.Contains(AwakenRerollRules.RerollV2HintZh, canReroll);
            Assert.Contains("清空全部魂环", canReroll);
            Assert.Contains("等级高于 10 钳回 10", canReroll);
            Assert.Contains("木材 7/10、石头 9/10", canReroll);
            Assert.DoesNotContain("清空武魂", canReroll);

            // 已吸环（allowAfterRing=false）不再阻塞：不显示环数拒绝，但仍需材料满足
            string ringAbsorbed = AwakenRerollRules.ComposeAltarHoverText(true, false, 1, false, 99, 99);
            Assert.DoesNotContain("已吸收魂环", ringAbsorbed);
            Assert.Contains("武魂祭坛", ringAbsorbed);
            Assert.Contains(AwakenRerollRules.RerollV2HintZh, ringAbsorbed);
            Assert.DoesNotContain("清空武魂", ringAbsorbed);
            Assert.DoesNotContain("觉醒祭坛", ringAbsorbed);

            // 英文模式同样提示（L.UseEnglish 切换）
            try
            {
                L.UseEnglish = true;
                string en = AwakenRerollRules.ComposeAltarHoverText(true, false, 1, false, 99, 99);
                Assert.Contains(AwakenAltarNaming.DisplayNameEn, en);
                Assert.Contains(AwakenRerollRules.RerollV2HintEn, en);
                Assert.DoesNotContain("Clear Soul", en);
            }
            finally { L.UseEnglish = false; }
        }

        [Fact]
        public void AltarHover_Awakened_ShowsLiveMaterialCompare()
        {
            string text = AwakenRerollRules.ComposeAltarHoverText(true, false, 0, false, 7, 9);

            Assert.Contains("$KEY_Use", text);
            Assert.Contains("木材 7/10、石头 9/10", text);
        }

        [Fact]
        public void AltarHover_RingAbsorbed_NoBlockReason()
        {
            // 洗练 v2：有环不再是阻塞原因（旧锁 AltarHover_RingLocked_ShowsBlockReason 按 2026-12-17 拍板作废）
            string text = AwakenRerollRules.ComposeAltarHoverText(true, false, 1, false, 99, 99);

            Assert.DoesNotContain("已吸收魂环", text);
            Assert.DoesNotContain("<color=#8C939B>" + AwakenRerollRules.ReasonNoMaterialsZh, text);
            Assert.Contains("木材 99/10、石头 99/10", text);
        }

        [Fact]
        public void AltarHover_NotEnoughMaterials_ShowsShortageReason()
        {
            string text = AwakenRerollRules.ComposeAltarHoverText(true, false, 0, false, 5, 12);

            Assert.Contains("材料不足", text);
            Assert.Contains("木材 5/10、石头 12/10", text);
        }

        // ---------- 工单 06：离坛/阵亡自动关闭纯判定 ----------

        [Fact]
        public void AutoClose_AtExactlySixMeters_StaysOpen()
        {
            Assert.False(AwakenRerollRules.ShouldAutoClose(true, 6.0f, false));
        }

        [Fact]
        public void AutoClose_JustUnderSixMeters_StaysOpen()
        {
            Assert.False(AwakenRerollRules.ShouldAutoClose(true, 5.999f, false));
        }

        [Fact]
        public void AutoClose_BeyondSixMeters_Closes()
        {
            Assert.True(AwakenRerollRules.ShouldAutoClose(true, 6.001f, false));
        }

        [Fact]
        public void AutoClose_WithoutAltar_Closes()
        {
            // 纯规则语义：没有祭坛坐标时按离坛处理（面板层仅在「从祭坛打开」时携带坐标调用）
            Assert.True(AwakenRerollRules.ShouldAutoClose(false, 0f, false));
        }

        [Fact]
        public void AutoClose_DeadPlayer_ClosesEvenAtAltar()
        {
            Assert.True(AwakenRerollRules.ShouldAutoClose(true, 0f, true));
        }

        [Fact]
        public void AutoClose_AliveNearAltar_StaysOpen()
        {
            Assert.False(AwakenRerollRules.ShouldAutoClose(true, 3.2f, false));
        }

        // ---------- dd_awakenpanel 调试开关（带 autoCloseDisabled 的四参形） ----------

        [Fact]
        public void AutoClose_DebugSwitch_DisabledSkipsDistanceAndMissingAltarGates()
        {
            // “无论如何位置都不关”：远离祭坛 / 甚至没有祭坛坐标
            Assert.False(AwakenRerollRules.ShouldAutoClose(true, 999f, false, true));
            Assert.False(AwakenRerollRules.ShouldAutoClose(false, 0f, false, true));
            Assert.False(AwakenRerollRules.ShouldAutoClose(true, 6.001f, false, true));
        }

        [Fact]
        public void AutoClose_DebugSwitch_DisabledStillClosesOnDeath()
        {
            // 测试开关不得把面板钉在屏幕上：阵亡必须仍收起
            Assert.True(AwakenRerollRules.ShouldAutoClose(true, 0f, true, true));
            Assert.True(AwakenRerollRules.ShouldAutoClose(false, 100f, true, true));
        }

        [Fact]
        public void AutoClose_DebugSwitchOff_EqualsLegacyThreeArgumentForm()
        {
            // 正式路径传 false ⇒ 与三参形逐字同义（防四参形引入回归）
            float[] distances = { 0f, 3.2f, 5.999f, 6.0f, 6.001f, 999f };
            bool[] altars = { true, false };
            bool[] deads = { true, false };
            for (int a = 0; a < altars.Length; a++)
                for (int d = 0; d < deads.Length; d++)
                    for (int i = 0; i < distances.Length; i++)
                        Assert.Equal(
                            AwakenRerollRules.ShouldAutoClose(altars[a], distances[i], deads[d]),
                            AwakenRerollRules.ShouldAutoClose(altars[a], distances[i], deads[d], false));
        }

        // ---------- 洗练 v2（2026-12-17 尘拍板）：二次确认正文逐项写明新后果 ----------

        [Fact]
        public void RerollConfirmBodyV2_ListsEveryNewConsequence_AndIrreversible()
        {
            string zh = AwakenRerollRules.ConfirmBodyV2Zh;
            Assert.Contains("木材×10 + 石头×10", zh);   // 材料消耗
            Assert.Contains("不可撤销", zh);              // 不可逆
            Assert.Contains("随机换新武魂", zh);           // 随机换武魂
            Assert.Contains("契合度减半", zh);             // 契合减半
            Assert.Contains("洗练次数 +1", zh);           // 洗练次数+1
            Assert.Contains("清空全部魂环", zh);           // 清魂环
            Assert.Contains("全部魂技（含真身槽）", zh);     // 清技能含 slot7
            Assert.Contains("冷却", zh);                   // 清冷却
            Assert.Contains("等级高于 10 钳回 10", zh);     // 钳 10
            Assert.Contains("低于 10 不变", zh);           // 低于 10 不动
            Assert.Contains("正在武魂真身会立即退出", zh);   // 先退真身
            // [规格同步 · 2026-12-23 成长路线B2] 洗练清当前武魂成长路线（spec §9 B2 + Q15 推荐：加一条 bullet）
            Assert.Contains("· 清空当前武魂的成长路线", zh);
            Assert.Contains("成长路线", AwakenRerollRules.RerollV2HintZh);

            string en = AwakenRerollRules.ConfirmBodyV2En;
            Assert.Contains("Wood x10 + Stone x10", en);
            Assert.Contains("irreversible", en);
            Assert.Contains("New random soul", en);
            Assert.Contains("mastery halved", en);
            Assert.Contains("reroll count +1", en);
            Assert.Contains("All rings", en);
            Assert.Contains("all skills (incl. true-body slot)", en);
            Assert.Contains("Level above 10 clamped to 10", en);
            Assert.Contains("below 10 unchanged", en);
            Assert.Contains("Active true body ends immediately", en);
            Assert.Contains("growth route", en);
            Assert.Contains("growth route", AwakenRerollRules.RerollV2HintEn);
        }

        [Fact]
        public void RerollConfirmBodyV2_FollowsLanguageSwitch()
        {
            try
            {
                L.UseEnglish = false;
                Assert.Equal(AwakenRerollRules.ConfirmBodyV2Zh, AwakenRerollRules.ConfirmBodyV2);
                L.UseEnglish = true;
                Assert.Equal(AwakenRerollRules.ConfirmBodyV2En, AwakenRerollRules.ConfirmBodyV2);
            }
            finally { L.UseEnglish = false; }
        }

        [Fact]
        public void RerollConfirmBodyV2_DoesNotMentionRemovedClearSoulButton()
        {
            // 尘 2026-12-17 08:1x：【清空武魂】按钮删——确认正文与悬停提示不得再提它
            Assert.DoesNotContain("清空武魂", AwakenRerollRules.ConfirmBodyV2Zh);
            Assert.DoesNotContain("清空武魂", AwakenRerollRules.ConfirmBodyV2En);
            Assert.DoesNotContain("清空武魂", AwakenRerollRules.RerollV2HintZh);
            Assert.DoesNotContain("清空武魂", AwakenRerollRules.RerollV2HintEn);
        }
    }
}
