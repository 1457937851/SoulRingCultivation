using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §5 / D16 / P2-a）：物品世界出生证纯规则。
    // 本类改写 ItemWorldStampRules.CurrentWorldUidProvider 静态注入点 ⇒ 与其它静态注入测试串行。
    [Collection("StaticRuntimeState")]
    public sealed class ItemWorldStampRulesTests
    {
        private static T WithUid<T>(long uid, System.Func<T> body)
        {
            System.Func<long> saved = ItemWorldStampRules.CurrentWorldUidProvider;
            try
            {
                ItemWorldStampRules.CurrentWorldUidProvider = () => uid;
                return body();
            }
            finally
            {
                ItemWorldStampRules.CurrentWorldUidProvider = saved;
            }
        }

        private static void WithUid(long uid, System.Action body)
        {
            WithUid(uid, () => { body(); return 0; });
        }

        [Fact]
        public void CurrentWorldUid_ProviderNull_IsZero()
        {
            System.Func<long> saved = ItemWorldStampRules.CurrentWorldUidProvider;
            try
            {
                ItemWorldStampRules.CurrentWorldUidProvider = null;
                Assert.Equal(0L, ItemWorldStampRules.CurrentWorldUid());
            }
            finally
            {
                ItemWorldStampRules.CurrentWorldUidProvider = saved;
            }
        }

        [Fact]
        public void Stamp_ProviderNull_OrZero_DoesNotWriteKey()
        {
            var data = new Dictionary<string, string>();
            System.Func<long> saved = ItemWorldStampRules.CurrentWorldUidProvider;
            try
            {
                ItemWorldStampRules.CurrentWorldUidProvider = null;
                ItemWorldStampRules.Stamp(data);
                Assert.False(data.ContainsKey(ItemWorldStampRules.KeyItemWorldUid));

                ItemWorldStampRules.CurrentWorldUidProvider = () => 0L;
                ItemWorldStampRules.Stamp(data);
                Assert.False(data.ContainsKey(ItemWorldStampRules.KeyItemWorldUid));
            }
            finally
            {
                ItemWorldStampRules.CurrentWorldUidProvider = saved;
            }
        }

        [Fact]
        public void Stamp_WritesCurrentUid_AndOverwritesPrevious()
        {
            var data = new Dictionary<string, string>();
            WithUid(777L, () => ItemWorldStampRules.Stamp(data));
            Assert.Equal("777", data[ItemWorldStampRules.KeyItemWorldUid]);
            WithUid(888L, () => ItemWorldStampRules.Stamp(data));
            Assert.Equal("888", data[ItemWorldStampRules.KeyItemWorldUid]);
        }

        [Fact]
        public void Stamp_NullDict_DoesNotThrow()
        {
            WithUid(777L, () => ItemWorldStampRules.Stamp(null));
        }

        [Fact]
        public void KeyItemWorldUid_IsDdWorldUid()
        {
            Assert.Equal("dd_world_uid", ItemWorldStampRules.KeyItemWorldUid);
        }

        [Fact]
        public void Check_NoModItemKeys_IsAlwaysMatch()
        {
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(null, 5L));
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(new Dictionary<string, string>(), 0L));
            var vanilla = new Dictionary<string, string> { { "dq", "3" }, { "someVanillaKey", "x" } };
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(vanilla, 123L));
            Assert.False(ItemWorldStampRules.HasModItemKeys(vanilla));
        }

        private static Dictionary<string, string> ModItem()
        {
            return new Dictionary<string, string> { { SoulSaveCodec.KeyRingYear, "1000" } };
        }

        [Theory]
        [InlineData("dd_item_schema")]
        [InlineData("dd_year")]
        [InlineData("dd_affix")]
        [InlineData("dd_bone")]
        [InlineData("dd_bone_year")]
        [InlineData("dd_bone_affix")]
        [InlineData("dd_bone_src")]
        public void Check_ModItemKeyWithoutStamp_IsUnstamped(string modKey)
        {
            var data = new Dictionary<string, string> { { modKey, "1" } };
            Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(data, 123L));
            StampVerdict verdict;
            Assert.False(ItemWorldStampRules.TryCheck(data, 123L, out verdict));
            Assert.Equal(StampVerdict.Unstamped, verdict);
        }

        [Fact]
        public void Check_EmptyStampValue_IsUnstamped()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "";
            Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(data, 123L));
        }

        [Fact]
        public void Check_StampEqualsCurrentUid_IsMatch()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "424242";
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(data, 424242L));
            StampVerdict verdict;
            Assert.True(ItemWorldStampRules.TryCheck(data, 424242L, out verdict));
            Assert.Equal(StampVerdict.Match, verdict);
        }

        [Fact]
        public void Check_StampDiffers_IsMismatch()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "424242";
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 424243L));
            StampVerdict verdict;
            Assert.False(ItemWorldStampRules.TryCheck(data, 424243L, out verdict));
            Assert.Equal(StampVerdict.Mismatch, verdict);
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("0")]
        [InlineData("1.5")]
        [InlineData("99999999999999999999999999")]
        public void Check_MalformedStamp_IsMismatch(string stamp)
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = stamp;
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 123L));
        }

        [Fact]
        public void Check_CurrentUidZero_IsMismatch_FailClosed()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "123";
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 0L));
        }

        [Fact]
        public void StampThenCheck_SameWorld_Matches_DifferentWorld_Mismatch()
        {
            var data = ModItem();
            WithUid(20261218L, () => ItemWorldStampRules.Stamp(data));
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(data, 20261218L));
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 20261219L));
        }

        // ------------------------------------------------------------------------------------
        // O18 / D27 裁决（.scratch/mp-world-store/d27/adjudication.md §3.3）：WorldStamp 负世界 UID。
        // Valheim worldUID = GetStableHashCode() + GenerateUID()（signed 可为负），本世界实测 -1682685234；
        // validity 只判 0 哨兵（负 UID 合法）。既有 [InlineData("-5")] 已从 Malformed Theory 摘除，语义移入 T3。
        // ------------------------------------------------------------------------------------

        // T1：Stamp 对负世界 UID 照常写键（写入侧本来就对，锁住不被改坏）。
        [Fact]
        public void Stamp_NegativeUid_WritesKey()
        {
            var data = ModItem();
            WithUid(-1682685234L, () => ItemWorldStampRules.Stamp(data));
            Assert.Equal("-1682685234", data[ItemWorldStampRules.KeyItemWorldUid]);
        }

        // T2：D27 实测值入夹具——相等负 UID 必须 Match（防再回归到 <=0 硬拒）。
        [Fact]
        public void Check_NegativeStamp_EqualsNegativeCurrent_IsMatch()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "-1682685234";
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(data, -1682685234L));
            StampVerdict verdict;
            Assert.True(ItemWorldStampRules.TryCheck(data, -1682685234L, out verdict));
            Assert.Equal(StampVerdict.Match, verdict);
        }

        // T3：反洗白——负负不等（-5 vs -6）、符号翻转（-5 vs 5）仍 Mismatch 硬拒（含原 Malformed Theory 的 "-5" 语义）。
        // 摘除既有 [InlineData("-5")] 使总例数 -1，故 T3 用两行 Theory 承载两情形（净 +4 名新锁，终值 16652）。
        [Theory]
        [InlineData(-6L)]
        [InlineData(5L)]
        public void Check_NegativeStamp_DifferentWorld_Mismatch(long currentUid)
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "-5";
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, currentUid));
            StampVerdict verdict;
            Assert.False(ItemWorldStampRules.TryCheck(data, currentUid, out verdict));
            Assert.Equal(StampVerdict.Mismatch, verdict);
        }

        // T4：0 哨兵 fail-closed——0 标记 vs 0 当前 UID 仍 Mismatch（哨兵不互认）。
        [Fact]
        public void Check_ZeroStamp_ZeroCurrent_FailClosed()
        {
            var data = ModItem();
            data[ItemWorldStampRules.KeyItemWorldUid] = "0";
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 0L));
            StampVerdict verdict;
            Assert.False(ItemWorldStampRules.TryCheck(data, 0L, out verdict));
            Assert.Equal(StampVerdict.Mismatch, verdict);
        }
    }
}
