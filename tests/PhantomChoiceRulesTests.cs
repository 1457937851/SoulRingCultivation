using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M7-05 齿轮：声音/pose 选择索引字节编解码 + 越界回退 + JSON 编解码 + 默认选型（纯函数离线锁契约）
    public sealed class PhantomChoiceRulesTests
    {
        // ---------- 索引字节编解码（dd_vis_snd / dd_vis_pose 线格式） ----------

        [Fact]
        public void EncodeIndex_AutoAndOutOfRange_UseSentinelAndClamp()
        {
            Assert.Equal(0, PhantomChoiceCodec.EncodeIndex(-1));
            Assert.Equal(0, PhantomChoiceCodec.EncodeIndex(-5));
            Assert.Equal(0, PhantomChoiceCodec.EncodeIndex(int.MinValue));
            Assert.Equal(1, PhantomChoiceCodec.EncodeIndex(0));
            Assert.Equal(255, PhantomChoiceCodec.EncodeIndex(254));
            Assert.Equal(255, PhantomChoiceCodec.EncodeIndex(255));
            Assert.Equal(255, PhantomChoiceCodec.EncodeIndex(9999));
        }

        [Fact]
        public void DecodeIndex_AutoSentinel_MapsToMinusOne()
        {
            Assert.Equal(-1, PhantomChoiceCodec.DecodeIndex(0));
            Assert.Equal(-1, PhantomChoiceCodec.DecodeIndex(-1));
            Assert.Equal(-1, PhantomChoiceCodec.DecodeIndex(int.MinValue));
            Assert.Equal(0, PhantomChoiceCodec.DecodeIndex(1));
            Assert.Equal(254, PhantomChoiceCodec.DecodeIndex(255));
        }

        [Fact]
        public void EncodeDecode_RoundTripsAcrossFullByteRange()
        {
            for (int i = 0; i <= 254; i++)
            {
                int encoded = PhantomChoiceCodec.EncodeIndex(i);
                Assert.Equal(i, PhantomChoiceCodec.DecodeIndex(encoded));
            }
        }

        [Fact]
        public void ResolveIndex_OutOfRangeAndEmptyTable_FallBackToAuto()
        {
            // 字节 0 = 自动
            Assert.Equal(-1, PhantomChoiceCodec.ResolveIndex(0, 3));
            // 合法索引
            Assert.Equal(0, PhantomChoiceCodec.ResolveIndex(1, 3));
            Assert.Equal(2, PhantomChoiceCodec.ResolveIndex(3, 3));
            // 越界（名表变化后索引 >= count）回退默认
            Assert.Equal(-1, PhantomChoiceCodec.ResolveIndex(4, 3));
            Assert.Equal(-1, PhantomChoiceCodec.ResolveIndex(200, 3));
            // 空表回退默认
            Assert.Equal(-1, PhantomChoiceCodec.ResolveIndex(1, 0));
            Assert.Equal(-1, PhantomChoiceCodec.ResolveIndex(1, -1));
        }

        [Fact]
        public void IndexInList_OrdinalExactMatch_ElseAuto()
        {
            var names = new List<string> { "sfx_a", "sfx_b", "sfx_c" };
            Assert.Equal(1, PhantomChoiceCodec.IndexInList(names, "sfx_b"));
            Assert.Equal(0, PhantomChoiceCodec.IndexInList(names, "sfx_a"));
            Assert.Equal(2, PhantomChoiceCodec.IndexInList(names, "sfx_c"));
            Assert.Equal(-1, PhantomChoiceCodec.IndexInList(names, "sfx_B")); // 大小写敏感，不折叠
            Assert.Equal(-1, PhantomChoiceCodec.IndexInList(names, "nope"));
            Assert.Equal(-1, PhantomChoiceCodec.IndexInList(names, ""));
            Assert.Equal(-1, PhantomChoiceCodec.IndexInList(names, null));
            Assert.Equal(-1, PhantomChoiceCodec.IndexInList(null, "sfx_a"));
        }

        // ---------- 默认选型（空名 = 自动） ----------

        [Fact]
        public void PhantomChoice_Default_IsAutoOnBothAxes()
        {
            var d = PhantomChoice.Default;
            Assert.True(d.IsDefault);
            Assert.True(d.IsAutoSnd);
            Assert.True(d.IsAutoPose);
            Assert.Equal("", d.SndName);
            Assert.Equal("", d.PoseName);

            var explicitChoice = new PhantomChoice("sfx_roar", "");
            Assert.False(explicitChoice.IsAutoSnd);
            Assert.True(explicitChoice.IsAutoPose);
            Assert.False(explicitChoice.IsDefault);
        }

        [Fact]
        public void PhantomChoice_NullCtor_CoalescesToEmpty()
        {
            var c = new PhantomChoice(null, null);
            Assert.Equal("", c.SndName);
            Assert.Equal("", c.PoseName);
            Assert.True(c.IsDefault);
        }

        // ---------- JSON 编解码（本地持久化 schema） ----------

        [Fact]
        public void Json_SerializeTryParse_RoundTripsNames()
        {
            var dict = new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase)
            {
                { "S04", new PhantomChoice("sfx_dragon_roar", "attack1") },
                { "B01", new PhantomChoice("", "attack_bite") },
            };

            string json = PhantomChoiceJson.Serialize(dict);
            Dictionary<string, PhantomChoice> parsed;
            Assert.True(PhantomChoiceJson.TryParse(json, out parsed));
            Assert.NotNull(parsed);
            Assert.Equal(2, parsed.Count);
            Assert.Equal("sfx_dragon_roar", parsed["S04"].SndName);
            Assert.Equal("attack1", parsed["S04"].PoseName);
            Assert.Equal("", parsed["B01"].SndName);
            Assert.Equal("attack_bite", parsed["B01"].PoseName);
        }

        [Fact]
        public void Json_Serialize_OmitsDefaultEntries()
        {
            var dict = new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase)
            {
                { "S04", PhantomChoice.Default },
                { "B01", new PhantomChoice("sfx_roar", "") },
            };
            string json = PhantomChoiceJson.Serialize(dict);
            // 默认条目不落盘；仅保留非默认条目
            Assert.DoesNotContain("\"S04\"", json);
            Assert.Contains("\"B01\"", json);
            Dictionary<string, PhantomChoice> parsed;
            Assert.True(PhantomChoiceJson.TryParse(json, out parsed));
            Assert.Single(parsed);
            Assert.Equal("sfx_roar", parsed["B01"].SndName);
        }

        [Fact]
        public void Json_TryParse_EmptyGarbageAndTrailingJunk_ReturnFalse()
        {
            Dictionary<string, PhantomChoice> parsed;
            Assert.False(PhantomChoiceJson.TryParse(null, out parsed));
            Assert.False(PhantomChoiceJson.TryParse("", out parsed));
            Assert.False(PhantomChoiceJson.TryParse("   ", out parsed));
            Assert.False(PhantomChoiceJson.TryParse("{ not json", out parsed));
            // 无 overrides 键 → 合法空覆盖（全默认，不报坏文件）
            Assert.True(PhantomChoiceJson.TryParse("{\"version\":1}", out parsed));
            Assert.Empty(parsed);
            Assert.False(PhantomChoiceJson.TryParse("{\"version\":1} trailing", out parsed));
        }

        [Fact]
        public void Json_TryParse_MissingFieldsDefaultToAuto_AndUnknownKeysTolerated()
        {
            // 缺 snd/pose → 自动；未知键容忍；version 只读
            string json = "{\"version\":1,\"overrides\":{\"S04\":{\"pose\":\"attack1\",\"future\":\"x\"}}}";
            Dictionary<string, PhantomChoice> parsed;
            Assert.True(PhantomChoiceJson.TryParse(json, out parsed));
            Assert.Equal("", parsed["S04"].SndName);
            Assert.Equal("attack1", parsed["S04"].PoseName);
        }

        [Fact]
        public void Json_Serialize_EscapesQuotesAndBackslashes()
        {
            var dict = new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase)
            {
                { "S04", new PhantomChoice("sfx\"x\\y", "pose\nline") },
            };
            string json = PhantomChoiceJson.Serialize(dict);
            Dictionary<string, PhantomChoice> parsed;
            Assert.True(PhantomChoiceJson.TryParse(json, out parsed));
            Assert.Equal("sfx\"x\\y", parsed["S04"].SndName);
            Assert.Equal("pose\nline", parsed["S04"].PoseName);
        }

        // ---------- 齿轮r5：面板 sortingOrder 抬升（动态读 InventoryGui 真实值 + 余量） ----------

        [Fact]
        public void Raise_AddsMarginAboveInvGui()
        {
            Assert.Equal(610, PhantomChoiceSorting.Raise(560, 50, 560));
            Assert.Equal(750, PhantomChoiceSorting.Raise(700, 50, 560));
            Assert.Equal(1050, PhantomChoiceSorting.Raise(1000, 50, 560));
        }

        [Fact]
        public void Raise_NeverBelowFallback()
        {
            // invGui 很低（如 0）时，target 仍不低于 fallback，保证至少盖过低值 canvas
            Assert.Equal(560, PhantomChoiceSorting.Raise(0, 50, 560));
            Assert.Equal(560, PhantomChoiceSorting.Raise(-10, 50, 560));
        }

        [Fact]
        public void Raise_SanitizesNegativeMarginAndFallback()
        {
            Assert.Equal(560, PhantomChoiceSorting.Raise(560, -50, 560));  // 负 margin 收敛 0
            Assert.Equal(610, PhantomChoiceSorting.Raise(560, 50, -999));  // 负 fallback 收敛 0，不抬高 target
        }

        [Fact]
        public void Raise_ClampsIntOverflow()
        {
            Assert.Equal(int.MaxValue, PhantomChoiceSorting.Raise(int.MaxValue - 10, 50, 0));
            Assert.Equal(int.MaxValue, PhantomChoiceSorting.Raise(int.MaxValue, 50, 0));
        }
    }
}
