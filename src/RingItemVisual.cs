using System;
using UnityEngine;

namespace DouluoDalu
{
    // 地面魂环视觉装饰 + 120s 自动消散计时（占用期间暂停）与禁自动拾取同步
    public class DdRingItemDecorator : MonoBehaviour
    {
        private float s_next;

        void Update()
        {
            if (Time.time < s_next) return;
            s_next = Time.time + 0.5f;
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                float now = SoulRing.NetNow();
                var items = UnityEngine.Object.FindObjectsByType<ItemDrop>(FindObjectsSortMode.None);
                for (int i = 0; i < items.Length; i++)
                {
                    var it = items[i];
                    if (it == null || SoulRing.IsGroundDropConsumed(it)) continue;
                    var data = it.m_itemData;
                    if (data == null || data.m_customData == null || !data.m_customData.ContainsKey(SoulRing.YearKey)) continue;

                    bool rawGroundRing = SoulRing.IsGroundRawRing(it);
                    if (rawGroundRing)
                    {
                        if (it.m_autoPickup) it.m_autoPickup = false;
                        var nv = it.GetComponent<ZNetView>();
                        if (nv != null && nv.IsValid() && nv.IsOwner())
                        {
                            var sm = SoulRing.ReadLootState(it);
                            if (sm.ShouldDespawn(now))
                            {
                                DouluoPlugin.Log.LogInfo("[Coop] Ground ring despawned after " + sm.DespawnSeconds.ToString("0") + "s elapsed=" + sm.ElapsedGroundSeconds.ToString("0.0"));
                                SoulRing.ConsumeAndDestroyGroundDrop(it);
                                continue;
                            }
                            SoulRing.WriteLootState(it, sm);
                        }
                    }

                    if (Vector3.Distance(it.transform.position, p.transform.position) > 45f) continue;
                    DdRingItemBodyVisual.ApplyOnce(it); // 本体材质换档兜底（判空+幂等），0.5s 巡检
                    var ringModel = it.transform.Find("dd_soul_ring_model");
                    if (ringModel != null)
                    {
                        // 显示风格热切换：F1 切 [魂环] 显示风格 后，地上**已有**的魂环盘在 ≤0.5s 内换成对应族
                        //（新版=完整版魔法阵盘 / 经典=旧面纹盘 / 素阵=素阵盘），不用等重掉一颗。
                        // 只重设盘面两张 mainTexture（引用比较幂等，同风格时零写入）；本体 torus 材质、年份文字、
                        // 万年光晕由 DdRingItemBodyVisual 按年份档管，这里不碰。
                        SoulRingVisual.RefreshFaceStyleOnModel(ringModel.gameObject);
                        continue; // 幂等哨兵：模型已存在 → 不重复生成（旧 halo 已停建）
                    }
                    int year = SoulRing.RingYear(data);
                    if (year <= 0) continue;

                    // 工单 10 停建旧 3-torus+disc halo（地面“一坨”特效根因）；工单 06 起物品本体为程序化环网格，
                    // 此处只补双层符文盘 y=0.9 + 年份文字 y=2.0（本体环网格由 DdRingItemBodyVisual 按年份换档）
                    var model = SoulRingVisual.Create(year, 0.70f);
                    model.transform.SetParent(it.transform, false);
                    model.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                    SoulRingVisual.CreateYearLabel(it.transform, year, MonsterYear.HudTierColor(year), 2.0f, 0.0055f);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[RingDecorator] Update failed: " + e.Message);
            }
        }
    }

    // 掉落魂环物品本体视觉：Start 时按年份把 attach/model 的 MeshRenderer.sharedMaterial 换成对应档位共享材质。
    // 只换指针、绝不写共享材质属性（防污染同档全实例）；绝不在 Awake 读年份——
    // DropItem 先 Instantiate 后赋 m_itemData，Awake 期是 prefab 默认空数据。
    public class DdRingItemBodyVisual : MonoBehaviour
    {
        private ItemDrop m_drop;
        private int m_appliedYear;
        private float m_firstTry;
        private float m_nextRetry;
        private bool m_warned;
        private bool m_warnedYear;
        private bool m_warnedMat;
        private MeshRenderer m_glowRenderer;

        void Start()
        {
            m_drop = GetComponent<ItemDrop>();
            m_firstTry = Time.time;
            m_nextRetry = Time.time + 0.25f;
            Refresh();
        }

        void Update()
        {
            // 未 applied 时 ≤3s 内 0.25s 间隔自愈重试（远端 ZDO 年份可能迟到）
            if (m_appliedYear > 0) return;
            if (Time.time < m_nextRetry) return;
            m_nextRetry = Time.time + 0.25f;
            if (Time.time - m_firstTry > 3f) return;
            Refresh();
        }

        public bool Refresh()
        {
            if (m_appliedYear > 0) return true;
            if (m_drop == null) m_drop = GetComponent<ItemDrop>();
            if (m_drop == null || m_drop.m_itemData == null) return false;
            int year = SoulRing.RingYear(m_drop.m_itemData);
            if (year <= 0)
            {
                if (!m_warnedYear)
                {
                    m_warnedYear = true;
                    DouluoPlugin.Log.LogWarning("[RingItemBody] year unavailable (m_itemData null or not a ring)");
                }
                return false;
            }
            var mr = FindBodyRenderer();
            if (mr == null)
            {
                if (!m_warned)
                {
                    m_warned = true;
                    DouluoPlugin.Log.LogWarning("[RingItemVisual] body MeshRenderer not found on attach/model");
                }
                return false;
            }
            var mat = ProcAssets.GetOrCreateSoulRingItemMaterial(year);
            if (mat == null)
            {
                if (!m_warnedMat)
                {
                    m_warnedMat = true;
                    DouluoPlugin.Log.LogWarning("[RingItemBody] material build failed year=" + year);
                }
                return false;
            }
            mr.sharedMaterial = mat;
            m_appliedYear = year;
            bool glowOn = ApplyBodyGlow(year);
            DouluoPlugin.Log.LogInfo("[RingItemBody] applied year=" + year
                + " tier=" + MonsterScalingRules.RingTierIndex(year)
                + " glow=" + (glowOn ? "on" : "off")
                + " mat=" + (mat.shader != null ? mat.shader.name : "null")
                + " renderer=" + (mr.name ?? "null"));
            return true;
        }

        // 万年黑档（tier 3）才显本体加色光晕；其余五档关闭光晕渲染器。幂等：只缓存指针 + 开关 enabled，
        // 不重复建节点、不写共享材质属性（prefab 期已建好 dd_soul_ring_body_glow 子节点与共享材质）。
        private bool ApplyBodyGlow(int year)
        {
            if (m_glowRenderer == null) m_glowRenderer = FindGlowRenderer();
            bool want = MonsterScalingRules.RingBodyHasGlow(year);
            if (m_glowRenderer != null)
            {
                if (m_glowRenderer.enabled != want) m_glowRenderer.enabled = want;
            }
            else if (want)
            {
                DouluoPlugin.Log.LogWarning("[RingItemBody] glow node missing on black tier (attach/model/dd_soul_ring_body_glow), body only");
            }
            return want;
        }

        private MeshRenderer FindGlowRenderer()
        {
            var model = transform.Find("attach/model");
            if (model == null) return null;
            var glow = model.Find("dd_soul_ring_body_glow");
            if (glow == null) return null;
            return glow.GetComponent<MeshRenderer>();
        }

        private MeshRenderer FindBodyRenderer()
        {
            var model = transform.Find("attach/model");
            if (model == null) return null;
            return model.GetComponent<MeshRenderer>();
        }

        // 装饰器 0.5s 巡检兜底：判空 + 幂等；对无本组件的极早期 Amber-fallback 残留实例做廉价保险。
        public static void ApplyOnce(ItemDrop it)
        {
            if (it == null) return;
            var comp = it.GetComponent<DdRingItemBodyVisual>();
            if (comp != null)
            {
                if (comp.m_appliedYear <= 0) comp.Refresh();
                return;
            }
            HideLegacyAmberModel(it);
        }

        // 极早期 JotunnItems 回退到原版 Amber prefab 的残留实例（名字以 Amber 开头）：
        // 禁用其琥珀本体渲染（保留碰撞体，悬停/拾取/存箱依赖它），由装饰器悬浮符文盘兜底环视觉。
        private static void HideLegacyAmberModel(ItemDrop it)
        {
            if (it == null || it.name == null || !it.name.StartsWith("Amber")) return;
            var model = it.transform.Find("attach/model");
            if (model == null) return;
            var mr = model.GetComponent<MeshRenderer>();
            if (mr != null && mr.enabled)
            {
                mr.enabled = false;
                DouluoPlugin.Log.LogInfo("[RingItemVisual] legacy Amber body renderer hidden (collider kept): " + it.name);
            }
        }
    }
}
