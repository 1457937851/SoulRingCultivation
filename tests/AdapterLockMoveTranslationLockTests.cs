using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 第 3 项第 1 件（尘 2026-12-16 拍板 (ii)）：`ForgeToV3Adapter` 的 v4 `trigger.move_policy` → v3
    /// `delivery_params.lock_move` 翻译锁。
    ///   取值域表（复核既有口径后定）：缺键 ⇒ 缺省 free ⇒ "0"；"free" ⇒ "0"；"locked" ⇒ **"1"（本批修正）**；
    ///   "slow" / 空串 / 大小写变体 / 乱写 ⇒ 沿用旧口径**不落键**（运行时按缺键 IsFlagOn=false = Free）。
    /// </summary>
    public sealed class AdapterLockMoveTranslationLockTests
    {
        private static string JsonWithMovePolicy(string fragment)
        {
            return "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_lock_translate\",\"wuhun_id\":\"W01\","
                + "\"name\":\"锁定翻译探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"channel_hold\",\"duration\":6,\"drain_per_sec\":11" + fragment + "},"
                + "\"delivery\":{\"kind\":\"projectile\",\"projectile\":{\"speed\":24,\"count\":1,\"interval\":0.5}},"
                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1.76\",\"type\":\"slash\"}}]}],"
                + "\"version\":2}";
        }

        private static SkillDefV3 Adapt(string json)
        {
            List<ForgeJsonValue> defs;
            int version;
            string parseError;
            Assert.True(ForgeSkillJson.TryParseLibrary(json, out defs, out version, out parseError), parseError);
            Assert.Single(defs);
            SkillDefV3 def;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(defs[0], out def, out error), error);
            return def;
        }

        [Fact]
        public void MovePolicyValueTable_MapsToLockMove()
        {
            // locked ⇒ 显式 "1"（本批修正）
            Assert.Equal("1", Adapt(JsonWithMovePolicy(",\"move_policy\":\"locked\"")).DeliveryParams["lock_move"]);
            // free ⇒ "0"
            Assert.Equal("0", Adapt(JsonWithMovePolicy(",\"move_policy\":\"free\"")).DeliveryParams["lock_move"]);
            // 缺键 ⇒ 缺省 free ⇒ "0"（缺省行为不变回归锁）
            Assert.Equal("0", Adapt(JsonWithMovePolicy("")).DeliveryParams["lock_move"]);
            // 慢速 / 非法值 ⇒ 沿用既有口径不落键（运行时缺键 = Free）
            Assert.False(Adapt(JsonWithMovePolicy(",\"move_policy\":\"slow\"")).DeliveryParams.ContainsKey("lock_move"));
            Assert.False(Adapt(JsonWithMovePolicy(",\"move_policy\":\"\"")).DeliveryParams.ContainsKey("lock_move"));
            Assert.False(Adapt(JsonWithMovePolicy(",\"move_policy\":\"LOCKED\"")).DeliveryParams.ContainsKey("lock_move"));
            Assert.False(Adapt(JsonWithMovePolicy(",\"move_policy\":\"bogus\"")).DeliveryParams.ContainsKey("lock_move"));
        }

        [Fact]
        public void LockedMovePolicy_EndToEnd_CompilesAndLocksMovement()
        {
            SkillDefV3 locked = Adapt(JsonWithMovePolicy(",\"move_policy\":\"locked\""));
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(locked, out plan, out error), error);
            Assert.True(plan.Delivery.LockMove);
            SkillChannelMovePolicy policy = SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix);
            Assert.Equal(SkillChannelMovePolicy.Locked, policy);
            Assert.True(SkillChannelMatrixRules.NeedsRootChannel(policy), "写了 locked 就必须真锁移动（root）");

            // 缺键/ free 端到端仍自由移动（不回退）。
            SkillDefV3 free = Adapt(JsonWithMovePolicy(""));
            Assert.True(SkillDefV3Migrator.TryCompile(free, out plan, out error), error);
            Assert.False(plan.Delivery.LockMove);
            Assert.Equal(SkillChannelMovePolicy.Free,
                SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix));
        }

        [Fact]
        public void BuiltinLibrary_NoMovePolicy_AndLockMoveDistributionUnchanged()
        {
            // 原始 v4 资产：move_policy 出现 0 次 ⇒ 全走缺省 free ⇒ 改后行为与改前完全一致。
            string v4Raw = File.ReadAllText(Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]),
                new UTF8Encoding(false));
            Assert.Equal(0, CountOf(v4Raw, "move_policy"));

            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库加载失败：" + loaded.Error);
            Assert.Equal(1562, loaded.Defs.Count);

            var withLockMove = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null || def.DeliveryParams == null) continue;
                if (!def.DeliveryParams.ContainsKey("lock_move")) continue;
                withLockMove.Add(def.SkillId);
                Assert.Equal("0", def.DeliveryParams["lock_move"]);   // 全为缺省 free 注入的 0，无 "1"
            }
            Assert.Equal(new[] { "W01_A02a", "W19_A02a" }, new List<string>(withLockMove));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
