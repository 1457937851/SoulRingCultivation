using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 动作预览面板：列出 Player Animator 里的所有可用动作（Trigger / Bool），
    // 点一个就让角色摆出对应动作，方便挑技能动作。
    public class AnimBrowser : MonoBehaviour
    {
        public static AnimBrowser Instance;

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
        private readonly List<Text> catLabels = new List<Text>();
        private readonly List<RectTransform> gridRects = new List<RectTransform>();
        private readonly List<Image> gridBgs = new List<Image>();
        private readonly List<Text> gridLabels = new List<Text>();
        private RectTransform prevRect, nextRect, closeRect;

        private Animator anim;
        private readonly List<string> allNames = new List<string>();
        private readonly List<bool> allIsBool = new List<bool>();
        private readonly List<int> allCat = new List<int>();

        private int cat;       // 0 = 全部
        private int page;
        private int perPage = 28;   // 4 列 × 7 行（紧凑版）
        private const int Cols = 4, Rows = 7;

        private string s_cat = "";

        // 分类名（和 matches 顺序一致）
        private static readonly string[] CatNames = { "全部", "剑", "斧", "锤", "枪戟", "匕首", "弓弩", "法杖", "拳", "工具", "通用", "情绪", "死亡" };

        // 单个 bool 动作的自动关闭时间
        private readonly List<string> boolActive = new List<string>();
        private readonly List<float> boolUntil = new List<float>();

        void Awake()
        {
            Instance = this;
            try { Build(); }
            catch (Exception e) { DouluoPlugin.Log.LogError("AnimBrowser build failed: " + e); }
        }

        // B32：逐面板换肤（tokens §3）——木面平涂后：木面字 ink/inkDim/greenLt，深盒（行/钮）上 white/gold。
        // 深底行/格上的正文色：white（tokens §1.2）。
        private static readonly Color LabelColor = DdUiKit.UiReskin.White;

        private void Build()
        {
            DdUiKit.GetFont(); // 字体统一走 DdUiKit（各 New* 内部也会兜底）

            canvasGo = new GameObject("DouluoDalu_AnimBrowser");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 480;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // 紧凑布局：贴屏幕左上角，尽量不挡视线（窗口/半屏游戏时也能看角色）
            panel = DdUiKit.NewRect(canvasGo.transform, "Panel", new Vector2(0f, 1f), new Vector2(0f, 1f));
            panel.anchoredPosition = PanelBackpackAvoidance.DefaultAnchoredPosition;
            panel.sizeDelta = new Vector2(470f, 400f);

            // B32：面板底 = 平涂 wood + woodDk 3px 外框（tokens §3；不再取原版木纹贴图），不接 litpanel。
            DdUiKit.NewTopLeftImage(panel, "Border", new Vector2(-3f, -3f), new Vector2(476f, 406f), DdUiKit.UiReskin.WoodDk);
            var bgImg = DdUiKit.NewTopLeftImage(panel, "Bg", new Vector2(0f, 0f), new Vector2(470f, 400f), DdUiKit.UiReskin.Wood);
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
            title = DdUiKit.NewTopLeftText(panel, "Title", new Vector2(26f, 13f), new Vector2(380f, 28f), 14, DdUiKit.UiReskin.Gold, TextAnchor.MiddleLeft);
            title.fontStyle = FontStyle.Bold;
            title.text = "动作预览（点击让角色摆动作）";

            // 分类按钮（2 行 × 7 列）：tokens §3 页签档（未激活 btnDark+gold / 选中 btnPri+white）
            for (int i = 0; i < CatNames.Length; i++)
            {
                int idx = i;
                float x = 8f + (i % 7) * 65f;
                float y = 52f + (i / 7) * 22f;
                var bg = DdUiKit.NewTopLeftImage(panel, "Cat" + i, new Vector2(x, y), new Vector2(61f, 20f), DdUiKit.UiReskin.BtnDark);
                var rt = bg.rectTransform;
                var t = DdUiKit.NewTopLeftText(rt, "T", new Vector2(0f, 0f), new Vector2(61f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter);
                t.text = CatNames[i];
                catRects.Add(rt);
                catLabels.Add(t);
            }

            // 技能格（4 × 7 紧凑）：tokens §3 列表行（rowWarm + white 字）
            for (int i = 0; i < Cols * Rows; i++)
            {
                int idx = i;
                float x = 8f + (i % Cols) * 114f;
                float y = 98f + (i / Cols) * 24f;
                var bg = DdUiKit.NewTopLeftImage(panel, "Slot" + i, new Vector2(x, y), new Vector2(109f, 21f), DdUiKit.UiReskin.RowWarm);
                var rt = bg.rectTransform;
                var t = DdUiKit.NewTopLeftText(rt, "T", new Vector2(0f, 0f), new Vector2(109f, 21f), 8, LabelColor, TextAnchor.MiddleCenter);
                gridRects.Add(rt);
                gridBgs.Add(bg);
                gridLabels.Add(t);
            }

            // 翻页 + 关闭（底栏）：次按钮 btnDark+gold / 关闭 btnPri+white
            float footY = 370f;
            var pb = DdUiKit.NewTopLeftImage(panel, "Prev", new Vector2(8f, footY), new Vector2(46f, 20f), DdUiKit.UiReskin.BtnDark);
            prevRect = pb.rectTransform;
            DdUiKit.NewTopLeftText(prevRect, "T", new Vector2(0f, 0f), new Vector2(46f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter).text = "< 上页";
            pageLabel = DdUiKit.NewTopLeftText(panel, "Page", new Vector2(58f, footY + 2f), new Vector2(120f, 18f), 9, DdUiKit.UiReskin.Ink, TextAnchor.MiddleCenter);
            pageLabel.alignment = TextAnchor.MiddleLeft;
            var nb = DdUiKit.NewTopLeftImage(panel, "Next", new Vector2(180f, footY), new Vector2(46f, 20f), DdUiKit.UiReskin.BtnDark);
            nextRect = nb.rectTransform;
            DdUiKit.NewTopLeftText(nextRect, "T", new Vector2(0f, 0f), new Vector2(46f, 20f), 9, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter).text = "下页 >";
            var cb = DdUiKit.NewTopLeftImage(panel, "Close", new Vector2(400f, footY), new Vector2(60f, 20f), DdUiKit.UiReskin.BtnPri);
            closeRect = cb.rectTransform;
            DdUiKit.NewTopLeftText(closeRect, "T", new Vector2(0f, 0f), new Vector2(60f, 20f), 9, DdUiKit.UiReskin.White, TextAnchor.MiddleCenter).text = "关闭";

            // 状态行（木面 → greenLt，tokens §1.2 浅底绿字）/ 提示行（木面 → inkDim）
            status = DdUiKit.NewTopLeftText(panel, "Status", new Vector2(8f, 266f), new Vector2(454f, 18f), 9, DdUiKit.UiReskin.GreenLt, TextAnchor.MiddleLeft);

            hint = DdUiKit.NewTopLeftText(panel, "Hint", new Vector2(8f, 286f), new Vector2(454f, 40f), 8, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft);
            hint.text = "点动作=播放并复制 Trigger 名到剪贴板；部分动作需手持对应武器；Bool 保持 3 秒。";

            built = true;
            canvasGo.SetActive(false);
        }

        public void SetScale(float sc)
        {
            if (sc < 0.4f) sc = 0.4f;
            if (sc > 1.3f) sc = 1.3f;
            try
            {
                if (DouluoPlugin.CfgAnimBrowserScale != null)
                {
                    DouluoPlugin.CfgAnimBrowserScale.Value = sc;
                    // N1：读失败会话内不落盘（旧 cfg 快照不可信）；正常路径才显式 Save 绕过 SaveOnConfigSet。
                    if (DouluoPlugin.TryPersistConfig())
                    {
                        try { DouluoPlugin.CfgAnimBrowserScale.ConfigFile.Save(); } catch { }
                    }
                }
                if (panel != null) panel.localScale = new Vector3(sc, sc, 1f);
                if (status != null) status.text = "面板缩放：" + sc.ToString("0.00");
            }
            catch { }
        }

        public float GetScale()
        {
            try { return DouluoPlugin.CfgAnimBrowserScale != null ? DouluoPlugin.CfgAnimBrowserScale.Value : 1f; } catch { return 1f; }
        }
        private void ApplyScale()
        {
            try
            {
                float sc = DouluoPlugin.CfgAnimBrowserScale != null ? DouluoPlugin.CfgAnimBrowserScale.Value : 0.8f;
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
        // 键面 = 规格附录 B F 区（animbrowser）：anim.panel / anim.close / anim.prev / anim.next 固定 4 键
        //        + 索引族 anim.cat{0..12}（CatNames.Length）/ anim.grid{0..27}（Cols*Rows）。
        // manual_hit 类别：本面板无 Button，命中全靠 Update 里自写的 RectangleContainsScreenPoint
        //        （顺序 close → cat → prev → next → grid）；本区**只回命中几何原始引用**，命中段一行不改、不顺手整理。
        // 契约同 DouluoHud：返回原始字段引用；未知键 / 未建 / 越界 → null；禁扫树 / 引用缓存 / 节点启停 / 交互态赋值。
        // 索引基（规格 §2.5 MIN-11）：anim.cat / anim.grid 均 **0 基**（与 catRects / gridRects 下标同基）。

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
                    case "anim.panel": return panel;
                    case "anim.close": return closeRect;
                    case "anim.prev": return prevRect;
                    case "anim.next": return nextRect;
                    default: return null;
                }
            }
            switch (family)
            {
                case "anim.cat": return ListItemAt(catRects, index);
                case "anim.grid": return ListItemAt(gridRects, index);
                default: return null;
            }
        }

        /// <summary>元素文本（原始 Text 引用）：anim.cat → 分类名小字；anim.grid → 动作名小字；其余 → null。</summary>
        public Text ProbeElementText(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed) return null;
            if (family == "anim.cat") return ListItemAt(catLabels, index);
            if (family == "anim.grid") return ListItemAt(gridLabels, index);
            return null;
        }

        /// <summary>族基数原始值（族入口模式）：anim.cat → catRects.Count；anim.grid → gridRects.Count。 </summary>
        public int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                case "anim.cat": return catRects != null ? catRects.Count : 0;
                case "anim.grid": return gridRects != null ? gridRects.Count : 0;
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
            UiModalStack.Open(UiModalIds.AnimBrowser, Hide); // 注册关闭回调：Esc 栈顶仲裁只关本窗
            ApplyScale();
            Gather();
            Refresh();
        }

        public void Hide()
        {
            shown = false;
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(UiModalIds.AnimBrowser);
            // 关闭时清理所有按住类动作
            for (int i = 0; i < boolActive.Count; i++)
            {
                try { if (anim != null) anim.SetBool(boolActive[i], false); } catch { }
            }
            boolActive.Clear();
            boolUntil.Clear();
        }

        private void Gather()
        {
            anim = null;
            allNames.Clear(); allIsBool.Clear(); allCat.Clear();
            try
            {
                var p = Player.m_localPlayer;
                if (p != null) anim = p.GetComponentInChildren<Animator>();
                if (anim == null) return;
                var ps = anim.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    var pr = ps[i];
                    if (pr.type != AnimatorControllerParameterType.Trigger && pr.type != AnimatorControllerParameterType.Bool) continue;
                    allNames.Add(pr.name);
                    allIsBool.Add(pr.type == AnimatorControllerParameterType.Bool);
                    allCat.Add(Categorize(pr.name));
                }
            }
            catch { }
        }

        private static int Categorize(string n)
        {
            if (n.StartsWith("swing_longsword") || n == "sword_secondary" || n.StartsWith("greatsword")) return 1;
            if (n.StartsWith("swing_axe") || n == "axe_secondary" || n.StartsWith("battleaxe") || n.StartsWith("dualaxes")) return 2;
            if (n.StartsWith("swing_hammer") || n == "swing_sledge" || n == "mace_secondary") return 3;
            if (n.StartsWith("spear_") || n.StartsWith("atgeir_")) return 4;
            if (n.StartsWith("knife_") || n.StartsWith("dual_knives")) return 5;
            if (n.StartsWith("bow_") || n.StartsWith("crossbow") || n.StartsWith("reload_crossbow")) return 6;
            if (n.StartsWith("staff_") || n.StartsWith("recharge_lightningstaff")) return 7;
            if (n.StartsWith("unarmed_")) return 8;
            if (n.StartsWith("swing_pickaxe") || n.StartsWith("swing_hoe") || n == "scything" || n.StartsWith("shovel")
                || n.StartsWith("fishingrod") || n == "place_feast" || n == "throw_bomb") return 9;
            if (n.StartsWith("emote_")) return 11;
            if (n.StartsWith("death")) return 12;
            return 10;
        }

        private List<int> Filtered()
        {
            var list = new List<int>();
            string key = s_cat;
            for (int i = 0; i < allNames.Count; i++)
            {
                if (cat != 0 && allCat[i] != cat) continue;
                if (!string.IsNullOrEmpty(key) && allNames[i].IndexOf(key, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(i);
            }
            return list;
        }

        public void Refresh()
        {
            if (!built) return;
            // 分类高亮
            for (int i = 0; i < catRects.Count; i++)
            {
                bool on = (cat == i);
                var img = catRects[i].GetComponent<Image>();
                if (img != null) img.color = DdUiKit.K(on ? DdUiKit.UiReskin.BtnPri : DdUiKit.UiReskin.BtnDark);
                if (i < catLabels.Count && catLabels[i] != null)
                    catLabels[i].color = DdUiKit.K(on ? DdUiKit.UiReskin.White : DdUiKit.UiReskin.Gold);
            }
            var list = Filtered();
            int pages = Mathf.Max(1, (list.Count + perPage - 1) / perPage);
            if (page >= pages) page = pages - 1;
            if (page < 0) page = 0;
            int start = page * perPage;
            for (int i = 0; i < gridRects.Count; i++)
            {
                int k = start + i;
                if (k >= list.Count)
                {
                    gridLabels[i].text = "";
                    gridBgs[i].color = DdUiKit.K(DdUiKit.UiReskin.ListBg);
                    continue;
                }
                int idx = list[k];
                string nm = allNames[idx];
                gridLabels[i].text = nm + (allIsBool[idx] ? "  (Bool)" : "");
                gridBgs[i].color = DdUiKit.K(DdUiKit.UiReskin.RowWarm);
            }
            pageLabel.text = "第 " + (page + 1) + " / " + pages + " 页 · 共 " + list.Count + " 个";
            if (status != null) status.text = "当前分类：" + CatNames[cat];
        }

        private void ApplyBackpackAvoidance()
        {
            PanelBackpackAvoidance.Apply(panel, canvas);
        }

        private void Play(string name, bool isBool)
        {
            try
            {
                if (anim == null) return;
                if (isBool)
                {
                    anim.SetBool(name, true);
                    boolActive.Add(name);
                    boolUntil.Add(Time.time + 3f);
                    DouluoPlugin.Log.LogInfo("[AnimBrowser] bool " + name);
                }
                else
                {
                    anim.SetTrigger(name);
                    DouluoPlugin.Log.LogInfo("[AnimBrowser] trigger " + name);
                }
                // 点击即把动作名复制到剪贴板，供调试 / 对照 anim_spec（skill_presentation.csv 的动作编排列）
                bool copied = false;
                try { GUIUtility.systemCopyBuffer = name; copied = true; } catch { }
                if (status != null)
                    status.text = "已播放：" + name + (isBool ? "（保持 3 秒）" : "") + (copied ? "　已复制到剪贴板：" + name : "");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("AnimBrowser play failed: " + e.Message); }
        }

        public static void PlayOnPlayer(string name, out string result)
        {
            result = "not found";
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) { result = "no player"; return; }
                var a = p.GetComponentInChildren<Animator>();
                if (a == null) { result = "no animator"; return; }
                var ps = a.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].name != name) continue;
                    if (ps[i].type == AnimatorControllerParameterType.Trigger)
                    {
                        a.SetTrigger(name);
                        result = "trigger";
                        return;
                    }
                    if (ps[i].type == AnimatorControllerParameterType.Bool)
                    {
                        a.SetBool(name, true);
                        result = "bool";
                        return;
                    }
                }
            }
            catch (Exception e) { result = "error: " + e.Message; }
        }

        void Update()
        {
            if (!built || !shown) return;

            // M6-09：背包开启时避让原版背包窗口，关闭后归位左上角 (10,-10)
            ApplyBackpackAvoidance();

            if (anim == null) Gather();

            // bool 动作自动关闭
            for (int i = boolActive.Count - 1; i >= 0; i--)
            {
                if (Time.time >= boolUntil[i])
                {
                    try { if (anim != null) anim.SetBool(boolActive[i], false); } catch { }
                    boolActive.RemoveAt(i);
                    boolUntil.RemoveAt(i);
                }
            }

            // Esc 关闭已收口到 CursorFreedom/MenuInputPatches 双层仲裁 + UiModalStack 栈顶回调，面板不再自轮询
            // Ctrl + [ / ] 实时调整面板大小（不用重启游戏）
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
                // 关闭
                if (closeRect != null && RectTransformUtility.RectangleContainsScreenPoint(closeRect, mp, null)) { Hide(); return; }
                // 分类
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
                // 翻页
                if (prevRect != null && RectTransformUtility.RectangleContainsScreenPoint(prevRect, mp, null)) { page--; Refresh(); return; }
                if (nextRect != null && RectTransformUtility.RectangleContainsScreenPoint(nextRect, mp, null)) { page++; Refresh(); return; }
                // 格子
                var list = Filtered();
                int start = page * perPage;
                for (int i = 0; i < gridRects.Count; i++)
                {
                    if (!RectTransformUtility.RectangleContainsScreenPoint(gridRects[i], mp, null)) continue;
                    int k = start + i;
                    if (k < list.Count)
                    {
                        int idx = list[k];
                        Play(allNames[idx], allIsBool[idx]);
                    }
                    return;
                }
            }
            catch { }
        }

        void OnDestroy()
        {
            UiModalStack.Close(UiModalIds.AnimBrowser);
        }
    }
}
