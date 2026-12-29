using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：数据模型不变量 + 线形编解码单源（spec §2.1 / §2.2）。
    public sealed class GrowthRouteCodecTests
    {
        private static GrowthRouteState Route(string wuhun, params string[] slotPairs)
        {
            var state = new GrowthRouteState { WuhunId = wuhun ?? "" };
            for (int i = 0; i + 1 < slotPairs.Length; i += 2)
            {
                int slot = int.Parse(slotPairs[i]);
                state.Slots[slot] = slotPairs[i + 1];
            }
            return state;
        }

        // ---------------- 模型不变量 ----------------

        [Fact]
        public void Model_FreshState_IsEmptyWithTenSlotsAndSixIndependentPresets()
        {
            GrowthRouteState s = new GrowthRouteState();
            Assert.Equal("", s.WuhunId);
            Assert.Equal(10, s.Slots.Length);
            Assert.True(GrowthRouteRules.IsEmptyRoute(s));
            Assert.Equal(GrowthRouteRules.SlotArrayLength, s.Slots.Length);
            Assert.Equal(6, s.Presets.Length);
            for (int i = 0; i < s.Presets.Length; i++)
            {
                Assert.NotNull(s.Presets[i]);
                Assert.True(GrowthRouteRules.IsEmptyPreset(s.Presets[i]));
                Assert.Equal(10, s.Presets[i].Slots.Length);
                for (int j = i + 1; j < s.Presets.Length; j++) Assert.NotSame(s.Presets[i], s.Presets[j]);
            }
            Assert.Equal(9, GrowthRouteRules.SlotCount);
            Assert.Equal(7, GrowthRouteRules.TrueBodySlot);
            Assert.Equal(6, GrowthRouteRules.MaxPresets);
        }

        [Fact]
        public void Model_SetSlot_RejectsReservedSlotAndOutOfRange_NeverWritesSlot7()
        {
            GrowthRouteState s = new GrowthRouteState { WuhunId = "W01" };
            Assert.False(GrowthRouteRules.SetSlot(s.Slots, 7, "W01_A01a"));
            Assert.Equal("", s.Slots[7]);
            Assert.False(GrowthRouteRules.SetSlot(s.Slots, 0, "W01_A01a"));
            Assert.False(GrowthRouteRules.SetSlot(s.Slots, 10, "W01_A01a"));
            Assert.False(GrowthRouteRules.SetSlot(null, 1, "W01_A01a"));
            Assert.True(GrowthRouteRules.SetSlot(s.Slots, 1, "W01_A01a"));
            Assert.Equal("W01_A01a", GrowthRouteRules.GetSlot(s.Slots, 1));
            Assert.Equal("", GrowthRouteRules.GetSlot(s.Slots, 9));
            Assert.Equal("", GrowthRouteRules.GetSlot(null, 1));
            Assert.True(GrowthRouteRules.SetSlot(s.Slots, 1, null));
            Assert.Equal("", s.Slots[1]);
        }

        [Fact]
        public void Model_IsRouteSlot_And_PresetIndex_TruthTable()
        {
            for (int slot = 1; slot <= 9; slot++)
            {
                Assert.Equal(slot != 7, GrowthRouteRules.IsRouteSlot(slot));
            }
            Assert.False(GrowthRouteRules.IsRouteSlot(0));
            Assert.False(GrowthRouteRules.IsRouteSlot(10));
            for (int i = -1; i <= 7; i++)
            {
                Assert.Equal(i >= 0 && i < 6, GrowthRouteRules.IsValidPresetIndex(i));
            }
        }

        [Fact]
        public void Model_IsEmpty_RequiresWuhunAndAtLeastOneSlot()
        {
            Assert.True(GrowthRouteRules.IsEmptyRoute(null));
            Assert.True(GrowthRouteRules.IsEmptyRoute(new GrowthRouteState()));
            Assert.True(GrowthRouteRules.IsEmptyRoute(new GrowthRouteState { WuhunId = "W01" }));
            var withSlotNoWuhun = new GrowthRouteState();
            withSlotNoWuhun.Slots[1] = "W01_A01a";
            Assert.True(GrowthRouteRules.IsEmptyRoute(withSlotNoWuhun));
            Assert.False(GrowthRouteRules.IsEmptyRoute(Route("W01", "1", "W01_A01a")));
            Assert.Equal(1, GrowthRouteRules.CountAssigned(Route("W01", "1", "W01_A01a").Slots));

            Assert.True(GrowthRouteRules.IsEmptyPreset(null));
            Assert.True(GrowthRouteRules.IsEmptyPreset(new GrowthRoutePreset { WuhunId = "W01" }));
            var preset = new GrowthRoutePreset { WuhunId = "W01" };
            preset.Slots[2] = "W01_A01a";
            Assert.False(GrowthRouteRules.IsEmptyPreset(preset));
        }

        [Fact]
        public void Model_Normalize_EnforcesInvariantsWithoutTouchingInput()
        {
            GrowthRouteState dirty = Route("W01", "1", "W01_A01a", "7", "BAD_SLOT7", "3", "W01_A06a");
            dirty.Slots[0] = "JUNK";
            dirty.Presets[0].WuhunId = "W01";
            dirty.Presets[0].Slots[2] = "W01_A02a";
            dirty.Presets[0].Slots[7] = "BAD";
            dirty.Presets[1].WuhunId = "W01";   // 无槽 ⇒ 归一后视为空预设

            GrowthRouteState n = GrowthRouteRules.Normalize(dirty);
            Assert.NotSame(dirty, n);
            Assert.Equal("W01", n.WuhunId);
            Assert.Equal("", n.Slots[0]);
            Assert.Equal("", n.Slots[7]);
            Assert.Equal("W01_A01a", n.Slots[1]);
            Assert.Equal("W01_A06a", n.Slots[3]);
            // 入参未被动
            Assert.Equal("BAD_SLOT7", dirty.Slots[7]);
            Assert.Equal("JUNK", dirty.Slots[0]);

            Assert.Equal(6, n.Presets.Length);
            Assert.Equal("W01", n.Presets[0].WuhunId);
            Assert.Equal("W01_A02a", n.Presets[0].Slots[2]);
            Assert.Equal("", n.Presets[0].Slots[7]);
            Assert.True(GrowthRouteRules.IsEmptyPreset(n.Presets[1]));

            // 非法武魂 ⇒ 视作无路线，槽全清
            GrowthRouteState badWuhun = Route("bad wuhun", "1", "W01_A01a");
            GrowthRouteState nb = GrowthRouteRules.Normalize(badWuhun);
            Assert.Equal("", nb.WuhunId);
            Assert.Equal("", nb.Slots[1]);
        }

        [Fact]
        public void Model_Clone_IsDeepCopy()
        {
            GrowthRouteState src = Route("W01", "1", "W01_A01a");
            src.Presets[2].WuhunId = "W01";
            src.Presets[2].Slots[4] = "W01_A04a";
            GrowthRouteState copy = GrowthRouteRules.Clone(src);
            Assert.NotSame(src, copy);
            Assert.NotSame(src.Slots, copy.Slots);
            Assert.NotSame(src.Presets, copy.Presets);
            Assert.NotSame(src.Presets[2], copy.Presets[2]);
            Assert.Equal("W01_A01a", copy.Slots[1]);
            Assert.Equal("W01_A04a", copy.Presets[2].Slots[4]);
            copy.Slots[1] = "CHANGED";
            copy.Presets[2].Slots[4] = "CHANGED";
            Assert.Equal("W01_A01a", src.Slots[1]);
            Assert.Equal("W01_A04a", src.Presets[2].Slots[4]);
        }

        // ---------------- 路线编码 / 解码往返 ----------------

        [Fact]
        public void Route_Encode_ExactWire_AscendingSlots_EmptySlotsOmitted()
        {
            GrowthRouteState s = Route("W01", "5", "W01_A01b", "1", "W01_A01a", "3", "W01_A06a");
            string wire = GrowthRouteCodec.EncodeRoute(s);
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a;5=W01_A01b", wire);
            // 确定性：同模型同串
            Assert.Equal(wire, GrowthRouteCodec.EncodeRoute(s));
        }

        [Fact]
        public void Route_RoundTrip_FullNineMinusSeven()
        {
            GrowthRouteState s = Route("W01",
                "1", "W01_A01a", "2", "W01_A02a", "3", "W01_A03a", "4", "W01_A04a",
                "5", "W01_A05a", "6", "W01_A06a", "8", "W01_A08a", "9", "W01_A09a");
            string wire = GrowthRouteCodec.EncodeRoute(s);
            Assert.Equal("W01|1=W01_A01a;2=W01_A02a;3=W01_A03a;4=W01_A04a;5=W01_A05a;6=W01_A06a;8=W01_A08a;9=W01_A09a", wire);
            GrowthRouteState decoded;
            string error;
            Assert.True(GrowthRouteCodec.TryDecodeRoute(wire, out decoded, out error), error ?? "");
            Assert.Equal("W01", decoded.WuhunId);
            for (int slot = 1; slot <= 9; slot++)
            {
                Assert.Equal(slot == 7 ? "" : s.Slots[slot], decoded.Slots[slot]);
            }
            Assert.Equal("", decoded.Slots[0]);
            Assert.Equal(wire, GrowthRouteCodec.EncodeRoute(decoded));
        }

        [Fact]
        public void Route_EmptyModel_EncodesEmptyAndDecodesEmpty()
        {
            Assert.Equal("", GrowthRouteCodec.EncodeRoute(new GrowthRouteState()));
            Assert.Equal("", GrowthRouteCodec.EncodeRoute(null));
            Assert.Equal("", GrowthRouteCodec.EncodeRoute(new GrowthRouteState { WuhunId = "W01" }));
            GrowthRouteState decoded;
            string error;
            Assert.True(GrowthRouteCodec.TryDecodeRoute("", out decoded, out error), error ?? "");
            Assert.Equal("", decoded.WuhunId);
            Assert.True(GrowthRouteRules.IsEmptyRoute(decoded));
            Assert.True(GrowthRouteCodec.TryDecodeRoute(null, out decoded, out error), error ?? "");
            Assert.True(GrowthRouteRules.IsEmptyRoute(decoded));
        }

        [Fact]
        public void Preset_RoundTrip_AndEmpty()
        {
            var p = new GrowthRoutePreset { WuhunId = "W01" };
            p.Slots[2] = "W01_A02a";
            p.Slots[8] = "W01_A08a";
            string wire = GrowthRouteCodec.EncodePreset(p);
            Assert.Equal("W01|2=W01_A02a;8=W01_A08a", wire);
            GrowthRoutePreset decoded;
            string error;
            Assert.True(GrowthRouteCodec.TryDecodePreset(wire, out decoded, out error), error ?? "");
            Assert.Equal("W01", decoded.WuhunId);
            Assert.Equal("W01_A02a", decoded.Slots[2]);
            Assert.Equal("W01_A08a", decoded.Slots[8]);
            Assert.Equal("", decoded.Slots[1]);

            Assert.Equal("", GrowthRouteCodec.EncodePreset(new GrowthRoutePreset()));
            Assert.True(GrowthRouteCodec.TryDecodePreset("", out decoded, out error), error ?? "");
            Assert.True(GrowthRouteRules.IsEmptyPreset(decoded));
        }

        // ---------------- 拒收分支（整条拒收，绝不半解析） ----------------

        [Theory]
        [InlineData("W01|7=W01_A01a")]
        [InlineData("W01|1=W01_A01a;7=W01_A06a")]
        [InlineData("W01|7=")]
        public void Decode_RejectsSlot7(string wire)
        {
            GrowthRouteState state;
            string error;
            Assert.False(GrowthRouteCodec.TryDecodeRoute(wire, out state, out error));
            Assert.Contains("第 7 槽", error);
            Assert.True(GrowthRouteRules.IsEmptyRoute(state));
        }

        [Theory]
        [InlineData("W01|0=W01_A01a")]
        [InlineData("W01|10=W01_A01a")]
        [InlineData("W01|01=W01_A01a")]
        [InlineData("W01|a=W01_A01a")]
        [InlineData("W01|+1=W01_A01a")]
        [InlineData("W01|=W01_A01a")]
        public void Decode_RejectsInvalidSlotNumber(string wire)
        {
            GrowthRouteState state;
            string error;
            Assert.False(GrowthRouteCodec.TryDecodeRoute(wire, out state, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Decode_RejectsDuplicateSlot()
        {
            GrowthRouteState state;
            string error;
            Assert.False(GrowthRouteCodec.TryDecodeRoute("W01|1=W01_A01a;1=W01_A02a", out state, out error));
            Assert.Contains("重复", error);
            // 不半解析：第一段也不得留在出参里
            Assert.True(GrowthRouteRules.IsEmptyRoute(state));
        }

        [Theory]
        [InlineData("W01")]
        [InlineData("W01|")]
        [InlineData("W01|1=W01_A01a;")]
        [InlineData("W01|;1=W01_A01a")]
        [InlineData("W01|1=W01_A01a|2=W01_A02a")]
        [InlineData("W01|1=W01_A01a=extra")]
        [InlineData("W01|1W01_A01a")]
        [InlineData("|1=W01_A01a")]
        [InlineData("W01|1=")]
        [InlineData(" W01|1=W01_A01a")]
        [InlineData("W01 |1=W01_A01a")]
        public void Decode_RejectsMalformedShapes(string wire)
        {
            GrowthRouteState state;
            string error;
            Assert.False(GrowthRouteCodec.TryDecodeRoute(wire, out state, out error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.True(GrowthRouteRules.IsEmptyRoute(state));
        }

        [Fact]
        public void Decode_RejectsOverlongSkillId_AndAcceptsExactMax()
        {
            string okId = new string('a', GrowthRouteRules.MaxSkillIdLength);
            GrowthRouteState ok;
            string error;
            Assert.True(GrowthRouteCodec.TryDecodeRoute("W01|1=" + okId, out ok, out error), error ?? "");
            Assert.Equal(okId, ok.Slots[1]);

            string tooLong = new string('a', GrowthRouteRules.MaxSkillIdLength + 1);
            GrowthRouteState bad;
            Assert.False(GrowthRouteCodec.TryDecodeRoute("W01|1=" + tooLong, out bad, out error));
            Assert.Contains("超长", error);
            Assert.True(GrowthRouteRules.IsEmptyRoute(bad));
        }

        [Fact]
        public void Decode_RejectsOverlongWuhunId()
        {
            string tooLong = "W" + new string('1', GrowthRouteRules.MaxWuhunIdLength);
            GrowthRouteState state;
            string error;
            Assert.False(GrowthRouteCodec.TryDecodeRoute(tooLong + "|1=W01_A01a", out state, out error));
            Assert.Contains("武魂 id", error);
        }

        [Fact]
        public void Encode_RejectsInvalidModels()
        {
            string wire, error;
            // 第 7 槽有值
            GrowthRouteState slot7 = Route("W01", "1", "W01_A01a");
            slot7.Slots[7] = "W01_A07a";
            Assert.False(GrowthRouteCodec.TryEncodeRoute(slot7, out wire, out error));
            Assert.Equal("", wire);
            Assert.Contains("第 7 槽", error);

            // 超长 skill id
            GrowthRouteState overlong = Route("W01", "1", new string('a', GrowthRouteRules.MaxSkillIdLength + 1));
            Assert.False(GrowthRouteCodec.TryEncodeRoute(overlong, out wire, out error));
            Assert.Contains("超长", error);

            // 无武魂却有槽
            var noWuhun = new GrowthRouteState();
            noWuhun.Slots[1] = "W01_A01a";
            Assert.False(GrowthRouteCodec.TryEncodeRoute(noWuhun, out wire, out error));
            Assert.Contains("武魂", error);

            // 合法空路线 ⇒ true + 空串
            Assert.True(GrowthRouteCodec.TryEncodeRoute(new GrowthRouteState { WuhunId = "W01" }, out wire, out error));
            Assert.Equal("", wire);
            Assert.Null(error);
        }

        [Fact]
        public void EncodeDecode_EscapesSeparatorsInIds_RoundTrips()
        {
            var s = new GrowthRouteState { WuhunId = "W01" };
            string weird = "weird;id=with|seps,and\\slash";
            s.Slots[4] = weird;
            string wire = GrowthRouteCodec.EncodeRoute(s);
            Assert.Contains("\\;", wire);
            GrowthRouteState decoded;
            string error;
            Assert.True(GrowthRouteCodec.TryDecodeRoute(wire, out decoded, out error), error ?? "");
            Assert.Equal(weird, decoded.Slots[4]);
            Assert.Equal(1, GrowthRouteRules.CountAssigned(decoded.Slots));
        }

        // ---------------- 新文件纪律（Gate b 零 catch 额度 + 纯 Core） ----------------

        [Fact]
        public void NegativeLock_SixNewGrowthRouteCoreFiles_ZeroCatch_NoUnityOrBepInEx()
        {
            string[] files =
            {
                "GrowthRouteModel.cs", "GrowthRouteCodec.cs", "GrowthRouteGrantRules.cs",
                "GrowthRoutePreviewRules.cs", "GrowthRoutePickRules.cs", "GrowthRouteForgeRules.cs"
            };
            foreach (string file in files)
            {
                string raw = SourceLockKit.StripComments(ReadSource("src", "Core", file));
                Assert.Empty(Regex.Matches(raw, @"\bcatch\b"));
                Assert.DoesNotContain("UnityEngine", raw);
                Assert.DoesNotContain("BepInEx", raw);
                Assert.DoesNotContain("Task.Run", raw);
                Assert.DoesNotContain("System.Threading", raw);
                Assert.DoesNotContain("static readonly Dictionary", raw);
                Assert.DoesNotContain("static readonly List", raw);
            }
        }

        // ---------------- helpers ----------------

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
