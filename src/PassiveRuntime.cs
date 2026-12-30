using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    internal sealed class PassiveRuntimeState
    {
        public string CachedSkillsCsv;
        public string CachedSoulId;
        // 2026-12-30 第二批：骨被动（conditional / event / aura / scope_tag）注入 entries 链路的缓存键——
        // soul.Bones 变化（融合/剥离/读档）必须重建 entries，否则条件/光环触发读到旧集合。
        public string CachedBones;
        public int CachedRegistryVersion = -1;
        public bool HasCachedEntries;
        public bool UsesV2;
        public readonly List<PassiveSkillEntry> Entries = new List<PassiveSkillEntry>();
        public IReadOnlyList<PassiveSkillEntry> InjectedEntries;

        public float LastCombatAt = -999f;
        public bool WasDead;
        public bool LastTrueBodyActive;
        public bool WasHpBelowTriggered;
        public float LastHpBelowShieldAt = -999f;
        // 15b：事件触发 ICD 计时（按触发源独立；icd=0 的行不写表；出世界清空，死亡不清——冷却就是冷却）
        public readonly Dictionary<PassiveTrigger, float> EventIcdLastAt = new Dictionary<PassiveTrigger, float>();
        // 15b：on_dodge 上升沿采样（原版 Player.UpdateDodge 逐帧 Postfix 写，触发帧判 false→true）
        public bool WasDodgeInvincible;
        // 脱战判定限频缓存（尘 2026-12-27 追加单）：被动脱战 tick 0.15s 每拍写入、回魂点每帧只读缓存
        // （IsOutOfCombatCached）。缓存键/TTL/失效规则单源在 Core OutOfCombatCache，宿主不另写判定。
        public readonly OutOfCombatCache OocCache = new OutOfCombatCache();
        public float NextCondTickAt;
        public float NextAuraTickAt;
        public float NextHpRegenAt;
        public float HpRegenAccum;
        // 缺口清账波 3：体力定值直补的累积器与落地节拍（照 HpRegenAccum/NextHpRegenAt 模板）。
        // 两个字段只归 `PassiveRuntime.TickStaminaRegen` 读写；复位只在死亡/重生两处（见 Tick 内注释）。
        public float StaminaRegenAccum;
        public float NextStaminaRegenAt;
        public float NextOocShieldRechargeAt;
        public float LastAppliedStaminaBonus;
        public float LastAppliedMovePct;
        public float LastAppliedAtkSpeedPct;
        // M8 点数池波：武魂成长加值的 reconciler 守卫快照（(等级, 已吸环数, cfg 签名)。
        // 禁复用 LastAppliedStaminaBonus：那条是体力被动通道的，语义与节拍都不同，混用会互相踩。
        public bool HasSoulGrowthSignature;
        public int LastSoulGrowthLevel;
        public int LastSoulGrowthRings;
        // m8-shieldparry（Standards M3）：底座（SoulModels.EffectiveTier 的返回值）也进快照。
        // 单独一个字段而不是复用上面三个：语义不同（底座 = 觉醒定死、塔盾/圆盾决定整套盾规则），
        // 复用会让「等级未变」的判定被底座变化污染，排查时看不出是哪个输入变了。
        public int LastSoulGrowthTier;
        public string LastSoulGrowthSignature = "";
        public IReadOnlyList<PassiveTrueBodyAuraSpec> CachedTrueBodyAuras = System.Array.Empty<PassiveTrueBodyAuraSpec>();
        public HashSet<long> ActiveAuraPeers = new HashSet<long>();
        public HashSet<long> ActiveTrueBodyAuraPeers = new HashSet<long>();
        // M5-06 切片 D：辅助真身团队光环（channel=tb:support）专用账，与 CSV 真身光环 peers 分离。
        // 复用 ActiveTrueBodyAuraPeers 会被 TickTrueBodyAuras 每 0.5s 整集重建，
        // 导致 SupportTool（W15/W16/W17）的团队光环被反复清/重播，故单独跟踪。
        public float NextSupportAuraTickAt;
        public HashSet<long> SupportTrueBodyAuraPeers = new HashSet<long>();
    }

    public readonly struct BackstabRollBonus
    {
        public readonly bool Triggered;
        public readonly float DamagePct;
        public readonly float CritChancePct;
        public readonly float CritDamagePct;
        public readonly float StaggerPct;
        public readonly float KnockbackPct;

        public BackstabRollBonus(bool triggered, float damagePct, float critChancePct, float critDamagePct, float staggerPct, float knockbackPct)
        {
            Triggered = triggered;
            DamagePct = damagePct;
            CritChancePct = critChancePct;
            CritDamagePct = critDamagePct;
            StaggerPct = staggerPct;
            KnockbackPct = knockbackPct;
        }
    }

    /// <summary>
    /// 工单 07 切片 B：宿主层结构化被动调度桥（全维度 StatusLedger 同步、7 触发器与 Harmony 属性消费点）。
    /// 已注册/解析的 <see cref="PassiveSkillRowV2"/> 全量走 <see cref="PassiveEngine"/>；
    /// 旧 <c>PassiveNative</c> 中文关键词猜词已随工单 12 退场，未注册行直接跳过。
    /// </summary>
    public static class PassiveRuntime
    {
        public const string PermSourcePrefix = "passive:perm:";
        public const string HpBelowSourcePrefix = "passive:cond:hp_below:";
        public const string OutOfCombatSourcePrefix = "passive:cond:ooc:";
        public const string TrueBodySourcePrefix = "passive:truebody:";
        public const string AllyAuraSelfPrefix = "passive:aura:self:";
        public const string AllyAuraPeerPrefix = "passive:aura:peer:";
        // M5-06 切片 D：辅助真身自身增益源前缀（独立于 AllyAuraSelfPrefix，避免被 TickAllyAura 的
        // RemoveBySourcePrefix(AllyAuraSelfPrefix) 连带清除）。
        public const string SupportTrueBodySelfPrefix = "passive:tb-support:self:";
        public const string SupportTrueBodyAuraChannel = "tb:support";
        public const string EventBackstabPrefix = "passive:event:backstab:";
        public const string EventOnHitPrefix = "passive:event:on_hit:";
        public const string EventOnHitTakenPrefix = "passive:event:on_hit_taken:";
        // 15b：三种新事件触发器的账本源前缀
        public const string EventOnKillPrefix = "passive:event:on_kill:";
        public const string EventOnBlockPrefix = "passive:event:on_block:";
        public const string EventOnDodgePrefix = "passive:event:on_dodge:";
        public const string PassiveShieldPrefix = "passive:shield:";

        private static readonly Dictionary<string, PassiveSkillRowV2> s_defsBySkillId = new Dictionary<string, PassiveSkillRowV2>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, PassiveSkillRowV2> s_defsByWuhunName = new Dictionary<string, PassiveSkillRowV2>(StringComparer.Ordinal);
        // W2b-6 / B5：link-only 壳的合成行（CSV 行表之外的**叠加层**）。
        // 为何必须单独记账而不能直接塞进 s_defsBySkillId：CSV 懒加载 / RegisterDefinitions 会整表清空重建，
        // 不重放就会把已登记的联动壳行静默抹掉（链路：行表无行 ⇒ 已学被动解析不到 ⇒ 媒介永不挂）。
        private static readonly List<PassiveSkillRowV2> s_customLinkRows = new List<PassiveSkillRowV2>();
        private static readonly HashSet<string> s_customLinkRowIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 被动入池波 · S2：效果型被动的合成行（CSV 行表之外的**第二个叠加层**，与壳行同构）。
        // 为何同样单独记账：CSV 懒加载 / RegisterDefinitions 会整表清空重建，不重放就会把效果型被动行
        // 静默抹掉（链路：行表无行 ⇒ 已学被动解析不到 ⇒ 效果整条消失）。与壳行的区别只有两点：
        //   ① 这些行带 effects/scope_tag（壳行恒空）；② 与 CSV 同 id 时 CSV 优先（不抢占基线 504 行）。
        private static readonly List<PassiveSkillRowV2> s_customDefRows = new List<PassiveSkillRowV2>();
        private static readonly HashSet<string> s_customDefRowIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static int s_registryVersion;
        private static bool s_autoCsvChecked;
        private static bool s_processingReflect;
        internal static bool IsProcessingReflect { get { return s_processingReflect; } }
        internal static bool SuppressStaminaPatch;

        public static bool HasDefinitions
        {
            get
            {
                EnsureOptionalCsvLoaded();
                return s_defsBySkillId.Count > 0;
            }
        }

        // ---------------- V2 定义注册与注入接口（供工单 11 切四表或端内测试直接喂入） ----------------

        public static void RegisterDefinitions(IEnumerable<PassiveSkillRowV2> rows)
        {
            s_defsBySkillId.Clear();
            s_defsByWuhunName.Clear();
            s_autoCsvChecked = true;
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                    s_defsBySkillId[row.SkillId.Trim()] = row;
                    if (!string.IsNullOrEmpty(row.WuhunId) && !string.IsNullOrEmpty(row.NameBase))
                    {
                        s_defsByWuhunName[row.WuhunId.Trim() + "|" + row.NameBase.Trim()] = row;
                    }
                }
            }
            s_registryVersion++;
            ApplyCustomLinkRowsNoBump();   // W2b-6：CSV 整表重建后重放联动壳行（否则懒加载会把它们静默抹掉）
            ApplyCustomDefRowsNoBump();    // S2：效果型被动行同理重放（与壳行同链、同批语义）
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        public static void ClearDefinitions()
        {
            s_defsBySkillId.Clear();
            s_defsByWuhunName.Clear();
            s_autoCsvChecked = true;
            s_registryVersion++;
            ApplyCustomLinkRowsNoBump();   // W2b-6：同上，清表后重放（壳行与 CSV 行同为行表成员）
            ApplyCustomDefRowsNoBump();    // S2：效果型被动行同链重放（清表不等于注销叠加层）
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        /// <summary>
        /// W2b-6 / B5：登记 link-only 被动壳的合成行（全量重建：先摘上一轮，再落本轮，与 PassiveLinkRegistry 同批）。
        /// 壳行与 CSV 行走**同一张行表**（所以已学被动解析、名字回查、槽位回查全部天然生效），
        /// 但另记一份 id 账：CSV 懒加载 / <see cref="RegisterDefinitions"/> 整表清空后由
        /// <see cref="ApplyCustomLinkRowsNoBump"/> 重放，防「先登记壳行、后加载 CSV」把壳行静默抹掉。
        /// 撞名（CSV 已有同 skill_id 的行）⇒ 不抢占：跳过并告警（宁可联动不生效，也不劫持基线被动）。
        /// </summary>
        public static void RegisterCustomLinkRows(IReadOnlyList<PassiveSkillRowV2> rows)
        {
            s_customLinkRows.Clear();
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i] != null) s_customLinkRows.Add(rows[i]);
                }
            }
            RemoveCustomLinkRowsNoBump();
            ApplyCustomLinkRowsNoBump();
            s_registryVersion++;
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        /// <summary>W2b-6：定义库空/读失败/异常回落时清掉联动壳行（原联动旁表 `PassiveLinkRegistry.Clear` 同链；该机制随 R2 删）。</summary>
        public static void ClearCustomLinkRows()
        {
            if (s_customLinkRows.Count == 0 && s_customLinkRowIds.Count == 0) return;
            s_customLinkRows.Clear();
            RemoveCustomLinkRowsNoBump();
            s_registryVersion++;
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        /// <summary>已登记的联动壳行条数（诊断/测试回读用）。</summary>
        public static int CustomLinkRowCount
        {
            get { return s_customLinkRowIds.Count; }
        }

        private static void ApplyCustomLinkRowsNoBump()
        {
            for (int i = 0; i < s_customLinkRows.Count; i++)
            {
                PassiveSkillRowV2 row = s_customLinkRows[i];
                if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                string id = row.SkillId.Trim();
                if (s_defsBySkillId.ContainsKey(id))
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[PassiveLink] link-only 壳行与已注册被动行同 id，跳过登记（不抢占）：" + id);
                    }
                    continue;
                }
                s_defsBySkillId[id] = row;
                if (!string.IsNullOrEmpty(row.WuhunId) && !string.IsNullOrEmpty(row.NameBase))
                {
                    s_defsByWuhunName[row.WuhunId.Trim() + "|" + row.NameBase.Trim()] = row;
                }
                s_customLinkRowIds.Add(id);
            }
        }

        private static void RemoveCustomLinkRowsNoBump()
        {
            if (s_customLinkRowIds.Count == 0) return;
            foreach (string id in new List<string>(s_customLinkRowIds)) s_defsBySkillId.Remove(id);
            var stale = new List<string>();
            foreach (var kv in s_defsByWuhunName)
            {
                if (kv.Value != null && s_customLinkRowIds.Contains((kv.Value.SkillId ?? "").Trim())) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++) s_defsByWuhunName.Remove(stale[i]);
            s_customLinkRowIds.Clear();
        }

        /// <summary>
        /// 被动入池波 · S2：登记效果型被动的合成行（全量重建：先摘上一轮，再落本轮，与 <see cref="SkillCustomGrantRegistry.Build"/> 同批）。
        /// 与壳行同一张行表（所以已学被动解析、名字回查、槽位回查全部天然生效），但另记一份 id 账：
        /// CSV 懒加载 / <see cref="RegisterDefinitions"/> 整表清空后由 <see cref="ApplyCustomDefRowsNoBump"/> 重放。
        /// 同 id（CSV 已有该行）⇒ **CSV 优先**：跳过 + 告警（宁可自定义被动不生效，也不劫持基线 504 行）。
        /// </summary>
        public static void RegisterCustomDefRows(IReadOnlyList<PassiveSkillRowV2> rows)
        {
            s_customDefRows.Clear();
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i] != null) s_customDefRows.Add(rows[i]);
                }
            }
            RemoveCustomDefRowsNoBump();
            ApplyCustomDefRowsNoBump();
            s_registryVersion++;
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        /// <summary>被动入池波 · S2：定义库空/读失败/异常回落时清掉效果型被动行（与 <see cref="SkillCustomGrantRegistry.Build"/> 同链）。</summary>
        public static void ClearCustomDefRows()
        {
            if (s_customDefRows.Count == 0 && s_customDefRowIds.Count == 0) return;
            s_customDefRows.Clear();
            RemoveCustomDefRowsNoBump();
            s_registryVersion++;
            if (SoulState.Local != null)
            {
                SoulState.Local.RuntimeState.HasCachedEntries = false;
                SoulState.Local.RefreshPassiveBonus();
            }
        }

        /// <summary>已登记的效果型被动行条数（诊断/测试回读用；与 <see cref="CustomLinkRowCount"/> 相区分）。</summary>
        public static int CustomDefRowCount
        {
            get { return s_customDefRowIds.Count; }
        }

        private static void ApplyCustomDefRowsNoBump()
        {
            for (int i = 0; i < s_customDefRows.Count; i++)
            {
                PassiveSkillRowV2 row = s_customDefRows[i];
                if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                string id = row.SkillId.Trim();
                // 双源同 id：CSV 行优先（基线 504 行永不被自定义被动抢），但必须告警——静默覆盖是排查黑洞。
                if (s_defsBySkillId.ContainsKey(id))
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[PassiveDef] 自定义被动行与已注册被动行同 id，跳过登记（CSV 优先，不抢占）：" + id);
                    }
                    continue;
                }
                s_defsBySkillId[id] = row;
                if (!string.IsNullOrEmpty(row.WuhunId) && !string.IsNullOrEmpty(row.NameBase))
                {
                    s_defsByWuhunName[row.WuhunId.Trim() + "|" + row.NameBase.Trim()] = row;
                }
                s_customDefRowIds.Add(id);
            }
        }

        private static void RemoveCustomDefRowsNoBump()
        {
            if (s_customDefRowIds.Count == 0) return;
            foreach (string id in new List<string>(s_customDefRowIds)) s_defsBySkillId.Remove(id);
            var stale = new List<string>();
            foreach (var kv in s_defsByWuhunName)
            {
                if (kv.Value != null && s_customDefRowIds.Contains((kv.Value.SkillId ?? "").Trim())) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++) s_defsByWuhunName.Remove(stale[i]);
            s_customDefRowIds.Clear();
        }

        public static bool TryLoadDefinitionsFromCsv(string csvText, string fileName, out IList<string> errors)
        {
            var errList = new List<string>();
            errors = errList;
            var rows = SkillCsvV2Parser.ParsePassiveCsv(csvText, string.IsNullOrEmpty(fileName) ? "passive_skill_defs.csv" : fileName, errList);
            if (errList.Count > 0 || rows.Count == 0) return false;
            RegisterDefinitions(rows);
            return true;
        }

        public static bool TryGetRow(string skillId, out PassiveSkillRowV2 row)
        {
            EnsureOptionalCsvLoaded();
            row = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            string trimmed = skillId.Trim();
            if (s_defsBySkillId.TryGetValue(trimmed, out row)) return true;
            string normalized = SkillIdFormat.Normalize(trimmed);
            if (normalized.Length > 0 && !string.Equals(normalized, trimmed, StringComparison.Ordinal)
                && s_defsBySkillId.TryGetValue(normalized, out row))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// 当前被动定义表全部行快照（内置 CSV 行 + 已注册的自定义行）。给骨被动池枚举用
        /// （<see cref="BonePassiveRules.EligiblePool"/> 会自己筛 + 按 SkillId 排序）。
        /// 返回副本：调用方遍历期间表被改（热改库）不会抛。
        /// </summary>
        public static IReadOnlyList<PassiveSkillRowV2> AllPassiveRows()
        {
            EnsureOptionalCsvLoaded();
            return new List<PassiveSkillRowV2>(s_defsBySkillId.Values);
        }

        public static bool TryGetRow(LearnedSkill skill, out PassiveSkillRowV2 row)
        {
            EnsureOptionalCsvLoaded();
            row = ResolveRowForSkill(skill);
            return row != null;
        }

        public static void SetEntriesOverride(SoulState soul, IReadOnlyList<PassiveSkillEntry> entries)
        {
            if (soul == null) return;
            soul.RuntimeState.InjectedEntries = entries;
            soul.RuntimeState.HasCachedEntries = false;
            Refresh(soul);
        }

        public static void ClearEntriesOverride(SoulState soul)
        {
            if (soul == null) return;
            soul.RuntimeState.InjectedEntries = null;
            soul.RuntimeState.HasCachedEntries = false;
            Refresh(soul);
        }

        private static void EnsureOptionalCsvLoaded()
        {
            if (s_autoCsvChecked) return;
            s_autoCsvChecked = true;
            try
            {
                string path = DataPaths.DataFile("passive_skill_defs.csv");
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                string decodeErr;
                if (!SkillCsvV2Parser.TryDecodeUtf8(bytes, "passive_skill_defs.csv", out text, out decodeErr))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] " + decodeErr);
                    return;
                }
                IList<string> errors;
                if (!TryLoadDefinitionsFromCsv(text, "passive_skill_defs.csv", out errors))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] passive_skill_defs.csv parse failed: " + (errors.Count > 0 ? errors[0] : "empty"));
                    return;
                }
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[PassiveRuntime] loaded V2 passive defs: " + s_defsBySkillId.Count);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] auto load V2 csv failed: " + e.Message);
            }
        }

        // ---------------- 条目解析与缓存 ----------------

        public static IReadOnlyList<PassiveSkillEntry> GetEntries(SoulState soul)
        {
            bool unused;
            return GetEntries(soul, out unused);
        }

        public static IReadOnlyList<PassiveSkillEntry> GetEntries(SoulState soul, out bool usesV2)
        {
            usesV2 = false;
            if (soul == null) return Array.Empty<PassiveSkillEntry>();
            EnsureOptionalCsvLoaded();

            var st = soul.RuntimeState;
            string skillsCsv = soul.LearnedSkills ?? "";
            string soulId = soul.SoulId ?? "";
            string bonesCsv = soul.Bones ?? "";
            if (st.HasCachedEntries
                && st.CachedRegistryVersion == s_registryVersion
                && string.Equals(st.CachedSkillsCsv, skillsCsv, StringComparison.Ordinal)
                && string.Equals(st.CachedSoulId, soulId, StringComparison.Ordinal)
                && string.Equals(st.CachedBones, bonesCsv, StringComparison.Ordinal))
            {
                usesV2 = st.UsesV2;
                return st.Entries;
            }

            st.Entries.Clear();
            st.CachedSkillsCsv = skillsCsv;
            st.CachedSoulId = soulId;
            st.CachedBones = bonesCsv;
            st.CachedRegistryVersion = s_registryVersion;
            st.HasCachedEntries = true;

            if (st.InjectedEntries != null)
            {
                for (int i = 0; i < st.InjectedEntries.Count; i++)
                {
                    if (st.InjectedEntries[i] != null && st.InjectedEntries[i].Row != null)
                    {
                        st.Entries.Add(st.InjectedEntries[i]);
                    }
                }
                // 骨被动（非常驻通道）追加：与已学/注入被动同一 entries 链路
                BonePassiveRuntime.AppendEntries(soul, st.Entries);
                st.UsesV2 = true;
                usesV2 = true;
                return st.Entries;
            }

            if (s_defsBySkillId.Count == 0)
            {
                st.UsesV2 = false;
                usesV2 = false;
                return st.Entries;
            }

            var learned = SkillSystem.ParseLearned(skillsCsv);
            int passiveCount = 0;
            int matchedCount = 0;
            for (int i = 0; i < learned.Count; i++)
            {
                var s = learned[i];
                if (s == null || s.Type != "passive") continue;
                passiveCount++;
                PassiveSkillRowV2 row = ResolveRowForSkill(s);
                if (row == null) continue;
                matchedCount++;
                int year = SkillSystem.EffectiveRingYear(soul, s);
                if (year <= 0) year = 10;
                int affixes = s.AffixCount <= 0 ? 1 : s.AffixCount;
                st.Entries.Add(new PassiveSkillEntry(row, year, affixes));
            }

            // 已学被动全部命中 V2 行（或尚未学任何被动）时启用 V2 聚合；未注册行直接跳过（旧 PassiveNative 猜词已随工单 12 退场）
            st.UsesV2 = matchedCount > 0 || passiveCount == 0;
            // 2026-12-30 第二批：骨被动（conditional / event / aura / scope_tag）注入 entries 链路——
            // 常驻行不进这里（只写 bone:passive: 账本一次，防双算）。
            BonePassiveRuntime.AppendEntries(soul, st.Entries);
            usesV2 = st.UsesV2;
            return st.Entries;
        }

        private static PassiveSkillRowV2 ResolveRowForSkill(LearnedSkill skill)
        {
            if (skill == null) return null;
            PassiveSkillRowV2 row;
            if (!string.IsNullOrEmpty(skill.SkillId))
            {
                string trimmed = skill.SkillId.Trim();
                if (s_defsBySkillId.TryGetValue(trimmed, out row)) return row;
                string normalized = SkillIdFormat.Normalize(trimmed);
                if (normalized.Length > 0 && s_defsBySkillId.TryGetValue(normalized, out row)) return row;
            }
            if (!string.IsNullOrEmpty(skill.WuhunId) && !string.IsNullOrEmpty(skill.Name))
            {
                string key = skill.WuhunId.Trim() + "|" + skill.Name.Trim();
                if (s_defsByWuhunName.TryGetValue(key, out row)) return row;
            }
            string bySlot = SkillIdFormat.BuildPassive(skill.WuhunId, skill.Slot);
            if (bySlot.Length > 0 && s_defsBySkillId.TryGetValue(bySlot, out row)) return row;
            if (SkillSystem.Catalog != null && SkillSystem.Catalog.WuhunCount > 0)
            {
                var resolved = SkillSystem.Catalog.Resolve(skill.ToRecord());
                if (resolved != null && !resolved.IsFallback && !string.IsNullOrEmpty(resolved.SkillId))
                {
                    string norm = SkillIdFormat.Normalize(resolved.SkillId);
                    if (norm.Length > 0 && s_defsBySkillId.TryGetValue(norm, out row)) return row;
                }
            }
            return null;
        }

        public static PassiveContext BuildContext(Player player, SoulState soul, bool isTrueBodyActive = false)
        {
            float valueScale = DouluoPlugin.CfgPassiveValueScale != null
                ? DouluoPlugin.CfgPassiveValueScale.Value
                : PassiveEngineRules.DefaultValueScale;
            float typeDim = DouluoPlugin.CfgPassiveTypeDiminish != null
                ? DouluoPlugin.CfgPassiveTypeDiminish.Value
                : PassiveEngineRules.DefaultTypeDiminish;
            float affixDim = DouluoPlugin.CfgPassiveDiminish != null
                ? DouluoPlugin.CfgPassiveDiminish.Value
                : PassiveEngineRules.DefaultAffixDiminish;
            float baseCap = DouluoPlugin.CfgResCap != null ? DouluoPlugin.CfgResCap.Value : PassiveEngineRules.DefaultResistCapPct;
            string soulId = soul != null ? (soul.SoulId ?? "") : "";
            float resCap = BalanceClampRules.ResistCapPct(ArchetypeRules.ResistCapPct(soulId, baseCap));

            float hpRatio = 1f;
            if (player != null)
            {
                float maxHp = Mathf.Max(1f, player.GetMaxHealth());
                hpRatio = Mathf.Clamp01(player.GetHealth() / maxHp);
            }

            return new PassiveContext
            {
                SoulId = soulId,
                HpRatio = hpRatio,
                IsOutOfCombat = false,
                IsTrueBodyActive = isTrueBodyActive,
                HasFriendlyAlliesInAura = false,
                ResistCapPct = resCap,
                ValueScale = Mathf.Max(0f, valueScale),
                TypeDiminish = Mathf.Clamp01(typeDim),
                AffixDiminish = Mathf.Clamp01(affixDim),
                PlayerLevel = soul != null ? soul.Level : 1
            };
        }

        // ---------------- Refresh：双通共存桥 ----------------

        public static void Refresh(SoulState soul)
        {
            if (soul == null) return;
            soul.RuntimeState.HasCachedEntries = false;

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            Player localPlayer = Player.m_localPlayer;
            Player matchingPlayer = null;
            if (localPlayer != null && (ReferenceEquals(soul.BoundPlayer, localPlayer) || ReferenceEquals(SoulState.Local, soul)))
            {
                matchingPlayer = localPlayer;
            }

            if (usesV2)
            {
                soul.PassiveV2Active = true;
                var ctx = BuildContext(matchingPlayer, soul, isTrueBodyActive: false);
                var agg = PassiveEngine.Compute(entries, ctx);
                soul.PassiveAggregate = agg;

                // 先写入非护盾常驻槽位（含 hp_max_pct/hp_max_flat），使 CurrentCaps.ShieldMaxCap 反映完整最大生命后再写常驻护盾
                PassiveLedgerBridge.SyncAggregate(
                    soul.Ledger,
                    PermSourcePrefix,
                    agg,
                    float.PositiveInfinity,
                    Time.time,
                    "被动",
                    soul.SoulName,
                    includeShield: false);

                float shieldCap = DdBuffs.CurrentCaps(matchingPlayer, soul).ShieldMaxCap;
                PassiveLedgerBridge.SyncShieldSlot(
                    soul.Ledger,
                    PermSourcePrefix,
                    agg,
                    float.PositiveInfinity,
                    Time.time,
                    "被动",
                    soul.SoulName,
                    shieldCap);

                if (Time.time < soul.TrueBodyUntil)
                {
                    SyncTrueBody(matchingPlayer, soul, entries, ctx);
                }
                else
                {
                    soul.Ledger.RemoveBySourcePrefix(TrueBodySourcePrefix);
                }
            }
            else
            {
                soul.PassiveV2Active = false;
                soul.PassiveAggregate = PassiveAggregateResult.Empty;
                soul.Ledger.RemoveBySourcePrefix("passive:");
            }

            // 魂骨派生被动（2026-12-30 拍板）：随被动整体重算一起刷新（死亡重生 / 退世界重进 / 换魂后
            // 账本被清空的场景靠这里补回；先清后写幂等，与 RefreshBoneBonus 的调用重复无害）。
            BonePassiveRuntime.Sync(soul);

            if (matchingPlayer != null)
            {
                SyncDynamicPlayerAdapters(matchingPlayer, soul);
            }
        }

        // 被动单源化（记债①）：原 ClearAllPassiveFields / PopulateSoulFieldsFromAggregate 已删除。
        // 被动数值唯一权威源 = 账本 passive:perm:* 条目；Refresh 内 legacy 分支的 RemoveBySourcePrefix("passive:")
        // 即等价于旧「清零镜像」，读取点（DdBuffs.GetPassive / DdBuffs.Get）自然归 0。

        // ---------------- 每帧 / 定频状态同步（挂载到 DouluoPlugin.Update） ----------------

        public static void Tick(Player player, SoulState soul, float dt)
        {
            if (player == null || soul == null) return;
            var st = soul.RuntimeState;

            if (player.IsDead())
            {
                if (!st.WasDead)
                {
                    st.WasDead = true;
                    st.HpRegenAccum = 0f;
                    // 缺口清账波 3：死亡复位（与 HpRegenAccum 同处）——不复位会在重生那一帧把累积器里的
                    // 残余一口气落地，玩家看到的是「刚复活就白送一份体力」。
                    st.StaminaRegenAccum = 0f;
                    st.NextStaminaRegenAt = 0f;
                    soul.Ledger.RemoveBySourcePrefix(HpBelowSourcePrefix);
                    soul.Ledger.RemoveBySourcePrefix(OutOfCombatSourcePrefix);
                    soul.Ledger.RemoveBySourcePrefix(TrueBodySourcePrefix);
                    // 工单 07：死亡不经过 RemoveSoulboundGear，必须在此补撤 form:weapon: 开武魂增益
                    soul.Ledger.RemoveBySourcePrefix(ArchetypeRules.WeaponSourcePrefix);
                    soul.Ledger.RemoveBySourcePrefix(AllyAuraSelfPrefix);
                    soul.Ledger.RemoveBySourcePrefix(SupportTrueBodySelfPrefix);
                    BroadcastClearToTrackedPeers(player, st.ActiveAuraPeers, "ally");
                    BroadcastClearToTrackedPeers(player, st.ActiveTrueBodyAuraPeers, "tb");
                    BroadcastClearToTrackedPeers(player, st.SupportTrueBodyAuraPeers, "tb");
                    st.LastTrueBodyActive = false;
                    // 15b：死亡时复位翻滚上升沿采样，防止复活后首次翻滚的上升沿被吞
                    st.WasDodgeInvincible = false;
                    // 15b：死亡时清空事件触发 ICD 计时（与出世界清空 ResetOnExitWorld 同口径），
                    // 复活后首次触发不被旧冷却滞留。
                    st.EventIcdLastAt.Clear();
                }
                return;
            }

            if (st.WasDead)
            {
                st.WasDead = false;
                st.LastCombatAt = -999f;
                st.WasHpBelowTriggered = false;
                st.LastHpBelowShieldAt = -999f;
                st.NextCondTickAt = 0f;
                st.NextAuraTickAt = 0f;
                st.NextHpRegenAt = 0f;
                // 重生复位：战况缓存一并清（死亡期间不刷新，防复活后沿用旧的脱战值）
                if (st.OocCache != null) st.OocCache.Invalidate();
                // 缺口清账波 3：重生重绑复位（与 NextHpRegenAt 同处）——账本条目随死亡已清空，
                // 但累积器/节拍是运行时字段，必须一并归零才能保证「重生后第一拍重新计时」。
                st.StaminaRegenAccum = 0f;
                st.NextStaminaRegenAt = 0f;
                st.NextOocShieldRechargeAt = 0f;
                Refresh(soul);
            }

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (usesV2 != soul.PassiveV2Active)
            {
                Refresh(soul);
                entries = GetEntries(soul, out usesV2);
            }

            float now = Time.time;

            // 1. 生命回复速度（来自常驻、脱战、真身、队友光环等所有 HpRegen 来源）
            TickHpRegen(player, soul, st, dt, now);

            // 1b. 缺口清账波 3：体力定值直补（照 TickHpRegen 模板；不碰原版 m_staminaRegenTimer）
            TickStaminaRegen(player, soul, st, dt, now);

            // 2. 真身状态变化立即响应，避免延迟
            bool tbActive = now < soul.TrueBodyUntil;
            if (st.LastTrueBodyActive && !tbActive)
            {
                OnTrueBodyEnded(soul);
            }
            else if (!st.LastTrueBodyActive && tbActive)
            {
                st.LastTrueBodyActive = true;
                st.NextCondTickAt = 0f;
            }

            // 2.5 辅助真身团队光环（M5-06 切片 D）：纯代码注入，独立于 CSV 被动行（W22 无 true_body_link 也能开）。
            if (tbActive)
            {
                TickSupportTrueBodyAura(player, soul, st, now);
            }

            // 3. 定频条件与光环推进
            if (usesV2 && entries.Count > 0)
            {
                var ctx = BuildContext(player, soul, tbActive);

                if (now >= st.NextCondTickAt)
                {
                    st.NextCondTickAt = now + 0.15f;
                    TickHpBelow(player, soul, st, entries, ctx, now);
                    TickOutOfCombat(player, soul, st, entries, ctx, now);
                    if (tbActive)
                    {
                        SyncTrueBody(player, soul, entries, ctx);
                    }
                }

                if (tbActive)
                {
                    TickTrueBodyAuras(player, soul, st, entries, ctx, now);
                }

                if (now >= st.NextAuraTickAt)
                {
                    // M8-11 光环补参：脉冲周期由被动行的 condition.duration 声明（缺省 0.5s = 旧行为）
                    st.NextAuraTickAt = now + ResolveAuraPulsePeriod(entries);
                    TickAllyAura(player, soul, st, entries, ctx, now);
                }
            }

            SyncDynamicPlayerAdapters(player, soul);
        }

        // M5-06 切片 D：辅助真身团队光环。truebody 且 Classify∈{SupportTool,SupportFood} 时：
        // 自身账本写一份（同样吃增益），并按 1.5s 周期向半径内友军广播（channel=tb:support）。
        // channel 带 tb: 前缀 → 接收端走 isTb 显示分支（“XX·真身”），且与既有 ally 通道隔离。
        private static void TickSupportTrueBodyAura(Player player, SoulState soul, PassiveRuntimeState st, float now)
        {
            if (player == null || soul == null || st == null) return;
            var aura = TrueBodyRules.SupportAuraFor(soul.SoulId, soul.SoulCategory);
            if (!aura.HasValue)
            {
                // 非辅助真身：清残留（自身账本 + 已追踪友军，channel=tb:support 精确删）
                if (st.SupportTrueBodyAuraPeers.Count > 0)
                {
                    BroadcastClearToTrackedPeers(player, st.SupportTrueBodyAuraPeers, SupportTrueBodyAuraChannel);
                }
                soul.Ledger.RemoveBySourcePrefix(SupportTrueBodySelfPrefix);
                return;
            }

            if (now < st.NextSupportAuraTickAt) return;
            st.NextSupportAuraTickAt = now + 1.5f;

            var spec = aura.Value;
            var agg = PassiveAggregateResult.ForTrueBodyAura(spec.HpRegen, spec.SpiritRegen, spec.ResAllPct, spec.StaminaRegen);

            // 自身也吃增益（1.8s 刷新，与广播周期 1.5s 错开防到期闪烁）
            PassiveLedgerBridge.SyncAggregate(
                soul.Ledger,
                SupportTrueBodySelfPrefix,
                agg,
                1.8f,
                now,
                "真身光环",
                "武魂真身·团队增益",
                includeShield: false);

            var newPeers = new HashSet<long>();
            BroadcastAuraToFriendlyPeers(player, agg, spec.Radius, 1.8f, newPeers, SupportTrueBodyAuraChannel);
            foreach (long oldPeer in st.SupportTrueBodyAuraPeers)
            {
                if (!newPeers.Contains(oldPeer))
                {
                    CoopSyncManager.SendPassiveAura(oldPeer, PassiveAuraCodec.Encode(null, player.GetPlayerName(), 0f, clear: true, channel: SupportTrueBodyAuraChannel));
                }
            }
            st.SupportTrueBodyAuraPeers = newPeers;
        }

        private static void TickHpRegen(Player player, SoulState soul, PassiveRuntimeState st, float dt, float now)
        {
            float hpRegen = DdBuffs.Get(soul, StatusStat.HpRegen);
            if (hpRegen <= 0f || player.GetHealth() <= 0f || player.GetHealth() >= player.GetMaxHealth())
            {
                st.HpRegenAccum = 0f;
                return;
            }
            st.HpRegenAccum += hpRegen * Mathf.Max(0f, dt);
            if (now >= st.NextHpRegenAt && st.HpRegenAccum > 0f)
            {
                st.NextHpRegenAt = now + 0.25f;
                float maxHp = player.GetMaxHealth();
                float curHp = player.GetHealth();
                if (curHp < maxHp)
                {
                    player.SetHealth(Mathf.Min(maxHp, curHp + st.HpRegenAccum));
                }
                st.HpRegenAccum = 0f;
            }
        }

        // ============================================================================================
        // 缺口清账波 3：体力定值直补（`stamina_regen_flat`，点/秒）
        // ============================================================================================

        /// <summary>
        /// 每秒定值体力直补（照 <see cref="TickHpRegen"/> 模板）。
        ///
        /// <para><b>语义</b>：账本里所有 <see cref="StatusStat.StaminaRegenFlat"/> 来源求和后，每秒给玩家
        /// 直接加这么多点体力（`Player.AddStamina`，原版自行钳体力上限）。与 `StaminaRegen`（原版
        /// `ModifyStaminaRegen` 的**乘率**通道）是两个量纲，**可并存**。</para>
        ///
        /// <para><b>为何不碰 `m_staminaRegenTimer`</b>：那是原版自然回复的推迟计时器，改它会把
        /// 「每秒直补 N 点」变成「自然回复晚一拍开始」，两件事会被绑在一起；直补就该只做加法。</para>
        ///
        /// <para><b>值域</b>：stat ≤ 0 直接早退（负值不补，也不做「扣体力」——本 stat 只正向）；
        /// 满体力早退省功（与 HpRegen 的 `>= GetMaxHealth()` 同构；否则累积器会无意义地长胖）。</para>
        ///
        /// <para><b>零 try/catch（Gate b 双棘轮）</b>：模板本就无 catch，本函数入参已由 <c>Tick</c> 前置卫兵
        /// （player/soul 非空）保证，不得为了「防异常」而新增 catch。</para>
        /// </summary>
        private static void TickStaminaRegen(Player player, SoulState soul, PassiveRuntimeState st, float dt, float now)
        {
            float perSecond = DdBuffs.Get(soul, StatusStat.StaminaRegenFlat);
            if (perSecond <= 0f || player.GetStamina() >= player.GetMaxStamina())
            {
                st.StaminaRegenAccum = 0f;
                return;
            }
            st.StaminaRegenAccum += perSecond * Mathf.Max(0f, dt);
            if (now >= st.NextStaminaRegenAt && st.StaminaRegenAccum > 0f)
            {
                st.NextStaminaRegenAt = now + 0.25f;
                player.AddStamina(st.StaminaRegenAccum);
                st.StaminaRegenAccum = 0f;
            }
        }

        private static void TickHpBelow(Player player, SoulState soul, PassiveRuntimeState st, IReadOnlyList<PassiveSkillEntry> entries, PassiveContext ctx, float now)
        {
            var res = PassiveEngine.EvaluateHpBelow(entries, ctx);
            if (res.Triggered && !res.Effects.IsEmpty)
            {
                PassiveLedgerBridge.SyncAggregate(
                    soul.Ledger,
                    HpBelowSourcePrefix,
                    res.Effects,
                    1.0f,
                    now,
                    "背水",
                    "低血触发",
                    includeShield: false);

                if (res.Effects.ShieldHp > 0f && (!st.WasHpBelowTriggered || now - st.LastHpBelowShieldAt >= 15f))
                {
                    float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 8f;
                    DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "hp_below", "背水护盾", res.Effects.ShieldHp, dur);
                    st.LastHpBelowShieldAt = now;
                }
                st.WasHpBelowTriggered = true;
            }
            else
            {
                if (st.WasHpBelowTriggered)
                {
                    soul.Ledger.RemoveBySourcePrefix(HpBelowSourcePrefix);
                    st.WasHpBelowTriggered = false;
                }
            }
        }

        private static void TickOutOfCombat(Player player, SoulState soul, PassiveRuntimeState st, IReadOnlyList<PassiveSkillEntry> entries, PassiveContext ctx, float now)
        {
            bool isOoc = IsOutOfCombat(player, soul);
            ctx.IsOutOfCombat = isOoc;
            // 本拍结果顺手写入限频缓存（回魂点走 IsOutOfCombatCached 直接复用；TTL 0.2s ≥ ticker 0.15s
            // ⇒ 玩家有被动在跑 ticker 时，回魂点整拍零重算、无全量 BaseAI 遍历）。判定仍是上面这一个 IsOutOfCombat。
            var oocCache = st.OocCache;
            if (oocCache != null)
            {
                oocCache.Store(now, player != null ? player.GetInstanceID() : 0, soul != null ? soul.SoulId : "", soul != null ? soul.RuntimeState.LastCombatAt : 0f, isOoc);
            }

            var res = PassiveEngine.EvaluateOutOfCombat(entries, ctx);
            if (isOoc && res.Triggered && !res.Effects.IsEmpty)
            {
                PassiveLedgerBridge.SyncAggregate(
                    soul.Ledger,
                    OutOfCombatSourcePrefix,
                    res.Effects,
                    1.0f,
                    now,
                    "脱战",
                    "脱战调息",
                    includeShield: false);
            }
            else
            {
                soul.Ledger.RemoveBySourcePrefix(OutOfCombatSourcePrefix);
            }

            if (isOoc && soul.PassiveAggregate != null && soul.PassiveAggregate.ShieldHp > 0f && now >= st.NextOocShieldRechargeAt)
            {
                st.NextOocShieldRechargeAt = now + 5f;
                RechargePermanentShield(player, soul, soul.PassiveAggregate.ShieldHp, now);
            }
        }

        private static void RechargePermanentShield(Player player, SoulState soul, float targetShield, float now)
        {
            if (targetShield <= 0f) return;
            string key = PermSourcePrefix + "shield_hp";
            float current = 0f;
            var entries = soul.Ledger.GetHudEntries(now);
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].SourceKey, key, StringComparison.Ordinal))
                {
                    current = entries[i].Value;
                    break;
                }
            }
            float add = targetShield - current;
            if (add <= 0.5f) return;
            var caps = DdBuffs.CurrentCaps(player, soul);
            soul.Ledger.Apply(new StatusRequest
            {
                SourceKey = key,
                DisplayName = "被动·护盾",
                SourceLabel = soul.SoulName,
                Stat = StatusStat.ShieldHP,
                Value = add,
                Duration = float.PositiveInfinity,
                ShieldMaxCap = caps.ShieldMaxCap
            }, now);
        }

        // 单 C2：脱战判定的**唯一读口**（被动脱战 tick 与精调修改门槛共用同一口径）：
        // 「20 米内无被激怒且以本地玩家为目标的敌对 AI」+「距上一次参战 ≥ DefaultCooldownSeconds」。
        // 为什么抽成公共方法：精调门槛要求复用现有 isOoc 判定，禁另写一份「战斗中」算术。
        private const float HostileAlertRadius = 20f;

        public static bool IsOutOfCombat(Player player, SoulState soul)
        {
            if (soul == null) return false;
            bool hasAlerted = HasAlertedHostileNear(player, HostileAlertRadius);
            return PassiveOutOfCombatRules.IsOutOfCombat(
                Time.time,
                soul.RuntimeState.LastCombatAt,
                PassiveOutOfCombatRules.DefaultCooldownSeconds,
                hasAlerted);
        }

        // 脱战判定的**限频读口**（尘 2026-12-27 追加单：回魂点每帧问战况不该每帧全量扫 BaseAI）。
        // 口径仍是上面同一个 IsOutOfCombat（单源，禁另写第二份）；这里只做「限频 + 复用被动 tick 结果」，
        // 不改判定语义：缓存键含 玩家实例 ID / 魂 id / LastCombatAt（参战时间一变立即失效重算），
        // TTL = Core OutOfCombatCache.DefaultTtlSeconds（0.2s，与被动脱战 ticker 0.15s 同粒度）。
        // 拿不到缓存/脏入参（缓存槽缺失、时间为非有限）安全回退到直接 IsOutOfCombat。
        public static bool IsOutOfCombatCached(Player player, SoulState soul)
        {
            if (soul == null) return false;
            var st = soul.RuntimeState;
            if (st == null || st.OocCache == null) return IsOutOfCombat(player, soul);
            float now = Time.time;
            int playerId = player != null ? player.GetInstanceID() : 0;
            float lastCombatAt = st.LastCombatAt;
            bool isOoc;
            if (st.OocCache.TryGet(now, playerId, soul.SoulId, lastCombatAt, out isOoc)) return isOoc;
            isOoc = IsOutOfCombat(player, soul);
            st.OocCache.Store(now, playerId, soul.SoulId, lastCombatAt, isOoc);
            return isOoc;
        }

        private static bool HasAlertedHostileNear(Player player, float radius)
        {
            if (player == null) return false;
            try
            {
                var ais = BaseAI.GetAllInstances();
                if (ais == null || ais.Count == 0) return false;
                Vector3 pos = player.transform.position;
                float rSq = radius * radius;
                for (int i = 0; i < ais.Count; i++)
                {
                    var ai = ais[i];
                    if (ai == null || !ai.IsAlerted()) continue;
                    var ch = ai.GetComponent<Character>();
                    if (ch == null || ch.IsDead() || ch.IsTamed()) continue;
                    if ((ai.transform.position - pos).sqrMagnitude > rSq) continue;
                    var target = ai.GetTargetCreature();
                    if (target == null || target == player) return true;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] HasAlertedHostileNear failed: " + e.Message);
            }
            return false;
        }

        private static void SyncTrueBody(Player player, SoulState soul, IReadOnlyList<PassiveSkillEntry> entries, PassiveContext ctx)
        {
            if (soul == null || !PassiveEngineRules.SupportsTrueBodyLink(soul.SoulId)) return;
            float remain = soul.TrueBodyUntil - Time.time;
            if (remain <= 0f) return;

            IReadOnlyList<PassiveTrueBodyAuraSpec> auras;
            var delta = PassiveLedgerBridge.ComputeTrueBodyDelta(entries, ctx, out auras);
            soul.RuntimeState.CachedTrueBodyAuras = auras ?? System.Array.Empty<PassiveTrueBodyAuraSpec>();
            if (!delta.IsEmpty)
            {
                PassiveLedgerBridge.SyncAggregate(
                    soul.Ledger,
                    TrueBodySourcePrefix,
                    delta,
                    remain,
                    Time.time,
                    "真身联动",
                    soul.SoulName,
                    includeShield: false);

                if (delta.ShieldHp > 0f && !soul.RuntimeState.LastTrueBodyActive)
                {
                    DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "truebody", "真身护盾", delta.ShieldHp, remain);
                }
            }
            else
            {
                soul.Ledger.RemoveBySourcePrefix(TrueBodySourcePrefix);
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Passive] truebody link applied skills=" + entries.Count
                    + " auras=" + (auras != null ? auras.Count : 0)
                    + " remain=" + remain.ToString("0"));
            }
        }

        private static void TickTrueBodyAuras(Player player, SoulState soul, PassiveRuntimeState st, IReadOnlyList<PassiveSkillEntry> entries, PassiveContext ctx, float now)
        {
            if (!PassiveEngineRules.SupportsTrueBodyLink(soul.SoulId)) return;
            var auras = st.CachedTrueBodyAuras;
            if (auras == null || auras.Count == 0) return;

            bool checkAllyAura = now >= st.NextAuraTickAt;
            HashSet<long> newTbPeers = checkAllyAura ? new HashSet<long>() : null;
            for (int i = 0; i < auras.Count; i++)
            {
                var spec = auras[i];
                if (spec == null) continue;

                // 1) 持续真身光环：按光环周期向半径内友方推送增量增益（独立信道 tb:<skillId>，绝不覆盖 ally_aura）
                if (checkAllyAura && spec.Delta != null && !spec.Delta.IsEmpty)
                {
                    string tbChannel = "tb:" + (string.IsNullOrEmpty(spec.SkillId) ? i.ToString() : spec.SkillId);
                    BroadcastAuraToFriendlyPeers(player, spec.Delta, spec.Radius, 1.5f, newTbPeers, tbChannel);
                }
            }

            if (checkAllyAura)
            {
                foreach (long oldPeer in st.ActiveTrueBodyAuraPeers)
                {
                    if (!newTbPeers.Contains(oldPeer))
                    {
                        CoopSyncManager.SendPassiveAura(oldPeer, PassiveAuraCodec.Encode(null, player.GetPlayerName(), 0f, clear: true, channel: "tb"));
                    }
                }
                st.ActiveTrueBodyAuraPeers = newTbPeers;
            }
        }

        /// <summary>默认脉冲周期（秒）：旧硬编码 0.5s，真源 <see cref="AuraPulseRules.DefaultPulseSeconds"/>。</summary>
        public const float DefaultAuraPulseSeconds = AuraPulseRules.DefaultPulseSeconds;

        /// <summary>脉冲周期下限（秒，真源 <see cref="AuraPulseRules.MinPulseSeconds"/>）：性能护栏。</summary>
        public const float MinAuraPulseSeconds = AuraPulseRules.MinPulseSeconds;

        /// <summary>脉冲周期上限（秒，真源 <see cref="AuraPulseRules.MaxPulseSeconds"/>）：不许慢于条目 TTL 的一半量级。</summary>
        public const float MaxAuraPulseSeconds = AuraPulseRules.MaxPulseSeconds;

        /// <summary>
        /// M8-11 光环补参：脉冲周期（旧硬编码 0.5s）。**a2 纯报废（legacy 退役批·R1a）后 <c>condition.duration</c>
        /// 已退役（引擎零读点）**，光环刷新节拍恒为 <see cref="DefaultAuraPulseSeconds"/> 缺省值；
        /// 形参保留只因为调用方仍按旧签名传 entries（不再取值）。
        /// </summary>
        public static float ResolveAuraPulsePeriod(IReadOnlyList<PassiveSkillEntry> entries)
        {
            // a2 纯报废（legacy 退役批·R1a）：condition.duration 已退役（无引擎读点），光环刷新节拍恒缺省。
            return AuraPulseRules.ResolvePulsePeriod(System.Array.Empty<float>());
        }

        /// <summary>
        /// M8-11/C33：光环作用集合是否把**施法者自身**算进去（<c>condition.include_self</c>，
        /// 缺省 <c>true</c> = 含自身 = 旧行为）。多行时口径「任一行写 0 即排除」，
        /// 取键/多行合并的纯规则单源 <see cref="AuraPulseRules.ResolveIncludeSelf"/>；
        /// 本函数只负责把所有 <see cref="PassiveTrigger.AllyAura"/> 行的原始取值集齐。
        /// </summary>
        public static bool ResolveAuraIncludeSelf(IReadOnlyList<PassiveSkillEntry> entries)
        {
            var declared = new List<float>();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e == null || e.Row == null || e.Row.Trigger != PassiveTrigger.AllyAura) continue;
                    // -1f = 该行未声明（Core 侧把负值当「未声明 = 含自身」，不在这里另写一份缺省判据）
                    declared.Add(e.Row.Condition != null
                        ? e.Row.Condition.GetFloat(AuraPulseRules.IncludeSelfKey, -1f)
                        : -1f);
                }
            }
            return AuraPulseRules.ResolveIncludeSelf(declared);
        }

        /// <summary>
        /// 远端光环是否按「同源不叠加取最强」合并。缺省 <c>false</c> = 旧「先删前缀再覆盖写」行为
        /// （联机基线零变化）；开启需 13 单把叠加模式带进光环包（光环节在 <c>PassiveAuraCodec</c>，
        /// 非本片文件且改线格式会破坏 M5/M7 联机兼容）。
        /// </summary>
        public static bool RemoteAuraTakeStrongest;

        /// <summary>
        /// M8-11：光环作用半径内已追踪友军数（性能预算计数接口，14 单消费；0 = 无光环或无人）。
        /// </summary>
        public static int LastAuraPeerCount { get; private set; }

        private static void TickAllyAura(Player player, SoulState soul, PassiveRuntimeState st, IReadOnlyList<PassiveSkillEntry> entries, PassiveContext ctx, float now)
        {
            float auraRadius = PassiveEngineRules.DefaultAuraRadius;
            bool hasAuraRow = false;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || e.Row == null || e.Row.Trigger != PassiveTrigger.AllyAura) continue;
                hasAuraRow = true;
            }
            if (!hasAuraRow)
            {
                if (st.ActiveAuraPeers.Count > 0)
                {
                    BroadcastClearToTrackedPeers(player, st.ActiveAuraPeers, "ally");
                }
                soul.Ledger.RemoveBySourcePrefix(AllyAuraSelfPrefix);
                return;
            }

            var friendlyPeers = FindFriendlyPeersInRange(player, auraRadius);
            LastAuraPeerCount = friendlyPeers.Count;
            ctx.HasFriendlyAlliesInAura = friendlyPeers.Count > 0;
            // M8-11/C33：含自身开关（缺省 true = 旧行为）；自身包是全行合成一整包，只能整包挂/不挂
            bool includeSelf = ResolveAuraIncludeSelf(entries);
            var res = PassiveEngine.EvaluateAllyAura(entries, ctx);

            if (res.Triggered && !res.Effects.IsEmpty)
            {
                if (includeSelf)
                {
                    PassiveLedgerBridge.SyncAggregate(
                        soul.Ledger,
                        AllyAuraSelfPrefix,
                        res.Effects,
                        1.5f,
                        now,
                        "光环",
                        "队友光环",
                        includeShield: false);
                }
                else
                {
                    // include_self=0：自身不挂账，同时清掉旧包（否则开关改动后旧条目会留到 TTL 到期）
                    soul.Ledger.RemoveBySourcePrefix(AllyAuraSelfPrefix);
                }

                float effectiveRadius = res.Radius > 0f ? res.Radius : PassiveEngineRules.DefaultAuraRadius;
                var newPeers = new HashSet<long>();
                BroadcastAuraToFriendlyPeers(player, res.Effects, effectiveRadius, 1.8f, newPeers, "ally");
                foreach (long oldPeer in st.ActiveAuraPeers)
                {
                    if (!newPeers.Contains(oldPeer))
                    {
                        CoopSyncManager.SendPassiveAura(oldPeer, PassiveAuraCodec.Encode(null, player.GetPlayerName(), 0f, clear: true, channel: "ally"));
                    }
                }
                st.ActiveAuraPeers = newPeers;
            }
            else
            {
                soul.Ledger.RemoveBySourcePrefix(AllyAuraSelfPrefix);
                BroadcastClearToTrackedPeers(player, st.ActiveAuraPeers, "ally");
            }
        }

        private static List<Player> FindFriendlyPeersInRange(Player player, float radius)
        {
            var list = new List<Player>();
            if (player == null) return list;
            try
            {
                var all = Player.GetAllPlayers();
                if (all == null) return list;
                Vector3 pos = player.transform.position;
                bool myPvp = player.IsPVPEnabled();
                for (int i = 0; i < all.Count; i++)
                {
                    var p = all[i];
                    if (p == null || p == player || p.IsDead()) continue;
                    if (!CoopRules.AreFriendly(myPvp, p.IsPVPEnabled())) continue;
                    if (Vector3.Distance(p.transform.position, pos) > radius) continue;
                    list.Add(p);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] FindFriendlyPeers failed: " + e.Message);
            }
            return list;
        }

        private static void BroadcastAuraToFriendlyPeers(Player player, PassiveAggregateResult agg, float radius, float duration, HashSet<long> sentPeers, string channel)
        {
            if (player == null || agg == null || agg.IsEmpty || ZRoutedRpc.instance == null) return;
            var allies = FindFriendlyPeersInRange(player, radius);
            if (allies.Count == 0) return;

            string payload = PassiveAuraCodec.Encode(agg, player.GetPlayerName(), duration, clear: false, channel: channel);
            for (int i = 0; i < allies.Count; i++)
            {
                long peer = CoopSyncManager.PeerIdOf(allies[i]);
                if (peer == 0L) continue;
                CoopSyncManager.SendPassiveAura(peer, payload);
                if (sentPeers != null) sentPeers.Add(peer);
            }
        }

        private static void BroadcastClearToTrackedPeers(Player player, HashSet<long> tracked, string channel)
        {
            if (tracked == null || tracked.Count == 0) return;
            string clearPayload = PassiveAuraCodec.Encode(null, player != null ? player.GetPlayerName() : "", 0f, clear: true, channel: channel);
            foreach (long peer in tracked)
            {
                CoopSyncManager.SendPassiveAura(peer, clearPayload);
            }
            tracked.Clear();
        }

        public static void ApplyRemoteAuraPacket(long senderPeer, string payload)
        {
            var player = Player.m_localPlayer;
            if (player == null || player.IsDead()) return;
            var soul = SoulState.Local ?? SoulState.Ensure(player);
            if (soul == null) return;

            bool clear;
            string casterName;
            float duration;
            List<KeyValuePair<PassiveSlot, float>> stats;
            string channel;
            if (!PassiveAuraCodec.TryDecode(payload, out clear, out casterName, out duration, out stats, out channel)) return;

            string basePeerPrefix = AllyAuraPeerPrefix + senderPeer + ":";
            if (clear)
            {
                string clearPrefix = string.IsNullOrEmpty(channel) ? basePeerPrefix : (basePeerPrefix + channel + ":");
                soul.Ledger.RemoveBySourcePrefix(clearPrefix);
                return;
            }

            string channelKey = string.IsNullOrEmpty(channel) ? "default" : channel;
            string prefix = basePeerPrefix + channelKey + ":";
            float now = Time.time;

            // M8-11 光环补参：缺省（RemoteAuraTakeStrongest=false）保持旧「先删前缀再覆盖写」——
            // 联机基线零变化；显式开启后才走「同源不叠加取最强」（快照旧值逐条取 max）。
            Dictionary<string, float> previous = RemoteAuraTakeStrongest
                ? SnapshotLedgerValuesByPrefix(soul, prefix, now)
                : null;
            soul.Ledger.RemoveBySourcePrefix(prefix);
            if (stats.Count == 0 || duration <= 0f) return;
            bool isTb = channelKey.StartsWith("tb", StringComparison.Ordinal);
            string label = string.IsNullOrEmpty(casterName)
                ? (isTb ? "真身领域" : "队友光环")
                : (casterName + (isTb ? "·真身" : "·光环"));
            string dispPrefix = isTb ? "真身光环·" : "光环·";
            for (int i = 0; i < stats.Count; i++)
            {
                var kv = stats[i];
                StatusStat stat;
                if (!PassiveSlotLedgerMap.TryToStatusStat(kv.Key, out stat)) continue;
                string entryKey = prefix + PassiveSlotKeys.WireName(kv.Key);
                float prior = 0f;
                if (previous != null) previous.TryGetValue(entryKey, out prior);
                float value = AuraPulseRules.MergeRemoteValue(prior, kv.Value, RemoteAuraTakeStrongest);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = entryKey,
                    DisplayName = dispPrefix + PassiveSlotLedgerMap.DisplayNameOf(kv.Key),
                    SourceLabel = label,
                    Stat = stat,
                    Value = value,
                    Duration = duration
                }, now);
            }
        }

        /// <summary>
        /// M8-11：快照账本中前缀匹配的条目数值（源键 → 数值），用于「同源不叠加取最强」重写。
        /// </summary>
        private static Dictionary<string, float> SnapshotLedgerValuesByPrefix(SoulState soul, string prefix, float now)
        {
            var map = new Dictionary<string, float>(StringComparer.Ordinal);
            if (soul == null || string.IsNullOrEmpty(prefix)) return map;
            var entries = soul.Ledger.GetHudEntries(now);
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || string.IsNullOrEmpty(e.SourceKey)) continue;
                if (!e.SourceKey.StartsWith(prefix, StringComparison.Ordinal)) continue;
                map[e.SourceKey] = e.Value;
            }
            return map;
        }

        private static void SyncDynamicPlayerAdapters(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            var st = soul.RuntimeState;

            // F5（2026-12-17）有限性护栏：bonus/delta 非有限按 0，绝不让 NaN 参与 Mathf.Max / Abs 比较（NaN 比较恒 false ⇒ 永不修复）。
            float staminaBonus = FiniteGuardRules.FiniteOrZero(DdBuffs.Get(soul, StatusStat.StaminaMax));
            float lastAppliedStaminaBonus = FiniteGuardRules.FiniteOrZero(st.LastAppliedStaminaBonus);
            if (!FiniteGuardRules.IsFinite(st.LastAppliedStaminaBonus)) st.LastAppliedStaminaBonus = lastAppliedStaminaBonus;
            if (Mathf.Abs(staminaBonus - lastAppliedStaminaBonus) > 0.01f)
            {
                float delta = FiniteGuardRules.FiniteOrZero(staminaBonus - lastAppliedStaminaBonus);
                st.LastAppliedStaminaBonus = staminaBonus;
                SuppressStaminaPatch = true;
                try
                {
                    player.SetMaxStamina(Mathf.Max(25f, player.GetMaxStamina() + delta), false);
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] SyncMaxStamina failed: " + e.Message);
                }
                finally
                {
                    SuppressStaminaPatch = false;
                }
            }

            float movePct = soul.BoneMovePct + soul.Ledger.GetStat(StatusStat.MoveSpeedPct, Time.time);
            if (Mathf.Abs(movePct - st.LastAppliedMovePct) > 0.01f)
            {
                st.LastAppliedMovePct = movePct;
                StatusRuntimeAdapter.SyncMoveSpeed(player, soul);
            }

            float atkPct = soul.Ledger.GetStat(StatusStat.AttackSpeedPct, Time.time, DdBuffs.CurrentCaps(player, soul));
            if (Mathf.Abs(atkPct - st.LastAppliedAtkSpeedPct) > 0.01f)
            {
                st.LastAppliedAtkSpeedPct = atkPct;
                StatusRuntimeAdapter.SyncAnimatorSpeed(player, soul);
            }
        }

        // ---------------- 70 级武魂真身生命周期协调 ----------------

        public static void OnTrueBodyStarted(Player player, SoulState soul)
        {
            if (soul == null) return;
            var st = soul.RuntimeState;
            st.LastTrueBodyActive = false; // 允许 Rising-Edge 护盾触发
            st.NextCondTickAt = 0f;
            st.NextSupportAuraTickAt = 0f;

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;
            var ctx = BuildContext(player, soul, isTrueBodyActive: true);
            SyncTrueBody(player, soul, entries, ctx);
            st.LastTrueBodyActive = true;
            if (player != null) SyncDynamicPlayerAdapters(player, soul);
        }

        public static void OnTrueBodyEnded(SoulState soul)
        {
            if (soul == null) return;
            soul.Ledger.RemoveBySourcePrefix(TrueBodySourcePrefix);
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Passive] truebody link removed");
            }
            var st = soul.RuntimeState;
            st.LastTrueBodyActive = false;
            st.CachedTrueBodyAuras = System.Array.Empty<PassiveTrueBodyAuraSpec>();
            if (st.ActiveTrueBodyAuraPeers.Count > 0)
            {
                BroadcastClearToTrackedPeers(Player.m_localPlayer, st.ActiveTrueBodyAuraPeers, "tb");
            }
            soul.Ledger.RemoveBySourcePrefix(SupportTrueBodySelfPrefix);
            if (st.SupportTrueBodyAuraPeers.Count > 0)
            {
                BroadcastClearToTrackedPeers(Player.m_localPlayer, st.SupportTrueBodyAuraPeers, "tb");
            }
            if (Player.m_localPlayer != null && ReferenceEquals(SoulState.Local, soul))
            {
                SyncDynamicPlayerAdapters(Player.m_localPlayer, soul);
            }
        }

        public static void ResetOnExitWorld()
        {
            s_processingReflect = false;
            // M8-11 refine#4：效果块语义缓存随世界退出清空（definition/参数可能已被编辑器改过）
            SkillPayloadExecutor.ClearSemanticsCache();
            if (SoulState.Local != null)
            {
                var st = SoulState.Local.RuntimeState;
                st.LastCombatAt = -999f;
                st.WasDead = false;
                st.LastTrueBodyActive = false;
                st.WasHpBelowTriggered = false;
                st.LastHpBelowShieldAt = -999f;
                st.NextCondTickAt = 0f;
                st.NextAuraTickAt = 0f;
                st.NextHpRegenAt = 0f;
                st.NextOocShieldRechargeAt = 0f;
                st.HpRegenAccum = 0f;
                // 缺口清账波 3（规格补订）：StaminaRegen 双字段随世界退出清零——HpRegen 先例的第三处
                // （前两处 = 死亡复位、重生重绑）。漏清的后果：累积器残留旧世界的未落地体力，
                // 换世界后的第一拍会把它补进新世界。
                st.StaminaRegenAccum = 0f;
                st.NextStaminaRegenAt = 0f;
                st.ActiveAuraPeers.Clear();
                st.ActiveTrueBodyAuraPeers.Clear();
                st.SupportTrueBodyAuraPeers.Clear();
                st.NextSupportAuraTickAt = 0f;
                st.LastAppliedStaminaBonus = 0f;
                st.LastAppliedMovePct = 0f;
                st.LastAppliedAtkSpeedPct = 0f;
                // 15b：事件触发 ICD 计时随世界退出清空（冷却不进跨世界，防旧世界长冷却滞留）
                st.EventIcdLastAt.Clear();
                st.WasDodgeInvincible = false;
                // M8 点数池清尾波 N5：武魂成长 reconciler 的四个守卫快照必须同步复位。
                // 漏清 HasSoulGrowthSignature 的后果：换世界后同等级同 cfg ⇒ 签名不变 ⇒ reconciler 判「无需重算」，
                // 而新世界里的账本已被清空 ⇒ 加值永久不重现（自愈全靠升级/吸环这种偶然事件）。
                st.HasSoulGrowthSignature = false;
                st.LastSoulGrowthLevel = 0;
                st.LastSoulGrowthRings = 0;
                st.LastSoulGrowthTier = 0;
                st.LastSoulGrowthSignature = "";
                // 战况缓存随世界退出清空（旧世界的脱战值不得带进新世界）
                if (st.OocCache != null) st.OocCache.Invalidate();
                SoulState.Local.Ledger.RemoveBySourcePrefix("passive:");
            }
        }

        // ---------------- scope_tag 主动技修饰查询入口 ----------------

        public static PassiveScopeModifier EvaluateScopeModifier(SoulState soul, string skillSchool, IReadOnlyList<string> tags)
        {
            if (soul == null) return PassiveScopeModifier.None;
            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return PassiveScopeModifier.None;
            var ctx = BuildContext(Player.m_localPlayer, soul, Time.time < soul.TrueBodyUntil);
            return PassiveEngine.EvaluateScopeModifier(entries, ctx, skillSchool, tags);
        }

        public static PassiveScopeModifier EvaluateScopeModifier(SoulState soul, string skillSchool, params string[] tags)
        {
            return EvaluateScopeModifier(soul, skillSchool, (IReadOnlyList<string>)tags);
        }

        public static PassiveScopeModifier EvaluateScopeModifier(SoulState soul, LearnedSkill skill, ResolvedSkill resolved = null, string primaryType = null, params string[] extraTags)
        {
            if (soul == null || skill == null) return PassiveScopeModifier.None;
            var res = resolved ?? SkillSystem.Resolve(skill);
            var tags = BuildSkillTags(soul, skill, res, primaryType, extraTags);
            string school = MapSchoolToScope(res != null ? res.School : "");
            return EvaluateScopeModifier(soul, school, tags);
        }

        public static PassiveScopeModifier EvaluateScopeModifier(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill = null, string primaryType = null, params string[] extraTags)
        {
            if (soul == null) return PassiveScopeModifier.None;
            if (plan == null) return EvaluateScopeModifier(soul, skill, null, primaryType, extraTags);

            var arch = ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory);
            string element = skill != null ? (skill.Element ?? "") : "";
            var tags = SkillScopeTagRules.CollectTags(plan, element, primaryType, arch);
            if (extraTags != null)
            {
                for (int i = 0; i < extraTags.Length; i++) AddNormalizedTag(tags, extraTags[i]);
            }
            string rawSchool = !string.IsNullOrEmpty(plan.School)
                ? plan.School
                : (skill != null ? SkillSystem.Resolve(skill).School : "");
            string school = SkillScopeTagRules.MapSchoolToScope(rawSchool);
            return EvaluateScopeModifier(soul, school, tags);
        }

        public static float ScaleSkillRadius(SoulState soul, LearnedSkill skill, float baseRadius, params string[] extraTags)
        {
            if (baseRadius <= 0f) return baseRadius;
            var mod = EvaluateScopeModifier(soul, skill, null, null, extraTags);
            return baseRadius * Mathf.Max(0.1f, mod.RadiusMult);
        }

        public static float ScaleControlDuration(SoulState soul, LearnedSkill skill, float baseSeconds, params string[] extraTags)
        {
            if (baseSeconds <= 0f) return baseSeconds;
            var mod = EvaluateScopeModifier(soul, skill, null, null, extraTags);
            return baseSeconds * Mathf.Max(0.1f, mod.ControlDurationMult);
        }

        public static List<string> BuildSkillTags(SoulState soul, LearnedSkill skill, ResolvedSkill resolved, string primaryType, params string[] extraTags)
        {
            var tags = new List<string>();
            if (skill != null && !string.IsNullOrEmpty(skill.Element))
            {
                AddNormalizedTag(tags, skill.Element);
            }
            if (!string.IsNullOrEmpty(primaryType))
            {
                AddNormalizedTag(tags, primaryType);
            }
            if (resolved != null)
            {
                // 已删：旧链路「effect_id 猜词」六个分支（aoe/nova/burst、control、shield、heal/cleanse、
                // line/projectile、dash/mobility）。它们的输入域不存在——`ResolvedSkill.EffectId` 只由
                // `SkillCatalog.CreateFromV2Rows`（主动行 damage/support 、被动行 passive）、
                // `SkillCatalog.CreateCustomDefData`（damage/support）与 `SkillCatalog.FallbackEffectId`（damage）写就，
                // 六词永不命中。范围/控制/防御/治疗标签改由流派（MapSchoolToScope，下表）与调用方 extraTags 提供。
                string sch = MapSchoolToScope(resolved.School);
                if (!string.IsNullOrEmpty(sch)) AddNormalizedTag(tags, sch);
            }
            if (soul != null)
            {
                var arch = ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory);
                if (arch == WuhunArchetype.OffenseBow || arch == WuhunArchetype.OffenseCrossbow)
                    AddNormalizedTag(tags, PassiveScopeTags.Ranged);
                else if (arch == WuhunArchetype.OffenseTwoHanded)
                    AddNormalizedTag(tags, PassiveScopeTags.TwoHanded);
            }
            if (extraTags != null)
            {
                for (int i = 0; i < extraTags.Length; i++) AddNormalizedTag(tags, extraTags[i]);
            }
            return tags;
        }

        private static string MapSchoolToScope(string school)
        {
            if (string.IsNullOrEmpty(school)) return "";
            string s = school.Trim();
            if (s == "控制") return PassiveScopeTags.Control;
            if (s == "治疗") return PassiveScopeTags.Heal;
            if (s == "防御") return PassiveScopeTags.Shield;
            return PassiveScopeTags.Normalize(s);
        }

        private static void AddNormalizedTag(List<string> list, string raw)
        {
            string norm = PassiveScopeTags.Normalize(raw);
            if (norm.Length > 0 && !list.Contains(norm)) list.Add(norm);
        }

        // ---------------- 战斗事件触发器：backstab / on_hit / on_hit_taken ----------------

        public static void NotifyCombatActivity(SoulState soul, float now)
        {
            if (soul == null) return;
            soul.RuntimeState.LastCombatAt = now;
        }

        public static float ComputeBackstabDot(Character victim, Character attacker, HitData hit)
        {
            if (victim == null) return 0f;
            Vector3 fwd = victim.transform.forward;
            Vector3 dir = attacker != null
                ? (victim.transform.position - attacker.transform.position)
                : (hit != null ? hit.m_dir : Vector3.zero);
            if (dir.x * dir.x + dir.z * dir.z <= 1e-4f && hit != null)
            {
                dir = hit.m_dir;
            }
            return CombatPipeline.ComputeHorizontalDot(fwd.x, fwd.z, dir.x, dir.z);
        }

        public static BackstabRollBonus EvaluateAndApplyBackstab(Player player, SoulState soul, Character victim, HitData hit)
        {
            if (player == null || soul == null || victim == null) return default(BackstabRollBonus);
            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return default(BackstabRollBonus);

            float dot = ComputeBackstabDot(victim, player, hit);
            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateBackstab(entries, ctx, new PassiveEventInput
            {
                TargetFacingDot = dot,
                // P2-4：强制背刺 = dd_force_backstab 旗标（出伤即清，见 CombatPatches）；位置判定右半边原封不动。
                HasBackstabFlag = SkillBackstabRuntime.IsForced(soul)
            });
            if (!res.Triggered || res.Effects.IsEmpty) return default(BackstabRollBonus);
            // 15b：事件触发共享门（ICD + 掷点）；icd 未声明（0）时与旧行为逐条一致
            if (!PassEventGate(soul, entries, PassiveTrigger.Backstab, res)) return default(BackstabRollBonus);

            if (res.DurationSeconds > 0f)
            {
                PassiveLedgerBridge.SyncAggregate(
                    soul.Ledger,
                    EventBackstabPrefix,
                    res.Effects,
                    res.DurationSeconds,
                    Time.time,
                    "背击",
                    "背击专精",
                    includeShield: false);
                if (res.Effects.ShieldHp > 0f)
                {
                    DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "backstab", "背击护盾", res.Effects.ShieldHp, res.DurationSeconds);
                }
                SyncDynamicPlayerAdapters(player, soul);
                return new BackstabRollBonus(true, 0f, 0f, 0f, 0f, 0f);
            }

            return new BackstabRollBonus(
                true,
                res.Effects.DamagePct,
                res.Effects.CritChancePct,
                res.Effects.CritDamagePct,
                res.Effects.StaggerPct,
                res.Effects.KnockbackPct);
        }

        public static void TriggerOnHit(Player player, SoulState soul, Character victim, HitData hit, float totalDmg)
        {
            if (player == null || soul == null || victim == null || totalDmg <= 0f) return;
            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnHit(entries, ctx, new PassiveEventInput { HasHit = true });
            if (!PassEventGate(soul, entries, PassiveTrigger.OnHit, res)) return;

            // 1) 命中回魂（SpiritRestore 来自 on_hit 的 spirit_regen）
            if (res.SpiritRestore > 0f)
            {
                soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + res.SpiritRestore);
            }

            float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 4f;

            // 2) 目标减速：唯一对敌槽 `hit_slow_pct`（值 = 给目标挂的移速降低百分点）优先；
            //    未写该槽但 `condition.tag=slow` 的旧行仍走既有 35% 缺省档（tag 语义不扩不缩）。
            //    口径：幅度取引擎汇总值（已含年份倍率/类型衰减/词缀衰减），时长 = 本行 `condition.duration`，
            //    缺省回落上方 dur（4s）；DR/免疫窗口由 `DdEnemyDebuffs.ApplySlow` 既有通道自决，本处不另设闸。
            //    改前这里读的是 `MoveSpeedPct < 0`——同一个键既表示「玩家自己的移速」又被借作「给敌人的减速」，
            //    两义并存的结果是任何漏传 skipNegativeMove 的路径都会把玩家自己拖慢；现在对敌只剩一个入口。
            if (res.Effects.HitSlowPct > 0f)
            {
                DdEnemyDebuffs.ApplySlow(victim, res.Effects.HitSlowPct, dur);
            }
            else if (string.Equals(res.Tag, "slow", StringComparison.Ordinal))
            {
                DdEnemyDebuffs.ApplySlow(victim, 35f, dur);
            }

            // 3) 命中即时吸血/护盾/自身时效增益
            // 吸血双算修复：Duration <= 0（无时长）只做一次直接命中回血，不再额外往账本挂 LifestealPct buff；
            // 显式配置 Duration > 0 时只写账本 buff 不重复瞬回（下方 ApplyEventBuffPackage 已挂账）。
            if (res.Effects.LifestealPct > 0f && res.DurationSeconds <= 0f)
            {
                float heal = totalDmg * (res.Effects.LifestealPct / 100f);
                if (heal > 0f && !player.IsDead())
                {
                    player.SetHealth(Mathf.Min(player.GetMaxHealth(), player.GetHealth() + heal));
                }
            }
            if (res.Effects.ShieldHp > 0f)
            {
                DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "on_hit", "命中护盾", res.Effects.ShieldHp, dur);
            }

            // 将自用增益槽位写入 Ledger（排除已转成回魂的 spirit_regen、对敌的 hit_slow_pct、
            // 负向的 move_speed_pct（自身减益不落账，防「被动把自己拖慢」回退）、
            // 以及独立管理的 shield_hp；无时长命中已瞬回吸血时排除 LifestealPct 防双倍）
            ApplyEventBuffPackage(player, soul, EventOnHitPrefix, res.Effects, dur, "命中触发", "命中激发",
                skipSpiritRegen: true, skipNegativeMove: true, skipLifestealPct: res.DurationSeconds <= 0f);
        }

        /// <summary>
        /// 受击钩子共用判定：环境自伤与非战斗持续跳伤不算「战斗受击」（被动管线与反伤结算共用一份清单，
        /// 避免同语义两处各写）。
        /// </summary>
        private static bool IsCombatIncomingHit(HitData hit)
        {
            return hit.m_hitType != HitData.HitType.Self
                && hit.m_hitType != HitData.HitType.Fall
                && hit.m_hitType != HitData.HitType.Drowning
                && hit.m_hitType != HitData.HitType.Burning
                && hit.m_hitType != HitData.HitType.Freezing
                && hit.m_hitType != HitData.HitType.Poisoned
                && hit.m_hitType != HitData.HitType.Smoke
                && hit.m_hitType != HitData.HitType.Water;
        }

        /// <summary>
        /// 受击钩子共用判定：攻击者归因放行（玩家对玩家需 PVP 开启，`m_ignorePVP` 放行）。
        /// </summary>
        private static bool IsHostileIncomingSource(Player player, HitData hit, Character attacker)
        {
            return !(attacker is Player) || attacker == player || player.IsPVPEnabled() || hit.m_ignorePVP;
        }

        /// <summary>
        /// 受击钩子共用序列（硬化 A3）：三段早退——①环境自伤/自然持续跳伤不算战斗受击 ②零伤害不处理
        /// ③攻击者归因放行（玩家对玩家需 PVP 开启）。这三段原先在两个钩子里各写一遍、顺序只靠人肉对齐，
        /// 现在收口到这一处：以后新增/调整任何一段只改这里，被动管线与反伤结算不会走偏。
        /// 通过后同时吐出 `incomingTotal`，因为两个钩子都恰好要用到同一个基数（`GetTotalDamage()`）；
        /// 不让调用方二次读，避免「同一基数两处读」的双写隐患。
        /// 本方法**不**要求攻击者存在或存活：改前被动管线对 null 攻击者照样触发（`IsHostileIncomingSource` 对 null 放行），
        /// 攻击者有效性属于反伤钩子自己的附加条件，语义保持不扩不缩。
        /// </summary>
        private static bool TryPrepareIncomingHit(Player player, HitData hit, out Character attacker, out float incomingTotal)
        {
            attacker = null;
            incomingTotal = 0f;
            if (player == null || hit == null || player.IsDead()) return false;
            if (!IsCombatIncomingHit(hit)) return false;

            float total = hit.GetTotalDamage();
            if (total <= 0f) return false;

            var source = hit.GetAttacker();
            if (!IsHostileIncomingSource(player, hit, source)) return false;

            attacker = source;
            incomingTotal = total;
            return true;
        }

        public static void TriggerOnHitTaken(Player player, SoulState soul, HitData hit)
        {
            if (s_processingReflect) return;
            if (soul == null) return;
            if (!TryPrepareIncomingHit(player, hit, out _, out _)) return;

            NotifyCombatActivity(soul, Time.time);

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnHitTaken(entries, ctx, new PassiveEventInput { HasIncomingHit = true });
            if (!PassEventGate(soul, entries, PassiveTrigger.OnHitTaken, res)) return;

            float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 5f;

            // 1) 触发受击护盾
            if (res.Effects.ShieldHp > 0f)
            {
                DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "on_hit_taken", "受击护盾", res.Effects.ShieldHp, dur);
            }

            // 2) 触发受击减伤/抗性/护甲等时效增益（先于护盾与防御结算写入账本）
            ApplyEventBuffPackage(player, soul, EventOnHitTakenPrefix, res.Effects, dur, "受击反制", "受击触发", skipSpiritRegen: false, skipNegativeMove: false, skipDamagePct: true);
        }

        // ---------------- 15b：事件触发器扩充（on_kill / on_block / on_dodge） ----------------

        /// <summary>
        /// 15b · 事件触发共享门：ICD 冷却 → 概率掷点。放行即视为「本次成功触发」并写入 ICD 计时。
        /// 判定与参数解析全部单源 <see cref="PassiveEventGateRules"/>（Core 纯函数，时间注入可测），
        /// 本函数只做宿主侧采集（Time.time / 运行时状态写表）。icd 未声明（0）时恒与旧行为一致。
        /// </summary>
        private static bool PassEventGate(SoulState soul, IReadOnlyList<PassiveSkillEntry> entries, PassiveTrigger trigger, PassiveEventResult res)
        {
            if (soul == null || res == null || !res.Triggered) return false;
            // W2b-6 / B5：link-only 被动壳**没有任何效果载荷**（Effects 恒空），旧的「Effects 空 ⇒ 整门拒」
            // 会把它连事件门都进不了，联动永远等不到触发点。此处只在「本触发源上确有登记在案的联动壳行」时放行；
            // 其余空效果行仍按旧行为拒（旁表空 ⇒ 追加判定立即 false，基线逐位不变）。
            if (res.Effects.IsEmpty) return false;   // legacy R2：link-only 壳通道随 passive_link 删除
            float icd = PassiveEventGateRules.ResolveEventIcd(entries, trigger);
            float now = Time.time;
            var st = soul.RuntimeState;
            float lastAt;
            if (st.EventIcdLastAt.TryGetValue(trigger, out lastAt) && !PassiveEventGateRules.IsIcdElapsed(now, lastAt, icd))
            {
                return false;
            }
            if (!RollChance(res.ChancePct)) return false;
            if (icd > 0f) st.EventIcdLastAt[trigger] = now;
            return true;
        }



        /// <summary>
        /// 15b · on_kill：本地玩家击杀结算（与击杀奖励同一结算点，见 PatchCombatApplyDamage.Postfix；
        /// 调用点已判本地玩家，本函数不重复内判）。
        /// 效果口径：护盾独立挂 + 其余槽位走时效增益包（回魂、不自减速，skipDamagePct 取缺省 false——
        /// damage_pct 进增益包槽位；与 on_hit_taken 的 skipDamagePct=true 不同，受击的 damage_pct
        /// 已由反伤链结算，不进增益包）。
        /// </summary>
        public static void TriggerOnKill(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            NotifyCombatActivity(soul, Time.time);

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnKill(entries, ctx, new PassiveEventInput { HasKill = true });
            if (!PassEventGate(soul, entries, PassiveTrigger.OnKill, res)) return;

            float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 4f;
            if (res.Effects.ShieldHp > 0f)
            {
                DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "on_kill", "击杀护盾", res.Effects.ShieldHp, dur);
            }
            ApplyEventBuffPackage(player, soul, EventOnKillPrefix, res.Effects, dur, "击杀触发", "击杀激发",
                skipSpiritRegen: false, skipNegativeMove: true);
        }

        /// <summary>
        /// 15b · on_block：本地玩家成功格挡结算（原版 Humanoid.BlockAttack 返回 true，见 PatchPassiveOnBlock；
        /// 调用点已判本地玩家，本函数不重复内判）。
        /// 效果口径同 on_kill：护盾独立挂 + 时效增益包。
        /// </summary>
        public static void TriggerOnBlock(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            NotifyCombatActivity(soul, Time.time);

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnBlock(entries, ctx, new PassiveEventInput { HasBlock = true });
            if (!PassEventGate(soul, entries, PassiveTrigger.OnBlock, res)) return;

            float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 4f;
            if (res.Effects.ShieldHp > 0f)
            {
                DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "on_block", "格挡护盾", res.Effects.ShieldHp, dur);
            }
            ApplyEventBuffPackage(player, soul, EventOnBlockPrefix, res.Effects, dur, "格挡触发", "格挡激发",
                skipSpiritRegen: false, skipNegativeMove: true);
        }

        /// <summary>
        /// 15b · on_dodge：本地玩家翻滚起始帧（原版 Player.UpdateDodge 上升沿，见 PatchPassiveOnDodge；
        /// 调用点已判本地玩家，本函数不重复内判）。
        /// 效果口径同 on_kill：护盾独立挂 + 时效增益包。翻滚不视为参战，不写 LastCombatAt。
        /// </summary>
        public static void TriggerOnDodge(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;

            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries.Count == 0) return;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnDodge(entries, ctx, new PassiveEventInput { HasDodge = true });
            if (!PassEventGate(soul, entries, PassiveTrigger.OnDodge, res)) return;

            float dur = res.DurationSeconds > 0f ? res.DurationSeconds : 4f;
            if (res.Effects.ShieldHp > 0f)
            {
                DdBuffs.ApplyShield(soul, player, PassiveShieldPrefix + "on_dodge", "闪避护盾", res.Effects.ShieldHp, dur);
            }
            ApplyEventBuffPackage(player, soul, EventOnDodgePrefix, res.Effects, dur, "闪避触发", "闪避激发",
                skipSpiritRegen: false, skipNegativeMove: true);
        }

        /// <summary>
        /// 单5（技能名实对齐波 §1.6-3）：反伤独立结算钩子——受击侧**唯一**的反伤结算点。
        /// 改前反伤埋在 <see cref="TriggerOnHitTaken"/> 的受击被动门控下游（无 V2 被动条目 / 被动未触发 / 概率未过
        /// 三种早退都走不到反伤），导致主动反伤 buff（W12_A03/W12_A04）与防具真身 +20% 反伤静默失效。
        /// 现在只依赖「账本 ReflectPct（buff/真身）+ on_hit_taken 被动的 damage_pct 合计」，与被动条目是否存在、
        /// 是否触发、概率是否过无关。
        /// 触发语义与改前一致（不扩不缩）：环境自伤与自然持续跳伤不反伤；只反近战命中（`hit.m_ranged == false`）；
        /// 攻击者须存在、存活、不是自己；玩家对玩家需 PVP 开启（`m_ignorePVP` 放行）；元素/钝击/斩击等伤害系
        /// 一律照旧反伤（改前也不区分伤害系）。反射伤害基数=改前同一口径（防御减伤写回之前的 `GetTotalDamage()`）。
        /// 防止无限反伤递归：本地静态锁 s_processingReflect（阻断同帧重入）+ 反射伤害标记 m_ranged=true
        /// （阻断跨端/后续链式反伤）；反射伤害本身永远 m_ranged=true，不会再触发反射。
        /// </summary>
        public static void TriggerReflectOnHitTaken(Player player, SoulState soul, HitData hit)
        {
            if (s_processingReflect) return;
            if (soul == null) return;
            if (!TryPrepareIncomingHit(player, hit, out Character attacker, out float incomingTotal)) return;
            if (attacker == null || attacker == player || attacker.IsDead()) return;
            if (hit.m_ranged) return;

            float statusReflect = soul.Ledger.GetStat(StatusStat.ReflectPct, Time.time);
            float passiveReflect = ResolveOnHitTakenPassiveReflectPct(player, soul);
            float reflectPct = CombatPipeline.CombineReflectPct(passiveReflect, statusReflect);
            float reflectDmg = CombatPipeline.ComputeReflectDamage(incomingTotal, reflectPct);
            if (reflectDmg <= 0f) return;

            s_processingReflect = true;
            try
            {
                var reflectHit = new HitData();
                reflectHit.m_damage.m_damage = reflectDmg;
                reflectHit.m_point = attacker.transform.position + Vector3.up * 1.1f;
                reflectHit.m_dir = (attacker.transform.position - player.transform.position).normalized;
                reflectHit.m_hitType = HitData.HitType.PlayerHit;
                reflectHit.m_ranged = true;
                reflectHit.m_skill = Skills.SkillType.None;
                reflectHit.SetAttacker(player);
                using (SkillHitScope.Enter())
                {
                    attacker.Damage(reflectHit);
                }
                SkillSystem.SpawnVfx("vfx_HitSparks", attacker.transform.position + Vector3.up * 1.1f);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassiveRuntime] Reflect damage failed: " + e.Message);
            }
            finally
            {
                s_processingReflect = false;
            }
        }

        /// <summary>
        /// `on_hit_taken` 被动的反伤读数（引擎把该触发器的 `damage_pct` 解释成反伤，见 PassiveEngine 聚合出口）：
        /// 只取聚合值、**不掷概率**——反伤不再与被动「触发」绑定。没有 V2 被动条目时返回 0。
        /// </summary>
        private static float ResolveOnHitTakenPassiveReflectPct(Player player, SoulState soul)
        {
            bool usesV2;
            var entries = GetEntries(soul, out usesV2);
            if (!usesV2 || entries == null || entries.Count == 0) return 0f;

            var ctx = BuildContext(player, soul, Time.time < soul.TrueBodyUntil);
            var res = PassiveEngine.EvaluateOnHitTaken(entries, ctx, new PassiveEventInput { HasIncomingHit = true });
            return res != null ? res.ReflectPct : 0f;
        }

        private static void ApplyEventBuffPackage(
            Player player,
            SoulState soul,
            string prefix,
            PassiveAggregateResult effects,
            float duration,
            string displayPrefix,
            string sourceLabel,
            bool skipSpiritRegen,
            bool skipNegativeMove,
            bool skipDamagePct = false,
            bool skipLifestealPct = false)
        {
            if (effects == null || effects.IsEmpty || duration <= 0f) return;
            float now = Time.time;
            bool moveChanged = false;
            bool atkChanged = false;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                // 对敌槽位（`hit_slow_pct`）永远不进玩家账本：它是投给命中目标的数值，
                // 落在这里就是「被动把自己减速」——历史上 `move_speed_pct` 负值就是这么出事的。
                if (PassiveSlotKeys.IsTargetSide(slot)) continue;
                if (slot == PassiveSlot.ShieldHp) continue;
                // MVP-0（2026-12-15 尘拍 AC-0.1=(A)）：事件型被动的「下一击加成」不进事件时长包——
                // 此前这里写 Duration=4s 且无 Charges ⇒ ConsumeCharge 永不核销 ⇒ 变成「4 秒内每击都吃 +18%」的现役白嫖洞；
                // 现在直接跳过（组合失效 + lint 黄诚实提示），待被动 proc 机制完成后按 proc 通道开放。
                if (slot == PassiveSlot.NextAttackPct) continue;
                if (skipSpiritRegen && slot == PassiveSlot.SpiritRegen) continue;
                if (skipDamagePct && slot == PassiveSlot.DamagePct) continue;
                if (skipLifestealPct && slot == PassiveSlot.LifestealPct) continue;
                float val = effects.Get(slot);
                if (Mathf.Abs(val) <= 0.0001f) continue;
                if (skipNegativeMove && slot == PassiveSlot.MoveSpeedPct && val < 0f) continue;

                StatusStat stat;
                if (!PassiveSlotLedgerMap.TryToStatusStat(slot, out stat)) continue;
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = prefix + PassiveSlotKeys.WireName(slot),
                    DisplayName = displayPrefix + "·" + PassiveSlotLedgerMap.DisplayNameOf(slot),
                    SourceLabel = sourceLabel,
                    Stat = stat,
                    Value = val,
                    Duration = duration
                }, now);

                if (slot == PassiveSlot.MoveSpeedPct) moveChanged = true;
                if (slot == PassiveSlot.AttackSpeedPct) atkChanged = true;
            }
            if (moveChanged && player != null) StatusRuntimeAdapter.SyncMoveSpeed(player, soul);
            if (atkChanged && player != null) StatusRuntimeAdapter.SyncAnimatorSpeed(player, soul);
        }

        private static bool RollChance(float chancePct)
        {
            // 15b：掷点口径单源 PassiveEventGateRules.RollPasses（Core 纯函数、种子可锁），宿主只喂 Unity 随机源。
            return PassiveEventGateRules.RollPasses(chancePct, UnityEngine.Random.value);
        }

        // ---------------- 面板 / 调试格式化助手 ----------------

        public static string FormatSkillPreview(SoulState soul, LearnedSkill skill, PassiveSkillRowV2 row)
        {
            if (soul == null || skill == null || row == null) return "";
            int year = SkillSystem.EffectiveRingYear(soul, skill);
            if (year <= 0) year = 10;
            int affixes = skill.AffixCount <= 0 ? 1 : skill.AffixCount;
            var entry = new PassiveSkillEntry(row, year, affixes);
            var ctx = BuildContext(Player.m_localPlayer, soul, Time.time < soul.TrueBodyUntil);
            if (row.Trigger == PassiveTrigger.HpBelow) ctx.HpRatio = 0.001f;
            else if (row.Trigger == PassiveTrigger.OutOfCombat) ctx.IsOutOfCombat = true;
            else if (row.Trigger == PassiveTrigger.AllyAura) ctx.HasFriendlyAlliesInAura = true;
            var list = new List<PassiveSkillEntry>(1) { entry };

            PassiveAggregateResult previewAgg;
            if (row.Mode == PassiveMode.Permanent || row.Mode == PassiveMode.TrueBodyLink)
            {
                previewAgg = PassiveEngine.Compute(list, ctx);
            }
            else if (row.Trigger != PassiveTrigger.None)
            {
                var ev = PassiveEngine.EvaluateTrigger(list, ctx, row.Trigger, new PassiveEventInput
                {
                    HasHit = true,
                    HasIncomingHit = true,
                    HasBackstabFlag = true,
                    // 15b：新增事件触发器同口径强制视为已触发（预览须能显示 on_kill/on_block/on_dodge 数值）
                    HasKill = true,
                    HasBlock = true,
                    HasDodge = true
                });
                previewAgg = ev.Effects;
            }
            else
            {
                previewAgg = PassiveAggregateResult.Empty;
            }

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(row.ScopeTag))
            {
                var scopeMod = PassiveEngine.EvaluateScopeModifier(list, ctx, "", new[] { row.ScopeTag });
                if (scopeMod.DamageMult != 1f)
                    sb.Append(row.ScopeTag).Append("伤+").Append(((scopeMod.DamageMult - 1f) * 100f).ToString("0.0")).Append('%');
                else if (scopeMod.RadiusMult != 1f)
                    sb.Append("范围+").Append(((scopeMod.RadiusMult - 1f) * 100f).ToString("0.0")).Append('%');
                else if (scopeMod.ControlDurationMult != 1f)
                    sb.Append("控制+").Append(((scopeMod.ControlDurationMult - 1f) * 100f).ToString("0.0")).Append('%');
            }

            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                float val = previewAgg.Get(slot);
                if (Mathf.Abs(val) <= 0.0001f) continue;
                if (sb.Length > 0) sb.Append("  ");
                sb.Append(PassiveSlotLedgerMap.DisplayNameOf(slot))
                  .Append(val >= 0f ? "+" : "")
                  .Append(val.ToString("0.0"))
                  .Append(PassiveSlotKeys.UnitSuffixWire(slot));
            }
            return sb.ToString();
        }
    }

    // ============================================================================================
    // W2b-6 / B5（G31 passive_link）：媒介 SE 宿主层（挂 / 读快照 / 摘）。
    //
    // 为什么媒介用真 SE 而不是写 CSV 临时 buff：设计 §4.1「buff 作媒介，勿运行时改 CSV」——
    // 用 SE 名当跨帧信使，被动侧写（挂）、主动侧读（快照）、成功时摘（一次性消耗），全程零新 ZDO/RPC。
    //
    // 三条安全口径（防「误删真实 buff」）：
    //   ① 只认**本类自己注册成功**的 SE 名（s_markers）——旁表以外/撞名被拒的名字永远不进快照、不被摘除；
    //   ② 撞名（ObjectDB 里已有同名 SE）⇒ 拒绝接管 + 告警一次（lint 黄 passive_link_buff_collision 已在 W2b-8a 实装）；
    //   ③ 一切都靠 SEMan 现有 API，零新增 RPC/ZDO：本体「每发只增强一次」由消耗一次性保证。
    //
    // 叠加/驱逐语义（设计未写死，取最保守）：
    //   · 重复触发 ⇒ **刷新时长不叠层**（同名 SE 只调 ResetTime，不做第二份强度/层数）；
    //   · 被外部驱散/自然过期 ⇒ 只是「媒介不在」：快照 false、无可消耗，不报错不补偿；
    //   · 多媒介指向同一主动 ⇒ 快照仍是一个布尔，消耗**至少一次、避免多掭**（每次施放只摘一个）。

    // ============================================================================================
    // Valheim 角色属性 Harmony 补丁（负重 / 耐力上限 / 省耐 / 回耐 / 游速 / 坠落减伤）
    // 全部保持清晰 HarmonyPriority 且零空/静默 catch
    // ============================================================================================

    [HarmonyPatch(typeof(Player), "GetMaxCarryWeight")]
    public static class PatchPassiveMaxCarryWeight
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance, ref float __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float bonus = DdBuffs.Get(soul, StatusStat.CarryWeight);
                if (bonus != 0f) __result = Mathf.Max(0f, __result + bonus);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] GetMaxCarryWeight failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Player), "SetMaxStamina")]
    public static class PatchPassiveMaxStamina
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Player __instance, ref float stamina)
        {
            try
            {
                if (PassiveRuntime.SuppressStaminaPatch) return;
                if (__instance == null || __instance != Player.m_localPlayer) return;
                var soul = SoulState.Local;
                if (soul == null || !ReferenceEquals(soul.BoundPlayer, __instance)) return;
                // F5（2026-12-17）：Mathf.Max(25, NaN) 返回 NaN ⇒ 账本非有限时按 0 处理（正常有限值逐位不变）。
                float bonus = FiniteGuardRules.FiniteOrZero(DdBuffs.Get(soul, StatusStat.StaminaMax));
                soul.RuntimeState.LastAppliedStaminaBonus = bonus;
                if (bonus != 0f) stamina = Mathf.Max(25f, stamina + bonus);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] SetMaxStamina failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(Player), "UseStamina")]
    public static class PatchPassiveUseStamina
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Player __instance, ref float v)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || v <= 0f) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float costPct = DdBuffs.Get(soul, StatusStat.StaminaCostPct);
                // 缺口清账波 3（方案甲，审察定稿）：攻击体力折扣与原 stamina_cost_pct **先求和、后钳一次**。
                // 两条 -90 仍是 10%（不是 1%）——钳制只在 `ComputeStaminaCost` 里做一次（单源），
                // 禁在这里分两次调 ComputeStaminaCost（那会变成 0.1×0.1）。
                // 新 stat 缺席（=0）时逐位旧行为。
                costPct += DdBuffs.Get(soul, StatusStat.AttackStaminaCostPct);
                if (costPct != 0f) v = CombatPipeline.ComputeStaminaCost(v, costPct);
                // M5（P0-7）：stamina_cost_pct 的次数核销 = **体力真实扣减**（本 Prefix 已保证 v>0）。
                // 已登记边界（m7）：奔跑/跳跃/游泳/攻击都走原版 UseStamina ⇒ 同样扣次，charges=2 可能一次冲刺耗尽。
                SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.StaminaCostPct, SkillChargeTrigger.StaminaSpend, Time.time);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] UseStamina failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(SEMan), "ModifyStaminaRegen")]
    public static class PatchPassiveStaminaRegen
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SEMan __instance, ref float staminaMultiplier)
        {
            try
            {
                var local = Player.m_localPlayer;
                if (local == null || !ReferenceEquals(__instance, local.GetSEMan())) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float regenPct = DdBuffs.Get(soul, StatusStat.StaminaRegen);
                // F5（2026-12-17）：非有限 pct 跳过（不改原版基础乘率）；原版传入乘率本身非有限时按 1。
                if (!FiniteGuardRules.IsFinite(staminaMultiplier)) staminaMultiplier = FiniteGuardRules.DefaultRegenMultiplier;
                if (FiniteGuardRules.IsFinite(regenPct) && regenPct != 0f)
                    staminaMultiplier = CombatPipeline.ComputeStaminaRegenMultiplier(staminaMultiplier, regenPct);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] ModifyStaminaRegen failed: " + e.Message);
            }
        }
    }

    // 工单 07：rested 式生命回复乘率 Postfix —— 只放大原版食物 / Rested 等已有基础倍率，
    // 绝不直接 SetHealth 补血（没吃东西且无原版基础回复时依旧零回血）。
    [HarmonyPatch(typeof(SEMan), "ModifyHealthRegen")]
    public static class PatchPassiveHealthRegen
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SEMan __instance, ref float regenMultiplier)
        {
            try
            {
                var local = Player.m_localPlayer;
                if (local == null || !ReferenceEquals(__instance, local.GetSEMan())) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float regenPct = DdBuffs.Get(soul, StatusStat.HpRegenPct);
                // F5（2026-12-17）：体力回复乘率同族护栏一并覆盖生命回复乘率。
                if (!FiniteGuardRules.IsFinite(regenMultiplier)) regenMultiplier = FiniteGuardRules.DefaultRegenMultiplier;
                if (FiniteGuardRules.IsFinite(regenPct) && regenPct != 0f)
                    regenMultiplier = CombatPipeline.ComputeHpRegenMultiplier(regenMultiplier, regenPct);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[HealthRegen] postfix failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(SEMan), "ApplyStatusEffectSpeedMods")]
    public static class PatchPassiveSwimSpeed
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SEMan __instance, ref float speed, Vector3 dir)
        {
            try
            {
                var local = Player.m_localPlayer;
                if (local == null || !ReferenceEquals(__instance, local.GetSEMan()) || !local.IsSwimming()) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float swimPct = DdBuffs.Get(soul, StatusStat.SwimSpeedPct);
                if (swimPct != 0f) speed = CombatPipeline.ComputeSwimSpeed(speed, swimPct);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] ApplyStatusEffectSpeedMods failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(SEMan), "ModifyFallDamage")]
    public static class PatchPassiveFallDamage
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SEMan __instance, float baseDamage, ref float damage)
        {
            try
            {
                var local = Player.m_localPlayer;
                if (local == null || !ReferenceEquals(__instance, local.GetSEMan()) || damage <= 0f) return;
                var soul = SoulState.Local;
                if (soul == null) return;
                float reducePct = DdBuffs.Get(soul, StatusStat.FallDmgReducePct);
                if (reducePct > 0f) damage = CombatPipeline.ComputeFallDamage(damage, reducePct);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] ModifyFallDamage failed: " + e.Message);
            }
        }
    }

    // ============================================================================================
    // 15b：事件触发器扩充挂接（on_block / on_dodge；on_kill 挂接在 CombatPatches 既有击杀结算点）
    // ============================================================================================

    /// <summary>
    /// 15b on-block：原版格挡结算点。原版 Character.RPC_Damage 在 <c>hit.m_blockable &amp;&amp; IsBlocking()</c> 时调
    /// <c>Humanoid.BlockAttack(hit, attacker)</c>（反编译取证 assembly_valheim.dll Character.decompiled.cs:2355，
    /// E:/tools/dd-tmp/15b-ilspy/）；成功格挡恒返回 true，背后命中/无盾/无体力早退 false（Humanoid.cs:1751-1866，
    /// E:/tools/dd-backlog/m6-07-ilspy/）。挂 Postfix 只看 <c>__result == true</c> 的结算帧，不改原版。
    /// 只在阻塞者本人客户端结算（RPC_Damage 受害者 Owner 端），本地玩家门禁即全局唯一。
    /// </summary>
    [HarmonyPatch(typeof(Humanoid), "BlockAttack")]
    public static class PatchPassiveOnBlock
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Humanoid __instance, bool __result)
        {
            if (!__result || __instance == null) return;
            try
            {
                var player = __instance as Player;
                if (player == null || player != Player.m_localPlayer) return;
                var soul = SoulState.Local ?? SoulState.Ensure(player);
                if (soul == null) return;
                PassiveRuntime.TriggerOnBlock(player, soul);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] OnBlock hook failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 15b on-dodge：原版翻滚事件。原版 Player.UpdateDodge（private，每帧自 Player.Update 调，
    /// Player.cs:836，E:/tools/dd-backlog/m6-07-ilspy/）在翻滚起始帧把 m_dodgeInvincible 置 true 并设 ZDO；
    /// <see cref="Player.IsDodgeInvincible"/> 对外可读。上升沿（false→true）= 翻滚起始帧，逐帧 Postfix 采样，
    /// 采样状态存在本地灵魂运行时（出世界/死亡复位）。每帧路径 catch 告警 once 闩（首错告警一次）。
    /// </summary>
    [HarmonyPatch(typeof(Player), "UpdateDodge")]
    public static class PatchPassiveOnDodge
    {
        private static bool s_warned; // once 闩：首错告警一次，防每帧刷屏

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance)
        {
            if (__instance == null || __instance != Player.m_localPlayer) return;
            try
            {
                var soul = SoulState.Local;
                if (soul == null) return;
                var st = soul.RuntimeState;
                bool inv = __instance.IsDodgeInvincible();
                bool was = st.WasDodgeInvincible;
                st.WasDodgeInvincible = inv;
                if (inv && !was)
                {
                    PassiveRuntime.TriggerOnDodge(__instance, soul);
                }
            }
            catch (Exception e)
            {
                if (!s_warned)
                {
                    s_warned = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PassivePatch] OnDodge hook failed: " + e.Message);
                }
            }
        }
    }
}
