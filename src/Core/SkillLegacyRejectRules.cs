using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 退役批 R4b·用户自定义技能库**拒收门**（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    //
    // 为什么需要它：R1–R4a 一路真删语法（multi_hit 投送值、spread_deg / secondary_* / tempo_* /
    // suppress_vanilla_ms 参数键、B5b 的 4 个战斗 special_handler 值）。**内置库**随包同版本、**CSV** 已真改，
    // 都不会再写这些值；但玩家硬盘上的 `com.douluodalu.skillforge.json`（用户库）是**上一版写的**，
    // 里面可能还挂着已删键值。它们的后果按位置分两类：
    //   ① 删的是**枚举值**（`delivery:"multi_hit"` / `special_handler:"ally_damage_share"`）⇒
    //      `SkillForgeLibraryCodec.TryParse` 整库解析失败（fail-closed）⇒ 旧实现会把**整个用户库**当损坏
    //      备份成 .bak 后回落空库，玩家全部自定义技能一次性消失（不是他写错了，是版本走了）。
    //   ② 删的是**参数键**（`spread_deg` / `hits` 等）⇒ 解析照样过，但要到编译/lint 才红，报错点离玩家很远。
    // 本类把两类都变成**逐条拒收**：坏定义挑出来（附玩家能读的中文原因），其余定义照常用。
    //
    // 铁律（审察灾难防范，改本类前必读）：
    //   · **只接用户库**。消费点只有 `SkillForgeLibraryFile.TryLoad`（→ `SkillForgeLibraryStore.EnsureLoaded`）。
    //   · **绝不给 codec 加门**：`SkillForgeLibraryCodec.TryParse` 是 golden oracle 对照组的入口
    //     （`ForgeGoldenEquivalenceTests.LoadV3Library` 直读 codec），冻结件 `da5f5dc8` 里还有一整套
    //     legacy 键值与 4 个退役 handler 值。给 codec 加门 ⇒ 冻结件整库拒收 ⇒ golden/「0 编译失败」锁全红。
    //   · 拒收是**逐定义**，不是整库；结构性损坏（JSON 都读不动）仍走旧的 fail-closed（.bak + 空库）。
    //   · 诊断文案全部是本类常量（单源），禁在调用方手抄字串。
    // ============================================================================================
    public static class SkillLegacyRejectRules
    {
        /// <summary>拒收台账：已删投送形态值（R4a 把 `multi_hit` 从 <see cref="SkillDelivery"/> 与 DeliveryNames 真删）。</summary>
        public static readonly IReadOnlyList<string> RetiredDeliveryValues = new[]
        {
            "multi_hit"
        };

        /// <summary>
        /// 拒收台账：已删 `special_handler` 值（模块组装化批 B5b 硬退役的 4 个战斗钩子）。
        /// <para>与 <see cref="SkillV2Enums.RetiredSpecialHandlerNames"/> 的关系：那张表是 **CSV 墓碑容忍表**，
        /// R4b 已摘空（4 → 0，CSV 22 行真改后无人可容忍）；本表是**拒收台账**，语义相反（不是容忍而是拒收），
        /// 所以两表**必须分开**——不能因为「墓碑空了」就以为「这 4 个值可以收了」。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> RetiredHandlerValues = new[]
        {
            "ally_damage_share", "special_traversal", "death_ward_seal", "orbit_weapon_volley"
        };

        /// <summary>
        /// 拒收台账：已删参数键（R3a2/R4a 真删，白名单 `DeliveryParamKeys`/`PayloadParamKeys` 都不再收）。
        /// 这些键既不进投送参数表也不进载荷参数表；写在哪一侧都算旧格式。
        /// </summary>
        public static readonly IReadOnlyList<string> RetiredParamKeys = new[]
        {
            "spread_deg", "secondary_type", "secondary_ratio", "suppress_vanilla_ms", "tempo_scale", "tempo_duration",
            "hits"
        };

        // ---------------------------------------------------------------- 诊断文案（单源常量）

        /// <summary>玩家能读懂的一句话（Store 日志/后续面板红行共用）。</summary>
        public const string TextRejected = "该技能使用已下线的旧格式，已被拒收";

        private const string TextUnparsable = "定义本身读不出来（结构/取值非法）：";
        private const string TextRetiredDelivery = "投送形态 '";
        private const string TextRetiredDeliveryTail = "' 已随模块组装化批退役，现只认：" ;
        private const string TextRetiredHandler = "扩展钩子 '";
        private const string TextRetiredHandlerTail = "' 已随战斗模块组装化批 B5b 退役，现只认：";
        private const string TextRetiredParamKey = "参数键 '";
        private const string TextRetiredParamKeyTail = "' 已下线（写了也不再生效）";
        private const string TextSummaryHead = "[SkillForge] 用户自定义库有 ";
        private const string TextSummaryMid = " 条定义使用已下线的旧格式，已逐条拒收（其余 ";
        private const string TextSummaryTail = " 条照常可用）；首条：";
        private const string TextSummaryByKind = "分类：";
        private const string TextUnknownSkillId = "(未知 skill_id)";

        /// <summary>拒收原因分类（分类计数用；顺序即摘要输出顺序）。</summary>
        public enum SkillLegacyRejectKind
        {
            None = 0,
            Unparsable = 1,
            RetiredDeliveryValue = 2,
            RetiredHandlerValue = 3,
            RetiredParamKey = 4
        }

        /// <summary>一条被拒收的定义：skill_id + 原因分类 + 细节 + 玩家可读整行。</summary>
        public sealed class SkillLegacyRejection
        {
            public string SkillId;
            public SkillLegacyRejectKind Kind;
            public string Detail;

            /// <summary>整行文案（日志/面板直接可用）。</summary>
            public string Describe()
            {
                return "[用户库拒收] " + (string.IsNullOrEmpty(SkillId) ? TextUnknownSkillId : "技能 `" + SkillId + "`")
                    + "：" + DescribeKind(Kind, Detail) + " —— " + TextRejected;
            }
        }

        /// <summary>原因分类 → 中文描述（单源）。</summary>
        public static string DescribeKind(SkillLegacyRejectKind kind, string detail)
        {
            switch (kind)
            {
                case SkillLegacyRejectKind.RetiredDeliveryValue:
                    return TextRetiredDelivery + (detail ?? "") + TextRetiredDeliveryTail + SkillV2Enums.DeliveryWireList;
                case SkillLegacyRejectKind.RetiredHandlerValue:
                    return TextRetiredHandler + (detail ?? "") + TextRetiredHandlerTail + SkillV2Enums.SpecialHandlerWireList;
                case SkillLegacyRejectKind.RetiredParamKey:
                    return TextRetiredParamKey + (detail ?? "") + TextRetiredParamKeyTail;
                case SkillLegacyRejectKind.Unparsable:
                    return TextUnparsable + (detail ?? "");
                default:
                    return detail ?? "";
            }
        }

        /// <summary>分类的中文短名（摘要分组用）。</summary>
        public static string KindName(SkillLegacyRejectKind kind)
        {
            switch (kind)
            {
                case SkillLegacyRejectKind.RetiredDeliveryValue: return "退役投送形态";
                case SkillLegacyRejectKind.RetiredHandlerValue: return "退役扩展钩子";
                case SkillLegacyRejectKind.RetiredParamKey: return "已删参数键";
                case SkillLegacyRejectKind.Unparsable: return "无法解析";
                default: return "其它";
            }
        }

        // ---------------------------------------------------------------- 判据一：已解析的定义

        /// <summary>
        /// 已成功反序列化的定义是否夹带**已删参数键**（投送参数 / 各载荷参数 / empower 载荷参数）。
        /// <para>枚举值类判据不在这里：能反序列化成功就说明 `delivery`/`special_handler` 都是活值
        /// （枚举解析失败会在 codec 层就断），那类旧定义的判定走 <see cref="TryEvaluateRawDef"/>。</para>
        /// </summary>
        public static bool TryEvaluate(SkillDefV3 def, out SkillLegacyRejectKind kind, out string detail)
        {
            kind = SkillLegacyRejectKind.None;
            detail = null;
            if (def == null) return false;

            string hitKey;
            if (TryFindRetiredKey(def.DeliveryParams, out hitKey))
            {
                kind = SkillLegacyRejectKind.RetiredParamKey;
                detail = hitKey;
                return true;
            }
            if (TryFindRetiredPayloadKey(def.Payloads, out hitKey))
            {
                kind = SkillLegacyRejectKind.RetiredParamKey;
                detail = hitKey;
                return true;
            }
            if (def.Empower != null && TryFindRetiredPayloadKey(new[] { def.Empower.AttackPayload }, out hitKey))
            {
                kind = SkillLegacyRejectKind.RetiredParamKey;
                detail = hitKey;
                return true;
            }
            return false;
        }

        private static bool TryFindRetiredPayloadKey(IReadOnlyList<SkillDefPayloadV3> payloads, out string key)
        {
            key = null;
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                if (payloads[i] != null && TryFindRetiredKey(payloads[i].Params, out key)) return true;
            }
            return false;
        }

        private static bool TryFindRetiredKey(Dictionary<string, string> map, out string key)
        {
            key = null;
            if (map == null || map.Count == 0) return false;
            for (int i = 0; i < RetiredParamKeys.Count; i++)
            {
                if (map.ContainsKey(RetiredParamKeys[i]))
                {
                    key = RetiredParamKeys[i];
                    return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- 判据二：读不出来的定义

        /// <summary>
        /// 反序列化**失败**的定义做定向归因（只读它的一段原文，不重写 JSON、不改 codec）。
        /// <para>目的：玩家看到的不是「技能定义解析失败：枚举取值非法 'multi_hit'」这种内部话，而是
        /// 「投送形态 'multi_hit' 已随…退役，现只认：…」。</para>
        /// <para>归因只看三处（其余结构 `SkipValue` 跳过）：根 `skill_id`（报错定位用）、`delivery`、
        /// `special_handler`、`delivery_params`；**整条读完**再返回（否则按 Ordinal 键序先撞 `delivery` 会丢 `skill_id`）。
        /// </summary>
        public static bool TryEvaluateRawDef(string rawDefJson, out string skillId, out SkillLegacyRejectKind kind, out string detail)
        {
            skillId = null;
            kind = SkillLegacyRejectKind.None;
            detail = null;
            if (string.IsNullOrEmpty(rawDefJson)) return false;

            var r = new MiniJsonReader(rawDefJson);
            r.SkipWs();
            if (!r.Expect('{')) return false;

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) break;
                if (!first && !r.Expect(',')) return false;
                first = false;

                string key;
                if (!r.ReadString(out key)) return false;
                if (!r.Expect(':')) return false;

                if (string.Equals(key, "skill_id", StringComparison.Ordinal))
                {
                    string v;
                    if (!r.ReadString(out v)) return false;
                    skillId = v;
                }
                else if (string.Equals(key, "delivery", StringComparison.Ordinal))
                {
                    string v;
                    if (!r.ReadString(out v)) return false;
                    string wire = v == null ? "" : v.Trim();
                    if (ContainsIgnoreCase(RetiredDeliveryValues, wire) && kind == SkillLegacyRejectKind.None)
                    {
                        kind = SkillLegacyRejectKind.RetiredDeliveryValue;
                        detail = wire;
                    }
                }
                else if (string.Equals(key, "special_handler", StringComparison.Ordinal))
                {
                    string v;
                    if (!r.ReadString(out v)) return false;
                    string wire = v == null ? "" : v.Trim();
                    if (ContainsIgnoreCase(RetiredHandlerValues, wire) && kind == SkillLegacyRejectKind.None)
                    {
                        kind = SkillLegacyRejectKind.RetiredHandlerValue;
                        detail = wire;
                    }
                }
                else if (string.Equals(key, "delivery_params", StringComparison.Ordinal))
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) return false;
                    string hitKey;
                    if (TryFindRetiredKey(d, out hitKey) && kind == SkillLegacyRejectKind.None)
                    {
                        kind = SkillLegacyRejectKind.RetiredParamKey;
                        detail = hitKey;
                    }
                }
                else if (!r.SkipValue())
                {
                    return false;
                }
            }

            // 整条读完再判：`skill_id` 与出错键的先后顺序由序列化器的键序决定（Ordinal 升序里 delivery 在 skill_id 前），
            // 提前 return 会丢掉「归因到哪条技能」。读完整条对象（本来就是有界小文本）才既拿得到 id 又拿得到原因。
            return kind != SkillLegacyRejectKind.None;
        }

        private static bool ContainsIgnoreCase(IReadOnlyList<string> list, string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- 摘要（一次诊断，去重）

        /// <summary>
        /// 把逐条拒收压成**一行**汇总（分类计数 + 首条样例）。空集合返回 null（调用方不打印）。
        /// </summary>
        public static string DescribeSummary(IReadOnlyList<SkillLegacyRejection> rejections, int acceptedCount)
        {
            if (rejections == null || rejections.Count == 0) return null;

            var counts = new int[5];
            for (int i = 0; i < rejections.Count; i++)
            {
                int k = (int)rejections[i].Kind;
                if (k >= 0 && k < counts.Length) counts[k]++;
            }

            var sb = new System.Text.StringBuilder(256);
            sb.Append(TextSummaryHead).Append(rejections.Count.ToString(CultureInfo.InvariantCulture))
              .Append(TextSummaryMid).Append(acceptedCount.ToString(CultureInfo.InvariantCulture))
              .Append(TextSummaryTail).Append(rejections[0].Describe());

            bool firstKind = true;
            for (int k = 1; k < counts.Length; k++)
            {
                if (counts[k] == 0) continue;
                sb.Append(firstKind ? "；" + TextSummaryByKind : " / ");
                firstKind = false;
                sb.Append(KindName((SkillLegacyRejectKind)k));
                sb.Append(' ').Append(counts[k].ToString(CultureInfo.InvariantCulture));
                sb.Append(" 条");
            }
            return sb.ToString();
        }
    }
}
