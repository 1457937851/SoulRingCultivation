namespace DouluoDalu
{
    // P2 波 · 片 3 · P2-4「强制背刺」纯规则（零 Unity / 零 BepInEx / 零 Harmony）。
    //
    // 职责只有一个：把「旗标在不在」折成「本发强制视为背刺」的语义口子。判定算术**不在这里**——
    // 背刺阈值单源 PassiveEngineRules.BackstabDotThreshold（src/Core/PassiveEngine.cs），
    // 位置判定单源 PassiveRuntime.ComputeBackstabDot（4 个 float 的水平点积，方向 = victim − attacker）。
    //
    // 本项**零新调用点**：技能伤害今天已经过 Character.Damage Prefix（p2-wave-spec 审察 B2），再加第二个
    // EvaluateAndApplyBackstab 调用点 = 同一发双结算（双掷点 / DamagePct 折两次 / 护盾双同步）。
    // 「敌人身后落点」的几何在 SkillDisplacementRules.ResolveBehindPoint（与 destination_mode 同文件，单源）。
    public static class SkillBackstabRules
    {
        // 强制背刺旗标（数据侧 set_cooldown_or_flag 的 flag 原文；自由文本 ⇒ 旧端存了不用 = 零换包边界）。
        public const string FlagForceBackstab = "dd_force_backstab";

        // 旗标 → 是否强制判定为背刺（保持一个显式口子：宿主只读旗标，本函数承载「有旗标就算」的语义）。
        public static bool ForcesBackstab(bool flagActive)
        {
            return flagActive;
        }
    }
}
