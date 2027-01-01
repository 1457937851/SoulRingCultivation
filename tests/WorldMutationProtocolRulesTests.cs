using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B5（mp-world-store spec §4.1~§4.5 / §7.5.7）：权威写协议可提纯规则层直测。
    public sealed class WorldMutationProtocolRulesTests
    {
        private static Dictionary<string, string> Map(params string[] kv)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static WorldMutationAdmissionInput OkGate()
        {
            return new WorldMutationAdmissionInput
            {
                PeerReady = true,
                IdentityResolved = true,
                OpCode = WorldMutationOps.OpAddExp,
                ParamValid = true,
                Confirmed = true,
                RateAllowed = true,
                ProfileExists = true
            };
        }

        [Fact]
        public void Wire_StringMap_RoundTrips_AndRejectsGarbage()
        {
            Dictionary<string, string> src = Map("dd_level", "10", "dd_rings", "1|1000|stout", "DdTune", "a:1,2", "quote", "x\"y\\z");
            string json = WorldMutationWire.SerializeStringMap(src);
            Dictionary<string, string> back;
            Assert.True(WorldMutationWire.TryParseStringMap(json, out back));
            Assert.Equal(src.Count, back.Count);
            foreach (KeyValuePair<string, string> kv in src) Assert.Equal(kv.Value, back[kv.Key]);
            Assert.False(WorldMutationWire.TryParseStringMap("", out back));
            Assert.False(WorldMutationWire.TryParseStringMap("[]", out back));
            Assert.False(WorldMutationWire.TryParseStringMap("{\"a\":\"b\"} trailing", out back));
            Dictionary<string, string> empty;
            Assert.True(WorldMutationWire.TryParseStringMap("{}", out empty));
            Assert.Empty(empty);
            Assert.Equal("{}", WorldMutationWire.SerializeStringMap(null));
        }

        [Fact]
        public void Wire_Chunks_SplitAndJoin_CompleteOnly()
        {
            Assert.Equal(1, WorldMutationWire.ChunkCount(0, 4));
            Assert.Equal(3, WorldMutationWire.ChunkCount(9, 4));
            List<string> chunks = WorldMutationWire.SplitChunks("abcdefghi", 4);
            Assert.Equal(3, chunks.Count);
            Assert.Equal("abcd", chunks[0]);
            Assert.Equal("efgh", chunks[1]);
            Assert.Equal("i", chunks[2]);
            string joined;
            Assert.True(WorldMutationWire.TryJoinChunks(chunks, out joined));
            Assert.Equal("abcdefghi", joined);
            var hole = new List<string> { "a", null, "c" };
            Assert.False(WorldMutationWire.TryJoinChunks(hole, out joined));
            Assert.False(WorldMutationWire.TryJoinChunks(new List<string>(), out joined));
            List<string> oneEmpty = WorldMutationWire.SplitChunks("", 4);
            Assert.Single(oneEmpty);
            Assert.True(WorldMutationWire.TryJoinChunks(oneEmpty, out joined));
            Assert.Equal("", joined);
        }

        [Fact]
        public void Admission_EightSteps_FixedOrderFailClosed()
        {
            Assert.Equal(WorldMutationErrorCode.None, WorldMutationAdmissionRules.Admit(OkGate()));
            WorldMutationAdmissionInput g = OkGate(); g.PeerReady = false;
            Assert.Equal(WorldMutationErrorCode.NotReady, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.IdentityResolved = false;
            Assert.Equal(WorldMutationErrorCode.NotReady, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.BindingConflict = true; g.OpCode = 999;
            Assert.Equal(WorldMutationErrorCode.IdentityConflict, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.BindingInvalid = true;
            Assert.Equal(WorldMutationErrorCode.NotReady, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.BindingInvalid = true; g.StoreReadOnly = true;
            Assert.Equal(WorldMutationErrorCode.ProfileReadOnly, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.OpCode = 999; g.ParamValid = false;
            Assert.Equal(WorldMutationErrorCode.UnknownOp, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.OpCode = WorldMutationOps.OpUnknown;
            Assert.Equal(WorldMutationErrorCode.UnknownOp, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.ParamValid = false; g.Confirmed = false;
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.OpCode = WorldMutationOps.OpSwitchSoul; g.Confirmed = false; g.RateAllowed = false;
            Assert.Equal(WorldMutationErrorCode.ConfirmationMissing, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.RateAllowed = false; g.ProfileReadOnly = true; g.ProfileExists = false;
            Assert.Equal(WorldMutationErrorCode.RateLimited, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.ProfileReadOnly = true; g.ProfileExists = false;
            Assert.Equal(WorldMutationErrorCode.ProfileReadOnly, WorldMutationAdmissionRules.Admit(g));
            g = OkGate(); g.ProfileExists = false;
            Assert.Equal(WorldMutationErrorCode.NotReady, WorldMutationAdmissionRules.Admit(g));
            Assert.Equal(WorldMutationErrorCode.ServerInternal, WorldMutationAdmissionRules.Admit(null));
        }

        [Fact]
        public void Admission_WeakOps_BypassRateLimit_ButStrongOpsDoNot()
        {
            WorldMutationAdmissionInput g = OkGate();
            g.OpCode = WorldMutationOps.OpSetSpirit; g.RateAllowed = false;
            Assert.Equal(WorldMutationErrorCode.None, WorldMutationAdmissionRules.Admit(g));
            g.OpCode = WorldMutationOps.OpClearCooldowns; g.RateAllowed = false;
            Assert.Equal(WorldMutationErrorCode.None, WorldMutationAdmissionRules.Admit(g));
            g.OpCode = WorldMutationOps.OpAddExp; g.RateAllowed = false;
            Assert.Equal(WorldMutationErrorCode.RateLimited, WorldMutationAdmissionRules.Admit(g));
            Assert.True(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetSpirit));
            Assert.True(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpClearCooldowns));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpAddExp));
            Assert.Equal(40, WorldMutationRateLimit.RateLimitPerWindow);
            Assert.Equal(10f, WorldMutationRateLimit.RateLimitWindowSeconds);
        }

        [Fact]
        public void PendingTable_AllocateAddComplete_RejectsDuplicateAndForged()
        {
            var t = new WorldMutationPendingTable();
            long id1 = t.NextRequestId();
            long id2 = t.NextRequestId();
            Assert.Equal(1L, id1);
            Assert.Equal(2L, id2);
            string err;
            Assert.True(t.TryAdd(id1, WorldMutationOps.OpAddExp, "{}", false, 10f, out err));
            Assert.False(t.TryAdd(id1, WorldMutationOps.OpAddExp, "{}", false, 10f, out err));
            Assert.False(t.TryAdd(0L, WorldMutationOps.OpAddExp, "{}", false, 10f, out err));
            Assert.Equal(1, t.Count);
            WorldMutationPendingEntry e;
            Assert.False(t.Complete(999L, out e));
            Assert.Equal(1, t.Count);
            Assert.True(t.Complete(id1, out e));
            Assert.Equal(id1, e.RequestId);
            Assert.Equal(0, t.Count);
            Assert.True(t.TryAdd(id2, WorldMutationOps.OpSetSpirit, "{}", true, 11f, out err));
            Assert.True(t.TryGet(id2, out e));
            Assert.True(e.Weak);
            t.Clear();
            Assert.Equal(0, t.Count);
        }

        [Fact]
        public void PendingTable_Expire_AtFiveSeconds_ClockBackwardsSafe()
        {
            var t = new WorldMutationPendingTable();
            string err;
            t.TryAdd(1L, WorldMutationOps.OpAddExp, "{}", false, 100f, out err);
            t.TryAdd(2L, WorldMutationOps.OpSetSpirit, "{}", true, 102f, out err);
            var expired = new List<WorldMutationPendingEntry>();
            // [规格同步 · mp-client-restrict-relax R3] 超时 5f→12f：边界改为按常量现算（不是放宽，仍钉边界精确）
            Assert.Equal(0, t.Expire(100f + WorldMutationClientRules.TimeoutSeconds - 0.01f, WorldMutationClientRules.TimeoutSeconds, expired));
            Assert.Equal(1, t.Expire(100f + WorldMutationClientRules.TimeoutSeconds, WorldMutationClientRules.TimeoutSeconds, expired));
            Assert.Equal(1L, expired[0].RequestId);
            Assert.Equal(1, t.Count);
            expired.Clear();
            Assert.Equal(0, t.Expire(50f, 5f, expired));
            Assert.Equal(1, t.Expire(107f, 5f, expired));
            Assert.Equal(2L, expired[0].RequestId);
            Assert.True(expired[0].Weak);
            // [规格同步 · mp-client-restrict-relax R1/R3] 按拍板同步（不是放宽）：超时 5→12、连续失败阈值 3→6
            Assert.Equal(12f, WorldMutationClientRules.TimeoutSeconds);
            Assert.Equal(6, WorldMutationClientRules.MaxConsecutiveFailures);
            Assert.Equal(12f, WorldMutationPendingTable.TimeoutSeconds);
        }

        [Fact]
        public void ClientRules_P8a_PromptsDistinct_RollbackOnlyStrong_ThreeFailuresReadOnly()
        {
            string reject = WorldMutationClientRules.RejectPromptZh("魂环年份超出允许范围");
            string timeout = WorldMutationClientRules.TimeoutPromptZh;
            Assert.Contains("魂环年份超出允许范围", reject);
            Assert.Contains("房主判定", reject);
            Assert.Contains("没收到房主回应", timeout);
            Assert.NotEqual(reject, timeout);
            Assert.False(string.IsNullOrEmpty(WorldMutationClientRules.ChannelReadOnlyPromptZh));
            Assert.NotEqual(WorldMutationClientRules.ChannelReadOnlyPromptZh, timeout);
            Assert.True(WorldMutationClientRules.ShouldRollback(false));
            Assert.False(WorldMutationClientRules.ShouldRollback(true));
            Assert.True(WorldMutationClientRules.ShouldCountFailure(false));
            Assert.False(WorldMutationClientRules.ShouldCountFailure(true));
            // [规格同步 · mp-client-restrict-relax R1] 按拍板同步（不是放宽）：阈值 3→6
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(1));
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(2));
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(3));
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(4));
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(5));
            Assert.True(WorldMutationClientRules.ReachesChannelReadOnly(6));
            Assert.True(WorldMutationClientRules.ReachesChannelReadOnly(7));
            Assert.Contains("同步失败", WorldMutationClientRules.SyncRejectedPromptZh(WorldMutationErrorCode.ProfileReadOnly, ""));
            Assert.Equal("world_mutate_reject", WorldMutationClientRules.AuditOpMutateReject);
            Assert.Equal("world_mutate_channel_readonly", WorldMutationClientRules.AuditOpChannelReadOnly);
        }

        [Fact]
        public void Collision_RerollShortCode_ValidInvalid_AndCharset()
        {
            string newId;
            Assert.True(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_wanjiangui_k3f9x2ab", "aaaaaaaa", out newId));
            Assert.Equal("dd_custom_wanjiangui_aaaaaaaa", newId);
            Assert.True(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_skill_12345678", "00000000", out newId));
            Assert.Equal("dd_custom_skill_00000000", newId);
            Assert.False(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_wanjiangui", "aaaaaaaa", out newId));
            Assert.False(WorldLibraryCollisionRules.TryReplaceShortCode("baseline_id", "aaaaaaaa", out newId));
            Assert.False(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_a_ABCDEFGH", "aaaaaaaa", out newId));
            Assert.False(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_wanjiangui_k3f9x2ab", "short", out newId));
            Assert.False(WorldLibraryCollisionRules.TryReplaceShortCode("dd_custom_wanjiangui_k3f9x2ab", "ABCDEFGH", out newId));
            Assert.True(WorldLibraryCollisionRules.IsShortCode("a1b2c3d4"));
            Assert.False(WorldLibraryCollisionRules.IsShortCode("ABCDEFGH"));
            Assert.False(WorldLibraryCollisionRules.IsShortCode("short"));
            Assert.Equal("SkillIdTaken", WorldLibraryCollisionRules.CodeSkillIdTaken);
            Assert.Equal(8, SkillForgeCopyAsCustom.ShortCodeLength);
            Assert.Equal(64, SkillForgeCopyAsCustom.MaxSkillIdLength);
        }

        // ---------------- mp-fix-world-mutation-sync（issue 03/04）：实发经验额 + 合并/限速/退避 ----------------

        [Fact]
        public void Diff_AddExp_ThreeArg_UsesXpGranted_NotResidualExpDelta()
        {
            var before = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            int lv = 1;
            float ex = 100000f;
            SoulProgression.ApplyXp(99, 0, ref lv, ref ex, null);
            var after = new SoulSaveData { Level = lv, Exp = ex, SoulId = "W01", SoulCategory = "weapon" };
            Assert.Equal(10, lv);

            WorldMutationIntent add = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after, 100000f), WorldMutationOps.OpAddExp);
            Assert.NotNull(add);
            Assert.Equal("100000", add.Param["xpAmount"]);
            Assert.Single(WorldMutationDiffRules.DeriveIntents(before, after, 100000f));

            // 反例锚：旧 2 参差量口径只发残留 Exp 差（跨级被算小 → 房主重算后等级远低于客机）
            WorldMutationIntent legacy = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after), WorldMutationOps.OpAddExp);
            Assert.NotNull(legacy);
            Assert.NotEqual("100000", legacy.Param["xpAmount"]);
        }

        [Fact]
        public void Diff_AddExp_ThreeArg_HostRecompute_MatchesClient_OldPathDiverges()
        {
            var before = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            int lv = 1;
            float ex = 100000f;
            SoulProgression.ApplyXp(99, 0, ref lv, ref ex, null);
            var after = new SoulSaveData { Level = lv, Exp = ex, SoulId = "W01", SoulCategory = "weapon" };
            WorldMutationIntent add = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after, 100000f), WorldMutationOps.OpAddExp);
            Assert.NotNull(add);
            var hostCopy = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            WorldMutationResult r = WorldMutationRules.Apply(hostCopy, WorldMutationOps.OpAddExp, Map("xpAmount", add.Param["xpAmount"]), new WorldMutationLimits());
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal(after.Level, hostCopy.Level);
            Assert.True(Math.Abs(after.Exp - hostCopy.Exp) < 0.01f);

            // 反例锚：旧口径 1144 ⇒ 房主落更低等级（本用例能抓到旧 bug）
            var hostOld = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            WorldMutationResult rOld = WorldMutationRules.Apply(hostOld, WorldMutationOps.OpAddExp, Map("xpAmount", "1144"), new WorldMutationLimits());
            Assert.True(rOld.Ok, rOld.ErrorZh);
            Assert.True(hostOld.Level < after.Level);
        }

        [Fact]
        public void Diff_AddExp_ThreeArg_ClampsToMaxGrantXp_And_CappedNoOp_And_ZeroGrant()
        {
            var before = new SoulSaveData { Level = 1, Exp = 0f, SoulId = "W01", SoulCategory = "weapon" };
            int lv = 1;
            float ex = 100000f;
            SoulProgression.ApplyXp(99, 0, ref lv, ref ex, null);
            var after = new SoulSaveData { Level = lv, Exp = ex, SoulId = "W01", SoulCategory = "weapon" };

            WorldMutationIntent clamped = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after, 100000000f), WorldMutationOps.OpAddExp);
            Assert.NotNull(clamped);
            Assert.Equal("10000000", clamped.Param["xpAmount"]);
            Assert.Equal(AdminPanelRules.MaxGrantXp, 10000000);

            // 满级封顶后再加（before == after）⇒ xpGranted>0 也不发
            var capped = new SoulSaveData { Level = 10, Exp = SoulProgression.Need(10), SoulId = "W01", SoulCategory = "weapon" };
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(capped, capped, 100000f));

            // xpGranted=0 且 delta 为负（非 AddExp 路径，如降级/清环）⇒ 不发 OpAddExp
            var beforeNeg = new SoulSaveData { Level = 10, Exp = 500f, SoulId = "W01", SoulCategory = "weapon" };
            var afterNeg = new SoulSaveData { Level = 4, Exp = 100f, SoulId = "W01", SoulCategory = "weapon" };
            Assert.Null(FindIntent(WorldMutationDiffRules.DeriveIntents(beforeNeg, afterNeg, 0f), WorldMutationOps.OpAddExp));
        }

        [Fact]
        public void MergeRules_StrongQueue_CoalescesMasteryAndAddExp_PreservesOrder_PushFront()
        {
            var q = new WorldMutationStrongQueue();
            string[] masteries = new[] { "0.02", "0.04", "0.06", "0.08", "0.1" };
            for (int i = 0; i < masteries.Length; i++)
            {
                q.Enqueue(new WorldMutationIntent
                {
                    OpCode = WorldMutationOps.OpSetMastery,
                    Param = Map("mastery", masteries[i])
                });
            }
            Assert.Equal(1, q.Count);
            WorldMutationIntent m = q.Dequeue();
            Assert.Equal("0.1", m.Param["mastery"]);
            Assert.Equal(0, q.Count);

            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "10") });
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "20") });
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "30") });
            Assert.Equal(1, q.Count);
            Assert.Equal("60", q.Dequeue().Param["xpAmount"]);

            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "9999999") });
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "9999999") });
            Assert.Equal("10000000", q.Dequeue().Param["xpAmount"]);

            // 异 op 不合并、FIFO 顺序保持（先加经验后吸环不可乱序）
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "5") });
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpSetMastery, Param = Map("mastery", "0.3") });
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAbsorbRing, Param = Map("year", "400", "slot", "1") });
            Assert.Equal(3, q.Count);
            Assert.Equal(WorldMutationOps.OpAddExp, q.Dequeue().OpCode);
            Assert.Equal(WorldMutationOps.OpSetMastery, q.Dequeue().OpCode);
            Assert.Equal(WorldMutationOps.OpAbsorbRing, q.Dequeue().OpCode);
            Assert.Equal(0, q.Count);
            Assert.Null(q.Dequeue());

            // PushFront（RateLimited 退避重发插回队首，不参与合并）
            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "1") });
            q.PushFront(new WorldMutationIntent { OpCode = WorldMutationOps.OpSetMastery, Param = Map("mastery", "0.5") });
            q.PushFront(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "2") });
            Assert.Equal(3, q.Count);
            WorldMutationIntent head = q.Dequeue();
            Assert.Equal(WorldMutationOps.OpAddExp, head.OpCode);
            Assert.Equal("2", head.Param["xpAmount"]);
            Assert.Equal(WorldMutationOps.OpSetMastery, q.Dequeue().OpCode);
            Assert.Equal("1", q.Dequeue().Param["xpAmount"]);

            q.Enqueue(new WorldMutationIntent { OpCode = WorldMutationOps.OpAddExp, Param = Map("xpAmount", "7") });
            q.Clear();
            Assert.Equal(0, q.Count);

            // Weak 不一致不合并；未知 op 不合并
            Assert.False(WorldMutationMergeRules.TryMerge(
                new WorldMutationIntent { OpCode = WorldMutationOps.OpSetMastery, Weak = false, Param = Map("mastery", "0.1") },
                new WorldMutationIntent { OpCode = WorldMutationOps.OpSetMastery, Weak = true, Param = Map("mastery", "0.2") }));
            Assert.False(WorldMutationMergeRules.TryMerge(null, null));
        }

        [Fact]
        public void RateLimit_Quota40_AdmitsCompliantBurst20_Rejects41st_OldQuota3WouldBlock()
        {
            var w = new SkillRateLimitWindow();
            int admitted = 0;
            for (int i = 0; i < 40; i++)
            {
                if (SkillRateLimitRules.Admit(ref w, 100f, WorldMutationRateLimit.RateLimitPerWindow, WorldMutationRateLimit.RateLimitWindowSeconds)) admitted++;
            }
            Assert.Equal(40, admitted);
            Assert.False(SkillRateLimitRules.Admit(ref w, 100f, WorldMutationRateLimit.RateLimitPerWindow, WorldMutationRateLimit.RateLimitWindowSeconds));

            // 合规客机硬上限：10 秒内每 0.5 秒一条 = 20 条 ⇒ 全放行（20 < 40，2× 余量）
            var w2 = new SkillRateLimitWindow();
            int ok20 = 0;
            for (int i = 0; i < 20; i++)
            {
                float t = 100f + i * WorldMutationClientRules.StrongMinSendIntervalSeconds;
                if (SkillRateLimitRules.Admit(ref w2, t, WorldMutationRateLimit.RateLimitPerWindow, WorldMutationRateLimit.RateLimitWindowSeconds)) ok20++;
            }
            Assert.Equal(20, ok20);
            Assert.Equal(20, (int)(WorldMutationRateLimit.RateLimitWindowSeconds / WorldMutationClientRules.StrongMinSendIntervalSeconds));

            // 反例锚：旧 3 条/10 秒口径下，同样 20 条在第 4 条就被拒
            var w3 = new SkillRateLimitWindow();
            int okOld = 0;
            for (int i = 0; i < 20; i++)
            {
                float t = 100f + i * WorldMutationClientRules.StrongMinSendIntervalSeconds;
                if (SkillRateLimitRules.Admit(ref w3, t, 3, WorldMutationRateLimit.RateLimitWindowSeconds)) okOld++;
            }
            Assert.Equal(3, okOld);
        }

        [Fact]
        public void RateLimited_BackoffPolicy_ConstantsAndTruthTable()
        {
            Assert.Equal(40, WorldMutationRateLimit.RateLimitPerWindow);
            Assert.Equal(10f, WorldMutationRateLimit.RateLimitWindowSeconds);
            Assert.Equal(6, WorldMutationClientRules.MaxRateLimitRetries);
            Assert.Equal(2.5f, WorldMutationClientRules.RateLimitedRetryDelaySeconds);
            Assert.Equal(0.5f, WorldMutationClientRules.StrongMinSendIntervalSeconds);
            // 不变式：退避总额（6×2.5=15s）必须大于 1 个限速窗口（10s）
            Assert.True(WorldMutationClientRules.MaxRateLimitRetries * WorldMutationClientRules.RateLimitedRetryDelaySeconds > WorldMutationRateLimit.RateLimitWindowSeconds);
            for (int r = 0; r < WorldMutationClientRules.MaxRateLimitRetries; r++)
                Assert.True(WorldMutationClientRules.ShouldDeferRateLimit(WorldMutationErrorCode.RateLimited, r));
            Assert.False(WorldMutationClientRules.ShouldDeferRateLimit(WorldMutationErrorCode.RateLimited, WorldMutationClientRules.MaxRateLimitRetries));
            Assert.False(WorldMutationClientRules.ShouldDeferRateLimit(WorldMutationErrorCode.ParamInvalid, 0));
            Assert.False(WorldMutationClientRules.ShouldDeferRateLimit(WorldMutationErrorCode.None, 0));
        }

        private static WorldMutationIntent FindIntent(List<WorldMutationIntent> list, int opCode)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].OpCode == opCode) return list[i];
            return null;
        }

        [Fact]
        public void Diff_RingAdded_ProducesAbsorbRing_AndSkipsAddExp()
        {
            var before = new SoulSaveData { Level = 10, Exp = 5f, SoulId = "W01", SoulCategory = "weapon" };
            var after = new SoulSaveData
            {
                Level = 10, Exp = 555f, SoulId = "W01", SoulCategory = "weapon",
                Rings = new List<AbsorbedRingRecord>
                {
                    new AbsorbedRingRecord { Slot = 1, Year = 400, AffixIds = new List<string> { "stout", "fury" } }
                }
            };
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveIntents(before, after);
            WorldMutationIntent ring = FindIntent(intents, WorldMutationOps.OpAbsorbRing);
            Assert.NotNull(ring);
            Assert.Equal("400", ring.Param["year"]);
            Assert.Equal("1", ring.Param["slot"]);
            Assert.Equal("stout,fury", ring.Param["affixCsv"]);
            Assert.Null(FindIntent(intents, WorldMutationOps.OpAddExp));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, before));
        }

        [Fact]
        public void Diff_Bones_AddReplaceRemove()
        {
            var before = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon" };
            var after = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Bones = new List<BoneEntry> { new BoneEntry { Slot = "head", Year = 1000, Affix = "lifesteal" } }
            };
            List<WorldMutationIntent> add = WorldMutationDiffRules.DeriveIntents(before, after);
            WorldMutationIntent addBone = FindIntent(add, WorldMutationOps.OpAddBone);
            Assert.NotNull(addBone);
            Assert.Equal("head", addBone.Param["slot"]);
            Assert.Equal("1000", addBone.Param["year"]);
            Assert.Equal("lifesteal", addBone.Param["affix"]);
            List<WorldMutationIntent> removed = WorldMutationDiffRules.DeriveIntents(after, before);
            WorldMutationIntent remBone = FindIntent(removed, WorldMutationOps.OpRemoveBone);
            Assert.NotNull(remBone);
            Assert.Equal("head", remBone.Param["slot"]);
        }

        [Fact]
        public void Diff_Skills_GrantClearOneClearAll()
        {
            var before = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon" };
            var after = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A01a", WuhunId = "W01", Type = "active", Slot = 1, Order = 1, Name = "斩" }
                }
            };
            List<WorldMutationIntent> granted = WorldMutationDiffRules.DeriveIntents(before, after);
            WorldMutationIntent grant = FindIntent(granted, WorldMutationOps.OpGrantSkill);
            Assert.NotNull(grant);
            Assert.Equal("W01_A01a", grant.Param["skillId"]);
            Assert.Equal("W01", grant.Param["wuhunId"]);
            Assert.Equal("active", grant.Param["type"]);
            List<WorldMutationIntent> cleared = WorldMutationDiffRules.DeriveIntents(after, before);
            Assert.NotNull(FindIntent(cleared, WorldMutationOps.OpClearSkillsAll));
            var after2 = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A02a", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 }
                }
            };
            var afterBoth = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "W01_A01a", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 },
                    new SkillRefRecord { SkillId = "W01_A02a", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 }
                }
            };
            List<WorldMutationIntent> one = WorldMutationDiffRules.DeriveIntents(afterBoth, after2);
            Assert.NotNull(FindIntent(one, WorldMutationOps.OpClearSkillOne));
        }

        [Fact]
        public void Diff_MoveSkillSlot_SwapPair()
        {
            var before = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "A", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 },
                    new SkillRefRecord { SkillId = "B", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 }
                }
            };
            var after = new SoulSaveData
            {
                SoulId = "W01", SoulCategory = "weapon",
                Skills = new List<SkillRefRecord>
                {
                    new SkillRefRecord { SkillId = "A", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 },
                    new SkillRefRecord { SkillId = "B", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 }
                }
            };
            List<WorldMutationIntent> list = WorldMutationDiffRules.DeriveIntents(before, after);
            WorldMutationIntent move = FindIntent(list, WorldMutationOps.OpMoveSkillSlot);
            Assert.NotNull(move);
            Assert.Equal("1", move.Param["fromSlot"]);
            Assert.Equal("2", move.Param["toSlot"]);
        }

        [Fact]
        public void Diff_SoulReset_AwakenRerollSwitch()
        {
            var empty = new SoulSaveData();
            var awoken = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon", ModelTier = 2 };
            Assert.Equal(WorldMutationOps.OpAwaken, FindIntent(WorldMutationDiffRules.DeriveIntents(empty, awoken), WorldMutationOps.OpAwaken).OpCode);
            var rerolled = new SoulSaveData { SoulId = "W01", SoulCategory = "weapon", RerollCount = 1 };
            WorldMutationIntent reroll = FindIntent(WorldMutationDiffRules.DeriveIntents(awoken, rerolled), WorldMutationOps.OpReroll);
            Assert.NotNull(reroll);
            Assert.Equal("W01", reroll.Param["soulId"]);
            var switched = new SoulSaveData { SoulId = "W02", SoulCategory = "weapon" };
            WorldMutationIntent sw = FindIntent(WorldMutationDiffRules.DeriveIntents(awoken, switched), WorldMutationOps.OpSwitchSoul);
            Assert.NotNull(sw);
            Assert.Equal("W02", sw.Param["soulId"]);
        }

        [Fact]
        public void Diff_AddExp_And_TuneSetReset()
        {
            var before = new SoulSaveData { Level = 10, Exp = 10f, SoulId = "W01", SoulCategory = "weapon" };
            var after = new SoulSaveData { Level = 10, Exp = 25f, SoulId = "W01", SoulCategory = "weapon" };
            WorldMutationIntent exp = FindIntent(WorldMutationDiffRules.DeriveIntents(before, after), WorldMutationOps.OpAddExp);
            Assert.NotNull(exp);
            Assert.Equal("15", exp.Param["xpAmount"]);
            var table = new Dictionary<string, TuneEntry>(StringComparer.Ordinal);
            table["W01_A01a"] = new TuneEntry(2, 3);
            string tunedText = TuneInvestmentRules.FormatTable(table);
            var tuned = new SoulSaveData { Level = 10, Exp = 10f, SoulId = "W01", SoulCategory = "weapon", TuneText = tunedText };
            WorldMutationIntent set = FindIntent(WorldMutationDiffRules.DeriveIntents(before, tuned), WorldMutationOps.OpTuneSet);
            Assert.NotNull(set);
            Assert.Equal("W01_A01a", set.Param["skillId"]);
            Assert.Equal("2", set.Param["damage"]);
            Assert.Equal("3", set.Param["cooldown"]);
            WorldMutationIntent reset = FindIntent(WorldMutationDiffRules.DeriveIntents(tuned, before), WorldMutationOps.OpTuneReset);
            Assert.NotNull(reset);
            Assert.Equal("W01_A01a", reset.Param["skillId"]);
        }

        [Fact]
        public void Diff_WeakSpiritAndCooldowns_NoStrongIntent()
        {
            var before = new SoulSaveData { Level = 10, Exp = 10f, Spirit = 10f, CooldownsText = "1:3.0", SoulId = "W01", SoulCategory = "weapon" };
            var after = new SoulSaveData { Level = 10, Exp = 10f, Spirit = 99f, CooldownsText = "", SoulId = "W01", SoulCategory = "weapon" };
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, after));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(null, after));
            Assert.Empty(WorldMutationDiffRules.DeriveIntents(before, null));
        }

        // ---------------- B5 返工 B：含加成 cap（CapBonusPct）＋XP 曲线注入直测 ----------------

        [Fact]
        public void AbsorbRing_CapBonusPct_MatchesClientSlotCapFormula_PreAddRings()
        {
            const string soulId = "W01";
            float resCap = ArchetypeRules.ResistCapPct(soulId, 60f);
            var ringsBefore = new List<AbsorbedRingRecord>
            {
                new AbsorbedRingRecord { Slot = 1, Year = 400, AffixIds = new List<string> { "stout" } }
            };
            float preBonus = RingAffixCalculator.Compute(ringsBefore, resCap).PhysiqueBonus;
            Assert.Equal(0.05f, preBonus, 4);
            float cfgPhysique = 0.15f;
            // 客机时序（DouluoDalu.cs AbsorbCapWithBonusForSlot）：Rings.Add 之前取 slotCap；新环自身词缀不计入。
            float slotCap = SoulProgression.CapForSlot(2, SoulProgression.DefaultRingCaps) * (1f + cfgPhysique + preBonus);
            float overflow = SoulProgression.OverflowXp(1000, slotCap, 20, 99, 320f, 0.90f);
            var data = new SoulSaveData
            {
                Level = 20, Exp = 3f, Spirit = 50f, SoulId = soulId, SoulCategory = "weapon",
                Rings = new List<AbsorbedRingRecord>
                {
                    new AbsorbedRingRecord { Slot = 1, Year = 400, AffixIds = new List<string> { "stout" } }
                }
            };
            var limits = new WorldMutationLimits { MaxLevel = 99, CapBonusPct = cfgPhysique + preBonus, XpCurveBase = 320f, XpCurvePow = 0.90f };
            WorldMutationResult r = WorldMutationRules.Apply(data, WorldMutationOps.OpAbsorbRing, Map("year", "1000", "affixCsv", "stout"), limits);
            Assert.True(r.Ok, r.ErrorZh);
            int expLevel = 20;
            float expVal = 3f + overflow;
            SoulProgression.ApplyXp(99, 2, ref expLevel, ref expVal, null, 320f, 0.90f);
            Assert.Equal(expLevel, data.Level);
            // 容差 2 位：服务器 1f+(cfg+ring) 与客机 (1f+cfg)+ring 仅差浮点结合律（相对 ~1e-6），非语义差异
            Assert.Equal(expVal, data.Exp, 2);
            Assert.True(Math.Abs(expVal - data.Exp) < 0.05f);
            // 反例：若把新环自身词缀也折入（+0.05）=> cap 更大 => 溢出更少 => 与客机分叉
            float wrongCap = SoulProgression.CapForSlot(2, SoulProgression.DefaultRingCaps) * (1f + cfgPhysique + preBonus + 0.05f);
            Assert.True(SoulProgression.OverflowXp(1000, wrongCap, 20, 99, 320f, 0.90f) < overflow);
        }

        [Fact]
        public void AbsorbRing_DefaultLimits_CapBonusZero_KeepsB1Behavior()
        {
            var data = new SoulSaveData { Level = 20, Exp = 0f, Spirit = 50f, SoulId = "W01", SoulCategory = "weapon" };
            WorldMutationResult r = WorldMutationRules.Apply(data, WorldMutationOps.OpAbsorbRing, Map("year", "1000"), new WorldMutationLimits());
            Assert.True(r.Ok, r.ErrorZh);
            float ov = SoulProgression.OverflowXp(1000, 423f, 20, 99);
            int lv = 20;
            float ex = ov;
            SoulProgression.ApplyXp(99, 1, ref lv, ref ex, null);
            Assert.Equal(lv, data.Level);
            Assert.Equal(ex, data.Exp, 3);
        }

        [Fact]
        public void CurveParams_Honored_InAbsorbRingAndAddExp()
        {
            var data = new SoulSaveData { Level = 20, Exp = 0f, Spirit = 50f, SoulId = "W01", SoulCategory = "weapon" };
            var limits = new WorldMutationLimits { MaxLevel = 99, XpCurveBase = 500f, XpCurvePow = 0.7f };
            WorldMutationResult r = WorldMutationRules.Apply(data, WorldMutationOps.OpAbsorbRing, Map("year", "1000"), limits);
            Assert.True(r.Ok, r.ErrorZh);
            float ov = SoulProgression.OverflowXp(1000, 423f, 20, 99, 500f, 0.7f);
            int lv = 20;
            float ex = ov;
            SoulProgression.ApplyXp(99, 1, ref lv, ref ex, null, 500f, 0.7f);
            Assert.Equal(lv, data.Level);
            Assert.Equal(ex, data.Exp, 3);
            float ovDefault = SoulProgression.OverflowXp(1000, 423f, 20, 99, 320f, 0.90f);
            Assert.NotEqual(ovDefault, ov, 3);
            var d2 = new SoulSaveData { Level = 1, Exp = 0f, Spirit = 50f };
            WorldMutationResult r2 = WorldMutationRules.Apply(d2, WorldMutationOps.OpAddExp, Map("xpAmount", "100000"), limits);
            Assert.True(r2.Ok, r2.ErrorZh);
            int lv2 = 1;
            float ex2 = 100000f;
            SoulProgression.ApplyXp(99, 0, ref lv2, ref ex2, null, 500f, 0.7f);
            Assert.Equal(lv2, d2.Level);
            Assert.Equal(ex2, d2.Exp, 3);
            var d3 = new SoulSaveData { Level = 1, Exp = 0f, Spirit = 50f };
            Assert.True(WorldMutationRules.Apply(d3, WorldMutationOps.OpAddExp, Map("xpAmount", "100000"), new WorldMutationLimits()).Ok);
            Assert.NotEqual(d3.Exp, d2.Exp, 3);
        }

        // ---------------- B5 返工 A：弱权威运行态保留判据＋快照直测 ----------------

        [Fact]
        public void VariantA_ShouldPreserveRuntimeState_And_SnapshotDeepCopy()
        {
            Assert.False(WorldMutationClientRules.ShouldPreserveRuntimeState(true));
            Assert.True(WorldMutationClientRules.ShouldPreserveRuntimeState(false));
            var live = new Dictionary<int, float> { { 1, 12.5f }, { 3, 4f } };
            WorldMutationRuntimeState snap = WorldMutationClientRules.CaptureRuntimeState(77f, live);
            // 模拟 ApplyLoadResult 在 CfgPersistCooldowns=false 下的 Cooldowns.Clear()/LoadCooldowns 替换
            live.Clear();
            live[9] = 1f;
            Assert.Equal(77f, snap.Spirit);
            Assert.Equal(2, snap.Cooldowns.Count);
            Assert.Equal(12.5f, snap.Cooldowns[1]);
            Assert.Equal(4f, snap.Cooldowns[3]);
            Assert.False(snap.Cooldowns.ContainsKey(9));
            WorldMutationRuntimeState empty = WorldMutationClientRules.CaptureRuntimeState(5f, null);
            Assert.Equal(5f, empty.Spirit);
            Assert.Empty(empty.Cooldowns);
        }
    }
}
