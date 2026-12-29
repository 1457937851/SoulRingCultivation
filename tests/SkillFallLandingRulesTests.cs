using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 3 · S1 · P1-16：天降武器落点跟踪（`fall=1` + 主目标）的**纯规则**锁（5 例）。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §2.6（T1-T5）/ §6 用例清单。
    /// 口径（单源 `SkillFallLandingRules`，宿主 `DdPrimitiveProjectile.TrackFallLanding` 是唯一调用方）：
    ///  · 有目标且存活且在锁定半径内 ⇒ 跟随；否则**冻结最后有效落点**（不追尸体、不追出图）；
    ///  · 落点只改水平 x/z，y 恒取地面吸附（`Resolve` 的 y 只来自 aimGround，不吃目标高度）。
    /// 回归订正（R2）：`DdVec3.Zero` / `IsSphereQuery` 是本批**不动**的正确代码（gap 原登记已订正），
    /// 本文件也不对它们做任何断言（防后人把订正又改回去）。
    /// </summary>
    public sealed class SkillFallLandingRulesTests
    {
        /// <summary>T4：无目标 ⇒ 不跟随，落点原样（旧行为：出生帧冻结的 SnapToGroundBelow(AimPoint)）。</summary>
        [Fact]
        public void NoTarget_FreezesAim()
        {
            var aim = new DdVec3(10f, 2f, -3f);
            var target = new DdVec3(50f, 9f, 50f);
            Assert.False(SkillFallLandingRules.ShouldFollow(false, true, 0f, 20f));
            DdVec3 got = SkillFallLandingRules.Resolve(aim, target, false);
            Assert.Equal(aim.X, got.X);
            Assert.Equal(aim.Y, got.Y);
            Assert.Equal(aim.Z, got.Z);
        }

        /// <summary>T1+T2：存活目标 ⇒ 跟随；落点 = 目标水平位置（Y 取地面）；maxLock=0 = 不限。</summary>
        [Fact]
        public void TargetAlive_Follows()
        {
            Assert.True(SkillFallLandingRules.ShouldFollow(true, true, 4f, 20f));
            Assert.True(SkillFallLandingRules.ShouldFollow(true, true, 999f, 0f));   // 0 = 不限（targeting.range 哨兵）

            var aim = new DdVec3(0f, 2.5f, 0f);
            var moved = new DdVec3(4f, 8f, 1f);
            DdVec3 got = SkillFallLandingRules.Resolve(aim, moved, true);
            Assert.Equal(4f, got.X);      // 水平跟到怪当时的位置
            Assert.Equal(1f, got.Z);
            Assert.Equal(2.5f, got.Y);    // 竖直仍取地面吸附（不吃目标高度 8）

            // 源码锁：ShouldFollow 在宿主只有一处消费（落点跟踪唯一调用点；禁第二份判据）。
            string host = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Equal(1, CountOf(host, "SkillFallLandingRules.ShouldFollow("));
        }

        /// <summary>T3：目标死亡 ⇒ 冻结最后有效落点（不追尸体）。</summary>
        [Fact]
        public void TargetDead_FreezesLast()
        {
            Assert.False(SkillFallLandingRules.ShouldFollow(true, false, 0f, 20f));
            // 死亡与「有目标」两维独立：只要 alive=false 就不跟随（半径内也不行）。
            Assert.False(SkillFallLandingRules.ShouldFollow(true, false, 1f, 0f));
        }

        /// <summary>T3：超出锁定半径 ⇒ 冻结（边界 20.0 允许、20.1 拒绝，判据是严格大于）。</summary>
        [Fact]
        public void BeyondLock_Freezes()
        {
            Assert.True(SkillFallLandingRules.ShouldFollow(true, true, 20f, 20f));
            Assert.False(SkillFallLandingRules.ShouldFollow(true, true, 20.1f, 20f));
            Assert.True(SkillFallLandingRules.ShouldFollow(true, true, -1f, 20f));   // 负距离（脏值）不误判
        }

        /// <summary>
        /// T2 竖直口径：Resolve 的 y 只来自 aimGround（地面吸附结果），目标飞在天上也不会把落点抬高。
        /// 同例带源码锁：全局瞄准单源 `SkillProjectiles.AimPoint` 不得被塞进跟踪（防把「跟目标」泄漏到所有技能）。
        /// </summary>
        [Fact]
        public void Resolve_KeepsGroundY()
        {
            var ground = new DdVec3(1f, 3.5f, 2f);
            var flying = new DdVec3(7f, 99f, 8f);
            DdVec3 got = SkillFallLandingRules.Resolve(ground, flying, true);
            Assert.Equal(3.5f, got.Y);
            Assert.Equal(7f, got.X);
            Assert.Equal(8f, got.Z);

            // Resolve(follow:false) 必须逐字段原样返回（冻结语义，不做任何“近似”）。
            DdVec3 frozen = SkillFallLandingRules.Resolve(ground, flying, false);
            Assert.Equal(ground.X, frozen.X);
            Assert.Equal(ground.Y, frozen.Y);
            Assert.Equal(ground.Z, frozen.Z);

            string aimSource = ReadSource("src", "SkillProjectiles.cs");
            Assert.Equal(0, CountOf(aimSource, "_fallTarget"));
            Assert.Equal(0, CountOf(aimSource, "SkillFallLandingRules"));
            // 竖直口径未换：SpawnVolley 的 falling 分支仍用 SnapToGroundBelow(ctx.AimPoint) 起步。
            string host = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Equal(1, CountOf(host, "SnapToGroundBelow(ctx.AimPoint, FallSnapLift, FallSnapDrop)"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
