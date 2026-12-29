using System;

namespace DouluoDalu
{
    // ============================================================================================
    // F11（第 12 条 · 尘拍板）：模板左栏来源标签 + 删除权限纯规则（Core 单源，离线 xUnit 可测）。
    //   · 内置（基线/原型/模块/展示，随包）→ 标「内置」，不可删；
    //   · 本地（玩家「保存到本地」/ 本地自定义定义）→ 标「本地」，玩家可自删（走本地库 store）；
    //   · 服务器（世界注册表云端定义，房主 s_server / 客机最后一次服务器清单命中）→ 标「服务器」，
    //     玩家不可删，仅房主可在「技能库治理」面板移除。
    // 铁律：本类零停靠 UI / 零 IO / 零 catch。
    // ============================================================================================

    /// <summary>模板来源三态（左栏标签与删除权限的唯一判据）。</summary>
    public enum SkillTemplateOrigin
    {
        Builtin = 0,
        Local = 1,
        Server = 2
    }

    public static class SkillTemplateOriginRules
    {
        /// <summary>
        /// template + 「其 skill_id 是否在世界注册表（服务器）里」→ 来源三态。
        /// 先判服务器：服务器注册表条目即使本地也留了副本（客户端同步缓存）也算云端，玩家不可删。
        /// </summary>
        public static SkillTemplateOrigin Resolve(SkillTemplate template, bool inServerRegistry)
        {
            if (template == null) return SkillTemplateOrigin.Builtin;
            if (inServerRegistry) return SkillTemplateOrigin.Server;
            if (template.Source == SkillTemplateSource.SaveAs) return SkillTemplateOrigin.Local;
            return SkillTemplateOrigin.Builtin;
        }

        /// <summary>来源中文名（本地 / 服务器 / 内置）。</summary>
        public static string Label(SkillTemplateOrigin origin)
        {
            switch (origin)
            {
                case SkillTemplateOrigin.Local: return "本地";
                case SkillTemplateOrigin.Server: return "服务器";
                default: return "内置";
            }
        }

        /// <summary>左栏模板行前缀标签（如「【服务器】」）。</summary>
        public static string RowTag(SkillTemplateOrigin origin)
        {
            return "【" + Label(origin) + "】";
        }

        /// <summary>删除按钮显隐：内置隐藏；本地/服务器显示（服务器置灰禁用＋提示）。</summary>
        public static bool ShowsDeleteButton(SkillTemplateOrigin origin)
        {
            return origin != SkillTemplateOrigin.Builtin;
        }

        /// <summary>玩家可自删：仅本地模板。云端（服务器）模板不可删（只归房主治理面板移除）。</summary>
        public static bool CanDeleteByPlayer(SkillTemplateOrigin origin)
        {
            return origin == SkillTemplateOrigin.Local;
        }

        /// <summary>删除按钮文案（本地=删除；服务器=仅房主可删，置灰）。</summary>
        public static string DeleteButtonLabel(SkillTemplateOrigin origin)
        {
            switch (origin)
            {
                case SkillTemplateOrigin.Local: return "删除";
                case SkillTemplateOrigin.Server: return "仅房主可删";
                default: return "";
            }
        }

        /// <summary>B7（D10 / spec §7.3）：「下载到本地」按钮文案（对来源 = 服务器只读缓存的定义显式落本地库）。</summary>
        public const string SaveToLocalButtonLabel = "下载到本地";

        /// <summary>
        /// B7（D10 / spec §7.3）：「下载到本地」按钮显隐——只在来源 = 服务器**且**该条确实来自客机只读缓存时显示
        /// （房主自己的服务器注册表定义已随写门同步进房主本地库，不显示）；本地/内置不显示。
        /// </summary>
        public static bool ShowsSaveToLocalButton(SkillTemplateOrigin origin, bool fromClientCache)
        {
            return origin == SkillTemplateOrigin.Server && fromClientCache;
        }

        /// <summary>不可删时的提示人话（选中/误触时给按钮与状态栏共用）。</summary>
        public static string DeleteHint(SkillTemplateOrigin origin)
        {
            switch (origin)
            {
                case SkillTemplateOrigin.Server: return "服务器模板不可删除：只有房主可在「技能库治理」面板移除";
                case SkillTemplateOrigin.Builtin: return "内置模板不可删除";
                default: return "删除本地模板（只删本地库与本地模板文件，不动服务器）";
            }
        }
    }
}
