using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m12「原版载体直放」第二棒运行时（片 2）：S02 古树长老真身槽 3 的「根刺投射（借 S06_A03 做 5 发扇射）」
    /// 换成 <b>原版根刺弹幕</b>——直接把原版投射物 prefab <c>gdking_root_projectile</c> 实例化，命中/飞行/销毁
    /// 全归原版 <see cref="Projectile"/>，武魂伤害走「HitData 注入」而不是自造弹道。契约全文见
    /// <see cref="RootBarrageRules"/> 文件头。
    ///
    /// <para>
    /// <b>路径 A（尘 2026-12-03 m12 裁决；m17 已收口伤害链）</b>：本类当波是 <see cref="DdVanillaBeam"/> 的**复制件**
    /// （不泛化、不改名 m11 文件）；**m17「泛化债收敛」波已把六份载体的伤害注入链本体收成 Core 内核
    /// <see cref="VanillaCarrierDoseRules"/> + 胶水 <see cref="DdVanillaCarrierDamage"/>**，本类在该链上只剩参数层
    /// （见下方「伤害链已单源」段）。与 m11 的差异面只有四处，都是本载体的固有事实，禁止「为了统一」抹平：
    /// ① <b>散布</b>：根刺是原版「直线连发 + 散布」⇒ 每发在射向上做两轴小角度抖动（原版
    ///    <c>Attack.FireProjectileBurst</c> 同款：绕 <c>Vector3.up</c> 偏航 + 绕 <c>Cross(dir, up)</c> 俯仰，
    ///    各取 <c>Random.Range(-Spread, Spread)</c> 度；角度单源 <see cref="RootBarrageRules.SpreadDegrees"/>）；
    ///    m11 光束是**零散布**（一束光束，不抖）。
    /// ② <b>零染色</b>：根刺视觉 = 2×ParticleSystem + RandomMovement，**没有 Light 组件**（取证 ④）⇒
    ///    m11 的点光染色路径在这里无对应物，本类**没有** <c>TintPointLights</c>（尘裁决「保真绿色」）。
    /// ③ <b>无减速</b>：prefab <c>m_onHit = null</c>，尘裁决「根刺不减速」⇒ 本类**不挂** <c>m_onHit</c>。
    ///    连带后果：m11 的「委托悬空守卫」（<c>OnBeamHit</c> 首行 <c>this == null</c>，因为驱动先于末发销毁、
    ///    而投射物上的委托仍会回调到已销毁组件）在本载体上**没有对应对象** —— 本类不向投射物注册任何委托，
    ///    投射物内部状态全在原版手里。本类残留的悬空面只有「施法者先死」：由 <see cref="Update"/> 与
    ///    <see cref="FireShot"/> 两处 <c>_caster == null</c>（Unity 假 null 语义）硬挡。
    /// ④ <b>手感回填</b>：根刺 <c>m_attackForce=0</c>（无推力）/ <c>m_blockable=false</c> /
    ///    <c>m_dodgeable=false</c> / <c>m_backstabBonus=4</c>（取证 ⑥）——**绝不**套 m11 光束的 force 40。
    /// </para>
    ///
    /// <para>
    /// <b>伤害注入链（与 <see cref="DdVanillaBeam"/> / <c>SkillPayloadExecutor.ExecuteDamage</c> 同口径）</b>：
    /// 借用计划的效果块逐个解析系数（<see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/>，交付倍率恒 1 ——
    /// 机制位不吃真身乘区）→ <see cref="CombatDamageApplier.ComputeSkillDamage"/>（多段组成按各自 payloadIndex 切段）
    /// → 求和得**计划总量** → <see cref="RootBarrageRules.PerShotDamage"/>（总量 ÷ 发数）→ 按比例还原每个伤害块
    /// （保类型组成，本波 = pierce）→ 落进 <see cref="HitData"/>。命中帧由原版 <c>Projectile</c> 把这份 HitData
    /// 抄进实例字段后再逐目标发 <c>Character.Damage</c>（伤害/抗性/护盾全部走原版管线）。
    /// **m17 起这条链（遍历/累加/摊分/按块还原/失败文案）已收敛到 <see cref="VanillaCarrierDoseRules"/> 内核单源**
    /// + 胶水 <see cref="DdVanillaCarrierDamage"/>；上面与下面描述的是语义与参数口径，不再有第二份实现。
    /// 与 ExecuteDamage 的**两处刻意差别**（都是本载体的成立前提，禁「补回」）：
    /// ① 不置 <c>SkillHitScope</c>（命中在若干帧后才发生，scope 早退出；压制门靠「借用行不声明 suppress」保证放行）；
    /// ② 不逐目标写 <c>m_point/m_dir</c>（由原版按真实命中点/弹道填写，这正是原版载体的价值）。
    /// </para>
    ///
    /// <para>
    /// <b>伤害链已单源（m17 销账，取代 m12 的「单向互指」约定）</b>：<see cref="TryBuildShotDamage"/> 现在只剩
    /// 一次 <see cref="DdVanillaCarrierDamage.TryBuildDose"/> 调用（发数 / 回落份数 / 倍率 / 次序 / 命名全部按档传参），
    /// 本体不再持有 <c>ComputePayloadCoeff</c> / <c>ComputeSkillDamage</c> / <c>WriteDamage</c> / 拆分口径任何一份算术。
    /// 因此 m12 时代「两处逐行等价、CSV 属性链改动两处同改、指路注释单向」这套维护成本**整体消失**：
    /// 属性链全仓只有一处（胶水），宿主里若再长出算术立即被薄调用锁判红
    /// （<c>RootBarrageWiringLockTests.RootBarrage_DamageChain_DelegatesToSharedKernel_ThinCall</c>）。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径</b>：实例化后**保留根 ZNetView**（<c>Awake</c> 建 ZDO ⇒ 原版同步链按同步距离把孢子弹复制给队友，
    /// 零新增 RPC）；剥掉根 ZNetView 会让投射物原地不动、永不命中（m8-s07 片 5.1 踩过的坑）。
    /// 销毁一律 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/>（ttl 6s + 1s 兜底 = 7s，覆盖命中后 stayTTL 1s；
    /// 原版 prefab 自带 6s 自毁为主），禁裸 <c>UnityEngine.Object.Destroy</c> / 裸 <c>ZNetScene.Destroy</c>。
    /// 本类**自己**的驱动 GameObject 没有 ZNetView（纯本地调度器），随 <c>Destroy(gameObject)</c> 收尾
    /// （与 <c>DdVolleyFan</c> / <see cref="DdVanillaBeam"/> 同口径）。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败（prefab 改名/移除）、缺 <c>Projectile</c> 组件、计划无伤害块、总量 ≤ 0
    /// ——全部 <see cref="WarnOnce"/> 告警并如实返回 false（不抛异常、不静默生成一发 0 伤害的假孢子弹）。
    /// </para>
    /// </summary>
    public sealed class DdRootBarrage : MonoBehaviour
    {
        /// <summary>已告警过的失败点（只吵一次：逐发重试失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>手感漂移诊断是否已跑过（首检即止：见 <see cref="WarnFeelDrift"/>）。</summary>
        private static bool s_feelDriftChecked;

        private Player _caster;
        private RootBarrageProfile _profile;
        private HitData.DamageTypes _shotDamage;
        private Vector3 _dir;
        private float _nextShotAt;
        private int _shotsFired;

        /// <summary>
        /// 拉起一次 25 连发原版根刺弹幕。返回 false = 前置失败（已诚实告警），调用方据此按 0 发汇报、
        /// 不静默算作命中。伤害与基准方向都在**此刻**定下（发射时刻算伤害），25 发共用同一份数值
        /// （防同一次施放内属性漂移导致总量不等值）；每发的**散布抖动**在发射帧现算（见 <see cref="ShotDirection"/>）。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, RootBarrageProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，原版根刺弹幕未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName) || profile.BurstCount <= 0)
            {
                WarnOnce("profile-disabled", "根刺档未启用（Enabled/PrefabName/BurstCount 非法），原版根刺弹幕未生成");
                return false;
            }
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，原版根刺弹幕未生成");
                return false;
            }
            if (ZNetScene.instance.GetPrefab(profile.PrefabName) == null)
            {
                WarnOnce("prefab-" + profile.PrefabName,
                    "原版 prefab 取件失败（资源改名/移除？）：" + profile.PrefabName + " —— 本发降级为无弹幕");
                return false;
            }

            HitData.DamageTypes damage;
            float planTotal;
            if (!TryBuildShotDamage(soul, plan, profile.BurstCount, out damage, out planTotal)) return false;

            // 方向：施法者胸口 → 瞄准点，**水平化**（与 DdVolleyFan / DdVanillaBeam 基准方向同口径）。
            // 为什么水平：瞄准点按地面落点取（SnapToGround），保留俯角会让孢子弹一出门就啃地形、零命中；
            // 观感归端内目检项。散布抖动叠加在这个水平基准方向上（每发独立）。
            Vector3 chest = caster.transform.position + Vector3.up * 1.15f;
            Vector3 fwd = aimCenter - chest;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = caster.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            var go = new GameObject("dd_root_barrage");
            go.transform.position = caster.transform.position;
            var barrage = go.AddComponent<DdRootBarrage>();
            barrage._caster = caster;
            barrage._profile = profile;
            barrage._shotDamage = damage;
            barrage._dir = fwd;
            barrage._nextShotAt = Time.time;   // 第一发立即

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[RootBarrage] 发射 prefab=" + profile.PrefabName
                    + " plan=" + plan.SkillId
                    + " planTotal=" + planTotal.ToString("0.##")
                    + " x" + RootBarrageRules.TotalPlanMultiplier.ToString("0.#") + "=" + (planTotal * RootBarrageRules.TotalPlanMultiplier).ToString("0.##")
                    + " perShot=" + (RootBarrageRules.PerShotDamage(planTotal, profile.BurstCount) * RootBarrageRules.TotalPlanMultiplier).ToString("0.###")
                    + " burst=" + profile.BurstCount + "x" + profile.BurstIntervalSeconds.ToString("0.##") + "s"
                    + " speed=" + profile.Speed.ToString("0.#") + "m/s"
                    + " spread=" + profile.SpreadDegrees.ToString("0.#") + "deg");
            }
            return true;
        }

        void Update()
        {
            // 悬空面①（施法者先死/先失效）：取消后续连发（已发射的孢子弹照常飞行结算）。
            // Unity 假 null 语义 ⇒ 被判销毁的 Player 这里 `== null` 为真，不会漏挡。
            if (_caster == null || _caster.IsDead())
            {
                Destroy(gameObject);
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
        /// 每发方向 = 水平基准方向 + 原版同款两轴散布抖动。
        /// <para>
        /// 反编译依据（<c>Attack.FireProjectileBurst</c>）：先算 <c>axis2 = Cross(vector, up)</c>，
        /// 然后 <c>vector = AngleAxis(Random.Range(-a, a), axis2) * vector</c>（俯仰），
        /// 再 <c>vector = AngleAxis(Random.Range(-a, a), up) * vector</c>（偏航）。本方法照抄这两步与顺序，
        /// 只把 <c>a</c> 换成档内 <see cref="RootBarrageProfile.SpreadDegrees"/>（角度单源在 Core）。
        /// 为什么不用 `m_circularProjectileLaunch` 那条环状分支：那是「环形齐射」演出（原版根刺不用它，
        /// 取证 `launchAngle=0 / attackAngle=90` 也不是环状），本载体要的是「直线连发 + 小抖动」。
        /// </para>
        /// </summary>
        private Vector3 ShotDirection()
        {
            float spread = _profile.SpreadDegrees;
            Vector3 dir = _dir;
            if (spread <= 0f) return dir;   // 档内=0 时退化为纯直线（不抖），保留语义完整

            Vector3 pitchAxis = Vector3.Cross(dir, Vector3.up);
            if (pitchAxis.sqrMagnitude > 1e-6f)
            {
                dir = Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), pitchAxis) * dir;
            }
            dir = Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), Vector3.up) * dir;
            return dir;
        }

        /// <summary>
        /// 单发：非激活暂存实例化（挂起 Awake ⇒ 激活前可安全写字段）→ 构造 HitData → <c>Setup</c> →
        /// 脱离暂存即激活（<c>ZNetView.Awake</c> 建 ZDO ⇒ 全队可见）→ 兜底定时销毁。
        /// 结构与 <c>DdVanillaBeam.FireShot</c> 同构；差异=散布方向（<see cref="ShotDirection"/>）、
        /// 无点光染色、无 <c>m_onHit</c>。
        /// </summary>
        private void FireShot()
        {
            if (_caster == null) return;   // 悬空面②（同 Update 首行；此处再挡一次，防同帧内施法者被销毁）
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(_profile.PrefabName) : null;
            if (prefab == null)
            {
                WarnOnce("prefab-" + _profile.PrefabName, "原版 prefab 取件失败（逐发重试中）：" + _profile.PrefabName);
                return;
            }

            Vector3 origin = _caster.transform.position + Vector3.up * 1.15f + _dir * RootBarrageRules.LaunchOffsetMeters;
            Vector3 shotDir = ShotDirection();
            Quaternion rot = Quaternion.LookRotation(shotDir);

            GameObject staging = new GameObject("dd_root_staging");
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

                Projectile proj = go.GetComponent<Projectile>();
                if (proj == null)
                {
                    // 不裸 Destroy：实例仍是暂存节点的子物体，finally 里销毁暂存即回收（零泄漏）
                    // 熔断：缺 Projectile = 载体级故障（prefab 被改/换型），逐发重试无意义 ⇒ 置满发数，
                    // 与 instantiate-null / catch 两条失败路径一致（否则会 25 次重试刷屏 + 25 个空壳实例）。
                    WarnOnce("no-projectile", "prefab 缺 Projectile 组件：" + _profile.PrefabName);
                    _shotsFired = _profile.BurstCount;
                    return;
                }

                HitData hit = BuildHitData(proj);
                // hitNoise = -1 ⇒ 保留 prefab 自带噪声（Setup 只在 >=0 时覆写）；weapon/ammo = null（非物品投射）
                // owner 必传施法者：原版友军筛选（m_hitFriendly/m_hitOwner 均 false）靠 owner 判定敌我，
                // owner=null 会跳过筛选 ⇒ 可能误伤自己/队友。
                proj.Setup(_caster, shotDir * _profile.Speed, -1f, hit, null, null);

                // 与 m11 的差异③：**不挂 m_onHit**（根刺不减速；prefab 自身也没有 onHit 委托）。
                // 命中特效 vfx_gdking_projectile_hit / sfx_gdking_projectile_hit 由 prefab 的 m_hitEffects
                // 自带（EffectList.Create 直接 Instantiate 序列化引用，取证 ⑤ 已澄清 GetPrefab=NULL 属正常），
                // 本类**不需要也不得**补挂命中特效。

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO，原版同步链把孢子弹复制给队友）。
                // 为什么必须保留根网络面：Projectile.FixedUpdate:257 `if (!m_nview.IsValid()) return;`
                // —— 没有有效 ZNetView 时它**连飞行都不做**，剥了根 = 孢子弹钉在原地永不命中。
                go.transform.SetParent(null, true);

                // 兜底销毁：ttl(6s) + 1s = 7s（必须覆盖命中后 stayTTL 1s）；原版 prefab 自带自毁为主，
                // 这一步只兜「自毁没跑」的残余。
                ZNetDestroyUtil.ScheduleDestroyTree(go, RootBarrageRules.BackupLifetimeSeconds);
            }
            catch (Exception e)
            {
                // G5 熔断：Instantiate / Setup 任一步抛异常时，**不再每 0.1s 重试**（25 发逐发重试会把日志打爆、
                // 每次还留一个半初始化的 staging 实例）。做法=置满发数，让下一帧 Update 走正常收尾自杀；
                // 已发射的孢子弹照常飞行结算。异常必须如实进日志（Gate b 禁静默 catch）。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[RootBarrage] 发射异常，本发熔断并停止后续连发：" + e.Message);
                _shotsFired = _profile.BurstCount;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>（逐字段对齐 <see cref="DdVanillaBeam"/> 的收尾段）。
        /// <b>关键</b>：<c>m_skillRaiseAmount = 0f</c> —— 原版 <c>Projectile.Setup</c> 会把它抄进
        /// <c>m_raiseSkillAmount</c>，命中帧据此 <c>RaiseSkill(skill, 0)</c>；不置 0 就会白涨原版元素魔法等级。
        /// <b>手感回填</b>：把 prefab 自带的「可格挡/可闪避/推力/背刺」原值写进 HitData —— Setup 用 HitData
        /// 整组覆盖这些字段，不回填就被 HitData 默认值（false/0）抹平。根刺取证实测 =
        /// <c>force 0 / blockable false / dodgeable false / backstab 4</c>（<see cref="RootBarrageRules"/> 单源），
        /// **绝不用 m11 光束的 force 40**。写入值来自 prefab 实例（原版真值优先），随后
        /// <see cref="WarnFeelDrift"/> 与取证快照比对，漂移只告警不改行为。
        /// 反编译依据（assembly_valheim 1.0.21 / ilspy）：<c>Projectile.Setup:408-461</c> — 传入 hitData 时整组覆盖
        /// <c>m_damage/m_blockable/m_dodgeable/m_attackForce/m_backstabBonus/m_healthReturn/m_eitrAdd/
        /// m_skill/m_raiseSkillAmount(:434)/m_hitVariant/m_hitType</c>；<c>HitData.m_skillRaiseAmount</c> 默认 1f（HitData:704）。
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
            WarnFeelDrift(proj);
            return hit;
        }

        /// <summary>
        /// 手感值漂移诊断（只告警、不改行为）：<see cref="RootBarrageRules"/> 里的四个手感常量是取证快照；
        /// 若原版 prefab 在版本升级里改了这几个值，行为仍按 prefab 真值走（原版保真优先），但日志会明确指出
        /// 「取证快照过期」——避免 25 连发突然开始推怪/可格挡时排查无门（照 m11「零静默/失败诚实」口径）。
        /// <para>
        /// <b>首检即止</b>：漂移是 prefab 级事实（同一 prefab 的所有实例都一样），检一次就够；
        /// 否则 25 发 × 4 字段 = 100 次无效字符串拼接（WarnOnce 虽去重日志，但拼接本身已发生）。
        /// </para>
        /// </summary>
        private static void WarnFeelDrift(Projectile proj)
        {
            if (proj == null || s_feelDriftChecked) return;
            s_feelDriftChecked = true;
            if (proj.m_blockable != RootBarrageRules.VanillaBlockable)
                WarnOnce("drift-blockable", "prefab 手感漂移：m_blockable=" + proj.m_blockable + "（取证快照 false）");
            if (proj.m_dodgeable != RootBarrageRules.VanillaDodgeable)
                WarnOnce("drift-dodgeable", "prefab 手感漂移：m_dodgeable=" + proj.m_dodgeable + "（取证快照 false）");
            if (!Mathf.Approximately(proj.m_attackForce, RootBarrageRules.VanillaAttackForce))
                WarnOnce("drift-force", "prefab 手感漂移：m_attackForce=" + proj.m_attackForce + "（取证快照 0=无推力）");
            if (!Mathf.Approximately(proj.m_backstabBonus, RootBarrageRules.VanillaBackstabBonus))
                WarnOnce("drift-backstab", "prefab 手感漂移：m_backstabBonus=" + proj.m_backstabBonus + "（取证快照 4）");
        }

        /// <summary>
        /// 发射时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>）：
        /// 借用计划每个 <c>damage</c> 块算满伤害、求和得计划总量、摊成单发、按块等比还原、失败文案，全在 Core。
        /// <para>
        /// <b>旧的「与 <c>VanillaBeamRuntime.TryBuildShotDamage</c> 逐行等价」双写已在 m17 销账</b>：
        /// 两份宿主现在只剩「按档传参」一行，不再有可漂移的算术。本载体差异面只剩参数：发数取形参
        /// <paramref name="burstCount"/>（25）、落回份数取档内 <see cref="RootBarrageRules.BurstCount"/>、
        /// 倍率 <see cref="RootBarrageRules.TotalPlanMultiplier"/>（5，旧实现调用方外乘）、
        /// 次序 DivideThenMultiply、命名 PerShot。
        /// </para>
        /// </summary>
        private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int burstCount,
            out HitData.DamageTypes damage, out float planTotal)
        {
            float perShot;   // 根刺不消费单发值（日志在 Spawn 里按档重算），只作为内核出参接收
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, burstCount, RootBarrageRules.BurstCount,
                RootBarrageRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,
                WarnOnce, out damage, out planTotal, out perShot);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[RootBarrage] " + message);
        }
    }
}
