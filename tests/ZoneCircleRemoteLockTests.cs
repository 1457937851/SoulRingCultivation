using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 远端（队友侧）旋转法阵 + 扩既有广播包两字段（Slice 4c）测试：
    ///   ① Core：元素归一化、外圈色消毒、扩字段在 HasZone 失效时清空；
    ///   ② 发送侧：DdPersistentZone → NoteLocalZoneSpawn 带元素 + 外圈色 → BuildRangePayload 写入载荷；
    ///   ③ 接收侧：PlayRemoteCastVisual 传新字段；RegisterRemoteZone 外圈/法阵改**青蓝简化版**（TeammateColor + SpawnTeammate）；
    ///   ④ 淡出三路径口径：End/Tick 淡出（FadeEntry）、刷新/退世界瞬删不淡出；
    ///   ⑤ [规格同步 · 远端青蓝简化] 远端只画类型骨架双层反向转 + 外圈环带（青蓝），无元素纹层/徽章/日月/粒子/天降、零 catch。
    /// 纯 Core 断言 + 源码锁（xUnit 不引 Unity 程序集）。
    /// </summary>
    public sealed class ZoneCircleRemoteLockTests
    {
        // ---------------- ① Core 新字段规则 ----------------

        [Fact]
        public void Core_ZoneElementNormalization_AndOuterRgbSanitize()
        {
            Assert.Equal("fire", SkillCastRangeRules.NormalizeZoneElement("fire"));
            Assert.Equal("frost", SkillCastRangeRules.NormalizeZoneElement(" frost "));
            Assert.Equal("lightning", SkillCastRangeRules.NormalizeZoneElement("lightning"));
            Assert.Equal("poison", SkillCastRangeRules.NormalizeZoneElement("poison"));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement(""));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement(null));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement("slash"));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement("FIRE"));

            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone,
                ZoneId = 5,
                ZoneDuration = 20f,
                ZoneCenter = new DdVec3(1f, 2f, 3f),
                ZoneRadius = 4f,
                ZoneElement = "fire",
                OuterRgb = 0x112233,
            };
            SkillCastRangeRules.Sanitize(p);
            Assert.True(p.HasZone);
            Assert.Equal("fire", p.ZoneElement);
            Assert.Equal(0x112233, p.OuterRgb);

            // 越界色/脏元素 ⇒ 回落缺省；HasZone 失效 ⇒ 新字段一并清空（不留幽灵数据）
            p.OuterRgb = 0x1000000;
            p.ZoneElement = "bad";
            SkillCastRangeRules.Sanitize(p);
            Assert.Equal(-1, p.OuterRgb);
            Assert.Equal("", p.ZoneElement);
            p.OuterRgb = 0x112233;
            p.ZoneElement = "fire";
            p.ZoneDuration = 0f;   // 非法时长 ⇒ HasZone 被清
            SkillCastRangeRules.Sanitize(p);
            Assert.False(p.HasZone);
            Assert.Equal("", p.ZoneElement);
            Assert.Equal(-1, p.OuterRgb);
        }

        // ---------------- ② 发送侧链路 ----------------

        [Fact]
        public void SourceLock_SenderCarriesZoneElementAndOuterRgb()
        {
            string comp = ReadStripped("SkillPrimitiveComponents.cs");
            Assert.Contains("string zoneElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);", comp);
            Assert.Contains("RemoteCastPayloadBuilder.NoteLocalZoneSpawn(ProbeSkillId, GetInstanceID(), transform.position, _radius, duration, zoneElement, _boundaryColor, _triggerOnEnter ? 1 : 0);", comp);

            string builder = ReadStripped("RemoteCastPayloadBuilder.cs");
            string note = SourceLockKit.ExtractMethodBody(builder,
                "public static void NoteLocalZoneSpawn(string skillId, int zoneId, Vector3 center, float radius, float duration,");
            Assert.Contains("Element = SkillCastRangeRules.NormalizeZoneElement(element),", note);
            Assert.Contains("OuterRgb = ToRgbInt(outerColor),", note);
            Assert.Contains("ZoneKind = SkillCastRangeRules.NormalizeZoneKind(zoneKind),", note);
            string build = SourceLockKit.ExtractMethodBody(builder, "public static SkillCastRangePayload BuildRangePayload(Player player, string skillId)");
            Assert.Contains("payload.ZoneElement = zone.Element;", build);
            Assert.Contains("payload.OuterRgb = zone.OuterRgb;", build);
            Assert.Contains("payload.ZoneKind = zone.ZoneKind;", build);
        }

        // ---------------- ③ 接收侧：外圈颜色 + 远端法阵 ----------------

        [Fact]
        public void SourceLock_RemoteRegisterSpawnsCircleAndUsesOuterColor()
        {
            string coop = ReadStripped("CoopSyncManager.cs");
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            Assert.Contains("SkillCastRangeRules.CanRenderZone(range)", play);
            Assert.Contains("SkillGovernanceConfig.ZoneBoundaryVisible()", play);
            Assert.Contains("range.ZoneElement", play);
            // Wave 1（#34/#33）：新增重载内传本机解析 preset、跟人布尔与 cone/line 形状；原字段实参不动
            Assert.Contains("range.ZoneRadius, range.ZoneDuration, color, range.ZoneElement, range.OuterRgb, range.ZoneKind,", play);
            Assert.Contains("preset, followCaster, channelShape ? range.LingerShape : AimShapeKind.None,", play);
            Assert.Contains("channelShape ? range.LingerB : 0f, range.YawDeg);", play);
            // Wave 1 #33：引导 cone/line 形状载体（借用余留形状段）；[规格同步 · 尘拍板去掉旧线框余留]
            // 常规余留圈重放已删（负锁），引导形状载体仍由下方引导域线框重建。
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", play);
            Assert.Contains("bool channelShape = RemoteChannelVisualRules.IsChannelShapeCarrier(range);", play);

            string area = ReadStripped("RemoteCastAreaRuntime.cs");
            Assert.False(string.IsNullOrEmpty(area));
            Assert.DoesNotContain("catch", area);
            // [规格同步 · 远端青蓝简化] 远端只画骨架双层 + 外圈环带（全部青蓝）：无粒子/无天降、
            // 不再消费载荷 element/outerRgb 作画；外圈与法阵均改青蓝常量。
            string register = SourceLockKit.ExtractMethodBody(area,
                "string preset, bool followCaster, AimShapeKind shapeKind, float shapeB, float yawDeg)");
            Assert.DoesNotContain("ZoneCircleParticles", register);
            Assert.DoesNotContain("DdSkyfallVfx", register);
            Assert.Contains("Color teammateColor = new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f);", register);
            Assert.Contains("DdZoneBoundaryVfx.Spawn(host.transform, radius, teammateColor);", register);
            Assert.Contains("ZoneCircleVfx.SpawnTeammate(host.transform, radius, circleKind);", register);
            Assert.DoesNotContain("ZoneCircleVfx.Spawn(host.transform, radius, circleKind", register);
            Assert.DoesNotContain("DdZoneBoundaryVfx.Spawn(host.transform, radius, outerColor)", register);
            Assert.DoesNotContain("NormalizeZoneElement(element)", register);
            // 10 参签名锁保住（新增重载，不改旧签名）
            Assert.Contains("string element, int outerRgb, int zoneKind)", area);
            // 同宿主挂远端法阵：按 ZoneKind 选骨架族（Core 单源映射）；远端样式由 SpawnTeammate 决定青蓝简化
            Assert.Contains("string circleKind = SkillCastRangeRules.ZoneCircleKindOf(zoneKind);", register);
            Assert.Contains("Circle = circle,", register);
            // 刷新旧条目瞬换不淡出
            Assert.Contains("DestroyEntry(key, old);", register);
            Assert.DoesNotContain("FadeEntry(key, old)", register);
        }

        [Fact]
        public void SourceLock_SpawnTeammate_IsCyanSimplified_LocalSpawnUnaffected()
        {
            // [规格同步 · 远端青蓝简化] 队友端只骨架双层（zone/trap/channel 分骨架）+ 青蓝 tint；
            // 无元素纹层/无徽章/无日月/无粒子；channel 仍可 SetReveal 软边揭幕；本地 Spawn 保持全套不变。
            string zone = ReadStripped("ZoneCircleVfx.cs");
            string mate = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx SpawnTeammate(Transform host, float radius, string kind)");
            Assert.Contains("string skeletonKey = ZoneCircleRules.SkeletonKey(kind);", mate);
            Assert.Contains("new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f)", mate);
            Assert.Contains("c._tintSkeleton = WithAlpha(teammateColor, ZoneCircleRules.SkeletonAlpha);", mate);
            Assert.Contains("c.ProbeHasSunMoon = false;", mate);
            Assert.Contains("c.ProbeEmblemKey = \"\";", mate);
            Assert.Contains("c.ProbeElementOverlayKey = \"\";", mate);
            Assert.Contains("c.ProbeLayerCount = 2;", mate);
            Assert.Contains("c._renderers = new[] { outerRenderer, innerRenderer };", mate);
            Assert.Contains("bool isChannel = string.Equals(kind, \"channel\", System.StringComparison.Ordinal);", mate);
            Assert.Contains("c._revealOuterMesh = BuildRevealRingMesh(out c._revealOuterColors);", mate);
            Assert.Contains("c._revealInnerMesh = BuildRevealRingMesh(out c._revealInnerColors);", mate);
            Assert.DoesNotContain("\"sun\"", mate);
            Assert.DoesNotContain("\"moon\"", mate);
            Assert.DoesNotContain("\"emblem\"", mate);
            Assert.DoesNotContain("\"element_overlay\"", mate);
            Assert.DoesNotContain("ZoneCircleRules.ElementOverlayKey", mate);

            // 本地 Spawn 仍保留全套（元素纹层/徽章/日月入口不回归）
            string local = SourceLockKit.ExtractMethodBody(zone,
                "public static ZoneCircleVfx Spawn(Transform host, float radius, string kind, string element)");
            Assert.Contains("ZoneCircleRules.ElementOverlayKey(element)", local);
            Assert.Contains("\"element_overlay\"", local);
            Assert.Contains("\"sun\"", local);
            Assert.Contains("\"emblem\"", local);
        }

        // ---------------- ④ 淡出三路径口径 ----------------

        [Fact]
        public void SourceLock_RemoteFadePaths_EndAndTickFade_RefreshAndExitNoFade()
        {
            string area = ReadStripped("RemoteCastAreaRuntime.cs");

            string end = SourceLockKit.ExtractMethodBody(area, "public static bool EndRemoteZone(");
            Assert.Contains("FadeEntry(key, entry);", end);
            Assert.DoesNotContain("DestroyEntry", end);   // 结束通知必须走淡出，不得瞬删

            string tick = SourceLockKit.ExtractMethodBody(area, "public static void Tick()");
            Assert.Contains("FadeEntry(deadKeys[i], e);", tick);
            Assert.Contains("if (e.Circle != null) e.Circle.SetShown(shown);", tick);
            Assert.Contains("if (e.Boundary != null) e.Boundary.SetShown(shown);", tick);
            Assert.Contains("DdEntityLifecycleRules.ShouldSuspend(", tick);
            Assert.Contains("ResetOnExitWorld();", tick);   // 退世界分支（ZNetScene == null）不淡出

            string fade = SourceLockKit.ExtractMethodBody(area, "private static void FadeEntry(string key, RemoteZoneEntry entry)");
            int beginAt = fade.IndexOf("entry.Circle.BeginFade()", StringComparison.Ordinal);
            int destroyAt = fade.IndexOf("DestroyHost(entry)", StringComparison.Ordinal);
            Assert.True(beginAt >= 0 && destroyAt > beginAt, "FadeEntry 必须先 BeginFade（脱离宿主）再销毁边界宿主");
            Assert.Contains("s_zones.Remove(key);", fade);

            string destroy = SourceLockKit.ExtractMethodBody(area, "private static void DestroyEntry(string key, RemoteZoneEntry entry)");
            Assert.DoesNotContain("BeginFade", destroy);
            Assert.Contains("DestroyHost(entry);", destroy);

            string reset = SourceLockKit.ExtractMethodBody(area, "public static void ResetOnExitWorld()");
            Assert.DoesNotContain("BeginFade", reset);   // 退世界不淡出，直接删
            Assert.Contains("UnityEngine.Object.Destroy(e.Host);", reset);
            Assert.Contains("s_zones.Clear();", reset);
        }

        // ---------------- ⑤ 引导远端（Slice 9b） ----------------

        [Fact]
        public void SourceLock_ChannelStartNotesPendingZoneKindChannel()
        {
            string sp = ReadStripped("SkillProjectiles.cs");
            string prim = SourceLockKit.ExtractMethodBody(sp, "public static void BeginPrimitiveChannel(SkillExecutionContext ctx)");
            string swords = SourceLockKit.ExtractMethodBody(sp, "public static void BeginChargedSwordsFromContext(SkillExecutionContext ctx)");
            foreach (string mount in new[] { prim, swords })
            {
                Assert.Contains("Color outerColor = ResolveChannelOuterRingColor(ctx, channelColor);", mount);
                Assert.Contains("string element = ResolveChannelCircleElement(ctx);", mount);
                Assert.Contains("NoteChannelRemoteZone(", mount);
            }
            Assert.Contains("NoteChannelRemoteZone(comp, ctx, outerColor, element);", prim);
            Assert.Contains("NoteChannelRemoteZone(c, ctx, outerColor, element);", swords);

            string note = SourceLockKit.ExtractMethodBody(sp,
                "private static void NoteChannelRemoteZone(DdChannelBase channel, SkillExecutionContext ctx, Color outerColor, string element)");
            Assert.Contains("if (ctx.Caster != Player.m_localPlayer) return;", note);
            // [规格同步 · Wave 1 #33] 旧锁 Assert.Contains("geo.Shape.Kind != AimShapeKind.Circle", note) 已反转：
            // 尘拍板 Wave 1 扩成 Circle/Cone/Line 都登记（旧代码是 != Circle ⇒ return）。新钉：
            Assert.DoesNotContain("geo.Shape.Kind != AimShapeKind.Circle", note);
            Assert.Contains("if (kind != AimShapeKind.Circle && kind != AimShapeKind.Cone && kind != AimShapeKind.Line) return;", note);
            Assert.Contains("shapeKind = AimShapeKind.Cone;", note);
            Assert.Contains("shapeKind = AimShapeKind.Line;", note);
            Assert.Contains("AimFeedbackRules.ProjectionDepthOf(geo.Shape, aimDistance)", note);
            Assert.Contains("AimAnchorKind.AimPoint", note);
            Assert.Contains("channel.TryGetChannelAimPoint(out aim)", note);
            Assert.Contains("float duration = channel.ChannelMaxDuration;", note);
            Assert.Contains("RemoteCastPayloadBuilder.NoteLocalZoneSpawn(ctx.Plan.SkillId, zoneId, center, radius, duration,", note);
            Assert.Contains("element, outerColor, SkillCastRangeRules.ZoneKindChannel, shapeKind, radius, shapeB);", note);
            Assert.Contains("channel.NoteRemoteZoneBroadcast(ctx.Plan.SkillId, zoneId);", note);
        }

        [Fact]
        public void SourceLock_ChannelEndNotifiesRemoteOnce_WithGuard()
        {
            string sp = ReadStripped("SkillProjectiles.cs");
            Assert.Contains("private int _remoteZoneId;", sp);
            Assert.Contains("private bool _remoteZoneEndSent;", sp);
            string noteStart = SourceLockKit.ExtractMethodBody(sp, "internal void NoteRemoteZoneBroadcast(string skillId, int zoneId)");
            Assert.Contains("_remoteZoneId = zoneId;", noteStart);
            Assert.Contains("_remoteZoneSkillId = skillId ?? \"\";", noteStart);
            string end = SourceLockKit.ExtractMethodBody(sp, "internal void NotifyRemoteZoneEnd()");
            Assert.Contains("if (_remoteZoneId == 0 || _remoteZoneEndSent) return;", end);
            Assert.Contains("_remoteZoneEndSent = true;", end);
            Assert.Contains("CoopSyncManager.SendRemoteZoneEnd(player, _remoteZoneSkillId, _remoteZoneId);", end);
            Assert.Contains("NotifyRemoteZoneEnd();", SourceLockKit.ExtractMethodBody(sp, "public virtual void Release()"));
            Assert.Contains("NotifyRemoteZoneEnd();", SourceLockKit.ExtractMethodBody(sp, "public virtual void Cancel()"));
            // [审察 B2] 兜底改在宿主组件自身 DdChannelBase.OnDestroy（this 必活），不再依靠子指示器 OnDestroy 里判 _host。
            string channelDestroy = SourceLockKit.ExtractMethodBody(sp, "protected virtual void OnDestroy()");
            Assert.Contains("NotifyRemoteZoneEnd();", channelDestroy);
            Assert.Contains("protected override void OnDestroy()", sp);
            Assert.Contains("base.OnDestroy();", sp);
            string ind = ReadStripped("ChannelRangeVfx.cs");
            Assert.DoesNotContain("_host.NotifyRemoteZoneEnd", ind);
            string indDestroy = SourceLockKit.ExtractMethodBody(ind, "void OnDestroy()");
            Assert.Contains("_circle.BeginFade()", indDestroy);
        }

        [Fact]
        public void SourceLock_RemoteChannelStartsAtZeroAndGrowsPerFrame()
        {
            string area = ReadStripped("RemoteCastAreaRuntime.cs");
            string register = SourceLockKit.ExtractMethodBody(area,
                "string preset, bool followCaster, AimShapeKind shapeKind, float shapeB, float yawDeg)");
            Assert.Contains("string circleKind = SkillCastRangeRules.ZoneCircleKindOf(zoneKind);", register);
            Assert.Contains("zoneKindNormalized == SkillCastRangeRules.ZoneKindChannel", register);
            // [规格同步 · 引导改径向软边揭幕] 远端引导初始化改 SetReveal(0)（不缩放）
            Assert.Contains("circle.SetReveal(0f);", register);
            Assert.DoesNotContain("SetScaleFactor", register);
            Assert.Contains("circle.SetAlpha(ZoneCircleRules.ChannelCircleFadeInMinAlpha);", register);
            Assert.Contains("var grow = host.AddComponent<DdRemoteChannelGrow>();", register);
            Assert.Contains("grow.Duration = safeDuration;", register);
            // Wave 1 #33：引导圆心跟随（grow.Follower 由 followCaster 驱动；宿主跟人组件在下方挂）
            Assert.Contains("grow.Follower = followCaster ? caster.transform : null;", register);
            Assert.Contains("var follow = host.AddComponent<DdRemoteChannelFollow>();", register);

            string growCls = SourceLockKit.ExtractBracedBlockAfter(area,
                "private sealed class DdRemoteChannelGrow : MonoBehaviour", "远端引导生长组件类体");
            string growUpdate = SourceLockKit.ExtractMethodBody(growCls, "void Update()");
            Assert.Contains("float progress = Duration > 0f ? (Time.time - SpawnAt) / Duration : 1f;", growUpdate);
            Assert.Contains("float grow = ZoneCircleRules.ScaleForProgress(progress);", growUpdate);
            // [规格同步 · 引导改径向软边揭幕] 远端引导每帧改 SetReveal(grow)（不缩放）
            Assert.Contains("Circle.SetReveal(grow);", growUpdate);
            Assert.DoesNotContain("SetScaleFactor", growUpdate);
            Assert.Contains("Circle.SetAlpha(ZoneCircleRules.ChannelCircleFadeInMinAlpha + (1f - ZoneCircleRules.ChannelCircleFadeInMinAlpha) * grow);", growUpdate);
            Assert.DoesNotContain("catch", growCls);
            Assert.DoesNotContain("new ", growUpdate);   // 每帧零分配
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
