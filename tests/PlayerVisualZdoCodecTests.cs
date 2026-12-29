using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 玩家 ZDO 轻量视觉镜像：魂环年份 CSV 的编解码与 ZDO 键名契约
    public sealed class PlayerVisualZdoCodecTests
    {
        private static AbsorbedRingRecord Ring(int slot, int year)
        {
            return new AbsorbedRingRecord { Slot = slot, Year = year };
        }

        [Fact]
        public void FormatRingYears_EmitsPositiveYearsInOrder_AndSkipsNullAndNonPositive()
        {
            var rings = new List<AbsorbedRingRecord>
            {
                Ring(1, 423),
                null,
                Ring(2, 0),
                Ring(3, 1760),
                Ring(4, -5),
                Ring(5, 100000),
            };

            Assert.Equal("423,1760,100000", PlayerVisualZdoCodec.FormatRingYears(rings));
        }

        [Fact]
        public void RingYears_RoundTripsThroughZdoString()
        {
            var rings = new List<AbsorbedRingRecord>
            {
                Ring(1, 423),
                Ring(2, 764),
                Ring(3, 1760),
                Ring(4, 5000),
                Ring(5, 12000),
                Ring(6, 20000),
                Ring(7, 50000),
                Ring(8, 80000),
                Ring(9, 100000),
            };

            string encoded = PlayerVisualZdoCodec.FormatRingYears(rings);
            int[] decoded = PlayerVisualZdoCodec.ParseRingYears(encoded);

            Assert.Equal("423,764,1760,5000,12000,20000,50000,80000,100000", encoded);
            Assert.Equal(new[] { 423, 764, 1760, 5000, 12000, 20000, 50000, 80000, 100000 }, decoded);
            // 再次编码必须字节级一致，保证 ZDO 脏标记不会因往返抖动而反复同步
            Assert.Equal(encoded, PlayerVisualZdoCodec.FormatRingYears(Array.ConvertAll(decoded, y => Ring(1, y))));
        }

        [Fact]
        public void RingYears_SingleEntryRoundTrips()
        {
            string encoded = PlayerVisualZdoCodec.FormatRingYears(new[] { Ring(1, 1) });

            Assert.Equal("1", encoded);
            Assert.Equal(new[] { 1 }, PlayerVisualZdoCodec.ParseRingYears(encoded));
        }

        [Fact]
        public void FormatRingYears_ReturnsEmptyForNullAndEmptyInput()
        {
            Assert.Equal("", PlayerVisualZdoCodec.FormatRingYears(null));
            Assert.Equal("", PlayerVisualZdoCodec.FormatRingYears(Array.Empty<AbsorbedRingRecord>()));
            Assert.Equal("", PlayerVisualZdoCodec.FormatRingYears(new AbsorbedRingRecord[] { null, Ring(1, 0) }));
        }

        [Fact]
        public void ParseRingYears_ReturnsEmptyForBlankOrNullInput()
        {
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears(null));
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears(""));
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears("   "));
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears(",,"));
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears(", , ,"));
        }

        [Fact]
        public void ParseRingYears_TrimsSegments_AndDropsInvalidEntries()
        {
            Assert.Equal(new[] { 423, 764 }, PlayerVisualZdoCodec.ParseRingYears(" 423 , 764 "));
            Assert.Equal(new[] { 100, 200 }, PlayerVisualZdoCodec.ParseRingYears("abc, 100, ,-5,0,200"));
            Assert.Equal(new[] { 7 }, PlayerVisualZdoCodec.ParseRingYears("99999999999999999999,7"));
            // 小数写法整段丢弃，不四舍五入
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears("8.7"));
        }

        [Fact]
        public void ParseRingYears_KeepsOrderAndDuplicatesInsteadOfDeduplicating()
        {
            Assert.Equal(new[] { 9000, 423, 9000 }, PlayerVisualZdoCodec.ParseRingYears("9000,423,9000"));
        }

        [Fact]
        public void ZdoKeys_KeepStableWireContract()
        {
            // 这些键名是双端同步协议的一部分，改名会静默丢掉队友视角的血条/武魂/魂环/体型/染色显示
            Assert.Equal("dd_vis_hp", PlayerVisualZdoCodec.KeyHealthRatio);
            Assert.Equal("dd_vis_on", PlayerVisualZdoCodec.KeySoulActive);
            Assert.Equal("dd_vis_sid", PlayerVisualZdoCodec.KeySoulId);
            Assert.Equal("dd_vis_morph", PlayerVisualZdoCodec.KeyMorphMode);
            Assert.Equal("dd_vis_rings", PlayerVisualZdoCodec.KeyRingYears);
            Assert.Equal("dd_vis_scale", PlayerVisualZdoCodec.KeyScale);
            Assert.Equal("dd_vis_tint", PlayerVisualZdoCodec.KeyTint);
            Assert.Equal("dd_vis_snd", PlayerVisualZdoCodec.KeySnd);
            Assert.Equal("dd_vis_pose", PlayerVisualZdoCodec.KeyPose);
            Assert.Equal("dd_vis_fly", PlayerVisualZdoCodec.KeyFlying);
        }

        [Fact]
        public void PlayerVisualState_DefaultsMatchUnawakenedFreshPlayer()
        {
            var state = new PlayerVisualState();

            Assert.Equal(1f, state.HealthRatio);
            Assert.False(state.SoulActive);
            Assert.Equal("", state.SoulId);
            Assert.Equal(0, state.MorphMode);
            Assert.Empty(state.RingYears);
            // 新增字段缺省哨兵必须为 0：与 ZDO GetInt 的 0 默认值一致，旧存档/缺字段自动走降级回落
            Assert.Equal(0, state.ScaleByte);
            Assert.Equal(0, state.TintPacked);
            // M7-05 齿轮：0 = 自动哨兵（与 dd_vis_snd/dd_vis_pose 缺省一致）
            Assert.Equal(0, state.SndByte);
            Assert.Equal(0, state.PoseByte);
            Assert.False(state.Flying);
            Assert.Empty(PlayerVisualZdoCodec.ParseRingYears(PlayerVisualZdoCodec.FormatRingYears(new AbsorbedRingRecord[0])));
        }

        [Fact]
        public void PlayerVisualState_Constructors_KeepCompatDefaultsAndNullSafe()
        {
            var five = new PlayerVisualState(0.5f, true, "S01", 1, new[] { 423 });
            Assert.Equal(0.5f, five.HealthRatio, 3);
            Assert.True(five.SoulActive);
            Assert.Equal("S01", five.SoulId);
            Assert.Equal(1, five.MorphMode);
            Assert.Equal(new[] { 423 }, five.RingYears);
            // 5 参构造缺省哨兵为 0
            Assert.Equal(0, five.ScaleByte);
            Assert.Equal(0, five.TintPacked);

            var seven = new PlayerVisualState(0.5f, true, "S01", 2, new[] { 423 }, 216, 0xFF8C40);
            Assert.Equal(216, seven.ScaleByte);
            Assert.Equal(0xFF8C40, seven.TintPacked);
            Assert.Equal(2, seven.MorphMode);

            // null 入参同样安全回落，不抛异常
            var nullSafe = new PlayerVisualState(1f, false, null, 0, null);
            Assert.Equal("", nullSafe.SoulId);
            Assert.Empty(nullSafe.RingYears);
        }

        // ---------- 缩放量化（M4 工单 01 切片 A：dd_vis_scale 8-bit 通道） ----------

        [Theory]
        [InlineData(1.15f, 38)]
        [InlineData(1.30f, 76)] // 注意：1.30f 的 float32 真值是 1.299999952…，t×255=76.4999 取 76 而非 77
        [InlineData(1.42f, 107)]
        [InlineData(1.69f, 176)]
        [InlineData(1.846f, 216)]
        public void QuantizeScale_FixedPointsMatchWireBytes(float scale, int expectedByte)
        {
            Assert.Equal(expectedByte, BeastScaleRules.QuantizeScale(scale));
            // 解包后必须落在量化步长内（±1/255）
            float back = BeastScaleRules.DequantizeScale(expectedByte);
            Assert.InRange(back, scale - (1f / 255f) - 0.0001f, scale + (1f / 255f) + 0.0001f);
        }

        [Fact]
        public void QuantizeScale_IdempotentAcrossFullByteRange_PreventsZdoDirtyJitter()
        {
            // 二次量化幂等：Quantize(Dequantize(q)) == q 对全部 0..255 成立，
            // 防止解包-重打包往返引入抖动导致 ZDO 脏标记反复同步
            for (int q = 0; q <= 255; q++)
            {
                float scale = BeastScaleRules.DequantizeScale(q);
                Assert.Equal(q, BeastScaleRules.QuantizeScale(scale));
            }
        }

        [Fact]
        public void QuantizeScale_InvalidAndOutOfRangeInputsCollapseToSafeEnds()
        {
            Assert.Equal(0, BeastScaleRules.QuantizeScale(0.5f));
            Assert.Equal(0, BeastScaleRules.QuantizeScale(-1f));
            Assert.Equal(0, BeastScaleRules.QuantizeScale(float.NaN));
            Assert.Equal(0, BeastScaleRules.QuantizeScale(float.PositiveInfinity));
            Assert.Equal(0, BeastScaleRules.QuantizeScale(float.NegativeInfinity));
            Assert.Equal(0, BeastScaleRules.QuantizeScale(BeastScaleRules.VisualScaleMin));   // 恰在 1.0 → 0
            Assert.Equal(255, BeastScaleRules.QuantizeScale(3.0f));                          // 越界钳到 255
            Assert.Equal(255, BeastScaleRules.QuantizeScale(BeastScaleRules.VisualScaleMax)); // 恰在 2.0 → 255
        }

        [Fact]
        public void DequantizeScale_ClampsOutOfRangeBytes()
        {
            Assert.Equal(1f, BeastScaleRules.DequantizeScale(0), 6);
            Assert.Equal(2f, BeastScaleRules.DequantizeScale(255), 6);
            Assert.Equal(1f, BeastScaleRules.DequantizeScale(-1), 6);
            Assert.Equal(1f, BeastScaleRules.DequantizeScale(int.MinValue), 6);
            Assert.Equal(2f, BeastScaleRules.DequantizeScale(256), 6);
            Assert.Equal(2f, BeastScaleRules.DequantizeScale(9999), 6);
        }

        // ---------- 染色 24-bit 打包/解包与 Hex（M4 工单 01 切片 A：dd_vis_tint 通道） ----------

        [Fact]
        public void BeastTint_PackUnpackRoundTrips24BitRgb()
        {
            var tint = new BeastTint(0.5f, 1f, 0.5f, 1f);
            int packed = tint.ToColor24();
            Assert.Equal(0x80FF80, packed); // 127.5→128, 255, 127.5→128

            BeastTint back = BeastTint.FromColor24(packed);
            Assert.Equal(128 / 255f, back.R, 6);
            Assert.Equal(1f, back.G, 6);
            Assert.Equal(128 / 255f, back.B, 6);
            Assert.Equal(1f, back.A, 6); // 解包 A 恒为 1（染色不透明）

            // 二次打包幂等，防 ZDO 脏标记抖动
            Assert.Equal(packed, back.ToColor24());
        }

        [Fact]
        public void BeastTint_ToColor24_ClampsOutOfRangeAndNonFinite()
        {
            Assert.Equal(0xFFFF00, new BeastTint(2f, 1f, 0f, 1f).ToColor24()); // 2.0→255 钳制，0→0
            Assert.Equal(0x000000, new BeastTint(-1f, 0f, 0f, 1f).ToColor24()); // 负值→0
            Assert.Equal(0x000000, new BeastTint(float.NaN, 0f, 0f, 1f).ToColor24()); // NaN→0
            Assert.Equal(0x008080, new BeastTint(float.PositiveInfinity, 0.5f, 0.5f, 1f).ToColor24()); // Inf→0，其余通道正常
            Assert.Equal(0x008080, new BeastTint(float.NaN, 0.5f, 0.5f, 1f).ToColor24());
        }

        [Fact]
        public void BeastTint_ToHexRgb_UsesUppercaseInvariantFormat()
        {
            Assert.Equal("#FF8C40", new BeastTint(1f, 0.55f, 0.25f, 1f).ToHexRgb()); // 255,140.25→140,63.75→64
            Assert.Equal("#80FF80", new BeastTint(0.5f, 1f, 0.5f, 1f).ToHexRgb());
            Assert.Equal("#000000", new BeastTint(0f, 0f, 0f, 1f).ToHexRgb());
        }

        [Fact]
        public void BeastTint_FromColor24_MasksToLow24Bits()
        {
            BeastTint back = BeastTint.FromColor24(-16777216 | 0x123456); // 高位置脏位
            Assert.Equal(0x12 / 255f, back.R, 6);
            Assert.Equal(0x34 / 255f, back.G, 6);
            Assert.Equal(0x56 / 255f, back.B, 6);
            Assert.Equal(1f, back.A, 6);
        }

        [Fact]
        public void Codec_DelegatesScaleToSingleSourceRules_TintLivesOnlyInBeastTint()
        {
            // 单真源委托：codec 只保留缩放量化就近入口；染色打包唯一入口是 BeastTint（工单 02 切片 C2
            // 已删除死转发 PackTint/UnpackTint，宿主层直接调 ToColor24/FromColor24）。
            Assert.Equal(BeastScaleRules.QuantizeScale(1.42f), PlayerVisualZdoCodec.QuantizeScale(1.42f));
            Assert.Equal(BeastScaleRules.DequantizeScale(107), PlayerVisualZdoCodec.DequantizeScale(107), 6);

            // BeastTint 量化编解码往返契约：ToColor24/FromColor24 仍锁死 24-bit RGB 精度与 A=1
            BeastTint tint = BeastFormRules.TintFor("S01");
            int packed = tint.ToColor24();
            BeastTint roundTrip = BeastTint.FromColor24(packed);
            Assert.Equal(tint.R, roundTrip.R, 6);
            Assert.Equal(tint.G, roundTrip.G, 6);
            Assert.Equal(tint.B, roundTrip.B, 6);
            Assert.Equal(1f, roundTrip.A, 6);

            BeastTint unpacked = BeastTint.FromColor24(0x80FF80);
            Assert.Equal(128 / 255f, unpacked.R, 6);
            Assert.Equal(1f, unpacked.G, 6);
            Assert.Equal(128 / 255f, unpacked.B, 6);
            Assert.Equal(1f, unpacked.A, 6);

            // TintFor 与 WuhunData.ById 联动：S01 表内 tint_rgb 必须被采纳（数据/内嵌兜底口径一致）
            WuhunDef def = WuhunData.ById("S01");
            Assert.NotNull(def);
            Assert.False(string.IsNullOrEmpty(def.TintRgb), "S01 缺 tint_rgb，表数据或内嵌兜底漂移");
            BeastTint parsed;
            Assert.True(BeastTint.TryParseHex(def.TintRgb, out parsed));
            Assert.Equal(parsed.ToColor24(), tint.ToColor24());
        }

        [Fact]
        public void ResolveRemoteHealthRatio_ConsumesSyncedRatio_AndClampsToUnitRange()
        {
            Assert.Equal(0.42f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, 0.42f, true, 1.0f), 3);
            Assert.Equal(1f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, 1.35f, true, 0.5f), 3);
            Assert.Equal(0f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, 0f, true, 0.8f), 3);
        }

        [Fact]
        public void ResolveRemoteHealthRatio_ReturnsZeroWhenDead_AndFallsBackWhenUnsynced()
        {
            Assert.Equal(0f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(true, 0.75f, true, 0.75f), 3);
            Assert.Equal(0.65f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, -1f, false, 0.65f), 3);
            Assert.Equal(1f, PlayerVisualZdoCodec.ResolveRemoteHealthRatio(false, float.NaN, true, 1.2f), 3);
        }
    }
}
