using System;

namespace DouluoDalu
{
    // 真身贴背光环姿态（纯值类型）：高度/半径/背后偏移全部是**世界米**量纲，
    // Unity 层再按父级 lossyScale 逐轴反除（照 SpiritPhantom / SoulRingOrbitTimeline.CompensateParentScale 先例），
    // 因此本结构不出现任何局部坐标或 Quaternion，Core 侧零 UnityEngine 依赖。
    // 不含「权重」字段（G7）：进/出场权重由宿主逐帧推进（DdSoulRingOrbitController 自持 _tbWeight），
    // 本结构只承担「世界米位姿」，堵死「写了没人读」的冗余状态面。
    public readonly struct TrueBodyRingHaloPose
    {
        public TrueBodyRingHaloPose(float heightMeters, float radiusMeters, float backOffsetMeters, float spinDegPerSecond, float tiltDegrees)
        {
            HeightMeters = heightMeters;
            RadiusMeters = radiusMeters;
            BackOffsetMeters = backOffsetMeters;
            SpinDegPerSecond = spinDegPerSecond;
            TiltDegrees = tiltDegrees;
        }

        // 环心离脚底的世界高度（米）：0=脚下，正值=向上抬。背心高度即竖立圆的圆心高度。
        public float HeightMeters { get; }
        // 竖立圆的世界半径（米）：可见环带中心到环心的距离（与时间轴 pose.RadiusMeters 同量纲口径）。
        public float RadiusMeters { get; }
        // 背后偏移（米，取正数表示「沿玩家 -Z 即背后」）：局部换算在 Unity 层按 +Z 分量逐轴反除后取负。
        public float BackOffsetMeters { get; }
        // 盘面自转角速度（度/秒，正=绕自身法线正向自旋）；越接近真身结束越快。
        public float SpinDegPerSecond { get; }
        // 绕局部 X 轴的倾角（度）：-90 = 网格 +Y 法线转到 -Z（背向玩家正前、朝向第三人称镜头一侧，从背后看是完整圆）。
        public float TiltDegrees { get; }
    }

    // 武魂真身贴背魂环（波 truebody-halo，2026-12-01 尘拍板）纯规则真源：零 Unity / BepInEx 依赖，离线可测。
    //
    // 口径（简报 §2 尘拍板，本单为权威）：
    //   1. 只竖第 7 环（吸收顺序索引 6；真身恒第 7 环，权威映射 SkillSlotRules.TrueBodySlot=7），其余环照旧贴地原位空缺不补；
    //   2. 姿态 = 环面朝玩家正前方竖立、贴背后悬浮、绕自身法线自转；
    //   3. 只覆盖器/辅助档（兽/Boss 真身已有大型变身，不覆盖）；
    //   4. 剩余时间越少转得越快（基准 32°/s → 末期 256°/s，线性，参数只在本文件，端内实调）；
    //   5. 零新增 ZDO 键 / RPC / cfg 键，不动三风格键语义（本文件不读 cfg、不写 zdo、不碰风格族）。
    public static class TrueBodyRingHaloRules
    {
        // 第 7 环的环序索引（SoulRingOrbitTimeline / CoopSyncManager 的 i 即吸收顺序索引）。
        public const int RingIndex = 6;
        // 竖立光环所需的最小环数：索引 6 存在 ⇒ 至少 7 环。
        public const int RequiredRingCount = RingIndex + 1;

        // 背后偏移（米，建议 0.25~0.50）：贴背太近会被玩家模型挡掉、太远读成"跟随物"。
        public const float BackOffsetMeters = 0.35f;
        // 环心高度（米，建议 0.90~1.40）：玩家根节点在脚底，1.15 约等于背心高度。
        public const float CenterHeightMeters = 1.15f;
        // 竖立圆半径（米，建议 0.45~0.75）：单环竖立，明显小于贴地同心环最外圈（1.25m）以免读成"罩子"。
        public const float RadiusMeters = 0.55f;
        // 基准自转角速度（度/秒）：真身刚开始（剩余 100%）时的转速。
        public const float BaseSpinDegPerSec = 32f;
        // 末期倍率（建议 ≥1，默认 8）：剩余 0% 时相对基准的倍数（32 → 256°/s）。
        // 2026-12-01 尘端内自测拍板：3（→96°/s）在实际手法下末期感知不到加速，上调到 8；
        // 线性加速曲线与基准 32°/s 不变，只抬高末段斜率（真身后半段差异才看得山）。
        public const float EndSpinMultiplier = 8f;
        // 进场/回落过渡时长（秒，建议 0.30~0.60）：太短读成跳变，太长读成"慢慢飘出来"。
        public const float TransitionSec = 0.45f;
        // 竖立倾角（度）：-90 使网格 +Y 法线转到 -Z（朝第三人称镜头一侧）。材质双面性端内实证前，
        // 这一侧是「从背后看得到正面」的取向；若端内实测为单面且反了，只改本常量（禁在 Unity 层写字面量）。
        public const float TiltDegrees = -90f;
        // 退场消散时的最小缩放占比（建议 0.7~0.9）：1=完全不缩（只靠 alpha 渐隐）；
        // 0.75 = 消散末尾最多缩到 75%（简报 §2.6「可伴随轻微缩小」），**只作用于退场**，进场恒从 0 长起。
        public const float FadeShrinkFloor = 0.75f;

        // 时长除法的下限：防除零（真身时长 cfg 最小 1s，但估算/异常路径仍可能喂 0）
        private const float DurationEpsilon = 0.0001f;

        // 0..1 钳制，且 **NaN 归 0**（Math.Clamp 对 NaN 返回 NaN，会把 NaN 传进 Transform 造成整盘消失）
        public static float Clamp01(float value)
        {
            if (float.IsNaN(value)) return 0f;
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        /// <summary>
        /// 转速倍率：剩余比例越少越快。remainingFrac=1 ⇒ 1.0×，=0 ⇒ EndSpinMultiplier×（线性）。
        /// EndSpinMultiplier 钳 ≥1：末期绝不慢于基准（cfg 端内调成 &lt;1 也不会出现"越到结束越慢"的反直觉）。
        /// </summary>
        public static float SpinMultiplier(float remainingFrac)
        {
            float f = Clamp01(remainingFrac);
            float endMultiplier = EndSpinMultiplier < 1f ? 1f : EndSpinMultiplier;
            return 1f + (endMultiplier - 1f) * (1f - f);
        }

        /// <summary>
        /// 真身剩余比例：clamp01((endTime - now) / duration)。
        /// 坏输入不抛也不静默偷换语义：
        ///  - NaN now / NaN endTime ⇒ 0（时刻不可信，按即将结束收敛，也绝不把 NaN 传进转速）；
        ///  - NaN / 非正 duration ⇒ 1（量不出比例时长，保守按「刚开始」＝基准转速，不得因坏 cfg 全程 3× 狂转）；
        ///  - +Infinity duration ⇒ 1（"永远不会结束"按刚开始处理）。
        /// </summary>
        public static float RemainingFrac(float now, float endTime, float duration)
        {
            if (float.IsNaN(now) || float.IsNaN(endTime)) return 0f;
            if (float.IsNaN(duration) || duration < DurationEpsilon) return 1f;
            if (float.IsPositiveInfinity(duration)) return 1f;
            return Clamp01((endTime - now) / duration);
        }

        /// <summary>
        /// 进/出场过渡权重 SmoothStep(clamp01(elapsed/total))：0=起始姿态、1=目标姿态。
        /// total ≤ 0（或 NaN）视为瞬间到位（返回 1），elapsed 为负按 0 处理——任何输入都不返回 NaN。
        /// </summary>
        public static float TransitionWeight(float elapsed, float total)
        {
            if (float.IsNaN(total) || total < DurationEpsilon) return 1f;
            float t = Clamp01(elapsed / total);
            return t * t * (3f - 2f * t);
        }

        /// <summary>姿态派发（唯一出口）：给定剩余比例，返回世界米量纲的贴背姿态。</summary>
        public static TrueBodyRingHaloPose Evaluate(float remainingFrac)
        {
            return new TrueBodyRingHaloPose(
                CenterHeightMeters,
                RadiusMeters,
                BackOffsetMeters,
                BaseSpinDegPerSec * SpinMultiplier(remainingFrac),
                TiltDegrees);
        }

        /// <summary>
        /// 生长/消散的缩放占比（0..1，乘到 RadiusMeters 上）——简报 §2.6 编排的数值真源：
        ///  - 进场（growing=true）：= weight，从 0 长到 1 ——「从小变大生长出现」（缓动已由 TransitionWeight 的 SmoothStep 给，
        ///    所以这里不再叠一层曲线，否则会出现双 S 曲线“先慢后快再慢”的黏滞感）；
        ///  - 退场（growing=false）：FadeShrinkFloor + (1-FadeShrinkFloor)×weight，从 1 轻微缩到 0.75 ——
        ///    「渐变消散，可伴随轻微缩小」，且缩到 0 会让它读成“啵一下消失”而不是消散。
        /// 坏输入一律 Clamp01（NaN⇒0，进场即不可见），绝不把 NaN 乘进 Transform。
        /// </summary>
        public static float ScaleFraction(float weight, bool growing)
        {
            float w = Clamp01(weight);
            if (growing) return w;
            float floor = Clamp01(FadeShrinkFloor);
            return floor + (1f - floor) * w;
        }

        /// <summary>
        /// 覆盖档判定：器/辅助档才竖环，兽/Boss 不覆盖（真身已有大型变身）。
        /// 类别真源**只转调**仓库单源：ArchetypeRules.Classify + ArchetypeRules.IsVessel
        /// （ArchetypeRules.cs 注释明令「禁在其它文件再写一份 switch」）。IsVessel 现为 9 档
        /// （单手/双手/弓/弩/法杖/护甲/盾 + 辅助工具/辅助食物），仅兽/Boss 为 false——
        /// 与简报「只覆盖器/辅助档」逐位一致（G6 单源纪律，语义零变化）。
        /// 为何只按 id 判（category 传 null）：远端 PlayerVisualState 根本没有 category 字段，本地若用真 category、
        /// 远端用 id 猜，双端就会不同步；而 Classify 对 W01~W22 全覆盖、B*/S0* 按前缀兜底
        /// （与 BeastScaleRules.IsVesselArchetype 同一口径）。
        /// 空 id = 没有武魂 = 没有真身可言，直接 false（Classify 对未知/空 id 回落单手近战，不挡就会被当器档）。
        /// </summary>
        public static bool IsEligible(string soulId, string category)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            return ArchetypeRules.IsVessel(ArchetypeRules.Classify(soulId, category));
        }
    }
}
