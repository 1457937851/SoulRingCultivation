using System;

namespace DouluoDalu
{
    // 施法激活门禁的 4 类规则（ADR-0007）
    // B 片「激活门禁留包化」：②③ 两档的判据由「手持 / 穿戴」改为「背包有件」，
    // 四档枚举名与 Classify 返回值保持不变（改名会牵连 UI 与多处测试）。
    public enum SoulActivationClass
    {
        // ① 兽武魂 / Boss 武魂：必须已开启附体（或 30 秒限时爪击窗口）
        BeastOrBossShift,
        // ② 战斗器武魂（含 W18 盾）：留包即可 —— 背包里有魂绑件就放行，手持与否不参与判定
        HeldCombatWeapon,
        // ③ 护甲武魂：留包即可（拍板 C）—— 背包有件就放行，穿戴与否不参与判定
        WornSoulArmor,
        // ④ 非战斗器皿（天工锤 / 丰饶耙 / 灵肴鼎）：留在本人背包即可，允许切常规武器作战
        InventoryUtility
    }

    // 门禁输入快照：宿主层把背包/手持/穿戴/附体状态一次性折算成布尔值，规则层保持纯函数
    public sealed class SoulActivationInput
    {
        public bool IsAwakened;
        public string SoulId = "";
        public string SoulCategory = "";

        // 形态类
        public bool BeastFormActive;
        public bool ClawsActive;

        // 器武魂持有状态
        // 判据已统一到 HasSoulboundInInventory（见 Evaluate）；手持/盾位/穿戴三个字段继续由宿主如实填充，
        // 供显示层与诊断使用，规则层不再用它们做放行判定。
        public bool IsHoldingSoulboundWeapon;
        public bool IsEquippedSoulboundShield;
        public bool IsWearingSoulboundArmor;
        public bool HasSoulboundInInventory;
    }

    public readonly struct SoulActivationResult
    {
        public SoulActivationResult(bool allowed, SoulActivationClass activationClass, string denyReasonKey)
        {
            Allowed = allowed;
            Class = activationClass;
            DenyReasonKey = denyReasonKey ?? "";
        }

        public bool Allowed { get; }

        public SoulActivationClass Class { get; }

        // 本地化键（L.T 直接可用）；放行时为空串
        public string DenyReasonKey { get; }
    }

    // 激活施法门禁的纯规则层（宿主 IsSoulActive 退化为薄适配器）
    public static class SoulActivationRules
    {
        public const string ReasonNeedSoul = "skill_need_soul";
        public const string ReasonNeedBeastForm = "skill_need_beastform";
        // 保留：C 片新增的技能粒度施法门复用同一文案键
        public const string ReasonNeedHeldWeapon = "skill_need_holdweapon";
        public const string ReasonNeedWornArmor = "skill_need_weararmor";

        public static SoulActivationClass Classify(string soulId, string category)
        {
            string id = (soulId ?? string.Empty).Trim();
            switch (id)
            {
                case "W11": case "W12": case "W13":
                    return SoulActivationClass.WornSoulArmor;
                case "W16": case "W17": case "W22":
                    return SoulActivationClass.InventoryUtility;
            }

            if (IsCategory(category, ArchetypeRules.CategoryBeast)
                || IsCategory(category, ArchetypeRules.CategoryBoss)
                || id.StartsWith("B", StringComparison.Ordinal)
                || id.StartsWith("S0", StringComparison.Ordinal))
            {
                return SoulActivationClass.BeastOrBossShift;
            }

            // W01~W08 / W10 / W15 / W18~W21 与未知器武魂：一律落在战斗器武魂档（B 片后判据 = 背包有件）
            return SoulActivationClass.HeldCombatWeapon;
        }

        public static SoulActivationResult Evaluate(SoulActivationInput input)
        {
            var x = input;
            SoulActivationClass cls = x == null
                ? SoulActivationClass.HeldCombatWeapon
                : Classify(x.SoulId, x.SoulCategory);

            if (x == null || !x.IsAwakened)
            {
                return new SoulActivationResult(false, cls, ReasonNeedSoul);
            }

            switch (cls)
            {
                case SoulActivationClass.BeastOrBossShift:
                    return x.BeastFormActive || x.ClawsActive
                        ? Allow(cls)
                        : Deny(cls, ReasonNeedBeastForm);

                case SoulActivationClass.InventoryUtility:
                    // 零普攻能力的器皿：留包即可施法，切普通武器不影响
                    return x.HasSoulboundInInventory ? Allow(cls) : Deny(cls, ReasonNeedSoul);

                case SoulActivationClass.WornSoulArmor:
                    // 拍板 C：护甲武魂同样留包即可（禁卸 / 禁顶替的装备纪律仍由 EquipDiscipline 侧把关）
                    return x.HasSoulboundInInventory ? Allow(cls) : Deny(cls, ReasonNeedWornArmor);

                default:
                    // ② 战斗器武魂（含 W18 盾）：留包即可。盾位装备 / 手持的旧双判据整体并入背包判 ——
                    // 装备中的件本身就在背包列表里，所以「穿着 / 拿着」天然满足。
                    return x.HasSoulboundInInventory ? Allow(cls) : Deny(cls, ReasonNeedHeldWeapon);
            }
        }

        public static bool IsAllowed(SoulActivationInput input)
        {
            return Evaluate(input).Allowed;
        }

        private static bool IsCategory(string category, string expected)
        {
            return string.Equals((category ?? string.Empty).Trim(), expected, StringComparison.OrdinalIgnoreCase);
        }

        private static SoulActivationResult Allow(SoulActivationClass cls)
        {
            return new SoulActivationResult(true, cls, "");
        }

        private static SoulActivationResult Deny(SoulActivationClass cls, string reasonKey)
        {
            return new SoulActivationResult(false, cls, reasonKey);
        }
    }
}
