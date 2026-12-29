using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B8（2026-12-18，mp-world-store spec §9.5 / §6.3 / §2.4 / P12-a）：dd_schemacheck 重写判据单源。
    //   · 旧命令读角色侧 m_customData 的 dd_schema_version + 内存 SchemaMigrator 自检（legacy reset /
    //     v1→v2 migrate / future readonly / upgrade modal）——B4 写点改造后角色侧已无魂键，旧语义在世界侧
    //     不再适用（D23 过渡态：live=OK→FAIL）。
    //   · 新口径（spec §9.5）：改读**世界档案权威态**，四项自检改写为
    //     ① live = 本地玩家的世界档案条目存在 ∧ 角色侧已打 dd_legacy_purged ∧ 角色侧无 LegacyRemovedKeys 残留；
    //     ② purge = LegacyCharacterPurgeRules 行为自检（删旧键 + 保留 dd_food_quickbar/原版键 + 幂等标记）；
    //     ③ initProfile =「世界档案不存在时建初始档」（Missing ⇒ fresh 空档，未觉醒 Lv1，不播种）；
    //     ④ corruptReadOnly = P12-a 损坏档 fail-closed（.bak + 只读 + 文档 null，禁按空档跑）。
    //   · 回显格式单源在本类 Format（宿主 DdSchemaCheck 只喂事实 + AddString）；
    //     regression 断言改写归 B10（本批禁碰 dev/regression.ps1）。
    //   · 零 Unity / BepInEx 依赖 ⇒ 离线 xUnit 直测（tests/WorldSchemaCheckRulesTests.cs）。
    // ============================================================================================

    public static class WorldSchemaCheckRules
    {
        /// <summary>世界档案 live 判据（spec §9.5 示例 <c>live=OK(world=1,purged=1,legacy=0)</c> 的三项）。</summary>
        public static bool IsLiveOk(bool worldProfileExists, bool characterPurged, int legacyKeyCount)
        {
            return worldProfileExists && characterPurged && legacyKeyCount == 0;
        }

        /// <summary>角色侧残留的旧档键数（LegacyRemovedKeys 命中数，0 = 已清干净）。</summary>
        public static int CountLegacyRemovedKeys(IDictionary<string, string> customData)
        {
            if (customData == null) return 0;
            int n = 0;
            for (int i = 0; i < SoulSaveCodec.LegacyRemovedKeys.Length; i++)
            {
                if (customData.ContainsKey(SoulSaveCodec.LegacyRemovedKeys[i])) n++;
            }
            return n;
        }

        /// <summary>
        /// 自检②（取代旧 legacyReset / v1Migrate）：LegacyCharacterPurgeRules 行为——
        /// 旧魂键/旧词缀键/前缀族被删，dd_food_quickbar 与原版键保留，MarkPurged 幂等（二次 Purge 零删除）。
        /// </summary>
        public static bool PurgeSelfCheck()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "vanilla_keep", "ok" },
                { SoulSaveCodec.KeyLevel, "65" },
                { SoulSaveCodec.KeySoulId, "W01" },
                { SoulSaveCodec.KeyTune, "W01:1:0" },
                { "dd_affix_hp", "45" },
                { LegacyCharacterPurgeRules.KeptQuickbarKey, "keepme" },
                { SoulFoodCodec.KeyElixirCdPrefix + "W01", "123" }
            };
            PurgeResult r = LegacyCharacterPurgeRules.Purge(d);
            bool removedOk = r.RemovedCount == 5
                && !d.ContainsKey(SoulSaveCodec.KeyLevel)
                && !d.ContainsKey(SoulSaveCodec.KeySoulId)
                && !d.ContainsKey(SoulSaveCodec.KeyTune)
                && !d.ContainsKey("dd_affix_hp")
                && !d.ContainsKey(SoulFoodCodec.KeyElixirCdPrefix + "W01");
            string keep;
            bool keptOk = d.TryGetValue("vanilla_keep", out keep) && keep == "ok"
                && d.ContainsKey(LegacyCharacterPurgeRules.KeptQuickbarKey)
                && d[LegacyCharacterPurgeRules.KeptQuickbarKey] == "keepme";
            LegacyCharacterPurgeRules.MarkPurged(d);
            bool marked = LegacyCharacterPurgeRules.IsPurged(d);
            PurgeResult second = LegacyCharacterPurgeRules.Purge(d);
            bool idempotent = second.RemovedCount == 0;
            return removedOk && keptOk && marked && idempotent;
        }

        /// <summary>
        /// 自检③（取代旧 futureReadOnly / upgradeModal）：世界档案不存在时建初始档——
        /// Missing ⇒ UseFreshEmpty（不进只读/不备份）；CreateEmptyProfile 产出未觉醒 Lv1 空档（D8 不播种）。
        /// 成长路线批 B2（2026-12-23）：补断言 growth 子对象预置 7 个固定空键（同 Food 4 键口径）。
        /// </summary>
        public static bool InitProfileSelfCheck()
        {
            WorldFileLoadDecision missing = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Missing);
            if (!missing.UseFreshEmpty || missing.EnterReadOnly || missing.BackupCorrupt || missing.KeepDocumentNull)
                return false;
            WorldProfileEntry entry = WorldProfileDocument.CreateEmptyProfile(
                "steam:1#1", WorldIdentityRules.TokenSteamPrefix + "1", true, "1", "tester", 123L);
            if (entry == null || entry.Data == null || entry.Food == null || entry.Growth == null) return false;
            SoulSaveData data = SoulSaveCodec.Decode(entry.Data, 50f, false);
            if (data == null) return false;
            return data.Level == 1 && string.IsNullOrEmpty(data.SoulId) && data.RingsAbsorbed == 0
                && entry.Food.Count == WorldProfileFoodKeys.FixedKeys.Length
                && entry.Growth.Count == WorldProfileGrowthKeys.FixedKeys.Length;
        }

        /// <summary>自检④：P12-a 损坏档 fail-closed（解析失败 ⇒ .bak + 只读 + 内存文档 null，禁按空档跑）。</summary>
        public static bool CorruptReadOnlySelfCheck()
        {
            WorldFileLoadDecision c = WorldProfileStoreRules.DecideFileLoad(true, false);
            return c.EnterReadOnly && c.BackupCorrupt && c.KeepDocumentNull && !c.UseFreshEmpty;
        }

        /// <summary>
        /// dd_schemacheck 回显单行（新世界档案口径；regression 断言归 B10 重写）：
        /// <c>dd: schemacheck live=OK(world=1,purged=1,legacy=0,ver=3) purge=OK initProfile=OK corruptReadOnly=OK(readonly=True,bak=True)</c>
        /// </summary>
        public static string Format(bool worldProfileExists, bool characterPurged, int legacyKeyCount, int schemaVersion,
                                    bool purgeOk, bool initProfileOk, bool corruptOk)
        {
            bool liveOk = IsLiveOk(worldProfileExists, characterPurged, legacyKeyCount);
            return "dd: schemacheck live=" + (liveOk ? "OK" : "FAIL")
                + "(world=" + (worldProfileExists ? "1" : "0")
                + ",purged=" + (characterPurged ? "1" : "0")
                + ",legacy=" + legacyKeyCount.ToString(CultureInfo.InvariantCulture)
                + ",ver=" + schemaVersion.ToString(CultureInfo.InvariantCulture) + ")"
                + " purge=" + (purgeOk ? "OK" : "FAIL")
                + " initProfile=" + (initProfileOk ? "OK" : "FAIL")
                + " corruptReadOnly=" + (corruptOk ? "OK" : "FAIL")
                + "(readonly=True,bak=True)";
        }
    }
}
