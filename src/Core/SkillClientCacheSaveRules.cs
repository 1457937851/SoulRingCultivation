using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B7（2026-12-18，mp-world-store spec §7.3 / D10 / P7 后半）：客机「保存到本地」纯判据与人话单源。
    //
    // 语义：客机工坊里来源 = 服务器只读缓存（SkillRegistryClientCache）的定义，玩家显式点「保存到本地」
    // 才写进自己的本地用户库（SkillForgeLibraryStore）；点击路径统一经
    // SkillRegistryWriteService.ApplyLocalLibraryChange（写口单源）。
    // P7 后半：本地库已有同 skill_id（老 id / 撞名）⇒ 拒绝并提示改名，**禁覆盖**——覆盖会静默毁掉
    // 玩家自己的作品，正是 D10 要治的那类问题。B1 短码新 id 让新技能不再撞；本判据兜老 id 残留撞车。
    //
    // 本类零停靠 UI / 零 IO / 零 catch；文案走字面量常量（B7 Spec 未分配 Localization 键 ⇒ 不动 Localization.cs）。
    // ============================================================================================

    public static class SkillClientCacheSaveRules
    {
        /// <summary>写口动作名（进 ApplyLocalLibraryChange 的 actionZh / 提示语单源）。</summary>
        public const string ActionZh = "保存到本地";

        public const string EmptyIdRejectZh = "该技能缺少 skill_id，无法保存到本地";

        /// <summary>撞 id 拒绝人话（含「拒绝覆盖」与「改名」两条必写要点）；{0} = skill_id。</summary>
        public const string CollisionRejectZhFormat =
            "本地定义库已有同 id 的技能「{0}」：为不覆盖你的作品，本次保存到本地被拒绝。请先改名再保存（或先在本地删除同 id 条目）";

        /// <summary>保存成功人话；{0} = skill_id。</summary>
        public const string SavedZhFormat =
            "✓ 已保存到本地定义库：{0}（下次你自己开单机或当房主时可用）";

        /// <summary>不在只读缓存里（已下架 / 尚未同步）时的人话。</summary>
        public const string NotInCacheRejectZh = "该技能不在服务器只读缓存里（可能已下架或尚未同步），无法保存到本地";

        /// <summary>写口返回但定义库未落盘时的人话。</summary>
        public const string SaveFailedZh = "保存到本地失败：定义库不可写或 skill_id 为空";

        /// <summary>
        /// 保存到本地准入判据：skill_id 非空 且 本地库无同 id 条目 ⇒ true；否则 false + 人话 rejectZh。
        /// 撞 id 一律拒绝（不区分老 id/新 id：P7 明定禁覆盖）。
        /// </summary>
        public static bool CanSaveToLocal(string skillId, bool existsInLocalLibrary, out string rejectZh)
        {
            rejectZh = "";
            if (string.IsNullOrEmpty(skillId))
            {
                rejectZh = EmptyIdRejectZh;
                return false;
            }
            if (existsInLocalLibrary)
            {
                rejectZh = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    CollisionRejectZhFormat, skillId);
                return false;
            }
            return true;
        }

        /// <summary>保存成功人话（单源拼接）。</summary>
        public static string SavedZh(string skillId)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, SavedZhFormat, skillId ?? "");
        }
    }
}
