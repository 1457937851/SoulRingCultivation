using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 联机协作纯规则：网络身份提取优先级、PvP 友敌矩阵、60m 全额协同经验共享
    public sealed class CoopRulesTests
    {
        private static CoopXpCandidate Candidate(
            long peerId,
            string name,
            float distance,
            bool awakened = true,
            bool dead = false,
            bool lastHit = false)
        {
            return new CoopXpCandidate
            {
                PeerId = peerId,
                PlayerName = name,
                DistanceMeters = distance,
                IsAwakened = awakened,
                IsDead = dead,
                IsLastHit = lastHit,
            };
        }

        [Fact]
        public void ResolveTargetPeerId_PrefersZdoidUserId()
        {
            Assert.Equal(7001L, CoopRules.ResolveTargetPeerId(zdoidUserId: 7001L, zdoOwnerId: 8002L, fallbackZNetUid: 9003L));
        }

        [Fact]
        public void ResolveTargetPeerId_FallsBackToZdoOwnerWhenUserIdIsZero()
        {
            Assert.Equal(8002L, CoopRules.ResolveTargetPeerId(zdoidUserId: 0L, zdoOwnerId: 8002L, fallbackZNetUid: 9003L));
        }

        [Fact]
        public void ResolveTargetPeerId_FallsBackToZNetUidWhenBothZdoSourcesAreZero()
        {
            Assert.Equal(9003L, CoopRules.ResolveTargetPeerId(zdoidUserId: 0L, zdoOwnerId: 0L, fallbackZNetUid: 9003L));
        }

        [Fact]
        public void ResolveTargetPeerId_ReturnsZeroWhenEverySourceIsUnknown()
        {
            Assert.Equal(0L, CoopRules.ResolveTargetPeerId(0L, 0L, 0L));
        }

        [Fact]
        public void ResolveTargetPeerId_KeepsNegativeUserIdsBecauseOnlyZeroIsTreatedAsUnset()
        {
            // 反例守卫：某些联机身份是负数，不能按「> 0」判断有效性，否则会误回退到别人身上
            Assert.Equal(-12345L, CoopRules.ResolveTargetPeerId(-12345L, 8002L, 9003L));
            Assert.Equal(-777L, CoopRules.ResolveTargetPeerId(0L, -777L, 9003L));
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        public void AreFriendly_FollowsPvpMatrix(bool casterPvp, bool targetPvp, bool expectedFriendly)
        {
            Assert.Equal(expectedFriendly, CoopRules.AreFriendly(casterPvp, targetPvp));
        }

        [Fact]
        public void EvaluateSharedKillXp_IncludesExactlySixtyMeters_AndExcludesSixtyPointOne()
        {
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(1L, "唐三", 60.0f),
                Candidate(2L, "小舞", 60.1f),
            };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, 1000f, 25f);

            Assert.Single(grants);
            Assert.Equal(1L, grants[0].PeerId);
            Assert.Equal("唐三", grants[0].PlayerName);
            Assert.Equal(1000f, grants[0].XpAmount);
        }

        [Fact]
        public void EvaluateSharedKillXp_GrantsFullAmountToEveryMember_WithoutSplitting()
        {
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(1L, "唐三", 0f),
                Candidate(2L, "小舞", 30f),
                Candidate(3L, "戴沐白", 59.9f),
            };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, 1200f, 60f);

            Assert.Equal(3, grants.Count);
            for (int i = 0; i < grants.Count; i++)
            {
                // 每人 100% 全额，不按人数平摊（1200 而不是 400）
                Assert.Equal(1200f, grants[i].XpAmount);
                Assert.Equal(0f, grants[i].MasteryAmount);
            }
            Assert.Equal(new[] { 1L, 2L, 3L }, new[] { grants[0].PeerId, grants[1].PeerId, grants[2].PeerId });
        }

        [Fact]
        public void EvaluateSharedKillXp_SkipsUnawakenedAndDeadTeammates()
        {
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(1L, "唐三", 5f),
                Candidate(2L, "未觉醒者", 5f, awakened: false, lastHit: true),
                Candidate(3L, "已阵亡者", 5f, dead: true, lastHit: true),
            };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, 800f, 40f);

            Assert.Single(grants);
            Assert.Equal(1L, grants[0].PeerId);
            Assert.Equal(800f, grants[0].XpAmount);
            Assert.Equal(0f, grants[0].MasteryAmount);
            Assert.False(grants[0].IsLastHit);
        }

        [Fact]
        public void EvaluateSharedKillXp_GivesKillMasteryOnlyToLastHit()
        {
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(1L, "唐三", 10f),
                Candidate(2L, "小舞", 11f, lastHit: true),
                Candidate(3L, "戴沐白", 12f),
            };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, 500f, 35f);

            Assert.Equal(3, grants.Count);
            Assert.Equal(0f, grants[0].MasteryAmount);
            Assert.Equal(35f, grants[1].MasteryAmount);
            Assert.Equal(0f, grants[2].MasteryAmount);
            Assert.False(grants[0].IsLastHit);
            Assert.True(grants[1].IsLastHit);
            Assert.False(grants[2].IsLastHit);
            // 击杀契合度只叠给补刀者，基础经验仍然人人全额
            Assert.Equal(500f, grants[1].XpAmount);
        }

        [Fact]
        public void EvaluateSharedKillXp_RespectsCustomShareRadius()
        {
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(1L, "唐三", 9.5f),
                Candidate(2L, "小舞", 10.5f),
            };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, 100f, 10f, shareRadiusMeters: 10f);

            Assert.Single(grants);
            Assert.Equal(1L, grants[0].PeerId);
        }

        [Fact]
        public void EvaluateSharedKillXp_ReturnsEmptyForNullInputOrNullEntries()
        {
            Assert.Empty(CoopRules.EvaluateSharedKillXp(null, 100f, 10f));

            var withNullEntry = new List<CoopXpCandidate> { null, Candidate(1L, "唐三", 1f) };
            var grants = CoopRules.EvaluateSharedKillXp(withNullEntry, 100f, 10f);

            Assert.Single(grants);
            Assert.Equal(1L, grants[0].PeerId);
        }

        [Fact]
        public void EvaluateSharedKillXp_ClampsNegativeAmountsToZero()
        {
            var candidates = new List<CoopXpCandidate> { Candidate(1L, "唐三", 1f, lastHit: true) };

            var grants = CoopRules.EvaluateSharedKillXp(candidates, -100f, -5f);

            Assert.Single(grants);
            Assert.Equal(0f, grants[0].XpAmount);
            Assert.Equal(0f, grants[0].MasteryAmount);
        }

        [Fact]
        public void EvaluateSharedKillXp_CombinedWithApplyXp_PreservesLevelCappedTeammateExpSlot()
        {
            // 卡级队友：0 环 => 等级上限 10，已满 10 级且经验槽为空
            var candidates = new List<CoopXpCandidate>
            {
                Candidate(2002L, "小舞", 18.5f, lastHit: true),
            };
            var grants = CoopRules.EvaluateSharedKillXp(candidates, 5000f, 25f);

            Assert.Single(grants);
            int level = 10;
            float exp = grants[0].XpAmount;
            SoulProgression.ApplyXp(99, 0, ref level, ref exp, null);

            // 不再升级，但经验槽保留满槽（Need(10) ≈ 1790.98），不会被吞成 0
            Assert.Equal(10, level);
            Assert.Equal(SoulProgression.Need(10), exp, 2);
            Assert.True(exp > 0f);

            // 再次吃到协同经验也不会溢出叠加，仍停在满槽
            float rounded = exp + grants[0].XpAmount;
            SoulProgression.ApplyXp(99, 0, ref level, ref rounded, null);
            Assert.Equal(10, level);
            Assert.Equal(SoulProgression.Need(10), rounded, 2);
        }

        [Fact]
        public void EvaluateSharedKillXp_CombinedWithApplyXp_LevelsUpNonCappedTeammate()
        {
            var candidates = new List<CoopXpCandidate> { Candidate(3003L, "戴沐白", 3f) };
            var grants = CoopRules.EvaluateSharedKillXp(candidates, 5000f, 0f);

            Assert.Single(grants);
            int level = 1;
            float exp = grants[0].XpAmount;
            var levelUps = new List<int>();
            SoulProgression.ApplyXp(99, 0, ref level, ref exp, levelUps.Add);

            // 1 级起步吃满 5000 经验（前期折扣下 1..8 累计 4401.91）后停在 9 级，剩余约 598.09 不足以再升
            Assert.Equal(9, level);
            Assert.True(exp > 0f);
            Assert.True(exp < SoulProgression.Need(9));
            Assert.Equal(new[] { 2, 3, 4, 5, 6, 7, 8, 9 }, levelUps);
        }

        [Fact]
        public void CoopXpGrant_DefaultsPlayerNameToEmptyAndKeepsPayload()
        {
            var grant = new CoopXpGrant(42L, null, 7.5f, 1.5f, true);

            Assert.Equal(42L, grant.PeerId);
            Assert.Equal("", grant.PlayerName);
            Assert.Equal(7.5f, grant.XpAmount);
            Assert.Equal(1.5f, grant.MasteryAmount);
            Assert.True(grant.IsLastHit);
        }
    }
}
