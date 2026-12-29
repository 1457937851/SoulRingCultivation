using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A-1（联机表现 A · 缺陷1 残余）：
    ///   ① Core 纯规则 RemoteCastAttachedFxRules.Plan（复用四条既有门控单源，空/脏输入 fail-closed）；
    ///   ② 载荷第 33 段 vfxPreset（编解码 / 消毒 / 白名单 / 旧 32 段兼容）；
    ///   ③ flags 新位 TrueBodyMonsterCast（bit6）与 ZoneUnbounded（bit5）位号/掩码语义；
    ///   ④ 宿主源码锁：附加演出顺序与 soulId 来源（禁 payload.WuhunId）、A-2 真身怪物技补发 Ex。
    /// 全部纯 Core 或源码锁（xUnit 不引 Unity 程序集）。
    /// </summary>
    public sealed class RemoteCastAttachedFxRulesTests
    {
        private const RemoteAttachedFxKind Breath = RemoteAttachedFxKind.Breath;
        private const RemoteAttachedFxKind Charge = RemoteAttachedFxKind.EikthyrCharge;
        private const RemoteAttachedFxKind EikStomp = RemoteAttachedFxKind.EikthyrStomp;
        private const RemoteAttachedFxKind ElderStomp = RemoteAttachedFxKind.ElderStomp;
        private const RemoteAttachedFxKind Roar = RemoteAttachedFxKind.RoarRow;

        [Theory]
        [InlineData("S04", "S04_A01a", "cone", false, false, true)]
        [InlineData("S04", "S04_A01a", "CONE", false, false, true)]
        [InlineData("S04", "S04_A04a", "cone", true, false, true)]
        [InlineData("S04", "S04_A01a", "nova", false, false, false)]
        [InlineData("S04", "S04_A01a", "", false, false, false)]
        [InlineData("S05", "S04_A01a", "cone", false, false, false)]
        [InlineData("S02", "S04_A01a", "cone", false, false, false)]
        public void Plan_Breath_MatchesDragonBreathRules(string soul, string skill, string preset,
            bool trueBodyActive, bool monsterCast, bool expectBreath)
        {
            RemoteAttachedFxKind plan = RemoteCastAttachedFxRules.Plan(soul, skill, preset, trueBodyActive, monsterCast);
            Assert.Equal(expectBreath, RemoteCastAttachedFxRules.Has(plan, Breath));
        }

        [Theory]
        [InlineData("S01", "S01_A02a", true, true)]
        [InlineData("S01", "S01_A09a", true, true)]
        [InlineData("S01", "S01_A02a", false, false)]
        [InlineData("S01", "S01_A09a", false, false)]
        [InlineData("S05", "S01_A02a", true, false)]
        [InlineData("S04", "S01_A09a", true, false)]
        public void Plan_Eikthyr_RequiresSoulSkillAndMonsterCastMarker(string soul, string skill,
            bool monsterCast, bool expect)
        {
            RemoteAttachedFxKind plan = RemoteCastAttachedFxRules.Plan(soul, skill, "nova", true, monsterCast);
            bool hasCharge = RemoteCastAttachedFxRules.Has(plan, Charge);
            bool hasStomp = RemoteCastAttachedFxRules.Has(plan, EikStomp);
            Assert.Equal(expect, hasCharge || hasStomp);
            if (expect)
            {
                Assert.Equal(skill == EikthyrFxRules.ChargeSkillId, hasCharge);
                Assert.Equal(skill == EikthyrFxRules.StompSkillId, hasStomp);
            }
        }

        [Theory]
        [InlineData("S02", "S02_A06a", true, true)]
        [InlineData("S02", "S02_A06a", false, false)]
        [InlineData("S01", "S02_A06a", true, false)]
        [InlineData("S02", "S02_A07a", true, false)]
        public void Plan_ElderStomp_RequiresSoulSkillAndTrueBodyActive(string soul, string skill,
            bool trueBodyActive, bool expect)
        {
            RemoteAttachedFxKind plan = RemoteCastAttachedFxRules.Plan(soul, skill, "zone", trueBodyActive, false);
            Assert.Equal(expect, RemoteCastAttachedFxRules.Has(plan, ElderStomp));
        }

        [Theory]
        [InlineData("S05", "S05_A08a", true, true)]
        [InlineData("S05", "S05_A08a", false, false)]
        [InlineData("S02", "S02_A02a", true, true)]
        [InlineData("S02", "S02_A07a", true, false)]
        [InlineData("S04", "S05_A08a", true, false)]
        public void Plan_RoarRow_RequiresSoulSkillAndTrueBodyActive(string soul, string skill,
            bool trueBodyActive, bool expect)
        {
            RemoteAttachedFxKind plan = RemoteCastAttachedFxRules.Plan(soul, skill, "zone", trueBodyActive, false);
            Assert.Equal(expect, RemoteCastAttachedFxRules.Has(plan, Roar));
        }

        [Fact]
        public void Plan_EmptyOrDirtyInputs_AlwaysNone()
        {
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("", "S04_A01a", "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("   ", "S04_A01a", "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan(null, "S04_A01a", "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("S04", "", "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("S04", "  ", "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("S04", null, "cone", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("S04", "S04_A01a", "", true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("S04", "S04_A01a", null, true, true));
            Assert.Equal(RemoteAttachedFxKind.None, RemoteCastAttachedFxRules.Plan("Sxx", "Xxx_A01a", "", false, false));
        }

        [Fact]
        public void Has_ChecksRequestedBitsOnly()
        {
            RemoteAttachedFxKind plan = Breath | Roar;
            Assert.True(RemoteCastAttachedFxRules.Has(plan, Breath));
            Assert.True(RemoteCastAttachedFxRules.Has(plan, Roar));
            Assert.False(RemoteCastAttachedFxRules.Has(plan, Charge));
            Assert.False(RemoteCastAttachedFxRules.Has(plan, ElderStomp));
            Assert.False(RemoteCastAttachedFxRules.Has(plan, RemoteAttachedFxKind.None));
            Assert.False(RemoteCastAttachedFxRules.Has(RemoteAttachedFxKind.None, Breath));
        }

        [Fact]
        public void Plan_BreathAndRoar_CanCoexistOnSameCast()
        {
            // S04 吐息（cone）+ 同次包内其它条件不互斥（组合位可多项）；同时验证 Has 只判位
            RemoteAttachedFxKind plan = RemoteCastAttachedFxRules.Plan("S04", "S04_A01a", "cone", false, false);
            Assert.True(RemoteCastAttachedFxRules.Has(plan, Breath));
            Assert.False(RemoteCastAttachedFxRules.Has(plan, Roar));
        }

        // ============================================================================================
        // vfxPreset 第 33 段（A-1 编解码 / 消毒）
        // ============================================================================================

        [Fact]
        public void SerializeCast_Writes34Fields_AndPresetRoundTripsLowercase()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Impact = new DdVec3(1f, 2f, 3f),
                YawDeg = 0f,
                Radius = 4f,
                Angle = 80f,
                Length = 8f,
                VfxPreset = "Cone",
            };
            string wire = SkillCastVisualExCodec.SerializeCast("S04_A01a", false, 1, 1, p);
            // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（追加第 34 段 Element）
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            Assert.Equal(34, wire.Split('\t').Length);

            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.Equal("cone", packet.Range.VfxPreset);
        }

        [Theory]
        [InlineData("cone", "cone")]
        [InlineData("  Cone  ", "cone")]
        [InlineData("co\tne", "cone")]
        [InlineData("cone\t", "cone")]
        [InlineData("SUPPORT", "support")]
        [InlineData("unknown_preset_xyz", "")]
        [InlineData("cone\nzone", "")] // 控制字符剥除后拼接成 conezone，不在白名单 ⇒ 空
        [InlineData("\t\t", "")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void NormalizeVfxPreset_StripsControlTrimsLowerAndWhitelists(string raw, string expected)
        {
            Assert.Equal(expected, SkillCastRangeRules.NormalizeVfxPreset(raw));
        }

        [Fact]
        public void NormalizeVfxPreset_TooLongOrSeparatorInjection_CleansToEmptyOrSafeWord()
        {
            Assert.Equal("", SkillCastRangeRules.NormalizeVfxPreset(new string('a', 40)));
            // 含分隔符的脏值绝不能写出额外段
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Impact = new DdVec3(0f, 0f, 0f),
                Radius = 4f,
                Angle = 80f,
                Length = 8f,
                VfxPreset = "bad\tpreset",
            };
            string wire = SkillCastVisualExCodec.SerializeCast("X", false, 1, 1, p);
            Assert.Equal(34, wire.Split('\t').Length);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.Equal("", packet.Range.VfxPreset);
        }

        [Fact]
        public void Legacy32FieldWire_DefaultsVfxPresetEmpty_WithoutReject()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Impact = new DdVec3(1f, 2f, 3f),
                Radius = 4f,
                Angle = 80f,
                Length = 8f,
                VfxPreset = "cone",
            };
            string full = SkillCastVisualExCodec.SerializeCast("S04_A01a", false, 1, 1, p);
            string[] parts = full.Split('\t');
            // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（本用例的旧 32 段兼容断言不变）
            Assert.Equal(34, parts.Length);
            string legacy32 = string.Join("\t", parts, 0, 32);
            Assert.Equal(32, legacy32.Split('\t').Length);

            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(legacy32, out packet, out error), error);
            Assert.Equal("", packet.Range.VfxPreset);
            Assert.True(packet.Range.HasCastGeometry);
        }

        // ============================================================================================
        // flags 新位：TrueBodyMonsterCast（bit6）
        // ============================================================================================

        [Fact]
        public void TrueBodyMonsterCast_RoundTrips_AndClearedWithoutCastGeometry()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.TrueBodyMonsterCast,
                Impact = new DdVec3(1f, 2f, 3f),
                Radius = 4f,
                Angle = 80f,
                Length = 8f,
            };
            string wire = SkillCastVisualExCodec.SerializeCast("S01_A02a", true, 0, 1, p);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.True(packet.Range.TrueBodyMonsterCast);
            Assert.True(packet.Range.HasCastGeometry);

            // 无 CastGeometry ⇒ Sanitize 清 TrueBodyMonsterCast 位
            var bad = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.TrueBodyMonsterCast,
                Impact = new DdVec3(1f, 2f, 3f),
            };
            SkillCastRangeRules.Sanitize(bad);
            Assert.False(bad.TrueBodyMonsterCast);
            Assert.False(bad.HasCastGeometry);

            // 仅新位、旧 5 位掩码（0..4）模拟旧端 ⇒ 新位被掩掉
            int oldMask = (int)(SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
                SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger | SkillCastRangeFlags.HasZone);
            Assert.Equal(0, (int)SkillCastRangeFlags.TrueBodyMonsterCast & oldMask);
        }

        [Fact]
        public void Legacy32FieldWire_HasNoNewFlagBits()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.TrueBodyMonsterCast |
                        SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                Impact = new DdVec3(1f, 2f, 3f),
                Radius = 4f,
                Angle = 80f,
                Length = 8f,
                ZoneId = 9, ZoneDuration = 0f, ZoneCenter = new DdVec3(0f, 0f, 0f), ZoneRadius = 5f,
            };
            string[] parts = SkillCastVisualExCodec.SerializeCast("X", false, 1, 1, p).Split('\t');
            // 模拟旧端只留旧 5 位（flags 段索引 6）
            int flags = int.Parse(parts[6], System.Globalization.CultureInfo.InvariantCulture);
            int oldMask = (int)(SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
                SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger | SkillCastRangeFlags.HasZone);
            parts[6] = (flags & oldMask).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string legacy32 = string.Join("\t", parts, 0, 32);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(legacy32, out packet, out error), error);
            Assert.False(packet.Range.TrueBodyMonsterCast);
            Assert.False(packet.Range.HasZoneUnbounded);
            Assert.False(packet.Range.HasZone);   // duration=0 且无 ZoneUnbounded ⇒ 旧 Sanitize 清掉（fail-closed）
        }
    }

    /// <summary>A-1/A-2 宿主接线源码锁（零 Unity 资产，只读源码文本）。</summary>
    public sealed class RemoteCastAttachedFxSourceLockTests
    {
        [Fact]
        public void SourceLock_PlayRemoteCastVisual_PlaysAttachedFxBeforePreset_UsingZdoSoulId()
        {
            string coop = SourceLockKit.StripComments(Read("src", "CoopSyncManager.cs"));
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            Assert.NotEmpty(play);

            // 预设优先吃载荷 33 段，空回落 spec.VfxPreset
            Assert.Contains("string preset = range != null && !string.IsNullOrEmpty(range.VfxPreset) ? range.VfxPreset : spec.VfxPreset;", play);
            // 施法者 soulId 取 ZDO 视觉镜像（禁 payload.WuhunId 喂附加演出门控）
            Assert.Contains("ReadVisualZdo(caster).SoulId", play);
            Assert.Contains("RemoteCastAttachedFxRules.Plan(casterSoulId, spec.SkillId, preset,", play);
            Assert.DoesNotContain("Plan(wid", play);
            Assert.DoesNotContain("Plan(range.WuhunId", play);

            // 四个原版附加演出接线
            Assert.Contains("DdDragonBreathFx.Play(caster, forward);", play);
            Assert.Contains("DdEikthyrFx.Play(EikthyrFxKind.ChargeShockwave, impact, forward);", play);
            Assert.Contains("DdEikthyrFx.Play(EikthyrFxKind.Stomp, impact, forward);", play);
            Assert.Contains("DdElderSkillFx.PlayStomp(caster);", play);
            Assert.Contains("BossRoarRuntime.PlaySkillRow(caster, casterSoulId, spec.SkillId, trueBodyActive);", play);
            // trueBodyActive 来自 spec.TrueBodyActive，monsterCast 来自 range.TrueBodyMonsterCast
            Assert.Contains("bool trueBodyActive = spec.TrueBodyActive;", play);
            Assert.Contains("bool monsterCast = range != null && range.TrueBodyMonsterCast;", play);

            // 传入 SpawnPresetVfx 的是 preset 变量；S21 两可选参仍在
            Assert.Contains("SoulSkillFx.SpawnPresetVfx(caster, preset, color, spec.VfxScale,", play);
            Assert.Contains("spec.Targeting, presentationKey);", play);
            Assert.DoesNotContain("SpawnPresetVfx(caster, spec.VfxPreset", play);

            // 顺序：附加演出全部在 SpawnPresetVfx 之前；余留圈/领域仍在 SpawnPresetVfx 之后
            int breathAt = play.IndexOf("DdDragonBreathFx.Play(caster, forward);", StringComparison.Ordinal);
            int chargeAt = play.IndexOf("DdEikthyrFx.Play(EikthyrFxKind.ChargeShockwave, impact, forward);", StringComparison.Ordinal);
            int eikStompAt = play.IndexOf("DdEikthyrFx.Play(EikthyrFxKind.Stomp, impact, forward);", StringComparison.Ordinal);
            int elderAt = play.IndexOf("DdElderSkillFx.PlayStomp(caster);", StringComparison.Ordinal);
            int roarAt = play.IndexOf("BossRoarRuntime.PlaySkillRow(caster, casterSoulId, spec.SkillId, trueBodyActive);", StringComparison.Ordinal);
            int presetAt = play.IndexOf("SoulSkillFx.SpawnPresetVfx(caster, preset,", StringComparison.Ordinal);
            int zoneAt = play.IndexOf("RemoteCastAreaRuntime.RegisterRemoteZone(", StringComparison.Ordinal);
            Assert.True(breathAt > 0 && chargeAt > breathAt && eikStompAt > chargeAt && elderAt > eikStompAt &&
                        roarAt > elderAt && presetAt > roarAt, "附加演出必须按本地顺序在 SpawnPresetVfx 之前");
            // [规格同步 · 尘拍板去掉旧线框余留] 远端不再调 DdRangeLingerVfx.SpawnRemote；领域仍在主预设之后
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", play);
            Assert.True(zoneAt > presetAt, "领域仍在主预设之后");
        }

        [Fact]
        public void SourceLock_BuilderFillsVfxPresetFromSingleSource()
        {
            string builder = SourceLockKit.StripComments(Read("src", "RemoteCastPayloadBuilder.cs"));
            string build = SourceLockKit.ExtractMethodBody(builder, "public static SkillCastRangePayload BuildRangePayload(Player player, string skillId)");
            Assert.Contains("payload.VfxPreset = SoulSkillFx.ResolvePresetName(ctx);", build);
        }

        [Fact]
        public void SourceLock_CoreSpecCarriesTrueBodyActive()
        {
            string core = SourceLockKit.StripComments(Read("src", "Core", "SkillCoopSyncRules.cs"));
            Assert.Contains("public bool TrueBodyActive;", core);
            string build = SourceLockKit.ExtractMethodBody(core, "public static RemoteCastVisualSpec Build(");
            Assert.Contains("TrueBodyActive = trueBodyActive,", build);
        }

        [Fact]
        public void SourceLock_LocalPipelineUnchanged_NegativeLock()
        {
            // A-1 只从远端宿主调既有 internal 入口，本地 SoulSkillFx 演出链一字不动
            string fx = StripComments(Read("src", "SoulSkillFx.cs"));
            Assert.Contains("if (DragonBreathFxRules.ShouldPlayBreath(casterSoulId, preset))", fx);
            Assert.Contains("DdDragonBreathFx.Play(ctx.Caster, ctx.Forward);", fx);
            Assert.Contains("DdEikthyrFx.PlayForSkill(casterSoulId, sid, impactPos, ctx.Forward);", fx);
            Assert.Contains("DdElderSkillFx.PlayStomp(ctx.Caster);", fx);
            Assert.Contains("BossRoarRuntime.PlaySkillRow(ctx.Caster, casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul));", fx);
            // 远端不调 PlayForSkill（它内部读本机静态标记 TrueBodyInput.IsMonsterSkillCastActive——远端恒 false）
            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            Assert.DoesNotContain("PlayForSkill", play);
            Assert.DoesNotContain("IsMonsterSkillCastActive", play);
        }

        [Fact]
        public void SourceLock_AttachedFxRules_NoCatch_NoUnity()
        {
            string rules = Read("src", "Core", "RemoteCastAttachedFxRules.cs");
            Assert.DoesNotContain("catch", SourceLockKit.StripComments(rules));
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.Contains("DragonBreathFxRules.ShouldPlayBreath(", rules);
            Assert.Contains("EikthyrFxRules.ResolveFxKind(", rules);
            Assert.Contains("ElderSkillFxRules.ShouldPlayStomp(", rules);
            Assert.Contains("BossRoarRules.RoarSfxFor(", rules);
        }

        // ============================================================================================
        // A-2：真身怪物技 CSV 路径补发 Ex 包
        // ============================================================================================

        [Fact]
        public void SourceLock_A2_CastMonsterAttack_UsesOutCtxExecuteAndSendsExBySkillId()
        {
            string input = SourceLockKit.StripComments(Read("src", "TrueBodyInput.cs"));
            string atk = SourceLockKit.ExtractMethodBody(input, "private static bool CastMonsterAttack(");
            Assert.NotEmpty(atk);

            Assert.Contains("executed = SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx);", atk);
            Assert.Contains("SkillSystem.LastCastContext = castCtx;", atk);
            Assert.Contains("CoopSyncManager.SendSkillCastVisualExBySkillId(player, binding.Value.SkillId, plan.Slot, soul, true);", atk);
            Assert.Contains("SkillSystem.LastCastContext = null;", atk);
            // 旧路（浮环+动作）仍在、且之后才补 Ex
            Assert.Contains("CoopSyncManager.SendTrueBodyCastVisual(player, key);", atk);
            int trueBodySendAt = atk.IndexOf("CoopSyncManager.SendTrueBodyCastVisual(player, key);", StringComparison.Ordinal);
            int exSendAt = atk.IndexOf("CoopSyncManager.SendSkillCastVisualExBySkillId(", StringComparison.Ordinal);
            Assert.True(trueBodySendAt > 0 && exSendAt > trueBodySendAt);

            // 发送点仍在 if (executed) 成功块内（Execute 失败不发）
            int fallbackAt = atk.IndexOf("TrueFormCastAnimRules.FallbackSecondsForAction", StringComparison.Ordinal);
            int blockOpen = atk.LastIndexOf('{', fallbackAt);
            Assert.True(blockOpen > 0);
            Assert.True(SourceLockKit.IsInsideBracedBlock(atk, blockOpen, exSendAt), "Ex 补发必须在 if (executed) 块内");

            // 标记复位仍在 finally；机制位不涉及该标记（原锁同口径）
            int finallyAt = atk.IndexOf("finally", StringComparison.Ordinal);
            int resetAt = atk.IndexOf("s_monsterSkillCastActive = false;", StringComparison.Ordinal);
            Assert.True(finallyAt >= 0 && resetAt > finallyAt);
            string mechanic = SourceLockKit.ExtractMethodBody(input, "private static bool CastMonsterMechanic(");
            Assert.DoesNotContain("SendSkillCastVisualExBySkillId", mechanic);
        }

        [Fact]
        public void SourceLock_A2_SendBySkillId_ReusesExRpcAndCodec_NoNewRpcOrCatch()
        {
            string coop = SourceLockKit.StripComments(Read("src", "CoopSyncManager.cs"));
            string send = SourceLockKit.ExtractMethodBody(coop, "public static void SendSkillCastVisualExBySkillId(");
            Assert.NotEmpty(send);

            Assert.Contains("RemoteCastPayloadBuilder.BuildRangePayload(player, skillId)", send);
            Assert.Contains("range.Flags |= SkillCastRangeFlags.TrueBodyMonsterCast;", send);
            Assert.Contains("SkillCastVisualExCodec.SerializeCast(skillId, trueBody, slot, slot, range)", send);
            Assert.Contains("SkillCastVisualPayload.Serialize(skillId, trueBody, slot, slot)", send);
            Assert.Contains("SkillSystem.LastCastContext = null;", send);
            Assert.Contains("RpcSkillCastVisualEx", send);
            Assert.Contains("SkillTrueBodyState.IsActive(soul)", send);
            // 零新 RPC / 零新增 catch
            Assert.DoesNotContain("Register<", send);
            Assert.DoesNotContain("catch", send);
            // 普通路仍在
            Assert.Contains("private static void SendSkillCastVisualEx(Player player, int order, int slot)", coop);
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcSkillCastVisualEx, RPC_SkillCastVisualEx)"));
        }

        [Fact]
        public void SourceLock_PlayRemoteCastVisual_SkipsPresetFlashForZoneAndTrap_KeepsChannel()
        {
            // 远端同口径：领域/陷阱（ZoneKind 0/1）已有常驻边界，跳过 SpawnPresetVfx 即闪；引导（2）仍保留。
            string coop = SourceLockKit.StripComments(Read("src", "CoopSyncManager.cs"));
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            string compact = System.Text.RegularExpressions.Regex.Replace(play, @"\s+", " ");
            Assert.Contains("bool skipPresetFlash = range != null && range.HasZone && range.ZoneKind != SkillCastRangeRules.ZoneKindChannel;", compact);
            Assert.Contains("if (!string.IsNullOrEmpty(preset) && !skipPresetFlash)", compact);
            int gateAt = play.IndexOf("if (!string.IsNullOrEmpty(preset) && !skipPresetFlash)", StringComparison.Ordinal);
            int presetAt = play.IndexOf("SoulSkillFx.SpawnPresetVfx(caster, preset", StringComparison.Ordinal);
            Assert.True(gateAt >= 0 && presetAt > gateAt, "SpawnPresetVfx 必须在领域/陷阱跳过门控之内");
            Assert.True(SourceLockKit.IsInsideBracedBlock(play, gateAt, presetAt), "SpawnPresetVfx 必须在门控块内");
            // 常驻领域边界仍照常登记（不因跳过预设闪而丢常驻法阵）
            Assert.Contains("RemoteCastAreaRuntime.RegisterRemoteZone(", play);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string Read(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
