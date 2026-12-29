using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 声音预览面板：列出原版所有带 AudioSource 的 sfx_* prefab，
    // 点一个就在角色身上播放，并把 prefab 名复制到剪贴板，方便挑技能音效。
    public class SoundBrowser : MonoBehaviour
    {
        public static SoundBrowser Instance;

        private GameObject canvasGo;
        private Canvas canvas;
        private RectTransform panel;
        private bool built;
        private bool shown;

        private Text title;
        private Text hint;
        private Text pageLabel;
        private Text status;

        private readonly List<RectTransform> catRects = new List<RectTransform>();
        private readonly List<RectTransform> gridRects = new List<RectTransform>();
        private readonly List<Image> gridBgs = new List<Image>();
        private readonly List<Text> gridLabels = new List<Text>();
        private RectTransform prevRect, nextRect, closeRect;

        private readonly List<string> allNames = new List<string>();
        private readonly List<int> allCat = new List<int>();

        private int cat;       // 0 = 全部
        private int page;
        private const int Cols = 4, Rows = 7;
        private const int PerPage = Cols * Rows;

        private static readonly string[] CatNames = { "全部", "剑", "斧", "锤", "枪戟", "弓弩", "法杖", "徒手", "命中", "怪物", "建筑", "玩家", "其它" };

        void Awake()
        {
            Instance = this;
            try { Build(); }
            catch (Exception e) { DouluoPlugin.Log.LogError("SoundBrowser build failed: " + e); }
        }

        // B32：逐面板换肤（tokens §3）——深底行/格上的正文色：white。
        private static readonly Color LabelColor = DdUiKit.UiReskin.White;

        private void Build()
        {
            DdUiKit.GetFont(); // 字体统一走 DdUiKit（各 New* 内部也会兜底）

            canvasGo = new GameObject("DouluoDalu_SoundBrowser");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 481;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            panel = DdUiKit.NewRect(canvasGo.transform, "Panel", new Vector2(0f, 1f), new Vector2(0f, 1f));
            panel.anchoredPosition = PanelBackpackAvoidance.DefaultAnchoredPosition;
            panel.sizeDelta = new Vector2(470f, 420f);

            // B32：面板底 = 平涂 wood + woodDk 3px 外框（tokens §3；不再取原版木纹贴图），不接 litpanel。
            DdUiKit.NewTopLeftImage(panel, "Border", new Vector2(-3f, -3f), new Vector2(476f, 426f), DdUiKit.UiReskin.WoodDk);
            var bgImg = DdUiKit.NewTopLeftImage(panel, "Bg", new Vector2(0f, 0f), new Vector2(470f, 420f), DdUiKit.UiReskin.Wood);
            bgImg.sprite = DdUiKit.RoundSprite(5f);
            bgImg.type = Image.Type.Sliced;
            bgImg.raycastTarget = true;

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题左对齐）
            var titleBarRt = DdUiKit.NewRect(panel, "TitleBar", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            titleBarRt.anchoredPosition = new Vector2(10f, -8f);
            titleBarRt.sizeDelta = new Vector2(450f, 38f);
            var titleBarImg = titleBarRt.gameObject.AddComponent<Image>();
            titleBarImg.sprite = DdUiKit.RoundSprite(5f);
            titleBarImg.type = Image.Type.Sliced;
            titleBarImg.color = DdUiKit.K(DdUiKit.UiReskin.Card);
            titleBarImg.raycastTarget = false;
            DdUiKit.NewHollowImage(panel, "TitleBarBorder", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -8f), new Vector2(450f, 38f), DdUiKit.UiReskin.CardBd, 5f, 2f, false);
            title = DdUiKit.NewTopLeftText(panel, "Title", new Vector2(26f, 13f), new Vector2(390f, 28f), 14, DdUiKit.UiReskin.Gold, TextAnchor.MiddleLeft);
            title.fontStyle = FontStyle.Bold;
            title.text = "声音预览（点击播放并复制音效名）";

            // 分类（2 行 × 7 列）：tokens §3 页签档（未激活 btnDark+gold / 选中 btnPri+white）
            for (int i = 0; i < CatNames.Length; i++)
            {
                float x = 8f + (i % 7) * 65f;
                float y = 52f + (i / 7) * 22f;
                var bg = DdUiKit.NewTopLeftImage(panel, "Cat" + i, new Vector2(x, y), new Vector2(61f, 20f), DdUiKit.UiReskin.BtnDark);
                var rt = bg.rectTransform;
                DdUiKit.NewTopLeftText(rt, "T", new Vector2(0f, 0f), new Vector2(61f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter).text = CatNames[i];
                catRects.Add(rt);
            }

            // 音效格（4 × 7）：tokens §3 列表行（rowWarm + white 字）
            for (int i = 0; i < PerPage; i++)
            {
                float x = 8f + (i % Cols) * 114f;
                float y = 98f + (i / Cols) * 24f;
                var bg = DdUiKit.NewTopLeftImage(panel, "Slot" + i, new Vector2(x, y), new Vector2(109f, 21f), DdUiKit.UiReskin.RowWarm);
                var rt = bg.rectTransform;
                var t = DdUiKit.NewTopLeftText(rt, "T", new Vector2(0f, 0f), new Vector2(109f, 21f), 7, LabelColor, TextAnchor.MiddleCenter);
                gridRects.Add(rt);
                gridBgs.Add(bg);
                gridLabels.Add(t);
            }

            float footY = 370f;
            var pb = DdUiKit.NewTopLeftImage(panel, "Prev", new Vector2(8f, footY), new Vector2(46f, 20f), DdUiKit.UiReskin.BtnDark);
            prevRect = pb.rectTransform;
            DdUiKit.NewTopLeftText(prevRect, "T", new Vector2(0f, 0f), new Vector2(46f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter).text = "< 上页";
            pageLabel = DdUiKit.NewTopLeftText(panel, "Page", new Vector2(58f, footY + 2f), new Vector2(150f, 18f), 9, DdUiKit.UiReskin.Ink, TextAnchor.MiddleCenter);
            pageLabel.alignment = TextAnchor.MiddleLeft;
            var nb = DdUiKit.NewTopLeftImage(panel, "Next", new Vector2(212f, footY), new Vector2(46f, 20f), DdUiKit.UiReskin.BtnDark);
            nextRect = nb.rectTransform;
            DdUiKit.NewTopLeftText(nextRect, "T", new Vector2(0f, 0f), new Vector2(46f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter).text = "下页 >";
            var cb = DdUiKit.NewTopLeftImage(panel, "Close", new Vector2(400f, footY), new Vector2(60f, 20f), DdUiKit.UiReskin.BtnPri);
            closeRect = cb.rectTransform;
            DdUiKit.NewTopLeftText(closeRect, "T", new Vector2(0f, 0f), new Vector2(60f, 20f), 9, DdUiKit.UiReskin.White, TextAnchor.MiddleCenter).text = "关闭";

            // 状态行（木面 → greenLt）/ 提示行（木面 → inkDim）
            status = DdUiKit.NewTopLeftText(panel, "Status", new Vector2(8f, 266f), new Vector2(454f, 18f), 9, DdUiKit.UiReskin.GreenLt, TextAnchor.MiddleLeft);

            hint = DdUiKit.NewTopLeftText(panel, "Hint", new Vector2(8f, 286f), new Vector2(454f, 40f), 8, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft);
            hint.text = "点音效=在角色身上播放并复制 prefab 名到剪贴板；Ctrl+[ / ] 调大小；F7 开关。";

            built = true;
            canvasGo.SetActive(false);
        }

        public void SetScale(float sc)
        {
            if (sc < 0.4f) sc = 0.4f;
            if (sc > 1.3f) sc = 1.3f;
            try
            {
                if (DouluoPlugin.CfgSoundBrowserScale != null)
                {
                    DouluoPlugin.CfgSoundBrowserScale.Value = sc;
                    // N1：读失败会话内不落盘（旧 cfg 快照不可信）；正常路径才显式 Save 绕过 SaveOnConfigSet。
                    if (DouluoPlugin.TryPersistConfig())
                    {
                        try { DouluoPlugin.CfgSoundBrowserScale.ConfigFile.Save(); } catch { }
                    }
                }
                if (panel != null) panel.localScale = new Vector3(sc, sc, 1f);
                if (status != null) status.text = "面板缩放：" + sc.ToString("0.00");
            }
            catch { }
        }

        public float GetScale()
        {
            try { return DouluoPlugin.CfgSoundBrowserScale != null ? DouluoPlugin.CfgSoundBrowserScale.Value : 1f; } catch { return 1f; }
        }

        private void ApplyScale()
        {
            try
            {
                float sc = DouluoPlugin.CfgSoundBrowserScale != null ? DouluoPlugin.CfgSoundBrowserScale.Value : 1f;
                if (sc < 0.4f) sc = 0.4f;
                if (sc > 1.3f) sc = 1.3f;
                if (panel != null) panel.localScale = new Vector3(sc, sc, 1f);
            }
            catch { }
        }

        public bool IsShown { get { return shown; } }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：自建 Canvas（未建返回 null；无自建画布的宿主恒 null）。</summary>
        public Canvas ProbeCanvas { get { return canvas; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public bool ProbeBuilt { get { return built; } }

        /// <summary>dd_uiprobe 面板级探针：内部可见态（规格 §1.3 逐面板口径，禁统一用 activeSelf &amp;&amp; built 替代）。</summary>
        public bool ProbeShown { get { return built && canvasGo != null && canvasGo.activeSelf; } }

        // ---------- dd_uiprobe 元素级只读访问器（B5；纯读取，绝不触发回调、绝不改状态） ----------
        // 键面 = 规格附录 B F 区（soundbrowser）：sound.panel / sound.close / sound.prev / sound.next 固定 4 键
        //        + 索引族 sound.cat{0..12}（CatNames.Length）/ sound.grid{0..27}（PerPage = Cols*Rows）。
        // manual_hit 类别：本面板无 Button，命中全靠 Update 里自写的 RectangleContainsScreenPoint
        //        （顺序 close → cat → prev → next → grid）；本区**只回命中几何原始引用**，命中段一行不改、不顺手整理。
        // 契约同 DouluoHud：返回原始字段引用；未知键 / 未建 / 越界 → null；禁扫树 / 引用缓存 / 节点启停 / 交互态赋值。
        // 索引基（规格 §2.5 MIN-11）：sound.cat / sound.grid 均 **0 基**（与 catRects / gridRects 下标同基）。

        /// <summary>元素命中矩形（原始字段引用）。固定 4 键 + 两族；未知键 / 未建 / 越界 → null。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed)
            {
                switch (key)
                {
                    case "sound.panel": return panel;
                    case "sound.close": return closeRect;
                    case "sound.prev": return prevRect;
                    case "sound.next": return nextRect;
                    default: return null;
                }
            }
            switch (family)
            {
                case "sound.cat": return ListItemAt(catRects, index);
                case "sound.grid": return ListItemAt(gridRects, index);
                default: return null;
            }
        }

        /// <summary>元素文本（原始 Text 引用）：sound.grid → 音效名小字；sound.cat 与固定 4 键 → null
        /// （分类文本在 Build 内联创建后未留存引用 ⇒ 原始字段缺失，如实回 null，不自建引用）。</summary>
        public Text ProbeElementText(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed) return null;
            if (family == "sound.grid") return ListItemAt(gridLabels, index);
            return null;
        }

        /// <summary>族基数原始值（族入口模式）：sound.cat → catRects.Count；sound.grid → gridRects.Count。 </summary>
        public int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                case "sound.cat": return catRects != null ? catRects.Count : 0;
                case "sound.grid": return gridRects != null ? gridRects.Count : 0;
                default: return 0;
            }
        }

        /// <summary>0 基下标取列表原始项（越界 / 未建 → null）。</summary>
        private static T ListItemAt<T>(List<T> items, int index) where T : class
        {
            if (items == null || index < 0 || index >= items.Count) return null;
            return items[index];
        }

        // 供 CraftingTabHost 端内帧证探针读取面板几何与画布排序（M6-09）
        public RectTransform Panel { get { return panel; } }
        public Canvas CanvasComp { get { return canvas; } }

        public void Toggle() { if (shown) Hide(); else Show(); }

        public void Show()
        {
            if (!built) return;
            if (Player.m_localPlayer == null) return;
            shown = true;
            canvasGo.SetActive(true);
            UiModalStack.Open(UiModalIds.SoundBrowser, Hide); // 注册关闭回调：Esc 栈顶仲裁只关本窗
            ApplyScale();
            Gather();
            Refresh();
        }

        public void Hide()
        {
            shown = false;
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(UiModalIds.SoundBrowser);
        }

        private void Gather()
        {
            allNames.Clear(); allCat.Clear();
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null || scene.m_prefabs == null) return;
                for (int i = 0; i < scene.m_prefabs.Count; i++)
                {
                    var go = scene.m_prefabs[i];
                    if (go == null || string.IsNullOrEmpty(go.name)) continue;
                    if (!go.name.StartsWith("sfx", StringComparison.OrdinalIgnoreCase) && !go.name.StartsWith("fx_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (go.GetComponent<AudioSource>() == null) continue;
                    allNames.Add(go.name);
                    allCat.Add(Categorize(go.name));
                }
                allNames.Sort(StringComparer.OrdinalIgnoreCase);
                // 排序后分类重排
                allCat.Clear();
                for (int i = 0; i < allNames.Count; i++) allCat.Add(Categorize(allNames[i]));
            }
            catch { }
        }

        private static int Categorize(string n)
        {
            string s = n.ToLowerInvariant();
            if (s.Contains("sword") || s.Contains("krom")) return 1;
            if (s.Contains("axe")) return 2;
            if (s.Contains("sledge") || s.Contains("club") || s.Contains("mace") || s.Contains("hammer")) return 3;
            if (s.Contains("spear") || s.Contains("atgeir")) return 4;
            if (s.Contains("bow") || s.Contains("arbalest") || s.Contains("arrow") || s.Contains("crossbow") || s.Contains("bolt")) return 5;
            if (s.Contains("staff")) return 6;
            if (s.Contains("punch") || s.Contains("unarmed") || s.Contains("kick") || s.Contains("claw") || s.Contains("bite")) return 7;
            if (s.Contains("hit") || s.Contains("block") || s.Contains("parry") || s.Contains("impact") || s.Contains("damage")) return 8;
            if (s.Contains("boar") || s.Contains("greydwarf") || s.Contains("troll") || s.Contains("wolf") || s.Contains("drake")
                || s.Contains("serpent") || s.Contains("skeleton") || s.Contains("blob") || s.Contains("draugr") || s.Contains("bat")
                || s.Contains("deer") || s.Contains("neck") || s.Contains("seeker") || s.Contains("goblin") || s.Contains("tick")
                || s.Contains("growth") || s.Contains("abomination") || s.Contains("lox") || s.Contains("bear") || s.Contains("hare")) return 9;
            if (s.Contains("build") || s.Contains("destroy") || s.Contains("door") || s.Contains("chest") || s.Contains("portal")
                || s.Contains("wood") || s.Contains("stone") || s.Contains("rock") || s.Contains("tree") || s.Contains("bush")
                || s.Contains("sail") || s.Contains("ship") || s.Contains("cart")) return 10;
            if (s.Contains("walk") || s.Contains("run") || s.Contains("jump") || s.Contains("land") || s.Contains("swim")
                || s.Contains("foot") || s.Contains("death") || s.Contains("hurt") || s.Contains("voice") || s.Contains("emote")) return 11;
            return 12;
        }

        private List<int> Filtered()
        {
            var list = new List<int>();
            for (int i = 0; i < allNames.Count; i++)
            {
                if (cat != 0 && allCat[i] != cat) continue;
                list.Add(i);
            }
            return list;
        }

        public void Refresh()
        {
            if (!built) return;
            for (int i = 0; i < catRects.Count; i++)
            {
                bool on = (cat == i);
                var img = catRects[i].GetComponent<Image>();
                if (img != null) img.color = DdUiKit.K(on ? DdUiKit.UiReskin.BtnPri : DdUiKit.UiReskin.BtnDark);
                var lblTf = catRects[i].Find("T");
                var lbl = lblTf != null ? lblTf.GetComponent<Text>() : null;
                if (lbl != null) lbl.color = DdUiKit.K(on ? DdUiKit.UiReskin.White : DdUiKit.UiReskin.Gold);
            }
            var list = Filtered();
            int pages = Mathf.Max(1, (list.Count + PerPage - 1) / PerPage);
            if (page >= pages) page = pages - 1;
            if (page < 0) page = 0;
            int start = page * PerPage;
            for (int i = 0; i < gridRects.Count; i++)
            {
                int k = start + i;
                if (k >= list.Count)
                {
                    gridLabels[i].text = "";
                    gridBgs[i].color = DdUiKit.K(DdUiKit.UiReskin.ListBg);
                    continue;
                }
                gridLabels[i].text = allNames[list[k]];
                gridBgs[i].color = DdUiKit.K(DdUiKit.UiReskin.RowWarm);
            }
            pageLabel.text = "第 " + (page + 1) + " / " + pages + " 页 · 共 " + list.Count + " 个";
            if (status != null) status.text = "当前分类：" + CatNames[cat];
        }

        private void ApplyBackpackAvoidance()
        {
            PanelBackpackAvoidance.Apply(panel, canvas);
        }

        private void Play(string name)
        {
            try
            {
                if (Player.m_localPlayer == null) return;
                bool ok = PlaySound(name);
                bool copied = false;
                try { GUIUtility.systemCopyBuffer = name; copied = true; } catch { }
                if (status != null)
                    status.text = (ok ? "已播放：" : "未找到音效：") + name + (copied ? "　已复制到剪贴板" : "");
                DouluoPlugin.Log.LogInfo("[SoundBrowser] " + (ok ? "play " : "missing ") + name);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("SoundBrowser play failed: " + e.Message); }
        }

        // 在本地玩家身上播放一个 prefab 音效（供面板和命令复用；纯本地试听，非全队可闻语义）
        // 2026-12-16：迁到既有 staged 克隆单源 DdVanillaFxClone.SpawnAt（非激活 staging → 按单源
        // DragonBreathFxRules.ShouldStripComponent 剥 ZNetView/ZSyncTransform/TimedDestruction/CamShaker → 定位 → 激活
        // → ScheduleDestroy 4s）。旧实现是裸 UnityEngine.Object.Instantiate、不剥 ZNetView ⇒ prefab 带 ZNetView 时会建
        // ZDO，编辑器/面板试听时队友可能听到。失败诚实：SpawnAt 是 void 且吞异常 ⇒ 先 VanillaAssetLookup.Resolve
        // 判空再调（同 A3 BossRoarRuntime 先例），取不到 prefab 仍返回 false。不在此另写第二份剥离名单。
        public static bool PlaySound(string prefabName)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || ZNetScene.instance == null || string.IsNullOrEmpty(prefabName)) return false;
                if (VanillaAssetLookup.Resolve(prefabName) == null) return false;
                DdVanillaFxClone.SpawnAt(prefabName, p.transform.position + Vector3.up * 1.2f, Quaternion.identity, 4f);
                return true;
            }
            catch { return false; }
        }

        void Update()
        {
            if (!built || !shown) return;

            // M6-09：背包开启时避让原版背包窗口，关闭后归位左上角 (10,-10)
            ApplyBackpackAvoidance();

            // Esc 关闭已收口到 CursorFreedom/MenuInputPatches 双层仲裁 + UiModalStack 栈顶回调，面板不再自轮询
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            {
                if (Input.GetKeyDown(KeyCode.LeftBracket)) { SetScale(GetScale() - 0.1f); return; }
                if (Input.GetKeyDown(KeyCode.RightBracket)) { SetScale(GetScale() + 0.1f); return; }
            }

            if (!Input.GetMouseButtonDown(0)) return;
            try
            {
                if (DouluoPlugin.IsTyping()) return;
                var mp = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
                if (closeRect != null && RectTransformUtility.RectangleContainsScreenPoint(closeRect, mp, null)) { Hide(); return; }
                for (int i = 0; i < catRects.Count; i++)
                {
                    if (RectTransformUtility.RectangleContainsScreenPoint(catRects[i], mp, null))
                    {
                        cat = i;
                        page = 0;
                        Refresh();
                        return;
                    }
                }
                if (prevRect != null && RectTransformUtility.RectangleContainsScreenPoint(prevRect, mp, null)) { page--; Refresh(); return; }
                if (nextRect != null && RectTransformUtility.RectangleContainsScreenPoint(nextRect, mp, null)) { page++; Refresh(); return; }
                var list = Filtered();
                int start = page * PerPage;
                for (int i = 0; i < gridRects.Count; i++)
                {
                    if (!RectTransformUtility.RectangleContainsScreenPoint(gridRects[i], mp, null)) continue;
                    int k = start + i;
                    if (k < list.Count) Play(allNames[list[k]]);
                    return;
                }
            }
            catch { }
        }

        void OnDestroy()
        {
            UiModalStack.Close(UiModalIds.SoundBrowser);
        }
    }
}
