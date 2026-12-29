using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §6 / D8b / D17 / P3-a）：老档精确清理规则（纯字典操作）。
    //
    // 为什么禁用 SchemaMigrator.RemoveAllDouluoKeys（spec §6.2）：它按 `dd_` 前缀删全部 ⇒ 两个方向都错：
    //   ① 删多：连 dd_food_quickbar 一起删（违反 D17：操作习惯留角色侧，玩家 Alt+1~6 映射丢失）；
    //   ② 删漏：KeyTune 字面是 `DdTune`（大写 D、无 dd_ 前缀）⇒ 前缀扫删不掉，精调表残留成孤儿数据。
    //
    // 本类只做「删哪些键」的单一真源；何时调用（世界档案落盘成功之后，顺序锁）归宿主（B4）。
    // 零 catch：入参 null / 只读字典都提前判，不做异常控制流。
    // ============================================================================================

    /// <summary>一次清理的可观测结果（供日志/审计，不供 UI 刷屏）。</summary>
    public sealed class PurgeResult
    {
        /// <summary>实际删除的键数（只读字典 / 已 purge / null 入参恒为 0）。</summary>
        public int RemovedCount;
        /// <summary>清理后字典的剩余键数。</summary>
        public int KeptCount;
        /// <summary>被删键名清单（按 Ordinal 升序，确定性）。</summary>
        public IReadOnlyList<string> RemovedKeys = new string[0];
    }

    public static class LegacyCharacterPurgeRules
    {
        /// <summary>已清理幂等标记键（P3-a：不升 schema，保持 3；写在角色侧 <c>m_customData</c>）。</summary>
        public const string LegacyPurgedKey = "dd_legacy_purged";

        /// <summary>角色侧唯一保留的 mod 键（D17）：食物/箭矢快捷栏容器。</summary>
        public const string KeptQuickbarKey = FoodQuickbarCodec.KeyFoodQuickbar;

        private static readonly string[] ExplicitRemoveKeys = BuildExplicitRemoveKeys();
        private static readonly HashSet<string> ExplicitRemoveSet = BuildExplicitRemoveSet();

        private static HashSet<string> BuildExplicitRemoveSet()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ExplicitRemoveKeys.Length; i++)
            {
                string key = ExplicitRemoveKeys[i];
                if (string.IsNullOrEmpty(key)) continue;
                if (key == KeptQuickbarKey || key == LegacyPurgedKey) continue;   // 显式保留优先（D17）
                set.Add(key);
            }
            return set;
        }

        private static string[] BuildExplicitRemoveKeys()
        {
            var list = new List<string>();
            list.AddRange(SoulSaveCodec.S1PlayerKeys);        // 魂数据 15 键（含 DdTune）
            list.AddRange(SoulSaveCodec.LegacyRemovedKeys);   // legacy 残留 14 键
            list.Add(SoulFoodCodec.KeyActiveFoods);           // dd_active_foods
            list.Add(SoulFoodRules.KeyElixirReadyAt);         // dd_food_cd_until（无冒号单值）
            list.Add(SoulFoodRules.KeyMeadWindowEndsAt);      // dd_food_mead_until
            list.Add(WorldProfileFoodKeys.KeyCdWorldUid);     // dd_food_cd_world
            list.Add(SoulSaveCodec.KeyMigrationNotice);       // dd_migration_notice（belt-and-braces）
            return list.ToArray();
        }

        /// <summary>字典里是否已有清理幂等标记 <c>dd_legacy_purged</c>。</summary>
        public static bool IsPurged(IDictionary<string, string> customData)
        {
            return customData != null && customData.ContainsKey(LegacyPurgedKey);
        }

        /// <summary>写清理幂等标记（值恒为 "1"）；null ⇒ no-op；只读字典 ⇒ no-op（不抛）。</summary>
        public static void MarkPurged(IDictionary<string, string> customData)
        {
            if (customData == null || customData.IsReadOnly) return;
            customData[LegacyPurgedKey] = "1";
        }

        /// <summary>
        /// 精确清理角色侧 <c>player.m_customData</c> 里的老档魂数据（spec §6.2 白名单 + 前缀族）：
        /// <list type="bullet">
        /// <item>显式删除：S1PlayerKeys(15，含 <c>DdTune</c>) ∪ LegacyRemovedKeys(14) ∪ {dd_active_foods,
        /// dd_food_cd_until, dd_food_mead_until, dd_food_cd_world, dd_migration_notice}；</item>
        /// <item>前缀族删除：以 <c>dd_food_cd_until:</c> 开头的所有键（条数不定）；</item>
        /// <item>显式保留：<c>dd_food_quickbar</c>、<c>dd_legacy_purged</c>、以及任何不匹配上述规则的键（含全部原版键）。</item>
        /// </list>
        /// 边界：null 字典 ⇒ 零删除不抛；只读字典 ⇒ 不做任何修改、零删除不抛（无 catch）；
        /// 已带 <c>dd_legacy_purged</c> ⇒ 幂等短路零删除（二次调用不误删后来新增的键）。
        /// </summary>
        public static PurgeResult Purge(IDictionary<string, string> customData)
        {
            var result = new PurgeResult();
            if (customData == null) return result;
            if (customData.IsReadOnly || IsPurged(customData))
            {
                result.KeptCount = customData.Count;
                return result;
            }

            var snapshot = new List<string>(customData.Keys);
            var removed = new List<string>();
            for (int i = 0; i < snapshot.Count; i++)
            {
                string key = snapshot[i];
                if (string.IsNullOrEmpty(key)) continue;
                if (key == KeptQuickbarKey || key == LegacyPurgedKey) continue;
                if (ExplicitRemoveSet.Contains(key)
                    || key.StartsWith(SoulFoodCodec.KeyElixirCdPrefix, StringComparison.Ordinal))
                {
                    removed.Add(key);
                }
            }
            removed.Sort(StringComparer.Ordinal);
            for (int i = 0; i < removed.Count; i++) customData.Remove(removed[i]);

            result.RemovedCount = removed.Count;
            result.RemovedKeys = removed;
            result.KeptCount = customData.Count;
            return result;
        }
    }
}
