using System;
using System.Globalization;

namespace DouluoDalu
{
    // 小地图/大地图「当前地区年份」纯规则层（零 Unity 依赖，可离线直测）。宿主（单 3）只负责读事实 → 调本文件纯函数 → SetActive。
    //
    // ★如实性说明（审察 B2，禁把本行说成「实际掷年区间」或「唯一取区间入口」）：
    // 本行显示的是「玩家/光标所在生态的地区级普通年份区间（下限~上限）」＋一个分位上限，
    // 它是**地区级近似**，不是每只怪的精确值。与实际掷年区间有两条已知分歧：
    //   ① 怪种锚点：实际掷年走 MonsterYear.ResolveYearRange（在 Range 之上再套怪种锚点表，
    //      共 52 条 = 35 条 Cap + 17 条 BiomeLock）。17 条 BiomeLock（8 个 Boss + 7 条极北残影 +
    //      狼 + Fenring）不管出现在哪都按「老家生态」掷年。例：事件「猎杀」在黑森林刷出的狼
    //      实际按高山 4000-12000 掷年，而本行只显示黑森林 400-1200。
    //   ② 生态来源：掷年用怪自己坐标的精确生态（Heightmap.FindBiome，MonsterYear 掷年路径）；
    //      显示用玩家/光标坐标的扇区生态（原版 1 秒缓存／光标扇区），边界处两者可能不同
    //      （原版自己为此留了「GetBiome error」告警）。
    // 因此本行只能代表「该地区普通怪的大致年份范围」；文案里也不显示地区名、不显示精英区间/精英概率。
    //
    // ★显隐判据的如实说明（审察核实）：
    // 原版 Ctrl+F3 隐藏 HUD 是把 Hud.m_rootObject.localPosition 搬到 (10000,0,0)，根节点**不失活**，
    // 所以两个地图根的 activeInHierarchy 抓不住「HUD 被隐藏」那一态；
    // Hud.instance.IsVisible()（判 localPosition.x < 1000f）是**唯一手段，不是双保险**。
    //
    // ★消抖的如实说明（审察 B3 三条补强，一条都不能少）：
    //   ① 候选生态连续驻留 ≥1.5 秒才切换显示；
    //   ② 首次提交也走驻留确认（不做首帧直出）——世界加载早期原版 GetBiomeSector 三条兜底会返回
    //      EmptyMeadows / EmptyBlackForest（其 Biome 分别是 Meadows / BlackForest 的假生态），
    //      不做确认的话极北玩家进世界会先看 1.5~2.5 秒「10 - 400 年」；
    //   ③ forceReset 三个触发（玩家实例变含死亡重生／传送落地／单拍位移 > 25m）⇒ 立即清态重走驻留确认；
    //   ④ 候选变成不受支持的生态（null）⇒ 立即隐藏 + 清态（否则旧数字会长期挂在屏上）。
    //
    // ★本文件纪律：零异常拦截；不写任何幂函数调用（分位公式单源在 MonsterScalingRules.YearQuantile），
    // 不引用任何 Unity/原版类型，不出现任何联机面标识符。
    public static class BiomeYearHudRules
    {
        // 普通档「九成上限」分位：P90（改这一处即可换分位，期望表需同步重算）。
        public const float CommonUpperPercentile = 0.90f;

        // 候选生态连续驻留多久才切换显示（秒；约 1.5 个原版生态采样周期）。
        public const float DefaultHoldSeconds = 1.5f;

        // 单拍位移超过该米数 ⇒ 视为传送/快速穿越，立即清态重走驻留确认。
        public const float ForceResetDistanceMeters = 25f;

        // 宿主自轮询拍频（秒）。
        public const float TickSeconds = 0.2f;

        // 两态字号：大地图必须比常驻（小地图正下方）小（尘硬要求「大地图里面字不能太大」）。
        public const int SmallFontSize = 13;
        public const int LargeFontSize = 10;

        // 新增 cfg 开关（BindLocal，单 2）的出厂默认值单源：默认开。
        public const bool DefaultEnabled = true;

        // 文案定稿（监工裁定 B6，可推翻）：用「九成」不用「常见」（P90 语义：约九成普通怪年份 ≤ 该值）。
        // 精确串（含中文括号与空格）：`当前地区年份 {min} - {max} 年（九成 ≤{common} 年）`。
        // 禁加生态名、禁出现精英区间/精英概率（尘拍板）；单 2 的本地化值须与本模板逐字一致。
        public const string LineFormat = "当前地区年份 {0} - {1} 年（九成 ≤{2} 年）";

        // 生态准入：只有九大生态键受支持；以 MonsterScalingRules.DefaultBiomeRanges 为唯一 oracle（禁第二张表）。
        // null / "" / "None" / "All" / "Land" / 任意未知键 ⇒ false。
        public static bool IsSupportedBiomeKey(string biomeKey)
        {
            if (string.IsNullOrEmpty(biomeKey)) return false;
            return MonsterScalingRules.DefaultBiomeRanges.ContainsKey(biomeKey);
        }

        // 生态来源参数化单函数（审察 B1=b 尘拍板：大地图态跟鼠标光标走）：
        //   来源=脚下 ⇒ 用玩家所在生态（小地图常驻态，原版小地图生态名同源）；
        //   来源=光标 ⇒ 必须已探索，否则 null（原版大地图地区名在未探索处也不显示）；
        //   最终再过生态准入，不受支持一律 null（绝不把草地兜底 10-400 当某地区显示）。
        public static string ResolveSampleBiome(
            BiomeYearHudSampleSource source,
            string playerFootKey,
            string cursorKey,
            bool cursorExplored)
        {
            string key;
            if (source == BiomeYearHudSampleSource.MapCursor)
                key = cursorExplored ? cursorKey : null;
            else
                key = playerFootKey;
            return IsSupportedBiomeKey(key) ? key : null;
        }

        // 两态 → 取样来源：常驻态跟脚下，大地图态跟鼠标光标。
        public static BiomeYearHudSampleSource SampleSourceFor(BiomeYearHudMode mode)
        {
            return mode == BiomeYearHudMode.Large
                ? BiomeYearHudSampleSource.MapCursor
                : BiomeYearHudSampleSource.PlayerFoot;
        }

        // 显隐判据（纯布尔入参，逐条件可单变量反例测试）：
        // 硬条件全部为真才可能显示；任一为假 ⇒ Hidden。
        // 两个根都激活（理论双开，原版不会发生）⇒ 固定取 Small（钉住）；都未激活 ⇒ Hidden。
        // 注：「HUD 被隐藏」真正靠 HudVisible（Hud.instance.IsVisible() 的位置判据）；
        // HudUserHidden（Hud.IsUserHidden()）是用户开关态，二者都纳入、谁也不能省。
        public static BiomeYearHudMode ResolveMode(BiomeYearHudFacts facts)
        {
            if (!facts.ConfigEnabled) return BiomeYearHudMode.Hidden;
            if (!facts.HasPlayer) return BiomeYearHudMode.Hidden;
            if (facts.PlayerDead) return BiomeYearHudMode.Hidden;
            if (facts.InCutscene) return BiomeYearHudMode.Hidden;
            if (facts.HudUserHidden) return BiomeYearHudMode.Hidden;
            if (!facts.HudVisible) return BiomeYearHudMode.Hidden;
            if (facts.MenuActive) return BiomeYearHudMode.Hidden;
            if (facts.NoMap) return BiomeYearHudMode.Hidden;
            if (!facts.MinimapExists) return BiomeYearHudMode.Hidden;
            if (!facts.BiomeSupported) return BiomeYearHudMode.Hidden;
            if (facts.SmallRootActive) return BiomeYearHudMode.Small;
            if (facts.LargeRootActive) return BiomeYearHudMode.Large;
            return BiomeYearHudMode.Hidden;
        }

        // forceReset 三触发（审察 B3）：玩家实例变（含死亡重生）／传送落地／单拍位移 > 25m。
        // 位移非有限值（NaN/Inf）不触发（防御性，不抛异常）。
        public static bool ShouldForceReset(bool playerInstanceChanged, bool teleportLanded, float displacementMeters)
        {
            if (playerInstanceChanged || teleportLanded) return true;
            if (float.IsNaN(displacementMeters) || float.IsInfinity(displacementMeters)) return false;
            return displacementMeters > ForceResetDistanceMeters;
        }

        // 消抖状态机（纯函数）：入参当前状态 + 本拍候选（已过 ResolveSampleBiome，不受支持=null）+ 单调时刻 + forceReset。
        // 规则：
        //   ① forceReset ⇒ 立即清态（DisplayedKey=null / CandidateKey=null），本拍按首次处理；
        //   ② 候选不受支持（null/空串/非九大）⇒ 立即隐藏 + 清态（决策 Hide）；
        //   ③ 候选 == 当前显示 ⇒ 保持并取消挂起候选（决策 Keep）；
        //   ④ 候选 != 当前显示（含当前不显示=首次提交）⇒ 连续驻留 ≥ holdSeconds 才 Commit 切换；
        //      驻留不足或中途换候选 ⇒ 重新计时（决策 Wait）；
        //   ⑤ holdSeconds ≤ 0（或 NaN）退化为即时切换（本拍即 Commit）。
        public static BiomeYearHoldStep StepBiomeHold(
            BiomeYearHoldState state,
            string candidateKey,
            float nowSeconds,
            bool forceReset,
            float holdSeconds)
        {
            if (forceReset)
                state = default(BiomeYearHoldState);

            if (!IsSupportedBiomeKey(candidateKey))
            {
                // 不受支持：立即隐藏 + 清态（防旧数字长期与真实生态不符）
                return new BiomeYearHoldStep
                {
                    Decision = BiomeYearHoldDecision.Hide,
                    Next = default(BiomeYearHoldState),
                };
            }

            string candidate = candidateKey;
            if (state.DisplayedKey == candidate)
            {
                return new BiomeYearHoldStep
                {
                    Decision = BiomeYearHoldDecision.Keep,
                    Next = new BiomeYearHoldState
                    {
                        DisplayedKey = state.DisplayedKey,
                        CandidateKey = null,
                        CandidateSince = 0f,
                    },
                };
            }

            float hold = holdSeconds > 0f ? holdSeconds : 0f;
            float since = state.CandidateKey == candidate ? state.CandidateSince : nowSeconds;
            if (nowSeconds - since >= hold)
            {
                return new BiomeYearHoldStep
                {
                    Decision = BiomeYearHoldDecision.Commit,
                    Next = new BiomeYearHoldState
                    {
                        DisplayedKey = candidate,
                        CandidateKey = null,
                        CandidateSince = 0f,
                    },
                };
            }

            return new BiomeYearHoldStep
            {
                Decision = BiomeYearHoldDecision.Wait,
                Next = new BiomeYearHoldState
                {
                    DisplayedKey = state.DisplayedKey,
                    CandidateKey = candidate,
                    CandidateSince = since,
                },
            };
        }

        // 普通档「九成上限」单源：委托 MonsterScalingRules.YearQuantile（禁在本文件另写幂公式）。
        public static int CommonUpper(int min, int max, float skew)
        {
            return MonsterScalingRules.YearQuantile(min, max, skew, CommonUpperPercentile);
        }

        // 文案格式化（中文精确串，含中文括号与空格；不含生态名、不含「精英」字样）。
        public static string FormatLine(int min, int max, int commonUpper)
        {
            return string.Format(CultureInfo.InvariantCulture, LineFormat, min, max, commonUpper);
        }
    }

    public enum BiomeYearHudMode
    {
        Hidden = 0,
        Small = 1,
        Large = 2,
    }

    // 生态取样来源：常驻态取玩家脚下；大地图态取鼠标光标处（需已探索）。
    public enum BiomeYearHudSampleSource
    {
        PlayerFoot = 0,
        MapCursor = 1,
    }

    // 显隐判据入参：宿主逐项读原版/自身事实后填布尔，Core 不引用任何 Unity 类型。
    public struct BiomeYearHudFacts
    {
        public bool ConfigEnabled;
        public bool HasPlayer;
        public bool PlayerDead;
        public bool InCutscene;
        public bool HudUserHidden;
        public bool HudVisible;
        public bool MenuActive;
        public bool NoMap;
        public bool MinimapExists;
        public bool SmallRootActive;
        public bool LargeRootActive;
        public bool BiomeSupported;
    }

    public enum BiomeYearHoldDecision
    {
        Wait = 0,
        Commit = 1,
        Keep = 2,
        Hide = 3,
    }

    // 消抖状态：当前显示生态键（null=不显示）／正在计时的候选键（null=无）／候选起始时刻（秒）。
    public struct BiomeYearHoldState
    {
        public string DisplayedKey;
        public string CandidateKey;
        public float CandidateSince;
    }

    public struct BiomeYearHoldStep
    {
        public BiomeYearHoldDecision Decision;
        public BiomeYearHoldState Next;
    }
}
