using System;

namespace DouluoDalu
{
    // 数值封顶与冷却规则（纯核心逻辑，零 Unity/BepInEx 依赖）
    public static class BalanceClampRules
    {
        public static float AttackSpeedMultiplier(float attackSpeedPct, float capPct)
        {
            float maxMult = 1f + Math.Max(0f, capPct) / 100f;
            return Math.Clamp(1f + attackSpeedPct / 100f, 0.3f, maxMult);
        }

        public static float ResistCapPct(float capPct)
        {
            return Math.Clamp(capPct, 0f, 100f);
        }

        public static float ResistCapFraction(float capPct)
        {
            return Math.Clamp(capPct / 100f, 0f, 1f);
        }

        public static float BeastFormCooldown(float configuredSeconds)
        {
            return Math.Max(0f, configuredSeconds);
        }

        // 工单 truebody-cfg：武魂真身时长/冷却改为 BepInEx cfg 可配（[武魂] 真身持续秒数 / 真身冷却秒数）。
        // configured 为 null 表示 cfg 条目尚未绑定（宿主把 CfgXxx?.Value 直接传进来），回落真身 canon 默认；
        // 玩家手改坏 cfg 留下 NaN/±Infinity 同样回落默认（否则 TrueBodyUntil = NaN 会让真身状态机永远卡死）。
        // 其余只钳下限、不设上限：时长最小 1 秒（0 会让真身开即关），冷却最小 0 秒（= 可连续开启，与兽武魂收放冷却同口径）。
        public static float TrueBodyDurationSeconds(float? configured)
        {
            if (!configured.HasValue) return TrueBodyRules.DurationSeconds;
            float value = configured.Value;
            if (float.IsNaN(value) || float.IsInfinity(value)) return TrueBodyRules.DurationSeconds;
            return Math.Max(1f, value);
        }

        public static float TrueBodyCooldownSeconds(float? configured)
        {
            if (!configured.HasValue) return TrueBodyRules.CooldownSeconds;
            float value = configured.Value;
            if (float.IsNaN(value) || float.IsInfinity(value)) return TrueBodyRules.CooldownSeconds;
            return Math.Max(0f, value);
        }

        // M7-05 切片十e：兽武魂收放冷却门禁纯函数——nowSeconds 尚未到达 readyAtSeconds 即视为冷却中（拒绝切换）。
        // 开关双向共用：Enter/Exit 均置 ReadyAt=now+cd，切换后 CD 内再切换（开→关、关→开）一律拒绝。
        // 数值无副作用（纯比较），宿主层据返回值决定 ShowMsg 拒绝 + 不执行切换。
        public static bool InCooldown(float nowSeconds, float readyAtSeconds)
        {
            return nowSeconds < readyAtSeconds;
        }
    }
}
