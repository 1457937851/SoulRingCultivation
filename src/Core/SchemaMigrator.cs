using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    public enum SchemaLoadStatus
    {
        Current = 0,
        NewCharacterInitialized = 1,
        LegacyReset = 2,
        Migrated = 3,
        FutureVersionReadOnly = 4,
        MigrationFailed = 5
    }

    public sealed class SchemaLoadResult
    {
        public SchemaLoadStatus Status;
        public int SavedVersion;
        public int CurrentVersion;
        public int MigratedFromVersion;
        public bool IsReadOnly;
        public bool WasLegacyReset;
        public string WarningMessage = "";
        // 迁移过程中的非阻断提示（如 v2→v3 满 9/9 退还技能），与只读保护的 WarningMessage 区分
        public string MigrationNotice = "";
        public SoulSaveData Data = new SoulSaveData();
    }

    public static class SchemaMigrator
    {
        /// <summary>
        /// 当前存档架构版本。v2 = M2 四表并轨（旧 <c>SkillId</c> 口径 <c>W01_active_1</c> 统一改写为
        /// <c>W01_A01</c>）。唯一真源仍是 <see cref="SoulSaveCodec.CurrentSchemaVersion"/>，这里只是给
        /// 迁移相关代码一个就近可读的别名。
        /// </summary>
        public const int CurrentSchemaVersion = SoulSaveCodec.CurrentSchemaVersion;

        /// <summary>
        /// 逐版本迁移表：键为「源版本」，值为「升级到 v(n+1) 的一步」。
        /// 每一步都必须**幂等**且**无损**（见 <see cref="MigrateV1ToV2"/> 的契约说明）。
        /// </summary>
        public static readonly IReadOnlyDictionary<int, Func<IDictionary<string, string>, bool>> DefaultMigrations =
            new Dictionary<int, Func<IDictionary<string, string>, bool>>
            {
                { 1, MigrateV1ToV2 },
                { 2, MigrateV2ToV3 }
            };

        /// <summary>
        /// v1 → v2：把旧版 <c>LearnedSkill.SkillId</c>（<c>W01_active_1</c> / <c>W01_passive_1</c>）
        /// 统一规范为 M2 唯一口径 <c>{WuhunId}_{A|P}{Slot:00}</c>（<c>W01_A01</c> / <c>W01_P01</c>）。
        ///
        /// 契约（三条硬要求）：
        /// 1. **幂等**：已经是 <c>W01_A01</c> 的记录一字不改；<c>dd_skills</c> 缺失或为空直接返回 true。
        /// 2. **无损**：逐段处理 <c>dd_skills</c>——解不出来的脏段**原样保留**，绝不因为一次迁移丢掉玩家的技能；
        ///    只有真正读懂了（<c>WuhunId</c> + <c>Type</c> + <c>Slot</c> 齐全，或旧 id 能解析出槽位）才改写。
        /// 3. **不猜**：类型（<c>active</c>/<c>passive</c>）判不出来时保持原样，宁可让面板走兜底解析，也不把 A 猜成 P。
        /// 本方法只改 <c>dd_skills</c> 一个键；版本号递增、legacy 键清理与提交回原字典都由
        /// <see cref="LoadAndMigrate(IDictionary{string, string}, float, bool, Action{string})"/>
        /// 的步进框架统一负责。
        /// </summary>
        public static bool MigrateV1ToV2(IDictionary<string, string> data)
        {
            if (data == null) return false;

            string raw;
            if (!data.TryGetValue(SoulSaveCodec.KeySkills, out raw) || string.IsNullOrEmpty(raw)) return true;

            var segments = SoulSaveCodec.SplitRaw(raw, ';');
            var rebuilt = new List<string>(segments.Count);
            bool changed = false;

            for (int i = 0; i < segments.Count; i++)
            {
                string segment = segments[i];
                if (string.IsNullOrEmpty(segment)) continue; // 空段（`;;`）不带信息，重写时自然收敛

                SkillRefRecord rec = SoulSaveCodec.DecodeSkillRecord(segment);
                if (rec == null)
                {
                    // 解不出来的脏段原样保留：迁移绝不能变成「删技能」
                    rebuilt.Add(segment);
                    continue;
                }

                string current = rec.SkillId ?? "";
                string canonical = SkillIdFormat.CanonicalizeRecord(current, rec.WuhunId, rec.Type, rec.Slot);
                if (canonical.Length == 0 || string.Equals(canonical, current, StringComparison.Ordinal))
                {
                    rebuilt.Add(segment);
                    continue;
                }

                rec.SkillId = canonical;
                rebuilt.Add(SoulSaveCodec.EncodeSkillRecord(rec));
                changed = true;
            }

            if (!changed) return true;

            data[SoulSaveCodec.KeySkills] = string.Join(";", rebuilt.ToArray());
            return true;
        }

        /// <summary>
        /// v2 → v3：把 slot7 的普通技能挪到第一个空位（跳过 7），并为已达第 7 环的旧档补授真身到 slot7。
        /// 9/9 无空位时退还该 slot7 普通技能（置 <see cref="SoulSaveCodec.KeyMigrationNotice"/> 供上层提示，绝不静默丢）。
        ///
        /// 契约（与 v1→v2 同口径）：
        /// 1. **幂等**：slot7 已是真身、无 slot7 普通技能且不缺真身时，一字不改；
        /// 2. **无损**：解不出来的脏段由 <see cref="SoulSaveCodec.DecodeSkills"/> 跳过（只动能读懂的记录）；
        ///    被退还的技能不静默消失，而是通过迁移通知键上报；
        /// 3. **只动 dd_skills**：版本号递增、通知键清理与提交回原字典由 LoadAndMigrate 步进框架统一负责。
        /// </summary>
        public static bool MigrateV2ToV3(IDictionary<string, string> data)
        {
            if (data == null) return false;

            string raw;
            if (!data.TryGetValue(SoulSaveCodec.KeySkills, out raw) || string.IsNullOrEmpty(raw)) return true;

            var skills = SoulSaveCodec.DecodeSkills(raw);
            if (skills.Count == 0) return true;

            int rings = 0;
            string ringsRaw;
            if (data.TryGetValue(SoulSaveCodec.KeyRings, out ringsRaw))
                rings = SoulSaveCodec.DecodeRings(ringsRaw).Count;

            string wuhunId = "";
            string wid;
            if (data.TryGetValue(SoulSaveCodec.KeySoulId, out wid)) wuhunId = wid ?? "";

            var result = SkillSlotRules.MigrateSlot7(skills, rings, wuhunId);

            if (result.Refunded && result.RefundedSkill != null)
            {
                data[SoulSaveCodec.KeyMigrationNotice] =
                    (result.RefundedSkill.Prefix ?? "") + (result.RefundedSkill.Name ?? "");
            }

            if (!result.Changed) return true;

            data[SoulSaveCodec.KeySkills] = SoulSaveCodec.EncodeSkills(result.Skills);
            return true;
        }

        public static SchemaLoadResult LoadAndMigrate(
            IDictionary<string, string> customData,
            float defaultSpirit = 50f,
            bool persistCooldowns = true,
            Action<string> warningSink = null)
        {
            return LoadAndMigrate(
                customData,
                CurrentSchemaVersion,
                DefaultMigrations,
                null,
                defaultSpirit,
                persistCooldowns,
                warningSink);
        }

        public static SchemaLoadResult LoadAndMigrate(
            IDictionary<string, string> customData,
            int currentSchemaVersion,
            IReadOnlyDictionary<int, Func<IDictionary<string, string>, bool>> migrations = null,
            Func<IDictionary<string, string>, bool> validator = null,
            float defaultSpirit = 50f,
            bool persistCooldowns = true,
            Action<string> warningSink = null)
        {
            if (customData == null) throw new ArgumentNullException(nameof(customData));
            if (currentSchemaVersion < 1) throw new ArgumentOutOfRangeException(nameof(currentSchemaVersion));

            int savedVersion = SoulSaveCodec.PeekSchemaVersion(customData);

            // 分支 A：无有效 dd_schema_version（< 1）
            if (savedVersion < 1)
            {
                // bug 01 相邻缺陷（M-A2）：客机角色侧被 LegacyCharacterPurgeRules 清理后，
                // 无 dd_schema_version 但仍有 dd_legacy_purged / dd_food_quickbar / 食物键。这不是 v0.81.1 旧存档：
                // 不得 RemoveAllDouluoKeys（会删掉 D17 要保留的 dd_food_quickbar）、不得写回默认 S1 键、不得报 LegacyReset。
                if (LegacyCharacterPurgeRules.IsPurged(customData))
                {
                    return new SchemaLoadResult
                    {
                        Status = SchemaLoadStatus.NewCharacterInitialized,
                        SavedVersion = savedVersion,
                        CurrentVersion = currentSchemaVersion,
                        IsReadOnly = false,
                        WasLegacyReset = false,
                        Data = CreateInitialSave(currentSchemaVersion, defaultSpirit)
                    };
                }
                bool hasOldDdKeys = SoulSaveCodec.HasAnyDouluoKey(customData);
                if (hasOldDdKeys)
                {
                    RemoveAllDouluoKeys(customData);
                    var resetData = CreateInitialSave(currentSchemaVersion, defaultSpirit);
                    SoulSaveCodec.Encode(resetData, customData, false);
                    string warn = "检测到无版本号的旧测试存档（v0.81.1），已清理全部旧 dd_* 键并重置为 v1.0 未觉醒初始状态。";
                    LogWarning(warningSink, warn);
                    return new SchemaLoadResult
                    {
                        Status = SchemaLoadStatus.LegacyReset,
                        SavedVersion = savedVersion,
                        CurrentVersion = currentSchemaVersion,
                        IsReadOnly = false,
                        WasLegacyReset = true,
                        WarningMessage = warn,
                        Data = resetData
                    };
                }

                var initData = CreateInitialSave(currentSchemaVersion, defaultSpirit);
                SoulSaveCodec.Encode(initData, customData, false);
                return new SchemaLoadResult
                {
                    Status = SchemaLoadStatus.NewCharacterInitialized,
                    SavedVersion = 0,
                    CurrentVersion = currentSchemaVersion,
                    IsReadOnly = false,
                    WasLegacyReset = false,
                    Data = initData
                };
            }

            // 分支 C：savedVersion > CurrentSchemaVersion -> 保护性只读拒绝覆盖，严禁修改原字典
            if (savedVersion > currentSchemaVersion)
            {
                string warn = string.Format(
                    CultureInfo.InvariantCulture,
                    "存档版本 v{0} 高于当前 Mod 支持的版本 v{1}，已进入只读防覆盖保护模式。",
                    savedVersion,
                    currentSchemaVersion);
                LogWarning(warningSink, warn);
                return new SchemaLoadResult
                {
                    Status = SchemaLoadStatus.FutureVersionReadOnly,
                    SavedVersion = savedVersion,
                    CurrentVersion = currentSchemaVersion,
                    IsReadOnly = true,
                    WasLegacyReset = false,
                    WarningMessage = warn,
                    Data = SoulSaveCodec.Decode(customData, defaultSpirit, persistCooldowns)
                };
            }

            // 分支 B：1 <= savedVersion < CurrentSchemaVersion -> 内存克隆副本步进迁移 + 先校验再提交
            if (savedVersion < currentSchemaVersion)
            {
                var working = new Dictionary<string, string>(customData, StringComparer.Ordinal);
                for (int v = savedVersion; v < currentSchemaVersion; v++)
                {
                    Func<IDictionary<string, string>, bool> step = null;
                    if (migrations == null || !migrations.TryGetValue(v, out step) || step == null)
                    {
                        string missingMsg = string.Format(
                            CultureInfo.InvariantCulture,
                            "缺少存档迁移步骤 v{0} -> v{1}，已回滚并进入只读保护模式。",
                            v,
                            v + 1);
                        LogWarning(warningSink, missingMsg);
                        return FailMigration(customData, savedVersion, currentSchemaVersion, defaultSpirit, persistCooldowns, missingMsg);
                    }

                    bool stepOk = false;
                    try
                    {
                        stepOk = step(working);
                    }
                    catch (Exception ex)
                    {
                        string exMsg = string.Format(
                            CultureInfo.InvariantCulture,
                            "存档迁移步骤 v{0} -> v{1} 抛出异常：{2}，已回滚并进入只读保护模式。",
                            v,
                            v + 1,
                            ex.Message);
                        LogWarning(warningSink, exMsg);
                        return FailMigration(customData, savedVersion, currentSchemaVersion, defaultSpirit, persistCooldowns, exMsg);
                    }

                    if (!stepOk)
                    {
                        string failMsg = string.Format(
                            CultureInfo.InvariantCulture,
                            "存档迁移步骤 v{0} -> v{1} 返回失败，已回滚并进入只读保护模式。",
                            v,
                            v + 1);
                        LogWarning(warningSink, failMsg);
                        return FailMigration(customData, savedVersion, currentSchemaVersion, defaultSpirit, persistCooldowns, failMsg);
                    }

                    working[SoulSaveCodec.KeySchemaVersion] = (v + 1).ToString(CultureInfo.InvariantCulture);
                }

                // 提取迁移通知（如 v2→v3 满 9/9 退还技能提示），随即从 working 移除，不写入存档。
                string migrationNotice = null;
                string noticeRaw;
                if (working.TryGetValue(SoulSaveCodec.KeyMigrationNotice, out noticeRaw) && !string.IsNullOrEmpty(noticeRaw))
                    migrationNotice = noticeRaw;
                working.Remove(SoulSaveCodec.KeyMigrationNotice);

                SoulSaveCodec.RemoveLegacyKeys(working);

                bool valid = SoulSaveCodec.PeekSchemaVersion(working) == currentSchemaVersion;
                if (valid && validator != null)
                {
                    try
                    {
                        valid = validator(working);
                    }
                    catch (Exception ex)
                    {
                        valid = false;
                        LogWarning(warningSink, "迁移后存档校验抛出异常：" + ex.Message);
                    }
                }

                if (!valid)
                {
                    string valMsg = "存档迁移校验失败，已回滚原字典并进入只读保护模式。";
                    LogWarning(warningSink, valMsg);
                    return FailMigration(customData, savedVersion, currentSchemaVersion, defaultSpirit, persistCooldowns, valMsg);
                }

                SoulSaveData migratedData = SoulSaveCodec.Decode(working, defaultSpirit, persistCooldowns);
                CommitDictionary(working, customData);

                return new SchemaLoadResult
                {
                    Status = SchemaLoadStatus.Migrated,
                    SavedVersion = savedVersion,
                    CurrentVersion = currentSchemaVersion,
                    MigratedFromVersion = savedVersion,
                    IsReadOnly = false,
                    WasLegacyReset = false,
                    MigrationNotice = migrationNotice,
                    Data = migratedData
                };
            }

            // 正常当前版本
            SoulSaveCodec.RemoveLegacyKeys(customData);
            return new SchemaLoadResult
            {
                Status = SchemaLoadStatus.Current,
                SavedVersion = savedVersion,
                CurrentVersion = currentSchemaVersion,
                IsReadOnly = false,
                WasLegacyReset = false,
                Data = SoulSaveCodec.Decode(customData, defaultSpirit, persistCooldowns)
            };
        }

        private static SchemaLoadResult FailMigration(
            IDictionary<string, string> originalData,
            int savedVersion,
            int currentSchemaVersion,
            float defaultSpirit,
            bool persistCooldowns,
            string message)
        {
            return new SchemaLoadResult
            {
                Status = SchemaLoadStatus.MigrationFailed,
                SavedVersion = savedVersion,
                CurrentVersion = currentSchemaVersion,
                IsReadOnly = true,
                WasLegacyReset = false,
                WarningMessage = message,
                Data = SoulSaveCodec.Decode(originalData, defaultSpirit, persistCooldowns)
            };
        }

        private static SoulSaveData CreateInitialSave(int schemaVersion, float defaultSpirit)
        {
            return new SoulSaveData
            {
                SchemaVersion = schemaVersion,
                Level = 1,
                Exp = 0f,
                Spirit = defaultSpirit,
                SoulId = "",
                SoulCategory = "",
                ModelTier = 0,
                Mastery = 0f,
                RerollCount = 0
            };
        }

        private static void RemoveAllDouluoKeys(IDictionary<string, string> dict)
        {
            var keysToRemove = new List<string>();
            foreach (var kv in dict)
            {
                if (kv.Key != null && kv.Key.StartsWith("dd_", StringComparison.Ordinal))
                    keysToRemove.Add(kv.Key);
            }
            for (int i = 0; i < keysToRemove.Count; i++)
            {
                dict.Remove(keysToRemove[i]);
            }
        }

        private static void CommitDictionary(IDictionary<string, string> working, IDictionary<string, string> target)
        {
            var removed = new List<string>();
            foreach (var kv in target)
            {
                if (!working.ContainsKey(kv.Key)) removed.Add(kv.Key);
            }
            for (int i = 0; i < removed.Count; i++)
            {
                target.Remove(removed[i]);
            }
            foreach (var kv in working)
            {
                target[kv.Key] = kv.Value;
            }
        }

        private static void LogWarning(Action<string> sink, string message)
        {
            if (sink != null && !string.IsNullOrEmpty(message))
                sink(message);
        }
    }
}
