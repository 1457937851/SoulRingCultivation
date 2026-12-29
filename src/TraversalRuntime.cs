using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 钩子 4：`special_traversal`（4 类物理安全位移）宿主运行时。
    /// 经 <see cref="TraversalRules.TryResolveMode"/> 分发：
    /// <see cref="SpecialTraversalMode.SkyDive"/>（高跃缓降 + 落地砸震）、
    /// <see cref="SpecialTraversalMode.ShadowDash"/>（无敌短闪只穿怪不穿墙）、
    /// <see cref="SpecialTraversalMode.SpiderSprint"/>（高移速 + 省耐 + 安全前冲）、
    /// <see cref="SpecialTraversalMode.BurrowAmbush"/>（短暂脱仇恨 + 破土击飞范围伤害）。
    /// </summary>
    public static class TraversalRuntime
    {
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo TargetCreatureField = typeof(MonsterAI).GetField(
            "m_targetCreature", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo TargetStaticField = typeof(MonsterAI).GetField(
            "m_targetStatic", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo SetAlertedMethod = AccessTools.Method(
            typeof(BaseAI), "SetAlerted", new Type[] { typeof(bool) });

        // 原版削韧累积反射已上收为**单源宿主** `DdStaggerRuntime`（批 3 · S2 · P1-9）：
        // 本文件不再保留第二份削韧反射引用（源码锁：反射字段名在本文件出现 **0** 次，定义只在 DdStaggerRuntime 1 处）。

        /// <summary>
        /// 收口片：反射依赖加载期自检（原版符号取证失败会静默降级——削韧/推力/警戒不再生效却不报）。
        /// 由 <see cref="SelfTest.Run"/> 调用，把断链喷进日志，不等玩家按技能才发发现。返回问题清单（空 = 通过）。
        /// </summary>
        public static IReadOnlyList<string> ReflectionSelfCheck()
        {
            // 批 3 · S2 · P1-9：削韧反射的单源已迁到 DdStaggerRuntime —— 本方法**转调**它（不复制断言），
            // 与本文件仍自持的 m_body / SetAlerted 两条合并成一份问题清单。
            // 禁在本文件再判一次 AddStaggerDamage：两处各留一份就是「一处修好、另一处静默失效」。
            var problems = new List<string>();
            IReadOnlyList<string> staggerProblems = DdStaggerRuntime.ReflectionSelfCheck();
            for (int i = 0; i < staggerProblems.Count; i++) problems.Add(staggerProblems[i]);
            if (BodyField == null) problems.Add("Character.m_body 反射未解析（冲撞/拉拽 Rigidbody 施加将静默失效）");
            if (SetAlertedMethod == null) problems.Add("BaseAI.SetAlerted 反射未解析（冲撞警戒触发将静默失效）");
            return problems;
        }

        private static readonly Dictionary<int, float> s_travelInvulnUntil = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> s_threatDropUntil = new Dictionary<int, float>();

        public static void ClearAll()
        {
            s_travelInvulnUntil.Clear();
            s_threatDropUntil.Clear();
            // M8-08：换世界/退出时清光传送门（防上一个世界的门残留到新世界）
            ClearPortals();
        }

        public static void SetTravelInvulnerable(Player player, float seconds)
        {
            if (player == null || seconds <= 0f) return;
            int id = player.GetInstanceID();
            float until = Time.time + seconds;
            float existing;
            if (!s_travelInvulnUntil.TryGetValue(id, out existing) || until > existing)
            {
                s_travelInvulnUntil[id] = until;
            }
        }

        public static bool IsTravelInvulnerable(Player player)
        {
            if (player == null) return false;
            int id = player.GetInstanceID();
            float until;
            if (!s_travelInvulnUntil.TryGetValue(id, out until)) return false;
            if (Time.time >= until)
            {
                s_travelInvulnUntil.Remove(id);
                return false;
            }
            return true;
        }

        public static void SetThreatDropped(Player player, float seconds)
        {
            if (player == null || seconds <= 0f) return;
            int id = player.GetInstanceID();
            float until = Time.time + seconds;
            float existing;
            if (!s_threatDropUntil.TryGetValue(id, out existing) || until > existing)
            {
                s_threatDropUntil[id] = until;
            }
        }

        /// <summary>27h：试放抑制态下跳过本体状态挂账（复用 ShouldTouchLocalBody 门，消重 Ledger.Apply 门调用）。</summary>
        private static void ApplyIfLocalBody(SoulState soul, bool suppressBody, StatusRequest req)
        {
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                soul.Ledger.Apply(req, Time.time);
            }
        }

        public static bool IsThreatDropped(Character ch)
        {
            var player = ch as Player;
            if (player == null) return false;
            int id = player.GetInstanceID();
            float until;
            if (!s_threatDropUntil.TryGetValue(id, out until)) return false;
            if (Time.time >= until)
            {
                s_threatDropUntil.Remove(id);
                return false;
            }
            return true;
        }


        /// <summary>
        /// `dash_move` 投送轨的特殊形态入口（模块组装化批 B4 · R7/R8）：形态从此住 `delivery_params.mode`，
        /// 与 `special_handler` **完全解耦**（B5b 摘钩子后这些技能照样有形态）。
        /// <para>返回 <c>false</c> = 本发没有形态（普通 `dash_move`）⇒ 调用方回落
        /// `ExecuteDashMove` / `SkillDashSweep`（原行为逐位）。返回 <c>true</c> = 本发已被形态轨接管
        /// （分派结果不论成功/失败，含「骑乘/附着被拒 + 统一提示」）⇒ 调用方**不得**再走回落
        /// （否则拒绝态会被回落路径又跑一次，变成「提示了但还是位移了」）。</para>
        /// <para>**不播表现**：runner 在 switch 之前已播过（见 <see cref="Handle"/> 的说明）。</para>
        /// </summary>
        public static bool TryDispatchForm(SkillExecutionContext ctx)
        {
            SpecialTraversalMode mode;
            if (!TryResolveCastMode(ctx, out mode)) return false;
            if (BlocksBodyMovement(ctx, mode)) return true;
            DispatchMode(ctx, mode);
            return true;
        }

        /// <summary>
        /// 形态解析（两个入口共用的**唯一**一份）：空/死亡检查 + `delivery_params.mode`（别名 `traversal_mode` 兜底）。
        /// <para>B4「形态独立」：这里**不看 `special_handler`**——`special_traversal` 这个字符串本身解不出任何模式，
        /// 而「`special_handler` 列直接写模式名」这条旧回落是零使用形态（库内 0 行），留着只会让形态看起来仍依赖钩子。</para>
        /// <para>返回 false = 本发不归位移形态管（解析失败且计划里也没有形态位）。</para>
        /// </summary>
        private static bool TryResolveCastMode(SkillExecutionContext ctx, out SpecialTraversalMode mode)
        {
            mode = SpecialTraversalMode.SkyDive;
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;
            if (ctx.Caster.IsDead()) return false;
            if (TraversalRules.TryResolveMode(ctx.Plan.Delivery.RawParams, out mode)) return true;
            if (!ctx.Plan.Delivery.HasTraversalMode)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] unable to resolve traversal mode from delivery_params='" + ctx.Plan.Delivery.RawParams + "'");
                }
                return false;
            }
            mode = ctx.Plan.Delivery.TraversalMode;
            return true;
        }

        /// <summary>
        /// 骑乘/附着门（两个入口共用的**唯一**一份）：返回 true = 已拒绝并提示，调用方按「本发已消费」处理。
        /// C5 援护例外见 <see cref="ExecuteAllyGuard"/> 的不可瞬移四态。
        /// </summary>
        private static bool BlocksBodyMovement(SkillExecutionContext ctx, SpecialTraversalMode mode)
        {
            if (mode == SpecialTraversalMode.AllyGuard) return false;
            if (!ctx.Caster.IsAttached() && !ctx.Caster.IsAttachedToShip()) return false;
            DouluoPlugin.ShowMsg("骑乘或附着状态下无法使用位移魂技");
            return true;
        }

        /// <summary>
        /// **全 10 模式共享分派器**（模块组装化批 B4 · R7）。
        /// <para>本 switch 是十种特殊位移形态的**唯一**分派点：`special_traversal` 钩子轨（<see cref="Handle"/>）与
        /// `dash_move` 投送轨（<see cref="TryDispatchForm"/>）都调它。**禁在别处再写第二份 `switch (SpecialTraversalMode)`**
        /// ——两份各写一份就是「钩子轨改了、投送轨漏了」的断环（B5b 摘钩子后只剩投送轨时尤其致命）。</para>
        /// <para>本方法**不播表现**（归属调用方，见 <see cref="Handle"/> 说明），也**不做**空/死亡/附着门（同上）。</para>
        /// </summary>
        private static bool DispatchMode(SkillExecutionContext ctx, SpecialTraversalMode mode)
        {
            switch (mode)
            {
                case SpecialTraversalMode.SkyDive:
                    return ExecuteSkyDive(ctx);
                case SpecialTraversalMode.ShadowDash:
                    return ExecuteShadowDash(ctx);
                case SpecialTraversalMode.SpiderSprint:
                    return ExecuteSpiderSprint(ctx);
                case SpecialTraversalMode.BurrowAmbush:
                    return ExecuteBurrowAmbush(ctx);
                case SpecialTraversalMode.Jump:
                    return ExecuteJump(ctx);
                case SpecialTraversalMode.Charge:
                    return ExecuteCharge(ctx);
                case SpecialTraversalMode.Swap:
                    return ExecuteSwap(ctx);
                case SpecialTraversalMode.Pull:
                    return ExecutePull(ctx);
                case SpecialTraversalMode.Portal:
                    return ExecutePortal(ctx);
                case SpecialTraversalMode.AllyGuard:
                    return ExecuteAllyGuard(ctx);
                default:
                    return false;
            }
        }

        // ---------------- 1. 凌空俯冲：高跃缓降 + 落地砸震 ----------------

        /// <summary>
        /// 位移距离的**唯一收口**（2026-12-07 拍板：`dash_move` 距离接环系数、6 米地板）：
        /// 基距离先过 <see cref="TraversalRules.ResolveMaxDistance"/>（1..40m 单源钳制），
        /// 这里乘本技能的环系数（<see cref="SkillSystem.SkillYearMultiplier"/> = ArchetypeRules.RingYearCoefficient）。
        /// <para>算术全在 Core（<see cref="TraversalRules.ScaleDashDistance"/>）：宿主只管「取钳制值 + 取倍率」，
        /// 禁在这里再写一份乘系数/地板（第二份数学）。</para>
        /// <para>不接缩放的路径（刻意）：传送/换位（<see cref="SkillTeleportRuntime"/>）与真身机制位闪现
        /// （<see cref="QueenSkillRules.BlinkMaxDistanceMeters"/> 那条）—— 2026-12-07 决策已排除。</para>
        /// <para>2026-12-07 第二轮补口：<c>SkillDashSweep.Execute</c>（`dash_move` 缺省位移主路径）也**转调本函数**——
        /// 它原先直接读 `Mathf.Max(0.5f, DashDistance)`，是唯一漏接缩放的口子。本函数因此从 private 升为
        /// internal（同程序集可见），仍是「收口只有一处」。</para>
        /// <para>P1（2026-12-07 精调接位移）：在环系数之后**再乘一次精调效果段倍率**
        /// （<see cref="TuneInvestmentRuntime.DamageMultiplier" /> = 类型无关的「效果段」，未投入恰好 1f）；
        /// 乘区顺序与地板全部下沉到 <see cref="TraversalRules.ScaleDashDistance(float, float, float)" />：
        /// 钳制 → 环系数 → 精调 → 6 米地板（地板作用于缩放后）。<c>SkillDashSweep</c> 走同一函数 ⇒ 自动生效。</para>
        /// </summary>
        internal static float EffectiveDashDistance(SkillExecutionContext ctx)
        {
            float baseDistanceMeters = TraversalRules.ResolveMaxDistance(ctx.Plan.Delivery.DashDistance);
            float ringCoefficient = (ctx.Soul != null && ctx.Skill != null)
                ? SkillSystem.SkillYearMultiplier(ctx.Soul, ctx.Skill)
                : 1f;
            // null Soul/Skill（机制入口/真身旁路）⇒ DamageMultiplier 返回 1f（未投入），逐位基线。
            float tuneMultiplier = TuneInvestmentRuntime.DamageMultiplier(ctx.Soul, ctx.Skill);
            return TraversalRules.ScaleDashDistance(baseDistanceMeters, ringCoefficient, tuneMultiplier);
        }

        private static bool ExecuteSkyDive(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            SkyDivePlan dive = TraversalRules.ComputeSkyDive(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);

            // 27e：试放抑制态跳过本体位移（ForceJump 高跃）与坠落伤免疫挂账（同步 Execute 内活读 SuppressFor）；缓降速度钳制跨帧消费创建时快照
            bool suppressBody = SkillChoreography.SuppressFor(caster);

            // 凌空俯冲期间临时免疫坠落伤（落地后立即清除）
            const string noFallKey = "skill:traversal:skydive:nofall";
            ApplyIfLocalBody(ctx.Soul, suppressBody, new StatusRequest
            {
                SourceKey = noFallKey,
                DisplayName = "凌空缓降",
                SourceLabel = ctx.DisplayName,
                Stat = StatusStat.FallDmgReducePct,
                Value = 100f,
                Duration = 8f,
                MaxStacks = 1
            });

            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);
            float maxHoriz = ctx.Plan.Delivery.DashDistance > 0f
                ? EffectiveDashDistance(ctx)
                : 8f;
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
            TraversalPlan horizPlan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.SkyDive,
                ToDdVec3(caster.transform.position),
                ToDdVec3(dir),
                maxHoriz,
                charRadius,
                (o, d, m) => ProbeWallDistance(caster, ToVec3(o), ToVec3(d), m, charRadius, charHeight, stopAtMonsters: false));

            float upVel = Mathf.Clamp(Mathf.Sqrt(2f * 15f * dive.LaunchHeightMeters), 10f, 22f);
            float forwardSpeed = horizPlan.TravelDistance > 0.5f ? Mathf.Clamp(horizPlan.TravelDistance * 0.75f, 3f, 10f) : 4f;
            Vector3 launchVel = dir * forwardSpeed + Vector3.up * upVel;

            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                caster.ForceJump(launchVel, true);
            }
            // 27h：起跳特效挂本体（与 dash fx_backstab 口径一致），试放抑制态不播
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                SkillSystem.SpawnVfx("fx_backstab", caster.transform.position + Vector3.up * 0.8f);
                // 联机表现 C · Wave 2（批 E · P2）：起跳起点 fx 远端重建
                RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                    SkillFxEventFxKind.FxBackstab, caster.transform.position + Vector3.up * 0.8f);
            }

            var go = new GameObject("dd_traversal_skydive");
            var ctrl = go.AddComponent<DdSkyDiveController>();
            ctrl.Init(ctx, dive, noFallKey, suppressBody);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：凌空跃起（缓降 " + dive.FallSpeedMetersPerSecond.ToString("0.0") + "m/s）");
            return true;
        }

        // ---------------- 2. 幽影闪袭：无敌短闪，只穿怪物不穿墙 ----------------

        private static bool ExecuteShadowDash(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 startPos = caster.transform.position;
            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);
            float maxDist = EffectiveDashDistance(ctx);
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);

            // stopAtMonsters=false：探测忽略角色层，严格在地形/建筑/实心静态墙前留足安全余量停止
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.ShadowDash,
                ToDdVec3(startPos),
                ToDdVec3(dir),
                maxDist,
                charRadius,
                (o, d, m) => ProbeWallDistance(caster, ToVec3(o), ToVec3(d), m, charRadius, charHeight, stopAtMonsters: false));

            Vector3 safeDest = ResolveSafeGroundedDestination(
                caster, startPos, dir, plan.TravelDistance, charRadius, charHeight);

            float actualDist = Vector3.Distance(
                new Vector3(startPos.x, 0f, startPos.z),
                new Vector3(safeDest.x, 0f, safeDest.z));

            // 27d：试放抑制态跳过本体位移与本体无敌（同步 Execute 内活读 SuppressFor），对靶走廊伤害保留
            bool suppressBody = SkillChoreography.SuppressFor(caster);
            // 27h：无敌/起点特效/位移/落点特效均挂本体（局部量统一，仿 dash applyBodyMove），试放抑制态全不播；对靶走廊伤害在门外保留
            bool applyBodyMove = ForgePreviewRules.ShouldTouchLocalBody(suppressBody);
            if (applyBodyMove)
            {
                SetTravelInvulnerable(caster, 0.45f);
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 1.0f);
                SkillDashSweep.MoveCharacterSafely(caster, safeDest);
                SkillSystem.SpawnVfx("fx_crit", safeDest + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 D）：幽影闪袭位移首尾一包（终点时刻发）
                RemoteCastFxRuntime.SendDashTrail(ctx.Caster, FxSkillId(ctx),
                    startPos + Vector3.up * 1.0f, safeDest + Vector3.up * 0.9f);
            }

            ExecuteCorridorOrEndpointPayloads(ctx, startPos, safeDest, dir, actualDist, corridorWidth: Mathf.Max(2.4f, charRadius * 3f), staggerEnemies: false);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：幽影闪袭（闪进 " + actualDist.ToString("0.0") + "m" + (plan.StoppedByWall ? " · 遇墙安全止步" : "") + "）");
            return true;
        }

        // ---------------- 3. 蛛影疾行：高移速 + 省耐 + 安全前冲 ----------------

        private static bool ExecuteSpiderSprint(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            // 27f：试放抑制态跳过本体状态挂账（移速/省耐）与本体位移（同步 Execute 内活读 SuppressFor），对靶走廊伤害保留
            bool suppressBody = SkillChoreography.SuppressFor(caster);
            SpiderSprintPlan sprint = TraversalRules.ComputeSpiderSprint(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);
            float dur = ctx.Plan.Delivery.Duration > 0f ? ctx.Plan.Delivery.Duration : 6f;

            string keyBase = "skill:traversal:spider:" + (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId);
            ApplyIfLocalBody(ctx.Soul, suppressBody, new StatusRequest
            {
                SourceKey = keyBase + ":move",
                DisplayName = ctx.DisplayName + "·疾行",
                SourceLabel = ctx.Plan.NameBase,
                Stat = StatusStat.MoveSpeedPct,
                Value = sprint.MoveSpeedBonusPct,
                Duration = dur,
                MaxStacks = 1
            });

            // StaminaCostPct 为负值表示减少耐力消耗（CombatPipeline.ComputeStaminaCost）
            ApplyIfLocalBody(ctx.Soul, suppressBody, new StatusRequest
            {
                SourceKey = keyBase + ":stamina",
                DisplayName = ctx.DisplayName + "·省耐",
                SourceLabel = ctx.Plan.NameBase,
                Stat = StatusStat.StaminaCostPct,
                Value = -sprint.StaminaCostReductionPct,
                Duration = dur,
                MaxStacks = 1
            });

            StatusRuntimeAdapter.SyncMoveSpeed(caster, ctx.Soul);

            Vector3 startPos = caster.transform.position;
            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);
            float maxDist = ctx.Plan.Delivery.DashDistance > 0f
                ? EffectiveDashDistance(ctx)
                : 6f;
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);

            // SpiderSprint 不穿怪（stopAtMonsters=true）也不穿墙
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.SpiderSprint,
                ToDdVec3(startPos),
                ToDdVec3(dir),
                maxDist,
                charRadius,
                (o, d, m) => ProbeWallDistance(caster, ToVec3(o), ToVec3(d), m, charRadius, charHeight, stopAtMonsters: true));

            Vector3 safeDest = ResolveSafeGroundedDestination(
                caster, startPos, dir, plan.TravelDistance, charRadius, charHeight);

            float actualDist = Vector3.Distance(
                new Vector3(startPos.x, 0f, startPos.z),
                new Vector3(safeDest.x, 0f, safeDest.z));

            // 27h：疾行起点/落点特效挂本体（与 dash fx_backstab/fx_crit 口径一致），试放抑制态不播；对靶走廊伤害在门外保留
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 0.9f);
                SkillDashSweep.MoveCharacterSafely(caster, safeDest);
                SkillSystem.SpawnVfx("fx_crit", safeDest + Vector3.up * 0.8f);
                // 联机表现 C · Wave 2（批 D）：蛛影疾行位移首尾一包
                RemoteCastFxRuntime.SendDashTrail(ctx.Caster, FxSkillId(ctx),
                    startPos + Vector3.up * 0.9f, safeDest + Vector3.up * 0.8f);
            }

            ExecuteCorridorOrEndpointPayloads(ctx, startPos, safeDest, dir, actualDist, corridorWidth: 2.2f, staggerEnemies: false);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：移速 +" + sprint.MoveSpeedBonusPct.ToString("0")
                + "%、耗耐 -" + sprint.StaminaCostReductionPct.ToString("0") + "%（" + dur.ToString("0.#") + "s）");
            return true;
        }

        // ---------------- 5. 抛物线跳跃（M8-08 b 片）：起跳 → 空中划弧 → 落点结算 ----------------

        /// <summary>
        /// 引擎重力（m/s²，refine#7 P0-1）：取 `-Physics.gravity.y`（Valheim 的 gravity 为负值）。
        /// 拿不到/非法时回落 <see cref="TraversalRules.DefaultGravityMetersPerSecond2"/>——那个 15 仅是**离线缺省**（sky_dive 惯例值），
        /// 不是运行时应该信任的常数；端内如发现落距偏大/偏小，先查这里是否拿到真值。
        /// </summary>
        private static float EngineGravityMetersPerSecond2
        {
            get
            {
                try
                {
                    float g = -Physics.gravity.y;
                    if (g > 0.1f && !float.IsNaN(g) && !float.IsInfinity(g)) return g;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Traversal] read Physics.gravity failed: " + e.Message);
                }
                return TraversalRules.DefaultGravityMetersPerSecond2;
            }
        }

        private static bool ExecuteJump(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            JumpTraversalPlan jump = TraversalRules.ComputeJump(
                ctx.Soul.Level, ctx.Soul.RingsAbsorbed, ctx.Plan.Delivery.DashDistance, EngineGravityMetersPerSecond2);

            Vector3 startPos = caster.transform.position;
            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);

            // 落点先按 0.5m 步进探针校验：墙前止步（跳跃同样不得穿墙/掤进石头）
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.Jump,
                ToDdVec3(startPos),
                ToDdVec3(dir),
                jump.TravelMeters,
                charRadius,
                (o, d, m) => ProbeWallDistance(caster, ToVec3(o), ToVec3(d), m, charRadius, charHeight, stopAtMonsters: false));

            Vector3 landPos = ResolveSafeGroundedDestination(
                caster, startPos, dir, plan.TravelDistance, charRadius, charHeight);
            float actual = HorizontalDistance(startPos, landPos);
            if (actual < SkillDisplacementRules.MinTravelDistanceMeters)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Blocked, null);
                return true;
            }

            bool suppressBody = SkillChoreography.SuppressFor(caster);
            bool applyBodyMove = ForgePreviewRules.ShouldTouchLocalBody(suppressBody);
            if (applyBodyMove)
            {
                // 前进速度按实际落距回算，保证落在 safe 点附近
                float airTime = Mathf.Max(0.25f, jump.AirTimeSeconds);
                Vector3 launchVel = dir * (actual / airTime) + Vector3.up * jump.LaunchUpSpeed;
                caster.ForceJump(launchVel, true);
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 0.8f);
                // 联机表现 C · Wave 2（批 E · P2）：跳跃起点 fx 远端重建
                RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                    SkillFxEventFxKind.FxBackstab, startPos + Vector3.up * 0.8f);
            }

            var go = new GameObject("dd_traversal_jump");
            var ctrl = go.AddComponent<DdJumpController>();
            ctrl.Init(ctx, jump, startPos, landPos, dir);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：跳跃 " + SkillDisplacementRules.FormatMeters(actual));
            return true;
        }

        // ---------------- 4. 地穴潜行：短暂脱仇恨 + 破土击飞范围伤害 ----------------

        private static bool ExecuteBurrowAmbush(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            BurrowAmbushPlan burrow = TraversalRules.ComputeBurrowAmbush(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);

            SetThreatDropped(caster, burrow.ThreatDropSeconds);
            ClearAggroOnNearbyMonsters(caster, 35f);

            Vector3 startPos = caster.transform.position;
            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);
            float maxDist = ctx.Plan.Delivery.DashDistance > 0f
                ? EffectiveDashDistance(ctx)
                : 8f;
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);

            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.BurrowAmbush,
                ToDdVec3(startPos),
                ToDdVec3(dir),
                maxDist,
                charRadius,
                (o, d, m) => ProbeWallDistance(caster, ToVec3(o), ToVec3(d), m, charRadius, charHeight, stopAtMonsters: false));

            Vector3 safeDest = ResolveSafeGroundedDestination(
                caster, startPos, dir, plan.TravelDistance, charRadius, charHeight);

            // 27d：试放抑制态跳过本体无敌（同步 Execute 内活读 SuppressFor）；burrow 跨帧位移用创建时快照 suppressBody 传入控制器
            bool suppressBody = SkillChoreography.SuppressFor(caster);
            bool applyBodyFx = ForgePreviewRules.ShouldTouchLocalBody(suppressBody);
            if (applyBodyFx)
            {
                SetTravelInvulnerable(caster, 0.55f);
                // 口径第三 clause（refine#6）：无伤害伴随的本体位置视觉（尘土/起点火花）= 抑制
                SkillSystem.SpawnVfx("vfx_HitSparks", startPos + Vector3.up * 0.4f);
            }

            var go = new GameObject("dd_traversal_burrow");
            var ctrl = go.AddComponent<DdBurrowController>();
            ctrl.Init(ctx, burrow, startPos, safeDest, 0.4f, suppressBody);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：潜地脱仇 " + burrow.ThreatDropSeconds.ToString("0.0") + "s，准备破土突袭");
            return true;
        }

        internal static void ExecuteBurrowBreakout(SkillExecutionContext ctx, BurrowAmbushPlan burrow, Vector3 breakoutPos, bool suppressBodyMove)
        {
            if (ctx == null || ctx.Caster == null || ctx.Caster.IsDead() || ctx.Soul == null) return;

            // 27d：破土本体位移消费 burrow 创建时快照（跨帧，禁活读静态旗标）；破土对靶伤害/击飞保留
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBodyMove))
            {
                SkillDashSweep.MoveCharacterSafely(ctx.Caster, breakoutPos);
            }
            float radius = burrow.BreakoutKnockbackRadiusMeters * Mathf.Max(0.1f, ctx.RadiusMultiplier);

            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(ctx.Caster, breakoutPos, radius);
            bool hasDamagePayload = ctx.Plan != null && ctx.Plan.HasPayload(SkillPayloadKind.Damage);

            if (ctx.Plan != null && ctx.Plan.Payloads != null && ctx.Plan.Payloads.Count > 0)
            {
                SkillPayloadExecutor.ExecutePayloads(ctx, sel.Characters, breakoutPos, 1f);
            }

            if (!hasDamagePayload)
            {
                SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(ctx.Soul, ctx.Skill, ctx.Plan, 1.5f, "blunt");
                // 27i refine：无伤害负载的砸震兑底伤害补记受体（旁路清零，同 ExecuteDamage 口径）
                SkillCombatHelpers.PowerStrike(ctx.Caster, breakoutPos, radius, dmg, 35f, 3f, c => ctx.RecordActualHit(c));
            }
            else
            {
                // 附带破土击飞效果：给范围内被命中的敌方怪物施加硬直与击退推力
                ApplyBreakoutKnockback(ctx.Caster, breakoutPos, sel.EnemyCharacters, 28f);
            }

            SkillSystem.SpawnVfx("fx_dynamite_explosion", breakoutPos + Vector3.up * 0.35f);
            DdNovaRing.Spawn(breakoutPos, new Color(0.70f, 0.52f, 0.25f, 1f), radius, 0.45f);
            // 联机表现 C · Wave 2（批 E · P1）：破土击飞爆炸环远端重建（fx_dynamite@+0.35 + 环@位置）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, FxSkillId(ctx), SkillFxEventFxKind.TrapExplosion,
                breakoutPos, breakoutPos + Vector3.up * 0.35f, radius, 0.45f, new Color(0.70f, 0.52f, 0.25f, 1f), 0f);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：破土击飞 " + sel.EnemyCharacters.Count + " 个目标（半径 " + radius.ToString("0.#") + "m）");
        }

        private static void ApplyBreakoutKnockback(Player caster, Vector3 center, IReadOnlyList<Character> enemies, float pushForce)
        {
            if (enemies == null || enemies.Count == 0) return;
            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    Character c = enemies[i];
                    if (c == null || c.IsDead() || c is Player) continue;
                    Vector3 pushDir = c.transform.position - center;
                    pushDir.y = 0f;
                    if (pushDir.sqrMagnitude < 1e-4f) pushDir = caster != null ? caster.transform.forward : Vector3.forward;
                    pushDir.Normalize();
                    try
                    {
                        c.Stagger(pushDir);
                        var rb = BodyField != null ? BodyField.GetValue(c) as Rigidbody : null;
                        if (rb != null && !rb.isKinematic)
                        {
                            rb.AddForce((pushDir + Vector3.up * 0.55f).normalized * pushForce, ForceMode.VelocityChange);
                        }
                    }
                    catch (Exception e)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[Traversal] breakout knockback failed: " + e.Message);
                        }
                    }
                }
            }
        }

        private static void ClearAggroOnNearbyMonsters(Player caster, float radius)
        {
            if (caster == null) return;
            try
            {
                var all = Character.GetAllCharacters();
                if (all == null) return;
                Vector3 pos = caster.transform.position;
                for (int i = 0; i < all.Count; i++)
                {
                    Character c = all[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    if (Vector3.Distance(c.transform.position, pos) > radius) continue;
                    var ai = c.GetBaseAI() as MonsterAI;
                    if (ai == null) continue;
                    if (ai.GetTargetCreature() == caster)
                    {
                        ClearMonsterTarget(ai);
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] ClearAggro failed: " + e.Message);
                }
            }
        }

        internal static void ClearMonsterTarget(MonsterAI ai)
        {
            if (ai == null) return;
            try
            {
                if (TargetCreatureField != null) TargetCreatureField.SetValue(ai, null);
                if (TargetStaticField != null) TargetStaticField.SetValue(ai, null);
                if (ai.IsAlerted() && SetAlertedMethod != null)
                {
                    SetAlertedMethod.Invoke(ai, new object[] { false });
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] ClearMonsterTarget failed: " + e.Message);
                }
            }
        }

        // ---------------- 6. 冲撞（M8-08 b 片）：带碰撞冲锋，撞到生物即停并击退削韧 ----------------

        private static bool ExecuteCharge(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            ChargeTraversalPlan charge = TraversalRules.ComputeCharge(
                ctx.Soul.Level, ctx.Soul.RingsAbsorbed, ctx.Plan.Delivery.DashDistance);

            Vector3 startPos = caster.transform.position;
            Vector3 dir = SkillDashSweep.ResolveDashDir(ctx);

            float moved = 0f;
            Character collidedEnemy = null;
            Vector3 pos = startPos;
            int steps = SkillDashPhysicsRules.ComputeStepCount(charge.TravelMeters);
            float stepSize = charge.TravelMeters / Mathf.Max(1, steps);
            for (int i = 0; i < steps; i++)
            {
                // 冲撞不穿怪（TryAdvanceStep 遇角色层即停）也不穿墙；停在墙前不报错，属正常冲程结束
                SkillDashSweep.StepOutcome step = SkillDashSweep.TryAdvanceStep(caster, pos, dir, stepSize);
                pos = step.EndPosition;
                moved += step.MovedDistance;
                if (step.HitCharacter != null) collidedEnemy = step.HitCharacter;
                if (step.Blocked) break;
            }

            bool suppressBody = SkillChoreography.SuppressFor(caster);
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 1f);
                SkillDashSweep.MoveCharacterSafely(caster, pos);
                SkillSystem.SpawnVfx("fx_crit", pos + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 D）：冲撞位移首尾一包
                RemoteCastFxRuntime.SendDashTrail(ctx.Caster, FxSkillId(ctx),
                    startPos + Vector3.up * 1f, pos + Vector3.up * 0.9f);
            }

            // 撞到的那一个额外给推力 + 踉跄（对靶结算保留）
            if (collidedEnemy != null && !(collidedEnemy is Player) && !collidedEnemy.IsDead())
            {
                ApplyKnockback(collidedEnemy, dir, charge.KnockbackForce, charge.StaggerForce);
            }

            ExecuteCorridorOrEndpointPayloads(ctx, startPos, pos, dir, moved, corridorWidth: 2.4f, staggerEnemies: true);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：冲撞 " + SkillDisplacementRules.FormatMeters(moved)
                + (collidedEnemy != null ? " · 撞飞 " + collidedEnemy.name : ""));
            return true;
        }

        /// <summary>
        /// 给一个角色施加踉跄 + 推力（冲撞/拉拽共用；只在调用栈内使用）。
        /// <paramref name="staggerForce"/> 是**削韧量**（refine#7 P0-2 消费成长项）：
        /// 经 `Character.AddStaggerDamage(float, Vector3, HitData)` 累加，达阈值才踉跄——
        /// 原版自带 `m_staggerDamageFactor` 免疫判定与 `hit != null` 守卫，传 null HitData 安全（取证 character_ilspy.cs:2614-2655）。
        /// </summary>
        private static void ApplyKnockback(Character target, Vector3 dir, float force, float staggerForce)
        {
            if (target == null || target.IsDead()) return;
            try
            {
                target.Stagger(dir);
                // 削韧累积走单源宿主（批 3 · S2 · P1-9 上收；行为逐字节不变：同一个 protected 方法 + null HitData）
                if (staggerForce > 0f) DdStaggerRuntime.AddPoints(target, staggerForce, dir);
                var rb = BodyField != null ? BodyField.GetValue(target) as Rigidbody : null;
                if (rb != null && !rb.isKinematic)
                {
                    rb.AddForce((dir + Vector3.up * 0.45f).normalized * force, ForceMode.VelocityChange);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Traversal] knockback failed: " + e.Message);
            }
        }

        // ---------------- 7. 换位（M8-08 b 片）：与主目标互换位置 ----------------
        //   C 波 · S5 · C4（规格 §4.3 / A4）：入口先选「友军优先」，无友军不早退 —— 回落到既有对敌换位。

        /// <summary>
        /// 换位入口（C4）：友军优先 → 无友军回落到对敌 → 都没有才 `NoTarget`。
        /// <para>**A4 的机械后果**：`allies_radius` 的选区**只含友方**（`SkillTargetQuery` 的
        /// `SelectByDistance(..., friendly: true, ...)`）⇒ 单人时 `PrimaryTarget` 恒 null，
        /// 必须补**一次**敌对球查（<see cref="QueryNearestHostile"/>）才能“照常与最近敌换位”。</para>
        /// <para>**顺序是命门**（规格 §4.6 源码锁②）：友军路径**先发包（<c>RequestTargetMove</c>）再移本体**——
        /// 反过来的话目标端可能拒绝（档 B），而本体已经跑了，就是无谓的单边位移。</para>
        /// </summary>
        private static bool ExecuteSwap(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;

            Player ally = PrimaryAlly(ctx);
            Character enemy = PrimaryTarget(ctx);
            // 只有「没友军」时才值得花一次球查（有友军时敌人是谁无关）
            if (ally == null && enemy == null) enemy = QueryNearestHostile(ctx);

            SwapTargetKind kind = TraversalRules.ResolveSwapTargetKind(ally != null, enemy != null);
            if (kind == SwapTargetKind.None)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.NoTarget, null);
                return true;
            }
            if (TraversalRules.ResolveAllySwapMode(ally != null) == AllySwapMode.EnemySwap)
            {
                return ExecuteEnemySwap(ctx, enemy);
            }

            // ================== 友军换位（C4 新路径） ==================
            SwapTraversalPlan swap = TraversalRules.ComputeSwap(ctx.Plan.Delivery.DashDistance);
            Vector3 casterPos = caster.transform.position;
            Vector3 allyPos = ally.transform.position;
            float gap = HorizontalDistance(casterPos, allyPos);
            if (!TraversalRules.CanSwap(gap, swap))
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName,
                    gap <= swap.ContactBufferMeters ? SkillCastFailure.AlreadyThere : SkillCastFailure.OutOfRange,
                    SkillDisplacementRules.FormatMeters(gap) + " / 上限 " + SkillDisplacementRules.FormatMeters(swap.MaxSwapDistanceMeters));
                return true;
            }

            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
            // 档 A（本机预校验）：**双端落点都要能站**才发请求 —— 任一侧不通就谁都不动
            // （与对敌 swap 同一口径：allyDest 只是本机近似，友军那边的地形以目标端复检为准 ⇒ 才有档 B）
            Vector3 toAllyDir = allyPos - casterPos;
            toAllyDir.y = 0f;
            Vector3 toCasterDir = -toAllyDir;
            Vector3 allyDest = ResolveSafeGroundedDestination(caster, allyPos, toCasterDir.normalized, gap, charRadius, charHeight);
            Vector3 casterDest = ResolveSafeGroundedDestination(caster, casterPos, toAllyDir.normalized, gap, charRadius, charHeight);
            float allyReach = HorizontalDistance(allyPos, allyDest);
            float casterReach = HorizontalDistance(casterPos, casterDest);
            if (allyReach < gap * 0.8f || casterReach < gap * 0.8f)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Blocked, null);
                return true;
            }

            // 27h 试放抑制：不写任何人的位置（远端玩家位置不归本机权威，预览更不能惊动队友）；
            // 与对敌 swap 同口径：在双方原位结算载荷、不报错
            bool suppressBody = SkillChoreography.SuppressFor(caster);
            if (!ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                ExecuteCorridorOrEndpointPayloads(ctx, allyPos, allyPos, toCasterDir.normalized, gap, corridorWidth: 2f, staggerEnemies: true);
                return true;
            }

            // ③ 先发包：友军位移由**友军 owner 客户端**执行（原版 TeleportTo），本机只写自己
            SkillTeleportResult rejected;
            bool requested = SkillTeleportRuntime.RequestTargetMove(
                caster, ally, allyDest,
                ctx.Plan != null ? ctx.Plan.SkillId : "", SkillTeleportRules.SwapDeliverMode, out rejected);
            if (!requested)
            {
                // 档 A：请求没发出去或被本地权威侧拒了 ⇒ 谁都不动（不造就“本体单边闪现”）
                if (rejected != null)
                {
                    SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.ServerRejected,
                        SkillTeleportRules.DescribeReason((int)rejected.ReasonCode,
                            rejected.ReasonCode == SkillTeleportReasonCode.TooFar
                                ? SkillTeleportRules.ComposeMetersDetail(rejected) : null));
                }
                else
                {
                    SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.NoTarget, "目标不可位移");
                }
                return true;
            }

            // ④ 再动本体（档 B 诚实代价：友军那边可能拒绝/复检不过 ⇒ 友军不动、我已动，日志一行）
            SkillSystem.SpawnVfx("fx_backstab", casterPos + Vector3.up * 1f);
            SkillDashSweep.MoveCharacterSafely(caster, casterDest);
            // 联机表现 C · Wave 2（批 E · P2）：友军换位起点 fx 远端重建
            RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                SkillFxEventFxKind.FxBackstab, casterPos + Vector3.up * 1f);

            // ⑤ 跑既有 payload（嘲讽 / 护盾 / 减伤），路径口径与对敌换位一致
            ExecuteCorridorOrEndpointPayloads(ctx, allyPos, allyDest, toCasterDir.normalized, gap, corridorWidth: 2f, staggerEnemies: true);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：与 " + ally.name + " 换位（" + SkillDisplacementRules.FormatMeters(gap) + "）");
            return true;
        }

        /// <summary>
        /// C4：选区里的第一个合格友军（`allies_radius` 的 <c>FriendlyCharacters</c> 已按瞄准点距离排序）。
        /// <para>**必须排除自己**：快照把施法者本人也算作友方（`SkillTargetSnapshot.Classify` 对 self 给
        /// `isFriendly = true`）⇒ 不排就是“跟自己换位”。</para>
        /// <para>同时也排除 PvP 敌对玩家（`IsFriendlyTarget` 已按开关判定，这里拿到的已是友方集）。</para>
        /// </summary>
        private static Player PrimaryAlly(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Selection == null || ctx.Selection.FriendlyCharacters == null) return null;
            for (int i = 0; i < ctx.Selection.FriendlyCharacters.Count; i++)
            {
                var p = ctx.Selection.FriendlyCharacters[i] as Player;
                if (p == null || p == ctx.Caster || p.IsDead()) continue;
                return p;
            }
            return null;
        }

        /// <summary>
        /// C4 单人/无友军回落（A4 / 规格 §4.3-4）：`targeting=allies_radius` 的选敌集**只含友方**，
        /// 所以 `PrimaryTarget` 必然为空 —— 这里补**一次**敌对球查取最近的怪。
        /// <para>**单源复用** `SkillTargetProvider.QuerySphereCharacters`（球查已按旧敌/友口径排掉驯服，
        /// 玩家只在 PvP 时算敌）⇒ 不自造选敌；半径与换位距离同一收口值（`distance`，缺省 12 米）。</para>
        /// <para>排除：玩家（阶段1 不对玩家做本地位移，归 13/14 RPC）、驯服生物、死亡单位。</para>
        /// </summary>
        private static Character QueryNearestHostile(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || ctx.Plan == null) return null;
            float radius = TraversalRules.ResolveMaxDistance(
                ctx.Plan.Delivery != null ? ctx.Plan.Delivery.DashDistance : 0f);
            SkillTargetSelection sphere = SkillTargetProvider.QuerySphereCharacters(caster, caster.transform.position, radius);
            if (sphere == null || sphere.EnemyCharacters == null) return null;
            Vector3 casterPos = caster.transform.position;
            Character best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < sphere.EnemyCharacters.Count; i++)
            {
                Character c = sphere.EnemyCharacters[i];
                if (c == null || c.IsDead() || c is Player || c.IsTamed()) continue;
                float d = HorizontalDistance(casterPos, c.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }
            return best;
        }

        private static bool ExecuteEnemySwap(SkillExecutionContext ctx, Character target)
        {
            Player caster = ctx.Caster;

            SwapTraversalPlan swap = TraversalRules.ComputeSwap(ctx.Plan.Delivery.DashDistance);
            Vector3 casterPos = caster.transform.position;
            Vector3 targetPos = target.transform.position;
            float gap = HorizontalDistance(casterPos, targetPos);
            if (!TraversalRules.CanSwap(gap, swap))
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName,
                    gap <= swap.ContactBufferMeters ? SkillCastFailure.AlreadyThere : SkillCastFailure.OutOfRange,
                    SkillDisplacementRules.FormatMeters(gap) + " / 上限 " + SkillDisplacementRules.FormatMeters(swap.MaxSwapDistanceMeters));
                return true;
            }

            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
            // 双向落点都要能站（任一侧不通就不换，避免换完卡墙里）
            Vector3 toTargetDir = targetPos - casterPos;
            toTargetDir.y = 0f;
            Vector3 toCasterDir = -toTargetDir;
            Vector3 casterDest = ResolveSafeGroundedDestination(caster, casterPos, toTargetDir.normalized, gap, charRadius, charHeight);
            Vector3 targetDest = ResolveSafeGroundedDestination(caster, targetPos, toCasterDir.normalized, gap, charRadius, charHeight);
            float casterReach = HorizontalDistance(casterPos, casterDest);
            float targetReach = HorizontalDistance(targetPos, targetDest);
            if (casterReach < gap * 0.8f || targetReach < gap * 0.8f)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Blocked, null);
                return true;
            }

            // 先动目标：目标不可位移就不动本体（否则本体单边跳进对方位置，变成单向瞬移）
            // refine#7 P0-3：试放抑制态下目标持久位移也抑制——此时不报错，改在目标**原位**结算对靶伤害
            bool targetSuppressed;
            bool targetMoved = MoveTargetSafely(caster, target, targetDest, out targetSuppressed);
            if (!targetMoved && !targetSuppressed)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.NoTarget, "目标不可位移");
                return true;
            }
            Vector3 payloadFrom = targetMoved ? targetPos : target.transform.position;
            Vector3 payloadTo = targetMoved ? targetDest : target.transform.position;

            bool suppressBody = SkillChoreography.SuppressFor(caster);
            if (ForgePreviewRules.ShouldTouchLocalBody(suppressBody))
            {
                SkillSystem.SpawnVfx("fx_backstab", casterPos + Vector3.up * 1f);
                SkillDashSweep.MoveCharacterSafely(caster, casterDest);
                // 联机表现 C · Wave 2（批 E · P2）：对敌换位起点 fx 远端重建
                RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                    SkillFxEventFxKind.FxBackstab, casterPos + Vector3.up * 1f);
            }

            ExecuteCorridorOrEndpointPayloads(ctx, payloadFrom, payloadTo, toCasterDir.normalized, gap, corridorWidth: 2f, staggerEnemies: true);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：换位与 " + target.name + "（" + SkillDisplacementRules.FormatMeters(gap) + "）");
            return true;
        }

        // ---------------- 7b. 援护（C 波 · S5 · C5）：瞬移到所指队友旁 + 两人各一层免伤 ----------------

        /// <summary>
        /// 援护（C5，规格 §5.3-2）：选队友（瞄准点优先、回落最近）→ 落点扫掠 → 位移 → 短无敌 → 跑载荷。
        /// <para>**位移与免疫解耦**（G5）：骑乘/附着/水里/离地/站不住 ⇒ **只跳过位移**，载荷（`hit_immune`）照发 ——
        /// 船上按技能不能被弹进水里。队友那层免疫走载荷执行器里的既有 `DdApplyAllyBuff`（本方法不拉 RPC）。</para>
        /// <para>单人/无合格友军（G2）：不瞬移，只给自己挂免疫 + 一句提示（技能槽不白费，与 W12/W18 惯例一致）。</para>
        /// <para>候选集 = 选区的 `FriendlyCharacters`（`allies_radius` 已按瞄准点距离顺序给出）——
        /// 本方法只排掉“自己”与死者（快照把施法者本人也算友方）。</para>
        /// </summary>
        private static bool ExecuteAllyGuard(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            Vector3 casterPos = caster.transform.position;

            // ① 候选队友（位置表与候选列表一一对应；选点在 Core 纯函数里做）
            var allies = new List<Player>();
            var positions = new List<DdVec3>();
            if (ctx.Selection != null && ctx.Selection.FriendlyCharacters != null)
            {
                for (int i = 0; i < ctx.Selection.FriendlyCharacters.Count; i++)
                {
                    var p = ctx.Selection.FriendlyCharacters[i] as Player;
                    if (p == null || p == caster || p.IsDead()) continue;
                    allies.Add(p);
                    Vector3 ap = p.transform.position;
                    positions.Add(new DdVec3(ap.x, ap.y, ap.z));
                }
            }

            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(ToDdVec3(casterPos), ToDdVec3(ctx.AimPoint), positions);
            AllyGuardMode guardMode = TraversalRules.ResolveAllyGuardMode(plan.Valid);

            bool suppressBody = SkillChoreography.SuppressFor(caster);
            bool bodyMoveAllowed = ForgePreviewRules.ShouldTouchLocalBody(suppressBody);
            // G5 不可瞬移四态：骑乘/附着（Handle 只对 AllyGuard 放行到这里）、游泳中、离地（空中）
            bool canTravel = !caster.IsAttached() && !caster.IsAttachedToShip()
                && !caster.IsSwimming() && caster.IsOnGround();

            Vector3 from = casterPos;
            Vector3 to = casterPos;
            bool travelled = false;
            string notice = "";
            if (guardMode == AllyGuardMode.AllyGuard && bodyMoveAllowed && canTravel)
            {
                Player ally = allies[plan.TargetAllyIndex];
                Vector3 allyPos = ally.transform.position;
                Vector3 dir = new Vector3(plan.OffsetDirection.X, 0f, plan.OffsetDirection.Z);
                // 偏移量从计划反推（单一真源 = Core 的 AllyGuardOffsetMeters；此处禁另写常量数字）
                float offset = HorizontalDistance(allyPos, new Vector3(plan.Destination.X, allyPos.y, plan.Destination.Z));
                float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
                float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
                // 站得住才算数：同对敌 swap 的 0.8× 口径（扫掠被墙挡住 ⇒ 不瞬移，免疫照发）
                Vector3 dest = dir.sqrMagnitude > 1e-6f
                    ? ResolveSafeGroundedDestination(caster, allyPos, dir, offset, charRadius, charHeight)
                    : allyPos;
                float reach = HorizontalDistance(allyPos, dest);
                if (dir.sqrMagnitude > 1e-6f && reach >= offset * 0.8f)
                {
                    // 短无敌（防落地即被围）与「两人各一层免伤」是两件事，不可互相代替
                    SetTravelInvulnerable(caster, 0.3f);
                    SkillSystem.SpawnVfx("fx_backstab", casterPos + Vector3.up * 1f);
                    SkillDashSweep.MoveCharacterSafely(caster, dest);
                    // 联机表现 C · Wave 2（批 E · P2）：援护起点 fx 远端重建
                    RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                        SkillFxEventFxKind.FxBackstab, casterPos + Vector3.up * 1f);
                    to = dest;
                    travelled = true;
                }
                else if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Traversal] 援护落点站不住或两人过近，跳过位移（免疫照发）");
                }
            }

            if (guardMode == AllyGuardMode.SelfOnly)
            {
                notice = ctx.DisplayName + "：附近没有可援护的队友（只给自己免伤）";
            }
            else if (travelled)
            {
                notice = ctx.DisplayName + "：援护 " + allies[plan.TargetAllyIndex].name + "（双方各 1 层免伤）";
            }
            else
            {
                notice = ctx.DisplayName + "：当前状态无法瞬移（免伤照发）";
            }

            // 免疫发放唯一处：数据侧的 apply_buff:stat=hit_immune（radius 覆盖「我 + 贴身队友」）
            Vector3 payloadDir = to - from;
            payloadDir.y = 0f;
            float moved = HorizontalDistance(from, to);
            if (payloadDir.sqrMagnitude < 1e-6f) payloadDir = caster.transform.forward;
            ExecuteCorridorOrEndpointPayloads(ctx, from, to, payloadDir.normalized, moved, corridorWidth: 2f, staggerEnemies: false);
            DouluoPlugin.ShowMsg(notice);
            return true;
        }

        /// <summary>
        /// 目标位移（换位/拉拽共用）。
        /// <para>**试放抑制（refine#7 P0-3 裁决）**：本体/目标的**持久位移**均在抑制态下不执行（过
        /// <see cref="ForgePreviewRules.ShouldTouchLocalBody"/>）；**伤害/踉跄/冲击击飞保留门外**（27h 口径，与 portal 零残留同源）。
        /// 正式施放零变化。</para>
        /// <para>**联机安全（P1-1）**：阶段1 只允许「本地施法者 → 非玩家目标」的本地直写。
        /// 理由：远端实体的 transform 不归本客户端所有，必须走 ZDO RPC + 所有权校验 + 服务器权威落点
        /// （同 <see cref="Approver"/> 审批口的设计意图），这两件事归 13/14 单；本单不写半套 RPC。</para>
        /// <para><paramref name="suppressed"/> 区分「被试放抑制」与「目标本来就不可动」：前者不报错（不扰预览），
        /// 后者由调用方给玩家失败反馈。</para>
        /// </summary>
        private static bool MoveTargetSafely(Player caster, Character target, Vector3 dest, out bool suppressed)
        {
            suppressed = false;
            if (target == null || target.IsDead()) return false;

            // 试放抑制态：不写任何实体的 transform（持久位移一律抑制）
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster)))
            {
                suppressed = true;
                return false;
            }

            if (target is Player)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[Traversal] skip player-target displacement (owned by 13/14 RPC)");
                return false;
            }
            // 守卫偏宽但保守（refine#7 P2-4）：拿不到「本地施法者」语境时宁可不位移。
            // 阶段1 单人/房主下 m_localPlayer 恒存在，此分支基本不可达；服务器权威落点与远端目标写入归 13/14。
            if (Player.m_localPlayer == null)
            {
                return false;
            }
            SkillDashSweep.MoveCharacterSafely(target, dest);
            return true;
        }

        // ---------------- 8. 拉拽击退（M8-08 b 片）：作用于目标，本体不位移 ----------------

        private static bool ExecutePull(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            PullTraversalPlan pull = TraversalRules.ComputePull(
                ctx.Soul.Level, ctx.Soul.RingsAbsorbed, ctx.Plan.Delivery.DashDistance, ctx.Plan.Delivery.Count);

            var targets = new List<Character>();
            Vector3 casterPos = caster.transform.position;
            if (ctx.Selection.EnemyCharacters != null)
            {
                for (int i = 0; i < ctx.Selection.EnemyCharacters.Count && targets.Count < pull.MaxTargets; i++)
                {
                    Character c = ctx.Selection.EnemyCharacters[i];
                    if (c != null && !c.IsDead() && !(c is Player)) targets.Add(c);
                }
            }
            if (targets.Count == 0)
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.NoTarget, null);
                return true;
            }

            float casterRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float pulled = 0f;
            for (int i = 0; i < targets.Count; i++)
            {
                Character t = targets[i];
                Vector3 dir = casterPos - t.transform.position;
                dir.y = 0f;
                float gap = dir.magnitude;
                if (gap < 1e-3f) continue;
                float buffer = casterRadius + Mathf.Clamp(t.GetRadius(), 0.2f, 1.2f) + 0.25f;
                float dist = TraversalRules.PullDistanceForGap(gap, buffer, pull);
                if (dist <= 0.01f) continue;
                bool pullSuppressed;
                bool pullMoved = MoveTargetSafely(caster, t, t.transform.position + dir.normalized * dist, out pullSuppressed);
                // 伤害/踉跄/削韧保留门外（27h）：无论是否真位移都要给到
                ApplyKnockback(t, dir.normalized, 0f, pull.StaggerForce);
                if (pullMoved) pulled += 1f;
            }

            SkillPayloadExecutor.ExecutePayloads(ctx, targets, casterPos, 1f);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：拉拽 " + pulled.ToString("0") + " 个目标（"
                + SkillDisplacementRules.FormatMeters(pull.PullMeters) + "）");
            return true;
        }

        // ---------------- 9. 传送门（M8-08 b 片）：成对实体 + 数量上限 + 存续 + 跨区清理 ----------------

        private static readonly List<DdPortal> s_portals = new List<DdPortal>();
        private static DdPortalManager s_portalManager;
        private static float s_portalUseBlockedUntil;

        private static bool ExecutePortal(SkillExecutionContext ctx)
        {
            Player caster = ctx.Caster;
            PortalTraversalPlan plan = TraversalRules.ComputePortal(
                ctx.Plan.Delivery.Duration, ctx.Plan.Delivery.Count, ctx.Plan.Delivery.Radius);
            // W2b-7/B9：`lifetime=whileChanneling` → 门存续绑引导窗口。
            // 生成瞬间无引导 ⇒ 回落 ResolveLifetime(duration) 旧口径（绝不因为写了 token 就无限存续）。
            bool whileChanneling = SkillProjectileExtras.DeclaresWhileChannelingLifetime(ctx.Plan.Delivery.RawParams)
                                   && SkillProjectiles.IsCharging;

            // 27c-h 试放抑制：预览期间不在世界里留下实体（否则试放会永久污染地图）
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster)))
            {
                DouluoPlugin.ShowMsg(ctx.DisplayName + "：试放不生成传送门");
                return true;
            }

            // 数量上限：腾位先淘汰最早放的那个（成对 = 默认 2，硬上限 4）
            int evict = SkillPortalRules.SelectEviction(CountPortalsOf(caster), plan.MaxPortals, SpawnTimesOf(caster));
            if (evict >= 0) DestroyPortalOf(caster, evict);

            Vector3 pos = caster.transform.position;
            EnsurePortalManager();
            s_portals.Add(CreatePortal(caster, pos, CurrentZoneKey(pos), Time.time, plan, ctx.Element, whileChanneling));

            int count = CountPortalsOf(caster);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：传送门 " + count.ToString("0") + "/" + plan.MaxPortals.ToString("0")
                + (count >= 2 ? "（已成对）" : "（再放一个即可成对）")
                + " · 存续 " + (whileChanneling ? "引导期间" : plan.LifetimeSeconds.ToString("0") + "s"));
            return true;
        }

        private static void EnsurePortalManager()
        {
            if (s_portalManager != null) return;
            var go = new GameObject("dd_portal_manager");
            UnityEngine.Object.DontDestroyOnLoad(go);
            s_portalManager = go.AddComponent<DdPortalManager>();
        }

        private static DdPortal CreatePortal(Player owner, Vector3 pos, string zoneKey, float now, PortalTraversalPlan plan, string element, bool whileChanneling)
        {
            var go = new GameObject("dd_portal");
            go.transform.position = pos;
            Material glow = BuildPortalVisual(go.transform, plan.TriggerRadiusMeters, PortalColor(element));
            SkillSystem.SpawnVfx("vfx_HealthUpgrade", pos + Vector3.up * 0.6f);
            return new DdPortal
            {
                Go = go,
                Pos = pos,
                ZoneKey = zoneKey,
                Owner = owner,
                SpawnAt = now,
                ExpireAt = now + SkillChannelLifetimeRules.BoundSeconds(whileChanneling, 0f, plan.LifetimeSeconds),
                Radius = plan.TriggerRadiusMeters,
                Glow = glow,
                BaseColor = PortalColor(element),
                MaxPortals = plan.MaxPortals,
                WhileChanneling = whileChanneling
            };
        }

        /// <summary>门的本体色：跟本次施法的元素色（取不到就用默认斬击色）。</summary>
        private static Color PortalColor(string element)
        {
            Color c = SkillProjectiles.ElementColor(element);
            if (c.a <= 0f) c.a = 1f;
            return c;
        }

        /// <summary>
        /// P0-3：传送门的**持久可见造型**（此前是空 GameObject，端内完全看不见）。
        /// 取证口径：不用任何未验证的原版 prefab 名（禁猜名），全部走仓内已上线的程序化渲染：
        /// <see cref="ProcAssets.GetOrCreateUnitTorusMesh"/>（共享环网格）+ <see cref="ProcAssets.GetGlowMaterial"/>（加色发光材质，
        /// 与 DdNovaRing / 魂环同一条路径）。造型 = 地面光环（半径 = 触发半径，看得见「能多远进」）+ 3 层悬浮环组成的发光柱。
        /// 返回共享材质，由 <see cref="DestroyPortal"/> 回收（网格是全局缓存，不销毁）。
        /// </summary>
        private static Material BuildPortalVisual(Transform parent, float triggerRadius, Color color)
        {
            float radius = Mathf.Clamp(triggerRadius, 0.8f, 6f);
            Material glow = ProcAssets.GetGlowMaterial(color);
            Mesh torus = ProcAssets.GetOrCreateUnitTorusMesh();

            AddTorus(parent, torus, glow, new Vector3(0f, 0.06f, 0f), new Vector3(radius * 2f, radius * 0.5f, radius * 2f));
            for (int i = 0; i < 3; i++)
            {
                float y = 0.55f + i * 0.55f;
                float s = 0.55f - i * 0.08f;
                AddTorus(parent, torus, glow, new Vector3(0f, y, 0f), new Vector3(s * 2f, s, s * 2f));
            }
            return glow;
        }

        private static void AddTorus(Transform parent, Mesh torus, Material glow, Vector3 localPos, Vector3 scale)
        {
            var go = new GameObject("dd_portal_ring");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = torus;
            var mr = go.AddComponent<MeshRenderer>();
            if (glow != null) mr.sharedMaterial = glow;
        }

        private static int CountPortalsOf(Player owner)
        {
            int n = 0;
            for (int i = 0; i < s_portals.Count; i++)
            {
                DdPortal p = s_portals[i];
                if (p != null && p.Owner == owner) n++;
            }
            return n;
        }

        private static List<float> SpawnTimesOf(Player owner)
        {
            var list = new List<float>();
            for (int i = 0; i < s_portals.Count; i++)
            {
                DdPortal p = s_portals[i];
                if (p != null && p.Owner == owner) list.Add(p.SpawnAt);
            }
            return list;
        }

        private static void DestroyPortalOf(Player owner, int indexWithinOwner)
        {
            int seen = 0;
            for (int i = 0; i < s_portals.Count; i++)
            {
                DdPortal p = s_portals[i];
                if (p == null || p.Owner != owner) continue;
                if (seen == indexWithinOwner)
                {
                    DestroyPortal(p);
                    s_portals.RemoveAt(i);
                    return;
                }
                seen++;
            }
        }

        /// <summary>销毁一个门：物体 + 本体发光材质一并回收（环网格是全局缓存，不销毁）。</summary>
        private static void DestroyPortal(DdPortal p)
        {
            if (p == null) return;
            if (p.Go != null) UnityEngine.Object.Destroy(p.Go);
            p.Go = null;
            if (p.Glow != null)
            {
                UnityEngine.Object.Destroy(p.Glow);
                p.Glow = null;
            }
        }

        /// <summary>清掉所有传送门（换世界/退出/试放结束调用）。</summary>
        public static void ClearPortals()
        {
            for (int i = 0; i < s_portals.Count; i++) DestroyPortal(s_portals[i]);
            s_portals.Clear();
            s_portalUseBlockedUntil = 0f;
            if (s_portalManager != null && s_portalManager.gameObject != null)
            {
                UnityEngine.Object.Destroy(s_portalManager.gameObject);
            }
            s_portalManager = null;
        }

        private static string CurrentZoneKey(Vector3 pos)
        {
            try
            {
                if (ZoneSystem.instance == null) return "";
                Vector2s zone = ZoneSystem.GetZone(pos);
                return zone.x + "," + zone.y;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Portal] zone lookup failed: " + e.Message);
                return "";
            }
        }

        // ---------------- M8-08 位移距离语义(G15) / 传送效果块(G3 自身变体) / 已探索校验(G2) ----------------

        /// <summary>
        /// 位移落点审批口（可注入校验）：阶段1 单人/房主不注入 = 全部放行；
        /// 13/14 单接服务器权威时注入本接口即可，消费端无需再改。
        /// 返回 false 时一律走统一失败反馈拒绝本次位移，绝不静默落地。
        /// </summary>
        public interface IDisplacementApprover
        {
            bool Approve(Player caster, Vector3 from, Vector3 to, out string rejectReason);
        }

        /// <summary>当前落点审批器（null = 阶段1 单人/房主放行）。</summary>
        public static IDisplacementApprover Approver;

        private static MethodInfo s_minimapIsExplored;

        /// <summary>
        /// 已探索判定（G2，D8 = **施法者探索为准**）：读本地 Minimap 的探索数据。
        /// 原版取证（dd-reflect dump assembly_valheim.dll，Valheim 1.0.21）：
        /// `Minimap.IsExplored(UnityEngine.Vector3): Boolean` 与 `Minimap.m_explored: BitArray` 均为 **private**，
        /// 公开可达的只有 `Minimap.instance`（属性 get_instance: Public），故只能经 AccessTools 反射调用。
        /// 取不到实例/方法时返回 false（不可知），消费端据此放行而不是拿不可知数据当拒绝依据。
        /// </summary>
        public static bool TryIsAreaExplored(Vector3 pos, out bool explored)
        {
            explored = false;
            try
            {
                if (s_minimapIsExplored == null)
                {
                    s_minimapIsExplored = AccessTools.Method(typeof(Minimap), "IsExplored", new Type[] { typeof(Vector3) });
                }
                Minimap map = Minimap.instance;
                if (map == null || s_minimapIsExplored == null) return false;
                object raw = s_minimapIsExplored.Invoke(map, new object[] { pos });
                if (!(raw is bool)) return false;
                explored = (bool)raw;
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] Minimap.IsExplored failed: " + e.Message);
                }
                return false;
            }
        }

        /// <summary>
        /// `dash_move` 位移消费入口（M8-08）：把 `distance_mode`（G15）与 `destination_mode`（G3 自身变体）
        /// 接进位移计算。**缺省（两个键都不写）⇒ 透传 <see cref="SkillDashSweep.Execute"/>**——
        /// 两条路线的距离都收口在同一个 <see cref="EffectiveDashDistance"/>（2026-12-07 环系数波：它原先漏接缩放，
        /// 是 `dash_move` 距离唯一「乘了系数却没生效」的口子；第二轮已补）。
        /// 返回 true 表示已经交给本入口处理（含「被拒绝 + 统一失败反馈」），调用方不必再走旧路径。
        /// </summary>
        public static bool ExecuteDashMove(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Plan == null) return false;

            SkillDisplacementSpec spec;
            string paramError;
            if (!SkillDisplacementRules.TryResolve(ctx.Plan.Delivery.RawParams, out spec, out paramError))
            {
                SkillCastFailureFeedback.ReportInvalidParam(ctx.DisplayName, paramError);
                return true;
            }

            // 缺省 = 旧行为：一行不改地透传给原位移实现（fixed/to_target 两个键都没写）
            if (spec.IsDefault)
            {
                SkillDashSweep.Execute(ctx);
                return true;
            }

            bool landed;
            return ExecuteResolvedDashMove(ctx, spec,
                EffectiveDashDistance(ctx), true, out landed);
        }

        /// <summary>
        /// 已解出规格的位移主体（m14-s06-queen 从 <see cref="ExecuteDashMove"/> 原样拆出，**行为逐字节不变**）：
        /// 距离预算与「要不要结算载荷」由调用方给定，因此两个入口（CSV 魂技 / 真身机制位）共用同一套落点解算、
        /// 已探索门、安全走廊、摔伤基准搬迁、回显与拒绝上报 —— 禁在机制侧另写一份位移链（尘裁决「复用不重写」）。
        /// <para>
        /// <paramref name="configuredMax"/>：普通路径 = `distance` 参数的 1..40m 收口；地图选点 = 不限距离；
        /// 机制位（闪烁）= <see cref="QueenSkillRules.BlinkMaxDistanceMeters"/>（**预算只有一份**）。
        /// </para>
        /// <para>
        /// <paramref name="settlePayloads"/>：true = 照旧把计划载荷沿落点/走廊结算（CSV 魂技路径）；
        /// false = 纯位移不结算载荷（闪烁没有 CSV 计划，也没有伤害语义）。
        /// </para>
        /// <param name="landed">本体是否真的落到了落点（false = 被拒/原地/试放抑制）；CSV 路径不看这个值。</param>
        private static bool ExecuteResolvedDashMove(SkillExecutionContext ctx, SkillDisplacementSpec spec,
            float configuredMax, bool settlePayloads, out bool landed)
        {
            landed = false;
            Player caster = ctx.Caster;
            if (caster.IsDead())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable, null);
                return true;
            }
            // 骑乘/附着不放行本体位移（与 special_traversal 同一口径）
            if (caster.IsAttached() || caster.IsAttachedToShip())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Attached, null);
                return true;
            }

            Vector3 startPos = caster.transform.position;
            Vector3 dir;
            if (ctx.Plan != null)
            {
                dir = SkillDashSweep.ResolveDashDir(ctx);
            }
            else
            {
                // 机制位（无 CSV 计划）：方向 = 自身 → 瞄准点（水平化，复用全仓水平朝向单源
                // DdHorizontalAim.Flatten —— 与吐息冰雾/克隆体口部近似点同一份实现，禁第三份内联）。
                // ResolveDashDir 要读 ctx.Plan.Targeting，Plan=null 时会 NPE；传送分支其实不用 dir，
                // 但普通位移分支与载荷结算都要它 ⇒ 这里给同一口径的水平向。
                dir = DdHorizontalAim.Flatten(ctx.AimPoint - startPos, caster.transform.forward);
            }
            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);

            // m8-s07-meteor 片 3：`to_marked_point` 而施放时没落点 ⇒ **硬拒**（片 2 的「回退 40m 瞄准点」已删）。
            // 退费口径：拒绝时整发作废 ⇒ 退魂力、不进冷却（CastSkill 按 ctx.RefundOnReject 处理）。
            if (SkillDisplacementRules.ShouldRejectMissingMarkedPoint(ctx.MapPoint.HasValue, spec.DestinationMode))
            {
                RejectMarkedPointCast(ctx, spec, SkillCastFailure.NoMapPoint, null);
                return true;
            }

            // m8-s07-meteor 片 2：地图选点传送（`destination_mode=to_marked_point` 且施放时确有选点）。
            // 判据单源在 Core：只有这条路径不限距离（片 9 起）+ 跳过 0.5m 步进走廊；
            // 其余传送（瞄准点 / 起点 / 施法者）继续吃 `distance` 的 40m 收口。
            bool markedPointTeleport = SkillDisplacementRules.IsMarkedPointTeleport(
                ctx.MapPoint.HasValue, spec.DestinationMode);
            float travelCap = SkillDisplacementRules.ResolveTeleportMaxDistance(configuredMax, markedPointTeleport);

            Vector3 finalPos;
            float moved;
            Character collided;
            bool useDistantTeleport;
            if (!ResolveDisplacementTarget(ctx, spec, startPos, dir, travelCap, charRadius, charHeight,
                    markedPointTeleport,
                    out finalPos, out moved, out collided, out useDistantTeleport))
            {
                return true; // 已在内部给出统一失败反馈
            }

            if (!ApproveDisplacement(caster, startPos, finalPos, ctx.DisplayName)) return true;

            // 27c/27h 试放抑制口径：本体位移与本体特效受抑制，对靶结算保留
            bool suppressBody = SkillChoreography.SuppressFor(caster);
            bool movedBody = ForgePreviewRules.ShouldTouchLocalBody(suppressBody);

            // m8-s07-meteor 片 3：地图选点传送的**本体执行权交给陨石演出控制器**（玩家升空 → 2.8s 俯冲 →
            // 落地帧延时播爆炸 + 结算载荷）。控制器起不来（已有一发在演 / 玩家刚死）⇒ 退回旧直写路径，
            // 绝不让玩法卡死。非地图选点路径逐字节零变化（下面的旧代码一行未改）。
            bool handedToMeteor = markedPointTeleport && movedBody && spec.Teleports
                && SkillDisplacementRules.UsesMeteorDescent(spec.DestinationMode)
                && MeteorDescentRuntime.TryBegin(ctx, startPos, finalPos, useDistantTeleport, moved > 0f ? moved : 0f);
            if (handedToMeteor)
            {
                // 消费点：一发只吃一次，发起即清（不再等落地——演出期间玩家已经「花掉」了这个落点，
                // 中途失败也不退点，否则能反复砸同一块地刷伤害）。
                MapPointPickRuntime.TryConsumeOnCast();
                SkillTargetProvider.SetMapPoint(null);
                DouluoPlugin.ShowMsg(SkillDisplacementRules.ComposeTravelEcho(ctx.DisplayName, true, moved));
                return true;
            }

            // 远程落点（区块未就绪）而演出控制器没接下来：**没有别的加载途径**，直写 MoveCharacterSafely
            // 就是把玩家扔进未加载区块（掉虚空）。所以这里一律拒绝，绝不落到下面的兜底直写。
            if (markedPointTeleport && useDistantTeleport)
            {
                if (!ctx.RefundOnReject)
                {
                    RejectMarkedPointCast(ctx, spec, SkillCastFailure.TargetAreaNotReady, null);
                }
                return true;
            }
            if (ctx.RefundOnReject) return true; // 已标记退费（演出起不来等），不再兜底直写

            if (movedBody)
            {
                landed = true;
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 1f);
                SkillDashSweep.MoveCharacterSafely(caster, finalPos);
                // m8-s07-meteor 片 2.1 / 红队 S1：**传送必须把摔伤基准一起搬过去**。
                // MoveCharacterSafely 只写 transform，不碰 m_maxAirAltitude；不钉就会拿旧高度结算——
                // 下坡传送（地图选点动辄几百米落差）当场满摔伤，而 S07 的滑翔减免已随片 1 整条移除。
                // 原版 Player.UpdateTeleport（反编译 Player.cs:5972）落地首行就是这条；实现单源见
                // CharacterAirAltitude（飞行降落缓冲写同一个字段）。
                if (spec.Teleports) CharacterAirAltitude.PinToCurrentHeight(caster);
                SkillSystem.SpawnVfx("fx_crit", finalPos + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 D）：传送/位移首尾一包
                RemoteCastFxRuntime.SendDashTrail(ctx.Caster, FxSkillId(ctx),
                    startPos + Vector3.up * 1f, finalPos + Vector3.up * 0.9f);
            }

            if (settlePayloads)
            {
                // 传送只结算落点（不沿路扫走廊）；带距离语义的位移按实际移动量结算
                SkillDashSweep.ApplyDashPayloads(ctx, startPos, finalPos, dir, spec.Teleports ? 0f : moved, collided);
            }

            // m8-s07-meteor 片 2 消费点（片 2.1 / 红队 B6 挪到**载荷结算之后**）：地图选点只用一次，
            // 本体真的落到落点且载荷已结算 → 解武装 + 清点；没落地（失败分支早退）或载荷抛异常都不会提前清掉。
            // 试放抑制态（movedBody=false）不消费，与「试放不花钱」同一口径。
            if (movedBody && markedPointTeleport)
            {
                MapPointPickRuntime.TryConsumeOnCast();
                SkillTargetProvider.SetMapPoint(null);
            }

            // refine#9：回显单源（Core）；片 3 起不再有「标记点未设，已按瞄准点结算」句末后缀（回退路径已删）
            DouluoPlugin.ShowMsg(SkillDisplacementRules.ComposeTravelEcho(
                ctx.DisplayName, spec.Teleports, moved));
            return true;
        }

        /// <summary>
        /// 真身槽 3「闪烁」的施放入口（m14-s06-queen）。
        /// <para>
        /// <b>复用而非重写（尘裁决）</b>：这里**不写任何位移数学**——目的地语义取
        /// <see cref="SkillDisplacementRules.MechanicAimPointTeleportSpec"/>（`to_aim_point` 传送），
        /// 落点解算/已探索门/防卡墙走廊/摔伤基准搬迁全部走 <see cref="ExecuteResolvedDashMove"/>（= CSV 魂技那条链的同一个内核），
        /// 距离预算取 <see cref="QueenSkillRules.BlinkMaxDistanceMeters"/>。本方法只补两件真身特有的事：
        /// ① 没有 CSV 行 ⇒ 自己拼一个最小上下文（Plan=null、空选区、瞄准点 = 准星落点）；
        /// ② 两端各补一团**原版传送演出**（范式 C 直放 `SeekerQueen_projectile_teleport` 的血雾 PS 群）。
        /// </para>
        /// <para>
        /// <b>为什么不直放原版 <c>TeleportAbility</c></b>：反编译 `TeleportAbility.cs:13-49` 实证它是**锚点式**——
        /// `FindGameObjectsWithTag(m_targetTag)` 取场景里 tag = SeekerQueenTeleportTarget 的物件、
        /// 200m 内随机选一个、把 owner 直接挪到锚点地面。我们的世界（测试世界 123123 / 任何非蜂后竞技场）
        /// **没有这种锚点**，直放就是空操作加自毁（原版还会打一句 `No valid telport target in range`）。
        /// 所以只借它的视觉效果，移动走我们自己的位移链。
        /// </para>
        /// 返回 true = 本体真的位移了（调用方据此报 Done/记 CD）；被拒/原地时内部已给统一失败反馈，返回 false。
        /// </summary>
        public static bool TryCastMechanicBlink(Player caster, SoulState soul, string displayName)
        {
            if (caster == null || soul == null)
            {
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return false;
            }

            Vector3 startPos = caster.transform.position;
            Vector3 aim = SkillProjectiles.AimPoint(caster);
            var ctx = new SkillExecutionContext
            {
                Caster = caster,
                Soul = soul,
                Plan = null,                       // 真身怪物技不落 CSV：纯位移零载荷（settlePayloads=false）
                Selection = new SkillTargetSelection(null, null, null, false, Vector3.zero, 0f, aim),
                Origin = startPos,
                Forward = caster.transform.forward,
                AimPoint = aim,
                MapPoint = null,                   // to_aim_point 不吃地图点
                DisplayName = displayName ?? "",
                EffectiveSlot = 3
            };

            bool landed;
            ExecuteResolvedDashMove(ctx, SkillDisplacementRules.MechanicAimPointTeleportSpec,
                QueenSkillRules.BlinkMaxDistanceMeters, false, out landed);
            if (!landed) return false;

            // 原版传送演出：起点一团（消失）+ 落点一团（现身）。两团都是**事后补**——位移已发生，
            // 视觉不存在“先看到雾再瞬移”的时序问题（原版也是瞬时的，只有锚点处才自毁出雾）。
            QueenSkillFx.SpawnTeleportBurst(startPos);
            QueenSkillFx.SpawnTeleportBurst(caster.transform.position);
            return true;
        }

        /// <summary>
        /// 真身槽 3「陨石天降」的施放入口（m8-s07-meteor 片 4）。与普通魂技的地图选点传送（<see cref="ExecuteDashMove"/>）
        /// **共用同一条落点校验与演出链**：这里只补上「没有 CSV 行」的那一段——
        /// 一份 Core 单源的合成位移规格（<see cref="SkillDisplacementRules.MechanicMarkedPointTeleportSpec"/>）
        /// 与一个带借用计划的施放上下文（真身怪物技不落 CSV，落地 AoE 靠借用的 enemy_circle_point 行）。
        /// 返回 true = 演出控制器已接管（调用方**不得**再自己位移/结算载荷）。
        /// 失败时按 Core 的原因码给玩家反馈（与普通魂技同文案），并置退费标记（真身怪物技本就不扣魂力，标记无副作用）。
        /// </summary>
        public static bool TryCastMeteorDescent(
            Player caster, SoulState soul, SkillPrimitivePlan landingPlan, string displayName)
        {
            // 片 6.3：这三条静默 return 都补上人话原因（理论路径，但「理论」恰恰是最难诊断的那种）。
            if (caster == null || landingPlan == null)
            {
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.DataMissing, "陨石天降的落地载体计划缺失");
                return false;
            }
            if (soul == null)
            {
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.CasterUnavailable, "魂力状态不可用");
                return false;
            }
            // 落点：调用方（BossMechanicRuntime.DispatchMeteorDescent）已按 Core 判据确认「有落点」
            // 且「地图已关」，这里再读一次快照（判据→执行之间不额外持有副本，避免两处各存一份）。
            Vector3? marked = SkillTargetProvider.MapPoint;
            if (!marked.HasValue)
            {
                // 判据→执行之间落点被清（例如上一发刚被消费、或被 6.2 的清点分流清掉）：必须说清下一步做什么。
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.NoMapPoint, null);
                return false;
            }

            SkillDisplacementSpec spec = SkillDisplacementRules.MechanicMarkedPointTeleportSpec;
            Vector3 startPos = caster.transform.position;
            Vector3 dest = marked.Value;

            var ctx = new SkillExecutionContext
            {
                Caster = caster,
                Soul = soul,
                Plan = landingPlan,
                Origin = startPos,
                Forward = caster.transform.forward,
                AimPoint = dest,
                MapPoint = marked,
                DisplayName = displayName ?? "",
                EffectiveSlot = 3
            };

            if (caster.IsDead())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable, null);
                return false;
            }
            // 骑乘/附着不放行本体位移（与 ExecuteDashMove 同一口径）
            if (caster.IsAttached() || caster.IsAttachedToShip())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Attached, null);
                return false;
            }

            float rawWanted = HorizontalDistance(startPos, dest);
            if (rawWanted < SkillDisplacementRules.MinTravelDistanceMeters)
            {
                RejectMarkedPointCast(ctx, spec, SkillCastFailure.AlreadyThere, null);
                return false;
            }

            Vector3 landing;
            bool useDistantTeleport;
            if (!TryApproveMarkedPointLanding(ctx, spec, startPos, dest, rawWanted,
                    out landing, out useDistantTeleport)) return false;

            if (!ApproveDisplacement(caster, startPos, landing, ctx.DisplayName)) return false;

            if (!MeteorDescentRuntime.TryBegin(ctx, startPos, landing, useDistantTeleport,
                    HorizontalDistance(startPos, landing), MeteorDescentRules.MechanicAuditSkillId))
            {
                // 控制器没接下来（已有一发在演 / 刚死 / 原版传送冷却中）—— TryBegin 内部已按原因上报。
                // 远程落点没有别的区块加载途径，一律不发（与 ExecuteDashMove 同一口径）。
                return false;
            }

            // 消费点：与普通魂技链同口径（发起即清——演出期间玩家已经花掉这个落点）。
            MapPointPickRuntime.TryConsumeOnCast();
            SkillTargetProvider.SetMapPoint(null);
            DouluoPlugin.ShowMsg(SkillDisplacementRules.ComposeTravelEcho(
                ctx.DisplayName, true, HorizontalDistance(startPos, landing)));
            return true;
        }

        /// <summary>
        /// 地图选点路径的拒绝上报 + 退费标记（片 3）。
        /// **两件事必须一起做**：只上报不标记 ⇒ 玩家白付魂力还进冷却；只标记不上报 ⇒ 退了钱却不知道为何没飞。
        /// 退费判据仍在 Core（<see cref="SkillDisplacementRules.ShouldRefundOnMarkedPointReject"/>），
        /// 宿主只负责把结果落到 ctx 上。
        /// </summary>
        private static void RejectMarkedPointCast(
            SkillExecutionContext ctx, SkillDisplacementSpec spec, SkillCastFailure reason, string detail)
        {
            // 片 8（落点拒绝提示合并）：**一次拒绝只说一条话**。
            // 为什么：Report 的原因与清点提示都走 MessageHud 同一个队列，两条连发时**后一条挤掉前一条**
            // （仓库已知坑「MessageHud 队列连发需等排空」）⇒ 端内实测玩家只看到「落点不可用，已清除」，
            // 永远读不到「那里还没探索过 / 你人在室内」。清点判据在这里先算一次，只为把「已清除」并进同一条文案；
            // 真正的清点**动作**仍在 Report 之后（顺序：先告诉玩家原因，再清点）。
            bool clearsPoint = ctx.MapPoint.HasValue
                && SkillDisplacementRules.IsMarkedPointTeleport(ctx.MapPoint.HasValue, spec.DestinationMode)
                && SkillDisplacementRules.ShouldClearMarkedPointOnReject(reason);

            // 片 10（节流不得吞掉原因）：整条落点拒绝路径**永远不节流**（`bypassThrottle: true`）。
            // 为什么：Report 自带 0.6s 同原因节流，玩家快速重试时第二次会被吞掉 ⇒ 片 8 只能补一句旧清点句兜底，
            // 于是端内又看到「落点不可用，已清除」而不带任何原因。清点是一个**玩家看不见的状态变更**（点被清掉），
            // 这类变更必须每次告知；而这条路径每次拒绝都对应一次明确的按键（真身机制位不经 `SkillSystem.Cast`
            // 的 1s 重按守卫 ⇒ 确实能撞进 0.6s 窗口），单发提示不会刷屏。
            // 注意：这里**不再**拓 `reported` 标志与兜底句——节流已经不是问题，留着它就是第二处文案源。
            SkillCastFailureFeedback.Report(
                ctx.DisplayName, reason, detail,
                clearsPoint
                    ? SkillDisplacementRules.ComposeMarkedPointRejectNotice(ctx.DisplayName, reason, detail)
                    : null,
                bypassThrottle: true);

            if (!SkillDisplacementRules.ShouldRefundOnMarkedPointReject(spec.DestinationMode)) return;
            ctx.RefundOnReject = true;
            ctx.RejectReason = reason;
            // 片 3.1（红队 A-3 / A-7）：拒绝记忆 + 1s 重按守卫（退费不进 CD ⇒ 必须挡住零成本连按刷终结/音效）。
            // 同一处收口：探针的 `reject=` 也读这份记忆，RejectReason 不再是死字段。
            SkillCastFailureFeedback.NoteMarkedPointReject(reason);

            // 片 6.2（端内 bug「失败一次之后一直失败」的根因修复）：
            // 失败一律保留点是错的 —— 永久性失败（太近/太远/未探索/室内/被占/水下）保留的就是那个永远不可能成功的点，
            // 玩家再按技能键只会拿同一个坏点重试，且没有任何换点/取消入口（武装 toggle 只对「无点」态生效），
            // 只能退出世界/重进游戏（那是 ResetOnExitWorld 里唯一清点的地方）。分类单源在 Core。
            // 只清「这一次真的用了地图选点」的落点：别的技能（瞄准点位移等）失败不该顺手清掉玩家精心选的落点。
            // 片 10：旧的兜底句（`if (!reported) ShowMsg(MarkedPointClearedNotice)`，那时只能弹出没原因的
            // 「落点不可用，已清除」）已删——节流不再吞合并句 ⇒ 整条拒绝路径只此一处提示（在 Report 里）。
            if (clearsPoint) ClearRejectedMarkedPoint(reason);
        }

        /// <summary>
        /// 清掉不可用的落点（片 6.2）：清点 + 解武装 + 「下一步该干什么」。
        /// 试放抑制态也清：试放里拿到的坏点同样没法用，留着它只会把下一次真施放也带坏。
        ///
        /// <para><b>片 8 起本方法不再弹提示</b>：「清点」语义已由调用方并进失败原因那一条（
        /// <see cref="SkillDisplacementRules.ComposeMarkedPointRejectNotice"/>）；在这里再弹一条
        /// 会把原因挤掉。本方法只做动作 + 计数（探针 <c>pointsCleared=</c>）。</para>
        /// </summary>
        private static void ClearRejectedMarkedPoint(SkillCastFailure reason)
        {
            SkillTargetProvider.SetMapPoint(null);
            MapPointPickRuntime.Disarm();
            SkillCastFailureFeedback.NoteMarkedPointCleared();
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[MarkedPoint] 落点不可用（" + reason + "），已自动清除");
            }
        }

        /// <summary>
        /// 解算落点：传送走 destination_mode，普通位移走 distance_mode 解出的距离。
        /// <paramref name="configuredMax"/> = 本次的距离预算（已过
        /// <see cref="SkillDisplacementRules.ResolveTeleportMaxDistance"/>：普通路径是 `distance` 的 1..40m 收口，
        /// 地图选点传送是 <see cref="SkillDisplacementRules.UnboundedDistanceMeters"/> = 不限距离）。
        /// <paramref name="markedPointTeleport"/> = 本次是否地图选点传送（由调用方用 Core 判据算一次传进来，
        /// 禁在本方法里再判一次）。
        /// 返回 false ⇒ 已在内部上报统一失败反馈（调用方直接返回 true，不再落地）。
        /// </summary>
        private static bool ResolveDisplacementTarget(
            SkillExecutionContext ctx, SkillDisplacementSpec spec, Vector3 startPos, Vector3 dir,
            float configuredMax, float charRadius, float charHeight, bool markedPointTeleport,
            out Vector3 finalPos, out float moved, out Character collided, out bool useDistantTeleport)
        {
            finalPos = startPos;
            moved = 0f;
            collided = null;
            useDistantTeleport = false;
            Player caster = ctx.Caster;

            if (spec.Teleports)
            {
                Vector3 dest = ResolveTeleportDestination(ctx, spec, startPos, configuredMax,
                    out float rawWanted);
                Vector3 flat = dest - startPos;
                flat.y = 0f;
                float wanted = flat.magnitude;
                if (wanted < SkillDisplacementRules.MinTravelDistanceMeters)
                {
                    RejectMarkedPointCast(ctx, spec, SkillCastFailure.AlreadyThere, null);
                    return false;
                }

                Vector3 safe;
                if (markedPointTeleport)
                {
                    // m8-s07-meteor 片 2：地图选点 = 远程落点 ⇒ **不逐米扫走廊**（途中几百米没有语义，
                    // 且未加载区域的射线结果不可信），改为落点整体校验（判据全在 Core 纯函数，
                    // 本方法只反射取数 —— 片 2.1 / 红队 A4：宿主层变异原本零保护）。
                    // 片 3：区块未就绪不再一律拒——允许远程时 verdict.UseDistantTeleport 置真，
                    // 执行改走原版 Player.TeleportTo(distant)，并把净空门（胶囊）也并进同一趟。
                    if (!TryApproveMarkedPointLanding(ctx, spec, startPos, dest, rawWanted,
                            out safe, out useDistantTeleport)) return false;
                }
                else
                {
                    // G2 已探索校验（D8：施法者 Minimap 为准；判不了就放行）——仅旧路径，位置与文案逐字节不变
                    bool explored;
                    bool known = TryIsAreaExplored(dest, out explored);
                    if (SkillDisplacementRules.ShouldRejectUnexplored(true, known, explored))
                    {
                        RejectMarkedPointCast(ctx, spec, SkillCastFailure.Unexplored, null);
                        return false;
                    }
                    // 落点吸附 + 防闪进石头：复用 0.5m 步进探针（中途被墙挡住就停在墙前）
                    safe = ResolveSafeGroundedDestination(caster, startPos, flat.normalized, wanted, charRadius, charHeight);
                }
                moved = HorizontalDistance(startPos, safe);
                if (moved < SkillDisplacementRules.MinTravelDistanceMeters)
                {
                    RejectMarkedPointCast(ctx, spec, SkillCastFailure.Blocked, null);
                    return false;
                }
                finalPos = safe;
                return true;
            }

            // 普通位移：distance_mode 三态解出本次距离（fixed=旧行为 / aim_point=鼠标所指且 max 截断 / to_target=到目标身前）
            float aimDistance = HorizontalDistance(startPos, ctx.AimPoint);
            Character primary = PrimaryTarget(ctx);
            float targetDistance = primary != null ? HorizontalDistance(startPos, primary.transform.position) : -1f;
            float contact = charRadius + (primary != null ? Mathf.Clamp(primary.GetRadius(), 0.2f, 1.2f) : 0f)
                            + SkillDisplacementRules.TargetContactBufferMeters;
            float travel = SkillDisplacementRules.ResolveTravelDistance(
                spec.DistanceMode, configuredMax, aimDistance, targetDistance, contact);

            if (travel <= 0f)
            {
                SkillCastFailure reason = (spec.DistanceMode == SkillDistanceMode.ToTarget && primary == null)
                    ? SkillCastFailure.NoTarget
                    : SkillCastFailure.AlreadyThere;
                RejectMarkedPointCast(ctx, spec, reason, null);
                return false;
            }

            Vector3 cur = startPos;
            int steps = SkillDashPhysicsRules.ComputeStepCount(travel);
            float stepSize = travel / Mathf.Max(1, steps);
            for (int i = 0; i < steps; i++)
            {
                SkillDashSweep.StepOutcome step = SkillDashSweep.TryAdvanceStep(caster, cur, dir, stepSize);
                cur = step.EndPosition;
                moved += step.MovedDistance;
                if (step.HitCharacter != null) collided = step.HitCharacter;
                if (step.Blocked) break;
            }

            if (moved < SkillDisplacementRules.MinTravelDistanceMeters)
            {
                RejectMarkedPointCast(ctx, spec, SkillCastFailure.Blocked, null);
                return false;
            }
            finalPos = cur;
            return true;
        }

        /// <summary>
        /// m8-s07-meteor 片 2/2.1/3：地图选点**落点校验 + 净空门**（替代 0.5m 步进走廊扫掠）。
        /// 本方法只做三件事：<b>反射取数 → 调 Core 纯函数 → 按结果上报</b>（红队 A4：判定本身一律在
        /// <see cref="SkillDisplacementRules.JudgeMarkedPointLanding"/> 与
        /// <see cref="MeteorDescentRules.ResolveClearanceAction"/>，禁在宿主再写一份 if 链）。
        ///
        /// 取数面（全部是原版现成 API）：
        /// <list type="bullet">
        /// <item>施法者室内：<c>Character.InInterior(startPos)</c>——地图点自带 y=0，室内必跳域（片 2.1 / 红队 S2）；</item>
        /// <item>已探索：<see cref="TryIsAreaExplored"/>（Minimap 反射，判不了就放行）；</item>
        /// <item>区块就绪：<c>ZNetScene.IsAreaReady(dest)</c>（原版 `Player.UpdateTeleport` 等区块用的就是它）；</item>
        /// <item>地面高三档回落（片 3 新增后两档）：<c>ZoneSystem.GetSolidHeight</c>（区块已加载时的物理实测）
        ///   → <c>Heightmap.GetHeight</c>（有高度图但无碰撞体的空地）→ <c>WorldGenerator.GetHeight</c>（区块未加载时
        ///   的世界噪声高度，最粗但永远可算）。**为什么必须三档**：区块未就绪时物理射线一定打不到东西，
        ///   只靠 GetSolidHeight 会让「远程传送」刚放行就被 NoGround 全挡回去（两门互相抵消）。
        ///   粗估值只用于「水面/净空判定 + 演出落点」。**现实口径（片 3.1 / 红队 S-2 纠偏）**：落地 y 的校正
        ///   不靠原版 —— <c>Player.UpdateTeleport</c> 虽然会调 <c>FindFloor</c>，但它把 height 结果**直接丢弃**
        ///   （反编译 `Player.cs:5955-6003`：只拿它判「能不能落定」）；真正的复核在陨石演出控制器落地帧
        ///   （<c>DdMeteorDescentController.LandingStep</c> 用 <c>ZoneSystem.GetSolidHeight</c> 再取一次）。</item>
        /// <item>水面高：<see cref="ResolveWaterSurface"/>（与走廊扫掠同一取水函数）。</item>
        /// <item>胶囊净空（片 3 带债④）：<c>Physics.CheckCapsule</c>（照走廊扫掠的 layer/probe 参数），
        ///   挡了就抬 <see cref="MeteorDescentRules.MarkedPointLandingClearanceLiftMeters"/> 米再查一次，仍挡就拒。</item>
        /// </list>
        /// 返回 false ⇒ 已按 Core 给的失败原因上报并标记退费（落点保留可重试）。
        /// <paramref name="useDistantTeleport"/> = 必须走原版 <c>Player.TeleportTo(distant:true)</c>（区块未就绪）。
        /// </summary>
        private static bool TryApproveMarkedPointLanding(
            SkillExecutionContext ctx, SkillDisplacementSpec spec, Vector3 startPos, Vector3 dest,
            float rawDistanceMeters, out Vector3 safe, out bool useDistantTeleport)
        {
            safe = dest;
            useDistantTeleport = false;

            bool minimapKnown = TryIsAreaExplored(dest, out bool explored);
            bool areaReady = ZNetScene.instance != null && ZNetScene.instance.IsAreaReady(dest);
            // 远程传送权限：只有 owner 才有权调 Player.TeleportTo（非 owner 会被原版转成 RPC 且本地无效）。
            // 客户端单机/客机本身就是自己角色的 owner，所以这条门上正常为真；专用服务器/旁观态为假 ⇒ 退回旧拒绝。
            Player caster = ctx.Caster;
            bool distantAllowed = caster != null && caster.IsOwner();
            float groundY = 0f;
            bool hasGround = TryResolveLandingGroundHeight(dest, areaReady, out groundY);
            // 水面闸只在拿到地面高时才有意义；取不到就传哨兵，让 Core 判据按「没水」处理（不拿不可知数据当拒绝依据）。
            float waterLevel = hasGround
                ? ResolveWaterSurface(new Vector3(dest.x, groundY, dest.z))
                : SkillDashPhysicsRules.NoWaterLevel;

            MarkedPointLandingVerdict verdict = SkillDisplacementRules.JudgeMarkedPointLanding(
                ctx.MapPoint.HasValue, spec.DestinationMode, rawDistanceMeters,
                Character.InInterior(startPos), minimapKnown, explored, areaReady, distantAllowed,
                hasGround, groundY, waterLevel);

            if (!verdict.Allowed)
            {
                RejectMarkedPointCast(ctx, spec,
                    SkillDisplacementRules.FailureFor(verdict.Rejection),
                    SkillDisplacementRules.DetailFor(verdict.Rejection));
                return false;
            }

            // 带债④：胶囊净空门（片 3）。参数照走廊扫掠先例（ResolveSafeGroundedDestination）：
            // 半径 0.78×、上下探针点抬到台阶余量以上、layer = 实心建筑/地块（不把地面自己当障碍）。
            float probeRadius = Mathf.Clamp(caster != null ? caster.GetRadius() * 0.78f : 0.35f, 0.25f, 0.55f);
            float lowOff = Mathf.Max(probeRadius + 0.12f, SkillDashPhysicsRules.StepClearance);
            float highOff = Mathf.Max(lowOff + 0.15f, (caster != null ? Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f) : 1.8f) - probeRadius);

            float landingY = verdict.LandingY;
            if (MarkedPointClearanceAction.Lift == MeteorDescentRules.ResolveClearanceAction(
                    IsLandingCapsuleBlocked(dest, landingY, lowOff, highOff, probeRadius), false))
            {
                landingY += MeteorDescentRules.MarkedPointLandingClearanceLiftMeters;
                if (MarkedPointClearanceAction.Reject == MeteorDescentRules.ResolveClearanceAction(
                        IsLandingCapsuleBlocked(dest, landingY, lowOff, highOff, probeRadius), true))
                {
                    // 抬 2m 仍被占（例如整块地面都在石头/建筑里）⇒ 拒；用 Blocked 而不是 NoGround：
                    // 玩家看到的应该是「那里被挡住了」，不是「取不到地面高度」。
                    RejectMarkedPointCast(ctx, spec, SkillCastFailure.Blocked, "落点被建筑挡住");
                    return false;
                }
            }

            safe = new Vector3(dest.x, landingY, dest.z);
            useDistantTeleport = verdict.UseDistantTeleport;
            return true;
        }

        /// <summary>
        /// 落点地面高**三档回落**（片 3）：物理实测 → 高度图 → 世界噪声。
        /// 任何一档命中就返回；全部失败才 false（那时才走 NoGround 拒绝）。
        /// 为什么不能只用物理：区块未就绪时 <c>GetSolidHeight</c> 的射线打不到任何碰撞体，
        /// 而远程传送允许的正是「区块未就绪」——若此时一律 NoGround，AreaNotReady 门刚放行又被下一道门挡死。
        /// </summary>
        private static bool TryResolveLandingGroundHeight(Vector3 dest, bool areaReady, out float groundY)
        {
            groundY = 0f;
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetSolidHeight(dest, out groundY))
            {
                return true;
            }
            // 第二档：高度图（已生成但还没碰撞体的地块）。Heightmap.GetHeight 是 public static。
            try
            {
                float heightmapY;
                if (Heightmap.GetHeight(dest, out heightmapY))
                {
                    groundY = heightmapY;
                    return true;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] Heightmap.GetHeight failed: " + e.Message);
                }
            }
            // 第三档：世界噪声高度（区块未加载也能算，但只是粗估，偏 1~3m 很常见）。
            // 校正点在演出控制器落地帧（LandingStep 用 ZoneSystem.GetSolidHeight 再取一次）——
            // **不要**指望原版 Player.UpdateTeleport 的 FindFloor：它把 height 结果直接丢弃，只用来判成败。
            WorldGenerator generator = WorldGenerator.instance;
            if (generator == null) return false;
            float worldY = generator.GetHeight(dest);
            if (float.IsNaN(worldY) || float.IsInfinity(worldY)) return false;
            groundY = worldY;
            return true;
        }

        /// <summary>
        /// 落点胶囊是否被实心物占住（片 3 带债④）。参数与 layer 照 <see cref="ResolveSafeGroundedDestination"/> 先例：
        /// 只查 `static_solid` / `piece` / `Default_small`（不含 terrain/Default——地面自己不能算障碍，
        /// 否则每个落点都「被挡」），并排除施法者自己。
        /// 异常/取不到 ⇒ 当作不挡（判不了不改旧行为，与全仓「不可知数据不当拒绝依据」同口径）。
        /// </summary>
        private static bool IsLandingCapsuleBlocked(
            Vector3 dest, float landingY, float lowOff, float highOff, float probeRadius)
        {
            int solidMask = LayerMask.GetMask("static_solid", "piece", "Default_small");
            if (solidMask == 0) return false;
            try
            {
                Vector3 basePoint = new Vector3(dest.x, landingY, dest.z);
                return Physics.CheckCapsule(
                    basePoint + Vector3.up * lowOff,
                    basePoint + Vector3.up * highOff,
                    probeRadius, solidMask, QueryTriggerInteraction.Ignore);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] landing capsule check failed: " + e.Message);
                }
                return false;
            }
        }

        /// <summary>落点审批（阶段1 无审批器 = 放行；13/14 注入后按回绝走统一失败反馈）。审批器异常按 fail-closed 处理（服务器权威口径）。</summary>
        private static bool ApproveDisplacement(Player caster, Vector3 from, Vector3 to, string displayName)
        {
            IDisplacementApprover approver = Approver;
            if (approver == null) return true;
            try
            {
                string reason;
                if (approver.Approve(caster, from, to, out reason)) return true;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] displacement rejected: " + reason);
                }
                // 收口片：区分「服务器拒绝」（审批器回绝）与「当前状态无法施放」（审批器异常 fail-closed）。
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.ServerRejected, reason);
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] approver failed: " + e.Message);
                }
                SkillCastFailureFeedback.Report(displayName, SkillCastFailure.CasterUnavailable, null);
                return false;
            }
        }

        /// <summary>
        /// 传送落点解算（G3 自身变体四态）。`to_marked_point` 读 06 地图选点（<see cref="SkillExecutionContext.MapPoint"/>）。
        /// **片 3 起不再回退瞄准点**：无落点的 `to_marked_point` 在 <see cref="ExecuteDashMove"/> 入口就被硬拒
        /// （<see cref="SkillCastFailure.NoMapPoint"/>），走不到本函数；回退那条路的危害是「玩家点了地图却往鼠标方向穿 40m」，
        /// 且会与片 3 的陨石演出（玩家已经被抬到 60m 高空）直接打架。
        /// 结果受 <paramref name="maxDistance"/> 上限截断（上限值由调用方传，单源
        /// <see cref="SkillDisplacementRules.ResolveTeleportMaxDistance"/>，m8-s07-meteor 片 2）：
        /// 普通传送 = `distance` 的 1..40m 收口；**地图选点来源** = <see cref="SkillDisplacementRules.UnboundedDistanceMeters"/>
        /// （+∞ ⇒ 那一行共用截断式恒不生效，落点精确等于玩家点的坐标）。
        /// 他人传送（<c>teleport_targets</c>）**不走本函数**：本函数把「落点离施法者 &lt;0.001m ⇒ 返回起点」当
        /// 自身位移的「原地」语义，而他人传送的 to_caster 落点就是施法者位置——它的落点解算单源在
        /// <see cref="SkillTeleportRules.ResolveCastSidePlan"/>（Core 纯函数，flash 闸门 P1-1 修复）。
        /// </summary>
        private static Vector3 ResolveTeleportDestination(
            SkillExecutionContext ctx, SkillDisplacementSpec spec, Vector3 startPos, float maxDistance,
            out float rawDistanceMeters)
        {
            Vector3 target;
            switch (spec.DestinationMode)
            {
                case SkillDestinationMode.ToOrigin: target = ctx.Origin; break;
                case SkillDestinationMode.ToCaster: target = ctx.Caster.transform.position; break;
                case SkillDestinationMode.ToMarkedPoint:
                // 片 4c-2：plain 与旧值同落点（同一份地图选点）——两值共用本分支，差异只在演不演（handedToMeteor）。
                case SkillDestinationMode.ToMarkedPointPlain:
                    // 片 3：无落点已经前置硬拒（见方法摘要）；这里读到的必然有值。
                    // 仍保留 `?? startPos` 的防御兜底（不在本函数上报，不改变已决定的退费结论）。
                    target = ctx.MapPoint ?? startPos;
                    break;
                case SkillDestinationMode.ToThrowMark:
                    // B 波 T：最近一次投掷武器的落点（30s 内有效，取后即清）。
                    // 无落点 ⇒ 回落瞄准点 + 提示，**不整发拒绝**（规格 T7：把矛丢出去了却因为读秒超时罚一次施法，比降级更糟）。
                    // 距离仍吃 `distance` 收口（本函数末尾的统一截断），所以 W04_A05a 的「最远 25 米」文案仍成立。
                    if (!ThrowReturnRuntime.TryConsumeMark(out target))
                    {
                        target = ctx.AimPoint;
                        DouluoPlugin.ShowMsg(ThrowReturnRules.ComposeNoMarkNotice(ctx.DisplayName));
                    }
                    break;
                case SkillDestinationMode.BehindTarget:
                {
                    // P2-4：落主目标身后（目标朝向反方向 × 背距）。无敌方主目标 ⇒ 回落瞄准点 + 提示，**不整发拒绝**。
                    Character behind = PrimaryTarget(ctx);
                    if (behind == null)
                    {
                        target = ctx.AimPoint;
                        DouluoPlugin.ShowMsg(L.F("traverse_behind_no_target", ctx.DisplayName));
                        break;
                    }
                    DdVec3 behindPoint = SkillDisplacementRules.ResolveBehindPoint(
                        behind.transform.position.x, behind.transform.position.z,
                        behind.transform.forward.x, behind.transform.forward.z,
                        maxDistance, behind.GetRadius());
                    target = new Vector3(behindPoint.X, behind.transform.position.y, behindPoint.Z);
                    break;
                }
                case SkillDestinationMode.ToAimPoint:
                default: target = ctx.AimPoint; break;
            }

            Vector3 flat = target - startPos;
            flat.y = 0f;
            float dist = flat.magnitude;
            // 片 2.1 / 红队 B2：「未截断」距离必须吐给调用方（片 9 起只用来拦脏数据 NaN/±∞，不再有上限）；
            // 片 9：maxDistance = +∞ ⇒ 这一行永不截断，落点精确等于玩家点的地。
            rawDistanceMeters = dist;
            if (dist <= 0.001f) return startPos;
            Vector3 offset = dist > maxDistance ? flat.normalized * maxDistance : flat;
            return startPos + offset;
        }

        /// <summary>主目标（选区里第一个存活**非玩家**单位；供 `to_target` / 换位距离解算用）。
        /// P1-1 联机安全：阶段1 换位/拉拽只对非玩家生物生效——玩家目标要跨端写对方位置，
        /// 必须走 RPC + 所有权校验（归 13/14 单），本地直写会造成远端玩家位置不同步/回弹。
        /// </summary>
        private static Character PrimaryTarget(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Selection.EnemyCharacters == null) return null;
            for (int i = 0; i < ctx.Selection.EnemyCharacters.Count; i++)
            {
                Character c = ctx.Selection.EnemyCharacters[i];
                if (c == null || c.IsDead()) continue;
                if (c is Player) continue;   // 阶段1 不对玩家换位/拉拽（记债 13/14）
                return c;
            }
            return null;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ---------------- 物理安全探针与贴地/防卡墙校验 ----------------

        public static float ProbeWallDistance(
            Player caster,
            Vector3 origin,
            Vector3 dir,
            float maxDistance,
            float capsuleRadius,
            float capsuleHeight,
            bool stopAtMonsters)
        {
            if (caster == null || maxDistance <= 0f) return 0f;

            float probeRadius = Mathf.Clamp(capsuleRadius * 0.85f, 0.25f, 0.65f);
            float lowOff = Mathf.Max(probeRadius + 0.1f, SkillDashPhysicsRules.StepClearance);
            float highOff = Mathf.Max(lowOff + 0.15f, capsuleHeight - probeRadius);
            Vector3 p1 = origin + Vector3.up * lowOff;
            Vector3 p2 = origin + Vector3.up * highOff;

            int mask = stopAtMonsters
                ? LayerMask.GetMask("terrain", "static_solid", "piece", "Default", "Default_small", "character", "character_net")
                : LayerMask.GetMask("terrain", "static_solid", "piece", "Default", "Default_small");
            if (mask == 0) mask = ~0;

            int terrainLayer = LayerMask.NameToLayer("terrain");
            RaycastHit[] hits = Physics.CapsuleCastAll(p1, p2, probeRadius, dir, maxDistance, mask, QueryTriggerInteraction.Ignore);
            float minDist = float.MaxValue;

            if (hits != null)
            {
                for (int i = 0; i < hits.Length; i++)
                {
                    RaycastHit h = hits[i];
                    if (h.collider == null || h.collider.isTrigger) continue;
                    if (h.collider.transform.IsChildOf(caster.transform)) continue;

                    Character hitChar = h.collider.GetComponentInParent<Character>();
                    if (hitChar == caster) continue;
                    if (!stopAtMonsters && hitChar != null) continue;

                    bool isTerrain = terrainLayer >= 0 && h.collider.gameObject.layer == terrainLayer;
                    if (SkillDashPhysicsRules.IsWalkableTerrainSlope(isTerrain, h.normal.y)) continue;

                    if (h.distance < minDist)
                    {
                        minDist = h.distance;
                    }
                }
            }

            return minDist < float.MaxValue ? minDist : float.PositiveInfinity;
        }

        public static Vector3 ResolveSafeGroundedDestination(
            Player caster,
            Vector3 startPos,
            Vector3 dir,
            float travelDistance,
            float capsuleRadius,
            float capsuleHeight)
        {
            if (travelDistance <= 0.01f) return startPos;

            int steps = SkillDashPhysicsRules.ComputeStepCount(travelDistance);
            float stepSize = travelDistance / Mathf.Max(1, steps);
            Vector3 current = startPos;

            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            int solidMask = LayerMask.GetMask("static_solid", "piece", "Default_small");
            float probeRadius = Mathf.Clamp(capsuleRadius * 0.78f, 0.25f, 0.55f);
            float lowOff = Mathf.Max(probeRadius + 0.12f, SkillDashPhysicsRules.StepClearance);
            float highOff = Mathf.Max(lowOff + 0.15f, capsuleHeight - probeRadius);

            // M8-R3-c/C31 ②：地牢/室内域边界（原版 Character.InInterior(Vector3) = position.y > 3000f）
            bool startInterior = Character.InInterior(startPos);
            // M8-R3-c/C31 ①：水面门。**起点已经在深水里 ⇒ 整道门关闭**（缺省=旧行为：
            // 已经在游泳时不把「落点仍在水里」当新错，否则从水里起跳的位移会被自己钉在原地）。
            bool waterGate = !SkillDashPhysicsRules.IsUnderwaterLanding(
                startPos.y, ResolveWaterSurface(startPos));

            for (int i = 0; i < steps; i++)
            {
                Vector3 candidate = current + dir * stepSize;
                bool hasGround = Physics.Raycast(
                    candidate + Vector3.up * SkillDashPhysicsRules.GroundProbeUp,
                    Vector3.down,
                    out RaycastHit groundHit,
                    SkillDashPhysicsRules.GroundProbeDistance,
                    groundMask,
                    QueryTriggerInteraction.Ignore);

                if (!SkillDashPhysicsRules.IsGroundStepSafe(hasGround, current.y, groundHit.point.y))
                {
                    break;
                }

                candidate.y = groundHit.point.y + 0.05f;

                // M8-R3-c/C31 ②：不允许跨域（外→内或者内→外）：地牢内部件在 y>3000 偏移域，
                // 跨过边界后地面/墙体射线全换了一套，硬闪进去就是进虚空或穿墙。停在上一个安全点。
                if (SkillDashPhysicsRules.IsDomainCrossing(startInterior, Character.InInterior(candidate)))
                {
                    break;
                }

                // M8-R3-c/C31 ①：落点地面沉到水面下超过膝盖深度（原版 0.4m）⇒ 不再往前落（旧行为是进水）。
                if (waterGate && SkillDashPhysicsRules.IsUnderwaterLanding(
                        groundHit.point.y, ResolveWaterSurface(candidate)))
                {
                    break;
                }

                if (solidMask != 0 && Physics.CheckCapsule(
                        candidate + Vector3.up * lowOff,
                        candidate + Vector3.up * highOff,
                        probeRadius,
                        solidMask,
                        QueryTriggerInteraction.Ignore))
                {
                    break;
                }

                current = candidate;
            }

            return current;
        }

        /// <summary>
        /// M8-R3-c/C31：某个世界坐标的**水面高度**（原版符号已核实，非猜 API）：
        /// <list type="bullet">
        /// <item>`Floating.GetLiquidLevel(Vector3 p, float waveFactor, LiquidType type)`（public static）——
        ///   收集该点的 `WaterVolume` / `LiquidSurface` 触发器并取最大水面高；无水体命中时返回 `-10000f` 哨兵。
        ///   传 `waveFactor=0` 取静水面（含波浪会让同一落点逐帧抖，判定不稳定）。</item>
        /// <item>`ZoneSystem.instance.m_waterLevel`（public float，缺省 30）——海洋平面。
        ///   陆地上没有水体制触发器时它就是唯一的“水在哪”；低于它的地形就是水下。</item>
        /// </list>
        /// 两者取大：有水体的湖/潭/焦油池不被海洋平面盖掉，河口/海岸又不依赖水体预制件存在。
        /// 取不到（`ZoneSystem.instance` 未就绪）⇒ 返回 <see cref="SkillDashPhysicsRules.NoWaterLevel"/>，
        /// 纯判定层据此放行（判不了就不改变旧行为）。
        ///
        /// M8-R3-c-r3/G2：可见性从 `private` 放宽到 `internal` —— `SkillDashSweep.TryAdvanceStep`（dash 引擎）
        /// 要调同一道水面门，必须用**同一个**取水函数；复制一份「Floating 与海洋平面取大」就是第二套口径
        /// （本仓三大断环根因之一）。**逻辑零改动**，前单成果行一字未改。
        /// </summary>
        internal static float ResolveWaterSurface(Vector3 point)
        {
            float liquid = Floating.GetLiquidLevel(point, 0f);
            float ocean = ZoneSystem.instance != null
                ? ZoneSystem.instance.m_waterLevel
                : SkillDashPhysicsRules.NoWaterLevel;
            if (liquid < SkillDashPhysicsRules.NoWaterLevel && ocean < SkillDashPhysicsRules.NoWaterLevel)
            {
                return SkillDashPhysicsRules.NoWaterLevel;
            }
            return Mathf.Max(liquid, ocean);
        }

        private static void ExecuteCorridorOrEndpointPayloads(
            SkillExecutionContext ctx,
            Vector3 startPos,
            Vector3 endPos,
            Vector3 dir,
            float movedDistance,
            float corridorWidth,
            bool staggerEnemies)
        {
            if (ctx == null || ctx.Plan == null || ctx.Plan.Payloads == null || ctx.Plan.Payloads.Count == 0) return;

            var hitTargets = new List<Character>();
            if (ctx.Plan.Targeting.Kind == SkillTargeting.Self)
            {
                hitTargets.Add(ctx.Caster);
            }
            else
            {
                SkillTargetSelection endSel = SkillTargetProvider.SelectTargets(
                    ctx.Caster, ctx.Plan.Targeting, ctx.RadiusMultiplier, endPos, dir, endPos);
                for (int i = 0; i < endSel.Characters.Count; i++)
                {
                    if (!hitTargets.Contains(endSel.Characters[i])) hitTargets.Add(endSel.Characters[i]);
                }

                if (movedDistance > 0.2f)
                {
                    var linePlan = new TargetingPlan(
                        SkillTargeting.EnemyLine, 0f, 0f, false, 0f, movedDistance + 1f, corridorWidth);
                    SkillTargetSelection lineSel = SkillTargetProvider.SelectTargets(
                        ctx.Caster, linePlan, 1f, startPos, dir, endPos);
                    for (int i = 0; i < lineSel.Characters.Count; i++)
                    {
                        if (!hitTargets.Contains(lineSel.Characters[i])) hitTargets.Add(lineSel.Characters[i]);
                    }
                }
            }

            SkillPayloadExecutor.ExecutePayloads(ctx, hitTargets, endPos, 1f);

            if (staggerEnemies)
            {
                for (int i = 0; i < hitTargets.Count; i++)
                {
                    Character c = hitTargets[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    try { c.Stagger(dir); }
                    catch (Exception e)
                    {
                        if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Traversal] stagger failed: " + e.Message);
                    }
                }
            }
        }

        internal static void ApplySkyDiveLandingSlam(SkillExecutionContext ctx, SkyDivePlan dive, Vector3 landPos)
        {
            if (ctx == null || ctx.Caster == null || ctx.Caster.IsDead() || ctx.Soul == null) return;

            float radius = dive.SlamRadiusMeters * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(ctx.Caster, landPos, radius);

            bool hasDamagePayload = ctx.Plan != null && ctx.Plan.HasPayload(SkillPayloadKind.Damage);
            if (ctx.Plan != null && ctx.Plan.Payloads != null && ctx.Plan.Payloads.Count > 0)
            {
                SkillPayloadExecutor.ExecutePayloads(ctx, sel.Characters, landPos, 1f);
            }

            if (!hasDamagePayload)
            {
                SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(ctx.Soul, ctx.Skill, ctx.Plan, 1.5f, "blunt");
                // 27i refine：无伤害负载的落地砸震兑底伤害补记受体（旁路清零，同 ExecuteDamage 口径）
                SkillCombatHelpers.DamageAt(ctx.Caster, landPos, radius, dmg, true, c => ctx.RecordActualHit(c));
            }
            else
            {
                for (int i = 0; i < sel.EnemyCharacters.Count; i++)
                {
                    Character c = sel.EnemyCharacters[i];
                    if (c == null || c.IsDead()) continue;
                    try { c.Stagger((c.transform.position - landPos).normalized); }
                    catch (Exception e)
                    {
                        if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkyDive] stagger failed: " + e.Message);
                    }
                }
            }

            SkillSystem.SpawnVfx("fx_dynamite_explosion", landPos + Vector3.up * 0.3f);
            DdNovaRing.Spawn(landPos, SkillProjectiles.ElementColor(ctx.Element), radius, 0.45f);
            // 联机表现 C · Wave 2（批 E · P1）：凌空砸震落点爆炸环远端重建（fx_dynamite@+0.3 + 环@landPos）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, FxSkillId(ctx), SkillFxEventFxKind.TrapExplosion,
                landPos, landPos + Vector3.up * 0.3f, radius, 0.45f, SkillProjectiles.ElementColor(ctx.Element), 0f);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：凌空砸震命中 " + sel.EnemyCharacters.Count + " 个目标（半径 " + radius.ToString("0.#") + "m）");
        }

        // ---------------- 传送门每帧维护（过期 / 跨区 / 穿门） ----------------

        internal static void TickPortals(float now)
        {
            PrunePortals(now);
            TryUsePortalForLocalPlayer(now);
        }

        private static void PrunePortals(float now)
        {
            for (int i = s_portals.Count - 1; i >= 0; i--)
            {
                DdPortal p = s_portals[i];
                string currentZone = p != null && p.Owner != null ? CurrentZoneKey(p.Owner.transform.position) : "";
                bool drop = p == null || p.Go == null
                    || SkillPortalRules.ShouldExpire(now, p.ExpireAt)
                    // W2b-7/B9：绑引导态的门在引导结束/打断当帧到期（p 已由前面的 null 判提前短接）
                    || SkillChannelLifetimeRules.ExpiredByChannel(p.WhileChanneling, SkillProjectiles.IsCharging)
                    || p.Owner == null || p.Owner.IsDead()
                    // 跨区清理：施法者已换区 → 旧门失效（阶段1 不做跨区传送）
                    || SkillPortalRules.ShouldClearOnZoneChange(p.ZoneKey, currentZone);
                if (!drop) continue;
                DestroyPortal(p);
                s_portals.RemoveAt(i);
            }

            EnforcePortalLimits();
        }

        /// <summary>
        /// 上限收敛（refine#7 P1）：**循环**淘汰最早的直到该 owner 的门数 &le; 上限（不是一 tick 只淘 1 个）。
        /// 上限取该 owner **最近一次**施放落下的 MaxPortals（改小 count 后旧门当帧就会被收敛）。
        /// </summary>
        private static void EnforcePortalLimits()
        {
            var owners = new List<Player>();
            for (int i = 0; i < s_portals.Count; i++)
            {
                DdPortal p = s_portals[i];
                if (p != null && p.Owner != null && !owners.Contains(p.Owner)) owners.Add(p.Owner);
            }

            for (int o = 0; o < owners.Count; o++)
            {
                Player owner = owners[o];
                int max = 0;
                float newest = float.NegativeInfinity;
                for (int i = 0; i < s_portals.Count; i++)
                {
                    DdPortal p = s_portals[i];
                    if (p == null || p.Owner != owner) continue;
                    if (p.SpawnAt >= newest)
                    {
                        newest = p.SpawnAt;
                        max = p.MaxPortals;
                    }
                }

                int guard = 0;
                while (SkillPortalRules.CountEvictionsNeeded(CountPortalsOf(owner), max) > 0 && guard++ < 64)
                {
                    DestroyPortalOf(owner, 0);   // 下标 0 = 该 owner 最早入列的那一个
                }
            }
        }

        /// <summary>
        /// 穿门判定（单源）：每帧把「成对状态 + 门是否可用」刷新到实体上，再处理本地玩家穿门。
        /// P0-2 消「解析≠消费」：<see cref="SkillPortalRules.ResolveExitIndex"/> 与
        /// <see cref="SkillPortalRules.IsPortalUsable"/> 必须都在这里真消费（此前 IsPairUsable 只算不用）。
        /// </summary>
        private static void TryUsePortalForLocalPlayer(float now)
        {
            Player local = Player.m_localPlayer;
            if (local == null) return;

            var mine = new List<DdPortal>();
            for (int i = 0; i < s_portals.Count; i++)
            {
                DdPortal p = s_portals[i];
                if (p == null) continue;
                // 谁能用：阶段1 仅施法者本人（单源判定在 SkillPortalRules.CanUse）
                if (SkillPortalRules.CanUse(p.Owner == local)) mine.Add(p);
            }

            // ① 刷新配对状态（未配对/已到期的门灰掉，且一律不可穿）
            for (int i = 0; i < mine.Count; i++)
            {
                int exitIndex = SkillPortalRules.ResolveExitIndex(i, mine.Count);
                bool usable = SkillPortalRules.IsPortalUsable(exitIndex >= 0, now, mine[i].ExpireAt);
                ApplyPortalPairedLook(mine[i], usable);
            }

            if (local.IsDead() || now < s_portalUseBlockedUntil) return;
            if (SkillPortalRules.CountUsablePortals(mine.Count, now, EarliestExpire(mine)) <= 0) return;

            Vector3 pos = local.transform.position;
            for (int i = 0; i < mine.Count; i++)
            {
                DdPortal entry = mine[i];
                if (HorizontalDistance(pos, entry.Pos) > entry.Radius) continue;
                int exitIndex = SkillPortalRules.ResolveExitIndex(i, mine.Count);
                // 奇数末门（无配对）与已到期门：不穿（不再拿 0 号充数）
                if (exitIndex < 0 || exitIndex == i) continue;
                if (!SkillPortalRules.IsPortalUsable(true, now, entry.ExpireAt)) continue;
                if (!SkillPortalRules.IsPortalUsable(true, now, mine[exitIndex].ExpireAt)) continue;
                Vector3 dest = mine[exitIndex].Pos;
                if (HorizontalDistance(dest, pos) < 0.5f) continue;
                SkillDashSweep.MoveCharacterSafely(local, dest);
                s_portalUseBlockedUntil = now + SkillPortalRules.ReuseCooldownSeconds;
                // 此特效**故意不过抑制门**（refine#7 P2-5）：试放根本不会生成门，本分支不可达；
                // 正式施放时穿门出口特效本就属预期。后人勿当“漏网”去“修”它。
                SkillSystem.SpawnVfx("vfx_HealthUpgrade", dest + Vector3.up * 0.6f);
                DouluoPlugin.ShowMsg("传送门：已穿越");
                return;
            }
        }

        /// <summary>
        /// 跳跃落点结算（由 DdJumpController 在落地瞬间回调）。
        /// <para>
        /// **视觉口径单源（refine#5/#6 监工裁决，三 clause）**：
        /// ① 范围伤害伴随视觉（<see cref="DdNovaRing"/> 震环 / 爆炸）＝**对靶演出保留**（与伤害结算同生，不进门）；
        /// ② 本体附着冲击 fx（fx_backstab / fx_crit）＝**抑制**（过 <see cref="ForgePreviewRules.ShouldTouchLocalBody"/>）；
        /// ③ 无伤害伴随的本体位置视觉（尘土 / 起点火花，如 burrow 的 vfx_HitSparks）＝**抑制**。
        /// 取证同 sky_dive 落点结算（本文件 ApplySkyDiveLandingSlam）：那边 fx_dynamite_explosion + DdNovaRing
        /// 不过抑制门、起点 fx_backstab 过门；burrow 两处尘土（ExecuteBurrowAmbush 起点、DdBurrowController 跨帧）也过门。
        /// </para>
        /// </summary>
        internal static void ApplyJumpLanding(SkillExecutionContext ctx, JumpTraversalPlan jump, Vector3 startPos, Vector3 landPos, Vector3 dir)
        {
            if (ctx == null || ctx.Caster == null || ctx.Caster.IsDead()) return;
            float moved = HorizontalDistance(startPos, landPos);
            ExecuteCorridorOrEndpointPayloads(ctx, startPos, landPos, dir, moved,
                corridorWidth: Mathf.Max(2f, jump.LandingRadiusMeters), staggerEnemies: true);

            // ① 范围伤害伴随视觉：保留（试放也要看得到砸地震环，同 sky_dive 口径）
            DdNovaRing.Spawn(landPos, SkillProjectiles.ElementColor(ctx.Element), jump.LandingRadiusMeters, 0.35f);
            // 联机表现 C · Wave 2（批 E · P1）：跳跃落地环远端重建（仅环）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, FxSkillId(ctx), SkillFxEventFxKind.ElementRing,
                landPos, landPos, jump.LandingRadiusMeters, 0.35f, SkillProjectiles.ElementColor(ctx.Element), 0f);

            // ② 本体附着冲击 fx：抑制（27c-h；对靶 payload/削韧已在上一步结算并保留）
            bool applyBodyFx = ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster));
            if (applyBodyFx)
            {
                SkillSystem.SpawnVfx("fx_crit", landPos + Vector3.up * 0.4f);
                RemoteCastFxRuntime.SendPointFx(ctx.Caster, FxSkillId(ctx),
                    SkillFxEventFxKind.FxCrit, landPos + Vector3.up * 0.4f);
            }
        }

        /// <summary>一组门里最早到期的时刻（无门时返回 <see cref="float.PositiveInfinity"/>）。</summary>
        private static float EarliestExpire(List<DdPortal> portals)
        {
            float earliest = float.PositiveInfinity;
            for (int i = 0; i < portals.Count; i++)
            {
                DdPortal p = portals[i];
                if (p != null && p.ExpireAt < earliest) earliest = p.ExpireAt;
            }
            return earliest;
        }

        /// <summary>
        /// 成对外观：可用 = 原元素色；未配对（奇数末门）/已到期 = 灰化。
        /// 用 <see cref="DdPortal.PairedLook"/> 缓存，只在状态翻转时改材质（不每帧刷）。
        /// </summary>
        private static void ApplyPortalPairedLook(DdPortal p, bool usable)
        {
            if (p == null || p.Glow == null) return;
            if (p.PairedLook.HasValue && p.PairedLook.Value == usable) return;
            p.PairedLook = usable;
            Color c = usable ? p.BaseColor : new Color(0.45f, 0.45f, 0.45f, 1f);
            try
            {
                if (p.Glow.HasProperty("_Color")) p.Glow.SetColor("_Color", c);
                if (p.Glow.HasProperty("_TintColor")) p.Glow.SetColor("_TintColor", c);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Portal] tint failed: " + e.Message);
            }
        }

        private static DdVec3 ToDdVec3(Vector3 v) { return new DdVec3(v.x, v.y, v.z); }

        /// <summary>联机表现 C · Wave 2：事件包内 skillId（只作节流键/日志；无 ctx 或空 ⇒ 空串）。</summary>
        private static string FxSkillId(SkillExecutionContext ctx)
        {
            return ctx != null && ctx.Plan != null && ctx.Plan.SkillId != null ? ctx.Plan.SkillId : "";
        }
        private static Vector3 ToVec3(DdVec3 v) { return new Vector3(v.X, v.Y, v.Z); }
    }

    /// <summary>凌空俯冲控制组件：空中下落期间限制垂直下落速度，落地立即引爆砸震。</summary>
    public sealed class DdSkyDiveController : MonoBehaviour
    {
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private SkillExecutionContext _ctx;
        private SkyDivePlan _dive;
        private string _noFallKey;
        private float _startedAt;
        private float _expireAt;
        private bool _suppressBodyMove;
        private bool _done;

        public void Init(SkillExecutionContext ctx, SkyDivePlan dive, string noFallKey, bool suppressBodyMove)
        {
            _ctx = ctx;
            _dive = dive;
            _noFallKey = noFallKey;
            _startedAt = Time.time;
            _expireAt = _startedAt + 6.5f;
            _suppressBodyMove = suppressBodyMove;
        }

        void Update()
        {
            if (_done) return;
            Player p = _ctx != null ? _ctx.Caster : null;
            if (_ctx == null || p == null || p.IsDead() || p.IsAttached() || Time.time >= _expireAt)
            {
                Finish(triggerSlam: p != null && !p.IsDead() && Time.time < _expireAt);
                return;
            }

            float elapsed = Time.time - _startedAt;
            if (elapsed < 0.22f) return;

            // 缓降：在下降段把垂直速度钳在 -FallSpeedMetersPerSecond
            try
            {
                Vector3 vel = p.GetVelocity();
                // 27e：缓降速度钳制门包创建时快照（控制器跨帧存活 6.5s，禁活读静态旗标）；抑制态本体未跳，直接走下方 grounded 判定原地触发砸震（对靶保留）
                if (ForgePreviewRules.ShouldTouchLocalBody(_suppressBodyMove) && vel.y < -_dive.FallSpeedMetersPerSecond)
                {
                    vel.y = -_dive.FallSpeedMetersPerSecond;
                    p.SetVelocity(vel);
                    var rb = BodyField != null ? BodyField.GetValue(p) as Rigidbody : null;
                    if (rb != null)
                    {
                        Vector3 rbVel = rb.linearVelocity;
                        if (rbVel.y < -_dive.FallSpeedMetersPerSecond)
                        {
                            rbVel.y = -_dive.FallSpeedMetersPerSecond;
                            rb.linearVelocity = rbVel;
                        }
                    }
                }

                bool grounded = p.IsOnGround();
                if (!grounded && vel.y <= 0.15f)
                {
                    int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
                    if (groundMask == 0) groundMask = ~0;
                    grounded = Physics.Raycast(p.transform.position + Vector3.up * 0.35f, Vector3.down, 0.85f, groundMask, QueryTriggerInteraction.Ignore);
                }

                if (grounded)
                {
                    Finish(triggerSlam: true);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SkyDive] Update failed: " + e.Message);
                }
                Finish(triggerSlam: false);
            }
        }

        private void Finish(bool triggerSlam)
        {
            if (_done) return;
            _done = true;

            if (_ctx != null && _ctx.Soul != null && !string.IsNullOrEmpty(_noFallKey))
            {
                _ctx.Soul.Ledger.RemoveBySource(_noFallKey);
            }
            if (triggerSlam && _ctx != null && _ctx.Caster != null)
            {
                TraversalRuntime.ApplySkyDiveLandingSlam(_ctx, _dive, _ctx.Caster.transform.position);
            }
            Destroy(gameObject);
        }
    }

    /// <summary>地穴潜行控制组件：短暂贴地隐蔽位移后在安全落点破土引爆。</summary>
    public sealed class DdBurrowController : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private BurrowAmbushPlan _burrow;
        private Vector3 _startPos;
        private Vector3 _endPos;
        private float _startedAt;
        private float _duration;
        private float _nextDustAt;
        private bool _suppressBodyMove;
        private bool _done;

        public void Init(SkillExecutionContext ctx, BurrowAmbushPlan burrow, Vector3 startPos, Vector3 endPos, float travelSeconds, bool suppressBodyMove)
        {
            _ctx = ctx;
            _burrow = burrow;
            _startPos = startPos;
            _endPos = endPos;
            _startedAt = Time.time;
            _duration = Mathf.Max(0.12f, travelSeconds);
            _nextDustAt = _startedAt;
            _suppressBodyMove = suppressBodyMove;

            if (Vector3.Distance(startPos, endPos) < 0.4f)
            {
                BreakoutNow();
            }
        }

        void Update()
        {
            if (_done) return;
            Player p = _ctx != null ? _ctx.Caster : null;
            if (_ctx == null || p == null || p.IsDead())
            {
                _done = true;
                Destroy(gameObject);
                return;
            }

            float t = Mathf.Clamp01((Time.time - _startedAt) / _duration);
            Vector3 pos = Vector3.Lerp(_startPos, _endPos, t);
            // 27d：burrow 跨帧移动消费创建时快照（试放 finally 复位后仍不位移本体），对靶伤害保留
            if (ForgePreviewRules.ShouldTouchLocalBody(_suppressBodyMove))
            {
                SkillDashSweep.MoveCharacterSafely(p, pos);
            }

            if (Time.time >= _nextDustAt)
            {
                _nextDustAt = Time.time + 0.1f;
                // 口径第三 clause（refine#6）：无伤害伴随的本体位置视觉（潜行尘土）= 抑制；
                // 跨帧路径必用创建时快照（禁活读静态旗标，同 27d 位移口径）
                if (ForgePreviewRules.ShouldTouchLocalBody(_suppressBodyMove))
                {
                    SkillSystem.SpawnVfx("vfx_HitSparks", pos + Vector3.up * 0.2f);
                }
            }

            if (t >= 1f)
            {
                BreakoutNow();
            }
        }

        private void BreakoutNow()
        {
            if (_done) return;
            _done = true;
            if (_ctx != null && _ctx.Caster != null && !_ctx.Caster.IsDead())
            {
                // 27i：试放抑制态破土砸点改原地（caster.position，与 sky_dive 落地口径统一），
                // 正式施放本体已跨帧位移到 _endPos，砸点仍用 _endPos。
                Vector3 breakoutPos = _suppressBodyMove ? _ctx.Caster.transform.position : _endPos;
                TraversalRuntime.ExecuteBurrowBreakout(_ctx, _burrow, breakoutPos, _suppressBodyMove);
            }
            Destroy(gameObject);
        }
    }

    // ---- 地穴潜行脱仇恨 Harmony 补丁（与 DdEnemyTaunt 协同不冲突） ----

    [HarmonyPatch(typeof(MonsterAI), "UpdateTarget")]
    public static class PatchMonsterAiBurrowUpdateTarget
    {
        [HarmonyPriority(Priority.High)]
        static void Postfix(MonsterAI __instance, Humanoid humanoid, float dt, ref bool canHearTarget, ref bool canSeeTarget)
        {
            try
            {
                if (__instance == null || humanoid == null) return;
                if (!TraversalRuntime.IsThreatDropped(humanoid)) return;
                canHearTarget = false;
                canSeeTarget = false;
                if (__instance.GetTargetCreature() == humanoid)
                {
                    TraversalRuntime.ClearMonsterTarget(__instance);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] MonsterAI.UpdateTarget stealth patch failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(MonsterAI), "SetTarget")]
    public static class PatchMonsterAiBurrowSetTarget
    {
        [HarmonyPriority(Priority.High)]
        static bool Prefix(MonsterAI __instance, Character attacker)
        {
            try
            {
                if (attacker != null && TraversalRuntime.IsThreatDropped(attacker))
                {
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] MonsterAI.SetTarget stealth patch failed: " + e.Message);
                }
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(BaseAI), "CanSeeTarget", new Type[] { typeof(Character) })]
    public static class PatchBaseAiBurrowCanSee
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Character target, ref bool __result)
        {
            try
            {
                if (__result && target != null && TraversalRuntime.IsThreatDropped(target))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] BaseAI.CanSeeTarget stealth patch failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(BaseAI), "CanSenseTarget", new Type[] { typeof(Character), typeof(bool) })]
    public static class PatchBaseAiBurrowCanSense
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Character target, ref bool __result)
        {
            try
            {
                if (__result && target != null && TraversalRuntime.IsThreatDropped(target))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] BaseAI.CanSenseTarget stealth patch failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(BaseAI), "CanSenseTarget", new Type[] { typeof(Character) })]
    public static class PatchBaseAiBurrowCanSenseSingle
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Character target, ref bool __result)
        {
            try
            {
                if (__result && target != null && TraversalRuntime.IsThreatDropped(target))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Traversal] BaseAI.CanSenseTarget(1) stealth patch failed: " + e.Message);
                }
            }
        }
    }

    // ---- P2 波 · 片 2 · P2-1：隐形/烟幕感知补丁（三处，覆盖实例 + 静态两条感知路径） ----
    //
    // 与上面 burrow 四补丁的关系（spec §1.3 复用裁决）：burrow 是「一次性脱战 + 清目标」，语义不同，保留不动；
    // 本三处是持续隐形态：stealthFactor 门（①②）盖住 CanSeeTarget/CanSenseTarget 全部路径（含 FindRandomTarget
    // 直调的静态 CanSenseTarget → 静态 CanSeeTarget），③只处理烟幕（幕外看不见，幕内互见）。
    // 判据全部转调 SkillConcealRuntime（O(1) 只读目标 ZDO），此处禁再写第二份 ZDO 读取。

    [HarmonyPatch(typeof(Player), "GetStealthFactor")]
    public static class PatchPlayerStealthFactorConceal
    {
        [HarmonyPriority(Priority.High)]
        static void Postfix(Player __instance, ref float __result)
        {
            try
            {
                // 只处理绝对隐形（radius<=0）：stealthFactor=0 ⇒ 任何距离看不见；烟幕不走这里（T4 幕内互见）。
                if (__instance != null && SkillConcealRuntime.IsAbsolutelyConcealed(__instance))
                {
                    __result = 0f;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Conceal] Player.GetStealthFactor patch failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Character), "GetNoiseRange")]
    public static class PatchCharacterNoiseRangeConceal
    {
        [HarmonyPriority(Priority.High)]
        static void Postfix(Character __instance, ref float __result)
        {
            try
            {
                // 听觉侧：绝对隐形时噪声归 0（CanHearTarget 的 num < GetNoiseRange() 恒假 ⇒ 听不到）。
                // 烟幕不改听觉（幕内减速 40% 仍会「听」到你）——设计取舍，spec §1.3-④-3 登记。
                Player p = __instance as Player;
                if (p != null && SkillConcealRuntime.IsAbsolutelyConcealed(p))
                {
                    __result = 0f;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Conceal] Character.GetNoiseRange patch failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(BaseAI), "CanSeeTarget",
        new Type[] { typeof(Transform), typeof(Vector3), typeof(float), typeof(float), typeof(bool), typeof(bool), typeof(Character) })]
    public static class PatchBaseAiStaticCanSeeConceal
    {
        [HarmonyPriority(Priority.High)]
        static void Postfix(Transform me, Character target, ref bool __result)
        {
            try
            {
                // 静态重载是唯一同时拿到观察者 me 与 target 位置的读点；实例 CanSeeTarget(Character) 内部转调它
                // ⇒ 一处补丁覆盖实例 + FindRandomTarget 两条路径。只处理烟幕（radius>0）；
                // 已看见（__result=true）且观察者在幕外 ⇒ 遮住。绝对隐形由 GetStealthFactor 门处理，不在这里。
                if (!__result || me == null || target == null) return;
                if (SkillConcealRuntime.BlocksSightBySmoke(me.position, target))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Conceal] BaseAI.CanSeeTarget(static) patch failed: " + e.Message);
                }
            }
        }
    }

    /// <summary>
    /// 抛物线跳跃控制器（M8-08 b 片）：等本体落地，落地瞬间在落点结算 payloads。
    /// 抑制口径：本体起跳已在 ExecuteJump 内用 ShouldTouchLocalBody 门控（同步单帧活读安全）；
    /// 落点对靶结算保留（与 sky_dive 同口径）。
    /// </summary>
    public sealed class DdJumpController : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private JumpTraversalPlan _jump;
        private Vector3 _startPos;
        private Vector3 _dir;
        private float _startedAt;
        private bool _done;

        public void Init(SkillExecutionContext ctx, JumpTraversalPlan jump, Vector3 startPos, Vector3 landPos, Vector3 dir)
        {
            _ctx = ctx;
            _jump = jump;
            _startPos = startPos;
            _dir = dir;
            _startedAt = Time.time;
        }

        void Update()
        {
            if (_done) return;
            Player p = _ctx != null ? _ctx.Caster : null;
            float elapsed = Time.time - _startedAt;
            bool finished = p == null || p.IsDead() || elapsed > 5f;
            if (!finished) finished = elapsed > 0.25f && IsGrounded(p);
            if (finished) Finish();
        }

        private static bool IsGrounded(Player p)
        {
            if (p == null) return true;
            if (p.IsOnGround()) return true;
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            return Physics.Raycast(p.transform.position + Vector3.up * 0.35f, Vector3.down, 0.85f, groundMask, QueryTriggerInteraction.Ignore);
        }

        private void Finish()
        {
            _done = true;
            try
            {
                // 27c-h 口径对齐 sky_dive：试放抑制只抑制**本体起跳/位移**（ExecuteJump 里已门控），
                // 落点对靶结算保留（抑制态本体未起跳，落点就是当前位置，与 sky_dive 原地砸震同口径）
                if (_ctx != null && _ctx.Caster != null)
                {
                    TraversalRuntime.ApplyJumpLanding(_ctx, _jump, _startPos, _ctx.Caster.transform.position, _dir);
                }
            }
            finally
            {
                Destroy(gameObject);
            }
        }
    }

    /// <summary>
    /// 首个传送门运行时条目（M8-08 b 片）：位置 / 所属区域 / 主人 / 存续 / 触发半径。
    /// 阶段1 为客户端本地实体（不写 ZDO）；队友可见与跨端同步需新 ZDO 键/RPC，归 13 单（换包边界）。
    /// </summary>
    public sealed class DdPortal
    {
        public GameObject Go;
        public Vector3 Pos;
        public string ZoneKey;
        public Player Owner;
        public float SpawnAt;
        public float ExpireAt;
        public float Radius;
        /// <summary>本体发光材质（每门一份，销毁门时一并回收；环网格是全局缓存不销毁）。</summary>
        public Material Glow;
        /// <summary>本体颜色（元素色），未配对时据此灰化。</summary>
        public Color BaseColor = Color.white;
        /// <summary>当前“成对/可用”外观状态（null = 未刷新），避免每帧刷材质。</summary>
        public bool? PairedLook;
        /// <summary>本门创建时的门实体数上限（refine#7 P1：上限收敛取该 owner 最近一次施放的值）。</summary>
        public int MaxPortals = SkillPortalRules.DefaultMaxPortals;
        /// <summary>
        /// W2b-7/B9：本门存续是否绑施法者引导窗口（生成瞬间快照 = lifetime=whileChanneling **且**那时确实有引导）。
        /// false = 完全旧行为（只吃 ExpireAt）。
        /// </summary>
        public bool WhileChanneling;
    }

    /// <summary>传送门每帧维护组件（过期 / 跨区清理 / 穿门检测）。全局单例，由 TraversalRuntime 按需创建。</summary>
    public sealed class DdPortalManager : MonoBehaviour
    {
        void Update()
        {
            TraversalRuntime.TickPortals(Time.time);
        }
    }
}
