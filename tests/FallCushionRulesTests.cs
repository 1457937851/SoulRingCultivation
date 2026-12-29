using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 脚下平台「消失后坠落缓冲」Core 纯规则测试（truebody-words-fallcushion 任务 B，尘拍板）：
    /// 只有「技能关闭 / 到期 / 断魂等平台消失」时给施法者落地前缓冲（落地零摔伤）；
    /// 玩家自己跳出板边 / 走出板 ⇒ 板未销毁 ⇒ 不挂缓冲 ⇒ 原版摔伤照常。
    ///
    /// <para>本文件锁状态机（Idle/Armed/Active 迁移与 pin 判据）；宿主接线（消失时挂载、重施放取消、退世界清空、
    /// 只走 CharacterAirAltitude.PinToCurrentHeight 且受 ShouldPin 门控）在
    /// <see cref="FootPlatformFallCushionLockTests"/> 源码锁。</para>
    /// </summary>
    public sealed class FallCushionRulesTests
    {
        // 六维判据的「全正常」基线（不死/不附着/不传送/在地/不在液体/不游泳）
        private static readonly bool F = false;
        private static readonly bool T = true;

        private static FallCushionState Step(FallCushionState s, bool dead = false, bool attached = false,
            bool teleporting = false, bool onGround = true, bool inLiquid = false, bool swimming = false, float dt = 0.02f)
        {
            return FallCushionRules.Step(s, dt, dead, attached, teleporting, onGround, inLiquid, swimming);
        }

        // ============================================================================================
        // 一、常量与静态判据
        // ============================================================================================

        [Fact]
        public void ArmedTimeout_IsHalfSecond_AndCoversVanillaGroundLag()
        {
            Assert.Equal(0.5f, FallCushionRules.ArmedTimeoutSeconds, 4);
            // 原版 Character.IsOnGround() = m_lastGroundTouch < 0.2 ? true : m_body.IsSleeping()：
            // 板消失后约 0.2s 内仍返回 true（而人已在往下掉）⇒ Armed 窗口必须大于 0.2
            Assert.True(FallCushionRules.ArmedTimeoutSeconds > 0.2f);
            // 也不能长到把「站在实地上关板后很快走跳崖」误算成平台坠落
            Assert.True(FallCushionRules.ArmedTimeoutSeconds <= 1f);
        }

        [Fact]
        public void Arm_StartsArmed_WithZeroElapsed()
        {
            FallCushionState s = FallCushionRules.Arm();
            Assert.Equal(FallCushionPhase.Armed, s.Phase);
            Assert.Equal(0f, s.ArmedElapsedSeconds);
        }

        [Fact]
        public void Idle_IsDefault()
        {
            FallCushionState s = FallCushionRules.Idle();
            Assert.Equal(FallCushionPhase.Idle, s.Phase);
            Assert.Equal(0f, s.ArmedElapsedSeconds);
        }

        [Fact]
        public void ShouldPin_OnlyInActive_IsEngaged_InArmedAndActive()
        {
            Assert.False(FallCushionRules.ShouldPin(FallCushionPhase.Idle));
            Assert.False(FallCushionRules.ShouldPin(FallCushionPhase.Armed));
            Assert.True(FallCushionRules.ShouldPin(FallCushionPhase.Active));

            Assert.False(FallCushionRules.IsEngaged(FallCushionPhase.Idle));
            Assert.True(FallCushionRules.IsEngaged(FallCushionPhase.Armed));
            Assert.True(FallCushionRules.IsEngaged(FallCushionPhase.Active));
        }

        // ============================================================================================
        // 二、Idle：任何输入都保持 Idle（没挂缓冲 = 原版摔伤照常 ⇒ 必须永不自发启动）
        // ============================================================================================

        [Fact]
        public void Idle_NeverStartsByItself_UnderAnyInputCombination()
        {
            for (int mask = 0; mask < 64; mask++)
            {
                bool dead = (mask & 1) != 0, attached = (mask & 2) != 0, teleporting = (mask & 4) != 0;
                bool onGround = (mask & 8) != 0, inLiquid = (mask & 16) != 0, swimming = (mask & 32) != 0;
                FallCushionState next = FallCushionRules.Step(FallCushionRules.Idle(), 0.02f, dead, attached, teleporting,
                    onGround, inLiquid, swimming);
                Assert.Equal(FallCushionPhase.Idle, next.Phase);
                Assert.False(FallCushionRules.ShouldPin(next.Phase));
            }
        }

        // ============================================================================================
        // 三、Armed（等离地）→ Active（空中每帧 pin）→ 落地解除
        // ============================================================================================

        [Fact]
        public void Armed_WaitsWhileGrounded_ThenBecomesActiveWhenAirborne()
        {
            FallCushionState s = FallCushionRules.Arm();
            // 板消失后最初几帧：原版接触判定仍报「在地」⇒ 留在 Armed（不 pin）
            s = Step(s, onGround: true, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Armed, s.Phase);
            Assert.True(s.ArmedElapsedSeconds > 0f);
            Assert.False(FallCushionRules.ShouldPin(s.Phase));
            s = Step(s, onGround: true, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Armed, s.Phase);

            // 离地 ⇒ Active（本帧起 pin）
            s = Step(s, onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);
            Assert.True(FallCushionRules.ShouldPin(s.Phase));
            Assert.Equal(0f, s.ArmedElapsedSeconds); // 进 Active 后计时清零（Active 不超时）
        }

        [Fact]
        public void Arm_ThenAlreadyAirborne_InOneStep_EntersActive()
        {
            FallCushionState s = Step(FallCushionRules.Arm(), onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);
            Assert.True(FallCushionRules.ShouldPin(s.Phase));
        }

        [Fact]
        public void Active_StaysActiveWhileAirborne_NoTimeout()
        {
            FallCushionState s = FallCushionRules.Arm();
            s = Step(s, onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);
            // 长时间高空坠落（10 秒）仍保持 Active（否则后半程不再 pin ⇒ 落地按旧高差结算）
            for (int i = 0; i < 500; i++)
            {
                s = Step(s, onGround: false, dt: 0.02f);
                Assert.Equal(FallCushionPhase.Active, s.Phase);
                Assert.True(FallCushionRules.ShouldPin(s.Phase));
            }
        }

        [Fact]
        public void Active_Landing_ReleasesOnce_AndNeverReArmsByItself()
        {
            FallCushionState s = FallCushionRules.Arm();
            s = Step(s, onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);

            // 落地一次 ⇒ Idle（不 pin 了）
            s = Step(s, onGround: true, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, s.Phase);
            Assert.False(FallCushionRules.ShouldPin(s.Phase));
            Assert.False(FallCushionRules.IsEngaged(s.Phase));

            // 之后正常跳崖（离地很久）：必须保持 Idle ⇒ 原版摔伤照常（防「落地一次永久免伤」）
            for (int i = 0; i < 300; i++)
            {
                s = Step(s, onGround: false, dt: 0.02f);
                Assert.Equal(FallCushionPhase.Idle, s.Phase);
                Assert.False(FallCushionRules.ShouldPin(s.Phase));
            }
        }

        [Fact]
        public void FullRealisticSequence_ArmGroundedLag_Airborne_Land_ZeroCushion()
        {
            // ① 板消失那一帧起：IsOnGround 仍 true（原版滞后 0.2s = 10 帧）⇒ 留在 Armed 不 pin
            FallCushionState s = FallCushionRules.Arm();
            for (int i = 0; i < 10; i++)
            {
                s = Step(s, onGround: true, dt: 0.02f);
                Assert.Equal(FallCushionPhase.Armed, s.Phase);
                Assert.False(FallCushionRules.ShouldPin(s.Phase));
            }
            Assert.True(s.ArmedElapsedSeconds < FallCushionRules.ArmedTimeoutSeconds,
                "0.2s 地面判定滞后必须短于 ArmedTimeout（否则等不到离地就超时）");
            // ② 第 11 帧 IsOnGround 转假 ⇒ Active
            s = Step(s, onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);
            // ③ 空中 1 秒（50 帧）每帧 pin
            for (int i = 0; i < 50; i++)
            {
                s = Step(s, onGround: false, dt: 0.02f);
                Assert.True(FallCushionRules.ShouldPin(s.Phase));
            }
            // ④ 落地 ⇒ Idle
            s = Step(s, onGround: true, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, s.Phase);
        }

        // ============================================================================================
        // 四、超时：一直站在实地上 ⇒ Armed 过期回 Idle（不永久挂着）
        // ============================================================================================

        [Fact]
        public void Armed_TimesOut_WhenPlayerNeverLeavesGround()
        {
            FallCushionState s = FallCushionRules.Arm();
            float t = 0f;
            while (t < FallCushionRules.ArmedTimeoutSeconds - 0.03f)
            {
                s = Step(s, onGround: true, dt: 0.02f);
                t += 0.02f;
                Assert.Equal(FallCushionPhase.Armed, s.Phase);
            }
            // 跨过上限：回 Idle
            bool timedOut = false;
            for (int i = 0; i < 5 && !timedOut; i++)
            {
                s = Step(s, onGround: true, dt: 0.02f);
                if (s.Phase == FallCushionPhase.Idle) timedOut = true;
            }
            Assert.True(timedOut, "站地不动超过 ArmedTimeoutSeconds 必须回 Idle（否则等于永久免摔伤）");
            Assert.False(FallCushionRules.IsEngaged(s.Phase));
        }

        [Fact]
        public void Armed_TimeoutBoundary_IsStrictLessThan()
        {
            // 恰在上限帧：仍 Armed（< 上限）；再跨一步 ⇒ Idle
            var s = new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = 0.4f };
            s = FallCushionRules.Step(s, 0.09f, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Armed, s.Phase); // 0.49 < 0.5
            s = FallCushionRules.Step(s, 0.01f, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Idle, s.Phase);  // 0.50 不 < 0.5
        }

        [Fact]
        public void Armed_TimeoutIsCountedOnlyWhileGrounded()
        {
            // 计时只在 Armed 里累计；进了 Active 就不再累计、也不超时（高空长时间坠落不受上限影响）
            var s = new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = 0.49f };
            s = FallCushionRules.Step(s, 0.1f, F, F, F, onGround: false, F, F);
            Assert.Equal(FallCushionPhase.Active, s.Phase); // 已离地：离地判据优先于超时
            Assert.Equal(0f, s.ArmedElapsedSeconds);
        }

        // ============================================================================================
        // 五、液体 / 游泳 / 死亡 / 附着 / 传送：解除
        // ============================================================================================

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void Armed_EndsWhenAlreadyInWater(bool inLiquid, bool swimming)
        {
            FallCushionState s = Step(FallCushionRules.Arm(), onGround: true, inLiquid: inLiquid, swimming: swimming, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, s.Phase);
        }

        [Theory]
        [InlineData(true, false)] // 入液体
        [InlineData(false, true)] // 游泳
        public void Active_EndsOnLiquidOrSwimming(bool inLiquid, bool swimming)
        {
            FallCushionState s = Step(FallCushionRules.Arm(), onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, s.Phase);
            s = Step(s, onGround: false, inLiquid: inLiquid, swimming: swimming, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, s.Phase);
            Assert.False(FallCushionRules.ShouldPin(s.Phase));
        }

        [Theory]
        [InlineData(true, false, false)]  // 死亡
        [InlineData(false, true, false)]  // 附着（坐船/被抓）
        [InlineData(false, false, true)]  // 传送中
        public void Armed_AndActive_EndOnDeadAttachedTeleporting(bool dead, bool attached, bool teleporting)
        {
            FallCushionState armed = Step(FallCushionRules.Arm(), dead: dead, attached: attached, teleporting: teleporting,
                onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, armed.Phase);

            FallCushionState active = Step(FallCushionRules.Arm(), onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Active, active.Phase);
            active = Step(active, dead: dead, attached: attached, teleporting: teleporting, onGround: false, dt: 0.02f);
            Assert.Equal(FallCushionPhase.Idle, active.Phase);
        }

        // ============================================================================================
        // 六、脏入参防护
        // ============================================================================================

        [Fact]
        public void DirtyDelta_IsTreatedAsZero_NeverNegativeOrStuck()
        {
            var s = new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = 0.2f };
            FallCushionState afterNan = FallCushionRules.Step(s, float.NaN, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Armed, afterNan.Phase);
            Assert.Equal(0.2f, afterNan.ArmedElapsedSeconds, 4); // NaN dt 不加时

            FallCushionState afterNeg = FallCushionRules.Step(s, -5f, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Armed, afterNeg.Phase);
            Assert.Equal(0.2f, afterNeg.ArmedElapsedSeconds, 4);

            FallCushionState afterInf = FallCushionRules.Step(s, float.PositiveInfinity, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Armed, afterInf.Phase);
            Assert.Equal(0.2f, afterInf.ArmedElapsedSeconds, 4);
        }

        [Fact]
        public void DirtyElapsedNaN_ExpiresInsteadOfHangingForever()
        {
            var s = new FallCushionState { Phase = FallCushionPhase.Armed, ArmedElapsedSeconds = float.NaN };
            FallCushionState next = FallCushionRules.Step(s, 0.02f, F, F, F, T, F, F);
            Assert.Equal(FallCushionPhase.Idle, next.Phase);
        }

        [Fact]
        public void UnknownPhase_TreatedAsNotEngaged()
        {
            var s = new FallCushionState { Phase = (FallCushionPhase)99 };
            FallCushionState next = FallCushionRules.Step(s, 0.02f, F, F, F, onGround: false, F, F);
            Assert.Equal(FallCushionPhase.Idle, next.Phase);
        }
    }
}
