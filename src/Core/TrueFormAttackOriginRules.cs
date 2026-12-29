using System;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 B14 修 A · 酸液出手点窄门（**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx /
    // 零 Harmony / 零 try-catch）
    //
    // 规格真源：`.scratch/mp-boss-truebody/adjudication-ba10-b14.md` §2.5（修 A）＋
    //           `decision-supplement-n1n2.md`「B14 修法拍板」（2026-12-19 尘：修 A＋风暴硬化＋走甲）。
    //
    // 病灶（B14，确定度 A）：
    //   `SeekerQueen_Spit.m_attackOriginJoint = "PukePoint"`（Boss 池唯一非空出手点关节；probe_a3 第一手）。
    //   玩家真身走原版 `Attack.GetAttackOrigin`（反编译 Attack.cs:812-819）时，
    //   `Utils.FindChild(m_character.GetVisual().transform, "PukePoint")` 恒 null：
    //   蜂后克隆体挂在 `p.transform`（玩家根）下，是 `m_visual` 的**兄弟**，从 m_visual 出发搜不到
    //   ⇒ `GetProjectileSpawnPoint`（Attack.cs:825）解引用 `attackOrigin.position` ⇒ NRE。
    //
    // 修法（窄门）：只对「本地玩家 ∧ 真身激活 ∧ joint 非空」这一种情形出手（宿主 Prefix
    //   `src/TrueFormAttackOriginPatch.cs`）；其余原版路径原样（return true 走原版，零触碰）：
    //     · 怪物 / 队友 / 远端攻击（isLocalPlayer=false）⇒ 原版；
    //     · 非真身期普攻/工坊/法杖/原版武器（trueBodyActive=false）⇒ 原版；
    //     · 22 兽＋其余全部 Boss 招（joint 空）⇒ 原版（原版 len==0 分支直接返回 m_character.transform）。
    //   出手后：在真身克隆体（`BeastMorph.TrueFormDriver` 所挂的 `dd_trueform_*` 子树）上找同名骨骼
    //   ⇒ 找到用克隆体骨骼（`UseCloneJoint`）；找不到（克隆体/骨骼缺失）⇒ 回落玩家根
    //   （`FallbackPlayerRoot`，绝不 NRE，宿主配去重告警 WarnOnce）。
    //
    // 为什么「找不到回落玩家根」也是修而不是将错就错：模板招的出手几何仍按玩家朝向/位置算，
    //   动作判定照常结算（与模内「动作播不出但判定照常」fail-honest 同口径）；比 NRE 风暴+输入停摆好得多，
    //   且克隆体正常在场时根本走不到回落（端内 S06 克隆体带完整骨架）。
    // ============================================================================================

    /// <summary>真身模板招出手点解析的三种去向（宿主 Prefix 唯一消费）。</summary>
    public enum TrueFormAttackOriginPlan
    {
        /// <summary>不走窄门：return true 交回原版 <c>Attack.GetAttackOrigin</c>（零触碰）。</summary>
        UseOriginal = 0,

        /// <summary>用真身克隆体子树上的同名骨骼作为出手点（覆盖 <c>__result</c> 并跳过原版）。</summary>
        UseCloneJoint = 1,

        /// <summary>克隆体/骨骼缺失：回落玩家根（<c>m_character.transform</c>），绝不空引用。</summary>
        FallbackPlayerRoot = 2,
    }

    /// <summary>
    /// <c>Attack.GetAttackOrigin</c> 窄门 Prefix 的纯判据（宿主只喂事实，禁宿主自写 if 链）。
    /// </summary>
    public static class TrueFormAttackOriginRules
    {
        /// <summary>
        /// 窄门三门控：本地玩家 ∧ 真身激活 ∧ 关节名非空。三缺一 ⇒ 原版路径原样（宿主直接 return true）。
        /// <para>① 非本地玩家（怪物/队友/远端）不碰；② 非真身期不碰（保玩家原版武器/工坊/法杖路径零变化）；
        /// ③ joint 空不碰（22 兽全空＋其余 Boss 招全空＋原版武器；原版 len==0 已返回 m_character.transform）。</para>
        /// </summary>
        public static bool ShouldPatch(bool isLocalPlayer, bool trueBodyActive, string attackOriginJoint)
        {
            if (!isLocalPlayer) return false;
            if (!trueBodyActive) return false;
            if (string.IsNullOrEmpty(attackOriginJoint)) return false;
            return true;
        }

        /// <summary>
        /// 三态结论：门控未过 ⇒ <see cref="TrueFormAttackOriginPlan.UseOriginal"/>；
        /// 门控已过 ⇒ 克隆体找到同名骨骼用 <see cref="TrueFormAttackOriginPlan.UseCloneJoint"/>，
        /// 否则回落玩家根 <see cref="TrueFormAttackOriginPlan.FallbackPlayerRoot"/>。
        /// </summary>
        public static TrueFormAttackOriginPlan Resolve(bool isLocalPlayer, bool trueBodyActive,
            string attackOriginJoint, bool cloneJointFound)
        {
            if (!ShouldPatch(isLocalPlayer, trueBodyActive, attackOriginJoint))
                return TrueFormAttackOriginPlan.UseOriginal;
            return cloneJointFound ? TrueFormAttackOriginPlan.UseCloneJoint
                : TrueFormAttackOriginPlan.FallbackPlayerRoot;
        }
    }
}
