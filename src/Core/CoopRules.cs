using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    public sealed class CoopXpCandidate
    {
        public long PeerId;
        public string PlayerName = "";
        public float DistanceMeters;
        public bool IsAwakened;
        public bool IsDead;
        public bool IsLastHit;
    }

    public readonly struct CoopXpGrant
    {
        public CoopXpGrant(long peerId, string playerName, float xpAmount, float masteryAmount, bool isLastHit)
        {
            PeerId = peerId;
            PlayerName = playerName ?? "";
            XpAmount = xpAmount;
            MasteryAmount = masteryAmount;
            IsLastHit = isLastHit;
        }

        public long PeerId { get; }
        public string PlayerName { get; }
        public float XpAmount { get; }
        public float MasteryAmount { get; }
        public bool IsLastHit { get; }
    }

    // 网络目标 Peer ID 提取、PvP 友敌矩阵与 60m 协同经验共享规则
    public static class CoopRules
    {
        /// <summary>
        /// mp-client-restrict-relax（R7）：非 ZDO Owner 客机封装地面魂环时等待房主原子移交的上限（秒）。
        /// 原为 0.5s（高延迟联机容易被提前取消），放宽到 2s 给网络余量；超时文案不变。
        /// </summary>
        public const float GroundRingOwnershipWaitSeconds = 2f;

        public static long ResolveTargetPeerId(long zdoidUserId, long zdoOwnerId, long fallbackZNetUid)
        {
            if (zdoidUserId != 0L) return zdoidUserId;
            if (zdoOwnerId != 0L) return zdoOwnerId;
            return fallbackZNetUid;
        }

        public static bool AreFriendly(bool casterPvpEnabled, bool targetPvpEnabled)
        {
            return !casterPvpEnabled && !targetPvpEnabled;
        }

        public static List<CoopXpGrant> EvaluateSharedKillXp(
            IEnumerable<CoopXpCandidate> candidates,
            float xpAmount,
            float masteryKillAmount,
            float shareRadiusMeters = 60f)
        {
            var grants = new List<CoopXpGrant>();
            if (candidates == null) return grants;

            float radius = Math.Max(0f, shareRadiusMeters);
            float xp = Math.Max(0f, xpAmount);
            float mastery = Math.Max(0f, masteryKillAmount);

            foreach (var c in candidates)
            {
                if (c == null || c.IsDead || !c.IsAwakened) continue;
                if (c.DistanceMeters > radius) continue;
                grants.Add(new CoopXpGrant(
                    c.PeerId,
                    c.PlayerName,
                    xp,
                    c.IsLastHit ? mastery : 0f,
                    c.IsLastHit));
            }
            return grants;
        }
    }
}
