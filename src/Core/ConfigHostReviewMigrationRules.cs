using System;

namespace DouluoDalu
{
    // ============================================================================================
    // forge-audit §4.9：cfg 键改名「允许玩家创造」→「服主审查」+ 语义翻转（值取反）的**取反纯函数**。
    //
    // 为什么单独一层（而不是复用 ConfigLocalizationRules / ConfigDefaultMigrationRules）：
    //   · ConfigLocalizationRules = 英文→中文键本地化 + **原样搬值**（ConfigKeyMigrateAction 无取反能力，
    //     复用会把 ConfigLocalizationRules.Count 213→214 并污染本地化语义）；
    //   · ConfigDefaultMigrationRules = 同键改默认值的**版本闸**迁移（storedVersion < introducedInVersion），
    //     且老键/新键是两个不同的键名，不是同键改默认值。
    // ⇒ 本层是第三种迁移类型：改名 + 值取反，**presence-based**（老键在才迁，迁后老键被孤儿清理剔除，
    //   下次启动老键缺失 ⇒ no-op），不进版本号闸门、不 bump CurrentDefaultsVersion。
    //
    // 宿主接线（DouluoDalu.cs 的 MigrateHostReviewFlag）在后续小单：读 legacyRawValues 里老键原始串 →
    // 本函数取反 → 写 CfgHostReview.Value；老键随后由 PruneOrphanedConfigEntries 剔除。
    // 本文件只放纯函数，零 Unity / BepInEx 依赖，xUnit 直测。
    // ============================================================================================

    public static class ConfigHostReviewMigrationRules
    {
        /// <summary>老键所在 cfg 节（改名前后节名不变）。</summary>
        public const string Section = "治理-创造权限";

        /// <summary>老键显示名（改名前）。</summary>
        public const string LegacyKey = "允许玩家创造";

        /// <summary>新键显示名（改名后「服主审查」）。</summary>
        public const string NewKey = "服主审查";

        /// <summary>新键出厂默认值（审查开启 = true，与 headline「未经审核的投稿绝不入池」一致）。</summary>
        public const bool NewDefaultValue = true;

        /// <summary>
        /// 改名 + 值取反迁移纯函数（presence-based，幂等）。
        /// <paramref name="legacyRawValue"/> = 老键的 cfg 原始串（老键缺失传 null）；
        /// <paramref name="newKeyPresent"/> = 新键是否已存在于文件（幂等闸：新键已在场则不覆盖）。
        /// 返回 <c>bool?</c>：<c>null</c> = 不动作（老键缺失 / 新键已在场 / 无法解析）；<c>true/false</c> = 应写新键的值（= 老值取反）。
        /// </summary>
        public static bool? ResolveMigratedValue(string legacyRawValue, bool newKeyPresent)
        {
            if (newKeyPresent) return null;          // 新键已在场：新值优先，不覆盖（幂等，与键搬迁 PreferNew 同口径）
            if (legacyRawValue == null) return null; // 老键缺失：不动作
            bool legacy;
            if (!TryParseBool(legacyRawValue, out legacy)) return null; // 无法解析：fail-closed 不动作（保留出厂 true）
            return !legacy;
        }

        /// <summary>
        /// 宽松 bool 解析（cfg 文本里 BepInEx bool 通常写 "true"/"false"，兼容大小写与 1/0；
        /// 无法解析一律 false，不抛异常、不吞成默认值）。
        /// </summary>
        public static bool TryParseBool(string raw, out bool value)
        {
            value = false;
            if (raw == null) return false;
            string t = raw.Trim();
            if (string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) || t == "1")
            {
                value = true;
                return true;
            }
            if (string.Equals(t, "false", StringComparison.OrdinalIgnoreCase) || t == "0")
            {
                value = false;
                return true;
            }
            return false;
        }
    }
}
