using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S18 施工单（2026-12-17 尘拍板 B07）：
    ///   ① 法杖 W10 七档各一个独立魂耗键（默认 7/1/8/6/15/8/15，档位顺序与 SoulModels/SoulWeaponTiers 同源）；
    ///   ② 弩从弓拆出独立键「弩每次射击魂耗」默认 5；旧键「每次射击魂耗」留给弓（键名不动、只改描述）；
    ///   ③ 挂点 = 原版 Attack.FireProjectileBurst（一次出弹事件恰一次 = 扣 1 份；冰锥连射天然每枚 1 份）；
    ///      W10 绝不进 PatchBowSpirit 的「补投射物」分支（负锁），ClearAttackEitr 保留；
    ///   ④ 六个新键…共八个全 BindRule（数值类跟房主）、进映射表、不进 cfg 默认值迁移表（v9 / 31 / 30 不动）；
    ///   ⑤ 魂力不足语义与弓弩一致（共用 Core WeaponSpiritCostRules.DecideBurst）。
    /// </summary>
    public sealed class WeaponSpiritCostLockTests
    {
        private const string Host = "DouluoDalu.cs";
        private const string SkillSystem = "SkillSystem.cs";
        private const string CoreRules = "WeaponSpiritCostRules.cs";

        // ============================================================
        // 一、纯规则：tier → 键 → 默认值（7 档逐格）
        // ============================================================

        [Fact]
        public void TierTable_HasSevenTiers_AlignedWithSoulModelsAndSoulWeaponTiers()
        {
            Assert.Equal(7, WeaponSpiritCostRules.StaffTierCount);
            Assert.Equal(WeaponSpiritCostRules.StaffTierCount, SoulModels.Count("W10"));
            Assert.Equal(WeaponSpiritCostRules.StaffTierCount, SoulWeaponTiers.WeaponCount("W10"));
            Assert.Equal(WeaponSpiritCostRules.StaffTierCount, WeaponSpiritCostRules.TierCostKeys.Length);
            Assert.Equal(WeaponSpiritCostRules.StaffTierCount, WeaponSpiritCostRules.DefaultTierCosts.Length);
        }

        [Theory]
        [InlineData(0, "火球杖施法魂耗", 7f, "StaffFireball")]
        [InlineData(1, "冰锥杖施法魂耗", 1f, "StaffIceShards")]
        [InlineData(2, "雷电杖施法魂耗", 8f, "StaffLightning")]
        [InlineData(3, "集束杖施法魂耗", 6f, "StaffClusterbomb")]
        [InlineData(4, "霜球杖施法魂耗", 15f, "StaffFrostOrbs")]
        [InlineData(5, "雷血杖施法魂耗", 8f, "StaffThunderBlood")]
        [InlineData(6, "唤灵杖施法魂耗", 15f, "StaffSpiritCaller")]
        public void TierTable_EachTier_KeyDefaultAndPrefabMatch(int tier, string expectedKey, float expectedDefault, string expectedPrefab)
        {
            Assert.Equal(expectedKey, WeaponSpiritCostRules.CostKeyForTier(tier));
            Assert.Equal(expectedDefault, WeaponSpiritCostRules.DefaultCostForTier(tier), 4);
            // 键名 = 档位中文名 + 施法魂耗（档位顺序真源 SoulModels；prefab 顺序真源 SoulWeaponTiers）
            Assert.Equal(SoulModels.NameAt("W10", tier) + "施法魂耗", WeaponSpiritCostRules.CostKeyForTier(tier));
            Assert.Equal(expectedPrefab, SoulWeaponTiers.WeaponPrefabAt("W10", tier));
        }

        [Fact]
        public void TierTable_OutOfRangeTierClampsInsteadOfThrowing()
        {
            Assert.Equal(WeaponSpiritCostRules.CostKeyForTier(0), WeaponSpiritCostRules.CostKeyForTier(-5));
            Assert.Equal(WeaponSpiritCostRules.DefaultCostForTier(0), WeaponSpiritCostRules.DefaultCostForTier(-5), 4);
            Assert.Equal(WeaponSpiritCostRules.CostKeyForTier(6), WeaponSpiritCostRules.CostKeyForTier(99));
            Assert.Equal(WeaponSpiritCostRules.DefaultCostForTier(6), WeaponSpiritCostRules.DefaultCostForTier(99), 4);
        }

        [Fact]
        public void TierKeys_AreUnique_AndAllChinese()
        {
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (string key in WeaponSpiritCostRules.TierCostKeys)
            {
                Assert.True(seen.Add(key), "重复的魂耗键名：" + key);
                Assert.Contains("施法魂耗", key);
            }
            Assert.True(seen.Add(WeaponSpiritCostRules.CrossbowCostKey), "弩键名与法杖键名撞车");
            Assert.True(seen.Add(WeaponSpiritCostRules.BowCostKey), "弓键名与其它键名撞车");
        }

        // ============================================================
        // 二、纯规则：弩/弓各读各键
        // ============================================================

        [Fact]
        public void RangedCostKeys_BowKeepsOldKey_CrossbowGetsNewKey()
        {
            Assert.Equal("每次射击魂耗", WeaponSpiritCostRules.RangedCostKeyFor("W07"));
            Assert.Equal("弩每次射击魂耗", WeaponSpiritCostRules.RangedCostKeyFor("W08"));
            Assert.NotEqual(WeaponSpiritCostRules.RangedCostKeyFor("W07"), WeaponSpiritCostRules.RangedCostKeyFor("W08"));
            // 出厂默认值（尘拍板）：弩新键 5；旧键（弓）默认值保持 5 不动
            Assert.Equal(5f, WeaponSpiritCostRules.DefaultCrossbowCost, 4);
            Assert.Equal(5f, WeaponSpiritCostRules.DefaultBowCost, 4);
            // 七个法杖出厂默认值逐格（防误改）
            Assert.Equal(7f, WeaponSpiritCostRules.DefaultFireballCost, 4);
            Assert.Equal(1f, WeaponSpiritCostRules.DefaultIceShardsCost, 4);
            Assert.Equal(8f, WeaponSpiritCostRules.DefaultLightningCost, 4);
            Assert.Equal(6f, WeaponSpiritCostRules.DefaultClusterbombCost, 4);
            Assert.Equal(15f, WeaponSpiritCostRules.DefaultFrostOrbsCost, 4);
            Assert.Equal(8f, WeaponSpiritCostRules.DefaultThunderBloodCost, 4);
            Assert.Equal(15f, WeaponSpiritCostRules.DefaultSpiritCallerCost, 4);
        }

        // ============================================================
        // 三、纯规则：一次 burst 扣 1 份 / 激活判据 / 魂力不足裁决
        // ============================================================

        [Fact]
        public void ChargeUnits_OneBurstIsAlwaysOneShare_RegardlessOfProjectileCount()
        {
            // 火球 1 弹、集束 1 发、雷电 12 弹齐射、真身弹数 +1（13）—— 一次 FireProjectileBurst 恒 1 份
            Assert.Equal(1, WeaponSpiritCostRules.ChargeUnitsPerBurst(1));
            Assert.Equal(1, WeaponSpiritCostRules.ChargeUnitsPerBurst(12));
            Assert.Equal(1, WeaponSpiritCostRules.ChargeUnitsPerBurst(13));
            Assert.Equal(1, WeaponSpiritCostRules.ChargeUnitsPerBurst(0));
        }

        [Theory]
        [InlineData("W10", true, "weapon", true, true)]
        [InlineData("W10", true, "weapon", false, false)]      // 非魂绑件（原生法杖）不扣
        [InlineData("W10", false, "weapon", true, false)]      // 未觉醒不扣
        [InlineData("W10", true, "beast", true, false)]        // 类别不是器武魂不扣
        [InlineData("W07", true, "weapon", true, false)]       // 弓不归法杖补丁管
        [InlineData("W08", true, "weapon", true, false)]       // 弩不归法杖补丁管
        [InlineData("", true, "weapon", true, false)]
        public void ShouldChargeStaffBurst_OnlyLocalAwakenedSoulboundW10(string soulId, bool awakened, string category, bool soulbound, bool expected)
        {
            Assert.Equal(expected, WeaponSpiritCostRules.ShouldChargeStaffBurst(soulId, awakened, category, soulbound));
        }

        [Theory]
        [InlineData(0f, 0f, WeaponSpiritCostRules.BurstVerdict.AllowFree)]
        [InlineData(10f, 0f, WeaponSpiritCostRules.BurstVerdict.AllowFree)]
        [InlineData(10f, -3f, WeaponSpiritCostRules.BurstVerdict.AllowFree)]
        [InlineData(7f, 7f, WeaponSpiritCostRules.BurstVerdict.AllowCharge)]        // 恰好够：放行（旧判据 Spirit < cost 才拦）
        [InlineData(8f, 7f, WeaponSpiritCostRules.BurstVerdict.AllowCharge)]
        [InlineData(6.9f, 7f, WeaponSpiritCostRules.BurstVerdict.BlockInsufficient)]
        [InlineData(0f, 0.5f, WeaponSpiritCostRules.BurstVerdict.BlockInsufficient)]
        public void DecideBurst_MatchesBowSemantics(float spirit, float cost, WeaponSpiritCostRules.BurstVerdict expected)
        {
            Assert.Equal(expected, WeaponSpiritCostRules.DecideBurst(spirit, cost));
            // HasEnoughSpirit 与 DecideBurst 逐格一致（单一判据）
            bool enough = WeaponSpiritCostRules.HasEnoughSpirit(spirit, cost);
            Assert.Equal(expected == WeaponSpiritCostRules.BurstVerdict.BlockInsufficient, !enough);
        }

        // ============================================================
        // 四、源码锁：8 个新键全 BindRule + 映射表登记 + 不进迁移表
        // ============================================================

        [Theory]
        [InlineData("CfgCrossbowSpiritCost", "弩每次射击魂耗", "DefaultCrossbowCost")]
        [InlineData("CfgStaffFireballSpiritCost", "火球杖施法魂耗", "DefaultFireballCost")]
        [InlineData("CfgStaffIceShardsSpiritCost", "冰锥杖施法魂耗", "DefaultIceShardsCost")]
        [InlineData("CfgStaffLightningSpiritCost", "雷电杖施法魂耗", "DefaultLightningCost")]
        [InlineData("CfgStaffClusterbombSpiritCost", "集束杖施法魂耗", "DefaultClusterbombCost")]
        [InlineData("CfgStaffFrostOrbsSpiritCost", "霜球杖施法魂耗", "DefaultFrostOrbsCost")]
        [InlineData("CfgStaffThunderBloodSpiritCost", "雷血杖施法魂耗", "DefaultThunderBloodCost")]
        [InlineData("CfgStaffSpiritCallerSpiritCost", "唤灵杖施法魂耗", "DefaultSpiritCallerCost")]
        public void SourceLock_HostBindsEachNewKey_AsBindRule_WithCoreDefault(string field, string key, string defaultConst)
        {
            string host = ReadSource("src", Host);
            string expectedBind = field + " = BindRule(\"武魂武器\", \"" + key + "\", WeaponSpiritCostRules." + defaultConst + ",";
            Assert.Contains(expectedBind, host);
            Assert.DoesNotContain(field + " = BindLocal(", host);
            Assert.DoesNotContain("BindLocal(\"武魂武器\", \"" + key + "\"", host);
        }

        [Fact]
        public void SourceLock_OldBowKey_KeepsOldName_DescriptionNowSaysBowOnly()
        {
            string host = ReadSource("src", Host);
            // 旧键键名字面量不动（改了要动迁移/存档），只把描述改成弓语义
            int at = host.IndexOf("CfgBowSpiritCost = BindRule(\"武魂武器\", \"每次射击魂耗\"", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到旧键「每次射击魂耗」的 BindRule 行（键名被改了？）");
            int lineEnd = host.IndexOf('\n', at);
            string line = host.Substring(at, lineEnd - at);
            Assert.Contains("WeaponSpiritCostRules.DefaultBowCost", line);
            Assert.Contains("弓武魂每次射击消耗魂力", line);
            Assert.DoesNotContain("弓/弩", line);
        }

        [Fact]
        public void NewKeys_AreMappedInConfigLocalizationRules_AndAbsentFromMigrationTable()
        {
            string mapping = SourceLockKit.StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            string[] keys =
            {
                "弩每次射击魂耗", "火球杖施法魂耗", "冰锥杖施法魂耗", "雷电杖施法魂耗",
                "集束杖施法魂耗", "霜球杖施法魂耗", "雷血杖施法魂耗", "唤灵杖施法魂耗",
            };
            foreach (string key in keys)
            {
                string needle = ", \"武魂武器\", \"" + key + "\")";
                Assert.Equal(1, CountOf(mapping, needle));
                const string prefix = "武魂武器.";
                string fullKey = prefix + key;
                Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.FloatRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.IntRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.ShortcutRules, r => r.Key == fullKey);
            }
            // 2026-12-31 v13（mp-client-restrict-relax 3 个 Int 默认值）升好的 13 及 49/39（新增的是 3 条 Int 规则）
            Assert.Equal(13, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
            Assert.Equal(49, ConfigDefaultMigrationRules.RuleCount);
            Assert.Equal(39, ConfigDefaultMigrationRules.DistinctKeyCount);
        }

        // ============================================================
        // 五、源码锁：宿主档位→字段 7 档逐格
        // ============================================================

        [Fact]
        public void SourceLock_StaffSpiritBaseCost_MapsEachTierToItsOwnField()
        {
            string src = ReadSource("src", SkillSystem);
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(src, "public static float StaffSpiritBaseCost(int tier)"));
            Assert.Contains("WeaponSpiritCostRules.ClampTier(tier)", body);
            string[] fields =
            {
                "CfgStaffFireballSpiritCost", "CfgStaffIceShardsSpiritCost", "CfgStaffLightningSpiritCost",
                "CfgStaffClusterbombSpiritCost", "CfgStaffFrostOrbsSpiritCost", "CfgStaffThunderBloodSpiritCost",
            };
            for (int i = 0; i < fields.Length; i++)
            {
                Assert.Contains("case " + i + ": return DouluoPlugin." + fields[i], body);
            }
            Assert.Contains("default: return DouluoPlugin.CfgStaffSpiritCallerSpiritCost", body);
            // 每档字段只在本档分支出现（null 判 + .Value 共两次）
            foreach (string f in fields) Assert.Equal(2, CountOf(body, "DouluoPlugin." + f));
            Assert.Equal(2, CountOf(body, "DouluoPlugin.CfgStaffSpiritCallerSpiritCost"));
        }

        // ============================================================
        // 六、源码锁：PatchStaffSpirit（挂点 / 只对 W10 / 不碰投射物 / 一次 1 份 / 零 catch）
        // ============================================================

        [Fact]
        public void SourceLock_StaffPatch_HooksFireProjectileBurst_AndUsesSharedVerdict()
        {
            string src = ReadSource("src", SkillSystem);
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Attack), \"FireProjectileBurst\")]\n    public static class PatchStaffSpirit", Norm(src));

            string body = StaffPatchBody();
            Assert.Contains("WeaponSpiritCostRules.ShouldChargeStaffBurst(soul.SoulId, soul.IsAwakened, soul.SoulCategory, soulbound)", body);
            Assert.Contains("ReferenceEquals(s_characterField.GetValue(__instance), p)", body);   // 本地玩家门
            Assert.Contains("HarmonyLib.AccessTools.Field(typeof(Attack), \"m_character\")", body);
            Assert.Contains("HarmonyLib.AccessTools.Field(typeof(Attack), \"m_weapon\")", body);
            Assert.Contains("int tier = SoulModels.EffectiveTier(soul);", body);
            Assert.Contains("float baseCost = SkillSystem.StaffSpiritBaseCost(tier);", body);
            // 一次 burst 恰一次 SpendSpirit、恰一次扣除（不随弹数倍增）
            Assert.Equal(1, CountOf(body, "SkillSystem.SpendSpirit("));
            Assert.Equal(1, CountOf(body, "soul.Spirit -= cost;"));
            Assert.Equal(1, CountOf(body, "soul.Save();"));
            Assert.DoesNotContain("m_projectiles", body);
            // 魂力不足：与弓弩同判据（DecideBurst）+ 拦本次出弹 + Stop
            Assert.Contains("WeaponSpiritCostRules.DecideBurst(soul.Spirit, cost)", body);
            Assert.Contains("__instance.Stop();", body);
            Assert.Contains("return false;", body);
        }

        [Fact]
        public void SourceLock_StaffPatch_IsW10Only_AndNeverTouchesProjectileOrItemType()
        {
            string body = StaffPatchBody();
            // 负锁：不碰投射物（绝不进 PatchBowSpirit 的补投射物分支口径）
            Assert.DoesNotContain("SpiritProjectilePrefab", body);
            Assert.DoesNotContain("m_attackProjectile", body);
            // 负锁：不按 itemType 判（W10 霜球杖/唤灵杖原版 itemType=22，其余 5 档=14）
            Assert.DoesNotContain("ItemType", body);
            Assert.DoesNotContain("m_itemType", body);
            // 只对 W10：class body 里不出现 W07/W08（由 Core ShouldChargeStaffBurst 单源判 W10）
            Assert.DoesNotContain("\"W07\"", body);
            Assert.DoesNotContain("\"W08\"", body);
            // 零 catch / 零 try
            Assert.DoesNotContain("catch", body);
            Assert.DoesNotContain("try", body);
        }

        [Fact]
        public void SourceLock_PatchBowSpirit_StillExcludesW10_AndReadsSplitKeys()
        {
            string body = BowSpiritBody();
            // 负锁：W10 绝不进 PatchBowSpirit（否则霜球杖/唤灵杖会走补投射物分支回落 ArrowWood）
            Assert.Contains("if (soul.SoulId != \"W07\" && soul.SoulId != \"W08\") return true;", body);
            Assert.DoesNotContain("\"W10\"", body);
            // W10 必须在补投射物分支之前被挡下
            int gate = body.IndexOf("if (soul.SoulId != \"W07\" && soul.SoulId != \"W08\") return true;", StringComparison.Ordinal);
            int proj = body.IndexOf("SkillSystem.SpiritProjectilePrefab(", StringComparison.Ordinal);
            Assert.True(gate > 0 && proj > gate, "W07/W08 门必须在 SpiritProjectilePrefab 之前：gate=" + gate + " proj=" + proj);
            // 弓读旧键、弩读新键
            Assert.Contains("soul.SoulId == \"W08\"", body);
            Assert.Equal(2, CountOf(body, "DouluoPlugin.CfgCrossbowSpiritCost"));   // null 判 + .Value
            Assert.Equal(2, CountOf(body, "DouluoPlugin.CfgBowSpiritCost"));
            Assert.Contains("WeaponSpiritCostRules.DefaultCrossbowCost", body);
            Assert.Contains("WeaponSpiritCostRules.DefaultBowCost", body);
            // 既有行为不变：0.12s 去重窗 + 共用 DecideBurst 判据
            Assert.Contains("Time.time - s_lastChargeTime > 0.12f", body);
            Assert.Contains("WeaponSpiritCostRules.DecideBurst(soul.Spirit, cost)", body);
            // 既有魂绑门原句不动
            Assert.Contains("if (weapon.m_customData == null || !weapon.m_customData.ContainsKey(\"dd_soulbound\")) return true;", body);
        }

        [Fact]
        public void SourceLock_ClearAttackEitr_StillAppliedToW10()
        {
            string src = Norm(ReadSource("src", SkillSystem));
            Assert.Contains("private static void ClearAttackEitr(Attack atk)", src);
            Assert.Contains("atk.m_attackEitr = 0f;", src);
            Assert.Contains("atk.m_attackEitrAdd = 0f;", src);
            Assert.Contains("atk.m_drawEitrDrain = 0f;", src);
            Assert.Contains("atk.m_reloadEitrDrain = 0f;", src);
            Assert.Contains("ClearAttackEitr(sd.m_attack);", src);
            Assert.Contains("ClearAttackEitr(sd.m_secondaryAttack);", src);
        }

        [Fact]
        public void CoreRulesFile_IsZeroUnity_AndZeroCatch()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", CoreRules));
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("catch", core);
            Assert.DoesNotContain("\"dd_", core);
        }

        // ============================================================
        // 工具
        // ============================================================

        private static string StaffPatchBody()
        {
            string block = SourceLockKit.ExtractBracedBlockAfter(ReadSource("src", SkillSystem),
                "public static class PatchStaffSpirit", "类块 PatchStaffSpirit");
            string stripped = SourceLockKit.StripComments(block);
            // 类级字段也算（AssertTools 缓存）——直接返回整个类块（已剥注释、已含字段与方法）
            return stripped;
        }

        private static string BowSpiritBody()
        {
            string block = SourceLockKit.ExtractBracedBlockAfter(ReadSource("src", SkillSystem),
                "public static class PatchBowSpirit", "类块 PatchBowSpirit");
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(block, "static bool Prefix(Attack __instance)"));
        }

        private static string Norm(string s)
        {
            return (s ?? "").Replace("\r\n", "\n");
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
