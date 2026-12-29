using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Wave 2（批 C）：远端弹道重建（kind 1 `ProjectileVolley`）。
    /// <para>
    /// 纯表现：每发建一个宿主 `dd_remote_proj`，造型走单源 <see cref="SkillProjectileVisualBuilder"/>，
    /// 逐帧直线步进（月牙走 Core <see cref="CrescentFlightRules.Advance"/> 定高）；走满 maxDist 或到寿命即销毁。
    /// **不结算 / 不碰撞 / 不扫掠 / 不碰命中作用域 / 不登记实体账本**（远端只负责「画」）。
    /// </para>
    /// <para>
    /// 并发上限 <see cref="SkillFxEventLimits.MaxLiveRemoteProjectiles"/>（满了 FIFO 销毁最旧的）；
    /// <see cref="ResetOnExitWorld"/> 整清（挂 CoopSyncManager.ResetOnExitWorld）。本文件零 catch。
    /// </para>
    /// </summary>
    public static class RemoteCastProjectileRuntime
    {
        private static readonly List<DdRemoteProjectile> s_live = new List<DdRemoteProjectile>();

        /// <summary>当前存活远端弹体数（探针 / 测试用只读）。</summary>
        public static int LiveCount { get { return s_live.Count; } }

        /// <summary>
        /// 重建一波远端弹道。返回 false = 拒绝（记录非法 / 场景未就绪）；非法坐标 / 方向已在 Core 解析时挡掉。
        /// <paramref name="casterSoulId"/> 仅用于 Shape==Sword 的武魂兜底武器选择（读发送端镜像，不读本机）。
        /// </summary>
        public static bool RegisterVolley(SkillFxProjectileVolley v, string casterSoulId)
        {
            if (v == null) return false;
            if (ZNetScene.instance == null) return false;
            int count = v.Count;
            if (count < 1) count = 1;
            if (count > SkillFxEventLimits.MaxVolleyCount) count = SkillFxEventLimits.MaxVolleyCount;

            Vector3 spawnPos = new Vector3(v.SpawnPos.X, v.SpawnPos.Y, v.SpawnPos.Z);
            Vector3 baseDir = new Vector3(v.Dir.X, v.Dir.Y, v.Dir.Z);
            Vector3 up = new Vector3(v.Up.X, v.Up.Y, v.Up.Z);
            if (baseDir.sqrMagnitude < 1e-8f) return false;
            baseDir.Normalize();
            if (up.sqrMagnitude < 1e-8f) up = Vector3.up;

            float[] angleOffsetsDeg;
            float[] ringDx;
            float[] ringDz;
            bool falling = v.RingRadius > 0f;
            SkillVolleyLayoutRules.Layout(count, v.SpreadDeg, v.RingRadius, falling,
                out angleOffsetsDeg, out ringDx, out ringDz);

            float cr, cg, cb;
            SkillFxEventRules.UnpackRgb(v.Rgb, out cr, out cg, out cb);
            Color col = new Color(cr, cg, cb, 1f);

            bool sword = v.VisualShape == ProjectileVisualShape.Sword;
            bool crescent = v.VisualShape == ProjectileVisualShape.Crescent
                || v.VisualShape == ProjectileVisualShape.CrescentDouble;
            bool applyBaseSpin = (v.SpinFlags & 1) != 0;

            for (int i = 0; i < count; i++)
            {
                // 并发上限：满了 FIFO 淘汰最旧的（清零后重建，避免单帧叠成一片）
                while (s_live.Count >= SkillFxEventLimits.MaxLiveRemoteProjectiles)
                {
                    DdRemoteProjectile oldest = s_live[0];
                    s_live.RemoveAt(0);
                    if (oldest != null) UnityEngine.Object.Destroy(oldest.gameObject);
                }

                DdVec3 rotDir = SkillVolleyLayoutRules.RotateAroundUp(
                    new DdVec3(baseDir.x, baseDir.y, baseDir.z), angleOffsetsDeg[i]);
                Vector3 dir = new Vector3(rotDir.X, rotDir.Y, rotDir.Z);
                // 天降弹道绕垂直轴转角没意义：改按 Core Layout 给出的落点环偏移错开
                Vector3 shotSpawn = spawnPos + new Vector3(ringDx[i], 0f, ringDz[i]);

                var go = new GameObject("dd_remote_proj");
                go.transform.position = shotSpawn;
                // 飞剑朝向与 DdSwordProjectile.Init 同式（FromToRotation up→dir）；其余 LookRotation(dir, up)
                Quaternion look = sword
                    ? Quaternion.FromToRotation(Vector3.up, dir)
                    : Quaternion.LookRotation(dir, up);
                go.transform.rotation = look;

                var spec = new ProjectileVisualSpec
                {
                    Color = col,
                    VfxScale = v.VfxScale,
                    Shape = v.VisualShape,
                    Prefab = v.Prefab ?? "",
                    WeaponPrefab = v.WeaponPrefab ?? "",
                    WeaponScale = v.WeaponScale,
                    RollDeg = v.RollDeg,
                    ApplyBaseSpin = applyBaseSpin,
                    HasSecondBlade = (v.SpinFlags & 2) != 0,
                    SecondRollDeg = v.SecondRollDeg,
                    CasterSoulId = casterSoulId ?? "",
                };
                Material createdMat;
                bool viaPrefab;
                bool viaWeapon;
                SkillProjectileVisualBuilder.BuildProjectileVisual(go, spec, out createdMat, out viaPrefab, out viaWeapon);
                bool vanillaVisual = viaPrefab || viaWeapon;

                // 程序化造型的 launch 初始旋转（与本地 SpawnSingle 同式：look * Rz(roll) * Ry(BaseSpin)；
                // 原版克隆件自带作者朝向，不加旋转）
                if (!sword && !vanillaVisual)
                {
                    Quaternion local = applyBaseSpin
                        ? Quaternion.Euler(0f, 0f, v.RollDeg) * Quaternion.Euler(0f, SkillQiGeometryRules.BaseSpinYDeg, 0f)
                        : Quaternion.Euler(0f, 0f, v.RollDeg);
                    go.transform.rotation = look * local;
                }

                var proj = go.AddComponent<DdRemoteProjectile>();
                proj.Init(dir, v.Speed, v.MaxDist, v.LifeSeconds, v.SpawnPos.Y, crescent, createdMat, v.SkillId);
                s_live.Add(proj);
            }
            return true;
        }

        internal static void Unregister(DdRemoteProjectile proj)
        {
            if (proj == null) return;
            s_live.Remove(proj);
        }

        /// <summary>退世界清场：销毁全部存活宿主并清空账本（Unity 销毁对象后静态 list 不能留悬挂引用）。</summary>
        public static void ResetOnExitWorld()
        {
            for (int i = 0; i < s_live.Count; i++)
            {
                DdRemoteProjectile p = s_live[i];
                if (p != null) UnityEngine.Object.Destroy(p.gameObject);
            }
            s_live.Clear();
        }
    }

    /// <summary>
    /// 远端弹体推进件（纯表现）：逐帧直线步进；月牙走 Core 定高；到期/走满射程自毁并回收材质。
    /// 无碰撞、无伤害、无 EntityHandle 登记。
    /// </summary>
    public sealed class DdRemoteProjectile : MonoBehaviour
    {
        private Vector3 _dir;
        private float _speed;
        private float _maxDist;
        private float _traveled;
        private float _expireAt;
        private float _launchY;
        private bool _crescent;
        private Material _mat;
        /// <summary>联机表现 C · Wave 3：拖尾节流上下文（= 发送端 skillId；与远端 EventFx 同口径）。</summary>
        private string _skillId = "";
        /// <summary>联机表现 C · Wave 3：下一次本地拖尾 spawn 的时刻。</summary>
        private float _nextTrailAt;

        public void Init(Vector3 dir, float speed, float maxDist, float lifeSeconds, float launchY, bool crescent, Material createdMat, string skillId = "")
        {
            _dir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward;
            _speed = (speed < SkillFxEventLimits.MinSpeed || float.IsNaN(speed)) ? SkillFxEventLimits.MinSpeed : speed;
            _maxDist = (maxDist < SkillFxEventLimits.MinMaxDist || float.IsNaN(maxDist)) ? SkillFxEventLimits.MinMaxDist : maxDist;
            float life = (lifeSeconds < SkillFxEventLimits.MinLifeSeconds || float.IsNaN(lifeSeconds))
                ? SkillFxEventLimits.MinLifeSeconds
                : lifeSeconds;
            _expireAt = Time.time + life;
            _launchY = launchY;
            _crescent = crescent;
            _mat = createdMat;
            _skillId = skillId ?? "";
        }

        void Update()
        {
            if (Time.time > _expireAt || _traveled >= _maxDist)
            {
                Destroy(gameObject);
                return;
            }
            float step = Mathf.Min(_speed * Time.deltaTime, _maxDist - _traveled);
            if (step <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            Vector3 prev = transform.position;
            // 联机表现 C · Wave 3：弹道拖尾（零包！远端本地同节拍 spawn，受 SpawnVfxScaled 既有 0.25s/键节流压制）
            if (Time.time >= _nextTrailAt)
            {
                _nextTrailAt = Time.time + SkillVolleyLayoutRules.TrailSpawnIntervalSeconds;
                SkillSystem.SpawnVfxScaled(SkillVolleyLayoutRules.TrailVfxPrefab, prev, 1f, _skillId);
            }
            Vector3 next = prev + _dir * step;
            if (_crescent)
            {
                // 月牙定高平飞（Core 单源）：只改 X/Z，y 恒等于发送端 spawnPos.y；不做地形贴合
                DdVec3 pinned = CrescentFlightRules.Advance(
                    new DdVec3(prev.x, prev.y, prev.z),
                    new DdVec3(_dir.x, _dir.y, _dir.z),
                    step,
                    _launchY);
                next = new Vector3(pinned.X, pinned.Y, pinned.Z);
            }
            transform.position = next;
            _traveled += step;
        }

        void OnDestroy()
        {
            RemoteCastProjectileRuntime.Unregister(this);
            Transform vanilla = transform.Find(SkillProjectileExtras.VanillaVisualHolderName);
            if (vanilla != null) SkillProjectiles.DestroyClonedMaterials(vanilla.gameObject);
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
        }
    }
}
