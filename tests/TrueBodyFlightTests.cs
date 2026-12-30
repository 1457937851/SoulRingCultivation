using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8 真身自由飞行（波次 m8-truebodyflight 片 1）：Core 纯规则锁。
    // 权威 = m8-truebodyflight-brief.md §2.3/§2.4/§3/§6（尘 2026-12-02 拍板四项）。
    // 片 1.1 修正单 = m8-truebodyflight-fix1.md（新增两组：ShouldPinMaxAirAltitude 四组合、
    // ResolveUnmountOutcome 三路收尾裁决 —— 押的不再只是「函数能跑」，而是「宿主层真照它执行」）。
    // 片 1.2 修正单（同文件追加第三组）：ShouldEnterOrphanOnGateFailure —— 锁「空中判据不许用 IsOnGround()」
    //（它含 m_body.IsSleeping 分支，飞行悬停时会给出假「贴地」）。
    //
    // 说明：宿主层 TrueBodyFlight / PatchTrueBodyFlightMotion 的行为（m_flying 同 tick 生效、降落缓冲零摔伤、
    // 孤儿降落 / ForceExit 重挂滑翔 / UI 让权 / 调试飞行排除）属 Unity 端内范畴，由端内回归验证；
    // 本文件只锁可离线纯测的常量、真值表、裁决表、收尾裁决与有限性护栏。
    //
    // 第 6 节第 8 项（键位共存规则）已在片 2 补齐：纯函数真值表 + 宿主源码锁见
    // tests/ShortcutModifierRulesTests.cs，本文件末尾只留飞行本体相关的两条断言（交叉引用，不重复铺表）。
    public sealed class TrueBodyFlightTests
    {
        // ---------- 第 1 项：常量锁（简报 §3 七项，逐项 3 位精度） ----------

        [Fact]
        public void Constants_AsSpecified()
        {
            Assert.Equal(3f, TrueBodyFlightRules.FlyHoverSeconds, 3);
            Assert.Equal(6f, TrueBodyFlightRules.FlyGlideMps, 3);
            Assert.Equal(13f, TrueBodyFlightRules.FlyBoostMps, 3);
            Assert.Equal(24f, TrueBodyFlightRules.FlySprintMps, 3);
            Assert.Equal(8f, TrueBodyFlightRules.FlyReverseMps, 3);
            Assert.Equal(180f, TrueBodyFlightRules.FlyTurnDegPerSec, 3);
            Assert.Equal(0.4f, TrueBodyFlightRules.FlyGlideDownBias, 3);
        }

        [Fact]
        public void Constants_SpeedOrdering_IsSprintBoostReverseGlide()
        {
            // 手感顺序不可乱（冲刺 > 前进 > 倒退 > 缓降）；将来谁把数值改反了，这条先红。
            Assert.True(TrueBodyFlightRules.FlySprintMps > TrueBodyFlightRules.FlyBoostMps);
            Assert.True(TrueBodyFlightRules.FlyBoostMps > TrueBodyFlightRules.FlyReverseMps);
            Assert.True(TrueBodyFlightRules.FlyReverseMps > TrueBodyFlightRules.FlyGlideMps);
            Assert.True(TrueBodyFlightRules.FlyHoverSeconds > 0f);
            Assert.True(TrueBodyFlightRules.FlyTurnDegPerSec > 0f);
        }

        // ---------- 第 2 项：CanFly 必须与 IsWinged 全武魂一致（派生而非第二份常量） ----------

        [Fact]
        public void CanFly_MatchesIsWingedOnEverySoulId()
        {
            // 真源 = wuhun.csv 在册全表（Embedded 与 CSV 逐字一致，见 WuhunData 注释），共 56 个武魂 id。
            var all = WuhunData.Embedded;
            Assert.True(all.Length >= 50, "WuhunData.Embedded 应该是在册全表（≥50 项），实际 " + all.Length);
            foreach (var def in all)
            {
                Assert.Equal(TrueBodyInputRules.IsWinged(def.Id), TrueBodyInputRules.CanFly(def.Id));
            }

            // 空值/未知 id 两侧同为 false（null 不炸）
            Assert.False(TrueBodyInputRules.CanFly(null));
            Assert.False(TrueBodyInputRules.CanFly(""));
            Assert.False(TrueBodyInputRules.CanFly("NOT_A_SOUL"));
            Assert.Equal(TrueBodyInputRules.IsWinged("NOT_A_SOUL"), TrueBodyInputRules.CanFly("NOT_A_SOUL"));
        }

        [Fact]
        public void CanFly_SetIsExactlyTheSixWingedSouls()
        {
            // 尘 2026-12-02 拍板：可飞范围恰为 7 只翼兽；尘 2026-12-03 再拍板移除 S07 青焰龙王（Fader 模型只有
            // 一侧翅膀，机动性改走陨石天降传送）⇒ 现为 6 只（B05/B13/B16/B20/B26/S04）。
            // 多一只少一只都必须在这里可见。B16 是「原版会飞模型」特例（PhantomRules 仍归 Quadruped，
            // 原因见 TrueBodyInputRules.s_wingedSouls 注释）；B13 在随机池黑名单（新档拿不到，仅老存档可见），
            // 但集合本身包含它——这两点都是有意口径，不是漏配。
            var flyable = new List<string>();
            foreach (var def in WuhunData.Embedded)
            {
                if (TrueBodyInputRules.CanFly(def.Id)) flyable.Add(def.Id);
            }
            flyable.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "B05", "B13", "B16", "B20", "B26", "S04" }, flyable);

            // 与滑翔集合是同一个集合（单源派生）
            var winged = new List<string>(TrueBodyInputRules.WingedSouls);
            winged.Sort(StringComparer.Ordinal);
            Assert.Equal(winged, flyable);
        }

        // ---------- 第 3 项：ShouldFly 真值表（trueActive × canFly × onGround × swimming × inDodge × dead 全 64 组） ----------

        [Fact]
        public void ShouldFly_TruthTable_AllSixtyFourCombinations()
        {
            var values = new[] { false, true };
            int checkedCombos = 0;
            foreach (bool trueActive in values)
            {
                foreach (bool canFly in values)
                {
                    foreach (bool onGround in values)
                    {
                        foreach (bool swimming in values)
                        {
                            foreach (bool inDodge in values)
                            {
                                foreach (bool dead in values)
                                {
                                    // 硬门只有三条：真身在挂 && 可飞武魂 && 非死 && 非泳 && 非翻滚；
                                    // onGround 刻意不参与（落地既不拦起飞也不拦悬停，见 Core 注释）。
                                    bool expected = trueActive && canFly && !dead && !swimming && !inDodge;
                                    bool actual = TrueBodyFlightRules.ShouldFly(
                                        trueActive, canFly, swimming, inDodge, dead, onGround);
                                    Assert.Equal(expected, actual);
                                    checkedCombos++;
                                }
                            }
                        }
                    }
                }
            }
            Assert.Equal(64, checkedCombos);
        }

        [Fact]
        public void ShouldFly_Swimming_AlwaysFalse()
        {
            var values = new[] { false, true };
            foreach (bool trueActive in values)
            foreach (bool canFly in values)
            foreach (bool onGround in values)
            foreach (bool inDodge in values)
            foreach (bool dead in values)
            {
                Assert.False(TrueBodyFlightRules.ShouldFly(trueActive, canFly, true, inDodge, dead, onGround));
            }
        }

        [Fact]
        public void ShouldFly_Dead_AlwaysFalse()
        {
            var values = new[] { false, true };
            foreach (bool trueActive in values)
            foreach (bool canFly in values)
            foreach (bool onGround in values)
            foreach (bool swimming in values)
            foreach (bool inDodge in values)
            {
                Assert.False(TrueBodyFlightRules.ShouldFly(trueActive, canFly, swimming, inDodge, true, onGround));
            }
        }

        [Fact]
        public void ShouldFly_NonFlyableSoul_AlwaysFalse()
        {
            var values = new[] { false, true };
            foreach (bool trueActive in values)
            foreach (bool onGround in values)
            foreach (bool swimming in values)
            foreach (bool inDodge in values)
            foreach (bool dead in values)
            {
                Assert.False(TrueBodyFlightRules.ShouldFly(trueActive, false, swimming, inDodge, dead, onGround));
            }
        }

        [Fact]
        public void ShouldFly_OnGroundDoesNotGate_Favorable_True()
        {
            // 落地是合法起飞点 / 悬停点：落地不许把飞行态判死（否则「地面悬停，抬头+W 即升空」不可能成立）。
            Assert.True(TrueBodyFlightRules.ShouldFly(true, true, false, false, false, true));
            Assert.True(TrueBodyFlightRules.ShouldFly(true, true, false, false, false, false));
        }

        // ---------- 状态机谓词（三态互斥） ----------

        [Fact]
        public void ModePredicates_AreMutuallyExclusive()
        {
            Assert.True(TrueBodyFlightRules.IsFlying(TrueBodyFlyMode.Flying));
            Assert.False(TrueBodyFlightRules.IsFlying(TrueBodyFlyMode.None));
            Assert.False(TrueBodyFlightRules.IsFlying(TrueBodyFlyMode.Descending));

            Assert.True(TrueBodyFlightRules.IsDescending(TrueBodyFlyMode.Descending));
            Assert.False(TrueBodyFlightRules.IsDescending(TrueBodyFlyMode.None));
            Assert.False(TrueBodyFlightRules.IsDescending(TrueBodyFlyMode.Flying));
        }

        // ---------- 第 4 项：ResolveMove 裁决表（六行逐项断言方向与速度） ----------

        // 有俯仰的视线：抬头 2/√5 ≈ 0.894，前进水平 1/√5 ≈ 0.447（W 行的方向必须含 y，否则飞不上去）
        private static readonly DdVec3 LookUp = new DdVec3(1f, 2f, 0f);
        private const float LookUpLen = 2.2360679775f; // √5

        [Fact]
        public void ResolveMove_ForwardWithRun_SprintAlongLookDir()
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: true, backward: false, run: true, onGround: false, sincePoweredSeconds: 0f);
            Assert.Equal(24f, move.SpeedMps, 3);
            Assert.Equal(1f / LookUpLen, move.Dir.X, 3);
            Assert.Equal(2f / LookUpLen, move.Dir.Y, 3);
            Assert.Equal(0f, move.Dir.Z, 3);
            Assert.False(move.IsHover);
        }

        [Fact]
        public void ResolveMove_Forward_BoostAlongLookDir()
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: true, backward: false, run: false, onGround: false, sincePoweredSeconds: 0f);
            Assert.Equal(13f, move.SpeedMps, 3);
            Assert.Equal(1f / LookUpLen, move.Dir.X, 3);
            Assert.Equal(2f / LookUpLen, move.Dir.Y, 3);
            // 抬头就是上升：W 行的 y 分量必须为正（简报 §2.4「抬头=上升」）
            Assert.True(move.Dir.Y > 0f);
        }

        [Fact]
        public void ResolveMove_BackwardOnly_ReverseAlongLookDir()
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: false, backward: true, run: false, onGround: false, sincePoweredSeconds: 99f);
            Assert.Equal(8f, move.SpeedMps, 3);
            Assert.Equal(-1f / LookUpLen, move.Dir.X, 3);
            Assert.Equal(-2f / LookUpLen, move.Dir.Y, 3);
        }

        [Fact]
        public void ResolveMove_ForwardWinsOverBackward()
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: true, backward: true, run: false, onGround: false, sincePoweredSeconds: 0f);
            Assert.Equal(13f, move.SpeedMps, 3); // W 优先（同按不互相抵消）
            Assert.True(move.Dir.Y > 0f);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(2.999f)]
        [InlineData(-5f)] // 负数（时钟回拨/刚刷新）按「刚输入过」= 悬停
        public void ResolveMove_NoInputWithinHoverWindow_Hovers(float sincePowered)
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: false, backward: false, run: false, onGround: false, sincePoweredSeconds: sincePowered);
            Assert.True(move.IsHover);
            Assert.Equal(0f, move.SpeedMps, 3);
            Assert.True(move.Dir.IsZero);
        }

        [Fact]
        public void ResolveMove_NoInputAfterHoverWindow_GlidesWithDownBias()
        {
            var flatLook = new DdVec3(0f, 0f, 1f);
            var move = TrueBodyFlightRules.ResolveMove(flatLook, new DdVec3(0f, 0f, -1f),
                forward: false, backward: false, run: false, onGround: false,
                sincePoweredSeconds: TrueBodyFlightRules.FlyHoverSeconds);
            Assert.Equal(6f, move.SpeedMps, 3);        // 恰好到界（>=）即开始缓降
            Assert.Equal(-0.4f / 1.0770329614f, move.Dir.Y, 3);
            Assert.Equal(1f / 1.0770329614f, move.Dir.Z, 3); // 沿视线水平朝向（+Z），不是沿用前向（-Z）
        }

        [Fact]
        public void ResolveMove_OnGroundNoInput_Hovers()
        {
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: false, backward: false, run: false, onGround: true, sincePoweredSeconds: 99f);
            Assert.True(move.IsHover);
        }

        [Fact]
        public void ResolveMove_OnGroundWithForward_StillAscends()
        {
            // 澄清条款（简报 §2.4 地面行与括注互斥）：动力输入优先于地面行，
            // 否则「地面悬停，抬头+W 即升空」物理上不可能 —— 落地一瞬就被归零，永远离不开地面。
            var move = TrueBodyFlightRules.ResolveMove(LookUp, DdVec3.Zero,
                forward: true, backward: false, run: false, onGround: true, sincePoweredSeconds: 0f);
            Assert.Equal(13f, move.SpeedMps, 3);
            Assert.True(move.Dir.Y > 0f);
        }

        // ---------- 第 5 项：ResolveMove 有限性（NaN / ±Inf / 零向量一律回落悬停） ----------

        public static IEnumerable<object[]> BadLookDirs()
        {
            yield return new object[] { new DdVec3(float.NaN, 0f, 1f) };
            yield return new object[] { new DdVec3(0f, float.NaN, 1f) };
            yield return new object[] { new DdVec3(0f, 0f, float.NaN) };
            yield return new object[] { new DdVec3(float.PositiveInfinity, 0f, 1f) };
            yield return new object[] { new DdVec3(0f, float.NegativeInfinity, 1f) };
            yield return new object[] { new DdVec3(0f, 0f, float.PositiveInfinity) };
            yield return new object[] { DdVec3.Zero };
        }

        [Theory]
        [MemberData(nameof(BadLookDirs))]
        public void ResolveMove_BadLookDir_FallsBackToHover(DdVec3 look)
        {
            // 每一种输入组合都不得把脏值当方向：NaN/Inf/零向量 → 零向量 + 零速度
            var moves = new[]
            {
                TrueBodyFlightRules.ResolveMove(look, DdVec3.Zero, true, false, false, false, 0f),
                TrueBodyFlightRules.ResolveMove(look, DdVec3.Zero, true, false, true, false, 0f),
                TrueBodyFlightRules.ResolveMove(look, DdVec3.Zero, false, true, false, false, 0f),
                TrueBodyFlightRules.ResolveMove(look, DdVec3.Zero, false, false, false, false, 99f),
            };
            foreach (var move in moves)
            {
                Assert.True(move.IsHover);
                Assert.Equal(0f, move.SpeedMps, 3);
                Assert.True(move.Dir.IsZero);
                Assert.True(TrueBodyFlightRules.IsFinite(move.Dir));
            }
        }

        [Theory]
        [MemberData(nameof(BadLookDirs))]
        public void ResolveMove_BadForwardFallback_NeverProducesNan(DdVec3 bad)
        {
            // forwardFlat 是缓降的水平回落源：它坏了也不许产出 NaN，只能回落悬停
            var move = TrueBodyFlightRules.ResolveMove(new DdVec3(0f, 0f, 0f), bad,
                forward: false, backward: false, run: false, onGround: false, sincePoweredSeconds: 99f);
            Assert.True(TrueBodyFlightMoveIsSane(move));
        }

        private static bool TrueBodyFlightMoveIsSane(TrueBodyFlightMove move)
        {
            return TrueBodyFlightRules.IsFinite(move.Dir) && TrueBodyFlightRules.IsFinite(move.SpeedMps);
        }

        [Fact]
        public void ResolveMove_ZeroLookDir_ForwardFallsBackToHover()
        {
            var move = TrueBodyFlightRules.ResolveMove(DdVec3.Zero, DdVec3.Zero,
                forward: true, backward: false, run: false, onGround: false, sincePoweredSeconds: 0f);
            Assert.True(move.IsHover);
        }

        [Fact]
        public void Normalize_NeverProducesNan()
        {
            // 极小向量、零向量、脏向量都不许在归一化处产出 NaN（DdVec3 的 1e-6 下限 + 这里的前置护栏）
            var tiny = new DdVec3(1e-9f, 0f, 0f);
            var move = TrueBodyFlightRules.ResolveMove(tiny, tiny, true, false, false, false, 0f);
            Assert.True(TrueBodyFlightMoveIsSane(move));
            Assert.True(move.IsHover); // 长度低于可用下限 → 视为零方向

            Assert.False(TrueBodyFlightRules.IsFinite(float.NaN));
            Assert.False(TrueBodyFlightRules.IsFinite(float.PositiveInfinity));
            Assert.False(TrueBodyFlightRules.IsFinite(new DdVec3(0f, float.NaN, 0f)));
            Assert.True(TrueBodyFlightRules.IsFinite(new DdVec3(1f, -2f, 3f)));
        }

        // ---------- 第 6 项：缓降方向（y ≈ -0.4/√1.16；水平分量与 FlatHeading 同向） ----------

        [Fact]
        public void Glide_HasExpectedDownwardAngle()
        {
            // 归一化后 y = -0.4 / √(1 + 0.16)，即约 -21.8° 下倾
            float expectedY = -TrueBodyFlightRules.FlyGlideDownBias
                / (float)Math.Sqrt(1f + TrueBodyFlightRules.FlyGlideDownBias * TrueBodyFlightRules.FlyGlideDownBias);
            foreach (var heading in new[]
                     {
                         new DdVec3(1f, 0f, 0f), new DdVec3(0f, 0f, 1f),
                         new DdVec3(-1f, 0f, 1f), new DdVec3(3f, 0f, -4f)
                     })
            {
                var move = TrueBodyFlightRules.ResolveMove(heading, DdVec3.Zero,
                    false, false, false, false, 99f);
                Assert.Equal(expectedY, move.Dir.Y, 3);
                // 水平分量与 FlatHeading 同向（叉积为 0 / 点积为正）
                var flat = heading.NormalizedHorizontal();
                var horiz = new DdVec3(move.Dir.X, 0f, move.Dir.Z).NormalizedHorizontal();
                Assert.Equal(1f, DdVec3.Dot(flat, horiz), 3);
                Assert.Equal(0f, move.Dir.X * flat.Z - move.Dir.Z * flat.X, 3);
                // 三维方向是单位向量
                Assert.Equal(1f, move.Dir.Length3D, 3);
                Assert.Equal(TrueBodyFlightRules.FlyGlideMps, move.SpeedMps, 3);
            }
        }

        [Fact]
        public void Glide_FlatHeadingFallsBackToForwardWhenLookingStraightUp()
        {
            // 垂直向上看：Level 分量为零 → 回落 transform.forward（抹 y 归一化）
            var move = TrueBodyFlightRules.ResolveMove(new DdVec3(0f, 1f, 0f), new DdVec3(0f, 0f, 1f),
                false, false, false, false, 99f);
            Assert.Equal(1f / 1.0770329614f, move.Dir.Z, 3);
            Assert.Equal(-0.4f / 1.0770329614f, move.Dir.Y, 3);
        }

        // ---------- 第 7 项：滑翔 / 飞行互斥（纯函数层表达） ----------

        [Fact]
        public void FlyAndGlide_AreMutuallyExclusive()
        {
            // 互斥红线的纯函数表达：飞行态（Flying/Descending）期间滑翔控制器必须已被卸下。
            // 宿主层 TrueBodyFlight 在起飞时 TrueBodyGlide.Unmount、落地回 None 时重挂，
            // 这条锁保证「将来谁把 KeepsGlideMounted 改成恒 true」会立刻红。
            foreach (TrueBodyFlyMode mode in new[]
                     { TrueBodyFlyMode.None, TrueBodyFlyMode.Flying, TrueBodyFlyMode.Descending })
            {
                bool glideMounted = TrueBodyFlightRules.KeepsGlideMounted(mode);
                bool flying = TrueBodyFlightRules.IsFlying(mode);
                bool descending = TrueBodyFlightRules.IsDescending(mode);
                Assert.False(glideMounted && (flying || descending));
            }
            Assert.True(TrueBodyFlightRules.KeepsGlideMounted(TrueBodyFlyMode.None));
            Assert.False(TrueBodyFlightRules.KeepsGlideMounted(TrueBodyFlyMode.Flying));
            Assert.False(TrueBodyFlightRules.KeepsGlideMounted(TrueBodyFlyMode.Descending));
        }

        // ---------- 片 1.1 修正 5：ShouldPinMaxAirAltitude 四组合真值表 ----------
        //
        // 本波唯一的安全承诺（半空退出零摔伤）就挂在这一个纯函数上：宿主层 TickDescending 直接照它执行。
        // 红队变异自证证实片 1 删掉宿主层的那行调用 39 项测试全绿，所以这里必须把契约钉成数值/真值断言。

        [Theory]
        [InlineData(TrueBodyFlyMode.None, false, false)]
        [InlineData(TrueBodyFlyMode.None, true, false)]
        [InlineData(TrueBodyFlyMode.Flying, false, false)]
        [InlineData(TrueBodyFlyMode.Flying, true, false)]
        [InlineData(TrueBodyFlyMode.Descending, false, true)]
        [InlineData(TrueBodyFlyMode.Descending, true, false)]
        public void ShouldPinMaxAirAltitude_TruthTable(TrueBodyFlyMode mode, bool onGround, bool expected)
        {
            Assert.Equal(expected, TrueBodyFlightRules.ShouldPinMaxAirAltitude(mode, onGround));
        }

        [Fact]
        public void ShouldPinMaxAirAltitude_OnlyDescendingAndOnlyInAir()
        {
            // 只有「降落中 且 未落地」才钉：
            // - 飞行态不钉（免摔由原版 UpdateFlying 每 tick 刷基准负责）；
            // - 未飞态不钉（基准留给原版正常维护）；
            // - 落地那一 tick 不钉（基准是上一物理 tick 的高度，差值远低于 4m 起伤线）。
            Assert.True(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.Descending, false));
            Assert.False(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.Descending, true));
            Assert.False(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.Flying, false));
            Assert.False(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.Flying, true));
            Assert.False(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.None, false));
            Assert.False(TrueBodyFlightRules.ShouldPinMaxAirAltitude(TrueBodyFlyMode.None, true));
        }

        // ---------- 片 1.1 修正 1 + 5：ResolveUnmountOutcome 三路收尾裁决（孤儿降落） ----------

        [Theory]
        [InlineData(TrueBodyFlyMode.None, TrueBodyUnmountOutcome.RemoveRegistry)]
        [InlineData(TrueBodyFlyMode.Flying, TrueBodyUnmountOutcome.EnterOrphanDescending)]
        [InlineData(TrueBodyFlyMode.Descending, TrueBodyUnmountOutcome.StayDescending)]
        public void ResolveUnmountOutcome_ThreeWay(TrueBodyFlyMode mode, TrueBodyUnmountOutcome expected)
        {
            Assert.Equal(expected, TrueBodyFlightRules.ResolveUnmountOutcome(mode));
        }

        [Fact]
        public void ResolveUnmountOutcome_KeepsRegistryWhileAirborne()
        {
            // 修正 1 红线：只要人还在空中（Flying / Descending），真身收尾一律**不得**拆 registry ——
            // 拆了就等于把 m_maxAirAltitude 基准停在撤离高度，落地按 60m 结算 100 点满摔伤。
            Assert.NotEqual(TrueBodyUnmountOutcome.RemoveRegistry,
                TrueBodyFlightRules.ResolveUnmountOutcome(TrueBodyFlyMode.Flying));
            Assert.NotEqual(TrueBodyUnmountOutcome.RemoveRegistry,
                TrueBodyFlightRules.ResolveUnmountOutcome(TrueBodyFlyMode.Descending));
            Assert.Equal(TrueBodyUnmountOutcome.RemoveRegistry,
                TrueBodyFlightRules.ResolveUnmountOutcome(TrueBodyFlyMode.None));
        }

        [Fact]
        public void ResolveUnmountOutcome_CoversEveryMode()
        {
            // 将来谁加第四个飞行态，必须回来给收尾裁决补一行（否则新态会静默落到 RemoveRegistry）。
            Assert.Equal(3, Enum.GetValues(typeof(TrueBodyFlyMode)).Length);
            Assert.Equal(3, Enum.GetValues(typeof(TrueBodyUnmountOutcome)).Length);
            foreach (TrueBodyFlyMode mode in Enum.GetValues(typeof(TrueBodyFlyMode)))
            {
                TrueBodyUnmountOutcome outcome = TrueBodyFlightRules.ResolveUnmountOutcome(mode);
                bool airborne = TrueBodyFlightRules.IsFlying(mode) || TrueBodyFlightRules.IsDescending(mode);
                Assert.Equal(airborne, outcome != TrueBodyUnmountOutcome.RemoveRegistry);
            }
        }

        // ---------- 片 1.2 修正 B：ShouldEnterOrphanOnGateFailure（闸门失败时进孤儿还是强退） ----------
        //
        // 事故画像：原版 Character.IsOnGround()（Character.cs:2854-2861）在 m_lastGroundTouch >= 0.2 时
        // 返回 m_body.IsSleeping()，而 UpdateFlying 从不重置 m_lastGroundTouch —— 飞行中的 IsOnGround()
        // 实际等价于「刚体是否睡眠」。高空静止悬停一旦让刚体 sleep 就被判「贴地」，
        // 若拿它当空中判据，「上天 → 松手悬停 → 等真身到期」这条最典型路径会 ForceExit → 100 点满摔伤。

        [Fact]
        public void ShouldEnterOrphanOnGateFailure_TruthTable_OnGroundNeverMatters()
        {
            var values = new[] { false, true };
            foreach (TrueBodyFlyMode mode in Enum.GetValues(typeof(TrueBodyFlyMode)))
            {
                foreach (bool swimming in values)
                {
                    foreach (bool inDodge in values)
                    {
                        foreach (bool onGround in values)
                        {
                            // 硬判据只有三条：在飞/在降（mode != None）+ 非游泳 + 非翻滚；onGround 刻意不参与。
                            bool expected = mode != TrueBodyFlyMode.None && !swimming && !inDodge;
                            Assert.Equal(expected, TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                                mode, swimming, inDodge, onGround));
                        }
                    }
                }
            }
        }

        [Fact]
        public void ShouldEnterOrphanOnGateFailure_FakeGroundFromSleepingRigidBody_StillOrphans()
        {
            // 修正 B 的正身：onGround=true（其实是刚体睡眠造成的假贴地）也必须进孤儿降落。
            Assert.True(TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                TrueBodyFlyMode.Flying, swimming: false, inDodge: false, onGround: true));
            Assert.True(TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                TrueBodyFlyMode.Descending, swimming: false, inDodge: false, onGround: true));
        }

        [Fact]
        public void ShouldEnterOrphanOnGateFailure_EnvironmentalBlock_ForcesExit()
        {
            // 入水 / 翻滚是环境打断，不承担「钉基准到落地」的义务：进 ForceExit（入水由 UpdateSwimming
            // 自己复位基准，翻滚瞬间贴地）。
            Assert.False(TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                TrueBodyFlyMode.Flying, swimming: true, inDodge: false, onGround: false));
            Assert.False(TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                TrueBodyFlyMode.Flying, swimming: false, inDodge: true, onGround: false));
            Assert.False(TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                TrueBodyFlyMode.None, swimming: false, inDodge: false, onGround: false));
        }

        // ---------- 第 8 项：键位共存规则（片 2 交付，不再欠账） ----------
        //
        // 简报 §6 第 8 项要求锁「裸修饰键按下时 coexist 读法仍为真；isTyping 为真时假」。
        // 完整的真值表（四组合 + 负数口径）与宿主源码锁在 tests/ShortcutModifierRulesTests.cs；
        // 这里保留飞行波本体的两条断言，证明这条规则确实服务于飞行键：
        //   ① 按着 Shift 时，coexist 读法不被裸修饰键排除挡掉（飞行中必须按 Shift 冲刺）；
        //   ② coexist 读法仍保留 isTyping 门禁（打字中不误触起飞/降落）。
        [Fact]
        public void KeyCoexist_BareModifierDoesNotBlock_ContrastWithIsDownSide()
        {
            // ① IsDown 侧（未声明修饰键 + 按着 Shift）：ModifiersSatisfied = !BareModifierBlocks(...) = false
            //    ⇒ 飞行中按住 Shift 冲刺时，IsDown 读不到飞行键（这就是本片要新增共存读法的原因）。
            Assert.True(ShortcutModifierRules.BareModifierBlocks(0, true));
            bool isDownSideWouldPass = !ShortcutModifierRules.BareModifierBlocks(0, true);
            Assert.False(isDownSideWouldPass, "IsDown 侧在「裸键 + 按着 Shift」时必须挡（防串键保护）");
            // ② coexist 侧：根本不调 BareModifierBlocks ⇒ 同一格能被认到（按住 Shift 也能起飞/降落）。
            //    这条分界线由宿主源码锁 key：ShortcutModifierRulesTests.SourceLock_IsDownCoexistSkipsOnlyBareModifierExclusion。
            // ③ 玩家自绑组合键（声明了修饰键）时，两侧都不挡
            Assert.False(ShortcutModifierRules.BareModifierBlocks(1, true));
        }

        [Fact]
        public void KeyCoexist_TypingGateStaysFirstInHostRead()
        {
            string path = Path.Combine(RepoRoot(), "src", "ShortcutInput.cs");
            string source = File.ReadAllText(path).Replace("\r\n", "\n");
            int start = source.IndexOf("public static bool IsDownCoexist(KeyboardShortcut sc, bool isTyping)", StringComparison.Ordinal);
            Assert.True(start > 0, "找不到 IsDownCoexist(KeyboardShortcut, bool)");
            int end = source.IndexOf("public static bool IsHeld(", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 IsDownCoexist 方法尾");
            // 先剔掉注释再匹配（注释里出现同名语句不算数）
            string body = Regex.Replace(source.Substring(start, end - start), @"//[^\n]*", string.Empty);
            int typing = body.IndexOf("if (isTyping) return false;", StringComparison.Ordinal);
            int keyDown = body.IndexOf("return Input.GetKeyDown(sc.MainKey);", StringComparison.Ordinal);
            Assert.True(typing > 0, "coexist 读法丢了 isTyping 门禁 —— 打字时会误触飞行键");
            Assert.True(keyDown > typing, "isTyping 必须是 coexist 读法的第一道守卫");
            // 反向：不许退回 IsDown 语义（那会在按住 Shift 时吞掉飞行键）
            Assert.DoesNotContain("ModifiersSatisfied", body);
        }

        // ---------- 片 4 任务 0：落地判据的睡眠假阳性三层防护 ----------
        //
        // 漏洞：EnterDescending → TickDescending 过去只用 player.IsOnGround() 判落地，而原版
        // Character.IsOnGround()（Character.cs:2854-2861）在 m_lastGroundTouch >= 0.2 时返回
        // m_body.IsSleeping()。高空悬停（无 W/S、速度 0）可能让刚体睡着 ⇒ 按 Y 降落那一 tick
        // 就被判「已贴地」→ 释放 registry、停钉基准 → 从悬停高度自由落体（40m 即 100 点满摔伤）。
        // 同一条判据一边被 Core 注释论证「不可信」（ShouldFly / ShouldEnterOrphanOnGateFailure 剔了 onGround），
        // 一边被用作生死判定，属设计自相矛盾，必须修。

        [Fact]
        public void Constants_MinDescendTicks_IsTwo()
        {
            // 取 2 的理由见常量注释：唤醒与睡眠标志位更新在同一物理步内，最少 1 个 tick，取 2 留余量。
            Assert.Equal(2, TrueBodyFlightRules.MinDescendTicks);
        }

        [Theory]
        [InlineData(true, 0, false)]   // 入降当 tick：哪怕 IsOnGround 说是地，也不准判落地
        [InlineData(true, 1, false)]   // 第二个 tick：刚体刚醒，仍不判
        [InlineData(true, 2, true)]    // 第三个 tick（≥ MinDescendTicks）：落地成立
        [InlineData(true, 3, true)]
        [InlineData(true, 100, true)]
        [InlineData(false, 0, false)]  // 不在落地：永远不结束
        [InlineData(false, 2, false)]
        [InlineData(false, 100, false)]
        [InlineData(true, -1, false)]  // 脏值（负数）按「刚开始」处理，不提前放行
        [InlineData(false, -5, false)]
        public void ShouldFinishDescending_TruthTable(bool onGround, int ticks, bool expected)
        {
            Assert.Equal(expected, TrueBodyFlightRules.ShouldFinishDescending(onGround, ticks));
        }

        [Fact]
        public void ShouldFinishDescending_SleepingFakeGround_DoesNotFinishOnEntryTicks()
        {
            // 这就是本次修的漏洞的纯函数表达：刚体睡着时 IsOnGround() 会给 true，
            // 但入降的前两个物理 tick 一律不许结束缓冲（给 WakeBody 一个完整物理步生效）。
            Assert.False(TrueBodyFlightRules.ShouldFinishDescending(true, 0));
            Assert.False(TrueBodyFlightRules.ShouldFinishDescending(true, TrueBodyFlightRules.MinDescendTicks - 1));
            Assert.True(TrueBodyFlightRules.ShouldFinishDescending(true, TrueBodyFlightRules.MinDescendTicks));
        }

        /// <summary>
        /// 宿主调用点锁：Core 写了没人调 = 没修（仓库三大断环之一）。三条分别钉
        /// ① EnterDescending 先 WakeBody + 归零 tick 计数；② TickDescending 真的调 ShouldFinishDescending；
        /// ③ TakeOff 在反射缺字段时拒结起飞（片 4 任务 1）。
        /// </summary>
        [Fact]
        public void SourceLock_DescendGuardsAreActuallyWiredInHost()
        {
            string source = ReadFlightHost();

            string enter = StripComments(SliceMethod(source,
                "private static void EnterDescending(Player player, FlightState st)",
                "private static void WakeBody("));
            Assert.Contains("WakeBody(player);", enter);
            Assert.Contains("st.DescendTicks = 0;", enter);
            Assert.Contains("PinMaxAirAltitude(player);", enter);
            Assert.True(
                enter.IndexOf("WakeBody(player);", StringComparison.Ordinal)
                < enter.IndexOf("PinMaxAirAltitude(player);", StringComparison.Ordinal),
                "必须先唤醒刚体再钉基准（否则本 tick 原版 UpdateMotion 仍会读 sleeping 作落地结算）");

            string tick = StripComments(SliceMethod(source,
                "private static void TickDescending(Player player, FlightState st)",
                "private static void SyncGlideMount("));
            Assert.Contains("bool finish = TrueBodyFlightRules.ShouldFinishDescending(onGround, st.DescendTicks);", tick);
            Assert.Contains("st.DescendTicks++;", tick);
            Assert.Contains("if (!finish) return;", tick);
            // 反向：不许退回「只看 onGround」（那就是本次修的漏洞原形）
            Assert.DoesNotContain("if (!onGround) return;", tick);

            string takeOff = StripComments(SliceMethod(source,
                "public static bool TakeOff(Player player)",
                "public static bool Land("));
            int guard = takeOff.IndexOf("if (!CanGuaranteeSafeExit())", StringComparison.Ordinal);
            Assert.True(guard > 0, "TakeOff 丢了 CanGuaranteeSafeExit 守卫 —— 反射缺字段会静默起飞，最坏结局从「飞不了」退回「摔死」");
            int refuse = takeOff.IndexOf("return false;", guard, StringComparison.Ordinal);
            Assert.True(refuse > guard, "守卫里必须直接 return false（拒结起飞）");
            Assert.Contains("WarnIfReflectionMissing();", takeOff);
            int gates = takeOff.IndexOf("if (!GatesPass(player, st)) return false;", StringComparison.Ordinal);
            Assert.True(gates > guard, "能力守卫必须在 GatesPass 之前（先判「能不能安全退出」再判真身态）");

            string canExit = StripComments(SliceMethod(source,
                "private static bool CanGuaranteeSafeExit()",
                "private static void PinMaxAirAltitude("));
            Assert.Contains("MaxAirAltitudeField != null", canExit);
            Assert.Contains("BodyField != null", canExit);

            // 第二条「进入 Descending」的路径：Unmount 的孤儿降落分支（真身到期 / 死亡 / 切魂的收尾）
            // —— 它不经 EnterDescending 而是直接写 Mode，正是「悬停睡着 → 真身到期」最常见的触发场景，
            // 漏掉就等于本次修复无效，所以单独立锁。
            string unmount = StripComments(SliceMethod(source,
                "public static void Unmount(Player player)",
                "public static void ForceExit(Player player)"));
            Assert.Contains("WakeBody(player);", unmount);
            Assert.Contains("st.DescendTicks = 0;", unmount);
            Assert.Contains("st.Mode = TrueBodyFlyMode.Descending;", unmount);
        }

        [Fact]
        public void SourceLock_WakeBodyUsesReflectedRigidbody()
        {
            string source = ReadFlightHost();
            string wake = StripComments(SliceMethod(source,
                "private static void WakeBody(Player player)",
                "private static bool CanGuaranteeSafeExit()"));
            Assert.Contains("BodyField.GetValue(player) as Rigidbody", wake);
            Assert.Contains("body.WakeUp();", wake);
            // 反射缺失不能抛：先判 BodyField 再取值
            Assert.Contains("BodyField == null", wake);
        }

        // ---------- A1（2026-12-30 尘拍板）：飞行冲刺耗体力 — 原版 Player.CheckRun 同公式 ----------

        [Theory]
        // skillFactor 0 / 0.5 / 1 对应原版 Mathf.Lerp(1, 0.5, sf) = 1 / 0.75 / 0.5，乘 m_runStaminaDrain(=10)
        [InlineData(0f, 0f, 0f, 10f)]
        [InlineData(0.5f, 0f, 0f, 7.5f)]
        [InlineData(1f, 0f, 0f, 5f)]
        // 装备移速修正：num -= num * moveMod
        [InlineData(0f, 0.2f, 0f, 8f)]
        // 装备奔跑修正：num += num * runMod（×移速修正之后再乘）
        [InlineData(0f, 0f, 0.1f, 11f)]
        [InlineData(1f, 0.2f, 0.1f, 4.4f)]   // 5 × 0.8 × 1.1 = 4.4
        public void SprintStaminaPerSecond_MatchesVanillaCheckRunFormula(float sf, float moveMod, float runMod, float expected)
        {
            // 行实现（与反编译 Player.CheckRun 逐句对应）：
            //   num = m_runStaminaDrain * Mathf.Lerp(1, 0.5, sf)
            //   num -= num * GetEquipmentMovementModifier()
            //   num += num * GetEquipmentRunStaminaModifier()
            float lerp = 1f + (0.5f - 1f) * sf;
            float num = 10f * lerp;
            num -= num * moveMod;
            num += num * runMod;
            Assert.Equal(num, TrueBodyFlightRules.SprintStaminaPerSecond(sf, moveMod, runMod), 4);
            // 行内 InlineData 的 expected 只是人读对照（上一条已满足时再校验一次，防表写错）：
            Assert.Equal(expected, TrueBodyFlightRules.SprintStaminaPerSecond(sf, moveMod, runMod), 3);
        }

        [Theory]
        [InlineData(float.NaN, 0f, 0f, 10f)]              // 技能系数 NaN ⇒ 按 0 档（lerp=1）
        [InlineData(float.PositiveInfinity, 0f, 0f, 10f)]
        [InlineData(0f, float.NaN, 0f, 10f)]               // 装备修正 NaN ⇒ 当 0（不乘不动）
        [InlineData(0f, 0f, float.NegativeInfinity, 10f)]
        [InlineData(2f, 0f, 0f, 5f)]                        // sf > 1 钳到 1
        [InlineData(-1f, 0f, 0f, 10f)]                      // sf < 0 钳到 0
        [InlineData(0f, 2f, 0f, 0f)]                        // 减成负数 ⇒ 下限 0
        [InlineData(0f, 0f, -5f, 0f)]                        // 同样下限 0
        public void SprintStaminaPerSecond_NonFiniteAndOutOfRange_NeverGoesBad(float sf, float moveMod, float runMod, float expected)
        {
            float v = TrueBodyFlightRules.SprintStaminaPerSecond(sf, moveMod, runMod);
            Assert.Equal(expected, v, 3);
            Assert.True(TrueBodyFlightRules.IsFinite(v));
            Assert.True(v >= 0f);
        }

        [Fact]
        public void SprintStaminaPerTick_IsDrainTimesMoveRateTimesDt()
        {
            // 原版：UseStamina(dt * num2 * Game.m_moveStaminaRate)
            Assert.Equal(10f * 1f * 0.02f, TrueBodyFlightRules.SprintStaminaPerTick(10f, 1f, 0.02f), 5);
            Assert.Equal(10f * 2f * 0.02f, TrueBodyFlightRules.SprintStaminaPerTick(10f, 2f, 0.02f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(0f, 1f, 0.02f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(10f, 0f, 0.02f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(10f, 1f, 0f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(10f, 1f, -0.02f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(float.NaN, 1f, 0.02f), 5);
            Assert.Equal(0f, TrueBodyFlightRules.SprintStaminaPerTick(10f, float.PositiveInfinity, 0.02f), 5);
        }

        [Fact]
        public void IsSprinting_TrueOnlyForForwardPlusRunMove()
        {
            DdVec3 look = new DdVec3(1f, 0f, 0f);
            DdVec3 fwd = new DdVec3(1f, 0f, 0f);
            Assert.True(TrueBodyFlightRules.IsSprinting(
                TrueBodyFlightRules.ResolveMove(look, fwd, forward: true, backward: false, run: true, onGround: false, sincePoweredSeconds: 0f)));
            Assert.False(TrueBodyFlightRules.IsSprinting(
                TrueBodyFlightRules.ResolveMove(look, fwd, forward: true, backward: false, run: false, onGround: false, sincePoweredSeconds: 0f)));
            // 倒退 + 按 Shift 仍是倒退档（8 m/s）⇒ 不扣体力
            Assert.False(TrueBodyFlightRules.IsSprinting(
                TrueBodyFlightRules.ResolveMove(look, fwd, forward: false, backward: true, run: true, onGround: false, sincePoweredSeconds: 0f)));
            // 悬停 / 缓降 ⇒ 不扣
            Assert.False(TrueBodyFlightRules.IsSprinting(TrueBodyFlightMove.Hover));
            Assert.False(TrueBodyFlightRules.IsSprinting(
                TrueBodyFlightRules.ResolveMove(look, fwd, forward: false, backward: false, run: false, onGround: false, sincePoweredSeconds: 99f)));
        }

        [Fact]
        public void CanSprint_RequiresBothRunInputAndStamina()
        {
            Assert.True(TrueBodyFlightRules.CanSprint(true, true));
            Assert.False(TrueBodyFlightRules.CanSprint(true, false));   // 没体力不能冲刺 ⇒ 回落普通飞行
            Assert.False(TrueBodyFlightRules.CanSprint(false, true));
            Assert.False(TrueBodyFlightRules.CanSprint(false, false));
        }

        /// <summary>
        /// 宿主调用点锁（A1）：Core 写了没人调 = 没实装。三条：
        /// ① TickFlying 冲刺档才扣（普通飞行不扣）；② ResolveInput 用 CanSprint(…, HaveStamina()) 压冲刺档；
        /// ③ DrainSprintStamina 真的走了原版四段（技能系数 / 装备修正 / SE ref 修正 / Game.m_moveStaminaRate）且用 UseStamina。
        /// </summary>
        [Fact]
        public void SourceLock_SprintStaminaIsActuallyWiredInHost()
        {
            string source = ReadFlightHost();

            string tick = StripComments(SliceMethod(source,
                "private static void TickFlying(Player player, FlightState st)",
                "private static void DrainSprintStamina(Player player, TrueBodyFlightMove move)"));
            Assert.Contains("if (TrueBodyFlightRules.IsSprinting(move)) DrainSprintStamina(player, move);", tick);

            string resolve = StripComments(SliceMethod(source,
                "private static TrueBodyFlightMove ResolveInput(Player player, FlightState st)",
                "// ---------- 内部工具 ----------"));
            Assert.Contains("TrueBodyFlightRules.CanSprint(ZInput.GetButton(\"Run\"), player.HaveStamina())", resolve);

            string drain = StripComments(SliceMethod(source,
                "private static void DrainSprintStamina(Player player, TrueBodyFlightMove move)",
                "private static void TickDescending(Player player, FlightState st)"));
            Assert.Contains("TrueBodyFlightRules.SprintStaminaPerSecond(", drain);
            Assert.Contains("player.GetSkillFactor(Skills.SkillType.Run)", drain);
            Assert.Contains("player.GetEquipmentMovementModifier()", drain);
            Assert.Contains("player.GetEquipmentRunStaminaModifier()", drain);
            Assert.Contains("seman.ModifyRunStaminaDrain(", drain);
            Assert.Contains("Game.m_moveStaminaRate", drain);
            Assert.Contains("TrueBodyFlightRules.SprintStaminaPerTick(", drain);
            Assert.Contains("player.UseStamina(cost)", drain);
        }

        // ---------- 宿主源码读取 + 切片助手 ----------

        private static string ReadFlightHost()
        {
            string path = Path.Combine(RepoRoot(), "src", "TrueBodyFlight.cs");
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string SliceMethod(string source, string fromMarker, string toMarker)
        {
            int start = source.IndexOf(fromMarker, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法起点：" + fromMarker);
            int end = source.IndexOf(toMarker, start + fromMarker.Length, StringComparison.Ordinal);
            Assert.True(end > start, "找不到方法终点：" + toMarker);
            return source.Substring(start, end - start);
        }

        // 源码锁先剔注释再匹配（仓库铁律：注释里出现同名调用不算数）
        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧实现是正则 `//[^\n]*`（不认字符串、不剥块注释）；探针核对本文件实际输入 src 语料逐字节相同，委托后字符串内 // 不再被误剥。</summary>
        private static string StripComments(string source)
        {
            return SourceLockKit.StripComments(source);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
