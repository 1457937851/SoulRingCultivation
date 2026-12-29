using System.Collections.Generic;
using System.Collections.ObjectModel;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §6.2 / D8b / D17）：老档精确清理规则。离线至少 10 例（下表全部覆盖）。
    public sealed class LegacyCharacterPurgeRulesTests
    {
        private static Dictionary<string, string> FullDict()
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i < SoulSaveCodec.S1PlayerKeys.Length; i++) d[SoulSaveCodec.S1PlayerKeys[i]] = "x";
            for (int i = 0; i < SoulSaveCodec.LegacyRemovedKeys.Length; i++) d[SoulSaveCodec.LegacyRemovedKeys[i]] = "x";
            d[SoulFoodCodec.KeyActiveFoods] = "a=1";
            d[SoulFoodRules.KeyElixirReadyAt] = "111";
            d[SoulFoodRules.KeyMeadWindowEndsAt] = "222";
            d[WorldProfileFoodKeys.KeyCdWorldUid] = "333";
            d[SoulSaveCodec.KeyMigrationNotice] = "notice";
            d[SoulFoodCodec.KeyElixirCdPrefix + "a"] = "1";
            d[SoulFoodCodec.KeyElixirCdPrefix + "b"] = "2";
            d[FoodQuickbarCodec.KeyFoodQuickbar] = "quickbar";
            d["someVanillaKey"] = "keep";
            return d;
        }

        [Fact]
        public void Purge_All15S1Keys_AreRemoved()
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i < SoulSaveCodec.S1PlayerKeys.Length; i++) d[SoulSaveCodec.S1PlayerKeys[i]] = "v";
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(15, r.RemovedCount);
            Assert.Empty(d);
            Assert.Equal(0, r.KeptCount);
        }

        [Fact]
        public void Purge_DdTune_IsRemoved_RegressionGuard()
        {
            // 专门一例防回归：KeyTune 字面是 "DdTune"（无 dd_ 前缀）⇒ 前缀扫删不掉它，必须走显式白名单
            var d = new Dictionary<string, string> { { "DdTune", "W01_A01a:5:2" } };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(1, r.RemovedCount);
            Assert.False(d.ContainsKey("DdTune"));
            Assert.Contains("DdTune", (IEnumerable<string>)r.RemovedKeys);
        }

        [Fact]
        public void Purge_FoodQuickbar_IsKept()
        {
            var d = new Dictionary<string, string> { { FoodQuickbarCodec.KeyFoodQuickbar, "qb" }, { "dd_level", "10" } };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(1, r.RemovedCount);
            Assert.Equal("qb", d[FoodQuickbarCodec.KeyFoodQuickbar]);
            Assert.Equal(1, r.KeptCount);
        }

        [Fact]
        public void Purge_ElixirPrefixFamily_AllRemoved()
        {
            var d = new Dictionary<string, string>
            {
                { "dd_food_cd_until:a", "1" },
                { "dd_food_cd_until:b", "2" },
                { "dd_food_cd_until:blood_sausage", "3" },
                { "dd_food_cd_until", "9" },
                { "dd_food_cd_untilx", "keep" }
            };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(4, r.RemovedCount);
            Assert.Equal(new[] { "keep" }, new List<string>(d.Values));
            Assert.True(d.ContainsKey("dd_food_cd_untilx"));
        }

        [Fact]
        public void Purge_LegacyFoodAndMigrationKeys_AllRemoved()
        {
            var d = new Dictionary<string, string>
            {
                { SoulFoodCodec.KeyActiveFoods, "a" },
                { SoulFoodRules.KeyElixirReadyAt, "1" },
                { SoulFoodRules.KeyMeadWindowEndsAt, "2" },
                { WorldProfileFoodKeys.KeyCdWorldUid, "3" },
                { SoulSaveCodec.KeyMigrationNotice, "n" }
            };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(5, r.RemovedCount);
            Assert.Empty(d);
        }

        [Fact]
        public void Purge_LegacyRemovedKeys14_AllRemoved()
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i < SoulSaveCodec.LegacyRemovedKeys.Length; i++) d[SoulSaveCodec.LegacyRemovedKeys[i]] = "v";
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(14, r.RemovedCount);
            Assert.Empty(d);
        }

        [Fact]
        public void Purge_VanillaKeys_AreKept()
        {
            var d = new Dictionary<string, string> { { "someVanillaKey", "v" }, { "dq", "3" }, { "dd_level", "10" } };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(1, r.RemovedCount);
            Assert.Equal(2, r.KeptCount);
            Assert.Equal("v", d["someVanillaKey"]);
            Assert.Equal("3", d["dq"]);
        }

        [Fact]
        public void Purge_EmptyDict_IsIdempotentNoOp()
        {
            var d = new Dictionary<string, string>();
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(0, r.RemovedCount);
            Assert.Equal(0, r.KeptCount);
            Assert.Empty(r.RemovedKeys);
            PurgeResult r2 = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(0, r2.RemovedCount);
        }

        [Fact]
        public void Purge_AlreadyPurged_SecondCallZeroRemoval()
        {
            var d = new Dictionary<string, string>
            {
                { "dd_level", "10" },
                { LegacyCharacterPurgeRules.LegacyPurgedKey, "1" },
                { FoodQuickbarCodec.KeyFoodQuickbar, "qb" }
            };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(0, r.RemovedCount);
            Assert.Equal(3, r.KeptCount);
            Assert.True(d.ContainsKey("dd_level"));

            // 正常流程：先 Purge 后写标记，二次调用幂等
            var clean = new Dictionary<string, string> { { "dd_level", "10" }, { "dd_exp", "0" } };
            PurgeResult first = LegacyCharacterPurgeRules.Purge(clean);
            Assert.Equal(2, first.RemovedCount);
            LegacyCharacterPurgeRules.MarkPurged(clean);
            Assert.True(LegacyCharacterPurgeRules.IsPurged(clean));
            PurgeResult second = LegacyCharacterPurgeRules.Purge(clean);
            Assert.Equal(0, second.RemovedCount);
            Assert.Equal(1, second.KeptCount);
        }

        [Fact]
        public void Purge_NullDict_DoesNotThrow()
        {
            PurgeResult r = LegacyCharacterPurgeRules.Purge(null);
            Assert.NotNull(r);
            Assert.Equal(0, r.RemovedCount);
            Assert.Equal(0, r.KeptCount);
            Assert.Empty(r.RemovedKeys);
        }

        [Fact]
        public void Purge_ReadOnlyDict_DoesNotThrow_AndDoesNotMisdelete()
        {
            var inner = new Dictionary<string, string> { { "dd_level", "10" }, { "someVanillaKey", "v" } };
            var readonlyDict = new ReadOnlyDictionary<string, string>(inner);
            PurgeResult r = LegacyCharacterPurgeRules.Purge(readonlyDict);
            Assert.Equal(0, r.RemovedCount);
            Assert.Equal(2, r.KeptCount);
            Assert.Equal(2, inner.Count);
        }

        [Fact]
        public void Purge_FutureVersionKeys_AreNotMisdeleted()
        {
            var d = new Dictionary<string, string>
            {
                { "dd_future_v9_key", "v" },
                { "DdFuture", "v" },
                { "dd_level", "10" }
            };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            Assert.Equal(1, r.RemovedCount);
            Assert.True(d.ContainsKey("dd_future_v9_key"));
            Assert.True(d.ContainsKey("DdFuture"));
        }

        [Fact]
        public void Purge_Result_RemovedKeysSorted_AndFullDictRemovesOnlyExpected()
        {
            Dictionary<string, string> d = FullDict();
            int before = d.Count;
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            // 15 + 14 + 5 + 2 前缀族 = 36
            Assert.Equal(36, r.RemovedCount);
            Assert.Equal(before - 36, r.KeptCount);
            Assert.Contains(SoulFoodCodec.KeyElixirCdPrefix + "a", (IEnumerable<string>)r.RemovedKeys);
            Assert.True(d.ContainsKey(FoodQuickbarCodec.KeyFoodQuickbar));
            Assert.True(d.ContainsKey("someVanillaKey"));
            for (int i = 1; i < r.RemovedKeys.Count; i++)
                Assert.True(string.CompareOrdinal(r.RemovedKeys[i - 1], r.RemovedKeys[i]) <= 0);
        }

        [Fact]
        public void MarkPurged_And_IsPurged_Contracts()
        {
            var d = new Dictionary<string, string>();
            Assert.False(LegacyCharacterPurgeRules.IsPurged(d));
            LegacyCharacterPurgeRules.MarkPurged(d);
            Assert.True(LegacyCharacterPurgeRules.IsPurged(d));
            Assert.Equal("1", d[LegacyCharacterPurgeRules.LegacyPurgedKey]);
            Assert.False(LegacyCharacterPurgeRules.IsPurged(null));
            LegacyCharacterPurgeRules.MarkPurged(null);
            var ro = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
            LegacyCharacterPurgeRules.MarkPurged(ro);
        }
    }
}
