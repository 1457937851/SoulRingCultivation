using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B9 host source locks: food sub-object wiring (server apply / sync+ack carry / strong ack preserves
    // local food cooldowns / server-local food sync), id reconciliation A wiring, O10 host pass-through.
    [Collection("StaticRuntimeState")]
    public sealed class WorldStoreB9HostLockTests
    {
        private const string RtFile = "WorldMutationRuntime.cs";

        [Fact]
        public void NewCoreFiles_ZeroCatch_ZeroThreading_NotInBaseline()
        {
            string food = Stripped("src", "Core", "WorldFoodProfileRules.cs");
            string reconcile = Stripped("src", "Core", "SubmitReconcileRules.cs");
            Assert.Empty(Regex.Matches(food, @"\bcatch\b"));
            Assert.Empty(Regex.Matches(reconcile, @"\bcatch\b"));
            foreach (string code in new[] { food, reconcile })
            {
                Assert.Equal(0, CountOf(code, "Task.Run"));
                Assert.Equal(0, CountOf(code, "Thread"));
                Assert.Equal(0, CountOf(code, "async"));
                Assert.Equal(0, CountOf(code, "System.Threading"));
            }
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("WorldFoodProfileRules.cs", baseline);
            Assert.DoesNotContain("SubmitReconcileRules.cs", baseline);
            Assert.Empty(Regex.Matches(Stripped("src", RtFile), @"\bcatch\b"));
            Assert.Empty(Regex.Matches(Stripped("src", "Core", "WorldMutationProtocolRules.cs"), @"\bcatch\b"));
        }

        [Fact]
        public void Server_Mutation_AppliesFoodSubObject_AndCarriesFoodInAckAndSync()
        {
            string rt = Stripped("src", RtFile);
            string on = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutation(long sender, ZPackage pkg)");
            Assert.Contains("if (entry.Food == null) entry.Food = new Dictionary<string, string>(StringComparer.Ordinal);", on);
            // [规格同步 · 2026-12-23 成长路线B2] Apply 由 5 参扩成 6 参（追传 entry.Growth，spec §2.4）；断言仍逐字 Contains。
            Assert.Contains("WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits)", on);
            int apply = on.IndexOf("WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits)", StringComparison.Ordinal);
            int encode = on.IndexOf("SoulSaveCodec.Encode(data, entry.Data, persistCd);", StringComparison.Ordinal);
            // [规格同步 · 2026-12-23 成长路线B2] ack 追传 growthJson（第 8 参）。
            int ack = on.IndexOf("SendMutationAck(sender, reqId, true, WorldMutationErrorCode.None, \"\", profileJson, foodJson, growthJson);", StringComparison.Ordinal);
            Assert.True(apply > 0 && encode > apply && ack > encode, "food op applies before encode/ack");
            Assert.Contains("string foodJson = WorldMutationWire.SerializeStringMap(entry.Food);", on);
            // [规格同步 · 2026-12-23 成长路线B2] growth 子对象随 ack 下发。
            Assert.Contains("if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);", on);
            Assert.Contains("string growthJson = WorldMutationWire.SerializeStringMap(entry.Growth);", on);
            string syncOk = SourceLockKit.ExtractMethodBody(rt, "private static void SendProfileSyncOk(long target, long reqId, string json, string foodJson, string growthJson)");
            Assert.Contains("reply.Write(foodJson ?? \"\");", syncOk);
            Assert.Contains("reply.Write(growthJson ?? \"\");", syncOk);
            string req = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcProfileRequest(long sender, ZPackage pkg)");
            Assert.Contains("WorldMutationWire.SerializeStringMap(entry.Food)", req);
            Assert.Contains("WorldMutationWire.SerializeStringMap(entry.Growth)", req);
        }

        [Fact]
        public void Client_FoodSync_FullOnProfileSync_PreserveCooldownOnStrongAckAndRollback()
        {
            string rt = Stripped("src", RtFile);
            string sync = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyProfileSyncOk(Dictionary<string, string> data, Dictionary<string, string> food, Dictionary<string, string> growth)");
            int applyAt = sync.IndexOf("ApplyAuthoritativeToLocal(s_lastAuthoritative,", StringComparison.Ordinal);
            int purgeAt = sync.IndexOf("PurgeClientCharacterSide();", StringComparison.Ordinal);
            int foodAt = sync.IndexOf("ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, false);", StringComparison.Ordinal);
            Assert.True(applyAt > 0 && purgeAt > applyAt && foodAt > purgeAt,
                "profile sync order: apply soul -> purge legacy character side -> apply food sub-object (full)");
            // [规格同步 · 2026-12-23 成长路线B2] growth 快照在 food 之后全量投影到客机本地会话（与 food 对称）。
            int growthAt = sync.IndexOf("ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);", StringComparison.Ordinal);
            Assert.True(growthAt > foodAt, "profile sync order: food -> growth snapshot applied");
            string ack = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutationAck(long sender, ZPackage pkg)");
            Assert.Contains("string foodJson = pkg.ReadString() ?? \"\";", ack);
            Assert.Contains("string growthJson = pkg.ReadString() ?? \"\";", ack);
            Assert.Contains("ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, WorldMutationClientRules.ShouldPreserveRuntimeState(false));", ack);
            Assert.Contains("ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);", ack);
            string rollback = SourceLockKit.ExtractMethodBody(rt, "private static void RollbackToAuthoritative()");
            Assert.Contains("ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, WorldMutationClientRules.ShouldPreserveRuntimeState(false));", rollback);
            Assert.Contains("ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);", rollback);
            Assert.Contains("WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, s_lastAuthoritativeGrowth);", rollback);
            string applyFood = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyAuthoritativeFoodToLocal(Dictionary<string, string> food, bool preserveCooldowns)");
            Assert.Contains("WorldFoodProfileRules.ApplyToCustomData(p.m_customData, food, preserveCooldowns);", applyFood);
        }

        [Fact]
        public void Client_PollAndWeakReport_And_ServerLocalTick_And_HostEnsureFoodRestore()
        {
            string rt = Stripped("src", RtFile);
            string tick = SourceLockKit.ExtractMethodBody(rt, "public static void TickClient(SoulState localSoul, float now)");
            int poll = tick.IndexOf("PollClientFoodDiff();", StringComparison.Ordinal);
            int sweep = tick.IndexOf("SweepExpired(now);", StringComparison.Ordinal);
            Assert.True(poll > 0 && sweep > poll, "client tick polls food diff before sweep/weak report");
            string weak = SourceLockKit.ExtractMethodBody(rt, "private static void WeakReport(SoulState localSoul, long serverPeerId, float now)");
            Assert.Contains("WorldMutationOps.OpSetFoodCooldowns, foodParam, true", weak);
            Assert.Contains("WorldFoodProfileRules.CooldownsOnly(foodSnap)", weak);
            string pollBody = SourceLockKit.ExtractMethodBody(rt, "private static void PollClientFoodDiff()");
            Assert.Contains("WorldMutationDiffRules.DeriveFoodIntents(s_lastObservedFood, current)", pollBody);
            Assert.Contains("if (intents[i] != null && !intents[i].Weak) s_strongQueue.Enqueue(intents[i]);", pollBody);
            Assert.Contains("StartNextStrong();", pollBody);
            string serverFood = SourceLockKit.ExtractMethodBody(rt, "public static void TickServerFood()");
            Assert.Contains("WorldProfileStore.FindProfile(key)", serverFood);
            Assert.Contains("WorldFoodProfileRules.ExtractFromCustomData(p.m_customData)", serverFood);
            Assert.Contains("WorldFoodProfileRules.CopyInto(entry.Food, current);", serverFood);
            Assert.Contains("WorldProfileStore.MarkProfileDirty(key);", serverFood);
            string profileRt = Stripped("src", "WorldProfileRuntime.cs");
            string profileTick = SourceLockKit.ExtractMethodBody(profileRt, "public static void Tick(SoulState localSoul)");
            int serverFoodCall = profileTick.IndexOf("WorldMutationRuntime.TickServerFood();", StringComparison.Ordinal);
            int pendingGate = profileTick.IndexOf("if (!WorldProfileStore.HasPendingWrites) return;", StringComparison.Ordinal);
            Assert.True(serverFoodCall > 0 && pendingGate > serverFoodCall, "TickServerFood runs before pending-writes early return");
            // F-5(c)（issue 28 / D37）：旧「宿主零 m_customData」不变式只开一个口子——专用服回落写点
            // SaveLegacyCharacterSideFallback（见 WorldProfileRuntimeLockTests / WorldStoreF34MiniLockTests 的精确锁；
            // WorldProfileRuntime.cs 内其余方法仍零 m_customData）。
            string profileFallback = SourceLockKit.ExtractMethodBody(profileRt, "private static void SaveLegacyCharacterSideFallback(SoulState s)");
            Assert.Equal(CountOf(profileFallback, "m_customData"), CountOf(profileRt, "m_customData"));
            string plugin = Stripped("src", "DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            int purgeAt = ensure.IndexOf("LegacyCharacterPurgeRules.MarkPurged(p.m_customData);", StringComparison.Ordinal);
            int foodRestore = ensure.IndexOf("WorldFoodProfileRules.ApplyToCustomData(p.m_customData, profileEntry.Food, false);", StringComparison.Ordinal);
            Assert.True(purgeAt > 0 && foodRestore > purgeAt, "host Ensure restores profileEntry.Food after legacy purge");
        }

        [Fact]
        public void IdReconcileHost_GuardWriteGateOrder_NoNewCatch_NoDefHashTouch()
        {
            string reg = Stripped("src", "SkillRegistrySyncRuntime.cs");
            Assert.Contains("private static string s_submitOriginalId;", reg);
            string submit = SourceLockKit.ExtractMethodBody(reg, "public static bool SubmitDefinition(SkillDefV3 def)");
            Assert.Contains("s_submitOriginalId = def.SkillId ?? \"\";", submit);
            string accepted = SourceLockKit.ExtractMethodBody(reg, "private static void HandleSubmitAccepted(ZPackage pkg)");
            Assert.Contains("SkillDefV3 submittedDef = s_lastSubmitDef;", accepted);
            Assert.Contains("string originalId = s_submitOriginalId;", accepted);
            int capture = accepted.IndexOf("string originalId = s_submitOriginalId;", StringComparison.Ordinal);
            int clearPending = accepted.IndexOf("s_lastSubmitDef = null;", StringComparison.Ordinal);
            int reconcileCall = accepted.IndexOf("ReconcileLocalLibraryAfterAccepted(originalId, skillId, submittedDef);", StringComparison.Ordinal);
            int resync = accepted.IndexOf("RequestImmediateResync();", StringComparison.Ordinal);
            Assert.True(capture > 0 && clearPending > capture && reconcileCall > clearPending && resync > reconcileCall,
                "accepted: capture A/pending -> clear -> reconcile -> resync");
            string rec = SourceLockKit.ExtractMethodBody(reg, "private static void ReconcileLocalLibraryAfterAccepted(string originalId, string acceptedId, SkillDefV3 submittedDef)");
            Assert.Empty(Regex.Matches(rec, @"\bcatch\b"));
            int guard = rec.IndexOf("SubmitReconcileRules.ShouldAttempt(", StringComparison.Ordinal);
            int gate = rec.IndexOf("SkillRegistryWriteService.ApplyLocalLibraryChange(SubmitReconcileRules.ActionZh", StringComparison.Ordinal);
            Assert.True(guard > 0 && gate > guard, "staleness/reroll guard before write gate");
            Assert.Contains("}, true);", rec);
            int findOld = rec.IndexOf("SkillForgeLibraryStore.Find(originalId)", StringComparison.Ordinal);
            int findNew = rec.IndexOf("SkillForgeLibraryStore.Find(acceptedId)", StringComparison.Ordinal);
            int decide = rec.IndexOf("SubmitReconcileRules.Decide(", StringComparison.Ordinal);
            int delete = rec.IndexOf("SkillForgeLibraryStore.Delete(originalId);", StringComparison.Ordinal);
            int save = rec.IndexOf("SkillForgeLibraryStore.Save(submittedDef);", StringComparison.Ordinal);
            Assert.True(findOld > 0 && findNew > findOld && decide > findNew && delete > decide && save > delete,
                "single delegate order: Find(A) -> Find(B) -> Decide -> Delete(A) -> Save(B)");
            int renameBranch = rec.IndexOf("if (action == SubmitReconcileAction.RenameOldToAccepted)", StringComparison.Ordinal);
            Assert.True(renameBranch > 0 && save > renameBranch, "Save(B) only inside RenameOldToAccepted branch");
            Assert.DoesNotContain("ComputeDefHash", rec);
            Assert.DoesNotContain("DefHash =", rec);
        }

        [Fact]
        public void O10_HostProfilesLine_PassesRingYearsAndBoneYears()
        {
            string host = Stripped("src", "WorldAdminCommandHost.cs");
            string profiles = SourceLockKit.ExtractMethodBody(host, "public static List<string> BuildProfilesLines()");
            Assert.Contains("data.RingYearsCsv", profiles);
            Assert.Contains("WorldAdminManageRules.FormatBoneYears(data.Bones)", profiles);
            Assert.Contains("FormatProfileLine(ordinal, e.Key, WorldIdentityHost.MaskToken(e.Token),", profiles);
            Assert.Contains("ringYears, boneYears", profiles);
            string manage = Stripped("src", "Core", "WorldAdminManageRules.cs");
            string line = SourceLockKit.ExtractMethodBody(manage, "public static string FormatProfileLine(int ordinal, string key, string maskedToken, bool trusted,");
            Assert.Contains("\" ringYears=\" + hasRingYears", line);
            Assert.Contains("\" boneYears=\" + hasBoneYears", line);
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

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts).Replace("\r\n", "\n"));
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
