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
            Assert.Equal(3, WorldMutationRateLimit.RateLimitPerWindow);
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
            Assert.Equal(0, t.Expire(104.99f, WorldMutationClientRules.TimeoutSeconds, expired));
            Assert.Equal(1, t.Expire(105f, WorldMutationClientRules.TimeoutSeconds, expired));
            Assert.Equal(1L, expired[0].RequestId);
            Assert.Equal(1, t.Count);
            expired.Clear();
            Assert.Equal(0, t.Expire(50f, 5f, expired));
            Assert.Equal(1, t.Expire(107f, 5f, expired));
            Assert.Equal(2L, expired[0].RequestId);
            Assert.True(expired[0].Weak);
            Assert.Equal(5f, WorldMutationClientRules.TimeoutSeconds);
            Assert.Equal(3, WorldMutationClientRules.MaxConsecutiveFailures);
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
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(1));
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(2));
            Assert.True(WorldMutationClientRules.ReachesChannelReadOnly(3));
            Assert.True(WorldMutationClientRules.ReachesChannelReadOnly(4));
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
