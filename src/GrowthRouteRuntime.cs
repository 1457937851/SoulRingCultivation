using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线（Growth Route）· B2（2026-12-23，spec §4.1 / §2.4~§2.6）：宿主运行态唯一读写口。
    // 分层：纯规则全在 Core（GrowthRouteModel / GrowthRouteCodec / WorldGrowthProfileRules /
    //   WorldMutationRules op 21/22 / WorldMutationDiffRules.DeriveGrowthIntents）；
    //   本文件只做「从哪儿读、往哪儿写」的两分支路由（与 WorldFoodProfileRules 双层分工同构）：
    //     · 服务器进程（单人 / 房主）：直写 WorldProfileStore.FindProfile(key).Growth + MarkProfileDirty
    //       （玩家主动保存点再 FlushForced，吃不到 5s 节流就行）；
    //     · 客机：写本地乐观快照 s_clientGrowth → WorldMutationRuntime.SubmitGrowthChange 差量推意图入强队列
    //       （OpSetGrowthRoute / OpSetGrowthPreset；**不新增 RPC**，复用 DdWorldMutation）。
    //   权威快照流向：ProfileSync ok 全量 / 强 ack 覆盖 / 失败回滚三处由 WorldMutationRuntime 调
    //   ApplyAuthoritativeGrowth 投影回本地（与 food 对称）。
    // 零 catch（Gate b 新文件额度 0）：磁盘异常向上抛给调用方既有 catch 收口；所有失败走返回值 + message。
    // 零 IO / 零 Task / 零 Thread / 零 async（单线程前提，spec §2.6）。
    // ============================================================================================
    public static class GrowthRouteRuntime
    {
        private const string LogPrefix = "[GrowthRoute] ";

        /// <summary>审计 op 名：路线所属武魂与当前武魂不符（一次性，按无路线处理）。</summary>
        public const string AuditOpWuhunMismatch = "growth_route_wuhun_mismatch";

        // 客机会话态（乐观 / 当前生效的 growth 七键快照）；服务器进程不读它（直读世界档案）。
        private static readonly Dictionary<string, string> s_clientGrowth =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static bool s_wuhunMismatchLogged;

        // ---- 「当前预设」会话态（B7 · T2，2026-12-23，spec §3.1「当前高亮」）----
        // 记「上次 apply（TryApplyPreset）或保存（TrySavePreset）落到的预设号」（1..6；0 = 无高亮）。
        // 纯面板高亮用：**不落盘、不进 WorldProfile**（无换包边界）；换世界清场。
        private static int s_currentPresetIndex;
        private static string s_currentPresetSoulId = "";

        // ---- 诊断面 ----
        public static bool HasClientSnapshot { get { return s_clientGrowth.Count > 0; } }

        /// <summary>退世界 / 重登清场（由 WorldProfileRuntime.ResetOnExitWorldState 调用）。</summary>
        public static void ResetOnExitWorldState()
        {
            s_clientGrowth.Clear();
            s_wuhunMismatchLogged = false;
            s_currentPresetIndex = 0;
            s_currentPresetSoulId = "";
        }

        /// <summary>
        /// 客机权威 growth 快照投影（WorldMutationRuntime 在 ProfileSync ok / 强 ack / 回滚三处调用）。
        /// 整体替换本地会话快照（只取 7 个固定键）。
        /// </summary>
        public static void ApplyAuthoritativeGrowth(IDictionary<string, string> growth)
        {
            s_clientGrowth.Clear();
            WorldGrowthProfileRules.CopyInto(s_clientGrowth, growth);
        }

        // ========================================================================================
        // 读（零 IO、零 catch）
        // ========================================================================================

        /// <summary>
        /// 当前玩家路线（只含路线部分；WuhunId 与 soul.SoulId 不符 / 无路线 / 无武魂 ⇒ 空模型）。
        /// B3 授予链的唯一读口（只读、零 IO、零 catch）。
        /// </summary>
        public static GrowthRouteState CurrentRoute(SoulState soul)
        {
            var empty = new GrowthRouteState();
            if (soul == null) return empty;
            IDictionary<string, string> growth = ReadGrowthMap();
            if (growth == null) return empty;
            GrowthRouteState route = WorldGrowthProfileRules.DecodeRoute(growth);
            if (string.IsNullOrEmpty(route.WuhunId)) return empty;
            if (!string.Equals(route.WuhunId, soul.SoulId ?? "", StringComparison.Ordinal))
            {
                LogWuhunMismatchOnce(route.WuhunId, soul.SoulId);
                return empty;
            }
            return route;
        }

        /// <summary>整份状态（路线 + 6 个预设；路线部分同 <see cref="CurrentRoute"/> 口径——不符当前武魂按空）。</summary>
        public static GrowthRouteState CurrentState(SoulState soul)
        {
            IDictionary<string, string> growth = ReadGrowthMap();
            if (growth == null) return new GrowthRouteState();
            GrowthRouteState state = WorldGrowthProfileRules.DecodeState(growth);
            if (soul == null) return new GrowthRouteState();
            if (!string.IsNullOrEmpty(state.WuhunId)
                && !string.Equals(state.WuhunId, soul.SoulId ?? "", StringComparison.Ordinal))
            {
                LogWuhunMismatchOnce(state.WuhunId, soul.SoulId);
                state.WuhunId = "";
                state.Slots = GrowthRouteRules.CreateEmptySlotArray();
            }
            return state;
        }

        /// <summary>第 <paramref name="indexOneBased"/> 位预设（1..6；越界/空/未占用 ⇒ 空预设）。</summary>
        public static GrowthRoutePreset PresetAt(SoulState soul, int indexOneBased)
        {
            IDictionary<string, string> growth = ReadGrowthMap();
            if (growth == null) return new GrowthRoutePreset();
            return WorldGrowthProfileRules.DecodePreset(growth, indexOneBased);
        }

        /// <summary>当前路线线串（空串 = 无路线）；只读诊断 / 快照用。</summary>
        public static string CurrentRouteWire()
        {
            IDictionary<string, string> growth = ReadGrowthMap();
            return growth == null ? "" : WorldGrowthProfileRules.RouteWire(growth);
        }

        /// <summary>
        /// 当前生效的预设号（1..6；**0 = 无高亮**）。B7 · T2（2026-12-23）：记「上次 apply / 保存到的预设」，
        /// 纯会话态（不落盘）；只认当前武魂（换魂后旧记不亮）；改当前路线（含保存路线）或清除该预设 ⇒ 归 0。
        /// </summary>
        public static int CurrentPresetIndex(SoulState soul)
        {
            if (s_currentPresetIndex < 1 || s_currentPresetIndex > GrowthRouteRules.MaxPresets) return 0;
            if (soul == null) return 0;
            if (!string.Equals(s_currentPresetSoulId, soul.SoulId ?? "", StringComparison.Ordinal)) return 0;
            return s_currentPresetIndex;
        }

        private static void SetCurrentPreset(SoulState soul, int indexOneBased)
        {
            s_currentPresetSoulId = soul != null ? (soul.SoulId ?? "") : "";
            s_currentPresetIndex = indexOneBased >= 1 && indexOneBased <= GrowthRouteRules.MaxPresets ? indexOneBased : 0;
        }

        // ========================================================================================
        // 写（唯一入口；服务器直写 / 客机乐观 + 强队列）
        // ========================================================================================

        /// <summary>把第 <paramref name="slot"/> 槽设为 <paramref name="skillId"/>（空串＝清该槽）。</summary>
        public static bool TrySetRouteSlot(SoulState soul, int slot, string skillId, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (IsWriteBlocked(soul, out message)) return false;
            if (!soul.IsAwakened) { message = "尚未觉醒武魂"; return false; }
            if (!GrowthRouteRules.IsRouteSlot(slot))
            {
                message = slot == GrowthRouteRules.TrueBodySlot
                    ? "第 7 魂技固定为武魂真身，不可排入路线"
                    : "槽位超出范围（1..9 且不含 7）";
                return false;
            }
            string id = (skillId ?? "").Trim();
            if (id.Length > 0 && !GrowthRouteRules.IsValidSkillId(id))
            {
                message = "技能 id 不合法（超长或含空白/控制字符）";
                return false;
            }
            if (id.Length > 0 && IsSlotAcquired(soul, slot))
            {
                message = "第 " + slot.ToString(CultureInfo.InvariantCulture) + " 魂技已获得，路线不可改";
                return false;
            }
            IDictionary<string, string> growth = ReadGrowthMap();
            GrowthRouteState route = RouteForSoul(soul, growth);
            GrowthRouteRules.SetSlot(route.Slots, slot, id);
            string wire, error;
            if (!GrowthRouteCodec.TryEncodeRoute(route, out wire, out error))
            {
                message = "成长路线不合法：" + (error ?? "");
                return false;
            }
            bool saved = TryWriteRouteWire(soul, wire, true, out message);
            if (saved) SetCurrentPreset(soul, 0); // 改单槽 = 当前路线已偏离预设 ⇒ 取消高亮
            return saved;
        }

        /// <summary>清掉第 <paramref name="slot"/> 槽的路线安排。</summary>
        public static bool TryClearRouteSlot(SoulState soul, int slot, out string message)
        {
            return TrySetRouteSlot(soul, slot, "", out message);
        }

        /// <summary>
        /// 主面板「保存」：整张草稿槽位表一次写入（WuhunId = soul.SoulId）。已获得槽不可改（保留现状）；
        /// 第 7 槽有值 / 非法 skillId ⇒ 拒（整张不写）。
        /// </summary>
        public static bool TrySaveRoute(SoulState soul, string[] draftSlots, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (IsWriteBlocked(soul, out message)) return false;
            if (!soul.IsAwakened) { message = "尚未觉醒武魂"; return false; }
            if (!string.IsNullOrEmpty(GrowthRouteRules.GetSlot(draftSlots, GrowthRouteRules.TrueBodySlot)))
            {
                message = "第 7 魂技固定为武魂真身，不可排入路线";
                return false;
            }
            IDictionary<string, string> growth = ReadGrowthMap();
            GrowthRouteState current = RouteForSoul(soul, growth);
            var next = new GrowthRouteState { WuhunId = soul.SoulId ?? "" };
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                if (slot == GrowthRouteRules.TrueBodySlot) continue;
                if (IsSlotAcquired(soul, slot))
                {
                    GrowthRouteRules.SetSlot(next.Slots, slot, GrowthRouteRules.GetSlot(current.Slots, slot));
                    continue;
                }
                string v = (GrowthRouteRules.GetSlot(draftSlots, slot) ?? "").Trim();
                if (v.Length > 0 && !GrowthRouteRules.IsValidSkillId(v))
                {
                    message = "第 " + slot.ToString(CultureInfo.InvariantCulture) + " 槽技能 id 不合法";
                    return false;
                }
                GrowthRouteRules.SetSlot(next.Slots, slot, v);
            }
            string wire, error;
            if (!GrowthRouteCodec.TryEncodeRoute(next, out wire, out error))
            {
                message = "成长路线不合法：" + (error ?? "");
                return false;
            }
            bool saved = TryWriteRouteWire(soul, wire, true, out message);
            if (saved) SetCurrentPreset(soul, 0); // 保存的是「当前路线」本身（非预设）⇒ 取消高亮
            return saved;
        }

        /// <summary>保存一条预设到第 <paramref name="indexOneBased"/> 位（1..6；空预设 = 清除该位）。</summary>
        public static bool TrySavePreset(SoulState soul, int indexOneBased, GrowthRoutePreset preset, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (IsWriteBlocked(soul, out message)) return false;
            if (indexOneBased < 1 || indexOneBased > GrowthRouteRules.MaxPresets)
            {
                message = "预设编号超出范围（1..6）";
                return false;
            }
            string wire = "";
            if (preset != null && !GrowthRouteRules.IsEmptyPreset(preset))
            {
                if (!GrowthRouteRules.IsValidWuhunId(preset.WuhunId))
                {
                    message = "预设缺少合法武魂 id";
                    return false;
                }
                string error;
                if (!GrowthRouteCodec.TryEncodePreset(preset, out wire, out error))
                {
                    message = "预设不合法：" + (error ?? "");
                    return false;
                }
            }
            bool saved = TryWritePresetWire(soul, indexOneBased, wire, true, out message);
            if (saved)
            {
                // B7 · T2：保存到的预设记为「当前预设」（空 wire = 清除该位 ⇒ 若原是当前则取消高亮）
                if (string.IsNullOrEmpty(wire))
                {
                    if (CurrentPresetIndex(soul) == indexOneBased) SetCurrentPreset(soul, 0);
                }
                else SetCurrentPreset(soul, indexOneBased);
            }
            return saved;
        }

        /// <summary>
        /// 「保存到预设」：把当前路线原样存为第 <paramref name="indexOneBased"/> 位预设。
        /// （B5 · m5：面板改走 <see cref="TrySaveSlotsAsPreset"/>（草稿直存、不提交当前路线）；本入口保留供脚本/未来使用。）
        /// </summary>
        public static bool TrySaveCurrentRouteAsPreset(SoulState soul, int indexOneBased, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            GrowthRouteState route = CurrentRoute(soul);
            if (GrowthRouteRules.IsEmptyRoute(route))
            {
                message = "当前没有可保存的成长路线";
                return false;
            }
            var preset = new GrowthRoutePreset { WuhunId = route.WuhunId ?? "" };
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                GrowthRouteRules.SetSlot(preset.Slots, slot, GrowthRouteRules.GetSlot(route.Slots, slot));
            }
            return TrySavePreset(soul, indexOneBased, preset, out message);
        }

        /// <summary>
        /// B5 · m5（2026-12-23）：把槽位表（草稿）直接存为第 <paramref name="indexOneBased"/> 位预设 ——
        /// **不动当前路线**（旧的「先提交草稿再存预设」会瞒着玩家改当前路线）。
        /// 第 7 槽忽略（不入预设，与路线同口径）；槽值非法 ⇒ 拒整条；空预设 ⇒ 拒。
        /// </summary>
        public static bool TrySaveSlotsAsPreset(SoulState soul, int indexOneBased, string[] slots, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (!soul.IsAwakened) { message = "尚未觉醒武魂"; return false; }
            var preset = new GrowthRoutePreset { WuhunId = soul.SoulId ?? "" };
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                if (slot == GrowthRouteRules.TrueBodySlot) continue;
                string v = (GrowthRouteRules.GetSlot(slots, slot) ?? "").Trim();
                if (v.Length > 0 && !GrowthRouteRules.IsValidSkillId(v))
                {
                    message = "第 " + slot.ToString(CultureInfo.InvariantCulture) + " 槽技能 id 不合法";
                    return false;
                }
                GrowthRouteRules.SetSlot(preset.Slots, slot, v);
            }
            if (GrowthRouteRules.IsEmptyPreset(preset))
            {
                message = "当前没有可保存的成长路线";
                return false;
            }
            return TrySavePreset(soul, indexOneBased, preset, out message);
        }

        /// <summary>清除第 <paramref name="indexOneBased"/> 位预设（1..6）。</summary>
        public static bool TryClearPreset(SoulState soul, int indexOneBased, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (IsWriteBlocked(soul, out message)) return false;
            if (indexOneBased < 1 || indexOneBased > GrowthRouteRules.MaxPresets)
            {
                message = "预设编号超出范围（1..6）";
                return false;
            }
            bool cleared = TryWritePresetWire(soul, indexOneBased, "", true, out message);
            if (cleared && CurrentPresetIndex(soul) == indexOneBased) SetCurrentPreset(soul, 0);
            return cleared;
        }

        /// <summary>
        /// 点预设数字把预设内容装回当前路线：预设须属当前武魂；已获得槽跳过并保留现状（spec §2.6）。
        /// 池/门槛/重复过滤属面板层（§5.4 灰原因），本层不做。
        /// </summary>
        public static bool TryApplyPreset(SoulState soul, int indexOneBased, out string message)
        {
            if (soul == null) { message = "没有魂力状态"; return false; }
            if (IsWriteBlocked(soul, out message)) return false;
            if (!soul.IsAwakened) { message = "尚未觉醒武魂"; return false; }
            if (indexOneBased < 1 || indexOneBased > GrowthRouteRules.MaxPresets)
            {
                message = "预设编号超出范围（1..6）";
                return false;
            }
            IDictionary<string, string> growth = ReadGrowthMap();
            GrowthRoutePreset preset = growth == null
                ? new GrowthRoutePreset()
                : WorldGrowthProfileRules.DecodePreset(growth, indexOneBased);
            if (GrowthRouteRules.IsEmptyPreset(preset))
            {
                message = "第 " + indexOneBased.ToString(CultureInfo.InvariantCulture) + " 位预设为空";
                return false;
            }
            if (!string.Equals(preset.WuhunId, soul.SoulId ?? "", StringComparison.Ordinal))
            {
                message = "该预设属于 " + preset.WuhunId + "，切回该武魂后可用";
                return false;
            }
            GrowthRouteState current = RouteForSoul(soul, growth);
            var next = new GrowthRouteState { WuhunId = soul.SoulId ?? "" };
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                if (slot == GrowthRouteRules.TrueBodySlot) continue;
                if (IsSlotAcquired(soul, slot))
                {
                    GrowthRouteRules.SetSlot(next.Slots, slot, GrowthRouteRules.GetSlot(current.Slots, slot));
                    continue;
                }
                GrowthRouteRules.SetSlot(next.Slots, slot, GrowthRouteRules.GetSlot(preset.Slots, slot));
            }
            string wire, error;
            if (!GrowthRouteCodec.TryEncodeRoute(next, out wire, out error))
            {
                message = "成长路线不合法：" + (error ?? "");
                return false;
            }
            bool applied = TryWriteRouteWire(soul, wire, true, out message);
            if (applied) SetCurrentPreset(soul, indexOneBased); // B7 · T2：apply 到的预设 = 当前预设（暗橙加粗高亮）
            return applied;
        }

        // ---------------- 生命周期（spec §2.5）：换魂 / 洗练 / 觉醒清当前路线（预设保留） ----------------

        /// <summary>
        /// 换魂 / 洗练 / 觉醒成功分支调用：清空当前路线、保留预设。
        /// 服务器进程：改 entry.Growth + MarkProfileDirty（与同一事务的 Save 同步收尾，不单独 Flush）；
        /// 客机：只清本地乐观快照（服务器侧由 OpAwaken/OpReroll/OpSwitchSoul 在 Apply 里同步清 growth_route）。
        /// </summary>
        public static void OnSoulIdentityChanged(SoulState soul)
        {
            if (soul == null) return;
            if (soul.IsReadOnly || WorldProfileRuntime.IsReadOnly) return;
            if (IsServerStore())
            {
                string key = WorldProfileRuntime.LocalProfileKey;
                if (string.IsNullOrEmpty(key)) return;
                WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
                if (entry == null) return;
                if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
                if (((IDictionary<string, string>)entry.Growth).IsReadOnly) return;
                entry.Growth[WorldProfileGrowthKeys.KeyRoute] = "";
                WorldProfileStore.MarkProfileDirty(key);
                SetCurrentPreset(soul, 0); // 换魂/洗练/觉醒 ⇒ 路线清空 ⇒ 取消当前预设高亮
                return;
            }
            s_clientGrowth[WorldProfileGrowthKeys.KeyRoute] = "";
            SetCurrentPreset(soul, 0);
        }

        /// <summary>事务回滚快照：取当前路线线串（失败补偿时原样写回）。</summary>
        public static string SnapshotRouteWire(SoulState soul)
        {
            if (soul == null) return "";
            IDictionary<string, string> growth = ReadGrowthMap();
            return growth == null ? "" : WorldGrowthProfileRules.RouteWire(growth);
        }

        /// <summary>事务回滚补偿：把路线线串原样写回（服务器 entry.Growth + 标脏；客机本地快照）。</summary>
        public static void RestoreRouteWire(SoulState soul, string wire)
        {
            if (soul == null) return;
            SetCurrentPreset(soul, 0); // 回滚后的路线不保证等于原预设 ⇒ 取消高亮
            string value = wire ?? "";
            if (IsServerStore())
            {
                string key = WorldProfileRuntime.LocalProfileKey;
                if (string.IsNullOrEmpty(key)) return;
                WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
                if (entry == null) return;
                if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
                if (((IDictionary<string, string>)entry.Growth).IsReadOnly) return;
                entry.Growth[WorldProfileGrowthKeys.KeyRoute] = value;
                WorldProfileStore.MarkProfileDirty(key);
                return;
            }
            s_clientGrowth[WorldProfileGrowthKeys.KeyRoute] = value;
        }

        // ========================================================================================
        // 内部分支路由（仅本类使用）
        // ========================================================================================

        private static bool IsServerStore()
        {
            return WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess;
        }

        /// <summary>当前 growth 七键映射：服务器 = 自己档案 entry.Growth；客机 = 本地会话快照；未就绪 ⇒ null。</summary>
        private static IDictionary<string, string> ReadGrowthMap()
        {
            if (IsServerStore())
            {
                string key = WorldProfileRuntime.LocalProfileKey;
                if (string.IsNullOrEmpty(key)) return null;
                WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
                return entry != null ? entry.Growth : null;
            }
            return s_clientGrowth;
        }

        private static bool IsWriteBlocked(SoulState soul, out string message)
        {
            message = null;
            if ((soul != null && soul.IsReadOnly) || WorldProfileRuntime.IsReadOnly)
            {
                string hint = WorldProfileRuntime.ReadOnlyHintZh;
                message = string.IsNullOrEmpty(hint)
                    ? WorldMutationErrorZh.Of(WorldMutationErrorCode.ProfileReadOnly)
                    : hint;
                return true;
            }
            return false;
        }

        /// <summary>当前武魂对应的路线草稿：已有路线属当前武魂 ⇒ 用它；否则起一张该武魂的空路线。</summary>
        private static GrowthRouteState RouteForSoul(SoulState soul, IDictionary<string, string> growth)
        {
            GrowthRouteState route = growth == null ? new GrowthRouteState() : WorldGrowthProfileRules.DecodeRoute(growth);
            string soulId = soul != null ? (soul.SoulId ?? "") : "";
            if (!string.Equals(route.WuhunId ?? "", soulId, StringComparison.Ordinal))
            {
                route = new GrowthRouteState { WuhunId = soulId };
            }
            route.WuhunId = soulId;
            return route;
        }

        private static bool IsSlotAcquired(SoulState soul, int slot)
        {
            if (soul == null || string.IsNullOrEmpty(soul.LearnedSkills)) return false;
            List<SkillRefRecord> skills = SkillSystem.ParseSkillRefs(soul.LearnedSkills);
            for (int i = 0; i < skills.Count; i++)
            {
                SkillRefRecord s = skills[i];
                if (s != null && s.Slot == slot) return true;
            }
            return false;
        }

        private static bool TryWriteRouteWire(SoulState soul, string wire, bool flush, out string message)
        {
            message = null;
            string value = wire ?? "";
            if (IsServerStore())
            {
                string key = WorldProfileRuntime.LocalProfileKey;
                if (string.IsNullOrEmpty(key)) { message = "世界档案尚未就绪"; return false; }
                WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
                if (entry == null) { message = "世界档案条目不存在"; return false; }
                if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
                if (((IDictionary<string, string>)entry.Growth).IsReadOnly) { message = "成长路线子对象只读"; return false; }
                if (string.Equals(WorldGrowthProfileRules.RouteWire(entry.Growth), value, StringComparison.Ordinal))
                    return true;
                entry.Growth[WorldProfileGrowthKeys.KeyRoute] = value;
                WorldProfileStore.MarkProfileDirty(key);
                if (flush) WorldProfileRuntime.FlushForced();
                return true;
            }
            if (string.Equals(WorldGrowthProfileRules.RouteWire(s_clientGrowth), value, StringComparison.Ordinal))
                return true;
            s_clientGrowth[WorldProfileGrowthKeys.KeyRoute] = value;
            WorldMutationRuntime.SubmitGrowthChange(s_clientGrowth);
            return true;
        }

        private static bool TryWritePresetWire(SoulState soul, int indexOneBased, string wire, bool flush, out string message)
        {
            message = null;
            string key = WorldProfileGrowthKeys.PresetKey(indexOneBased);
            string value = wire ?? "";
            if (IsServerStore())
            {
                string profileKey = WorldProfileRuntime.LocalProfileKey;
                if (string.IsNullOrEmpty(profileKey)) { message = "世界档案尚未就绪"; return false; }
                WorldProfileEntry entry = WorldProfileStore.FindProfile(profileKey);
                if (entry == null) { message = "世界档案条目不存在"; return false; }
                if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
                if (((IDictionary<string, string>)entry.Growth).IsReadOnly) { message = "成长路线子对象只读"; return false; }
                if (string.Equals(WorldGrowthProfileRules.PresetWire(entry.Growth, indexOneBased), value, StringComparison.Ordinal))
                    return true;
                entry.Growth[key] = value;
                WorldProfileStore.MarkProfileDirty(profileKey);
                if (flush) WorldProfileRuntime.FlushForced();
                return true;
            }
            if (string.Equals(WorldGrowthProfileRules.PresetWire(s_clientGrowth, indexOneBased), value, StringComparison.Ordinal))
                return true;
            s_clientGrowth[key] = value;
            WorldMutationRuntime.SubmitGrowthChange(s_clientGrowth);
            return true;
        }

        private static void LogWuhunMismatchOnce(string routeWuhunId, string soulId)
        {
            if (s_wuhunMismatchLogged) return;
            s_wuhunMismatchLogged = true;
            string detail = "路线所属武魂=" + (routeWuhunId ?? "") + " 当前武魂=" + (soulId ?? "") + "，按无路线处理";
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(LogPrefix + detail);
            AdminAuditLog.Log(AuditOpWuhunMismatch, "local", "growth_route", routeWuhunId ?? "", "ignored", detail);
        }
    }
}
