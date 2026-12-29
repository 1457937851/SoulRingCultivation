using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M8-03b CSV 回流导出器：行格式 / 转义拒绝 / 幂等。
    public sealed class PresentationCsvExporterTests
    {
        private const string Sample =
            "skill_id|anim_spec|effect_text|sound_key|volume|pitch|vfx_preset|vfx_color|vfx_scale\n" +
            "W01_A01|swing_longsword1|剑鸣炸响|file:hit_slash_light.wav|1.00|0.99|slash|#E6F0FF|1.55\n" +
            "W01_A02|none|万剑归宗|file:sword_volley.wav|0.95|1.00|orbit|#D9E6FF|1.25";

        // ---------------- 行格式 ----------------

        [Fact]
        public void FormatRow_ProducesNineColumns()
        {
            var row = new SkillPresentationRowV2
            {
                SkillId = "W01_A01",
                AnimSpec = "swing_longsword1",
                EffectText = "描述",
                SoundKey = "sfx_hit",
                Volume = 1f,
                Pitch = 0.99f,
                VfxPreset = "slash",
                VfxColor = "#E6F0FF",
                VfxScale = 1.55f
            };
            string line;
            string error;
            Assert.True(PresentationCsvExporter.FormatRow(row, out line, out error));
            Assert.Equal("W01_A01|swing_longsword1|描述|sfx_hit|1.00|0.99|slash|#E6F0FF|1.55", line);
            Assert.Null(error);
        }

        [Fact]
        public void FormatRow_RejectsSeparatorInField()
        {
            var row = new SkillPresentationRowV2 { SkillId = "W01_A01", AnimSpec = "a|b", Volume = 1f, Pitch = 1f, VfxScale = 1f };
            string line;
            string error;
            Assert.False(PresentationCsvExporter.FormatRow(row, out line, out error));
            Assert.Contains("|", error);
        }

        [Fact]
        public void FormatRow_RejectsNewlineInField()
        {
            var row = new SkillPresentationRowV2 { SkillId = "W01_A01", EffectText = "a\nb", Volume = 1f, Pitch = 1f, VfxScale = 1f };
            string line;
            string error;
            Assert.False(PresentationCsvExporter.FormatRow(row, out line, out error));
            Assert.Contains("换行", error);
        }

        [Fact]
        public void FormatRow_RejectsEmptySkillId()
        {
            var row = new SkillPresentationRowV2 { SkillId = "" };
            string line;
            string error;
            Assert.False(PresentationCsvExporter.FormatRow(row, out line, out error));
        }

        // ---------------- 覆盖回流 ----------------

        [Fact]
        public void ApplyOverlays_UpdatesExistingRow_PreservesEffectText()
        {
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
            List<PresentationCsvChange> changes;
            List<string> skipped;
            string error;
            string result = PresentationCsvExporter.ApplyOverlays(Sample, new[] { e }, out changes, out skipped, out error);
            Assert.Null(error);
            Assert.Single(changes);
            Assert.Equal(2, changes[0].Line);
            Assert.Equal("W01_A01", changes[0].SkillId);
            Assert.Contains("dodge", changes[0].NewLine);
            Assert.Contains("nova", changes[0].NewLine);
            Assert.Contains("#FF0000", changes[0].NewLine);
            Assert.Contains("2.00", changes[0].NewLine);
            // effect_text 不被覆盖层改动
            Assert.Contains("剑鸣炸响", changes[0].NewLine);
            // 未覆盖字段回落：sound_key 保持原值
            Assert.Contains("file:hit_slash_light.wav", changes[0].NewLine);
        }

        [Fact]
        public void ApplyOverlays_SkipsUnknownSkillId()
        {
            var e = new PresentationOverlayEntry { SkillId = "CUST_01", AnimSpec = "dodge", HasAnim = true };
            List<PresentationCsvChange> changes;
            List<string> skipped;
            string error;
            string result = PresentationCsvExporter.ApplyOverlays(Sample, new[] { e }, out changes, out skipped, out error);
            Assert.Null(error);
            Assert.Empty(changes);
            Assert.Single(skipped);
            Assert.Equal("CUST_01", skipped[0]);
            Assert.Equal(Sample, result); // 无改动 = 原样返回
        }

        [Fact]
        public void ApplyOverlays_UnchangedRow_NoDiff()
        {
            // 覆盖值与原行一致 → 不应产生差异
            var e = new PresentationOverlayEntry
            {
                SkillId = "W01_A02",
                AnimSpec = "none",
                SoundKey = "file:sword_volley.wav",
                Volume = 0.95f,
                Pitch = 1f,
                VfxPreset = "orbit",
                VfxColor = "#D9E6FF",
                VfxScale = 1.25f,
                HasAnim = true, HasSound = true, HasVfx = true
            };
            List<PresentationCsvChange> changes;
            List<string> skipped;
            string error;
            string result = PresentationCsvExporter.ApplyOverlays(Sample, new[] { e }, out changes, out skipped, out error);
            Assert.Null(error);
            Assert.Empty(changes);
            Assert.Equal(Sample, result);
        }

        // ---------------- 幂等 ----------------

        [Fact]
        public void ApplyOverlays_IsIdempotent()
        {
            var entries = new[]
            {
                new PresentationOverlayEntry { SkillId = "W01_A01", AnimSpec = "dodge", VfxPreset = "nova", VfxColor = "#FF0000", VfxScale = 2f, HasAnim = true, HasVfx = true }
            };
            Assert.True(PresentationCsvExporter.IsIdempotent(Sample, entries));
        }

        [Fact]
        public void ApplyOverlays_InvalidCsv_ReturnsError()
        {
            List<PresentationCsvChange> changes;
            List<string> skipped;
            string error;
            Assert.Null(PresentationCsvExporter.ApplyOverlays("", null, out changes, out skipped, out error));
            Assert.NotNull(error);
        }
    }
}
