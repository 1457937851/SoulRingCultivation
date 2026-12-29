using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // A06-a（服主远程管理队友 · 阶段2 · 协议层纯核心）：四类报文的版本化 line 载荷编解码。
    //
    // 为什么必须是「主机发指令 → 目标客户端本机执行 → 回执 → 主机记审计」：
    //   队友的武魂/魂环/魂技存在队友自己电脑的角色存档 .fch（Player.m_customData），不进 ZDO、
    //   不发网络包，主机手里根本没有这份数据 ⇒ 只能请目标客户端自己执行（与 G3 他人传送同构）。
    //
    // 本文件只做纯编解码/校验（零 Unity / 零 IO / 零 RPC 注册），宿主层（A06-b）负责把它装进
    // ZPackage：首字段写 kind（int，照 DdSkillRegistrySubmit 的 kind 分派范式），第二字段写本文件
    // 产出的 line 载荷字符串。未知 kind / 未知 op / 段数不对 / 数值不合法一律 fail-closed 拒收
    // （TryParse 返回 false，绝不抛异常、绝不产出「看起来合法」的默认值）。
    //
    // 四类报文（kind 常量见下；载荷头 = 版本号，头不认即拒）：
    //   50 指令请求 ddaop1   ：房主 → 目标客机（op + 参数 + requestId + confirmed）
    //   51 执行回执 ddarpt1  ：目标客机 → 房主（requestId + ok + errorCode + 执行后状态 + saved）
    //   52 快照查询 ddaqry1  ：房主 → 目标客机（requestId）
    //   53 状态快照 ddasnap1 ：目标客机 → 房主（requestId + 武魂/等级/魂环/已学魂技/冷却概要）
    //
    // op 码与白名单/不可逆分类/审计词映射的单源在 AdminRemoteRules.cs 的 AdminRemoteOps。
    // ============================================================================================
    public static class AdminRemoteProtocol
    {
        // ---------- kind（ZPackage 首字段；每 RPC 独立命名空间，避开 DdSkillRegistrySubmit 的 40/42/43） ----------

        public const int KindOpRequest = 50;
        public const int KindOpReceipt = 51;
        public const int KindQueryRequest = 52;
        public const int KindQuerySnapshot = 53;

        // ---------- 载荷版本头（头不认即整包丢弃，不猜旧/新布局） ----------

        public const string RequestHeader = "ddaop1";
        public const string ReceiptHeader = "ddarpt1";
        public const string QueryHeader = "ddaqry1";
        public const string SnapshotHeader = "ddasnap1";

        // ---------- 字段长度上限（防撑爆单包；超限在序列化侧拒、在解析侧拒） ----------

        /// <summary>单文本字段上限（武魂 id / 词缀等短标识）。</summary>
        public const int MaxTextLength = 64;

        /// <summary>技能名/移除查询上限。</summary>
        public const int MaxQueryLength = 128;

        /// <summary>快照里已学魂技 CSV 上限（SoulSaveCodec.EncodeSkills 文本；12 槽也远小于该值）。</summary>
        public const int MaxSkillCsvLength = 4096;

        /// <summary>快照里冷却概要文本上限（与格式生成器共用同一上限）。</summary>
        public const int MaxCooldownSummaryLength = 128;

        /// <summary>回执 detail 人话上限（超限截断，不拒收——人话只是补充说明）。</summary>
        public const int MaxReceiptDetailLength = 200;

        /// <summary>clear_skills_all 无参数占位段（固定 "-"，防空字段歧义）。</summary>
        public const string NoParamPlaceholder = "-";

        private const char FieldSeparator = '\t';

        // ---------- kind 工具 ----------

        public static bool IsKnownKind(int kind)
        {
            return kind == KindOpRequest || kind == KindOpReceipt
                || kind == KindQueryRequest || kind == KindQuerySnapshot;
        }

        public static string KindName(int kind)
        {
            if (kind == KindOpRequest) return "指令请求";
            if (kind == KindOpReceipt) return "执行回执";
            if (kind == KindQueryRequest) return "快照查询";
            if (kind == KindQuerySnapshot) return "状态快照";
            return "未知kind(" + kind.ToString(CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>kind 分派校验（b 单宿主层收包第一关：未知 kind 可丢弃/回失败，不崩不猜）。</summary>
        public static bool TryResolveKind(int kind, out AdminRemoteErrorCode errorCode, out string error)
        {
            if (IsKnownKind(kind))
            {
                errorCode = AdminRemoteErrorCode.None;
                error = null;
                return true;
            }
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = "未知报文 kind：" + kind.ToString(CultureInfo.InvariantCulture);
            return false;
        }

        /// <summary>
        /// A06-b：从（可能校验失败的）指令载荷里尽力取出 requestId —— 目标端解析失败也要诚实回失败回执时用。
        /// 只有载荷头 = ddaop1 且第 2 段是正整数才返回 true；其余一律 false（调用方丢弃不回执、不猜）。
        /// 纯函数，不做其余字段校验（校验单源仍是 TryParseRequest）。
        /// </summary>
        public static bool TryPeekRequestId(string payload, out long requestId)
        {
            requestId = 0L;
            if (string.IsNullOrEmpty(payload)) return false;
            string[] parts = payload.Split(FieldSeparator);
            if (parts.Length < 2) return false;
            if (!string.Equals(parts[0], RequestHeader, StringComparison.Ordinal)) return false;
            long id;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id) || id <= 0L) return false;
            requestId = id;
            return true;
        }

        // ============================================================================================
        // 指令请求（ddaop1）
        //   公共头：ddaop1 \t requestId \t opCode \t confirmed(0/1)
        //   逐 op 尾段（段数固定，多一段少一段都拒）：
        //     switch_soul(1)       \t wuhunId
        //     add_ring(2)          \t year
        //     learn_random(3)      \t count \t forceType（空串=自动 / active / passive）
        //     learn_byname(4)      \t skillName
        //     clear_skills_all(5)  \t "-"（无参数占位）
        //     clear_skill_one(6)   \t query（SkillId 优先，显示名回落）
        //     grant_xp(8)          \t xpAmount（正整数，域 [AdminPanelRules.MinGrantXp..MaxGrantXp]）
        // ============================================================================================

        /// <summary>
        /// 指令请求序列化。参数非法 / op 未知或不在远程白名单 / requestId ≤ 0 ⇒ false + 中文 error（不发包）。
        /// 确认缺失不在这里拦（那是 AdminRemoteRules 的准入闸职责，协议层保证字段完整可读）。
        /// </summary>
        public static bool TrySerializeRequest(AdminRemoteOpRequest req, out string payload, out string error)
        {
            payload = null;
            error = null;
            AdminRemoteErrorCode code;
            if (!ValidateRequest(req, out code, out error)) return false;

            var sb = new StringBuilder(64);
            sb.Append(RequestHeader).Append(FieldSeparator)
              .Append(req.RequestId.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(req.OpCode.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(req.Confirmed ? "1" : "0");

            switch (req.OpCode)
            {
                case AdminRemoteOps.OpSwitchSoul:
                    sb.Append(FieldSeparator).Append(SanitizeField(req.WuhunId));
                    break;
                case AdminRemoteOps.OpAddRing:
                    sb.Append(FieldSeparator).Append(req.Year.ToString(CultureInfo.InvariantCulture));
                    break;
                case AdminRemoteOps.OpLearnSkillsRandom:
                    sb.Append(FieldSeparator).Append(req.Count.ToString(CultureInfo.InvariantCulture))
                      .Append(FieldSeparator).Append(SanitizeField(req.ForceType));
                    break;
                case AdminRemoteOps.OpLearnSkillsByName:
                    sb.Append(FieldSeparator).Append(SanitizeField(req.SkillName));
                    break;
                case AdminRemoteOps.OpClearSkillsAll:
                    sb.Append(FieldSeparator).Append(NoParamPlaceholder);
                    break;
                case AdminRemoteOps.OpClearSkillOne:
                    sb.Append(FieldSeparator).Append(SanitizeField(req.SkillQuery));
                    break;
                case AdminRemoteOps.OpGrantXp:
                    sb.Append(FieldSeparator).Append(req.XpAmount.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    error = "操作不在远程白名单：" + req.OpCode.ToString(CultureInfo.InvariantCulture);
                    return false;
            }
            payload = sb.ToString();
            return true;
        }

        /// <summary>
        /// 指令请求解析（fail-closed）：空包 / 头不认 / 段数不符 / requestId 非法 / op 未知或不在白名单 /
        /// 确认标志非 0|1 / 参数非法 ⇒ false + errorCode + 中文 error（调用方整包丢弃，不执行、不猜）。
        /// </summary>
        public static bool TryParseRequest(string payload, out AdminRemoteOpRequest req,
            out AdminRemoteErrorCode errorCode, out string error)
        {
            req = null;
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (string.IsNullOrEmpty(payload))
            {
                error = "指令载荷为空";
                return false;
            }
            string[] parts = payload.Split(FieldSeparator);
            if (parts.Length < 4)
            {
                error = "指令载荷段数不足（至少 4 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], RequestHeader, StringComparison.Ordinal))
            {
                error = "指令载荷版本不识别：" + parts[0];
                return false;
            }
            long requestId;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out requestId) || requestId <= 0L)
            {
                error = "指令请求 id 非法：" + parts[1];
                return false;
            }
            int opCode;
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out opCode))
            {
                error = "指令操作码非法：" + parts[2];
                return false;
            }
            if (!AdminRemoteOps.IsKnown(opCode))
            {
                errorCode = AdminRemoteErrorCode.UnknownOp;
                error = "未知操作码：" + opCode.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (!AdminRemoteOps.IsRemoteAllowed(opCode))
            {
                errorCode = AdminRemoteErrorCode.OpNotAllowed;
                error = "操作不在远程白名单：" + AdminRemoteOps.Describe(opCode);
                return false;
            }
            bool confirmed;
            if (!TryParseFlag(parts[3], out confirmed))
            {
                error = "确认标志非法（必须是 0 或 1）：" + parts[3];
                return false;
            }

            var r = new AdminRemoteOpRequest
            {
                RequestId = requestId,
                OpCode = opCode,
                Confirmed = confirmed
            };
            switch (opCode)
            {
                case AdminRemoteOps.OpSwitchSoul:
                    if (parts.Length != 5) { error = "switch_soul 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    r.WuhunId = SanitizeField(parts[4]);
                    break;
                case AdminRemoteOps.OpAddRing:
                    if (parts.Length != 5) { error = "add_ring 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    int year;
                    if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out year))
                    {
                        error = "add_ring 年份不是整数：" + parts[4];
                        return false;
                    }
                    r.Year = year;
                    break;
                case AdminRemoteOps.OpLearnSkillsRandom:
                    if (parts.Length != 6) { error = "learn_skills_random 段数不符（期望 6，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    int count;
                    if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                    {
                        error = "learn_skills_random 数量不是整数：" + parts[4];
                        return false;
                    }
                    r.Count = count;
                    r.ForceType = SanitizeField(parts[5]);
                    break;
                case AdminRemoteOps.OpLearnSkillsByName:
                    if (parts.Length != 5) { error = "learn_skills_byname 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    r.SkillName = SanitizeField(parts[4]);
                    break;
                case AdminRemoteOps.OpClearSkillsAll:
                    if (parts.Length != 5) { error = "clear_skills_all 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    if (!string.Equals(parts[4], NoParamPlaceholder, StringComparison.Ordinal))
                    {
                        error = "clear_skills_all 无参数，占位段必须为 " + NoParamPlaceholder;
                        return false;
                    }
                    break;
                case AdminRemoteOps.OpClearSkillOne:
                    if (parts.Length != 5) { error = "clear_skill_one 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    r.SkillQuery = SanitizeField(parts[4]);
                    break;
                case AdminRemoteOps.OpGrantXp:
                    if (parts.Length != 5) { error = "grant_xp 段数不符（期望 5，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    int xpAmount;
                    if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out xpAmount))
                    {
                        error = "grant_xp 经验值不是整数：" + parts[4];
                        return false;
                    }
                    r.XpAmount = xpAmount;
                    break;
                default:
                    errorCode = AdminRemoteErrorCode.OpNotAllowed;
                    error = "操作不在远程白名单：" + AdminRemoteOps.Describe(opCode);
                    return false;
            }
            if (!ValidateRequest(r, out errorCode, out error)) return false;
            req = r;
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        /// <summary>
        /// 指令请求逐 op 参数校验（纯函数，序列化与解析共用同一真源）。
        /// 失败时 errorCode = UnknownOp / OpNotAllowed / InvalidParam。
        /// </summary>
        public static bool ValidateRequest(AdminRemoteOpRequest req, out AdminRemoteErrorCode errorCode, out string error)
        {
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (req == null)
            {
                error = "指令请求为空";
                return false;
            }
            if (req.RequestId <= 0L)
            {
                error = "指令请求 id 非法（必须 > 0）：" + req.RequestId.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (!AdminRemoteOps.IsKnown(req.OpCode))
            {
                errorCode = AdminRemoteErrorCode.UnknownOp;
                error = "未知操作码：" + req.OpCode.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (!AdminRemoteOps.IsRemoteAllowed(req.OpCode))
            {
                errorCode = AdminRemoteErrorCode.OpNotAllowed;
                error = "操作不在远程白名单：" + AdminRemoteOps.Describe(req.OpCode);
                return false;
            }

            switch (req.OpCode)
            {
                case AdminRemoteOps.OpSwitchSoul:
                {
                    string id = SanitizeField(req.WuhunId);
                    if (id.Length == 0) { error = "switch_soul 缺少武魂 id"; return false; }
                    if (id.Length > MaxTextLength) { error = "switch_soul 武魂 id 超长（>" + MaxTextLength.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    break;
                }
                case AdminRemoteOps.OpAddRing:
                {
                    if (req.Year < AdminPanelRules.MinRingYear || req.Year > AdminPanelRules.MaxRingYear)
                    {
                        error = "加环年份超出域 [" + AdminPanelRules.MinRingYear.ToString(CultureInfo.InvariantCulture)
                            + ".." + AdminPanelRules.MaxRingYear.ToString(CultureInfo.InvariantCulture)
                            + "]：" + req.Year.ToString(CultureInfo.InvariantCulture);
                        return false;
                    }
                    break;
                }
                case AdminRemoteOps.OpLearnSkillsRandom:
                {
                    if (!AdminPanelRules.TryParseSkillCount(req.Count.ToString(CultureInfo.InvariantCulture), out int parsedCount, out string countError)
                        || parsedCount != req.Count)
                    {
                        error = "加技数量非法：" + (countError ?? req.Count.ToString(CultureInfo.InvariantCulture));
                        return false;
                    }
                    string force = SanitizeField(req.ForceType);
                    if (force.Length != 0 && !string.Equals(force, "active", StringComparison.Ordinal) && !string.Equals(force, "passive", StringComparison.Ordinal))
                    {
                        error = "加技类型非法（仅允许 空 / active / passive）：" + force;
                        return false;
                    }
                    break;
                }
                case AdminRemoteOps.OpLearnSkillsByName:
                {
                    string name = SanitizeField(req.SkillName);
                    if (name.Length == 0) { error = "按名加技缺少技能名"; return false; }
                    if (name.Length > MaxQueryLength) { error = "按名加技技能名超长（>" + MaxQueryLength.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    break;
                }
                case AdminRemoteOps.OpClearSkillsAll:
                    break;
                case AdminRemoteOps.OpClearSkillOne:
                {
                    string query = SanitizeField(req.SkillQuery);
                    if (query.Length == 0) { error = "按技能移除缺少技能查询串"; return false; }
                    if (query.Length > MaxQueryLength) { error = "按技能移除查询串超长（>" + MaxQueryLength.ToString(CultureInfo.InvariantCulture) + "）"; return false; }
                    break;
                }
                case AdminRemoteOps.OpGrantXp:
                {
                    if (req.XpAmount < AdminPanelRules.MinGrantXp || req.XpAmount > AdminPanelRules.MaxGrantXp)
                    {
                        error = "给经验数值超出域 [" + AdminPanelRules.MinGrantXp.ToString(CultureInfo.InvariantCulture)
                            + ".." + AdminPanelRules.MaxGrantXp.ToString(CultureInfo.InvariantCulture)
                            + "]：" + req.XpAmount.ToString(CultureInfo.InvariantCulture);
                        return false;
                    }
                    break;
                }
                default:
                    errorCode = AdminRemoteErrorCode.OpNotAllowed;
                    error = "操作不在远程白名单：" + AdminRemoteOps.Describe(req.OpCode);
                    return false;
            }
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        // ============================================================================================
        // 执行回执（ddarpt1）
        //   ddarpt1 \t requestId \t ok(0/1) \t errorCode \t ringsAbsorbed \t level \t wuhunId \t saved(0/1) \t detail
        //   ok=1 ⇒ errorCode 必须 None；ok=0 ⇒ errorCode 必须非 None；ok=0 时 saved 必须 false。
        // ============================================================================================

        public static bool TrySerializeReceipt(AdminRemoteOpReceipt receipt, out string payload, out string error)
        {
            payload = null;
            error = null;
            AdminRemoteErrorCode code;
            if (!ValidateReceipt(receipt, out code, out error)) return false;
            var sb = new StringBuilder(96);
            sb.Append(ReceiptHeader).Append(FieldSeparator)
              .Append(receipt.RequestId.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(receipt.Ok ? "1" : "0").Append(FieldSeparator)
              .Append(((int)receipt.ErrorCode).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(receipt.RingsAbsorbed.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(receipt.Level.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SanitizeField(receipt.WuhunId)).Append(FieldSeparator)
              .Append(receipt.Saved ? "1" : "0").Append(FieldSeparator)
              .Append(SanitizeDetail(receipt.Detail));
            payload = sb.ToString();
            return true;
        }

        public static bool TryParseReceipt(string payload, out AdminRemoteOpReceipt receipt,
            out AdminRemoteErrorCode errorCode, out string error)
        {
            receipt = null;
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (string.IsNullOrEmpty(payload))
            {
                error = "回执载荷为空";
                return false;
            }
            string[] parts = payload.Split(FieldSeparator);
            if (parts.Length != 9)
            {
                error = "回执载荷段数不合法（期望 9 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], ReceiptHeader, StringComparison.Ordinal))
            {
                error = "回执载荷版本不识别：" + parts[0];
                return false;
            }
            long requestId;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out requestId) || requestId <= 0L)
            {
                error = "回执请求 id 非法：" + parts[1];
                return false;
            }
            bool ok;
            if (!TryParseFlag(parts[2], out ok))
            {
                error = "回执 ok 标志非法（必须是 0 或 1）：" + parts[2];
                return false;
            }
            int rawCode;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out rawCode))
            {
                error = "回执原因码不是整数：" + parts[3];
                return false;
            }
            if (!Enum.IsDefined(typeof(AdminRemoteErrorCode), rawCode))
            {
                error = "回执原因码越界：" + parts[3];
                return false;
            }
            int ringsAbsorbed;
            if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ringsAbsorbed))
            {
                error = "回执环数不是整数：" + parts[4];
                return false;
            }
            int level;
            if (!int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out level))
            {
                error = "回执等级不是整数：" + parts[5];
                return false;
            }
            bool saved;
            if (!TryParseFlag(parts[7], out saved))
            {
                error = "回执 saved 标志非法（必须是 0 或 1）：" + parts[7];
                return false;
            }
            var r = new AdminRemoteOpReceipt
            {
                RequestId = requestId,
                Ok = ok,
                ErrorCode = (AdminRemoteErrorCode)rawCode,
                RingsAbsorbed = ringsAbsorbed,
                Level = level,
                WuhunId = SanitizeField(parts[6]),
                Saved = saved,
                Detail = SanitizeDetail(parts[8])
            };
            if (!ValidateReceipt(r, out errorCode, out error)) return false;
            receipt = r;
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        public static bool ValidateReceipt(AdminRemoteOpReceipt receipt, out AdminRemoteErrorCode errorCode, out string error)
        {
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (receipt == null) { error = "回执为空"; return false; }
            if (receipt.RequestId <= 0L) { error = "回执请求 id 非法"; return false; }
            if (!Enum.IsDefined(typeof(AdminRemoteErrorCode), (int)receipt.ErrorCode))
            {
                error = "回执原因码越界：" + ((int)receipt.ErrorCode).ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (receipt.Ok && receipt.ErrorCode != AdminRemoteErrorCode.None)
            {
                error = "成功回执不得带失败原因码：" + receipt.ErrorCode.ToString();
                return false;
            }
            if (!receipt.Ok && receipt.ErrorCode == AdminRemoteErrorCode.None)
            {
                error = "失败回执必须带失败原因码";
                return false;
            }
            if (!receipt.Ok && receipt.Saved)
            {
                error = "失败回执不得带 saved=true";
                return false;
            }
            if (receipt.RingsAbsorbed < 0 || receipt.RingsAbsorbed > SkillSlotRules.DefaultMaxSlots)
            {
                error = "回执环数越界：" + receipt.RingsAbsorbed.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (receipt.Level < 1)
            {
                error = "回执等级非法（必须 ≥ 1）：" + receipt.Level.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            string wuhunId = SanitizeField(receipt.WuhunId);
            if (wuhunId.Length > MaxTextLength)
            {
                error = "回执武魂 id 超长（>" + MaxTextLength.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        // ============================================================================================
        // 快照查询（ddaqry1）：房主请求目标回报只读状态
        //   ddaqry1 \t requestId
        // ============================================================================================

        public static bool TrySerializeQuery(long requestId, out string payload, out string error)
        {
            payload = null;
            error = null;
            if (requestId <= 0L)
            {
                error = "快照查询请求 id 非法（必须 > 0）：" + requestId.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            payload = QueryHeader + FieldSeparator + requestId.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        public static bool TryParseQuery(string payload, out long requestId, out AdminRemoteErrorCode errorCode, out string error)
        {
            requestId = 0L;
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (string.IsNullOrEmpty(payload))
            {
                error = "快照查询载荷为空";
                return false;
            }
            string[] parts = payload.Split(FieldSeparator);
            if (parts.Length != 2)
            {
                error = "快照查询段数不合法（期望 2 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], QueryHeader, StringComparison.Ordinal))
            {
                error = "快照查询版本不识别：" + parts[0];
                return false;
            }
            long id;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id) || id <= 0L)
            {
                error = "快照查询请求 id 非法：" + parts[1];
                return false;
            }
            requestId = id;
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        // ============================================================================================
        // 状态快照（ddasnap1）：目标回报面板显示所需的只读状态
        //   ddasnap1 \t requestId \t wuhunId \t level \t ringYearsCsv \t skillsCsv \t cooldownSummary
        //   - ringYearsCsv：逗号分隔年份（SoulSaveCodec.FormatRingYearsCsv 口径；空串=无环）
        //   - skillsCsv：SoulSaveCodec.EncodeSkills 文本（含 SkillId/WuhunId/Name/Prefix/Type/Slot/RingYear，
        //     面板 RefreshSkillRows 显示 self 所需的字段全在；解码走 SoulSaveCodec.DecodeSkills 单源）
        //   - cooldownSummary：AdminRemoteRules.FormatCooldownSummary 产出（`slot:剩余秒` 逗号分隔）
        // ============================================================================================

        public static bool TrySerializeSnapshot(AdminRemoteSnapshot snapshot, out string payload, out string error)
        {
            payload = null;
            error = null;
            if (!ValidateSnapshot(snapshot, out error)) return false;
            var sb = new StringBuilder(160);
            sb.Append(SnapshotHeader).Append(FieldSeparator)
              .Append(snapshot.RequestId.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SanitizeField(snapshot.WuhunId)).Append(FieldSeparator)
              .Append(snapshot.Level.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(SanitizeField(snapshot.RingYearsCsv)).Append(FieldSeparator)
              .Append(SanitizeField(snapshot.SkillsCsv)).Append(FieldSeparator)
              .Append(SanitizeField(snapshot.CooldownSummary));
            payload = sb.ToString();
            return true;
        }

        public static bool TryParseSnapshot(string payload, out AdminRemoteSnapshot snapshot,
            out AdminRemoteErrorCode errorCode, out string error)
        {
            snapshot = null;
            errorCode = AdminRemoteErrorCode.InvalidParam;
            error = null;
            if (string.IsNullOrEmpty(payload))
            {
                error = "快照载荷为空";
                return false;
            }
            string[] parts = payload.Split(FieldSeparator);
            if (parts.Length != 7)
            {
                error = "快照载荷段数不合法（期望 7 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], SnapshotHeader, StringComparison.Ordinal))
            {
                error = "快照载荷版本不识别：" + parts[0];
                return false;
            }
            long requestId;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out requestId) || requestId <= 0L)
            {
                error = "快照请求 id 非法：" + parts[1];
                return false;
            }
            int level;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out level))
            {
                error = "快照等级不是整数：" + parts[3];
                return false;
            }
            var snap = new AdminRemoteSnapshot
            {
                RequestId = requestId,
                WuhunId = SanitizeField(parts[2]),
                Level = level,
                RingYearsCsv = SanitizeField(parts[4]),
                SkillsCsv = SanitizeField(parts[5]),
                CooldownSummary = SanitizeField(parts[6])
            };
            if (!ValidateSnapshot(snap, out error)) return false;
            snapshot = snap;
            errorCode = AdminRemoteErrorCode.None;
            return true;
        }

        /// <summary>快照整体校验（序列化与解析共用）。</summary>
        public static bool ValidateSnapshot(AdminRemoteSnapshot snapshot, out string error)
        {
            error = null;
            if (snapshot == null) { error = "快照为空"; return false; }
            if (snapshot.RequestId <= 0L) { error = "快照请求 id 非法"; return false; }
            if (snapshot.Level < 1) { error = "快照等级非法（必须 ≥ 1）：" + snapshot.Level.ToString(CultureInfo.InvariantCulture); return false; }
            string wuhunId = SanitizeField(snapshot.WuhunId);
            if (wuhunId.Length > MaxTextLength) { error = "快照武魂 id 超长（>" + MaxTextLength.ToString(CultureInfo.InvariantCulture) + "）"; return false; }

            string rings = SanitizeField(snapshot.RingYearsCsv);
            if (rings.Length > 0)
            {
                string[] years = rings.Split(',');
                if (years.Length > SkillSlotRules.DefaultMaxSlots)
                {
                    error = "快照魂环数越界：" + years.Length.ToString(CultureInfo.InvariantCulture);
                    return false;
                }
                for (int i = 0; i < years.Length; i++)
                {
                    int year;
                    if (!int.TryParse(years[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out year)
                        || year <= 0 || year > AdminPanelRules.MaxRingYear)
                    {
                        error = "快照魂环年份非法：" + years[i];
                        return false;
                    }
                }
            }

            string skills = SanitizeField(snapshot.SkillsCsv);
            if (skills.Length > MaxSkillCsvLength)
            {
                error = "快照已学魂技清单超长（>" + MaxSkillCsvLength.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (skills.Length > 0)
            {
                List<SkillRefRecord> decoded = SoulSaveCodec.DecodeSkills(skills);
                if (decoded == null || decoded.Count == 0)
                {
                    error = "快照已学魂技清单不可解析";
                    return false;
                }
            }

            string cd = SanitizeField(snapshot.CooldownSummary);
            if (cd.Length > MaxCooldownSummaryLength)
            {
                error = "快照冷却概要超长（>" + MaxCooldownSummaryLength.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (cd.Length > 0)
            {
                string[] entries = cd.Split(',');
                for (int i = 0; i < entries.Length; i++)
                {
                    string[] kv = entries[i].Split(':');
                    int key;
                    float remaining;
                    if (kv.Length != 2
                        || !int.TryParse(kv[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out key) || key <= 0
                        || !float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out remaining)
                        || float.IsNaN(remaining) || float.IsInfinity(remaining) || remaining < 0f)
                    {
                        error = "快照冷却概要不合法：" + entries[i];
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>从纯核心 SoulSaveData 组装快照（b 单目标端可直接复用；冷却概要用 FormatCooldownSummary 另算传入）。</summary>
        public static AdminRemoteSnapshot FromSoulData(long requestId, SoulSaveData data, string cooldownSummary)
        {
            if (data == null) return null;
            return new AdminRemoteSnapshot
            {
                RequestId = requestId,
                WuhunId = data.SoulId ?? "",
                Level = data.Level,
                RingYearsCsv = data.RingYearsCsv ?? "",
                SkillsCsv = SoulSaveCodec.EncodeSkills(data.Skills),
                CooldownSummary = cooldownSummary ?? ""
            };
        }

        // ============================================================================================
        // 字段工具
        // ============================================================================================

        /// <summary>剥控制字符（含制表/换行/回车，防破坏段布局注入）+ Trim；不截断（长度由各字段校验显式拒）。</summary>
        public static string SanitizeField(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>回执 detail 归一化：剥控制字符 + 按 MaxReceiptDetailLength 截断（只入人话，不解析）。</summary>
        public static string SanitizeDetail(string raw)
        {
            string clean = SanitizeField(raw);
            if (clean.Length <= MaxReceiptDetailLength) return clean;
            return clean.Substring(0, MaxReceiptDetailLength) + "…";
        }

        private static bool TryParseFlag(string text, out bool value)
        {
            value = false;
            if (string.Equals(text, "1", StringComparison.Ordinal)) { value = true; return true; }
            if (string.Equals(text, "0", StringComparison.Ordinal)) { value = false; return true; }
            return false;
        }
    }

    // ============================================================================================
    // 协议数据载体（纯 POCO，不依赖 Unity）
    // ============================================================================================

    /// <summary>指令请求：op 码 + 按 op 有效的一组参数 + requestId + 二次确认标志。</summary>
    public sealed class AdminRemoteOpRequest
    {
        public long RequestId;
        public int OpCode;
        public bool Confirmed;

        /// <summary>switch_soul：目标武魂 id。</summary>
        public string WuhunId = "";

        /// <summary>add_ring：魂环年份（AdminPanelRules.MinRingYear..MaxRingYear）。</summary>
        public int Year;

        /// <summary>learn_skills_random：数量（1..SkillSlotRules.MaxSlots）。</summary>
        public int Count;

        /// <summary>learn_skills_random：类型约束（""=自动 / "active" / "passive"）。</summary>
        public string ForceType = "";

        /// <summary>learn_skills_byname：技能名。</summary>
        public string SkillName = "";

        /// <summary>clear_skill_one：移除查询串（SkillId 优先，显示名回落）。</summary>
        public string SkillQuery = "";

        /// <summary>grant_xp：经验值（正整数，AdminPanelRules.MinGrantXp..MaxGrantXp）。</summary>
        public int XpAmount;

        public static AdminRemoteOpRequest ForSwitchSoul(long requestId, string wuhunId, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpSwitchSoul, Confirmed = confirmed, WuhunId = wuhunId ?? "" };
        }

        public static AdminRemoteOpRequest ForAddRing(long requestId, int year, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpAddRing, Confirmed = confirmed, Year = year };
        }

        public static AdminRemoteOpRequest ForLearnSkillsRandom(long requestId, int count, string forceType, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpLearnSkillsRandom, Confirmed = confirmed, Count = count, ForceType = forceType ?? "" };
        }

        public static AdminRemoteOpRequest ForLearnSkillsByName(long requestId, string skillName, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpLearnSkillsByName, Confirmed = confirmed, SkillName = skillName ?? "" };
        }

        public static AdminRemoteOpRequest ForClearAllSkills(long requestId, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpClearSkillsAll, Confirmed = confirmed };
        }

        public static AdminRemoteOpRequest ForClearSkillOne(long requestId, string query, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpClearSkillOne, Confirmed = confirmed, SkillQuery = query ?? "" };
        }

        public static AdminRemoteOpRequest ForGrantXp(long requestId, int xpAmount, bool confirmed)
        {
            return new AdminRemoteOpRequest { RequestId = requestId, OpCode = AdminRemoteOps.OpGrantXp, Confirmed = confirmed, XpAmount = xpAmount };
        }
    }

    /// <summary>执行回执：requestId 配对 + 成败/原因码 + 执行后关键状态 + saved（立刻落盘后置真）。</summary>
    public sealed class AdminRemoteOpReceipt
    {
        public long RequestId;
        public bool Ok;
        public AdminRemoteErrorCode ErrorCode;
        public int RingsAbsorbed;
        public int Level = 1;
        public string WuhunId = "";
        public bool Saved;
        public string Detail = "";

        public static AdminRemoteOpReceipt Success(long requestId, int ringsAbsorbed, int level, string wuhunId, bool saved, string detail)
        {
            return new AdminRemoteOpReceipt
            {
                RequestId = requestId,
                Ok = true,
                ErrorCode = AdminRemoteErrorCode.None,
                RingsAbsorbed = ringsAbsorbed,
                Level = level,
                WuhunId = wuhunId ?? "",
                Saved = saved,
                Detail = detail ?? ""
            };
        }

        public static AdminRemoteOpReceipt Failure(long requestId, AdminRemoteErrorCode errorCode, int ringsAbsorbed, int level, string wuhunId, string detail)
        {
            return new AdminRemoteOpReceipt
            {
                RequestId = requestId,
                Ok = false,
                ErrorCode = errorCode == AdminRemoteErrorCode.None ? AdminRemoteErrorCode.TargetExecFailed : errorCode,
                RingsAbsorbed = ringsAbsorbed,
                Level = level,
                WuhunId = wuhunId ?? "",
                Saved = false,
                Detail = detail ?? ""
            };
        }
    }

    /// <summary>状态快照：只读回报给房主面板列队友用（武魂/等级/魂环年份/已学魂技/冷却概要）。</summary>
    public sealed class AdminRemoteSnapshot
    {
        public long RequestId;
        public string WuhunId = "";
        public int Level = 1;
        public string RingYearsCsv = "";
        public string SkillsCsv = "";
        public string CooldownSummary = "";

        /// <summary>解码已学魂技列表（SoulSaveCodec 单源；非法/空返回空表）。</summary>
        public List<SkillRefRecord> DecodeSkills()
        {
            return SoulSaveCodec.DecodeSkills(SkillsCsv ?? "");
        }
    }
}
