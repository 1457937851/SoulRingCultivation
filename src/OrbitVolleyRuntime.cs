using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 钩子 6：`orbit_weapon_volley`（W01 万剑归宗克隆手持武器环绕准星齐射）宿主运行时。
    /// </summary>
    public static class OrbitVolleyRuntime
    {

        private static void ExecuteNonDamagePayloads(SkillExecutionContext ctx)
        {
            if (ctx.Plan == null || ctx.Plan.Payloads == null || ctx.Plan.Payloads.Count == 0) return;
            bool hasNonDamage = false;
            for (int i = 0; i < ctx.Plan.Payloads.Count; i++)
            {
                PayloadPlan p = ctx.Plan.Payloads[i];
                if (p == null) continue;
                if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.Dot)
                {
                    hasNonDamage = true;
                    break;
                }
            }
            if (!hasNonDamage) return;
            SkillPayloadExecutor.ExecutePayloads(ctx, ctx.Selection != null ? ctx.Selection.Characters : Array.Empty<Character>(), ctx.Origin, 1f, skipDirectDamageForReactive: true);
        }
    }

    /// <summary>
    /// 非引导形态下的瞬间环绕齐射组件：生成 `count` 把克隆手持武器环绕蓄势 `0.28s`，随后向准星方向齐射。
    /// </summary>
    public sealed class DdOrbitVolleyBurst : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private readonly List<GameObject> _weapons = new List<GameObject>();
        private float _startedAt;
        private float _fireAt;
        private float _speed;
        private Color _col;
        private bool _fired;

        public void Init(SkillExecutionContext ctx, int count)
        {
            _ctx = ctx;
            _startedAt = Time.time;
            _fireAt = _startedAt + 0.28f;
            _speed = ctx.Plan.Delivery.Speed > 0f ? Mathf.Max(8f, ctx.Plan.Delivery.Speed) : 24f;

            int safeCount = OrbitVolleyRules.ClampVolleyCount(count);
            Color col = SkillProjectiles.ElementColor(ctx.Element);
            _col = col;
            Vector3 basePos = ctx.Caster.transform.position + Vector3.up * 1.35f;

            for (int i = 0; i < safeCount; i++)
            {
                var visual = SkillProjectiles.CreateSwordVisual(null, col);
                if (visual == null) continue;
                visual.transform.position = basePos;
                _weapons.Add(visual);
            }

            string baseName = ctx.Resolved != null && !string.IsNullOrEmpty(ctx.Resolved.Name)
                ? ctx.Resolved.Name
                : ctx.Plan.NameBase;
            SkillSounds.Play(ctx.Soul, ctx.Caster, ctx.Plan.SkillId, ctx.Plan.WuhunId, baseName, "spawn", "sfx_sword_swing", SoulSkillFx.OverlayText(ctx.Soul));
            UpdateOrbitPositions();
        }

        void Update()
        {
            if (_fired) return;
            if (_ctx == null || _ctx.Caster == null || _ctx.Caster.IsDead() || _ctx.Soul == null)
            {
                CleanupWeapons();
                Destroy(gameObject);
                return;
            }

            UpdateOrbitPositions();

            if (Time.time >= _fireAt)
            {
                FireVolley();
            }
        }

        private void UpdateOrbitPositions()
        {
            if (_ctx == null || _ctx.Caster == null) return;
            int n = Mathf.Max(1, _weapons.Count);
            Vector3 center = _ctx.Caster.transform.position + Vector3.up * 1.35f;
            for (int i = 0; i < _weapons.Count; i++)
            {
                GameObject w = _weapons[i];
                if (w == null) continue;
                float ang = Time.time * 4.5f + i * Mathf.PI * 2f / n;
                w.transform.position = center + new Vector3(
                    Mathf.Cos(ang) * 1.1f,
                    Mathf.Sin(Time.time * 4f + i) * 0.18f,
                    Mathf.Sin(ang) * 1.1f);
                w.transform.rotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 180f);
            }
        }

        private void FireVolley()
        {
            _fired = true;
            Vector3 aim = SkillProjectiles.AimPoint(_ctx.Caster);
            int firedCount = 0;

            for (int i = 0; i < _weapons.Count; i++)
            {
                GameObject w = _weapons[i];
                if (w == null) continue;
                Vector3 dir = aim - w.transform.position;
                if (dir.sqrMagnitude < 0.04f) dir = _ctx.Caster.transform.forward;
                dir.Normalize();
                if (i > 0)
                {
                    dir = Quaternion.Euler(UnityEngine.Random.Range(-4.5f, 4.5f), UnityEngine.Random.Range(-4.5f, 4.5f), 0f) * dir;
                }
                var proj = w.AddComponent<DdSwordProjectile>();
                proj.Init(_ctx.Caster, _ctx.Soul, _ctx.Skill, _ctx.Plan, dir, _speed);
                // 联机表现 C · Wave 2（批 C）：每把飞剑一发事件包（最终方向已含随机抖动；weaponPrefab 留空 ⇒ 远端用施法者 soulId 兜底）
                RemoteCastFxRuntime.SendProjectileVolley(_ctx.Caster, new SkillFxProjectileVolley
                {
                    SkillId = _ctx.Plan.SkillId,
                    SpawnPos = new DdVec3(w.transform.position.x, w.transform.position.y, w.transform.position.z),
                    Dir = new DdVec3(dir.x, dir.y, dir.z),
                    Up = new DdVec3(0f, 1f, 0f),
                    Count = 1,
                    Speed = _speed,
                    MaxDist = Mathf.Min(SkillFxEventLimits.MaxMaxDist, _speed * 1.6f),
                    LifeSeconds = 1.6f,
                    VisualShape = ProjectileVisualShape.Sword,
                    Prefab = "",
                    WeaponPrefab = "",
                    WeaponScale = 1f,
                    VfxScale = 1f,
                    Rgb = SkillFxEventRules.PackRgb(_col.r, _col.g, _col.b),
                });
                firedCount++;
            }

            string baseName = _ctx.Resolved != null && !string.IsNullOrEmpty(_ctx.Resolved.Name)
                ? _ctx.Resolved.Name
                : _ctx.Plan.NameBase;
            SkillSounds.Play(_ctx.Soul, _ctx.Caster, _ctx.Plan.SkillId, _ctx.Plan.WuhunId, baseName, "fire", "sfx_sword_hit", SoulSkillFx.OverlayText(_ctx.Soul));
            DouluoPlugin.ShowMsg(_ctx.DisplayName + "：" + firedCount + " 把武器齐射出击");
            _weapons.Clear();
            Destroy(gameObject);
        }

        private void CleanupWeapons()
        {
            for (int i = 0; i < _weapons.Count; i++)
            {
                if (_weapons[i] != null) Destroy(_weapons[i]);
            }
            _weapons.Clear();
        }

        void OnDestroy()
        {
            if (!_fired) CleanupWeapons();
        }
    }
}
