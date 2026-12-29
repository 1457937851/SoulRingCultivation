using System;
using System.Collections.Generic;
using System.Globalization;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机表现 C · Wave 2 · 批 A：事件载荷 codec（`ddsfxevt1`，4 个 kind 全量）与弹道布局 Core 单源的纯单测。
    /// 覆盖规格 §7.2 A 1~8：往返 / 段数头错 / 未知 kind / 钳制表 / 白名单复核 / fxKind 闭集配方 / 布局规则 / 常量健康。
    /// </summary>
    public sealed class SkillFxEventCodecTests
    {
        private static DeliveryPlan Delivery(float speed, float distance, float radius = 0f, int count = 1, float splashRadius = 0f, bool pierce = false)
        {
            return new DeliveryPlan(
                SkillDelivery.Projectile,
                count,
                0f,
                0f,
                speed,
                distance,
                radius,
                0f,
                0,
                0f,
                false,
                false,
                0f,
                splashRadius,
                pierce);
        }

        private static string[] VolleyFields()
        {
            return new[]
            {
                "ddsfxevt1",                    // 0 头
                "W01_A01",                      // 1 skillId
                "1.5", "2.25", "-3.5",          // 2-4 spawnPos x y z
                "0", "0", "1",                  // 5-7 dir
                "0", "1", "0",                  // 8-10 up
                "6",                            // 11 count
                "12",                           // 12 spreadDeg
                "0",                            // 13 ringRadius
                "24",                           // 14 speed
                "18",                           // 15 maxDist
                "2.5",                          // 16 lifeSeconds
                "4",                            // 17 visualShape
                "45",                           // 18 rollDeg
                "1",                            // 19 spinFlags
                "-30",                          // 20 secondRollDeg
                "",                             // 21 prefab
                "",                             // 22 weaponPrefab
                "1.5",                          // 23 weaponScale
                "1.25",                         // 24 vfxScale
                "16744448",                     // 25 rgb
            };
        }

        private static string Join(string[] parts)
        {
            return string.Join("\t", parts);
        }

        private static SkillFxEventPacket ParseOk(int kind, string[] parts)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(kind, Join(parts), out packet, out error), error);
            Assert.Null(error);
            Assert.NotNull(packet);
            Assert.Equal(kind, packet.Kind);
            return packet;
        }

        private static void ParseFail(int kind, string payload)
        {
            SkillFxEventPacket packet;
            string error;
            Assert.False(SkillFxEventCodec.TryParse(kind, payload, out packet, out error));
            Assert.Null(packet);
            Assert.False(string.IsNullOrEmpty(error));
        }

        // ==========================================================================================
        // ① 四个 kind 往返
        // ==========================================================================================

        [Fact]
        public void Codec_Volley_RoundTrip_FieldByField()
        {
            string prefab = SkillVanillaProjectileCatalog.PrefabNames[0];
            string weapon = SkillVanillaWeaponCatalog.PrefabNames[0];
            var v = new SkillFxProjectileVolley
            {
                SkillId = "W01_A01",
                SpawnPos = new DdVec3(1.5f, 2.25f, -3.5f),
                Dir = new DdVec3(0f, 0f, 1f),
                Up = new DdVec3(0f, 1f, 0f),
                Count = 6,
                SpreadDeg = 12f,
                RingRadius = 1.2f,
                Speed = 24f,
                MaxDist = 18f,
                LifeSeconds = 2.5f,
                VisualShape = ProjectileVisualShape.CrescentDouble,
                RollDeg = 45f,
                SpinFlags = 3,
                SecondRollDeg = -30f,
                Prefab = prefab,
                WeaponPrefab = weapon,
                WeaponScale = 1.5f,
                VfxScale = 1.25f,
                Rgb = 0xFF5500,
            };
            string wire = SkillFxEventCodec.SerializeVolley(v);
            Assert.Equal(SkillFxEventCodec.FieldCountVolley, wire.Split('\t').Length);

            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.ProjectileVolley, wire, out packet, out error), error);
            SkillFxProjectileVolley r = packet.Volley;
            Assert.NotNull(r);
            Assert.Equal("W01_A01", r.SkillId);
            Assert.Equal(1.5f, r.SpawnPos.X);
            Assert.Equal(2.25f, r.SpawnPos.Y);
            Assert.Equal(-3.5f, r.SpawnPos.Z);
            Assert.Equal(0f, r.Dir.X);
            Assert.Equal(0f, r.Dir.Y);
            Assert.Equal(1f, r.Dir.Z);
            Assert.Equal(0f, r.Up.X);
            Assert.Equal(1f, r.Up.Y);
            Assert.Equal(0f, r.Up.Z);
            Assert.Equal(6, r.Count);
            Assert.Equal(12f, r.SpreadDeg);
            Assert.Equal(1.2f, r.RingRadius);
            Assert.Equal(24f, r.Speed);
            Assert.Equal(18f, r.MaxDist);
            Assert.Equal(2.5f, r.LifeSeconds);
            Assert.Equal(ProjectileVisualShape.CrescentDouble, r.VisualShape);
            Assert.Equal(45f, r.RollDeg);
            Assert.Equal(3, r.SpinFlags);
            Assert.Equal(-30f, r.SecondRollDeg);
            Assert.Equal(prefab, r.Prefab);
            Assert.Equal(weapon, r.WeaponPrefab);
            Assert.Equal(1.5f, r.WeaponScale);
            Assert.Equal(1.25f, r.VfxScale);
            Assert.Equal(0xFF5500, r.Rgb);
            Assert.Null(packet.ChainHop);
            Assert.Null(packet.EventFx);
            Assert.Null(packet.DashTrail);
        }

        [Fact]
        public void Codec_ChainHop_RoundTrip()
        {
            var v = new SkillFxChainHop
            {
                SkillId = "W02_A03",
                From = new DdVec3(1f, 2.2f, 3f),
                To = new DdVec3(-4f, 1.2f, 6.5f),
                Duration = 0.35f,
                Rgb = 0x123456,
            };
            string wire = SkillFxEventCodec.SerializeChainHop(v);
            Assert.Equal(SkillFxEventCodec.FieldCountChainHop, wire.Split('\t').Length);
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.ChainHop, wire, out packet, out error), error);
            SkillFxChainHop r = packet.ChainHop;
            Assert.Equal("W02_A03", r.SkillId);
            Assert.Equal(1f, r.From.X);
            Assert.Equal(2.2f, r.From.Y);
            Assert.Equal(3f, r.From.Z);
            Assert.Equal(-4f, r.To.X);
            Assert.Equal(1.2f, r.To.Y);
            Assert.Equal(6.5f, r.To.Z);
            Assert.Equal(0.35f, r.Duration);
            Assert.Equal(0x123456, r.Rgb);
        }

        [Fact]
        public void Codec_EventFx_RoundTrip()
        {
            var e = new SkillFxVisualEvent
            {
                SkillId = "W03_A05",
                FxKind = SkillFxEventFxKind.OverloadBurst,
                PosA = new DdVec3(1f, 2f, 3f),
                PosB = new DdVec3(1f, 2.3f, 3f),
                Radius = 4.5f,
                Duration = 0.45f,
                Rgb = 0xABCDEF,
                DelaySeconds = 0.28f,
            };
            string wire = SkillFxEventCodec.SerializeEventFx(e);
            Assert.Equal(SkillFxEventCodec.FieldCountEventFx, wire.Split('\t').Length);
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.EventFx, wire, out packet, out error), error);
            SkillFxVisualEvent r = packet.EventFx;
            Assert.Equal("W03_A05", r.SkillId);
            Assert.Equal(SkillFxEventFxKind.OverloadBurst, r.FxKind);
            Assert.Equal(1f, r.PosA.X);
            Assert.Equal(2f, r.PosA.Y);
            Assert.Equal(3f, r.PosA.Z);
            Assert.Equal(1f, r.PosB.X);
            Assert.Equal(2.3f, r.PosB.Y);
            Assert.Equal(3f, r.PosB.Z);
            Assert.Equal(4.5f, r.Radius);
            Assert.Equal(0.45f, r.Duration);
            Assert.Equal(0xABCDEF, r.Rgb);
            Assert.Equal(0.28f, r.DelaySeconds);
        }

        [Fact]
        public void Codec_DashTrail_RoundTrip()
        {
            var d = new SkillFxDashTrail
            {
                SkillId = "W04_A01",
                From = new DdVec3(1f, 2f, 3f),
                To = new DdVec3(4f, 2.1f, -5f),
            };
            string wire = SkillFxEventCodec.SerializeDashTrail(d);
            Assert.Equal(SkillFxEventCodec.FieldCountDashTrail, wire.Split('\t').Length);
            SkillFxEventPacket packet;
            string error;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.DashTrail, wire, out packet, out error), error);
            SkillFxDashTrail r = packet.DashTrail;
            Assert.Equal("W04_A01", r.SkillId);
            Assert.Equal(1f, r.From.X);
            Assert.Equal(2f, r.From.Y);
            Assert.Equal(3f, r.From.Z);
            Assert.Equal(4f, r.To.X);
            Assert.Equal(2.1f, r.To.Y);
            Assert.Equal(-5f, r.To.Z);
        }

        // ==========================================================================================
        // ② fail-closed：段数 / 头 / 空串 / null
        // ==========================================================================================

        [Fact]
        public void Codec_AllKinds_WrongFieldCount_Header_Empty_Null_FailClosed()
        {
            int[] kinds =
            {
                SkillFxEventKind.ProjectileVolley, SkillFxEventKind.ChainHop,
                SkillFxEventKind.EventFx, SkillFxEventKind.DashTrail,
                // 按 Wave 3 新拍板：kind 5 MeteorDescent 已现役（9 段）⇒ 进 fail-closed 循环
                SkillFxEventKind.MeteorDescent,
                // Boss 真身视觉补充批：kind 7 BossMeteorStrike 已现役（8 段）⇒ 进 fail-closed 循环
                SkillFxEventKind.BossMeteorStrike,
            };
            for (int k = 0; k < kinds.Length; k++)
            {
                int kind = kinds[k];
                int expected = SkillFxEventCodec.FieldCountOf(kind);
                Assert.True(expected > 0);
                var fields = new string[expected];
                for (int i = 0; i < expected; i++) fields[i] = i == 0 ? SkillFxEventCodec.Header : "0";
                // 段数少 1 / 多 1
                var less = new List<string>(fields);
                less.RemoveAt(less.Count - 1);
                ParseFail(kind, Join(less.ToArray()));
                var more = new List<string>(fields);
                more.Add("0");
                ParseFail(kind, Join(more.ToArray()));
                // 头错
                var badHeader = (string[])fields.Clone();
                badHeader[0] = "ddcastvis1";
                ParseFail(kind, Join(badHeader));
                // 空串 / null
                ParseFail(kind, "");
                ParseFail(kind, null);
            }
        }

        [Fact]
        public void Codec_FieldCounts_AreFixedBySpec()
        {
            Assert.Equal(26, SkillFxEventCodec.FieldCountVolley);
            Assert.Equal(10, SkillFxEventCodec.FieldCountChainHop);
            Assert.Equal(13, SkillFxEventCodec.FieldCountEventFx);
            Assert.Equal(8, SkillFxEventCodec.FieldCountDashTrail);
            Assert.Equal(26, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.ProjectileVolley));
            Assert.Equal(10, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.ChainHop));
            Assert.Equal(13, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.EventFx));
            Assert.Equal(8, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.DashTrail));
            // 按 Wave 3 新拍板：kind 5 MeteorDescent 现役（9 段）；kind 6 OrbitBlades 仍保留（零新包方案不启用）
            Assert.Equal(9, SkillFxEventCodec.FieldCountMeteorDescent);
            Assert.Equal(9, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.MeteorDescent));
            Assert.Equal(9, SkillFxEventCodec.FieldCountOf(5));
            Assert.Equal(0, SkillFxEventCodec.FieldCountOf(6));
            // Boss 真身视觉补充批：kind 7 BossMeteorStrike 现役（8 段）
            Assert.Equal(8, SkillFxEventCodec.FieldCountBossMeteorStrike);
            Assert.Equal(8, SkillFxEventCodec.FieldCountOf(SkillFxEventKind.BossMeteorStrike));
            Assert.Equal(8, SkillFxEventCodec.FieldCountOf(7));
        }

        // ==========================================================================================
        // ③ 未知 kind（0 / 5 / 6 / 99）⇒ 丢弃
        // ==========================================================================================

        [Fact]
        public void Codec_UnknownKind_Dropped_IncludingWave3Reserved()
        {
            Assert.True(SkillFxEventKind.IsKnown(1));
            Assert.True(SkillFxEventKind.IsKnown(4));
            // 按 Wave 3 新拍板：5 现役（MeteorDescent）、6 保留（OrbitBlades 零新包方案不启用）；
            // Boss 真身视觉补充批：7 现役（BossMeteorStrike）、8 仍未知
            Assert.True(SkillFxEventKind.IsKnown(5));
            Assert.False(SkillFxEventKind.IsKnown(6));
            Assert.True(SkillFxEventKind.IsKnown(7));
            Assert.False(SkillFxEventKind.IsKnown(8));
            int[] unknown = { -1, 0, 6, 8, 99 };
            for (int i = 0; i < unknown.Length; i++)
            {
                Assert.False(SkillFxEventKind.IsKnown(unknown[i]));
                SkillFxEventPacket p;
                string err;
                Assert.False(SkillFxEventCodec.TryParse(unknown[i], SkillFxEventCodec.Header, out p, out err));
                Assert.Null(p);
                Assert.False(string.IsNullOrEmpty(err));
            }
            // kind 5/6/7 常量占位仍在（5/7 现役、6 仍 IsKnown 假）
            Assert.Equal(5, SkillFxEventKind.MeteorDescent);
            Assert.Equal(6, SkillFxEventKind.OrbitBlades);
            Assert.Equal(7, SkillFxEventKind.BossMeteorStrike);
        }

        // ==========================================================================================
        // ④ 钳制 / 非有限边界
        // ==========================================================================================

        [Fact]
        public void Codec_Volley_ClampsBoundaries()
        {
            string[] low = VolleyFields();
            low[11] = "0";          // count → 1
            low[12] = "-5";         // spreadDeg → 0
            low[13] = "-1";         // ringRadius → 0
            low[14] = "0";          // speed → 1
            low[15] = "0";          // maxDist → 1
            low[16] = "0";          // lifeSeconds → 0.1
            low[17] = "99";         // visualShape 闭集外 → 0
            low[18] = "-999";       // rollDeg → -360
            low[19] = "255";        // spinFlags → 3
            low[20] = "999";        // secondRollDeg → 360
            low[23] = "0.01";       // weaponScale → 0.5
            low[24] = "0.01";       // vfxScale → 0.2
            low[25] = "16777216";   // rgb → & 0xFFFFFF = 0
            SkillFxProjectileVolley r = ParseOk(SkillFxEventKind.ProjectileVolley, low).Volley;
            Assert.Equal(1, r.Count);
            Assert.Equal(0f, r.SpreadDeg);
            Assert.Equal(0f, r.RingRadius);
            Assert.Equal(1f, r.Speed);
            Assert.Equal(1f, r.MaxDist);
            Assert.Equal(0.1f, r.LifeSeconds);
            Assert.Equal(ProjectileVisualShape.Sphere, r.VisualShape);
            Assert.Equal(-360f, r.RollDeg);
            Assert.Equal(3, r.SpinFlags);
            Assert.Equal(360f, r.SecondRollDeg);
            Assert.Equal(0.5f, r.WeaponScale);
            Assert.Equal(0.2f, r.VfxScale);
            Assert.Equal(0, r.Rgb);

            string[] high = VolleyFields();
            high[11] = "999";
            high[12] = "999";
            high[13] = "999";
            high[14] = "1000000000";
            high[15] = "1000000000";
            high[16] = "999";
            high[17] = "99";
            high[18] = "999";
            high[19] = "3";
            high[20] = "-999";
            high[23] = "99";
            high[24] = "99";
            high[25] = "-1";
            r = ParseOk(SkillFxEventKind.ProjectileVolley, high).Volley;
            Assert.Equal(SkillFxEventLimits.MaxVolleyCount, r.Count);
            Assert.Equal(90f, r.SpreadDeg);
            Assert.Equal(8f, r.RingRadius);
            Assert.Equal(500f, r.Speed);
            Assert.Equal(200f, r.MaxDist);
            Assert.Equal(30f, r.LifeSeconds);
            Assert.Equal(ProjectileVisualShape.Sphere, r.VisualShape);
            Assert.Equal(360f, r.RollDeg);
            Assert.Equal(-360f, r.SecondRollDeg);
            Assert.Equal(3f, r.WeaponScale);
            Assert.Equal(4f, r.VfxScale);
            Assert.Equal(0xFFFFFF, r.Rgb);
        }

        [Fact]
        public void Codec_Volley_NonFinite_ZeroFallback_And_DropRules()
        {
            // spreadDeg / ringRadius / rollDeg / secondRollDeg / vfxScale：非有限 ⇒ 0（vfxScale ⇒ 1）
            string[] nan = VolleyFields();
            nan[12] = "NaN";
            nan[13] = "NaN";
            nan[18] = "NaN";
            nan[20] = "NaN";
            nan[24] = "NaN";
            nan[23] = "NaN";
            SkillFxProjectileVolley r = ParseOk(SkillFxEventKind.ProjectileVolley, nan).Volley;
            Assert.Equal(0f, r.SpreadDeg);
            Assert.Equal(0f, r.RingRadius);
            Assert.Equal(0f, r.RollDeg);
            Assert.Equal(0f, r.SecondRollDeg);
            Assert.Equal(1f, r.VfxScale);
            Assert.Equal(1f, r.WeaponScale);

            // spawnPos 非有限 ⇒ 整包丢
            string[] badPos = VolleyFields();
            badPos[3] = "NaN";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badPos));
            badPos = VolleyFields();
            badPos[2] = "Infinity";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badPos));

            // dir 非有限 / 近零 ⇒ 丢
            string[] badDir = VolleyFields();
            badDir[7] = "NaN";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badDir));
            badDir = VolleyFields();
            badDir[5] = "0";
            badDir[6] = "0";
            badDir[7] = "0";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badDir));

            // up 非有限 ⇒ 丢；up 近零 ⇒ 回退 (0,1,0)
            string[] badUp = VolleyFields();
            badUp[9] = "NaN";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badUp));
            string[] zeroUp = VolleyFields();
            zeroUp[8] = "0";
            zeroUp[9] = "0";
            zeroUp[10] = "0";
            r = ParseOk(SkillFxEventKind.ProjectileVolley, zeroUp).Volley;
            Assert.Equal(0f, r.Up.X);
            Assert.Equal(1f, r.Up.Y);
            Assert.Equal(0f, r.Up.Z);

            // speed / maxDist / lifeSeconds 非有限 ⇒ 丢
            string[] badSpeed = VolleyFields();
            badSpeed[14] = "NaN";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badSpeed));
            string[] badDist = VolleyFields();
            badDist[15] = "Infinity";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badDist));
            string[] badLife = VolleyFields();
            badLife[16] = "NaN";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badLife));

            // 数字文本不合法（"abc"）⇒ 丢
            string[] badNum = VolleyFields();
            badNum[11] = "abc";
            ParseFail(SkillFxEventKind.ProjectileVolley, Join(badNum));

            // 坐标绝对值钳 ≤ 1e5
            string[] far = VolleyFields();
            far[2] = "999999999";
            far[4] = "-999999999";
            r = ParseOk(SkillFxEventKind.ProjectileVolley, far).Volley;
            Assert.Equal(SkillFxEventLimits.MaxCoordsAbs, r.SpawnPos.X);
            Assert.Equal(-SkillFxEventLimits.MaxCoordsAbs, r.SpawnPos.Z);
        }

        [Fact]
        public void Codec_EventFx_Clamps_And_UnknownFxKindDropped()
        {
            string[] fields =
            {
                "ddsfxevt1", "W03_A01", "7",
                "1", "2", "3",
                "4", "5", "6",
                "0", "0", "1", "99",
            };
            SkillFxVisualEvent r = ParseOk(SkillFxEventKind.EventFx, fields).EventFx;
            Assert.Equal(SkillFxEventFxKind.TrapExplosion, r.FxKind);
            Assert.Equal(0.1f, r.Radius);
            Assert.Equal(0.05f, r.Duration);
            Assert.Equal(1f, r.DelaySeconds);

            fields[9] = "999";
            fields[10] = "999";
            fields[12] = "NaN";
            r = ParseOk(SkillFxEventKind.EventFx, fields).EventFx;
            Assert.Equal(40f, r.Radius);
            Assert.Equal(5f, r.Duration);
            Assert.Equal(0f, r.DelaySeconds);

            // radius / duration 非有限 ⇒ 丢
            fields[9] = "NaN";
            ParseFail(SkillFxEventKind.EventFx, Join(fields));
            fields[9] = "4";
            fields[10] = "NaN";
            ParseFail(SkillFxEventKind.EventFx, Join(fields));

            // fxKind 闭集外 ⇒ 整包丢（0 / 13）；按 Wave 3 新拍板闭集已扩到 1..12（10/11/12 现役）
            fields = new[] { "ddsfxevt1", "", "0", "0", "0", "0", "0", "0", "0", "1", "1", "0", "0" };
            ParseFail(SkillFxEventKind.EventFx, Join(fields));
            fields[2] = "13";
            ParseFail(SkillFxEventKind.EventFx, Join(fields));
            fields[2] = "10";
            Assert.Equal(SkillFxEventFxKind.AllyShareRing, ParseOk(SkillFxEventKind.EventFx, fields).EventFx.FxKind);
        }

        [Fact]
        public void Codec_ChainHop_NanDurationFallback_And_Clamps()
        {
            string[] fields = { "ddsfxevt1", "W02_A01", "0", "0", "0", "1", "1", "1", "NaN", "255" };
            SkillFxChainHop r = ParseOk(SkillFxEventKind.ChainHop, fields).ChainHop;
            Assert.Equal(0.35f, r.Duration);
            Assert.Equal(0xFF, r.Rgb);
            fields[8] = "999";
            Assert.Equal(2f, ParseOk(SkillFxEventKind.ChainHop, fields).ChainHop.Duration);
            fields[8] = "0";
            Assert.Equal(0.1f, ParseOk(SkillFxEventKind.ChainHop, fields).ChainHop.Duration);
            fields[3] = "NaN";
            ParseFail(SkillFxEventKind.ChainHop, Join(fields));
        }

        // ==========================================================================================
        // ⑤ 白名单复核 + 字符串截断
        // ==========================================================================================

        [Fact]
        public void Codec_PrefabWeaponPrefab_WhitelistRecheck_And_TokenTruncation()
        {
            string projectile = SkillVanillaProjectileCatalog.PrefabNames[0];
            string weapon = SkillVanillaWeaponCatalog.PrefabNames[0];
            string[] fields = VolleyFields();
            // 非白名单 ⇒ 归 ""（包仍合法）
            fields[21] = "not_a_whitelisted_prefab";
            fields[22] = "not_a_whitelisted_weapon";
            SkillFxProjectileVolley r = ParseOk(SkillFxEventKind.ProjectileVolley, fields).Volley;
            Assert.Equal("", r.Prefab);
            Assert.Equal("", r.WeaponPrefab);
            // 白名单 ⇒ 保留
            fields[21] = projectile;
            fields[22] = weapon;
            r = ParseOk(SkillFxEventKind.ProjectileVolley, fields).Volley;
            Assert.Equal(projectile, r.Prefab);
            Assert.Equal(weapon, r.WeaponPrefab);
            // 超长 skillId 截断 ≤ 64
            fields = VolleyFields();
            fields[1] = new string('a', 100);
            r = ParseOk(SkillFxEventKind.ProjectileVolley, fields).Volley;
            Assert.Equal(SkillFxEventLimits.MaxTokenLength, r.SkillId.Length);
            // 空 skillId 允许（只作日志/节流键）
            fields[1] = "";
            Assert.Equal("", ParseOk(SkillFxEventKind.ProjectileVolley, fields).Volley.SkillId);
            // 控制字符剥离（制表会破坏段数 ⇒ 剥后段数仍对）
            fields[1] = "W01\nA01" + (char)1 + "X";
            Assert.Equal("W01A01X", ParseOk(SkillFxEventKind.ProjectileVolley, fields).Volley.SkillId);
        }

        // ==========================================================================================
        // ⑥ fxKind 闭集 1..12 配方全覆盖
        // ==========================================================================================

        [Fact]
        public void Rules_FxKindClosedSet_AllHaveRecipe()
        {
            for (int k = SkillFxEventFxKind.Min; k <= SkillFxEventFxKind.Max; k++)
            {
                Assert.True(SkillFxEventFxKind.IsKnown(k));
                SkillFxEventRecipe recipe = SkillFxEventRules.RecipeOf(k);
                Assert.NotNull(recipe);
                Assert.True(recipe.HasPrefab || recipe.HasRing, "fxKind " + k + " 配方既无 prefab 也无环");
            }
            Assert.Null(SkillFxEventRules.RecipeOf(0));
            Assert.Null(SkillFxEventRules.RecipeOf(13));
            Assert.Null(SkillFxEventRules.RecipeOf(-3));

            SkillFxEventRecipe crit = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.FxCrit);
            Assert.Equal("fx_crit", crit.PrefabName);
            Assert.False(crit.HasRing);
            Assert.False(crit.PrefabAtPosB);

            SkillFxEventRecipe crescent = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.CrescentHit);
            Assert.Equal("vfx_HitSparks", crescent.PrefabName);
            Assert.False(crescent.PrefabAtPosB);   // prefab @ posA
            Assert.True(crescent.HasRing);
            Assert.True(crescent.RingAtPosB);      // ring @ posB

            SkillFxEventRecipe splash = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.SplashRing);
            Assert.True(splash.PrefabAtPosB);      // prefab @ posB
            Assert.False(splash.RingAtPosB);       // ring @ posA

            SkillFxEventRecipe trap = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.TrapExplosion);
            Assert.Equal("fx_dynamite_explosion", trap.PrefabName);
            Assert.True(trap.PrefabAtPosB);
            Assert.True(trap.HasRing);
            Assert.False(trap.RingAtPosB);
            // OverloadBurst 与 TrapExplosion 同配方（延迟由包内 delaySeconds 承担）
            SkillFxEventRecipe overload = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.OverloadBurst);
            Assert.Equal(trap.PrefabName, overload.PrefabName);
            Assert.Equal(trap.HasRing, overload.HasRing);
            Assert.Equal(trap.PrefabAtPosB, overload.PrefabAtPosB);
            Assert.Equal(trap.RingAtPosB, overload.RingAtPosB);

            SkillFxEventRecipe ringOnly = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.ElementRing);
            Assert.False(ringOnly.HasPrefab);
            Assert.True(ringOnly.HasRing);
            Assert.False(ringOnly.RingAtPosB);

            // Wave 3（#39 / #32 低频环）：三条新配方都是「prefab @ posB + 环 @ posA」
            SkillFxEventRecipe allyShare = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.AllyShareRing);
            Assert.Equal("fx_shield_start", allyShare.PrefabName);
            Assert.True(allyShare.HasRing);
            Assert.True(allyShare.PrefabAtPosB);
            Assert.False(allyShare.RingAtPosB);
            Assert.Equal(0f, allyShare.PrefabYOffsetMeters);

            SkillFxEventRecipe potion = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.PotionRing);
            Assert.Equal("vfx_Potion_health_medium", potion.PrefabName);
            Assert.True(potion.HasRing);
            Assert.True(potion.PrefabAtPosB);
            Assert.False(potion.RingAtPosB);
            Assert.Equal(0f, potion.PrefabYOffsetMeters);

            SkillFxEventRecipe critRing = SkillFxEventRules.RecipeOf(SkillFxEventFxKind.CritRing);
            Assert.Equal("fx_crit", critRing.PrefabName);
            Assert.True(critRing.HasRing);
            Assert.True(critRing.PrefabAtPosB);
            Assert.False(critRing.RingAtPosB);
            Assert.Equal(0f, critRing.PrefabYOffsetMeters);
        }

        [Fact]
        public void Rules_RgbPackUnpack_RoundTrip_And_Clamp()
        {
            int packed = SkillFxEventRules.PackRgb(1f, 0.5f, 0f);
            float r, g, b;
            SkillFxEventRules.UnpackRgb(packed, out r, out g, out b);
            Assert.Equal(1f, r, 3);
            Assert.Equal(128f / 255f, g, 3);
            Assert.Equal(0f, b, 3);
            Assert.Equal(0xFF8000, packed);
            Assert.Equal(0x0000FF, SkillFxEventRules.PackRgb(float.NaN, -5f, 2f));
            Assert.Equal(0xFFFFFF, SkillFxEventRules.PackRgb(9f, 9f, 9f));
            // 高位被 & 0xFFFFFF 忽略
            SkillFxEventRules.UnpackRgb(unchecked((int)0xFF123456), out r, out g, out b);
            Assert.Equal(((0x12) & 0xFF) / 255f, r);
        }

        // ==========================================================================================
        // ⑦ SkillVolleyLayoutRules 纯规则
        // ==========================================================================================

        [Fact]
        public void Layout_SingleShot_ZeroAngleZeroRing()
        {
            float[] angles, dx, dz;
            SkillVolleyLayoutRules.Layout(1, SkillVolleyLayoutRules.ResolveSpreadDeg(1), 1.2f, true,
                out angles, out dx, out dz);
            Assert.Single(angles);
            Assert.Equal(0f, angles[0]);
            Assert.Equal(0f, dx[0]);
            Assert.Equal(0f, dz[0]);
            Assert.Equal(0f, SkillVolleyLayoutRules.ResolveSpreadDeg(1));
            Assert.Equal(12f, SkillVolleyLayoutRules.ResolveSpreadDeg(2));
            Assert.Equal(12f, SkillVolleyLayoutRules.ResolveSpreadDeg(6));
        }

        [Fact]
        public void Layout_SixShot_FanMinus6ToPlus6_Step2Point4()
        {
            float[] angles, dx, dz;
            SkillVolleyLayoutRules.Layout(6, 12f, 0f, false, out angles, out dx, out dz);
            Assert.Equal(6, angles.Length);
            Assert.Equal(-6f, angles[0], 4);
            Assert.Equal(-6f + 2.4f, angles[1], 4);
            Assert.Equal(6f, angles[5], 4);
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(-6f + 2.4f * i, angles[i], 4);
                Assert.Equal(0f, dx[i]);
                Assert.Equal(0f, dz[i]);
            }
            // spreadDeg=0 且 count>1 ⇒ 全 0（纯函数回归）
            SkillVolleyLayoutRules.Layout(4, 0f, 0f, false, out angles, out dx, out dz);
            for (int i = 0; i < 4; i++) Assert.Equal(0f, angles[i]);
        }

        [Fact]
        public void Layout_FallingRing_CosSinRadius()
        {
            float[] angles, dx, dz;
            SkillVolleyLayoutRules.Layout(4, 12f, 1.2f, true, out angles, out dx, out dz);
            Assert.Equal(4, dx.Length);
            for (int i = 0; i < 4; i++)
            {
                double ang = Math.PI * 2.0 * i / 4;
                Assert.Equal((float)Math.Cos(ang) * 1.2f, dx[i], 3);
                Assert.Equal((float)Math.Sin(ang) * 1.2f, dz[i], 3);
            }
            Assert.Equal(1.2f, SkillVolleyLayoutRules.FallRingRadiusMeters);
        }

        [Fact]
        public void Rules_ResolveSpeed_MaxDist_LifeSeconds_MatchLocalFormula()
        {
            Assert.Equal(25f, SkillVolleyLayoutRules.ResolveSpeed(Delivery(25f, 0f)));
            Assert.Equal(1f, SkillVolleyLayoutRules.ResolveSpeed(Delivery(0f, 0f)));
            Assert.Equal(1f, SkillVolleyLayoutRules.ResolveSpeed(Delivery(float.NaN, 0f)));
            Assert.Equal(1f, SkillVolleyLayoutRules.ResolveSpeed(null));

            var target = new TargetingPlan(SkillTargeting.EnemyCone, 0f, 90f, true, 15f, 0f, 0f);
            // d.Distance 优先
            Assert.Equal(10f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 10f), target, false, 0f));
            // Distance=0 → Targeting.Range
            Assert.Equal(15f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 0f), target, false, 0f));
            // Range=0 → Targeting.Length
            var line = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 30f, 2f);
            Assert.Equal(30f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 0f), line, false, 0f));
            // 全缺省 → 24
            var none = new TargetingPlan(SkillTargeting.Self, 0f, 0f, false, 0f, 0f, 0f);
            Assert.Equal(24f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 0f), none, false, 0f));
            // fall 抬到 spawnHeight + 4
            Assert.Equal(24f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 0f), none, true, 18f));
            Assert.Equal(42f, SkillVolleyLayoutRules.ResolveMaxDist(Delivery(20f, 30f), none, true, 38f));

            // 寿命 = maxDist / speed + 0.35（非引导）
            Assert.Equal(2.35f, SkillVolleyLayoutRules.ResolveLifeSeconds(false, 20f, 10f), 4);
            // 引导绑定 ⇒ 保守帽 MaxLifetime
            Assert.Equal(SkillProjectileExtras.MaxLifetime, SkillVolleyLayoutRules.ResolveLifeSeconds(true, 20f, 10f));
            // 退化输入不产 NaN / 除零
            float life = SkillVolleyLayoutRules.ResolveLifeSeconds(false, 0f, 0f);
            Assert.False(float.IsNaN(life));
            Assert.True(life > 0f);
        }

        [Fact]
        public void Rules_RotateAroundUp_MatchesUnityYaw()
        {
            DdVec3 fwd = SkillVolleyLayoutRules.RotateAroundUp(new DdVec3(0f, 0f, 1f), 90f);
            Assert.Equal(1f, fwd.X, 4);
            Assert.Equal(0f, fwd.Y, 4);
            Assert.Equal(0f, fwd.Z, 4);
            DdVec3 right = SkillVolleyLayoutRules.RotateAroundUp(new DdVec3(1f, 0f, 0f), 90f);
            Assert.Equal(0f, right.X, 4);
            Assert.Equal(-1f, right.Z, 4);
            DdVec3 same = SkillVolleyLayoutRules.RotateAroundUp(new DdVec3(0.25f, 0.5f, -0.75f), 0f);
            Assert.Equal(0.25f, same.X, 5);
            Assert.Equal(0.5f, same.Y, 5);
            Assert.Equal(-0.75f, same.Z, 5);
            DdVec3 nan = SkillVolleyLayoutRules.RotateAroundUp(new DdVec3(1f, 2f, 3f), float.NaN);
            Assert.Equal(1f, nan.X);
            Assert.Equal(2f, nan.Y);
            Assert.Equal(3f, nan.Z);
        }

        // ==========================================================================================
        // ⑧ 预算/上限常量健康
        // ==========================================================================================

        [Fact]
        public void Limits_ArePositiveAndMonotonic()
        {
            Assert.Equal(12, SkillFxEventLimits.MaxVolleyCount);
            Assert.Equal(80, SkillFxEventLimits.MaxPacketsPerSecondPerSender);
            Assert.Equal(64, SkillFxEventLimits.MaxLiveRemoteProjectiles);
            Assert.True(SkillFxEventLimits.MaxCoordsAbs > 0f);
            Assert.True(SkillFxEventLimits.MinSpeed > 0f && SkillFxEventLimits.MaxSpeed > SkillFxEventLimits.MinSpeed);
            Assert.True(SkillFxEventLimits.MinMaxDist > 0f && SkillFxEventLimits.MaxMaxDist > SkillFxEventLimits.MinMaxDist);
            Assert.True(SkillFxEventLimits.MinLifeSeconds > 0f && SkillFxEventLimits.MaxLifeSeconds > SkillFxEventLimits.MinLifeSeconds);
            Assert.Equal(SkillProjectileExtras.MaxLifetime, SkillFxEventLimits.MaxLifeSeconds);
            Assert.True(SkillFxEventLimits.MinRadius > 0f && SkillFxEventLimits.MaxRadius > SkillFxEventLimits.MinRadius);
            Assert.True(SkillFxEventLimits.MinDuration > 0f && SkillFxEventLimits.MaxDuration > SkillFxEventLimits.MinDuration);
            Assert.True(SkillFxEventLimits.MinChainDuration > 0f && SkillFxEventLimits.MaxChainDuration > SkillFxEventLimits.MinChainDuration);
            Assert.True(SkillFxEventLimits.MaxSpreadDeg > 0f);
            Assert.True(SkillFxEventLimits.MaxRingRadius > 0f);
            Assert.True(SkillFxEventLimits.MinVfxScale > 0f && SkillFxEventLimits.MaxVfxScale > SkillFxEventLimits.MinVfxScale);
            Assert.True(SkillFxEventLimits.MinDelaySeconds >= 0f && SkillFxEventLimits.MaxDelaySeconds > SkillFxEventLimits.MinDelaySeconds);
            Assert.True(SkillFxEventLimits.MaxRollDeg > 0f);
            Assert.Equal(64, SkillFxEventLimits.MaxTokenLength);
            // Wave 3：陨石下坠时长钳制域
            Assert.Equal(0.5f, SkillFxEventLimits.MinMeteorDescentSeconds);
            Assert.Equal(30f, SkillFxEventLimits.MaxMeteorDescentSeconds);
            Assert.True(SkillFxEventLimits.MaxMeteorDescentSeconds > SkillFxEventLimits.MinMeteorDescentSeconds);
            // Boss 真身视觉补充批：陨石雨落点时/延迟钳制域（与 BossMechanicRules.Min/MaxMeteorFall 同域）
            Assert.Equal(0.3f, SkillFxEventLimits.MinMeteorStrikeFallSeconds);
            Assert.Equal(2f, SkillFxEventLimits.MaxMeteorStrikeFallSeconds);
            Assert.Equal(2f, SkillFxEventLimits.MaxMeteorStrikeDelaySeconds);
            Assert.True(SkillFxEventLimits.MaxMeteorStrikeFallSeconds > SkillFxEventLimits.MinMeteorStrikeFallSeconds);
            // 序列化端钳制也落到闭集内（写出去一定能被解析端原样接受）
            var v = new SkillFxProjectileVolley { Count = 999, Speed = 99999f, MaxDist = 99999f, LifeSeconds = 999f, VfxScale = 99f, WeaponScale = 99f };
            SkillFxEventPacket p;
            string err;
            Assert.True(SkillFxEventCodec.TryParse(SkillFxEventKind.ProjectileVolley, SkillFxEventCodec.SerializeVolley(v), out p, out err), err);
            Assert.Equal(12, p.Volley.Count);
            Assert.Equal(500f, p.Volley.Speed);
            Assert.Equal(200f, p.Volley.MaxDist);
            Assert.Equal(30f, p.Volley.LifeSeconds);
            Assert.Equal(4f, p.Volley.VfxScale);
            Assert.Equal(3f, p.Volley.WeaponScale);
        }
    }
}
