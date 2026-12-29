using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 钩子 2：`ally_damage_share`（生命链接）宿主运行时。
    /// - 施放时走 <see cref="AllyDamageShareRules.EvaluateCastMode"/>：有非 PvP 队友时广播链接追踪，
    ///   单人或周围无符合条件队友时自动降级为自身等比例减伤 + 等额护盾（写入 <see cref="StatusLedger"/>）。
    /// - 受害端 `CombatPatches`（`RPC_Damage` 仅 `IsOwner()`）按 <see cref="AllyDamageShareRules.SplitIncomingDamage"/>
    ///   扣减自身承受伤害，并通过 `CoopSyncManager` RPC（携带 `ShareDepth` 熔断防递归）转发给保护者。
    /// </summary>
    public static class AllyDamageShareRuntime
    {
        public sealed class LinkRecord
        {
            public long CasterPeerId;
            public string CasterName = "";
            public float ShareRatio;
            public float RadiusMeters;
            public float ExpireAt;
            public string DisplayName = "";
        }

        private static readonly Dictionary<long, LinkRecord> s_activeLinksByProtector =
            new Dictionary<long, LinkRecord>();

        private static readonly List<long> s_pruneKeys = new List<long>();

        public static void ClearAll()
        {
            s_activeLinksByProtector.Clear();
            s_pruneKeys.Clear();
        }

        public static int ActiveIncomingLinkCount
        {
            get
            {
                PruneExpired(Time.time);
                return s_activeLinksByProtector.Count;
            }
        }


        public static bool ExecuteFromPayload(SkillExecutionContext ctx, PayloadPlan payload)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null) return false;

            float ratio = payload != null && payload.Ratio > 0f
                ? payload.Ratio
                : AllyDamageShareRules.DefaultShareRatio;

            float baseRadius = payload != null && payload.Radius > 0f
                ? payload.Radius
                : (ctx.Plan != null && ctx.Plan.Targeting.Radius > 0f
                    ? ctx.Plan.Targeting.Radius
                    : AllyDamageShareRules.DefaultRadiusMeters);
            float radius = baseRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier);

            float duration = (ctx.Plan != null && ctx.Plan.Delivery.Duration > 0f)
                ? ctx.Plan.Delivery.Duration
                : (payload != null && payload.Duration > 0f
                    ? payload.Duration
                    : (ctx.Plan != null && ctx.Plan.Delivery.ReactiveWindow > 0f ? ctx.Plan.Delivery.ReactiveWindow : 10f));

            return ExecuteShareOrDegrade(ctx, ratio, radius, duration);
        }

        private static bool ExecuteShareOrDegrade(SkillExecutionContext ctx, float ratio, float radius, float duration)
        {
            Player caster = ctx.Caster;
            SoulState soul = ctx.Soul;
            List<Player> eligibleAllies = FindEligibleAllies(caster, radius);
            bool hasAllies = eligibleAllies.Count > 0 && ZRoutedRpc.instance != null;

            AllySharePlan plan = AllyDamageShareRules.EvaluateCastMode(
                hasAllies,
                ratio,
                duration,
                caster.GetMaxHealth());

            if (plan.Mode == AllyShareMode.None) return false;

            string skillKey = ctx.Plan != null && !string.IsNullOrEmpty(ctx.Plan.SkillId)
                ? ctx.Plan.SkillId
                : (ctx.Plan != null ? ctx.Plan.NameBase : "ally_share");
            string displayName = string.IsNullOrEmpty(ctx.DisplayName) ? "生命链接" : ctx.DisplayName;
            string sourceLabel = ctx.Plan != null ? ctx.Plan.NameBase : displayName;

            if (plan.Mode == AllyShareMode.SelfGuard)
            {
                string sourceBase = "skill:ally_share:self:" + skillKey;
                // 27g：试放抑制态跳过本体自减伤挂账（护盾走 DdBuffs.ApplyShield 叶门）；正式施放零变化
                if (ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster)))
                {
                    soul.Ledger.Apply(new StatusRequest
                    {
                        SourceKey = sourceBase + ":dr",
                        DisplayName = displayName + "·减伤",
                        SourceLabel = sourceLabel,
                        Stat = StatusStat.ResAllPct,
                        Value = plan.SelfDamageReductionPct,
                        Duration = plan.DurationSeconds,
                        MaxStacks = 1
                    }, Time.time);
                }

                if (plan.SelfShieldHp > 0.1f)
                {
                    DdBuffs.ApplyShield(soul, caster, sourceBase + ":shield", displayName + "·护盾", plan.SelfShieldHp, plan.DurationSeconds);
                }

                SkillSystem.SpawnVfx("fx_shield_start", caster.transform.position + Vector3.up * 0.8f);
                DdNovaRing.Spawn(caster.transform.position, new Color(0.45f, 0.90f, 0.65f, 1f), 3.2f, 0.4f);
                // 联机表现 C · Wave 3（#39）：远端分摊/降级守护环（fxKind 10 AllyShareRing；单机/非本机施法者由 SendPacket 守卫挡掉）
                RemoteCastFxRuntime.SendEventFx(caster, skillKey, SkillFxEventFxKind.AllyShareRing,
                    caster.transform.position, caster.transform.position + Vector3.up * 0.8f,
                    3.2f, 0.4f, new Color(0.45f, 0.90f, 0.65f, 1f), 0f);
                DouluoPlugin.ShowMsg(displayName + "：单人降级守护（全抗 +" + plan.SelfDamageReductionPct.ToString("0")
                    + "%，护盾 +" + plan.SelfShieldHp.ToString("0") + "，" + plan.DurationSeconds.ToString("0.#") + "s）");
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[AllyShare] degraded to SelfGuard dr=" + plan.SelfDamageReductionPct.ToString("0.#")
                        + "% shield=" + plan.SelfShieldHp.ToString("0") + " dur=" + plan.DurationSeconds.ToString("0.#") + "s");
                }
                return true;
            }

            long myPeerId = CoopSyncManager.PeerIdOf(caster);
            string myName = caster.GetPlayerName() ?? "";
            int linked = 0;
            for (int i = 0; i < eligibleAllies.Count; i++)
            {
                Player ally = eligibleAllies[i];
                long allyPeer = CoopSyncManager.PeerIdOf(ally);
                if (allyPeer == 0L || allyPeer == myPeerId) continue;
                CoopSyncManager.SendRegisterDamageShare(
                    allyPeer,
                    myPeerId,
                    myName,
                    plan.ShareRatio,
                    radius,
                    plan.DurationSeconds,
                    displayName);
                // B 波 B3：本地绿色连线（纯表现，零 RPC/ZDO）。时长/半径与刚发出的注册 RPC 完全同源，
                // 所以线的消失时点会自动对齐队友账本里那条记录的到期时点。
                LinkLineVfx.Link(caster, ally, plan.DurationSeconds, radius);
                linked++;
            }

            SkillSystem.SpawnVfx("fx_shield_start", caster.transform.position + Vector3.up * 0.8f);
            DdNovaRing.Spawn(caster.transform.position, new Color(0.35f, 0.95f, 0.72f, 1f), Mathf.Min(15f, radius), 0.45f);
            // 联机表现 C · Wave 3（#39）：远端生命链接建立环（fxKind 10 AllyShareRing）
            RemoteCastFxRuntime.SendEventFx(caster, skillKey, SkillFxEventFxKind.AllyShareRing,
                caster.transform.position, caster.transform.position + Vector3.up * 0.8f,
                Mathf.Min(15f, radius), 0.45f, new Color(0.35f, 0.95f, 0.72f, 1f), 0f);
            DouluoPlugin.ShowMsg(displayName + "：已与 " + linked + " 名队友建立生命链接（分摊 "
                + (plan.ShareRatio * 100f).ToString("0") + "%，" + plan.DurationSeconds.ToString("0.#") + "s）");
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[AllyShare] linked " + linked + " ally(s) ratio=" + plan.ShareRatio.ToString("0.00")
                    + " radius=" + radius.ToString("0.0") + " dur=" + plan.DurationSeconds.ToString("0.#"));
            }
            return true;
        }

        public static void ReceiveLinkRegistration(
            long casterPeerId,
            string casterName,
            float shareRatio,
            float radiusMeters,
            float durationSeconds,
            string displayName)
        {
            Player local = Player.m_localPlayer;
            if (local == null || local.IsDead() || casterPeerId == 0L) return;
            if (local.IsPVPEnabled()) return;

            long myPeer = CoopSyncManager.PeerIdOf(local);
            if (casterPeerId == myPeer) return;

            float clampedRatio = AllyDamageShareRules.ClampShareRatio(shareRatio);
            float radius = radiusMeters > 0f ? radiusMeters : AllyDamageShareRules.DefaultRadiusMeters;
            float dur = Mathf.Max(0.5f, durationSeconds);

            s_activeLinksByProtector[casterPeerId] = new LinkRecord
            {
                CasterPeerId = casterPeerId,
                CasterName = casterName ?? "",
                ShareRatio = clampedRatio,
                RadiusMeters = radius,
                ExpireAt = Time.time + dur,
                DisplayName = string.IsNullOrEmpty(displayName) ? "生命链接" : displayName
            };

            // B 波 B3：受术端本地绿色连线（纯表现，零 RPC/ZDO）。保护者此刻可能还没进场景，
            // 故只交 peer id，由 LinkLineVfx.Tick 惰性解析；寿命/半径每帧回查上面这条账本记录。
            LinkLineVfx.Link(local, casterPeerId, dur, radius);

            DouluoPlugin.ShowMsg((string.IsNullOrEmpty(casterName) ? "队友" : casterName)
                + " 为你施加[" + (string.IsNullOrEmpty(displayName) ? "生命链接" : displayName)
                + "]：分摊 " + (clampedRatio * 100f).ToString("0") + "% 伤害（" + dur.ToString("0.#") + "s）");
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[AllyShare] link registered from peer=" + casterPeerId
                    + " ratio=" + clampedRatio.ToString("0.00") + " radius=" + radius.ToString("0.#") + " dur=" + dur.ToString("0.#"));
            }
        }

        /// <summary>
        /// 受害端（仅本地玩家且 IsOwner()）在 `Character.RPC_Damage` 减伤后调用：
        /// 按 <see cref="AllyDamageShareRules.SplitIncomingDamage"/>（ShareDepth=0）拆分伤害并转发给保护者。
        /// </summary>
        public static bool TryRedirectIncomingDamage(Player victim, HitData hit)
        {
            if (victim == null || hit == null || victim != Player.m_localPlayer || !victim.IsOwner()) return false;
            if (victim.IsDead() || victim.IsPVPEnabled()) return false;
            if (ZRoutedRpc.instance == null || s_activeLinksByProtector.Count == 0) return false;

            float totalDmg = hit.GetTotalDamage();
            if (totalDmg <= 0.001f) return false;

            float now = Time.time;
            PruneExpired(now);

            LinkRecord bestLink = null;
            Player bestProtector = null;
            foreach (var kv in s_activeLinksByProtector)
            {
                LinkRecord rec = kv.Value;
                if (rec == null || now >= rec.ExpireAt) continue;
                Player protector = FindPlayerByPeerId(rec.CasterPeerId);
                if (protector == null || protector == victim) continue;

                float dist = Vector3.Distance(protector.transform.position, victim.transform.position);
                if (!AllyDamageShareRules.IsEligibleAlly(
                        protector.IsPVPEnabled(),
                        victim.IsPVPEnabled(),
                        protector.IsDead(),
                        dist,
                        rec.RadiusMeters))
                {
                    continue;
                }

                if (bestLink == null || rec.ShareRatio > bestLink.ShareRatio)
                {
                    bestLink = rec;
                    bestProtector = protector;
                }
            }

            if (bestLink == null || bestProtector == null) return false;

            DamageShareSplit split = AllyDamageShareRules.SplitIncomingDamage(totalDmg, bestLink.ShareRatio, 0);
            if (!split.Redirected || split.SharedDamage <= 0.001f) return false;

            PatchCombatAttackScale.ScaleHit(hit, split.VictimDamage / totalDmg);
            CoopSyncManager.SendShareDamage(
                bestLink.CasterPeerId,
                split.SharedDamage,
                split.NextDepth,
                victim.GetPlayerName() ?? "",
                bestLink.RadiusMeters);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[AllyShare] split dmg=" + totalDmg.ToString("0.0")
                    + " victimTakes=" + split.VictimDamage.ToString("0.0")
                    + " shared=" + split.SharedDamage.ToString("0.0")
                    + " -> protectorPeer=" + bestLink.CasterPeerId + " depth=" + split.NextDepth);
            }
            return true;
        }

        /// <summary>
        /// 保护者端收到 `DdShareDamage` RPC：验证双方非 PvP、存活、在范围内，并按 `shareDepth` 熔断防递归，
        /// 经 `ApplyDamage` 直接结算（先扣护盾/死志护印，绝不再经 `RPC_Damage`）。
        /// </summary>
        public static void ReceiveSharedDamage(long senderPeerId, float sharedDamage, int shareDepth, string victimName, float maxRadius)
        {
            Player local = Player.m_localPlayer;
            if (local == null || !local.IsOwner() || local.IsDead() || local.InGodMode() || local.IsTeleporting()) return;
            if (local.IsPVPEnabled()) return;
            if (float.IsNaN(sharedDamage) || sharedDamage <= 0.001f) return;

            Player victim = FindPlayerByPeerId(senderPeerId);
            if (victim != null)
            {
                float dist = Vector3.Distance(local.transform.position, victim.transform.position);
                if (!AllyDamageShareRules.IsEligibleAlly(local.IsPVPEnabled(), victim.IsPVPEnabled(), victim.IsDead(), dist, maxRadius))
                {
                    return;
                }
            }

            // ShareDepth 熔断：来自受害端的转嫁 depth >= MaxShareDepth (1)，SplitIncomingDamage 必返回 Redirected=false
            DamageShareSplit fuseCheck = AllyDamageShareRules.SplitIncomingDamage(sharedDamage, AllyDamageShareRules.DefaultShareRatio, shareDepth);
            if (fuseCheck.Redirected)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[AllyShare] unexpected shareDepth < MaxShareDepth, fusing locally depth=" + shareDepth);
                }
            }

            var shareHit = new HitData();
            shareHit.m_damage.m_damage = sharedDamage;
            shareHit.m_point = local.transform.position + Vector3.up * 1.1f;
            shareHit.m_dir = Vector3.up;
            shareHit.m_hitType = HitData.HitType.Self;
            shareHit.m_ignorePVP = true;

            // ApplyDamage 仅走护盾吸收与死志护印，绝不重新进入 Character.RPC_Damage
            local.ApplyDamage(shareHit, true, false, HitData.DamageModifier.Normal);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[AllyShare] protector absorbed sharedDmg=" + sharedDamage.ToString("0.0")
                    + " from=" + (string.IsNullOrEmpty(victimName) ? senderPeerId.ToString() : victimName)
                    + " depth=" + shareDepth);
            }
        }

        private static List<Player> FindEligibleAllies(Player caster, float radius)
        {
            var result = new List<Player>();
            if (caster == null) return result;
            var all = Player.GetAllPlayers();
            if (all == null) return result;

            bool casterPvp = caster.IsPVPEnabled();
            Vector3 origin = caster.transform.position;
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null || p == caster) continue;
                float dist = Vector3.Distance(origin, p.transform.position);
                if (AllyDamageShareRules.IsEligibleAlly(casterPvp, p.IsPVPEnabled(), p.IsDead(), dist, radius))
                {
                    result.Add(p);
                }
            }
            return result;
        }

        /// <summary>
        /// B3：**只读**回查「我被谁链接」账本里是否还有这条活动记录（连线视觉的唯一真源）。
        /// 内部先做一次到期剪枝（与 <see cref="ActiveIncomingLinkCount"/> 同一套），所以返回 false
        /// 就等价于「链接已经断了」——视觉层不必自己算寿命，也不许另存一份链接状态。
        /// </summary>
        internal static bool TryGetActiveLink(long protectorPeerId, out LinkRecord record)
        {
            record = null;
            if (protectorPeerId == 0L) return false;
            PruneExpired(Time.time);
            LinkRecord found;
            if (!s_activeLinksByProtector.TryGetValue(protectorPeerId, out found)) return false;
            if (found == null) return false;
            record = found;
            return true;
        }

        /// <summary>
        /// 按 peer id 回查本场景里的 Player（连线视觉的惰性解析入口）。
        /// B3 把可见性从 private 放到 internal：链接视觉与伤害结算必须用**同一份** peer→Player 解析，
        /// 绝不各写一份遍历（两边解析结果不一致时会出现「线连着 A，伤害却算到 B」）。
        /// </summary>
        internal static Player FindPlayerByPeerId(long peerId)
        {
            if (peerId == 0L) return null;
            var all = Player.GetAllPlayers();
            if (all == null) return null;
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null) continue;
                if (CoopSyncManager.PeerIdOf(p) == peerId) return p;
            }
            return null;
        }

        private static PayloadPlan FindSharePayload(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return null;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.AllyDamageShare) return p;
            }
            return null;
        }

        private static void PruneExpired(float now)
        {
            if (s_activeLinksByProtector.Count == 0) return;
            s_pruneKeys.Clear();
            foreach (var kv in s_activeLinksByProtector)
            {
                if (kv.Value == null || now >= kv.Value.ExpireAt)
                {
                    s_pruneKeys.Add(kv.Key);
                }
            }
            for (int i = 0; i < s_pruneKeys.Count; i++)
            {
                s_activeLinksByProtector.Remove(s_pruneKeys[i]);
            }
        }
    }
}
