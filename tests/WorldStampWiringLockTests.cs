using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B6（mp-world-store spec §5 全节 / §8-B6 / D16 / P2-a / P6-a1）：物品世界出生证接线——
    // Core 直测（codec 写入点盖章/拒绝文案键/日志行/跨世界生命周期）＋宿主源码锁
    // （写入点收口/三值硬拒接线/魂绑武器只盖章/uid 单源/别名引用）。
    // 本类改写静态注入点 CurrentWorldUidProvider 与 L.UseEnglish ⇒ 挂 StaticRuntimeState 串行。
    [Collection("StaticRuntimeState")]
    public sealed class WorldStampWiringLockTests
    {
        // ---------------- Core 直测 ----------------

        private static T WithUid<T>(long uid, Func<T> body)
        {
            Func<long> saved = ItemWorldStampRules.CurrentWorldUidProvider;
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

        [Fact]
        public void WriteRingItemData_StampsCurrentWorldUid()
        {
            var data = new Dictionary<string, string>();
            WithUid(4242L, () => { SoulSaveCodec.WriteRingItemData(data, 1000, ""); return 0; });
            Assert.Equal("4242", data[ItemWorldStampRules.KeyItemWorldUid]);
            Assert.Equal("4242", data[SoulSaveCodec.KeyItemWorldUid]);
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(data, 4242L));
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 9999L));
        }

        [Fact]
        public void WriteBoneItemData_StampsCurrentWorldUid()
        {
            var data = new Dictionary<string, string>();
            WithUid(777L, () => { SoulSaveCodec.WriteBoneItemData(data, "head", 1000, "", ""); return 0; });
            Assert.Equal("777", data[ItemWorldStampRules.KeyItemWorldUid]);
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(data, 777L));
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(data, 778L));
        }

        [Fact]
        public void CodecWriters_ProviderNullOrZero_DoNotWriteKey_ThenCheckIsUnstamped()
        {
            Func<long> saved = ItemWorldStampRules.CurrentWorldUidProvider;
            try
            {
                ItemWorldStampRules.CurrentWorldUidProvider = null;
                var ring = new Dictionary<string, string>();
                SoulSaveCodec.WriteRingItemData(ring, 1000, "");
                Assert.False(ring.ContainsKey(ItemWorldStampRules.KeyItemWorldUid));
                Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(ring, 5L));

                ItemWorldStampRules.CurrentWorldUidProvider = () => 0L;
                var bone = new Dictionary<string, string>();
                SoulSaveCodec.WriteBoneItemData(bone, "head", 1000, "", "");
                Assert.False(bone.ContainsKey(ItemWorldStampRules.KeyItemWorldUid));
                Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(bone, 5L));
            }
            finally
            {
                ItemWorldStampRules.CurrentWorldUidProvider = saved;
            }
        }

        [Fact]
        public void KeyItemWorldUid_Alias_SingleSource()
        {
            Assert.Equal(ItemWorldStampRules.KeyItemWorldUid, SoulSaveCodec.KeyItemWorldUid);
            Assert.Equal("dd_world_uid", SoulSaveCodec.KeyItemWorldUid);
        }

        [Theory]
        [InlineData(StampVerdict.Mismatch, "ring", "world_stamp_mismatch_ring")]
        [InlineData(StampVerdict.Mismatch, "bone", "world_stamp_mismatch_bone")]
        [InlineData(StampVerdict.Mismatch, "food", "world_stamp_mismatch_food")]
        [InlineData(StampVerdict.Unstamped, "ring", "world_stamp_unstamped")]
        [InlineData(StampVerdict.Unstamped, "bone", "world_stamp_unstamped")]
        [InlineData(StampVerdict.Unstamped, "food", "world_stamp_unstamped")]
        public void RejectMessageKey_Matrix(StampVerdict verdict, string kind, string expectedKey)
        {
            Assert.Equal(expectedKey, ItemWorldStampRules.RejectMessageKey(verdict, kind));
        }

        [Fact]
        public void FormatRejectLog_ExactFormat_AndMissingStampDash()
        {
            Assert.Equal("[WorldStamp] reject key=魂环 verdict=Mismatch item=111 world=222",
                ItemWorldStampRules.FormatRejectLog("魂环", StampVerdict.Mismatch, "111", 222L));
            Assert.Equal("[WorldStamp] reject key=魂骨 verdict=Unstamped item=- world=333",
                ItemWorldStampRules.FormatRejectLog("魂骨", StampVerdict.Unstamped, "", 333L));
            Assert.Equal("world_stamp_reject", ItemWorldStampRules.AuditOpWorldStampReject);
        }

        [Fact]
        public void ReadStampRaw_NullOrMissing_Empty()
        {
            Assert.Equal("", ItemWorldStampRules.ReadStampRaw(null));
            Assert.Equal("", ItemWorldStampRules.ReadStampRaw(new Dictionary<string, string>()));
            var d = new Dictionary<string, string> { { ItemWorldStampRules.KeyItemWorldUid, "88" } };
            Assert.Equal("88", ItemWorldStampRules.ReadStampRaw(d));
        }

        [Fact]
        public void Localization_WorldStampKeys_Bilingual()
        {
            bool saved = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.Equal("这枚魂环来自别的世界（出生世界 UID 不匹配），无法在本世界吸收。", L.T("world_stamp_mismatch_ring"));
                Assert.Equal("这块魂骨来自别的世界，无法在本世界装备。", L.T("world_stamp_mismatch_bone"));
                Assert.Equal("这份魂肴来自别的世界，无法在本世界食用。", L.T("world_stamp_mismatch_food"));
                Assert.Equal("这件物品没有本世界的出生标记（1.1.0 之前的旧物品或被修改过），无法使用。", L.T("world_stamp_unstamped"));
                L.UseEnglish = true;
                foreach (string key in new[] { "world_stamp_mismatch_ring", "world_stamp_mismatch_bone", "world_stamp_mismatch_food", "world_stamp_unstamped" })
                {
                    string en = L.T(key);
                    Assert.NotEqual(key, en);
                    Assert.Contains("world", en);
                }
            }
            finally
            {
                L.UseEnglish = saved;
            }
        }

        [Fact]
        public void CrossWorld_Lifecycle_SameWorldPass_OtherWorldReject_LegacyUnstamped_VanillaPass()
        {
            var ring = new Dictionary<string, string>();
            WithUid(100L, () => { SoulSaveCodec.WriteRingItemData(ring, 9999, ""); return 0; });
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(ring, 100L));
            Assert.Equal(StampVerdict.Mismatch, ItemWorldStampRules.Check(ring, 200L));

            var oldRing = new Dictionary<string, string> { { SoulSaveCodec.KeyItemSchema, "1" }, { SoulSaveCodec.KeyRingYear, "999" } };
            Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(oldRing, 100L));

            var vanilla = new Dictionary<string, string> { { "dq", "3" } };
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(vanilla, 100L));
        }

        // ---------------- 宿主源码锁：写入点收口 ----------------

        private static string Src(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath);
            return SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        [Fact]
        public void WritePoints_ClosedInsideCodec_TwoStampCalls()
        {
            string codec = Src("src/Core/SoulSaveCodec.cs");
            string ringBody = SourceLockKit.ExtractMethodBody(codec, "public static void WriteRingItemData(IDictionary<string, string> customData, int year, string affixCsv)");
            // 2026-12-30：WriteBoneItemData 多带可选参 string passive = ""（魂骨自带被动 dd_bone_passive）——锚点随签名同步，断言一字未改。
            string boneBody = SourceLockKit.ExtractMethodBody(codec, "public static void WriteBoneItemData(IDictionary<string, string> customData, string slot, int year, string affix, string source = \"\", string passive = \"\")");
            Assert.Contains("ItemWorldStampRules.Stamp(customData);", ringBody);
            Assert.Contains("ItemWorldStampRules.Stamp(customData);", boneBody);
            Assert.Equal(2, CountOf(codec, "ItemWorldStampRules.Stamp("));
            Assert.Contains("public const string KeyItemWorldUid = ItemWorldStampRules.KeyItemWorldUid;", codec);
        }

        [Fact]
        public void KeyItemWorldUid_LiteralOnlyInRulesFile()
        {
            string literal = "\"dd_world_uid\"";
            int total = 0;
            string found = null;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                int hits = CountOf(code, literal);
                if (hits == 0) continue;
                total += hits;
                found = norm.Substring(norm.IndexOf("/src/", StringComparison.Ordinal) + 1);
            }
            Assert.Equal(1, total);
            Assert.Equal("src/Core/ItemWorldStampRules.cs", found);
        }

        [Fact]
        public void SoulFood_StampOnlyAtCreation_NotOnTouch()
        {
            string food = Src("src/SoulFoodRuntime.cs");
            string prep = SourceLockKit.ExtractMethodBody(food, "public static bool PrepareSoulFoodInstance(ItemDrop.ItemData item, bool stampMissingTimestamp = false, bool stampWorldUid = false)");
            int guard = prep.IndexOf("if (stampWorldUid) ItemWorldStampRules.Stamp(item.m_customData);", StringComparison.Ordinal);
            Assert.True(guard >= 0, "PrepareSoulFoodInstance 必须按 stampWorldUid 守卫盖章");
            Assert.Equal(2, CountOf(prep, "ItemWorldStampRules.Stamp(item.m_customData);"));
            int firstEnd = guard + "if (stampWorldUid) ItemWorldStampRules.Stamp(item.m_customData);".Length;
            int secondStamp = prep.IndexOf("ItemWorldStampRules.Stamp(item.m_customData);", firstEnd, StringComparison.Ordinal);
            Assert.True(secondStamp > prep.IndexOf("if (stampMissingTimestamp && !snap.HasTimestampMetadata)", StringComparison.Ordinal),
                "第二处盖章必须在调试/测试构造（stampMissingTimestamp）分支内");

            string conjure = SourceLockKit.ExtractMethodBody(food, "public static bool HandleConjureFood(SkillExecutionContext ctx)");
            Assert.Contains("PrepareSoulFoodInstance(item, stampMissingTimestamp: false, stampWorldUid: true);", conjure);
            Assert.Equal(1, CountOf(food, "stampWorldUid: true"));
        }

        [Fact]
        public void SoulboundWeapon_TwoLiteralWritePoints_StampOnly_NoStrongCheck()
        {
            string skill = Src("src/SkillSystem.cs");
            Assert.Equal(2, CountOf(skill, "item.m_customData[\"dd_soulbound\"] = \"1\";"));
            Assert.Equal(2, CountOf(skill, "ItemWorldStampRules.Stamp(item.m_customData);"));
            Assert.Equal(0, CountOf(skill, "ItemWorldStampRules.Check("));
            Assert.Equal(0, CountOf(skill, "ItemWorldStampRules.TryCheck("));
            Assert.Equal(0, CountOf(skill, "WorldStampHost.RejectMessageText(\"weapon\""));
            string absorbBone = SourceLockKit.ExtractMethodBody(skill, "public static bool AbsorbBone(SoulState soul, ItemDrop.ItemData item, out string message)");
            Assert.Contains("WorldStampHost.AllowUse(item.m_customData, \"bone\"", absorbBone);
            Assert.Equal(1, CountOf(skill, "WorldStampHost.AllowUse("));
        }

        // ---------------- 宿主源码锁：三值硬拒接线 ----------------

        [Fact]
        public void Ring_Absorb_And_GroundDrop_RejectBeforeConsume()
        {
            string ring = Src("src/SoulRing.cs");
            string absorb = SourceLockKit.ExtractMethodBody(ring, "public static bool Absorb(Player p, SoulState soul, ItemDrop.ItemData ring)");
            int ringGate = absorb.IndexOf("WorldStampHost.AllowUse(ring.m_customData, \"ring\"", StringComparison.Ordinal);
            Assert.True(ringGate >= 0, "SoulRing.Absorb 缺出生证硬拒门");
            Assert.True(ringGate < absorb.IndexOf("inv.RemoveItem(", StringComparison.Ordinal), "出生证门必须在 RemoveItem 之前");
            Assert.True(ringGate < absorb.IndexOf("StartShock(", StringComparison.Ordinal), "出生证门必须在 StartShock 之前");

            string ground = SourceLockKit.ExtractMethodBody(ring, "private static bool AbsorbGroundDropInner(Player p, SoulState soul, ItemDrop drop)");
            int groundGate = ground.IndexOf("WorldStampHost.AllowUse(drop.m_itemData.m_customData, \"ring\"", StringComparison.Ordinal);
            Assert.True(groundGate >= 0, "AbsorbGroundDropInner 缺出生证硬拒门");
            Assert.True(groundGate < ground.IndexOf("TryBeginOccupy(", StringComparison.Ordinal), "出生证门必须在占用锁之前");
            Assert.True(groundGate < ground.IndexOf("ConsumeAndDestroyGroundDrop(", StringComparison.Ordinal), "出生证门必须在销毁掉落物之前");
        }

        [Fact]
        public void Food_ThreeConsumeGates_WiredToStampHardReject()
        {
            string food = Src("src/SoulFoodRuntime.cs");
            Assert.Equal(3, CountOf(food, "SoulFoodRuntime.AllowConsumeWorldStamp("));
            string canEat = SourceLockKit.ExtractMethodBody(food, "static bool Prefix(Player __instance, ItemDrop.ItemData item, bool showMessages, ref bool __result)");
            Assert.Contains("SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe, showMessages)", canEat);
            int eatIdx = food.IndexOf("public static class PatchSoulFoodEatFood", StringComparison.Ordinal);
            Assert.True(eatIdx > 0);
            string eat = SourceLockKit.ExtractMethodBody(food, "static bool Prefix(Player __instance, ItemDrop.ItemData item, ref bool __result)", eatIdx);
            Assert.Contains("SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe)", eat);
            int consumeIdx = food.IndexOf("public static class PatchSoulFoodCanConsumeItem", StringComparison.Ordinal);
            Assert.True(consumeIdx > 0);
            string consume = SourceLockKit.ExtractMethodBody(food, "static bool Prefix(Player __instance, ItemDrop.ItemData item, ref bool __result)", consumeIdx);
            Assert.Contains("SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe)", consume);
        }

        // ---------------- 宿主源码锁：uid 单源 ＋ 宿主门 ----------------

        [Fact]
        public void GetWorldUID_AcrossSrc_ExactlyOnce_InHostInjectionPoint()
        {
            int total = 0;
            string found = null;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                int hits = CountOf(code, "GetWorldUID()");
                if (hits == 0) continue;
                total += hits;
                found = norm.Substring(norm.IndexOf("/src/", StringComparison.Ordinal) + 1);
            }
            Assert.Equal(1, total);
            Assert.Equal("src/DouluoDalu.cs", found);
            string plugin = Src("src/DouluoDalu.cs");
            Assert.Contains("ItemWorldStampRules.CurrentWorldUidProvider = () => ZNet.instance != null ? ZNet.instance.GetWorldUID() : 0L;", plugin);
        }

        [Fact]
        public void SoulFoodRuntime_DelegatesToItemWorldStampRules_AndFoodKeySingleSource()
        {
            string food = Src("src/SoulFoodRuntime.cs");
            Assert.Equal(0, CountOf(food, "GetWorldUID"));
            string uid = SourceLockKit.ExtractMethodBody(food, "private static long CurrentWorldUid()");
            Assert.Contains("return ItemWorldStampRules.CurrentWorldUid();", uid);
            Assert.Contains("private const string KeyCdWorldUid = WorldProfileFoodKeys.KeyCdWorldUid;", food);
            Assert.Equal(0, CountOf(food, "\"dd_food_cd_world\""));
            string doc = Src("src/Core/WorldProfileDocument.cs");
            Assert.Contains("public const string KeyCdWorldUid = \"dd_food_cd_world\";", doc);
        }

        [Fact]
        public void WorldStampHost_ZeroCatch_NoThreading_SingleJudgementAndAudit()
        {
            string host = Src("src/WorldStampHost.cs");
            Assert.Empty(Regex.Matches(host, @"\bcatch\b"));
            Assert.Equal(0, CountOf(host, "Task.Run"));
            Assert.Equal(0, CountOf(host, "Thread"));
            Assert.Equal(0, CountOf(host, "async"));
            Assert.Equal(0, CountOf(host, "System.Threading"));
            Assert.Contains("ItemWorldStampRules.Check(itemData, worldUid)", host);
            Assert.Contains("ItemWorldStampRules.RejectMessageKey(verdict, itemKind)", host);
            Assert.Contains("ItemWorldStampRules.FormatRejectLog(", host);
            Assert.Contains("ItemWorldStampRules.AuditOpWorldStampReject", host);
            Assert.Contains("AdminAuditLog.Log(", host);
            Assert.Contains("DouluoPlugin.ShowMsg(", host);
            string baseline = File.ReadAllText(Path.Combine(RepoRoot(), "dev", "baselines", "catch_baseline.json"));
            Assert.DoesNotContain("WorldStampHost.cs", baseline);
        }

        // ---------------- B6 返工（merger §三 需改）：魂环封装入口出生证门 ----------------

        [Fact]
        public void PackageGate_InEvaluatePackageRequest_ReadsGroundRingStamp_BeforeWriteRingItemData()
        {
            string ring = Src("src/SoulRing.cs");
            string evaluate = SourceLockKit.ExtractMethodBody(ring, "private static bool EvaluatePackageRequest(");
            string gate = "WorldStampHost.AllowUse(groundDrop.m_itemData.m_customData, \"ring\"";
            Assert.Contains(gate, evaluate);
            int gateAt = ring.IndexOf(gate, StringComparison.Ordinal);
            int writeAt = ring.IndexOf("SoulSaveCodec.WriteRingItemData(sealedItem.m_customData", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && writeAt > 0, "找不到封装门或 WriteRingItemData");
            Assert.True(gateAt < writeAt, "封装出生证门必须位在 WriteRingItemData 重盖之前：gate=" + gateAt + " write=" + writeAt);
            string tryPkg = SourceLockKit.ExtractMethodBody(ring, "public static bool TryPackageGroundRing(Player player, ItemDrop groundDrop)");
            int evalCall = tryPkg.IndexOf("if (!EvaluatePackageRequest(player, groundDrop,", StringComparison.Ordinal);
            int tryWrite = tryPkg.IndexOf("SoulSaveCodec.WriteRingItemData(", StringComparison.Ordinal);
            Assert.True(evalCall >= 0 && tryWrite >= 0 && evalCall < tryWrite, "TryPackageGroundRing 必须先过 EvaluatePackageRequest 再写瓶");
            string remote = SourceLockKit.ExtractMethodBody(ring, "public static bool CanStartRemotePackage(Player player, ItemDrop groundDrop)");
            Assert.Contains("EvaluatePackageRequest(player, groundDrop,", remote);
        }

        [Fact]
        public void PackageGate_Semantics_ForeignAndUnstampedRejected_SameWorldAndVanillaAllowed()
        {
            var foreign = new Dictionary<string, string>();
            WithUid(111L, () => { SoulSaveCodec.WriteRingItemData(foreign, 9999, ""); return 0; });
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(foreign, 111L));
            StampVerdict verdict;
            Assert.False(ItemWorldStampRules.TryCheck(foreign, 222L, out verdict));
            Assert.Equal(StampVerdict.Mismatch, verdict);
            var legacy = new Dictionary<string, string> { { SoulSaveCodec.KeyRingYear, "5000" }, { SoulSaveCodec.KeyItemSchema, "1" } };
            Assert.False(ItemWorldStampRules.TryCheck(legacy, 222L, out verdict));
            Assert.Equal(StampVerdict.Unstamped, verdict);
            var local = new Dictionary<string, string>();
            WithUid(222L, () => { SoulSaveCodec.WriteRingItemData(local, 1000, ""); return 0; });
            Assert.True(ItemWorldStampRules.TryCheck(local, 222L, out verdict));
            Assert.Equal(StampVerdict.Match, verdict);
            Assert.Equal(StampVerdict.Match, ItemWorldStampRules.Check(new Dictionary<string, string> { { "dq", "3" } }, 222L));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
