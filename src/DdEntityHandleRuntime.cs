using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// G36（13 单范围 6）实体句柄运行时 —— **本机 owner 权威 L1 的宿主薄壳**。
    ///
    /// 职责（设计契约：.scratch/m8-custom-soul-skill-platform/g36-entity-handle-authority-design.md）：
    ///   * **唯一写入口**：<see cref="Register"/>/<see cref="Unregister"/> 是账本全仓唯一的写路径
    ///     （Core 账本 `_ledger.Register` 只出现在本文件，xUnit 源码锁）；其余代码一律只读；
    ///   * 句柄 → 实体操作面（<see cref="IEntityOpTarget"/>）映射与账本 1:1；
    ///   * 二次操作派发：<see cref="DdEntityOpRules"/> 判据 + <see cref="DdEntityRecastRules"/> 选目标 + 执行实体操作；
    ///   * 时间单源：只用 Time.time（与实体自身 `_expireAt` 同尺），禁用网络时钟口径（提案 §2.3 不变量 3）。
    ///
    /// 权威层级诚实措辞（提案 §2.1）：本机 owner 权威，服务器授权层（L2）预留但**不接线**——
    /// 实体零 ZDO 不同步，服务器看不见实体，接 RPC = 假校验；本片零 ZDO 键、零 RPC、零 CSV（非换包边界）。
    /// </summary>
    public static class DdEntityHandleRuntime
    {
        private static readonly DdEntityLedger s_ledger = new DdEntityLedger();
        private static readonly Dictionary<int, IEntityOpTarget> s_targets = new Dictionary<int, IEntityOpTarget>();

        // ---------- 唯一写入口（提案不变量 1：其余代码只读） ----------

        /// <summary>
        /// 登记一个实体（09 实体创建钩子调用）：ownerUid 在**施放瞬间定格**（PeerIdOf 一次取值写进记录，
        /// 之后绝不重算）；返回账本句柄（0 = 未登记：ctx/caster/target 缺失或操作面为空）。
        /// 上限淘汰：被淘汰句柄仅清账本（目标实体继续走自然生命周期，清账本 ≠ 销毁对象，提案不变量 5）。
        /// </summary>
        public static int Register(SkillExecutionContext ctx, DdEntityKind kind, IEntityOpTarget target, float expireAt, DdEntityOpMask ops)
        {
            if (ctx == null || ctx.Caster == null || target == null) return 0;
            Prune();
            long ownerUid = CoopSyncManager.PeerIdOf(ctx.Caster);
            string skillId = ctx.Plan != null && !string.IsNullOrEmpty(ctx.Plan.SkillId)
                ? ctx.Plan.SkillId
                : (ctx.Skill != null ? ctx.Skill.SkillId : "");
            // 操作面自述掩码为真源：登记掩码取交集（防「陷阱被注册成可迁移」这类掩码漂移）
            DdEntityOpMask effOps = ops & target.SupportedOps;
            var record = new DdEntityRecord
            {
                OwnerUid = ownerUid,
                CasterActorId = ctx.Caster.GetInstanceID(),
                SkillId = skillId,
                Kind = kind,
                Pos = target.Position,
                Radius = 0f, // 记录形状冻结位（提案 §2.3）；本片判定只用实体活位置，Radius 无消费，14 单/探针按需接线
                SpawnAt = Time.time,
                ExpireAt = expireAt,
                Ops = effOps
            };
            int handle = s_ledger.Register(record, out IReadOnlyList<int> evicted);
            if (handle == 0) return 0;
            s_targets[handle] = target;
            for (int i = 0; i < evicted.Count; i++)
            {
                int eh = evicted[i];
                s_targets.Remove(eh);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[EntityHandle] 上限淘汰 handle=" + eh + "（只清账本不销毁对象，实体自然生命周期不受影响）");
                }
            }
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[EntityHandle] registered ownerUid=" + ownerUid + " seq=" + record.Seq
                    + " handle=" + handle + " kind=" + kind + " skill=" + skillId);
            }
            return handle;
        }

        /// <summary>按句柄注销（实体 OnDestroy 钩子调用；幂等，已淘汰/已注销的句柄注销是安全空操作）。</summary>
        public static bool Unregister(int handle)
        {
            s_targets.Remove(handle);
            return s_ledger.Unregister(handle);
        }

        // ---------- 09 二次操作接口（冻结签名 + 语义注释：09 片只调用不修改） ----------

        /// <summary>
        /// 引爆（冻结给 09 片）：对 scope 选中的窗口内实体执行 Detonate。
        /// 引爆不扣魂力、不过前置门（费用已在放置时付清）；不创造额外伤害口径——执行的是实体自己的载荷（提案 §5.2）。
        /// </summary>
        public static bool TryDetonate(SkillExecutionContext ctx, string skillId, DdEntityOpScope scope,
            float windowSeconds, out int affected, out DdEntityOpVerdict verdict)
        {
            return TryExecute(ctx != null ? ctx.Caster : null, ctx != null ? ToDd(ctx.AimPoint) : DdVec3.Zero,
                skillId, DdEntityOp.Detonate, scope, windowSeconds, null, out affected, out verdict);
        }

        /// <summary>收回（冻结给 09 片）：销毁选中的实体（对象 OnDestroy 反注销账本，不手工双写）。</summary>
        public static bool TryRecall(SkillExecutionContext ctx, string skillId, DdEntityOpScope scope,
            float windowSeconds, out int affected, out DdEntityOpVerdict verdict)
        {
            return TryExecute(ctx != null ? ctx.Caster : null, ctx != null ? ToDd(ctx.AimPoint) : DdVec3.Zero,
                skillId, DdEntityOp.Recall, scope, windowSeconds, null, out affected, out verdict);
        }

        /// <summary>
        /// 迁移（冻结给 09 片）：把选中的实体移到 dest。签名无 windowSeconds（冻结形状），
        /// 迁移不设二次操作窗口——任何未到期实体都可迁（窗口上限 +∞）。
        /// </summary>
        public static bool TryRelocate(SkillExecutionContext ctx, string skillId, DdEntityOpScope scope,
            Vector3 dest, out int affected, out DdEntityOpVerdict verdict)
        {
            return TryExecute(ctx != null ? ctx.Caster : null, ctx != null ? ToDd(ctx.AimPoint) : DdVec3.Zero,
                skillId, DdEntityOp.Relocate, scope, float.PositiveInfinity, dest, out affected, out verdict);
        }

        /// <summary>
        /// P1-2（尘拍板方案 A）：二次按**临时总开关**——能力（账本/判据/引爆执行）就绪但不置活，零玩法变化。
        /// 刻意不用 const：const false 会被编译期折叠，把守卫之后的整个方法体判成不可达代码
        /// （仓库 TreatWarningsAsErrors ⇒ CS0162 编译错误）；readonly 保留运行期分支且恒 false。
        /// **只允许 09 片落 op_detonate 参数时删除本常量并同步改锁**（同步删除
        /// tests/DdEntityHandleWiringTests.cs 的 Wiring_RecastMasterSwitchOffUntil09ParamLands 文本锁）。
        /// </summary>
        private static readonly bool RecastEnabled = false;

        /// <summary>
        /// 施放拦截（唯一挂载点：SkillSystem.CastSkill 的 CD 门**内分支**，见 src/SkillSystem.cs:1573-1586）：
        /// **只在冷却进行中生效**（冷却就绪的按键永远是正常再放一颗；多段窗口活跃时 CD 门本身就不拦）。
        /// 命中「窗口内最近放置的同一技能实体」则执行一次引爆并接管本次按键（返回 true = 不再走充能/前置门/扣费）。
        /// 无窗口内目标时静默返回 false（挂载点回落为普通冷却提示）。
        /// </summary>
        public static bool TryConsumeRecastWindow(SoulState soul, LearnedSkill skill, SkillPrimitivePlan plan,
            out DdEntityOpVerdict verdict)
        {
            verdict = DdEntityOpVerdict.UnknownHandle;
            if (!RecastEnabled) return false;   // P1-2 临时总开关：能力就绪不置活（零玩法变化）
            if (soul == null) return false;
            Player p = Player.m_localPlayer;
            if (p == null || p.IsDead()) return false;
            string skillId = plan != null && !string.IsNullOrEmpty(plan.SkillId)
                ? plan.SkillId
                : (skill != null ? skill.SkillId : "");
            if (string.IsNullOrEmpty(skillId)) return false;
            int affected;
            return TryExecute(p, ToDd(p.transform.position), skillId, DdEntityOp.Detonate,
                DdEntityOpScope.Primary, DdEntityRecastRules.DefaultWindowSeconds, null, out affected, out verdict);
        }

        // ---------- 只读（14 单配额消费 / 探针） ----------

        /// <summary>某 owner 某 kind 的存活条目数（配额口径归 14 单，本片只提供只读计数）。</summary>
        public static int CountByOwner(long ownerUid, DdEntityKind kind)
        {
            Prune();
            return s_ledger.CountByOwner(ownerUid, kind);
        }

        /// <summary>账本只读快照（探针 / 自检）。</summary>
        public static IReadOnlyList<DdEntityRecordView> Snapshot()
        {
            Prune();
            return s_ledger.Snapshot();
        }

        /// <summary>退出世界/重生清空账本（对象随场景卸载消亡；只清账本不销毁对象，提案不变量 5）。</summary>
        public static void ResetOnExitWorld()
        {
            s_targets.Clear();
            s_ledger.Clear();
        }

        // ---------- 内部：目标选择 + 判据 + 执行 ----------

        private static bool TryExecute(Player caster, DdVec3 aimPoint, string skillId, DdEntityOp op,
            DdEntityOpScope scope, float windowSeconds, Vector3? dest, out int affected, out DdEntityOpVerdict verdict)
        {
            affected = 0;
            verdict = DdEntityOpVerdict.UnknownHandle;
            if (caster == null || string.IsNullOrEmpty(skillId)) return false;

            Prune();
            long ownerUid = CoopSyncManager.PeerIdOf(caster);
            float now = Time.time;
            DdVec3 casterPos = ToDd(caster.transform.position);

            List<int> handles = SelectTargets(ownerUid, skillId, now, windowSeconds, scope, aimPoint);
            if (handles.Count == 0) return false; // 无窗口内目标 = 本次按键不是二次操作（回落普通冷却提示，不记日志）

            for (int i = 0; i < handles.Count; i++)
            {
                int handle = handles[i];
                IEntityOpTarget target;
                DdEntityRecord record;
                if (!s_targets.TryGetValue(handle, out target) || target == null) continue;
                if (!s_ledger.TryGet(handle, out record)) continue;
                // 距离/存活用实体**活值**（follow_caster 域会跟人走，注册位置快照会误判）
                float distance = DdVec3.HorizontalDistance(casterPos, target.Position);
                DdEntityOpVerdict v = DdEntityOpRules.Evaluate(record, ownerUid, skillId, op, now, distance, target.IsAlive);
                if (v != DdEntityOpVerdict.Allowed)
                {
                    verdict = v;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[EntityHandle] op=" + op + " handle=" + handle + " 拒绝 verdict=" + v);
                    }
                    continue;
                }
                try
                {
                    ExecuteOp(target, op, dest);
                    affected++;
                    verdict = DdEntityOpVerdict.Allowed;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[EntityHandle] op=" + op + " handle=" + handle + " 完成");
                    }
                }
                catch (Exception ex)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[EntityHandle] op=" + op + " 执行异常：" + ex.Message);
                    }
                }
            }
            return affected > 0;
        }

        private static List<int> SelectTargets(long ownerUid, string skillId, float now, float windowSeconds,
            DdEntityOpScope scope, DdVec3 aimPoint)
        {
            var result = new List<int>();
            IReadOnlyList<DdEntityRecord> records = s_ledger.LiveRecords;
            if (scope == DdEntityOpScope.Primary)
            {
                DdEntityRecord r = DdEntityRecastRules.TryResolveRecastTarget(records, ownerUid, skillId, now, windowSeconds);
                int h;
                if (r != null && s_ledger.TryGetHandle(r, out h)) result.Add(h);
            }
            else if (scope == DdEntityOpScope.NearestAim)
            {
                DdEntityRecord r = DdEntityRecastRules.TryResolveNearestTarget(records, ownerUid, skillId, now, windowSeconds, aimPoint);
                int h;
                if (r != null && s_ledger.TryGetHandle(r, out h)) result.Add(h);
            }
            else
            {
                for (int i = 0; i < records.Count; i++)
                {
                    DdEntityRecord r = records[i];
                    if (!DdEntityRecastRules.IsEligible(r, ownerUid, skillId, now, windowSeconds)) continue;
                    int h;
                    if (s_ledger.TryGetHandle(r, out h)) result.Add(h);
                }
            }
            return result;
        }

        private static void ExecuteOp(IEntityOpTarget target, DdEntityOp op, Vector3? dest)
        {
            switch (op)
            {
                case DdEntityOp.Detonate:
                    target.Detonate();
                    break;
                case DdEntityOp.Recall:
                    target.Recall();
                    break;
                default:
                    target.Relocate(dest.HasValue ? dest.Value : default(Vector3));
                    break;
            }
        }

        /// <summary>先清「目标已死/已消失」的映射（并反注销账本），再清到期条目。</summary>
        private static void Prune()
        {
            var dead = new List<int>();
            foreach (var kv in s_targets)
            {
                if (kv.Value == null || !kv.Value.IsAlive) dead.Add(kv.Key);
            }
            for (int i = 0; i < dead.Count; i++)
            {
                s_targets.Remove(dead[i]);
                s_ledger.Unregister(dead[i]);
            }
            s_ledger.Prune(Time.time);
        }

        private static DdVec3 ToDd(Vector3 v)
        {
            return new DdVec3(v.x, v.y, v.z);
        }
    }

    /// <summary>
    /// 实体二次操作面（提案 §2.3 宿主层接口）。
    /// 实施说明（对提案接口的一处最小扩展，如实记录）：增加只读 <see cref="Position"/> 活值访问器——
    /// follow_caster 域会跟着施法者移动，若按注册位置快照判距离，会把人脚下 0m 的域误判成 40m 外；
    /// 距离/挂起判定一律用实体**活位置**。接口其余成员与提案逐字一致，09 片实现本接口时需提供 Position。
    /// </summary>
    public interface IEntityOpTarget
    {
        /// <summary>本实体支持的操作（登记掩码取交集的真源）。</summary>
        DdEntityOpMask SupportedOps { get; }

        /// <summary>实体是否存活（Unity 对象销毁后 MonoBehaviour 的 == null 判定）。</summary>
        bool IsAlive { get; }

        /// <summary>实体当前位置活值（Core DdVec3；距离/挂起判定用）。</summary>
        DdVec3 Position { get; }

        /// <summary>引爆：执行实体自己的那套载荷后销毁（不创造额外伤害口径，提案 §5.2）。</summary>
        void Detonate();

        /// <summary>收回：销毁实体（OnDestroy 反注销账本）。</summary>
        void Recall();

        /// <summary>迁移：移动实体本体（不支持迁移的实体由 SupportedOps 排除，判据会先拒 NotSupported）。</summary>
        void Relocate(Vector3 dest);
    }
}
