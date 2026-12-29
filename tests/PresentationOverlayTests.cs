using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-03a 演出覆盖层：编解码/回落/往返。
    public sealed class PresentationOverlayTests
    {
        private static PresentationOverlayEntry Full(string skillId)
        {
            return new PresentationOverlayEntry
            {
                SkillId = skillId,
                AnimSpec = "swing_longsword1; dash:1.2",
                SoundKey = "sfx_sword_hit",
                Volume = 0.85f,
                Pitch = 1.05f,
                VfxPreset = "nova",
                VfxColor = "#FFAA00",
                VfxScale = 1.5f,
                HasAnim = true,
                HasSound = true,
                HasVfx = true
            };
        }

        // ---------------- 编解码往返 ----------------

        [Fact]
        public void EncodeDecode_FullEntry_Roundtrips()
        {
            var e = Full("W01_A01");
            string raw = PresentationOverlay.Encode(new[] { e });
            var list = PresentationOverlay.Decode(raw);
            Assert.Single(list);
            var d = list[0];
            Assert.Equal("W01_A01", d.SkillId);
            Assert.Equal("swing_longsword1; dash:1.2", d.AnimSpec);
            Assert.Equal("sfx_sword_hit", d.SoundKey);
            Assert.Equal(0.85f, d.Volume);
            Assert.Equal(1.05f, d.Pitch);
            Assert.Equal("nova", d.VfxPreset);
            Assert.Equal("#FFAA00", d.VfxColor);
            Assert.Equal(1.5f, d.VfxScale);
            Assert.True(d.HasAnim);
            Assert.True(d.HasSound);
            Assert.True(d.HasVfx);
        }

        [Fact]
        public void EncodeDecode_PartialFlags_Roundtrips()
        {
            var e = new PresentationOverlayEntry { SkillId = "B18_P03", SoundKey = "none", Volume = 0.5f, Pitch = 1.1f, HasSound = true };
            string raw = PresentationOverlay.Encode(new[] { e });
            var d = Assert.Single(PresentationOverlay.Decode(raw));
            Assert.True(d.HasSound);
            Assert.False(d.HasAnim);
            Assert.False(d.HasVfx);
            Assert.Equal("none", d.SoundKey);
        }

        [Fact]
        public void Encode_SkipsEmptyAndNullSkillId()
        {
            var entries = new List<PresentationOverlayEntry>
            {
                new PresentationOverlayEntry { SkillId = "" },
                new PresentationOverlayEntry { SkillId = "W01_A01" }, // 三组都未覆盖 → 空条目
                new PresentationOverlayEntry { SkillId = "W01_A02", AnimSpec = "none", HasAnim = true }
            };
            string raw = PresentationOverlay.Encode(entries);
            var list = PresentationOverlay.Decode(raw);
            Assert.Single(list);
            Assert.Equal("W01_A02", list[0].SkillId);
        }

        [Fact]
        public void Decode_BadRows_AreSkippedNotThrown()
        {
            string raw = "garbage-without-pipes;W01_A01|anim|sound|1|1|vfx|#fff|1|7";
            var list = PresentationOverlay.Decode(raw);
            Assert.Single(list);
            Assert.Equal("W01_A01", list[0].SkillId);
            Assert.True(list[0].HasAnim && list[0].HasSound && list[0].HasVfx);
        }

        [Fact]
        public void Encode_EmptyList_IsEmptyString()
        {
            Assert.Equal("", PresentationOverlay.Encode(null));
            Assert.Equal("", PresentationOverlay.Encode(new List<PresentationOverlayEntry>()));
        }

        // ---------------- 口径归一查找 ----------------

        [Fact]
        public void TryGetEntry_MatchesNormalizedSkillId()
        {
            string raw = PresentationOverlay.Encode(new[] { Full("W01_A01") });
            PresentationOverlayEntry e;
            Assert.True(PresentationOverlay.TryGetEntry(raw, "W01_active_1", out e));
            Assert.Equal("W01_A01", e.SkillId);
            Assert.True(PresentationOverlay.TryGetEntry(raw, "w01_a01", out e));
        }

        [Fact]
        public void TryGetEntry_Miss_ReturnsFalse()
        {
            string raw = PresentationOverlay.Encode(new[] { Full("W01_A01") });
            PresentationOverlayEntry e;
            Assert.False(PresentationOverlay.TryGetEntry(raw, "W02_A01", out e));
            Assert.False(PresentationOverlay.TryGetEntry("", "W01_A01", out e));
        }

        // ---------------- 覆盖优先 / 回落基线 ----------------

        [Fact]
        public void Apply_OverlayWinsAndBaselineFallsBack()
        {
            var baseline = new SkillPresentationRowV2
            {
                SkillId = "W01_A01",
                AnimSpec = "swing_longsword0",
                SoundKey = "sfx_axe_hit",
                Volume = 1f,
                Pitch = 1f,
                VfxPreset = "slash",
                VfxColor = "#FFFFFF",
                VfxScale = 1f
            };
            var e = new PresentationOverlayEntry
            {
                SkillId = "W01_A01",
                AnimSpec = "dodge",
                VfxPreset = "nova",
                VfxColor = "#FF0000",
                VfxScale = 2f,
                HasAnim = true,
                HasVfx = true
            };
            string raw = PresentationOverlay.Encode(new[] { e });
            var row = PresentationOverlay.Apply("W01_A01", baseline, raw);
            Assert.Equal("dodge", row.AnimSpec);           // 覆盖
            Assert.Equal("sfx_axe_hit", row.SoundKey);      // 回落基线
            Assert.Equal("nova", row.VfxPreset);           // 覆盖
            Assert.Equal("#FF0000", row.VfxColor);
            Assert.Equal(2f, row.VfxScale);
        }

        [Fact]
        public void Apply_NullBaseline_ReturnsOverlayOnly()
        {
            var e = Full("W01_A01");
            string raw = PresentationOverlay.Encode(new[] { e });
            var row = PresentationOverlay.Apply("W01_A01", null, raw);
            Assert.Equal("W01_A01", row.SkillId);
            Assert.Equal("swing_longsword1; dash:1.2", row.AnimSpec);
            Assert.Equal("sfx_sword_hit", row.SoundKey);
        }

        [Fact]
        public void Apply_DoesNotMutateSharedBaseline()
        {
            var baseline = new SkillPresentationRowV2 { SkillId = "W01_A01", AnimSpec = "swing_longsword0" };
            var e = new PresentationOverlayEntry { SkillId = "W01_A01", AnimSpec = "dodge", HasAnim = true };
            PresentationOverlay.Apply("W01_A01", baseline, PresentationOverlay.Encode(new[] { e }));
            Assert.Equal("swing_longsword0", baseline.AnimSpec); // 共享缓存未被改
        }

        [Fact]
        public void Apply_ExplicitEmptyAnim_OverridesToNone()
        {
            var baseline = new SkillPresentationRowV2 { SkillId = "W01_A01", AnimSpec = "swing_longsword0" };
            var e = new PresentationOverlayEntry { SkillId = "W01_A01", AnimSpec = "", HasAnim = true };
            var row = PresentationOverlay.Apply("W01_A01", baseline, PresentationOverlay.Encode(new[] { e }));
            Assert.Equal("", row.AnimSpec); // 显式空 = 不播动作
        }

        [Fact]
        public void Apply_SliderOnlyEntry_DoesNotSwallowBaseline()
        {
            // 仅动音量/音调/特效滑条（键/预设为空）不得吞基线音效/特效；覆盖语义 = 有键才覆盖，滑条仅修饰已有
            var baseline = new SkillPresentationRowV2
            {
                SkillId = "W01_A01",
                SoundKey = "sfx_axe_hit",
                Volume = 1f,
                Pitch = 1f,
                VfxPreset = "slash",
                VfxColor = "#FFFFFF",
                VfxScale = 1f
            };
            var e = new PresentationOverlayEntry
            {
                SkillId = "W01_A01",
                Volume = 0.5f,
                Pitch = 1.2f,
                VfxColor = "#FF0000",
                VfxScale = 2f,
                HasSound = true,
                HasVfx = true
            };
            var row = PresentationOverlay.Apply("W01_A01", baseline, PresentationOverlay.Encode(new[] { e }));
            Assert.Equal("sfx_axe_hit", row.SoundKey); // 键空不覆盖，基线音效保留
            Assert.Equal(1f, row.Volume);
            Assert.Equal(1f, row.Pitch);
            Assert.Equal("slash", row.VfxPreset);       // 预设空不覆盖，基线特效保留
            Assert.Equal("#FFFFFF", row.VfxColor);
            Assert.Equal(1f, row.VfxScale);
        }

        // ---------------- SoulSaveCodec 键往返 ----------------

        [Fact]
        public void SoulSaveCodec_PresOverlayKey_Roundtrips()
        {
            var data = new SoulSaveData { Level = 3, PresentationOverlayText = PresentationOverlay.Encode(new[] { Full("W01_A01") }) };
            var target = new Dictionary<string, string>();
            SoulSaveCodec.Encode(data, target);
            Assert.True(target.ContainsKey(SoulSaveCodec.KeyPresOverlay));
            var decoded = SoulSaveCodec.Decode(target);
            Assert.Equal(data.PresentationOverlayText, decoded.PresentationOverlayText);
        }

        [Fact]
        public void SoulSaveCodec_NoOverlayKey_DecodesEmpty()
        {
            var target = new Dictionary<string, string> { { SoulSaveCodec.KeySchemaVersion, "3" }, { SoulSaveCodec.KeyLevel, "1" } };
            var decoded = SoulSaveCodec.Decode(target);
            Assert.Equal("", decoded.PresentationOverlayText);
        }

        [Fact]
        public void PresOverlayKey_SingleSource_EqualsSaveCodec()
        {
            Assert.Equal(SoulSaveCodec.KeyPresOverlay, PresentationOverlay.Key);
        }

        [Fact]
        public void Decode_ReturnsIndependentLists_CacheDoesNotLeakMutation()
        {
            string raw = PresentationOverlay.Encode(new[] { Full("W01_A01") });
            var a = PresentationOverlay.Decode(raw);
            var b = PresentationOverlay.Decode(raw);
            Assert.Equal(a.Count, b.Count);
            a.Clear();
            var c = PresentationOverlay.Decode(raw);
            Assert.Single(c); // 缓存未因 a.Clear 被污染
        }
    }
}
