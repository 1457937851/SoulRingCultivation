using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // A06-a：服主远程管理协议层（四类报文编解码 / fail-closed / 快照）离线纯规则测试。
    // 读 SkillSlotRules.MaxSlots（加技数量域）类，与注入 ConfiguredMaxSlots 的测试同放 StaticRuntimeState 串行。
    [Collection("StaticRuntimeState")]
    public sealed class AdminRemoteProtocolTests
    {
        // ---------- kind ----------

        [Fact]
        public void Kind_Constants_AreDistinct_AndNoCollisionWithSubmitKind()
        {
            var kinds = new[]
            {
                AdminRemoteProtocol.KindOpRequest, AdminRemoteProtocol.KindOpReceipt,
                AdminRemoteProtocol.KindQueryRequest, AdminRemoteProtocol.KindQuerySnapshot
            };
            var set = new HashSet<int>();
            foreach (int k in kinds)
            {
                Assert.True(set.Add(k), "kind 重复：" + k);
                Assert.True(AdminRemoteProtocol.IsKnownKind(k));
                Assert.False(string.IsNullOrEmpty(AdminRemoteProtocol.KindName(k)));
            }
            // 避开 DdSkillRegistrySubmit 的 40/42/43
            Assert.DoesNotContain(40, set);
            Assert.DoesNotContain(42, set);
            Assert.DoesNotContain(43, set);
            Assert.False(AdminRemoteProtocol.IsKnownKind(0));
            Assert.False(AdminRemoteProtocol.IsKnownKind(99));
            Assert.Contains("未知", AdminRemoteProtocol.KindName(99));
        }

        [Fact]
        public void Kind_TryResolveKind_GoodAndBadFailClosed()
        {
            Assert.True(AdminRemoteProtocol.TryResolveKind(AdminRemoteProtocol.KindOpRequest, out AdminRemoteErrorCode oc, out string oe));
            Assert.Equal(AdminRemoteErrorCode.None, oc);
            Assert.Null(oe);
            foreach (int bad in new[] { 0, 40, 42, 43, 49, 54, 999, -1 })
            {
                Assert.False(AdminRemoteProtocol.TryResolveKind(bad, out AdminRemoteErrorCode c, out string e), "kind=" + bad);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, c);
                Assert.Contains("未知报文 kind", e);
            }
        }

        // ---------- 指令请求：六 op 往返 ----------

        [Fact]
        public void Request_RoundTrip_SwitchSoul()
        {
            foreach (bool confirmed in new[] { false, true })
            {
                var req = AdminRemoteOpRequest.ForSwitchSoul(7, "W18", confirmed);
                Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
                Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
                Assert.Equal(AdminRemoteErrorCode.None, code);
                Assert.Equal(7, parsed.RequestId);
                Assert.Equal(AdminRemoteOps.OpSwitchSoul, parsed.OpCode);
                Assert.Equal(confirmed, parsed.Confirmed);
                Assert.Equal("W18", parsed.WuhunId);
            }
        }

        [Fact]
        public void Request_RoundTrip_AddRing()
        {
            var req = AdminRemoteOpRequest.ForAddRing(11, 12000, false);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(AdminRemoteOps.OpAddRing, parsed.OpCode);
            Assert.Equal(12000, parsed.Year);
            Assert.False(parsed.Confirmed);
        }

        [Fact]
        public void Request_RoundTrip_LearnSkillsRandom_AllForceTypes()
        {
            foreach (string force in new[] { "", "active", "passive" })
            {
                var req = AdminRemoteOpRequest.ForLearnSkillsRandom(21, 3, force, false);
                Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
                Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
                Assert.Equal(AdminRemoteErrorCode.None, code);
                Assert.Equal(AdminRemoteOps.OpLearnSkillsRandom, parsed.OpCode);
                Assert.Equal(3, parsed.Count);
                Assert.Equal(force, parsed.ForceType);
            }
        }

        [Fact]
        public void Request_RoundTrip_LearnSkillsByName()
        {
            var req = AdminRemoteOpRequest.ForLearnSkillsByName(22, "剑气斩", false);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(AdminRemoteOps.OpLearnSkillsByName, parsed.OpCode);
            Assert.Equal("剑气斩", parsed.SkillName);
        }

        [Fact]
        public void Request_RoundTrip_ClearSkillsAll()
        {
            var req = AdminRemoteOpRequest.ForClearAllSkills(23, true);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(AdminRemoteOps.OpClearSkillsAll, parsed.OpCode);
            Assert.True(parsed.Confirmed);
        }

        [Fact]
        public void Request_RoundTrip_ClearSkillOne()
        {
            var req = AdminRemoteOpRequest.ForClearSkillOne(24, "W18_A01a", true);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(AdminRemoteOps.OpClearSkillOne, parsed.OpCode);
            Assert.Equal("W18_A01a", parsed.SkillQuery);
        }

        [Fact]
        public void Request_RoundTrip_LargeRequestId()
        {
            long id = 9000000000L;
            var req = AdminRemoteOpRequest.ForAddRing(id, AdminPanelRules.MinRingYear, false);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(id, parsed.RequestId);
        }

        // ---------- 指令请求：fail-closed ----------

        [Fact]
        public void Request_Parse_FailClosed_EmptyAndNull()
        {
            Assert.False(AdminRemoteProtocol.TryParseRequest(null, out _, out AdminRemoteErrorCode c1, out string e1));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c1);
            Assert.False(string.IsNullOrEmpty(e1));
            Assert.False(AdminRemoteProtocol.TryParseRequest("", out _, out AdminRemoteErrorCode c2, out string e2));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c2);
            Assert.False(string.IsNullOrEmpty(e2));
        }

        [Fact]
        public void Request_Parse_FailClosed_WrongHeader()
        {
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddxx1\t1\t1\t0\tW18", out _, out AdminRemoteErrorCode code, out string error));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
            Assert.Contains("版本不识别", error);
        }

        [Fact]
        public void Request_Parse_FailClosed_BadRequestId()
        {
            string[] bad =
            {
                "ddaop1\t0\t1\t0\tW18",
                "ddaop1\t-5\t1\t0\tW18",
                "ddaop1\tabc\t1\t0\tW18",
                "ddaop1\t99999999999999999999999\t1\t0\tW18"
            };
            foreach (string payload in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
                Assert.False(string.IsNullOrEmpty(error));
            }
        }

        [Fact]
        public void Request_Parse_FailClosed_UnknownOp()
        {
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t99\t0\t-", out _, out AdminRemoteErrorCode code, out string error));
            Assert.Equal(AdminRemoteErrorCode.UnknownOp, code);
            Assert.Contains("未知操作码", error);
        }

        [Fact]
        public void Request_Parse_FailClosed_OpNotAllowed()
        {
            // save_as_template 是已知 op 但不在远程白名单（对象是本机定义库，不是玩家存档）
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t" + AdminRemoteOps.OpSaveAsTemplate + "\t0\t-", out _, out AdminRemoteErrorCode code, out string error));
            Assert.Equal(AdminRemoteErrorCode.OpNotAllowed, code);
            Assert.Contains("白名单", error);
        }

        [Fact]
        public void Request_Parse_FailClosed_BadConfirmedFlag()
        {
            foreach (string bad in new[] { "2", "", "true", "yes", "01" })
            {
                string payload = "ddaop1\t1\t1\t" + bad + "\tW18";
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
            }
        }

        [Fact]
        public void Request_Parse_FailClosed_SegmentCountMismatch()
        {
            // 少段 / 多段都拒
            string[] bad =
            {
                "ddaop1\t1\t1",
                "ddaop1\t1\t1\t1",
                "ddaop1\t1\t1\t1\tW18\textra",
                "ddaop1\t1\t2\t0\t500\tx",
                "ddaop1\t1\t3\t0\t2\tactive\textra",
                "ddaop1\t1\t4\t0\t剑气斩\tx",
                "ddaop1\t1\t5\t1\t-\tx",
                "ddaop1\t1\t6\t1\tq\tx"
            };
            foreach (string payload in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
            }
        }

        [Fact]
        public void Request_Parse_FailClosed_AddRingRangeAndNumeric()
        {
            string[] bad =
            {
                "ddaop1\t1\t2\t0\t" + (AdminPanelRules.MinRingYear - 1),
                "ddaop1\t1\t2\t0\t" + (AdminPanelRules.MaxRingYear + 1),
                "ddaop1\t1\t2\t0\tabc",
                "ddaop1\t1\t2\t0\t",
                "ddaop1\t1\t2\t0\t999999999999"
            };
            foreach (string payload in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
            }
        }

        [Fact]
        public void Request_Parse_FailClosed_LearnRandomCountAndForce()
        {
            string[] bad =
            {
                "ddaop1\t1\t3\t0\t0\t",
                "ddaop1\t1\t3\t0\t" + (SkillSlotRules.MaxSlots + 1) + "\t",
                "ddaop1\t1\t3\t0\tabc\t",
                "ddaop1\t1\t3\t0\t1\tACTIVE",
                "ddaop1\t1\t3\t0\t1\tfoo"
            };
            foreach (string payload in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
            }
        }

        [Fact]
        public void Request_Parse_FailClosed_SwitchSoulEmptyOrOverlong()
        {
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t1\t1\t", out _, out AdminRemoteErrorCode c1, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c1);
            string overlong = new string('W', AdminRemoteProtocol.MaxTextLength + 1);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t1\t1\t" + overlong, out _, out AdminRemoteErrorCode c2, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c2);
        }

        [Fact]
        public void Request_Parse_FailClosed_LearnByNameAndClearOne_EmptyOrOverlong()
        {
            string overlong = new string('技', AdminRemoteProtocol.MaxQueryLength + 1);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t4\t0\t", out _, out AdminRemoteErrorCode c1, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c1);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t4\t0\t" + overlong, out _, out AdminRemoteErrorCode c2, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c2);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t6\t1\t", out _, out AdminRemoteErrorCode c3, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c3);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t6\t1\t" + overlong, out _, out AdminRemoteErrorCode c4, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c4);
        }

        [Fact]
        public void Request_Parse_FailClosed_ClearAllPlaceholderMustBeDash()
        {
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t5\t1\t", out _, out AdminRemoteErrorCode c1, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c1);
            Assert.False(AdminRemoteProtocol.TryParseRequest("ddaop1\t1\t5\t1\tall", out _, out AdminRemoteErrorCode c2, out _));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, c2);
        }

        [Fact]
        public void Request_ControlChars_AreStripped_NoSegmentInjection()
        {
            // 技能名里夹制表/换行：序列化剥控制字符，不破段布局；解析段数仍合法
            var req = AdminRemoteOpRequest.ForLearnSkillsByName(5, "剑气\n\t斩", false);
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
            Assert.Equal(5, payload.Split('\t').Length);
            Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal("剑气斩", parsed.SkillName);
        }

        [Fact]
        public void Request_Serialize_RejectsInvalidInputs()
        {
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(null, out string p0, out _));
            Assert.Null(p0);
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(new AdminRemoteOpRequest { RequestId = 0, OpCode = AdminRemoteOps.OpAddRing, Year = 500 }, out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(new AdminRemoteOpRequest { RequestId = 1, OpCode = 99 }, out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(new AdminRemoteOpRequest { RequestId = 1, OpCode = AdminRemoteOps.OpSaveAsTemplate }, out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForAddRing(1, 50, false), out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForLearnSkillsRandom(1, 0, "", false), out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForLearnSkillsRandom(1, 1, "bad", false), out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForSwitchSoul(1, "", true), out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForLearnSkillsByName(1, "  ", false), out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeRequest(AdminRemoteOpRequest.ForClearSkillOne(1, "", true), out _, out _));
        }

        // ---------- 执行回执 ----------

        [Fact]
        public void Receipt_RoundTrip_Success()
        {
            var r = AdminRemoteOpReceipt.Success(9, 3, 42, "W18", true, "已换魂为 W18");
            Assert.True(AdminRemoteProtocol.TrySerializeReceipt(r, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseReceipt(payload, out AdminRemoteOpReceipt parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(9, parsed.RequestId);
            Assert.True(parsed.Ok);
            Assert.Equal(AdminRemoteErrorCode.None, parsed.ErrorCode);
            Assert.Equal(3, parsed.RingsAbsorbed);
            Assert.Equal(42, parsed.Level);
            Assert.Equal("W18", parsed.WuhunId);
            Assert.True(parsed.Saved);
            Assert.Equal("已换魂为 W18", parsed.Detail);
        }

        [Fact]
        public void Receipt_RoundTrip_SuccessNotSaved()
        {
            var r = AdminRemoteOpReceipt.Success(9, 0, 10, "", false, "已清空魂技");
            Assert.True(AdminRemoteProtocol.TrySerializeReceipt(r, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseReceipt(payload, out AdminRemoteOpReceipt parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.False(parsed.Saved);
            Assert.Equal("", parsed.WuhunId);
        }

        [Fact]
        public void Receipt_RoundTrip_Failure()
        {
            var r = AdminRemoteOpReceipt.Failure(12, AdminRemoteErrorCode.TargetExecFailed, 2, 30, "W01", "未找到技能「X」");
            Assert.True(AdminRemoteProtocol.TrySerializeReceipt(r, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseReceipt(payload, out AdminRemoteOpReceipt parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.False(parsed.Ok);
            Assert.Equal(AdminRemoteErrorCode.TargetExecFailed, parsed.ErrorCode);
            Assert.False(parsed.Saved);
            Assert.Equal("未找到技能「X」", parsed.Detail);
        }

        [Fact]
        public void Receipt_FailureHelper_NormalizesNoneToTargetExecFailed()
        {
            var r = AdminRemoteOpReceipt.Failure(1, AdminRemoteErrorCode.None, 0, 1, "", "失败");
            Assert.False(r.Ok);
            Assert.Equal(AdminRemoteErrorCode.TargetExecFailed, r.ErrorCode);
            Assert.False(r.Saved);
        }

        [Fact]
        public void Receipt_Parse_FailClosed_Structure()
        {
            string good = "ddarpt1\t1\t1\t0\t0\t1\tW18\t1\tok";
            Assert.True(AdminRemoteProtocol.TryParseReceipt(good, out _, out AdminRemoteErrorCode okCode, out string okErr), okErr);
            Assert.Equal(AdminRemoteErrorCode.None, okCode);

            string[] bad =
            {
                "",
                "ddrpt1\t1\t1\t0\t0\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\t0\t1\tW18\t1",
                "ddarpt1\t1\t1\t0\t0\t1\tW18\t1\tok\textra",
                "ddarpt1\t0\t1\t0\t0\t1\tW18\t1\tok",
                "ddarpt1\tx\t1\t0\t0\t1\tW18\t1\tok",
                "ddarpt1\t1\t2\t0\t0\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\t99\t0\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\tx\t0\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\t0\t0\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\tx\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\t0\tx\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\t10\t1\tW18\t1\tok",
                "ddarpt1\t1\t1\t0\t0\t1\tW18\t2\tok"
            };
            foreach (string payload in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseReceipt(payload, out _, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
                Assert.False(string.IsNullOrEmpty(error));
            }
        }

        [Fact]
        public void Receipt_Validate_RejectsInconsistentStates()
        {
            AdminRemoteErrorCode code; string error;
            // 成功回执带失败码
            var a = AdminRemoteOpReceipt.Success(1, 0, 1, "", true, "");
            a.ErrorCode = AdminRemoteErrorCode.TargetExecFailed;
            Assert.False(AdminRemoteProtocol.ValidateReceipt(a, out code, out error));
            // 失败回执不带失败码
            var b = new AdminRemoteOpReceipt { RequestId = 1, Ok = false, ErrorCode = AdminRemoteErrorCode.None, Level = 1 };
            Assert.False(AdminRemoteProtocol.ValidateReceipt(b, out code, out error));
            // 失败回执带 saved=true
            var c = new AdminRemoteOpReceipt { RequestId = 1, Ok = false, ErrorCode = AdminRemoteErrorCode.TargetExecFailed, Level = 1, Saved = true };
            Assert.False(AdminRemoteProtocol.ValidateReceipt(c, out code, out error));
            // 环数越界 / 等级非法 / 武魂 id 超长
            var d = AdminRemoteOpReceipt.Success(1, SkillSlotRules.DefaultMaxSlots + 1, 1, "", false, "");
            Assert.False(AdminRemoteProtocol.ValidateReceipt(d, out code, out error));
            var e = AdminRemoteOpReceipt.Success(1, 0, 0, "", false, "");
            Assert.False(AdminRemoteProtocol.ValidateReceipt(e, out code, out error));
            var f = AdminRemoteOpReceipt.Success(1, 0, 1, new string('W', AdminRemoteProtocol.MaxTextLength + 1), false, "");
            Assert.False(AdminRemoteProtocol.ValidateReceipt(f, out code, out error));
        }

        [Fact]
        public void Receipt_Detail_IsTruncatedToMax()
        {
            string longDetail = new string('字', AdminRemoteProtocol.MaxReceiptDetailLength + 30);
            var r = AdminRemoteOpReceipt.Success(1, 0, 1, "", true, longDetail);
            Assert.True(AdminRemoteProtocol.TrySerializeReceipt(r, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseReceipt(payload, out AdminRemoteOpReceipt parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(AdminRemoteProtocol.MaxReceiptDetailLength + 1, parsed.Detail.Length);
            Assert.EndsWith("…", parsed.Detail);
        }

        // ---------- 快照查询 ----------

        [Fact]
        public void Query_RoundTrip_AndFailClosed()
        {
            Assert.True(AdminRemoteProtocol.TrySerializeQuery(33, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseQuery(payload, out long id, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(33, id);
            Assert.Equal(AdminRemoteErrorCode.None, code);

            Assert.False(AdminRemoteProtocol.TrySerializeQuery(0, out _, out _));
            Assert.False(AdminRemoteProtocol.TrySerializeQuery(-1, out _, out _));

            string[] bad = { null, "", "ddaqry1", "ddaqry1\t0", "ddaqry1\t-2", "ddaqry1\tabc", "ddxqry1\t1", "ddaqry1\t1\textra" };
            foreach (string p in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseQuery(p, out _, out AdminRemoteErrorCode c, out string e), p ?? "null");
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, c);
                Assert.False(string.IsNullOrEmpty(e));
            }
        }

        // ---------- 状态快照 ----------

        private static SoulSaveData SampleSoulData()
        {
            var data = new SoulSaveData
            {
                SoulId = "W18",
                SoulCategory = "weapon",
                Level = 42,
                Rings = new List<AbsorbedRingRecord>
                {
                    new AbsorbedRingRecord { Slot = 1, Year = 500, AffixIds = new List<string> { "fire" } },
                    new AbsorbedRingRecord { Slot = 2, Year = 12000 }
                },
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord
                    {
                        WuhunId = "W18", SkillId = "W18_A01a", Name = "盾反", Prefix = "烈焰·", Type = "active",
                        Slot = 1, Order = 1, RingYear = 500, Element = "fire", AffixCount = 1
                    },
                    new SkillRefRecord
                    {
                        WuhunId = "W18", SkillId = "W18_P01a", Name = "铁壁", Prefix = "", Type = "passive",
                        Slot = 2, Order = 2, RingYear = 12000, Element = "", AffixCount = 1
                    }
                }
            };
            return data;
        }

        [Fact]
        public void Snapshot_RoundTrip_FromSoulData()
        {
            SoulSaveData data = SampleSoulData();
            var snap = AdminRemoteProtocol.FromSoulData(55, data, "1:3.2,3:8.0");
            Assert.NotNull(snap);
            Assert.Equal("W18", snap.WuhunId);
            Assert.Equal(42, snap.Level);
            Assert.Equal("500,12000", snap.RingYearsCsv);
            Assert.Equal("1:3.2,3:8.0", snap.CooldownSummary);

            Assert.True(AdminRemoteProtocol.TrySerializeSnapshot(snap, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseSnapshot(payload, out AdminRemoteSnapshot parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(55, parsed.RequestId);
            Assert.Equal("W18", parsed.WuhunId);
            Assert.Equal(42, parsed.Level);
            Assert.Equal("500,12000", parsed.RingYearsCsv);
            Assert.Equal("1:3.2,3:8.0", parsed.CooldownSummary);

            List<SkillRefRecord> skills = parsed.DecodeSkills();
            Assert.Equal(2, skills.Count);
            Assert.Equal("W18_A01a", skills[0].SkillId);
            Assert.Equal("烈焰·", skills[0].Prefix);
            Assert.Equal("盾反", skills[0].Name);
            Assert.Equal("active", skills[0].Type);
            Assert.Equal(1, skills[0].Slot);
            Assert.Equal(500, skills[0].RingYear);
            Assert.Equal("W18_P01a", skills[1].SkillId);
            Assert.Equal("passive", skills[1].Type);
            Assert.Equal(12000, skills[1].RingYear);
        }

        [Fact]
        public void Snapshot_AllowsUnawakenedPlayer_EmptyWuhunAndNoRingsNoSkills()
        {
            var snap = new AdminRemoteSnapshot { RequestId = 1, WuhunId = "", Level = 1, RingYearsCsv = "", SkillsCsv = "", CooldownSummary = "" };
            Assert.True(AdminRemoteProtocol.TrySerializeSnapshot(snap, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseSnapshot(payload, out AdminRemoteSnapshot parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal("", parsed.WuhunId);
            Assert.Empty(parsed.DecodeSkills());
        }

        [Fact]
        public void Snapshot_Parse_FailClosed_StructureAndFields()
        {
            string[] bad =
            {
                "",
                "ddasnap1\t1\tW18\t1\t\tabc",
                "ddxx1\t1\tW18\t1\t\t\t",
                "ddasnap1\t0\tW18\t1\t\t\t",
                "ddasnap1\t1\tW18\t0\t\t\t",
                "ddasnap1\t1\tW18\tx\t\t\t",
                "ddasnap1\t1\tW18\t1\t0\t\t",
                "ddasnap1\t1\tW18\t1\t" + (AdminPanelRules.MaxRingYear + 1) + "\t\t",
                "ddasnap1\t1\tW18\t1\t500,abc\t\t",
                "ddasnap1\t1\tW18\t1\t1,2,3,4,5,6,7,8,9,10\t\t",
                "ddasnap1\t1\tW18\t1\t\tgarbage-;-garbage\t",
                "ddasnap1\t1\tW18\t1\t\t\t1:abc",
                "ddasnap1\t1\tW18\t1\t\t\t0:3.0",
                "ddasnap1\t1\tW18\t1\t\t\t1:-3",
                "ddasnap1\t1\tW18\t1\t\t\textra",
                "ddasnap1\t1\t" + new string('W', AdminRemoteProtocol.MaxTextLength + 1) + "\t1\t\t\t"
            };
            foreach (string p in bad)
            {
                Assert.False(AdminRemoteProtocol.TryParseSnapshot(p, out _, out AdminRemoteErrorCode code, out string error), p);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
                Assert.False(string.IsNullOrEmpty(error));
            }
        }

        [Fact]
        public void Snapshot_SkillsCsv_Overlong_Rejected()
        {
            var snap = new AdminRemoteSnapshot
            {
                RequestId = 1,
                Level = 1,
                SkillsCsv = new string('a', AdminRemoteProtocol.MaxSkillCsvLength + 1)
            };
            Assert.False(AdminRemoteProtocol.TrySerializeSnapshot(snap, out _, out string error));
            Assert.Contains("超长", error);
        }

        // ---------- 冷却概要格式 ----------

        [Fact]
        public void CooldownSummary_FormatsSortedActiveOnly()
        {
            var cds = new Dictionary<int, float>
            {
                { 3, 10.5f },   // remaining 8.5 @ now=2
                { 1, 5.2f },    // remaining 3.2
                { 4, 1.0f },    // remaining -1 → 跳过
                { 0, 100f },    // key 0 → 跳过
                { 7, float.NaN },
                { 8, float.PositiveInfinity }
            };
            string summary = AdminRemoteRules.FormatCooldownSummary(cds, 2f);
            Assert.Equal("1:3.2,3:8.5", summary);
            Assert.Equal("", AdminRemoteRules.FormatCooldownSummary(null, 2f));
            Assert.Equal("", AdminRemoteRules.FormatCooldownSummary(new Dictionary<int, float>(), 2f));
        }

        [Fact]
        public void CooldownSummary_TruncatesAtMaxLength_KeepsWholeEntries()
        {
            var cds = new Dictionary<int, float>();
            for (int i = 1; i <= 60; i++) cds[i] = 1000f + i;
            string summary = AdminRemoteRules.FormatCooldownSummary(cds, 0f);
            Assert.True(summary.Length <= AdminRemoteProtocol.MaxCooldownSummaryLength);
            Assert.True(summary.Length > 0);
            // 截断后仍是合法概要（每项 key:value，逗号分隔）
            string[] entries = summary.Split(',');
            foreach (string entry in entries)
            {
                string[] kv = entry.Split(':');
                Assert.Equal(2, kv.Length);
                Assert.True(int.TryParse(kv[0], out _));
                Assert.True(float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _));
            }
            // 且能被快照校验接受
            var snap = new AdminRemoteSnapshot { RequestId = 1, Level = 1, CooldownSummary = summary };
            Assert.True(AdminRemoteProtocol.TrySerializeSnapshot(snap, out string payload, out string error), error);
            Assert.True(AdminRemoteProtocol.TryParseSnapshot(payload, out AdminRemoteSnapshot parsed, out AdminRemoteErrorCode code, out string perr), perr);
            Assert.Equal(AdminRemoteErrorCode.None, code);
            Assert.Equal(summary, parsed.CooldownSummary);
        }
    }
}
