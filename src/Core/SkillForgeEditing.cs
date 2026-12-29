using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05b2 零件编辑器纯核心层（零 Unity）：字段访问真源 + 效果块增删排序 + 四区编辑 + lint 三色 UI 化。
    // 服务 D17 右栏「效果块卡片流 → 可编辑」与「身份/获取字段校验」；UI 渲染在 SkillForgePanel。
    // 另存为模板走 04d 已有 SkillDefV3TemplateSeeds.TrySaveAsTemplate（单一真源，不在此重造）。
    // ============================================================================================

    /// <summary>
    /// 编辑器字段访问真源（字符串 ↔ SkillDefV3 强类型字段）。顶层标量/枚举字段直读直写；
    /// `target_params.<key>` / `delivery_params.<key>` / `passive_effects.<key>` / `passive_condition.<key>`
    /// 读参数字典；复合/数组字段（payloads/channel/gate 等）由专用编辑器（卡片流/蓄力层级表/多段表）负责，
    /// GetValue 返回空串、SetValue 返回 false（不静默）。
    /// </summary>
    public static class SkillForgeFieldAccess
    {
        public const string TargetParamsPrefix = "target_params.";
        public const string DeliveryParamsPrefix = "delivery_params.";
        // 被动效果容器（被动入池波 S1）：两个字典字段的子键路径前缀，与上面两套同模式
        public const string PassiveEffectsPrefix = "passive_effects.";
        public const string PassiveConditionPrefix = "passive_condition.";

        /// <summary>读字段当前值（字符串呈现）；不支持路径返回空串。</summary>
        public static string GetValue(SkillDefV3 def, string field, string paramKey = null)
        {
            if (def == null || string.IsNullOrEmpty(field)) return "";
            if (!string.IsNullOrEmpty(paramKey))
            {
                // 参数子键：按 field 定位字典（target_params / delivery_params / passive_effects / passive_condition）
                var dict = DictOf(def, field);
                if (dict == null) return "";
                string v;
                return dict.TryGetValue(paramKey, out v) ? v : "";
            }
            if (field.StartsWith(TargetParamsPrefix, StringComparison.Ordinal))
                return GetParam(def.TargetParams, field.Substring(TargetParamsPrefix.Length));
            if (field.StartsWith(DeliveryParamsPrefix, StringComparison.Ordinal))
                return GetParam(def.DeliveryParams, field.Substring(DeliveryParamsPrefix.Length));
            if (field.StartsWith(PassiveEffectsPrefix, StringComparison.Ordinal))
                return GetParam(def.PassiveEffects, field.Substring(PassiveEffectsPrefix.Length));
            if (field.StartsWith(PassiveConditionPrefix, StringComparison.Ordinal))
                return GetParam(def.PassiveCondition, field.Substring(PassiveConditionPrefix.Length));

            switch (field)
            {
                // 身份
                case "skill_id": return def.SkillId;
                case "wuhun_id": return def.WuhunId;
                case "type": return SkillDefV3Wire.KindToWire(def.Kind);
                case "school": return def.School;
                case "name": return def.Name;
                case "display_desc": return def.DisplayDesc;
                case "desc_auto": return def.DescAuto ? "true" : "false";
                case "icon": return def.Icon;
                // 获取
                case "acquire_mode": return SkillDefV3Wire.AcquireToWire(def.AcquireMode);
                case "min_ring": return def.MinRing.ToString(CultureInfo.InvariantCulture);
                case "fixed_ring": return def.FixedRing.ToString(CultureInfo.InvariantCulture);
                case "min_year": return SkillDefV3Wire.MinYearToWire(def.MinYear);   // v3.2 第 4 步：线名（六档词表）
                case "weight": return Fmt(def.Weight);
                // 变体组（spec §1.3①）：空串 = 不分组（null 也归空串，不向面板漏 null）
                case "variant_group": return def.VariantGroup ?? "";
                // 基础卡文案批（2026-12-21 · FINAL-copy-spec §5.1）：随机元素开关读写通路（修「死开关」）。
                // 此前 GetValue/SetValue 均无此分支 ⇒ 面板永远显示关、点了静默无反应；内置 8 条真开着也显示关。
                case "random_variant": return def.RandomVariant ? "true" : "false";
                // 共享引用（spec §2.3③b）：数组 → 英文逗号串（顺序原样，不去重不排序）
                case "shared_for": return def.SharedFor == null ? "" : string.Join(",", def.SharedFor.ToArray());
                // 积分片 b（I2 甲/C6/R8）：加成项 + 设计年份（条件序列化键；缺省值 = 不写键）
                case "boost_kind": return SkillBoostRules.ToWire(def.BoostKind);
                case "boost_points": return Fmt(def.BoostPoints);
                case "over_absorb_year": return def.OverAbsorbYear.ToString(CultureInfo.InvariantCulture);
                // 组合
                case "targeting": return SkillV2Enums.ToWire(def.Targeting);
                case "delivery": return SkillV2Enums.ToWire(def.Delivery);
                case "special_handler": return SkillV2Enums.ToWire(def.SpecialHandler);
                // W2b-8a（闸门 F1）：`weapon_filter` 在 W2b-5b 之后是**真消费**（命中钩子按它过滤），条目已从
                // 「未实装清单」移除 ⇒ 这里必须有真读通路，否则顶层 Select 显示值永远停在元数据默认
                // （面板 :1431-1435 只在 GetValue 非空时覆盖 CurrentValue）。
                // 读：null（键缺失）/越界枚举都回落 any（与运行期 `SkillEmpowerRules.WeaponFilterOf(null)=Any` 同口径）；
                // 越界时**不**调 WeaponFilterToWire（那个函数对越界枚举抛异常，与 lint :865 注释同一坑）。
                case "weapon_filter":
                    return SkillDefV3Wire.WeaponFilterToWire(
                        def.WeaponFilter != null && SkillEmpowerRules.IsKnownWeaponFilter(def.WeaponFilter.Filter)
                            ? def.WeaponFilter.Filter
                            : SkillDefWeaponFilter.Any);
                // 批 3 · P1-13：子键读取（面板子行）。hands 越界回 any（与运行期 Resolve 同口径）；skill_types 原样。
                case "weapon_filter.hands":
                    return def.WeaponFilter != null
                        && (def.WeaponFilter.Hands == SkillWeaponHands.Any
                            || def.WeaponFilter.Hands == SkillWeaponHands.One
                            || def.WeaponFilter.Hands == SkillWeaponHands.Two)
                        ? SkillWeaponFilterRules.ToWire(def.WeaponFilter.Hands)
                        : SkillWeaponFilterRules.ToWire(SkillWeaponHands.Any);
                case "weapon_filter.skill_types":
                    return def.WeaponFilter != null ? (def.WeaponFilter.SkillTypes ?? "") : "";
                // 消耗冷却
                case "cost_spirit": return Fmt(def.CostSpirit);
                case "cost_stamina": return Fmt(def.CostStamina);
                case "cost_hp": return Fmt(def.CostHp);
                case "cd": return Fmt(def.Cd);
                case "cooldown_group": return def.CooldownGroup;
                case "charges": return def.Charges.ToString(CultureInfo.InvariantCulture);
                case "gcd": return def.GcdEnabled ? "true" : "false";
                // 演出
                case "anim_spec": return def.AnimSpec;
                case "sound_key": return def.SoundKey;
                case "volume": return Fmt(def.Volume);
                case "pitch": return Fmt(def.Pitch);
                case "vfx_preset": return def.VfxPreset;
                case "vfx_color": return def.VfxColor;
                case "vfx_scale": return Fmt(def.VfxScale);
                // 治理
                case "enabled": return def.Enabled ? "true" : "false";
                case "author": return def.Author;
                case "owner_id": return def.OwnerId ?? "";
                case "def_version": return def.DefVersion.ToString(CultureInfo.InvariantCulture);
                case "clamp_profile": return def.ClampProfile;
                // 被动扩展
                case "mode": return SkillV2Enums.ToWire(def.PassiveMode);
                case "trigger": return SkillV2Enums.ToWire(def.PassiveTrigger);
                case "chance": return Fmt(def.PassiveChance);
                case "icd": return Fmt(def.PassiveIcd);
                // 被动效果容器（S1）：整字典 → `k=v;k=v`（键 Ordinal 升序，值逐字节保真；空 → 空串），
                // 与参数字典编辑器同一个文本形态，也是 CSV 两列的原样语法。
                case "passive_effects": return PassiveDefParamRules.Fold(def.PassiveEffects);
                case "passive_condition": return PassiveDefParamRules.Fold(def.PassiveCondition);
                case "scope_tag": return def.ScopeTag ?? "";
                // V2 兼容
                case "slot": return def.Slot.ToString(CultureInfo.InvariantCulture);
                case "template_ref": return def.TemplateRef;
                case "spirit_drain_per_sec": return Fmt(def.SpiritDrainPerSec);
                case "dmg_scale": return Fmt(def.DmgScale);
                default: return "";
            }
        }

        /// <summary>写字段值（字符串解析回强类型）；不支持路径或解析失败返回 false（不静默吞错）。</summary>
        public static bool SetValue(SkillDefV3 def, string field, string value, string paramKey = null)
        {
            if (def == null || string.IsNullOrEmpty(field)) return false;
            if (!string.IsNullOrEmpty(paramKey))
            {
                var dict = DictOf(def, field);
                if (dict == null) return false;
                if (value == null) { dict.Remove(paramKey); return true; }
                dict[paramKey] = value;
                // 批 C P1（2026-12-11）：被动容器子键写入 ⇒ 抬 def_version（只抬不降，Core 单源；其它字典不受影响）
                if (IsPassiveContainerField(field)) PassiveDefParamRules.EnsureContainerDefVersion(def);
                // 片 4c-2（B7）：选纯地图传送就自动切强制引导（写侧自动切，判据与 lint 红同一函数）——
                // 不自动切就等于逼作者自己发现「还有个 10 秒引导要开」，而没开也照样能存能跑
                if (string.Equals(field, "delivery_params", StringComparison.Ordinal)
                    && string.Equals(paramKey, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal))
                {
                    ApplyPlainForcedChannelDefaults(def);
                }
                return true;
            }
            if (field.StartsWith(TargetParamsPrefix, StringComparison.Ordinal))
                return SetParam(def.TargetParams, field.Substring(TargetParamsPrefix.Length), value);
            if (field.StartsWith(DeliveryParamsPrefix, StringComparison.Ordinal))
            {
                string subKey = field.Substring(DeliveryParamsPrefix.Length);
                bool ok = SetParam(def.DeliveryParams, subKey, value);
                // 与上面 paramKey 路径同一口径（两条写入路径都得自动切，否则面板走哪条就分叉）
                if (ok && string.Equals(subKey, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal))
                {
                    ApplyPlainForcedChannelDefaults(def);
                }
                return ok;
            }
            if (field.StartsWith(PassiveEffectsPrefix, StringComparison.Ordinal))
            {
                bool okEffects = SetParam(def.PassiveEffects, field.Substring(PassiveEffectsPrefix.Length), value);
                // 批 C P1：前缀子键写路径同口径抬版本（否则子行写完仍被 lint 红拦保存）
                if (okEffects) PassiveDefParamRules.EnsureContainerDefVersion(def);
                return okEffects;
            }
            if (field.StartsWith(PassiveConditionPrefix, StringComparison.Ordinal))
            {
                bool okCondition = SetParam(def.PassiveCondition, field.Substring(PassiveConditionPrefix.Length), value);
                if (okCondition) PassiveDefParamRules.EnsureContainerDefVersion(def);
                return okCondition;
            }

            switch (field)
            {
                case "skill_id": def.SkillId = value ?? ""; return true;
                case "wuhun_id": def.WuhunId = value ?? ""; return true;
                case "type":
                    {
                        SkillDefKind k;
                        if (!SkillDefV3Wire.TryParseKind(value, out k)) return false;
                        def.Kind = k; return true;
                    }
                case "school": def.School = value ?? ""; return true;
                case "name": def.Name = value ?? ""; return true;
                case "display_desc": def.DisplayDesc = value ?? ""; return true;
                case "desc_auto": def.DescAuto = ParseBool(value); return true;
                case "icon": def.Icon = value ?? ""; return true;
                case "acquire_mode":
                    {
                        SkillDefAcquireMode m;
                        if (!SkillDefV3Wire.TryParseAcquire(value, out m)) return false;
                        def.AcquireMode = m; return true;
                    }
                case "min_ring": return SetInt(value, i => def.MinRing = i);
                case "fixed_ring": return SetInt(value, i => def.FixedRing = i);
                case "min_year":
                    {
                        // v3.2 第 4 步：词表外线名拒绝写回（下拉只供词表项，手输路径防线）
                        int tier;
                        if (!SkillDefV3Wire.TryParseMinYear(value, out tier)) return false;
                        def.MinYear = tier; return true;
                    }
                case "weight": return SetFloat(value, f => def.Weight = f);
                // 变体组（spec §1.3①）：去首尾空白后整串写入；不做值域校验（这里没有值域）
                case "variant_group": def.VariantGroup = (value ?? "").Trim(); return true;
                // 基础卡文案批（§5.1）：随机元素开关写通路（GetValue/SetValue 成对，缺一仍是死开关）
                case "random_variant": def.RandomVariant = ParseBool(value); return true;
                // 积分片 b：加成项与设计年份（词表外拒写回；数值非有限/负值拒写回）
                case "boost_kind":
                    {
                        SkillBoostKind kind;
                        if (!SkillBoostRules.TryParse(value, out kind)) return false;
                        def.BoostKind = kind; return true;
                    }
                case "boost_points": return SetFloat(value, f => def.BoostPoints = f < 0f ? 0f : f);
                case "over_absorb_year":
                    {
                        int year;
                        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) return false;
                        if (year < 0) return false;
                        def.OverAbsorbYear = year; return true;
                    }
                // 共享引用（spec §2.3③b）语法口径：
                //   ① 分隔符**只认英文逗号**；空串/全空白 ⇒ 空列表（清空语义，缺 shared_for 的红码归 lint，不静默放行）
                //   ② 非法项**照写不拦**（值域校验单源 = lint；编辑器再做一遍就是第二份判据）
                //   ③ 重复项**不静默去重**（交给 shared_for_duplicate 红码摊开）
                //   ④ 中文逗号不是分隔符 ⇒ 会成为一个未知 id 项 ⇒ lint 红，而不是被静默吞掉
                case "shared_for":
                    {
                        var list = new List<string>();
                        string raw = value ?? "";
                        string[] parts = raw.Split(',');
                        for (int i = 0; i < parts.Length; i++)
                        {
                            string item = parts[i].Trim();
                            if (item.Length > 0) list.Add(item);
                        }
                        def.SharedFor = list;
                        return true;
                    }
                case "targeting":
                    {
                        SkillTargeting t;
                        if (!SkillV2Enums.TryParseTargeting(value, out t)) return false;
                        def.Targeting = t; return true;
                    }
                case "delivery":
                    {
                        SkillDelivery d;
                        if (!SkillV2Enums.TryParseDelivery(value, out d)) return false;
                        def.Delivery = d; return true;
                    }
                case "special_handler":
                    {
                        SkillSpecialHandler h;
                        if (!SkillV2Enums.TryParseSpecialHandler(value, out h)) return false;
                        def.SpecialHandler = h; return true;
                    }
                case "weapon_filter":
                    {
                        // W2b-8a（闸门 F1）：`weapon_filter` 的**写通路**。没有它时面板下拉可点但选中值被静默丢弃
                        // （`SkillForgePanel.OnControlWireSelected` 只看 SetValue 返回值），即「看似可改、其实改不动」。
                        // 词表单源 = `SkillDefV3Wire.WeaponFilterNames`（与元数据 RangeSpec、JSON 读入同一闭集，禁另写字面量表）；
                        // 空串 = 清空（键缺失语义）；any 同样归 null（与「全默认归 null ⇒ 序列化不写该键」的既有编辑器口径一致）。
                        // 词表外**拒写**并返回 false（与 acquire_mode / delivery 等既有多处枚举 setter 同口径：
                        // 悄悄回落 any 会把「拼错」变成「静默不过滤」，正是本片在消灭的那类谎报）。
                        string wire = (value ?? "").Trim();
                        if (wire.Length == 0 || string.Equals(wire, "any", StringComparison.Ordinal))
                        {
                            def.WeaponFilter = null;
                            return true;
                        }
                        SkillDefWeaponFilter parsed;
                        if (!TryParseWeaponFilterWire(wire, out parsed)) return false;
                        if (def.WeaponFilter == null) def.WeaponFilter = new SkillDefWeaponFilterV3();
                        def.WeaponFilter.Filter = parsed;
                        return true;
                    }
                // 批 3 · P1-13：hands 写通路（词表外拒写，防静默回落 any 把「拼错」变「不过滤」）；
                // any 归一为「不按手过滤」的容器态。
                case "weapon_filter.hands":
                    {
                        string wire = (value ?? "").Trim();
                        SkillWeaponHands parsed;
                        if (!SkillWeaponFilterRules.TryParseHands(wire, out parsed)) return false;
                        if (def.WeaponFilter == null) def.WeaponFilter = new SkillDefWeaponFilterV3();
                        def.WeaponFilter.Hands = parsed;
                        return true;
                    }
                // 批 3 · P1-13：skill_types 写通路（非法词拒写——与 JSON 读侧同一条 10 词闭集）；
                // 空串 = 清空（不按种类过滤）。
                case "weapon_filter.skill_types":
                    {
                        string raw = value ?? "";
                        int mask; string parseError;
                        if (!SkillWeaponFilterRules.TryParseSkillTypes(raw, out mask, out parseError)) return false;
                        if (def.WeaponFilter == null) def.WeaponFilter = new SkillDefWeaponFilterV3();
                        def.WeaponFilter.SkillTypes = raw;
                        return true;
                    }
                case "cost_spirit": return SetFloat(value, f => def.CostSpirit = f);
                case "cost_stamina": return SetFloat(value, f => def.CostStamina = f);
                case "cost_hp": return SetFloat(value, f => def.CostHp = f);
                case "cd": return SetFloat(value, f => def.Cd = f);
                case "cooldown_group": def.CooldownGroup = value ?? ""; return true;
                case "charges": return SetInt(value, i => def.Charges = i);
                case "gcd": def.GcdEnabled = ParseBool(value); return true;
                case "anim_spec": def.AnimSpec = value ?? ""; return true;
                case "sound_key": def.SoundKey = value ?? ""; return true;
                case "volume": return SetFloat(value, f => def.Volume = f);
                case "pitch": return SetFloat(value, f => def.Pitch = f);
                case "vfx_preset": def.VfxPreset = value ?? ""; return true;
                case "vfx_color": def.VfxColor = value ?? ""; return true;
                case "vfx_scale": return SetFloat(value, f => def.VfxScale = f);
                case "enabled": def.Enabled = ParseBool(value); return true;
                case "author": def.Author = value ?? ""; return true;
                case "owner_id": def.OwnerId = value ?? ""; return true;
                case "def_version": return SetInt(value, i => def.DefVersion = i);
                case "clamp_profile": def.ClampProfile = value ?? ""; return true;
                case "mode":
                    {
                        PassiveMode m;
                        if (!SkillV2Enums.TryParsePassiveMode(value, out m)) return false;
                        def.PassiveMode = m; return true;
                    }
                case "trigger":
                    {
                        PassiveTrigger t;
                        if (!SkillV2Enums.TryParsePassiveTrigger(value, out t)) return false;
                        def.PassiveTrigger = t; return true;
                    }
                case "chance": return SetFloat(value, f => def.PassiveChance = f);
                case "icd": return SetFloat(value, f => def.PassiveIcd = f);
                // 被动效果容器（S1）：`k=v;k=v` 文本 → 字典（空文本 = 清空）。
                // 这里只做**语法**往返（能否切成键值对），值域（白名单/非数字/写 0/18 词）归 PassiveDefParamRules → 04 lint；
                // 语法都切不开的串直接 return false，面板回弹并提示「非法值」（不静默存脏值）。
                case "passive_effects":
                    {
                        if (!SetPassiveDict(def.PassiveEffects, value)) return false;
                        PassiveDefParamRules.EnsureContainerDefVersion(def);
                        return true;
                    }
                case "passive_condition":
                    {
                        if (!SetPassiveDict(def.PassiveCondition, value)) return false;
                        PassiveDefParamRules.EnsureContainerDefVersion(def);
                        return true;
                    }
                case "scope_tag":
                    def.ScopeTag = PassiveScopeTags.Normalize(value);
                    PassiveDefParamRules.EnsureContainerDefVersion(def);
                    return true;
                case "slot": return SetInt(value, i => def.Slot = i);
                case "template_ref": def.TemplateRef = value ?? ""; return true;
                case "spirit_drain_per_sec": return SetFloat(value, f => def.SpiritDrainPerSec = f);
                case "dmg_scale": return SetFloat(value, f => def.DmgScale = f);
                default: return false;
            }
        }

        /// <summary>
        /// 批 C P1：该字段名的字典写路径是否算「写被动容器」（整字典 / 子键 / 前缀子键三条路径共用）。
        /// 目的只是决定「要不要抬 def_version」；容器是否真非空由
        /// <see cref="PassiveDefParamRules.EnsureContainerDefVersion"/> 内部（HasContainer）判——不在这里重写一份。
        /// </summary>
        private static bool IsPassiveContainerField(string field)
        {
            return string.Equals(field, "passive_effects", StringComparison.Ordinal)
                   || string.Equals(field, "passive_condition", StringComparison.Ordinal);
        }

        /// <summary>
        /// W2b-8a（闸门 F1）：`weapon_filter` 线名 → 枚举。写法仿本文件 gate 枚举的「全值扫描 + ToWire 对齐」：
        /// 不假设枚举序 = 词表序，也不另写一份字面量表（单源 = <see cref="SkillDefV3Wire.WeaponFilterNames"/>）；
        /// 越界枚举由 <see cref="SkillEmpowerRules.IsKnownWeaponFilter"/> 先筛掉，避开 `WeaponFilterToWire` 的 throw。
        /// </summary>
        private static bool TryParseWeaponFilterWire(string wire, out SkillDefWeaponFilter filter)
        {
            filter = SkillDefWeaponFilter.Any;
            if (string.IsNullOrEmpty(wire)) return false;
            foreach (SkillDefWeaponFilter v in Enum.GetValues(typeof(SkillDefWeaponFilter)))
            {
                if (!SkillEmpowerRules.IsKnownWeaponFilter(v)) continue;
                if (!string.Equals(SkillDefV3Wire.WeaponFilterToWire(v), wire, StringComparison.Ordinal)) continue;
                filter = v;
                return true;
            }
            return false;
        }

        private static string GetParam(Dictionary<string, string> dict, string key)
        {
            if (dict == null) return "";
            string v;
            return dict.TryGetValue(key, out v) ? v : "";
        }

        private static bool SetParam(Dictionary<string, string> dict, string key, string value)
        {
            if (dict == null) return false;
            if (value == null) { dict.Remove(key); return true; }
            dict[key] = value;
            return true;
        }

        /// <summary>
        /// 片 4c-2（B7）写侧自动切：定义里 `destination_mode=to_marked_point_plain` 时，把强制引导三件补齐 ——
        /// 投送 = 按住引导（`channel_hold`）、引导时长 ≥ 10 秒、锁移动。
        /// <para><b>为什么要自动切</b>：纯传送的 −20 定价靠「10 秒站桩」当风险抵押；让作者自己记得再开两个旋钮，
        /// 漏开也照样能存能跑（只是变成无风险必达的免费位移）—— 这是典型「能存但语义错」的静默失效。
        /// 写侧补上 + lint 红双道，两道读同一个判据 <see cref="SkillDisplacementRules.SatisfiesPlainForcedChannel"/>。</para>
        /// <para><b>不覆盖作者已有配置</b>：时长已 ≥ 10 就保留（作者可能想要 15 秒）；`move_policy` 键存在时
        /// 改它而不是新加 `lock_move`（两键并写会撞 M8-10 的黄「两把旋钮打架」）。</para>
        /// 返回 true = 本次做过改动（仅为了测试/调用方判断，失败也不用打断写入）。
        /// </summary>
        public static bool ApplyPlainForcedChannelDefaults(SkillDefV3 def)
        {
            if (def == null || def.DeliveryParams == null) return false;

            string rawMode;
            if (!def.DeliveryParams.TryGetValue(SkillDisplacementRules.DestinationModeKey, out rawMode)) return false;
            SkillDestinationMode mode;
            if (!SkillDisplacementRules.TryParseDestinationMode(rawMode, out mode)) return false;
            if (!SkillDisplacementRules.RequiresPlainForcedChannel(mode)) return false;

            bool changed = false;
            // 模块组装化批 B2：已经是引导（legacy channel_hold 或载体+channel_hold=1）时**不改写载体**——
            // 旧写法一刀切 `Delivery = ChannelHold` 会把引导×投射物的作者载体吞掉（面板说投射物、存完变无载体）。
            if (!SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams))
            {
                def.Delivery = SkillDelivery.ChannelHold;
                changed = true;
            }

            float duration = 0f;
            string rawDuration;
            bool hasDuration = def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelDurationKey, out rawDuration)
                               && SkillParamSyntax.TryParseNumber(rawDuration ?? "", out duration);
            if (!hasDuration || duration + 1e-4f < SkillDisplacementRules.PlainForcedChannelSeconds)
            {
                def.DeliveryParams[SkillDisplacementRules.PlainChannelDurationKey] = Fmt(SkillDisplacementRules.PlainForcedChannelSeconds);
                changed = true;
            }

            string rawPolicy;
            if (def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelMovePolicyKey, out rawPolicy))
            {
                if (!string.Equals((rawPolicy ?? "").Trim(), SkillDisplacementRules.PlainChannelMovePolicyLocked, StringComparison.Ordinal))
                {
                    def.DeliveryParams[SkillDisplacementRules.PlainChannelMovePolicyKey] = SkillDisplacementRules.PlainChannelMovePolicyLocked;
                    changed = true;
                }
            }
            else
            {
                string rawLock;
                bool locked = def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelLockMoveKey, out rawLock)
                              && string.Equals((rawLock ?? "").Trim(), "1", StringComparison.Ordinal);
                if (!locked)
                {
                    def.DeliveryParams[SkillDisplacementRules.PlainChannelLockMoveKey] = "1";
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// 四张参数字典字段 → 字典实例（唯一的字段名→字典映射；Get/SetValue 两处共用，禁各写一份三元链）。
        /// 非字典字段返回 null（调用方按「不支持子键路径」处理）。
        /// </summary>
        private static Dictionary<string, string> DictOf(SkillDefV3 def, string field)
        {
            switch (field)
            {
                case "target_params": return def.TargetParams;
                case "delivery_params": return def.DeliveryParams;
                // 被动效果容器（S1）
                case "passive_effects": return def.PassiveEffects;
                case "passive_condition": return def.PassiveCondition;
                default: return null;
            }
        }

        /// <summary>
        /// `k=v;k=v` 文本 → 被动容器字典（整字典覆写；空文本 = 清空）。
        /// 与 <see cref="SkillParamSyntax.TryParseParamMap"/> 同一套线语法（CSV 两列原样），只做语法层校验；
        /// 值域（35 效果键 / 7 条件键 / 非数字 / 写 0）归 <see cref="PassiveDefParamRules"/>。
        /// </summary>
        private static bool SetPassiveDict(Dictionary<string, string> target, string value)
        {
            if (target == null) return false;
            SkillParamMap map;
            string error;
            if (!SkillParamSyntax.TryParseParamMap(value, out map, out error)) return false;
            target.Clear();
            if (map == null || map.IsEmpty) return true;
            foreach (string key in map.Keys) target[key] = map.GetRaw(key) ?? "";
            return true;
        }

        private static bool SetInt(string value, Action<int> set)
        {
            int v;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return false;
            set(v);
            return true;
        }

        private static bool SetFloat(string value, Action<float> set)
        {
            float v;
            if (!SkillParamSyntax.TryParseNumber(value, out v)) return false;
            set(v);
            return true;
        }

        private static bool ParseBool(string value)
        {
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>效果块/四区/校验/另存为的纯逻辑操作（右栏可编辑卡片流 + 身份校验）。</summary>
    public static class SkillForgeEditing
    {
        // ============================================================================================
        // 效果块增删排序（D17 卡片流可编辑）
        // ============================================================================================

        /// <summary>
        /// 追加一个效果块（kind 默认 damage；返回 false 表示定义空）。
        /// R1c/C21：建块后立即按 kind 补必需键（dot→duration 等，单源 <see cref="PayloadRequiredKeys"/>），
        /// 否则新块缺必需键 = 整条技能编译失败（玩家会以为技能丢了），而旧实现只 `new SkillDefPayloadV3` 建空块。
        /// </summary>
        public static bool AddPayload(SkillDefV3 def, SkillPayloadKind kind)
        {
            if (def == null || def.Payloads == null) return false;
            // H5 上限闸（片 5b-2）：常量单源 = ForgeFieldMetaTable.MaxEffectBlocks（禁第三份字面量，lint 红码同源）。
            if (def.Payloads.Count >= ForgeFieldMetaTable.MaxEffectBlocks) return false;
            AddPayloadAt(def.Payloads, kind);
            return true;
        }

        /// <summary>列表级建块（定义主体与真身态变体共用单源）：建块 + 按 kind 补缺省种子。</summary>
        private static void AddPayloadAt(List<SkillDefPayloadV3> payloads, SkillPayloadKind kind)
        {
            if (payloads == null) return;
            var p = new SkillDefPayloadV3 { Kind = kind };
            payloads.Add(p);
            ApplyPayloadKindSeedDefaults(p, kind);
        }

        // ---------- payload 列表级单源助手（定义级访问器与「真身态变体」编辑器共用，禁两处各写一套） ----------

        private static SkillDefPayloadV3 PayloadAt(List<SkillDefPayloadV3> payloads, int index)
        {
            if (payloads == null || index < 0 || index >= payloads.Count) return null;
            return payloads[index];
        }

        private static SkillPayloadKind PayloadKindAt(List<SkillDefPayloadV3> payloads, int index)
        {
            var p = PayloadAt(payloads, index);
            return p != null ? p.Kind : SkillPayloadKind.Damage;
        }

        private static string PayloadParamAt(List<SkillDefPayloadV3> payloads, int index, string key)
        {
            var p = PayloadAt(payloads, index);
            if (p == null || p.Params == null || key == null) return "";
            string v;
            return p.Params.TryGetValue(key, out v) ? v : "";
        }

        private static List<string> PayloadParamKeysAt(List<SkillDefPayloadV3> payloads, int index)
        {
            var keys = new List<string>();
            var p = PayloadAt(payloads, index);
            if (p == null || p.Params == null) return keys;
            foreach (var kv in p.Params) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        private static bool SetPayloadParamAt(List<SkillDefPayloadV3> payloads, int index, string key, string value)
        {
            var p = PayloadAt(payloads, index);
            if (p == null) return false;
            if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
            if (value == null) { p.Params.Remove(key); return true; }
            p.Params[key] = value;
            return true;
        }

        private static ParamDictAddResult TryAddPayloadParamAt(List<SkillDefPayloadV3> payloads, int index, string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return ParamDictAddResult.EmptyKey;
            if (string.IsNullOrEmpty(value) || value.Trim().Length == 0) return ParamDictAddResult.EmptyValue;
            var p = PayloadAt(payloads, index);
            if (p == null) return ParamDictAddResult.InvalidKind;
            if (p.Params != null && p.Params.ContainsKey(key)) return ParamDictAddResult.DuplicateKey;
            if (!SkillParamRules.IsPayloadKeyConsumedByKind(p.Kind, key)) return ParamDictAddResult.NotConsumedByKind;
            SetPayloadParamAt(payloads, index, key, value);
            return ParamDictAddResult.Added;
        }

        private static bool SetPayloadKindAt(List<SkillDefPayloadV3> payloads, int index, SkillPayloadKind v, out IList<string> removedKeys)
        {
            removedKeys = Array.Empty<string>();
            var p = PayloadAt(payloads, index);
            if (p == null) return false;
            if (p.Kind == v) return true;
            p.Kind = v;
            if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
            // 1) 清不属于新 kind 的旧键（单源 = SkillParamRules per-kind 放行表）
            var stale = new List<string>();
            foreach (var kv in p.Params)
            {
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(v, kv.Key)) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++) p.Params.Remove(stale[i]);
            if (stale.Count > 1) stale.Sort(StringComparer.Ordinal);
            removedKeys = stale;
            // 2) 补新 kind 的缺省种子（缺键才补，已有值绝不覆盖）
            ApplyPayloadKindSeedDefaults(p, v);
            return true;
        }

        /// <summary>删除指定下标效果块（越界返回 false）。</summary>
        public static bool RemovePayload(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null) return false;
            if (index < 0 || index >= def.Payloads.Count) return false;
            def.Payloads.RemoveAt(index);
            return true;
        }

        /// <summary>清空当前全部效果块（payloads）；返回是否真的发生清空（原本非空）。瞄准/投送卡保留。</summary>
        public static bool ClearPayloads(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null || def.Payloads.Count == 0) return false;
            def.Payloads.Clear();
            return true;
        }

        /// <summary>效果块排序：把 fromIndex 移到 toIndex（0 基；越界返回 false）。</summary>
        public static bool MovePayload(SkillDefV3 def, int fromIndex, int toIndex)
        {
            if (def == null || def.Payloads == null) return false;
            if (fromIndex < 0 || fromIndex >= def.Payloads.Count) return false;
            if (toIndex < 0 || toIndex >= def.Payloads.Count) return false;
            if (fromIndex == toIndex) return true;
            var item = def.Payloads[fromIndex];
            def.Payloads.RemoveAt(fromIndex);
            def.Payloads.Insert(toIndex, item);
            return true;
        }

        /// <summary>
        /// 排序边界可移动性（纯函数，供 UI ←/→ 按钮置灰）：direction=-1(左移)/+1(右移)，越界/单载荷返回 false。
        /// R5（片 5b-2）：**特殊机制块锁位**——块自身不可移，也不许别的块跨过它（块序=执行序，
        /// 「禁改 kind 却改执行序」= 半破坏）。判据单源 = ForgePanelLayerMap.IsOpenPayloadKind（反向投影表）。
        /// </summary>
        public static bool CanMovePayload(SkillDefV3 def, int index, int direction)
        {
            if (def == null || def.Payloads == null) return false;
            if (direction != -1 && direction != 1) return false;
            int to = index + direction;
            if (!(index >= 0 && index < def.Payloads.Count && to >= 0 && to < def.Payloads.Count)) return false;
            if (IsLockedPayloadBlock(def, index) || IsLockedPayloadBlock(def, to)) return false;
            return true;
        }

        /// <summary>
        /// R5：该块是否「锁位」——非开放 kind（无五层投影的特殊机制块：set_cooldown_or_flag / foot_platform /
        /// air_jump / break_terrain / 裸 launch_projectile）。判据单源 = 反向投影表（禁第二份名单）。
        /// </summary>
        public static bool IsLockedPayloadBlock(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return false;
            return !ForgePanelLayerMap.IsOpenPayloadKind(SkillV2Enums.ToWire(def.Payloads[index].Kind));
        }

        /// <summary>
        /// 排序后选中下标重映射（纯函数）：把 MovePayload(fromIndex,toIndex) 之前的选中下标映射到之后的新下标。
        /// 被移动项跟随到 toIndex；中间项平移一位；其余不变。
        /// </summary>
        public static int RemapSelectedIndex(int selected, int fromIndex, int toIndex)
        {
            if (selected < 0) return selected; // 未选中不变
            if (selected == fromIndex) return toIndex;
            if (fromIndex < toIndex)
            {
                if (selected > fromIndex && selected <= toIndex) return selected - 1;
            }
            else if (fromIndex > toIndex)
            {
                if (selected >= toIndex && selected < fromIndex) return selected + 1;
            }
            return selected;
        }

        // ============================================================================================
        // 四区编辑（targeting / delivery / payloads / handler）
        // ============================================================================================

        public static void SetTargeting(SkillDefV3 def, SkillTargeting v) { if (def != null) def.Targeting = v; }
        public static void SetDelivery(SkillDefV3 def, SkillDelivery v) { if (def != null) def.Delivery = v; }
        public static void SetHandler(SkillDefV3 def, SkillSpecialHandler v) { if (def != null) def.SpecialHandler = v; }

        /// <summary>
        /// 改某个效果块种类（越界返回 false）。切换时按 per-kind 单源做两件事（refine#5 P0-#5）：
        ///  1) **清掉新 kind 不消费的旧键**（`SkillParamRules.IsPayloadKeyConsumedByKind` 单源）——
        ///     此前旧键留在字典里会被面板照渲、lint 只能给「未知键」黄，服主看不出是切种类留下的垃圾；
        ///  2) **补新 kind 的旧行为缺省种子**（六键区 + 实体面八键区，两张种子表都是单源）；
        /// **属于新 kind 的旧键值原样保留**（不丢用户已填的数据）。
        /// 返回是否有「种类」变化（同 kind 重设返回 true 但不改字典）。
        /// </summary>
        public static bool SetPayloadKind(SkillDefV3 def, int index, SkillPayloadKind v)
        {
            IList<string> ignored;
            return SetPayloadKind(def, index, v, out ignored);
        }

        /// <summary>
        /// 同 <see cref="SetPayloadKind(SkillDefV3,int,SkillPayloadKind)"/>，并把**被清掉的旧键清单**
        /// 交给调用端（面板据此出人话通知，不再静默删键）。清单按 Ordinal 排序，无删除时为空集合。
        /// </summary>
        public static bool SetPayloadKind(SkillDefV3 def, int index, SkillPayloadKind v, out IList<string> removedKeys)
        {
            if (def == null || def.Payloads == null) { removedKeys = Array.Empty<string>(); return false; }
            return SetPayloadKindAt(def.Payloads, index, v, out removedKeys);
        }

        /// <summary>通知里最多逐个列出的键数（超出改「等共 N 键」；超出部分单行 Ellipsis 会被截断）。</summary>
        public const int RemovedKeysNoticeListLimit = 3;

        /// <summary>
        /// 面板 lint 区单行可容纳的**近似字符数**（RightW=588px @11pt 的经验值）。
        /// <para>**保留为自检/断言的测量 utility**（<see cref="CountWrappedLines"/> 的唯一消费方在 tests）：
        /// fix 批 1b · D-17 起 lint 区改为**框内滚动 + 全量显示**，渲染路径不再按视行数截断，
        /// 本常量与 <see cref="CountWrappedLines"/> 只服务「文案长度≈几行」的自检口径，不是渲染真值。</para>
        /// </summary>
        public const int LintCharsPerLine = 78;

        /// <summary>
        /// 按近似字符宽度估算一段多行文本**视觉占几行**（自检/断言用）。
        /// 口径：显式换行符强制断行；每个视觉行按 <paramref name="charsPerLine"/> 向上取整。
        /// </summary>
        public static int CountWrappedLines(string text, int charsPerLine)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int width = charsPerLine > 0 ? charsPerLine : LintCharsPerLine;
            int total = 0;
            string[] segments = text.Replace("\r", "").Split(LfChar);
            for (int i = 0; i < segments.Length; i++)
            {
                int len = StripRichText(segments[i]).Length; // 单源剥富文本（refine#13 P1-#3）
                int lines = len <= 0 ? 1 : (len + width - 1) / width;
                total += lines;
            }
            return total;
        }

        /// <summary>换行字符（用常量避开字符串字面量里的转义，编辑器/测试同源）。</summary>
        public const char LfChar = '\n';

        /// <summary>
        /// 去掉 &lt;color=...&gt; / &lt;/color&gt; 这类富文本标签，只留可见字符。
        /// refine#13 P1-#3：**公开为单源** —— 生产端折行估算与自检/断言的折行估算必须同剥法，
        /// 否则带 &lt;color&gt; 的行在两边算出不同的行数（含富文本标签会虚增宽度把行数算多）。
        /// </summary>
        public static string StripRichText(string line)
        {
            if (string.IsNullOrEmpty(line) || line.IndexOf('<') < 0) return line ?? "";
            var sb = new StringBuilder(line.Length);
            bool inTag = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (!inTag) sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// lint 文本与瞬态通知的合并（refine#8 P1-#6，refine#10 ① 调整顺序）：
        /// 通知**不再盖掉** lint 红/黄，而是**放在最前面**（分隔符「；」）。
        ///
        /// 为什么前置：面板 <c>s_lintText</c> 是**多行**控件（<c>TextOverflowModes.Ellipsis</c>，
        /// 只显示前几行），lint 自己最多铺 4 行且红字优先 —— 通知追加在末尾时会被截掉，
        /// 而「移除了几个键 / 可撤销」恰恰是用户当时最需要看到的一句。前置保证计数与「（可撤销）」恒在首行。
        /// 控件已同步加高一行（可容纳「2 行红 + 1 行通知」）。
        /// </summary>
        public static string MergeLintAndNotice(string lintText, string notice)
        {
            string lint = lintText == null ? "" : lintText.Trim();
            string extra = notice == null ? "" : notice.Trim();
            if (extra.Length == 0) return lint;
            if (lint.Length == 0) return extra;
            return extra + "；" + lint;
        }

        /// <summary>
        /// lint 文本与**成功提示**的合并（2026-12-07 换皮片 2′ 补审 P1-3）：提示**追加在 lint 之后另起一行**，
        /// 与 <see cref="MergeLintAndNotice"/> 的「通知前置」**刻意相反**。
        /// <para>为何不能复用前置版：「复制为自定义」之后编辑区里可能已经有红（共享哨兵模板清空 <c>shared_for</c>
        /// 后必出 <c>shared_for_required</c>）——提示前置会把红挤到第二/三行，而玩家真正需要知道的是
        /// **「这份副本存不了」**；而旧实现更糟（整段覆盖 <c>s_lintText.text</c>），红直接消失，玩家以为能直接入库。</para>
        /// <para>行预算：fix 批 1b · D-17 起 lint 区不再截断（框内滚动 + 全量显示）⇒ 本方法追加的提示行**总是可见**，
        /// 不存在「被 Ellipsis 吃掉」的情况；顺序契约（提示在 lint 之后另起一行）保持不变。</para>
        /// </summary>
        public static string AppendLintNotice(string lintText, string notice)
        {
            string lint = lintText == null ? "" : lintText.Trim();
            string extra = notice == null ? "" : notice.Trim();
            if (extra.Length == 0) return lint;
            if (lint.Length == 0) return extra;
            return lint + LfChar + extra;
        }

        /// <summary>
        /// 切种类移除旧键的人话通知（面板与自检同源）。空清单返回空串。
        /// 文案口径：**计数与「（可撤销）」恒在最前/最后**，中间最多逐个列
        /// <see cref="RemovedKeysNoticeListLimit"/> 个键，其余折成「等共 N 键」——
        /// 面板提示是单行 `s_lintText`（`TextOverflowModes.Ellipsis`），全列会被截掉尾部关键信息。
        /// 「可撤销」不是空话：面板 AfterEdit 已把切换前快照压进 <see cref="SkillForgeHistory"/>，**点「撤销」钮**可回退
        /// （面板零 GetKeyDown ⇒ undo 唯一入口＝「撤销」钮，探针键 `forge.undo`；禁写 Ctrl+Z）。
        /// </summary>
        public static string RemovedPayloadKeysNotice(IList<string> removedKeys)
        {
            if (removedKeys == null || removedKeys.Count == 0) return "";
            int total = removedKeys.Count;
            int listed = total < RemovedKeysNoticeListLimit ? total : RemovedKeysNoticeListLimit;

            var sb = new StringBuilder();
            sb.Append("切换种类将移除 ").Append(total).Append(" 个不消费键：");
            for (int i = 0; i < listed; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(SkillForgeFieldLabels.ParamKeyWithWire(removedKeys[i]));
            }
            if (total > listed) sb.Append(" 等共 ").Append(total).Append(" 键");
            sb.Append("（可撤销）");
            return sb.ToString();
        }

        /// <summary>
        /// 切「生效条件」后清空条件键的人话通知（D-40；与 <see cref="RemovedPayloadKeysNotice"/> 同族、同形态）。
        /// 空清单返回空串。
        /// <para>
        /// 文案口径：**计数在前，「（可撤销）」恒最后**，中间逐键走 <see cref="SkillForgeFieldLabels.ParamKeyWithWire"/>
        /// （输出「生命比例（hp_pct）」形态 ⇒ 天然就是 D-38 的目标形态，本批无需依赖 D-38 替换器）。
        /// 清扫面 ≤ <see cref="PassiveDefParamRules.SweepableConditionKeys"/> 三键 ⇒ **无需**
        /// <see cref="RemovedKeysNoticeListLimit"/> 截断（将来若扩面，结构锁会先红，届时再补同口径截断）。
        /// </para>
        /// <para>
        /// 可撤销性（实读）：历史快照 = 整 def JSON + 阶段标记；载入/导入定义时 ResetHistory 已记基线
        /// （<c>SkillForgePanel.cs:1447</c> / <c>:4533</c>），<c>AfterEdit</c> 记**写后态**，Undo 恢复上一条的整 def
        /// （含 <c>passive_condition</c> 与 <c>trigger</c>）⇒ **点「撤销」钮一步**即同时回退 trigger 与被清键。
        /// 🔴 面板**零 GetKeyDown / Event.current**（实读全仓 grep 空）⇒ undo 唯一入口 =「撤销」钮（<c>s_undoBtn</c>，
        /// 探针键 <c>forge.undo</c>）；文案与 runbook **禁写 Ctrl+Z**。
        /// 若端内实测不能同回 ⇒ 摘掉「（可撤销）」并重审 A-6（review-report §1）。
        /// </para>
        /// </summary>
        public static string SweptConditionKeysNotice(IList<string> sweptKeys)
        {
            if (sweptKeys == null || sweptKeys.Count == 0) return "";
            var sb = new StringBuilder();
            sb.Append("已清空 ").Append(sweptKeys.Count).Append(" 个不再生效的条件键：");
            for (int i = 0; i < sweptKeys.Count; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(SkillForgeFieldLabels.ParamKeyWithWire(sweptKeys[i]));
            }
            sb.Append("（可撤销）");
            return sb.ToString();
        }

        /// <summary>
        /// 切换种类（以及新建效果块）时补的缺省，按 per-kind 过滤、已有键一律不覆盖：
        ///  1. **语义六键表**（<see cref="SeedPayloadSemanticDefaults"/>：stack_mode/immune_window/…）；
        ///  2. **必需键表**（<see cref="PayloadRequiredKeys"/>，R1c/C21）：dot→duration、break_terrain→radius、
        ///     heal_resource→resource、apply_buff/apply_debuff→stat、set_cooldown_or_flag→flag、
        ///     ally_damage_share→ratio。落种值取既有数据典型值/词表首项（逐条证据写在那张表上），
        ///     不是发明数值；缺了它们的块会被语法层硬拒，整条技能编译失败。
        ///
        /// 仍然**不预填**的一类（有意为之，非遗漏）：**09 实体面八键**（formation/refresh/shatter/field_tag/unit/…）——
        /// `refresh`/`shatter` 的合法性依赖同一效果块的其他键（仅护盾产出可用，单一真源校验在 SkillParamRules），
        /// 切到 apply_buff 时无条件落 `refresh=add` 会直接把定义写红；该面仍按 09 单口径由面板/服主填。
        /// </summary>
        private static void ApplyPayloadKindSeedDefaults(SkillDefPayloadV3 p, SkillPayloadKind kind)
        {
            if (p == null) return;
            if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
            var semantic = SeedPayloadSemanticDefaults();
            foreach (var kv in semantic)
            {
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, kv.Key)) continue;
                if (!p.Params.ContainsKey(kv.Key)) p.Params[kv.Key] = kv.Value;
            }
            var required = PayloadRequiredKeys.ForKind(kind);
            for (int i = 0; i < required.Count; i++)
            {
                PayloadRequiredParam r = required[i];
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, r.Key)) continue;
                if (!p.Params.ContainsKey(r.Key)) p.Params[r.Key] = r.DefaultValue;
            }
            // melee-empower-qi S1（S5a 恢复）：launch_projectile **没有必需键**（全键有缺省），但 direction 的缺省
            // 语义最明确（auto = 跟随动作），照 teleport_targets 落种 destination_mode=to_caster 的先例
            // 显式落一枚语义种子（表驱动，不在本函数里写死键名/值）。
            var launchSeeds = SeedPayloadLaunchDefaults();
            foreach (var kv in launchSeeds)
            {
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, kv.Key)) continue;
                if (!p.Params.ContainsKey(kv.Key)) p.Params[kv.Key] = kv.Value;
            }
            // C 波 · S6（C6/C7）：foot_platform / air_jump 同样全键有缺省 ⇒ ForKind 空集；
            // 照 launch_projectile 先例各落一枚语义种子（platform_mode=air / air_jump_count=缺省段数），
            // 让作者切到该 kind 时能看到这两个键存在（不写 = 同一行为，种子只是可见性）。
            var platformSeeds = SeedPayloadPlatformDefaults();
            foreach (var kv in platformSeeds)
            {
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, kv.Key)) continue;
                if (!p.Params.ContainsKey(kv.Key)) p.Params[kv.Key] = kv.Value;
            }
            var airJumpSeeds = SeedPayloadAirJumpDefaults();
            foreach (var kv in airJumpSeeds)
            {
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, kv.Key)) continue;
                if (!p.Params.ContainsKey(kv.Key)) p.Params[kv.Key] = kv.Value;
            }
        }

        /// <summary>写某个效果块参数（键白名单在 SkillParamRules.PayloadParamKeys，lint 黄警告拼写；空值删除键）。</summary>
        public static bool SetPayloadParam(SkillDefV3 def, int index, string key, string value)
        {
            if (def == null || def.Payloads == null) return false;
            return SetPayloadParamAt(def.Payloads, index, key, value);
        }

        // --------------------------------------------------------------------------------------------
        // 效果块引导曲线三键（`payloads[].scale_by_channel.kind/rate/cap`）编辑 —— W2b-9b-2 面板接线。
        // 运行时消费：SkillChannelMatrixRules.PayloadScale（只在「持续引导」投送里乘载荷倍率，横坐标 = ctx.ChannelSeconds）；
        // 写到别的投送上 lint 出黄（「只在持续引导里生效」），值域与字段元数据同源：
        //   kind ⊆ SkillDefV3Wire.CurveKindNames（词表外拒绝，禁第二份枚举）、rate/cap MinOnly(0f)（负/NaN/Inf 拒绝）。
        // 中性口径：SkillDefCurveV3 缺省 = linear/0/0 ⇒ 倍数恒 1（JSON 里 `{"kind":"linear","rate":0,"cap":0}`
        //   与 `{}` 读回位级等价），所以**不需要**「全缺省归 null」的回中性写法（对象恒非空，见 SkillDefPayloadV3 字段初值）。
        // --------------------------------------------------------------------------------------------

        /// <summary>读效果块引导曲线类型（wire 形态；缺块回落 linear）。</summary>
        public static string GetPayloadScaleKind(SkillDefV3 def, int index)
        {
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            SkillDefCurveV3 c = p != null ? p.ScaleByChannel : null;
            return SkillDefV3Wire.CurveToWire(c != null ? c.Kind : SkillDefCurveKind.Linear);
        }

        /// <summary>写效果块引导曲线类型（词表外拒绝；词表单源 <see cref="SkillDefV3Wire.CurveKindNames"/>）。</summary>
        public static bool SetPayloadScaleKind(SkillDefV3 def, int index, string wire)
        {
            SkillDefCurveKind k;
            // 先解析后落盘：坏输入不碰 def（与 SetChannelDrainKind 同口径）
            if (!SkillDefV3Wire.TryParseCurve(wire, out k)) return false;
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            if (p == null) return false;
            EnsureScaleCurve(p).Kind = k;
            return true;
        }

        /// <summary>读效果块引导曲线速率（0 = 中性）。</summary>
        public static float GetPayloadScaleRate(SkillDefV3 def, int index)
        {
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            SkillDefCurveV3 c = p != null ? p.ScaleByChannel : null;
            return c != null ? c.Rate : 0f;
        }

        /// <summary>写引导曲线速率（元数据 payloads[].scale_by_channel.rate = MinOnly(0f)：负/NaN/Inf 拒绝）。</summary>
        public static bool SetPayloadScaleRate(SkillDefV3 def, int index, float rate)
        {
            if (rate < 0f || float.IsNaN(rate) || float.IsInfinity(rate)) return false;
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            if (p == null) return false;
            EnsureScaleCurve(p).Rate = rate;
            return true;
        }

        /// <summary>读引导曲线封顶（0 = 不限）。</summary>
        public static float GetPayloadScaleCap(SkillDefV3 def, int index)
        {
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            SkillDefCurveV3 c = p != null ? p.ScaleByChannel : null;
            return c != null ? c.Cap : 0f;
        }

        /// <summary>写引导曲线封顶（元数据 MinOnly(0f)：负/NaN/Inf 拒绝；0 = 不限）。</summary>
        public static bool SetPayloadScaleCap(SkillDefV3 def, int index, float cap)
        {
            if (cap < 0f || float.IsNaN(cap) || float.IsInfinity(cap)) return false;
            SkillDefPayloadV3 p = PayloadScaleAt(def, index);
            if (p == null) return false;
            EnsureScaleCurve(p).Cap = cap;
            return true;
        }

        /// <summary>三键共用的效果块取用（越界/空定义 null）。</summary>
        private static SkillDefPayloadV3 PayloadScaleAt(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null) return null;
            return PayloadAt(def.Payloads, index);
        }

        /// <summary>曲线对象按需建（字段初值已非空，只有手写 JSON 读成 null 才会走到这里）。</summary>
        private static SkillDefCurveV3 EnsureScaleCurve(SkillDefPayloadV3 p)
        {
            if (p.ScaleByChannel == null) p.ScaleByChannel = new SkillDefCurveV3();
            return p.ScaleByChannel;
        }

        // ============================================================================================
        // 校验（04 lint 三色 UI 化：人话 + 建议值；红拦截试跑/保存）
        // ============================================================================================

        /// <summary>
        /// 编辑器逐次校验（单定义 + 撞基线 + 可选**整库**库级判据）。返回 04 lint 报告，UI 按红/黄/绿着色。
        /// options 可注入 G28 预算估值器（BudgetEstimator + BudgetThreshold）；null 时预算闸关闭（向后兼容）。
        /// <para>**siblingDefs 两种口径**（批 B · 件 1 起）：</para>
        /// <list type="bullet">
        /// <item>null / 单元素：老口径 —— 只判「本条 + 基线」，跨定义面只剩撞名；</item>
        /// <item>整库（&gt;1 条）：面板保存/预览四条路径走这里 —— 额外并入**记在本条名下**的库级红黄
        /// （<see cref="SkillDefV3Lint.LibraryIssuesOf"/>：variant_group 单成员/类型冲突/跨魂同名、shared_for 同名本地副本；
        /// 批 2 · 件 1 起另含 skill_id 重复 / 同武魂同环两个必定技），
        /// 让编辑器里就能看到「本条的组配错了/本条的共享技与某魂本地技同名/本条的 id 撞了」。</item>
        /// </list>
        /// <para>**为何整库分支不直接把整库丢给 LintSet**：LintSet 会把**全库**的跨定义条目并进这一份报告
        /// （别人的 id 重复、别人的同环冲突），CanSave 就被别的定义污染 —— 编辑器会把「我这条没问题」判红。
        /// 这里只取归属本条的库级条目，单条面（撞基线/本条 id 重复）仍按「本条 + 基线」判。</para>
        /// </summary>
        public static SkillDefLintReport LintForEdit(SkillDefV3 def, ISet<string> baselineIds = null, IReadOnlyList<SkillDefV3> siblingDefs = null, SkillDefLintOptions options = null)
        {
            var report = SkillDefV3Lint.LintSingle(def, options);
            bool libraryView = siblingDefs != null && siblingDefs.Count > 1;
            // 跨定义校验（本条 id 重复 / 撞基线）：编辑器保存前补一层，绿/黄/红口径与 LintSingle 同源。
            // 整库视图下也走「本条一份」——同库重复（兄弟里另有一条同 id）由库级入口按归属另行给出。
            var setReport = SkillDefV3Lint.LintSet(
                (siblingDefs == null || libraryView) ? (def == null ? null : new[] { def }) : siblingDefs,
                baselineIds, options);
            for (int i = 0; i < setReport.Issues.Count; i++) report.Issues.Add(setReport.Issues[i]);
            if (!libraryView) return report;
            // 库级红黄：只并入记在本条名下的那几条（库快照里同 id 的那份先换成**正在编辑的** def，
            // 否则刚改的 variant_group / shared_for 判的还是保存态的旧值 ⇒ 编辑器看着是绿的）。
            var libIssues = SkillDefV3Lint.LibraryIssuesOf(def == null ? null : def.SkillId, WithEditedDefinition(def, siblingDefs));
            for (int i = 0; i < libIssues.Count; i++) report.Issues.Add(libIssues[i]);
            return report;
        }

        /// <summary>
        /// 整库视图里「本条定义替换版」：库快照中与 <paramref name="edited"/> 同 skill_id 的那份换成正在编辑的对象。
        /// 为何需要：面板的模板库是**保存态**，编辑器里的 def 是独立克隆 —— 不替换则库级判据判的是旧值。
        /// 同 id 多份时**只把首个替换成编辑态、其余份照旧保留**（批 2 · 件 1 起）：全丢掉会让库只剩 1 份 ⇒
        /// 「本条 id 与库里另一条重复」（<see cref="SkillDefV3Lint.RDuplicateSkillId"/>）在编辑器里永远判不出来，
        /// 库级成员数也会少算（批 B 挂账 ⑥）；库里没有同 id 则尾插一条。
        /// </summary>
        private static List<SkillDefV3> WithEditedDefinition(SkillDefV3 edited, IReadOnlyList<SkillDefV3> library)
        {
            var list = new List<SkillDefV3>(library.Count + 1);
            string id = edited == null ? "" : (edited.SkillId ?? "");
            bool placed = false;
            for (int i = 0; i < library.Count; i++)
            {
                SkillDefV3 d = library[i];
                if (d == null) continue;
                if (edited == null) { list.Add(d); continue; }
                bool sameId = id.Length > 0 && string.Equals(d.SkillId ?? "", id, StringComparison.Ordinal);
                if (!ReferenceEquals(d, edited) && !sameId) { list.Add(d); continue; }
                if (!placed) { list.Add(edited); placed = true; continue; }
                // 批 2 · 件 1：同 id 的其余份**留在库里**（换掉首个即可）——它们真的存在于定义库，
                // 丢掉就判不出 duplicate_skill_id（也少算库级成员数）。
                list.Add(d);
            }
            if (edited != null && !placed) list.Add(edited);
            return list;
        }

        /// <summary>
        /// lint 红闸保存拦截的人话提示（Fix 4）：CanSave=false 时返回「保存被拦截：<首条红字原因>（建议：…）」，
        /// 无红或报告空返回空串。纯函数，xUnit 直接断言；UI 在 OnSaveToLibrary/OnSaveAs 用其回填 s_lintText。
        /// </summary>
        public static string InterceptionMessage(SkillDefLintReport report)
        {
            if (report == null || report.CanSave) return "";
            SkillDefLintIssue red = null;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity == SkillDefLintSeverity.Red) { red = report.Issues[i]; break; }
            }
            // 卫生债（19单）：CanSave=false 但无 Red 边界（如只有 Yellow/其它非红拦截）时返空串，靠 UI 兜底「保存被拦截：存在校验错误」；
            // 候选：补一条泛化 Red 边界候选（如“存在未通过校验项”）使本层自足，不再依赖 UI 兜底。
            if (red == null) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append("保存被拦截：").Append(red.Message);
            sb.Append(FormatSuggestion(red.Suggestion));
            return sb.ToString();
        }

        /// <summary>
        /// 建议串渲染去重（M8-20）：lint 的 Suggestion 常以「建议」开头（如“建议改到…”“建议设为…”），
        /// 外层再拼「（建议：…）」会出现「（建议：建议…）」重复；本函数去掉开头“建议”后统一包「（建议：…）」。
        /// 纯函数，xUnit 可断言。
        /// </summary>
        public static string FormatSuggestion(string suggestion)
        {
            if (string.IsNullOrEmpty(suggestion)) return "";
            string s = suggestion;
            if (s.StartsWith("建议", System.StringComparison.Ordinal))
            {
                s = s.Substring("建议".Length);
                s = s.TrimStart('：', ':', ' ', '，', ',');
            }
            if (s.Length == 0) return "";
            return "（建议：" + s + "）";
        }

        /// <summary>
        /// 默认 lint 选项（G28 预算估值器接线；P1-4：伤害/范围黄线与预算阈值改读治理运行期限——
        /// SkillGovernanceRules.RuntimeLimits，与写门/入池门同源同值，服主改 cfg 后编辑器红黄与写门一致）。
        /// 治理未注入（xUnit 直调）时 RuntimeLimits = 全默认（10/30/30），与旧硬编码逐位一致。
        /// </summary>
        public static SkillDefLintOptions BudgetLintOptions()
        {
            var v = SkillGovernanceRules.RuntimeLimits ?? SkillGovernanceLimitValues.Defaults;
            return new SkillDefLintOptions
            {
                MaxDmgScale = v.MaxDmgScale,
                MaxRadius = v.MaxRadiusMeters,
                BudgetEstimator = SkillForgeBudget.Score,
                BudgetThreshold = v.BudgetThreshold,
                // F12（D27 item11 ③）：编辑器是自定义编辑面 ⇒ RequireCustomSkillIdShape=true，
                // builtinDialect = !RequireCustomSkillIdShape 不再误判为内置方言（避免自定义技能弹
                // finisher_threshold_group_cap 等只应打包/入池方言发声的黄码）。
                // 注：内置库 1082 条 id 均为变体后缀形态（NormalizeStrict 认不出）⇒ 选用内置模板编辑也不误报红。
                RequireCustomSkillIdShape = true,
            };
        }

        // ============================================================================================
        // 另存为模板（04d 单一真源；返回模板或 null）
        // ============================================================================================

        /// <summary>把编辑区定义提升为模板（快照由调用方先深拷贝，见 SkillForgePanel.OnSaveAs）；撞 ID 自动 _2/_3 后缀。</summary>
        public static SkillTemplate SaveAsTemplate(SkillDefV3 def, ISet<string> existingIds, out string error)
        {
            SkillTemplate template;
            SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, null, null, existingIds, out template, out error);
            return template;
        }

        /// <summary>
        /// 把已存自定义定义包装成目录模板（进目录：面板打开加载已存自定义 → 左栏可见）。
        /// 模板 ID 从 skill_id 派生（CUST_ → TMPL_），流派镜像 def.School，预览取自动描述，类别用轻量启发式。
        /// </summary>
        public static SkillTemplate WrapCustomForCatalog(SkillDefV3 def, ISet<string> existingIds, out string error)
        {
            if (def == null) { error = "定义对象为空"; return null; }
            var meta = new SkillTemplateMeta
            {
                School = def.School ?? "",
                // 尊重手改：desc_auto=false 取手改 display_desc，true 取生成；D-38：这里只给左栏卡片显示，套标签替换不写回 def
                Preview = SkillForgeFieldLabels.LocalizeWireKeys(SkillForgeDescription.Resolve(def)),
                Category = DeriveCustomCategory(def),
                Budget = SkillForgeBudget.Estimate(def).Total, // G28 真值（替换 TrySaveAsTemplate 的 EstimateBudget 占位，左右栏一致）
            };
            SkillTemplate template;
            SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, meta, null, existingIds, out template, out error);
            return template;
        }

        /// <summary>自定义技能目录类别轻量启发式（仅目录筛选用，与 04d DeriveCategory 同向，V3 payload 直读）。</summary>
        private static SkillTemplateCategory DeriveCustomCategory(SkillDefV3 def)
        {
            // 模块组装化批 B5b：位移类只看 `dash_move`（`special_traversal` 钩子已硬退役）
            if (def.Delivery == SkillDelivery.DashMove)
                return SkillTemplateCategory.Displacement;
            if (def.SpecialHandler == SkillSpecialHandler.SpawnObstacle || def.SpecialHandler == SkillSpecialHandler.ConjureFood)
                return SkillTemplateCategory.Creation;
            if (HasPayload(def, SkillPayloadKind.ApplyBuff) || HasPayload(def, SkillPayloadKind.HealResource))
                return SkillTemplateCategory.Buff;
            if (HasPayload(def, SkillPayloadKind.ApplyDebuff))
                return SkillTemplateCategory.Debuff;
            if (def.Delivery == SkillDelivery.PersistentZone || def.Targeting == SkillTargeting.WorldTerrain ||
                def.Targeting == SkillTargeting.EnemyCircleSelf || def.Targeting == SkillTargeting.EnemyCirclePoint)
                return SkillTemplateCategory.Area;
            if (def.Targeting == SkillTargeting.AlliesRadius || def.Targeting == SkillTargeting.Self)
                return SkillTemplateCategory.Buff;
            return SkillTemplateCategory.Damage;
        }

        private static bool HasPayload(SkillDefV3 def, SkillPayloadKind kind)
        {
            if (def == null || def.Payloads == null) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                if (def.Payloads[i] != null && def.Payloads[i].Kind == kind) return true;
            }
            return false;
        }

        // ============================================================================================
        // G42 多段连击：**legacy 退役批·R2 已整链删除**（段规则/段注册表/段运行时/段编辑 API 全删，
        // 效果块恒单段）。本段只留墓碑，防后人照旧索引把段编辑面又建回来。
        // ============================================================================================

        // --------------------------------------------------------------------------------------------
        // 段参数覆盖（`segments.segments[].params`）：编辑 API 与 lint 判据已随机制删除（原实现 = 面板接线
        // + 段注册表合成每段 plan）。以下为历史寻址口径留档，不再有对应代码。
        //
        // 寻址口径：**slot = 列表下标（0 起），不是段号 <c>Index</c>**。
        //   为什么：段号可重复（lint 黄 segment_index_duplicated）也可越界（黄 segment_index_out_of_range），
        //   列表下标恒唯一 ⇒ 面板「每段一行」的控件不会串到别的段。段号本身经 Get/SetSegmentIndex 单独读写，
        //   SetSegmentIndex **不拦**重复/越界（拦了作者就没法复现/修 lint 黄，也没法故意造黄验证）。
        // 空位约定：越界 slot 的 GetSegmentIndex 返回 0（合法段号 &gt;=1，MinOnly(1)）⇒ 面板以 0 判枚举终止，
        //   不另要一个「条目数」API；GetSegmentParamCount 对空位返回 0。
        // 值口径：params 值一律字符串（与 payload params 同形状）；**null = 删键**（与 SetPayloadParam 逐字同口径，
        //   空串是合法值不删），与 lint/运行时的「已配置但为空」判据不冲突。
        // 判据单源：候选键并集走 <see cref="SegmentParamKeyCandidates"/>（= lint 红 segment_param_unknown_key 的同一张
        //   SkillParamRules.IsPayloadKeyConsumedByKind 表），禁 UI 层自写并集；写入路径不拦未知键（与 SetPayloadParam 一致：
        //   手写 JSON 造成的红态要能在编辑器里看见并修掉，而不是被静默回弹）。
        // --------------------------------------------------------------------------------------------

        // ============================================================================================
        // 效果块参数展开（payload 卡展开编辑接线）
        // ============================================================================================

        public static SkillPayloadKind GetPayloadKind(SkillDefV3 def, int index)
        {
            return PayloadKindAt(def != null ? def.Payloads : null, index);
        }

        public static string GetPayloadParam(SkillDefV3 def, int index, string key)
        {
            return PayloadParamAt(def != null ? def.Payloads : null, index, key);
        }

        /// <summary>效果块参数字段键（Ordinal 排序，确定性；供展开编辑 UI 逐行渲染）。</summary>
        public static List<string> GetPayloadParamKeys(SkillDefV3 def, int index)
        {
            return PayloadParamKeysAt(def != null ? def.Payloads : null, index);
        }

        // ============================================================================================
        // 卡片选中 → 参数面板分派组（23 单：全卡可点切换；纯核心，UI 据此决定渲染哪种可编辑参数行）
        // ============================================================================================

        /// <summary>卡片节点种类 → 参数面板分派组（None=顶层字段列表）。</summary>
        public enum SkillForgeParamGroup
        {
            None = 0,
            TargetingParams = 1,
            DeliveryParams = 2,
            Payload = 3,
            SpecialHandler = 4,
            PhaseHooks = 5,

            /// <summary>触发层（片 5b-1，S5/H9：卡片流兼作五层导航器）。</summary>
            TriggerParams = 6,

            /// <summary>被动层（片 5b-1；条件 + 属性加成，仅被动技）。</summary>
            PassiveLayer = 7,

            /// <summary>
            /// 基础层（批 C P3a 单档化）：common 层参数 + 根层区段 + 身份/演出组。
            /// **禁复用 None**（None 是「顶层字段列表」语义，P3c 前仍活着）；新开一格才能把
            /// 「基础卡」与「未选卡」彻底分开。
            /// </summary>
            CommonLayer = 8,
        }

        /// <summary>卡片选中组切换：节点种类映射到参数面板分派组（纯函数，xUnit 锁定）。</summary>
        public static SkillForgeParamGroup ParamGroupOf(SkillForgeCardKind kind)
        {
            switch (kind)
            {
                case SkillForgeCardKind.Targeting: return SkillForgeParamGroup.TargetingParams;
                case SkillForgeCardKind.Delivery: return SkillForgeParamGroup.DeliveryParams;
                case SkillForgeCardKind.Payload: return SkillForgeParamGroup.Payload;
                case SkillForgeCardKind.Handler: return SkillForgeParamGroup.SpecialHandler;
                case SkillForgeCardKind.Phase: return SkillForgeParamGroup.PhaseHooks;
                case SkillForgeCardKind.Trigger: return SkillForgeParamGroup.TriggerParams;
                case SkillForgeCardKind.Passive: return SkillForgeParamGroup.PassiveLayer;
                case SkillForgeCardKind.Common: return SkillForgeParamGroup.CommonLayer;
                default: return SkillForgeParamGroup.None;
            }
        }

        /// <summary>参数字典前缀（targeting→"target_params."、delivery→"delivery_params."；其余返回 null）。</summary>
        public static string ParamDictPrefixOf(SkillForgeCardKind kind)
        {
            switch (kind)
            {
                case SkillForgeCardKind.Targeting: return SkillForgeFieldAccess.TargetParamsPrefix;
                case SkillForgeCardKind.Delivery: return SkillForgeFieldAccess.DeliveryParamsPrefix;
                default: return null;
            }
        }

        /// <summary>固定阶段卡主枚举字段（targeting→"targeting"、delivery→"delivery"；其余返回 null）。
        /// D3 单：点瞄准/投送卡先渲染该主枚举下拉，再列参数字典行（此前只渲染字典行缺主枚举）。</summary>
        public static string StageMainEnumFieldOf(SkillForgeCardKind kind)
        {
            switch (kind)
            {
                case SkillForgeCardKind.Targeting: return "targeting";
                case SkillForgeCardKind.Delivery: return "delivery";
                default: return null;
            }
        }

        /// <summary>该字段是否为固定阶段卡主枚举（切换后需刷新参数字典区；D3 单）。</summary>
        public static bool IsStageMainEnumField(string field)
        {
            return field == "targeting" || field == "delivery";
        }

        // ============================================================================================
        // D3 真修：主枚举值 → 参数字典种子（键→默认值）；切换主枚举时按新值重建字典参数集。
        // 种子键/默认值依据 SkillPrimitivePlan 消费 + SkillDefV3TemplateSeeds 真实数据（施工核实）。
        // empower 的 window_type/window_count 在顶层 Empower 对象（SkillDefV3.Empower），非 delivery_params，故无字典种子键。
        // ============================================================================================

        /// <summary>主枚举值 → 参数字典种子（键→默认值；未知值返回空集合）。</summary>
        /// <param name="deliveryWire">
        /// 当前技能的投送形态线值（可空）。只有它才决定「形态相关键」要不要落种：
        /// `targeting_phase` 只对「持续引导」有意义（引导每 tick / 释放重查才有区别），
        /// 非引导技写它 = lint 永远黄且玩家无法消黄（29/26973 #5），因此非引导一律不落该键。
        /// </param>
        public static IReadOnlyDictionary<string, string> SeedParamDefaults(SkillForgeCardKind kind, string enumWire, string deliveryWire = null)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (kind == SkillForgeCardKind.Targeting)
            {
                switch (enumWire)
                {
                    case "allies_radius": map["radius"] = "5"; break;
                    case "enemy_front_single": map["angle"] = "45"; map["range"] = "8"; break;
                    case "enemy_cone": map["angle"] = "45"; map["range"] = "8"; break;
                    case "enemy_circle_self": map["radius"] = "5"; break;
                    case "enemy_circle_point": map["radius"] = "5"; map["range"] = "8"; break;
                    case "enemy_line": map["length"] = "12"; map["width"] = "2"; break;
                    case "world_terrain": map["radius"] = "8"; map["range"] = "8"; break;
                    // self：无参数
                }
                // 06 瞄准扩展键：落种防 RebuildParamDictFor 静默删；缺省语义按 D10/D14 拍板
                if (enumWire != "self" && map.Count > 0) SeedTargetingExtras(map, enumWire, deliveryWire);
            }
            else if (kind == SkillForgeCardKind.Delivery)
            {
                switch (enumWire)
                {
                    case "projectile":
                        map["count"] = "1";
                        // legacy 退役批·R4c（乙：留口标已废弃）：`pattern` 运行期零消费（散开角自动 = (数量−1)×12°），
                        // 照 `inverse_target_scale` 先例**只摘写侧种子、不删语法白名单**——落种 = 每张新建投射卡
                        // 出厂就带一个零消费死键 + 一条 `legacy_key_deprecated` 黄（玩家没有 UI 行能删它）。
                        // R1c/D3 残余键：穿透开关（0 = 不穿透 = 旧行为；消费 `IsFlagOn(map,"pierce")`，
                        // 缺省关 = false，与 SkillPrimitivePlan:1059 同一口径）
                        map["pierce"] = "0";
                        // 07 弹道参数包：缺省=旧行为（直线无重力/无弹射/无追踪/无存续/默认命中半径/默认武器尺寸）
                        map["spawn_height"] = "0";
                        map["fall"] = "0";
                        map["gravity"] = "0";
                        map["homing"] = "0";
                        map["bounce"] = "0";
                        map["lifetime"] = "0";
                        map["hit_radius"] = "0";
                        map["weapon_scale"] = "1";
                        // 07 refine#4 P0：原版造型也落种（空串 = 未设 = 自制造型哨兵，照 hit_radius=0 范例）。
                        // 不落这个键 → 重选投送枚举重建参数时 prefab 会被 RebuildParamDictFor 静默删掉。
                        map[SkillVanillaProjectileCatalog.ParamKey] = "";
                        // R4-b/C28：原版**武器**造型同口径落种（空串 = 未设 = 手持/武魂兜底旧链路）。
                        // 不落它会重蹈 prefab 的覆辙：重建参数字典时 weapon_prefab 被静默删掉。
                        map[SkillVanillaWeaponCatalog.ParamKey] = "";
                        break;
                    case "chain_jump": map["distance"] = "8"; break;
                    case "dash_move":
                        // 模块组装化批 B4（R7「形态独立」）：**不再落 mode**。旧种子 `mode=shadow_dash` 是
                        // 「dash_move ≡ special_traversal」时代的产物（形态只能靠 mode 表达）；B4 起形态是
                        // 投送卡「自身位移」子层里的独立下拉（effect.dash.form，缺省 none = 纯位移），
                        // 而 mode=shadow_dash 会给每张新建位移卡**默默加上幽影闪袭**（0.45s 无敌 + 穿怪）——
                        // 作者没选的东西不该出厂。写侧「form=none ⇒ 删 mode 键」与这里同口径。
                        // 08 位移距离语义(G15)：fixed = 固定最远（旧行为）
                        map["distance_mode"] = "fixed";
                        // 08 传送目的地(G3)：none = 不传送（旧行为）——不落这个键的话，
                        // 切主枚举重建参数时 destination_mode 会被 RebuildParamDictFor 静默删键
                        map["destination_mode"] = "none";
                        // 08 传送门(mode=portal)：duration 存续 / count 门实体数 / radius 触发半径。
                        // 三个缺省值全部从规则常量取源（30s / 2 / 1.5m），防编辑器缺省与运行时缺省漂移。
                        map["duration"] = SkillParamSyntax.Fmt(SkillPortalRules.DefaultLifetimeSeconds);
                        map["count"] = SkillPortalRules.DefaultMaxPortals.ToString();
                        map["radius"] = SkillParamSyntax.Fmt(TraversalRules.DefaultPortalRadiusMeters);
                        break;
                    case "persistent_zone":
                        map["tick_interval"] = "1"; map["radius"] = "5";
                        // R1c/D3 残余键（persistent_zone 专属，形态归属单源 IsDeliveryKeyAllowed）：
                        // trigger_on_enter 0 = 进不去不触发（旧行为，消费 d.TriggerOnEnter）。
                        // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）：`follow_caster` 默认关、**不落种**
                        //（开 = 写 "1" / 关 = 删键，同 toggle_origin；面板点开关才写键；写侧不落种也没有废弃黄）。
                        map["trigger_on_enter"] = "0";
                        break;
                    case "channel_hold":
                        // 片 4c-1（Q19 乙 / B18）+ 退役批·R2b：反比缩放整条退役（机制 + 数据 + 落种 + 迁移分支全清），
                        // 新建引导卡**不落**任何反比缩放键（落种 = 出厂一个零消费死键）。
                        map["lock_move"] = "1";
                        // 28 单 C36 / F3 方案 A：引导态 count **不落种**，改按保留键处置。
                        // R2-0/F3 实测：通用 channel_hold 走 DdPrimitiveChannel，全文件不读 Delivery.Count；
                        // 读它的是钩子分支（哪几个钩子读 = SkillParamRules.IsDeliveryCountConsumedBy 一处单源，
                        // 此处不抄名单）——即它不是形态级消费。
                        // 旧种子 count=12 让每张新建引导卡出厂就带一个「只有配钩子才有用」的键（lint 黄随之出厂）。
                        // 现口径：玩家写过就留（保留键一族）、没写不补；要配读 count 的钩子时自行添加（列表见 docs §5）。
                        break;
                    // reactive_window：必需键 window 由下方单源表落；instant 校验要求空字典；empower 状态机在顶层 Empower 对象
                    case "reactive_window": break;
                    // instant：无参数
                }
                // R2-0/F2 单源：投送**必需键**从 DeliveryRequiredKeys 表落种（与 lint 红
                // RDeliveryRequiredKeyMissing、语法层 SkillParamRules.TryValidateDeliveryParams 的 per-shape
                // RequireKey 三方同一张表）。缺这些键 = 整条技能编译失败、运行时只写一条 LogWarning 后静默消失。
                // 旧实现把它们手写在上面 switch 里 ⇒ 与校验/文档各写一份，multi_hit 时代就是这么落错成 3 倍伤害的（F1）。
                SkillDelivery shape;
                bool shapeParsed = SkillV2Enums.TryParseDelivery(enumWire, out shape);
                if (shapeParsed)
                {
                    var required = DeliveryRequiredKeys.ForShape(shape);
                    for (int i = 0; i < required.Count; i++)
                    {
                        DeliveryRequiredParam req = required[i];
                        if (!map.ContainsKey(req.Key)) map[req.Key] = req.DefaultValue;
                    }
                }
                // R1c/D3 残余键：充能次数（全形态共享键）。1 = 旧行为——整数键 min 1，消费端
                // `d.Charges > 0 ? d.Charges : 1`（SkillPayloadExecutor.ApplyReactiveWindow:273 /
                // SkillPrimitiveComponents 持续域:953），口径见 docs/参数契约.md §8.3。
                // instant/empower 校验要求空字典 ⇒ 用 map.Count>0 闸门，不往空形态里写。
                if (map.Count > 0) map["charges"] = "1";
            }
            return map;
        }

        /// <summary>
        /// R1c/D3：**保留键**（用户写过就留，未写不落默认）——那些「旧行为缺省值不可表达」的参数键。
        /// 为什么需要这一层：<see cref="SeedParamDefaults"/> 只能落「校验接受的旧行为缺省」；
        /// 而下面四类键的旧行为缺省是 0，语法层却把 0 判非法（正数键 min&gt;0 / 整数键 min 1）：
        /// <list type="bullet">
        /// <item>`max_targets`：0 = 不设上限（SkillTargetQuery.ToResult:1006 `maxTargets > 0 ?`），
        ///   但 `CheckInteger(..., 1, ...)` 拒 0；落任何整数都会真的砍目标数 = 改掉旧行为。</item>
        /// <item>`delay`：0 = 立即生效（SkillPrimitivePlan:1048），但它在 `s_deliveryPositive` 里（min&gt;0）。</item>
        /// <item>`splash_radius`（projectile）：0 = 不溅射（:1058），同样 min&gt;0。</item>
        /// <item>`drain_per_sec`（persistent_zone）：0 = 不扣魂（:1064），同样 min&gt;0。</item>
        /// </list>
        /// 落 0 会写红（「落种与校验不得打架」），所以正确做法是**不落默认、但不静默删用户写的值**：
        /// 只要新主枚举仍然接受该键（形态归属单源 IsDeliveryKeyAllowed），就原样保留。
        /// R1c-r4：本形态是否「不接受任何参数」的判定单源 = <see cref="ShapeAcceptsNoParams"/>。
        /// 28 单 C36（F3 方案 A）又添一类、但理由不同：`count`（引导态）不是「0 不可表达」，
        /// 而是「通用引导路径不读这个键」（读者只存在于部分 `special_handler` 钩子里，
        /// 名单单源 = <see cref="SkillParamRules.IsDeliveryCountConsumedBy"/>，本注释不重复列全集）——
        /// 落种会让 lint 黄随新卡出厂，故同样归入保留键；判据与 lint **同一个函数**
        /// （禁两处各写一份「谁读 count」）。
        /// </summary>
        public static IReadOnlyList<string> SeedCarryOverKeys(SkillForgeCardKind kind, string enumWire)
        {
            var list = new List<string>(4);
            if (kind != SkillForgeCardKind.Delivery && kind != SkillForgeCardKind.Targeting) return list;
            // R1c-r4 收敛：「本形态不接受任何参数」的判定**单源** = ShapeAcceptsNoParams（真源是
            // SkillParamRules.TryValidateDeliveryParams / TryValidateTargetParams，切换时的别名例外 G1 也用它）。
            // 此处**不再**手写第二份 instant/empower/none（+ 瞄准 self/none）清单：两处各写一份
            // 就是「改一边漏一边」的断环（校验改了、保留键没改 ⇒ 落回「lint 绿但编译失败」的旧坑）。
            // 空串 / 解析不出的枚举 = 没有形态信息（坏枚举本身已写红）⇒ 不保留任何键（旧行为不变）。
            if (string.IsNullOrEmpty(enumWire)) return list;
            if (ShapeAcceptsNoParams(kind, enumWire)) return list;
            // 退役批 R3a：target_params 无任何「切换形态后要保留」的共享键
            // （max_targets/offset/inner_radius/hover_unit/max_height_diff 机制已删，其余键都是形态专属必需键）。
            if (kind == SkillForgeCardKind.Targeting) return list;
            SkillDelivery delivery;
            if (!SkillV2Enums.TryParseDelivery(enumWire, out delivery)) return list;
            list.Add("delay");
            if (delivery == SkillDelivery.Projectile) list.Add("splash_radius");
            if (delivery == SkillDelivery.PersistentZone) list.Add("drain_per_sec");
            // 模块组装化批 B4：dash_move 的形态键 `mode` 改归**保留键**——它是「特殊形态」（charge/shadow_dash/
            // swap/ally_guard…）而不是位移必需参数。旧种子 `mode=shadow_dash` 会给每张新建位移卡默默选上
            // 「幽影闪袭」（0.45s 无敌 + 穿怪）；现在面板不替作者选（表单缺省 none），玩家写过就原样保留、
            // 也能在添加行里手动加（写侧 effect.dash.form 的 "none" 走删键，与这里同口径）。
            if (delivery == SkillDelivery.DashMove) list.Add(TraversalRules.ModeParamKey);
            // C36（28 单/F3 方案 A）：channel_hold 的 `count` 不是形态级消费（只有配「读 count 的钩子」才生效，
            // 全集见 SkillParamRules.IsDeliveryCountConsumedBy）⇒ 通用引导不落种，改写保留键。
            // 落种侧不知道钩子（新卡还没选），按「无钩子」问同一个单源函数。
            if (!SkillParamRules.IsDeliveryCountConsumedBy(delivery, SkillSpecialHandler.None)) list.Add("count");
            return list;
        }

        /// <summary>
        /// 06 瞄准扩展键的落种（防 `RebuildParamDictFor` 切主枚举时静默删）。
        /// 缺省语义按拍板稿：D10 选目标时机 = release（释放时重查）；G14③ 点选型超距 = clamp（截断+回显）。
        /// 其余键均取「等同旧行为」的安全缺省；**未写这些键的基线技能**不受任何影响。
        /// </summary>
        private static void SeedTargetingExtras(Dictionary<string, string> map, string enumWire, string deliveryWire)
        {
            // `targeting_phase` 只在引导形态落种（26973 #5：非引导技写这个键 = lint 永远黄，用户无法消黄；
            // 重选瞄准若又写回，等于把噪声钉死）。判断单源 = 与 lint 同一条「谁消费 targeting_phase」规则。
            if (IsChannelDelivery(deliveryWire)) map["targeting_phase"] = "release";
            map["sort_by"] = "nearest";
            map["creature_filter"] = "auto";
            map["include_players"] = "auto";
            map["line_of_sight"] = "0";

            // 中心点三态：只属于圆域类（形态归属由 SkillPrimitivePlan 硬校验）
            if (enumWire == "allies_radius" || enumWire == "enemy_circle_self"
                || enumWire == "enemy_circle_point" || enumWire == "world_terrain")
            {
                map["center"] = "auto";
            }

            // 超距行为 / 地图选点：只属于点选类
            if (enumWire == "enemy_circle_point" || enumWire == "world_terrain")
            {
                map["over_range"] = "clamp";
                map["map_point"] = "0";
            }
        }

        /// <summary>`deliveryWire` 是否「持续引导」形态线值（大小写/空白不敏感；空 = 不是）。</summary>
        private static bool IsChannelDelivery(string deliveryWire)
        {
            if (string.IsNullOrEmpty(deliveryWire)) return false;
            return string.Equals(deliveryWire.Trim(), SkillV2Enums.ToWire(SkillDelivery.ChannelHold), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 主枚举值→参数字典**可编辑键**（有序，供添加行下拉候选；D4 单）。
        /// R1c：= 种子键 ∪ 保留键。保留键（<see cref="SeedCarryOverKeys"/>）虽然不能落种
        /// （旧行为缺省 0 会被校验拒），但必须能被手动添加——否则这些键在面板上既不会自带、也加不进来，
        /// 等于对玩家不存在（max_targets / delay / splash_radius / drain_per_sec）。
        /// 退役批·R2b（死键清）：原「别名不进候选」口径随别名 `traversal_mode` 退役作废——
        /// 该键已不在语法白名单，候选里只有规范键 `mode` 一种写法。
        /// </summary>
        public static IReadOnlyList<string> SeedParamKeys(SkillForgeCardKind kind, string enumWire, string deliveryWire = null)
        {
            var seeds = SeedParamDefaults(kind, enumWire, deliveryWire);
            var keys = new List<string>(seeds.Count + 4);
            foreach (var kv in seeds) keys.Add(kv.Key);
            var carry = SeedCarryOverKeys(kind, enumWire);
            for (int i = 0; i < carry.Count; i++)
            {
                if (!keys.Contains(carry[i])) keys.Add(carry[i]);
            }
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        // ============================================================================================
        // 11 语义键种子区（R3a2 后只剩 mark，且 mark 的正确种子是「不落键」）
        // legacy 退役批 R3a2：stack_mode / immune_window / cleanse_tag / first_tick_delay / reaction
        // 五键机制已删（连同其旧行为缺省种子）；余下唯一语义键 `mark` 的缺省就是「未启用」——
        // 任何占位串都会把「未启用」变成「启用」，所以种子表为空表、预填恒 null。
        // 说明：payload params 不经过 RebuildParamDictFor（该函数只重建 target/delivery 两个字典），
        // 因此语义键**不存在**被静默删键的路径；本区仅供「添加行」给出法缺省值与自检遍历。
        // ============================================================================================

        /// <summary>语义键的旧行为缺省值表（R3a2 起为空：唯一键 `mark` 的正确种子是「不落键」）。</summary>
        public static IReadOnlyDictionary<string, string> SeedPayloadSemanticDefaults()
        {
            return EmptyPayloadSeeds;
        }

        private static readonly IReadOnlyDictionary<string, string> EmptyPayloadSeeds =
            new Dictionary<string, string>(0, StringComparer.Ordinal);

        /// <summary>
        /// 添加行「值」输入框的预填文本：语义键一律 null = 保持空（`mark` 未启用）。
        /// </summary>
        public static string SeedPayloadSemanticValue(string key)
        {
            if (!PayloadSemanticsKeys.IsSemanticKey(key)) return null;
            return null;
        }

        /// <summary>G1 收口片：预填值看 kind——本 kind 不消费的语义键返回 null（不预填，添加行会硬拒它）。</summary>
        public static string SeedPayloadSemanticValue(SkillPayloadKind kind, string key)
        {
            if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, key)) return null;
            return SeedPayloadSemanticValue(key);
        }

        /// <summary>语义键的有序清单（添加行候选 / 自检矩阵遍历用）。</summary>
        public static IReadOnlyList<string> SeedPayloadSemanticKeys()
        {
            var keys = new List<string>(PayloadSemanticsKeys.All);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        // ============================================================================================
        // 09 实体面八键种子区（召唤/护盾/领域）：与上面 11 六键区同口径——
        //   * payload params 不经 RebuildParamDictFor（只重建 target/delivery 两字典），所以**不存在静默删键**路径；
        //   * 本区只给「旧行为缺省值」一个口径源，供自检/测试与编辑器添加行预填用。
        //     面板 payload 添加行已接预填（W1 A2，2026-12-04）：统一入口 `SeedPayloadAddRowValue(kind,key)`，
        //     不再由 UI 层重写第二套缺省值；未启用三键 + `unit` 仍按「不落键」返回 null。
        //   * 未启用的键（field_tag/shatter/shatter_radius）正确种子是「不落键」——任何占位串都会把「未启用」变成「启用」。
        // ============================================================================================

        /// <summary>09 八键区旧行为缺省值（未启用键不在表中 = 不落键；m13 的 `unit` 就属这一类：空串 = 幻影）。</summary>
        public static IReadOnlyDictionary<string, string> SeedPayloadEntityDefaults()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillEntityParamKeys.Formation, SkillFormationVocabulary.ToWire(SkillFormationMode.Single) },
                { SkillEntityParamKeys.Refresh, SkillShieldRefreshVocabulary.ToWire(ShieldRefreshMode.Add) }
            };
            return map;
        }

        /// <summary>09 八键的有序清单（添加行候选 / 自检矩阵遍历用）。</summary>
        public static IReadOnlyList<string> SeedPayloadEntityKeys()
        {
            var keys = new List<string>(SkillEntityParamKeys.All);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        /// <summary>09 添加行「值」预填（看 kind：本 kind 不消费的键返回 null，添加行会硬拒它）。</summary>
        public static string SeedPayloadEntityValue(SkillPayloadKind kind, string key)
        {
            if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, key)) return null;
            var seeds = SeedPayloadEntityDefaults();
            string value;
            return seeds.TryGetValue(key, out value) ? value : null;
        }

        /// <summary>

        /// <summary>
        /// melee-empower-qi S1（S5a 恢复）：`launch_projectile` 的落种值（目前只有 `direction=auto`）。
        /// 为什么不是必需键：本 kind 全键有缺省（spec §3.1.2「全缺省 ⇒ 一把水平前飞月牙剑气」），
        /// 所以 <see cref="PayloadRequiredKeys.ForKind"/> 返回空集；但切到该 kind 时**什么都不落**会让
        /// 「方向」这一栏空着，作者看不出「不写 = 跟随动作」。这里显式落一枚语义最明确的种子
        /// （先例 = teleport_targets 落 `destination_mode=to_caster`，docs/参数契约.md §6）。
        /// 键名/取值全部引用 <see cref="SkillLaunchParams"/> 常量，禁在编辑器层另写一份字面量。
        /// </summary>
        public static IReadOnlyDictionary<string, string> SeedPayloadLaunchDefaults()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillLaunchParams.DirectionKey, SkillLaunchParams.DirectionAuto }
            };
            return map;
        }

        /// <summary>launch 落种/添加行预填（看 kind：本 kind 不消费的键返回 null = 不预填）。</summary>
        public static string SeedPayloadLaunchValue(SkillPayloadKind kind, string key)
        {
            if (kind != SkillPayloadKind.LaunchProjectile) return null;
            if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, key)) return null;
            var seeds = SeedPayloadLaunchDefaults();
            string value;
            return seeds.TryGetValue(key, out value) ? value : null;
        }

        /// <summary>
        /// C 波 · S6（C6）：`foot_platform` 的落种值（`platform_mode=air`）。全键有缺省（ForKind 空集），
        /// 落这一枚只为让「平台模式」栏可见（不写 = 同一行为）。键名/取值引用
        /// <see cref="FootPlatformRules"/> 常量，禁在编辑器层另写一份字面量。
        /// </summary>
        public static IReadOnlyDictionary<string, string> SeedPayloadPlatformDefaults()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { FootPlatformRules.ModeKey, FootPlatformRules.AirWire }
            };
            return map;
        }

        /// <summary>
        /// C 波 · S6（C7）：`air_jump` 的落种值（`air_jump_count=缺省段数`）。同 launch 先例：
        /// 落这一枚只为让「空中跳次数」栏可见（不写 = 同一行为）。
        /// </summary>
        public static IReadOnlyDictionary<string, string> SeedPayloadAirJumpDefaults()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { AirJumpRules.CountKey, AirJumpRules.DefaultCount.ToString(System.Globalization.CultureInfo.InvariantCulture) }
            };
            return map;
        }

        /// <summary>platform / air_jump 落种/添加行预填（看 kind：本 kind 不消费的键返回 null = 不预填）。</summary>
        public static string SeedPayloadPlatformAirJumpValue(SkillPayloadKind kind, string key)
        {
            if (!SkillParamRules.IsPayloadKeyConsumedByKind(kind, key)) return null;
            if (kind == SkillPayloadKind.FootPlatform)
            {
                var seeds = SeedPayloadPlatformDefaults();
                string value;
                return seeds.TryGetValue(key, out value) ? value : null;
            }
            if (kind == SkillPayloadKind.AirJump)
            {
                var seeds = SeedPayloadAirJumpDefaults();
                string value;
                return seeds.TryGetValue(key, out value) ? value : null;
            }
            return null;
        }

        /// <summary>
        /// payload 添加行「值」缺省（**面板生产消费的唯一入口**，三种种子族合一）：
        /// 实体面八键种子（formation=single / refresh=add / field_finisher=0 / overflow=0）→ 语义六键种子
        /// （immune_window=0 / first_tick_delay=0 / stack_mode=stack 等）→ launch 种子（direction=auto）。
        /// 三族键不相交，按这个顺序只为可读（先实体后语义再 launch）。
        /// 返回 null = **不预填**（本 kind 不消费该键 / 该键正确缺省就是「不落键」——如 field_tag/shatter/
        /// shatter_radius/unit：任何占位串都会把「未启用」变成「启用」）。
        /// 添加行拿到 null 时保持空值，提交空值仍由 <see cref="TryAddPayloadParam"/> 硬拒（不替玩家编值）。
        /// </summary>
        public static string SeedPayloadAddRowValue(SkillPayloadKind kind, string key)
        {
            string entity = SeedPayloadEntityValue(kind, key);
            if (entity != null) return entity;
            string semantic = SeedPayloadSemanticValue(kind, key);
            if (semantic != null) return semantic;
            // melee-empower-qi S1（S5a 恢复）：launch_projectile 的 direction=auto 预填（未手选时钮上显示/提交同源取它）
            string launch = SeedPayloadLaunchValue(kind, key);
            if (launch != null) return launch;
            // C 波 · S6（C6/C7）：platform_mode=air / air_jump_count=缺省段数预填
            return SeedPayloadPlatformAirJumpValue(kind, key);
        }

        /// <summary>
        /// 枚举键添加行的**有效值**（未手选 → 种子缺省）：面板「钮上显示值」与「提交到字典的值」
        /// 必须同源走本函数，否则会出现「钮上显示 single、提交却是空串被拒」的分裂（W1 A2 硬约束）。
        /// <paramref name="picked"/> 非空 ⇒ 手选优先原样返回；否则取 <see cref="SeedPayloadAddRowValue"/>，
        /// 无种子（unit 等「不落键」键）返回 ""，由 <see cref="TryAddPayloadParam"/> 按空值硬拒——不替玩家编值。
        /// </summary>
        public static string AddRowEnumValue(string picked, SkillPayloadKind kind, string key)
        {
            if (!string.IsNullOrEmpty(picked)) return picked;
            return SeedPayloadAddRowValue(kind, key) ?? "";
        }

        /// <summary>
        /// 效果块参数键候选（按当前效果块 kind 过滤；G1 收口片：只显本 kind 会消费的键，
        /// per-kind 放行单源在 <see cref="SkillParamRules.IsPayloadKeyConsumedByKind"/>）。
        /// </summary>
        public static IReadOnlyList<string> PayloadParamKeyCandidates(SkillPayloadKind kind)
        {
            var list = new List<string>(SkillParamRules.PayloadParamKeys.Count);
            for (int i = 0; i < SkillParamRules.PayloadParamKeys.Count; i++)
            {
                string key = SkillParamRules.PayloadParamKeys[i];
                if (SkillParamRules.IsPayloadKeyConsumedByKind(kind, key)) list.Add(key);
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        // ============================================================================================
        // D6 单（历史）：卡片编辑器按三档过滤参数键——批 C P3a 单档化后**过滤阈值已死**（见 IsParamKeyVisibleInTier）
        // ============================================================================================

        /// <summary>
        /// **专家档专属**参数键：只在专家档出现，基础/高级都藏。
        /// 理由与顶层专家档归属同一条（极大自定义藏第二层；名单随退役批·R2b 的 vestigial Tier 类型一起清）：
        /// 这几个键的语义不是「把数值调大调小」，而是换一套运行语义（窗口如何计时/到期），
        /// 摆在高级参数面会让只想调手感的玩家莫名其妙。先例 = 顶层 empower 块整体归专家档。
        /// </summary>
        private static readonly IReadOnlyList<string> s_expertParamKeys = new string[0];

        /// <summary>该参数键是否专家档专属（基础/高级都不可见）。</summary>
        public static bool IsExpertParamKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < s_expertParamKeys.Count; i++)
            {
                if (string.Equals(s_expertParamKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 参数键是否可见——**批 C P3a（2026-12-11）单档化：恒 true**。
        /// <para>原三档语义（基础只看高频键 / 高级非专家 / 专家全量）随档位切换器一起退役：只剩一档 = 全参数可见
        /// （尘拍「全参数可见 = 计价面 + 诚实闸门」）。函数本体保留是为了**单一入口**不被各调用点自写 true，
        /// 同时保留存量测试的调用面（语义从「按档过滤」改“不再过滤”）。</para>
        /// <para><see cref="IsExpertParamKey"/> 与 <c>s_expertParamKeys</c> 仍保留：它们表达的是「键的归属语义」
        /// （原与顶层专家档名单同源，该名单随退役批·R2b 清），供测试查，不参与可见性判定。</para>
        /// </summary>
        public static bool IsParamKeyVisibleInTier(string key)
        {
            return true;
        }

        /// <summary>
        /// D3 单：下拉浮层 Canvas 排序值（预览带之上 + ModalDelta，即 gui+90）。
        /// 修法核心：浮层建完立即按当前 InventoryGui 抬升（不写死 Fallback 600，防 invGui≥551 时被面板/预览卡压住）。
        /// </summary>
        public static int DropdownSortingTarget(int invGuiSortingOrder)
        {
            return PhantomChoiceSorting.Raise(invGuiSortingOrder,
                PhantomChoiceSorting.Margin + PhantomChoiceSorting.PreviewBandDelta + PhantomChoiceSorting.ModalDelta,
                PhantomChoiceSorting.Fallback + PhantomChoiceSorting.PreviewBandDelta + PhantomChoiceSorting.ModalDelta);
        }

        /// <summary>
        /// 主枚举切换后重建参数字典（清旧键 + 补新枚举种子键默认值，兼容键保留原值）。返回是否有变化。
        /// 只重写 target_params / delivery_params 字典本身，不改主枚举字段。
        ///
        /// R1c「不静默删键」三条口径（此前只有种子集一条，凡不在种子里的键一律删——玩家填的键凭空消失）：
        ///  1. **种子键**：<see cref="SeedParamDefaults"/> 给出「校验接受的旧行为缺省」；
        ///  2. **保留键**：<see cref="SeedCarryOverKeys"/> —— 旧行为缺省不可表达（0 但校验拒 0）的键，
        ///     用户写过就原样留下，没写也不落默认（落 0 会写红）；
        ///  3. **别名键**：`traversal_mode` 这类规范键的别名不因切换主枚举而删；且别名已承载语义时
        ///     不再补规范键的默认值，避免造出双写（运行时规范键优先会把用户的值静默吃掉）。
        ///     **例外（R1c-r3/G1）**：新形态在语法层「不接受任何参数」（instant/empower/none 投送、
        ///     self/none 瞄准，要求空字典）时，别名与保留键一样必须移除——见 <see cref="ShapeAcceptsNoParams"/>。
        /// 仍然会删的是「新主枚举真的不消费/不接受的键」——那是切换主枚举的本意；面板切换前先 AfterEdit 压快照，
        /// 切换后重建参数字典清残留键可撤销（payload 切换另有「切换将移除 N 键」人话通知，见 RemovedPayloadKeysNotice）。
        /// <para>A4（2026-12-16）：<paramref name="preserveReactiveModifiers"/> = true 时额外把受击修饰键组
        /// （单源 <see cref="SkillReactiveRules.ReactiveModifierParamKeys"/>：reactive_window=1 + hit_timing/window/charges）
        /// 视为保留键——它们是触发方式 reactive_window 在 delivery_params 写入的合法负载（语法层例外判据
        /// <see cref="SkillParamRules.IsReactiveModifierOnlySet"/>），触发切换后重建投送字典时不可误删；
        /// 其余形态（instant/channel_hold/empower）切换时为 false，残留的受击/引导键按原口径清掉。</para>
        /// </summary>
        public static bool RebuildParamDictFor(SkillDefV3 def, SkillForgeCardKind kind, string enumWire,
                                               bool preserveReactiveModifiers = false)
        {
            if (def == null) return false;
            Dictionary<string, string> dict = kind == SkillForgeCardKind.Targeting ? def.TargetParams
                : kind == SkillForgeCardKind.Delivery ? def.DeliveryParams
                : null;
            if (dict == null) return false;

            // 区域跟随恢复批（zone-follow §4.6 入口②）：目标卡主枚举切换后，若新目标方式不允许跟随
            //（远程选点 enemy_circle_point）自动删 follow_caster 键（幂等单源 ZoneFollowRules.ClearIfNotAllowed；
            // 与 ForgePanelLayerMap.TryWriteTargetKind 入口① 同一判据，禁第二份）。
            if (kind == SkillForgeCardKind.Targeting)
            {
                SkillTargeting newTargeting;
                if (SkillV2Enums.TryParseTargeting(enumWire, out newTargeting))
                    ZoneFollowRules.ClearIfNotAllowed(def, newTargeting);
                else
                    ZoneFollowRules.ClearIfNotAllowed(def);
            }

            // 目标卡的形态相关落种要按**当前投送形态**决定（targeting_phase 只在引导技落种）
            //
            // 片 B2（模块组装化批 2）：**引导载体行**（触发=按住引导）的编码有两形：
            //   · 无载体 ⇒ legacy `delivery=channel_hold`（面板下拉里表现为 "instant" 选项）；
            //   · 载体=projectile ⇒ `delivery=projectile` + `delivery_params.channel_hold="1"`。
            // 两者都必须落种/保留**通道侧键**（duration/lock_move/interval 与引导专属两键），否则切一次载体
            // 就把 duration 静默删成 0 秒死配置（SeedCarryOverKeys 不知道钩子以外的通道键，所以本处显式保留）。
            bool channelRow = def.Delivery == SkillDelivery.ChannelHold
                              || SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams)
                              || SkillChannelCarrierRules.IsChannelModifierOn(dict);
            // 无载体引导在投送卡上显示为 "instant"（写侧 TryWriteDeliveryKind 会落回 legacy channel_hold）——
            // 落种/必需键/保留键都按引导口径算，与真实形态一致；带载体的引导继续用载体自己的种子。
            string seedWire = channelRow && string.Equals(enumWire, "instant", StringComparison.Ordinal)
                ? SkillV2Enums.ToWire(SkillDelivery.ChannelHold)
                : enumWire;
            string deliveryWire = kind == SkillForgeCardKind.Delivery
                ? seedWire
                : (channelRow ? SkillV2Enums.ToWire(SkillDelivery.ChannelHold) : SkillV2Enums.ToWire(def.Delivery));
            var seeds = SeedParamDefaults(kind, seedWire, deliveryWire);
            var carryOver = SeedCarryOverKeys(kind, seedWire);
            bool changed = false;

            // 退役批·R2b：别名机制（原 mode 的别名 traversal_mode）随死键清全删——SeedAliasCanonicalKey
            // 与 suppressedSeeds 整段移除后，「切换主枚举时给别名让路」这条规则没有对象了（别名已非合法键）。
            // 清旧键（不属于新枚举种子集）：两类键不删——种子键、保留键（SeedCarryOverKeys）。
            var toRemove = new List<string>();
            foreach (var kv in dict)
            {
                if (seeds.ContainsKey(kv.Key)) continue;
                if (ListContains(carryOver, kv.Key)) continue;
                // 片 B2：引导行的通道侧键（标记 + duration/lock_move/interval + 引导专属两键）视为保留键——
                // 它们只在 channelRow 时保留（普通投射物不会被这条规则影响）。
                if (channelRow && kind == SkillForgeCardKind.Delivery
                    && SkillChannelCarrierRules.IsChannelCarrierKey(kv.Key)) continue;
                // A4：受击修饰键组是触发层写入的合法负载（若本次为 reactive_window 触发切换重建）⇒ 保留。
                if (preserveReactiveModifiers && kind == SkillForgeCardKind.Delivery
                    && SkillReactiveRules.IsReactiveModifierKey(kv.Key)) continue;
                toRemove.Add(kv.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                dict.Remove(toRemove[i]);
                changed = true;
            }

            // 补新键（种子键不在当前字典时写入默认值）
            foreach (var kv in seeds)
            {
                if (dict.ContainsKey(kv.Key)) continue;
                dict[kv.Key] = kv.Value;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// R1c-r3/G1：该主枚举形态在语法层是否「不接受任何参数」（要求参数为空字典）。
        /// 单源 = <see cref="SkillParamRules.TryValidateDeliveryParams"/> / <see cref="SkillParamRules.TryValidateTargetParams"/>：
        /// 投送 `instant` / `empower` / `none` 显式要求 `map.IsEmpty`（W2b-5a 已开闸：`empower` 收空参数**是合法的**，
        /// 它只接受空参数、施放语义是「上赋能态」而非发一波载荷）；
        /// 瞄准 `self` 显式要求 `map.IsEmpty`，`none` 同理。
        /// 枚举值解析不出来时返回 false（=不删键）：坏枚举本身已经写红，不该顺手毁掉玩家已填的参数。
        /// </summary>
        private static bool ShapeAcceptsNoParams(SkillForgeCardKind kind, string enumWire)
        {
            if (kind == SkillForgeCardKind.Delivery)
            {
                SkillDelivery delivery;
                if (!SkillV2Enums.TryParseDelivery(enumWire, out delivery)) return false;
                // instant / empower 的清单**转调单源** SkillParamRules.AcceptsNoDeliveryParams（禁第二份）；
                // `none` 单列：它是「投送阶段缺失」，语法层无论如何都拒（另一条错因），
                // 但落种侧同样「不该保留任何键」——两者语义不同，故不塞进同一个返回里。
                if (SkillParamRules.AcceptsNoDeliveryParams(delivery)) return true;
                return delivery == SkillDelivery.None;
            }
            if (kind == SkillForgeCardKind.Targeting)
            {
                SkillTargeting targeting;
                if (!SkillV2Enums.TryParseTargeting(enumWire, out targeting)) return false;
                return targeting == SkillTargeting.Self || targeting == SkillTargeting.None;
            }
            return false;
        }

        /// <summary>键是否在保留键清单里（小清单线性扫，避免每次切换都建 HashSet）。</summary>
        private static bool ListContains(IReadOnlyList<string> keys, string key)
        {
            if (keys == null) return false;
            for (int i = 0; i < keys.Count; i++)
            {
                if (string.Equals(keys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 26b 控件：枚举式参数键 → 选项词表（填写式枚举改真下拉框；中文显示由 SkillForgeFieldLabels.ParamValue 单源）
        // ============================================================================================

        private static readonly IReadOnlyList<string> s_mergedStatEnumOptions = BuildMergedStatEnumOptions();

        // R2-D1/C18：`type` 下拉以前不分 kind，一律给 10 个伤害类型 —— 但 break_terrain 的地形消费端
        // 只认 4 个（chop/pickaxe/slash/pierce，其余静默落 default: blunt），cleanse 只认净化三值
        // ⇒ 旧下拉里的多数选项写进去就是「没人读的键」。三张表各自单源（词表类自己），本处不另抄名单。
        private static readonly IReadOnlyList<string> s_damageTypeOptions = SkillDamageTypeVocabulary.Names;
        private static readonly IReadOnlyList<string> s_cleanseTypeOptions = SkillCleanseVocabulary.Names;
        private static readonly IReadOnlyList<string> s_breakTerrainTypeOptions = SkillBreakTerrainTypeVocabulary.Names;

        /// <summary>
        /// R2-D2b/H2：`stat`/`stat2` 词表的**唯一分派点**（kind → 表）：
        /// 增益块 → <see cref="SkillBuffVocabulary"/>（44 维）、减益块 → <see cref="SkillDebuffVocabulary"/>（6 种），
        /// 其它（含 null）→ null（由调用方决定兜底）。
        /// 以前这个分派在 `BuildStatEnumOptions` 与 `StatEnumOptionsFor` 各写一遍（同语义两处各写）——
        /// 改一处忘一处就是「下拉给的词和校验认的词不一样」；现在只有这一处判 kind，两边都调它。
        /// </summary>
        private static IReadOnlyList<string> StatVocabularyFor(SkillPayloadKind? payloadKind)
        {
            if (payloadKind == SkillPayloadKind.ApplyBuff) return SkillBuffVocabulary.Names;
            if (payloadKind == SkillPayloadKind.ApplyDebuff) return SkillDebuffVocabulary.Names;
            return null;
        }

        /// <summary>
        /// 旧口径兜底表（两词表合集 + `Sort(Ordinal)`）：仅用于 kind 未知（null）或非增益/减益块。
        /// 静态初始化时算一次（下拉每次重算会白分配一个 50 项列表）。
        /// </summary>
        private static IReadOnlyList<string> BuildMergedStatEnumOptions()
        {
            var list = new List<string>();
            for (int i = 0; i < SkillBuffVocabulary.Names.Count; i++) list.Add(SkillBuffVocabulary.Names[i]);
            for (int i = 0; i < SkillDebuffVocabulary.Names.Count; i++) list.Add(SkillDebuffVocabulary.Names[i]);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>
        /// 属性键（`stat` / `stat2`）的下拉选项（按效果块 kind 分供，分派单源见 <see cref="StatVocabularyFor"/>）：
        /// apply_buff → 增益词表；apply_debuff → 减益词表；
        /// kind 未知（null）或非增益/减益块 → 两表合集（= 旧行为兜底）。
        /// </summary>
        public static IReadOnlyList<string> StatEnumOptionsFor(SkillPayloadKind? payloadKind)
        {
            // kind 判定只在 StatVocabularyFor 一处（这里再写一遍 `if (ApplyBuff)` 就是第二份分派）
            return StatVocabularyFor(payloadKind) ?? s_mergedStatEnumOptions;
        }

        /// <summary>
        /// R2-D1/C18：`type` 键的下拉**按效果块 kind 分供**（词表单源，本表只回答「取哪一张」）：
        /// break_terrain → 4 项破土类型（<see cref="SkillBreakTerrainTypeVocabulary"/>）；
        /// cleanse → 3 项净化范围（<see cref="SkillCleanseVocabulary"/>）；其余（damage/dot/未知 kind）
        /// → 10 项伤害类型（旧行为兜底）。R4a：`secondary_type` 键已真删，不再有分供分支。
        /// </summary>
        public static IReadOnlyList<string> TypeEnumOptionsFor(SkillPayloadKind? payloadKind)
        {
            if (payloadKind == SkillPayloadKind.BreakTerrain) return s_breakTerrainTypeOptions;
            if (payloadKind == SkillPayloadKind.Cleanse) return s_cleanseTypeOptions;
            return s_damageTypeOptions;
        }

        /// <summary>
        /// 枚举式参数键的选项词表（非枚举键返回 null，面板渲染文本框）：
        ///   type→按效果块 kind 分供（R2-D1/C18：break_terrain=破土四值、cleanse=净化三值、其余=伤害类型 10）、
        ///   pattern→弹道（5）、resource→资源（3）、
        ///   mode→位移形态（4）、stat/stat2→属性（R2-C/C15：按效果块 kind 分供，见 <see cref="StatEnumOptionsFor"/>）。
        /// **`flag` 不在此列**（R2-D1-r2）：它既是冷却四值又是自由世界钩子标记名，封闭下拉会禁死新建钩子旗标，
        /// 所以本函数对 `flag` 返回 null → 面板渲染自由文本输入（= 旧行为）。
        /// 26b：填写式枚举（伤害类型/属性/弹道等）改真下拉框的选项真源。
        /// </summary>
        public static IReadOnlyList<string> ParamEnumOptions(string key)
        {
            return ParamEnumOptions(key, null);
        }

        /// <summary>
        /// 带效果块 kind 的版本（R2-C/C15 + R2-D1/C18）：`stat` 按 kind 取增益/减益词表（`stat2` 恒取增益）、
        /// `type` 按 kind 取破土/净化/伤害三张表之一（见 <see cref="TypeEnumOptionsFor"/>）。
        /// 按 kind 分供的键只有三个：`type` / `stat`（见上方与下方 case）与 `destination_mode`
        /// （M8-R3-c/D6：[delivery_params] 五态 / [teleport_targets] 四态，见下方 case）；
        /// 其余键（含 `stat2`——恒取增益表）与单参版本完全一致（都是「与 kind 无关」的全局词表）。
        /// </summary>
        public static IReadOnlyList<string> ParamEnumOptions(string key, SkillPayloadKind? payloadKind)
        {
            if (key == null) return null;
            switch (key)
            {
                // R2-D1/C18：`type` 按 kind 分供（break_terrain 只给 4 项、cleanse 只给净化三值）
                case "type": return TypeEnumOptionsFor(payloadKind);
                // R2-D1-r2：`flag` **不进下拉**（自由文本输入 = 旧行为）。
                // 理由：flag 双重用途——冷却四值（SkillCooldownFlagVocabulary 的 set_cd/override_cd/
                // cooldown/reset_cd）**与**自由世界钩子标记名（基线 15 行 w15_/w16_/w17_/食物名）。
                // 若在此返回封闭四值下拉，新建钩子旗标就只能走导入/CSV，违「缺省=旧行为」。
                // 四值词表本体不动：它仍单源供给 lint 两段判据、中文标签、自动描述（cd_op 推断）与落种缺省。
                case "flag": return null;
                // melee-empower-qi S1（S5a 恢复）：`pattern` 同一个键活在两域——载荷域 launch_projectile 只有
                // crescent/lance（造型覆写），投送域是五值弹道预设。按 kind 分供（先例 = 下面的
                // destination_mode「delivery 五态 / teleport_targets 四态」），缺省（null，投送域）口径不变。
                case SkillLaunchParams.PatternKey:
                    return payloadKind == SkillPayloadKind.LaunchProjectile
                        ? SkillLaunchProjectileRules.PatternWireNames
                        : SkillV2Enums.ProjectilePatternNames;
                // melee-empower-qi S1（S5a 恢复）：`direction` 只被 launch_projectile 消费（其它 kind 写了由 per-kind
                // 白名单直接拒红，所以这里不需要按 kind 分供：任何调用点看到它都只能是载荷域语境）。
                case SkillLaunchParams.DirectionKey: return SkillLaunchProjectileRules.DirectionWireNames;
                // C 波 · S4 · C3：`redirect_mode` 只被 damage_redirect 消费（其它 kind 写了由 per-kind
                // 白名单直接拒红）⇒ 不需要按 kind 分供，任何调用点看到它都只能是重定向语境。
                case DamageRedirectRules.RedirectModeKey: return DamageRedirectRules.AimWireNames;
                case "resource": return SkillResourceVocabulary.Names;
                case "mode": return TraversalRules.ModeWireNames;
                // 08 位移语义两键：值域单源在 SkillDisplacementRules（与运行时解析/校验同一张表）
                case SkillDisplacementRules.DistanceModeKey: return SkillDisplacementRules.DistanceModeWireNames;
                // M8-R3-c/D6：同一个 `destination_mode` 键活在两域——`delivery_params`（dash_move 自身位移）
                // 给五态（`none` = 不传送，是合法的旧行为开关）；效果块 `teleport_targets` 只给四态
                // （`none` 被语法层/lint 拒收，下拉也不该提供，否则玩家选得中、存不进）。
                case SkillDisplacementRules.DestinationModeKey:
                    return payloadKind == SkillPayloadKind.TeleportTargets
                        ? SkillDisplacementRules.TeleportDestinationWireNames
                        : SkillDisplacementRules.DestinationModeWireNames;
                // 06 瞄准扩展的枚举式参数键（真下拉代替手写，防拼错进计划编译报错）
                case "sort_by": return SkillTargetVocabulary.SortByNames;
                case "center": return SkillTargetVocabulary.CenterNames;
                case "over_range": return SkillTargetVocabulary.OverRangeNames;
                case "targeting_phase": return SkillTargetVocabulary.TargetingPhaseNames;
                // 模块组装化批 B2：引导环绕朝向四值真下拉（词表单源 = SkillChannelCarrierRules，
                // 与语法层值域/中文标签同一张表）。
                case SkillChannelCarrierRules.OrbitFacingParamKey: return SkillChannelCarrierRules.OrbitFacingWireNames;
                case "creature_filter": return SkillTargetVocabulary.CreatureFilterNames;
                case "include_players": return SkillTargetVocabulary.IncludePlayersNames;
                case "mask": return SkillTerrainMaskRules.Names;
                case SkillVanillaProjectileCatalog.ParamKey: return SkillVanillaProjectileCatalog.ParamOptions;
                // R4-b/C28：原版武器造型真下拉（值域单源 SkillVanillaWeaponCatalog，与运行时/lint 同一张表）
                case SkillVanillaWeaponCatalog.ParamKey: return SkillVanillaWeaponCatalog.ParamOptions;
                // 09 实体面：排布形态 / 护盾刷新语义真下拉（词表单源 SkillFormationVocabulary / SkillShieldRefreshVocabulary）
                // m13：`unit` 同样接真下拉（值域单源 SkillSummonUnitCatalog，首项空串 = 幻影）——
                // 这里加一个 case 就够了，UI 侧（SkillForgePanel 按 ParamEnumOptions != null 自动渲染下拉）零改动。
                // 片 3a（2026-12-09 待办#19）：`unit` **分域**——工坊视图（载荷行传 kind=Summon）排空串哨兵，
                // 与红码 summon_unit_required 同一口径；数据层选项（EnumOptionsFor）仍含哨兵（schema 包/解析层旧语义不动）。
                case SkillEntityParamKeys.Formation:
                case SkillEntityParamKeys.Refresh:
                    return SkillEntityParamKeys.EnumOptionsFor(key);
                case SkillEntityParamKeys.Unit:
                    return payloadKind == SkillPayloadKind.Summon || payloadKind == null
                        ? SkillSummonUnitCatalog.WorkshopParamOptions
                        : SkillEntityParamKeys.EnumOptionsFor(key);
                // stat2 只被 apply_buff 消费（副属性也是增益）⇒ 走同一个分派入口
                case "stat2": return StatVocabularyFor(SkillPayloadKind.ApplyBuff);
                case "stat": return StatEnumOptionsFor(payloadKind);
                // v3.2 第 5 步（第 2 步降级顺延）：`base` 属性源七词真下拉（词表单源 StatSourceVocabulary，
                // 与语法/lint/预算/描述/运行时五链同一张表）；人话渲染见 SkillForgeFieldLabels.ParamValue。
                case StatSourceVocabulary.ParamKey: return StatSourceVocabulary.Wires;
                default: return null;
            }
        }

        /// <summary>参数字典「添加」键值行的结果（D4 单：空 key 拒绝 / 重复 key 拒绝 / 成功；27i 增：空值拒绝）。</summary>
        public enum ParamDictAddResult { Added = 0, EmptyKey = 1, DuplicateKey = 2, InvalidKind = 3, EmptyValue = 4, NotConsumedByKind = 5 }

        /// <summary>
        /// 添加/写参数字典键值：空键拒绝；重复键（已存在）拒绝不覆盖；成功写入返回 Added。
        /// 与 SkillForgeFieldAccess.SetValue(prefix+key) 的区别：后者重复键静默覆盖，本函数显式拒绝。
        /// </summary>
        public static ParamDictAddResult TryAddParamDictEntry(SkillDefV3 def, SkillForgeCardKind kind, string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return ParamDictAddResult.EmptyKey;
            // 27i：禁写空值——未填不入（不落空串进字典，避免试放时「必须是数字」）；空=删除由 SetValue(null) 既有语义承担。
            if (string.IsNullOrEmpty(value) || value.Trim().Length == 0) return ParamDictAddResult.EmptyValue;
            if (def == null) return ParamDictAddResult.InvalidKind;
            Dictionary<string, string> dict = null;
            if (kind == SkillForgeCardKind.Targeting) dict = def.TargetParams;
            else if (kind == SkillForgeCardKind.Delivery) dict = def.DeliveryParams;
            if (dict == null) return ParamDictAddResult.InvalidKind;
            if (dict.ContainsKey(key)) return ParamDictAddResult.DuplicateKey;
            dict[key] = value;
            return ParamDictAddResult.Added;
        }

        /// <summary>payload 参数「添加」键值行（与 TryAddParamDictEntry 同构：空 key / 重复 key / 非本 kind 键拒绝 / 成功）。</summary>
        public static ParamDictAddResult TryAddPayloadParam(SkillDefV3 def, int index, string key, string value)
        {
            // 27i：禁写空值——未填不入（与 TryAddParamDictEntry 同口径）；G1 收口：硬拒非本 kind 键。
            return TryAddPayloadParamAt(def != null ? def.Payloads : null, index, key, value);
        }

        /// <summary>参数字典键（Ordinal 排序，确定性；targeting/delivery 卡片展开编辑用）。</summary>
        public static List<string> GetParamDictKeys(SkillDefV3 def, SkillForgeCardKind kind)
        {
            var keys = new List<string>();
            if (def == null) return keys;
            Dictionary<string, string> dict = null;
            if (kind == SkillForgeCardKind.Targeting) dict = def.TargetParams;
            else if (kind == SkillForgeCardKind.Delivery) dict = def.DeliveryParams;
            if (dict == null) return keys;
            foreach (var kv in dict) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        // ============================================================================================
        // 相位挂载编辑（23 单：phase 卡片展开；纯核心，零 Unity）
        // ============================================================================================

        public static int GetPhaseHookCount(SkillDefV3 def) { return def != null && def.PhaseHooks != null ? def.PhaseHooks.Count : 0; }

        public static bool AddPhaseHook(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.PhaseHooks == null) def.PhaseHooks = new List<SkillDefPhaseHookV3>();
            def.PhaseHooks.Add(new SkillDefPhaseHookV3 { Phase = "cast" });
            return true;
        }

        public static bool RemovePhaseHook(SkillDefV3 def, int index)
        {
            if (def == null || def.PhaseHooks == null) return false;
            if (index < 0 || index >= def.PhaseHooks.Count) return false;
            def.PhaseHooks.RemoveAt(index);
            return true;
        }

        private static SkillDefPhaseHookV3 PhaseHookAt(SkillDefV3 def, int index)
        {
            if (def == null || def.PhaseHooks == null || index < 0 || index >= def.PhaseHooks.Count) return null;
            return def.PhaseHooks[index];
        }

        public static string GetPhaseHookPhase(SkillDefV3 def, int index)
        {
            var h = PhaseHookAt(def, index);
            return h == null ? "" : (h.Phase ?? "");
        }

        public static float GetPhaseHookDelay(SkillDefV3 def, int index)
        {
            var h = PhaseHookAt(def, index);
            return h == null ? 0f : h.Delay;
        }

        public static float GetPhaseHookTick(SkillDefV3 def, int index)
        {
            var h = PhaseHookAt(def, index);
            return h == null ? 0f : h.TickInterval;
        }

        public static bool SetPhaseHookPhase(SkillDefV3 def, int index, string phase)
        {
            var h = PhaseHookAt(def, index);
            if (h == null || string.IsNullOrEmpty(phase)) return false;
            h.Phase = phase;
            return true;
        }

        public static bool SetPhaseHookDelay(SkillDefV3 def, int index, float delay)
        {
            var h = PhaseHookAt(def, index);
            if (h == null || delay < 0f) return false;
            h.Delay = delay;
            return true;
        }

        public static bool SetPhaseHookTick(SkillDefV3 def, int index, float tick)
        {
            var h = PhaseHookAt(def, index);
            if (h == null || tick < 0f) return false;
            h.TickInterval = tick;
            return true;
        }

        // ============================================================================================
        // G39 施放前置门编辑（v3.2 第 5 步：gate 条件集增删改 + 参数编辑）。
        // 运行时求值已接（SkillSystem.EvaluateCastGate：三态返回 —— 满足 / 不满足整发跳过不扣费 / 空放分支：
        // 门不满足但旁表有 fallback 计划时就换载荷继续施放，正常扣费进 CD，W2b-3）；本区只供编辑器读写
        // SkillDefGateV3 强类型字段。词表线名单源 SkillDefV3Wire（ConditionKindNames / ConditionMatchNames）；
        // 解析用「枚举全值扫描 + ToWire 对齐」——不假设枚举序 = 词表序（对齐由 xUnit 锁）。
        // gate.match / conditions[].kind 的非法值由 lint CheckEnumValue 红字兜底（编辑器只供词表项）。
        // ============================================================================================

        /// <summary>条件类别线名解析（词表单源 SkillDefV3Wire.ConditionKindNames；全枚举扫描防序耦合）。</summary>
        public static bool TryParseConditionKind(string wire, out SkillDefConditionKind kind)
        {
            kind = SkillDefConditionKind.StatusEffect;
            if (string.IsNullOrEmpty(wire)) return false;
            string v = wire.Trim();
            Array kinds = Enum.GetValues(typeof(SkillDefConditionKind));
            for (int i = 0; i < kinds.Length; i++)
            {
                var candidate = (SkillDefConditionKind)kinds.GetValue(i);
                if (string.Equals(SkillDefV3Wire.ConditionKindToWire(candidate), v, StringComparison.Ordinal))
                {
                    kind = candidate;
                    return true;
                }
            }
            return false;
        }

        private static bool IsFinitePositive(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }

        private static bool IsFiniteNonNegative(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v) && v >= 0f;
        }

        // ============================================================================================
        // G41 真身态变体编辑器（true_body_variant 顶层 Group → 专用编辑器；W1 A3，2026-12-04）
        // 运行时消费链（**已生效，非占位**）：SkillDefV3Downcast.BuildTrueBodyVariant 合成变体定义
        //   → SkillTrueBodyVariantRegistry.Register（SkillTrueBodyVariantRules.cs）装旁表
        //   → 施放期 Select 换 plan；客机演出 SkillCoopSyncRules.cs:207-210 读 enabled + vfx_preset。
        // 缺省零残留口径：对象全默认（enabled=false + 空 payloads + 空两档 params + 空 vfx）⇒ 归 null，
        //   与未编辑定义逐字节等价（JSON 里 true_body_variant 仍写 {}），不制造「空对象覆盖主定义」。
        // 面板读写单源 = 本类（禁 UI 层直接摸 SkillDefTrueBodyVariantV3 字段）。
        // ============================================================================================

        /// <summary>真身态变体编辑器（面板专用；读写 <see cref="SkillDefTrueBodyVariantV3"/>）。</summary>
        public static class SkillForgeTrueBodyVariantEditor
        {
            /// <summary>变体特效预设候选：首项空串 = 沿用主定义；其余词表单源 PresentationResourceCatalog.VfxPresetNames。</summary>
            public static readonly IReadOnlyList<string> VfxPresetOptions = BuildVfxPresetOptions();

            private static IReadOnlyList<string> BuildVfxPresetOptions()
            {
                var list = new List<string>(PresentationResourceCatalog.VfxPresetNames.Count + 1);
                list.Add("");
                for (int i = 0; i < PresentationResourceCatalog.VfxPresetNames.Count; i++) list.Add(PresentationResourceCatalog.VfxPresetNames[i]);
                return list;
            }

            private static SkillDefTrueBodyVariantV3 Get(SkillDefV3 def)
            {
                return def != null ? def.TrueBodyVariant : null;
            }

            private static SkillDefTrueBodyVariantV3 Ensure(SkillDefV3 def)
            {
                if (def == null) return null;
                if (def.TrueBodyVariant == null) def.TrueBodyVariant = new SkillDefTrueBodyVariantV3();
                return def.TrueBodyVariant;
            }

            /// <summary>全默认态判定（= 未编辑：开关关 + 空效果块 + 空两档参数 + 空特效预设）。</summary>
            public static bool IsDefaultState(SkillDefTrueBodyVariantV3 t)
            {
                if (t == null) return true;
                if (t.Enabled) return false;
                if (t.Payloads != null && t.Payloads.Count > 0) return false;
                if (t.DeliveryParams != null && t.DeliveryParams.Count > 0) return false;
                if (t.TargetParams != null && t.TargetParams.Count > 0) return false;
                return string.IsNullOrEmpty(t.VfxPreset);
            }

            /// <summary>写完归一：全默认 ⇒ 去对象（不落空壳；与未编辑定义序列化逐字节等价）。</summary>
            private static void Normalize(SkillDefV3 def)
            {
                if (def != null && IsDefaultState(def.TrueBodyVariant)) def.TrueBodyVariant = null;
            }

            public static bool GetEnabled(SkillDefV3 def)
            {
                var t = Get(def);
                return t != null && t.Enabled;
            }

            /// <summary>开关：开 ⇒ 建对象并置 true；关 ⇒ 置 false 后归一（其余子字段全默认则去对象）。返回是否有变化。</summary>
            public static bool SetEnabled(SkillDefV3 def, bool on)
            {
                if (def == null) return false;
                if (on)
                {
                    var t = Ensure(def);
                    if (t == null || t.Enabled) return false;
                    t.Enabled = true;
                    return true;
                }
                var cur = Get(def);
                if (cur == null || !cur.Enabled) return false;
                cur.Enabled = false;
                Normalize(def);
                return true;
            }

            public static string GetVfxPreset(SkillDefV3 def)
            {
                var t = Get(def);
                return t != null ? (t.VfxPreset ?? "") : "";
            }

            /// <summary>
            /// 写变体特效预设：空串 = 沿用主定义（归一后可能去对象）；词表外/未知名返回 false（不落盘）。
            /// 词表判定单源 PresentationResourceCatalog.IsKnownVfxPreset（与主定义 vfx_preset 同一张表）。
            /// </summary>
            public static bool SetVfxPreset(SkillDefV3 def, string wire)
            {
                if (def == null) return false;
                string v = wire == null ? "" : wire.Trim();
                if (!PresentationResourceCatalog.IsKnownVfxPreset(v)) return false;
                var cur = Get(def);
                if (v.Length == 0)
                {
                    if (cur == null || string.IsNullOrEmpty(cur.VfxPreset)) return false;
                    cur.VfxPreset = "";
                    Normalize(def);
                    return true;
                }
                var t = Ensure(def);
                if (t == null) return false;
                if (string.Equals(t.VfxPreset, v, StringComparison.Ordinal)) return false;
                t.VfxPreset = v;
                return true;
            }

            // ---------------- 变体效果块覆盖（空 = 沿用主效果块） ----------------

            private static List<SkillDefPayloadV3> GetPayloadList(SkillDefV3 def)
            {
                var t = Get(def);
                return t != null ? t.Payloads : null;
            }

            public static int PayloadCount(SkillDefV3 def)
            {
                var list = GetPayloadList(def);
                return list != null ? list.Count : 0;
            }

            public static SkillPayloadKind GetPayloadKind(SkillDefV3 def, int index)
            {
                return PayloadKindAt(GetPayloadList(def), index);
            }

            /// <summary>改变体效果块种类（与主定义同源：清新 kind 不消费的旧键 + 补缺省种子）。</summary>
            public static bool SetPayloadKind(SkillDefV3 def, int index, SkillPayloadKind kind, out IList<string> removedKeys)
            {
                if (def == null) { removedKeys = Array.Empty<string>(); return false; }
                return SetPayloadKindAt(GetPayloadList(def), index, kind, out removedKeys);
            }

            /// <summary>加变体效果块（建块即补该 kind 的缺省/必需键，单源 ApplyPayloadKindSeedDefaults）。</summary>
            public static bool AddPayload(SkillDefV3 def, SkillPayloadKind kind)
            {
                var t = Ensure(def);
                if (t == null) return false;
                if (t.Payloads == null) t.Payloads = new List<SkillDefPayloadV3>();
                AddPayloadAt(t.Payloads, kind);
                return true;
            }

            public static bool RemovePayload(SkillDefV3 def, int index)
            {
                var list = GetPayloadList(def);
                if (list == null || index < 0 || index >= list.Count) return false;
                list.RemoveAt(index);
                Normalize(def);
                return true;
            }

            public static List<string> GetPayloadParamKeys(SkillDefV3 def, int index)
            {
                return PayloadParamKeysAt(GetPayloadList(def), index);
            }

            public static string GetPayloadParam(SkillDefV3 def, int index, string key)
            {
                return PayloadParamAt(GetPayloadList(def), index, key);
            }

            public static bool SetPayloadParam(SkillDefV3 def, int index, string key, string value)
            {
                if (def == null) return false;
                return SetPayloadParamAt(GetPayloadList(def), index, key, value);
            }

            public static ParamDictAddResult TryAddPayloadParam(SkillDefV3 def, int index, string key, string value)
            {
                return TryAddPayloadParamAt(GetPayloadList(def), index, key, value);
            }

            // ---------------- 两档参数覆盖（逐键覆盖主定义；空 = 沿用） ----------------

            private static Dictionary<string, string> ParamDict(SkillDefTrueBodyVariantV3 t, bool delivery)
            {
                if (t == null) return null;
                return delivery ? t.DeliveryParams : t.TargetParams;
            }

            /// <summary>参数键候选：与主定义 target/delivery 同一张白名单表（禁第二份词表）。</summary>
            public static IReadOnlyList<string> ParamKeyCandidates(bool delivery)
            {
                IReadOnlyList<string> src = delivery ? SkillParamRules.DeliveryParamKeys : SkillParamRules.TargetParamKeys;
                var list = new List<string>(src.Count);
                for (int i = 0; i < src.Count; i++) list.Add(src[i]);
                list.Sort(StringComparer.Ordinal);
                return list;
            }

            public static List<string> GetParamKeys(SkillDefV3 def, bool delivery)
            {
                var keys = new List<string>();
                var dict = ParamDict(Get(def), delivery);
                if (dict == null) return keys;
                foreach (var kv in dict) keys.Add(kv.Key);
                keys.Sort(StringComparer.Ordinal);
                return keys;
            }

            public static string GetParam(SkillDefV3 def, bool delivery, string key)
            {
                var dict = ParamDict(Get(def), delivery);
                if (dict == null || key == null) return "";
                string v;
                return dict.TryGetValue(key, out v) ? v : "";
            }

            /// <summary>写/删一档参数（value 为 null/空白 = 删键；删空后归一可能去对象）。返回是否有落盘变化。</summary>
            public static bool SetParam(SkillDefV3 def, bool delivery, string key, string value)
            {
                if (def == null || string.IsNullOrEmpty(key)) return false;
                var cur = Get(def);
                bool removing = value == null || value.Trim().Length == 0;
                if (removing)
                {
                    var dict0 = ParamDict(cur, delivery);
                    if (dict0 == null || !dict0.ContainsKey(key)) return false;
                    dict0.Remove(key);
                    Normalize(def);
                    return true;
                }
                var t = Ensure(def);
                if (t == null) return false;
                if (delivery)
                {
                    if (t.DeliveryParams == null) t.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
                    t.DeliveryParams[key] = value;
                }
                else
                {
                    if (t.TargetParams == null) t.TargetParams = new Dictionary<string, string>(StringComparer.Ordinal);
                    t.TargetParams[key] = value;
                }
                return true;
            }

            /// <summary>加一档参数（空键/空值/重复键/白名单外键拒绝；白名单与主定义同一张表）。</summary>
            public static ParamDictAddResult TryAddParam(SkillDefV3 def, bool delivery, string key, string value)
            {
                if (string.IsNullOrEmpty(key)) return ParamDictAddResult.EmptyKey;
                if (string.IsNullOrEmpty(value) || value.Trim().Length == 0) return ParamDictAddResult.EmptyValue;
                if (def == null) return ParamDictAddResult.InvalidKind;
                var dict = ParamDict(Get(def), delivery);
                if (dict != null && dict.ContainsKey(key)) return ParamDictAddResult.DuplicateKey;
                IReadOnlyList<string> allowed = delivery ? SkillParamRules.DeliveryParamKeys : SkillParamRules.TargetParamKeys;
                bool known = false;
                for (int i = 0; i < allowed.Count; i++)
                {
                    if (string.Equals(allowed[i], key, StringComparison.Ordinal)) { known = true; break; }
                }
                if (!known) return ParamDictAddResult.NotConsumedByKind;
                return SetParam(def, delivery, key, value) ? ParamDictAddResult.Added : ParamDictAddResult.InvalidKind;
            }
        }

        // ============================================================================================
        // G44 技能槽临时替换编辑器（slot_replace 顶层 Group → 专用编辑器；W1 A4，2026-12-04）
        // 运行时消费（**已生效，非占位**）：SkillRuntimeExtras.cs:125 携带 → SkillSystem.cs:2210 TryArmFromCast
        //   在宿主技施放成功后把本槽重绑到 replace_with 指向的定义；窗口秒数读
        //   SkillSlotRebindRules.DefaultDurationSeconds（null/≤0/NaN/Inf 回落 15）。拒绝判据同文件 :120-140。
        // 缺省零残留口径：对象全默认（enabled=false + 空 replace_with + duration=0）⇒ 归 null，
        //   与未编辑定义逐字节等价（JSON 里 slot_replace 仍写 {}）。
        // ============================================================================================

        // ============================================================================================
        // G40 年份曲线编辑（v3.2 第 5 步：year_scale 四组曲线 kind/rate/cap）。
        // 运行时求值已接（SkillYearScalingRules.Evaluate → SkillChannelCurveRules.Evaluate 单源）；
        // 本区只供编辑器读写 SkillDefYearScalingV3 强类型字段。曲线类型词表单源 SkillDefV3Wire.CurveKindNames，
        // 解析复用 SkillDefV3Wire.TryParseCurve（词表外拒绝，不静默降级）。
        // ============================================================================================

        // ============================================================================================
        // 动作循环缺口修复（channel 编辑器）：引导矩阵编辑面。
        // 运行时主体已接（SkillChannelMatrix.FromV3 消费 duration/min/move_policy/move_slow_mult/turn_policy/
        // release_mode/release_on_interrupt；含引导判定 AnimLoopEditorRules.IsChanneled = duration > 0，
        // 与 SkillForgeBudget.ChannelDurationSeconds 同口径）；drain 曲线**预算与运行时两侧都已接**：
        // 预算侧 = G28/§8.7 建模；运行时侧 = W2b-1/B7 真乘曲线（主脉冲 SpiritDrainPerSec × 倍数 × 间隔，
        // DdPrimitiveChannel:182；飞剑逐把 Max(5, spirit) × 倍数，SkillProjectiles:1835；求值单源
        // SkillChannelCurveRules.Evaluate）⇒ 三行可编即生效，本表不再登记 channel.drain（W2b-8b-1 消 F-1 假背书）。
        // 词表线名/缺省值单源 = SkillDefFieldMetaTable（channel.move_policy / channel.release_mode 的
        // RangeSpec.Allowed 与 Default，和 lint CheckEnumValue 同一真源，禁另写词表数组）；
        // drain.kind 词表单源 SkillDefV3Wire.CurveKindNames。
        // ============================================================================================

        /// <summary>读引导时长（秒）；Channel 缺失回落 0（= 无引导，与 SkillDefChannelV3.Duration 初值同语义）。</summary>
        public static float GetChannelDuration(SkillDefV3 def)
        {
            return def != null && def.Channel != null ? def.Channel.Duration : 0f;
        }

        /// <summary>写引导时长（元数据 channel.duration MinOnly(0f)：负/NaN/Inf 拒绝；坏输入不碰 def 零基线）。0 = 无引导（时间轴收起）。</summary>
        public static bool SetChannelDuration(SkillDefV3 def, float duration)
        {
            if (def == null || duration < 0f || float.IsNaN(duration) || float.IsInfinity(duration)) return false;
            EnsureChannel(def).Duration = duration;
            return true;
        }

        /// <summary>读移动策略线名；未存/空串回落元数据缺省（channel.move_policy 的 Default 单源，不另写字面量）。</summary>
        public static string GetChannelMovePolicy(SkillDefV3 def)
        {
            if (def != null && def.Channel != null && !string.IsNullOrEmpty(def.Channel.MovePolicy))
                return def.Channel.MovePolicy;
            return ChannelMetaDefault("channel.move_policy");
        }

        /// <summary>写移动策略（词表外拒绝；词表单源 = channel.move_policy 元数据 Allowed，与 lint CheckEnumValue 同源）。</summary>
        public static bool SetChannelMovePolicy(SkillDefV3 def, string wire)
        {
            if (def == null || !ChannelMetaAllows("channel.move_policy", wire)) return false;
            EnsureChannel(def).MovePolicy = wire;
            return true;
        }

        /// <summary>读释放模式线名；未存/空串回落元数据缺省（channel.release_mode 的 Default 单源）。</summary>
        public static string GetChannelReleaseMode(SkillDefV3 def)
        {
            if (def != null && def.Channel != null && !string.IsNullOrEmpty(def.Channel.ReleaseMode))
                return def.Channel.ReleaseMode;
            return ChannelMetaDefault("channel.release_mode");
        }

        /// <summary>写释放模式（词表外拒绝；词表单源 = channel.release_mode 元数据 Allowed）。</summary>
        public static bool SetChannelReleaseMode(SkillDefV3 def, string wire)
        {
            if (def == null || !ChannelMetaAllows("channel.release_mode", wire)) return false;
            EnsureChannel(def).ReleaseMode = wire;
            return true;
        }

        public static bool GetChannelReleaseOnInterrupt(SkillDefV3 def)
        {
            return def != null && def.Channel != null && def.Channel.ReleaseOnInterrupt;
        }

        public static bool SetChannelReleaseOnInterrupt(SkillDefV3 def, bool release)
        {
            if (def == null) return false;
            EnsureChannel(def).ReleaseOnInterrupt = release;
            return true;
        }

        public static string GetChannelDrainKind(SkillDefV3 def)
        {
            SkillDefCurveV3 c = def != null && def.Channel != null ? def.Channel.Drain : null;
            return SkillDefV3Wire.CurveToWire(c != null ? c.Kind : SkillDefCurveKind.Linear);
        }

        /// <summary>写 drain 曲线类型（词表外拒绝；词表单源 SkillDefV3Wire.CurveKindNames）。</summary>
        public static bool SetChannelDrainKind(SkillDefV3 def, string wire)
        {
            SkillDefCurveKind k;
            // 先解析后落盘：坏输入不碰 def（与 SetYearCurveKind 同口径零基线）
            if (def == null || !SkillDefV3Wire.TryParseCurve(wire, out k)) return false;
            EnsureDrainCurve(def).Kind = k;
            return true;
        }

        public static float GetChannelDrainRate(SkillDefV3 def)
        {
            SkillDefCurveV3 c = def != null && def.Channel != null ? def.Channel.Drain : null;
            return c != null ? c.Rate : 0f;
        }

        /// <summary>写 drain 速率（元数据 channel.drain.rate MinOnly(0f)：负/NaN/Inf 拒绝）；0 = 中性（倍数 1）。</summary>
        public static bool SetChannelDrainRate(SkillDefV3 def, float rate)
        {
            if (def == null || rate < 0f || float.IsNaN(rate) || float.IsInfinity(rate)) return false;
            EnsureDrainCurve(def).Rate = rate;
            return true;
        }

        public static float GetChannelDrainCap(SkillDefV3 def)
        {
            SkillDefCurveV3 c = def != null && def.Channel != null ? def.Channel.Drain : null;
            return c != null ? c.Cap : 0f;
        }

        /// <summary>写 drain 封顶（元数据 channel.drain.cap MinOnly(0f)：负/NaN/Inf 拒绝）；0 = 不限。</summary>
        public static bool SetChannelDrainCap(SkillDefV3 def, float cap)
        {
            if (def == null || cap < 0f || float.IsNaN(cap) || float.IsInfinity(cap)) return false;
            EnsureDrainCurve(def).Cap = cap;
            return true;
        }

        private static SkillDefChannelV3 EnsureChannel(SkillDefV3 def)
        {
            if (def.Channel == null) def.Channel = new SkillDefChannelV3();
            return def.Channel;
        }

        private static SkillDefCurveV3 EnsureDrainCurve(SkillDefV3 def)
        {
            if (EnsureChannel(def).Drain == null) def.Channel.Drain = new SkillDefCurveV3();
            return def.Channel.Drain;
        }

        private static string ChannelMetaDefault(string field)
        {
            SkillDefFieldMeta meta;
            return SkillDefFieldMetaTable.TryGet(field, out meta) ? meta.Default : "";
        }

        private static bool ChannelMetaAllows(string field, string wire)
        {
            if (wire == null) return false;
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta)) return false;
            return meta.RangeSpec.Allowed.Count > 0 && meta.RangeSpec.Allows(wire);
        }

        // ============================================================================================
        // 引导打断源矩阵编辑（`interrupt_matrix` 顶层 Group 专用编辑器）。
        // 运行时消费链（只读，本区只读写强类型字段）：
        //   SkillRuntimeExtras.cs:104 → SkillPrimitivePlan.cs:639-641（SkillChannelMatrix.FromV3(extras.Channel, extras.InterruptMatrix)）
        //   → SkillChannelStateMachine.cs:177-183 → SkillChannelMatrixRules.ResolveInterrupt（退费/仍释放判定的唯一真源）。
        // 语义以运行时为准（编辑器不另写优先级规则）：
        //   ① 未声明该源 / interrupt=false ⇒ 不打断（= 旧行为）；
        //   ② 打断时退费 = 已耗魂力 × refund_ratio。口径分三层（**禁写「运行时不夹」这类全称句**）：
        //      a) 声明域 0..1 = schema `RangeSpec.Unit()`（SkillDefV3.cs:831）+ lint `CheckRange` 红字
        //         （SkillDefV3Lint.cs:858）；编辑器写路径钳制与 lint 同源，不是备份运行时兜底；
        //      b) **运行时夹口在构造器层**：FromV3（SkillChannelMatrix.cs:288，全仓唯一生产建规则点）经
        //         `SkillChannelInterruptRule` ctor（:133）对负值→0、>1→1（±Inf 同被夹），NaN 因比较恒假直通；
        //      c) 乘法点 ResolveInterrupt（:497）只乘**已夹过**的 rule.RefundRatio，不在乘法处二次夹；
        //         JSON 读（SkillDefV3Json.cs:995）原样写 def 模型不夹 ⇒ 手改 JSON 越界值由
        //         面板原样显示（保真差在案）+ lint 红字 + 构造器夹口三层共同兜住；
        //   ③ 「仍释放」= 矩阵格 still_release 或技能级 channel.release_on_interrupt（任一为开）。
        // 词表单源：六源 = schema 元数据 `interrupt_matrix[].source` 的 RangeSpec.Allowed（禁另写名字数组）。
        // 写入面（source/interrupt/refund_ratio/still_release）≡ 运行时 FromV3 消费面，双向源码锁见
        // tests/EditorControlsTests.Interrupt_EditorFields_MatchRuntimeConsumes。
        // ============================================================================================

        /// <summary>
        /// v3.2 第 5 步微补（闸门）：数值行非法输入统一判定（gate 血量 pct / year_scale rate/cap）。
        /// 返回 null = 合法；非 null = 行内红字文案（复用 OnControlCommit「非法值，已恢复」既有口径，
        /// 面板失败分支回弹 + SetRowError 展示）。
        /// allowEmpty=true（gate pct：空串 = 删键，合法）；allowEmpty=false（year rate/cap：必须填数）。
        /// NaN/Inf 由 <see cref="SkillParamSyntax.TryParseNumber"/> 拒绝，负值一并拒绝（与
        /// SetYearCurveRate/SetYearCurveCap 的 MinOnly(0f) 同口径）。
        /// </summary>
        public static string NumberRowError(string raw, bool allowEmpty)
        {
            float ignored;
            return NumberRowError(raw, allowEmpty, out ignored);
        }

        /// <summary>同 <see cref="NumberRowError(string,bool)"/>，额外输出解析值（非法时归 0，供面板落盘分支复用）。</summary>
        public static string NumberRowError(string raw, bool allowEmpty, out float parsed)
        {
            parsed = 0f;
            string v = raw == null ? "" : raw.Trim();
            if (v.Length == 0) return allowEmpty ? null : "非法值，已恢复";
            if (!SkillParamSyntax.TryParseNumber(v, out parsed) || parsed < 0f) { parsed = 0f; return "非法值，已恢复"; }
            return null;
        }

        // ============================================================================================
        // v3.2 第 5 步：编辑器「未实装」标记清单（设计稿 §6.2，单一真源；面板渲染与 xUnit 清单锁共用）。
        // 口径：有编辑器表面的字段 → 标「未实装」（顶层行：标签后缀 + 控件置灰；Group 灰按钮：占位文案替换；
        // 专用编辑器：附注行）；无编辑器表面（schema 未登记 / Group 无专用编辑器可触达）→ 不做标记，
        // 本表仍逐字段登记（含理由），防止「静默没标」与「该标没标」两种断环。
        // ============================================================================================

        /// <summary>未实装字段在编辑器表面的处置方式。</summary>
        public enum SkillForgeUnimplementedSurface
        {
            /// <summary>顶层 Select/Number 行：标签加「未实装」后缀 + 控件置灰（不可改）。</summary>
            TopLevelRow,
            /// <summary>Group 灰按钮：占位文案换成「未实装」（运行时未接，无专用编辑器）。</summary>
            GroupPlaceholder,
            /// <summary>
            /// Group 灰按钮：运行时已消费、仅缺专用编辑器 → 占位文案换成「已生效·编辑器待建」。
            /// 与 GroupPlaceholder 分开口径是硬约束：把已实装功能写成「未实装」＝谎报（禁）。
            /// </summary>
            GroupPlaceholderEditorPending,
            /// <summary>专用编辑器内附注行（编辑器其它字段已接，未接部分单列一行声明）。</summary>
            EditorNoteRow,
            /// <summary>无编辑器表面（不做标记；理由见清单注释）。</summary>
            None
        }

        public sealed class SkillForgeUnimplementedEntry
        {
            public readonly string Field;
            public readonly SkillForgeUnimplementedSurface Surface;

            public SkillForgeUnimplementedEntry(string field, SkillForgeUnimplementedSurface surface)
            {
                Field = field;
                Surface = surface;
            }
        }

        public static class SkillForgeUnimplemented
        {
            /// <summary>§6.2 逐字段清单（顺序 = 设计稿 §6.2 出现序；处置锁定于 tests/EditorControlsTests）。</summary>
            public static readonly IReadOnlyList<SkillForgeUnimplementedEntry> Entries = new SkillForgeUnimplementedEntry[]
            {
                // 引导 drain 曲线（channel.drain.kind/rate/cap）运行时**已接**（W2b-1/B7）⇒ 本条目移除，与 segments 同口径
                // （编辑器可编 + 运行时真消费 = 没有可标的「未实装」面）。
                // 消费点 2 处（都真乘曲线）：DdPrimitiveChannel:182 主脉冲逐 tick、SkillProjectiles:1835 飞剑逐把；
                // 求值单源 SkillChannelCurveRules.Evaluate。
                // ⚠ W2b-8a 那句「仍零消费＝真话」被 merger 实测推翻（F-1）：只扫 SkillSystem + 面板访问器
                // （Get/SetChannelDrain*）推不出运行时状态 —— 判「某字段有没有消费点」必须 grep 求值器/API 的全仓调用点。
                // empower（W2b-5a 运行时 Arm 链 + W2b-5b 命中钩子）已随 W2b-8b-2 专用编辑器（BuildEmpowerEditor）落地 ⇒
                // **条目彻底移除**（不是换表面；有专用编辑器的字段禁再挂 Group 占位，随动锁
                // tests/EditorControlsTests.Unimplemented_Entries_NoPlaceholderForDedicatedEditorFields）。
                // 消费点备忘：SkillPrimitiveRunner 的 empower 投送分支（case 标签就是 delivery=empower）→ SkillEmpowerRuntime.Arm；
                // 命中侧 SkillEmpowerRuntime:285 → SkillEmpowerRules.WeaponQualifies。
                // G45 开关技（toggle）已随 C1/C2a/C2b/C2c 全链实装（规则+账本 / 预算 / lint 八码 / 专用编辑器）
                // ⇒ 条目移除（有专用编辑器的字段禁再挂 Group 占位；随动锁 tests/EditorControlsTests）。
                // 施放队列预输入（G27）已随收尾片全链实装（schema W3-C1 / 运行时 W3-C2 / lint 三码 +
                // 专用编辑器 BuildCastQueueEditor）⇒ **条目彻底移除**（不是换表面；有专用编辑器的字段
                // 禁再挂 Group 占位，随动锁 tests/EditorControlsTests.Unimplemented_Entries_NoPlaceholderForDedicatedEditorFields）。
                // 2026-12-04 夜尘拍板（拍板 2）：清单已空——所有登记项均已实装或拍板取消（subchannel）；G26+G27 合并后 cast_queue / resource_convert 亦已移除。
                // 削韧处决窗口（G21）已随 C3 波全链实装（C3-1 规则 / C3-2 schema / C3-3 运行时注入 /
                // C3-4 预算+lint / C3-5 专用编辑器）⇒ 本条目已移除（有专用编辑器的字段禁再挂 Group 占位，
                // 与 modifiers 同口径；随动锁 tests/EditorControlsTests.Unimplemented_Entries_NoPlaceholderForDedicatedEditorFields）。
                // 速招窗口（G24）已随 C4 波全链实装（C4-1 规则 / C4-2 schema / C4-3 运行时 / C4-4 预算+lint /
                // C4-5 专用编辑器）⇒ 本条目已移除（同上）。
                // 段间参数覆盖（segments）：机制与编辑器均随 legacy 退役批·R2 整链删除 ⇒ 不再需要入口条目；
                // 本地化层留存的 forge_segment_* 死文案已随 legacy 退役批·R5a 摘除（grep 零引用铁证）。
                // G26 资源互换（resource_convert）：schema（C7）+ 运行时缺口代付（C7）+ lint 六码（C8）+
                // 专用编辑器 BuildResourceConvertEditor（C9）全链已通 ⇒ **条目彻底移除**（不是换表面；
                // 有专用编辑器的字段禁再挂 Group 占位，随动锁 tests/EditorControlsTests）。
                // 消费点备忘：SkillSystem 消耗结算段（Resolve 之后 / Missing 之前）→
                // SkillResourceConvertRules.ResolveSubstitution（转换数学单源）；
                // from=hp 的可用池 = max(0, hp−MinHpRemain)（N-1，与 Missing 判据等价化）。
                // lifetime 的 whileChanneling 取值已随 W2b-7/B9 实装（消费点：SkillPrimitiveComponents:374-376 弹道 /
                // TraversalRuntime:833-879 传送门；三形态绑定引导窗口 30s 帽）⇒ 全字段已通，条目移除。
                // 它不是独立 schema 字段（是 lifetime 键的一个取值），本就没有可标的 Group 表面。
                // 子通道插入（G47，subchannel）：2026-12-04 夜尘拍板「取消这个功能」⇒ 登记条目整条移除（不是换表面），Entries 终态 0 条。

                // ============================================================================================
                // 专家档补标（2026-12-03 止血小单，审计 N1-N8）：以下字段此前落 Group 默认分支画死钮「专用编辑器」，
                // 玩家读不出「这是欠账」。甲组=运行时零消费 → 灰钮文案「未实装」；乙组=运行时已消费、仅缺编辑器 →
                // 灰钮文案「已生效·编辑器待建」（2026-12-04 尘拍板 a：去括号，不再提示手改 JSON）。两组口径不得混用（乙组写「未实装」＝谎报）。
                // W2b-8a（2026-12-04）：甲组**已清空** —— 运行时全部补实装（W2b-2～6），故三项改建乙组 `GroupPlaceholderEditorPending`；
                // weapon_filter / segments 两条彻底移除（前者是顶层 Select，运行时已消费 ⇒ 不能再置灰；后者有专用编辑器）。
                // ============================================================================================
                // modifiers（G18 改造槽）已随 W3 消费端实装（W3-1 Core 规则 / W3-2 运行时接线 / W3-3 预算+lint /
                // W3-4 专用编辑器）→ 本条目已移除（有专用编辑器的字段禁再挂 Group 占位，随动锁 tests/EditorControlsTests）。
                // weapon_filter（G30 攻击源武器过滤）已随 W2b-5b 实装：唯一消费域 = 赋能命中钩子
                // （SkillPrimitiveRunner:662 进 Arm，SkillEmpowerRuntime:285 → WeaponQualifies 真实过滤）⇒
                // 条目移除：它现在是**顶层 Select**，运行时已读 ⇒ 再无「置灰+未实装后缀」的理由（可改无效的前提已不成立）。
                // 非 empower 投送配过滤仍有 lint 黄 weapon_filter_not_consumed 提前提醒，不靠置灰兜。
                // empty_cast（空放分支，W2b-3）已随 W2b-8b-2 专用编辑器（BuildEmptyCastEditor）落地 ⇒ 条目彻底移除
                // （门不满足时换 fallback 载荷继续施放：SkillSystem:2221-2227 三态门 + SkillEmptyCastRegistry 加载期合成旁表 —— 运行时本已真实消费）。
                // passive_link（G31 被动→主动联动，W2b-6）已随 W2b-8b-2 专用编辑器（BuildPassiveLinkEditor）落地 ⇒ 条目彻底移除。
                // 运行时备忘：NotifyPassiveLink（PassiveRuntime:1782-1805）挂无属性媒介 SE → 联动主动开头读快照
                // ctx.LinkedBuffActive → G18 linked_buff 折入 → 成功后一次性摘除。
                // control_dr（C32 控制递减，W2b-2）已随 W2b-8b-2 专用编辑器（BuildControlDrEditor）落地 ⇒ 条目彻底移除。
                // 运行时备忘：Core 规则 SkillControlDrRules + 账本 SkillControlDrRuntime + SkillPayloadExecutor.ExecuteApplyDebuff 钩子（真递减/真免控）。
                // 乙组其余字段（运行时已实装、仅缺编辑器）已销账：environment / interrupt_matrix 随编辑器入口波
                // （eb7bde4）移除；true_body_variant 随 W1 A3 移除（契约 §8.9 O-7）；slot_replace 随 W1 A4 移除
                // （契约 §8.8「UI 无通路」销账）。
                // W2b-8b-2（2026-12-04）：empower / empty_cast / passive_link / control_dr 四项专用编辑器落地 ⇒ 全部条目移除，
                // 清单已空：所有登记项均已实装或拍板取消（subchannel，尘 2026-12-04 夜拍板）；toggle 随 G45、cast_queue 随 G27、resource_convert 随 G26 移除。**乙组口径（GroupPlaceholderEditorPending）暂空**，
                // 保留枚举值给日后“运行时已通、编辑器未做”的新字段（口径不得与甲组混用）。
            };

            /// <summary>字段 → 表面处置（未登记 = None，默认不标记）。</summary>
            public static SkillForgeUnimplementedSurface SurfaceOf(string field)
            {
                for (int i = 0; i < Entries.Count; i++)
                {
                    if (string.Equals(Entries[i].Field, field, StringComparison.Ordinal)) return Entries[i].Surface;
                }
                return SkillForgeUnimplementedSurface.None;
            }

            /// <summary>
            /// 表面 → Group 灰钮占位文案键（Core 单源纯函数；面板只调本函数，禁在 UI 层另写二级三元/死分支）。
            /// 返回：<see cref="SkillForgeUnimplementedSurface.GroupPlaceholder"/> → "forge_unimplemented"；
            /// <see cref="SkillForgeUnimplementedSurface.GroupPlaceholderEditorPending"/> → "forge_editor_pending"；
            /// 其余表面（TopLevelRow / EditorNoteRow / None）→ ""（不走 Group 占位文案）。
            /// 真值表由 tests/EditorControlsTests.PlaceholderTextKey_TruthTable 逐枚举值直测（返回即行为，死分支藏键必红）。
            /// </summary>
            public static string GroupPlaceholderTextKey(SkillForgeUnimplementedSurface surface)
            {
                switch (surface)
                {
                    case SkillForgeUnimplementedSurface.GroupPlaceholder:
                        return "forge_unimplemented";
                    case SkillForgeUnimplementedSurface.GroupPlaceholderEditorPending:
                        return "forge_editor_pending";
                    default:
                        return "";
                }
            }
        }

        // ============================================================================================
        // W2b-8b-2：四个专用编辑器（empower / empty_cast / passive_link / control_dr）的读写单源
        //
        // 分工（与 G21/G24/W1 编辑器同一条纪律）：本区只读写强类型 schema 字段 + 复用既有单源助手
        // （Payload*At 家族 / ApplyPayloadKindSeedDefaults / NumberRowError），**零战斗计算**；面板只画控件。
        // 三条共同口径：
        //   ① 缺省零残留：对象 null = 键缺失 = 旧行为；子字段全默认 ⇒ 写完归 null（序列化仍写 {}，读回 null）；
        //   ② 单源：窗口 T/N 语义转调 SkillEmpowerRules（Resolve / BudgetTriggerCount）；控制递减转调
        //      SkillControlDrRules（ConfigOf / Apply / StepFactor —— **编辑器与面板都禁重写阶梯数学**）；词表转调
        //      SkillDefV3Wire（WindowTypeNames / RepeatModeNames）；载荷种子转调 ApplyPayloadKindSeedDefaults；
        //   ③ 脏值分层：只拒 lint 红类（NaN/±∞/越界/非整数），黄类（advisory）放行由 lint 出字 ——
        //      编辑器比 lint 严会让作者「改不动」（与 finisher_window 同口径）。
        // ============================================================================================

        /// <summary>
        /// 赋能状态机编辑器（<c>empower</c> 顶层 Group；W2b-8b-2）。
        ///
        /// 开关口径（与 finisher 不同，必须记清）：<see cref="SkillDefEmpowerV3"/> **没有** enabled 字段 ——
        /// 「对象存在」就是「启用」（JSON 里 <c>empower:{}</c> 读回 null = 未启用）。故：
        ///   · <see cref="SetEnabled"/>(false) ⇒ 整个对象置 null（连同 attack_payload 一起移除，面板附注已声明）；
        ///   · 子字段写入 ⇒ Ensure 建对象（隐含启用；面板在关闭态把子行置灰，正常操作走不到）。
        /// 窗口 T/N 的「0 = 不限」语义归 <see cref="SkillEmpowerRules.Resolve"/>，本类只搬字面值。
        /// </summary>
        public static class SkillForgeEmpowerEditor
        {
            private static SkillDefEmpowerV3 Get(SkillDefV3 def) { return def != null ? def.Empower : null; }

            private static SkillDefEmpowerV3 Ensure(SkillDefV3 def)
            {
                if (def == null) return null;
                if (def.Empower == null) def.Empower = new SkillDefEmpowerV3();
                return def.Empower;
            }

            /// <summary>启用判定 = 对象存在（schema 无 enabled 字段）。</summary>
            public static bool IsEnabled(SkillDefV3 def) { return Get(def) != null; }

            /// <summary>
            /// 开关：开 ⇒ 建默认对象（either / T=0 / N=0 / refresh；此时 lint 黄 <c>empower_unlimited_window</c>
            /// 会提醒补窗口）；关 ⇒ **整个对象置 null**（含 attack_payload）。返回是否有变化。
            /// </summary>
            public static bool SetEnabled(SkillDefV3 def, bool on)
            {
                if (def == null) return false;
                if (on) return Ensure(def) != null;
                if (def.Empower == null) return false;
                def.Empower = null;
                return true;
            }

            /// <summary>窗口约束线名（缺对象 ⇒ 缺省 either）。越界枚举回落缺省而**不抛**（脏定义也要能画面板，判定归 lint 红）。</summary>
            public static string GetWindowType(SkillDefV3 def)
            {
                var e = Get(def);
                SkillDefWindowType v = e != null ? e.WindowType : SkillDefWindowType.Either;
                if (!Enum.IsDefined(typeof(SkillDefWindowType), v)) v = SkillDefWindowType.Either;
                return SkillDefV3Wire.WindowTypeToWire(v);
            }

            /// <summary>写窗口约束（闭集外拒收；解析按枚举反查线名，禁另抄一份 time/count/either 表）。</summary>
            public static bool SetWindowType(SkillDefV3 def, string wire)
            {
                SkillDefWindowType v;
                if (def == null || !TryParseWindowType(wire, out v)) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.WindowType = v;
                return true;
            }

            /// <summary>线名 → 窗口约束（Trim + 小写归一；词表单源 = 枚举反查 WindowTypeToWire）。</summary>
            public static bool TryParseWindowType(string raw, out SkillDefWindowType v)
            {
                v = SkillDefWindowType.Either;
                if (raw == null) return false;
                string s = raw.Trim().ToLowerInvariant();
                if (s.Length == 0) return false;
                foreach (SkillDefWindowType candidate in Enum.GetValues(typeof(SkillDefWindowType)))
                {
                    if (string.Equals(SkillDefV3Wire.WindowTypeToWire(candidate), s, StringComparison.Ordinal))
                    {
                        v = candidate;
                        return true;
                    }
                }
                return false;
            }

            /// <summary>窗口时长 T（秒；0 = 不限）。</summary>
            public static float GetWindowTime(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null ? e.WindowTime : 0f;
            }

            /// <summary>写窗口时长（有限且 ≥0；NaN/±∞/负 = lint 红脏值 ⇒ 拒收）。</summary>
            public static bool SetWindowTime(SkillDefV3 def, float seconds)
            {
                if (def == null || !IsFiniteNonNegative(seconds)) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.WindowTime = seconds;
                return true;
            }

            /// <summary>窗口时长输入行判定（空/非数字/负/NaN ⇒ 行内红字；回弹由面板做）。</summary>
            public static string WindowTimeRowError(string raw, out float parsed)
            {
                return NumberRowError(raw, false, out parsed);
            }

            /// <summary>窗口次数 N（0 = 不限）。</summary>
            public static int GetWindowCount(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null ? e.WindowCount : 0;
            }

            /// <summary>写窗口次数（非负整数；负数拒收）。</summary>
            public static bool SetWindowCount(SkillDefV3 def, int count)
            {
                if (def == null || count < 0) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.WindowCount = count;
                return true;
            }

            /// <summary>窗口次数输入行判定（必须是非负整数；小数/负/非数字/NaN ⇒ 行内红字）。</summary>
            public static string WindowCountRowError(string raw, out int parsed)
            {
                parsed = 0;
                string v = raw == null ? "" : raw.Trim();
                if (v.Length == 0) return "非法值，已恢复";
                int i;
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return "非法值，已恢复";
                if (i < 0) return "非法值，已恢复";
                parsed = i;
                return null;
            }

            /// <summary>重复施放语义线名（缺对象 ⇒ refresh）。越界枚举回落缺省而不抛。</summary>
            public static string GetRepeat(SkillDefV3 def)
            {
                var e = Get(def);
                SkillDefRepeatMode mode = e != null ? e.Repeat : SkillDefRepeatMode.Refresh;
                if (!Enum.IsDefined(typeof(SkillDefRepeatMode), mode)) mode = SkillDefRepeatMode.Refresh;
                return SkillDefV3Wire.RepeatModeToWire(mode);
            }

            /// <summary>写重复施放语义（闭集外拒收；解析复用 TryParseComboRefresh —— 同一枚举同一词表，禁第二份）。</summary>
            public static bool SetRepeat(SkillDefV3 def, string wire)
            {
                SkillDefRepeatMode mode;
                if (def == null || !TryParseComboRefresh(wire, out mode)) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.Repeat = mode;
                return true;
            }

            // ---------------- 矿/石特攻倍率（B 波 B1；值域与消毒单源 TerrainBonusRules） ----------------

            /// <summary>
            /// 矿/石特攻倍率（缺对象 ⇒ 1 = 关）。
            /// 读写往返单源在本区：面板行将来接入时只调这一对（与窗口 T/N 同形）；本片不改宿主面板（`SkillForgePanel`，需视觉验收）。
            /// 默认值落地 = schema 字段初始化器 `TerrainMult = 1f`（`Ensure` 建对象即得），无需在 `delivery_params` 落种（empower 要求空参数字典）。
            /// </summary>
            public static float GetTerrainMult(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null ? e.TerrainMult : TerrainBonusRules.MinTerrainMult;
            }

            /// <summary>
            /// 写矿/石特攻倍率：非有限值（NaN/±Inf）与越界（&lt;1 或 &gt;3）一律**拒收**。
            /// 为什么比运行时严：运行时钳制是「救脏定义不崩」，编辑器拒收是「不让作者写进一个 lint 红」（与 finisher/segments 编辑器同口径：只拒 lint 红类）。
            /// </summary>
            public static bool SetTerrainMult(SkillDefV3 def, float mult)
            {
                if (def == null || float.IsNaN(mult) || float.IsInfinity(mult)) return false;
                if (mult < TerrainBonusRules.MinTerrainMult || mult > TerrainBonusRules.MaxTerrainMult) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.TerrainMult = mult;
                return true;
            }

            /// <summary>倍率输入行判定（空/非数字/NaN/越界 ⇒ 行内红字；回弹由面板做）。</summary>
            public static string TerrainMultRowError(string raw, out float parsed)
            {
                // 先走既有行判定（空/非数字/NaN/±Inf/负值 ⇒ 非法），再叠 1..3 上下界（与 SetTerrainMult 拒收同层，
                // 不靠运行时钳制兜底：作者写 9 在面板上就得看到红字，而不是保存后静默变 3）。
                string err = NumberRowError(raw, false, out parsed);
                if (err != null) return err;
                if (parsed < TerrainBonusRules.MinTerrainMult || parsed > TerrainBonusRules.MaxTerrainMult) return "非法值，已恢复";
                return null;
            }

            // ---------------- 弹射链（empower.bounce_count / bounce_radius）----------------

            /// <summary>
            /// 弹射目标数（缺对象 ⇒ 0 = 不弹射）。
            /// 读写往返单源在本区：面板行将来接入时只调这一对（与窗口 T/N、<see cref="GetTerrainMult"/> 同形）；
            /// 本片不改宿主面板（`SkillForgePanel`，需视觉验收）。
            /// 默认值落地 = schema 字段初始化器 `BounceCount = 0`（`Ensure` 建对象即得），无需在 `delivery_params` 落种（empower 要求空参数字典）。
            /// </summary>
            public static int GetBounceCount(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null ? e.BounceCount : SkillBounceRules.BounceCountUnset;
            }

            /// <summary>
            /// 写弹射目标数：负数与大于 <see cref="SkillBounceRules.BounceCountMax"/> 一律**拒收**。
            /// 为什么比运行时严：运行时钳制是「救脏定义不崩」，编辑器拒收是「不让作者写进一个 lint 红」（与 <see cref="SetTerrainMult"/> 同口径）。
            /// 0 = 不弹射是合法值（哨兵），不拒。
            /// </summary>
            public static bool SetBounceCount(SkillDefV3 def, int count)
            {
                if (def == null || count < SkillBounceRules.BounceCountUnset || count > SkillBounceRules.BounceCountMax) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.BounceCount = count;
                return true;
            }

            /// <summary>目标数输入行判定（空/非整数/负/越上限 ⇒ 行内红字；回弹由面板做）。</summary>
            public static string BounceCountRowError(string raw, out int parsed)
            {
                parsed = 0;
                string v = raw == null ? "" : raw.Trim();
                if (v.Length == 0) return "非法值，已恢复";
                int i;
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return "非法值，已恢复";
                if (i < SkillBounceRules.BounceCountUnset || i > SkillBounceRules.BounceCountMax) return "非法值，已恢复";
                parsed = i;
                return null;
            }

            /// <summary>弹射链跳范围（米；缺对象 ⇒ 0 = 不弹射）。</summary>
            public static float GetBounceRadius(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null ? e.BounceRadius : SkillBounceRules.BounceRadiusUnset;
            }

            /// <summary>
            /// 写弹射链跳范围：非有限值（NaN/±Inf）与越界（小于 0 或大于 <see cref="SkillBounceRules.BounceRadiusMax"/>）一律**拒收**。
            /// 0 = 不弹射是合法值（哨兵），不拒。
            /// </summary>
            public static bool SetBounceRadius(SkillDefV3 def, float meters)
            {
                if (def == null || float.IsNaN(meters) || float.IsInfinity(meters)) return false;
                if (meters < SkillBounceRules.BounceRadiusUnset || meters > SkillBounceRules.BounceRadiusMax) return false;
                var e = Ensure(def);
                if (e == null) return false;
                e.BounceRadius = meters;
                return true;
            }

            /// <summary>跳范围输入行判定（空/非数字/NaN/越界 ⇒ 行内红字；与 <see cref="SetBounceRadius"/> 拒收同层）。</summary>
            public static string BounceRadiusRowError(string raw, out float parsed)
            {
                string err = NumberRowError(raw, false, out parsed);
                if (err != null) return err;
                if (parsed > SkillBounceRules.BounceRadiusMax) return "非法值，已恢复";
                return null;
            }

            // ---------------- attack_payload（单载荷；null = 没有可携带载荷 ⇒ lint 红 empower_no_payload） ----------------

            public static bool HasAttackPayload(SkillDefV3 def)
            {
                var e = Get(def);
                return e != null && e.AttackPayload != null;
            }

            /// <summary>单载荷包装成列表喂既有单源助手（列表是临时的，元素是**同一引用** ⇒ 写入仍落到 schema 字段）。</summary>
            private static List<SkillDefPayloadV3> PayloadList(SkillDefV3 def)
            {
                var e = Get(def);
                if (e == null || e.AttackPayload == null) return null;
                return new List<SkillDefPayloadV3> { e.AttackPayload };
            }

            public static SkillPayloadKind GetAttackPayloadKind(SkillDefV3 def)
            {
                return PayloadKindAt(PayloadList(def), 0);
            }

            /// <summary>加攻击载荷（建块 + 按 kind 补必需/缺省种子，单源 ApplyPayloadKindSeedDefaults）。已有载荷 ⇒ false。</summary>
            public static bool AddAttackPayload(SkillDefV3 def, SkillPayloadKind kind)
            {
                if (def == null) return false;
                var e = Ensure(def);
                if (e == null || e.AttackPayload != null) return false;
                var p = new SkillDefPayloadV3 { Kind = kind };
                ApplyPayloadKindSeedDefaults(p, kind);
                e.AttackPayload = p;
                return true;
            }

            public static bool RemoveAttackPayload(SkillDefV3 def)
            {
                var e = Get(def);
                if (e == null || e.AttackPayload == null) return false;
                e.AttackPayload = null;
                return true;
            }

            /// <summary>换载荷种类（清新 kind 不消费的旧键 + 补缺省种子，全走 SetPayloadKindAt 单源）。</summary>
            public static bool SetAttackPayloadKind(SkillDefV3 def, SkillPayloadKind kind, out IList<string> removedKeys)
            {
                if (def == null) { removedKeys = Array.Empty<string>(); return false; }
                return SetPayloadKindAt(PayloadList(def), 0, kind, out removedKeys);
            }

            public static List<string> GetAttackPayloadParamKeys(SkillDefV3 def)
            {
                return PayloadParamKeysAt(PayloadList(def), 0);
            }

            public static string GetAttackPayloadParam(SkillDefV3 def, string key)
            {
                return PayloadParamAt(PayloadList(def), 0, key);
            }

            public static bool SetAttackPayloadParam(SkillDefV3 def, string key, string value)
            {
                if (def == null) return false;
                return SetPayloadParamAt(PayloadList(def), 0, key, value);
            }

            public static ParamDictAddResult TryAddAttackPayloadParam(SkillDefV3 def, string key, string value)
            {
                return TryAddPayloadParamAt(PayloadList(def), 0, key, value);
            }

            /// <summary>
            /// 预算折入次数（单源 <see cref="SkillEmpowerRules.BudgetTriggerCount"/>：不限次 ⇒ 帽 EmpowerBudgetCountCap；
            /// 限次 ⇒ 钳 [1, cap]）。**禁面板照抄 min(max(N,1),10)** —— N=0 时公式给 1、代码给帽 10（W2b-5a N3 硬项）。
            /// </summary>
            public static int BudgetTriggerCount(SkillDefV3 def)
            {
                return SkillEmpowerRules.BudgetTriggerCount(Get(def));
            }

            /// <summary>窗口是否两面都不限（给面板只读摘要；未启用 ⇒ false，避免关着时误报「不限」）。</summary>
            public static bool IsUnlimitedWindow(SkillDefV3 def)
            {
                return Get(def) != null && SkillEmpowerRules.Resolve(Get(def)).UnlimitedWindow;
            }
        }

        /// <summary>控制递减编辑器（<c>control_dr</c> 顶层 Group；W2b-8b-2）。</summary>
        public static class SkillForgeControlDrEditor
        {
            private static SkillDefControlDrV3 Get(SkillDefV3 def) { return def != null ? def.ControlDr : null; }

            private static SkillDefControlDrV3 Ensure(SkillDefV3 def)
            {
                if (def == null) return null;
                if (def.ControlDr == null) def.ControlDr = new SkillDefControlDrV3();
                return def.ControlDr;
            }

            /// <summary>全默认态（关 + ratio/window/immune_at 全 0）= 未编辑。</summary>
            public static bool IsDefaultState(SkillDefControlDrV3 c)
            {
                return c == null || (!c.Enabled && c.Ratio == 0f && c.Window == 0f && c.ImmuneAt == 0);
            }

            private static void Normalize(SkillDefV3 def)
            {
                if (def != null && IsDefaultState(def.ControlDr)) def.ControlDr = null;
            }

            public static bool GetEnabled(SkillDefV3 def)
            {
                var c = Get(def);
                return c != null && c.Enabled;
            }

            /// <summary>开关：开 ⇒ 建对象置真；关 ⇒ 置假后归一（其余子字段全默认才去对象）。</summary>
            public static bool SetEnabled(SkillDefV3 def, bool on)
            {
                if (def == null) return false;
                if (!on)
                {
                    var cur = Get(def);
                    if (cur == null || !cur.Enabled) return false;
                    cur.Enabled = false;
                    Normalize(def);
                    return true;
                }
                var c = Ensure(def);
                if (c == null) return false;
                c.Enabled = true;
                return true;
            }

            public static float GetRatio(SkillDefV3 def)
            {
                var c = Get(def);
                return c != null ? c.Ratio : 0f;
            }

            /// <summary>写递减比（有限且 0..1；NaN/±∞/越界 = lint 红 ⇒ 拒收）。</summary>
            public static bool SetRatio(SkillDefV3 def, float ratio)
            {
                if (def == null) return false;
                if (float.IsNaN(ratio) || float.IsInfinity(ratio)) return false;
                if (ratio < 0f || ratio > 1f) return false;
                var c = Ensure(def);
                if (c == null) return false;
                c.Ratio = ratio;
                return true;
            }

            /// <summary>递减比输入行判定（复用 NumberRowError 的 NaN/负拒绝 + 上界 1，声明域 = Unit()）。</summary>
            public static string RatioRowError(string raw, out float parsed)
            {
                string err = NumberRowError(raw, false, out parsed);
                if (err != null) return err;
                if (parsed > 1f) { parsed = 0f; return "非法值，已恢复"; }
                return null;
            }

            public static float GetWindow(SkillDefV3 def)
            {
                var c = Get(def);
                return c != null ? c.Window : 0f;
            }

            /// <summary>写重置窗口（有限且 ≥0；NaN/±∞/负 = lint 红 ⇒ 拒收）。</summary>
            public static bool SetWindow(SkillDefV3 def, float seconds)
            {
                if (def == null || !IsFiniteNonNegative(seconds)) return false;
                var c = Ensure(def);
                if (c == null) return false;
                c.Window = seconds;
                return true;
            }

            public static string WindowRowError(string raw, out float parsed)
            {
                return NumberRowError(raw, false, out parsed);
            }

            public static int GetImmuneAt(SkillDefV3 def)
            {
                var c = Get(def);
                return c != null ? c.ImmuneAt : 0;
            }

            /// <summary>写免控次数（非负整数；负数拒收）。</summary>
            public static bool SetImmuneAt(SkillDefV3 def, int immuneAt)
            {
                if (def == null || immuneAt < 0) return false;
                var c = Ensure(def);
                if (c == null) return false;
                c.ImmuneAt = immuneAt;
                return true;
            }

            public static string ImmuneAtRowError(string raw, out int parsed)
            {
                parsed = 0;
                string v = raw == null ? "" : raw.Trim();
                if (v.Length == 0) return "非法值，已恢复";
                int i;
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return "非法值，已恢复";
                if (i < 0) return "非法值，已恢复";
                parsed = i;
                return null;
            }

            /// <summary>
            /// 阶梯乘数预览（**只调 <see cref="SkillControlDrRules.Apply"/>，编辑器与面板都禁重写阶梯档位**）：
            /// previousCount = 账本里该 (目标, 种类, 技能) 的已有次数；elapsed 传 0 = 窗口内。
            /// baseDur 传 1 ⇒ 返回的就是保留乘数（免控 ⇒ 0；未启用 ⇒ 恰 1.0f）。
            /// </summary>
            public static float PreviewFactor(SkillDefV3 def, int previousCount)
            {
                var cfg = SkillControlDrRules.ConfigOf(Get(def));
                return SkillControlDrRules.Apply(1f, cfg, previousCount, 0f).Factor;
            }
        }

        // ============================================================================================
        // G21 削韧处决窗口编辑（finisher_window 顶层 Group；C3-5 片，2026-12-04）
        // 消费链（本区只读写强类型字段，零战斗计算）：运行时注入 C3-3（SkillPayloadExecutor 逐目标折入 G18 目标侧池）、
        // 预算折入与 lint C3-4（SkillForgeBudget 数学峰值折入 + SkillDefV3Lint.CheckFinisherWindow 六条）。
        // 单源：词表/解析转调 SkillDefV3Wire.FinisherTriggerNames / TryParseFinisherTrigger（→ SkillFinisherRules）；
        // 缺省值与中性值转调 SkillFinisherRules（DefaultHpThreshold / NeutralFactor），禁在编辑器另写字面量第二份。
        //
        // 缺省口径（仿 SkillForgeTrueBodyVariantEditor / SkillForgeSlotReplaceEditor）：对象 null = 键缺失 = 旧行为；
        // 逐项改回默认（Enabled=false / Trigger=staggered / HpThreshold=0.3 / Multiplier=1 / Cost=0）⇒ 对象归 null，
        // 序列化仍写 {}（ReadFinisherWindow 读回 null），与未编辑定义逐字节等价——C3-4 已证「显式 enabled=false
        // 与键缺失」预算位级相同，故归 null 不改任何行为。
        //
        // 脏值口径（与 lint 色档**分层**：红类在编辑器拒收，黄类放行由 lint 出黄字，防「编辑器比 lint 严」造成改不动）：
        //   HpThreshold 有限且 0..1（越界 = lint 红 range_violation）→ 拒收；
        //   Multiplier  有限且 >0（NaN/±∞/≤0 = lint 红 finisher_multiplier_dirty）→ 拒收；
        //               0.5..3.0 之外的有限正值 = lint 黄 finisher_multiplier_clamped（advisory）→ 允许保存；
        //   Cost        有限且 ≥0（<0 = lint 红 range_violation，NaN/±∞ = lint 红 finisher_cost_dirty）→ 拒收。
        // ============================================================================================

        /// <summary>处决窗口对象（null = 键缺失 / 未配置；读侧不建对象）。</summary>
        public static SkillDefFinisherWindowV3 GetFinisherWindow(SkillDefV3 def)
        {
            return def != null ? def.FinisherWindow : null;
        }

        /// <summary>全默认态判定（= 未编辑：关 + 硬直 + 缺省阈值 + 中性倍率 + 零代价）。</summary>
        public static bool IsDefaultFinisherWindow(SkillDefFinisherWindowV3 w)
        {
            if (w == null) return true;
            return !w.Enabled
                && w.Trigger == SkillFinisherTrigger.Staggered
                && w.HpThreshold == SkillFinisherRules.DefaultHpThreshold
                && w.Multiplier == SkillFinisherRules.NeutralFactor
                && w.Cost == 0f
                && !w.Execute;
        }

        private static SkillDefFinisherWindowV3 EnsureFinisherWindow(SkillDefV3 def)
        {
            if (def == null) return null;
            if (def.FinisherWindow == null) def.FinisherWindow = new SkillDefFinisherWindowV3();
            return def.FinisherWindow;
        }

        /// <summary>写完归一：全默认 ⇒ 去对象（不落空壳；与未编辑定义序列化逐字节等价）。</summary>
        private static void NormalizeFinisherWindow(SkillDefV3 def)
        {
            if (def != null && IsDefaultFinisherWindow(def.FinisherWindow)) def.FinisherWindow = null;
        }

        /// <summary>开关（缺对象 ⇒ false）。</summary>
        public static bool GetFinisherWindowEnabled(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            return w != null && w.Enabled;
        }

        /// <summary>
        /// 开关：开 ⇒ 建对象并置真；关 ⇒ 置假后归一（其余子字段全默认则去对象）。
        /// 返回 false = 空定义，或「关→关」时根本没有对象可关（不凭空造对象，与 true_body_variant 同款）。
        /// </summary>
        public static bool SetFinisherWindowEnabled(SkillDefV3 def, bool on)
        {
            if (def == null) return false;
            if (!on)
            {
                var cur = GetFinisherWindow(def);
                if (cur == null || !cur.Enabled) return false;
                cur.Enabled = false;
                NormalizeFinisherWindow(def);
                return true;
            }
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Enabled = true;
            return true;
        }

        // P2-3：低于阈值即死开关（缺对象 ⇒ false）。面板 / 手写 JSON / 编辑 API 共用同一字段。
        public static bool GetFinisherWindowExecute(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            return w != null && w.Execute;
        }

        // 写侧：开 ⇒ 建对象并置真（Enabled 不动，由开关行单独控制）；关 ⇒ 置假后归一。
        public static bool SetFinisherWindowExecute(SkillDefV3 def, bool on)
        {
            if (def == null) return false;
            if (!on)
            {
                var cur = GetFinisherWindow(def);
                if (cur == null || !cur.Execute) return false;
                cur.Execute = false;
                NormalizeFinisherWindow(def);
                return true;
            }
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Execute = true;
            return true;
        }

        /// <summary>
        /// trigger 线名（缺对象 ⇒ 缺省 staggered）。越界枚举值回落缺省而**不抛**：手改/程序构造的脏定义
        /// 也要能把面板画出来，真正的判定交 lint 红字 <c>finisher_trigger_invalid</c>
        /// （与已退役的改造槽 Op 口径一致：越界枚举回落缺省而不抛）。
        /// </summary>
        public static string GetFinisherWindowTrigger(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            SkillFinisherTrigger t = w != null ? w.Trigger : SkillFinisherTrigger.Staggered;
            if (!SkillFinisherRules.IsKnownTrigger(t)) t = SkillFinisherTrigger.Staggered;
            return SkillDefV3Wire.FinisherTriggerToWire(t);
        }

        /// <summary>写 trigger（词表外拒收；**不改 Enabled**——允许先配后开，开=旧行为切换键）。</summary>
        public static bool SetFinisherWindowTrigger(SkillDefV3 def, string wire)
        {
            if (def == null) return false;
            SkillFinisherTrigger t;
            if (!SkillDefV3Wire.TryParseFinisherTrigger(wire, out t)) return false;
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Trigger = t;
            NormalizeFinisherWindow(def);
            return true;
        }

        /// <summary>残血阈值（缺对象 ⇒ 缺省 <see cref="SkillFinisherRules.DefaultHpThreshold"/>）。</summary>
        public static float GetFinisherWindowHpThreshold(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            return w != null ? w.HpThreshold : SkillFinisherRules.DefaultHpThreshold;
        }

        /// <summary>
        /// 写残血阈值：非有限 / 负 / &gt;1 一律拒收（声明域 <c>Unit()</c> 即比例 0..1；越界 = lint 红
        /// <c>range_violation</c>，编辑器不得产出红定义）。手改 JSON 的越界值读侧仍保真显示，由 lint 红字兜底。
        /// </summary>
        public static bool SetFinisherWindowHpThreshold(SkillDefV3 def, float threshold)
        {
            if (def == null) return false;
            if (float.IsNaN(threshold) || float.IsInfinity(threshold)) return false;
            if (threshold < 0f || threshold > 1f) return false;
            // 注（积分片 b · I4/C3）：**治理帽不在这层拦**——本函数只保证值域 [0,1]，与历史逐位一致。
            // 单体/群体差异化治理帽（0.3 / 0.1）由三道口分担：① 行输入判定
            // <see cref="FinisherHpThresholdRowError(string, SkillDefV3, out float)"/>（面板实时拦，带真话尾句）；
            // ② 写门 SkillGovernanceRules.CheckLimits（自定义定义保存拒）；③ lint 黄字（内置历史行只告不拦）。
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.HpThreshold = threshold;
            NormalizeFinisherWindow(def);
            return true;
        }

        /// <summary>处决倍率（缺对象 ⇒ 中性 <see cref="SkillFinisherRules.NeutralFactor"/>）。</summary>
        public static float GetFinisherWindowMultiplier(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            return w != null ? w.Multiplier : SkillFinisherRules.NeutralFactor;
        }

        /// <summary>
        /// 写处决倍率：非有限 / ≤0 拒收（运行时回落中性 = 配了不生效，编辑器不得放进去装作生效）；
        /// [0.5,3.0] 之外的**有限正值放行**——运行时钳端点 + lint 黄字 <c>finisher_multiplier_clamped</c>
        /// （advisory 可保存；与 G18 单槽值域「钳制不是拒绝」同口径，禁在此另写区间判断）。
        /// </summary>
        public static bool SetFinisherWindowMultiplier(SkillDefV3 def, float multiplier)
        {
            if (def == null || !IsFinitePositive(multiplier)) return false;
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Multiplier = multiplier;
            NormalizeFinisherWindow(def);
            return true;
        }

        /// <summary>预算代价（缺对象 ⇒ 0）。</summary>
        public static float GetFinisherWindowCost(SkillDefV3 def)
        {
            var w = GetFinisherWindow(def);
            return w != null ? w.Cost : 0f;
        }

        /// <summary>
        /// 写预算代价：非有限 / 负值拒收（<see cref="SkillForgeBudget.FinisherCost"/> 只计 enabled 且 ≥0 的有限值；
        /// 负值不是「加分」而是无意义输入）。
        /// </summary>
        public static bool SetFinisherWindowCost(SkillDefV3 def, float cost)
        {
            if (def == null || !IsFiniteNonNegative(cost)) return false;
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Cost = cost;
            NormalizeFinisherWindow(def);
            return true;
        }

        /// <summary>
        /// 按整窗写入（原子：任一项非法即整体拒写，不留半改状态；仿已退役的改造槽整窗写法）。
        /// <b>仅测试/程序化消费</b>：面板走逐字段 setter（每个控件只改一个字段、改完即时回显并刷 lint），
        /// 生产路径不调用本函数；保留它给「整窗原子性」留一条可测的统一入口。
        /// </summary>
        public static bool SetFinisherWindow(SkillDefV3 def, bool enabled, string triggerWire, float hpThreshold, float multiplier, float cost)
        {
            if (def == null) return false;
            SkillFinisherTrigger trigger;
            if (!SkillDefV3Wire.TryParseFinisherTrigger(triggerWire, out trigger)) return false;
            if (float.IsNaN(hpThreshold) || float.IsInfinity(hpThreshold)) return false;
            if (hpThreshold < 0f || hpThreshold > 1f) return false;
            if (!IsFinitePositive(multiplier)) return false;
            if (!IsFiniteNonNegative(cost)) return false;
            var w = EnsureFinisherWindow(def);
            if (w == null) return false;
            w.Enabled = enabled;
            w.Trigger = trigger;
            w.HpThreshold = hpThreshold;
            w.Multiplier = multiplier;
            w.Cost = cost;
            NormalizeFinisherWindow(def);
            return true;
        }

        /// <summary>
        /// 残血阈值行输入判定（面板 onEndEdit 用）：null = 合法；非 null = 行内红字文案。
        /// 复用 <see cref="NumberRowError"/>（非数字 / NaN / ±∞ / 负值）+ 上界 1（声明域 <c>Unit()</c>，与 lint
        /// <c>CheckRange</c> 消费同一份元数据）。
        /// </summary>
        public static string FinisherHpThresholdRowError(string raw, out float parsed)
        {
            string err = NumberRowError(raw, false, out parsed);
            if (err != null) return err;
            if (parsed > 1f) { parsed = 0f; return "非法值，已恢复"; }
            return null;
        }

        /// <summary>
        /// 处决线行输入判定（**带定义上下文**：同一字段在单体/群体形态上帽不同，积分片 b · I4/C3）。
        /// <para>与无 def 版同口径（先查数值非法），再查治理帽；超帽 ⇒ 返回整句红字（调用方据此不落盘）。</para>
        /// </summary>
        public static string FinisherHpThresholdRowError(string raw, SkillDefV3 def, out float parsed)
        {
            string err = FinisherHpThresholdRowError(raw, out parsed);
            if (err != null) return err;
            float limit;
            string message;
            if (SkillForgeLimitRules.TryCheckFinisherThreshold(def, parsed, SkillGovernanceRules.RuntimeLimits, true, out limit, out message))
            {
                parsed = 0f;
                return message;
            }
            return null;
        }

        /// <summary>处决倍率行输入判定（同口径；≤0 拒收，[0.5,3] 之外放行由 lint 黄字提示）。</summary>
        public static string FinisherMultiplierRowError(string raw, out float parsed)
        {
            string err = NumberRowError(raw, false, out parsed);
            if (err != null) return err;
            if (parsed <= 0f) { parsed = 0f; return "非法值，已恢复"; }
            return null;
        }

        /// <summary>预算代价行输入判定（同口径；0 合法，负值 / NaN / ∞ 拒收）。</summary>
        public static string FinisherCostRowError(string raw, out float parsed)
        {
            return NumberRowError(raw, false, out parsed);
        }



        // ============================================================================================
        // G45 开关技（C2-3）：专用编辑器访问器（六字段 + off_payloads 列表）
        //
        // 口径：
        //   · 数值只做「能不能写」的拒收（非有限 / 负），钳制与算术归 SkillToggleRules（本处零第二份公式）；
        //   · off_cd_ratio 允许 >1（lint 黄披露 + 运行时钳 [0,1]），不在这里硬拒；
        //   · off_payloads 复用 payload 列表级单源助手（AddPayloadAt / PayloadAt / PayloadParamAt）⇒ 与主定义
        //     payloads 同一套 kind 种子/取值口径，禁第二套；
        //   · 全中性 ⇒ 去对象（不落空壳；与未编辑定义序列化逐字节等价）。
        // ============================================================================================

        /// <summary>off_payloads 上限（面板防误点/防御性；超出拒收，不静默丢）。</summary>
        public const int MaxToggleOffPayloads = 8;

        /// <summary>取 toggle 容器（不创建；null = 未配置 = 旧行为）。</summary>
        public static SkillDefToggleV3 GetToggle(SkillDefV3 def)
        {
            return def != null ? def.Toggle : null;
        }

        /// <summary>是否全中性（七字段全缺省 + off_payloads 空）⇒ 归一后去对象。用**原值**判，避免脏值被消毒后误判。</summary>
        public static bool IsDefaultToggle(SkillDefToggleV3 t)
        {
            if (t == null) return true;
            return !t.Enabled
                && t.DrainPerSec == 0f
                && t.DrainResource == SkillResourceKind.Spirit
                && t.MaxDuration == 0f
                && t.MinOnSeconds == 0f
                && t.OffCdRatio == 0f
                && (t.OffPayloads == null || t.OffPayloads.Count == 0);
        }

        private static SkillDefToggleV3 EnsureToggle(SkillDefV3 def)
        {
            if (def == null) return null;
            if (def.Toggle == null) def.Toggle = new SkillDefToggleV3();
            return def.Toggle;
        }

        /// <summary>写完归一：全中性 ⇒ 去对象（不落空壳）。</summary>
        private static void NormalizeToggle(SkillDefV3 def)
        {
            if (def != null && IsDefaultToggle(def.Toggle)) def.Toggle = null;
        }

        /// <summary>开关是否开启（缺容器 ⇒ false）。</summary>
        public static bool GetToggleEnabled(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null && t.Enabled;
        }

        /// <summary>写开关：开 ⇒ 建容器（不动其它字段，允许先配后开）；关 ⇒ 置 false 并归一（全中性则去对象）。</summary>
        public static bool SetToggleEnabled(SkillDefV3 def, bool on)
        {
            if (def == null) return false;
            if (!on)
            {
                var cur = GetToggle(def);
                if (cur == null || !cur.Enabled) return false;
                cur.Enabled = false;
                NormalizeToggle(def);
                return true;
            }
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.Enabled = true;
            return true;
        }

        /// <summary>持续消耗（点/秒；缺容器 ⇒ 0）。</summary>
        public static float GetToggleDrainPerSec(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null ? t.DrainPerSec : 0f;
        }

        /// <summary>写持续消耗：非有限 / 负拒收（运行时会把脏值当 0；面板不制造脏值）。</summary>
        public static bool SetToggleDrainPerSec(SkillDefV3 def, float value)
        {
            if (def == null || !IsFiniteNonNegative(value)) return false;
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.DrainPerSec = value;
            NormalizeToggle(def);
            return true;
        }

        /// <summary>持续消耗资源维线名（缺容器 ⇒ spirit 缺省；越界枚举回落 spirit 而不抛，判定交 lint 红）。</summary>
        public static string GetToggleDrainResource(SkillDefV3 def)
        {
            var t = GetToggle(def);
            SkillResourceKind r = t != null ? t.DrainResource : SkillResourceKind.Spirit;
            if (!Enum.IsDefined(typeof(SkillResourceKind), r)) r = SkillResourceKind.Spirit;
            return SkillResourceVocabulary.ToWire(r);
        }

        /// <summary>写资源维（闭集精确匹配 hp/spirit/stamina；词表外拒收，禁洗成缺省）。</summary>
        public static bool SetToggleDrainResource(SkillDefV3 def, string wire)
        {
            if (def == null) return false;
            SkillResourceKind r;
            if (!SkillResourceVocabulary.TryParse(wire, out r)) return false;
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.DrainResource = r;
            NormalizeToggle(def);
            return true;
        }

        /// <summary>最长维持（秒；0 = 不限）。</summary>
        public static float GetToggleMaxDuration(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null ? t.MaxDuration : 0f;
        }

        /// <summary>写最长维持：非有限 / 负拒收。</summary>
        public static bool SetToggleMaxDuration(SkillDefV3 def, float value)
        {
            if (def == null || !IsFiniteNonNegative(value)) return false;
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.MaxDuration = value;
            NormalizeToggle(def);
            return true;
        }

        /// <summary>关闭退 CD 比（0 = 不退；1 = 全退）。</summary>
        public static float GetToggleOffCdRatio(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null ? t.OffCdRatio : 0f;
        }

        /// <summary>写退 CD 比：非有限 / 负拒收；**&gt;1 放行**（lint 黄 toggle_off_refund_high + 运行时钳到 1）。</summary>
        public static bool SetToggleOffCdRatio(SkillDefV3 def, float value)
        {
            if (def == null || !IsFiniteNonNegative(value)) return false;
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.OffCdRatio = value;
            NormalizeToggle(def);
            return true;
        }

        /// <summary>最短维持秒数（缺容器 ⇒ 0 = 旧行为）。</summary>
        public static float GetToggleMinOn(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null ? t.MinOnSeconds : 0f;
        }

        /// <summary>写最短维持（秒）：非有限 / 负拒收（脏值方向保守：不把「永远关不掉」写进定义）；归一去对象同其余字段。</summary>
        public static bool SetToggleMinOn(SkillDefV3 def, float value)
        {
            if (def == null || !IsFiniteNonNegative(value)) return false;
            var t = EnsureToggle(def);
            if (t == null) return false;
            t.MinOnSeconds = value;
            NormalizeToggle(def);
            return true;
        }

        /// <summary>关闭载荷条数（缺容器 ⇒ 0）。</summary>
        public static int GetToggleOffPayloadCount(SkillDefV3 def)
        {
            var t = GetToggle(def);
            return t != null && t.OffPayloads != null ? t.OffPayloads.Count : 0;
        }

        /// <summary>追加一条关闭载荷（按 kind 补语义种子；超上限拒收）。</summary>
        public static bool AddToggleOffPayload(SkillDefV3 def, SkillPayloadKind kind)
        {
            var t = EnsureToggle(def);
            if (t == null) return false;
            if (t.OffPayloads == null) t.OffPayloads = new List<SkillDefPayloadV3>();
            if (t.OffPayloads.Count >= MaxToggleOffPayloads) return false;
            AddPayloadAt(t.OffPayloads, kind);   // 与主定义 payloads 同一套建块+种子（禁第二套）
            NormalizeToggle(def);
            return true;
        }

        /// <summary>删除一条关闭载荷（越界拒收；不造空位）。</summary>
        public static bool RemoveToggleOffPayload(SkillDefV3 def, int index)
        {
            var t = GetToggle(def);
            if (t == null || t.OffPayloads == null || index < 0 || index >= t.OffPayloads.Count) return false;
            t.OffPayloads.RemoveAt(index);
            NormalizeToggle(def);
            return true;
        }

        /// <summary>第 index 条关闭载荷的 kind 线名（越界 ⇒ damage 缺省，不抛）。</summary>
        public static string GetToggleOffPayloadKind(SkillDefV3 def, int index)
        {
            var t = GetToggle(def);
            return SkillV2Enums.ToWire(PayloadKindAt(t != null ? t.OffPayloads : null, index));
        }

        /// <summary>写第 index 条关闭载荷的 kind（词表外/越界拒收）。</summary>
        public static bool SetToggleOffPayloadKind(SkillDefV3 def, int index, string wire)
        {
            var t = GetToggle(def);
            if (t == null || t.OffPayloads == null || index < 0 || index >= t.OffPayloads.Count) return false;
            SkillPayloadKind kind;
            if (!SkillV2Enums.TryParsePayloadKind(wire, out kind)) return false;
            var p = t.OffPayloads[index];
            if (p == null) return false;
            p.Kind = kind;
            return true;
        }

        /// <summary>第 index 条关闭载荷的参数键清单（空/越界 ⇒ 空表）。</summary>
        public static List<string> GetToggleOffPayloadParamKeys(SkillDefV3 def, int index)
        {
            var t = GetToggle(def);
            var p = PayloadAt(t != null ? t.OffPayloads : null, index);
            var keys = new List<string>();
            if (p == null || p.Params == null) return keys;
            foreach (var kv in p.Params) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        /// <summary>读第 index 条关闭载荷的参数值（缺 ⇒ ""）。</summary>
        public static string GetToggleOffPayloadParam(SkillDefV3 def, int index, string key)
        {
            var t = GetToggle(def);
            return PayloadParamAt(t != null ? t.OffPayloads : null, index, key) ?? "";
        }

        /// <summary>写参数值（null/空 ⇒ 删键；越界拒收）。</summary>
        public static bool SetToggleOffPayloadParam(SkillDefV3 def, int index, string key, string value)
        {
            var t = GetToggle(def);
            var p = PayloadAt(t != null ? t.OffPayloads : null, index);
            if (p == null || string.IsNullOrEmpty(key)) return false;
            if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
            if (value == null)
            {
                p.Params.Remove(key);
                return true;
            }
            p.Params[key] = value;
            return true;
        }

        /// <summary>删参数键（越界/缺键拒收）。</summary>
        public static bool RemoveToggleOffPayloadParam(SkillDefV3 def, int index, string key)
        {
            var t = GetToggle(def);
            var p = PayloadAt(t != null ? t.OffPayloads : null, index);
            if (p == null || p.Params == null || string.IsNullOrEmpty(key)) return false;
            return p.Params.Remove(key);
        }

        /// <summary>
        /// 资源维下拉候选（**同一引用**转出元数据 RangeSpec.Allowed ⇒ 界面与 lint 同源，禁第二份三词表）。
        /// </summary>
        public static IReadOnlyList<string> ToggleDrainResourceOptions()
        {
            SkillDefFieldMeta meta;
            if (SkillDefFieldMetaTable.TryGet("toggle.drain_resource", out meta)) return meta.RangeSpec.Allowed;
            return SkillResourceVocabulary.Names;
        }

        // ============================================================================================
        // G26 资源互换 / 双资源付账（C9）：容器读写 + 五字段访问器（面板只画控件，判定/钳制全在 Core）。
        // 缺省值 = SkillDefResourceConvertV3 字段初始值（enabled=false / from=spirit / to=hp / ratio=1 / cap=0）；
        // 五字段全中性 ⇒ 归一去对象（序列化与「从未配置」逐字节等价，JSON 缺省 `{}` 往返不变）。
        // 写入穷举（脏值拒写；值域边界**放行**给运行时钳 + lint 黄，面板不制造脏值也不替 Core 判值域）：
        //   ratio 拒非有限与 ≤0；cap 拒非有限与负（0 = 不限）。
        // ============================================================================================

        /// <summary>
        /// 该 scope 是否消费 <c>scope_value</c>（面板置灰判据的**唯一**入口）。判据与 lint
        /// `CheckComboScopeValue` 同义：slot / school / tag 三者消费，self / all 不消费。
        /// 语义权威仍是 lint（越界 scope 由它出红），本函数只决定「输入框能不能点」+ 开关启用时的空取值补齐。
        /// </summary>
        public static bool ComboScopeNeedsValue(string scopeWire)
        {
            SkillCostRules.CdScope scope;
            if (!SkillCostRules.TryParseScope(scopeWire, out scope)) return false;
            return ComboScopeNeedsValue(scope);
        }

        /// <summary>
        /// 枚举重载（不绕线名一转，供已持有枚举的调用方直接用：如各专用编辑器写入口拿
        /// <c>SkillDefComboWindowV3.Scope</c> 时——该字段可能是手改的越界枚举，走线名会先被 <c>ToWire</c> 抛穿）。
        /// 越界枚举一律 false（不消费），与词表外 → false 同口径。
        /// </summary>
        public static bool ComboScopeNeedsValue(SkillCostRules.CdScope scope)
        {
            return scope == SkillCostRules.CdScope.Slot
                || scope == SkillCostRules.CdScope.School
                || scope == SkillCostRules.CdScope.Tag;
        }

        /// <summary>线名 → 刷新语义（Trim + 小写归一；词表单源 = 枚举反查 <see cref="SkillDefV3Wire.RepeatModeToWire"/>）。</summary>
        public static bool TryParseComboRefresh(string raw, out SkillDefRepeatMode mode)
        {
            mode = SkillDefRepeatMode.Refresh;
            if (raw == null) return false;
            string v = raw.Trim().ToLowerInvariant();
            if (v.Length == 0) return false;
            foreach (SkillDefRepeatMode candidate in Enum.GetValues(typeof(SkillDefRepeatMode)))
            {
                if (string.Equals(SkillDefV3Wire.RepeatModeToWire(candidate), v, StringComparison.Ordinal))
                {
                    mode = candidate;
                    return true;
                }
            }
            return false;
        }

        /// <summary>冷却减免比例行输入判定（同口径；0 合法、&gt;1 放行，由 lint 黄字提示）。</summary>
        public static string ComboCdReduceRowError(string raw, out float parsed)
        {
            return NumberRowError(raw, false, out parsed);
        }
        // ============================================================================================
        // G27 施法队列 / 预输入（cast_queue）编辑 API：两字段（enabled / window）。
        // 口径与 combo_window / finisher_window 同款：缺省 null = 未配置 = 旧行为；写完归一（全默认 ⇒ 去对象）；
        // 窗口消毒/值域单源 = SkillCastQueueRules（本层只做「拒写脏值」，不另写钳制公式）。
        // ============================================================================================

        // ============================================================================================
        // v3.2 第 5 步：创作预校验额度判定（设计稿 §3.2 第一闸）。
        // 2026-12-08 清账：**只判定、零文案**。施放侧额度闸已于 2026-12-07 退役（SkillSystem 只算分不拒绝）。
        // 【2026-12-23 尘拍板 · 积分硬上限】拦截真源改为 **lint 红码 budget_over**（SkillDefV3Lint），
        // 工坊保存 / 投稿 / 分享码导入三处都过 lint 的 CanSave 门；本函数仍零调用、不参与拦截链
        // （保留仅为旧参数签名兼容；施放侧仍不拦 —— SkillSystem 只打审计日志）。
        // ============================================================================================

        public sealed class SkillForgeBudgetSoftHint
        {
            public bool Denied;
        }

        /// <summary>
        /// 额度判定（H4 积分口径）：**直接读积分引擎的剩余积分** —— <c>剩余积分 &lt; 0</c> ⇒ Denied=true；
        /// 无分（非自定义定义 / 空定义）⇒ 空结果。**不产出任何文案**，也不被任何 UI 调用
        /// （【2026-12-23 积分硬上限】拦截真源 = lint 红码 <see cref="SkillDefV3Lint.YBudgetOver"/>；本函数零调用保留）。
        /// <para>为何保留三个旧参数（baseBudget / rings / gateEnabled）：它们曾是
        /// <see cref="PlayerBudgetRules.Evaluate"/> 的成长额度输入，调用方与 xUnit 签名锁都还在；
        /// 积分制下额度已由引擎的「基础分 + 年份分 + 超限分」接管（R6/§15 二），这三个参数**不再参与判据**，
        /// 仅为向后兼容保留（PlayerBudgetRules 本体标弃用保留，不删）。</para>
        /// </summary>
        public static SkillForgeBudgetSoftHint ComputeBudgetSoftHint(SkillDefV3 def, float baseBudget,
            IEnumerable<AbsorbedRingRecord> rings, bool gateEnabled)
        {
            var result = new SkillForgeBudgetSoftHint();
            if (def == null) return result;
            float? score = SkillForgeBudget.Score(def);
            if (!score.HasValue) return result;
            result.Denied = score.Value < 0f;
            return result;
        }
    }
}
