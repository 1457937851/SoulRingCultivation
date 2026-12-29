using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 cfg-zh：BepInEx 配置节名/键名全中文化 + 老玩家旧键值搬迁。
    /// 纯规则部分（映射表/判定/文本解析）离线可测；宿主接线走源码锁：
    /// 锁「映射表覆盖 DouluoDalu.cs 里每一条 Bind 调用」「宿主不再出现英文旧节名」
    /// 「搬键先于默认值迁移、孤儿清理最后」。
    /// </summary>
    public sealed class ConfigLocalizationRulesTests
    {
        // ---------- 映射表画像 ----------

        [Fact]
        public void MappingTable_HasExpectedSizeAndSections()
        {
            // 180 条 Bind 调用行（其中 3 条是循环族：魂技键 9 + 食物快捷 3 + 箭矢快捷 3）
            // → (180 - 3) + 15 = 192 个唯一 (节, 键)。数字变了必须来这里说明为什么。
            // （2026-12-17 C05/S8 实测重算：`grep -c 'BindLocal(\|BindRule(' src/DouluoDalu.cs` = 136 + 44 = 180；
            //   新增的 1 条 BindRule 是 [成长]「Boss经验倍率」默认 3f（Boss 专用经验倍率，全新键）。）
            // （2026-12-16 实测重算：`grep -c 'BindLocal(\|BindRule(' src/DouluoDalu.cs` = 135 + 44 = 179；
            //   循环族 3 行实际展开 9 + 3 + 3 = 15 键（`src/DouluoDalu.cs:801/:822/:831`）；
            //   `grep -c 'new ConfigLocalizationMapping(' src/Core/ConfigLocalizationRules.cs` = 192 − 1（注释块里那份 grep 示例字样）= 191。
            //   本行旧值 178/190 是漏记「单 C3 精调面板键」那 +1 的陈旧笔误，断言本就是 191。）
            // 191 = 190 + 1（单 C3 精调面板键 [魂技]：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，见下方增量行）。
            // 190 = 186（更早终态）+ 4（D 波 S1 共享骨架 [武魂武器] 制作工坊四键：天工锤制作总开关 /
            //   天工锤升级上限 / 天工锤耐久倍率 / 天工锤制作省材系数，四个全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动）。
            // 186 = 181（ee029d76 终态）+ 3（超限强吸溢出波 [魂环]：溢出年份魂力换算 / 溢出比例封顶 /
            //   溢出魂力合计封顶，三个全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动）
            //   + 1（C 波 S4/C3 [魂技]「伤害重定向」：全新键，同上恒为不动）
            //   + 1（C 波 S6/C6 [魂技]「脚下平台小环」：全新键，同上恒为不动）。
            // 181 = 182（更早终态）− 1（器武魂留包波 F1：兽武魂放开武器，[调试]「停用兽武魂装备补丁」随附体禁装备补丁
            //     整片退场；宿主 Bind 行 170→169 与映射同删，老 cfg 里该键已无绑定，按既有孤儿清理（PruneOrphanedConfigEntries）下次启动一并剔出）。
            // 182 = 181（上上终态）+ 1（机制补齐波批 1 M1-b [魂技] 年份质量：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动）。
            // 181（上上终态）= 136（既有终态：cfg-zh 132 + [魂环] 显示风格 1 + M8-16 [等阶] 2 + M8-17 最大魂环数 1）
            //     + 32（M8 点数池波 [武魂成长]：池 5 + 兑换率 9 + 比例 18，全新键无旧值可搬）
            //     + 1（T-lang 界面语言开关 [界面]语言：全新节全新键）
            //     + 1（低环数腰位波 [魂环] 开魂悬浮中心高度：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动）
            //     + 3（M8 盾弹反分化波 [武魂成长]：弹反兑换率 + 比例·盾·弹反 + 无弹反底座格挡系数，全新键）
            //     + 1（M8 固定减伤维波 [武魂成长]：减伤兑换率，全新键）
            //     + 1（M8 真身飞行波 [按键]：飞行键，全新键无旧值可搬）
            //     + 1（词缀分档帽波 [词缀]：各档词缀帽，全新键无旧值可搬）
            //     + 1（伤害范围可视化波 G8 [范围可视化]：自身增益光环显示，全新节全新键，出厂 false（2026-12-04 追加片 C 翻默认关））。
            //     + 1（伤害范围可视化波 G3 [范围可视化]：施法瞄准模式，同节第二键，出厂 true）。
            //     + 3（伤害范围可视化波 G2 [范围可视化]：范围余留秒数 / 范围余留并发上限 / 领域边界显示，
            //        同节新增三键（BindLocal 本地视觉），出厂 1.8 / 8 / true 取自 Core RangeVfxBudgetRules）。
            //     + 1（C 波 · S6 [魂技]：脚下平台小环，全新键无旧值可搬，出厂 true）。
            // ⚠ 合入其他 +键 片后以实测重算（本波次 G8 +1 / G3 +1 / G2 +3 已全部合入），别照抄本行数字：
            //    `grep -c 'BindLocal(\|BindRule(' src/DouluoDalu.cs` / `grep -c 'new ConfigLocalizationMapping(' src/Core/ConfigLocalizationRules.cs`
            //    （映射 grep 会多计 1：源文件注释块里含同一串 grep 示例字样，核对时减掉）。
            // 节数 25 = 22 + 1（[武魂成长]）+ 1（[界面]）+ 1（[范围可视化]）。G3/G2 四键都进 [范围可视化]，节数仍 25。
            // 两侧并行增量相加（实测 `grep -c 'BindLocal(\|BindRule(' src/DouluoDalu.cs` = 179）：
            // 181 + 3（超限强吸溢出三键）+ 1（C3 伤害重定向）+ 1（S6 脚下平台小环）+ 4（D 波制作工坊四键）
            // + 1（单 C3 精调面板键 [魂技]：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动）= 191
            // 192 = 191 + 1（C05/S8 [成长]「Boss经验倍率」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindRule("成长", "Boss经验倍率", 3f, …)，进已有节 [成长]，节数仍 25）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 1 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            // 193 = 192 + 1（S17 生态批 ③ [怪物年份]「年份体型上限」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindRule("怪物年份", "年份体型上限", MonsterScalingRules.DefaultYearScaleMax, …)，进已有节 [怪物年份]，
            //   节数仍 25；Bind 行 180 -> 181 = 137 Rule + 44 Local，展开键 (181-3)+15 = 193）。
            // 201 = 193 + 8（S18 法杖 7 档独立魂耗键 + 弩拆键：弩每次射击魂耗 / 火球杖·冰锥杖·雷电杖·集束杖·
            //   霜球杖·雷血杖·唤灵杖施法魂耗，八个全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，都进已有节 [武魂武器]，
            //   节数仍 25；Bind 行 181 -> 189 = 145 Rule + 44 Local，展开键 (189-3)+15 = 201）。
            // 203 = 201 + 2（S19 生态二批 ② [怪物年份]「精英生命倍率」「精英伤害倍率」：全新键，老 cfg 里不存在
            //   ⇒ 迁移判定恒为不动，进已有节 [怪物年份]，节数仍 25；Bind 行 189 -> 191 = 147 Rule + 44 Local，
            //   展开键 (191-3)+15 = 203）。
            // 2026-12-17 S20/A14 收尾（尘拍板：本机显示/调试类不同步）：7 个本机显示/调试键 BindRule -> BindLocal
            //   （[魂环] 头顶年份标签/血条缩放/血条加宽/名字上移像素/图标上移像素、[调试] 强制显示血条、[魂技] 脚下平台小环）；
            //   Bind 调用行仍 191 = 140 Rule + 51 Local，展开键 / 映射表仍 203（映射不分 Rule/Local）。
            // 204 = 203 + 1（旋转法阵 Slice 4a [范围可视化]「领域法阵粒子」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindLocal("范围可视化", "领域法阵粒子", RangeVfxBudgetRules.DefaultParticlesEnabled, …)，
            //   进已有节 [范围可视化]，节数仍 25；Bind 行 191 -> 192 = 140 Rule + 52 Local，展开键 (192-3)+15 = 204）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 1 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            // 205 = 204 + 1（F13 伤害数字分色 [战斗界面]「伤害数字分色」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindLocal("战斗界面", "伤害数字分色", DamageNumberColorRules.CfgDefaultEnabled, …)，
            //   进已有节 [战斗界面]，节数仍 25；Bind 行 192 -> 193 = 140 Rule + 53 Local，展开键 (193-3)+15 = 205）。
            // 206 = 205 + 1（小地图年份显示 [战斗界面]「小地图年份显示」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindLocal("战斗界面", "小地图年份显示", BiomeYearHudRules.DefaultEnabled, …)，
            //   进已有节 [战斗界面]，节数仍 25；Bind 行 193 -> 194 = 140 Rule + 54 Local，展开键 (194-3)+15 = 206）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 1 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            // 208 = 206 + 2（前期升级经验折扣 [成长]「前期等级阈值」/「前期经验倍率」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindRule("成长", "前期等级阈值"/"前期经验倍率", …)，
            //   进已有节 [成长]，节数仍 25；Bind 行 194 -> 196 = 142 Rule + 54 Local，展开键 (196-3)+15 = 208）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 2 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            // 212 = 208 + 4（2026-12-20 采集也给斗罗等级经验 [成长]「砍树经验」/「采石经验」/「矿脉经验」/「采摘经验」：全新键，老 cfg 里不存在
            //   ⇒ 迁移判定恒为不动，宿主 BindRule("成长", "砍树经验"/"采石经验"/"矿脉经验"/"采摘经验", GatheringXpRules.Default*Xp, …)，
            //   进已有节 [成长]，节数仍 25；Bind 行 196 -> 200 = 146 Rule + 54 Local，展开键 (200-3)+15 = 212）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 4 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            // 213 = 212 + 1（W13 裤腿体力模板 [武魂成长]「比例·甲·裤腿」：全新键，老 cfg 里不存在 ⇒ 迁移判定恒为不动，
            //   宿主 BindRule("武魂成长", "比例·甲·裤腿", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs), …)，
            //   进已有节 [武魂成长]，节数仍 25；Bind 行 200 -> 201，展开键 213）。
            //   ⚠ 这是「按预留口子同步」的预期增长（新增 1 个 cfg 键），不是为过关放宽：断言仍是数量相等。
            Assert.Equal(213, ConfigLocalizationRules.Count);
            Assert.Equal(213, ConfigLocalizationRules.Mappings.Count);

            var sections = new List<string>();
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (!sections.Contains(mapping.NewSection)) sections.Add(mapping.NewSection);
            }
            Assert.Equal(25, sections.Count);
        }

        [Fact]
        public void MappingTable_NewAndOldPairsAreUnique()
        {
            var oldPairs = new HashSet<string>(StringComparer.Ordinal);
            var newPairs = new HashSet<string>(StringComparer.Ordinal);
            var newKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                // 旧键不能重复：否则两条映射抢同一个旧值
                Assert.True(oldPairs.Add(ConfigLocalizationRules.SnapshotKey(mapping.OldSection, mapping.OldKey)),
                    "重复的旧键：" + mapping.OldFullKey);
                // 新键不能重复：否则两个配置项抢同一个 cfg 格
                Assert.True(newPairs.Add(ConfigLocalizationRules.SnapshotKey(mapping.NewSection, mapping.NewKey)),
                    "重复的新键：" + mapping.NewFullKey);
                // 新键名在全表范围内唯一（节名不同也不允许同名，便于玩家在 GUI 里靠名字认键）
                Assert.True(newKeys.Add(mapping.NewKey), "重复的新键名：" + mapping.NewKey);
            }
        }

        [Fact]
        public void MappingTable_NewNamesAreChinese()
        {
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                Assert.True(ContainsCjk(mapping.NewSection), "新节名不是中文：" + mapping.NewSection);
                Assert.True(ContainsCjk(mapping.NewKey), "新键名不是中文：" + mapping.NewKey);
                // 旧侧保持原样（英文），用于从老 cfg 里认领旧值
                Assert.False(string.IsNullOrWhiteSpace(mapping.OldSection), "旧节名为空：" + mapping.NewFullKey);
                Assert.False(string.IsNullOrWhiteSpace(mapping.OldKey), "旧键名为空：" + mapping.NewFullKey);
            }
        }

        // ---------- 迁移判定四分支 ----------

        [Theory]
        [InlineData(true, false, ConfigKeyMigrateAction.MoveValue)]              // 旧有新无 → 搬值
        [InlineData(true, true, ConfigKeyMigrateAction.PreferNewAndDropOld)]     // 新旧都有 → 新值优先清旧
        [InlineData(false, true, ConfigKeyMigrateAction.None)]                   // 只有新键 → 不动
        [InlineData(false, false, ConfigKeyMigrateAction.None)]                  // 都无 → 不动
        public void Decide_CoversFourBranches(bool oldPresent, bool newPresent, ConfigKeyMigrateAction expected)
        {
            Assert.Equal(expected, ConfigLocalizationRules.Decide(oldPresent, newPresent));
        }

        // ---------- 旧 cfg 文本解析 ----------

        [Fact]
        public void ParseRawValues_ReadsSectionsKeysAndRawValues()
        {
            string[] lines =
            {
                "## Settings file was created by plugin 魂环修炼 0.99.1",
                "[Soul]",
                "BeastFormSeconds = 0",
                "",
                "  TrueBodySeconds = 25  ",
                "[Controls]",
                "SkillSlot1 = Z",
                "FoodQuick1 = F1",
            };

            var snapshot = ConfigLocalizationRules.ParseRawValues(lines);

            Assert.Equal(4, snapshot.Count);
            Assert.Equal("0", snapshot[ConfigLocalizationRules.SnapshotKey("Soul", "BeastFormSeconds")]);
            Assert.Equal("25", snapshot[ConfigLocalizationRules.SnapshotKey("Soul", "TrueBodySeconds")]);
            Assert.Equal("Z", snapshot[ConfigLocalizationRules.SnapshotKey("Controls", "SkillSlot1")]);
            Assert.Equal("F1", snapshot[ConfigLocalizationRules.SnapshotKey("Controls", "FoodQuick1")]);
        }

        [Fact]
        public void ParseRawValues_KeepsValueTextVerbatimAndIgnoresJunk()
        {
            string[] lines =
            {
                "# comment",
                "; also comment",
                "key without section = ignored by section-less bucket", // 无 [节] 行时落在空节下
                "[Years]",
                "Meadows = 10-400,500-900",                             // 值里的逗号/减号必须原样保留
                "DeepNorth = 100-450000,500000-1500000",
                "DeepNorth = 1-2,3-4",                                  // 重复键：后者覆盖（与 BepInEx 一致）
                "= no key",                                             // 坏行跳过
            };

            var snapshot = ConfigLocalizationRules.ParseRawValues(lines);

            Assert.Equal("10-400,500-900", snapshot[ConfigLocalizationRules.SnapshotKey("Years", "Meadows")]);
            Assert.Equal("1-2,3-4", snapshot[ConfigLocalizationRules.SnapshotKey("Years", "DeepNorth")]);
            Assert.False(snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey("Years", "")));
            // 无节行的裸键落在空节下（真实 cfg 不会出现，但解析不许崩）
            Assert.True(snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey("", "key without section")));
        }

        /// <summary>
        /// r2 P3③：节头必须以 ']' 收尾才算节（与 BepInEx 的 INI 解析对齐）。
        /// "[Soul] junk" 这种尾随文本行 BepInEx 不认作节；若解析器取第一个 ']' 就认节，
        /// 后面的键会被错挂到该节上，旧值搬家就搬错对象。
        /// </summary>
        [Fact]
        public void ParseRawValues_SectionHeaderMustEndWithBracket()
        {
            string[] lines =
            {
                "[Soul]",
                "BeastFormSeconds = 30",
                "[武魂] junk",            // 尾随文本：不算节头
                "TrueBodySeconds = 45",    // 仍归 [Soul]
                "[按键]\t",               // 尾随空白 trim 后以 ']' 收尾 → 算节头
                "魂技键1 = J",
            };

            var snapshot = ConfigLocalizationRules.ParseRawValues(lines);

            Assert.Equal("30", snapshot[ConfigLocalizationRules.SnapshotKey("Soul", "BeastFormSeconds")]);
            Assert.Equal("45", snapshot[ConfigLocalizationRules.SnapshotKey("Soul", "TrueBodySeconds")]);
            // 没被 "[武魂] junk" 骗走（否则旧值会搬到错的新键上）
            Assert.False(snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey("武魂", "TrueBodySeconds")));
            Assert.Equal("J", snapshot[ConfigLocalizationRules.SnapshotKey("按键", "魂技键1")]);
        }

        [Fact]
        public void ParseRawValues_NullOrEmptyIsSafe()
        {
            Assert.Empty(ConfigLocalizationRules.ParseRawValues(null));
            Assert.Empty(ConfigLocalizationRules.ParseRawValues(new string[0]));
        }

        // ---------- 端到端演练：一份老英文 cfg 走完映射表 ----------

        [Fact]
        public void MigrationScenario_MovesUntouchedOldValuesAndKeepsPlayerEdits()
        {
            // 老玩家 cfg：BeastFormSeconds 玩家改成了 30；TrueBodySpirit 仍是出厂 true；Rings.Caps 自定义
            string[] oldCfg =
            {
                "[General]",
                "Enabled = true",
                "BalanceDefaultsVersion = 3",
                "[Soul]",
                "BeastFormSeconds = 30",
                "BeastFormCooldown = 1",
                "TrueBodySpirit = true",
                "[Rings]",
                "Caps = 1,2,3,4,5,6,7,8,9",
                "[HUD]",
                "Show = false",
                "[Controls]",
                "SkillSlot1 = J",
            };

            var snapshot = ConfigLocalizationRules.ParseRawValues(oldCfg);
            var newValues = new Dictionary<string, string>(StringComparer.Ordinal);
            int moved = 0, dropped = 0;

            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                string oldRaw;
                bool oldPresent = snapshot.TryGetValue(ConfigLocalizationRules.SnapshotKey(mapping.OldSection, mapping.OldKey), out oldRaw);
                bool newPresent = snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey(mapping.NewSection, mapping.NewKey));
                switch (ConfigLocalizationRules.Decide(oldPresent, newPresent))
                {
                    case ConfigKeyMigrateAction.MoveValue:
                        newValues[mapping.NewFullKey] = oldRaw;
                        moved++;
                        break;
                    case ConfigKeyMigrateAction.PreferNewAndDropOld:
                        dropped++;
                        break;
                }
            }

            Assert.Equal(8, moved);      // Enabled / 默认值迁移版本 / 附体持续秒数 / 附体收放冷却 / 真身魂兽虚影 / 各槽吸收上限 / 显示等级HUD / 魂技键1
            Assert.Equal(0, dropped);
            // 玩家自定义值一字不差搬过来
            Assert.Equal("30", newValues["武魂.附体持续秒数"]);
            Assert.Equal("1,2,3,4,5,6,7,8,9", newValues["魂环.各槽吸收上限"]);
            Assert.Equal("J", newValues["按键.魂技键1"]);
            Assert.Equal("3", newValues["常规.默认值迁移版本"]);
            Assert.Equal("false", newValues["战斗界面.显示等级HUD"]);
            Assert.Equal("true", newValues["武魂.真身魂兽虚影"]);
            // 没出现在老 cfg 里的键一定不产生「搬值」（否则会把空值写进新键）
            Assert.False(newValues.ContainsKey("魂力.基础上限"));
        }

        [Fact]
        public void MigrationScenario_PrefersNewValueWhenBothSidesExist()
        {
            // 玩家已经自己在中文键上写了值（或上次迁移后又被 GUI 改过），此时旧值必须让位
            string[] cfg =
            {
                "[Soul]",
                "BeastFormSeconds = 30",
                "[武魂]",
                "附体持续秒数 = 45",
            };

            var snapshot = ConfigLocalizationRules.ParseRawValues(cfg);
            var mapping = FindMapping("Soul", "BeastFormSeconds");
            bool oldPresent = snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey(mapping.OldSection, mapping.OldKey));
            bool newPresent = snapshot.ContainsKey(ConfigLocalizationRules.SnapshotKey(mapping.NewSection, mapping.NewKey));

            Assert.Equal(ConfigKeyMigrateAction.PreferNewAndDropOld, ConfigLocalizationRules.Decide(oldPresent, newPresent));
            // 新值（45）不动；旧键（30）丢掉
            Assert.Equal("45", snapshot[ConfigLocalizationRules.SnapshotKey("武魂", "附体持续秒数")]);
            Assert.Equal("30", snapshot[ConfigLocalizationRules.SnapshotKey("Soul", "BeastFormSeconds")]);
        }

        private static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (c >= '\u4e00' && c <= '\u9fff') return true;
            }
            return false;
        }

        private static ConfigLocalizationMapping FindMapping(string oldSection, string oldKey)
        {
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (mapping.OldSection == oldSection && mapping.OldKey == oldKey) return mapping;
            }
            Assert.Fail("映射表里找不到旧键：" + oldSection + "." + oldKey);
            return null;
        }

        [Fact]
        public void SnapshotKey_DoesNotCollideAcrossSectionBoundaries()
        {
            // "AB"+"C" 与 "A"+"BC" 必须落在不同的键上（分隔符不是可省略的拼接）
            Assert.NotEqual(
                ConfigLocalizationRules.SnapshotKey("AB", "C"),
                ConfigLocalizationRules.SnapshotKey("A", "BC"));
        }
    }

    /// <summary>
    /// 工单 cfg-zh · 宿主接线源码锁：映射表与 DouluoDalu.cs 必须双向对齐，且迁移顺序固定。
    /// </summary>
    public sealed class ConfigLocalizationSourceLockTests
    {
        [Fact]
        public void SourceLock_HostBindsOnlyNewChineseNamesCoveredByMapping()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            var newPairs = NewPairSet();

            MatchCollection literalBinds = Regex.Matches(plugin, @"Bind(?:Rule|Local)\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*(?:,|\))");
            Assert.True(literalBinds.Count >= 118, "Bind 调用行数异常：" + literalBinds.Count);
            foreach (Match match in literalBinds)
            {
                string pair = match.Groups[1].Value + "." + match.Groups[2].Value;
                Assert.True(newPairs.Contains(pair), "宿主绑定了映射表里没有的新键（漏改或拼错）：" + pair);
            }

            // 三条循环族：键名是前缀 + 索引，源码锁单独钉住前缀与槽位数
            Assert.Contains("\"魂技键\" + (si + 1)", plugin);
            Assert.Contains("\"食物快捷\" + (fi + 1)", plugin);
            Assert.Contains("\"箭矢快捷\" + (ai + 1)", plugin);
            for (int i = 1; i <= 9; i++) Assert.True(newPairs.Contains("按键.魂技键" + i), "缺映射：按键.魂技键" + i);
            for (int i = 1; i <= 3; i++)
            {
                Assert.True(newPairs.Contains("按键.食物快捷" + i), "缺映射：按键.食物快捷" + i);
                Assert.True(newPairs.Contains("按键.箭矢快捷" + i), "缺映射：按键.箭矢快捷" + i);
            }
        }

        /// <summary>
        /// M8-16：等阶称号配置链四段源码锁——① 绑定默认值由 Core 出厂表拼接派生（单真源，不在绑定处再写一份）
        /// ② BindConfigEntries 绑定后立即写 Core 注入点 ③ CoopSyncManager.OnConfigSynced 同步后重算
        /// ④ SoulState.Title 薄包装继续走 SoulProgression.Title（消费端零改动）。
        /// </summary>
        [Fact]
        public void SourceLock_RankTitleConfigChainIsWired()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            string coop = ReadSource("src", "CoopSyncManager.cs");

            // ① 绑定默认值由 Core 出厂表拼接派生（不允许在 Bind 默认值里再写一遍中文表，否则两处各写）；
            //   节名/键名正确性由 SourceLock_HostBindsOnlyNewChineseNamesCoveredByMapping 与
            //   SourceLock_EveryMappingTargetIsActuallyBoundByHost 两个既有锁兜底，这里只锁派生关系。
            Assert.Contains("CfgRankTitles = BindRule(", plugin);
            Assert.Contains("CfgRankThresholds = BindRule(", plugin);
            Assert.Contains("string.Join(\",\", SoulProgression.DefaultTitles)", plugin);
            Assert.Contains("string.Join(\",\", SoulProgression.DefaultTitleThresholds)", plugin);
            Assert.DoesNotContain("封号斗罗", plugin);

            // ② 绑定后立即写注入点（ApplyRankTitleConfig 在 BindConfigEntries 内被调用）
            Assert.Contains("ApplyRankTitleConfig();", plugin);
            // ③ 同步回调重算（房主改 Rank.* 后客户端同步生效；单客户端断言，真双人留债 17 单）
            Assert.Contains("DouluoPlugin.ApplyRankTitleConfig();", coop);
            // ④ 消费端零改动：SoulState.Title 仍是 SoulProgression.Title 薄包装
            Assert.Contains("return SoulProgression.Title(level);", plugin);
        }

        [Fact]
        public void SourceLock_HostHasNoEnglishLegacySectionNames()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            string[] legacySections =
            {
                "General", "Leveling", "Spirit", "HUD", "UI", "Rings", "Affixes", "SoulWeapon", "SoulBone",
                "Skills", "Soul", "Awaken", "Buffs", "Mastery", "Presentation", "Forge", "Years", "Coop",
                "Controls", "Visual", "Debug", "Rank",
            };
            foreach (string section in legacySections)
            {
                Assert.DoesNotContain("BindRule(\"" + section + "\"", plugin);
                Assert.DoesNotContain("BindLocal(\"" + section + "\"", plugin);
            }
        }

        [Fact]
        public void SourceLock_EveryMappingTargetIsActuallyBoundByHost()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                bool literal = plugin.Contains("BindRule(\"" + mapping.NewSection + "\", \"" + mapping.NewKey + "\"")
                    || plugin.Contains("BindLocal(\"" + mapping.NewSection + "\", \"" + mapping.NewKey + "\"");
                if (literal) continue;

                // 循环族成员：键名由前缀 + 索引拼出
                Match family = Regex.Match(mapping.NewKey, "^(魂技键|食物快捷|箭矢快捷)(\\d)$");
                Assert.True(family.Success, "映射表里的新键没有对应宿主绑定：" + mapping.NewFullKey);
                Assert.Contains("\"" + family.Groups[1].Value + "\" + (", plugin);
            }
        }

        [Fact]
        public void SourceLock_SnapshotHappensBeforeFirstBind()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            int readLines = plugin.IndexOf("string[] legacyCfgLines = ReadConfigFileLines();", StringComparison.Ordinal);
            int parse = plugin.IndexOf("ConfigLocalizationRules.ParseRawValues(legacyCfgLines)", StringComparison.Ordinal);
            int saveOff = plugin.IndexOf("Config.SaveOnConfigSet = false;", StringComparison.Ordinal);
            int firstBind = plugin.IndexOf("CfgEnabled = BindRule(", StringComparison.Ordinal);

            Assert.True(readLines > 0, "找不到绑前 cfg 读取");
            Assert.True(parse > 0, "找不到快照解析");
            Assert.True(saveOff > 0, "找不到关自动落盘");
            Assert.True(firstBind > 0, "找不到第一条 Bind 调用");
            // 快照必须先于任何 Bind：BepInEx 一旦 Bind 就会给新键写默认值，之后再读文件就晚了
            Assert.True(readLines < firstBind, "旧 cfg 文本读取必须在第一条 Bind 之前");
            Assert.True(parse < firstBind, "旧值快照解析必须在第一条 Bind 之前");
            // r2 P2：关自动落盘也必须在第一条 Bind 之前（否则 Bind 会立刻把「新键=默认值」写进文件）
            Assert.True(saveOff < firstBind, "关自动落盘必须在第一条 Bind 之前");
        }

        /// <summary>
        /// r2 P1：读失败（legacyReadFailed）时必须「搬值 / 默认值迁移 / 孤儿清理 / 落盘」四步全跳过。
        /// 少跳一步就会灭值：默认值迁移会把版本号写成 3 并 Save，下次启动就被判成「新旧都有 → 新值优先」。
        /// 守卫写全了但测试不改 = 没锁住，所以这里按位置切片断言，不看全文 Contains。
        /// </summary>
        [Fact]
        public void SourceLock_ReadFailureSkipsAllFourStepsIncludingDefaultMigration()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("bool legacyReadFailed = legacyCfgLines == null;", plugin);

            int guard = plugin.IndexOf("if (legacyReadFailed)", StringComparison.Ordinal);
            Assert.True(guard > 0, "找不到 legacyReadFailed 守卫");
            int guardEnd = plugin.IndexOf("return;", guard, StringComparison.Ordinal);
            Assert.True(guardEnd > guard, "守卫里必须直接 return（不是只跳一部分）");

            // 守卫之前的代码里绝不允许出现迁移调用（否则等于没守）
            string beforeGuard = plugin.Substring(0, guard);
            Assert.DoesNotContain("MigrateLegacyConfigKeys(", beforeGuard);
            Assert.DoesNotContain("MigrateLegacyConfigDefaults(", beforeGuard);
            Assert.DoesNotContain("PruneOrphanedConfigEntries(", beforeGuard);

            // 守卫之后四步都要在，且顺序固定：搬值 → 默认迁移 → 孤儿清理 → 统一落盘
            string afterGuard = plugin.Substring(guardEnd);
            int keys = afterGuard.IndexOf("MigrateLegacyConfigKeys(legacyRawValues);", StringComparison.Ordinal);
            int defaults = afterGuard.IndexOf("MigrateLegacyConfigDefaults();", StringComparison.Ordinal);
            int prune = afterGuard.IndexOf("PruneOrphanedConfigEntries();", StringComparison.Ordinal);
            int save = afterGuard.IndexOf("Config.Save();", StringComparison.Ordinal);
            Assert.True(keys > 0 && defaults > keys && prune > defaults && save > prune,
                "守卫后的顺序必须是 搬值 → 默认值迁移 → 孤儿清理 → 统一落盘");
        }

        /// <summary>
        /// r4 N1/N4：恢复自动落盘只在成功路径，且必须写在 finally 块内（块边界切片到下一方法声明，
        /// 而不是全文搜「finally」存在）。读失败或迁移中途抛异常时 SaveOnConfigSet 整个会话保持关闭，
        /// 否则残留写盘会把「新键默认值 + 旧英文键玩家值」混合落盘，下次启动灭光玩家旧值。
        /// </summary>
        [Fact]
        public void SourceLock_AutoSaveRestoredInFinallyOnlyOnSuccessPath()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            int saveBefore = plugin.IndexOf("bool saveOnConfigSetBeforeMigration = Config.SaveOnConfigSet;", StringComparison.Ordinal);
            int saveOff = plugin.IndexOf("Config.SaveOnConfigSet = false;", StringComparison.Ordinal);
            int call = plugin.IndexOf("BindConfigEntries(legacyRawValues, legacyReadFailed);", StringComparison.Ordinal);
            int restore = plugin.IndexOf("Config.SaveOnConfigSet = saveOnConfigSetBeforeMigration;", StringComparison.Ordinal);

            Assert.True(saveBefore > 0 && saveOff > saveBefore && call > saveOff && restore > call,
                "时序必须是 记住原值 → 关自动落盘 → 绑定+迁移 → 恢复");

            // 读失败旗标必须在关自动落盘（进入迁移窗口）之前就置真，否则读失败时 finally 会把开关恢复
            int readFailFlag = plugin.IndexOf("ConfigMigrationFailed = legacyReadFailed;", StringComparison.Ordinal);
            Assert.True(readFailFlag > 0 && readFailFlag < saveBefore, "读失败旗标必须在关自动落盘之前置真");

            // 块边界切片：finally 关键字到下一个方法声明（TryPersistConfig）之间的整块，
            // 恢复必须落在其中，且被「成功路径」旗标门禁——读失败/异常时不许恢复。
            int finallyStart = plugin.IndexOf("finally", call, StringComparison.Ordinal);
            Assert.True(finallyStart > call, "绑定调用之后必须跟 finally");
            int methodEnd = plugin.IndexOf("public static bool TryPersistConfig", finallyStart, StringComparison.Ordinal);
            Assert.True(methodEnd > finallyStart, "找不到 finally 后的第一个方法声明 TryPersistConfig");
            string finallyRegion = plugin.Substring(finallyStart, methodEnd - finallyStart);

            int exceptionFlag = finallyRegion.IndexOf("ConfigMigrationFailed = true;", StringComparison.Ordinal);
            int gate = finallyRegion.IndexOf("if (!ConfigMigrationFailed)", StringComparison.Ordinal);
            int restoreInRegion = finallyRegion.IndexOf("Config.SaveOnConfigSet = saveOnConfigSetBeforeMigration;", StringComparison.Ordinal);
            Assert.True(restoreInRegion > 0, "恢复自动落盘必须写在 finally 块内");
            Assert.True(gate > 0 && gate < restoreInRegion, "恢复必须被 !ConfigMigrationFailed 成功路径旗标门禁");
            Assert.True(exceptionFlag > 0 && exceptionFlag < gate, "异常路径必须在恢复之前补置 ConfigMigrationFailed");
        }

        /// <summary>
        /// r4 N1：三处显式写点（双浏览器 + dd_setdespawn）必须走统一门禁 TryPersistConfig。
        /// 双浏览器显式 ConfigFile.Save() 会绕过 SaveOnConfigSet 开关，读失败时若照常 Save 就会把混合状态写盘；
        /// dd_setdespawn 的 .Value= 走 SaveOnConfigSet，也要借门禁打日志明示「本次改动不持久化」。
        /// </summary>
        [Fact]
        public void SourceLock_ExplicitConfigWritesAreGatedByMigrationSentinel()
        {
            string anim = ReadSource("src", "AnimBrowser.cs");
            string sound = ReadSource("src", "SoundBrowser.cs");
            string console = ReadSource("src", "ConsoleCommands.cs");

            // 双浏览器：显式 ConfigFile.Save() 必须包在 if (TryPersistConfig()) 门禁块内，块外不得有裸 Save
            AssertBrowserSaveGated(anim, "AnimBrowser");
            AssertBrowserSaveGated(sound, "SoundBrowser");
            // dd_setdespawn：借 TryPersistConfig() 打日志（读失败时不落盘由 SaveOnConfigSet 关闭兜底）
            Assert.Contains("DouluoPlugin.TryPersistConfig();", console);
        }

        // 切片断言：唯一一处 ConfigFile.Save() 必须落在 if (DouluoPlugin.TryPersistConfig()) 门禁块的花括号内，
        // 纯 Contains 会被「注释里写上门禁字样」骗过，这里按花括号配对切片钉死块归属。
        private static void AssertBrowserSaveGated(string source, string name)
        {
            Assert.Equal(1, CountOf(source, "ConfigFile.Save()"));
            int gateIdx = source.IndexOf("if (DouluoPlugin.TryPersistConfig())", StringComparison.Ordinal);
            Assert.True(gateIdx > 0, name + " 缺 TryPersistConfig 门禁");
            int gateBrace = source.IndexOf('{', gateIdx);
            Assert.True(gateBrace > gateIdx, name + " 门禁后必须有 {");
            string gateBlock = SliceBracedBlock(source, gateBrace);
            Assert.True(gateBlock.Length > 0, name + " 门禁块括号不配对");
            int saveIdx = source.IndexOf("ConfigFile.Save()", StringComparison.Ordinal);
            Assert.True(saveIdx > gateBrace && saveIdx < gateBrace + gateBlock.Length,
                name + " 的 ConfigFile.Save() 必须在 TryPersistConfig 门禁块内");
        }

        /// <summary>
        /// r4 N3：迁移窗口内的落盘只能有 BindConfigEntries 尾部统一 Save 一次。
        /// MigrateLegacyConfigDefaults / PruneOrphanedConfigEntries 内的中间 Save 必须删掉，
        /// 否则「要么全部生效、要么一个字节未动」的原子性被打破（中间 Save 会把半成品写盘）。
        /// </summary>
        [Fact]
        public void SourceLock_HostHasExactlyOneConfigSave()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            // 正则匹配（允许空白）+ 剔除 // 注释，防止字面量锁被 Config . Save ( ) 或注释里的 Config.Save() 绕过。
            int codeSaves = 0;
            foreach (string line in plugin.Split('\n'))
            {
                string code = line;
                int comment = code.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0) code = code.Substring(0, comment);
                if (Regex.IsMatch(code, @"Config\s*\.\s*Save\s*\(\s*\)\s*;"))
                {
                    codeSaves++;
                }
            }
            Assert.Equal(1, codeSaves);
        }

        /// <summary>
        /// r6 P2：尾部统一 Config.Save() 必须包 try/catch。cfg 只读/被占用会抛 UnauthorizedAccessException，
        /// 上抛会中断 Awake 后续 Harmony/控制台/CoopSync 初始化；失败置 ConfigMigrationFailed=true 让
        /// TryPersistConfig 门禁接管本会话，Mod 其余初始化照常。
        /// </summary>
        [Fact]
        public void SourceLock_UnifiedConfigSaveIsGuardedByTryCatch()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            int saveIdx = plugin.IndexOf("Config.Save();", StringComparison.Ordinal);
            Assert.True(saveIdx > 0, "找不到 Config.Save();");
            int tryIdx = plugin.LastIndexOf("try", saveIdx, StringComparison.Ordinal);
            Assert.True(tryIdx > 0 && tryIdx < saveIdx, "Config.Save(); 之前必须有 try");
            int tryBrace = plugin.IndexOf('{', tryIdx);
            Assert.True(tryBrace > tryIdx && tryBrace < saveIdx, "Config.Save(); 必须在 try 块内");
            int catchIdx = plugin.IndexOf("catch", saveIdx, StringComparison.Ordinal);
            Assert.True(catchIdx > saveIdx, "Config.Save(); 之后必须有 catch");
            string catchBlock = SliceBracedBlock(plugin, plugin.IndexOf('{', catchIdx));
            Assert.Contains("ConfigMigrationFailed = true;", catchBlock);
        }

        /// <summary>
        /// r6 P3-6/P3-8：dd_adminaudit 不得硬编码中文节/键名，改从映射表反查（单一真源，改名漏改会静默假阴性）；
        /// NewFullKey 因此被 NewFullKeyOf 用上（不是死代码）。
        /// </summary>
        [Fact]
        public void SourceLock_AdminAuditLooksUpKeysFromMapping()
        {
            string console = ReadSource("src", "ConsoleCommands.cs");
            string rules = ReadSource("src", "Core", "ConfigLocalizationRules.cs");
            Assert.DoesNotContain("Section == \"魂环\"", console);
            Assert.DoesNotContain("Key == \"头顶年份标签\"", console);
            Assert.DoesNotContain("Section == \"按键\"", console);
            Assert.DoesNotContain("Key == \"吸收魂环键\"", console);
            Assert.Contains("ConfigLocalizationRules.NewFullKeyOf(", console);
            Assert.Contains("NewFullKeyOf(\"Rings\", \"ShowLabels\")", console);
            Assert.Contains("NewFullKeyOf(\"Controls\", \"AbsorbKey\")", console);
            Assert.Contains("return mapping.NewFullKey;", rules);
        }

        [Fact]
        public void SourceLock_HostMovesValueThroughSerializedApiNotTypeSwitch()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            // 值搬运必须走 BepInEx 自身的序列化入口：float/bool/键位/字符串一视同仁，
            // 手写 if (type == float) 那种分支迟早漏掉一种键型（如 KeyboardShortcut）
            Assert.Contains("target.SetSerializedValue(rawValue);", plugin);
            Assert.Contains("ConfigEntryBase target = FindLiveConfigEntry(", plugin);
            // 目标没绑上时不许清旧键（否则值两边都没了）
            Assert.Contains("if (target == null) { targetMissing++; continue; }", plugin);
            // 单项坏值不能连坐其余项（搬值期间不落盘由 BindConfig 的外层守卫负责，见下一个锁）
            Assert.Contains("badValue++;", plugin);
            // r6 P3-1：搬值前先借 TomlTypeConverter 试解析（SetSerializedValue 内部吞异常不 throw，直接调会虚报 moved）
            Assert.Contains("TomlTypeConverter.ConvertToValue(rawValue, target.SettingType);", plugin);
            Assert.Contains("的值无法解析", plugin);
            // r2 观察项A：目标未绑定时的日志不得再写「旧键保留」（孤儿清理随后会统一收走），要与实现一致
            Assert.DoesNotContain("已跳过，旧键保留", plugin);
            Assert.Contains("项新键未绑定（已跳过搬值）", plugin);
        }

        /// <summary>
        /// r2 P2：自动落盘开关是「第一条 Bind 之前关、全部算完后在 finally 恢复」的单一开关，
        /// 不允许搬值方法内部再各自 set/finally（多一层就是两处不一致的种子）。
        /// </summary>
        [Fact]
        public void SourceLock_OnlyOneAutoSaveToggleInHost()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(plugin, "Config.SaveOnConfigSet = false;"));
            Assert.Equal(1, CountOf(plugin, "Config.SaveOnConfigSet = saveOnConfigSetBeforeMigration;"));
        }

        /// <summary>
        /// r3（P3②收口）：端内回归所有「等真身到期」的等待都不得写死 25 秒，必须读实机 cfg 的真身持续秒数。
        /// 全脚本 15 处等待统一走 Wait-TrueBodyExpired，4 个「等前序残留真身到期」轮询循环上界也时长派生。
        /// </summary>
        [Fact]
        public void SourceLock_RegressionWaitsConfiguredTrueBodyDuration()
        {
            string regression = ReadSource("dev", "regression.ps1");

            // 1) 唯一口径：两个助手存在——Get-TrueBodySeconds 读实机 cfg（[武魂] 真身持续秒数，缺省回落 300），
            //    Wait-TrueBodyExpired = Ceiling(时长) + 2 秒余量。所有真身等待必须走它们。
            Assert.Contains("function Get-TrueBodySeconds() {", regression);
            Assert.Contains("真身持续秒数\\s*=\\s*(\\S+)", regression);
            // T4-a（需求 truebody-v1 §B1）：回落值必须跟 canon 默认 300（由 25 改定），否则未绑定 cfg 时等待只有 27s
            Assert.Contains("return 300.0", regression);
            Assert.DoesNotContain("return 25.0", regression);
            Assert.Contains("function Wait-TrueBodyExpired() {", regression);
            Assert.Contains("$tbWaitSec = [int][Math]::Ceiling((Get-TrueBodySeconds)) + 2", regression);

            // 2) 全脚本不得再出现写死的 25 秒真身等待
            Assert.DoesNotContain("Start-Sleep -Seconds 25", regression);
            Assert.DoesNotContain("$tbSeconds = 25.0", regression);

            // 3) 调用点数对账：15 处「等真身到期」全部改走助手（t07 + t13 + f30 + f31×4 + f32×4 + f33×4；少一处就是漏改）
            //    任意缩进口径（^\s*...$），防 if 块内新增漏计
            Assert.Equal(15, Regex.Matches(regression, @"^\s*Wait-TrueBodyExpired\s*$", RegexOptions.Multiline).Count);

            // 4) 「等前序残留真身到期」的 4 个轮询循环上界也不得写死（旧口径 25+5=30），必须时长派生
            Assert.Equal(4, CountOf(regression, "Ceiling((Get-TrueBodySeconds)) + 10"));
        }

        /// <summary>
        /// r3（P3②收口）：真身剩余秒断言不得钉死 2[0-5] 区间（cfg 改成 60 就假红），改为按实机时长取区间。
        /// </summary>
        [Fact]
        public void SourceLock_RegressionTrueBodyRemainAssertionIsDynamic()
        {
            string regression = ReadSource("dev", "regression.ps1");
            Assert.DoesNotContain("remain=2[0-5]", regression);
            // skills 数非判据对象（D27-r2/D31 裁决）：吸环随机授技每轮不同，正则放宽为 skills=数字
            Assert.Contains("[regex]::Match($tbLinkLog, '\\[Passive\\] truebody link applied skills=\\d+ auras=1 remain=([0-9.]+)')", regression);
            Assert.DoesNotContain("truebody link applied skills=1 auras=1", regression);
            Assert.Contains("$tbCfgSeconds = Get-TrueBodySeconds", regression);
            Assert.Contains("-ge ($tbCfgSeconds - 6.0) -and [double]$tbRemainMatch.Groups[1].Value -le ($tbCfgSeconds + 0.5)", regression);
        }

        /// <summary>
        /// r4 N5：Get-TrueBodySeconds 返回值必须镜像 BalanceClampRules.TrueBodyDurationSeconds 的
        /// Math.Max(1f,·) 下限（cfg≤0/病态值按 1 算），否则端内等待与实机时长口径不一致。
        /// </summary>
        [Fact]
        public void SourceLock_RegressionTrueBodySecondsMirrorsClampLowerBound()
        {
            string regression = ReadSource("dev", "regression.ps1");
            // 完整值 token（含负号/科学计数法），不再用 [0-9.]+ 截断
            Assert.Contains("真身持续秒数\\s*=\\s*(\\S+)", regression);
            Assert.DoesNotContain("真身持续秒数\\s*=\\s*([0-9.]+)", regression);
            // InvariantCulture TryParse + NaN/±∞ 兜底 + Max(1,·) 下限，逐分支对齐真源
            Assert.Contains("[double]::TryParse($Matches[1]", regression);
            Assert.Contains("InvariantCulture", regression);
            Assert.Contains("-not [double]::IsNaN($tbVal)", regression);
            Assert.Contains("-not [double]::IsInfinity($tbVal)", regression);
            Assert.Contains("[Math]::Max(1.0, $tbVal)", regression);
        }

        private static HashSet<string> NewPairSet()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                set.Add(mapping.NewSection + "." + mapping.NewKey);
            }
            return set;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            // 仓库 src 文件是 CRLF，File.ReadAllText 不归一化换行，含换行的断言必须先归一化
            return File.ReadAllText(path).Replace("\r\n", "\n");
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

        // 从 openBraceIdx 处的 { 开始，按花括号配对切出整块（到配对的 } 为止）。
        // 这些方法体内没有字符串字面量里的裸 { } 干扰，简单计数即可。
        /// <summary>从 openBraceIdx 处的 '{' 按花括号配平切出整块（含首尾括号）；委托 tests/SourceLockKit.cs 单源（跳过字符串/char/注释里的花括号，不再依赖「本方法体内没有带裸花括号的字符串」这种假设）。</summary>
        private static string SliceBracedBlock(string source, int openBraceIdx)
        {
            return SourceLockKit.SliceBracedBlock(source, openBraceIdx);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
