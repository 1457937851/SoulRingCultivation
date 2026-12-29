using System;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身 · 探针退役标记文案单源（BA8 · T-B08／Q6乙，规格 §2.4.2）
    //
    // 背景：Boss 真身开门（BA5）后，槽键按 K-B13 保留清单拆成「保留键（继续占键走机制位）」与
    //   「退役键（静默 no-op）」。`dd_bossmechanic` 命令保留作调试（禁令表 15 不变、命令数 158 不变）：
    //   · 无参只读段：当前 Boss 的每条机制键逐条标「保留／已退役」（29 条机制键全覆盖）；
    //   · `cast <key>` 旁路（Q6乙）：退役键仍触发但回显必须带「已退役键，仅调试」（禁静默）；
    //   · `dd_trueinput` Boss 分支：左键轮播（游标/CD）＋保留槽键（仍叫「槽N」）＋退役键 no-op 标记＋中键退役。
    //
    // 本类只做**纯 Core 文案/状态判定**（零 UnityEngine / 零 BepInEx / 零 try-catch）：宿主只管拼串，
    //   不得在 ConsoleCommands 里另写一份口径（否则探针与离线锁会分叉）。
    // ============================================================================================

    /// <summary>Boss 真身探针退役标记（BA8）：保留/已退役/调试旁路/中键退役文案与判定单源。</summary>
    public static class BossTrueBodyProbeRules
    {
        /// <summary>保留键标记（K-B13 清单内）。</summary>
        public const string RetainMark = "保留";

        /// <summary>退役键标记（静默 no-op；K-B13 清单外一律退役）。</summary>
        public const string RetiredMark = "已退役";

        /// <summary>退役键 `cast` 调试旁路回显后缀（Q6乙：禁静默，必须明说仅调试）。</summary>
        public const string RetiredCastMark = "已退役键，仅调试";

        /// <summary>Boss 中键（鼠标中键＝原 HeavyKey）在 Boss 真身语境退役的固定文案（「重击键」叫法退役）。</summary>
        public const string MiddleKeyRetiredText = "中键=已退役(no-op)";

        /// <summary>
        /// 该 Boss 的机制键状态标记：保留键 ⇒ <see cref="RetainMark"/>；其余（29 条机制表内的退役键）
        /// ⇒ <see cref="RetiredMark"/>。未知魂/空键 ⇒ <see cref="RetiredMark"/>（防御，调用方只传机制表键）。
        /// </summary>
        public static string KeyStatusMark(string soulId, string mechanicKey)
        {
            return BossRetainedMechanicKeys.IsRetainedKey(soulId, mechanicKey)
                ? RetainMark
                : RetiredMark;
        }

        /// <summary>
        /// 机制键是不是「当前 Boss 机制表内且已退役」的键（`dd_bossmechanic cast` 回显用）：
        /// 机制表内 ∧ 不在保留清单（K-B13）⇒ true。未知键 / 非本魂机制键 / 保留键 ⇒ false。
        /// </summary>
        public static bool IsRetiredMechanicKey(string soulId, string mechanicKey)
        {
            if (string.IsNullOrWhiteSpace(soulId) || string.IsNullOrWhiteSpace(mechanicKey)) return false;
            BossMechanicSpec spec;
            if (!BossMechanicRules.TryGetSpec(soulId.Trim(), mechanicKey.Trim(), out spec)) return false;
            return !BossRetainedMechanicKeys.IsRetainedKey(soulId.Trim(), spec.Key);
        }

        /// <summary>
        /// 退役键计数（`dd_trueinput` Boss 分支「退役键=N」，取代旧「缺口=N」）：
        /// 统计 槽 1-6 中 `RetiresKey=true` 的个数 ＋ 中键退役 1（中键恒退役）。
        /// 口径：S01/S04/S05（无保留槽）⇒ 7；S02/S08（保 1 槽）⇒ 6；S03/S06/S07（保 2 槽）⇒ 5。
        /// 非 Boss/未知魂按 RetiresKey 定义（槽键全退役＋中键）⇒ 7，属防御值（调用方只在 Boss 分支消费）。
        /// </summary>
        public static int RetiredKeyCount(string soulId)
        {
            int n = 0;
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                if (MonsterAttackTemplateRules.RetiresKey(soulId, slot)) n++;
            }
            if (MonsterAttackTemplateRules.RetiresKey(soulId, MonsterAttackTimingRules.HeavyKey)) n++;
            return n;
        }
    }
}
