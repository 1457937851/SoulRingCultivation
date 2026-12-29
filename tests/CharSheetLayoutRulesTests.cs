using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M4 工单 04 切片 B：角色面板纯数学布局规则离线锁定。
    // 覆盖：面板宽 → 内容缩放钳制（含 NaN/∞ 回退）、抗性卡/数值卡精确均分、3D 预览相机取景
    // 等比放远与 NearClip < Distance < FarClip 不变量（真身 1.85 倍体型不裁切）。
    public sealed class CharSheetLayoutRulesTests
    {
        // ---------- ScaleFromWidth ----------

        [Fact]
        public void ScaleFromWidth_ReferenceWidth_IsOne()
        {
            Assert.Equal(1f, CharSheetLayoutRules.ScaleFromWidth(940f), 3);
        }

        [Fact]
        public void ScaleFromWidth_1040_ScalesUpProportionally()
        {
            // 1040 / 940 ≈ 1.106，未触上限，按比例放大
            Assert.Equal(1040f / 940f, CharSheetLayoutRules.ScaleFromWidth(1040f), 3);
        }

        [Fact]
        public void ScaleFromWidth_NarrowPanel_ClampsToMin()
        {
            // 400 / 940 ≈ 0.426 < 0.72 → 钳到下限
            Assert.Equal(0.72f, CharSheetLayoutRules.ScaleFromWidth(400f), 3);
            Assert.Equal(0.72f, CharSheetLayoutRules.ScaleFromWidth(0f), 3);
        }

        [Fact]
        public void ScaleFromWidth_WidePanel_ClampsToMax()
        {
            // 2000 / 940 ≈ 2.128 > 1.35 → 钳到上限
            Assert.Equal(1.35f, CharSheetLayoutRules.ScaleFromWidth(2000f), 3);
        }

        [Fact]
        public void ScaleFromWidth_NonFinite_ReturnsOne()
        {
            Assert.Equal(1f, CharSheetLayoutRules.ScaleFromWidth(float.NaN), 3);
            Assert.Equal(1f, CharSheetLayoutRules.ScaleFromWidth(float.PositiveInfinity), 3);
            Assert.Equal(1f, CharSheetLayoutRules.ScaleFromWidth(float.NegativeInfinity), 3);
        }

        // ---------- ResistCardWidth / StatCardWidth ----------

        [Fact]
        public void ResistCardWidth_483_WithGap8_FourColumns_ExactValue()
        {
            // (483 - 8×3) / 4 = 459 / 4 = 114.75
            Assert.Equal(114.75f, CharSheetLayoutRules.ResistCardWidth(483f, 8f, 4), 3);
        }

        [Fact]
        public void ResistCardWidth_InvalidInput_FallsBackSafely()
        {
            // 非法宽 / 非有限宽 → 0；列数 ≤0 按 1 列兜底（整宽）；负缝距按 0
            Assert.Equal(0f, CharSheetLayoutRules.ResistCardWidth(0f, 8f, 4), 3);
            Assert.Equal(0f, CharSheetLayoutRules.ResistCardWidth(float.NaN, 8f, 4), 3);
            Assert.Equal(300f, CharSheetLayoutRules.ResistCardWidth(300f, 8f, 0), 3);
            Assert.Equal(75f, CharSheetLayoutRules.ResistCardWidth(300f, -5f, 4), 3);
        }

        [Fact]
        public void StatCardWidth_ExactDistribution()
        {
            // (460 - 10×2) / 3 = 440 / 3
            Assert.Equal(440f / 3f, CharSheetLayoutRules.StatCardWidth(460f, 10f, 3), 3);
            Assert.Equal(0f, CharSheetLayoutRules.StatCardWidth(float.PositiveInfinity, 6f, 2), 3);
        }

        // ---------- HeaderLeftWidth（属性页头部左侧称号/副标列宽） ----------

        [Fact]
        public void HeaderLeftWidth_1040Panel_FullInnerWidth_MatchesHostLayout()
        {
            // 面板 1040 → 右区宽 514 → innerW 490 → 称号列 = 490×0.44 = 215.6 → 216
            Assert.Equal(216f, CharSheetLayoutRules.HeaderLeftWidth(490f), 3);
        }

        [Fact]
        public void HeaderLeftWidth_NarrowFloor_GivesReadableWidth()
        {
            // 窄屏/未布局回退 220 → innerW 196 → 196×0.44 = 86.24 → 86
            Assert.Equal(86f, CharSheetLayoutRules.HeaderLeftWidth(196f), 3);
        }

        [Fact]
        public void HeaderLeftWidth_Invalid_ReturnsZero()
        {
            Assert.Equal(0f, CharSheetLayoutRules.HeaderLeftWidth(0f), 3);
            Assert.Equal(0f, CharSheetLayoutRules.HeaderLeftWidth(-10f), 3);
            Assert.Equal(0f, CharSheetLayoutRules.HeaderLeftWidth(float.NaN), 3);
            Assert.Equal(0f, CharSheetLayoutRules.HeaderLeftWidth(float.PositiveInfinity), 3);
        }

        // ---------- ComputePreviewPose（3D 预览取景） ----------

        [Fact]
        public void ComputePreviewPose_NormalHeight_UsesBaselineAndKeepsInvariant()
        {
            var pose = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(1f);
            Assert.Equal(3.6f, pose.Distance, 3);
            Assert.Equal(1.08f, pose.Height, 3);
            Assert.Equal(0.94f, pose.LookTargetHeight, 3);
            Assert.Equal(42f, pose.FieldOfView, 3);
            Assert.Equal(0.15f, pose.NearClip, 3);
            Assert.Equal(5.5f, pose.FarClip, 3);
            // 不变量：近剪裁 < 距离 < 远剪裁（正常身高下相机能覆盖角色 + 手持武器完整）
            Assert.True(pose.NearClip < pose.Distance);
            Assert.True(pose.Distance < pose.FarClip);
        }

        [Fact]
        public void ComputePreviewPose_TrueBody185_ScalesDistanceAndFarClip()
        {
            // 真身 1.85 倍：距离与远剪裁等比 ×1.85，近剪裁不动，不变量保持 → 预览框内完整不裁切
            var pose = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(1.85f);
            Assert.Equal(3.6f * 1.85f, pose.Distance, 3);
            Assert.Equal(5.5f * 1.85f, pose.FarClip, 3);
            Assert.Equal(0.15f, pose.NearClip, 3);
            Assert.True(pose.NearClip < pose.Distance);
            Assert.True(pose.Distance < pose.FarClip);
        }

        [Fact]
        public void ComputePreviewPose_Beast142_ScalesProportionally()
        {
            var pose = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(1.42f);
            Assert.Equal(3.6f * 1.42f, pose.Distance, 3);
            Assert.Equal(5.5f * 1.42f, pose.FarClip, 3);
            Assert.True(pose.NearClip < pose.Distance);
            Assert.True(pose.Distance < pose.FarClip);
        }

        [Fact]
        public void ComputePreviewPose_ExtremeScale_ClampsTo22x()
        {
            // 3.0 / NaN / 负值 / ≤1 统一钳到 [1, 2.2]
            var pose = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(3f);
            Assert.Equal(3.6f * 2.2f, pose.Distance, 3);
            Assert.Equal(5.5f * 2.2f, pose.FarClip, 3);
            Assert.True(pose.NearClip < pose.Distance);
            Assert.True(pose.Distance < pose.FarClip);

            var poseNan = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(float.NaN);
            Assert.Equal(3.6f, poseNan.Distance, 3);
            var poseSmall = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(0.5f);
            Assert.Equal(3.6f, poseSmall.Distance, 3);
        }

        [Fact]
        public void PoseScale_MatchesClampContract()
        {
            Assert.Equal(1f, CharSheetLayoutRules.PreviewCameraParams.PoseScale(1f), 3);
            Assert.Equal(1.85f, CharSheetLayoutRules.PreviewCameraParams.PoseScale(1.85f), 3);
            Assert.Equal(2.2f, CharSheetLayoutRules.PreviewCameraParams.PoseScale(2.5f), 3);
            Assert.Equal(1f, CharSheetLayoutRules.PreviewCameraParams.PoseScale(float.NaN), 3);
        }

        [Fact]
        public void ComputePreviewPose_TopLevelForwarder_MatchesParams()
        {
            var a = CharSheetLayoutRules.ComputePreviewPose(1.85f);
            var b = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(1.85f);
            Assert.Equal(b.Distance, a.Distance, 3);
            Assert.Equal(b.FarClip, a.FarClip, 3);
            Assert.Equal(b.NearClip, a.NearClip, 3);
        }

        // ---------- DetailAreaHeight（明细滚动区高度，末行完整可见） ----------

        [Fact]
        public void DetailAreaHeight_NormalViewHeight_ReservesBottomMargin()
        {
            // 607 = 329 + 12 + 266 → 明细区高 266，滚动框底距视图下沿留 12px 安全距
            float h = CharSheetLayoutRules.DetailAreaHeight(607f);
            Assert.Equal(607f - 329f - 12f, h, 3);
            Assert.True(h > 0f);
        }

        [Fact]
        public void DetailAreaHeight_ShortView_ClampsToMinimum()
        {
            // 视图过矮 → 钳到最小高度 100，绝不为负
            Assert.Equal(CharSheetLayoutRules.MinDetailHeight, CharSheetLayoutRules.DetailAreaHeight(200f), 3);
            Assert.Equal(CharSheetLayoutRules.MinDetailHeight, CharSheetLayoutRules.DetailAreaHeight(0f), 3);
        }

        [Fact]
        public void DetailAreaHeight_NonFinite_FallsBackToMinimum()
        {
            Assert.Equal(CharSheetLayoutRules.MinDetailHeight, CharSheetLayoutRules.DetailAreaHeight(float.NaN), 3);
            Assert.Equal(CharSheetLayoutRules.MinDetailHeight, CharSheetLayoutRules.DetailAreaHeight(float.PositiveInfinity), 3);
            Assert.Equal(CharSheetLayoutRules.MinDetailHeight, CharSheetLayoutRules.DetailAreaHeight(float.NegativeInfinity), 3);
        }

        [Fact]
        public void DetailAreaHeight_TopYAndBottomMargin_ArePositive()
        {
            Assert.True(CharSheetLayoutRules.DetailTopY > 0f);
            Assert.True(CharSheetLayoutRules.DetailBottomMargin > 0f);
            Assert.True(CharSheetLayoutRules.MinDetailHeight > 0f);
        }
    }
}
