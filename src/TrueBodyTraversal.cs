using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DouluoDalu
{
    // M5-03 切片 S4：飞行兽真身滑翔（现 6 只，真源 TrueBodyInputRules.s_wingedSouls；S07 青焰龙王 2026-12-03 因单侧翅膀
    // 与自由飞行一起移除，滑翔也随之失去——不保留半套）。
    //
    // 触发 A（拍板 6）：真身起跳后空中自动进入滑翔——门槛见 TrueBodyInputRules.ShouldGlide
    // （严格 BeastMorph.TrueActive && IsWinged && 非游泳 && 非落地 && 下落中 && 非翻滚）。
    // 垂直钳 -GlideFallSpeedMps（同时钳 rb.linearVelocity.y）、水平 <GlideMaxHoriz 时沿 m_moveDir
    // （无输入 transform.forward）加速；落地 0.5s 防抖后卸下。挂载/卸载随真身开始/结束。
    //
    // 互斥（红线）：门槛严格 TrueActive——M5-02「局部缓降」属附体层（BeastForm.Active），本控制器绝不在
    // 附体层生效；02 侧是否补 !TrueActive 门槛由 02 切片自行处理，本片不写。
    //
    // 摔伤减免走账本：SkillSystem.TrueBody 进身且 IsWinged 时写 form:truebody:glide FallDmgReducePct=50，
    // EndTrueBody 按 form:truebody: 前缀整体撤销（零新摔伤补丁）。滑翔控制器本身零新 ZDO/RPC（本地演出）。

    /// <summary>飞行兽真身滑翔的挂载/卸载与只读探针（纯静态，TrueBody/EndTrueBody 驱动）。</summary>
    public static class TrueBodyGlide
    {
        private static readonly Dictionary<int, DdGlideController> s_controllers =
            new Dictionary<int, DdGlideController>();

        /// <summary>进身时挂载（仅飞行兽；非飞行兽内部守卫为空操作，先卸旧防重复）。</summary>
        public static void Mount(Player player, string soulId)
        {
            if (player == null) return;
            if (!TrueBodyInputRules.IsWinged(soulId))
            {
                Unmount(player);
                return;
            }
            Unmount(player);
            var go = new GameObject("dd_truebody_glide");
            var ctrl = go.AddComponent<DdGlideController>();
            ctrl.Init(player, soulId);
            s_controllers[player.GetInstanceID()] = ctrl;
        }

        /// <summary>收尾/切魂/退世界统一卸载。</summary>
        public static void Unmount(Player player)
        {
            if (player == null) return;
            int id = player.GetInstanceID();
            DdGlideController ctrl;
            if (s_controllers.TryGetValue(id, out ctrl) && ctrl != null)
                UnityEngine.Object.Destroy(ctrl.gameObject);
            s_controllers.Remove(id);
        }

        /// <summary>只读探针：当前是否处于滑翔态（供端内验证读取）。</summary>
        public static bool IsGliding(Player player)
        {
            if (player == null) return false;
            DdGlideController ctrl;
            return s_controllers.TryGetValue(player.GetInstanceID(), out ctrl) && ctrl != null && ctrl.Gliding;
        }
    }

    /// <summary>飞行兽真身滑翔控制组件：空中下落期间钳垂直速度并沿移动方向水平加速，落地防抖卸下。</summary>
    public sealed class DdGlideController : MonoBehaviour
    {
        private static readonly FieldInfo MoveDirField = typeof(Character).GetField(
            "m_moveDir", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private Player _player;
        private string _soulId;
        private bool _gliding;
        private float _releaseAt; // 落地后保持滑翔态的截止时间（0.5s 防抖，避免弹跳抖动）

        /// <summary>当前是否处于滑翔态（供 TrueBodyGlide.IsGliding 探针）。</summary>
        public bool Gliding => _gliding;

        public void Init(Player player, string soulId)
        {
            _player = player;
            _soulId = soulId ?? "";
        }

        private void Update()
        {
            try
            {
                Player p = _player;
                if (p == null || p.IsDead())
                {
                    Destroy(gameObject);
                    return;
                }

                bool trueActive = BeastMorph.TrueActive;
                if (!trueActive || SoulChanged())
                {
                    Destroy(gameObject);
                    return;
                }

                Vector3 vel = p.GetVelocity();
                bool gate = TrueBodyInputRules.ShouldGlide(
                    trueActive,
                    TrueBodyInputRules.IsWinged(_soulId),
                    p.IsSwimming(),
                    p.IsOnGround(),
                    vel.y,
                    p.InDodge());

                if (gate)
                {
                    // 触发 A：起跳后下落自动进入；每帧刷新驻留截止（落地后最多再保持 0.5s）
                    _gliding = true;
                    _releaseAt = Time.time + TrueBodyInputRules.GlideLandDebounceSeconds;
                }
                else if (_gliding && Time.time < _releaseAt && !p.IsSwimming() && !p.InDodge())
                {
                    // 落地/短暂触地瞬间保持滑翔态（0.5s 防抖），弹跳再腾空时无缝接续
                }
                else
                {
                    _gliding = false;
                }

                if (!_gliding) return;

                bool changed = false;

                // 垂直钳制：vel.y 钳到 -GlideFallSpeedMps
                if (vel.y < -TrueBodyInputRules.GlideFallSpeedMps)
                {
                    vel.y = -TrueBodyInputRules.GlideFallSpeedMps;
                    changed = true;
                }

                // 水平加速：水平速度 < GlideMaxHoriz 时沿 m_moveDir（无输入 transform.forward）加速
                Vector3 flat = new Vector3(vel.x, 0f, vel.z);
                if (flat.magnitude < TrueBodyInputRules.GlideMaxHoriz)
                {
                    Vector3 dir = ReadMoveDir(p);
                    if (dir.sqrMagnitude < 0.001f) dir = p.transform.forward;
                    dir.y = 0f;
                    if (dir.sqrMagnitude > 0.001f) dir = dir.normalized;

                    flat += dir * (TrueBodyInputRules.GlideHorizAccelMps2 * Time.deltaTime);
                    if (flat.magnitude > TrueBodyInputRules.GlideMaxHoriz)
                        flat = flat.normalized * TrueBodyInputRules.GlideMaxHoriz;
                    vel.x = flat.x;
                    vel.z = flat.z;
                    changed = true;
                }

                if (changed)
                {
                    p.SetVelocity(vel);
                    // 垂直再保险（SkyDive 范式）：SetVelocity 之后再钳 rb.linearVelocity.y，防 Get/Set 与 rb 不同步
                    var rb = BodyField != null ? BodyField.GetValue(p) as Rigidbody : null;
                    if (rb != null && rb.linearVelocity.y < -TrueBodyInputRules.GlideFallSpeedMps)
                    {
                        Vector3 rbVel = rb.linearVelocity;
                        rbVel.y = -TrueBodyInputRules.GlideFallSpeedMps;
                        rb.linearVelocity = rbVel;
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[Glide] Update failed: " + e.Message);
            }
        }

        private bool SoulChanged()
        {
            var soul = SoulState.Local;
            return soul == null || soul.SoulId != _soulId;
        }

        private static Vector3 ReadMoveDir(Character c)
        {
            if (c == null || MoveDirField == null) return Vector3.zero;
            var v = MoveDirField.GetValue(c);
            return v is Vector3 ? (Vector3)v : Vector3.zero;
        }
    }
}
