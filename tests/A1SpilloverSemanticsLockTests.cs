using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A1 语义外溢（2026-12-16）事实守卫：
    ///   ① 尘 2026-12-16 拍板 (ii) 已实施：适配器对 v4 trigger.move_policy="locked" 显式落 lock_move="1"
    ///      （free / 缺键仍落 "0"；slow/非法值沿用旧口径不落键）⇒ 运行时读锁移动只认字面 "1"（A1 口径）；
    ///   ② 内置库引导行（W01_A02a/W19_A02a）仍是「缺省 channel 对象（MovePolicy=locked）+ lock_move=0」——
    ///      它们 v4 无 move_policy（缺省 free）⇒ 行为与改前完全一致；也是「move_policy=locked ∧ lock_move=0 ⇒ 黄」
    ///      判据会命中内置库、故本批未加该黄码的证据（见 checkpoint-followup-batch.md 第 3 项）。
    /// </summary>
    public sealed class A1SpilloverSemanticsLockTests
    {
        private static string AdaptedJson(string movePolicyFragment)
        {
            return "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_channel_lock\",\"wuhun_id\":\"W01\","
                + "\"name\":\"引导锁移动探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"channel_hold\",\"duration\":6,\"drain_per_sec\":11" + movePolicyFragment + "},"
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
        public void Adapter_LockedMovePolicy_WritesLockMove1_AndRuntimeLocks()
        {
            SkillDefV3 locked = Adapt(AdaptedJson(",\"move_policy\":\"locked\""));
            Assert.Equal("1", locked.DeliveryParams["lock_move"]);
            Assert.True(SkillRuntimeExtras.IsDefaultChannel(locked.Channel), "适配器不写 channel ⇒ 恒为缺省对象");

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(locked, out plan, out error), error);
            Assert.True(plan.Delivery.LockMove, "lock_move=1 ⇒ IsFlagOn=true ⇒ 锁移动");
            SkillChannelMovePolicy policy = SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix);
            Assert.Equal(SkillChannelMovePolicy.Locked, policy);
            Assert.True(SkillChannelMatrixRules.NeedsRootChannel(policy));

            // 对照：free 显式写 lock_move=0 ⇒ Free。
            SkillDefV3 free = Adapt(AdaptedJson(",\"move_policy\":\"free\""));
            Assert.Equal("0", free.DeliveryParams["lock_move"]);
        }

        [Fact]
        public void Builtin_ChannelHoldRow_IsDefaultChannelPlusLockMoveZero()
        {
            string path = System.IO.Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库加载失败：" + loaded.Error);
            int channelRows = 0;
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null || def.DeliveryParams == null) continue;
                if (!def.DeliveryParams.ContainsKey("lock_move")) continue;
                channelRows++;
                // 命中点：channel 是缺省对象（IsDefaultChannel=true，MovePolicy 字面 "locked"）+ lock_move=0。
                Assert.True(SkillRuntimeExtras.IsDefaultChannel(def.Channel));
                Assert.Equal("locked", def.Channel.MovePolicy);
                Assert.Equal("0", def.DeliveryParams["lock_move"]);
            }
            Assert.True(channelRows > 0, "内置库应存在带 lock_move 的引导行（W01_A02a/W19_A02a）");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
