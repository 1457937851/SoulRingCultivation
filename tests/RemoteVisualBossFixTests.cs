using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身联机视觉补充批测试（deepseek-flash 施工）：
    /// ① S07 槽1 陨石雨远端可见（DdSkillFxEvent kind 7 BossMeteorStrike，8 段，零新 RPC）；
    /// ② 左键轮播·近战/范围招命中火花远端同步（Character.Damage Postfix + Fire 结算窗口标记）。
    /// </summary>
    public sealed class RemoteVisualBossFixTests
    {
        private const string CodecFile = "src/Core/SkillFxEventCodec.cs";
        private const string BossRulesFile = "src/Core/BossMeteorStrikeFxRules.cs";
        private const string HitRulesFile = "src/Core/TemplateAttackHitFxRules.cs";
        private const string FxRuntimeFile = "src/RemoteCastFxRuntime.cs";
        private const string BossMeteorRuntimeFile = "src/RemoteCastBossMeteorRuntime.cs";
        private const string HitFxFile = "src/TemplateAttackHitFx.cs";
        private const string BossHostFile = "src/BossMechanicRuntime.cs";
        private const string BeastRuntimeFile = "src/BeastAttackRuntime.cs";
        private const string CombatPatchesFile = "src/CombatPatches.cs";
        private const string CoopFile = "src/CoopSyncManager.cs";

        // ==========================================================================================
        // ① Core 纯测 · kind 7 BossMeteorStrike 编解码
        // ==========================================================================================

        [Fact]
        public void Codec_Kind7_RoundTrip_AllEightFields()
        {
            var m = new SkillFxBossMeteorStrike
            {
                SkillId = "S07_obstacle",
                Target = new DdVec3(-12.5f, 3.25f, -8.125f),
                FallSeconds = 0.7f,
                DelaySeconds = 0.6f,
                Rgb = 0xFF8000,
            };
            string wire = SkillFxEventCodec.SerializeBossMeteorStrike(m);
            string[] parts = wire.Split('\t');
            Assert.Equal(SkillFxEventCodec.FieldCountBossMeteorStrike, parts.Length);
            Assert.Equal(8, parts.Length);
            Assert.Equal("ddsfxevt1", parts[0]);

            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike, wire, out packet, out error), error);
            Assert.Equal(SkillFxEventKind.BossMeteorStrike, packet.Kind);
            Assert.Null(packet.Volley);
            Assert.Null(packet.ChainHop);
            Assert.Null(packet.EventFx);
            Assert.Null(packet.DashTrail);
            Assert.Null(packet.MeteorDescent);
            SkillFxBossMeteorStrike r = packet.BossMeteorStrike;
            Assert.NotNull(r);
            Assert.Equal("S07_obstacle", r.SkillId);
            Assert.Equal(-12.5f, r.Target.X);
            Assert.Equal(3.25f, r.Target.Y);
            Assert.Equal(-8.125f, r.Target.Z);
            Assert.Equal(0.7f, r.FallSeconds);
            Assert.Equal(0.6f, r.DelaySeconds);
            Assert.Equal(0xFF8000, r.Rgb);

            // skillId 控制符剔除 + 截断 ≤64
            var dirty = new SkillFxBossMeteorStrike { SkillId = "S07\t_ob" + (char)1 + new string('z', 100) };
            SkillFxEventPacket p2;
            string err2;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike,
                SkillFxEventCodec.SerializeBossMeteorStrike(dirty), out p2, out err2), err2);
            Assert.Equal(SkillFxEventLimits.MaxTokenLength, p2.BossMeteorStrike.SkillId.Length);
            Assert.StartsWith("S07_ob", p2.BossMeteorStrike.SkillId);
        }

        [Fact]
        public void Codec_Kind7_Clamps_And_FailClosed()
        {
            // fallSeconds 钳到 [0.3, 2]
            string[] fields = BossMeteorFields();
            fields[5] = "0";
            Assert.Equal(SkillFxEventLimits.MinMeteorStrikeFallSeconds, ParseBossMeteor(fields).FallSeconds);
            fields[5] = "-999";
            Assert.Equal(SkillFxEventLimits.MinMeteorStrikeFallSeconds, ParseBossMeteor(fields).FallSeconds);
            fields[5] = "999";
            Assert.Equal(SkillFxEventLimits.MaxMeteorStrikeFallSeconds, ParseBossMeteor(fields).FallSeconds);
            fields[5] = "NaN";
            ParseBossMeteorFail(fields);
            fields = BossMeteorFields();
            fields[5] = "Infinity";
            ParseBossMeteorFail(fields);

            // delaySeconds 钳到 [0, 2]；非有限回落 0
            fields = BossMeteorFields();
            fields[6] = "-5";
            Assert.Equal(0f, ParseBossMeteor(fields).DelaySeconds);
            fields[6] = "999";
            Assert.Equal(SkillFxEventLimits.MaxMeteorStrikeDelaySeconds, ParseBossMeteor(fields).DelaySeconds);
            fields[6] = "NaN";
            Assert.Equal(0f, ParseBossMeteor(fields).DelaySeconds);

            // 落点坐标非有限 ⇒ 整包丢；超上限 ⇒ 钳到 ±MaxCoordsAbs
            string[] bad = BossMeteorFields();
            bad[2] = "NaN";
            ParseBossMeteorFail(bad);
            bad = BossMeteorFields();
            bad[4] = "Infinity";
            ParseBossMeteorFail(bad);
            string[] far = BossMeteorFields();
            far[3] = "1e9";
            far[4] = "-1e9";
            SkillFxBossMeteorStrike farResult = ParseBossMeteor(far);
            Assert.Equal(SkillFxEventLimits.MaxCoordsAbs, farResult.Target.Y);
            Assert.Equal(-SkillFxEventLimits.MaxCoordsAbs, farResult.Target.Z);

            // 段数少 1 / 多 1 / 头错 / 空串 / null / 数字不合法
            string[] baseFields = BossMeteorFields();
            Assert.Equal(8, baseFields.Length);
            var less = new string[7];
            Array.Copy(baseFields, less, 7);
            ParseBossMeteorFail(less);
            var more = new string[9];
            Array.Copy(baseFields, more, 8);
            more[8] = "0";
            ParseBossMeteorFail(more);
            var badHeader = (string[])baseFields.Clone();
            badHeader[0] = "ddcastvis1";
            ParseBossMeteorFail(badHeader);
            SkillFxEventPacket p;
            string err;
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike, "", out p, out err));
            Assert.NotNull(err);
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike, null, out p, out err));
            Assert.NotNull(err);
            string[] badNum = BossMeteorFields();
            badNum[7] = "abc";
            ParseBossMeteorFail(badNum);
        }

        [Fact]
        public void Codec_Kind7_SerializeClamps_ToParseableClosedSet()
        {
            var m = new SkillFxBossMeteorStrike
            {
                FallSeconds = 999f,
                DelaySeconds = 999f,
                Target = new DdVec3(float.NaN, 1f, float.PositiveInfinity),
                Rgb = 0x123456 | unchecked((int)0xFF000000),
            };
            string wire = SkillFxEventCodec.SerializeBossMeteorStrike(m);
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike, wire, out packet, out error), error);
            Assert.Equal(SkillFxEventLimits.MaxMeteorStrikeFallSeconds, packet.BossMeteorStrike.FallSeconds);
            Assert.Equal(SkillFxEventLimits.MaxMeteorStrikeDelaySeconds, packet.BossMeteorStrike.DelaySeconds);
            Assert.Equal(0f, packet.BossMeteorStrike.Target.X);
            Assert.Equal(1f, packet.BossMeteorStrike.Target.Y);
            Assert.Equal(0f, packet.BossMeteorStrike.Target.Z);
            Assert.Equal(0x123456, packet.BossMeteorStrike.Rgb);

            var neg = new SkillFxBossMeteorStrike { FallSeconds = -5f, DelaySeconds = -5f };
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike,
                SkillFxEventCodec.SerializeBossMeteorStrike(neg), out packet, out error), error);
            Assert.Equal(SkillFxEventLimits.MinMeteorStrikeFallSeconds, packet.BossMeteorStrike.FallSeconds);
            Assert.Equal(0f, packet.BossMeteorStrike.DelaySeconds);

            // null 记录也能序列化并解析（写前兜底，不抛）
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike,
                SkillFxEventCodec.SerializeBossMeteorStrike(null), out packet, out error), error);
            Assert.NotNull(packet.BossMeteorStrike);
            Assert.Equal(0.7f, packet.BossMeteorStrike.FallSeconds);
        }

        [Fact]
        public void Codec_Kind7_ClosedSet_DoesNotDisturbExistingKindsAndFxKinds()
        {
            Assert.True(SkillFxEventKind.IsKnown(SkillFxEventKind.BossMeteorStrike));
            Assert.Equal(7, SkillFxEventKind.BossMeteorStrike);
            Assert.False(SkillFxEventKind.IsKnown(6));
            Assert.False(SkillFxEventKind.IsKnown(8));
            Assert.Equal(0, SkillFxEventCodec.FieldCountOf(6));
            Assert.Equal(8, SkillFxEventCodec.FieldCountOf(7));
            Assert.Equal(8, SkillFxEventCodec.FieldCountBossMeteorStrike);
            // fxKind 闭集未被本批改动（仍 1..12；13 无配方）
            Assert.Equal(1, SkillFxEventFxKind.Min);
            Assert.Equal(12, SkillFxEventFxKind.Max);
            Assert.Null(SkillFxEventRules.RecipeOf(13));
            Assert.Equal(2, SkillFxEventFxKind.FxHitSparks);
            Assert.Equal(SkillFxEventFxKind.FxHitSparks, TemplateAttackHitFxRules.SparkFxKind);
        }

        // ==========================================================================================
        // ② Core 纯测 · 陨石雨远端重建规则 + 命中火花判据
        // ==========================================================================================

        [Fact]
        public void BossMeteorStrikeFxRules_ConstantsAndMath_MatchLocalLiterals()
        {
            Assert.Equal(0.22f, BossMeteorStrikeFxRules.TelegraphYOffsetMeters);
            Assert.Equal(1.2f, BossMeteorStrikeFxRules.TelegraphScaleX);
            Assert.Equal(0.4f, BossMeteorStrikeFxRules.TelegraphScaleY);
            Assert.Equal(1.2f, BossMeteorStrikeFxRules.TelegraphScaleZ);
            Assert.Equal(1.8f, BossMeteorStrikeFxRules.TelegraphRingRadiusMeters);
            Assert.Equal(0.35f, BossMeteorStrikeFxRules.TelegraphRingExtraSeconds);
            Assert.Equal(2.6f, BossMeteorStrikeFxRules.ImpactRingRadiusMeters);
            Assert.Equal(0.45f, BossMeteorStrikeFxRules.ImpactRingDurationSeconds);
            Assert.Equal(0.4f, BossMeteorStrikeFxRules.ImpactVfxYOffsetMeters);
            Assert.Equal(0.7f, BossMeteorStrikeFxRules.ImpactSparksYOffsetMeters);
            Assert.Equal(0.15f, BossMeteorStrikeFxRules.RockLandingOffsetMeters);
            Assert.Equal(240f, BossMeteorStrikeFxRules.RockSpinDegPerSec);
            Assert.Equal(0.05f, BossMeteorStrikeFxRules.MinFallDurationSeconds);
            Assert.Equal(BossMechanicRules.DefaultMeteorFall, BossMeteorStrikeFxRules.DefaultFallSeconds);

            // RockFallParam = (elapsed - delay) / max(0.05, fall)
            Assert.Equal(0f, BossMeteorStrikeFxRules.RockFallParam(0f, 0f, 0.7f), 4);
            Assert.Equal(1f, BossMeteorStrikeFxRules.RockFallParam(0.7f, 0f, 0.7f), 4);
            Assert.Equal(0f, BossMeteorStrikeFxRules.RockFallParam(0.2f, 0.2f, 0.7f), 4);
            Assert.Equal(1f, BossMeteorStrikeFxRules.RockFallParam(0.9f, 0.2f, 0.7f), 4);
            Assert.Equal(0.5f, BossMeteorStrikeFxRules.RockFallParam(0.35f, 0f, 0.7f), 4);
            // fall ≤ 0 / 非有限：denom 下限 0.05（非有限 fall 回落默认 0.7）
            Assert.Equal(1f, BossMeteorStrikeFxRules.RockFallParam(0.05f, 0f, 0f), 4);
            Assert.Equal(1f, BossMeteorStrikeFxRules.RockFallParam(0.7f, 0f, float.NaN), 4);
            // 非有限 elapsed/delay 兜底
            Assert.Equal(0f, BossMeteorStrikeFxRules.RockFallParam(float.NaN, 0f, 0.7f), 4);
            Assert.Equal(1f / 0.7f, BossMeteorStrikeFxRules.RockFallParam(1f, float.NaN, 0.7f), 4);

            // RockHeightAboveTargetMeters = MeteorStartHeightMeters × (1 - t) + 0.15
            Assert.Equal(14.15f, BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(0f), 3);
            Assert.Equal(0.15f, BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(1f), 3);
            Assert.Equal(21.15f, BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(-0.5f), 3);
            Assert.Equal(14.15f, BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(float.NaN), 3);

            Assert.False(BossMeteorStrikeFxRules.ShouldLand(0.99f));
            Assert.True(BossMeteorStrikeFxRules.ShouldLand(1f));
            Assert.True(BossMeteorStrikeFxRules.ShouldLand(1.5f));
            Assert.False(BossMeteorStrikeFxRules.ShouldLand(float.NaN));

            // 漂移栓：本机 DdMeteorStrike 原有视觉字面量 / 尺寸仍在（改一边另一边必红）
            string boss = ReadStripped(BossHostFile);
            Assert.Contains("DdNovaRing.Spawn(target, _color, 1.8f, _profile.FallSeconds + 0.35f);", boss);
            Assert.Contains("DdNovaRing.Spawn(r.Target, _color, 2.6f, 0.45f);", boss);
            Assert.Contains("SkillSystem.SpawnVfx(\"fx_fader_meteor_hit\", r.Target + Vector3.up * 0.4f);", boss);
            Assert.Contains("SkillSystem.SpawnVfx(\"vfx_HitSparks\", r.Target + Vector3.up * 0.7f);", boss);
            Assert.Contains("float t = (now - r.StartAt) / Mathf.Max(0.05f, r.Duration);", boss);
            Assert.Contains("r.RockGo.transform.position = r.Target + Vector3.up * (BossMechanicRules.MeteorStartHeightMeters * (1f - t) + 0.15f);", boss);
            Assert.Contains("r.RockGo.transform.Rotate(Vector3.up, 240f * Time.deltaTime, Space.Self);", boss);
            Assert.Contains("marker.transform.position = target + Vector3.up * 0.22f;", boss);
            Assert.Contains("marker.transform.localScale = new Vector3(1.2f, 0.4f, 1.2f);", boss);
            Assert.Contains("body.transform.localScale = new Vector3(0.9f, 0.9f, 0.9f);", boss);
            Assert.Contains("glow.transform.localScale = new Vector3(1.08f, 1.08f, 1.08f);", boss);
            Assert.Contains("new Color(0.40f, 0.38f, 0.42f, 1f)", boss);
            Assert.Contains("new Color(1f, 0.55f, 0.25f, 0.9f)", boss);
            // 本机没有引用本批新增的 Core 数值（原有视觉一字不改）
            Assert.DoesNotContain("BossMeteorStrikeFxRules.", boss);
        }

        [Fact]
        public void TemplateAttackHitFxRules_EligibilityDedupeAndCap()
        {
            // 只认近战/范围（Horizontal=0 / Vertical=1 / Area=4）
            Assert.True(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.Horizontal));
            Assert.True(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.Vertical));
            Assert.True(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.Area));
            Assert.False(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.Projectile));
            Assert.False(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.None));
            Assert.False(MonsterAttackKind.IsMeleeOrAreaKind(MonsterAttackKind.TriggerProjectile));
            Assert.False(MonsterAttackKind.IsMeleeOrAreaKind(-1));
            Assert.False(MonsterAttackKind.IsMeleeOrAreaKind(99));
            Assert.True(TemplateAttackHitFxRules.IsEligibleAttackType(0));
            Assert.True(TemplateAttackHitFxRules.IsEligibleAttackType(1));
            Assert.False(TemplateAttackHitFxRules.IsEligibleAttackType(2));
            Assert.True(TemplateAttackHitFxRules.IsEligibleAttackType(4));

            Assert.Equal(3, TemplateAttackHitFxRules.MaxSparksPerSegment);
            Assert.Equal(0.5f, TemplateAttackHitFxRules.DedupeRadiusMeters);
            Assert.Equal(0.7f, TemplateAttackHitFxRules.FallbackHitYOffsetMeters);
            Assert.False(TemplateAttackHitFxRules.CanSendMore(-1));
            Assert.True(TemplateAttackHitFxRules.CanSendMore(0));
            Assert.True(TemplateAttackHitFxRules.CanSendMore(1));
            Assert.True(TemplateAttackHitFxRules.CanSendMore(2));
            Assert.False(TemplateAttackHitFxRules.CanSendMore(3));
            Assert.False(TemplateAttackHitFxRules.CanSendMore(99));

            var origin = new DdVec3(0f, 0f, 0f);
            Assert.True(TemplateAttackHitFxRules.IsDuplicate(origin, new DdVec3(0.2f, 0.2f, 0.2f)));
            Assert.False(TemplateAttackHitFxRules.IsDuplicate(origin, new DdVec3(0.5f, 0f, 0f)));
            Assert.False(TemplateAttackHitFxRules.IsDuplicate(origin, new DdVec3(1.0f, 0f, 0f)));
            Assert.True(TemplateAttackHitFxRules.IsDuplicate(new DdVec3(1f, 2f, 3f), new DdVec3(1.1f, 2.1f, 3.1f)));
        }

        // ==========================================================================================
        // ③ 源码锁 · kind 7 发送 / 接收 / 清场接线
        // ==========================================================================================

        [Fact]
        public void Lock_Kind7SendPoint_AfterLocalTelegraph_AndReceiveWired()
        {
            string boss = ReadStripped(BossHostFile);
            string spawnWave = SourceLockKit.ExtractMethodBody(boss, "private void SpawnWave(int waveIndex)");
            int localRing = spawnWave.IndexOf("DdNovaRing.Spawn(target, _color, 1.8f, _profile.FallSeconds + 0.35f);", StringComparison.Ordinal);
            int send = spawnWave.IndexOf("RemoteCastFxRuntime.SendBossMeteorStrike(", StringComparison.Ordinal);
            Assert.True(localRing > 0 && send > localRing, "kind 7 发送必须在本地预告环之后（同一循环内）");
            Assert.Contains("_profile.FallSeconds, i * BossMechanicRules.MeteorPerRockStaggerSeconds, _color);", spawnWave);
            Assert.Equal(1, CountOf(boss, "RemoteCastFxRuntime.SendBossMeteorStrike("));

            // 两个本机构建器开放给远端复用（单源），本地外观字面量未搬走
            Assert.Contains("internal static GameObject BuildTelegraphVisual(Vector3 target, Color color, Transform parent)", boss);
            Assert.Contains("return BuildTelegraphVisual(target, _color, transform);", boss);
            Assert.Contains("internal static GameObject BuildMeteorRock(Vector3 target)", boss);

            string fx = ReadStripped(FxRuntimeFile);
            Assert.Contains("public static void SendBossMeteorStrike(Player caster, string skillId, Vector3 target,", fx);
            Assert.Contains("SkillFxEventCodec.SerializeBossMeteorStrike(m)", fx);
            Assert.Contains("RemoteCastBossMeteorRuntime.Register(packet.BossMeteorStrike, caster);", fx);
            Assert.Equal(2, CountOf(fx, "Player.m_localPlayer"));
            int guard = fx.IndexOf("if (caster != null && caster == Player.m_localPlayer) return;", StringComparison.Ordinal);
            int dispatch = fx.IndexOf("RemoteCastBossMeteorRuntime.Register(packet.BossMeteorStrike, caster);", StringComparison.Ordinal);
            Assert.True(guard > 0 && dispatch > guard, "自收守卫必须在 kind 7 分派之前");

            string coop = ReadStripped(CoopFile);
            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            Assert.Contains("RemoteCastBossMeteorRuntime.ResetOnExitWorld();", reset);
            int meteor = reset.IndexOf("RemoteCastMeteorRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int bossMeteor = reset.IndexOf("RemoteCastBossMeteorRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            Assert.True(meteor > 0 && bossMeteor > meteor, "清场顺序必须排在陨石岩块清场之后");
            // 零新增 catch（改动前实测 52；新文件零 catch）
            Assert.Equal(52, CountOf(coop, "catch"));
        }

        // ==========================================================================================
        // ④ 源码锁 · 陨石雨远端运行时（同构 / 纯表现 / 自毁 / 清场）
        // ==========================================================================================

        [Fact]
        public void Lock_BossMeteorRuntime_ReusesLocalBuilders_PurePresentation_CleansUp()
        {
            string code = ReadStripped(BossMeteorRuntimeFile);
            Assert.True(code.Length > 200, "文件过短，疑似读错");
            Assert.Equal(0, CountOf(code, "catch"));

            // 与本机同构（复用本机两个构建器；预告环/落地三件与 Core 常量对齐）
            Assert.Contains("DdMeteorStrike.BuildTelegraphVisual(target, color, root.transform)", code);
            Assert.Contains("DdMeteorStrike.BuildMeteorRock(target)", code);
            Assert.Contains("DdNovaRing.Spawn(target, color, BossMeteorStrikeFxRules.TelegraphRingRadiusMeters,", code);
            Assert.Contains("m.FallSeconds + BossMeteorStrikeFxRules.TelegraphRingExtraSeconds);", code);
            Assert.Contains("SkillSystem.SpawnVfx(\"fx_fader_meteor_hit\",", code);
            Assert.Contains("SkillSystem.SpawnVfx(\"vfx_HitSparks\",", code);
            Assert.Contains("BossMeteorStrikeFxRules.ImpactVfxYOffsetMeters", code);
            Assert.Contains("BossMeteorStrikeFxRules.ImpactSparksYOffsetMeters", code);
            Assert.Contains("DdNovaRing.Spawn(_target, _color, BossMeteorStrikeFxRules.ImpactRingRadiusMeters,", code);
            Assert.Contains("BossMeteorStrikeFxRules.RockFallParam(elapsed, _delaySeconds, _fallSeconds)", code);
            Assert.Contains("BossMeteorStrikeFxRules.RockHeightAboveTargetMeters(t)", code);
            Assert.Contains("BossMeteorStrikeFxRules.RockSpinDegPerSec * Time.deltaTime", code);
            // 复用本机构建器 ⇒ 新文件不直接消费 GetGlowMaterial（RangeVfxTests 白名单无需变更）
            Assert.DoesNotContain("GetGlowMaterial(", code);

            // 自毁 / 清场 / 材质回收（子件自带 DdMeteorRockVisual / DdMeteorTelegraphVisual，随销毁释放）
            string host = SourceLockKit.ExtractBracedBlockAfter(code,
                "public sealed class DdRemoteBossMeteorRock : MonoBehaviour", "DdRemoteBossMeteorRock 类体");
            Assert.Contains("ZNetScene.instance == null", host);
            Assert.Contains("_caster != null && _caster.IsDead()", host);
            Assert.Contains("BossMeteorStrikeFxRules.ShouldLand(t)", host);
            Assert.Contains("PlayLanding();", host);
            Assert.Contains("Destroy(gameObject);", host);
            Assert.Contains("RemoteCastBossMeteorRuntime.Untrack(this);", host);
            Assert.Contains("Destroy(_telegraph)", host);
            Assert.Contains("Destroy(_rock)", host);
            Assert.Contains("public static void ResetOnExitWorld()", code);
            Assert.Contains("s_live.Clear();", code);
            Assert.Contains("Object.Destroy(host.gameObject)", code);

            // 纯表现负控：不结算 / 不碰 ZDO / 不发包 / 不读本机玩家或相机
            foreach (string forbidden in new[]
            {
                "SkillPayloadExecutor", "CombatDamageApplier", "SkillHitScope", "DamageAt",
                "HitData", ".Damage(", "ApplyDashPayloads", "zdo.Set", "ZNetView",
                "Physics.SphereCast", "Character.GetAllCharacters", "ZRoutedRpc",
                "RemoteCastFxRuntime.Send", "SendPacket", "ZDO",
                "Player.m_localPlayer", "Camera.main", "Input.mousePosition",
            })
            {
                Assert.DoesNotContain(forbidden, code);
            }
        }

        // ==========================================================================================
        // ⑤ 源码锁 · 近战/范围模板招命中火花（Fire 标记 + Character.Damage Postfix）
        // ==========================================================================================

        [Fact]
        public void Lock_HitSparkMarker_WrapsFireSettlement_OnlyMeleeOrArea()
        {
            string runtime = ReadStripped(BeastRuntimeFile);
            string fire = SourceLockKit.ExtractMethodBody(runtime, "private static void Fire(Player player, int index)");
            int begin = fire.IndexOf("TemplateAttackHitFx.Begin(player, (int)payload.m_attackType);", StringComparison.Ordinal);
            int strike = fire.IndexOf("payload.StartWithoutAnimation(player, body, vis, weapon, 0f);", StringComparison.Ordinal);
            int end = fire.IndexOf("TemplateAttackHitFx.End();", StringComparison.Ordinal);
            Assert.True(begin > 0, "Fire 缺少 TemplateAttackHitFx.Begin 窗口");
            Assert.True(strike > begin, "Begin 必须在 StartWithoutAnimation 之前");
            Assert.True(end > strike, "End 必须在 StartWithoutAnimation 之后");
            // 既有 B14 锁：本文件 try 仅 ApplyOurDamage 一处，Fire 不写 try/catch/finally
            Assert.DoesNotContain("try", fire);
            Assert.DoesNotContain("catch", fire);
            Assert.DoesNotContain("finally", fire);
            // 既有铁律不变：StartWithoutAnimation 全文件仍只有 1 处、伤害替换仍在它之前
            Assert.Equal(1, CountOf(runtime, ".StartWithoutAnimation("));
            int apply = runtime.IndexOf("ApplyOurDamage(weapon, soul, payload);", StringComparison.Ordinal);
            Assert.True(apply > 0 && apply < runtime.IndexOf(".StartWithoutAnimation(", StringComparison.Ordinal));
            // 投射物多发补发在窗口之后（不受标记影响）
            Assert.True(fire.IndexOf("if (burstPlan.SchedulesExtra)", StringComparison.Ordinal) > end);
        }

        [Fact]
        public void Lock_HitSparkPatch_And_Helper_ReadOnlyZeroCatch()
        {
            string patches = ReadStripped(CombatPatchesFile);
            string patchClass = SourceLockKit.ExtractBracedBlockAfter(patches,
                "public static class PatchCombatTemplateHitFx", "PatchCombatTemplateHitFx 类体");
            Assert.Contains("TemplateAttackHitFx.OnCharacterDamaged(__instance, hit);", patchClass);
            Assert.Contains("if (!__runOriginal || hit == null || __instance == null) return;", patchClass);
            Assert.DoesNotContain("catch", patchClass);
            // 特性真的挂在这个类上
            int at = patches.IndexOf("public static class PatchCombatTemplateHitFx", StringComparison.Ordinal);
            int attr = patches.LastIndexOf("[HarmonyPatch(typeof(Character), \"Damage\")]", at, StringComparison.Ordinal);
            Assert.True(attr > 0 && at - attr < 200, "PatchCombatTemplateHitFx 前面缺少 Character.Damage 特性");
            // 既有 empower 补丁的切片锁锚点仍在（同类只在它之后追加）
            Assert.True(patches.IndexOf("public static class PatchCombatEmpowerHit", StringComparison.Ordinal) < at);

            string helper = ReadStripped(HitFxFile);
            Assert.True(helper.Length > 200, "文件过短，疑似读错");
            Assert.Equal(0, CountOf(helper, "catch"));
            Assert.DoesNotContain("Player.m_localPlayer", helper);
            Assert.DoesNotContain(".Damage(", helper);
            Assert.Contains("TemplateAttackHitFxRules.IsEligibleAttackType(attackType)", helper);
            Assert.Contains("hit.GetAttacker()", helper);
            Assert.Contains("if (attacker == null || attacker != caster) return;", helper);
            Assert.Contains("if (victim == caster) return;", helper);
            Assert.Contains("if (SkillHitScope.IsActive) return;", helper);
            Assert.Contains("if (Time.frameCount != s_frame) return;", helper);
            Assert.Contains("TemplateAttackHitFxRules.CanSendMore(s_sent)", helper);
            Assert.Contains("Vector3 pos = hit.m_point;", helper);
            Assert.Contains("TemplateAttackHitFxRules.FallbackHitYOffsetMeters", helper);
            Assert.Contains("TemplateAttackHitFxRules.IsDuplicate(", helper);
            Assert.Contains("RemoteCastFxRuntime.SendPointFx(caster, \"\", TemplateAttackHitFxRules.SparkFxKind, pos);", helper);
            Assert.Contains("public static void End()", helper);

            string rules = ReadStripped(HitRulesFile);
            Assert.Equal(0, CountOf(rules, "catch"));
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.Contains("MonsterAttackKind.IsMeleeOrAreaKind(attackType)", rules);
        }

        // ==========================================================================================
        // ⑥ 源码锁 · 计数红线（RPC 39 / FieldCount 34 / cfg 迁移版本 12 / fxKind 1..12）
        // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（追加第 34 段 Element）；forge-audit 新增 DdSkillRegistryAudit 38→39
        // ==========================================================================================

        [Fact]
        public void Lock_Counters_Unchanged()
        {
            string coop = ReadStripped(CoopFile);
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（追加第 34 段 Element）
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            Assert.Equal(13, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
            Assert.Equal(1, SkillFxEventFxKind.Min);
            Assert.Equal(12, SkillFxEventFxKind.Max);
            string codec = ReadStripped(CodecFile);
            Assert.Contains("public const int BossMeteorStrike = 7;", codec);
            Assert.Contains("public const int FieldCountBossMeteorStrike = 8;", codec);
            Assert.Contains("case SkillFxEventKind.BossMeteorStrike: return FieldCountBossMeteorStrike;", codec);
            Assert.Contains("case SkillFxEventKind.BossMeteorStrike:", codec);
            Assert.Contains("public static string SerializeBossMeteorStrike(SkillFxBossMeteorStrike s)", codec);
            Assert.Contains("private static bool ParseBossMeteorStrike(string[] parts, out SkillFxEventPacket packet, out string error)", codec);
            Assert.Equal(0, CountOf(ReadStripped(BossRulesFile), "catch"));
            Assert.Equal(0, CountOf(ReadStripped(BossMeteorRuntimeFile), "catch"));
        }

        // ==========================================================================================
        // 辅助
        // ==========================================================================================

        private static string[] BossMeteorFields()
        {
            return new[]
            {
                "ddsfxevt1", "S07_obstacle", "0", "0", "0", "0.7", "0.6", "16744448",
            };
        }

        private static SkillFxBossMeteorStrike ParseBossMeteor(string[] fields)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike,
                string.Join("\t", fields), out packet, out error), error);
            Assert.NotNull(packet.BossMeteorStrike);
            return packet.BossMeteorStrike;
        }

        private static void ParseBossMeteorFail(string[] fields)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.BossMeteorStrike,
                string.Join("\t", fields), out packet, out error));
            Assert.Null(packet);
            Assert.False(string.IsNullOrEmpty(error));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (at <= text.Length)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string relative)
        {
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }
    }
}
