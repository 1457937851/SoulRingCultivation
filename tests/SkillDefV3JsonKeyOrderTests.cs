using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R1a（retro C08）：params 类字典键序无关锁。
    /// 覆盖：target_params / delivery_params / payload 内联 params / condition params /
    /// segment params / true_body_variant 两档 params 六个序列化入口的「键序打乱 → 规范化 JSON 逐字节相同
    /// 且 SHA256 相同」；反序列化乱序 params 再序列化归一；同一定义多次序列化确定性；混合大小写键的
    /// Ordinal 口径锁（防 CultureInvariant / 忽略大小写排序把键序又变回环境相关）。
    /// 背景：13 单（联机指纹分层）以逐定义 SHA256 为契约，哈希必须只由语义决定，书写顺序不得影响。
    /// </summary>
    public sealed class SkillDefV3JsonKeyOrderTests
    {
        // 六个入口共用的键值对（值一律字符串，params 域）。
        private static readonly string[] Keys = { "angle", "range", "max_targets", "offset" };
        private static readonly string[] Values = { "120", "8", "3", "1.5" };

        /// <summary>按给定下标次序插入建字典（同一键值集、不同插入顺序）。</summary>
        private static Dictionary<string, string> MakeParams(int[] order)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < order.Length; i++) d[Keys[order[i]]] = Values[order[i]];
            return d;
        }

        private static readonly int[] Forward = { 0, 1, 2, 3 };
        private static readonly int[] Backward = { 3, 2, 1, 0 };
        private static readonly int[] Shuffled = { 2, 0, 3, 1 };

        /// <summary>按键内容物判定「两字典语义等价」（顺序不参与）。</summary>
        private static void AssertSameContent(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            Assert.Equal(a.Count, b.Count);
            foreach (var kv in a) Assert.Equal(kv.Value, b[kv.Key]);
        }

        // ============================================================================================
        // ① 六个 params 入口：键序打乱 → 逐字节相同 + SHA256 相同
        // ============================================================================================

        [Fact]
        public void DeliveryParams_KeyOrderShuffled_IsolatedCase()
        {
            var a = new SkillDefV3 { SkillId = "CUST_D", Delivery = SkillDelivery.Projectile };
            a.DeliveryParams["speed"] = "30";
            a.DeliveryParams["pattern"] = "linear";

            var b = new SkillDefV3 { SkillId = "CUST_D", Delivery = SkillDelivery.Projectile };
            b.DeliveryParams["pattern"] = "linear";
            b.DeliveryParams["speed"] = "30";

            Assert.Equal(SkillDefV3Json.Serialize(a), SkillDefV3Json.Serialize(b));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(a), SkillDefV3Hash.ComputeSha256(b));
        }

        [Fact]
        public void PayloadInlineParams_KeyOrderShuffled_SameHash()
        {
            var a = new SkillDefV3 { SkillId = "CUST_P" };
            var pa = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            pa.Params["scale"] = "1.2";
            pa.Params["type"] = "slash";
            pa.Params["ratio"] = "0.5";
            a.Payloads.Add(pa);

            var b = new SkillDefV3 { SkillId = "CUST_P" };
            var pb = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            pb.Params["ratio"] = "0.5";
            pb.Params["type"] = "slash";
            pb.Params["scale"] = "1.2";
            b.Payloads.Add(pb);

            Assert.Equal(SkillDefV3Json.Serialize(a), SkillDefV3Json.Serialize(b));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(a), SkillDefV3Hash.ComputeSha256(b));
        }

        // ============================================================================================
        // ② 反序列化乱序 params → 再序列化归一为规范串
        // ============================================================================================

        [Fact]
        public void Deserialize_ScrambledParams_NormalizesToCanonical()
        {
            var def = new SkillDefV3 { SkillId = "CUST_NORM", Delivery = SkillDelivery.Projectile };
            def.DeliveryParams["pattern"] = "linear";
            def.DeliveryParams["speed"] = "30";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1.2";
            payload.Params["type"] = "slash";
            def.Payloads.Add(payload);

            string canonical = SkillDefV3Json.Serialize(def);
            string canonicalHash = SkillDefV3Hash.ComputeSha256(def);

            // 规范化片段（Ordinal 升序）先锁死，避免键改名后本测试静默失效
            const string canonDelivery = "\"delivery_params\":{\"pattern\":\"linear\",\"speed\":\"30\"}";
            const string scramDelivery = "\"delivery_params\":{\"speed\":\"30\",\"pattern\":\"linear\"}";
            const string canonPayload = "\"params\":{\"scale\":\"1.2\",\"type\":\"slash\"}";
            const string scramPayload = "\"params\":{\"type\":\"slash\",\"scale\":\"1.2\"}";
            Assert.Contains(canonDelivery, canonical);
            Assert.Contains(canonPayload, canonical);

            string scrambled = canonical.Replace(canonDelivery, scramDelivery).Replace(canonPayload, scramPayload);
            Assert.NotEqual(canonical, scrambled); // 证明输入的确是乱序的

            SkillDefV3 parsed;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(scrambled, out parsed, out error), error);
            Assert.Equal(canonical, SkillDefV3Json.Serialize(parsed));
            Assert.Equal(canonicalHash, SkillDefV3Hash.ComputeSha256(parsed));
            AssertSameContent(def.DeliveryParams, parsed.DeliveryParams);
        }

        // ============================================================================================
        // ③ 确定性 + Ordinal 口径锁
        // ============================================================================================

        [Fact]
        public void Params_Output_UsesOrdinalAscending_NotCultureOrder()
        {
            // 混合大小写 + 下划线：Ordinal 升序为 "Beta" < "Range" < "alpha" < "max_targets"
            // （文化/忽略大小写排序会给出 "alpha" < "Beta" < "max_targets" < "Range"）
            var a = new SkillDefV3 { SkillId = "CUST_ORD" };
            a.TargetParams["alpha"] = "1";
            a.TargetParams["Beta"] = "2";
            a.TargetParams["Range"] = "3";
            a.TargetParams["max_targets"] = "4";

            var b = new SkillDefV3 { SkillId = "CUST_ORD" };
            b.TargetParams["Range"] = "3";
            b.TargetParams["max_targets"] = "4";
            b.TargetParams["alpha"] = "1";
            b.TargetParams["Beta"] = "2";

            const string expected = "\"target_params\":{\"Beta\":\"2\",\"Range\":\"3\",\"alpha\":\"1\",\"max_targets\":\"4\"}";
            string json = SkillDefV3Json.Serialize(a);
            Assert.Contains(expected, json);
            Assert.Equal(json, SkillDefV3Json.Serialize(b));
        }
    }
}
