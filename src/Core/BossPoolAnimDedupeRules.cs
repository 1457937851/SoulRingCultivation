using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身 · 招池「同 anim 去重」判据（**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 真源（施工单 BA2）：`spec-boss-truebody-v1.1.md` §2.2.2 / T-B03 / K-B13；
    //   `forensics-boss-anim-events.md`（S07 同一 trigger 被多条招共用 3 组）。
    //
    // 判据：**同一魂的招池内，同一动画名（`Attack.m_attackAnimation`）只保留首条**。
    //   · 首条 = 按 prefab 武器池读入顺序先到的那条：S07 普通版 `Fader_Fissure`(#0) 在
    //     `Fader_Fissure_Intense`(#10) 之前 ⇒ 自然「保普通版」，不写字面量技能名（禁按血量窗口：
    //     真身期玩家血量 ≠ Boss 血量，语义不成立）。
    //   · 适用范围 = **Boss 魂**（`ArchetypeRules.Classify == Boss`）。兽池（B01…）不受影响 ⇒ 兽池 55 零变化。
    //   · 只做纯判定、不碰 Unity 对象、不读时钟、零异常；宿主只把候选喂进来（禁第二份判据）。
    // ============================================================================================

    /// <summary>
    /// 招池同 anim 去重规则（BA2 · T-B03）。判据只看「同魂已接受的招动画名集合」，
    /// 同名保留首条（普通版先于 Intense，见文件头）。
    /// </summary>
    public static class BossPoolAnimDedupeRules
    {
        /// <summary>本判据只对 Boss 魂生效（S01…S08；兽池 55 零变化，L-24 生死线）。</summary>
        public static bool AppliesTo(string soulId)
        {
            if (string.IsNullOrWhiteSpace(soulId)) return false;
            return ArchetypeRules.Classify(soulId.Trim(), null) == WuhunArchetype.Boss;
        }

        /// <summary>
        /// 这条招是否因「同 anim 已在池里」而去重（= 剔）。
        /// <paramref name="accepted"/> **必须是本魂**已接受的招（按入池顺序；宿主传 `set.Templates` 即单魂池，
        /// 跨魂同 anim 不算重复）；同名比较走 Ordinal、trim 后全等。
        /// </summary>
        public static bool IsDuplicateAnimation(string soulId, string animationBase,
            IReadOnlyList<MonsterAttackTemplate> accepted)
        {
            if (!AppliesTo(soulId)) return false;
            if (string.IsNullOrWhiteSpace(animationBase) || accepted == null) return false;
            string anim = animationBase.Trim();
            for (int i = 0; i < accepted.Count; i++)
            {
                string other = accepted[i].AnimationBase;
                if (string.IsNullOrEmpty(other)) continue;
                if (string.Equals(other.Trim(), anim, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
