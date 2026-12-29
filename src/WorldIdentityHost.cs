using System.Reflection;

namespace DouluoDalu
{
    // ============================================================================================
    // B3（2026-12-18，mp-world-store spec §3 / §8-B3）：身份宿主层。
    // ★本文件是全 src 唯一碰 ZNetPeer / UserInfo / ZNet.m_onlineBackend 的地方（源码锁钉死）。
    //   职责只两件：
    //     ① 把原版取值喂进 Core 纯判据 WorldIdentityRules.ResolveIdentityToken（token / trusted / playerId）；
    //     ② 绑定表接线：消费 WorldProfileStore.Bindings + MarkBindingsDirty（B2），首绑 / 冲突 / 解绑的宿主侧落点。
    //   判据本体全部在 Core（离线可测）；本文件只做取值与接线，不重造判据。
    // ★前缀陷阱（spec §3.2，反编译实证）：房主本机身份取 PlatformUserID.m_userID（裸值），**禁 .ToString()**
    //   （Steam 的 ToString 实际返回 "Steam_"+SteamID64（平台前缀 "Steam_"），与 socket GetHostName() 的裸串不等 ⇒ 房主自己开的档以客机
    //   身份进同一世界会认不出来 = 档案分裂）。PlatformUserID 在 Splatform 程序集：本文件**不加 csproj 引用**，
    //   走反射读 boxed 值（ReadLocalPlatformUserId）⇒ Gate a check-pe 的 AllowedPluginRefs 白名单零变动。
    // ★零 catch / 零 Task / 零 Thread / 零 async（Gate b 新文件额度 0 + spec §2.6）。
    // ★本层无运行时调用方（接线归 B4/B5）：B4/B5 调本层后按 B2 移交 #2 自行 FlushNow（本层只标脏）。
    // ============================================================================================

    public static class WorldIdentityHost
    {
        private const string LogPrefix = "[WorldIdentity] ";

        /// <summary>原版 UserInfo 上的身份字段名（反射读，避免 Splatform 程序集引用）。</summary>
        private const string UserInfoUserIdFieldName = "UserId";

        /// <summary>PlatformUserID 上的裸值字段名（反编译实证：<c>public readonly string m_userID</c>）。</summary>
        private const string PlatformRawUserIdFieldName = "m_userID";

        // ============================================================================================
        // 后端判岗（单源 ZNet.m_onlineBackend：全 src 仅本方法读该字段）
        // ============================================================================================

        /// <summary>
        /// 后端判岗单源：把 <c>ZNet.m_onlineBackend</c> 映射成 Core 判据的 backend 名。
        /// Steamworks ⇒ "steamworks"；PlayFab（-crossplay）⇒ "playfab"（一律不可信）；
        /// 其它/未知（EOS / CustomSocket / None）⇒ null（Core 判据落到退化档）。
        /// </summary>
        private static string BackendName()
        {
            OnlineBackendType backend = ZNet.m_onlineBackend;
            if (backend == OnlineBackendType.Steamworks) return WorldIdentityRules.BackendSteamworks;
            if (backend == OnlineBackendType.PlayFab) return WorldIdentityRules.BackendPlayFab;
            return null;
        }

        private static WorldIdentityRules.WorldIdentityToken Unresolved()
        {
            return new WorldIdentityRules.WorldIdentityToken { Kind = WorldIdentityRules.WorldIdentityTokenKind.Unresolved };
        }

        // ============================================================================================
        // 身份解析入口（spec §3.1 / §3.4；退化链 5 步的判据本体在 Core，本层只取值）
        // ============================================================================================

        /// <summary>
        /// 本机（房主本机 / 单机）身份解析。单机与联机房主走同一条：房主没有 ZNetPeer
        /// （<c>GetServerPeer()</c> 在 <c>IsServer()</c> 返回 null），本机身份取本地平台身份 + 本机角色 ID。
        /// <para>STEP1：<c>ZNet.instance == null</c> ⇒ 未解析（不建档、不写盘，等下一帧重试）。</para>
        /// <para>PlayerId 单源 <see cref="SkillOwnerIdentity.LocalOwnerId"/>（不另造读法）；显示名只作显示/审计。</para>
        /// </summary>
        public static WorldIdentityRules.WorldIdentityToken ResolveLocal()
        {
            if (ZNet.instance == null) return Unresolved();
            string playerId = SkillOwnerIdentity.LocalOwnerId();
            string platformUserId = ReadLocalPlatformUserId();
            return WorldIdentityRules.ResolveIdentityToken(true, BackendName(), true, false, null, platformUserId, playerId);
        }

        /// <summary>
        /// 客机（远端 peer）身份解析（服务器进程侧调用）。
        /// <para>STEP1：<c>ZNet.instance == null</c> 或 peer 未就绪（<c>IsReady()</c> 假：RPC_PeerInfo 未完成）⇒ 未解析。</para>
        /// <para>PlayerId 单源 <see cref="SkillOwnerIdentity.PeerOwnerId"/>（含 ZDO 兜底）；两者皆 0 ⇒ 未解析
        /// （spec §3.3：等 peer 就绪且玩家 ZDO 带非零 playerID 才采信）。</para>
        /// <para>socket 是否 <c>ZSteamSocket</c> 决定 Steamworks 后端下 <c>GetHostName()</c> 是否可采信（由 Core 判据执行）。</para>
        /// </summary>
        public static WorldIdentityRules.WorldIdentityToken ResolvePeer(ZNetPeer peer)
        {
            if (ZNet.instance == null) return Unresolved();
            if (peer == null) return Unresolved();
            if (!peer.IsReady()) return Unresolved();
            string playerId = SkillOwnerIdentity.PeerOwnerId(peer);
            bool socketIsSteam = peer.m_socket is ZSteamSocket;
            string hostName = peer.m_socket != null ? peer.m_socket.GetHostName() : null;
            return WorldIdentityRules.ResolveIdentityToken(true, BackendName(), false, socketIsSteam, hostName, null, playerId);
        }

        /// <summary>复合档案键（D12：token + "#" + playerID，单源 Core）；未解析 ⇒ null。</summary>
        public static string ProfileKey(WorldIdentityRules.WorldIdentityToken id)
        {
            if (!id.Resolved) return null;
            return WorldIdentityRules.ComposeProfileKey(id.Token, id.PlayerId);
        }

        // ============================================================================================
        // 显示名（仅显示/审计旁注；spec §3.3：绝不入键、绝不做唯一约束）
        // ============================================================================================

        /// <summary>本机显示名（角色档名）；取不到 ⇒ ""。零 catch：全程空判。</summary>
        public static string LocalDisplayName()
        {
            var game = Game.instance;
            if (game == null) return "";
            var profile = game.GetPlayerProfile();
            if (profile == null) return "";
            return profile.GetName() ?? "";
        }

        /// <summary>客机显示名（<c>peer.m_playerName</c>，客户端自报，04 §Q3.5）；peer 空 ⇒ ""。</summary>
        public static string PeerDisplayName(ZNetPeer peer)
        {
            if (peer == null) return "";
            return peer.m_playerName ?? "";
        }

        // ============================================================================================
        // 房主本机 / 单机的平台身份（★前缀陷阱：取 .m_userID 裸值，禁 .ToString()）
        // ============================================================================================

        /// <summary>
        /// 平台身份裸值（spec §3.1：<c>UserInfo.GetLocalUser().UserId</c> = 原版给自己填的同一取值，
        /// 反编译 <c>UserInfo.GetLocalUser()</c> 内即 <c>PlatformManager.DistributionPlatform.LocalUser.PlatformUserID</c>）。
        /// <para>★取 <c>m_userID</c> 裸值，**禁 .ToString()**：Steam 的 ToString 带 "Steam_" 前缀，与客机
        /// <c>ZSteamSocket.GetHostName()</c> 的裸串不等 ⇒ 房主/客机档案分裂（spec §3.2）。</para>
        /// <para>PlatformUserID 在 Splatform 程序集：本层不加 csproj 引用，反射读 boxed 值
        /// （<c>UserInfo.UserId</c> 字段 → boxed 结构体 → <c>m_userID</c> 字段）。</para>
        /// <para>取不到（未进世界 / 无角色档 / 字段缺失 / 离线未初始化）⇒ null ⇒ Core 判据落退化档。</para>
        /// </summary>
        private static string ReadLocalPlatformUserId()
        {
            var game = Game.instance;
            if (game == null) return null;
            if (game.GetPlayerProfile() == null) return null; // UserInfo.GetLocalUser() 内部直接解引用 profile
            UserInfo local = UserInfo.GetLocalUser();
            if (local == null) return null;
            FieldInfo userIdField = typeof(UserInfo).GetField(UserInfoUserIdFieldName, BindingFlags.Public | BindingFlags.Instance);
            if (userIdField == null) return null;
            object boxedUserId = userIdField.GetValue(local);
            if (boxedUserId == null) return null;
            FieldInfo rawField = boxedUserId.GetType().GetField(PlatformRawUserIdFieldName, BindingFlags.Public | BindingFlags.Instance);
            if (rawField == null) return null;
            return rawField.GetValue(boxedUserId) as string;
        }

        // ============================================================================================
        // 绑定表接线（spec §3.3 / §3.6；只读态一律先判 null/false —— B2 移交 #6）
        // ============================================================================================

        /// <summary>
        /// 把一次身份解析结果落进世界绑定表（服务器进程专用）：
        /// <list type="bullet">
        /// <item>表内无该 playerID ⇒ <b>首绑</b>：写表 + 标脏 + 审计 <c>world_bind_first</c> + 建空档案（D8 从零）
        /// + 审计 <c>world_profile_create</c>。反向情形（token 已绑别的 playerID）允许追加（同账号新角色）。</item>
        /// <item>表内有且 token 相同 ⇒ 正常：刷新 last_seen / display_name（顺带刷新已有档案的显示名，只作显示）。</item>
        /// <item>表内有但 token 不同 ⇒ <b>冲突</b>：拒（B5 映射错误码 <c>IdentityConflict</c>），conflicts[] 已记，
        /// **不改档案**（fail-closed：宁可不给数据也不给错人），审计 <c>world_bind_conflict</c>。</item>
        /// <item>未解析 / 只读 / 非服务器进程 / Bindings 为 null / MarkBindingsDirty 返回 false ⇒ Invalid，不动表。</item>
        /// </list>
        /// 只标脏不落盘：FlushNow 归 B4/B5 的强制 flush 点（B2 移交 #2）。
        /// </summary>
        public static WorldIdentityRules.WorldBindDecision BindOrVerify(WorldIdentityRules.WorldIdentityToken id,
                                                                       string displayName, long unix)
        {
            if (!id.Resolved || string.IsNullOrEmpty(id.Token) || string.IsNullOrEmpty(id.PlayerId))
                return WorldIdentityRules.WorldBindDecision.Invalid;
            if (!WorldProfileStore.IsServerProcess || !WorldProfileStore.IsWritable)
                return WorldIdentityRules.WorldBindDecision.Invalid;
            WorldBindingsDocument doc = WorldProfileStore.Bindings;
            if (doc == null) return WorldIdentityRules.WorldBindDecision.Invalid;
            string name = displayName ?? "";
            WorldIdentityRules.WorldBindDecision decision =
                WorldIdentityRules.ApplyBinding(doc, id.PlayerId, id.Token, id.Trusted, name, unix);
            if (decision == WorldIdentityRules.WorldBindDecision.Invalid)
                return WorldIdentityRules.WorldBindDecision.Invalid;
            if (!WorldProfileStore.MarkBindingsDirty())
                return WorldIdentityRules.WorldBindDecision.Invalid;
            if (decision == WorldIdentityRules.WorldBindDecision.Conflict)
            {
                Audit(WorldIdentityRules.AuditOpBindConflict, "player:" + id.PlayerId, id.PlayerId, MaskToken(id.Token),
                      WorldIdentityRules.ConflictActionRejected, "identity conflict; binding unchanged; profile unchanged");
                LogWarning(LogPrefix + "identity conflict playerID=" + id.PlayerId);
                return decision;
            }
            string key = WorldIdentityRules.ComposeProfileKey(id.Token, id.PlayerId);
            if (decision == WorldIdentityRules.WorldBindDecision.FirstBind)
            {
                Audit(WorldIdentityRules.AuditOpBindFirst, "player:" + id.PlayerId, id.PlayerId, MaskToken(id.Token),
                      "ok", "trusted=" + (id.Trusted ? "true" : "false") + " name=" + name);
                bool created = false;
                WorldProfileStore.GetOrCreateProfile(key, id.Token, id.Trusted, id.PlayerId, name, unix, out created);
                if (created)
                {
                    Audit(WorldIdentityRules.AuditOpProfileCreate, "server", id.PlayerId, MaskToken(id.Token),
                          "ok", "empty profile created (from zero, D8)");
                    LogInfo(LogPrefix + "first bind; profile created playerID=" + id.PlayerId + " trusted=" + (id.Trusted ? "true" : "false"));
                }
                return decision;
            }
            WorldProfileEntry existing = WorldProfileStore.FindProfile(key);
            if (existing != null)
            {
                existing.DisplayName = name;
                WorldProfileStore.MarkProfileDirty(key);
            }
            return decision;
        }

        /// <summary>
        /// 房主解绑（spec §3.5；<c>dd_worldunbind</c> 的宿主侧落点，命令面归 B8）：
        /// 移除该 playerID 的绑定 + 写 <c>unbound[]</c> 留痕 + 审计 <c>world_unbind</c>；**档案保留**
        /// （下次同一 playerID 进来会按当时提供的 token 重新首绑）。未绑定/只读/非服务器 ⇒ false，不动表。
        /// </summary>
        public static bool UnbindPlayer(string playerId, string reason, string actor, long unix)
        {
            if (string.IsNullOrEmpty(playerId)) return false;
            if (!WorldProfileStore.IsServerProcess || !WorldProfileStore.IsWritable) return false;
            WorldBindingsDocument doc = WorldProfileStore.Bindings;
            if (doc == null) return false;
            if (!WorldIdentityRules.TryUnbind(doc, playerId, reason ?? "", unix)) return false;
            if (!WorldProfileStore.MarkBindingsDirty()) return false;
            Audit(WorldIdentityRules.AuditOpUnbind, actor ?? "", playerId, reason ?? "", "ok", "binding removed; profile kept");
            LogInfo(LogPrefix + "unbound playerID=" + playerId);
            return true;
        }

        // ============================================================================================
        // 令牌掩码（spec §3.5 面板口径：掩码显示后 4 位；日志/审计同样不写全串）
        // ============================================================================================

        /// <summary>令牌掩码：转发 Core 单源 <see cref="WorldAdminManageRules.MaskToken"/>（只露后 4 位，短于 5 位全掩）。</summary>
        public static string MaskToken(string token)
        {
            return WorldAdminManageRules.MaskToken(token);
        }

        // ============================================================================================
        // 审计 / 日志（审计走既有七列格式单源 AdminAuditLog.Log；日志 BepInEx 可空守卫）
        // ============================================================================================

        private static void Audit(string op, string actor, string target, string param, string result, string detail)
        {
            AdminAuditLog.Log(op, actor, target, param, result, detail);
        }

        private static void LogInfo(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(message);
        }

        private static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
        }
    }
}
