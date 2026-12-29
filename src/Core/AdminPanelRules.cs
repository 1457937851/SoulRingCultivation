using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 02（服主管理面板 + 审计日志）：面板纯规则层（零 Unity，离线 xUnit 直测）。
    //
    // 门禁 = RegisterAdminCheat 同源口径（ConsoleAccessRules.CanExecute：devcommands 开 + 单人/房主端），
    //   不新增 cfg 键（换包边界铁律）；「默认关」= devcommands 未开（Valheim 默认状态）→ 入口不可见，
    //   房主输入 devcommands 后可见（单人/房主端默认可用）。联机客户端（非房主）恒不可见。
    //
    // 阶段2（A06-b 尘拍板落地）：本机/空选走本地同步路径；远程目标改经管理协议（AdminRemoteRuntime，
    //   新 RPC DdAdminRemoteOp）下发——不再在面板层一律拦截（旧「13/14 单占位」作废）。
    //   TargetExecutableLocally 的布尔值仍表示「是否本机执行」：false 现在的语义是「走远程协议路由」而非「拒绝」。
    //   审计目标列对远程目标照记 "remote:<名字>"。
    // ============================================================================================
    public static class AdminPanelRules
    {
        // ---------- 门禁（RegisterAdminCheat 范式单一真源，面板不得另写判定） ----------

        /// <summary>入口可见性：devcommands 开 + 单人/房主端。</summary>
        public static bool EntryVisible(bool devCommandsEnabled, bool isServerOrSingleplayer)
        {
            return ConsoleAccessRules.CanExecute(true, devCommandsEnabled, isServerOrSingleplayer, out _);
        }

        /// <summary>操作执行前鉴权（拒绝原因直接给 UI 人话）。</summary>
        public static bool CanExecute(bool devCommandsEnabled, bool isServerOrSingleplayer, out string denialReason)
        {
            return ConsoleAccessRules.CanExecute(true, devCommandsEnabled, isServerOrSingleplayer, out denialReason);
        }

        /// <summary>
        /// forge-audit §4.6 门禁放宽：入口可见性 = devcommands 开 + (单人/房主端 || 客机 adminlist 管理员)。
        /// 与 <see cref="EntryVisible"/> 并存（旧口径不动），专用服客机管理员也能进面板审队列。
        /// </summary>
        public static bool EntryVisibleFor(bool devCommandsEnabled, bool isServerOrSingleplayer, bool isAdminClient)
        {
            return devCommandsEnabled && (isServerOrSingleplayer || isAdminClient);
        }

        /// <summary>
        /// 页签级权限（forge-audit §4.6）：host 本地操作三页签（Ops/Templates/Worlds）仅单人/房主端可见；
        /// 客机管理员（!isServerOrSingleplayer && isAdminClient）隐藏，只落「审核」页签。
        /// 其余三页签的操作是 host 本地写/远程管理指令，客机管理员无权（§8 坑 1）。
        /// </summary>
        public static bool HostOnlyTabsVisible(bool isServerOrSingleplayer)
        {
            return isServerOrSingleplayer;
        }

        // ---------- 目标解析（阶段2：本机/远程路由判定；纯字符串，离线可测） ----------

        /// <summary>审计目标列：本机/空选 → "(self)"；远程 → "remote:<名字>"（被拦截照记留痕）。</summary>
        public static string AuditTargetOf(string selectedName, string localPlayerName)
        {
            if (string.IsNullOrWhiteSpace(selectedName)) return "(self)";
            if (string.Equals(selectedName, localPlayerName, StringComparison.Ordinal)) return "(self)";
            return "remote:" + selectedName;
        }

        /// <summary>
        /// 选中目标是否走本机同步路径（空选 = 本机兜底；远程恒 false）。
        /// 阶段2（A06-b）起 false 不再等于「不可执行」：只表示「非本机目标 → 经 AdminRemoteRuntime 管理协议执行」，
        /// 远程能否执行由 AdminRemoteRules.AdmitRequest 按权限/在线/白名单/确认/限速判定。
        /// </summary>
        public static bool TargetExecutableLocally(string selectedName, string localPlayerName)
        {
            if (string.IsNullOrWhiteSpace(selectedName)) return true;
            return string.Equals(selectedName, localPlayerName, StringComparison.Ordinal);
        }

        /// <summary>远程目标无法执行时的人话（阶段2 新口径：仅在线队友且仅房主可远程操作；旧 13/14 单占位作废）。</summary>
        public static string RemoteDenialReason(string selectedName)
        {
            return "远程目标（" + (selectedName ?? "") + "）不可执行：仅在线队友且仅房主可远程操作";
        }

        // ---------- 输入解析（失败显式报错，禁静默全 0 谎报合法） ----------

        /// <summary>魂环年份域：100..999999（Affix 档位 year&lt;100 归 0 档；GroundLootHoverFormatter 配色域 &lt;1000000）。</summary>
        public const int MinRingYear = 100;
        public const int MaxRingYear = 999999;

        /// <summary>解析加环年份；非法输入返回 false + 人话（year 置 0，不产出静默合法值）。</summary>
        public static bool TryParseYear(string raw, out int year, out string error)
        {
            year = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "年份为空";
                return false;
            }
            if (!int.TryParse(raw.Trim(), out year))
            {
                error = "年份不是整数：" + raw.Trim();
                year = 0;
                return false;
            }
            if (year < MinRingYear || year > MaxRingYear)
            {
                error = "年份超出域 [" + MinRingYear + ".." + MaxRingYear + "]：" + year;
                year = 0;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 给经验域：1..10000000（A06-e）。dd_xp/AddExp 本身没有上限钳制（AddExp 只判 &gt;0，升级与溢出经验
        /// 由 SoulProgression.ApplyXp 按 LevelCap 钳死）；协议/面板层加合理上限防 int→float 溢出与误输入——
        /// 1 级升到 99 级全程约需 103 万经验（10→99 环上限 100 级约 105 万），一千万 ≈ 10 倍余量。
        /// </summary>
        public const int MinGrantXp = 1;
        public const int MaxGrantXp = 10000000;

        /// <summary>解析给经验数值；非法输入返回 false + 人话（amount 置 0，不产出静默合法值）。域 [MinGrantXp..MaxGrantXp]。</summary>
        public static bool TryParseXpAmount(string raw, out int amount, out string error)
        {
            amount = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "经验值为空";
                return false;
            }
            if (!int.TryParse(raw.Trim(), out amount))
            {
                error = "经验值不是整数：" + raw.Trim();
                amount = 0;
                return false;
            }
            if (amount < MinGrantXp || amount > MaxGrantXp)
            {
                error = "经验值超出域 [" + MinGrantXp + ".." + MaxGrantXp + "]：" + amount;
                amount = 0;
                return false;
            }
            return true;
        }

        /// <summary>解析加技数量；非法输入返回 false + 人话（count 置 0）。域 1..SkillSlotRules.MaxSlots。</summary>
        public static bool TryParseSkillCount(string raw, out int count, out string error)
        {
            count = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "数量为空";
                return false;
            }
            if (!int.TryParse(raw.Trim(), out count))
            {
                error = "数量不是整数：" + raw.Trim();
                count = 0;
                return false;
            }
            if (count < 1 || count > SkillSlotRules.MaxSlots)
            {
                error = "数量超出域 [1.." + SkillSlotRules.MaxSlots + "]：" + count;
                count = 0;
                return false;
            }
            return true;
        }

        // ---------- 清技·按技能：从已学 csv 移除一条（SoulSaveCodec 往返，不触碰其余记录） ----------

        /// <summary>
        /// 按查询移除一条已学魂技：三档确定性匹配（①名字/技能ID/带词缀显示名精确 ②忽略大小写精确 ③忽略大小写包含），
        /// 每档从首条命中即停；未命中返回 false + 人话（不动原 csv）。带词缀显示名 = Prefix+Name（如「烈焰·剑气斩」，
        /// 面板传入显示名时必须能命中——major-1 修复）。命中后其余记录经 SoulSaveCodec 原样往返。
        /// </summary>
        public static bool TryRemoveSkillByQuery(string learnedCsv, string query, out string newCsv, out string removedDisplay, out string error)
        {
            newCsv = learnedCsv ?? "";
            removedDisplay = null;
            error = null;
            if (string.IsNullOrWhiteSpace(query))
            {
                error = "技能名为空";
                return false;
            }
            var records = SoulSaveCodec.DecodeSkills(learnedCsv ?? "");
            if (records.Count == 0)
            {
                error = "当前无已学魂技";
                return false;
            }
            string q = query.Trim();
            int hit = MatchExact(records, q, StringComparison.Ordinal);
            if (hit < 0) hit = MatchExact(records, q, StringComparison.OrdinalIgnoreCase);
            if (hit < 0) hit = MatchContains(records, q);
            if (hit < 0)
            {
                error = "未找到技能「" + q + "」（按名字/带词缀显示名/技能ID匹配）";
                return false;
            }
            var removed = records[hit];
            removedDisplay = string.IsNullOrEmpty(removed.Name) ? removed.SkillId : removed.Name;
            records.RemoveAt(hit);
            newCsv = SoulSaveCodec.EncodeSkills(records);
            return true;
        }

        /// <summary>带词缀显示名（Prefix+Name；SkillSystem.LearnedSkill.DisplayName 同口径，禁另写一份）。</summary>
        private static string DisplayOf(SkillRefRecord r)
        {
            return (r.Prefix ?? "") + (r.Name ?? "");
        }

        private static int MatchExact(System.Collections.Generic.List<SkillRefRecord> records, string q, StringComparison cmp)
        {
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                if (r == null) continue;
                if (string.Equals(r.Name, q, cmp) || string.Equals(r.SkillId, q, cmp) || string.Equals(DisplayOf(r), q, cmp)) return i;
            }
            return -1;
        }

        private static int MatchContains(System.Collections.Generic.List<SkillRefRecord> records, string q)
        {
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                if (r == null) continue;
                if ((r.Name != null && r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (r.SkillId != null && r.SkillId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    || DisplayOf(r).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return i;
            }
            return -1;
        }
    }
}
