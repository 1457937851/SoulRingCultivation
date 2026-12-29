using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 魂技魂环浮起宿主层（M7-05 切片三 + 工单 09 多环浮起修复）：
    // - 主动魂技释放时，该技能对应魂环（技能槽↔环序，复用 GrantFromRing 谱系）演出：
    //   A 开魂 A/H 段命中 → 原地闪烁 + 整队驻留重算（不新建环、不瞬移；含同环重复，H5 裁决）；
    //   B 开魂回落（收拢）段命中 → 滞留不闪 + 延迟 0.9s 有过渡自行落回，其余环照常落；
    //   C 落定脚底后连放（或 B 滞留多环）→ 按使用顺序紧凑排槽（最先使用最高/最大），逐个错开 0.25s 有过渡回落；
    //   同环重复释放（B/C）→ 刷新驻留并排最下（算新使用，不闪，不新增环）。
    // - 优先复用身周魂环既有槽位（CoopSyncManager 开启的 DdSoulRingOrbitController），避免同屏两枚相同环穿帮；
    //   仅开魂 0.25s 窗口内身周环未建时排队等环建好，超时（1s）仍无环才兜底新实例（与身周环不同屏共存）。
    // - 器武魂无 SpiritPrefab 虚影映射，但环演出照常（触发钩子挂 SkillSystem 主动技路径，与虚影显现解耦）。
    public static class SpiritRingFloat
    {
        // 工单 09：每玩家一枚浮起条目（使用顺序排列，槽位=列表索引；Fallback=true 表示兜底新实例）
        private sealed class FloatEntry
        {
            public int Index;          // 环序
            public GameObject Ring;    // 复用身周环 或 兜底环
            public bool Fallback;      // 是否兜底实例（transient，演出毕自毁 / 身周环建好即收）
            public bool Settle;        // true=B 滞留（尺寸保持不重排）；false=C 脚底浮起（尺寸随槽位梯度）
        }

        // 工单 09：0.25s 窗口排队条目（EnqueuedAt=入队时刻，超时按最早一条累计，重排队不重置）
        private sealed class PendingCast
        {
            public int Index;
            public int RingCount;
            public int Year;
            public float EnqueuedAt;
        }

        // 工单 09：每玩家浮起状态（槽位=Entries 列表索引，紧凑有界；无需单独槽位计数）
        private sealed class PlayerFloatState
        {
            public readonly List<FloatEntry> Entries = new List<FloatEntry>();
            public readonly List<PendingCast> Pending = new List<PendingCast>();
        }

        private static readonly Dictionary<int, PlayerFloatState> s_states = new Dictionary<int, PlayerFloatState>();
        // 切片六（C8）：浮起期间被压暗的脚底常驻环（playerInstanceId -> 环列表），最后一个浮空环落定后还原
        private static readonly Dictionary<int, List<GameObject>> s_groundDimmed = new Dictionary<int, List<GameObject>>();

        // 浮起目标高度（本地配置，越界收敛到 [0.3, 3.0]）
        public static float FloatHeight
        {
            get
            {
                if (DouluoPlugin.CfgPhantomRingFloatHeight == null) return SpiritRingFloatRules.DefaultFloatHeightMeters;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomRingFloatHeight.Value, 0.3f, 3.0f);
            }
        }

        // 浮起目标半径（本地配置，越界收敛到 [0.3, 1.5]）
        public static float FloatRadius
        {
            get
            {
                if (DouluoPlugin.CfgPhantomRingFloatRadius == null) return SpiritRingFloatRules.DefaultFloatRadiusMeters;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomRingFloatRadius.Value, 0.3f, 1.5f);
            }
        }

        // 浮起驻留秒数（本地配置，越界收敛到 [0, 5]）
        public static float HoldSeconds
        {
            get
            {
                if (DouluoPlugin.CfgPhantomRingFloatHoldSeconds == null) return SpiritRingFloatRules.DefaultHoldSeconds;
                return Mathf.Clamp(DouluoPlugin.CfgPhantomRingFloatHoldSeconds.Value, 0f, 5f);
            }
        }

        // 年份色 glow 亮起脉冲开关（本地配置）
        public static bool GlowPulseEnabled
        {
            get { return DouluoPlugin.CfgPhantomRingGlowPulse == null || DouluoPlugin.CfgPhantomRingGlowPulse.Value; }
        }

        // 魂技释放 → 该技能对应魂环浮起（器武魂无虚影映射也照常；被动/真身天然到不了这里）
        public static void OnSkillCast(SoulState soul, LearnedSkill skill, Player player)
        {
            if (soul == null || skill == null || player == null) return;
            if (player.IsDead()) return;
            // 防御性锁契约：只认主动技（钩子挂在 CastSkill 成功后，天然已是主动技）
            if (!SpiritRingFloatRules.RingFloatTriggersForActiveSkill(skill.Type)) return;

            int index = SpiritRingFloatRules.RingIndexForSkill(skill.Order, skill.Slot);
            int ringCount = soul.Rings != null ? soul.Rings.Count : 0;
            index = SpiritRingFloatRules.ClampRingIndex(index, ringCount);
            if (index < 0)
            {
                // 切片六（C7）排障日志：器武魂等若在此提前返回，说明环序推导/环数不匹配
                DouluoPlugin.Log.LogWarning("[RingFloat] skip (index<0): soul=" + (soul.SoulId ?? "") + " type=" + (skill.Type ?? "")
                    + " order=" + skill.Order + " slot=" + skill.Slot + " rings=" + ringCount);
                return;
            }

            int year = 0;
            if (index < ringCount && soul.Rings[index] != null) year = Mathf.Max(0, soul.Rings[index].Year);
            FloatForPlayer(player, index, ringCount, year);
        }

        /// <summary>
        /// 远端玩家魂技环浮起（切片四 RPC 接收端）：年份从该玩家 ZDO RingYears 取，环序由 order/slot 自算。
        /// 本地玩家广播自收在 RPC 处理层已跳过，这里再防御一次；魂环浮动现行口径=放魂技只浮起魂环（虚影仅在开魂 U 一次性亮相，切片十c 已删魂技触发虚影）。
        /// </summary>
        public static void OnRemoteSkillCast(Player player, int order, int slot, int[] ringYears)
        {
            if (player == null) return;
            if (player == Player.m_localPlayer) return; // 防双播（本地玩家走 OnSkillCast）
            if (player.IsDead()) return;

            int index;
            int year;
            if (!SpiritRingFloatRules.TryResolveRemoteFloatTarget(order, slot, ringYears, out index, out year)) return;

            int ringCount = ringYears != null ? ringYears.Length : 0;
            FloatForPlayer(player, index, ringCount, year);
        }

        private static void FloatForPlayer(Player player, int index, int ringCount, int year)
        {
            FloatForPlayer(player, index, ringCount, year, Time.time);
        }

        // 环浮起公共核心（本地/远端共用）：按命中环当前状态行事 A/B/C，绝不瞬移回脚底重升
        private static void FloatForPlayer(Player player, int index, int ringCount, int year, float enqueuedAt)
        {
            int pid = player.GetInstanceID();
            var state = GetOrCreateState(pid);

            // 同环复放判定（A 分支无重复判定，见 H5 裁决；此处仅用于 B/C 排底与兜底刷新）
            int existingSlot = SpiritRingFloatRules.FindFloatingSlot(FloatingIndicesOf(state), index);

            GameObject ring = FindOrbitRing(player, index);
            if (ring == null)
            {
                if (existingSlot >= 0)
                {
                    var e = state.Entries[existingSlot];
                    if (e.Fallback)
                    {
                        // 兜底环复放（身周环仍未建）：刷新兜底驻留即可，不排队。
                        var eCtl = e.Ring != null ? e.Ring.GetComponent<DdSoulRingOrbitController>() : null;
                        if (eCtl != null) eCtl.RefreshFloatHold();
                        return;
                    }
                    // 幽灵条目（身周环被外部销毁但条目残留）→ 清理后排队
                    state.Entries.RemoveAt(existingSlot);
                }
                // 工单 09：开魂后身周环未建窗口（≤0.25s）→ 排队等环建好，不再新建临时重复环
                state.Pending.Add(new PendingCast { Index = index, RingCount = ringCount, Year = year, EnqueuedAt = enqueuedAt });
                DouluoPlugin.Log.LogInfo("[RingFloat] queued pid=" + pid + " index=" + index + " (orbit rings not ready)");
                return;
            }

            var ctl = ring.GetComponent<DdSoulRingOrbitController>();
            if (ctl == null)
            {
                DouluoPlugin.Log.LogWarning("[RingFloat] no orbit controller on ring pid=" + pid + " index=" + index);
                return;
            }

            var phase = ctl.CurrentOrbitPhase;

            // G1：兜底换复用 / 身周环被外部销毁（幽灵）→ 按「新环」处理并销毁旧兜底对象（杜绝双环同屏/幽灵条目占槽）
            bool wasFloating = existingSlot >= 0;
            bool oldFallback = false;
            bool oldRingActive = false;
            if (wasFloating)
            {
                var old = state.Entries[existingSlot];
                oldFallback = old.Fallback;
                var oldCtl = old.Ring != null ? old.Ring.GetComponent<DdSoulRingOrbitController>() : null;
                oldRingActive = oldCtl != null && oldCtl.FloatUpActive;
            }
            bool treatAsNew = SpiritRingFloatRules.TreatAsNewCast(wasFloating, oldFallback, oldRingActive);
            bool retarget = wasFloating && !treatAsNew; // 仅「身周环正常浮起中」的复放才 Retarget

            if (!treatAsNew && !ctl.FloatUpActive && phase == DdSoulRingOrbitController.OrbitPhase.InAir)
            {
                // A：开魂 A/H 段（未被魂技浮起、非兜底换复用）命中 → 原地闪烁 + 整队驻留重算。含同环重复（H5 裁决）
                ctl.StartBlink();
                ResetTeamHold(player);
                DouluoPlugin.Log.LogInfo("[RingFloat] A hold-reset pid=" + pid + " index=" + index);
                return;
            }

            // B/C：槽位紧凑分配（A1）。同环复放排最下（算新使用），新环追加末尾；槽位=列表索引，有界。
            bool settle;
            if (treatAsNew)
            {
                settle = phase == DdSoulRingOrbitController.OrbitPhase.Collapsing; // 兜底换复用/幽灵：按当前 orbit phase 定
            }
            else if (wasFloating)
            {
                settle = state.Entries[existingSlot].Settle; // 正常复放：保留原路径（B 滞留 / C 浮起）
            }
            else
            {
                settle = phase == DdSoulRingOrbitController.OrbitPhase.Collapsing;
            }

            if (wasFloating)
            {
                var old = state.Entries[existingSlot];
                state.Entries.RemoveAt(existingSlot); // 移除旧位置（剩余相对序保持，等价 Core RemoveFloatOrder）
                if (old.Fallback && old.Ring != null) UnityEngine.Object.Destroy(old.Ring); // G1：销毁旧兜底环对象
            }
            state.Entries.Add(new FloatEntry { Index = index, Ring = ring, Fallback = false, Settle = settle });
            int slot = state.Entries.Count - 1; // 槽位=列表索引（最新=最下）

            float restH = SoulRingOrbitTimeline.PersistentBaseHeight(index, ringCount);
            float restR = PersistentRestRadius(index, ringCount);

            if (settle)
            {
                // B：回落（收拢）段命中 → 滞留不闪 + 延迟 0.9s 有过渡自行落回
                float hold = SpiritRingFloatRules.HoldSecondsForSlot(SpiritRingFloatRules.DefaultHoldSeconds, slot);
                if (retarget)
                {
                    // 复放 B（身周环正常浮起中）：从浮起当前位过渡到新槽位（尺寸保持不重排，r2 ④）
                    float targetH = SpiritRingFloatRules.FloatSlotHeight(FloatHeight, slot);
                    ctl.RetargetFloat(targetH, ctl.FloatTargetRadius, restH, restR, hold);
                }
                else
                {
                    // 新 B 滞留：停止下落（太高停在当前塌缩高度），太低则回浮起高度；多环在场向槽位梯收敛
                    float startH = ctl.WorldHeight;
                    float startR = ctl.WorldRadius;
                    float targetH = slot == 0
                        ? Mathf.Max(ctl.WorldHeight, FloatHeight)
                        : SpiritRingFloatRules.FloatSlotHeight(FloatHeight, slot);
                    ctl.StartSettle(startH, startR, targetH, startR, restH, restR, hold);
                }
                DouluoPlugin.Log.LogInfo("[RingFloat] B settle pid=" + pid + " index=" + index + " slot=" + slot);
            }
            else
            {
                // C：落定脚底 → 浮起至槽位高度（高度/尺寸随槽位梯度，最先最大），逐个错开回落（最先先落）；不闪
                float slotHeight = SpiritRingFloatRules.FloatSlotHeight(FloatHeight, slot);
                float slotRadius = SpiritRingFloatRules.FloatSlotRadius(MaxConeRadius(ringCount), slot);
                float cHold = SpiritRingFloatRules.HoldSecondsForSlot(HoldSeconds, slot);
                if (retarget)
                    ctl.RetargetFloat(slotHeight, slotRadius, restH, restR, cHold); // 复放排底（正常浮起中）：从当前位有过渡到最下
                else
                    ctl.StartFloatUp(slotHeight, slotRadius, restH, restR, cHold, transient: false, destroyOnDone: false);
                DouluoPlugin.Log.LogInfo("[RingFloat] C float pid=" + pid + " index=" + index + " slot=" + slot + " h=" + slotHeight.ToString("0.00") + " r=" + slotRadius.ToString("0.00"));
            }

            // 重排对齐其他条目（复放/离栈导致的前移升高），平滑过渡减跳动
            RealignFloatingSlots(player, state, ringCount, ring);
            RefreshGroundDim(player);
        }

        // 工单 09（A1）：槽位紧凑重排对齐——遍历浮空条目，让槽位（列表索引）变化者从当前世界位有过渡升/降到新目标（减跳动）
        private static void RealignFloatingSlots(Player player, PlayerFloatState state, int ringCount, GameObject excludeRing)
        {
            float maxConeRadius = MaxConeRadius(ringCount);
            for (int i = 0; i < state.Entries.Count; i++)
            {
                var e = state.Entries[i];
                if (e.Ring == null || ReferenceEquals(e.Ring, excludeRing)) continue;
                if (e.Fallback) continue; // 兜底环不参与槽位重排（很快被收掉，rest 口径也不同）
                var ctl = e.Ring.GetComponent<DdSoulRingOrbitController>();
                if (ctl == null || !ctl.FloatUpActive) continue;

                float targetH = SpiritRingFloatRules.FloatSlotHeight(FloatHeight, i);
                float targetR = e.Settle ? ctl.FloatTargetRadius : SpiritRingFloatRules.FloatSlotRadius(maxConeRadius, i);
                float restH = SoulRingOrbitTimeline.PersistentBaseHeight(e.Index, ringCount);
                float restR = PersistentRestRadius(e.Index, ringCount);
                // G4：B 环 hold 源统一为 DefaultHoldSeconds（与主路 B 口径一致），C 环用配置 HoldSeconds
                float hold = e.Settle
                    ? SpiritRingFloatRules.HoldSecondsForSlot(SpiritRingFloatRules.DefaultHoldSeconds, i)
                    : SpiritRingFloatRules.HoldSecondsForSlot(HoldSeconds, i);
                // 仅当目标变化时才 Retarget（避免无谓重置驻留计时）
                if (Mathf.Abs(ctl.FloatTargetHeight - targetH) > 0.001f || Mathf.Abs(ctl.FloatTargetRadius - targetR) > 0.001f)
                {
                    ctl.RetargetFloat(targetH, targetR, restH, restR, hold);
                }
            }
        }

        // 工单 09（R4）：开魂倒锥顶环半径（当前环数）
        private static float MaxConeRadius(int ringCount)
        {
            return SoulRingOrbitTimeline.ConeRadiusBaseMeters + (Mathf.Max(1, ringCount) - 1) * SoulRingOrbitTimeline.ConeRadiusStepMeters;
        }

        // 该环序脚底常驻窄槽半径（回落归位）
        private static float PersistentRestRadius(int index, int ringCount)
        {
            return SoulRingOrbitTimeline.PersistentRadiusBaseMeters + index * SoulRingOrbitTimeline.PersistentRadiusStepMeters;
        }

        // 工单 09（A）：整队驻留重算——把全体身周环的驻留终点从现在起再延 holdSeconds 秒（控制器层，不动时间轴签名）
        private static void ResetTeamHold(Player player)
        {
            var list = CoopSyncManager.OrbitRingObjectsFor(player);
            if (list == null || list.Count == 0) return;
            float hold = DouluoPlugin.OrbitHoldSeconds;
            for (int i = 0; i < list.Count; i++)
            {
                var ctl = list[i] != null ? list[i].GetComponent<DdSoulRingOrbitController>() : null;
                if (ctl != null) ctl.ResetHoldFromCurrent(hold);
            }
        }

        // 工单 09：重放 0.25s 窗口排队 / 收兜底 / 超时兜底；由 CoopSyncManager.TickVisualMirror 每 0.25s 调用
        public static void PumpPendingFloats()
        {
            var players = Player.GetAllPlayers();
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                var state = GetOrNullState(p.GetInstanceID());
                if (state == null) continue;
                PumpPlayer(p, state);
            }
        }

        private static void PumpPlayer(Player player, PlayerFloatState state)
        {
            int pid = player.GetInstanceID();

            // 防御（F1）：阵亡 / 关魂（身周魂环演出已停）→ 清空该玩家浮起状态，杜绝给关魂玩家建兜底环
            if (player.IsDead() || !CoopSyncManager.IsOrbitSoulActive(player))
            {
                ClearPlayerState(pid);
                return;
            }

            bool ringsReady = CoopSyncManager.OrbitRingObjectsFor(player).Count > 0;

            // 兜底环与身周环不得同屏共存：身周环一旦建好立即收掉兜底
            if (ringsReady)
            {
                for (int i = state.Entries.Count - 1; i >= 0; i--)
                {
                    var e = state.Entries[i];
                    if (!e.Fallback) continue;
                    if (e.Ring != null) UnityEngine.Object.Destroy(e.Ring);
                    state.Entries.RemoveAt(i);
                }
            }

            // 重放排队（身周环已建好）；重排队条目保留原始 EnqueuedAt，超时不重置
            if (ringsReady && state.Pending.Count > 0)
            {
                var pending = state.Pending.ToArray();
                state.Pending.Clear();
                foreach (var pc in pending)
                {
                    FloatForPlayer(player, pc.Index, pc.RingCount, pc.Year, pc.EnqueuedAt);
                }
                return;
            }

            // 超时兜底：最早一条排队超 1s 仍无身周环 → 建兜底实例（其余继续排队）
            if (!ringsReady && state.Pending.Count > 0
                && Time.time - state.Pending[0].EnqueuedAt >= SpiritRingFloatRules.QueueFallbackTimeoutSeconds)
            {
                var pc = state.Pending[0];
                state.Pending.RemoveAt(0);

                GameObject fb = BuildFallback(player, pc.Index, pc.RingCount, pc.Year);
                if (fb != null)
                {
                    int slot = state.Entries.Count; // 紧凑槽位=列表索引（追加前，有界）
                    var ctl = fb.GetComponent<DdSoulRingOrbitController>();
                    if (ctl != null)
                    {
                        float slotHeight = SpiritRingFloatRules.FloatSlotHeight(FloatHeight, slot);
                        float hold = SpiritRingFloatRules.HoldSecondsForSlot(HoldSeconds, slot); // H6：多兜底也逐个错开回落
                        ctl.StartFloatUp(slotHeight, FloatRadius, 0f, FloatRadius, hold, transient: true, destroyOnDone: true);
                    }
                    state.Entries.Add(new FloatEntry { Index = pc.Index, Ring = fb, Fallback = true, Settle = false });
                    DouluoPlugin.Log.LogInfo("[RingFloat] fallback built pid=" + pid + " index=" + pc.Index + " slot=" + slot + " (timeout)");
                }
            }
        }

        // 切片六（C8）+ R3：压暗集合=仅脚底常驻态(ground phase)环（空中环永不压暗）
        private static void RefreshGroundDim(Player player)
        {
            RestoreGroundRings(player);
            var state = GetOrNullState(player.GetInstanceID());
            if (state == null || state.Entries.Count == 0) return; // 无魂技浮起则不压暗

            var list = CoopSyncManager.OrbitRingObjectsFor(player);
            if (list == null || list.Count == 0) return;

            var dimmed = new List<GameObject>();
            // R3：压暗集合=仅脚底常驻态(ground phase)环；空中环（开魂升空/驻留/回落、魂技浮起、A 闪烁）永不压暗。
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null) continue;
                var ctl = r.GetComponent<DdSoulRingOrbitController>();
                if (ctl == null) continue;
                if (ctl.CurrentOrbitPhase != DdSoulRingOrbitController.OrbitPhase.Grounded) continue;
                ctl.SetGroundDim(SpiritRingFloatRules.GroundDimAlpha);
                dimmed.Add(r);
            }
            if (dimmed.Count > 0) s_groundDimmed[player.GetInstanceID()] = dimmed;
        }

        // 还原被压暗的脚底常驻环
        private static void RestoreGroundRings(Player player)
        {
            List<GameObject> dimmed;
            if (!s_groundDimmed.TryGetValue(player.GetInstanceID(), out dimmed)) return;
            for (int i = 0; i < dimmed.Count; i++)
            {
                var r = dimmed[i];
                if (r == null) continue;
                var ctl = r.GetComponent<DdSoulRingOrbitController>();
                if (ctl != null) ctl.SetGroundDim(1f);
            }
            s_groundDimmed.Remove(player.GetInstanceID());
        }

        // 工单 09：浮起演出自然毕（非打断）时由 DdSoulRingOrbitController 回调；移除对应条目，最后一个浮空环落定后还原脚底常驻环亮度
        public static void OnFloatFinished(Transform parent, int ringIndex)
        {
            if (parent == null) return;
            var player = parent.GetComponent<Player>();
            if (player == null) return;
            int pid = player.GetInstanceID();
            var state = GetOrNullState(pid);
            if (state == null) return;

            bool removed = false;
            for (int i = state.Entries.Count - 1; i >= 0; i--)
            {
                if (state.Entries[i].Index == ringIndex)
                {
                    state.Entries.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            if (removed)
            {
                // A1：离栈后重排剩余环（相对序保持，槽位紧凑前移），平滑过渡减跳动
                int ringCount = CoopSyncManager.OrbitRingObjectsFor(player).Count;
                RealignFloatingSlots(player, state, ringCount, null);
            }
            RefreshGroundDim(player);
            TryRemoveEmptyState(pid, state);
        }

        private static void TryRemoveEmptyState(int pid, PlayerFloatState state)
        {
            if (state.Entries.Count == 0 && state.Pending.Count == 0) s_states.Remove(pid);
        }

        // 工单 09（F1）：清空某玩家全部浮起状态（关魂/阵亡/环数变更/离场）。销毁兜底实例、清条目/排队/槽位计数/压暗登记。
        public static void ClearPlayerState(int pid)
        {
            PlayerFloatState state;
            if (s_states.TryGetValue(pid, out state))
            {
                for (int i = 0; i < state.Entries.Count; i++)
                {
                    var e = state.Entries[i];
                    if (e.Fallback && e.Ring != null) UnityEngine.Object.Destroy(e.Ring);
                }
                state.Entries.Clear();
                state.Pending.Clear();
                s_states.Remove(pid);
            }
            s_groundDimmed.Remove(pid); // 脚底常驻环随 DestroyOrbitRings 一并销毁，清压暗登记即可
        }

        private static List<int> FloatingIndicesOf(PlayerFloatState state)
        {
            var idx = new List<int>(state.Entries.Count);
            for (int i = 0; i < state.Entries.Count; i++) idx.Add(state.Entries[i].Index);
            return idx;
        }

        // 找该玩家身周魂环既有槽位（环序 index 对应第 index 枚环）；无则返回 null
        private static GameObject FindOrbitRing(Player player, int index)
        {
            var list = CoopSyncManager.OrbitRingObjectsFor(player);
            if (list == null || index < 0 || index >= list.Count) return null;
            return list[index];
        }

        // 无身周环兜底：新实例（面纹魔法阵态），不走身周时间轴，只走浮起演出，演出毕自毁
        private static GameObject BuildFallback(Player player, int index, int ringCount, int year)
        {
            var ring = SoulRingVisual.Create(year, FloatRadius, index);
            if (ring == null) return null;
            ring.name = "dd_ring_float_fallback_" + index;
            ring.transform.SetParent(player.transform, false);
            ring.transform.localRotation = Quaternion.identity;
            var spin = ring.GetComponent<DdSoulRingSpin>();
            if (spin != null) spin.enabled = false; // 位置/旋转全交浮起演出，杜绝 Spin 的微浮/自转干扰
            var ctl = ring.GetComponent<DdSoulRingOrbitController>();
            if (ctl != null)
            {
                ctl.RingIndex = index;
                ctl.RingCount = ringCount;
                ctl.DriveTimeline = false; // 兜底实例不走身周时间轴
                ctl.enabled = true;
            }
            return ring;
        }

        private static PlayerFloatState GetOrCreateState(int pid)
        {
            PlayerFloatState state;
            if (!s_states.TryGetValue(pid, out state))
            {
                state = new PlayerFloatState();
                s_states[pid] = state;
            }
            return state;
        }

        private static PlayerFloatState GetOrNullState(int pid)
        {
            PlayerFloatState state;
            s_states.TryGetValue(pid, out state);
            return state;
        }

        // 清场全部浮起状态（换世界）；兜底实例销毁，复用槽位交还时间轴（EndFloatUp 由换世界销毁环对象自然完成）
        public static void ResetAll()
        {
            foreach (var kv in s_states)
            {
                var state = kv.Value;
                for (int i = 0; i < state.Entries.Count; i++)
                {
                    var e = state.Entries[i];
                    if (e.Fallback && e.Ring != null) UnityEngine.Object.Destroy(e.Ring);
                }
                state.Entries.Clear();
                state.Pending.Clear();
            }
            s_states.Clear();
            s_groundDimmed.Clear(); // 换世界：脚底常驻环随 CoopSyncManager 一并销毁，清空压暗登记即可
        }
    }
}
