using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-26c C1/D2 模块化阶段模板 + 卡片流完整性（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    // 阶段存在性真源 = def.Targeting/Delivery 的 None 枚举（删卡真删回写 def，保存再选回不复活）；
    // SkillForgeStagePresence 是从 def 派生的会话视图（供撤销快照前缀 + 完整性/可清判定单源）。
    // 钩子阶段存在性仍由 def.SpecialHandler != None 表达（枚举已有 None 哨兵）。
    // 从头设计空白模板 → 瞄准/投送/拓展钩子三模块模板 → 14 原型 → 成品基线 → 另存为。
    // ============================================================================================

    /// <summary>
    /// 模块化阶段存在视图（从 def.Targeting/Delivery 的 None 态派生，非 04 模型 schema 新增字段）。
    /// 瞄准/投送卡可删（HasTargeting/HasDelivery=false ↔ def 枚举=None）；钩子卡存在性由 SpecialHandler != None 表达。
    /// </summary>
    public sealed class SkillForgeStagePresence
    {
        public bool HasTargeting = true;
        public bool HasDelivery = true;

        /// <summary>存在标记默认编码（全在），供撤销栈快照前缀单源引用。</summary>
        public const string DefaultCode = "tt";

        /// <summary>从定义派生存在视图（None=缺该阶段）；def 空回落全在。</summary>
        public static SkillForgeStagePresence FromDef(SkillDefV3 def)
        {
            return new SkillForgeStagePresence
            {
                HasTargeting = def == null || def.Targeting != SkillTargeting.None,
                HasDelivery = def == null || def.Delivery != SkillDelivery.None,
            };
        }

        /// <summary>2 字符编码（tt/tf/ft/ff），供撤销栈快照前缀（固定宽无分隔符，JSON 前 2 字节恒为固定码）。</summary>
        public string Encode()
        {
            return (HasTargeting ? "t" : "f") + (HasDelivery ? "t" : "f");
        }

        /// <summary>解码 2 字符码；空/非法回落默认（全在）。</summary>
        public static SkillForgeStagePresence Decode(string code)
        {
            var p = new SkillForgeStagePresence();
            if (code == null || code.Length < 2) return p;
            p.HasTargeting = code[0] == 't';
            p.HasDelivery = code[1] == 't';
            return p;
        }
    }

    /// <summary>模块化阶段模板 + 完整性 + 删除/清空/模块应用的纯逻辑（编辑器真源）。</summary>
    public static class SkillForgeModular
    {
        public const string ModuleTargetingId = SkillTemplateRules.Prefix + "module_targeting";
        public const string ModuleDeliveryId = SkillTemplateRules.Prefix + "module_delivery";
        public const string ModuleHandlerId = SkillTemplateRules.Prefix + "module_handler";

        /// <summary>三模块模板 ID 固定顺序（目录排序/测试确定性；与 SkillDefV3TemplateSeeds.BuildModuleTemplates 顺序一致）。</summary>
        public static readonly IReadOnlyList<string> ModuleIds = new[]
        {
            ModuleTargetingId, ModuleDeliveryId, ModuleHandlerId
        };

        public static bool IsModuleTemplateId(string id)
        {
            return id == ModuleTargetingId || id == ModuleDeliveryId || id == ModuleHandlerId;
        }

        /// <summary>模块模板 ID → 对应阶段卡种类（非模块返回 null）。</summary>
        public static SkillForgeCardKind? ModuleStageOf(string id)
        {
            if (id == ModuleTargetingId) return SkillForgeCardKind.Targeting;
            if (id == ModuleDeliveryId) return SkillForgeCardKind.Delivery;
            if (id == ModuleHandlerId) return SkillForgeCardKind.Handler;
            return null;
        }

        /// <summary>卡片流完整性（缺目标/投送即不完整，不硬拦截）。</summary>
        public static bool IsFlowComplete(SkillForgeStagePresence presence)
        {
            return presence != null && presence.HasTargeting && presence.HasDelivery;
        }

        /// <summary>
        /// 完整性缺口人话提示（空 = 完整）；「卡片流不完整：缺目标/投送阶段」。
        /// 片 5c（M5 词表统一）：卡面标签已是「目标」（SkillForgePanel 卡片标题 + FieldLabels.targeting）⇒
        /// 本提示同步说「目标」，不再用旧的「瞄准」（同一个阶段两个叫法 = 玩家要自己翻译）。
        /// </summary>
        public static string MissingStageHint(SkillForgeStagePresence presence)
        {
            var missing = new List<string>();
            if (presence == null || !presence.HasTargeting) missing.Add("目标");
            if (presence == null || !presence.HasDelivery) missing.Add("投送");
            if (missing.Count == 0) return "";
            return "卡片流不完整：缺" + string.Join("、", missing) + "阶段（可选用左侧模块模板补全）";
        }

        /// <summary>是否可清空（有效果块/相位/钩子/任一固定阶段时可清）。单一条件真源，供 ClearAll 与 UI 置灰共用。</summary>
        public static bool CanClear(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            return HasAnyClearable(def, presence);
        }

        /// <summary>
        /// 清空全部卡片：清效果块/相位/钩子 + 删掉瞄准/投送固定阶段卡（真删回写 def 置 None 并清参数字典）。
        /// 返回是否真的发生清空（供撤销栈 no-op 去重）；条件单一真源 <see cref="HasAnyClearable"/>。
        /// </summary>
        public static bool ClearAll(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            if (def == null || !HasAnyClearable(def, presence)) return false;
            if (def.Payloads != null) def.Payloads.Clear();
            if (def.PhaseHooks != null) def.PhaseHooks.Clear();
            def.SpecialHandler = SkillSpecialHandler.None;
            def.Targeting = SkillTargeting.None;
            if (def.TargetParams != null) def.TargetParams.Clear();
            def.Delivery = SkillDelivery.None;
            if (def.DeliveryParams != null) def.DeliveryParams.Clear();
            if (presence != null)
            {
                presence.HasTargeting = false;
                presence.HasDelivery = false;
            }
            return true;
        }

        /// <summary>可清条件单一真源（效果块/相位/钩子/任一固定阶段任一非空即可清）。</summary>
        private static bool HasAnyClearable(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            if (def == null) return false;
            if (def.Payloads != null && def.Payloads.Count > 0) return true;
            if (def.PhaseHooks != null && def.PhaseHooks.Count > 0) return true;
            if (def.SpecialHandler != SkillSpecialHandler.None) return true;
            return presence != null && (presence.HasTargeting || presence.HasDelivery);
        }

        /// <summary>删除某个阶段卡（固定阶段 + 相位；payload 卡删除走 SkillForgeEditing.RemovePayload）。返回是否真的删除。</summary>
        public static bool RemoveStage(SkillDefV3 def, SkillForgeStagePresence presence, SkillForgeCardKind kind)
        {
            if (def == null) return false;
            switch (kind)
            {
                case SkillForgeCardKind.Targeting:
                    if (def.Targeting == SkillTargeting.None) return false;
                    def.Targeting = SkillTargeting.None; // 真删回写 def（保存再选回不复活）
                    if (def.TargetParams != null) def.TargetParams.Clear();
                    if (presence != null) presence.HasTargeting = false;
                    return true;
                case SkillForgeCardKind.Delivery:
                    if (def.Delivery == SkillDelivery.None) return false;
                    def.Delivery = SkillDelivery.None; // 真删回写 def
                    if (def.DeliveryParams != null) def.DeliveryParams.Clear();
                    if (presence != null) presence.HasDelivery = false;
                    return true;
                case SkillForgeCardKind.Handler:
                    if (def.SpecialHandler == SkillSpecialHandler.None) return false;
                    def.SpecialHandler = SkillSpecialHandler.None;
                    return true;
                case SkillForgeCardKind.Phase:
                    if (def.PhaseHooks == null || def.PhaseHooks.Count == 0) return false;
                    def.PhaseHooks.Clear();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 选用某模块模板 → 添加对应阶段卡：只把该模块的阶段（瞄准/投送/钩子 + 参数字典）写进当前定义，
        /// 不覆盖用户已填的身份/效果块等其它字段；瞄准/投送同时把存在标记置真。
        /// </summary>
        public static bool ApplyModule(SkillDefV3 def, SkillForgeStagePresence presence, SkillForgeCardKind kind, SkillDefV3 moduleDef)
        {
            if (def == null || moduleDef == null) return false;
            switch (kind)
            {
                case SkillForgeCardKind.Targeting:
                    if (presence != null) presence.HasTargeting = true;
                    def.Targeting = moduleDef.Targeting;
                    CopyDict(moduleDef.TargetParams, def.TargetParams);
                    return true;
                case SkillForgeCardKind.Delivery:
                    if (presence != null) presence.HasDelivery = true;
                    def.Delivery = moduleDef.Delivery;
                    CopyDict(moduleDef.DeliveryParams, def.DeliveryParams);
                    return true;
                case SkillForgeCardKind.Handler:
                    def.SpecialHandler = moduleDef.SpecialHandler;
                    return true;
                default:
                    return false;
            }
        }

        private static void CopyDict(Dictionary<string, string> src, Dictionary<string, string> dst)
        {
            if (dst == null || src == null) return;
            dst.Clear();
            foreach (var kv in src) dst[kv.Key] = kv.Value;
        }
    }
}
