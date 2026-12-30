using System;

namespace DouluoDalu
{
    /// <summary>
    /// 器武魂 / 辅助档真身「武器光膜」的**队友可见**判据（2026-12-30 A2 拍板，纯 Core 零 Unity）。
    ///
    /// <para>零新 RPC / 零新 ZDO 键：复用既有 4Hz 玩家视觉镜像（<c>dd_vis_morph</c> 的 <c>MorphMode</c> + <c>SoulId</c>）。
    /// 远端玩家满足「活着 ∧ <c>MorphMode >= 2</c>（武魂真身）∧ SoulId 属器/辅助档」⇒ 队友端给其手持物/防具贴同色光膜；
    /// 否则清场。器档判定复用 <see cref="BeastScaleRules.IsVesselArchetype"/>（远端无 category，按 id 判定），
    /// 与本地 <c>SkillSystem.TrueBody</c> 的器档守卫同一判据，禁再造第二份分类。</para>
    /// </summary>
    public static class WeaponGlowRemoteRules
    {
        /// <summary>视觉镜像里的「武魂真身」形态位（<c>MorphMode</c>：0=无，1=附体，2=真身）。</summary>
        public const int TrueBodyMorphMode = 2;

        /// <summary>远端该玩家此刻是否应贴武器/防具光膜。</summary>
        public static bool ShouldGlow(string soulId, int morphMode, bool isDead)
        {
            if (isDead) return false;
            if (morphMode < TrueBodyMorphMode) return false;
            if (string.IsNullOrEmpty(soulId)) return false;
            return BeastScaleRules.IsVesselArchetype(soulId, null);
        }
    }
}
