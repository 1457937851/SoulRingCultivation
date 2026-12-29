using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 变形挂件标记：隐藏/恢复玩家外观时用来识别自己生成的部件
    public class DdMorphPart : MonoBehaviour { }

    // 兽武魂变形（参考 RacesOfValheim 的做法）：
    //  - 开武魂（U）：局部变形 —— 只改身体局部（爪/耳 + 肤色 + 小幅体型）
    //  - 武魂真身（Y，7 环）：大规模变形 —— 直接用对应生物的 Visual 替换玩家外观（狼/熊/巨魔…）
    public static class BeastMorph
    {
        private static readonly Dictionary<int, List<GameObject>> s_parts = new Dictionary<int, List<GameObject>>();
        private static readonly Dictionary<int, GameObject> s_trueForms = new Dictionary<int, GameObject>();
        private static readonly Dictionary<int, Scale3> s_trueFormWorldScale = new Dictionary<int, Scale3>();
        // m18 真身相机抬高：每玩家真身克隆体的**世界高度**（米，= 包围盒高 h × 真身系数 k）。
        // 与 s_trueFormWorldScale **同生命周期、同 4 个清理点**（PurgeRemote / ClearAllRemote / ResetAll /
        // ClearTrueForm，源码锁逐方法对齐 Remove/Clear 次数）；相机补丁只读它，零原版相机字段写入。
        private static readonly Dictionary<int, float> s_trueFormWorldHeight = new Dictionary<int, float>();
        private static readonly Dictionary<int, List<Renderer>> s_hidden = new Dictionary<int, List<Renderer>>();
        private static readonly Dictionary<int, string> s_remoteSignature = new Dictionary<int, string>();
        // 远端玩家原版根缩放基线（首次见到时采样，ClearOnly 时据此恢复，绝不让队友残留放大体型）
        private static readonly Dictionary<int, Scale3> s_remoteOriginScale = new Dictionary<int, Scale3>();
        // 每玩家最后应用的 form_kit（ClearPartial 时移除；供 dd_beastform 探针输出）
        private static readonly Dictionary<int, string> s_activeKitByPlayer = new Dictionary<int, string>();
        // 实机挂载登记（Standards N3）：仅当部件真实挂出（Attach 成功入 s_parts）时按玩家登记挂点标签，
        // 供 dd_beastform 探针输出真实挂载摘要；绝不读静态 kit 规格推算，防「规格有、实挂无」的虚假绿。
        private static readonly Dictionary<int, List<string>> s_actualMountsByPlayer = new Dictionary<int, List<string>>();
        // 挂点缺失告警去重：同玩家同 kit 同挂点只打一次，防远程重放刷屏
        private static readonly HashSet<string> s_warnedMountKeys = new HashSet<string>();
        // 口部锚点回落告警去重（按克隆体 instanceID）：同一个真身克隆体只提醒一次，防每次吐息刷屏
        private static readonly HashSet<int> s_warnedMouthFallback = new HashSet<int>();

        public static bool HasAnyActive
        {
            get { return s_trueForms.Count > 0 || s_parts.Count > 0 || s_hidden.Count > 0; }
        }

        public static bool TrueActive
        {
            get
            {
                var p = Player.m_localPlayer;
                if (p == null) return false;
                GameObject go;
                return s_trueForms.TryGetValue(p.GetInstanceID(), out go) && go != null;
            }
        }

        private static List<GameObject> PartsOf(Player p)
        {
            int id = p != null ? p.GetInstanceID() : 0;
            List<GameObject> list;
            if (!s_parts.TryGetValue(id, out list))
            {
                list = new List<GameObject>();
                s_parts[id] = list;
            }
            return list;
        }

        // ---------- 工具 ----------

        // 权威挂点解析（M4 工单 02 整改 R1）：
        //  - Head 优先找 Head 骨骼本身（贴合头骨），装备头盔槽次之（须处于激活层级）；
        //  - LeftHand/RightHand 继续优先 VisEquipment 装备槽（Alive 才用），回退 LeftHand/RightHand 骨骼；
        //  - Back/Spine 优先按名字优先级找胸背骨 Chest → Spine1 → Spine2 → Spine（绝不首选腰后斜挂武器用的
        //    VisEquipment.m_backTool，实机 Back 挂腰错位根因），名字全部落空时按世界高度锚定胸背骨兑底；
        //  - Hips 优先 Hips → Pelvis，落空时按世界高度锚定髋骨兑底。
        //  - 全部候补落空时打一次告警（含 soulId / kit / 挂点名），绝不静默丢件。
        private static readonly string[] s_headBoneNames = new string[] { "Head" };
        private static readonly string[] s_spineBoneNames = new string[] { "Chest", "Spine1", "Spine2", "Spine" };
        private static readonly string[] s_hipsBoneNames = new string[] { "Hips", "Pelvis" };
        private static readonly string[] s_leftHandBoneNames = new string[] { "LeftHand_Attach", "LeftHand" };
        private static readonly string[] s_rightHandBoneNames = new string[] { "RightHand_Attach", "RightHand" };

        private static Transform ResolveMount(Player p, KitMountPoint mount, string soulId, string kit)
        {
            if (p == null) return null;
            Transform result = null;
            var vis = GetVisEquipment(p);
            switch (mount)
            {
                case KitMountPoint.Head:
                    result = BoneByPriority(p, s_headBoneNames);
                    if (result == null) result = Alive(vis != null ? vis.m_helmet : null);
                    if (result == null) result = FindBone(p, "Head");
                    break;
                case KitMountPoint.LeftHand:
                    result = Alive(vis != null ? vis.m_leftHand : null);
                    if (result == null) result = BoneByPriority(p, s_leftHandBoneNames);
                    if (result == null) result = FindBone(p, "LeftHand");
                    break;
                case KitMountPoint.RightHand:
                    result = Alive(vis != null ? vis.m_rightHand : null);
                    if (result == null) result = BoneByPriority(p, s_rightHandBoneNames);
                    if (result == null) result = FindBone(p, "RightHand");
                    break;
                case KitMountPoint.Back:
                    result = BoneByPriority(p, s_spineBoneNames);
                    if (result == null) result = BoneByHeightAnchor(p, p.transform.position.y + 0.72f * 1.85f);
                    if (result == null) result = FindBone(p, "Spine");
                    if (result == null) result = FindBone(p, "Chest");
                    break;
                case KitMountPoint.Hips:
                    result = BoneByPriority(p, s_hipsBoneNames);
                    if (result == null) result = BoneByHeightAnchor(p, p.transform.position.y + 0.50f * 1.85f);
                    if (result == null) result = FindBone(p, "Hips");
                    break;
                case KitMountPoint.Spine:
                    result = BoneByPriority(p, s_spineBoneNames);
                    if (result == null) result = BoneByHeightAnchor(p, p.transform.position.y + 0.72f * 1.85f);
                    if (result == null) result = FindBone(p, "Spine");
                    if (result == null) result = FindBone(p, "Chest");
                    break;
                default:
                    return null;
            }
            if (result == null)
            {
                string key = p.GetInstanceID() + ":" + (kit ?? "") + ":" + mount.ToString();
                if (s_warnedMountKeys.Add(key))
                {
                    DouluoPlugin.Log.LogWarning("[Morph] 挂点解析失败，部件将缺失 soulId=" + (soulId ?? "")
                        + " kit=" + (kit ?? "") + " mount=" + mount.ToString());
                }
            }
            return result;
        }

        // 只接受仍处于激活层级的挂点（被 SetActive(false) 的装备槽不可用）
        private static Transform Alive(Transform t)
        {
            if (t == null || t.gameObject == null || !t.gameObject.activeInHierarchy) return null;
            return t;
        }

        // 挂点解析单一入口（WeaponGlowFx 的光膜渲染器收集同用此入口，避免第二份 VisEquipment 查找逻辑）：
        // 先取玩家根上的 VisEquipment，拿不到再扫子级（跳过真身克隆与自建挂件）。
        public static VisEquipment GetVisEquipment(Player p)
        {
            if (p == null) return null;
            VisEquipment own = p.GetComponent<VisEquipment>();
            if (own != null) return own;
            var all = p.GetComponentsInChildren<VisEquipment>(true);
            for (int i = 0; i < all.Length; i++)
            {
                var v = all[i];
                if (v == null) continue;
                if (HasTrueFormAncestor(v.transform)) continue;
                if (v.GetComponentInParent<DdMorphPart>(true) != null) continue;
                return v;
            }
            return null;
        }

        // 按优先级名字顺序在身体 SkinnedMeshRenderer.bones 中匹配骨骼（不区分大小写精准全名）：
        // 外层先循环候选名、内层才遍历 bones，确保「bones[] 数组里排前面的 Spine」绝不会抢走
        // 优先级更高的 Chest/Spine1/Spine2。排除真身克隆与自建挂件。
        private static Transform BoneByPriority(Player p, string[] priorityNames)
        {
            if (p == null || priorityNames == null || priorityNames.Length == 0) return null;
            var smrs = p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int n = 0; n < priorityNames.Length; n++)
            {
                string want = priorityNames[n];
                if (string.IsNullOrEmpty(want)) continue;
                for (int i = 0; i < smrs.Length; i++)
                {
                    var smr = smrs[i];
                    if (smr == null || smr.bones == null) continue;
                    if (HasTrueFormAncestor(smr.transform)) continue;
                    if (smr.GetComponentInParent<DdMorphPart>(true) != null) continue;
                    var bones = smr.bones;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        var bone = bones[b];
                        if (bone == null) continue;
                        if (string.Equals(bone.name, want, StringComparison.OrdinalIgnoreCase)) return bone;
                    }
                }
            }
            return null;
        }

        // 高度锚定兑底：名字匹配全部落空时，从身体 SkinnedMeshRenderer.bones 中挑选世界 Y 高度
        // 最接近 targetY 且靠近中线（|x| 最小）的骨骼（胸背/髋骨），绝不静默挂到无关骨头。
        private static Transform BoneByHeightAnchor(Player p, float targetY)
        {
            if (p == null || float.IsNaN(targetY) || float.IsInfinity(targetY)) return null;
            var smrs = p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Transform best = null;
            float bestDy = float.MaxValue;
            float bestAx = float.MaxValue;
            for (int i = 0; i < smrs.Length; i++)
            {
                var smr = smrs[i];
                if (smr == null || smr.bones == null) continue;
                if (HasTrueFormAncestor(smr.transform)) continue;
                if (smr.GetComponentInParent<DdMorphPart>(true) != null) continue;
                var bones = smr.bones;
                for (int b = 0; b < bones.Length; b++)
                {
                    var bone = bones[b];
                    if (bone == null) continue;
                    Vector3 pos = bone.position;
                    float dy = Mathf.Abs(pos.y - targetY);
                    float ax = Mathf.Abs(pos.x);
                    if (dy < bestDy - 1e-4f || (Mathf.Abs(dy - bestDy) <= 1e-4f && ax < bestAx))
                    {
                        bestDy = dy;
                        bestAx = ax;
                        best = bone;
                    }
                }
            }
            return best;
        }

        private static bool HasTrueFormAncestor(Transform t)
        {
            while (t != null)
            {
                if (t.name.StartsWith("dd_trueform_", StringComparison.Ordinal)) return true;
                t = t.parent;
            }
            return false;
        }

        private static Transform FindBone(Player p, string name)
        {
            if (p == null || string.IsNullOrEmpty(name)) return null;
            Transform vis = p.transform.Find("Visual");
            if (vis == null) return null;
            var trs = vis.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < trs.Length; i++)
                if (trs[i] != null && trs[i].name == name) return trs[i];
            return null;
        }

        // 注意：玩家骨骼（Head/Hips）的世界缩放约 ×100，手部挂点约 ×1，
        // 所以这里统一按「父级 lossyScale」换算，保证挂件在任何骨头上都是真实尺寸。
        // 材质：直接用 Unity 原始网格自带的材质复制一份再染色（不依赖 Shader.Find，Valheim 里 Standard 可能被剥离）
        // 用一个原版生物材质当底（Standard 在 Valheim 里被剥离，直接用会变成洋红）
        private static Material s_baseMat;

        private static Material BaseMat()
        {
            if (s_baseMat != null) return s_baseMat;
            try
            {
                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Wolf") : null;
                if (prefab != null)
                {
                    var vis = prefab.transform.Find("Visual");
                    if (vis != null)
                    {
                        var smr = vis.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                        for (int i = 0; i < smr.Length && s_baseMat == null; i++)
                            if (smr[i] != null && smr[i].sharedMaterial != null) s_baseMat = smr[i].sharedMaterial;
                    }
                }
                if (s_baseMat == null && ObjectDB.instance != null)
                {
                    var amber = ObjectDB.instance.GetItemPrefab("Amber");
                    if (amber != null)
                    {
                        var rr0 = amber.GetComponentInChildren<Renderer>();
                        if (rr0 != null) s_baseMat = rr0.sharedMaterial;
                    }
                }
                if (s_baseMat != null)
                    DouluoPlugin.Log.LogInfo("[Morph] base material shader=" + (s_baseMat.shader != null ? s_baseMat.shader.name : "null"));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Morph] base material lookup failed: " + e.Message); }
            return s_baseMat;
        }

        // 统一挂载（M4 工单 02 整改 R1）：
        //  - 位置/旋转一律视为「挂载瞬间以 player 朝向为基准」的世界米制偏移与世界欧拉角；
        //  - 先按挂点 lossyScale 反除写入 local，再做一次实测 lossyScale 二次校正，抵消旋转父缩放
        //    的轻微切变，使各轴实际世界尺度精准等于 sizeMeters；
        //  - 自检守卫：挂点位置与期望世界目标平方距离 > 1e-6 时打 LogWarning，绝不静默漂移。
        private static GameObject Attach(Player owner, Transform parent, GameObject go, Vector3 offsetMeters, Vector3 eulerDeg, Vector3 sizeMeters, string mountTag)
        {
            Quaternion playerFrame = owner != null ? owner.transform.rotation : Quaternion.identity;
            Vector3 worldTarget = parent.position + playerFrame * offsetMeters;

            go.transform.SetParent(parent, false);
            go.transform.localPosition = parent.InverseTransformPoint(worldTarget);
            go.transform.localRotation = Quaternion.Inverse(parent.rotation) * (playerFrame * Quaternion.Euler(eulerDeg));

            Vector3 ls = parent.lossyScale;
            go.transform.localScale = new Vector3(
                sizeMeters.x / Mathf.Max(0.001f, Mathf.Abs(ls.x)),
                sizeMeters.y / Mathf.Max(0.001f, Mathf.Abs(ls.y)),
                sizeMeters.z / Mathf.Max(0.001f, Mathf.Abs(ls.z)));

            // 实测二次校正：消除旋转父缩放切变带来的 lossyScale 偏差，使世界尺度精准等于 sizeMeters
            Vector3 got = go.transform.lossyScale;
            Vector3 cur = go.transform.localScale;
            go.transform.localScale = new Vector3(
                cur.x * sizeMeters.x / Mathf.Max(0.001f, Mathf.Abs(got.x)),
                cur.y * sizeMeters.y / Mathf.Max(0.001f, Mathf.Abs(got.y)),
                cur.z * sizeMeters.z / Mathf.Max(0.001f, Mathf.Abs(got.z)));

            // 自检守卫：位置必须落在期望世界目标点（1mm² 容差），漂移即告警
            float driftSq = (go.transform.position - worldTarget).sqrMagnitude;
            if (driftSq > 1e-6f)
            {
                DouluoPlugin.Log.LogWarning("[Morph] Attach 自检漂移 driftSq=" + driftSq.ToString("0.000000")
                    + " part=" + go.name + " parent=" + parent.name);
            }

            go.AddComponent<DdMorphPart>();
            PartsOf(owner).Add(go);
            RegisterActualMount(owner, mountTag);
            return go;
        }

        // 实挂登记：Attach 成功入 s_parts 后才登记挂点标签（按首次挂出顺序去重）
        private static void RegisterActualMount(Player owner, string mountTag)
        {
            if (owner == null || string.IsNullOrEmpty(mountTag)) return;
            int pid = owner.GetInstanceID();
            List<string> list;
            if (!s_actualMountsByPlayer.TryGetValue(pid, out list))
            {
                list = new List<string>();
                s_actualMountsByPlayer[pid] = list;
            }
            if (!list.Contains(mountTag)) list.Add(mountTag);
        }

        private static GameObject Part(Player owner, Transform parent, string name, PrimitiveType type, Vector3 worldOffset, Vector3 euler, Vector3 worldSize, Color color, string mountTag, bool handLocal)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            Tint(go.GetComponent<Renderer>(), color);
            return handLocal
                ? AttachHandLocal(owner, parent, go, worldOffset, euler, worldSize, mountTag)
                : Attach(owner, parent, go, worldOffset, euler, worldSize, mountTag);
        }

        // FormMeshes 各网格的原生单位外径（「世界米」规格反除基准，M4 工单 02 整改 R2）：
        // FormKitCatalog 的 ScaleX/Y/Z 全部是世界米口径，宿主在此反除原生尺寸得到实际 localScale，
        // 保证「狼尾 0.06m 粗 × 0.28m 长、獠牙 0.05m 粗 × 0.15m 长」等规格落地即所见。
        private static readonly Vector3 s_nativeAntler = new Vector3(0.31f, 1f, 0.35f);
        private static readonly Vector3 s_nativeWing = new Vector3(1f, 0.60f, 0.10f);
        private static readonly Vector3 s_nativeFin = new Vector3(0.06f, 1f, 0.30f);
        private static readonly Vector3 s_nativeHorn = new Vector3(0.15f, 1f, 0.15f);
        private static readonly Vector3 s_nativeCrystal = new Vector3(0.26f, 1f, 0.22f);
        private static readonly Vector3 s_nativeTailSeg = new Vector3(0.20f, 1f, 0.20f);
        private static readonly Vector3 s_nativeTorus = new Vector3(2f, 2f, 2f);

        // 程序化网格部件（与图元 Part 同一条反缩放/登记/标记链路）：
        // sizeMeters 是「世界米」口径，按网格原生单位外径 nativeMeters 反除后挂载。
        private static GameObject MeshPart(Player owner, Transform parent, string name, Mesh mesh, Vector3 nativeMeters, Vector3 worldOffset, Vector3 euler, Vector3 sizeMeters, Color color, string mountTag, bool handLocal)
        {
            var go = new GameObject(name);
            var mf = go.AddComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = mesh;
            Tint(go.AddComponent<MeshRenderer>(), color);
            Vector3 scale = new Vector3(
                sizeMeters.x / Mathf.Max(0.001f, nativeMeters.x),
                sizeMeters.y / Mathf.Max(0.001f, nativeMeters.y),
                sizeMeters.z / Mathf.Max(0.001f, nativeMeters.z));
            return handLocal
                ? AttachHandLocal(owner, parent, go, worldOffset, euler, scale, mountTag)
                : Attach(owner, parent, go, worldOffset, euler, scale, mountTag);
        }

        // 手部挂件专用（手掌骨骼局部朝向挂载，M4 工单 02 整改 R2）：
        //  - 手部挂点（m_leftHand/m_rightHand 武器握持槽或 LeftHand/RightHand 骨骼）本地坐标系本就是
        //    武器握持朝向：爪子/拳刺直接按手掌局部坐标向前伸直、随手腕转动；
        //  - 若走玩家根四元数 Attach，手腕一转爪子就会脱离掌心朝向，故此处绝不复用根四元数对齐；
        //  - 位置/尺寸仍按挂点 lossyScale 反除，保证「世界米」口径不变。
        private static GameObject AttachHandLocal(Player owner, Transform hand, GameObject go, Vector3 offsetMeters, Vector3 eulerDeg, Vector3 sizeMeters, string mountTag)
        {
            go.transform.SetParent(hand, false);
            Vector3 ls = hand.lossyScale;
            float sx = Mathf.Max(0.001f, Mathf.Abs(ls.x));
            float sy = Mathf.Max(0.001f, Mathf.Abs(ls.y));
            float sz = Mathf.Max(0.001f, Mathf.Abs(ls.z));
            go.transform.localPosition = new Vector3(offsetMeters.x / sx, offsetMeters.y / sy, offsetMeters.z / sz);
            go.transform.localRotation = Quaternion.Euler(eulerDeg);
            go.transform.localScale = new Vector3(sizeMeters.x / sx, sizeMeters.y / sy, sizeMeters.z / sz);
            go.AddComponent<DdMorphPart>();
            PartsOf(owner).Add(go);
            RegisterActualMount(owner, mountTag);
            return go;
        }

        // 染色收口（M4 工单 02 整改 R1）：直接走 FormPartMaterial 三级防黑共享材质（按颜色键常驻缓存），
        // 部件全部引用 sharedMaterial，不逐部件 new Material，且剥除毛皮脏纹理 + 恒定微发光，不再黑化发脏。
        private static void Tint(Renderer r, Color c)
        {
            if (r == null) return;
            var mat = FormPartMaterial.Get(BaseMat(), c);
            if (mat != null) r.sharedMaterial = mat;
        }

        // 次级摆动（M4 工单 02 整改 R1）：基于挂载瞬间 localRotation 的四元数基准，
        // 每帧 `baseLocalRot * AngleAxis(angle, axis)` 绕自身轴叠加，绝不覆盖 Attach 写入的挂载姿态
        // （旧版直接覆写 localEulerAngles 会吃掉四元数旋转，且欧拉角缠绕/万向锁易错位）。
        private sealed class DdMorphSway : MonoBehaviour
        {
            private Quaternion m_baseLocalRot = Quaternion.identity;
            private float m_ampDeg;
            private float m_freq;
            private int m_axis;

            public void Init(float ampDeg, float freq, int axis)
            {
                m_ampDeg = Mathf.Max(0f, ampDeg);
                m_freq = Mathf.Max(0f, freq);
                m_axis = axis >= 1 && axis <= 3 ? axis : 0;
                if (m_axis > 0) m_baseLocalRot = transform.localRotation;
            }

            private void Update()
            {
                if (m_axis <= 0 || m_ampDeg <= 0.0001f || m_freq <= 0.0001f) return;
                Vector3 axis;
                if (m_axis == 1) axis = Vector3.right;        // X 俯仰（扑翼/点头）
                else if (m_axis == 2) axis = Vector3.up;      // Y 左右摇摆（摆尾）
                else axis = Vector3.forward;                  // Z 滚转
                float phase = Time.time * m_freq * Mathf.PI * 2f;
                transform.localRotation = m_baseLocalRot * Quaternion.AngleAxis(m_ampDeg * Mathf.Sin(phase), axis);
            }
        }

        // 按 KitShape 把纯数据规格落成 Unity 图元或 FormMeshes 程序化网格，并挂次级摆动（M4 工单 02 整改 R2）：
        //  - ScaleX/Y/Z 全部是「世界米」口径：图元按各自原生尺寸折算（胶囊高 2.0 → sy×0.5、圆环径 2.0 → ÷2），
        //    FormMeshes 网格按 s_native* 原生单位外径反除；
        //  - Head/Back/Hips/Spine 部件走玩家根四元数空间对齐挂载（Attach）；
        //  - LeftHand/RightHand 部件走手掌骨骼局部朝向（AttachHandLocal），爪子/拳刺绝不脱离手腕朝向；
        //  - 旧 KitShape.ConeSector/SpikeCluster/LanceTip/Beam 已随枚举清理永久退场。
        private static GameObject BuildKitPart(Player owner, Transform mount, KitPartSpec spec, Color tint, string kit)
        {
            Vector3 off = new Vector3(spec.OffsetX, spec.OffsetY, spec.OffsetZ);
            Vector3 eul = new Vector3(spec.RotX, spec.RotY, spec.RotZ);
            Vector3 size = new Vector3(spec.ScaleX, spec.ScaleY, spec.ScaleZ);
            Color partColor = tint * Mathf.Max(0.01f, spec.BrightnessMult);
            string mountTag = MountTag(spec.Mount);
            bool handLocal = spec.Mount == KitMountPoint.LeftHand || spec.Mount == KitMountPoint.RightHand;

            GameObject go;
            switch (spec.Shape)
            {
                case KitShape.Capsule:
                    // Unity 原生胶囊高 2.0（localScale.y 与高度是 2 倍关系）：高度 ×0.5 才与规格米数一致
                    go = Part(owner, mount, spec.PartName, PrimitiveType.Capsule, off, eul, new Vector3(size.x, size.y * 0.5f, size.z), partColor, mountTag, handLocal);
                    break;
                case KitShape.Sphere:
                    go = Part(owner, mount, spec.PartName, PrimitiveType.Sphere, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Cube:
                    go = Part(owner, mount, spec.PartName, PrimitiveType.Cube, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Torus:
                    // 原生圆环直径 ~2.0（major 半径 1.0）：÷2 才与规格米数一致
                    go = MeshPart(owner, mount, spec.PartName, ProcAssets.GetOrCreateUnitTorusMesh(), s_nativeTorus, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Antler:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.Antler(), s_nativeAntler, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Wing:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.Wing(), s_nativeWing, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Fin:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.Fin(), s_nativeFin, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Horn:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.Horn(), s_nativeHorn, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.Crystal:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.Crystal(), s_nativeCrystal, off, eul, size, partColor, mountTag, handLocal);
                    break;
                case KitShape.TailSeg:
                    go = MeshPart(owner, mount, spec.PartName, FormMeshes.TailSeg(), s_nativeTailSeg, off, eul, size, partColor, mountTag, handLocal);
                    break;
                default:
                    DouluoPlugin.Log.LogWarning("[Morph] 未知部件图元 kit=" + (kit ?? "") + " part=" + spec.PartName + " shape=" + spec.Shape);
                    return null;
            }
            if (go != null && spec.SwayAmpDeg > 0f && spec.SwayFreq > 0f)
            {
                var sway = go.AddComponent<DdMorphSway>();
                sway.Init(spec.SwayAmpDeg, spec.SwayFreq, spec.SwayAxis);
            }
            return go;
        }

        // ---------- 局部变形 ----------

        public static void ApplyPartial(Player p, SoulState soul)
        {
            // 兽武魂（beast）与 Boss 武魂（boss）共用同一套局部变形，禁止再按单一分类硬拒
            if (p == null || soul == null || !BeastFormRules.IsBeastLike(soul.SoulCategory))
            {
                ClearPartial(p);
                return;
            }
            ApplyPartialById(p, soul.SoulId);
        }

        public static void ApplyPartialById(Player p, string soulId)
        {
            ApplyPartialById(p, soulId, null);
        }

        public static void ApplyPartialById(Player p, string soulId, Color? overrideTint)
        {
            ClearPartial(p);
            if (p == null || string.IsNullOrEmpty(soulId)) return;
            // 真身激活期间隐藏了玩家视觉模型，不能往隐藏骨骼再挂耳/爪胶囊穿透真身模型（ClearTrueForm 时会自动补回）
            GameObject activeTrueForm;
            if (s_trueForms.TryGetValue(p.GetInstanceID(), out activeTrueForm) && activeTrueForm != null) return;
            try
            {
                Color c = overrideTint.HasValue ? overrideTint.Value : BeastForm.TintColor(soulId);
                Color clawColor = new Color(0.92f, 0.90f, 0.82f, 1f);
                bool boss = BeastFormRules.UsesBossMorphParts(soulId);

                // kit 先取，保证后续挂点告警能带 kit 上下文
                string kit = "";
                WuhunDef def = WuhunData.ById(soulId);
                if (def != null && !string.IsNullOrEmpty(def.FormKit)) kit = def.FormKit;
                KitPartSpec[] specs = FormKitCatalog.SpecsFor(kit);

                var head = ResolveMount(p, KitMountPoint.Head, soulId, kit);
                var lh = ResolveMount(p, KitMountPoint.LeftHand, soulId, kit);
                var rh = ResolveMount(p, KitMountPoint.RightHand, soulId, kit);

                if (head != null)
                {
                    // 基底双耳改走 FormMeshes.Horn（闭合尖耳，微向前弧），统一经新 Attach 四元数接口挂载
                    // 并走 FormPartMaterial 渲染；Scale 为世界米口径（宿主按 Horn 原生 0.15m 外径反除）。
                    Vector3 earScale = boss ? new Vector3(0.10f, 0.20f, 0.10f) : new Vector3(0.07f, 0.14f, 0.07f);
                    MeshPart(p, head, "dd_ear_L", FormMeshes.Horn(), s_nativeHorn, new Vector3(-0.075f, 0.13f, 0.01f), new Vector3(0f, 0f, 22f), earScale, c * 0.8f, "head", false);
                    MeshPart(p, head, "dd_ear_R", FormMeshes.Horn(), s_nativeHorn, new Vector3(0.075f, 0.13f, 0.01f), new Vector3(0f, 0f, -22f), earScale, c * 0.8f, "head", false);
                }

                if (lh != null) AddClaws(p, lh, clawColor, "lhand");
                if (rh != null) AddClaws(p, rh, clawColor, "rhand");

                // 逐兽差异化部件：叠加 FormKitCatalog 唯一真源规格，挂点缺失由 ResolveMount 告警、绝不静默丢件
                int pid = p.GetInstanceID();
                if (specs.Length > 0) s_activeKitByPlayer[pid] = kit;
                for (int i = 0; i < specs.Length; i++)
                {
                    KitPartSpec spec = specs[i];
                    var mount = ResolveMount(p, spec.Mount, soulId, kit);
                    if (mount == null) continue;
                    BuildKitPart(p, mount, spec, c, kit);
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("BeastMorph partial failed: " + e.Message); }
        }

        private static void AddClaws(Player owner, Transform hand, Color color, string mountTag)
        {
            if (hand == null) return;
            Vector3[] offs = new Vector3[]
            {
                new Vector3(0f, 0.02f, 0.07f),
                new Vector3(-0.04f, 0f, 0.06f),
                new Vector3(0.04f, 0f, 0.06f),
            };
            float[] yaw = new float[] { 0f, 14f, -14f };
            for (int i = 0; i < 3; i++)
            {
                // 手掌骨骼局部朝向（武器握持朝向）挂载：爪子沿掌心向前伸直、随手腕转动，
                // 绝不用玩家根四元数（handLocal=true）；胶囊原生高 2.0 → 高度 ×0.5 对齐「世界米」口径（0.11m），
                // 渲染统一走 FormPartMaterial。
                Part(owner, hand, "dd_claw_" + i, PrimitiveType.Capsule, offs[i], new Vector3(90f, yaw[i], 0f),
                    new Vector3(0.03f, 0.11f * 0.5f, 0.03f), color, mountTag, true);
            }
        }

        public static void ClearPartial(Player p = null)
        {
            var target = p ?? Player.m_localPlayer;
            if (target == null) return;
            int id = target.GetInstanceID();
            List<GameObject> list;
            if (s_parts.TryGetValue(id, out list))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) UnityEngine.Object.Destroy(list[i]);
                }
                list.Clear();
            }
            s_activeKitByPlayer.Remove(id);
            s_actualMountsByPlayer.Remove(id);
        }

        // ---------- 探针（供 dd_beastform 输出） ----------

        public static string ActiveKitFor(Player p)
        {
            if (p == null) return "";
            string kit;
            return s_activeKitByPlayer.TryGetValue(p.GetInstanceID(), out kit) ? kit : "";
        }

        public static int PartCountFor(Player p)
        {
            if (p == null) return 0;
            List<GameObject> list;
            return s_parts.TryGetValue(p.GetInstanceID(), out list) ? list.Count : 0;
        }

        // 挂点摘要（Standards N3）：只回真实实机挂载情况（Attach 成功登记过的挂点标签，
        // 按首次挂出顺序），绝不读静态 kit 规格推算——挂点解析失败/装备槽不可用时如实反映缺失。
        public static string MountSummaryFor(Player p)
        {
            if (p == null) return "";
            List<string> list;
            if (!s_actualMountsByPlayer.TryGetValue(p.GetInstanceID(), out list) || list.Count == 0) return "";
            return string.Join(",", list.ToArray());
        }

        private static string MountTag(KitMountPoint mount)
        {
            switch (mount)
            {
                case KitMountPoint.Head: return "head";
                case KitMountPoint.LeftHand: return "lhand";
                case KitMountPoint.RightHand: return "rhand";
                case KitMountPoint.Back: return "back";
                case KitMountPoint.Hips: return "hips";
                case KitMountPoint.Spine: return "spine";
                default: return "";
            }
        }

        public static void SyncRemoteVisual(Player remote, PlayerVisualState state)
        {
            if (remote == null) return;
            if (state == null) return;
            int pid = remote.GetInstanceID();

            // 记录远端原版基线缩放：首次见到且处于自然状态时采样当前值；初见即在变身态则按 1 倍兜底
            Scale3 origin;
            if (!s_remoteOriginScale.TryGetValue(pid, out origin))
            {
                Vector3 cur = remote.transform.localScale;
                var curS3 = new Scale3(cur.x, cur.y, cur.z);
                origin = (state.MorphMode <= 0 && !remote.IsDead() && curS3.IsUsable) ? curS3 : Scale3.One;
                s_remoteOriginScale[pid] = origin;
            }

            var plan = BeastScaleRules.PlanRemoteVisual(state, remote.IsDead(), origin);
            string prev;
            if (s_remoteSignature.TryGetValue(pid, out prev) && prev == plan.Signature) return;

            // 先清旧形态与染色，再按计划重放
            ClearTrueForm(remote);
            ClearPartial(remote);
            BeastTintFx.ClearFor(remote);

            if (plan.ClearOnly)
            {
                // 关武魂/死亡/撤退：恢复远端根缩放为原始基准，无形态无染色残留
                remote.transform.localScale = new Vector3(origin.X, origin.Y, origin.Z);
                s_remoteSignature[pid] = plan.Signature;
                return;
            }

            // 顺序铁律：先写远端根缩放 → 再重建形态 → 再同步真身补偿 → 最后身体染色
            float baseY = origin.Y >= Scale3.MinUsableScale ? origin.Y : 1f;
            float mult = plan.WorldScale / baseY;
            remote.transform.localScale = new Vector3(origin.X * mult, origin.Y * mult, origin.Z * mult);

            // 远端 Tint 透传：plan.Tint 是 ZDO 同步的权威色，直接构造 Color 透传进形态构建，
            // 取消形态内部二次 BeastForm.TintColor(soulId) 查表（本地表可能与本端 ZDO 值漂移）
            Color? overrideTint = plan.HasTint
                ? new Color(plan.Tint.R, plan.Tint.G, plan.Tint.B, plan.Tint.A)
                : (Color?)null;
            // 切片十g 联机统一：MorphMode==1（附体）不再挂局部部件——远端与本地统一为
            // 虚影（由 SpiritPhantom.SyncRemote 独立重建）+ 染色 + 放大，无局部部件。
            // 仅真身（>=2）仍走真身替换；ClearPartial 已在上方统一清场，无残留。
            if (plan.MorphMode >= 2) ApplyTrueFormById(remote, plan.SoulId, overrideTint);

            if (plan.MorphMode >= 2) SyncTrueFormScale(remote);

            if (plan.HasTint)
            {
                BeastTintFx.ApplyFor(remote, new Color(plan.Tint.R, plan.Tint.G, plan.Tint.B, plan.Tint.A));
            }

            s_remoteSignature[pid] = plan.Signature;
        }

        // 把全部 per-player 追踪字典的 key 并入 target：供 CoopSyncManager 离场清理循环
        // 兜底覆盖「0 环远端玩家」（魂环字典里没有它，旧逻辑会漏清理其形态残留）。
        public static void CollectTrackedPlayerIds(ICollection<int> target)
        {
            if (target == null) return;
            foreach (var kv in s_parts) target.Add(kv.Key);
            foreach (var kv in s_trueForms) target.Add(kv.Key);
            foreach (var kv in s_remoteOriginScale) target.Add(kv.Key);
            foreach (var kv in s_remoteSignature) target.Add(kv.Key);
            foreach (var kv in s_activeKitByPlayer) target.Add(kv.Key);
        }

        // 远端玩家离场：彻底清掉其挂件/真身/隐藏记录/基线/染色，防残留
        public static void PurgeRemote(int pid)
        {
            List<GameObject> parts;
            if (s_parts.TryGetValue(pid, out parts))
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i] != null) UnityEngine.Object.Destroy(parts[i]);
                }
                s_parts.Remove(pid);
            }
            GameObject tf;
            if (s_trueForms.TryGetValue(pid, out tf) && tf != null)
            {
                ZNetDestroyUtil.SafeDestroyZNet(tf);
            }
            s_trueForms.Remove(pid);
            s_trueFormWorldScale.Remove(pid);
            s_trueFormWorldHeight.Remove(pid);
            List<Renderer> hidden;
            if (s_hidden.TryGetValue(pid, out hidden))
            {
                for (int i = 0; i < hidden.Count; i++)
                {
                    if (hidden[i] != null) hidden[i].enabled = true;
                }
                s_hidden.Remove(pid);
            }
            s_remoteSignature.Remove(pid);
            s_remoteOriginScale.Remove(pid);
            s_activeKitByPlayer.Remove(pid);
            s_actualMountsByPlayer.Remove(pid);
            BeastTintFx.ClearForId(pid);
        }

        public static void ClearAllRemote()
        {
            var localId = Player.m_localPlayer != null ? Player.m_localPlayer.GetInstanceID() : 0;
            foreach (var kv in s_parts)
            {
                if (kv.Key == localId) continue;
                for (int i = 0; i < kv.Value.Count; i++) if (kv.Value[i] != null) UnityEngine.Object.Destroy(kv.Value[i]);
                kv.Value.Clear();
            }
            var remoteTrueKeys = new List<int>();
            foreach (var kv in s_trueForms)
            {
                if (kv.Key == localId) continue;
                if (kv.Value != null) ZNetDestroyUtil.SafeDestroyZNet(kv.Value);
                remoteTrueKeys.Add(kv.Key);
            }
            foreach (var kv in s_remoteOriginScale)
            {
                if (kv.Key == localId) continue;
                if (!remoteTrueKeys.Contains(kv.Key)) remoteTrueKeys.Add(kv.Key);
            }
            for (int i = 0; i < remoteTrueKeys.Count; i++)
            {
                s_trueForms.Remove(remoteTrueKeys[i]);
                s_trueFormWorldScale.Remove(remoteTrueKeys[i]);
                s_trueFormWorldHeight.Remove(remoteTrueKeys[i]);
                s_remoteOriginScale.Remove(remoteTrueKeys[i]);
                s_remoteSignature.Remove(remoteTrueKeys[i]);
                s_activeKitByPlayer.Remove(remoteTrueKeys[i]);
                s_actualMountsByPlayer.Remove(remoteTrueKeys[i]);
                // 只清该远端 id 的染色，绝不误清本地玩家
                BeastTintFx.ClearForId(remoteTrueKeys[i]);
            }
            // 兜底：s_parts 里残留的远端 key（未在 trueform/origin 集合内）同步清实挂登记，防脏读
            foreach (var kv in s_actualMountsByPlayer)
            {
                if (kv.Key != localId) kv.Value.Clear();
            }
            s_remoteSignature.Clear();
        }

        public static void ResetAll()
        {
            foreach (var kv in s_parts)
            {
                for (int i = 0; i < kv.Value.Count; i++) if (kv.Value[i] != null) UnityEngine.Object.Destroy(kv.Value[i]);
                kv.Value.Clear();
            }
            s_parts.Clear();
            foreach (var kv in s_trueForms)
            {
                if (kv.Value != null) ZNetDestroyUtil.SafeDestroyZNet(kv.Value);
            }
            s_trueForms.Clear();
            s_trueFormWorldScale.Clear();
            s_trueFormWorldHeight.Clear();
            foreach (var kv in s_hidden)
            {
                for (int i = 0; i < kv.Value.Count; i++) if (kv.Value[i] != null) kv.Value[i].enabled = true;
                kv.Value.Clear();
            }
            s_hidden.Clear();
            s_remoteSignature.Clear();
            s_remoteOriginScale.Clear();
            s_activeKitByPlayer.Clear();
            s_actualMountsByPlayer.Clear();
            // 防跨世界 instanceID 复用漏告警：换世界后同数值 ID 可能对应完全不同的玩家/装备状态，
            // 若不清告警去重集，新的挂点解析失败会被当作「已告警过」静默吞掉
            s_warnedMountKeys.Clear();
            s_warnedMouthFallback.Clear();
            BeastTintFx.ClearAll();
            // 全部部件已销毁，共享防黑材质缓存安全清理（避免跨世界残留旧 shader 实例）
            FormPartMaterial.ClearCache();
        }

        // ---------- 大规模变形（武魂真身） ----------

        public static bool ApplyTrueForm(Player p, SoulState soul)
        {
            if (p == null || soul == null || (soul.SoulCategory != "beast" && soul.SoulCategory != "boss"))
            {
                ClearTrueForm(p);
                return false;
            }
            return ApplyTrueFormById(p, soul.SoulId);
        }

        public static bool ApplyTrueFormById(Player p, string soulId)
        {
            return ApplyTrueFormById(p, soulId, null);
        }

        public static bool ApplyTrueFormById(Player p, string soulId, Color? overrideTint)
        {
            ClearTrueForm(p);
            if (p == null || string.IsNullOrEmpty(soulId)) return false;
            try
            {
                // 统一走核心层映射表：武魂 ID 与 wuhun.csv 的 alias（The Elder / Moder / Yagluth / Jotnar …）
                // 都能归一到真实 prefab（gd_king / Dragon / GoblinKing / JotunWarrior …）
                string prefabName = BeastFormRules.SpiritPrefab(soulId);
                if (string.IsNullOrEmpty(prefabName)) return false;
                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
                if (prefab == null)
                {
                    DouluoPlugin.Log.LogWarning("[TrueForm] prefab missing: " + prefabName);
                    return false;
                }
                var vis = prefab.transform.Find("Visual");
                if (vis == null)
                {
                    DouluoPlugin.Log.LogWarning("[TrueForm] no Visual on " + prefabName);
                    return false;
                }

                HidePlayerVisuals(p);

                // 创建非激活暂存父节点：挂起克隆的 Awake，消除裸 Visual 克隆上 CharacterAnimEvent.Awake 的 NRE
                // （端内日志已实证该 NRE 存在）。同帧激活后再测量包围盒，保证 BoundsHeight 准确。
                GameObject staging = new GameObject("dd_trueform_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(vis.gameObject, staging.transform);
                    go.name = "dd_trueform_" + prefabName;

                    // 唤醒前剥离 CharacterAnimEvent/FootStep、销毁 Collider/Rigidbody 并静音 AudioSource（M4 工单 03）
                    DdTrueFormAnimDriver.PrepareClone(go);

                    // 同帧安全唤醒：危险组件已被 DestroyImmediate 同步剥离（切片 2），不会再跑 Awake
                    staging.SetActive(true);

                    Vector3 baseScale = go.transform.localScale;
                    float h = BoundsHeight(go);
                    float k = BeastFormRules.TrueFormScaleFactor(h, soulId);
                    Scale3 desiredWorldScale = new Scale3(baseScale.x * k, baseScale.y * k, baseScale.z * k);

                    go.transform.SetParent(p.transform, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;

                    int pid = p.GetInstanceID();
                    s_trueForms[pid] = go;
                    s_trueFormWorldScale[pid] = desiredWorldScale;
                    // 世界高与 WorldScale 同一处落账：h 是挂到玩家根前的包围盒实测高、k 是原大/小兽系数，
                    // 血统同一（SyncTrueFormScale 把克隆体世界缩放钉成 desiredWorldScale）⇒ H = h × k。
                    // h 不可测（≤0/NaN/Inf）时记 0，TryGetTrueFormWorldHeight 会拒绝，相机不抬。
                    s_trueFormWorldHeight[pid] = Scale3.IsFinite(h) && h > 0f ? h * k : 0f;
                    SyncTrueFormScale(p); // 顺序与位置保持原样不动

                    Color c = overrideTint.HasValue ? overrideTint.Value : BeastForm.TintColor(soulId);
                    var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    for (int i = 0; i < smr.Length; i++)
                    {
                        BeastTintFx.TryApplyRenderer(smr[i], c);
                    }

                    // 特效不再在此触发：fx_Adrenaline1 只在 SkillSystem.TrueBody 本地路径 SpawnVfx 1 次。
                    // 本方法同时被联机远端镜像路径调用（CoopSyncManager → SyncRemoteVisual），
                    // 若保留会与本地 TrueBody 同帧双爆，且远端玩家看到一次本不该有的爆发。

                    // 末尾附加原生 Animator 驱动（M4 工单 03 路线甲原型切片）
                    DdTrueFormAnimDriver.Attach(go, p, prefab, soulId);

                    DouluoPlugin.Log.LogInfo("[TrueForm] " + soulId + " -> " + prefabName + " h=" + h.ToString("0.00")
                        + " desired=" + desiredWorldScale + " localScale=" + go.transform.localScale.x.ToString("0.00"));
                    return true;
                }
                finally
                {
                    // 绝不泄漏暂存父节点（无论成功或异常）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("BeastMorph true form failed: " + e.Message);
                ClearTrueForm(p);
                return false;
            }
        }

        private static float BoundsHeight(GameObject go)
        {
            // 与 TryGetTrueFormMouthPoint 的包围盒兜底共用同一份收集（同一语义只写一处）
            Bounds b;
            return TryRendererBounds(go, out b) ? b.size.y : 0f;
        }

        public static void SyncTrueFormScale(Player p)
        {
            if (p == null) return;
            int id = p.GetInstanceID();
            GameObject go;
            Scale3 desired;
            if (!s_trueForms.TryGetValue(id, out go) || go == null) return;
            if (!s_trueFormWorldScale.TryGetValue(id, out desired)) return;
            Vector3 ps = p.transform.lossyScale;
            Scale3 local = BeastScaleRules.CompensateChildScale(desired, new Scale3(ps.x, ps.y, ps.z));
            go.transform.localScale = new Vector3(local.X, local.Y, local.Z);
        }

        // 供只读诊断命令 dd_trueanim 取当前活跃真身动画驱动（M4 工单 03 原型切片）
        public static DdTrueFormAnimDriver TrueFormDriver(Player p)
        {
            var target = p ?? Player.m_localPlayer;
            if (target == null) return null;
            GameObject go;
            if (!s_trueForms.TryGetValue(target.GetInstanceID(), out go) || go == null) return null;
            return go.GetComponent<DdTrueFormAnimDriver>();
        }

        /// <summary>
        /// m10 龙母演出对齐波 片 2：真身克隆体的**口部世界坐标**（冰霜龙母吐息冰雾的生成锚点）。
        /// 只读世界状态（不改变换、不建物件）；唯一副作用是回落路径的一条去重告警日志
        /// （同一克隆体只喊一次，见 `s_warnedMouthFallback`）。
        ///
        /// 返回 false 的语义是**两种「量不到嘴」**（三审 S3 修正，旧注释只写了前一种）：
        /// ① 该玩家当前**没有活跃真身克隆体**（含 `p == null`）；② 有克隆体但名字锚点全落空
        /// **且量不出渲染包围盒**（`TryRendererBounds` = 一条 Renderer 都没有）。两种情形调用方
        /// 都必须**保持旧观感**（普通形态施放零变化），绝不凭空在脚下或胸口喷冰雾。
        /// 锚点名顺序由 <see cref="DragonBreathFxRules.MouthAnchorNames"/> 单源给出：Jaw（真口部）→
        /// EyePos（原版龙类吐息/视线标记）→ Head（头骨）；三者全落空时回落包围盒近似点
        /// 并打一次去重告警——绝不静默给一个离谱坐标。
        /// </summary>
        public static bool TryGetTrueFormMouthPoint(Player p, out Vector3 point)
        {
            point = Vector3.zero;
            if (p == null) return false;
            GameObject clone;
            if (!s_trueForms.TryGetValue(p.GetInstanceID(), out clone) || clone == null) return false;

            Transform anchor = FindMouthAnchor(clone.transform);
            if (anchor != null)
            {
                point = anchor.position;
                return true;
            }
            return TryFallbackMouthPoint(clone, p.transform.forward, out point);
        }

        // 按名字优先级在克隆体整棵子树里找口部锚点：外层先循环候选名、内层才遍历子树，
        // 保证「树里排前面的 Head」绝不会抢走优先级更高的 Jaw/EyePos（与 BoneByPriority 同口径）。
        private static Transform FindMouthAnchor(Transform root)
        {
            if (root == null) return null;
            IReadOnlyList<string> names = DragonBreathFxRules.MouthAnchorNames;
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int n = 0; n < names.Count; n++)
            {
                string want = names[n];
                if (string.IsNullOrEmpty(want)) continue;
                for (int i = 0; i < all.Length; i++)
                {
                    var t = all[i];
                    if (t == null || ReferenceEquals(t, root)) continue;
                    if (string.Equals(t.name, want, StringComparison.OrdinalIgnoreCase)) return t;
                }
            }
            return null;
        }

        // 兜底：名字锚点全落空时用渲染包围盒近似吻部（头在身体前上方）。
        // 沿视线在水平面上的投影取「投影半长 × 比例」，因此不依赖克隆体的轴向约定（头朝 +x 还是 +z 都不影响）。
        private static bool TryFallbackMouthPoint(GameObject clone, Vector3 forward, out Vector3 point)
        {
            point = Vector3.zero;
            if (clone == null) return false;
            Bounds b;
            if (!TryRendererBounds(clone, out b)) return false;

            Vector3 fwd = DdHorizontalAim.Flatten(forward, clone.transform.forward);

            float halfAlongForward = Mathf.Abs(b.extents.x * fwd.x) + Mathf.Abs(b.extents.z * fwd.z);
            point = b.center
                + Vector3.up * (b.size.y * DragonBreathFxRules.FallbackMouthUpRatioOfHeight)
                + fwd * (halfAlongForward * DragonBreathFxRules.FallbackMouthForwardRatioOfHalfExtent);

            int id = clone.GetInstanceID();
            if (s_warnedMouthFallback.Add(id))
            {
                DouluoPlugin.Log.LogWarning("[TrueForm] 克隆体 " + clone.name + " 未找到口部锚点（Jaw/EyePos/Head），"
                    + "吐息冰雾回落到包围盒近似点 " + point.ToString("0.00"));
            }
            return true;
        }

        // 与 BoundsHeight 同口径的包围盒收集（渲染器全量，含未激活子物件）。
        // public 供只读诊断命令 dd_camprobe 复用同一份收集（同语义禁两处各写一份 AABB 循环）。
        public static bool TryRendererBounds(GameObject go, out Bounds bounds)
        {
            bounds = new Bounds(Vector3.zero, Vector3.zero);
            if (go == null) return false;
            var rs = go.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null) continue;
                if (!any)
                {
                    bounds = rs[i].bounds;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(rs[i].bounds);
                }
            }
            return any;
        }

        // ---------- 克隆体的隐藏/恢复（S07 片 6.4：陨石天降演出期间把龙模型收起来） ----------

        /// <summary>
        /// 只读：该玩家真身克隆体的**世界高度**（米，= 包围盒高 h × 真身系数 k，与 s_trueFormWorldScale 同源落账）。
        /// 返回 false = 没有活跃真身（克隆体不存在/已被外部销毁）/ 高度不可测（≤0、NaN、Inf）⇒
        /// 调用方（m18 相机抬高）必须**不抬升**。
        /// 只读世界状态，不改变换、不建物件、不写任何相机字段。
        /// </summary>
        public static bool TryGetTrueFormWorldHeight(Player p, out float worldHeight)
        {
            worldHeight = 0f;
            if (p == null) return false;
            // 「有克隆体 + 世界高」双条件（R11）：克隆体被外部销毁而字典尚未清理时绝不抬升。
            GameObject clone;
            if (!s_trueForms.TryGetValue(p.GetInstanceID(), out clone) || clone == null) return false;
            float h;
            if (!s_trueFormWorldHeight.TryGetValue(p.GetInstanceID(), out h)) return false;
            if (!(h > 0f) || float.IsNaN(h) || float.IsInfinity(h)) return false;
            worldHeight = h;
            return true;
        }

        /// <summary>
        /// 取某个玩家**当前的真身克隆体**（没有真身 / 已被 <see cref="ClearTrueForm"/> 销毁 ⇒ null）。
        /// 供外部演出（陨石天降）在「需要把龙模型藏起来」时用，避免它们去翻本类的私有字典。
        /// </summary>
        public static GameObject TrueFormCloneOf(Player p)
        {
            var target = p ?? Player.m_localPlayer;
            if (target == null) return null;
            GameObject clone;
            return s_trueForms.TryGetValue(target.GetInstanceID(), out clone) && clone != null ? clone : null;
        }

        /// <summary>
        /// 隐藏该玩家的真身克隆体渲染器，并把「**被我们关掉、且关之前是亮的**」记进调用方账本
        /// （片 3.1 / S-1 的账本语义：只记自己关的 ⇒ 无条件恢复永不误伤）。
        /// 返回 false = 当前没有克隆体（账本保持不动）。
        /// 注意：与 <see cref="HidePlayerVisuals"/>（藏**本体**）是两套账本，互不干扰 —— 本体由真身系统自己管，
        /// 克隆体由外来演出临时借走。
        /// </summary>
        public static bool TryHideTrueFormClone(Player p, List<Renderer> ledger)
        {
            if (ledger == null) return false;
            GameObject clone = TrueFormCloneOf(p);
            if (clone == null) return false;
            try
            {
                var rs = clone.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null || !r.enabled) continue;   // 只记「我们关掉的、关之前亮着的」
                    r.enabled = false;
                    ledger.Add(r);
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueForm] hide clone failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 恢复被 <see cref="TryHideTrueFormClone"/> 关掉的克隆体渲染器。
        /// **判空即可安全**：演出中真身到期时 <see cref="ClearTrueForm"/> 已把克隆体销毁，账本里留下的是
        /// 「Unity 已销毁对象」（其 <c>!= null</c> 为 false）⇒ 直接丢弃，不抛异常、也不复活任何东西。
        /// </summary>
        public static void RestoreTrueFormClone(List<Renderer> ledger)
        {
            if (ledger == null) return;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (ledger[i] != null) ledger[i].enabled = true;
            }
            ledger.Clear();
        }

        public static void ClearTrueForm(Player p)
        {
            var target = p ?? Player.m_localPlayer;
            if (target == null) return;
            int id = target.GetInstanceID();
            GameObject tf;
            if (s_trueForms.TryGetValue(id, out tf) && tf != null)
            {
                ZNetDestroyUtil.SafeDestroyZNet(tf);
            }
            s_trueForms.Remove(id);
            s_trueFormWorldScale.Remove(id);
            s_trueFormWorldHeight.Remove(id);
            RestorePlayerVisuals(target);
            // 切片十g：真身结束后兜底重挂局部部件前先过 mode 门禁——phantom 态不重挂部件，
            // 与 BeastForm.Enter 的门禁口径一致（ModeShowsParts 纯函数，phantom 返回 false）。
            if (target == Player.m_localPlayer && !target.IsDead() && BeastForm.Active
                && PhantomRules.ModeShowsParts(SpiritPhantom.CurrentMode))
            {
                try { BeastForm.ApplyPartialParts(target, SoulState.Ensure(target)); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[TrueForm] restore partial failed: " + e.Message); }
            }
        }

        private static void HidePlayerVisuals(Player p)
        {
            try
            {
                int id = p.GetInstanceID();
                List<Renderer> list;
                if (!s_hidden.TryGetValue(id, out list))
                {
                    list = new List<Renderer>();
                    s_hidden[id] = list;
                }
                list.Clear();
                var vis = p.transform.Find("Visual");
                // A2：账本键 = 「本体正被我们隐藏」⇒ 什么都没藏到就不留假键（否则增量扫描以为还在藏）
                if (vis == null) { s_hidden.Remove(id); return; }
                var rs = vis.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    list.Add(r);
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[TrueForm] hide visuals failed: " + e.Message); }
        }

        private static void RestorePlayerVisuals(Player p)
        {
            if (p == null) return;
            int id = p.GetInstanceID();
            List<Renderer> list;
            if (!s_hidden.TryGetValue(id, out list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                // 只点亮账本里记着的（= 我们关掉的、关之前是亮的）⇒ 绝不误开本来关着的 Renderer
                if (list[i] != null) list[i].enabled = true;
            }
            list.Clear();
            // A2：账本**键 = 「本体当前被我们隐藏」的唯一事实源**。恢复后必须把键一起摘掉，否则：
            //  ① s_hidden 会永久残留一个空列表（HasAnyActive 恒真，字典只增不减）；
            //  ② 真身期增量扫描会把「已经恢复的」视觉又关掉（键还在 = 以为还在藏），玩家平白隐形。
            s_hidden.Remove(id);
        }

        /// <summary>
        /// 真身期**增量**刷新本体隐藏账本（A2：换/拔/收武器不露浮空武器）。
        /// 只在「该玩家的本体正被我们隐藏」（s_hidden 里有键）时才动手；返回本次**新追加**的条数（供宿主记账/探针）。
        /// 口径全部由 Core <see cref="TrueBodyVisualLedgerRules"/> 判定，本函数只执行，不自己判断「哪类该藏」。
        /// 频次由调用方（SkillSystem.TickTrueBody）按 <see cref="TrueBodyVisualLedgerRules.ScanIntervalSeconds"/> 节流。
        /// </summary>
        public static int RefreshHiddenVisuals(Player p)
        {
            if (p == null) return 0;
            int id = p.GetInstanceID();
            List<Renderer> list;
            if (!s_hidden.TryGetValue(id, out list)) return 0;
            try
            {
                // 紧凑化：真身期反复换装会留下「Unity 已销毁」的引用，账本只能被清理、不能被撑大
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (!TrueBodyVisualLedgerRules.KeepEntry(list[i] != null)) list.RemoveAt(i);
                }
                var vis = p.transform.Find("Visual");
                if (vis == null) return 0;
                var rs = vis.GetComponentsInChildren<Renderer>(true);
                int appended = 0;
                for (int i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null) continue;
                    var action = TrueBodyVisualLedgerRules.Decide(BodyVisualKindOf(r), r.enabled, IsTrackedHidden(list, r));
                    if (action == VisualLedgerAction.Append)
                    {
                        r.enabled = false;
                        list.Add(r);
                        appended++;
                    }
                    else if (action == VisualLedgerAction.Reapply)
                    {
                        // 已在账本又被外部点亮：再关一次，但**不重复登记**（否则账本随每帧扫描膨胀）
                        r.enabled = false;
                    }
                }
                return appended;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueForm] refresh hidden visuals failed: " + e.Message);
                return 0;
            }
        }

        // 账本查重：用 ReferenceEquals 而不是 Unity 的 == 重载——已被销毁的条目与活条目
        // 在 ``==`` 语义下都不等于活对象，但 ReferenceEquals 明确表达「同一个托管引用」
        private static bool IsTrackedHidden(List<Renderer> list, Renderer r)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], r)) return true;
            }
            return false;
        }

        // UnityEngine.Renderer 子类 → Core 可判定的类别（Core 零 Unity 依赖，映射只能在宿主这一层做）
        private static BodyVisualRendererKind BodyVisualKindOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer) return BodyVisualRendererKind.SkinnedMesh;
            if (r is MeshRenderer) return BodyVisualRendererKind.Mesh;
            if (r is ParticleSystemRenderer) return BodyVisualRendererKind.Particle;
            if (r is TrailRenderer) return BodyVisualRendererKind.Trail;
            if (r is LineRenderer) return BodyVisualRendererKind.Line;
            if (r is SpriteRenderer) return BodyVisualRendererKind.Sprite;
            return BodyVisualRendererKind.Unknown;
        }
    }
}
