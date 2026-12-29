using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 技能名实对齐波 · 单3（真身显示 + 文档收口）：武魂真身专用行的防复发锁。
    ///
    /// 报障背景：防具等器武魂的真身为空/被标被动。显示层根因——
    ///  - `CraftingTabBoneView` 用 `found.Type != "active"` 一刀切判「被动」，真身条目（Type=truebody，
    ///    不在四表 CSV 池内）因此顶着「被」/「（被动）」徽标；
    ///  - 被动行靠 `FindPassiveRow` 找回 `PassiveSkillRowV2` 才有描述，真身永远找不到行 ⇒ 描述空白，
    ///    最终渲染成「魂技7 武魂真身（被动）  」。
    /// 修法：真身走专用行，加成**全部从 TrueBodyRules 现算**（禁止在 UI 写第二份常量）。
    ///
    /// 本文件锁什么（每条都写明它抓的回退）：
    ///  ① 真身文案键中英成对且能真正格式化（漏 en / 少占位符 = 英文窗口露出 key 或 FormatException），
    ///     且手抄键表与 Localization 的 `tb_*` + `skill_truebody` 命名空间**双向相等**（漏登记 / 改名残留都红）；
    ///  ② 各分档的**玩家可见**文案逐字符合 spec 与玩家手册（改 TrueBodyRules 数值不更新文档 ⇒ 红）；
    ///  ③ 真身行/悬停/槽卡三处都走专用分支，且专用分支绝不落回 `FindPassiveRow` 空描述路径；
    ///  ④ UI 侧不得出现真身数字常量（区段内代码行零 `%`、零 `70`，且**全部数值字面量都落在白名单**
    ///     {0 / 0f / 1f / 100f} 内——原先只禁 `%` 与 `70`，`parts.Add(L.F("tb_gain", x, 60f))` 这类
    ///     裸数字能整条逃逸，闸门变异 M3 已实证）且必须调用全部真身规则入口；
    ///  ⑤ `TrueBodyRules` 里出现的每个 StatusStat 都必须在 UI 有标签键（加表漏登记 ⇒ 面板露中文/英文原文），
    ///     且「规则表 stat 全集 == UI 标签表全集」精确相等（不再用 `Count >= 9` 这种魔法数兜底）；
    ///  ⑥ 三份文档的旧口径短语不得回潮（回归一次红一次）；
    ///  ⑦ 槽卡徽标的真身支必须是「真身」（锁槽卡区段，不看全文件——悬停标题会替它顶包）；
    ///  ⑧ 「越小越好」判据段必须同时含受伤（防符号反转成「受伤+30%」）；
    ///  ⑨ 近战档三条值的常量与玩家手册表格数字同刻对齐。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class TrueBodyDisplayTests : IDisposable
    {
        private readonly bool _origEnglish;

        public TrueBodyDisplayTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // ① 中英成对
        // ============================================================================================

        private static readonly string[] s_trueBodyKeys =
        {
            "skill_truebody",
            "rings_skill_truebody",
            "tb_open_hint",
            "tb_tip_bonus",
            "tb_gain",
            "tb_loss",
            "tb_stat_dmg",
            "tb_stat_atk_speed",
            "tb_stat_lifesteal",
            "tb_stat_crit",
            "tb_stat_spirit_cost",
            "tb_stat_dmg_taken",
            "tb_stat_reflect",
            "tb_stat_hp",
            "tb_stat_move",
            "tb_stat_knockback_immune",
            "tb_aura",
            "tb_aura_hp",
            "tb_aura_spirit",
            "tb_aura_stamina",
            "tb_aura_res",
            "tb_weapon_reload",
            "tb_weapon_block",
            "tb_weapon_shots",
            "tb_proj_speed",
            "tb_proj_range",
            "tb_proj_pierce",
            "tb_parry",
            "tb_food",
        };

        /// <summary>
        /// 每个真身文案键都必须有中文与英文两条，且互不相同、不等于 key 本身。
        /// 反证：只加中文（英文窗口露出 `tb_stat_reflect` 原文）或两条抄成一样（英文窗口显中文）。
        /// </summary>
        [Fact]
        public void TrueBodyKeys_ArePairedInBothLocales()
        {
            foreach (string key in s_trueBodyKeys)
            {
                L.UseEnglish = false;
                string zh = L.T(key);
                L.UseEnglish = true;
                string en = L.T(key);

                Assert.True(zh != key, key + " 缺中文条目（回显 key 原文）");
                Assert.True(en != key, key + " 缺英文字段（回显 key 原文）");
                Assert.False(string.IsNullOrWhiteSpace(zh), key + " 中文为空");
                Assert.False(string.IsNullOrWhiteSpace(en), key + " 英文为空");
                Assert.NotEqual(zh, en);
            }
        }

        /// <summary>
        /// 手抄键表与 Localization 真身命名空间双向相等。
        ///
        /// 为何要双向：上面的成对锁只遍历 s_trueBodyKeys，Localization 里新加一条 `tb_xxx` 而忘了抄进本表，
        /// 成对锁就完全看不见它（新键可能只加了中文、或中英抄成一样）——这就是「第二份键清单」的漏登记面。
        /// 反向（本表有、Localization 无）防的是键名改动/删除后只改了 Localization（L.T 回显 key），
        /// 以及键被删但列表留着「幽灵键」。两边都不允许，发现差异必须同步。
        /// </summary>
        [Fact]
        public void TrueBodyKeyList_MatchesLocalizationNamespace_BothWays()
        {
            var fromLoc = TrueBodyKeysFromLocalization();
            var listed = new HashSet<string>(s_trueBodyKeys, StringComparer.Ordinal);
            Assert.Equal(s_trueBodyKeys.Length, listed.Count); // 手抄表自身不得重复（重复会让覆盖假性变宽）

            var notListed = fromLoc.Where(k => !listed.Contains(k)).ToList();
            var notInLoc = listed.Where(k => !fromLoc.Contains(k)).ToList();

            Assert.True(notListed.Count == 0,
                "Localization 新增了真身键但没登记进 s_trueBodyKeys（中英成对锁会看不见它）：" +
                string.Join(", ", notListed));
            Assert.True(notInLoc.Count == 0,
                "s_trueBodyKeys 里有关键已不在 Localization 的真身命名空间（键名改过 / 已删除未同步）：" +
                string.Join(", ", notInLoc));
        }

        /// <summary>
        /// 真身文案键全集＝Localization 表里的 `tb_*` 前缀键 ＋ `skill_truebody`（魂技徽标）＋
        /// `rings_skill_truebody`（紧凑一览表行）。
        /// 不按注释锚点切区段：锚点被改写会让本条锁假红；按「键命名空间」取全集才是不漏登记的硬边界。
        /// </summary>
        private static SortedSet<string> TrueBodyKeysFromLocalization()
        {
            // 剥注释后再扫：注释样例行不算登记（`// { "tb_x", ... }` 不会骗过本条）
            string loc = StripComments(ReadSource(LocPath));
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(loc, "\\{\\s*\"([A-Za-z0-9_]+)\"\\s*,\\s*new\\s*\\[\\s*\\]"))
            {
                string key = m.Groups[1].Value;
                if (key.StartsWith("tb_", StringComparison.Ordinal)
                    || key == "skill_truebody"
                    || key == "rings_skill_truebody")
                {
                    set.Add(key);
                }
            }
            return set;
        }

        /// <summary>
        /// 真身徽标必须是「真身」，绝不得复用被动/主动徽标——这正是玩家看到「（被动）」的回头路。
        /// </summary>
        [Fact]
        public void TrueBodyBadge_IsNeitherPassiveNorActive()
        {
            L.UseEnglish = false;
            Assert.Equal("真身", L.T("skill_truebody"));
            Assert.NotEqual(L.T("skill_passive"), L.T("skill_truebody"));
            Assert.NotEqual(L.T("skill_active"), L.T("skill_truebody"));

            L.UseEnglish = true;
            Assert.NotEqual(L.T("skill_passive"), L.T("skill_truebody"));
            Assert.NotEqual("pas", L.T("skill_truebody"));
        }

        // ============================================================================================
        // ② 各分档玩家可见文案（数值断言 = spec/玩家手册口径；规则数值一改，这里与文档同刻红）
        // ============================================================================================

        private static string Num(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>伤害/暴击这类「越大越好」的账本条目（tb_gain）。</summary>
        private static string Gain(string labelKey, float value)
        {
            return L.F("tb_gain", L.T(labelKey), Num(value));
        }

        /// <summary>魂耗/受伤这类「越小越好」的乘率条目（tb_loss）。</summary>
        private static string Loss(string labelKey, float value)
        {
            return L.F("tb_loss", L.T(labelKey), Num(value));
        }

        /// <summary>
        /// 防具档（W11/W12/W13）：伤害 +60% / 受伤 -30% / 反伤 +20%。
        /// 这三条同时锁「规则真值」与「玩家可见措辞」：规则改了不改文档 ⇒ 红。
        /// 注意：本测试只调 `L.F` 拼串，不经过 UI 的 lowerIsBetter 判据——「UI 把受伤写成 +30%」
        /// 这类符号反转由 `DamageTaken_RendersOnMinusSide_NotPlusSide`（⑧ lowerIsBetter 判据段锁）抓；
        /// ③④ 只抓渲染点存在性与硬编码常量，抓不到符号反转（原文把这条算在 ③④ 名下是失真说法）。
        /// </summary>
        [Fact]
        public void ArmorTrueBody_ReadsDamageMitigationReflect()
        {
            var specs = TrueBodyRules.TrueBodyStatsFor("W12", "weapon");
            Assert.Equal(3, specs.Count);
            Assert.Equal(StatusStat.DamagePct, specs[0].Stat);
            Assert.Equal(StatusStat.DamageTakenPct, specs[1].Stat);
            Assert.Equal(StatusStat.ReflectPct, specs[2].Stat);

            L.UseEnglish = false;
            string line = string.Join("  ", new[]
            {
                Gain("tb_stat_dmg", specs[0].Value),
                Loss("tb_stat_dmg_taken", specs[1].Value),
                Gain("tb_stat_reflect", specs[2].Value),
            });
            Assert.Equal("伤害+60%  受伤-30%  反伤+20%", line);

            // 行模板（紧凑一览表）：「魂技7 武魂真身（真身）  伤害+60% … · Lv.70 开启」
            Assert.Equal(
                "魂技7 武魂真身（真身）  伤害+60%  受伤-30%  反伤+20% · Lv.70 开启",
                L.F("rings_skill_truebody", "魂技7", "武魂真身",
                    line + CharSheetRules.SepSpaced + L.F("tb_open_hint", CharSheetRules.TrueBodyLevel)));

            L.UseEnglish = true;
            Assert.Equal(
                "魂技7 武魂真身 (true body)  伤害+60%  受伤-30%  反伤+20% · unlocks at Lv.70",
                L.F("rings_skill_truebody", "魂技7", "武魂真身",
                    line + CharSheetRules.SepSpaced + L.F("tb_open_hint", CharSheetRules.TrueBodyLevel)));
        }

        /// <summary>单手近战与双手重武同档（同键集同值），避免「W19-21 单独一套」的隐性分叉。</summary>
        [Fact]
        public void MeleeAndTwoHanded_ShareTheSameStatSet()
        {
            var melee = TrueBodyRules.TrueBodyStatsFor("W01", "weapon");
            var twoHanded = TrueBodyRules.TrueBodyStatsFor("W20", "weapon");
            Assert.Equal(melee.Count, twoHanded.Count);
            for (int i = 0; i < melee.Count; i++)
            {
                Assert.Equal(melee[i].Stat, twoHanded[i].Stat);
                Assert.Equal(melee[i].Value, twoHanded[i].Value);
            }
            Assert.Contains(melee, s => s.Stat == StatusStat.AttackSpeedPct);
            Assert.Contains(melee, s => s.Stat == StatusStat.LifestealPct);
            Assert.Contains(melee, s => s.Stat == StatusStat.CritChancePct);
        }

        /// <summary>
        /// 近战/双手档三条「次要账本值」（攻速 +20 / 吸血 +15 / 暴击 +40）的值锁：
        /// 上面那条只锁了「键存在」，值从 20 漂到 30 也照样绿。这里把常量、规则表条目、
        /// 玩家手册 §3.6 表格数字三者钉在同一组字面量上——改常量不改文档（或反之）同刻红。
        /// </summary>
        [Fact]
        public void MeleeAndTwoHanded_ReadExpectedSecondaryValues()
        {
            // 常量层（TrueBodyRules 是 Core，可直读）：值是策划定稿数，不是随手可改的调参
            Assert.Equal(60f, TrueBodyRules.BaseDamagePct);
            Assert.Equal(20f, TrueBodyRules.OffenseAttackSpeedPct);
            Assert.Equal(15f, TrueBodyRules.OffenseLifestealPct);
            Assert.Equal(40f, TrueBodyRules.OffenseCritChancePct);

            // 规则表层：档位条目必须真的取用这四个常量（不是手抄字面量）
            foreach (string soul in new[] { "W01", "W20" })
            {
                var specs = TrueBodyRules.TrueBodyStatsFor(soul, "weapon");
                Assert.Equal(4, specs.Count);
                Assert.Equal(60f, specs.Single(s => s.Stat == StatusStat.DamagePct).Value);
                Assert.Equal(20f, specs.Single(s => s.Stat == StatusStat.AttackSpeedPct).Value);
                Assert.Equal(15f, specs.Single(s => s.Stat == StatusStat.LifestealPct).Value);
                Assert.Equal(40f, specs.Single(s => s.Stat == StatusStat.CritChancePct).Value);
            }

            // 文档层：玩家手册 §3.6 表格必须写着同一组数字
            Assert.Contains("伤害 +60%、攻速 +20%、吸血 +15%、暴击 +40%", ReadDoc("docs/玩家手册.md"));
        }

        /// <summary>
        /// 弓/弩与法杖的武器字段通道与弹道段：因子必须换算出 -50% 装填 / +20% 弹速 / 穿透 4 / 弹数 +1 / 射程 +15%。
        /// 反证：有人把「装填-50%」写成常量——换算基数一改，这里立刻红。
        /// </summary>
        [Fact]
        public void RangedAndStaff_ReadWeaponChannelFromFactors()
        {
            var bowFactor = TrueBodyRules.WeaponFactorsFor("W07", "weapon");
            var bowProj = TrueBodyRules.ProjectileSpecFor("W07", "weapon");
            Assert.Equal(0.5f, bowFactor.ReloadMultiplier);
            Assert.True(bowProj.HasValue);
            Assert.Equal(4, bowProj.Value.PierceTargetCount);

            L.UseEnglish = false;
            Assert.Equal("装填-50%", L.F("tb_weapon_reload", Num((1f - bowFactor.ReloadMultiplier) * 100f)));
            Assert.Equal("弹速+20%", L.F("tb_proj_speed", Num((bowProj.Value.SpeedMultiplier - 1f) * 100f)));
            Assert.Equal("穿透至多4目标", L.F("tb_proj_pierce", bowProj.Value.PierceTargetCount));

            var staffFactor = TrueBodyRules.WeaponFactorsFor("W10", "weapon");
            var staffProj = TrueBodyRules.ProjectileSpecFor("W10", "weapon");
            Assert.Equal(1, staffFactor.ProjectilesExtra);
            Assert.True(staffProj.HasValue);
            Assert.Equal("弹数+1", L.F("tb_weapon_shots", staffFactor.ProjectilesExtra));
            Assert.Equal("射程+15%", L.F("tb_proj_range", Num((staffProj.Value.TtlMultiplier - 1f) * 100f)));

            var shieldFactor = TrueBodyRules.WeaponFactorsFor("W18", "weapon");
            var parry = TrueBodyRules.ParrySpecFor("W18", "weapon");
            Assert.True(shieldFactor.BlockPowerMultiplier > 1f);
            Assert.True(parry.HasValue);
            Assert.Equal("格挡+50%", L.F("tb_weapon_block", Num((shieldFactor.BlockPowerMultiplier - 1f) * 100f)));
            Assert.Equal("盾反窗口+1s 起手1层", L.F("tb_parry", Num(parry.Value.WindowExtensionSeconds), parry.Value.InitialCharges));

            // 近战/护甲/兽档不得凭空冒出武器通道段（因子恒 1/1、无弹道）
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("W12", "weapon").ReloadMultiplier);
            Assert.Null(TrueBodyRules.ProjectileSpecFor("W12", "weapon"));
            Assert.Null(TrueBodyRules.ParrySpecFor("W12", "weapon"));
        }

        /// <summary>
        /// 辅助两档：自身账本键集为空（没有 +60%），改走团队光环口径；食物档另加 +25% 食物数值。
        /// </summary>
        [Fact]
        public void SupportArchetypes_ReadTeamAuraInsteadOfSelfDamage()
        {
            L.UseEnglish = false;

            Assert.Empty(TrueBodyRules.TrueBodyStatsFor("W16", "weapon"));
            var toolAura = TrueBodyRules.SupportAuraFor("W16", "weapon");
            Assert.True(toolAura.HasValue);
            Assert.Equal("团队光环 8m", L.F("tb_aura", Num(toolAura.Value.Radius)));
            Assert.Equal("回血+10/s", L.F("tb_aura_hp", Num(toolAura.Value.HpRegen)));
            Assert.Equal("回魂+10/s", L.F("tb_aura_spirit", Num(toolAura.Value.SpiritRegen)));
            Assert.Equal("全抗+10%", L.F("tb_aura_res", Num(toolAura.Value.ResAllPct)));
            Assert.Equal(0f, toolAura.Value.StaminaRegen);
            Assert.Null(TrueBodyRules.FoodSpecFor("W16", "weapon"));

            Assert.Empty(TrueBodyRules.TrueBodyStatsFor("W22", "weapon"));
            var foodAura = TrueBodyRules.SupportAuraFor("W22", "weapon");
            Assert.True(foodAura.HasValue);
            Assert.Equal("耐力回复+15%", L.F("tb_aura_stamina", Num(foodAura.Value.StaminaRegen)));
            Assert.Equal(0f, foodAura.Value.HpRegen);
            var foodSpec = TrueBodyRules.FoodSpecFor("W22", "weapon");
            Assert.True(foodSpec.HasValue);
            Assert.Equal("食物数值+25%", L.F("tb_food", Num((foodSpec.Value.FoodValueMultiplier - 1f) * 100f)));

            // 辅助档零自身增伤（P1 拍板）：任何档的 BaseDamagePctFor 都会在这里暴露误加
            Assert.Equal(0f, TrueBodyRules.BaseDamagePctFor("W16", "weapon"));
            Assert.Equal(0f, TrueBodyRules.BaseDamagePctFor("W22", "weapon"));
        }

        /// <summary>兽/Boss 档：伤害 +60% / 生命 +50% / 移速 +30% / 免退（免退是布尔语义，只出名字不出数值）。</summary>
        [Fact]
        public void BeastTrueBody_ReadsHpMoveAndKnockbackImmunity()
        {
            var specs = TrueBodyRules.TrueBodyStatsFor("B05", "beast");
            Assert.Equal(4, specs.Count);

            L.UseEnglish = false;
            string line = string.Join("  ", new[]
            {
                Gain("tb_stat_dmg", specs[0].Value),
                Gain("tb_stat_hp", specs[1].Value),
                Gain("tb_stat_move", specs[2].Value),
                L.T("tb_stat_knockback_immune"),
            });
            Assert.Equal("伤害+60%  生命+50%  移速+30%  免退", line);

            L.UseEnglish = true;
            Assert.Equal("Knockback immune", L.T("tb_stat_knockback_immune"));
        }

        // ============================================================================================
        // ③ 真身三个渲染点都走专用分支，且不落回 FindPassiveRow 空描述路径
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile) ?? ".", ".."));
        }

        private static string ReadSource(string relPath)
        {
            string full = Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "找不到源文件：" + full);
            return File.ReadAllText(full);
        }

        /// <summary>剥掉整行注释（`//` 开头）：注释里出现 FindPassiveRow / 70 / % 不算硬编码，代码行才算。</summary>
        private static string StripCommentLines(string text)
        {
            var kept = new List<string>();
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                string t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                kept.Add(line);
            }
            return string.Join("\n", kept.ToArray());
        }

        /// <summary>
        /// 剥掉整行注释与行尾注释（按字符扫描，字面量里的 `//` 不当注释）。
        /// <b>保留本地实现（kit 迁移例外，已登记）</b>：本文件口径只剥行注释、<b>刻意不剥块注释</b>（`/* */` 原样留在靶面
        /// 供本文件自己的断言），且先做 `\r\n → \n` 归一；<see cref="SourceLockKit.StripComments"/> 会剥块注释并保留原行尾。
        /// 两者在全部 344 个 src 文件上逐字节全不相同（迁移期探针实测），强行委托会改变既有锁靶面，故不迁。
        /// </summary>
        private static string StripComments(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            string src = text.Replace("\r\n", "\n");
            bool inString = false;
            bool inChar = false;
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if (!inString && !inChar && c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    // 整行注释或行尾注释：吞到行尾（换行符由下一轮补回）
                    int nl = src.IndexOf('\n', i);
                    if (nl < 0) break;
                    i = nl - 1;
                    continue;
                }
                if (!inChar && c == '"' && (i == 0 || src[i - 1] != '\\')) inString = !inString;
                else if (!inString && c == '\'' && (i == 0 || src[i - 1] != '\\')) inChar = !inChar;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private const string ViewPath = "src/CraftingTabBoneView.cs";
        private const string RulesPath = "src/Core/TrueBodyRules.cs";
        private const string LocPath = "src/Core/Localization.cs";

        /// <summary>真身专用渲染区段（两处注释锚点之间的代码，已剥整行注释）。</summary>
        private static string TrueBodyComposerRegion()
        {
            string view = ReadSource(ViewPath);
            int start = view.IndexOf("武魂真身专用渲染", StringComparison.Ordinal);
            Assert.True(start > 0, ViewPath + " 里找不到真身专用渲染区段锚点（注释被改也会红，属预期：需同步本测试）");
            int end = view.IndexOf("// 在 PassiveRuntime.GetEntries 的 V2 条目里找回", start, StringComparison.Ordinal);
            Assert.True(end > start, ViewPath + " 里真身区段缺结束锚点");
            return StripCommentLines(view.Substring(start, end - start));
        }

        /// <summary>
        /// 三处渲染点（槽卡徽标 / 紧凑一览表 / 悬停）都必须识别真身，且一览表与悬停的真身分支里
        /// 不许出现 `FindPassiveRow` —— 那就是「描述空白」的老路。
        /// </summary>
        [Fact]
        public void TrueBodyBranches_ExistAtAllThreeSites_AndSkipPassiveLookup()
        {
            string view = ReadSource(ViewPath);

            Assert.Equal(3, Regex.Matches(view, Regex.Escape("IsTrueBodyRecord(found)")).Count);
            // 判定不许手抄 "truebody" 字面量（Type 只许比 SkillSlotRules.TrueBodyType 常量）；注释不算
            Assert.DoesNotContain("\"truebody\"", StripCommentLines(view));
            Assert.Contains("SkillSlotRules.TrueBodyType", view);

            // 详情卡分支（T4′ J10：紧凑一览表已撤，真身支在 9 详情卡刷新里）
            int rowUse = view.IndexOf("cardBody = TrueBodySummary(", StringComparison.Ordinal);
            Assert.True(rowUse > 0, "详情卡里找不到真身加成调用");
            int rowStart = view.LastIndexOf("if (IsTrueBodyRecord(found))", rowUse, StringComparison.Ordinal);
            int rowEnd = view.IndexOf("else if (!passive)", rowStart, StringComparison.Ordinal);
            Assert.True(rowStart > 0 && rowEnd > rowStart);
            Assert.DoesNotContain("FindPassiveRow",
                StripCommentLines(view.Substring(rowStart, rowEnd - rowStart)));

            // 悬停分支
            int tipUse = view.IndexOf("body = TrueBodyTooltipText(soul);", StringComparison.Ordinal);
            Assert.True(tipUse > 0, "悬停里找不到真身分支");
            int tipStart = view.LastIndexOf("if (trueBody)", tipUse, StringComparison.Ordinal);
            int tipEnd = view.IndexOf("else if (!passive)", tipStart, StringComparison.Ordinal);
            Assert.True(tipStart > 0 && tipEnd > tipStart);
            Assert.DoesNotContain("FindPassiveRow",
                StripCommentLines(view.Substring(tipStart, tipEnd - tipStart)));
            // 悬停标题（`skill_index … [真身]`）也要有真身支；这里同样只锁标题段——
            // 全文件 Contains 会被任意一处「真身」字符串顶包，锁了等于没锁。
            int titleAt = view.IndexOf("string title = L.F(\"skill_index\"", StringComparison.Ordinal);
            Assert.True(titleAt > 0, ViewPath + " 里找不到悬停标题拼串锚点（注释/结构变更需同步本测试）");
            int titleEnd = view.IndexOf("s_skills.Tooltip.SetContent(title, body);", titleAt, StringComparison.Ordinal);
            Assert.True(titleEnd > titleAt, ViewPath + " 里悬停标题段缺结束锚点");
            Assert.Contains("L.T(\"skill_truebody\")",
                StripCommentLines(view.Substring(titleAt, titleEnd - titleAt)));
        }

        // ============================================================================================
        // ③b 槽卡徽标（左侧 9 格）真身支区段锁
        // ============================================================================================

        /// <summary>
        /// 槽卡徽标真身支区段：`RefreshSlotCells` 里 `ns.SetCornerBadge(trueBody ? … : …)` 的
        /// 第一个 `?` 与后续 `:` 之间（已剥注释）。
        /// 为何不取整个槽卡区段：那个 `else` 支本来就该落回 `skill_passive`，
        /// 全段 MustNotContain 会把正确代码判红；真身支才是玩家报障的关键格。
        /// </summary>
        private static string SlotCardBadgeTrueBodyBranch()
        {
            string view = StripComments(ReadSource(ViewPath));
            int cellStart = view.IndexOf("private static void RefreshSlotCells", StringComparison.Ordinal);
            Assert.True(cellStart > 0, ViewPath + " 里找不到 RefreshSlotCells（改名需同步本测试）");
            int cellEnd = view.IndexOf("private static void RefreshSkillDetailCards", cellStart, StringComparison.Ordinal);
            Assert.True(cellEnd > cellStart, ViewPath + " 里 RefreshSlotCells 缺结束锚点");
            string cell = view.Substring(cellStart, cellEnd - cellStart);

            // 徽标判定必须由 trueBody 变量驱动（不是 hardcode true / 不是 passive）
            Assert.Contains("bool trueBody = IsTrueBodyRecord(found);", cell);

            int badge = cell.IndexOf("SetCornerBadge(trueBody", StringComparison.Ordinal);
            Assert.True(badge > 0, "槽卡徽标没有以 trueBody 为条件的 SetCornerBadge 三元（徽标会退回被动兜底）");
            int q = cell.IndexOf('?', badge);
            int c = q > badge ? cell.IndexOf(':', q) : -1;
            Assert.True(q > badge && c > q, "槽卡徽标三元结构异常，无法提取真身支（改结构需同步本测试）");
            return cell.Substring(q, c - q);
        }

        /// <summary>
        /// 槽卡真身分支必须是「真身」徽标，绝不能是「被动」——这就是玩家看到「（被动）」的回头路。
        /// 既有全文件 `Contains("L.T(\"skill_truebody\")")` 会被悬停标题满足，改回被动也绿，所以这里锁槽卡区段。
        /// </summary>
        [Fact]
        public void SlotCardBadge_TrueBodyBranchIsTrueBodyNotPassive()
        {
            string branch = SlotCardBadgeTrueBodyBranch();
            Assert.Contains("L.T(\"skill_truebody\")", branch);
            Assert.DoesNotContain("L.T(\"skill_passive\")", branch);
        }

        // ============================================================================================
        // ④ 真身数字不得在 UI 侧出现第二份常量
        // ============================================================================================

        /// <summary>
        /// 真身区段代码行里零 `%`、零 `70`，且必须调用规则表全部入口。
        /// 反证：有人图省事写 `parts.Add("伤害+60%")` 或 `L.F("tb_open_hint", 70)` —— 数值就会与 TrueBodyRules 分叉。
        /// </summary>
        [Fact]
        public void TrueBodyComposer_HoldsNoNumericConstantsAndCallsRules()
        {
            string region = TrueBodyComposerRegion();

            Assert.DoesNotContain("%", region);
            Assert.DoesNotContain("70", region);

            Assert.Contains("TrueBodyRules.TrueBodyStatsFor", region);
            Assert.Contains("TrueBodyRules.SupportAuraFor", region);
            Assert.Contains("TrueBodyRules.WeaponFactorsFor", region);
            Assert.Contains("TrueBodyRules.ProjectileSpecFor", region);
            Assert.Contains("TrueBodyRules.ParrySpecFor", region);
            Assert.Contains("TrueBodyRules.FoodSpecFor", region);
            // 开启门槛取 CharSheetRules.TrueBodyLevel（不是写死 70）
            Assert.Contains("CharSheetRules.TrueBodyLevel", region);
            // 魂耗/受伤是乘率通道，必须走「-N%」模板
            Assert.Contains("tb_loss", region);
            Assert.Contains("StatusStat.SpiritCostPct", region);
            Assert.Contains("StatusStat.DamageTakenPct", region);
        }

        /// <summary>
        /// 区段内所有数值字面量必须落在白名单里：`0` / `0f` / `1f` / `100f`。
        ///
        /// 为何需要（闸门变异 M3 实证）：上面那条只禁了 `%` 与 `70` 两个串——
        /// `parts.Add(L.F("tb_gain", x, 60f))` 里既没 `%` 也没 `70`（`60f` 是 float 字面量），
        /// 整条硬编码数字能安静逃逸，面板数值从此与 TrueBodyRules 分叉。
        ///
        /// 白名单为何是这四个：
        ///  - `100f`：因子→百分点的换算基数（(1-0.6)*100），是量纲常数，不是策划数值；
        ///  - `1f`：因子恒等判据（乘率 <1 / >1 决定出不出这一段）；
        ///  - `0f`：有无判据（回复量 > 0f）与空串长度比较；
        ///  - 裸 `0`：循环下标与 `> 0` 计数比较。
        /// 任何策划口径的数（60 / 20 / 30 / 15 / 40 / 50 / 70…）都不在其中——写进来必定红。
        ///
        /// 字符串字面量内的数字另先抹掉：`TbNum` 的 CultureInfo 格式串 `"0.#"` / `"0"` 里的 0 不是代码常量。
        /// </summary>
        [Fact]
        public void TrueBodyComposer_NumericLiteralsStayInWhitelist()
        {
            // 先剥行尾注释（区段自身只剥了整行注释），再抹掉字符串/字符字面量里的数字，最后扫字面量。
            string region = BlankDigitsInLiterals(StripComments(TrueBodyComposerRegion()));

            var offenders = new List<string>();
            foreach (Match m in Regex.Matches(region, @"(?<![\w.])(\d+(?:\.\d+)?[fF]?)(?![\w.])"))
            {
                string lit = m.Value;
                bool allowed = lit == "0" || lit == "0f" || lit == "1f" || lit == "100f";
                if (!allowed && !offenders.Contains(lit)) offenders.Add(lit);
            }

            Assert.True(offenders.Count == 0,
                "真身拼装器区段内出现白名单外的数值字面量：" + string.Join(", ", offenders) +
                "。面板数值必须从 TrueBodyRules 现算，不允许在 UI 写第二份常量" +
                "（若确实是新增的量纲常数，请同步本白名单并说明理由）。");
        }

        /// <summary>
        /// 抹掉字符串/字符字面量内部的数字（保留长度与外层字符），供数值字面量扫描用。
        /// 反证：不抹的话 `value.ToString("0.#")` 会把格式串里的 0 当常量，本条锁假红。
        /// </summary>
        private static string BlankDigitsInLiterals(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            bool inString = false;
            bool inChar = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (!inChar && c == '"' && (i == 0 || text[i - 1] != '\\')) inString = !inString;
                else if (!inString && c == '\'' && (i == 0 || text[i - 1] != '\\')) inChar = !inChar;
                bool insideLiteral = inString || inChar;
                sb.Append(insideLiteral && char.IsDigit(c) ? ' ' : c);
            }
            return sb.ToString();
        }

        // ============================================================================================
        // ④b 「越小越好」判据段（防受伤符号反转成 +30%）
        // ============================================================================================

        /// <summary>
        /// `TrueBodyStatSegment` 里「越小越好」判据与其渲染必须同段：
        /// 从 `bool lowerIsBetter` 到 `tb_gain` 分支语句结束。
        /// 反证：把受伤从判据里删掉 ⇒ 受伤走 tb_gain 渲染成「受伤+30%」，本锁与下面的值断言同刻红。
        /// </summary>
        private static string LowerIsBetterBranch()
        {
            string view = StripComments(ReadSource(ViewPath));
            int start = view.IndexOf("bool lowerIsBetter", StringComparison.Ordinal);
            Assert.True(start > 0, ViewPath + " 里找不到 lowerIsBetter 判据（改名/抽取需同步本测试）");
            int gain = view.IndexOf("\"tb_gain\"", start, StringComparison.Ordinal);
            Assert.True(gain > start, "lowerIsBetter 判据后找不到 tb_gain 渲染分支");
            int semi = view.IndexOf(';', gain);
            Assert.True(semi > gain, "lowerIsBetter 判据后的渲染语句缺结束分号");
            return view.Substring(start, semi - start);
        }

        /// <summary>
        /// 受伤与魂耗是乘率通道（越小越好），必须落在「-N%」侧；受伤若从 lowerIsBetter 判据里掉出去，
        /// 面板会显示「受伤+30%」——数值没变、语义反了，比数值漂移更阴。
        /// </summary>
        [Fact]
        public void DamageTaken_RendersOnMinusSide_NotPlusSide()
        {
            string branch = LowerIsBetterBranch();
            Assert.Contains("StatusStat.SpiritCostPct", branch);
            Assert.Contains("StatusStat.DamageTakenPct", branch);
            Assert.Contains("\"tb_loss\"", branch);

            // 值层：受伤 30 必须渲染成「受伤-30%」，不要「受伤+30%」
            L.UseEnglish = false;
            Assert.Equal("受伤-30%", Loss("tb_stat_dmg_taken", 30f));
            Assert.NotEqual("受伤+30%", Loss("tb_stat_dmg_taken", 30f));
        }

        /// <summary>
        /// 规则表里出现的每个 StatusStat 都必须在 UI 有标签键，且该键中英成对；两边集合必须精确相等。
        /// 反证：往 TrueBodyRules 的档位表加一条新 stat 却漏登记 → 面板回退到中文 DisplayName（英文窗口露中文）。
        /// 原先用 `used.Count >= 9` 兜底魔法数：规则表里加一条、删一条都不会让它红（9 太松）。
        /// 现在改成「与预期 10 条合集精确相等 + UI 标签表不多不少」双向锁。
        /// </summary>
        [Fact]
        public void EveryStatInRules_HasLocalizedUiLabel()
        {
            string rules = StripComments(ReadSource(RulesPath));
            string view = ReadSource(ViewPath);
            L.UseEnglish = false;

            var used = new HashSet<string>(Regex.Matches(rules, @"StatusStat\.(\w+)")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value));

            // 规则表 stat 实数派生：TrueBodyRules 全部档位（近战/双手/弓弩/法杖/防具/盾/辅助/兽/Boss）
            // 去重后应恰为这 10 条——每一条都对应一个 tb_stat_* 标签键。
            var expected = new HashSet<string>(StringComparer.Ordinal)
            {
                "DamagePct", "AttackSpeedPct", "LifestealPct", "CritChancePct", "SpiritCostPct",
                "DamageTakenPct", "ReflectPct", "MaxHpPct", "MoveSpeedPct", "KnockbackImmune",
            };
            Assert.True(expected.SetEquals(used),
                "TrueBodyRules 的 StatusStat 集合偏了：多出 [" +
                string.Join(", ", used.Where(s => !expected.Contains(s))) + "]，缺少 [" +
                string.Join(", ", expected.Where(s => !used.Contains(s))) +
                "]（新增/删除加成通道时需同刻更新系表与 UI 标签表）");

            var mapped = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(view, @"case StatusStat\.(\w+):\s*return\s*""(tb_stat_\w+)"";"))
            {
                mapped[m.Groups[1].Value] = m.Groups[2].Value;
            }

            foreach (string stat in used)
            {
                Assert.True(mapped.ContainsKey(stat),
                    "TrueBodyRules 用到 StatusStat." + stat + " 但 CraftingTabBoneView.TrueBodyStatLabelKey 没登记标签键");
                string key = mapped[stat];
                Assert.True(s_trueBodyKeys.Contains(key),
                    key + "（stat=" + stat + "）未登记进 s_trueBodyKeys，成对锁覆盖不到它");
                string zh = L.T(key);
                L.UseEnglish = true;
                string en = L.T(key);
                L.UseEnglish = false;
                Assert.True(zh != key && en != key, key + "（stat=" + stat + "）缺中英条目");
            }

            // 反向：UI 标签表不得残留规则表已经不用的 stat（档位改动后漏删标签会藏住下一步的分叉）。
            Assert.Equal(used.Count, mapped.Count);
        }

        // ============================================================================================
        // ⑤ 文档旧口径不得回潮
        // ============================================================================================

        private static string ReadDoc(string relPath)
        {
            return ReadSource(relPath);
        }

        [Fact]
        public void PlayerManual_TrueBodySectionMatchesPerArchetypeReality()
        {
            string doc = ReadDoc("docs/玩家手册.md");

            // 旧口径（玩家报障的直接来源：以为只有伤害）
            Assert.DoesNotContain("只加伤害，不加生命/护甲/抗性", doc);
            Assert.DoesNotContain("当前所有武魂共用同一套真身效果", doc);

            // 新口径要点：分档如实、第 7 环固定授真身、第 7 格固定不可换位、开启门槛 Lv.70
            Assert.Contains("伤害 +60%、受伤 -30%、反伤 +20%", doc);
            Assert.Contains("生命上限 +50%", doc);
            Assert.Contains("团队光环", doc);
            Assert.Contains("第 7 个魂环**固定授「武魂真身」**", doc);
            Assert.Contains("固定不可换位", doc);

            // F1：措辞不得再声称列出「全部」加成（面板缺滑翔摔伤等硬编码段，常量下沉归记债）
            Assert.Contains("真身期**主要**加成", doc);
            Assert.DoesNotContain("真身期**全部**加成", doc);

            // N1：真身收尾的全 CD 口径（SkillSystem.EndTrueBody 对全部 active 槽写全额 CD，不经 CDR）
            Assert.Contains("全部主动魂技", doc);
            Assert.Contains("全额冷却", doc);
            Assert.Contains("不吃冷却缩减", doc);
        }

        [Fact]
        public void PassiveMappingDoc_ArmorTrueBodyNoLongerClaimsHpOnly()
        {
            string doc = ReadDoc("docs/被动加成映射.md");
            Assert.DoesNotContain("防具类真身 → 生命 + 减伤", doc);
            Assert.Contains("受伤-30% / 反伤+20%", doc);
        }

        [Fact]
        public void DesignDoc_WeaponSpiritMarkedAsRemoved()
        {
            string doc = ReadDoc("docs/魂环修炼mod设计文档.md");
            Assert.DoesNotContain("器武魂真身还没有以武器为形态的虚影", doc);
            Assert.Contains("c26f19a", doc);
        }
    }
}
