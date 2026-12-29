using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // 世界档案页签（mp-world-store / spec-world-profiles-ui §5.1 A）：Core 纯规则层直测。
    public sealed class WorldProfileAdminRulesTests
    {
        private const string TokenA = "steam:111";
        private const string TokenB = "local:222";

        private static WorldProfileEntry Empty(string pid, string token, bool trusted, string name)
        {
            return WorldProfileDocument.CreateEmptyProfile(
                WorldIdentityRules.ComposeProfileKey(token, pid), token, trusted, pid, name, 1000);
        }

        /// <summary>造一条有成长数据的档（非空档）。</summary>
        private static WorldProfileEntry Grown(string pid, string token, bool trusted, string name)
        {
            WorldProfileEntry e = Empty(pid, token, trusted, name);
            e.Data[SoulSaveCodec.KeyLevel] = "13";
            e.Data[SoulSaveCodec.KeySoulId] = "W01";
            e.Data[SoulSaveCodec.KeyRings] = "1|423|";
            e.Data[SoulSaveCodec.KeyBones] = "head:1000:";
            e.Food[WorldProfileFoodKeys.KeyActiveFoods] = "recipe_a";
            return e;
        }

        private static WorldProfileDocument DocWith(params WorldProfileEntry[] entries)
        {
            var doc = new WorldProfileDocument();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null) doc.Profiles.Add(entries[i]);
            }
            return doc;
        }

        private static WorldBindingsDocument BindingsWith(params WorldBinding[] bindings)
        {
            var doc = new WorldBindingsDocument();
            for (int i = 0; i < bindings.Length; i++) doc.Bindings.Add(bindings[i]);
            return doc;
        }

        // ---------- 1. IsEmptyProfile 正例 ----------

        [Fact]
        public void IsEmptyProfile_CreateEmpty_IsTrue_AndRoundTripStaysTrue()
        {
            WorldProfileEntry e = Empty("100", TokenA, true, "Tester");
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(e));

            // Decode → Encode 往返后仍判空档
            SoulSaveData d = SoulSaveCodec.Decode(e.Data);
            var target = new Dictionary<string, string>(StringComparer.Ordinal);
            SoulSaveCodec.Encode(d, target, false);
            var e2 = new WorldProfileEntry { Key = e.Key, Token = e.Token, Trusted = e.Trusted, PlayerId = e.PlayerId, Data = target };
            foreach (string k in WorldProfileFoodKeys.FixedKeys) e2.Food[k] = "";
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(e2));

            // Data 全空（null）也判空档（键集合为空 ⊆ S1PlayerKeys）
            var bare = new WorldProfileEntry { Key = "k", PlayerId = "1", Data = null, Food = null };
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(bare));
        }

        // ---------- 2. IsEmptyProfile 反例（逐条一例） ----------

        [Fact]
        public void IsEmptyProfile_EveryNonEmptyReason_IsFalse()
        {
            var cases = new List<Action<WorldProfileEntry>>
            {
                e => e.Data[SoulSaveCodec.KeyLevel] = "2",
                e => e.Data[SoulSaveCodec.KeyExp] = "1",
                e => e.Data[SoulSaveCodec.KeySoulId] = "W01",
                e => e.Data[SoulSaveCodec.KeySoulCategory] = "兽",
                e => e.Data[SoulSaveCodec.KeyModelTier] = "1",
                e => e.Data[SoulSaveCodec.KeyMastery] = "1",
                e => e.Data[SoulSaveCodec.KeyRerolls] = "1",
                e => e.Data[SoulSaveCodec.KeyRings] = "1|423|",
                e => e.Data[SoulSaveCodec.KeySkills] = "W01|S01||active|1|1|423||1|",
                e => e.Data[SoulSaveCodec.KeyBones] = "head:1000:",
                e => e.Data[SoulSaveCodec.KeyTune] = "S01:1",
                e => e.Data[SoulSaveCodec.KeyPresOverlay] = "x",
                e => e.Data[SoulSaveCodec.KeyCooldowns] = "S01:1",
                e => e.Data["dd_unknown_key"] = "1",
                e => e.Food[WorldProfileFoodKeys.KeyActiveFoods] = "recipe_a",
                e => e.Food[WorldProfileFoodKeys.KeyElixirCdPrefix + "r"] = "123",
                // [规格同步 · 2026-12-23 成长路线B1] Growth 非空 ⇒ 非空档
                e => e.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a",
                e => e.Data[SoulSaveCodec.KeySchemaVersion] = "2"
            };
            for (int i = 0; i < cases.Count; i++)
            {
                WorldProfileEntry e = Empty("100", TokenA, true, "Tester");
                cases[i](e);
                Assert.False(WorldProfileAdminRules.IsEmptyProfile(e), "反例 #" + i + " 应判非空档");
            }
            Assert.False(WorldProfileAdminRules.IsEmptyProfile(null));
        }

        // ---------- 3. ★Spirit 不参与（关键正向锁，spec §3.5 实核发现） ----------

        [Fact]
        public void IsEmptyProfile_SpiritIsNotGrowth_RegenWrittenSpiritStillEmpty()
        {
            WorldProfileEntry e = Empty("100", TokenA, true, "Tester");
            Assert.Equal("50", e.Data[SoulSaveCodec.KeySpirit]);
            // 模拟新身份进世界回满蓝后再存盘：dd_spirit 已不是 50
            e.Data[SoulSaveCodec.KeySpirit] = "82.5";
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(e), "Spirit 不得参与空档判据");
        }

        // ---------- 4. CanRebind 正例 ----------

        [Fact]
        public void CanRebind_OldGrown_TargetEmpty_IsTrue()
        {
            WorldProfileDocument doc = DocWith(Grown("100", TokenA, true, "Tester"), Empty("200", TokenB, false, "Newbie"));
            string reason;
            Assert.True(WorldProfileAdminRules.CanRebind(doc, "100", "200", out reason));
            Assert.Equal("", reason);
        }

        // ---------- 5. CanRebind 反例 9 条（逐字人话） ----------

        [Fact]
        public void CanRebind_NineNegativeCases_VerbatimReasons()
        {
            string reason;
            // #1 doc null
            Assert.False(WorldProfileAdminRules.CanRebind(null, "100", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindDocNotReadyZh, reason);
            Assert.Equal("世界档案未就绪，无法改绑", reason);
            // #2 from 空
            WorldProfileDocument doc = DocWith(Grown("100", TokenA, true, "Tester"), Empty("200", TokenB, false, "Newbie"));
            Assert.False(WorldProfileAdminRules.CanRebind(doc, "  ", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindNoFromZh, reason);
            // #3 to 空
            Assert.False(WorldProfileAdminRules.CanRebind(doc, "100", "", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindNoToZh, reason);
            // #4 from == to
            Assert.False(WorldProfileAdminRules.CanRebind(doc, "100", "100", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindSameIdentityZh, reason);
            // #5 from 未命中
            Assert.False(WorldProfileAdminRules.CanRebind(doc, "999", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindFromMissingZh, reason);
            // #6 from 多档（同 playerId 两 token）
            WorldProfileDocument dupFrom = DocWith(
                Grown("100", TokenA, true, "Tester"), Grown("100", "steam:999", true, "Tester"), Empty("200", TokenB, false, "Newbie"));
            Assert.False(WorldProfileAdminRules.CanRebind(dupFrom, "100", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindFromMultiZh(2), reason);
            Assert.Equal("该玩家ID 名下有 2 条档案，无法确定要改绑哪一条（请先清理多余档案）", reason);
            // #7 to 未命中
            Assert.False(WorldProfileAdminRules.CanRebind(doc, "100", "888", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindToMissingZh, reason);
            // #8 to 多档
            WorldProfileDocument dupTo = DocWith(
                Grown("100", TokenA, true, "Tester"), Empty("200", TokenB, false, "Newbie"), Empty("200", "local:333", false, "Newbie"));
            Assert.False(WorldProfileAdminRules.CanRebind(dupTo, "100", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindToMultiZh(2), reason);
            Assert.Equal("目标玩家ID 名下有 2 条档案，无法确定改绑到哪一条", reason);
            // #9 目标非空档
            WorldProfileDocument targetGrown = DocWith(Grown("100", TokenA, true, "Tester"), Grown("200", TokenB, false, "Newbie"));
            Assert.False(WorldProfileAdminRules.CanRebind(targetGrown, "100", "200", out reason));
            Assert.Equal(WorldProfileAdminRules.RebindTargetNotEmptyZh, reason);
            Assert.Equal("目标档案已有成长数据（不是空档），不能作为改绑目标 —— 请先清理它的旧数据", reason);
        }

        // ---------- 6. ApplyRebind 正例 ----------

        [Fact]
        public void ApplyRebind_MovesDataAndFood_KeepsTargetIdentity_DeletesOld_RecordsUnbound()
        {
            WorldProfileEntry from = Grown("100", TokenA, true, "Tester");
            from.Data["dd_spirit"] = "82.5";
            from.Food[WorldProfileFoodKeys.KeyMeadWindowEndsAt] = "55";
            // [规格同步 · 2026-12-23 成长路线B1] growth 子对象随档案迁移
            from.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a";
            WorldProfileEntry to = Empty("200", TokenB, false, "Ring01");
            to.CreatedUnix = 777;
            var fromDataSnapshot = new Dictionary<string, string>(from.Data, StringComparer.Ordinal);
            var fromFoodSnapshot = new Dictionary<string, string>(from.Food, StringComparer.Ordinal);
            var fromGrowthSnapshot = new Dictionary<string, string>(from.Growth, StringComparer.Ordinal);
            Dictionary<string, string> originalFromDataRef = from.Data;

            WorldProfileDocument doc = DocWith(from, to);
            WorldBindingsDocument bdoc = BindingsWith(new WorldBinding { PlayerId = "100", Token = TokenA, Trusted = true });

            RebindOutcome o = WorldProfileAdminRules.ApplyRebind(doc, bdoc, "100", "200", 5555);

            Assert.True(o.Ok);
            Assert.Equal("", o.ReasonZh);
            Assert.Equal(from.Key, o.FromKey);
            Assert.Equal(to.Key, o.ToKey);
            Assert.True(o.UnboundRecorded);
            Assert.Equal(fromDataSnapshot.Count, o.MovedDataKeys);
            Assert.Equal(fromFoodSnapshot.Count, o.MovedFoodKeys);
            // [规格同步 · 2026-12-23 成长路线B1] growth 迁移键数
            Assert.Equal(fromGrowthSnapshot.Count, o.MovedGrowthKeys);

            // ① Data/Food 逐键等值
            foreach (KeyValuePair<string, string> kv in fromDataSnapshot) Assert.Equal(kv.Value, to.Data[kv.Key]);
            foreach (KeyValuePair<string, string> kv in fromFoodSnapshot) Assert.Equal(kv.Value, to.Food[kv.Key]);
            // [规格同步 · 2026-12-23 成长路线B1] growth 逐键等值
            foreach (KeyValuePair<string, string> kv in fromGrowthSnapshot) Assert.Equal(kv.Value, to.Growth[kv.Key]);
            Assert.Equal(fromDataSnapshot.Count, to.Data.Count);
            Assert.Equal(fromFoodSnapshot.Count, to.Food.Count);
            // ② 不是同一个字典引用
            Assert.NotSame(originalFromDataRef, to.Data);
            // ③ 目标身份字段一字不动
            Assert.Equal(WorldIdentityRules.ComposeProfileKey(TokenB, "200"), to.Key);
            Assert.Equal(TokenB, to.Token);
            Assert.False(to.Trusted);
            Assert.Equal("200", to.PlayerId);
            Assert.Equal("Ring01", to.DisplayName);
            Assert.Equal(777, to.CreatedUnix);
            // ④ UpdatedUnix = now
            Assert.Equal(5555, to.UpdatedUnix);
            // ⑤ 旧档已删、列表长度 −1
            Assert.Null(doc.Find(WorldIdentityRules.ComposeProfileKey(TokenA, "100")));
            Assert.Single(doc.Profiles);
            // ⑥ 旧绑定已移除 + unbound 留痕
            Assert.Null(bdoc.Find("100"));
            WorldUnboundRecord last = bdoc.Unbound[bdoc.Unbound.Count - 1];
            Assert.Equal("100", last.PlayerId);
            Assert.Equal(WorldIdentityRules.UnboundReasonRebind, last.Reason);
            Assert.Equal("world_rebind", last.Reason);
            Assert.Equal(5555, last.Unix);
        }

        // ---------- 7. ApplyRebind 反例（零副作用） ----------

        [Fact]
        public void ApplyRebind_TargetNonEmpty_ZeroSideEffects_And_NoBinding_NoUnboundRecord()
        {
            WorldProfileDocument doc = DocWith(Grown("100", TokenA, true, "Tester"), Grown("200", TokenB, false, "Other"));
            WorldBindingsDocument bdoc = BindingsWith(new WorldBinding { PlayerId = "100", Token = TokenA, Trusted = true });
            string beforeDoc = WorldProfileDocumentCodec.Serialize(doc);
            string beforeBind = WorldProfileDocumentCodec.SerializeBindings(bdoc);

            RebindOutcome bad = WorldProfileAdminRules.ApplyRebind(doc, bdoc, "100", "200", 9999);
            Assert.False(bad.Ok);
            Assert.Equal(WorldProfileAdminRules.RebindTargetNotEmptyZh, bad.ReasonZh);
            Assert.Equal(beforeDoc, WorldProfileDocumentCodec.Serialize(doc));
            Assert.Equal(beforeBind, WorldProfileDocumentCodec.SerializeBindings(bdoc));

            // from 无绑定 ⇒ Ok=true / UnboundRecorded=false / Unbound 不增
            WorldProfileDocument doc2 = DocWith(Grown("100", TokenA, true, "Tester"), Empty("200", TokenB, false, "Newbie"));
            var bdoc2 = new WorldBindingsDocument();
            RebindOutcome ok = WorldProfileAdminRules.ApplyRebind(doc2, bdoc2, "100", "200", 9999);
            Assert.True(ok.Ok);
            Assert.False(ok.UnboundRecorded);
            Assert.Empty(bdoc2.Unbound);
            // bdoc == null 也允许（只搬档）
            WorldProfileDocument doc3 = DocWith(Grown("100", TokenA, true, "Tester"), Empty("200", TokenB, false, "Newbie"));
            RebindOutcome ok3 = WorldProfileAdminRules.ApplyRebind(doc3, null, "100", "200", 9999);
            Assert.True(ok3.Ok);
            Assert.False(ok3.UnboundRecorded);
        }

        // ---------- 8. 改绑后语义等价 ----------

        [Fact]
        public void ApplyRebind_DecodedGrowthEquivalentToOldProfile()
        {
            WorldProfileEntry from = Grown("100", TokenA, true, "Tester");
            from.Data[SoulSaveCodec.KeySkills] = "W01|S01||active|1|1|423||1|";
            SoulSaveData beforeData = SoulSaveCodec.Decode(from.Data);
            WorldProfileDocument doc = DocWith(from, Empty("200", TokenB, false, "Newbie"));

            RebindOutcome o = WorldProfileAdminRules.ApplyRebind(doc, null, "100", "200", 4321);
            Assert.True(o.Ok);

            WorldProfileEntry to = doc.Profiles[0];
            SoulSaveData afterData = SoulSaveCodec.Decode(to.Data);
            Assert.Equal(beforeData.Level, afterData.Level);
            Assert.Equal(beforeData.RingsAbsorbed, afterData.RingsAbsorbed);
            Assert.Equal(beforeData.RingYearsCsv, afterData.RingYearsCsv);
            Assert.Equal(beforeData.Skills.Count, afterData.Skills.Count);
            Assert.Equal(beforeData.Bones.Count, afterData.Bones.Count);
            Assert.Equal(beforeData.SoulId, afterData.SoulId);
        }

        // ---------- 9a. EvaluateRebindTarget 三态 ----------

        [Fact]
        public void EvaluateRebindTarget_Selectable_NonEmpty_SamePlayerId()
        {
            WorldProfileEntry from = Grown("100", TokenA, true, "Tester");
            Assert.Equal(RebindTargetState.Selectable, WorldProfileAdminRules.EvaluateRebindTarget(from, Empty("200", TokenB, false, "Newbie")));
            Assert.Equal(RebindTargetState.NonEmpty, WorldProfileAdminRules.EvaluateRebindTarget(from, Grown("200", TokenB, false, "Other")));
            Assert.Equal(RebindTargetState.SamePlayerId, WorldProfileAdminRules.EvaluateRebindTarget(from, Empty("100", "steam:999", true, "Dup")));
            Assert.Equal(RebindTargetState.SamePlayerId, WorldProfileAdminRules.EvaluateRebindTarget(from, from));
            Assert.Equal(RebindTargetState.NonEmpty, WorldProfileAdminRules.EvaluateRebindTarget(from, null));
        }

        // ---------- 9b. FormatLastSeenZh ----------

        [Fact]
        public void FormatLastSeenZh_TodayYesterdaySameYearCrossYearFutureUnknown()
        {
            long now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            Assert.Equal("今天 09:00", WorldProfileAdminRules.FormatLastSeenZh(now - 3600, now, 0));
            Assert.Equal("昨天 10:00", WorldProfileAdminRules.FormatLastSeenZh(now - 86400, now, 0));
            Assert.Equal("03-05 08:07", WorldProfileAdminRules.FormatLastSeenZh(
                new DateTimeOffset(2026, 3, 5, 8, 7, 0, TimeSpan.Zero).ToUnixTimeSeconds(), now, 0));
            Assert.Equal("2025-12-31 23:59", WorldProfileAdminRules.FormatLastSeenZh(
                new DateTimeOffset(2025, 12, 31, 23, 59, 0, TimeSpan.Zero).ToUnixTimeSeconds(), now, 0));
            // 未来（now 之后）⇒ 仍算「今天」
            Assert.Equal("今天 12:00", WorldProfileAdminRules.FormatLastSeenZh(now + 7200, now, 0));
            Assert.Equal("未知", WorldProfileAdminRules.FormatLastSeenZh(0, now, 0));
            Assert.Equal("未知", WorldProfileAdminRules.FormatLastSeenZh(-5, now, 0));
            // 时区偏移生效：UTC 20:00 = 北京次日 04:00
            long last = new DateTimeOffset(2026, 12, 19, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            Assert.Equal("今天 04:00", WorldProfileAdminRules.FormatLastSeenZh(last, now, 480));
        }

        // ---------- 9c. BuildRows 投影与 DuplicatePlayerId ----------

        [Fact]
        public void BuildRows_FieldProjection_And_DuplicatePlayerId()
        {
            WorldProfileEntry a = Grown("100", TokenA, true, "Tester");
            a.UpdatedUnix = 0;
            WorldProfileEntry b = Empty("200", TokenB, false, "Ring01");
            WorldProfileDocument doc = new WorldProfileDocument();
            doc.Profiles.Add(a);
            doc.Profiles.Add(null);
            doc.Profiles.Add(b);
            WorldBindingsDocument bdoc = BindingsWith(new WorldBinding { PlayerId = "100", Token = TokenA, Trusted = true });
            bdoc.Bindings[0].Conflicts.Add(new WorldBindingConflict { Unix = 1 });
            bdoc.Bindings[0].Conflicts.Add(new WorldBindingConflict { Unix = 2 });

            List<WorldProfileRow> rows = WorldProfileAdminRules.BuildRows(doc, bdoc, 1766200000L, 0);
            Assert.Equal(2, rows.Count);
            WorldProfileRow r0 = rows[0];
            Assert.Equal(1, r0.Ordinal);
            Assert.Equal("Tester", r0.DisplayName);
            Assert.Equal("100", r0.PlayerId);
            Assert.True(r0.Trusted);
            Assert.Equal("Steam 已验证", r0.TrustedLabelZh);
            Assert.Equal(13, r0.Level);
            Assert.Equal(1, r0.RingsAbsorbed);
            Assert.Equal("423", r0.RingYears);
            Assert.Equal(2, r0.Conflicts);
            Assert.Equal("冲突 2", r0.ConflictBadgeZh);
            Assert.True(r0.HasBinding);
            Assert.Equal("已绑定", r0.BindingLabelZh);
            Assert.Equal("魂环：1 环 ｜ 环年份 423 ｜ 魂骨年份 head:1000", r0.RingsLineZh);
            Assert.Equal("未知", r0.LastSeenTextZh);
            Assert.False(r0.DuplicatePlayerId);

            WorldProfileRow r1 = rows[1];
            Assert.Equal(2, r1.Ordinal);
            Assert.False(r1.Trusted);
            Assert.Equal("无归属证明", r1.TrustedLabelZh);
            Assert.Equal("未绑定", r1.BindingLabelZh);
            Assert.Equal("", r1.ConflictBadgeZh);
            Assert.Equal("魂环：0 环 ｜ 环年份 - ｜ 魂骨年份 -", r1.RingsLineZh);

            // DuplicatePlayerId：同一 PlayerId 两条档
            WorldProfileDocument dup = DocWith(Grown("100", TokenA, true, "Tester"), Grown("100", "steam:999", true, "Tester"));
            List<WorldProfileRow> dupRows = WorldProfileAdminRules.BuildRows(dup, null, 0, 0);
            Assert.Equal(2, dupRows.Count);
            Assert.True(dupRows[0].DuplicatePlayerId);
            Assert.True(dupRows[1].DuplicatePlayerId);
            // null 文档安全
            Assert.Empty(WorldProfileAdminRules.BuildRows(null, null, 0, 0));
        }

        // ---------- 9d. BuildRebindTargets ----------

        [Fact]
        public void BuildRebindTargets_ListsOthersInOrder_WithStatesAndTitles()
        {
            WorldProfileDocument doc = DocWith(
                Grown("100", TokenA, true, "Tester"),
                Empty("200", TokenB, false, "Ring01"),
                Grown("300", "local:333", false, "Other"),
                Empty("100", "steam:999", true, "Dup"));
            List<RebindTargetRow> rows = WorldProfileAdminRules.BuildRebindTargets(doc, "100");
            Assert.Equal(3, rows.Count);
            // 源档自己（第一条）不列
            Assert.Equal("200", rows[0].PlayerId);
            Assert.Equal(RebindTargetState.Selectable, rows[0].State);
            Assert.Equal("Ring01 · 玩家ID 200 · 无归属证明 · Lv.1（空档 · 可选）", rows[0].Title);
            Assert.Equal("300", rows[1].PlayerId);
            Assert.Equal(RebindTargetState.NonEmpty, rows[1].State);
            Assert.Equal("Other · 玩家ID 300 · 无归属证明 · Lv.13（已有成长数据 · 不可选）", rows[1].Title);
            // 同 PlayerId 的另一条档 ⇒ 置灰不列？列但 SamePlayerId
            Assert.Equal("100", rows[2].PlayerId);
            Assert.Equal(RebindTargetState.SamePlayerId, rows[2].State);
            Assert.Equal("Dup · 玩家ID 100 · Steam 已验证 · Lv.1（与旧档同一玩家 ID · 不可选）", rows[2].Title);
            // 源档找不到 ⇒ 空表
            Assert.Empty(WorldProfileAdminRules.BuildRebindTargets(doc, "999"));
            Assert.Empty(WorldProfileAdminRules.BuildRebindTargets(null, "100"));
        }

        // ---------- 10. 文案与审计字面锁 ----------

        [Fact]
        public void Literals_AuditOps_ConfirmTexts_AndConstantsPinned()
        {
            Assert.Equal("world_rebind", WorldIdentityRules.AuditOpRebind);
            Assert.Equal("world_rebind", WorldIdentityRules.UnboundReasonRebind);
            Assert.Equal("panel_unbind", WorldProfileAdminRules.PanelUnbindReason);

            Assert.Equal("将把 Tester（100000001）的全部成长数据改绑给 Ring01（100000002）。旧档删除、绑定一并改。不可撤销。",
                WorldProfileAdminRules.ConfirmRebindBodyZh("Tester", "100000001", "Ring01", "100000002"));
            Assert.Equal("确认改绑/继承？", WorldProfileAdminRules.ConfirmRebindTitleZh);
            Assert.Equal("确认清除档案？", WorldProfileAdminRules.ConfirmClearProfileTitleZh);
            Assert.Equal("将删除 Tester（100000001）在本世界的全部成长数据，不可撤销。",
                WorldProfileAdminRules.ConfirmClearProfileBodyZh("Tester", "100000001"));
            Assert.Equal("确认清除该账号全部档案？", WorldProfileAdminRules.ConfirmClearAccountTitleZh);
            Assert.Equal("将删除账号 ****565169 名下的全部 2 条世界档案及其绑定，不可撤销。",
                WorldProfileAdminRules.ConfirmClearAccountBodyZh("****565169", 2));

            Assert.Contains(WorldIdentityRules.UntrustedProfileLabelZh, WorldProfileAdminRules.UntrustedNoteZh);
            Assert.Equal("该玩家档案无平台归属证明（可改绑给新身份）", WorldProfileAdminRules.UntrustedNoteZh);

            Assert.Equal("世界档案（来自本世界存档，含离线玩家） n=3", WorldProfileAdminRules.HeaderLineZh(3));
            Assert.Contains("原版角色文件", WorldProfileAdminRules.ScopeNoteZh);
            Assert.Contains("不受影响", WorldProfileAdminRules.ScopeNoteZh);
            Assert.Contains("成长数据", WorldProfileAdminRules.ScopeNoteZh);
            Assert.Contains("清除该账号全部", WorldProfileAdminRules.FooterNoteZh);
            Assert.Contains("解绑只解除身份绑定、档案保留", WorldProfileAdminRules.FooterNoteZh);
            Assert.Equal("魂环：2 环 ｜ 环年份 423,1200 ｜ 魂骨年份 -", WorldProfileAdminRules.RingsLineZh(2, "423,1200", ""));
            Assert.Equal("魂环：0 环 ｜ 环年份 - ｜ 魂骨年份 head:1000", WorldProfileAdminRules.RingsLineZh(0, "", "head:1000"));
            Assert.Equal("玩家ID 100000001", WorldProfileAdminRules.PlayerIdTextZh("100000001"));
            Assert.Equal("Lv.13", WorldProfileAdminRules.LvTextZh(13));
            Assert.Equal("旧档： Tester · 玩家ID 100000001 · 无归属证明 · Lv.13",
                WorldProfileAdminRules.RebindOldLineZh("Tester", "100000001", "无归属证明", "Lv.13"));
            Assert.Equal("已解绑 100 的归属（档案保留）", WorldProfileAdminRules.UnbindDoneZh("100"));
            Assert.Equal("该玩家 ID 当前未绑定（无需解绑）", WorldProfileAdminRules.UnbindNotBoundZh);
            Assert.Equal("未找到匹配的世界档案或绑定（未删除任何内容）", WorldProfileAdminRules.NothingClearedZh);
            Assert.Equal("已清除档案（100）：removedProfiles=1, removedBindings=1", WorldProfileAdminRules.ClearResultZh("100", 1, 1));
            Assert.Equal("已清除账号 ****111 名下的 2 条世界档案", WorldProfileAdminRules.ClearAccountResultZh("****111", 2));
            Assert.Equal("已将 Tester（100）的成长数据改绑给 Ring01（200）",
                WorldProfileAdminRules.RebindDoneZh("Tester", "100", "Ring01", "200"));
            Assert.Equal("保存失败：世界档案不可写", WorldProfileAdminRules.SaveFailedZh);
            Assert.Equal("世界档案当前不可写（只读保护或未就绪）", WorldProfileAdminRules.NotWritableZh);
            Assert.Equal("可写", WorldProfileAdminRules.WritableLabelZh);
            Assert.Equal("只读", WorldProfileAdminRules.ReadOnlyLabelZh);
            Assert.Equal("未就绪", WorldProfileAdminRules.NotReadyLabelZh);
            Assert.Equal("解绑", WorldProfileAdminRules.UnbindBtnZh);
            Assert.Equal("清除档案", WorldProfileAdminRules.ClearProfileBtnZh);
            Assert.Equal("改绑/继承", WorldProfileAdminRules.RebindBtnZh);
            Assert.Equal("清除该账号全部", WorldProfileAdminRules.ClearAccountBtnZh);
            Assert.Equal("刷新", WorldProfileAdminRules.RefreshLabelZh);
            Assert.Equal("取消", WorldProfileAdminRules.CancelLabelZh);
            Assert.Equal("确认改绑", WorldProfileAdminRules.RebindConfirmBtnZh);
            Assert.Equal("本世界暂无玩家档案", WorldProfileAdminRules.EmptyListZh);
            Assert.Equal("冲突 4", WorldProfileAdminRules.ConflictBadgeZh(4));
            Assert.Contains("只列空档", WorldProfileAdminRules.RebindPickHintZh);
            Assert.Contains("请先在上方选择一个空档目标", WorldProfileAdminRules.RebindWarnPickZh);
            Assert.Contains("空档 · 可选", WorldProfileAdminRules.RebindTargetSuffixSelectableZh);
            Assert.Contains("已有成长数据 · 不可选", WorldProfileAdminRules.RebindTargetSuffixNonEmptyZh);
            Assert.Contains("与旧档同一玩家 ID · 不可选", WorldProfileAdminRules.RebindTargetSuffixSamePlayerZh);
            Assert.Contains("同玩家 ID 有多条档案", WorldProfileAdminRules.DupPlayerIdNoticeZh);
        }

        // ---------- 11. 负锁：Core 规则文件零异常拦截/零任务异步/零引擎引用 ----------

        [Fact]
        public void NegativeLock_CoreRulesFile_ZeroCatch_NoTaskThreadAsync_NoUnityEngine()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "WorldProfileAdminRules.cs"));
            Assert.Empty(Regex.Matches(code, @"\bcatch\b"));
            Assert.DoesNotContain("Task.Run", code);
            Assert.DoesNotContain("Thread", code);
            Assert.DoesNotContain("async", code);
            Assert.DoesNotContain("System.Threading", code);
            Assert.DoesNotContain("UnityEngine", code);
            Assert.DoesNotContain("BepInEx", code);
            // 不新增静态可变缓存（避免并行竞态）：无 static 可变字段声明（常量/方法除外）
            Assert.DoesNotContain("static readonly Dictionary", code);
            Assert.DoesNotContain("static readonly List", code);
            Assert.DoesNotContain("static Dictionary", code);
            Assert.Empty(Regex.Matches(code, @"static\s+(?:readonly\s+)?[A-Za-z_][A-Za-z0-9_<>,\[\]]*\s+[A-Za-z_][A-Za-z0-9_]*\s*="));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
