using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 魂骨特殊增益定义
    // 预留：以后不同怪物掉落的魂骨可以带不同特殊效果；数值随年份提升
    public class BoneSpecialDef
    {
        public string Id;      // fire / frost / lightning / poison / blood / iron / soul / wind
        public string Name;    // 烈焰、寒霜……
        public string NameEn;  // Flame, Frost ...
        public string Stat;    // firedmg / frostdmg / lightningdmg / poisondmg / lifesteal / resall / spirit / movespeed
        public float Base;     // 基础数值
        public string Hex;     // 显示颜色
    }

    public static partial class BoneSpecial
    {
        public const string AffixKey = "dd_bone_affix";   // 魂骨物品 customData：特殊增益 id（逗号分隔）
        public const string SourceKey = "dd_bone_src";    // 魂骨物品 customData：掉落来源怪物名

        private static List<BoneSpecialDef> s_all;

        public static List<BoneSpecialDef> All { get { return s_all != null ? s_all : (s_all = Build()); } }

        private static List<BoneSpecialDef> Build()
        {
            var l = new List<BoneSpecialDef>();
            Add(l, "fire", "烈焰", "Flame", "firedmg", 6f, "#FF8A4C");
            Add(l, "frost", "寒霜", "Frost", "frostdmg", 6f, "#7CC8FF");
            Add(l, "lightning", "雷霆", "Thunder", "lightningdmg", 6f, "#FFE66B");
            Add(l, "poison", "剧毒", "Venom", "poisondmg", 6f, "#8BE07A");
            Add(l, "blood", "嗜血", "Bloodthirst", "lifesteal", 3f, "#E0607A");
            Add(l, "iron", "铁壁", "Iron Wall", "resall", 4f, "#C9C2B0");
            Add(l, "soul", "灵韵", "Soul Grace", "spirit", 12f, "#B48CE6");
            Add(l, "wind", "疾风", "Gale", "movespeed", 4f, "#9BE0C5");
            return l;
        }

        private static void Add(List<BoneSpecialDef> l, string id, string name, string stat, float baseValue, string hex)
        {
            Add(l, id, name, name, stat, baseValue, hex);
        }

        private static void Add(List<BoneSpecialDef> l, string id, string name, string nameEn, string stat, float baseValue, string hex)
        {
            var d = new BoneSpecialDef();
            d.Id = id; d.Name = name; d.NameEn = nameEn; d.Stat = stat; d.Base = baseValue; d.Hex = hex;
            l.Add(d);
        }

        public static string NameOf(BoneSpecialDef d)
        {
            if (d == null) return "";
            return (L.UseEnglish && !string.IsNullOrEmpty(d.NameEn)) ? d.NameEn : d.Name;
        }

        public static BoneSpecialDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var all = All;
            for (int i = 0; i < all.Count; i++) if (all[i].Id == id) return all[i];
            return null;
        }

        // 数值随年份增长：0 年 = 基础值，5 万年 = 2 倍，5 万年及以上统一封顶 2.0 倍
        public static float Value(BoneSpecialDef def, int year)
        {
            if (def == null) return 0f;
            float mul = 1f + Math.Clamp(year, 0, 50000) / 50000f;
            return def.Base * mul;
        }

        // 根据怪物名 + 年份随机一个特殊增益（注入 RNG 以便离线测试）
        public static string Roll(string monsterName, int year, Func<int, int> nextInt)
        {
            var all = All;
            string id = null;
            string mn = monsterName == null ? "" : monsterName.ToLowerInvariant();
            if (mn.Contains("surtling") || mn.Contains("charred") || mn.Contains("dragon") || mn.Contains("fader")) id = "fire";
            else if (mn.Contains("wolf") || mn.Contains("fenring") || mn.Contains("drake") || mn.Contains("frost") || mn.Contains("ulv")) id = "frost";
            else if (mn.Contains("deathsquito") || mn.Contains("tick") || mn.Contains("gjall") || mn.Contains("volture")) id = "lightning";
            else if (mn.Contains("blob") || mn.Contains("leech") || mn.Contains("serpent") || mn.Contains("bonemaw") || mn.Contains("shaman")) id = "poison";
            else if (mn.Contains("bat") || mn.Contains("ghost") || mn.Contains("seeker")) id = "blood";
            else if (mn.Contains("golem") || mn.Contains("troll") || mn.Contains("lox") || mn.Contains("bear") || mn.Contains("unbjorn")) id = "iron";
            else if (mn.Contains("skeleton") || mn.Contains("wraith") || mn.Contains("gd_king") || mn.Contains("bonemass")) id = "soul";
            else if (mn.Contains("hare") || mn.Contains("deer") || mn.Contains("neck") || mn.Contains("boar") || mn.Contains("eikthyr")) id = "wind";
            if (id == null)
            {
                if (nextInt == null) throw new ArgumentNullException(nameof(nextInt));
                int idx = Math.Clamp(nextInt(all.Count), 0, all.Count - 1);
                id = all[idx].Id;
            }
            return id;
        }

        // 面板/HUD 显示：烈焰 火伤+6% +6（元素词条＝百分比放大 + 定值追加两者都有，2026-12-29 尘拍板）/ 嗜血 吸血+3% / 灵韵 魂力+12
        public static string Display(string id, int year)
        {
            var d = Get(id);
            if (d == null) return "";
            float v = Value(d, year);
            bool en = L.UseEnglish;
            string amount;
            switch (d.Stat)
            {
                case "lifesteal": amount = (en ? "Lifesteal+" : "吸血+") + v.ToString("0.0") + "%"; break;
                case "spirit": amount = (en ? "Spirit+" : "魂力+") + v.ToString("0"); break;
                case "resall": amount = (en ? "All Res+" : "全抗+") + v.ToString("0") + "%"; break;
                case "movespeed": amount = (en ? "Move+" : "移速+") + v.ToString("0") + "%"; break;
                case "firedmg": amount = (en ? "Fire DMG+" : "火伤+") + v.ToString("0") + "% +" + v.ToString("0"); break;
                case "frostdmg": amount = (en ? "Frost DMG+" : "冰伤+") + v.ToString("0") + "% +" + v.ToString("0"); break;
                case "lightningdmg": amount = (en ? "Lightning DMG+" : "雷伤+") + v.ToString("0") + "% +" + v.ToString("0"); break;
                case "poisondmg": amount = (en ? "Poison DMG+" : "毒伤+") + v.ToString("0") + "% +" + v.ToString("0"); break;
                default: amount = "+" + v.ToString("0"); break;
            }
            return NameOf(d) + " " + amount;
        }

        public static string Display(string id)
        {
            return Display(id, 0);
        }

        // 魂骨上所有特殊增益的显示串（逗号分隔的 id）
        public static string DisplayCsv(string ids, int year)
        {
            if (string.IsNullOrEmpty(ids)) return "";
            var parts = ids.Split(',');
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                string s = Display(parts[i], year);
                if (s.Length == 0) continue;
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append(s);
            }
            return sb.ToString();
        }

        public static string DisplayCsv(string ids)
        {
            return DisplayCsv(ids, 0);
        }
    }
}
