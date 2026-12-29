using System;

namespace DouluoDalu
{
    // A05（兽武魂开武魂后装备/身体颜色变回去）换装补染判据纯规则（零 Unity 依赖，可离线单测）。
    // 宿主只执行本文件的判定，不自己重写「要不要染 / 要不要扫」的口径。
    // 2026-12-17 尘拍板 Q10＝染发：旧口径「头发/胡须不染（保持原版发色）」作废，发须纳入染色。
    public static class BeastTintRules
    {
        // 染色是否处于激活形态：附体或真身任一开着才算（非附体/非真身态一律不染）。
        public static bool IsTintModeActive(bool beastFormActive, bool trueBodyActive)
        {
            return beastFormActive || trueBodyActive;
        }

        // 单个渲染器是否需要补染：未在已染账本（alreadyTinted=false）才补；已染过（true）跳过 ⇒
        // 身体/装备/头发/胡须一律不重复写 MaterialPropertyBlock（Q10 已把发须纳入）。
        public static bool NeedsEnsureTint(bool alreadyTinted)
        {
            return !alreadyTinted;
        }

        // 事件兜底早退：只有「换装事件打过待补染标记」且形态仍激活才进入 EnsureFor 扫描；
        // 无标记立即返回，不做任何 renderer 遍历/数组分配。
        public static bool ShouldDrainPending(bool hasPendingEquipmentEvent, bool tintModeActive)
        {
            return hasPendingEquipmentEvent && tintModeActive;
        }

        // Q10 染发（2026-12-17 尘拍板）：原版 VisEquipment.SetupHairRenderer 每帧用发色覆盖头发/胡须的 MPB，
        // 其 Postfix 每帧都要跑；是否补写由「该 VisEquipment 是否登记在染色态（有激活期望色）」决定：
        // 未登记返回 false 立即早退（原版发色分毫不动），登记了才补写兽色。
        public static bool ShouldApplyHairTint(bool hasActiveTint)
        {
            return hasActiveTint;
        }
    }
}
