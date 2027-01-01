using System;
using System.Globalization;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-13c（G3 他人传送）· 载荷编解码（Core 纯文本 codec，xUnit 直测）。
    /// RPC 收发（ZPackage/ZRoutedRpc）离线不可测的部分走源码锁（见 SkillCoopSyncWiringSourceLockTests）。
    /// </summary>
    public sealed class SkillTeleportTargetsPayloadTests
    {
        private const string GoodSkill = "CUST_TEL";

        private static string GoodText()
        {
            return SkillTeleportTargetsPayload.Serialize(
                GoodSkill, "to_caster", -12.5f, 31.25f, 400.125f, 3.75f, 40.5f, -88.0625f, 12345L, 67890L);
        }

        [Fact]
        public void Serialize_ProducesVersionedElevenSegmentLayout()
        {
            string text = GoodText();
            Assert.StartsWith("ddtport1\t", text);
            Assert.Equal(11, text.Split('\t').Length);
        }

        [Fact]
        public void RoundTrip_PreservesAllFields_WithNegativeAndFractionalCoordinates()
        {
            string text = GoodText();
            SkillTeleportTargetsData data;
            string error;
            Assert.True(SkillTeleportTargetsPayload.TryParse(text, out data, out error), error);
            Assert.Equal(GoodSkill, data.SkillId);
            Assert.Equal("to_caster", data.Mode);
            Assert.Equal(-12.5f, data.FromX, 3);
            Assert.Equal(31.25f, data.FromY, 3);
            Assert.Equal(400.125f, data.FromZ, 3);
            Assert.Equal(3.75f, data.ToX, 3);
            Assert.Equal(40.5f, data.ToY, 3);
            Assert.Equal(-88.0625f, data.ToZ, 3);
            Assert.Equal(12345L, data.TargetUser);
            Assert.Equal(67890L, data.TargetId);
        }

        [Fact]
        public void RoundTrip_FloatRoundTripsExactly_WithRFormat()
        {
            // 「R」格式 + InvariantCulture：随机回环位级相等（浮点往返是 codec 的底线）
            float fx = -1234.5678f;
            float fy = 0.0001f;
            float fz = 99999.9f;
            float tx = float.Epsilon;
            float ty = -float.Epsilon;
            float tz = 123456.75f;
            string text = SkillTeleportTargetsPayload.Serialize(
                GoodSkill, "to_origin", fx, fy, fz, tx, ty, tz, 1L, 2L);
            SkillTeleportTargetsData data;
            string error;
            Assert.True(SkillTeleportTargetsPayload.TryParse(text, out data, out error), error);
            Assert.Equal(fx, data.FromX);
            Assert.Equal(fy, data.FromY);
            Assert.Equal(fz, data.FromZ);
            Assert.Equal(tx, data.ToX);
            Assert.Equal(ty, data.ToY);
            Assert.Equal(tz, data.ToZ);
        }

        [Fact]
        public void BadPayloads_AreRejectedWhole_WithChineseError()
        {
            // 版本头不认
            SkillTeleportTargetsData data;
            string error;
            string badHeader = "ddtport2\t" + GoodText().Substring("ddtport1\t".Length);
            Assert.False(SkillTeleportTargetsPayload.TryParse(badHeader, out data, out error));
            Assert.Contains("版本", error);

            // 段数不对
            Assert.False(SkillTeleportTargetsPayload.TryParse("ddtport1\ta\tb", out data, out error));
            Assert.Contains("段数", error);

            // skill_id 空（拒绝按槽位猜定义）
            string emptySkill = SkillTeleportTargetsPayload.Serialize(
                "", "to_caster", 0f, 0f, 0f, 1f, 1f, 1f, 1L, 2L);
            Assert.False(SkillTeleportTargetsPayload.TryParse(emptySkill, out data, out error));
            Assert.Contains("skill_id", error);

            // 目标两段全 0（ZDOID.None：无目标）
            string noneTarget = SkillTeleportTargetsPayload.Serialize(
                GoodSkill, "to_caster", 0f, 0f, 0f, 1f, 1f, 1f, 0L, 0L);
            Assert.False(SkillTeleportTargetsPayload.TryParse(noneTarget, out data, out error));
            Assert.Contains("全 0", error);

            // target_id 为负（ZDOID.ID 是 uint，负值在宿主构造时必溢出成病态值）
            Assert.False(SkillTeleportTargetsPayload.TryParse(
                "ddtport1\t" + GoodSkill + "\tto_caster\t0\t0\t0\t1\t1\t1\t1\t-2", out data, out error));
            Assert.Contains("不能为负", error);
        }

        [Fact]
        public void NonFiniteFloats_AreRejected()
        {
            SkillTeleportTargetsData data;
            string error;
            Assert.False(SkillTeleportTargetsPayload.TryParse(
                "ddtport1\t" + GoodSkill + "\tto_caster\tNaN\t0\t0\t1\t1\t1\t1\t2", out data, out error));
            Assert.Contains("from.x", error);
            Assert.False(SkillTeleportTargetsPayload.TryParse(
                "ddtport1\t" + GoodSkill + "\tto_caster\t0\t0\t0\tInfinity\t1\t1\t1\t2", out data, out error));
            Assert.Contains("to.x", error);
            Assert.False(SkillTeleportTargetsPayload.TryParse(
                "ddtport1\t" + GoodSkill + "\tto_caster\t0\t0\t0\t1\t-Infinity\t1\t1\t2", out data, out error));
            Assert.Contains("to.y", error);
            Assert.False(SkillTeleportTargetsPayload.TryParse(
                "ddtport1\t" + GoodSkill + "\tto_caster\t0\t0\t0\t1\t1\t1\tnotanumber\t2", out data, out error));
            Assert.Contains("target_user", error);
        }

        [Fact]
        public void SkillIdNormalization_ReusesCastVisualSingleSource()
        {
            // skillId 归一化与 SkillCastVisualPayload.NormalizeSkillId 同一函数（不写第二份）：
            // 控制字符剥离 + 超长截断后往返，结果必须等于归一化口的输出
            string raw = "AB\tCD\nEF" + new string('x', 200);
            string text = SkillTeleportTargetsPayload.Serialize(
                raw, "to_caster", 0f, 0f, 0f, 1f, 1f, 1f, 1L, 2L);
            SkillTeleportTargetsData data;
            string error;
            Assert.True(SkillTeleportTargetsPayload.TryParse(text, out data, out error), error);
            Assert.Equal(SkillCastVisualPayload.NormalizeSkillId(raw), data.SkillId);
            Assert.Equal(SkillCastVisualPayload.NormalizeSkillId(raw),
                SkillCastVisualPayload.NormalizeSkillId(data.SkillId));
        }

        [Fact]
        public void MalformedOrOversizedInput_ReturnsFalse_NeverThrows()
        {
            SkillTeleportTargetsData data;
            string error;
            // 超长畸形输入：不抛异常，只返回 false
            Assert.False(SkillTeleportTargetsPayload.TryParse(new string('\u0001', 100000), out data, out error));
            Assert.False(SkillTeleportTargetsPayload.TryParse(null, out data, out error));
            Assert.False(SkillTeleportTargetsPayload.TryParse("", out data, out error));
            Assert.Contains("为空", error);
        }

        [Fact]
        public void ModeField_IsControlStrippedAndTruncated_NotValueValidated()
        {
            // mode 只入日志：剥控制字符 + 截 32；未来四态表加值不炸旧端
            string text = SkillTeleportTargetsPayload.Serialize(
                GoodSkill, "to_marked_point\tinjected" + new string('m', 100), 0f, 0f, 0f, 1f, 1f, 1f, 1L, 2L);
            SkillTeleportTargetsData data;
            string error;
            Assert.True(SkillTeleportTargetsPayload.TryParse(text, out data, out error), error);
            Assert.Equal(11, text.Split('\t').Length);   // 注入的制表符已被剥掉
            Assert.DoesNotContain("\t", data.Mode);
            Assert.True(data.Mode.Length <= 32);
        }

        // ============================================================================================
        // 回执载荷（DdTeleportTargetsResult）
        // ============================================================================================

        [Fact]
        public void ResultPayload_RoundTripsReasonCodeAndDetail()
        {
            string text = SkillTeleportTargetsResultPayload.Serialize(
                (int)SkillTeleportReasonCode.TooFar, "实测 14.2m，授权上限 10.0m");
            int code;
            string detail;
            string error;
            Assert.True(SkillTeleportTargetsResultPayload.TryParse(text, out code, out detail, out error), error);
            Assert.Equal((int)SkillTeleportReasonCode.TooFar, code);
            Assert.Equal("实测 14.2m，授权上限 10.0m", detail);
            // mp-client-restrict-relax（R5）：新增 RateLimited=4 也在合法枚举闭集内（旧包不认会整包丢弃）
            Assert.True(SkillTeleportTargetsResultPayload.TryParse(
                SkillTeleportTargetsResultPayload.Serialize((int)SkillTeleportReasonCode.RateLimited, ""), out code, out detail, out error), error);
            Assert.Equal((int)SkillTeleportReasonCode.RateLimited, code);
        }

        [Fact]
        public void ResultPayload_OutOfRangeCode_IsRejected()
        {
            int code;
            string detail;
            string error;
            Assert.False(SkillTeleportTargetsResultPayload.TryParse("ddtportr1\t999\tx", out code, out detail, out error));
            Assert.Contains("越界", error);
            Assert.False(SkillTeleportTargetsResultPayload.TryParse("ddtportr2\t0\tx", out code, out detail, out error));
            Assert.Contains("版本", error);
            Assert.False(SkillTeleportTargetsResultPayload.TryParse("ddtportr1\t0", out code, out detail, out error));
            Assert.Contains("段数", error);
        }

        [Fact]
        public void ResultPayload_DetailIsControlStrippedAndTruncated()
        {
            string text = SkillTeleportTargetsResultPayload.Serialize(0, "a\tb\n" + new string('x', 500));
            int code;
            string detail;
            string error;
            Assert.True(SkillTeleportTargetsResultPayload.TryParse(text, out code, out detail, out error), error);
            Assert.Equal("ab" + new string('x', 126), detail);   // 2 控制字符剥掉 + 截到 128
        }
    }
}
