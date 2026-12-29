using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S14 / A03 止血（2026-12-17 尘拍板 · D18 方案乙：改代码门控、不动数据）：
    ///   · cone 贴地扇形（DdConeSweepVfx）：targeting==EnemyCone 才画；5 条龙息/践踏表现行 key 豁免；其余错配继承不画。
    ///   · shield 竖弧墙（DdShieldVfx）：恒不画（尘拍全删 72 条，含 28 条盾/甲 + 7 条边界）。
    /// 纯规则走 Core 直测；宿主两分支接线与「SpawnPresentationVfx 无新增提前 return」走源码锁。
    /// </summary>
    public sealed class PresentationVfxGateTests
    {
        private static readonly string[] ExemptKeysExpected =
        {
            "B05_A01", "S04_A01", "S04_A04", "S07_A01", "S02_A06"
        };

        // ============================================================================================
        // ① 纯规则：cone
        // ============================================================================================

        [Theory]
        [InlineData("W01_A03")]      // 剥后缀错配命中 cone 的普通表现行
        [InlineData("B19_A02")]
        [InlineData("")]
        [InlineData(null)]
        public void ShouldDrawCone_EnemyCone_AlwaysTrue(string key)
        {
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.EnemyCone));
        }

        [Theory]
        [InlineData(SkillTargeting.Self)]
        [InlineData(SkillTargeting.AlliesRadius)]
        [InlineData(SkillTargeting.EnemyCircleSelf)]
        [InlineData(SkillTargeting.EnemyCirclePoint)]
        [InlineData(SkillTargeting.EnemyLine)]
        [InlineData(SkillTargeting.WorldTerrain)]
        [InlineData(SkillTargeting.None)]
        public void ShouldDrawCone_NonEnemyCone_NonExemptKey_False(SkillTargeting targeting)
        {
            // [规格同步 · 2026-12-22 预设按形状重配] EnemyFrontSingle 已从本组推出：ShouldDrawCone 现放行 EnemyFrontSingle
            // （重配后 cone 预设只出现在 enemy_cone / enemy_front_single；见下方 ShouldDrawCone_EnemyFrontSingle_AlwaysTrue）。
            Assert.False(PresentationVfxGateRules.ShouldDrawCone("W01_A03", targeting));
            Assert.False(PresentationVfxGateRules.ShouldDrawCone("B19_A02", targeting));
            Assert.False(PresentationVfxGateRules.ShouldDrawCone("", targeting));
            Assert.False(PresentationVfxGateRules.ShouldDrawCone(null, targeting));
        }

        // [规格同步 · 2026-12-22 预设按形状重配] 新增：EnemyFrontSingle（单目标正面技）放行锥形闪。
        [Theory]
        [InlineData("W07_A01")]
        [InlineData("")]
        [InlineData(null)]
        public void ShouldDrawCone_EnemyFrontSingle_AlwaysTrue(string key)
        {
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.EnemyFrontSingle));
        }

        [Theory]
        [InlineData("B05_A01")]
        [InlineData("S04_A01")]
        [InlineData("S04_A04")]
        [InlineData("S07_A01")]
        [InlineData("S02_A06")]
        public void ShouldDrawCone_ExemptKeys_True_EvenWhenTargetingIsNotCone(string key)
        {
            Assert.True(PresentationVfxGateRules.IsConeExempt(key));
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.Self));
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.EnemyCirclePoint));
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.None));
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, SkillTargeting.EnemyCone));
        }

        [Fact]
        public void ShouldDrawCone_ExemptKeys_CaseInsensitive_AndListIsExactlyFive()
        {
            Assert.Equal(PresentationVfxGateRules.ConeExemptCount, PresentationVfxGateRules.ConeExemptPresentationKeys.Count);
            Assert.Equal(5, PresentationVfxGateRules.ConeExemptPresentationKeys.Count);
            Assert.Equal(ExemptKeysExpected, new List<string>(PresentationVfxGateRules.ConeExemptPresentationKeys));
            Assert.True(PresentationVfxGateRules.ShouldDrawCone("s04_a04", SkillTargeting.Self));
        }

        [Fact]
        public void ResolvePresentationKey_DirectHit_Wins()
        {
            var rows = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "S04_A04", "S04_A04a" };
            Assert.Equal("S04_A04a", PresentationVfxGateRules.ResolvePresentationKey("S04_A04a", rows.Contains));
        }

        [Theory]
        [InlineData("B05_A01a", "B05_A01")]
        [InlineData("S04_A01a", "S04_A01")]
        [InlineData("S04_A04a", "S04_A04")]
        [InlineData("S07_A01a", "S07_A01")]
        [InlineData("S02_A06a", "S02_A06")]
        public void VariantSkill_StrippedToExemptRow_StillDrawsCone(string variantId, string rowKey)
        {
            // 表现表只有不带后缀的旧行 key；变体技能剥后缀落到豁免行 ⇒ 同豁免
            var rows = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rowKey };
            string resolved = PresentationVfxGateRules.ResolvePresentationKey(variantId, rows.Contains);
            Assert.Equal(rowKey, resolved);
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(resolved, SkillTargeting.Self));
        }

        [Fact]
        public void ResolvePresentationKey_NoRowHit_IsEmpty_AndDoesNotDrawCone()
        {
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string resolved = PresentationVfxGateRules.ResolvePresentationKey("SHARED_TAUNT", empty.Contains);
            Assert.Equal("", resolved);
            Assert.False(PresentationVfxGateRules.ShouldDrawCone(resolved, SkillTargeting.EnemyCircleSelf));
            Assert.Equal("", PresentationVfxGateRules.ResolvePresentationKey("", empty.Contains));
            Assert.Equal("", PresentationVfxGateRules.ResolvePresentationKey(null, empty.Contains));
            Assert.Equal("", PresentationVfxGateRules.ResolvePresentationKey("W01_A01a", null));
        }

        // ============================================================================================
        // ② 纯规则：shield 恒不画（尘拍全删）
        // ============================================================================================

        [Theory]
        [InlineData("W18_A01", SkillTargeting.EnemyCone)]
        [InlineData("B05_A09", SkillTargeting.Self)]
        [InlineData("W22_A08", SkillTargeting.Self)]
        [InlineData("S08_A09", SkillTargeting.EnemyCirclePoint)]
        [InlineData("S03_A05", SkillTargeting.Self)]
        [InlineData("", SkillTargeting.None)]
        [InlineData(null, SkillTargeting.None)]
        public void ShouldDrawShield_AlwaysFalse(string key, SkillTargeting targeting)
        {
            Assert.False(PresentationVfxGateRules.ShouldDrawShield(key, targeting));
        }

        // ============================================================================================
        // ③ 源码锁：宿主接线 / 负锁 / 数据红线 / Core 单源
        // ============================================================================================

        [Fact]
        public void SourceLock_ConeBranch_GatedByCorePredicate_AndKeepsBranchText()
        {
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs")),
                "public static void SpawnPresetVfx(");
            // [规格同步 · Stage E2] 24-case 收敛为形状映射表：cone 门控改为统一入口前置早退，
            // 形状分流由 Core 映射表决定；门控意图/旧类清零不变。
            string gateText = "if (p == \"cone\" && !PresentationVfxGateRules.ShouldDrawCone(presentationKey, targeting)) return;";
            int gate = body.IndexOf(gateText, StringComparison.Ordinal);
            int shape = body.IndexOf("PresetShapeKind shape = PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle;", StringComparison.Ordinal);
            int flash = body.IndexOf("SpawnPresetConeFlash(origin, fwd, radius, angle, s, color);", StringComparison.Ordinal);
            Assert.True(gate >= 0, "缺少 cone 门控早退");
            Assert.True(shape > gate && flash > shape, "形状映射分流必须在 cone 门控之后，锥闪调用在其内");
            Assert.DoesNotContain("DdConeSweepVfx.Spawn(", body);
            Assert.DoesNotContain("vfx_HitSparks", body);
        }

        [Fact]
        public void SourceLock_ShieldBranch_GatedByCorePredicate_AndStructureKept()
        {
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs")),
                "public static void SpawnPresetVfx(");
            // [规格同步 · Stage E2] shield 同样改为统一入口前置早退（ShouldDrawShield 恒 false 不动），
            // 不再保留独立 case；门控 + 旧类/prefab 清零意图不变。
            string gateText = "if (p == \"shield\" && !PresentationVfxGateRules.ShouldDrawShield(presentationKey, targeting)) return;";
            int gate = body.IndexOf(gateText, StringComparison.Ordinal);
            int shape = body.IndexOf("PresetShapeKind shape = PresentationPresetShapes.ShapeOf(p) ?? PresetShapeKind.Circle;", StringComparison.Ordinal);
            Assert.True(gate >= 0, "缺少 shield 门控早退");
            Assert.True(shape > gate, "shield 门控必须在统一形状分流之前");
            Assert.DoesNotContain("DdShieldVfx.Spawn(", body);
            Assert.DoesNotContain("DdNovaRing.Spawn(", body);
            Assert.DoesNotContain("fx_shield_start", body);
        }

        [Fact]
        public void SourceLock_ShouldDrawShield_IsConstantFalse_OneLineReversalPoint()
        {
            string src = SourceLockKit.StripComments(Read("src", "Core", "PresentationVfxGateRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(src,
                "public static bool ShouldDrawShield(string resolvedPresentationKey, SkillTargeting targeting)");
            string compact = body.Replace("{", "").Replace("}", "").Replace(";", "").Replace("\r", "").Replace("\n", "").Trim();
            Assert.Equal("return false", compact);
        }

        [Fact]
        public void SourceLock_SpawnPresentationVfx_HasNoNewEarlyReturn_AndLegacyLingerRemoved()
        {
            // 原负锁：SpawnPresentationVfx 不得新增早期 return（防止把下层无条件内容整段摘掉）；
            // ★规格同步 · 尘拍板去掉旧线框余留：DdRangeLingerVfx.SpawnFor 已删 ⇒ 改钉负锁（不再出现旧线框余留调用）。
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");

            // 仅允许入口两条早期守卫（ctx 判空 + 试放抑制态）；不允许新增任何 return（含 return 语句）
            int returns = CountOf(body, "return;");
            Assert.Equal(2, returns);

            int presetCall = body.IndexOf("SpawnPresetVfx(ctx.Caster, preset", StringComparison.Ordinal);
            Assert.True(presetCall >= 0, "缺少 SpawnPresetVfx 调用");
            // ★规格同步 · 尘拍板去掉旧线框余留：本地不再调 DdRangeLingerVfx（改由法阵即闪/立体范围特效承担）
            Assert.DoesNotContain("DdRangeLingerVfx", body);
        }

        [Fact]
        public void SourceLock_SpawnPresentationVfx_PassesTargetingAndPresentationKey()
        {
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");
            Assert.Contains("PresentationVfxGateRules.ResolvePresentationKey(sid, SkillPresentationRuntime.Rows.ContainsKey)", body);
            Assert.Contains(", hasObstacleHook, t.Kind, presentationKey, element);", body);
        }

        [Fact]
        public void SourceLock_ExemptList_CommentContainsRulingDate_AndExactlyFiveEntries()
        {
            string raw = Read("src", "Core", "PresentationVfxGateRules.cs");
            Assert.Contains("2026-12-17", raw);
            Assert.Contains("尘拍板", raw);

            string stripped = SourceLockKit.StripComments(raw);
            int open = stripped.IndexOf("ConeExemptPresentationKeys = new[]", StringComparison.Ordinal);
            Assert.True(open >= 0, "缺少豁免名单数组");
            int end = stripped.IndexOf("};", open, StringComparison.Ordinal);
            Assert.True(end > open, "豁免名单数组未闭合");
            string list = stripped.Substring(open, end - open);
            var keys = new List<string>();
            string[] parts = list.Split('\"');
            for (int i = 1; i < parts.Length; i += 2) keys.Add(parts[i]);
            Assert.Equal(ExemptKeysExpected, keys);
        }

        [Fact]
        public void SourceLock_PresentationCsv_Md5Synced_AfterShapeRemap()
        {
            // [规格同步 · 2026-12-22 预设按形状重配] 尘拍板全主动 vfx_preset 按 v4 实际形状重配
            // ⇒ skill_presentation.csv md5 5c8e8faf… → eada3ecc…（只动 vfx_preset 列 440 行；被动 504 行未动）。
            byte[] bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "data", "skill_presentation.csv"));
            using (var md5 = MD5.Create())
            {
                string hash = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                // [规格同步 · 2026-12-24 器武魂音效批] 168 行 sound_key/volume/pitch 回写 + 追加 19 条 v4-only 表现行 ⇒ eada3ecc… → 316de1d6…。
                // [规格同步 · 2026-12-24 兽/首领音效批] 324 条 B*/S* 主动行 sound_key 改原版 prefab 名 ⇒ 316de1d6… → 2daa154e…。
                // [规格同步 · 2026-12-25 表现表描述同步批] 17 条 v4-only 表现行 effect_text 按 v4 新 display_desc 对齐 ⇒ 2daa154e… → 66cc8fb0…。
                Assert.Equal("0885ab792d75e4f8861fcfc9551b2fa3", hash);
            }
        }

        [Fact]
        public void SourceLock_DragonBreathFxRules_FileUntouched()
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "Core", "DragonBreathFxRules.cs"));
            using (var md5 = MD5.Create())
            {
                string hash = BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                Assert.Equal("c1a4e6817f117a3bed6feae3a11eed73", hash);
            }
        }

        [Fact]
        public void SourceLock_LocalConePath_StillPresetNameCone_SoDragonBreathTriggerIntact()
        {
            // 不改 preset 名/解析结果：吐息触发仍以 preset=="cone" 判定
            string fx = SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs"));
            Assert.Contains("DragonBreathFxRules.ShouldPlayBreath(casterSoulId, preset)", fx);
            Assert.Contains("DragonBreathFxRules", Read("src", "Core", "DragonBreathFxRules.cs"));
        }

        [Fact]
        public void SourceLock_SpawnPresentationVfx_SkipsPresetFlashForPersistentZone()
        {
            // 尘实机反馈：领域技能（如剑阵束缚）施放时额外闪一个预设法阵后消失。
            // 领域/陷阱（PersistentZone）已有常驻法阵，不得再调 SpawnPresetVfx 叠即闪；
            // 其它投送形态照旧（只包一层 if，不加提前 return）。
            string body = SourceLockKit.ExtractMethodBody(
                SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs")),
                "public static void SpawnPresentationVfx(");
            string compact = System.Text.RegularExpressions.Regex.Replace(body, @"\s+", " ");
            Assert.Contains("if (d.Kind != SkillDelivery.PersistentZone) { SpawnPresetVfx(ctx.Caster, preset, color, scale, ctx.Origin, ctx.Forward, impactPos, radius, angle, length, wid, directionalLine, hasObstacleHook, t.Kind, presentationKey, element); }", compact);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static string Read(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
