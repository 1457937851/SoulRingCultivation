using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-4（武器朝向 −90 + 友方追加）xUnit 锁面。
    ///
    /// tests 只引用 Core，Unity 侧挂载（<c>SkillProjectiles</c>）与宿主执行器（<c>SkillPayloadExecutor</c>）
    /// 进不了测试进程，所以「角度来源 / 施加轴 / 骨墙不共用 / 追加不替换 / 兜底提示」一律用
    /// **纯规则真跑 + 源码文本锁**钉住（先例：BoneWallVanillaVisualTests / HookZoneActivityFeedingLockTests）。
    ///
    /// 锁面：
    ///   A1 朝向角单源：OrientationFixOf(weapon) = −90 / vanilla = 0 / crescent = null / 未登记 = null；
    ///   A2 施加点：holder localRotation 只在传值时绕本地 X 转校正角，未传 = identity；
    ///   A3 武器路径取 OrientationFixOf(KindWeapon)（禁硬编码 −90 字面量）；投射物路径不传；
    ///   A4 骨墙单件 CloneVanillaVisualTo **不共用**校正（identity + 零 OrientationFixOf 引用）；
    ///   B1 合并规则真跑：AppendDistinct 追加/去重/保序/null 安全（不是「整份替换」）；
    ///   B2 执行器：选区友方追加（两处 AppendDistinct）、无 targeting 形态门、兜底 ShowMsg 走节流；
    ///   B3 节流规则真跑：同技窗口内抑制 / 换技放行 / 窗口过期放行 / NaN 放行。
    /// </summary>
    public sealed class ForgeW4c4FacingAllyLockTests
    {
        private const string ProjectilesFile = "src/SkillProjectiles.cs";
        private const string ExecutorFile = "src/SkillPayloadExecutor.cs";

        // ============================================================================================
        // A1：朝向角单源
        // ============================================================================================

        [Fact]
        public void LockA1_OrientationFix_IsSingleSourcedPerFamily()
        {
            Assert.Equal(-90f, ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindWeapon).Value);
            Assert.Equal(0f, ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindVanilla).Value);
            Assert.Null(ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindCrescent));
            Assert.Null(ForgeShapeCatalog.OrientationFixOf("no_such_kind"));
            Assert.Null(ForgeShapeCatalog.OrientationFixOf(null));

            // 78 条武器全部 −90（族内无例外；特例校正角端内目检后按设计 §33.3 甲补登记）
            foreach (ForgeShapeEntry e in ForgeShapeCatalog.OfKind(ForgeShapeCatalog.KindWeapon))
            {
                Assert.Equal(-90f, e.OrientationFixDeg.Value);
            }
        }

        // ============================================================================================
        // A2 / A3：施加点与武器路径
        // ============================================================================================

        [Fact]
        public void LockA2_HolderAppliesFixAroundLocalX_AndIdentityWhenAbsent()
        {
            string body = SourceLockKit.ExtractMethodBody(
                Read(ProjectilesFile),
                "private static bool AttachWhitelistedVisual(Transform parent, string prefabName, Color color, string missingMessage, bool includeVfx, float? orientationFixDegX = null)");

            // 传值 ⇒ 绕本地 X 的校正（+Y 剑尖对齐 +Z 飞行方向）；未传 ⇒ identity（原版投射物零变化）
            Assert.Contains("orientationFixDegX.HasValue", body, StringComparison.Ordinal);
            Assert.Contains("Quaternion.Euler(orientationFixDegX.Value, 0f, 0f)", body, StringComparison.Ordinal);
            Assert.Contains("Quaternion.identity", body, StringComparison.Ordinal);
            // 缩放仍然不在挂载里设（防平方倍率，refine#2 P0 契约不动）
            Assert.DoesNotContain("localScale", body);
        }

        [Fact]
        public void LockA3_WeaponPathTakesFixFromCatalog_ProjectilePathPassesNone()
        {
            string src = Read(ProjectilesFile);

            string weapon = SourceLockKit.ExtractMethodBody(src, "public static bool AttachVanillaWeaponVisual(Transform parent, string weaponPrefab, Color color)");
            // 角度只许来自目录单源（禁在调用方另写 −90 字面量）
            Assert.Contains("ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindWeapon)", weapon, StringComparison.Ordinal);
            Assert.Contains("includeVfx: false", weapon, StringComparison.Ordinal);
            Assert.DoesNotContain("-90f", weapon);
            Assert.DoesNotContain("Euler(", weapon);

            string projectile = SourceLockKit.ExtractMethodBody(src, "public static bool AttachVanillaProjectileVisual(Transform parent, string prefabName, Color color)");
            // 原版投射物模型自带 +Z 前向 ⇒ 不传校正（设计 §33.2 表）
            Assert.DoesNotContain("orientationFixDegX", projectile, StringComparison.Ordinal);
            Assert.Contains("includeVfx: true", projectile, StringComparison.Ordinal);

            // 全文件只有施加点那一处 Euler 用到校正参数（别处禁止复制第二份）
            Assert.Equal(1, Count(src, "Quaternion.Euler(orientationFixDegX.Value"));
        }

        [Fact]
        public void LockA4_BoneWallSinglePieceDoesNotShareTheWeaponFix()
        {
            string body = SourceLockKit.ExtractMethodBody(
                Read(ProjectilesFile),
                "public static GameObject CloneVanillaVisualTo(Transform parent, string prefabName, Color color)");

            // 骨墙单件自有朝向：不改参数、不引目录角（防「顺手统一」把骨件转歪）
            Assert.DoesNotContain("OrientationFixOf", body, StringComparison.Ordinal);
            Assert.DoesNotContain("orientationFixDegX", body, StringComparison.Ordinal);
            Assert.Contains("holder.transform.localRotation = Quaternion.identity;", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // B1：追加合并规则（真跑）
        // ============================================================================================

        [Fact]
        public void LockB1_AppendDistinct_AppendsInsteadOfReplacing()
        {
            var result = new List<string> { "sphereA", "sphereB" };
            SkillAllyRecipientRules.AppendDistinct(result, new[] { "selectedA", "sphereB", null, "selectedB" });

            // 追加：选区友方进名单（不是把半径结果整份替换掉）；重复项去重；null 跳过；保序
            Assert.Equal(new[] { "sphereA", "sphereB", "selectedA", "selectedB" }, result);
        }

        [Fact]
        public void LockB1_AppendDistinct_IsNullSafe_AndKeepsExistingOrder()
        {
            var result = new List<string> { "only" };
            SkillAllyRecipientRules.AppendDistinct<string>(result, null);
            SkillAllyRecipientRules.AppendDistinct<string>(null, new[] { "x" });
            Assert.Equal(new[] { "only" }, result);

            var empty = new List<string>();
            SkillAllyRecipientRules.AppendDistinct(empty, new[] { "a", "a", "b" });
            Assert.Equal(new[] { "a", "b" }, empty);
        }

        // ============================================================================================
        // B2：执行器接线（源码锁）
        // ============================================================================================

        [Fact]
        public void LockB2_FriendlyResolverAppendsSelectedTargets_WithoutTargetingGate()
        {
            string body = SourceLockKit.ExtractMethodBody(
                Read(ExecutorFile),
                "private static List<Player> ResolveFriendlyPlayers(");

            // 两处 AppendDistinct：① 半径查询结果 ② 选区友方（旧版是「半径有值就整份替换」）
            Assert.Equal(2, Count(body, "SkillAllyRecipientRules.AppendDistinct("));
            Assert.Contains("FriendlyPlayersOf(ctx.Caster, sphere.FriendlyCharacters)", body, StringComparison.Ordinal);
            Assert.Contains("AppendDistinct(result, selected)", body, StringComparison.Ordinal);

            // 去 targeting 形态限制（旧版的 else-if 门必须消失；兜底的 `!= AlliesRadius` 判据不属于此门）
            Assert.DoesNotContain("Targeting.Kind == SkillTargeting.AlliesRadius", body, StringComparison.Ordinal);
            Assert.DoesNotContain("== SkillTargeting.Self", body, StringComparison.Ordinal);

            // 兜底：把自己放进名单，并给一次（节流后的）HUD 提示
            Assert.Contains("result.Add(ctx.Caster);", body, StringComparison.Ordinal);
            Assert.Contains("NotifyFriendlyFallback(ctx);", body, StringComparison.Ordinal);

            string notify = SourceLockKit.ExtractMethodBody(Read(ExecutorFile), "private static void NotifyFriendlyFallback(SkillExecutionContext ctx)");
            Assert.Contains("SkillAllyRecipientRules.ShouldSuppressFallbackNotice(", notify, StringComparison.Ordinal);
            Assert.Contains("DouluoPlugin.ShowMsg(", notify, StringComparison.Ordinal);
        }

        // ============================================================================================
        // B3：兜底提示节流（真跑）
        // ============================================================================================

        [Fact]
        public void LockB3_FallbackNoticeThrottle_SameSkillWithinWindowIsSuppressed()
        {
            Assert.True(SkillAllyRecipientRules.ShouldSuppressFallbackNotice(10f, 9.5f, "W07_A08a", "W07_A08a"));
            Assert.False(SkillAllyRecipientRules.ShouldSuppressFallbackNotice(10f, 9.5f, "W03_A08a", "W07_A08a"));
            Assert.False(SkillAllyRecipientRules.ShouldSuppressFallbackNotice(12f, 9.5f, "W07_A08a", "W07_A08a"));
            Assert.False(SkillAllyRecipientRules.ShouldSuppressFallbackNotice(10f, float.NegativeInfinity, "W07_A08a", ""));
            Assert.False(SkillAllyRecipientRules.ShouldSuppressFallbackNotice(float.NaN, 9.5f, "W07_A08a", "W07_A08a"));
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static int Count(string text, string needle)
        {
            Assert.NotNull(text);
            int count = 0, at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string Read(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
