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
    /// B03 施工单 S13（尘 2026-12-17 拍板**方案2**）：盾牌武魂 W18 的伤害/赋能魂技——
    /// 「魂绑盾**实际装备在副手**」即视同「手持魂绑物」放行；**只留在背包没装备仍拒放**（方案2 ≠ 方案1）。
    ///
    /// 真因（D2 源码级确诊，main `1ef4f250` 实核）：
    ///   · `EquipDisciplineRules.s_heldWeaponTypes = {3,4,14,15,19,22}` 故意不含 Shield=5（被既有测试锁死，
    ///     且被真身光膜 / HUD / 剑气取件共用）⇒ `FindSoulboundHandItem` 永远找不到盾；
    ///   · 施法门 `ShouldDenyUnarmedCast` 对 W18 伤害技恒拒并弹 `skill_need_holdweapon`。
    ///
    /// 本单改法（只在「施放门 / HUD 灰锁的满足条件」补一条，不动 s_heldWeaponTypes）：
    ///   · 纯规则单源 = `SkillCastCapabilityRules.IsSoulboundHoldSatisfied(holding, isShieldSoul, equippedShield)`；
    ///   · 施放门：`ShouldDenyUnarmedCast` 六参重载（宿主 `CastSkill` 调），复用现成 `SkillSystem.IsEquippedSoulboundShield`；
    ///   · HUD 灰锁：`HudLockRules.ShouldLockForUnarmed` 七参重载（宿主 `HudSlotInputBuilder.LockedForUnarmedHand` 调），
    ///     转发同一条 `ShouldDenyUnarmedCast` 六参 → 门与槽读同一判据（防「HUD 灰着但能放」错位）。
    ///
    /// 同族 W16/W17/W22（眩晕锤/雷霆一锤/藤蔓缠绕/沸汤退敌）**不是同一根因**（Hammer=Tool 19、Cultivator=Tool 19、
    /// Tankard=OneHandedWeapon 3，三者都在 `s_heldWeaponTypes` 内）⇒ 按派单停手上报、本单不改它们，
    /// 本文件也不锁它们的现状行为（留给监工/尘后续拍板）。
    /// 【2026-12-20 小修批更新】尘已拍板 W16/W17/W22「武魂留包即可施放全部类型魂技」：
    /// 新的背包施法豁免见 `BagCastExemptTests`（SkillCastCapabilityRules.BagCastExemptSoulIds + 七/八参重载）；
    /// 本单 W18 方案2 的六参/七参判据与八组真值表一字未动。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ShieldCastGateTests : IDisposable
    {
        private readonly bool _origEnglish;

        public ShieldCastGateTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // 一、纯规则：IsSoulboundHoldSatisfied 八组全真值表
        // ============================================================================================

        [Fact]
        public void TruthTable_IsSoulboundHoldSatisfied_AllEightCombinations()
        {
            // 位序：bit2=holdingSoulboundHand / bit1=isShieldSoul / bit0=equippedSoulboundShield
            // 期望手写（不拿同一表达式反算）：
            //   · holding=1 ⇒ 全 true（原手持口径不变）；
            //   · holding=0 ⇒ 仅 (isShieldSoul=1 && equippedShield=1) 为 true ⇒ 方案2 的唯一新增通路；
            //   · (isShieldSoul=0 && equippedShield=1) ⇒ false（非盾武魂不外溢）。
            bool[] expected =
            {
                false, false,  // mask 0 (0,0,0) / mask 1 (0,0,1) ⇒ 非盾武魂装了也不算（不外溢）
                false, true,   // mask 2 (0,1,0) / mask 3 (0,1,1) ⇒ 唯一新增 true（方案2）
                true,  true,   // mask 4 (1,0,0) / mask 5 (1,0,1)
                true,  true,   // mask 6 (1,1,0) / mask 7 (1,1,1)
            };
            for (int mask = 0; mask < 8; mask++)
            {
                bool holding = (mask & 4) != 0;
                bool isShieldSoul = (mask & 2) != 0;
                bool equipped = (mask & 1) != 0;
                bool actual = SkillCastCapabilityRules.IsSoulboundHoldSatisfied(holding, isShieldSoul, equipped);
                Assert.True(expected[mask] == actual,
                    "第 " + mask + " 组（holding=" + holding + " isShieldSoul=" + isShieldSoul
                    + " equipped=" + equipped + "）期望 " + expected[mask] + " 实测 " + actual);
            }
            Assert.Equal(5, Array.FindAll(expected, b => b).Length);
        }

        // ============================================================================================
        // 二、施放门六参重载：W18 方案2 正反例 + 不外溢 + 既有分支不变
        // ============================================================================================

        [Fact]
        public void Unit_W18_ShieldEquippedInOffhand_DamageSkillAllowed()
        {
            // ① 核心正例：器武魂 + 有件 + 没手持手持件 + 该拦（伤害位） + W18 盾魂 + 盾已装副手 ⇒ 放行
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                true, true, false, true, true, true));
        }

        [Fact]
        public void Unit_W18_ShieldOnlyInBag_StillDenied_Plan2CoreAntiExample()
        {
            // ② 方案2 的核心反例：盾只在包里没装备 ⇒ 仍拒（防把方案2 做成方案1）
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                true, true, false, true, true, false));
            // 对照：老的 4 参形照旧拒（那是 W18 至今恒拒的原路径；本单不改它，只加六参重载）
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true));
        }

        [Fact]
        public void Unit_W18_BuffOrZoneSkill_Unaffected()
        {
            // ③ 纯增益/领域技（BlocksWhenUnarmed=false）⇒ 无论盾装没装都放行（回归保护）
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, false, true, true));
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, false, true, false));
        }

        [Fact]
        public void Unit_NonShieldSoul_EquippedShieldDoesNotSpillover()
        {
            // ④ 非 W18（isShieldSoul=false）：即使 equippedSoulboundShield=true 也不得放行（防外溢）
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                true, true, false, true, false, true));
            // 同组合但没装备盾 → 也仍拒（对照）
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                true, true, false, true, false, false));
            // 非 W18 + 正常手持手持件 ⇒ 放行（原口径不变）
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                true, true, true, true, false, false));
        }

        [Fact]
        public void Unit_PreExistingBranches_Unchanged()
        {
            // ⑥ BlocksWhenUnarmed=false 的技能不受影响
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, false, true, false));
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, false, false, false));
            // 非器武魂（isWeaponSoul=false）⇒ 永远放行
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(false, true, false, true, true, false));
            // 无魂绑件（hasSoulboundInInventory=false）⇒ 不在这里拦（由激活门报 skill_need_soul）
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, false, false, true, true, false));
            // 手持手持件 ⇒ 永远放行（原口径）
            Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, true, true, true, false));
        }

        // ============================================================================================
        // 三、真实内置库回归：W18 伤害技集合 = 4 条；纯增益/领域不在拦截集
        // ============================================================================================

        [Fact]
        public void Builtin_W18_DamageSkillsBlockedOnlyWhenUnarmed_AndShieldEquipUnblocks()
        {
            var defs = LoadW18ActiveDefs();
            var blocked = new List<string>();
            foreach (SkillDefV3 def in defs)
            {
                SkillPrimitivePlan plan = CompileMainPlan(def);
                bool blocks = SkillCastCapabilityRules.BlocksWhenUnarmed(plan);
                if (blocks) blocked.Add(def.SkillId);

                // 方案2 语义：盾装副手 ⇒ 所有 W18 主动技都放行（含伤害技）；只留包 ⇒ 伤害技仍拒、纯增益/领域照放
                Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, blocks, true, true),
                    def.SkillId + "：W18 盾装副手应放行");
                Assert.Equal(blocks, SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                    true, true, false, blocks, true, false));
            }
            blocked.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W18_A01a", "W18_A01b", "W18_A03a", "W18_A04a" }, blocked.ToArray());

            // 具名抽检：W18_A05a 盾墙领域（纯增益/领域）不拦
            SkillDefV3 zone = defs.Find(d => d.SkillId == "W18_A05a");
            Assert.NotNull(zone);
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed(CompileMainPlan(zone)));
        }

        // ============================================================================================
        // 四、HUD 灰锁与施放门语义一致（同一判据单源，防两边分叉）
        // ============================================================================================

        [Fact]
        public void Unit_HudLockOverload_MatchesCastGate_AllShieldCombinations()
        {
            // 逐位对账：toggleActive=0 的 64 组必须与六参施法门逐位相等（与既有 32 组表同法）。
            for (int mask = 0; mask < 64; mask++)
            {
                bool isWeaponSoul = (mask & 32) != 0;
                bool hasSoulbound = (mask & 16) != 0;
                bool holding = (mask & 8) != 0;
                bool blocks = (mask & 4) != 0;
                bool isShieldSoul = (mask & 2) != 0;
                bool equipped = (mask & 1) != 0;

                Assert.Equal(
                    SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                        isWeaponSoul, hasSoulbound, holding, blocks, isShieldSoul, equipped),
                    HudLockRules.ShouldLockForUnarmed(
                        isWeaponSoul, hasSoulbound, holding, blocks, false, isShieldSoul, equipped));

                // toggleActive=1 ⇒ 恒不灰（既有豁免不变）
                Assert.False(HudLockRules.ShouldLockForUnarmed(
                    isWeaponSoul, hasSoulbound, holding, blocks, true, isShieldSoul, equipped));
            }
        }

        [Fact]
        public void Unit_HudLock_W18ShieldEquippedNotGray_ShieldOnlyInBagStillGray()
        {
            // 语义必须一致：装副手 ⇒ HUD 槽不置灰；只留包 ⇒ HUD 灰（方案2）
            Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, true, false, true, true));
            Assert.True(HudLockRules.ShouldLockForUnarmed(true, true, false, true, false, true, false));
            // 纯增益/领域技在任何情况下都不灰
            Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, false, false, true, false));
        }

        // ============================================================================================
        // 五、源码锁
        // ============================================================================================

        [Fact]
        public void SourceLock_HeldWeaponTypesTableUnchanged_ShieldNotInserted_NegativeLock()
        {
            // ★本单最重要的负锁：禁止把 Shield=5 塞进 s_heldWeaponTypes（那会波及光膜 / HUD / 剑气取件三条链路，
            // 且被 EquipDisciplineRulesTests / TrueBodyUnequipRulesTests 锁死）。
            string core = StripComments(ReadSource("src", "Core", "EquipDisciplineRules.cs"));
            Assert.Contains("int[] s_heldWeaponTypes = { 3, 4, 14, 15, 19, 22 };", core);
            // 赋值点唯一，不存在第二份/追加式改写
            Assert.Equal(1, CountOf(core, "s_heldWeaponTypes ="));
            Assert.False(EquipDisciplineRules.IsHeldWeaponType(5));     // 盾不在魂绑手持集
            Assert.True(EquipDisciplineRules.IsHeldWeaponType(3));
            Assert.True(EquipDisciplineRules.IsHeldWeaponType(19));     // 工具（W15~W17）仍在表内
            // 手槽表（另一套口径）保持含盾原样，两套表未合并
            Assert.Contains("int[] s_handSlotTypes = { 3, 4, 5, 14, 15, 19, 22 };", core);
        }

        [Fact]
        public void SourceLock_CastGateWiredToShieldSatisfaction_AndReusesExistingHelper()
        {
            string ss = StripComments(ReadSource("src", "SkillSystem.cs"));
            string cast = ExtractMethodBody(ss, "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");
            Assert.NotEmpty(cast);

            // ① 新判据接在施放门上：ArchetypeRules 判 DefenseShield（W18 单源）+ 复用 IsEquippedSoulboundShield
            Assert.Contains("bool isShieldSoul = ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory) == WuhunArchetype.DefenseShield;", cast);
            Assert.Contains("SkillCastCapabilityRules.ShouldDenyUnarmedCast(", cast);
            Assert.Contains("isShieldSoul && IsEquippedSoulboundShield(player)", cast);
            // ② 位置仍在冷却门之前（既有相对关系契约不被挪动）
            int gateAt = cast.IndexOf("SkillCastCapabilityRules.ShouldDenyUnarmedCast(", StringComparison.Ordinal);
            int cooldownGate = cast.IndexOf("if (cooldownRemaining > 0f)", StringComparison.Ordinal);
            Assert.True(gateAt >= 0 && cooldownGate > gateAt, "施放门必须在冷却门之前");

            // ③ 复用现成 IsEquippedSoulboundShield 的语义（m_equipped + Shield + 魂绑），不重写装备判定
            string helper = ExtractMethodBody(ss, "internal static bool IsEquippedSoulboundShield(Player player)");
            Assert.Contains("it.m_equipped", helper);
            Assert.Contains("it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield", helper);
            Assert.Contains("IsSoulboundItem(it)", helper);
            // 走装备列表而不是背包全量扫描（「实际装备在副手」≠「在包里」）
            Assert.Contains("inv.GetEquippedItems()", helper);
            Assert.DoesNotContain("GetAllItems()", helper);
            // 可见性：HUD 灰锁要复用同一助手 ⇒ 必须是 internal（不得再抄第二份实现）
            Assert.Equal(1, CountOf(ss, "bool IsEquippedSoulboundShield(Player player)"));
        }

        [Fact]
        public void SourceLock_HudAndCastGateShareSameCriterion()
        {
            // 「门与槽必须同源」：唯一判据单源 = SkillCastCapabilityRules.IsSoulboundHoldSatisfied；
            // 六参 ShouldDenyUnarmedCast 与七参 ShouldLockForUnarmed 都路由到它。
            string rules = StripComments(ReadSource("src", "Core", "SkillCastCapabilityRules.cs"));
            Assert.Equal(1, CountOf(rules, "public static bool IsSoulboundHoldSatisfied("));
            string cast6 = ExtractMethodBody(rules,
                "bool isWeaponSoul,\n            bool hasSoulboundInInventory,\n            bool holdingSoulboundHand,\n            bool blocksWhenUnarmed,\n            bool isShieldSoul,\n            bool equippedSoulboundShield)");
            Assert.Contains("IsSoulboundHoldSatisfied(holdingSoulboundHand, isShieldSoul, equippedSoulboundShield)", cast6);
            Assert.Contains("ShouldDenyUnarmedCast(", cast6);   // 复读原四参判据

            string hud = StripComments(ReadSource("src", "Core", "HudLockRules.cs"));
            Assert.Contains("isShieldSoul, equippedSoulboundShield", hud);
            Assert.Contains("ShouldDenyUnarmedCast(\n                isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed,\n                isShieldSoul, equippedSoulboundShield)", hud);

            // 宿主两侧都算同一个 isShieldSoul（DefenseShield 单源）并调同一个 IsEquippedSoulboundShield
            string ss = StripComments(ReadSource("src", "SkillSystem.cs"));
            string builder = StripComments(ReadSource("src", "HudSlotInputBuilder.cs"));
            string cast = ExtractMethodBody(ss, "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");
            string helper = ExtractMethodBody(builder, "private static bool LockedForUnarmedHand(SoulState soul, LearnedSkill found)");
            const string shieldSoulExpr = "ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory) == WuhunArchetype.DefenseShield";
            Assert.Contains(shieldSoulExpr, cast);
            Assert.Contains(shieldSoulExpr, helper);
            Assert.Contains("IsEquippedSoulboundShield(player)", cast);
            Assert.Contains("SkillSystem.IsEquippedSoulboundShield(player)", helper);
            // HUD 仍走唯一路线 + 仍保留原手持判据（不退回 GetCurrentWeapon）
            Assert.Contains("HudLockRules.ShouldLockForUnarmed(", helper);
            Assert.Contains("SkillSystem.IsHoldingSoulboundHand(player)", helper);
            Assert.DoesNotContain("GetCurrentWeapon", helper);
            Assert.DoesNotContain("IsHoldingSoulboundWeapon", helper);
        }

        // ============================================================================================
        // 帮助器（与仓库源码锁同范式：读源 → 剔注释 → 切方法体）
        // ============================================================================================

        private static List<SkillDefV3> LoadW18ActiveDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            var list = new List<SkillDefV3>();
            foreach (SkillDefV3 def in result.Defs)
            {
                if (def == null || def.Kind != SkillDefKind.Active) continue;
                if (!string.Equals(def.WuhunId, "W18", StringComparison.Ordinal)) continue;
                list.Add(def);
            }
            Assert.True(list.Count > 0, "W18 主动技为空：内置库载入或过滤写错");
            return list;
        }

        private static SkillPrimitivePlan CompileMainPlan(SkillDefV3 def)
        {
            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out error),
                "「" + def.SkillId + "」V3→V2 降型失败：" + error);
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, SkillRuntimeExtras.Capture(def), out plan, out error),
                "「" + def.SkillId + "」主计划编译失败：" + error);
            Assert.NotNull(plan);
            return plan;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                if (count > 10000) return count;
                at += needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
