using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 觉醒祭坛：出生石圈旁的天然祭坛（不可破坏、不可移除）与玩家自建简易祭坛共用同一个交互组件。
    // 交互契约：靠近按 E → 打开觉醒/洗练面板。不再有任何独立快捷键。
    public class DdAwakenAltar : MonoBehaviour, Interactable, Hoverable
    {
        public const string NaturalObjectName = "dd_natural_awaken_altar";

        // StartTemple 在世界坐标里的偏移：沿 X/Z 各偏 11m（斜向 ≈ 15.6m，已出原版出生石圈但不远；
        // 原 7m≈9.9m 会贴到出生石圈大石柱，28m 太远 ⇒ 2026-12-24 尘拍板回调到 11m）
        public const float NaturalSpawnOffset = 11f;

        private static bool s_naturalSpawned;
        private static long s_naturalAltarPosKey = 0L;
        private static bool s_naturalPinAdded;
        private static System.Reflection.FieldInfo s_minimapPinsField;
        private static System.Reflection.FieldInfo s_pinUpdateRequiredField;

        public static void ResetOnExitWorld()
        {
            s_naturalSpawned = false;
            s_naturalAltarPosKey = 0L;
            s_naturalPinAdded = false;
        }

        public string GetHoverName()
        {
            return L.T("altar_name");
        }

        public string GetHoverText()
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p != null)
                {
                    var soul = SoulState.Ensure(p);
                    bool allowAfterRing = DouluoPlugin.CfgAllowRerollAfterRing != null && DouluoPlugin.CfgAllowRerollAfterRing.Value;
                    int wood = 0, stone = 0;
                    try
                    {
                        var inv = p.GetInventory();
                        if (inv != null)
                        {
                            wood = SoulState.CountPrefab(inv, AwakenRerollRules.RerollWoodPrefab);
                            stone = SoulState.CountPrefab(inv, AwakenRerollRules.RerollStonePrefab);
                        }
                    }
                    catch (Exception me)
                    {
                        DouluoPlugin.Log.LogWarning("[Altar] hover material count failed: " + me.Message);
                    }
                    // 纯核心组装：未觉醒诱导 / 已觉醒实时材料对比 / 不可洗练时追加阻塞原因
                    return LocalizeKeyUse(AwakenRerollRules.ComposeAltarHoverText(
                        soul.IsAwakened, soul.IsReadOnly, soul.RingsAbsorbed, allowAfterRing, wood, stone));
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] hover text failed: " + e.Message);
            }
            return L.T("altar_hover");
        }

        // $KEY_Use 占位 → 原版绑定交互键：优先交给 Localization.instance.Localize 动态解析；
        // 无 Localization 实例（读条/异常）时退化为 [E]，保证悬停文本永远可读
        private static string LocalizeKeyUse(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            try
            {
                var loc = Localization.instance;
                if (loc != null) return loc.Localize(text);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] Localize hover failed: " + e.Message);
            }
            return text.Replace("$KEY_Use", "E");
        }

        public float GetHoverOffset()
        {
            return 0.6f;
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold) return false;
            var p = Player.m_localPlayer;
            if (p == null) return false;
            // 只允许本地玩家为自己开面板：远程角色走过祭坛不能替他人开 UI
            if (user != null && user != p) return false;
            // 把本次触发的祭坛世界坐标交给面板：离坛 > 6m 自动关闭按此坐标实时判定
            try
            {
                if (AwakenPanel.Instance != null)
                {
                    AwakenPanel.Instance.ShowForAltar(transform.position);
                    DouluoPlugin.Log.LogInfo("[Altar] awaken panel opened from altar");
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[Altar] AwakenPanel instance missing");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] open panel failed: " + e.Message);
            }
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item)
        {
            // 祭坛不接受任何物品供奉（保留接口以吃掉交互，避免物品被误用）
            return false;
        }

        // 控制台/兼容路径的无坐标打开入口（不携带祭坛坐标 → 面板不做离坛距离判定）
        public static void OpenPanel()
        {
            try
            {
                if (AwakenPanel.Instance != null)
                {
                    AwakenPanel.Instance.Show();
                    DouluoPlugin.Log.LogInfo("[Altar] awaken panel opened without altar position");
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[Altar] AwakenPanel instance missing");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] open panel failed: " + e.Message);
            }
        }

        // ---------- 天然祭坛生成 ----------

        // 返回 StartTemple 世界坐标（找不到返回 false）
        public static bool TryFindStartTemple(out Vector3 pos)
        {
            pos = Vector3.zero;
            try
            {
                var zs = ZoneSystem.instance;
                if (zs == null) return false;

                if (zs.GetLocationIcon("StartTemple", out pos)) return true;

                foreach (var kv in zs.m_locationInstances)
                {
                    var inst = kv.Value;
                    if (inst.m_location != null && string.Equals(inst.m_location.m_name, "StartTemple", StringComparison.OrdinalIgnoreCase))
                    {
                        pos = inst.m_position;
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] locate StartTemple failed: " + e.Message);
            }
            return false;
        }

        // 幂等：每个世界会话只生成一次；已存在则跳过（不堆叠、不重复标点）
        public static bool EnsureNaturalStartTempleAltar()
        {
            try
            {
                var zs = ZoneSystem.instance;
                if (zs == null) return false;

                Vector3 temple;
                if (!TryFindStartTemple(out temple))
                {
                    DouluoPlugin.Log.LogInfo("[Altar] StartTemple not generated yet, will retry later");
                    return false;
                }

                long key = ((long)Mathf.Round(temple.x * 10f) << 32) ^ (long)Mathf.Round(temple.z * 10f);
                if (s_naturalSpawned && key == s_naturalAltarPosKey)
                {
                    EnsurePin(temple);
                    return true;
                }

                Vector3 pos = temple + new Vector3(NaturalSpawnOffset, 0f, NaturalSpawnOffset);
                float ground;
                if (zs.GetGroundHeight(pos, out ground)) pos.y = ground;

                // 幂等去重：场景里已有同名天然祭坛就直接接管（例如重进世界）
                var existing = GameObject.Find(NaturalObjectName);
                if (existing != null)
                {
                    s_naturalSpawned = true;
                    s_naturalAltarPosKey = key;
                    EnsurePin(existing.transform.position);
                    return true;
                }

                var root = BuildAltarVisuals(NaturalObjectName, true);
                if (root == null) return false;
                root.transform.position = pos;
                s_naturalSpawned = true;
                s_naturalAltarPosKey = key;
                EnsurePin(pos);
                DouluoPlugin.Log.LogInfo("[Altar] natural altar spawned at " + pos.ToString("0.0") + " (StartTemple=" + temple.ToString("0.0") + ")");
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] EnsureNaturalStartTempleAltar failed: " + e.Message);
                return false;
            }
        }

        private static void EnsurePin(Vector3 pos)
        {
            if (s_naturalPinAdded) return;
            try
            {
                var mm = Minimap.instance;
                if (mm == null) return;
                // 2026-12-24 第二次调位（偏移 20→11）：旧存档在旧位（center+20,+20）可能残留同名 Icon3 pin，
                // 先清理/挪位，再走 DiscoverLocation。
                ReconcileStaleAltarPins(mm, L.T("altar_name"), pos);
                // DiscoverLocation 自带「同位置同类型同名」去重（反编译 assembly_valheim.dll：HaveSimilarPin
                // 仅水平距离 <1m 才算重复）⇒ 天然防止重复标点；且它不需要 PlatformUserID
                // （Splatform 不在插件允许引用白名单内）。
                bool added = mm.DiscoverLocation(pos, Minimap.PinType.Icon3, L.T("altar_name"), false);
                s_naturalPinAdded = true;
                DouluoPlugin.Log.LogInfo("[Altar] minimap pin at " + pos.ToString("0.0") + " added=" + added);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] add minimap pin failed: " + e.Message);
            }
        }

        // 旧存档 pin 清理：只处理「name == altar_name 且 type == Icon3」的 pin，其他玩家标点一律不动。
        // m_pins 是 Minimap 私有字段（反编译确认），用反射取 List<PinData>；m_pos 是 public 字段可写，
        // 移除走原版 public RemovePin(PinData)（销毁 marker 并从 m_pins 移除），再置 m_pinUpdateRequired
        // 让地图标记按新坐标刷新。规则：同名同型 pin 只保留 1 条；最近一条离新祭坛位 >1m 时把它的
        // m_pos 挪到新位；其余同名同型旧 pin 删除。
        private static void ReconcileStaleAltarPins(Minimap mm, string pinName, Vector3 pos)
        {
            if (mm == null || string.IsNullOrEmpty(pinName)) return;
            if (s_minimapPinsField == null)
                s_minimapPinsField = typeof(Minimap).GetField("m_pins", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            var pins = s_minimapPinsField != null ? s_minimapPinsField.GetValue(mm) as List<Minimap.PinData> : null;
            if (pins == null || pins.Count == 0) return;

            var matches = new List<Minimap.PinData>();
            for (int i = 0; i < pins.Count; i++)
            {
                var pin = pins[i];
                if (pin == null) continue;
                if (pin.m_type != Minimap.PinType.Icon3) continue;
                if (!string.Equals(pin.m_name ?? "", pinName, StringComparison.Ordinal)) continue;
                matches.Add(pin);
            }
            if (matches.Count == 0) return;

            Minimap.PinData keeper = matches[0];
            float best = HorizontalDistance(keeper.m_pos, pos);
            for (int i = 1; i < matches.Count; i++)
            {
                float d = HorizontalDistance(matches[i].m_pos, pos);
                if (d < best) { best = d; keeper = matches[i]; }
            }

            bool moved = false;
            if (best > 1f)
            {
                keeper.m_pos = pos;
                moved = true;
            }
            int removed = 0;
            for (int i = 0; i < matches.Count; i++)
            {
                var pin = matches[i];
                if (ReferenceEquals(pin, keeper)) continue;
                mm.RemovePin(pin);
                removed++;
            }
            if (moved || removed > 0)
            {
                if (s_pinUpdateRequiredField == null)
                    s_pinUpdateRequiredField = typeof(Minimap).GetField("m_pinUpdateRequired", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (s_pinUpdateRequiredField != null) s_pinUpdateRequiredField.SetValue(mm, true);
                DouluoPlugin.Log.LogInfo("[Altar] stale minimap pin reconciled: moved=" + (moved ? "True" : "False") + " removed=" + removed);
            }
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // 祭坛外观（2026-12-24 尘拍板）：中心是 Valheim 原版「守护石」(guard_stone) 蓝化克隆，
        // 六环水平同轴套在守护石外、由下到上 十年→百万年，全部环不高于守护石本身（石高 1.613m）。
        // 六环均用 SoulRingVisual.Create 水平圆盘（自带 body+glow 双层、跟随 cfg [魂环] 显示风格，
        // 风格热切由 DdAltarRingTower 0.5s 巡检复用 SoulRingVisual.RefreshFaceStyleOnModel 单源），
        // 几何/动效/蓝化参数单源见 Core.AltarRingTowerRules；六档本体/光晕色统一取 MonsterYear 真源（无祭坛专用色）；
        // 纯本地视觉，无 RPC、无存档字段。
        public static GameObject BuildAltarVisuals(string name, bool natural)
        {
            try
            {
                var root = new GameObject(name);
                root.layer = ResolvePieceLayer();

                // 中心蓝化守护石（2026-12-24 尘拍板）：只取原版 guard_stone prefab 的 LOD0 网格+克隆材质，
                // 不实例化 prefab 子树（无 Ward/领域逻辑/灯光/粒子），只在网格节点上照抄原版同款 MeshCollider 做交互碰撞
                // （2026-12-25 尘拍板）；取不到或异常时告警并降级为仅环塔（不崩不抛）。
                if (!AltarGuardstoneVisual.TryBuild(root.transform, root.layer))
                {
                    DouluoPlugin.Log.LogWarning("[Altar] guardstone model unavailable, ring-only fallback: " + name);
                }

                // 六环同轴竖直一列：索引 0=十年（最下最小） … 5=百万年（最上最大）
                var rings = new Transform[AltarRingTowerRules.TierCount];
                var baseHeights = new float[AltarRingTowerRules.TierCount];
                for (int i = 0; i < AltarRingTowerRules.TierCount; i++)
                {
                    int year = AltarRingTowerRules.YearAt(i);
                    float radius = AltarRingTowerRules.RadiusAt(i);
                    float height = AltarRingTowerRules.HeightAt(i);
                    Color body = MonsterYear.RingBodyColor(year);
                    Color glow = MonsterYear.RingGlowColor(year);

                    var ring = SoulRingVisual.Create(body, glow, radius, i);
                    ring.transform.SetParent(root.transform, false);
                    ring.transform.localPosition = new Vector3(0f, height, 0f);
                    ring.transform.localRotation = Quaternion.identity;
                    // Create 会附带自转/浮沉组件（DdSoulRingSpin）与默认关闭的环绕控制器：
                    // 祭坛六环统一交给 DdAltarRingTower 驱动，停用旧的单环自转浮沉避免互相抢写 localPosition/localRotation。
                    var legacySpin = ring.GetComponent<DdSoulRingSpin>();
                    if (legacySpin != null) legacySpin.enabled = false;
                    rings[i] = ring.transform;
                    baseHeights[i] = height;
                }

                // 环塔动效：绕中心 Y 轴缓慢自转（每档独立转速、越往上越慢不同步）+ 六环同相位轻微上下浮沉（纯本地视觉）
                // 同时 0.5s 巡检复用 SoulRingVisual.RefreshFaceStyleOnModel 热切核心风格
                var tower = root.AddComponent<DdAltarRingTower>();
                tower.Configure(rings, baseHeights);

                var lightGo = new GameObject("altar_tower_light");
                lightGo.transform.SetParent(root.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, AltarRingTowerRules.LightLocalY, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(
                    AltarRingTowerRules.LightColorR,
                    AltarRingTowerRules.LightColorG,
                    AltarRingTowerRules.LightColorB,
                    1f);
                light.range = AltarRingTowerRules.LightRange;
                light.intensity = natural ? AltarRingTowerRules.NaturalLightIntensity : AltarRingTowerRules.PieceLightIntensity;
                light.shadows = LightShadows.None;

                // 不可见交互碰撞：正常路径由守护石视觉子物体上的 MeshCollider 承担（与原版守护石同款网格/大小/形状，
                // 见 AltarGuardstoneVisual.TryBuild）——交互射线（Player.FindHoverObject 的 m_interactMask 含 piece 层）
                // 命中子物体碰撞后由 GetComponentInParent<Interactable>() 找到根上的 DdAwakenAltar。
                // 降级路径：守护石 prefab 取件/构建失败（视觉里找不到任何 Collider）时才退回旧 BoxCollider，保证仍可交互。
                if (root.GetComponentInChildren<Collider>(true) == null)
                {
                    DouluoPlugin.Log.LogWarning("[Altar] guardstone collider missing, box fallback: " + name);
                    var col = root.AddComponent<BoxCollider>();
                    col.center = new Vector3(0f, AltarRingTowerRules.FallbackColliderCenterY, 0f);
                    col.size = new Vector3(AltarRingTowerRules.FallbackColliderSizeXZ, AltarRingTowerRules.FallbackColliderSizeY, AltarRingTowerRules.FallbackColliderSizeXZ);
                    col.isTrigger = false;
                }

                root.AddComponent<DdAwakenAltar>();
                DouluoPlugin.Log.LogInfo("[Altar] visuals built: " + name + " natural=" + natural + " rings=" + AltarRingTowerRules.TierCount + " layer=" + root.layer);
                return root;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] BuildAltarVisuals failed: " + e.Message);
                return null;
            }
        }

        private static int ResolvePieceLayer()
        {
            int piece = LayerMask.NameToLayer("piece");
            if (piece >= 0) return piece;
            DouluoPlugin.Log.LogWarning("[Altar] layer 'piece' missing, falling back to default layer");
            return 0;
        }

        // 端内只读查验（dd_altarcheck）：天然祭坛状态 + StartTemple 距离 + 标点状态
        public static string DescribeState(Player player)
        {
            var sb = new System.Text.StringBuilder();
            Vector3 temple;
            bool hasTemple = TryFindStartTemple(out temple);
            sb.Append("temple=").Append(hasTemple ? temple.ToString("0.0") : "none");

            var altar = GameObject.Find(NaturalObjectName);
            if (altar == null)
            {
                sb.Append(" altar=none");
            }
            else
            {
                sb.Append(" altar=").Append(altar.transform.position.ToString("0.0"));
                if (player != null)
                    sb.Append(" dist=").Append(Vector3.Distance(player.transform.position, altar.transform.position).ToString("0.0"));
            }
            sb.Append(" pin=").Append(s_naturalPinAdded ? "True" : "False");
            sb.Append(" spawned=").Append(s_naturalSpawned ? "True" : "False");
            if (player != null && altar != null)
            {
                bool interactable = altar.GetComponent<DdAwakenAltar>() != null && altar.GetComponentInChildren<Collider>(true) != null;
                sb.Append(" interactable=").Append(interactable ? "True" : "False");
            }
            sb.Append(" hover=\"").Append(L.T("altar_hover")).Append('"');
            // 2026-12-24 环塔改版：只追加 rings=6 字段，既有字段一字不动（dd_altarcheck 回归断言依赖既有子串）
            sb.Append(" rings=").Append(AltarRingTowerRules.TierCount);
            // 2026-12-24 守护石改版：crystal= 字段改为 model=guardstone/none（蓝化守护石模型是否接上），既有字段一字不动
            var guardstone = altar != null ? altar.transform.Find(AltarRingTowerRules.GuardstoneObjectName) : null;
            sb.Append(" model=").Append(guardstone != null ? "guardstone" : "none");
            return sb.ToString();
        }
    }

    // 祭坛六环环塔动效（2026-12-24 尘拍板）：绕中心 Y 轴缓慢自转 + 六环同相位轻微上下浮沉。
    // 2026-12-25 尘拍板：六环各自独立转速（十年最快→百万年最慢），选项 C 追加相邻环转向正负交替（+ − + − + −），浮沉保持同相位；
    // 纯本地视觉：不读写 ZDO、不发 RPC、不存档；不使用玩家身周环的 DdSoulRingOrbitController。
    public class DdAltarRingTower : MonoBehaviour
    {
        private Transform[] _rings;
        private float[] _baseHeights;
        private float _nextStyleRefresh;
        private float _startTime = -1f;

        public void Configure(Transform[] rings, float[] baseHeights)
        {
            _rings = rings;
            _baseHeights = baseHeights;
            _startTime = -1f;
        }

        void Update()
        {
            if (_rings == null) return;
            float t = Time.time;
            // 自转起点基准：组件启动首帧记 0°（从 BuildAltarVisuals 的 localRotation=identity 起转，首帧不瞬移）
            if (_startTime < 0f) _startTime = t;
            float elapsed = t - _startTime;
            // cfg [魂环] 显示风格热切：复用 SoulRingVisual 既有单源入口（与地面掉落盘同一套），≤0.5s 生效
            if (t >= _nextStyleRefresh)
            {
                _nextStyleRefresh = t + AltarRingTowerRules.StyleRefreshIntervalSeconds;
                for (int i = 0; i < _rings.Length; i++)
                {
                    var ring = _rings[i];
                    if (ring == null) continue;
                    SoulRingVisual.RefreshFaceStyleOnModel(ring.gameObject);
                }
            }
            float yOffset = AltarRingTowerRules.BobOffsetAt(t);
            for (int i = 0; i < _rings.Length; i++)
            {
                var ring = _rings[i];
                if (ring == null) continue;
                float baseY = (_baseHeights != null && i < _baseHeights.Length) ? _baseHeights[i] : 0f;
                Vector3 p = ring.localPosition;
                p.x = 0f;
                p.z = 0f;
                p.y = baseY + yOffset;
                ring.localPosition = p;
                // 每环按自己那一档的转速/转向算自转角（不同环不同步、越往上越慢、相邻反向）；i>=TierCount 的兜底不参与（环数恒=6）
                int tier = i < AltarRingTowerRules.TierCount ? i : AltarRingTowerRules.TierCount - 1;
                ring.localRotation = Quaternion.Euler(0f, AltarRingTowerRules.SpinAngleAt(tier, elapsed), 0f);
            }
        }
    }
}
