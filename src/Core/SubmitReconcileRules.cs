using System;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // B9（2026-12-18，B7 merge-report §1.3 id 对账 A 目标设计）：投稿撞名重抽受理后，
    // 客机把本地定义库里的旧 id A 对账改名为服务器受理的最终 id B 的**纯判据单源**。
    //   · 触发三闸：发生过重抽（originalId != acceptedId）＋ 匹配守卫（s_lastSubmitDef.SkillId == B）
    //     ＋ 写口 delegate 内实时事实（A 仍在 / 内容除 id 外一致）；
    //   · 任一不满足 ⇒ Skip（fail-safe，宁留分裂不毁作品）；
    //   · 本地已有 B ⇒ DeleteOldOnly（只删 A，不重复落盘）；
    //   · 否则 ⇒ RenameOldToAccepted（Delete(A) + Save(B) 同一 delegate 一气呵成，宿主负责）。
    // 零 catch / 零线程（新文件 Gate b 额度 0）。
    // ============================================================================================
    public enum SubmitReconcileAction
    {
        /// <summary>不满足条件：跳过不改（fail-safe）。</summary>
        Skip = 0,
        /// <summary>本地已有 B：只删旧条 A（不重复落盘 B）。</summary>
        DeleteOldOnly = 1,
        /// <summary>本地无 B：删 A 并落 B（同一写口 delegate 内一气呵成）。</summary>
        RenameOldToAccepted = 2
    }

    public static class SubmitReconcileRules
    {
        /// <summary>写口动作名（ApplyLocalLibraryChange actionZh 单源）。</summary>
        public const string ActionZh = "投稿受理后对账本地库 id";

        /// <summary>时机/匹配守卫：A 非空、B 非空、A != B（本轮发生过重抽）、挂起投稿存在且当前 id 就是 B（挡 stale ack）。</summary>
        public static bool ShouldAttempt(string originalId, string acceptedId, bool hasPendingDef, string pendingDefSkillId)
        {
            if (string.IsNullOrEmpty(originalId) || string.IsNullOrEmpty(acceptedId)) return false;
            if (string.Equals(originalId, acceptedId, StringComparison.Ordinal)) return false;
            if (!hasPendingDef) return false;
            return string.Equals(pendingDefSkillId ?? "", acceptedId, StringComparison.Ordinal);
        }

        /// <summary>六支判据矩阵（纯函数）：Skip / Skip / Skip / Skip / DeleteOldOnly / RenameOldToAccepted。</summary>
        public static SubmitReconcileAction Decide(string originalId, string acceptedId, bool hasPendingDef,
            string pendingDefSkillId, bool oldExists, bool newExists, bool contentMatches)
        {
            if (!ShouldAttempt(originalId, acceptedId, hasPendingDef, pendingDefSkillId)) return SubmitReconcileAction.Skip;
            if (!oldExists) return SubmitReconcileAction.Skip;
            if (!contentMatches) return SubmitReconcileAction.Skip;
            return newExists ? SubmitReconcileAction.DeleteOldOnly : SubmitReconcileAction.RenameOldToAccepted;
        }

        /// <summary>内容一致（除 skill_id 外）：两条定义规范化 JSON 除 skill_id 值外逐字节相等。</summary>
        public static bool ContentMatchesIgnoringSkillId(SkillDefV3 left, SkillDefV3 right)
        {
            if (left == null || right == null) return false;
            if (string.IsNullOrEmpty(left.SkillId) || string.IsNullOrEmpty(right.SkillId)) return false;
            return string.Equals(ContentDigestIgnoringSkillId(left), ContentDigestIgnoringSkillId(right),
                StringComparison.Ordinal);
        }

        /// <summary>
        /// 忽略 skill_id 的内容摘要：SkillDefV3Json.Serialize（键 Ordinal 排序的规范化 JSON）里只把
        /// skill_id 的值替换成空串再取 SHA-256。DefHash 语义不动（它本来就把 skill_id 算进去 ⇒ 随 id 自然变）。
        /// </summary>
        public static string ContentDigestIgnoringSkillId(SkillDefV3 def)
        {
            if (def == null) return "";
            string json = SkillDefV3Json.Serialize(def);
            string token = "\"skill_id\":" + MiniJson.Str(def.SkillId ?? "");
            int at = json.IndexOf(token, StringComparison.Ordinal);
            if (at >= 0)
            {
                json = json.Substring(0, at) + "\"skill_id\":\"\"" + json.Substring(at + token.Length);
            }
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                var sb = new StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++)
                    sb.Append(digest[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
