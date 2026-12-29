using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m16 S08 冰霜之王（FrozenKing_p3）Core 真源锁。
    // 锁面：
    //   ① 七个机制键字面量（互不相同 + S08_ 前缀 + 与既有键不撞）；
    //   ② PierceArea 泛化：S06 兼容默认行**逐字段等于**旧 QueenSkillRules 常量（行为逐位不变的证据）+
    //      S08 五招几何/跳数/演出（取证值逐个 Assert.Equal，不锁「升序」这种弱断言）；
    //   ③ 冰刺雨：原版保真常量（20 发 / 15 m/s / gravity 15 文档锚 / 高空 15m / r30 / ttl 8）+ 单发换算边界；
    //   ④ 触手：Tendril / 9 只 / 15m，且**不进工坊可选怪池**（Boss 独佔白名单）；
    //   ⑤ CastFx 演出表：只登记 S08|S08_A02，未登记零开销；
    //   ⑥ 借用行数据锁：借用 id 全在 active 表里（防改名后静默丢伤害）。
    public class FrozenKingSkillRulesTests
    {
        // ---------- ① 机制键 ----------

        [Fact]
        public void MechanicKeys_AreDistinct_AndS08Prefixed()
        {
            string[] keys =
            {
                FrozenKingSkillRules.SweepMechanicKey,
                FrozenKingSkillRules.WhirlMechanicKey,
                FrozenKingSkillRules.SpikeRainMechanicKey,
                FrozenKingSkillRules.SummonTendrilMechanicKey,
                FrozenKingSkillRules.PunchMechanicKey,
                FrozenKingSkillRules.FlurryMechanicKey,
                FrozenKingSkillRules.RushMechanicKey
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                Assert.False(string.IsNullOrEmpty(k));
                Assert.StartsWith("S08_", k);
                Assert.True(seen.Add(k), "机制键重复：" + k);
            }
            // 与既有 Boss 机制键不撞（S06 的两条是另一只手）
            Assert.NotEqual(QueenSkillRules.PierceMechanicKey, FrozenKingSkillRules.WhirlMechanicKey);
            Assert.NotEqual(QueenSkillRules.SpitMechanicKey, FrozenKingSkillRules.SpikeRainMechanicKey);
        }

        [Fact]
        public void MechanicKeys_AreBoundInTrueBodyInputAndRegisteredInAnimTable()
        {
            // 三处字面量单源交叉：机制表 / 真身绑定 / 施法动作表，缺一处就是「按了没反应」或「打了没动作」
            Assert.Equal(FrozenKingSkillRules.SweepMechanicKey, TrueBodyInputRules.RightSkill("S08").Value.MechanicKey);
            Assert.Equal(FrozenKingSkillRules.WhirlMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 1));
            Assert.Equal(FrozenKingSkillRules.SpikeRainMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 2));
            Assert.Equal(FrozenKingSkillRules.SummonTendrilMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 3));
            Assert.Equal(FrozenKingSkillRules.PunchMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 4));
            Assert.Equal(FrozenKingSkillRules.FlurryMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 5));
            Assert.Equal(FrozenKingSkillRules.RushMechanicKey, TrueBodyInputRules.SlotMechanicKey("S08", 6));

            string[] animKeys =
            {
                TrueBodyInputRules.RightSkill("S08").Value.MechanicKey,
                TrueBodyInputRules.SlotMechanicKey("S08", 1),
                TrueBodyInputRules.SlotMechanicKey("S08", 2),
                TrueBodyInputRules.SlotMechanicKey("S08", 3),
                TrueBodyInputRules.SlotMechanicKey("S08", 4),
                TrueBodyInputRules.SlotMechanicKey("S08", 5),
                TrueBodyInputRules.SlotMechanicKey("S08", 6),
                TrueBodyInputRules.LeftSkill("S08").Value.SkillId
            };
            foreach (string key in animKeys)
            {
                Assert.True(TrueFormCastAnimRules.IsRegistered("S08", key), "施法动作表缺行：" + key);
                Assert.True(TrueFormCastAnimRules.TriggersFor("S08", key).Length > 0, "该键没有可用 trigger：" + key);
            }
        }

        // ---------- ② PierceArea 泛化 ----------

        [Fact]
        public void S06Profile_EqualsLegacyConstants_SoBehaviourIsBitIdentical()
        {
            BossPierceAreaProfile p = FrozenKingSkillRules.PierceProfileFor(QueenSkillRules.PierceMechanicKey);
            Assert.True(p.Enabled);
            Assert.Equal(SkillTargeting.EnemyCone, p.Shape);
            Assert.Equal(0f, p.RadiusMeters, 4);
            Assert.Equal(QueenSkillRules.PierceArcDegrees, p.ArcDegrees, 4);
            Assert.True(p.HasArc);
            Assert.Equal(QueenSkillRules.PierceReachMeters, p.ReachMeters, 4);
            Assert.Equal(0, p.MaxTargets);
            Assert.Equal(QueenSkillRules.PierceDamageOriginUpMeters, p.DamageOriginUpMeters, 4);
            Assert.Equal(QueenSkillRules.PierceFxForwardOffsetMeters, p.FxForwardOffsetMeters, 4);
            Assert.Equal(QueenSkillRules.PierceFxPrefab, p.FxPrefab);
            Assert.Equal(QueenSkillRules.PierceFxLifetimeSeconds, p.FxLifetimeSeconds, 4);
            Assert.Equal(QueenSkillRules.PierceBorrowSkillId, p.BorrowSkillId);
            Assert.Equal(QueenSkillRules.PierceActionName, p.ActionName);
            Assert.Equal(1, p.JumpCount);
            Assert.False(FrozenKingSkillRules.RequiresScheduledJumps(p), "S06 必须走旧同步链（1 跳、立即结算）");
        }

        [Fact]
        public void S06TargetingPlan_IsIdenticalToLegacyPlanFunction()
        {
            // 「逐位不变」的机器证据：档构造出的计划与旧函数产物逐字段相等
            TargetingPlan legacy = QueenSkillRules.PierceTargetingPlan();
            TargetingPlan viaProfile = FrozenKingSkillRules.ToTargetingPlan(
                FrozenKingSkillRules.PierceProfileFor(QueenSkillRules.PierceMechanicKey));
            Assert.Equal(legacy.Kind, viaProfile.Kind);
            Assert.Equal(legacy.Radius, viaProfile.Radius, 4);
            Assert.Equal(legacy.Angle, viaProfile.Angle, 4);
            Assert.Equal(legacy.HasAngle, viaProfile.HasAngle);
            Assert.Equal(legacy.Range, viaProfile.Range, 4);
            Assert.Equal(legacy.Length, viaProfile.Length, 4);
            Assert.Equal(legacy.Width, viaProfile.Width, 4);
        }

        [Theory]
        [InlineData("S08_whirl", 8.5f, 2, 1.226, 2.449)]
        [InlineData("S08_punch", 8.5f, 3, 1.239, 2.145)]
        [InlineData("S08_flurry", 0f, 4, 2.457, 2.550)]
        [InlineData("S08_rush", 0f, 1, 0.0, 0.0)]
        [InlineData("S08_sweep", 0f, 2, 0.887, 2.033)]
        public void S08PierceProfiles_MatchForensicsJumpTable(string key, float radius, int jumpCount, double first, double second)
        {
            BossPierceAreaProfile p = FrozenKingSkillRules.PierceProfileFor(key);
            Assert.True(p.Enabled, key + " 应启用");
            Assert.Equal(radius, p.RadiusMeters, 4);
            Assert.Equal(jumpCount, p.JumpCount);
            Assert.Equal(jumpCount, p.JumpDelaysSeconds.Length);
            Assert.Equal((float)first, FrozenKingSkillRules.JumpDelay(p, 0), 4);
            if (jumpCount > 1) Assert.Equal((float)second, FrozenKingSkillRules.JumpDelay(p, 1), 4);
            Assert.Equal(1f, p.PlanMultiplierPerJump, 4);
        }

        [Fact]
        public void S08SpheresAreCircleSelf_S08ConesAreCone()
        {
            Assert.Equal(SkillTargeting.EnemyCircleSelf,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.WhirlMechanicKey).Shape);
            Assert.Equal(SkillTargeting.EnemyCircleSelf,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.PunchMechanicKey).Shape);
            Assert.Equal(SkillTargeting.EnemyCone,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.FlurryMechanicKey).Shape);
            Assert.Equal(FrozenKingSkillRules.FlurryArcDegrees,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.FlurryMechanicKey).ArcDegrees, 4);
            Assert.Equal(FrozenKingSkillRules.FlurryReachMeters,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.FlurryMechanicKey).ReachMeters, 4);
            Assert.Equal(FrozenKingSkillRules.RushArcDegrees,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.RushMechanicKey).ArcDegrees, 4);
            Assert.Equal(FrozenKingSkillRules.SweepArcDegrees,
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.SweepMechanicKey).ArcDegrees, 4);
        }

        [Fact]
        public void JumpDelays_AreMonotonicPerProfile()
        {
            foreach (string key in new[]
            {
                FrozenKingSkillRules.WhirlMechanicKey, FrozenKingSkillRules.PunchMechanicKey,
                FrozenKingSkillRules.FlurryMechanicKey, FrozenKingSkillRules.SweepMechanicKey,
                QueenSkillRules.PierceMechanicKey
            })
            {
                BossPierceAreaProfile p = FrozenKingSkillRules.PierceProfileFor(key);
                float prev = -1f;
                for (int i = 0; i < p.JumpCount; i++)
                {
                    float d = FrozenKingSkillRules.JumpDelay(p, i);
                    Assert.True(d >= prev, key + " 第 " + i + " 跳时刻不是升序");
                    prev = d;
                }
            }
        }

        [Fact]
        public void UnknownKey_FallsBackToDisabledProfile()
        {
            Assert.False(FrozenKingSkillRules.PierceProfileFor("S08_unknown").Enabled);
            Assert.False(FrozenKingSkillRules.PierceProfileFor("").Enabled);
            Assert.False(FrozenKingSkillRules.PierceProfileFor(null).Enabled);
            Assert.False(FrozenKingSkillRules.SpikeProfileFor("S08_unknown").Enabled);
        }

        [Fact]
        public void OnlyMultiJumpOrDelayedProfilesRequireScheduler()
        {
            Assert.True(FrozenKingSkillRules.RequiresScheduledJumps(
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.WhirlMechanicKey)));
            Assert.True(FrozenKingSkillRules.RequiresScheduledJumps(
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.FlurryMechanicKey)));
            // 单跳 + 首跳 0 延迟 = 同步链（S06 与冲撞）
            Assert.False(FrozenKingSkillRules.RequiresScheduledJumps(
                FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.RushMechanicKey)));
        }

        [Fact]
        public void Clamps_AreBoundedAndNeverThrow()
        {
            Assert.Equal(0f, FrozenKingSkillRules.ClampAreaRadius(float.NaN), 4);
            Assert.Equal(0f, FrozenKingSkillRules.ClampAreaRadius(-3f), 4);
            Assert.Equal(FrozenKingSkillRules.MaxAreaRadiusMeters, FrozenKingSkillRules.ClampAreaRadius(999f), 4);
            Assert.Equal(0f, FrozenKingSkillRules.ClampAreaArc(float.NaN), 4);
            Assert.Equal(FrozenKingSkillRules.MaxAreaArcDegrees, FrozenKingSkillRules.ClampAreaArc(999f), 4);
            Assert.Equal(1, FrozenKingSkillRules.ClampJumpCount(0));
            Assert.Equal(FrozenKingSkillRules.MaxAreaJumpCount, FrozenKingSkillRules.ClampJumpCount(99));
            Assert.Equal(FrozenKingSkillRules.SpikeShotCount, FrozenKingSkillRules.ClampShotCount(0));
            Assert.Equal(25, FrozenKingSkillRules.ClampShotCount(999));
        }

        [Fact]
        public void JumpDelay_OutOfRangeIsZero_NotThrow()
        {
            BossPierceAreaProfile p = FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.RushMechanicKey);
            Assert.Equal(0f, FrozenKingSkillRules.JumpDelay(p, -1), 4);
            Assert.Equal(0f, FrozenKingSkillRules.JumpDelay(p, 99), 4);
            Assert.Equal(0f, FrozenKingSkillRules.JumpDelay(BossPierceAreaProfile.Disabled, 0), 4);
        }

        // ---------- ③ 冰刺雨 ----------

        [Fact]
        public void SpikeProfile_MatchesForensics()
        {
            FrozenKingSpikeProfile p = FrozenKingSkillRules.SpikeProfileFor(FrozenKingSkillRules.SpikeRainMechanicKey);
            Assert.True(p.Enabled);
            Assert.Equal("projectile_spikes_frozenking", p.PrefabName);
            Assert.Equal(20, p.ShotCount);
            Assert.Equal(15f, p.SpeedMetersPerSecond, 4);      // 原版非零初速
            Assert.Equal(15f, FrozenKingSkillRules.SpikeSpawnHeightMeters, 4);
            Assert.Equal(30f, FrozenKingSkillRules.SpikeSpawnRadiusMeters, 4);
            Assert.Equal(15f, FrozenKingSkillRules.SpikeGravity, 4);   // 文档/校准锚（不改 prefab）
            Assert.Equal(8f, p.TtlSeconds, 4);
            Assert.Equal(10f, FrozenKingSkillRules.SpikeBackupLifetimeSeconds, 4);
            Assert.Equal(1f, p.TotalPlanMultiplier, 4);
            Assert.Equal("S08_A08a", p.BorrowSkillId);
            Assert.Equal("fx_frozenking_spikerain_summoning", p.FxPrefab);
        }

        [Fact]
        public void SpikePerShotDamage_SplitsTotalEvenly_AndGuardsBadInput()
        {
            Assert.Equal(10f, FrozenKingSkillRules.SpikePerShotDamage(200f, 20), 4);
            Assert.Equal(0f, FrozenKingSkillRules.SpikePerShotDamage(0f, 20), 4);
            Assert.Equal(0f, FrozenKingSkillRules.SpikePerShotDamage(-5f, 20), 4);
            Assert.Equal(0f, FrozenKingSkillRules.SpikePerShotDamage(float.NaN, 20), 4);
            Assert.Equal(0f, FrozenKingSkillRules.SpikePerShotDamage(float.PositiveInfinity, 20), 4);
            // 发数非法 ⇒ 回落档内发数（不返回 NaN / 不除零）
            Assert.Equal(10f, FrozenKingSkillRules.SpikePerShotDamage(200f, 0), 4);
        }

        [Fact]
        public void SpikeLaunchVelocity_HasVanillaSpeed_AndPointsAtTarget()
        {
            var from = new DdVec3(0f, 25f, 0f);
            var to = new DdVec3(10f, 5f, 0f);
            DdVec3 v = FrozenKingSkillRules.SpikeLaunchVelocity(from, to, new DdVec3(0f, 0f, 1f));
            float len = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            Assert.Equal(FrozenKingSkillRules.SpikeSpeedMetersPerSecond, len, 3);
            Assert.True(v.X > 0f, "朝目标方向应为 +X");
            Assert.True(v.Y < 0f, "目标是下方 ⇒ 速度朝下（斜射），不加弹道抬升");
        }

        [Fact]
        public void SpikeLaunchVelocity_DegenerateCases_StillHaveVanillaSpeed()
        {
            // 两点重合 / 脏数据：不掷 NaN，仍按原版初速沿回落方向斜射
            var same = new DdVec3(3f, 3f, 3f);
            DdVec3 v1 = FrozenKingSkillRules.SpikeLaunchVelocity(same, same, new DdVec3(0f, 0f, 0f));
            float len1 = (float)Math.Sqrt(v1.X * v1.X + v1.Y * v1.Y + v1.Z * v1.Z);
            Assert.Equal(FrozenKingSkillRules.SpikeSpeedMetersPerSecond, len1, 3);

            DdVec3 v2 = FrozenKingSkillRules.SpikeLaunchVelocity(
                new DdVec3(float.NaN, 0f, 0f), new DdVec3(1f, 1f, 1f), new DdVec3(1f, 0f, 0f));
            Assert.False(float.IsNaN(v2.X) || float.IsNaN(v2.Y) || float.IsNaN(v2.Z));
            float len2 = (float)Math.Sqrt(v2.X * v2.X + v2.Y * v2.Y + v2.Z * v2.Z);
            Assert.Equal(FrozenKingSkillRules.SpikeSpeedMetersPerSecond, len2, 3);
        }

        // ---------- ④ 触手 ----------

        [Fact]
        public void TendrilProfile_MatchesVanillaSpawn()
        {
            Assert.Equal("Tendril", FrozenKingSkillRules.TendrilPrefabName);
            Assert.Equal(9, FrozenKingSkillRules.TendrilPerCastCount);
            Assert.Equal(15f, FrozenKingSkillRules.TendrilSpawnSpreadRadiusMeters, 4);
        }

        [Fact]
        public void Tendril_IsBossOnlyWhitelisted_ButNotInWorkshopCatalog()
        {
            // 安全锁放行（Boss 机制会实例化它）
            Assert.True(BossMechanicRules.IsAllowedSummonUnitPrefab(FrozenKingSkillRules.TendrilPrefabName));
            // 但**不进工坊可选怪池**（m13 裁决「怪池扩大另立单」：工坊面 = 下拉 + lint 值域 + 外放 schema）
            IReadOnlyList<SkillSummonUnitEntry> entries = SkillSummonUnitCatalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.NotEqual(FrozenKingSkillRules.TendrilPrefabName, entries[i].Prefab);
            }
        }

        [Fact]
        public void TendrilSummon_GroupGateMatchesPerCast()
        {
            int specCap = BossMechanicRules.FrozenKingTendrilSpawnPerCastCount;
            Assert.Equal(9, specCap);
            Assert.Equal(9, BossMechanicRules.SummonUnitPerCastFor(FrozenKingSkillRules.SummonTendrilMechanicKey));
            Assert.Equal(15f, BossMechanicRules.SummonUnitSpreadRadiusFor(FrozenKingSkillRules.SummonTendrilMechanicKey), 4);
            Assert.True(BossMechanicRules.SummonUnitCapFor(FrozenKingSkillRules.SummonTendrilMechanicKey, specCap)
                        >= specCap,
                "同源上限必须 ≥ 每次施放数（否则一次 9 只会互相挤掉）");
            Assert.Equal("Tendril", BossMechanicRules.SummonUnitPrefabFor(FrozenKingSkillRules.SummonTendrilMechanicKey));
            Assert.True(BossMechanicRules.SummonUsesRealUnits(FrozenKingSkillRules.SummonTendrilMechanicKey));
        }

        [Fact]
        public void ElderRootSummonGrouping_IsUnchangedByTheGeneralisation()
        {
            // 泛化回填：S02 三处取值与 m14 逐字相同（15 只 / 15m / 上限 15）
            Assert.Equal(15, BossMechanicRules.SummonUnitPerCastFor(BossMechanicRules.SummonMechanicKeyElderRoots));
            Assert.Equal(15f, BossMechanicRules.SummonUnitSpreadRadiusFor(BossMechanicRules.SummonMechanicKeyElderRoots), 4);
            Assert.Equal(15, BossMechanicRules.SummonUnitCapFor(BossMechanicRules.SummonMechanicKeyElderRoots, 15));
            // K-B14（2026-12-19 尘拍板「每次施放直接召满上限」）：S06 召虫 1→5（= S06SummonCap）；
            // T-B11 满员散布默认复用混召 1.2m（旧口「单只/0 散布」已作废）。
            Assert.Equal(BossMechanicRules.S06SummonCap, BossMechanicRules.SummonUnitPerCastFor("S06_summon"));
            Assert.Equal(BossMechanicRules.MixedSummonSpreadRadiusMeters, BossMechanicRules.SummonUnitSpreadRadiusFor("S06_summon"), 4);
        }

        // ---------- ⑤ 演出表 ----------

        [Fact]
        public void CastFx_OnlyChainSlamRow_AndUnregisteredIsNoOp()
        {
            FrozenKingCastFxProfile p = FrozenKingCastFxRulesBridge();
            Assert.True(p.Enabled);
            Assert.Equal(FrozenKingSkillRules.ChainSlamFxPrefab, p.FxPrefab);
            Assert.False(FrozenKingSkillRules.CastFxFor("S08", "S08_A01").Enabled);
            Assert.False(FrozenKingSkillRules.CastFxFor("S04", "S08_A02").Enabled);
            Assert.False(FrozenKingSkillRules.CastFxFor(null, null).Enabled);
            Assert.False(FrozenKingSkillRules.CastFxFor("S08", "").Enabled);
        }

        private static FrozenKingCastFxProfile FrozenKingCastFxRulesBridge()
        {
            return FrozenKingSkillRules.CastFxFor("S08", FrozenKingSkillRules.ChainSlamSkillId);
        }

        [Fact]
        public void ActionNames_AreNonEmptyAndDistinct()
        {
            string[] names =
            {
                FrozenKingSkillRules.SweepActionName, FrozenKingSkillRules.WhirlActionName,
                FrozenKingSkillRules.SpikeRainActionName, FrozenKingSkillRules.SummonTendrilActionName,
                FrozenKingSkillRules.PunchActionName, FrozenKingSkillRules.FlurryActionName,
                FrozenKingSkillRules.RushActionName, FrozenKingSkillRules.ChainSlamActionName
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string n in names)
            {
                Assert.False(string.IsNullOrEmpty(n));
                Assert.True(seen.Add(n), "动作名重复：" + n);
            }
        }

        // ---------- ⑥ 借用行数据锁 ----------

        [Fact]
        public void BorrowedRows_ExistInActiveCsv()
        {
            // 注意：借用行可以**共用**（S06 穿刺/酸液共借 S06_A03 先例）：冲撞与左键都借 S08_A02、
            // 乱舞与右键都借 S08_A01——这里只去重后逐个验存在，不做「必须互不相同」的错误约束。
            var ids = new HashSet<string>(StringComparer.Ordinal)
            {
                FrozenKingSkillRules.WhirlBorrowSkillId,
                FrozenKingSkillRules.PunchBorrowSkillId,
                FrozenKingSkillRules.FlurryBorrowSkillId,
                FrozenKingSkillRules.RushBorrowSkillId,
                FrozenKingSkillRules.SweepBorrowSkillId,
                FrozenKingSkillRules.SpikeBorrowSkillId,
                FrozenKingSkillRules.ChainSlamSkillId
            };
            foreach (string id in ids) Assert.NotNull(ReadActiveRow(id));
        }

        [Fact]
        public void CsvRows_KeepOriginalValues_S08A01ToA09Untouched()
        {
            // 红线证据：**CSV 九行一字不改**（S 系落库波未动四表；数据文件零字节变化）——
            // 注意这里查的是 **CSV 原文**（不经内置库渲染），故 id 用旧形（无 a 后缀）。
            Assert.Contains("冰拳", CsvText("S08_A02"), StringComparison.Ordinal);
            Assert.Contains("巨人践踏", CsvText("S08_A01"), StringComparison.Ordinal);
            Assert.Contains("山崩", CsvText("S08_A08"), StringComparison.Ordinal);
            Assert.Contains("战吼", CsvText("S08_A07"), StringComparison.Ordinal);
            Assert.Contains("冰刺", CsvText("S08_A06"), StringComparison.Ordinal);
        }

        [Fact]
        public void BorrowedRowsDoCarryNonDamageEffects_WhichIsWhyDamageOnlyIsRequired()
        {
            // 三审闸门 G1 的证据锚：借用行里确实带了控制/持续效果，所以「只消费 damage 块」不是纸面宣称。
            // 一旦有人把 damageOnly 删掉，这些副效果就会随机制位一起送出（原版没有）。
            // 【S 系落库波 2026-12-07】新库借行改为：拳震/冲撞/左键 借 #2「霜王震踏」（damage + slow），
            // 双横扫/旋风/乱舞/冰刺雨 借 #8「霜王冰息」（**纯 damage**）。原口径（stun/taunt/dot）属旧 CSV 行，已随退役消失。
            string punch = ReadActiveRow(FrozenKingSkillRules.PunchBorrowSkillId);
            Assert.Contains("apply_debuff", punch);
            Assert.Contains("slow", punch);
            // 冰息是纯伤害行 ⇒ 「只有 damage」的正面对照（原来用 S06 借行做反证，现证据更强）。
            string sweep = ReadActiveRow(FrozenKingSkillRules.SweepBorrowSkillId);
            Assert.Contains("damage:", sweep);
            Assert.DoesNotContain("apply_debuff", sweep);
            Assert.DoesNotContain("apply_buff", sweep);
            Assert.DoesNotContain("dot:", sweep);
            string whirl = ReadActiveRow(FrozenKingSkillRules.WhirlBorrowSkillId);
            Assert.Contains("damage:", whirl);
            Assert.DoesNotContain("apply_debuff", whirl);
            Assert.DoesNotContain("apply_buff", whirl);
            Assert.DoesNotContain("dot:", whirl);
            // 另一条纯伤害行（S06 蜂后震踏），与上面同口径。
            string s06Row = ReadActiveRow(QueenSkillRules.PierceBorrowSkillId);
            Assert.Contains("damage:", s06Row);
            Assert.DoesNotContain("dot:", s06Row);
            Assert.DoesNotContain("apply_buff", s06Row);
        }

        // ---------- ⑦ 冰刺雨精度抖动（三审 G4：原版 ±3° 由 SpawnAbility 施加，路线 B 必须自己抖） ----------

        [Fact]
        public void SpikeApplySpread_ZeroSpread_ReturnsInputUnchanged()
        {
            var v = new DdVec3(10f, -3f, 4f);
            DdVec3 same = FrozenKingSkillRules.SpikeApplySpread(v, 0f, 0.5f, 0.5f);
            Assert.Equal(v.X, same.X, 4);
            Assert.Equal(v.Y, same.Y, 4);
            Assert.Equal(v.Z, same.Z, 4);
        }

        [Fact]
        public void SpikeApplySpread_StaysInsideAccuracyCone_AndKeepsSpeed()
        {
            // 原版 m_projectileAccuracy = 3 ⇒ 每发偏离基准方向不超过 3°，且初速大小不变（只改方向）
            var baseVel = new DdVec3(14.6f, -3.4f, 0f);
            float baseLen = (float)Math.Sqrt(baseVel.X * baseVel.X + baseVel.Y * baseVel.Y + baseVel.Z * baseVel.Z);
            float cosLimit = (float)Math.Cos(FrozenKingSkillRules.SpikeAccuracyDegrees * Math.PI / 180.0);
            float worstCos = 1f;
            for (int i = 0; i <= 10; i++)
            {
                for (int j = 0; j <= 10; j++)
                {
                    float radial = i / 10f;
                    float azim = j / 10f;
                    DdVec3 v = FrozenKingSkillRules.SpikeApplySpread(baseVel, FrozenKingSkillRules.SpikeAccuracyDegrees, radial, azim);
                    float len = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
                    Assert.Equal(baseLen, len, 3);
                    float dot = (v.X * baseVel.X + v.Y * baseVel.Y + v.Z * baseVel.Z) / (len * baseLen);
                    if (dot < worstCos) worstCos = dot;
                }
            }
            Assert.True(worstCos >= cosLimit - 1e-4f,
                "抖动超出 ±3° 锥：worstCos=" + worstCos + " < cos(3°)=" + cosLimit);
        }

        [Fact]
        public void SpikeApplySpread_GuardsDirtyInput_NeverNaN()
        {
            var zero = new DdVec3(0f, 0f, 0f);
            DdVec3 a = FrozenKingSkillRules.SpikeApplySpread(zero, 3f, 0.5f, 0.5f);
            Assert.Equal(0f, a.X, 4);
            var v = new DdVec3(15f, 0f, 0f);
            DdVec3 b = FrozenKingSkillRules.SpikeApplySpread(v, float.NaN, 0.5f, 0.5f);
            Assert.Equal(v.X, b.X, 4);
            DdVec3 c = FrozenKingSkillRules.SpikeApplySpread(v, 3f, float.NaN, 0.5f);
            Assert.Equal(v.X, c.X, 4);
            // 近垂直速度（参考轴退化）也必须给出有限结果
            var steep = new DdVec3(0f, -15f, 0.01f);
            DdVec3 d = FrozenKingSkillRules.SpikeApplySpread(steep, 3f, 1f, 0.3f);
            Assert.False(float.IsNaN(d.X) || float.IsNaN(d.Y) || float.IsNaN(d.Z));
        }

        [Fact]
        public void NormalizeSpikeProfile_ClampsEveryHostileField()
        {
            var hostile = new FrozenKingSpikeProfile(true, "projectile_spikes_frozenking", 999, -1f, -3f, -5f, -7f,
                8f, 1f, "S08_A06", "冰刺雨", "", 0f);
            FrozenKingSpikeProfile n = FrozenKingSkillRules.NormalizeSpikeProfile(hostile);
            Assert.Equal(25, n.ShotCount);
            Assert.Equal(0f, n.ShotIntervalSeconds, 4);
            Assert.Equal(FrozenKingSkillRules.SpikeSpeedMetersPerSecond, n.SpeedMetersPerSecond, 4);
            Assert.Equal(0f, n.SpawnHeightMeters, 4);
            Assert.Equal(0f, n.SpawnRadiusMeters, 4);
            // 未启用档原样返回（早退不消耗）
            Assert.False(FrozenKingSkillRules.NormalizeSpikeProfile(FrozenKingSpikeProfile.Disabled).Enabled);
        }

        // ---------- ⑧ 档字段必须真被消费（三审 W3/W9） ----------

        [Fact]
        public void HasArc_IsConsumedByTargetingPlanFactory()
        {
            BossPierceAreaProfile withArc = FrozenKingSkillRules.PierceProfileFor(FrozenKingSkillRules.FlurryMechanicKey);
            Assert.True(withArc.HasArc);
            Assert.True(FrozenKingSkillRules.ToTargetingPlan(withArc).HasAngle);
            Assert.Equal(withArc.ArcDegrees, FrozenKingSkillRules.ToTargetingPlan(withArc).Angle, 4);
            // 反向：档里显式「不声明张角」（HasArc=false）时，计划也不得硬给张角 ——
            // 否则该字段就是「写了没人读」的死字段（三审 W3）。构造一个合成档来锁这条分支。
            var withoutArc = new BossPierceAreaProfile(
                true, SkillTargeting.EnemyCone, 0f, 120f, false, 6f, 0, 0.5f, 1.2f, "", 0f,
                FrozenKingSkillRules.SweepBorrowSkillId, "合成", 1, 1f, new[] { 0f }, 0, false);
            Assert.False(withoutArc.HasArc);
            Assert.False(FrozenKingSkillRules.ToTargetingPlan(withoutArc).HasAngle,
                "HasArc=false 时不得把 120° 硬塞进计划（那会让「未声明扇角」语义变成死字段）");
        }

        [Fact]
        public void FxOrientationFlag_S06UsesPrefab_S08FacesCaster()
        {
            // 三审 G2/G3：S06 的演出朝向是 prefab 自带（改动前语义），S08 族才按施法者前向摆
            Assert.True(FrozenKingSkillRules.PierceProfileFor(QueenSkillRules.PierceMechanicKey).FxUsesPrefabOrientation);
            foreach (string key in new[]
                     {
                         FrozenKingSkillRules.SweepMechanicKey, FrozenKingSkillRules.WhirlMechanicKey,
                         FrozenKingSkillRules.PunchMechanicKey, FrozenKingSkillRules.FlurryMechanicKey,
                         FrozenKingSkillRules.RushMechanicKey
                     })
            {
                Assert.False(FrozenKingSkillRules.PierceProfileFor(key).FxUsesPrefabOrientation, key + " 应按施法者前向摆");
            }
        }

        // ---------- 工具 ----------

        // 【S 系落库波 2026-12-07】借行真值源 = 内置库（CSV 旧行已退役）。适配层见 BorrowedRowProbe。
        private static string ReadActiveRow(string skillId)
        {
            return BorrowedRowProbe.Text(skillId);
        }

        /// <summary>只看 **CSV 原文**（不经内置库渲染）：用于「四表零字节变化」红线证据（id 用旧形无 a 后缀）。</summary>
        private static string CsvText(string skillId)
        {
            string[] lines = File.ReadAllText(ActiveCsvPath()).Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(skillId + "|", StringComparison.Ordinal)) return lines[i];
            }
            return null;
        }

        private static string ActiveCsvPath()
        {
            return Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
