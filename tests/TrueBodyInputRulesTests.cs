using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-03 切片 S1：真身（兽/Boss）输入映射真源表（TrueBodyInputRules）纯 Core 锁。
    // 权威 = m5-03-recon.md §D + m5-proposal-tables.md §P3-final/§P4 + 监工拍板 11 条。
    // 映射 id 必须存在于 active 表（505 = FourCsvValidator.ExpectedActiveCount），动作中文名须与 CSV name_base 一致。
    // **兽段例外（兽落库前置片）**：兽技唯一授来源已迁到内置库，映射 id 是 `Bxx_Ayya`（带 a 后缀）；
    // active 表里只有同词干的旧行 `Bxx_Ayy`（运行时退役），故兽段按**词干**核对存在性与名称，
    // Boss 段与 W10_A03 借用仍按原 id 核对。见 BuildMaps_BeastSkillIds_AllCarryLibrarySuffix。
    public sealed class TrueBodyInputRulesTests
    {
        // 30 兽 = §P1-final 去黑名单 22 兽 + 8 Boss
        private static readonly string[] AllSouls =
        {
            "B01", "B02", "B03", "B04", "B05", "B06", "B07", "B08", "B10", "B11",
            "B14", "B15", "B16", "B17", "B18", "B19", "B20", "B23", "B25", "B26",
            "B27", "B28",
            "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08"
        };

        // 降级近似位（recon §D 显式「近似」）：槽位 + 左/右键
        private static readonly (string soul, int slot)[] ApproxSlots =
        {
            ("B03", 2), ("B16", 2), ("B18", 3), ("B25", 2), ("S06", 1)
        };
        private static readonly string[] ApproxRight = { "B06", "B19" };
        private static readonly string[] ApproxLeft = { "B26" };

        // ---------- 完整性：30 兽齐全、无多无少 ----------

        [Fact]
        public void MappedSouls_ExactlyThirtyNoExtraNoMissing()
        {
            var mapped = TrueBodyInputRules.MappedSouls;
            Assert.Equal(30, mapped.Count);

            var set = new HashSet<string>(mapped, StringComparer.Ordinal);
            Assert.Equal(30, set.Count);
            foreach (var soul in AllSouls)
            {
                Assert.True(set.Contains(soul), "缺失映射：" + soul);
                Assert.NotNull(TrueBodyInputRules.MappingFor(soul));
            }
        }

        // ---------- 左/右必须指向不同行 ----------

        [Fact]
        public void LeftAndRight_DifferentRows_ForAllThirty()
        {
            foreach (var soul in AllSouls)
            {
                var left = TrueBodyInputRules.LeftSkill(soul);
                var right = TrueBodyInputRules.RightSkill(soul);
                Assert.NotNull(left);
                Assert.NotNull(right);
                Assert.False(left.Value.IsGap, soul + " 左键不得为缺口");
                Assert.False(right.Value.IsGap && !right.Value.IsMechanic, soul + " 右键不得为缺口");
                // 左键恒 CSV；右键若同为 CSV 才需与左键不同行（S02 右键为机制位，无 SkillId）。
                if (!string.IsNullOrEmpty(right.Value.SkillId))
                {
                    Assert.NotEqual(left.Value.SkillId, right.Value.SkillId);
                }
            }
        }

        // ---------- 映射 id 必须存在于 active 表 + 动作名与 CSV name_base 一致 ----------

        [Fact]
        public void EveryMappedSkillId_ExistsInActiveCatalog_AndNameMatches()
        {
            var nameById = ActiveNameIndex();

            foreach (var soul in AllSouls)
            {
                var map = TrueBodyInputRules.MappingFor(soul);
                AssertBindingInCatalog(map.Left, soul, "左", nameById);
                AssertBindingInCatalog(map.Right, soul, "右", nameById);
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                {
                    var b = map.Slot(slot);
                    if (b == null) continue;
                    AssertBindingInCatalog(b.Value, soul, "槽" + slot, nameById);
                }
            }
        }

        // ---------- WingedSouls 精确 6 只（尘 2026-12-02 拍板 4→7；2026-12-03 移除 S07 → 6） ----------

        [Fact]
        public void WingedSouls_ExactlySixWingedSouls()
        {
            var winged = new HashSet<string>(TrueBodyInputRules.WingedSouls, StringComparer.Ordinal);
            Assert.Equal(6, winged.Count);
            Assert.Contains("B05", winged);
            Assert.Contains("B13", winged); // 夜蝠：在随机池黑名单，仅老存档可见，集合本身含它（有意）
            Assert.Contains("B16", winged); // 邪蛛探索者：原版会飞特例（PhantomRules 仍 Quadruped）
            Assert.Contains("B20", winged); // 壁虱后：有翼部件 + 原版会飞
            Assert.Contains("B26", winged);
            Assert.Contains("S04", winged);
            Assert.DoesNotContain("S07", winged); // 青焰龙王：Fader 只有一侧翅膀，尘 2026-12-03 拍板移除

            Assert.True(TrueBodyInputRules.IsWinged("B05"));
            Assert.True(TrueBodyInputRules.IsWinged("B13"));
            Assert.True(TrueBodyInputRules.IsWinged("B16"));
            Assert.True(TrueBodyInputRules.IsWinged("B20"));
            Assert.False(TrueBodyInputRules.IsWinged("S07")); // Fader 只有一侧翅膀，尘拍板不可飞
            Assert.False(TrueBodyInputRules.IsWinged("B01"));
            Assert.False(TrueBodyInputRules.IsWinged("S06")); // 蜂后：虽有双巨翼，拍板不加入
            Assert.False(TrueBodyInputRules.IsWinged("B12")); // 血蚊：虽有双翅，拍板不加入
            Assert.False(TrueBodyInputRules.IsWinged(null));
        }

        // ---------- 缺口位 null ----------

        [Theory]
        [InlineData("B02", 2)]
        [InlineData("B02", 3)]
        [InlineData("B04", 2)]
        [InlineData("B05", 1)]
        [InlineData("B15", 2)]
        [InlineData("B20", 1)]
        [InlineData("B27", 1)]
        [InlineData("S02", 1)]
        [InlineData("S03", 1)]
        [InlineData("S04", 1)]
        [InlineData("S04", 3)]
        [InlineData("S05", 2)]
        [InlineData("S06", 2)]
        [InlineData("S07", 1)]
        [InlineData("S08", 1)]
        [InlineData("S08", 2)]
        public void SlotSkill_GapReturnsNull(string soulId, int slot)
        {
            Assert.Null(TrueBodyInputRules.SlotSkill(soulId, slot));
        }

        [Fact]
        public void SlotSkill_SlotsFourThroughSixAlwaysEmpty()
        {
            foreach (var soul in AllSouls)
            {
                Assert.Null(TrueBodyInputRules.SlotSkill(soul, 4));
                Assert.Null(TrueBodyInputRules.SlotSkill(soul, 5));
                Assert.Null(TrueBodyInputRules.SlotSkill(soul, 6));
            }
        }

        [Fact]
        public void SlotSkill_UnmappedOrOutOfRangeReturnsNull()
        {
            Assert.Null(TrueBodyInputRules.SlotSkill("W01", 1));
            Assert.Null(TrueBodyInputRules.SlotSkill("B09", 1)); // 黑名单兽，无映射
            Assert.Null(TrueBodyInputRules.SlotSkill("B01", 0));
            Assert.Null(TrueBodyInputRules.SlotSkill("B01", 7));
            Assert.Null(TrueBodyInputRules.SlotSkill(null, 1));
        }

        // ---------- CD 常量 / 滑翔常量（拍板 2/6） ----------

        [Fact]
        public void CdAndGlideConstants_AsSpecified()
        {
            Assert.Equal(0.9f, TrueBodyInputRules.ActionCdLeftSeconds, 3);
            Assert.Equal(3.0f, TrueBodyInputRules.ActionCdHeavySeconds, 3);
            Assert.True(TrueBodyInputRules.MonsterSpiritFree);
            Assert.Equal(2.2f, TrueBodyInputRules.GlideFallSpeedMps, 3);
            Assert.Equal(8f, TrueBodyInputRules.GlideMaxHoriz, 3);
        }

        // ---------- 降级近似标记（recon §D 显式「近似」） ----------

        [Theory]
        [InlineData("B03", 2)]
        [InlineData("B16", 2)]
        [InlineData("B18", 3)]
        [InlineData("B25", 2)]
        public void SlotSkill_ApproximateFlagSet(string soulId, int slot)
        {
            var b = TrueBodyInputRules.SlotSkill(soulId, slot);
            Assert.NotNull(b);
            Assert.True(b.Value.IsApproximate, soulId + " 槽" + slot + " 应为近似");
        }

        [Fact]
        public void LeftRight_ApproximateFlagSet()
        {
            foreach (var soul in ApproxLeft)
                Assert.True(TrueBodyInputRules.LeftSkill(soul).Value.IsApproximate, soul + " 左键应为近似");
            foreach (var soul in ApproxRight)
                Assert.True(TrueBodyInputRules.RightSkill(soul).Value.IsApproximate, soul + " 右键应为近似");
        }

        [Fact]
        public void DirectHit_NotApproximate()
        {
            Assert.False(TrueBodyInputRules.LeftSkill("B01").Value.IsApproximate);
            Assert.False(TrueBodyInputRules.RightSkill("B01").Value.IsApproximate);
            Assert.False(TrueBodyInputRules.SlotSkill("B01", 1).Value.IsApproximate);
        }

        // ---------- §P3-final 逐行对表抽查（skill_id + 动作中文名） ----------

        [Theory]
        [InlineData("B01", "B01_A01a", "撕咬")]
        [InlineData("B01", "B01_A04a", "旋风爪")]
        [InlineData("B01", "B01_A06a", "嚎叫")]
        [InlineData("B08", "B08_A01a", "投石")]
        [InlineData("B08", "B08_A02a", "巨魔重击")]
        [InlineData("B14", "B14_A08a", "怨灵穿魂")]
        [InlineData("B18", "B18_A04a", "霜狼旋爪")]
        [InlineData("B26", "B26_A06a", "燃翼横扫")]
        [InlineData("S01", "S01_A02a", "雷角冲撞")]   // S 系落库波：#1 empower 避开，改绑 #2
        [InlineData("S07", "S07_A08a", "青焰吐息")]   // S 系落库波：#1 empower 避开，改绑 #8
        [InlineData("S08", "S08_A02a", "锁链砸击")]   // S 系落库波：加 a 后缀
        public void SpotCheck_SkillIdAndName(string soulId, string skillId, string actionName)
        {
            // 遍历左/右/槽 1-6，确认该 (skillId, name) 绑定存在
            var map = TrueBodyInputRules.MappingFor(soulId);
            Assert.NotNull(map);

            var bindings = new List<TrueBodyInputBinding> { map.Left, map.Right };
            for (int s = 1; s <= TrueBodyInputRules.MonsterSlotCount; s++)
            {
                var b = map.Slot(s);
                if (b != null) bindings.Add(b.Value);
            }

            bool found = false;
            foreach (var b in bindings)
            {
                if (b.SkillId == skillId && b.ActionName == actionName) { found = true; break; }
            }
            Assert.True(found, soulId + " 应含映射 " + skillId + "(" + actionName + ")");
        }

        [Fact]
        public void SpotCheck_LeftRightAgainstP3Final()
        {
            // 左/右键按 §D 提案抽样
            // 兽段 id = 内置库 id（`Bxx_Ayya`，兽落库前置片）；左右对应的**行**不变，只是同一行的 id 换了携带者。
            Assert.Equal("B01_A01a", TrueBodyInputRules.LeftSkill("B01").Value.SkillId);
            Assert.Equal("B01_A04a", TrueBodyInputRules.RightSkill("B01").Value.SkillId);
            Assert.Equal("B08_A02a", TrueBodyInputRules.LeftSkill("B08").Value.SkillId);
            Assert.Equal("B08_A01a", TrueBodyInputRules.RightSkill("B08").Value.SkillId);
            // S 系落库波：左键 = #2、右键（双横扫）借用行 = #8（避开 #1 empower，且不得与左键同行）。
            Assert.Equal("S08_A02a", TrueBodyInputRules.LeftSkill("S08").Value.SkillId);
            Assert.Equal("S08_A08a", TrueBodyInputRules.RightSkill("S08").Value.SkillId);
        }

        // ---------- M5-04 S4b：右键机制 + 改地形 Obstacle 槽绑定 ----------

        [Fact]
        public void S02_RightButton_IsObstacleMechanic()
        {
            var right = TrueBodyInputRules.RightSkill("S02");
            Assert.NotNull(right);
            Assert.True(right.Value.IsMechanic, "S02 右键应为机制位（根须地刺 Obstacle）");
            Assert.Equal("S02_obstacle", right.Value.MechanicKey);
            Assert.Null(right.Value.SkillId); // Obstacle 无 CSV 借用
            Assert.False(right.Value.IsApproximate);
        }

        [Theory]
        [InlineData("S04", 3, "S04_obstacle")]
        [InlineData("S05", 2, "S05_obstacle")]
        [InlineData("S07", 1, "S07_obstacle")]
        public void ObstacleSlot_MechanicKeyBound(string soulId, int slot, string key)
        {
            Assert.Equal(key, TrueBodyInputRules.SlotMechanicKey(soulId, slot));
            var binding = TrueBodyInputRules.SlotBinding(soulId, slot);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, soulId + " 槽" + slot + " 应为机制位");
            Assert.Null(binding.Value.SkillId); // Obstacle 无 CSV 借用
            Assert.Null(TrueBodyInputRules.SlotSkill(soulId, slot)); // 机制位从旧 SlotSkill 视角隐藏
        }

        [Fact]
        public void S07_Slot3_IsMeteorDescentMechanic_NotGap()
        {
            // m8-s07-meteor 片 4：陨石天降**只进真身**（普通第 3 魂技已回退成「青焰腾跃」）。
            // 槽 3 原本是空位（Gap）⇒ 填机制位，不挤占任何 CSV 行；槽 2 龙尾扫留在原位。
            var binding = TrueBodyInputRules.SlotBinding("S07", 3);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S07 槽3 应为机制位（陨石天降）");
            Assert.False(binding.Value.IsGap, "槽3 不得再是空位（旧 Gap）");
            Assert.Equal("S07_meteor", binding.Value.MechanicKey);
            Assert.Equal("陨石天降", binding.Value.ActionName);
            // 落地 AoE 载体（借 S07_A02 龙威的 enemy_circle_point 计划；真身怪物技不落 CSV）
            Assert.Equal("S07_A08a", binding.Value.SkillId);   // S 系落库波：#8 龙王焰息（唯一 fire damage 行）
            Assert.False(binding.Value.IsApproximate);
            // 机制位对旧 SlotSkill 视角仍返回 null（03 契约不破）
            Assert.Null(TrueBodyInputRules.SlotSkill("S07", 3));
            // 槽 2 的龙尾扫不被挤走
            Assert.Equal("S07_A09a", TrueBodyInputRules.SlotBinding("S07", 2).Value.SkillId);
            // 其它兽的槽 3 不受影响（无陨石机制外溢）
            Assert.Null(TrueBodyInputRules.SlotMechanicKey("B01", 3));
        }

        // ============================================================================================
        // 兽落库前置片：兽段 SkillId 一律 = 内置库 id（`Bxx_Ayya`）
        // ============================================================================================

        [Fact]
        public void BuildMaps_BeastSkillIds_AllCarryLibrarySuffix()
        {
            var nameById = ActiveNameIndex();
            int checkedBindings = 0;

            var souls = new List<string>(TrueBodyInputRules.MappedSouls);
            souls.Sort(StringComparer.Ordinal);
            foreach (string soul in souls)
            {
                if (!soul.StartsWith("B", StringComparison.Ordinal)) continue;
                var map = TrueBodyInputRules.MappingFor(soul);
                Assert.NotNull(map);

                var all = new List<TrueBodyInputBinding> { map.Left, map.Right };
                for (int i = 0; i < map.Slots.Length; i++) all.Add(map.Slots[i]);

                foreach (var b in all)
                {
                    if (string.IsNullOrEmpty(b.SkillId)) continue; // 缺口位 / 不借计划的机制位
                    string id = b.SkillId;
                    // ① 形状：`武魂_A两位槽位a`，且武魂前缀与本图一致（抄错行 = 借到别的兽的技能）。
                    Assert.Matches("^" + soul + "_A[0-9][0-9]a$", id);
                    // ② 目标存在：词干（去掉 a）= active 表里那一行，名称口径同源（防凭空造 id）。
                    string stem = id.Substring(0, id.Length - 1);
                    Assert.True(nameById.ContainsKey(stem), soul + " 映射 id 的词干不在 active 表：" + stem);
                    // ③ 不被归一化：带后缀的 id 不能是基线形态，否则 SkillIdFormat.Normalize 会把它改回
                    //    `Bxx_Ayy` 从而与已退役的旧行撞名（兽落库 D5 裁决：自定义/内置库 id 必须带后缀）。
                    Assert.Equal(id, SkillIdFormat.Normalize(id));
                    checkedBindings++;
                }
            }

            // 88 条 B() 绑定（原 89 = 88 B() + 1 条机制借用 B04 槽2 角挑借 B04_A01a；
            // P8 甲（B8）废兽机制位后该机制位改 Gap ⇒ 89→88）：数字变化必须回来解释。
            Assert.Equal(88, checkedBindings);
        }

        [Fact]
        public void BuildMaps_BeastGapAndMechanicShape_Unchanged()
        {
            // id 对齐只许换 id，不许顺手改缺口/机制结构：逐只缺口数快照（22 只合计 22 个缺口；
            // P8 甲（B8）废 4 条兽机制位：B04/B15/B20/B27 各 +1 缺口，18→22）。
            var expectedGaps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "B01", 0 }, { "B02", 2 }, { "B03", 1 }, { "B04", 2 }, { "B05", 1 }, { "B06", 1 },
                { "B07", 1 }, { "B08", 0 }, { "B10", 1 }, { "B11", 1 }, { "B14", 0 }, { "B15", 2 },
                { "B16", 0 }, { "B17", 1 }, { "B18", 0 }, { "B19", 1 }, { "B20", 2 }, { "B23", 1 },
                { "B25", 1 }, { "B26", 1 }, { "B27", 2 }, { "B28", 1 },
            };
            // 机制位快照：P8 甲（B8）后兽段机制位恰 0 个（原 4 条 B04_launch/B15_split/B20_tick/B27_root 全废）。

            int gaps = 0;
            foreach (var kv in expectedGaps)
            {
                var map = TrueBodyInputRules.MappingFor(kv.Key);
                Assert.NotNull(map);
                int actual = 0;
                // 缺口 = 「无 SkillId」且「无机制键」（兽段现零机制位，兽段全部缺口都是真缺口）。
                if (map.Left.IsGap && !map.Left.IsMechanic) actual++;
                if (map.Right.IsGap && !map.Right.IsMechanic) actual++;
                // 只数槽 1–3（兽段的动作床）：槽 4–6 是 Put 缺省缺口，另按「兽段不开槽」单独断言。
                for (int i = 0; i < 3; i++)
                {
                    Assert.False(map.Slots[i].IsMechanic, kv.Key + " 槽" + (i + 1) + " 不得再是机制位（P8 甲）");
                    if (map.Slots[i].IsGap && !map.Slots[i].IsMechanic) actual++;
                }
                for (int i = 3; i < map.Slots.Length; i++)
                {
                    Assert.True(map.Slots[i].IsGap, kv.Key + " 槽" + (i + 1) + " 应为缺口（兽段不开槽 4–6）");
                }
                Assert.Equal(kv.Value, actual);
                gaps += actual;
            }
            Assert.Equal(22, gaps);

            int mechanics = 0;
            foreach (string soul in expectedGaps.Keys)
            {
                var map = TrueBodyInputRules.MappingFor(soul);
                for (int slot = 1; slot <= map.Slots.Length; slot++)
                {
                    var b = map.Slots[slot - 1];
                    if (!b.IsMechanic) continue;
                    mechanics++;
                    Assert.Fail(soul + " 槽" + slot + " 仍有兽机制位（P8 甲已全废）：" + b.MechanicKey);
                }
            }
            Assert.Equal(0, mechanics);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static void AssertBindingInCatalog(TrueBodyInputBinding b, string soul, string kind,
            Dictionary<string, string> nameById)
        {
            if (b.IsGap) return;
            // **借用 id 的存在性是所有绑定位都要过的**（含机制位：S08 右键双横扫/S06 穿刺/酸液这类
            // 「机制位 + 借用行」如果 id 写错，机制会在运行时才报「借用计划未解析」）。
            // 三审 G2：早先把整个断言在 `if (b.IsMechanic) return;` 处跳过，等于把机制位的借用 id 漏检，
            // 现收窄为**只跳过名字比较**（动作名是机制自己的名字，如「双横扫」对 CSV「巨人践踏」）。
            string lookupId = CatalogLookupId(b.SkillId);
            Assert.True(nameById.ContainsKey(lookupId),
                soul + " " + kind + " 映射 id 不存在于 active 表：" + b.SkillId);
            if (b.IsMechanic) return;
            // m16：真身动作名允许与 CSV 常态魂技名不同（S08 左键真身叫「锁链砸击」、CSV 行仍叫「冰拳」），
            // 覆写值单源在 Core（禁在测试里手写第二份中文名）。
            // S 系落库波：四个「避开 empower 而改绑」的位走`TrueBodyInputRules.SBossReassignedActionName`
            // （同一份可机读改绑登记表，先查 S08 专属表再查 S 系改绑表）。
            string overrideName = FrozenKingSkillRules.TrueBodyActionOverride(soul, b.SkillId)
                ?? TrueBodyInputRules.SBossReassignedActionName(soul, b.SkillId);
            Assert.Equal(overrideName ?? nameById[lookupId], b.ActionName, ignoreCase: false, ignoreLineEndingDifferences: false, ignoreWhiteSpaceDifferences: false);
        }

        /// <summary>读真实 active_skill_defs.csv → SkillCatalog → skill_id → name_base 索引。</summary>
        private static Dictionary<string, string> ActiveNameIndex()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile("active_skill_defs.csv")),
                "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(FourCsvValidator.ExpectedActiveCount, rows.Count);

            var catalog = SkillCatalog.CreateFromV2Rows(rows, Array.Empty<PassiveSkillRowV2>(), null);

            var index = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var def in catalog.Definitions)
            {
                index[def.SkillId] = def.Name ?? "";
            }
            Assert.Equal(FourCsvValidator.ExpectedActiveCount, index.Count);
            return index;
        }

        /// <summary>
        /// 映射 id = 内置库 id（带 a 后缀），active 表里只有同词干的旧行。
        /// <b>B 段（<c>Bxx_Ayya</c>）与 S 段（<c>Sxx_A0ya</c>）同口径去后缀</b>：两段都是「落库前置/落库波」把同一技能
        /// 以 <c>+a</c> 形态写进内置库、旧 CSV 行整批退役（`SkillBaselineRetirementRules.RetiredWuhunIds`），
        /// 存在性/名称按**词干**核对（词干行就是该技能的数据来源，名称口径同源）。
        /// <c>W10_A03</c> 借用（无 a，豁免行原样留池）原样返回，不做任何改写。
        /// </summary>
        private static string CatalogLookupId(string skillId)
        {
            if (skillId != null && skillId.Length == 8
                && (skillId[0] == 'B' || skillId[0] == 'S')
                && char.IsDigit(skillId[1]) && char.IsDigit(skillId[2])
                && skillId[3] == '_' && skillId[4] == 'A'
                && char.IsDigit(skillId[5]) && char.IsDigit(skillId[6])
                && skillId[7] == 'a')
            {
                return skillId.Substring(0, 7);
            }
            return skillId;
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

        private static string Decode(byte[] bytes)
        {
            return new UTF8Encoding(false).GetString(bytes);
        }
    }
}
