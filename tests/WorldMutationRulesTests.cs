using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §4.2 / §4.3 / §4.5）：权威写纯规则 —— 域校验 + 纯函数应用 + 错误码/人话。
    public sealed class WorldMutationRulesTests
    {
        private static Dictionary<string, string> P(params string[] kv)
        {
            var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static WorldMutationLimits Limits(int maxSlots = 9)
        {
            var l = new WorldMutationLimits { MaxSlots = maxSlots };
            return l;
        }

        private static WorldMutationResult Apply(SoulSaveData data, int op, Dictionary<string, string> p, WorldMutationLimits limits = null)
        {
            return WorldMutationRules.Apply(data, op, p, limits ?? Limits());
        }

        [Fact]
        public void ErrorZh_EveryDeclaredCode_IsNonEmptyExceptNone()
        {
            Assert.Equal("", WorldMutationErrorZh.Of(WorldMutationErrorCode.None));
            foreach (WorldMutationErrorCode code in System.Enum.GetValues(typeof(WorldMutationErrorCode)))
            {
                if (code == WorldMutationErrorCode.None) continue;
                Assert.False(string.IsNullOrEmpty(WorldMutationErrorZh.Of(code)), "缺人话：" + code);
            }
            Assert.False(string.IsNullOrEmpty(WorldMutationErrorZh.Of((WorldMutationErrorCode)999)));
        }

        [Fact]
        public void OpsTable_KnownAndAllowed_DisjointFromUnknown()
        {
            Assert.False(WorldMutationOps.IsKnownOp(WorldMutationOps.OpUnknown));
            Assert.False(WorldMutationOps.IsKnownOp(999));
            // B9 controlled extension (B6 O2 / O9): 15 -> 20, exact count + uniqueness locked.
            // [规格同步 · 2026-12-23 成长路线B2] 20 -> 22：新增 OpSetGrowthRoute(21) / OpSetGrowthPreset(22)（spec §2.4）。
            Assert.Equal(22, WorldMutationOps.AllKnownOps.Count);
            Assert.Equal(22, WorldMutationOps.ServerAllowed.Count);
            var seenOps = new HashSet<int>();
            for (int i = 0; i < WorldMutationOps.AllKnownOps.Count; i++)
            {
                int op = WorldMutationOps.AllKnownOps[i];
                Assert.True(seenOps.Add(op), "op code unique: " + op);
                Assert.True(WorldMutationOps.IsKnownOp(op));
                Assert.True(WorldMutationOps.IsServerAllowed(op));
                Assert.True(op >= 1 && op <= 22, "op code in 1..22: " + op);
            }
            Assert.Equal(16, WorldMutationOps.OpSetActiveFoods);
            Assert.Equal(17, WorldMutationOps.OpSetFoodCooldowns);
            Assert.Equal(18, WorldMutationOps.OpSetMastery);
            Assert.Equal(19, WorldMutationOps.OpSetPresentationOverlay);
            Assert.Equal(20, WorldMutationOps.OpRemoveRing);
            Assert.Equal(21, WorldMutationOps.OpSetGrowthRoute);
            Assert.Equal(22, WorldMutationOps.OpSetGrowthPreset);
            Assert.Contains(WorldMutationOps.OpSetActiveFoods, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetFoodCooldowns, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetMastery, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetPresentationOverlay, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpRemoveRing, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetGrowthRoute, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetGrowthPreset, WorldMutationOps.AllKnownOps);
            Assert.True(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSwitchSoul));
            Assert.True(WorldMutationOps.IsIrreversible(WorldMutationOps.OpReroll));
            Assert.True(WorldMutationOps.IsIrreversible(WorldMutationOps.OpClearSkillsAll));
            Assert.True(WorldMutationOps.IsIrreversible(WorldMutationOps.OpRemoveRing));
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpAddExp));
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSetActiveFoods));
            // 成长路线 op 21/22：可反复覆盖，非不可逆（不要求 confirmed）。
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSetGrowthRoute));
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSetGrowthPreset));
        }

        [Fact]
        public void Apply_NullData_IsServerInternal()
        {
            WorldMutationResult r = Apply(null, WorldMutationOps.OpAddExp, P("xpAmount", "10"));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ServerInternal, r.ErrorCode);
            Assert.False(string.IsNullOrEmpty(r.ErrorZh));
        }

        [Fact]
        public void Apply_UnknownOp_And_NotAllowed()
        {
            WorldMutationResult r = Apply(new SoulSaveData(), 999, null);
            Assert.Equal(WorldMutationErrorCode.UnknownOp, r.ErrorCode);
            Assert.Equal(WorldMutationErrorCode.UnknownOp, Apply(new SoulSaveData(), WorldMutationOps.OpUnknown, null).ErrorCode);
        }

        // ---------------- AbsorbRing ----------------

        private static SoulSaveData ReadyForRing(int level = 10)
        {
            return new SoulSaveData { Level = level, Exp = 0f, Spirit = 50f, SoulId = "W01", SoulCategory = "weapon" };
        }

        [Fact]
        public void AbsorbRing_Success_AddsRingAtNextSlot_AndGrantsOverflowXp()
        {
            SoulSaveData d = ReadyForRing();
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400", "affixCsv", "stout,fury"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Single(d.Rings);
            Assert.Equal(1, d.Rings[0].Slot);
            Assert.Equal(400, d.Rings[0].Year);
            Assert.Equal(new List<string> { "stout", "fury" }, d.Rings[0].AffixIds);
            Assert.True(d.Exp > 0f, "吸环应结算溢出经验");
        }

        [Theory]
        [InlineData("99")]
        [InlineData("1000000")]
        [InlineData("0")]
        [InlineData("-100")]
        [InlineData("abc")]
        [InlineData("")]
        public void AbsorbRing_YearOutOfDomain_Rejected(string year)
        {
            SoulSaveData d = ReadyForRing();
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", year));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Empty(d.Rings);
        }

        [Fact]
        public void AbsorbRing_BoundaryYears_Accepted()
        {
            SoulSaveData low = ReadyForRing();
            Assert.True(Apply(low, WorldMutationOps.OpAbsorbRing, P("year", "100")).Ok);
            SoulSaveData high = ReadyForRing();
            Assert.True(Apply(high, WorldMutationOps.OpAbsorbRing, P("year", "999999")).Ok);
        }

        [Fact]
        public void AbsorbRing_MissingYear_Rejected()
        {
            WorldMutationResult r = Apply(ReadyForRing(), WorldMutationOps.OpAbsorbRing, P());
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
        }

        [Fact]
        public void AbsorbRing_LevelGate_RejectsAndLeavesDataUnchanged()
        {
            SoulSaveData d = ReadyForRing(level: 9);
            float exp = d.Exp;
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400"));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Empty(d.Rings);
            Assert.Equal(exp, d.Exp);
            Assert.Equal(9, d.Level);
        }

        [Fact]
        public void AbsorbRing_SlotFull_Rejected()
        {
            SoulSaveData d = ReadyForRing();
            for (int i = 1; i <= 9; i++) d.Rings.Add(new AbsorbedRingRecord { Slot = i, Year = 100 });
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400"));
            Assert.False(r.Ok);
            Assert.Equal(9, d.Rings.Count);
        }

        [Fact]
        public void AbsorbRing_ExplicitSlot_FreeAccepted_OccupiedOrOutOfRangeRejected()
        {
            SoulSaveData d = ReadyForRing();
            Assert.True(Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400", "slot", "3")).Ok);
            Assert.Equal(3, d.Rings[0].Slot);

            WorldMutationResult dup = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400", "slot", "3"));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, dup.ErrorCode);
            Assert.Single(d.Rings);

            WorldMutationResult bad = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "400", "slot", "10"));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, bad.ErrorCode);
        }

        [Fact]
        public void AbsorbRing_RespectsMaxSlotsLimit()
        {
            SoulSaveData d = ReadyForRing(level: 90);
            WorldMutationLimits lim = Limits(maxSlots: 2);
            Assert.True(Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "100"), lim).Ok);
            d.Level = 20;
            Assert.True(Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "100"), lim).Ok);
            d.Level = 30;
            WorldMutationResult third = Apply(d, WorldMutationOps.OpAbsorbRing, P("year", "100"), lim);
            Assert.False(third.Ok);
            Assert.Equal(2, d.Rings.Count);
        }

        // ---------------- GrantSkill ----------------

        private static Dictionary<string, string> SkillParams(string id = "W01_A01", string slot = "1", string type = "active")
        {
            return P("skillId", id, "wuhunId", "W01", "type", type, "slot", slot, "name", "烈焰斩", "ringYear", "1000");
        }

        [Fact]
        public void GrantSkill_Success_AddsRecordWithAllFields()
        {
            var d = new SoulSaveData();
            WorldMutationResult r = Apply(d, WorldMutationOps.OpGrantSkill, SkillParams());
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Single(d.Skills);
            SkillRefRecord rec = d.Skills[0];
            Assert.Equal("W01_A01", rec.SkillId);
            Assert.Equal("W01", rec.WuhunId);
            Assert.Equal("active", rec.Type);
            Assert.Equal(1, rec.Slot);
            Assert.Equal(1, rec.Order);
            Assert.Equal(1000, rec.RingYear);
            Assert.Equal(1, rec.AffixCount);
            Assert.Equal("烈焰斩", rec.Name);
        }

        [Fact]
        public void GrantSkill_RejectsDuplicateId_OrOccupiedSlot_OrMissingFields()
        {
            var d = new SoulSaveData();
            Assert.True(Apply(d, WorldMutationOps.OpGrantSkill, SkillParams()).Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpGrantSkill, SkillParams(slot: "2")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpGrantSkill, SkillParams(id: "W01_A02", slot: "1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpGrantSkill, P("skillId", "", "wuhunId", "W01", "type", "active", "slot", "3")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpGrantSkill, P("skillId", "W01_A03", "wuhunId", "W01", "type", "bogus", "slot", "3")).ErrorCode);
            Assert.Single(d.Skills);
            Assert.Equal(1, d.Skills[0].Slot);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("10")]
        [InlineData("-1")]
        public void GrantSkill_SlotOutOfRange_Rejected(string slot)
        {
            WorldMutationResult r = Apply(new SoulSaveData(), WorldMutationOps.OpGrantSkill, SkillParams(slot: slot));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
        }

        [Fact]
        public void GrantSkill_TrueBodyTypeAllowed_AndSlotsFullRejected()
        {
            var d = new SoulSaveData();
            var p = P("skillId", "truebody", "wuhunId", "W01", "type", "truebody", "slot", "7");
            Assert.True(Apply(d, WorldMutationOps.OpGrantSkill, p).Ok);
            WorldMutationLimits lim = Limits(maxSlots: 1);
            WorldMutationResult r = Apply(new SoulSaveData(), WorldMutationOps.OpGrantSkill, SkillParams(slot: "1"), lim);
            Assert.True(r.Ok);
            WorldMutationResult second = Apply(r.Ok ? new SoulSaveData { Skills = new List<SkillRefRecord> { new SkillRefRecord { SkillId = "a", Slot = 1 } } } : d,
                WorldMutationOps.OpGrantSkill, SkillParams(), lim);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, second.ErrorCode);
        }

        // ---------------- 魂骨 ----------------

        [Fact]
        public void Bone_AddAndRemove_RoundTrip_AndReplacementRules()
        {
            var d = new SoulSaveData();
            Assert.True(Apply(d, WorldMutationOps.OpAddBone, P("slot", "head", "year", "500", "affix", "a=1")).Ok);
            Assert.Single(d.Bones);
            Assert.Equal("head", d.Bones[0].Slot);
            Assert.Equal(500, d.Bones[0].Year);
            // 同年或更低 ⇒ 拒绝（不替换更强的）
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpAddBone, P("slot", "head", "year", "500")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpAddBone, P("slot", "head", "year", "400")).ErrorCode);
            // 更高年份 ⇒ 替换
            Assert.True(Apply(d, WorldMutationOps.OpAddBone, P("slot", "head", "year", "600")).Ok);
            Assert.Single(d.Bones);
            Assert.Equal(600, d.Bones[0].Year);
            // 删除
            Assert.True(Apply(d, WorldMutationOps.OpRemoveBone, P("slot", "head")).Ok);
            Assert.Empty(d.Bones);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpRemoveBone, P("slot", "head")).ErrorCode);
        }

        [Theory]
        [InlineData("nope")]
        [InlineData("")]
        [InlineData("HEAD")]
        public void Bone_InvalidSlot_Rejected(string slot)
        {
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(new SoulSaveData(), WorldMutationOps.OpAddBone, P("slot", slot, "year", "500")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(new SoulSaveData(), WorldMutationOps.OpRemoveBone, P("slot", slot)).ErrorCode);
        }

        // ---------------- AddExp / SetSpirit / ClearCooldowns ----------------

        [Fact]
        public void AddExp_LevelUps_WithinLevelCap()
        {
            var d = new SoulSaveData { Level = 1, Exp = 0f };
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAddExp, P("xpAmount", "100000"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.True(d.Level > 1);
            Assert.True(d.Level <= SoulProgression.LevelCap(d.RingsAbsorbed, 99));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("10000001")]
        [InlineData("abc")]
        [InlineData("")]
        public void AddExp_OutOfDomain_Rejected(string amount)
        {
            var d = new SoulSaveData { Level = 1, Exp = 0f };
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAddExp, P("xpAmount", amount));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Equal(1, d.Level);
            Assert.Equal(0f, d.Exp);
        }

        [Fact]
        public void AddExp_Boundaries_Accepted()
        {
            var d1 = new SoulSaveData { Level = 1 };
            Assert.True(Apply(d1, WorldMutationOps.OpAddExp, P("xpAmount", "1")).Ok);
            var d2 = new SoulSaveData { Level = 1 };
            Assert.True(Apply(d2, WorldMutationOps.OpAddExp, P("xpAmount", "10000000")).Ok);
        }

        [Fact]
        public void SetSpirit_ClampsToRange_AndRejectsNonFinite()
        {
            var d = new SoulSaveData { Spirit = 50f };
            Assert.True(Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "-5")).Ok);
            Assert.Equal(0f, d.Spirit);
            Assert.True(Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "77.5")).Ok);
            Assert.Equal(77.5f, d.Spirit);

            var lim = new WorldMutationLimits { MaxSpirit = 100f };
            Assert.True(Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "999"), lim).Ok);
            Assert.Equal(100f, d.Spirit);

            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "NaN")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "Infinity")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpSetSpirit, P("spirit", "abc")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpSetSpirit, P()).ErrorCode);
            Assert.Equal(100f, d.Spirit);
        }

        [Fact]
        public void ClearCooldowns_ClearsText()
        {
            var d = new SoulSaveData { CooldownsText = "W01_A01:3.5" };
            Assert.True(Apply(d, WorldMutationOps.OpClearCooldowns, null).Ok);
            Assert.Equal("", d.CooldownsText);
        }

        // ---------------- Awaken / Reroll / SwitchSoul ----------------

        private static SoulSaveData Grown(int level = 90)
        {
            var d = new SoulSaveData
            {
                Level = level, Exp = 12f, Spirit = 50f, Mastery = 80f, RerollCount = 2,
                SoulId = "W01", SoulCategory = "weapon", ModelTier = 1,
                CooldownsText = "W01_A01:5", TuneText = "W01_A01:5:2"
            };
            d.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 1000 });
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A01", WuhunId = "W01", Type = "active", Slot = 1, Order = 1, RingYear = 1000 });
            return d;
        }

        [Fact]
        public void Awaken_ClearsSkillsAndTune_SetsSoulAndResetsMastery()
        {
            SoulSaveData d = Grown();
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAwaken, P("soulId", "B01", "soulCategory", "beast", "modelTier", "2"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("B01", d.SoulId);
            Assert.Equal("beast", d.SoulCategory);
            Assert.Equal(2, d.ModelTier);
            Assert.Equal(0f, d.Mastery);
            Assert.Empty(d.Skills);
            Assert.Equal("", d.TuneText);
            Assert.Single(d.Rings);
            Assert.Equal(2, d.RerollCount);
        }

        [Theory]
        [InlineData("B01", "weapon")]
        [InlineData("W99", "weapon")]
        [InlineData("", "weapon")]
        [InlineData("W01", "")]
        public void Awaken_InvalidSoulOrCategory_RejectedAndUnchanged(string soulId, string category)
        {
            SoulSaveData d = Grown();
            WorldMutationResult r = Apply(d, WorldMutationOps.OpAwaken, P("soulId", soulId, "soulCategory", category));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Equal("W01", d.SoulId);
            Assert.Single(d.Skills);
        }

        [Fact]
        public void Reroll_FullClearReroll_ResetsEverything_HalvesMastery_IncrementsRerolls_ClampsLevel()
        {
            SoulSaveData d = Grown(level: 90);
            WorldMutationResult r = Apply(d, WorldMutationOps.OpReroll, P("soulId", "B01", "soulCategory", "beast"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("B01", d.SoulId);
            Assert.Equal("beast", d.SoulCategory);
            Assert.Empty(d.Skills);
            Assert.Empty(d.Rings);
            Assert.Equal("", d.CooldownsText);
            Assert.Equal("", d.TuneText);
            Assert.Equal(40f, d.Mastery);
            Assert.Equal(3, d.RerollCount);
            Assert.Equal(10, d.Level);
            Assert.Equal(0f, d.Exp);
        }

        [Fact]
        public void SwitchSoul_FullClear_KeepsMasteryAndRerolls_ClampsLevel()
        {
            SoulSaveData d = Grown(level: 90);
            WorldMutationResult r = Apply(d, WorldMutationOps.OpSwitchSoul, P("soulId", "B01", "soulCategory", "beast"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Empty(d.Skills);
            Assert.Empty(d.Rings);
            Assert.Equal("", d.CooldownsText);
            Assert.Equal(80f, d.Mastery);
            Assert.Equal(2, d.RerollCount);
            Assert.Equal(10, d.Level);
        }

        // ---------------- 清技 / 槽位互换 ----------------

        [Fact]
        public void ClearSkillsAll_ClearsSkillsAndTune_KeepsRingsAndCooldowns()
        {
            SoulSaveData d = Grown();
            Assert.True(Apply(d, WorldMutationOps.OpClearSkillsAll, null).Ok);
            Assert.Empty(d.Skills);
            Assert.Equal("", d.TuneText);
            Assert.Single(d.Rings);
            Assert.Equal("W01_A01:5", d.CooldownsText);
        }

        [Fact]
        public void ClearSkillOne_RemovesOnlyTarget_AndPrunesItsTuneEntry()
        {
            SoulSaveData d = Grown();
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A02", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 });
            d.TuneText = "W01_A01:5:2,W01_A02:3:1";
            Assert.True(Apply(d, WorldMutationOps.OpClearSkillOne, P("skillId", "W01_A01")).Ok);
            Assert.Single(d.Skills);
            Assert.Equal("W01_A02", d.Skills[0].SkillId);
            Assert.Equal("W01_A02:3:1", d.TuneText);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpClearSkillOne, P("skillId", "W01_A01")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpClearSkillOne, P()).ErrorCode);
        }

        [Fact]
        public void MoveSkillSlot_SwapsSlots_RejectsReservedSlot7_AndEmptySlots()
        {
            SoulSaveData d = Grown();
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A03", WuhunId = "W01", Type = "active", Slot = 3, Order = 3 });
            Assert.True(Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "3")).Ok);
            Assert.Equal(3, d.Skills[0].Slot);
            Assert.Equal(1, d.Skills[1].Slot);

            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "7")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "7", "toSlot", "1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "5")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "10")).ErrorCode);
        }

        // ---------------- 精调 ----------------

        [Fact]
        public void TuneSet_ClampsDamageAndCooldown_AndWritesTable()
        {
            SoulSaveData d = Grown();
            d.Mastery = 100f;
            WorldMutationResult r = Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_A01", "damage", "999999", "cooldown", "999"));
            Assert.True(r.Ok, r.ErrorZh);
            var table = TuneInvestmentRules.ParseTable(d.TuneText);
            TuneEntry e = TuneInvestmentRules.Get(table, "W01_A01");
            Assert.True(e.Damage > 0);
            Assert.True(e.Damage <= TuneInvestmentRules.MaxDamageInvestment(1000, float.PositiveInfinity));
            Assert.Equal(TuneInvestmentRules.MaxCooldownInvestment, e.Cooldown);
        }

        [Fact]
        public void TuneSet_PreservesOtherSegment_AndRejectsGates()
        {
            SoulSaveData d = Grown();
            d.Mastery = 100f;
            Assert.True(Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_A01", "damage", "5", "cooldown", "3")).Ok);
            Assert.True(Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_A01", "damage", "7")).Ok);
            TuneEntry e = TuneInvestmentRules.Get(TuneInvestmentRules.ParseTable(d.TuneText), "W01_A01");
            Assert.Equal(7, e.Damage);
            Assert.Equal(3, e.Cooldown);

            d.Mastery = 50f;
            string before = d.TuneText;
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_A01", "damage", "1")).ErrorCode);
            Assert.Equal(before, d.TuneText);
            d.Mastery = 100f;
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_A01")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "nope", "damage", "1")).ErrorCode);
        }

        [Fact]
        public void TuneSet_RejectsPassiveAndTrueBody()
        {
            SoulSaveData d = Grown();
            d.Mastery = 100f;
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_P01", Type = "passive", Slot = 2, Order = 2 });
            d.Skills.Add(new SkillRefRecord { SkillId = "truebody", Type = "truebody", Slot = 7, Order = 7 });
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "W01_P01", "damage", "1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneSet, P("skillId", "truebody", "damage", "1")).ErrorCode);
        }

        [Fact]
        public void TuneReset_RemovesEntryOnly()
        {
            SoulSaveData d = Grown();
            d.Mastery = 100f;
            d.TuneText = "W01_A01:5:2,OTHER:1:1";
            Assert.True(Apply(d, WorldMutationOps.OpTuneReset, P("skillId", "W01_A01")).Ok);
            Assert.Equal("OTHER:1:1", d.TuneText);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneReset, P("skillId", "nope")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, WorldMutationOps.OpTuneReset, P()).ErrorCode);
        }

        [Fact]
        public void Result_Helpers_OkAndFailCarryMessages()
        {
            WorldMutationResult ok = WorldMutationResult.Success();
            Assert.True(ok.Ok);
            Assert.Equal(WorldMutationErrorCode.None, ok.ErrorCode);
            Assert.Equal("", ok.ErrorZh);
            WorldMutationResult fail = WorldMutationResult.Fail(WorldMutationErrorCode.RateLimited);
            Assert.False(fail.Ok);
            Assert.Equal(WorldMutationErrorZh.Of(WorldMutationErrorCode.RateLimited), fail.ErrorZh);
            Assert.Equal("自定义说明", WorldMutationResult.Fail(WorldMutationErrorCode.ParamInvalid, "自定义说明").ErrorZh);
        }
    }
}
