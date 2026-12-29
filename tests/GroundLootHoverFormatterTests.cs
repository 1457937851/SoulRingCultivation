using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 07：地面掉落三态悬停与三容器/封存魂环 Tooltip 的纯格式化契约
    // 态 1 他人吸收占用（优先）> 态 2 他人 30s 归属保护 > 态 3 可交互三行（名称/上限预警/动态热键操作）
    [Collection("StaticRuntimeState")]
    public sealed class GroundLootHoverFormatterTests : IDisposable
    {
        private const long OwnerPeer = 1001L;
        private const long LocalPeer = 2002L;
        private const long OtherPeer = 3003L;

        private readonly bool _origEnglish;

        public GroundLootHoverFormatterTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static GroundLootHoverInput NewRingInput(CoopLootStateMachine sm, float now,
            int year = 12000, string affixCsv = "", float nextRingCap = 12000f, int ringsAbsorbed = 3,
            bool hasStorage = false, int bottles = 0,
            string absorbLabel = "H", string interactLabel = "E", string abandonLabel = "LShift+E")
        {
            return new GroundLootHoverInput
            {
                State = sm,
                LocalPeerId = LocalPeer,
                Now = now,
                Year = year,
                RingAffixCsv = affixCsv,
                IsBone = false,
                NextRingCap = nextRingCap,
                RingsAbsorbed = ringsAbsorbed,
                HasStorageDevice = hasStorage,
                BottleCount = bottles,
                AbsorbKeyLabel = absorbLabel,
                InteractKeyLabel = interactLabel,
                AbandonKeyLabel = abandonLabel,
            };
        }

        private static GroundLootHoverInput NewBoneInput(CoopLootStateMachine sm, float now,
            int year = 15000, string slot = "armL", string specialIds = "fire",
            int equippedSameSlotYear = 0, string absorbLabel = "H",
            string interactLabel = "E", string abandonLabel = "LShift+E")
        {
            return new GroundLootHoverInput
            {
                State = sm,
                LocalPeerId = LocalPeer,
                Now = now,
                Year = year,
                IsBone = true,
                BoneSlot = slot,
                BoneSpecialIds = specialIds,
                EquippedSameSlotYear = equippedSameSlotYear,
                NextRingCap = 12000f,
                RingsAbsorbed = 3,
                HasStorageDevice = false,
                BottleCount = 0,
                AbsorbKeyLabel = absorbLabel,
                InteractKeyLabel = interactLabel,
                AbandonKeyLabel = abandonLabel,
            };
        }

        // ---------- 三态判定 ----------

        [Fact]
        public void DecideState_OtherOccupyWithNameTakesPriorityOverProtection()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            sm.SyncExternalState(OwnerPeer, "唐三", 0f, false, OtherPeer, "戴沐白", 0f, 5f);

            Assert.Equal(GroundLootHoverState.OccupiedByOther,
                GroundLootHoverFormatter.DecideState(NewRingInput(sm, 10f)));
        }

        [Fact]
        public void DecideState_OccupyByPeerWithEmptyNameFallsThroughToProtection()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            sm.SyncExternalState(OwnerPeer, "唐三", 0f, false, OtherPeer, "", 0f, 5f);

            Assert.Equal(GroundLootHoverState.ProtectedByOther,
                GroundLootHoverFormatter.DecideState(NewRingInput(sm, 10f)));
        }

        [Fact]
        public void DecideState_OwnOccupyIsNotOtherOccupy()
        {
            var sm = new CoopLootStateMachine(LocalPeer, "尘", 0f);
            sm.SyncExternalState(LocalPeer, "尘", 0f, false, LocalPeer, "尘", 0f, 5f);

            Assert.Equal(GroundLootHoverState.Interactive,
                GroundLootHoverFormatter.DecideState(NewRingInput(sm, 10f)));
        }

        [Fact]
        public void DecideState_OtherProtectionActive_AndExpiryFallsToInteractive()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);

            Assert.Equal(GroundLootHoverState.ProtectedByOther,
                GroundLootHoverFormatter.DecideState(NewRingInput(sm, 29.9f)));
            Assert.Equal(GroundLootHoverState.Interactive,
                GroundLootHoverFormatter.DecideState(NewRingInput(sm, 30f)));
        }

        [Fact]
        public void DecideState_NoOwnerOrAbandonedIsInteractive()
        {
            var noOwner = new CoopLootStateMachine(0L, "", 0f);
            Assert.Equal(GroundLootHoverState.Interactive,
                GroundLootHoverFormatter.DecideState(NewRingInput(noOwner, 5f)));

            var abandoned = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            abandoned.SyncExternalState(OwnerPeer, "唐三", 0f, true, 0L, "", 0f, 5f);
            Assert.Equal(GroundLootHoverState.Interactive,
                GroundLootHoverFormatter.DecideState(NewRingInput(abandoned, 5f)));
        }

        // ---------- 态 1 / 态 2 整行输出 ----------

        [Fact]
        public void FormatHover_OtherOccupyShowsAbsorbingLineOnly()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            sm.SyncExternalState(OwnerPeer, "唐三", 0f, false, OtherPeer, "戴沐白", 0f, 5f);

            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));

            Assert.Contains("吸收占用中：戴沐白", text);
            Assert.DoesNotContain("归属：", text);
            Assert.DoesNotContain("\n", text);
        }

        [Fact]
        public void FormatHover_ReleaseOccupyRestoresProtectionLine()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            sm.SyncExternalState(OwnerPeer, "唐三", 0f, false, OtherPeer, "戴沐白", 0f, 5f);

            string occupied = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));
            Assert.Contains("吸收占用中：戴沐白", occupied);

            sm.ReleaseOccupy(OtherPeer, 10f);
            string restored = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));
            Assert.Contains("归属：唐三", restored);
            Assert.Contains("[锁定]", restored);
            Assert.DoesNotContain("吸收占用中", restored);
        }

        [Fact]
        public void FormatHover_ProtectionCountdownRoundsUpSeconds()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);

            // 剩余 5.8s 向上取整显示 6s，避免「剩余 5s」却仍被拦
            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 24.2f));

            Assert.Contains("归属：唐三（剩余 6s）", text);
            Assert.Contains("[锁定]", text);
            Assert.DoesNotContain("\n", text);
        }

        // ---------- 态 3：三行结构 ----------

        [Fact]
        public void FormatHover_InteractiveRingSplitsIntoThreeLines()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);

            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 45f)); // 保护期已过
            string[] lines = text.Split('\n');

            Assert.Equal(3, lines.Length);
            Assert.Contains("魂环·12000年", lines[0]);
            Assert.Contains("安全", lines[1]);
            Assert.Contains("原地吸收", lines[2]);
        }

        [Fact]
        public void FormatHover_RingLine1_YearColoredNameWithAffixDetail()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, year: 12000, affixCsv: "flame,frost"));

            string[] lines = text.Split('\n');
            // 1.2 万年 = 万年档（S19 ③ 起与魂环本体同源：墨黑 #09060F）
            Assert.Contains("<color=#09060F>魂环·12000年</color>", lines[0]);
            Assert.Contains("词缀：烈焰·冰霜", lines[0]);
        }

        [Fact]
        public void FormatHover_RingAtCapBoundary_GreenSafe()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, year: 12000, nextRingCap: 12000f, ringsAbsorbed: 3));

            string[] lines = text.Split('\n');
            Assert.Contains("#7FE27F", lines[1]);
            Assert.Contains("安全：12,000 年 ≤ 第 4 环上限 12,000 年", lines[1]);
            Assert.DoesNotContain("越级", lines[1]);
        }

        [Fact]
        public void FormatHover_RingOverCap_RedOverlevelWithShockWarning()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, year: 12001, nextRingCap: 12000f, ringsAbsorbed: 3));

            string[] lines = text.Split('\n');
            Assert.Contains("#FF6B6B", lines[1]);
            Assert.Contains("越级超限：12,001 年 > 第 4 环上限 12,000 年（强吸将触发 4 轮灵魂震荡）", lines[1]);
        }

        // ---------- 态 3：容器封装提示 ----------

        [Fact]
        public void FormatHover_PackageLine_StoragePreferredWhenBothAvailable()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, hasStorage: true, bottles: 2));

            string[] lines = text.Split('\n');
            Assert.Contains("<color=#7FE27F>储环器（优先不耗）</color>/<color=#B8C0C8>聚环瓶（消耗 1 瓶）</color>封装", lines[2]);
        }

        [Fact]
        public void FormatHover_PackageLine_BottleOnlyWhenNoStorage()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, hasStorage: false, bottles: 2));

            string[] lines = text.Split('\n');
            Assert.Contains("<color=#7FE27F>聚环瓶（消耗 1 瓶）</color>封装", lines[2]);
            Assert.DoesNotContain("储环器", lines[2]);
        }

        [Fact]
        public void FormatHover_PackageLine_GreyHintWhenNoContainer()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewRingInput(sm, 5f, hasStorage: false, bottles: 0));

            string[] lines = text.Split('\n');
            Assert.Contains("<color=#B8C0C8>[E] 无容器可封装（需储环器或聚环瓶）</color>", lines[2]);
            Assert.DoesNotContain("储环器（优先不耗）", lines[2]);
            Assert.DoesNotContain("聚环瓶（消耗 1 瓶）", lines[2]);
        }

        // ---------- 态 3：放弃归属与动态热键 ----------

        [Fact]
        public void FormatHover_OwnProtectionAppendsAbandonHint()
        {
            var sm = new CoopLootStateMachine(LocalPeer, "尘", 0f);
            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));

            string[] lines = text.Split('\n');
            Assert.Equal(3, lines.Length);
            Assert.Contains("<b>LShift+E</b>", lines[2]);
            Assert.Contains("放弃归属", lines[2]);
        }

        [Fact]
        public void FormatHover_OtherOwnerProtectionHasNoAbandonHint()
        {
            var sm = new CoopLootStateMachine(OwnerPeer, "唐三", 0f);
            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));

            Assert.DoesNotContain("放弃归属", text);
        }

        [Fact]
        public void FormatHover_AbandonedOwnLootHasNoAbandonHint()
        {
            var sm = new CoopLootStateMachine(LocalPeer, "尘", 0f);
            sm.SyncExternalState(LocalPeer, "尘", 0f, true, 0L, "", 0f, 5f);

            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f));
            Assert.DoesNotContain("放弃归属", text);
        }

        [Fact]
        public void FormatHover_DynamicKeyLabelsAreRenderedInBrackets()
        {
            var sm = new CoopLootStateMachine(LocalPeer, "尘", 0f);
            string text = GroundLootHoverFormatter.FormatHover(NewRingInput(sm, 10f,
                hasStorage: true, absorbLabel: "F6", interactLabel: "Q", abandonLabel: "Ctrl+Z"));

            string[] lines = text.Split('\n');
            Assert.Contains("<b>F6</b>", lines[2]);
            Assert.Contains("<b>Q</b>", lines[2]);
            Assert.Contains("<b>Ctrl+Z</b>", lines[2]);
            Assert.Contains("原地吸收", lines[2]);
            Assert.Contains("放弃归属", lines[2]);
        }

        // ---------- 态 3：魂骨三行 ----------

        [Fact]
        public void FormatHover_BoneLine1_YearSlotBaseAndSpecial()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewBoneInput(sm, 5f, year: 15000, slot: "armL", specialIds: "fire"));

            string[] lines = text.Split('\n');
            Assert.Equal(3, lines.Length);
            Assert.Contains("<color=#09060F>魂骨·左臂骨·15000年</color>", lines[0]);
            Assert.Contains("生命+", lines[0]);
            Assert.Contains("伤害+", lines[0]);
            Assert.Contains("特殊：烈焰", lines[0]);
        }

        [Fact]
        public void FormatHover_BoneLine2_UnequippedSlotGreenFuseHint()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewBoneInput(sm, 5f, equippedSameSlotYear: 0));

            string[] lines = text.Split('\n');
            Assert.Contains("#7FE27F", lines[1]);
            Assert.Contains("部位：左臂骨 · 未装备（可融合）", lines[1]);
        }

        [Fact]
        public void FormatHover_BoneLine2_HigherThanEquippedReplaceHint()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewBoneInput(sm, 5f, year: 15000, equippedSameSlotYear: 12000));

            string[] lines = text.Split('\n');
            Assert.Contains("#7FE27F", lines[1]);
            Assert.Contains("已装备 12,000 年（此骨更高，可替换 ↑）", lines[1]);
        }

        [Fact]
        public void FormatHover_BoneLine2_LowerOrEqualDimmed()
        {
            var sm = new CoopLootStateMachine(0L, "", 0f);
            string text = GroundLootHoverFormatter.FormatHover(
                NewBoneInput(sm, 5f, year: 15000, equippedSameSlotYear: 20000));

            string[] lines = text.Split('\n');
            Assert.Contains("#B8C0C8", lines[1]);
            Assert.Contains("已装备 20,000 年（此骨较低", lines[1]);
        }

        [Fact]
        public void FormatHover_BoneLine3_PickupAndOwnAbandonHint()
        {
            var sm = new CoopLootStateMachine(LocalPeer, "尘", 0f);
            string text = GroundLootHoverFormatter.FormatHover(NewBoneInput(sm, 10f));

            string[] lines = text.Split('\n');
            Assert.Contains("拾取魂骨", lines[2]);
            Assert.Contains("<b>LShift+E</b>", lines[2]);
            Assert.Contains("放弃归属", lines[2]);
            Assert.DoesNotContain("原地吸收", lines[2]);
            Assert.DoesNotContain("封装", lines[2]);
        }

        // ---------- 三容器 / 封存魂环背包 Tooltip ----------

        [Fact]
        public void FormatBottleTooltip_UsageCountAndNextCap()
        {
            string text = GroundLootHoverFormatter.FormatBottleTooltip(3, 2, 1760f);

            Assert.Contains("对准地面魂环按 [", text);
            Assert.Contains("<b>E</b>", text);
            Assert.Contains("持有 3 瓶", text);
            Assert.Contains("第 3 环", text);
            Assert.Contains("1,760 年", text);
            // 定义句已由 JotunnItems 物品描述给出，Tooltip 追加块不得重复
            Assert.DoesNotContain("一次性魂导", text);
            Assert.DoesNotContain("#9BE7FF", text);
        }

        [Fact]
        public void FormatStorageTooltip_UsageAndNextCap()
        {
            string text = GroundLootHoverFormatter.FormatStorageTooltip(2, 1760f);

            Assert.Contains("储环器：永久魂导器", text);
            Assert.Contains("优先于聚环瓶使用且不消耗", text);
            Assert.Contains("第 3 环", text);
            Assert.Contains("1,760 年", text);
        }

        [Fact]
        public void FormatSealedRingTooltip_SafeGreenWhenAtOrBelowCap()
        {
            string text = GroundLootHoverFormatter.FormatSealedRingTooltip(5000, "", 12000f, 3, "H");

            Assert.Contains("已封存魂环", text);
            Assert.Contains("按 [H] 吸收", text);
            Assert.Contains("#7FE27F", text);
            Assert.Contains("吸收安全：5,000 年 ≤ 第 4 环上限 12,000 年", text);
        }

        [Fact]
        public void FormatSealedRingTooltip_RedWhenOverCap()
        {
            string text = GroundLootHoverFormatter.FormatSealedRingTooltip(13000, "", 12000f, 3, "H");

            Assert.Contains("#FF6B6B", text);
            Assert.Contains("越级超限：13,000 年 > 第 4 环上限 12,000 年（吸收将触发 4 轮灵魂震荡）", text);
        }

        [Fact]
        public void FormatSealedRingTooltip_IncludesSealedAffixDetail()
        {
            string text = GroundLootHoverFormatter.FormatSealedRingTooltip(5000, "flame,frost", 12000f, 3, "H");

            Assert.Contains("封存词缀：烈焰·冰霜", text);
        }

        [Fact]
        public void FormatSealedRingTooltip_SkipsCapWarningWhenCapUnknown()
        {
            string text = GroundLootHoverFormatter.FormatSealedRingTooltip(5000, "flame", 0f, 0, "H");

            Assert.DoesNotContain("安全", text);
            Assert.DoesNotContain("越级", text);
            Assert.DoesNotContain("环上限", text);
        }
    }
}
