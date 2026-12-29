using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 常驻领域 · 旋转法阵特效（Slice 4a）—— 飘落粒子层（只给「领域」，不给陷阱/引导）。
    //
    // 形态（设计定稿 §3.5）：像下雪一样从上往下落 —— 在领域真实半径内、约 4~6m 高处水平随机出生，
    // 慢速下落 + 轻微左右摆，落地即消亡（槽位回收重生）；水平锁在真实半径内（不越界）。
    // 实现路线：代码驱动小对象（每槽一个共享单位圆盘 + 共享贴图，全发射器一份实例材质），
    // **不用 Unity ParticleSystem**（全仓无 AddComponent<ParticleSystem> 先例）。
    //
    // 数量配额（Q3）：每域 = ZoneCircleRules.PerZoneParticleCount(活动粒子域数)
    //   （= clamp(floor(60 / max(1,n)), 1, 20)）；活动账本 = 本类自己的静态表 s_live（不动 DdPersistentZone.s_live）。
    //   配额变化时只开关槽位（_activeQuota），不新建/销毁对象（Update 零分配）。
    //
    // 生命周期：挂宿主子节点（宿主销毁即亡）；无独立 TTL（不 expireAt / 不 Invoke / 不排 Destroy(gameObject, t)）；
    //   SetShown(bool) 消费宿主同一份 suspended 布尔（禁第二份距离判定）；OnDestroy 释放本发射器的实例材质。
    //   本文件零 catch（Gate b catch 双棘轮：白名单外零容忍）。
    // ============================================================================================

    /// <summary>领域法阵飘落粒子发射器（单实例管 N 小光点；元素色由调用方传入）。</summary>
    public sealed class ZoneCircleParticles : MonoBehaviour
    {
        /// <summary>活动粒子域账本（只计本类实例；用于全场上限 60 摊薄配额）。</summary>
        private static readonly List<ZoneCircleParticles> s_live = new List<ZoneCircleParticles>(8);

        private Material _mat;
        private float _radius;
        private bool _shown = true;
        private int _activeQuota;

        private Transform[] _slots;
        private MeshRenderer[] _renderers;
        private float[] _baseX;
        private float[] _baseZ;
        private float[] _heights;
        private float[] _fallSpeeds;
        private float[] _phases;

        /// <summary>当前生效的每域配额（探针，随活动域数变化）。</summary>
        public int ProbeActiveQuota { get { return _activeQuota; } }
        /// <summary>当前显隐态（探针）。</summary>
        public bool ProbeShown { get { return _shown; } }
        /// <summary>槽位总数（= ZoneCircleRules.ParticlesPerZone，探针）。</summary>
        public int ProbeSlotCount { get { return _slots != null ? _slots.Length : 0; } }

        /// <summary>
        /// 在宿主下建粒子发射器（只给领域；调用方已判 cfg 开关与 !_triggerOnEnter）。
        /// </summary>
        /// <param name="host">宿主 transform（领域宿主；粒子作为其子节点，随宿主销毁连坐）。</param>
        /// <param name="radius">领域真实半径（原样吃；粒子出生与摆动水平锁在半径内）。</param>
        /// <param name="color">元素色 tint（调用方取表现色单源；粒子本身不再查色表）。</param>
        public static ZoneCircleParticles Spawn(Transform host, float radius, Color color)
        {
            if (host == null) return null;
            if (radius <= 0f) return null;

            var go = new GameObject("dd_zone_circle_particles");
            go.transform.SetParent(host, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var c = go.AddComponent<ZoneCircleParticles>();
            c._radius = radius;
            Material mat = SoulRingVisual.CreateTintedDiscMaterial(color, ZoneCircleTextureLibrary.GetParticleDotTexture());
            c._mat = mat;
            Mesh sharedMesh = SoulRingVisual.GetUnitDiscMesh();
            int count = ZoneCircleRules.ParticlesPerZone;
            c._slots = new Transform[count];
            c._renderers = new MeshRenderer[count];
            c._baseX = new float[count];
            c._baseZ = new float[count];
            c._heights = new float[count];
            c._fallSpeeds = new float[count];
            c._phases = new float[count];
            float dotScale = ZoneCircleRules.ParticleDotScaleMeters;
            for (int i = 0; i < count; i++)
            {
                var slotGo = new GameObject("p" + i);
                slotGo.transform.SetParent(go.transform, false);
                slotGo.transform.localRotation = Quaternion.identity;
                slotGo.transform.localScale = new Vector3(dotScale, dotScale, dotScale);
                var mf = slotGo.AddComponent<MeshFilter>();
                mf.sharedMesh = sharedMesh;
                var mr = slotGo.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (mat != null) mr.sharedMaterial = mat;
                mr.enabled = false;
                c._slots[i] = slotGo.transform;
                c._renderers[i] = mr;
                c._heights[i] = -1f;   // 未初始化：首次激活配额时 Respawn
            }
            s_live.Add(c);
            return c;
        }

        /// <summary>挂起联动（消费宿主同一份 suspended 布尔）：幂等；只切各槽 renderer.enabled，不销毁/不重建。</summary>
        public void SetShown(bool shown)
        {
            if (_shown == shown) return;
            _shown = shown;
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                bool on = _shown && i < _activeQuota;
                if (_renderers[i] != null) _renderers[i].enabled = on;
            }
        }

        private void ApplyQuota(int quota)
        {
            _activeQuota = quota;
            for (int i = 0; i < _renderers.Length; i++)
            {
                bool on = i < quota;
                if (on && _heights[i] <= 0f) Respawn(i);
                if (_renderers[i] != null) _renderers[i].enabled = on && _shown;
            }
        }

        private void Respawn(int i)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float rr = Mathf.Sqrt(Random.Range(0f, 1f)) * _radius * ZoneCircleRules.ParticleInnerRadiusFactor;
            _baseX[i] = Mathf.Cos(ang) * rr;
            _baseZ[i] = Mathf.Sin(ang) * rr;
            _heights[i] = Random.Range(ZoneCircleRules.ParticleSpawnHeightMinMeters, ZoneCircleRules.ParticleSpawnHeightMaxMeters);
            _fallSpeeds[i] = Random.Range(ZoneCircleRules.ParticleFallSpeedMinMetersPerSecond, ZoneCircleRules.ParticleFallSpeedMaxMetersPerSecond);
            _phases[i] = Random.value;
            Transform slot = _slots[i];
            if (slot != null)
            {
                Vector3 pos = slot.localPosition;
                pos.x = _baseX[i];
                pos.y = _heights[i];
                pos.z = _baseZ[i];
                slot.localPosition = pos;
            }
        }

        void Update()
        {
            int quota = ZoneCircleRules.PerZoneParticleCount(s_live.Count);
            if (quota != _activeQuota)
            {
                ApplyQuota(quota);
            }
            if (!_shown) return;

            float dt = Time.deltaTime;
            float now = Time.time;
            float radiusSq = _radius * _radius;
            for (int i = 0; i < _activeQuota; i++)
            {
                float h = _heights[i] - _fallSpeeds[i] * dt;
                if (h <= 0f)
                {
                    Respawn(i);
                    continue;
                }
                _heights[i] = h;
                float sway = Mathf.Sin((now * ZoneCircleRules.ParticleSwayHz + _phases[i]) * 2f * Mathf.PI)
                    * ZoneCircleRules.ParticleSwayAmplitudeMeters;
                float x = _baseX[i] + sway;
                float z = _baseZ[i];
                float sq = x * x + z * z;
                if (sq > radiusSq)
                {
                    float fit = _radius / Mathf.Sqrt(sq);
                    x *= fit;
                    z *= fit;
                }
                Transform slot = _slots[i];
                if (slot != null)
                {
                    Vector3 pos = slot.localPosition;
                    pos.x = x;
                    pos.y = h;
                    pos.z = z;
                    slot.localPosition = pos;
                }
            }
        }

        void OnDestroy()
        {
            s_live.Remove(this);
            // 实例材质必须显式释放（共享贴图/圆盘网格是只读缓存，不在此销毁）
            if (_mat != null) { Destroy(_mat); _mat = null; }
        }
    }
}
