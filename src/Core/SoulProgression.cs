using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // 纯领域规则层：魂环吸收上限、等级与经验曲线、溢出经验、十阶称号与冷却编解码
    public static class SoulProgression
    {
        // 第 9 槽上限恒等于「最高可达怪物年份」（二期波 A：极北精英上限 150 万年 → 1500000），
        // 否则百万年魂环会刷出来却永远吸不了。宿主 BindRule 的默认串必须与本表逐项同源，两处同改。
        public static readonly int[] DefaultRingCaps = new int[] { 423, 764, 1760, 5000, 12000, 20000, 50000, 80000, 1500000 };

        // 越级强吸（灵魂震荡）固定基准血量 H(槽位)：槽 1..9。硬编码、不做 cfg（2026-12-30 尘拍板）。
        // 定标来源（监工原话，逐字）：2026-12-30 尘拍板：9 槽固定基准血量 H 是越级强吸的『参考体格』——
        // 槽位越深基准越厚（180→1000），震荡伤害不再随玩家实际最大生命缩放；表值为尘手调定档
        //（真源 .scratch/mp-shock-dynamic-cap/spec.md §1 P5），非由怪物伤害曲线推导，不做 cfg。
        // 不随 cfg「[魂环]各槽吸收上限 / 体质魂环加成」变化；与 SoulShockRules 的分段比例 f(R) 配合使用。
        // 与 DefaultRingCaps 同处：这是「槽位 → 基准」的第二张同名槽表，改槽数/槽序必须两张表一起改。
        public static readonly float[] ShockHpBase = new float[] { 180f, 270f, 350f, 400f, 460f, 540f, 600f, 760f, 1000f };

        // 按槽取 H（slot<1→1 / slot>9→9，钳制与 CapForSlot 同口径；越界/异常一律落到表内合法值，绝不返回 0）。
        public static float ShockHpBaseForSlot(int slot)
        {
            if (slot < 1) slot = 1;
            if (slot > 9) slot = 9;
            return ShockHpBase[slot - 1];
        }

        // 超限（越级强吸）溢出年份 → 魂力上限的出厂参数（第 2 轮定档：中偏高档；宿主同名 cfg 键的默认值与此同源）：
        //   每 1.0 溢出比例折算 90 点魂力上限（×1.25 → +22.5、×1.55 → +49.5、×2.0 → +90 满额）；
        //   单环溢出比例封顶 1.0；全部环合计封顶 270（3 个满额环）。
        public const float DefaultOverflowSpiritRate = 90f;
        public const float DefaultOverflowRatioCap = 1.0f;
        public const float DefaultOverflowSpiritTotalCap = 270f;

        // 前期升级经验折扣（2026-12-19 尘拍板方案 A）：等级 < 阈值时升级所需经验 × 倍率（默认 20 / 0.45 ＝ 1~19 级只花 45%）。
        // 单源常量：Core 默认参、DouluoDalu BindRule 默认、WorldMutationLimits 字段默认、WorldMutationRuntime / SoulMath 兜底全部引用这里。
        public const int DefaultEarlyLevelThreshold = 20;
        public const float DefaultEarlyMult = 0.45f;

        public static int[] ParseCaps(string text)
        {
            var result = new int[9];
            for (int i = 0; i < 9; i++) result[i] = DefaultRingCaps[i];
            if (string.IsNullOrEmpty(text)) return result;

            var parts = text.Split(',');
            for (int i = 0; i < parts.Length && i < 9; i++)
            {
                int v;
                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0)
                    result[i] = v;
            }
            return result;
        }

        public static int CapForSlot(int slot, int[] caps = null)
        {
            if (slot < 1) slot = 1;
            if (slot > 9) slot = 9;
            int[] arr = (caps != null && caps.Length >= 9) ? caps : DefaultRingCaps;
            return arr[slot - 1];
        }

        /// <summary>
        /// 单环溢出比例 = max(0, 环年份 / 该槽上限 - 1)。
        /// 槽上限 &lt;= 0（含 NaN/Infinity）或年份 &lt;= 0 一律返回 0 —— 与 SoulShockRules.RequiresShock
        /// 同款防御：上限不可算时既不判越级也不折算加成，绝不把坏数据算成 NaN 泄漏进面板/属性。
        /// 第 9 槽上限 = 1500000 = 世界最高可掉年份，故该槽溢出恒为 0，这是预期行为（不做特例）。
        /// </summary>
        public static float OverflowRatio(int ringYear, float slotCap)
        {
            if (!float.IsFinite(slotCap) || slotCap <= 0f) return 0f;
            if (ringYear <= 0) return 0f;
            float ratio = ringYear / slotCap - 1f;
            if (!float.IsFinite(ratio)) return 0f;
            return ratio > 0f ? ratio : 0f;
        }

        /// <summary>
        /// 汇总全部已吸魂环的溢出年份加成：Σ rate × min(溢出比例, ratioCap)，最后钳 totalCap。
        /// rings / capOf 为 null、rate &lt;= 0、ratioCap &lt;= 0（视为关闭）、totalCap &lt;= 0 一律返回 0。
        /// 只读 rings 记录（Slot + Year），词缀表不参与计算。
        /// </summary>
        public static float OverflowSpiritFlat(IReadOnlyList<AbsorbedRingRecord> rings, Func<int, float> capOf,
            float rate, float ratioCap, float totalCap)
        {
            if (rings == null || capOf == null) return 0f;
            if (!float.IsFinite(rate) || rate <= 0f) return 0f;
            if (!float.IsFinite(ratioCap) || ratioCap <= 0f) return 0f;
            if (!float.IsFinite(totalCap) || totalCap <= 0f) return 0f;

            float total = 0f;
            for (int i = 0; i < rings.Count; i++)
            {
                AbsorbedRingRecord ring = rings[i];
                if (ring == null) continue;
                float ratio = OverflowRatio(ring.Year, capOf(ring.Slot));
                if (ratio <= 0f) continue;
                if (ratio > ratioCap) ratio = ratioCap;
                total += rate * ratio;
                // 累加中途就封顶：避免环数很多时把和推到 1e38 量级再钳（float 精度与溢出都不参与展示）
                if (total >= totalCap) return totalCap;
            }
            return total < totalCap ? total : totalCap;
        }

        public static float Need(int level, float curveBase = 320f, float curvePow = 0.90f,
            int earlyLevelThreshold = DefaultEarlyLevelThreshold, float earlyMult = DefaultEarlyMult)
        {
            // 折扣判定用钳后等级 lv（与曲线底数同源）：阈值 ≤ 1 时 level ≤ 0 的退化输入也不折（B1）。
            int lv = Math.Max(1, level);
            float need = curveBase * MathF.Pow(lv, curvePow);
            // 倍率非有限（NaN/±Inf）或 ≤ 0 ⇒ 按 1 处理（折扣关闭，不得返回 0/负/NaN）。
            if (lv < earlyLevelThreshold && float.IsFinite(earlyMult) && earlyMult > 0f) need *= earlyMult;
            return need;
        }

        // 下一个 10 级的升级总需求量：吸环溢出经验的固定锚点
        public static float NextTenLevelsTotalXp(int currentLevel, int maxLevel = 99, float curveBase = 320f, float curvePow = 0.90f,
            int earlyLevelThreshold = DefaultEarlyLevelThreshold, float earlyMult = DefaultEarlyMult)
        {
            // 配置异常（maxLevel < 2）时退化为 2，避开 Math.Clamp 的 min > max 抛参
            if (maxLevel < 2) maxLevel = 2;
            int start = Math.Clamp(currentLevel, 1, maxLevel - 1);
            int last = Math.Min(maxLevel - 1, start + 9);
            float total = 0f;
            // 逐级调 Need：跨 20 级边界时天然前段折、后段不折（吸环溢出「跟折」口径 D2）
            for (int i = start; i <= last; i++) total += Need(i, curveBase, curvePow, earlyLevelThreshold, earlyMult);
            return total;
        }

        public static int LevelCap(int rings, int maxLevel = 99)
        {
            int cap = 10 * (Math.Max(0, rings) + 1);
            if (cap > maxLevel) cap = maxLevel;
            return cap;
        }

        // 吸收第 N 环（N = 已吸收数 + 1）所需等级 = 当前等级上限 10*N（首环 Lv.10、第 9 环 Lv.90；
        // 受 maxLevel 封顶时退化为 maxLevel，见下方不死锁说明）。
        // 等价性推导：因「角色等级 ≤ LevelCap 恒成立」（SoulProgression.ApplyXp 与读档钳制都把等级压在
        // LevelCap 之下），判据 level ≥ LevelCap(ringsAbsorbed, maxLevel) 恰好等价于
        // 「必须先把当前上限练满，才能吸下一环」——这就是设计文档「每 10 级一环」的机器口径。
        // 因此本函数直接复用 LevelCap，**不写第二份 10*N 常量**：两处各写一份会让参数化（[魂环] 最大魂环数、
        // [成长]魂力等级上限）下的钳制口径漂移。
        public static int RequiredLevelForNextRing(int ringsAbsorbed, int maxLevel = 99)
        {
            // 防御口径与 NextTenLevelsTotalXp 的「maxLevel < 2 退化为 2」一致：配置异常时不让上限比 1 级还低；
            // ringsAbsorbed < 0 由 LevelCap 内的 Math.Max(0, rings) 收敛（与等级上限派生同源，不另判一次）。
            if (maxLevel < 2) maxLevel = 2;
            return LevelCap(ringsAbsorbed, maxLevel);
        }

        // 吸收闸判据（宿主四道闸共用，纯函数便于离线真值表测试）。
        // maxLevel 必须与 SoulState.LevelCap 消费链同源（cfg [成长]魂力等级上限），不得硬编码 99。
        public static bool CanAbsorbRingAtLevel(int level, int ringsAbsorbed, int maxLevel = 99)
        {
            return level >= RequiredLevelForNextRing(ringsAbsorbed, maxLevel);
        }

        // C05/S8：「世界 Boss 经验倍率」的 Boss 判据（2026-12-17 监工裁定，纯技术口径、可推翻）。
        // 原版 Character.IsBoss()（m_boss 旗标）实测覆盖 **12 个** Character prefab：8 个进度 Boss（bossOrder 1..8）
        // ＋ 冰霜之王前两阶段 FrozenKing / FrozenKing_p2 ＋ Hive / TheHive（这 4 个 m_boss=1 但 bossOrder=0）。
        // 若只判 IsBoss()，冰霜之王三阶段会在 p1/p2/p3 各结算一次 ×3 经验（一场 Boss 战拿三次倍率）；
        // 收紧为「m_boss 且 bossOrder > 0」后恰是 8 个世界 Boss：第 8 位实核为 FrozenKing_p3（bossOrder=8），
        // 而 JotunWarrior 实测 m_boss=0 / bossOrder=0（不是世界 Boss）。
        // 推翻方式：宿主 RewardKill 改回只传 victim.IsBoss()（KillXp 的 isBoss 形参语义不变）。
        public static bool IsWorldBossForXp(bool isBoss, int bossOrder)
        {
            return isBoss && bossOrder > 0;
        }

        // 击杀经验：按怪物年份对数成长（Scheme A），彻底退役旧 XpPerMonsterLevel 线性逻辑
        // starLevel 为 Valheim Character.GetLevel()：1=0 星、2=1 星、3=2 星
        public static float KillXp(
            float year,
            bool isElite,
            int starLevel,
            float xpBase = 30f,
            float xpPerLogYear = 120f,
            float eliteMult = 2.5f,
            bool isBoss = false,
            float bossMult = 1f)
        {
            float baseXp = year <= 10f ? xpBase : xpBase + xpPerLogYear * MathF.Log10(year / 10f);
            float starMult = starLevel <= 1 ? 1.0f : (starLevel == 2 ? 1.5f : 2.2f);
            float xp = baseXp * (isElite ? eliteMult : 1f) * starMult;
            // C05/S8：Boss 专用倍率（仅当「被击杀者是世界 Boss」时生效）。
            // 与精英倍率**相乘、不设上限**：Boss 恰被掷成精英时 = bossMult × eliteMult（默认 3.0 × 2.5 = 7.5 倍）。
            // 非 Boss 不碰这个乘区 ⇒ 与旧公式逐值相同（同值回归由 KillXp 测试钉住）。
            if (isBoss) xp *= bossMult;
            return MathF.Max(1f, xp);
        }

        // 吸环溢出：锚定下一段 10 级总经验的 30% × (魂环年份 / 当前槽位上限)，比例钳在 10%~45%
        public static float OverflowXp(
            float year,
            float slotCap,
            int currentLevel,
            int maxLevel = 99,
            float curveBase = 320f,
            float curvePow = 0.90f,
            int earlyLevelThreshold = DefaultEarlyLevelThreshold,
            float earlyMult = DefaultEarlyMult)
        {
            float ratio = Math.Clamp(0.30f * (year / MathF.Max(1f, slotCap)), 0.10f, 0.45f);
            return NextTenLevelsTotalXp(currentLevel, maxLevel, curveBase, curvePow, earlyLevelThreshold, earlyMult) * ratio;
        }

        public static void ApplyXp(
            int maxLevel,
            int rings,
            ref int level,
            ref float exp,
            Action<int> onLevelUp,
            float curveBase = 320f,
            float curvePow = 0.90f,
            int earlyLevelThreshold = DefaultEarlyLevelThreshold,
            float earlyMult = DefaultEarlyMult)
        {
            int cap = LevelCap(rings, maxLevel);
            int guard = 0;
            // 四处 Need 必须同一组折扣参数：否则「扣的经验」与「钳的上限」不同源
            while (level < cap && level < maxLevel && exp >= Need(level, curveBase, curvePow, earlyLevelThreshold, earlyMult) && guard++ < 200)
            {
                exp -= Need(level, curveBase, curvePow, earlyLevelThreshold, earlyMult);
                level++;
                if (onLevelUp != null) onLevelUp(level);
            }
            float needAtLevel = Need(level, curveBase, curvePow, earlyLevelThreshold, earlyMult);
            if (level >= cap && exp > needAtLevel) exp = needAtLevel;
            if (level >= maxLevel) exp = Math.Min(exp, Need(maxLevel, curveBase, curvePow, earlyLevelThreshold, earlyMult));
        }

        // ---------- 十阶称号（M8-16 配置化：Rank.Titles / Rank.Thresholds 房主同步）----------
        // 出厂默认与 0.99 硬编码逐字一致：9 段阈值 91/81/71/61/51/41/31/21/11 + 名称表末项兜底「魂士」。
        // 配置表经宿主解析后写入注入点（ConfiguredTitleThresholds / ConfiguredTitles），纯核心不碰 BepInEx；
        // 所有消费端（SoulState.Title 薄包装 + CharStatsViewModel fallback）继续走 Title(level) 单一真源。
        public static readonly string[] DefaultTitles = new string[] { "封号斗罗", "魂斗罗", "魂圣", "魂帝", "魂王", "魂宗", "魂尊", "大魂师", "魂师", "魂士" };

        public static readonly int[] DefaultTitleThresholds = new int[] { 91, 81, 71, 61, 51, 41, 31, 21, 11 };

        // 配置注入点：宿主（DouluoDalu.cs）在配置绑定后与 CoopSyncManager.OnConfigSynced 各重算一次（仿 RingCaps 先例）。
        // null = 未配置/解析失败 → Title 回落出厂默认表。
        public static int[] ConfiguredTitleThresholds = null;

        public static string[] ConfiguredTitles = null;

        // 称号表解析：兼容全角逗号；空段跳过；全空 → null（调用方回落出厂默认）。
        public static string[] ParseTitles(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Replace('，', ',').Split(',');
            var list = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string title = parts[i].Trim();
                if (title.Length > 0) list.Add(title);
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        // 阈值表解析：兼容全角逗号；只收 [1, 99] 整数段（等级域上下界），其余跳过；全空 → null。
        public static int[] ParseTitleThresholds(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Replace('，', ',').Split(',');
            var list = new List<int>();
            for (int i = 0; i < parts.Length; i++)
            {
                int value;
                if (int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                    && value >= 1 && value <= 99)
                {
                    list.Add(value);
                }
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        // MaxLevel 联动：等级被 LevelCap/魂力等级上限封顶，阈值 > maxLevel 的档位永不触发。
        // 宿主据此逐条告警（房主表本身不改动，同步语义不歧义）。
        public static int[] UnreachableThresholds(int[] thresholds, int maxLevel)
        {
            var list = new List<int>();
            if (thresholds == null) return list.ToArray();
            for (int i = 0; i < thresholds.Length; i++)
            {
                if (thresholds[i] > maxLevel) list.Add(thresholds[i]);
            }
            return list.ToArray();
        }

        public static string Title(int level)
        {
            int[] thresholds = ConfiguredTitleThresholds;
            string[] titles = ConfiguredTitles;
            if (thresholds == null || titles == null)
            {
                thresholds = DefaultTitleThresholds;
                titles = DefaultTitles;
            }
            return Title(level, thresholds, titles);
        }

        // 可注入重载（xUnit 与无配置环境）：取「level ≥ 阈值」的档位中阈值最大者（等价降序匹配，
        // 对乱序/重复阈值天然收敛）；兜底 = 名称表末项；长度不一致按较短侧配对，多余忽略；
        // 阈值 <1 或 >99 的档位跳过（收敛不崩）。
        public static string Title(int level, int[] thresholds, string[] titles)
        {
            string fallback = (titles != null && titles.Length > 0) ? titles[titles.Length - 1] : "魂士";
            if (thresholds == null || thresholds.Length == 0 || titles == null || titles.Length == 0) return fallback;
            int count = Math.Min(thresholds.Length, titles.Length);
            int bestThreshold = int.MinValue;
            string bestTitle = fallback;
            for (int i = 0; i < count; i++)
            {
                int threshold = thresholds[i];
                string title = titles[i];
                if (threshold < 1 || threshold > 99) continue;
                if (string.IsNullOrEmpty(title)) continue;
                if (level >= threshold && threshold >= bestThreshold)
                {
                    bestThreshold = threshold;
                    bestTitle = title;
                }
            }
            return bestTitle;
        }

        public static string FormatCooldowns(IDictionary<int, float> cooldowns, float now)
        {
            if (cooldowns == null || cooldowns.Count == 0) return "";
            var parts = new List<string>();
            foreach (var kv in cooldowns)
            {
                // G44（12 单 c 片）：合成负键（-1000-slot）不落盘——Cooldowns 账本语义只有正 Order（TrueBodyInput
                // 的 -1/-2 用自持字典，绝不写 soul.Cooldowns），任何负键都是运行期临时桶，写进 dd_cd 会变成「看不见的冷却」。
                if (kv.Key < 0) continue;
                float rem = kv.Value - now;
                if (rem > 0.5f)
                    parts.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + ":" + rem.ToString("0.0", CultureInfo.InvariantCulture));
            }
            return string.Join(";", parts.ToArray());
        }

        public static Dictionary<int, float> ParseCooldowns(string spec, float now)
        {
            var dict = new Dictionary<int, float>();
            if (string.IsNullOrEmpty(spec)) return dict;
            var parts = spec.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                var f = parts[i].Split(':');
                if (f.Length != 2) continue;
                int slot;
                float rem;
                if (int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)
                    && float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out rem) && rem > 0f)
                {
                    dict[slot] = now + rem;
                }
            }
            return dict;
        }
    }
}
