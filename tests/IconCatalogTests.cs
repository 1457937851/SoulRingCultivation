using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 自绘物品图标 14 键唯一真源与 IconKeyRules 映射/校验（M4 工单 09 + 魂环 1 键扩展
    // + 2026-12-16 HUD buff 图标 57 键扩展 ⇒ 71 键）。
    // 纯 Core 无 Unity 引用，可离线跑；键顺序与门禁互审、回归断言强绑定。
    public sealed class IconCatalogTests
    {
        // 2026-12-16：唯一真源 14 → 71 键。既有 14 键顺序一字不动，尾部按 spec §3 追加 57 键
        // （46 属性 buff_* → 6 SE se_* → 5 机制 mech_*）。本条仍是逐字逐序全等锁（不放宽）。
        [Fact]
        public void IconKeys_HasExactlySeventyOneKeys_InFixedOrder()
        {
            Assert.Equal(new[]
            {
                "bone_head", "bone_torso", "bone_left_hand", "bone_right_hand",
                "bone_left_foot", "bone_right_foot", "bottle_once", "bottle_reusable",
                "ring",
                "food_meal_blood_sausage", "food_meal_stamina_pastry", "food_meal_spirit_stew",
                "food_elixir_burst_elixir", "food_elixir_fury_drink",
                "buff_damage", "buff_crit_chance", "buff_crit_damage",
                "buff_attack_speed", "buff_move_speed", "buff_armor",
                "buff_phys_res", "buff_elem_res", "buff_all_res",
                "buff_block_value", "buff_lifesteal", "buff_spirit_max",
                "buff_cooldown", "buff_next_attack", "buff_parry",
                "buff_counter", "buff_shield_hp", "buff_build_cost",
                "buff_max_hp", "buff_hp_regen", "buff_spirit_regen",
                "buff_fire_res", "buff_frost_res", "buff_lightning_res",
                "buff_poison_res", "buff_stamina_max", "buff_stamina_regen",
                "buff_stamina_cost", "buff_carry_weight", "buff_swim_speed",
                "buff_stagger", "buff_knockback", "buff_affinity_gain",
                "buff_block_reduce", "buff_fall_reduce", "buff_death_ward",
                "buff_spirit_cost", "buff_damage_taken", "buff_reflect",
                "buff_knockback_immune", "buff_life_shield", "buff_attack_interval",
                "buff_block_stun", "buff_hit_immune", "buff_ore_weight",
                "buff_damage_convert",
                "se_self_speed", "se_slow", "se_sword_field",
                "se_debuff", "se_food", "se_food_elixir",
                "mech_stun", "mech_reveal", "mech_overheat",
                "mech_movelock", "mech_dehydrate"
            }, IconCatalog.IconKeys);
        }

        // 2026-12-16：71 键每一个都要有 `data/Icons/<key>.png`（128×128 PNG 魔数校验），且目录里恰好 71 张 png
        // （14 张旧物品图保持不动 + 57 张新白剪影图）。
        [Fact]
        public void IconKeys_AllHavePngFiles_AndIconsDirHasExactlySeventyOnePngs()
        {
            string iconsDir = System.IO.Path.Combine(RepoRoot(), "data", "Icons");
            Assert.True(System.IO.Directory.Exists(iconsDir), "缺少 data/Icons 目录: " + iconsDir);

            var catalogSet = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            foreach (string key in IconCatalog.IconKeys)
            {
                Assert.True(catalogSet.Add(key), "图标键重复: " + key);
                string file = System.IO.Path.Combine(iconsDir, key + ".png");
                Assert.True(System.IO.File.Exists(file), "缺少图标文件: " + file);
                byte[] head = new byte[8];
                using (var fs = System.IO.File.OpenRead(file))
                {
                    Assert.Equal(8, fs.Read(head, 0, 8));
                }
                // PNG 魔数 89 50 4E 47 0D 0A 1A 0A
                Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head);
            }

            string[] pngs = System.IO.Directory.GetFiles(iconsDir, "*.png");
            Assert.Equal(71, pngs.Length);
            Assert.Equal(71, IconCatalog.IconKeys.Length);
            foreach (string p in pngs)
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(p);
                Assert.Contains(name, catalogSet);   // 目录里不许有「不在真源清单里」的游离 png
            }
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }

        [Fact]
        public void IconKeys_AreDistinctTrimmedLowercaseAndValid()
        {
            var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            foreach (string key in IconCatalog.IconKeys)
            {
                Assert.True(seen.Add(key), "图标键重复: " + key);
                Assert.Equal(key, key.Trim());
                Assert.Equal(key, key.ToLowerInvariant());
                Assert.True(IconKeyRules.IsValidKey(key), "图标键不合法: " + key);
            }
        }

        [Fact]
        public void BoneIconKey_MapsAllSixSlots()
        {
            Assert.Equal("bone_head", IconKeyRules.BoneIconKey("head"));
            Assert.Equal("bone_torso", IconKeyRules.BoneIconKey("torso"));
            Assert.Equal("bone_left_hand", IconKeyRules.BoneIconKey("armL"));
            Assert.Equal("bone_right_hand", IconKeyRules.BoneIconKey("armR"));
            Assert.Equal("bone_left_foot", IconKeyRules.BoneIconKey("legL"));
            Assert.Equal("bone_right_foot", IconKeyRules.BoneIconKey("legR"));

            Assert.Null(IconKeyRules.BoneIconKey("unknown"));
            Assert.Null(IconKeyRules.BoneIconKey(null));
        }

        [Fact]
        public void BottleIconKey_MapsTwoBottleKinds()
        {
            Assert.Equal("bottle_once", IconKeyRules.BottleIconKey("RingBottle"));
            Assert.Equal("bottle_reusable", IconKeyRules.BottleIconKey("RingStorage"));
            Assert.Null(IconKeyRules.BottleIconKey("Ring"));
            Assert.Null(IconKeyRules.BottleIconKey(null));
        }

        [Fact]
        public void IsValidKey_RejectsTraversalUppercaseEmptyAndTooLong()
        {
            Assert.False(IconKeyRules.IsValidKey("../etc/passwd"));
            Assert.False(IconKeyRules.IsValidKey("bone_head/../x"));
            Assert.False(IconKeyRules.IsValidKey("Bone_Head"));
            Assert.False(IconKeyRules.IsValidKey("BONE_HEAD"));
            Assert.False(IconKeyRules.IsValidKey(""));
            Assert.False(IconKeyRules.IsValidKey(null));
            Assert.False(IconKeyRules.IsValidKey("a b"));
            Assert.False(IconKeyRules.IsValidKey(new string('a', 65)));

            Assert.True(IconKeyRules.IsValidKey("bone_head"));
            Assert.True(IconKeyRules.IsValidKey("bottle_once"));
            Assert.True(IconKeyRules.IsValidKey("food_meal_blood_sausage"));
            Assert.True(IconKeyRules.IsValidKey(new string('a', 64)));
        }

        [Fact]
        public void RelativePath_JoinsIconsSubdir_AndNullsForInvalid()
        {
            Assert.Equal("Icons/bone_head.png", IconKeyRules.RelativePath("bone_head"));
            Assert.Equal("Icons/bottle_reusable.png", IconKeyRules.RelativePath("bottle_reusable"));
            Assert.Null(IconKeyRules.RelativePath("../x"));
            Assert.Null(IconKeyRules.RelativePath(""));
            Assert.Null(IconKeyRules.RelativePath(null));
        }

        [Fact]
        public void FoodIconKey_NormalizesTrackAndIdToLowercase()
        {
            Assert.Equal("food_meal_blood_sausage", IconKeyRules.FoodIconKey("Meal", "blood_sausage"));
            Assert.Equal("food_elixir_burst_elixir", IconKeyRules.FoodIconKey("Elixir", "burst_elixir"));
            Assert.Equal("food__", IconKeyRules.FoodIconKey(null, null));
        }
    }
}
