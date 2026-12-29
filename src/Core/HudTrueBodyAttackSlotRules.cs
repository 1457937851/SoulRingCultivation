using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · **HUD 槽位 → 池招** 映射（Core 纯逻辑：零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 为什么需要这一层（尘端内实测的「两套东西」）：
    //   P2 之后，兽系真身期**执行**走的是怪物 prefab 的攻击池（`TrueBodyInput.CastTemplateAttack` →
    //   `MonsterAttackTimingRules.SlotIndexForKey` → `BeastAttackRuntime.TryExecute`），而 HUD 槽位名还读
    //   `TrueBodyInputRules.SlotBinding` 的旧映射表（`B08_A03a` 之类）。巨魔实测：HUD 三个槽写着
    //   「Z 震地 / B 抓取 / N 山崩」，按下去只有槽 1 有招（池第 3 招 `troll_throw`），槽 2/3 得到
    //   「该武魂真身没有第 N 招」。玩家看到三个技能、两个是空的 —— HUD 在说假话。
    //   本类就是那处缺口：把 HUD 槽位 N 翻成池下标，再从池里取**真名**。
    //
    // 映射口径（与执行侧**同一把尺**，禁另立一套）：
    //   `MonsterAttackTimingRules.SlotIndexForKey`：左键 → 0、右键 → 1、槽 N → `FirstSlotAttackIndex + (N-1)`
    //   ⇒ 槽 1 → 池第 3 招（下标 2）、槽 2 → 下标 3 …槽 6 → 下标 7。
    //   本类不写死 `2`，一律经 `FirstSlotAttackIndex` 推导：将来规格若改按键布局，执行侧与本处一起动。
    //
    // 显示什么（尘 2026-12-07 拍板）：`MonsterAttackTemplate.SourceName`（怪物那件隐形武器的名字，如
    //   `troll_punch`）。**这是真实数据，先如实显示**；中文映射属后续数据活，本层不做任何翻译、不猜语言。
    //
    // 招数不够怎么办：返回 null（**不补不凑**，与规格 §五「怪物有几招就几招」逐字同调）。调用方据此让
    //   `HudSkillSlotInput.SkillName` 保持空串 ⇒ `HudViewModel.ComputeSlot` 走既有 Empty 分支（暗底、
    //   无文字），玩家看到的就是「这一格没有招」——与按下按键时那句「该武魂真身没有第 N 招」完全对得上。
    // ============================================================================================

    /// <summary>HUD 真身期槽位 → 怪物招池下标的**唯一**映射（名字与冷却分母都从这一处取）。</summary>
    public static class HudTrueBodyAttackSlotRules
    {
        /// <summary>
        /// HUD 槽位（1~6）→ 池下标（2~7）。越界 / 非槽位 → -1。
        /// <para>**不做**「兜底返回 0」：把无效槽静默映射到第 1 招，等于给空槽显示一个别的招的名字，
        /// 这正是本单要消灭的那类假话。</para>
        /// </summary>
        public static int TemplateIndexForHudSlot(int slot)
        {
            if (slot < 1 || slot > TrueBodyInputRules.MonsterSlotCount) return -1;
            return MonsterAttackTemplateRules.FirstSlotAttackIndex + (slot - 1);
        }

        /// <summary>
        /// 该槽位应显示的怪物招名（<see cref="MonsterAttackTemplate.SourceName"/>）。
        /// <para>返回 null = 「这一格没有招」：越界槽、池为 null、下标超出池长（招数不够）、名字本身空白
        /// （`MonsterAttackTemplate` 构造会把 null 归一成空串；空串进 HUD 与「有招但无名」的错觉难以区分，
        /// 一律按空槽处理）。</para>
        /// </summary>
        public static string ResolveName(IReadOnlyList<MonsterAttackTemplate> templates, int slot)
        {
            int index = TemplateIndexForHudSlot(slot);
            if (index < 0) return null;

            MonsterAttackTemplate? resolved = MonsterAttackTemplateRules.ResolveForSlot(templates, index);
            if (resolved == null) return null;

            string name = resolved.Value.SourceName;
            if (string.IsNullOrWhiteSpace(name)) return null;
            return name.Trim();
        }

        /// <summary>
        /// 该槽位的**运行时冷却分母**（秒；供 HUD 冷却环）。
        /// <para>为什么 HUD 必须读这里而不是 `TrueBodyInput.BaseCdSeconds`：模板招没有 CSV 行，执行侧记账用的是
        /// <see cref="MonsterAttackTimingRules.CooldownSecondsForSlot"/>（左键节奏 0.9s / 右键 3.0s）。
        /// 若 HUD 分母继续取旧映射的 CSV cd（可能十几秒），环会按「剩余 0.9 / 分母 12」画成几乎空的细线，
        /// 玩家看不出这招刚放过 —— 违反本仓既有铁律「记账点与 HUD 环分母必须同源」（T4-a E5 拍板）。
        /// 越界槽位 → 0（调用方本就该早退）。</para>
        /// </summary>
        public static float ResolveBaseCdSeconds(int slot)
        {
            return MonsterAttackTimingRules.CooldownSecondsForSlot(TemplateIndexForHudSlot(slot));
        }

        /// <summary>
        /// 该魂此刻该不该按「池招名」显示：**三重门**，逐条都对着执行侧的同一行判据。
        /// <list type="number">
        /// <item><c>TrueBodyInput.UseTemplateAttacks</c> —— 回退开关。关掉 ⇒ 执行回旧路径 ⇒ HUD 必须也回旧名；</item>
        /// <item><c>MonsterAttackTemplateRules.AppliesTo</c> —— 适用范围门（Boss / 器 / 辅助恒 false；随机池黑名单 7 只中 B04 仍有真身映射、不在此门被排）；</item>
        /// <item><paramref name="templateCount"/> &gt; 0 —— **池空整魂回落**。执行侧原文：
        ///   「池为空 ⇒ 整只魂回落旧路径（行为与改造前一致）」；池空时若 HUD 还按池显示，就会 6 格全空而
        ///   按键其实放得出旧技能 —— 又一处反方向的假话。</item>
        /// </list>
        /// </summary>
        public static bool ShowsPoolName(bool useTemplateAttacks, bool appliesTo, int templateCount)
        {
            return useTemplateAttacks && appliesTo && templateCount > 0;
        }

        /// <summary>
        /// Boss 第三形态保留槽过滤（BA8 · T-B07，规格 §2.4.1）：Boss 真身六槽环**只显示保留槽**
        /// （K-B13 定稿保留清单＝<see cref="BossRetainedMechanicKeys"/>），非保留槽隐藏。
        /// <para>单源直读保留表（不在 HUD 另抄一份清单）：S01/S04/S05 无保留槽 ⇒ 六槽环全隐藏；
        /// S02 显 1／S03 显 2／S06 显 2／S07 显 2／S08 显 1。兽/器/辅助/空/越界一律 false。</para>
        /// </summary>
        public static bool BossRetainedSlotFilter(string soulId, int slot)
        {
            return BossRetainedMechanicKeys.IsRetained(soulId, slot);
        }

        /// <summary>
        /// 是否走 Boss 第三形态 HUD（BA8 · T-B07）：池门已开（三重门命中 = 真身激活 ∧ 池非空）
        /// **且** 该魂是 Boss（Classify==Boss）。兽侧走既有单行轮播分支（Boss 与兽文案/槽位边界按 P4 拆开）；
        /// 非 Boss / 空 / 小写一律 false。
        /// </summary>
        public static bool IsBossThirdForm(bool poolShown, string soulId)
        {
            if (!poolShown) return false;
            if (string.IsNullOrWhiteSpace(soulId)) return false;
            return ArchetypeRules.Classify(soulId.Trim(), null) == WuhunArchetype.Boss;
        }
    }
}
