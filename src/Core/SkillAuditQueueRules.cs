using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // forge-audit（技能审核队列）核心规则层 —— 纯逻辑，零 Unity / BepInEx / Harmony / Valheim 引用，
    // 零 catch（Gate b 棘轮），离线 xUnit 直测。
    //
    // 职责（spec-forge-audit §4.1/§4.4/§4.5/§4.9）：
    //   1) 队列文档 codec（世界存档侧 audit_queue.json）：信封 {"version":1,"pending":[...],"reviewed":[...]}；
    //      PendingEntry = {def(完整 SkillDefV3), submitter_name, submitter_owner, submit_unix}；
    //      ReviewedRecord = {skill_id,name,submitter_name,submitter_owner,submit_unix,result,review_unix,
    //                        reviewer_name,reason,shared}（reviewed 只存元数据+名字快照，不存定义体）。
    //   2) 入队护栏：pending ≤ 100（满拒投）、重复 skill_id upsert 回 pending、空 submitter_owner/空 def fail-closed。
    //   3) 审核动作纯函数：ResolveAuditOwner（通过勾选定归属）、SharedCheckboxInitial（覆写批准勾选初始值）、
    //      Approve/Reject（产 reviewed 记录，不碰注册表输入）、reviewed ≤ 200 FIFO 淘汰。
    //   4) 列表整形：admin 全量 / 非 admin 仅本人（submitter_owner == 本人）；单包 ≤ MaxChunkBytes 超则截断。
    //   5) 搜索过滤（技能名/提交者包含匹配）+ unix 秒 → "MM-dd HH:mm" 格式化。
    //   6) 路径解析（口径照 SkillRegistryPaths：非绝对路径一律 null 拒写）。
    //
    // 结构保证（spec §4.1 理由 1）：pending 定义从不进注册表文件/清单/客机缓存/本地库，
    // 「待审不进池」是结构性保证（独立文件），非每消费点过滤——由 codec + 源码锁承担，不另设 5 处过滤。
    // ============================================================================================

    /// <summary>待审队列条目：完整定义体 + 提交者元数据（不信任客户端 owner 载荷，由服务器盖章后调用）。</summary>
    public sealed class AuditPendingEntry
    {
        public SkillDefV3 Def;
        public string SubmitterName = "";
        public string SubmitterOwner = "";
        public long SubmitUnix;
    }

    /// <summary>已审记录：只存元数据 + 名字快照，不存定义体（spec 决策 7：尺寸 ×200 条最坏 3.2MB，且详情卡只到元数据）。</summary>
    public sealed class AuditReviewedRecord
    {
        public string SkillId = "";
        public string Name = "";
        public string SubmitterName = "";
        public string SubmitterOwner = "";
        public long SubmitUnix;
        public string Result = "";   // ResultApproved | ResultRejected
        public long ReviewUnix;
        public string ReviewerName = "";
        public string Reason = "";
        public bool Shared;
    }

    /// <summary>审核队列文档（世界存档侧 audit_queue.json 的内存态）。</summary>
    public sealed class AuditQueueDocument
    {
        public int Version = SkillAuditQueueRules.FormatVersion;
        public List<AuditPendingEntry> Pending = new List<AuditPendingEntry>();
        public List<AuditReviewedRecord> Reviewed = new List<AuditReviewedRecord>();
    }

    /// <summary>列表行（元数据，不含定义体）：待审/已审两视图共用的整形结果。</summary>
    public sealed class AuditListItem
    {
        public bool IsReviewed;
        public string SkillId = "";
        public string Name = "";
        public string SubmitterName = "";
        public string SubmitterOwner = "";
        public long SubmitUnix;
        public string Result = "";
        public long ReviewUnix;
        public string ReviewerName = "";
        public string Reason = "";
        public bool Shared;
    }

    public static class SkillAuditQueueRules
    {
        /// <summary>世界存档侧队列文件名（与 custom_skills.json 同目录）。</summary>
        public const string AuditQueueFileName = "audit_queue.json";

        /// <summary>队列文档信封版本（与注册表 def_version 语义不同：这是「队列文件信封」版本）。</summary>
        public const int FormatVersion = 1;

        /// <summary>待审队列条数上限（满则投稿回执拒绝）。</summary>
        public const int MaxPending = 100;

        /// <summary>已审历史条数上限（FIFO 淘汰最旧）。</summary>
        public const int MaxReviewed = 200;

        /// <summary>审核结果枚举字面量（codec 与内存态共用一份真源）。</summary>
        public const string ResultApproved = "approved";
        public const string ResultRejected = "rejected";

        /// <summary>待审队列已满的人话回执。</summary>
        public const string QueueFullReason = "待审队列已满";

        /// <summary>
        /// reviewed 记录的「是否全服共享」字段名（JSON 键，spec §4.1）。
        /// 与 wuhun_id 哨兵 <see cref="SkillDefV3Wire.SharedWuhunId"/> 的值（'shared'）**不同值不同义**：
        /// 本键 = 「审核通过时勾了全服共享」的布尔旗，哨兵 = 「跨武魂共享」的 wuhun_id 哨兵值。
        /// 独立命名常量；**禁复用哨兵值作字段名**（会撞哨兵源码锁
        /// <c>SkillSharedForLockTests.Lock_SharedSentinelLiteral_SingleSource</c>，且混淆两个概念）。
        /// </summary>
        public const string SharedFieldKey = "is_shared";

        // ============================================================================================
        // 路径解析（口径照 SkillRegistryPaths：空/非绝对路径一律 null 拒写）
        // ============================================================================================

        /// <summary>
        /// 世界审核队列路径（纯字符串运算，不含原版 API）：传入原版
        /// <c>World.GetSaveDirectory(FileSource.Local, worldName)</c> 结果，追加 <c>DouluoDalu/audit_queue.json</c>。
        /// 空 / 非绝对路径一律返回 null（云端独占存档会拼出相对根，落盘写盘符根，必须拒绝）。
        /// </summary>
        public static string ResolveQueuePath(string worldSaveDirectory)
        {
            if (string.IsNullOrEmpty(worldSaveDirectory)) return null;
            if (!IsAbsolutePath(worldSaveDirectory)) return null;
            return Combine(worldSaveDirectory, SkillRegistryPaths.FolderName, AuditQueueFileName);
        }

        /// <summary>队列损坏备份路径（<c>.bak</c> 后缀，口径照 SkillRegistryPaths.CorruptBackupSuffix）。</summary>
        public static string ResolveQueueBackupPath(string queuePath)
        {
            return string.IsNullOrEmpty(queuePath) ? null : queuePath + SkillRegistryPaths.CorruptBackupSuffix;
        }

        private static bool IsAbsolutePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path[0] == '/' || path[0] == '\\') return true;                                   // Unix 绝对路径
            if (path.Length >= 3 && path[1] == ':' && (path[2] == '/' || path[2] == '\\')) return true; // Windows 盘符绝对路径
            return false;
        }

        private static string Combine(string a, string b, string c)
        {
            string sep = (a.EndsWith("/", StringComparison.Ordinal) || a.EndsWith("\\", StringComparison.Ordinal)) ? "" : "/";
            return a + sep + b + "/" + c;
        }

        // ============================================================================================
        // codec
        // ============================================================================================

        public static string Serialize(AuditQueueDocument doc)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"version\":").Append(FormatVersion.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"pending\":[");
            bool first = true;
            if (doc != null && doc.Pending != null)
            {
                for (int i = 0; i < doc.Pending.Count; i++)
                {
                    var e = doc.Pending[i];
                    if (e == null || e.Def == null) continue;   // 跳空条目（与注册表文档 codec 同口径）
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(SerializePending(e));
                }
            }
            sb.Append("],\"reviewed\":[");
            first = true;
            if (doc != null && doc.Reviewed != null)
            {
                for (int i = 0; i < doc.Reviewed.Count; i++)
                {
                    var r = doc.Reviewed[i];
                    if (r == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(SerializeReviewed(r));
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string SerializePending(AuditPendingEntry e)
        {
            var pairs = new List<KeyValuePair<string, string>>(4);
            pairs.Add(new KeyValuePair<string, string>("def", SkillDefV3Json.Serialize(e.Def)));
            pairs.Add(new KeyValuePair<string, string>("submitter_name", MiniJson.Str(e.SubmitterName)));
            pairs.Add(new KeyValuePair<string, string>("submitter_owner", MiniJson.Str(e.SubmitterOwner)));
            pairs.Add(new KeyValuePair<string, string>("submit_unix", e.SubmitUnix.ToString(CultureInfo.InvariantCulture)));
            return MiniJson.WriteObject(pairs);
        }

        private static string SerializeReviewed(AuditReviewedRecord r)
        {
            var pairs = new List<KeyValuePair<string, string>>(10);
            pairs.Add(new KeyValuePair<string, string>("name", MiniJson.Str(r.Name)));
            pairs.Add(new KeyValuePair<string, string>("reason", MiniJson.Str(r.Reason)));
            pairs.Add(new KeyValuePair<string, string>("result", MiniJson.Str(r.Result)));
            pairs.Add(new KeyValuePair<string, string>("review_unix", r.ReviewUnix.ToString(CultureInfo.InvariantCulture)));
            pairs.Add(new KeyValuePair<string, string>("reviewer_name", MiniJson.Str(r.ReviewerName)));
            pairs.Add(new KeyValuePair<string, string>(SharedFieldKey, r.Shared ? "true" : "false"));
            pairs.Add(new KeyValuePair<string, string>("skill_id", MiniJson.Str(r.SkillId)));
            pairs.Add(new KeyValuePair<string, string>("submit_unix", r.SubmitUnix.ToString(CultureInfo.InvariantCulture)));
            pairs.Add(new KeyValuePair<string, string>("submitter_name", MiniJson.Str(r.SubmitterName)));
            pairs.Add(new KeyValuePair<string, string>("submitter_owner", MiniJson.Str(r.SubmitterOwner)));
            return MiniJson.WriteObject(pairs);
        }

        /// <summary>
        /// 解析队列文档；未知顶层键/条目内未知键一律跳过（旧库/未来键都读得动），
        /// 坏件（JSON 语法错/结尾多余内容/定义解析失败）拒绝，版本高于 <see cref="FormatVersion"/> 拒绝。
        /// 空文件内容（null）拒绝；<c>{}</c>（缺 version/pending/reviewed）解析为空队列。
        /// </summary>
        public static bool TryParse(string json, out AuditQueueDocument doc, out string error)
        {
            doc = null;
            error = null;
            if (json == null)
            {
                error = "审核队列 JSON 输入为空";
                return false;
            }

            var r = new MiniJsonReader(json);
            var result = new AuditQueueDocument();
            result.Version = 0;

            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;

                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }

                if (key == "version")
                {
                    if (!r.ReadInt(out int ver)) { error = r.Error; return false; }
                    result.Version = ver;
                }
                else if (key == "pending")
                {
                    if (!ReadPendingArray(r, result.Pending, out error)) return false;
                }
                else if (key == "reviewed")
                {
                    if (!ReadReviewedArray(r, result.Reviewed, out error)) return false;
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }

            r.SkipWs();
            if (r.Pos < r.Length)
            {
                error = "审核队列 JSON 结尾有多余内容";
                return false;
            }

            if (result.Version > FormatVersion)
            {
                error = "审核队列版本 " + result.Version.ToString(CultureInfo.InvariantCulture)
                        + " 高于当前支持版本 " + FormatVersion.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (result.Version <= 0) result.Version = FormatVersion;   // 缺 version 视为当前版本（与注册表 codec 同口径）

            doc = result;
            return true;
        }

        private static bool ReadPendingArray(MiniJsonReader r, List<AuditPendingEntry> list, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error; return false; }
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (list.Count > 0 && !r.Expect(',')) { error = r.Error; return false; }

                string raw;
                if (!r.ReadRawValue(out raw)) { error = r.Error; return false; }
                AuditPendingEntry e;
                if (!TryParsePending(raw, out e, out error)) return false;
                list.Add(e);
            }
        }

        private static bool TryParsePending(string raw, out AuditPendingEntry e, out string error)
        {
            e = null;
            error = null;
            var r = new MiniJsonReader(raw);
            var entry = new AuditPendingEntry();

            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;

                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }

                if (key == "def")
                {
                    string defRaw;
                    if (!r.ReadRawValue(out defRaw)) { error = r.Error; return false; }
                    SkillDefV3 def;
                    string derr;
                    if (!SkillDefV3Json.TryDeserialize(defRaw, out def, out derr))
                    {
                        error = "技能定义解析失败：" + derr;
                        return false;
                    }
                    entry.Def = def;
                }
                else if (key == "submitter_name")
                {
                    if (!r.ReadString(out entry.SubmitterName)) { error = r.Error; return false; }
                }
                else if (key == "submitter_owner")
                {
                    if (!r.ReadString(out entry.SubmitterOwner)) { error = r.Error; return false; }
                }
                else if (key == "submit_unix")
                {
                    if (!r.ReadLong(out entry.SubmitUnix)) { error = r.Error; return false; }
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }
            e = entry;
            return true;
        }

        private static bool ReadReviewedArray(MiniJsonReader r, List<AuditReviewedRecord> list, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error; return false; }
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (list.Count > 0 && !r.Expect(',')) { error = r.Error; return false; }

                string raw;
                if (!r.ReadRawValue(out raw)) { error = r.Error; return false; }
                AuditReviewedRecord rec;
                if (!TryParseReviewed(raw, out rec, out error)) return false;
                list.Add(rec);
            }
        }

        private static bool TryParseReviewed(string raw, out AuditReviewedRecord rec, out string error)
        {
            rec = null;
            error = null;
            var r = new MiniJsonReader(raw);
            var record = new AuditReviewedRecord();

            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;

                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }

                if (key == "skill_id")
                {
                    if (!r.ReadString(out record.SkillId)) { error = r.Error; return false; }
                }
                else if (key == "name")
                {
                    if (!r.ReadString(out record.Name)) { error = r.Error; return false; }
                }
                else if (key == "submitter_name")
                {
                    if (!r.ReadString(out record.SubmitterName)) { error = r.Error; return false; }
                }
                else if (key == "submitter_owner")
                {
                    if (!r.ReadString(out record.SubmitterOwner)) { error = r.Error; return false; }
                }
                else if (key == "submit_unix")
                {
                    if (!r.ReadLong(out record.SubmitUnix)) { error = r.Error; return false; }
                }
                else if (key == "result")
                {
                    if (!r.ReadString(out record.Result)) { error = r.Error; return false; }
                }
                else if (key == "review_unix")
                {
                    if (!r.ReadLong(out record.ReviewUnix)) { error = r.Error; return false; }
                }
                else if (key == "reviewer_name")
                {
                    if (!r.ReadString(out record.ReviewerName)) { error = r.Error; return false; }
                }
                else if (key == "reason")
                {
                    if (!r.ReadString(out record.Reason)) { error = r.Error; return false; }
                }
                else if (key == SharedFieldKey)
                {
                    if (!r.ReadBool(out record.Shared)) { error = r.Error; return false; }
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }
            rec = record;
            return true;
        }

        // ============================================================================================
        // 入队护栏
        // ============================================================================================

        /// <summary>
        /// 入队（fail-closed）：
        ///   · 空 def / 空 skill_id / 空 submitter_owner → 拒绝（返回错误，不写）；
        ///   · 重复 skill_id → upsert 回 pending（替换原条目，不增计数）；
        ///   · 满 <see cref="MaxPending"/> 且为新 id → 拒绝（人话「待审队列已满」）。
        /// 成功时写 <paramref name="doc"/> 的 Pending。
        /// </summary>
        public static bool TryEnqueue(AuditQueueDocument doc, SkillDefV3 def, string submitterName, string submitterOwner, long submitUnix, out string error)
        {
            error = null;
            if (doc == null) { error = "审核队列文档为空"; return false; }
            if (def == null || string.IsNullOrEmpty(def.SkillId)) { error = "待审定义为空"; return false; }
            if (string.IsNullOrEmpty(submitterOwner)) { error = "提交者归属为空"; return false; }

            if (doc.Pending == null) doc.Pending = new List<AuditPendingEntry>();

            string skillId = def.SkillId;
            for (int i = 0; i < doc.Pending.Count; i++)
            {
                var e = doc.Pending[i];
                if (e != null && e.Def != null && string.Equals(e.Def.SkillId, skillId, StringComparison.Ordinal))
                {
                    e.Def = def;
                    e.SubmitterName = submitterName ?? "";
                    e.SubmitterOwner = submitterOwner;
                    e.SubmitUnix = submitUnix;
                    return true;
                }
            }

            if (doc.Pending.Count >= MaxPending) { error = QueueFullReason; return false; }

            doc.Pending.Add(new AuditPendingEntry
            {
                Def = def,
                SubmitterName = submitterName ?? "",
                SubmitterOwner = submitterOwner,
                SubmitUnix = submitUnix,
            });
            return true;
        }

        // ============================================================================================
        // 审核动作纯函数（本层只产结果/记录，不碰任何注册表输入）
        // ============================================================================================

        /// <summary>
        /// 通过审核时的归属覆盖（服务器权威）：勾「全服共享」⇒ OwnerId=""；不勾 ⇒ OwnerId=提交者角色 ID。
        /// 不信任任何客户端载荷——submitter_owner 来自队列记录（服务器盖章）。
        /// </summary>
        public static string ResolveAuditOwner(AuditPendingEntry pending, bool sharedCheckbox)
        {
            if (sharedCheckbox) return "";
            return pending != null ? pending.SubmitterOwner : "";
        }

        /// <summary>
        /// 覆写批准勾选框初始值（spec §4.5 坑 8）：现注册表 owner 空（已共享）⇒ 默认勾 true；
        /// 非空（个人专属）⇒ 默认不勾 false。防服主习惯性不勾把已共享技能静默收窄。
        /// </summary>
        public static bool SharedCheckboxInitial(string existingRegistryOwner)
        {
            return string.IsNullOrEmpty(existingRegistryOwner);
        }

        /// <summary>
        /// 通过 → 产 reviewed(approved) 记录（review_unix 必非空：调用方传入 >0 的 unix 秒）。
        /// owner 归属由 <see cref="ResolveAuditOwner"/> 单独产出，本函数只记 shared 旗 + 元数据。
        /// </summary>
        public static AuditReviewedRecord Approve(AuditPendingEntry pending, string reviewerName, long reviewUnix, bool shared)
        {
            var record = CopyMetadata(pending);
            record.Result = ResultApproved;
            record.ReviewUnix = reviewUnix;
            record.ReviewerName = reviewerName ?? "";
            record.Reason = "";
            record.Shared = shared;
            return record;
        }

        /// <summary>
        /// 拒绝 → 产 reviewed(rejected) 记录（不碰注册表；owner 无意义）。reason 存拒绝原因（可为空串）。
        /// </summary>
        public static AuditReviewedRecord Reject(AuditPendingEntry pending, string reviewerName, long reviewUnix, string reason)
        {
            var record = CopyMetadata(pending);
            record.Result = ResultRejected;
            record.ReviewUnix = reviewUnix;
            record.ReviewerName = reviewerName ?? "";
            record.Reason = reason ?? "";
            record.Shared = false;
            return record;
        }

        private static AuditReviewedRecord CopyMetadata(AuditPendingEntry pending)
        {
            var record = new AuditReviewedRecord();
            if (pending != null)
            {
                record.SkillId = pending.Def != null ? pending.Def.SkillId : "";
                record.Name = pending.Def != null ? pending.Def.Name : "";
                record.SubmitterName = pending.SubmitterName;
                record.SubmitterOwner = pending.SubmitterOwner;
                record.SubmitUnix = pending.SubmitUnix;
            }
            return record;
        }

        /// <summary>按 skill_id 移除待审条目（批准/拒绝成功后收口；无匹配为 no-op）。</summary>
        public static void RemovePending(AuditQueueDocument doc, string skillId)
        {
            if (doc == null || doc.Pending == null || string.IsNullOrEmpty(skillId)) return;
            doc.Pending.RemoveAll(e => e != null && e.Def != null
                && string.Equals(e.Def.SkillId, skillId, StringComparison.Ordinal));
        }

        /// <summary>追加已审记录并 FIFO 淘汰最旧（reviewed ≤ <see cref="MaxReviewed"/>）。</summary>
        public static void AppendReviewed(AuditQueueDocument doc, AuditReviewedRecord record)
        {
            if (doc == null || record == null) return;
            if (doc.Reviewed == null) doc.Reviewed = new List<AuditReviewedRecord>();
            doc.Reviewed.Add(record);
            while (doc.Reviewed.Count > MaxReviewed) doc.Reviewed.RemoveAt(0);
        }

        // ============================================================================================
        // 列表整形 / 可见性过滤 / 搜索 / 时间格式化
        // ============================================================================================

        /// <summary>
        /// 可见列表（admin 全量；非 admin 仅本人 submitter_owner == viewerOwner）。待审在前、已审在后。
        /// 返回的是元数据副本（<see cref="AuditListItem"/>，不含定义体）。
        /// </summary>
        public static List<AuditListItem> FilterVisible(AuditQueueDocument doc, bool isAdmin, string viewerOwner)
        {
            var list = new List<AuditListItem>();
            if (doc == null) return list;

            string viewer = viewerOwner ?? "";
            if (doc.Pending != null)
            {
                for (int i = 0; i < doc.Pending.Count; i++)
                {
                    var p = doc.Pending[i];
                    if (p == null) continue;
                    if (!isAdmin && !string.Equals(p.SubmitterOwner ?? "", viewer, StringComparison.Ordinal)) continue;
                    list.Add(PendingItem(p));
                }
            }
            if (doc.Reviewed != null)
            {
                for (int i = 0; i < doc.Reviewed.Count; i++)
                {
                    var rec = doc.Reviewed[i];
                    if (rec == null) continue;
                    if (!isAdmin && !string.Equals(rec.SubmitterOwner ?? "", viewer, StringComparison.Ordinal)) continue;
                    list.Add(ReviewedItem(rec));
                }
            }
            return list;
        }

        private static AuditListItem PendingItem(AuditPendingEntry p)
        {
            var item = new AuditListItem { IsReviewed = false };
            item.SkillId = p.Def != null ? p.Def.SkillId : "";
            item.Name = p.Def != null ? p.Def.Name : "";
            item.SubmitterName = p.SubmitterName;
            item.SubmitterOwner = p.SubmitterOwner;
            item.SubmitUnix = p.SubmitUnix;
            return item;
        }

        private static AuditListItem ReviewedItem(AuditReviewedRecord r)
        {
            var item = new AuditListItem { IsReviewed = true };
            item.SkillId = r.SkillId;
            item.Name = r.Name;
            item.SubmitterName = r.SubmitterName;
            item.SubmitterOwner = r.SubmitterOwner;
            item.SubmitUnix = r.SubmitUnix;
            item.Result = r.Result;
            item.ReviewUnix = r.ReviewUnix;
            item.ReviewerName = r.ReviewerName;
            item.Reason = r.Reason;
            item.Shared = r.Shared;
            return item;
        }

        /// <summary>
        /// 列表条目 → 元数据 JSON 数组（按 <see cref="SkillRegistryLimits.MaxChunkBytes"/> 上限逐条填充，
        /// 超则截断并置 <paramref name="truncated"/> = true；输出 UTF-8 字节数 ≤ maxBytes）。
        /// </summary>
        public static string SerializeItemsTruncated(IReadOnlyList<AuditListItem> items, int maxBytes, out bool truncated)
        {
            truncated = false;
            int cap = maxBytes > 0 ? maxBytes : SkillRegistryLimits.MaxChunkBytes;
            var sb = new StringBuilder();
            sb.Append('[');
            int byteCount = 1;   // '['
            bool first = true;
            int n = items != null ? items.Count : 0;
            for (int i = 0; i < n; i++)
            {
                string itemJson = SerializeListItem(items[i]);
                int itemBytes = Encoding.UTF8.GetByteCount(itemJson);
                int sepBytes = first ? 0 : 1;
                if (byteCount + sepBytes + itemBytes + 1 > cap)   // +1 = 结尾 ']'
                {
                    truncated = true;
                    break;
                }
                if (!first) { sb.Append(','); byteCount += 1; }
                sb.Append(itemJson);
                byteCount += itemBytes;
                first = false;
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string SerializeListItem(AuditListItem item)
        {
            var pairs = new List<KeyValuePair<string, string>>(item != null && item.IsReviewed ? 11 : 6);
            pairs.Add(new KeyValuePair<string, string>("is_reviewed", item != null && item.IsReviewed ? "true" : "false"));
            pairs.Add(new KeyValuePair<string, string>("skill_id", MiniJson.Str(item != null ? item.SkillId : "")));
            pairs.Add(new KeyValuePair<string, string>("name", MiniJson.Str(item != null ? item.Name : "")));
            pairs.Add(new KeyValuePair<string, string>("submitter_name", MiniJson.Str(item != null ? item.SubmitterName : "")));
            pairs.Add(new KeyValuePair<string, string>("submitter_owner", MiniJson.Str(item != null ? item.SubmitterOwner : "")));
            pairs.Add(new KeyValuePair<string, string>("submit_unix", (item != null ? item.SubmitUnix : 0L).ToString(CultureInfo.InvariantCulture)));
            if (item != null && item.IsReviewed)
            {
                pairs.Add(new KeyValuePair<string, string>("result", MiniJson.Str(item.Result)));
                pairs.Add(new KeyValuePair<string, string>("review_unix", item.ReviewUnix.ToString(CultureInfo.InvariantCulture)));
                pairs.Add(new KeyValuePair<string, string>("reviewer_name", MiniJson.Str(item.ReviewerName)));
                pairs.Add(new KeyValuePair<string, string>("reason", MiniJson.Str(item.Reason)));
                pairs.Add(new KeyValuePair<string, string>(SharedFieldKey, item.Shared ? "true" : "false"));
            }
            return MiniJson.WriteObject(pairs);
        }

        // ============================================================================================
        // 列表/详情元数据解析（客机管理员 UI 层消费；<see cref="SerializeItemsTruncated"/> 与
        // SkillAuditQueueRuntime.BuildDetailMetadata 的逆操作。纯函数，零 catch，离线直测。）
        // ============================================================================================

        /// <summary>
        /// 解析列表回执 JSON（数组）为元数据副本。未知键/坏条目跳过（与 codec 跳空/坏条目同口径，不整包拒）；
        /// 顶层坏 JSON / 结尾多余内容拒绝。空数组合法（无条目）。
        /// </summary>
        public static bool TryParseItems(string json, out List<AuditListItem> items, out string error)
        {
            items = new List<AuditListItem>();
            error = null;
            if (json == null) { error = "列表 JSON 为空"; return false; }

            var r = new MiniJsonReader(json);
            r.SkipWs();
            if (!r.Expect('[')) { error = r.Error ?? "列表 JSON 不是数组"; return false; }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;

                string raw;
                if (!r.ReadRawValue(out raw)) { error = r.Error; return false; }
                AuditListItem item;
                string existingOwner;
                if (TryParseItemObject(raw, out item, out existingOwner, out _)) items.Add(item);
            }

            r.SkipWs();
            if (r.Pos < r.Length) { error = "列表 JSON 结尾有多余内容"; return false; }
            return true;
        }

        /// <summary>
        /// 解析详情元数据回执 JSON（单对象）。待审条目含 <c>existing_owner</c>（覆写批准勾选初始值，§4.5 坑 8）；
        /// 已审条目含 result/review_unix/reason/shared。坏 JSON 拒绝。
        /// </summary>
        public static bool TryParseDetailMetadata(string json, out AuditListItem item, out string existingOwner, out string error)
        {
            item = null;
            existingOwner = "";
            error = null;
            if (json == null) { error = "详情元数据 JSON 为空"; return false; }
            AuditListItem parsed;
            string owner;
            if (!TryParseItemObject(json, out parsed, out owner, out error)) return false;
            item = parsed;
            existingOwner = owner;
            return true;
        }

        /// <summary>解析单个条目对象（列表行与详情元数据共用；未知键跳过）。</summary>
        private static bool TryParseItemObject(string raw, out AuditListItem item, out string existingOwner, out string error)
        {
            item = new AuditListItem();
            existingOwner = "";
            error = null;
            var r = new MiniJsonReader(raw);
            r.SkipWs();
            if (!r.Expect('{')) { error = r.Error; return false; }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;

                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }

                if (key == "is_reviewed") { if (!r.ReadBool(out item.IsReviewed)) { error = r.Error; return false; } }
                else if (key == "skill_id") { if (!r.ReadString(out item.SkillId)) { error = r.Error; return false; } }
                else if (key == "name") { if (!r.ReadString(out item.Name)) { error = r.Error; return false; } }
                else if (key == "submitter_name") { if (!r.ReadString(out item.SubmitterName)) { error = r.Error; return false; } }
                else if (key == "submitter_owner") { if (!r.ReadString(out item.SubmitterOwner)) { error = r.Error; return false; } }
                else if (key == "submit_unix") { if (!r.ReadLong(out item.SubmitUnix)) { error = r.Error; return false; } }
                else if (key == "result") { if (!r.ReadString(out item.Result)) { error = r.Error; return false; } }
                else if (key == "review_unix") { if (!r.ReadLong(out item.ReviewUnix)) { error = r.Error; return false; } }
                else if (key == "reviewer_name") { if (!r.ReadString(out item.ReviewerName)) { error = r.Error; return false; } }
                else if (key == "reason") { if (!r.ReadString(out item.Reason)) { error = r.Error; return false; } }
                else if (key == SharedFieldKey) { if (!r.ReadBool(out item.Shared)) { error = r.Error; return false; } }
                else if (key == "existing_owner") { if (!r.ReadString(out existingOwner)) { error = r.Error; return false; } }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
        }

        /// <summary>搜索过滤：技能名 / 提交者 包含匹配（空查询命中全部）。</summary>
        public static bool MatchFilter(AuditListItem item, string query)
        {
            if (string.IsNullOrEmpty(query)) return true;
            if (item == null) return false;
            string q = query;
            return Contains(item.Name, q) || Contains(item.SubmitterName, q);
        }

        private static bool Contains(string haystack, string needle)
        {
            if (haystack == null || needle == null) return false;
            return haystack.IndexOf(needle, StringComparison.Ordinal) >= 0;
        }

        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>unix 秒 → "MM-dd HH:mm"（UTC 口径，确定性；宿主如需本地时区可在调用层加偏移）。</summary>
        public static string FormatUnixTime(long unixSeconds)
        {
            DateTime utc = UnixEpochUtc.AddSeconds(unixSeconds);
            return utc.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
