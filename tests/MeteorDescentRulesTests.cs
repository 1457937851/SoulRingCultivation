using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8 S07 重定位波「陨石视角演出」纯规则 + 接线源码锁。
    /// 片 3 建立；**片 6（m8-s07-meteor-s6）按尘 2026-12-03 拍板形态重构**：传送先行 + 纯垂直砸落（150m / 7s）
    /// + 全队可见（保留原版 ZNetView）+ 300s 专属 CD。
    ///
    /// 为什么演出时序一定要下沉 Core：演出本体是「等传送 → 抬到 150m → 垂直砸 7s → 落地同帧爆炸 + AoE」，
    /// 靠端内肉眼盯屏幕才能验的部分，离线只能靠**把判定抽成纯函数**才有可测出点
    /// （红队 A4 同型教训：宿主层几何/时序变异全绿）。
    ///
    /// 三层保护：
    /// <list type="number">
    /// <item><b>常量锁</b>：150m 下坠高度 / 7s 下坠时长 / 300s 专属 CD / 16s 传送在途上限 / 2m 净空抬升全是 Core 出厂常量；
    ///   宿主禁写第二份数字（否则「删掉 7s」这类变异无人察觉）；旧值反锁 + 删除项反射锁。</item>
    /// <item><b>行为锁</b>：阶段判定真值表（硬中止优先 / 传送在途 / 飞行段 / 落地）+ 进度曲线 + 净空结论 + 保护窗口派生。</item>
    /// <item><b>接线锁</b>：宿主真的按判据分流了（传送先行顺序、纯垂直、落地同帧、武装态入口、退费、审计授权走 Core、探针），
    ///   源码锁一律先剔注释再匹配。</item>
    /// </list>
    /// </summary>
    public sealed class MeteorDescentRulesTests
    {
        // ============================================================================================
        // ① 常量锁（宿主禁写第二份数字）
        // ============================================================================================

        [Fact]
        public void Constants_AreTheAgreedFactoryValues()
        {
            Assert.Equal(150f, MeteorDescentRules.MeteorDescentStartHeightMeters, 3);
            Assert.Equal(7f, MeteorDescentRules.MeteorDescentDurationSeconds, 3);
            Assert.Equal(16f, MeteorDescentRules.MeteorPreDescentWaitTimeoutSeconds, 3);
            Assert.Equal(2f, MeteorDescentRules.MarkedPointLandingClearanceLiftMeters, 3);
            Assert.Equal(300f, MeteorDescentRules.MeteorDescentCdSeconds, 3);
            Assert.Equal(3f, MeteorDescentRules.MeteorPostLandingProtectionSeconds, 3);
        }

        [Fact]
        public void OldFactoryValues_AreGone()
        {
            // 反锁（片 6）：旧值一个都不许静静地回来（回来 = 端内观感/手感全变，必须先改这条锁）
            Assert.NotEqual(60f, MeteorDescentRules.MeteorDescentStartHeightMeters);
            Assert.NotEqual(2.8f, MeteorDescentRules.MeteorDescentDurationSeconds);
            Assert.NotEqual(6f, MeteorDescentRules.MeteorDescentCdSeconds);
        }

        [Fact]
        public void DeletedTimingConstants_StayDeleted()
        {
            // 片 6 删除项逐条上报：时序分层延迟（0.8s/0.15s）+ 演出中传送超时 + 水平进度函数。
            // 用反射锁「字段/方法不存在」—— 谁把等待门或水平轨迹加回来，编译/测试立刻红。
            const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
            Assert.Null(typeof(MeteorDescentRules).GetField("MeteorPostTeleportFxDelaySeconds", pub));
            Assert.Null(typeof(MeteorDescentRules).GetField("MeteorLocalLandingFxDelaySeconds", pub));
            Assert.Null(typeof(MeteorDescentRules).GetField("MeteorTeleportWaitTimeoutSeconds", pub));
            Assert.Null(typeof(MeteorDescentRules).GetMethod("ShouldPlayLandingFx", pub));
            Assert.Null(typeof(MeteorDescentRules).GetMethod("ResolveLandingFxDelaySeconds", pub));
            Assert.Null(typeof(MeteorDescentRules).GetMethod("DescentHorizontalProgress", pub));
        }

        [Fact]
        public void ProtectionWindow_IsDerivedFromTheDescentDuration()
        {
            // 片 6：保护窗口（无敌 + 免摔账本）= 下坠时长 + 落地余量。片 3 的固定 6s 会被 7s 下坠甩在后面（落地裸奔）。
            Assert.Equal(MeteorDescentRules.MeteorDescentDurationSeconds + MeteorDescentRules.MeteorPostLandingProtectionSeconds,
                MeteorDescentRules.ResolveProtectionWindowSeconds(), 3);
            Assert.True(MeteorDescentRules.ResolveProtectionWindowSeconds()
                        > MeteorDescentRules.MeteorDescentDurationSeconds);
            // 宿主无敌窗口必须从 Core 派生（禁写第二份 6f/9f 结果值——片 3 的固定 6s 就是这么过期的）
            string host = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            Assert.Contains(
                "public static readonly float TravelInvulnerableSeconds = MeteorDescentRules.ResolveProtectionWindowSeconds();",
                host);
            Assert.DoesNotContain("TravelInvulnerableSeconds = 6f", host);
        }

        [Fact]
        public void Duration_IsInsideTheAgreedWindow()
        {
            // 尘拍板 6~8s（取中值 7s）；高度 150m ⇒ 150/7 ≈ 21.4m/s，与片 3 的 60m/2.8s 同速
            Assert.InRange(MeteorDescentRules.MeteorDescentDurationSeconds, 6f, 8f);
            Assert.True(MeteorDescentRules.MeteorDescentStartHeightMeters >= 150f);
            // 专项 CD 必须是终极大招量级（6s 通用机制 CD 会把位移刷成循环）
            Assert.True(MeteorDescentRules.MeteorDescentCdSeconds >= 60f);
        }

        // ============================================================================================
        // ② 阶段判定真值表
        // ============================================================================================

        [Fact]
        public void Phase_HardAbortWinsOverEverything()
        {
            // 死了/切世界/异常 ⇒ 无论时间轴走到哪都必须 Recovering（否则会继续搬一个死人或空引用）
            foreach (float elapsed in new[] { -5f, 0f, 1f, 2.7f, 2.9f, 10f })
            {
                Assert.Equal(MeteorDescentPhase.Recovering,
                    MeteorDescentRules.JudgeMeteorDescentPhase(elapsed, true, true));
                Assert.Equal(MeteorDescentPhase.Recovering,
                    MeteorDescentRules.JudgeMeteorDescentPhase(elapsed, false, true));
            }
        }

        [Fact]
        public void Phase_NaNElapsedIsRecovering()
        {
            Assert.Equal(MeteorDescentPhase.Recovering,
                MeteorDescentRules.JudgeMeteorDescentPhase(float.NaN, true, false));
        }

        [Fact]
        public void Phase_TeleportingUntilLanded()
        {
            // 片 6「传送先行」：传送没落定 ⇒ 永远是 Teleporting（这时我们一帧都不接管位置）
            Assert.Equal(MeteorDescentPhase.Teleporting,
                MeteorDescentRules.JudgeMeteorDescentPhase(-0.01f, false, false));
            Assert.Equal(MeteorDescentPhase.Teleporting,
                MeteorDescentRules.JudgeMeteorDescentPhase(99f, false, false));
            // 传送已落定但还没起演（elapsed < 0）仍是 Teleporting：绝不进 Flying 拿负时间轴算进度
            Assert.Equal(MeteorDescentPhase.Teleporting,
                MeteorDescentRules.JudgeMeteorDescentPhase(-3f, true, false));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.5f)]
        [InlineData(6.99f)]
        public void Phase_FlyingWithinDuration_OnlyAfterTeleportDone(float elapsed)
        {
            // 传送落定后，下坠时长内一律 Flying（片 3 那种「飞行期传送可以在途」的重叠窗口已不存在）
            Assert.Equal(MeteorDescentPhase.Flying,
                MeteorDescentRules.JudgeMeteorDescentPhase(elapsed, true, false));
            // 同一个时间轴但传送没落定 ⇒ 仍是 Teleporting
            Assert.Equal(MeteorDescentPhase.Teleporting,
                MeteorDescentRules.JudgeMeteorDescentPhase(elapsed, false, false));
        }

        [Fact]
        public void Phase_LandingAfterDuration()
        {
            Assert.Equal(MeteorDescentPhase.Landing,
                MeteorDescentRules.JudgeMeteorDescentPhase(MeteorDescentRules.MeteorDescentDurationSeconds, true, false));
            Assert.Equal(MeteorDescentPhase.Landing,
                MeteorDescentRules.JudgeMeteorDescentPhase(7.5f, true, false));
            // 时间轴再长也不会自己回 Recovering（死亡/抛异常/传送在途超上限才走 Recovering）
            Assert.Equal(MeteorDescentPhase.Landing,
                MeteorDescentRules.JudgeMeteorDescentPhase(999f, true, false));
        }

        // ============================================================================================
        // ③ 进度曲线（线性进度 + 纯垂直加速）
        // ============================================================================================

        [Theory]
        [InlineData(-1f, 0f)]
        [InlineData(0f, 0f)]
        [InlineData(3.5f, 0.5f)]
        [InlineData(7f, 1f)]
        [InlineData(9f, 1f)]
        public void DescentProgress_IsLinearAndClamped(float elapsed, float expected)
        {
            Assert.Equal(expected, MeteorDescentRules.DescentProgress(elapsed), 3);
        }

        [Fact]
        public void VerticalProgress_StartsSlow_EndsFast()
        {
            // 前段慢（俯冲起步）、末段快（砸下来）：中点必须明显小于水平进度，终点必须等于 1
            float mid = MeteorDescentRules.DescentVerticalProgress(MeteorDescentRules.MeteorDescentDurationSeconds * 0.5f);
            Assert.True(mid < 0.5f, "垂直进度必须前段慢（否则就是匀速平移，不像陨石）");
            Assert.True(mid > 0f);
            Assert.Equal(1f, MeteorDescentRules.DescentVerticalProgress(MeteorDescentRules.MeteorDescentDurationSeconds), 3);
            Assert.Equal(0f, MeteorDescentRules.DescentVerticalProgress(0f), 3);
            // 单调递增
            float prev = -1f;
            for (int i = 0; i <= 28; i++)
            {
                float p = MeteorDescentRules.DescentVerticalProgress(i * 0.1f);
                Assert.True(p >= prev, "垂直进度必须单调不减");
                prev = p;
            }
        }

        // ============================================================================================
        // ⑤ 落点净空结论（带债④：挡了就抬 2m，还挡就拒）
        // ============================================================================================

        [Theory]
        [InlineData(false, false, MarkedPointClearanceAction.Pass)]
        [InlineData(false, true, MarkedPointClearanceAction.Pass)]
        [InlineData(true, false, MarkedPointClearanceAction.Lift)]
        [InlineData(true, true, MarkedPointClearanceAction.Reject)]
        public void Clearance_Table(bool blocked, bool alreadyLifted, MarkedPointClearanceAction expected)
        {
            Assert.Equal(expected, MeteorDescentRules.ResolveClearanceAction(blocked, alreadyLifted));
        }

        // ============================================================================================
        // ⑥ 探针线格式（单源，宿主禁再写 switch）
        // ============================================================================================

        [Fact]
        public void ToWire_CoversEveryPhase()
        {
            Assert.Equal("None", MeteorDescentRules.ToWire(MeteorDescentPhase.None));
            Assert.Equal("Teleporting", MeteorDescentRules.ToWire(MeteorDescentPhase.Teleporting));
            Assert.Equal("Flying", MeteorDescentRules.ToWire(MeteorDescentPhase.Flying));
            Assert.Equal("Landing", MeteorDescentRules.ToWire(MeteorDescentPhase.Landing));
            Assert.Equal("Recovering", MeteorDescentRules.ToWire(MeteorDescentPhase.Recovering));
            // 枚举新增成员必须同步 ToWire（否则探针会静默显示 None）
            foreach (MeteorDescentPhase phase in Enum.GetValues(typeof(MeteorDescentPhase)))
            {
                string wire = MeteorDescentRules.ToWire(phase);
                Assert.False(string.IsNullOrWhiteSpace(wire));
                if (phase != MeteorDescentPhase.None) Assert.NotEqual("None", wire);
            }
        }

        // ============================================================================================
        // ⑦ 落点判定：远程传送放行语义（片 3 改口）
        // ============================================================================================

        private const float NoWater = SkillDashPhysicsRules.NoWaterLevel;

        private static MarkedPointLandingVerdict Judge(bool areaReady, bool distantAllowed,
            float distance = 60f, bool hasGround = true, float groundY = 100f, float waterLevel = NoWater)
        {
            return SkillDisplacementRules.JudgeMarkedPointLanding(
                true, SkillDestinationMode.ToMarkedPoint, distance,
                false, true, true, areaReady, distantAllowed, hasGround, groundY, waterLevel);
        }

        [Fact]
        public void AreaNotReady_IsRejected_WhenDistantTeleportNotAllowed()
        {
            // 片 2 语义保持不变（判不了/无权限时继续拒，绝不静默放行）
            MarkedPointLandingVerdict v = Judge(areaReady: false, distantAllowed: false);
            Assert.False(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.AreaNotReady, v.Rejection);
            Assert.False(v.UseDistantTeleport);
        }

        [Fact]
        public void AreaNotReady_IsAllowed_WhenDistantTeleportAllowed()
        {
            // 片 3：区块未就绪 + 有 owner 权限 ⇒ 交给原版 Player.TeleportTo(distant:true) 自己等区块
            MarkedPointLandingVerdict v = Judge(areaReady: false, distantAllowed: true);
            Assert.True(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.None, v.Rejection);
            Assert.True(v.UseDistantTeleport, "区块未就绪放行时必须标记「走原版远程传送」");
            Assert.Equal(100.5f, v.LandingY, 3);
        }

        [Fact]
        public void AreaReady_Allowed_DoesNotRequestDistantTeleport()
        {
            MarkedPointLandingVerdict v = Judge(areaReady: true, distantAllowed: true);
            Assert.True(v.Allowed);
            Assert.False(v.UseDistantTeleport, "区块已就绪 => 走 MoveCharacterSafely 原路径，不发起原版传送");
        }

        [Fact]
        public void DistantAllowed_DoesNotBypassOtherGates()
        {
            // 远程放行只放开「区块未就绪」这一道；脏距离/无地面/水下仍然拦（片 9 起不再有「距离超限」这道门）
            Assert.Equal(MarkedPointLandingRejection.InvalidDistance,
                Judge(areaReady: false, distantAllowed: true, distance: float.NaN).Rejection);
            Assert.Equal(MarkedPointLandingRejection.NoGround,
                Judge(areaReady: false, distantAllowed: true, hasGround: false).Rejection);
            Assert.Equal(MarkedPointLandingRejection.Underwater,
                Judge(areaReady: true, distantAllowed: true, groundY: 10f, waterLevel: 30f).Rejection);
        }

        [Fact]
        public void DistantAllowed_StillBlockedForNonOwnerPath()
        {
            // 宿主传进来的 distantAllowed 就是 owner 判定；为假时必须仍旧拒（专用服务器/旁观态）
            MarkedPointLandingVerdict v = SkillDisplacementRules.JudgeMarkedPointLanding(
                true, SkillDestinationMode.ToMarkedPoint, 60f, false, true, true,
                areaReady: false, distantTeleportAllowed: false, hasGround: true, groundY: 100f, waterLevel: NoWater);
            Assert.False(v.Allowed);
        }

        // ============================================================================================
        // ⑧ 无落点硬拒 + 退费判据 + 审计授权（Core 纯函数）
        // ============================================================================================

        [Theory]
        [InlineData(false, SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(true, SkillDestinationMode.ToMarkedPoint, false)]
        [InlineData(false, SkillDestinationMode.ToAimPoint, false)]
        [InlineData(false, SkillDestinationMode.ToOrigin, false)]
        [InlineData(true, SkillDestinationMode.ToAimPoint, false)]
        public void ShouldRejectMissingMarkedPoint_Table(
            bool hasMapPoint, SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.ShouldRejectMissingMarkedPoint(hasMapPoint, mode));
            // 与 IsMarkedPointTeleport 互补不相交：两个判据同时为真 = 判据写坏
            Assert.False(expected && SkillDisplacementRules.IsMarkedPointTeleport(hasMapPoint, mode));
        }

        [Theory]
        [InlineData(SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(SkillDestinationMode.ToAimPoint, false)]
        [InlineData(SkillDestinationMode.ToOrigin, false)]
        [InlineData(SkillDestinationMode.ToCaster, false)]
        [InlineData(SkillDestinationMode.ToThrowMark, false)]
        [InlineData(SkillDestinationMode.None, false)]
        public void ShouldRefundOnMarkedPointReject_OnlyForMarkedPointPath(
            SkillDestinationMode mode, bool expected)
        {
            // 只有地图选点路径退费 ⇒ 其他技能「撞墙也扣」的历史口径零变更
            Assert.Equal(expected, SkillDisplacementRules.ShouldRefundOnMarkedPointReject(mode));
        }

        [Fact]
        public void NoMapPoint_HasPlayerFacingText_AndRings()
        {
            string text = SkillCastFailureRules.Describe(SkillCastFailure.NoMapPoint, null);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Contains("落点", text);
            Assert.DoesNotContain("SkillCastFailure", text);
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.NoMapPoint),
                "「还没选落点」= 改变操作就能成功，必须响铃");
        }

        [Fact]
        public void AuditAuthorized_MarkedPointPath_IsUnbounded_SoLongTeleportsAreNotPulledBack()
        {
            // 带债⑤建、片 9 改口：距离上限取消 ⇒ 审计授权也必须不限距离。
            // 否则 500 × RejectMultiplier 2 = 1000m 以上的正当传送会被服务端**拉回起点**，
            // 等于在联机里静默把「取消上限」改回 1000m。
            float authorized = SkillDisplacementRules.ResolveAuditAuthorizedMeters(
                60f, true, SkillDestinationMode.ToMarkedPoint);
            Assert.True(float.IsPositiveInfinity(authorized));
            Assert.Equal(SkillDisplacementRules.UnboundedDistanceMeters, authorized);
            // 非地图选点路径原样返回（零变化）
            Assert.Equal(8f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(8f, false, SkillDestinationMode.ToMarkedPoint), 3);
            Assert.Equal(8f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(8f, true, SkillDestinationMode.ToAimPoint), 3);
            // 450m 与 5000m（跨大陆）都放行；旧口径（授权 500 ⇒ >1000m 回拉）会拒 —— 这条是改口的直接证据
            Assert.Equal(SkillDashAuditVerdict.Allowed, SkillDashAuditRules.Evaluate(authorized, 450f, false, false).Verdict);
            Assert.Equal(SkillDashAuditVerdict.Allowed, SkillDashAuditRules.Evaluate(authorized, 5000f, false, false).Verdict);
            Assert.Equal(SkillDashAuditVerdict.Rejected, SkillDashAuditRules.Evaluate(500f, 5000f, false, false).Verdict);
        }

        [Fact]
        public void NeedsArming_Table()
        {
            // 武装态入口判据（片 3）：声明了地图选点且当前没有落点
            Assert.True(SkillMapPointRules.NeedsArming(true, false));
            Assert.False(SkillMapPointRules.NeedsArming(true, true));   // 已有落点 ⇒ 正常施放
            Assert.False(SkillMapPointRules.NeedsArming(false, false)); // 非地图选点技 ⇒ 与旧行为一致
            Assert.False(SkillMapPointRules.NeedsArming(false, true));
        }

        // ============================================================================================
        // ⑨ 接线锁：宿主真的按判据分流了
        // ============================================================================================

        [Fact]
        public void MeteorRuntime_OwnsTheDescent_WithoutTouchingCamera()
        {
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));

            // 绝对禁止：接管相机（相机必须跟玩家本体 = 陨石视角的来源）
            Assert.DoesNotContain("GameCamera", src);
            Assert.DoesNotContain("Camera.main", src);

            // 时序全部问 Core（禁在宿主写第二份时长/延迟判断）
            Assert.Contains("MeteorDescentRules.JudgeMeteorDescentPhase(", src);
            Assert.Contains("MeteorDescentRules.DescentVerticalProgress(", src);
            // 片 6 删除项回潮锁：水平进度函数 / 落地延迟门都不许在宿主出现
            Assert.DoesNotContain("DescentHorizontalProgress", src);
            Assert.DoesNotContain("ShouldPlayLandingFx", src);
            Assert.DoesNotContain("ResolveLandingFxDelaySeconds", src);
            Assert.DoesNotContain("MeteorPostTeleportFxDelaySeconds", src);
            Assert.DoesNotContain("2.8f", src);
            // 起跳高度/传送在途上限/保护窗口只经 Core 常量（禁写魔法数）
            Assert.Contains("MeteorDescentRules.MeteorDescentStartHeightMeters", src);
            Assert.Contains("MeteorDescentRules.MeteorPreDescentWaitTimeoutSeconds", src);
            Assert.Contains("MeteorDescentRules.ResolveProtectionWindowSeconds()", src);
            Assert.DoesNotContain("up * 60", src);
            Assert.DoesNotContain("up*60", src);

            // 输入锁 + 视觉隐藏 + 摔伤账本 + 无敌
            Assert.Contains("TraversalRuntime.SetTravelInvulnerable(", src);
            Assert.Contains("StatusStat.FallDmgReducePct", src);
            Assert.Contains("MeteorDescentRuntime.FallDamageLedgerKey", src);

            // 传送先行：只有远程才发起原版传送，且必须在建控制器/建演出之前（被拒时不留任何演出状态）
            string begin = ExtractMethodBody(src, "public static bool TryBegin(");
            Assert.Contains("if (distant)", begin);
            Assert.Contains("player.TeleportTo(landingPos, Quaternion.Euler(rot), true)", begin);
            int teleport = begin.IndexOf("player.TeleportTo(landingPos", StringComparison.Ordinal);
            int controller = begin.IndexOf("AddComponent<DdMeteorDescentController>()", StringComparison.Ordinal);
            Assert.True(teleport > 0 && controller > teleport, "传送必须先行：TeleportTo 要在控制器创建之前");
            // 火球不在施放帧放（片 6：与下坠同帧起落）——施放帧只负责把传送发出去
            Assert.DoesNotContain("PlayMeteorSmash", begin);

            // 落地爆炸的组成部分——S07 波片 5 起视效改走 FaderEntranceFx 长寿命 spawn
            Assert.Contains("FaderEntranceFx.PlayLandingFx(pos)", src);
            // [规格同步 · 联机表现 C · Wave 1 #37] 落地冲击环迁至 MeteorFireballSync.Ignite 单一放点
            // （本地/远端同走同一落地信号，两端都看得到、本地不双环）；本地 PlayLandingExplosion 不得再放。
            Assert.DoesNotContain("DdNovaRing.Spawn(", src);
            string syncFile = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            Assert.Contains("DdNovaRing.Spawn(fireball.transform.position,", syncFile);
            Assert.Contains("SkillProjectiles.ElementColor(MeteorDescentRules.LandingRingElement)", syncFile);
            // 屏震裁决（尘 2026-12-03）：改由火球根上自带的 CamShaker(2.0) 承担，我们不再自己震
            Assert.DoesNotContain("ShakeScreen(", src);

            // 落地 AoE 与爆炸同帧（早于特效 = 人没到、血先掉）
            int fx = src.IndexOf("FaderEntranceFx.PlayLandingFx(pos)", StringComparison.Ordinal);
            int payload = src.IndexOf("SkillDashSweep.ApplyDashPayloads(", StringComparison.Ordinal);
            Assert.True(fx >= 0 && payload > fx, "落地 AoE 必须在爆炸特效之后结算");
        }

        [Fact]
        public void SourceOrder_TeleportThenRaiseThenSlantedThenLanding()
        {
            // 形态顺序锁：传送先行 → 抬到斜线起点 → 下落 → 落地爆炸（片 6.4 把「垂直」换成「斜线」，顺序不变）。
            // 删掉任何一段（或把它们挪乱）这里立刻红。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            int teleport = src.IndexOf("player.TeleportTo(landingPos", StringComparison.Ordinal);
            int raise = src.IndexOf("MeteorDescentRules.MeteorDescentStartHeightMeters", StringComparison.Ordinal);
            int fly = src.IndexOf("private void FlyStep(", StringComparison.Ordinal);
            int landing = src.IndexOf("private void LandingStep(", StringComparison.Ordinal);
            Assert.True(teleport > 0, "缺少传送先行锚点（拍板 2）");
            Assert.True(raise > teleport, "抬升必须在传送之后");
            Assert.True(fly > raise, "下落段必须在抬升之后");
            Assert.True(landing > fly, "落地爆炸必须在下落之后");
        }

        [Fact]
        public void BeginDescent_RaisesVertically_SpawnsFireballAndImpactAtTheSameMoment()
        {
            // 片 6：火球从「下坠起点」那一帧起落 ⇒ 与玩家同帧抵达、同帧爆炸（片 5 的施放帧起手已不适合传送先行）。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void BeginDescent()");

            int recheck = body.IndexOf("ZoneSystem.instance.GetSolidHeight(_landingPos, out float solidY)", StringComparison.Ordinal);
            int raise = body.IndexOf("_airStart = landing + Vector3.up * MeteorDescentRules.MeteorDescentStartHeightMeters", StringComparison.Ordinal);
            int fire = body.IndexOf("FaderEntranceFx.PlayMeteorSmash(_resolvedLanding, land)", StringComparison.Ordinal);
            int boom = body.IndexOf("FaderEntranceFx.PlayImpactSfxDelayed(_resolvedLanding, land)", StringComparison.Ordinal);
            int start = body.IndexOf("_flyingStartedAt = Time.time;", StringComparison.Ordinal);

            Assert.True(recheck > 0, "起演帧必须物理复核地面高（S-2）");
            Assert.True(raise > recheck, "抬升必须在落位复核之后");
            Assert.True(fire > raise, "火球必须在抬升之后、同一帧发起");
            Assert.True(boom > fire, "冲击音必须紧跟在火球之后、同一个落点与同一个时长");
            Assert.True(boom - fire < 400, "两者必须相邻（中间插别的逻辑容易被后人搬走，「同帧」语义就散了）");
            Assert.True(start > boom, "下坠起点必须在火球/音效发起之后才记（同一帧起算）");

            // 同一个时长单源：只解析一次，火球与冲击音共用（宿主禁写 7f/2.8f 字面量）
            Assert.Equal(1, CountOccurrences(body, "FaderEntranceFxRules.MeteorDescentLandSeconds"));
            Assert.Equal(2, CountOccurrences(body, ", land)"));
            Assert.DoesNotContain("7f", body);

            // 落地帧不得再补一声冲击音（片 5.1 A-3）
            string landing = ExtractMethodBody(src, "private void PlayLandingExplosion()");
            Assert.DoesNotContain("PlayImpactSfx", landing);
        }

        [Fact]
        public void FlyStep_IsAStraightSlantedLine_FromStartToLanding()
        {
            // 片 6.4（尘端内观感）：轨迹从「纯垂直」改为**斜线** —— 起点 → 落点的直线插值（含水平与垂直分量）。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void FlyStep(");

            Assert.Contains("Vector3.Lerp(_airStart, _resolvedLanding, v)", body);
            // 反锁：旧的纯垂直写法不许回来（y-only 插值 + x/z 硬钉落点）
            Assert.DoesNotContain("_airStartY", body);
            Assert.DoesNotContain("new Vector3(_resolvedLanding.x, y, _resolvedLanding.z)", body);
            // 进度仍走 Core 的 p^1.6 曲线（宿主禁自算进度）
            Assert.Contains("MeteorDescentRules.DescentVerticalProgress(elapsed)", body);
        }

        [Fact]
        public void BeginDescent_StartPoint_IsHeightPlusHorizontalOffset()
        {
            // 斜线起点的算式单源：高度 + 沿「落点→施放点」方向的水平偏移（方向由 Core 纯函数给）
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void BeginDescent()");

            int resolve = body.IndexOf("MeteorDescentRules.ResolveDescentStartOffsetDirection(", StringComparison.Ordinal);
            int offset = body.IndexOf("MeteorDescentRules.MeteorDescentHorizontalOffsetMeters", StringComparison.Ordinal);
            int start = body.IndexOf("_airStart = landing + Vector3.up * MeteorDescentRules.MeteorDescentStartHeightMeters + horizontalOffset", StringComparison.Ordinal);
            Assert.True(resolve > 0, "偏移方向必须问 Core 纯函数（禁宿主自写归一化）");
            Assert.True(offset > resolve, "偏移量取 Core 常量");
            Assert.True(start > offset, "起点 = 落点 + up×150 + 水平偏移");

            // 兜底方向 = -transform.forward（与 ResolveMove 的 FlatHeading 同族）
            Assert.Contains("-_player.transform.forward.x", body);
            Assert.Contains("-_player.transform.forward.z", body);
            // 火球仍砸落点（不跟随斜线）——语义保持
            Assert.Contains("FaderEntranceFx.PlayMeteorSmash(_resolvedLanding, land)", body);
        }

        [Fact]
        public void HorizontalOffsetConstant_IsLocked()
        {
            // 常量锁 + 反锁：退回 0 就等于悄悄回到纯垂直（端内观感会再次变成电梯直落）
            Assert.Equal(40f, MeteorDescentRules.MeteorDescentHorizontalOffsetMeters, 3);
            Assert.NotEqual(0f, MeteorDescentRules.MeteorDescentHorizontalOffsetMeters);
            Assert.True(MeteorDescentRules.MeteorDescentHorizontalOffsetMeters > 0f);
            // 与落差的比例要「看得出斜」但不至于镜头对不上落点（10~90m 区间）
            Assert.InRange(MeteorDescentRules.MeteorDescentHorizontalOffsetMeters,
                10f, MeteorDescentRules.MeteorDescentStartHeightMeters);
            Assert.Equal(1e-4f, MeteorDescentRules.DescentDirectionEpsilonMeters, 6);
        }

        [Theory]
        // 常规：施放点在落点的东侧 100m ⇒ 起点朝东偏（-toLanding = (-1,0)）
        [InlineData(100f, 0f, 0f, -1f, true, -1f, 0f)]
        // 斜向：施放点在北偏东 (0,100) ⇒ 起点朝南 (-0, -1)
        [InlineData(0f, 100f, -1f, 0f, true, 0f, -1f)]
        // 落点正在头顶（水平分量≈0）⇒ 用兜底方向（-forward）
        [InlineData(0.00001f, 0f, 0f, -1f, true, 0f, -1f)]
        // 两者都退化 ⇒ false（宿主退回纯垂直，绝不除零）
        [InlineData(0f, 0f, 0f, 0f, false, 0f, 0f)]
        public void DescentOffsetDirection_TruthTable(
            float toLandingX, float toLandingZ, float fallbackX, float fallbackZ,
            bool expectOk, float expectX, float expectZ)
        {
            float dx, dz;
            bool ok = MeteorDescentRules.ResolveDescentStartOffsetDirection(
                toLandingX, toLandingZ, fallbackX, fallbackZ, out dx, out dz);
            Assert.Equal(expectOk, ok);
            Assert.Equal(expectX, dx, 3);
            Assert.Equal(expectZ, dz, 3);
            // 成功时必须是单位向量（偏移量乘上去才不会漂）
            if (ok) Assert.Equal(1f, (float)Math.Sqrt(dx * dx + dz * dz), 3);
        }

        [Fact]
        public void LandingStep_PlaysExplosionOnTheSameFrame_SourceLock()
        {
            // 片 6（拍板 2 + 时序分层删除）：传送先行 ⇒ 落地距传送已过 7 秒，原版传送特效早已消失。
            // 落地帧必须**同帧**恢复本体 → 播爆炸 → 结算 AoE → 收尾；中间再插任何等待门都是回潮。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "private void LandingStep(");
            int recovered = body.IndexOf("RecoverBody();", StringComparison.Ordinal);
            int play = body.IndexOf("PlayLandingExplosion();", StringComparison.Ordinal);
            int finish = body.IndexOf("Finish();", StringComparison.Ordinal);
            Assert.True(recovered > 0, "落地段缺少本体恢复");
            Assert.True(play > recovered, "必须先亮回本体、再播爆炸");
            Assert.True(finish > play, "爆炸之后立刻收尾（同一帧）");
            // 删除项回潮锁：延迟门与传送落定等待链都不许回来
            Assert.DoesNotContain("ShouldPlayLandingFx", body);
            Assert.DoesNotContain("_distantLanded", body);
            Assert.DoesNotContain("_landedAt", body);
        }

        [Fact]
        public void MeteorRuntime_IsWiredIntoTraversalAndExitWorld()
        {
            string traversal = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("MeteorDescentRuntime.TryBegin(", traversal);
            // 演出起不来必须退回旧直写路径（不能把玩法卡死）
            int beginAt = traversal.IndexOf("MeteorDescentRuntime.TryBegin(", StringComparison.Ordinal);
            int fallbackMove = traversal.IndexOf("SkillDashSweep.MoveCharacterSafely(caster, finalPos)", StringComparison.Ordinal);
            Assert.True(beginAt > 0 && fallbackMove > beginAt, "TryBegin 之后必须保留兜底直写路径");

            string skills = StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.Contains("MeteorDescentRuntime.ResetOnExitWorld();", skills);

            // 输入锁接在既有的 player.SetControls 清零点（同一处 root 锁，不新开 Harmony 补丁）
            string root = StripComments(ReadSource("src", "SkillChannelRoot.cs"));
            Assert.Contains("MeteorDescentRuntime.IsLockingInput", root);
        }

        [Fact]
        public void ArmingEntry_IsWiredIntoCastChain()
        {
            // 片 1 留下的缺口：Arm() 只有 dd_mappoint 在调，普通玩家没有入口。
            // 片 3 必须在「技能键按下且无落点」时进入武装态且**不扣费不进 CD**。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool CastSkill(");

            int arm = body.IndexOf("MapPointPickRuntime.Arm();", StringComparison.Ordinal);
            int spend = body.IndexOf("soul.Spirit -= castCost;", StringComparison.Ordinal);

            Assert.True(arm > 0, "CastSkill 缺少武装态入口（玩家无法进入选点流程）");
            Assert.True(spend > arm, "武装入口必须在扣魂力之前（不扣费）");
            Assert.Contains("SkillMapPointRules.NeedsArming(v2Plan.Targeting.MapPoint, SkillTargetProvider.HasMapPoint)", body);
            Assert.Contains("return false;", body.Substring(arm, Math.Min(400, body.Length - arm)));
        }

        [Fact]
        public void RejectRefund_IsWiredIntoCastChain()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool CastSkill(");

            // 落点类拒绝 ⇒ 退魂力 + 不进冷却（提前 return 天然跳过 SetCooldown / ConsumeCharge / 段号推进）
            int refund = body.IndexOf("castCtx.RefundOnReject", StringComparison.Ordinal);
            int cooldown = body.IndexOf("soul.SetCooldown(skill.Order, v2Plan.Cd)", StringComparison.Ordinal);
            Assert.True(refund > 0, "CastSkill 必须消费 ctx.RefundOnReject");
            Assert.True(cooldown > refund, "退费分支必须在写冷却之前（提前 return）");
            Assert.Contains("RefundSpirit(soul, castCost);", body);

            // 标记点只由地图选点路径置真（单源判据在 Core）
            string traversal = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("ctx.RefundOnReject = true;", traversal);
            Assert.Contains("SkillDisplacementRules.ShouldRefundOnMarkedPointReject(", traversal);
        }

        [Fact]
        public void DashAudit_AuthorizedByCoreForMarkedPoint()
        {
            // 带债⑤建、片 9 改口：服务器侧授权必须走 Core 单源（地图选点 = 不限距离），否则长距离的正当传送被判超授权并回拉
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Contains("ResolveDashAuditAuthorized(plan, authorized)", coop);
            Assert.Contains("SkillDisplacementRules.ResolveAuditAuthorizedMeters(", coop);

            // 地图选点路径也必须上报审计（原先只有 SkillDashSweep 的两处调用点）
            string meteor = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            Assert.Contains("CoopSyncManager.ReportDashAudit(", meteor);
        }

        [Fact]
        public void Probe_EchoesMeteorPhase()
        {
            // 探针是端内验证演出时序的唯一客观手段
            string probe = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.Contains("meteor=", probe);
            Assert.Contains("MeteorDescentRules.ToWire(MeteorDescentRuntime.Phase)", probe);
        }

        // ============================================================================================
        // ⑩ 片 3.1 修正单（红队 S-1 / S-2 / A-1 / A-2 / A-3 / A-5 / A-7 / A-8）
        // ============================================================================================

        [Fact]
        public void RestorePlayerVisuals_HasNoTrueActiveEarlyReturn()
        {
            // S-1（永久隐形的根因）：演出中按 I 开真身 → 我们隐藏的 Renderer 记在我们账本里；
            // 落地恢复若因 BeastMorph.TrueActive 提前 return，账本不清、控制器 Destroy 后账本随对象消失
            // ⇒ 真身结束后 BeastMorph 只恢复它自己的（空）账本 ⇒ 玩家本体永久隐形。
            // 账本里只有「被我们关掉、关之前亮着」的 Renderer ⇒ 无条件恢复永不误伤。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "private void RestorePlayerVisuals(");
            Assert.DoesNotContain("TrueActive", body);
            Assert.Contains("_hiddenRenderers[i].enabled = true", body);
            Assert.Contains("_hiddenRenderers.Clear()", body);
        }

        [Fact]
        public void MeteorLock_BlocksWholeCastChain_IncludingTrueBodySlot()
        {
            // S-1 配套：技能键走 ShortcutInput（直接读 Input.GetKeyDown），不经 Player.SetControls，
            // 所以「锁输入」锁不住自定义热键 —— 必须在施放链入口拒绝，且必须在 TrueBodyInput.IsActive 之前
            // （否则 slot 7 真身键先走 TrueBody 分支，闸形同不存在）。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool Cast(SoulState soul, Player player, int slot)");
            int gate = body.IndexOf("MeteorDescentRuntime.IsLockingInput", StringComparison.Ordinal);
            int trueBody = body.IndexOf("TrueBodyInput.IsActive", StringComparison.Ordinal);
            Assert.True(gate > 0, "施放链入口缺少陨石演出闸");
            Assert.True(trueBody > gate, "闸必须在真身输入接管之前（否则 slot 7 绕过）");
            Assert.Contains("陨石俯冲中", body);
        }

        [Fact]
        public void MeteorLock_PrecedesSlowMoveGate()
        {
            // A-1：slow 门把 movedir 乘 0.6 后 return —— 若它排在陨石锁之前，演出期锁会被降级成减速。
            // 注意：文件里有两处 `static void Prefix(Player __instance, ref Vector3 movedir` 开头
            // （虚弱眩晕补丁 + 引导 root 锁补丁），必须先切到 PatchChannelRootControls 再取方法体。
            string src = StripComments(ReadSource("src", "SkillChannelRoot.cs"));
            int cls = src.IndexOf("public static class PatchChannelRootControls", StringComparison.Ordinal);
            Assert.True(cls > 0, "未找到 PatchChannelRootControls");
            string body = ExtractMethodBody(src.Substring(cls), "static void Prefix(Player __instance, ref Vector3 movedir");
            int meteor = body.IndexOf("MeteorDescentRuntime.IsLockingInput", StringComparison.Ordinal);
            int slow = body.IndexOf("SkillProjectiles.IsSlowRooting", StringComparison.Ordinal);
            Assert.True(meteor > 0 && slow > meteor, "陨石锁必须排在 slow 减速门之前");
            // 条件本身不许被降级：一旦写成 `IsLockingInput && IsSlowRooting`（或任何合取），
            // 演出期就会被 slow 门接管成 ×0.6 减速（红队 A-1 的变异形态）。
            Assert.Contains("if (MeteorDescentRuntime.IsLockingInput)", body);
            Assert.DoesNotContain("IsLockingInput &&", body);
            // 原 root 门语义不被改坏：slow 之后仍是「非 rooting 就早退」
            int rooting = body.IndexOf("if (!SkillProjectiles.IsRooting) return;", StringComparison.Ordinal);
            Assert.True(rooting > slow, "slow 门之后必须恢复原 root 早退（非 rooting ⇒ return）");
        }

        [Fact]
        public void RecoverBody_RestoresVisualThenLedgerThenInputLock()
        {
            // A-8①：宿主层的恢复动作是**离线唯一无覆盖**的 S 级路径（删任何一个全量测试都曾全绿）。
            // 顺序也是语义：先亮回本体（玩家看到自己）→ 撤摔伤账本 → 最后解输入锁。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "private void RecoverBody()");
            int visual = body.IndexOf("CleanupVisuals();", StringComparison.Ordinal);
            int ledger = body.IndexOf("ClearFallDamageSuppression();", StringComparison.Ordinal);
            int unlock = body.IndexOf("_locksInput = false;", StringComparison.Ordinal);
            Assert.True(visual > 0, "恢复阶段缺少清视觉（含亮回玩家本体）");
            Assert.True(ledger > visual, "撤摔伤账本必须在恢复视觉之后");
            Assert.True(unlock > ledger, "解输入锁必须排在最后（账本未撤就解锁 = 落地瞬间可被打）");
        }

        [Fact]
        public void Abort_CancelsVanillaTeleportBeforeRestoring()
        {
            // A-8②：不清原版在途传送就恢复位置 ⇒ 几秒后被原版传走，“恢复”等于白做。
            // 片 6：演出已开始 ⇒ 落点是正当位置（回施放点等于白传几百米）；还没开始（传送在途超上限）才回原位。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "internal void Abort(bool restorePosition)");
            int cancel = body.IndexOf("CancelVanillaTeleport();", StringComparison.Ordinal);
            // A-4（片 6.1）：**Abort 里第一处 IsDead() 必须晚于 CancelVanillaTeleport()** ——
            // 否则「死亡也取消在途传送」被外门悄悄吃掉（变异实测：把 cancel 挪回 `&& !IsDead()` 这里必须红）。
            int deadGate = body.IndexOf("IsDead()", StringComparison.Ordinal);
            int home = body.IndexOf("Vector3 home = _descentStarted ? _resolvedLanding : _player.transform.position;", StringComparison.Ordinal);
            int move = body.IndexOf("SkillDashSweep.MoveCharacterSafely(_player, home)", StringComparison.Ordinal);
            Assert.True(cancel > 0, "Abort 缺少取消原版传送");
            // A-4（片 6.1）：取消在途传送必须在 IsDead 门**之前**——否则死后复活会被原版拽回旧落点
            Assert.True(deadGate > cancel, "取消在途传送必须移出 !IsDead() 门（死亡也要取消）");
            Assert.True(home > deadGate, "恢复位置在存活分支里算");
            Assert.True(move > home, "恢复位置必须用 home（按阶段选目标）");
            // A-6（片 6.1）：未起演时取玩家当前位置（原地退出），不再被拽回几百米外
            Assert.Contains("_descentStarted ? _resolvedLanding : _player.transform.position", body);
            Assert.DoesNotContain("_descentStarted ? _resolvedLanding : _startPos", body);
            Assert.Contains("CleanupVisuals();", body);
            Assert.Contains("_locksInput = false;", body);
        }

        [Fact]
        public void MeteorDispatch_PerformingGate_UsesIsActive_NotIsLockingInput()
        {
            // B-9（片 6.1）：Teleporting 阶段不锁输入（位置所有权还在原版），用 IsLockingInput 判「演出中」
            // 会漏判 ⇒ 玩家在传送途中再按一发。判据必须是 IsActive（含 Teleporting）。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossMechanicRuntime.cs")),
                "public static BossMechanicDispatchResult DispatchMeteorDescent(");
            int resolve = body.IndexOf("MeteorDescentRules.ResolveTriggerAction(", StringComparison.Ordinal);
            int minimap = body.IndexOf("Minimap.IsOpen()", StringComparison.Ordinal);
            Assert.True(resolve > 0 && minimap > resolve, "未找到 ResolveTriggerAction 调用");
            string performingArg = body.Substring(resolve, minimap - resolve);
            Assert.Contains("MeteorDescentRuntime.IsActive", performingArg);
            Assert.DoesNotContain("IsLockingInput", performingArg);
        }

        [Fact]
        public void BeginDescent_RechecksGroundHeightBeforeRaise()
        {
            // S-2：远程落点（区块未就绪）吃的是 WorldGenerator 纯噪声高度（偏 1~3m），
            // 而原版 UpdateTeleport 的 FindFloor 结果被丢弃 ⇒ 必须在抬升/下坠之前自己复核一次。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void BeginDescent()");
            int recheck = body.IndexOf("ZoneSystem.instance.GetSolidHeight(_landingPos, out float solidY)",
                StringComparison.Ordinal);
            int raise = body.IndexOf("_airStart = landing + Vector3.up * MeteorDescentRules.MeteorDescentStartHeightMeters",
                StringComparison.Ordinal);
            Assert.True(recheck > 0, "抬升前必须物理复核地面高（远程粗估偏 1~3m）");
            Assert.True(raise > recheck, "复核必须在抬升之前（整个下坠锚点用复核后的 y）");
            Assert.Contains("SkillDisplacementRules.ResolveMarkedPointLandingY(solidY)", body);
            Assert.DoesNotContain("groundY +", body);

            // 落地帧与爆炸都要用复核后的落点（否则偏 1~3m 时爆炸浮空/陷地）
            string landing = ExtractMethodBody(src, "private void LandingStep()");
            Assert.Contains("SkillDashSweep.MoveCharacterSafely(_player, _resolvedLanding)", landing);
            string fx = ExtractMethodBody(src, "private void PlayLandingExplosion()");
            Assert.Contains("Vector3 pos = _resolvedLanding;", fx);
        }

        [Fact]
        public void ArmingToggle_SecondPressCancels()
        {
            // A-2：武装态必须可退出（规格 §2.2 承诺「明确的进入/退出」），否则只能等 30s 超时。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool CastSkill(");
            int arm = body.IndexOf("MapPointPickRuntime.Arm();", StringComparison.Ordinal);
            int disarm = body.IndexOf("MapPointPickRuntime.Disarm();", StringComparison.Ordinal);
            int armed = body.IndexOf("MapPointPickRuntime.IsArmed", StringComparison.Ordinal);
            Assert.True(armed > 0 && disarm > 0 && arm > 0, "武装态入口缺少 toggle（第二次进入不存在）");
            Assert.True(armed < disarm && disarm < arm, "顺序必须是「已武装 ⇒ 取消 ⇒ 否则武装」");
        }

        [Fact]
        public void MarkedRejectGuard_IsWiredIntoSelfDisplacement()
        {
            // A-3：退费+不进 CD ⇒ 连按可在拒绝前反复结算领域终结/表现（那些在 delivery 之前就跑了）。
            // 1s 重按守卫是唯一挡法；A-7：同一份记忆被 dd_mappoint 探针读，RejectReason 不再是死字段。
            string traversal = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("SkillCastFailureFeedback.NoteMarkedPointReject(reason)", traversal);

            string cast = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool Cast(SoulState soul, Player player, int slot)");
            Assert.Contains("SkillCastFailureFeedback.IsInMarkedPointRejectGuard", cast);

            string probe = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.Contains("SkillCastFailureFeedback.LastMarkedPointReject", probe);
            Assert.Contains("reject=", probe);
        }

        [Fact]
        public void RejectGuard_WindowIsOneSecond_SourceLockOnHost()
        {
            // A-3：窗口长度是 Core 出厂常量，宿主只存时间戳并把判定委托给 Core 纯函数
            Assert.Equal(1f, SkillCastFailureRules.MarkedPointRejectReguardSeconds, 3);

            string host = StripComments(ReadSource("src", "SkillCastFailureFeedback.cs"));
            Assert.Contains("SkillCastFailureRules.IsInMarkedPointRejectGuard(", host);
            // 宿主不得自己再写一份「< 窗口」的比较（判定单源）
            Assert.DoesNotContain("s_markedRejectAt < ", host);

            string traversal = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("SkillCastFailureFeedback.NoteMarkedPointReject(reason)", traversal);
            string cast = ExtractMethodBody(StripComments(ReadSource("src", "SkillSystem.cs")),
                "public static bool Cast(SoulState soul, Player player, int slot)");
            Assert.Contains("SkillCastFailureFeedback.IsInMarkedPointRejectGuard", cast);
            string probe = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.Contains("SkillCastFailureFeedback.LastMarkedPointReject", probe);
            Assert.Contains("reject=", probe);
        }

        [Theory]
        [InlineData(100f, 100f, true, 1f, true)]     // 刚记下 ⇒ 在窗口内
        [InlineData(100.99f, 100f, true, 1f, true)]  // 差 0.99s ⇒ 仍在窗口内
        [InlineData(101f, 100f, true, 1f, false)]    // 正好 1s ⇒ 出窗口（严格小于）
        [InlineData(101.5f, 100f, true, 1f, false)]  // 出窗口
        [InlineData(100f, 0f, false, 1f, false)]     // 从未记过 ⇒ 不守卫
        [InlineData(float.NaN, 100f, true, 1f, false)] // 脏时钟 ⇒ 不守卫（不能把时钟异常变成「技能按不出来」）
        [InlineData(100f, float.NaN, true, 1f, false)]
        public void RejectGuard_TruthTable(float now, float lastAt, bool hasLast, float guard, bool expected)
        {
            Assert.Equal(expected, SkillCastFailureRules.IsInMarkedPointRejectGuard(now, lastAt, hasLast, guard));
        }

        // ============================================================================================
        // ⑪ 片 4：入口重定位（普通第 3 魂技 → 真身槽 3）
        //     尘 2026-12-03 拍板：陨石天降**只进真身**（真身内按魂技键 3），不是替换普通第 3 魂技。
        //     普通 S07_A03 = 青焰腾跃（CSV 逐键回退锁在 M2ActiveCsvTests / SkillDisplacementRulesTests）。
        // ============================================================================================

        [Theory]
        // 演出中：优先于一切（连「有落点 + 地图已关」也不许施放）
        [InlineData(true, false, false, MeteorTriggerAction.RejectPerforming)]
        [InlineData(true, true, true, MeteorTriggerAction.RejectPerforming)]
        [InlineData(true, false, true, MeteorTriggerAction.RejectPerforming)]
        // 没落点：地图开着也一样进选点（玩家正处在选点途中，武装提示就是给这一步的）
        [InlineData(false, true, false, MeteorTriggerAction.ArmMapPointPick)]
        [InlineData(false, false, false, MeteorTriggerAction.ArmMapPointPick)]
        // 有落点：地图还开着就拒（演出会被地图整块盖住），关掉才开演
        [InlineData(false, true, true, MeteorTriggerAction.RejectMapOpen)]
        [InlineData(false, false, true, MeteorTriggerAction.CastAtMarkedPoint)]
        public void TriggerAction_Table(bool performing, bool mapOpen, bool hasMapPoint, MeteorTriggerAction expected)
        {
            Assert.Equal(expected, MeteorDescentRules.ResolveTriggerAction(performing, mapOpen, hasMapPoint));
        }

        [Theory]
        [InlineData(true, true, false)]  // 全程真身 ⇒ 不中止
        [InlineData(true, false, true)]  // 真身到期边沿 ⇒ 中止
        [InlineData(false, false, false)] // 普通形态施放（两边都假）⇒ 永不触发
        [InlineData(false, true, false)]  // 普通形态施放期间开了真身 ⇒ 也不是我们的中止条件（无本体双重视觉风险时不动）
        public void ShouldAbortOnTrueFormEnd_OnlyEdgeFromActive(bool trueActiveAtBegin, bool trueActiveNow, bool expected)
        {
            Assert.Equal(expected, MeteorDescentRules.ShouldAbortOnTrueFormEnd(trueActiveAtBegin, trueActiveNow));
        }

        [Fact]
        public void MechanicAuditSkillId_IsTheMechanicKeyItself()
        {
            // 审计标识必须与机制键同名：服务器侧靠它反查 BossMechanicRules 认不出来时就退回 1m 回拉阈值。
            Assert.Equal("S07_meteor", MeteorDescentRules.MechanicAuditSkillId);
            BossMechanicSpec spec;
            Assert.True(BossMechanicRules.TryGetSpec("S07", MeteorDescentRules.MechanicAuditSkillId, out spec));
            Assert.Equal(BossMechanicKind.MeteorDescent, spec.Kind);
        }

        [Fact]
        public void MechanicMarkedPointTeleportSpec_IsSingleSourceToMarkedPoint()
        {
            // 真身槽没有 CSV `delivery_params` 可解 ⇒ Core 给一份等价值对象，宿主不得自己拼一份
            SkillDisplacementSpec spec = SkillDisplacementRules.MechanicMarkedPointTeleportSpec;
            Assert.True(spec.Teleports);
            Assert.Equal(SkillDestinationMode.ToMarkedPoint, spec.DestinationMode);
            Assert.False(spec.HasDistanceMode);
            Assert.False(spec.IsDefault);
            // 与真实地图选点技能同口径：落点类拒绝退费 + 距离不限（片 9 取消上限）
            Assert.True(SkillDisplacementRules.ShouldRefundOnMarkedPointReject(spec.DestinationMode));
            Assert.True(float.IsPositiveInfinity(
                SkillDisplacementRules.ResolveTeleportMaxDistance(TraversalRules.ResolveMaxDistance(0f), true)));
            // 判据与「无落点硬拒」也同源（合成规格不得绕过）
            Assert.True(SkillDisplacementRules.ShouldRejectMissingMarkedPoint(false, spec.DestinationMode));
            Assert.False(SkillDisplacementRules.ShouldRejectMissingMarkedPoint(true, spec.DestinationMode));
        }

        [Fact]
        public void AuditAuthorized_MarkedPointMechanic_IsUnbounded_AndOldWayWouldRecall()
        {
            // 片 4：真身槽 3 没有 CSV 行，借用的伤害载体（S07_A02 龙威）dash_distance = 0
            Assert.True(float.IsPositiveInfinity(
                SkillDisplacementRules.ResolveAuditAuthorizedMeters(0f, false, SkillDestinationMode.None, true)));
            // 非机制档零变化（四参重载只是前置一个分支）
            Assert.Equal(0f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(0f, false, SkillDestinationMode.None, false), 3);
            Assert.True(float.IsPositiveInfinity(
                SkillDisplacementRules.ResolveAuditAuthorizedMeters(60f, true, SkillDestinationMode.ToMarkedPoint, false)));

            // 400m 与 5000m（跨大陆）的陨石传送都放行 —— 片 9 取消上限后审计不再设距离天花板
            float authorized = SkillDisplacementRules.ResolveAuditAuthorizedMeters(
                0f, false, SkillDestinationMode.None, true);
            Assert.Equal(SkillDashAuditVerdict.Allowed,
                SkillDashAuditRules.Evaluate(authorized, 400f, false, false).Verdict);
            Assert.Equal(SkillDashAuditVerdict.Allowed,
                SkillDashAuditRules.Evaluate(authorized, 5000f, false, false).Verdict);
            // 旧口径（借用载体 0m ⇒ 授权 0.5m）当场回拉 —— 这条就是「不接机制档必回拉」的证据
            SkillDashAuditResult oldWay = SkillDashAuditRules.Evaluate(0f, 400f, false, false);
            Assert.Equal(SkillDashAuditVerdict.Rejected, oldWay.Verdict);
        }

        [Fact]
        public void Dispatch_MeteorDescentCase_IsWiredAndArmingIsToggle()
        {
            string rules = StripComments(ReadSource("src", "BossMechanicRuntime.cs"));
            Assert.Contains("case BossMechanicKind.MeteorDescent:", rules);

            string body = ExtractMethodBody(rules, "public static BossMechanicDispatchResult DispatchMeteorDescent(");
            Assert.Contains("MeteorDescentRules.ResolveTriggerAction(", body);
            // 片 6.1（B-9）：判据从 IsLockingInput 改成 IsActive（Teleporting 阶段不锁输入，但仍算演出中）
            Assert.Contains("MeteorDescentRuntime.IsActive", body);
            Assert.Contains("Minimap.IsOpen()", body);
            Assert.Contains("SkillTargetProvider.HasMapPoint", body);
            // 演出锁：真身槽键虽也过 SkillSystem.Cast 的闸，但 dd_bossmechanic cast 等旁路不进那条闸
            Assert.Contains("陨石俯冲中", body);
            // 真正施放复用普通魂技那条链（禁在分派口另写一套落点校验）
            Assert.Contains("TraversalRuntime.TryCastMeteorDescent(", body);
            Assert.DoesNotContain("JudgeMarkedPointLanding(", body);

            // 武装态可切换：顺序必须是「已武装 ⇒ 取消 ⇒ 否则武装」
            int armed = body.IndexOf("MapPointPickRuntime.IsArmed", StringComparison.Ordinal);
            int disarm = body.IndexOf("MapPointPickRuntime.Disarm()", StringComparison.Ordinal);
            int arm = body.IndexOf("MapPointPickRuntime.Arm(", StringComparison.Ordinal);
            Assert.True(armed > 0 && disarm > 0 && arm > 0, "武装态入口缺 toggle（第二次按无法取消）");
            Assert.True(armed < disarm && disarm < arm, "顺序必须是「已武装 ⇒ 取消 ⇒ 否则武装」");
        }

        [Fact]
        public void TrueBodySlot_Press3_ArmedDoesNotBurnCooldown_AndDoesNotReportFailure()
        {
            // 真身槽两步操作：第一次按 3 只进选点态。若 CD 仍在分派前记，玩家会被 6s CD 锁死。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TrueBodyInput.cs")),
                "private static bool CastMonsterMechanic(");
            Assert.Contains("BossMechanicRules.CommitsCooldownBeforeDispatch(", body);
            Assert.Contains("BossMechanicRuntime.DispatchByKeyDetailed(", body);
            Assert.Contains("BossMechanicDispatchResult.Armed", body);
            int commitAfter = body.IndexOf("BossMechanicRules.CommitsCooldownBeforeDispatch(", StringComparison.Ordinal);
            int armed = body.IndexOf("BossMechanicDispatchResult.Armed", StringComparison.Ordinal);
            int fail = body.IndexOf("\" 释放失败\"", StringComparison.Ordinal);
            Assert.True(armed > commitAfter, "Armed 判定必须在 CD 记账时机之后（先算该不该延后记）");
            Assert.True(fail > armed, "Armed 必须在「释放失败」之前 return（否则第一次按 3 就报一次失败）");
        }

        // ============================================================================================
        // ⑫ 片 6：300s 专属 CD（拍板 1）
        //     判据单源在 Core（ResolveMechanicCdSeconds / ...ForKey），记账点与 HUD 环分母共用。
        // ============================================================================================

        [Fact]
        public void MechanicCd_IsPerKind_MeteorDescentIs300s_EverythingElse6s()
        {
            // 真值表：枚举全量比对（d=25s 帧：默认档 25×0.10=2.5 被下限抬到 6 ⇒ 与 T4-a 之前逐位一致）
            foreach (BossMechanicKind kind in Enum.GetValues(typeof(BossMechanicKind)))
            {
                float expected = kind == BossMechanicKind.MeteorDescent
                    ? MeteorDescentRules.MeteorDescentCdSeconds
                    : BossMechanicRules.MechanicCdSeconds;
                Assert.Equal(expected, BossMechanicRules.ResolveMechanicCdSeconds(kind, 25f), 3);
            }
            Assert.Equal(300f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.MeteorDescent, 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Volley, 25f), 3);
            // 其余机制位与片 4 之前完全一致（6s）—— 不能把「陨石专属」搞成全局 300s
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Obstacle, 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Summon, 25f), 3);
        }

        [Fact]
        public void MechanicCd_ForUnknownKey_FallsBackToTheGeneric6s()
        {
            // 键级版本（HUD 环分母用）：已知键按 kind 分流，未知键/空一律回落默认档（d=25s ⇒ 6s，永不返回 0）
            Assert.Equal(300f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "S07_meteor", 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S08", "S08_spikerain", 25f), 3);
            // m16 S08：右键双横扫是机制位近身重击，CD 走每键覆盖表 3s（= 重击节奏，不被通用档砍半）
            Assert.Equal(FrozenKingSkillRules.SweepMechanicCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S08", FrozenKingSkillRules.SweepMechanicKey, 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "不存在的键", 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "", 25f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey(null, null, 25f), 3);
        }

        [Fact]
        public void TrueBodySlot_CdLength_IsResolvedPerKind_AtTheSingleCommitPoint()
        {
            // 记账分支锁：两处写 s_cdUntil 都必须用同一个解析值（mechanicCd），禁再写死 MechanicCdSeconds。
            // m14 S03：解析入口由「只看 kind」升级为「按键解析」`ResolveMechanicCdSecondsForKey`（含每键覆盖表，
            // 毒云 28s 才有生效点），记账点与 HUD 冷却环从此同一入口 —— 本锁的意图（单一解析值 + 不写死 6s）不变。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TrueBodyInput.cs")),
                "private static bool CastMonsterMechanic(");
            // T4-a：解析入口多一个**本次时长快照**参数（E5）——记账点与环分母必须传同一个值
            Assert.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)", body);
            Assert.Equal(2, CountOccurrences(body, "s_cdUntil[key] = Time.time + mechanicCd;"));
            Assert.DoesNotContain("s_cdUntil[key] = Time.time + BossMechanicRules.MechanicCdSeconds", body);
        }

        [Fact]
        public void HudCdRing_DenominatorIsTheSameSourceAsTheLedger()
        {
            // HUD 环口径（片 6）：分母必须与账本同源，否则 300s CD 的环前 294 秒都满格（看上去像卡死）。
            // T4-a（E5）：第三参数是同一个快照 `TrueBodyInput.DurationSeconds`——记账点读本类字面量、HUD 读属性，
            // 但两者指向同一个静态字段（DurationSeconds => s_durationSeconds），这就是「同源」的形状。
            string hud = StripComments(ReadSource("src", "DouluoHud.cs"));
            Assert.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.Value.MechanicKey, TrueBodyInput.DurationSeconds)", hud);
            Assert.DoesNotContain("? BossMechanicRules.MechanicCdSeconds", hud);
            // 分母不会被 CDR 打折（怪物技/机制位不经 CDR，拍板 5）：CdrPct 仍写 0
            Assert.Contains("input.CdrPct = 0f;", hud);
        }

        [Fact]
        public void TrueBodyTick_StopsLeftRightAttackDuringDescent()
        {
            // root 锁只清移动通道（攻击通道刻意保留给引导技），Attack 键走 ZInput 直读 ⇒ 必须在这里挡，
            // 否则真身期演出中玩家会在 60m 高空扑空挥砍。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TrueBodyInput.cs")),
                "public static void Tick(Player player, SoulState soul)");
            int guard = body.IndexOf("MeteorDescentRuntime.IsLockingInput", StringComparison.Ordinal);
            int attack = body.IndexOf("ZInput.GetButtonDown(\"Attack\")", StringComparison.Ordinal);
            Assert.True(guard > 0, "真身 Tick 缺陨石演出闸（左/右键怪物技不停手）");
            Assert.True(attack > guard, "闸必须在 Attack 读取之前");
        }

        [Fact]
        public void TryCastMeteorDescent_ReusesLandingGateAndShow()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "public static bool TryCastMeteorDescent(");
            // 共用普通魂技那条链：Core 合成规格 + 同一道落点校验 + 同一个演出控制器
            Assert.Contains("SkillDisplacementRules.MechanicMarkedPointTeleportSpec", body);
            Assert.Contains("TryApproveMarkedPointLanding(ctx, spec, startPos, dest, rawWanted,", body);
            Assert.Contains("MeteorDescentRuntime.TryBegin(", body);
            // 消费点与普通链同口径（发起即清 + 解武装）
            Assert.Contains("MapPointPickRuntime.TryConsumeOnCast()", body);
            Assert.Contains("SkillTargetProvider.SetMapPoint(null)", body);
            // 审计标识必须传进去（否则服务器按借用的伤害载体算授权并回拉）
            Assert.Contains("MeteorDescentRules.MechanicAuditSkillId", body);
            // 判定单源在 Core / 宿主禁写第二个距离上限字面量（片 9 起距离本就不封顶）
            Assert.DoesNotContain("JudgeMarkedPointLanding(", body);
            Assert.DoesNotContain("500f", body);
        }

        [Fact]
        public void Update_AbortsWhenTrueFormExpires()
        {
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void Update()");
            // 判据单源：只在「起演时真身激活」的 true→false 边沿中止
            Assert.Contains("MeteorDescentRules.ShouldAbortOnTrueFormEnd(_trueFormActiveAtBegin, BeastMorph.TrueActive)", body);
            Assert.Contains("真身结束，陨石俯冲取消", body);
            int check = body.IndexOf("ShouldAbortOnTrueFormEnd(", StringComparison.Ordinal);
            int abort = body.IndexOf("Abort(restorePosition: true)", check, StringComparison.Ordinal);
            Assert.True(check > 0 && abort > check, "真身到期必须先判边沿、再回原位中止");
            // 起演时快照真身态（没有快照就永远判不出边沿）
            Assert.Contains("_trueFormActiveAtBegin = BeastMorph.TrueActive;", src);
        }

        [Fact]
        public void DashAudit_MechanicOriginReportedByCoreId()
        {
            string meteor = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            Assert.Contains("_auditSkillId", meteor);

            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Contains("MeteorDescentRules.MechanicAuditSkillId", coop);
            // 机制档仍走 Core 单源授权（禁在宿主写距离上限字面量）
            Assert.Contains("SkillDisplacementRules.ResolveAuditAuthorizedMeters(", coop);
            Assert.Contains("0f, true, SkillDestinationMode.ToMarkedPoint, true", coop);
            Assert.DoesNotContain("authorized = 500f", coop);
        }

        // ---------------- 源码读取助手（仓内既有范式） ----------------

        // ============================================================================================
        // ⑬ 片 6.2 修复单：端内 bug「失败一次之后一直失败」
        //     根因 = 落点只在成功时消费，永久性失败也保留那个坏点 ⇒ 再按技能键只能拿同一个点重试，
        //     而武装 toggle 只对「无点」态生效 ⇒ 只能退出世界（ResetOnExitWorld 才清点）。
        // ============================================================================================

        [Theory]
        [InlineData(SkillCastFailure.AlreadyThere, true)]          // 点就在脚下
        [InlineData(SkillCastFailure.OutOfRange, true)]            // 落点距离是垃圾输入（片 9 起不再有 500m 上限）
        [InlineData(SkillCastFailure.Unexplored, true)]            // 没探索过
        [InlineData(SkillCastFailure.InteriorBlocked, true)]       // 施法者在室内/地牢
        [InlineData(SkillCastFailure.Blocked, true)]               // 落点被建筑占住 / 在水下
        [InlineData(SkillCastFailure.TargetAreaNotReady, false)]   // 区块未加载 ⇒ 靠近就能成功，保留点
        [InlineData(SkillCastFailure.NoMapPoint, false)]           // 本来就没点
        [InlineData(SkillCastFailure.ServerRejected, false)]       // 服务器拒绝：点本身没问题
        [InlineData(SkillCastFailure.CasterUnavailable, false)]    // 状态问题（死亡/初始化失败）：点没问题
        public void MarkedPointReject_ClearDecision_Table(SkillCastFailure reason, bool expectClear)
        {
            Assert.Equal(expectClear, SkillDisplacementRules.ShouldClearMarkedPointOnReject(reason));
        }

        [Fact]
        public void MarkedPointReject_PermanentFailure_ClearsPointAtTheSingleChokePoint()
        {
            // 宿主落地：唯一拒绝收口 RejectMarkedPointCast 里按 Core 判据清点（禁在别处再写一份 if 链）
            string src = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            string body = ExtractMethodBody(src, "private static void RejectMarkedPointCast(");

            int report = body.IndexOf("SkillCastFailureFeedback.Report(", StringComparison.Ordinal);
            int clear = body.IndexOf("ClearRejectedMarkedPoint(reason)", StringComparison.Ordinal);
            Assert.True(report > 0, "拒绝必须先上报具体原因");
            Assert.True(clear > report, "清点在「先告诉玩家原因」之后");
            Assert.Contains("SkillDisplacementRules.ShouldClearMarkedPointOnReject(reason)", body);
            Assert.Contains("ctx.MapPoint.HasValue", body);
            // 只清「这一次真的走地图选点」的落点（别的技能失败不该顺手清掉玩家的点）
            Assert.Contains("SkillDisplacementRules.IsMarkedPointTeleport(ctx.MapPoint.HasValue, spec.DestinationMode)", body);

            // 清点动作本体：清点 + 解武装 + 计数（探针 pointsCleared= 的消费点）。
            // 片 8：提示**不在**这里了（搬进 RejectMarkedPointCast 的合并句，理由见下一条 ⑭ 锁）。
            string clearBody = ExtractMethodBody(src, "private static void ClearRejectedMarkedPoint(");
            Assert.Contains("SkillTargetProvider.SetMapPoint(null)", clearBody);
            Assert.Contains("MapPointPickRuntime.Disarm()", clearBody);
            Assert.Contains("SkillCastFailureFeedback.NoteMarkedPointCleared()", clearBody);
            // 清点必须真的能落地：SetMapPoint 接受 null
            string provider = StripComments(ReadSource("src", "SkillTargetProvider.cs"));
            string setter = ExtractMethodBody(provider, "public static void SetMapPoint(Vector3? point)");
            Assert.Contains("s_mapPoint = point", setter);
        }

        // ============================================================================================
        // ⑭ 片 8：落点拒绝提示合并（原因 + 清点语义同一条）
        //     端内现象：Report 的原因与清点提示都是 MessageHud 消息，两条连发时后一条挤掉前一条
        //     ⇒ 玩家只看得到「落点不可用，已清除」，看不到「距离太远 / 那里还没探索过」。
        //     片 10 改写：兜底句（`if (!reported)`）删除 ⇒ ③ 从「只允许一处额外 ShowMsg」改为「零额外 ShowMsg」。
        // ============================================================================================

        [Fact]
        public void MarkedPointReject_ShowsExactlyOneMessage_ReasonAndClearInTheSameSentence()
        {
            string src = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            string reject = ExtractMethodBody(src, "private static void RejectMarkedPointCast(");
            string clear = ExtractMethodBody(src, "private static void ClearRejectedMarkedPoint(");

            // ① 清点路径**不再**自己弹提示（弹了就必然挤掉原因）——本锁就是片 8 的核心不变量
            Assert.DoesNotContain("DouluoPlugin.ShowMsg(", clear);

            // ② 原因与清点语义走**同一次**调用：Report 的第 4 参（整句覆盖）= 合并句
            int report = reject.IndexOf("SkillCastFailureFeedback.Report(", StringComparison.Ordinal);
            int merge = reject.IndexOf("SkillDisplacementRules.ComposeMarkedPointRejectNotice(", StringComparison.Ordinal);
            Assert.True(report > 0, "拒绝必须上报（统一反馈单源）");
            Assert.True(merge > report, "合并句必须作为同一次 Report 的文案传入，而不是再弹第二条");

            // ③ 整条拒绝路径**零**额外 ShowMsg（片 10）：节流已不再是理由 ⇒ 不许再有「兜底句」这第二处文案源
            //    （旧形态 = `if (!reported) ShowMsg(MarkedPointClearedNotice)` —— 那正是端内「只看到已清除、看不到原因」的原形）
            Assert.DoesNotContain("DouluoPlugin.ShowMsg(", reject);
            int clearAction = reject.IndexOf("ClearRejectedMarkedPoint(reason);", StringComparison.Ordinal);
            Assert.True(clearAction > report, "清点仍在「先告诉玩家原因」之后（顺序锁同 ⑬）");

            // ④ 宿主手写字面量禁入：清点句/原因句必须走 Core 单源（禁在 TraversalRuntime 再拼一份）
            Assert.DoesNotContain("已清除", reject);
            Assert.DoesNotContain("已清除", clear);

            // ⑤ Report 仍只弹一次：包办口径不变，整句覆盖只是换文案
            string feedback = StripComments(ReadSource("src", "SkillCastFailureFeedback.cs"));
            string reportBody = ExtractMethodBody(feedback, "public static bool Report(");
            Assert.Equal(1, CountOccurrences(reportBody, "DouluoPlugin.ShowMsg("));
            Assert.Contains("overrideSentence ?? SkillCastFailureRules.Compose(displayName, reason, detail)", reportBody);
        }

        [Fact]
        public void MergedRejectNotice_ReasonComesFromTheSingleSource_AndKeepsClearSemantics()
        {
            // 端内看到的句子（逐字）
            Assert.Equal(
                "陨石天降：落点不可用（距离太远，再靠近一点），已清除；再按一次重新选点",
                SkillDisplacementRules.ComposeMarkedPointRejectNotice("陨石天降", SkillCastFailure.OutOfRange, null));
            // 无技名不带前缀（与 SkillCastFailureRules.Compose 同口径）
            Assert.Equal(
                "落点不可用（那里还没探索过，无法过去），已清除；再按一次重新选点",
                SkillDisplacementRules.ComposeMarkedPointRejectNotice(null, SkillCastFailure.Unexplored, null));

            // 原因句永远来自 Describe 单源（禁第二份原因文案）：全量清点类原因逐一比对
            var clearsReasons = new[]
            {
                SkillCastFailure.AlreadyThere,
                SkillCastFailure.OutOfRange,
                SkillCastFailure.Unexplored,
                SkillCastFailure.InteriorBlocked,
                SkillCastFailure.Blocked,
            };
            foreach (var reason in clearsReasons)
            {
                string merged = SkillDisplacementRules.ComposeMarkedPointRejectNotice("陨石天降", reason, null);
                Assert.Contains(SkillCastFailureRules.Describe(reason, null), merged);
                Assert.Contains("，已清除；再按一次重新选点", merged);
            }

            // detail 也由 Describe 拼（不另造）；嵌套括号是单源的代价，接受
            string withDetail = SkillDisplacementRules.ComposeMarkedPointRejectNotice("陨石天降", SkillCastFailure.Blocked, "落点被建筑挡住");
            Assert.Contains(SkillCastFailureRules.Describe(SkillCastFailure.Blocked, "落点被建筑挡住"), withDetail);
            Assert.EndsWith("，已清除；再按一次重新选点", withDetail);

            // 禁第二份原因文案：Core 位移规则文件里不得出现失败原因字面量（清点语义字面量已在上面上锁）
            string disp = StripComments(ReadSource("src", "Core", "SkillDisplacementRules.cs"));
            Assert.Equal(1, CountOccurrences(disp, "，已清除；再按一次重新选点"));
            Assert.DoesNotContain("距离太远", disp);
            Assert.DoesNotContain("那里还没探索过", disp);
        }

        // ============================================================================================
        // ⑮ 片 10：落点拒绝「节流不得吞掉原因」（旧兜底清点句退役）
        //     端内现象（片 8 之后仍复现）：Report 自带 0.6s 同原因节流，第二次拒绝被吞掉 ⇒ 兜底只弹旧清点句
        //     ⇒ 玩家看到「落点不可用，已清除」却读不到原因。修法 = 该路径整条跳过节流，兜底句与旧文案一起删。
        // ============================================================================================

        [Fact]
        public void MarkedPointReject_BypassThrottle_IsTheOnlyGate_AndOldClearNoticeIsGone()
        {
            string src = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            string reject = ExtractMethodBody(src, "private static void RejectMarkedPointCast(");

            // ① 拒绝路径必须**跳过节流**——否则第二次拒绝又只剩兜底句/静默
            Assert.Equal(1, CountOccurrences(reject, "bypassThrottle: true"));
            // ② reported 标志与兜底句必须一起消失（留任一个都是旧形态的回归入口）
            Assert.DoesNotContain("bool reported", reject);

            // ③ 口子收紧：全 src/ 只有这一处跳过节流（防「想多说两句」被顺手用掉）
            int uses = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                uses += CountOccurrences(StripComments(File.ReadAllText(file).Replace("\r\n", "\n")), "bypassThrottle: true");
            }
            Assert.Equal(1, uses);

            // ④ 判定单源仍在 Core：宿主只透传（Report 末参原样递给 ShouldReport）
            string feedback = StripComments(ReadSource("src", "SkillCastFailureFeedback.cs"));
            int sig = feedback.IndexOf("public static bool Report(", StringComparison.Ordinal);
            int open = feedback.IndexOf('{', sig);
            Assert.True(sig > 0 && open > sig, "未找到 Report 的声明");
            Assert.Contains("bool bypassThrottle = false", feedback.Substring(sig, open - sig));
            string reportBody = ExtractMethodBody(feedback, "public static bool Report(");
            Assert.Contains("SkillCastFailureRules.DefaultThrottleSeconds, bypassThrottle)", reportBody);

            // ⑤ 旧单独清点句 + 其 Suffix 常量已无消费点 ⇒ 删除（反射锁：不许静静回来）
            const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
            Assert.Null(typeof(SkillDisplacementRules).GetField("MarkedPointClearedNotice", pub));
            Assert.Null(typeof(SkillDisplacementRules).GetField("MarkedPointClearedSuffix", pub));
        }

        [Fact]
        public void StaleVanillaTeleport_IsClearedAtCastEntry_NotSilentlyIgnored()
        {
            // 第二嫌疑：原版 m_teleporting 残留 ⇒ TeleportTo 永远 false ⇒ 「传送还在冷却」一直失败。
            // 修复 = 施放入口主动清残留 + 明确告知；失败文案还要区分「残留」与「真冷却」。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string begin = ExtractMethodBody(src, "public static bool TryBegin(");

            int probe = begin.IndexOf("if (player.IsTeleporting())", StringComparison.Ordinal);
            int clear = begin.IndexOf("ClearVanillaTeleportState(player)", StringComparison.Ordinal);
            int teleport = begin.IndexOf("player.TeleportTo(landingPos", StringComparison.Ordinal);
            Assert.True(probe > 0, "施放入口必须检测残留传送标志");
            Assert.True(clear > probe, "检测到残留后必须主动清理");
            Assert.True(teleport > clear, "清理必须发生在发起传送之前");
            // 绝不静默：清成功/清失败都要有话说
            Assert.Contains("清理了上一次遗留的传送状态", begin);
            Assert.Contains("清理失败", begin);
            // 失败文案分流：残留 vs 冷却
            Assert.Contains("上一次传送还没收尾", begin);

            // 反射目标必须是原版真实字段（Player.m_teleporting: private bool / m_teleportTimer: private float）
            // 反射目标必须是原版真实字段名（类型对照反编译：Player.m_teleporting = private bool / m_teleportTimer = private float；
            // 测试工程只引用 Core、加载不到 assembly_valheim，故字段类型这条只能在源码/文档层面钉住，端内由 reflect 日志兜底）。
            Assert.Contains("typeof(Player).GetField(\"m_teleporting\"", src);
            Assert.Contains("typeof(Player).GetField(\"m_teleportTimer\"", src);
            Assert.Contains("BindingFlags.NonPublic", src);
        }

        [Fact]
        public void CastEntry_HasNoSilentFailure_AndGenericEchoDoesNotBuryTheReason()
        {
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string begin = ExtractMethodBody(src, "public static bool TryBegin(");
            // 死亡/非 owner 以前是静默 return false（玩家只看到「释放失败」且没有原因）
            Assert.Contains("SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.CasterUnavailable", begin);
            // Init 抛异常会留下「无人注销却继续跑 Update」的控制器 ⇒ 必须干净收尾
            Assert.Contains("ctrl.ReleaseForWorldExit()", begin);
            Assert.Contains("演出初始化失败", begin);

            // 通用「XX 释放失败」只在没人报过具体原因时补一句
            string tbi = ExtractMethodBody(StripComments(ReadSource("src", "TrueBodyInput.cs")),
                "private static bool CastMonsterMechanic(");
            int serial = tbi.IndexOf("int reportSerial = SkillCastFailureFeedback.ReportSerial;", StringComparison.Ordinal);
            int guard = tbi.IndexOf("if (SkillCastFailureFeedback.ReportSerial == reportSerial)", StringComparison.Ordinal);
            Assert.True(serial > 0, "分派前必须记上报序号");
            Assert.True(guard > serial, "通用失败句必须被「是否已报过具体原因」挡住");
        }

        [Fact]
        public void Probe_EchoesLastReject_ForOnSiteDiagnosis()
        {
            string probe = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            // 片 6.2：端内复现「一直失败」时直接读出原因码，不靠猜
            Assert.Contains("lastReject=", probe);
            Assert.Contains("SkillCastFailureFeedback.LastMarkedPointReject", probe);
            Assert.Contains("pointsCleared=", probe);
            Assert.Contains("SkillCastFailureFeedback.MarkedPointClearCount", probe);
        }

        // ============================================================================================
        // ⑭ 片 6.3 收口单：真身机制位「任何失败都必须有具体原因」（不出现模糊的「XX 释放失败」）
        // ============================================================================================

        [Fact]
        public void DispatchMeteorDescent_EveryFailedReturn_HasUserFacingFeedback()
        {
            // 切片锁：DispatchMeteorDescent 内每条 `return Failed` 的前 6 行内必须有
            // Report / ShowMsg / NoteReportedElsewhere 之一（否则玩家只会看到上层那句模糊的「释放失败」）。
            // 端内 6.2 复测残余 = RejectMapOpen 只 ShowMsg 没进统一反馈 ⇒ 本条若退回去必须红。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossMechanicRuntime.cs")),
                "public static BossMechanicDispatchResult DispatchMeteorDescent(");
            // 逐条扫：每个 `return ...Failed;` 回看 400 字符窗口里必须有反馈调用（避免用换行字面量，纯 IndexOf 口径）
            const string failedReturn = "return BossMechanicDispatchResult.Failed;";
            int checkedReturns = 0;
            int at = body.IndexOf(failedReturn, StringComparison.Ordinal);
            while (at >= 0)
            {
                checkedReturns++;
                int from = Math.Max(0, at - 400);
                string window = body.Substring(from, at - from);
                Assert.True(window.Contains("SkillCastFailureFeedback.Report(")
                            || window.Contains("DouluoPlugin.ShowMsg(")
                            || window.Contains("NoteReportedElsewhere("),
                    "偏移 " + at + " 处的 return Failed 前面没有用户可见反馈（会退化成「释放失败」）");
                at = body.IndexOf(failedReturn, at + failedReturn.Length, StringComparison.Ordinal);
            }
            Assert.True(checkedReturns >= 3, "DispatchMeteorDescent 的 Failed 返回点数量异常（应含 caster null / 地图开着 / 载体缺失）");
        }

        [Fact]
        public void DispatchMeteorDescent_MapOpen_ReportsThroughTheUnifiedChannel()
        {
            // 端内残余路径 1（最大嫌疑）：RejectMapOpen 以前只 ShowMsg ⇒ ReportSerial 不变 ⇒ 上层补「释放失败」。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "BossMechanicRuntime.cs")),
                "public static BossMechanicDispatchResult DispatchMeteorDescent(");
            int branch = body.IndexOf("case MeteorTriggerAction.RejectMapOpen:", StringComparison.Ordinal);
            int nextCase = body.IndexOf("case MeteorTriggerAction.ArmMapPointPick:", StringComparison.Ordinal);
            Assert.True(branch > 0 && nextCase > branch, "未找到 RejectMapOpen 分支");
            string seg = body.Substring(branch, nextCase - branch);
            Assert.Contains("SkillCastFailureFeedback.Report(", seg);
            Assert.Contains("先关掉大地图（M）再按 3 陨石俯冲", seg);
            Assert.DoesNotContain("DouluoPlugin.ShowMsg(", seg);   // 不许再绕过统一通道
        }

        [Fact]
        public void Dispatch_SafetyNet_ReportsWhenNobodyDid()
        {
            // 外层安全网：任何 Failed 且进入后 ReportSerial 未变 ⇒ 补一条点名机制键的兜底提示。
            // 这层保证「将来新加的静默失败」也不会以「释放失败」的形态出现在玩家眼前。
            string src = StripComments(ReadSource("src", "BossMechanicRuntime.cs"));
            string body = ExtractMethodBody(src, "public static BossMechanicDispatchResult DispatchDetailed(");
            int capture = body.IndexOf("int serial = SkillCastFailureFeedback.ReportSerial;", StringComparison.Ordinal);
            int call = body.IndexOf("DispatchDetailedCore(", StringComparison.Ordinal);
            int guard = body.IndexOf("if (result == BossMechanicDispatchResult.Failed && SkillCastFailureFeedback.ReportSerial == serial)",
                StringComparison.Ordinal);
            int report = body.IndexOf("SkillCastFailureFeedback.Report(", StringComparison.Ordinal);
            Assert.True(capture > 0, "缺少进入时序号快照");
            Assert.True(call > capture, "先快照再调内核");
            Assert.True(guard > call, "失败后用序号比对判断「有没有人报过」");
            Assert.True(report > guard, "没人报过时必须补一条兜底提示");
            Assert.Contains("机制「", body);   // 兜底提示必须点名机制键（可诊断）

            // 内核拆分仍在（安全网只包一层，不复制分派逻辑）
            Assert.Contains("private static BossMechanicDispatchResult DispatchDetailedCore(", src);
        }

        [Fact]
        public void CastEntry_RemainingSilentReturns_AllReport()
        {
            // 端内残余路径 2：TryCastMeteorDescent 开头两条静默 return + 落点消失。
            string traversal = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            string body = ExtractMethodBody(traversal, "public static bool TryCastMeteorDescent(");
            Assert.DoesNotContain("if (caster == null || soul == null || landingPlan == null) return false;", body);
            Assert.DoesNotContain("if (!marked.HasValue) return false;", body);
            Assert.Contains("陨石天降的落地载体计划缺失", body);
            Assert.Contains("SkillCastFailure.NoMapPoint", body);

            // 控制器入口的上下文检查同样不许静默
            string runtime = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "public static bool TryBegin(");
            Assert.DoesNotContain("if (ctx == null || ctx.Caster == null || ctx.Soul == null) return false;", runtime);
            Assert.Contains("施法上下文不完整", runtime);
        }

        [Fact]
        public void NoteReportedElsewhere_IncrementsSerialWithoutText()
        {
            // 新 API 的语义：只递增序号（让上层知道「已经说过了」），不弹任何文本。
            string src = StripComments(ReadSource("src", "SkillCastFailureFeedback.cs"));
            string body = ExtractMethodBody(src, "public static void NoteReportedElsewhere()");
            Assert.Contains("ReportSerial++", body);
            Assert.DoesNotContain("ShowMsg", body);
            Assert.DoesNotContain("Compose", body);
        }

        // ============================================================================================
        // ⑮ 片 6.4：演出期间藏起真身龙模型 + 斜线俯冲
        // ============================================================================================

        [Fact]
        public void BeginDescent_HidesBodyThenCloneThenBuildsRock()
        {
            // 尘端内观感：不藏克隆体 = 「一条龙从天上掉下来」。起演帧顺序必须是
            // 藏本体 → 藏龙模型（克隆体）→ 挂岩块（顺序错会导致岩块被克隆体遮住或漏藏）。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "MeteorDescentRuntime.cs")),
                "private void BeginDescent()");
            int hideBody = body.IndexOf("HidePlayerVisuals();", StringComparison.Ordinal);
            int hideClone = body.IndexOf("BeastMorph.TryHideTrueFormClone(_player, _hiddenCloneRenderers)", StringComparison.Ordinal);
            int rock = body.IndexOf("BuildMeteorVisual();", StringComparison.Ordinal);
            Assert.True(hideBody > 0, "起演帧缺少藏本体");
            Assert.True(hideClone > hideBody, "藏克隆体必须在本体之后");
            Assert.True(rock > hideClone, "挂岩块必须在藏克隆体之后");
        }

        [Fact]
        public void CleanupVisuals_RestoresCloneBeforeBody_ThenBodyThenRock()
        {
            // 落地帧顺序：龙模型先现身（尘要的「爆炸后龙才出现」）→ 本体 → 清岩块。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string body = ExtractMethodBody(src, "private void CleanupVisuals()");
            int clone = body.IndexOf("BeastMorph.RestoreTrueFormClone(_hiddenCloneRenderers)", StringComparison.Ordinal);
            int bodyVis = body.IndexOf("RestorePlayerVisuals();", StringComparison.Ordinal);
            int rock = body.IndexOf("Destroy(_meteorVisual)", StringComparison.Ordinal);
            Assert.True(clone > 0, "恢复阶段缺少「龙模型现身」");
            Assert.True(bodyVis > clone, "恢复本体必须在克隆体之后");
            Assert.True(rock > bodyVis, "清岩块必须在最后");

            // RecoverBody 仍是「先视觉、再账本、最后解锁」（片 3.1 顺序锁不许破）
            string recover = ExtractMethodBody(src, "private void RecoverBody()");
            int cleanup = recover.IndexOf("CleanupVisuals();", StringComparison.Ordinal);
            int ledger = recover.IndexOf("ClearFallDamageSuppression();", StringComparison.Ordinal);
            int unlock = recover.IndexOf("_locksInput = false;", StringComparison.Ordinal);
            Assert.True(cleanup > 0 && ledger > cleanup && unlock > ledger, "RecoverBody 顺序被改坏");
        }

        [Fact]
        public void CloneLedger_FollowsTheOnlyWhatWeHidSemantics_AndSurvivesCloneDestruction()
        {
            // 账本语义（片 3.1 / S-1 的同一套）：只记「被我们关掉、关之前亮着」的渲染器 ⇒ 无条件恢复永不误伤。
            string morph = StripComments(ReadSource("src", "BeastMorph.cs"));
            string hide = ExtractMethodBody(morph, "public static bool TryHideTrueFormClone(Player p, List<Renderer> ledger)");
            Assert.Contains("if (r == null || !r.enabled) continue;", hide);
            Assert.Contains("ledger.Add(r);", hide);
            // 没有克隆体时不动账本
            Assert.Contains("if (clone == null) return false;", hide);

            string restore = ExtractMethodBody(morph, "public static void RestoreTrueFormClone(List<Renderer> ledger)");
            // 真身到期时克隆体已被 ClearTrueForm 销毁 ⇒ Unity 已销毁对象的 != null 为 false ⇒ 丢弃且不抛
            Assert.Contains("if (ledger[i] != null) ledger[i].enabled = true;", restore);
            Assert.Contains("ledger.Clear();", restore);

            // 与真身系统自己的本体账本互不干扰（两套 ledger：s_hidden vs 调用方传入）
            Assert.DoesNotContain("s_hidden", hide);
            Assert.DoesNotContain("s_hidden", restore);
        }

        [Fact]
        public void TrueFormExpiryDuringShow_StillAbortsAndRestoreStaysSafe()
        {
            // 兼容确认（片 4 的真身到期中止 + 片 6.4 的克隆体账本）：
            // 中止路径 Abort → CleanupVisuals → RestoreTrueFormClone（此时克隆体可能已销毁，判空即安全）。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string abort = ExtractMethodBody(src, "internal void Abort(bool restorePosition)");
            Assert.Contains("CleanupVisuals();", abort);
            // 真身到期判定仍在中止之前（片 4 的 ShouldAbortOnTrueFormEnd 未被本片改动）
            Assert.Contains("MeteorDescentRules.ShouldAbortOnTrueFormEnd(", src);
            // S-1 隐形闸（片 3.1）仍在：恢复本体无 TrueActive 早退
            string restoreBody = ExtractMethodBody(src, "private void RestorePlayerVisuals()");
            Assert.DoesNotContain("TrueActive", restoreBody);
            // 世界卸载路径不恢复（场景正在拆）—— 与既有口径一致
            string exit = ExtractMethodBody(src, "internal void ReleaseForWorldExit()");
            Assert.DoesNotContain("RestoreTrueFormClone", exit);
        }

        // ============================================================================================
        // ⑯ 片 7：空中岩块 = 落地那颗石头（模型统一）＋落地收石
        // ============================================================================================

        [Fact]
        public void AirVisual_UsesTheVanillaLandingStone_NotTheProceduralPrimitive()
        {
            // 尘端内观感：空中那颗（程序化橙球）和落地显示的石头（原版火球 Meteor 石体）不是同一个模型。
            // 本片把空中岩块换成原版石体的网格+材质；程序化拼块只许留在“资源漂移兜底”那一条支线上。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string build = ExtractMethodBody(src, "private void BuildMeteorVisual()");
            int tryNative = build.IndexOf("FaderEntranceFx.TryGetMeteorRockModel(", StringComparison.Ordinal);
            int buildNative = build.IndexOf("BuildNativeRock(rockMesh, rockMaterial)", StringComparison.Ordinal);
            int buildFallback = build.IndexOf("BuildProceduralFallbackRock()", StringComparison.Ordinal);
            Assert.True(tryNative > 0, "空中岩块没有取原版石体模型");
            Assert.True(buildNative > tryNative, "取到石体后必须用它搭岩块");
            Assert.True(buildFallback > buildNative, "程序化拼块只能是 else 支线（兜底）");

            // 反锁：旧程序化尺寸只能活在兜底里（谁把 CreatePrimitive @ (1.5,1.35,1.6) 搬回主路径立刻红）
            string fallback = ExtractMethodBody(src, "private void BuildProceduralFallbackRock()");
            Assert.DoesNotContain("new Vector3(1.5f, 1.35f, 1.6f)", build);
            Assert.Contains("new Vector3(1.5f, 1.35f, 1.6f)", fallback);
            Assert.Contains("GameObject.CreatePrimitive(PrimitiveType.Sphere)", fallback);

            // 石体本身：共享资产 + 归一化 + 几何中心对齐（每帧自转不甩圈）
            string native = ExtractMethodBody(src, "private void BuildNativeRock(Mesh mesh, Material material)");
            Assert.Contains("filter.sharedMesh = mesh;", native);
            Assert.Contains("renderer.sharedMaterial = material;", native);
            Assert.Contains("FaderEntranceFxRules.ResolveAirRockUniformScale(", native);
            Assert.Contains("FaderEntranceFxRules.MeteorAirRockLongestEdgeMeters", native);
            Assert.Contains("rock.transform.localPosition = -bounds.center * scale;", native);
            // 共享资产 ⇒ 不复制网格、不新建材质（零泄漏，且与落地那颗石头是同一份资源）
            Assert.DoesNotContain("Instantiate(", native);
            Assert.DoesNotContain("ProcAssets.", native);
            // 新建 GameObject + MeshFilter/MeshRenderer 天然无碰撞体（旧主路径那句“剥 Collider”现只在兜底里）
            Assert.DoesNotContain("Collider", native);
        }

        [Fact]
        public void AirVisual_KeepsTheExistingSpinAndGrowContract()
        {
            // “沿用现有口径”：切模型不改运动口径——仍挂在玩家位置 +0.8m、仍每帧三轴自转、仍从 0.25 长到 1。
            string src = StripComments(ReadSource("src", "MeteorDescentRuntime.cs"));
            string fly = ExtractMethodBody(src, "private void FlyStep(float elapsed)");
            Assert.Contains("_meteorVisual.transform.position = pos + Vector3.up * 0.8f;", fly);
            Assert.Contains("_meteorVisual.transform.Rotate(", fly);
            Assert.Contains("_meteorVisual.transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, grow);", fly);

            string build = ExtractMethodBody(src, "private void BuildMeteorVisual()");
            Assert.Contains("_meteorVisual.transform.localScale = Vector3.one * 0.25f;", build);

            // 清理路径仍是销毁挂点根物体（子物体随之销毁）——落地帧不留岩块
            string cleanup = ExtractMethodBody(src, "private void CleanupVisuals()");
            Assert.Contains("Destroy(_meteorVisual)", cleanup);
        }

        [Fact]
        public void LandingStone_IsRetiredAtIgnite_AndLandingFxKeepsItsPrefabs()
        {
            // 落地“不在地上显示石头”的单点 = 引爆动作里收石（两端各自按自己算出的落地时刻做，零网络面）。
            string sync = StripComments(ReadSource("src", "MeteorFireballSync.cs"));
            string ignite = ExtractMethodBody(sync, "internal static void Ignite(GameObject fireball)");
            Assert.Contains("RetireMeteorRock(smash)", ignite);
            string retire = ExtractMethodBody(sync, "internal static void RetireMeteorRock(MeteorSmash smash)");
            Assert.Contains("smash.m_meteorObject", retire);
            Assert.Contains("rock.SetActive(false)", retire);

            // 落地爆炸名单不动：fx_fader_meteor_hit 里本来就没有石体模型（只有 5s 飞溅碎屑）⇒ 不需要换/删 prefab
            string fx = StripComments(ReadSource("src", "FaderEntranceFx.cs"));
            string landing = ExtractMethodBody(fx, "public static void PlayLandingFx(Vector3 pos)");
            Assert.Contains("SpawnLongLived(FaderEntranceFxRules.LandingHitFxPrefab, pos);", landing);
            Assert.Contains("SpawnLongLived(FaderEntranceFxRules.LandingRoarFxPrefab, pos);", landing);
            Assert.DoesNotContain("SetActive", landing);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。迁移后委托 tests/SourceLockKit.cs 单源（跳过字符串/注释/char 字面量里的花括号）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>数子串出现次数（用于锁「两处 CD 记账都必须用同一个解析值」这类计数不变式）。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
            }
            return count;
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
