using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m14 片 1（S02 古树长老真身「践踏 / 召根」原版演出对齐；咆哮已搬入通用 BossRoarRules）的规则层回归锁。
    ///
    /// 锁四层：
    /// <list type="number">
    /// <item><b>常量锁</b>：本类持有的四个原版资产名、两个挂接键（技能行 + 机制键）、锚点、存活秒数全部是
    ///   Core 出厂常量（宿主层不得再抄一份字面量）；咆哮行/资产名改钉通用 BossRoarRules（合并协调后单源）。</item>
    /// <item><b>门控真值表</b>：本类两个入口只认「施法者 soulId == S02 且（技能行 / 机制键）精确命中」；
    ///   咆哮门控真值表改钉 BossRoarRules.RoarSfxFor（S02 行）。
    ///   高危误伤点是 S02 内部串技（A06 ↔ A07 互换挂错演出）与借行场景（S08 冰霜巨人借 S04_A04 那类），
    ///   两侧都必须在真值表里钉死。</item>
    /// <item><b>数据锁</b>：`S02_A06` 确实是 `enemy_cone angle=90 range=5`（G1/D1a 前为 radius=5——旧写法下扇形无限距）、`S02_A07` 确实是
    ///   `persistent_zone` 且表现行预设 `zone` + anim_spec 带 `emote_roar`——这三处是「为什么把咆哮挂
    ///   在森林领域、把践踏挂在缠绕」的依据；哪天有人改了行，本片演出会静默挂错技能，必须在此先红。</item>
    /// <item><b>单源锁</b>：克隆侧剥离名单直接转发 m10 `DragonBreathFxRules`，本文件不得出现第二份
    ///   组件名数组（同语义两处各写是本仓三大断环之一）。</item>
    /// </list>
    /// 源码锁助手单源在 <c>tests/SourceLockKit.cs</c>（本文件只保留本地包装签名）。
    /// </summary>
    public sealed class ElderSkillFxRulesTests
    {
        // ============================================================================================
        // ① 常量锁
        // ============================================================================================

        [Fact]
        public void ElderSoulId_IsS02()
        {
            Assert.Equal("S02", ElderSkillFxRules.ElderSoulId);
        }

        [Fact]
        public void AttachKeys_AreExactlyTheElderTrueBodySlots()
        {
            // 左键 = 缠绕（A06，enemy_cone 90°/5m ≈ 原版 stomp Area 90°/ray5）
            Assert.Equal("S02_A06a", ElderSkillFxRules.StompSkillId);
            // 槽 2 = 森林领域（A07，persistent_zone，anim_spec 带 emote_roar；咆哮行已搬入通用表）
            Assert.Equal("S02_A02a", BossRoarRules.ElderScreamSkillId);   // S 系落库波：#7 empower 避开，改绑 #2
            // 槽 1 = 召根（机制键）
            Assert.Equal("S02_summon", ElderSkillFxRules.RootSpawnMechanicKey);
        }

        [Fact]
        public void VanillaAssetNames_AreTheDumpedGdKingAssets()
        {
            Assert.Equal("vfx_gdking_stomp", ElderSkillFxRules.StompVfxPrefab);
            Assert.Equal("sfx_gdking_footstep", ElderSkillFxRules.StompSfxPrefab);
            Assert.Equal("sfx_gdking_rock_destroyed", ElderSkillFxRules.StompRockSfxPrefab);
            Assert.Equal("sfx_gdking_scream", BossRoarRules.ElderScreamSfxPrefab);
            Assert.Equal("sfx_gdking_spawn", ElderSkillFxRules.RootSpawnSfxPrefab);
        }

        [Fact]
        public void RoarRow_MigratedIntoGenericBossRoarRules_OldTableIsGone()
        {
            // 合并协调（m14 S02 合入 main）：S02 咆哮行整行搬进通用 BossRoarRules 技能行表，
            // 只加行不加分支；原本类行表/播放器已删，禁同语义两处各写。
            Assert.Equal("S02", BossRoarRules.ElderSoulId);
            Assert.Equal("S02_A02a", BossRoarRules.ElderScreamSkillId);   // S 系落库波：#7 empower 避开，改绑 #2
            Assert.Equal("sfx_gdking_scream", BossRoarRules.ElderScreamSfxPrefab);
            Assert.Equal(BossRoarRules.ElderScreamSfxPrefab,
                BossRoarRules.RoarSfxFor("S02", "S02_A02a", true));
            Assert.StartsWith("sfx_", BossRoarRules.ElderScreamSfxPrefab, StringComparison.Ordinal);
            // 旧咆哮段零残留（源码锁：先剔注释再匹配，防注释假绿）
            string rules = StripComments(ReadSource("src", "Core", "ElderSkillFxRules.cs"));
            Assert.DoesNotContain("ElderRoarFxProfile", rules);
            Assert.DoesNotContain("RoarProfiles", rules);
            Assert.DoesNotContain("TryGetRoarProfile", rules);
            Assert.DoesNotContain("sfx_gdking_scream", rules);
            string fx = StripComments(ReadSource("src", "ElderSkillFx.cs"));
            Assert.DoesNotContain("PlayRoar", fx);
        }

        [Fact]
        public void RoarSfxFor_ElderRow_OnlyInTrueBody()
        {
            Assert.Equal("sfx_gdking_scream", BossRoarRules.RoarSfxFor("S02", "S02_A02a", true));
            // 普通形态 / 串技 / 别的魂 一律不命中
            Assert.Equal("", BossRoarRules.RoarSfxFor("S02", "S02_A02a", false));
            Assert.Equal("", BossRoarRules.RoarSfxFor("S02", "S02_A06a", true));
            Assert.Equal("", BossRoarRules.RoarSfxFor("S04", "S02_A02a", true));
            Assert.Equal("", BossRoarRules.RoarSfxFor(null, null, true));
        }

        [Fact]
        public void ScreamIsAudioOnly_StompIsVisualPlusTwoSounds()
        {
            // 原版 gd_king_scream 的 trigger 只有音效（无视觉 prefab）；通用表也不许凭空多出「咆哮特效」
            Assert.StartsWith("sfx_", BossRoarRules.ElderScreamSfxPrefab, StringComparison.Ordinal);
            // 原版 stomp trigger 三件：脚步声 + 视觉 + 岩石迸裂声
            Assert.StartsWith("vfx_", ElderSkillFxRules.StompVfxPrefab, StringComparison.Ordinal);
            Assert.StartsWith("sfx_", ElderSkillFxRules.StompSfxPrefab, StringComparison.Ordinal);
            Assert.StartsWith("sfx_", ElderSkillFxRules.StompRockSfxPrefab, StringComparison.Ordinal);
            Assert.NotEqual(ElderSkillFxRules.StompSfxPrefab, ElderSkillFxRules.StompRockSfxPrefab);
        }

        [Fact]
        public void Lifetimes_ArePositiveAndSfxShareThePlayPrefabWindow()
        {
            Assert.True(ElderSkillFxRules.StompVfxLifetimeSeconds > 0f);
            Assert.Equal(8f, ElderSkillFxRules.StompVfxLifetimeSeconds, 3);
            // 音效与 SkillSounds.PlayPrefab 的 4 秒同口径
            Assert.Equal(4f, ElderSkillFxRules.SfxLifetimeSeconds, 3);
        }

        [Fact]
        public void StompPresentationInterval_IsVanillaFiveSeconds()
        {
            // 原版 gd_king_stomp aiInterval=5：真身左键 0.9s CD，不加间隔就「每次平A都震地」
            Assert.Equal(5f, ElderSkillFxRules.StompPresentationIntervalSeconds, 3);
        }

        [Theory]
        [InlineData(0d, false)]      // 刚演过
        [InlineData(4.99d, false)]
        [InlineData(5d, true)]       // 到点即放（与全仓定时器「到点即过」口径一致）
        [InlineData(30d, true)]
        [InlineData(-1d, true)]      // 首帧（哨兵负值）必演
        [InlineData(double.NaN, true)]
        public void IsStompCooldownElapsed_Boundary(double sinceLast, bool expected)
        {
            Assert.Equal(expected, ElderSkillFxRules.IsStompCooldownElapsed(sinceLast));
        }

        [Fact]
        public void Anchors_AreTheVanillaOffsets()
        {
            Assert.Equal(0f, ElderSkillFxRules.StompAnchorUpMeters, 3);       // 原版 stomp height=0（脚下地面）
            Assert.Equal(0.2f, ElderSkillFxRules.RootSpawnAnchorUpMeters, 3); // 原版 SpawnAbility groundOffset=0.2
            // 咆哮锚点不在本类：通用入口单源 BossRoarRules.TauntSfxUpMeters（与 S05 同口径）
        }

        // ============================================================================================
        // ② 门控真值表
        // ============================================================================================

        [Theory]
        [InlineData("S02", "S02_A06a", true, true)]
        [InlineData("S02", "S02_A06a", false, false)]   // 普通形态：不加 Boss 排面（观感越界防线）
        [InlineData("S02", "S02_A02a", true, false)]    // 串技防线：咆哮不许挂到践踏口
        [InlineData("S02", "S02_A04", true, false)]    // 同为 zone 预设的树精根域不许被顺带挂上
        [InlineData("S02", "S02_A01", true, false)]
        [InlineData("S04", "S02_A06a", true, false)]    // 借行防线：别的 Boss 拿同一行也不许播
        [InlineData("S08", "S02_A06a", true, false)]
        [InlineData("s02", "S02_A06a", true, false)]    // Ordinal 精确匹配，不做大小写折叠
        [InlineData(" S02 ", "S02_A06a", true, true)]   // 首尾空白容忍（存档 id 带空格时不至于静默失效）
        [InlineData("S02", " s02_a06 ", true, false)]  // 技能行不做大小写折叠
        [InlineData("S02", "", true, false)]
        [InlineData("", "S02_A06a", true, false)]
        [InlineData(null, null, true, false)]
        public void ShouldPlayStomp_OnlyForElderWrapsSkillInTrueBody(string soulId, string skillId, bool trueBody, bool expected)
        {
            Assert.Equal(expected, ElderSkillFxRules.ShouldPlayStomp(soulId, skillId, trueBody));
        }

        [Theory]
        [InlineData("S02", "S02_A02a", true, true)]
        [InlineData("S02", "S02_A02a", false, false)]   // 普通形态：不播 Boss 咆哮
        [InlineData("S02", "S02_A06a", true, false)]    // 串技防线：践踏不许挂到咆哮口
        [InlineData("S02", "S02_A04", true, false)]
        [InlineData("S04", "S02_A02a", true, false)]
        [InlineData("s02", "S02_A02a", true, false)]
        [InlineData("S02", "", true, false)]
        [InlineData(null, "S02_A02a", true, false)]
        public void RoarSfxFor_ElderRow_TruthTable(string soulId, string skillId, bool trueBody, bool expected)
        {
            // 合并协调：判定面统一由通用 BossRoarRules.RoarSfxFor 承载（原本类 TryGetRoarProfile 已删）
            Assert.Equal(expected ? BossRoarRules.ElderScreamSfxPrefab : "",
                BossRoarRules.RoarSfxFor(soulId, skillId, trueBody));
        }

        [Theory]
        [InlineData("S02", "S02_summon", true)]
        [InlineData("S02", "S02_obstacle", false)]  // 根须地刺不播召根音
        [InlineData("S02", "S02_volley", false)]    // 根刺余波（m12 直放）零触碰
        [InlineData("S03", "S03_summon", false)]    // 其它 Boss 的真单位召唤不播古树音
        [InlineData("S06", "S06_summon", false)]
        [InlineData("S07", "S07_obstacle", false)]  // S07 灰烬并入陨石雨，不许被波及
        [InlineData("s02", "S02_summon", false)]
        [InlineData("S02", "", false)]
        [InlineData(null, null, false)]
        public void ShouldPlaySpawnRoots_OnlyForElderSummonMechanic(string soulId, string mechanicKey, bool expected)
        {
            Assert.Equal(expected, ElderSkillFxRules.ShouldPlaySpawnRoots(soulId, mechanicKey));
        }

        [Fact]
        public void ThreeGates_AreMutuallyExclusive()
        {
            // 同一 (soul, key) 组合最多命中一个入口——防「顺手把两个演出挂同一口」
            Assert.Equal("", BossRoarRules.RoarSfxFor("S02", ElderSkillFxRules.StompSkillId, true));
            Assert.False(ElderSkillFxRules.ShouldPlayStomp("S02", BossRoarRules.ElderScreamSkillId, true));
            Assert.False(ElderSkillFxRules.ShouldPlaySpawnRoots("S02", ElderSkillFxRules.StompSkillId));
            Assert.False(ElderSkillFxRules.ShouldPlayStomp("S02", ElderSkillFxRules.RootSpawnMechanicKey, true));
        }

        // ============================================================================================
        // ③ 数据锁：映射依据（CSV 行 + 表现行 + 真身映射行）
        // ============================================================================================

        [Fact]
        public void StompAttachRow_IsLibrarySlotSix_AndHasNoPresentationRow()
        {
            // 【S 系落库波 2026-12-07】真身左键改绑新库 `S02_A06a`（#6 古树嗜血，apply_buff lifesteal）。
            // 旧 CSV 行 `S02_A06`「缠绕」的 `enemy_cone angle=90 range=5` 形态锁**已随 S 系 CSV 退役失效**
            // （数据文件仍在，但运行时不再注册）——本锁改为锁新行的真实形态与下面的挂账事实。
            string[] active = BorrowedRowProbe.Columns(ElderSkillFxRules.StompSkillId);
            Assert.Equal("S02", active[BorrowedRowProbe.ColumnIndex("wuhun_id")]);
            Assert.Contains("apply_buff", active[BorrowedRowProbe.ColumnIndex("payloads")]);

            // **挂账（下片）**：`skill_presentation.csv` 尚未为新库 72 条补行 ⇒ 新 id 没有表现行，
            // 真身演出目前只靠码侧常量（ElderSkillFxRules/BossRoarRules/TrueFormCastAnimRules）。
            Assert.Null(ReadCsvRowOrNull("data", "skill_presentation.csv", ElderSkillFxRules.StompSkillId));
        }

        [Fact]
        public void ScreamAttachRow_IsLibrarySlotTwo_AndHasNoPresentationRow()
        {
            // 【S 系落库波 2026-12-07】咆哮行从旧 `S02_A07`（#7 古树碎骨 empower，怪物侧无效）改绑新库
            // `S02_A02a`（#2 古树震踏，damage + slow）。旧「persistent_zone / vfx_preset=zone」两条形态锁
            // 随 S 系 CSV 退役失效；新行是 instant 范围伤害。
            string[] active = BorrowedRowProbe.Columns(BossRoarRules.ElderScreamSkillId);
            Assert.Equal("S02", active[BorrowedRowProbe.ColumnIndex("wuhun_id")]);
            Assert.Contains("damage:", active[BorrowedRowProbe.ColumnIndex("payloads")]);

            // **挂账（下片）**：新库 S 系 72 条尚无表现行（四表本波零改动）。
            Assert.Null(ReadCsvRowOrNull("data", "skill_presentation.csv", BossRoarRules.ElderScreamSkillId));
        }

        [Fact]
        public void TrueBodyMap_KeepsTheThreeAttachPoints()
        {
            // 真身映射单源：S02 行必须仍然把 A06 放在左键、A07 放在槽 2、召根机制在槽 1
            string input = StripComments(ReadSource("src", "Core", "TrueBodyInputRules.cs"));
            Assert.Contains("Put(\"S02\", B(\"S02_A06a\", \"缠绕\"), M(\"S02_obstacle\", \"根须地刺\"),", input);
            Assert.Contains("M(\"S02_summon\", \"召根\"), B(\"S02_A02a\", \"森林领域\"), M(\"S02_volley\", \"根刺投射\", \"S06_A02a\")", input);
        }

        [Fact]
        public void NoOtherS02RowIsACone_SoStompCannotLeak()
        {
            // 负向数据锁：门控按「技能行 id」判，与预设无关；但若哪天 A06 不再是 cone，
            // 「缠绕≈原版践踏」的映射依据就断了 ⇒ 这里连带把预设面钉住。
            // [规格同步 · 2026-12-22 预设按形状重配] 重配后 S02 的 cone / zone 预设行集合均为**空**
            // （S02_A06 self→support；S02_A01/A04/A07 → support/nova）——本锁从「按预设门控会误伤」的负向依据
            // 变为「数据里已无 cone/zone 行」的登记，仍逐行全等锁死。门控依然按技能行 id（不变）。
            var cones = new List<string>();
            foreach (string[] row in ReadCsv("data", "skill_presentation.csv"))
            {
                if (row.Length < 7) continue;
                if (!row[0].StartsWith("S02_", StringComparison.Ordinal)) continue;
                if (string.Equals(row[6], "cone", StringComparison.OrdinalIgnoreCase)) cones.Add(row[0]);
            }
            cones.Sort(StringComparer.Ordinal);
            Assert.Empty(cones);
            var zones = new List<string>();
            foreach (string[] row in ReadCsv("data", "skill_presentation.csv"))
            {
                if (row.Length < 7) continue;
                if (!row[0].StartsWith("S02_", StringComparison.Ordinal)) continue;
                if (string.Equals(row[6], "zone", StringComparison.OrdinalIgnoreCase)) zones.Add(row[0]);
            }
            zones.Sort(StringComparer.Ordinal);
            Assert.Empty(zones);
            // 唯一挂接点仍是 A02a：其余行必须被门控拒掉
            Assert.Equal("", BossRoarRules.RoarSfxFor("S02", "S02_A01", true));
            Assert.Equal("", BossRoarRules.RoarSfxFor("S02", "S02_A04", true));
            Assert.Equal(BossRoarRules.ElderScreamSfxPrefab, BossRoarRules.RoarSfxFor("S02", "S02_A02a", true));
        }

        // ============================================================================================
        // ④ 单源锁：剥离名单转发 m10，禁第二份
        // ============================================================================================

        [Fact]
        public void StripList_IsForwardedFromM10_NotDuplicated()
        {
            // 转发命中：m10 名单里每一个名字都必须经本层判据命中（本层不持有自己的名单）
            foreach (string name in DragonBreathFxRules.CloneStrippedComponentNames)
            {
                Assert.True(ElderSkillFxRules.ShouldStripComponent(name), name + " 必须转发命中");
            }
            // 名单外名字一律不剥（转发不得放宽）
            Assert.False(ElderSkillFxRules.ShouldStripComponent("ParticleSystem"));
            Assert.False(ElderSkillFxRules.ShouldStripComponent("ZSFX"));
            Assert.False(ElderSkillFxRules.ShouldStripComponent(null));

            string body = StripComments(ReadSource("src", "Core", "ElderSkillFxRules.cs"));
            // 规则层不许自建第二份组件名数组：四个名字一个都不许在本文件出现（只在 m10 单源里）
            Assert.DoesNotContain("\"ZNetView\"", body);
            Assert.DoesNotContain("\"CamShaker\"", body);
            Assert.Contains("DragonBreathFxRules.ShouldStripComponent", body);
        }

        // ============================================================================================
        // 辅助（仓内既有范式：SkillMarkedPointTeleportTests / AdminPanelWiringLockTests）
        // ============================================================================================

        /// <summary>同 <see cref="ReadCsvRow"/>，但找不到时返回 null（用于断言「本行不存在」的挂账事实）。</summary>
        private static string[] ReadCsvRowOrNull(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length - 1; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            string id = parts[parts.Length - 1];
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(id + "|", StringComparison.Ordinal)) return line.Split('|');
            }
            return null;
        }

        private static string[] ReadCsvRow(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length - 1; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            string id = parts[parts.Length - 1];
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(id + "|", StringComparison.Ordinal)) return line.Split('|');
            }
            Assert.Fail("在 " + path + " 里找不到行：" + id);
            return null;
        }

        private static List<string[]> ReadCsv(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            var rows = new List<string[]>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                rows.Add(line.Split('|'));
            }
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
