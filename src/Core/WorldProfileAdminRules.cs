using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 世界档案页签（mp-world-store / spec-world-profiles-ui §4.1）：服主管理面板第 3 页签的纯规则层。
    //
    //   · 列表行视图投影（BuildRows，字段口径与 dd_worldprofiles 逐列同源）；
    //   · 空档判定（IsEmptyProfile）——★不得判 Spirit（新身份只要存过一次盘 dd_spirit 就已是回蓝后的值，
    //     判它会让改绑目标永远搜不到；魂力是战斗临时资源、不是成长）；
    //   · 改绑前检 / 执行（CanRebind / ApplyRebind：先全量校验、后改，失败零副作用）；
    //   · 改绑目标行状态（EvaluateRebindTarget / BuildRebindTargets）；
    //   · 时间与文案单源（FormatLastSeenZh + 附录 A 全部字面量；UI 只引用不重写）。
    // 零 Unity/BepInEx 依赖；零异常拦截；零后台任务与异步。纯静态无状态（无静态可变缓存）。
    // ============================================================================================

    /// <summary>改绑弹窗候选行状态（§4.1.7）。</summary>
    public enum RebindTargetState
    {
        Selectable = 0,
        NonEmpty = 1,
        SamePlayerId = 2
    }

    /// <summary>世界档案列表的一行（§4.1.1 行视图投影；UI 只负责画，不拼文案）。</summary>
    public sealed class WorldProfileRow
    {
        public int Ordinal;
        public string Key = "";
        public string DisplayName = "";
        public string PlayerId = "";
        public bool Trusted;
        public int Level;
        public int RingsAbsorbed;
        public string RingYears = "";
        public string BoneYears = "";
        public long LastSeenUnix;
        public bool HasBinding;
        public int Conflicts;
        public bool DuplicatePlayerId;
        public string TrustedLabelZh = "";
        public string BindingLabelZh = "";
        public string ConflictBadgeZh = "";
        public string RingsLineZh = "";
        public string LastSeenTextZh = "";
    }

    /// <summary>改绑弹窗候选行（§4.1.7：一条目标身份 = 一行标题 + 可选性状态）。</summary>
    public sealed class RebindTargetRow
    {
        public string PlayerId = "";
        public string Title = "";
        public RebindTargetState State;
    }

    /// <summary>改绑执行结果（§4.1.4：失败零副作用，ReasonZh 为拒绝人话）。</summary>
    public sealed class RebindOutcome
    {
        public bool Ok;
        public string ReasonZh = "";
        public string FromKey = "";
        public string ToKey = "";
        public bool UnboundRecorded;
        public int MovedDataKeys;
        public int MovedFoodKeys;
        /// <summary>成长路线批 B1（2026-12-23）：改绑时迁走的 growth 子对象键数（含固定 7 键）。</summary>
        public int MovedGrowthKeys;
    }

    public static class WorldProfileAdminRules
    {
        // ---------------- 审计/留痕常量（§4.1.6） ----------------

        /// <summary>面板解绑写进 unbound[] 的 reason 值（与命令侧 dd_worldunbind 区分来源）。</summary>
        public const string PanelUnbindReason = "panel_unbind";

        // ---------------- 附录 A 文案单源（字面值以 spec 附录 A 为准） ----------------

        public const string WritableLabelZh = "可写";
        public const string ReadOnlyLabelZh = "只读";
        public const string NotReadyLabelZh = "未就绪";

        /// <summary>范围说明行（监工补·尘拍 2026-12-20）：只管理本 Mod 成长数据，原版角色文件不受影响。</summary>
        public const string ScopeNoteZh =
            "本页只管理本 Mod 的成长数据（等级/魂环/魂技/魂骨等）；原版角色文件（外观/背包/物品）不在此处处理，不受影响。";

        public const string TrustedLabelSteamZh = "Steam 已验证";
        public const string UntrustedLabelZh = "无归属证明";

        /// <summary>退化档小字：复用 WorldIdentityRules.UntrustedProfileLabelZh 单源，禁第二份字面。</summary>
        public const string UntrustedNoteZh = WorldIdentityRules.UntrustedProfileLabelZh + "（可改绑给新身份）";

        public const string BindingYesZh = "已绑定";
        public const string BindingNoZh = "未绑定";

        public const string LastSeenPrefixZh = "最近出现：";

        public const string ColumnOrdinalZh = "序号";
        public const string ColumnNameZh = "玩家名";
        public const string ColumnPlayerIdZh = "玩家ID";
        public const string ColumnTrustZh = "归属";
        public const string ColumnLevelZh = "等级";
        public const string ColumnLastSeenZh = "最近出现";
        public const string ColumnStateZh = "状态";

        public const string UnbindBtnZh = "解绑";
        public const string ClearProfileBtnZh = "清除档案";
        public const string RebindBtnZh = "改绑/继承";
        public const string ClearAccountBtnZh = "清除该账号全部";

        public const string RefreshLabelZh = "刷新";
        public const string CancelLabelZh = "取消";
        public const string RebindConfirmBtnZh = "确认改绑";

        public const string EmptyListZh = "本世界暂无玩家档案";

        public const string FooterNoteZh =
            "清除档案（删该角色）/ 清除该账号全部（按账号批量）/ 改绑·继承 不可撤销（会弹二次确认）。解绑只解除身份绑定、档案保留。";
        public const string FooterSubNoteZh = "顶部 n 为本世界存档内的玩家档案条数（含离线玩家）。";

        public const string ConfirmClearProfileTitleZh = "确认清除档案？";
        public const string ConfirmClearAccountTitleZh = "确认清除该账号全部档案？";
        public const string ConfirmRebindTitleZh = "确认改绑/继承？";

        public const string RebindPickerTitleZh = "改绑/继承：把旧档的成长数据交给新身份";
        public const string RebindPickHintZh = "选择目标身份（只列空档 = 新身份刚进过世界、还没成长数据）：";
        public const string RebindPickNoteLine1Zh =
            "跨平台切换 / 换 Steam 账号 / 重开角色丢了 .fch，都会产生新身份的一条新档（先让新身份进一次世界，列表里就会有它的一行）。";
        public const string RebindPickNoteLine2Zh =
            "目标是空档才可选；非空档（已有成长数据）不可选 —— 要改绑到它请先处理旧数据。";
        public const string RebindWarnPickZh = "请先在上方选择一个空档目标";
        /// <summary>选中标记前缀（D20 缺字锁禁用 ▸；沿用仓内 &quot;&gt; &quot; 先例）。</summary>
        public const string RebindTargetSelectedPrefix = "> ";
        public const string RebindTargetSuffixSelectableZh = "（空档 · 可选）";
        public const string RebindTargetSuffixNonEmptyZh = "（已有成长数据 · 不可选）";
        public const string RebindTargetSuffixSamePlayerZh = "（与旧档同一玩家 ID · 不可选）";
        public const string RebindNoTargetsZh = "没有可选的空档目标：先让新身份进一次世界（会生成它的空档），再点「刷新」";
        public const string DupPlayerIdNoticeZh = "同玩家 ID 有多条档案，不能按玩家 ID 改绑（请先清理多余档案）";

        // ---------------- 改绑前检 9 条拒绝人话（§4.1.3 表逐字） ----------------

        public const string RebindDocNotReadyZh = "世界档案未就绪，无法改绑";
        public const string RebindNoFromZh = "未选择要改绑的旧档";
        public const string RebindNoToZh = "未选择目标身份";
        public const string RebindSameIdentityZh = "目标必须是另一个玩家身份（不能把旧档改绑给它自己）";
        public const string RebindFromMissingZh = "未找到旧档（可能已被清除），请刷新";
        public const string RebindToMissingZh = "未找到目标档案（请先让新身份进一次世界）";
        public const string RebindTargetNotEmptyZh = "目标档案已有成长数据（不是空档），不能作为改绑目标 —— 请先清理它的旧数据";

        // ---------------- 宿主结果人话（§4.2 / 附录 A） ----------------

        public const string UnbindNotBoundZh = "该玩家 ID 当前未绑定（无需解绑）";
        public const string NothingClearedZh = "未找到匹配的世界档案或绑定（未删除任何内容）";
        public const string NotWritableZh = "世界档案当前不可写（只读保护或未就绪）";
        public const string SaveFailedZh = "保存失败：世界档案不可写";
        public const string NotServerProcessZh = "当前不是服务器进程，无法管理世界档案";

        // ============================================================================================
        // 文案函数（带参数；避免 UI 里手拼字符串）
        // ============================================================================================

        /// <summary>顶部标题行：<c>世界档案（来自本世界存档，含离线玩家） n=N</c>。</summary>
        public static string HeaderLineZh(int n)
        {
            return "世界档案（来自本世界存档，含离线玩家） n=" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static string ConflictBadgeZh(int n)
        {
            return "冲突 " + n.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>行内第二行：<c>魂环：{rings} 环 ｜ 环年份 {ringYears|-} ｜ 魂骨年份 {boneYears|-}</c>。</summary>
        public static string RingsLineZh(int rings, string ringYears, string boneYears)
        {
            string ry = string.IsNullOrEmpty(ringYears) ? "-" : ringYears;
            string by = string.IsNullOrEmpty(boneYears) ? "-" : boneYears;
            return "魂环：" + rings.ToString(CultureInfo.InvariantCulture) + " 环 ｜ 环年份 " + ry + " ｜ 魂骨年份 " + by;
        }

        public static string PlayerIdTextZh(string pid)
        {
            return "玩家ID " + (pid ?? "");
        }

        public static string LvTextZh(int lv)
        {
            return "Lv." + lv.ToString(CultureInfo.InvariantCulture);
        }

        public static string ConfirmClearProfileBodyZh(string name, string pid)
        {
            return "将删除 " + (name ?? "") + "（" + (pid ?? "") + "）在本世界的全部成长数据，不可撤销。";
        }

        public static string ConfirmClearAccountBodyZh(string maskedToken, int n)
        {
            return "将删除账号 " + (maskedToken ?? "") + " 名下的全部 " + n.ToString(CultureInfo.InvariantCulture)
                + " 条世界档案及其绑定，不可撤销。";
        }

        /// <summary>改绑二次确认正文（拍板原文，逐字）。</summary>
        public static string ConfirmRebindBodyZh(string fromName, string fromPid, string toName, string toPid)
        {
            return "将把 " + (fromName ?? "") + "（" + (fromPid ?? "") + "）的全部成长数据改绑给 "
                + (toName ?? "") + "（" + (toPid ?? "") + "）。旧档删除、绑定一并改。不可撤销。";
        }

        public static string RebindOldLineZh(string name, string pid, string trustedLabel, string lv)
        {
            return "旧档： " + (name ?? "") + " · 玩家ID " + (pid ?? "") + " · " + (trustedLabel ?? "") + " · " + (lv ?? "");
        }

        public static string RebindTargetTitleZh(string name, string pid, string trustedLabel, string lv, string suffix)
        {
            return (name ?? "") + " · 玩家ID " + (pid ?? "") + " · " + (trustedLabel ?? "") + " · " + (lv ?? "") + (suffix ?? "");
        }

        public static string RebindFromMultiZh(int n)
        {
            return "该玩家ID 名下有 " + n.ToString(CultureInfo.InvariantCulture) + " 条档案，无法确定要改绑哪一条（请先清理多余档案）";
        }

        public static string RebindToMultiZh(int n)
        {
            return "目标玩家ID 名下有 " + n.ToString(CultureInfo.InvariantCulture) + " 条档案，无法确定改绑到哪一条";
        }

        public static string UnbindDoneZh(string playerId)
        {
            return "已解绑 " + (playerId ?? "") + " 的归属（档案保留）";
        }

        public static string ClearResultZh(string playerId, int removedProfiles, int removedBindings)
        {
            return "已清除档案（" + (playerId ?? "") + "）：removedProfiles=" + removedProfiles.ToString(CultureInfo.InvariantCulture)
                + ", removedBindings=" + removedBindings.ToString(CultureInfo.InvariantCulture);
        }

        public static string ClearAccountResultZh(string maskedToken, int removedProfiles)
        {
            return "已清除账号 " + (maskedToken ?? "") + " 名下的 " + removedProfiles.ToString(CultureInfo.InvariantCulture) + " 条世界档案";
        }

        public static string RebindDoneZh(string fromName, string fromPid, string toName, string toPid)
        {
            return "已将 " + (fromName ?? "") + "（" + (fromPid ?? "") + "）的成长数据改绑给 "
                + (toName ?? "") + "（" + (toPid ?? "") + "）";
        }

        // ============================================================================================
        // 时间格式化（仓内无现成工具 ⇒ 本文件新增纯函数；一律 InvariantCulture）
        // ============================================================================================

        /// <summary>
        /// 最近出现时间人话：unix≤0 ⇒「未知」；今天/昨天/同年/跨年四档。
        /// dayDiff = nowLocal.Date - lastLocal.Date（≤0 一律算「今天」）。
        /// </summary>
        public static string FormatLastSeenZh(long lastUnix, long nowUnix, int utcOffsetMinutes)
        {
            if (lastUnix <= 0) return "未知";
            TimeSpan offset = TimeSpan.FromMinutes(utcOffsetMinutes);
            DateTimeOffset last = DateTimeOffset.FromUnixTimeSeconds(lastUnix).ToOffset(offset);
            DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(nowUnix).ToOffset(offset);
            int dayDiff = (now.Date - last.Date).Days;
            string hhmm = last.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (dayDiff <= 0) return "今天 " + hhmm;
            if (dayDiff == 1) return "昨天 " + hhmm;
            if (last.Year == now.Year) return last.ToString("MM-dd ", CultureInfo.InvariantCulture) + hhmm;
            return last.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture) + hhmm;
        }

        // ============================================================================================
        // 单源标签
        // ============================================================================================

        public static string TrustedLabelZh(bool trusted)
        {
            return trusted ? TrustedLabelSteamZh : UntrustedLabelZh;
        }

        // ============================================================================================
        // 行视图投影（§4.1.1：与 dd_worldprofiles 逐列同源）
        // ============================================================================================

        public static List<WorldProfileRow> BuildRows(WorldProfileDocument doc, WorldBindingsDocument bdoc,
                                                      long nowUnix, int utcOffsetMinutes)
        {
            var rows = new List<WorldProfileRow>();
            if (doc == null || doc.Profiles == null) return rows;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                string pid = e.PlayerId ?? "";
                int n;
                counts.TryGetValue(pid, out n);
                counts[pid] = n + 1;
            }

            int ordinal = 0;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                ordinal++;
                SoulSaveData data = SoulSaveCodec.Decode(e.Data);
                int conflicts = WorldAdminManageRules.CountConflicts(bdoc, e.PlayerId);
                bool hasBinding = bdoc != null && bdoc.Find(e.PlayerId) != null;
                string pid = e.PlayerId ?? "";
                int dupCount;
                counts.TryGetValue(pid, out dupCount);
                var row = new WorldProfileRow
                {
                    Ordinal = ordinal,
                    Key = e.Key ?? "",
                    DisplayName = e.DisplayName ?? "",
                    PlayerId = pid,
                    Trusted = e.Trusted,
                    Level = data.Level,
                    RingsAbsorbed = data.RingsAbsorbed,
                    RingYears = data.RingYearsCsv ?? "",
                    BoneYears = WorldAdminManageRules.FormatBoneYears(data.Bones),
                    LastSeenUnix = e.UpdatedUnix,
                    HasBinding = hasBinding,
                    Conflicts = conflicts,
                    DuplicatePlayerId = dupCount > 1
                };
                row.TrustedLabelZh = TrustedLabelZh(e.Trusted);
                row.BindingLabelZh = hasBinding ? BindingYesZh : BindingNoZh;
                row.ConflictBadgeZh = conflicts > 0 ? ConflictBadgeZh(conflicts) : "";
                row.RingsLineZh = RingsLineZh(row.RingsAbsorbed, row.RingYears, row.BoneYears);
                row.LastSeenTextZh = FormatLastSeenZh(e.UpdatedUnix, nowUnix, utcOffsetMinutes);
                rows.Add(row);
            }
            return rows;
        }

        // ============================================================================================
        // 空档判定（§4.1.2；★不判 Spirit —— 硬约束，见 spec §3.5 实核发现）
        // ============================================================================================

        /// <summary>
        /// 空档判定：成长标量未动 + 身份未立 + 三列表空 + 三文本空 + Data 无外来键 + Food 全空 + Growth 全空（B5 · n4 补记）。
        /// 明确不判 <c>dd_spirit</c>（战斗临时资源，新身份回一次蓝就不再是 50）。
        /// </summary>
        public static bool IsEmptyProfile(WorldProfileEntry e)
        {
            if (e == null) return false;

            // 7. Data 键集合 ⊆ S1PlayerKeys（出现未知键/遗留键 ⇒ false）
            if (e.Data != null)
            {
                foreach (KeyValuePair<string, string> kv in e.Data)
                {
                    if (Array.IndexOf(SoulSaveCodec.S1PlayerKeys, kv.Key) < 0) return false;
                }
            }

            // 8. Food 全空（null 或缺键或全空白都算空）
            if (e.Food != null)
            {
                foreach (KeyValuePair<string, string> kv in e.Food)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value)) return false;
                }
            }

            // 8b. Growth 全空（成长路线批 B1 · 2026-12-23，spec §2.3：Growth 全空才算空档）
            if (e.Growth != null)
            {
                foreach (KeyValuePair<string, string> kv in e.Growth)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value)) return false;
                }
            }

            SoulSaveData d = SoulSaveCodec.Decode(e.Data);

            // 2. schema 版本一致
            if (d.SchemaVersion != SoulSaveCodec.CurrentSchemaVersion) return false;

            // 3. 成长标量均未动
            if (d.Level > 1) return false;
            if (d.Exp > 0f) return false;
            if (d.ModelTier > 0) return false;
            if (d.Mastery > 0f) return false;
            if (d.RerollCount > 0) return false;

            // 4. 身份未立
            if (!string.IsNullOrEmpty(d.SoulId)) return false;
            if (!string.IsNullOrEmpty(d.SoulCategory)) return false;

            // 5. 三列表均空
            if (d.Rings != null && d.Rings.Count > 0) return false;
            if (d.Skills != null && d.Skills.Count > 0) return false;
            if (d.Bones != null && d.Bones.Count > 0) return false;

            // 6. 三文本均空
            if (!string.IsNullOrWhiteSpace(d.CooldownsText)) return false;
            if (!string.IsNullOrWhiteSpace(d.TuneText)) return false;
            if (!string.IsNullOrWhiteSpace(d.PresentationOverlayText)) return false;

            // 9. 明确不判 d.Spirit
            return true;
        }

        // ============================================================================================
        // 改绑前检 / 执行（§4.1.3 / §4.1.4）
        // ============================================================================================

        private static List<WorldProfileEntry> CollectProfilesByPlayerId(WorldProfileDocument doc, string playerId)
        {
            var list = new List<WorldProfileEntry>();
            if (doc == null || doc.Profiles == null || string.IsNullOrEmpty(playerId)) return list;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                if (string.Equals(e.PlayerId, playerId, StringComparison.Ordinal)) list.Add(e);
            }
            return list;
        }

        public static bool CanRebind(WorldProfileDocument doc, string fromPlayerId, string toPlayerId, out string reasonZh)
        {
            if (doc == null || doc.Profiles == null) { reasonZh = RebindDocNotReadyZh; return false; }
            if (string.IsNullOrWhiteSpace(fromPlayerId)) { reasonZh = RebindNoFromZh; return false; }
            if (string.IsNullOrWhiteSpace(toPlayerId)) { reasonZh = RebindNoToZh; return false; }
            if (string.Equals(fromPlayerId, toPlayerId, StringComparison.Ordinal)) { reasonZh = RebindSameIdentityZh; return false; }

            List<WorldProfileEntry> froms = CollectProfilesByPlayerId(doc, fromPlayerId);
            if (froms.Count == 0) { reasonZh = RebindFromMissingZh; return false; }
            if (froms.Count > 1) { reasonZh = RebindFromMultiZh(froms.Count); return false; }

            List<WorldProfileEntry> tos = CollectProfilesByPlayerId(doc, toPlayerId);
            if (tos.Count == 0) { reasonZh = RebindToMissingZh; return false; }
            if (tos.Count > 1) { reasonZh = RebindToMultiZh(tos.Count); return false; }

            if (!IsEmptyProfile(tos[0])) { reasonZh = RebindTargetNotEmptyZh; return false; }

            reasonZh = "";
            return true;
        }

        /// <summary>
        /// 改绑/继承执行：先全量校验（失败零副作用）；通过后把旧档 Data/Food 原地搬进目标空档
        /// （目标 Key/Token/Trusted/PlayerId/DisplayName/CreatedUnix 一字不动）、删旧档、移除旧绑定并留痕。
        /// 不标脏、不写盘、不审计（归宿主）。
        /// </summary>
        public static RebindOutcome ApplyRebind(WorldProfileDocument doc, WorldBindingsDocument bdoc,
                                                string fromPlayerId, string toPlayerId, long nowUnix)
        {
            string reason;
            if (!CanRebind(doc, fromPlayerId, toPlayerId, out reason))
            {
                return new RebindOutcome { Ok = false, ReasonZh = reason };
            }

            WorldProfileEntry from = CollectProfilesByPlayerId(doc, fromPlayerId)[0];
            WorldProfileEntry to = CollectProfilesByPlayerId(doc, toPlayerId)[0];

            // 原地清空再逐键拷（不替换目标字典对象引用；值全为 string ⇒ 拷贝即深拷）
            if (to.Data == null) to.Data = new Dictionary<string, string>(StringComparer.Ordinal);
            to.Data.Clear();
            int movedData = 0;
            if (from.Data != null)
            {
                foreach (KeyValuePair<string, string> kv in from.Data)
                {
                    to.Data[kv.Key] = kv.Value;
                    movedData++;
                }
            }
            if (to.Food == null) to.Food = new Dictionary<string, string>(StringComparer.Ordinal);
            to.Food.Clear();
            int movedFood = 0;
            if (from.Food != null)
            {
                foreach (KeyValuePair<string, string> kv in from.Food)
                {
                    to.Food[kv.Key] = kv.Value;
                    movedFood++;
                }
            }
            // 成长路线批 B1（2026-12-23，spec §2.3）：档案重绑追加拷 growth 子对象（键号：from.Growth → to.Growth）
            if (to.Growth == null) to.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
            to.Growth.Clear();
            int movedGrowth = 0;
            if (from.Growth != null)
            {
                foreach (KeyValuePair<string, string> kv in from.Growth)
                {
                    to.Growth[kv.Key] = kv.Value;
                    movedGrowth++;
                }
            }

            to.UpdatedUnix = nowUnix;
            doc.Profiles.Remove(from);
            doc.UpdatedUnix = nowUnix;

            bool unbound = bdoc != null
                && WorldIdentityRules.TryUnbind(bdoc, fromPlayerId, WorldIdentityRules.UnboundReasonRebind, nowUnix);

            return new RebindOutcome
            {
                Ok = true,
                ReasonZh = "",
                FromKey = from.Key ?? "",
                ToKey = to.Key ?? "",
                UnboundRecorded = unbound,
                MovedDataKeys = movedData,
                MovedFoodKeys = movedFood,
                MovedGrowthKeys = movedGrowth
            };
        }

        // ============================================================================================
        // 改绑目标行（§4.1.7）
        // ============================================================================================

        public static RebindTargetState EvaluateRebindTarget(WorldProfileEntry from, WorldProfileEntry candidate)
        {
            if (candidate == null) return RebindTargetState.NonEmpty;
            if (from == null) return IsEmptyProfile(candidate) ? RebindTargetState.Selectable : RebindTargetState.NonEmpty;
            if (ReferenceEquals(candidate, from) || string.Equals(candidate.PlayerId, from.PlayerId, StringComparison.Ordinal))
                return RebindTargetState.SamePlayerId;
            if (!IsEmptyProfile(candidate)) return RebindTargetState.NonEmpty;
            return RebindTargetState.Selectable;
        }

        public static string RebindTargetSuffixZh(RebindTargetState state)
        {
            if (state == RebindTargetState.Selectable) return RebindTargetSuffixSelectableZh;
            if (state == RebindTargetState.SamePlayerId) return RebindTargetSuffixSamePlayerZh;
            return RebindTargetSuffixNonEmptyZh;
        }

        /// <summary>
        /// 改绑弹窗候选列表单源：按 doc.Profiles 顺序列其他身份（不列源档自己；同 PlayerId 的重复档置灰）。
        /// 源档找不到 ⇒ 返回空表。
        /// </summary>
        public static List<RebindTargetRow> BuildRebindTargets(WorldProfileDocument doc, string fromPlayerId)
        {
            var rows = new List<RebindTargetRow>();
            if (doc == null || doc.Profiles == null || string.IsNullOrEmpty(fromPlayerId)) return rows;

            WorldProfileEntry from = null;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                if (string.Equals(e.PlayerId, fromPlayerId, StringComparison.Ordinal)) { from = e; break; }
            }
            if (from == null) return rows;

            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                if (ReferenceEquals(e, from)) continue;
                RebindTargetState state = EvaluateRebindTarget(from, e);
                SoulSaveData data = SoulSaveCodec.Decode(e.Data);
                rows.Add(new RebindTargetRow
                {
                    PlayerId = e.PlayerId ?? "",
                    State = state,
                    Title = RebindTargetTitleZh(e.DisplayName ?? "", e.PlayerId ?? "", TrustedLabelZh(e.Trusted),
                        LvTextZh(data.Level), RebindTargetSuffixZh(state))
                });
            }
            return rows;
        }
    }
}
