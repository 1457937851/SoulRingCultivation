using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A05（兽武魂开武魂后装备/身体颜色变回去）补染判据纯规则行为用例。
    /// 口径：只补未染色的新 renderer（已染过必须跳过，防每帧重写材质）；附体/真身激活才染；
    /// 2026-12-17 尘拍板 Q10＝染发（旧「发须不染」口径作废，头发/胡须纳入染色）；
    /// 无换装事件时立即早退；发须每帧覆盖只由「是否在染色态」的 O(1) 判定把关。
    /// </summary>
    public sealed class BeastTintRulesTests
    {
        [Fact]
        public void NeedsEnsureTint_SkipsAlreadyTintedRenderer_PreventsPerFrameRewrite()
        {
            // 已染过的 renderer（在已染账本里）⇒ 必须跳过：不重复写 MaterialPropertyBlock。
            Assert.False(BeastTintRules.NeedsEnsureTint(alreadyTinted: true));
        }

        [Fact]
        public void NeedsEnsureTint_NewRendererAfterEquipmentChange_NeedsTint()
        {
            // 换装新建的 renderer 不在已染账本（alreadyTinted=false）⇒ 需要补染一次。
            Assert.True(BeastTintRules.NeedsEnsureTint(alreadyTinted: false));
        }

        [Fact]
        public void IsTintModeActive_FalseWhenNeitherBeastFormNorTrueBody()
        {
            // 非附体/非真身态 ⇒ 不染；附体或真身任一激活 ⇒ 允许染色。
            Assert.False(BeastTintRules.IsTintModeActive(beastFormActive: false, trueBodyActive: false));
            Assert.True(BeastTintRules.IsTintModeActive(beastFormActive: true, trueBodyActive: false));
            Assert.True(BeastTintRules.IsTintModeActive(beastFormActive: false, trueBodyActive: true));
            Assert.True(BeastTintRules.IsTintModeActive(beastFormActive: true, trueBodyActive: true));
        }

        [Fact]
        public void NeedsEnsureTint_HairAndBeardIncluded_Q10Decision()
        {
            // Q10（2026-12-17 尘拍板＝染发）：旧「发须不染」口径作废；发须与身体/装备一视同仁——
            // 新出现的发须 renderer 同样需要补染，已染过的同样跳过，不再有任何发须排除分支。
            Assert.True(BeastTintRules.NeedsEnsureTint(alreadyTinted: false));
            Assert.False(BeastTintRules.NeedsEnsureTint(alreadyTinted: true));
        }

        [Fact]
        public void ShouldDrainPending_NoEquipmentEvent_EarlyExitWithoutScan()
        {
            // 节流/早退：没有换装事件标记 ⇒ 立刻返回不做遍历；形态未激活同样不进入扫描。
            Assert.False(BeastTintRules.ShouldDrainPending(hasPendingEquipmentEvent: false, tintModeActive: true));
            Assert.False(BeastTintRules.ShouldDrainPending(hasPendingEquipmentEvent: true, tintModeActive: false));
            Assert.False(BeastTintRules.ShouldDrainPending(hasPendingEquipmentEvent: false, tintModeActive: false));
            Assert.True(BeastTintRules.ShouldDrainPending(hasPendingEquipmentEvent: true, tintModeActive: true));
        }

        [Fact]
        public void ShouldApplyHairTint_OnlyWhenVisEquipmentHasActiveTint_O1EarlyExit()
        {
            // Q10 染发：SetupHairRenderer Postfix 每帧跑（原版每帧盖发色），但只有该 VisEquipment 登记在染色态
            // 才补写兽色；未登记（普通玩家/退出附体真身后）返回 false 立即早退，原版发色分毫不动。
            Assert.False(BeastTintRules.ShouldApplyHairTint(hasActiveTint: false));
            Assert.True(BeastTintRules.ShouldApplyHairTint(hasActiveTint: true));
        }
    }
}
