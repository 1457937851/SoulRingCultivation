using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Boss 真身视觉补充批：S07 槽1 陨石雨远端重建（kind 7 BossMeteorStrike，零新 RPC）。
    /// <para>
    /// 一包 = 一颗落点（含同波错峰 delay）：收包即画本机同款落点预告（`DdMeteorStrike.BuildTelegraphVisual`）
    /// + 预告扩散环（`DdNovaRing` 1.8 / FallSeconds+0.35）+ 下落岩块（`DdMeteorStrike.BuildMeteorRock`，
    /// 先等 delay、再按与本地同式的高度/自转下落），落地帧播 `fx_fader_meteor_hit` + `vfx_HitSparks` +
    /// 冲击环（`DdNovaRing` 2.6 / 0.45）后销毁整件（子件材质回收组件随销毁释放实例材质）。
    /// </para>
    /// <para>
    /// 纪律：零 catch；纯表现（不结算伤害 / 不碰撞 / 不碰 ZDO / 绝不读本机玩家或相机）；
    /// 施法者中途死亡 ⇒ 与本机 `CancelPending` 同口径取消（不播落地），退世界由 `ResetOnExitWorld` 清场。
    /// </para>
    /// </summary>
    public static class RemoteCastBossMeteorRuntime
    {
        private static readonly List<DdRemoteBossMeteorRock> s_live = new List<DdRemoteBossMeteorRock>();

        public static int LiveCount { get { return s_live.Count; } }

        /// <summary>
        /// 收包入口（RemoteCastFxRuntime.OnRpc 分派；自收守卫已在分派之前做过）。
        /// 判空早退：记录 / ZNetScene 不在 ⇒ false，不崩不抛。
        /// </summary>
        public static bool Register(SkillFxBossMeteorStrike m, Player caster)
        {
            if (m == null) return false;
            if (ZNetScene.instance == null) return false;
            Vector3 target = ToVec(m.Target);
            float r, g, b;
            SkillFxEventRules.UnpackRgb(m.Rgb & 0xFFFFFF, out r, out g, out b);
            Color color = new Color(r, g, b, 1f);

            var root = new GameObject("dd_remote_boss_meteor");
            root.transform.position = target;

            // 与本机同一套程序化外观：直接复用 DdMeteorStrike 的两个构建器（Cube body + glow 方块、落点辉光球），
            // 不另写第二份颜色/尺寸（防观感漂移，零行为变更）。
            GameObject telegraph = DdMeteorStrike.BuildTelegraphVisual(target, color, root.transform);
            DdNovaRing.Spawn(target, color, BossMeteorStrikeFxRules.TelegraphRingRadiusMeters,
                m.FallSeconds + BossMeteorStrikeFxRules.TelegraphRingExtraSeconds);

            GameObject rock = DdMeteorStrike.BuildMeteorRock(target);
            rock.transform.SetParent(root.transform, true);

            var host = root.AddComponent<DdRemoteBossMeteorRock>();
            host.Init(caster, target, color, m.FallSeconds, m.DelaySeconds, telegraph, rock);
            s_live.Add(host);
            return true;
        }

        internal static void Untrack(DdRemoteBossMeteorRock host)
        {
            if (host != null) s_live.Remove(host);
        }

        /// <summary>退世界清场：销毁全部存活落点宿主（连带其预告/岩块子件与材质回收）并清表。</summary>
        public static void ResetOnExitWorld()
        {
            for (int i = s_live.Count - 1; i >= 0; i--)
            {
                DdRemoteBossMeteorRock host = s_live[i];
                if (host != null) Object.Destroy(host.gameObject);
            }
            s_live.Clear();
        }

        private static Vector3 ToVec(DdVec3 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }
    }

    /// <summary>
    /// 单颗远端陨石落点宿主（挂在 root 上；预告球与岩块均为 root 子件）。
    /// 本地/远端时间轴对齐：收包时刻 = 本机 SpawnWave 时刻；delay = i × MeteorPerRockStaggerSeconds；
    /// 下落进度/高度/自转全部取 Core <see cref="BossMeteorStrikeFxRules"/> 与本机同式。
    /// </summary>
    public sealed class DdRemoteBossMeteorRock : MonoBehaviour
    {
        private Player _caster;
        private Vector3 _target;
        private Color _color;
        private float _fallSeconds;
        private float _delaySeconds;
        private float _startedAt;
        private GameObject _telegraph;
        private GameObject _rock;
        private bool _landed;

        public void Init(Player caster, Vector3 target, Color color, float fallSeconds, float delaySeconds,
            GameObject telegraph, GameObject rock)
        {
            _caster = caster;
            _target = target;
            _color = color;
            _fallSeconds = fallSeconds > 0f ? fallSeconds : BossMeteorStrikeFxRules.DefaultFallSeconds;
            _delaySeconds = delaySeconds > 0f ? delaySeconds : 0f;
            _startedAt = Time.time;
            _telegraph = telegraph;
            _rock = rock;
            _landed = false;
        }

        void Update()
        {
            if (_landed) return;
            if (ZNetScene.instance == null)
            {
                Destroy(gameObject);
                return;
            }
            // 本机 DdMeteorStrike.Update：caster 死亡 ⇒ CancelPending（销毁未落地岩块与预告，不播落地）
            if (_caster != null && _caster.IsDead())
            {
                Destroy(gameObject);
                return;
            }
            float elapsed = Time.time - _startedAt;
            float t = BossMeteorStrikeFxRules.RockFallParam(elapsed, _delaySeconds, _fallSeconds);
            if (BossMeteorStrikeFxRules.ShouldLand(t))
            {
                _landed = true;
                PlayLanding();
                Destroy(gameObject);
                return;
            }
            if (_rock != null)
            {
                _rock.transform.position = _target
                    + Vector3.up * BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(t);
                _rock.transform.Rotate(Vector3.up,
                    BossMeteorStrikeFxRules.RockSpinDegPerSec * Time.deltaTime, Space.Self);
            }
        }

        private void PlayLanding()
        {
            SkillSystem.SpawnVfx("fx_fader_meteor_hit",
                _target + Vector3.up * BossMeteorStrikeFxRules.ImpactVfxYOffsetMeters);
            SkillSystem.SpawnVfx("vfx_HitSparks",
                _target + Vector3.up * BossMeteorStrikeFxRules.ImpactSparksYOffsetMeters);
            DdNovaRing.Spawn(_target, _color, BossMeteorStrikeFxRules.ImpactRingRadiusMeters,
                BossMeteorStrikeFxRules.ImpactRingDurationSeconds);
        }

        void OnDestroy()
        {
            RemoteCastBossMeteorRuntime.Untrack(this);
            if (_telegraph != null) Destroy(_telegraph);
            if (_rock != null) Destroy(_rock);
        }
    }
}
