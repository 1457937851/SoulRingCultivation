namespace DouluoDalu
{
    // ============================================================================================
    // 吸收读条期「目标引用丢失」判定（纯核心层，零 Unity / BepInEx 引用）
    //
    // 读条分两种吸收源，目标引用不是同一个字段：
    //   * 地面吸收（SoulAbsorbStateMachine.IsGroundLoot == true）：目标是世界里的掉落物（宿主 s_absorbGroundDrop）；
    //   * 背包吸收（IsGroundLoot == false）：目标是背包里的 ItemData（宿主 s_absorbRing）——背包吸收
    //     从头到尾没有地面引用，用地面引用判「丢目标」必然误判。
    //
    // 旧宿主写法（DouluoDalu.cs TickAbsorbMachine 的 else-if 分支）在「地面引用为空」时无条件置
    // interrupted = true，于是背包 H 键读条第一帧就被判成目标丢失 → 读条秒断且无提示（端内实锤 B1）。
    // 判定收敛到本类，宿主只传三个布尔，语义由 Core 单点定义并可离线测（真值表见
    // tests/RingAbsorbChainRepairTests.cs）。
    // ============================================================================================
    public static class SoulAbsorbTargetRules
    {
        /// <summary>
        /// 读条期目标引用是否已丢失（= 需要中断）。
        /// 地面吸收看地面掉落引用，背包吸收看背包环引用；两者互不代替。
        /// </summary>
        /// <param name="isGroundLoot">本次吸收源是否为地面魂环（状态机 IsGroundLoot）。</param>
        /// <param name="hasGroundDropReference">宿主是否仍持有地面掉落引用。</param>
        /// <param name="hasInventoryRingReference">宿主是否仍持有背包魂环引用。</param>
        public static bool TargetLost(bool isGroundLoot, bool hasGroundDropReference, bool hasInventoryRingReference)
        {
            return isGroundLoot ? !hasGroundDropReference : !hasInventoryRingReference;
        }
    }
}
