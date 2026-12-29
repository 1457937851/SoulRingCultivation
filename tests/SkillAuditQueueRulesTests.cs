using System;
using System.Collections.Generic;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // forge-audit（技能审核队列）核心规则层 xUnit：codec 往返/坏件拒绝/未知键跳过、入队护栏、
    // 审核动作矩阵（owner 覆盖 + 勾选初始值 + reviewed FIFO 淘汰）、列表整形（admin 全量/本人过滤/
    // 30KB 截断）、搜索过滤、unix 格式化。纯逻辑零 Unity/BepInEx 引用，离线直测。
    // 结构保证「待审不进池」由 codec + 源码锁承担（pending 定义从不写注册表/清单/客机缓存/本地库）。
    // ============================================================================================
    public sealed class SkillAuditQueueRulesTests
    {
        // ============================================================================================
        // A. codec 往返 / 未知键跳过 / 坏件拒绝
        // ============================================================================================

        [Fact]
        public void Codec_Roundtrip_PreservesPendingAndReviewed()
        {
            var doc = new AuditQueueDocument();
            doc.Pending.Add(new AuditPendingEntry
            {
                Def = Def("dd_custom_a", "测试甲"),
                SubmitterName = "尘",
                SubmitterOwner = "owner-1001",
                SubmitUnix = 1700000000L,
            });
            doc.Reviewed.Add(new AuditReviewedRecord
            {
                SkillId = "dd_custom_b",
                Name = "测试乙",
                SubmitterName = "李四",
                SubmitterOwner = "owner-1002",
                SubmitUnix = 1700000100L,
                Result = SkillAuditQueueRules.ResultApproved,
                ReviewUnix = 1700000200L,
                ReviewerName = "房主",
                Reason = "",
                Shared = true,
            });

            string json = SkillAuditQueueRules.Serialize(doc);
            AuditQueueDocument parsed;
            string error;
            Assert.True(SkillAuditQueueRules.TryParse(json, out parsed, out error), "往返解析失败：" + error);

            Assert.Single(parsed.Pending);
            Assert.Equal("dd_custom_a", parsed.Pending[0].Def.SkillId);
            Assert.Equal("测试甲", parsed.Pending[0].Def.Name);
            Assert.Equal("尘", parsed.Pending[0].SubmitterName);
            Assert.Equal("owner-1001", parsed.Pending[0].SubmitterOwner);
            Assert.Equal(1700000000L, parsed.Pending[0].SubmitUnix);

            Assert.Single(parsed.Reviewed);
            Assert.Equal("dd_custom_b", parsed.Reviewed[0].SkillId);
            Assert.Equal("测试乙", parsed.Reviewed[0].Name);
            Assert.Equal(SkillAuditQueueRules.ResultApproved, parsed.Reviewed[0].Result);
            Assert.Equal(1700000200L, parsed.Reviewed[0].ReviewUnix);
            Assert.True(parsed.Reviewed[0].Shared);

            // 规范化确定性：重序列化逐字节一致
            Assert.Equal(json, SkillAuditQueueRules.Serialize(parsed));
        }

        [Fact]
        public void Codec_SkipsUnknownKeys_TopLevelAndEntry()
        {
            // 顶层未知键 "future" + pending 条目内未知键 "future_field" + reviewed 条目内未知键 "extra"
            string json =
                "{\"version\":1,\"future\":123,\"pending\":[{\"def\":" + SkillDefV3Json.Serialize(Def("dd_custom_a", "甲"))
                + ",\"submitter_name\":\"尘\",\"submitter_owner\":\"o1\",\"submit_unix\":1,\"future_field\":\"x\"}],"
                + "\"reviewed\":[{\"skill_id\":\"dd_custom_b\",\"name\":\"乙\",\"submitter_name\":\"李\",\"submitter_owner\":\"o2\","
                + "\"submit_unix\":2,\"result\":\"approved\",\"review_unix\":3,\"reviewer_name\":\"房\",\"reason\":\"\",\"is_shared\":true,\"extra\":9}]}";

            AuditQueueDocument doc;
            string error;
            Assert.True(SkillAuditQueueRules.TryParse(json, out doc, out error), "未知键应被跳过而非拒绝：" + error);
            Assert.Single(doc.Pending);
            Assert.Equal("dd_custom_a", doc.Pending[0].Def.SkillId);
            Assert.Single(doc.Reviewed);
            Assert.Equal("dd_custom_b", doc.Reviewed[0].SkillId);
        }

        [Fact]
        public void Codec_RejectsBadJson()
        {
            AuditQueueDocument doc;
            string error;
            Assert.False(SkillAuditQueueRules.TryParse(null, out doc, out error));
            Assert.False(SkillAuditQueueRules.TryParse("{ not valid", out doc, out error));
            Assert.False(SkillAuditQueueRules.TryParse("{\"version\":1,\"pending\":[}", out doc, out error)); // 数组坏件
            Assert.False(SkillAuditQueueRules.TryParse("{\"version\":1}\n{\"junk\":true}", out doc, out error)); // 结尾多余内容
        }

        [Fact]
        public void Codec_RejectsFutureVersion()
        {
            AuditQueueDocument doc;
            string error;
            Assert.False(SkillAuditQueueRules.TryParse("{\"version\":2,\"pending\":[],\"reviewed\":[]}", out doc, out error));
            Assert.Contains("版本", error);
        }

        [Fact]
        public void Codec_EmptyObject_IsEmptyQueue()
        {
            AuditQueueDocument doc;
            string error;
            Assert.True(SkillAuditQueueRules.TryParse("{}", out doc, out error), error);
            Assert.Empty(doc.Pending);
            Assert.Empty(doc.Reviewed);
        }

        // ============================================================================================
        // B. 入队护栏
        // ============================================================================================

        [Fact]
        public void Enqueue_Full100_RejectsNewId()
        {
            var doc = new AuditQueueDocument();
            for (int i = 0; i < SkillAuditQueueRules.MaxPending; i++)
            {
                string err;
                Assert.True(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_" + i, "技" + i), "尘", "owner", 1L, out err), err);
            }
            Assert.Equal(SkillAuditQueueRules.MaxPending, doc.Pending.Count);

            string error;
            Assert.False(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_overflow", "溢出"), "尘", "owner", 1L, out error));
            Assert.Equal(SkillAuditQueueRules.QueueFullReason, error);
            Assert.Equal(SkillAuditQueueRules.MaxPending, doc.Pending.Count); // 不写
        }

        [Fact]
        public void Enqueue_DuplicateId_UpsertsBackToPending()
        {
            var doc = new AuditQueueDocument();
            string err;
            Assert.True(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_a", "旧名"), "尘", "owner", 1L, out err));

            // 玩家改稿重投同 id：upsert 回 pending（替换，不新增）
            Assert.True(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_a", "新名"), "尘", "owner", 2L, out err));
            Assert.Single(doc.Pending);
            Assert.Equal("新名", doc.Pending[0].Def.Name);
            Assert.Equal(2L, doc.Pending[0].SubmitUnix);
        }

        [Fact]
        public void Enqueue_EmptySubmitterOwner_Rejected()
        {
            var doc = new AuditQueueDocument();
            string error;
            Assert.False(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_a", "甲"), "尘", "", 1L, out error));
            Assert.False(SkillAuditQueueRules.TryEnqueue(doc, Def("dd_custom_a", "甲"), "尘", null, 1L, out error));
            Assert.Empty(doc.Pending);
        }

        [Fact]
        public void Enqueue_NullOrEmptyDef_Rejected()
        {
            var doc = new AuditQueueDocument();
            string error;
            Assert.False(SkillAuditQueueRules.TryEnqueue(doc, null, "尘", "owner", 1L, out error));
            Assert.False(SkillAuditQueueRules.TryEnqueue(doc, new SkillDefV3(), "尘", "owner", 1L, out error)); // 空 skill_id
            Assert.Empty(doc.Pending);
        }

        // ============================================================================================
        // C. 审核动作矩阵（owner 覆盖 / 勾选初始值 / reviewed FIFO 淘汰）
        // ============================================================================================

        [Fact]
        public void ResolveAuditOwner_SharedGivesEmpty_NotSharedGivesSubmitter()
        {
            var pending = new AuditPendingEntry { SubmitterOwner = "owner-1001" };
            Assert.Equal("", SkillAuditQueueRules.ResolveAuditOwner(pending, true));
            Assert.Equal("owner-1001", SkillAuditQueueRules.ResolveAuditOwner(pending, false));
        }

        [Fact]
        public void SharedCheckboxInitial_EmptyOwnerGivesTrue_NonEmptyGivesFalse()
        {
            Assert.True(SkillAuditQueueRules.SharedCheckboxInitial(""));
            Assert.True(SkillAuditQueueRules.SharedCheckboxInitial(null));
            Assert.False(SkillAuditQueueRules.SharedCheckboxInitial("owner-1001"));
        }

        [Fact]
        public void Approve_ProducesApprovedRecord_WithMetadataAndShared()
        {
            var pending = new AuditPendingEntry
            {
                Def = Def("dd_custom_a", "测试甲"),
                SubmitterName = "尘",
                SubmitterOwner = "owner-1001",
                SubmitUnix = 100L,
            };
            AuditReviewedRecord rec = SkillAuditQueueRules.Approve(pending, "房主", 200L, shared: true);
            Assert.Equal(SkillAuditQueueRules.ResultApproved, rec.Result);
            Assert.Equal("dd_custom_a", rec.SkillId);
            Assert.Equal("测试甲", rec.Name);
            Assert.Equal("owner-1001", rec.SubmitterOwner);
            Assert.Equal(200L, rec.ReviewUnix);
            Assert.Equal("房主", rec.ReviewerName);
            Assert.Equal("", rec.Reason);
            Assert.True(rec.Shared);
        }

        [Fact]
        public void Reject_ProducesRejectedRecord_WithReason_SharedFalse()
        {
            var pending = new AuditPendingEntry
            {
                Def = Def("dd_custom_a", "测试甲"),
                SubmitterName = "尘",
                SubmitterOwner = "owner-1001",
                SubmitUnix = 100L,
            };
            AuditReviewedRecord rec = SkillAuditQueueRules.Reject(pending, "房主", 300L, "数值超模");
            Assert.Equal(SkillAuditQueueRules.ResultRejected, rec.Result);
            Assert.Equal("数值超模", rec.Reason);
            Assert.False(rec.Shared);
            Assert.Equal(300L, rec.ReviewUnix);
        }

        [Fact]
        public void ReviewUnix_NonEmpty_AndMonotonic()
        {
            var pending = new AuditPendingEntry { Def = Def("dd_custom_a", "甲"), SubmitterOwner = "o1" };
            AuditReviewedRecord r1 = SkillAuditQueueRules.Approve(pending, "房主", 100L, false);
            AuditReviewedRecord r2 = SkillAuditQueueRules.Reject(pending, "房主", 200L, "拒");
            Assert.True(r1.ReviewUnix > 0);
            Assert.True(r2.ReviewUnix > 0);
            Assert.True(r2.ReviewUnix > r1.ReviewUnix);
        }

        [Fact]
        public void AppendReviewed_Fifo200_EvictsOldest()
        {
            var doc = new AuditQueueDocument();
            for (int i = 0; i < SkillAuditQueueRules.MaxReviewed + 1; i++)
            {
                SkillAuditQueueRules.AppendReviewed(doc, new AuditReviewedRecord
                {
                    SkillId = "dd_custom_" + i,
                    Result = SkillAuditQueueRules.ResultApproved,
                });
            }
            Assert.Equal(SkillAuditQueueRules.MaxReviewed, doc.Reviewed.Count);
            Assert.Equal("dd_custom_1", doc.Reviewed[0].SkillId);   // 最旧（第 0 条）被淘汰
            Assert.Equal("dd_custom_" + SkillAuditQueueRules.MaxReviewed, doc.Reviewed[doc.Reviewed.Count - 1].SkillId);
        }

        // ============================================================================================
        // D. 列表整形 / 搜索 / 时间格式化
        // ============================================================================================

        [Fact]
        public void FilterVisible_AdminSeesAll_NonAdminSeesOnlyOwn()
        {
            var doc = new AuditQueueDocument();
            doc.Pending.Add(new AuditPendingEntry { Def = Def("dd_custom_a", "甲"), SubmitterOwner = "o1" });
            doc.Pending.Add(new AuditPendingEntry { Def = Def("dd_custom_b", "乙"), SubmitterOwner = "o2" });
            doc.Reviewed.Add(new AuditReviewedRecord { SkillId = "dd_custom_c", SubmitterOwner = "o1" });
            doc.Reviewed.Add(new AuditReviewedRecord { SkillId = "dd_custom_d", SubmitterOwner = "o3" });

            List<AuditListItem> admin = SkillAuditQueueRules.FilterVisible(doc, isAdmin: true, viewerOwner: "o1");
            Assert.Equal(4, admin.Count);

            List<AuditListItem> own = SkillAuditQueueRules.FilterVisible(doc, isAdmin: false, viewerOwner: "o1");
            Assert.Equal(2, own.Count);
            Assert.Contains(own, i => i.SkillId == "dd_custom_a");
            Assert.Contains(own, i => i.SkillId == "dd_custom_c");
            Assert.DoesNotContain(own, i => i.SkillId == "dd_custom_b");
            Assert.DoesNotContain(own, i => i.SkillId == "dd_custom_d");
        }

        [Fact]
        public void SerializeItemsTruncated_TruncatesOver30KB()
        {
            var items = new List<AuditListItem>();
            for (int i = 0; i < 5; i++)
            {
                items.Add(new AuditListItem
                {
                    IsReviewed = false,
                    SkillId = "dd_custom_" + i,
                    Name = new string('技', 5000),   // 中文 3 字节/字 ⇒ 单条 ~15KB
                    SubmitterName = "尘",
                    SubmitterOwner = "o1",
                    SubmitUnix = 1L,
                });
            }

            bool truncated;
            string json = SkillAuditQueueRules.SerializeItemsTruncated(items, SkillRegistryLimits.MaxChunkBytes, out truncated);
            Assert.True(truncated, "5×15KB 必超 30KB，应截断");
            Assert.True(Encoding.UTF8.GetByteCount(json) <= SkillRegistryLimits.MaxChunkBytes, "截断后 UTF-8 字节数必须 ≤ 30KB");
            Assert.StartsWith("[", json);
            Assert.EndsWith("]", json);
        }

        [Fact]
        public void SerializeItemsTruncated_UnderCap_NoTruncation()
        {
            var items = new List<AuditListItem>
            {
                new AuditListItem { IsReviewed = false, SkillId = "dd_custom_a", Name = "甲", SubmitterName = "尘", SubmitterOwner = "o1" },
            };
            bool truncated;
            string json = SkillAuditQueueRules.SerializeItemsTruncated(items, SkillRegistryLimits.MaxChunkBytes, out truncated);
            Assert.False(truncated);
            Assert.Contains("dd_custom_a", json);
        }

        [Fact]
        public void MatchFilter_NameOrSubmitterContains()
        {
            var item = new AuditListItem { Name = "烈焰斩", SubmitterName = "尘" };
            Assert.True(SkillAuditQueueRules.MatchFilter(item, "烈焰"));
            Assert.True(SkillAuditQueueRules.MatchFilter(item, "尘"));
            Assert.False(SkillAuditQueueRules.MatchFilter(item, "冰霜"));
            Assert.True(SkillAuditQueueRules.MatchFilter(item, null));   // 空查询命中全部
            Assert.True(SkillAuditQueueRules.MatchFilter(item, ""));
        }

        [Fact]
        public void FormatUnixTime_Epoch()
        {
            Assert.Equal("01-01 00:00", SkillAuditQueueRules.FormatUnixTime(0L));
            // 2024-01-02 03:04 UTC
            Assert.Equal("01-02 03:04", SkillAuditQueueRules.FormatUnixTime(1704164640L));
        }

        [Fact]
        public void ResolveQueuePath_RejectsNonAbsolute()
        {
            Assert.Null(SkillAuditQueueRules.ResolveQueuePath(null));
            Assert.Null(SkillAuditQueueRules.ResolveQueuePath(""));
            Assert.Null(SkillAuditQueueRules.ResolveQueuePath("worlds_local/MyWorld")); // 相对路径拒
            string abs = SkillAuditQueueRules.ResolveQueuePath("E:/worlds_local/MyWorld");
            Assert.NotNull(abs);
            Assert.EndsWith(SkillAuditQueueRules.AuditQueueFileName, abs);
        }

        // ============================================================================================
        // G. 列表/详情元数据解析（客机管理员 UI 层消费；与 SerializeItemsTruncated 往返）
        // ============================================================================================

        [Fact]
        public void ParseItems_Roundtrip_ThroughSerializeItemsTruncated()
        {
            var items = new List<AuditListItem>
            {
                new AuditListItem { IsReviewed = false, SkillId = "dd_custom_a", Name = "测试甲",
                    SubmitterName = "尘", SubmitterOwner = "owner-1001", SubmitUnix = 1700000000L },
                new AuditListItem { IsReviewed = true, SkillId = "dd_custom_b", Name = "测试乙",
                    SubmitterName = "李四", SubmitterOwner = "owner-1002", SubmitUnix = 1700000100L,
                    Result = SkillAuditQueueRules.ResultApproved, ReviewUnix = 1700000200L,
                    ReviewerName = "房主", Reason = "", Shared = true },
            };
            bool truncated;
            string json = SkillAuditQueueRules.SerializeItemsTruncated(items, 4096, out truncated);
            Assert.False(truncated);

            List<AuditListItem> parsed;
            string error;
            Assert.True(SkillAuditQueueRules.TryParseItems(json, out parsed, out error), "解析失败：" + error);
            Assert.Equal(2, parsed.Count);

            Assert.False(parsed[0].IsReviewed);
            Assert.Equal("dd_custom_a", parsed[0].SkillId);
            Assert.Equal("测试甲", parsed[0].Name);
            Assert.Equal("尘", parsed[0].SubmitterName);
            Assert.Equal("owner-1001", parsed[0].SubmitterOwner);
            Assert.Equal(1700000000L, parsed[0].SubmitUnix);

            Assert.True(parsed[1].IsReviewed);
            Assert.Equal(SkillAuditQueueRules.ResultApproved, parsed[1].Result);
            Assert.Equal(1700000200L, parsed[1].ReviewUnix);
            Assert.Equal("房主", parsed[1].ReviewerName);
            Assert.True(parsed[1].Shared);
        }

        [Fact]
        public void ParseDetailMetadata_ParsesPendingExistingOwner_AndReviewedShared()
        {
            // pending 详情元数据（含 existing_owner，覆写批准勾选初始值）
            string pendingJson = "{\"is_reviewed\":false,\"skill_id\":\"dd_custom_a\",\"name\":\"测试甲\",\"submitter_name\":\"尘\",\"submitter_owner\":\"owner-1001\",\"submit_unix\":1700000000,\"existing_owner\":\"\"}";
            AuditListItem p;
            string pOwner;
            string pErr;
            Assert.True(SkillAuditQueueRules.TryParseDetailMetadata(pendingJson, out p, out pOwner, out pErr), "pending 解析失败：" + pErr);
            Assert.False(p.IsReviewed);
            Assert.Equal("dd_custom_a", p.SkillId);
            Assert.Equal("", pOwner);

            // reviewed 详情元数据（含 result/review_unix/reason/is_shared）
            string reviewedJson = "{\"is_reviewed\":true,\"skill_id\":\"dd_custom_b\",\"name\":\"测试乙\",\"submitter_name\":\"李四\",\"submitter_owner\":\"owner-1002\",\"submit_unix\":1700000100,\"result\":\"approved\",\"review_unix\":1700000200,\"reviewer_name\":\"房主\",\"reason\":\"\",\"is_shared\":true}";
            AuditListItem r;
            string rOwner;
            string rErr;
            Assert.True(SkillAuditQueueRules.TryParseDetailMetadata(reviewedJson, out r, out rOwner, out rErr), "reviewed 解析失败：" + rErr);
            Assert.True(r.IsReviewed);
            Assert.Equal(SkillAuditQueueRules.ResultApproved, r.Result);
            Assert.Equal(1700000200L, r.ReviewUnix);
            Assert.True(r.Shared);
            Assert.Equal("", rOwner);
        }

        private static SkillDefV3 Def(string id, string name)
        {
            return new SkillDefV3 { SkillId = id, Name = name };
        }
    }
}
