using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    public sealed class SkillDefData
    {
        public string SkillId = "";
        public string WuhunId = "";
        public string Type = "";
        public int CsvSlot;
        public string School = "";
        public string Name = "";
        /// <summary>`skill_presentation.csv` 的 `effect_text`（v1 旧表里就是 `effect_text` 列）。</summary>
        public string EffectText = "";
        /// <summary>`active_skill_defs.csv` 的 `display_desc`（v1 旧表没有这一列，缺省为空）。</summary>
        public string DisplayDesc = "";
        /// <summary>`skill_presentation.csv` 的 `anim_spec`（动作编排串，面板与宿主只透传不解释）。</summary>
        public string AnimSpec = "";
        public string EffectId = "damage";
        public float DmgScale = 1.8f;
        public float Cd = 15f;
        public float Spirit = 20f;
    }

    public sealed class ResolvedSkill
    {
        public string WuhunId = "";
        public string SkillId = "";
        public string Name = "";
        public string Type = "";
        public int Slot = 1;
        public int Order = 1;
        public int RingYear;
        public string Element = "";
        public int AffixCount = 1;
        public string Prefix = "";

        public string School = "";
        public string EffectId = "damage";
        public string EffectText = "";
        /// <summary>技能描述（`display_desc`）；未命中时为 ""。</summary>
        public string DisplayDesc = "";
        /// <summary>动作编排串（`anim_spec`）；未命中时为 ""。</summary>
        public string AnimSpec = "";
        public float DmgScale = 1.0f;
        public float Cd = 15f;
        public float Spirit = 20f;
        public bool IsFallback;

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Prefix) ? Name : Prefix + Name; }
        }
    }

    public sealed class SkillAliasMap
    {
        private readonly Dictionary<string, string> _typedNameAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _wuhunNameAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _globalNameAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _skillIdAliases = new Dictionary<string, string>(StringComparer.Ordinal);

        public void AddNameAlias(string wuhunId, string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)) return;
            if (string.IsNullOrEmpty(wuhunId))
                _globalNameAliases[oldName] = newName;
            else
                _wuhunNameAliases[wuhunId + "|" + oldName] = newName;
        }

        public void AddNameAlias(string wuhunId, string type, string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)) return;
            if (!string.IsNullOrEmpty(wuhunId) && !string.IsNullOrEmpty(type))
                _typedNameAliases[wuhunId + "|" + type + "|" + oldName] = newName;
            else
                AddNameAlias(wuhunId, oldName, newName);
        }

        public void AddSkillIdAlias(string oldSkillId, string newSkillId)
        {
            if (string.IsNullOrEmpty(oldSkillId) || string.IsNullOrEmpty(newSkillId)) return;
            _skillIdAliases[oldSkillId] = newSkillId;
        }

        public bool TryResolveNameAlias(string wuhunId, string type, string oldName, out string newName)
        {
            newName = null;
            if (string.IsNullOrEmpty(oldName)) return false;
            if (!string.IsNullOrEmpty(wuhunId) && !string.IsNullOrEmpty(type) &&
                _typedNameAliases.TryGetValue(wuhunId + "|" + type + "|" + oldName, out newName))
                return true;
            if (!string.IsNullOrEmpty(wuhunId) &&
                _wuhunNameAliases.TryGetValue(wuhunId + "|" + oldName, out newName))
                return true;
            return _globalNameAliases.TryGetValue(oldName, out newName);
        }

        public string ResolveSkillId(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return "";
            string mapped;
            return _skillIdAliases.TryGetValue(skillId, out mapped) ? mapped : skillId;
        }
    }

    public sealed class SkillCatalog
    {
        public const float FallbackDmgScale = 1.0f;
        public const float FallbackCd = 15f;
        public const float FallbackSpirit = 20f;
        public const string FallbackEffectId = "damage";

        public static readonly IReadOnlyDictionary<string, string> DefaultPoolFallback = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "B18", "B01" }, { "B19", "B03" }, { "B20", "B15" }, { "B21", "B12" }, { "B22", "B09" },
            { "B23", "B06" }, { "B24", "B08" }, { "B25", "B02" }, { "B26", "B13" }, { "B27", "B11" }, { "B28", "B10" }
        };

        public static readonly SkillCatalog Empty = new SkillCatalog(Array.Empty<SkillDefData>());

        private readonly List<SkillDefData> _definitions = new List<SkillDefData>();
        private readonly Dictionary<string, List<SkillDefData>> _pools = new Dictionary<string, List<SkillDefData>>(StringComparer.Ordinal);
        private readonly Dictionary<string, SkillDefData> _bySkillId = new Dictionary<string, SkillDefData>(StringComparer.Ordinal);
        private readonly Dictionary<string, SkillDefData> _byCanonicalSkillId = new Dictionary<string, SkillDefData>(StringComparer.Ordinal);
        private readonly IReadOnlyDictionary<string, string> _poolFallbacks;
        private readonly SkillAliasMap _aliases;

        public IReadOnlyList<SkillDefData> Definitions { get { return _definitions; } }

        public SkillCatalog(
            IEnumerable<SkillDefData> definitions,
            SkillAliasMap aliases = null,
            IReadOnlyDictionary<string, string> poolFallbacks = null)
        {
            _aliases = aliases ?? new SkillAliasMap();
            _poolFallbacks = poolFallbacks ?? DefaultPoolFallback;

            if (definitions == null) return;
            foreach (var def in definitions)
            {
                if (def == null || string.IsNullOrEmpty(def.WuhunId)) continue;
                _definitions.Add(def);
                List<SkillDefData> list;
                if (!_pools.TryGetValue(def.WuhunId, out list))
                {
                    list = new List<SkillDefData>();
                    _pools[def.WuhunId] = list;
                }
                list.Add(def);
                if (!string.IsNullOrEmpty(def.SkillId))
                {
                    _bySkillId[def.SkillId] = def;
                    // 旧口径（`W01_active_1`）与 M2 口径（`W01_A01`）共用同一张规范索引：
                    // 存档新旧混存时也能按 id 命中，不必依赖迁移一定跑过。
                    string canonical = SkillIdFormat.Normalize(def.SkillId);
                    if (canonical.Length > 0 && !_byCanonicalSkillId.ContainsKey(canonical))
                    {
                        _byCanonicalSkillId[canonical] = def;
                    }
                }
            }
        }

        public int WuhunCount { get { return _pools.Count; } }

        // ---------------- 12b2 G5：自定义定义的显示/解析来源 ----------------

        // 已入池的自定义定义（定义库加载点登记；skill_id → 显示条目）。
        // 为何不混进 _definitions/_pools：那两张是基线 505/504 的索引（重装/自动装 CSV 会整体重建），
        // 自定义定义常驻本表、只在加载点刷新 ⇒ 基线索引与 B18-B28 池回退语义零改动。
        private readonly Dictionary<string, SkillDefData> _customDefs = new Dictionary<string, SkillDefData>(StringComparer.Ordinal);

        // 12b2-r2（gate-12b2 O-2）：登记表里是否还留着「基线可解析形态」的 key。
        // 只有这种 key 才可能被别的写法经 SkillIdFormat.Normalize 命中（规范回查）；
        // dd_custom_* 这类认不出的 id 只能精确命中 ⇒ 热路径不必每帧再归一化一遍。登记时算一次就够。
        private bool _hasNormalizableKey;

        /// <summary>已登记的自定义定义条数（0 = 本会话没有可用自定义定义）。</summary>
        public int CustomDefCount { get { return _customDefs.Count; } }

        /// <summary>
        /// 12b2 G5：登记「已入池」的自定义定义（由定义库加载点调用；<c>null</c>/空 = 清空）。
        /// 只登记注册表收下的条目（lint 红/撞名/被动词条等已被拦）⇒ 显示层与抽签层看到的是同一批定义。
        /// </summary>
        public void RegisterCustomDefs(IEnumerable<SkillDefData> defs)
        {
            _customDefs.Clear();
            _hasNormalizableKey = false;
            if (defs == null) return;
            foreach (var d in defs)
            {
                if (d == null || string.IsNullOrEmpty(d.SkillId)) continue;
                if (_customDefs.ContainsKey(d.SkillId)) continue;
                _customDefs[d.SkillId] = d;
                if (!_hasNormalizableKey && SkillIdFormat.NormalizeStrict(d.SkillId).Length > 0)
                {
                    _hasNormalizableKey = true;
                }
            }
        }

        /// <summary>按 skill_id 找自定义定义（先精确、再走 <see cref="SkillIdFormat.Normalize"/> 的规范形态）。</summary>
        public bool TryGetCustomDef(string skillId, out SkillDefData def)
        {
            def = null;
            // 热路径守卫：没有登记自定义定义时直接返回（HUD 每帧都会 Resolve，不在这里做字符串归一）
            if (_customDefs.Count == 0 || string.IsNullOrEmpty(skillId)) return false;
            if (_customDefs.TryGetValue(skillId, out def)) return true;
            // 12b2-r2（gate-12b2 O-2）：规范回查只在「登记表里还有可归一化的 key」或「输入两端带空白」时才可能命中；
            // 其余情况 Normalize 要么对输入幂等（被下面那句判等跳过）、要么重建串必然不是任何 key ⇒ 直接早退。
            // 于是基线 id（如 W01_A01）在 HUD 每帧 9 槽 Resolve 里不再白做一次 Split+重建串。
            if (!_hasNormalizableKey && string.Equals(skillId, skillId.Trim(), StringComparison.Ordinal)) return false;
            string canonical = SkillIdFormat.Normalize(skillId);
            if (canonical.Length > 0 && !string.Equals(canonical, skillId, StringComparison.Ordinal)
                && _customDefs.TryGetValue(canonical, out def))
            {
                return true;
            }
            def = null;
            return false;
        }

        /// <summary>
        /// 12b2 G5：自定义定义 → 显示条目（名字/流派/描述/冷却/耗魂全部从定义库取）。
        /// 描述走编辑器同一套口径（<see cref="SkillForgeDescription.Resolve"/>：desc_auto=生成串，手改=display_desc），
        /// 因此「角色页看到的描述」与「工坊预览的描述」永远同源；自定义定义没有 presentation 行 ⇒ effect_text 与描述同源。
        /// </summary>
        public static SkillDefData CreateCustomDefData(SkillDefV3 def)
        {
            if (def == null) return null;
            string desc = SkillForgeFieldLabels.LocalizeWireKeys(SkillForgeDescription.Resolve(def)); // D-38：显示副本
            if (string.IsNullOrEmpty(desc)) desc = def.DisplayDesc ?? "";
            return new SkillDefData
            {
                SkillId = def.SkillId ?? "",
                WuhunId = def.WuhunId ?? "",
                Type = def.Kind == SkillDefKind.Active ? SkillIdFormat.TypeActive : SkillIdFormat.TypePassive,
                CsvSlot = def.Slot,
                School = def.School ?? "",
                Name = def.Name ?? "",
                DisplayDesc = desc,
                EffectText = desc,
                AnimSpec = def.AnimSpec ?? "",
                EffectId = HasDamagePayload(def) ? "damage" : "support",
                DmgScale = def.DmgScale,
                Cd = def.Cd,
                Spirit = def.CostSpirit
            };
        }

        private static bool HasDamagePayload(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot)) return true;
            }
            return false;
        }

        public IReadOnlyList<SkillDefData> PoolOf(string wuhunId)
        {
            if (string.IsNullOrEmpty(wuhunId)) return null;
            List<SkillDefData> pool;
            if (_pools.TryGetValue(wuhunId, out pool)) return pool;
            string fb;
            if (_poolFallbacks.TryGetValue(wuhunId, out fb) && _pools.TryGetValue(fb, out pool)) return pool;
            return null;
        }

        public string EffectTextOf(string wuhunId, string skillName)
        {
            if (string.IsNullOrEmpty(wuhunId) || string.IsNullOrEmpty(skillName)) return "";
            var pool = PoolOf(wuhunId);
            if (pool == null) return "";
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].Name == skillName)
                    return pool[i].EffectText ?? "";
            }
            string aliasName;
            string fb = null;
            bool hasFb = _poolFallbacks.TryGetValue(wuhunId, out fb);
            if ((_aliases.TryResolveNameAlias(wuhunId, null, skillName, out aliasName)
                || (hasFb && _aliases.TryResolveNameAlias(fb, null, skillName, out aliasName)))
                && !string.IsNullOrEmpty(aliasName))
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i] != null && pool[i].Name == aliasName)
                        return pool[i].EffectText ?? "";
                }
            }
            return "";
        }

        public ResolvedSkill Resolve(SkillRefRecord skillRef)
        {
            if (skillRef == null) return CreateFallback(new SkillRefRecord());

            // M4 工单 08 切片 2：真身条目（Type=truebody）是固定标记，不在四表 CSV 池内——
            // 直接返回 fallback（Name/SkillId/Type 原样透传），绝不落入「按槽位放宽匹配」误解析成该武魂 CsvSlot7 普通技能。
            // 调用方（Cast/HUD）本应先判 truebody 走专用分支，这里短路是纯 Core 兜底，双保险。
            if (SkillSlotRules.IsTrueBody(skillRef)) return CreateFallback(skillRef);

            string wid = skillRef.WuhunId ?? "";
            string type = skillRef.Type ?? "";
            string name = skillRef.Name ?? "";
            string rawSkillId = skillRef.SkillId ?? "";

            // 旧存档可能同时存在两种写法（`W01_active_1` 与 `W01_A01`），
            // 先走别名表，再统一收敛到 M2 口径；两者任一个能命中就算命中。
            string aliasSkillId = _aliases.ResolveSkillId(rawSkillId);
            string canonicalSkillId = SkillIdFormat.Normalize(aliasSkillId);
            if (canonicalSkillId.Length == 0)
            {
                // 记录根本没带 SkillId（手写数据/旧测试存档）：用 WuhunId + Type + Slot 现推一个
                canonicalSkillId = SkillIdFormat.Build(wid, type, skillRef.Slot);
            }

            // 12b2 G5：自定义定义先按 skill_id 精确命中（定义库口径才是显示层真源，优先于基线四表）。
            // 命中后名字/流派/描述/冷却/耗魂全取定义库，不再走下面的基线推测。
            SkillDefData customDef;
            if (_customDefs.Count > 0 && TryGetCustomDef(rawSkillId, out customDef))
            {
                return BuildResolved(skillRef, customDef, rawSkillId, wid, type, name);
            }

            SkillDefData matched = null;
            var primaryPool = GetDirectPool(wid);
            var fallbackPool = GetFallbackPool(wid);

            // 1) 优先按稳定 SkillId 匹配（新旧两种写法都认）
            if (!string.IsNullOrEmpty(aliasSkillId) || !string.IsNullOrEmpty(canonicalSkillId))
            {
                matched = FindBySkillId(primaryPool, aliasSkillId, canonicalSkillId, type)
                       ?? FindBySkillId(fallbackPool, aliasSkillId, canonicalSkillId, type);
                if (matched == null)
                {
                    matched = FindGlobalBySkillId(aliasSkillId, canonicalSkillId, type);
                }
            }

            // 2) 按 (WuhunId, Type, Name) 精确匹配
            if (matched == null && !string.IsNullOrEmpty(name))
            {
                matched = FindByName(primaryPool, name, type)
                       ?? FindByName(fallbackPool, name, type);
            }

            // 3) 按改名别名映射匹配（含共享技能池的母武魂别名）
            if (matched == null && !string.IsNullOrEmpty(name))
            {
                string aliasName;
                string fb = null;
                bool hasFb = _poolFallbacks.TryGetValue(wid, out fb);
                if ((_aliases.TryResolveNameAlias(wid, type, name, out aliasName)
                    || (hasFb && _aliases.TryResolveNameAlias(fb, type, name, out aliasName)))
                    && !string.IsNullOrEmpty(aliasName))
                {
                    matched = FindByName(primaryPool, aliasName, type)
                           ?? FindByName(fallbackPool, aliasName, type);
                }
            }

            // 4) 按槽位回落：工单 09 把 B18~B28 与 5 类假标签全套改过名，旧存档里存的是旧名；
            //    名字对不上时，只要 (WuhunId, Type, Slot) 还在，就必须还能找到该槽位的专属技能，
            //    绝不因为一次改名就掉进 Fallback（面板变成 Cd 15 / 耗魂 20 / 描述为空）。
            //    例外：非基线形态的 id（`dd_custom_xxx` 这类）只可能来自自定义定义库 —— 定义缺失时
            //    必须回落占位（IsFallback + 审计），绝不按槽位猜成同槽基线技（与 12b1 G2 同口径）。
            if (matched == null && !SkillDefRefRules.IsNonBaselineId(rawSkillId))
            {
                int fallbackSlot = skillRef.Slot > 0 ? skillRef.Slot : skillRef.Order;
                int slot = SkillIdFormat.SlotOf(rawSkillId, fallbackSlot);
                if (slot > 0)
                {
                    matched = FindBySlot(primaryPool, slot, type)
                           ?? FindBySlot(fallbackPool, slot, type);
                }
            }

            if (matched == null) return CreateFallback(skillRef);
            return BuildResolved(skillRef, matched, canonicalSkillId, wid, type, name);
        }

        /// <summary>
        /// 命中条目 → <see cref="ResolvedSkill"/>（基线池与自定义定义共用一套字段映射，防两处各写一套）。
        /// <paramref name="canonicalSkillId"/> 只在条目没带 id 时兜底；<paramref name="name"/> 同理。
        /// </summary>
        private static ResolvedSkill BuildResolved(SkillRefRecord skillRef, SkillDefData matched, string canonicalSkillId, string wid, string type, string name)
        {
            return new ResolvedSkill
            {
                WuhunId = wid,
                SkillId = !string.IsNullOrEmpty(matched.SkillId) ? matched.SkillId : (canonicalSkillId.Length > 0 ? canonicalSkillId : (skillRef.SkillId ?? "")),
                Name = !string.IsNullOrEmpty(matched.Name) ? matched.Name : name,
                Type = !string.IsNullOrEmpty(type) ? type : (matched.Type ?? ""),
                Slot = skillRef.Slot,
                Order = skillRef.Order > 0 ? skillRef.Order : skillRef.Slot,
                RingYear = Math.Max(0, skillRef.RingYear),
                Element = skillRef.Element ?? "",
                AffixCount = Math.Max(1, skillRef.AffixCount),
                Prefix = skillRef.Prefix ?? "",
                School = matched.School ?? "",
                EffectId = !string.IsNullOrEmpty(matched.EffectId) ? matched.EffectId : FallbackEffectId,
                EffectText = matched.EffectText ?? "",
                DisplayDesc = !string.IsNullOrEmpty(matched.DisplayDesc) ? matched.DisplayDesc : (matched.EffectText ?? ""),
                AnimSpec = matched.AnimSpec ?? "",
                DmgScale = matched.DmgScale,
                Cd = matched.Cd,
                Spirit = matched.Spirit,
                IsFallback = false
            };
        }

        private List<SkillDefData> GetDirectPool(string wid)
        {
            if (string.IsNullOrEmpty(wid)) return null;
            List<SkillDefData> pool;
            return _pools.TryGetValue(wid, out pool) ? pool : null;
        }

        private List<SkillDefData> GetFallbackPool(string wid)
        {
            if (string.IsNullOrEmpty(wid)) return null;
            string fb;
            if (!_poolFallbacks.TryGetValue(wid, out fb)) return null;
            List<SkillDefData> pool;
            return _pools.TryGetValue(fb, out pool) ? pool : null;
        }

        private static SkillDefData FindBySkillId(List<SkillDefData> pool, string exactId, string canonicalId, string type)
        {
            if (pool == null) return null;
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d == null) continue;
                if (!SkillIdMatches(d.SkillId, exactId, canonicalId)) continue;
                if (!string.IsNullOrEmpty(type) && d.Type != type) continue;
                return d;
            }
            return null;
        }

        /// <summary>全局按 id 找（跨武魂池）：id 本身带武魂前缀，不会误中它人。</summary>
        private SkillDefData FindGlobalBySkillId(string exactId, string canonicalId, string type)
        {
            SkillDefData def;
            if (!string.IsNullOrEmpty(exactId) && _bySkillId.TryGetValue(exactId, out def)
                && (string.IsNullOrEmpty(type) || def.Type == type))
            {
                return def;
            }
            if (!string.IsNullOrEmpty(canonicalId) && _byCanonicalSkillId.TryGetValue(canonicalId, out def)
                && (string.IsNullOrEmpty(type) || def.Type == type))
            {
                return def;
            }
            return null;
        }

        /// <summary>
        /// 两个候选 id（原始/别名 id 与规范 id）任一命中即算命中：
        /// 表内可能是旧口径（`W01_active_1`），存档可能是新口径（`W01_A01`），反之亦然。
        /// </summary>
        private static bool SkillIdMatches(string defSkillId, string exactId, string canonicalId)
        {
            if (string.IsNullOrEmpty(defSkillId)) return false;
            if (!string.IsNullOrEmpty(exactId) && string.Equals(defSkillId, exactId, StringComparison.Ordinal)) return true;
            if (string.IsNullOrEmpty(canonicalId)) return false;
            string defCanonical = SkillIdFormat.Normalize(defSkillId);
            return defCanonical.Length > 0 && string.Equals(defCanonical, canonicalId, StringComparison.Ordinal);
        }

        /// <summary>按槽位（`CsvSlot`）回找同一武魂池里的技能：改名但不改槽位时的关键兜底。</summary>
        private static SkillDefData FindBySlot(List<SkillDefData> pool, int slot, string type)
        {
            if (pool == null || slot <= 0) return null;

            // 先按类型严匹配，再放宽到不限类型（旧存档可能没写 type）
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d == null || d.CsvSlot != slot) continue;
                if (!string.IsNullOrEmpty(type) && d.Type != type) continue;
                return d;
            }
            if (string.IsNullOrEmpty(type)) return null;
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d != null && d.CsvSlot == slot) return d;
            }
            return null;
        }

        private static SkillDefData FindByName(List<SkillDefData> pool, string name, string type)
        {
            if (pool == null) return null;
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d == null) continue;
                if (d.Name != name) continue;
                if (!string.IsNullOrEmpty(type) && d.Type != type) continue;
                return d;
            }
            return null;
        }

        private static ResolvedSkill CreateFallback(SkillRefRecord skillRef)
        {
            return new ResolvedSkill
            {
                WuhunId = skillRef.WuhunId ?? "",
                SkillId = skillRef.SkillId ?? "",
                Name = skillRef.Name ?? "",
                Type = skillRef.Type ?? "",
                Slot = skillRef.Slot,
                Order = skillRef.Order > 0 ? skillRef.Order : skillRef.Slot,
                RingYear = Math.Max(0, skillRef.RingYear),
                Element = skillRef.Element ?? "",
                AffixCount = Math.Max(1, skillRef.AffixCount),
                Prefix = skillRef.Prefix ?? "",
                School = "",
                EffectId = FallbackEffectId,
                EffectText = "",
                DmgScale = FallbackDmgScale,
                Cd = FallbackCd,
                Spirit = FallbackSpirit,
                IsFallback = true
            };
        }

        /// <summary>
        /// M2 四表 → <see cref="SkillCatalog"/> 的**纯入口**（零 Unity / 零 IO / 零全局状态）：
        /// 主动表 + 被动表管「类型与数值」，表现表管「描述与动作编排」。
        ///
        /// 为何需要这一层：四表口径下「类型与数值」在主动/被动表、「描述与动作编排」在表现表，
        /// 「归一成活目录」的活儿只做一次，宿主与 xUnit 共用，避免两边各写一套列偏移。
        ///
        /// 填入口径：
        /// - `Type`：主动行固定 `active`、被动行固定 `passive`（与旧表第 4 列、`SkillRefRecord.Type` 同口径）；
        /// - `SkillId` / `WuhunId` / `CsvSlot` / `School` / `Name`（= `name_base`）逐一映射；
        /// - `DisplayDesc` 取主动/被动表的 `display_desc`；
        /// - `EffectText` / `AnimSpec` 取 `skill_presentation.csv` 同行（缺行时为空串）；
        /// - `Cd` / `Spirit`（= `spirit_cost`）/ `DmgScale`：被动行没有这三列，统一为 0；
        /// - `EffectId`：仅作为旧链路的展示标签（主动行有 damage/dot 记 `damage`，否则 `support`；被动行记 `passive`）。
        ///   M2 运行时按 <see cref="SkillPrimitivePlan"/> / `PassiveEngine` 派发，不靠它选分支。
        /// </summary>
        public static SkillCatalog CreateFromV2Rows(
            IEnumerable<ActiveSkillRowV2> activeRows,
            IEnumerable<PassiveSkillRowV2> passiveRows,
            IEnumerable<SkillPresentationRowV2> presentationRows = null,
            SkillAliasMap aliases = null,
            IReadOnlyDictionary<string, string> poolFallbacks = null)
        {
            var defs = new List<SkillDefData>();

            var presentation = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            if (presentationRows != null)
            {
                foreach (var row in presentationRows)
                {
                    if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                    string key = SkillIdFormat.Normalize(row.SkillId);
                    if (key.Length == 0) key = row.SkillId;
                    if (!presentation.ContainsKey(key)) presentation[key] = row;
                }
            }

            if (activeRows != null)
            {
                foreach (var row in activeRows)
                {
                    if (row == null || string.IsNullOrEmpty(row.WuhunId) || string.IsNullOrEmpty(row.SkillId)) continue;

                    SkillPresentationRowV2 pres = LookupPresentation(presentation, row.SkillId);
                    bool hasDamage = row.HasPayload(SkillPayloadKind.Damage) || row.HasPayload(SkillPayloadKind.Dot);

                    defs.Add(new SkillDefData
                    {
                        SkillId = row.SkillId,
                        WuhunId = row.WuhunId,
                        Type = SkillIdFormat.TypeActive,
                        CsvSlot = row.Slot,
                        School = row.School ?? "",
                        Name = row.NameBase ?? "",
                        DisplayDesc = row.DisplayDesc ?? "",
                        EffectText = pres != null ? (pres.EffectText ?? "") : "",
                        AnimSpec = pres != null ? (pres.AnimSpec ?? "") : "",
                        EffectId = hasDamage ? "damage" : "support",
                        DmgScale = row.DmgScale,
                        Cd = row.Cd,
                        Spirit = row.SpiritCost
                    });
                }
            }

            if (passiveRows != null)
            {
                foreach (var row in passiveRows)
                {
                    if (row == null || string.IsNullOrEmpty(row.WuhunId) || string.IsNullOrEmpty(row.SkillId)) continue;

                    SkillPresentationRowV2 pres = LookupPresentation(presentation, row.SkillId);

                    defs.Add(new SkillDefData
                    {
                        SkillId = row.SkillId,
                        WuhunId = row.WuhunId,
                        Type = SkillIdFormat.TypePassive,
                        CsvSlot = row.Slot,
                        School = "",
                        Name = row.NameBase ?? "",
                        DisplayDesc = row.DisplayDesc ?? "",
                        EffectText = pres != null ? (pres.EffectText ?? "") : "",
                        AnimSpec = pres != null ? (pres.AnimSpec ?? "") : "",
                        EffectId = "passive",
                        DmgScale = 0f,
                        Cd = 0f,
                        Spirit = 0f
                    });
                }
            }

            return new SkillCatalog(defs, aliases, poolFallbacks);
        }

        private static SkillPresentationRowV2 LookupPresentation(
            Dictionary<string, SkillPresentationRowV2> presentation,
            string skillId)
        {
            if (presentation == null || string.IsNullOrEmpty(skillId)) return null;

            // 候选键单源：直查 -> 剥变体后缀（与 SkillPresentationRuntime.TryGet 同一份判据）
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(skillId);
            SkillPresentationRowV2 row;
            for (int i = 0; i < keys.Count; i++)
            {
                if (presentation.TryGetValue(keys[i], out row)) return row;
            }

            // 原样兜底（历史口径）
            string raw = skillId.Trim();
            if (presentation.TryGetValue(raw, out row)) return row;
            return null;
        }
    }

    // ============================================================================================
    // M8-12a 魂技获取纯核心（12 单 a 片）
    // 真源：issues/12-grant-from-ring-integration.md 范围 1/2/3 + spec §8（融入全链路）§10（D1/D2/D4/D5 拍板）。
    // 分层：宿主 SkillSystem 负责词缀/随机数/存档写回，本层只回答「本环该给谁」。
    // 因此「无自定义定义时逐位等价」（505/504 基线零变化）可以被 xUnit 逐条锁死：
    //   基线条目恒为 MinRing=1 / FixedRing=0 / Weight=1 ⇒ min_ring 过滤恒真、权重恒均匀（走旧的整数拨号）。
    // ============================================================================================

    /// <summary>
    /// 抽签池条目（纯核心视图）：基线池（505 主动 + 504 被动）与自定义定义池共用同一种形状，
    /// 获取规则只认本类型，避免纯核心层反向依赖宿主（Unity）里的 <c>SkillDef</c>。
    /// </summary>
    public sealed class SkillGrantEntry
    {
        public string SkillId = "";
        public string WuhunId = "";
        /// <summary>`active` / `passive`（与 CSV 第 4 列、<see cref="SkillDefData.Type"/> 同口径）。</summary>
        public string Type = "";
        public string School = "";
        public string Name = "";
        /// <summary>该武魂技能表里的槽位（1 = 招牌位）；自定义定义取定义的 `slot`。</summary>
        public int CsvSlot;
        /// <summary>最早可抽的环序（1..9）。基线恒 1 ⇒ min_ring 过滤对基线恒真（505 基线零变化）。</summary>
        public int MinRing = 1;
        /// <summary>必定技环序：0 = 非必定技（哨兵），1..9 = 到该环必定直授；第 7 环留给真身，lint 拦。</summary>
        public int FixedRing;
        /// <summary>
        /// v3.2 第 4 步：年份门槛（tier 索引 0=十年 … 5=百万年，档位边界单源
        /// <see cref="MonsterScalingRules.RingTierIndex"/>）。缺省 0 = 十年（不限）；
        /// 只在必定技命中（<see cref="SkillGrantRules.FindFixed"/>）与 Reroll 补发
        /// （<see cref="SkillGrantRules.PlanRerollSupplement"/>）两处消费（单源判定
        /// <see cref="SkillGrantRules.MeetsMinYear"/>）；基线恒 0 ⇒ 505 基线零变化。
        /// </summary>
        public int MinYear = 0;
        /// <summary>随机权重：基线恒 1（= 均匀）；≤0 视为不参与随机抽取（D2 治理手段）。</summary>
        public float Weight = 1f;
        /// <summary>
        /// 定义引用哈希（M8-12b1）：自定义定义的 <see cref="SkillDefV3Hash"/> SHA256；
        /// 空串 = 基线条目（505 基线不带定义哈希 ⇒ 存档字节零变化）。
        /// </summary>
        public string DefHash = "";

        /// <summary>
        /// 变体组（机制补齐波批 2 · B2-1）：同武魂池内同组只授一条（`variant_group` 键的池侧镜像）。
        /// 空串 = 不分组（基线条目与缺省定义恒空 ⇒ 505 基线零变化）。
        /// 只做「授予这一刻的派生判据」（<see cref="SkillGrantRules.BlockedGroupsOf"/> 现算），
        /// **不进存档、不进 ZDO、不写进已学口径**——同组已授一条不算「已学」。
        /// </summary>
        public string VariantGroup = "";

        /// <summary>
        /// 共享引用武魂列表（机制补齐波批 2 · B2-2）：`wuhun_id` = <see cref="SkillDefV3Wire.SharedWuhunId"/> 的
        /// 共享定义在此列出引用它的武魂 id，池装配层按本列表把定义展开进每个引用武魂的池
        /// （<see cref="SkillCustomGrantRegistry.EntriesForWuhun"/>）。
        /// 缺省空 ⇒ 基线/普通自定义定义零变化；值域校验（未知 id / 重复 / 哨兵自引用）单源在 lint，
        /// 池侧只做「收 / 不收」判定，不另写第二份判据。
        /// </summary>
        public List<string> SharedFor = new List<string>();

        /// <summary>
        /// D26（2026-12-17）：定义的设计者角色 ID（<see cref="SkillDefV3.OwnerId"/> 的池侧镜像）。
        /// 空串 = 老定义/基线条目（全服共享）；非空 = 仅该角色能从抽签池获得（<see cref="SkillOwnerGrantRules"/>）。
        /// <see cref="CloneForWuhun"/> 用 MemberwiseClone 自动跟着拷，不会漏字段。
        /// </summary>
        public string OwnerId = "";

        /// <summary>
        /// 机制补齐波批 2 · B2-2：共享定义展开进某个具体武魂池时的副本（T1：落盘记录归宿主武魂）。
        /// 用 <see cref="object.MemberwiseClone"/> 而不是逐字段手抄——手抄必然在下次加字段时漏拷（R2 审察 m8）。
        /// 浅拷贝语义：<see cref="SharedFor"/> 等引用字段与原件共享，**副本只读**（池装配后没有任何写点；
        /// 将来若要写必须显式 new 一份再改）。
        /// </summary>
        public SkillGrantEntry CloneForWuhun(string wuhunId)
        {
            var copy = (SkillGrantEntry)MemberwiseClone();
            copy.WuhunId = wuhunId ?? "";
            return copy;
        }

        /// <summary>
        /// 目录条目 → 池条目（自定义定义带获取四字段：min_ring / fixed_ring / min_year / weight）；
        /// 基线条目固定传 `1 / 0 / 0 / 1f`（= 获取四字段缺省，505 基线逐位等价的前提）。
        /// <paramref name="variantGroup"/> 尾部可选（缺省空 = 不分组）：加尾部不给既有调用/用例添改动。
        /// </summary>
        public static SkillGrantEntry FromDefData(SkillDefData def, int minRing, int fixedRing, float weight, int minYear = 0, string variantGroup = "", List<string> sharedFor = null, string ownerId = "")
        {
            if (def == null) return null;
            return FromFields(def.SkillId, def.WuhunId, def.Type, def.School, def.Name, def.CsvSlot, minRing, fixedRing, weight, minYear, variantGroup, sharedFor, ownerId);
        }

        /// <summary>
        /// 字段 → 池条目（字段映射的唯一一份）：基线池用宿主 <c>SkillDef</c>（Unity 侧类型，不能进纯核心）
        /// 就直接调这条，避免两处各写一套同名映射。
        /// </summary>
        public static SkillGrantEntry FromFields(string skillId, string wuhunId, string type, string school, string name,
            int csvSlot, int minRing, int fixedRing, float weight, int minYear = 0, string variantGroup = "", List<string> sharedFor = null, string ownerId = "")
        {
            return new SkillGrantEntry
            {
                SkillId = skillId ?? "",
                WuhunId = wuhunId ?? "",
                Type = type ?? "",
                School = school ?? "",
                Name = name ?? "",
                CsvSlot = csvSlot,
                MinRing = minRing < 1 ? 1 : minRing,
                FixedRing = fixedRing < 0 ? 0 : fixedRing,
                // v3.2 第 4 步：脏数据拑制到合法 tier 区间（档数从词表单源派生，禁另写 0..5 字面量）；
                // lint 已拦越界，此处只防脏数据翻出池外。
                MinYear = minYear < 0 ? 0 : (minYear >= MonsterScalingRules.RingTierNames.Length ? MonsterScalingRules.RingTierNames.Length - 1 : minYear),
                Weight = weight,
                VariantGroup = variantGroup ?? "",
                // B2-2：拷一份（不别名调用方集合），缺省空 ⇒ 基线/普通自定义零变化。
                SharedFor = sharedFor == null ? new List<string>() : new List<string>(sharedFor),
                // D26：尾部可选（缺省空 = 基线条目/老定义共享语义）。
                OwnerId = ownerId ?? ""
            };
        }
    }

    /// <summary>
    /// 12 单 a 片：获取规则纯函数集（优先级：必定 &gt; 招牌 &gt; 随机）。
    /// 全部无副作用、不抛异常：非法输入或不可选情况一律返回空值，由宿主决定日志与提示。
    /// </summary>
    public static class SkillGrantRules
    {
        // 12b2 #1 单源：类型串只有一套真源 <see cref="SkillIdFormat.TypeActive"/> / <see cref="SkillIdFormat.TypePassive"/>。
        // 这里原本各写一份 "active"/"passive" 字面量，与 SkillIdFormat、宿主 SkillSystem 共三套，改动容易漏一处。

        /// <summary>
        /// 环序生效值：0（未吸收环就直授，如 `dd_learnskill`）按第 1 环算，
        /// 否则基线条目（MinRing=1）会被 min_ring 误过滤，505 基线就不可逐位等价了；
        /// 超过 9 按第 9 环算（定义层 lint 已拦超界值，这里只是不让脏数据翻出池外）。
        /// </summary>
        public static int EffectiveRingOrder(int ringOrder)
        {
            if (ringOrder < 1) return 1;
            if (ringOrder > SkillSlotRules.MaxSlots) return SkillSlotRules.MaxSlots;
            return ringOrder;
        }

        /// <summary>min_ring 过滤：只作用于随机池候选（D5：不作用于招牌强制与必定技）。</summary>
        public static bool AllowsRing(SkillGrantEntry entry, int ringOrder)
        {
            if (entry == null) return false;
            return entry.MinRing <= EffectiveRingOrder(ringOrder);
        }

        /// <summary>
        /// v3.2 第 4 步：min_year 判定单源（设计稿 §11 风险——必定技命中与 Reroll 补发两处都必须调本函数，
        /// 禁各写一套「年份档≥门槛」判定，防两处漂移）。
        /// 判据：该环年份的档位 tier ≥ entry.MinYear 才命中；年份不足 = A 严格错过（v3.1 拍板）。
        /// entry.MinYear ≤ 0（缺省十年=不限）恒真 ⇒ 基线/未设门槛条目零变化；
        /// 档位边界只消费 <see cref="MonsterScalingRules.RingTierIndex"/>（禁另写年份字面量）。
        /// 三入口年份缺省口径（各自 fail 方向不同，禁改成一个数「统一」——统一即破坏基线或门槛）：
        /// ① <see cref="FindFixed"/> 缺省 ringYear=0 = 十年档 fail-closed：直授命令无年份口径时，
        ///    MinYear &gt; 0 的条目一律严格错过（门槛朝最严方向生效）；
        /// ② <see cref="SkillGrantEntry.FromFields"/> 缺省 minYear=0 = 十年（不限）fail-open：
        ///    条目未设门槛即不设限（505 基线零变化的根）；
        /// ③ <see cref="PlanRerollSupplement"/> 的 ringYearOf=null = 旧调用口径 fail-open：
        ///    年份源未注入即不按年份过滤（显式 null 守卫短路，行为与旧版逐位一致）。
        /// </summary>
        public static bool MeetsMinYear(SkillGrantEntry entry, int ringYear)
        {
            if (entry == null) return false;
            if (entry.MinYear <= 0) return true;
            return MonsterScalingRules.RingTierIndex(Math.Max(0, ringYear)) >= entry.MinYear;
        }

        /// <summary>
        /// 必定技命中（D5：优先于招牌与随机）：返回 `fixed_ring == 当前环序` **且年份满足
        /// <see cref="MeetsMinYear"/>** 的条目，无命中返回 null。年份不足的条目 = 本环严格错过（不命中）。
        /// 同武魂同环应为 ≤1（编辑器 lint + 注册表 build 双层保证）；万一重了取池内第一个（顺序确定），
        /// 并将多余条数由 <paramref name="duplicates"/> 报出供宿主审计，绝不静默切换。
        /// <paramref name="ringYear"/> = 当前吸收环的年份（宿主吸环链传入）；缺省 0 = 十年档（直授命令无年份口径）。
        /// </summary>
        public static SkillGrantEntry FindFixed(IReadOnlyList<SkillGrantEntry> pool, int ringOrder, out int duplicates, int ringYear = 0)
        {
            duplicates = 0;
            // T5 / §1.3③：组互斥**不**作用于必定技（必定 = 作者显式直授，被组挡 = 静默违约），
            // 与 min_ring 同款既有口径（见 <see cref="AllowsRing"/> 注释）；作者面提示由单条 lint 黄
            // <see cref="SkillDefV3Lint.YVariantGroupFixedMember"/> 承担（组合合法性提示，不拦授予）。
            if (pool == null) return null;
            int ring = EffectiveRingOrder(ringOrder);
            SkillGrantEntry found = null;
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e == null || e.FixedRing != ring) continue;
                // v3.2 第 4 步：年份不足 = A 严格错过（单源判定，与 Reroll 补发同函数）
                if (!MeetsMinYear(e, ringYear)) continue;
                if (found == null) { found = e; continue; }
                duplicates++;
            }
            return found;
        }

        /// <summary>
        /// 招牌名额是否仍欠（D5「fixed_ring=1 的主动必定技优先于招牌，招牌顺延到下一随机主动位」）：
        /// 已学主动里只要有一个不是「必定技授予」的，招牌名额就算兼现过了；
        /// 全无主动、或主动清一色是必定技 ⇒ 仍欠。基线（无必定技）时等价于旧口径「还没有主动技能」。
        /// </summary>
        public static bool NeedsSignature(IEnumerable<string> learnedActiveSkillIds, ICollection<string> fixedSkillIds)
        {
            if (learnedActiveSkillIds == null) return true;
            foreach (var id in learnedActiveSkillIds)
            {
                // 身份不明的主动按「已兼现」保守处理：宁可不重复发招牌，也不能双发
                if (string.IsNullOrEmpty(id)) return false;
                if (fixedSkillIds == null || !fixedSkillIds.Contains(id)) return false;
            }
            return true;
        }

        /// <summary>
        /// 权重是否全为 1（→ 宿主走旧的均匀整数拨号 `Random.Range(0,n)`）：
        /// 这是 505/504 基线「抽签行为零变化」的开关，不是性能优化。
        /// </summary>
        public static bool IsUniformWeights(IReadOnlyList<SkillGrantEntry> candidates)
        {
            if (candidates == null) return true;
            for (int i = 0; i < candidates.Count; i++)
            {
                var e = candidates[i];
                if (e == null) continue;
                if (e.Weight != 1f) return false;
            }
            return true;
        }

        /// <summary>
        /// 加权抽取（D2：weight 缺省 1 = 均匀）：<paramref name="roll01"/> = 宿主 `Random.value`（[0,1)）。
        /// 权重 ≤0 的条目不参与；**全部 ≤0 时返回 -1（无可选）**——weight=0 是服主的「永不随机抽到」声明，
        /// 不能退回均匀把它抽出来。默认权重（全 1）时与均匀整数拨号分布一致。
        /// 返回候选下标（-1 = 无可选）；调用方必须先判 -1。
        /// </summary>
        public static int PickWeightedIndex(IReadOnlyList<SkillGrantEntry> candidates, float roll01)
        {
            if (candidates == null || candidates.Count == 0) return -1;
            float total = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                var e = candidates[i];
                if (e == null || e.Weight <= 0f) continue;
                total += e.Weight;
            }
            if (total <= 0f) return -1;
            float r = roll01 * total;
            if (r < 0f) r = 0f;
            float acc = 0f;
            int last = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                var e = candidates[i];
                if (e == null || e.Weight <= 0f) continue;
                acc += e.Weight;
                last = i;
                if (r < acc) return i;
            }
            return last >= 0 ? last : 0;
        }

        /// <summary>
        /// 变体组互斥的单源谓词（批 2 · B2-1）：条目属「已被占用的组」即不可选。
        /// 组名作用域 = **单个武魂池**（跨武魂同名字互不影响）；组空 / 集合 null 恒不拦（505 基线全短路）。
        /// 宿主侧<b>禁</b>直接调本函数（只经 <see cref="BlockedGroupsOf"/> 派生集合）：判据只此一份。
        /// </summary>
        public static bool InBlockedGroup(SkillGrantEntry e, ISet<string> blockedGroups)
        {
            return blockedGroups != null && e != null && !string.IsNullOrEmpty(e.VariantGroup)
                && blockedGroups.Contains(e.VariantGroup);
        }

        /// <summary>
        /// 随机池可选判据（**唯一一份**，三层回退 + 招牌四处共用）：已学先判（与旧顺序一致，保留重名诊断），再判组互斥。
        /// 禁在任一层再写一份「已学 + 组」组合判定——任何一处漏改都会在该层把同组兄弟捡回来。
        /// </summary>
        private static bool Selectable(SkillGrantEntry e, Func<SkillGrantEntry, bool> isLearned, ISet<string> blockedGroups)
        {
            return !Learned(isLearned, e) && !InBlockedGroup(e, blockedGroups);
        }

        /// <summary>
        /// 组占用派生（B1 修法）：**不按 skill_id 回查池条目**，而是遍历池条目走已学同一判据
        /// <see cref="SkillLearnedGate.Classify"/>——「id 优先、名字/改名别名兜底」与本项目已学门一口径。
        /// 为何必须走 Classify：定义改 id 保名是受支持的迁移动作，旧档也可能只存名字；
        /// 若只按 id 回查，已学门挡了 A、组派生却认不出 A ⇒ 同组兄弟 B 照发（同组双授）。
        /// 定义被删仍天然 fail-open：那条定义不在池里，Classify 根本没机会跑（不伪造成「已学」）。
        /// 零存档 / 零 ZDO：组占用是**每次授予现算的派生量**，换魂/删定义时天然自愈。
        /// </summary>
        public static HashSet<string> BlockedGroupsOf(IReadOnlyList<SkillGrantEntry> pool, IList<LearnedSkillKey> learnedKeys)
        {
            var blocked = new HashSet<string>(StringComparer.Ordinal);
            if (pool == null || learnedKeys == null) return blocked;
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e == null || string.IsNullOrEmpty(e.VariantGroup)) continue;
                if (SkillLearnedGate.Classify(e, learnedKeys) != LearnedGateOutcome.New) blocked.Add(e.VariantGroup);
            }
            return blocked;
        }

        /// <summary>
        /// 随机候选（SkillSystem.cs 旧算法的**逐位等价**实现）：类型 → 系别 → 未学 + 12a 的 min_ring。
        /// 候选顺序保持池内原序（基线在前、自定义追加在后），拾取口径由调用方定（均匀整数 / 加权）。
        /// 三层回退（系别 → 同类型 → 任意）与旧代码逐层一致；min_ring 在三层都生效
        /// （否则回退层会把被 min_ring 挡住的自定义技又捡回来，min_ring 形同虚设）。
        /// 招牌强制不受 min_ring/系别过滤（D5：min_ring 不作用于招牌与必定技）；
        /// **但招牌受变体组互斥过滤**（T4：招牌只是“优先发 slot1”，不是“绕过互斥”的许可证）。
        /// 组过滤与已学过滤同源（<see cref="Selectable"/>）：四处扫描全部接入，禁单层特例。
        /// </summary>
        /// <param name="isLearned">已学过滤（含旧名别名归一；宿主注入，null 视为全部未学）。</param>
        /// <param name="signatureOwed">招牌名额是否仍欠（见 <see cref="NeedsSignature"/>）；true 且要主动时强制招牌。</param>
        /// <param name="blockedGroups">已占用组集合（见 <see cref="BlockedGroupsOf"/>）；null = 不分组（旧调用口径逐位等价）。</param>
        public static List<SkillGrantEntry> BuildRandomCandidates(
            IReadOnlyList<SkillGrantEntry> pool,
            bool wantActive,
            string school,
            Func<SkillGrantEntry, bool> isLearned,
            int ringOrder,
            bool signatureOwed,
            ISet<string> blockedGroups = null)
        {
            var candidates = new List<SkillGrantEntry>();
            if (pool == null) return candidates;
            string wantType = wantActive ? SkillIdFormat.TypeActive : SkillIdFormat.TypePassive;

            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d == null) continue;
                if (d.Type != wantType) continue;
                if (d.School != school && d.School != "") continue;
                if (!AllowsRing(d, ringOrder)) continue;
                if (!Selectable(d, isLearned, blockedGroups)) continue;
                candidates.Add(d);
            }
            // 招牌技能：招牌名额仍欠时直接给技能表槽位 1 的专属技能（不受系别筛选影响）
            if (wantActive && signatureOwed)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d == null || d.Type != SkillIdFormat.TypeActive || d.CsvSlot != 1) continue;
                    if (!Selectable(d, isLearned, blockedGroups)) continue;
                    candidates.Clear();
                    candidates.Add(d);
                    break;
                }
            }
            if (candidates.Count == 0)
            {
                // 系别没匹配到：先按同类型兜底（忽略系别），再退到另一类型
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d == null || d.Type != wantType) continue;
                    if (!AllowsRing(d, ringOrder)) continue;
                    if (!Selectable(d, isLearned, blockedGroups)) continue;
                    candidates.Add(d);
                }
            }
            if (candidates.Count == 0)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d == null) continue;
                    if (!AllowsRing(d, ringOrder)) continue;
                    if (!Selectable(d, isLearned, blockedGroups)) continue;
                    candidates.Add(d);
                }
            }
            return candidates;
        }

        /// <summary>
        /// D1：Reroll（保留环）后的**确定性**补发计划 —— 随机池不补抽。
        /// 1) 必定技：`1 ≤ fixed_ring ≤ 当前环数` **且年份满足 <see cref="MeetsMinYear"/>** 的启用定义
        ///    按（环序, SkillId）升序逐个补（年份不足 = A 严格错过，单源判定与 FindFixed 同函数）；
        /// 2) 招牌：补完必定技后招牌名额仍欠且还有空位，则补池内第一个未学的 `CsvSlot==1` 主动（首主动规则）；
        /// 3) 名额按 <paramref name="freeSlots"/> 截断（D4：9 位满不发环照记，不挤占已有技能）。
        /// 换魂全清（环也清了）不调用本函数 —— 无环可挂，见 spec §10 D1/拍板⑥。
        /// </summary>
        /// <param name="ringYearOf">环序→该环年份（宿主注入 <c>RingYearAt</c>）；null = 未注入年份源
        /// （旧调用口径：不按年份过滤 ⇒ min_year 不拦截，行为与旧版逐位一致）。</param>
        /// <param name="blockedGroups">已占用组集合（<see cref="BlockedGroupsOf"/>）：
        /// 计划内**累积**——必定技不受组互斥但占组（T5），因此先收的必定技会把同组招牌挡掉（T6）；
        /// null = 不分组（旧调用口径逐位等价）。</param>
        public static List<SkillGrantEntry> PlanRerollSupplement(
            IReadOnlyList<SkillGrantEntry> pool,
            int ringCount,
            int freeSlots,
            Func<SkillGrantEntry, bool> isLearned,
            IEnumerable<string> learnedActiveSkillIds,
            ICollection<string> fixedSkillIds,
            ICollection<string> diagnostics = null,
            Func<int, int> ringYearOf = null,
            ISet<string> blockedGroups = null)
        {
            var plan = new List<SkillGrantEntry>();
            if (pool == null || freeSlots <= 0) return plan;
            int ring = EffectiveRingOrder(ringCount);
            // 计划内组累积用副本：不动调用方集合（调用方还要拿去判其它事），null 保持 null（旧口径短路）
            var blocked = blockedGroups == null ? null : new HashSet<string>(blockedGroups, StringComparer.Ordinal);

            var fixedList = new List<SkillGrantEntry>();
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e == null || e.FixedRing < 1 || e.FixedRing > ring) continue;
                // v3.2 第 4 步：按该环年份判 min_year（单源判定与 FindFixed 同函数，防两处各写）；
                // 年份源未注入（null）= 旧调用口径 = 不限（fail-open：显式 null 守卫短路，禁写 int.MaxValue 假年份）。
                if (ringYearOf != null && !MeetsMinYear(e, ringYearOf(e.FixedRing))) continue;
                fixedList.Add(e);
            }
            // 确定性排序：先按环序，再按 SkillId 序（避免依赖定义库/字典遍历顺序）
            fixedList.Sort(delegate (SkillGrantEntry a, SkillGrantEntry b)
            {
                int c = a.FixedRing.CompareTo(b.FixedRing);
                if (c != 0) return c;
                return string.CompareOrdinal(a.SkillId ?? "", b.SkillId ?? "");
            });

            var activeIds = new List<string>();
            if (learnedActiveSkillIds != null)
            {
                foreach (var id in learnedActiveSkillIds) activeIds.Add(id);
            }
            for (int i = 0; i < fixedList.Count && plan.Count < freeSlots; i++)
            {
                var e = fixedList[i];
                if (Learned(isLearned, e)) continue;
                if (ContainsSameSkill(plan, e)) continue;
                NoteDuplicateName(plan, e, diagnostics);
                plan.Add(e);
                // T5/T6：必定技**不**受组互斥过滤（作者显式直授），但它占组——后续同组招牌不得再收
                if (blocked != null && !string.IsNullOrEmpty(e.VariantGroup)) blocked.Add(e.VariantGroup);
                if (e.Type == SkillIdFormat.TypeActive) activeIds.Add(e.SkillId ?? "");
            }

            if (plan.Count < freeSlots && NeedsSignature(activeIds, fixedSkillIds))
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var e = pool[i];
                    if (e == null || e.Type != SkillIdFormat.TypeActive || e.CsvSlot != 1) continue;
                    if (!Selectable(e, isLearned, blocked)) continue;
                    if (ContainsSameSkill(plan, e)) continue;
                    NoteDuplicateName(plan, e, diagnostics);
                    plan.Add(e);
                    break;
                }
            }
            return plan;
        }

        private static bool Learned(Func<SkillGrantEntry, bool> isLearned, SkillGrantEntry entry)
        {
            return isLearned != null && entry != null && isLearned(entry);
        }

        /// <summary>
        /// 12b1 #6 身份键统一：去重按 <c>skill_id</c>（技能的唯一身份），不再按名字。
        /// 只有两边都没 id 时才退回名字（手写/旧测试数据）。理由：同名不同 id 是两条不同定义，
        /// 按名字去重会把后一个静默丢掉（补发时少发魂技且无任何痕迹）。
        /// </summary>
        private static bool ContainsSameSkill(List<SkillGrantEntry> list, SkillGrantEntry entry)
        {
            if (list == null || entry == null) return false;
            string id = entry.SkillId ?? "";
            for (int i = 0; i < list.Count; i++)
            {
                var other = list[i];
                if (other == null) continue;
                string otherId = other.SkillId ?? "";
                if (id.Length > 0)
                {
                    if (string.Equals(otherId, id, StringComparison.Ordinal)) return true;
                    continue;
                }
                if (otherId.Length == 0 && string.Equals(other.Name ?? "", entry.Name ?? "", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 12b1 #6：同名不同 id 两个都补（不静默丢），但必须留一条人话诊断 ——
        /// HUD/角色页只显示名字，同名两条玩家分不清，服主该改名。
        /// </summary>
        private static void NoteDuplicateName(List<SkillGrantEntry> plan, SkillGrantEntry entry, ICollection<string> diagnostics)
        {
            if (diagnostics == null || entry == null) return;
            string name = entry.Name ?? "";
            if (name.Length == 0) return;
            for (int i = 0; i < plan.Count; i++)
            {
                var other = plan[i];
                if (other == null || !string.Equals(other.Name ?? "", name, StringComparison.Ordinal)) continue;
                if (string.Equals(other.SkillId ?? "", entry.SkillId ?? "", StringComparison.Ordinal)) continue;
                diagnostics.Add("补发魂技「" + name + "」重名（skill_id「" + (other.SkillId ?? "") + "」与「"
                    + (entry.SkillId ?? "") + "」）：两条都会补发，但界面只显示名字，建议改名区分");
                return;
            }
        }
    }

    /// <summary>
    /// 12b2 观察 B（gate-12b1）：「已学门」的身份键。
    /// 旧实现只按名字判已学（<c>HasSkill</c>），同名不同 skill_id 的自定义定义会被静默跳过；
    /// 本类型把「已学判定」收口成一处可测的纯函数：id 优先（与 12b1 #6 同口径），名字/改名别名兜底。
    /// </summary>
    public sealed class LearnedSkillKey
    {
        public string SkillId = "";
        public string Name = "";
        /// <summary>改名别名归一后的名字（宿主用 <c>Aliases</c> 解好后填入；空 = 无别名）。</summary>
        public string AliasName = "";
    }

    /// <summary>已学门的判定结果。</summary>
    public enum LearnedGateOutcome
    {
        /// <summary>没学过：可授予。</summary>
        New = 0,
        /// <summary>按 skill_id 判已学（身份键，同一条记录）。</summary>
        LearnedById = 1,
        /// <summary>按名字/别名判已学，且身份键一致（旧档无 id 或 id 相同）。</summary>
        LearnedByName = 2,
        /// <summary>名字命中但 skill_id 不同 ⇒ 已学门会跳过，需要一条人话诊断（不得静默）。</summary>
        LearnedByNameDifferentId = 3
    }

    /// <summary>
    /// 12b2 观察 B：已学门判定（纯函数，零副作用）。
    /// 调用方拿到 <see cref="LearnedGateOutcome.LearnedByNameDifferentId"/> 时应输出一条去重诊断：
    /// 名字撞了、身份不同，所以本环不授——而不是让定义无声消失。
    /// </summary>
    public static class SkillLearnedGate
    {
        public static LearnedGateOutcome Classify(SkillGrantEntry entry, IList<LearnedSkillKey> learned)
        {
            if (entry == null) return LearnedGateOutcome.New;
            string id = entry.SkillId ?? "";

            // 1) 身份键优先：skill_id 相等就是同一条（与 12b1 #6 的去重口径一致）
            if (learned != null && id.Length > 0)
            {
                for (int i = 0; i < learned.Count; i++)
                {
                    var k = learned[i];
                    if (k != null && string.Equals(k.SkillId ?? "", id, StringComparison.Ordinal)) return LearnedGateOutcome.LearnedById;
                }
            }

            // 2) 名字兜底（旧存档没写 id / 改名别名归一）：命中后看身份键是否一致
            string name = entry.Name ?? "";
            if (learned == null || name.Length == 0) return LearnedGateOutcome.New;
            for (int i = 0; i < learned.Count; i++)
            {
                var k = learned[i];
                if (k == null) continue;
                bool hit = string.Equals(k.Name ?? "", name, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(k.AliasName) && string.Equals(k.AliasName, name, StringComparison.Ordinal));
                if (!hit) continue;
                bool sameId = id.Length == 0 || (k.SkillId ?? "").Length == 0
                    || string.Equals(k.SkillId ?? "", id, StringComparison.Ordinal);
                return sameId ? LearnedGateOutcome.LearnedByName : LearnedGateOutcome.LearnedByNameDifferentId;
            }
            return LearnedGateOutcome.New;
        }
    }

    /// <summary>自定义定义入池结果：可入池条目 + 人话诊断（宿主负责 LogWarning，禁止静默丢定义）。</summary>
    public sealed class SkillCustomRegistryResult
    {
        public readonly List<SkillGrantEntry> Entries = new List<SkillGrantEntry>();
        /// <summary>被拦下的定义逐条说明（含 skill_id / 原因 / lint 规则码）；空 = 全入池。</summary>
        public readonly List<string> Diagnostics = new List<string>();
        /// <summary>被拦下的定义条数（含被 lint 红、被动词条、同环重复、降型失败等）。</summary>
        public int SkippedCount;
        /// <summary>服主有意「仅直授」（acquire_mode=manual）而不进随机池的条数（不算异常，不报警）。</summary>
        public int ManualCount;
        /// <summary>入池定义的 lint 黄条数（可存但可过强/待消费；12a 只统计不拦）。</summary>
        public int YellowCount;
        /// <summary>
        /// M8-12b1：降型后的 <see cref="ActiveSkillRowV2"/> 行（与 <see cref="Entries"/> 同批、排除被拒条目），
        /// 供定义库加载点注册执行计划（G1）。不在此处编译计划：编译归 <see cref="SkillCustomPlanRegistry"/>。
        /// </summary>
        public readonly List<ActiveSkillRowV2> Plans = new List<ActiveSkillRowV2>();
        /// <summary>
        /// M8-12c（G44 修正 P1-1）：与 <see cref="Plans"/> 同序的 <see cref="SkillRuntimeExtras"/>（每项对应 Plans 同下标行；
        /// 配对不到时填 null 保持对齐）。供执行计划注册走 4 参 TryCompile，让 G44 slot_replace / G46 环境等
        /// 17 列之外的字段真正进运行时（此前 3 参把 extras 丢在门外，解析了却不消费）。
        /// </summary>
        public readonly List<SkillRuntimeExtras> Extras = new List<SkillRuntimeExtras>();
        /// <summary>
        /// 12b2 G5：已入池定义 → 显示条目（名字/流派/描述/冷却/耗魂）。
        /// 与 <see cref="Entries"/> 同一批 id（被拒条目不会被显示成“学得到的技”）；宿主登记到 <see cref="SkillCatalog.RegisterCustomDefs"/>。
        /// </summary>
        public readonly List<SkillDefData> DisplayDefs = new List<SkillDefData>();

        /// <summary>
        /// 被动入池波 · S2：效果型被动（`passive_effects` 非空）的合成行，供宿主
        /// <c>PassiveRuntime.RegisterCustomDefRows</c> 登记进被动行表（与 link-only 壳行
        /// <see cref="SkillCustomRegistryResult.PassiveRows"/> 同构、同批、同一张行表）。
        /// </summary>
        public readonly List<PassiveSkillRowV2> PassiveRows = new List<PassiveSkillRowV2>();

        /// <summary>
        /// 被动入池波 · S2：与 <see cref="PassiveRows"/> 同序的被动抽签条目（宿主 <c>CustomEntriesOf</c> 并入池）。
        /// **刻意不并进 <see cref="Entries"/>**：那个集合会填宿主 <c>s_customSkillIds</c>，主动侧的
        /// 「定义失踪审计 / 精确计划查询 / 预算额度闸」就会把被动当主动自定义技（假告警）。
        /// </summary>
        public readonly List<SkillGrantEntry> PassiveEntries = new List<SkillGrantEntry>();
    }

    /// <summary>
    /// 12 单 a 片：自定义定义 → 抽签池条目（注册表注入的纯核心段）。
    /// 链路：SkillDefV3 →（降型）ActiveSkillRowV2 → <see cref="SkillCatalog.CreateFromV2Rows"/>，
    /// 与基线 505 行共用同一套列偏移/命名归一，不另写一套映射。
    /// 关键口径：
    /// - `enabled=false` 不进池（服主禁用，不报警）；
    /// - lint 红（如 delivery 缺必需键）→ 跳过且出诊断（N1：存量坏件不静默消失）；
    /// - `fixed_ring=7` 拒收（第 7 环真身，拍板④）；同武魂同环 ≥2 必定技只收第一个（编辑器 lint 仍是第一道防线）；
    /// - 自定义技只挂到自己的 wuhun_id，空 fallback 表 ⇒ 永远不参与 B18-B28 老池回退（spec §8.1）。
    /// </summary>
    public static class SkillCustomGrantRegistry
    {
        private static readonly IReadOnlyDictionary<string, string> s_noFallback =
            new Dictionary<string, string>(StringComparer.Ordinal);

        public static SkillCustomRegistryResult Build(IEnumerable<SkillDefV3> defs, SkillDefLintOptions lintOptions = null)
        {
            var result = new SkillCustomRegistryResult();
            if (defs == null) return result;
            // 一次枚举器物化：后面还要按 id 回查原始定义（显示条目），IEnumerable 可能只可枚举一次
            var defList = defs as IList<SkillDefV3> ?? new List<SkillDefV3>(defs);
            // 12b2 范围 7：注册表门与工坊保存用同一套「自定义库口径」（含基线形态 id 判红）；
            // 调用方显式传 options 时尊重调用方（仅供 xUnit 注入预算阈值）。
            // M8-14 P1-4：缺省回落改读治理运行期限（SkillGovernanceRules.RuntimeLimits，宿主 Limits() 同步）——
            // 入池门与写门/编辑器同源同值（服主调 cfg 后写门放行 = 入池也放行，不再出现「写了进不去」）。
            lintOptions = lintOptions ?? SkillGovernanceRules.LintOptions(
                SkillGovernanceRules.RuntimeLimits, requireCustomSkillIdShape: true);

            var rows = new List<ActiveSkillRowV2>();
            var rowsById = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            var extrasById = new Dictionary<string, SkillRuntimeExtras>(StringComparer.Ordinal);
            var acquire = new Dictionary<string, SkillAcquireRequest>(StringComparer.Ordinal);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenFixed = new Dictionary<string, string>(StringComparer.Ordinal); // "wuhun|ring" → 已占用的 skill_id

            foreach (var def in defList)
            {
                if (def == null) continue;
                string id = def.SkillId ?? "";
                if (string.IsNullOrEmpty(id))
                {
                    Reject(result, "(无 skill_id 的定义)", "skill_id 为空，无法被引用或同步");
                    continue;
                }
                if (!def.Enabled) continue; // 服主有意停用：不进池，不算异常
                if (string.IsNullOrEmpty(def.WuhunId))
                {
                    Reject(result, id, "wuhun_id 为空，无法挂到任何武魂池");
                    continue;
                }
                if (def.Kind != SkillDefKind.Active)
                {
                    // ② 效果型被动（passive_effects 非空）：走被动入池通道（被动入池波 S2）——
                    //    lint 单条门之后进 PassiveRows/PassiveEntries，**不进** Entries（见下方 AcceptEffectPassive 注释）。
                    if (PassiveDefRows.HasEffects(def))
                    {
                        AcceptEffectPassive(def, id, lintOptions, result, seenIds, seenFixed);
                        continue;
                    }
                    // ③ 其余：既无效果载荷也无联动 ⇒ 入库后玩家无感，必须显式拒收（不静默）。
                    Reject(result, id, PassiveNoPayloadDiagnostic(def));
                    continue;
                }
                // 拍板④：第 7 环固定给武魂真身（lint 也会报红，这里是注册表侧的第一道门）
                if (def.FixedRing == SkillSlotRules.TrueBodySlot)
                {
                    Reject(result, id, "fixed_ring=" + SkillSlotRules.TrueBodySlot + " 已保留给武魂真身（零随机），必定技不能占用");
                    continue;
                }
                // spec §5.1：manual = 仅服主直授（12a 不做直授通道，归 02/15）⇒ 不进随机池
                if (def.AcquireMode == SkillDefAcquireMode.Manual)
                {
                    result.ManualCount++;
                    if (def.FixedRing >= 1 && def.FixedRing <= SkillSlotRules.MaxSlots)
                        Reject(result, id, "acquire_mode=manual 与 fixed_ring=" + def.FixedRing + " 同时配置，按 manual 处理（仅服主直授，不进随机池）");
                    continue;
                }
                // acquire_mode=fixed 却没配环序：无法到环必给，也不该静默当普通随机技
                if (def.AcquireMode == SkillDefAcquireMode.Fixed && def.FixedRing == 0)
                {
                    Reject(result, id, "acquire_mode=fixed 但 fixed_ring=0（没配到第几环必给），未进池；请补 fixed_ring 或改回 random");
                    continue;
                }
                // N1 承接：存量旧定义 delivery 坏件不再静默消失（红则跳过 + 人话诊断）
                var report = SkillDefV3Lint.LintSingle(def, lintOptions);
                if (!report.CanSave)
                {
                    Reject(result, id, "lint 红：" + DescribeIssues(report));
                    continue;
                }
                result.YellowCount += report.YellowCount;
                if (!TryReserveFixedRing(def, id, result, seenFixed)) continue;
                if (!TryReserveSkillId(id, result, seenIds)) continue;
                ActiveSkillRowV2 row;
                SkillRuntimeExtras extras;
                string error;
                // M8-12c（P1-1）：降型走 4 参重载，同批捕获 17 列之外的顶层字段（G44 slot_replace 等），
                // 让执行计划注册能用 4 参 TryCompile 把 extras 接进运行时（3 参路径 Extras 恒 null ⇒ 永不触发）。
                if (!SkillDefV3Downcast.ToActiveRowV2(def, out row, out extras, out error))
                {
                    Reject(result, id, "降型 ActiveSkillRowV2 失败：" + (error ?? ""));
                    continue;
                }
                rows.Add(row);
                rowsById[id] = row;
                extrasById[id] = extras;
                // M8-12b1：获取四字段 + 定义哈希一起带回（哈希在授予时落进存档第 11 列）；
                // v3.2 第 4 步：min_year 随池条目进获取判定（缺省 0=十年不限）。
                acquire[id] = new SkillAcquireRequest(def.MinRing, def.FixedRing < 0 ? 0 : def.FixedRing, def.Weight,
                    ComputeDefHash(def), def.MinYear, def.VariantGroup, def.SharedFor, def.OwnerId);
            }

            // ---- B2-1/B2 修复：库级一致性门（唯一必跑的全库面）----
            // 为何在这里：面板 4 处 LintForEdit 全传 siblingDefs=null ⇒ LintSet 永远只看单条，
            // 跨定义判据在编辑器侧等于死码；入池是定义**真能用**的唯一通道，库级判据必须在这里跑一次。
            // 红 ⇒ 拒收该成员（组内冲突保留库内首个、拒收后续：确定性，禁静默）；黄 ⇒ 只计数 + 人话诊断，不拦。
            // 插点：rows 循环之后、CreateFromV2Rows 之前（此时 rows/acquire/rowsById/extrasById 四张旁表都齐了）。
            ApplyLibraryLint(defList, rows, rowsById, extrasById, acquire, result, result.PassiveRows, result.PassiveEntries);

            if (rows.Count == 0 && result.PassiveRows.Count == 0) return result;

            // 与基线同一条归一化链路（列偏移/命名口径只此一处）；空 fallback 表 ⇒ 自定义技不参与老池回退
            if (rows.Count > 0)
            {
                var catalog = SkillCatalog.CreateFromV2Rows(rows, null, null, null, s_noFallback);
                BindAcquireRecords(catalog.Definitions, acquire, rowsById, result, extrasById);
            }
            CollectDisplayDefs(defList, result);
            return result;
        }

        /// <summary>
        /// 被动入池波 · S2：效果型被动定义 → 被动行 + 被动抽签条目（规格 passive-pool-spec §2.3 A 分支②）。
        /// <para>顺序铁律：壳通道早退（①）→ **本方法内**先结构面（passive_link 冲突 / fixed_ring=7 / manual / fixed 无环）
        /// → lint 单条门 → 同环/同 id 去重 → 翻译。lint 单条门排在本分支内“与主动同一条门”，红 ⇒ 拒收 + 规则码。</para>
        /// <para>为何 **不** 并进 <c>Entries</c>：那个集合会填宿主 <c>s_customSkillIds</c>，被当成主动会刷假告警；
        /// 被动自己的“接受面”是 <see cref="SkillCustomRegistryResult.PassiveRows"/> 的 id 集合。
        /// 同样地：**严禁**拿 <c>built.Plans</c> / <c>acceptedSkillIds</c> 过滤被动（Plans 只有主动有 plan ⇒ 恒空）。</para>
        /// </summary>
        private static void AcceptEffectPassive(SkillDefV3 def, string id, SkillDefLintOptions lintOptions,
            SkillCustomRegistryResult result, HashSet<string> seenIds, Dictionary<string, string> seenFixed)
        {
            // fixed_ring=7（与主动同一门，拍板④）
            if (def.FixedRing == SkillSlotRules.TrueBodySlot)
            {
                Reject(result, id, "fixed_ring=" + SkillSlotRules.TrueBodySlot + " 已保留给武魂真身（零随机），必定被动不能占用");
                return;
            }
            // 仅直授（与主动同口径：也算进池但不进随机池）
            if (def.AcquireMode == SkillDefAcquireMode.Manual)
            {
                result.ManualCount++;
                if (def.FixedRing >= 1 && def.FixedRing <= SkillSlotRules.MaxSlots)
                    Reject(result, id, "acquire_mode=manual 与 fixed_ring=" + def.FixedRing + " 同时配置，按 manual 处理（仅服主直授，不进随机池）");
                return;
            }
            if (def.AcquireMode == SkillDefAcquireMode.Fixed && def.FixedRing == 0)
            {
                Reject(result, id, "acquire_mode=fixed 但 fixed_ring=0（没配到第几环必给），未进池；请补 fixed_ring 或改回 random");
                return;
            }
            // lint 单条门（与主动同一条）：黄 ⇒ 只计数；红 ⇒ 拒收 + 规则码
            var report = SkillDefV3Lint.LintSingle(def, lintOptions);
            if (!report.CanSave)
            {
                Reject(result, id, "lint 红：" + DescribeIssues(report) + PassiveWriteCapUpgradeHint(report));
                return;
            }
            result.YellowCount += report.YellowCount;
            if (!TryReserveFixedRing(def, id, result, seenFixed)) return;
            if (!TryReserveSkillId(id, result, seenIds)) return;

            PassiveSkillRowV2 row;
            string error;
            if (!PassiveDefRows.TryBuild(def, out row, out error))
            {
                Reject(result, id, "被动翻译失败：" + (error ?? ""));
                return;
            }
            result.PassiveRows.Add(row);
            // 获取四字段与主动同源（FromFields 是字段映射的唯一一份）；DefHash 刻意不填：被动没有执行计划，
            // 存档里也不需要定义哈希来寻址（与 link-only 壳条目同口径）。
            result.PassiveEntries.Add(SkillGrantEntry.FromFields(
                id, (def.WuhunId ?? "").Trim(), SkillIdFormat.TypePassive, def.School, def.Name, def.Slot,
                def.MinRing, def.FixedRing, def.Weight, def.MinYear, def.VariantGroup ?? "", null, def.OwnerId));
        }

        /// <summary>
        /// 被动入池波 · S2：被动“既无效果载荷也无联动”的拒收文案（规格 §2.2 E3：人话，禁静默）。
        /// 只写了条件/标签也算“无效果”：`scope_tag` 修饰的三个槽位也要先有 `passive_effects` 里的数值才有东西可乘。
        /// </summary>
        private static string PassiveNoPayloadDiagnostic(SkillDefV3 def)
        {
            const string head = "被动词条既无 passive_effects（效果载荷）也无 passive_link（联动）：入库后玩家无感，未进抽签池";
            if (PassiveDefParamRules.HasContainer(def))
            {
                return head + "；当前只写了 passive_condition/scope_tag，没有 passive_effects 就没有数值可落 34 槽";
            }
            return head + "；请补 passive_effects（如 hp_regen=2）或改走 passive_link 联动";
        }

        /// <summary>
        /// 同武魂同环必定技唯一（主动/被动同一条）——保留库内首个，拒收后续；返回 false 表示已拒收。
        /// 报文与 12a 逐字一致（既有用例锚定）。
        /// </summary>
        private static bool TryReserveFixedRing(SkillDefV3 def, string id, SkillCustomRegistryResult result,
            Dictionary<string, string> seenFixed)
        {
            if (def.FixedRing < 1 || def.FixedRing > SkillSlotRules.MaxSlots) return true;
            // D26：同环唯一键按 owner 分域（空 owner 前缀仍是 "" ⇒ 老定义/内置行为零变化）；
            // 否则队友复制同一 W01 第 1 环必定技会被拒。
            string key = (def.OwnerId ?? "") + "|" + def.WuhunId + "|" + def.FixedRing.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string prior;
            if (seenFixed.TryGetValue(key, out prior))
            {
                Reject(result, id, "武魂「" + def.WuhunId + "」第 " + def.FixedRing + " 环已由「" + prior + "」必定授予（同环只收 1 个）");
                return false;
            }
            seenFixed[key] = id;
            return true;
        }

        /// <summary>同 skill_id 只收库内第一份（主动/被动同一张 id 账）；返回 false 表示已拒收。</summary>
        private static bool TryReserveSkillId(string id, SkillCustomRegistryResult result, HashSet<string> seenIds)
        {
            if (seenIds.Add(id)) return true;
            Reject(result, id, "skill_id 重复，只收定义库里的第一份");
            return false;
        }

        /// <summary>
        /// 12b2 G5：把“已入池”的定义转成显示条目（名字/流派/描述/冷却/耗魂）。
        /// 只收 <see cref="SkillCustomRegistryResult.Entries"/> / <see cref="SkillCustomRegistryResult.PassiveEntries"/>
        /// 里的 id ⇒ 显示层与抽签层同源；描述在这里现场按 <c>desc_auto</c> 生成，手写 JSON 的陈旧 display_desc 不会盖住自动描述。
        /// 被动为何也要登记：已学被动会走 <c>SkillCatalog.Resolve</c>，显示目录里没有它就会被判成“定义已不在定义库”
        /// 而刷假告警（<c>SkillSystem.AuditMissingCustomDefinitionOnResolve</c>）——与 12b2 给主动登记的理由同源。
        /// </summary>
        private static void CollectDisplayDefs(IList<SkillDefV3> defs, SkillCustomRegistryResult result)
        {
            if (defs == null || result == null) return;
            if (result.Entries.Count == 0 && result.PassiveEntries.Count == 0) return;
            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (!byId.ContainsKey(def.SkillId)) byId[def.SkillId] = def;
            }
            CollectDisplayDefsFrom(result.Entries, byId, result);
            CollectDisplayDefsFrom(result.PassiveEntries, byId, result);
        }

        private static void CollectDisplayDefsFrom(List<SkillGrantEntry> entries,
            Dictionary<string, SkillDefV3> byId, SkillCustomRegistryResult result)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                SkillDefV3 src;
                if (e == null || string.IsNullOrEmpty(e.SkillId) || !byId.TryGetValue(e.SkillId, out src)) continue;
                var data = SkillCatalog.CreateCustomDefData(src);
                if (data != null) result.DisplayDefs.Add(data);
            }
        }

        /// <summary>
        /// B2-1/B2 修复：库级 lint 的入池门（<see cref="SkillDefV3Lint.LintLibrary"/> 的消费端，全仓唯一一处）。
        /// 红 ⇒ 从 rows/acquire/rowsById/extrasById 移除该 skill_id 并 Reject（人话诊断，含规则码）；
        /// 黄 ⇒ YellowCount + Diagnostics（不进 SkippedCount、不拦入池）。
        /// 「只移除真正在池里的 id」是刻意口径：定义若已被前面某道门拒收（link 壳早退 / lint 单条红 / 同环重复），
        /// 这里再补一条拒收 = 假拒收 + SkippedCount 重复计数，作者会看到一个池外定义被报两次。
        /// </summary>
        private static void ApplyLibraryLint(IList<SkillDefV3> defList, List<ActiveSkillRowV2> rows,
            Dictionary<string, ActiveSkillRowV2> rowsById, Dictionary<string, SkillRuntimeExtras> extrasById,
            Dictionary<string, SkillAcquireRequest> acquire, SkillCustomRegistryResult result,
            List<PassiveSkillRowV2> passiveRows, List<SkillGrantEntry> passiveEntries)
        {
            if (defList == null || result == null) return;
            // LintLibrary 按规格签 IReadOnlyList；本层 defList 是 IList（与 CollectDisplayDefs 同源类型），
            // 实现恒为 List<T> ⇒ 一次视图转换，兜底拷贝只防“接口形状差异导致门静默不跑”。
            IReadOnlyList<SkillDefV3> view = defList as IReadOnlyList<SkillDefV3> ?? new List<SkillDefV3>(defList);
            var issues = SkillDefV3Lint.LintLibrary(view);
            for (int i = 0; i < issues.Count; i++)
            {
                var issue = issues[i];
                if (issue == null) continue;
                if (issue.Severity == SkillDefLintSeverity.Red)
                {
                    // 组内冲突保留库内首个、拒收后续：LintLibrary 把红记在**后续成员**的 SkillId 上，此处直接移除它。
                    // 被动入池波 S2：效果型被动与主动共用同一条库级门（variant_group/shared_for 是跨定义面，不分 kind）。
                    if (!RemovePooledDefinition(rows, rowsById, extrasById, acquire, issue.SkillId)
                        && !RemovePooledPassive(passiveRows, passiveEntries, issue.SkillId))
                    {
                        continue;
                    }
                    Reject(result, issue.SkillId, "库级 lint 红（" + issue.Code + "）：" + issue.Message);
                }
                else if (issue.Severity == SkillDefLintSeverity.Yellow)
                {
                    result.YellowCount++;
                    result.Diagnostics.Add("自定义魂技「" + issue.SkillId + "」库级 lint 黄（" + issue.Code + "）：" + issue.Message);
                }
            }
        }

        /// <summary>从入池四张旁表里移除一条定义（返回 false = 它本来就不在池里，调用方据此不补假拒收）。</summary>
        private static bool RemovePooledDefinition(List<ActiveSkillRowV2> rows, Dictionary<string, ActiveSkillRowV2> rowsById,
            Dictionary<string, SkillRuntimeExtras> extrasById, Dictionary<string, SkillAcquireRequest> acquire, string skillId)
        {
            if (rows == null || rowsById == null || string.IsNullOrEmpty(skillId)) return false;
            if (!rowsById.Remove(skillId)) return false;
            if (extrasById != null) extrasById.Remove(skillId);
            if (acquire != null) acquire.Remove(skillId);
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                if (row != null && string.Equals(row.SkillId ?? "", skillId, StringComparison.Ordinal))
                {
                    rows.RemoveAt(i);
                    break;
                }
            }
            return true;
        }

        /// <summary>
        /// 被动入池波 · S2：从被动通道的两张表里移除一条定义（返回 false = 它本来就不在被动池里）。
        /// 与 <see cref="RemovePooledDefinition"/> 同口径：库级 lint 红只拒**真在池里**的那一份，不补假拒收。
        /// </summary>
        private static bool RemovePooledPassive(List<PassiveSkillRowV2> passiveRows, List<SkillGrantEntry> passiveEntries, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            bool removed = false;
            if (passiveRows != null)
            {
                for (int i = passiveRows.Count - 1; i >= 0; i--)
                {
                    var row = passiveRows[i];
                    if (row == null || !string.Equals((row.SkillId ?? "").Trim(), skillId, StringComparison.Ordinal)) continue;
                    passiveRows.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            if (passiveEntries != null)
            {
                for (int i = passiveEntries.Count - 1; i >= 0; i--)
                {
                    var e = passiveEntries[i];
                    if (e == null || !string.Equals(e.SkillId ?? "", skillId, StringComparison.Ordinal)) continue;
                    passiveEntries.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            return removed;
        }

        /// <summary>
        /// 机制补齐波批 2 · B2-2：某武魂的**完整**抽签池（共享展开的**唯一处**）。
        /// <para>· 哨兵不是可授池（T3）：<paramref name="wuhunId"/> = <see cref="SkillDefV3Wire.SharedWuhunId"/> ⇒ 直接空表；</para>
        /// <para>· own 分支：<c>WuhunId</c> 精确相等 ⇒ 收**原件**（普通/基线定义逐位等价今天）；</para>
        /// <para>· shared 分支：<c>WuhunId</c> = 哨兵且 <c>SharedFor</c> 含本武魂 ⇒ 收 <see cref="SkillGrantEntry.CloneForWuhun"/> 副本
        /// （T1：副本的 <c>WuhunId</c> 写宿主武魂 ⇒ 存档/审计看到的是“这个武魂学了这个技”）；</para>
        /// <para>· 去重：按 <c>skill_id</c>（Ordinal）——脏数据里同 id 两份（例如本地定义与共享定义撞 id）只收首份，防双授。</para>
        /// **不复制计划/显示/额度**：<see cref="SkillCustomRegistryResult.Plans"/> / <see cref="SkillCustomRegistryResult.DisplayDefs"/>
        /// / <see cref="SkillCustomRegistryResult.Entries"/> 仍按定义**一条一份**（T17）；复制计划会撞
        /// <see cref="SkillCustomPlanRegistry"/> 的同批重复拒收。宿主的 `s_customSkillIds` 也仍按定义计。
        /// </summary>
        public static List<SkillGrantEntry> EntriesForWuhun(string wuhunId, IReadOnlyList<SkillGrantEntry> all)
        {
            var mine = new List<SkillGrantEntry>();
            if (all == null || string.IsNullOrEmpty(wuhunId)) return mine;
            // T3：哨兵不是可授池——“shared” 伪池必须为空，否则共享技会从没有魂的环境里被抽到。
            if (string.Equals(wuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) return mine;

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (e == null) continue;
                if (string.Equals(e.WuhunId, wuhunId, StringComparison.Ordinal))
                {
                    if (seenIds.Add(e.SkillId ?? "")) mine.Add(e);
                    continue;
                }
                if (!string.Equals(e.WuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) continue;
                if (!SharedForContains(e.SharedFor, wuhunId)) continue;
                if (!seenIds.Add(e.SkillId ?? "")) continue;
                mine.Add(e.CloneForWuhun(wuhunId));
            }
            return mine;
        }

        /// <summary>共享定义的 `shared_for` 是否引用了该武魂（去空白后逐项 Ordinal 比较；空项不匹配任何武魂）。</summary>
        private static bool SharedForContains(List<string> sharedFor, string wuhunId)
        {
            if (sharedFor == null || sharedFor.Count == 0 || string.IsNullOrEmpty(wuhunId)) return false;
            for (int i = 0; i < sharedFor.Count; i++)
            {
                string item = (sharedFor[i] ?? "").Trim();
                if (item.Length > 0 && string.Equals(item, wuhunId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 被动入池波 · S2：效果型被动的抽签条目 → 目标武魂的入参（宿主 <c>CustomEntriesOf</c> 专用）。
        /// 与 <see cref="EntriesForWuhun"/> 的一处刻意差异：被动**不支持共享哨兵**（lint 红
        /// <c>shared_wuhun_requires_active</c>），所以这里只做精确 <c>wuhun_id</c> 过滤，不做 <c>shared_for</c> 展开、
        /// 也不给 "shared" 伪池发牌（哨兵不是可授池，与 T3 同口径）。
        /// </summary>
        public static void CopyPassiveEntriesFor(string wuhunId, IReadOnlyList<SkillGrantEntry> all, List<SkillGrantEntry> into)
        {
            if (into == null || all == null || all.Count == 0 || string.IsNullOrEmpty(wuhunId)) return;
            if (string.Equals(wuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) return;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (e == null) continue;
                if (!string.Equals(e.WuhunId, wuhunId, StringComparison.Ordinal)) continue;
                if (seenIds.Add(e.SkillId ?? "")) into.Add(e);
            }
        }

        /// <summary>
        /// 降型后按 <c>skill_id</c> 配对：获取三字段 + 定义哈希回填到池条目，并把配对成功的行放进
        /// <see cref="SkillCustomRegistryResult.Plans"/>（G1 计划注册的输入）。
        /// 口径：不靠下标对齐（归一化层未来加过滤也不会错位）；配对失败**不静默跳过**（O-1）：
        /// 出一条人话诊断，因为那条定义既进不了池、将来也没人放得出来。
        /// 公开供 xUnit 直接构造“配对失败”场景（生产路径下两侧同 id，正常不会失败）。
        /// </summary>
        public static void BindAcquireRecords(
            IReadOnlyList<SkillDefData> built,
            IDictionary<string, SkillAcquireRequest> acquire,
            IReadOnlyDictionary<string, ActiveSkillRowV2> rowsById,
            SkillCustomRegistryResult result,
            IReadOnlyDictionary<string, SkillRuntimeExtras> extrasById = null)
        {
            if (built == null || result == null) return;
            if (acquire == null) acquire = new Dictionary<string, SkillAcquireRequest>(StringComparer.Ordinal);
            for (int i = 0; i < built.Count; i++)
            {
                var data = built[i];
                if (data == null) continue;
                string pairedId = data.SkillId ?? "";
                SkillAcquireRequest req;
                if (!acquire.TryGetValue(pairedId, out req))
                {
                    Reject(result, pairedId, "降型后按 skill_id 配对失败（归一化把原 id 改写成了「" + pairedId
                        + "」，取不回 min_ring/fixed_ring/min_year/weight）；请把 skill_id 改成不会被归一化的形态（如 dd_custom_xxx），不要写成 w01_a03 这类基线形态");
                    continue;
                }
                var entry = SkillGrantEntry.FromDefData(data, req.MinRing, req.FixedRing, req.Weight, req.MinYear, req.VariantGroup, req.SharedFor, req.OwnerId);
                if (entry == null) continue;
                entry.DefHash = req.DefHash ?? "";
                result.Entries.Add(entry);
                ActiveSkillRowV2 row;
                if (rowsById != null && !string.IsNullOrEmpty(pairedId) && rowsById.TryGetValue(pairedId, out row) && row != null)
                {
                    result.Plans.Add(row);
                    // M8-12c（P1-1）：Extras 与 Plans 逐位对齐（配对不到填 null，不靠下标对齐也不错位）
                    SkillRuntimeExtras extras;
                    result.Extras.Add(extrasById != null && extrasById.TryGetValue(pairedId, out extras) ? extras : null);
                }
            }
        }

        /// <summary>
        /// 定义哈希（SHA256 小写十六进制）。
        /// 不包 try/catch：<see cref="SkillDefV3Json.Serialize"/> 只对 NaN/Infinity 浮点报错，而定义库是
        /// JSON 解析出来的（MiniJson 读不到 NaN）、编辑器数值也走 TryParseNumber 拒收，脏件在
        /// <c>SkillForgeLibraryStore</c> 深拷贝阶段就被挡了；万一真抛，宿主 SkillSystem 的定义库加载点
        /// 已有带日志的 catch（回落纯基线池 = 旧行为），不会把授予链砸断。
        /// </summary>
        private static string ComputeDefHash(SkillDefV3 def)
        {
            return def == null ? "" : SkillDefV3Hash.ComputeSha256(def);
        }

        /// <summary>
        /// 自定义定义的获取四字段 + 定义哈希（降型后按 id 配对时用）。
        /// 公开是因为 <see cref="BindAcquireRecords"/> 的配对失败分支需要 xUnit 直接构造。
        /// </summary>
        public sealed class SkillAcquireRequest
        {
            public readonly int MinRing;
            public readonly int FixedRing;
            /// <summary>v3.2 第 4 步：年份门槛（tier 0..5；0=十年不限）。</summary>
            public readonly int MinYear;
            public readonly float Weight;
            public readonly string DefHash;
            /// <summary>机制补齐波批 2 · B2-1：变体组（空 = 不分组；作用域 = 单武魂池）。</summary>
            public readonly string VariantGroup;
            /// <summary>机制补齐波批 2 · B2-2：共享引用武魂列表（仅当定义为共享哨兵时有意义；空 = 非共享）。</summary>
            public readonly List<string> SharedFor;
            /// <summary>D26：设计者角色 ID（空 = 老定义/内置全服共享）。</summary>
            public readonly string OwnerId;

            /// <param name="variantGroup">变体组（尾部可选，缺省空）：不给既有调用/用例添改动。</param>
            /// <param name="sharedFor">共享引用武魂列表（尾部可选，缺省空 = 非共享）。</param>
            /// <param name="ownerId">设计者角色 ID（尾部可选，缺省空 = 老定义/内置）。</param>
            public SkillAcquireRequest(int minRing, int fixedRing, float weight, string defHash = null, int minYear = 0, string variantGroup = "", List<string> sharedFor = null, string ownerId = "")
            {
                MinRing = minRing;
                FixedRing = fixedRing;
                MinYear = minYear;
                Weight = weight;
                DefHash = defHash ?? "";
                VariantGroup = variantGroup ?? "";
                SharedFor = sharedFor == null ? new List<string>() : new List<string>(sharedFor);
                OwnerId = ownerId ?? "";
            }
        }

        private static void Reject(SkillCustomRegistryResult result, string skillId, string reason)
        {
            result.SkippedCount++;
            result.Diagnostics.Add("自定义魂技「" + skillId + "」未进抽签池：" + reason);
        }

        /// <summary>
        /// **换包兼容性提示**（被动平衡重设计批 1 的兼容边界：写侧帽 / 键数上限落解析层后，
        /// 存量超帽、超 3 行的工坊被动更新后会被入池门拒收 ⇒ 被动失效）。
        /// <para>为什么必须显式给提示：拒收本身已有日志（<c>Reject</c> → Diagnostics → 宿主 LogWarning，
        /// 非静默），但玩家看到的「值域不过 / 键数超限」不足以让他知道**这是版本升级带来的新约束**，
        /// 而不是他自己刚改坏的 ⇒ 附一句「回工坊改到上限内或删行重存」，把「被动莫名失效」的自救路径写进日志。
        /// 只在两条写侧约束码上出，其它红码不叠噪音。</para>
        /// </summary>
        private static string PassiveWriteCapUpgradeHint(SkillDefLintReport report)
        {
            if (report == null || report.Issues.Count == 0) return "";
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue == null) continue;
                if (string.Equals(issue.Code, SkillDefV3Lint.RPassiveEffectValueInvalid, StringComparison.Ordinal)
                    || string.Equals(issue.Code, SkillDefV3Lint.RPassiveEffectCountExceeded, StringComparison.Ordinal))
                {
                    // 帽规则现取单源常量（2026-12-25 F2：百分比类 100 / 定值类 内置最大值 × 10；禁再写死字面量）
                    return "；提示：被动写侧帽（百分比类 " + SkillParamSyntax.Fmt(PassiveSlotKeys.PercentDeclaredCapBase)
                           + "%、定值类 = 内置最大值 × " + SkillParamSyntax.Fmt(PassiveSlotKeys.FlatDeclaredCapMultiplier)
                           + "，再乘键数系数）与属性行上限 " + SkillParamRules.MaxPassiveEffects
                           + " 行是版本升级新增的约束 —— 旧版工坊被动若超帽/超行，回工坊把数值改到上限内（或删行）重新保存即可恢复";
                }
            }
            return "";
        }

        private static string DescribeIssues(SkillDefLintReport report)
        {
            if (report == null || report.Issues.Count == 0) return "(无详情)";
            var parts = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue == null || issue.Severity != SkillDefLintSeverity.Red) continue;
                parts.Add(issue.Code + "「" + issue.Message + "」" + (string.IsNullOrEmpty(issue.Suggestion) ? "" : "，建议" + issue.Suggestion));
            }
            return parts.Count == 0 ? "(无红条详情)" : string.Join("；", parts.ToArray());
        }
    }

    // ============================================================================================
    // M8-12b1：定义引用与执行计划（12 单 b1 片）
    // 真源：issues/12-grant-from-ring-integration.md 范围 4（存储扩展）+ gate-12a 缺口 G1/G-1、
    // 观察 O-1/O-2、Standards #6（身份键统一）。
    // 分层：本段全在纯核心层（零 Unity 引用）——“存档里的定义哈希怎么判定”、“自定义技的执行计划
    // 怎么编译/查重/查询”都在这里；宿主（SkillSystem / SkillPrimitiveRunner）只负责调用与写日志，
    // 这样两条链都能被 xUnit 真实执行，而不是只能靠源码锁。
    // ============================================================================================

    /// <summary>存档里的定义引用（<c>SkillRefRecord.DefHash</c>）与当前定义库的对照结果。</summary>
    public enum SkillDefRefStatus
    {
        /// <summary>不带定义哈希 = 基线技或 12b1 之前的旧档：不做定义引用校验（旧行为逐位等价）。</summary>
        Baseline = 0,
        /// <summary>定义仍在库里且与授予时的哈希一致。</summary>
        Present = 1,
        /// <summary>定义仍在库里但内容已改（哈希不同）：技能照常可放，按「定义已更新」审计。</summary>
        Updated = 2,
        /// <summary>定义库查不到：读档回落为占位条目（IsFallback / 数据缺失），按「定义缺失」审计。</summary>
        Missing = 3
    }

    /// <summary>
    /// 12b1：定义引用规则（纯函数）。把「存档哈希 × 定义库当前哈希」收敛成一个状态，
    /// 并把「这条已学记录能不能按基线解析」的判定集中到一处，避免宿主两处各写一套。
    /// </summary>
    public static class SkillDefRefRules
    {
        /// <summary>
        /// 对照判定：<paramref name="storedHash"/> 空 = 基线/旧档（<see cref="SkillDefRefStatus.Baseline"/>）；
        /// <paramref name="currentHash"/> null/空 = 定义库查不到（<see cref="SkillDefRefStatus.Missing"/>）。
        /// </summary>
        public static SkillDefRefStatus Classify(string storedHash, string currentHash)
        {
            if (string.IsNullOrEmpty(storedHash)) return SkillDefRefStatus.Baseline;
            if (string.IsNullOrEmpty(currentHash)) return SkillDefRefStatus.Missing;
            return string.Equals(storedHash, currentHash, StringComparison.Ordinal)
                ? SkillDefRefStatus.Present
                : SkillDefRefStatus.Updated;
        }

        /// <summary>
        /// 这条已学记录是不是「自定义技」—— 两个来源都认：
        /// 1) 存档带定义哈希（非空）⇒ 它来自自定义定义，哪怕定义已删也必须回落占位，
        /// 绝不能交给基线 Resolve（其末层是「按 WuhunId+Type+Slot 找同槽技」，会把自定义技改写成基线技 = 错放）；
        /// 2) 本次会话的定义库里有这个 skill_id（由定义库加载点填充，不依赖“本会话发生过授予”）。
        /// </summary>
        public static bool LooksCustom(string skillId, string defHash, ICollection<string> customSkillIds)
        {
            if (!string.IsNullOrEmpty(defHash)) return true;
            if (string.IsNullOrEmpty(skillId) || customSkillIds == null) return false;
            return customSkillIds.Contains(skillId);
        }

        /// <summary>
        /// skill_id 根本不是基线形态（<see cref="SkillIdFormat.NormalizeStrict"/> 认不出）⇒ 它只可能来自自定义定义，
        /// 按基线解析必然错放。空 id 不算（旧存档靠 Resolve 回填 id，不能让它们掉出回填链）。
        /// </summary>
        public static bool IsNonBaselineId(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return SkillIdFormat.NormalizeStrict(skillId).Length == 0;
        }
    }

    /// <summary>
    /// 12b1 G1：自定义技执行计划旁表。
    /// 为何不与基线同表：<c>SkillPrimitiveRunner.s_plansBySkillId</c> 是基线 505 行的表，
    /// <c>RegisterDefinitions</c> 装基线时会 Clear（重装/自动装 CSV 都走那里），自定义计划混进去会被抹掉；
    /// 且两处写同一 id 时优先级不明。所以基线表只装基线、本表只装自定义，
    /// 查询方（<c>TryGetPlan</c>）先查基线再查本表（基线优先 ⇒ 万一 id 撞名，基线行为零变化）。
    /// </summary>
    public static class SkillCustomPlanRegistry
    {
        private static readonly Dictionary<string, SkillPrimitivePlan> s_plans =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.OrdinalIgnoreCase);

        /// <summary>已注册的自定义计划条数。</summary>
        public static int Count { get { return s_plans.Count; } }

        /// <summary>已注册的 skill_id 快照（审计/测试用）。</summary>
        public static List<string> SkillIds()
        {
            return new List<string>(s_plans.Keys);
        }

        /// <summary>按 skill_id 取自定义计划（忽略大小写，与基线表同口径）。</summary>
        public static bool TryGet(string skillId, out SkillPrimitivePlan plan)
        {
            plan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_plans.TryGetValue(skillId.Trim(), out plan);
        }

        public static void Clear()
        {
            s_plans.Clear();
        }

        /// <summary>
        /// 注册/刷新自定义计划（**不清基线表、不清本表里其它定义**；同 id 重新注册 = 定义刚被编辑，覆盖成最新）。
        /// 拒收且出人话诊断的三种情况：与基线 id 撞名（基线优先）、同批内 id 重复、编译失败。
        /// </summary>
        /// <param name="baselineSkillIds">基线表现有 skill_id（撞名查重的对照物；null = 无基线可比）。</param>
        /// <param name="diagnostics">拒收诊断的输出目标（null = 只要计数不要文案）。</param>
        /// <param name="extrasList">与 rows 同序的旁路承接对象（缺省 null = 旧行为：3 参 TryCompile，Extras 恒 null）；
        /// M8-12c（P1-1）：传入时走 4 参 TryCompile，G44 slot_replace 等 17 列之外字段真正进计划。</param>
        /// <returns>实际入表（新增或刷新）的条数。</returns>
        public static int Register(IEnumerable<ActiveSkillRowV2> rows, IEnumerable<string> baselineSkillIds,
            ICollection<string> diagnostics, IEnumerable<SkillRuntimeExtras> extrasList = null)
        {
            if (rows == null) return 0;
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (baselineSkillIds != null)
            {
                foreach (string id in baselineSkillIds)
                {
                    if (!string.IsNullOrEmpty(id)) taken.Add(id.Trim());
                }
            }
            // 一次性器物化：rows 与 extrasList 按下标对齐（extras 越界/缺项按 null = 旧行为）
            var rowList = rows as IList<ActiveSkillRowV2> ?? new List<ActiveSkillRowV2>(rows);
            var extrasArr = extrasList == null ? null : (extrasList as IList<SkillRuntimeExtras> ?? new List<SkillRuntimeExtras>(extrasList));
            var batch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int applied = 0;
            for (int i = 0; i < rowList.Count; i++)
            {
                ActiveSkillRowV2 row = rowList[i];
                if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                string id = row.SkillId.Trim();
                if (id.Length == 0) continue;
                if (taken.Contains(id))
                {
                    Note(diagnostics, "自定义魂技「" + id + "」的执行计划未注册：skill_id 与基线技撞名（基线优先，拒收自定义定义）");
                    continue;
                }
                if (!batch.Add(id))
                {
                    Note(diagnostics, "自定义魂技「" + id + "」的执行计划在同一批里出现了多次，只收第一条");
                    continue;
                }
                SkillRuntimeExtras extras = extrasArr != null && i < extrasArr.Count ? extrasArr[i] : null;
                SkillPrimitivePlan plan;
                string error;
                if (!SkillPrimitivePlan.TryCompile(row, extras, out plan, out error))
                {
                    Note(diagnostics, "自定义魂技「" + id + "」的执行计划编译失败：" + (error ?? ""));
                    continue;
                }
                s_plans[id] = plan;
                applied++;
            }
            return applied;
        }

        private static void Note(ICollection<string> diagnostics, string message)
        {
            if (diagnostics == null || string.IsNullOrEmpty(message)) return;
            diagnostics.Add(message);
        }
    }
}
