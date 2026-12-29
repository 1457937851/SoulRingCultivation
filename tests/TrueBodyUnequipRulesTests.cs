using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// truebody-unequip（尘 2026-12-07 拍板「真身期间加锁不让装备武器」）：
    /// 兽/Boss 武魂真身期禁持械 —— 开身当场把手上手持件收回背包、真身期内装备门挡住手槽件、退出不自动装回。
    /// <para>为什么做：P3 补审的 ②×⑥×F2 交互——真身期持非徒手武器时 CombatPatches.IsWieldingNonUnarmedWeapon
    /// 为真 ⇒ 模板招的 `form:beast:dmg` 被剔掉，而爪击（徒手）吃得到 ⇒ 同一状态下模板普攻比爪击低一档。
    /// 从源头禁止持械可根除，且不改 F2 排除逻辑。</para>
    /// <para>手槽类型集合取证：assembly_valheim 1.0.21 反编译 Humanoid.EquipItem 的类型分派
    /// （Humanoid.cs:1055-1255）——只有 Tool=19 / Torch=15 / OneHandedWeapon=3 / Shield=5 / Bow=4 /
    /// TwoHandedWeapon=14 / TwoHandedWeaponLeft=22 会写进 m_rightItem / m_leftItem。
    /// 原版 `ItemData.IsWeapon()` 只认 {3,4,14,22,15}（ItemDrop.cs:585-590）——**不含 Tool、不含 Shield**，
    /// 所以「手槽类型」不能复用 IsWeapon()。</para>
    /// </summary>
    // 串行域（2026-12-11 flaky 根治批）：`LocalizationKey_TrueBodyNoEquipHasBothLanguages` 会**翻转进程级**
    // L.UseEnglish（中英对锁）⇒ 属语言面写方，必须与全仓语言态测试同域串行（原 "LocaleState" 已并入本集合）。
    [Collection("StaticRuntimeState")]
    public sealed class TrueBodyUnequipRulesTests
    {
        // ---------- 真值表：真身期手槽全类型拦 ----------

        [Theory]
        [InlineData(3)]   // OneHandedWeapon（右/左手槽）
        [InlineData(4)]   // Bow（左）
        [InlineData(5)]   // Shield（左）
        [InlineData(14)]  // TwoHandedWeapon（右）
        [InlineData(15)]  // Torch（右/左）
        [InlineData(19)]  // Tool（右）
        [InlineData(22)]  // TwoHandedWeaponLeft（左）
        public void DenyEquipDuringTrueBody_ManualLocksEveryHandSlotType(int itemType)
        {
            Assert.True(EquipDisciplineRules.DenyEquipDuringTrueBody(
                trueBodyHandLockActive: true, origin: EquipCallOrigin.Manual, targetType: itemType));
        }

        [Theory]
        [InlineData(0)]   // None
        [InlineData(1)]   // Material
        [InlineData(2)]   // Consumable
        [InlineData(6)]   // Helmet（甲槽）
        [InlineData(7)]   // Chest
        [InlineData(9)]   // Ammo（箭槽）
        [InlineData(10)]  // Customization
        [InlineData(11)]  // Legs
        [InlineData(12)]  // Hands（外观，非手槽）
        [InlineData(13)]  // Trophy
        [InlineData(16)]  // Misc
        [InlineData(17)]  // Shoulder（披风槽）
        [InlineData(18)]  // Utility（腰带槽）
        [InlineData(20)]  // Attach_Atgeir（EquipItem 无此分派，不进手槽）
        [InlineData(21)]  // Fish
        [InlineData(23)]  // AmmoNonEquipable
        [InlineData(24)]  // Trinket（饰品槽）
        public void DenyEquipDuringTrueBody_AllowsNonHandSlotTypes(int itemType)
        {
            Assert.False(EquipDisciplineRules.DenyEquipDuringTrueBody(true, EquipCallOrigin.Manual, itemType));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(19)]
        [InlineData(22)]
        public void DenyEquipDuringTrueBody_AllowsWhenWindowClosed(int itemType)
        {
            // 非真身期（含器/辅助真身：宿主传 false）⇒ 手槽件照常自由装备
            Assert.False(EquipDisciplineRules.DenyEquipDuringTrueBody(false, EquipCallOrigin.Manual, itemType));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(14)]
        [InlineData(15)]
        [InlineData(19)]
        [InlineData(22)]
        public void DenyEquipDuringTrueBody_RespectsOriginPolicy(int itemType)
        {
            // 系统/撤销路径（读档回装、换魂重装、武魂自身装备、U 收起、dd 命令、死亡墓碑）一律放行：
            // 拦死会让真身态与装备状态机互锁。
            Assert.False(EquipDisciplineRules.DenyEquipDuringTrueBody(true, EquipCallOrigin.SystemDriven, itemType));
            // Unknown（第三方 Mod 直调、原版 Humanoid.ShowHandItems 回装隐藏件）同样放行：
            // 既有口径是不用「猜」去拦合法操作；隐藏件的真身期覆盖由开身时的 Stow 兜底。
            Assert.False(EquipDisciplineRules.DenyEquipDuringTrueBody(true, EquipCallOrigin.Unknown, itemType));
        }

        // ---------- 集合边界：手槽集 = 7 个，且严格包含原版 IsWeapon 集 ----------

        [Fact]
        public void IsHandSlotType_IsExactlySevenTypes()
        {
            int hit = 0;
            for (int t = 0; t <= 24; t++)
            {
                if (EquipDisciplineRules.IsHandSlotType(t)) hit++;
            }
            Assert.Equal(7, hit);
        }

        [Fact]
        public void IsHandSlotType_CoversVanillaIsWeaponSet()
        {
            // 原版 ItemData.IsWeapon() = {OneHandedWeapon=3, Bow=4, TwoHandedWeapon=14, TwoHandedWeaponLeft=22, Torch=15}
            // （ItemDrop.cs:585-590）：手槽集必须是它的超集，否则真身期还能持械触发 F2 交互。
            int[] vanillaIsWeapon = { 3, 4, 14, 15, 22 };
            for (int i = 0; i < vanillaIsWeapon.Length; i++)
            {
                Assert.True(EquipDisciplineRules.IsHandSlotType(vanillaIsWeapon[i]));
            }
        }

        [Fact]
        public void IsHandSlotType_AddsShieldAndToolBeyondIsWeapon()
        {
            // 盾=5：进 m_leftItem（Humanoid.cs:1153-1170），尘的裁决是「任何手持件」⇒ 拦。
            // 工具=19：进 m_rightItem（:1080-1099），且会让 GetCurrentWeapon() 返回非徒手实例
            // ⇒ F2 排除照样触发（镐/锤打怪会丢真身增伤）⇒ 必须拦，不能因为「不是武器」放过。
            Assert.True(EquipDisciplineRules.IsHandSlotType(5));
            Assert.True(EquipDisciplineRules.IsHandSlotType(19));
        }

        [Fact]
        public void HandSlotSetStaysSeparateFromHeldWeaponSet()
        {
            // 两套口径禁合并（Core 注释里的裁决）：s_heldWeaponTypes（魂绑手持）不含盾，
            // 因为甲系裁决③明确「盾自由卸」。若有人图省事把两套合并，这条就红。
            Assert.True(EquipDisciplineRules.IsHeldWeaponType(3));
            Assert.False(EquipDisciplineRules.IsHeldWeaponType(5));   // 盾不在魂绑手持集
            Assert.True(EquipDisciplineRules.IsHandSlotType(5));      // 但在真身手槽集
        }

        // ---------- 提示文案单源 ----------

        [Fact]
        public void LocalizationKey_TrueBodyNoEquipHasBothLanguages()
        {
            // 文案唯一真源在 L 表（Core 不存副本，与 soul_armor_locked 同口径）。
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string zh = L.T("truebody_no_equip");
                L.UseEnglish = true;
                string en = L.T("truebody_no_equip");
                Assert.False(string.IsNullOrWhiteSpace(zh));
                Assert.False(string.IsNullOrWhiteSpace(en));
                Assert.NotEqual("truebody_no_equip", zh);
                Assert.NotEqual("truebody_no_equip", en);
                Assert.Contains("真身", zh);
                Assert.Contains("true body", en, StringComparison.OrdinalIgnoreCase);
            }
            finally { L.UseEnglish = orig; }
        }

        [Fact]
        public void BeastLikeBucketsAreTheOnlyHandLockScope()
        {
            // 禁械档 = 兽/Boss；器/辅助真身必须持械（武魂覆刃 + 光膜），是宿主 TryGetLocalTrueBodyHandLock 的判据单源。
            Assert.True(BeastFormRules.IsBeastLike(BeastFormRules.CategoryBeast));
            Assert.True(BeastFormRules.IsBeastLike(BeastFormRules.CategoryBoss));
            Assert.False(BeastFormRules.IsBeastLike("weapon"));
        }
    }

    /// <summary>宿主接线源码锁（装备门次序 / 开身收回位点 / 退出不装回 / 只碰手槽）。</summary>
    public sealed class TrueBodyUnequipWiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return SourceLockKit.StripComments(File.ReadAllText(path)).Replace("\r\n", "\n");
        }

        private static string MethodBody(string rel, string signature)
        {
            return SourceLockKit.ExtractMethodBody(Read(rel), signature);
        }

        // PatchSoulArmorUnequipGate / PatchSoulArmorSwapGate 的 Prefix 签名逐字相同，
        // 必须从类声明处开始截取（否则拿到的是先出现的卸甲门）。
        private static string EquipGateBody()
        {
            string src = Read("src/SkillSystem.cs");
            int cls = src.IndexOf("class PatchSoulArmorSwapGate", StringComparison.Ordinal);
            Assert.True(cls > 0, "src/SkillSystem.cs 里找不到 PatchSoulArmorSwapGate");
            return SourceLockKit.ExtractMethodBody(
                src, "static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)", cls);
        }

        [Fact]
        public void SourceLock_TrueBodyGateRunsBeforeArmorGate()
        {
            string gate = EquipGateBody();
            int trueBodyIdx = gate.IndexOf("DenyEquipDuringTrueBody", StringComparison.Ordinal);
            int armorIdx = gate.IndexOf("DenyEquipOver", StringComparison.Ordinal);
            int armorSoulIdx = gate.IndexOf("TryGetLocalArmorSoul", StringComparison.Ordinal);

            Assert.True(trueBodyIdx > 0, "装备门里没有 DenyEquipDuringTrueBody");
            Assert.True(armorIdx > 0, "装备门里没有 DenyEquipOver（甲系判据被删？）");
            Assert.True(trueBodyIdx < armorIdx, "真身期判定必须排在甲系顶替判定之前");
            Assert.True(trueBodyIdx < armorSoulIdx, "真身期判定必须先于甲系武魂取值");
        }

        [Fact]
        public void SourceLock_EquipGateUsesCoreSingleSource()
        {
            string gate = EquipGateBody();
            Assert.Contains("EquipDisciplineRules.DenyEquipDuringTrueBody", gate);
            Assert.Contains("SkillSystem.TryGetLocalTrueBodyHandLock", gate);
            Assert.Contains("truebody_no_equip", gate);
            Assert.Contains("s_lastTrueBodyLockMsg", gate);
            // 宿主禁自己再写一份类型判据（Core 单源）
            Assert.DoesNotContain("m_itemType == ItemDrop.ItemData.ItemType.Shield", gate);
        }

        [Fact]
        public void SourceLock_HandLockHelperUsesTrueBodyWindowNotBeastForm()
        {
            string helper = MethodBody("src/SkillSystem.cs", "internal static bool TryGetLocalTrueBodyHandLock(Humanoid inst)");
            // 真身窗口唯一真源：SkillTrueBodyState.IsActive（= Time.time < soul.TrueBodyUntil）
            Assert.Contains("SkillTrueBodyState.IsActive", helper);
            // 禁械档单源：BeastFormRules.IsBeastLike（兽/Boss；器/辅助必须持械）
            Assert.Contains("BeastFormRules.IsBeastLike", helper);
            // 附体态（BeastForm.Active）不算真身：附体期允许持械，本闸门不许拿它当判据
            Assert.DoesNotContain("BeastForm.Active", helper);
        }

        [Fact]
        public void SourceLock_StowRunsAfterWindowWriteAndMorph()
        {
            string tb = MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");
            int writeIdx = tb.IndexOf("soul.TrueBodyUntil = Time.time + durationSeconds", StringComparison.Ordinal);
            int morphIdx = tb.IndexOf("BeastMorph.ApplyTrueForm", StringComparison.Ordinal);
            int stowIdx = tb.IndexOf("StowHandItemsForTrueBody(player)", StringComparison.Ordinal);

            Assert.True(writeIdx > 0, "TrueBody 里找不到真身窗口写入");
            Assert.True(stowIdx > 0, "TrueBody 里没有收回手持件调用");
            Assert.True(stowIdx > writeIdx, "收回手持件必须在写 TrueBodyUntil 之后（否则手槽锁还没生效）");
            Assert.True(morphIdx > 0 && stowIdx > morphIdx, "收回手持件必须在形态化（ApplyTrueForm）之后");
        }

        [Fact]
        public void SourceLock_StowIsGuardedByHandLock()
        {
            string tb = MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");
            // 必须由真身手槽锁守卫（器/辅助真身绝不走卸装分支）
            Assert.Contains("TryGetLocalTrueBodyHandLock(player) ? StowHandItemsForTrueBody(player) : 0", tb);
        }

        [Fact]
        public void SourceLock_StowTouchesOnlyHandSlotsAndLogsCatch()
        {
            string stow = MethodBody("src/SkillSystem.cs", "internal static int StowHandItemsForTrueBody(Player player)");
            Assert.Contains("GetRightItem", stow);
            Assert.Contains("GetLeftItem", stow);
            Assert.Contains("UnequipItem", stow);
            // 只手槽：禁整身卸 / 禁碰甲槽
            Assert.DoesNotContain("UnequipAllItems", stow);
            Assert.DoesNotContain("m_chestItem", stow);
            Assert.DoesNotContain("m_helmetItem", stow);
            // catch 体必须是可直接调用的日志（Gate b 的 catch 棘轮只认直接调用）
            Assert.Contains("DouluoPlugin.Log.LogWarning", stow);
            // 不自动装回：Stow 里不许出现装备调用
            Assert.DoesNotContain("EquipItem(", stow);
        }

        [Fact]
        public void SourceLock_HiddenSlotStowClearsEquippedFlag()
        {
            string stow = MethodBody("src/SkillSystem.cs", "internal static int StowHandItemsForTrueBody(Player player)");
            // 隐藏手槽（游泳/进食/工作台）也必须覆盖，否则退出隐藏态时 ShowHandItems 会被 origin 口径放行
            Assert.Contains("StowHiddenHandItems(player)", stow);

            string hidden = MethodBody("src/SkillSystem.cs", "private static int StowHiddenHandItems(Player player)");
            Assert.Contains("s_hiddenRightField", hidden);
            Assert.Contains("s_hiddenLeftField", hidden);
            Assert.Contains("UnequipItem", hidden);
            // 原版 UnequipItem 对「不在正常槽」的件清完 hidden 就提前 return（Humanoid.cs:1281-1309）
            // ⇒ 必须补翻 m_equipped，否则存档里仍是「装备中」（重登被原版装回手上）。
            Assert.Equal(2, CountOf(hidden, "m_equipped = false"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        [Fact]
        public void SourceLock_EndTrueBodyNeverReequips()
        {
            string end = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            // 退出真身不自动装回（尘明确裁决：玩家自己重新装备）
            Assert.DoesNotContain("EquipItem(", end);
            Assert.DoesNotContain("StowHandItemsForTrueBody", end);
            Assert.DoesNotContain("SetRightItem", end);
            Assert.DoesNotContain("SetLeftItem", end);
        }

        [Fact]
        public void SourceLock_ResetClearsTrueBodyLockClock()
        {
            string reset = MethodBody("src/SkillSystem.cs", "internal static void Reset()");
            Assert.Contains("s_lastTrueBodyLockMsg", reset);
        }
    }
}
