using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 1b · P2-8「高亮敌对生物」—— 纯核心层（零 Unity / BepInEx / Harmony）。
    //
    // 裁决（尘 2026-12-07 拍板 B1「直读赋能窗口态」）：高亮**完全由 empower 窗口的存在与否驱动**
    // （开=亮、关=灭），不新增任何机制、不改 W07_A05a 的任何载荷。
    //
    // 为什么不能走「往 payloads[] 加 set_cooldown_or_flag」：`delivery=empower` 的施放**绝不执行载荷**
    // （SkillPrimitiveRunner 的 `case SkillDelivery.Empower` 只 Arm 窗口，注释原文「绝不调 ExecutePayloads」）
    // ⇒ 旗标永远设不上，全链路空转（p2-wave-spec §6.1 取证核心）。这是 R1 方案被推翻的唯一原因。
    //
    // 权威红线（与 BuffHaloRuntime 同款）：**窗口是唯一权威**，视觉层不自建计时器、不自持 TTL。
    // 窗口到期 / 用尽 / 被 Mid 清场 / 出世界 / 定义重载 ⇒ 账本剔除 ⇒ 本层下一拍自然全灭（零兜底逻辑）。
    //
    // 代价（已拍板，必须写明不能藏，规格 §6.3-4）：
    //   ① 判据带**技能 id 白名单**（HighlightEmpowerSkillIds）—— 自定义技能想复用同一高亮，要在 Core 表里加一行；
    //      想「作者面可配」得加 V3 bool（动 schema 四件），归后续单；
    //   ② **纯本地**：队友看不到我的高亮圈，我也看不到队友的（根因 = SkillEmpowerRuntime 头注「零同步」）。
    // ============================================================================================

    /// <summary>
    /// P2-8 高亮的纯判定面：窗口是否「亮」/ 标记该不该摘 / 三个数值常量。
    /// 本类零状态、零 Unity（<c>SkillEmpowerState</c> 是 Core 值类型，<c>now</c> 由宿主传入）⇒ 可 xUnit 真测。
    /// </summary>
    public static class SkillEagleEyeRules
    {
        /// <summary>标记半径（米）：**新建**标记只认这个圈内的敌人。</summary>
        public const float RadiusMeters = 20f;

        /// <summary>
        /// 留滞半径（米）：**已建**标记只在超出本半径时摘除。
        /// 与 <see cref="RadiusMeters"/> 拉开 4m 是滞回带，防敌人在 20m 边界来回踱步导致标记每拍增删。
        /// </summary>
        public const float KeepRadiusMeters = 24f;

        /// <summary>并发标记上限（Boss 召唤潮护栏）；超帽时**按距离升序保留近的**（判定在宿主，本类只给数）。</summary>
        public const int MaxMarkers = 24;

        /// <summary>
        /// 享有高亮的赋能技 id 白名单（Ordinal）。**只有这一个入口**：加一行 = 新技能获得同一高亮（零数据改动）。
        /// 必须与窗口态一起用（<see cref="IsHighlightWindow"/>）：光有 id 不成，还得窗口真的开着。
        /// 禁「按 attack_payload 内容猜高亮」（armor_break 只是 W07_A05a 的巧合，按内容猜会把别的破甲赋能技一起点亮）。
        /// </summary>
        public static readonly IReadOnlyList<string> HighlightEmpowerSkillIds = new[] { "W07_A05a" };

        /// <summary>该 skillId 是否在白名单内（Ordinal，禁大小写折叠：技能 id 在本仓是 Ordinal 语义）。</summary>
        public static bool IsHighlightSkill(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            for (int i = 0; i < HighlightEmpowerSkillIds.Count; i++)
            {
                if (string.Equals(HighlightEmpowerSkillIds[i], skillId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 单条窗口态是否「亮」（= 该窗口仍在窗内且技能在白名单）：
        /// <c>Armed</c> ∧ 白名单命中 ∧（时间窗 ⇒ <c>now &lt; ExpireAt</c>）∧（次数窗 ⇒ <c>Remaining &gt; 0</c>）。
        /// 双不限窗口（既非时间也非次数）只要 Armed 就一直亮 —— 由关闭路径（toggle off / ClearAll）灭它，
        /// 本层不猜时长。时钟脏（NaN）⇒ <c>now &lt; ExpireAt</c> 为假 ⇒ fail-closed 灭灯。
        /// </summary>
        public static bool IsHighlightWindow(SkillEmpowerState st, float now)
        {
            if (!st.Armed) return false;
            if (!IsHighlightSkill(st.SkillId)) return false;
            if (st.TimeLimited && !(now < st.ExpireAt)) return false;
            if (st.CountLimited && st.Remaining <= 0) return false;
            return true;
        }

        /// <summary>该玩家当前**全部活跃窗口**里是否至少有一条亮着（<c>null</c>/空表 ⇒ false）。</summary>
        public static bool AnyHighlightWindow(IReadOnlyList<SkillEmpowerState> active, float now)
        {
            if (active == null) return false;
            for (int i = 0; i < active.Count; i++)
            {
                if (IsHighlightWindow(active[i], now)) return true;
            }
            return false;
        }

        /// <summary>
        /// 已建标记是否该摘：窗口灭了 / 目标死了 / 超出留滞半径，三者任一成立即摘。
        /// 窗口先判（<paramref name="active"/> = false 时无论如何都要摘）：避免「窗口已关但敌人还近」的残影。
        /// </summary>
        public static bool ShouldDrop(bool dead, float meters, bool active)
        {
            if (!active) return true;
            if (dead) return true;
            return meters > KeepRadiusMeters;
        }
    }
}
