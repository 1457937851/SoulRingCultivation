using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillLaunchProjectileRuntime：`launch_projectile` 载荷的**宿主运行时单入口**（melee-empower-qi S2 片）。
    //
    // 调用链（spec §3.1.3）：
    //   [命中] Character.Damage Postfix（既有）→ CollectCarryHits（既有）→ ExecuteAttackPayload（既有）
    //        → SkillPayloadExecutor.ExecutePayloads → switch case LaunchProjectile
    //        → **本类 Execute(ctx, payload)**
    //             ① ctx.HitWasRanged ⇒ 静默跳过（弓/弩/法杖/投掷矛只吃附伤；spec §3.2.5，判据单源在 Core）
    //             ② 解析方向码（`auto` = 动作映射表 MeleeQiMapRules；显式码直接用、零动作读取）
    //             ③ 几何 = Core SkillQiGeometryRules.ResolveShots（宿主只喂事实）
    //             ④ 限流闸：本次命中事件已发射 ≥ MaxLaunchesPerHit(=4) ⇒ 跳过 + 一次性警告
    //                （帽额按**发群**记：普通方向每发 1 额，环形 R 整道环 1 额 —— Core CapCostOfShot 单源）
    //             ⑤ 逐发 DdPrimitiveProjectile.SpawnLaunched(...)，成功后按发群帽额累加 ctx.LaunchesThisHit
    //   [弹体命中] 既有 OnHitCharacter → ExecutePayloads(子伤害计划) → ExecuteDamage（既有全链）
    //
    // 关键纪律：
    //   * 发射发生在**命中钩子同步栈内**（与附伤同一帧）；空砍不发射、不扣次（既有语义自然成立）。
    //   * 弹体伤害走**子伤害计划**（SkillLaunchPlanRules 合成 ⇒ 只有单 Damage 块），绝不重放载体计划（递归）。
    //   * 子计划来源两条：赋能语境取 SkillEmpowerPayloadRegistry 的**加载期预编译**结果；
    //     通用语境按 (skillId, payloadIndex, RawParams 原文引用) 缓存，失效点挂既有 ClearSemanticsCache。
    //   * 零第二份几何/零第二份弹体实现：几何在 Core，弹体走 DdPrimitiveProjectile.SpawnLaunched。
    //   * 方向 `auto` = 动作 → 方向映射表（S3 起）：主源事实走 MeleeActionTracker（命中栈内读），
    //     解析规则走 Core MeleeQiMapRules.ResolveWithCapture（含 1.5s 捕获时效窗）；本类不算任何方向。
    // ============================================================================================

    /// <summary>`launch_projectile` 的宿主执行入口（单入口；执行器 switch 只调这里）。</summary>
    public static class SkillLaunchProjectileRuntime
    {
        /// <summary>通用语境子计划缓存：key = skillId#payloadIndex，条目带**源引用比对**（改参数/重编译自动失效）。</summary>
        private sealed class ChildEntry
        {
            public SkillParamMap Source;
            public SkillPrimitivePlan Plan;
            public string Error;
            public bool Attempted;
        }

        private static readonly Dictionary<string, ChildEntry> s_childCache =
            new Dictionary<string, ChildEntry>(StringComparer.Ordinal);   // 与注册表 SkillEmpowerRules 同口径：skill id 是 wire 值，大小写敏感

        /// <summary>说人话日志去重槽（同一桩问题只吵一次；仿仓内 s_warnedPrefab 口径）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>子计划缓存条目数（自检/性能预算用；与 PayloadSemanticsCache.Count 同口径）。</summary>
        public static int ChildPlanCacheCount { get { return s_childCache.Count; } }

        /// <summary>清子计划缓存 + 日志去重槽（挂既有 <see cref="SkillPayloadExecutor.ClearSemanticsCache"/>）。</summary>
        public static void ClearCache()
        {
            s_childCache.Clear();
            // 日志去重槽也要复位：退世界/重载后同一桩问题应能再报一次（否则新会话里第一次故障永远静音）
            s_warned.Clear();
        }

        /// <summary>
        /// 执行一个 `launch_projectile` 效果块。返回**实际发射**的弹体数（0 = 未发射，含各种有理由的跳过）。
        /// <paramref name="payload"/> 必须来自 <c>ctx.Plan.Payloads</c>（下标由本类自行定位，供缓存键与日志）。
        /// </summary>
        public static int Execute(SkillExecutionContext ctx, PayloadPlan payload)
        {
            if (ctx == null || ctx.Caster == null || ctx.Plan == null || payload == null) return 0;
            if (payload.Kind != SkillPayloadKind.LaunchProjectile) return 0;

            // ① 远程命中闸（spec §3.2.5）：判据 = hit.m_ranged 的逐击事实（由赋能钩子透传，S3 已接线；
            //    缺省 false ⇒ 非赋能语境不闸，发射语义由技能自身决定）。判据单源在 Core，宿主只调它。
            if (MeleeQiMapRules.IsRangedHitExcluded(ctx.HitWasRanged)) return 0;

            int index = IndexOfPayload(ctx.Plan, payload);

            // 限流计数作用域（spec §3.1.7 / S3 裁决）：赋能命中语境由赋能钩子**每击清零一次**、多赋能共享
            // 同一计数 ⇒ 总帽 MaxLaunchesPerHit。通用语境（本计划不是赋能载体）没有「命中事件」概念，
            // 按**本 launch 块**重置 —— 否则引导类技能跨脉冲累计到 4 发后永久停发（S2 的批入口清零已移除）。
            // melee-qi 切片 C（spec §8.6）：swing_launch 的 Stop 钩子也带「事件」概念（一次 Stop = 一次发射事件），
            // 但它传进来的计划同样不是 empower 载体 ⇒ 必须靠 ctx.LaunchCountShared 跳过按块重置，
            // 否则每窗口/每块各自满额 4，共享帽失效（变异 M10 的判红出口）。
            if (!ctx.LaunchCountShared
                && !ReferenceEquals(SkillEmpowerPayloadRegistry.PlanOf(SkillId(ctx)), ctx.Plan))
            {
                ctx.LaunchesThisHit = 0;
            }

            // ② 参数包（越界钳边界 / 脏值打 Dirty / 缺省取契约值）
            SkillLaunchParams launch = SkillLaunchParams.Parse(payload.RawParams);
            if (launch.Dirty)
            {
                WarnOnce("dirty#" + SkillId(ctx) + "#" + index,
                    "launch_projectile 参数含脏值（NaN/±Inf/负值/闭集外枚举），本块拒绝发射（中性，不回落 0/不限）："
                    + SkillLaunchPlanRules.Describe(launch));
                return 0;
            }

            // ②'' 造型 prefab 白名单外（spec §3.1.11）：**不拒发射**，回退程序化造型 + 说一次人话
            if (launch.HasRejectedPrefab)
            {
                WarnOnce("prefab#" + SkillId(ctx) + "#" + launch.PrefabRaw,
                    "launch_projectile 的 prefab='" + launch.PrefabRaw + "' 不在原版投射物白名单里（本版本取不到），"
                    + "已回退程序化剑气造型（不拒发射）。");
            }

            // ②' 方向码：显式码直接用（**零动作读取**）；`auto` = 动作事实 → 映射表（S3）
            string wire = launch.Direction;
            if (string.Equals(wire, SkillLaunchParams.DirectionAuto, StringComparison.Ordinal) || string.IsNullOrEmpty(wire))
            {
                wire = ResolveAutoWire(ctx);
            }
            string code = SkillQiGeometryRules.ResolveCode(wire);

            // ④' 子伤害计划（赋能语境 = 加载期预编译；通用语境 = 带源引用比对的缓存）
            SkillPrimitivePlan child;
            string childError;
            if (!ResolveChildPlan(ctx, payload, index, launch, out child, out childError))
            {
                WarnOnce("child#" + SkillId(ctx) + "#" + index,
                    "launch_projectile 的子伤害计划不可用，本块不发射：" + (childError ?? "未知原因"));
                return 0;
            }

            // ③ 几何（Core 纯函数；出生点一律身体中心 = 脚底 + 腰部 + 水平前向×0.9m，不吃手骨骼/视线）
            QiGeometryInput input = CaptureGeometry(ctx, launch);
            QiShot[] shots = SkillQiGeometryRules.ResolveShots(code, input);
            if (shots == null || shots.Length == 0) return 0;

            int launched = 0;
            for (int i = 0; i < shots.Length; i++)
            {
                // ④ 限流闸（spec §3.1.7）：单次命中事件内 launch 总发射数封顶；超出按确定性顺序跳过。
                //    帽额按**发群**记账（Core 单源 CapCostOfShot）：环形 R 的一整道环 = 一发，只有第 0 个弹体
                //    占 1 个额、其余 0 个额（2026-12-05 端内实证：8 发环被 4 发帽截成「首发=4/8」半圈）。
                //    0 额弹体不再过闸 —— 否则「已用 3 个额 + 一道环」会在第 2 个弹体上被闸掉，环又只剩半圈。
                int capCost = SkillQiGeometryRules.CapCostOfShot(code, i);
                if (capCost > 0 && !SkillQiGeometryRules.CanLaunchMore(ctx.LaunchesThisHit))
                {
                    WarnOnce("cap#" + SkillId(ctx),
                        "单次命中内的剑气发射数已达上限 " + SkillLaunchParams.MaxLaunchesPerHit
                        + " 发，余下的 launch 块按顺序跳过（扣次已发生，如实登记；帽值可在 SkillLaunchParams.MaxLaunchesPerHit 调整）");
                    break;
                }

                QiShot shot = shots[i];
                Vector3 origin = new Vector3(shot.Ox, shot.Oy, shot.Oz);
                Vector3 forward = new Vector3(shot.Fx, shot.Fy, shot.Fz);
                Vector3 up = new Vector3(shot.Ux, shot.Uy, shot.Uz);
                // 扫掠起点（spec §3.3.2 第二道）：min_distance>0 ⇒ 最小距离圈上的点；否则旧胸口起点
                Vector3 sweepStart = ToVector3(SkillQiGeometryRules.ResolveSweepStart(input.Foot, shot.Forward, launch.MinDistance));

                if (DdPrimitiveProjectile.SpawnLaunched(ctx, child, origin, forward, up, launch, shot.RollDeg, sweepStart, wire, shot.SecondRollDeg))
                {
                    ctx.LaunchesThisHit += capCost;   // 环形整道环只记 1 额（见 ④）
                    launched++;
                }
            }

            if (launched > 0)
            {
                // 一次性人话日志（每个技能+方向码只报首次：剑气是逐击触发的，逐击 Info 会把日志刷成一片）
                WarnOnceInfo("fired#" + SkillId(ctx) + "#" + code,
                    SkillId(ctx) + " 剑气发射 code=" + code + " 首发=" + launched + "/" + shots.Length
                    + " " + SkillLaunchPlanRules.Describe(launch));
            }
            return launched;
        }

        // ---------------- 方向解析（auto）：动作事实 → 映射表 ----------------

        /// <summary>
        /// `direction=auto` 的唯一解析点（spec §3.2.2）：取动作事实（命中栈内主源 `m_currentAttack`
        /// + trigger 捕获辅源；S5a 未恢复 swing_launch 的实例级入口），
        /// 交 Core <see cref="MeleeQiMapRules"/> 解析成方向码，返回**小写 wire 值**（几何与造型都吃它）。
        /// 解析不到 ⇒ 兜底 H + 一次性日志（不拒发射）；捕获与计数拼名分歧 ⇒ 一次性对账日志（锤类取证观测点；
        /// 只有 `chainLevels > 1` 的武器存在「计数拼名」，无编号武器的裸名不参与对账 —— 判据在 Core 单源）。
        /// </summary>
        private static string ResolveAutoWire(SkillExecutionContext ctx)
        {
            MeleeAttackFact fact;
            // S5b 恢复老代码分支：挥砍触发的 Attack.Stop 钩子把本次 Attack 实例放进 ctx ⇒ 实例级入口
            // （不依赖原版 m_currentAttack 归空时序）；其余调用点缺省 null ⇒ 逐位走 TryReadLive
            // （S5a 命中链行为零漂移）。
            if (ctx.AttackInstance != null) MeleeActionTracker.TryReadInstance(ctx.AttackInstance, ctx.Caster, out fact);
            else MeleeActionTracker.TryReadLive(ctx.Caster, out fact);

            string source;
            string code = MeleeQiMapRules.ResolveWithCapture(
                fact.BaseName, fact.ChainLevels, fact.RandomAnims, fact.CainLevel0Based,
                fact.CapturedTrigger, fact.CapturedAge, out source);

            if (MeleeQiMapRules.IsFallbackSource(source))
            {
                WarnOnce("auto#" + SkillId(ctx) + "#" + (fact.BaseName ?? ""),
                    "launch_projectile 的 direction=auto 没能从动作解析出方向（base='" + (fact.BaseName ?? "")
                    + "' chainLevels=" + fact.ChainLevels + " randomAnims=" + fact.RandomAnims
                    + " cainLevel=" + fact.CainLevel0Based
                    + " capturedTrigger='" + (fact.CapturedTrigger ?? "") + "' fresh=" + (fact.CapturedFresh ? "1" : "0")
                    + "），本块按兜底 " + MeleeQiMapRules.FallbackCode + "（水平横斩）发射；"
                    + "要固定方向请显式写 direction=h/v/d/u/t/r/x。");
            }
            else if (string.Equals(source, MeleeQiMapRules.SourceCapture, StringComparison.Ordinal)
                     && MeleeQiMapRules.CaptureDisagreesWithChain(
                            fact.BaseName, fact.ChainLevels, fact.CainLevel0Based, fact.CapturedTrigger))
            {
                // spec §3.2.2 对账：捕获是「实际播了什么」的地面真值 ⇒ 以它为准；分歧本身要留痕（锤类取证靠它）。
                // chainLevels 必须一起喂给 Core：无编号武器（中键 `*_secondary` / 长枪 `spear_poke`）原版不发
                // 编号名 ⇒ 拿「基名 + 段号」去比只会得到假分歧（端内噪声，Core 判据侧已挡）。
                WarnOnceInfo("recon#" + SkillId(ctx) + "#" + (fact.BaseName ?? ""),
                    "动作对账分歧：捕获 trigger='" + (fact.CapturedTrigger ?? "") + "' ≠ 计数拼名='"
                    + (fact.BaseName ?? "") + fact.CainLevel0Based + "'，按捕获名解析 direction=" + code);
            }

            // 造型/弹体都吃 wire 值（小写）：auto→t 的直刺必须拿到枪尖网格（SpawnLaunched 的 tip 判据）
            return code.ToLowerInvariant();
        }

        // ---------------- 事实采集（宿主只读，几何在 Core） ----------------

        private static QiGeometryInput CaptureGeometry(SkillExecutionContext ctx, SkillLaunchParams launch)
        {
            Player caster = ctx.Caster;
            Vector3 foot = caster.transform.position;

            // 水平前向：兜底那一步也必须拍平（瞄准时 forward 带俯仰，直接当弹道方向会往地里扎）
            Vector3 fwd = caster.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < SkillQiGeometryRules.MinHorizontalSqrMagnitude) fwd = Vector3.forward;
            fwd.Normalize();

            // 视线（含俯仰）**不再采集**（2026-12-05 晚尘拍板：T 直刺改吃水平前向 ⇒ aim 的唯一消费者没了，
            // 见 docs/参数契约.md §18.9.9）：少一次 GetAimDir 读取，几何侧也不可能再被俯仰污染。

            Vector3 hand;
            bool hasHand = TryGetRightHand(caster, out hand);

            return new QiGeometryInput(
                new DdVec3(foot.x, foot.y, foot.z),
                new DdVec3(fwd.x, fwd.y, fwd.z),
                hasHand ? (DdVec3?)new DdVec3(hand.x, hand.y, hand.z) : null,
                SkillQiGeometryRules.WaistHeightMeters,
                SkillQiGeometryRules.DefaultRingRadiusMeters,
                launch != null ? launch.Count : SkillLaunchParams.DefaultRingCount);
        }

        /// <summary>
        /// 右手骨骼世界坐标。取不到（真身/兽形隐藏本体、非 humanoid、Animator 缺失）⇒ false。
        /// <para><b>已无几何消费者</b>（2026-12-05 端内拍板两项：先 H/V/D/U/X 改身体中心、再 T 统一）——
        /// 采集点保留为事实占位（零漂移），清理与 Core <see cref="QiGeometryInput.Hand"/> 同批做（§18.9.9）。</para>
        /// <para><b>不用 try/catch</b>：<c>GetVisual/GetComponentInChildren/GetBoneTransform</c> 对缺失组件都是
        /// 返回 null（Unity 既有约定），异常吞掉只能把「哪一步没拿到」一起吞掉——纯 null 守卫链把每条失败原因
        /// 都留在了可读的代码顺序里（也避开 Gate b 的无日志静默 catch 棘轮）。</para>
        /// </summary>
        private static bool TryGetRightHand(Character caster, out Vector3 hand)
        {
            hand = Vector3.zero;
            if (caster == null) return false;
            GameObject visual = caster.GetVisual();
            if (visual == null) return false;
            Animator animator = visual.GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return false;
            Transform bone = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (bone == null) return false;
            Vector3 p = bone.position;
            if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)) return false;
            hand = p;
            return true;   // 取不到骨骼 = 走回退原点，绝不因演出素材缺失而吞掉整发剑气
        }

        // ---------------- 子计划来源 ----------------

        private static bool ResolveChildPlan(
            SkillExecutionContext ctx, PayloadPlan payload, int index, SkillLaunchParams launch,
            out SkillPrimitivePlan plan, out string error)
        {
            plan = null;
            error = null;

            // 赋能语境：加载期已预编译（与 AttackPayloadPlan 同生命周期，定义重载随 ClearAll 作废）
            string skillId = SkillId(ctx);
            SkillPrimitivePlan carrier = SkillEmpowerPayloadRegistry.PlanOf(skillId);
            if (carrier != null && ReferenceEquals(carrier, ctx.Plan))
            {
                if (SkillEmpowerPayloadRegistry.TryGetLaunchChild(skillId, out plan) && plan != null) return true;
                error = "该赋能武装未登记 launch 子伤害计划（加载期编译失败，见构建诊断）";
                return false;
            }

            // 通用语境（非 empower 技能的 payloads 里写 launch 块）：按 (skillId, payloadIndex, RawParams) 缓存
            string key = skillId + "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SkillParamMap source = payload.RawParams ?? SkillParamMap.Empty;
            ChildEntry cached;
            if (s_childCache.TryGetValue(key, out cached) && cached != null && cached.Attempted
                && ReferenceEquals(cached.Source, source))
            {
                plan = cached.Plan;
                error = cached.Error;
                return plan != null;
            }

            var entry = new ChildEntry { Source = source, Attempted = true };
            var template = new ActiveSkillRowV2
            {
                SkillId = skillId,
                DmgScale = ctx.Plan.DmgScale,
                Line = 0
            };
            SkillPrimitivePlan compiled;
            string compileError;
            if (SkillLaunchPlanRules.TryCompileChildPlan(
                    launch, source, template, ctx.Plan.Extras, out compiled, out compileError))
            {
                entry.Plan = compiled;
            }
            else
            {
                entry.Error = compileError;
            }
            s_childCache[key] = entry;

            plan = entry.Plan;
            error = entry.Error;
            return plan != null;
        }

        // ---------------- 辅助 ----------------

        private static int IndexOfPayload(SkillPrimitivePlan plan, PayloadPlan payload)
        {
            if (plan == null || plan.Payloads == null) return -1;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (ReferenceEquals(plan.Payloads[i], payload)) return i;
            }
            return -1;
        }

        private static string SkillId(SkillExecutionContext ctx)
        {
            return ctx != null && ctx.Plan != null && !string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.SkillId : "?";
        }

        private static Vector3 ToVector3(DdVec3 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[LaunchQi] " + message);
        }

        /// <summary>非警告的一次性 info（发射成功摘要）；与 WarnOnce 共用去重槽，避免两套刷屏口径。</summary>
        private static void WarnOnceInfo(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[LaunchQi] " + message);
        }
    }
}
