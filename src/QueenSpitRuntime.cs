using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m14-s06-queen 片 5：S06 蜂后真身槽 5「酸液弹幕」——**范式 A 原版载体直放第三棒**。
    /// 直接把原版投射物 prefab <c>SeekerQueen_projectile_spit</c> 实例化，飞行/命中/溅射/残留全归原版
    /// <see cref="Projectile"/>，武魂伤害走「HitData 注入」而不是自造弹道。契约与常量全文见
    /// <see cref="QueenSkillRules"/> 文件头。
    ///
    /// <para>
    /// <b>路径 A（m14 沿用 m11/m12 裁决）</b>：本类当波是 <see cref="DdRootBarrage"/> / <c>DdVanillaBeam</c> 的**第三份复制**
    /// （不泛化、不改那两处文件）；**m17「泛化债收敛」波已把六份载体的伤害注入链本体收成 Core 内核
    /// <see cref="VanillaCarrierDoseRules"/> + 胶水 <see cref="DdVanillaCarrierDamage"/>**，本类在该链上只剩参数层
    /// （见下方「泛化债」段）。本载体与其余五份的差异面都是载体固有事实，禁止「为了统一」抹平：
    /// ① 酸液是**抛物线**（prefab `gravity = 10`）⇒ 发射方向按弹道补抬升（<see cref="QueenSkillRules.SpitBallisticLiftMeters"/>）；
    ///    光束/根刺都是直线；
    /// ② 酸液实例**必须把 `m_spawnOnHit` 剥成 null**（否则命中有 30% 概率原地孵出**敌对** SeekerBrood，
    ///    `maxSpawned = 30`）—— 这是本载体**唯一**的破坏性字段，见 <see cref="FireShot"/>；
    /// ③ 酸液保留 prefab 自带的 `aoe = 1.5` 溅射与「命中后残留 1s 酸液滩」（`m_stayAfterHit* + m_stayTTL`），
    ///    这两项**刻意不动**（原版手感）；兜底销毁因此要覆盖 ttl4 + 停留1 = 5s。
    /// </para>
    ///
    /// <para>
    /// <b>伤害注入链（语义如上，实现已单源 —— 见下方「泛化债」段）</b>：语义上仍是「借用计划的每个 damage 块按同款
    /// 系数解析 → 求和得计划总量 → 摊成单发（总量 ÷ 发数 × 倍率 1）→ 按块等比还原（保类型组成）→ 落进
    /// <see cref="HitData"/>」，但**实现全仓只有一份**：Core 内核 <see cref="VanillaCarrierDoseRules"/>（算术 +
    /// 失败文案）+ 胶水 <see cref="DdVanillaCarrierDamage"/>（合成 <see cref="LearnedSkill"/> /
    /// <see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/> 交付倍率恒 1 /
    /// <see cref="CombatDamageApplier.ComputeSkillDamage"/> 按 payloadIndex 切段 / 按块 WriteDamage 累加）。
    /// 本类**只传参**，不含任何算术。命中帧由原版 <c>Projectile</c> 把这份 HitData 抄进实例字段后再逐目标发
    /// <c>Character.Damage</c>（伤害/抗性/护盾/格挡/闪避全部走原版管线）。
    /// </para>
    ///
    /// <para>
    /// <b>泛化债：m17 已销（伤害链部分）</b>：
    /// 旧债（m12② 首记 → m14 三审 V5 重估 → m16 S08 冰刺雨成为第四棒）是「全仓四份逐行等价的伤害注入链」：
    /// <c>VanillaBeamRuntime</c> / <c>RootBarrageRuntime</c> / 本类 / <c>DdFrozenKingSpike</c>（另有毒云/新星
    /// 两份 Aoe 载体同构的 tick 链），CSV 属性链任何改动必须六处同改。
    /// **m17 泛化债收敛波**把六份链的**服务链本体**收成 Core 一份纯函数内核
    /// （<see cref="VanillaCarrierDoseRules"/>）+ 插件侧薄胶水（<see cref="DdVanillaCarrierDamage"/>）：
    /// 遍历 → 委托算伤 → 累加 → 摊分（位级保序）→ 按块等比还原 → 失败文案，全部只有一处；
    /// 六份宿主只剩「按档传参」那一层，差异面（发数 / 倍率 / 次序 / 命名）变成显式参数而不是复制件。
    /// 守护从「逐行等价锁」换成「薄调用锁 + 内核单源锁 + 位级相等锁 + 次序锁」：宿主里再长出一份算术
    /// （<c>ComputePayloadCoeff</c> / <c>ComputeSkillDamage</c> / <c>WriteDamage</c> / <c>splitScale</c>）立即判红。
    /// **仍未收敛的只剩 <c>BuildHitData</c>**（四份 Projectile 逐字等价 + 两份 Aoe 差异较大，m17 刻意不碰）
    /// ——那份等价锁与本类的 <c>BuildHitData_IsLineByLineEquivalentToRootBarrage</c> 仍在位。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径</b>：实例化后**保留根 ZNetView**（<c>Awake</c> 建 ZDO ⇒ 原版同步链按同步距离把酸液弹复制给队友，
    /// 零新增 RPC）；剥掉根 ZNetView 会让投射物原地不动、永不命中（m8-s07 片 5.1 踩过的坑）。
    /// 销毁一律 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/>（ttl 4s + 1s 兜底 = 5s；原版 prefab 自带 4s 自毁为主）。
    /// 本类自己的驱动 GameObject 没有 ZNetView（纯本地调度器），随 <c>Destroy(gameObject)</c> 收尾。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败（prefab 改名/移除）、缺 <c>Projectile</c> 组件、计划无伤害块、总量 ≤ 0
    /// —— 全部 <see cref="WarnOnce"/> 告警并如实返回 false（不抛异常、不静默生成一发 0 伤害的假酸液）。
    /// </para>
    /// </summary>
    public sealed class DdQueenSpit : MonoBehaviour
    {
        /// <summary>已告警过的失败点（只吵一次：逐发重试失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>手感漂移诊断是否已跑过（首检即止：见 <see cref="WarnFeelDrift"/>）。</summary>
        private static bool s_feelDriftChecked;

        /// <summary>发射帧用的水平距离（弹道抬升的显示/日志输入；Spawn 时算一次，连发期不变）。</summary>
        private float _flatDistance;

        private Player _caster;
        private QueenSpitProfile _profile;
        private HitData.DamageTypes _shotDamage;
        private Vector3 _dir;
        private float _nextShotAt;
        private int _shotsFired;

        /// <summary>
        /// 拉起一次 20 连发原版酸液弹幕。返回 false = 前置失败（已诚实告警），调用方据此按 0 发汇报。
        /// 伤害与基准方向在**此刻**定下（发射时刻算伤害），20 发共用同一份数值；每发的散布抖动在发射帧现算。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, QueenSpitProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，原版酸液弹幕未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName) || profile.BurstCount <= 0)
            {
                WarnOnce("profile-disabled", "酸液档未启用（Enabled/PrefabName/BurstCount 非法），原版酸液弹幕未生成");
                return false;
            }
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，原版酸液弹幕未生成");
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

            // 方向：施法者胸口 → 瞄准点（**含仰角**）。抬升与符号全部在 Core 纯函数里
            // （`QueenSkillRules.SpitLaunchDirection`，Y 分量恒正 = 上仰）——宿主只做 Vector3 ↔ float 搬运，
            // 绝不再自己摆 `Quaternion.AngleAxis(±pitch, …)`（微补片 G1：首版左轴配负角，实际是俯角，瞄远砸近）。
            Vector3 chest = caster.transform.position + Vector3.up * 1.15f;
            // 水平退化回落也走全仓单源（拍平→回落→再拍平→归一），只在这里换成 Core 的 DdVec3 值类型喂纯函数
            Vector3 fallbackForward = DdHorizontalAim.Flatten(caster.transform.forward, Vector3.forward);
            DdVec3 launch = QueenSkillRules.SpitLaunchDirection(
                new DdVec3(chest.x, chest.y, chest.z),
                new DdVec3(aimCenter.x, aimCenter.y, aimCenter.z),
                new DdVec3(fallbackForward.x, 0f, fallbackForward.z));
            Vector3 fwd = new Vector3(launch.X, launch.Y, launch.Z);
            if (fwd.sqrMagnitude <= 1e-6f) fwd = fallbackForward;
            fwd = fwd.normalized;
            float flatDistance = DdVec3.HorizontalDistance(
                new DdVec3(chest.x, 0f, chest.z), new DdVec3(aimCenter.x, 0f, aimCenter.z));
            var go = new GameObject("dd_queen_spit");
            go.transform.position = caster.transform.position;
            var spit = go.AddComponent<DdQueenSpit>();
            spit._caster = caster;
            spit._profile = profile;
            spit._shotDamage = damage;
            spit._dir = fwd;
            spit._flatDistance = flatDistance;
            spit._nextShotAt = Time.time;   // 第一发立即

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[QueenSpit] 发射 prefab=" + profile.PrefabName
                    + " plan=" + plan.SkillId
                    + " planTotal=" + planTotal.ToString("0.##")
                    + " x" + QueenSkillRules.SpitTotalPlanMultiplier.ToString("0.#") + "="
                    + (planTotal * QueenSkillRules.SpitTotalPlanMultiplier).ToString("0.##")
                    + " perShot=" + (QueenSkillRules.SpitPerShotDamage(planTotal, profile.BurstCount)
                        * QueenSkillRules.SpitTotalPlanMultiplier).ToString("0.###")
                    + " burst=" + profile.BurstCount + "x" + profile.BurstIntervalSeconds.ToString("0.##") + "s"
                    + " speed=" + profile.Speed.ToString("0.#") + "m/s"
                    + " spread=" + profile.SpreadDegrees.ToString("0.#") + "deg"
                    + " dist=" + flatDistance.ToString("0.#") + "m"
                    + " lift=" + QueenSkillRules.SpitBallisticLiftMeters(flatDistance, profile.Speed).ToString("0.##") + "m"
                    + " spawnOnHit=stripped");
            }
            return true;
        }

        void Update()
        {
            // 悬空面①（施法者先死/先失效）：取消后续连发（已发射的酸液照常飞行结算）。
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
        /// 每发方向 = Core 算好的**含仰角**基准方向 + 原版同款两轴散布抖动。
        /// 重点：抖动的枢轴只能绕着「已上仰的方向」做（下面两个轴均由 `dir` 派生）⇒
        /// 散布不会推翻抬升，也不会把上仰翻成下压（微补片 G1 的宿主侧守护）。
        /// </summary>
        private Vector3 ShotDirection()
        {
            Vector3 baseDir = _dir;   // _dir = Spawn 时由 Core 算出的含仰角方向
            float spread = _profile.SpreadDegrees;
            if (spread <= 0f) return baseDir;   // 档内=0 时退化为纯弹道（不抖）

            Vector3 dir = baseDir;
            Vector3 spreadPitchAxis = Vector3.Cross(dir, Vector3.up);
            if (spreadPitchAxis.sqrMagnitude > 1e-6f)
            {
                dir = Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), spreadPitchAxis.normalized) * dir;
            }
            dir = Quaternion.AngleAxis(UnityEngine.Random.Range(-spread, spread), Vector3.up) * dir;
            return dir;
        }

        /// <summary>
        /// 单发：非激活暂存实例化（挂起 Awake ⇒ 激活前可安全写字段）→ **剥 `m_spawnOnHit`** → 构造 HitData →
        /// <c>Setup</c> → 脱离暂存即激活（<c>ZNetView.Awake</c> 建 ZDO ⇒ 全队可见）→ 兜底定时销毁。
        /// </summary>
        private void FireShot()
        {
            if (_caster == null) return;   // 悬空面②（同 Update 首行；再挡一次防同帧内施法者被销毁）
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(_profile.PrefabName) : null;
            if (prefab == null)
            {
                WarnOnce("prefab-" + _profile.PrefabName, "原版 prefab 取件失败（逐发重试中）：" + _profile.PrefabName);
                return;
            }

            Vector3 origin = _caster.transform.position + Vector3.up * 1.15f + _dir * QueenSkillRules.SpitLaunchOffsetMeters;
            Vector3 shotDir = ShotDirection();
            Quaternion rot = Quaternion.LookRotation(shotDir);

            GameObject staging = new GameObject("dd_queen_spit_staging");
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
                    WarnOnce("no-projectile", "prefab 缺 Projectile 组件：" + _profile.PrefabName);
                    _shotsFired = _profile.BurstCount;
                    return;
                }

                // ★命门：剥掉原版孵化链（chance0.3 → 原地孵敌对 SeekerBrood，maxSpawned30）。
                // 必须在 Setup 之前剥：Projectile.Setup 会读 m_spawnOnHit 决定是否把伤害清零
                // （`m_spawnOnHit != null && m_onlySpawnedProjectilesDealDamage ⇒ m_damage.Modify(0f)`，
                // 反编译 Projectile.cs:438），先剥干净再注入才是「纯伤害弹」。
                proj.m_spawnOnHit = null;

                HitData hit = BuildHitData(proj);
                // hitNoise = -1 ⇒ 保留 prefab 自带噪声（Setup 只在 >=0 时覆写）；weapon/ammo = null（非物品投射）
                // owner 必传施法者：原版友军筛选靠 owner 判定敌我，owner=null 会跳过筛选 ⇒ 可能误伤自己/队友。
                proj.Setup(_caster, shotDir * _profile.Speed, -1f, hit, null, null);

                // 本体不改 prefab 的 aoe（1.5 溅射）与 stayAfterHit*（命中残留 1s）：那是原版手感，
                // 兜底销毁时长已按 ttl4 + stayTTL1 = 5s 覆盖（QueenSkillRules.SpitBackupLifetimeSeconds）。
                // 命中特效 SeekerQueen_spithit 也由 prefab 的 m_hitEffects 自带（EffectList.Create 直接 Instantiate）。

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO，原版同步链把酸液复制给队友）。
                go.transform.SetParent(null, true);

                ZNetDestroyUtil.ScheduleDestroyTree(go, QueenSkillRules.SpitBackupLifetimeSeconds);
            }
            catch (Exception e)
            {
                // G5 熔断：Instantiate / Setup 任一步抛异常时**不再每 0.1s 重试**（20 发逐发重试会把日志打爆）。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[QueenSpit] 发射异常，本发熔断并停止后续连发：" + e.Message);
                _shotsFired = _profile.BurstCount;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>（逐字段对齐 <see cref="DdRootBarrage"/> 的收尾段）。
        /// <b>关键</b>：<c>m_skillRaiseAmount = 0f</c> —— 原版 <c>Projectile.Setup</c> 会把它抄进
        /// <c>m_raiseSkillAmount</c>，命中帧据此 <c>RaiseSkill(skill, 0)</c>；不置 0 就会白涨原版元素魔法等级。
        /// <b>手感回填</b>：<c>Setup</c> 用 HitData 整组覆盖 blockable/dodgeable/pushForce/backstabBonus，
        /// 不回填就被 HitData 默认值抹平。酸液取证实测 = force 0 / blockable true / dodgeable true / backstab 4
        /// （单源 <see cref="QueenSkillRules"/>），写入值优先取 prefab 实例（原版真值），漂移只告警不改行为。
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
        /// 手感值漂移诊断（只告警、不改行为；首检即止 —— 漂移是 prefab 级事实，20 发不必检 20 次）。
        /// </summary>
        private static void WarnFeelDrift(Projectile proj)
        {
            if (proj == null || s_feelDriftChecked) return;
            s_feelDriftChecked = true;
            if (proj.m_blockable != QueenSkillRules.SpitBlockable)
                WarnOnce("drift-blockable", "prefab 手感漂移：m_blockable=" + proj.m_blockable + "（取证快照 true）");
            if (proj.m_dodgeable != QueenSkillRules.SpitDodgeable)
                WarnOnce("drift-dodgeable", "prefab 手感漂移：m_dodgeable=" + proj.m_dodgeable + "（取证快照 true）");
            if (!Mathf.Approximately(proj.m_attackForce, QueenSkillRules.SpitAttackForce))
                WarnOnce("drift-force", "prefab 手感漂移：m_attackForce=" + proj.m_attackForce + "（取证快照 0=无推力）");
            if (!Mathf.Approximately(proj.m_backstabBonus, QueenSkillRules.SpitBackstabBonus))
                WarnOnce("drift-backstab", "prefab 手感漂移：m_backstabBonus=" + proj.m_backstabBonus + "（取证快照 4）");
        }

        /// <summary>
        /// 发射时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>：
        /// 遍历 → 累加 → 摊分 → 按块等比还原 → 失败文案全在 Core，本宿主只剩「按档传参」这一层）。
        /// 本载体差异面只剩参数：发数取形参 <paramref name="burstCount"/>（20）、回落份数取档内
        /// <see cref="QueenSkillRules.SpitBurstCount"/>、倍率 <see cref="QueenSkillRules.SpitTotalPlanMultiplier"/>（= 1）、
        /// 次序 DivideThenMultiply。
        /// </summary>
        private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int burstCount,
            out HitData.DamageTypes damage, out float planTotal)
        {
            float perShot;   // 酸液不消费单发值（日志在 Spawn 里按档重算），只作为内核出参接收
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, burstCount, QueenSkillRules.SpitBurstCount,
                QueenSkillRules.SpitTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,
                WarnOnce, out damage, out planTotal, out perShot);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[QueenSpit] " + message);
        }
    }
}
