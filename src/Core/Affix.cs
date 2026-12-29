using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    public class AffixDef
    {
        public string Id;
        public string Name;
        public float HpPct;     // 怪物生命加成
        public float DmgPct;    // 怪物伤害加成
        public float RingHp;    // 魂环继承：生命%
        public float RingDmg;   // 魂环继承：伤害%
        public string ResType;  // 魂环继承：抗性类型（blunt/slash/pierce/chop/fire/frost/lightning/poison）
        public float ResPct;    // 抗性百分比
        public bool Physique;   // 体质魂环：提升吸收上限

        public AffixDef(string id, string name, float hp, float dmg, float ringHp, float ringDmg, string resType, float resPct, bool physique)
        {
            Id = id; Name = name; HpPct = hp; DmgPct = dmg; RingHp = ringHp; RingDmg = ringDmg;
            ResType = resType; ResPct = resPct; Physique = physique;
        }
    }

    public static partial class Affix
    {
        // 词缀档位表出厂默认（六段 = 十年/百年/千年/万年/十万年/百万年，2026-12-03 尘拍板：百万年 5–7 条）。
        // 档数必须与 MonsterScalingRules.RingTierNames 逐位对齐（段数校验直接消费该词表长度，禁另写 6）；
        // 档位边界一律由 CountForYear 调 MonsterScalingRules.RingTierIndex 单源派生，本类禁再写一份 if 链。
        public const string DefaultTierSpec = "0-1,1-2,2-3,3-4,4-5,5-7";
        public const string DefaultEliteSpec = "1-2";

        // 单只怪物词缀总数帽（含精英加成）：出厂默认 = 7，与百万年档上限 7 对齐。
        // 单源：CountForYear/Roll 默认参、宿主 cfg 默认值（[词缀] 最大词缀数）、cfg 迁移规则目标值全部引用它，
        // 禁在别处再写一份 6/7 字面量（帽值小于档位上限会静默截断「百万年 7 条」）。
        // 注意：这是**全局硬天花板**，与分档帽（DefaultTierCapSpec）两帽取小；它不负责「哪一档能到 7」。
        public const int MaxAffixCap = 7;

        // 分档词缀帽出厂默认（六段 = 十年/百年/千年/万年/十万年/百万年，2026-12-03 尘拍板：
        // 十万年精英回封 6、只有百万年档能到 7）。每段是一个纯数字（不是 min-max）。
        // 语义：CountForYear 在精英加成后**先按本表档帽钳、再按全局 MaxAffixCap 钳**（两帽取小）。
        // 档数同 DefaultTierSpec 一样只认 MonsterScalingRules.RingTierNames.Length（禁另写 6）。
        public const string DefaultTierCapSpec = "6,6,6,6,6,7";

        // 同侧词缀累加封顶：单只怪物总加血不超过 +100%、总加伤不超过 +60%
        public const float MaxHpBonusPct = 100f;
        public const float MaxDmgBonusPct = 60f;

        public static readonly List<AffixDef> All = new List<AffixDef>
        {
            new AffixDef("stout",    "壮硕", 40f, 0f,   15f, 0f,   null,        0f, true),
            new AffixDef("sharp",    "锋利", 0f,  25f,  0f,  10f,  null,        0f, false),
            new AffixDef("swift",    "迅捷", 0f,  10f,  0f,  0f,   null,        0f, false),
            new AffixDef("tough",    "坚韧", 20f, 0f,   0f,  0f,   null,        0f, true),
            new AffixDef("frenzy",   "狂怒", 0f,  15f,  0f,  5f,   null,        0f, false),
            new AffixDef("poison",   "剧毒", 0f,  5f,   0f,  0f,   "poison",    5f, false),
            new AffixDef("frost",    "冰霜", 0f,  5f,   0f,  0f,   "frost",     5f, false),
            new AffixDef("flame",    "烈焰", 0f,  5f,   0f,  0f,   "fire",      5f, false),
            new AffixDef("thunder",  "雷电", 0f,  5f,   0f,  0f,   "lightning", 5f, false),
            new AffixDef("leech",    "吸血", 0f,  5f,   0f,  0f,   null,        0f, false),
            new AffixDef("giant",    "巨力", 0f,  10f,  0f,  0f,   null,        0f, true),
            new AffixDef("regen",    "再生", 10f, 0f,   10f, 0f,   null,        0f, true),
            new AffixDef("ironwall", "铁壁", 20f, 0f,   0f,  0f,   "blunt",     5f, true),
            new AffixDef("keen",     "敏锐", 0f,  0f,   0f,  0f,   null,        0f, false),
            new AffixDef("heavy",    "沉重", 0f,  40f,  0f,  15f,  null,        0f, false),
            new AffixDef("cunning",  "狡诈", 0f,  10f,  0f,  5f,   null,        0f, false),
            new AffixDef("plated",   "坚甲", 15f, 0f,   0f,  0f,   "blunt",     5f, false),
            new AffixDef("ironscale","铁鳞", 15f, 0f,   0f,  0f,   "slash",     5f, false),
            new AffixDef("hide",     "韧皮", 15f, 0f,   0f,  0f,   "pierce",    5f, false),
            new AffixDef("bark",     "木肤", 15f, 0f,   0f,  0f,   "chop",      5f, false),
        };

        public static AffixDef ById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < All.Count; i++) if (All[i].Id == id) return All[i];
            return null;
        }

        private static string s_tierSpec;
        private static string s_eliteSpec;
        private static string s_tierCapSpec;
        private static int[] s_tierMin;
        private static int[] s_tierMax;
        private static int[] s_tierCap;
        // 占位值 = DefaultEliteSpec("1-2") 的同值；运行时必定被 EnsureTierConfig 首次调用覆盖（CountForYear/Roll 都先调它），
        // 保留非零占位只为「万一未初始化也仍是合理出厂值」，不构成第二份可调真源。
        private static int s_eliteMin = 1, s_eliteMax = 2;

        /// <summary>
        /// 告警回调（宿主注入；Core 零 BepInEx 依赖，`SkillGovernanceRules.WarningSink` 同族范式）。
        /// 未注入时告警无声（xUnit 直测不需日志设施，靠 `ParseTierSpec` 的 UsedFallback/Reason 断言）。
        /// </summary>
        public static Action<string> WarningSink;

        private static void LogWarning(string message)
        {
            var sink = WarningSink;
            if (sink != null) sink(message);
        }

        /// <summary>
        /// 档位串（[词缀] 各档词缀数量）解析结果：段数/取值非法时**整串**回退出厂默认，绝不半格生效、
        /// 也绝不静默按 0 条处理（禁「解析失败 = 全 0」这类谎报合法）。UsedFallback/Reason 供宿主告警与测试断言。
        /// </summary>
        public readonly struct AffixTierParseResult
        {
            public AffixTierParseResult(int[] min, int[] max, bool usedFallback, string reason)
            {
                Min = min ?? Array.Empty<int>();
                Max = max ?? Array.Empty<int>();
                UsedFallback = usedFallback;
                Reason = reason ?? "";
            }

            /// <summary>每档词缀数下限，长度恒 = MonsterScalingRules.RingTierNames.Length（六档）；UsedFallback=true 时内容 = 出厂默认。</summary>
            public int[] Min { get; }

            /// <summary>每档词缀数上限，与 Min 同长、逐位 max ≥ min。</summary>
            public int[] Max { get; }

            /// <summary>true = 输入串无法解析，已整串回退出厂 DefaultTierSpec（Reason 存人类可读原因）。</summary>
            public bool UsedFallback { get; }

            /// <summary>回退原因（如「段数 5 与年份档数 6（…）不符」）；UsedFallback=false 时为空串。</summary>
            public string Reason { get; }
        }

        /// <summary>
        /// 分档帽串（[词缀] 各档词缀帽）解析结果：段数/取值非法时**整串**回退出厂默认，绝不半格生效、
        /// 也绝不静默按 0 条处理。UsedFallback/Reason 供宿主告警与测试断言。
        /// </summary>
        public readonly struct AffixTierCapParseResult
        {
            public AffixTierCapParseResult(int[] caps, bool usedFallback, string reason)
            {
                Caps = caps ?? Array.Empty<int>();
                UsedFallback = usedFallback;
                Reason = reason ?? "";
            }

            /// <summary>每档词缀数上限，长度恒 = MonsterScalingRules.RingTierNames.Length（六档）；UsedFallback=true 时内容 = 出厂默认。</summary>
            public int[] Caps { get; }

            /// <summary>true = 输入串无法解析，已整串回退出厂 DefaultTierCapSpec（Reason 存人类可读原因）。</summary>
            public bool UsedFallback { get; }

            /// <summary>回退原因；UsedFallback=false 时为空串。</summary>
            public string Reason { get; }
        }

        /// <summary>
        /// 档位串解析（纯函数，不碰静态缓存，测试可并行直测）：`"a-b,a-b,..."`，段数必须等于年份档数，
        /// 每段恰两个整数且 0 ≤ 下限 ≤ 上限。任一不满足 ⇒ 整串回退出厂 DefaultTierSpec + UsedFallback + 原因。
        /// </summary>
        public static AffixTierParseResult ParseTierSpec(string spec)
        {
            string raw = string.IsNullOrEmpty(spec) ? DefaultTierSpec : spec;
            int[] min, max;
            string reason;
            if (TryParseTierSpec(raw, out min, out max, out reason))
            {
                return new AffixTierParseResult(min, max, false, "");
            }
            int[] dMin, dMax;
            string defaultReason;
            // 出厂串自身解析失败 = 编译期常量被改坏的开发期错误。另有 DefaultTierSpec_HasOneSegmentPerRingTier 锁兜底，
            // 这里仍 fail-fast：否则把空/短数组交给 CountForYear 会造成索引越界这种难查的崩溃（G5 硬化）。
            if (!TryParseTierSpec(DefaultTierSpec, out dMin, out dMax, out defaultReason))
            {
                throw new InvalidOperationException("Affix.DefaultTierSpec 自身无法解析：" + defaultReason);
            }
            return new AffixTierParseResult(dMin, dMax, true, reason);
        }

        // 逐段解析：失败原因带「第 N 段」定位，便于玩家按 cfg 行号自查
        private static bool TryParseTierSpec(string spec, out int[] min, out int[] max, out string reason)
        {
            min = null;
            max = null;
            reason = "";
            string[] parts = (spec ?? "").Split(',');
            int tierCount = MonsterScalingRules.RingTierNames.Length;
            if (parts.Length != tierCount)
            {
                reason = "段数 " + parts.Length + " 与年份档数 " + tierCount + "（" + string.Join("/", MonsterScalingRules.RingTierNames) + "）不符";
                return false;
            }
            var mins = new int[parts.Length];
            var maxs = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int a, b;
                string segReason;
                if (!TryParseRange(parts[i], out a, out b, out segReason))
                {
                    reason = "第 " + (i + 1) + " 段「" + (parts[i] ?? "").Trim() + "」" + segReason;
                    return false;
                }
                mins[i] = a;
                maxs[i] = b;
            }
            min = mins;
            max = maxs;
            return true;
        }

        /// <summary>
        /// 分档帽串解析（纯函数，不碰静态缓存）：`"6,6,6,6,6,7"`——每段是一个非负整数上限，
        /// 段数必须等于年份档数。任一不满足 ⇒ 整串回退出厂 DefaultTierCapSpec + UsedFallback + 原因
        /// （禁静默全 0：帽全 0 会让所有怪一个词缀都没有，属谎报合法）。
        /// </summary>
        public static AffixTierCapParseResult ParseTierCaps(string spec)
        {
            string raw = string.IsNullOrEmpty(spec) ? DefaultTierCapSpec : spec;
            int[] caps;
            string reason;
            if (TryParseCapSpec(raw, out caps, out reason))
            {
                return new AffixTierCapParseResult(caps, false, "");
            }
            int[] dCaps;
            string defaultReason;
            // 出厂串自身解析失败 = 编译期常量被改坏的开发期错误（另有 DefaultTierCapSpec 测试锁兜底），fail-fast
            if (!TryParseCapSpec(DefaultTierCapSpec, out dCaps, out defaultReason))
            {
                throw new InvalidOperationException("Affix.DefaultTierCapSpec 自身无法解析：" + defaultReason);
            }
            return new AffixTierCapParseResult(dCaps, true, reason);
        }

        // 分档帽逐段解析：本键每段是一个数字（不是 min-max），故负数能被解析到 → 负值校验是可达且必需的
        private static bool TryParseCapSpec(string spec, out int[] caps, out string reason)
        {
            caps = null;
            reason = "";
            string[] parts = (spec ?? "").Split(',');
            int tierCount = MonsterScalingRules.RingTierNames.Length;
            if (parts.Length != tierCount)
            {
                reason = "段数 " + parts.Length + " 与年份档数 " + tierCount + "（" + string.Join("/", MonsterScalingRules.RingTierNames) + "）不符";
                return false;
            }
            var vals = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int v;
                if (!int.TryParse((parts[i] ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                {
                    reason = "第 " + (i + 1) + " 段「" + (parts[i] ?? "").Trim() + "」不是整数（本键每段是一个数字，不是 min-max）";
                    return false;
                }
                if (v < 0)
                {
                    reason = "第 " + (i + 1) + " 段为负值";
                    return false;
                }
                vals[i] = v;
            }
            caps = vals;
            return true;
        }

        // 单段 "min-max" 解析：不成 min-max 形式 / 含非整数 / 上限小于下限 一律判非法（不再静默钳成 0 或 a=a）。
        // 负数无需单独分支：负号必先被 Split('-') 拆成 3 段以上（"-1-2" → ["","1","2"]），已落入上一处形式校验。
        private static bool TryParseRange(string text, out int min, out int max, out string reason)
        {
            min = 0;
            max = 0;
            reason = "";
            string[] p = (text ?? "").Split('-');
            if (p.Length != 2)
            {
                reason = "不是 min-max 形式";
                return false;
            }
            if (!int.TryParse(p[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out min)
                || !int.TryParse(p[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out max))
            {
                reason = "含非整数字符";
                return false;
            }
            if (max < min)
            {
                reason = "上限小于下限";
                return false;
            }
            return true;
        }

        private static void EnsureTierConfig(string tierSpec, string eliteSpec, string tierCapSpec)
        {
            string spec = string.IsNullOrEmpty(tierSpec) ? DefaultTierSpec : tierSpec;
            string eSpec = string.IsNullOrEmpty(eliteSpec) ? DefaultEliteSpec : eliteSpec;
            string cSpec = string.IsNullOrEmpty(tierCapSpec) ? DefaultTierCapSpec : tierCapSpec;
            if (spec == s_tierSpec && eSpec == s_eliteSpec && cSpec == s_tierCapSpec
                && s_tierMin != null && s_tierMax != null && s_tierCap != null) return;

            // 缓存的是「请求值」（不是回退后的生效值）：回退后同一条坏串再进来直接命中缓存，
            // 不会每次掷点都刷一遍告警（一次性告警语义）。
            s_tierSpec = spec;
            s_eliteSpec = eSpec;
            s_tierCapSpec = cSpec;

            var parsed = ParseTierSpec(spec);
            if (parsed.UsedFallback)
            {
                LogWarning("[词缀] 各档词缀数量 配置无效（" + parsed.Reason + "），本会话回退出厂默认 " + DefaultTierSpec);
            }
            s_tierMin = parsed.Min;
            s_tierMax = parsed.Max;

            var caps = ParseTierCaps(cSpec);
            if (caps.UsedFallback)
            {
                LogWarning("[词缀] 各档词缀帽 配置无效（" + caps.Reason + "），本会话回退出厂默认 " + DefaultTierCapSpec);
            }
            s_tierCap = caps.Caps;

            int em, ex;
            string eliteReason;
            if (TryParseRange(eSpec, out em, out ex, out eliteReason))
            {
                s_eliteMin = em;
                s_eliteMax = ex;
            }
            else
            {
                int dmin, dmax;
                string ignored;
                // 出厂串 "1-2" 不可能解析失败（同 DefaultTierSpec：常量被改坏属开发期错误，另有测试锁兜底），故忽略返回值
                TryParseRange(DefaultEliteSpec, out dmin, out dmax, out ignored);
                s_eliteMin = dmin;
                s_eliteMax = dmax;
                LogWarning("[词缀] 精英额外词缀 配置无效（" + eliteReason + "），本会话回退出厂默认 " + DefaultEliteSpec);
            }
        }

        public static int CountForYear(
            int year,
            bool elite,
            Func<int, int, int> rangeRng,
            string tierSpec = DefaultTierSpec,
            string eliteSpec = DefaultEliteSpec,
            int maxAffixes = MaxAffixCap,
            string tierCapSpec = DefaultTierCapSpec)
        {
            if (rangeRng == null) throw new ArgumentNullException(nameof(rangeRng));
            EnsureTierConfig(tierSpec, eliteSpec, tierCapSpec);
            // 档位边界单源：与魂环年份档（TierName/预算分档/掉落分档）共用 MonsterScalingRules.RingTierIndex，
            // 本类禁再写 <100/<1000/<10000/<100000 这类字面量（两份边界各写一遍 = 日后改档必漏一处）。
            int tier = MonsterScalingRules.RingTierIndex(year);
            // 上界防御钳（简报要求保留）：档位串段数若与年份档数脱钩（出厂串被改坏 / 未来扩档未同步）不至于索引越界。
            // 下界不需钳：RingTierIndex 值域恒 0..5（负数年份落 <100 分支 → 0）。
            if (tier >= s_tierMax.Length) tier = s_tierMax.Length - 1;
            int min = s_tierMin[tier];
            int max = s_tierMax[tier];
            int n = Math.Clamp(rangeRng(min, max + 1), min, max);
            if (elite) n += Math.Clamp(rangeRng(s_eliteMin, s_eliteMax + 1), s_eliteMin, s_eliteMax);
            // 两帽取小（2026-12-03 尘拍板：十万年精英回封 6、百万年独享 7）：
            //   ① 分档帽 s_tierCap[tier]（[词缀] 各档词缀帽，出厂 6,6,6,6,6,7）——唯一消费点，禁在别处再写档→帽表；
            //   ② 全局帽 maxAffixes（[词缀] 最大词缀数，保留硬天花板语义：玩家把它调小仍能压住所有档）。
            // 顺序固定：先档帽后全局（数学上等价于取小，但顺序由 tests 的顺序锁钉死，防后人调换时漏读）。
            int tierCap = s_tierCap[tier];
            if (n > tierCap) n = tierCap;
            if (maxAffixes < 0) maxAffixes = 0;
            if (n > maxAffixes) n = maxAffixes;
            if (n < 0) n = 0;
            return n;
        }

        public static List<string> Roll(
            int year,
            bool elite,
            Func<int, int, int> rangeRng,
            string tierSpec = DefaultTierSpec,
            string eliteSpec = DefaultEliteSpec,
            int maxAffixes = MaxAffixCap,
            string tierCapSpec = DefaultTierCapSpec)
        {
            if (rangeRng == null) throw new ArgumentNullException(nameof(rangeRng));
            int n = CountForYear(year, elite, rangeRng, tierSpec, eliteSpec, maxAffixes, tierCapSpec);
            var pool = new List<AffixDef>(All);
            var result = new List<string>();
            for (int i = 0; i < n && pool.Count > 0; i++)
            {
                int idx = Math.Clamp(rangeRng(0, pool.Count), 0, pool.Count - 1);
                result.Add(pool[idx].Id);
                pool.RemoveAt(idx);
            }
            return result;
        }

        public static string ToCsv(List<string> ids)
        {
            return ids == null ? "" : string.Join(",", ids.ToArray());
        }

        public static List<string> FromCsv(string csv)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(csv)) return list;
            var parts = csv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string id = parts[i].Trim();
                if (id.Length > 0 && ById(id) != null && !list.Contains(id)) list.Add(id);
            }
            return list;
        }

        public static string Display(string csv)
        {
            var ids = FromCsv(csv);
            if (ids.Count == 0) return "";
            var names = new List<string>();
            for (int i = 0; i < ids.Count; i++) names.Add(ById(ids[i]).Name);
            return string.Join("·", names.ToArray());
        }

        // 魂环词缀 → 魂技元素：烈焰→fire、冰霜→frost、雷电→lightning、剧毒→poison
        public static string ElementOf(string csv)
        {
            var ids = FromCsv(csv);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (id == "flame") return "fire";
                if (id == "frost") return "frost";
                if (id == "thunder") return "lightning";
                if (id == "poison") return "poison";
            }
            return "";
        }

        // 元素在魂技名前缀/描述里用的名字（本地化）
        public static string ElementName(string element)
        {
            if (element == "fire") return L.T("elem_fire");
            if (element == "frost") return L.T("elem_frost");
            if (element == "lightning") return L.T("elem_lightning");
            if (element == "poison") return L.T("elem_poison");
            return "";
        }

        // 被动魂技加成：一个词缀只给一种加成（伤害 / 生命 / 某类抗性）
        // 返回 dmg / hp / res_blunt / res_slash / res_pierce / res_chop / res_fire / res_frost / res_lightning / res_poison
        public static string PassiveBonusOf(string csv)
        {
            var ids = FromCsv(csv);
            for (int i = 0; i < ids.Count; i++)
            {
                string t = PassiveBonusOfId(ids[i]);
                if (t.Length > 0) return t;
            }
            return "dmg";
        }

        private static string PassiveBonusOfId(string id)
        {
            if (id == "flame") return "res_fire";
            if (id == "frost") return "res_frost";
            if (id == "thunder") return "res_lightning";
            if (id == "poison") return "res_poison";
            if (id == "ironwall" || id == "plated") return "res_blunt";
            if (id == "ironscale") return "res_slash";
            if (id == "hide") return "res_pierce";
            if (id == "bark") return "res_chop";
            if (id == "stout" || id == "tough" || id == "regen") return "hp";
            return "dmg";
        }

        public static string PassiveBonusName(string type)
        {
            if (type == "hp") return L.T("bonus_hp");
            if (type == "res_blunt") return L.T("res_blunt");
            if (type == "res_slash") return L.T("res_slash");
            if (type == "res_pierce") return L.T("res_pierce");
            if (type == "res_chop") return L.T("res_chop");
            if (type == "res_fire") return L.T("elem_fire") + L.T("res_suffix");
            if (type == "res_frost") return L.T("elem_frost") + L.T("res_suffix");
            if (type == "res_lightning") return L.T("elem_lightning") + L.T("res_suffix");
            if (type == "res_poison") return L.T("elem_poison") + L.T("res_suffix");
            return L.T("bonus_dmg");
        }

        // 同侧（加血 / 加伤）词缀累加后封顶，避免终局多词缀怪连乘出一刀秒人
        public static float HpMultiplier(string csv)
        {
            var ids = FromCsv(csv);
            float sumPct = 0f;
            for (int i = 0; i < ids.Count; i++) sumPct += ById(ids[i]).HpPct;
            return 1f + Math.Min(MaxHpBonusPct, sumPct) / 100f;
        }

        public static float DmgMultiplier(string csv)
        {
            var ids = FromCsv(csv);
            float sumPct = 0f;
            for (int i = 0; i < ids.Count; i++) sumPct += ById(ids[i]).DmgPct;
            return 1f + Math.Min(MaxDmgBonusPct, sumPct) / 100f;
        }

        public static float SpeedMultiplier(string csv)
        {
            var ids = FromCsv(csv);
            float m = 1f;
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (id == "swift") m *= 1.2f;
                else if (id == "heavy") m *= 0.85f;
            }
            return m;
        }
    }
}
