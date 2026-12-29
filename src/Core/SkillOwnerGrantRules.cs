using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // D26（2026-12-17）：「自定义技能仅自己拿」（owner-only grant）纯核心规则。
    //
    // 口径（尘已拍板，全按推荐）：
    //   · 定义 OwnerId 为空 = 老定义/内置定义，**维持全服共享**（零回归，不猜测归属）；
    //   · 定义 OwnerId 非空 = 设计者角色（Player.GetPlayerID() 十进制串）专属：只有同一角色能从抽签池获得；
    //     他人想拿必须从模板库复制成自己的副本（副本带自己的 OwnerId，由工坊复制/保存盖章）；
    //   · 本地身份取不到（空串）= **fail-closed**：只放行 owner 空的老定义，别人带 owner 的一律不自动授予；
    //   · 同环「自己的必定技」优先于「同环老共享必定技」：若该玩家在 (wuhun, fixed_ring) 上有一条自己的必定条目，
    //     就把该玩家池里同一 (wuhun, fixed_ring) 的 owner 空老必定条目剔掉（仅影响该玩家自己的池，别人照旧）；
    //   · 只裁剪「可自动授予的抽签池条目」，**不动定义本体**（已学会的别人的技能照旧能施放/显示）。
    //
    // 纯核心层：零 Unity / 零 BepInEx / 零 catch（Gate b 棘轮：新文件不放 catch）。
    // ============================================================================================

    public static class SkillOwnerGrantRules
    {
        /// <summary>
        /// 该定义能否自动授予给 <paramref name="localOwnerId"/> 这个角色。
        /// 空定义 owner ⇒ true（老定义/内置全服共享）；本地身份空 ⇒ false（fail-closed）；
        /// 否则 Ordinal 全等。
        /// </summary>
        public static bool IsGrantable(string defOwnerId, string localOwnerId)
        {
            string owner = defOwnerId ?? "";
            if (owner.Length == 0) return true;
            string local = localOwnerId ?? "";
            if (local.Length == 0) return false;
            return string.Equals(owner, local, StringComparison.Ordinal);
        }

        /// <summary>
        /// 把某武魂的抽签池条目按本地角色身份裁剪（返回新列表，**不改输入**，与 FilterDefsBySnapshot 同范式）。
        /// <para>① 逐条套 <see cref="IsGrantable"/>：别人的带 owner 条目被剔除，老共享/自己的保留；</para>
        /// <para>② 同环自己优先：该玩家在 (wuhun, fixed_ring) 上已有自己的必定条目 ⇒ 同环 owner 空的老共享必定条目被剔除
        /// （否则两条都进池，FindFixed 按池内顺序取第一个并报 dupFixed，先拿哪条取决于加载顺序、玩家不可控）。</para>
        /// </summary>
        public static List<SkillGrantEntry> FilterForOwner(IReadOnlyList<SkillGrantEntry> entries, string localOwnerId)
        {
            var result = new List<SkillGrantEntry>();
            if (entries == null || entries.Count == 0) return result;
            string local = localOwnerId ?? "";
            HashSet<string> ownFixedKeys = null;
            if (local.Length > 0)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e == null || e.FixedRing < 1) continue;
                    if (!string.Equals(e.OwnerId ?? "", local, StringComparison.Ordinal)) continue;
                    if (ownFixedKeys == null) ownFixedKeys = new HashSet<string>(StringComparer.Ordinal);
                    ownFixedKeys.Add(FixedKey(e));
                }
            }
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null) continue;
                string owner = e.OwnerId ?? "";
                if (!IsGrantable(owner, local)) continue;
                // 自己的必定技压过同环老共享必定技（只对该玩家生效；老共享本身不删）
                if (owner.Length == 0 && e.FixedRing >= 1 && ownFixedKeys != null && ownFixedKeys.Contains(FixedKey(e))) continue;
                result.Add(e);
            }
            return result;
        }

        private static string FixedKey(SkillGrantEntry e)
        {
            return (e.WuhunId ?? "") + "|" + e.FixedRing.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
