using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DouluoDalu
{
    // 怪种锚点（怪物年份体系二期 issue 01，拍板①「温和钳制」）：纯规则零 Unity 依赖
    //
    // 背景：一期只按 Heightmap.FindBiome(怪物坐标) 取生态区间掷年份，于是
    //   ① 灰宝宝/鹿/野猪这类弱怪站在灰烬之地也会掷出 30 万年（弱怪强度不该随生态走）；
    //   ② Boss/Aspect/事件怪被事件或玩家召唤到异生态时，FindBiome 读的是「脚下地表」而不是「老家」，
    //      于是吃错区间（防这个误判必须显式锚定）。
    //
    // 两类锚点：
    //   Cap       —— 弱怪钳制：**只在青青草原（Meadows）生效**（生态判定来自宿主掷年时传入的生态键，不看怪物坐标）
    //   BiomeLock —— 强怪锚定：吃「老家生态」的区间（强度随生态走的强怪才用它）
    // 未收录的怪 = 直通所在生态全区间（Troll/StoneGolem/Fuling 等强怪走这条）。
    //
    // ★ 尘 2026-12-02 第 2 次拍板（口径变更）：**黑森林往上不再钳制**。
    //   BlackForest/Swamp/Mountain/Plains/Mistlands/Ashlands/DeepNorth/Ocean 里，弱怪完全直通所在生态区间
    //   （含精英段）；Cap 表 35 条条目**保留不动**（弱怪身份真源不变），只把生效条件收窄到 `CapBiome = "Meadows"`。
    //   当下草原默认区间 10-400/500-900 天然低于 1000，所以这个钳制**当前是无声的**（拍板保留的机制）——
    //   将来若草原区间被抬高（或政策改回多生态），ApplyCap 会自动生效，无需再动结构。
    //
    // 优先级（拍板①字面）：cfg 显式 > 怪种锚点 > 生态默认 > 草地兜底。
    // 合并只发生在宿主 MonsterYear.RollYear 一处，本文件只提供判据（纯函数，可离线锁定）。
    //
    // 档位边界单源纪律：表里的 CapExclusive 是「锚点政策值」，不是第二份档位边界实现；
    // 档位真源仍是 MonsterScalingRules.TierName（100/1000/10000/100000/1000000），
    // 测试用 TierName(CapExclusive-1) / TierName(CapExclusive) 当 oracle 做跨档一致性断言。
    // 区间值也不复制：BiomeLock 的区间由宿主按同一优先级解析后传入（HomeBiome 键直接复用
    // MonsterScalingRules.DefaultBiomeRanges 的九键）。
    //
    // 表键 = prefab 内部名（宿主取法：`ZNetScene.instance.GetPrefab(zdo.GetPrefab()).name`，
    //       即**预制体资产名 = ZNetScene 注册键**；注：工单原写的 GetPrefabName(hash) 在 assembly_valheim.dll
    //       里并不存在，详见 src/MonsterYear.cs EnsureInfo 与 docs/参数契约.md §10.4 的施工偏差记录），
    // 绝不用 m_name 本地化 token（$enemy_xxx）。大小写敏感（StringComparer.Ordinal）——写错大小写
    // 会静默直通，所以见 tests/MonsterAnchorRulesTests.cs 的表完整性断言。
    //
    // prefab 真名核实来源（静态，不启动游戏）：游戏资产清单
    // valheim_Data/StreamingAssets/SoftRef/manifest_extended 的 "path in bundle: Assets/Characters/...prefab"
    // 条目（施工单要求的「反编译/静态方式」；本机 Unity 6 的 bundle 已加密，不能直接解包，
    // 但 manifest_extended 是纯文本资产清单，预制体名一一在册）。
    public enum MonsterAnchorKind
    {
        // 弱怪钳制：把所在生态区间整段压进低位档（**仅在 CapBiome = 青青草原生效**）
        Cap = 0,

        // 强怪锚定：改吃老家生态区间（防被召唤/事件刷到异生态时误判）
        BiomeLock = 1,
    }

    public readonly struct MonsterAnchor
    {
        public readonly MonsterAnchorKind Kind;

        // Cap 用：排他上界（1000 = 百年档内，10000 = 千年档内）；实际钳制上限 = CapExclusive - 1
        public readonly int CapExclusive;

        // BiomeLock 用：老家生态键（与 MonsterScalingRules.DefaultBiomeRanges 同键，如 "Meadows"）
        public readonly string HomeBiome;

        private MonsterAnchor(MonsterAnchorKind kind, int capExclusive, string homeBiome)
        {
            Kind = kind;
            CapExclusive = capExclusive;
            HomeBiome = homeBiome;
        }

        public static MonsterAnchor Cap(int capExclusive)
        {
            return new MonsterAnchor(MonsterAnchorKind.Cap, capExclusive, null);
        }

        public static MonsterAnchor Lock(string homeBiome)
        {
            return new MonsterAnchor(MonsterAnchorKind.BiomeLock, 0, homeBiome);
        }
    }

    public static class MonsterAnchorRules
    {
        // 档位政策值：排他上界。1000 → 钳到 999（百年档内）；10000 → 钳到 9999（千年档内）
        public const int CapCentury = 1000;
        public const int CapMillennium = 10000;

        // Cap 钳制的**生效生态**（尘 2026-12-02 第 2 次拍板：仅青青草原；黑森林往上弱怪完全直通）
        // 值 = Core 生态表键（与 MonsterScalingRules.DefaultBiomeRanges 同键），不是 Heightmap.Biome 枚举值
        //——Core 必须零 Unity 依赖，宿主把枚举通过 BiomeKey() 转成键后传入。
        public const string CapBiome = "Meadows";

        // 该生态是否让 Cap 生效（单源判据，宁可写成函数也不让宿主自己拼字符串比较）
        public static bool IsCapActiveBiome(string biomeKey)
        {
            return string.Equals(biomeKey, CapBiome, StringComparison.Ordinal);
        }

        // 锚点表：一怪一条目（同一 prefab 不得同时 Cap + BiomeLock，字典键唯一天然保证）
        public static readonly IReadOnlyDictionary<string, MonsterAnchor> Anchors =
            new ReadOnlyDictionary<string, MonsterAnchor>(new Dictionary<string, MonsterAnchor>(StringComparer.Ordinal)
            {
                // ---------- A. 弱怪钳制（只在青青草原生效；其余生态弱怪完全直通） ----------
                // 拍板①原本想要「弱怪在哪都不膨胀」；2026-12-02 第 2 次拍板把生效面收窄到草原后，
                // 灰烬之地的野猪会真的变成 30 万年（尘明确接受）。表条目保留，作为「草原内底位档」身份真源。
                { "Boar", MonsterAnchor.Cap(CapCentury) },
                { "Deer", MonsterAnchor.Cap(CapCentury) },
                // 白鹿：同种稀有变体（无独立 spawner），与 Deer 同档，不该因生态膨胀
                { "Deer_White", MonsterAnchor.Cap(CapCentury) },
                { "Greyling", MonsterAnchor.Cap(CapCentury) },
                { "Greydwarf", MonsterAnchor.Cap(CapCentury) },
                // Greydwarf 系精英/萨满略放宽到千年档内（草案默认值：系内精英比基体强一档）
                { "Greydwarf_Elite", MonsterAnchor.Cap(CapMillennium) },
                { "Greydwarf_Shaman", MonsterAnchor.Cap(CapMillennium) },
                // 极北（Deep North）活性生成变体：同一批灰矮人一旦落在终局生态，年份能掷到几十万，
                // 正是本单要治的病 → 按基体同档（灰矮人百年档内、萨满千年档内）。
                { "Greydwarf_Frozen", MonsterAnchor.Cap(CapCentury) },
                { "Greydwarf_Shaman_Frozen", MonsterAnchor.Cap(CapMillennium) },
                // 水边/极北被动小怪
                { "Neck", MonsterAnchor.Cap(CapCentury) },
                { "Hare", MonsterAnchor.Cap(CapCentury) },
                { "Seal", MonsterAnchor.Cap(CapCentury) },
                // 迷雾之地小怪
                { "Tick", MonsterAnchor.Cap(CapCentury) },
                { "SeekerBrood", MonsterAnchor.Cap(CapCentury) },
                // 地下城小怪（显式条目即满足「地下城怪」义务）
                { "Bat", MonsterAnchor.Cap(CapCentury) },
                // 沼泽蝙蝠：同种生态变体，与 Bat 同档
                { "Bat_Swamp", MonsterAnchor.Cap(CapCentury) },
                { "Surtling", MonsterAnchor.Cap(CapCentury) },
                // 墓地/夜间幽灵（Spawner_Ghost / Spawner_Ghost_sleeping 活跃生成）：地下城小怪同档
                { "Ghost", MonsterAnchor.Cap(CapMillennium) },
                // 软泥系（草案：千年档内）
                { "Blob", MonsterAnchor.Cap(CapMillennium) },
                { "BlobElite", MonsterAnchor.Cap(CapMillennium) },
                // 焦油软泥（Spawner_BlobTar / _respawn_30 活跃生成）：软泥系同档
                { "BlobTar", MonsterAnchor.Cap(CapMillennium) },
                { "Leech", MonsterAnchor.Cap(CapMillennium) },
                // 洞窟水蛭（Spawner_Leech_cave 活跃生成）：水蛭系同档
                { "Leech_cave", MonsterAnchor.Cap(CapMillennium) },
                // 骷髅系：地下城/夜间骷髅（显式条目；钳制即锚定，不另 BiomeLock）
                { "Skeleton", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Poison", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Meadows", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Mountains", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Swamps", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_NoArcher", MonsterAnchor.Cap(CapMillennium) },
                // 夜间生成器的无弓变体（Spawner_Skeleton_*_night_noarcher 活跃生成）：与同名带弓变体同档
                { "Skeleton_Meadows_noarcher", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Mountains_noarcher", MonsterAnchor.Cap(CapMillennium) },
                { "Skeleton_Swamps_noarcher", MonsterAnchor.Cap(CapMillennium) },
                // 平原蚊（草案：危险但体型小，尘可改直通）
                { "Deathsquito", MonsterAnchor.Cap(CapMillennium) },
                // 灰烬之地最弱：lava 软泥 + Twitcher
                { "BlobLava", MonsterAnchor.Cap(CapMillennium) },
                { "Charred_Twitcher", MonsterAnchor.Cap(CapMillennium) },

                // ---------- C. 特殊怪显式锚定（Kind=BiomeLock，防 FindBiome 按玩家站的地表误判） ----------
                // Boss 8/8：召唤/事件刷到异生态仍吃老家区间
                { "Eikthyr", MonsterAnchor.Lock("Meadows") },
                { "gd_king", MonsterAnchor.Lock("BlackForest") },
                { "Bonemass", MonsterAnchor.Lock("Swamp") },
                { "Dragon", MonsterAnchor.Lock("Mountain") },
                { "GoblinKing", MonsterAnchor.Lock("Plains") },
                { "SeekerQueen", MonsterAnchor.Lock("Mistlands") },
                { "Fader", MonsterAnchor.Lock("Ashlands") },
                { "JotunWarrior", MonsterAnchor.Lock("DeepNorth") },
                // Aspect ×7：极北终局 Boss（FrozenKing）召唤的历代 Boss 残影，老家 = 极北
                // （预制体在 Assets/Characters/FrozenKing/BossAspects/ 下，共 7 只，均已静态核实真名）
                { "Aspect_Eikthyr", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_Elder", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_Bonemass", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_Moder", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_Yagluth", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_SeekerQueen", MonsterAnchor.Lock("DeepNorth") },
                { "Aspect_Fader", MonsterAnchor.Lock("DeepNorth") },
                // 事件怪「猎杀」狼群：事件会在玩家所在生态刷狼（可能在草地），锚回高山老家
                // 后果（拍板字面，如实记录）：黑森林洞穴里的狼也吃高山区间；尘可逐行改表豁免。
                { "Wolf", MonsterAnchor.Lock("Mountain") },
                // 山间洞穴 cultist 头目（Hildir 迷你 Boss 之一）
                { "Fenring", MonsterAnchor.Lock("Mountain") },

                // 待端内核：Hildir 迷你 Boss 其余条目本波**不收录**（=豁免，直通 FindBiome）。
                // 预制体真名已静态核实（存在性无争议）：
                //   Fenring_Cultist_Hildir / Fenring_Cultist_Hildir_nochest（雪山洞窟）
                //   GoblinBrute_Hildir / GoblinShaman_Hildir / GoblinShaman_Staff_Hildir / GoblinBruteBros
                //   Skeleton_Hildir / Skeleton_Hildir_nochest
                // 缺的是「洞穴 ↔ 生态」映射的静态依据（加密 bundle 读不到 Location 的 m_biome 字段；
                // 三个洞穴是 DG_Hildir_Cave / DG_Hildir_ForestCrypt / DG_Hildir_PlainsFortress，
                // 但哪个 Boss 进哪个洞无法静态确认）→ 不凭印象抄生态，留波 B 端内一次性核对后再逐行补表。
                // 它们生成本来就在自身洞穴地表之下，FindBiome 读到的是洞穴所在生态、本来就对，
                // 所以「无条目直通」在核对前是安全取向。

                // ---------- D. 显式豁免（无条目 = 直通所在生态区间；逐条留记录，禁沉默遗漏） ----------
                // 生态专属/召唤用骷髅变体（刻意不钳）：
                //   Skeleton_DeepNorth（极北骷髅，本该吃极北百万年档）、Skeleton_aspect（Fader 战召唤）、
                //   Skeleton_Hildir / Skeleton_Hildir_nochest（Hildir 洞穴 Boss 房）、Skeleton_Friendly（召唤友军）。
                // 其它已静态核实存在、但本波刻意不收录的变体（逐条给理由）：
                //   BlobFrost        —— 只有孤立预制体（无专属 spawner、无攻击/死亡特效家族），未证活跃自然生成。
                //   BlobMork / BlobMorkMini —— Morkhalla 场景专属变体（同目录另有 BlobMorkBig 道具），无独立 spawner，
                //                     所在生态无法静态确认（加密包）→ 随生态走，待端内见过真身再定。
                //   Ghost_old        —— 旧版遗留幽灵预制体（无专属 spawner、无独立 fx），疑未启用。
                //   Ghost_Void       —— 有专属 Spawner_Ghost_Void（活跃生成），但属高生态专属变体、非草案点名的地下城小怪。
                //   Seal_Pup / Boar_piggy / Wolf_cub —— 繁殖幼崽变体（有 ragdoll、无独立 spawner），归 issue 02 驯养/繁殖域。
                // 待端内核：波 B 端内回归时逐名核对上述豁免项是否也该钳制（改了只动本表 + 测试，不动架构）。
            });

        // null/空/未知 → false（宿主据此直通所在生态区间）
        public static bool TryGetAnchor(string prefabName, out MonsterAnchor anchor)
        {
            anchor = default;
            if (string.IsNullOrEmpty(prefabName)) return false;
            return Anchors.TryGetValue(prefabName, out anchor);
        }

        // 世界 Boss 名单（8 只，与上表 C 段 Boss 条目一一对应；2026-12-20 尘拍板「Boss 精英年份直接生成
        // 下一个地区极限年份」的「只对 Boss」判据单源，宿主不得再抄一份）。
        // 本表只存「是不是那 8 只」；老家生态键仍只存锚点表一份（由 TryGetAnchor 取 BiomeLock 的 HomeBiome）。
        // 刻意不列入：Aspect ×7（极北 Boss 残影，本批「极限年」口径只对 8 只世界 Boss 生效，Aspect 照旧区间随机）、
        // FrozenKing_p3（原版 m_boss 标记但不是锚点表 C 段那 8 只 Boss）。
        private static readonly HashSet<string> s_worldBossPrefabs = new HashSet<string>(StringComparer.Ordinal)
        {
            "Eikthyr", "gd_king", "Bonemass", "Dragon", "GoblinKing", "SeekerQueen", "Fader", "JotunWarrior"
        };

        // 是否世界 Boss（8 只之一）；null/空/大小写不符/未知 → false
        public static bool IsWorldBoss(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName) && s_worldBossPrefabs.Contains(prefabName);
        }

        // Boss 精英年份单源（2026-12-20 尘拍板 ＋ 当日追加口径「极北 Boss 也取最大值」）：
        //   世界 Boss 掷中精英 → 年份直接 = 「目标地区精英区间上限」（不打折、不随机、不受 skew 影响）：
        //   · 有下一地区（前 7 只 Boss）→ 目标地区 = 下一地区；
        //   · 无下一地区（极北 Boss JotunWarrior，老家 DeepNorth）→ 目标地区 = 老家自己。
        //   「目标地区是哪一个」由宿主解析好传入上限，本函数不再判「有无下一地区」：
        //   prefabName = 怪物 prefab 内部名（世界 Boss 名单判据）；
        //   eliteMax   = 目标地区精英上限（宿主 Range(目标地区) 的 emax，受 cfg 覆盖影响——Core 不硬写常量）。
        // 任一环不成立（非 Boss / 上限非法（≤0））→ false，调用方回退旧 RollWeighted。
        public static bool TryResolveBossEliteYear(string prefabName, int eliteMax, out int year)
        {
            year = 0;
            if (!IsWorldBoss(prefabName)) return false;
            if (eliteMax <= 0) return false;
            year = eliteMax;
            return true;
        }

        // 弱怪钳制：钳上界也钳下界——弱怪跨生态时整段落入低位档，而不是只压顶导致 min > max
        // 前置（ParseRange 不变量）：1 ≤ min < max、min ≤ emin < emax；capExclusive ≥ 2
        // 后置：1 ≤ nmin < nmax ≤ cap、nmin ≤ nemin < nemax ≤ cap（cap = capExclusive - 1）
        public static void ApplyCap(int min, int max, int emin, int emax, int capExclusive,
                                    out int nmin, out int nmax, out int nemin, out int nemax)
        {
            int cap = capExclusive - 1;
            // 政策值只有 1000/10000，这里只是防御非法入参，不制造第二套档位边界
            if (cap < 2) cap = 2;

            nmax = Math.Min(max, cap);
            if (nmax < 2) nmax = 2;                                  // 保证 nmax-1 ≥ 1，Clamp 区间合法
            nmin = Math.Clamp(Math.Min(min, nmax - 1), 1, nmax - 1); // 下界也钳：跨生态时 min 可能远高于 cap

            nemax = Math.Min(emax, cap);
            // 精英下界已高于钳后普通上界时（合成输入/未来区间调整），先保证 nemin < nemax 再钳
            int eliteFloor = nmin + 1;
            if (nemax < eliteFloor) nemax = Math.Min(eliteFloor, cap);
            nemin = Math.Clamp(Math.Min(emin, nemax - 1), nmin, nemax - 1);
        }

        // cfg 显式判定：cfg 原文与 Core 默认串 Ordinal 不等 = 显式（null/空 = 未显式）
        // 严格 Ordinal、不 Trim：连「只多了空格」也算显式（服主手改过就是显式，让锚点让位）
        public static bool IsExplicitOverride(string cfgSpec, string defaultSpec)
        {
            if (string.IsNullOrEmpty(cfgSpec)) return false;
            return !string.Equals(cfgSpec, defaultSpec, StringComparison.Ordinal);
        }

        // 单点合并的纯判据：宿主把「出生生态已解析区间」与「老家生态已解析区间」都算好传入
        // （home 仅 BiomeLock 时消费，可传出生值占位）；cfgExplicit=true 时无条件直通出生区间
        // biomeKey = 出生生态的 Core 表键（宿主 BiomeKey(biome)）；Cap 分支只在该键 == CapBiome（Meadows）时钳制
        public static void ApplyAnchor(bool hasAnchor, MonsterAnchor anchor, bool cfgExplicit, string biomeKey,
                                       int min, int max, int emin, int emax,
                                       int hmin, int hmax, int hemin, int hemax,
                                       out int nmin, out int nmax, out int nemin, out int nemax)
        {
            // cfg 显式 > 怪种锚点：服主权威最大，显式配置时 Cap 与 BiomeLock 一律让位
            if (!hasAnchor || cfgExplicit)
            {
                nmin = min; nmax = max; nemin = emin; nemax = emax;
                return;
            }

            switch (anchor.Kind)
            {
                case MonsterAnchorKind.Cap:
                    // 防御：default(MonsterAnchor) 恰好是 Kind=Cap + CapExclusive=0。
                    // 万一宿主误传一个未初始化的锚点（错误路径/未来重构），绝不能把怪钳成 1-2 年 → 直通。
                    if (anchor.CapExclusive < 2)
                    {
                        nmin = min; nmax = max; nemin = emin; nemax = emax;
                        return;
                    }
                    // 拍板 2026-12-02（第 2 次口径变更）：黑森林往上不再钳制，弱怪完全直通所在生态区间（含精英段）
                    if (!IsCapActiveBiome(biomeKey))
                    {
                        nmin = min; nmax = max; nemin = emin; nemax = emax;
                        return;
                    }
                    ApplyCap(min, max, emin, emax, anchor.CapExclusive, out nmin, out nmax, out nemin, out nemax);
                    return;
                case MonsterAnchorKind.BiomeLock:
                    // 老家区间原样返回（老家 cfg 显式已在宿主解析 Range 时自然压过 Core 默认）
                    nmin = hmin; nmax = hmax; nemin = hemin; nemax = hemax;
                    return;
                default:
                    // 未知类型：直通（不猜语义）
                    nmin = min; nmax = max; nemin = emin; nemax = emax;
                    return;
            }
        }
    }
}
