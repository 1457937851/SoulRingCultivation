using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6-04 食物快捷栏编解码：6 槽往返 / 老存档空串兼容 / customData 转义 / 畸形输入不抛
    public sealed class FoodQuickbarCodecTests
    {
        private static FoodQuickbarSlotData Slot(string prefab, int stack = 1, Dictionary<string, string> cd = null)
        {
            return new FoodQuickbarSlotData
            {
                Prefab = prefab,
                Stack = stack,
                Quality = 1,
                Variant = 0,
                CrafterID = 0L,
                CrafterName = "",
                WorldLevel = 0,
                CustomData = cd,
            };
        }

        [Fact]
        public void Encode_EmptySlots_YieldsEmptyString()
        {
            var slots = new List<FoodQuickbarSlotData>();
            for (int i = 0; i < 6; i++) slots.Add(null);
            Assert.Equal("", FoodQuickbarCodec.Encode(slots));
        }

        [Fact]
        public void RoundTrip_PreservesAllFieldsIncludingCustomData()
        {
            var cd = new Dictionary<string, string>
            {
                { "dd_food_recipe", "meal_spirit_stew" },
                { "dd_food_lv", "42" },
                { "dd_food_year", "100000" },
                { "dd_food_created_at", "1.718E+09" },
            };
            var slots = new List<FoodQuickbarSlotData>
            {
                Slot("Honey", 10),
                Slot("dd_food_meal_spirit_stew", 1, cd),
                Slot("MeadHealthMinor", 5),
                null, null, null,
            };

            string encoded = FoodQuickbarCodec.Encode(slots);
            Assert.NotEqual("", encoded);

            List<FoodQuickbarSlotData> decoded = FoodQuickbarCodec.Decode(encoded);
            Assert.Equal(6, decoded.Count);

            Assert.NotNull(decoded[0]);
            Assert.Equal("Honey", decoded[0].Prefab);
            Assert.Equal(10, decoded[0].Stack);

            Assert.NotNull(decoded[1]);
            Assert.Equal("dd_food_meal_spirit_stew", decoded[1].Prefab);
            Assert.Equal(1, decoded[1].Stack);
            Assert.NotNull(decoded[1].CustomData);
            Assert.Equal("meal_spirit_stew", decoded[1].CustomData["dd_food_recipe"]);
            Assert.Equal("42", decoded[1].CustomData["dd_food_lv"]);

            Assert.NotNull(decoded[2]);
            Assert.Equal("MeadHealthMinor", decoded[2].Prefab);
            Assert.Equal(5, decoded[2].Stack);

            Assert.Null(decoded[3]);
            Assert.Null(decoded[4]);
            Assert.Null(decoded[5]);
        }

        [Fact]
        public void Decode_EmptyOrGarbage_YieldsEmptyContainer_NoThrow()
        {
            Assert.Equal(6, FoodQuickbarCodec.Decode("").Count);
            Assert.Equal(6, FoodQuickbarCodec.Decode(null).Count);

            List<FoodQuickbarSlotData> garbage = FoodQuickbarCodec.Decode("|||bogus||||");
            Assert.Equal(6, garbage.Count);
            Assert.All(garbage, s => Assert.True(s == null || s.IsEmpty));
        }

        [Fact]
        public void Escaping_RoundTripsTabNewlineAndPipeInFieldValues()
        {
            var cd = new Dictionary<string, string>
            {
                { "note", "a\tb\nc|d\\e" },
            };
            var slots = new List<FoodQuickbarSlotData>
            {
                Slot("Honey", 3, cd),
                null, null, null, null, null,
            };
            slots[0].CrafterName = "craft|er\tX";

            string encoded = FoodQuickbarCodec.Encode(slots);
            List<FoodQuickbarSlotData> decoded = FoodQuickbarCodec.Decode(encoded);

            Assert.Equal("craft|er\tX", decoded[0].CrafterName);
            Assert.Equal("a\tb\nc|d\\e", decoded[0].CustomData["note"]);
        }

        [Fact]
        public void Decode_SlotCountNeverExceedsSix()
        {
            // 恶意超长输入（7 段）也只取前 6 段
            string raw = "a\t1\t1\t0\t0\t\t0\t|a\t2\t1\t0\t0\t\t0\t|a\t3\t1\t0\t0\t\t0\t|a\t4\t1\t0\t0\t\t0\t|a\t5\t1\t0\t0\t\t0\t|a\t6\t1\t0\t0\t\t0\t|a\t7\t1\t0\t0\t\t0\t";
            List<FoodQuickbarSlotData> decoded = FoodQuickbarCodec.Decode(raw);
            Assert.Equal(6, decoded.Count);
        }
    }
}
