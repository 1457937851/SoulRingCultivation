using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// `apply_debuff:stat=taunt` 宿主真嘲讽组件：
    /// 强制被嘲讽怪物在持续时间内优先锁定施法者为攻击目标（过滤驯服友军与死亡目标）。
    /// </summary>
    public sealed class DdEnemyTaunt : MonoBehaviour
    {
        public const string ZdoTauntTargetKey = "dd_taunt_target";
        public const string ZdoTauntUntilKey = "dd_taunt_until";

        private static readonly Dictionary<int, DdEnemyTaunt> s_active = new Dictionary<int, DdEnemyTaunt>();

        private static readonly FieldInfo FTargetCreature = AccessTools.Field(typeof(MonsterAI), "m_targetCreature");
        private static readonly FieldInfo FLastKnownPos = AccessTools.Field(typeof(MonsterAI), "m_lastKnownTargetPos");
        private static readonly FieldInfo FBeenAtLastPos = AccessTools.Field(typeof(MonsterAI), "m_beenAtLastPos");
        private static readonly FieldInfo FTargetStatic = AccessTools.Field(typeof(MonsterAI), "m_targetStatic");
        private static readonly FieldInfo FTimeSinceSensed = AccessTools.Field(typeof(MonsterAI), "m_timeSinceSensedTargetCreature");
        private static readonly FieldInfo FUnableTimer = AccessTools.Field(typeof(MonsterAI), "m_unableToAttackTargetTimer");

        private Character _self;
        private Character _taunter;
        private ZDOID _taunterZdoid;
        private float _expireAtNet;
        private int _selfId;

        public float ExpireAtNet { get { return _expireAtNet; } }

        public static bool Apply(Character target, Character taunter, float durationSeconds)
        {
            // 控制时长帽（2026-12-09 Q9）：钳**最终值**（executor 的 baseDur×被动×DR 之后的 targetDur 从本口进来），
            // 同时兼底 <c>RPC_TauntEnemy</c> 直调（钳在本函数入口 = 钳在路由之前，双端一致）。
            durationSeconds = SkillControlDurationCaps.ClampTaunt(durationSeconds);
            if (!IsValidTauntPair(target, taunter) || durationSeconds <= 0f) return false;
            try
            {
                float dur = Mathf.Max(0.25f, durationSeconds);
                var comp = target.gameObject.GetComponent<DdEnemyTaunt>();
                if (comp == null) comp = target.gameObject.AddComponent<DdEnemyTaunt>();
                comp.Configure(target, taunter, dur);

                var nv = target.GetComponent<ZNetView>();
                if (nv != null && nv.IsValid())
                {
                    if (nv.IsOwner())
                    {
                        WriteZdo(nv.GetZDO(), taunter.GetZDOID(), SoulRing.NetNow() + dur);
                    }
                    else
                    {
                        CoopSyncManager.RouteEnemyTaunt(target, taunter, dur);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Taunt] Apply failed: " + e.Message);
                }
                return false;
            }
        }

        public static bool IsTaunted(Character target)
        {
            if (target == null) return false;
            DdEnemyTaunt entry;
            if (!s_active.TryGetValue(target.GetInstanceID(), out entry) || entry == null) return false;
            return entry.ResolveValidTaunter() != null;
        }

        public static Character GetValidTaunter(MonsterAI ai)
        {
            if (ai == null) return null;
            DdEnemyTaunt entry;
            if (s_active.TryGetValue(ai.gameObject.GetInstanceID(), out entry) && entry != null)
            {
                return entry.ResolveValidTaunter();
            }

            var nv = ai.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                var zdo = nv.GetZDO();
                if (zdo != null)
                {
                    float until = zdo.GetFloat(ZdoTauntUntilKey, 0f);
                    if (SoulRing.NetNow() < until)
                    {
                        ZDOID zid = zdo.GetZDOID(ZdoTauntTargetKey);
                        Character resolved = ResolveCharacterByZdoid(zid);
                        var selfChar = ai.GetComponent<Character>();
                        if (IsValidTauntPair(selfChar, resolved))
                        {
                            var comp = ai.gameObject.GetComponent<DdEnemyTaunt>() ?? ai.gameObject.AddComponent<DdEnemyTaunt>();
                            comp.Configure(selfChar, resolved, until - SoulRing.NetNow());
                            return resolved;
                        }
                    }
                }
            }
            return null;
        }

        public static void ForceAiTarget(MonsterAI ai, Character taunter)
        {
            if (ai == null || taunter == null) return;
            try
            {
                if (FTargetCreature != null) FTargetCreature.SetValue(ai, taunter);
                if (FLastKnownPos != null) FLastKnownPos.SetValue(ai, taunter.transform.position);
                if (FBeenAtLastPos != null) FBeenAtLastPos.SetValue(ai, false);
                if (FTargetStatic != null) FTargetStatic.SetValue(ai, null);
                if (FTimeSinceSensed != null) FTimeSinceSensed.SetValue(ai, 0f);
                if (FUnableTimer != null) FUnableTimer.SetValue(ai, 0f);
                if (!ai.IsAlerted()) ai.Alert();
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Taunt] ForceAiTarget failed: " + e.Message);
                }
            }
        }

        public static void ClearAll()
        {
            s_active.Clear();
        }

        private void Configure(Character self, Character taunter, float durationSeconds)
        {
            _self = self;
            _selfId = gameObject.GetInstanceID();
            _taunter = taunter;
            _taunterZdoid = taunter != null ? taunter.GetZDOID() : ZDOID.None;
            float candidateUntil = SoulRing.NetNow() + Mathf.Max(0.25f, durationSeconds);
            if (candidateUntil > _expireAtNet) _expireAtNet = candidateUntil;
            s_active[_selfId] = this;

            var ai = self != null ? self.GetBaseAI() as MonsterAI : null;
            if (ai != null) ForceAiTarget(ai, taunter);
        }

        public Character ResolveValidTaunter()
        {
            if (_self == null) _self = GetComponent<Character>();
            if (_self == null || _self.IsDead() || _self.IsTamed())
            {
                ExpireAndDestroy();
                return null;
            }
            if (SoulRing.NetNow() >= _expireAtNet)
            {
                ExpireAndDestroy();
                return null;
            }

            if (_taunter == null && !_taunterZdoid.IsNone())
            {
                _taunter = ResolveCharacterByZdoid(_taunterZdoid);
            }
            if (!IsValidTaunter(_taunter))
            {
                ExpireAndDestroy();
                return null;
            }
            return _taunter;
        }

        private void ExpireAndDestroy()
        {
            if (_selfId != 0)
            {
                DdEnemyTaunt cur;
                if (s_active.TryGetValue(_selfId, out cur) && cur == this) s_active.Remove(_selfId);
            }
            Destroy(this);
        }

        void Update()
        {
            if (ResolveValidTaunter() == null) return;
        }

        void OnDestroy()
        {
            if (_selfId != 0)
            {
                DdEnemyTaunt cur;
                if (s_active.TryGetValue(_selfId, out cur) && cur == this) s_active.Remove(_selfId);
            }
        }

        private static bool IsValidTauntPair(Character target, Character taunter)
        {
            if (target == null || target.IsDead() || target is Player || target.IsTamed()) return false;
            return IsValidTaunter(taunter);
        }

        private static bool IsValidTaunter(Character taunter)
        {
            if (taunter == null || taunter.IsDead()) return false;
            if (taunter.IsTamed() && !(taunter is Player)) return false;
            return true;
        }

        private static Character ResolveCharacterByZdoid(ZDOID zid)
        {
            if (zid.IsNone() || ZNetScene.instance == null) return null;
            var go = ZNetScene.instance.FindInstance(zid);
            return go != null ? go.GetComponent<Character>() : null;
        }

        internal static void WriteZdo(ZDO zdo, ZDOID taunterId, float untilNet)
        {
            if (zdo == null || taunterId.IsNone()) return;
            zdo.Set(ZdoTauntTargetKey, taunterId);
            zdo.Set(ZdoTauntUntilKey, untilNet);
        }
    }

    /// <summary>
    /// `apply_debuff:stat=stun` 短暂硬直/眩晕组件：配合 `Character.Stagger` 在持续时间内暂停怪物 AI 行动。
    /// </summary>
    public sealed class DdEnemyStun : MonoBehaviour
    {
        private static readonly Dictionary<int, DdEnemyStun> s_stunned = new Dictionary<int, DdEnemyStun>();

        private Character _self;
        private int _selfId;
        private float _expireAtNet;

        public static bool Apply(Character target, Vector3 staggerDir, float durationSeconds)
        {
            // 控制时长帽（2026-12-09 Q9）：钳最终值（链尾唯一钳点；NaN/≤0 归 0 = 不施加）。
            durationSeconds = SkillControlDurationCaps.ClampStun(durationSeconds);
            if (target == null || target.IsDead() || target is Player || target.IsTamed() || durationSeconds <= 0f)
                return false;
            try
            {
                // G-1（联机同步修复）：原版 Stagger 只在「本端就是模拟者」（owner / 离线）执行；
                // 非 owner 施法者不再发原版 RPC_Stagger——由新 RPC DdStunEnemy 交 owner 端执行（防双发）。
                var nv = target.GetComponent<ZNetView>();
                bool networked = nv != null && nv.IsValid();
                bool localSim = !networked || nv.IsOwner();
                if (localSim)
                {
                    try { target.Stagger(staggerDir); }
                    catch (Exception se)
                    {
                        if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Stun] Stagger failed: " + se.Message);
                    }
                }

                float dur = Mathf.Max(0.25f, durationSeconds);
                var comp = target.gameObject.GetComponent<DdEnemyStun>();
                if (comp == null) comp = target.gameObject.AddComponent<DdEnemyStun>();
                comp._self = target;
                comp._selfId = target.gameObject.GetInstanceID();
                float until = SoulRing.NetNow() + dur;
                if (until > comp._expireAtNet) comp._expireAtNet = until;
                s_stunned[comp._selfId] = comp;
                target.SetMoveDir(Vector3.zero);
                var ai = target.GetBaseAI();
                if (ai != null) ai.StopMoving();
                // G-1：路由（非 owner ⇒ 一条 RPC 交 owner；owner ⇒ 写 ZDO 单键 until）。
                CoopSyncManager.RouteEnemyStun(target, staggerDir, dur);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Stun] Apply failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 探针波 B（W2b#2）只读：目标剩余眩晕秒数（无眩晕 / 已过期 ⇒ 0）。
        /// 时钟口径与 <see cref="IsStunned"/> 完全一致（SoulRing.NetNow() + _expireAtNet），不另取时钟。
        /// </summary>
        public static float RemainingSeconds(Character target)
        {
            if (target == null) return 0f;
            DdEnemyStun entry;
            if (!s_stunned.TryGetValue(target.gameObject.GetInstanceID(), out entry) || entry == null) return 0f;
            float remaining = entry._expireAtNet - SoulRing.NetNow();
            return remaining > 0f ? remaining : 0f;
        }

        public static bool IsStunned(MonsterAI ai)
        {
            if (ai == null) return false;
            DdEnemyStun entry;
            if (!s_stunned.TryGetValue(ai.gameObject.GetInstanceID(), out entry) || entry == null) return false;
            if (entry._self == null) entry._self = entry.GetComponent<Character>();
            if (entry._self == null || entry._self.IsDead() || entry._self.IsTamed() || SoulRing.NetNow() >= entry._expireAtNet)
            {
                UnityEngine.Object.Destroy(entry);
                return false;
            }
            return true;
        }

        public static void ClearAll()
        {
            s_stunned.Clear();
        }

        /// <summary>
        /// 跨端只读（G-1 联机同步修复）：本端组件（owner 真冻结 / 施法者端本端副本）优先 → owner 写入怪物 ZDO 的
        /// 到期时刻（<see cref="EnemyDebuffSyncRules.StunUntilKey"/>，fail-closed）兜底。供 <c>Snapshot</c> 等
        /// 「别端怪是否被眩晕」读点用；<see cref="IsStunned(MonsterAI)"/> 的语义与方法体一字不动（AI 冻结补丁与探针靠它）。
        /// </summary>
        public static bool IsStunnedCrossEnd(Character target)
        {
            if (target == null) return false;
            if (IsStunned(target.GetBaseAI() as MonsterAI)) return true;
            var nv = target.GetComponent<ZNetView>();
            var zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo == null) return false;
            return EnemyDebuffSyncRules.IsActive(
                zdo.GetFloat(EnemyDebuffSyncRules.StunUntilKey, 0f), SoulRing.NetNow());
        }

        void Update()
        {
            if (_self == null) _self = GetComponent<Character>();
            if (_self == null || _self.IsDead() || _self.IsTamed() || SoulRing.NetNow() >= _expireAtNet)
            {
                Destroy(this);
            }
        }

        void OnDestroy()
        {
            if (_selfId != 0)
            {
                DdEnemyStun cur;
                if (s_stunned.TryGetValue(_selfId, out cur) && cur == this) s_stunned.Remove(_selfId);
            }
        }
    }

    /// <summary>
    /// `apply_debuff:stat=root`（机制补齐波批 3 · P1-4）束缚/定身组件：持续时间内**移速归零**、仍可攻击/转身。
    /// owner 端每帧 <c>SetMoveDir(Vector3.zero)</c> + <c>GetBaseAI().StopMoving()</c>（与 <see cref="DdEnemyStun"/> 同款两行）；
    /// 非 owner 端只做计时与 HUD 观感（改移动无效，等于静默失效）。到期/死亡/驯服 ⇒ 自毁（AI 自然恢复移动）。
    /// </summary>
    public sealed class DdEnemyRoot : MonoBehaviour
    {
        private Character _self;
        private float _expireAtNet;

        /// <summary>剩余定身幅度（%）：未过期 ⇒ 存值；过期 ⇒ 0。HUD/免疫判定的本机读取口。</summary>
        public float CurrentPct { get { return SoulRing.NetNow() < _expireAtNet ? SkillRootRules.FullRootPct : 0f; } }

        /// <summary>施加/续时（幅度合并取强 + 到期取晚的单源在 <see cref="SkillRootRules.MergePct"/>，ZDO 侧同函数）。</summary>
        public void Apply(float seconds)
        {
            // 控制时长帽（2026-12-09 Q9）：钳最终值。组件 Apply 同时是 executor 直调与 RPC_RootEnemy 直调的入口。
            seconds = SkillControlDurationCaps.ClampRoot(seconds);
            if (seconds <= 0f) return;
            float now = SoulRing.NetNow();
            float nextUntil;
            SkillRootRules.MergePct(SkillRootRules.FullRootPct, _expireAtNet, SkillRootRules.FullRootPct, seconds, now, out nextUntil);
            _expireAtNet = nextUntil;
        }

        void Update()
        {
            if (_self == null) _self = GetComponent<Character>();
            if (_self == null || _self.IsDead() || _self.IsTamed() || SoulRing.NetNow() >= _expireAtNet)
            {
                Destroy(this);
                return;
            }
            var nv = _self.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid() && nv.IsOwner())
            {
                _self.SetMoveDir(Vector3.zero);
                var ai = _self.GetBaseAI();
                if (ai != null) ai.StopMoving();
            }
        }
    }

    // 1) MonsterAI.UpdateTarget Postfix：确保嘲讽生效期间目标始终锁定施法者
    [HarmonyPatch(typeof(MonsterAI), "UpdateTarget")]
    public static class PatchMonsterAiTauntUpdateTarget
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(MonsterAI __instance, Humanoid humanoid, float dt, ref bool canHearTarget, ref bool canSeeTarget)
        {
            try
            {
                if (__instance == null) return;
                Character taunter = DdEnemyTaunt.GetValidTaunter(__instance);
                if (taunter == null) return;
                DdEnemyTaunt.ForceAiTarget(__instance, taunter);
                canHearTarget = true;
                canSeeTarget = true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Taunt] UpdateTarget patch failed: " + e.Message);
                }
            }
        }
    }

    // 2) MonsterAI.SetTarget Prefix：嘲讽期间拒绝被其它攻击者抢走仇恨
    [HarmonyPatch(typeof(MonsterAI), "SetTarget")]
    public static class PatchMonsterAiTauntSetTarget
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(MonsterAI __instance, Character attacker)
        {
            try
            {
                if (__instance == null) return true;
                Character taunter = DdEnemyTaunt.GetValidTaunter(__instance);
                if (taunter == null) return true;
                return attacker == taunter;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Taunt] SetTarget patch failed: " + e.Message);
                }
                return true;
            }
        }
    }

    // 3) MonsterAI.UpdateAI Prefix：眩晕硬直期间冻结怪物移动与出招决策
    [HarmonyPatch(typeof(MonsterAI), "UpdateAI")]
    public static class PatchMonsterAiStunUpdate
    {
        [HarmonyPriority(Priority.High)]
        static bool Prefix(MonsterAI __instance, ref bool __result)
        {
            try
            {
                if (__instance == null) return true;
                if (!DdEnemyStun.IsStunned(__instance)) return true;
                __instance.StopMoving();
                var ch = __instance.GetComponent<Character>();
                if (ch != null) ch.SetMoveDir(Vector3.zero);
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Stun] UpdateAI patch failed: " + e.Message);
                }
                return true;
            }
        }
    }
}
