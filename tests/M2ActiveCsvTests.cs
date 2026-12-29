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
    /// 工单 08 真实数据门禁：直接读仓库里的 `data/wuhun.csv`、`data/active_skill_defs.csv`
    /// 与 `data/passive_skill_defs.csv` **字节**，用 <see cref="FourCsvValidator"/> 跑 56 武魂 / 505 主动技 /
    /// 4 档数值 / 外键 / 枚举 / 生命链接冲突 / 防克隆改名。
    ///
    /// 被动表（工单 09）与表现表 + `.wav` 音效库（工单 10）均已落盘：四表联合门禁全程读**真实文件**
    /// 与真实 `data/Sounds/` 目录，不再保留任何 xUnit 夹具兜底。
    /// </summary>
    public sealed class M2ActiveCsvTests
    {
        private const string WuhunFile = "wuhun.csv";
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";
        private const string PresentationFile = "skill_presentation.csv";

        private static readonly string[] ValidSchools = { "强攻", "敏攻", "控制", "防御", "辅助", "治疗" };

        // 20 个手写定制技（旧 SkillCustom.HandleCast 18 分支已随工单 12 删除，语义由四表 + V2 原语引擎接管）
        private static readonly Dictionary<string, string> CustomSkills = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "W01_A01", "剑气斩" }, { "W01_A02", "万剑归宗" }, { "W01_A03", "破甲刺" },
            { "W01_A04", "剑影步" }, { "W01_A05", "剑阵束缚" }, { "W01_A06", "格挡反击" },
            { "W01_A07", "剑意护体" }, { "W01_A08", "剑心通明" }, { "W01_A09", "生命之剑" },
            { "W02_A01", "开山斧" }, { "W02_A02", "旋风斧" }, { "W02_A03", "裂地斩" },
            { "W02_A04", "狂暴冲锋" }, { "W02_A05", "断筋" }, { "W02_A06", "战吼" },
            { "W02_A07", "铁壁" }, { "W02_A08", "嗜血" }, { "W02_A09", "斧刃风暴" },
            { "W03_A01", "震地锤" }, { "W03_A02", "雷霆重击" }
        };

        // 22 条原「召唤 / 分裂」技（`skill_archetypes.csv` archetypeIndex=13 的权威口径）
        private static readonly string[] SummonLegacyIds =
        {
            "W10_A09", "W16_A09", "B01_A02", "B06_A07", "B10_A03", "B14_A08", "B15_A02", "B15_A09",
            "B16_A05", "S01_A04", "S02_A04", "S03_A04", "S04_A04", "S05_A06", "S06_A01", "S06_A05",
            "S07_A08", "B18_A02", "B20_A02", "B20_A09", "B23_A07", "B28_A03"
        };

        private static readonly string[] DeathWardIds = { "B10_A07", "B15_A09", "B20_A09", "B28_A07" };
        private static readonly string[] BoneWallIds = { "B10_A02", "B28_A02" };
        private static readonly string[] TrapIds = { "W07_A07", "B09_A04", "B16_A06", "B22_A04" };

        private static readonly string[] LinkIds =
        {
            "B02_A09", "B12_A09", "B21_A09", "B25_A09", "S02_A09",
            "W11_A09", "W12_A06", "W17_A09", "W18_A08", "W22_A10"
        };

        private static readonly string[] TraversalIds =
        {
            "B05_A03", "B14_A02", "B16_A03", "B16_A09", "S04_A08", "S07_A03", "W02_A04"
        };

        private static readonly string[] WorldHookIds =
        {
            "W15_A01", "W15_A06", "W15_A07",
            "W16_A01", "W16_A02", "W16_A03", "W16_A06", "W16_A07", "W16_A09",
            "W17_A01", "W17_A02", "W17_A06", "W17_A07"
        };

        private static readonly Dictionary<string, string> FoodRecipes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "W22_A01", "blood_sausage" },
            { "W22_A02", "stamina_pastry" },
            { "W22_A03", "spirit_stew" },
            { "W22_A04", "burst_elixir" },
            { "W22_A05", "fury_drink" }
        };

        // ============================================================================================
        // 1. wuhun.csv
        // ============================================================================================

        [Fact]
        public void WuhunCsv_IsPipeSeparatedUtf8NoBomLf_WithFiftySixSouls()
        {
            byte[] bytes = ReadDataFile(WuhunFile);
            AssertCleanUtf8Lf(bytes, WuhunFile, 56);
            Assert.Equal(string.Join("|", SkillCsvV2Parser.WuhunColumns), FirstLine(bytes));

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseWuhunCsv(Decode(bytes), WuhunFile, errors);
            Assert.Empty(errors);
            Assert.Equal(56, rows.Count);
            Assert.Equal(FourCsvValidator.ExpectedWuhunCount, rows.Count);

            var byId = new Dictionary<string, WuhunRowV2>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                Assert.True(byId.TryAdd(row.WuhunId, row), "wuhun_id 重复：" + row.WuhunId);
            }

            Assert.False(byId.ContainsKey("W09"), "W09 已永久退役，不得出现在 wuhun.csv");
            var expected = FourCsvValidator.ExpectedWuhunIds();
            Assert.Equal(56, expected.Count);
            foreach (string id in expected) Assert.True(byId.ContainsKey(id), "缺少武魂 " + id);

            int weapon = 0, beast = 0, boss = 0;
            foreach (var row in rows)
            {
                if (row.Category == "weapon") weapon++;
                else if (row.Category == "beast") beast++;
                else if (row.Category == "boss") boss++;
                else Assert.Fail(row.WuhunId + " 的 wuhun_category 非法：" + row.Category);
            }
            Assert.Equal(20, weapon);
            Assert.Equal(28, beast);
            Assert.Equal(8, boss);

            foreach (string id in new[] { "W19", "W20", "W21" })
            {
                var row = byId[id];
                Assert.True(row.TwoHanded, id + " 必须是双手");
                Assert.Equal(1.35f, row.BasePanelMult, 3);
                Assert.Equal(1.25f, row.GrowthMult, 3);
            }

            var w22 = byId["W22"];
            Assert.Equal("weapon", w22.Category);
            Assert.Equal("灵肴鼎", w22.Name);
            Assert.False(w22.TwoHanded);
            Assert.Equal(1.00f, w22.BasePanelMult, 3);
            Assert.Equal(1.00f, w22.GrowthMult, 3);
        }

        // ============================================================================================
        // 2. active_skill_defs.csv 结构
        // ============================================================================================

        [Fact]
        public void ActiveCsv_IsPipeSeparatedUtf8NoBomLf_WithFullFiftySixByNineCoverage()
        {
            byte[] bytes = ReadDataFile(ActiveFile);
            AssertCleanUtf8Lf(bytes, ActiveFile, 505);
            Assert.Equal(string.Join("|", SkillCsvV2Parser.ActiveColumns), FirstLine(bytes));

            var rows = ParseActiveRows();
            Assert.Equal(505, rows.Count);
            Assert.Equal(FourCsvValidator.ExpectedActiveCount, rows.Count);

            var wuhunIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in SkillCsvV2Parser.ParseWuhunCsv(Decode(ReadDataFile(WuhunFile)), WuhunFile, new List<string>()))
            {
                wuhunIds.Add(row.WuhunId);
            }
            Assert.Equal(56, wuhunIds.Count);

            var skillIds = new HashSet<string>(StringComparer.Ordinal);
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                Assert.True(skillIds.Add(row.SkillId), "skill_id 重复：" + row.SkillId);
                Assert.Equal(row.WuhunId + "_A" + row.Slot.ToString("00", CultureInfo.InvariantCulture), row.SkillId);
                Assert.True(wuhunIds.Contains(row.WuhunId), row.SkillId + " 的 wuhun_id 外键缺失");
                Assert.True(FourCsvValidator.IsValidSlot(row.Slot) || FourCsvValidator.IsW22ExtraSlot(row.WuhunId, row.Slot),
                    row.SkillId + " 的 slot 越界");
                covered.Add(row.WuhunId + "|" + row.Slot.ToString(CultureInfo.InvariantCulture));

                Assert.False(string.IsNullOrWhiteSpace(row.School), row.SkillId + " 的 school 为空");
                Assert.Contains(row.School, ValidSchools);
                Assert.NotEqual("被动触发型主动", row.School);
                Assert.False(string.IsNullOrWhiteSpace(row.NameBase), row.SkillId + " 的 name_base 为空");
                Assert.False(string.IsNullOrWhiteSpace(row.DisplayDesc), row.SkillId + " 的 display_desc 为空");
                Assert.False(string.IsNullOrWhiteSpace(row.TemplateRef), row.SkillId + " 的 template_ref 为空");
                Assert.DoesNotContain("|", row.DisplayDesc);
            }

            // 56 × 9 全覆盖
            foreach (string wid in wuhunIds)
            {
                for (int slot = 1; slot <= 9; slot++)
                {
                    Assert.True(covered.Contains(wid + "|" + slot.ToString(CultureInfo.InvariantCulture)),
                        "缺少 (" + wid + ", " + slot + ") 的主动技");
                }
            }
            Assert.Equal(505, skillIds.Count);

            // 原 66 条空 school + 2 条脏值已全部补齐（全员只剩 6 个合法流派）
            var schoolCount = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                int n;
                schoolCount.TryGetValue(row.School, out n);
                schoolCount[row.School] = n + 1;
            }
            Assert.Equal(6, schoolCount.Count);
            Assert.Equal("防御", ById(rows, "B15_A09").School);
            Assert.Equal("防御", ById(rows, "B20_A09").School);
        }

        [Fact]
        public void ActiveCsv_PassesFourCsvValidatorFullGate()
        {
            byte[] wuhun = ReadDataFile(WuhunFile);
            byte[] active = ReadDataFile(ActiveFile);
            byte[] passive = ReadDataFile(PassiveFile);
            byte[] presentation = ReadDataFile(PresentationFile);

            // 四表全量门禁：`.wav` 存在性直接探真实 `data/Sounds/` 目录（与 GateTool check-data-v2 同一条路径）
            string soundsDir = Path.Combine(RepoRoot(), "data", "Sounds");
            FourCsvValidatorOptions options = FourCsvValidatorOptions.Full(name => File.Exists(Path.Combine(soundsDir, name)));
            options.ExtraPresentationSkillIds = RealPresentationExtraIds.Derive();
            var report = FourCsvValidator.Validate(
                FourCsvSourceData.FromBytes(wuhun, active, passive, presentation),
                options);

            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(56, report.WuhunCount);
            Assert.Equal(505, report.ActiveCount);
            Assert.Equal(504, report.PassiveCount);
            Assert.Equal(1028, report.PresentationCount);
        }

        /// <summary>
        /// 退役批 R4b · **墓碑摘空后的负锁**（原 B5b 墓碑专测翻面）：战斗 4 个 `special_handler` 值硬退役、
        /// 且 `active_skill_defs.csv` 那 22 行已**真改清空**（本批换包边界）之后：
        /// ① CSV 里一个退役值都不许再出现（防「真改」被回滚成旧字节）；② 解析零警告（容忍表已摘空＝0 值）；
        /// ③ 505 行照旧全过；④ 拼写错/退役值现在**都是硬错**（不再有任何容忍）。
        /// </summary>
        [Fact]
        public void ActiveCsv_NoRetiredBattleHandlerValues_NoTombstoneWarnings()
        {
            string rawActive = Decode(ReadDataFile(ActiveFile));
            var errors = new List<string>();
            var warnings = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(rawActive, ActiveFile, errors, warnings);

            Assert.Empty(errors);
            Assert.Empty(warnings);                                  // 墓碑摘空 ⇒ 无任何警告来源
            Assert.Equal(505, rows.Count);
            Assert.Empty(SkillV2Enums.RetiredSpecialHandlerNames);    // 容忍表必须恒为 0 值（R4b）

            // ① CSV 字节面：22 行退役值已真改清空（列级判定，避免误伤 payload/描述里的同名字样）
            string[] lines = rawActive.Replace("\r\n", "\n").Split('\n');
            int retiredCells = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] cells = lines[i].Split('|');
                Assert.Equal(17, cells.Length);
                for (int j = 0; j < SkillLegacyRejectRules.RetiredHandlerValues.Count; j++)
                {
                    if (string.Equals(cells[16].Trim(), SkillLegacyRejectRules.RetiredHandlerValues[j], StringComparison.Ordinal))
                    {
                        retiredCells++;
                    }
                }
            }
            Assert.Equal(0, retiredCells);

            // ② 解析结果里不能再有任何「退役钩子」
            for (int i = 0; i < rows.Count; i++)
            {
                string wire = SkillV2Enums.ToWire(rows[i].SpecialHandler);
                for (int j = 0; j < SkillLegacyRejectRules.RetiredHandlerValues.Count; j++)
                {
                    Assert.False(string.Equals(SkillLegacyRejectRules.RetiredHandlerValues[j], wire, StringComparison.Ordinal),
                        rows[i].SkillId + " 仍解析出退役钩子 " + wire);
                }
            }

            // ③ 拼写错仍然硬错（旧墓碑只吞「历史值」，从来不吞「写错」；现在连历史值也硬错）
            string header = string.Join("|", SkillCsvV2Parser.ActiveColumns);
            var badErrors = new List<string>();
            string badRow = "X|W01|1|强攻|名|述|tpl|10|20|0|1.2|self||instant||damage|orbit_weapon_volley_typo";
            SkillCsvV2Parser.ParseActiveCsv(header + "\n" + badRow + "\n", "bad.csv", badErrors, new List<string>());
            Assert.NotEmpty(badErrors);

            // ④ 历史退役值也硬错（墓碑摘空的直接后果；写回旧字节前必须想清楚进房指纹）
            var retiredErrors = new List<string>();
            string retiredRow = "X|W01|1|强攻|名|述|tpl|10|20|0|1.2|self||instant||damage|ally_damage_share";
            SkillCsvV2Parser.ParseActiveCsv(header + "\n" + retiredRow + "\n", "retired.csv", retiredErrors, new List<string>());
            Assert.NotEmpty(retiredErrors);
        }

        // ============================================================================================
        // 3. 4 档数值 + 原语闭集词表（逐行 Compile）
        // ============================================================================================

        [Fact]
        public void ActiveCsv_EveryRowHitsOneOfFourTiers_AndCompilesWithClosedVocabulary()
        {
            var rows = ParseActiveRows();
            var tierUsed = new Dictionary<int, int>();
            int channelRows = 0;

            foreach (var row in rows)
            {
                string tierError = FourCsvValidator.CheckActiveTier(row);
                Assert.True(tierError == null, row.SkillId + " 未命中 4 档：" + tierError);

                int tier = ResolveTier(row);
                int n;
                tierUsed.TryGetValue(tier, out n);
                tierUsed[tier] = n + 1;
                if (tier == 4) channelRows++;
                if (tier == 4) Assert.Equal(SkillDelivery.ChannelHold, row.Delivery);
                if (row.Delivery != SkillDelivery.ChannelHold) Assert.Equal(0f, row.SpiritDrainPerSec);

                // 闭集词表：stat / resource / type / flag 全部在 SkillV2Enums 的符号表内，
                // 编译失败会直接给出带上下文的错误说明（不做静默兜底）
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), row.SkillId + " 编译失败：" + error);
                Assert.NotNull(plan);
            }

            // 4 档必须真的被用到（两把引导技），1~3 档也都要有量
            Assert.Equal(2, channelRows);
            Assert.Equal(4, tierUsed.Count);
            Assert.True(tierUsed[1] >= 50, "1 档轻技太少：" + tierUsed[1]);
            Assert.True(tierUsed[2] >= 50, "2 档主力太少：" + tierUsed[2]);
            Assert.True(tierUsed[3] >= 50, "3 档大招太少：" + tierUsed[3]);
        }

        [Fact]
        public void ActiveCsv_NumbersAreNoLongerFlat()
        {
            var rows = ParseActiveRows();
            var cds = new HashSet<float>();
            var costs = new HashSet<float>();
            var scales = new HashSet<float>();
            foreach (var row in rows)
            {
                cds.Add(row.Cd);
                costs.Add(row.SpiritCost);
                scales.Add(row.DmgScale);
            }
            // 旧表 cd 494 行 = 15.0、spirit_cost 495 行 = 20.0、dmg_scale 482 行为空 —— 死水必须被打破
            Assert.True(cds.Count >= 10, "cd 取值种类过少：" + cds.Count);
            Assert.True(costs.Count >= 10, "spirit_cost 取值种类过少：" + costs.Count);
            Assert.True(scales.Count >= 8, "dmg_scale 取值种类过少：" + scales.Count);
        }

        // ============================================================================================
        // 4. 特异技精确映射
        // ============================================================================================

        [Fact]
        public void ActiveCsv_CustomTwentySkillsKeepTheirOwnPrimitives()
        {
            var rows = ParseActiveRows();
            var byId = IndexById(rows);

            foreach (var kv in CustomSkills)
            {
                var row = byId[kv.Key];
                Assert.Equal(kv.Value, row.NameBase);
            }

            // 剑气斩：月牙弹道
            var w01a01 = byId["W01_A01"];
            Assert.Equal(SkillDelivery.Projectile, w01a01.Delivery);
            Assert.Equal("crescent", w01a01.DeliveryParams.GetRaw("pattern"));
            Assert.Equal(SkillTargeting.EnemyLine, w01a01.Targeting);

            // 万剑归宗：引导 + 武器齐射钩子
            var w01a02 = byId["W01_A02"];
            Assert.Equal(SkillDelivery.ChannelHold, w01a02.Delivery);
            // 模块组装化批 B5b：`orbit_weapon_volley` 硬退役 ⇒ CSV 原始值经墓碑映射认 none（CSV 字节不变）
            Assert.Equal(SkillSpecialHandler.None, w01a02.SpecialHandler);
            Assert.Equal("0", w01a02.DeliveryParams.GetRaw("lock_move"));
            Assert.Equal("1", w01a02.DeliveryParams.GetRaw("inverse_target_scale"));

            // 破甲刺：易伤
            Assert.True(byId["W01_A03"].HasPayload(SkillPayloadKind.ApplyDebuff));
            Assert.True(byId["W01_A03"].HasPayload(SkillPayloadKind.Damage));

            // 剑影步 / 剑心通明 / 剑意护体 / 生命之剑：纯辅助，dmg_scale=0
            foreach (string id in new[] { "W01_A04", "W01_A07", "W01_A08", "W01_A09" })
            {
                Assert.Equal(0f, byId[id].DmgScale);
                Assert.False(byId[id].HasPayload(SkillPayloadKind.Damage));
            }

            // 剑阵束缚：持续域 + 减速 + 攻速降低
            var w01a05 = byId["W01_A05"];
            Assert.Equal(SkillDelivery.PersistentZone, w01a05.Delivery);
            Assert.True(w01a05.HasPayload(SkillPayloadKind.ApplyDebuff));

            // 格挡反击：反应窗 + 弹反
            var w01a06 = byId["W01_A06"];
            Assert.Equal(SkillDelivery.ReactiveWindow, w01a06.Delivery);
            Assert.Equal(0f, w01a06.DmgScale);

            // 狂暴冲锋：真物理冲刺走安全位移钩子
            var w02a04 = byId["W02_A04"];
            Assert.Equal(SkillDelivery.DashMove, w02a04.Delivery);
            // 模块组装化批 B5b：`special_traversal` 硬退役 ⇒ 墓碑认 none，位移能力全靠 dash_move
            Assert.Equal(SkillSpecialHandler.None, w02a04.SpecialHandler);

            // 斧刃风暴：引导（锁移动）
            var w02a09 = byId["W02_A09"];
            Assert.Equal(SkillDelivery.ChannelHold, w02a09.Delivery);
            Assert.Equal("1", w02a09.DeliveryParams.GetRaw("lock_move"));

            // 开山斧 / 裂地斩 / 震地锤：真实地形破坏
            foreach (string id in new[] { "W02_A01", "W02_A03", "W03_A01" })
            {
                Assert.True(byId[id].HasPayload(SkillPayloadKind.BreakTerrain), id + " 缺 break_terrain");
            }

            // 雷霆重击：闪电 + 眩晕
            Assert.Equal(SkillDamageType.Lightning, DamageTypeOf(byId["W03_A02"]));
        }

        [Fact]
        public void ActiveCsv_DeathWardBoneWallTrapAndTraversalMappings_AreExact()
        {
            var rows = ParseActiveRows();
            var byId = IndexById(rows);

            // 模块组装化批 B5b：死志护印 4 行的 `death_ward_seal` 钩子退役 ⇒ 墓碑认 none；
            // 护印能力现在完全由行内的 apply_buff stat=death_ward 载荷驱动（W06_A09a/W11_A09a 范式）。
            // 退役批 R4b：这 4 行的 `death_ward_seal` 已从 CSV **真改清空** ⇒ 原始 wire 面必须为空
            // （行的能力仍由行内 apply_buff death_ward 载荷承担，逐行断言在下面）。
            Assert.Empty(IdsWithRawHandler("death_ward_seal"));
            foreach (string id in DeathWardIds)
            {
                var row = byId[id];
                Assert.Equal(SkillSpecialHandler.None, row.SpecialHandler);
                Assert.True(row.HasPayload(SkillPayloadKind.Damage), id + " 死志护印应带一圈范围伤害");
                PayloadPlan wardBuff = CompiledPayload(row, SkillPayloadKind.ApplyBuff);
                Assert.NotNull(wardBuff);
                Assert.True(wardBuff.HasBuffStat, id + " 的护印 buff 未被解析");
                Assert.Equal(StatusStat.DeathWard, wardBuff.BuffStat);
            }

            var boneWall = WithHandler(rows, SkillSpecialHandler.SpawnObstacle);
            Assert.Equal(new List<string>(BoneWallIds), boneWall);
            foreach (string id in BoneWallIds)
            {
                Assert.Equal(SkillTargeting.WorldTerrain, byId[id].Targeting);
                Assert.Equal(0f, byId[id].DmgScale);
            }

            // 4 个陷阱：persistent_zone + trigger_on_enter=1
            foreach (string id in TrapIds)
            {
                var row = byId[id];
                Assert.Equal(SkillDelivery.PersistentZone, row.Delivery);
                Assert.Equal("1", row.DeliveryParams.GetRaw("trigger_on_enter"));
                Assert.True(row.DeliveryParams.Has("tick_interval"));
            }

            // 7 条安全位移：dash_move + mode 四选一 + special_traversal
            // （m8-s07-meteor 片 4：S07_A03 已从「陨石天降」回退为「青焰腾跃」⇒ 重新回到 special_traversal；
            //   陨石天降改挂真身槽 3（机制位，不占 CSV 行），普通第 3 魂技恢复为 sky_dive 冲刺）
            // 模块组装化批 B5b：7 条安全位移的 `special_traversal` 钩子退役 ⇒ 墓碑认 none；
            // 位移能力全靠 dash_move 提供（B4 已把 10 种形态搬进共享分派器）。
            // 退役批 R4b：7 行的 `special_traversal` 已从 CSV **真改清空** ⇒ 原始 wire 面必须为空。
            Assert.Empty(IdsWithRawHandler("special_traversal"));
            foreach (string id in TraversalIds)
            {
                var row = byId[id];
                Assert.Equal(SkillSpecialHandler.None, row.SpecialHandler);
                Assert.Equal(SkillDelivery.DashMove, row.Delivery);
                Assert.True(row.DeliveryParams.Has("distance"));
                SpecialTraversalMode mode;
                Assert.True(TraversalRules.TryParseMode(row.DeliveryParams.GetRaw("mode"), out mode),
                    id + " 的 mode 非法：" + row.DeliveryParams.GetRaw("mode"));
            }

            // S07_A03「青焰腾跃」（m8-s07-meteor 片 4 回退）：逐键钉回原值——
            // 片 2 的地图选点三键（enemy_circle_point / map_point=1 / destination_mode）必须彻底消失，
            // 否则普通第 3 魂技会被静默变成传送技（与「陨石天降只进真身」的拍板直接冲突）。
            var s07a03 = byId["S07_A03"];
            Assert.Equal("青焰腾跃", s07a03.NameBase);
            Assert.Equal(SkillDelivery.DashMove, s07a03.Delivery);
            Assert.Equal("sky_dive", s07a03.DeliveryParams.GetRaw(TraversalRules.ModeParamKey));
            Assert.False(s07a03.DeliveryParams.Has(SkillDisplacementRules.DestinationModeKey));
            Assert.Equal(SkillTargeting.Self, s07a03.Targeting);
            Assert.False(s07a03.TargetParams.Has("map_point"));
            // 模块组装化批 B5b：原 `special_traversal` 钩子墓碑成 none（形态键三件套仍在上面逐条钉着）
            Assert.Equal(SkillSpecialHandler.None, s07a03.SpecialHandler);

            // 「飞天 / 穿墙 / 攀爬 / 钻地」这类无实现的假名必须彻底消失
            foreach (var row in rows)
            {
                foreach (string fake in new[] { "飞天", "穿墙", "攀爬", "钻地", "遁地" })
                {
                    Assert.DoesNotContain(fake, row.NameBase);
                    Assert.DoesNotContain(fake, row.DisplayDesc);
                }
            }

            // 13 条世界钩子
            var hooks = WithHandler(rows, SkillSpecialHandler.ValheimWorldHook);
            Assert.Equal(new List<string>(WorldHookIds), hooks);
        }

        [Fact]
        public void ActiveCsv_W15A06_IsHeavyBurdenWith150CarryWeight()
        {
            var rows = ParseActiveRows();
            var byId = IndexById(rows);
            var row = byId["W15_A06"];

            Assert.Equal("负重如山", row.NameBase);
            Assert.DoesNotContain("矿石高亮", row.DisplayDesc);
            Assert.DoesNotContain("矿脉感知", row.DisplayDesc);

            PayloadPlan buff = CompiledPayload(row, SkillPayloadKind.ApplyBuff);
            Assert.NotNull(buff);
            Assert.True(buff.HasBuffStat);
            Assert.Equal(StatusStat.CarryWeight, buff.BuffStat);
            Assert.Equal(150f, buff.Value, 3);
            Assert.Equal(30f, buff.Duration, 3);

            // CD 12.5 / 魂力 24 不变
            Assert.Equal(12.5f, row.Cd, 3);
            Assert.Equal(24f, row.SpiritCost, 3);
        }

        [Fact]
        public void ActiveCsv_TenAllyDamageShareRows_AreParameterConsistent()
        {
            var rows = ParseActiveRows();
            var byId = IndexById(rows);

            // 模块组装化批 B5b：10 条生命链接的 `ally_damage_share` 钩子退役 ⇒ 墓碑认 none；
            // 分摊能力仍由行内 ally_damage_share **载荷**驱动（载荷 kind 未退役，见 SkillPayloadKind）。
            // 退役批 R4b：10 行的 `ally_damage_share` 钩子已从 CSV **真改清空** ⇒ 原始 wire 面必须为空；
            // 逐行的分摊参数断言仍按 LinkIds 常量逐条钉住（下表循环）。
            Assert.Empty(IdsWithRawHandler("ally_damage_share"));

            var ratios = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in LinkIds)
            {
                var row = byId[id];
                Assert.Equal(SkillSpecialHandler.None, row.SpecialHandler);
                Assert.Equal(0f, row.DmgScale);
                Assert.False(row.HasPayload(SkillPayloadKind.Damage), id + " 生命链接不应带直接伤害");
                Assert.Equal(SkillTargeting.AlliesRadius, row.Targeting);

                SkillPayloadSpec share = PayloadOf(row, SkillPayloadKind.AllyDamageShare);
                Assert.NotNull(share);
                string ratio = share.Params.GetRaw("ratio");
                string radius = share.Params.GetRaw("radius");
                ratios.Add(ratio);
                Assert.Equal(radius, row.TargetParams.GetRaw("radius"));
                Assert.Null(SkillV2ConflictRules.CheckAllyDamageShareConflict(
                    row.Payloads, row.TargetParams, row.DeliveryParams, row.SpecialHandler));
            }

            // ratio 必须在 (0,1] 且各武魂有区分度
            Assert.True(ratios.Count >= 3, "生命链接的分摊比例过于单一：" + string.Join(",", ratios));
        }

        [Fact]
        public void ActiveCsv_TwentyTwoLegacySummonSkills_AreResolvedToNonAiPrimitives()
        {
            var rows = ParseActiveRows();
            var byId = IndexById(rows);
            Assert.Equal(22, SummonLegacyIds.Length);

            int phantom = 0, ward = 0, worldHook = 0;
            foreach (string id in SummonLegacyIds)
            {
                var row = byId[id];
                switch (row.SpecialHandler)
                {
                    // 模块组装化批 B5b：原 `death_ward_seal` 分支（2 行死志护印）已随枚举退役墓碑成 none，
                    // 落到下面的 phantom 支路统计（计数期望同步改：ward 0 / worldHook 1 / phantom 21）。
                    case SkillSpecialHandler.ValheimWorldHook:
                        worldHook++;
                        break;
                    case SkillSpecialHandler.None:
                        phantom++;
                        break;
                    default:
                        Assert.Fail(id + " 的原召唤/分裂技不得再接其它钩子：" + row.SpecialHandler);
                        break;
                }

                // 只允许「一次性/持续脉冲」的原语投送，绝不允许生成独立 AI 实体
                Assert.Contains(row.Delivery, new[]
                {
                    SkillDelivery.Instant, SkillDelivery.Projectile,
                    SkillDelivery.ChainJump, SkillDelivery.PersistentZone
                });
                Assert.False(row.DeliveryParams.Has("summon"));
                foreach (var payload in row.Payloads)
                {
                    Assert.Contains(payload.Kind, new[]
                    {
                        SkillPayloadKind.Damage, SkillPayloadKind.Dot,
                        SkillPayloadKind.ApplyBuff, SkillPayloadKind.ApplyDebuff
                    });
                    string flag = payload.Params.GetRaw("flag");
                    if (!string.IsNullOrEmpty(flag))
                    {
                        Assert.DoesNotContain("summon", flag);
                        Assert.DoesNotContain("split", flag);
                    }
                }
                Assert.DoesNotContain("召唤", row.NameBase);
                Assert.DoesNotContain("死亡分裂", row.NameBase);
            }

            // 口径：22 条全部落「非 AI 原语」。B5b 之后原「2 条死志护印」的钩子墓碑成 none，
            // 于是计数变为 phantom 21（19 + 那 2 行）/ worldHook 1 / ward 0（护印能力改由 apply_buff 载荷承载）。
            Assert.Equal(0, ward);
            Assert.Equal(1, worldHook);
            Assert.Equal(21, phantom);
        }

        // ============================================================================================
        // 5. W22 灵肴鼎
        // ============================================================================================

        [Fact]
        public void ActiveCsv_W22TenSlots_HaveFiveConjureFoodAndFiveSupport()
        {
            var rows = ParseActiveRows();
            var w22 = new List<ActiveSkillRowV2>();
            foreach (var row in rows) if (row.WuhunId == "W22") w22.Add(row);
            Assert.Equal(10, w22.Count);

            var conjure = WithHandler(rows, SkillSpecialHandler.ConjureFood);
            Assert.Equal(new List<string> { "W22_A01", "W22_A02", "W22_A03", "W22_A04", "W22_A05" }, conjure);

            foreach (var kv in FoodRecipes)
            {
                ActiveSkillRowV2 row = ById(rows, kv.Key);
                Assert.Equal(SkillSpecialHandler.ConjureFood, row.SpecialHandler);
                Assert.Equal(0f, row.DmgScale);
                Assert.True(row.Cd >= 22f && row.Cd <= 28f, kv.Key + " 的 cd 应落在 22~28 秒：" + row.Cd);
                Assert.True(row.SpiritCost >= 35f && row.SpiritCost <= 42f, kv.Key + " 的耗魂应落在 35~42：" + row.SpiritCost);

                SkillPayloadSpec flag = PayloadOf(row, SkillPayloadKind.SetCooldownOrFlag);
                Assert.NotNull(flag);
                Assert.Equal(kv.Value, flag.Params.GetRaw("flag"));

                // 钩子侧契约：必须能被 SoulFoodRules.TryParseConjureFoodSpec 解析成配方规格
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), kv.Key + " 编译失败：" + error);
                SoulFoodRecipeSpec spec;
                Assert.True(SoulFoodRules.TryParseConjureFoodSpec(plan, out spec),
                    kv.Key + " 未被 SoulFoodRules.TryParseConjureFoodSpec 接受");
                Assert.Equal(kv.Value, spec.RecipeId);
                Assert.Equal(kv.Key, spec.SkillId);
                Assert.True(spec.CooldownSeconds >= SoulFoodRules.ConjureCooldownMin
                            && spec.CooldownSeconds <= SoulFoodRules.ConjureCooldownMax,
                    kv.Key + " 的制造冷却越界：" + spec.CooldownSeconds);
            }

            // A06~A10：团队回复 / 净化 / 护盾 / 自保击退 / 生命链接
            Assert.True(ById(rows, "W22_A06").HasPayload(SkillPayloadKind.HealResource));
            Assert.True(ById(rows, "W22_A07").HasPayload(SkillPayloadKind.Cleanse));
            Assert.Equal(0f, ById(rows, "W22_A08").DmgScale);
            Assert.True(ById(rows, "W22_A08").HasPayload(SkillPayloadKind.ApplyBuff));
            Assert.Equal(0f, ById(rows, "W22_A06").DmgScale);
            Assert.Equal(0f, ById(rows, "W22_A07").DmgScale);

            var a09 = ById(rows, "W22_A09");
            Assert.True(a09.DmgScale > 0f);
            Assert.True(a09.HasPayload(SkillPayloadKind.Damage));
            Assert.True(a09.HasPayload(SkillPayloadKind.ApplyDebuff));

            // A10：生命链接（复制 W17_A09 口径，纯分摊无直接伤害）
            var a10 = ById(rows, "W22_A10");
            Assert.Equal(0f, a10.DmgScale);
            Assert.True(a10.HasPayload(SkillPayloadKind.AllyDamageShare));
        }

        // ============================================================================================
        // 6. B18~B28 重命名
        // ============================================================================================

        [Fact]
        public void ActiveCsv_LateBeastNinetyNineRows_AreRenamedAwayFromEarlyBeasts()
        {
            var rows = ParseActiveRows();
            var earlyNames = new Dictionary<string, string>(StringComparer.Ordinal);
            var lateRows = new List<ActiveSkillRowV2>();

            foreach (var row in rows)
            {
                if (!row.WuhunId.StartsWith("B", StringComparison.Ordinal)) continue;
                int n;
                if (!int.TryParse(row.WuhunId.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                if (n >= 1 && n <= 15) earlyNames[row.NameBase] = row.SkillId;
                else if (n >= 18 && n <= 28) lateRows.Add(row);
            }

            Assert.Equal(11 * 9, lateRows.Count);
            foreach (var row in lateRows)
            {
                Assert.False(earlyNames.ContainsKey(row.NameBase),
                    row.SkillId + " 的 name_base '" + row.NameBase + "' 与 " + (earlyNames.ContainsKey(row.NameBase) ? earlyNames[row.NameBase] : "?") + " 逐字重复");
            }

            // 每个后期兽魂的 9 条主动技必须互不同名（内部也不能克隆自己）
            var byWuhun = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var row in lateRows)
            {
                HashSet<string> set;
                if (!byWuhun.TryGetValue(row.WuhunId, out set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    byWuhun[row.WuhunId] = set;
                }
                Assert.True(set.Add(row.NameBase), row.SkillId + " 与同武魂其它技能同名：" + row.NameBase);
            }
            Assert.Equal(11, byWuhun.Count);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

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

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile(ActiveFile)), ActiveFile, errors);
            Assert.Empty(errors);
            Assert.Equal(505, rows.Count);
            return rows;
        }

        private static Dictionary<string, ActiveSkillRowV2> IndexById(List<ActiveSkillRowV2> rows)
        {
            var byId = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            foreach (var row in rows) byId[row.SkillId] = row;
            return byId;
        }

        private static ActiveSkillRowV2 ById(List<ActiveSkillRowV2> rows, string skillId)
        {
            foreach (var row in rows) if (row.SkillId == skillId) return row;
            Assert.Fail("找不到主动技：" + skillId);
            return null;
        }

        /// <summary>
        /// 模块组装化批 B5b：按 CSV **原始 wire 值**筛行。
        /// 解析后的 <see cref="ActiveSkillRowV2.SpecialHandler"/> 已统一把战斗 4 个退役值墓碑成 none，
        /// 所以「哪些行原本挂哪个退役钩子」只能回头看原始字节——这本身就是墓碑映射不丢信息的证据。
        /// </summary>
        private static List<string> IdsWithRawHandler(string wire)
        {
            var ids = new List<string>();
            string text = Decode(ReadDataFile(ActiveFile));
            string[] lines = text.Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0 || line[0] == '#') continue;
                string[] cells = line.Split(SkillCsvV2Parser.Separator);
                if (cells.Length <= 16) continue;
                if (string.Equals(cells[16].Trim(), wire, StringComparison.Ordinal)) ids.Add(cells[0].Trim());
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        private static List<string> WithHandler(List<ActiveSkillRowV2> rows, SkillSpecialHandler handler)
        {
            var ids = new List<string>();
            foreach (var row in rows) if (row.SpecialHandler == handler) ids.Add(row.SkillId);
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        private static SkillPayloadSpec PayloadOf(ActiveSkillRowV2 row, SkillPayloadKind kind)
        {
            foreach (var payload in row.Payloads) if (payload.Kind == kind) return payload;
            return null;
        }

        private static SkillDamageType DamageTypeOf(ActiveSkillRowV2 row)
        {
            PayloadPlan damage = CompiledPayload(row, SkillPayloadKind.Damage);
            Assert.NotNull(damage);
            Assert.True(damage.HasDamageType, row.SkillId + " 的伤害类型未被解析");
            return damage.DamageType;
        }

        /// <summary>把真实行编译成原语计划并取指定负载（符号键 stat/resource/type/flag 在这里才落成闭集枚举）。</summary>
        private static PayloadPlan CompiledPayload(ActiveSkillRowV2 row, SkillPayloadKind kind)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), row.SkillId + " 编译失败：" + error);
            foreach (var payload in plan.Payloads) if (payload.Kind == kind) return payload;
            return null;
        }

        /// <summary>按 4 档窗口反查该行落在第几档（窗口互不重叠）。</summary>
        private static int ResolveTier(ActiveSkillRowV2 row)
        {
            bool hasDamage = row.HasPayload(SkillPayloadKind.Damage) || row.HasPayload(SkillPayloadKind.Dot);
            for (int i = 0; i < FourCsvValidator.ActiveTierWindows.Count; i++)
            {
                var w = FourCsvValidator.ActiveTierWindows[i];
                bool channel = row.Delivery == SkillDelivery.ChannelHold;
                if (w.ChannelHoldOnly != channel) continue;
                if (row.Cd < w.CdMin - FourCsvValidator.FloatTolerance || row.Cd > w.CdMax + FourCsvValidator.FloatTolerance) continue;
                if (row.SpiritCost < w.SpiritMin - FourCsvValidator.FloatTolerance || row.SpiritCost > w.SpiritMax + FourCsvValidator.FloatTolerance) continue;
                if (w.ChannelHoldOnly)
                {
                    if (row.SpiritDrainPerSec < w.DrainMin - FourCsvValidator.FloatTolerance
                        || row.SpiritDrainPerSec > w.DrainMax + FourCsvValidator.FloatTolerance) continue;
                }
                else if (row.SpiritDrainPerSec != 0f)
                {
                    continue;
                }
                if (hasDamage
                    && (row.DmgScale < w.DmgMin - FourCsvValidator.FloatTolerance
                        || row.DmgScale > w.DmgMax + FourCsvValidator.FloatTolerance)) continue;
                return w.Tier;
            }
            return -1;
        }
    }
}
