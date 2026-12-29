using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace DouluoDalu
{
    // 怪物年份、倍率、档位命名与加权采样纯规则
    public static class MonsterScalingRules
    {
        // 九大生态默认年份区间（格式与 ParseRange 一致：“普通min-max,精英min-max”）
        // S19 生态二批口径（2026-12-17 尘拍板「地区年限按上一地区上限和当前地区上限调配，第一个地区正常」）：
        // 青青草原（第一个地区）保持 10-400 不变；后续八个生态的普通档下限 = 上一地区普通档上限，上限不动
        // （黑森林 400-1200 / 沼泽 1200-4000 / 雪山 4000-12000 / 平原 12000-20000 / 迷雾 20000-80000 /
        // 灰烬 80000-300000 / 极北 300000-450000；海洋沿平原 12000-20000——监工裁定可推翻）。
        // 精英区间一律不动（本就高于普通上限；测试锁 emin > max 仍成立）。
        // 例：沼泽普通 1200-4000 不再刷出 100 年小怪，高山下界 4000 = 沼泽上限，跨区强度连续。
        public const string DefaultMeadowsRange = "10-400,500-900";
        public const string DefaultBlackForestRange = "400-1200,1500-2500";
        public const string DefaultSwampRange = "1200-4000,5000-8000";
        public const string DefaultMountainRange = "4000-12000,15000-25000";
        public const string DefaultPlainsRange = "12000-20000,25000-45000";
        public const string DefaultMistlandsRange = "20000-80000,90000-150000";
        public const string DefaultAshlandsRange = "80000-300000,350000-600000";
        // 终局生态：普通 30万~45万年、精英 50万~150万年（高于灰烬之地 8万~30万 / 35万~60万）
        // 精英上限 150 万越过百万年档门槛（100 万），极北精英因此能出百万年魂环（第 9 槽上限已同步提到 150 万）。
        public const string DefaultDeepNorthRange = "300000-450000,500000-1500000";
        public const string DefaultOceanRange = "12000-20000,25000-35000";

        // 精英怪概率默认值（2026-12-17 尘拍板：8% -> 1%，「精英怪是稀有单位」；改既有键默认值 ⇒ 升 cfg 迁移 v9）
        public const float DefaultEliteChance = 0.01f;

        // 年份随机偏向默认值（2026-12-17 尘拍板：2.2 -> 3.0，高年份更稀有但仍比精英多；同上 v9 迁移）
        public const float DefaultYearSkew = 3.0f;

        // 年份体型上限默认值（2026-12-17 尘拍板 1.25，全新 cfg 键「怪物年份.年份体型上限」的出厂值）
        public const float DefaultYearScaleMax = 1.25f;

        // 精英生命 / 伤害独立倍率默认值（2026-12-17 尘拍板 S19 ②：精英生命 ×1.5、精英伤害 ×1.3）
        // 全新 cfg 键「怪物年份.精英生命倍率 / 精英伤害倍率」的出厂值；不碰原版星级 m_level。
        // 与既有链乘算叠加：年份 HpMult/DmgMult × 词缀加成 × 精英倍率；精英经验倍率 2.5 只乘经验不动。
        public const float DefaultEliteHealthMult = 1.5f;
        public const float DefaultEliteDamageMult = 1.3f;

        // 精英倍率单源：非精英恒 1（键 = 1.0 时与旧行为逐点相同）；
        // 非法配置（NaN / 无穷 / ≤ 0）按 1 处理，绝不把精英血量/伤害缩成 0。
        public static float EliteScale(bool elite, float configured)
        {
            if (!elite) return 1f;
            if (float.IsNaN(configured) || float.IsInfinity(configured) || configured <= 0f) return 1f;
            return configured;
        }

        // 群系进度顺序（「有下一地区」判定单源，2026-12-20 尘拍板 F-06 + F-19）：
        // 尘口径「本地精英怪生命/伤害应该接近下一个地区最强怪物的正常年限；没有下一地区的就用
        // 『精英生命×1.5 / 精英伤害×1.3』保底；体型不管」。
        // 前 7 个群系（Meadows..Ashlands）各有下一地区 ⇒ 精英不再额外乘生命/伤害倍率（×1.0）：
        // 它们的精英上限年（emin~emax）按年份曲线自然落在下一群系普通上限的 100~111% 血 / 101~109% 伤。
        // DeepNorth（终局，无下一地区）、Ocean（无自然下一地区，监工按尘授权暂定同走保底）、
        // 未知/None 群系 ⇒ 继续沿用 cfg 精英生命/伤害倍率（旧行为）。
        // 体型完全不参与本口径（CombineBodyScale / YearBodyScale / SummonYearRules.EliteScale 零改动）。
        private static readonly string[] s_regionProgressOrder =
        {
            "Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "Ashlands", "DeepNorth"
        };

        // 该群系键是否有「下一地区」：进度顺序前 7 个为 true；DeepNorth / Ocean / 未知 / None 为 false
        // （单源委托给 TryGetNextRegionBiome：只保留一份进度顺序扫描）
        public static bool HasNextRegion(string biomeKey)
        {
            string ignored;
            return TryGetNextRegionBiome(biomeKey, out ignored);
        }

        // 「下一地区」键单源（2026-12-20 尘拍板：Boss 精英年份 = 下一地区极限年份）：
        // 按进度顺序取下一个群系键（Meadows→BlackForest→Swamp→Mountain→Plains→Mistlands→Ashlands→DeepNorth）。
        // 前 7 个群系 true；DeepNorth（终局，无下一地区）/ Ocean / 未知 / 空 → false 且 nextBiomeKey = null。
        public static bool TryGetNextRegionBiome(string biomeKey, out string nextBiomeKey)
        {
            nextBiomeKey = null;
            if (string.IsNullOrEmpty(biomeKey)) return false;
            for (int i = 0; i < s_regionProgressOrder.Length - 1; i++)
            {
                if (string.Equals(s_regionProgressOrder[i], biomeKey, StringComparison.Ordinal))
                {
                    nextBiomeKey = s_regionProgressOrder[i + 1];
                    return true;
                }
            }
            return false;
        }

        // 群系精英倍率单源（2026-12-20 尘拍板 F-06 + F-19，取代 S19 ② 的全局一律 ×1.5 / ×1.3）：
        //   非精英恒 1；
        //   有下一地区的 7 个群系（Meadows..Ashlands）→ 1（不再额外乘，精英年份倍率已接近下一地区普通上限）；
        //   DeepNorth / Ocean / 未知或 None → 回落 cfg 保底（经 EliteScale：非法配置按 1 处理）。
        public static float EliteScaleForBiome(bool elite, string biomeKey, float configured)
        {
            if (!elite) return 1f;
            if (HasNextRegion(biomeKey)) return 1f;
            return EliteScale(elite, configured);
        }

        // 只读默认区间表：宿主未配置时按生态名回落到这里，避免区间取值散落在多处
        public static readonly IReadOnlyDictionary<string, string> DefaultBiomeRanges =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "Meadows", DefaultMeadowsRange },
                { "BlackForest", DefaultBlackForestRange },
                { "Swamp", DefaultSwampRange },
                { "Mountain", DefaultMountainRange },
                { "Plains", DefaultPlainsRange },
                { "Mistlands", DefaultMistlandsRange },
                { "Ashlands", DefaultAshlandsRange },
                { "DeepNorth", DefaultDeepNorthRange },
                { "Ocean", DefaultOceanRange },
            });

        public static bool TryGetDefaultBiomeRange(string biome, out string spec)
        {
            spec = null;
            if (string.IsNullOrEmpty(biome)) return false;
            return DefaultBiomeRanges.TryGetValue(biome, out spec) && spec != null;
        }

        public static bool TryGetDefaultBiomeRange(string biome, out int min, out int max, out int emin, out int emax)
        {
            min = 0; max = 0; emin = 0; emax = 0;
            string spec;
            if (!TryGetDefaultBiomeRange(biome, out spec)) return false;
            return ParseRange(spec, out min, out max, out emin, out emax);
        }

        // "10-400,500-900"
        public static bool ParseRange(string spec, out int min, out int max, out int emin, out int emax)
        {
            min = 0; max = 0; emin = 0; emax = 0;
            if (string.IsNullOrEmpty(spec)) return false;
            var parts = spec.Split(',');
            if (parts.Length < 2) return false;
            if (!ParsePair(parts[0], out min, out max)) return false;
            if (!ParsePair(parts[1], out emin, out emax)) return false;
            if (min < 1) min = 1;
            if (max <= min) max = min + 1;
            if (emin < min) emin = min;
            if (emax <= emin) emax = emin + 1;
            return true;
        }

        public static bool ParsePair(string s, out int a, out int b)
        {
            a = 0; b = 0;
            if (string.IsNullOrEmpty(s)) return false;
            var p = s.Trim().Split('-');
            if (p.Length != 2) return false;
            return int.TryParse(p[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a)
                && int.TryParse(p[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
        }

        // 偏向归一化单源（2026-12-18 小地图年份 HUD）：<=0.01 当 1 处理；NaN 保持 NaN。
        // 与现役 RollWeighted 历史行为逐位一致（NaN 比较为 false ⇒ 原样返回，属既有未定义边界，不改不锁）。
        public static float NormalizeSkew(float skew)
        {
            return skew <= 0.01f ? 1f : skew;
        }

        // 偏向低年份的加权随机：year = min + (max-min) * rand^skew
        public static int RollWeighted(int min, int max, float skew, float unitRandom)
        {
            if (max <= min) return min;
            skew = NormalizeSkew(skew);
            float u = Math.Clamp(unitRandom, 0f, 1f);
            float t = MathF.Pow(u, skew);
            int y = min + (int)MathF.Round(t * (max - min));
            return Math.Clamp(y, min, max);
        }

        // 年份分位数上限（小地图/大地图「当前地区年份」的「九成 ≤X 年」单源）：
        // 与 RollWeighted 完全同式同舍入，只是把均匀随机数 u 换成累计概率 p：
        //   Y_p = min + round((max-min) * p^skew)（MathF.Round 四舍六入五成双，与掷年逐位一致）。
        // 审察裁定 B4：不加 NaN/Inf 兜底——与现役 RollWeighted 保持完全同式
        // （NaN 比较为 false ⇒ skew 保持 NaN ⇒ 属既有未定义边界，不改不锁）。
        public static int YearQuantile(int min, int max, float skew, float percentile)
        {
            if (max <= min) return min;
            float s = NormalizeSkew(skew);
            float p = Math.Clamp(percentile, 0f, 1f);
            float t = MathF.Pow(p, s);
            int y = min + (int)MathF.Round(t * (max - min));
            return Math.Clamp(y, min, max);
        }

        // 年份 → 体型（2026-12-17 尘拍板：线性涨到上限）：区间下限年 -> 1.0、上限年 -> maxScale；
        // 区间内按 (year - min) / (max - min) 线性；越界钳在 [1.0, maxScale]。
        // 归一化所用的 min/max 必须与掷年用的区间同源（宿主 MonsterYear.ResolveYearRange），禁另用一套区间。
        public static float YearBodyScale(int year, int min, int max, float maxScale)
        {
            float cap = maxScale >= 1f ? maxScale : 1f;
            if (max <= min || year <= min) return 1f;
            if (year >= max) return cap;
            float t = (year - min) / (float)(max - min);
            return 1f + t * (cap - 1f);
        }

        // 年份体型 × 精英体型：取大不叠乘（2026-12-17 监工裁定：避免 1.25 × 1.15 ≈ 1.44 的过大体型）。
        // eliteScale 单源来自 SummonYearRules.EliteScale（宿主/净化路径不得另抄字面量）。
        public static float CombineBodyScale(float yearScale, bool elite, float eliteScale)
        {
            float ys = yearScale >= 1f ? yearScale : 1f;
            if (!elite) return ys;
            float es = eliteScale >= 1f ? eliteScale : 1f;
            return ys > es ? ys : es;
        }

        public static float HpMult(int year, float hpCurve = 0.35f)
        {
            if (year <= 10) return 1f;
            return 1f + hpCurve * MathF.Log10(year / 10f);
        }

        public static float DmgMult(int year, float dmgCurve = 0.15f)
        {
            if (year <= 10) return 1f;
            return 1f + dmgCurve * MathF.Log10(year / 10f);
        }

        // 六档魂环档位线名（0=十年 … 5=百万年）：全仓年份档词表唯一真源。
        // 消费方：TierName（派生）、SkillDefV3Wire 的 min_year 词表、SkillDefV3Lint 值域、编辑器下拉。
        // 禁在任何消费方另写一份名字数组或档位边界字面量（v3.2 第 4 步硬约束：年份档词表与
        // RingTierIndex 同源复用）——名字顺序必须与 RingTierIndex 的 tier 索引逐位对应。
        public static readonly string[] RingTierNames = { "十年", "百年", "千年", "万年", "十万年", "百万年" };

        public static string TierName(int year)
        {
            // 单源派生：名字从 RingTierNames 词表取，边界只消费 RingTierIndex（不另写 if 链）
            return RingTierNames[RingTierIndex(year)];
        }

        // 六档魂环档位索引（0=十年 … 5=百万年）：与 TierName 同边界，供宿主层程序化魂环物品
        // 材质分档共享缓存使用（勿与 SoulRingVisual.RingBucketOf 的三桶面纹分桶混用）。
        public static int RingTierIndex(int year)
        {
            if (year < 100) return 0;
            if (year < 1000) return 1;
            if (year < 10000) return 2;
            if (year < 100000) return 3;
            if (year < 1000000) return 4;
            return 5;
        }

        // 万年黑档（tier 3）本体夜间加色光晕开关：仅 tier 3 为 true，其余五档不加光晕层。
        // 与 RingTierIndex 同边界（10000 ≤ year < 100000），供 DdRingItemBodyVisual 按档切换光晕渲染器。
        public static bool RingBodyHasGlow(int year)
        {
            return RingTierIndex(year) == 3;
        }

        public static string YearText(int year, bool elite)
        {
            return (elite ? "精英 " : "") + year.ToString("N0", CultureInfo.InvariantCulture) + "年";
        }
    }
}
