using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机表现 C · Wave 3 测试（规格 §8.2）：Core 纯测（codec kind 5 / 蓄力估算 / 陨石常量 / 拖尾常量）
    /// + 源码锁（kind 5 远端 / kind 6 零新包环绕 / 8 个低频 EventFx 发送点 / 弹道拖尾 / 计数红线）。
    /// </summary>
    public sealed class RemoteVisualWave3Tests
    {
        private const string CoopFile = "src/CoopSyncManager.cs";
        private const string FxRuntimeFile = "src/RemoteCastFxRuntime.cs";
        private const string ProjRuntimeFile = "src/RemoteCastProjectileRuntime.cs";
        private const string MeteorRuntimeFile = "src/RemoteCastMeteorRuntime.cs";
        private const string OrbitRuntimeFile = "src/RemoteCastOrbitRuntime.cs";
        private const string MeteorHostFile = "src/MeteorDescentRuntime.cs";
        private const string OrbitVisualFile = "src/SkillOrbitVisual.cs";
        private const string ComponentsFile = "src/SkillPrimitiveComponents.cs";

        // ==========================================================================================
        // ① Core 纯测 · kind 5 MeteorDescent 编解码
        // ==========================================================================================

        [Fact]
        public void Codec_Kind5_RoundTrip_AllNineFields()
        {
            var m = new SkillFxMeteorDescent
            {
                SkillId = "W07_A01a",
                AirStart = new DdVec3(-12.5f, 150.25f, 3.75f),
                LandPos = new DdVec3(4.5f, -2.25f, -8.125f),
                Duration = 7f,
            };
            string wire = SkillFxEventCodec.SerializeMeteorDescent(m);
            string[] parts = wire.Split('\t');
            Assert.Equal(SkillFxEventCodec.FieldCountMeteorDescent, parts.Length);
            Assert.Equal(9, parts.Length);
            Assert.Equal("ddsfxevt1", parts[0]);

            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, wire, out packet, out error), error);
            Assert.Equal(SkillFxEventKind.MeteorDescent, packet.Kind);
            Assert.Null(packet.Volley);
            Assert.Null(packet.EventFx);
            SkillFxMeteorDescent r = packet.MeteorDescent;
            Assert.NotNull(r);
            Assert.Equal("W07_A01a", r.SkillId);
            Assert.Equal(-12.5f, r.AirStart.X);
            Assert.Equal(150.25f, r.AirStart.Y);
            Assert.Equal(3.75f, r.AirStart.Z);
            Assert.Equal(4.5f, r.LandPos.X);
            Assert.Equal(-2.25f, r.LandPos.Y);
            Assert.Equal(-8.125f, r.LandPos.Z);
            Assert.Equal(7f, r.Duration);

            // skillId 控制符剔除 + 截断 ≤64
            var dirty = new SkillFxMeteorDescent { SkillId = "W07\tA01" + (char)1 + new string('z', 100) };
            SkillFxEventPacket p2;
            string err2;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent,
                SkillFxEventCodec.SerializeMeteorDescent(dirty), out p2, out err2), err2);
            Assert.Equal(SkillFxEventLimits.MaxTokenLength, p2.MeteorDescent.SkillId.Length);
            Assert.StartsWith("W07A01", p2.MeteorDescent.SkillId);
        }

        [Fact]
        public void Codec_Kind5_DurationClamp_And_NonFiniteCoordsDropped()
        {
            string[] fields = MeteorFields();
            fields[8] = "0";
            Assert.Equal(0.5f, ParseMeteor(fields).Duration);
            fields[8] = "-999";
            Assert.Equal(0.5f, ParseMeteor(fields).Duration);
            fields[8] = "999";
            Assert.Equal(30f, ParseMeteor(fields).Duration);
            fields[8] = "NaN";
            ParseMeteorFail(fields);
            fields = MeteorFields();
            fields[8] = "Infinity";
            ParseMeteorFail(fields);

            // 坐标非有限 ⇒ 整包丢
            string[] bad = MeteorFields();
            bad[2] = "NaN";
            ParseMeteorFail(bad);
            bad = MeteorFields();
            bad[7] = "Infinity";
            ParseMeteorFail(bad);

            // 坐标绝对值超上限 ⇒ 钳到 ±MaxCoordsAbs
            string[] far = MeteorFields();
            far[3] = "1e9";
            far[7] = "-1e9";
            SkillFxMeteorDescent r = ParseMeteor(far);
            Assert.Equal(SkillFxEventLimits.MaxCoordsAbs, r.AirStart.Y);
            Assert.Equal(-SkillFxEventLimits.MaxCoordsAbs, r.LandPos.Z);
        }

        [Fact]
        public void Codec_Kind5_WrongFieldCount_Header_Empty_Null_FailClosed()
        {
            string[] fields = MeteorFields();
            Assert.Equal(9, fields.Length);
            // 段数少 1 / 多 1
            var less = new string[8];
            Array.Copy(fields, less, 8);
            ParseMeteorFail(less);
            var more = new string[10];
            Array.Copy(fields, more, 9);
            more[9] = "0";
            ParseMeteorFail(more);
            // 头错
            var badHeader = (string[])fields.Clone();
            badHeader[0] = "ddcastvis1";
            ParseMeteorFail(badHeader);
            // 空串 / null
            SkillFxEventPacket p;
            string err;
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, "", out p, out err));
            Assert.NotNull(err);
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, null, out p, out err));
            Assert.NotNull(err);
            // 数字不合法
            string[] badNum = MeteorFields();
            badNum[5] = "abc";
            ParseMeteorFail(badNum);
        }

        [Fact]
        public void Codec_Kind5_SerializeClamps_ToParseableClosedSet()
        {
            var m = new SkillFxMeteorDescent { Duration = 999f, AirStart = new DdVec3(float.NaN, 1f, float.PositiveInfinity) };
            string wire = SkillFxEventCodec.SerializeMeteorDescent(m);
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, wire, out packet, out error), error);
            Assert.Equal(SkillFxEventLimits.MaxMeteorDescentSeconds, packet.MeteorDescent.Duration);
            Assert.Equal(0f, packet.MeteorDescent.AirStart.X);
            Assert.Equal(1f, packet.MeteorDescent.AirStart.Y);
            Assert.Equal(0f, packet.MeteorDescent.AirStart.Z);

            var neg = new SkillFxMeteorDescent { Duration = -5f };
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent,
                SkillFxEventCodec.SerializeMeteorDescent(neg), out packet, out error), error);
            Assert.Equal(SkillFxEventLimits.MinMeteorDescentSeconds, packet.MeteorDescent.Duration);

            // null 记录也能序列化并解析（写前兜底，不抛）
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent,
                SkillFxEventCodec.SerializeMeteorDescent(null), out packet, out error), error);
            Assert.NotNull(packet.MeteorDescent);
        }

        // ==========================================================================================
        // ② Core 纯测 · 蓄力剑数远端估算
        // ==========================================================================================

        [Fact]
        public void ChargeRelease_EstimateChargeVisualCount_MatchesTickAccumulator()
        {
            // 非正 / 非有限 elapsed ⇒ 0
            Assert.Equal(0, SkillChargeReleaseRules.EstimateChargeVisualCount(0f, 0.5f, 1));
            Assert.Equal(0, SkillChargeReleaseRules.EstimateChargeVisualCount(-1f, 0.5f, 1));
            Assert.Equal(0, SkillChargeReleaseRules.EstimateChargeVisualCount(float.NaN, 0.5f, 1));
            Assert.Equal(0, SkillChargeReleaseRules.EstimateChargeVisualCount(float.PositiveInfinity, 0.5f, 1));
            // 拍边界：0.49 还没到第一拍；0.5 到一拍；0.99 仍是一拍；1.49 已到第二拍（0.5 / 1.0 两拍）
            Assert.Equal(0, SkillChargeReleaseRules.EstimateChargeVisualCount(0.49f, 0.5f, 1));
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.5f, 0.5f, 1));
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.99f, 0.5f, 1));
            Assert.Equal(2, SkillChargeReleaseRules.EstimateChargeVisualCount(1.49f, 0.5f, 1));
            Assert.Equal(3, SkillChargeReleaseRules.EstimateChargeVisualCount(1.5f, 0.5f, 1));
            // 6.0s / 0.5 = 12 拍 ⇒ 12 把（≤ MaxVisualSwords 13）
            Assert.Equal(12, SkillChargeReleaseRules.EstimateChargeVisualCount(6.0f, 0.5f, 1));
            // 长引到上限：pending 钳到 MaxChargeShots(12) ⇒ 视觉剑数 12（不越 13）
            Assert.Equal(12, SkillChargeReleaseRules.EstimateChargeVisualCount(60f, 0.5f, 1));
            // countPerTick=2：3.0s/0.5 = 6 拍 × 2 = 12
            Assert.Equal(12, SkillChargeReleaseRules.EstimateChargeVisualCount(3.0f, 0.5f, 2));
            // countPerTick=0 ⇒ PerTickShots 回落 1（与 SpawnVolley 同口径）
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.5f, 0.5f, 0));
            // tickInterval 非正 / 非有限 ⇒ 回落 ChannelTickDefaultSeconds(0.5)
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.5f, 0f, 1));
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.5f, float.NaN, 1));
            Assert.Equal(1, SkillChargeReleaseRules.EstimateChargeVisualCount(0.5f, -3f, 1));
            Assert.Equal(SkillChannelCarrierRules.ChannelTickDefaultSeconds, 0.5f);
        }

        // ==========================================================================================
        // ③ Core 纯测 · 陨石岩块同构常量 + 拖尾常量
        // ==========================================================================================

        [Fact]
        public void MeteorDescentRules_AirRockConstants_MatchLocalLiteralValues()
        {
            Assert.Equal(0.8f, MeteorDescentRules.AirRockHeightOffsetMeters);
            Assert.Equal(0.4f, MeteorDescentRules.AirRockGrowInSeconds);
            Assert.Equal(0.25f, MeteorDescentRules.AirRockStartScale);
            Assert.Equal(1f, MeteorDescentRules.AirRockEndScale);
            Assert.Equal(220f, MeteorDescentRules.AirRockSpinXDegPerSec);
            Assert.Equal(130f, MeteorDescentRules.AirRockSpinYDegPerSec);
            Assert.Equal(60f, MeteorDescentRules.AirRockSpinZDegPerSec);
            Assert.Equal(1f, MeteorDescentRules.AirRockGlowR);
            Assert.Equal(0.55f, MeteorDescentRules.AirRockGlowG);
            Assert.Equal(0.15f, MeteorDescentRules.AirRockGlowB);
            Assert.Equal(0.55f, MeteorDescentRules.AirRockGlowA);
            Assert.Equal(2.4f, MeteorDescentRules.AirRockGlowScale);
            Assert.Equal(1f, MeteorDescentRules.AirRockFallbackR);
            Assert.Equal(0.42f, MeteorDescentRules.AirRockFallbackG);
            Assert.Equal(0.1f, MeteorDescentRules.AirRockFallbackB);
            Assert.Equal(1.5f, MeteorDescentRules.AirRockFallbackScaleX);
            Assert.Equal(1.35f, MeteorDescentRules.AirRockFallbackScaleY);
            Assert.Equal(1.6f, MeteorDescentRules.AirRockFallbackScaleZ);

            // 缩放曲线 = Lerp(0.25, 1, Clamp01(elapsed / 0.4))
            Assert.Equal(0.25f, MeteorDescentRules.AirRockScaleAt(0f), 5);
            Assert.Equal(0.625f, MeteorDescentRules.AirRockScaleAt(0.2f), 5);
            Assert.Equal(1f, MeteorDescentRules.AirRockScaleAt(0.4f), 5);
            Assert.Equal(1f, MeteorDescentRules.AirRockScaleAt(9f), 5);
            Assert.Equal(0.25f, MeteorDescentRules.AirRockScaleAt(float.NaN), 5);
        }

        [Fact]
        public void SkillVolleyLayoutRules_TrailConstants_MatchLocalCadence()
        {
            Assert.Equal(0.06f, SkillVolleyLayoutRules.TrailSpawnIntervalSeconds);
            Assert.Equal("vfx_HitSparks", SkillVolleyLayoutRules.TrailVfxPrefab);
        }

        // ==========================================================================================
        // ④ 源码锁 · 计数红线（RPC 仍 39（forge-audit 新增 DdSkillRegistryAudit 38→39）/ FieldCount 34（规格同步 · 立体范围特效远端 33→34）/ cfg 迁移版本不 bump）
        // ==========================================================================================

        [Fact]
        public void Lock01_Counters_Rpc38_FieldCount34_CfgVersionUnchanged()
        {
            string coop = ReadStripped(CoopFile);
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（追加第 34 段 Element）
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            Assert.Equal(12, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
        }

        // ==========================================================================================
        // ⑤ 源码锁 · 新文件零 catch + 纯表现负控
        // ==========================================================================================

        [Theory]
        [InlineData(MeteorRuntimeFile)]
        [InlineData(OrbitRuntimeFile)]
        [InlineData("src/RemoteCastBossMeteorRuntime.cs")]
        public void Lock02_NewFiles_ZeroCatch_And_NoZdoWrites(string file)
        {
            string code = ReadStripped(file);
            Assert.True(code.Length > 200, "文件过短，疑似读错：" + file);
            Assert.Equal(0, CountOf(code, "catch"));
            Assert.DoesNotContain("zdo.Set", code);
            Assert.DoesNotContain(".GetFloat(", code);
            Assert.DoesNotContain("Set(\"dd_", code);
            Assert.DoesNotContain("ZNetView", code);
            Assert.DoesNotContain("Player.m_localPlayer", code);
        }

        // ==========================================================================================
        // ⑥ 源码锁 · kind 5 远端岩块
        // ==========================================================================================

        [Fact]
        public void Lock03_RemoteMeteorRuntime_IsomorphicAndSelfDestroying()
        {
            string code = ReadStripped(MeteorRuntimeFile);
            // 同构要素（漏一条就是「远端看不到岩块 / 看不到光晕 / 不销毁泄漏」）
            Assert.Contains("FaderEntranceFx.TryGetMeteorRockModel(", code);
            Assert.Contains("FaderEntranceFxRules.ResolveAirRockUniformScale(", code);
            Assert.Contains("MeteorDescentRules.AirRockHeightOffsetMeters", code);
            Assert.Contains("MeteorDescentRules.DescentVerticalProgress(", code);
            Assert.Contains("Destroy(_glowMat)", code);
            Assert.Contains("Destroy(_lumpyMesh)", code);
            Assert.Contains("public static void ResetOnExitWorld()", code);
            Assert.Contains("s_live.Clear();", code);
            Assert.Contains("public static bool Register(SkillFxMeteorDescent m, Player caster)", code);

            string skin = SourceLockKit.ExtractBracedBlockAfter(code, "public sealed class DdRemoteMeteorSkin : MonoBehaviour",
                "DdRemoteMeteorSkin 类体");
            Assert.Contains("_caster.IsDead()", skin);
            Assert.Contains("elapsed >= _duration", skin);
            Assert.Contains("Destroy(gameObject)", skin);
            Assert.Contains("MeteorDescentRules.AirRockScaleAt(elapsed)", skin);
            Assert.Contains("MeteorDescentRules.AirRockGlowScale", skin);
            // 共享石体资产绝不 Destroy（原生支线所在方法里不得出现 Destroy）
            string native = SourceLockKit.ExtractMethodBody(skin, "private void BuildNativeRock(Mesh mesh, Material material)");
            Assert.Contains("filter.sharedMesh = mesh;", native);
            Assert.Contains("rock.transform.localPosition = -bounds.center * scale;", native);
            Assert.DoesNotContain("Destroy(", native);
            Assert.DoesNotContain("Instantiate(", native);
        }

        [Fact]
        public void Lock04_DriftTether_LocalMeteorLiteralsStillMatchCoreConstants()
        {
            // 本机四方法一字未改 ⇒ 字面量仍在；它们必须与 Core 常量逐值相等（任一边改了另一边必红）
            string host = ReadStripped(MeteorHostFile);
            Assert.Contains("_meteorVisual.transform.position = pos + Vector3.up * 0.8f;", host);
            Assert.Contains("Mathf.Clamp01(elapsed / 0.4f)", host);
            Assert.Contains("Mathf.Lerp(0.25f, 1f, grow)", host);
            Assert.Contains("new Color(1f, 0.55f, 0.15f, 0.55f)", host);
            Assert.Contains("Vector3.one * 2.4f", host);
            Assert.Contains("new Vector3(1.5f, 1.35f, 1.6f)", host);
            Assert.Contains("Time.deltaTime * 220f, Time.deltaTime * 130f, Time.deltaTime * 60f", host);
            Assert.Contains("new Color(1f, 0.42f, 0.1f)", host);
            // 本机仍不出现 DdNovaRing.Spawn（Wave 1 既有一刀切）
            Assert.DoesNotContain("DdNovaRing.Spawn(", host);
        }

        [Fact]
        public void Lock05_MeteorSendPoint_AfterImpactSfx_AndKind5DispatchWired()
        {
            string host = ReadStripped(MeteorHostFile);
            string begin = SourceLockKit.ExtractMethodBody(host, "private void BeginDescent()");
            int impact = begin.IndexOf("FaderEntranceFx.PlayImpactSfxDelayed(_resolvedLanding, land)", StringComparison.Ordinal);
            int send = begin.IndexOf("RemoteCastFxRuntime.SendMeteorDescent(", StringComparison.Ordinal);
            Assert.True(impact > 0, "找不到 PlayImpactSfxDelayed");
            Assert.True(send > impact, "kind 5 发送必须在 PlayImpactSfxDelayed 之后（boom-fire<400 相邻锁）");
            Assert.Contains("_airStart, _resolvedLanding, duration: land);", begin);
            // 不写第二份 7f（时长走 land 单源）
            Assert.DoesNotContain("7f", begin);

            string fx = ReadStripped(FxRuntimeFile);
            Assert.Contains("public static void SendMeteorDescent(Player caster, string skillId, Vector3 airStart, Vector3 landing, float duration)", fx);
            Assert.Contains("SkillFxEventCodec.SerializeMeteorDescent(m)", fx);
            Assert.Contains("RemoteCastMeteorRuntime.Register(packet.MeteorDescent, caster);", fx);
            // 自收守卫仍在分派之前（本机不会给自己挂第二颗岩块）
            int guard = fx.IndexOf("if (caster != null && caster == Player.m_localPlayer) return;", StringComparison.Ordinal);
            int dispatch = fx.IndexOf("RemoteCastMeteorRuntime.Register(packet.MeteorDescent, caster);", StringComparison.Ordinal);
            Assert.True(guard > 0 && dispatch > guard, "自收守卫必须在 kind 分派之前");
            // 清场行在 CoopSyncManager
            string coop = ReadStripped(CoopFile);
            Assert.Contains("RemoteCastMeteorRuntime.ResetOnExitWorld();", coop);
        }

        // ==========================================================================================
        // ⑦ 源码锁 · kind 6 零新包环绕
        // ==========================================================================================

        [Fact]
        public void Lock06_OrbitVisual_MinimalChange_RemoteBranchKeepsAllExistingLocks()
        {
            string orbit = ReadStripped(OrbitVisualFile);
            Assert.Contains("public void InitRemote(Player caster, DeliveryPlan d, Color col, string soulId)", orbit);
            // 远端走 allowLocalHeldWeapon:false；本机旧 4 参调用并存（两分支）
            Assert.Contains("SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab, _remoteSoulId, false);", orbit);
            Assert.Contains("SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab);", orbit);
            Assert.DoesNotContain("allowLocalHeldWeapon: true", orbit);
            // 既有逐字锁锚点仍在
            string init = SourceLockKit.ExtractMethodBody(orbit, "public void Init(SkillExecutionContext ctx)");
            Assert.Contains("_count = d.ChargeRelease ? 0 : SkillOrbitVisualRules.VisualCount(d);", init);
            Assert.Contains("public void SetCount(int count)", orbit);
            Assert.Contains("private static Vector3 RemoteAimPoint(Player p)", orbit);
            string update = SourceLockKit.ExtractMethodBody(orbit, "void Update()");
            Assert.Contains("_remote ? RemoteAimPoint(_player) : SkillProjectiles.AimPoint(_player)", update);
            Assert.Contains("SkillOrbitVisualRules.FireTransitionBlend(now - _fireAt)", update);
            Assert.Contains("Quaternion.Slerp(orbit, fireRot, blend)", update);
            // 远端 aim 近似禁读本机相机/鼠标
            string aim = SourceLockKit.ExtractMethodBody(orbit, "private static Vector3 RemoteAimPoint(Player p)");
            Assert.DoesNotContain("Camera.main", aim);
            Assert.DoesNotContain("Input.mousePosition", aim);
            Assert.DoesNotContain("Physics.Raycast", aim);
        }

        [Fact]
        public void Lock07_OrbitRuntime_ZeroPacket_And_CoopHooksOrdered()
        {
            string code = ReadStripped(OrbitRuntimeFile);
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(skillId, out plan)", code);
            Assert.Contains("SkillOrbitVisualRules.IsEnabled(plan.Delivery)", code);
            Assert.Contains("SkillCastRangeRules.NormalizeZoneKind(zoneKind) != SkillCastRangeRules.ZoneKindChannel", code);
            Assert.Contains("visual.InitRemote(caster, plan.Delivery, color, casterSoulId)", code);
            Assert.Contains("public static bool EndRemoteZone(long senderPeer, int zoneId)", code);
            Assert.Contains("public static void ResetOnExitWorld()", code);

            // 负控：纯表现（不派发 / 不结算 / 不读本机相机）
            foreach (string forbidden in new[]
            {
                "SkillPayloadExecutor", "CombatDamageApplier", "SkillHitScope", "DamageAt",
                "SpawnVolley", "HitData", "ApplyDashPayloads", "SkillProjectiles.AimPoint(",
                "RemoteCastFxRuntime.Send", "ZRoutedRpc",
            })
            {
                Assert.DoesNotContain(forbidden, code);
            }

            string handle = SourceLockKit.ExtractBracedBlockAfter(code, "public sealed class DdRemoteOrbitVisual : MonoBehaviour",
                "DdRemoteOrbitVisual 类体");
            Assert.Contains("EstimateChargeVisualCount(", handle);
            Assert.Contains("_caster.IsDead()", handle);
            Assert.Contains("_visual.BeginRelease();", handle);
            Assert.Contains("ZNetScene.instance == null", handle);

            // CoopSyncManager 三处挂钩 + 顺序
            string coop = ReadStripped(CoopFile);
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(Player caster, RemoteCastVisualSpec spec)");
            int registerZone = play.IndexOf("RemoteCastAreaRuntime.RegisterRemoteZone(", StringComparison.Ordinal);
            int tryRegister = play.IndexOf("RemoteCastOrbitRuntime.TryRegister(", StringComparison.Ordinal);
            Assert.True(registerZone > 0 && tryRegister > registerZone, "环绕注册必须在 RegisterRemoteZone 之后");
            Assert.Contains("range.ZoneKind, range.ZoneDuration, casterSoulId);", play);
            // 受同一个 ZoneBoundaryVisible 门控（在同一个 if 块内）
            int gate = play.IndexOf("SkillGovernanceConfig.ZoneBoundaryVisible()", StringComparison.Ordinal);
            Assert.True(gate > 0 && tryRegister > gate, "环绕注册必须在 ZoneBoundaryVisible 门内");

            int areaEnd = coop.IndexOf("RemoteCastAreaRuntime.EndRemoteZone(sender, packet.Range.ZoneId);", StringComparison.Ordinal);
            int orbitEnd = coop.IndexOf("RemoteCastOrbitRuntime.EndRemoteZone(sender, packet.Range.ZoneId);", StringComparison.Ordinal);
            Assert.True(areaEnd > 0 && orbitEnd > areaEnd, "环绕结束必须排在领域结束之后");

            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            int fx = reset.IndexOf("RemoteCastFxRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int orbit = reset.IndexOf("RemoteCastOrbitRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int meteor = reset.IndexOf("RemoteCastMeteorRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            Assert.True(fx > 0 && orbit > fx && meteor > orbit, "清场顺序必须是 fx < orbit < meteor");

            // CoopSyncManager 零新增 catch（改动前实测 = 改动后 = 52）
            Assert.Equal(52, CountOf(coop, "catch"));
        }

        // ==========================================================================================
        // ⑧ 源码锁 · 8 个低频 EventFx 发送点（顺序：发送在本地视觉之后）
        // ==========================================================================================

        [Fact]
        public void Lock08_EventFxLowFrequencySendPoints_AllWired_AfterLocalVfx()
        {
            // ① 分摊/降级守护环 + 生命链接环（fxKind 10 ×2）
            string ally = ReadStripped("src/AllyDamageShareRuntime.cs");
            Assert.Equal(2, CountOf(ally, "RemoteCastFxRuntime.SendEventFx("));
            Assert.Equal(2, CountOf(ally, "SkillFxEventFxKind.AllyShareRing"));
            string allyBody = SourceLockKit.ExtractMethodBody(ally, "private static bool ExecuteShareOrDegrade(");
            int allyRing = allyBody.LastIndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int allySend = allyBody.LastIndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(allyRing > 0 && allySend > allyRing, "分摊环发送必须在本地环之后");
            Assert.Equal(2, CountOf(allyBody, "RemoteCastFxRuntime.SendEventFx("));

            // ② 碎岩镐震矿爆炸（fxKind 7 复用）+ 催熟/增产（fxKind 11）
            string hook = ReadStripped("src/WorldHookRuntime.cs");
            Assert.Equal(2, CountOf(hook, "RemoteCastFxRuntime.SendEventFx("));
            string w15 = SourceLockKit.ExtractMethodBody(hook, "private static bool HandleW15(SkillExecutionContext ctx)");
            Assert.Contains("SkillFxEventFxKind.TrapExplosion", w15);
            int w15Ring = w15.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int w15Send = w15.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(w15Ring > 0 && w15Send > w15Ring, "W15 爆炸发送必须在本地环之后");
            string w17 = SourceLockKit.ExtractMethodBody(hook, "private static bool HandleW17(SkillExecutionContext ctx)");
            Assert.Contains("SkillFxEventFxKind.PotionRing", w17);
            int w17Ring = w17.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int w17Send = w17.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(w17Ring > 0 && w17Send > w17Ring, "W17 催熟环发送必须在本地环之后");

            // ③ 骨墙/藤蔓墙升起（fxKind 12）
            string wall = ReadStripped("src/BoneWallRuntime.cs");
            Assert.Equal(1, CountOf(wall, "RemoteCastFxRuntime.SendEventFx("));
            string wallBody = SourceLockKit.ExtractMethodBody(wall, "public static bool Handle(SkillExecutionContext ctx)");
            Assert.Contains("SkillFxEventFxKind.CritRing", wallBody);
            int wallRing = wallBody.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int wallSend = wallBody.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(wallRing > 0 && wallSend > wallRing, "骨墙环发送必须在本地环之后");

            // ④ 灵肴鼎凝成（fxKind 11）
            string food = ReadStripped("src/SoulFoodRuntime.cs");
            Assert.Equal(1, CountOf(food, "RemoteCastFxRuntime.SendEventFx("));
            string foodBody = SourceLockKit.ExtractMethodBody(food, "public static bool HandleConjureFood(SkillExecutionContext ctx)");
            Assert.Contains("SkillFxEventFxKind.PotionRing", foodBody);
            int foodRing = foodBody.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int foodSend = foodBody.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(foodRing > 0 && foodSend > foodRing, "魂肴环发送必须在本地环之后");
            Assert.Contains("novaColor, 0f);", foodBody);

            // ⑤ 死志护印反爆（fxKind 7 + 单点 fxKind 1）
            string hooks = ReadStripped("src/SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "RemoteCastFxRuntime.SendEventFx("));
            Assert.Equal(1, CountOf(hooks, "RemoteCastFxRuntime.SendPointFx("));
            string ward = SourceLockKit.ExtractMethodBody(hooks, "public static void TriggerCounterExplosion(Player player, SoulState soul)");
            Assert.Contains("SkillFxEventFxKind.TrapExplosion", ward);
            Assert.Contains("SkillFxEventFxKind.FxCrit", ward);
            int wardRing = ward.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int wardSend = ward.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            int wardPoint = ward.IndexOf("RemoteCastFxRuntime.SendPointFx(", StringComparison.Ordinal);
            Assert.True(wardRing > 0 && wardSend > wardRing && wardPoint > wardSend, "死志护印两包必须在本地环之后");
            Assert.Contains("RemoteCastFxRuntime.SendPointFx(player, sid, SkillFxEventFxKind.FxCrit, center + Vector3.up * 1.2f);", ward);
        }

        // ==========================================================================================
        // ⑨ 源码锁 · 弹道拖尾（零包 + 节拍单源）
        // ==========================================================================================

        [Fact]
        public void Lock09_RemoteProjectileTrail_LocalSpawnZeroPacket()
        {
            string proj = ReadStripped(ProjRuntimeFile);
            string cl = SourceLockKit.ExtractBracedBlockAfter(proj, "public sealed class DdRemoteProjectile : MonoBehaviour",
                "DdRemoteProjectile 类体");
            Assert.Contains("_skillId", cl);
            Assert.Contains("_nextTrailAt", cl);
            string update = SourceLockKit.ExtractMethodBody(cl, "void Update()");
            Assert.Contains("SkillVolleyLayoutRules.TrailVfxPrefab", update);
            Assert.Contains("SkillVolleyLayoutRules.TrailSpawnIntervalSeconds", update);
            Assert.Contains("SkillSystem.SpawnVfxScaled(", update);
            Assert.Contains("_skillId", update);
            // 零包：运行时里不得出现任何发送调用
            Assert.DoesNotContain("SendPacket", proj);
            Assert.DoesNotContain("SendEventFx", proj);
            Assert.DoesNotContain("SendPointFx", proj);
            Assert.DoesNotContain("ZRoutedRpc", proj);
            // RegisterVolley 把 skillId 传给 Init
            Assert.Contains("proj.Init(dir, v.Speed, v.MaxDist, v.LifeSeconds, v.SpawnPos.Y, crescent, createdMat, v.SkillId);", proj);
            // 本地节拍单源仍在（漂移栓）
            string comp = ReadStripped(ComponentsFile);
            Assert.Contains("_nextTrailAt = Time.time + 0.06f;", comp);
            Assert.Contains("SkillSystem.SpawnVfx(\"vfx_HitSparks\", prevPos);", comp);
        }

        // ==========================================================================================
        // 辅助
        // ==========================================================================================

        private static string[] MeteorFields()
        {
            return new[]
            {
                "ddsfxevt1", "W07_A01", "0", "0", "0", "0", "0", "0", "7",
            };
        }

        private static SkillFxMeteorDescent ParseMeteor(string[] fields)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, string.Join("\t", fields), out packet, out error), error);
            Assert.NotNull(packet.MeteorDescent);
            return packet.MeteorDescent;
        }

        private static void ParseMeteorFail(string[] fields)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.False(SkillFxEventCodec.TryParse(SkillFxEventKind.MeteorDescent, string.Join("\t", fields), out packet, out error));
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
