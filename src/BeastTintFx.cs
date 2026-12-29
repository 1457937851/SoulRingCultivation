using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DouluoDalu
{
    // 附体身体 / 附体挂件 / 真身克隆三路径统一染色收口（M4 工单 01 切片 B）：
    //  - 全部经 sharedMaterial.HasProperty 守卫后写 MPB（_SkinColor / _Color），绝不盲写；
    //  - 整文件 0 空 catch / 0 静默 catch，所有判空均用早退守卫，不给 Gate b 棘轮留缝。
    public static class BeastTintFx
    {
        private static readonly int IdSkinColor = Shader.PropertyToID("_SkinColor");
        private static readonly int IdColor = Shader.PropertyToID("_Color");

        private static readonly Dictionary<int, List<Renderer>> s_renderersByPlayer = new Dictionary<int, List<Renderer>>();
        private static readonly HashSet<string> s_loggedUnsupportedShaders = new HashSet<string>();
        // A05：当前生效的期望染色（无键 = 不在附体/真身染色态）与「换装后待补染」事件标记。
        private static readonly Dictionary<int, Color> s_desiredTintByPlayer = new Dictionary<int, Color>();
        private static readonly HashSet<int> s_pendingEnsure = new HashSet<int>();
        // Q10 染发（2026-12-17 尘拍板）：VisEquipment 实例 → 期望染色色（SetupHairRenderer Postfix 每帧 O(1) 查表），
        // 以及 pid → VisEquipment / 其实例 ID（退出附体/真身时摘登记并清发须 MPB）。
        private static readonly Dictionary<int, Color> s_visTintByInstance = new Dictionary<int, Color>();
        private static readonly Dictionary<int, VisEquipment> s_visByPlayer = new Dictionary<int, VisEquipment>();
        private static readonly Dictionary<int, int> s_visIdByPlayer = new Dictionary<int, int>();
        // 发须每帧覆盖复用的 MPB（GetPropertyBlock 写入 + SetPropertyBlock 复制，复用零每帧堆分配）。
        private static readonly MaterialPropertyBlock s_hairOverlayMpb = new MaterialPropertyBlock();
        // Q10：头发/胡须实例字段（原版 VisEquipment 私有字段，换装时销毁重建；静态缓存反射一次）。
        private static readonly FieldInfo s_hairField = typeof(VisEquipment).GetField("m_hairItemInstance", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo s_beardField = typeof(VisEquipment).GetField("m_beardItemInstance", BindingFlags.Instance | BindingFlags.NonPublic);

        private const string TrueFormPrefix = "dd_trueform_";

        // 尝试给单个 Renderer 染上 color：
        //  - rr / sharedMaterial 为空 → false；
        //  - shader 既不认 _SkinColor 也不认 _Color → 每个 shader 名只打 1 次 LogInfo（带首个可用属性提示）后返回 false；
        //  - 否则按 shader 实际支持的属性名写 MPB 并返回 true。
        public static bool TryApplyRenderer(Renderer rr, Color color)
        {
            if (rr == null || rr.sharedMaterial == null) return false;
            bool hasSkin = rr.sharedMaterial.HasProperty(IdSkinColor);
            bool hasColor = rr.sharedMaterial.HasProperty(IdColor);
            if (!hasSkin && !hasColor)
            {
                LogUnsupportedShaderOnce(rr.sharedMaterial);
                return false;
            }
            var mpb = new MaterialPropertyBlock();
            rr.GetPropertyBlock(mpb);
            if (hasSkin) mpb.SetColor(IdSkinColor, color);
            if (hasColor) mpb.SetColor(IdColor, color);
            rr.SetPropertyBlock(mpb);
            return true;
        }

        // 给整名玩家（含防具）染身体色：先清旧染色，再遍历玩家本体 SkinnedMeshRenderer。
        // 跳过 dd_trueform_ 开头的真身克隆（由 BeastMorph 单独染色，避免重复叠加）；
        // 只要支持染色且非真身克隆即登记进 s_renderersByPlayer 以供后续还原。
        public static void ApplyFor(Player player, Color color)
        {
            if (player == null) return;
            ClearFor(player);
            int pid = player.GetInstanceID();
            List<Renderer> list;
            if (!s_renderersByPlayer.TryGetValue(pid, out list))
            {
                list = new List<Renderer>();
                s_renderersByPlayer[pid] = list;
            }
            list.Clear();
            var rs = player.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                var rr = rs[i];
                if (rr == null) continue;
                if (HasTrueFormAncestor(rr)) continue;
                if (TryApplyRenderer(rr, color)) list.Add(rr);
            }
            // Q10 染发（2026-12-17 尘拍板）：发须实例可能不是 SkinnedMeshRenderer，单独按 Renderer 扫一遍纳入账本。
            int added = 0;
            AppendHairBeardRenderers(BeastMorph.GetVisEquipment(player), list, color, ref added);
            s_desiredTintByPlayer[pid] = color;
            s_pendingEnsure.Remove(pid);
            RegisterVisTint(player, pid, color);
        }

        // A05：换装后「只补未染色」的渲染器 —— 不 ClearFor、不重写已染过的 MPB（防每帧重复改材质）。
        // 已染判定 = 本玩家已染账本（s_renderersByPlayer）里是否已有该 renderer 引用；新件不在账本才写一次。
        // 返回本次新染上的 renderer 数量（0 = 没有新件，不动任何材质）。
        public static int EnsureFor(Player player, Color color)
        {
            if (player == null) return 0;
            int pid = player.GetInstanceID();
            List<Renderer> list;
            if (!s_renderersByPlayer.TryGetValue(pid, out list))
            {
                list = new List<Renderer>();
                s_renderersByPlayer[pid] = list;
            }
            // 紧凑化：丢弃 Unity 已销毁的旧引用（换装/脱装后的旧件），账本只清理不膨胀。
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
            }
            int added = 0;
            var rs = player.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                var rr = rs[i];
                if (rr == null) continue;
                if (HasTrueFormAncestor(rr)) continue;
                bool alreadyTinted = ContainsRenderer(list, rr);
                if (!BeastTintRules.NeedsEnsureTint(alreadyTinted)) continue;
                if (TryApplyRenderer(rr, color))
                {
                    list.Add(rr);
                    added++;
                }
            }
            // Q10 染发：换发型/胡须（AttachItem 新建实例）后新发须 renderer 同样纳入补染账本。
            AppendHairBeardRenderers(BeastMorph.GetVisEquipment(player), list, color, ref added);
            s_desiredTintByPlayer[pid] = color;
            s_pendingEnsure.Remove(pid);
            RegisterVisTint(player, pid, color);
            return added;
        }

        // A05 换装事件入口（VisEquipment.AttachArmor / AttachItem 的 Harmony Postfix 调用）：
        // 只记 O(1) 待补染标记，不在这里遍历 renderer、不写材质。
        public static void NotifyEquipmentChanged(VisEquipment vis)
        {
            if (vis == null) return;
            Player p = vis.GetComponentInParent<Player>();
            if (p == null) return;
            int pid = p.GetInstanceID();
            if (!s_desiredTintByPlayer.ContainsKey(pid)) return;
            s_pendingEnsure.Add(pid);
        }

        // A05 待补染标记消费口：本地 BeastForm.Tick 每帧 / 远端 TickVisualMirror 4Hz 拍子调用。
        // 无标记或形态未激活 ⇒ 立即 return（不做任何遍历/分配）；有标记才扫一次并只补新件。
        public static int DrainPendingFor(Player player, bool tintModeActive)
        {
            if (player == null) return 0;
            int pid = player.GetInstanceID();
            bool hasPending = s_pendingEnsure.Contains(pid);
            if (!BeastTintRules.ShouldDrainPending(hasPending, tintModeActive))
            {
                if (hasPending) s_pendingEnsure.Remove(pid);
                return 0;
            }
            s_pendingEnsure.Remove(pid);
            Color color;
            if (!s_desiredTintByPlayer.TryGetValue(pid, out color)) return 0;
            return EnsureFor(player, color);
        }

        // Q10 染发（2026-12-17 尘拍板）：原版 VisEquipment.SetupHairRenderer 每帧把头发/胡须的 MPB 用发色写回去，
        // 其 Postfix 每帧调本函数补写兽色。O(1) 早退：该 VisEquipment 不在染色态（无激活期望色）立即 return，
        // 原版发色分毫不动；在染色态才写 MPB（每帧两次 SetColor，无堆分配）。
        public static void OverlayHairTint(VisEquipment vis, Renderer rr)
        {
            if (vis == null || rr == null) return;
            Color color;
            bool hasActiveTint = s_visTintByInstance.TryGetValue(vis.GetInstanceID(), out color);
            if (!BeastTintRules.ShouldApplyHairTint(hasActiveTint)) return;
            ApplyHairOverride(rr, color);
        }

        // 把期望染色写进头发/胡须 renderer 的 MPB（复用静态 MPB 零分配；只写材质确实支持的属性，不盲写；
        // 不调 LogUnsupportedShaderOnce —— 每帧路径不打日志）。属性口径与 TryApplyRenderer 一致。
        private static void ApplyHairOverride(Renderer rr, Color color)
        {
            Material shared = rr.sharedMaterial;
            if (shared == null) return;
            bool hasSkin = shared.HasProperty(IdSkinColor);
            bool hasColor = shared.HasProperty(IdColor);
            if (!hasSkin && !hasColor) return;
            s_hairOverlayMpb.Clear();
            rr.GetPropertyBlock(s_hairOverlayMpb);
            if (hasSkin) s_hairOverlayMpb.SetColor(IdSkinColor, color);
            if (hasColor) s_hairOverlayMpb.SetColor(IdColor, color);
            rr.SetPropertyBlock(s_hairOverlayMpb);
        }

        // Q10：登记「该玩家的 VisEquipment 当前处于染色态」——SetupHairRenderer Postfix 的 O(1) 查表源。
        private static void RegisterVisTint(Player player, int pid, Color color)
        {
            VisEquipment vis = BeastMorph.GetVisEquipment(player);
            if (vis == null) return;
            int visId = vis.GetInstanceID();
            s_visByPlayer[pid] = vis;
            s_visIdByPlayer[pid] = visId;
            s_visTintByInstance[visId] = color;
        }

        public static void ClearFor(Player player)
        {
            if (player == null) return;
            ClearForId(player.GetInstanceID());
        }

        public static void ClearForId(int pid)
        {
            List<Renderer> list;
            if (s_renderersByPlayer.TryGetValue(pid, out list))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) list[i].SetPropertyBlock(null);
                }
                s_renderersByPlayer.Remove(pid);
            }
            // Q10 染发：退出附体/真身恢复原版发色 —— 摘掉该玩家 VisEquipment 的染色登记（SetupHairRenderer Postfix
            // 随即早退，下一帧原版写回原发色）并立即清掉头发/胡须实例上的 MPB（覆盖不在 SkinnedMeshRenderer 账本里的发须网格）。
            int visId;
            if (s_visIdByPlayer.TryGetValue(pid, out visId))
            {
                s_visTintByInstance.Remove(visId);
                s_visIdByPlayer.Remove(pid);
            }
            VisEquipment vis;
            if (s_visByPlayer.TryGetValue(pid, out vis))
            {
                s_visByPlayer.Remove(pid);
                if (vis != null) ClearHairBeardRenderers(vis);
            }
            s_desiredTintByPlayer.Remove(pid);
            s_pendingEnsure.Remove(pid);
        }

        public static void ClearAll()
        {
            foreach (var kv in s_renderersByPlayer)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (kv.Value[i] != null) kv.Value[i].SetPropertyBlock(null);
                }
                kv.Value.Clear();
            }
            s_renderersByPlayer.Clear();
            s_loggedUnsupportedShaders.Clear();
            s_desiredTintByPlayer.Clear();
            s_pendingEnsure.Clear();
            s_visTintByInstance.Clear();
            s_visByPlayer.Clear();
            s_visIdByPlayer.Clear();
        }

        // 探针（供后续 dd_zdocheck 调用）：检测玩家本体首个有材质的网格是否支持 _SkinColor / _Color。
        // 排除 dd_trueform_ 真身克隆与 DdMorphPart 挂件。
        public static void ProbeBodyTintProperties(Player player, out bool hasSkinColor, out bool hasColor)
        {
            hasSkinColor = false;
            hasColor = false;
            if (player == null) return;
            var rs = player.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                var rr = rs[i];
                if (rr == null || rr.sharedMaterial == null) continue;
                if (HasTrueFormAncestor(rr)) continue;
                if (rr.GetComponentInParent<DdMorphPart>(true) != null) continue;
                hasSkinColor = rr.sharedMaterial.HasProperty(IdSkinColor);
                hasColor = rr.sharedMaterial.HasProperty(IdColor);
                return;
            }
        }

        // 判断 Renderer 是否挂在 dd_trueform_ 真身克隆下（克隆根节点名为 dd_trueform_<prefab>，
        // 其子网格本身沿用原 prefab 名，故沿父链向上查，而不是只看网格自身名字）。
        private static bool HasTrueFormAncestor(Renderer rr)
        {
            Transform t = rr != null ? rr.transform : null;
            while (t != null)
            {
                if (t.name.StartsWith(TrueFormPrefix, StringComparison.Ordinal)) return true;
                t = t.parent;
            }
            return false;
        }

        // Q10：读取原版头发/胡须实例根节点（换装时原版会销毁重建，所以每次扫描现读）。
        private static void ReadHairBeardRoots(VisEquipment vis, out Transform hair, out Transform beard)
        {
            hair = null;
            beard = null;
            if (vis == null) return;
            if (s_hairField != null)
            {
                GameObject hairGo = s_hairField.GetValue(vis) as GameObject;
                if (hairGo != null) hair = hairGo.transform;
            }
            if (s_beardField != null)
            {
                GameObject beardGo = s_beardField.GetValue(vis) as GameObject;
                if (beardGo != null) beard = beardGo.transform;
            }
        }

        // Q10 染发：把头发/胡须实例子树下的全部 Renderer 纳入补染账本（未在账本且染色成功才登记）。
        private static void AppendHairBeardRenderers(VisEquipment vis, List<Renderer> list, Color color, ref int added)
        {
            Transform hair, beard;
            ReadHairBeardRoots(vis, out hair, out beard);
            AppendRenderersUnder(hair, list, color, ref added);
            AppendRenderersUnder(beard, list, color, ref added);
        }

        private static void AppendRenderersUnder(Transform root, List<Renderer> list, Color color, ref int added)
        {
            if (root == null) return;
            var rs = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                var rr = rs[i];
                if (rr == null) continue;
                if (!BeastTintRules.NeedsEnsureTint(ContainsRenderer(list, rr))) continue;
                if (TryApplyRenderer(rr, color))
                {
                    list.Add(rr);
                    added++;
                }
            }
        }

        // Q10 染发：退出附体/真身时清掉头发/胡须全部 Renderer 的 MPB，恢复原版发色。
        private static void ClearHairBeardRenderers(VisEquipment vis)
        {
            Transform hair, beard;
            ReadHairBeardRoots(vis, out hair, out beard);
            ClearRenderersUnder(hair);
            ClearRenderersUnder(beard);
        }

        private static void ClearRenderersUnder(Transform root)
        {
            if (root == null) return;
            var rs = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] != null) rs[i].SetPropertyBlock(null);
            }
        }

        private static bool ContainsRenderer(List<Renderer> list, Renderer rr)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], rr)) return true;
            }
            return false;
        }

        private static void LogUnsupportedShaderOnce(Material mat)
        {
            Shader sh = mat != null ? mat.shader : null;
            string shaderName = sh != null ? sh.name : "";
            if (string.IsNullOrEmpty(shaderName)) shaderName = "(unnamed)";
            if (!s_loggedUnsupportedShaders.Add(shaderName)) return;
            string hint = FirstShaderPropertyName(mat);
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Tint] shader '" + shaderName
                    + "' 不认 _SkinColor/_Color，该网格染色跳过；shader 首个可用属性: "
                    + (string.IsNullOrEmpty(hint) ? "(无)" : hint));
            }
        }

        private static string FirstShaderPropertyName(Material mat)
        {
            Shader sh = mat != null ? mat.shader : null;
            if (sh == null) return "";
            int n = sh.GetPropertyCount();
            if (n <= 0) return "";
            for (int i = 0; i < n; i++)
            {
                string name = sh.GetPropertyName(i);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            return "";
        }
    }
}
