using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M4 工单 04 切片 B：角色面板纯数学布局规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn。
    // 职责：
    //   1) 面板宽 → 内容缩放系数（基准 940 参考宽，钳制 0.72~1.35，非法输入回退 1）；
    //   2) 抗性卡 / 数值卡在给定容器宽、缝距、列数下的精确均分宽；
    //   3) 中央 3D 角色预览相机取景参数：正常身高基准 + 兽化/真身等放大（playerScaleY）时
    //      按 Math.Max(1f, playerScaleY) 等比放远相机距离与远剪裁（钳制最大 2.2x），
    //      确保变大后预览框内角色依然完整不裁切；相机绝不触碰 Camera.main（宿主层职责）。
    // ================================================================================================
    public static class CharSheetLayoutRules
    {
        /// <summary>面板参考宽：内容缩放系数 1.0 的基准宽度（IA 甲面板 1040 时约为 1.106）。</summary>
        public const float ReferencePanelWidth = 940f;

        /// <summary>内容缩放钳制下限（窄屏不无限缩小，保可读）。</summary>
        public const float MinScale = 0.72f;

        /// <summary>内容缩放钳制上限（宽屏不无限放大，保版式不溢出）。</summary>
        public const float MaxScale = 1.35f;

        /// <summary>预览相机等比放远的最大倍率（兽化 1.42 / 真身 1.85 均在此范围内线性放大）。</summary>
        public const float MaxPreviewPoseScale = 2.2f;

        /// <summary>
        /// 面板宽 → 内容缩放系数：panelWidth / 940 钳制到 [0.72, 1.35]；非有限值（NaN/∞）一律回退 1。
        /// </summary>
        public static float ScaleFromWidth(float panelWidth)
        {
            if (!float.IsFinite(panelWidth)) return 1f;
            return Math.Clamp(panelWidth / ReferencePanelWidth, MinScale, MaxScale);
        }

        /// <summary>
        /// 4×2 抗性卡宽：容器宽去掉 (columns-1) 个缝距后按列数精确均分（columns=4 为八系抗性横排）。
        /// 容器宽非法（非有限 / ≤0）返回 0；columns ≤0 按 1 列兜底；gap 负值按 0。
        /// </summary>
        public static float ResistCardWidth(float containerWidth, float gap, int columns)
        {
            return CardWidth(containerWidth, gap, columns);
        }

        /// <summary>
        /// 数值卡宽：与抗性卡同一均分口径（count 张卡、缝距 gap）；count ≤0 按 1 张兜底。
        /// </summary>
        public static float StatCardWidth(float containerWidth, float gap, int count)
        {
            return CardWidth(containerWidth, gap, count);
        }

        private static float CardWidth(float containerWidth, float gap, int count)
        {
            if (!float.IsFinite(containerWidth) || containerWidth <= 0f) return 0f;
            int n = count > 0 ? count : 1;
            float g = gap > 0f ? gap : 0f;
            return (containerWidth - g * (n - 1)) / n;
        }

        /// <summary>
        /// 属性页头部左侧列宽（等级称号 + 副标）：内容宽 × 0.44 后四舍五入。
        /// 与 CraftingTabStatsView.Build 摆位口径一致（称号区占左 44%，右侧 3 簇核心摘要占余下）。
        /// 非法（非有限 / ≤0）返回 0。
        /// </summary>
        public static float HeaderLeftWidth(float innerWidth)
        {
            if (!float.IsFinite(innerWidth) || innerWidth <= 0f) return 0f;
            return (float)Math.Round(innerWidth * 0.44f);
        }

        // ---------- 属性页明细滚动区高度（切片 C：保证末行完整可见，含滚动到底状态） ----------

        /// <summary>明细子页签滚动区顶部 y（相对视图左上、向下正，与 CraftingTabStatsView.Build 摆位口径一致）。</summary>
        public const float DetailTopY = 329f;

        // ---------- 属性页抗性区（标题 + 4×2 八系卡阵 + 上限说明行 + 子页签）：与 CraftingTabStatsView.Build 同源 ----------
        // 2026-12-30：八系卡阵下方新增「※ 抗性上限 X%：超过的部分不生效。」一行说明；
        // 说明行文字盒高 13 时 TMP 整行不渲染 ⇒ 定为 18；为保证不挤叠，次级卡高 64→60、
        // 卡阵上移并缩卡片高（44→42）/行缝（6→4）/子页签 296→297（详见 tests/ResistSameLayerTests 防重叠断言）。
        public const float ResistTitleY = 166f;
        public const float ResistCardsTopY = 187f;
        public const float ResistCardHeight = 42f;
        public const float ResistRowGap = 4f;
        public const float ResistNoteGap = 2f;
        /// <summary>抗性上限说明行的文字盒高（字号 clamp(9*s,8,10)；18 给足 TMP 单行行高，避免 13 时整行不渲染）。</summary>
        public const float ResistNoteHeight = 18f;
        /// <summary>「伤害 | 防御 | 其他」3 等分子页签顶 y。</summary>
        public const float ResistDetailTabY = 297f;

        /// <summary>4×2 卡阵末行（第二行）底部 y = 顶 + 2×卡高 + 1×行缝。</summary>
        public static float ResistCardsBottomY { get { return ResistCardsTopY + ResistCardHeight * 2f + ResistRowGap; } }

        /// <summary>上限说明行顶 y = 卡阵底 + 说明行间隙。</summary>
        public static float ResistNoteTopY { get { return ResistCardsBottomY + ResistNoteGap; } }

        /// <summary>上限说明行底 y = 顶 + 文字盒高（必须 ≤ <see cref="ResistDetailTabY"/>，否则与子页签挤叠）。</summary>
        public static float ResistNoteBottomY { get { return ResistNoteTopY + ResistNoteHeight; } }

        /// <summary>明细滚动区底部留白：滚动框底与视图下沿的安全距离，吸收帧 + 视口 + 内容底内边距，保证末行完整可见。</summary>
        public const float DetailBottomMargin = 12f;

        /// <summary>明细滚动区最小高度（极窄面板兜底，避免负高或零高导致滚动区消失）。</summary>
        public const float MinDetailHeight = 100f;

        /// <summary>
        /// 明细滚动区可用高度 = viewHeight - DetailTopY - DetailBottomMargin，钳制到 [MinDetailHeight, ∞)。
        /// 非有限输入回退 MinDetailHeight。宿主按此高度分配视口与内容内边距，滚动到底时末行绝不裁切。
        /// </summary>
        public static float DetailAreaHeight(float viewHeight)
        {
            if (!float.IsFinite(viewHeight)) return MinDetailHeight;
            float h = viewHeight - DetailTopY - DetailBottomMargin;
            return h < MinDetailHeight ? MinDetailHeight : h;
        }

        /// <summary>直接入口：按玩家当前体型计算取景姿态（转发 PreviewCameraParams.ComputePreviewPose）。</summary>
        public static PreviewPose ComputePreviewPose(float playerScaleY)
        {
            return PreviewCameraParams.ComputePreviewPose(playerScaleY);
        }

        // ---------- 中央 3D 角色预览相机取景 ----------

        /// <summary>预览相机基准取景参数（正常身高 1.0 时直接使用；变大时按 ComputePreviewPose 放远）。</summary>
        public readonly struct PreviewCameraParams
        {
            public const float CameraDistance = 3.6f;
            public const float CameraHeight = 1.08f;
            public const float LookTargetHeight = 0.94f;
            public const float FieldOfView = 42f;
            public const float NearClip = 0.15f;
            public const float FarClip = 5.5f;
            public const int RenderWidth = 384;
            public const int RenderHeight = 576;
            public const float RefreshIntervalSeconds = 0.15f;

            /// <summary>
            /// 按玩家当前体型计算取景姿态：playerScaleY ≤1（或非法）视为 1；
            /// 兽化 1.42 / 真身 1.85 等比放远相机距离与 FarClip，钳制最大 2.2x。
            /// 不变量：NearClip &lt; Distance &lt; FarClip 恒成立（距离与远剪裁同倍放大，近剪裁不动）。
            /// </summary>
            public static PreviewPose ComputePreviewPose(float playerScaleY)
            {
                float s = float.IsFinite(playerScaleY) ? playerScaleY : 1f;
                float scale = Math.Clamp(Math.Max(1f, s), 1f, MaxPreviewPoseScale);
                return new PreviewPose(scale);
            }

            /// <summary>取景缩放（与 ComputePreviewPose 同口径），供宿主/测试单独锁定倍率。</summary>
            public static float PoseScale(float playerScaleY)
            {
                float s = float.IsFinite(playerScaleY) ? playerScaleY : 1f;
                return Math.Clamp(Math.Max(1f, s), 1f, MaxPreviewPoseScale);
            }
        }

        /// <summary>一次取景的成品参数（距离与远剪裁已按体型倍率放大，其余取基准值）。</summary>
        public readonly struct PreviewPose
        {
            public readonly float Distance;
            public readonly float Height;
            public readonly float LookTargetHeight;
            public readonly float FieldOfView;
            public readonly float NearClip;
            public readonly float FarClip;

            public PreviewPose(float scale)
            {
                float s = Math.Clamp(scale > 0f ? scale : 1f, 1f, MaxPreviewPoseScale);
                Distance = PreviewCameraParams.CameraDistance * s;
                Height = PreviewCameraParams.CameraHeight;
                LookTargetHeight = PreviewCameraParams.LookTargetHeight;
                FieldOfView = PreviewCameraParams.FieldOfView;
                NearClip = PreviewCameraParams.NearClip;
                FarClip = PreviewCameraParams.FarClip * s;
            }
        }
    }
}
