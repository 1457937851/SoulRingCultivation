using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 10 真实数据门禁：`data/skill_presentation.csv`（1,028 行 9 列表现规格）+ `data/Sounds/*.wav`
    /// （16-bit PCM 44100 Hz 单声道音效库）。
    ///
    /// 覆盖：编码/换行/表头/列数、`skill_id` 与 504 主动 + 504 被动严格 1:1、旧版同名撞车与孤儿键彻底绝迹、
    /// `anim_spec` 全部能过 <see cref="SkillActionParser"/> 且只使用可用 Animator Trigger、`effect_text` 全非空、
    /// `volume`/`pitch`/`vfx_scale` 数值域、`vfx_preset` 词表、`.wav` 零孤儿零坏头 + 真 PCM 采样规格，
    /// 以及四表全量 <see cref="FourCsvValidator"/> 联合门禁。
    /// </summary>
    public sealed class M2PresentationCsvTests
    {
        private const string PresentationFile = "skill_presentation.csv";
        private const string WuhunFile = "wuhun.csv";
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";

        private const int ExpectedPresentationRows = 1028;
        private const int ExpectedActiveRows = 505;
        private const int ExpectedPassiveRows = 504;

        private const int WavSampleRate = 44100;
        private const int WavChannels = 1;
        private const int WavBitsPerSample = 16;
        private const int MinWavFiles = 25;
        // 文件数防跑飞上界（非音效质量校验）：2026-12-24 器武魂音效批新增 8 个 weapon_*.wav 后盘面 40 个（32→40）。
        // 只防目录被误塞膨胀；单文件格式/时长/峰值/引用关系仍逐张硬检（见下方循环）。
        private const int MaxWavFiles = 45;
        private const double MinWavSeconds = 0.18;
        private const double MaxWavSeconds = 0.95;
        private const double MinWavPeak = 0.50;
        private const double MaxWavPeak = 0.85;

        /// <summary>`vfx_preset` 闭集词表（§14.3 建议词表，工单 10 封口）。</summary>
        private static readonly string[] VfxPresetVocabulary =
        {
            "slash", "pierce", "blunt", "nova", "burst", "cone", "line", "beam", "dash",
            "chain", "zone", "shield", "heal", "support", "summon_phantom", "wall", "seal",
            "orbit", "trap", "food"
        };

        /// <summary>
        /// 可用的 Animator Trigger 白名单（§14.2 的可用动作 + `SoulSkillFx` 已在实际使用的名字）。
        /// 解析器对触发器名不做校验，写错只会静默不播，所以这里必须逐字钉死。
        /// </summary>
        private static readonly string[] AnimatorTriggers =
        {
            "swing_longsword0", "swing_longsword1", "swing_longsword2", "sword_secondary",
            "greatsword0", "greatsword1", "greatsword2", "greatsword_secondary",
            "swing_axe", "swing_axe0", "swing_axe1", "swing_axe2", "axe_secondary",
            "battleaxe_attack0", "battleaxe_attack1", "battleaxe_attack2", "battleaxe_secondary",
            "dualaxes0", "dualaxes1", "dualaxes2", "dualaxes3", "dualaxes_secondary",
            "swing_hammer", "swing_sledge", "mace_secondary",
            "spear_poke", "spear_throw", "atgeir_attack0", "atgeir_attack1", "atgeir_attack2", "atgeir_secondary",
            "knife_stab", "knife_stab0", "knife_stab1", "knife_stab2", "knife_secondary",
            "dual_knives", "dual_knives0", "dual_knives1", "dual_knives2", "dual_knives_secondary",
            "unarmed_attack0", "unarmed_attack1", "unarmed_kick",
            "bow_fire", "bow_aim", "crossbow_fire", "reload_crossbow", "reload_crossbow_done",
            "staff_fireball0", "staff_fireball1", "staff_rapidfire", "staff_shield", "staff_summon",
            "staff_charging", "staff_charge_attack", "staff_thrust", "staff_thunder", "staff_frostorb",
            "staff_lightningshot", "staff_trollsummon", "recharge_lightningstaff",
            "swing_pickaxe", "swing_hoe", "scything", "shovel0", "shovel1", "shovel2", "shovel_secondary",
            "fishingrod_throw", "place_feast",
            "dodge", "gpower", "jump", "stagger", "knockdown", "attack_abort", "eat", "interact",
            "emote_roar", "emote_challenge", "emote_cheer", "emote_flex", "emote_point", "emote_wave",
            "emote_bow", "emote_kneel", "emote_sit", "emote_cower", "emote_cry", "emote_despair",
            "emote_laugh", "emote_shrug", "emote_headbang", "emote_dance", "emote_thumbsup",
            "emote_comehere", "emote_nonono", "emote_blowkiss", "emote_toast", "emote_rest",
            "emote_relax", "emote_vibe", "emote_loveyou", "emote_drink",
            "death0", "death1", "death2"
        };

        /// <summary>
        /// 20 条手写定制技的动作规格迁移结果（旧 `data/skill_actions.csv` 原文 → 新 `skill_id`）。
        /// `无动作`/`不播放动作`/`none` 统一写 `none`；`blocking和swing_longsword2` 拆成 `block:0.8;swing_longsword2`
        /// （解析器把 `block:` 后的整段当数字，`block:0.8+触发器` 会把触发器名吞掉，所以必须用 `;` 分段）。
        ///
        /// <para>
        /// 【表现层归零波补完 2026-12-07，尘拍板】没有任何技能需要「砍一刀/射一箭」这个**真实 Attack**：
        /// 武器攻击 Trigger 播到 Animator 上时，Valheim 会在攻击帧派发同名动画事件 ⇒ 走一遍真实攻击流程，
        /// 表现就是「按技能键自动挥一刀」。故表里凡第一分号段是武器攻击动画前缀的行，`anim_spec` 一律归零成 `none`。
        /// 本表随之翻牌 10 条：W01_A01（swing_longsword1）/ W01_A03（sword_secondary）/ W02_A01·W02_A03（swing_sledge）/
        /// W02_A02·W02_A09（atgeir_secondary）/ W02_A04（greatsword2）/ W02_A05（dualaxes1）/
        /// W03_A01（swing_sledge）/ W03_A02（greatsword1）—— 全部 `→ none`。
        /// 未翻牌的 3 条：W01_A06 首段是 `block:`（格挡姿态，属保留集）、W02_A06 是 `emote_roar`（保留集）、
        /// 其余本来就是 `none`。
        /// </para>
        /// </summary>
        private static readonly Dictionary<string, string> MigratedCustomAnim = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "W01_A01", "none" },
            { "W01_A02", "none" },
            { "W01_A03", "none" },
            { "W01_A04", "none" },
            { "W01_A05", "none" },
            { "W01_A06", "block:0.8;swing_longsword2" },
            { "W01_A07", "none" },
            { "W01_A08", "none" },
            { "W01_A09", "none" },
            { "W02_A01", "none" },
            { "W02_A02", "none" },
            { "W02_A03", "none" },
            { "W02_A04", "none" },
            { "W02_A05", "none" },
            { "W02_A06", "emote_roar" },
            { "W02_A07", "none" },
            { "W02_A08", "none" },
            { "W02_A09", "none" },
            { "W03_A01", "none" },
            { "W03_A02", "none" }
        };

        /// <summary>第一梯队招牌武魂（1/9 槽必须带专属 `vfx_preset`，供工单 11 招牌精修驱动）。</summary>
        private static readonly string[] FirstTierWuhunIds =
        {
            "W01", "W02", "W03", "W04", "W07", "W10", "W18", "B05",
            "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08"
        };

        /// <summary>
        /// 招牌 1/9 槽的专属 `vfx_preset`（与 `W22` 灵肴鼎一起钉死）。
        /// 【规格同步 · 2026-12-22 预设按形状重配】尘拍板全主动 `vfx_preset` 按 v4 实际形状（targeting + dash 例外）统一重配：
        /// 本表逐行改钉**重配后的值**（仍逐行全等，不是放宽）：self → support（带 dash 载荷 → line）、
        /// enemy_circle_*/world_terrain → nova、enemy_line → line、enemy_front_single → cone。
        /// 例外：`W18_A09` 属 13 条「无 v4 主动技能命中的旧主动表现行」之一（不在重配集内），保持原值 `seal`。
        /// </summary>
        private static readonly Dictionary<string, string> SignaturePresets = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "W01_A01", "support" }, { "W01_A09", "support" },
            { "W02_A01", "support" }, { "W02_A09", "support" },
            { "W03_A01", "support" }, { "W03_A09", "support" },
            { "W04_A01", "nova" }, { "W04_A09", "support" },
            { "W07_A01", "cone" }, { "W07_A09", "support" },
            { "W10_A01", "nova" }, { "W10_A09", "nova" },
            { "W18_A01", "support" }, { "W18_A09", "seal" },
            { "B05_A01", "support" }, { "B05_A09", "nova" },
            { "S01_A01", "support" }, { "S01_A09", "nova" },
            { "S02_A01", "support" }, { "S02_A09", "nova" },
            { "S03_A01", "support" }, { "S03_A09", "nova" },
            { "S04_A01", "support" }, { "S04_A09", "nova" },
            { "S05_A01", "support" }, { "S05_A09", "nova" },
            { "S06_A01", "support" }, { "S06_A09", "nova" },
            { "S07_A01", "support" }, { "S07_A09", "nova" },
            { "S08_A01", "support" }, { "S08_A09", "nova" },
            { "W22_A01", "support" }, { "W22_A02", "support" }, { "W22_A03", "support" },
            { "W22_A04", "support" }, { "W22_A05", "support" }, { "W22_A06", "nova" },
            { "W22_A07", "nova" }, { "W22_A08", "nova" }, { "W22_A09", "nova" }
        };

        // ============================================================================================
        // 1. 编码 / 表头 / 行数 / 主键
        // ============================================================================================

        [Fact]
        public void PresentationCsv_IsPipeSeparatedUtf8NoBomLf_WithOneThousandAndTwentyEightRows()
        {
            byte[] bytes = ReadDataFile(PresentationFile);
            AssertCleanUtf8Lf(bytes, PresentationFile, ExpectedPresentationRows);
            Assert.Equal(string.Join("|", SkillCsvV2Parser.PresentationColumns), FirstLine(bytes));

            var rows = ParsePresentationRows();
            Assert.Equal(ExpectedPresentationRows, rows.Count);
            Assert.Equal(FourCsvValidator.ExpectedPresentationCount, rows.Count);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                Assert.False(string.IsNullOrWhiteSpace(row.SkillId), "存在空 skill_id");
                Assert.True(seen.Add(row.SkillId), "skill_id 重复：" + row.SkillId);
            }
            Assert.Equal(ExpectedPresentationRows, seen.Count);

            // 列数：每一行按 `|` 切开必须精确 9 列（effect_text 里不允许出现分隔符）
            string[] lines = Decode(bytes).Split('\n');
            for (int i = 1; i < lines.Length - 1; i++)
            {
                Assert.Equal(9, lines[i].Split('|').Length);
            }
        }

        [Fact]
        public void PresentationCsv_UsesOnlySlugSkillIds_NoLegacyNameCollisions()
        {
            // 旧链的撞车主键是「武魂名|技能名」，例如 B15|死亡分裂、B16|攀爬、B20|死亡分裂；
            // 孤立的音效键是 W01|嗜血、W01|铁壁。新表主键必须是 <wid>_<A|P><slot:00>，不允许出现分隔符。
            // 2026-12-24 器武魂音效批：新增 6 条共享定义表现行（`SHARED_BLINK` 等），id 形态合法白名单 = WBS 槽位 id ∪ SHARED_* 六名。
            string[] sharedIds = { "SHARED_BLINK", "SHARED_CASTLE", "SHARED_CLEANSE", "SHARED_HASTE", "SHARED_TAUNT", "SHARED_WARCRY" };
            var rows = ParsePresentationRows();
            int sharedSeen = 0;
            foreach (var row in rows)
            {
                Assert.DoesNotContain("|", row.SkillId);
                Assert.DoesNotContain("#", row.SkillId);
                if (row.SkillId.StartsWith("SHARED_", StringComparison.Ordinal))
                {
                    Assert.Contains(row.SkillId, sharedIds);
                    sharedSeen++;
                    continue;
                }
                Assert.Matches("^[WBS][0-9]{2}_[AP][0-9]{2}$", row.SkillId);
            }
            Assert.Equal(sharedIds.Length, sharedSeen);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows) ids.Add(row.SkillId);
            Assert.DoesNotContain("B15|死亡分裂", ids);
            Assert.DoesNotContain("B20|死亡分裂", ids);
            Assert.DoesNotContain("B16|攀爬", ids);
            Assert.DoesNotContain("W01|嗜血", ids);
            Assert.DoesNotContain("W01|铁壁", ids);
        }

        // ============================================================================================
        // 2. 与主/被动表严格 1:1
        // ============================================================================================

        [Fact]
        public void PresentationCsv_AlignsOneToOneWithAllActiveAndPassiveSkills()
        {
            // 2026-12-24 器武魂音效批：表现表行集合 = active + passive CSV 主键（505+504=1009）
            // ∪ v4-only 主动基 ID 闭集（19 条：13 条 W 槽 10~12/槽 10 + 6 条 SHARED_*，从随包内置库实测派生）。
            // 两边都只准是这个并集：少任何一条（含 v4-only 闭集）报缺，多任何一条报孤儿（没有放宽）。
            var presentation = ParsePresentationRows();
            var presentationIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in presentation) presentationIds.Add(row.SkillId);

            var active = ParseActiveRows();
            var passive = ParsePassiveRows();
            Assert.Equal(ExpectedActiveRows, active.Count);
            Assert.Equal(ExpectedPassiveRows, passive.Count);

            var owner = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in active) Assert.True(owner.Add(row.SkillId), "主动 skill_id 重复：" + row.SkillId);
            foreach (var row in passive) Assert.True(owner.Add(row.SkillId), "被动 skill_id 重复：" + row.SkillId);
            Assert.Equal(FourCsvValidator.ExpectedOwnedPresentationCount, owner.Count);

            string[] extraIds = RealPresentationExtraIds.Derive();
            Assert.Equal(FourCsvValidator.ExpectedExtraPresentationCount, extraIds.Length);
            var expectedOwner = new HashSet<string>(owner, StringComparer.Ordinal);
            foreach (string id in extraIds)
            {
                Assert.True(expectedOwner.Add(id), "v4-only 闭集条目与 active+passive 主键重叠：" + id);
            }
            Assert.Equal(ExpectedPresentationRows, expectedOwner.Count);

            foreach (string id in expectedOwner)
            {
                Assert.True(presentationIds.Contains(id), "表现表缺少 skill_id：" + id);
            }
            foreach (string id in presentationIds)
            {
                Assert.True(expectedOwner.Contains(id), "表现表出现孤儿 skill_id（主被动表与 v4-only 闭集都没有）：" + id);
            }
        }

        [Fact]
        public void PresentationCsv_EverySignatureAndW22SlotIsCovered()
        {
            var byId = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (var row in ParsePresentationRows()) byId[row.SkillId] = row;

            foreach (string wid in FirstTierWuhunIds)
            {
                Assert.True(byId.ContainsKey(wid + "_A01"), wid + " 缺少 1 号招牌槽表现行");
                Assert.True(byId.ContainsKey(wid + "_A09"), wid + " 缺少 9 号收尾槽表现行");
            }
            for (int slot = 1; slot <= 9; slot++)
            {
                string id = "W22_A" + slot.ToString("00", CultureInfo.InvariantCulture);
                Assert.True(byId.ContainsKey(id), "灵肴鼎缺少表现行：" + id);
                Assert.True(byId.ContainsKey("W22_P" + slot.ToString("00", CultureInfo.InvariantCulture)),
                    "灵肴鼎缺少被动表现行：W22_P" + slot.ToString("00", CultureInfo.InvariantCulture));
            }
            Assert.True(byId.ContainsKey("W22_A10"), "灵肴鼎缺少第 10 主动槽表现行：W22_A10");
        }

        // ============================================================================================
        // 3. anim_spec 全部可解析
        // ============================================================================================

        [Fact]
        public void PresentationCsv_EveryAnimSpecIsParsableBySkillActionParser()
        {
            foreach (var row in ParsePresentationRows())
            {
                Assert.False(string.IsNullOrWhiteSpace(row.AnimSpec), row.SkillId + " 的 anim_spec 为空");
                Assert.DoesNotContain("spin", row.AnimSpec);

                // 【表现层归零波补完 2026-12-07】第一分号段只允许落在保留集内——
                // 禁止再出现武器攻击动画前缀（swing_/gpower/spear_/knife_/atgeir_/bow_fire/crossbow_fire/
                // unarmed_/fist_/kick/staff_/greatsword/sword_/axe_/battleaxe_/club_/mace_/polearm/halberd/dualaxes）。
                // 理由：这些 Trigger 在攻击帧会派发 Valheim 同名动画事件 ⇒ 真实 Attack（按技能键自动挥一刀/射一箭）。
                // 判据只看第一分号段（后续 `dash:`/`delay:`/`block:`/`seg:` 等语法段不参与分类）。
                Assert.False(IsWeaponAttackAnim(row.AnimSpec),
                    row.SkillId + " 的 anim_spec 仍在播武器攻击动画：" + row.AnimSpec);

                var spec = SkillActionParser.Parse(row.AnimSpec);
                Assert.Equal(row.AnimSpec, spec.Raw);

                bool hasShape = spec.ExplicitNone || spec.Blocking || spec.Hold || spec.Segment
                                || !string.IsNullOrEmpty(spec.Trigger1);
                Assert.True(hasShape, row.SkillId + " 的 anim_spec '" + row.AnimSpec + "' 解析后既不是显式无动作，也没有任何动作成分");

                if (spec.ExplicitNone)
                {
                    Assert.Empty(spec.Raw.Replace("none", "").Replace("无动作", "").Replace("不播放动作", "").Trim());
                }
                if (!string.IsNullOrEmpty(spec.Trigger1))
                {
                    Assert.Contains(spec.Trigger1, AnimatorTriggers);
                }
                if (!string.IsNullOrEmpty(spec.Trigger2))
                {
                    Assert.Contains(spec.Trigger2, AnimatorTriggers);
                }
            }
        }

        [Fact]
        public void PresentationCsv_MigratesAllTwentyHandWrittenCustomSkillActions()
        {
            var byId = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (var row in ParsePresentationRows()) byId[row.SkillId] = row;

            Assert.Equal(20, MigratedCustomAnim.Count);
            // 20 条定制技的逐行 AnimSpec 锁（旧 `data/skill_actions.csv` 原文迁移结果）。
            foreach (var pair in MigratedCustomAnim)
            {
                SkillPresentationRowV2 row;
                Assert.True(byId.TryGetValue(pair.Key, out row), "缺少定制技表现行：" + pair.Key);
                Assert.Equal(pair.Value, row.AnimSpec);
            }

            // 定制技里明确「无动作」的 8 条必须是显式 none（不能留空、也不能退化成默认动作）
            string[] noneIds = { "W01_A02", "W01_A04", "W01_A05", "W01_A07", "W01_A08", "W01_A09", "W02_A07", "W02_A08" };
            foreach (string id in noneIds)
            {
                SkillPresentationRowV2 row;
                Assert.True(byId.TryGetValue(id, out row));
                Assert.True(SkillActionParser.Parse(row.AnimSpec).ExplicitNone, id + " 必须显式无动作（实际 " + row.AnimSpec + "）");
            }

            // 格挡反击：parse 后必须同时拿到「格挡姿态 + 第二段反击动作」。
            // 首段是 `block:`（保留集）⇒ 本行未参与归零波，第二段的 swing_longsword2 原样保留。
            var counter = SkillActionParser.Parse(byId["W01_A06"].AnimSpec);
            Assert.True(counter.Blocking, "W01_A06 必须带格挡姿态");
            Assert.True(counter.BlockSeconds >= 0.8f,
                "W01_A06 格挡时长至少 0.8 秒（实际 " + counter.BlockSeconds.ToString(CultureInfo.InvariantCulture) + "）");
            Assert.Equal("swing_longsword2", counter.Trigger1);
        }

        [Fact]
        public void PresentationCsv_SignatureSlotsCarryDedicatedPresetAndNoWeaponAttackAnim()
        {
            // 【表现层归零波补完 2026-12-07】本测试从「招牌 1/9 槽必须 ≥ 2 段动作」改判为「招牌行同样不得再播武器攻击动画」。
            // 原因：招牌技不再配真实攻击动画（动画帧会派发 Valheim 攻击事件 = 自动挥一刀），
            // 招牌表现从此只剩 `vfx_preset` + 音效；原 `Trigger2 != empty || Delay > 0` 的两段动作要求已随决策退役。
            // `vfx_preset` / `vfx_scale` 两条招牌专属锁**不变**（本次决策不涉及其它列）。
            var byId = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (var row in ParsePresentationRows()) byId[row.SkillId] = row;

            foreach (var pair in SignaturePresets)
            {
                SkillPresentationRowV2 row;
                Assert.True(byId.TryGetValue(pair.Key, out row), "缺少招牌表现行：" + pair.Key);
                Assert.InRange(row.VfxScale, 1.2f, 2.2f);

                Assert.Equal(pair.Value, row.VfxPreset);

                Assert.False(IsWeaponAttackAnim(row.AnimSpec),
                    pair.Key + " 是招牌技，anim_spec 仍在播武器攻击动画（实际 " + row.AnimSpec + "）");
                Assert.True(IsPreservedAnimFirstSegment(row.AnimSpec),
                    pair.Key + " 的 anim_spec 首段不在保留集内（实际 " + row.AnimSpec + "）");
            }

            // W22 灵肴鼎 5 条魂肴（原钉 food，做工单 11 招牌精修靶）；[规格同步 · 2026-12-22 预设按形状重配]
            // 这 5 行在 v4 里都是 self 且无 dash 载荷 ⇒ 按重配规则改钉 support（仍逐行全等，不是放宽）。
            for (int slot = 1; slot <= 5; slot++)
            {
                string id = "W22_A" + slot.ToString("00", CultureInfo.InvariantCulture);
                Assert.Equal("support", byId[id].VfxPreset);
            }
        }

        /// <summary>
        /// `anim_spec` 保留集（第一分号段的形态）——凡是**不**命中本集的，就是会触发 Valheim 真实攻击事件的
        /// 武器攻击动画，必须归零成 `none`（表现层归零波补完 2026-12-07 判据）。
        /// 保留：`none` / `emote_*` / `dodge` / `jump` / `block:*` / `reload_crossbow_done` / `eat` / `place_feast`。
        /// </summary>
        private static readonly string[] PreservedAnimFirstSegments =
        {
            "none", "dodge", "jump", "reload_crossbow_done", "eat", "place_feast"
        };

        /// <summary>保留集的前缀形态（`emote_*` 与 `block:*` 带参）。</summary>
        private static readonly string[] PreservedAnimFirstSegmentPrefixes = { "emote_", "block:" };

        private static bool IsPreservedAnimFirstSegment(string animSpec)
        {
            if (string.IsNullOrEmpty(animSpec)) return false;
            string first = animSpec.Split(';')[0].Trim();
            foreach (string exact in PreservedAnimFirstSegments)
            {
                if (string.Equals(first, exact, StringComparison.Ordinal)) return true;
            }
            foreach (string prefix in PreservedAnimFirstSegmentPrefixes)
            {
                if (first.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 武器攻击动画前缀名单（与归零波脚本判据逐字一致）。这些 Trigger 在攻击帧会派发 Valheim 同名动画事件，
        /// 走一遍真实 Attack 流程（按技能键自动挥一刀/射一箭）——技能施放一律不得使用。
        /// </summary>
        private static readonly string[] WeaponAttackAnimPrefixes =
        {
            "swing_", "gpower", "spear_", "knife_", "atgeir_", "bow_fire", "crossbow_fire",
            "unarmed_", "fist_", "kick", "staff_", "greatsword", "sword_", "axe_",
            "battleaxe_", "club_", "mace_", "polearm", "halberd", "dualaxes"
        };

        private static bool IsWeaponAttackAnim(string animSpec)
        {
            if (string.IsNullOrEmpty(animSpec)) return false;
            string first = animSpec.Split(';')[0].Trim();
            foreach (string prefix in WeaponAttackAnimPrefixes)
            {
                if (first.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 4. 数值域 / 文本 / 词表
        // ============================================================================================

        [Fact]
        public void PresentationCsv_EveryRowFillsReadableTextAndSaneMixParameters()
        {
            foreach (var row in ParsePresentationRows())
            {
                Assert.False(string.IsNullOrWhiteSpace(row.EffectText), row.SkillId + " 的 effect_text 为空");
                Assert.DoesNotContain("|", row.EffectText);
                Assert.DoesNotContain("\r", row.EffectText);
                Assert.DoesNotContain("\n", row.EffectText);
                Assert.True(row.EffectText.Length >= 8, row.SkillId + " 的 effect_text 太短：" + row.EffectText);

                Assert.InRange(row.Volume, 0.5f, 1.0f);
                Assert.InRange(row.Pitch, 0.75f, 1.25f);
                Assert.InRange(row.VfxScale, 0.6f, 2.2f);

                Assert.Contains(row.VfxPreset, VfxPresetVocabulary);
                Assert.False(string.IsNullOrWhiteSpace(row.VfxColor), row.SkillId + " 的 vfx_color 为空");
                Assert.Matches("^#[0-9A-Fa-f]{6}$", row.VfxColor);

                // 全行 sound_key 允许两种形态：自建 `file:<name>.wav` 或原版 prefab 键（`sfx_*` / `Enemy_*`）
                // （2026-12-24 兽/首領音效批：prefab 键不由本仓盘面校验，运行时从 ZNetScene 取件）
                if (!SkillCsvV2Parser.IsVanillaPrefabSoundKey(row.SoundKey))
                {
                    Assert.StartsWith("file:", row.SoundKey);
                    Assert.EndsWith(".wav", row.SoundKey);
                }
            }
        }

        [Theory]
        [InlineData("sfx_wolf_alerted", true)]
        [InlineData("sfx_Bonemass_punch_start", true)]
        [InlineData("Enemy_Barka_Idle", true)]
        [InlineData("Enemy_Barka_Attack_HeavySwings", true)]
        [InlineData("sfx_", false)]
        [InlineData("Enemy_", false)]
        [InlineData("sfx_bad-name", false)]
        [InlineData("SFX_upper", false)]
        [InlineData("file:weapon_hit.wav", false)]
        [InlineData("none", false)]
        [InlineData("", false)]
        public void VanillaPrefabSoundKey_ShapeClosedSet(string raw, bool expected)
        {
            Assert.Equal(expected, SkillCsvV2Parser.IsVanillaPrefabSoundKey(raw));
        }

        [Fact]
        public void PresentationCsv_BeastAndBossActiveRows_UseVanillaPrefabSoundKeys()
        {
            // 2026-12-24 兽/首領音效批：B01~B28 + S01~S08：36 武魂 × 9 主动 = 324 条 base 表现行，
            // sound_key 一律为原版 prefab 名（sfx_* / Enemy_*），volume=0.85、pitch=1.00。
            var rows = ParsePresentationRows();
            int beastBossActive = 0;
            foreach (var row in rows)
            {
                string id = row.SkillId;
                if (id.StartsWith("SHARED_", StringComparison.Ordinal)) continue; // 6 条共享哨兵不属 B/S 武魂
                if (id.Length < 6 || (id[0] != 'B' && id[0] != 'S')) continue;
                if (!id.Contains("_A", StringComparison.Ordinal)) continue; // 只锁主动行
                beastBossActive++;
                Assert.True(SkillCsvV2Parser.IsVanillaPrefabSoundKey(row.SoundKey),
                    id + " 的 sound_key 必须是原版 prefab 名（sfx_* / Enemy_*），实际：" + row.SoundKey);
                Assert.Equal(0.85f, row.Volume, 3);
                Assert.Equal(1.00f, row.Pitch, 3);
            }
            Assert.Equal(324, beastBossActive);
        }

        [Fact]
        public void PresentationCsv_PrefabKeySkippedOnDisk_ButBadPrefabShapeStillRejected()
        {
            // 原版 prefab 键放行不是「任意字符串都能写」：写出非 sfx_*/Enemy_* 闭集形状（如 sfx_bad-name）仍按 wav 口径报缺。
            string soundsDir = SoundsDir();
            string text = Encoding.UTF8.GetString(ReadDataFile(PresentationFile));
            string[] lines = text.Split('\n');
            bool replaced = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("W01_A01|", StringComparison.Ordinal)) continue;
                string[] cols = lines[i].Split('|');
                cols[3] = "sfx_bad-name";
                lines[i] = string.Join("|", cols);
                replaced = true;
                break;
            }
            Assert.True(replaced, "没找到 W01_A01 表现行");
            FourCsvValidatorOptions options = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            options.ExtraPresentationSkillIds = RealPresentationExtraIds.Derive();
            FourCsvValidationReport report = FourCsvValidator.Validate(
                FourCsvSourceData.FromBytes(
                    ReadDataFile(WuhunFile), ReadDataFile(ActiveFile), ReadDataFile(PassiveFile), Encoding.UTF8.GetBytes(string.Join("\n", lines))),
                options);
            Assert.False(report.IsValid);
            Assert.Contains(report.Errors, e => e.Contains("sfx_bad-name") && e.Contains(".wav"));
        }

        // ============================================================================================
        // 5. .wav 音效库：零孤儿、零坏头、真 PCM 规格
        // ============================================================================================

        [Fact]
        public void Sounds_EveryWavIsPcm16Mono44kAndReferencedByPresentationCsv()
        {
            string soundsDir = SoundsDir();
            Assert.True(Directory.Exists(soundsDir), "找不到音效目录：" + soundsDir);

            string[] files = Directory.GetFiles(soundsDir, "*.wav", SearchOption.TopDirectoryOnly);
            Assert.InRange(files.Length, MinWavFiles, MaxWavFiles);

            var referenced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in ParsePresentationRows())
            {
                // 原版 prefab 键（sfx_* / Enemy_*）不是自建 wav，不进 wav 双向核对
                if (SkillCsvV2Parser.IsVanillaPrefabSoundKey(row.SoundKey)) continue;
                referenced.Add(SkillCsvV2Parser.NormalizeSoundKey(row.SoundKey));
            }
            Assert.True(referenced.Count >= MinWavFiles, "表现表引用的 wav 太少：" + referenced.Count);

            var onDisk = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                Assert.True(onDisk.Add(name), "音效目录出现重名文件：" + name);
                byte[] bytes = File.ReadAllBytes(file);

                string reason;
                Assert.True(FourCsvValidator.IsValidPcm16Wav(bytes, out reason), name + " 不是可播放的 16-bit PCM WAV：" + reason);

                int fmtOffset, fmtSize, dataOffset, dataSize;
                Assert.True(FindChunk(bytes, "fmt ", out fmtOffset, out fmtSize), name + " 缺少 fmt chunk");
                Assert.True(FindChunk(bytes, "data", out dataOffset, out dataSize), name + " 缺少 data chunk");

                // 非技能事件音效（如升级音效 levelup_fanfare.wav）是成品乐句（立体声/1.90s H 版切片），
                // 不走技能音效的单声道 / 时长 / 峰值门；PCM 16-bit 容器已由上方 IsValidPcm16Wav 校验。
                bool isEventSound = EventAudioCatalog.IsEventSoundFile(name);
                Assert.Equal(1, ReadU16(bytes, fmtOffset));                        // audio_format = 整数 PCM
                if (!isEventSound)
                {
                    Assert.Equal(WavChannels, ReadU16(bytes, fmtOffset + 2));       // 单声道
                }
                Assert.Equal(WavSampleRate, (int)ReadU32(bytes, fmtOffset + 4));     // 44100 Hz
                Assert.Equal(WavBitsPerSample, ReadU16(bytes, fmtOffset + 14));     // 16-bit

                int frames = dataSize / 2;
                double seconds = frames / (double)WavSampleRate;

                // silence.wav 是归零期静音占位 wav（峰值恒 0、时长 0.1s），豁免时长 [0.18,0.95]s
                // 与峰值 [0.50,0.85] 两门；其余技能音效 wav 仍按原门校验。
                bool isSilence = string.Equals(name, "silence.wav", StringComparison.Ordinal);
                if (!isSilence && !isEventSound)
                {
                    Assert.InRange(seconds, MinWavSeconds, MaxWavSeconds);

                    double peak = PeakAmplitude(bytes, dataOffset, frames);
                    Assert.InRange(peak, MinWavPeak, MaxWavPeak);
                }
            }

            // 双向零遗漏：磁盘上的每个 wav 都被引用，引用的每个 wav 都在磁盘上。
            // m4-02 切片 C1：MorphAudioCatalog.MorphSoundFiles 为合法白名单并集（非技能变身音效走代码直播，不经表现表），
            // 豁免孤儿报错；反向门禁：清单内每个文件必须真实在盘（防误删后运行时静默无声）。
            string[] morphFiles = MorphAudioCatalog.MorphSoundFiles;
            Assert.True(morphFiles != null && morphFiles.Length > 0, "MorphAudioCatalog.MorphSoundFiles 为空");

            var missing = new List<string>();
            foreach (string key in referenced) if (!onDisk.Contains(key)) missing.Add(key);
            missing.Sort(StringComparer.Ordinal);
            Assert.True(missing.Count == 0, "表现表引用了不存在的 wav：" + string.Join(", ", missing));

            var missingMorph = new List<string>();
            foreach (string key in morphFiles) if (!onDisk.Contains(key)) missingMorph.Add(key);
            missingMorph.Sort(StringComparer.Ordinal);
            Assert.True(missingMorph.Count == 0, "MorphAudioCatalog 声明的变身音效在磁盘上不存在：" + string.Join(", ", missingMorph));

            // 非技能事件音效白名单（2026-12-19 升级音效）：同样豁免孤儿，且反向门禁必须真实在盘。
            string[] eventFiles = EventAudioCatalog.EventSoundFiles;
            Assert.True(eventFiles != null && eventFiles.Length > 0, "EventAudioCatalog.EventSoundFiles 为空");
            var missingEvent = new List<string>();
            foreach (string key in eventFiles) if (!onDisk.Contains(key)) missingEvent.Add(key);
            missingEvent.Sort(StringComparer.Ordinal);
            Assert.True(missingEvent.Count == 0, "EventAudioCatalog 声明的事件音效在磁盘上不存在：" + string.Join(", ", missingEvent));

            var orphans = new List<string>();
            foreach (string key in onDisk)
            {
                if (referenced.Contains(key)) continue;
                if (MorphAudioCatalog.IsMorphSoundFile(key)) continue;
                if (EventAudioCatalog.IsEventSoundFile(key)) continue;
                if (PlaceholderAudioCatalog.IsPlaceholderSoundFile(key)) continue;
                if (RetiredAudioCatalog.IsRetiredSoundFile(key)) continue;
                orphans.Add(key);
            }
            orphans.Sort(StringComparer.Ordinal);
            Assert.True(orphans.Count == 0, "音效目录存在零引用孤儿 wav：" + string.Join(", ", orphans));

            // 2026-12-24 器武魂音效批：零引用占位白名单（silence.wav）反向门禁 —— 清单内文件必须在盘。
            string[] placeholderFiles = PlaceholderAudioCatalog.PlaceholderSoundFiles;
            Assert.True(placeholderFiles != null && placeholderFiles.Length > 0, "PlaceholderAudioCatalog.PlaceholderSoundFiles 为空");
            var missingPlaceholder = new List<string>();
            foreach (string key in placeholderFiles) if (!onDisk.Contains(key)) missingPlaceholder.Add(key);
            Assert.True(missingPlaceholder.Count == 0,
                "PlaceholderAudioCatalog 声明的占位音效在磁盘上不存在：" + string.Join(", ", missingPlaceholder));

            // 2026-12-24 兽/首領音效批：退役零引用白名单（B/S 改用 prefab 后失引用的 10 个 wav）反向门禁
            string[] retiredFiles = RetiredAudioCatalog.RetiredSoundFiles;
            Assert.True(retiredFiles != null && retiredFiles.Length > 0, "RetiredAudioCatalog.RetiredSoundFiles 为空");
            var missingRetired = new List<string>();
            foreach (string key in retiredFiles) if (!onDisk.Contains(key)) missingRetired.Add(key);
            Assert.True(missingRetired.Count == 0,
                "RetiredAudioCatalog 声明的退役音效在磁盘上不存在：" + string.Join(", ", missingRetired));
        }

        // ============================================================================================
        // 6. 四表全量联合门禁
        // ============================================================================================

        [Fact]
        public void PresentationCsv_PassesFourCsvValidatorFullGate_WithRealWavLibrary()
        {
            string soundsDir = SoundsDir();
            FourCsvValidatorOptions options = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            options.ExtraPresentationSkillIds = RealPresentationExtraIds.Derive();
            var report = FourCsvValidator.Validate(
                FourCsvSourceData.FromBytes(
                    ReadDataFile(WuhunFile),
                    ReadDataFile(ActiveFile),
                    ReadDataFile(PassiveFile),
                    ReadDataFile(PresentationFile)),
                options);

            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);
            Assert.Equal(505, report.ActiveCount);
            Assert.Equal(504, report.PassiveCount);
            Assert.Equal(1028, report.PresentationCount);
        }

        [Fact]
        public void PresentationCsv_FourCsvValidator_ExtraSetIsClosed_NotARelaxation()
        {
            // 2026-12-24 器武魂音效批：允许 v4-only 主动基 ID 出现表现行，但闭集不得被当成「任意孤儿都放行」的钥匙。
            // 三重负控：① 闭集漏一条 → 报缺；② 闭集多写一条不存在的 id → 报缺；③ 在闭集之外搵一行孤儿 → 仍报孤儿。
            string soundsDir = SoundsDir();
            string[] extras = RealPresentationExtraIds.Derive();
            FourCsvSourceData source = FourCsvSourceData.FromBytes(
                ReadDataFile(WuhunFile), ReadDataFile(ActiveFile), ReadDataFile(PassiveFile), ReadDataFile(PresentationFile));

            FourCsvValidatorOptions dropped = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            dropped.ExtraPresentationSkillIds = new[] { extras[1] };
            FourCsvValidationReport droppedReport = FourCsvValidator.Validate(source, dropped);
            Assert.False(droppedReport.IsValid);
            Assert.Contains(droppedReport.Errors, e => e.Contains(extras[0]) && e.Contains("孤儿表现行"));

            FourCsvValidatorOptions unknown = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            var withBogus = new List<string>(extras) { "W99_A01" };
            unknown.ExtraPresentationSkillIds = withBogus;
            FourCsvValidationReport unknownReport = FourCsvValidator.Validate(source, unknown);
            Assert.False(unknownReport.IsValid);
            Assert.Contains(unknownReport.Errors, e => e.Contains("W99_A01") && e.Contains("缺少 v4-only 主动技能"));

            FourCsvValidatorOptions orphanOpts = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            orphanOpts.ExtraPresentationSkillIds = extras;
            byte[] pres = ReadDataFile(PresentationFile);
            string presText = Encoding.UTF8.GetString(pres)
                + "W99_A02|none|器武魂音效批负控孤儿行|file:weapon_hit.wav|0.85|1.00|cone|#FFFFFF|1.00\n";
            FourCsvSourceData orphanSource = FourCsvSourceData.FromBytes(
                ReadDataFile(WuhunFile), ReadDataFile(ActiveFile), ReadDataFile(PassiveFile), Encoding.UTF8.GetBytes(presText));
            FourCsvValidationReport orphanReport = FourCsvValidator.Validate(orphanSource, orphanOpts);
            Assert.False(orphanReport.IsValid);
            Assert.Contains(orphanReport.Errors, e => e.Contains("W99_A02") && e.Contains("孤儿表现行"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string SoundsDir()
        {
            return Path.Combine(RepoRoot(), "data", "Sounds");
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static string Decode(byte[] bytes)
        {
            return new UTF8Encoding(false).GetString(bytes);
        }

        private static string FirstLine(byte[] bytes)
        {
            string text = Decode(bytes);
            int idx = text.IndexOf('\n');
            return idx < 0 ? text : text.Substring(0, idx);
        }

        /// <summary>UTF-8 无 BOM + 纯 LF（零 `\r`）+ 表头 1 行 + 指定数据行数。</summary>
        private static void AssertCleanUtf8Lf(byte[] bytes, string fileName, int expectedDataRows)
        {
            Assert.True(bytes.Length > 0, fileName + " 内容为空");
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                fileName + " 含 UTF-8 BOM");
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.False(bytes[i] == 0x0D, fileName + " 含 CR（必须统一为 LF）");
            }
            string text = Decode(bytes);
            Assert.EndsWith("\n", text);
            int lines = 0;
            foreach (char c in text) if (c == '\n') lines++;
            Assert.Equal(expectedDataRows + 1, lines);
        }

        private static List<SkillPresentationRowV2> ParsePresentationRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(Decode(ReadDataFile(PresentationFile)), PresentationFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile(ActiveFile)), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<PassiveSkillRowV2> ParsePassiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(Decode(ReadDataFile(PassiveFile)), PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static bool FindChunk(byte[] bytes, string tag, out int payloadOffset, out int size)
        {
            payloadOffset = -1;
            size = -1;
            int offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                string id = new string(new[] { (char)bytes[offset], (char)bytes[offset + 1], (char)bytes[offset + 2], (char)bytes[offset + 3] });
                long chunkSize = ReadU32(bytes, offset + 4);
                if (id == tag)
                {
                    payloadOffset = offset + 8;
                    size = (int)chunkSize;
                    return payloadOffset + size <= bytes.Length;
                }
                offset = offset + 8 + (int)chunkSize + ((chunkSize & 1L) != 0L ? 1 : 0);
            }
            return false;
        }

        private static double PeakAmplitude(byte[] bytes, int dataOffset, int frames)
        {
            int peak = 0;
            for (int i = 0; i < frames; i++)
            {
                int idx = dataOffset + i * 2;
                short sample = (short)(bytes[idx] | (bytes[idx + 1] << 8));
                int abs = sample < 0 ? -sample : sample;
                if (abs > peak) peak = abs;
            }
            return peak / 32767.0;
        }

        private static int ReadU16(byte[] bytes, int offset)
        {
            return bytes[offset] | (bytes[offset + 1] << 8);
        }

        private static long ReadU32(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
        }
    }
}
