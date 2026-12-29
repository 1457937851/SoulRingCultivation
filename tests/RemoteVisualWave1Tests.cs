using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机表现 C · Wave 1（零协议改动、纯远端重建）测试：
    ///   #34 远端域补粒子 + 周期天降（RegisterRemoteZone 新增重载传 preset，10 参签名锁保住）；
    ///   #33 引导圆心跟随（自体型选敌）+ cone/line 引导（借用余留形状段携带形状，FieldCount 仍 33）；
    ///   #37 陨石落地冲击环单一放点（MeteorFireballSync.Ignite；本地 PlayLandingExplosion 不再放）。
    /// 纯 Core 规则直测 + 源码锁（xUnit 不引 Unity 程序集）。
    /// </summary>
    public sealed class RemoteVisualWave1Tests
    {
        // ==========================================================================================
        // ① Core 规则：引导形状载体 / 圆心跟随（#33）
        // ==========================================================================================

        private static SkillCastRangePayload ChannelZone(AimShapeKind shape, int zoneKind = SkillCastRangeRules.ZoneKindChannel)
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone,
                ZoneId = 7,
                ZoneDuration = 12f,
                ZoneCenter = new DdVec3(1f, 2f, 3f),
                ZoneRadius = 5f,
                ZoneKind = zoneKind,
            };
            if (shape != AimShapeKind.None)
            {
                p.Flags |= SkillCastRangeFlags.HasLinger;
                p.LingerShape = shape;
                p.LingerPos = new DdVec3(1f, 2f, 3f);
                p.LingerA = shape == AimShapeKind.Circle ? 5f : 4f;
                p.LingerB = shape == AimShapeKind.Circle ? 0f : 60f;
                p.LingerSeconds = RemoteChannelVisualRules.ChannelShapeCarrierSeconds;
            }
            return p;
        }

        [Fact]
        public void Core_IsChannelShapeCarrier_TruthTable()
        {
            Assert.True(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.Cone)));
            Assert.True(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.Line)));
            // 圆形状不是载体（圆引导走既有法阵/边界，不借余留段）
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.Circle)));
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.None)));
            // 领域/陷阱（0/1）不是引导 ⇒ 不是载体
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.Cone, SkillCastRangeRules.ZoneKindZone)));
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(ChannelZone(AimShapeKind.Cone, SkillCastRangeRules.ZoneKindTrap)));
            // 无 HasZone / 无 HasLinger / null
            var noZone = ChannelZone(AimShapeKind.Cone);
            noZone.Flags &= ~SkillCastRangeFlags.HasZone;
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(noZone));
            var noLinger = ChannelZone(AimShapeKind.Cone);
            noLinger.Flags &= ~SkillCastRangeFlags.HasLinger;
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(noLinger));
            Assert.False(RemoteChannelVisualRules.IsChannelShapeCarrier(null));
        }

        [Fact]
        public void Core_ChannelAnchorFollowsCaster_TruthTable()
        {
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.Self));
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.EnemyCircleSelf));
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.AlliesRadius));
            Assert.False(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.EnemyCirclePoint));
            Assert.False(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.WorldTerrain));
            // 锥/线锚点恒为施法者（AimFeedbackRules.ConeSpec/LineSpec）：引导期也须跟人
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.EnemyCone));
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.EnemyLine));
            Assert.True(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.EnemyFrontSingle));
            Assert.False(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(SkillTargeting.None));
        }

        [Fact]
        public void Core_ShouldFollowCaster_OnlyChannelZone()
        {
            var channel = ChannelZone(AimShapeKind.None);
            Assert.True(RemoteChannelVisualRules.ShouldFollowCaster(channel, SkillTargeting.EnemyCircleSelf));
            Assert.True(RemoteChannelVisualRules.ShouldFollowCaster(channel, SkillTargeting.AlliesRadius));
            Assert.True(RemoteChannelVisualRules.ShouldFollowCaster(channel, SkillTargeting.EnemyCone));
            Assert.False(RemoteChannelVisualRules.ShouldFollowCaster(channel, SkillTargeting.EnemyCirclePoint));
            // 领域/陷阱（0/1）恒不跟人（不受 targeting 影响，保持既有钉点口径）
            Assert.False(RemoteChannelVisualRules.ShouldFollowCaster(ChannelZone(AimShapeKind.None, SkillCastRangeRules.ZoneKindZone), SkillTargeting.EnemyCircleSelf));
            Assert.False(RemoteChannelVisualRules.ShouldFollowCaster(ChannelZone(AimShapeKind.None, SkillCastRangeRules.ZoneKindTrap), SkillTargeting.EnemyCircleSelf));
            var noZone = ChannelZone(AimShapeKind.None);
            noZone.Flags &= ~SkillCastRangeFlags.HasZone;
            Assert.False(RemoteChannelVisualRules.ShouldFollowCaster(noZone, SkillTargeting.EnemyCircleSelf));
            Assert.False(RemoteChannelVisualRules.ShouldFollowCaster(null, SkillTargeting.EnemyCircleSelf));
        }

        [Fact]
        public void Core_ChannelShapeCarrier_SurvivesSanitizeAndCodecWithFieldCount34()
        {
            // 占位秒数必须是 Sanitize 接受的合法正秒（否则 HasLinger 被清）
            Assert.Equal(RangeVfxBudgetRules.LingerSeconds, RemoteChannelVisualRules.ChannelShapeCarrierSeconds);
            Assert.True(SkillCastRangeRules.SanitizeLingerSeconds(RemoteChannelVisualRules.ChannelShapeCarrierSeconds) > 0f);

            var p = ChannelZone(AimShapeKind.Cone);
            SkillCastRangeRules.Sanitize(p);
            Assert.True(p.HasZone);
            Assert.True(p.HasLinger);
            Assert.Equal(AimShapeKind.Cone, p.LingerShape);
            Assert.Equal(4f, p.LingerA);
            Assert.Equal(60f, p.LingerB);
            Assert.True(RemoteChannelVisualRules.IsChannelShapeCarrier(p));
            Assert.True(SkillCastRangeRules.CanRenderZone(p));
            Assert.True(SkillCastRangeRules.CanRenderLinger(p));   // 仍可渲染——「不重放」由 IsChannelShapeCarrier 门控

            string wire = SkillCastVisualExCodec.SerializeCast("W01_A01a", false, 0, 1, p);
            Assert.Equal(SkillCastVisualExCodec.FieldCount, wire.Split('\t').Length);
            // 规格同步 · 立体范围特效远端：FieldCount 33 → 34（追加第 34 段 Element；引导形状载体语义不变）
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.True(RemoteChannelVisualRules.IsChannelShapeCarrier(packet.Range));
            Assert.Equal(AimShapeKind.Cone, packet.Range.LingerShape);
            Assert.Equal(4f, packet.Range.LingerA);
            Assert.Equal(60f, packet.Range.LingerB);
            Assert.Equal(SkillCastRangeRules.ZoneKindChannel, packet.Range.ZoneKind);
        }

        // ==========================================================================================
        // ② 发送侧源码锁：形状入载荷余留形状段 + 引导登记 cone/line
        // ==========================================================================================

        [Fact]
        public void SourceLock_BuilderCarriesChannelShapeInLingerFields()
        {
            string builder = ReadStripped("RemoteCastPayloadBuilder.cs");
            string note = SourceLockKit.ExtractMethodBody(builder,
                "public static void NoteLocalZoneSpawn(string skillId, int zoneId, Vector3 center, float radius, float duration,");
            // 可选参默认值保住 SkillPrimitiveComponents 的 8 参旧调用（文案逐字不变）
            Assert.Contains("AimShapeKind shapeKind = AimShapeKind.None, float shapeA = 0f, float shapeB = 0f)", builder);
            Assert.Contains("bool shapeCarrier = shapeKind == AimShapeKind.Cone || shapeKind == AimShapeKind.Line;", note);
            Assert.Contains("ShapeKind = shapeCarrier ? shapeKind : AimShapeKind.None,", note);
            Assert.Contains("ShapeA = shapeCarrier ? shapeA : 0f,", note);
            Assert.Contains("ShapeB = shapeCarrier ? shapeB : 0f,", note);

            string build = SourceLockKit.ExtractMethodBody(builder, "public static SkillCastRangePayload BuildRangePayload(Player player, string skillId)");
            Assert.Contains("if (zone.ShapeKind == AimShapeKind.Cone || zone.ShapeKind == AimShapeKind.Line)", build);
            Assert.Contains("payload.Flags |= SkillCastRangeFlags.HasLinger;", build);
            Assert.Contains("payload.LingerShape = zone.ShapeKind;", build);
            Assert.Contains("payload.LingerA = zone.ShapeA;", build);
            Assert.Contains("payload.LingerB = zone.ShapeB;", build);
            Assert.Contains("payload.LingerSeconds = RemoteChannelVisualRules.ChannelShapeCarrierSeconds;", build);
            // 旧字段实参原样保留
            Assert.Contains("payload.ZoneKind = zone.ZoneKind;", build);
            Assert.Contains("payload.ZoneRadius = zone.Radius;", build);
            // 负锁：不新增协议段（builder 不得碰 FieldCount / codec）
            Assert.DoesNotContain("FieldCount", builder);
        }

        [Fact]
        public void SourceLock_NoteChannelRemoteZoneHandlesConeAndLine()
        {
            string sp = ReadStripped("SkillProjectiles.cs");
            string note = SourceLockKit.ExtractMethodBody(sp,
                "private static void NoteChannelRemoteZone(DdChannelBase channel, SkillExecutionContext ctx, Color outerColor, string element)");
            Assert.DoesNotContain("geo.Shape.Kind != AimShapeKind.Circle", note);
            Assert.Contains("kind != AimShapeKind.Circle && kind != AimShapeKind.Cone && kind != AimShapeKind.Line", note);
            Assert.Contains("shapeKind = AimShapeKind.Cone;", note);
            Assert.Contains("shapeKind = AimShapeKind.Line;", note);
            Assert.Contains("radius = AimFeedbackRules.ProjectionDepthOf(geo.Shape, aimDistance);", note);
            Assert.Contains("shapeB = geo.Shape.AngleDeg;", note);
            Assert.Contains("radius = geo.Shape.Length;", note);
            Assert.Contains("shapeB = geo.Shape.Width;", note);
            Assert.Contains("NoteLocalZoneSpawn(ctx.Plan.SkillId, zoneId, center, radius, duration,", note);
            Assert.Contains("element, outerColor, SkillCastRangeRules.ZoneKindChannel, shapeKind, radius, shapeB);", note);
        }

        // ==========================================================================================
        // ③ 接收侧源码锁：余留圈抑制 + 新重载传参
        // ==========================================================================================

        [Fact]
        public void SourceLock_PlayRemoteCastVisual_SkipsLingerForCarrier_AndPassesWave1Args()
        {
            string coop = ReadStripped("CoopSyncManager.cs");
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            Assert.Contains("bool channelShape = RemoteChannelVisualRules.IsChannelShapeCarrier(range);", play);
            Assert.Contains("bool followCaster = RemoteChannelVisualRules.ShouldFollowCaster(range, spec.Targeting);", play);
            Assert.Contains("preset, followCaster, channelShape ? range.LingerShape : AimShapeKind.None,", play);
            Assert.Contains("channelShape ? range.LingerB : 0f, range.YawDeg);", play);
            // [规格同步 · 尘拍板去掉旧线框余留] 远端不再走常规余留圈重放（SpawnRemote 已删）；形状载体仍由下方引导域线框重建。
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", play);
            Assert.DoesNotContain("&& !RemoteChannelVisualRules.IsChannelShapeCarrier(range)", play);
        }

        [Fact]
        public void SourceLock_RemoteCastAreaRuntime_Wave1Wiring()
        {
            string area = ReadStripped("RemoteCastAreaRuntime.cs");
            Assert.DoesNotContain("catch", area);

            // 10 参签名锁保住：旧签名仍在且转发新重载
            string legacy = SourceLockKit.ExtractMethodBody(area,
                "public static bool RegisterRemoteZone(long senderPeer, int zoneId, Player caster, Vector3 center,");
            Assert.Contains("return RegisterRemoteZone(senderPeer, zoneId, caster, center, radius, duration, color, element,", legacy);
            Assert.Contains("outerRgb, zoneKind, \"\", false, AimShapeKind.None, 0f, 0f);", legacy);

            string register = SourceLockKit.ExtractMethodBody(area,
                "string preset, bool followCaster, AimShapeKind shapeKind, float shapeB, float yawDeg)");
            // [规格同步 · 远端青蓝简化] 远端只画青蓝骨架+外圈：不再造粒子/天降（字段与清理机制保留，值恒 null）
            Assert.DoesNotContain("ZoneCircleParticles", register);
            Assert.DoesNotContain("DdSkyfallVfx", register);
            Assert.Contains("Color teammateColor = new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f);", register);
            // #33 形状线框（cone/line 引导才走；不叠圆边界/法阵）——同步青蓝队友色
            Assert.Contains("bool shapeWire = channel", register);
            Assert.Contains("shapeWireVfx = DdRemoteChannelShapeWire.Spawn(host.transform, shapeKind, radius, shapeB, yawDeg,", register);
            Assert.Contains("teammateColor, followCaster ? caster.transform : null);", register);
            // #33 圆心跟随（grow.Follower + 宿主跟人组件）
            Assert.Contains("grow.Follower = followCaster ? caster.transform : null;", register);
            Assert.Contains("if (channel && followCaster)", register);
            Assert.Contains("var follow = host.AddComponent<DdRemoteChannelFollow>();", register);

            // Tick 显隐同步：新增三件与既有边界/法阵同一份 shown
            string tick = SourceLockKit.ExtractMethodBody(area, "public static void Tick()");
            Assert.Contains("if (e.Particles != null) e.Particles.SetShown(shown);", tick);
            Assert.Contains("if (e.Skyfall != null) e.Skyfall.SetShown(shown);", tick);
            Assert.Contains("if (e.ShapeWire != null) e.ShapeWire.SetShown(shown);", tick);

            // 宿主销毁连带（子节点/宿主组件）；字段清空
            string destroy = SourceLockKit.ExtractMethodBody(area, "private static void DestroyHost(RemoteZoneEntry entry)");
            Assert.Contains("entry.Particles = null;", destroy);
            Assert.Contains("entry.Skyfall = null;", destroy);
            Assert.Contains("entry.ShapeWire = null;", destroy);

            // 圆心跟随：grow 每帧钉到 Follower（无新分配、零 catch）
            string growCls = SourceLockKit.ExtractBracedBlockAfter(area,
                "private sealed class DdRemoteChannelGrow : MonoBehaviour", "远端引导生长组件类体");
            string growUpdate = SourceLockKit.ExtractMethodBody(growCls, "void Update()");
            Assert.Contains("if (Follower != null) transform.position = Follower.position;", growUpdate);
            Assert.DoesNotContain("catch", growCls);
            Assert.DoesNotContain("new ", growUpdate);
        }

        [Fact]
        public void SourceLock_RemoteChannelShapeWire_IsPurePresentationWithMaterialCleanup()
        {
            string wire = ReadStripped("RemoteChannelShapeWire.cs");
            Assert.DoesNotContain("catch", wire);
            Assert.DoesNotContain("SkillHitScope", wire);
            Assert.DoesNotContain("CombatDamageApplier", wire);
            Assert.DoesNotContain("expireAt", wire);
            Assert.DoesNotContain("Invoke(", wire);
            Assert.DoesNotContain("CreatePrimitive", wire);
            Assert.DoesNotContain("RadiusMultiplier", wire);
            // 网格/材质/摆位与本地指示器同源（同一 ProcAssets 网格 + 线框材质 + Core 常量）
            Assert.Contains("ProcAssets.GetOrCreateConeSectorMesh(b)", wire);
            Assert.Contains("ProcAssets.GetOrCreateLineRibbonMesh()", wire);
            Assert.Contains("ProcAssets.GetRangeWireMaterial(wireColor)", wire);
            Assert.Contains("wireColor.a = ChannelRangeRules.OuterAlpha;", wire);
            Assert.Contains("AimFeedbackRules.LineCrossHalfSpan * AimFeedbackRules.LineYSquash * _b", wire);
            Assert.DoesNotContain("0.38f", wire);
            Assert.DoesNotContain("0.25f", wire);
            Assert.Contains("Destroy(_mat)", wire);

            string follow = SourceLockKit.ExtractBracedBlockAfter(wire,
                "public sealed class DdRemoteChannelFollow : MonoBehaviour", "远端引导跟人组件类体");
            Assert.Contains("if (Follower != null) transform.position = Follower.position;", follow);
            Assert.DoesNotContain("catch", follow);
        }

        // ==========================================================================================
        // ④ #37 陨石落地冲击环：单一放点 + Core 常量
        // ==========================================================================================

        [Fact]
        public void Core_MeteorLandingRingConstants()
        {
            Assert.Equal(6f, MeteorDescentRules.LandingRingRadiusMeters);
            Assert.Equal(0.6f, MeteorDescentRules.LandingRingSeconds);
            Assert.Equal("fire", MeteorDescentRules.LandingRingElement);
        }

        [Fact]
        public void SourceLock_MeteorLandingRing_SingleSpawnPointInIgnite()
        {
            string sync = ReadStripped("MeteorFireballSync.cs");
            string ignite = SourceLockKit.ExtractMethodBody(sync, "internal static void Ignite(GameObject fireball)");
            Assert.Contains("DdNovaRing.Spawn(fireball.transform.position,", ignite);
            Assert.Contains("SkillProjectiles.ElementColor(MeteorDescentRules.LandingRingElement),", ignite);
            Assert.Contains("MeteorDescentRules.LandingRingRadiusMeters, MeteorDescentRules.LandingRingSeconds);", ignite);
            // 必须在「连续屏震早退」之前（否则带 m_continous 的 prefab 会漏环）；且在收石之后
            int retire = ignite.IndexOf("RetireMeteorRock(smash)", StringComparison.Ordinal);
            int ring = ignite.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int earlyReturn = ignite.IndexOf("if (shaker == null || shaker.m_continous) return;", StringComparison.Ordinal);
            Assert.True(retire >= 0 && ring > retire && earlyReturn > ring, "冲击环必须落在收石之后、屏震早退之前");
            // 纯表现：不碰结算/网络面
            Assert.DoesNotContain("ZNetView", ignite);
            Assert.DoesNotContain("RPC_", ignite);

            // 本地端旧放点已删（防本地双环）
            string descent = ReadStripped("MeteorDescentRuntime.cs");
            Assert.DoesNotContain("DdNovaRing.Spawn(", descent);
            string landingFx = SourceLockKit.ExtractMethodBody(descent, "private void PlayLandingExplosion()");
            Assert.DoesNotContain("DdNovaRing.Spawn(", landingFx);
        }

        // ---------------- 辅助 ----------------

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }
    }
}
