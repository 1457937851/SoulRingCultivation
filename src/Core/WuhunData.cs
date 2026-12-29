using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    public class WuhunDef
    {
        public string Id;
        public string Category; // weapon / beast / boss
        public string Name;
        public string Alias;
        public bool TwoHanded;
        public float BasePanelMult; // 面板基伤倍率（data/wuhun.csv: base_panel_mult，双手 1.35）
        public float GrowthMult;    // 每级成长倍率（data/wuhun.csv: growth_mult，双手 1.25）
        public string TintRgb;      // 染色（data/wuhun.csv: tint_rgb，#RRGGBB；beast/boss = 附体染色，weapon = 真身武器光膜色；皆可留空回落默认暖沙色）
        public string FormKit;      // 附体局部形态套件（data/wuhun.csv: form_kit，仅 beast/boss 非空）
        public string Profile;      // M5-01：玩法定位剖面（data/wuhun.csv: profile，仅 beast/boss 非空）
        public string TriSpeed;     // 三维倾向·速度（高/中/低，仅 beast/boss 非空）
        public string TriAtkSpd;    // 三维倾向·攻速（高/中/低，仅 beast/boss 非空）
        public string TriArmor;     // 三维倾向·护甲（高/中/低，仅 beast/boss 非空）
        public string WeaknessProfile; // 虚弱定位（敏攻/坦克/飞行/毒虫/法伤/特殊，仅 beast/boss 非空）

        // 兼容旧签名（7 参）：M4-02 之前的外部调用与旧测试继续可用，新列缺省为空串
        public WuhunDef(string id, string category, string name, string alias, int twoHanded, float basePanelMult, float growthMult)
            : this(id, category, name, alias, twoHanded, basePanelMult, growthMult, "", "")
        {
        }

        // 兼容旧签名（9 参）：M4-02 的调用方继续可用，M5 新增 5 列缺省为空串
        public WuhunDef(string id, string category, string name, string alias, int twoHanded, float basePanelMult, float growthMult, string tintRgb, string formKit)
            : this(id, category, name, alias, twoHanded, basePanelMult, growthMult, tintRgb, formKit, "", "", "", "", "")
        {
        }

        public WuhunDef(string id, string category, string name, string alias, int twoHanded, float basePanelMult, float growthMult, string tintRgb, string formKit, string profile, string triSpeed, string triAtkSpd, string triArmor, string weaknessProfile)
        {
            Id = id;
            Category = category;
            Name = name;
            Alias = alias == null ? "" : alias;
            TwoHanded = twoHanded == 1;
            BasePanelMult = basePanelMult > 0f ? basePanelMult : 1f;
            GrowthMult = growthMult > 0f ? growthMult : 1f;
            TintRgb = tintRgb == null ? "" : tintRgb;
            FormKit = formKit == null ? "" : formKit;
            Profile = profile == null ? "" : profile;
            TriSpeed = triSpeed == null ? "" : triSpeed;
            TriAtkSpd = triAtkSpd == null ? "" : triAtkSpd;
            TriArmor = triArmor == null ? "" : triArmor;
            WeaknessProfile = weaknessProfile == null ? "" : weaknessProfile;
        }
    }

    public static partial class WuhunData
    {
        public static List<WuhunDef> All = new List<WuhunDef>();

        // 线程安全（封板微修）：双检锁 + volatile。
        // 旧实现先置 s_loaded=true 再 Clear()→AddRange()，xUnit 并行跑多个测试类时，
        // 另一线程恰在窗口内 ById 读到空表→回落 ID（SoulModelsTests.ResolveSoulName B01 偶发假红）。
        // 现在「加载完成前」其他线程读不到 s_loaded==true，且 volatile 保证先于置位的写全部可见。
        private static readonly object s_lock = new object();
        private static volatile bool s_loaded;

        // 内嵌兜底表（与 data/wuhun.csv 的 56 个武魂 ID、two_handed、base_panel_mult、growth_mult、
        // tint_rgb（truebody-glow 波起器武魂也有个性色）、form_kit 及 M5-01 新增 5 列
        // profile/tri_speed/tri_atkspd/tri_armor/weakness_profile 逐字一致）
        public static readonly WuhunDef[] Embedded = new WuhunDef[]
        {
            new WuhunDef("W01", "weapon", "剑", "", 0, 1.00f, 1.00f, "#7FD4FF", "", "", "", "", "", ""),
            new WuhunDef("W02", "weapon", "斧", "", 0, 1.00f, 1.00f, "#FF9A3D", "", "", "", "", "", ""),
            new WuhunDef("W03", "weapon", "锤", "", 0, 1.00f, 1.00f, "#FFC94D", "", "", "", "", "", ""),
            new WuhunDef("W04", "weapon", "长枪", "", 0, 1.00f, 1.00f, "#C0D8FF", "", "", "", "", "", ""),
            new WuhunDef("W05", "weapon", "战戟", "", 0, 1.00f, 1.00f, "#9FB8FF", "", "", "", "", "", ""),
            new WuhunDef("W06", "weapon", "匕首", "", 0, 1.00f, 1.00f, "#AEEFC4", "", "", "", "", "", ""),
            new WuhunDef("W07", "weapon", "弓", "", 0, 1.00f, 1.00f, "#A8E6A1", "", "", "", "", "", ""),
            new WuhunDef("W08", "weapon", "弩", "", 0, 1.00f, 1.00f, "#D9C07F", "", "", "", "", "", ""),
            new WuhunDef("W10", "weapon", "法杖", "", 0, 1.00f, 1.00f, "#C79BFF", "", "", "", "", "", ""),
            new WuhunDef("W11", "weapon", "头盔", "", 0, 1.00f, 1.00f, "#B8C4D9", "", "", "", "", "", ""),
            new WuhunDef("W12", "weapon", "胸甲", "", 0, 1.00f, 1.00f, "#A9B8C9", "", "", "", "", "", ""),
            new WuhunDef("W13", "weapon", "裤腿", "", 0, 1.00f, 1.00f, "#9AA9BA", "", "", "", "", "", ""),
            new WuhunDef("W15", "weapon", "碎岩镐", "", 0, 1.00f, 1.00f, "#D98E4A", "", "", "", "", "", ""),
            new WuhunDef("W16", "weapon", "天工锤", "", 0, 1.00f, 1.00f, "#FFD98C", "", "", "", "", "", ""),
            new WuhunDef("W17", "weapon", "丰饶耙", "", 0, 1.00f, 1.00f, "#8FD97F", "", "", "", "", "", ""),
            new WuhunDef("W18", "weapon", "盾", "", 0, 1.00f, 1.00f, "#7FA8FF", "", "", "", "", "", ""),
            // ADR-0007 双手口径：base 1.35× / growth 1.25×（与 data/wuhun.csv、
            // FourCsvValidator.TwoHandedBasePanelMult / TwoHandedGrowthMult 逐字对齐）。
            // alias 与 CSV 逐字一致（含「新增，」前缀，Standards N1 补漏）。
            new WuhunDef("W19", "weapon", "双手剑", "新增，技能池复用单手剑", 1, 1.35f, 1.25f, "#6FB8E6", "", "", "", "", "", ""),
            new WuhunDef("W20", "weapon", "双手斧", "新增，技能池复用单手斧", 1, 1.35f, 1.25f, "#E5822B", "", "", "", "", "", ""),
            new WuhunDef("W21", "weapon", "双手锤", "新增，技能池复用单手锤", 1, 1.35f, 1.25f, "#E0A93A", "", "", "", "", "", ""),
            // 第 56 武魂：食物系器武魂，原版酒杯（Tankard）外观，零普攻/零格挡，留包即可施法
            new WuhunDef("W22", "weapon", "灵肴鼎", "酒杯", 0, 1.00f, 1.00f, "#FFB37F", "", "", "", "", "", ""),
            new WuhunDef("B01", "beast", "疾风狼", "", 0, 1.00f, 1.00f, "#F28C73", "canine", "敏攻", "高", "高", "低", "敏攻"),
            new WuhunDef("B02", "beast", "大地熊", "", 0, 1.00f, 1.00f, "#F28C73", "ursine", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B03", "beast", "獠牙野猪", "", 0, 1.00f, 1.00f, "#F28C73", "boar", "敏攻冲锋", "高", "中", "中", "敏攻"),
            new WuhunDef("B04", "beast", "灵鹿", "", 0, 1.00f, 1.00f, "#F28C73", "cervid", "特殊机动", "高", "低", "低", "特殊"),
            new WuhunDef("B05", "beast", "霜龙", "", 0, 1.00f, 1.00f, "#8CD9FF", "drake_whelp", "法伤AOE", "中", "中", "中", "飞行"),
            new WuhunDef("B06", "beast", "深海蛇", "", 0, 1.00f, 1.00f, "#80FF80", "serpent", "毒虫", "中", "中", "低", "毒虫"),
            new WuhunDef("B07", "beast", "铁背牦牛", "", 0, 1.00f, 1.00f, "#CCB89E", "bovine", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B08", "beast", "山岳巨魔", "", 0, 1.00f, 1.00f, "#CCB89E", "brute_moss", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B09", "beast", "灰矮人", "", 0, 1.00f, 1.00f, "#F28C73", "sylvan_bark", "法伤", "中", "中", "低", "法伤"),
            new WuhunDef("B10", "beast", "白骨", "", 0, 1.00f, 1.00f, "#F28C73", "undead_skull", "敏攻", "中", "中", "中", "敏攻"),
            new WuhunDef("B11", "beast", "石魔哥伦", "", 0, 1.00f, 1.00f, "#CCB89E", "rock", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B12", "beast", "血蚊", "", 0, 1.00f, 1.00f, "#F28C73", "insect_sting", "敏攻", "高", "高", "低", "敏攻"),
            new WuhunDef("B13", "beast", "夜蝠", "", 0, 1.00f, 1.00f, "#F28C73", "winged_bat", "特殊飞行", "高", "中", "低", "飞行"),
            new WuhunDef("B14", "beast", "怨灵", "", 0, 1.00f, 1.00f, "#8CD9FF", "spectral", "法伤", "中", "中", "低", "法伤"),
            new WuhunDef("B15", "beast", "剧毒史莱姆", "", 0, 1.00f, 1.00f, "#80FF80", "ooze", "毒虫", "低", "低", "中", "毒虫"),
            new WuhunDef("B16", "beast", "邪蛛探索者", "", 0, 1.00f, 1.00f, "#F28C73", "insect_arachnid", "敏攻穿刺", "高", "高", "低", "敏攻"),
            new WuhunDef("B17", "beast", "冰霜巨魔", "", 0, 1.00f, 1.00f, "#8CD9FF", "brute_frost", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B18", "beast", "芬里", "Fenring", 0, 1.00f, 1.00f, "#F28C73", "canine_mane", "敏攻", "高", "高", "低", "敏攻"),
            new WuhunDef("B19", "beast", "灰烬刚鬣", "Asksvin", 0, 1.00f, 1.00f, "#FF8C40", "boar_ash", "火冲锋", "高", "中", "中", "敏攻"),
            new WuhunDef("B20", "beast", "壁虱后", "Gjall", 0, 1.00f, 1.00f, "#80FF80", "insect_queen", "坦克", "低", "低", "中", "毒虫"),
            new WuhunDef("B21", "beast", "壁虱幼虫", "Tick", 0, 1.00f, 1.00f, "#F28C73", "insect_small", "毒虫", "中", "高", "低", "毒虫"),
            new WuhunDef("B22", "beast", "矮人", "Dverger", 0, 1.00f, 1.00f, "#F28C73", "dvergr", "法伤", "中", "中", "中", "法伤"),
            new WuhunDef("B23", "beast", "骨骺蛟龙", "BonemawSerpent", 0, 1.00f, 1.00f, "#80FF80", "serpent_bone", "毒虫", "中", "中", "中", "毒虫"),
            new WuhunDef("B24", "beast", "厄妖", "Elaking", 0, 1.00f, 1.00f, "#8CD9FF", "brute_frost_elaking", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B25", "beast", "恶骨", "Unbjorn", 0, 1.00f, 1.00f, "#FF8C40", "ursine_undead", "坦克", "中", "低", "高", "坦克"),
            new WuhunDef("B26", "beast", "灰烬之鹫", "Volture", 0, 1.00f, 1.00f, "#FF8C40", "avian", "特殊飞行", "高", "中", "低", "飞行"),
            new WuhunDef("B27", "beast", "灰巨人", "Barka", 0, 1.00f, 1.00f, "#CCB89E", "rock_bark", "坦克", "低", "低", "高", "坦克"),
            new WuhunDef("B28", "beast", "灰烬僵尸", "Charred", 0, 1.00f, 1.00f, "#FF8C40", "undead_charred", "坦克", "中", "低", "高", "坦克"),
            new WuhunDef("S01", "boss", "赤血灵鹿", "Eikthyr", 0, 1.00f, 1.00f, "#FF5952", "boss_stag", "Boss敏攻", "高", "高", "中", "敏攻"),
            new WuhunDef("S02", "boss", "古树长老", "The Elder", 0, 1.00f, 1.00f, "#8CD973", "boss_tree", "Boss坦克", "低", "低", "高", "坦克"),
            new WuhunDef("S03", "boss", "邪骨恶灵", "Bonemass", 0, 1.00f, 1.00f, "#73F28C", "boss_ooze", "Boss坦克", "低", "低", "高", "坦克"),
            new WuhunDef("S04", "boss", "冰霜龙母", "Moder", 0, 1.00f, 1.00f, "#99D9FF", "boss_drake_frost", "Boss飞行", "中", "中", "中", "飞行"),
            new WuhunDef("S05", "boss", "亚格鲁斯", "Yagluth", 0, 1.00f, 1.00f, "#FF9933", "boss_king", "Boss法伤", "中", "中", "中", "法伤"),
            new WuhunDef("S06", "boss", "蜂后", "SeekerQueen", 0, 1.00f, 1.00f, "#8CFFD9", "boss_queen", "Boss敏攻穿刺", "中", "中", "中", "敏攻"),
            new WuhunDef("S07", "boss", "青焰龙王", "Fader", 0, 1.00f, 1.00f, "#73BFFF", "boss_drake_fire", "Boss法伤", "中", "中", "中", "法伤"),
            new WuhunDef("S08", "boss", "冰霜之王", "Jotnar", 0, 1.00f, 1.00f, "#D9EBFF", "boss_jotun", "Boss坦克", "低", "低", "高", "坦克"),
        };

        static partial void LoadFromHostCsv();

        public static void EnsureLoaded()
        {
            if (s_loaded) return;
            lock (s_lock)
            {
                if (s_loaded) return;
                All.Clear();
                All.AddRange(Embedded);
                LoadFromHostCsv();
                s_loaded = true;
            }
        }

        public static List<WuhunDef> ParseCsvLines(IEnumerable<string> lines)
        {
            var loaded = new List<WuhunDef>();
            if (lines == null) return loaded;
            foreach (var raw in lines)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("wuhun_id", StringComparison.Ordinal))
                    continue;
                // 工单 12：data/wuhun.csv 已与四表统一为 `|` 分隔（UTF-8 无 BOM + LF），
                // 旧的 `,` 逗号回落分支已删除，严格按 `|` 解析；含逗号的行（如旧格式/错表）按列数不足直接跳过。
                var parts = line.Split('|');
                if (parts.Length < 4) continue;
                int th = 0;
                if (parts.Length > 4)
                    int.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out th);
                float baseMult = 1f, growMult = 1f;
                if (parts.Length > 5) baseMult = ParseMult(parts[5], 1f);
                if (parts.Length > 6) growMult = ParseMult(parts[6], 1f);
                // M4-02 切片 A1：9 列新表的 tint_rgb / form_kit；旧 7 列输入容错为空串（不炸不静默失败）
                string tintRgb = parts.Length > 7 ? parts[7].Trim() : "";
                string formKit = parts.Length > 8 ? parts[8].Trim() : "";
                // M5-01 切片 1a：14 列新表的 profile/tri_*/weakness_profile；旧 9/7 列输入容错为空串
                string profile = parts.Length > 9 ? parts[9].Trim() : "";
                string triSpeed = parts.Length > 10 ? parts[10].Trim() : "";
                string triAtkSpd = parts.Length > 11 ? parts[11].Trim() : "";
                string triArmor = parts.Length > 12 ? parts[12].Trim() : "";
                string weaknessProfile = parts.Length > 13 ? parts[13].Trim() : "";
                loaded.Add(new WuhunDef(parts[0].Trim(), parts[1].Trim(), parts[2].Trim(), parts[3].Trim(), th, baseMult, growMult, tintRgb, formKit, profile, triSpeed, triAtkSpd, triArmor, weaknessProfile));
            }
            return loaded;
        }

        // 倍率列解析：缺失/非法都退回 1.00（CSV 数值合法性由 dev/check.ps1 Gate c 严格把关）
        private static float ParseMult(string raw, float fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            float v;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return fallback;
            return v > 0f ? v : fallback;
        }

        public static WuhunDef ById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            EnsureLoaded();
            for (int i = 0; i < All.Count; i++) if (All[i].Id == id) return All[i];
            return null;
        }

        /// <summary>
        /// 共享哨兵（<see cref="SkillDefV3Wire.SharedWuhunId"/>）的**显示名**唯一真源（批 B · 件 2）。
        /// <para>哨兵不是 `wuhun.csv` 在册 id（`ById` 恒 null），此前整条链路只能原样回退成英文 "shared"，
        /// 在工坊下拉/卡片摘要里跟中文武魂名混排。它是**写法标记**不是武魂，故显示名在此单独给一份；
        /// wire 值、存档口径、值域判据一律不动（只影响「说人话」的显示面）。</para>
        /// </summary>
        public const string SharedSentinelDisplayName = "共享";

        /// <summary>
        /// N19：武魂 ID → 中文名单一真源（`wuhun.csv` 的 `wuhun_name`/name_base 列，经 <see cref="All"/> 已加载表读取，
        /// 不新增 CSV 读取依赖、不动 wire 值）。ID 不在册（旧存档/外来包/拼错）→ 原样回退 ID，不崩不吞信息。
        /// 例外：共享哨兵走 <see cref="SharedSentinelDisplayName"/>（它本来就不该在册，见该常量注释）。
        /// 用途：工坊武魂下拉显示中文（值仍 wire）、魂技卡片摘要等「说人话」场合。
        /// </summary>
        public static string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return id ?? "";
            if (string.Equals(id, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal))
                return SharedSentinelDisplayName;
            WuhunDef def = ById(id);
            return def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : id;
        }

        // ---------- M5-01 切片 3：随机池黑名单 7（原 6 只尘 2026-11-25 拍板 + K11 B04 灵鹿 2026-12-18 兽真身重做） ----------
        // 口径：不删 roster、老存档仍可用（ById 仍能解析 B04/B09/B12/B13/B21/B22/B24），
        // 仅从「随机觉醒 / 洗练 / 旧 W14 迁移」三条入口共用的随机池中排除这 7 只兽武魂。
        // Roll 的类别权重（Boss 6% / 器 47% / 兽 47%）不动：黑名单只缩 beast 桶内分母 28→21。
        private static readonly HashSet<string> s_randomPoolExcluded = new HashSet<string>(StringComparer.Ordinal)
        {
            "B04", "B09", "B12", "B13", "B21", "B22", "B24"
        };

        /// <summary>该武魂 ID 是否被排除在随机觉醒/洗练/迁移的随机池之外（老存档已抽到者不受影响，仍可 ById 解析）。</summary>
        public static bool IsRandomPoolExcluded(string id)
        {
            return id != null && s_randomPoolExcluded.Contains(id);
        }

        // category: "random"（低权重含 Boss）/ "beast" / "weapon"；其余按全部
        public static WuhunDef Roll(string category, Func<float> nextUnit, Func<int, int> nextInt)
        {
            EnsureLoaded();
            return Roll(All, category, nextUnit, nextInt);
        }

        public static WuhunDef Roll(IReadOnlyList<WuhunDef> pool, string category, Func<float> nextUnit, Func<int, int> nextInt)
        {
            if (pool == null || pool.Count == 0) return null;
            if (nextUnit == null) throw new ArgumentNullException(nameof(nextUnit));
            if (nextInt == null) throw new ArgumentNullException(nameof(nextInt));

            if (category == "random")
            {
                float r = nextUnit();
                if (r < 0.06f) return RollIn(pool, "boss", nextInt);
                if (r < 0.53f) return RollIn(pool, "weapon", nextInt);
                return RollIn(pool, "beast", nextInt);
            }
            if (category == "beast" || category == "weapon" || category == "boss")
                return RollIn(pool, category, nextInt);
            int idx = Math.Clamp(nextInt(pool.Count), 0, pool.Count - 1);
            return pool[idx];
        }

        private static WuhunDef RollIn(IReadOnlyList<WuhunDef> source, string category, Func<int, int> nextInt)
        {
            var pool = new List<WuhunDef>();
            for (int i = 0; i < source.Count; i++)
                if (source[i].Category == category && !IsRandomPoolExcluded(source[i].Id))
                    pool.Add(source[i]);
            // 现有空池兜底：过滤后池仍为空时返回 source[0]（不崩溃、不死循环）。
            // 生产环境 All 池内 beast/weapon/boss 三桶永远存在非黑名单武魂，此分支仅在自建全黑名单池的测试中出现。
            if (pool.Count == 0) return source[0];
            int idx = Math.Clamp(nextInt(pool.Count), 0, pool.Count - 1);
            return pool[idx];
        }
    }
}
