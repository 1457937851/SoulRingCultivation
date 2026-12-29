using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 世界档案页签宿主层（mp-world-store / spec-world-profiles-ui §4.2）：服主管理面板第 3 页签的编排口。
    //
    // 为何另开文件：WorldAdminCommandHost 被 WorldAdminCommandHostLockTests 按精确签名抽方法体，
    //   且把 ActorConsole 写死 —— 改造它 = 破锁且会改命令回显；面板专用编排放本文件，判定全在
    //   Core 的 WorldProfileAdminRules（本层只管编排，不重造规则）。
    //
    // 纪律：
    //   · 零异常拦截 / 零后台任务与异步（新文件 Gate b 额度 0）；
    //   · 不写门禁判断（门禁单源仍 AdminPanelRules.CanExecute）；本层只问 Store 的 IsInitialized /
    //     IsServerProcess / IsWritable（双保险）；
    //   · 不碰四表/角色侧；不出现任何令牌前缀字面（前缀单源在 WorldIdentityRules）。
    // ============================================================================================
    public static class WorldProfileAdminHost
    {
        // ========================================================================================
        // 只读面
        // ========================================================================================

        /// <summary>本页是否可管理（已初始化 + 服务器进程 + 可写）；不可管理时行钮一律置灰。</summary>
        public static bool CanManage()
        {
            return WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess && WorldProfileStore.IsWritable;
        }

        /// <summary>顶部状态徽章文案：未就绪 / 只读 / 可写。</summary>
        public static string StatusLabelZh()
        {
            if (!WorldProfileStore.IsInitialized || !WorldProfileStore.IsServerProcess)
                return WorldProfileAdminRules.NotReadyLabelZh;
            if (!WorldProfileStore.IsWritable) return WorldProfileAdminRules.ReadOnlyLabelZh;
            return WorldProfileAdminRules.WritableLabelZh;
        }

        /// <summary>状态补充人话（未就绪 ⇒ StatusZh；只读 ⇒ ReadOnlyHintZh；可写 ⇒ 空串）。</summary>
        public static string StatusDetailZh()
        {
            if (!WorldProfileStore.IsInitialized || !WorldProfileStore.IsServerProcess)
                return WorldProfileStore.StatusZh ?? "";
            if (!WorldProfileStore.IsWritable) return WorldProfileStore.ReadOnlyHintZh ?? "";
            return "";
        }

        /// <summary>列表行视图（doc/bdoc 从 Store 取；null 安全；本地时区偏移由 now 推导）。</summary>
        public static List<WorldProfileRow> BuildRowsView()
        {
            if (!WorldProfileStore.IsInitialized || !WorldProfileStore.IsServerProcess)
                return new List<WorldProfileRow>();
            long now = WorldProfileStore.NowUnixSeconds();
            int offsetMinutes = (int)TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(now)).TotalMinutes;
            return WorldProfileAdminRules.BuildRows(WorldProfileStore.Profiles, WorldProfileStore.Bindings, now, offsetMinutes);
        }

        /// <summary>改绑弹窗候选目标（按 doc.Profiles 顺序；含置灰项）。</summary>
        public static List<RebindTargetRow> BuildRebindTargets(string fromPlayerId)
        {
            return WorldProfileAdminRules.BuildRebindTargets(WorldProfileStore.Profiles, fromPlayerId);
        }

        // ========================================================================================
        // 写操作 1：解绑（可逆语义：只解除身份绑定、档案保留）
        // ========================================================================================

        public static string Unbind(string playerId, string actor)
        {
            if (!ServerReady()) return WorldProfileAdminRules.NotServerProcessZh;
            if (!WorldProfileStore.IsWritable) return WorldProfileAdminRules.NotWritableZh;
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            bool ok = WorldIdentityHost.UnbindPlayer(playerId, WorldProfileAdminRules.PanelUnbindReason, actor ?? "", nowUnix);
            if (!ok) return WorldProfileAdminRules.UnbindNotBoundZh;
            WorldProfileRuntime.FlushForced();
            return WorldProfileAdminRules.UnbindDoneZh(playerId);
        }

        // ========================================================================================
        // 写操作 2：清除档案（单角色：该 playerId 的档案 + 其绑定；不可逆）
        // ========================================================================================

        public static string ClearProfile(string playerId, string actor)
        {
            if (!ServerReady()) return WorldProfileAdminRules.NotServerProcessZh;
            if (!WorldProfileStore.IsWritable) return WorldProfileAdminRules.NotWritableZh;
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            WorldBindingsDocument bdoc = WorldProfileStore.Bindings;
            if (doc == null) return WorldProfileAdminRules.NotWritableZh;

            List<string> keys = WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, playerId);
            int removedProfiles = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                if (WorldProfileStore.RemoveProfile(keys[i])) removedProfiles++;
            }
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            int removedBindings = 0;
            if (bdoc != null && bdoc.Find(playerId) != null)
            {
                if (WorldIdentityRules.TryUnbind(bdoc, playerId, WorldAdminManageRules.PurgeReasonDd, nowUnix))
                    removedBindings++;
            }
            if (removedBindings > 0) WorldProfileStore.MarkBindingsDirty();
            if (removedProfiles == 0 && removedBindings == 0) return WorldProfileAdminRules.NothingClearedZh;

            string detail = "removedProfiles=" + removedProfiles.ToString(CultureInfo.InvariantCulture)
                + " removedBindings=" + removedBindings.ToString(CultureInfo.InvariantCulture)
                + " via=admin_panel";
            AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge, actor ?? "", "player:" + (playerId ?? ""), "single", "ok", detail);
            WorldProfileRuntime.FlushForced();
            return WorldProfileAdminRules.ClearResultZh(playerId, removedProfiles, removedBindings);
        }

        // ========================================================================================
        // 写操作 3：清除该账号全部（按归属令牌批量；与 dd_worldpurge token:<token> 同源选择；不可逆）
        // ========================================================================================

        public static string ClearAccountByToken(string token, string actor)
        {
            if (!ServerReady()) return WorldProfileAdminRules.NotServerProcessZh;
            if (!WorldProfileStore.IsWritable) return WorldProfileAdminRules.NotWritableZh;
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            WorldBindingsDocument bdoc = WorldProfileStore.Bindings;
            if (doc == null) return WorldProfileAdminRules.NotWritableZh;

            List<string> keys = WorldAdminManageRules.CollectProfileKeysByToken(doc, token);
            int removedProfiles = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                if (WorldProfileStore.RemoveProfile(keys[i])) removedProfiles++;
            }
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            List<string> bindingIds = WorldAdminManageRules.CollectBindingPlayerIdsByToken(bdoc, token);
            int removedBindings = 0;
            for (int i = 0; i < bindingIds.Count; i++)
            {
                if (WorldIdentityRules.TryUnbind(bdoc, bindingIds[i], WorldAdminManageRules.PurgeReasonDd, nowUnix))
                    removedBindings++;
            }
            if (removedBindings > 0) WorldProfileStore.MarkBindingsDirty();
            if (removedProfiles == 0 && removedBindings == 0) return WorldProfileAdminRules.NothingClearedZh;

            string masked = WorldIdentityHost.MaskToken(token);
            string detail = "removedProfiles=" + removedProfiles.ToString(CultureInfo.InvariantCulture)
                + " removedBindings=" + removedBindings.ToString(CultureInfo.InvariantCulture)
                + " via=admin_panel";
            AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge, actor ?? "", "token:" + masked, "batch", "ok", detail);
            WorldProfileRuntime.FlushForced();
            return WorldProfileAdminRules.ClearAccountResultZh(masked, removedProfiles);
        }

        // ========================================================================================
        // 写操作 4：改绑/继承（旧档成长数据搬给空档新身份；旧档删、旧绑定移除；不可逆）
        // ========================================================================================

        public static string Rebind(string fromPlayerId, string toPlayerId, string actor)
        {
            if (!ServerReady()) return WorldProfileAdminRules.NotServerProcessZh;
            if (!WorldProfileStore.IsWritable) return WorldProfileAdminRules.NotWritableZh;
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            WorldBindingsDocument bdoc = WorldProfileStore.Bindings;
            if (doc == null || bdoc == null) return WorldProfileAdminRules.RebindDocNotReadyZh;

            string fromName = "";
            if (doc.Profiles != null)
            {
                for (int i = 0; i < doc.Profiles.Count; i++)
                {
                    WorldProfileEntry e = doc.Profiles[i];
                    if (e != null && string.Equals(e.PlayerId, fromPlayerId, StringComparison.Ordinal))
                    {
                        fromName = e.DisplayName ?? "";
                        break;
                    }
                }
            }

            long nowUnix = WorldProfileStore.NowUnixSeconds();
            RebindOutcome o = WorldProfileAdminRules.ApplyRebind(doc, bdoc, fromPlayerId, toPlayerId, nowUnix);
            if (!o.Ok) return o.ReasonZh;

            if (!WorldProfileStore.MarkProfileDirty(o.ToKey))
            {
                return FailRebind(fromPlayerId, toPlayerId, actor, o);
            }
            if (o.UnboundRecorded) WorldProfileStore.MarkBindingsDirty();

            string detail = "fromKey=" + o.FromKey
                + " toKey=" + o.ToKey
                + " dataKeys=" + o.MovedDataKeys.ToString(CultureInfo.InvariantCulture)
                + " foodKeys=" + o.MovedFoodKeys.ToString(CultureInfo.InvariantCulture)
                + " growthKeys=" + o.MovedGrowthKeys.ToString(CultureInfo.InvariantCulture)
                + " unbound=" + (o.UnboundRecorded ? "1" : "0");
            AdminAuditLog.Log(WorldIdentityRules.AuditOpRebind, actor ?? "", "player:" + (fromPlayerId ?? ""),
                "to:" + (toPlayerId ?? ""), "ok", detail);
            WorldProfileRuntime.FlushForced();

            WorldProfileEntry toEntry = doc.Find(o.ToKey);
            string toName = toEntry != null ? (toEntry.DisplayName ?? "") : "";
            return WorldProfileAdminRules.RebindDoneZh(fromName, fromPlayerId, toName, toPlayerId);
        }

        /// <summary>改绑标脏失败：写 failed 审计并回「保存失败」（不谎报成功）。</summary>
        private static string FailRebind(string fromPlayerId, string toPlayerId, string actor, RebindOutcome o)
        {
            string detail = "fromKey=" + (o != null ? o.FromKey : "")
                + " toKey=" + (o != null ? o.ToKey : "")
                + " markDirty=failed";
            AdminAuditLog.Log(WorldIdentityRules.AuditOpRebind, actor ?? "", "player:" + (fromPlayerId ?? ""),
                "to:" + (toPlayerId ?? ""), "failed", detail);
            return WorldProfileAdminRules.SaveFailedZh;
        }

        private static bool ServerReady()
        {
            return WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess;
        }
    }
}
