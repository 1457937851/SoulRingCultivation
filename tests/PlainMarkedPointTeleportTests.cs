using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-2（待办#16 / B7）：**纯地图传送** `to_marked_point_plain`（+ `to_caster` 全保留，尘 2026-12-09 推翻 C18）。
    ///
    /// <para>设计 §17.4 的三处最小改动（① 两值都算地图传送 ② 新增 `UsesMeteorDescent` ③ 宿主
    /// `handedToMeteor` 加门）+ 审计授权（B7：plain 远距不得被服务器拉回）+ 强制引导（plain 必须
    /// `channel_hold` + 10 秒 + 不能移动，写侧自动切 / lint 红两道）。</para>
    ///
    /// <para>身份：`to_marked_point` 是**龙王真身的陨石天降**（150 米砸落 7 秒，数据零使用但代码完整，
    /// 禁改行为）；plain 是工坊新值走纯传送。两值共用「不限距离 / 区块未加载拒绝退费 / 落点丢失硬拒」，
    /// **只差演不演**。</para>
    /// </summary>
    public sealed class PlainMarkedPointTeleportTests
    {
        // ============================================================================================
        // ① 词表与枚举：plain 进表（第八个），to_caster 保留（尘 2026-12-09 推翻 C18）
        // ============================================================================================

        [Fact]
        public void Plain_IsEighthMember_AndRoundTripsOnWire()
        {
            Assert.Equal(8, SkillDisplacementRules.DestinationModeWireNames.Count);
            Assert.Contains("to_marked_point_plain", SkillDisplacementRules.DestinationModeWireNames);
            Assert.Equal("to_marked_point_plain", SkillDisplacementRules.ToWire(SkillDestinationMode.ToMarkedPointPlain));

            SkillDestinationMode mode;
            // 宽容口径：下划线/连字符/空格/大小写不敏感（剥非字母数字再比）
            foreach (string raw in new[] { "to_marked_point_plain", "ToMarkedPointPlain", "to-marked-point-plain", "to marked point plain" })
            {
                Assert.True(SkillDisplacementRules.TryParseDestinationMode(raw, out mode), raw + " 应可解析");
                Assert.Equal(SkillDestinationMode.ToMarkedPointPlain, mode);
            }
        }

        [Fact]
        public void ToCaster_IsKeptInEnum_AndOldWireStillParses()
        {
            // 尘 2026-12-09 裁决推翻 C18：`to_caster` 是 teleport_targets「拉人」的唯一载体，全保留。
            // 本格反锁「不许再被撤」：枚举成员在、词表在、两条解析路径都吃得下。
            Assert.Contains("ToCaster", Enum.GetNames(typeof(SkillDestinationMode)));
            Assert.Equal(3, (int)SkillDestinationMode.ToCaster);   // 序数不得挪（旧序列化/旧端读数）
            Assert.Contains("to_caster", SkillDisplacementRules.DestinationModeWireNames);
            Assert.Equal("to_caster", SkillDisplacementRules.ToWire(SkillDestinationMode.ToCaster));

            SkillDestinationMode mode;
            Assert.True(SkillDisplacementRules.TryParseDestinationMode("to_caster", out mode));
            Assert.Equal(SkillDestinationMode.ToCaster, mode);
            string error;
            Assert.True(SkillDisplacementRules.TryResolveTeleportDestinationMode("to_caster", out mode, out error), error);
            Assert.Equal(SkillDestinationMode.ToCaster, mode);
        }

        [Fact]
        public void ToCaster_KeepsAllThreeSourceConsumers()
        {
            // 三处 src 消费（SkillDefV3Lint 种子 / SkillTeleportRules 落点分支 / TraversalRuntime 落点分支）
            // 必须全在：撤任何一处就是「枚举在、没人实现」的静默死值。
            Assert.Contains("SkillDestinationMode.ToCaster",
                ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("SkillDestinationMode.ToCaster",
                ReadSource("src", "Core", "SkillTeleportRules.cs"));
            Assert.Contains("SkillDestinationMode.ToCaster",
                ReadSource("src", "TraversalRuntime.cs"));
        }

        [Fact]
        public void TeleportTargetsVocabulary_ExcludesPlain()
        {
            // plain 是自身纯传送（配强制引导 + −20 定价）；teleport_targets 是把别人送走，没有这套上下文 ⇒ 死值，排除。
            Assert.DoesNotContain("to_marked_point_plain", SkillDisplacementRules.TeleportDestinationWireNames);
            // 反向锁：排除不得把它从自身位移表里也排掉
            Assert.Contains("to_marked_point_plain", SkillDisplacementRules.DestinationModeWireNames);
        }

        // ============================================================================================
        // ② 三判据兼容两值（B7 ①）
        // ============================================================================================

        [Theory]
        [InlineData(true, SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(true, SkillDestinationMode.ToMarkedPointPlain, true)]
        [InlineData(false, SkillDestinationMode.ToMarkedPoint, false)]
        [InlineData(false, SkillDestinationMode.ToMarkedPointPlain, false)]
        [InlineData(true, SkillDestinationMode.ToAimPoint, false)]
        [InlineData(true, SkillDestinationMode.ToThrowMark, false)]
        public void IsMarkedPointTeleport_CoversBothValues_AndStillRequiresMapPoint(
            bool hasMapPoint, SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.IsMarkedPointTeleport(hasMapPoint, mode));
        }

        [Theory]
        [InlineData(false, SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(false, SkillDestinationMode.ToMarkedPointPlain, true)]
        [InlineData(true, SkillDestinationMode.ToMarkedPoint, false)]
        [InlineData(true, SkillDestinationMode.ToMarkedPointPlain, false)]
        [InlineData(false, SkillDestinationMode.ToAimPoint, false)]
        public void ShouldRejectMissingMarkedPoint_CoversBothValues(bool hasMapPoint, SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.ShouldRejectMissingMarkedPoint(hasMapPoint, mode));
            // 互补不相交（两判据同时为真 = 判据写坏）
            Assert.False(expected && SkillDisplacementRules.IsMarkedPointTeleport(hasMapPoint, mode));
        }

        [Theory]
        [InlineData(SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(SkillDestinationMode.ToMarkedPointPlain, true)]
        [InlineData(SkillDestinationMode.ToAimPoint, false)]
        [InlineData(SkillDestinationMode.ToThrowMark, false)]
        [InlineData(SkillDestinationMode.BehindTarget, false)]
        public void ShouldRefundOnMarkedPointReject_CoversBothValues(SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.ShouldRefundOnMarkedPointReject(mode));
        }

        [Fact]
        public void IsMarkedPointSource_IsTheSingleJudge()
        {
            // 单源判据：三判据与审计授权都只认它（漏一处 = 只有一种地图传送不限距离）
            Assert.True(SkillDisplacementRules.IsMarkedPointSource(SkillDestinationMode.ToMarkedPoint));
            Assert.True(SkillDisplacementRules.IsMarkedPointSource(SkillDestinationMode.ToMarkedPointPlain));
            Assert.False(SkillDisplacementRules.IsMarkedPointSource(SkillDestinationMode.ToOrigin));

            string body = SourceLockKit.ExtractMethodBody(
                ReadSource("src", "Core", "SkillDisplacementRules.cs"),
                "public static bool IsMarkedPointTeleport(bool hasMapPoint, SkillDestinationMode mode)");
            Assert.Contains("IsMarkedPointSource(mode)", body);
        }

        // ============================================================================================
        // ③ 演不演：UsesMeteorDescent 只认旧值（B7 ②/③）
        // ============================================================================================

        [Theory]
        [InlineData(SkillDestinationMode.ToMarkedPoint, true)]
        [InlineData(SkillDestinationMode.ToMarkedPointPlain, false)]
        [InlineData(SkillDestinationMode.ToAimPoint, false)]
        [InlineData(SkillDestinationMode.ToOrigin, false)]
        public void UsesMeteorDescent_OnlyForTheLegacyValue(SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.UsesMeteorDescent(mode));
        }

        [Fact]
        public void TraversalRuntime_HandsBodyToMeteorOnlyBehindTheGate()
        {
            // 宿主侧唯一门（设计 §17.4 ③）：漏了这条门 ⇒ plain 也被抬到高空砸 7 秒 = 待办#16 白做。
            string traversal = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(traversal, "private static bool ExecuteResolvedDashMove(");
            Assert.Contains("SkillDisplacementRules.UsesMeteorDescent(spec.DestinationMode)", body);

            // 两值与旧值的落点解算共用同一分支（差异只在演不演）
            string resolve = SourceLockKit.ExtractMethodBody(traversal,
                "private static Vector3 ResolveTeleportDestination(");
            Assert.Contains("case SkillDestinationMode.ToMarkedPointPlain:", resolve);
        }

        // ============================================================================================
        // ④ 审计授权（B7）：plain 远距不得被服务器拉回 —— 基底重载修好即覆盖真身机制档
        // ============================================================================================

        [Fact]
        public void AuditAuthorization_CoversPlain_SoLongTeleportsAreNotPulledBack()
        {
            Assert.Equal(SkillDisplacementRules.UnboundedDistanceMeters,
                SkillDisplacementRules.ResolveAuditAuthorizedMeters(60f, true, SkillDestinationMode.ToMarkedPointPlain));
            Assert.True(float.IsPositiveInfinity(
                SkillDisplacementRules.ResolveAuditAuthorizedMeters(60f, true, SkillDestinationMode.ToMarkedPointPlain)));
            // 未声明地图点 ⇒ 原样返回（零变化）
            Assert.Equal(8f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(8f, false, SkillDestinationMode.ToMarkedPointPlain), 3);
            // 非地图选点语义不受影响
            Assert.Equal(8f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(8f, true, SkillDestinationMode.ToAimPoint), 3);

            // 四参重载（真身机制档）转发基底 ⇒ 改基底即全覆盖：plain 走机制档也应是 +∞
            Assert.Equal(SkillDisplacementRules.UnboundedDistanceMeters,
                SkillDisplacementRules.ResolveAuditAuthorizedMeters(60f, true, SkillDestinationMode.ToMarkedPointPlain, true));
            Assert.Equal(8f, SkillDisplacementRules.ResolveAuditAuthorizedMeters(8f, true, SkillDestinationMode.ToAimPoint, false), 3);
        }

        [Fact]
        public void TeleportMaxDistance_IsUnboundedForBothMarkedPointValues()
        {
            Assert.Equal(SkillDisplacementRules.UnboundedDistanceMeters,
                SkillDisplacementRules.ResolveTeleportMaxDistance(40f, SkillDisplacementRules.IsMarkedPointSource(SkillDestinationMode.ToMarkedPointPlain)));
            Assert.Equal(40f, SkillDisplacementRules.ResolveTeleportMaxDistance(40f, false), 3);
        }

        // ============================================================================================
        // ⑤ 强制引导（B7）：plain 必须 channel_hold + ≥10 秒 + 不能移动
        // ============================================================================================

        [Theory]
        [InlineData(true, 10f, true, true)]
        [InlineData(true, 15f, true, true)]        // 更长更好：不判超限
        [InlineData(true, 9.9f, true, false)]      // 短了 = 风险抵押没补上
        [InlineData(true, 10f, false, false)]      // 能跑 = 白送位移
        [InlineData(false, 10f, true, false)]      // 不是引导投送（例如 instant）
        [InlineData(true, float.NaN, true, false)]
        [InlineData(true, float.PositiveInfinity, true, false)]
        public void SatisfiesPlainForcedChannel_Table(bool channel, float seconds, bool locked, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.SatisfiesPlainForcedChannel(channel, seconds, locked));
            // 浮点容差：10.0 文本往返可能落成 9.9999999
            Assert.True(SkillDisplacementRules.SatisfiesPlainForcedChannel(true, 10f - 5e-5f, true));
        }

        [Fact]
        public void Lint_PlainWithoutForcedChannel_IsRed()
        {
            var def = DashDef("to_marked_point_plain", SkillDelivery.Instant);
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.SingleOrDefault(i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("10", issue.Message);
        }

        [Theory]
        [InlineData("9")]     // 时长不足
        [InlineData("")]      // 没写时长
        public void Lint_PlainWithTooShortChannel_IsRed(string duration)
        {
            var def = DashDef("to_marked_point_plain", SkillDelivery.ChannelHold, duration, "1");
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
        }

        [Fact]
        public void Lint_PlainWithLockMoveZero_IsRed_ButLockedPolicyIsGreen()
        {
            var notLocked = DashDef("to_marked_point_plain", SkillDelivery.ChannelHold, "10", "0");
            Assert.Contains(SkillDefV3Lint.LintSingle(notLocked).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);

            // 新旋钮 move_policy=locked 与 lock_move=1 同口径（适配器两键都会落成 lock_move，任一到达即算）
            var locked = DashDef("to_marked_point_plain", SkillDelivery.ChannelHold, "10", null);
            locked.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey] =
                SkillDisplacementRules.PlainChannelMovePolicyLocked;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(locked).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
        }

        [Fact]
        public void Lint_FullyConfiguredPlain_IsGreen_AndLegacyValueNeedsNoChannel()
        {
            var ok = DashDef("to_marked_point_plain", SkillDelivery.ChannelHold, "10", "1");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);

            // 旧值（龙王真身陨石）不受本门约束：它的风险抵押是 7 秒砸落，不是站桩引导
            var legacy = DashDef("to_marked_point", SkillDelivery.DashMove);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(legacy).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
        }

        // ============================================================================================
        // ⑥ 写侧自动切：选中 plain 就把三件补齐（与 lint 读同一个判据）
        // ============================================================================================

        [Fact]
        public void WriteSide_AutoSwitchesToForcedChannel_OnParamKeyPath()
        {
            var def = DashDef("none", SkillDelivery.Instant);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery_params", "to_marked_point_plain",
                SkillDisplacementRules.DestinationModeKey));

            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.Equal("10", def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey]);
            Assert.Equal("1", def.DeliveryParams[SkillDisplacementRules.PlainChannelLockMoveKey]);
            // 自动切与 lint 同判据 ⇒ 写完即绿
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPlainTeleportForcedChannel);
        }

        [Fact]
        public void WriteSide_AutoSwitches_OnDottedFieldPath_Too()
        {
            var def = DashDef("none", SkillDelivery.Instant);
            Assert.True(SkillForgeFieldAccess.SetValue(def,
                SkillForgeFieldAccess.DeliveryParamsPrefix + SkillDisplacementRules.DestinationModeKey, "to_marked_point_plain"));

            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillDisplacementRules.PlainChannelLockMoveKey]);
        }

        [Fact]
        public void WriteSide_DoesNotOverwriteLongerChannel_AndKeepsMovePolicyForm()
        {
            // 作者要 15 秒 ⇒ 保留（自动切只补「不足」，不覆盖作者意图）
            var def = DashDef("none", SkillDelivery.ChannelHold, "15", null);
            def.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey] = "free";
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery_params", "to_marked_point_plain",
                SkillDisplacementRules.DestinationModeKey));

            Assert.Equal("15", def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey]);
            // move_policy 键存在时改它而不是新加 lock_move（两键并写会撞 M8-10 的黄「两把旋钮打架」）
            Assert.Equal(SkillDisplacementRules.PlainChannelMovePolicyLocked,
                def.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey]);
            Assert.False(def.DeliveryParams.ContainsKey(SkillDisplacementRules.PlainChannelLockMoveKey));
        }

        [Fact]
        public void WriteSide_LeavesOtherDestinationModesAlone()
        {
            var def = DashDef("none", SkillDelivery.Instant);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery_params", "to_aim_point",
                SkillDisplacementRules.DestinationModeKey));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey(SkillDisplacementRules.PlainChannelLockMoveKey));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 DashDef(string destination, SkillDelivery delivery,
            string duration = null, string lockMove = null)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_4C2_PLAIN",
                WuhunId = "W01",
                Name = "纯地图传送",
                School = "强攻",
                Targeting = SkillTargeting.Self,
                Delivery = delivery,
            };
            def.DeliveryParams[SkillDisplacementRules.DestinationModeKey] = destination;
            if (duration != null) def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey] = duration;
            if (lockMove != null) def.DeliveryParams[SkillDisplacementRules.PlainChannelLockMoveKey] = lockMove;
            return def;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
