using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 器武魂：先随机类型，再随机「基础模型」；模型决定初始档位与显示名
    public static partial class SoulModels
    {
        // 与 SkillSystem.WeaponTiers / ArmorTiers 的 prefab 顺序一一对应
        private static readonly Dictionary<string, string[]> ZhNames = new Dictionary<string, string[]>
        {
            { "W01", new[] { "木剑", "青铜剑", "铁剑", "银剑", "黑金属剑", "迷雾行者", "迷雾剑", "金剑" } },
            { "W02", new[] { "石斧", "木斧", "燧石斧", "青铜斧", "铁斧", "黑金属斧", "巨人克星", "狂战士斧", "金斧" } },
            { "W03", new[] { "木锤", "青铜锤", "铁锤", "银锤", "针锤", "长老锤", "金锤" } },
            { "W04", new[] { "燧石枪", "木枪", "青铜枪", "古树皮枪", "狼牙枪", "甲壳枪", "裂魂枪", "金枪" } },
            { "W05", new[] { "木戟", "青铜戟", "铁戟", "黑金属戟", "迷雾戟", "金戟" } },
            { "W06", new[] { "木匕首", "燧石匕首", "铜匕首", "银匕首", "黑金属匕首", "狼牙双匕", "甲壳匕首", "金匕首" } },
            { "W07", new[] { "粗弓", "细木弓", "猎户弓", "尸鬼之牙", "断脊", "灰烬之牙", "金弓" } },
            { "W08", new[] { "强弩", "开膛弩", "金弩" } },
            { "W10", new[] { "火球杖", "冰锥杖", "雷电杖", "集束杖", "霜球杖", "雷血杖", "唤灵杖" } },
            { "W11", new[] { "皮革盔", "青铜盔", "铁盔", "德雷克盔", "板甲盔", "甲壳盔", "火金属盔", "深北重盔" } },
            { "W12", new[] { "皮革胸甲", "青铜胸甲", "铁胸甲", "狼皮胸甲", "板甲胸甲", "甲壳胸甲", "火金属胸甲", "深北重甲" } },
            { "W13", new[] { "皮革腿甲", "青铜腿甲", "铁腿甲", "狼皮腿甲", "板甲腿甲", "甲壳腿甲", "火金属腿甲", "深北重腿" } },
            { "W15", new[] { "石镐", "鹿角镐", "青铜镐", "铁镐", "黑金属镐" } },
            { "W16", new[] { "工具锤" } },
            { "W17", new[] { "耙" } },
            { "W18", new[] { "木盾", "铁箍盾", "青铜圆盾", "骨塔盾", "铁圆盾", "铁塔盾", "银盾", "黑金属盾", "黑金属塔盾", "蛇鳞盾", "甲壳盾", "甲壳圆盾", "火金属盾", "金盾" } },
            { "W19", new[] { "木巨剑", "克罗姆", "斩首者", "金巨剑" } },
            { "W20", new[] { "木战斧", "战斧", "水晶战斧", "黑金属战斧", "碎颅者", "金战斧" } },
            { "W21", new[] { "木巨锤", "鹿角巨锤", "铁巨锤", "灭世者", "金巨锤" } },
            // 第 56 武魂：食物系器武魂「灵肴鼎」沿用原版酒杯外观，只一档（不分品阶）
            { "W22", new[] { "灵肴鼎" } },
        };

        public static int Count(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return 0;
            string[] arr;
            if (ZhNames.TryGetValue(soulId, out arr)) return arr.Length;
            return 0;
        }

        public static string[] Names(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            string[] arr;
            if (ZhNames.TryGetValue(soulId, out arr)) return arr;
            return null;
        }

        public static string NameAt(string soulId, int tier)
        {
            var arr = Names(soulId);
            if (arr == null || arr.Length == 0) return null;
            return arr[Math.Clamp(tier, 0, arr.Length - 1)];
        }

        public static int RollModelTier(string soulId, Func<int, int> nextInt)
        {
            int n = Count(soulId);
            if (n <= 1) return 0;
            if (nextInt == null) throw new ArgumentNullException(nameof(nextInt));
            return Math.Clamp(nextInt(n), 0, n - 1);
        }

        public static int EffectiveTier(string soulId, int modelTier)
        {
            int n = Count(soulId);
            if (n <= 1) return 0;
            return Math.Clamp(modelTier, 0, n - 1);
        }

        public static string CurrentName(string soulId, int modelTier, string fallbackName)
        {
            int tier = EffectiveTier(soulId, modelTier);
            string name = NameAt(soulId, tier);
            return string.IsNullOrEmpty(name) ? (fallbackName ?? "") : name;
        }

        public static string ResolveSoulName(string soulId, string soulCategory, int modelTier, string notAwakenedLabel = "未觉醒")
        {
            if (string.IsNullOrEmpty(soulId)) return notAwakenedLabel ?? "未觉醒";
            var def = WuhunData.ById(soulId);
            string baseName = def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : soulId;
            bool isWeapon = soulCategory == "weapon" || (string.IsNullOrEmpty(soulCategory) && def != null && def.Category == "weapon");
            if (isWeapon) return CurrentName(soulId, modelTier, baseName);
            return baseName;
        }
    }
}
