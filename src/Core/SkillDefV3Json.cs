using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 规范化 JSON 序列化 + 逐定义 SHA256（纯核心层，零第三方 JSON 依赖）
    // 规范化口径：所有对象键 Ordinal 升序（spec §5.1）；数字 InvariantCulture；字符串全转义。
    // 哈希 = SHA256(规范化 JSON UTF-8 字节) 小写十六进制，因规范化输出与键序无关（任何键序输入
    // 经反序列化 → 再序列化即归一），阶段2 同步用同一哈希。
    // ============================================================================================

    public static class SkillDefV3Hash
    {
        public static string ComputeSha256(SkillDefV3 def)
        {
            string json = SkillDefV3Json.Serialize(def);
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                var sb = new StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++)
                {
                    sb.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }
    }

    public static class SkillDefV3Json
    {
        // ============================================================================================
        // 序列化
        // ============================================================================================

        public static string Serialize(SkillDefV3 def)
        {
            if (def == null) throw new ArgumentNullException("def");
            var pairs = new List<KeyValuePair<string, string>>(64);

            pairs.Add(new KeyValuePair<string, string>("skill_id", MiniJson.Str(def.SkillId)));
            pairs.Add(new KeyValuePair<string, string>("wuhun_id", MiniJson.Str(def.WuhunId)));
            // 共享引用武魂列表（spec §2.3①）：每个定义无条件写键（空 → []）⇒ 哈希口径与全键存在性同源。
            // 源位置无关：末尾 pairs.Sort(Ordinal) 归一，只有 TopLevelFieldNames 的顺序要紧。
            pairs.Add(new KeyValuePair<string, string>("shared_for", MiniJson.WriteStringArray(def.SharedFor)));
            pairs.Add(new KeyValuePair<string, string>("type", MiniJson.Str(SkillDefV3Wire.KindToWire(def.Kind))));
            pairs.Add(new KeyValuePair<string, string>("school", MiniJson.Str(def.School)));
            pairs.Add(new KeyValuePair<string, string>("name", MiniJson.Str(def.Name)));
            pairs.Add(new KeyValuePair<string, string>("display_desc", MiniJson.Str(def.DisplayDesc)));
            pairs.Add(new KeyValuePair<string, string>("desc_auto", Bool(def.DescAuto)));
            pairs.Add(new KeyValuePair<string, string>("icon", MiniJson.Str(def.Icon)));

            pairs.Add(new KeyValuePair<string, string>("acquire_mode", MiniJson.Str(SkillDefV3Wire.AcquireToWire(def.AcquireMode))));
            pairs.Add(new KeyValuePair<string, string>("min_ring", Int(def.MinRing)));
            pairs.Add(new KeyValuePair<string, string>("fixed_ring", Int(def.FixedRing)));
            // v3.2 第 4 步：min_year 存年份档线名（词表单源 MonsterScalingRules.RingTierNames，不存裸年份数）；
            // 键序由末尾 pairs.Sort(Ordinal) 归一，无需此处手工对齐 TopLevelFieldNames。
            pairs.Add(new KeyValuePair<string, string>("min_year", MiniJson.Str(SkillDefV3Wire.MinYearToWire(def.MinYear))));
            pairs.Add(new KeyValuePair<string, string>("weight", Float(def.Weight)));
            // 变体组（spec §1.3①）：无条件写键（空串 = 不分组）；源位置无关（末尾 Ordinal 排序归一）。
            pairs.Add(new KeyValuePair<string, string>("variant_group", MiniJson.Str(def.VariantGroup)));
            // P2-9：随机元素开关。无条件写键（false 也写）= 与 desc_auto / gcd 同款；键存在性进哈希口径，
            // 故旧定义补序列化后会多一键（指纹漂移已知，见 p2-wave-spec §0.3 后果 2）。
            pairs.Add(new KeyValuePair<string, string>("random_variant", Bool(def.RandomVariant)));

            // 积分片 b（I2 甲/C6）：加成项 + 设计年份
            //   **条件序列化**（先例 = payload.timing）：缺省目标态**不写键** ⇒ 内置 1082 条（kind=None/points=0/year=0）
            //   序列化字节与改动前**逐字节相等**、逐定义 SHA256 不变（零联机影响红线）。
            //   boost_total 是派生行（面板自动显示），**绝不入 wire**。
            if (def.BoostKind != SkillBoostKind.None)
            {
                pairs.Add(new KeyValuePair<string, string>("boost_kind", MiniJson.Str(SkillBoostRules.ToWire(def.BoostKind))));
            }
            if (def.BoostPoints != 0f)
            {
                pairs.Add(new KeyValuePair<string, string>("boost_points", Float(def.BoostPoints)));
            }
            if (def.OverAbsorbYear != 0)
            {
                pairs.Add(new KeyValuePair<string, string>("over_absorb_year", Int(def.OverAbsorbYear)));
            }

            pairs.Add(new KeyValuePair<string, string>("targeting", MiniJson.Str(SkillV2Enums.ToWire(def.Targeting))));
            pairs.Add(new KeyValuePair<string, string>("target_params", Dict(def.TargetParams)));
            pairs.Add(new KeyValuePair<string, string>("delivery", MiniJson.Str(SkillV2Enums.ToWire(def.Delivery))));
            pairs.Add(new KeyValuePair<string, string>("delivery_params", Dict(def.DeliveryParams)));
            pairs.Add(new KeyValuePair<string, string>("payloads", Payloads(def.Payloads)));
            pairs.Add(new KeyValuePair<string, string>("special_handler", MiniJson.Str(SkillV2Enums.ToWire(def.SpecialHandler))));

            pairs.Add(new KeyValuePair<string, string>("phase_hooks", PhaseHooks(def.PhaseHooks)));

            pairs.Add(new KeyValuePair<string, string>("cost_spirit", Float(def.CostSpirit)));
            pairs.Add(new KeyValuePair<string, string>("cost_stamina", Float(def.CostStamina)));
            pairs.Add(new KeyValuePair<string, string>("cost_hp", Float(def.CostHp)));
            pairs.Add(new KeyValuePair<string, string>("cost_item", CostItem(def.CostItem)));
            pairs.Add(new KeyValuePair<string, string>("cd", Float(def.Cd)));
            pairs.Add(new KeyValuePair<string, string>("cooldown_group", MiniJson.Str(def.CooldownGroup)));
            pairs.Add(new KeyValuePair<string, string>("charges", Int(def.Charges)));
            pairs.Add(new KeyValuePair<string, string>("gcd", Bool(def.GcdEnabled)));

            pairs.Add(new KeyValuePair<string, string>("channel", Channel(def.Channel)));

            pairs.Add(new KeyValuePair<string, string>("anim_spec", MiniJson.Str(def.AnimSpec)));
            pairs.Add(new KeyValuePair<string, string>("sound_key", MiniJson.Str(def.SoundKey)));
            pairs.Add(new KeyValuePair<string, string>("volume", Float(def.Volume)));
            pairs.Add(new KeyValuePair<string, string>("pitch", Float(def.Pitch)));
            pairs.Add(new KeyValuePair<string, string>("vfx_preset", MiniJson.Str(def.VfxPreset)));
            pairs.Add(new KeyValuePair<string, string>("vfx_color", MiniJson.Str(def.VfxColor)));
            pairs.Add(new KeyValuePair<string, string>("vfx_scale", Float(def.VfxScale)));

            pairs.Add(new KeyValuePair<string, string>("enabled", Bool(def.Enabled)));
            pairs.Add(new KeyValuePair<string, string>("author", MiniJson.Str(def.Author)));
            // D26：owner_id 条件序列化（空=老定义不写键）⇒ 内置 1082 条与老自定义定义序列化字节逐字节不变。
            if (!string.IsNullOrEmpty(def.OwnerId))
            {
                pairs.Add(new KeyValuePair<string, string>("owner_id", MiniJson.Str(def.OwnerId)));
            }
            pairs.Add(new KeyValuePair<string, string>("def_version", Int(def.DefVersion)));
            pairs.Add(new KeyValuePair<string, string>("clamp_profile", MiniJson.Str(def.ClampProfile)));

            pairs.Add(new KeyValuePair<string, string>("mode", MiniJson.Str(SkillV2Enums.ToWire(def.PassiveMode))));
            pairs.Add(new KeyValuePair<string, string>("trigger", MiniJson.Str(SkillV2Enums.ToWire(def.PassiveTrigger))));
            pairs.Add(new KeyValuePair<string, string>("chance", Float(def.PassiveChance)));
            pairs.Add(new KeyValuePair<string, string>("icd", Float(def.PassiveIcd)));
            // 被动效果容器（S1）：三键无条件写（空 → `{}` / `""`），与 target_params 同款 ⇒ 键存在性进哈希口径；
            // 值保真（`2` / `1.5` / `-4` 原样），键序由 Dict() 内部 Ordinal 排序保证与书写顺序无关。
            pairs.Add(new KeyValuePair<string, string>("passive_effects", Dict(def.PassiveEffects)));
            pairs.Add(new KeyValuePair<string, string>("passive_condition", Dict(def.PassiveCondition)));
            pairs.Add(new KeyValuePair<string, string>("scope_tag", MiniJson.Str(def.ScopeTag ?? "")));

            pairs.Add(new KeyValuePair<string, string>("slot", Int(def.Slot)));
            pairs.Add(new KeyValuePair<string, string>("template_ref", MiniJson.Str(def.TemplateRef)));
            pairs.Add(new KeyValuePair<string, string>("spirit_drain_per_sec", Float(def.SpiritDrainPerSec)));
            pairs.Add(new KeyValuePair<string, string>("dmg_scale", Float(def.DmgScale)));

            // ---- M8-04c 语义扩展字段 ----
            pairs.Add(new KeyValuePair<string, string>("empower", Empower(def.Empower)));
            pairs.Add(new KeyValuePair<string, string>("true_body_variant", TrueBodyVariant(def.TrueBodyVariant)));
            pairs.Add(new KeyValuePair<string, string>("weapon_filter", WeaponFilter(def.WeaponFilter)));
            // C32 控制递减 schema 预留（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）
            pairs.Add(new KeyValuePair<string, string>("control_dr", ControlDr(def.ControlDr)));
            // G21 削韧处决窗口（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）
            pairs.Add(new KeyValuePair<string, string>("finisher_window", FinisherWindow(def.FinisherWindow)));
            // G24 连招窗口（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）
            // G27 施法队列/预输入（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）
            // G45 开关技（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）
            pairs.Add(new KeyValuePair<string, string>("toggle", Toggle(def.Toggle)));
            // G26 资源互换/双资源付账（默认关；null ⇒ `{}` = 缺省，反序列化回 null 保持往返幂等）

            return MiniJson.WriteObject(pairs);
        }

        // ---- 值构建（返回已序列化的 JSON 片段） ----

        private static string Bool(bool v) { return v ? "true" : "false"; }

        private static string Int(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        private static string Float(float v) { return Fmt(v); }

        // params 类字典的唯一序列化入口：定义级 target_params/delivery_params、payload 内联 params、
        // condition params、segment params、true_body_variant 两档 params 全部走这里（已复核无旁路）。
        // 键序口径：StringComparer.Ordinal 升序，与 MiniJson.WriteObject 的全局规范口径同源且幂等。
        // 此处显式排序是刻意冗余的第二道锁：即便将来顶层输出改回分组序、WriteObject 的全局排序被撤掉，
        // params 键序仍与书写顺序无关，逐定义 SHA256 不会因语义等价而漂移（13 单联机指纹前置）。
        private static string Dict(Dictionary<string, string> d)
        {
            var pairs = new List<KeyValuePair<string, string>>(d == null ? 0 : d.Count);
            if (d != null)
            {
                foreach (var kv in d) pairs.Add(new KeyValuePair<string, string>(kv.Key, MiniJson.Str(kv.Value)));
            }
            pairs.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
            return MiniJson.WriteObject(pairs);
        }

        private static string Curve(SkillDefCurveV3 curve)
        {
            curve = curve ?? new SkillDefCurveV3();
            var pairs = new List<KeyValuePair<string, string>>(3);
            pairs.Add(new KeyValuePair<string, string>("kind", MiniJson.Str(SkillDefV3Wire.CurveToWire(curve.Kind))));
            pairs.Add(new KeyValuePair<string, string>("rate", Float(curve.Rate)));
            pairs.Add(new KeyValuePair<string, string>("cap", Float(curve.Cap)));
            return MiniJson.WriteObject(pairs);
        }

        private static string NestedSkill(SkillDefNestedSkillV3 n)
        {
            n = n ?? new SkillDefNestedSkillV3();
            var pairs = new List<KeyValuePair<string, string>>(4);
            pairs.Add(new KeyValuePair<string, string>("skill_id", MiniJson.Str(n.SkillId)));
            pairs.Add(new KeyValuePair<string, string>("max_depth", Int(n.MaxDepth)));
            pairs.Add(new KeyValuePair<string, string>("disallow_cycles", Bool(n.DisallowCycles)));
            pairs.Add(new KeyValuePair<string, string>("perf_budget", Float(n.PerfBudget)));
            return MiniJson.WriteObject(pairs);
        }

        private static string WeaponFilter(SkillDefWeaponFilterV3 w)
        {
            if (w == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(3);
            pairs.Add(new KeyValuePair<string, string>("filter", MiniJson.Str(SkillDefV3Wire.WeaponFilterToWire(w.Filter))));
            // 批 3 · P1-13：hands / skill_types 无条件写（写出器改动 ⇒ 48 条带 weapon_filter 的定义哈希变，属预期 §0.3）；
            // hands 走单源 ToWire（越界由外部直接改字段的脏枚举在此抛，与其它枚举同款）；skill_types 原样（缺省空串）。
            pairs.Add(new KeyValuePair<string, string>("hands", MiniJson.Str(SkillWeaponFilterRules.ToWire(w.Hands))));
            pairs.Add(new KeyValuePair<string, string>("skill_types", MiniJson.Str(w.SkillTypes ?? "")));
            return MiniJson.WriteObject(pairs);
        }

        private static string Empower(SkillDefEmpowerV3 e)
        {
            if (e == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(8);
            pairs.Add(new KeyValuePair<string, string>("window_type", MiniJson.Str(SkillDefV3Wire.WindowTypeToWire(e.WindowType))));
            pairs.Add(new KeyValuePair<string, string>("window_time", Float(e.WindowTime)));
            pairs.Add(new KeyValuePair<string, string>("window_count", Int(e.WindowCount)));
            // M4（P0-6）：载荷命中半径。恒写（0 = 未声明）保持规范化输出可逐字节复现；读取器按同名键回填。
            pairs.Add(new KeyValuePair<string, string>("hit_radius", Float(e.HitRadius)));
            // 弹射链：名数 + 半径。恒写（0 = 未声明 = 不弹射）保持规范化输出可逐字节复现；
            // 旧定义（无这两个键）读作 0/0 = 逐位旧行为。
            pairs.Add(new KeyValuePair<string, string>("bounce_count", Int(e.BounceCount)));
            pairs.Add(new KeyValuePair<string, string>("bounce_radius", Float(e.BounceRadius)));
            // B 波 B1：矿/石特攻倍率。恒写（1 = 未声明）保持规范化输出可逐字节复现；旧定义（无该键）读作 1 = 逐位旧行为。
            pairs.Add(new KeyValuePair<string, string>("terrain_mult", Float(e.TerrainMult)));
            // 瞄准型赋能：窗口期原版弹道追踪速率（度/秒）。恒写（0 = 未声明 = 不追踪）保持规范化输出可逐字节复现；
            // 旧定义（无该键）读作 0 = 逐位旧行为。
            pairs.Add(new KeyValuePair<string, string>("homing", Float(e.Homing)));
            pairs.Add(new KeyValuePair<string, string>("repeat", MiniJson.Str(SkillDefV3Wire.RepeatModeToWire(e.Repeat))));
            pairs.Add(new KeyValuePair<string, string>("attack_payload", e.AttackPayload == null ? "{}" : Payload(e.AttackPayload)));
            // S5b（2026-12-17）：触发时机「挥砍时」才写键；缺省 on_hit 省略 ⇒ 全部旧定义的规范化输出逐字节不变。
            if (SkillSwingTriggerRules.IsSwingTrigger(e))
            {
                pairs.Add(new KeyValuePair<string, string>(SkillSwingTriggerRules.TriggerPointKey,
                    MiniJson.Str(SkillSwingTriggerRules.TriggerPointOnSwingEnd)));
            }
            return MiniJson.WriteObject(pairs);
        }



        private static string Conditions(List<SkillDefConditionV3> list)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            if (list != null)
            {
                bool first = true;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(Condition(list[i]));
                }
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string Condition(SkillDefConditionV3 c)
        {
            c = c ?? new SkillDefConditionV3();
            var pairs = new List<KeyValuePair<string, string>>(3);
            pairs.Add(new KeyValuePair<string, string>("kind", MiniJson.Str(SkillDefV3Wire.ConditionKindToWire(c.Kind))));
            pairs.Add(new KeyValuePair<string, string>("negate", Bool(c.Negate)));
            pairs.Add(new KeyValuePair<string, string>("params", Dict(c.Params)));
            return MiniJson.WriteObject(pairs);
        }




        /// <summary>C32 控制递减（null ⇒ `{}`；ordered by MiniJson.WriteObject 全局 Ordinal 升序）。</summary>
        private static string ControlDr(SkillDefControlDrV3 c)
        {
            if (c == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(4);
            pairs.Add(new KeyValuePair<string, string>("enabled", Bool(c.Enabled)));
            pairs.Add(new KeyValuePair<string, string>("ratio", Float(c.Ratio)));
            pairs.Add(new KeyValuePair<string, string>("window", Float(c.Window)));
            pairs.Add(new KeyValuePair<string, string>("immune_at", Int(c.ImmuneAt)));
            return MiniJson.WriteObject(pairs);
        }

        /// <summary>G21 削韧处决窗口（null ⇒ `{}`；子键序由 MiniJson.WriteObject 全局 Ordinal 升序归一）。</summary>
        private static string FinisherWindow(SkillDefFinisherWindowV3 f)
        {
            if (f == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(5);
            pairs.Add(new KeyValuePair<string, string>("enabled", Bool(f.Enabled)));
            // 枚举越界（外部直接改字段）由 FinisherTriggerToWire 抛，与其它枚举同款（不静默降级）
            pairs.Add(new KeyValuePair<string, string>("trigger", MiniJson.Str(SkillDefV3Wire.FinisherTriggerToWire(f.Trigger))));
            pairs.Add(new KeyValuePair<string, string>("hp_threshold", Float(f.HpThreshold)));
            pairs.Add(new KeyValuePair<string, string>("multiplier", Float(f.Multiplier)));
            pairs.Add(new KeyValuePair<string, string>("cost", Float(f.Cost)));
            pairs.Add(new KeyValuePair<string, string>("execute", Bool(f.Execute)));
            return MiniJson.WriteObject(pairs);
        }



        /// <summary>
        /// G45 开关技（null ⇒ `{}`；子键序由 MiniJson.WriteObject 全局 Ordinal 升序归一：
        /// drain_per_sec &lt; drain_resource &lt; enabled &lt; max_duration &lt; min_on &lt; off_cd_ratio &lt; off_payloads）。
        /// drain_resource 走 <see cref="SkillResourceVocabulary.ToWire"/>（**单源**；越界由外部直接改字段的
        /// 脏枚举在此抛，与其它枚举同款，不静默降级）。
        /// </summary>
        private static string Toggle(SkillDefToggleV3 t)
        {
            if (t == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(7);
            pairs.Add(new KeyValuePair<string, string>("enabled", Bool(t.Enabled)));
            pairs.Add(new KeyValuePair<string, string>("drain_per_sec", Float(t.DrainPerSec)));
            pairs.Add(new KeyValuePair<string, string>("drain_resource", MiniJson.Str(SkillResourceVocabulary.ToWire(t.DrainResource))));
            pairs.Add(new KeyValuePair<string, string>("max_duration", Float(t.MaxDuration)));
            pairs.Add(new KeyValuePair<string, string>("min_on", Float(t.MinOnSeconds)));
            pairs.Add(new KeyValuePair<string, string>("off_cd_ratio", Float(t.OffCdRatio)));
            pairs.Add(new KeyValuePair<string, string>("off_payloads", Payloads(t.OffPayloads)));
            return MiniJson.WriteObject(pairs);
        }


        private static string TrueBodyVariant(SkillDefTrueBodyVariantV3 t)
        {
            if (t == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(5);
            pairs.Add(new KeyValuePair<string, string>("enabled", Bool(t.Enabled)));
            pairs.Add(new KeyValuePair<string, string>("payloads", Payloads(t.Payloads)));
            pairs.Add(new KeyValuePair<string, string>("delivery_params", Dict(t.DeliveryParams)));
            pairs.Add(new KeyValuePair<string, string>("target_params", Dict(t.TargetParams)));
            pairs.Add(new KeyValuePair<string, string>("vfx_preset", MiniJson.Str(t.VfxPreset)));
            return MiniJson.WriteObject(pairs);
        }





        private static string Payload(SkillDefPayloadV3 p)
        {
            // 片 4a-2：timing 只在**显式写过**时落键（null = 缺键态，不能当 on_cast 写出——
            // 否则「缺键=每跳全量」的旧行为在保存/重读往返后静默变「施放一次」）。
            int extra = p.Timing == null ? 0 : 1;
            var pairs = new List<KeyValuePair<string, string>>(5 + extra);
            pairs.Add(new KeyValuePair<string, string>("kind", MiniJson.Str(SkillV2Enums.ToWire(p.Kind))));
            pairs.Add(new KeyValuePair<string, string>("params", Dict(p.Params)));
            pairs.Add(new KeyValuePair<string, string>("scale_by_channel", Curve(p.ScaleByChannel)));
            pairs.Add(new KeyValuePair<string, string>("nested", p.Nested == null ? "{}" : NestedSkill(p.Nested)));
            pairs.Add(new KeyValuePair<string, string>("condition", p.Condition == null ? "{}" : Condition(p.Condition)));
            if (extra > 0) pairs.Add(new KeyValuePair<string, string>("timing", MiniJson.Str(p.Timing)));
            return MiniJson.WriteObject(pairs);
        }

        private static string Payloads(List<SkillDefPayloadV3> list)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            if (list != null)
            {
                bool first = true;
                for (int i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    if (p == null) continue; // 空元素跳过（防 NRE，与 CostItem/Channel 判 null 一致）
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(Payload(p));
                }
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string PhaseHooks(List<SkillDefPhaseHookV3> list)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            if (list != null)
            {
                bool first = true;
                for (int i = 0; i < list.Count; i++)
                {
                    var h = list[i];
                    if (h == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    var pairs = new List<KeyValuePair<string, string>>(3);
                    pairs.Add(new KeyValuePair<string, string>("phase", MiniJson.Str(h.Phase)));
                    pairs.Add(new KeyValuePair<string, string>("delay", Float(h.Delay)));
                    pairs.Add(new KeyValuePair<string, string>("tick_interval", Float(h.TickInterval)));
                    sb.Append(MiniJson.WriteObject(pairs));
                }
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string CostItem(SkillDefCostItemV3 item)
        {
            var pairs = new List<KeyValuePair<string, string>>(2);
            pairs.Add(new KeyValuePair<string, string>("prefab", MiniJson.Str(item == null ? "" : item.Prefab)));
            pairs.Add(new KeyValuePair<string, string>("count", Int(item == null ? 0 : item.Count)));
            return MiniJson.WriteObject(pairs);
        }

        private static string Channel(SkillDefChannelV3 c)
        {
            c = c ?? new SkillDefChannelV3();
            var pairs = new List<KeyValuePair<string, string>>(8);
            pairs.Add(new KeyValuePair<string, string>("duration", Float(c.Duration)));
            pairs.Add(new KeyValuePair<string, string>("min", Float(c.Min)));
            pairs.Add(new KeyValuePair<string, string>("move_policy", MiniJson.Str(c.MovePolicy)));
            pairs.Add(new KeyValuePair<string, string>("move_slow_mult", Float(c.MoveSlowMult)));
            pairs.Add(new KeyValuePair<string, string>("turn_policy", MiniJson.Str(c.TurnPolicy)));
            pairs.Add(new KeyValuePair<string, string>("release_mode", MiniJson.Str(c.ReleaseMode)));
            pairs.Add(new KeyValuePair<string, string>("release_on_interrupt", Bool(c.ReleaseOnInterrupt)));
            pairs.Add(new KeyValuePair<string, string>("drain", Curve(c.Drain)));
            return MiniJson.WriteObject(pairs);
        }


        /// <summary>float 往返格式化（仓库惯例 R 保真），拒绝 NaN/Inf 串出（与反序列化拒绝口径对称）。</summary>
        private static string Fmt(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
                throw new ArgumentException("SkillDefV3 定义含 NaN/Infinity 浮点值，拒绝序列化");
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // 反序列化
        // ============================================================================================

        public static bool TryDeserialize(string json, out SkillDefV3 def, out string error)
        {
            def = null;
            error = null;
            if (json == null)
            {
                error = "JSON 输入为空";
                return false;
            }

            var r = new MiniJsonReader(json);
            def = new SkillDefV3();

            r.SkipWs();
            if (!r.Expect('{'))
            {
                error = r.Error;
                return false;
            }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}'))
                {
                    r.Advance();
                    break;
                }
                if (!first)
                {
                    if (!r.Expect(','))
                    {
                        error = r.Error;
                        return false;
                    }
                }
                first = false;

                string key;
                if (!r.ReadString(out key))
                {
                    error = r.Error;
                    return false;
                }
                if (!r.Expect(':'))
                {
                    error = r.Error;
                    return false;
                }
                if (!ReadField(def, key, r, out error))
                {
                    return false;
                }
            }

            r.SkipWs();
            if (r.Pos < r.Length)
            {
                error = "JSON 结尾有多余内容";
                return false;
            }
            return true;
        }

        private static bool ReadField(SkillDefV3 def, string key, MiniJsonReader r, out string error)
        {
            error = null;
            switch (key)
            {
                // ---- 身份 ----
                case "skill_id": return ReadStringField(def, s => def.SkillId = s, r, out error);
                case "wuhun_id": return ReadStringField(def, s => def.WuhunId = s, r, out error);
                // 共享引用（spec §2.3①）：复用既有 ReadStringArrayInto（先例 = 模板 tags），不另写数组 reader。
                case "shared_for":
                    {
                        if (def.SharedFor == null) def.SharedFor = new List<string>();
                        return r.ReadStringArrayInto(def.SharedFor, out error);
                    }
                case "type":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillDefKind kind;
                        if (!SkillDefV3Wire.TryParseKind(v, out kind)) { error = "type 取值非法 '" + v + "'"; return false; }
                        def.Kind = kind; return true;
                    }
                case "school": return ReadStringField(def, s => def.School = s, r, out error);
                case "name": return ReadStringField(def, s => def.Name = s, r, out error);
                case "display_desc": return ReadStringField(def, s => def.DisplayDesc = s, r, out error);
                case "desc_auto": return ReadBoolField(def, b => def.DescAuto = b, r, out error);
                case "icon": return ReadStringField(def, s => def.Icon = s, r, out error);

                // ---- 获取 ----
                case "acquire_mode":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillDefAcquireMode mode;
                        if (!SkillDefV3Wire.TryParseAcquire(v, out mode)) { error = "acquire_mode 取值非法 '" + v + "'"; return false; }
                        def.AcquireMode = mode; return true;
                    }
                case "min_ring": return ReadIntField(def, i => def.MinRing = i, r, out error);
                case "fixed_ring": return ReadIntField(def, i => def.FixedRing = i, r, out error);
                case "min_year":
                    {
                        // v3.2 第 4 步：线名词表外 = 解析失败（红），不静默降级；旧定义无此键 → 缺省 0（十年=不限）
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        int tier;
                        if (!SkillDefV3Wire.TryParseMinYear(v, out tier)) { error = "min_year 取值非法 '" + v + "'"; return false; }
                        def.MinYear = tier; return true;
                    }
                case "weight": return ReadFloatField(def, f => def.Weight = f, r, out error);
                // 变体组（spec §1.3①）：缺键 ⇒ 缺省 ""（不分组），逐位等价旧行为。
                case "variant_group": return ReadStringField(def, s => def.VariantGroup = s, r, out error);
                // P2-9：随机元素。缺键 ⇒ false（不重掷）= 505/515 基线逐位旧行为。
                case "random_variant": return ReadBoolField(def, b => def.RandomVariant = b, r, out error);
                // 积分片 b：加成项 + 设计年份（缺键 ⇒ 缺省；词表外 = 解析失败红，不静默降级）
                case "boost_kind":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillBoostKind kind;
                        if (!SkillBoostRules.TryParse(v, out kind)) { error = "boost_kind 取值非法 '" + v + "'"; return false; }
                        def.BoostKind = kind; return true;
                    }
                case "boost_points": return ReadFloatField(def, f => def.BoostPoints = f, r, out error);
                case "over_absorb_year": return ReadIntField(def, i => def.OverAbsorbYear = i, r, out error);

                // ---- 组合 ----
                case "targeting": return ReadEnumField<SkillTargeting>(def, SkillV2Enums.TryParseTargeting, t => def.Targeting = t, r, out error);
                case "target_params": return ReadDictField(def, d => def.TargetParams = d, r, out error);
                case "delivery": return ReadEnumField<SkillDelivery>(def, SkillV2Enums.TryParseDelivery, d => def.Delivery = d, r, out error);
                case "delivery_params": return ReadDictField(def, d => def.DeliveryParams = d, r, out error);
                case "payloads": return ReadPayloads(def, r, out error);
                case "special_handler": return ReadEnumField<SkillSpecialHandler>(def, SkillV2Enums.TryParseSpecialHandler, h => def.SpecialHandler = h, r, out error);

                // ---- 时序 ----
                case "phase_hooks": return ReadPhaseHooks(def, r, out error);

                // ---- 消耗冷却 ----
                case "cost_spirit": return ReadFloatField(def, f => def.CostSpirit = f, r, out error);
                case "cost_stamina": return ReadFloatField(def, f => def.CostStamina = f, r, out error);
                case "cost_hp": return ReadFloatField(def, f => def.CostHp = f, r, out error);
                case "cost_item": return ReadCostItem(def, r, out error);
                case "cd": return ReadFloatField(def, f => def.Cd = f, r, out error);
                case "cooldown_group": return ReadStringField(def, s => def.CooldownGroup = s, r, out error);
                case "charges": return ReadIntField(def, i => def.Charges = i, r, out error);
                case "gcd": return ReadBoolField(def, b => def.GcdEnabled = b, r, out error);

                // ---- 引导 ----
                case "channel": return ReadChannel(def, r, out error);

                // ---- 演出 ----
                case "anim_spec": return ReadStringField(def, s => def.AnimSpec = s, r, out error);
                case "sound_key": return ReadStringField(def, s => def.SoundKey = s, r, out error);
                case "volume": return ReadFloatField(def, f => def.Volume = f, r, out error);
                case "pitch": return ReadFloatField(def, f => def.Pitch = f, r, out error);
                case "vfx_preset": return ReadStringField(def, s => def.VfxPreset = s, r, out error);
                case "vfx_color": return ReadStringField(def, s => def.VfxColor = s, r, out error);
                case "vfx_scale": return ReadFloatField(def, f => def.VfxScale = f, r, out error);

                // ---- 治理 ----
                case "enabled": return ReadBoolField(def, b => def.Enabled = b, r, out error);
                case "author": return ReadStringField(def, s => def.Author = s, r, out error);
                case "owner_id": return ReadStringField(def, s => def.OwnerId = s ?? "", r, out error);
                case "def_version": return ReadIntField(def, i => def.DefVersion = i, r, out error);
                case "clamp_profile": return ReadStringField(def, s => def.ClampProfile = s, r, out error);

                // ---- 被动扩展 ----
                case "mode": return ReadEnumField<PassiveMode>(def, SkillV2Enums.TryParsePassiveMode, m => def.PassiveMode = m, r, out error);
                case "trigger": return ReadEnumField<PassiveTrigger>(def, SkillV2Enums.TryParsePassiveTrigger, t => def.PassiveTrigger = t, r, out error);
                case "chance": return ReadFloatField(def, f => def.PassiveChance = f, r, out error);
                case "icd": return ReadFloatField(def, f => def.PassiveIcd = f, r, out error);
                // 被动效果容器（S1）：两个字典走 ReadDictField（target_params 同款），标签走 ReadStringField。
                // `{}` ⇒ 空字典（非 null），因此空值往返幂等（Serialize → TryDeserialize → Serialize 逐字节相等）。
                case "passive_effects": return ReadDictField(def, d => def.PassiveEffects = d, r, out error);
                case "passive_condition": return ReadDictField(def, d => def.PassiveCondition = d, r, out error);
                case "scope_tag": return ReadStringField(def, s => def.ScopeTag = s ?? "", r, out error);

                // ---- V2 兼容 ----
                case "slot": return ReadIntField(def, i => def.Slot = i, r, out error);
                case "template_ref": return ReadStringField(def, s => def.TemplateRef = s, r, out error);
                case "spirit_drain_per_sec": return ReadFloatField(def, f => def.SpiritDrainPerSec = f, r, out error);
                case "dmg_scale": return ReadFloatField(def, f => def.DmgScale = f, r, out error);

                // ---- M8-04c 语义扩展字段 ----
                case "empower": return ReadEmpower(def, r, out error);
                case "true_body_variant": return ReadTrueBodyVariant(def, r, out error);
                case "weapon_filter": return ReadWeaponFilter(def, r, out error);
                case "control_dr": return ReadControlDr(def, r, out error);
                case "finisher_window": return ReadFinisherWindow(def, r, out error);
                case "toggle": return ReadToggle(def, r, out error);

                // 未知键：跳过（前向兼容，新键 lint 警告归 b 片，不在此拦截）
                default:
                    return r.SkipValue();
            }
        }

        // ---- 字段读取辅助 ----

        private static bool ReadStringField(SkillDefV3 def, Action<string> set, MiniJsonReader r, out string error)
        {
            string v;
            if (!r.ReadString(out v)) { error = r.Error; return false; }
            set(v);
            error = null;
            return true;
        }

        private static bool ReadBoolField(SkillDefV3 def, Action<bool> set, MiniJsonReader r, out string error)
        {
            bool v;
            if (!r.ReadBool(out v)) { error = r.Error; return false; }
            set(v);
            error = null;
            return true;
        }

        private static bool ReadIntField(SkillDefV3 def, Action<int> set, MiniJsonReader r, out string error)
        {
            int v;
            if (!r.ReadInt(out v)) { error = r.Error; return false; }
            set(v);
            error = null;
            return true;
        }

        private static bool ReadFloatField(SkillDefV3 def, Action<float> set, MiniJsonReader r, out string error)
        {
            float v;
            if (!r.ReadFloat(out v)) { error = r.Error; return false; }
            set(v);
            error = null;
            return true;
        }

        private delegate bool TryParseEnumDelegate<T>(string raw, out T value);

        private static bool ReadEnumField<T>(SkillDefV3 def, TryParseEnumDelegate<T> parse, Action<T> set, MiniJsonReader r, out string error)
            where T : struct
        {
            string v;
            if (!r.ReadString(out v)) { error = r.Error; return false; }
            T parsed;
            if (!parse(v, out parsed)) { error = "枚举取值非法 '" + v + "'"; return false; }
            set(parsed);
            error = null;
            return true;
        }

        private static bool ReadDictField(SkillDefV3 def, Action<Dictionary<string, string>> set, MiniJsonReader r, out string error)
        {
            Dictionary<string, string> d;
            if (!r.ReadDictString(out d)) { error = r.Error; return false; }
            set(d);
            error = null;
            return true;
        }

        /// <summary>若当前位置是空对象 `{}`，消费之并返回 true。统一约定：所有对象字段 `{}` = 未设置（读为 null）。</summary>
        private static bool TryReadEmptyObject(MiniJsonReader r)
        {
            r.SkipWs();
            if (!r.IsEmptyObject()) return false;
            r.Expect('{');
            r.SkipWs();
            if (r.Peek('}')) r.Advance();
            return true;
        }

        private static bool ReadCurve(Action<SkillDefCurveV3> set, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            var curve = new SkillDefCurveV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "kind")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    SkillDefCurveKind kind;
                    if (!SkillDefV3Wire.TryParseCurve(v, out kind)) { error = "curve kind 非法 '" + v + "'"; return false; }
                    curve.Kind = kind;
                }
                else if (k == "rate")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    curve.Rate = v;
                }
                else if (k == "cap")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    curve.Cap = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            set(curve);
            return true;
        }

        private static bool ReadPayloads(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            List<SkillDefPayloadV3> list;
            if (!ReadPayloadList(r, out list, out error)) return false;
            def.Payloads = list;
            return true;
        }

        /// <summary>解析单个 payload 对象（供 payloads[] / nested 攻击载荷 / 空放 fallback / 真身态覆盖共用）。</summary>
        private static bool ReadOnePayload(MiniJsonReader r, out SkillDefPayloadV3 p, out string error)
        {
            p = new SkillDefPayloadV3();
            // 局部引用避免 lambda 捕获 out 参数（CS1628）
            SkillDefPayloadV3 payload = p;
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r))
            {
                // 空对象 `{}` = 未设置（序列化器对 null 也输出 `{}`）；返回 null 保持往返一致
                p = null;
                return true;
            }
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool itemFirst = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!itemFirst) { if (!r.Expect(',')) { error = r.Error; return false; } }
                itemFirst = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "kind")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    SkillPayloadKind kind;
                    if (!SkillV2Enums.TryParsePayloadKind(v, out kind)) { error = "payload kind 非法 '" + v + "'"; return false; }
                    p.Kind = kind;
                }
                else if (k == "params")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    p.Params = d;
                }
                else if (k == "scale_by_channel")
                {
                    if (!ReadCurve(c => payload.ScaleByChannel = c, r, out error)) return false;
                }
                else if (k == "nested")
                {
                    SkillDefNestedSkillV3 nested;
                    if (!ReadNestedSkill(r, out nested, out error)) return false;
                    p.Nested = nested;
                }
                else if (k == "condition")
                {
                    SkillDefConditionV3 condition;
                    if (!ReadCondition(r, out condition, out error)) return false;
                    p.Condition = condition;
                }
                else if (k == "timing")
                {
                    // 片 4a-2（B-new-1）：缺键 = null（每跳全量旧行为）；显式字符串原样保存。
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    p.Timing = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            return true;
        }

        private static bool ReadPayloadList(MiniJsonReader r, out List<SkillDefPayloadV3> list, out string error)
        {
            list = new List<SkillDefPayloadV3>();
            error = null;
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error; return false; }
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); break; }
                if (list.Count > 0) { if (!r.Expect(',')) { error = r.Error; return false; } }
                SkillDefPayloadV3 p;
                if (!ReadOnePayload(r, out p, out error)) return false;
                if (p != null) list.Add(p);
            }
            return true;
        }

        private static bool ReadPhaseHooks(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error; return false; }
            var list = new List<SkillDefPhaseHookV3>();
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); break; }
                if (list.Count > 0) { if (!r.Expect(',')) { error = r.Error; return false; } }
                if (!r.Expect('{')) { error = r.Error; return false; }
                var h = new SkillDefPhaseHookV3();
                bool itemFirst = true;
                while (true)
                {
                    r.SkipWs();
                    if (r.Peek('}')) { r.Advance(); break; }
                    if (!itemFirst) { if (!r.Expect(',')) { error = r.Error; return false; } }
                    itemFirst = false;
                    string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                    if (!r.Expect(':')) { error = r.Error; return false; }
                    if (k == "phase")
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        h.Phase = v;
                    }
                    else if (k == "delay")
                    {
                        float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                        h.Delay = v;
                    }
                    else if (k == "tick_interval")
                    {
                        float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                        h.TickInterval = v;
                    }
                    else if (!r.SkipValue()) { error = r.Error; return false; }
                }
                list.Add(h);
            }
            def.PhaseHooks = list;
            return true;
        }

        private static bool ReadCostItem(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            var item = new SkillDefCostItemV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "prefab")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    item.Prefab = v;
                }
                else if (k == "count")
                {
                    int v; if (!r.ReadInt(out v)) { error = r.Error; return false; }
                    item.Count = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            def.CostItem = item;
            return true;
        }

        private static bool ReadChannel(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            var c = new SkillDefChannelV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                switch (k)
                {
                    case "duration": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } c.Duration = v; break; }
                    case "min": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } c.Min = v; break; }
                    case "move_policy": { string v; if (!r.ReadString(out v)) { error = r.Error; return false; } c.MovePolicy = v; break; }
                    case "move_slow_mult": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } c.MoveSlowMult = v; break; }
                    case "turn_policy": { string v; if (!r.ReadString(out v)) { error = r.Error; return false; } c.TurnPolicy = v; break; }
                    case "release_mode": { string v; if (!r.ReadString(out v)) { error = r.Error; return false; } c.ReleaseMode = v; break; }
                    case "release_on_interrupt": { bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; } c.ReleaseOnInterrupt = v; break; }
                    case "drain": { if (!ReadCurve(c2 => c.Drain = c2, r, out error)) return false; break; }
                    default: if (!r.SkipValue()) { error = r.Error; return false; } break;
                }
            }
            def.Channel = c;
            return true;
        }


        // ============================================================================================
        // M8-04c 语义扩展字段反序列化
        // ============================================================================================

        private static bool ReadNestedSkill(MiniJsonReader r, out SkillDefNestedSkillV3 n, out string error)
        {
            n = new SkillDefNestedSkillV3();
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r))
            {
                n = null;
                return true;
            }
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "skill_id")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    n.SkillId = v;
                }
                else if (k == "max_depth")
                {
                    int v; if (!r.ReadInt(out v)) { error = r.Error; return false; }
                    n.MaxDepth = v;
                }
                else if (k == "disallow_cycles")
                {
                    bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; }
                    n.DisallowCycles = v;
                }
                else if (k == "perf_budget")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    n.PerfBudget = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            return true;
        }

        private static bool ReadWeaponFilter(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.WeaponFilter = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var w = new SkillDefWeaponFilterV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "filter")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!TryEnumFrom(v, SkillDefV3Wire.WeaponFilterNames, SkillDefV3Wire.WeaponFilterToWire, out w.Filter)) { error = "weapon_filter.filter 非法 '" + v + "'"; return false; }
                }
                else if (k == "hands")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!SkillWeaponFilterRules.TryParseHands(v, out w.Hands)) { error = "weapon_filter.hands 非法 '" + v + "'（合法值：" + string.Join(", ", SkillWeaponFilterRules.HandsWireNames) + "）"; return false; }
                }
                else if (k == "skill_types")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    int mask; string parseError;
                    if (!SkillWeaponFilterRules.TryParseSkillTypes(v, out mask, out parseError)) { error = "weapon_filter.skill_types " + parseError; return false; }
                    w.SkillTypes = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            def.WeaponFilter = w;
            return true;
        }

        private static bool ReadEmpower(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.Empower = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var e = new SkillDefEmpowerV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "window_type")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!TryEnumFrom(v, SkillDefV3Wire.WindowTypeNames, SkillDefV3Wire.WindowTypeToWire, out e.WindowType)) { error = "empower.window_type 非法 '" + v + "'"; return false; }
                }
                else if (k == "window_time")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    e.WindowTime = v;
                }
                else if (k == "window_count")
                {
                    int v; if (!r.ReadInt(out v)) { error = r.Error; return false; }
                    e.WindowCount = v;
                }
                else if (k == "hit_radius")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    e.HitRadius = v;
                }
                else if (k == "bounce_count")
                {
                    int v; if (!r.ReadInt(out v)) { error = r.Error; return false; }
                    e.BounceCount = v;
                }
                else if (k == "bounce_radius")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    e.BounceRadius = v;
                }
                else if (k == "terrain_mult")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    e.TerrainMult = v;
                }
                else if (k == "homing")
                {
                    float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; }
                    e.Homing = v;
                }
                else if (k == "repeat")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!TryEnumFrom(v, SkillDefV3Wire.RepeatModeNames, SkillDefV3Wire.RepeatModeToWire, out e.Repeat)) { error = "empower.repeat 非法 '" + v + "'"; return false; }
                }
                else if (k == SkillSwingTriggerRules.TriggerPointKey)
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!SkillSwingTriggerRules.IsKnownTriggerPoint(v)) { error = "empower.trigger_point 非法 '" + v + "'（合法值：on_hit / on_swing_end）"; return false; }
                    e.TriggerPoint = string.Equals(v, SkillSwingTriggerRules.TriggerPointOnSwingEnd, StringComparison.Ordinal)
                        ? SkillSwingTriggerRules.TriggerPointOnSwingEnd : "";
                }
                else if (k == "attack_payload")
                {
                    SkillDefPayloadV3 p;
                    if (!ReadOnePayload(r, out p, out error)) return false;
                    e.AttackPayload = p;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            def.Empower = e;
            return true;
        }



        private static bool ReadConditions(MiniJsonReader r, out List<SkillDefConditionV3> list, out string error)
        {
            list = new List<SkillDefConditionV3>();
            error = null;
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error; return false; }
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); break; }
                if (list.Count > 0) { if (!r.Expect(',')) { error = r.Error; return false; } }
                SkillDefConditionV3 c;
                if (!ReadCondition(r, out c, out error)) return false;
                if (c != null) list.Add(c);
            }
            return true;
        }

        private static bool ReadCondition(MiniJsonReader r, out SkillDefConditionV3 c, out string error)
        {
            c = new SkillDefConditionV3();
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r))
            {
                c = null;
                return true;
            }
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "kind")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    if (!TryEnumFrom(v, SkillDefV3Wire.ConditionKindNames, SkillDefV3Wire.ConditionKindToWire, out c.Kind)) { error = "condition kind 非法 '" + v + "'"; return false; }
                }
                else if (k == "negate")
                {
                    bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; }
                    c.Negate = v;
                }
                else if (k == "params")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    c.Params = d;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            return true;
        }




        private static bool ReadTrueBodyVariant(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.TrueBodyVariant = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var t = new SkillDefTrueBodyVariantV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (k == "enabled")
                {
                    bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; }
                    t.Enabled = v;
                }
                else if (k == "payloads")
                {
                    List<SkillDefPayloadV3> list;
                    if (!ReadPayloadList(r, out list, out error)) return false;
                    t.Payloads = list;
                }
                else if (k == "delivery_params")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    t.DeliveryParams = d;
                }
                else if (k == "target_params")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    t.TargetParams = d;
                }
                else if (k == "vfx_preset")
                {
                    string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                    t.VfxPreset = v;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            def.TrueBodyVariant = t;
            return true;
        }




        /// <summary>C32 控制递减反序列化：空对象 `{}` = 未设置（回 null，与序列化对称，保证往返幂等）。</summary>
        private static bool ReadControlDr(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.ControlDr = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var c = new SkillDefControlDrV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                switch (k)
                {
                    case "enabled": { bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; } c.Enabled = v; break; }
                    case "ratio": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } c.Ratio = v; break; }
                    case "window": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } c.Window = v; break; }
                    case "immune_at": { int v; if (!r.ReadInt(out v)) { error = r.Error; return false; } c.ImmuneAt = v; break; }
                    default: if (!r.SkipValue()) { error = r.Error; return false; } break;
                }
            }
            def.ControlDr = c;
            return true;
        }

        /// <summary>
        /// G21 削韧处决窗口对象读取。容错口径与全部嵌套对象同款（**禁静默全 0/NaN**）：
        /// ① <c>{}</c> / 键缺失 ⇒ <c>def.FinisherWindow = null</c>（未配置 = 旧行为，往返幂等）；
        /// ② 类型不符（bool 位置写字符串 / 数字位置写数组）⇒ <c>r.Error</c> 上报，整条定义拒绝；
        /// ③ trigger 词表外 ⇒ 错误串带原值与字段名（<c>finisher_window.trigger 非法 'v'</c>），
        ///    与 empower.window_type / environment.* 等枚举字段同款：**不**把错字静默降级成缺省档；
        /// ④ 数值越出设计值域（如 multiplier 5.0 / hp_threshold 2.0）**不**在此拦：仍原样读取，
        ///    运行时由 SkillFinisherRules 钳端点、越界黄字归 C3-4 lint（设计 §4.1）。
        /// </summary>
        private static bool ReadFinisherWindow(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.FinisherWindow = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var f = new SkillDefFinisherWindowV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                switch (k)
                {
                    case "enabled": { bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; } f.Enabled = v; break; }
                    case "trigger":
                        {
                            string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                            SkillFinisherTrigger t;
                            // 词表匹配转调 Core 单源（SkillDefV3Wire → SkillFinisherRules，禁用 TryEnumFrom 另写一份比较）
                            if (!SkillDefV3Wire.TryParseFinisherTrigger(v, out t)) { error = "finisher_window.trigger 非法 '" + v + "'"; return false; }
                            f.Trigger = t;
                            break;
                        }
                    case "hp_threshold": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } f.HpThreshold = v; break; }
                    case "multiplier": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } f.Multiplier = v; break; }
                    case "cost": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } f.Cost = v; break; }
                    case "execute": { bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; } f.Execute = v; break; }
                    default: if (!r.SkipValue()) { error = r.Error; return false; } break;
                }
            }
            def.FinisherWindow = f;
            return true;
        }



        /// <summary>
        /// G45 开关技对象读取。容错口径与 combo_window / finisher_window 同款（**禁静默全 0/NaN**）：
        /// ① <c>{}</c> / 键缺失 ⇒ <c>def.Toggle = null</c>（未配置 = 旧行为，往返幂等）；
        /// ② 整个对象位写非对象 / 子键类型不符 ⇒ <c>r.Error</c> 上报，整条定义拒收；
        /// ③ drain_resource 词表外 ⇒ 错误串带原值与字段名（<c>toggle.drain_resource 非法 'v'</c>），
        ///    **闭集精确匹配**（<see cref="SkillResourceVocabulary.Names"/> + ToWire；空串也拒收，
        ///    禁被宽松解析洗成缺省 hp）；
        /// ④ off_payloads 走 <see cref="ReadPayloadList"/>（与 payloads[] / attack_payload / fallback 同一解析器）；
        /// ⑤ 数值越出设计值域（drain_per_sec&lt;0 / off_cd_ratio∉[0,1]）**不**在此拦：原样读取，
        ///    运行时由 C1 <c>SkillToggleRules</c> 钳端点，越界标色归后续 lint 片（同 combo window 口径）。
        /// </summary>
        private static bool ReadToggle(SkillDefV3 def, MiniJsonReader r, out string error)
        {
            error = null;
            r.SkipWs();
            if (TryReadEmptyObject(r)) { def.Toggle = null; return true; }
            if (!r.Expect('{')) { error = r.Error; return false; }
            var t = new SkillDefToggleV3();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first) { if (!r.Expect(',')) { error = r.Error; return false; } }
                first = false;
                string k; if (!r.ReadString(out k)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                switch (k)
                {
                    case "enabled": { bool v; if (!r.ReadBool(out v)) { error = r.Error; return false; } t.Enabled = v; break; }
                    case "drain_per_sec": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } t.DrainPerSec = v; break; }
                    case "drain_resource":
                        {
                            string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                            SkillResourceKind kind;
                            // 闭集精确匹配：词表单源 SkillResourceVocabulary（零第二份三词表）
                            if (!TryEnumFrom(v, SkillResourceVocabulary.Names, SkillResourceVocabulary.ToWire, out kind)) { error = "toggle.drain_resource 非法 '" + v + "'"; return false; }
                            t.DrainResource = kind;
                            break;
                        }
                    case "max_duration": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } t.MaxDuration = v; break; }
                    case "min_on": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } t.MinOnSeconds = v; break; }
                    case "off_cd_ratio": { float v; if (!r.ReadFloat(out v)) { error = r.Error; return false; } t.OffCdRatio = v; break; }
                    case "off_payloads":
                        {
                            List<SkillDefPayloadV3> list;
                            if (!ReadPayloadList(r, out list, out error)) return false;
                            t.OffPayloads = list;
                            break;
                        }
                    default: if (!r.SkipValue()) { error = r.Error; return false; } break;
                }
            }
            def.Toggle = t;
            return true;
        }



        /// <summary>枚举线序列解析：按 wire 列表顺序匹配，返回 false 表示非法取值。</summary>
        private static bool TryEnumFrom<T>(string raw, IReadOnlyList<string> names, Func<T, string> toWire, out T value) where T : struct
        {
            value = default(T);
            if (raw == null) return false;
            for (int i = 0; i < names.Count; i++)
            {
                if (raw == names[i])
                {
                    // 将第 i 个线序列名映射到第 i 个枚举值（枚举声明顺序与 names 一一对应）
                    foreach (T candidate in Enum.GetValues(typeof(T)))
                    {
                        if (toWire(candidate) == names[i])
                        {
                            value = candidate;
                            return true;
                        }
                    }
                    return false;
                }
            }
            return false;
        }

    }
}
