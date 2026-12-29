namespace DouluoDalu
{
    /// <summary>
    /// fix-s2e-redrow：左栏拒收红字行（forge.library.reject）多行布局纯函数。
    /// <para>根因（R6-2 A① 视觉缺陷）：R-s2 s2e 红行固定高 20f 且与模板列表同 y=listTop，
    /// DescribeSummary 多行文本（TMP Normal 换行 + Overflow 溢出）超出 20f 背景与下方列表项叠字不可读。</para>
    /// <para>fix：红行按文本实际行高预留高度（面板传 TMP GetPreferredValues），列表顶 y 随红行高度下移
    /// （列表底/页脚固定 ⇒ 列表高缩 shift）；红行底与列表顶之间留 Gap 永不叠字。无拒收 ⇒ shift=0 回基准布局。</para>
    /// <para>纯函数无 Unity 运行时状态（仅 Mathf），xUnit 可逐 n 锁布局数学；面板 RefreshLibraryRejectRow 单源消费。</para>
    /// </summary>
    public static class SkillForgeRejectRowLayout
    {
        /// <summary>红行文本上下 padding（单行最小高也含）。</summary>
        public const float RowPad = 6f;
        /// <summary>红行底与列表顶的间距（>0 保证永不叠字）。</summary>
        public const float RowGap = 4f;
        /// <summary>红行最小高（单行摘要）。</summary>
        public const float MinRowHeight = 20f;
        /// <summary>列表最小高（红行占位后列表仍可用）。</summary>
        public const float MinListHeight = 60f;

        /// <summary>红行高 = max(最小高, 文本偏好高 + 上下 padding)。多行文本 ⇒ 多行高，不再固定 20f 溢出。</summary>
        public static float RedRowHeight(float preferredTextHeight)
        {
            float h = preferredTextHeight + RowPad * 2f;
            return h < MinRowHeight ? MinRowHeight : h;
        }

        /// <summary>列表顶下移量：有拒收 ⇒ 红行高 + 间距；无拒收 ⇒ 0（红行隐藏不占位，回基准）。</summary>
        public static float ListShift(bool hasReject, float redRowHeight)
        {
            return hasReject ? redRowHeight + RowGap : 0f;
        }

        /// <summary>列表顶 y = 基准顶 + 下移量。</summary>
        public static float ListTop(float baseTop, float shift)
        {
            return baseTop + shift;
        }

        /// <summary>列表高 = max(最小高, 基准高 − 下移量)（列表底/页脚固定，顶下移 ⇒ 高缩）。</summary>
        public static float ListHeight(float baseHeight, float shift)
        {
            float h = baseHeight - shift;
            return h < MinListHeight ? MinListHeight : h;
        }

        /// <summary>红行底 y（= 基准顶 + 红行高，红行始终从基准顶起）。</summary>
        public static float RedRowBottom(float baseTop, float redRowHeight)
        {
            return baseTop + redRowHeight;
        }

        /// <summary>不叠字判据：有拒收时列表顶 ≥ 红行底 + 间距（红行完全在列表上方，留 Gap）。</summary>
        public static bool NoOverlap(bool hasReject, float baseTop, float redRowHeight)
        {
            if (!hasReject) return true;
            return ListTop(baseTop, ListShift(true, redRowHeight)) >= RedRowBottom(baseTop, redRowHeight) + RowGap;
        }
    }
}
