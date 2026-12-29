using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m11「原版载体直放」试点运行时（片 2）：S05 亚格鲁斯槽 3 的「火球连（3 个地面火圈）」换成
    /// <b>原版火焰光束</b>——直接把原版投射物 prefab <c>projectile_beam</c> 实例化，命中/飞行/销毁全归原版
    /// <see cref="Projectile"/>，武魂伤害与减速走「注入」而不是自造弹道。契约全文见
    /// <see cref="VanillaBeamRules"/> 文件头（发射时刻算伤害 / 不吃真身乘区 / 根 ZNetView 禁剥 /
    /// 借用行禁声明 suppress_vanilla_ms / ttl 原版保真禁挂 TimedDestruction）。
    ///
    /// <para>
    /// <b>伤害注入链（与 <c>SkillPayloadExecutor.ExecuteDamage</c> 同口径，逐项对齐）</b>：
    /// 借用计划的效果块逐个解析系数（<see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/>，交付倍率恒 1 ——
    /// 机制位不吃真身乘区）→ <see cref="CombatDamageApplier.ComputeSkillDamage"/>（多段组成按各自 payloadIndex 切段）
    /// → 求和得**计划总量** → <see cref="VanillaBeamRules.PerShotDamage"/>（总量 ÷ 发数）→ 按比例还原每个伤害块
    /// （保类型组成，如 fire）→ 落进 <see cref="HitData"/>。命中帧由原版 <c>Projectile</c> 把这份 HitData
    /// 抄进实例字段后再逐目标发 <c>Character.Damage</c>（伤害/抗性/护盾全部走原版管线）。
    /// **m17 起这条链（遍历/累加/摊分/按块还原/失败文案）已收敛到 <see cref="VanillaCarrierDoseRules"/> 内核单源**
    /// + 胶水 <see cref="DdVanillaCarrierDamage"/>；上面与下面描述的是语义与参数口径，不再有第二份实现。
    /// 与 ExecuteDamage 的**两处刻意差别**（都是本载体的成立前提，禁「补回」）：
    /// ① 不置 <c>SkillHitScope</c>（命中在若干帧后才发生，scope 早退出；压制门靠「借用行不声明 suppress」保证放行）；
    /// ② 不逐目标写 <c>m_point/m_dir</c>（由原版按真实命中点/弹道填写，这正是原版载体的价值）。
    /// </para>
    ///
    /// <para>
    /// <b>减速（尘裁决：<c>m_onHit</c> 后置补挂）</b>：<see cref="Projectile.m_onHit"/>（public 委托
    /// <c>OnProjectileHit(Collider, Vector3, bool)</c>）在原版命中结算之后触发，此时才补挂
    /// <see cref="DdEnemyDebuffs.ApplySlow"/>（借用行 <c>apply_debuff:stat=slow,value=50,duration=3</c> 的语义）。
    /// 为什么不用 prefab 的 <c>m_statusEffect</c>：那是原版资产自己的状态效果字段，改它=改原版资产；
    /// 且 SE 等级编码（<see cref="CombatPipeline.EncodeSlowLevel"/>）与跨端路由只有 mod 通路具备。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径</b>：实例化后**保留根 ZNetView**（<c>Awake</c> 建 ZDO ⇒ 原版同步链按同步距离把光束复制给队友，
    /// 零新增 RPC）；剥掉根 ZNetView 会让投射物原地不动、永不命中（m8-s07 片 5.1 踩过的坑）。
    /// 销毁一律 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/>（ttl + 1s 兜底；原版 prefab 自带 3s 自毁为主），
    /// 禁裸 <c>UnityEngine.Object.Destroy</c> / 裸 <c>ZNetScene.Destroy</c>。本类**自己**的驱动 GameObject
    /// 没有 ZNetView（纯本地调度器），随 <c>Destroy(gameObject)</c> 收尾（与 <c>DdVolleyFan</c> 同口径）。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败（prefab 改名/移除）、缺 <c>Projectile</c> 组件、计划无伤害块、总量 ≤ 0
    /// ——全部 <see cref="WarnOnce"/> 告警并如实返回 false（不抛异常、不静默生成一发 0 伤害的假光束）。
    /// </para>
    /// </summary>
    public sealed class DdVanillaBeam : MonoBehaviour
    {
        /// <summary>已告警过的失败点（只吵一次：逐发重试失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        private Player _caster;
        private VanillaBeamProfile _profile;
        private HitData.DamageTypes _shotDamage;
        private Vector3 _dir;
        private float _nextShotAt;
        private int _shotsFired;

        /// <summary>
        /// 拉起一次 20 连发原版光束。返回 false = 前置失败（已诚实告警），调用方据此按 0 发汇报、不静默算作命中。
        /// 伤害与方向都在**此刻**定下（发射时刻算伤害），20 发共用同一份数值（防同一次施放内属性漂移导致总量不等值）。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, VanillaBeamProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，原版光束未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName) || profile.BurstCount <= 0)
            {
                WarnOnce("profile-disabled", "光束档未启用（Enabled/PrefabName/BurstCount 非法），原版光束未生成");
                return false;
            }
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，原版光束未生成");
                return false;
            }
            if (ZNetScene.instance.GetPrefab(profile.PrefabName) == null)
            {
                WarnOnce("prefab-" + profile.PrefabName,
                    "原版 prefab 取件失败（资源改名/移除？）：" + profile.PrefabName + " —— 本发降级为无光束");
                return false;
            }

            HitData.DamageTypes damage;
            float planTotal;
            if (!TryBuildShotDamage(soul, plan, profile.BurstCount, out damage, out planTotal)) return false;

            // 方向：施法者胸口 → 瞄准点，**水平化**（与 DdVolleyFan 基准方向同口径）。
            // 为什么水平：瞄准点按地面落点取（SnapToGround），保留俯角会让光束一出门就啃地形、零命中；
            // 观感（光束高度是否贴地/穿模）归端内目检项。
            Vector3 chest = caster.transform.position + Vector3.up * 1.15f;
            Vector3 fwd = aimCenter - chest;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = caster.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            var go = new GameObject("dd_vanilla_beam");
            go.transform.position = caster.transform.position;
            var beam = go.AddComponent<DdVanillaBeam>();
            beam._caster = caster;
            beam._profile = profile;
            beam._shotDamage = damage;
            beam._dir = fwd;
            beam._nextShotAt = Time.time;   // 第一发立即

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[VanillaBeam] 发射 prefab=" + profile.PrefabName
                    + " plan=" + plan.SkillId
                    + " planTotal=" + planTotal.ToString("0.##")
                    + " x" + VanillaBeamRules.TotalPlanMultiplier.ToString("0.#") + "=" + (planTotal * VanillaBeamRules.TotalPlanMultiplier).ToString("0.##")
                    + " perShot=" + (VanillaBeamRules.PerShotDamage(planTotal, profile.BurstCount) * VanillaBeamRules.TotalPlanMultiplier).ToString("0.###")
                    + " burst=" + profile.BurstCount + "x" + profile.BurstIntervalSeconds.ToString("0.##") + "s"
                    + " speed=" + profile.Speed.ToString("0.#") + "m/s");
            }
            return true;
        }

        void Update()
        {
            if (_caster == null || _caster.IsDead())
            {
                Destroy(gameObject);   // 施法者死亡/失效：取消后续连发（已发射的光束照常飞行结算）
                return;
            }
            if (_shotsFired >= _profile.BurstCount)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _nextShotAt) return;

            FireShot();
            _shotsFired++;
            _nextShotAt = Time.time + _profile.BurstIntervalSeconds;
        }

        /// <summary>
        /// 单发：非激活暂存实例化（挂起 Awake ⇒ 激活前可安全写字段）→ 构造 HitData → <c>Setup</c> → 挂
        /// <c>m_onHit</c> → 脱离暂存即激活（<c>ZNetView.Awake</c> 建 ZDO ⇒ 全队可见）→ 兜底定时销毁。
        /// 结构与 <c>FaderEntranceFx.SpawnStaged</c> 同构（此处的载体是投射物，不复用陨石专用 spawn 内核）。
        /// </summary>
        private void FireShot()
        {
            if (_caster == null) return;
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(_profile.PrefabName) : null;
            if (prefab == null)
            {
                WarnOnce("prefab-" + _profile.PrefabName, "原版 prefab 取件失败（逐发重试中）：" + _profile.PrefabName);
                return;
            }

            Vector3 origin = _caster.transform.position + Vector3.up * 1.15f + _dir * VanillaBeamRules.LaunchOffsetMeters;
            Quaternion rot = Quaternion.LookRotation(_dir);

            GameObject staging = new GameObject("dd_beam_staging");
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，字段可安全写
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (go == null)
                {
                    // 熔断语义同下方 catch：置满发数让下一帧 Update 自杀，不逐发重试
                    WarnOnce("instantiate-null", "Instantiate 返回 null，发射中止：" + _profile.PrefabName);
                    _shotsFired = _profile.BurstCount;
                    return;
                }
                go.transform.position = origin;
                go.transform.rotation = rot;

                // 尘微补裁决 2（端内回归后拍板）：点光调火橙。必须在**激活前**（还在 staging 里）改，
                // 否则首帧会先闪一下原版的品红。只改本实例、不动 prefab 资产。
                TintPointLights(go);

                Projectile proj = go.GetComponent<Projectile>();
                if (proj == null)
                {
                    // 不裸 Destroy：实例仍是暂存节点的子物体，finally 里销毁暂存即回收（零泄漏）
                    WarnOnce("no-projectile", "prefab 缺 Projectile 组件：" + _profile.PrefabName);
                    return;
                }

                HitData hit = BuildHitData(proj);
                // hitNoise = -1 ⇒ 保留 prefab 自带噪声（Setup 只在 >=0 时覆写）；weapon/ammo = null（非物品投射）
                // owner 必传施法者：原版友军筛选（m_hitFriendly/m_hitOwner 均 false）靠 owner 判定敌我，
                // owner=null 会跳过筛选 ⇒ 可能误伤自己/队友。
                proj.Setup(_caster, _dir * _profile.Speed, -1f, hit, null, null);

                // 减速后置补挂：原版命中结算完成后才触发（见类头「减速」段）。
                proj.m_onHit += OnBeamHit;

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO，原版同步链把光束复制给队友）。
                // 为什么必须保留根网络面：Projectile.FixedUpdate:257 `if (!m_nview.IsValid()) return;`
                // —— 没有有效 ZNetView 时它**连飞行都不做**，剥了根 = 光弹钉在原地永不命中。
                go.transform.SetParent(null, true);

                // 兜底销毁：ttl(3s) + 1s；原版 prefab 自带自毁为主，这一步只兜「自毁没跑」的残余。
                ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaBeamRules.BackupLifetimeSeconds);
            }
            catch (Exception e)
            {
                // G5 熔断：Instantiate / Setup / 挂委托任一步抛异常时，**不再每 0.1s 重试**（20 发逐发重试会把日志打爆、
                // 每次还留一个半初始化的 staging 实例）。做法=置满发数，让下一帧 Update 走正常收尾自杀；
                // 已发射的光束照常飞行结算。异常必须如实进日志（Gate b 禁静默 catch）。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaBeam] 发射异常，本发熔断并停止后续连发：" + e.Message);
                _shotsFired = _profile.BurstCount;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 点光实例级改火橙（尘微补裁决 2）：只改**本实例**的 <see cref="LightType.Point"/> 光颜色
        /// （<see cref="VanillaBeamRules.BeamLightColorR"/> 等四常量单源），**不改 prefab 资产**。
        /// 找不到点光就静默跳过（纯视觉，不影响伤害/命中）。
        /// 为什么实例色不会被覆盖：反编译实证 `LightFlicker` 与 `ObjectFlicker` 全文**不写 `.color`**
        /// （只管强度与位移），故本赋值持久有效；若端内仍见品红，方向是材质自发光（见 §8.5 端内复验项）。
        /// </summary>
        private static void TintPointLights(GameObject go)
        {
            Light[] lights = go.GetComponentsInChildren<Light>(true);
            var orange = new Color(
                VanillaBeamRules.BeamLightColorR,
                VanillaBeamRules.BeamLightColorG,
                VanillaBeamRules.BeamLightColorB,
                VanillaBeamRules.BeamLightColorA);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light == null || light.type != LightType.Point) continue;   // 只碰点光，其它光型原样
                light.color = orange;
            }
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>（逐字段对齐 <c>SkillPayloadExecutor.ExecuteDamage</c> 的收尾段）。
        /// <b>关键</b>：<c>m_skillRaiseAmount = 0f</c> —— 原版 <c>Projectile.Setup</c> 会把它抄进
        /// <c>m_raiseSkillAmount</c>，命中帧据此 <c>RaiseSkill(skill, 0)</c>；不置 0 就会白涨原版元素魔法等级。
        /// 同时把 prefab 自带的「可格挡/可闪避/推力/背刺」原值回填进 HitData：Setup 用 HitData 整组覆盖这些字段，
        /// 不回填就被 HitData 默认值（false/0）抹平 —— 原版手感保真项。
        /// 反编译依据（assembly_valheim 1.0.21 / ilspy）：`Projectile.Setup:408-461` — 传入 hitData 时整组覆盖
        /// `m_damage/m_blockable/m_dodgeable/m_attackForce/m_backstabBonus/m_healthReturn/m_eitrAdd/
        /// m_skill/m_raiseSkillAmount(:434)/m_hitVariant/m_hitType`；`HitData.m_skillRaiseAmount` 默认 1f（HitData:704）。
        /// 推力为 0 → 40 的变化已如实登记在 `docs/参数契约.md` §8.5（端内目检项）。
        /// </summary>
        private HitData BuildHitData(Projectile proj)
        {
            var hit = new HitData();
            hit.m_damage = _shotDamage;
            hit.m_blockable = proj.m_blockable;
            hit.m_dodgeable = proj.m_dodgeable;
            hit.m_pushForce = proj.m_attackForce;
            hit.m_backstabBonus = proj.m_backstabBonus;
            hit.m_hitType = HitData.HitType.PlayerHit;
            hit.m_skill = Skills.SkillType.ElementalMagic;
            hit.m_skillRaiseAmount = 0f;   // 不涨原版元素魔法等级（见方法注释）
            hit.SetAttacker(_caster);
            return hit;
        }

        /// <summary>
        /// 原版命中回调（<see cref="Projectile.m_onHit"/>；反编译依据 `Projectile.OnHit:691` 触发、
        /// `:698 m_owner.RaiseSkill(m_skill, m_raiseSkillAmount)` 涨级、`:717/:723` 命中即毁）：只对**敌对目标**补挂武魂减速。
        /// 原版已挡掉友军/自身（<c>IsValidTarget</c> 早退时根本不会走到这里），本方法的门是第二道事实校验
        /// （地形命中的 collider 上没有 Character ⇒ 自然跳过）。
        /// </summary>
        private void OnBeamHit(Collider collider, Vector3 hitPoint, bool water)
        {
            // V7 委托悬空守卫：连发是 2s（20×0.1s），而末发光束自带 ttl 3s —— 驱动 GameObject 往往**先于末发**
            // 收尾销毁；已挂在投射物上的 m_onHit 委托仍可能在其后触发。Unity 假 null 语义下 this == null 为真，
            // 此时任何字段/transform 访问都可能抛异常，故首行硬挡（与 BossMechanicRuntime.cs:1349 同款写法）。
            if (this == null) return;
            if (water || collider == null) return;
            Character victim = collider.GetComponentInParent<Character>();
            if (victim == null || victim == _caster) return;
            if (!SkillTargetSnapshot.IsHostileEnemy(_caster, victim)) return;
            DdEnemyDebuffs.ApplySlow(victim, _profile.SlowPct, _profile.SlowSeconds);
        }

        /// <summary>
        /// 发射时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>）：
        /// 借用计划每个 <c>damage</c> 块算满伤害、求和得计划总量、摊成单发、按块等比还原、失败文案，
        /// 全在 Core。本载体差异面只剩参数：发数取形参 <paramref name="burstCount"/>（20）、落回份数取档内
        /// <see cref="VanillaBeamRules.BurstCount"/>、倍率 <see cref="VanillaBeamRules.TotalPlanMultiplier"/>
        /// （= 3，保旧 3 火圈重叠 DPS，旧实现是调用方外乘）、次序 DivideThenMultiply、命名 PerShot。
        /// <para>
        /// 仍然成立的两条（随属性链搬进胶水，行为未变）：交付倍率恒 1（不吃真实乘区）；
        /// 本链**刻意不含**四样（base 属性源 / reaction 反应乘区 / 元素 SE / payload 级 stagger·knockback）
        /// —— 当前借用行 S05_A04 均未声明 ⇒ 零差异，一旦声明需在胶水同步。
        /// </para>
        /// </summary>
        private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int burstCount,
            out HitData.DamageTypes damage, out float planTotal)
        {
            float perShot;   // 光束不消费单发值（日志在 Spawn 里按档重算），只作为内核出参接收
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, burstCount, VanillaBeamRules.BurstCount,
                VanillaBeamRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,
                WarnOnce, out damage, out planTotal, out perShot);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaBeam] " + message);
        }
    }
}
