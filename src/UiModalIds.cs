namespace DouluoDalu
{
    // 全仓独立模态窗 ModalId 常量唯一真源（工单 01）。
    // 所有独立弹窗在注册 UiModalStack（Open/Close/IsOpen/TopModalId 判定）时必须引用这里的常量，
    // 禁止再散落字符串字面量或各文件私有重复定义。
    public static class UiModalIds
    {
        /// <summary>觉醒祭坛面板（AwakenPanel）。</summary>
        public const string AwakenPanel = "AwakenPanel";

        /// <summary>通用警示弹窗（AlertModal，切片 B 由 UpgradeAlertModal 升格收口而来）。</summary>
        public const string AlertModal = "AlertModal";

        /// <summary>旧版升级只读警示弹窗 ID（历史遗留：切片 B 起兼容壳 UpgradeAlertModal.ModalId 已统一指向 AlertModal，不再单独入栈，本常量仅供溯源保留）。</summary>
        public const string UpgradeAlertModal = "UpgradeAlertModal";

        /// <summary>F6 动作预览调试窗（AnimBrowser）。</summary>
        public const string AnimBrowser = "AnimBrowser";

        /// <summary>F7 音效预览调试窗（SoundBrowser）。</summary>
        public const string SoundBrowser = "SoundBrowser";

        /// <summary>武魂演出自定义面板（PhantomChoicePanel，齿轮弹出）。</summary>
        public const string PhantomChoice = "PhantomChoice";

        /// <summary>魂技工坊面板（SkillForgePanel，M8-05a，角色页技能子页签入口弹出）。</summary>
        public const string SkillForge = "SkillForge";

        /// <summary>M8-03 演出资源选择器（PresentationResourcePicker，点选试播/试听）。</summary>
        public const string PresentationPicker = "PresentationPicker";

        /// <summary>M8-03 演出精调页签（PresentationTuningPanel，按技能覆盖演出并持久化）。</summary>
        public const string PresentationTuning = "PresentationTuning";

        /// <summary>M8-03 CSV 回流导出确认（PresentationExportPanel，行差异预览→人工确认写盘）。</summary>
        public const string PresentationExport = "PresentationExport";

        /// <summary>M8-14e 技能库治理面板（SkillLibraryAdminPanel，角色页技能子页签入口弹出；02 波起入口搬入服主管理面板模板库页签）。</summary>
        public const string SkillLibraryAdmin = "SkillLibraryAdmin";

        /// <summary>M8-02 服主管理面板（AdminPanel，角色页技能子页签「管理」入口弹出，门禁关闭时入口隐藏）。</summary>
        public const string AdminPanel = "AdminPanel";

        /// <summary>单 C3 精调面板（TunePanel，[魂技] 精调面板键 / dd_tuneui 打开；每个已学主动魂技投入魂力）。</summary>
        public const string TunePanel = "TunePanel";

        /// <summary>可视化成长路线面板（GrowthRoutePanel，角色页技能子页签右上「成长路线」入口；选技层 / 年份不匹配弹窗为层内浮层，不另立 ModalId）。</summary>
        public const string GrowthRoute = "GrowthRoute";
    }
}
