using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 02（服主管理面板 + 审计日志）：管理审计行格式与操作词表（纯核心，零 Unity 零 IO）。
    //
    // 行格式复用 GovernanceAuditRules.Format（M8-14 先做、02 复用的交付承诺兑现）：
    //   ts | op | actor | target | param | result | detail
    //   参数列 = 治理行的 skillId 列；管理操作语义重命名为主参数（武魂ID/年份/数量/技能名/模板ID）。
    // 落盘宿主 AdminAuditLog（BepInEx 侧 config 目录 dd_admin_audit.log，单一文件，不进世界存档侧）。
    // ============================================================================================
    public static class AdminAuditRules
    {
        /// <summary>审计日志文件名（BepInEx 侧：BepInEx/config 目录）。</summary>
        public const string LogFileName = "dd_admin_audit.log";

        /// <summary>面板最近审计条数上限（环形，新在前）。</summary>
        public const int MaxRecentLines = 12;

        /// <summary>审计行大小上限（防超长 detail 撑爆文件；超限截断附省略符）。</summary>
        public const int MaxLineChars = 400;

        // ---------- 操作词表（面板与测试共用单一真源） ----------

        /// <summary>换魂（01 共享核心全清变体原子序列）。</summary>
        public const string OpSwitchSoul = "switch_soul";

        /// <summary>加环（DebugAbsorbRing 管理员语义：不走震荡流程/不校验等级门槛；只读、满环、震荡会话中三道闸仍在）。</summary>
        public const string OpAddRing = "add_ring";

        /// <summary>加技（dd_learnskill/dd_learnbyname 路径：随机循环或按名指定）。</summary>
        public const string OpLearnSkills = "learn_skills";

        /// <summary>清技·按玩家（全清：dd_clearskills 同口径）。</summary>
        public const string OpClearSkillsAll = "clear_skills_all";

        /// <summary>清技·按技能（移除一条）。</summary>
        public const string OpClearSkillOne = "clear_skill_one";

        /// <summary>给经验（A06-e：dd_xp 同口径，目标端复用 SoulState.AddExp 单源；只增不减）。</summary>
        public const string OpGrantXp = "grant_xp";

        /// <summary>另存为模板（H5 模板发现三来源之「服主另存为模板」）。</summary>
        public const string OpSaveAsTemplate = "save_as_template";

        /// <summary>门禁拒绝留痕（非管理员拒绝有日志，验收条款）。</summary>
        public const string OpOpenDenied = "open_denied";

        // ---------- 结果词表 ----------

        public const string ResultOk = "ok";
        public const string ResultDenied = "denied";
        public const string ResultFailed = "failed";

        /// <summary>
        /// 管理审计行：直接复用治理行格式（列序/消毒/兜底符单一真源，不在本类另写格式）。
        /// </summary>
        public static string Format(double unixSeconds, string op, string actor, string target, string param, string result, string detail)
        {
            return GovernanceAuditRules.Format(unixSeconds, op, actor, target, param, result, detail);
        }

        /// <summary>超长截断（防 detail 撑爆文件；截断附省略符，长度上限单一真源 MaxLineChars）。</summary>
        public static string Truncate(string line)
        {
            if (string.IsNullOrEmpty(line) || line.Length <= MaxLineChars) return line;
            return line.Substring(0, MaxLineChars) + "…";
        }
    }
}
