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
    /// S21：远端（队友端）cone 门控补参 —— 修 S14 报告的已知边界「远端调用没传两个新可选参 ⇒ 队友端
    /// 连 5 条豁免龙息/践踏扇形也不画」。
    ///   · 零载荷改动：payload 里没有 targeting 字段，但远端本来就按 skill_id 回查本地定义 ⇒ 由
    ///     SkillCastVisualRules.Build 把 def.Targeting 填进快照（v4 targeting 经适配器保真进 SkillDefV3）。
    ///   · presentationKey：与本地同一条 S14 公开纯函数 PresentationVfxGateRules.ResolvePresentationKey，
    ///     在远端本机表现行表上解析。
    /// 纯规则走 Core 直测；远端/本地调用接线与负锁走源码锁。
    /// </summary>
    public sealed class RemoteConeVisualGateTests
    {
        // ============================================================================================
        // ① 纯规则：远端解析链（skillId → 命中表现行 key → ShouldDrawCone）
        // ============================================================================================

        [Theory]
        [InlineData("B05_A01a", "B05_A01", SkillTargeting.Self)]
        [InlineData("S04_A01a", "S04_A01", SkillTargeting.Self)]
        [InlineData("S04_A04a", "S04_A04", SkillTargeting.EnemyCirclePoint)]
        [InlineData("S07_A01a", "S07_A01", SkillTargeting.Self)]
        [InlineData("S02_A06a", "S02_A06", SkillTargeting.Self)]
        public void RemoteResolve_ExemptVariantSkill_DrawsCone(string skillId, string rowKey, SkillTargeting targeting)
        {
            // 表现表只有不带后缀的旧行 key；远端按同一条剥后缀链解析到豁免行 ⇒ 画扇形
            var rows = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rowKey };
            string resolved = PresentationVfxGateRules.ResolvePresentationKey(skillId, rows.Contains);
            Assert.Equal(rowKey, resolved);
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(resolved, targeting));
        }

        [Theory]
        [InlineData("B19_A02a", "B19_A02", SkillTargeting.EnemyCircleSelf)]
        [InlineData("W01_A03a", "W01_A03", SkillTargeting.Self)]
        public void RemoteResolve_NonExemptConeVariantSkill_DoesNotDrawCone(string skillId, string rowKey, SkillTargeting targeting)
        {
            // 错配遗传到 cone 的普通技能：远端解析到行 key 但不在豁免名单、targeting 也不是 enemy_cone ⇒ 仍不画
            var rows = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rowKey };
            string resolved = PresentationVfxGateRules.ResolvePresentationKey(skillId, rows.Contains);
            Assert.Equal(rowKey, resolved);
            Assert.False(PresentationVfxGateRules.ShouldDrawCone(resolved, targeting));
        }

        [Fact]
        public void RemoteResolve_EnemyConeTargeting_DrawsConeEvenWithoutExemptRow()
        {
            // 将来工坊自定义 targeting==enemy_cone 的技能：没有豁免行 key 也照画（现役语义）
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string resolved = PresentationVfxGateRules.ResolvePresentationKey("CUST_CONE_1", empty.Contains);
            Assert.Equal("", resolved);
            Assert.True(PresentationVfxGateRules.ShouldDrawCone(resolved, SkillTargeting.EnemyCone));
        }

        [Fact]
        public void RealPresentationRows_RemoteResolve_MatchesS14Gate()
        {
            // 用真实表现表实核：5 条豁免变体技都能解析到豁免行；非豁免错配技仍不画；shield 仍恒不画。
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(
                Read("data", "skill_presentation.csv"), "skill_presentation.csv", errors);
            Assert.Empty(errors);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Count; i++) keys.Add(rows[i].SkillId);

            string[] exemptIds = { "B05_A01a", "S04_A01a", "S04_A04a", "S07_A01a", "S02_A06a" };
            string[] exemptKeys = { "B05_A01", "S04_A01", "S04_A04", "S07_A01", "S02_A06" };
            // targeting 值实读自 data/skill_baseline_v4.json（B05_A01a=self / S04_A01a=self /
            // S04_A04a=enemy_circle_point / S07_A01a=self / S02_A06a=self）
            SkillTargeting[] v4Targeting =
            {
                SkillTargeting.Self, SkillTargeting.Self, SkillTargeting.EnemyCirclePoint,
                SkillTargeting.Self, SkillTargeting.Self
            };
            for (int i = 0; i < exemptIds.Length; i++)
            {
                string key = PresentationVfxGateRules.ResolvePresentationKey(exemptIds[i], keys.Contains);
                Assert.Equal(exemptKeys[i], key);
                Assert.True(PresentationVfxGateRules.ShouldDrawCone(key, v4Targeting[i]));
            }

            string b19 = PresentationVfxGateRules.ResolvePresentationKey("B19_A02a", keys.Contains);
            Assert.Equal("B19_A02", b19);
            Assert.False(PresentationVfxGateRules.ShouldDrawCone(b19, SkillTargeting.EnemyCircleSelf));

            string w18 = PresentationVfxGateRules.ResolvePresentationKey("W18_A01a", keys.Contains);
            Assert.Equal("W18_A01", w18);
            Assert.False(PresentationVfxGateRules.ShouldDrawShield(w18, SkillTargeting.EnemyCone));
        }

        // ============================================================================================
        // ② 纯规则：Build 把定义真实 targeting 带进远端快照（零载荷改动）
        // ============================================================================================

        [Theory]
        [InlineData(SkillTargeting.Self)]
        [InlineData(SkillTargeting.EnemyCone)]
        [InlineData(SkillTargeting.EnemyCirclePoint)]
        [InlineData(SkillTargeting.EnemyCircleSelf)]
        public void Build_CarriesDefinitionTargeting_ZeroPayloadChange(SkillTargeting targeting)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_CONE",
                Name = "CUST_CONE",
                Targeting = targeting,
                VfxPreset = "cone",
            };
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, "CUST_CONE");
            Assert.False(spec.IsFallback);
            Assert.Equal(targeting, spec.Targeting);
        }

        [Fact]
        public void Build_FallbackTargetingIsNone_OldDefaultDoesNotDrawCone()
        {
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(null, false, "CUST_MISSING");
            Assert.True(spec.IsFallback);
            Assert.Equal(SkillTargeting.None, spec.Targeting);
            Assert.False(PresentationVfxGateRules.ShouldDrawCone("", spec.Targeting));
        }

        // ============================================================================================
        // ③ 源码锁：远端补参 / 本地不动 / shield 谓词不动 / 既有联机视觉接线不动 / 载荷零改动
        // ============================================================================================

        [Fact]
        public void SourceLock_RemotePlay_ResolvesPresentationKeyAndPassesTargetingAndKey()
        {
            string coop = SourceLockKit.StripComments(Read("src", "CoopSyncManager.cs"));
            string play = SourceLockKit.ExtractMethodBody(coop, "private static void PlayRemoteCastVisual(");

            Assert.Contains("PresentationVfxGateRules.ResolvePresentationKey(spec.SkillId, SkillPresentationRuntime.Rows.ContainsKey)", play);
            Assert.Contains("spec.Targeting, presentationKey);", play);
            // 既有真实几何实参仍在（A-1：预设实参改为「载荷 33 段优先、空回落 spec」变量 preset）
            Assert.Contains("SoulSkillFx.SpawnPresetVfx(caster, preset, color, spec.VfxScale,", play);
            Assert.Contains("hasObstacleHook,", play);
            // [规格同步 · 尘拍板去掉旧线框余留] S5 范围余留圈调用已删（改负锁）；领域边界驱动原样
            Assert.DoesNotContain("SkillCastRangeRules.CanRenderLinger(range)", play);
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", play);
            Assert.Contains("SkillCastRangeRules.CanRenderZone(range)", play);
            Assert.Contains("RemoteCastAreaRuntime.RegisterRemoteZone(", play);
        }

        [Fact]
        public void SourceLock_CoreBuildCarriesTargeting_AndPayloadCodecHasNoTargeting()
        {
            string core = SourceLockKit.StripComments(Read("src", "Core", "SkillCoopSyncRules.cs"));
            Assert.Contains("public SkillTargeting Targeting = SkillTargeting.None;", core);
            string build = SourceLockKit.ExtractMethodBody(core, "public static RemoteCastVisualSpec Build(");
            Assert.Contains("Targeting = def.Targeting,", build);

            // [规格同步 · A-1/B-1] 载荷追加第 33 段 vfxPreset + flags 新增 bit5 ZoneUnbounded/bit6 TrueBodyMonsterCast；
            // [规格同步 · 立体范围特效远端] 载荷追加第 34 段 element（FieldCount 33 → 34，旧 33/32 段包仍可解析）；
            // md5 按合并后终值重新钉死（不是放宽：仍逐字节锁；旧 4687501bf705693a3a10005505bd25dc 对应 33 段旧态）。
            // 负锁不变：载荷里仍不得出现 Targeting（形状推导拆到 RangeVolumeRemoteRules，不靠把选敌形状塞进包里解决）。
            string payload = Read("src", "Core", "SkillCastRangePayload.cs");
            Assert.DoesNotContain("Targeting", payload);
            Assert.Equal("84105866a0befcdb3e83da66937e0f34",
                Md5(Path.Combine(RepoRoot(), "src", "Core", "SkillCastRangePayload.cs")));
        }

        [Fact]
        public void SourceLock_LocalCallUnchanged_StillPassesTKindAndPresentationKey()
        {
            string fx = SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs"));
            Assert.Contains("string presentationKey = PresentationVfxGateRules.ResolvePresentationKey(sid, SkillPresentationRuntime.Rows.ContainsKey);", fx);
            // [规格同步 · 2026-12-22 自身法阵] 本地调用末尾补传元素词 element（供 SelfCircle 自身法阵闪的元素徽章/纹层用）。
            Assert.Contains("SpawnPresetVfx(ctx.Caster, preset, color, scale, ctx.Origin, ctx.Forward, impactPos, radius, angle, length, wid, directionalLine, hasObstacleHook, t.Kind, presentationKey, element);", fx);
        }

        [Fact]
        public void SourceLock_ShieldPredicateStillConstantFalse_AndOptionalDefaultsUnchanged()
        {
            string rules = SourceLockKit.StripComments(Read("src", "Core", "PresentationVfxGateRules.cs"));
            string shield = SourceLockKit.ExtractMethodBody(rules,
                "public static bool ShouldDrawShield(string resolvedPresentationKey, SkillTargeting targeting)");
            string compact = shield.Replace("{", "").Replace("}", "").Replace(";", "").Replace("\r", "").Replace("\n", "").Trim();
            Assert.Equal("return false", compact);

            // SpawnPresetVfx 的可选参默认值保持 None/""（未补传的工坊试播点维持 S14 已知边界，不因本单变行为）；
            // [规格同步 · 2026-12-22 自身法阵] 尾部新增可选参 element = ""（默认空 = 无元素徽章走中性、无纹层）。
            string fx = SourceLockKit.StripComments(Read("src", "SoulSkillFx.cs"));
            Assert.Contains("SkillTargeting targeting = SkillTargeting.None,", fx);
            Assert.Contains("string presentationKey = \"\",", fx);
            Assert.Contains("string element = \"\")", fx);
        }

        [Fact]
        public void SourceLock_OtherCoopVisualWiringIntact()
        {
            // 负锁：S4 飞行位 / S5 领域清场 / S10 染色接线原样
            string coop = SourceLockKit.StripComments(Read("src", "CoopSyncManager.cs"));
            Assert.Contains("DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);", coop);
            Assert.Contains("BeastTintFx.DrainPendingFor(p,", coop);
            Assert.Contains("RemoteCastAreaRuntime.Tick();", coop);
            // [规格同步 · 尘拍板去掉旧线框余留] 远端旧余留线框调用已删（负锁）
            Assert.DoesNotContain("DdRangeLingerVfx.SpawnRemote(", coop);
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

        private static string Md5(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            using (var md5 = MD5.Create())
            {
                return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
