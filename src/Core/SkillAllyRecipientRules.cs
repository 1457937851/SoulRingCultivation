using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 片 4c-4（友方追加）**纯规则单源**：友方接收者名单的**追加**合并语义 + 兜底提示的节流判据。
    ///
    /// <para><b>为什么放 Core</b>：消费点 <c>SkillPayloadExecutor.ResolveFriendlyPlayers</c> 跑在 Unity 宿主侧
    /// （只引 Core 的 xUnit 进程跑不到），但「选区友方必须**追加**进半径查询结果、而不是把结果整份替换掉」
    /// 恰恰是最容易被后人改回去的一行语义。把合并/节流这两段零 Unity 依赖的纯逻辑收在本类，
    /// 宿主只剩「取真值 → 调本类」；xUnit 用引用类型（string）就能把「追加 / 去重 / 保序」逐条钉死。</para>
    ///
    /// <para><b>语义（规格 §4 4c-4 + findings §四）</b>：
    /// ① <see cref="AppendDistinct{T}"/> = 把 <paramref name="extra"/> 追加到 <paramref name="result"/> 尾部，
    ///    已存在的引用不重复添加（半径查询结果在前、选区友方在后，保持确定性顺序）；
    /// ② <see cref="ShouldSuppressFallbackNotice"/> = 兜底提示（「没找到友方」）的节流：同一技能 1 次/窗口，
    ///    防持续域按 tick 每跳刷一条 HUD 消息。</para>
    ///
    /// <para><b>明确不在本类</b>：谁算「友方」是 <c>SkillTargetSnapshot.IsFriendlyTarget</c> 的单源职责（Unity 侧），
    /// 本类不复制任何关系判定。</para>
    /// </summary>
    public static class SkillAllyRecipientRules
    {
        /// <summary>兜底提示的节流窗口（秒）：同一技能在该窗口内最多提示一次。</summary>
        public const float FallbackNoticeWindowSeconds = 2f;

        /// <summary>
        /// 友方接收者**追加**合并：<paramref name="extra"/> 中非空且尚未出现在 <paramref name="result"/> 的项，
        /// 按原顺序追加到尾部。任一侧为 null = 无事发生（调用方零分支）。
        /// </summary>
        public static void AppendDistinct<T>(List<T> result, IReadOnlyList<T> extra) where T : class
        {
            if (result == null || extra == null) return;
            IEqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < extra.Count; i++)
            {
                T item = extra[i];
                if (item == null) continue;
                bool seen = false;
                for (int j = 0; j < result.Count; j++)
                {
                    if (comparer.Equals(result[j], item)) { seen = true; break; }
                }
                if (!seen) result.Add(item);
            }
        }

        /// <summary>
        /// 兜底提示是否应当**抑制**（true = 本跳不再提示）：
        /// 距上次提示不足 <see cref="FallbackNoticeWindowSeconds"/> 且技能身份相同 ⇒ 抑制；
        /// 换技或窗口已过 ⇒ 放行（<paramref name="lastAt"/> 用 <c>float.NegativeInfinity</c> 表示「从未提示」）。
        /// </summary>
        public static bool ShouldSuppressFallbackNotice(float now, float lastAt, string skillId, string lastSkillId)
        {
            if (float.IsNaN(now) || now - lastAt >= FallbackNoticeWindowSeconds) return false;
            return string.Equals(skillId ?? "", lastSkillId ?? "", StringComparison.Ordinal);
        }
    }
}
