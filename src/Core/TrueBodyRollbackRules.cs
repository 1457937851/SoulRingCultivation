using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 武魂真身「开启失败必须回滚窗口」的可离线单测决策面（需求真源 .scratch/truebody-v1/requirements.md §A1）。
    //
    // 病灶：宿主 SkillSystem.TrueBody 一进门就把 TrueBodyUntil / TrueBodyReady 写死（HUD 立刻开始倒计时），
    // 之后 18 步开启序列里任何一环抛异常都会被就地 catch 吞掉 ⇒ 可能停在「窗口开着、账本写了一半、
    // 模型还是兜底剪影」的半开状态，玩家白吃一次 600s 冷却。
    //
    // 本文件只做**纯判定**（零 Unity / BepInEx 依赖）：
    //   1) TrueBodyOpenStage      —— 宿主在进入每一步之前推进的进度位点（顺序即执行顺序）；
    //   2) TrueBodyRollbackStep   —— 宿主 switch 执行的回滚动作（不含任何 Unity 细节）；
    //   3) PlanFor(stage)         —— 「这个位点失败要回滚哪些步骤」的**唯一真源**，返回有序动作清单。
    // 宿主（SkillSystem.RollbackTrueBody）只做执行，禁止在宿主另写一套「要不要清 X」的判断。

    /// <summary>
    /// 真身开启序列的进度位点（按执行顺序编号，数值大小即先后；禁跳号、禁插队）。
    /// 宿主在**进入**某一步之前推进位点 ⇒ 位点 = 「已经（可能）动过的最大范围」，
    /// 抛异常的当步本身也算在内（回滚必须容忍「动了一半」的当步）。
    /// </summary>
    public enum TrueBodyOpenStage
    {
        /// <summary>只写了真身窗口（TrueBodyUntil/TrueBodyReady），还没动任何账本与视觉。</summary>
        None = 0,

        /// <summary>form:truebody: 账本已写（含飞行兽滑翔减免、盾反层数）。</summary>
        Ledger = 1,

        /// <summary>已按新上限满血（SetHealth(GetMaxHealth)）。</summary>
        Health = 2,

        /// <summary>武器字段通道因子已写 + 武器已重刷（装填/格挡因子进物品数据）。</summary>
        Weapon = 3,

        /// <summary>真身体型倍率已写 + 已刷新缩放（玩家根 localScale 被放大）。</summary>
        Scale = 4,

        /// <summary>开身粒子 / 专属音效 / 双道冲击环（纯表现，不可撤销）。</summary>
        Vfx = 5,

        /// <summary>已换模型（兽/Boss 克隆体）或已回落兜底剪影。</summary>
        Morph = 6,

        /// <summary>器档武器/防具光膜已贴。</summary>
        Glow = 7,

        /// <summary>被动真身链已挂（PassiveRuntime.OnTrueBodyStarted）。</summary>
        Passive = 8,

        /// <summary>真身输入接管已激活（槽 1-6 怪物技）。</summary>
        Input = 9,

        /// <summary>虚弱快照已记（TrueBodyWeakness.BeginSnapshot）。</summary>
        Weakness = 10,

        /// <summary>飞行兽滑翔已挂载。</summary>
        Glide = 11,

        /// <summary>翼兽自由飞行已挂载。</summary>
        Flight = 12,

        /// <summary>成功提示（最后一步）。</summary>
        Notify = 13
    }

    /// <summary>
    /// 回滚动作（宿主 switch 执行；顺序即 <see cref="TrueBodyRollbackRules.PlanFor"/> 返回的顺序）。
    /// 命名只说「做什么」，不说「怎么做」——Unity 细节全在宿主。
    /// </summary>
    public enum TrueBodyRollbackStep
    {
        /// <summary>TrueBodyUntil / TrueBodyReady 还原到进入本函数前的值（禁白吃冷却）。</summary>
        RestoreWindow = 0,

        /// <summary>TrueBodyInput.Reset（撤真身输入接管与怪物技 CD）。</summary>
        ResetInput = 1,

        /// <summary>TrueBodyGlide.Unmount（滑翔态卸挂）。</summary>
        UnmountGlide = 2,

        /// <summary>TrueBodyFlight.Unmount（飞行态卸挂，内部必然写 m_flying=false）。</summary>
        UnmountFlight = 3,

        /// <summary>s_trueBodyWeaponFactor 归 1/1 并重刷武器（把已烘进物品数据的通道因子刷回）。</summary>
        ResetWeaponFactor = 4,

        /// <summary>按 form:truebody: 前缀撤账本（含滑翔/盾反）。</summary>
        RemoveLedger = 5,

        /// <summary>血量还原到进身前的采样值（钳到撤账后的新上限，绝不留下超额血）。</summary>
        RestoreHealth = 6,

        /// <summary>PassiveRuntime.OnTrueBodyEnded（撤被动真身链与团队光环）。</summary>
        EndPassive = 7,

        /// <summary>TrueBodyWeakness.Reset（清快照；**不施加结束虚弱**——开身失败不该罚玩家）。</summary>
        ClearWeaknessSnapshot = 8,

        /// <summary>BeastMorph.ClearTrueForm（销毁克隆体并恢复本体视觉）。</summary>
        ClearMorph = 9,

        /// <summary>ClearSpirit（销毁兜底剪影，否则它会跟随玩家整个本次真身窗口，最长 300s）。</summary>
        ClearSpirit = 10,

        /// <summary>WeaponGlowFx.Clear（还原材质、销毁光膜克隆）。</summary>
        ClearWeaponGlow = 11,

        /// <summary>BeastForm.TrueBodyScale=1 + RefreshScale（体型缩回进身前口径）。</summary>
        ResetScale = 12,

        /// <summary>
        /// 玩家胶囊碰撞体写回真身前记录的本体值（A3：碰撞体恒为玩家本体尺度）。
        /// 真身期胶囊被按根缩放反除过（height/radius/center 都被改写），开身失败必须一并写回，
        /// 否则玩家的物理胶囊会停在「缩小态」直到下次真身/附体刷新。
        /// </summary>
        RestoreCollider = 13
    }

    /// <summary>
    /// A1 回滚决策唯一真源：给一个失败位点，返回**按执行顺序**排好的回滚动作清单。
    /// 口径：只回滚「位点之前（含当步）可能已经动过」的东西，且次序对齐 SkillSystem.EndTrueBody 的
    /// 收尾次序（输入 → 滑翔 → 飞行 → 账本 → 血量 → 被动 → 虚弱 → 模型 → 剪影 → 光膜 → 体型 → 碰撞体），
    /// 免得两条退出路径（正常收尾 / 开身失败）互相打架。
    /// </summary>
    public static class TrueBodyRollbackRules
    {
        /// <summary>
        /// 该位点失败时需要执行的回滚动作（有序）。永不为 null；位点 None 时只剩窗口还原。
        /// </summary>
        public static IReadOnlyList<TrueBodyRollbackStep> PlanFor(TrueBodyOpenStage failedAt)
        {
            int s = (int)failedAt;
            if (s < 0) s = 0;
            if (s > (int)TrueBodyOpenStage.Notify) s = (int)TrueBodyOpenStage.Notify;

            var plan = new List<TrueBodyRollbackStep>(13);
            // 窗口还原恒第一位：先把倒计时停掉，后续步骤就算再抛异常，玩家也不会看到「空转的真身窗口」。
            plan.Add(TrueBodyRollbackStep.RestoreWindow);

            if (s >= (int)TrueBodyOpenStage.Input) plan.Add(TrueBodyRollbackStep.ResetInput);
            if (s >= (int)TrueBodyOpenStage.Glide) plan.Add(TrueBodyRollbackStep.UnmountGlide);
            if (s >= (int)TrueBodyOpenStage.Flight) plan.Add(TrueBodyRollbackStep.UnmountFlight);
            if (s >= (int)TrueBodyOpenStage.Weapon) plan.Add(TrueBodyRollbackStep.ResetWeaponFactor);
            if (s >= (int)TrueBodyOpenStage.Ledger) plan.Add(TrueBodyRollbackStep.RemoveLedger);
            // 血量还原必须排在撤账之后：先撤 MaxHpPct 再钳血，否则钳的是旧上限。
            if (s >= (int)TrueBodyOpenStage.Health) plan.Add(TrueBodyRollbackStep.RestoreHealth);
            if (s >= (int)TrueBodyOpenStage.Passive) plan.Add(TrueBodyRollbackStep.EndPassive);
            if (s >= (int)TrueBodyOpenStage.Weakness) plan.Add(TrueBodyRollbackStep.ClearWeaknessSnapshot);
            if (s >= (int)TrueBodyOpenStage.Morph)
            {
                // 先撤模型（ClearTrueForm 内部会 RestorePlayerVisuals 恢复本体），再清剪影：
                // 两步互不依赖，但按 EndTrueBody 的既有次序摆放，读代码时两条退出路径可逐行对账。
                plan.Add(TrueBodyRollbackStep.ClearMorph);
                plan.Add(TrueBodyRollbackStep.ClearSpirit);
            }
            if (s >= (int)TrueBodyOpenStage.Glow) plan.Add(TrueBodyRollbackStep.ClearWeaponGlow);
            if (s >= (int)TrueBodyOpenStage.Scale)
            {
                // A3：体形步可能已经把胶囊按根缩放反除过（世界尺寸拉回本体尺度），收尾必须写回记录原值。
                // 次序红线：RestoreCollider 必须排在 ResetScale **之后**——ResetScale 会调 RefreshScale，
                // 而 RefreshScale 内部的 TrueBodyCollider.Sync 在「真身仍活跃」时会再反除一次；
                // 先缩回体形再写回原值，才能保证最终落盘的就是 prefab 口径。
                plan.Add(TrueBodyRollbackStep.ResetScale);
                plan.Add(TrueBodyRollbackStep.RestoreCollider);
            }
            return plan;
        }

        /// <summary>
        /// 该位点是否属于「可降级」纯表现步骤（需求总则 4-b：终局大招不得被纯表现异常否决）。
        /// <para>
        /// 口径：体型缩放（Scale）/ 模型克隆（Morph）/ 特效音效染色（Vfx）/ 武器防具光膜（Glow）
        /// ⇒ 失败只警告并继续开身（可降级为兜底剪影/无色/不放大）；
        /// 其余（账本/血量/武器因子/被动/输入接管/滑翔/飞行）为致命步骤，失败必须整体回滚。
        /// </para>
        /// <para>
        /// 与 <see cref="PlanFor"/> 的关系：两者正交——PlanFor 回答「位点之前动过什么，要撒什么」，
        /// 不区分致命/可降级；本函数只回答「该步抛异常时宿主该回滚还是该降级」。
        /// 例如 Morph 位点上仍可能出现 ClearMorph（因为模型已经建了一半），但 Morph 本身失败不入回滚。
        /// </para>
        /// </summary>
        public static bool IsDegradable(TrueBodyOpenStage stage)
        {
            return stage == TrueBodyOpenStage.Scale
                || stage == TrueBodyOpenStage.Vfx
                || stage == TrueBodyOpenStage.Morph
                || stage == TrueBodyOpenStage.Glow;
        }

        /// <summary>
        /// 回滚时 TrueBodyUntil 的归一化（纯函数，可离线单测）。
        /// <para>
        /// 为什么要归一而不是「原样填回」：`TrueBodyUntil &gt; 0` 在宿主 TickTrueBody 里是「当前有真身态」
        /// 的判据，一旦回填一个**已过期的非零时间戳**，下一帧就会命中「到期」分支直接走 EndTrueBody
        /// ⇒ 反手罚一次结束虚弱 + 全技能 CD（正是需求 A1 明令禁止的「白吃一次惩罚」）。
        /// 口径：原值仍在未来（理论上进不来，但防御性保留）⇒ 原样；否则（0 / 过期值）⇒ 0 = 不在真身态。
        /// </para>
        /// </summary>
        public static float NormalizeUntilForRestore(float prevUntil, float now)
        {
            if (float.IsNaN(prevUntil) || float.IsNaN(now)) return 0f;
            return prevUntil > now ? prevUntil : 0f;
        }

        /// <summary>
        /// 失败原因的**玩家可读类别**（写进 HUD 失败提示；技术细节进日志，不进玩家文案）。
        /// </summary>
        public static string ReasonCategory(TrueBodyOpenStage failedAt)
        {
            switch (failedAt)
            {
                case TrueBodyOpenStage.None:
                case TrueBodyOpenStage.Ledger: return "增益账本";
                case TrueBodyOpenStage.Health: return "生命上限";
                case TrueBodyOpenStage.Weapon: return "武器通道";
                case TrueBodyOpenStage.Scale: return "体型放大";
                case TrueBodyOpenStage.Vfx: return "开身特效";
                case TrueBodyOpenStage.Morph: return "本体化形";
                case TrueBodyOpenStage.Glow: return "武魂覆刃";
                case TrueBodyOpenStage.Passive: return "被动链";
                case TrueBodyOpenStage.Input: return "技位接管";
                case TrueBodyOpenStage.Weakness: return "虚弱快照";
                case TrueBodyOpenStage.Glide: return "滑翔挂载";
                case TrueBodyOpenStage.Flight: return "飞行挂载";
                case TrueBodyOpenStage.Notify: return "开身提示";
                default: return "未知环节";
            }
        }

        /// <summary>
        /// 失败提示文案（单一真源，宿主只 ShowMsg）。必须同时说清三件事：
        /// 开启失败 / 已完整回滚 / 冷却未消耗（否则玩家会以为白吃一次 600s）。
        /// </summary>
        public static string PlayerMessage(TrueBodyOpenStage failedAt)
        {
            return "武魂真身开启失败（" + ReasonCategory(failedAt) + "），已完整回滚，冷却未消耗，请稍后重试";
        }
    }
}
