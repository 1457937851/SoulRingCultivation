using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A02（联机视觉 Tier 1 收窄版）：ex 载荷扩展段编解码 / 消毒 / 生命周期纯规则 / 自收守卫。
    /// 全部纯 Core、无 Unity 依赖，xUnit 直测。
    /// </summary>
    public sealed class SkillCastRangePayloadTests
    {
        private static SkillCastRangePayload FullPayload()
        {
            return new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
                        SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger |
                        SkillCastRangeFlags.HasZone,
                Impact = new DdVec3(12.5f, -3.25f, 7.75f),
                YawDeg = 137.5f,
                Radius = 8f,
                Angle = 75f,
                Length = 25f,
                WuhunId = "B05",
                LingerSeconds = 1.8f,
                LingerShape = AimShapeKind.Circle,
                LingerPos = new DdVec3(12.5f, -3.25f, 7.75f),
                LingerA = 8f,
                LingerB = 0f,
                ZoneId = 424242,
                ZoneDuration = 30f,
                ZoneCenter = new DdVec3(-1.5f, 4.25f, 9.75f),
                ZoneRadius = 6f,
                VfxRgb = 0x20C0FF,
                // Slice 4c：扩既有广播包 2 新字段（元素 wire 串 + 外圈年份色 0xRRGGBB）；Slice 9a：+ZoneKind（1=陷阱）
                ZoneElement = "fire",
                OuterRgb = 0xCC8833,
                ZoneKind = 1,
                // 立体范围特效远端：第 34 段 Element（四元素小写 wire 串）
                Element = "frost",
            };
        }

        [Fact]
        public void SerializeCast_RoundTripsCastGeometryLingerAndZone()
        {
            string wire = SkillCastVisualExCodec.SerializeCast("B05_A04a", true, 7, 4, FullPayload());
            // Slice 4c：FieldCount 29 → 31；Slice 9a：31 → 32（追加 zoneKind）；A-1：32 → 33（追加 vfxPreset；
            // 规格同步 · 立体范围特效远端：33 → 34（追加 Element；旧字段顺序/语义不动）
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            Assert.Equal(SkillCastVisualExCodec.FieldCount, wire.Split('\t').Length);

            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.Equal(SkillCastVisualEventKind.Cast, packet.EventKind);
            Assert.Equal("B05_A04a", packet.SkillId);
            Assert.True(packet.TrueBody);
            Assert.Equal(7, packet.Order);
            Assert.Equal(4, packet.Slot);

            SkillCastRangePayload r = packet.Range;
            Assert.True(r.HasCastGeometry);
            Assert.True(r.DirectionalLine);
            Assert.True(r.HasObstacleHook);
            Assert.True(r.HasLinger);
            Assert.True(r.HasZone);
            Assert.Equal(12.5f, r.Impact.X, 4);
            Assert.Equal(-3.25f, r.Impact.Y, 4);
            Assert.Equal(7.75f, r.Impact.Z, 4);
            Assert.Equal(137.5f, r.YawDeg, 4);
            Assert.Equal(8f, r.Radius, 4);
            Assert.Equal(75f, r.Angle, 4);
            Assert.Equal(25f, r.Length, 4);
            Assert.Equal("B05", r.WuhunId);
            Assert.Equal(1.8f, r.LingerSeconds, 4);
            Assert.Equal(AimShapeKind.Circle, r.LingerShape);
            Assert.Equal(12.5f, r.LingerPos.X, 4);
            Assert.Equal(-3.25f, r.LingerPos.Y, 4);
            Assert.Equal(7.75f, r.LingerPos.Z, 4);
            Assert.Equal(8f, r.LingerA, 4);
            Assert.Equal(0f, r.LingerB, 4);
            Assert.Equal(424242, r.ZoneId);
            Assert.Equal(30f, r.ZoneDuration, 4);
            Assert.Equal(-1.5f, r.ZoneCenter.X, 4);
            Assert.Equal(4.25f, r.ZoneCenter.Y, 4);
            Assert.Equal(9.75f, r.ZoneCenter.Z, 4);
            Assert.Equal(6f, r.ZoneRadius, 4);
            Assert.Equal(0x20C0FF, r.VfxRgb);
            Assert.Equal("fire", r.ZoneElement);
            Assert.Equal(0xCC8833, r.OuterRgb);
            Assert.Equal(1, r.ZoneKind);
            Assert.Equal("frost", r.Element);
        }

        [Fact]
        public void SerializeCast_RoundTripsConeAndLineLingerShapes()
        {
            var cone = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.HasLinger,
                Impact = new DdVec3(1f, 2f, 3f),
                Radius = 5.5f,
                Angle = 80f,
                Length = 5.5f,
                YawDeg = 245.25f,
                LingerShape = AimShapeKind.Cone,
                LingerPos = new DdVec3(1f, 2f, 3f),
                LingerA = 5.5f,
                LingerB = 80f,
                LingerSeconds = 1.8f,
            };
            SkillCastVisualPacket p1;
            string e1;
            Assert.True(SkillCastVisualExCodec.TryParse(
                SkillCastVisualExCodec.SerializeCast("X", false, 1, 1, cone), out p1, out e1), e1);
            Assert.Equal(AimShapeKind.Cone, p1.Range.LingerShape);
            Assert.Equal(5.5f, p1.Range.LingerA, 4);
            Assert.Equal(80f, p1.Range.LingerB, 4);
            Assert.Equal(245.25f, p1.Range.YawDeg, 4);

            var line = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.HasLinger,
                Impact = new DdVec3(0f, 0f, 0f),
                Radius = 14f,
                Angle = 80f,
                Length = 14f,
                YawDeg = 0f,
                LingerShape = AimShapeKind.Line,
                LingerPos = new DdVec3(0f, 0f, 0f),
                LingerA = 14f,
                LingerB = 1.2f,
                LingerSeconds = 1.8f,
            };
            SkillCastVisualPacket p2;
            string e2;
            Assert.True(SkillCastVisualExCodec.TryParse(
                SkillCastVisualExCodec.SerializeCast("X", false, 1, 1, line), out p2, out e2), e2);
            Assert.Equal(AimShapeKind.Line, p2.Range.LingerShape);
            Assert.Equal(14f, p2.Range.LingerA, 4);
            Assert.Equal(1.2f, p2.Range.LingerB, 4);
        }

        [Fact]
        public void SerializeAreaEnd_RoundTripsZoneIdOnly()
        {
            string wire = SkillCastVisualExCodec.SerializeAreaEnd("B05_A04a", 991122);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            Assert.Equal(SkillCastVisualEventKind.AreaEnd, packet.EventKind);
            Assert.Equal("B05_A04a", packet.SkillId);
            Assert.True(packet.Range.HasZone);
            Assert.Equal(991122, packet.Range.ZoneId);
            // Slice 4c：结束事件不带新法阵字段（元素空 + 外圈 -1 缺省）
            Assert.Equal("", packet.Range.ZoneElement);
            Assert.Equal(-1, packet.Range.OuterRgb);
            // 结束事件不得混带可画几何/圈
            Assert.False(packet.Range.HasCastGeometry);
            Assert.False(packet.Range.HasLinger);
            Assert.False(SkillCastRangeRules.CanRenderZone(packet.Range));
            Assert.False(SkillCastRangeRules.CanRenderLinger(packet.Range));
        }

        [Fact]
        public void LegacyFiveSegmentWire_ParsesWithAllExtensionDisabled()
        {
            // 旧式 5 段报文（本改动前线上格式）必须照收：扩展段全缺省、不抛、所有圈标志为假
            string legacy = SkillCastVisualPayload.Serialize("CUST_A", true, 3, 5);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(legacy, out packet, out error), error);
            Assert.Equal(SkillCastVisualEventKind.Cast, packet.EventKind);
            Assert.Equal("CUST_A", packet.SkillId);
            Assert.True(packet.TrueBody);
            Assert.Equal(3, packet.Order);
            Assert.Equal(5, packet.Slot);
            Assert.False(packet.Range.HasCastGeometry);
            Assert.False(packet.Range.DirectionalLine);
            Assert.False(packet.Range.HasObstacleHook);
            Assert.False(packet.Range.HasLinger);
            Assert.False(packet.Range.HasZone);
            Assert.Equal(0f, packet.Range.Radius);
            Assert.Equal(0f, packet.Range.Angle);
            Assert.Equal(0f, packet.Range.Length);
            Assert.Equal("", packet.Range.WuhunId);
            Assert.Equal(0f, packet.Range.LingerSeconds);
            Assert.Equal(AimShapeKind.None, packet.Range.LingerShape);
            Assert.Equal(-1, packet.Range.VfxRgb);
            Assert.Equal("", packet.Range.ZoneElement);
            Assert.Equal(-1, packet.Range.OuterRgb);
            Assert.Equal(0, packet.Range.ZoneKind);
            Assert.False(SkillCastRangeRules.CanRenderLinger(packet.Range));
            Assert.False(SkillCastRangeRules.CanRenderZone(packet.Range));
        }

        [Fact]
        public void Legacy29FieldWire_DefaultsNewZoneFieldsWithoutReject()
        {
            // Slice 4c：旧 1.0.3 时代的 29 字段扩展包（无 zoneElement/outerRgb）；Slice 9a：也无 zoneKind
            string wire32 = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, FullPayload());
            string[] parts = wire32.Split('\t');
            Assert.Equal(SkillCastVisualExCodec.FieldCount, parts.Length);
            string wire29 = string.Join("\t", parts, 0, 29);
            Assert.Equal(29, wire29.Split('\t').Length);

            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire29, out packet, out error), error);
            Assert.True(packet.Range.HasZone);
            Assert.Equal(424242, packet.Range.ZoneId);
            Assert.Equal(6f, packet.Range.ZoneRadius, 4);
            Assert.Equal("", packet.Range.ZoneElement);
            Assert.Equal(-1, packet.Range.OuterRgb);
            Assert.Equal(0, packet.Range.ZoneKind);
            Assert.True(SkillCastRangeRules.CanRenderZone(packet.Range));
        }

        [Fact]
        public void Legacy31FieldWire_DefaultsZoneKindToZone()
        {
            // Slice 9a：旧 31 字段包（无 zoneKind）新端照收，ZoneKind 越界回落 0 = 领域（行为不变）
            string wire32 = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, FullPayload());
            string[] parts = wire32.Split('\t');
            Assert.Equal(SkillCastVisualExCodec.FieldCount, parts.Length);
            string wire31 = string.Join("\t", parts, 0, 31);
            Assert.Equal(31, wire31.Split('\t').Length);

            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire31, out packet, out error), error);
            Assert.True(packet.Range.HasZone);
            Assert.Equal("fire", packet.Range.ZoneElement);
            Assert.Equal(0xCC8833, packet.Range.OuterRgb);
            Assert.Equal(0, packet.Range.ZoneKind);
            Assert.True(SkillCastRangeRules.CanRenderZone(packet.Range));
        }

        [Fact]
        public void ZoneKind_RoundTripsAllKinds_AndInvalidCleansToZone()
        {
            // 0=领域 / 1=陷阱 / 2=引导 往返
            foreach (int kind in new[] { 0, 1, 2 })
            {
                var p = FullPayload();
                p.ZoneKind = kind;
                string wire = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, p);
                SkillCastVisualPacket parsed;
                string err;
                Assert.True(SkillCastVisualExCodec.TryParse(wire, out parsed, out err), err);
                Assert.Equal(kind, parsed.Range.ZoneKind);
                Assert.Equal(kind, SkillCastRangeRules.NormalizeZoneKind(kind));
            }
            // 非法值清洗（Sanitize / 解析手改 / !HasZone 清空）
            var bad = FullPayload();
            bad.ZoneKind = 99;
            SkillCastRangeRules.Sanitize(bad);
            Assert.Equal(0, bad.ZoneKind);
            bad.ZoneKind = -1;
            SkillCastRangeRules.Sanitize(bad);
            Assert.Equal(0, bad.ZoneKind);
            string wire32 = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, FullPayload());
            string[] parts = wire32.Split('\t');
            parts[31] = "7";
            SkillCastVisualPacket p7;
            string e7;
            Assert.True(SkillCastVisualExCodec.TryParse(string.Join("\t", parts), out p7, out e7), e7);
            Assert.Equal(0, p7.Range.ZoneKind);
            bad = FullPayload();
            bad.ZoneKind = 2;
            bad.ZoneDuration = 0f;   // 非法时长 ⇒ HasZone 清，ZoneKind 一并归 0
            SkillCastRangeRules.Sanitize(bad);
            Assert.False(bad.HasZone);
            Assert.Equal(0, bad.ZoneKind);
            // ZoneKind → 骨架族映射单源
            Assert.Equal("zone", SkillCastRangeRules.ZoneCircleKindOf(0));
            Assert.Equal("trap", SkillCastRangeRules.ZoneCircleKindOf(1));
            Assert.Equal("channel", SkillCastRangeRules.ZoneCircleKindOf(2));
            Assert.Equal("zone", SkillCastRangeRules.ZoneCircleKindOf(99));
        }

        [Fact]
        public void NewZoneFields_AreSanitizedOnParseAndSerialize()
        {
            // 序列化消毒：非法元素串（含分隔符/大写/未知名）⇒ 归一为空；越界颜色 ⇒ -1
            var bad = FullPayload();
            bad.ZoneElement = "FIRE\tPWN";
            bad.OuterRgb = 0x1234567;   // > 0xFFFFFF
            string wire = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, bad);
            SkillCastVisualPacket p1;
            string e1;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out p1, out e1), e1);
            Assert.Equal("", p1.Range.ZoneElement);
            Assert.Equal(-1, p1.Range.OuterRgb);
            Assert.True(p1.Range.HasZone);

            // 解析消毒：手改包元素合法保留、越界色回落 -1
            string[] parts = wire.Split('\t');
            parts[29] = "lightning";
            parts[30] = "16777216";
            SkillCastVisualPacket p2;
            string e2;
            Assert.True(SkillCastVisualExCodec.TryParse(string.Join("\t", parts), out p2, out e2), e2);
            Assert.Equal("lightning", p2.Range.ZoneElement);
            Assert.Equal(-1, p2.Range.OuterRgb);
            Assert.Equal("fire", SkillCastRangeRules.NormalizeZoneElement("fire"));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement("slash"));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement("Poison"));
            Assert.Equal("", SkillCastRangeRules.NormalizeZoneElement(null));
        }

        [Fact]
        public void TruncatedAndMalformedExtensions_FallBackToDefaultsWithoutThrow()
        {
            string full = SkillCastVisualExCodec.SerializeCast("CUST_A", false, 1, 2, FullPayload());
            string[] parts = full.Split('\t');

            // ① 截断在扩展段中间（只到 flags 后第一个坐标）⇒ 缺失字段回落缺省，不抛
            string truncated = string.Join("\t", parts, 0, 8);
            SkillCastVisualPacket p1;
            string e1;
            Assert.True(SkillCastVisualExCodec.TryParse(truncated, out p1, out e1), e1);
            Assert.False(p1.Range.HasLinger);
            Assert.False(p1.Range.HasZone);
            Assert.Equal(0f, p1.Range.LingerSeconds);

            // ② 非法数字/NaN/Infinity 一律回落缺省，绝不抛（含 IsFinite=false 的哨兵）
            parts[7] = "NaN";
            parts[11] = "Infinity";
            parts[15] = "not-a-number";
            parts[22] = "abc";
            parts[27] = "-5";
            string malformed = string.Join("\t", parts);
            SkillCastVisualPacket p2;
            string e2;
            Assert.True(SkillCastVisualExCodec.TryParse(malformed, out p2, out e2), e2);
            Assert.False(p2.Range.HasCastGeometry);
            Assert.Equal(0f, p2.Range.Impact.X);
            Assert.False(p2.Range.HasZone);
            Assert.Equal(0, p2.Range.ZoneId);

            // ③ 多余未知尾字段（未来版本加了字段）忽略即可，不抛
            SkillCastVisualPacket p3;
            string e3;
            Assert.True(SkillCastVisualExCodec.TryParse(full + "\tFUTURE\t1", out p3, out e3), e3);
            Assert.Equal("CUST_A", p3.SkillId);
        }

        [Fact]
        public void TryParse_KeepsLegacyFrontSegmentValidation()
        {
            SkillCastVisualPacket packet;
            string error;
            Assert.False(SkillCastVisualExCodec.TryParse("ddcastvis9\tA\t0\t1\t1", out packet, out error));
            Assert.Contains("版本", error);
            Assert.False(SkillCastVisualExCodec.TryParse("ddcastvis1\tA\t0\t1", out packet, out error));
            Assert.Contains("段数", error);
            Assert.False(SkillCastVisualExCodec.TryParse("ddcastvis1\t\t0\t1\t1", out packet, out error));
            Assert.Contains("skill_id", error);
            Assert.False(SkillCastVisualExCodec.TryParse("ddcastvis1\tA\t2\t1\t1", out packet, out error));
            Assert.Contains("真身", error);
            Assert.False(SkillCastVisualExCodec.TryParse("", out packet, out error));
        }

        [Fact]
        public void FlagsDecideValidity_UnusedComponentsAreClearedAndNotRenderable()
        {
            // 无标志位（默认对象）：即使数值被塞满也不得被当成有效几何/圈
            var noFlags = new SkillCastRangePayload
            {
                Impact = new DdVec3(1f, 2f, 3f),
                Radius = 8f,
                Angle = 90f,
                Length = 10f,
                LingerSeconds = 1.8f,
                LingerShape = AimShapeKind.Circle,
                LingerA = 8f,
                ZoneDuration = 30f,
                ZoneRadius = 6f,
                ZoneId = 1,
            };
            SkillCastRangeRules.Sanitize(noFlags);
            Assert.False(noFlags.HasCastGeometry);
            Assert.False(noFlags.HasLinger);
            Assert.False(noFlags.HasZone);
            Assert.Equal(0f, noFlags.LingerSeconds);
            Assert.Equal(AimShapeKind.None, noFlags.LingerShape);
            Assert.False(SkillCastRangeRules.CanRenderLinger(noFlags));
            Assert.False(SkillCastRangeRules.CanRenderZone(noFlags));

            // 标志位说要画，但关键数值非法 ⇒ 标志位被清掉（fail-closed）
            var badLinger = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasLinger,
                LingerShape = AimShapeKind.None,
                LingerSeconds = 1.8f,
                LingerA = 5f,
            };
            SkillCastRangeRules.Sanitize(badLinger);
            Assert.False(badLinger.HasLinger);

            var zeroRadiusCircle = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasLinger,
                LingerShape = AimShapeKind.Circle,
                LingerSeconds = 1.8f,
                LingerA = 0f,
            };
            SkillCastRangeRules.Sanitize(zeroRadiusCircle);
            Assert.False(zeroRadiusCircle.HasLinger);

            var badGeometry = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine | SkillCastRangeFlags.HasObstacleHook,
                Impact = new DdVec3(1f, 2f, 3f),
                YawDeg = 10f,
                Radius = 0f,        // 非法：半径 0
                Angle = 90f,
                Length = 10f,
            };
            SkillCastRangeRules.Sanitize(badGeometry);
            Assert.False(badGeometry.HasCastGeometry);
            Assert.False(badGeometry.DirectionalLine);
            Assert.False(badGeometry.HasObstacleHook);
        }

        [Fact]
        public void LingerDurationZeroOrNegative_NeverRenderable()
        {
            Assert.Equal(0f, SkillCastRangeRules.SanitizeLingerSeconds(0f));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeLingerSeconds(-1f));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeLingerSeconds(float.NaN));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeLingerSeconds(float.PositiveInfinity));
            Assert.Equal(RangeVfxBudgetRules.LingerMinSeconds, SkillCastRangeRules.SanitizeLingerSeconds(0.01f));
            Assert.Equal(RangeVfxBudgetRules.LingerMaxSeconds, SkillCastRangeRules.SanitizeLingerSeconds(999f));
            Assert.Equal(1.8f, SkillCastRangeRules.SanitizeLingerSeconds(1.8f));

            foreach (float bad in new[] { 0f, -3f, float.NaN, float.PositiveInfinity })
            {
                var p = new SkillCastRangePayload
                {
                    Flags = SkillCastRangeFlags.HasLinger,
                    LingerShape = AimShapeKind.Circle,
                    LingerPos = new DdVec3(1f, 2f, 3f),
                    LingerA = 8f,
                    LingerSeconds = bad,
                };
                SkillCastRangeRules.Sanitize(p);
                Assert.False(p.HasLinger);
                Assert.False(SkillCastRangeRules.CanRenderLinger(p));
            }
        }

        [Fact]
        public void ZoneDurationZeroOrNegative_NeverRenderable()
        {
            // 0=本地无限存续哨兵，远端一律不画；负/NaN 同理；上限收敛到 MaxZoneDurationSeconds
            Assert.Equal(0f, SkillCastRangeRules.SanitizeZoneDuration(0f));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeZoneDuration(-1f));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeZoneDuration(float.NaN));
            Assert.Equal(0f, SkillCastRangeRules.SanitizeZoneDuration(float.PositiveInfinity));
            Assert.Equal(30f, SkillCastRangeRules.SanitizeZoneDuration(30f));
            Assert.Equal(SkillCastRangeRules.MaxZoneDurationSeconds,
                SkillCastRangeRules.SanitizeZoneDuration(SkillCastRangeRules.MaxZoneDurationSeconds + 50f));

            foreach (float bad in new[] { 0f, -2f, float.NaN })
            {
                var p = new SkillCastRangePayload
                {
                    Flags = SkillCastRangeFlags.HasZone,
                    ZoneId = 7,
                    ZoneCenter = new DdVec3(1f, 2f, 3f),
                    ZoneRadius = 6f,
                    ZoneDuration = bad,
                };
                SkillCastRangeRules.Sanitize(p);
                Assert.False(p.HasZone);
                Assert.False(SkillCastRangeRules.CanRenderZone(p));
                Assert.Equal(0, p.ZoneId);
            }
        }

        [Fact]
        public void ZoneLifecycle_ExpiresOnTime_ClearsOnCasterGoneOrDead()
        {
            // 存活窗口内：不销毁
            Assert.False(SkillCastRangeRules.ZoneShouldDespawn(100f, 90f, 30f, false));
            // 到期：销毁
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(120f, 90f, 30f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(120.01f, 90f, 30f, false));
            // 提前结束（施法者断线/离开视野/死亡）：立刻销毁
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, 30f, true));
            // 非法时长/时间：fail-closed，绝不残留
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, 0f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, -5f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, float.NaN, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(float.NaN, 90f, 30f, false));
        }

        [Fact]
        public void AreaEndMatches_RequiresSameSenderAndNonZeroZoneId()
        {
            Assert.True(SkillCastRangeRules.AreaEndMatches(11, 77, 11, 77));
            Assert.False(SkillCastRangeRules.AreaEndMatches(12, 77, 11, 77));
            Assert.False(SkillCastRangeRules.AreaEndMatches(11, 78, 11, 77));
            Assert.False(SkillCastRangeRules.AreaEndMatches(11, 0, 11, 0));
        }

        [Fact]
        public void ShouldApplyRemoteCast_NeverReplaysForLocalCaster()
        {
            Assert.False(SkillCastRangeRules.ShouldApplyRemoteCast(true, true, false));   // 本机不重播
            Assert.False(SkillCastRangeRules.ShouldApplyRemoteCast(false, false, false)); // 找不到人
            Assert.False(SkillCastRangeRules.ShouldApplyRemoteCast(true, false, true));   // 死人
            Assert.True(SkillCastRangeRules.ShouldApplyRemoteCast(true, false, false));   // 正常远端施法
        }

        [Fact]
        public void LegacyFallbackConstants_KeepPreA02Values()
        {
            Assert.Equal(1.2f, SkillCastRangeRules.LegacyImpactForwardMeters);
            Assert.Equal(1.6f, SkillCastRangeRules.LegacyRadius);
            Assert.Equal(90f, SkillCastRangeRules.LegacyAngle);
            Assert.Equal(10f, SkillCastRangeRules.LegacyLength);
        }

        // ============================================================================================
        // B-1（F-08）：duration=0 无限存续开关域远端可见（ZoneUnbounded 位 + 严格 0 时长判据）
        // ============================================================================================

        [Fact]
        public void ZoneUnbounded_SanitizeKeepsStrictZeroDurationWithValidGeometry()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                ZoneId = 777,
                ZoneDuration = 0f,
                ZoneCenter = new DdVec3(1f, 2f, 3f),
                ZoneRadius = 5f,
                ZoneElement = "frost",
                OuterRgb = 0x445566,
                ZoneKind = 0,
            };
            SkillCastRangeRules.Sanitize(p);
            Assert.True(p.HasZone);
            Assert.True(p.HasZoneUnbounded);
            Assert.Equal(777, p.ZoneId);
            Assert.Equal(0f, p.ZoneDuration);
            Assert.Equal("frost", p.ZoneElement);
            Assert.Equal(0x445566, p.OuterRgb);
            Assert.Equal(0, p.ZoneKind);
            Assert.True(SkillCastRangeRules.CanRenderZone(p));
        }

        [Fact]
        public void ZoneUnbounded_InvalidIdentityGeometryOrDuration_NeverRenderable()
        {
            // ZoneId=0
            var noId = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                ZoneId = 0, ZoneDuration = 0f, ZoneCenter = new DdVec3(1f, 2f, 3f), ZoneRadius = 5f,
            };
            SkillCastRangeRules.Sanitize(noId);
            Assert.False(noId.HasZone);
            Assert.False(noId.HasZoneUnbounded);
            Assert.False(SkillCastRangeRules.CanRenderZone(noId));

            // radius <= 0 / NaN center
            foreach (float r in new[] { 0f, -1f, float.NaN })
            {
                var badR = new SkillCastRangePayload
                {
                    Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                    ZoneId = 9, ZoneDuration = 0f, ZoneCenter = new DdVec3(1f, 2f, 3f), ZoneRadius = r,
                };
                SkillCastRangeRules.Sanitize(badR);
                Assert.False(badR.HasZone);
                Assert.False(SkillCastRangeRules.CanRenderZone(badR));
            }
            var nanCenter = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                ZoneId = 9, ZoneDuration = 0f, ZoneCenter = new DdVec3(float.NaN, 0f, 0f), ZoneRadius = 5f,
            };
            SkillCastRangeRules.Sanitize(nanCenter);
            Assert.False(nanCenter.HasZone);
            Assert.False(SkillCastRangeRules.CanRenderZone(nanCenter));

            // duration = -1 / NaN（与严格 0 不符且非有限正时长）⇒ fail-closed 清 HasZone
            foreach (float d in new[] { -1f, float.NaN, float.PositiveInfinity })
            {
                var badD = new SkillCastRangePayload
                {
                    Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                    ZoneId = 9, ZoneDuration = d, ZoneCenter = new DdVec3(1f, 2f, 3f), ZoneRadius = 5f,
                };
                SkillCastRangeRules.Sanitize(badD);
                Assert.False(badD.HasZone);
                Assert.False(badD.HasZoneUnbounded);
                Assert.False(SkillCastRangeRules.CanRenderZone(badD));
            }
        }

        [Fact]
        public void ZoneUnbounded_WithPositiveFiniteDuration_DropsUnboundedBitAndKeepsFiniteZone()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                ZoneId = 42, ZoneDuration = 30f, ZoneCenter = new DdVec3(1f, 2f, 3f), ZoneRadius = 5f,
            };
            SkillCastRangeRules.Sanitize(p);
            Assert.True(p.HasZone);
            Assert.False(p.HasZoneUnbounded);
            Assert.Equal(30f, p.ZoneDuration);
            Assert.True(SkillCastRangeRules.CanRenderZone(p));
        }

        [Fact]
        public void ZoneUnbounded_RoundTrips34FieldWire_AndLegacy32FieldLacksPreset()
        {
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded,
                ZoneId = 5566, ZoneDuration = 0f, ZoneCenter = new DdVec3(-2f, 3f, 4f), ZoneRadius = 5f,
                ZoneElement = "lightning", OuterRgb = 0xABCDEF, ZoneKind = 0,
                VfxPreset = "zone",
            };
            string wire = SkillCastVisualExCodec.SerializeCast("W03_A02a", false, 1, 2, p);
            Assert.Equal(34, wire.Split('\t').Length);
            SkillCastVisualPacket packet;
            string error;
            Assert.True(SkillCastVisualExCodec.TryParse(wire, out packet, out error), error);
            SkillCastRangePayload r = packet.Range;
            Assert.True(r.HasZone);
            Assert.True(r.HasZoneUnbounded);
            Assert.Equal(0f, r.ZoneDuration);
            Assert.Equal(5566, r.ZoneId);
            Assert.Equal(5f, r.ZoneRadius, 4);
            Assert.Equal(-2f, r.ZoneCenter.X, 4);
            Assert.Equal("lightning", r.ZoneElement);
            Assert.Equal(0xABCDEF, r.OuterRgb);
            Assert.Equal(0, r.ZoneKind);
            Assert.Equal("zone", r.VfxPreset);
            Assert.True(SkillCastRangeRules.CanRenderZone(r));

            // 旧 32 段包（模拟旧端：flags 只可能有旧 5 位 + 截掉索引 32）：照收，无 ZoneUnbounded 位，
            // 缺 vfxPreset ⇒ 空串；duration=0 在旧语义下仍被 Sanitize 清掉（fail-closed）
            string[] parts = wire.Split('\t');
            int oldMask = (int)(SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
                SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger | SkillCastRangeFlags.HasZone);
            int rawFlags = int.Parse(parts[6], System.Globalization.CultureInfo.InvariantCulture);
            parts[6] = (rawFlags & oldMask).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string legacy32 = string.Join("\t", parts, 0, 32);
            SkillCastVisualPacket lp;
            string le;
            Assert.True(SkillCastVisualExCodec.TryParse(legacy32, out lp, out le), le);
            Assert.False(lp.Range.HasZoneUnbounded);
            Assert.False(lp.Range.HasZone);
            Assert.Equal("", lp.Range.VfxPreset);
        }

        [Fact]
        public void Element_Field34_RoundTripsSanitizesAndLegacyPacketsDefaultEmpty()
        {
            // 立体范围特效远端：第 34 段 Element（四元素小写 wire 串；空 = 中性/未知）
            foreach (string el in new[] { "fire", "frost", "lightning", "poison" })
            {
                var p = FullPayload();
                p.Element = el;
                string wire = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, p);
                Assert.Equal(34, wire.Split('\t').Length);
                SkillCastVisualPacket parsed;
                string err;
                Assert.True(SkillCastVisualExCodec.TryParse(wire, out parsed, out err), err);
                Assert.Equal(el, parsed.Range.Element);
            }

            // 越界/脏串清洗（序列化前消毒 + 解析时再洗）：大写/带分隔符/未知名/空白 一律归一为空串
            var bad = FullPayload();
            bad.Element = "FIRE\tPWN";
            string badWire = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, bad);
            SkillCastVisualPacket p1;
            string e1;
            Assert.True(SkillCastVisualExCodec.TryParse(badWire, out p1, out e1), e1);
            Assert.Equal("", p1.Range.Element);
            Assert.Equal("", SkillCastRangeRules.NormalizeCastElement("slash"));
            Assert.Equal("", SkillCastRangeRules.NormalizeCastElement("Poison"));
            Assert.Equal("", SkillCastRangeRules.NormalizeCastElement(null));
            Assert.Equal("fire", SkillCastRangeRules.NormalizeCastElement(" fire "));

            // 解析时手改越界索引 33 为脏值 ⇒ 归一为空；无 CastGeometry ⇒ Element 一并清空防幽灵
            string[] parts = badWire.Split('\t');
            parts[33] = "lightning";
            SkillCastVisualPacket p2;
            string e2;
            Assert.True(SkillCastVisualExCodec.TryParse(string.Join("\t", parts), out p2, out e2), e2);
            Assert.Equal("lightning", p2.Range.Element);
            parts[33] = "LIGHTNING";
            Assert.True(SkillCastVisualExCodec.TryParse(string.Join("\t", parts), out p2, out e2), e2);
            Assert.Equal("", p2.Range.Element);
            var noGeo = new SkillCastRangePayload { Flags = SkillCastRangeFlags.None, Element = "frost" };
            SkillCastRangeRules.Sanitize(noGeo);
            Assert.Equal("", noGeo.Element);

            // 旧 33 / 32 / 29 / 5 段包照收：Element 缺失 ⇒ 空串（远端中性微光幕），不拒收不崩
            string full = SkillCastVisualExCodec.SerializeCast("B05_A04a", false, 2, 3, FullPayload());
            string[] fullParts = full.Split('\t');
            Assert.Equal(34, fullParts.Length);
            foreach (int n in new[] { 33, 32, 29, 5 })
            {
                string oldWire = string.Join("\t", fullParts, 0, n);
                SkillCastVisualPacket lp;
                string le;
                Assert.True(SkillCastVisualExCodec.TryParse(oldWire, out lp, out le), le);
                Assert.Equal("", lp.Range.Element);
            }

            // 前向兼容（旧端读新包）：多出的尾段被忽略不拒收（TryParse 段数只检 ≥5、逐索引越界回落）
            string withExtraTail = full + "\tTrailingFutureField";
            SkillCastVisualPacket extra;
            string ee;
            Assert.True(SkillCastVisualExCodec.TryParse(withExtraTail, out extra, out ee), ee);
            Assert.Equal("B05_A04a", extra.SkillId);
            Assert.Equal("frost", extra.Range.Element);
        }

        [Fact]
        public void TryBuildRangeVolumeShape_MapsCircleConeLineFromPayload_AndRejectsUnsupported()
        {
            // 圆系：Radius 逐字段吃载荷
            var pc = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Radius = 7.5f, Angle = 80f, Length = 12f, YawDeg = 45f,
            };
            foreach (SkillTargeting tg in new[]
            {
                SkillTargeting.AlliesRadius, SkillTargeting.EnemyCircleSelf,
                SkillTargeting.EnemyCirclePoint, SkillTargeting.WorldTerrain
            })
            {
                AimShapeSpec s;
                Assert.True(RangeVolumeRemoteRules.TryBuildShape(pc, tg, out s));
                Assert.Equal(AimShapeKind.Circle, s.Kind);
                Assert.Equal(7.5f, s.Radius, 4);
                Assert.True(s.IsValid);
            }

            // 锥（含 EnemyFrontSingle 同 AimFeedbackRules.ShapeOf → Cone）
            var pcone = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Radius = 4f, Angle = 65f, Length = 11f,
            };
            foreach (SkillTargeting tg in new[] { SkillTargeting.EnemyCone, SkillTargeting.EnemyFrontSingle })
            {
                AimShapeSpec s;
                Assert.True(RangeVolumeRemoteRules.TryBuildShape(pcone, tg, out s));
                Assert.Equal(AimShapeKind.Cone, s.Kind);
                Assert.Equal(65f, s.AngleDeg, 4);
                Assert.Equal(11f, s.Range, 4);
            }

            // 直线：长 = 载荷 Length；宽优先吃余留形状段 LingerB（与本地 Shape.Width 同源），缺余留段回退常量
            var pline = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry,
                Length = 18f,
            };
            AimShapeSpec sl;
            Assert.True(RangeVolumeRemoteRules.TryBuildShape(pline, SkillTargeting.EnemyLine, out sl));
            Assert.Equal(AimShapeKind.Line, sl.Kind);
            Assert.Equal(18f, sl.Length, 4);
            Assert.Equal(ZoneCircleRules.RangeVolumeRemoteFallbackLineWidth, sl.Width, 4);
            Assert.Equal(1.0f, ZoneCircleRules.RangeVolumeRemoteFallbackLineWidth);

            // 带余留形状段（线）时吃 LingerB（与本地 Shape.Width 同源）
            var plineLinger = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.HasLinger,
                Radius = 4f,
                Angle = 80f,
                Length = 18f,
                LingerShape = AimShapeKind.Line,
                LingerPos = new DdVec3(0f, 0f, 0f),
                LingerA = 18f,
                LingerB = 2.4f,
                LingerSeconds = 1.8f,
            };
            SkillCastRangeRules.Sanitize(plineLinger);
            AimShapeSpec sl2;
            Assert.True(RangeVolumeRemoteRules.TryBuildShape(plineLinger, SkillTargeting.EnemyLine, out sl2));
            Assert.Equal(2.4f, sl2.Width, 4);

            // 负向：无 CastGeometry / Self / None / 尺寸非法 ⇒ false（不画假形状）
            var noGeo = new SkillCastRangePayload { Radius = 5f, Angle = 60f, Length = 10f };
            AimShapeSpec bad;
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(noGeo, SkillTargeting.EnemyCircleSelf, out bad));
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(pc, SkillTargeting.Self, out bad));
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(pc, SkillTargeting.None, out bad));
            var zero = new SkillCastRangePayload { Flags = SkillCastRangeFlags.CastGeometry, Radius = 0f, Angle = 60f, Length = 10f };
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(zero, SkillTargeting.EnemyCircleSelf, out bad));
            var badLen = new SkillCastRangePayload { Flags = SkillCastRangeFlags.CastGeometry, Radius = 5f, Angle = 60f, Length = 0f };
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(badLen, SkillTargeting.EnemyCone, out bad));
            Assert.False(RangeVolumeRemoteRules.TryBuildShape(null, SkillTargeting.EnemyCone, out bad));
        }

        [Fact]
        public void ZoneShouldDespawn5Arg_UnboundedIgnoresTimeButNotCasterGone()
        {
            // 4 参旧语义原样（含 0 时长必清）
            Assert.False(SkillCastRangeRules.ZoneShouldDespawn(100f, 90f, 30f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(120f, 90f, 30f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, 0f, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, 30f, true));

            // 5 参 unbounded=true：大时间仍 false；施法者缺席/死亡 ⇒ true；时间非有限 ⇒ true
            Assert.False(SkillCastRangeRules.ZoneShouldDespawn(1e9f, 90f, 0f, false, true));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(1e9f, 90f, 0f, true, true));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(float.NaN, 90f, 0f, false, true));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(100f, float.NaN, 0f, false, true));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(float.PositiveInfinity, 90f, 0f, false, true));

            // 5 参 unbounded=false 与 4 参逐位一致
            Assert.False(SkillCastRangeRules.ZoneShouldDespawn(100f, 90f, 30f, false, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(120f, 90f, 30f, false, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, 0f, false, false));
            Assert.True(SkillCastRangeRules.ZoneShouldDespawn(95f, 90f, float.NaN, false, false));
        }
    }

    /// <summary>
    /// A02 源码锁：发送侧真实值接线 / 远端消费驱动 / 旧写死魔数只作缺省 / 生命周期挂钩 /
    /// S4 飞行位未破坏 / 范围负锁（不碰 S14 的 cone/shield 与表现表）。
    /// </summary>
    public sealed class RemoteCastRangeWiringSourceLockTests
    {
        [Fact]
        public void SourceLock_SenderCapturesContextAndFillsRealGeometry()
        {
            string system = StripComments(Read("src", "SkillSystem.cs"));
            Assert.Contains("internal static SkillExecutionContext LastCastContext;", system);
            Assert.Contains("LastCastContext = castOk ? castCtx : null;", system);
            Assert.Contains("LastCastContext = channelCtx;", system);

            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string send = SourceLockKit.ExtractMethodBody(coop, "private static void SendSkillCastVisualEx(");
            Assert.Contains("RemoteCastPayloadBuilder.BuildRangePayload(player, skillId)", send);
            Assert.Contains("SkillCastVisualExCodec.SerializeCast(skillId, trueBody, order, slot, range)", send);
            Assert.Contains("SkillSystem.LastCastContext = null;", send);

            string area = StripComments(Read("src", "RemoteCastPayloadBuilder.cs"));
            Assert.Contains("SkillSystem.LastCastContext", area);
            Assert.Contains("SkillCastRangeFlags.CastGeometry", area);
            Assert.Contains("payload.Impact = new DdVec3(impactPos.x, impactPos.y, impactPos.z);", area);
            Assert.Contains("payload.YawDeg = yawDeg;", area);
            Assert.Contains("payload.Radius = radius;", area);
            Assert.Contains("payload.Angle = angle;", area);
            Assert.Contains("payload.Length = length;", area);
            Assert.Contains("payload.WuhunId = wid;", area);
            Assert.Contains("DdRangeLingerVfx.TryBuildRemoteShape(", area);
            Assert.Contains("public static void NoteLocalZoneSpawn(", area);
        }

        [Fact]
        public void SourceLock_ZoneSpawnAndDestroyAreHookedForRemote()
        {
            string comp = StripComments(Read("src", "SkillPrimitiveComponents.cs"));
            Assert.Contains("RemoteCastPayloadBuilder.NoteLocalZoneSpawn(ProbeSkillId, GetInstanceID(), transform.position, _radius, duration, zoneElement, _boundaryColor, _triggerOnEnter ? 1 : 0);", comp);
            Assert.Contains("CoopSyncManager.SendRemoteZoneEnd(_ctx.Caster, ProbeSkillId, GetInstanceID());", comp);

            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string endSend = SourceLockKit.ExtractMethodBody(coop, "public static void SendRemoteZoneEnd(");
            Assert.Contains("SkillCastVisualExCodec.SerializeAreaEnd(skillId, zoneId)", endSend);
            Assert.Contains("RpcSkillCastVisualEx", endSend);
        }

        [Fact]
        public void SourceLock_RemoteConsumesPayloadToDriveLingerAndZone()
        {
            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");
            // [规格同步 · 尘拍板去掉旧线框余留] 远端不再调 DdRangeLingerVfx.SpawnRemote（CanRenderLinger 判定一并删）
            // 载荷 linger 字段/TryBuildRemoteShape 保留作协议兼容，只是不再画它。
            Assert.DoesNotContain("SkillCastRangeRules.CanRenderLinger(range)", play);
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", play);
            Assert.Contains("SkillCastRangeRules.CanRenderZone(range)", play);
            Assert.Contains("RemoteCastAreaRuntime.RegisterRemoteZone(", play);
            // 主预设吃真实值（A-1：预设优先吃载荷 33 段 vfxPreset，空回落 spec.VfxPreset）
            Assert.Contains("SoulSkillFx.SpawnPresetVfx(caster, preset, color, spec.VfxScale,", play);
            Assert.Contains("range.Impact.X", play);
            Assert.Contains("range.Radius", play);
            Assert.Contains("range.Angle", play);
            Assert.Contains("range.Length", play);
            Assert.Contains("range.WuhunId", play);
            // 旧包回落走 Core 常量，不再写死魔数
            Assert.Contains("SkillCastRangeRules.LegacyImpactForwardMeters", play);
            Assert.Contains("SkillCastRangeRules.LegacyRadius", play);
            Assert.Contains("SkillCastRangeRules.LegacyAngle", play);
            Assert.Contains("SkillCastRangeRules.LegacyLength", play);
            Assert.DoesNotContain("1.2f", play);
            Assert.DoesNotContain("1.6f", play);
            Assert.DoesNotContain("90f", play);
            Assert.DoesNotContain("10f", play);

            string rpc = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_SkillCastVisualEx(");
            Assert.Contains("SkillCastVisualExCodec.TryParse(pkg.ReadString(), out packet, out error)", rpc);
            Assert.Contains("RemoteCastAreaRuntime.EndRemoteZone(sender, packet.Range.ZoneId)", rpc);
            Assert.Contains("SkillCastRangeRules.ShouldApplyRemoteCast(", rpc);
            Assert.Contains("spec.Range = packet.Range;", rpc);

            string area = StripComments(Read("src", "RemoteCastAreaRuntime.cs"));
            // [规格同步 · 远端青蓝简化] 远端外圈/法阵改青蓝简化版（TeammateColor + SpawnTeammate），不再吃 outerColor。
            Assert.Contains("Color teammateColor = new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f);", area);
            Assert.Contains("DdZoneBoundaryVfx.Spawn(host.transform, radius, teammateColor);", area);
            Assert.Contains("ZoneCircleVfx.SpawnTeammate(host.transform, radius, circleKind);", area);
            Assert.DoesNotContain("DdZoneBoundaryVfx.Spawn(host.transform, radius, outerColor)", area);
            Assert.DoesNotContain("ZoneCircleVfx.Spawn(host.transform, radius, circleKind,", area);
            Assert.Contains("SkillGovernanceConfig.ZoneBoundaryVisible()", area);
            Assert.Contains("DdEntityLifecycleRules.ShouldSuspend(", area);
            Assert.Contains("SkillCastRangeRules.ZoneShouldDespawn(", area);
            Assert.Contains("SkillCastRangeRules.AreaEndMatches(", area);
        }

        [Fact]
        public void SourceLock_RemoteAreaTickAndResetWiredInCoopSyncManager()
        {
            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string tickBody = SourceLockKit.ExtractMethodBody(coop, "public static void TickVisualMirror(");
            Assert.Equal(1, CountOf(tickBody, "RemoteCastAreaRuntime.Tick();"));
            int gateAt = tickBody.IndexOf("s_nextVisualSyncAt = Time.time + 0.25f;", StringComparison.Ordinal);
            int tickAt = tickBody.IndexOf("RemoteCastAreaRuntime.Tick();", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && tickAt > gateAt, "RemoteCastAreaRuntime.Tick 必须位于 0.25s 拍子闸门之后");

            int resetStart = coop.IndexOf("public static void ResetOnExitWorld()", StringComparison.Ordinal);
            int ensureStart = coop.IndexOf("public static void EnsureStatusEffects()", StringComparison.Ordinal);
            Assert.True(resetStart > 0 && ensureStart > resetStart);
            string resetBody = coop.Substring(resetStart, ensureStart - resetStart);
            Assert.Equal(1, CountOf(resetBody, "RemoteCastAreaRuntime.ResetOnExitWorld();"));
        }

        [Fact]
        public void SourceLock_LingerRemoteEntryEnforcesPositiveDurationAndSharedEmit()
        {
            string rangeVfx = StripComments(Read("src", "RangeVfx.cs"));
            string build = SourceLockKit.ExtractMethodBody(rangeVfx, "public static bool TryBuildRemoteShape(");
            Assert.Contains("RangeVfxBudgetRules.ShouldSpawnLinger(ctx.Plan.Delivery.Kind, ctx.Plan.Delivery.IsChannel, sec)", build);
            Assert.Contains("RangeGeometryRules.Build(", build);

            string spawnRemote = SourceLockKit.ExtractMethodBody(rangeVfx, "public static bool SpawnRemote(");
            Assert.Contains("if (!(seconds > 0f)", spawnRemote);
            Assert.Contains("Emit(AimShapeKind.Circle", spawnRemote);
            Assert.Contains("Emit(AimShapeKind.Cone", spawnRemote);
            Assert.Contains("Emit(AimShapeKind.Line", spawnRemote);
            Assert.Contains("RangeVfxBudgetRules.GroundGapMeters", spawnRemote);
            Assert.Contains("AimFeedbackRules.LineYSquash", spawnRemote);
        }

        [Fact]
        public void SourceLock_S4FlightVisualWiringIntact()
        {
            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            string tickBody = SourceLockKit.ExtractMethodBody(coop, "public static void TickVisualMirror(");
            Assert.Contains("DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);", tickBody);
            Assert.Contains("dd_vis_fly", Read("src", "Core", "PlayerVisualZdoCodec.cs"));
            Assert.Contains("EncodeFlying", Read("src", "Core", "PlayerVisualZdoCodec.cs"));
            Assert.Contains("DecodeFlying", Read("src", "Core", "PlayerVisualZdoCodec.cs"));
            Assert.Contains("public static bool SetRemoteFlying(Player source, bool flying)", Read("src", "BeastTrueFormAnim.cs"));
            // S4 的写侧/读侧仍在（未因本单被删）
            Assert.Contains("WriteLocalFlyingVisual", coop);
            Assert.Contains("PlayerVisualZdoCodec.KeyFlying", coop);
        }

        [Fact]
        public void SourceLock_ScopeUntouched_SoulSkillFxConeShieldAndPresentationCsv()
        {
            // 范围负锁：本单不碰 S14 的 cone/shield 表现表预设门控；
            // [规格同步 · Stage E2] 24-case 收敛为 Core 形状表 + 统一入口；cone/shield 门控早退仍在，
            // 旧 DdConeSweepVfx/DdShieldVfx 调用仍清零。
            string fx = Read("src", "SoulSkillFx.cs");
            Assert.Contains("PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle", fx);
            Assert.Contains("if (p == \"cone\" && !PresentationVfxGateRules.ShouldDrawCone(presentationKey, targeting)) return;", fx);
            Assert.Contains("if (p == \"shield\" && !PresentationVfxGateRules.ShouldDrawShield(presentationKey, targeting)) return;", fx);
            Assert.Contains("Mathf.Clamp(radius, 3.2f, 8.5f) * (0.75f + 0.25f * s)", fx);
            Assert.DoesNotContain("DdConeSweepVfx.Spawn(", fx);
            Assert.DoesNotContain("DdShieldVfx.Spawn(", fx);

            byte[] bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "data", "skill_presentation.csv"));
            using (var md5 = MD5.Create())
            {
                string hash = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                // S14（A03/A12 表现表摘错配）改表时按新值同步本锁；
                // [规格同步 · 2026-12-22 预设按形状重配] 全主动 vfx_preset 按 v4 实际形状重配 ⇒ 5c8e8faf… → eada3ecc…。
                // [规格同步 · 2026-12-24 器武魂音效批] 168 行 sound_key/volume/pitch 回写 + 追加 19 条 v4-only 表现行 ⇒ eada3ecc… → 316de1d6…。
                // [规格同步 · 2026-12-24 兽/首领音效批] 324 条 B*/S* 主动行 sound_key 改原版 prefab 名 ⇒ 316de1d6… → 2daa154e…。
                // [规格同步 · 2026-12-25 表现表描述同步批] 17 条 v4-only 表现行 effect_text 按 v4 新 display_desc 对齐 ⇒ 2daa154e… → 66cc8fb0…。
                Assert.Equal("0885ab792d75e4f8861fcfc9551b2fa3", hash);
            }
        }

        [Fact]
        public void SourceLock_B1_ZoneUnboundedSetOnZeroDurationAndAcceptedAsSentinel()
        {
            string builder = StripComments(Read("src", "RemoteCastPayloadBuilder.cs"));
            Assert.Contains("if (zone.Duration == 0f) payload.Flags |= SkillCastRangeFlags.ZoneUnbounded;", builder);

            string area = StripComments(Read("src", "RemoteCastAreaRuntime.cs"));
            Assert.Contains("bool unbounded = duration == 0f;", area);
            Assert.Contains("if (!SkillCastRangeRules.IsFinite(duration) || duration < 0f) return false;", area);
            Assert.Contains("float safeDuration = unbounded ? 0f : SkillCastRangeRules.SanitizeZoneDuration(duration);", area);
            Assert.Contains("public bool Unbounded;", area);
            Assert.Contains("Unbounded = unbounded,", area);
            Assert.Contains("SkillCastRangeRules.ZoneShouldDespawn(Time.time, e.SpawnAt, e.Duration, casterMissingOrDead, e.Unbounded)", area);
            Assert.Contains("EndRemoteZone", area);
            Assert.Contains("FadeEntry(deadKeys[i], e);", area);
            Assert.Contains("ResetOnExitWorld", area);
            Assert.DoesNotContain("catch", area);
        }

        [Fact]
        public void SourceLock_B1_ZoneUnboundedFlagBitAndKnownMask()
        {
            Assert.Equal(1 << 5, (int)SkillCastRangeFlags.ZoneUnbounded);
            Assert.Equal(1 << 6, (int)SkillCastRangeFlags.TrueBodyMonsterCast);
            Assert.NotEqual(0, SkillCastRangeRules.KnownFlagMask & (int)SkillCastRangeFlags.ZoneUnbounded);
            Assert.NotEqual(0, SkillCastRangeRules.KnownFlagMask & (int)SkillCastRangeFlags.TrueBodyMonsterCast);
            // 旧端（只认 bit0..4 的掩码）收新位 ⇒ 全部被掩掉（退化为旧行为，不崩）
            int oldMask = (int)(SkillCastRangeFlags.CastGeometry | SkillCastRangeFlags.DirectionalLine |
                SkillCastRangeFlags.HasObstacleHook | SkillCastRangeFlags.HasLinger | SkillCastRangeFlags.HasZone);
            var p = new SkillCastRangePayload
            {
                Flags = SkillCastRangeFlags.HasZone | SkillCastRangeFlags.ZoneUnbounded | SkillCastRangeFlags.TrueBodyMonsterCast,
                ZoneId = 3, ZoneDuration = 0f, ZoneCenter = new DdVec3(1f, 2f, 3f), ZoneRadius = 4f,
            };
            Assert.Equal((int)SkillCastRangeFlags.HasZone, (int)p.Flags & oldMask);
        }

        [Fact]
        public void SourceLock_RpcCountAndRegistrationUnchanged()
        {
            // 选项甲：沿用同名 DdSkillCastVisualEx RPC，不新增注册
            string coop = StripComments(Read("src", "CoopSyncManager.cs"));
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcSkillCastVisualEx, RPC_SkillCastVisualEx)"));
            // 2026-12-17（A06-b 服主远程管理阶段2，尘拍板）：显式放行第 29 条 RPC（DdAdminRemoteOp），
            // 按预留口子同步 28→29 / 27→28；本 S4 断言仍钉 DdSkillCastVisualEx 未改名、计数仍硬冻结。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38 / 泛型 36 → 37。
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            Assert.Equal(38, CountOf(coop, "Register<"));
            // 按预留口子同步（2026-12-19）：33→34 / 32→33 —— 新增 DdDamageNumberTint（伤害数字分色·多人全端同步，1.2.1 发布链统一 bump）。
            // 按预留口子同步（2026-12-20）：34→37 / 33→36 —— 新增 DdSlowEnemy / DdStunEnemy / DdStaggerEnemy（联机同步修复批 G-5/G-1，换包边界）。
            Assert.Contains("public const string RpcSkillCastVisualEx = \"DdSkillCastVisualEx\";", coop);
        }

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
