using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 表现表修复波 · S2「码侧剥后缀单源 + 拆旁路」锁定测试
    /// （规格 `E:/tools/dd-backlog/skill-rewrite/presentation-fix-spec.md` §7.1 / §8-S2，裁决 D1/D2/D3/D4/D7）。
    ///
    /// 分四层：
    /// <list type="number">
    /// <item><b>候选键单源</b>：<see cref="SkillIdFormat.PresentationKeyCandidates"/> 真值表 8 例 + 顺序/幂等 +
    ///   「src/ 内剥后缀实现恰 1 处」源码锁（防第二份判据漂移）。</item>
    /// <item><b>音效链走候选键</b>（【2026-12-24 器武魂音效修复】旧口径「音效刻意不剥后缀 / 保持静音」已废）：
    ///   源码锁（SkillSounds 必须走 PresentationKeyCandidates）+ Core 行为锁（变体后缀 id 命中 base 行音效）+ 数据锁
    ///   （W 主动行 194 行全部带真实 `file:*.wav` 且盘面存在；全表零 `file:silence.wav`）。
    ///   剥后缀的预期副作用：B/S 系也会按 base 行命中表现表既有音效（不再静音）。</item>
    /// <item><b>取值链判据</b>：anim（覆盖层 → def → 行）、颜色四档（抽签元素 → def → 行 → 兜底）、
    ///   缩放（def 非中性 → 行 → 1），全部走 Core 单源 <see cref="SkillPresentationResolveRules"/>。</item>
    /// <item><b>拆旁路金标闸</b>：515 行「旧 Build 重建口径 ≡ 新候选口径」全量等价 + 终态动作分布
    ///   453/62/0（S3 同步后；S2 交付时 448/52/15）+ 两处重建分支的拆除源码锁 + 6 个按名调用点的等价探针（其中 `W01|格挡反击` 正是
    ///   <c>CombatPatches.cs:420</c> 的真实入参）。</item>
    /// </list>
    /// 源码锁统一先剔注释（仓库教训：注释里的同样字样会误命中）。
    /// </summary>
    public sealed class SkillPresentationKeyCandidatesTests
    {
        // ============================================================================================
        // ① 真值表（规格 §7.1「真值表 ≥8 例」——判据的可执行说明书）
        // ============================================================================================

        [Theory]
        [InlineData("W01_A01a", "W01_A01")]      // 变体后缀 a：剥掉
        [InlineData("W01_A01A", "W01_A01")]      // 大写变体字母同样剥
        [InlineData("W01_A10a", "W01_A10")]      // 两位槽位（槽 10，W 系 25 条无旧行的那批形状）
        [InlineData("W01_P03a", "W01_P03")]      // 被动槽位 P
        [InlineData("SHARED_BLINK", "SHARED_BLINK")] // 共享定义：无「字母+数字」武魂前缀 ⇒ 不剥
        [InlineData("CUST_X1a", "CUST_X1a")]     // 自定义 id 形状 ⇒ 不剥
        [InlineData("W01_A01", "W01_A01")]       // canonical 幂等：候选表恰 1 项
        [InlineData("W01_active_1", "W01_A01")]  // 旧口径先归一化，再判是否需剥
        public void Candidates_TruthTable(string input, string expectedLast)
        {
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(input);
            Assert.NotEmpty(keys);
            Assert.Equal(expectedLast, keys[keys.Count - 1]);
        }

        [Fact]
        public void Candidates_FirstIsDirectLookupKey_StripIsLastAndSingle()
        {
            // 顺序铁律：首项恒 = Normalize 直查键（保「零回退」），剥后缀项恒在最后且至多一项
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates("W01_A01a");
            Assert.Equal(2, keys.Count);
            Assert.Equal(SkillIdFormat.Normalize("W01_A01a"), keys[0]);
            Assert.Equal("W01_A01a", keys[0]);   // Normalize 认不出变体后缀 ⇒ 直查键就是原样
            Assert.Equal("W01_A01", keys[1]);

            // canonical 输入：单元素（幂等，不产生重复键）
            IReadOnlyList<string> canon = SkillIdFormat.PresentationKeyCandidates("W01_A01");
            Assert.Single(canon);
            Assert.Equal("W01_A01", canon[0]);
        }

        [Fact]
        public void Candidates_EmptyOrNoSuffix_ReturnSingleOrEmpty()
        {
            Assert.Empty(SkillIdFormat.PresentationKeyCandidates(""));
            Assert.Empty(SkillIdFormat.PresentationKeyCandidates(null));

            // 末位不是字母（数字）⇒ 不剥：W01_A010 归一化后本就是 W01_A10，绝不能被"去掉一位"成 W01_A01
            IReadOnlyList<string> digits = SkillIdFormat.PresentationKeyCandidates("W01_A010");
            Assert.Single(digits);
            Assert.Equal("W01_A10", digits[0]);

            // 去掉末位后不是规范 id ⇒ 不剥（不猜、不截多位）
            Assert.Single(SkillIdFormat.PresentationKeyCandidates("W01_A01ab"));
        }

        [Fact]
        public void SourceLock_StripSuffixImplementedExactlyOnce()
        {
            // 规格 §7.1「表现键单源」：剥变体后缀的实现全仓恰 1 处；
            // 各消费点不得自写 Substring/Length-1 版第二份判据。
            // 【2026-12-24 器武魂音效修复】音效链（SkillSounds.Resolve）也接入候选键 ⇒ 消费点 4 → 5。
            string src = RepoRoot() + Path.DirectorySeparatorChar + "src";
            var owners = new List<string>();
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                if (text.Contains("PresentationKeyCandidates", StringComparison.Ordinal)) owners.Add(Path.GetFileName(file));
            }
            // 定义处 1 + 调用处（TryGet / GetAction / GetEffectText / LookupPresentation / SkillSounds.Resolve）
            Assert.Contains("SkillIdFormat.cs", owners);
            Assert.Contains("SkillPresentationRuntime.cs", owners);
            Assert.Contains("SkillCustomActions.cs", owners);
            Assert.Contains("SkillCatalog.cs", owners);
            Assert.Contains("SkillSounds.cs", owners);
            Assert.Equal(5, owners.Count);

            // 消费点内不得再出现「去掉末位字符」的手写剪裁
            string runtime = SourceLockKit.StripComments(ReadSource("src", "SkillPresentationRuntime.cs"));
            Assert.DoesNotContain("Substring(0, key.Length - 1)", runtime);
            Assert.DoesNotContain("Remove(key.Length - 1)", runtime);
            string catalog = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillCatalog.cs"));
            Assert.DoesNotContain("Length - 1", catalog.Split("LookupPresentation")[1]);
            string sounds = SourceLockKit.StripComments(ReadSource("src", "SkillSounds.cs"));
            Assert.DoesNotContain("Length - 1", sounds);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 音效链解析口径锁（原名 PresentationSoundSilenceLockTests；【2026-12-24 器武魂音效修复】按新规格翻面）：
    /// 旧口径裁决 D2「音效保持静音 / 不接剥后缀」已废：v4 内置技能 id 带变体后缀（`W01_A01a`）而表现表主键是 base id，
    /// 不剥后缀会恒 miss ⇒ 施放全部静音。新口径：音效链与 anim / vfx 同走 <see cref="SkillIdFormat.PresentationKeyCandidates"/>，
    /// 剥后缀后 B/S 系也会按 base 行命中表现表本有的音效（`beast_claw.wav` 等）——属预期结果。
    /// 本类锁：源码接线（SkillSounds 必须走候选键、不得自写剥后缀）+ Core 行为（变体后缀 id 命中 base 行音效）
    /// + 数据面（全表零 file:silence.wav、W 主动行 194 行引用 wav 均在盘）。
    /// </summary>
    public sealed class PresentationSoundResolutionLockTests
    {
        [Fact]
        public void SourceLock_SkillSoundsUsesPresentationKeyCandidates()
        {
            string sounds = SourceLockKit.StripComments(ReadSource("src", "SkillSounds.cs"));
            Assert.Contains("PresentationKeyCandidates", sounds);
            // 老路径（wid+name → pool id）保留
            Assert.Contains("SkillIdFormat.Normalize(def.SkillId)", sounds);

            string resolve = SourceLockKit.ExtractMethodBody(ReadSource("src", "SkillSounds.cs"),
                "public static DdSoundSpec Resolve(string skillId");
            int idCandidatesAt = resolve.IndexOf("SkillIdFormat.PresentationKeyCandidates(effectiveSkillId)", StringComparison.Ordinal);
            int legacyAt = resolve.IndexOf("OrbitVolleyRules.ResolveSoundKeys(\"\", wid, effectiveName, effectiveSuffix)", StringComparison.Ordinal);
            int lookupAt = resolve.IndexOf("MapBySkillId.TryGetValue(key, out spec)", StringComparison.Ordinal);
            Assert.True(idCandidatesAt >= 0, "Resolve 必须接 PresentationKeyCandidates 生成候选 id");
            Assert.Contains("OrbitVolleyRules.ResolveSoundKeys(", resolve);
            Assert.True(lookupAt > idCandidatesAt, "查表必须在候选键生成之后");
            Assert.True(legacyAt > idCandidatesAt, "wuhunId|skillName 旧式兜底必须排在 skill_id 候选之后（仍留最后）");
            Assert.True(lookupAt > legacyAt, "查表循环必须在整份键列表（含兜底）生成之后");
            // 不得自写第二份剥后缀剪裁
            Assert.DoesNotContain("Length - 1", resolve);
            Assert.DoesNotContain("TryStripVariantSuffix", resolve);
        }

        [Fact]
        public void PresentationSoundLookup_VariantSuffixedId_HitsBaseRowSoundKey()
        {
            // Core 行为锁（离线）：按 SkillSounds.Resolve 同序候选（直查 → 剥后缀；legacy 兜底不在本检查范围）查真实表现表。
            var rows = LoadPresentationRows();
            SkillPresentationRowV2 ResolveRow(string id)
            {
                var keys = new List<string>();
                IReadOnlyList<string> idCandidates = SkillIdFormat.PresentationKeyCandidates(id);
                for (int c = 0; c < idCandidates.Count; c++)
                {
                    IReadOnlyList<string> per = OrbitVolleyRules.ResolveSoundKeys(idCandidates[c], null, null, "");
                    for (int i = 0; i < per.Count; i++)
                    {
                        if (!keys.Contains(per[i])) keys.Add(per[i]);
                    }
                }
                for (int i = 0; i < keys.Count; i++)
                {
                    SkillPresentationRowV2 row;
                    if (rows.TryGetValue(keys[i], out row) && row != null) return row;
                }
                return null;
            }

            // 器武魂：变体后缀 id（W01_A01a）→ base 行 W01_A01 → 真实音效（非 silence）
            SkillPresentationRowV2 w01 = ResolveRow("W01_A01a");
            Assert.NotNull(w01);
            Assert.Equal(rows["W01_A01"].SoundKey, w01.SoundKey);
            Assert.NotEqual("file:silence.wav", w01.SoundKey);
            // 新补的槽 10 基行同样命中（W01_A10a → W01_A10）
            SkillPresentationRowV2 w10 = ResolveRow("W01_A10a");
            Assert.NotNull(w10);
            Assert.Equal(rows["W01_A10"].SoundKey, w10.SoundKey);
            // 预期副作用：B 系变体也命中 base 行音效（2026-12-24 兽/首領音效批后 B01_A01 已改原版 prefab 键 sfx_wolf_alerted）
            SkillPresentationRowV2 b01 = ResolveRow("B01_A01a");
            Assert.NotNull(b01);
            Assert.Equal(rows["B01_A01"].SoundKey, b01.SoundKey);
            Assert.Equal("sfx_wolf_alerted", b01.SoundKey);
            // SHARED_* 无变体后缀：直查命中
            SkillPresentationRowV2 shared = ResolveRow("SHARED_BLINK");
            Assert.NotNull(shared);
            Assert.Equal(rows["SHARED_BLINK"].SoundKey, shared.SoundKey);
            // base id 直查优先不变（零回退）
            Assert.Equal(rows["W01_A01"].SoundKey, ResolveRow("W01_A01").SoundKey);

            // 全库覆盖：v4 1082 条定义（含变体后缀）逐条经候选序均能命中表现行
            int hit = 0;
            foreach (SkillDefV3 def in LoadLibrary())
            {
                if (ResolveRow(def.SkillId) != null) hit++;
            }
            Assert.Equal(1082, hit);
        }

        [Fact]
        public void Record_StrippingWouldAwakenRealSounds()
        {
            // 记录事实（旧名保留）：剥后缀后库内 id 会命中带真实音效的旧行。
            // 【2026-12-24 器武魂音效修复】现在剥后缀是**故意**接入音效链的新口径（上面 SourceLock/行为锁钉住）；
            // 本断言仍钉「它能命中多少条」，防表现表行集合静默缩小/漂移。
            // 【被动 504 批 B 片翻牌 2026-12-07】484 → **979**（+495）：库 1010 条里 979 条剥掉尾字母后能命中表现表行。
            // 新增的 495 条被动命中 `X_PYY` 被动行，而**那些行带的是真实音效**（实测 `W01_P01 -> file:buff_apply.wav`、
            // `W22_P01 -> file:heal_pulse.wav`，都不是 silence）。
            var rows = LoadPresentationRows();
            int strippedHits = 0;
            foreach (SkillDefV3 def in LoadLibrary())
            {
                IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(def.SkillId);
                if (keys.Count < 2) continue;
                SkillPresentationRowV2 row;
                if (rows.TryGetValue(keys[1], out row) && row != null) strippedHits++;
            }
            // 【2026-12-24 器武魂音效批】W 主动行已全部换上真实音效（13 条 v4 新增 W 基行也被 M2Presentation 覆盖），
            // 故剥后缀后多命中 25 条（W01/02/03/19/20/21 槽 10~12 与 W16 槽 10 的 25 个变体）：1051 → 1076。
            Assert.Equal(1076, strippedHits);   // S 系落库波：+72；器武魂音效批：+25
        }

        [Fact]
        public void DataLock_WActiveRowsCarryRealSounds()
        {
            // 2026-12-24 器武魂音效批（旧锁 DataLock_WActiveRowsKeepSilenceFile 按新规格翻面，不是放宽）：
            //   旧口径：181 行 W 主动行 sound_key 恒 file:silence.wav（归零期保留静音）。
            //   新口径：194 行 W 主动行（181 旧 + 13 条 v4 新增 W 槽 10~12/槽 10）全部带真实 file:<name>.wav，
            //   ——没任何一行再用 file:silence.wav（全表零命中）+ 每个引用文件必须在 data/Sounds/ 真存在（更严，防悬空键）。
            var rows = LoadPresentationRows();
            string soundsDir = Path.Combine(RepoRoot(), "data", "Sounds");
            int wRows = 0;
            var silenceOffenders = new List<string>();
            var badKey = new List<string>();
            var missingWav = new List<string>();
            foreach (KeyValuePair<string, SkillPresentationRowV2> kv in rows)
            {
                string id = kv.Key;
                string key = kv.Value.SoundKey ?? "";
                if (string.Equals(key, "file:silence.wav", StringComparison.Ordinal))
                    silenceOffenders.Add(id);
                if (!id.StartsWith("W", StringComparison.Ordinal)) continue;
                if (!id.Contains("_A", StringComparison.Ordinal)) continue;   // 只锁主动行
                wRows++;
                if (!key.StartsWith("file:", StringComparison.Ordinal) || !key.EndsWith(".wav", StringComparison.Ordinal))
                {
                    badKey.Add(id + " -> " + key);
                    continue;
                }
                string wav = SkillCsvV2Parser.NormalizeSoundKey(key);
                if (wav.Length == 0 || !File.Exists(Path.Combine(soundsDir, wav)))
                    missingWav.Add(id + " -> " + key);
            }
            Assert.Equal(194, wRows);
            Assert.True(silenceOffenders.Count == 0,
                "全表不得再引用 file:silence.wav（器武魂音效批新口径）：" + string.Join(", ", silenceOffenders));
            Assert.True(badKey.Count == 0,
                "W 主动行 sound_key 必须是 file:<name>.wav：" + string.Join(", ", badKey));
            Assert.True(missingWav.Count == 0,
                "W 主动行引用的 wav 必须在 data/Sounds/ 真存在：" + string.Join(", ", missingWav));
        }

        private static Dictionary<string, SkillPresentationRowV2> LoadPresentationRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_presentation.csv");
            var errors = new List<string>();
            List<SkillPresentationRowV2> rows =
                SkillCsvV2Parser.ParsePresentationCsv(File.ReadAllText(path), "skill_presentation.csv", errors);
            Assert.True(errors.Count == 0, "表现表解析失败：" + string.Join(" / ", errors));
            var map = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (SkillPresentationRowV2 row in rows)
            {
                string key = SkillIdFormat.Normalize(row.SkillId);
                if (!map.ContainsKey(key)) map[key] = row;
            }
            return map;
        }

        private static IReadOnlyList<SkillDefV3> LoadLibrary()
        {
            SkillBaselineLoadResult r = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, r.Status);
            Assert.Equal(1562, r.Defs.Count);   // [2026-12-25 条件型被动扩充批] 1082 → 1562（+480 条 v4-only 条件被动）
            return r.Defs;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 表现字段取值链判据（规格 §5.1 / §5.4 / §5.5）——判据单源在 Core
    /// <see cref="SkillPresentationResolveRules"/>，宿主三处消费点（`SkillChoreography.Play` /
    /// `SkillPrimitiveRunner.PlayPresentation` / `SoulSkillFx.SpawnPresentationVfx`）只调不判。
    /// </summary>
    public sealed class PresentationResolveChainTests
    {
        // ---------------- anim：覆盖层 → def（显式 none 也算作者意图）→ 行 ----------------

        [Fact]
        public void Anim_OverlayWins_EvenWhenDefAndRowPresent()
        {
            Assert.Equal("swing_axe", SkillPresentationResolveRules.ResolveAnimSpec(
                true, "swing_axe", "gpower", "swing_longsword1"));
            // 覆盖层显式覆盖成空串 = 「不播放」，必须盖住 def（不能被 def 顶回来）
            Assert.Equal("", SkillPresentationResolveRules.ResolveAnimSpec(true, "", "gpower", "swing_longsword1"));
        }

        [Fact]
        public void Anim_DefWinsOverRow_ExplicitNoneIsAuthorIntent()
        {
            // 98 条 def.anim_spec=gpower/swing_sledge/emote_point 必须压住行值
            Assert.Equal("gpower", SkillPresentationResolveRules.ResolveAnimSpec(false, "", "gpower", "swing_longsword1"));
            // 32 条 def.anim_spec=none（作者意图「不播动作」）同样压住行值——顺序反了就会顶掉
            Assert.Equal("none", SkillPresentationResolveRules.ResolveAnimSpec(false, "", "none", "swing_longsword1"));
        }

        [Fact]
        public void Anim_RowWhenDefEmpty_EmptyWhenAllAbsent()
        {
            Assert.Equal("swing_longsword1", SkillPresentationResolveRules.ResolveAnimSpec(false, "", "", "swing_longsword1"));
            Assert.Equal("", SkillPresentationResolveRules.ResolveAnimSpec(false, "", "", ""));
            Assert.Equal("", SkillPresentationResolveRules.ResolveAnimSpec(false, null, null, null));
        }

        // ---------------- 颜色四档：抽签元素 → def → 行 → 兜底 ----------------

        [Fact]
        public void Color_RolledElementWinsOverDefAndRow()
        {
            // P2-9 不反悔：随机元素技的颜色严格跟随抽签，即使 def/行都给了色
            Assert.Equal(PresentationColorSource.RolledElement,
                SkillPresentationResolveRules.DecideVfxColor("fire", "#A8E6A1", "#C79BFF"));
        }

        [Fact]
        public void Color_DefThenRowThenFallback()
        {
            Assert.Equal(PresentationColorSource.Def,
                SkillPresentationResolveRules.DecideVfxColor("", "#A8E6A1", "#C79BFF"));
            Assert.Equal(PresentationColorSource.Row,
                SkillPresentationResolveRules.DecideVfxColor("", "", "#C79BFF"));
            Assert.Equal(PresentationColorSource.Fallback,
                SkillPresentationResolveRules.DecideVfxColor("", "", ""));
            Assert.Equal(PresentationColorSource.Fallback,
                SkillPresentationResolveRules.DecideVfxColor(null, null, null));
        }

        // ---------------- 缩放：def（非中性）→ 行 → 1 ----------------

        [Fact]
        public void Scale_NeutralDefYieldsRowValue()
        {
            // 关键反例：def.vfx_scale 缺省恒 1f（506 条），若把 1.0 当作者意图，
            // 表现行 0.77~1.05 的逐技能缩放就永久失效 —— 本波要修的正是这类失效
            Assert.Equal(0.77f, SkillPresentationResolveRules.ResolveVfxScale(1f, 0.77f), 4);
            Assert.Equal(1.05f, SkillPresentationResolveRules.ResolveVfxScale(1f, 1.05f), 4);
            // 未配置哨兵（0f = Capture 归一后的「没配」）
            Assert.Equal(0.9f, SkillPresentationResolveRules.ResolveVfxScale(0f, 0.9f), 4);
        }

        [Fact]
        public void Scale_AuthoredDefWins_AndClamped()
        {
            Assert.Equal(1.4f, SkillPresentationResolveRules.ResolveVfxScale(1.4f, 0.8f), 4);
            Assert.Equal(2.5f, SkillPresentationResolveRules.ResolveVfxScale(9f, 0.8f), 4);
            Assert.Equal(0.5f, SkillPresentationResolveRules.ResolveVfxScale(0.1f, 0.8f), 4);
        }

        [Fact]
        public void Scale_NoDefNoRow_IsOne()
        {
            Assert.Equal(1f, SkillPresentationResolveRules.ResolveVfxScale(0f, 0f), 4);
            Assert.Equal(1f, SkillPresentationResolveRules.ResolveVfxScale(float.NaN, float.NaN), 4);
        }

        [Fact]
        public void SourceLock_ChainJudgementNotDuplicatedInHost()
        {
            // 宿主只调 Core 判据，不得自写第二份顺序链（历史教训：预设名的第二份三元链已被同等理由收口）
            string fx = SourceLockKit.StripComments(ReadSource("src", "SoulSkillFx.cs"));
            Assert.Contains("SkillPresentationResolveRules.DecideVfxColor", fx);
            Assert.Contains("SkillPresentationResolveRules.ResolveVfxScale", fx);
            // 旧的两处「只认行」取法必须消失
            Assert.DoesNotContain("if (!string.IsNullOrEmpty(row.VfxColor))", fx);
            Assert.DoesNotContain("row.VfxScale > 0f ? Mathf.Clamp(row.VfxScale, 0.5f, 2.5f) : 1f", fx);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 拆旁路金标闸（规格 §8 S2-f / §7.1「动作解析金标」）。
    ///
    /// 闸的口径：**拆前采 515 行解析快照 → 删两处重建分支 → 快照 diff = 0**。
    /// 本类把这份快照落成两条可回归的断言：
    /// <list type="number">
    /// <item>旧「按武魂+类型+槽位重建」口径与新「候选键」口径在整库上**逐条解析等价**（命中行相同；被动 504 批后 1010 条）；</item>
    /// <item>终态动作分布 = 453 有动作 / 557 显式 none / 0 无覆盖（S3 缺口补齐后为 453/62/0；
    ///   被动 504 批 B 片加 495 条被动后 none +495 —— 被动行的 `anim_spec` 恒 `none`，2026-12-07 实测）。</item>
    /// </list>
    /// </summary>
    public sealed class PresentationGoldenGateTests
    {
        [Fact]
        public void Golden_OldRebuildBypass_EqualsNewCandidateChain()
        {
            var rows = LoadRows();
            var library = LoadLibrary();
            var diffs = new List<string>();
            int oldHit = 0, newHit = 0;
            int slotReslotted = 0;
            foreach (SkillDefV3 def in library)
            {
                string id = def.SkillId ?? "";
                // 旧口径（被拆除的旁路）：不是规范 id 就按 武魂+类型+槽位 重建
                string normalized = SkillIdFormat.Normalize(id);
                // [规格同步 · 2026-12-24 槽位重排] 旧旁路的 `Build(…, def.Slot)` 只在「slot == id 里编码的槽号」时
                // 成立；本批 282 条 slot 重排后 def.Slot 不再等于 id 槽号 ⇒ 对照组改用 **id 自身编码的槽号**重建
                // （金标原意：两条寻址路径找到同一表现行）。下面另一个计数器锁住「被重排的行数」这个受控偏离。
                string baseId = SkillIdFormat.StripVariantSuffix(id);
                int idSlot = SkillIdFormat.SlotOf(baseId, def.Slot);
                if (idSlot != def.Slot) slotReslotted++;
                string oldKey = SkillIdFormat.IsCanonical(normalized)
                    ? normalized
                    : Coalesce(SkillIdFormat.Build(def.WuhunId, KindOf(def), idSlot), normalized);
                SkillPresentationRowV2 oldRow;
                rows.TryGetValue(oldKey, out oldRow);

                // 新口径（候选链）
                SkillPresentationRowV2 newRow = null;
                foreach (string key in SkillIdFormat.PresentationKeyCandidates(id))
                {
                    if (rows.TryGetValue(key, out newRow) && newRow != null) break;
                    newRow = null;
                }

                if (oldRow != null) oldHit++;
                if (newRow != null) newHit++;
                string oldAnim = oldRow != null ? oldRow.AnimSpec : "<无行>";
                string newAnim = newRow != null ? newRow.AnimSpec : "<无行>";
                if (!string.Equals(oldAnim, newAnim, StringComparison.Ordinal)) diffs.Add(id + ": " + oldAnim + " != " + newAnim);
            }
            Assert.True(diffs.Count == 0, "拆旁路后解析结果漂移（金标 diff 必须为 0）：\n" + string.Join("\n", diffs));
            // 【被动 504 批 B 片翻牌 2026-12-07】484 → **979**（+495 条被动 `X_PYYa`）。判据是「两条口径等价」
            // （diffs = 0，上一行）+「命中基数随库条数走」，不是内容断言 ⇒ 基数按实测翻牌。
            // 【2026-12-24 器武魂音效批】19 条 v4-only 表现行补入后，剥后缀/直查候选链对全库 1082 条全部命中：1051 → 1082。
            Assert.Equal(1082, oldHit);
            Assert.Equal(1082, newHit);
            // [规格同步 · 2026-12-24 槽位重排] 本批 slot 重排 282 条（114 主动 + 168 被动）⇒ 这 282 行的 id 槽号
            // 与 def.Slot 不再一致（受控偏离，逐数锁钉防漂）。
            // [规格同步 · 2026-12-25 条件型被动扩充批] 新增 480 条被动 id 用流水号 P10a~P18a（id 号≠档位，2A 按 candidates
            // 指定 1~6 档）⇒ id 槽号与 def.Slot 全部不一致 ⇒ 282 → 762（282 + 480）。
            Assert.Equal(762, slotReslotted);
        }

        [Fact]
        public void Golden_ActionDistribution_NoDrift()
        {
            var rows = LoadRows();
            int hasAction = 0, explicitNone = 0, noCoverage = 0;
            int fromDef = 0, fromRow = 0;
            int noRowPassive = 0;   // [2026-12-25 条件型被动扩充批] v4-only 条件被动（无表现行、def 无 anim）：单独归账 480 条
            foreach (SkillDefV3 def in LoadLibrary())
            {
                string defAnim = def.AnimSpec ?? "";
                SkillPresentationRowV2 row = null;
                foreach (string key in SkillIdFormat.PresentationKeyCandidates(def.SkillId ?? ""))
                {
                    if (rows.TryGetValue(key, out row) && row != null) break;
                    row = null;
                }
                string rowAnim = row != null ? (row.AnimSpec ?? "") : "";
                // 优先级链的 def 档（S2 终态）：def 非空即命中，显式 none 也是作者意图
                string eff = !string.IsNullOrEmpty(defAnim) ? defAnim : rowAnim;
                if (!string.IsNullOrEmpty(defAnim)) fromDef++; else if (!string.IsNullOrEmpty(rowAnim)) fromRow++;

                string norm = eff.Trim().Trim('_').Trim();
                if (norm.Length == 0)
                {
                    // [规格同步 · 2026-12-25 条件型被动扩充批] v4-only 条件被动（Passive ∧ 无表现行 ∧ def 无 anim）：
                    // 允许无动作来源（运行期回落 def 静音/无动作），单独计 noRowPassive；noCoverage 仍必须 0。
                    if (def.Kind == SkillDefKind.Passive && row == null && string.IsNullOrEmpty(defAnim)) noRowPassive++;
                    else noCoverage++;
                }
                else if (norm == "none" || norm == "-" || norm == "无动作" || norm == "不播放动作" || norm == "无") explicitNone++;
                else hasAction++;
            }
            // S3 同步后终态（S3 报告 §9-2 计划内翻牌）：S3 给原 15 条无覆盖条目补了 def 动作
            // （10 none + 2 emote_point + 1 dodge;dash:8 + 1 swing_sledge + 1 gpower）
            // ⇒ 448/52/15 → 453/62/0；动作来源 def 133 → 148，行 367 不变。
            // 【被动 504 批 B 片翻牌 2026-12-07：453/62/0 → 453/557/0】495 条 CSV 被动入池后，逐条解析命中的都是
            // 表现表的被动行（`anim_spec=none`）⇒ hasAction 一位未动（全是主动），explicitNone +495，
            // fromRow +495（367 → 862），fromDef 不动（148，被动不写 anim_spec）。**noCoverage 必须仍是 0** ——
            // 这才是本锁真正的结构性不变量（每条定义都有动作来源），不是「顺便记一下今天的数」。
            // 【表现层归零波补完 2026-12-07：453/557/0 → 137/873/0】表现表 423 行武器攻击动画归零成 `none`，
            // 其中 **316 条**库条目的有效取值得从「有动作」翻到「显式 none」（其余 107 条被 def 侧非空 anim 遮蔽、
            // 本次改动不影响它们；另有 22 条 def 本身就是 `none`）⇒ hasAction −316、explicitNone +316。
            // fromDef（148）/ fromRow（862）两个来源基数不动：归零只换行值内容，不换「谁提供动作来源」。
            // 【S 系落库波 2026-12-07】并入 main 的 def 侧归零波后基数 54/956 → 78/1004：
            // 新增的 72 条 S 系里 24 条命中 CSV 旧表现行（有动作）、48 条落 explicitNone；来源面 fromDef +48（见下）。
            // 【两类补漏 2026-12-07：档位分布变了，320/762 一个数没变】
            // 4 条 reactive_window（emote_challenge）+ 15 条 dash_move（12 challenge + 3 point）换档到
            // block:0.8;swing_longsword1 / dodge，**但两侧都是「非 none」** ⇒ hasAction / explicitNone /
            // fromDef / fromRow 四个基数全部不动（这正是本锁的价值：它锁的是「动作来源有无」，不是“哪个动作”）。
            // 现档位（实测）：none 258 / challenge 190 / point 68 / thumbsup 36 / summon 7 / dodge 15 / block 4。
            // 【数据级缺口清零批 2026-12-08：320/762 → **319/763**】唯一位移 = `W05_A05a` 缴械由
            // `instant + self`（challenge 档）改 `empower`（七类动作表归 none 档）⇒ hasAction −1、explicitNone +1。
            // 「动作来源有无」四个基数（noCoverage 0 / fromDef 578 / fromRow 504）一字未动。
            // 【小机制片 A 2026-12-08：319/763 → **320/762**】唯一位移 = `W08_A02a` 连弩由 `empower`（占位，
            // 七类表归 none 档）改 `instant + self`（真间隔豁免 buff，七类表归 challenge 档）⇒ 正好把上一批的
            // 那一格翻回来。同样只换动作档，四个来源基数不动。
            // 【元素转换片 2026-12-08（P0-3）：319/763 → **333/749**】唯一位移 = 14 条元素技
            // （W04_A09b/d、W05_A09b/d、W01_A10a/b、W02_A09a/b、W02_A10a/b、W03_A10a/b、W03_A11a/b）
            // 由 empower（七类表 none 档）改 instant（targeting=self ⇒ challenge 档），def 侧 anim_spec 同步改字面量
            // ⇒ hasAction +14、explicitNone −14。「动作来源有无」四个基数（noCoverage 0 / fromDef 578 / fromRow 504）
            // 一字未动 —— 本条锁的正是这个结构不变量，档位换号不影响它。
            // 【合并 2026-12-08：A(+1) + 元素转换(+14) 叠加 ⇒ hasAction 319 → **334**，explicitNone 763 → **748**。】
            Assert.Equal(334, hasAction);   // 七类动作：none 244 / challenge 204 / point 68 / thumbsup 36 / summon 7 / dodge 15 / block 4
            Assert.Equal(748, explicitNone);  // 504 被动 + 244 主动 none
            Assert.Equal(0, noCoverage);
            Assert.Equal(480, noRowPassive);  // [2026-12-25 条件型被动扩充批] v4-only 条件被动 480 条（无表现行）
            Assert.Equal(578, fromDef);    // 七类波：578 主动全部有 def 值
            Assert.Equal(504, fromRow);    // 行档只剩 504 条 CSV 被动   // S 系落库波：+72（新库 id 剥 a 后命中 CSV 旧表现行）
            // 分支守恒（新增数据批忘记登记时先红在这两条）：各分支之和 = 库条数、两来源 + 无行被动 = 库条数。
            Assert.Equal(1562, hasAction + explicitNone + noCoverage + noRowPassive);
            Assert.Equal(1562, fromDef + fromRow + noRowPassive);
        }

        [Fact]
        public void Golden_ByNameCallPointsResolveRows()
        {
            // 6 个按名调用点拆旁路后全靠「候选链接进 GetAction」保住。这里用与宿主同一口径
            // （按名定位池内真实 id → 候选 → 行）复算两条真实探针：
            //   ① CombatPatches.cs:420 的入参正是 ("W01", "格挡反击")
            //   ② SkillPrimitiveRunner.cs:879 走的是 (plan.WuhunId, plan.NameBase)
            var rows = LoadRows();
            SkillPresentationRowV2 counter = ResolveByName(LoadLibrary(), "W01", "格挡反击", rows);
            Assert.NotNull(counter);
            DdActionSpec spec = SkillActionParser.Parse(counter.AnimSpec);
            Assert.True(spec.Blocking, "W01|格挡反击 必须解析出格挡姿态（CombatPatches:420 的反击窗口依赖它）");
            Assert.True(spec.BlockSeconds >= 0.8f);
            Assert.Equal("swing_longsword2", spec.Trigger1);

            SkillPresentationRowV2 slash = ResolveByName(LoadLibrary(), "W01", "剑气斩", rows);
            Assert.NotNull(slash);
            // 【表现层归零波补完 2026-12-07】旧值 swing_longsword1 → none：首段是 `swing_`（武器攻击动画），
            // 播出去会在攻击帧派发真实 Attack（按技能键自动挥一刀）⇒ 归零。按名调用链本身仍必须命中该行。
            Assert.Equal("none", slash.AnimSpec);
        }

        private static SkillPresentationRowV2 ResolveByName(
            IReadOnlyList<SkillDefV3> library, string wuhunId, string name, Dictionary<string, SkillPresentationRowV2> rows)
        {
            foreach (SkillDefV3 def in library)
            {
                if (def == null) continue;
                if (!string.Equals(def.WuhunId, wuhunId, StringComparison.Ordinal)) continue;
                if (!string.Equals(def.Name, name, StringComparison.Ordinal)) continue;
                // 宿主 ResolveSkillId 拆旁路后只归一化，随后 GetAction 走候选链
                foreach (string key in SkillIdFormat.PresentationKeyCandidates(SkillIdFormat.Normalize(def.SkillId)))
                {
                    SkillPresentationRowV2 row;
                    if (rows.TryGetValue(key, out row) && row != null) return row;
                }
                return null;
            }
            return null;
        }

        private static string Coalesce(string a, string b) { return string.IsNullOrEmpty(a) ? b : a; }

        private static string KindOf(SkillDefV3 def)
        {
            return def.Kind == SkillDefKind.Passive ? SkillIdFormat.TypePassive : SkillIdFormat.TypeActive;
        }

        private static Dictionary<string, SkillPresentationRowV2> LoadRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_presentation.csv");
            var errors = new List<string>();
            List<SkillPresentationRowV2> rows =
                SkillCsvV2Parser.ParsePresentationCsv(File.ReadAllText(path), "skill_presentation.csv", errors);
            Assert.True(errors.Count == 0, "表现表解析失败：" + string.Join(" / ", errors));
            var map = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (SkillPresentationRowV2 row in rows)
            {
                string key = SkillIdFormat.Normalize(row.SkillId);
                if (!map.ContainsKey(key)) map[key] = row;
            }
            return map;
        }

        private static IReadOnlyList<SkillDefV3> LoadLibrary()
        {
            SkillBaselineLoadResult r = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, r.Status);
            Assert.Equal(1562, r.Defs.Count);   // [2026-12-25 条件型被动扩充批] 1082 → 1562（+480 条 v4-only 条件被动）
            return r.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 拆旁路源码锁（规格 §8 S2-f 的落地形式）：
    /// 两处「按名/按槽重建基 id」的分支必须消失，否则会重新引入「变体不可区分 + 19 组同名串扰」。
    /// </summary>
    public sealed class PresentationBypassRemovedSourceLockTests
    {
        [Fact]
        public void SourceLock_ChoreographyPresentationSkillId_NoRebuild()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillChoreography.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "private static string PresentationSkillId(LearnedSkill skill)");
            Assert.DoesNotContain("SkillIdFormat.Build", body);
            Assert.Contains("SkillIdFormat.Normalize", body);
        }

        [Fact]
        public void SourceLock_CustomActionsResolveSkillId_NoRebuild()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillCustomActions.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "private static string ResolveSkillId(string wid, string name)");
            Assert.DoesNotContain("SkillIdFormat.Build", body);
            // 兜底必须走候选链，否则 6 个按名调用点全退化成 null
            string getter = SourceLockKit.ExtractMethodBody(src, "public static DdActionSpec GetAction(string wid, string name)");
            Assert.Contains("SkillIdFormat.PresentationKeyCandidates", getter);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 本/远演出对齐（规格 §5.7 裁决 D7）：`SkillCastVisualRules.Build` 的可选第 4 参
    /// （<see cref="SkillPresentationRowV2"/>）让远端按 def → 行 → 默认 同序取值；音效面不从行取。
    /// </summary>
    public sealed class RemoteCastVisualRowAlignmentTests
    {
        [Fact]
        public void Build_DefEmpty_TakesRowValues()
        {
            SkillDefV3 def = Def("CUST_ROW");
            var pres = new SkillPresentationRowV2
            {
                SkillId = "CUST_ROW",
                VfxPreset = "slash",
                VfxColor = "#C79BFF",
                VfxScale = 0.8f,
                SoundKey = "file:beast_claw.wav"
            };
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, "CUST_ROW", pres);
            Assert.False(spec.IsFallback);
            Assert.Equal("slash", spec.VfxPreset);
            Assert.Equal(0xC79BFF, spec.VfxRgb);
            Assert.Equal(0.8f, spec.VfxScale, 4);
            // 本远端演出快照仍不从行取音效（远端只认 def.sound_key；本地音效链已另由 SkillSounds.Resolve 走候选键）
            Assert.NotEqual("beast_claw.wav", spec.SoundName);
        }

        [Fact]
        public void Build_DefWinsOverRow()
        {
            SkillDefV3 def = Def("CUST_ROW");
            def.VfxPreset = "nova";
            def.VfxColor = "#A8E6A1";
            def.VfxScale = 1.4f;
            var pres = new SkillPresentationRowV2
            {
                SkillId = "CUST_ROW", VfxPreset = "slash", VfxColor = "#C79BFF", VfxScale = 0.8f
            };
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, "CUST_ROW", pres);
            Assert.Equal("nova", spec.VfxPreset);
            Assert.Equal(0xA8E6A1, spec.VfxRgb);
            Assert.Equal(1.4f, spec.VfxScale, 4);
        }

        [Fact]
        public void Build_NullRow_KeepsLegacyBehaviour()
        {
            // 缺省第 4 参 = 旧口径（只读 def）；CSV 基线定义不填演出 ⇒ 预设空、色白、缩放 1
            SkillDefV3 def = Def("CUST_ROW");
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, "CUST_ROW");
            Assert.Equal("", spec.VfxPreset);
            Assert.Equal(SkillCastVisualRules.DefaultVfxRgb, spec.VfxRgb);
            Assert.Equal(1f, spec.VfxScale, 4);
        }

        private static SkillDefV3 Def(string skillId)
        {
            var def = new SkillDefV3 { SkillId = skillId, WuhunId = "CUST", Name = "测试", Slot = 1 };
            return def;
        }
    }
}
