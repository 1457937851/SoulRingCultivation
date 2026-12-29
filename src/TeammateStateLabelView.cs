using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· 头顶 3D 标签（尘 2026-11-30 拍板：显示面 = 角色头顶世界
    // 空间文本/条，不做 HUD 小队面板）。照魂环年份文字范式（SoulRingVisual.CreateYearLabel 的
    // TextMesh + 深色描边底字 + DdRingBillboard 面向相机），进度条 = 双 quad（ProcAssets.GetMaterial
    // 单源取材质 + 透明配方）。
    //
    // 挂点/生命周期/清理（新口径）：
    //   · 跟随玩家位置：每帧把标签根放到目标玩家头顶（LateUpdate，不用 0.25s 拍子驱动位置）。
    //   · 死亡隐藏：目标玩家死亡 ⇒ 整标签隐藏（复活后表内条目仍新鲜则恢复）。
    //   · 退服/换区清除：表条目由 SkillStateBitRuntime 活跃集清扫移除 ⇒ 本视图同步销毁标签。
    //   · TTL 到期清除：引导位过期被表移除、充能位过期标 Stale 不再显示 ⇒ 无活跃状态位即无标签
    //     （「不发包 = 无标签」；充能位最后一次已知真值保留在表内但不渲染）。
    //   · 远端不可见：标签只对「PvP 友军」渲染（CoopRules.AreFriendly 单源复用，不另写第二套判定）；
    //     本地玩家永不进表（OnRpc 自收守卫），自身头顶不出现标签。
    //   · 标签上限：同屏活跃状态玩家 ≥ 5 时按距离截断，只渲染最近
    //     SkillStateBitLimits.MaxRemotePlayersRendered（=4）个；无数据零渲染开销（无标签对象）。
    // ============================================================================================
    public sealed class TeammateStateLabelView : MonoBehaviour
    {
        private const float LabelHeight = 2.6f;       // 玩家头顶高度（世界单位，玩家高约 2m）
        // P2-4 量纲对齐：字符大小/字号照魂环年份先例（SoulRingVisual.CreateYearLabel：charSize≈0.033、fontSize=72），
        // 行高 ≈ CharacterSize × fontSize/10 ≈ 0.24m（旧值 0.015×48/10 ≈ 7cm 在 4-6m 视距读不清）；
        // 进度条宽 = 文本实测行宽 × BarWidthRatio（先例口径 1.05~1.2 取中值 1.1），下限 MinBarWidth 防零宽。
        // 最终字号/比例留端内双人幕拍图定稿（本片只做对齐 + 比例注释）。
        private const float CharacterSize = 0.033f;   // TextMesh 字符大小（对齐魂环年份先例）
        private const float LineHeight = 0.24f;       // 行高估算 = CharacterSize × fontSize/10 ≈ 0.033×7.2（多行时进度条继续下移）
        private const float BarWidthRatio = 1.1f;     // 进度条宽 = 文本实测行宽 × 1.1（先例 1.05~1.2 中值）
        private const float MinBarWidth = 0.25f;      // 进度条宽下限（空文本/极窄行防御）
        private const float BarHeight = 0.06f;        // 进度条底高 ≈ 行高 1/4
        private const float BarOffsetY = 0.16f;       // 进度条中心距文本中心的向下偏移
        private const float ReconcileInterval = 0.15f; // 内容/建删刷新闸（= HUD 0.15s 同量级）

        private static TeammateStateLabelView s_instance;

        /// <summary>当前视图实例（单例宿主；SkillStateBitRuntime.Tick 保证存在）。</summary>
        public static TeammateStateLabelView Instance { get { return s_instance; } }

        /// <summary>惰性建宿主（DontDestroyOnLoad，跨场景存活；出世界由 ResetOnExitWorld 清标签）。</summary>
        public static void EnsureHost()
        {
            if (s_instance != null) return;
            var go = new GameObject("DouluoDalu_TeammateStateHost");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<TeammateStateLabelView>();
        }

        /// <summary>出世界/重进时清掉全部标签（宿主对象保留，进新世界继续复用）。</summary>
        public static void ClearLabels()
        {
            if (s_instance != null) s_instance.ClearAll();
        }

        private sealed class LabelHandle
        {
            public int PlayerId;
            public Player Player;
            public GameObject Root;
            public TextMesh Outline;
            public TextMesh Text;
            /// <summary>txt 的 MeshRenderer（P2-4：内容刷新时读 bounds.size.x 实测行宽，条宽按比例跟随）。</summary>
            public Renderer TextRenderer;
            public GameObject BarBack;
            public Transform BarFill;
            public bool Visible;
        }

        private readonly Dictionary<int, LabelHandle> _labels = new Dictionary<int, LabelHandle>();
        private float _nextReconcileAt;

        void Awake()
        {
            s_instance = this;
        }

        void OnDestroy()
        {
            s_instance = null;
            ClearAll();
        }

        void LateUpdate()
        {
            try
            {
                if (Player.m_localPlayer == null)
                {
                    if (_labels.Count > 0) ClearAll();
                    return;
                }
                if (Time.time >= _nextReconcileAt)
                {
                    _nextReconcileAt = Time.time + ReconcileInterval;
                    Reconcile();
                }
                UpdatePositions();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("TeammateStateLabelView failed: " + e.Message);
            }
        }

        /// <summary>
        /// 0.15s 一次的对账：远端表 → 有效候选（在场 / 非本地 / 未死 / PvP 友军 / 有活跃状态位）→
        /// 距离截断（MaxRemotePlayersRendered）→ 建/刷标签；不在候选集的一律销毁。
        /// </summary>
        private void Reconcile()
        {
            Player local = Player.m_localPlayer;
            if (local == null) { ClearAll(); return; }

            var byId = new Dictionary<int, Player>();
            var players = Player.GetAllPlayers();
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p == null) continue;
                byId[p.GetInstanceID()] = p;
            }

            var candidates = new Dictionary<int, RemotePlayerCastState>();
            var distById = new Dictionary<int, float>();
            List<RemotePlayerCastState> snapshot = SkillStateBitRuntime.SnapshotTable();
            for (int i = 0; i < snapshot.Count; i++)
            {
                RemotePlayerCastState st = snapshot[i];
                Player p;
                if (!byId.TryGetValue(st.PlayerId, out p)) continue; // 退服/换区：表条目随后由活跃集清扫移除
                if (p == local || p.IsDead()) continue;               // 本地永不渲染；死亡隐藏（复活后恢复）
                if (!CoopRules.AreFriendly(p.IsPVPEnabled(), local.IsPVPEnabled())) continue; // PvP 友军过滤
                if (!st.HasVisibleStateBits) continue;                // 无活跃状态位 = 无标签
                candidates[st.PlayerId] = st;
                distById[st.PlayerId] = (p.transform.position - local.transform.position).sqrMagnitude;
            }

            List<int> nearest = SkillStateBitRules.NearestPlayers(distById, SkillStateBitLimits.MaxRemotePlayersRendered);
            var keep = new HashSet<int>();
            for (int i = 0; i < nearest.Count; i++)
            {
                int id = nearest[i];
                Player p = byId[id];
                LabelHandle h;
                if (!_labels.TryGetValue(id, out h))
                {
                    h = CreateLabel(p);
                    _labels[id] = h;
                }
                h.PlayerId = id;
                h.Visible = true;
                UpdateLabelContent(h, p, candidates[id]);
                keep.Add(id);
            }

            var remove = new List<int>();
            foreach (var kv in _labels)
            {
                if (!keep.Contains(kv.Key)) remove.Add(kv.Key);
            }
            for (int i = 0; i < remove.Count; i++)
            {
                DestroyLabel(_labels[remove[i]]);
                _labels.Remove(remove[i]);
            }
        }

        /// <summary>每帧把可见标签钉到目标玩家头顶（位置跟随；朝向由 DdRingBillboard 负责）。</summary>
        private void UpdatePositions()
        {
            foreach (var kv in _labels)
            {
                LabelHandle h = kv.Value;
                if (!h.Visible || h.Player == null)
                {
                    if (h.Root.activeSelf) h.Root.SetActive(false);
                    continue;
                }
                if (!h.Root.activeSelf) h.Root.SetActive(true);
                h.Root.transform.position = h.Player.transform.position + new Vector3(0f, LabelHeight, 0f);
            }
        }

        /// <summary>刷新文本与进度条（引导进度走 SkillStateBitRules.ExtrapolateElapsed 本地外推）。</summary>
        private void UpdateLabelContent(LabelHandle h, Player p, RemotePlayerCastState st)
        {
            h.Player = p;
            var sb = new StringBuilder(64);
            bool showBar = false;
            float progress = 0f;

            if (st.Channel != null)
            {
                string name = ResolveSkillName(st.Channel.SkillId);
                float elapsedMs = SkillStateBitRules.ExtrapolateElapsed(st.Channel.ValueMs, st.Channel.RecvAt, Time.time, st.Channel.MaxMs);
                float sec = elapsedMs / 1000f;
                float maxSec = st.Channel.MaxMs / 1000f;
                sb.Append(name).Append(' ')
                  .Append(sec.ToString("0.0", CultureInfo.InvariantCulture)).Append('/')
                  .Append(maxSec.ToString("0.0", CultureInfo.InvariantCulture)).Append('s');
                if (st.Channel.MaxMs > 0)
                {
                    progress = Mathf.Clamp01(elapsedMs / st.Channel.MaxMs);
                }
                showBar = true;
            }

            var charges = new List<RemoteChargeEntry>(st.Charges.Values);
            charges.Sort(delegate (RemoteChargeEntry a, RemoteChargeEntry b) { return a.Order.CompareTo(b.Order); });
            for (int i = 0; i < charges.Count; i++)
            {
                RemoteChargeEntry c = charges[i];
                if (!c.IsVisible) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(ResolveSkillName(c.SkillId)).Append(" ×")
                  .Append(c.Remaining.ToString(CultureInfo.InvariantCulture)).Append('/')
                  .Append(c.Max.ToString(CultureInfo.InvariantCulture));
            }

            var toggles = new List<RemoteToggleEntry>(st.Toggles.Values);
            toggles.Sort(delegate (RemoteToggleEntry a2, RemoteToggleEntry b2) { return a2.Order.CompareTo(b2.Order); });
            for (int i = 0; i < toggles.Count; i++)
            {
                RemoteToggleEntry t = toggles[i];
                if (!t.IsVisible) continue;
                if (sb.Length > 0) sb.Append('\n');
                // 开关态是二值（无进度），只报「技名 + 开」；关闭沿直接摘条目，标签随之消失
                sb.Append(ResolveSkillName(t.SkillId)).Append(" 开");
            }

            string text = sb.ToString();
            if (h.Text != null) h.Text.text = text;
            if (h.Outline != null) h.Outline.text = text;

            int lines = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') lines += 1;
            }
            // P2-4：条宽 = 文本实测行宽 × BarWidthRatio（TextMesh 赋值 text 即同步重建网格，bounds 立即可读）；
            // 多行时 bounds.size.x = 最宽行宽。新建标签首拍 root 未激活、文本为空 → bounds 为 0 → 用 MinBarWidth 下限，
            // 下一拍（0.15s）自动修正。
            float lineWidth = 0f;
            if (h.TextRenderer != null)
            {
                Bounds b = h.TextRenderer.bounds;
                lineWidth = b.size.x;
            }
            float barW = Mathf.Max(MinBarWidth, lineWidth * BarWidthRatio);
            float barY = -BarOffsetY - LineHeight * (lines - 1);
            if (h.BarBack != null) h.BarBack.SetActive(showBar);
            if (h.BarFill != null) h.BarFill.gameObject.SetActive(showBar);
            if (showBar && h.BarBack != null && h.BarFill != null)
            {
                h.BarBack.transform.localPosition = new Vector3(0f, barY, 0.004f);
                h.BarBack.transform.localScale = new Vector3(barW, BarHeight, 1f);
                float fillW = barW * Mathf.Max(0.02f, progress);
                h.BarFill.localPosition = new Vector3(-(barW - fillW) * 0.5f, barY, 0.006f);
                h.BarFill.localScale = new Vector3(fillW, BarHeight * 0.8f, 1f);
            }
        }

        /// <summary>远端查不到定义 → 固定回落「未知魂技」（L.T 单源），不猜别的技能、不抛。</summary>
        private static string ResolveSkillName(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return L.T("custom_teammate_unknown_skill");
            try
            {
                // S4（全面工坊化 · 波 0）：回查必须**含内置**（统一定义回查：用户库 → 内置库 → null），
                // 否则内置技在队友标签上恒显示「未知魂技」（规格 §4.3 / F46-3）。
                SkillDefV3 def = SkillDefinitionLookup.Find(skillId);
                if (def != null && !string.IsNullOrEmpty(def.Name)) return def.Name;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("TeammateStateLabelView 定义查询失败：" + e.Message);
            }
            return L.T("custom_teammate_unknown_skill");
        }

        private static LabelHandle CreateLabel(Player p)
        {
            var handle = new LabelHandle { PlayerId = p != null ? p.GetInstanceID() : 0, Player = p };
            var root = new GameObject("dd_teammate_state_label");
            handle.Root = root;
            root.transform.localScale = Vector3.one;
            root.AddComponent<DdRingBillboard>();

            Font font = DdUiKit.UiFont ?? DdUiKit.GetFont();

            var outlineGo = new GameObject("outline");
            outlineGo.transform.SetParent(root.transform, false);
            outlineGo.transform.localPosition = new Vector3(0f, 0f, 0.006f);
            handle.Outline = outlineGo.AddComponent<TextMesh>();
            ConfigureTextMesh(handle.Outline, new Color(0.05f, 0.05f, 0.07f, 1f), CharacterSize * 1.06f, font);

            var textGo = new GameObject("txt");
            textGo.transform.SetParent(root.transform, false);
            textGo.transform.localPosition = Vector3.zero;
            handle.Text = textGo.AddComponent<TextMesh>();
            ConfigureTextMesh(handle.Text, new Color(1f, 1f, 1f, 1f), CharacterSize, font);
            handle.TextRenderer = textGo.GetComponent<MeshRenderer>();

            handle.BarBack = CreateQuad("bar_back", new Color(0.08f, 0.08f, 0.1f, 0.62f));
            handle.BarBack.transform.SetParent(root.transform, false);
            handle.BarBack.transform.localScale = new Vector3(MinBarWidth, BarHeight, 1f); // 首拍占位宽，内容刷新时按行宽重设
            handle.BarBack.transform.localPosition = new Vector3(0f, -BarOffsetY, 0.004f);

            var fill = CreateQuad("bar_fill", new Color(0.95f, 0.92f, 0.55f, 0.95f));
            fill.transform.SetParent(root.transform, false);
            handle.BarFill = fill.transform;
            fill.transform.localScale = new Vector3(MinBarWidth, BarHeight * 0.8f, 1f);
            fill.transform.localPosition = new Vector3(0f, -BarOffsetY, 0.006f);

            root.SetActive(false);
            return handle;
        }

        private static void ConfigureTextMesh(TextMesh tm, Color color, float charSize, Font font)
        {
            tm.font = font;
            tm.fontSize = 72; // 对齐魂环年份先例（P2-4：旧值 48 配 charSize 0.015 在视距 4-6m 读不清）
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            var mr = tm.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (tm.font != null) mr.material = tm.font.material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private static GameObject CreateQuad(string name, Color color)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            var col = quad.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            var mr = quad.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material mat = ProcAssets.GetMaterial(color);
                if (mat != null)
                {
                    // 透明配方（ProcAssets 地面大盘同款，只克隆不改全局模板）：
                    // 有 _Mode（Standard 系）走完整透明模式；否则（Unlit/Color 等）只开 alphablend
                    try
                    {
                        if (mat.HasProperty("_Mode"))
                        {
                            mat.SetFloat("_Mode", 3f);
                            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                            mat.SetInt("_ZWrite", 0);
                            mat.DisableKeyword("_ALPHATEST_ON");
                            mat.EnableKeyword("_ALPHABLEND_ON");
                            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                            mat.renderQueue = 3000;
                        }
                        else
                        {
                            mat.EnableKeyword("_ALPHABLEND_ON");
                            mat.renderQueue = 3000;
                        }
                    }
                    catch (Exception e)
                    {
                        DouluoPlugin.Log.LogWarning("[Label] 标签材质透明配方失败（沿用默认）：" + e.Message);
                    }
                    mr.material = mat;
                }
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return quad;
        }

        private static void DestroyLabel(LabelHandle h)
        {
            if (h == null || h.Root == null) return;
            UnityEngine.Object.Destroy(h.Root);
        }

        private void ClearAll()
        {
            foreach (var kv in _labels)
            {
                DestroyLabel(kv.Value);
            }
            _labels.Clear();
        }
    }
}
