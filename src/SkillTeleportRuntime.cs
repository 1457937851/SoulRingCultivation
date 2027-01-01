using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 他人传送所有者执行 RPC 的宿主层收口（M8-13c G3 · 工单 13 范围 5）。
    ///
    /// 通路（设计提案 §4.1）：施法者客户端 →（上行 <c>DdTeleportTargetsRequest</c>）服务器校验 →
    /// （下行 <c>DdTeleportTargetsDeliver</c>）目标 owner 客户端 → 本地执行；服务器拒绝时可选回执
    /// <c>DdTeleportTargetsResult</c> 给施法者（<see cref="SkillCastFailure.ServerRejected"/> 人话）。
    ///
    /// 为什么是「目标 owner 客户端执行」而不是「服务器执行」：Valheim 的位置权威在 owner 客户端，
    /// 服务器没有强制位移能力（13b2 已写死在 <see cref="SkillDashAuditRules"/> 序言）。玩家目标走原版
    /// <c>Player.TeleportTo(pos, rot, distant:true)</c>（跨区加载/落地吸附/环境切换全由原版处理），
    /// 生物目标没有原版传送通路（<c>Character.TeleportTo</c> 基类恒 false），只能由该生物 ZDO 的 owner
    /// 客户端写 transform（<see cref="SkillDashSweep.MoveCharacterSafely"/>，写入会被 ZDO 同步出去）。
    ///
    /// 三分支（提案 §4.3，缺一不可）：
    /// <list type="bullet">
    /// <item><b>单机</b>（<c>GetPeerConnections() &lt;= 0</c>）：零包——目标集合里玩家只有自己（被跳过），
    ///   生物恒由本机持有 ⇒ 本地执行，与 08 基线逐位不变。</item>
    /// <item><b>房主 = 施法者</b>：本地校验 → 直接扇出下行（无上行 RPC）。**不得**照抄
    ///   <c>RPC_DashAudit</c> 的 <c>!IsServer() return</c> 早退——房主拉队友必须生效（反向断言锁在 xUnit）。</item>
    /// <item><b>客机 = 施法者</b>：上行 Request → 房主校验 → 扇出 Deliver（主路径）。</item>
    /// </list>
    /// 目标端四门（顺序固定）：① 收包只认服务器 peer（安全底线，漏掉 = 整片白做）→ ② 目标匹配 →
    /// ③ 定义本地可解析（否则去重日志 + 丢弃）→ ④ 落点本地复检（08 同一扫掠函数，偏差 &gt; 1m 拒）。
    /// </summary>
    public static class SkillTeleportRuntime
    {
        /// <summary>目标端「定义缺失」的日志去重（同一条定义只提一句，仿 RPC_SkillCastVisualEx）。</summary>
        private static readonly HashSet<string> s_missingTeleportDefs = new HashSet<string>(StringComparer.Ordinal);

        // M8-14：上行请求 per-peer 限速（3 次/10s，L3' 上行口缺口补齐；滑窗单源 SkillRateLimitRules）
        private static readonly Dictionary<long, SkillRateLimitWindow> s_peerRequestWindows =
            new Dictionary<long, SkillRateLimitWindow>();

        /// <summary>退出世界/断线清场（M8-14 G3 O2 部分接单：s_castTeleportMarkedAt 无退世界清场的债顺手还掉）。</summary>
        public static void ResetOnExitWorld()
        {
            s_missingTeleportDefs.Clear();
            s_castTeleportMarkedAt.Clear();
            s_peerRequestWindows.Clear();
        }

        /// <summary>
        /// P2-3（flash 闸门）：同一次施放（同一 <see cref="SkillExecutionContext"/> 实例）只允许发起一次他人传送。
        /// 依据：SkillPrimitiveRunner 每施放构造一次 ctx，引导/多段投送的每脉冲共享同一实例 ⇒ ctx 引用就是「每 cast 一次」
        /// 的稳定标识；短 TTL（10s）防引用集合随会话无限增长（清理在每次尝试时惰性进行）。
        /// </summary>
        private static readonly Dictionary<SkillExecutionContext, float> s_castTeleportMarkedAt =
            new Dictionary<SkillExecutionContext, float>();
        private const float CastTeleportTtlSeconds = 10f;

        /// <summary>标记本次施放已发起过他人传送；已标记过 ⇒ false（调用方直接返回，不再发包）。</summary>
        private static bool TryMarkCastTeleported(SkillExecutionContext ctx)
        {
            if (ctx == null) return false;
            float now = Time.time;
            var expired = new List<SkillExecutionContext>();
            foreach (var kv in s_castTeleportMarkedAt)
            {
                if (now - kv.Value > CastTeleportTtlSeconds) expired.Add(kv.Key);
            }
            for (int i = 0; i < expired.Count; i++)
            {
                s_castTeleportMarkedAt.Remove(expired[i]);
            }
            if (s_castTeleportMarkedAt.ContainsKey(ctx)) return false;
            s_castTeleportMarkedAt[ctx] = now;
            return true;
        }

        // ---------- 施法者侧入口（SkillPayloadExecutor 的 TeleportTargets 分支接线到这里） ----------

        /// <summary>
        /// <c>teleport_targets</c> 效果块执行：解落点（四态）→ G2 已探索（施法者 Minimap，D8 口径）→
        /// 落点扫掠 → 逐目标三分支发包。返回已发起的目标数。
        /// <para>目标集合里含施法者自己 ⇒ **跳过**（E1：自身位移归 08 的 <c>dash_move + destination_mode</c>
        /// 那条路，不重复实现），日志一句说明。</para>
        /// </summary>
        public static int ExecuteTeleportTargets(
            SkillExecutionContext ctx, PayloadPlan payload, IReadOnlyList<Character> targets)
        {
            if (ctx == null || ctx.Caster == null || payload == null || targets == null || targets.Count == 0) return 0;
            Player caster = ctx.Caster;
            if (caster.IsDead())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable, null);
                return 0;
            }
            // 骑乘/附着不放行（与 08 本体位移同一口径）
            if (caster.IsAttached() || caster.IsAttachedToShip())
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Attached, null);
                return 0;
            }
            // 27h 试放抑制口径：本体的持久位移在抑制态下不执行（对他人传送同样不发包，防预览惊动远端）
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster))) return 0;
            // P2-3（flash 闸门）：同一次施放（同一 ctx 实例）只允许发起一次他人传送——
            // 引导/多段投送每脉冲都会调 ExecutePayloads 且共享同一个 ctx，不去重会把队友反复拉走。
            if (!TryMarkCastTeleported(ctx)) return 0;

            // ① 目的地四态解析（唯一判据口，与 schema / lint 红同源）
            SkillParamMap map = payload.RawParams ?? SkillParamMap.Empty;
            string rawMode = map.GetRaw(SkillDisplacementRules.DestinationModeKey);
            SkillDestinationMode mode;
            string modeError;
            if (!SkillDisplacementRules.TryResolveTeleportDestinationMode(rawMode, out mode, out modeError))
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.InvalidParam, modeError);
                return 0;
            }

            // ② 落点解算（Core 纯函数 ResolveCastSidePlan：四态 + 扫掠需求 + 标记点回退）。
            //    flash 闸门 P1-1：不再走 08 自身位移的 ResolveTeleportDestination（那会把 to_caster 的落点
            //    「离施法者 0 米」当「原地」早退——但拉队友到自己身边本来就是落点=施法者位置）。
            Vector3 startPos = caster.transform.position;
            float configuredMax = TraversalRules.ResolveMaxDistance(
                ctx.Plan != null && ctx.Plan.Delivery != null ? ctx.Plan.Delivery.DashDistance : 0f);
            SkillTeleportCastSidePlan sidePlan = SkillTeleportRules.ResolveCastSidePlan(
                mode,
                new DdVec3(startPos.x, startPos.y, startPos.z),
                new DdVec3(ctx.Origin.x, ctx.Origin.y, ctx.Origin.z),
                new DdVec3(ctx.AimPoint.x, ctx.AimPoint.y, ctx.AimPoint.z),
                ctx.MapPoint.HasValue
                    ? (DdVec3?)new DdVec3(ctx.MapPoint.Value.x, ctx.MapPoint.Value.y, ctx.MapPoint.Value.z)
                    : null,
                configuredMax);
            Vector3 dest = new Vector3(sidePlan.Destination.X, sidePlan.Destination.Y, sidePlan.Destination.Z);

            // flash 闸门 P1-1：标记点回退不再静默——复用 08 单源人话常量提一句
            if (sidePlan.MarkedPointFallback)
            {
                DouluoPlugin.ShowMsg(SkillDisplacementRules.MarkedPointFallbackNotice);
            }

            // ③ G2 已探索（D8 = 施法者探索为准；判不了就放行）。载荷刻意不带 explored：
            //   探索数据只存在于施法者客户端本地，服务器验不了——带一个不验的字段 = 制造假校验。
            bool explored;
            bool known = TraversalRuntime.TryIsAreaExplored(dest, out explored);
            if (SkillDisplacementRules.ShouldRejectUnexplored(true, known, explored))
            {
                SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Unexplored, null);
                return 0;
            }

            // ④ 落点合法性（0.5m 步进扫掠，08 同一函数）。flash 闸门 P1-1：只在
            //    to_aim_point / to_marked_point 扫（落点可能进墙/水/跨域）；to_caster / to_origin
            //    落点 = 施法者脚下 / 施法起点 = 已知安全点 ⇒ safe = dest 不扫掠。
            Vector3 safe = dest;
            if (sidePlan.RequireCasterSweep)
            {
                Vector3 flat = dest - startPos;
                flat.y = 0f;
                float wanted = flat.magnitude;
                float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
                float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
                safe = TraversalRuntime.ResolveSafeGroundedDestination(
                    caster, startPos, flat.normalized, wanted, charRadius, charHeight);
                float moved = SkillTeleportRules.HorizontalDistance(safe.x - startPos.x, safe.z - startPos.z);
                if (moved < SkillDisplacementRules.MinTravelDistanceMeters)
                {
                    SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.Blocked, null);
                    return 0;
                }
            }

            // ⑤ 逐目标三分支（自己在集合里 ⇒ 跳过；重复目标去重；敌/友分档数量钳制 + 结构硬顶双防线）
            string skillId = ctx.Plan != null ? ctx.Plan.SkillId : "";
            string modeWire = SkillDisplacementRules.ToWire(mode);
            int affected = 0;
            int skipped = 0;
            int enemyAffected = 0;
            int friendlyAffected = 0;
            var govLimits = SkillGovernanceConfig.Limits();
            var sentIds = new HashSet<ZDOID>();
            for (int i = 0; i < targets.Count && affected < SkillTeleportRules.MaxTargetsPerCast; i++)
            {
                Character t = targets[i];
                if (t == null || t.IsDead()) continue;
                if (t == caster)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[Coop] teleport_targets 跳过施法者自己（自身位移归 dash_move + destination_mode）");
                    }
                    continue;
                }
                // M8-14：敌/友数量分档（尘拍板：敌军 3 / 友军 8；结构硬顶 16 仍在循环条件里兜底）。
                // 敌军 = IsHostileEnemy（生物非驯服 / 玩家 PvP 双开）；上限 0 = 该档不限。
                bool isEnemy = SkillTargetSnapshot.IsHostileEnemy(caster, t);
                int tierCap = isEnemy ? govLimits.EnemyTeleportMaxTargets : govLimits.FriendlyTeleportMaxTargets;
                if (tierCap > 0 && (isEnemy ? enemyAffected : friendlyAffected) >= tierCap)
                {
                    skipped++;
                    continue;
                }
                // flash 闸门 P1-1：「已经在原地」是**逐目标**判定（目标离落点 &lt; 0.3m ⇒ 跳过，不弹
                // AlreadyThere 错人话——那原是「落点离施法者近」的错误全局早退）
                Vector3 tPos = t.transform.position;
                float toDest = SkillTeleportRules.HorizontalDistance(dest.x - tPos.x, dest.z - tPos.z);
                if (toDest < SkillDisplacementRules.MinTravelDistanceMeters)
                {
                    skipped++;
                    continue;
                }
                ZDOID zdoid = t.GetZDOID();
                if (zdoid.IsNone() || !sentIds.Add(zdoid)) continue;

                if (IsLocalAuthority())
                {
                    // 房主 / 单机：本地权威校验 → 直接扇出（房主拉队友必须生效，不做 IsServer 早退）
                    SkillTeleportResult rejected = ServerEvaluateAndFanout(
                        caster, skillId, modeWire, startPos, safe, zdoid.UserID, zdoid.ID, 0L);
                    if (rejected != null)
                    {
                        SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.ServerRejected,
                            SkillTeleportRules.DescribeReason((int)rejected.ReasonCode,
                                rejected.ReasonCode == SkillTeleportReasonCode.TooFar
                                    ? SkillTeleportRules.ComposeMetersDetail(rejected) : null));
                        continue;
                    }
                }
                else
                {
                    // 客机：上行请求（serverPeerId == 0 ⇒ 不发：InvokeRoutedRPC 对 0L 会本地自派发 + 全员广播）
                    if (!SendRequest(skillId, modeWire, startPos, safe, zdoid.UserID, zdoid.ID)) continue;
                }
                affected++;
                if (isEnemy) enemyAffected++; else friendlyAffected++;
            }
            if (skipped > 0 && DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Coop] teleport_targets 跳过 " + skipped + " 个已在落点的目标");
            }
            return affected;
        }

        /// <summary>本机是否处于「本地权威」位（单机恒 true；P2P 房主 true；客机 false）。</summary>
        private static bool IsLocalAuthority()
        {
            if (ZNet.instance == null) return true;
            if (ZNet.instance.GetPeerConnections() <= 0) return true;
            return ZNet.instance.IsServer();
        }

        private static bool SendRequest(string skillId, string modeWire, Vector3 from, Vector3 dest, long targetUser, long targetId)
        {
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return false;
            try
            {
                ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
                long serverPeerId = serverPeer != null ? serverPeer.m_uid : 0L;
                // 拿不到服务器 peer 就不发：ZRoutedRpc.Everybody == 0L，InvokeRoutedRPC 对 0L 会退化广播
                if (serverPeerId == 0L) return false;
                string text = SkillTeleportTargetsPayload.Serialize(
                    skillId, modeWire, from.x, from.y, from.z, dest.x, dest.y, dest.z, targetUser, targetId);
                var pkg = new ZPackage();
                pkg.Write(text);
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, CoopSyncManager.RpcTeleportTargetsRequest, pkg);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets request failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// **可复用的他人位移请求入口**（C 波 · S5 · C4，规格 m21）：只发包，**不等待、不执行本地位移**。
        /// <para>单一消费点：王车易位的友军分支两调（`TraversalRuntime.ExecuteSwap` 的友军路径）。
        /// 实现逐位复用上面三个分支：单机/房主 ⇒ <see cref="ServerEvaluateAndFanout"/>（本地判定后扇出），
        /// 客机 ⇒ <see cref="SendRequest"/>（上行服务器）；**不得**在调用方自己拼包或直发 Deliver——
        /// Deliver 门 1 只认服务器 peer（`OnRpcDeliver`），客户端直发必被丢。</para>
        /// <para>返回值语义（与规格 §4.2 的两档一一对应）：</para>
        /// <list type="bullet">
        /// <item><c>true</c> = 已扇出/已上行 ⇒ 调用方继续动本体；目标端同意/复检结果拿不到回执（**档 B**，A12 取 (a)）。</item>
        /// <item><c>false</c> + <paramref name="rejected"/> 非 null = 本地权威侧（服务器视角）拒了 ⇒ **谁也別动**（档 A）。</item>
        /// <item><c>false</c> + <paramref name="rejected"/> 为 null = 根本发不出去（无 ZDOID / 无 peer / 试放抑制）⇒ **谁也別动**。</item>
        /// </list>
        /// <para>试放抑制在这里再判一道：远端玩家的位置不归本机权威，预览里更不能惊动队友（与 P0-3 的「持久位移全抑制」同口径）。</para>
        /// </summary>
        internal static bool RequestTargetMove(
            Player caster, Player target, Vector3 dest, string skillId, string modeWire, out SkillTeleportResult rejected)
        {
            rejected = null;
            if (caster == null || target == null || target.IsDead()) return false;
            // 27h 试放口径：本体的持久位移在抑制态下不执行（对他人位移同样不发包，防预览惊动远端）
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster))) return false;

            ZDOID zdoid = target.GetZDOID();
            if (zdoid.IsNone())
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Coop] RequestTargetMove 目标无有效 ZDOID，不投递");
                return false;
            }

            Vector3 from = caster.transform.position;
            if (IsLocalAuthority())
            {
                rejected = ServerEvaluateAndFanout(caster, skillId, modeWire, from, dest, zdoid.UserID, zdoid.ID, 0L);
                if (rejected == null) return true;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Traversal] 目标位移请求被拒 " + rejected.ReasonCode
                        + " skill=" + skillId + " 报文 " + rejected.TargetDistanceMeters.ToString("0.##")
                        + "m / 授权 " + rejected.AuthorizedMeters.ToString("0.##") + "m：" + rejected.Reason);
                }
                return false;
            }
            // 客机：上行 Request（拿不到服务器 peer 时 SendRequest 返回 false ⇒ 调用方谁也别动）
            return SendRequest(skillId, modeWire, from, dest, zdoid.UserID, zdoid.ID);
        }

        // ---------- 服务器侧（上行 Request 的接收方；房主本地路径也走同一校验） ----------

        /// <summary>RPC 薄壳入口：只可能由服务器处理（客机上行）。</summary>
        public static void OnRpcRequest(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null || ZNet.instance == null || !ZNet.instance.IsServer()) return;

                // M8-14：上行口限速（L3'）——每玩家按 cfg 的请求速率（默认 8 次/10s）；
                // mp-client-restrict-relax（R5）：超限不再静默丢弃，回一条人话回执（施法者看到「传送请求过于频繁，请稍后再试」）。
                // 房主本地路径（IsLocalAuthority → ServerEvaluateAndFanout 直调）不经过本口（本地手感不受限）。
                SkillRateLimitWindow window;
                if (!s_peerRequestWindows.TryGetValue(sender, out window)) window = null;
                var limits = SkillGovernanceConfig.Limits();
                if (!SkillRateLimitRules.Admit(ref window, Time.time, limits.TeleportRequestsPerWindow, limits.TeleportRequestWindowSeconds))
                {
                    s_peerRequestWindows[sender] = window;
                    DdGovernanceAudit.Log("teleport_request_rejected", "-", "peer:" + sender, "-", "rate_limited",
                        "传送请求超过 " + limits.TeleportRequestsPerWindow + " 次 / " + limits.TeleportRequestWindowSeconds + " 秒");
                    SendResult(sender, new SkillTeleportResult
                    {
                        ReasonCode = SkillTeleportReasonCode.RateLimited,
                        Reason = "rate_limited",
                    });
                    return;
                }
                s_peerRequestWindows[sender] = window;

                SkillTeleportTargetsData data;
                string error;
                if (!SkillTeleportTargetsPayload.TryParse(pkg.ReadString(), out data, out error))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 请求包不可用，已丢弃：" + (error ?? ""));
                    return;
                }

                // 施法者身份 = FindPlayerByPeer(sender)（不信载荷自称——载荷里根本没有 caster 字段）
                Player caster = CoopSyncManager.FindPlayerByPeer(sender);
                if (caster == null || caster.IsDead()) return;

                Vector3 from = new Vector3(data.FromX, data.FromY, data.FromZ);
                Vector3 dest = new Vector3(data.ToX, data.ToY, data.ToZ);
                SkillTeleportResult rejected = ServerEvaluateAndFanout(
                    caster, data.SkillId, data.Mode, from, dest, data.TargetUser, data.TargetId, sender);
                if (rejected != null)
                {
                    // 拒绝有日志（仿 RPC_DashAudit：skillId / peer / 米数 / ReasonCode）
                    DouluoPlugin.Log.LogWarning("[Coop] 传送请求被服务器拒绝 " + rejected.ReasonCode
                        + " peer=" + sender + " skill=" + data.SkillId + " 报告 "
                        + rejected.TargetDistanceMeters.ToString("0.##") + "m / 授权 "
                        + rejected.AuthorizedMeters.ToString("0.##") + "m（上限 "
                        + rejected.LimitMeters.ToString("0.##") + "m）：" + rejected.Reason);
                    SendResult(sender, rejected);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_TeleportTargetsRequest failed: " + e.Message);
            }
        }

        /// <summary>
        /// 服务器权威校验 + 扇出（房主本地路径与客机上行共用同一实现）。
        /// 返回 null = 已放行并扇出；非 null = 被拒（调用方负责人话反馈 / 回执）。
        /// <para>flash 闸门 P2-1：距离与跨域判定**必须用服务器视角的施法者位置**（<paramref name="caster"/> 由
        /// FindPlayerByPeer 还原），不得用载荷自报的 <paramref name="from"/>——改过的客户端把 from 填成 dest
        /// 即可让距离×1.25 与跨域两道判定同时失效；from 仅保留给日志/审计与下行 Deliver 载荷。
        /// 容差：服务器侧施法者位置是 owner 同步值，有 RTT 滞后（10m/s×0.2s≈2m）；1.25 倍余量对 ≥8m 定义足够
        /// 覆盖；≤2m 小位移定义可能因滞后误拒——接受该误拒概率（他人传送不是逐帧操作，误拒只丢一次请求）。</para>
        /// </summary>
        private static SkillTeleportResult ServerEvaluateAndFanout(
            Player caster, string skillId, string modeWire, Vector3 from, Vector3 dest,
            long targetUser, long targetId, long sender)
        {
            SkillPrimitivePlan plan = null;
            bool hasPlan = !string.IsNullOrEmpty(skillId)
                && SkillPrimitiveRunner.TryGetPlan(skillId, out plan) && plan != null;

            // ④ 目标归属：服务器视角解析出 Character + targeting 过滤类别闸（不要求「必须友好」）
            Character target = ResolveTargetOnServer(targetUser, targetId);
            bool visible = target != null && !target.IsDead() && TargetVisibleByFilter(caster, target, plan);

            // ①②③④ 纯判定（上限只由服务器定义算；载荷不带上限）。P2-1：reported / 跨域起点用服务器真值。
            Vector3 casterServerPos = caster.transform.position;
            float reported = SkillTeleportRules.HorizontalDistance(
                dest.x - casterServerPos.x, dest.z - casterServerPos.z);
            // M8-14（G4 敌友分档）：四硬判定全过后追加分档距离（敌 15m / 友 40m，同一 limits 表）。
            bool enemyTarget = SkillTargetSnapshot.IsHostileEnemy(caster, target);
            SkillTeleportResult result = SkillTeleportRules.EvaluateGoverned(
                plan, reported, Character.InInterior(casterServerPos), Character.InInterior(dest), visible,
                enemyTarget, SkillGovernanceConfig.Limits());
            if (result.Verdict == SkillTeleportVerdict.Rejected) return result;

            // 放行 ⇒ 扇出（目标 = 房主本人 / 本机持有的生物 ⇒ 本地执行，不给自己发 RPC）
            DeliverToOne(skillId, modeWire, from, dest, target, targetUser, targetId);
            return null;
        }

        /// <summary>服务器视角按 ZDOID 解析目标 Character（玩家优先 GetAllPlayers，再 FindInstance）。</summary>
        private static Character ResolveTargetOnServer(long targetUser, long targetId)
        {
            var zdoid = new ZDOID(targetUser, (uint)targetId);
            if (zdoid.IsNone()) return null;
            var players = Player.GetAllPlayers();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p != null && !p.IsDead() && p.GetZDOID() == zdoid) return p;
                }
            }
            if (ZNetScene.instance == null) return null;
            GameObject go = ZNetScene.instance.FindInstance(zdoid);
            return go != null ? go.GetComponent<Character>() : null;
        }

        /// <summary>
        /// 目标归属复核：目标必须在该定义 targeting 过滤的**可见集合内**（creature_filter / include_players
        /// 类别闸，复用 <see cref="SkillTargetQuery.FilterAdmitsTarget"/>——与查询路径同一实现，防两套判据漂移）。
        /// 定义查不到 ⇒ 一律不可见（此时上游已按 NoDefinition 拒，本函数只是别让 null plan 炸掉）。
        /// </summary>
        private static bool TargetVisibleByFilter(Player caster, Character target, SkillPrimitivePlan plan)
        {
            if (caster == null || target == null || plan == null || plan.Targeting == null) return false;
            Vector3 p = target.transform.position;
            float hp = target.GetHealthPercentage();
            if (hp < 0f) hp = 0f;
            if (hp > 1f) hp = 1f;
            var candidate = new TargetCandidate(
                target.GetInstanceID(),
                new DdVec3(p.x, p.y, p.z),
                SkillTargetSnapshot.IsHostileEnemy(caster, target),
                SkillTargetSnapshot.IsFriendlyTarget(caster, target),
                target is Player,
                target.IsTamed(),
                hp,
                target.GetLevel(),
                SkillTargetSnapshot.MapFaction(target.GetFaction()));
            return SkillTargetQuery.FilterAdmitsTarget(plan.Targeting, candidate);
        }

        /// <summary>放行后的扇出：玩家按 peer 单播 / 生物按 ZDO owner 单播；本机持有的直接本地执行。</summary>
        private static void DeliverToOne(
            string skillId, string modeWire, Vector3 from, Vector3 dest,
            Character target, long targetUser, long targetId)
        {
            if (target == null || target.IsDead()) return;

            if (target is Player p)
            {
                // 目标 = 服务器本地玩家（房主本人）⇒ 直接本地执行，不给自己发 RPC
                if (p == Player.m_localPlayer)
                {
                    ApplyTeleportToLocalPlayer(p, skillId, dest);
                    return;
                }
                long peer = CoopSyncManager.PeerIdOf(p);
                if (peer == 0L)
                {
                    DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 目标玩家 peer 解析失败（0），不投递");
                    return;
                }
                SendDeliver(peer, skillId, modeWire, from, dest, targetUser, targetId);
                return;
            }

            // 生物：位置写入必须发生在 ZDO owner 客户端（RouteEnemyTaunt 同款路由）
            var nv = target.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid())
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 目标生物无有效 ZNetView，不投递");
                return;
            }
            long owner = nv.GetZDO().GetOwner();
            if (owner == 0L)
            {
                // 无权威方：写谁都会被 owner 下一帧覆盖（远区生物可能拉不动，不猜）
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 目标生物无 owner（0），不投递");
                return;
            }
            if (owner == ZNet.GetUID())
            {
                // 服务器自己持有 ⇒ 本地执行（跳过目标端鉴权——不发包）
                ApplyTeleportToLocalCreature(target, dest);
                return;
            }
            SendDeliver(owner, skillId, modeWire, from, dest, targetUser, targetId);
        }

        private static void SendDeliver(
            long peerId, string skillId, string modeWire, Vector3 from, Vector3 dest,
            long targetUser, long targetId)
        {
            if (ZRoutedRpc.instance == null) return;
            try
            {
                string text = SkillTeleportTargetsPayload.Serialize(
                    skillId, modeWire, from.x, from.y, from.z, dest.x, dest.y, dest.z, targetUser, targetId);
                var pkg = new ZPackage();
                pkg.Write(text);
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, CoopSyncManager.RpcTeleportTargetsDeliver, pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets deliver failed: " + e.Message);
            }
        }

        // ---------- 目标端（Deliver 接收方；四门固定顺序） ----------

        /// <summary>
        /// RPC 薄壳入口：目标 owner 客户端执行。**门 1（安全底线）**：只认服务器 peer
        /// （照抄 <c>RPC_DashRecall</c> 的写法），且必须早于任何执行调用（xUnit 顺序锁）。
        /// </summary>
        public static void OnRpcDeliver(long sender, ZPackage pkg)
        {
            try
            {
                // 门 1：发送者必须是服务器 peer，否则丢弃。不加这道校验，任何 peer 都能把任何人传到任意坐标。
                if (ZNet.instance == null) return;
                ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
                if (serverPeer == null || sender != serverPeer.m_uid) return;

                if (pkg == null) return;
                SkillTeleportTargetsData data;
                string error;
                if (!SkillTeleportTargetsPayload.TryParse(pkg.ReadString(), out data, out error))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 投递包不可用，已丢弃：" + (error ?? ""));
                    return;
                }

                // 门 2：目标匹配（ZDOID 才是实体身份；对不上就丢弃，不猜）
                var want = new ZDOID(data.TargetUser, (uint)data.TargetId);
                Player local = Player.m_localPlayer;
                Character target = null;
                bool isLocalPlayer = false;
                if (local != null && local.GetZDOID() == want)
                {
                    target = local;
                    isLocalPlayer = true;
                }
                else if (ZNetScene.instance != null)
                {
                    GameObject go = ZNetScene.instance.FindInstance(want);
                    target = go != null ? go.GetComponent<Character>() : null;
                }
                if (target == null || target.IsDead()) return;

                // 门 3：skillId 本地可解析（定义库 / 执行计划任一命中；否则去重日志一句 + 丢弃，不猜别的技能）
                if (!HasLocalDefinition(data.SkillId))
                {
                    if (s_missingTeleportDefs.Add(data.SkillId))
                    {
                        DouluoPlugin.Log.LogInfo("[Coop] 远端传送请求的技能「" + data.SkillId
                            + "」定义不在本机 → 丢弃（不执行、不猜别的技能）");
                    }
                    return;
                }

                // 门 3.5（M8-14 G4 同意机制，G3 留空位）：只在目标为**本机玩家**时询问
                // （敌军/生物吃钳制不走同意，D9 口径）。两档零换包：默认接受、每人 BindLocal 可设拒绝；
                // 拒绝路径 = 目标本人提示 + 审计 + 丢弃（施法者无回执——零新 RPC 的诚实代价）。
                // caster 身份在两档设计下不消费（「仅好友/白名单」才需要 caster 进载荷 = 协议变更 = 换包，归 G4-b）。
                if (isLocalPlayer)
                {
                    var consent = CoopSyncManager.TeleportConsentCheck;
                    if (consent != null && !consent(null, local, data.SkillId))
                    {
                        DouluoPlugin.ShowMsg("有人想用「" + data.SkillId + "」把你传送走，已按你的设置拒绝");
                        DouluoPlugin.Log.LogInfo("[Coop] TeleportTargets 目标玩家已按本人设置拒绝被传送，丢弃（skill="
                            + data.SkillId + "）");
                        DdGovernanceAudit.Log("teleport_consent_declined", "-", "本机玩家", data.SkillId, "consent_declined",
                            "目标玩家设置拒绝被传送");
                        return;
                    }
                }

                // 门 4：落点本地复检（目标客户端已加载区块是唯一真值：08 同一扫掠函数；
                // 结果与请求落点水平偏差 > 容差（缺省 1m；`swap_caster` 放宽到 2.5m）或位移过小 ⇒ 拒 + 日志，不静默落地）
                Vector3 dest = new Vector3(data.ToX, data.ToY, data.ToZ);
                Vector3 safeDest;
                if (!LocalRecheckPasses(target, dest, data.Mode, out safeDest))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 目标端落点复检未过，丢弃（skill="
                        + data.SkillId + " target=" + want + "）");
                    return;
                }

                if (isLocalPlayer) ApplyTeleportToLocalPlayer(local, data.SkillId, safeDest);
                else ApplyTeleportToLocalCreature(target, safeDest);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_TeleportTargetsDeliver failed: " + e.Message);
            }
        }

        private static bool HasLocalDefinition(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            if (SkillForgeLibraryStore.Find(skillId) != null) return true;
            SkillPrimitivePlan plan;
            return SkillPrimitiveRunner.TryGetPlan(skillId, out plan) && plan != null;
        }

        /// <summary>落点本地复检：目标当前位置 → 请求落点的 0.5m 步进扫掠；偏差 > 容差或位移过小 ⇒ false。</summary>
        /// <param name="modeWire">
        /// 本包的 mode 线名（C 波 · S5 · C4 / 规格 m20）。**只影响漂移容差一个数**：
        /// <see cref="SkillTeleportRules.SwapDeliverMode"/>（友军换位）放宽到
        /// <see cref="SkillTeleportRules.SwapCasterDriftToleranceMeters"/>（2.5m），其余 mode 逐位仍为 1m。
        /// 「可站扫掠」与「区块就绪」两道**不因 mode 放宽**（放宽成安全洞是拒绝掉的备选方案）。
        /// </param>
        private static bool LocalRecheckPasses(Character target, Vector3 dest, string modeWire, out Vector3 safeDest)
        {
            safeDest = target.transform.position;
            // P2-2（flash 闸门）：目标客户端未加载落点区块时扫掠第一步必然无地面 ⇒ 拒（远程拉人被静默吞，
            // 施法者侧无任何提示）。玩家目标**放行**：原版 Player.TeleportTo(distant:true) 自带 IsAreaReady 等待
            // + GetSolidHeight 兜底；生物目标**仍拒**（生物没有 zone 等待机制，硬写会掉进未加载地形）。
            if (ZNetScene.instance != null && !ZNetScene.instance.IsAreaReady(dest))
            {
                if (target is Player)
                {
                    safeDest = dest;
                    return true;
                }
                return false;
            }

            Vector3 cur = target.transform.position;
            Vector3 flat = dest - cur;
            flat.y = 0f;
            float wanted = flat.magnitude;
            if (wanted < SkillDisplacementRules.MinTravelDistanceMeters) return false;

            float r = Mathf.Clamp(target.GetRadius(), 0.35f, 0.7f);
            float h = Mathf.Clamp(target.GetHeight(), 1.5f, 2.2f);
            // ResolveSafeGroundedDestination 的首参只做签名占位（函数体只消费起点/方向/距离/胶囊），
            // 生物目标传 null 安全；玩家目标传实例。
            Player asPlayer = target as Player;
            Vector3 safe = TraversalRuntime.ResolveSafeGroundedDestination(
                asPlayer, cur, flat.normalized, wanted, r, h);
            float drift = SkillTeleportRules.HorizontalDistance(safe.x - dest.x, safe.z - dest.z);
            // C 波 · S5 · C4：友军换位放宽到 SwapCasterDriftToleranceMeters；其余 mode 用 Core 单源 DeliverDriftToleranceMeters（mp-client-restrict-relax R5：1m → 2m）。
            float tolerance = string.Equals(modeWire, SkillTeleportRules.SwapDeliverMode, StringComparison.Ordinal)
                ? SkillTeleportRules.SwapCasterDriftToleranceMeters
                : SkillTeleportRules.DeliverDriftToleranceMeters;
            if (drift > tolerance) return false;
            safeDest = safe;
            return true;
        }

        /// <summary>玩家目标执行：原版 <c>Player.TeleportTo(distant:true)</c>（跨区加载/落地吸附/环境切换全走原版）。</summary>
        private static void ApplyTeleportToLocalPlayer(Player p, string skillId, Vector3 dest)
        {
            if (p == null || p.IsDead()) return;
            bool started = p.TeleportTo(dest, p.transform.rotation, true);
            if (started)
            {
                DouluoPlugin.Log.LogInfo("[Coop] 被「" + skillId + "」传送到 " + dest);
                return;
            }
            // 返回 false = 正在传送 / 2 秒冷却门。distantTeleport 语义下不退位（退回原位会出 msg_portal_blocked）；
            // 记日志 + 尝试 MoveCharacterSafely 兜底（仅当目标区块已就绪，防摔穿地面）。
            DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 玩家传送未开始（冷却/在途），尝试安全直移兜底");
            // P2-3（flash 闸门）：在途传送（IsTeleporting）时**不得**兜底直移——原版 UpdateTeleport 会把玩家
            // 弹回上一次 m_teleportTargetPos（两次位移打架）；只有「冷却但未在途」才允许安全直移兜底。
            if (p.IsTeleporting())
            {
                DouluoPlugin.Log.LogInfo("[Coop] TeleportTargets 玩家正在传送中，跳过安全直移兜底");
                return;
            }
            if (ZNetScene.instance != null && ZNetScene.instance.IsAreaReady(dest))
            {
                SkillDashSweep.MoveCharacterSafely(p, dest);
            }
        }

        /// <summary>
        /// 生物目标执行：本机是 ZDO owner 才走得到这里（服务器扇出已确认）。生物没有原版传送通路，
        /// 也没有跨区等待机制 ⇒ <c>IsAreaReady</c> 不过就拒；Y 用 heightmap 级 <c>GetSolidHeight</c> 吸附，
        /// 取不到用请求 Y + 日志（不猜）。
        /// </summary>
        private static void ApplyTeleportToLocalCreature(Character c, Vector3 dest)
        {
            if (c == null || c.IsDead()) return;
            if (ZNetScene.instance == null || !ZNetScene.instance.IsAreaReady(dest))
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 生物目标区块未就绪，拒绝传送（生物无 zone 等待机制）");
                return;
            }
            float groundY;
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetSolidHeight(dest, out groundY))
            {
                dest.y = groundY + 0.1f;
            }
            else
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 生物落点取不到地面高，按请求 Y 落地");
            }
            SkillDashSweep.MoveCharacterSafely(c, dest);
            DouluoPlugin.Log.LogInfo("[Coop] 生物目标被传送到 " + dest);
        }

        // ---------- 回执（Result 接收方：施法者客户端） ----------

        /// <summary>
        /// RPC 薄壳入口：服务器拒绝 → 施法者侧人话（<see cref="SkillCastFailure.ServerRejected"/>）。
        /// 鉴权同门 1：只认服务器 peer（伪造回执只会刷屏/误导，同样丢弃）。
        /// </summary>
        public static void OnRpcResult(long sender, ZPackage pkg)
        {
            try
            {
                if (ZNet.instance == null) return;
                ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
                if (serverPeer == null || sender != serverPeer.m_uid) return;

                if (pkg == null) return;
                int reasonCode;
                string detail;
                string error;
                if (!SkillTeleportTargetsResultPayload.TryParse(pkg.ReadString(), out reasonCode, out detail, out error))
                {
                    DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets 回执包不可用，已丢弃：" + (error ?? ""));
                    return;
                }
                SkillCastFailureFeedback.Report("", SkillCastFailure.ServerRejected,
                    SkillTeleportRules.DescribeReason(reasonCode, detail));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] RPC_TeleportTargetsResult failed: " + e.Message);
            }
        }

        private static void SendResult(long peerId, SkillTeleportResult rejected)
        {
            if (ZRoutedRpc.instance == null || rejected == null || peerId == 0L) return;
            try
            {
                string detail = rejected.ReasonCode == SkillTeleportReasonCode.TooFar
                    ? SkillTeleportRules.ComposeMetersDetail(rejected) : "";
                string text = SkillTeleportTargetsResultPayload.Serialize((int)rejected.ReasonCode, detail);
                var pkg = new ZPackage();
                pkg.Write(text);
                ZRoutedRpc.instance.InvokeRoutedRPC(peerId, CoopSyncManager.RpcTeleportTargetsResult, pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Coop] TeleportTargets result failed: " + e.Message);
            }
        }
    }
}
