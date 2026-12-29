using System;

namespace DouluoDalu
{
    // ============================================================================================
    // D26（2026-12-17）：写入盖章 / 投稿覆写护栏（owner_id 的服务器权威规则，纯核心层，零 catch）。
    //
    // 口径（尘已拍板，全按推荐）：
    //   · 新建 skill_id ⇒ 盖实际操作者的角色 ID（房主直存 = 本机角色；客机投稿 = 服务器解析的 peer 角色）；
    //   · 已有同 skill_id ⇒ **保留服务器里原有 owner**（哪怕它是空串 = 老共享定义）——
    //     房主在治理面板启停/重存老共享技不会把它改成房主独占；
    //   · 客机投稿时：已有定义 owner 非空且 ≠ 投稿者 ⇒ 拒绝（防误覆写别人的技能，引导先点「复制为自定义」）；
    //     已有定义 owner 为空（老定义）⇒ 允许覆盖且 owner 保持空（沿用既有行为）。
    // ============================================================================================

    public static class SkillOwnerStampRules
    {
        /// <summary>服务器解析不到投稿者角色身份时的拒绝文案（人话单源）。</summary>
        public const string EmptyOwnerRejectZh = "服务器尚未识别你的角色身份，请稍后重试";

        /// <summary>投稿试图覆盖别人带 owner 的定义时的拒绝文案（人话单源）。</summary>
        public const string OtherOwnerRejectZh = "这是别人的技能（设计者不是你），请先点「复制为自定义」生成自己的副本再保存";

        /// <summary>
        /// 计算应写入定义的 owner：已有定义保留原值（含空串）；新建定义盖操作者角色 ID。
        /// </summary>
        public static string Resolve(bool exists, string existingOwnerId, string actorOwnerId)
        {
            if (exists) return existingOwnerId ?? "";
            return actorOwnerId ?? "";
        }

        /// <summary>
        /// 投稿覆写护栏：已有定义 owner 非空且 ≠ 投稿者 ⇒ false（拒绝）；新建 / 老共享（owner 空）/ 本人 ⇒ true。
        /// </summary>
        public static bool CanSubmitOverwrite(bool exists, string existingOwnerId, string submitterOwnerId)
        {
            if (!exists) return true;
            string existing = existingOwnerId ?? "";
            if (existing.Length == 0) return true;
            return string.Equals(existing, submitterOwnerId ?? "", StringComparison.Ordinal);
        }
    }
}
