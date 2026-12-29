using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 模块组装化批 B3：**通用引导环绕视觉**（纯表现件，零 gameplay）。
    /// <para>
    /// 谁创建它：<see cref="DdPrimitiveChannel.InitFromPlan"/>，判据单源 =
    /// <see cref="SkillOrbitVisualRules.IsEnabled"/>（引导 + 载体投射物 + `guide_orbit=1`）。
    /// 旧万剑归宗（`delivery=channel_hold` 无载体的 legacy 行）由 <c>DdChargedSwords</c> 自己的聚剑视觉负责，
    /// 两条视觉互斥（判据对 legacy 恒 false），本类也**不碰** DdChargedSwords 一行。
    /// </para>
    /// <para>
    /// 数学全部来自 Core <see cref="SkillOrbitVisualRules"/>（半径/角速/浮动/朝向/过渡曲线单源），
    /// 本类只做三件事：造型三选（复用现成造型源）、每帧把 Core 的标量装成 Vector3/Quaternion、销毁自己。
    /// </para>
    /// <para>
    /// <b>铁律</b>：伤害 / 命中 / 结算 / 投送派发一律不在这里（负控锁 <c>OrbitVisual_IsPurePresentation</c> 钉死源码
    /// 里不出现 <c>SkillPayloadExecutor</c> / <c>CombatDamageApplier</c> / <c>SpawnVolley</c> / <c>HitData</c>）。
    /// </para>
    /// </summary>
    public sealed class DdOrbitVisual : MonoBehaviour
    {
        private readonly List<GameObject> _swords = new List<GameObject>();
        private Player _player;
        private SkillExecutionContext _ctx;
        private SkillOrbitFacingMode _facing = SkillOrbitFacingMode.TowardAim;
        private int _count = 1;
        private float _weaponScale = 1f;
        private string _weaponPrefab = "";
        private string _vanillaPrefab = "";
        /// <summary>造型色（动态补剑时复用，与 Init 里建第一把同一个色）。</summary>
        private Color _color = Color.white;

        /// <summary>上一次「发射」的时刻（<c>-999</c> = 还没发过，过渡权重恒 0）。</summary>
        private float _fireAt = -999f;
        private Vector3 _fireDir = Vector3.up;
        /// <summary>释放/取消后的自毁时刻（0 = 未进入收尾）。</summary>
        private float _dieAt;
        /// <summary>联机表现 C · Wave 3：true = 远端件（禁读本机相机/手持武器，禁读本机魂师）。</summary>
        private bool _remote;
        /// <summary>远端剑造型兜底武魂（发送者视觉 ZDO 镜像的 SoulId；禁读本机）。</summary>
        private string _remoteSoulId = "";

        /// <summary>按施放上下文建环绕件（造型 / 数量 / 朝向全部从 Plan 取，禁读名字判类型）。</summary>
        public void Init(SkillExecutionContext ctx)
        {
            _ctx = ctx;
            _player = ctx != null ? ctx.Caster : null;
            if (ctx == null || ctx.Plan == null || ctx.Plan.Delivery == null) { DestroySelf(); return; }

            DeliveryPlan d = ctx.Plan.Delivery;
            // D22/F10：蓄力齐放（charge_release=1）剑圈从 0 把起，每蓄一拍由 DdPrimitiveChannel 调 SetCount 动态 +1；
            // 非蓄力仍吃作者 count 一次画齐（旧行为逐位不变）。
            _count = d.ChargeRelease ? 0 : SkillOrbitVisualRules.VisualCount(d);
            _facing = d.OrbitFacing;

            // 造型源三选：与常规投射物同一条造型链（weapon_prefab > 原版投射物 prefab > 程序化/手持武器）。
            SkillProjectileExtras extras = SkillProjectileExtras.Parse(d.RawParams);
            _weaponScale = extras.WeaponScale;
            _weaponPrefab = extras.HasWeaponPrefab ? extras.WeaponPrefab : "";
            _vanillaPrefab = extras.HasPrefab ? extras.Prefab : "";

            Color col = SoulSkillFx.ResolvePresentationColor(ctx);
            _color = col;
            for (int i = 0; i < _count; i++)
            {
                GameObject go = CreateOne(_color);
                if (go != null) _swords.Add(go);
            }
        }

        /// <summary>
        /// 联机表现 C · Wave 3（kind 6 零新包）：**远端重建入口**（与 <see cref="Init"/> 同一套字段与数学）。
        /// 与 <see cref="Init"/> 的差别只有两条：① 不读本机魂师/相机（颜色与 soulId 由调用方传发送端数据）；
        /// ② 造型走 <c>allowLocalHeldWeapon:false</c>（绝不克隆接收端玩家手持武器）。
        /// 不调 <see cref="NotifyFire"/> ⇒ 过渡权重恒 0 ⇒ 恒环绕姿态（释放瞬间 0.2s 过渡不做，已被接受）。
        /// </summary>
        public void InitRemote(Player caster, DeliveryPlan d, Color col, string soulId)
        {
            _remote = true;
            _player = caster;
            _remoteSoulId = soulId ?? "";
            if (d == null) { DestroySelf(); return; }

            _count = d.ChargeRelease ? 0 : SkillOrbitVisualRules.VisualCount(d);
            _facing = d.OrbitFacing;
            SkillProjectileExtras extras = SkillProjectileExtras.Parse(d.RawParams);
            _weaponScale = extras.WeaponScale;
            _weaponPrefab = extras.HasWeaponPrefab ? extras.WeaponPrefab : "";
            _vanillaPrefab = extras.HasPrefab ? extras.Prefab : "";
            _color = col;
            for (int i = 0; i < _count; i++)
            {
                GameObject go = CreateOne(_color);
                if (go != null) _swords.Add(go);
            }
        }

        /// <summary>
        /// D22/F10：改为动态剑数（纯视觉；蓄力齐放每蓄一拍 +1 把）。
        /// <para>只增删自己的视觉物：多了就多建几把，少了就把多余的销毁；数量钳到 [0, MaxVisualSwords]。
        /// 不碰任何 gameplay（负控锁 OrbitVisual_IsPurePresentation 仍钉死本文件不得出现伤害/派发符号）。</para>
        /// </summary>
        public void SetCount(int count)
        {
            int target = count < 0 ? 0 : count;
            if (target > SkillOrbitVisualRules.MaxVisualSwords) target = SkillOrbitVisualRules.MaxVisualSwords;
            if (target == _count) return;
            while (_swords.Count < target)
            {
                GameObject go = CreateOne(_color);
                if (go == null) break;
                _swords.Add(go);
            }
            while (_swords.Count > target)
            {
                int last = _swords.Count - 1;
                if (_swords[last] != null) UnityEngine.Object.Destroy(_swords[last]);
                _swords.RemoveAt(last);
            }
            _count = target;
        }

        /// <summary>
        /// 造型三选（复用既有造型源，禁另起一套）：
        /// ① `weapon_prefab` 钉死武器 ⇒ <see cref="SkillProjectiles.CreateSwordVisual"/>（G8 尺寸）；
        /// ② `prefab` 原版投射物 ⇒ <see cref="SkillProjectiles.AttachVanillaProjectileVisual"/>（只借视觉元件）；
        /// ③ 都没写（或②白名单外取不到）⇒ CreateSwordVisual 的旧链路（手持武器 → 武魂兜底 → 程序化轮廓）。
        /// </summary>
        private GameObject CreateOne(Color col)
        {
            GameObject go = null;
            if (_vanillaPrefab.Length > 0)
            {
                go = new GameObject("dd_orbit_vanilla");
                if (!SkillProjectiles.AttachVanillaProjectileVisual(go.transform, _vanillaPrefab, col))
                {
                    // 造型取不到（白名单外 / 本版本 ZNetScene 没登记）：Attach 内部已打说人话警告，这里回退旧链路
                    UnityEngine.Object.Destroy(go);
                    go = null;
                }
            }
            if (go == null)
            {
                if (_remote)
                {
                    // 联机表现 C · Wave 3：远端走 allowLocalHeldWeapon:false（绝不克隆接收端手持武器/本机魂师）
                    go = SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab, _remoteSoulId, false);
                }
                else
                {
                    go = SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab);
                }
            }
            return go;
        }

        /// <summary>
        /// 本 tick 发了一波弹（<see cref="DdPrimitiveChannel.ExecutePulseWith"/> 里 projectile 分支调用）：
        /// 记下方向与时刻，让朝向从「环绕姿态」在前 <see cref="SkillOrbitVisualRules.FireTransitionSeconds"/> 秒内
        /// 线性过渡到「齐射前向」（环绕朝下 → 齐射前向，同一个 0.2s 窗口）。
        /// </summary>
        public void NotifyFire(Vector3 dir)
        {
            _fireAt = Time.time;
            _fireDir = dir.sqrMagnitude > 1e-6f ? dir.normalized : (_player != null ? _player.transform.forward : Vector3.up);
        }

        /// <summary>引导正常结束：保持当前朝向再活一个过渡窗口就自毁（不做淡出——武器模型没有统一材质通道）。</summary>
        public void BeginRelease()
        {
            if (_dieAt > 0f) return;
            _dieAt = Time.time + SkillOrbitVisualRules.FireTransitionSeconds + 0.05f;
        }

        /// <summary>取消/打断/引导组件销毁：立刻清场（不留漂浮的剑）。</summary>
        public void Kill()
        {
            DestroySelf();
        }

        void Update()
        {
            if (_player == null) { DestroySelf(); return; }
            if (_dieAt > 0f && Time.time >= _dieAt) { DestroySelf(); return; }

            Vector3 center = _player.transform.position + Vector3.up * SkillOrbitVisualRules.OrbitCenterHeightMeters;
            float now = Time.time;
            // aim 朝向每帧现算一次（不是每把剑算一次）：与旧万剑归宗的落点圆同一条射线解析，
            // 每帧一次 Physics.Raycast 的代价与既有引导指示器同级。
            Vector3 aim = _facing == SkillOrbitFacingMode.TowardAim
                ? (_remote ? RemoteAimPoint(_player) : SkillProjectiles.AimPoint(_player))
                : center;
            float blend = SkillOrbitVisualRules.FireTransitionBlend(now - _fireAt);
            Quaternion fireRot = Quaternion.FromToRotation(Vector3.up, _fireDir);

            for (int i = 0; i < _swords.Count; i++)
            {
                GameObject sword = _swords[i];
                if (sword == null) continue;

                float x, y, z;
                SkillOrbitVisualRules.OffsetAt(now, i, _count, out x, out y, out z);
                Vector3 pos = center + new Vector3(x, y, z);
                sword.transform.position = pos;

                Quaternion orbit = OrbitRotation(i, now, center, pos, aim);
                sword.transform.rotation = blend > 0f ? Quaternion.Slerp(orbit, fireRot, blend) : orbit;
            }
        }

        /// <summary>
        /// 联机表现 C · Wave 3：远端环绕件的「瞄准点」近似 = 施法者前向 15m + 抬 1.15m
        /// （照抄 <c>SkillProjectiles.AimPoint</c> 的打字/弹窗兜底支）。
        /// **禁**让远端走本机相机 / 鼠标位置：那是观察者自己的准星，与施法者朝向无关。
        /// </summary>
        private static Vector3 RemoteAimPoint(Player p)
        {
            return p != null ? p.transform.position + p.transform.forward * 15f + Vector3.up * 1.15f : Vector3.zero;
        }

        /// <summary>四值朝向（`aim` / `up` / `down` / `outward`）的环绕姿态，逐帧纯几何。</summary>
        private Quaternion OrbitRotation(int index, float now, Vector3 center, Vector3 pos, Vector3 aim)
        {
            float yaw = SkillOrbitVisualRules.YawDegrees(
                SkillOrbitVisualRules.AngleAt(now, index, _count));
            switch (_facing)
            {
                case SkillOrbitFacingMode.Up:
                    return Quaternion.Euler(0f, yaw, 0f);
                case SkillOrbitFacingMode.Down:
                    // 模型 +Y 为剑尖 ⇒ 绕本地 Z 翻 180° 剑尖朝下（旧万剑归宗的环绕姿态）
                    return Quaternion.Euler(0f, yaw, SkillOrbitVisualRules.FacingDownFlipDegrees);
                case SkillOrbitFacingMode.Outward:
                    {
                        Vector3 radial = pos - center;
                        radial.y = 0f;
                        if (radial.sqrMagnitude < 1e-6f) return Quaternion.Euler(0f, yaw, 0f);
                        return Quaternion.FromToRotation(Vector3.up, radial.normalized);
                    }
                default:
                    {
                        Vector3 toAim = aim - pos;
                        if (toAim.sqrMagnitude < 1e-6f) return Quaternion.Euler(0f, yaw, SkillOrbitVisualRules.FacingDownFlipDegrees);
                        return Quaternion.FromToRotation(Vector3.up, toAim.normalized);
                    }
            }
        }

        private void DestroySelf()
        {
            for (int i = 0; i < _swords.Count; i++)
            {
                if (_swords[i] != null) UnityEngine.Object.Destroy(_swords[i]);
            }
            _swords.Clear();
            UnityEngine.Object.Destroy(gameObject);
        }

        void OnDestroy()
        {
            for (int i = 0; i < _swords.Count; i++)
            {
                if (_swords[i] != null) UnityEngine.Object.Destroy(_swords[i]);
            }
            _swords.Clear();
        }
    }
}
