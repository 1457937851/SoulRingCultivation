using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B2（2026-12-23，spec §2.4 / §2.5 / §8.1）：
    //   · WorldMutationOps op 21/22 域校验与写入（强权威 / 非不可逆）；
    //   · Awaken / Reroll / SwitchSoul 清当前路线、保留预设；
    //   · WorldGrowthProfileRules（growth 七键归一/拷贝/解码）；
    //   · WorldMutationDiffRules.DeriveGrowthIntents 差量意图；
    //   · 宿主侧源码锁（GrowthRouteRuntime 零 catch / 4 处清路线调用点 / 退世界清快照）。
    public sealed class WorldMutationGrowthOpTests
    {
        private static Dictionary<string, string> P(params string[] kv)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static Dictionary<string, string> GrowthMap(params string[] kv)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < WorldProfileGrowthKeys.FixedKeys.Length; i++) d[WorldProfileGrowthKeys.FixedKeys[i]] = "";
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static WorldMutationResult Apply(SoulSaveData data, IDictionary<string, string> growth, int op,
                                                Dictionary<string, string> p)
        {
            return WorldMutationRules.Apply(data, null, growth, op, p, new WorldMutationLimits());
        }

        private static SoulSaveData Awakened(string soulId = "W01", string category = "weapon")
        {
            return new SoulSaveData { Level = 10, Exp = 0f, Spirit = 50f, SoulId = soulId, SoulCategory = category };
        }

        // ---------------- op 码表 / 强弱 / 不可逆 ----------------

        [Fact]
        public void Ops21And22_KnownServerAllowed_Strong_Reversible()
        {
            Assert.Equal(21, WorldMutationOps.OpSetGrowthRoute);
            Assert.Equal(22, WorldMutationOps.OpSetGrowthPreset);
            Assert.True(WorldMutationOps.IsKnownOp(WorldMutationOps.OpSetGrowthRoute));
            Assert.True(WorldMutationOps.IsKnownOp(WorldMutationOps.OpSetGrowthPreset));
            Assert.True(WorldMutationOps.IsServerAllowed(WorldMutationOps.OpSetGrowthRoute));
            Assert.True(WorldMutationOps.IsServerAllowed(WorldMutationOps.OpSetGrowthPreset));
            Assert.Contains(WorldMutationOps.OpSetGrowthRoute, WorldMutationOps.AllKnownOps);
            Assert.Contains(WorldMutationOps.OpSetGrowthPreset, WorldMutationOps.AllKnownOps);
            // 强权威（不入 IsWeakOp）⇒ 走强队列 / 10s 3 次限速 / 成功后 FlushForced。
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetGrowthRoute));
            Assert.False(WorldMutationRateLimit.IsWeakOp(WorldMutationOps.OpSetGrowthPreset));
            // 非不可逆（改路线/预设可反复覆盖，不要求 confirmed）。
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSetGrowthRoute));
            Assert.False(WorldMutationOps.IsIrreversible(WorldMutationOps.OpSetGrowthPreset));
        }

        // ---------------- OpSetGrowthRoute（21） ----------------

        [Fact]
        public void SetGrowthRoute_Valid_WritesCanonicalWire()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|3=W01_A06a;1=W01_A01a"));
            Assert.True(r.Ok, r.ErrorZh);
            // 规范化：槽按 1→9 升序
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_EmptyRoute_ClearsCurrentRoute()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap(
                WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a",
                WorldProfileGrowthKeys.PresetKey(1), "W01|1=W01_A01a");
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", ""));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);
            // 预设不受影响
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.PresetKey(1)]);
        }

        [Fact]
        public void SetGrowthRoute_WuhunMismatchOrUnawned_Rejected_GrowthUnchanged()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "B01", "route", "B01|1=B01_A01a"));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Contains("路线与当前武魂不符", r.ErrorZh);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);

            // 未觉醒（SoulId 空）：任何 wuhunId 都对不上 ⇒ 拒
            SoulSaveData unawakened = new SoulSaveData { Level = 1 };
            WorldMutationResult r2 = Apply(unawakened, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a"));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r2.ErrorCode);
            Assert.Contains("路线与当前武魂不符", r2.ErrorZh);

            // route 串里的 wuhunId 与 param wuhunId 不一致 ⇒ 拒
            WorldMutationResult r3 = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "B01|1=B01_A01a"));
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r3.ErrorCode);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_EmptyRoute_SkipsWuhunCheck_ClearsIdempotently()
        {
            // B5 · m1（2026-12-23）：客机换魂/洗练后、强 ack 回来前又改预设时，差量会推出一条
            // op21{wuhunId=旧武魂, route=""}；纯清空必须放行（清空恒安全、幂等），否则整批回滚连预设编辑一起吃掉。
            SoulSaveData data = Awakened("W02");
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", ""));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);

            // 空路线再清一次也 Ok（幂等）；全空白串同口径
            WorldMutationResult r2 = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "", "route", "   "));
            Assert.True(r2.Ok, r2.ErrorZh);

            // 非空路线仍必须 wuhunId 与当前武魂一致（原有保护不得回退）
            WorldMutationResult r3 = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a"));
            Assert.False(r3.Ok);
            Assert.Contains("路线与当前武魂不符", r3.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);

            // 缺 route 参数仍拒
            WorldMutationResult r4 = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute, P("wuhunId", "W02"));
            Assert.False(r4.Ok);
            Assert.Contains("路线", r4.ErrorZh);
        }

        [Theory]
        [InlineData("W01|7=W01_A01a")]          // 第 7 槽保留给武魂真身
        [InlineData("W01|0=W01_A01a")]          // 槽号越界
        [InlineData("W01|10=W01_A01a")]
        [InlineData("W01|1=W01_A01a;1=W01_A02a")] // 重复槽
        [InlineData("garbage")]                  // 缺分隔
        [InlineData("W01|")]
        [InlineData("|1=W01_A01a")]
        [InlineData("W01|1=")]
        public void SetGrowthRoute_InvalidWire_Rejected_WholeReject(string wire)
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", wire));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_MissingParamsOrGrowth_Rejected()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthRoute, P("route", "W01|1=W01_A01a")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthRoute, P("wuhunId", "W01")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, null, WorldMutationOps.OpSetGrowthRoute, P("wuhunId", "W01", "route", "W01|1=W01_A01a")).ErrorCode);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_ReadOnlyGrowth_Rejected()
        {
            SoulSaveData data = Awakened("W01");
            var backing = GrowthMap();
            IDictionary<string, string> readOnly = new ReadOnlyDictionary<string, string>(backing);
            WorldMutationResult r = WorldMutationRules.Apply(data, null, readOnly, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a"), new WorldMutationLimits());
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ServerInternal, r.ErrorCode);
            Assert.Equal("", backing[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_AcquiredSlot_IgnoresClientWrite_KeepsExisting()
        {
            SoulSaveData data = Awakened("W01");
            data.Skills.Add(new SkillRefRecord { SkillId = "W01_A02", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 });
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|2=W01_A02;5=W01_A05a");
            // 客户端试图改已获得槽 2（换成别的）并新增槽 1
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a;2=W01_OTHER;5=W01_A05a"));
            Assert.True(r.Ok, r.ErrorZh);
            // 已获得槽 2 = 现状（W01_A02），槽 1 接受客户端写入
            Assert.Equal("W01|1=W01_A01a;2=W01_A02;5=W01_A05a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_AcquiredSlot_ClientOmissionOrClear_StillKeepsExisting()
        {
            SoulSaveData data = Awakened("W01");
            data.Skills.Add(new SkillRefRecord { SkillId = "W01_A02", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 });
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|2=W01_A02");
            // 客户端草稿里没有槽 2（想清）⇒ 已获得槽仍保留现状
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W01|1=W01_A01a;2=W01_A02", growth[WorldProfileGrowthKeys.KeyRoute]);

            // 现状里该已获得槽本就为空 ⇒ 仍为空
            Dictionary<string, string> growth2 = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            WorldMutationResult r2 = Apply(data, growth2, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a;2=W01_OTHER"));
            Assert.True(r2.Ok, r2.ErrorZh);
            Assert.Equal("W01|1=W01_A01a", growth2[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_AcquiredSlot_ExistingRouteBelongsToOtherWuhun_TreatedAsEmpty()
        {
            SoulSaveData data = Awakened("W01");
            data.Skills.Add(new SkillRefRecord { SkillId = "W01_A02", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 });
            // 现状路线属旧武魂 W02（不该贡献到 W01 的已获得槽归一化里）
            Dictionary<string, string> growth = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W02|2=W02_A02");
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a;2=W01_OTHER"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_TrueBodySlot7Learned_IsIgnoredByNormalization()
        {
            SoulSaveData data = Awakened("W01");
            data.Skills.Add(new SkillRefRecord { SkillId = "truebody", WuhunId = "W01", Type = "truebody", Slot = 7, Order = 7 });
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void SetGrowthRoute_NoExistingRoute_AcquiredSlot_StaysEmpty()
        {
            SoulSaveData data = Awakened("W01");
            data.Skills.Add(new SkillRefRecord { SkillId = "W01_A02", WuhunId = "W01", Type = "active", Slot = 2, Order = 2 });
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|1=W01_A01a;2=W01_OTHER"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        // ---------------- OpSetGrowthPreset（22） ----------------

        [Fact]
        public void SetGrowthPreset_Valid_WritesCanonicalWire_AndEmptyClears()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthPreset,
                P("index", "3", "entry", "W02|2=W02_A01a;1=W02_A02a"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W02|1=W02_A02a;2=W02_A01a", growth[WorldProfileGrowthKeys.PresetKey(3)]);

            WorldMutationResult clear = Apply(data, growth, WorldMutationOps.OpSetGrowthPreset,
                P("index", "3", "entry", ""));
            Assert.True(clear.Ok, clear.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.PresetKey(3)]);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("7")]
        [InlineData("-1")]
        [InlineData("abc")]
        [InlineData("")]
        public void SetGrowthPreset_IndexOutOfDomain_Rejected(string index)
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthPreset,
                P("index", index, "entry", "W01|1=W01_A01a"));
            Assert.False(r.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, r.ErrorCode);
            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
                Assert.Equal("", growth[WorldProfileGrowthKeys.PresetKey(i)]);
        }

        [Fact]
        public void SetGrowthPreset_InvalidEntry_MissingParams_NullGrowth_Rejected()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthPreset, P("index", "1", "entry", "W01|7=W01_A01a")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthPreset, P("index", "1", "entry", "garbage")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthPreset, P("index", "1")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, growth, WorldMutationOps.OpSetGrowthPreset, P("entry", "W01|1=W01_A01a")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(data, null, WorldMutationOps.OpSetGrowthPreset, P("index", "1", "entry", "W01|1=W01_A01a")).ErrorCode);
            Assert.Equal("", growth[WorldProfileGrowthKeys.PresetKey(1)]);
        }

        [Fact]
        public void SetGrowthPreset_CrossWuhunAllowed_OwnWuhunIdKept()
        {
            // 预设自带 wuhunId（全局 6 位，Q16）：W01 玩家也能存 W02 的预设
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            WorldMutationResult r = Apply(data, growth, WorldMutationOps.OpSetGrowthPreset,
                P("index", "6", "entry", "W02|1=W02_A01a"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("W02|1=W02_A01a", growth[WorldProfileGrowthKeys.PresetKey(6)]);
        }

        // ---------------- 生命周期：Awaken / Reroll / SwitchSoul 清路线、保留预设 ----------------

        private static SoulSaveData GrownWithGrowth(out Dictionary<string, string> growth)
        {
            var d = new SoulSaveData
            {
                Level = 90, Exp = 12f, Spirit = 50f, Mastery = 80f, RerollCount = 2,
                SoulId = "W01", SoulCategory = "weapon", ModelTier = 1,
                CooldownsText = "W01_A01:5", TuneText = "W01_A01:5:2"
            };
            d.Rings.Add(new AbsorbedRingRecord { Slot = 1, Year = 1000 });
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A01", WuhunId = "W01", Type = "active", Slot = 1, Order = 1, RingYear = 1000 });
            growth = GrowthMap(
                WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a;3=W01_A06a",
                WorldProfileGrowthKeys.PresetKey(1), "W01|1=W01_A01a",
                WorldProfileGrowthKeys.PresetKey(4), "W02|1=W02_A02a");
            return d;
        }

        [Fact]
        public void Awaken_ClearsRoute_KeepsPresets()
        {
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            WorldMutationResult r = Apply(d, growth, WorldMutationOps.OpAwaken,
                P("soulId", "B01", "soulCategory", "beast", "modelTier", "2"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.PresetKey(1)]);
            Assert.Equal("W02|1=W02_A02a", growth[WorldProfileGrowthKeys.PresetKey(4)]);
        }

        [Fact]
        public void Reroll_ClearsRoute_KeepsPresets()
        {
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            WorldMutationResult r = Apply(d, growth, WorldMutationOps.OpReroll, P("soulId", "B01", "soulCategory", "beast"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.PresetKey(1)]);
            Assert.Equal("W02|1=W02_A02a", growth[WorldProfileGrowthKeys.PresetKey(4)]);
        }

        [Fact]
        public void SwitchSoul_ClearsRoute_KeepsPresets()
        {
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            WorldMutationResult r = Apply(d, growth, WorldMutationOps.OpSwitchSoul, P("soulId", "B01", "soulCategory", "beast"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal("W01|1=W01_A01a", growth[WorldProfileGrowthKeys.PresetKey(1)]);
            Assert.Equal("W02|1=W02_A02a", growth[WorldProfileGrowthKeys.PresetKey(4)]);
        }

        [Fact]
        public void Reroll_SameWuhunIdRolled_ClearsRouteAnyway()
        {
            // 洗练（即使随机到同 id）也清路线（spec §2.5 已定）
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            WorldMutationResult r = Apply(d, growth, WorldMutationOps.OpReroll, P("soulId", "W01", "soulCategory", "weapon"));
            Assert.True(r.Ok, r.ErrorZh);
            Assert.Equal("", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void Awaken_Reroll_SwitchSoul_InvalidParams_DoNotTouchGrowth()
        {
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, growth, WorldMutationOps.OpAwaken, P("soulId", "NOPE", "soulCategory", "beast")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, growth, WorldMutationOps.OpReroll, P("soulId", "B01", "soulCategory", "weapon")).ErrorCode);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid,
                Apply(d, growth, WorldMutationOps.OpSwitchSoul, P("soulId", "", "soulCategory", "beast")).ErrorCode);
            // 校验失败 ⇒ 路线一字不动
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void ClearSkillsAndMoveSlot_DoNotTouchGrowth()
        {
            Dictionary<string, string> growth;
            SoulSaveData d = GrownWithGrowth(out growth);
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A03", WuhunId = "W01", Type = "active", Slot = 3, Order = 3 });
            Assert.True(Apply(d, growth, WorldMutationOps.OpClearSkillsAll, P()).Ok);
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a", growth[WorldProfileGrowthKeys.KeyRoute]);
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A01", WuhunId = "W01", Type = "active", Slot = 1, Order = 1 });
            d.Skills.Add(new SkillRefRecord { SkillId = "W01_A03", WuhunId = "W01", Type = "active", Slot = 3, Order = 3 });
            Assert.True(Apply(d, growth, WorldMutationOps.OpMoveSkillSlot, P("fromSlot", "1", "toSlot", "3")).Ok);
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a", growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        [Fact]
        public void LegacyOverloads_NullGrowth_StillWork_ForAwakenRerollSwitchSoul()
        {
            // 旧 4/5 参重载（growth 缺省 null）行为逐位不变：不崩、不要求 growth 子对象
            Dictionary<string, string> growth;
            SoulSaveData d1 = GrownWithGrowth(out growth);
            WorldMutationResult r1 = WorldMutationRules.Apply(d1, null, WorldMutationOps.OpSwitchSoul,
                P("soulId", "B01", "soulCategory", "beast"), new WorldMutationLimits());
            Assert.True(r1.Ok, r1.ErrorZh);
            SoulSaveData d2 = GrownWithGrowth(out growth);
            WorldMutationResult r2 = WorldMutationRules.Apply(d2, WorldMutationOps.OpReroll,
                P("soulId", "B01", "soulCategory", "beast"), new WorldMutationLimits());
            Assert.True(r2.Ok, r2.ErrorZh);
            SoulSaveData d3 = GrownWithGrowth(out growth);
            WorldMutationResult r3 = WorldMutationRules.Apply(d3, WorldMutationOps.OpAwaken,
                P("soulId", "B01", "soulCategory", "beast"), new WorldMutationLimits());
            Assert.True(r3.Ok, r3.ErrorZh);
        }

        // ---------------- WorldGrowthProfileRules 纯规则 ----------------

        [Fact]
        public void GrowthRules_Normalize_SevenFixedKeys_DefaultsEmpty()
        {
            Dictionary<string, string> norm = WorldGrowthProfileRules.Normalize(null);
            Assert.Equal(WorldProfileGrowthKeys.FixedKeys.Length, norm.Count);
            foreach (string key in WorldProfileGrowthKeys.FixedKeys) Assert.Equal("", norm[key]);

            Dictionary<string, string> partial = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a" },
                { "unknown_future_key", "x" }
            };
            Dictionary<string, string> norm2 = WorldGrowthProfileRules.Normalize(partial);
            Assert.Equal(7, norm2.Count);
            Assert.Equal("W01|1=W01_A01a", norm2[WorldProfileGrowthKeys.KeyRoute]);
            Assert.False(norm2.ContainsKey("unknown_future_key"));
        }

        [Fact]
        public void GrowthRules_CopyInto_LeavesUnknownTargetKeysUntouched()
        {
            var target = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "future_key", "keep" },
                { WorldProfileGrowthKeys.KeyRoute, "stale" },
                { WorldProfileGrowthKeys.PresetKey(2), "stale2" }
            };
            Dictionary<string, string> source = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            WorldGrowthProfileRules.CopyInto(target, source);
            Assert.Equal("W01|1=W01_A01a", target[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal("", target[WorldProfileGrowthKeys.PresetKey(2)]);
            Assert.Equal("keep", target["future_key"]);
        }

        [Fact]
        public void GrowthRules_MapsEqual_And_IsEmpty_IgnoreUnknownKeysAndMissingKeys()
        {
            Dictionary<string, string> a = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            var b = new Dictionary<string, string>(StringComparer.Ordinal) { { WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a" }, { "zz", "1" } };
            Assert.True(WorldGrowthProfileRules.MapsEqual(a, b));
            Assert.False(WorldGrowthProfileRules.MapsEqual(a, GrowthMap()));
            Assert.True(WorldGrowthProfileRules.IsEmpty(null));
            Assert.True(WorldGrowthProfileRules.IsEmpty(new Dictionary<string, string>()));
            Assert.False(WorldGrowthProfileRules.IsEmpty(a));
            Assert.False(WorldGrowthProfileRules.IsEmpty(GrowthMap(WorldProfileGrowthKeys.PresetKey(6), "W01|1=W01_A01a")));
        }

        [Fact]
        public void GrowthRules_DecodeState_RouteAndPresets_InvalidWireFallsBackToEmpty()
        {
            Dictionary<string, string> growth = GrowthMap(
                WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a;4=W01_A04a",
                WorldProfileGrowthKeys.PresetKey(2), "W02|1=W02_A02a");
            GrowthRouteState state = WorldGrowthProfileRules.DecodeState(growth);
            Assert.Equal("W01", state.WuhunId);
            Assert.Equal("W01_A01a", state.Slots[1]);
            Assert.Equal("", state.Slots[2]);
            Assert.Equal("W01_A04a", state.Slots[4]);
            Assert.Equal("", state.Slots[7]);
            Assert.Equal("W02", state.Presets[1].WuhunId);
            Assert.Equal("W02_A02a", state.Presets[1].Slots[1]);
            Assert.True(GrowthRouteRules.IsEmptyPreset(state.Presets[0]));
            Assert.True(GrowthRouteRules.IsEmptyPreset(state.Presets[5]));

            Dictionary<string, string> broken = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "not-a-wire");
            Assert.True(GrowthRouteRules.IsEmptyRoute(WorldGrowthProfileRules.DecodeRoute(broken)));
            Assert.Equal("", WorldGrowthProfileRules.RouteWire(null));
            Assert.Equal("", WorldGrowthProfileRules.PresetWire(broken, 0));
            Assert.Equal("", WorldGrowthProfileRules.PresetWire(broken, 7));
        }

        // ---------------- DeriveGrowthIntents（客机差量 → op 21/22） ----------------

        [Fact]
        public void DeriveGrowthIntents_NoChange_OrNulls_GivesZeroIntents()
        {
            Dictionary<string, string> a = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            Assert.Empty(WorldMutationDiffRules.DeriveGrowthIntents(a, a));
            Assert.Empty(WorldMutationDiffRules.DeriveGrowthIntents(null, null));
            // 缺键 vs 空值（规范化后等价）⇒ 零意图
            var sparse = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a" }
            };
            Assert.Empty(WorldMutationDiffRules.DeriveGrowthIntents(sparse, a));
            // 未知键变化 ⇒ 零意图
            var withUnknown = new Dictionary<string, string>(a, StringComparer.Ordinal) { { "future_key", "1" } };
            Assert.Empty(WorldMutationDiffRules.DeriveGrowthIntents(a, withUnknown));
        }

        [Fact]
        public void DeriveGrowthIntents_RouteChange_EmitsStrongSetGrowthRoute()
        {
            Dictionary<string, string> before = GrowthMap();
            Dictionary<string, string> after = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(before, after);
            Assert.Single(intents);
            Assert.Equal(WorldMutationOps.OpSetGrowthRoute, intents[0].OpCode);
            Assert.False(intents[0].Weak);
            Assert.Equal("W01", intents[0].Param["wuhunId"]);
            Assert.Equal("W01|1=W01_A01a", intents[0].Param["route"]);
        }

        [Fact]
        public void DeriveGrowthIntents_ClearRoute_UsesBeforeWuhunId_EmptyRoute()
        {
            Dictionary<string, string> before = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            Dictionary<string, string> after = GrowthMap();
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(before, after);
            Assert.Single(intents);
            Assert.Equal(WorldMutationOps.OpSetGrowthRoute, intents[0].OpCode);
            Assert.Equal("W01", intents[0].Param["wuhunId"]);
            Assert.Equal("", intents[0].Param["route"]);
        }

        [Fact]
        public void DeriveGrowthIntents_PresetSetAndClear_EmitsSetGrowthPreset()
        {
            Dictionary<string, string> before = GrowthMap();
            Dictionary<string, string> after = GrowthMap(WorldProfileGrowthKeys.PresetKey(2), "W01|1=W01_A01a");
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(before, after);
            Assert.Single(intents);
            Assert.Equal(WorldMutationOps.OpSetGrowthPreset, intents[0].OpCode);
            Assert.False(intents[0].Weak);
            Assert.Equal("2", intents[0].Param["index"]);
            Assert.Equal("W01|1=W01_A01a", intents[0].Param["entry"]);

            List<WorldMutationIntent> clear = WorldMutationDiffRules.DeriveGrowthIntents(after, before);
            Assert.Single(clear);
            Assert.Equal(WorldMutationOps.OpSetGrowthPreset, clear[0].OpCode);
            Assert.Equal("2", clear[0].Param["index"]);
            Assert.Equal("", clear[0].Param["entry"]);
        }

        [Fact]
        public void DeriveGrowthIntents_RoutePlusPresets_OrderIsRouteThenPresetsAscending()
        {
            Dictionary<string, string> before = GrowthMap(WorldProfileGrowthKeys.PresetKey(1), "W01|1=W01_A01a");
            Dictionary<string, string> after = GrowthMap(
                WorldProfileGrowthKeys.KeyRoute, "W01|2=W01_A02a",
                WorldProfileGrowthKeys.PresetKey(1), "W01|1=W01_A01a",
                WorldProfileGrowthKeys.PresetKey(5), "W01|3=W01_A03a",
                WorldProfileGrowthKeys.PresetKey(3), "W02|1=W02_A01a");
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(before, after);
            Assert.Equal(3, intents.Count);
            Assert.Equal(WorldMutationOps.OpSetGrowthRoute, intents[0].OpCode);
            Assert.Equal(WorldMutationOps.OpSetGrowthPreset, intents[1].OpCode);
            Assert.Equal("3", intents[1].Param["index"]);
            Assert.Equal(WorldMutationOps.OpSetGrowthPreset, intents[2].OpCode);
            Assert.Equal("5", intents[2].Param["index"]);
        }

        [Fact]
        public void DeriveGrowthIntents_InvalidAfterWire_DoesNotGuess()
        {
            Dictionary<string, string> before = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "W01|1=W01_A01a");
            Dictionary<string, string> after = GrowthMap(WorldProfileGrowthKeys.KeyRoute, "garbage|7=x");
            Assert.Empty(WorldMutationDiffRules.DeriveGrowthIntents(before, after));
        }

        [Fact]
        public void RoundTrip_ApplyOp21ThenDerive_ReconstructsSameIntent()
        {
            SoulSaveData data = Awakened("W01");
            Dictionary<string, string> growth = GrowthMap();
            Assert.True(Apply(data, growth, WorldMutationOps.OpSetGrowthRoute,
                P("wuhunId", "W01", "route", "W01|2=W01_A02a;1=W01_A01a")).Ok);
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(GrowthMap(), growth);
            Assert.Single(intents);
            Assert.Equal("W01", intents[0].Param["wuhunId"]);
            string wire = intents[0].Param["route"];
            // 派生意图回放（同一 op）应逐字等价（幂等）
            Dictionary<string, string> replay = GrowthMap();
            Assert.True(Apply(data, replay, intents[0].OpCode, new Dictionary<string, string>(intents[0].Param, StringComparer.Ordinal)).Ok);
            Assert.Equal(growth[WorldProfileGrowthKeys.KeyRoute], replay[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal(wire, replay[WorldProfileGrowthKeys.KeyRoute]);
        }

        // ---------------- 宿主侧源码锁（B2 新文件 + 调用点） ----------------

        [Fact]
        public void GrowthRouteRuntime_ZeroCatch_NoThreading_NotInCatchBaseline_AndKeyWiring()
        {
            string rt = Stripped("src", "GrowthRouteRuntime.cs");
            Assert.Empty(Regex.Matches(rt, @"\bcatch\b"));
            Assert.Equal(0, CountOf(rt, "Task.Run"));
            Assert.Equal(0, CountOf(rt, "Thread"));
            Assert.Equal(0, CountOf(rt, "async"));
            Assert.Equal(0, CountOf(rt, "System.Threading"));
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("GrowthRouteRuntime.cs", baseline);

            // 读写两分支：服务器直写 + 标脏 + FlushForced；客机改乐观快照 + 提交差量（唯一入口）
            Assert.Contains("WorldProfileStore.MarkProfileDirty(", rt);
            Assert.Contains("WorldProfileRuntime.FlushForced()", rt);
            Assert.Contains("WorldMutationRuntime.SubmitGrowthChange(s_clientGrowth);", rt);
            // 读口：B3 授予链只读口（现算、零 IO）
            Assert.Contains("public static GrowthRouteState CurrentRoute(SoulState soul)", rt);
            Assert.Contains("WorldGrowthProfileRules.DecodeRoute(growth)", rt);
            // 只读守卫：SoulState.IsReadOnly || WorldProfileRuntime.IsReadOnly
            Assert.Contains("WorldProfileRuntime.IsReadOnly", rt);
            Assert.Contains("soul.IsReadOnly", rt);
            // 第 7 槽拒绝 / 已获得槽不可改
            Assert.Contains("GrowthRouteRules.IsRouteSlot(slot)", rt);
            Assert.Contains("IsSlotAcquired(soul, slot)", rt);
            // 权威投影口（WorldMutationRuntime 三处调用）
            Assert.Contains("public static void ApplyAuthoritativeGrowth(IDictionary<string, string> growth)", rt);
            // 生命周期清路线 + 回滚快照/还原
            Assert.Contains("public static void OnSoulIdentityChanged(SoulState soul)", rt);
            Assert.Contains("public static string SnapshotRouteWire(SoulState soul)", rt);
            Assert.Contains("public static void RestoreRouteWire(SoulState soul, string wire)", rt);
            // 退世界清会话快照
            Assert.Contains("public static void ResetOnExitWorldState()", rt);
            string profileRt = Stripped("src", "WorldProfileRuntime.cs");
            string reset = SourceLockKit.ExtractMethodBody(profileRt, "public static void ResetOnExitWorldState()");
            Assert.Contains("GrowthRouteRuntime.ResetOnExitWorldState();", reset);
        }

        [Fact]
        public void Runtime_GrowthSnapshot_Wiring_AndAuthoritativeApplyThreePlaces()
        {
            string rt = Stripped("src", "WorldMutationRuntime.cs");
            Assert.Contains("private static readonly Dictionary<string, string> s_lastAuthoritativeGrowth", rt);
            Assert.Contains("private static readonly Dictionary<string, string> s_lastObservedGrowth", rt);
            Assert.Contains("s_lastAuthoritativeGrowth.Clear();", rt);
            Assert.Contains("s_lastObservedGrowth.Clear();", rt);
            // 三处与 food 对称：ProfileSync ok 全量 / 强 ack 覆盖 / 失败回滚
            Assert.Equal(3, CountOf(rt, "ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);"));
            Assert.Contains("private static void ApplyAuthoritativeGrowthToLocal(Dictionary<string, string> growth)", rt);
            string apply = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyAuthoritativeGrowthToLocal(Dictionary<string, string> growth)");
            Assert.Contains("GrowthRouteRuntime.ApplyAuthoritativeGrowth(growth);", apply);
            // 客机提交口：差量 → 观测基准 → 强队列（不新增 RPC）
            string submit = SourceLockKit.ExtractMethodBody(rt, "public static void SubmitGrowthChange(IDictionary<string, string> currentGrowth)");
            Assert.Contains("WorldMutationDiffRules.DeriveGrowthIntents(s_lastObservedGrowth, currentGrowth)", submit);
            Assert.Contains("WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, currentGrowth);", submit);
            Assert.Contains("if (intents[i] != null && !intents[i].Weak) s_strongQueue.Enqueue(intents[i]);", submit);
            // 拒绝/失败 ack 也带三位载荷（ZPackage 读越界保护：写端字段数必须对齐读端）
            Assert.Contains("SendMutationAck(sender, reqId, false, code, detail, \"\", \"\", \"\");", rt);
            Assert.Contains("reply.Write(\"\");\n            reply.Write(\"\");\n            reply.Write(\"\");", rt);
        }

        [Fact]
        public void SoulIdentityCallSites_FourPlaces_ClearRoute_AndCompensateRestores()
        {
            string plugin = Stripped("src", "DouluoDalu.cs");
            Assert.Equal(2, CountOf(plugin, "GrowthRouteRuntime.OnSoulIdentityChanged(this);"));
            Assert.Equal(1, CountOf(plugin, "GrowthRouteRuntime.SnapshotRouteWire(this)"));
            Assert.Equal(1, CountOf(plugin, "GrowthRouteRuntime.RestoreRouteWire(this, prevGrowthRoute);"));
            string awaken = SourceLockKit.ExtractMethodBody(plugin, "public WuhunDef Awaken(string category)");
            int awakenClear = awaken.IndexOf("GrowthRouteRuntime.OnSoulIdentityChanged(this);", StringComparison.Ordinal);
            int awakenSave = awaken.IndexOf("Save();", StringComparison.Ordinal);
            Assert.True(awakenClear > 0 && awakenSave > awakenClear, "Awaken：先清路线再 Save（同一次收尾）");
            string reroll = SourceLockKit.ExtractMethodBody(plugin, "public bool Reroll(string category)");
            Assert.Contains("string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(this);", reroll);
            Assert.Contains("GrowthRouteRuntime.OnSoulIdentityChanged(this);", reroll);
            Assert.Contains("GrowthRouteRuntime.RestoreRouteWire(this, prevGrowthRoute);", reroll);
            Assert.True(reroll.IndexOf("RestoreRouteWire", StringComparison.Ordinal) > reroll.IndexOf("OnSoulIdentityChanged", StringComparison.Ordinal));

            string console = Stripped("src", "ConsoleCommands.cs");
            Assert.Equal(2, CountOf(console, "GrowthRouteRuntime.OnSoulIdentityChanged(s);"));
            Assert.Equal(2, CountOf(console, "GrowthRouteRuntime.SnapshotRouteWire(s)"));
            Assert.Equal(2, CountOf(console, "GrowthRouteRuntime.RestoreRouteWire(s, prevGrowthRoute);"));
            string setSoul = SourceLockKit.ExtractMethodBody(console, "private static void DdSetSoul(Terminal.ConsoleEventArgs args)");
            Assert.Equal(1, CountOf(setSoul, "GrowthRouteRuntime.OnSoulIdentityChanged(s);"));
            Assert.Contains("string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(s);", setSoul);
            Assert.Contains("GrowthRouteRuntime.RestoreRouteWire(s, prevGrowthRoute);", setSoul);
            string clearSoul = SourceLockKit.ExtractMethodBody(console, "private static void DdClearSoul(Terminal.ConsoleEventArgs args)");
            Assert.Equal(1, CountOf(clearSoul, "GrowthRouteRuntime.OnSoulIdentityChanged(s);"));
            Assert.Contains("string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(s);", clearSoul);
            Assert.Contains("GrowthRouteRuntime.RestoreRouteWire(s, prevGrowthRoute);", clearSoul);

            string admin = Stripped("src", "AdminOps.cs");
            Assert.Equal(1, CountOf(admin, "GrowthRouteRuntime.OnSoulIdentityChanged(soul);"));
            Assert.Equal(1, CountOf(admin, "GrowthRouteRuntime.SnapshotRouteWire(soul)"));
            Assert.Equal(1, CountOf(admin, "GrowthRouteRuntime.RestoreRouteWire(soul, prevGrowthRoute);"));
        }

        [Fact]
        public void SameWuhunResetBranches_DoNotClearRoute()
        {
            // dd_setsoul 的「同武魂重设」在 else 分支（在原注释标记之后）——清路线调用必须在 else 之前的异武魂分支里。
            string raw = ReadSource("src", "ConsoleCommands.cs").Replace("\r\n", "\n");
            int setSoulAt = raw.IndexOf("private static void DdSetSoul(Terminal.ConsoleEventArgs args)", StringComparison.Ordinal);
            Assert.True(setSoulAt > 0);
            int clearAt = raw.IndexOf("GrowthRouteRuntime.OnSoulIdentityChanged(s);", setSoulAt, StringComparison.Ordinal);
            int sameBranch = raw.IndexOf("// 同武魂重设（非换魂）", setSoulAt, StringComparison.Ordinal);
            Assert.True(clearAt > setSoulAt && sameBranch > clearAt, "dd_setsoul 清路线只在异武魂换魂分支");

            // AdminOps.RunSwitchSoul：同武魂分支早退（tierOnly = true; return true;）在清路线之前。
            string admin = Stripped("src", "AdminOps.cs");
            string body = SourceLockKit.ExtractMethodBody(admin, "public static bool RunSwitchSoul(SoulState soul, Player player, WuhunDef def, out string error, out bool tierOnly)");
            int sameSoulReturn = body.IndexOf("tierOnly = true;", StringComparison.Ordinal);
            int clearCall = body.IndexOf("GrowthRouteRuntime.OnSoulIdentityChanged(soul);", StringComparison.Ordinal);
            Assert.True(sameSoulReturn > 0 && clearCall > sameSoulReturn, "AdminOps 同武魂重置分支不触发清路线");
        }

        [Fact]
        public void WorldSchemaCheckRules_InitProfileSelfCheck_CoversGrowthSevenKeys()
        {
            string rules = Stripped("src", "Core", "WorldSchemaCheckRules.cs");
            Assert.Contains("entry.Growth == null", rules);
            Assert.Contains("entry.Growth.Count == WorldProfileGrowthKeys.FixedKeys.Length", rules);
            Assert.True(WorldSchemaCheckRules.InitProfileSelfCheck());
        }

        // ---------------- helpers ----------------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts).Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
