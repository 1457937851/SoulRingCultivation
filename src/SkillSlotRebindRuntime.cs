using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-12c（G44 技能槽临时替换 · 覆盖层本体）：宿主薄壳——槽 → 定义身份重绑的 15s 运行期账本。
    //
    // 分层（g44-g41-layer-schema.md §2.1）：本类 = 层 1，插在第 0 层（真身期输入接管，
    // SkillSystem.Cast 入口短路）之后、层 2（G41 真身态变体，后续单）之前；只服务非接管路径。
    //
    // 状态：ConditionalWeakTable&lt;SoulState, Dictionary&lt;int slot, SkillSlotRebindEntry&gt;&gt;，
    // 与 SkillCastStateRuntime 同构——纯运行期，不写 LearnedSkills / dd_cd / ZDO（零换包）。
    // 前车之鉴：SkillCastStateRuntime.Clear 全仓无调用点（死代码）——本类 Clear 必须被实际调用
    // （换魂 Reroll / dd_setsoul / 退世界 ResetOnExitWorld，共 3 处，xUnit 源码锁 ≥2）。
    // 清理口径：退世界/洗练/换魂主动清，不依赖 GC 时机（SoulState 实例按玩家新建、退世界置空，
    // CWT 弱键何时回收由 GC 决定——本账本语义要求确定性复原，故三处入口显式 Clear）。
    //
    // 计时口径（格 9，尘已拍板）：15s 在兽真身期继续走、不暂停、不重置。Tick 不含任何真身分支，
    // 账本引擎只认 now（Time.time），第 0 层接管只是暂时遮住重绑效果。
    // ============================================================================================
    public static class SkillSlotRebindRuntime
    {
        private static readonly ConditionalWeakTable<SoulState, Dictionary<int, SkillSlotRebindEntry>> s_entries =
            new ConditionalWeakTable<SoulState, Dictionary<int, SkillSlotRebindEntry>>();

        /// <summary>
        /// 槽 → 定义身份的唯一解析口（Cast / HUD 共用；13 单 ResolveCastSkillId 也改走这里）。
        /// 未命中/已到期 → false（调用方沿用槽扫描出的原身份 A）；命中 → 替身身份 B。
        /// </summary>
        public static bool TryResolve(SoulState soul, int slot, out LearnedSkill identity)
        {
            identity = null;
            if (soul == null) return false;
            Dictionary<int, SkillSlotRebindEntry> map;
            if (!s_entries.TryGetValue(soul, out map)) return false;
            SkillSlotRebindEntry e;
            if (!SkillSlotRebindLedger.TryResolve(map, slot, Time.time, out e)) return false;
            // 身份构建单源：ledger 存模板（武魂 + 槽位），BuildIdentity 产出键（owned → 真 Order / 未拥有 → 负键）
            var template = new SkillRefRecord { WuhunId = e.WuhunId ?? "", Slot = e.Slot };
            identity = LearnedSkill.FromRecord(
                SkillSlotRebindRules.BuildIdentity(template, e.SkillId, e.Name, e.DefHash, e.OwnedOrder));
            return true;
        }

        /// <summary>武装一个槽（覆盖 + 刷新；seconds 由调用方传入，缺省基准取 <see cref="SkillSlotRebindRules.DefaultDurationSeconds()"/> 恒 15——legacy 退役批·R2 已删 slot_replace.duration 定义字段与 SkillDefSlotReplaceV3 类型）。</summary>
        public static void Arm(SoulState soul, int slot, in SkillSlotRebindEntry data, float seconds)
        {
            if (soul == null || data == null) return;
            var copy = new SkillSlotRebindEntry
            {
                WuhunId = data.WuhunId,
                SkillId = data.SkillId,
                Name = data.Name,
                DefHash = data.DefHash,
                OwnedOrder = data.OwnedOrder,
                Slot = slot,
                ArmedFromOrder = data.ArmedFromOrder
            };
            Dictionary<int, SkillSlotRebindEntry> map = s_entries.GetOrCreateValue(soul);
            SkillSlotRebindLedger.Arm(map, copy, Time.time, seconds);
        }

        /// <summary>当前槽是否已处于替身态（arm 链深=1 前置判定）。</summary>
        public static bool IsReboundActive(SoulState soul, int slot)
        {
            if (soul == null) return false;
            Dictionary<int, SkillSlotRebindEntry> map;
            if (!s_entries.TryGetValue(soul, out map)) return false;
            SkillSlotRebindEntry e;
            return SkillSlotRebindLedger.TryResolve(map, slot, Time.time, out e);
        }

        /// <summary>
        /// 每帧清扫：死亡 → 立即复原（schema §4.2 / S10，复活后槽已回 A）；顺手剔除过期条目。
        /// 无真身分支 ⇒ 格 9：真身期不暂停、不重置。
        /// </summary>
        public static void Tick(SoulState soul, Player player)
        {
            if (soul == null) return;
            Dictionary<int, SkillSlotRebindEntry> map;
            if (!s_entries.TryGetValue(soul, out map)) return;
            if (player != null && player.IsDead())
            {
                map.Clear();
                return;
            }
            SkillSlotRebindLedger.PruneExpired(map, Time.time);
        }

        /// <summary>清空该魂师的重绑态（换魂 / 洗练 / 退世界）。</summary>
        public static void Clear(SoulState soul)
        {
            if (soul == null) return;
            Dictionary<int, SkillSlotRebindEntry> map;
            if (s_entries.TryGetValue(soul, out map)) map.Clear();
        }

        /// <summary>剩余窗口秒数（HUD 角标 / 审计用；过期自动复原）。</summary>
        public static bool TryGetRemaining(SoulState soul, int slot, out float seconds, out string skillId)
        {
            seconds = 0f;
            skillId = null;
            if (soul == null) return false;
            Dictionary<int, SkillSlotRebindEntry> map;
            if (!s_entries.TryGetValue(soul, out map)) return false;
            if (!SkillSlotRebindLedger.TryGetRemaining(map, slot, Time.time, out seconds)) return false;
            SkillSlotRebindEntry e;
            if (map.TryGetValue(slot, out e)) skillId = e.SkillId;
            return true;
        }

        /// <summary>
        /// 施放成功路径的 arm 编排（legacy 退役批·R2：`slot_replace` 机制删除 ⇒ 入口保留为恒不武装骨架）。
        /// 账本恒空 ⇒ <see cref="TryResolve"/> 永不命中 = 与「全库未声明 slot_replace」的旧行为逐位等价。
        /// </summary>
        public static bool TryArmFromCast(SoulState soul, LearnedSkill host, int slot)
        {
            return false;
        }

        /// <summary>按 skill_id 在定义库找定义（含 manual / enabled=false 的原始条目；找不到返回 null）。</summary>
        private static SkillDefV3 FindTargetDef(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return null;
            try
            {
                // S4（全面工坊化 · 波 0）：目标定义回查走统一定义回查（用户库 → 内置库 → null）。
                // 为何：`slot_replace` 指向一个**内置 id** 时本函数必须能拿到定义（否则槽重绑对内置恒失败）。
                // 当前草案 `slot_replace` 全为 null ⇒ 本路径是**潜伏面**（规格 §4.3 已登记）；接线不改变现有行为。
                // 语义等价：旧实现 `LoadAll()` + Ordinal 线性扫，与 `SkillForgeLibraryStore.Find` 同口径（都不过滤 enabled），
                // 所以本改动只**增**内置回落，用户侧的命中集合与返回值逐位不变。
                return SkillDefinitionLookup.Find(skillId);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Skill] 槽重绑目标定义查询失败：" + e.Message);
            }
            return null;
        }
    }
}
