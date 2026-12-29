using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-04 切片 S4+S4b：Boss 机制槽 → MechanicKey 映射接入纯 Core 锁。
    // 锁：19 个 Boss 机制槽（S01槽1 / S02槽1+槽3 / S03槽1+槽2 / S04槽1+槽3+槽4 / S05槽1+槽2+槽3 /
    // S06槽2+槽3+槽4+槽5 / S07槽1+槽3 / S08槽1+槽2）
    //     ＋ S03 右键机制位（m14 毒云载体直放，右键不是槽位，见 S03_Right_MechanicLabel_IsVanillaAoeCloud）
    // 挂正确 MechanicKey（S4b 补齐改地形 Obstacle 槽位；M9 Boss 追平波 P0-1 补 S05槽3（m11 起改「火焰光束」原版载体直放）；P0 片 3 补 S02槽3 根刺投射；
    // m8-s07-meteor 片 4 补 S07槽3 陨石天降；m14 S05 追平波 槽1 由 CSV 行 S05_A06 改「火焰新星」原版 Aoe 载体直放）；
    // Volley 槽借用的 CSV 计划 id 存在于 active 表；Summon 槽无借用（SkillId 空）；普通兽映射不受影响；
    // 旧 SlotSkill 视角对机制位仍返回 null（03 契约不破）。
    // Dispatch 分流（CastMonsterSkill → BossMechanicRuntime.DispatchByKey）依赖 Unity 运行时，留端内验证。
    public sealed class TrueBodyInputMechanicTests
    {
        // (soul, slot, 期望 MechanicKey, 期望借用 skillId 或 null)
        private static readonly (string soul, int slot, string key, string borrow)[] MechanicSlots =
        {
            ("S01", 1, "S01_volley", "S01_A08a"),
            ("S02", 1, "S02_summon", null),
            ("S02", 3, "S02_volley", "S06_A02a"),
            ("S03", 1, "S03_summon", null),
            ("S03", 2, "S03_mixsummon", null),          // m14：骷髅骨潮 → 骷髅混合召（真单位）
            ("S04", 1, "S04_volley", "W10_A03"),
            ("S04", 3, "S04_obstacle", null),
            ("S04", 4, BossRoarRules.DragonRoarKey, null), // m14 S04 片 1：咆哮槽（原版 dragon_taunt，无伤害无借用）
            ("S05", 1, "S05_nova", "S05_A08a"), // m14 S05 片 1：火焰新星（原版 aoe_nova 载体，S 系落库波改借 #8 亚格焰息）
            ("S05", 2, "S05_obstacle", null),
            ("S05", 3, "S05_volley", "S05_A08a"),
            ("S06", 2, "S06_summon", null),
            // m14-s06-queen：蜂后原版 7 招对齐，槽 3/4/5 补三招（闪烁零载荷不借计划；穿刺/酸液借纯穿刺行）
            ("S06", 3, "S06_teleport", null),
            ("S06", 4, "S06_pierce", "S06_A02a"),
            ("S06", 5, "S06_volley", "S06_A02a"),
            ("S07", 1, "S07_obstacle", null),
            ("S07", 3, "S07_meteor", "S07_A08a"), // 片 4：陨石天降（落地 AoE 借龙威载体）
            // m16 S08（FrozenKing_p3 满配 8 招）：槽 1~6 全机制位（左键走 CSV 计划不在本表；右键双横扫也是机制位）
            ("S08", 1, FrozenKingSkillRules.WhirlMechanicKey, FrozenKingSkillRules.WhirlBorrowSkillId),
            ("S08", 2, FrozenKingSkillRules.SpikeRainMechanicKey, FrozenKingSkillRules.SpikeBorrowSkillId),
            ("S08", 3, FrozenKingSkillRules.SummonTendrilMechanicKey, null),
            ("S08", 4, FrozenKingSkillRules.PunchMechanicKey, FrozenKingSkillRules.PunchBorrowSkillId),
            ("S08", 5, FrozenKingSkillRules.FlurryMechanicKey, FrozenKingSkillRules.FlurryBorrowSkillId),
            ("S08", 6, FrozenKingSkillRules.RushMechanicKey, FrozenKingSkillRules.RushBorrowSkillId),
        };

        // ---------- 机制槽 MechanicKey + 借用 + 旧 SlotSkill null 统一锁 ----------
        [Theory]
        [MemberData(nameof(MechanicSlotData))]
        public void BossMechanicSlot_BindingIsCorrect(string soul, int slot, string key, string borrow)
        {
            Assert.Equal(key, TrueBodyInputRules.SlotMechanicKey(soul, slot));

            var binding = TrueBodyInputRules.SlotBinding(soul, slot);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, soul + " 槽" + slot + " 应为机制位");
            Assert.Equal(key, binding.Value.MechanicKey);
            Assert.Equal(borrow, binding.Value.SkillId);

            // 旧 SlotSkill 视角对机制位仍返回 null（03 契约不破）
            Assert.Null(TrueBodyInputRules.SlotSkill(soul, slot));
        }

        // ---------- Volley 槽借用计划 id 存在于 active 表 ----------

        [Fact]
        public void VolleyMechanicSlots_BorrowedSkillId_ExistsInPlanSource()
        {
            // 【S 系落库波 2026-12-07】借行真值源 = CSV ∪ 内置库：S 系旧 CSV 行已退役，借行已改指内置库 `Sxx_A0ya`；
            // `W10_A03` 借用仍走 CSV（豁免行留池）。两边都没有 ⇒ 运行时「伤害载体未解析」。
            var ids = ActiveSkillIds();
            foreach (var (soul, slot, key, borrow) in MechanicSlots)
            {
                if (borrow == null) continue;
                Assert.True(ids.Contains(borrow) || BorrowedRowProbe.IsLibraryId(borrow),
                    soul + " 槽" + slot + " 借用计划 id 既不在 active 表也不在内置库：" + borrow);
            }
        }

        // ---------- 绑定 MechanicKey 必须存在于 BossMechanicRules 真源 ----------

        [Fact]
        public void BoundMechanicKey_ExistsInBossMechanicRules()
        {
            foreach (var (soul, slot, key, borrow) in MechanicSlots)
            {
                bool found = false;
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(soul))
                {
                    if (spec.Key == key) { found = true; break; }
                }
                Assert.True(found, soul + " 槽" + slot + " 的机制键 " + key + " 不在 BossMechanicRules 真源");
            }
        }

        // ---------- m16 S08：旧「冰吐息借 S04_A04 锥形载体」已随对象换成 FrozenKing_p3 整体退役 ----------

        [Fact]
        public void S08_EightMoves_LeftIsCsvRightIsSweepMechanic()
        {
            // 左键 = CSV 计划（`S08_A02` 冰拳 damage 块，1 跳）——不是机制位、也不是降级近似
            var left = TrueBodyInputRules.LeftSkill("S08");
            Assert.NotNull(left);
            Assert.False(left.Value.IsMechanic, "左键锁链砸击走 CSV 计划，不占机制位");
            Assert.False(left.Value.IsApproximate);
            Assert.Equal(FrozenKingSkillRules.ChainSlamSkillId, left.Value.SkillId);
            Assert.Equal(FrozenKingSkillRules.ChainSlamActionName, left.Value.ActionName);

            // 右键 = 机制位双横扫（PierceArea 档表达 2 跳，CD 3s）
            var right = TrueBodyInputRules.RightSkill("S08");
            Assert.NotNull(right);
            Assert.True(right.Value.IsMechanic, "右键双横扫为机制位（PierceArea 2 跳）");
            Assert.Equal(FrozenKingSkillRules.SweepMechanicKey, right.Value.MechanicKey);
            Assert.Equal(FrozenKingSkillRules.SweepBorrowSkillId, right.Value.SkillId);
        }

        // ---------- S03 右键机制名（m14 原版载体直放：毒雾 → bonemass_aoe） ----------

        [Fact]
        public void S03_Right_MechanicLabel_IsVanillaAoeCloud()
        {
            // 右键不是「槽 1-6」而是独立键位，只能从 RightSkill 看
            var binding = TrueBodyInputRules.RightSkill("S03");
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S03 右键应为机制位（原版 bonemass_aoe 直放）");
            Assert.Equal("S03_aoe", binding.Value.MechanicKey);
            Assert.Equal("毒雾", binding.Value.ActionName);
            Assert.Equal("S03_A08a", binding.Value.SkillId);   // 借用行只消费 damage 块（poison；nuevo库 #8 邪骨蚀息）
            Assert.Null(TrueBodyInputRules.SlotMechanicKey("S03", 4));
        }

        // ---------- S05 槽1 机制名（m14 追平波：文案「火灵熔爆」→「火焰新星」，原版 Aoe 载体直放） ----------

        [Fact]
        public void S05_Slot1_MechanicLabel_IsVanillaNova()
        {
            var binding = TrueBodyInputRules.SlotBinding("S05", 1);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S05 槽1 应为机制位（原版火焰新星）");
            Assert.Equal("火焰新星", binding.Value.ActionName);
            // S 系落库波：借行改指新库 #8 亚格焰息（唯一 fire damage 行；旧 S05_A06 在新库是纯 buff）
            Assert.Equal("S05_A08a", binding.Value.SkillId);
            Assert.False(binding.Value.IsApproximate, "原版 aoe_nova 载体是精确对齐，不是降级近似");
            // 旧 SlotSkill 视角对机制位仍返回 null（03 契约不破）
            Assert.Null(TrueBodyInputRules.SlotSkill("S05", 1));
            // 左/右键两张行不被拱走（S 系落库波：右键已从 #7 empower 改绑 #8）
            Assert.Equal("S05_A02a", TrueBodyInputRules.LeftSkill("S05").Value.SkillId);
            Assert.Equal("S05_A08a", TrueBodyInputRules.RightSkill("S05").Value.SkillId);
        }

        // ---------- S05 槽3 机制名（m11 原版载体直放试点：文案「火球连」→「火焰光束」） ----------

        [Fact]
        public void S05_Slot3_MechanicLabel_IsVanillaBeam()
        {
            var binding = TrueBodyInputRules.SlotBinding("S05", 3);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S05 槽3 应为机制位");
            // 2026-12 m11：槽3 换原版 projectile_beam 载体直放（20 连发、伤害总量等值拆分），机制名随演出改名
            Assert.Equal("火焰光束", binding.Value.ActionName);
            Assert.Equal("S05_A08a", binding.Value.SkillId);   // S 系落库波：新库 #8 亚格焰息（唯一 fire damage 行）
        }

        // ---------- 普通兽映射不动 ----------

        [Theory]
        [InlineData("B01", 1)]
        [InlineData("B01", 2)]
        [InlineData("B02", 2)]
        [InlineData("B04", 1)]
        [InlineData("B15", 1)]
        [InlineData("B20", 2)]
        [InlineData("B27", 2)]
        [InlineData("B04", 2)]  // P8 甲（B8）：原角挑机制位已废 ⇒ Gap（也不是机制位）
        [InlineData("B15", 2)]
        [InlineData("B20", 1)]
        [InlineData("B27", 1)]
        public void NormalBeastSlots_AreNotMechanics(string soul, int slot)
        {
            Assert.Null(TrueBodyInputRules.SlotMechanicKey(soul, slot));
            var binding = TrueBodyInputRules.SlotBinding(soul, slot);
            if (binding != null) Assert.False(binding.Value.IsMechanic, soul + " 槽" + slot + " 不应为机制位");
        }

        // ---------- P8 甲（B8）：兽机制位全废（4→0）——原 B04 槽2 角挑 / B15 槽2 分裂 / B20 槽1 投虱 / B27 槽1 树根 ----------

        private static readonly (string soul, int slot, string key)[] RemovedBeastMechanicSlots =
        {
            ("B04", 2, "B04_launch"),
            ("B15", 2, "B15_split"),
            ("B20", 1, "B20_tick"),
            ("B27", 1, "B27_root"),
        };

        [Theory]
        [MemberData(nameof(RemovedBeastMechanicSlotData))]
        public void BeastMechanicSlot_Removed_IsNowGap(string soul, int slot, string key)
        {
            Assert.Null(TrueBodyInputRules.SlotMechanicKey(soul, slot));

            var binding = TrueBodyInputRules.SlotBinding(soul, slot);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsGap, soul + " 槽" + slot + " 应已改回 Gap（P8 甲废兽机制位）");
            Assert.False(binding.Value.IsMechanic, soul + " 槽" + slot + " 不应再是机制位");
            Assert.Null(binding.Value.SkillId);
            Assert.NotEqual(key, binding.Value.MechanicKey);
            Assert.Null(TrueBodyInputRules.SlotSkill(soul, slot));

            // 机制键真源也整表删除：该兽不再有任何机制，且旧键不再登记
            Assert.Empty(BossMechanicRules.MechanicFor(soul));
            Assert.False(BossMechanicRules.HasMonopoly(soul));
        }

        // ============================================================================================
        // m14-s06-queen：蜂后槽 3/4/5 的“开槽”事实锁
        // ============================================================================================

        [Fact]
        public void S06_SlotsThreeToFive_AreOpened_AndSixStaysGap()
        {
            // 槽 3 以前是缺口位（Gap），本波开槽；槽 4/5 全仓首次启用（Put6 重载）。
            // 锁这个事实的意义：若有人把某一行改回 Gap，玩家看到的是“按了没反应”，而三招的运行时依旧存在
            // （写了没人消费）。
            foreach (int slot in new[] { 3, 4, 5 })
            {
                var b = TrueBodyInputRules.SlotBinding("S06", slot);
                Assert.NotNull(b);
                Assert.True(b.Value.IsMechanic, "S06 槽" + slot + " 应为机制位");
                Assert.False(string.IsNullOrEmpty(b.Value.ActionName), "S06 槽" + slot + " 必须有中文动作名（HUD 显示）");
            }

            // 槽 4/5 借了 CSV 伤害计划 ⇒ 不是缺口位；槽 3 闪烁是纯位移（无 CSV） ⇒ IsGap 为真但 IsMechanic 也为真，
            // 调度判据是「IsGap && !IsMechanic」（CastMonsterSkill）⇒ 闪烁能正常释放。
            Assert.False(TrueBodyInputRules.SlotBinding("S06", 4).Value.IsGap);
            Assert.False(TrueBodyInputRules.SlotBinding("S06", 5).Value.IsGap);

            var six = TrueBodyInputRules.SlotBinding("S06", 6);
            Assert.NotNull(six);
            Assert.True(six.Value.IsGap, "S06 槽6 仍留缺口（原版 7 招里已无未映射项）");
            Assert.False(six.Value.IsMechanic, "S06 槽6 不得是机制位");

            // 闪烁是纯位移：不得借计划（借了 = 多一份用不上的伤害计划，还会误导“闪烁会打伤害”）
            var blink = TrueBodyInputRules.SlotBinding("S06", 3);
            Assert.Null(blink.Value.SkillId);
        }

        [Fact]
        public void OtherSouls_SlotsFourToSix_AllStayGap()
        {
            // Put6 的缺省 null ⇒ 其余 28 只的槽 4-6 仍是缺口位（与旧 Put 逐字节等价，零回归）
            // m16 起 S08 也用满槽 4-6（冰霜之王满配 8 招），故豁免 S06 + S08 两只。
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (string.Equals(soul, "S06", StringComparison.Ordinal)) continue;
                if (string.Equals(soul, "S08", StringComparison.Ordinal)) continue;
                for (int slot = 4; slot <= 6; slot++)
                {
                    var b = TrueBodyInputRules.SlotBinding(soul, slot);
                    Assert.NotNull(b);
                    Assert.True(b.Value.IsGap, soul + " 槽" + slot + " 应仍为缺口位");
                }
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        public static IEnumerable<object[]> MechanicSlotData()
        {
            foreach (var (soul, slot, key, borrow) in MechanicSlots)
            {
                yield return new object[] { soul, slot, key, borrow };
            }
        }

        public static IEnumerable<object[]> RemovedBeastMechanicSlotData()
        {
            foreach (var (soul, slot, key) in RemovedBeastMechanicSlots)
            {
                yield return new object[] { soul, slot, key };
            }
        }

        private static HashSet<string> ActiveSkillIds()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(Decode(ReadDataFile("active_skill_defs.csv")),
                "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(FourCsvValidator.ExpectedActiveCount, rows.Count);

            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows) set.Add(row.SkillId ?? "");
            Assert.Equal(FourCsvValidator.ExpectedActiveCount, set.Count);
            return set;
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
