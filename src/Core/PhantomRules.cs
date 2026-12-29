using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // 武魂拟态（虚影替身）体型分类：决定虚影挂在玩家身后的锚点/缩放/朝向方案。
    // 六类口径（尘 2026-11-25 点名，见 spec.md §2 + 05 工单范围 8）：
    //   - 人形（巨魔/灰矮人/骷髅/僵尸类）：正后方站立位，脚部略浮空；
    //   - 四足（狼/熊/猪/鹿）：身后偏上、躯体水平、头朝玩家肩方向（越肩扑击感）；
    //   - 蛇形（深海蛇/骨骺蛟龙）：盘绕竖立身后 S 形，头高于玩家头顶后侧；
    //   - 有翼（龙裔/龙母/夜蝠/灰烬之鹫）：锚点抬高，翼展避开玩家身体；
    //   - 巨型 Boss（gd_king/Jotun 等）：缩放上限 + 更远更高，可下半身渐隐半身浮现；
    //   - 小型（壁虱/血蚊/史莱姆）：放大至可辨（≥0.8m），栖肩头高度。
    public enum BodyPlan
    {
        Humanoid,
        Quadruped,
        Serpent,
        Winged,
        GiantBoss,
        Small
    }

    // 虚影锚点纯数据（全部「世界米」口径 + 玩家根坐标系 +X右/+Y上/+Z前，故正后 = -Z）。
    // 切片十d：尺寸约束（TargetHeight/MinScale/MaxScale/MinVisibleMeters）已删除——缩放系数 k 改由
    // PhantomRules.ScaleFactor 按「Boss 原大 / 大型原大 / 小兽放大」三档纯函数合成，宿主层只照单执行。
    public readonly struct PhantomAnchor
    {
        public readonly float OffsetX;            // 身后横向偏移（0=正后）
        public readonly float OffsetY;            // 锚点抬高（身后上方）
        public readonly float OffsetZ;            // 身后深度（负 = 正后）
        public readonly float YawDeg;             // 朝向偏航（0=随玩家面向）
        public readonly bool HalfBodyFade;        // 下半身截断/渐隐标记：蛇形恒截断下半段只留上半身、巨型 Boss 超屏 45% 才渐隐（y<玩家脚+0.5m alpha 置 0）。需 y 基 alpha，06 定制 shader 评估，本片仅落表标记。

        public PhantomAnchor(float offsetX, float offsetY, float offsetZ, float yawDeg, bool halfBodyFade)
        {
            OffsetX = offsetX;
            OffsetY = offsetY;
            OffsetZ = offsetZ;
            YawDeg = yawDeg;
            HalfBodyFade = halfBodyFade;
        }
    }

    // 虚影包围盒三元组（世界米口径；宽=x 横 / 高=y 纵 / 深=z 前后）。
    // 切片七：缩放基轴选择需要全三维（四足按水平主尺寸、有翼按翼展），不再只看高度。
    public readonly struct Bounds3
    {
        public readonly float Width;   // x：横向（有翼翼展口径）
        public readonly float Height;  // y：纵向（肩高/体高口径）
        public readonly float Depth;   // z：前后（四足体长口径之一）

        public Bounds3(float width, float height, float depth)
        {
            Width = width;
            Height = height;
            Depth = depth;
        }

        // 水平主尺寸：x/z 较大者（四足体长约束用）
        public float MaxHorizontal { get { return Math.Max(Width, Depth); } }

        // 是否可测：高度有限正数且 > MinMeasurableBoundsHeight（与旧单高度口径一致）
        public bool IsMeasurable
        {
            get { return Scale3.IsFinite(Height) && Height > PhantomRules.MinMeasurableBoundsHeight; }
        }
    }

    // M7-05 精修r2：每兽虚影调参 override（dy=垂直偏移米 / scale=尺寸乘数，叠在巨大化 k 之上）。
    // 纯数据，默认 Dy=0、Scale=1（零偏移原大）；越界值由 PhantomRules.ClampTuneDy/ClampTuneScale 收敛。
    public readonly struct PhantomTune
    {
        public readonly float Dy;      // 垂直偏移（米），叠在锚点 OffsetY 之上；正=抬升、负=下移
        public readonly float Scale;   // 尺寸乘数，叠在巨大化 k 之上（最终缩放 = k × Scale）

        public PhantomTune(float dy, float scale)
        {
            Dy = dy;
            Scale = scale;
        }

        public static PhantomTune Default { get { return new PhantomTune(0f, 1f); } }

        public bool IsDefault { get { return Dy == 0f && Scale == 1f; } }

        public override string ToString()
        {
            return "dy=" + Dy.ToString("0.###", CultureInfo.InvariantCulture)
                + " scale=" + Scale.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    // 虚影体型分类 + 锚点规则的纯真源（零 Unity/BepInEx 依赖，离线可测）。
    // 与 BeastFormRules.s_prefabs 映射一一对应：36 只 beast/boss（B01~B28 / S01~S08）逐只分类，
    // 未映射/未知 ID 一律返回 null（宿主据此不显现；魂环浮起不依赖本映射，切片二照常）。
    public static class PhantomRules
    {
        public const float MinMeasurableBoundsHeight = 0.2f; // 包围盒实测高度下限（低于此视为不可测）

        // M7-05 切片十d（尘改向：虚影巨大化）：三档尺寸规则取代切片六/七/八的防挡屏上限
        // （TargetHeight/MinScale/MaxScale/MinVisibleMeters/GlobalMaxHeight/QuadrupedMaxLength/WingedMaxSpan 全部删除）。
        //   - Boss（GiantBoss BodyPlan）→ 原大（k=1，如 S04 龙原生翼展 38m/高 15m 全保留）；
        //   - nativeH ≥ PlayerReferenceHeightMeters（本体本就≥玩家的大型兽）→ 原大（k=1）；
        //   - 否则（本体小于玩家的小型兽）→ worldH = PlayerReferenceHeightMeters × SmallBeastPlayerFactor（默认 1.8×3.0=5.4m）。
        public const float PlayerReferenceHeightMeters = 1.8f; // 玩家参考身高（口径注记：Core 常量固定，勿运行时测量引入抖动）
        public const float SmallBeastPlayerFactor = 3.0f;      // 小型兽放大系数（worldH = 玩家参考身高 × 此值，cfg 可调）

        // M7-05 切片六（初筛缺陷修复）：相机距离→alpha 曲线（纯函数，离线可测）。
        // 切片八：淡出阈值随虚影世界高缩放；切片十f：阈值加帽（hideDist≤2.0/fadeStart≤4.0）且度量改相机→包围盒中心（见 CameraAlphaFactor）。
        public const float CameraFadeHiddenMeters = 1.2f;    // 相机距离 <= 此值：虚影完全隐藏（factor 0）
        public const float CameraFadeFullMeters = 2.0f;      // 相机距离 >= 此值：恢复目标 alpha（factor 1）；3.5m 及以上自然恒为目标 alpha
        public const float CameraHideHeightFactor = 0.45f;   // hideDist = max(1.2, min(worldH × 0.45, CameraHideHeightCapMeters))
        public const float CameraFadeHeightFactor = 0.9f;    // fadeStart = max(2.0, min(worldH × 0.9, CameraFadeHeightCapMeters))
        public const float CameraHideHeightCapMeters = 2.0f; // 切片十f：hideDist 高度缩放项上限（worldH×0.45 顶到 2.0）
        public const float CameraFadeHeightCapMeters = 4.0f; // 切片十f：fadeStart 高度缩放项上限（worldH×0.9 顶到 4.0）

        // M7-05 切片二：怪物音效 + 防重叠节流（纯函数真源，零 Unity 依赖，离线可测）
        public const float DefaultPhantomVolume = 0.8f;         // 虚影叫声默认音量（[虚影视觉] 虚影音量）
        public const float DefaultSoundThrottleSeconds = 0.8f;  // 叫声最小间隔默认（[虚影视觉] 叫声间隔秒数）

        // M7-05 切片十b：扩大演出——起点缩放系数（满尺寸 × 0.3）。
        // 切片十d：终值 k 由 ScaleFactor 三档规则合成，本系数只作用于演出插值起点，不改变终值。
        public const float GrowStartFactor = 0.3f;

        // M7-05 切片十b2（尘改向）：扩大独立时长（秒）。扩大与 alpha 渐入解耦——alpha 渐入仍 0.5s（FadeInSeconds），
        // 扩大 0.25s 更快完成（切片十e：亮相摆动作改到扩大启动触发，见 ShouldTriggerEntrancePose）。
        public const float GrowSeconds = 0.25f;

        // M7-05 切片十e（尘拍板）：满尺寸驻留默认秒数（从扩大 0.25s 完成起算，区间口径 0.5~0.8s）。
        // 宿主层 SpiritPhantom.HoldSeconds 越界自动收敛到 [0.1, 30]，cfg 默认值取此常量（零魔数漂移）。
        public const float DefaultHoldSeconds = 0.7f;

        // ---------- 36 只 beast/boss 逐只分类表（依据 s_prefabs 对应原版怪物真实体型判断） ----------

        private static readonly Dictionary<string, BodyPlan> s_plans = new Dictionary<string, BodyPlan>(StringComparer.OrdinalIgnoreCase)
        {
            // B01~B17 基础兽武魂
            { "B01", BodyPlan.Quadruped },  // Wolf 狼：四足犬科
            { "B02", BodyPlan.Quadruped },  // Bjorn 熊：四足
            { "B03", BodyPlan.Quadruped },  // Boar 野猪：四足
            { "B04", BodyPlan.Quadruped },  // Deer 鹿：四足
            { "B05", BodyPlan.Winged },     // Hatchling 霜龙雏龙：带翼飞龙
            { "B06", BodyPlan.Serpent },    // Serpent 深海蛇：蛇形
            { "B07", BodyPlan.Quadruped },  // Lox 铁背牦牛：四足
            { "B08", BodyPlan.Humanoid },   // Troll 山岳巨魔：双足人形
            { "B09", BodyPlan.Humanoid },   // Greydwarf 灰矮人：双足人形
            { "B10", BodyPlan.Humanoid },   // Skeleton 白骨：双足人形
            { "B11", BodyPlan.Humanoid },   // StoneGolem 石魔哥伦：双足人形巨像
            { "B12", BodyPlan.Small },      // Deathsquito 血蚊：小型飞虫
            { "B13", BodyPlan.Winged },     // Bat 夜蝠：有翼
            { "B14", BodyPlan.Humanoid },   // Wraith 怨灵：浮空双足人形
            { "B15", BodyPlan.Small },      // Blob 剧毒史莱姆：小型团块
            { "B16", BodyPlan.Quadruped },  // Seeker 邪蛛探索者：六足大型昆虫、水平身躯越肩扑击感同四足
            { "B17", BodyPlan.Humanoid },   // Troll 冰霜巨魔：双足人形
            // B18~B28 灰烬之地兽武魂
            { "B18", BodyPlan.Quadruped },  // Fenring 芬里：四足巨狼
            { "B19", BodyPlan.Quadruped },  // Asksvin 灰烬刚鬣：四足
            { "B20", BodyPlan.Winged },     // Gjall 壁虱后：巨型浮空飞虫，锚点抬高
            { "B21", BodyPlan.Small },      // Tick 壁虱幼虫：小型
            { "B22", BodyPlan.Humanoid },   // Dverger 矮人：双足人形
            { "B23", BodyPlan.Serpent },    // BonemawSerpent 骨骺蛟龙：蛇形
            { "B24", BodyPlan.Humanoid },   // Elaking 厄妖：冰霜巨汉人形
            { "B25", BodyPlan.Quadruped },  // Unbjorn 恶骨：亡灵四足熊
            { "B26", BodyPlan.Winged },     // Volture 灰烬之鹫：有翼猛禽
            { "B27", BodyPlan.Humanoid },   // Barka 灰巨人：双足树巨人形
            { "B28", BodyPlan.Humanoid },   // Charred_Melee 灰烬僵尸：双足人形
            // S01~S08 Boss 武魂
            { "S01", BodyPlan.Quadruped },  // Eikthyr 赤血灵鹿：鹿形 Boss，四足
            { "S02", BodyPlan.GiantBoss },  // gd_king 古树长老：巨物 Boss
            { "S03", BodyPlan.GiantBoss },  // Bonemass 邪骨恶灵：巨型黏液 Boss
            { "S04", BodyPlan.Winged },     // Dragon 冰霜龙母：飞龙 Boss
            { "S05", BodyPlan.GiantBoss },  // GoblinKing 亚格鲁斯：巨物 Boss
            { "S06", BodyPlan.GiantBoss },  // SeekerQueen 蜂后：巨物 Boss
            { "S07", BodyPlan.Winged },     // Fader 青焰龙王：飞龙 Boss
            { "S08", BodyPlan.GiantBoss },  // FrozenKing_p3 冰霜之王：巨物 Boss
        };

        /// <summary>全部已分类武魂 ID（只读；顺序即上表顺序，与 BeastFormRules.s_prefabs 的 B/S 键一一对应）。</summary>
        public static IReadOnlyCollection<string> KnownSoulIds { get { return s_knownIds; } }

        private static readonly string[] s_knownIds =
        {
            "B01","B02","B03","B04","B05","B06","B07","B08","B09","B10","B11","B12","B13","B14","B15","B16","B17",
            "B18","B19","B20","B21","B22","B23","B24","B25","B26","B27","B28",
            "S01","S02","S03","S04","S05","S06","S07","S08"
        };

        // ---------- 逐兽 override 表（结构预留） ----------
        // 原型期 36 只全部走各自 BodyPlan 的默认锚点；后续 05 原型目检/06 逐兽调参时，
        // 在此填入需要偏离默认值的武魂（如某兽锚点抬高/朝向偏转；尺寸不再在此调参——三档规则统一由 ScaleFactor 决定）。
        // 用法：AnchorForSoul 先查本表命中则直接返回 override，否则按 BodyPlan 取默认锚点。
        private static readonly Dictionary<string, PhantomAnchor> s_overrides = new Dictionary<string, PhantomAnchor>(StringComparer.OrdinalIgnoreCase)
        {
            // 预留：例如 { "B20", new PhantomAnchor(0f, 1.6f, -1.8f, 0f, false) }
        };

        /// <summary>
        /// 武魂 ID → 体型分类；未收录/空 ID 返回 null（宿主据此不显现虚影）。
        /// 大小写不敏感、Trim 后精确匹配，不做任何别名/模糊折叠。
        /// </summary>
        public static BodyPlan? Classify(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            BodyPlan plan;
            if (!s_plans.TryGetValue(soulId.Trim(), out plan)) return null;
            return plan;
        }

        /// <summary>体型分类默认锚点（局部偏移、朝向、HalfBodyFade；尺寸不再在此调参，三档规则由 ScaleFactor 统一决定）。
        /// 切片十b（尘 2026-11-26 拍板）：全体型统一玩家中心——OffsetX/Z=0、OffsetY=0.9（玩家 pivot 在脚底，抬到躯干中心）、
        /// YawDeg=0，作废切片八「四足越肩抬高/偏侧」特例；「透过虚影见玩家」是目标观感，遮挡不再是债。
        /// 切片十b2（尘改向）：OffsetY 0.9→0.7（肚子中心高度）。
        /// 切片十d（尘改向）：删除 TargetHeight/MinScale/MaxScale/MinVisibleMeters，尺寸改由 ScaleFactor 按三档规则合成。
        /// 切片十f（尘拍板 A）：OffsetY 0.7→0（脚底落地）；补偿改「包围盒底边贴地」（见 BoundsBottomOffsetLocal），
        /// 巨兽包围盒底边对齐玩家脚底地面，完整拔地而起不再半截入土。</summary>
        public static PhantomAnchor AnchorFor(BodyPlan plan)
        {
            switch (plan)
            {
                case BodyPlan.Humanoid:
                    // 玩家中心，脚底落地 0m；原大/放大由 ScaleFactor 三档规则决定
                    return new PhantomAnchor(0f, 0f, 0f, 0f, false);
                case BodyPlan.Quadruped:
                    // 玩家中心，脚底落地 0m
                    return new PhantomAnchor(0f, 0f, 0f, 0f, false);
                case BodyPlan.Serpent:
                    // 玩家中心，脚底落地 0m；只取上半身（下半段截断，HalfBodyFade，06 shader 评估）
                    return new PhantomAnchor(0f, 0f, 0f, 0f, true);
                case BodyPlan.Winged:
                    // 玩家中心，脚底落地 0m
                    return new PhantomAnchor(0f, 0f, 0f, 0f, false);
                case BodyPlan.GiantBoss:
                    // 玩家中心，脚底落地 0m；原大（Boss 全尺寸保留）；超屏 45% 下半身渐隐（HalfBodyFade，06 shader 评估）
                    return new PhantomAnchor(0f, 0f, 0f, 0f, true);
                case BodyPlan.Small:
                    // 玩家中心，脚底落地 0m；放大至玩家身高×SmallBeastPlayerFactor
                    return new PhantomAnchor(0f, 0f, 0f, 0f, false);
                default:
                    return new PhantomAnchor(0f, 0f, 0f, 0f, false);
            }
        }

        /// <summary>
        /// 武魂 ID → 最终锚点：逐兽 override 命中则直接返回，否则按体型分类取默认；未映射返回 null。
        /// </summary>
        public static PhantomAnchor? AnchorForSoul(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            string key = soulId.Trim();
            PhantomAnchor ov;
            if (s_overrides.TryGetValue(key, out ov)) return ov;
            BodyPlan? plan = Classify(key);
            if (plan == null) return null;
            return AnchorFor(plan.Value);
        }

        /// <summary>
        /// 由包围盒三元组 + 体型方案推导虚影缩放系数（切片十d 尘改向：三档巨大化，废防挡屏上限）。
        ///   判定顺序：
        ///     - Boss（GiantBoss BodyPlan）→ 原大（k=1，如 S04 龙原生翼展 38m/高 15m 全保留）；
        ///     - nativeH ≥ PlayerReferenceHeightMeters（本体本就≥玩家的大型兽）→ 原大（k=1）；
        ///     - 否则（本体小于玩家的小型兽）→ worldH = PlayerReferenceHeightMeters × smallBeastPlayerFactor（默认 1.8×3.0=5.4m），k = worldH / nativeH。
        ///   包围盒不可测（高度非有限或 ≤ MinMeasurableBoundsHeight）时回落 k=1（原大，安全默认不缩放）。
        ///   smallBeastPlayerFactor 由宿主层读 cfg 传入（越界已收敛）；Core 侧非有限/≤0 回落到常量默认值，不产出 NaN/负缩放。
        /// </summary>
        public static float ScaleFactor(BodyPlan plan, Bounds3 bounds, float smallBeastPlayerFactor)
        {
            if (!bounds.IsMeasurable) return 1f;
            float nativeH = bounds.Height;
            if (plan == BodyPlan.GiantBoss || nativeH >= PlayerReferenceHeightMeters) return 1f;
            float factor = SanitizeSmallBeastFactor(smallBeastPlayerFactor);
            return (PlayerReferenceHeightMeters * factor) / nativeH;
        }

        /// <summary>
        /// 无体型方案回落签名（宿主层 plan 为 null 时防御用）：按非 Boss 口径走原大/小兽放大判定。
        /// </summary>
        public static float ScaleFactor(Bounds3 bounds, float smallBeastPlayerFactor)
        {
            return ScaleFactor(BodyPlan.Humanoid, bounds, smallBeastPlayerFactor);
        }

        // 小型兽放大系数异常防护：非有限或 ≤0 回落到常量默认值（不产出 NaN/负缩放）。
        private static float SanitizeSmallBeastFactor(float v)
        {
            if (!Scale3.IsFinite(v) || v <= 0f) return SmallBeastPlayerFactor;
            return v;
        }

        // M7-05 切片十b：扩大演出——scale 进度纯函数（线性插值，离线可测）。
        // progress 0 → startScale、1 → fullScale，线性插值；异常/越界 progress 收敛到 [0,1]（NaN/Inf 按满 1 处理，不吞演出）。
        // 切片十b2：progress 由 GrowProgress（扩大独立 0.25s）驱动，与 alpha 渐入解耦；终值 k 仍由 ScaleFactor 全部硬约束合成。
        public static float GrowScale(float startScale, float fullScale, float progress)
        {
            float t = progress;
            if (float.IsNaN(t) || float.IsInfinity(t)) t = 1f;
            else if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            return startScale + (fullScale - startScale) * t;
        }

        // M7-05 切片十b2：扩大进度（0..1）纯函数——elapsed 秒 / GrowSeconds 线性推进，GrowSeconds 秒时恰好到 1（扩大完成）。
        // 异常 elapsed（NaN/Inf）按满 1 处理（安全侧，不吞演出），负按 0。
        public static float GrowProgress(float elapsedSeconds)
        {
            if (!Scale3.IsFinite(elapsedSeconds)) return 1f;
            if (elapsedSeconds <= 0f) return 0f;
            float p = elapsedSeconds / GrowSeconds;
            return p >= 1f ? 1f : p;
        }

        // M7-05 切片十e（尘拍板）：亮相摆动作触发时点纯函数——扩大「启动即触发」（进度 > 0 首帧一次性），
        // 让攻击/roar 动作与 0.25s 扩大同步进行，不再等扩大完成（GrowProgress >= 1）。
        // 异常 elapsed（NaN/Inf）按已启动处理（安全侧，不吞亮相动作），未启动（<=0）返回 false。
        public static bool ShouldTriggerEntrancePose(float growElapsedSeconds)
        {
            return GrowProgress(growElapsedSeconds) > 0f;
        }

        // M7-05 切片十b2：包围盒中心对齐补偿（纯函数，Scale3 三元组，零 Unity 依赖）。
        // fullCompensation：满尺寸下包围盒中心相对枢轴点的补偿（玩家局部口径）；
        // growFactor：当前扩大系数（GrowStartFactor..1，扩大完成=1）。
        // 返回当前 scale 下的补偿量——补偿随 scale 同比，保证从小到大都罩在玩家身上。
        // 异常 growFactor（NaN/Inf）按满 1 处理，负按 0，>1 按 1。
        public static Scale3 ScaleBoundsCenterCompensation(Scale3 fullCompensation, float growFactor)
        {
            float g = growFactor;
            if (!Scale3.IsFinite(g)) g = 1f;
            else if (g < 0f) g = 0f;
            else if (g > 1f) g = 1f;
            return new Scale3(fullCompensation.X * g, fullCompensation.Y * g, fullCompensation.Z * g);
        }

        // M7-05 切片十b3：包围盒中心补偿的世界米推导（纯函数，零 Unity 依赖）。
        // 补偿 = 枢轴→包围盒中心的局部偏移（克隆本地网格口径）× baseScale × k。
        // 只依赖克隆自身几何与缩放，与玩家世界位置无关——杜绝「陈旧世界中心反推」产生 k×|玩家位置| 的甩飞量。
        public static Scale3 BoundsCenterCompensationWorld(Scale3 localCenterOffset, Scale3 baseScale, float k)
        {
            return new Scale3(
                localCenterOffset.X * baseScale.X * k,
                localCenterOffset.Y * baseScale.Y * k,
                localCenterOffset.Z * baseScale.Z * k);
        }

        // M7-05 切片十f（尘拍板 A）：脚底落地锚点——补偿从「枢轴→包围盒中心」改「枢轴→包围盒底边」。
        // 底边（局部口径）= 中心偏移 − (0, localBoundsHeight/2, 0)；X/Z 不变（水平仍对齐玩家中心）。
        // 世界米由 BoundsCenterCompensationWorld 再 ×baseScale×k 得出（宿主层调用）。
        // 效果：包围盒底边对齐玩家脚底地面，巨兽完整拔地而起；扩大过程底边恒贴地、向上长高。
        // 异常 localBoundsHeight（非有限/≤0）按 0 处理（回退中心口径，不吞显形）。
        public static Scale3 BoundsBottomOffsetLocal(Scale3 localCenterOffset, float localBoundsHeight)
        {
            float h = localBoundsHeight;
            if (!Scale3.IsFinite(h) || h <= 0f) h = 0f;
            return new Scale3(localCenterOffset.X, localCenterOffset.Y - h * 0.5f, localCenterOffset.Z);
        }

        // M7-05 切片十b3：补偿量级守卫结果（纯数据）——钳制后的补偿 + 是否触发钳制。
        public readonly struct GuardedCompensation
        {
            public readonly Scale3 Value;    // 钳制后的补偿（世界米）
            public readonly bool Clamped;    // 是否触发钳制（供宿主 LogWarning 留证）

            public GuardedCompensation(Scale3 value, bool clamped)
            {
                Value = value;
                Clamped = clamped;
            }
        }

        // M7-05 切片十d：包围盒中心补偿量级守卫（纯函数，零 Unity 依赖）。
        // 目的：杜绝错误补偿（如 k×|玩家位置| 量级）把虚影甩飞却无声通过。
        // 口径：补偿每轴世界米分量不得超过 对应包围盒尺寸 × k × CompensationGuardFactor
        //   （轴下限取 MinMeasurableBoundsHeight 防零轴误伤）；非有限分量直接回退 0（枢轴锚点）。
        // 合法上限：补偿 = 枢轴→中心偏移（≤ 该轴 bounds/2）× k，故合法补偿 ≤ 0.5×bounds×k。
        //   切片十d 重推：k 不再有 4.0 上限（小兽放大 k=5.4/nativeH 可 >>4），故守卫上限须随 k 同比放大——
        //   cap = bounds×k×factor，factor=1.0 给 2 倍裕度（0.5×bounds×k 的合法上限不误钳）；
        //   旧 bug 甩飞量 ≈ k×|玩家位置|（|玩家位置| 数十米），对比 cap=bounds×k 仍远高，稳定触发钳制。
        //   切片十f：Y 轴补偿改底边口径（枢轴→底边 ≤ bounds 全高），合法上限升到 1.0×bounds×k，
        //   cap=bounds×k×factor(factor=1.0) 恰为边界——>cap 才钳、==cap 放行，仍不误钳合法底边偏移。
        //   触发钳制时 Clamped=true 供宿主 LogWarning 留证。
        public const float CompensationGuardFactor = 1.0f;

        public static GuardedCompensation GuardBoundsCenterCompensation(Scale3 compensationWorld, Bounds3 bounds, float k)
        {
            if (Scale3.IsFinite(compensationWorld.X) && Scale3.IsFinite(compensationWorld.Y) && Scale3.IsFinite(compensationWorld.Z))
            {
                float factor = SanitizeGuardK(k);
                float capX = Math.Max(Math.Abs(bounds.Width), MinMeasurableBoundsHeight) * factor * CompensationGuardFactor;
                float capY = Math.Max(Math.Abs(bounds.Height), MinMeasurableBoundsHeight) * factor * CompensationGuardFactor;
                float capZ = Math.Max(Math.Abs(bounds.Depth), MinMeasurableBoundsHeight) * factor * CompensationGuardFactor;
                float x = ClampCompensationAxis(compensationWorld.X, capX);
                float y = ClampCompensationAxis(compensationWorld.Y, capY);
                float z = ClampCompensationAxis(compensationWorld.Z, capZ);
                bool clamped = x != compensationWorld.X || y != compensationWorld.Y || z != compensationWorld.Z;
                return new GuardedCompensation(new Scale3(x, y, z), clamped);
            }
            // 非有限：回退枢轴锚点（补偿 0），不留 NaN/Inf 进 localPosition
            return new GuardedCompensation(new Scale3(0f, 0f, 0f), true);
        }

        // 守卫 k 防护：非有限或 ≤0 回落到 1（原大口径），不产出 NaN 上限。
        private static float SanitizeGuardK(float k)
        {
            if (!Scale3.IsFinite(k) || k <= 0f) return 1f;
            return k;
        }

        private static float ClampCompensationAxis(float v, float cap)
        {
            if (v > cap) return cap;
            if (v < -cap) return -cap;
            return v;
        }

        /// <summary>
        /// 相机距离→alpha 因子（切片六纯函数）：dist &lt;= CameraFadeHiddenMeters 完全隐藏（0）、
        /// dist &gt;= CameraFadeFullMeters 恢复目标 alpha（1），之间线性。异常输入（NaN/Inf）按最远距离处理（不吞虚影）。
        /// 兼容旧签名：等价于世界高 0 的体型自适应版本（阈值仍为 1.2/2.0m）。
        /// </summary>
        public static float CameraAlphaFactor(float distMeters)
        {
            return CameraAlphaFactor(distMeters, 0f);
        }

        /// <summary>
        /// 相机距离→alpha 因子（切片八体型自适应 + 切片十f 阈值加帽）：淡出阈值随虚影世界高缩放并加帽——
        ///   hideDist = max(CameraFadeHiddenMeters, min(worldHeightMeters × CameraHideHeightFactor, CameraHideHeightCapMeters))；
        ///   fadeStart = max(CameraFadeFullMeters, min(worldHeightMeters × CameraFadeHeightFactor, CameraFadeHeightCapMeters))；
        ///   dist &lt;= hideDist 完全隐藏（0）、dist &gt;= fadeStart 恢复目标 alpha（1），之间线性。
        /// 切片十f（尘拍板 A）：淡出度量改「相机→包围盒中心距离」，hideDist/fadeStart 加帽（2.0/4.0）——
        /// 脚底落地后 root 升回地面，默认第三人称机位距巨兽中心 >4m → 满显；相机钻进躯腔（<2m）才淡出。
        /// 小体型（worldH×0.9 &lt; 2.0）回落原阈值，行为与旧签名一致；异常输入（dist NaN/Inf）按最远距离、
        /// 异常世界高（NaN/Inf/≤0）按 0 处理（回落默认阈值），不吞虚影。
        /// </summary>
        public static float CameraAlphaFactor(float distMeters, float worldHeightMeters)
        {
            if (float.IsNaN(distMeters) || float.IsInfinity(distMeters)) return 1f;
            float h = SanitizeWorldHeight(worldHeightMeters);
            float hideDist = Math.Max(CameraFadeHiddenMeters, Math.Min(h * CameraHideHeightFactor, CameraHideHeightCapMeters));
            float fadeStart = Math.Max(CameraFadeFullMeters, Math.Min(h * CameraFadeHeightFactor, CameraFadeHeightCapMeters));
            if (distMeters <= hideDist) return 0f;
            if (distMeters >= fadeStart) return 1f;
            return (distMeters - hideDist) / (fadeStart - hideDist);
        }

        // 世界高异常防护：非有限或 ≤0 回落 0（使淡出阈值回落默认 1.2/2.0m）。
        private static float SanitizeWorldHeight(float h)
        {
            if (!Scale3.IsFinite(h) || h <= 0f) return 0f;
            return h;
        }

        // ---------- 节流 / 动画 / 音频分类（切片二纯函数） ----------

        // 叫声节流：距上次叫声 < throttle 秒 → 跳过（虚影照常显现）；>= throttle → 放行。
        // throttle <= 0 表示不节流（永远放行）；timeSinceLast < 0（首次/未记录）→ 放行。
        public static bool ShouldPlaySound(float timeSinceLastSound, float throttleSeconds)
        {
            return IntervalElapsed(timeSinceLastSound, throttleSeconds);
        }

        // 从克隆体 Animator 的全部 Trigger 参数名里选「通用攻击 trigger」（复用 BeastAnimRules 的合成规则，取第一个）。
        // 禁猜名：MergeTriggerCandidates 只保留真实存在于 Animator 且属攻击语义的 trigger（attack*/punch*/swing_log*/throw*），
        // 无攻击 trigger（如纯 idle/walk）返回 null，宿主据此跳过动画只放音效+续时。
        public static string PickAttackTrigger(IList<string> triggerNames)
        {
            if (triggerNames == null || triggerNames.Count == 0) return null;
            string[] merged = BeastAnimRules.MergeTriggerCandidates(null, triggerNames);
            return merged.Length > 0 ? merged[0] : null;
        }

        // M7-05 齿轮r2 + M7-08 pose 目录扩充：pose 排序名表——目录（UI 面板列表）与 spawn（亮相摆动作）共用同一排序口径，
        // ZDO 索引跨端确定性铁律：输入 = Animator 参数表全部 Trigger 名（保序），输出 = (攻击语义 ∪ 表现语义) 过滤去重。
        // 排序口径（M7-08 起）：攻击组（Ordinal 升序）在前 + 表现组（Ordinal 升序）在后——保证「默认自动选型 = 名表[0] = 攻击优先」不变，
        // 同时表现 trigger（roar/howl/jump/emote 等）纳入可选目录；跨端同 DLL 同枚举，索引字节级一致。
        public static string[] SortedAttackTriggers(IList<string> animatorTriggerNames)
        {
            if (animatorTriggerNames == null || animatorTriggerNames.Count == 0) return Array.Empty<string>();
            var attacks = new List<string>();
            var expressions = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < animatorTriggerNames.Count; i++)
            {
                string n = animatorTriggerNames[i];
                if (string.IsNullOrEmpty(n) || !seen.Add(n)) continue;
                BeastAnimRules.TriggerKind kind = BeastAnimRules.ClassifyTriggerKind(n);
                if (kind == BeastAnimRules.TriggerKind.Attack) attacks.Add(n);
                else if (kind == BeastAnimRules.TriggerKind.Expression) expressions.Add(n);
            }
            attacks.Sort(StringComparer.Ordinal);
            expressions.Sort(StringComparer.Ordinal);
            var result = new List<string>(attacks.Count + expressions.Count);
            result.AddRange(attacks);
            result.AddRange(expressions);
            return result.ToArray();
        }

        // 吼叫/idle 关键词（大小写不敏感子串匹配，顺序即优先级）
        private static readonly string[] s_roarKeywords =
        {
            "idle", "voice", "roar", "cry", "howl", "growl", "bark", "grunt", "call", "alert", "breath"
        };

        // ---------- 残留网格名字启发黑名单（切片七，纯函数离线可测） ----------
        // 子物体名含以下语义的 Renderer 视为特效残留（VFX/飘带/弹道/光晕/地面阴影贴花）剔除。
        // 注意：只扫 MeshRenderer（不含 SkinnedMeshRenderer 主体），故不会误伤怪物本体。
        // 齿轮r3b：加 shadow/decal——大怪（Troll 等）脚下地面阴影贴花是 MeshRenderer 平面，
        // 其 bounds 底边比脚底低（B08 真陷 2.1m 根因之一），须从 union bounds 剔除。
        private static readonly string[] s_residueNameKeywords =
        {
            "vfx", "effect", "projectile", "trail", "flare", "shadow", "decal"
        };

        // 名字启发黑名单：objectName 含任一关键词（大小写不敏感子串）即判为残留；空/未知名返回 false。
        public static bool IsResidueName(string objectName)
        {
            if (string.IsNullOrEmpty(objectName)) return false;
            return ContainsAnyKeyword(objectName, s_residueNameKeywords);
        }

        // 从原版 prefab 音频集 clip 名列表选「吼叫/idle」clip：优先命中 roar 关键词，否则回落首个非空；空列表返回 null。
        public static string PickRoarClip(IList<string> clipNames)
        {
            if (clipNames == null || clipNames.Count == 0) return null;
            for (int i = 0; i < clipNames.Count; i++)
            {
                string n = clipNames[i];
                if (string.IsNullOrEmpty(n)) continue;
                if (ContainsAnyKeyword(n, s_roarKeywords)) return n;
            }
            for (int i = 0; i < clipNames.Count; i++)
            {
                if (!string.IsNullOrEmpty(clipNames[i])) return clipNames[i];
            }
            return null;
        }

        // ---------- 三态模式决策（切片五纯函数，零 Unity 依赖离线可测） ----------
        // mode 语义 = 本地玩家自身表现（[虚影视觉] 拟态模式）：
        //   parts   = 仅挂局部部件，不显现虚影；
        //   phantom = 仅显现虚影，不挂局部部件（切片十g 起为 cfg 默认：附体=虚影亮相+染色+放大，无局部部件）；
        //   both    = 部件 + 虚影（诊断 A/B 用）。
        // 远端玩家渲染统一新语义：附体(MorphMode==1)不挂部件，染色+放大走 SyncRemoteVisual，
        //   虚影由 SpiritPhantom.SyncRemote 独立重建；远端表现不受本地 mode 影响。

        // 模式归一化：trim + 大小写不敏感精确匹配；空/未知值回落 "both"（部件+虚影，安全侧保留两种表现）。
        public static string NormalizeMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "both";
            string m = mode.Trim().ToLowerInvariant();
            if (m == "parts" || m == "phantom" || m == "both") return m;
            return "both";
        }

        // mode 是否显现虚影：phantom/both 显现，parts 不显现。
        public static bool ModeShowsPhantom(string mode)
        {
            return NormalizeMode(mode) != "parts";
        }

        // mode 是否挂局部部件：parts/both 挂，phantom 不挂。
        public static bool ModeShowsParts(string mode)
        {
            return NormalizeMode(mode) != "phantom";
        }

        // ---------- M7-05 精修r2：每兽虚影 dy/scale override（Core 纯函数，离线可测） ----------

        // 钳制区间（命令层拒绝非法输入 + 文件/存储层安全收敛共用同一真源）
        public const float TuneDyMinMeters = -10f;
        public const float TuneDyMaxMeters = 10f;
        public const float TuneScaleMin = 0.2f;
        public const float TuneScaleMax = 5f;

        // dy 钳制：非有限回落 0（默认），否则收敛到 [TuneDyMinMeters, TuneDyMaxMeters]。
        public static float ClampTuneDy(float dy)
        {
            if (!Scale3.IsFinite(dy)) return 0f;
            if (dy < TuneDyMinMeters) return TuneDyMinMeters;
            if (dy > TuneDyMaxMeters) return TuneDyMaxMeters;
            return dy;
        }

        // scale 钳制：非有限或 ≤0 回落 1（默认原大），否则收敛到 [TuneScaleMin, TuneScaleMax]。
        public static float ClampTuneScale(float scale)
        {
            if (!Scale3.IsFinite(scale) || scale <= 0f) return 1f;
            if (scale < TuneScaleMin) return TuneScaleMin;
            if (scale > TuneScaleMax) return TuneScaleMax;
            return scale;
        }

        // ---------- 齿轮r6：滑条步长量化（Core 纯函数，离线可测） ----------
        public const float TuneDyStep = 0.1f;       // dy 滑条步长（米）
        public const float TuneScaleStep = 0.05f;   // scale 滑条步长（倍）

        // dy 滑条值量化 + 钳制：先 ClampTuneDy 钳到 [-10,10]，再 round(dy×10)/10 收敛到 0.1 步长；非有限回落 0。
        public static float QuantizeTuneDy(float dy)
        {
            if (!Scale3.IsFinite(dy)) return 0f;
            return (float)Math.Round(ClampTuneDy(dy) * 10f) / 10f;
        }

        // scale 滑条值量化 + 钳制：先 ClampTuneScale 钳到 [0.2,5]，再 round(scale×20)/20 收敛到 0.05 步长；非有限/≤0 回落 1。
        public static float QuantizeTuneScale(float scale)
        {
            if (!Scale3.IsFinite(scale) || scale <= 0f) return 1f;
            return (float)Math.Round(ClampTuneScale(scale) * 20f) / 20f;
        }

        // dy 是否合法（有限且落在钳制区间内）——命令层据此拒绝非法输入。
        public static bool IsValidTuneDy(float dy)
        {
            return Scale3.IsFinite(dy) && dy >= TuneDyMinMeters && dy <= TuneDyMaxMeters;
        }

        // scale 是否合法（有限正数且落在钳制区间内）——命令层据此拒绝非法输入。
        public static bool IsValidTuneScale(float scale)
        {
            return Scale3.IsFinite(scale) && scale >= TuneScaleMin && scale <= TuneScaleMax;
        }

        // 最终缩放 = 巨大化 k × scale override（叠加；scale 越界已钳制）。
        // baseK 非有限或 ≤0 回落 1（不产出 NaN/负缩放）。
        public static float EffectiveScaleK(float baseK, float scaleOverride)
        {
            float s = ClampTuneScale(scaleOverride);
            float k = (!Scale3.IsFinite(baseK) || baseK <= 0f) ? 1f : baseK;
            return k * s;
        }

        // 最终锚点垂直偏移 = 锚点 OffsetY + dy override（dy 越界已钳制）。
        public static float EffectiveAnchorOffsetY(float anchorOffsetY, float dy)
        {
            return anchorOffsetY + ClampTuneDy(dy);
        }

        // M7-05 齿轮r2：缺 key 合并——cur 缺省（hasCur=false）时回退 Default（dy=0/scale=1）再按可空值覆盖（null=保留现值）。
        // 修复 PhantomTuningStore.Set 缺 key 时 struct default=(0,0) 导致只设 dy 落盘 scale:0 的误导（运行期 Clamp 自愈但文件误导）。
        public static PhantomTune MergeTune(PhantomTune cur, bool hasCur, float? dy, float? scale)
        {
            PhantomTune baseTune = hasCur ? cur : PhantomTune.Default;
            float ndy = dy.HasValue ? ClampTuneDy(dy.Value) : baseTune.Dy;
            float nscale = scale.HasValue ? ClampTuneScale(scale.Value) : baseTune.Scale;
            return new PhantomTune(ndy, nscale);
        }

        // 共同节流核心：elapsed 距上次 >= min 秒才放行。
        // min <= 0 不节流；elapsed < 0（首次）放行；NaN/Inf（时钟异常）放行（安全侧，不因异常时钟吞掉音效/动画）。
        private static bool IntervalElapsed(float elapsed, float min)
        {
            if (min <= 0f) return true;
            if (float.IsNaN(elapsed) || float.IsInfinity(elapsed)) return true;
            if (elapsed < 0f) return true;
            return elapsed >= min;
        }

        private static bool ContainsAnyKeyword(string name, string[] keywords)
        {
            if (string.IsNullOrEmpty(name) || keywords == null) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (keywords[i] != null && name.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }
    }

    // M7-05 精修r2：phantom-tuning.json 极简 JSON 编解码（纯函数，离线可测，零外部依赖）。
    // 固定 schema：
    //   { "version": 1, "overrides": { "S04": { "dy": -2.5, "scale": 1.0 } } }
    // 只读写本 schema；坏文件/坏结构由 TryParse 返回 false，调用方（PhantomTuningStore）回落空覆盖不崩。
    public static class PhantomTuningJson
    {
        public const int Version = 2;

        // 兼容旧签名（齿轮r6 前无 hidden）：hidden=false。
        public static string Serialize(IEnumerable<KeyValuePair<string, PhantomTune>> overrides)
        {
            return Serialize(overrides, false);
        }

        // 序列化：按键输入顺序写出；dy/scale 用 invariant R 格式保证往返精度；写 UTF-8 无 BOM 由调用方负责。
        // 齿轮r6：顶层 hidden（面板调参区收起状态）仅在 true 时落盘（false 省略，旧格式向前兼容）。
        public static string Serialize(IEnumerable<KeyValuePair<string, PhantomTune>> overrides, bool hidden)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": ").Append(Version);
            if (hidden) sb.Append(",\n  \"hidden\": true");
            sb.Append(",\n  \"overrides\": {");
            bool first = true;
            if (overrides != null)
            {
                foreach (var kv in overrides)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('\n').Append("    ").Append(EscapeString(kv.Key))
                      .Append(": { \"dy\": ").Append(Fmt(kv.Value.Dy))
                      .Append(", \"scale\": ").Append(Fmt(kv.Value.Scale)).Append(" }");
                }
            }
            if (!first) sb.Append('\n').Append("  ");
            sb.Append("}\n}\n");
            return sb.ToString();
        }

        // 反序列化：空输入/结构坏/类型错 → 返回 false 且不写 out（调用方回落空覆盖）。
        // 读出的 dy/scale 一律经 ClampTuneDy/ClampTuneScale 收敛（手工改坏文件不崩、不产出 NaN/负缩放）。
        // 兼容旧签名（齿轮r6 前无 hidden）。
        public static bool TryParse(string json, out Dictionary<string, PhantomTune> overrides)
        {
            bool hidden;
            return TryParse(json, out overrides, out hidden);
        }

        // 齿轮r6：加 out hidden（顶层 hidden 缺省= false，旧文件无该字段自然回落 false）。
        public static bool TryParse(string json, out Dictionary<string, PhantomTune> overrides, out bool hidden)
        {
            overrides = null;
            hidden = false;
            if (string.IsNullOrEmpty(json)) return false;
            var p = new Parser(json);
            Dictionary<string, PhantomTune> result;
            if (!p.TryParseRoot(out result, out hidden)) return false;
            overrides = result;
            return true;
        }

        private static string Fmt(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string EscapeString(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // 手写递归下降解析器（仅本 schema：对象/字符串/数字/逗号/冒号/布尔/null；不依赖外部库）。
        private sealed class Parser
        {
            private readonly string m_s;
            private int m_i;

            public Parser(string s) { m_s = s; m_i = 0; }

            public bool TryParseRoot(out Dictionary<string, PhantomTune> overrides, out bool hidden)
            {
                overrides = null;
                hidden = false;
                SkipWs();
                if (!Consume('{')) return false;
                Dictionary<string, PhantomTune> result = null;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string key = ReadString();
                    if (key == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    SkipWs();
                    if (key == "version")
                    {
                        double v;
                        if (!ReadNumber(out v)) return false;
                        // version 只读，不强制校验（向前兼容）
                    }
                    else if (key == "hidden")
                    {
                        if (!ReadBool(out hidden)) return false;
                    }
                    else if (key == "overrides")
                    {
                        if (!ParseOverrides(out result)) return false;
                    }
                    else
                    {
                        if (!SkipValue()) return false;
                    }
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                SkipWs();
                if (m_i != m_s.Length) return false; // 尾随垃圾 → 坏文件
                overrides = result ?? new Dictionary<string, PhantomTune>(StringComparer.OrdinalIgnoreCase);
                return true;
            }

            private bool ParseOverrides(out Dictionary<string, PhantomTune> result)
            {
                result = new Dictionary<string, PhantomTune>(StringComparer.OrdinalIgnoreCase);
                if (!Consume('{')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string soulId = ReadString();
                    if (soulId == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    PhantomTune tune;
                    if (!ParseTune(out tune)) return false;
                    if (!string.IsNullOrEmpty(soulId)) result[soulId] = tune;
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                return true;
            }

            private bool ParseTune(out PhantomTune tune)
            {
                tune = PhantomTune.Default;
                if (!Consume('{')) return false;
                float dy = 0f, scale = 1f;
                bool hasDy = false, hasScale = false;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string key = ReadString();
                    if (key == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    SkipWs();
                    double v;
                    if (!ReadNumber(out v)) return false;
                    if (key == "dy") { dy = (float)v; hasDy = true; }
                    else if (key == "scale") { scale = (float)v; hasScale = true; }
                    // 未知键容忍（向前兼容）
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                // 读后统一钳制（手工改坏值不崩、不产出 NaN/负缩放）
                tune = new PhantomTune(
                    hasDy ? PhantomRules.ClampTuneDy(dy) : 0f,
                    hasScale ? PhantomRules.ClampTuneScale(scale) : 1f);
                return true;
            }

            private void SkipWs()
            {
                while (m_i < m_s.Length && (m_s[m_i] == ' ' || m_s[m_i] == '\t' || m_s[m_i] == '\n' || m_s[m_i] == '\r')) m_i++;
            }

            private bool Consume(char c)
            {
                SkipWs();
                if (m_i < m_s.Length && m_s[m_i] == c) { m_i++; return true; }
                return false;
            }

            private string ReadString()
            {
                SkipWs();
                if (m_i >= m_s.Length || m_s[m_i] != '"') return null;
                m_i++;
                var sb = new StringBuilder();
                while (m_i < m_s.Length)
                {
                    char c = m_s[m_i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (m_i >= m_s.Length) return null;
                        char e = m_s[m_i++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (m_i + 4 > m_s.Length) return null;
                                string hex = m_s.Substring(m_i, 4);
                                m_i += 4;
                                int cp;
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cp)) return null;
                                sb.Append((char)cp);
                                break;
                            default: return null;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                return null; // 未闭合
            }

            private bool ReadBool(out bool v)
            {
                v = false;
                SkipWs();
                if (m_s.Length - m_i >= 4 && m_s.Substring(m_i, 4) == "true") { m_i += 4; v = true; return true; }
                if (m_s.Length - m_i >= 5 && m_s.Substring(m_i, 5) == "false") { m_i += 5; v = false; return true; }
                return false;
            }

            private bool ReadNumber(out double v)
            {
                v = 0;
                SkipWs();
                int start = m_i;
                if (m_i < m_s.Length && (m_s[m_i] == '-' || m_s[m_i] == '+')) m_i++;
                bool any = false;
                while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; }
                if (m_i < m_s.Length && m_s[m_i] == '.') { m_i++; while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; } }
                if (m_i < m_s.Length && (m_s[m_i] == 'e' || m_s[m_i] == 'E'))
                {
                    m_i++;
                    if (m_i < m_s.Length && (m_s[m_i] == '-' || m_s[m_i] == '+')) m_i++;
                    while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; }
                }
                if (!any) return false;
                string tok = m_s.Substring(start, m_i - start);
                if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
                return true;
            }

            private bool SkipValue()
            {
                SkipWs();
                if (m_i >= m_s.Length) return false;
                char c = m_s[m_i];
                if (c == '{') return SkipObject();
                if (c == '[') return SkipArray();
                if (c == '"') return ReadString() != null;
                if (c == '-' || c == '+' || (c >= '0' && c <= '9'))
                {
                    double dummy;
                    return ReadNumber(out dummy);
                }
                if (m_s.Length - m_i >= 4 && m_s.Substring(m_i, 4) == "true") { m_i += 4; return true; }
                if (m_s.Length - m_i >= 5 && m_s.Substring(m_i, 5) == "false") { m_i += 5; return true; }
                if (m_s.Length - m_i >= 4 && m_s.Substring(m_i, 4) == "null") { m_i += 4; return true; }
                return false;
            }

            private bool SkipObject()
            {
                if (!Consume('{')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) return true;
                    if (ReadString() == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    if (!SkipValue()) return false;
                    SkipWs();
                    if (Consume('}')) return true;
                    if (!Consume(',')) return false;
                }
            }

            private bool SkipArray()
            {
                if (!Consume('[')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume(']')) return true;
                    if (!SkipValue()) return false;
                    SkipWs();
                    if (Consume(']')) return true;
                    if (!Consume(',')) return false;
                }
            }
        }
    }
}
