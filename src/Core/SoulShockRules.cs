using System;

namespace DouluoDalu
{
    // 灵魂震荡来源：背包内魂环吸收 / 地面魂环直接吸收
    public enum SoulShockSource
    {
        Inventory = 0,
        GroundDrop = 1,
    }

    // 纯领域规则层：越级强吸的 4 轮混合真实伤害（档位判定 + 单轮伤害 + 轮次状态机）
    public static class SoulShockRules
    {
        public const int RoundCount = 4;
        public const float IntervalSeconds = 1.0f;

        // 档位阈值（R = 环年份 ÷ 槽位上限）：四档 ≤1.25 / ≤1.55 / ≤1.85 / >1.85。
        // 消费方（DamagePct 分档、 SkillForgeDesignYearRules.OverLimitShockNote 文案分档）一律读这三个常量，禁另抄字面。
        public const float Tier1MaxRatio = 1.25f;
        public const float Tier2MaxRatio = 1.55f;
        public const float Tier3MaxRatio = 1.85f;

        // 越级判定：魂环年份超过当前槽位吸收上限才震荡
        public static bool RequiresShock(int ringYear, float slotCap)
        {
            if (slotCap <= 0f) return false;
            return ringYear > slotCap;
        }

        // 档位百分比：R = 年份 / 槽位上限，四档 13% / 21% / 31% / 55%
        public static float DamagePct(int ringYear, float slotCap)
        {
            if (!RequiresShock(ringYear, slotCap)) return 0f;
            float r = ringYear / slotCap;
            if (r <= Tier1MaxRatio) return 0.13f;
            if (r <= Tier2MaxRatio) return 0.21f;
            if (r <= Tier3MaxRatio) return 0.31f;
            return 0.55f;
        }

        // 固定部分：4 + 3×环位（环位 1..9，越靠后的槽位吸超限环越痛）
        public static float FixedDamagePerRound(int ringSlot)
        {
            return 4f + 3f * Math.Clamp(ringSlot, 1, 9);
        }

        // 单轮真伤 = 当前最大生命 × 档位% + 固定部分（未越级时为 0）
        public static float PerRoundDamage(int ringYear, float slotCap, float maxHealth, int ringSlot)
        {
            float pct = DamagePct(ringYear, slotCap);
            if (pct <= 0f) return 0f;
            return MathF.Max(0f, maxHealth) * pct + FixedDamagePerRound(ringSlot);
        }

        public static float TotalDamage(int ringYear, float slotCap, float maxHealth, int ringSlot)
        {
            return PerRoundDamage(ringYear, slotCap, maxHealth, ringSlot) * RoundCount;
        }
    }

    // 震荡会话状态机：宿主只负责按 NextTickAt 调度并施加 PerRoundDamage，轮次推进逻辑在此可单测
    public sealed class SoulShockSession
    {
        public int RingYear;
        public float SlotCap;
        public int TargetSlot;
        public string AffixCsv;
        public SoulShockSource SourceType;
        public int CurrentRound;
        public float NextTickAt;

        public SoulShockSession(int ringYear, float slotCap, int targetSlot, string affixCsv, SoulShockSource sourceType, float startTime)
        {
            RingYear = ringYear;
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

        public float PerRoundDamage(float maxHealth)
        {
            return SoulShockRules.PerRoundDamage(RingYear, SlotCap, maxHealth, TargetSlot);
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
