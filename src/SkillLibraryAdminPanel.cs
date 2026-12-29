using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14e 技能库治理面板（可搬家的独立模态；提案 §6.1 方案 B）。
    // 02 单（管理面板宿主）未实装 ⇒ 14 自带最小面板：浏览/搜索/筛选/启用禁用/钳制展示/审计尾。
    // 02 落地时把 <see cref="BuildEntry"/> 的父节点换成 02 面板的页签容器即可（入口搬家 ~20 行）。
    // 门禁复用 ConsoleCommands.RegisterAdminCheat 同源口径（默认仅房主/管理员，fail-closed）。
    // 数据源纯函数在 Core SkillLibraryViewRules（面板不做过滤逻辑）；禁用操作走 SkillRegistryWriteService。
    // ============================================================================================

    public static class SkillLibraryAdminPanel
    {
        public const string ModalId = UiModalIds.SkillLibraryAdmin;

        private const float PanelW = 920f;
        private const float PanelH = 640f;
        private const float LeftX = 16f;
        private const float LeftW = 300f;
        private const float RightX = 336f;
        private const float RightW = 568f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;

        private static TMP_Text s_statsText;
        private static TMP_InputField s_searchField;
        private static ScrollRect s_listScroll;
        private static TMP_Text s_detailTitle;
        private static TMP_Text s_detailBudget;
        private static TMP_Text s_detailClamp;
        private static TMP_Text s_detailWhitelist;
        private static Button s_toggleBtn;
        private static TMP_Text s_toggleBtnLabel;
        private static Button s_removeBtn;
        private static TMP_Text s_removeBtnLabel;
        private static float s_removeConfirmAt = -1f; // v3.2 第 6 步：移除二次确认窗口（Time.time 口径）
        private static TMP_Text s_auditTail;
        private static readonly TMP_Text[] s_chipLabels = new TMP_Text[5];
        private static bool s_built;

        private static readonly List<SkillLibraryEntry> s_entries = new List<SkillLibraryEntry>();
        private static readonly List<SkillLibraryEntry> s_visible = new List<SkillLibraryEntry>();
        private static readonly List<Row> s_rows = new List<Row>();
        private static int s_selectedIndex = -1;
        private static SkillLibraryFilter s_filter = SkillLibraryFilter.All;
        private static string s_search = "";

        private sealed class Row
        {
            public RectTransform Root;
            public Button Button;
            public Image Bg;
            public TMP_Text Name;
            public TMP_Text Meta;
        }

        // ============================================================================================
        // 入口按钮（技能子页签右上角，与魂技工坊/演出精调并列，幂等）
        // ============================================================================================

        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("SkillLibAdminEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            float w = Mathf.Max(220f, skillsView.rect.width);
            var btn = DdUiKit.NativeTab(skillsView, "SkillLibAdminEntry", "技能库治理",
                new Vector2(w - 88f - 84f - 92f, 6f), new Vector2(84f, 24f), 11, out TMP_Text entryLabel);
            if (btn == null) return;
            s_entryBtn = btn;
            if (entryLabel != null) entryLabel.color = DdUiKit.K(DdUiKit.NativePalette.BodyText);
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(Open);
            ApplyFeedback(btn, btn.colors.normalColor);
        }

        // ============================================================================================
        // 焦点反馈（尘拍板 UI 小修）：按钮 hover 亮化（金调）+ pressed 压下变暗；芯片选中态金标；
        // 输入框聚焦金光标/金调底色。不新造色（全取 NativePalette），不靠 Selectable 默认近色。
        // ============================================================================================

        private static void ApplyFeedback(Button btn, Color baseColor)
        {
            if (btn == null) return;
            Color hover = Color.Lerp(baseColor, DdUiKit.NativePalette.TabGlassActive, 0.4f);
            btn.colors = new ColorBlock
            {
                normalColor = baseColor,
                highlightedColor = hover,
                pressedColor = new Color(baseColor.r * 0.55f, baseColor.g * 0.55f, baseColor.b * 0.55f, baseColor.a),
                selectedColor = hover,
                disabledColor = new Color(baseColor.r * 0.8f, baseColor.g * 0.8f, baseColor.b * 0.8f, 0.6f),
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
        }

        /// <summary>筛选芯片选中态：选中 = 深琥珀金底 + 暖白字（r37 统一走 SetTabSelected），其余玻璃底 + 暖灰白。</summary>
        private static void RefreshChipVisuals()
        {
            for (int i = 0; i < s_chipLabels.Length; i++)
            {
                if (s_chipLabels[i] == null) continue;
                DdUiKit.SetTabSelected(i < s_chipBtns.Count ? s_chipBtns[i] : null, s_chipLabels[i], (int)s_filter == i);
            }
        }

        private static void SetFieldFocusVisual(TMP_InputField field, bool focused)
        {
            if (field == null || field.image == null) return;
            // B32：聚焦 = 底提亮一档到 card（配金光标），失焦 = searchBg；占位字 phCol
            field.image.color = DdUiKit.K(focused ? DdUiKit.UiReskin.Card : DdUiKit.UiReskin.SearchBg);
            if (field.placeholder != null)
            {
                field.placeholder.color = DdUiKit.K(DdUiKit.UiReskin.PhCol);
            }
        }

        // ============================================================================================
        // 开 / 关（门禁默认仅房主/管理员，fail-closed）
        // ============================================================================================

        private static void Open()
        {
            if (!GovernanceAccessAllowed())
            {
                DouluoPlugin.ShowMsg("技能库治理仅限房主/管理员使用");
                return;
            }
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            LoadEntries();
            RaiseSortingAboveInventory();
            Refresh();
            s_canvasGo.SetActive(true);
            // 数值配置批 b：重开时按当前页显隐（积分页需现读 cfg 重绘）
            ApplyPage();
            UiModalStack.Open(ModalId, Close);
        }

        private static bool GovernanceAccessAllowed()
        {
            bool adminOnly = SkillGovernanceConfig.GovernanceAdminOnly();
            bool isHostOrAdmin = IsHostOrAdmin();
            return !adminOnly || isHostOrAdmin;
        }

        private static bool IsHostOrAdmin()
        {
            try
            {
                if (ZNet.instance != null && ZNet.instance.IsServer()) return true;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillLibAdmin] ZNet check failed: " + e.Message); }
            try
            {
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                if (sm != null && sm.PlayerIsAdmin) return true;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillLibAdmin] admin check failed: " + e.Message); }
            return false; // fail-closed
        }

        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillLibAdmin] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            // minor-1（Spec 双轴）：从服主管理面板（AdminPanel 模板库页签入口）打开时，本面板必须抬到 AdminPanel 之上——
            // 否则两者同为 invGui+50 同序，叠加顺序不定（PhantomChoiceSorting 注释明言同序覆盖顺序不定），
            // 治理面板可能渲染在下或被 AdminPanel backdrop 抢点击。判据 = UiModalStack 里 AdminPanel 还开着
            // （从页签点入口时 AdminPanel 不让位）；独立打开（dd_skilllib 控制台路径）仍走原 Margin。
            bool aboveAdminPanel = UiModalStack.IsOpen(UiModalIds.AdminPanel);
            int margin = aboveAdminPanel ? PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta : PhantomChoiceSorting.Margin;
            int fallback = aboveAdminPanel ? PhantomChoiceSorting.Fallback + PhantomChoiceSorting.ModalDelta : PhantomChoiceSorting.Fallback;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, margin, fallback);
            if (canvas.sortingOrder != target)
            {
                canvas.sortingOrder = target;
                DouluoPlugin.Log.LogInfo("[SkillLibAdmin] sortingOrder=" + target
                    + " (invGui=" + guiCanvas.sortingOrder.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ", aboveAdmin=" + aboveAdminPanel.ToString() + ")");
            }
        }

        private static void Close()
        {
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        public static void HideIfOpen()
        {
            Close();
        }

        /// <summary>
        /// 控制台兜底入口（dd_skilllib）：门禁与按钮入口同源（面板内 fail-closed）。
        /// 端内回归缺陷 2：从控制台打开时**没有原版 GUI 输入屏蔽**（背包未开），玩家按键被游戏层吞噬，
        /// 搜索框 TMP_InputField 收不到字符（s_search 恒空）。先例 PresentationTuningPanel 只能从背包技能
        /// 子页签打开（背包开 = 输入屏蔽 = 字符进 EventSystem），所以它从不受影响。
        /// 修法：先开原版背包（InventoryGui.instance.Show(null, 0)，ConsoleCommands:1908 同款调用），
        /// 把面板置于与先例相同的输入环境，再开面板。
        /// </summary>
        public static void OpenForConsole()
        {
            try
            {
                if (InventoryGui.instance != null && !InventoryGui.IsVisible())
                {
                    InventoryGui.instance.Show(null, 0);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillLibAdmin] 背包打开失败（继续开面板）：" + e.Message);
            }
            Open();
        }

        // ============================================================================================
        // 数据源：自定义（定义库）+ 基线（真实 CSV）；打开时加载一次
        // ============================================================================================

        private static void LoadEntries()
        {
            s_entries.Clear();
            var limits = SkillGovernanceConfig.Limits();

            // 基线（只读）：读真实四表（与进房指纹同一张表；读不到就跳过，不炸面板）
            try
            {
                string path = DataPaths.DataFile(CoreTableCatalog.CoreTableFiles[1]); // active_skill_defs.csv
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var errors = new List<string>();
                    var rows = SkillCsvV2Parser.ParseActiveCsv(File.ReadAllText(path, System.Text.Encoding.UTF8), "active_skill_defs.csv", errors);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        var row = rows[i];
                        if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                        s_entries.Add(new SkillLibraryEntry
                        {
                            SkillId = row.SkillId,
                            Name = string.IsNullOrEmpty(row.NameBase) ? row.SkillId : row.NameBase,
                            WuhunId = row.WuhunId ?? "",
                            Enabled = true,
                            Kind = SkillLibraryEntryKind.Baseline,
                        });
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillLibAdmin] 基线表加载失败：" + e.Message);
            }

            // 自定义（定义库）：每行跑治理闸预填预算/钳制命中（12 条量级，零压力）
            var customs = SkillForgeLibraryStore.LoadAll();
            for (int i = 0; i < customs.Count; i++)
            {
                var def = customs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                var verdict = SkillGovernanceRules.Evaluate(def, SkillRegistrySyncRuntime.ServerDefinitionCount, limits);
                var entry = new SkillLibraryEntry
                {
                    SkillId = def.SkillId,
                    Name = string.IsNullOrEmpty(def.Name) ? def.SkillId : def.Name,
                    Author = def.Author ?? "",
                    WuhunId = def.WuhunId ?? "",
                    Enabled = def.Enabled,
                    Kind = SkillLibraryEntryKind.Custom,
                    Def = def,
                    BudgetScore = verdict != null ? verdict.BudgetScore : 0f,
                    BudgetOver = verdict != null && verdict.BudgetOver,
                };
                if (verdict != null)
                {
                    for (int c = 0; c < verdict.ClampPreviews.Count; c++) entry.ClampPreviews.Add(verdict.ClampPreviews[c]);
                }
                s_entries.Add(entry);
            }

            // 内置（随包只读段，规格 §4.3 / 分叉 D6 / m8）：**只填展示列，不跑治理闸 `Evaluate`**。
            // 为何不跑：内置不是作者面——没有人能编辑它、也没有「改动后重算」的语义；跑 Evaluate 只会
            // 把「内置净分超阈值」渲染成红字警告，让人误以为可以调控（m8 口径：只读段的预算/钳制列恒默认值）。
            // 也因此本段**不参与**统计条的「积分不足/被钳制」（那两列只描述用户可编辑面）。
            // 数据源 = SkillBaselineLibrary（S1b 唯一加载面，已过两道 lint 准入）；载入失败/缺失 ⇒ 空表，面板照常。
            var builtins = SkillBaselineLibrary.LoadAll();
            for (int i = 0; i < builtins.Count; i++)
            {
                var bdef = builtins[i];
                if (bdef == null || string.IsNullOrEmpty(bdef.SkillId)) continue;
                s_entries.Add(new SkillLibraryEntry
                {
                    SkillId = bdef.SkillId,
                    Name = string.IsNullOrEmpty(bdef.Name) ? bdef.SkillId : bdef.Name,
                    Author = bdef.Author ?? "",
                    WuhunId = bdef.WuhunId ?? "",
                    Enabled = bdef.Enabled,
                    Kind = SkillLibraryEntryKind.Builtin,
                    // 数值配置批 b（spec §19 五）：内置也要能回答「运行期会不会被钳」——只存定义引用，不跑 Evaluate。
                    Def = bdef,
                    // BudgetScore / BudgetOver / ClampPreviews 刻意留默认值（m8：不跑 Evaluate）
                });
            }
        }

        // ============================================================================================
        // 面板构建（独立全屏 Canvas，幂等）
        // ============================================================================================

        private static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "SkillLibAdminOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);
            s_backdropBtn = backdropBtn;

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r23：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "技能库治理", out titleText);
            // 统计条：标题条内（标题后 12px 起，金边条上浅字 subWarm）
            s_statsText = DdUiKit.NativeText(s_panelRoot, "Stats", new Vector2(134f, 13f), new Vector2(PanelW - 134f - 110f, 28f),
                12, DdUiKit.UiReskin.SubWarm, TextAnchor.MiddleLeft, false);
            if (s_statsText != null) s_statsText.richText = true;

            var closeBtn = DdUiKit.NativeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            s_closeBtn = closeBtn;
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
                ApplyFeedback(closeBtn, closeBtn.colors.normalColor);
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(LeftX, 52f), PanelW - LeftX * 2f);

            // 左栏：页面切换（技能库 / 积分平衡）+ 搜索框 + 筛选 chips + 列表
            // 数值配置批 b（spec §19 四）：第二页「积分平衡」是同一面板的另一页（同一门禁/同一层序），
            // 不自立模态——理由：两个页面共用「服主/管理员才能开」这道门，拆两个模态会变成两份门禁两份层序。
            s_pageBtns.Clear();
            s_pageLabels.Clear();
            for (int i = 0; i < PageLabels.Length; i++)
            {
                int captured = i;
                var pageBtn = DdUiKit.NativeTab(s_panelRoot, "PageBtn" + i, PageLabels[i],
                    new Vector2(LeftX + i * 96f, 60f), new Vector2(90f, 26f), 11, out TMP_Text pageLabel);
                s_pageBtns.Add(pageBtn);
                s_pageLabels.Add(pageLabel);
                if (pageBtn == null) continue;
                pageBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                pageBtn.onClick.AddListener(delegate { SwitchPage((SkillLibPage)captured); });
                ApplyFeedback(pageBtn, pageBtn.colors.normalColor);
            }

            s_searchField = BuildSearchField(s_panelRoot, "Search", new Vector2(LeftX, 94f), new Vector2(LeftW, 28f));
            if (s_searchField != null)
            {
                s_searchField.onValueChanged.AddListener(delegate { s_search = s_searchField.text ?? ""; RefreshList(); });
                // 缺陷 2 兜底（SkillForgePanel 同款）：回车/失焦时再触发一次过滤——
                // 某些输入路径下 onValueChanged 不逐键触发时仍有出口，不会「输入了但不过滤」。
                s_searchField.onEndEdit.AddListener(delegate { s_search = s_searchField.text ?? ""; RefreshList(); });
            }

            s_chipBtns.Clear();
            for (int i = 0; i < FilterChips.Length; i++)
            {
                int captured = i;
                // 几何：5 个芯片要塞进左栏（LeftW=300）⇒ 宽 54、步长 57（5×54 + 4×3 = 282）。
                // 旧值「宽 70 / 步长 76」在 4 芯片时代占 298，加第 5 个会撑出左栏压到右栏详情列。
                var chip = DdUiKit.NativeTab(s_panelRoot, "Chip" + i, FilterChips[i],
                    new Vector2(LeftX + i * 57f, 128f), new Vector2(54f, 24f), 11, out TMP_Text chipLabel);
                s_chipBtns.Add(chip);
                if (chip != null)
                {
                    s_chipLabels[i] = chipLabel;
                    chip.navigation = new Navigation { mode = Navigation.Mode.None };
                    chip.onClick.AddListener(delegate { s_filter = (SkillLibraryFilter)captured; RefreshChipVisuals(); RefreshList(); });
                    ApplyFeedback(chip, chip.colors.normalColor);
                }
            }

            RectTransform content;
            s_listScroll = DdUiKit.NativeScrollBox(s_panelRoot, "ListScroll",
                // r34 解冲突：几何以 main 的下移版为准（150f / PanelH-222f，给积分平衡页让位），
                // 皮肤参数（标准列表底）叠加在上面；两侧各自只动一处，因此可无损合并。
                new Vector2(LeftX, 158f), new Vector2(LeftW, PanelH - 230f), 4f, 4f, 4f, out content,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底（极轻半透，木纹透出）
            s_listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_listScroll.scrollSensitivity = 40f;

            // 右栏：详情
            s_detailTitle = DdUiKit.NativeText(s_panelRoot, "DetailTitle", new Vector2(RightX, 58f), new Vector2(RightW, 22f),
                15, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_detailTitle != null)
            {
                s_detailTitle.enableAutoSizing = false;
                s_detailTitle.textWrappingMode = TextWrappingModes.NoWrap;
                s_detailTitle.overflowMode = TextOverflowModes.Ellipsis;
            }

            s_detailBudget = DdUiKit.NativeText(s_panelRoot, "DetailBudget", new Vector2(RightX, 86f), new Vector2(RightW, 20f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_detailBudget != null) s_detailBudget.richText = true;

            s_detailClamp = DdUiKit.NativeText(s_panelRoot, "DetailClamp", new Vector2(RightX, 114f), new Vector2(RightW, 60f),
                12, DdUiKit.UiReskin.InkRed, TextAnchor.UpperLeft, false);
            if (s_detailClamp != null)
            {
                s_detailClamp.enableAutoSizing = false;
                s_detailClamp.textWrappingMode = TextWrappingModes.NoWrap;
                s_detailClamp.overflowMode = TextOverflowModes.Truncate;
            }

            s_detailWhitelist = DdUiKit.NativeText(s_panelRoot, "DetailWhitelist", new Vector2(RightX, 182f), new Vector2(RightW, 22f),
                12, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);

            s_toggleBtn = DdUiKit.NativeTab(s_panelRoot, "ToggleBtn", "启用/禁用",
                new Vector2(RightX, 212f), new Vector2(120f, 28f), 12, out s_toggleBtnLabel);
            if (s_toggleBtn != null)
            {
                s_toggleBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_toggleBtn.onClick.AddListener(OnToggleSelected);
                ApplyFeedback(s_toggleBtn, s_toggleBtn.colors.normalColor);
            }

            // v3.2 第 6 步：房主事后下架入口（二次确认防误触；客机管理员点击会收到人话拒绝）
            s_removeBtn = DdUiKit.NativeTab(s_panelRoot, "RemoveBtn", "移除此技",
                new Vector2(RightX + 132f, 212f), new Vector2(120f, 28f), 12, out s_removeBtnLabel);
            if (s_removeBtn != null)
            {
                s_removeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_removeBtn.onClick.AddListener(OnClickRemoveSelected);
                ApplyFeedback(s_removeBtn, s_removeBtn.colors.normalColor);
                // B32：危险按钮档（btnDanger 底 + (216,130,112) 边 + white 粗字）——钉色防态色覆盖
                DdUiKit.SetTabButtonColors(s_removeBtn, DdUiKit.UiReskin.BtnDanger, DdUiKit.UiReskin.DangerBd);
                DdUiKit.PinTabLabelColor(s_removeBtn, DdUiKit.UiReskin.White);
            }

            // 底栏：最近审计
            DdUiKit.NativeDivider(s_panelRoot, "DivAudit", new Vector2(LeftX, PanelH - 66f), PanelW - LeftX * 2f);
            var auditLabel = DdUiKit.NativeText(s_panelRoot, "AuditLabel", new Vector2(LeftX, PanelH - 62f), new Vector2(120f, 18f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (auditLabel != null) auditLabel.text = "最近治理操作";
            s_auditTail = DdUiKit.NativeText(s_panelRoot, "AuditTail", new Vector2(LeftX + 128f, PanelH - 60f), new Vector2(PanelW - LeftX - 144f, 56f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft, false);
            if (s_auditTail != null)
            {
                s_auditTail.enableAutoSizing = false;
                s_auditTail.textWrappingMode = TextWrappingModes.NoWrap;
                s_auditTail.overflowMode = TextOverflowModes.Truncate;
            }

            s_built = true;

            // 数值配置批 b（spec §19 四）：第二页「积分平衡」——页内容自带滚动框，默认隐藏。
            // 几何：占满内容区（左栏 x 起点 → 右边界，避开底部审计条）。
            IntegralBalanceView.Attach(s_panelRoot, new Vector2(LeftX, 94f),
                new Vector2(PanelW - LeftX * 2f, PanelH - 94f - 74f), IsHostOrAdmin);

            // 技能库页的控件清单（切到积分页时整批隐藏；本页控件不重建/不销毁，只 SetActive）
            s_libraryWidgets.Clear();
            if (s_searchField != null) s_libraryWidgets.Add(s_searchField.gameObject);
            for (int i = 0; i < s_chipBtns.Count; i++)
            {
                if (s_chipBtns[i] != null) s_libraryWidgets.Add(s_chipBtns[i].gameObject);
            }
            if (s_listScroll != null) s_libraryWidgets.Add(s_listScroll.gameObject);
            if (s_detailTitle != null) s_libraryWidgets.Add(s_detailTitle.gameObject);
            if (s_detailBudget != null) s_libraryWidgets.Add(s_detailBudget.gameObject);
            if (s_detailClamp != null) s_libraryWidgets.Add(s_detailClamp.gameObject);
            if (s_detailWhitelist != null) s_libraryWidgets.Add(s_detailWhitelist.gameObject);
            if (s_toggleBtn != null) s_libraryWidgets.Add(s_toggleBtn.gameObject);
            if (s_removeBtn != null) s_libraryWidgets.Add(s_removeBtn.gameObject);
            ApplyPage();
        }

        // ---------- 页面切换（技能库/积分平衡；不重建任何控件，只显隐） ----------

        private static void SwitchPage(SkillLibPage page)
        {
            s_page = page;
            ApplyPage();
            if (page == SkillLibPage.Library)
            {
                // 积分平衡页改过额度/分母后，技能库的「剩余积分」必须重算（重读定义 + 重跑治理闸）：
                // 否则玩家会看到「预设已换、剩余积分没变」的假实时（spec §19 五「面板实时重算」）。
                LoadEntries();
                Refresh();
            }
        }

        private static void ApplyPage()
        {
            bool library = s_page == SkillLibPage.Library;
            for (int i = 0; i < s_libraryWidgets.Count; i++)
            {
                if (s_libraryWidgets[i] != null) s_libraryWidgets[i].SetActive(library);
            }
            for (int i = 0; i < s_pageLabels.Count; i++)
            {
                if (s_pageLabels[i] == null) continue;
                // r37 皮肤：页面切换页签与筛选 chip 同口径（选中 = 深琥珀金底 + 暖白字）
                DdUiKit.SetTabSelected(i < s_pageBtns.Count ? s_pageBtns[i] : null, s_pageLabels[i], i == (int)s_page);
            }
            IntegralBalanceView.SetVisible(!library);
        }

        private static TMP_InputField BuildSearchField(RectTransform parent, string name, Vector2 pos, Vector2 size)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // B32：输入框底 searchBg（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.InputBd, 4f, 1f, false);

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);
            var ph = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.PhCol, TextAnchor.MiddleLeft, false);
            if (ph != null) ph.text = "搜索 id/名称/作者…";
            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }
            text.text = "";
            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            field.characterLimit = 48;
            field.lineType = TMP_InputField.LineType.SingleLine;
            // 焦点反馈（尘拍板 UI 小修）：金色光标/选区 + 聚焦时底色金调、placeholder 变暗
            field.caretColor = DdUiKit.K(DdUiKit.NativePalette.Accent);
            field.caretWidth = 2;
            Color gold = DdUiKit.K(DdUiKit.NativePalette.Accent);
            field.selectionColor = new Color(gold.r, gold.g, gold.b, 0.35f);
            field.onSelect.AddListener(delegate { SetFieldFocusVisual(field, true); });
            field.onDeselect.AddListener(delegate { SetFieldFocusVisual(field, false); });
            return field;
        }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public static GameObject ProbeRoot { get { return s_canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：自建 Canvas（未建返回 null）。</summary>
        public static Canvas ProbeCanvas { get { return s_canvasGo != null ? s_canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public static bool ProbeBuilt { get { return s_built; } }

        /// <summary>dd_uiprobe 面板级探针：内部可见态（规格 §1.3 逐面板口径）。</summary>
        public static bool ProbeShown { get { return s_built && s_canvasGo != null && s_canvasGo.activeSelf; } }

        private static void EnsureHost()
        {
            if (s_canvasGo != null) return;
            s_canvasGo = new GameObject("DouluoDalu_SkillLibAdmin");
            UnityEngine.Object.DontDestroyOnLoad(s_canvasGo);

            var canvas = s_canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PhantomChoiceSorting.Fallback;

            var scaler = s_canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            s_canvasGo.AddComponent<GraphicRaycaster>();
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("DouluoDalu_SkillLibAdminEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        // ============================================================================================
        // 刷新：统计 / 列表 / 详情 / 审计尾
        // ============================================================================================

        private static void Refresh()
        {
            var stats = SkillLibraryViewRules.Stats(s_entries);
            if (s_statsText != null)
            {
                s_statsText.text = "定义 " + stats.Total + " / 内置 " + stats.Builtin + " / 禁用 " + stats.Disabled
                    + " / 积分不足 " + stats.OverBudget + " / 被钳制 " + stats.Clamped
                    + " / 待审 " + stats.PendingReview + "（15 单开启）";
            }
            RefreshChipVisuals();
            RefreshList();
            RefreshAuditTail();
        }

        private static void RefreshList()
        {
            if (s_listScroll == null || s_listScroll.content == null) return;
            s_visible.Clear();
            var filtered = SkillLibraryViewRules.Filter(s_entries, s_search, s_filter);
            for (int i = 0; i < filtered.Count; i++) s_visible.Add(filtered[i]);

            var content = s_listScroll.content;
            for (int i = 0; i < s_rows.Count; i++)
            {
                if (s_rows[i] != null && s_rows[i].Root != null) UnityEngine.Object.Destroy(s_rows[i].Root.gameObject);
            }
            s_rows.Clear();

            // 选中序号先归一（首建/过滤后首行即选中态），行构建时据此画选中金调
            if (s_selectedIndex < 0 || s_selectedIndex >= s_visible.Count) s_selectedIndex = s_visible.Count > 0 ? 0 : -1;

            float rowH = 34f;
            content.sizeDelta = new Vector2(content.sizeDelta.x, Mathf.Max(s_visible.Count * rowH + 8f, 0f));
            for (int i = 0; i < s_visible.Count; i++)
            {
                int captured = i;
                var e = s_visible[i];
                var rowRoot = DdUiKit.NewRect(content, "Row" + i, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
                rowRoot.anchoredPosition = new Vector2(2f, -4f - i * rowH);
                rowRoot.sizeDelta = new Vector2(LeftW - 8f, rowH - 2f);
                // 端内回归缺陷 1：NativeScrollBox 的 VerticalLayoutGroup（childControlHeight=true）会把
                // 无 LayoutElement 的行压成 0 高（不可点）；必须显式声明首选高度。
                var rowLayout = rowRoot.gameObject.AddComponent<LayoutElement>();
                rowLayout.preferredHeight = rowH - 2f;

                bool selected = captured == s_selectedIndex;
                Color baseBg = selected
                    ? DdUiKit.UiReskin.SelRow   // B32：选中行 selRow（tokens §3）
                    : new Color(1f, 1f, 1f, 0f);
                var bg = DdUiKit.NewImage(rowRoot, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                    baseBg, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);
                bg.rectTransform.anchorMin = Vector2.zero;
                bg.rectTransform.anchorMax = Vector2.one;
                bg.rectTransform.offsetMin = Vector2.zero;
                bg.rectTransform.offsetMax = Vector2.zero;

                var btn = rowRoot.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                btn.onClick.AddListener(delegate { SelectRow(captured); });
                ApplyFeedback(btn, baseBg);

                string prefix = e.Kind == SkillLibraryEntryKind.Builtin
                    ? "〔内置〕"
                    : (e.Kind == SkillLibraryEntryKind.Baseline ? "〔基线〕" : (!e.Enabled ? "〔禁用〕" : ""));
                string mark = e.BudgetOver ? " ⚠" : "";
                var nameText = DdUiKit.NativeText(rowRoot, "Name", new Vector2(6f, 0f), new Vector2(LeftW - 20f, 16f),
                    // 标准列表配方（浅灰米色底）：白 / 灰 / 亮金（与属性页、技能页两表一致）
                    12, selected
                        ? DdUiKit.NativePalette.Accent
                        : (SkillLibraryViewRules.IsReadOnlyKind(e.Kind) ? DdUiKit.NativePalette.DimText : DdUiKit.NativePalette.BodyText),
                    TextAnchor.MiddleLeft, false);
                if (nameText != null)
                {
                    // 主标签中文名（非空优先，空回落 SkillId），代号降为 Meta——尘拍板 UI 小修
                    nameText.text = prefix + (string.IsNullOrEmpty(e.Name) ? e.SkillId : e.Name) + mark;
                    nameText.enableAutoSizing = false;
                    nameText.textWrappingMode = TextWrappingModes.NoWrap;
                    nameText.overflowMode = TextOverflowModes.Ellipsis;
                }
                var metaText = DdUiKit.NativeText(rowRoot, "Meta", new Vector2(6f, 16f), new Vector2(LeftW - 20f, 12f),
                    10, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
                if (metaText != null)
                {
                    metaText.text = e.SkillId + (string.IsNullOrEmpty(e.Author) ? "" : " · " + e.Author);
                    metaText.enableAutoSizing = false;
                    metaText.textWrappingMode = TextWrappingModes.NoWrap;
                    metaText.overflowMode = TextOverflowModes.Ellipsis;
                }
                s_rows.Add(new Row { Root = rowRoot, Button = btn, Bg = bg, Name = nameText, Meta = metaText });
            }

            RefreshDetail();
        }

        private static void SelectRow(int index)
        {
            s_selectedIndex = index;
            s_removeConfirmAt = -1f; // 换选中项重置二次确认（防「确认 A 后点 B 误删 B」）
            RefreshList();
        }

        private static void RefreshDetail()
        {
            if (s_selectedIndex < 0 || s_selectedIndex >= s_visible.Count)
            {
                if (s_detailTitle != null) s_detailTitle.text = "（无选中项）";
                if (s_detailBudget != null) s_detailBudget.text = "";
                if (s_detailClamp != null) s_detailClamp.text = "";
                if (s_detailWhitelist != null) s_detailWhitelist.text = "";
                if (s_toggleBtn != null) s_toggleBtn.gameObject.SetActive(false);
                if (s_removeBtn != null) s_removeBtn.gameObject.SetActive(false);
                return;
            }
            var e = s_visible[s_selectedIndex];
            // S4：只读判定单源（基线 + 内置）。变量名保持 isBaseline 是为不扰动既有面板锁的判据串，
            // 语义已扩为「只读来源」——详见 SkillLibraryViewRules.IsReadOnlyKind。
            bool isBaseline = SkillLibraryViewRules.IsReadOnlyKind(e.Kind);
            if (s_detailTitle != null) s_detailTitle.text = e.SkillId + "　" + e.Name;
            if (s_detailBudget != null)
            {
                if (e.Kind == SkillLibraryEntryKind.Builtin)
                {
                    // m8：内置段不跑 Evaluate ⇒ 此行不报预算分，只说明归属与只读属性（禁把默认 0 分当「极弱」误报）。
                    s_detailBudget.text = "内置技能（随包只读，不在本机编辑）";
                }
                else if (isBaseline)
                {
                    s_detailBudget.text = "基线技能（只读，不可禁用）";
                }
                else if (e.BudgetOver)
                {
                    // 积分口径（D2）：BudgetOver = 剩余积分 < 0（余额不足）。余额不足 ≠ 偏强，禁再用
                    // 「超阈值/偏强」措辞；【2026-12-23 积分硬上限】负分 = lint 红（保存/投稿/导入拦截，施放不拦）。
                    s_detailBudget.text = "<color=#6E1414>剩余积分 " + e.BudgetScore.ToString("0.#")
                        + " 不足（须 ≥ 0 才能保存）</color>";
                }
                else
                {
                    s_detailBudget.text = "剩余积分 " + e.BudgetScore.ToString("0.#");
                }
            }
            if (s_detailClamp != null)
            {
                // 数值配置批 b（spec §19 五）：无论内置还是自定义，都据实回答「当前世界帽下这技能会怎样」。
                // 内置段仍不跑 Evaluate（m8：不把预算分红字渲染给人误以为可调），只跑**超帽扫描**
                // SkillIntegralBalanceRules.InstalledOverCapNotes（纯读、不改定义、句句取 Core 单源）。
                var overCap = e.Def != null
                    ? SkillIntegralBalanceRules.InstalledOverCapNotes(e.Def, SkillGovernanceConfig.Limits())
                    : new List<string>();
                if (e.Kind == SkillLibraryEntryKind.Builtin)
                {
                    s_detailClamp.text = overCap.Count > 0
                        ? "超帽（内置只读段不跑治理闸，仅据实报运行期生效值）：" + string.Join("；", overCap)
                        : "（内置只读段：不跑治理闸评估；当前世界帽下无超帽项）";
                }
                else if (overCap.Count > 0)
                {
                    s_detailClamp.text = (e.ClampPreviews.Count > 0 ? "钳制命中：" + string.Join("；", e.ClampPreviews) + "；" : "")
                        + "超帽：" + string.Join("；", overCap);
                }
                else
                {
                    s_detailClamp.text = e.ClampPreviews.Count > 0
                        ? "钳制命中：" + string.Join("；", e.ClampPreviews)
                        : "无钳制命中";
                }
            }
            if (s_detailWhitelist != null) s_detailWhitelist.text = isBaseline ? "" : "白名单：写入时经治理闸校验（造型表与 07/09 同源）";
            if (s_toggleBtn != null)
            {
                s_toggleBtn.gameObject.SetActive(!isBaseline);
                if (s_toggleBtnLabel != null) s_toggleBtnLabel.text = e.Enabled ? "禁用此技" : "启用此技";
            }
            if (s_removeBtn != null)
            {
                s_removeBtn.gameObject.SetActive(!isBaseline);
                if (s_removeBtnLabel != null) s_removeBtnLabel.text = "移除此技";
            }
        }

        private static void RefreshAuditTail()
        {
            if (s_auditTail == null) return;
            var lines = DdGovernanceAudit.RecentLines;
            if (lines == null || lines.Count == 0)
            {
                s_auditTail.text = "（暂无治理操作记录）";
                return;
            }
            var sb = new System.Text.StringBuilder();
            int show = Mathf.Min(3, lines.Count);
            for (int i = 0; i < show; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(lines[i]);
            }
            s_auditTail.text = sb.ToString();
        }

        // ============================================================================================
        // 启用 / 禁用：定义带 enabled 字段随注册表下发 ⇒ 双端天然一致（无需额外 RPC）
        // ============================================================================================

        private static void OnToggleSelected()
        {
            if (s_selectedIndex < 0 || s_selectedIndex >= s_visible.Count) return;
            var e = s_visible[s_selectedIndex];
            // S4：基线（CSV 四表）+ 内置（随包 V3 库）同为只读——若只拦 Baseline，点一下内置行就会去调
            // SkillForgeLibraryStore.Find（用户库必然 miss）⇒ 弹「定义不在本机定义库」，或更糟：同 id 用户定义
            // 存在时被当成内置去改，把影子副本写进 config。
            if (SkillLibraryViewRules.IsReadOnlyKind(e.Kind)) return;
            var def = SkillForgeLibraryStore.Find(e.SkillId);
            if (def == null)
            {
                DouluoPlugin.ShowMsg("定义不在本机定义库（服务器端请用 dd_skilllib）");
                return;
            }
            def.Enabled = !e.Enabled;
            string reason;
            SkillGovernanceVerdict verdict;
            if (!SkillRegistryWriteService.TryWriteDefinition(def, out reason, out verdict))
            {
                DouluoPlugin.ShowMsg("写入被拒：" + reason);
                return;
            }
            e.Enabled = def.Enabled;
            DouluoPlugin.ShowMsg("「" + e.SkillId + "」已" + (e.Enabled ? "启用" : "禁用") + "（客户端 ≤60s 自动同步）");
            Refresh();
        }

        // ============================================================================================
        // 移除（房主事后下架，v3.2 第 6 步）：二次确认 → CommitServerRemove（注册表删除+清单版本++
        // +本地库同步删除）→ 全端周期重拉消失；被下架技能已学玩家施放走 12b2 缺失审计 + 快照门禁拒绝。
        // ============================================================================================

        private static void OnClickRemoveSelected()
        {
            if (s_selectedIndex < 0 || s_selectedIndex >= s_visible.Count) return;
            var e = s_visible[s_selectedIndex];
            if (SkillLibraryViewRules.IsReadOnlyKind(e.Kind)) return; // 基线/内置只读，同禁用门禁口径

            // 二次确认（3s 窗口）：破坏性操作防误触（先例 SkillForgePanel 清空二次确认遮罩）
            if (s_removeConfirmAt < 0f || Time.time - s_removeConfirmAt > 3f)
            {
                s_removeConfirmAt = Time.time;
                if (s_removeBtnLabel != null) s_removeBtnLabel.text = "再点一次确认移除";
                return;
            }
            s_removeConfirmAt = -1f;
            if (s_removeBtnLabel != null) s_removeBtnLabel.text = "移除此技";

            string reason;
            if (!SkillRegistrySyncRuntime.CommitServerRemove(e.SkillId, out reason))
            {
                DouluoPlugin.ShowMsg("移除失败：" + reason);
                return;
            }
            DouluoPlugin.ShowMsg("「" + e.SkillId + "」已从服务器注册表移除（全端 ≤60s 自动同步消失）");
            Refresh();
        }
        // ---------- dd_uiprobe 波 2 元素级探针（W2-C3；纯读取，绝不触发回调、绝不改状态） ----------
        // 置于类尾：新增成员不移动本文件既有 file:line 锚。

        /// <summary>dd_uiprobe 元素访问器（波 2 §2.4-7，7 条目 = 5 固定 + chip/row 2 族）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（伪 null 保留，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public static Button ProbeElement(string key)
        {
            if (key == null) return null;
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (indexed)
            {
                if (family == "skilllibadmin.chip") return index >= 0 && index < s_chipBtns.Count ? s_chipBtns[index] : null;
                if (family == "skilllibadmin.page") return index >= 0 && index < s_pageBtns.Count ? s_pageBtns[index] : null;
                if (family == "skilllibadmin.row")
                {
                    if (index < 0 || index >= s_rows.Count || s_rows[index] == null) return null;
                    return s_rows[index].Button;
                }
                // 数值配置批 b：积分平衡页的 8 族全部转交页内访问器（本文件仍是目录 host）
                switch (family)
                {
                    case "skilllibadmin.balance.preset":
                    case "skilllibadmin.balance.limit":
                    case "skilllibadmin.balance.limitup":
                    case "skilllibadmin.balance.quota":
                    case "skilllibadmin.balance.quotaup":
                    case "skilllibadmin.balance.denom":
                    case "skilllibadmin.balance.denomup":
                    case "skilllibadmin.balance.group":
                        return IntegralBalanceView.ProbeElementButton(family, index);
                }
                return null;
            }
            switch (key)
            {
                case "skilllibadmin.entry": return s_entryBtn;
                case "skilllibadmin.backdrop": return s_backdropBtn;
                case "skilllibadmin.close": return s_closeBtn;
                case "skilllibadmin.toggle": return s_toggleBtn;
                case "skilllibadmin.remove": return s_removeBtn;
                default: return null;
            }
        }

        /// <summary>dd_uiprobe 运行族报数（波 2 §2.2/§6.4）：行容器实际长度；未建 ⇒ 0；未知族 ⇒ 0。禁返回目录 Count。</summary>
        public static int ProbeFamilyCount(string family)
        {
            if (family == "skilllibadmin.row") return s_rows.Count;
            if (family == "skilllibadmin.page") return s_pageBtns.Count;
            if (family != null && family.StartsWith("skilllibadmin.balance.", StringComparison.Ordinal))
            {
                return IntegralBalanceView.ProbeFamilyCount(family);
            }
            return 0;
        }

        /// <summary>dd_uiprobe 区段门控证据（波 2 §6.3）：本文件唯一区段 `entry`（入口内嵌服主管理面板模板库页签，
        /// 由 AdminPanel 在模板库页签构建时调用 BuildEntry）。真源 = AdminPanel.ProbeBuilt，禁第二份状态。</summary>
        public static bool ProbeFeatureOff(string section)
        {
            if (section == "entry") return !AdminPanel.ProbeBuilt;
            return false;
        }

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------

        /// <summary>筛选芯片标签（原 BuildPanel 局部数组提升，值不变；§2.2 CountFromSkilllibChips 真源）。</summary>
        private static readonly string[] FilterChips = { "全部", "基线", "自定义", "已禁用", "内置" };

        /// <summary>筛选芯片按钮容器（族 skilllibadmin.chip{i} 载体；BuildPanel 创建点 Add，索引对齐 FilterChips）。</summary>
        private static readonly List<Button> s_chipBtns = new List<Button>();

        // ---------- 数值配置批 b：第二页「积分平衡」的页面状态（spec §19 四） ----------

        /// <summary>面板两页（声明序 = 页签序 = 序号值）。</summary>
        private enum SkillLibPage
        {
            /// <summary>技能库浏览/治理（本面板的原功能）。</summary>
            Library = 0,

            /// <summary>积分平衡（预设 / 9 治理帽 / 额度 / 分组分母 / 提示）。</summary>
            Balance = 1,
        }

        /// <summary>页签文案（真源；族 skilllibadmin.page{i} 基数 = 本条数）。</summary>
        private static readonly string[] PageLabels = { "技能库", "积分平衡" };

        private static SkillLibPage s_page = SkillLibPage.Library;
        private static readonly List<Button> s_pageBtns = new List<Button>();
        private static readonly List<TMP_Text> s_pageLabels = new List<TMP_Text>();

        /// <summary>技能库页控件（切到积分页时整批隐藏；不销毁不重建）。</summary>
        private static readonly List<GameObject> s_libraryWidgets = new List<GameObject>();

        /// <summary>dd_uiprobe 波 2 载体（键=skilllibadmin.entry）：BuildEntry 创建点赋值恰 1，访问器只 return。</summary>
        private static Button s_entryBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=skilllibadmin.backdrop）：BuildPanel 创建点赋值恰 1，访问器只 return。</summary>
        private static Button s_backdropBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=skilllibadmin.close）：同上。</summary>
        private static Button s_closeBtn;
    }
}
