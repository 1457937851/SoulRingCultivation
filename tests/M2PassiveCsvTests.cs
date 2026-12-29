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
    /// 工单 09 真实数据门禁：直接读仓库里的 `data/wuhun.csv`、`data/active_skill_defs.csv`、
    /// `data/passive_skill_defs.csv` **字节**，用 <see cref="FourCsvValidator"/> 跑 Full 模式全链路，
    /// 再把真实 504 行喂给 <see cref="PassiveEngine"/> 确认「能算出数值」而不是只写得好看。
    ///
    /// 表现表（`skill_presentation.csv`）属工单 10，尚未落盘：这里用 xUnit 夹具
    /// （<see cref="SkillV2Fixture.PresentationCsv"/>）补齐——它的 `skill_id` 集合与真实
    /// 504 主动 + 504 被动严格 1:1，因此表现表双向外键校验对真实数据是真跑，不是被短路。
    /// </summary>
    public sealed class M2PassiveCsvTests
    {
        private const string WuhunFile = "wuhun.csv";
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";

        /// <summary>
        /// 55 条「真身联动」的权威清单（m2-coords-08-10 §12.3：P07 13 条 / P08 33 条 / P09 9 条），
        /// 覆盖除 W22 灵肴鼎以外的全部 55 武魂，一个不多一个不少。
        /// </summary>
        private static readonly string[] TrueBodyIds =
        {
            "W01_P08", "W02_P09", "W03_P08", "W04_P08", "W05_P08", "W06_P08",
            "W07_P08", "W08_P08", "W10_P07", "W11_P07", "W12_P08", "W13_P08",
            "W15_P08", "W16_P08", "W17_P08", "W18_P08", "W19_P07", "W20_P08",
            "W21_P08", "B01_P09", "B02_P09", "B03_P09", "B04_P08", "B05_P07",
            "B06_P08", "B07_P08", "B08_P09", "B09_P08", "B10_P07", "B11_P08",
            "B12_P08", "B13_P08", "B14_P07", "B15_P08", "B16_P08", "B17_P08",
            "S01_P07", "S02_P08", "S03_P07", "S04_P07", "S05_P07", "S06_P07",
            "S07_P07", "S08_P08", "B18_P09", "B19_P09", "B20_P08", "B21_P08",
            "B22_P08", "B23_P08", "B24_P09", "B25_P09", "B26_P08", "B27_P08",
            "B28_P07"
        };

        /// <summary>
        /// 50 条「魂力回复」被动：原表 49 条同名被动 + `W01_P05 剑意回魂`（命中回魂的语义等价条）。
        /// 这 50 条必须真实写 `spirit_regen`，绝不能再错加成魂力上限。
        /// </summary>
        private static readonly string[] SpiritRegenIds =
        {
            "B01_P08", "B02_P08", "B03_P08", "B04_P07", "B05_P06", "B06_P07",
            "B07_P07", "B08_P08", "B09_P05", "B10_P06", "B11_P07", "B12_P07",
            "B13_P07", "B14_P05", "B15_P07", "B16_P07", "B17_P07", "B18_P08",
            "B19_P08", "B20_P07", "B21_P07", "B22_P05", "B23_P07", "B24_P08",
            "B25_P08", "B26_P07", "B27_P07", "B28_P06", "S01_P05", "S02_P07",
            "S03_P06", "S04_P06", "S05_P06", "S06_P05", "S07_P06", "S08_P07",
            "W01_P05", "W02_P08", "W03_P06", "W05_P06", "W10_P03", "W11_P05",
            "W12_P07", "W15_P07", "W16_P07", "W17_P07", "W18_P07", "W19_P06",
            "W20_P09", "W21_P09"
        };

        /// <summary>5 类假标签 / 6 行的收实结果（`B13` 与 `B26` 的「夜视」各占一行，且不得重名）。</summary>
        private static readonly Dictionary<string, string> FakeLabelRenames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "B14_P02", "幽魂轻身" },   // 短暂穿墙
            { "B05_P02", "龙翼轻身" },   // 短距滑翔
            { "B13_P05", "夜蝠洞察" },   // 夜视
            { "B26_P05", "猩红洞察" },   // 夜视（换风味词，避免与 B13 重名）
            { "W15_P01", "矿脉削韧" },   // 寻矿
            { "B16_P01", "蛛步敏捷" },   // 攀爬
        };

        private static readonly string[] EarlyBeastIds =
        {
            "B01", "B02", "B03", "B04", "B05", "B06", "B07", "B08", "B09", "B10",
            "B11", "B12", "B13", "B14", "B15"
        };

        private static readonly string[] LateBeastIds =
        {
            "B18", "B19", "B20", "B21", "B22", "B23", "B24", "B25", "B26", "B27", "B28"
        };

        /// <summary>流派修饰三槽位：带 `scope_tag` 时这三个槽位不进常驻汇总，只经 scope 修饰器生效。</summary>
        private static readonly HashSet<PassiveSlot> ScopeModifierSlots = new HashSet<PassiveSlot>
        {
            PassiveSlot.DamagePct, PassiveSlot.StaggerPct, PassiveSlot.KnockbackPct
        };

        // ============================================================================================
        // 1. 编码 / 表头 / 行数
        // ============================================================================================

        [Fact]
        public void PassiveCsv_IsUtf8NoBomLf_WithElevenColumnsAnd504Rows()
        {
            byte[] bytes = ReadDataFile(PassiveFile);
            AssertCleanUtf8Lf(bytes, PassiveFile, 504);
            Assert.Equal(string.Join("|", SkillCsvV2Parser.PassiveColumns), FirstLine(bytes));
            Assert.Equal(11, FirstLine(bytes).Split('|').Length);

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(Decode(bytes), PassiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);
            Assert.Equal(FourCsvValidator.ExpectedPassiveCount, rows.Count);

            foreach (var row in rows)
            {
                Assert.False(string.IsNullOrWhiteSpace(row.NameBase), row.SkillId + " 的 name_base 为空");
                Assert.False(string.IsNullOrWhiteSpace(row.DisplayDesc), row.SkillId + " 的 display_desc 为空");
                Assert.DoesNotContain("|", row.DisplayDesc);
            }
        }

        // ============================================================================================
        // 2. 四表 Full 门禁（真实三表 + 表现表夹具）
        // ============================================================================================

        [Fact]
        public void PassiveCsv_PassesFourCsvValidatorFullGate()
        {
            byte[] wuhun = ReadDataFile(WuhunFile);
            byte[] active = ReadDataFile(ActiveFile);
            byte[] passive = ReadDataFile(PassiveFile);
            // 工单 10 的表现表尚未落盘：用 xUnit 夹具补齐（skill_id 集合与真实 505 + 504 严格一致）
            byte[] presentation = Bytes(SkillV2Fixture.PresentationCsv());

            var report = FourCsvValidator.Validate(
                FourCsvSourceData.FromBytes(wuhun, active, passive, presentation),
                FourCsvValidatorOptions.Full(SkillV2Fixture.WavKeys()));

            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);
            Assert.Equal(505, report.ActiveCount);
            Assert.Equal(504, report.PassiveCount);
            Assert.Equal(1009, report.PresentationCount);
        }

        // ============================================================================================
        // 3. 56 × 9 全覆盖 + 主键/外键
        // ============================================================================================

        [Fact]
        public void PassiveCsv_CoversEveryWuhunAndSlotWithForeignKeys()
        {
            var wuhunIds = WuhunIds();
            var rows = ParsePassiveRows();

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var covered = new HashSet<string>(StringComparer.Ordinal);
            var byId = IndexById(rows);

            foreach (var row in rows)
            {
                Assert.True(seen.Add(row.SkillId), "skill_id 重复：" + row.SkillId);
                Assert.Equal(row.WuhunId + "_P" + row.Slot.ToString("00", CultureInfo.InvariantCulture), row.SkillId);
                Assert.InRange(row.Slot, 1, 9);
                Assert.Contains(row.WuhunId, wuhunIds);
                Assert.True(covered.Add(row.WuhunId + "|" + row.Slot.ToString(CultureInfo.InvariantCulture)),
                    "重复的 (武魂, 槽位)：" + row.WuhunId + " / " + row.Slot);
            }

            Assert.Equal(504, seen.Count);
            Assert.Equal(504, covered.Count);
            Assert.Equal(56 * 9, rows.Count);

            foreach (string wid in wuhunIds)
            {
                for (int slot = 1; slot <= 9; slot++)
                {
                    string id = wid + "_P" + slot.ToString("00", CultureInfo.InvariantCulture);
                    Assert.True(byId.ContainsKey(id), "缺少被动技：" + id);
                }
            }

            // 每条被动都必须有 unique 的显示名（同一武魂内部不允许重名，避免 UI 撞名）
            foreach (string wid in wuhunIds)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (int slot = 1; slot <= 9; slot++)
                {
                    var row = byId[wid + "_P" + slot.ToString("00", CultureInfo.InvariantCulture)];
                    Assert.True(names.Add(row.NameBase), wid + " 内部被动重名：" + row.NameBase);
                }
            }
        }

        // ============================================================================================
        // 4. 55 条真身联动
        // ============================================================================================

        [Fact]
        public void PassiveCsv_TrueBodyLinkIsExactlyFiftyFive_AndW22HasNone()
        {
            var rows = ParsePassiveRows();
            var byId = IndexById(rows);
            var trueBody = new List<PassiveSkillRowV2>();
            foreach (var row in rows)
            {
                if (row.Trigger == PassiveTrigger.TrueBodyActive) trueBody.Add(row);
            }

            Assert.Equal(55, trueBody.Count);
            Assert.Equal(FourCsvValidator.MinTrueBodyLinkSkills, trueBody.Count);

            var expected = new HashSet<string>(TrueBodyIds, StringComparer.Ordinal);
            var actual = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in trueBody) actual.Add(row.SkillId);
            Assert.True(expected.SetEquals(actual), "真身联动清单与权威 55 条不一致：缺 "
                + string.Join(",", Diff(expected, actual)));

            // 除 W22 外每个武魂恰 1 条，且全部落在第 7~9 槽
            var perWuhun = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in trueBody)
            {
                Assert.Equal(PassiveMode.TrueBodyLink, row.Mode);
                Assert.InRange(row.Slot, 7, 9);
                Assert.NotEqual("W22", row.WuhunId);
                perWuhun[row.WuhunId] = (perWuhun.TryGetValue(row.WuhunId, out int n) ? n : 0) + 1;
            }
            Assert.Equal(55, perWuhun.Count);
            foreach (string wid in WuhunIds())
            {
                if (wid == "W22")
                {
                    Assert.False(perWuhun.ContainsKey(wid), "W22 灵肴鼎严禁配置 true_body_active");
                    continue;
                }
                Assert.True(perWuhun.ContainsKey(wid), "武魂 " + wid + " 缺少真身联动");
                Assert.Equal(1, perWuhun[wid]);
            }

            foreach (var row in trueBody)
            {
                // a2 纯报废（legacy 退役批·R1a）：真身领域不再写 condition.radius/duration（键已退役），
                // 引擎恒缺省 12 米持续展开；流派标签仍必须来自 18 个权威标签。
                float retired;
                Assert.False(row.Condition.TryGetFloat("radius", out retired), row.SkillId + " 仍残留 condition.radius");
                Assert.False(row.Condition.TryGetFloat("duration", out retired), row.SkillId + " 仍残留 condition.duration");
                Assert.True(PassiveScopeTags.IsKnown(row.ScopeTag), row.SkillId + " 的 scope_tag 非法：" + row.ScopeTag);

                // effects 必须落在「非流派修饰槽位」上，否则带 scope_tag 时会被引擎从常驻汇总里剔除，
                // 「平时小额常驻 / 真身期翻倍」两件事就都变成 0。
                bool hasRealSlot = false;
                foreach (string key in row.Effects.Keys)
                {
                    PassiveSlot slot;
                    Assert.True(PassiveSlotKeys.TryResolve(key, out slot), row.SkillId + " 的 effects 键无法落地：" + key);
                    if (!ScopeModifierSlots.Contains(slot)) hasRealSlot = true;
                }
                Assert.True(hasRealSlot, row.SkillId + " 的真身行没有任何可生效的常驻槽位");
            }

            // W22 第 1~9 槽全部是食物/团队辅助，且一条 true_body_active 都没有
            for (int slot = 1; slot <= 9; slot++)
            {
                var row = byId["W22_P" + slot.ToString("00", CultureInfo.InvariantCulture)];
                Assert.NotEqual(PassiveTrigger.TrueBodyActive, row.Trigger);
            }
        }

        // ============================================================================================
        // 5. 50 条魂力回复真实写 spirit_regen
        // ============================================================================================

        [Fact]
        public void PassiveCsv_SpiritRegenIsWrittenForAllFiftySpiritPassives()
        {
            var byId = IndexById(ParsePassiveRows());
            Assert.Equal(50, SpiritRegenIds.Length);

            foreach (string id in SpiritRegenIds)
            {
                var row = byId[id];
                float value;
                Assert.True(row.Effects.Has("spirit_regen"), id + " 未写 spirit_regen：" + row.Effects.Describe());
                Assert.True(row.Effects.TryGetFloat("spirit_regen", out value));
                Assert.True(value > 0f, id + " 的 spirit_regen 必须为正数");
            }

            int rowsWithRegen = 0;
            int w22PermanentRegen = 0;
            foreach (var row in byId.Values)
            {
                if (!row.Effects.Has("spirit_regen")) continue;
                rowsWithRegen++;
                // W22 新增的「魂力回复」常驻被动恰 1 条（P08 的同袍回魂光环是 aura 行，另行计数）
                if (row.WuhunId == "W22" && row.Mode == PassiveMode.Permanent) w22PermanentRegen++;
            }
            Assert.True(rowsWithRegen >= 50, "写 spirit_regen 的被动不足 50 条：" + rowsWithRegen);
            Assert.Equal(1, w22PermanentRegen);
            Assert.True(byId["W22_P08"].Effects.Has("spirit_regen"), "W22 的团队回魂光环应写 spirit_regen");

            // 4 条「魂力效率」不是回复，必须走降耗/冷却侧的槽位
            foreach (string id in new[] { "W04_P09", "W06_P09", "W07_P04", "W08_P05" })
            {
                Assert.False(byId[id].Effects.Has("spirit_regen"), id + " 是魂力效率，不该写 spirit_regen");
                Assert.True(byId[id].Effects.Has("cooldown_pct") || byId[id].Effects.Has("spirit_max"),
                    id + " 的魂力效率没有任何落点");
            }

            // 5 条「魂力经济」中的上限成长单独核算
            var spiritMax = byId["W10_P02"];
            Assert.True(spiritMax.Effects.Has("spirit_max"), "W10_P02 魂力上限成长必须写 spirit_max");
            Assert.False(spiritMax.Effects.Has("spirit_regen"));
        }

        // ============================================================================================
        // 6. scope_tag：18 个权威标签 + 约 70 条流派修饰
        // ============================================================================================

        [Fact]
        public void PassiveCsv_ScopeTagsAreAuthoritative_AndAboutSeventyModifiers()
        {
            var rows = ParsePassiveRows();
            var used = new Dictionary<string, int>(StringComparer.Ordinal);
            int modifierRows = 0;
            int trueBodyScoped = 0;

            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.ScopeTag)) continue;

                Assert.True(PassiveScopeTags.IsKnown(row.ScopeTag),
                    row.SkillId + " 的 scope_tag '" + row.ScopeTag + "' 不在 PassiveScopeTags 18 个权威标签内（运行时静默失效）");
                Assert.Equal(PassiveScopeTags.Normalize(row.ScopeTag), row.ScopeTag);

                if (row.Mode == PassiveMode.TrueBodyLink)
                {
                    trueBodyScoped++;
                    // 真身行：标签只用来决定领域脉冲的元素/控制风味，权重槽位一律不写
                    foreach (string key in row.Effects.Keys)
                    {
                        PassiveSlot slot;
                        Assert.True(PassiveSlotKeys.TryResolve(key, out slot));
                        Assert.False(ScopeModifierSlots.Contains(slot),
                            row.SkillId + " 是真身行，带 scope_tag 时 damage/stagger/knockback 会被引擎剔除");
                    }
                    continue;
                }

                modifierRows++;
                used[row.ScopeTag] = (used.TryGetValue(row.ScopeTag, out int n) ? n : 0) + 1;

                // 非真身的流派修饰行必须带权重（damage/stagger/knockback 之一），否则修饰量恒为 0
                bool hasWeight = row.Effects.Has("damage_pct")
                                 || row.Effects.Has("attack_pct")
                                 || row.Effects.Has("stagger_pct")
                                 || row.Effects.Has("knockback_pct");
                Assert.True(hasWeight, row.SkillId + " 带 scope_tag 却没有任何流派修饰权重");
            }

            Assert.Equal(55, trueBodyScoped);
            // 笔记 §12.2 的四桶候选合计 70 条（爪专精 36 + 武器专精 15 + 元素 8 + 亲和 7 = 66，
            // 另有斧术/剑术精通、控制延长、对亡灵、冲锋伤害 10 条刻意扩展）→ 允许 60~90 的带宽
            Assert.InRange(modifierRows, 60, 90);
            Assert.InRange(used.Count, 10, 18);

            // 最重要的几个流派标签必须真的被用到
            foreach (string tag in new[] { "slash", "blunt", "pierce", "poison", "fire", "frost", "undead", "ranged", "two_handed", "aoe" })
            {
                Assert.True(used.ContainsKey(tag), "scope_tag '" + tag + "' 未在任何流派修饰行上出现");
            }
        }

        // ============================================================================================
        // 7. 7 种触发器全覆盖 + mode ↔ trigger 合法配对
        // ============================================================================================

        [Fact]
        public void PassiveCsv_CoversAllSevenTriggers_WithLegalModePairing()
        {
            var rows = ParsePassiveRows();
            var triggers = new HashSet<PassiveTrigger>();
            var modes = new HashSet<PassiveMode>();

            foreach (var row in rows)
            {
                triggers.Add(row.Trigger);
                modes.Add(row.Mode);

                Assert.True(SkillV2Enums.IsPassiveTriggerAllowed(row.Mode, row.Trigger),
                    row.SkillId + " 的 mode/trigger 非法：" + SkillV2Enums.ToWire(row.Mode) + "/" + SkillV2Enums.ToWire(row.Trigger));

                if (row.Trigger == PassiveTrigger.None)
                {
                    Assert.True(row.Condition.IsEmpty, row.SkillId + " trigger=none 必须留空 condition");
                }
                if (row.Trigger == PassiveTrigger.HpBelow)
                {
                    float hpPct;
                    Assert.True(row.Condition.TryGetFloat("hp_pct", out hpPct), row.SkillId + " hp_below 缺 hp_pct");
                    Assert.InRange(hpPct, 0f, 100f);
                    Assert.True(hpPct > 0f);
                }
                if (row.Trigger == PassiveTrigger.AllyAura)
                {
                    // a2 纯报废（legacy 退役批·R1a）：condition.radius 已退役，光环半径恒缺省 12 ⇒ 行上禁止再写。
                    float radius;
                    Assert.False(row.Condition.TryGetFloat("radius", out radius), row.SkillId + " ally_aura 仍残留 condition.radius");
                }
                if (row.Trigger == PassiveTrigger.OnHit)
                {
                    // on_hit：回魂写 spirit_regen；致残写 hit_slow_pct（唯一对敌槽，引擎把它投给命中目标）。
                    // 旧口径「负的 move_speed_pct」已废：那是玩家自身槽位，两义并存会把自己拖慢。
                    bool ok = row.Effects.Has("spirit_regen") || row.Effects.Has("lifesteal_pct")
                              || (row.Effects.Has("hit_slow_pct") && row.Effects.GetFloat("hit_slow_pct", 0f) > 0f);
                    Assert.True(ok, row.SkillId + " 的 on_hit 效果既不是回魂也不是致残（hit_slow_pct）");
                }
                if (row.Trigger == PassiveTrigger.OnHitTaken)
                {
                    // on_hit_taken：反伤写 damage_pct（引擎按 ReflectPct 解释），抗伤写护盾/抗性
                    bool ok = row.Effects.Has("damage_pct") || row.Effects.Has("shield_hp")
                              || row.Effects.Has("phys_res_pct");
                    Assert.True(ok, row.SkillId + " 的 on_hit_taken 效果没有任何反伤/抗伤落点");
                }
            }

            var expected = new HashSet<PassiveTrigger>
            {
                PassiveTrigger.None, PassiveTrigger.HpBelow, PassiveTrigger.Backstab, PassiveTrigger.OnHit,
                PassiveTrigger.OnHitTaken, PassiveTrigger.OutOfCombat, PassiveTrigger.AllyAura,
                PassiveTrigger.TrueBodyActive
            };
            Assert.True(expected.SetEquals(triggers), "触发器未全覆盖");
            Assert.Equal(5, modes.Count);
            Assert.Contains(PassiveMode.Permanent, modes);
            Assert.Contains(PassiveMode.Conditional, modes);
            Assert.Contains(PassiveMode.Event, modes);
            Assert.Contains(PassiveMode.Aura, modes);
            Assert.Contains(PassiveMode.TrueBodyLink, modes);

            // 7 种「非空」触发器都要有量，不能只有 1 条凑数
            Assert.True(CountOf(rows, PassiveTrigger.HpBelow) >= 3);
            Assert.True(CountOf(rows, PassiveTrigger.Backstab) >= 2);
            Assert.True(CountOf(rows, PassiveTrigger.OnHit) >= 3);
            Assert.True(CountOf(rows, PassiveTrigger.OnHitTaken) >= 3);
            Assert.True(CountOf(rows, PassiveTrigger.OutOfCombat) >= 3);
            Assert.True(CountOf(rows, PassiveTrigger.AllyAura) >= 3);
            Assert.Equal(55, CountOf(rows, PassiveTrigger.TrueBodyActive));
        }

        // ============================================================================================
        // 8. 5 类假标签 6 行彻底收实
        // ============================================================================================

        [Fact]
        public void PassiveCsv_FakeLabelsAreAllRenamedToRealAbilities()
        {
            var byId = IndexById(ParsePassiveRows());

            foreach (var rule in PassiveFakeLabelMap.Rules)
            {
                foreach (string id in rule.SkillIds)
                {
                    var row = byId[id];
                    Assert.NotEqual(rule.FakeLabel, row.NameBase);
                    Assert.False(PassiveFakeLabelMap.IsFakeLabel(row.NameBase), id + " 仍是假标签名：" + row.NameBase);
                    string realName;
                    if (PassiveFakeLabelMap.TryResolveRealName(id, out realName) && id != "B26_P05")
                    {
                        Assert.Equal(realName, row.NameBase);
                    }
                }
            }

            foreach (var pair in FakeLabelRenames)
            {
                Assert.Equal(pair.Value, byId[pair.Key].NameBase);
            }

            // 全表不得再出现 5 类假标签作为技能名
            foreach (var rule in PassiveFakeLabelMap.Rules)
            {
                foreach (var row in byId.Values)
                {
                    Assert.NotEqual(rule.FakeLabel, row.NameBase);
                }
            }

            // 两处「夜视」必须换成不同的风味名
            Assert.NotEqual(byId["B13_P05"].NameBase, byId["B26_P05"].NameBase);

            // 5 类假标签收实后都要有真实生效槽位（不是只改名字）
            var expectedSlots = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "B14_P02", new[] { "move_speed_pct" } },        // 幽魂轻身
                { "B05_P02", new[] { "move_speed_pct", "fall_dmg_reduce_pct" } },  // 龙翼轻身
                { "B13_P05", new[] { "crit_chance_pct" } },        // 夜蝠洞察
                { "B26_P05", new[] { "crit_chance_pct" } },        // 猩红洞察
                { "W15_P01", new[] { "stagger_pct", "damage_pct", "stamina_cost_pct" } },  // 矿脉削韧
                { "B16_P01", new[] { "move_speed_pct", "stamina_cost_pct" } },  // 蛛步敏捷
            };
            foreach (var pair in expectedSlots)
            {
                var row = byId[pair.Key];
                foreach (string key in pair.Value)
                {
                    Assert.True(row.Effects.Has(key), pair.Key + " 收实后缺少建议槽位 " + key + "：" + row.Effects.Describe());
                }
            }

            // 「死亡分裂」重名撞车已消除
            Assert.NotEqual(byId["B15_P02"].NameBase, byId["B20_P02"].NameBase);
            Assert.NotEqual("死亡分裂", byId["B15_P02"].NameBase);
            Assert.NotEqual("死亡分裂", byId["B20_P02"].NameBase);
        }

        // ============================================================================================
        // 9. B18~B28 全面改名：与 B01~B15 的主动 / 被动都不得逐字重名
        // ============================================================================================

        [Fact]
        public void PassiveCsv_LateBeastsAreRenamed_WithoutCloningEarlyBeasts()
        {
            var rows = ParsePassiveRows();
            var late = new List<PassiveSkillRowV2>();
            var earlyPassiveNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (Array.IndexOf(LateBeastIds, row.WuhunId) >= 0) late.Add(row);
                if (Array.IndexOf(EarlyBeastIds, row.WuhunId) >= 0 && !earlyPassiveNames.ContainsKey(row.NameBase))
                {
                    earlyPassiveNames[row.NameBase] = row.SkillId;
                }
            }

            Assert.Equal(99, late.Count);

            var lateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in late)
            {
                Assert.True(lateNames.Add(row.NameBase), "B18~B28 内部重名：" + row.NameBase + "（" + row.SkillId + "）");
                string other;
                Assert.False(earlyPassiveNames.TryGetValue(row.NameBase, out other),
                    row.SkillId + " 的 name_base '" + row.NameBase + "' 与 " + other + " 逐字重复");
            }

            // 连 B01~B15 的主动技名也不许撞（比校验器的被动 vs 被动更严）
            var earlyActiveNames = new HashSet<string>(StringComparer.Ordinal);
            var errors = new List<string>();
            foreach (var row in SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile(ActiveFile)), ActiveFile, errors))
            {
                if (Array.IndexOf(EarlyBeastIds, row.WuhunId) >= 0) earlyActiveNames.Add(row.NameBase);
            }
            Assert.Empty(errors);
            foreach (var row in late)
            {
                Assert.False(earlyActiveNames.Contains(row.NameBase),
                    row.SkillId + " 的 name_base '" + row.NameBase + "' 与 B01~B15 的主动技重名");
            }

            // 真身名也要风味独立（旧表 11 条真身名全部与 B01~B15 逐字相同）
            var lateTrueBody = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in late)
            {
                if (row.Trigger != PassiveTrigger.TrueBodyActive) continue;
                Assert.True(lateTrueBody.Add(row.NameBase), "B18~B28 真身名重名：" + row.NameBase);
                Assert.False(earlyPassiveNames.ContainsKey(row.NameBase), "真身名与 B01~B15 重名：" + row.NameBase);
            }
            Assert.Equal(11, lateTrueBody.Count);
        }

        // ============================================================================================
        // 10. effects：34 个真实生效槽位全覆盖 + 禁止 0 值
        // ============================================================================================

        [Fact]
        public void PassiveCsv_EffectsCoverAllRealSlots_WithoutZeroValues()
        {
            var rows = ParsePassiveRows();
            var covered = new HashSet<PassiveSlot>();

            foreach (var row in rows)
            {
                Assert.False(row.Effects.IsEmpty, row.SkillId + " 的 effects 为空");

                SkillParamMap parsed;
                string error;
                Assert.True(SkillParamRules.TryParseEffects(row.Effects.Describe(), out parsed, out error),
                    row.SkillId + " 的 effects 非法：" + error);

                foreach (string key in row.Effects.Keys)
                {
                    float value;
                    Assert.True(row.Effects.TryGetFloat(key, out value), row.SkillId + " 的 " + key + " 不是数字");
                    Assert.NotEqual(0f, value);

                    PassiveSlot slot;
                    Assert.True(PassiveSlotKeys.TryResolve(key, out slot), row.SkillId + " 的 effects 键不在白名单：" + key);
                    covered.Add(slot);
                }
            }

            Assert.Equal(PassiveSlotKeys.SlotCount, covered.Count);
            var missing = new List<string>();
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                if (!covered.Contains(slot)) missing.Add(PassiveSlotKeys.WireName(slot));
            }
            Assert.True(missing.Count == 0, "未覆盖的生效槽位：" + string.Join(", ", missing));
        }

        // ============================================================================================
        // 11. PassiveEngine 吃真实 504 行：常驻汇总 / 真身增量 / 7 个触发器
        // ============================================================================================

        [Fact]
        public void PassiveCsv_PassiveEngineComputesRealNumbersForAllFiftySixWuhun()
        {
            var byWuhun = new Dictionary<string, List<PassiveSkillEntry>>(StringComparer.Ordinal);
            foreach (var row in ParsePassiveRows())
            {
                List<PassiveSkillEntry> list;
                if (!byWuhun.TryGetValue(row.WuhunId, out list))
                {
                    list = new List<PassiveSkillEntry>();
                    byWuhun[row.WuhunId] = list;
                }
                // 魂环年份 10、单词缀：与 ADR-0007 的基准吸收档一致
                list.Add(new PassiveSkillEntry(row, 10f, 1));
            }
            Assert.Equal(56, byWuhun.Count);

            int trueBodyAuras = 0;
            foreach (var pair in byWuhun)
            {
                var entries = pair.Value;
                var ctx = new PassiveContext { SoulId = pair.Key, HpRatio = 1f };

                var flat = PassiveEngine.Compute(entries, ctx);
                Assert.False(flat.IsEmpty, pair.Key + " 的 9 条被动算不出任何常驻数值");
                for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
                {
                    float v = flat.Get((PassiveSlot)i);
                    Assert.False(float.IsNaN(v), pair.Key + " 的 " + PassiveSlotKeys.WireName((PassiveSlot)i) + " 算出 NaN");
                    Assert.False(float.IsInfinity(v));
                }

                // 真身期：同一批加成翻倍 + 生成领域光环规格（W22 必须没有）
                var trueBodyCtx = new PassiveContext { SoulId = pair.Key, HpRatio = 1f, IsTrueBodyActive = true };
                var linked = PassiveEngine.Compute(entries, trueBodyCtx);
                Assert.True(linked.IsTrueBodyActive);
                trueBodyAuras += linked.TrueBodyAuras.Count;

                if (pair.Key == "W22")
                {
                    Assert.Empty(linked.TrueBodyAuras);
                    var delta = PassiveEngine.EvaluateTrueBodyActive(entries, trueBodyCtx);
                    Assert.False(delta.Triggered, "W22 不应有真身触发包");
                    continue;
                }

                Assert.Single(linked.TrueBodyAuras);
                var aura = linked.TrueBodyAuras[0];
                Assert.True(PassiveScopeTags.IsKnown(aura.ScopeTag), pair.Key + " 真身光环 scope 非法：" + aura.ScopeTag);
                Assert.True(aura.Radius > 0f);
                Assert.Equal(PassiveEngineRules.DefaultAuraRadius, aura.Radius, 3);   // a2：半径恒缺省 12
                Assert.False(aura.Delta.IsEmpty, pair.Key + " 真身光环增量包为空");

                // 真身期自用汇总必须比平时更大（同一批槽位翻倍）
                Assert.True(linked.DamagePct + linked.AttackSpeedPct + linked.CritChancePct + linked.PhysResPct
                            + linked.HpMaxPct + linked.ResAllPct + linked.FireResPct + linked.FrostResPct
                            + linked.PoisonResPct + linked.MoveSpeedPct + linked.ArmorPct + linked.ArmorFlat
                            + linked.HpRegen + linked.StaminaRegen + linked.StaminaCostPct + linked.CarryWeight
                            + linked.LifestealPct + linked.BlockValue + linked.SpiritMax
                            >= flat.DamagePct + flat.AttackSpeedPct + flat.CritChancePct + flat.PhysResPct
                               + flat.HpMaxPct + flat.ResAllPct + flat.FireResPct + flat.FrostResPct
                               + flat.PoisonResPct + flat.MoveSpeedPct + flat.ArmorPct + flat.ArmorFlat
                               + flat.HpRegen + flat.StaminaRegen + flat.StaminaCostPct + flat.CarryWeight
                               + flat.LifestealPct + flat.BlockValue + flat.SpiritMax,
                    pair.Key + " 的真身期汇总没有高于平时常驻");
            }
            Assert.Equal(55, trueBodyAuras);

            // 7 个触发器全部能真的算出非空增益包
            var w01 = byWuhun["W01"];
            var onHit = PassiveEngine.EvaluateOnHit(w01, new PassiveContext { SoulId = "W01" },
                new PassiveEventInput { HasHit = true });
            Assert.True(onHit.Triggered);
            Assert.True(onHit.SpiritRestore > 0f, "W01 剑意回魂的命中回魂未生效");

            var w12 = byWuhun["W12"];
            var onHitTaken = PassiveEngine.EvaluateOnHitTaken(w12, new PassiveContext { SoulId = "W12" },
                new PassiveEventInput { HasIncomingHit = true });
            Assert.True(onHitTaken.Triggered);
            Assert.True(onHitTaken.ReflectPct > 0f, "W12 反伤成长的受击反伤未生效");

            var w02 = byWuhun["W02"];
            var hpBelow = PassiveEngine.EvaluateHpBelow(w02, new PassiveContext { SoulId = "W02", HpRatio = 0.2f });
            Assert.True(hpBelow.Triggered);
            Assert.True(hpBelow.Effects.AttackSpeedPct > 0f);

            var noHpBelow = PassiveEngine.EvaluateHpBelow(w02, new PassiveContext { SoulId = "W02", HpRatio = 1f });
            Assert.False(noHpBelow.Triggered);

            var w06 = byWuhun["W06"];
            var backstab = PassiveEngine.EvaluateBackstab(w06, new PassiveContext { SoulId = "W06" },
                new PassiveEventInput { HasBackstabFlag = true });
            Assert.True(backstab.Triggered);
            Assert.True(backstab.Effects.DamagePct > 0f);

            var b18 = byWuhun["B18"];
            var outOfCombat = PassiveEngine.EvaluateOutOfCombat(b18,
                new PassiveContext { SoulId = "B18", IsOutOfCombat = true });
            Assert.True(outOfCombat.Triggered);
            Assert.True(outOfCombat.Effects.HpRegen > 0f);

            var w11 = byWuhun["W11"];
            var aura11 = PassiveEngine.EvaluateAllyAura(w11,
                new PassiveContext { SoulId = "W11", HasFriendlyAlliesInAura = true });
            Assert.True(aura11.Triggered);
            Assert.Equal(PassiveEngineRules.DefaultAuraRadius, aura11.Radius, 3);
            Assert.True(aura11.Effects.PhysResPct > 0f);

            var b16 = byWuhun["B16"];
            var slow = PassiveEngine.EvaluateOnHit(b16, new PassiveContext { SoulId = "B16" },
                new PassiveEventInput { HasHit = true });
            Assert.True(slow.Triggered);
            // bug 修复方案 A（hit-slow 波）：B16 蛛网减速从「负的 move_speed_pct（玩家自身槽位）」
            // 迁到唯一对敌槽 hit_slow_pct；玩家自身移速不得被这条被动弄成负值。
            Assert.True(slow.Effects.HitSlowPct > 0f, "B16 蛛网减速应当写成正的 hit_slow_pct（作用于目标）");
            Assert.Equal(0f, slow.Effects.MoveSpeedPct, 3);

            // 流派修饰：slash 标签必须真的放大斩击类魂技
            var w01Scope = PassiveEngine.EvaluateScopeModifier(w01, new PassiveContext { SoulId = "W01" }, "", new[] { "slash" });
            Assert.True(w01Scope.DamageMult > 1f, "W01 的 slash 流派修饰没有生效");
            var w01Neutral = PassiveEngine.EvaluateScopeModifier(w01, new PassiveContext { SoulId = "W01" }, "", new[] { "fire" });
            Assert.Equal(1f, w01Neutral.DamageMult, 4);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<string> Diff(HashSet<string> expected, HashSet<string> actual)
        {
            var list = new List<string>();
            foreach (string id in expected) if (!actual.Contains(id)) list.Add("-" + id);
            foreach (string id in actual) if (!expected.Contains(id)) list.Add("+" + id);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static int CountOf(List<PassiveSkillRowV2> rows, PassiveTrigger trigger)
        {
            int n = 0;
            foreach (var row in rows) if (row.Trigger == trigger) n++;
            return n;
        }

        private static List<string> WuhunIds()
        {
            var ids = new List<string>();
            var errors = new List<string>();
            foreach (var row in SkillCsvV2Parser.ParseWuhunCsv(Decode(ReadDataFile(WuhunFile)), WuhunFile, errors))
            {
                ids.Add(row.WuhunId);
            }
            Assert.Empty(errors);
            Assert.Equal(56, ids.Count);
            return ids;
        }

        private static List<PassiveSkillRowV2> ParsePassiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(Decode(ReadDataFile(PassiveFile)), PassiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);
            return rows;
        }

        private static Dictionary<string, PassiveSkillRowV2> IndexById(List<PassiveSkillRowV2> rows)
        {
            var byId = new Dictionary<string, PassiveSkillRowV2>(StringComparer.Ordinal);
            foreach (var row in rows) byId[row.SkillId] = row;
            Assert.Equal(504, byId.Count);
            return byId;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static byte[] Bytes(string text)
        {
            return new UTF8Encoding(false).GetBytes(text);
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
    }
}
