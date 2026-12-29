using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 夜间批·B1 `wjz no root`（A1）运行时路径锁（堵既有测试盲区）：
    /// 旧缺陷：<c>SkillChannelMatrix.FromV3</c> 对语义全缺省的 channel 也 new 新实例（MovePolicy 缺省 locked），
    /// 而 <c>SkillChannelMatrixRules.ResolveMoveGate</c> 用 <c>ReferenceEquals(matrix, Legacy)</c> 判「未声明」
    /// ⇒ 运行时所有带 extras 的引导计划都掉进「矩阵说了算」，缺省 locked 把 lock_move=0 顶掉 ⇒ W01_A02a 误 root。
    /// 既有 <c>SkillChannelBaselineTests</c> 只覆盖 3 参 <c>TryCompile(row)</c>（extras==null，矩阵本来就是 Legacy）
    /// ⇒ 本文件走 <c>SkillDefV3Migrator.TryCompile(def)</c>（经 SkillDefV3Downcast 捕获 extras，非 null）堵盲区。
    ///
    /// A1 口径（2026-12-16 监工裁定）：channel 语义全缺省 = 未声明 ⇒ Legacy 单例（缺省判定单源
    /// <c>SkillRuntimeExtras.IsDefaultChannel</c>）；<c>ResolveMoveGate</c> 一行不动。
    /// </summary>
    public sealed class SkillChannelMoveGateA1Tests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillDefV3 LoadBuiltin(string skillId)
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库加载失败：" + loaded.Error);
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def != null && string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            Assert.Fail("内置库找不到 " + skillId);
            return null;
        }

        [Fact]
        public void Builtin_W01_A02a_RuntimeExtrasPath_DoesNotRoot()
        {
            SkillDefV3 def = LoadBuiltin("W01_A02a");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), "W01_A02a 编译失败：" + error);

            // 真实运行时路径判据：extras 非 null（旧测试盲区正在这里）。
            Assert.NotNull(plan.Extras);
            Assert.NotNull(plan.Extras.Channel);
            Assert.True(SkillRuntimeExtras.IsDefaultChannel(plan.Extras.Channel), "W01_A02a 的 channel 应为语义全缺省（= 未声明）");
            // FromV3 语义全缺省 ⇒ 必须递回 Legacy 单例（否则 ResolveMoveGate 的引用判据失效）。
            Assert.True(ReferenceEquals(SkillChannelMatrix.Legacy, plan.ChannelMatrix),
                "语义全缺省的 channel 必须归一为 Legacy 单例");

            Assert.False(plan.Delivery.LockMove, "W01_A02a 数据 lock_move 应为 0");
            SkillChannelMovePolicy policy = SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix);
            Assert.Equal(SkillChannelMovePolicy.Free, policy);
            Assert.False(SkillChannelMatrixRules.NeedsRootChannel(policy), "W01_A02a lock_move=0 不得 root（wjz no root 回归锁）");
        }

        [Fact]
        public void ExplicitNonDefaultChannel_StillGovernsMoveGate_OnRuntimePath()
        {
            SkillDefV3 def = LoadBuiltin("W01_A02a");
            SkillPrimitivePlan plan;
            string error;

            // ① 显式 slow（非缺省）⇒ 矩阵说了算：lock_move=0 也让位（既有口径不变）。
            def.Channel = new SkillDefChannelV3 { MovePolicy = "slow", MoveSlowMult = 0.4f };
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan.Extras);
            Assert.False(plan.Delivery.LockMove);
            Assert.Equal(SkillChannelMovePolicy.Slow, SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix));

            // ② 显式 free ⇒ Free（lock_move=1 也不封死，此处用 lock_move=0 的口径只证矩阵生效）。
            def.Channel = new SkillDefChannelV3 { MovePolicy = "free" };
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.Equal(SkillChannelMovePolicy.Free, SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix));

            // ③ 显式 locked 且有任一非缺省字段（Min>0）⇒ 矩阵 Locked 赢 lock_move=0。
            def.Channel = new SkillDefChannelV3 { MovePolicy = "locked", Min = 0.5f };
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.False(plan.Delivery.LockMove);
            Assert.Equal(SkillChannelMovePolicy.Locked, SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix));

            // ④ 只写缺省 locked（其余全缺省）= 未声明 ⇒ 回落 lock_move=0 ⇒ Free（A1 口径）。
            def.Channel = new SkillDefChannelV3 { MovePolicy = "locked" };
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.True(ReferenceEquals(SkillChannelMatrix.Legacy, plan.ChannelMatrix));
            Assert.Equal(SkillChannelMovePolicy.Free, SkillChannelMatrixRules.ResolveMoveGate(plan.Delivery.LockMove, plan.ChannelMatrix));
        }

        [Fact]
        public void BuiltinLibrary_HasNoDeclaredChannel_ThatWouldChangeUnderA1()
        {
            // 停手条件核验（内置库面）：全库不得存在「显式写了非缺省 channel」的定义——
            // 若将来有内置技能故意只写 MovePolicy=locked 而要锁移动，本断言会先红提醒复核 A1 口径。
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库加载失败：" + loaded.Error);
            var offenders = new List<string>();
            int channelHoldCount = 0;
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null) continue;
                if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)) channelHoldCount++;
                if (!SkillRuntimeExtras.IsDefaultChannel(def.Channel)) offenders.Add(def.SkillId ?? "<空id>");
            }
            Assert.True(channelHoldCount > 0, "内置库应含引导行（W01_A02a 等），否则本核验无意义");
            Assert.True(offenders.Count == 0,
                "内置库出现显式非缺省 channel（A1 下行为可能变化，须复核）：" + string.Join(", ", offenders.ToArray()));
        }
    }
}
