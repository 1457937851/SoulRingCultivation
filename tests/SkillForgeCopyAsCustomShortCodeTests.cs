using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §7.5.4）：短码六锁 —— 格式/本机防撞/字符集/长度与短码完整/唯一性/禁断言具体值。
    // ★禁断言任何一次真随机输出等于某串（天生 flaky）；固定桩只用于格式锁。
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeCopyAsCustomShortCodeTests
    {
        private static void WithProvider(Func<string> provider, Action body)
        {
            Func<string> saved = SkillForgeCopyAsCustom.ShortCodeProvider;
            try
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = provider;
                body();
            }
            finally
            {
                SkillForgeCopyAsCustom.ShortCodeProvider = saved;
            }
        }

        [Fact]
        public void Constants_MatchContract()
        {
            Assert.Equal(8, SkillForgeCopyAsCustom.ShortCodeLength);
            Assert.Equal(8, SkillForgeCopyAsCustom.MaxShortCodeRetries);
            Assert.Equal(64, SkillForgeCopyAsCustom.MaxSkillIdLength);
        }

        [Fact]
        public void Lock1_FormatAndStitching_WithFixedStub()
        {
            WithProvider(() => "k3f9x2ab", () =>
            {
                Assert.Equal("dd_custom_wanjiangui_k3f9x2ab",
                    SkillForgeCopyAsCustom.BuildSkillId("wanjiangui", null, null));
                Assert.Equal("dd_custom_w01_a01a_k3f9x2ab",
                    SkillForgeCopyAsCustom.BuildSkillId("烈焰斩", "W01_A01a", null));
                Assert.Equal("dd_custom_skill_k3f9x2ab",
                    SkillForgeCopyAsCustom.BuildSkillId("烈焰斩", "火球", null));
            });
        }

        [Fact]
        public void Lock2_CollisionRedrawsShortCode_BeforeSerialFallback()
        {
            var existing = new HashSet<string>(StringComparer.Ordinal) { "dd_custom_flame_slash_aaaaaaaa" };
            var queue = new Queue<string>();
            queue.Enqueue("aaaaaaaa");     // 首抽撞名
            queue.Enqueue("bbbbbbbb");     // 重抽命中空位
            WithProvider(() => queue.Count > 0 ? queue.Dequeue() : "cccccccc", () =>
            {
                Assert.Equal("dd_custom_flame_slash_bbbbbbbb",
                    SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", null, existing));
            });
        }

        [Fact]
        public void Lock2b_ExhaustedRetries_FallBackToSerial()
        {
            var existing = new HashSet<string>(StringComparer.Ordinal) { "dd_custom_flame_slash_aaaaaaaa" };
            int calls = 0;
            WithProvider(() => { calls++; return "aaaaaaaa"; }, () =>
            {
                string id = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", null, existing);
                Assert.Equal("dd_custom_flame_slash_2", id);
                Assert.Equal(SkillForgeCopyAsCustom.MaxShortCodeRetries + 1, calls);
                Assert.DoesNotContain(id, existing);
            });
        }

        private static bool IsLowerBase36(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z');
        }

        [Fact]
        public void Lock3_Charset_2000RealDraws_AreEightLowerBase36Chars()
        {
            const string prefix = "dd_custom_flame_slash_";
            WithProvider(null, () =>
            {
                for (int i = 0; i < 2000; i++)
                {
                    string id = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", null, null);
                    Assert.True(id.StartsWith(prefix, StringComparison.Ordinal), id);
                    string code = id.Substring(prefix.Length);
                    Assert.Equal(SkillForgeCopyAsCustom.ShortCodeLength, code.Length);
                    for (int k = 0; k < code.Length; k++)
                    {
                        char c = code[k];
                        Assert.True(IsLowerBase36(c), "非法字符 '" + c + "' in " + code);
                        Assert.True(c != '_' && !char.IsUpper(c), "短码不得含大写或下划线：" + code);
                    }
                }
            });
        }

        [Fact]
        public void Lock4_LengthAtMost64_ShortCodeAlwaysFullyVisible()
        {
            string longName = new string('a', 300);
            WithProvider(null, () =>
            {
                for (int i = 0; i < 50; i++)
                {
                    string id = SkillForgeCopyAsCustom.BuildSkillId(longName, null, null);
                    Assert.True(id.Length <= SkillForgeCopyAsCustom.MaxSkillIdLength, "超长：" + id.Length);
                    Assert.Equal(SkillForgeCopyAsCustom.MaxSkillIdLength, id.Length);
                    Assert.StartsWith("dd_custom_", id, StringComparison.Ordinal);
                    string tail = id.Substring(id.Length - SkillForgeCopyAsCustom.ShortCodeLength);
                    for (int k = 0; k < tail.Length; k++) Assert.True(IsLowerBase36(tail[k]), "短码非法：" + tail);
                    Assert.Equal('_', id[id.Length - SkillForgeCopyAsCustom.ShortCodeLength - 1]);
                    Assert.DoesNotContain("__", id.Substring("dd_custom_".Length));
                }
            });
        }

        [Fact]
        public void Lock5_Uniqueness_20000RealDraws_ZeroDuplicates()
        {
            const int draws = 20000;
            WithProvider(null, () =>
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < draws; i++)
                {
                    string id = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", null, null);
                    Assert.True(set.Add(id), "2 万次抽样出现重复短码：" + id + "（第 " + i + " 次）");
                }
                Assert.Equal(draws, set.Count);
            });
        }

        [Fact]
        public void Lock6_CryptoProvider_IsInjectedDelegate_AndNotFixedValue()
        {
            Func<string> provider = SkillForgeCopyAsCustom.CreateCryptoShortCode();
            Assert.NotNull(provider);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 200; i++)
            {
                string code = provider();
                Assert.Equal(SkillForgeCopyAsCustom.ShortCodeLength, code.Length);
                for (int k = 0; k < code.Length; k++) Assert.True(IsLowerBase36(code[k]), code);
                seen.Add(code);
            }
            // 只断言「不是恒定值」，不断言任何具体随机值（§7.5.4 禁断言具体值）
            Assert.True(seen.Count > 1, "真随机源退化为恒定输出");
        }

        [Fact]
        public void Lock6b_SameInputTwice_RealSource_ProducesDifferentIds()
        {
            // 同输入同输出是本次拍板要打破的性质：跨玩家防撞依赖不可预测短码
            WithProvider(null, () =>
            {
                string a = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", null);
                string b = SkillForgeCopyAsCustom.BuildSkillId("Flame Slash", "W01_A01a", null);
                Assert.NotEqual(a, b);
            });
        }
    }
}
