using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B8（2026-12-18，mp-world-store spec §3.5 / §4.3 B / §8-B8 / D26）：命令面适配宿主层。
    //   · 19 条直接写魂数据的管理命令的路由后钩子（由 ConsoleCommands.RegisterAdminCheat 统一调用，
    //     注册行与命令名/回显字面一律不动）：服务器进程 ⇒ 直接本地应用后 FlushForced（立即落盘，不吃
    //     5s 节流）；客机 ⇒ 本地乐观应用后经 B4/B5 的 Commit→OnClientCommit 差量推意图 → DdWorldMutation。
    //   · 3 条新管理命令（dd_worldprofiles / dd_worldunbind / dd_worldpurge）的宿主落点：
    //     查档案（WorldProfileStore.Profiles，token 逐条 MaskToken 掩码）、解绑（B3 WorldIdentityHost.UnbindPlayer）、
    //     清档（单档 playerID / P4-b token: 批量，不可逆须 confirm；+ 审计 world_purge + FlushForced）。
    //   · 零 catch / 零 Task / 零 Thread / 零 async（新文件 Gate b 额度 0，spec §2.6 单线程前提）。
    // ============================================================================================
    public static class WorldAdminCommandHost
    {
        private const string LogPrefix = "[WorldAdmin] ";

        private static readonly HashSet<string> s_clientNoOpLogged = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>退世界清场（由 WorldProfileRuntime.ResetOnExitWorldState 调用）：只清一次性日志闩。</summary>
        public static void ResetSession()
        {
            s_clientNoOpLogged.Clear();
        }

        /// <summary>
        /// 本进程是否按「服务器进程」走服务器支：已初始化世界档案存储时以 WorldProfileStore.IsServerProcess 为准
        /// （单源：ZNet.instance.IsServer()）；未初始化（极早期 / 无 ZNet）时按 ZNet 判据兜底
        /// （ZNet 为 null = 单机早期，按服务器支处理，避免把房主自己的命令错走客机支）。
        /// </summary>
        public static bool IsServerProcess()
        {
            if (WorldProfileStore.IsInitialized) return WorldProfileStore.IsServerProcess;
            return ZNet.instance == null || ZNet.instance.IsServer();
        }

        // ========================================================================================
        // 19 条写魂管理命令：请求链路由后钩子（RegisterAdminCheat 统一调用；非 19 条直接早退）
        // ========================================================================================

        public static void AfterWorldDataCommand(string commandName)
        {
            if (!AdminWorldCommandRules.IsWorldDataCommand(commandName)) return;
            bool isServer = IsServerProcess();
            AdminWorldCommandRoute route = AdminWorldCommandRules.DecideRoute(isServer);
            if (route == AdminWorldCommandRoute.ServerDirect)
            {
                // 服务器支（单机/房主/专用服）：命令体已把变更经 SoulState.Save→WorldProfileRuntime.Commit
                // 直接写进世界档案工作字典（= 直接 Apply）；此处立即落盘（管理员 mutation 成功路径，B2 移交 #2）。
                if (AdminWorldCommandRules.ShouldFlushAfterServerCommand(isServer, WorldProfileStore.IsWritable))
                {
                    WorldProfileRuntime.FlushForced();
                }
                return;
            }
            // 客机支（B5 协议）：命令体内的 SoulState.Save() → WorldProfileRuntime.Commit（客机乐观分支）
            // → WorldMutationRuntime.OnClientCommit 差量推意图 → 发 DdWorldMutation；本方法不重复发送
            // （再发一次 = 同一变更被服务器应用两遍）。
            // 无 op 可承载的命令（B9 后仅剩 3 条 debug：dd_clearsoul / dd_w16test / dd_w16ally，B8 O9 裁决
            // 诚实登记为限制）只活乐观副本 ⇒ 诚实登记一次日志（禁静默，禁自行扩 op 范围）。
            if (!AdminWorldCommandRules.HasMutationOp(commandName) && s_clientNoOpLogged.Add(commandName))
            {
                LogWarning("client admin command has no mutation op yet (optimistic only; B9 limitation): " + commandName);
            }
        }

        // ========================================================================================
        // 3 条新管理命令：dd_worldprofiles / dd_worldunbind / dd_worldpurge（spec §3.5 / P4-b）
        // ========================================================================================

        /// <summary>dd_worldprofiles：只读列出本世界全部档案（key / token 掩码后 4 位 / trusted / 等级 / 环数 / 最近上线 / 冲突）。</summary>
        public static List<string> BuildProfilesLines()
        {
            var lines = new List<string>();
            if (!IsServerProcess()) { lines.Add(WorldAdminManageRules.NotServerZh); return lines; }
            if (!WorldProfileStore.IsInitialized || WorldProfileStore.Profiles == null)
            {
                lines.Add(WorldAdminManageRules.StoreNotReadyZh);
                return lines;
            }
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            WorldBindingsDocument bdoc = WorldProfileStore.Bindings;
            int count = doc.Profiles != null ? doc.Profiles.Count : 0;
            lines.Add(WorldAdminManageRules.FormatProfilesHeader(count, WorldProfileStore.IsReadOnly));
            if (count == 0)
            {
                lines.Add(WorldAdminManageRules.FormatProfilesEmpty());
                return lines;
            }
            int ordinal = 0;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                ordinal++;
                SoulSaveData data = SoulSaveCodec.Decode(e.Data);
                int level = data != null ? data.Level : 1;
                int rings = data != null ? data.RingsAbsorbed : 0;
                int conflicts = WorldAdminManageRules.CountConflicts(bdoc, e.PlayerId);
                bool hasBinding = bdoc != null && bdoc.Find(e.PlayerId) != null;
                string ringYears = data != null ? data.RingYearsCsv : "";
                string boneYears = data != null ? WorldAdminManageRules.FormatBoneYears(data.Bones) : "";
                lines.Add(WorldAdminManageRules.FormatProfileLine(ordinal, e.Key, WorldIdentityHost.MaskToken(e.Token),
                    e.Trusted, level, rings, ringYears, boneYears, e.UpdatedUnix, conflicts, hasBinding));
            }
            return lines;
        }

        /// <summary>dd_worldunbind &lt;playerID&gt;：解除绑定（unbound[] 留痕 + 审计），档案保留；成功后强制落盘。</summary>
        public static string Unbind(string playerId)
        {
            if (!IsServerProcess()) return WorldAdminManageRules.NotServerZh;
            if (!WorldProfileStore.IsWritable) return WorldAdminManageRules.UnbindFailedZh;
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            bool ok = WorldIdentityHost.UnbindPlayer(playerId, WorldAdminManageRules.UnbindReasonDd,
                WorldAdminManageRules.ActorConsole, nowUnix);
            if (!ok) return WorldAdminManageRules.UnbindFailedZh;
            WorldProfileRuntime.FlushForced();
            return WorldAdminManageRules.FormatUnbindResult(playerId, true);
        }

        /// <summary>
        /// dd_worldpurge：单档（playerID）或按 token 批量（P4-b 封号语义，循环清该 token 名下全部角色档案）。
        /// 不可逆：二次确认（confirm）在命令侧判；本方法只落结果，并写审计 world_purge + 强制落盘。
        /// 绑定删除走 WorldIdentityRules.TryUnbind（写 unbound[] 留痕，P5-a 两处留痕）。
        /// </summary>
        public static string Purge(bool byToken, string value)
        {
            if (!IsServerProcess()) return WorldAdminManageRules.NotServerZh;
            if (!WorldProfileStore.IsWritable) return WorldAdminManageRules.StoreNotReadyZh;
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            WorldBindingsDocument bdoc = WorldProfileStore.Bindings;
            if (doc == null) return WorldAdminManageRules.StoreNotReadyZh;

            List<string> keys = byToken
                ? WorldAdminManageRules.CollectProfileKeysByToken(doc, value)
                : WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, value);
            var bindingIds = new List<string>();
            if (byToken)
            {
                bindingIds = WorldAdminManageRules.CollectBindingPlayerIdsByToken(bdoc, value);
            }
            else if (bdoc != null && bdoc.Find(value) != null)
            {
                bindingIds.Add(value);
            }

            int removedProfiles = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                if (WorldProfileStore.RemoveProfile(keys[i])) removedProfiles++;
            }
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            int removedBindings = 0;
            for (int i = 0; i < bindingIds.Count; i++)
            {
                if (WorldIdentityRules.TryUnbind(bdoc, bindingIds[i], WorldAdminManageRules.PurgeReasonDd, nowUnix))
                    removedBindings++;
            }
            if (removedBindings > 0) WorldProfileStore.MarkBindingsDirty();
            if (removedProfiles == 0 && removedBindings == 0) return WorldAdminManageRules.NothingToPurgeZh;

            string target = byToken ? ("token:" + WorldIdentityHost.MaskToken(value)) : ("player:" + value);
            string detail = "removedProfiles=" + removedProfiles.ToString(CultureInfo.InvariantCulture)
                + " removedBindings=" + removedBindings.ToString(CultureInfo.InvariantCulture);
            AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge, WorldAdminManageRules.ActorConsole, target,
                byToken ? "batch" : "single", "ok", detail);
            WorldProfileRuntime.FlushForced();
            return WorldAdminManageRules.FormatPurgeResult(byToken, value, removedProfiles, removedBindings);
        }

        private static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(LogPrefix + message);
        }
    }
}
