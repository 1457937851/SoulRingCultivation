using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // Stage D（2026-12-20）：持续无实体效果 `damage_redirect`（荆棘领域 / 工坊领域）的常驻法阵宿主。
    //
    // 为什么需要：DamageRedirectRuntime 只有 per-SoulState 单槽 Profile，没有常驻实体；
    // 荆棘领域此前既没有法阵也没有外圈。本组件在本地玩家身上跟随一个独立宿主 GO：
    //   · 法阵 = ZoneCircleVfx.Spawn(transform, radius, "zone", element)（领域全套：骨架双层+日月+徽章）；
    //   · 外圈 = DdZoneBoundaryVfx.Spawn(transform, radius, outerColor)（魂环年份色；skill 拿不到回退元素色）；
    //   · 半径 = profile.RadiusMeters 原样吃（DamageRedirectRuntime 的 TryRedirect 消费同一字段，禁再乘倍率）；
    //   · 元素色单源 = SkillProjectiles.ElementColor(元素串)；元素串由 Register 调用点传入（ctx.Element 优先）。
    //
    // 生命周期：
    //   · Register 成功且本地玩家 → EnsureFor 建/更新（半径/元素/环年份变化才重建，同参数重登记只续期）；
    //   · ClearFor 摘档 / ClearAll 退世界 → NotifyProfileRemoved / CloseActive 立即收尾（幂等）；
    //   · Update 每帧零分配轮询：玩家缺失/非本地/死亡/换魂/档案消失/到期 → Close：
    //     法阵 BeginFade()（0.5s 淡出、脱离宿主自毁）、外圈子件 Destroy、宿主 GO Destroy。
    // ============================================================================================
    public sealed class DdDamageRedirectAura : MonoBehaviour
    {
        private static DdDamageRedirectAura s_active;

        private Player _player;
        private SoulState _soul;
        private float _radiusMeters;
        private string _element = "";
        private int _ringYear;
        private string _skillId = "";
        private ZoneCircleVfx _circle;
        private DdZoneBoundaryVfx _boundary;
        private bool _closed;

        /// <summary>当前是否有常驻法阵（只读探针）。</summary>
        public static bool HasActiveAura
        {
            get { return s_active != null; }
        }

        /// <summary>
        /// Register 成功后的视觉接入口（仅本地玩家；试放抑制门已由 Register 早退把关）。
        /// 已有同玩家同 soul 的 aura ⇒ 更新（需要时重建）；无则新建宿主 GO。
        /// </summary>
        public static void EnsureFor(Player player, SoulState soul, float radiusMeters, string element, int ringYear, string skillId)
        {
            if (player == null || soul == null) return;
            if (player != Player.m_localPlayer) return;
            if (!DamageRedirectAuraRules.IsUsableRadius(radiusMeters)) return;

            string normalizedElement = element ?? "";
            if (s_active != null)
            {
                if (ReferenceEquals(s_active._soul, soul) && s_active._player == player)
                {
                    s_active.ApplyProfile(radiusMeters, normalizedElement, ringYear, skillId);
                    return;
                }
                s_active.Close();
            }

            var host = new GameObject("dd_damage_redirect_aura");
            host.transform.position = player.transform.position;
            var aura = host.AddComponent<DdDamageRedirectAura>();
            aura._player = player;
            aura._soul = soul;
            aura._radiusMeters = radiusMeters;
            aura._element = normalizedElement;
            aura._ringYear = ringYear;
            aura._skillId = skillId ?? "";
            aura.BuildVisuals();
            s_active = aura;
        }

        /// <summary>ClearFor 摘档通知：只收与本次摘档 soul 匹配的 aura（幂等，轮询兜底仍在）。</summary>
        public static void NotifyProfileRemoved(SoulState soul)
        {
            if (s_active == null) return;
            if (soul == null || ReferenceEquals(s_active._soul, soul)) s_active.Close();
        }

        /// <summary>ClearAll 退世界通知：无条件收当前 aura（幂等）。</summary>
        public static void CloseActive()
        {
            if (s_active != null) s_active.Close();
        }

        private void ApplyProfile(float radiusMeters, string element, int ringYear, string skillId)
        {
            if (_closed) return;
            if (!DamageRedirectAuraRules.IsUsableRadius(radiusMeters))
            {
                Close();
                return;
            }
            if (!DamageRedirectAuraRules.NeedsRebuild(_radiusMeters, _element, _ringYear, _skillId, radiusMeters, element, ringYear, skillId))
                return;
            _radiusMeters = radiusMeters;
            _element = element;
            _ringYear = ringYear;
            _skillId = skillId ?? "";
            RetireVisuals();
            BuildVisuals();
        }

        private void BuildVisuals()
        {
            if (_circle == null)
            {
                _circle = ZoneCircleVfx.Spawn(transform, _radiusMeters, DamageRedirectAuraRules.ZoneKind, _element);
            }
            if (_circle != null && _boundary == null)
            {
                Color elementColor = SkillProjectiles.ElementColor(_element);
                Color outerColor = elementColor;
                if (_ringYear > 0 && ZoneCircleRules.TryOuterRingColor(_ringYear, out float r, out float g, out float b))
                {
                    outerColor = new Color(r, g, b, elementColor.a);
                }
                _boundary = DdZoneBoundaryVfx.Spawn(transform, _radiusMeters, outerColor);
            }
        }

        private void RetireVisuals()
        {
            if (_circle != null)
            {
                _circle.BeginFade();
                _circle = null;
            }
            if (_boundary != null)
            {
                Destroy(_boundary.gameObject);
                _boundary = null;
            }
        }

        void Update()
        {
            if (_closed) return;

            bool playerMissing = _player == null;
            bool notLocalPlayer = _player != null && Player.m_localPlayer != _player;
            bool playerDead = _player != null && _player.IsDead();
            bool soulChanged = _soul == null
                || (SoulState.Local != null && !ReferenceEquals(SoulState.Local, _soul));
            if (DamageRedirectAuraRules.ShouldClose(playerMissing, notLocalPlayer, playerDead, soulChanged))
            {
                Close();
                return;
            }

            transform.position = _player.transform.position;

            DamageRedirectView view;
            if (!DamageRedirectRuntime.TryGetActiveFor(_player, _soul, out view))
            {
                Close();
                return;
            }
            if (DamageRedirectAuraRules.NeedsRebuild(_radiusMeters, _element, _ringYear, _skillId, view.RadiusMeters, view.Element, view.RingYear, view.SkillId))
            {
                ApplyProfile(view.RadiusMeters, view.Element, view.RingYear, view.SkillId);
            }
        }

        /// <summary>收尾（幂等）：法阵走 0.5s 淡出尾（脱离宿主自毁）、外圈子件与宿主 GO 销毁。</summary>
        public void Close()
        {
            if (_closed) return;
            _closed = true;
            if (s_active == this) s_active = null;
            RetireVisuals();
            if (gameObject != null) Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (s_active == this) s_active = null;
            if (_closed) return;
            _closed = true;
            // 外部销毁（场景卸载/宿主被连带销毁）：子物体随宿主一起销毁，材质由子组件 OnDestroy 释放。
            _circle = null;
            _boundary = null;
        }
    }
}
