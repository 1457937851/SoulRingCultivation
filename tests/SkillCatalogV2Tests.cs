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
    /// 工单 11 切片 A：M2 四表 → <see cref="SkillCatalog"/> 的适配与旧存档解析兜底。
    ///
    /// 两条主线：
    /// 1. <see cref="SkillCatalog.CreateFromV2Rows"/> 把「主动表 + 被动表 + 表现表」正确归一成活目录
    ///    （类型、槽位、流派、名称、描述、动作编排、冷却/耗魂/倍率一个都不能填错）；
    /// 2. <see cref="SkillCatalog.Resolve"/> 在旧存档面前不挑食——旧口径 <c>W01_active_1</c>、
    ///    工单 09 改名后的旧名字（<c>B18~B28</c> 与 5 类假标签）、乃至完全没有 <c>SkillId</c> 的记录，
    ///    都必须还能落回**专属技能**，不允许掉进 Fallback（面板会变成冷却 15 / 耗魂 20 / 描述为空）。
    /// </summary>
    public sealed class SkillCatalogV2Tests
    {
        private const string WuhunFile = "wuhun.csv";
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";
        private const string PresentationFile = "skill_presentation.csv";

        // ---------------- 适配：四表 → 活目录 ----------------

        [Fact]
        public void CreateFromV2Rows_FillsEveryCatalogFieldFromTheRightTable()
        {
            var active = new ActiveSkillRowV2
            {
                SkillId = "W01_A01",
                WuhunId = "W01",
                Slot = 1,
                School = "强攻",
                NameBase = "剑气斩",
                DisplayDesc = "横挥长剑甩出一道月牙剑气。",
                Cd = 15f,
                SpiritCost = 20f,
                SpiritDrainPerSec = 0f,
                DmgScale = 2.3f,
                Payloads = new List<SkillPayloadSpec>
                {
                    Payload(SkillPayloadKind.Damage, "damage:scale=1,type=slash")
                }
            };
            var passive = new PassiveSkillRowV2
            {
                SkillId = "W01_P01",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "剑术精通",
                DisplayDesc = "斩击伤害成长。"
            };
            var presentation = new List<SkillPresentationRowV2>
            {
                new SkillPresentationRowV2
                {
                    SkillId = "W01_A01",
                    AnimSpec = "swing_longsword1",
                    EffectText = "扇形中伤",
                    VfxPreset = "slash"
                },
                new SkillPresentationRowV2
                {
                    SkillId = "W01_P01",
                    AnimSpec = "none",
                    EffectText = "斩击伤害 +6%",
                    VfxPreset = "support"
                }
            };

            var catalog = SkillCatalog.CreateFromV2Rows(
                new[] { active }, new[] { passive }, presentation);

            Assert.Equal(1, catalog.WuhunCount);

            var activeResolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01", SkillId = "W01_A01", Type = "active", Slot = 1, Order = 1
            });
            Assert.False(activeResolved.IsFallback);
            Assert.Equal("W01_A01", activeResolved.SkillId);
            Assert.Equal("剑气斩", activeResolved.Name);
            Assert.Equal("强攻", activeResolved.School);
            Assert.Equal("横挥长剑甩出一道月牙剑气。", activeResolved.DisplayDesc);
            Assert.Equal("扇形中伤", activeResolved.EffectText);
            Assert.Equal("swing_longsword1", activeResolved.AnimSpec);
            Assert.Equal(15f, activeResolved.Cd, 3);
            Assert.Equal(20f, activeResolved.Spirit, 3);
            Assert.Equal(2.3f, activeResolved.DmgScale, 3);

            var passiveResolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01", SkillId = "W01_P01", Type = "passive", Slot = 1, Order = 1
            });
            Assert.False(passiveResolved.IsFallback);
            Assert.Equal("W01_P01", passiveResolved.SkillId);
            Assert.Equal("剑术精通", passiveResolved.Name);
            Assert.Equal("active", activeResolved.Type);
            Assert.Equal("passive", passiveResolved.Type);
            Assert.Equal("斩击伤害成长。", passiveResolved.DisplayDesc);
            Assert.Equal("斩击伤害 +6%", passiveResolved.EffectText);
            Assert.Equal("none", passiveResolved.AnimSpec);

            // 被动没有冷却/耗魂/倍率三列：一律 0，绝不沿用主动的默认值
            Assert.Equal(0f, passiveResolved.Cd, 3);
            Assert.Equal(0f, passiveResolved.Spirit, 3);
            Assert.Equal(0f, passiveResolved.DmgScale, 3);
        }

        [Fact]
        public void CreateFromV2Rows_SameSlotDifferentType_StaysDistinct()
        {
            var active = new ActiveSkillRowV2
            {
                SkillId = "W07_A01", WuhunId = "W07", Slot = 1, School = "强攻", NameBase = "穿云箭",
                Cd = 10f, SpiritCost = 12f, DmgScale = 1.8f
            };
            var passive = new PassiveSkillRowV2
            {
                SkillId = "W07_P01", WuhunId = "W07", Slot = 1, NameBase = "弓术精通"
            };

            var catalog = SkillCatalog.CreateFromV2Rows(new[] { active }, new[] { passive });

            var a = catalog.Resolve(new SkillRefRecord { WuhunId = "W07", SkillId = "W07_A01", Type = "active", Slot = 1 });
            var p = catalog.Resolve(new SkillRefRecord { WuhunId = "W07", SkillId = "W07_P01", Type = "passive", Slot = 1 });

            Assert.Equal("穿云箭", a.Name);
            Assert.Equal("弓术精通", p.Name);
            Assert.False(a.IsFallback);
            Assert.False(p.IsFallback);
        }

        [Fact]
        public void CreateFromV2Rows_RealFourTables_ResolvesAllOneThousandAndNineSkills()
        {
            var catalog = LoadRealCatalog();
            Assert.Equal(56, catalog.WuhunCount);

            var actives = ParseActives();
            var passives = ParsePassives();
            Assert.Equal(505, actives.Count);
            Assert.Equal(504, passives.Count);

            int checkedCount = 0;
            foreach (var row in actives)
            {
                var resolved = catalog.Resolve(new SkillRefRecord
                {
                    WuhunId = row.WuhunId,
                    SkillId = row.SkillId,
                    Name = row.NameBase,
                    Type = "active",
                    Slot = row.Slot,
                    Order = row.Slot
                });
                Assert.False(resolved.IsFallback, row.SkillId + " 掉进了 Fallback");
                Assert.Equal(row.SkillId, resolved.SkillId);
                Assert.Equal(row.NameBase, resolved.Name);
                Assert.Equal(row.School, resolved.School);
                Assert.Equal(row.Cd, resolved.Cd, 3);
                Assert.Equal(row.SpiritCost, resolved.Spirit, 3);
                Assert.Equal(row.DmgScale, resolved.DmgScale, 3);
                Assert.Equal(row.DisplayDesc, resolved.DisplayDesc);
                checkedCount++;
            }

            foreach (var row in passives)
            {
                var resolved = catalog.Resolve(new SkillRefRecord
                {
                    WuhunId = row.WuhunId,
                    SkillId = row.SkillId,
                    Name = row.NameBase,
                    Type = "passive",
                    Slot = row.Slot,
                    Order = row.Slot
                });
                Assert.False(resolved.IsFallback, row.SkillId + " 掉进了 Fallback");
                Assert.Equal(row.SkillId, resolved.SkillId);
                Assert.Equal(row.NameBase, resolved.Name);
                checkedCount++;
            }

            Assert.Equal(1009, checkedCount);
        }

        // ---------------- 解析兜底：旧 id / 旧名 / 缺 id ----------------

        [Fact]
        public void Resolve_LegacyIdForm_MatchesCanonicalDefinition()
        {
            var catalog = LoadRealCatalog();

            var resolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_active_1",
                Name = "剑气斩",
                Type = "active",
                Slot = 1,
                Order = 1
            });

            Assert.False(resolved.IsFallback);
            Assert.Equal("W01_A01", resolved.SkillId);
            Assert.Equal("剑气斩", resolved.Name);
            Assert.Equal(2.3f, resolved.DmgScale, 3);
        }

        [Fact]
        public void Resolve_CanonicalRefAgainstLegacyKeyedCatalog_AlsoMatches()
        {
            // 反向：表内还是旧口径（宿主切表过渡期可能出现），存档已经写成新口径
            var catalog = new SkillCatalog(new[]
            {
                new SkillDefData
                {
                    WuhunId = "W01", SkillId = "W01_active_1", Type = "active", CsvSlot = 1,
                    Name = "剑气斩", School = "强攻", EffectId = "damage", EffectText = "扇形中伤",
                    DmgScale = 2.1f, Cd = 12f, Spirit = 18f
                }
            });

            var resolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01", SkillId = "W01_A01", Type = "active", Slot = 1, Order = 1
            });

            Assert.False(resolved.IsFallback);
            Assert.Equal("剑气斩", resolved.Name);
            Assert.Equal(2.1f, resolved.DmgScale, 3);
        }

        [Fact]
        public void Resolve_RenamedB18ToB28Skills_StillFindTheirOwnSlot()
        {
            var catalog = LoadRealCatalog();

            // 工单 09 把 B18~B28 整套改名：存档里存的是旧名，SkillId 也可能是旧口径
            var cases = new[]
            {
                new { Wuhun = "B18", Old = "撕咬", Slot = 1, ExpectedId = "B18_A01", ExpectedName = "霜牙撕咬" },
                new { Wuhun = "B19", Old = "冲锋", Slot = 1, ExpectedId = "B19_A01", ExpectedName = "灰烬冲锋" },
                new { Wuhun = "B20", Old = "毒液喷", Slot = 1, ExpectedId = "B20_A01", ExpectedName = "酸液喷涌" },
                new { Wuhun = "B21", Old = "吸血", Slot = 1, ExpectedId = "B21_A01", ExpectedName = "寄生吸髓" },
                new { Wuhun = "B18", Old = "真身狼王", Slot = 9, ExpectedId = "B18_P09", ExpectedName = "真身霜狼" },
                new { Wuhun = "B19", Old = "击退强化", Slot = 6, ExpectedId = "B19_P06", ExpectedName = "獠突冲撞" }
            };

            foreach (var c in cases)
            {
                bool passive = c.ExpectedId.Contains("_P");
                var resolved = catalog.Resolve(new SkillRefRecord
                {
                    WuhunId = c.Wuhun,
                    SkillId = c.Wuhun + (passive ? "_passive_" : "_active_") + c.Slot,
                    Name = c.Old,
                    Type = passive ? "passive" : "active",
                    Slot = c.Slot,
                    Order = c.Slot,
                    RingYear = 800,
                    Prefix = "霜·"
                });

                Assert.False(resolved.IsFallback, c.Wuhun + " 旧名「" + c.Old + "」掉进了 Fallback");
                Assert.Equal(c.ExpectedId, resolved.SkillId);
                Assert.Equal(c.ExpectedName, resolved.Name);
                Assert.Equal("霜·" + c.ExpectedName, resolved.DisplayName);
            }
        }

        [Fact]
        public void Resolve_FiveFakeLabelPassives_RenamedInTicket09_StillResolve()
        {
            var catalog = LoadRealCatalog();

            // 工单 09 的 5 类「玄学假标签」→ 6 行真实被动
            var cases = new[]
            {
                new { Wuhun = "B14", Old = "短暂穿墙", Slot = 2, ExpectedId = "B14_P02", ExpectedName = "幽魂轻身" },
                new { Wuhun = "B05", Old = "短距滑翔", Slot = 2, ExpectedId = "B05_P02", ExpectedName = "龙翼轻身" },
                new { Wuhun = "B13", Old = "夜视", Slot = 5, ExpectedId = "B13_P05", ExpectedName = "夜蝠洞察" },
                new { Wuhun = "B26", Old = "夜视", Slot = 5, ExpectedId = "B26_P05", ExpectedName = "猩红洞察" },
                new { Wuhun = "W15", Old = "寻矿", Slot = 1, ExpectedId = "W15_P01", ExpectedName = "矿脉削韧" },
                new { Wuhun = "B16", Old = "攀爬", Slot = 1, ExpectedId = "B16_P01", ExpectedName = "蛛步敏捷" }
            };

            foreach (var c in cases)
            {
                var resolved = catalog.Resolve(new SkillRefRecord
                {
                    WuhunId = c.Wuhun,
                    SkillId = c.Wuhun + "_passive_" + c.Slot,
                    Name = c.Old,
                    Type = "passive",
                    Slot = c.Slot,
                    Order = c.Slot
                });

                Assert.False(resolved.IsFallback, c.Wuhun + " 旧名「" + c.Old + "」掉进了 Fallback");
                Assert.Equal(c.ExpectedId, resolved.SkillId);
                Assert.Equal(c.ExpectedName, resolved.Name);
            }
        }

        [Fact]
        public void Resolve_WithoutAnySkillId_UsesWuhunTypeSlot()
        {
            var catalog = LoadRealCatalog();

            var resolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W03",
                SkillId = "",
                Name = "多年前的旧名字",
                Type = "active",
                Slot = 2,
                Order = 2
            });

            Assert.False(resolved.IsFallback);
            Assert.Equal("W03_A02", resolved.SkillId);
            Assert.Equal("雷霆重击", resolved.Name);
        }

        [Fact]
        public void Resolve_UnknownWuhun_StillReturnsSafeFallback()
        {
            var catalog = LoadRealCatalog();

            var resolved = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W99",
                SkillId = "W99_A01",
                Name = "不存在的魂技",
                Type = "active",
                Slot = 3,
                Order = 4,
                RingYear = 5000,
                Prefix = "雷电·"
            });

            Assert.True(resolved.IsFallback);
            Assert.Equal(SkillCatalog.FallbackCd, resolved.Cd, 3);
            Assert.Equal(SkillCatalog.FallbackSpirit, resolved.Spirit, 3);
            Assert.Equal(3, resolved.Slot);
            Assert.Equal(4, resolved.Order);
            Assert.Equal("雷电·不存在的魂技", resolved.DisplayName);
        }

        // ---------------- 辅助 ----------------

        private static SkillPayloadSpec Payload(SkillPayloadKind kind, string raw)
        {
            var parts = raw.Split(':');
            var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parts.Length > 1)
            {
                foreach (string pair in parts[1].Split(','))
                {
                    int eq = pair.IndexOf('=');
                    if (eq > 0) pairs[pair.Substring(0, eq)] = pair.Substring(eq + 1);
                }
            }
            return new SkillPayloadSpec(kind, SkillParamMap.FromDictionary(pairs, raw), raw);
        }

        private static SkillCatalog LoadRealCatalog()
        {
            return SkillCatalog.CreateFromV2Rows(ParseActives(), ParsePassives(), ParsePresentations());
        }

        private static List<ActiveSkillRowV2> ParseActives()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<PassiveSkillRowV2> ParsePassives()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(ReadDataText(PassiveFile), PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<SkillPresentationRowV2> ParsePresentations()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePresentationCsv(ReadDataText(PresentationFile), PresentationFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
