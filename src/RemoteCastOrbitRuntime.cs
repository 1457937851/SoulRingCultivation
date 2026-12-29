using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Wave 3（kind 6 `OrbitBlades` 的**零新包**方案）：远端环绕飞剑重建。
    /// <para>
    /// 方案：**不发任何事件包** —— 远端在收到引导技的 Cast 快照（<c>PlayRemoteCastVisual</c>）时，
    /// 用本机定义库同源查到的执行计划（<c>SkillPrimitiveRunner.TryGetPlan</c>）自建一圈环绕剑
    /// （<see cref="DdOrbitVisual.InitRemote"/>）；结束沿用既有 AreaEnd 通知（<c>RPC_SkillCastVisualEx</c>），
    /// 外加时长兜底 / 施法者死亡或离场 / 退世界清场。
    /// </para>
    /// <para>
    /// 蓄力齐放（charge_release=1）的剑数由 Core 纯函数
    /// <see cref="SkillChargeReleaseRules.EstimateChargeVisualCount"/> 按 elapsed 估算
    /// （相位误差上限 = 1 tick ≈ 0.5s，方向为「远端比本地早/晚一拍」——已接受的观感偏差）。
    /// </para>
    /// <para>
    /// 纪律：**零 catch**（Gate b 红线）、纯表现（不结算 / 不碰撞 / 不碰命中作用域 / 不写 ZDO）、
    /// **不读本机玩家**（本机施法者的自收回环由 <c>RPC_SkillCastVisualEx</c> 更早处挡掉；这里只判 caster 非空）。
    /// 剑造型走 <c>allowLocalHeldWeapon:false</c>（绝不克隆接收端玩家的手持武器）。
    /// </para>
    /// </summary>
    public static class RemoteCastOrbitRuntime
    {
        private static readonly List<DdRemoteOrbitVisual> s_live = new List<DdRemoteOrbitVisual>();

        /// <summary>当前存活远端环绕件数（只读；探针 / 测试用）。</summary>
        public static int LiveCount { get { return s_live.Count; } }

        /// <summary>
        /// 按一次引导技 Cast 起一圈远端环绕剑。返回 false = 不画（场景未就绪 / 非法 zone / 非引导环绕技 / 计划查不到）。
        /// <paramref name="zoneKind"/> 必须是 <c>SkillCastRangeRules.ZoneKindChannel</c>（引导专用；领域/陷阱不画环绕）。
        /// <paramref name="color"/> 为发送端抽签元素色；<paramref name="casterSoulId"/> 为发送者视觉 ZDO 镜像的武魂。
        /// </summary>
        public static bool TryRegister(long senderPeer, int zoneId, Player caster, string skillId, Color color,
            int zoneKind, float zoneDuration, string casterSoulId)
        {
            if (ZNetScene.instance == null || caster == null) return false;
            if (zoneId == 0) return false;
            if (SkillCastRangeRules.NormalizeZoneKind(zoneKind) != SkillCastRangeRules.ZoneKindChannel) return false;
            if (!(zoneDuration > 0f) || float.IsNaN(zoneDuration) || float.IsInfinity(zoneDuration)) return false;

            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skillId, out plan)) return false;
            if (plan == null || plan.Delivery == null) return false;
            // 非环绕引导零开销（判据单源 = SkillOrbitVisualRules.IsEnabled，与本机同一把尺）
            if (!SkillOrbitVisualRules.IsEnabled(plan.Delivery)) return false;

            // 同 (sender, zoneId) 重入：先收掉旧件（不叠两圈剑）
            EndRemoteZone(senderPeer, zoneId);

            var go = new GameObject("dd_remote_orbit_visual");
            var visual = go.AddComponent<DdOrbitVisual>();
            visual.InitRemote(caster, plan.Delivery, color, casterSoulId);
            var handle = go.AddComponent<DdRemoteOrbitVisual>();
            handle.Init(senderPeer, zoneId, visual, caster, plan.Delivery, zoneDuration);
            s_live.Add(handle);
            return true;
        }

        /// <summary>
        /// 区域结束通知（AreaEnd）：让环绕件走本地同款收尾（<see cref="DdOrbitVisual.BeginRelease"/>，0.25s 后自毁）。
        /// 幂等：未登记 ⇒ 返回 false。
        /// </summary>
        public static bool EndRemoteZone(long senderPeer, int zoneId)
        {
            bool found = false;
            for (int i = s_live.Count - 1; i >= 0; i--)
            {
                DdRemoteOrbitVisual h = s_live[i];
                if (h == null)
                {
                    s_live.RemoveAt(i);
                    continue;
                }
                if (h.SenderPeer != senderPeer || h.ZoneId != zoneId) continue;
                s_live.RemoveAt(i);
                h.Retire();
                found = true;
            }
            return found;
        }

        internal static void Unregister(DdRemoteOrbitVisual handle)
        {
            if (handle == null) return;
            s_live.Remove(handle);
        }

        /// <summary>退世界清场：销毁全部存活环绕件并清空账本。</summary>
        public static void ResetOnExitWorld()
        {
            for (int i = 0; i < s_live.Count; i++)
            {
                DdRemoteOrbitVisual h = s_live[i];
                if (h != null) UnityEngine.Object.Destroy(h.gameObject);
            }
            s_live.Clear();
        }
    }

    /// <summary>
    /// 远端环绕件宿主（纯表现）：每帧判施法者存活 / 时长兜底，并按 elapsed 估算蓄力剑数喂给
    /// <see cref="DdOrbitVisual.SetCount"/>。环绕位置/朝向数学全在 <see cref="DdOrbitVisual"/> + Core。
    /// </summary>
    public sealed class DdRemoteOrbitVisual : MonoBehaviour
    {
        private DdOrbitVisual _visual;
        private Player _caster;
        private bool _chargeRelease;
        private float _tickInterval;
        private int _countPerTick;
        private float _duration;
        private float _spawnAt;
        private long _senderPeer;
        private int _zoneId;
        private bool _retired;

        /// <summary>发送者 peer（与 <see cref="ZoneId"/> 一起作唯一键，AreaEnd 配对用）。</summary>
        public long SenderPeer { get { return _senderPeer; } }

        /// <summary>区域编号（与 <see cref="SenderPeer"/> 一起作唯一键）。</summary>
        public int ZoneId { get { return _zoneId; } }

        public void Init(long senderPeer, int zoneId, DdOrbitVisual visual, Player caster, DeliveryPlan delivery, float duration)
        {
            _senderPeer = senderPeer;
            _zoneId = zoneId;
            _visual = visual;
            _caster = caster;
            _chargeRelease = delivery != null && delivery.ChargeRelease;
            _tickInterval = delivery != null ? delivery.TickInterval : 0f;
            _countPerTick = delivery != null ? delivery.Count : 0;
            _duration = duration;
            _spawnAt = Time.time;
        }

        /// <summary>区域结束：走本地同款收尾（0.25s 过渡窗后自毁，见 <see cref="DdOrbitVisual.BeginRelease"/>）。</summary>
        public void Retire()
        {
            if (_retired) return;
            _retired = true;
            if (_visual != null)
            {
                _visual.BeginRelease();
                return;
            }
            Destroy(gameObject);
        }

        void Update()
        {
            if (_retired) return;
            if (ZNetScene.instance == null) { Destroy(gameObject); return; }
            if (_caster == null || _caster.IsDead()) { Destroy(gameObject); return; }

            float elapsed = Time.time - _spawnAt;
            // 时长兜底：AreaEnd 未达（丢包 / 施法端异常退出）也要收，不留永久漂浮的剑
            if (_duration > 0f && elapsed >= _duration + 0.5f) { Destroy(gameObject); return; }

            if (_chargeRelease && _visual != null)
            {
                _visual.SetCount(SkillChargeReleaseRules.EstimateChargeVisualCount(elapsed, _tickInterval, _countPerTick));
            }
        }

        void OnDestroy()
        {
            RemoteCastOrbitRuntime.Unregister(this);
        }
    }
}
