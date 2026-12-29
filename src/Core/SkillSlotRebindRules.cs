using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-12c（G44 技能槽临时替换 · 覆盖层本体）：槽 → 定义身份重绑的纯规则与账本引擎。
    //
    // 分层（g44-g41-layer-schema.md §2.1 三层接线图）：
    //   第 0 层（既有）：真身期输入接管（SkillSystem.Cast 入口短路，TrueBodyInput.IsActive）；
    //   层 1（本文件）：槽 → 定义身份重绑（15s），只在第 0 层不接管时生效；
    //   层 2（后续单 G41）：真身态变体，本文件不涉及。
    // 计时口径（格 9，尘已拍板）：15s 在兽真身期继续走、不暂停、不重置——账本引擎只认 now，
    // 不读 TrueBodyUntil / TrueBodyInput，结构上没有任何「真身期冻结」写入口；第 0 层接管只是
    // 暂时遮住槽重绑的效果（真身期 1-6 槽放的是怪物技），真身关闭后若仍在窗口内重绑继续生效。
    //
    // 零换包：本文件只定义内存态（到期时刻 + 身份引用），不写 ZDO / dd_skills / dd_cd；
    // 合成负键（-1000-slot）由 SoulProgression.FormatCooldowns 跳过，不落盘（R4）。
    // 留 14 单：速率限制记账时把替身身份折算成 B 的身份记账（而不是“槽额外一次配额”），否则替身等于白送一份速率预算。
    // ============================================================================================

    /// <summary>单槽重绑条目（ledger 值；UntilAt 以 Time.time 基准）。</summary>
    public sealed class SkillSlotRebindEntry
    {
        /// <summary>到期时刻（Time.time 基准；查询式到期：每次解析比较 now，到期自动复原）。</summary>
        public float UntilAt;
        /// <summary>身份模板武魂 id（owned = 替身自身武魂；未拥有 = 宿主武魂）。</summary>
        public string WuhunId = "";
        /// <summary>替身定义 skill_id。</summary>
        public string SkillId = "";
        /// <summary>替身显示名（定义名 / 计划名）。</summary>
        public string Name = "";
        /// <summary>替身定义哈希（自定义技非空；基线技为空）。</summary>
        public string DefHash = "";
        /// <summary>玩家已拥有的替身记录 Order（0 = 未拥有 → 用合成负键 -1000-slot）。</summary>
        public int OwnedOrder;
        /// <summary>被替换的槽位（条目自带槽位，防串槽）。</summary>
        public int Slot;
        /// <summary>宿主技 Order（审计用）。</summary>
        public int ArmedFromOrder;
    }

    /// <summary>G44 纯规则：键段 / 身份构建 / arm 门槛 / 目标可执行判定（零 Unity，可 xUnit 直测）。</summary>
    public static class SkillSlotRebindRules
    {
        /// <summary>合成身份键段起点（负键，不落盘；-1/-2 被 TrueBodyInput 自用字典占用，本段从 -1000 起）。</summary>
        public const int TempOrderBase = -1000;
        /// <summary>缺省窗口（12 段写死 15s 的旧行为基准；13c 起可被 slot_replace.duration 覆盖，缺省不变）。</summary>
        public const float DefaultDurationFallbackSeconds = 15f;

        /// <summary>
        /// 槽重绑窗口时长（legacy 退役批·R2：`slot_replace.duration` 定义字段已删 ⇒ 恒缺省 15s，
        /// 与 12 段写死常量逐位一致）。
        /// </summary>
        public static float DefaultDurationSeconds()
        {
            return DefaultDurationFallbackSeconds;
        }

        /// <summary>未拥有替身的合成 Order（每魂每槽一个独立桶）。</summary>
        public static int TempOrderFor(int slot) { return TempOrderBase - slot; }

        /// <summary>该 Order 是否为 G44 合成键。</summary>
        public static bool IsTempOrder(int order) { return order <= TempOrderBase; }

        /// <summary>身份账本键：已拥有 → 复用真 Order（防 E3 双份 CD）；未拥有 → 合成负键。</summary>
        public static int EffectiveOrder(int slot, int ownedOrder)
        {
            return ownedOrder > 0 ? ownedOrder : TempOrderFor(slot);
        }

        /// <summary>
        /// 合成替身身份（身份键 = 账本键的唯一来源；Cast 的槽扫描与 HUD 共用同一入口）。
        /// 返回 Core 载体 SkillRefRecord（宿主经 LearnedSkill.FromRecord 桥接，与宿主类型字段同构）。
        /// Slot 恒 = host 模板槽位（= 本槽）；Type 恒 active；ownedOrder &gt; 0 时 Order = 真 Order。
        /// </summary>
        public static SkillRefRecord BuildIdentity(SkillRefRecord host, string replaceWithId, string replaceName,
            string replaceDefHash, int ownedOrder)
        {
            int slot = host != null ? host.Slot : 1;
            return new SkillRefRecord
            {
                WuhunId = host != null ? (host.WuhunId ?? "") : "",
                SkillId = replaceWithId ?? "",
                Name = replaceName ?? "",
                Type = SkillIdFormat.TypeActive,
                Slot = slot,
                Order = EffectiveOrder(slot, ownedOrder),
                RingYear = 0,
                Element = "",
                AffixCount = 1,
                Prefix = "",
                DefHash = replaceDefHash ?? ""
            };
        }

        /// <summary>
        /// arm 门槛（纯标量判定）：槽位门 / 宿主与目标类型门 / 声明门 / 链深门。
        /// 链深 = 1：替身身份本身不再 arm（不套娃、不无限续，schema §3 注 2 / E4 钳制③）。
        /// </summary>
        public static bool CanArm(int slot, string hostType, string replaceWithId, bool replaceIsActiveType,
            bool hostHasSlotReplace, bool alreadyRebound, out string reject)
        {
            reject = null;
            if (SkillSlotRules.IsReservedSlot(slot))
            {
                reject = "第 7 魂技位保留给武魂真身，槽重绑不得占用（真身槽被顶会让真身入口失效）";
                return false;
            }
            if (string.IsNullOrEmpty(replaceWithId))
            {
                reject = "slot_replace.replace_with 为空，无替身目标";
                return false;
            }
            if (!string.Equals(hostType, SkillIdFormat.TypeActive, StringComparison.Ordinal))
            {
                reject = "宿主技不是主动技（Type=" + (hostType ?? "") + "），被动/真身条目不能触发槽重绑";
                return false;
            }
            if (!replaceIsActiveType)
            {
                reject = "替身目标不是主动技定义（被动/真身不可作为槽重绑目标）";
                return false;
            }
            if (!hostHasSlotReplace)
            {
                reject = "宿主技未声明 slot_replace（Extras.SlotReplace 缺失或 Enabled=false）";
                return false;
            }
            if (alreadyRebound)
            {
                reject = "当前槽已是替身身份（链深=1，不套娃续命）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// R9/E2④：replace_with 指向的定义能否作为替身执行目标（人话诊断）。
        /// def=null 且 plan 存在 = 基线技（未拥有也允许，独立负键桶，schema §4.3）；
        /// def=null 且无计划 = 定义不存在（拒，不静默，schema E2 钳制④）；
        /// 自定义 def 存在时：enabled=false（SkillCatalog.cs:1143 不产生执行计划）/
        /// acquire_mode=manual（:1161-1167 仅服主直授无计划）/ 非主动 / 无计划一律拒。
        /// </summary>
        public static bool CanReplaceTo(SkillDefV3 def, bool planExists, out string reject)
        {
            reject = null;
            if (def != null)
            {
                if (!def.Enabled)
                {
                    reject = "替身目标定义已停用（enabled=false，服主有意停用，不产生执行计划）";
                    return false;
                }
                if (def.AcquireMode == SkillDefAcquireMode.Manual)
                {
                    reject = "替身目标定义是 acquire_mode=manual（仅服主直授，无执行计划，放不出来）";
                    return false;
                }
                if (def.Kind != SkillDefKind.Active)
                {
                    reject = "替身目标定义不是主动技（Kind=" + def.Kind + "）";
                    return false;
                }
            }
            if (!planExists)
            {
                reject = "替身目标无执行计划（定义不存在或未编译/被拒收），绝不猜成同槽基线技";
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 重绑账本引擎：所有时间显式传参（now），不依赖 Time.time / SoulState ⇒ 组合矩阵与格 9 可 xUnit 直测。
    /// 语义：覆盖 + 刷新（E4 钳制①，不叠加）；查询式到期（TryResolve 每次比较 now，过期即剔除）；
    /// 引擎只有 Arm / 查询 / 剔除三个入口，没有任何「真身期暂停」写入口 ⇒ 格 9「继续走、不暂停、不重置」
    /// 是结构保证而非调用约定。
    /// </summary>
    public static class SkillSlotRebindLedger
    {
        /// <summary>武装一个槽（覆盖 + 刷新到期时刻；与旧条目叠加被显式排除）。</summary>
        public static void Arm(Dictionary<int, SkillSlotRebindEntry> map, SkillSlotRebindEntry entry, float now, float durationSeconds)
        {
            if (map == null || entry == null) return;
            entry.UntilAt = now + durationSeconds;
            map[entry.Slot] = entry;
        }

        /// <summary>槽身份解析（查询式到期）：命中且未过期 → true；过期/未命中 → false（过期条目顺手剔除）。</summary>
        public static bool TryResolve(Dictionary<int, SkillSlotRebindEntry> map, int slot, float now, out SkillSlotRebindEntry entry)
        {
            entry = null;
            if (map == null) return false;
            if (!map.TryGetValue(slot, out entry)) return false;
            if (now < entry.UntilAt) return true;
            map.Remove(slot);   // 到期自动复原（不依赖任何 tick 一定跑到）
            entry = null;
            return false;
        }

        /// <summary>剩余窗口秒数（HUD 角标 / 审计日志用；过期即剔除并返回 false）。</summary>
        public static bool TryGetRemaining(Dictionary<int, SkillSlotRebindEntry> map, int slot, float now, out float seconds)
        {
            seconds = 0f;
            SkillSlotRebindEntry entry;
            if (!TryResolve(map, slot, now, out entry)) return false;
            seconds = entry.UntilAt - now;
            return true;
        }

        /// <summary>顺手剔除过期条目（防膨胀；查询式到期已覆盖主路径，本方法供 Tick 低频清扫）。</summary>
        public static void PruneExpired(Dictionary<int, SkillSlotRebindEntry> map, float now)
        {
            if (map == null || map.Count == 0) return;
            var expired = new List<int>();
            foreach (var kv in map)
            {
                if (now >= kv.Value.UntilAt) expired.Add(kv.Key);
            }
            for (int i = 0; i < expired.Count; i++) map.Remove(expired[i]);
        }
    }
}
