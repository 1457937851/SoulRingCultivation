using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    [Collection("StaticRuntimeState")]
    public sealed class BoneSpecialTests : IDisposable
    {
        private readonly bool _origEnglish;

        public BoneSpecialTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void All_ContainsEightDistinctSpecials()
        {
            Assert.Equal(8, BoneSpecial.All.Count);
            Assert.NotNull(BoneSpecial.Get("fire"));
            Assert.NotNull(BoneSpecial.Get("wind"));
            Assert.Null(BoneSpecial.Get("nonexistent"));
        }

        [Theory]
        [InlineData("fire", 0, 6f)]
        [InlineData("fire", -100, 6f)]
        [InlineData("fire", 25000, 9f)]
        [InlineData("fire", 50000, 12f)]
        [InlineData("fire", 100000, 12f)]
        public void Value_ScalesWithYearAndCapsAtFiftyThousand(string id, int year, float expected)
        {
            var def = BoneSpecial.Get(id);
            Assert.Equal(expected, BoneSpecial.Value(def, year), 3);
        }

        [Fact]
        public void Value_CapIsExactlyDoubleAtFiftyThousandAndBeyond()
        {
            var def = BoneSpecial.Get("soul");
            Assert.NotNull(def);

            // 统一口径：0 年 = 基础值，5 万年 = 2.0 倍（不存在 2.5 倍死钳制）
            Assert.Equal(def.Base, BoneSpecial.Value(def, 0), 3);
            Assert.Equal(def.Base * 2f, BoneSpecial.Value(def, 50000), 3);
            Assert.Equal(def.Base * 2f, BoneSpecial.Value(def, 100000), 3);
            Assert.Equal(def.Base * 2f, BoneSpecial.Value(def, int.MaxValue), 3);
        }

        [Theory]
        [InlineData("Surtling", "fire")]
        [InlineData("Fenring", "frost")]
        [InlineData("Deathsquito", "lightning")]
        [InlineData("Blob", "poison")]
        [InlineData("Bat", "blood")]
        [InlineData("Ghost", "blood")]
        [InlineData("Troll", "iron")]
        [InlineData("Skeleton", "soul")]
        [InlineData("Wraith", "soul")]
        [InlineData("wraith", "soul")]
        [InlineData("WRAITH", "soul")]
        [InlineData("Boar", "wind")]
        public void Roll_MapsKnownMonstersDeterministically(string monsterName, string expectedId)
        {
            string id = BoneSpecial.Roll(monsterName, 10000, _ => throw new InvalidOperationException("should not fallback"));
            Assert.Equal(expectedId, id);
        }

        [Fact]
        public void Roll_WraithNoLongerDuplicatedInBloodBranch()
        {
            // Bug #11：wraith 曾同时出现在 blood 与 soul 分支，导致 soul 词条永远不命中
            Func<int, int> noFallback = _ => throw new InvalidOperationException("should not fallback");
            Assert.Equal("soul", BoneSpecial.Roll("Wraith", 10000, noFallback));
            Assert.Equal("soul", BoneSpecial.Roll("gd_king", 10000, noFallback));
            Assert.Equal("blood", BoneSpecial.Roll("Ghost", 10000, noFallback));
            Assert.Equal("blood", BoneSpecial.Roll("Seeker", 10000, noFallback));
        }

        [Fact]
        public void Roll_UsesInjectedRngFallback_WhenMonsterIsUnknown()
        {
            string id = BoneSpecial.Roll("UnknownCreature", 10000, count =>
            {
                Assert.Equal(8, count);
                return 6; // "soul"
            });

            Assert.Equal("soul", id);
        }

        [Fact]
        public void DisplayAndDisplayCsv_FormatInChineseAndEnglish()
        {
            L.UseEnglish = false;
            // 元素词条＝百分比放大 + 定值追加（2026-12-29 尘二次拍板）：同时显示放大 % 与定值点数；吸血/灵韵等其它词条口径不变
            Assert.Equal("烈焰 火伤+12% +12", BoneSpecial.Display("fire", 50000));
            Assert.Equal("烈焰 火伤+6% +6 · 灵韵 魂力+12", BoneSpecial.DisplayCsv("fire,soul", 0));

            L.UseEnglish = true;
            Assert.Equal("Flame Fire DMG+12% +12", BoneSpecial.Display("fire", 50000));
            Assert.Equal("Flame Fire DMG+6% +6 · Soul Grace Spirit+12", BoneSpecial.DisplayCsv("fire,soul", 0));
        }
    }
}
