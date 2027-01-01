using System;

namespace DouluoDalu
{
    // 灵魂震荡来源：背包内魂环吸收 / 地面魂环直接吸收
    public enum SoulShockSource
    {
        Inventory = 0,
        GroundDrop = 1,
    }

    // 纯领域规则层：越级强吸的 4 轮真实伤害（固定基准血量定标 H(槽位) × f(R) + 动态上限反解 + 轮次状态机）
    // 2026-12-30 重构（真源 .scratch/mp-shock-dynamic-cap/spec.md v2）：
    //   每轮伤害 = H(槽位) × f(R)，R = 魂环年份 ÷ 正常槽位上限 B（不含体质）；不再乘玩家最大生命、无固定真伤项。
    //   两条口径红线（禁混）：
    //     ① R 的分母是「正常槽位上限 B」（SoulProgression.CapForSlot），不是「有效上限 E」（含体质）——
    //        会话里的 SlotCap 是 E，只能做判据/展示，不得当 R 的分母（否则有体质加成时 R 被压低、伤害偏轻）。
    //     ② 「是否震荡」判据仍用 E（RequiresShock(year, E) 一字不改）⇒ 有体质加成时 1 < R ≤ E/B 这一段不震荡（伤害 0）；
    //        一旦越过 E，伤害直接跳到 f(E/B)。这是 P2+P3 的必然结果，不是 bug。
    //        并且体质加成越高 E/B 越大 ⇒ 越过边界后的首跳 f(E/B) 越大（「加体质拉长不震荡区间，但越过边界首轮更痛」），
    //        同属拍板口径的固有性质，勿当 bug 修。
    public static class SoulShockRules
    {
        public const int RoundCount = 4;
        public const float IntervalSeconds = 1.0f;

        // f(R) 的折点（R = 年份 ÷ 正常槽位上限 B）：≤1.0 → 0；1.0→1.25 → F1；1.25→1.55 → F2；1.55→1.85 → F3；>1.85 线性续涨。
        // 消费方（DamageRatio 分档、 MaxSurvivableRatio 反解、SkillForgeDesignYearRules.OverLimitShockNote 文案分档）一律读这些常量，禁另抄字面。
        public const float Tier1MaxRatio = 1.25f;
        public const float Tier2MaxRatio = 1.55f;
        public const float Tier3MaxRatio = 1.85f;
        // 命名锚点（不是折点）：R > 1.85 的段与 P4 的「R > 2.5」斜率同为 24/65 ⇒ f(2.5)=0.55 逐位连续，实现只分 4 段。
        public const float Tier4MaxRatio = 2.5f;

        // ★ f(R) 的四个锚点值（单源）：DamageRatio 与 MaxSurvivableRatio 共读，禁在别处再写 0.13 / 0.21 / 0.31 / 0.55。
        // 双精度常量才是真源（反解 / 严格验算走 double，见 S3 精度说明：B=1.5e6 量级 float 的 ulp 会放大成 ±1 年误差）；
        // 对外暴露的 float 常量由同一双精度源派生（禁两处各写一份字面）。
        private const double AnchorF1 = 0.13;   // f(Tier1MaxRatio)
        private const double AnchorF2 = 0.21;   // f(Tier2MaxRatio)
        private const double AnchorF3 = 0.31;   // f(Tier3MaxRatio)
        private const double AnchorF4 = 0.55;   // f(Tier4MaxRatio)
        private const double AnchorTier1 = 1.25;
        private const double AnchorTier2 = 1.55;
        private const double AnchorTier3 = 1.85;
        private const double AnchorTier4 = 2.5;
        public const float F1 = (float)AnchorF1;
        public const float F2 = (float)AnchorF2;
        public const float F3 = (float)AnchorF3;
        public const float F4 = (float)AnchorF4;
        // 斜率单源（由锚点与折点派生，禁另写 0.52 / 4/15 / 1/3 / 24/65 字面）
        private const double Slope1D = AnchorF1 / (AnchorTier1 - 1.0);
        private const double Slope2D = (AnchorF2 - AnchorF1) / (AnchorTier2 - AnchorTier1);
        private const double Slope3D = (AnchorF3 - AnchorF2) / (AnchorTier3 - AnchorTier2);
        private const double Slope4D = (AnchorF4 - AnchorF3) / (AnchorTier4 - AnchorTier3);
        public const float Slope1 = (float)Slope1D;
        public const float Slope2 = (float)Slope2D;
        public const float Slope3 = (float)Slope3D;
        public const float Slope4 = (float)Slope4D;

        // 越级判定：魂环年份超过当前槽位吸收上限（有效上限 E）才震荡 —— 签名与语义一字不改（P3）
        public static bool RequiresShock(int ringYear, float slotCap)
        {
            if (slotCap <= 0f) return false;
            return ringYear > slotCap;
        }

        // f(R)：分段线性、在 [1.0,+∞) 连续且严格单调递增（R ≤ 1 平台）；R ≤ 1 / 非有限 ⇒ 0。
        // 按 Tier1 / Tier2 / Tier3 三个折点分 4 段（Tier4MaxRatio=2.5 与段 4 同斜率，不是折点 ⇒ 不另开分支/不写第二遍斜率）。
        public static float DamageRatio(float r)
        {
            if (!float.IsFinite(r) || r <= 1f) return 0f;
            if (r <= Tier1MaxRatio) return Slope1 * (r - 1f);
            if (r <= Tier2MaxRatio) return F1 + Slope2 * (r - Tier1MaxRatio);
            if (r <= Tier3MaxRatio) return F2 + Slope3 * (r - Tier2MaxRatio);
            return F3 + Slope4 * (r - Tier3MaxRatio);
        }

        // f(y/B)：B（正常槽位上限）≤ 0 / 非有限 / y ≤ 0 ⇒ 0（与 RequiresShock 同款防御）
        public static float DamageRatio(int ringYear, float baseSlotCap)
        {
            if (!float.IsFinite(baseSlotCap) || baseSlotCap <= 0f) return 0f;
            if (ringYear <= 0) return 0f;
            return DamageRatio((float)ringYear / baseSlotCap);
        }

        // 每轮伤害 = H(槽位) × f(y/B)（不再吃 maxHp；无固定真伤项）
        public static float PerRoundDamage(int ringYear, float baseSlotCap, int ringSlot)
        {
            float f = DamageRatio(ringYear, baseSlotCap);
            if (f <= 0f) return 0f;
            return SoulProgression.ShockHpBaseForSlot(ringSlot) * f;
        }

        public static float TotalDamage(int ringYear, float baseSlotCap, int ringSlot)
        {
            return PerRoundDamage(ringYear, baseSlotCap, ringSlot) * RoundCount;
        }

        // f(R) 的双精度版本（仅本类内部：反解 / 严格验算走 double，float 版对外）
        private static double DamageRatioD(double r)
        {
            if (double.IsNaN(r) || double.IsInfinity(r) || r <= 1.0) return 0.0;
            if (r <= AnchorTier1) return Slope1D * (r - 1.0);
            if (r <= AnchorTier2) return AnchorF1 + Slope2D * (r - AnchorTier1);
            if (r <= AnchorTier3) return AnchorF2 + Slope3D * (r - AnchorTier2);
            return AnchorF3 + Slope4D * (r - AnchorTier3);
        }

        // 反解：pool = maxHp + shieldHp ⇒ 扛得住的最大 R（≥ 1.0；NaN/≤0 ⇒ 1.0）。
        // 内部用 double（S3：B=1.5e6 量级时 float 的 ulp 会放大成 ±1 年误差）。
        // 阈值读 F1/F2/F3 锚点常量、斜率读 1/SlopeN（禁手写 3.75 / 3.0 / 2.7083333）。
        private static double MaxSurvivableRatioCore(double pool, int slot)
        {
            double h = SoulProgression.ShockHpBaseForSlot(slot);
            double t = pool / (RoundCount * h);        // t = f(R_max)
            if (double.IsNaN(t) || t <= 0.0) return 1.0;
            if (t <= AnchorF1) return 1.0 + t / Slope1D;
            if (t <= AnchorF2) return AnchorTier1 + (t - AnchorF1) / Slope2D;
            if (t <= AnchorF3) return AnchorTier2 + (t - AnchorF2) / Slope3D;
            return AnchorTier3 + (t - AnchorF3) / Slope4D;
        }

        public static float MaxSurvivableRatio(float pool, int slot)
        {
            return (float)MaxSurvivableRatioCore(pool, slot);
        }

        // 反解年份（内部 double）：floor(R_max × B) 向下取整到年 + O-2(b) 严格验算（等号即 0 血 = 死、无 1 血保底 ⇒ 临界年减 1）。
        // 豁免（M4）：year ≤ B 或 pool ≤ 0 时**不验算**（那一年 f = 0 ⇒ 伤害 0，天然可承受）。
        // B（正常槽位上限）≤ 0 / 非有限 ⇒ 0。
        public static int SurvivableYear(float pool, int slot, float baseSlotCap)
        {
            if (!float.IsFinite(baseSlotCap) || baseSlotCap <= 0f) return 0;
            double h = SoulProgression.ShockHpBaseForSlot(slot);
            double rMax = MaxSurvivableRatioCore(pool, slot);
            double raw = rMax * (double)baseSlotCap;
            if (double.IsNaN(raw) || double.IsInfinity(raw)) return 0;
            int year = (int)Math.Floor(raw);
            if (pool > 0f && year > baseSlotCap
                && (double)RoundCount * h * DamageRatioD((double)year / (double)baseSlotCap) >= (double)pool)
            {
                year -= 1;
            }
            return year;
        }

        // 动态上限 = max(effectiveCap, SurvivableYear(pool, slot, baseSlotCap))（P6；不封顶）。
        // ⚠ 负体质属非法 cfg（房主手改 CfgPhysiqueBonus 为负 ⇒ effectiveCap < baseSlotCap）：行为未定义；
        //    此时 max(E, floor(B)) 会给出 B（pool ≤ 0 时返回 B 而不是更小的 E）——锁现状、不修（不新增 cfg 钳制，属产品变更）。
        public static float DynamicAbsorbCap(float effectiveCap, float pool, int slot, float baseSlotCap)
        {
            float surv = SurvivableYear(pool, slot, baseSlotCap);
            return surv > effectiveCap ? surv : effectiveCap;
        }
    }

    // 震荡会话状态机：宿主只负责按 NextTickAt 调度并施加 PerRoundDamage()，轮次推进逻辑在此可单测
    public sealed class SoulShockSession
    {
        public int RingYear;
        public float BaseSlotCap;   // 正常槽位上限 B（R 的分母，不含体质）
        public float SlotCap;       // 有效上限 E（含体质；仅日志/回显/判据展示，不得当 R 分母）
        public int TargetSlot;
        public string AffixCsv;
        public SoulShockSource SourceType;
        public int CurrentRound;
        public float NextTickAt;

        public SoulShockSession(int ringYear, float baseSlotCap, float slotCap, int targetSlot, string affixCsv, SoulShockSource sourceType, float startTime)
        {
            RingYear = ringYear;
            BaseSlotCap = baseSlotCap;
            SlotCap = slotCap;
            TargetSlot = targetSlot;
            AffixCsv = affixCsv ?? "";
            SourceType = sourceType;
            CurrentRound = 0;
            NextTickAt = startTime + SoulShockRules.IntervalSeconds;
        }

        public bool IsComplete
        {
            get { return CurrentRound >= SoulShockRules.RoundCount; }
        }

        // 本会话的总轮数（恒为 4）：实例成员，便于宿主与测试直接读取
        public int TotalRounds
        {
            get { return SoulShockRules.RoundCount; }
        }

        public int RemainingRounds
        {
            get { return SoulShockRules.RoundCount - CurrentRound; }
        }

        // 每轮真伤 = H(TargetSlot) × f(RingYear / BaseSlotCap)：与玩家当前最大生命无关
        public float PerRoundDamage()
        {
            return SoulShockRules.PerRoundDamage(RingYear, BaseSlotCap, TargetSlot);
        }

        // 推进到 now：返回本次触发了几轮（一次大跳可补齐多轮），到 4 轮后不再推进
        public int Advance(float now)
        {
            int fired = 0;
            while (CurrentRound < SoulShockRules.RoundCount && now >= NextTickAt)
            {
                CurrentRound++;
                fired++;
                NextTickAt += SoulShockRules.IntervalSeconds;
            }
            return fired;
        }
    }
}
