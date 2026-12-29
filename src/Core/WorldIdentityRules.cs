using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §3.2~§3.4 / D12）：身份令牌规范化 + 绑定判据 + 冲突判定。
    // 纯字符串/纯表操作，零 Unity/BepInEx 依赖 ⇒ 离线可测。
    //
    // ★前缀陷阱（spec §3.2，反编译实证）：Splatform.PlatformUserID.ToString() 对 Steam 用户返回
    //   "Steam_76561198012345678"（带平台前缀 "Steam_"；spec 原写 V 前缀已订正），而 ZSteamSocket.GetHostName() 返回裸数字串
    //   "76561198012345678" —— 两者不相等。若不剥前缀，房主自己的档案在自己客机身份下认不出来。
    //   规定：房主本机取 .m_userID（裸值），禁用 .ToString()；本类 NormalizeToken 统一剥掉可选单字符前缀。
    // 源码锁（B3 批落）：src/ 内本地身份取值不得出现 PlatformUserID 的 .ToString() 调用（本文件不碰该类型）。
    // ============================================================================================

    public static class WorldIdentityRules
    {
        public const string BackendSteamworks = "steamworks";
        public const string BackendPlayFab = "playfab";

        public const string TokenSteamPrefix = "steam:";
        public const string TokenPlayFabPrefix = "pf:";
        public const string TokenLocalPrefix = "local:";
        public const string TokenPeerPrefix = "peer:";

        public const string ConflictActionRejected = "rejected";

        // ---------------- 审计 op 名（spec §3.6 建议表，B3 绑定接线用；单源） ----------------
        /// <summary>审计 op：首绑成功（写表 + 建空档案）。</summary>
        public const string AuditOpBindFirst = "world_bind_first";
        /// <summary>审计 op：身份冲突（IdentityConflict，拒 + conflicts[] 记录，不改档案）。</summary>
        public const string AuditOpBindConflict = "world_bind_conflict";
        /// <summary>审计 op：首绑时建空档案（D8：纯世界数据从零开始，不播种）。</summary>
        public const string AuditOpProfileCreate = "world_profile_create";
        /// <summary>审计 op：房主解绑（dd_worldunbind，写 unbound[] 留痕，档案保留）。</summary>
        public const string AuditOpUnbind = "world_unbind";
        /// <summary>审计 op：房主清档（dd_worldpurge 单档/按 token 批量，不可逆；spec §3.6 建议表）。</summary>
        public const string AuditOpPurge = "world_purge";
        /// <summary>审计 op：面板改绑/继承（旧档成长数据搬给空档新身份；旧档删、旧绑定移除）。</summary>
        public const string AuditOpRebind = "world_rebind";
        /// <summary>unbound[] 留痕 reason：改绑时移除旧绑定（拍板口径：reason 如 world_rebind）。</summary>
        public const string UnboundReasonRebind = "world_rebind";

        /// <summary>玩家进世界人话提示（spec §3.4 第 3 步原文）：退化档归属证明为零。</summary>
        public const string DegradedHintZh =
            "当前会话无法取得 Steam 归属证明（离线/跨平台后端），本世界档案仅按角色 ID 归属，房主可看到并清除它。";

        /// <summary>房主面板标记（spec §3.4 第 3 步原文）：该玩家档案无平台归属证明。</summary>
        public const string UntrustedProfileLabelZh = "该玩家档案无平台归属证明";

        /// <summary>
        /// SteamID64 是 uint64（十进制最多 20 位）。纯数字超长串一律判非法（fail-closed，不给
        /// 「看起来像令牌」的长串发档案）。
        /// </summary>
        public const int MaxSteamIdDigits = 20;

        /// <summary>
        /// 令牌规范化（spec §3.2 单源）：
        /// <list type="bullet">
        /// <item><paramref name="backend"/> == steamworks ⇒ <c>"steam:" + digits</c>；digits = 剥掉可选单字符平台前缀
        /// （V/S/X/N/A）后的纯数字串。非纯数字 / 空 / 超长 ⇒ null（fail-closed）。</item>
        /// <item>backend == playfab ⇒ <c>"pf:" + rawId</c>（原样保留带前缀串；空/null ⇒ null）。trusted=false（见 TokenTrusted）。</item>
        /// <item>其它/未知后端 ⇒ null。</item>
        /// </list>
        /// </summary>
        public static string NormalizeToken(string backend, string rawId)
        {
            if (string.IsNullOrEmpty(backend) || string.IsNullOrEmpty(rawId)) return null;
            if (string.Equals(backend, BackendSteamworks, StringComparison.Ordinal))
            {
                string digits = StripOptionalPlatformPrefix(rawId);
                if (digits.Length == 0 || digits.Length > MaxSteamIdDigits) return null;
                for (int i = 0; i < digits.Length; i++)
                {
                    char c = digits[i];
                    if (c < '0' || c > '9') return null;
                }
                return TokenSteamPrefix + digits;
            }
            if (string.Equals(backend, BackendPlayFab, StringComparison.Ordinal))
            {
                return TokenPlayFabPrefix + rawId;
            }
            return null;
        }

        /// <summary>剥掉可选单字符平台前缀（V/S/X/N/A，来自 Splatform.GetPlatformPrefix 的前缀表）。</summary>
        private static string StripOptionalPlatformPrefix(string raw)
        {
            if (raw.Length > 1 && IsPlatformPrefix(raw[0])) return raw.Substring(1);
            return raw;
        }

        private static bool IsPlatformPrefix(char c)
        {
            return c == 'V' || c == 'S' || c == 'X' || c == 'N' || c == 'A';
        }

        /// <summary>
        /// 令牌是否可信（归属证明）：仅 <c>steam:</c> 前缀可信；<c>pf:</c> / <c>local:</c> / <c>peer:</c> 与任何未知前缀
        /// 一律不可信（spec §3.4：PlayFab 后端是客户端自报 + 恒真桩，离线退化档归属证明为零）。
        /// </summary>
        public static bool TokenTrusted(string token)
        {
            return !string.IsNullOrEmpty(token) && token.StartsWith(TokenSteamPrefix, StringComparison.Ordinal);
        }

        // ---------------- 退化档令牌（spec §3.4 第 3/4 步） ----------------

        /// <summary>
        /// 退化档令牌（trusted=false）：单机/房主本机 ⇒ <c>"local:" + playerID</c>；客机 ⇒ <c>"peer:" + playerID</c>。
        /// 语义：仍然建档、仍然可玩（否则离线/非 Steam 玩家完全玩不了 mod）；但归属证明为零（playerID 可自报）。
        /// playerId 为空/空白 ⇒ null（没有 playerID 就不建档）。
        /// </summary>
        public static string DegradedToken(bool isLocalPlayer, string playerId)
        {
            if (string.IsNullOrWhiteSpace(playerId)) return null;
            string trimmed = playerId.Trim();
            return (isLocalPlayer ? TokenLocalPrefix : TokenPeerPrefix) + trimmed;
        }

        // ---------------- 复合档案键（D12：token + "#" + playerID） ----------------

        /// <summary>拼复合档案键；任一段为空 ⇒ null。</summary>
        public static string ComposeProfileKey(string token, string playerId)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(playerId)) return null;
            return token + "#" + playerId;
        }

        /// <summary>拆复合档案键（按最后一个 '#' 切，令牌本身不含 '#'）；空/无 '#'/某段为空 ⇒ false。</summary>
        public static bool TrySplitProfileKey(string key, out string token, out string playerId)
        {
            token = null;
            playerId = null;
            if (string.IsNullOrEmpty(key)) return false;
            int at = key.LastIndexOf('#');
            if (at <= 0 || at >= key.Length - 1) return false;
            token = key.Substring(0, at);
            playerId = key.Substring(at + 1);
            return true;
        }

        // ---------------- 退化链纯判据（spec §3.4 五步；B3 宿主层的唯一判据单源） ----------------

        /// <summary>身份令牌来源分类（spec §3.4 退化链 5 步的可观测结果）。</summary>
        public enum WorldIdentityTokenKind
        {
            /// <summary>未解析（STEP1：ZNet 未就绪；或取不到 playerID）⇒ 不解析身份、不建档、不写盘，等下一帧重试。</summary>
            Unresolved = 0,
            /// <summary>STEP2：Steamworks 后端取到合法 SteamID ⇒ <c>steam:digits</c>，trusted=true。</summary>
            SteamTrusted = 1,
            /// <summary>STEP4：PlayFab（-crossplay）⇒ <c>pf:raw</c>，trusted=false（恒真桩，绝不做归属证明）。</summary>
            PlayFabUntrusted = 2,
            /// <summary>STEP3：退化档（本机/单机）⇒ <c>local:playerID</c>，trusted=false。</summary>
            DegradedLocal = 3,
            /// <summary>STEP3：退化档（客机）⇒ <c>peer:playerID</c>，trusted=false。</summary>
            DegradedPeer = 4
        }

        /// <summary>一次身份解析的结果（宿主层把原版取值喂进纯判据后拿到的唯一产物）。</summary>
        public struct WorldIdentityToken
        {
            /// <summary>false = 未解析（不建档不写盘，等下一帧重试）。</summary>
            public bool Resolved;
            /// <summary>规范化令牌（steam:/pf:/local:/peer:）；未解析时为 null。</summary>
            public string Token;
            /// <summary>归属证明是否可信（仅 steam: 前缀为 true，单源 <see cref="TokenTrusted"/>）。</summary>
            public bool Trusted;
            /// <summary>角色 ID（十进制串，由宿主层取 <c>SkillOwnerIdentity</c> 单源）。</summary>
            public string PlayerId;
            /// <summary>来源分类（可观测退化链走到了哪一步）。</summary>
            public WorldIdentityTokenKind Kind;
        }

        /// <summary>
        /// 退化链纯判据（spec §3.4，顺序固定命中即止）：
        /// <list type="number">
        /// <item><paramref name="znetReady"/> == false（未联网/极早期）⇒ 未解析（Unresolved，不建档不写盘）。</item>
        /// <item><paramref name="backend"/> == steamworks：本机（房主/单人）取 <paramref name="platformUserId"/>
        /// （= <c>PlatformUserID.m_userID</c> 裸值，禁 ToString）；客机**必须** <paramref name="socketIsSteam"/> 才取
        /// <paramref name="socketHostName"/>；规范化成功 ⇒ <c>steam:digits</c> trusted=true。</item>
        /// <item>取不到（空/非数字/非 Steam socket）⇒ 退化档 <c>local:</c>/<c>peer:</c> trusted=false（仍然建档可玩）。</item>
        /// <item><paramref name="backend"/> == playfab（-crossplay）⇒ <c>pf:raw</c> trusted=false（恒真桩，不做归属证明）。</item>
        /// <item>粒度是每个玩家各自：本机与客机分别调本函数（<paramref name="isLocalPlayer"/> 区分）。</item>
        /// </list>
        /// 其它/未知后端（EOS / CustomSocket / None / 空）⇒ 退化档（拿不到可信平台身份）。
        /// </summary>
        public static WorldIdentityToken ResolveIdentityToken(bool znetReady, string backend, bool isLocalPlayer,
                                                              bool socketIsSteam, string socketHostName,
                                                              string platformUserId, string playerId)
        {
            if (!znetReady) return new WorldIdentityToken { Kind = WorldIdentityTokenKind.Unresolved };
            if (string.IsNullOrWhiteSpace(playerId)) return new WorldIdentityToken { Kind = WorldIdentityTokenKind.Unresolved };
            string pid = playerId.Trim();
            if (string.Equals(backend, BackendSteamworks, StringComparison.Ordinal))
            {
                string raw = isLocalPlayer ? platformUserId : (socketIsSteam ? socketHostName : null);
                string token = NormalizeToken(BackendSteamworks, raw);
                if (token != null)
                {
                    return new WorldIdentityToken
                    {
                        Resolved = true, Token = token, Trusted = TokenTrusted(token), PlayerId = pid,
                        Kind = WorldIdentityTokenKind.SteamTrusted
                    };
                }
                return DegradedIdentity(isLocalPlayer, pid);
            }
            if (string.Equals(backend, BackendPlayFab, StringComparison.Ordinal))
            {
                string raw = isLocalPlayer ? platformUserId : socketHostName;
                string token = NormalizeToken(BackendPlayFab, raw);
                if (token != null)
                {
                    return new WorldIdentityToken
                    {
                        Resolved = true, Token = token, Trusted = TokenTrusted(token), PlayerId = pid,
                        Kind = WorldIdentityTokenKind.PlayFabUntrusted
                    };
                }
                return DegradedIdentity(isLocalPlayer, pid);
            }
            return DegradedIdentity(isLocalPlayer, pid);
        }

        private static WorldIdentityToken DegradedIdentity(bool isLocalPlayer, string pid)
        {
            string token = DegradedToken(isLocalPlayer, pid);
            if (token == null) return new WorldIdentityToken { Kind = WorldIdentityTokenKind.Unresolved };
            return new WorldIdentityToken
            {
                Resolved = true,
                Token = token,
                Trusted = TokenTrusted(token),
                PlayerId = pid,
                Kind = isLocalPlayer ? WorldIdentityTokenKind.DegradedLocal : WorldIdentityTokenKind.DegradedPeer
            };
        }

        // ---------------- 绑定判据（spec §3.3 矩阵） ----------------

        /// <summary>绑定判定结果。</summary>
        public enum WorldBindDecision
        {
            /// <summary>入参令牌为空/非法 ⇒ 拒绝（fail-closed）。</summary>
            Invalid = 0,
            /// <summary>表内无该 playerID ⇒ 首绑（写表 + 审计 + 建空档案）。token 已绑别的 playerID 不构成拒绝。</summary>
            FirstBind = 1,
            /// <summary>表内有该 playerID 且 token 相同 ⇒ 正常（刷新 last_seen / display_name）。</summary>
            SameToken = 2,
            /// <summary>表内有该 playerID 但 token 不同 ⇒ 拒绝（IdentityConflict），记入 conflicts[]，不改档案。</summary>
            Conflict = 3
        }

        /// <summary>
        /// 绑定判定纯函数（spec §3.3）：无该 playerID ⇒ 首绑（反向情形「token 相同、playerID 不在表内」也走
        /// 首绑 = 允许同账号新角色追加绑定，不拒）；token 相同 ⇒ 正常；token 不同 ⇒ 冲突拒绝。
        /// </summary>
        public static WorldBindDecision EvaluateBinding(bool hasExistingForPlayerId, string existingToken, string incomingToken)
        {
            if (string.IsNullOrEmpty(incomingToken)) return WorldBindDecision.Invalid;
            if (!hasExistingForPlayerId) return WorldBindDecision.FirstBind;
            if (string.Equals(existingToken ?? "", incomingToken, StringComparison.Ordinal)) return WorldBindDecision.SameToken;
            return WorldBindDecision.Conflict;
        }

        /// <summary>
        /// 按判定结果落绑定表（纯表操作，供 B3/B5 宿主直接消费）：
        /// FirstBind ⇒ 追加绑定；SameToken ⇒ 刷新 LastSeenUnix/DisplayName/Trusted；
        /// Conflict ⇒ 不改绑定本体，只给该绑定追加一条 conflicts[] 记录（action=rejected）；Invalid ⇒ 不动表返回 Invalid。
        /// </summary>
        public static WorldBindDecision ApplyBinding(WorldBindingsDocument doc, string playerId, string token,
                                                     bool trusted, string displayName, long unix)
        {
            if (doc == null || string.IsNullOrEmpty(playerId)) return WorldBindDecision.Invalid;
            WorldBinding existing = doc.Find(playerId);
            WorldBindDecision decision = EvaluateBinding(existing != null, existing != null ? existing.Token : null, token);
            if (decision == WorldBindDecision.Invalid) return decision;
            if (decision == WorldBindDecision.Conflict)
            {
                existing.Conflicts.Add(new WorldBindingConflict
                {
                    Unix = unix,
                    OtherToken = token,
                    Action = ConflictActionRejected
                });
                doc.UpdatedUnix = unix;
                return decision;
            }
            if (decision == WorldBindDecision.FirstBind)
            {
                doc.Bindings.Add(new WorldBinding
                {
                    PlayerId = playerId,
                    Token = token,
                    Trusted = trusted,
                    FirstSeenUnix = unix,
                    LastSeenUnix = unix,
                    DisplayName = displayName ?? ""
                });
                doc.UpdatedUnix = unix;
                return decision;
            }
            existing.LastSeenUnix = unix;
            existing.DisplayName = displayName ?? "";
            existing.Trusted = trusted;
            doc.UpdatedUnix = unix;
            return decision;
        }

        /// <summary>
        /// 房主解绑（spec §3.5）：移除该 playerID 的绑定并写 <c>unbound[]</c> 留痕（档案本体不在本表，保留）。
        /// 未绑定 ⇒ 返回 false（不写留痕）。
        /// </summary>
        public static bool TryUnbind(WorldBindingsDocument doc, string playerId, string reason, long unix)
        {
            if (doc == null || string.IsNullOrEmpty(playerId)) return false;
            int idx = -1;
            for (int i = 0; i < doc.Bindings.Count; i++)
            {
                if (doc.Bindings[i] != null && string.Equals(doc.Bindings[i].PlayerId, playerId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return false;
            doc.Bindings.RemoveAt(idx);
            doc.Unbound.Add(new WorldUnboundRecord { PlayerId = playerId, Reason = reason ?? "", Unix = unix });
            doc.UpdatedUnix = unix;
            return true;
        }
    }
}
