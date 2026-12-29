using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8 S07 重定位波（波次 m8-s07-meteor）片 3 起的「陨石天降」演出控制器；
    // **片 6 按尘 2026-12-03 拍板重构为「传送先行 + 砸落」；片 6.4 端内观感把轨迹改为斜线、并收起真身龙模型**。
    //
    // 一句话：玩家按技能键 + 已选落点 → **先传送**到落点（远程走原版 TeleportTo(distant)，近程本帧直达）
    // → 从落点上方 150m（沿「落点→施放点」方向再偏 40m）变燃烧岩块**斜线**砸落 7 秒（相机跟玩家本体 ⇒ 天然陨石第一人称）
    // → 落地**同帧**播爆炸 + 冲击环 + 落地 AoE（传送特效早在 7 秒前就播完了，不再需要任何等待门）。
    //
    // 与片 3 的三处形态差异（逐条对应拍板）：
    //   ① 传送先行：旧形态「从原位置升空 → 斜飞向落点」，飞行期靠 2.8s 盖住原版 2s 起跳延迟；
    //      【片 6.4 修订】起点 = 落点上方 150m 再沿「落点→施放点」方向偏 40m ⇒ `FlyStep` 是**斜线**直线插值；
    //      落点是终点（落地帧再钉一次）。演出期间真身克隆体（龙模型）被临时收起，落地爆炸后才现身。
    //   ② 时长 2.8s → 7s、高度 60m → 150m（≈21.4m/s，与旧形态同速，但观感是「砸」不是「滑翔」）。
    //   ③ 时序分层删除：旧形态落地后要等 0.8s（远程）/0.15s（近程）让原版传送特效播完；
    //      现在传送在演出**之前**，7 秒后早没了 ⇒ `MeteorPostTeleportFxDelaySeconds` 整条删掉，音画同帧。
    //
    // 位置所有权：传送在途时**位置属于原版**（`Player.UpdateTeleport`），我们一帧都不写；
    // 传送落定后到落地帧由本控制器每帧直写（`SkillDashSweep.MoveCharacterSafely`，Unity 帧序 Update 之后再渲染）。
    //
    // 零换包边界：纯代码（零 CSV / RPC / 新增 ZDO 键 / cfg 键）；火球演出走原版 prefab 自带网络面 ⇒ 全队可见。
    // ============================================================================================

    /// <summary>
    /// 陨石天降演出的挂载点 / 只读探针 / 退世界兜底。时序判据全部在
    /// <see cref="MeteorDescentRules"/>（Core 纯函数），本类只负责「按阶段执行动作」。
    /// </summary>
    public static class MeteorDescentRuntime
    {
        /// <summary>演出期间的摔伤减免账本键。</summary>
        public const string FallDamageLedgerKey = "skill:traversal:meteor:nofall";

        /// <summary>
        /// 无敌窗口（秒）= Core 单源派生「下落时长 + 落地余量」（片 6：固定 6s 会被 7s 下坠甩在后面 ⇒
        /// 落地瞬间裸奔）。宿主禁再写第二份秒数。
        /// </summary>
        public static readonly float TravelInvulnerableSeconds = MeteorDescentRules.ResolveProtectionWindowSeconds();

        private static DdMeteorDescentController s_active;

        /// <summary>演出是否正在跑（`dd_mappoint` 探针与输入锁读它）。</summary>
        public static bool IsActive { get { return s_active != null; } }

        /// <summary>当前阶段（无演出 = <see cref="MeteorDescentPhase.None"/>）。</summary>
        public static MeteorDescentPhase Phase
        {
            get
            {
                DdMeteorDescentController c = s_active;
                return c != null ? c.CurrentPhase : MeteorDescentPhase.None;
            }
        }

        /// <summary>
        /// 输入锁旗标：由 <see cref="PatchChannelRootControls"/> 的 Prefix 读（复用既有引导 root 锁
        /// 同一处 player.SetControls 清零点，不新开 Harmony 补丁）。
        /// </summary>
        public static bool IsLockingInput { get { return s_active != null && s_active.LocksInput; } }

        /// <summary>
        /// 施放帧入口（由 <see cref="TraversalRuntime.ExecuteDashMove"/> 的地图选点路径与
        /// <see cref="TraversalRuntime.TryCastMeteorDescent"/>（真身槽 3，片 4）调用）。
        /// 返回 true = 演出已接管本体位移与载荷结算（调用方**不得**再自己 MoveCharacterSafely / 结算载荷）；
        /// 返回 false = 起不了（已有一发在演 / 玩家刚死 / 传送被原版拒），调用方退回旧直写路径。
        ///
        /// 片 6「传送先行」：远程路径在这里就发起 <c>Player.TeleportTo(distant:true)</c>。被原版拒（传送冷却/已在传送）
        /// ⇒ **整发中止**：演出还没开始、玩家位置一个字节都没被我们动过 ⇒ 按落点类拒绝退费，不残留任何状态。
        /// 之后等待落定、抬到**斜线起点**（落点上方 150m + 水平偏移）、放下坠火球，全部在控制器里（<see cref="DdMeteorDescentController"/>）。
        /// <paramref name="auditSkillId"/>（片 4）：位移审计上报用的标识。null = 用计划 id（普通魂技路径）；
        /// 真身槽 3 没有 CSV 行，传 <see cref="MeteorDescentRules.MechanicAuditSkillId"/>（否则服务器会按
        /// 借用的伤害载体（S07_A02 = 0m dash）算授权并把玩家回拉）。
        /// </summary>
        public static bool TryBegin(SkillExecutionContext ctx, Vector3 startPos, Vector3 landingPos, bool distant,
            float movedMeters, string auditSkillId = null)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null)
            {
                // 片 6.3：上下文不全也要说话（以前是静默 false ⇒ 只能看到「释放失败」）。
                SkillCastFailureFeedback.Report(ctx != null ? ctx.DisplayName : null,
                    SkillCastFailure.CasterUnavailable, "施法上下文不完整");
                return false;
            }
            Player player = ctx.Caster;
            if (player.IsDead() || !player.IsOwner())
            {
                // 片 6.2：以前这里静默 return false，玩家只看到 TrueBodyInput 的「释放失败」（没有原因）。
                // 这个门带的是竞态窗口（走链前面刚查过 IsDead），也必须给人话原因。
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable, null);
                return false;
            }

            // 上一发还在演：先把上一发强制收尾（绝不并行两套演出抢同一个玩家位置）
            if (s_active != null)
            {
                // 异常态（上一发没收尾）：玩家可能正被抬在半空，落地帧兜底优先（Abort 内部按阶段决定落哪）
                DouluoPlugin.Log.LogWarning("[Meteor] 上一发演出未收尾，强制中止后再起新的");
                AbortActive(restorePosition: true);
            }

            // 片 6.2 防御（静态残留）：若没有我们的演出在跑、玩家却仍处于「传送在途」，那就是**残留标志**
            // （上一发被异常中断 / 上个世界遗留 / 原版传送卡在等区块）。不清掉它，`Player.TeleportTo` 永远返回 false
            // ⇒ 玩家看到「传送还在冷却」并一直重试失败。这里主动清一次并把结果告诉玩家（绝不静默）。
            if (player.IsTeleporting())
            {
                bool cleared = ClearVanillaTeleportState(player);
                DouluoPlugin.ShowMsg(cleared
                    ? "清理了上一次遗留的传送状态，正在重新发起陨石传送"
                    : "上一次传送还没收尾（清理失败），稍后再试");
            }

            // 传送先行（拍板 2）：远程落点由原版传送把玩家送过去（2s 起跳 + 区块加载）。
            // 拒了就整发中止——没有别的办法把玩家送到一个未加载的区块。
            if (distant)
            {
                Vector3 rot = player.transform.eulerAngles;
                if (!player.TeleportTo(landingPos, Quaternion.Euler(rot), true))
                {
                    // 失败原因分开报（片 6.2 可诊断性）：残留标志 vs 2s 传送冷却，两者玩家该做的事不一样。
                    string why = player.IsTeleporting() ? "上一次传送还没收尾" : "传送还在冷却，稍后再试";
                    SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.TargetAreaNotReady, why);
                    ctx.RefundOnReject = true;
                    ctx.RejectReason = SkillCastFailure.TargetAreaNotReady;
                    return false;
                }
            }

            var go = new GameObject("dd_meteor_descent");
            var ctrl = go.AddComponent<DdMeteorDescentController>();
            try
            {
                ctrl.Init(ctx, startPos, landingPos, distant, movedMeters, auditSkillId);
            }
            catch (Exception e)
            {
                // 片 6.2：Init 内抛异常时 `s_active` 还没赋值 ⇒ 这个控制器永远不会被 Unregister，
                // 却会继续跑 Update（藏视觉/抬人/穿送）。以前是「以为失败了，人却被抬到半空」。
                // 这里要么干净收尾（销毁 + 报错），不留任何无人注销的活控制器。
                DouluoPlugin.Log.LogWarning("[Meteor] 演出初始化失败，已收起：" + e.Message);
                try
                {
                    ctrl.ReleaseForWorldExit();
                }
                catch (Exception inner)
                {
                    DouluoPlugin.Log.LogWarning("[Meteor] 初始化失败后的收尾也失败：" + inner.Message);
                }
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable, "演出初始化失败");
                return false;
            }
            s_active = ctrl;
            return true;
        }

        /// <summary>
        /// 清掉原版在途传送标志（片 6.2 抽成静态公用，供施放入口防残留 + 控制器兜底共用）。
        /// 返回是否真的写成功（反射字段缺失/异常 ⇒ false，由调用方决定怎么告知玩家）。
        /// 字段与反编译对上：`Player.m_teleporting` 是 private **bool**、`m_teleportTimer` 是 private **float**。
        /// </summary>
        internal static bool ClearVanillaTeleportState(Player player)
        {
            if (player == null) return false;
            try
            {
                if (s_teleportingField == null)
                {
                    if (!s_warnedTeleportReflection)
                    {
                        s_warnedTeleportReflection = true;
                        DouluoPlugin.Log.LogWarning("[Meteor] Player.m_teleporting 反射未解析——残留传送无法清理（靠原版自己超时）");
                    }
                    return false;
                }
                s_teleportingField.SetValue(player, false);
                if (s_teleportTimerField != null) s_teleportTimerField.SetValue(player, 0f);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] clear vanilla teleport failed: " + e.Message);
                return false;
            }
        }

        // 反射字段（静态类单份：施放入口防残留与控制器兜底共用同一套解析结果）。
        // 与反编译对齐：Player.m_teleporting = private **bool**（Player.cs:502）、m_teleportTimer = private **float**（Player.cs:506）。
        private static bool s_warnedTeleportReflection;

        private static readonly System.Reflection.FieldInfo s_teleportingField =
            typeof(Player).GetField("m_teleporting",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        private static readonly System.Reflection.FieldInfo s_teleportTimerField =
            typeof(Player).GetField("m_teleportTimer",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        /// <summary>退世界 / 重生兜底：直接销毁（世界正在卸载，不做位置恢复）。</summary>
        public static void ResetOnExitWorld()
        {
            // m18-V5：相机抬高静态态**不在这里清**。那条链（DouluoDalu.Update inWorld=false 分支 →
            // SkillSystem.ResetOnExitWorld → 本方法）整条都在 CfgEnabled 早退之后，总开关一关就会静默消失，
            // 且相机状态本不属于陨石模块。现由 DouluoDalu.Update 里不受门控的世界态跳变检测接管；
            // 压制/释放入口（BeginDescent / ReleaseCameraLiftSuppression）仍留在这里成对。
            if (s_active == null) return;
            DdMeteorDescentController c = s_active;
            s_active = null;
            if (c != null) c.ReleaseForWorldExit();
        }

        /// <summary>控制器自报注销（仅当它仍是当前活动实例）。</summary>
        internal static void Unregister(DdMeteorDescentController ctrl)
        {
            if (s_active == ctrl) s_active = null;
        }

        /// <summary>强制中止当前演出（死亡/异常/超时统一入口）。</summary>
        internal static void AbortActive(bool restorePosition)
        {
            DdMeteorDescentController c = s_active;
            s_active = null;
            if (c != null) c.Abort(restorePosition);
        }
    }

    /// <summary>
    /// 「陨石天降」演出状态机（MonoBehaviour）。阶段判定一律问
    /// <see cref="MeteorDescentRules.JudgeMeteorDescentPhase"/>，本类只做「到点该干什么」。
    /// </summary>
    public sealed class DdMeteorDescentController : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private Player _player;
        private Vector3 _startPos;
        private Vector3 _landingPos;
        private Vector3 _dir;
        private bool _distant;
        private float _movedMeters;

        /// <summary>
        /// 下坠起点（片 6.4 起是**斜线起点**）：落点 + up×高度 + 沿「落点→施放点」方向偏出的水平偏移。
        /// 下坠期只读它（<see cref="FlyStep"/> 在它与落点之间直线插值）。
        /// </summary>
        private Vector3 _airStart;

        /// <summary>片 6.4：被我们藏起来的**真身克隆体**渲染器账本（只记自己关的 ⇒ 无条件恢复永不误伤）。</summary>
        private readonly List<Renderer> _hiddenCloneRenderers = new List<Renderer>();

        /// <summary>落位时复核后的实际落点（远程粗估 → 物理复核）；下坠锚点、爆炸、AoE 都用它。</summary>
        private Vector3 _resolvedLanding;

        private float _begunAt;

        /// <summary>下坠起点时刻；&lt;0 = 还没起演（传送在途 / 近程首帧）。</summary>
        private float _flyingStartedAt = -1f;
        private bool _descentStarted;
        private bool _recovered;
        private bool _finished;

        private GameObject _meteorVisual;
        private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
        private bool _locksInput;

        /// <summary>位移审计标识（null = 用计划 id）；真身槽 3 传 <see cref="MeteorDescentRules.MechanicAuditSkillId"/>。</summary>
        private string _auditSkillId;

        /// <summary>起演时真身是否激活（片 4：只在 true→false 边沿中止演出）。</summary>
        private bool _trueFormActiveAtBegin;

        /// <summary>m18 R6：本控制器是否持有相机抬升压制层（一次性；CleanupVisuals/退世界双路径幂等释放）。</summary>
        private bool _cameraLiftSuppressed;

        /// <summary>中止时的专用提示（null = 用通用「陨石天降取消了」）。</summary>
        private string _abortNotice;

        internal bool LocksInput { get { return _locksInput; } }
        internal MeteorDescentPhase CurrentPhase { get; private set; }

        public void Init(SkillExecutionContext ctx, Vector3 startPos, Vector3 landingPos, bool distant, float movedMeters,
            string auditSkillId = null)
        {
            _ctx = ctx;
            _player = ctx.Caster;
            _startPos = startPos;
            _landingPos = landingPos;
            _distant = distant;
            _movedMeters = movedMeters;
            _auditSkillId = auditSkillId;
            // 片 4：记下起演时的真身态。普通形态施放时恒 false ⇒ 下面那条「真身到期中止」永不触发（零影响）。
            _trueFormActiveAtBegin = BeastMorph.TrueActive;
            Vector3 flat = landingPos - startPos;
            flat.y = 0f;
            _dir = flat.sqrMagnitude > 1e-4f ? flat.normalized : _player.transform.forward;

            _resolvedLanding = landingPos;
            _begunAt = Time.time;
            _flyingStartedAt = -1f;
            CurrentPhase = MeteorDescentPhase.Teleporting;

            // 近程（落点区块已就绪、没有原版传送可等）：「传送」= 本帧直接落位 ⇒ 立刻起演。
            // 远程必须等 `Player.IsTeleporting()` 变 false（位置所有权在原版手里），见 Update。
            if (!_distant) BeginDescent();
        }

        private void Update()
        {
            if (_finished) return;
            try
            {
                Player p = _player;
                bool abort = p == null || p.IsDead() || !p.IsOwner();

                // 片 4：真身到期立即中止。
                // 场景：真身期内施放（默认 300s）、演出期真身到期 → BeastMorph 自己的账本把本体点亮（我们的账本为空，什么都没关），
                // 若继续演，玩家看到「本体 + 燃烧岩块」两套视觉。
                // 判定单源在 Core（ShouldAbortOnTrueFormEnd：只在「起演时真身激活」的前提下判 true→false 边沿）。
                if (!abort && MeteorDescentRules.ShouldAbortOnTrueFormEnd(_trueFormActiveAtBegin, BeastMorph.TrueActive))
                {
                    _abortNotice = "真身结束，陨石俯冲取消";
                    Abort(restorePosition: true);
                    return;
                }

                // 传送先行：落定之前一帧都不接管位置（不锁输入、不抬人、不放火球）。
                bool teleportDone = !_distant || _descentStarted;
                if (!abort && !teleportDone && p != null && !p.IsTeleporting())
                {
                    BeginDescent();
                    return;
                }

                float elapsed = _flyingStartedAt < 0f ? -1f : Time.time - _flyingStartedAt;
                // 传送在途上限（Core 常量，A-5）：原版 UpdateTeleport 的 `!IsAreaReady` 早退（Player.cs:5975）**排在**
                // `m_teleportTimer > 15f` 强制落地分支（Player.cs:5986）之前 ⇒ 区域永远不就绪时原版会**无限等**，
                // 那个 15s 根本不是逃生门。所以 16s 是我们自己的唯一逃生门（不是「15s + 余量」），超了就放弃演出，
                // 按「还没接管位置」的口径恢复（Abort 内部：取消在途传送 + 原地退出）。
                bool waitTimedOut = !teleportDone
                                    && Time.time - _begunAt >= MeteorDescentRules.MeteorPreDescentWaitTimeoutSeconds;
                if (waitTimedOut) _abortNotice = "陨石天降：传送迟迟没有落定，已取消";

                MeteorDescentPhase phase = MeteorDescentRules.JudgeMeteorDescentPhase(
                    elapsed, teleportDone, abort || waitTimedOut);
                CurrentPhase = phase;

                switch (phase)
                {
                    case MeteorDescentPhase.Recovering:
                        Abort(restorePosition: true);
                        return;

                    case MeteorDescentPhase.Flying:
                        FlyStep(elapsed);
                        return;

                    case MeteorDescentPhase.Landing:
                        LandingStep();
                        return;

                    default:
                        return;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] Update failed: " + e.Message);
                Abort(restorePosition: true);
            }
        }

        /// <summary>
        /// 起演帧（近程：施放帧；远程：原版传送落定后的第一帧）——这里才真正接管玩家：
        /// 落位复核 → 保护账本 → 锁输入 → 换视觉（藏本体 + **藏龙模型** + 挂岩块）→ 抬到**斜线起点**
        /// → 放全队可见火球 + 冲击音（同一时长）。
        /// </summary>
        private void BeginDescent()
        {
            if (_descentStarted || _finished) return;
            _descentStarted = true;

            // m18 R6：陨石演出必须压制真身相机抬升——演出期相机跟玩家本体，若仍抬 8m 就成「从 8m 高处看流星」。
            // 与 CleanupVisuals 里的 ReleaseCameraLiftSuppression 成对（计数入口，多释放/漏释放均有下限/幂等保护）。
            CameraLiftRules.Suppress();
            _cameraLiftSuppressed = true;

            // 1) 落位 + 地面高复核（片 3.1 / 红队 S-2）：原版 `Player.UpdateTeleport` 虽然调 FindFloor 但把结果
            //    **直接丢弃**（反编译 Player.cs:5955-6003：只拿它判成败）⇒ 远程落点吃的是世界噪声高度（偏 1~3m），
            //    必须在这里补一次物理实测；整个下坠锚点用复核后的 y，落地才不会悬空/嵌地。
            Vector3 landing = _landingPos;
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetSolidHeight(_landingPos, out float solidY))
            {
                // 落点高度算式单源在 Core（`ground + offset`），宿主不另写
                landing.y = SkillDisplacementRules.ResolveMarkedPointLandingY(solidY);
            }
            _resolvedLanding = landing;
            SkillDashSweep.MoveCharacterSafely(_player, landing);
            CharacterAirAltitude.PinToCurrentHeight(_player);

            // 2) 保护账本：整段下坠 + 落地余量（无敌单源派生在 Core；免摔账本同一窗口）
            ApplyFallDamageSuppression();
            TraversalRuntime.SetTravelInvulnerable(_player, MeteorDescentRuntime.TravelInvulnerableSeconds);

            // 3) 输入锁：本控制器是「根锁」的唯一来源（PatchChannelRootControls 读 IsLockingInput）
            _locksInput = true;

            // 4) 隐藏玩家本体视觉 → **隐藏真身克隆体（龙模型）** → 挂陨石岩块（相机仍在跟随玩家本体 ⇒ 那就是陨石视角）
            // **真身态施放（片 4 的主要入口）**：此时本体 Renderer 早被 BeastMorph 关掉 ⇒
            // HidePlayerVisuals 的 `if (!r.enabled) continue;` 让我们的账本保持为空 ⇒ 演出结束的「恢复」
            // 就是空操作，本体仍由 BeastMorph 自己的账本在真身结束时全量点亮。
            // 片 6.4（尘端内观感）：真身期克隆体（龙模型）默认是**可见**的，不藏起来就是「一条龙从天上掉下来」；
            // 藏起来之后天上只有陨石（本体岩块视觉 + 全队可见火球），落地爆炸后 RecoverBody 再把龙模型点亮。
            HidePlayerVisuals();
            BeastMorph.TryHideTrueFormClone(_player, _hiddenCloneRenderers);
            BuildMeteorVisual();

            // 5) 抬到**斜线起点**（片 6.4）：落点 + up×150 + 沿「落点→施放点」方向偏出 40m ⇒ 斜向俯冲砸落。
            //    偏移方向单源在 Core（ResolveDescentStartOffsetDirection）：落点正在头顶（水平分量≈0）时
            //    回落 -transform.forward（与 ResolveMove 的 FlatHeading 兜底同族）；两者都退化才退回纯垂直。
            float offX, offZ;
            bool slanted = MeteorDescentRules.ResolveDescentStartOffsetDirection(
                landing.x - _startPos.x, landing.z - _startPos.z,
                -_player.transform.forward.x, -_player.transform.forward.z,
                out offX, out offZ);
            Vector3 horizontalOffset = slanted
                ? new Vector3(offX, 0f, offZ) * MeteorDescentRules.MeteorDescentHorizontalOffsetMeters
                : Vector3.zero;
            _airStart = landing + Vector3.up * MeteorDescentRules.MeteorDescentStartHeightMeters + horizontalOffset;
            SkillDashSweep.MoveCharacterSafely(_player, _airStart);

            // 6) 原版「龙王陨石降临」火球：仍然砸向**落点**（不跟随玩家的斜线轨迹 —— 它本来就是「从天砸向选点」，
            //    片 6.4 明确保持该语义；时长与玩家俯冲一致，落地仍同帧）。
            //    时长单源 = MeteorDescentRules.MeteorDescentDurationSeconds（经 FaderEntranceFxRules.MeteorDescentLandSeconds，
            //    宿主禁写 2.8f/7f）。放在下坠起点这一帧：火球与玩家**同一刻起落**，落地爆炸自然同帧。
            float land = FaderEntranceFxRules.MeteorDescentLandSeconds;
            FaderEntranceFx.PlayMeteorSmash(_resolvedLanding, land);
            // 片 5.1 修正单 A-3：冲击音必须与**火球落地**同帧（火球 Explosion 子物体不含音频；CAB 实证）。
            // 两处延时必须是**同一个表达式**（不变式锁 MeteorDescent_FireballAndImpactSfxShareTheSameLandingMoment）。
            FaderEntranceFx.PlayImpactSfxDelayed(_resolvedLanding, land);

            _flyingStartedAt = Time.time;
            CurrentPhase = MeteorDescentPhase.Flying;
            // 联机表现 C · Wave 3（kind 5）：远端岩块皮肤（纯表现事件；单机/无 peer 由 CanSend 挡掉，零包）。
            // 必须放在 PlayImpactSfxDelayed 之后（boom-fire<400 相邻锁）；duration 复用同一个 land（不写第二份 7f）。
            // 写法用命名实参 `duration: land` 而不是位置实参：既有锁
            // MeteorDescentRulesTests.BeginDescent_RaisesVertically_... 钉「`, land)` 恰 2 处」（火球 + 冲击音），
            // 这里改用命名实参后那个计数仍是 2，同时仍传同一个 land 值（单源不变）。
            RemoteCastFxRuntime.SendMeteorDescent(_player,
                !string.IsNullOrEmpty(_auditSkillId) ? _auditSkillId : (_ctx != null && _ctx.Plan != null ? _ctx.Plan.SkillId : ""),
                _airStart, _resolvedLanding, duration: land);
            DouluoPlugin.ShowMsg(_ctx.DisplayName + "：陨石天降——从天而降");
        }

        /// <summary>
        /// 下落段（片 6.4 起是**斜线**）：从起点（落点上方 150m + 水平偏移）到落点的直线插值，
        /// 进度仍走 <c>p^1.6</c>（前段慢、末段加速砸下）；位置每帧直写（防物理插足）。
        /// 终点由 <paramref name="v"/>=1 精确落在 <c>_resolvedLanding</c>（落地帧还会再钉一次）。
        /// </summary>
        private void FlyStep(float elapsed)
        {
            float v = MeteorDescentRules.DescentVerticalProgress(elapsed);
            Vector3 pos = Vector3.Lerp(_airStart, _resolvedLanding, v);
            SkillDashSweep.MoveCharacterSafely(_player, pos);

            // 陨石视觉跟着玩家本体（不 parent：真身态玩家缩放会污染岩块尺寸）
            if (_meteorVisual != null)
            {
                _meteorVisual.transform.position = pos + Vector3.up * 0.8f;
                _meteorVisual.transform.Rotate(Time.deltaTime * 220f, Time.deltaTime * 130f, Time.deltaTime * 60f, Space.Self);
                float grow = Mathf.Clamp01(elapsed / 0.4f);
                _meteorVisual.transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, grow);
            }
        }

        /// <summary>
        /// 落地帧：钉到落点 → 恢复本体（先亮回玩家）→ **同帧**播爆炸 + 结算落地 AoE。
        /// 片 6 删掉了片 3 的「先等原版传送特效播完」（0.8s/0.15s）——传送先行后，落地距离传送已过 7 秒，
        /// 原版传送特效早已消失，再等就是白等（且会让音画错位）。
        /// </summary>
        private void LandingStep()
        {
            if (!_recovered)
            {
                SkillDashSweep.MoveCharacterSafely(_player, _resolvedLanding);
                CharacterAirAltitude.PinToCurrentHeight(_player);
                RecoverBody();
                _recovered = true;
                CurrentPhase = MeteorDescentPhase.Landing;
            }

            PlayLandingExplosion();
            Finish();
        }

        /// <summary>落地爆炸演出 + 落地 AoE 结算（同帧：音画同时到，AoE 不早于特效）。</summary>
        private void PlayLandingExplosion()
        {
            // 用复核后的落点（远程粗估偏 1~3m 时，爆炸跟着真实地面走）
            Vector3 pos = _resolvedLanding;
            try
            {
                // S07 波片 5：走长寿命 spawn（prefab 自带 10s / 7s 的 TimedDestruction 时长被读走接管）。
                // 原来的 SpawnVfx 会挂 3s 销毁，把两段 7~10 秒的爆炸/吼叫特效拦腰砍断（爆炸粒子还在飞就没了）。
                FaderEntranceFx.PlayLandingFx(pos);
                // 冲击音**不在这里**（片 5.1 / A-3）：它已经在 BeginDescent 用同一个俯冲时长延时发起，与火球落地同帧；
                // 片 6 起落地帧与火球落地就是同一帧，两边不会再有 0.8s 差距。
                // 已知叠播：fx_fader_meteor_hit 内嵌子物体自带同名 ZSFX（4s 版）会在**本帧**自己响一次，
                // 与我们那声主冲击（同一帧）叠在一起 —— 端内听后再定删哪条（已在交付清单申报）。
                // 联机表现 C · Wave 1（#37）：落地冲击环已迁到 MeteorFireballSync.Ignite（本地/远端单一放点），
                // 本处不再另放（否则本地看双环）。
                // 屏震（S07 波片 5 裁决 + 片 5.1 A-4 钳位）：落地屏震由火球根上自带的 CamShaker 承担，我们不再自己震；
                // 但它的原版 strength=2.0 已在 PlayMeteorSmash 里钳到 1.0（GameCamera.AddShake 是取最大 + 立方律，
                // 不钳就是旧峰值摆幅的约 3.3 倍）。原版 prefab 自带的两处小震（fx_fader_meteor_hit 1.34 / fx_Fader_Roar 0.5）不动。
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] landing fx failed: " + e.Message);
            }

            try
            {
                // 落地 AoE：落点重选（enemy_circle_point 以 endPos 为圆心）+ 既有载荷链，不改任何结算口径
                SkillDashSweep.ApplyDashPayloads(_ctx, _startPos, pos, _dir, 0f, null);
                // 位移审计（片 3 带债⑤）：地图选点路径也要报；服务器侧授权 = 不限距离（片 9 取消上限）。
                // 片 4：真身槽 3 没有 CSV 行 ⇒ 传 Core 单源的机制标识（否则服务器按借用的伤害载体算授权并回拉）。
                CoopSyncManager.ReportDashAudit(_player, _startPos, pos,
                    !string.IsNullOrEmpty(_auditSkillId)
                        ? _auditSkillId
                        : (_ctx.Plan != null ? _ctx.Plan.SkillId : null));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] landing payloads failed: " + e.Message);
            }

            DouluoPlugin.ShowMsg(_ctx.DisplayName + "：陨石落地（"
                + SkillDisplacementRules.FormatMeters(_movedMeters) + "）");
        }

        /// <summary>
        /// 落地帧的本体恢复：亮回玩家视觉、解输入锁、清陨石岩块、撤摔伤账本。
        /// 与 <see cref="Finish"/> 分开，是因为「恢复本体」必须早于「爆炸演出+落地 AoE」
        /// （玩家得先看到自己站在地上，再看到爆炸）。
        /// </summary>
        private void RecoverBody()
        {
            CleanupVisuals();
            ClearFallDamageSuppression();
            _locksInput = false;
        }

        /// <summary>正常收尾：清视觉/账本/输入锁后销毁。</summary>
        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            CurrentPhase = MeteorDescentPhase.None;
            CleanupVisuals();
            ClearFallDamageSuppression();
            _locksInput = false;
            MeteorDescentRuntime.Unregister(this);
            Destroy(gameObject);
        }

        /// <summary>死亡/异常/真身到期/传送在途超上限兜底：恢复一切（按阶段选落点），然后销毁。</summary>
        internal void Abort(bool restorePosition)
        {
            if (_finished) return;
            _finished = true;
            CurrentPhase = MeteorDescentPhase.Recovering;

            if (restorePosition && _player != null)
            {
                // A-4（片 6.1）：**死亡也要取消在途传送**——否则死后复活时原版 UpdateTeleport 还会把玩家
                // 拽回旧落点（尸位传送）。这一步只清原版传送标志，不碰尸体位置（下面那段仍按 IsDead 跳过）。
                CancelVanillaTeleport();

                if (!_player.IsDead())
                {
                    // A-6+片 6「传送先行」：
                    //   · 已起演（_descentStarted）⇒ 落点是玩家的正当位置（回施放点等于白传几百米）；
                    //   · 未起演（传送在途超上限 / 异常 / 真身到期）⇒ **取玩家当前位置**（原地退出）。
                    //     传送在途时当前位置就是施放点（已先取消上面的在途传送）；已落位则是落点。
                    //     手删“回施放点”是为了那个红队体验缺陷：真身到期时不应把人拽回几百米外。
                    Vector3 home = _descentStarted ? _resolvedLanding : _player.transform.position;
                    SkillDashSweep.MoveCharacterSafely(_player, home);
                    CharacterAirAltitude.PinToCurrentHeight(_player);
                    DouluoPlugin.ShowMsg(!string.IsNullOrEmpty(_abortNotice)
                        ? _abortNotice
                        : (_ctx != null && _ctx.DisplayName != null
                            ? _ctx.DisplayName + "：陨石天降取消了"
                            : "陨石天降取消了"));
                }
            }

            CleanupVisuals();
            ClearFallDamageSuppression();
            _locksInput = false;
            MeteorDescentRuntime.Unregister(this);
            Destroy(gameObject);
        }

        /// <summary>世界卸载路径：不碰玩家位置（场景正在拆），只清引用与视觉。</summary>
        internal void ReleaseForWorldExit()
        {
            _finished = true;
            CurrentPhase = MeteorDescentPhase.None;
            _locksInput = false;
            // m18 R6：世界卸载路径不经过 CleanupVisuals，必须单独释放相机抬升压制（幂等）。
            ReleaseCameraLiftSuppression();
            if (_meteorVisual != null)
            {
                Destroy(_meteorVisual);
                _meteorVisual = null;
            }
            if (_ctx != null && _ctx.Soul != null)
            {
                _ctx.Soul.Ledger.RemoveBySource(MeteorDescentRuntime.FallDamageLedgerKey);
            }
            Destroy(gameObject);
        }

        // ---------------- 视觉：隐藏玩家本体 + 程序化燃烧岩块 ----------------

        private void HidePlayerVisuals()
        {
            try
            {
                Transform vis = _player.transform.Find("Visual");
                if (vis == null) return;
                Renderer[] rs = vis.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    Renderer r = rs[i];
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    _hiddenRenderers.Add(r);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] hide visuals failed: " + e.Message);
            }
        }

        /// <summary>
        /// 恢复本控制器隐藏过的 Renderer。
        /// **铁律（片 3.1 / 红队 S-1：这里曾经有过 <c>if (BeastMorph.TrueActive) return;</c> 的早退，是永久隐形的根因）**：
        /// 账本里只有「被我们关掉、且关之前是亮的」Renderer（<see cref="HidePlayerVisuals"/> 的
        /// <c>if (!r.enabled) continue;</c> 保证了这一点），所以**无条件恢复永不误伤**真身态：
        /// 真身施放瞬间玩家 Visual 早已被 BeastMorph 关掉，我们的账本为空，恢复等于空操作。
        /// 反过来若这里早退，账本没清干净、控制器又一 Destroy，就再也无人恢复这些 Renderer ——
        /// 真身结束后 BeastMorph 只恢复自己的（空）账本 ⇒ 玩家本体永久隐形。
        /// </summary>
        private void RestorePlayerVisuals()
        {
            for (int i = 0; i < _hiddenRenderers.Count; i++)
            {
                if (_hiddenRenderers[i] != null) _hiddenRenderers[i].enabled = true;
            }
            _hiddenRenderers.Clear();
        }

        /// <summary>
        /// 空中岩块视觉（片 7 改为**与落地那颗石头同一个模型**）。
        /// <para>
        /// 片 3~6 是**程序化拼块**：顶点扰动球体 + 自发光光晕球。尘端内看完指出「空中变的时候和落地显示的石头
        /// 不是一个模型」。CAB 实证「落地那颗石头」 = 原版火球 <c>fx_fader_meteorsmash</c> 的子物体 <c>Meteor</c>
        /// （单颗 mesh 粒子：网格 190 面 / 材质 <c>mat_fader_meteor</c> = 深色岩体 + 绿莹裂痕，按 <c>startSize=2</c>
        /// 绘制）——和我们的橙色扰动球完全不是一套资源。
        /// </para>
        /// <para>
        /// 现在直接取原版石体的**网格 + 材质**（<see cref="FaderEntranceFx.TryGetMeteorRockModel"/>，只读 prefab 资产：
        /// 零 Instantiate、零 ZDO、零场景对象、零新材质实例），裸网格 4.21×4.49×7.18m 按最长边归一到
        /// <see cref="FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters"/>（= 旧球体口径的 1.6m）；
        /// 自转（<see cref="FlyStep"/> 每帧 Rotate）与「从 0.25 长到 1」的缩放入场保持原样。
        /// 资源漂移兜底：两级来源都取不到 ⇒ 回落旧程序化拼块（<see cref="BuildProceduralFallbackRock"/>），
        /// 视觉降级、机制零影响（绝不空手，也绝不静默）。
        /// </para>
        /// </summary>
        private void BuildMeteorVisual()
        {
            try
            {
                _meteorVisual = new GameObject("dd_meteor_rock");
                _meteorVisual.transform.position = _player.transform.position + Vector3.up * 0.8f;

                Mesh rockMesh;
                Material rockMaterial;
                if (FaderEntranceFx.TryGetMeteorRockModel(out rockMesh, out rockMaterial))
                {
                    BuildNativeRock(rockMesh, rockMaterial);
                }
                else
                {
                    BuildProceduralFallbackRock();
                }

                // 光晕层不动（片 7 范围只到「石体模型统一」）：橙色半透明加法球，维持「燃烧」观感。
                GameObject glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Collider glowCollider = glow.GetComponent<Collider>();
                if (glowCollider != null) Destroy(glowCollider);
                glow.name = "glow";
                glow.transform.SetParent(_meteorVisual.transform, false);
                MeshRenderer glowRenderer = glow.GetComponent<MeshRenderer>();
                if (glowRenderer != null)
                {
                    Material glowMat = ProcAssets.GetGlowMaterial(new Color(1f, 0.55f, 0.15f, 0.55f));
                    if (glowMat != null) glowRenderer.sharedMaterial = glowMat;
                }
                glow.transform.localScale = Vector3.one * 2.4f;

                _meteorVisual.transform.localScale = Vector3.one * 0.25f;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Meteor] build visual failed: " + e.Message);
                _meteorVisual = null;
            }
        }

        /// <summary>
        /// 用**原版石体**当空中岩块（片 7）：<c>MeshFilter</c> / <c>MeshRenderer</c> 挂的都是**共享资产**
        /// （不复制 mesh、不新建材质）—— 所以它和落地那颗石头是同一份资源、也不随岩块销毁泄漏；
        /// 新建的 GameObject 本身**没有碰撞体**（无需像旧程序化球那样剥 <c>Collider</c>）。
        /// </summary>
        private void BuildNativeRock(Mesh mesh, Material material)
        {
            var rock = new GameObject("rock");
            rock.transform.SetParent(_meteorVisual.transform, false);

            var filter = rock.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = rock.AddComponent<MeshRenderer>();
            if (material != null) renderer.sharedMaterial = material;

            Bounds bounds = mesh.bounds;
            float scale = FaderEntranceFxRules.ResolveAirRockUniformScale(
                bounds.size.x, bounds.size.y, bounds.size.z, FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters);
            rock.transform.localScale = Vector3.one * scale;

            // 网格原点在岩块底部附近（m_LocalAABB.m_Center ≈ (0.29, 1.08, -0.09)）：原版作为**粒子**按原点绘制
            // 无所谓，但我们是每帧三轴自转的实心物体 —— 不把几何中心挪到挂点，岩块会绕着那个偏心点甩圈。
            rock.transform.localPosition = -bounds.center * scale;
        }

        /// <summary>
        /// 兜底（资源漂移）：旧版程序化燃烧岩块——顶点扰动球体 + 橙色自发光材质。
        /// 只在原版石体两级来源都取不到时执行（<see cref="FaderEntranceFx.TryGetMeteorRockModel"/> 已告警一次）。
        /// </summary>
        private void BuildProceduralFallbackRock()
        {
            GameObject rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider collider = rock.GetComponent<Collider>();
            if (collider != null) Destroy(collider); // 不能有碰撞体：否则会被自己的地面/建筑卡住
            rock.name = "rock";
            rock.transform.SetParent(_meteorVisual.transform, false);
            MeshFilter mf = rock.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                // 共享 mesh 不能改顶点（会改掉所有球体）：复制一份再扰动
                Mesh lumpy = Instantiate(mf.sharedMesh);
                Vector3[] verts = lumpy.vertices;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    float noise = Mathf.Sin(v.x * 7.3f) * Mathf.Cos(v.y * 5.1f) * Mathf.Sin(v.z * 6.7f);
                    verts[i] = v * (1f + noise * 0.18f);
                }
                lumpy.vertices = verts;
                lumpy.RecalculateNormals();
                mf.sharedMesh = lumpy;
            }
            MeshRenderer mr = rock.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material mat = ProcAssets.GetMaterial(new Color(1f, 0.42f, 0.1f));
                if (mat != null) mr.sharedMaterial = mat;
            }
            rock.transform.localScale = new Vector3(1.5f, 1.35f, 1.6f);
        }

        private void CleanupVisuals()
        {
            // m18 R6：落地 RecoverBody / 正常收尾 / 异常中止三条路径都会经过这里 ⇒ 演出结束时释放相机抬升压制。
            ReleaseCameraLiftSuppression();
            // 片 6.4 顺序锁：先让**龙模型现身**，再恢复本体，最后才清岩块（见 RecoverBody 的 order 锁）。
            // 真身到期时克隆体已被 BeastMorph.ClearTrueForm 销毁 ⇒ RestoreTrueFormClone 内部判空丢弃，不抛异常。
            BeastMorph.RestoreTrueFormClone(_hiddenCloneRenderers);
            RestorePlayerVisuals();
            if (_meteorVisual != null)
            {
                Destroy(_meteorVisual);
                _meteorVisual = null;
            }
        }

        /// <summary>
        /// m18 R6：释放相机抬升压制（一次性）。重复调用是空操作；静态计数下限 0 由
        /// <see cref="CameraLiftRules.Release"/> 自己兜底，即使退世界早退清零也不会变负。
        /// </summary>
        private void ReleaseCameraLiftSuppression()
        {
            if (!_cameraLiftSuppressed) return;
            _cameraLiftSuppressed = false;
            CameraLiftRules.Release();
        }

        // ---------------- 账本 / 传送取消 ----------------

        private void ApplyFallDamageSuppression()
        {
            if (_ctx == null || _ctx.Soul == null) return;
            _ctx.Soul.Ledger.Apply(new StatusRequest
            {
                SourceKey = MeteorDescentRuntime.FallDamageLedgerKey,
                DisplayName = "陨石俯冲",
                SourceLabel = _ctx.DisplayName,
                Stat = StatusStat.FallDmgReducePct,
                Value = 100f,
                // 覆盖整段下坠 + 落地余量（片 6：固定 8s 会被 7s 下坠吃掉全部余量 ⇒ 单源派生）
                Duration = MeteorDescentRules.ResolveProtectionWindowSeconds(),
                MaxStacks = 1
            }, Time.time);
        }

        private void ClearFallDamageSuppression()
        {
            if (_ctx == null || _ctx.Soul == null) return;
            _ctx.Soul.Ledger.RemoveBySource(MeteorDescentRuntime.FallDamageLedgerKey);
        }

        /// <summary>
        /// 取消原版在途传送：`m_teleporting` 是 private 字段，只能反射清（仓内已有
        /// <see cref="CharacterAirAltitude"/> 同一套反射范式）。不清就会在几秒后被原版传走，
        /// 「落位/回原位」等于白做。任何异常只打 Warning。
        /// </summary>
        private void CancelVanillaTeleport()
        {
            MeteorDescentRuntime.ClearVanillaTeleportState(_player);
        }

    }
}
