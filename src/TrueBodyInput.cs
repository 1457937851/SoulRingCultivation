using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M5-03 切片 S2：真身（兽/Boss）输入接管驱动（纯静态，主循环 Tick 驱动，无 MonoBehaviour）。
    //
    // 真身期左键=怪物普攻 / 右键=怪物重击 / 槽 1-6=怪物技，全部走 SkillPrimitiveRunner.Execute：
    // 该入口不扣魂力、不写冷却、不过激活门禁（recon §D3-1 实证）；魂耗=MonsterSpiritFree（拍板 2）。
    // 运行时 CD 由本类自管（绝不写 soul.Cooldowns 存档键，否则污染读档）。
    //
    // 耐力（拍板 2「保留原版耐力消耗」）：左/右键普攻/重击每次扣耐力；槽技复用 CSV 行 cd、不额外扣耐力
    // （它们已是「特殊技」语义，由 CD 限制节奏）。
    public static class TrueBodyInput
    {
        // 运行时 CD 键：左键/右键用负键，槽 1-6 用正键，避免与正常魂技槽混淆。
        private const int LeftKey = -1;
        private const int HeavyKey = -2;

        // 原版轻击耐力近似值（端内可调；「保留原版耐力消耗」拍板 2，避免无限刷）。
        private const float AttackStaminaCost = 10f;

        // ---------- P2（真身攻击模板）回退开关 ----------
        // 用途：真身攻击链**第一次**从「我方数据表技能」换成「怪物原版招」（规格 `.scratch/truebody-v1/
        // attack-template-spec.md` §七 P2）。置 false 即**完整回到旧行为**——旧路径代码逐字未动，只是被下面
        // 的模板分支跳过了；端内一旦发现「招不对 / 打不到 / 手感崩」，改这一个字重新构建即可回退，
        // 不必回滚整条分支。
        // 为什么是 static readonly 而不是 const：`const false` 会让编译器把旧路径判成不可达代码（CS0162），
        // 而本仓 Gate a 是 WarningsAsErrors ⇒「回退」这个动作本身会变成构建失败。readonly 保留「改一个字
        // 就能回退」的易用性，同时不触发不可达分析。
        internal static readonly bool UseTemplateAttacks = true;

        // P2：上一条「池为空 ⇒ 整魂回落旧路径」的日志去重（每只魂每轮真身只喊一次；Begin/Reset 清空）。
        private static string s_fallbackLoggedSoul = "";

        private static float s_activeUntil = 0f;
        private static string s_soulId = "";
        // T4-a（需求 truebody-v1 §E5）：本次真身**生效时长快照**（开身时一次性写入，整个真身期不变）。
        // 机制槽 CD 缩放（E1）与 HUD 冷却环分母都读它，禁每拍现读 cfg（热改后会账本/环分母不同源）。
        private static float s_durationSeconds = 0f;
        private static readonly Dictionary<int, float> s_cdUntil = new Dictionary<int, float>();

        // ---------- B3（K3/K4/§14.2）：单游标轮播 ＋ 输入排队状态（进/退真身清空） ----------
        // 状态机判据全在 Core（MonsterAttackComboRules），宿主只持有状态并调用纯函数，禁在此写第二份秒数。
        private static MonsterAttackComboState s_combo = new MonsterAttackComboState();
        // 当前这一发成功出招的按键时刻（测量回传只认这一发；未出招为 -1）。
        private static float s_comboActionPressAt = -1f;
        // M-6①：最近一次模板招成功出招的帧号（同帧 GetButtonDown 仍 true 时禁入缓冲，防无按键自动连招）。
        private static int s_lastCastFrame = -1;

        // B9（T-04/P3）：兽真身轮播只读快照（HUD 单行轮播与 dd_trueinput 探针消费；只读，绝不写状态）。
        // 游标真源仍是 s_combo.NextIndex（这里只暴露只读视图，禁另存第二份）；cd 读数与 s_cdUntil 同源
        // （键 = LeftKey，与 CastTemplateAttack 记账同一把键）。
        public static int ComboNextIndex => s_combo.NextIndex;
        public static float LeftAttackCdRemaining => RemainingCd(LeftKey);

        // 怪物技伤害来源标记（M5-03 S6 审查中A）：CastMonsterSkill / 左/右怪物技 Execute 同步执行期间置 true，
        // ComputeSkillDamage 仅在此标记内给怪物技伤害吃真身增伤（来源级，取代旧窗口级 IsActive）。
        private static bool s_monsterSkillCastActive = false;

        /// <summary>怪物技施放进行中（来源级标记）；CombatDamageApplier 仅消费此标记内的怪物技伤害。</summary>
        public static bool IsMonsterSkillCastActive => s_monsterSkillCastActive;

        /// <summary>真身期怪物技接管是否生效：真身窗口内 && 本魂有怪物技映射（兽/Boss 30 只）。</summary>
        public static bool IsActive
        {
            get
            {
                return s_activeUntil > Time.time
                    && !string.IsNullOrEmpty(s_soulId)
                    && TrueBodyInputRules.MappingFor(s_soulId) != null;
            }
        }

        /// <summary>
        /// 当前真身接管的武魂 id（未接管 / 已收身为空串）。
        /// <para>T5-pre：`PatchSoulAttackGate.Prefix` 判「本键怪物技是不是等一次真实命中的 empower/swing_launch」
        /// 时要用它回查 `TrueBodyInputRules` 的左/右绑定；只在 <see cref="IsActive"/> 为真时给值
        /// （到期未 Reset 的残留 s_soulId 不得让门判到别的魂）。</para>
        /// </summary>
        public static string ActiveSoulId => IsActive ? s_soulId : "";

        /// <summary>
        /// 进入真身时激活（TrueBody 成功后调用）；器/辅助无映射，IsActive 恒 false。
        /// <para>T4-a（需求 truebody-v1 §E5）：<paramref name="durationSeconds"/> = **本次生效时长快照**
        /// （`SkillSystem.TrueBody` 经 cfg + BalanceClampRules 解析出来的那一个值）。机制槽 CD 缩放与
        /// HUD 冷却环分母都读这个快照，禁「每拍现读 cfg」：cfg 热改后账本会按旧时长记账、环按新时长画，
        /// 同一个 CD 被两份数撕开（E5 拍板：记账点与 HUD 环分母必须同源）。</para>
        /// </summary>
        public static void Begin(string soulId, float activeUntil, float durationSeconds)
        {
            s_soulId = soulId ?? "";
            s_activeUntil = activeUntil;
            s_durationSeconds = durationSeconds;
            s_cdUntil.Clear();
            // P2（真身攻击模板）：每次进真身重建读池（新 prefab 数据 / 新装配立即可见），并清空上轮在飞招
            // （上一轮没结算的招绝不允许跨变身补刀）。
            s_fallbackLoggedSoul = "";
            ResetTemplateCombo();
            BeastAttackRuntime.Reset();
        }

        private static void ResetTemplateCombo()
        {
            s_combo = new MonsterAttackComboState();
            s_comboActionPressAt = -1f;
            s_lastCastFrame = -1;
        }

        /// <summary>
        /// 本次真身时长快照（秒；未开身为 0）。
        /// 消费方：机制槽 CD 缩放（<see cref="BossMechanicRules.ResolveMechanicCdSecondsForKey"/>）与
        /// HUD 冷却环分母（<c>DouluoHud</c>）——两处必须拿同一个值（E5）。
        /// </summary>
        public static float DurationSeconds => s_durationSeconds;

        /// <summary>收尾/退世界/切魂统一清空运行时态与 CD 表。</summary>
        public static void Reset()
        {
            s_activeUntil = 0f;
            s_soulId = "";
            s_durationSeconds = 0f;
            s_cdUntil.Clear();
            // P2（真身攻击模板）：在飞模板招 + 读池缓存一并清（prefab / Attack / ItemData 引用随世界销毁失效）。
            s_fallbackLoggedSoul = "";
            ResetTemplateCombo();
            BeastAttackRuntime.Reset();
            // m15：施法锁窗同步清点（防卡死第二重）。真身收尾 SkillSystem.EndTrueBody 与退世界
            // DouluoDalu.ResetOnExitWorld 两条既有路径都经过这里 ⇒ 死亡/切魂/到期/退世界一次覆盖。
            TrueFormCastRuntime.Reset();
        }

        // B4（K5 防护③）：六安全阀强制解锁单点。死亡/受击硬直/传送/过场/真身到期（IsActive 假）
        // 任一成立且当前确实有锁窗或待放缓冲 ⇒ 立刻解锁（ForceRelease 同时作废待测量回传，防下一帧
        // 测量回调把锁窗又拉长）＋打断当前动作并清缓冲（B3 预留的 OnActionInterrupted 在此接线；§14.2：
        // 防解锁后突然放出旧招）。退真身/切魂/退世界仍走 Reset() 既有清点。判据在 Core
        // （TrueFormCastAnimRules.ShouldForceReleaseCastLock），宿主只传只读布尔。
        private static void EnforceCastLockSafetyValves(Player player)
        {
            if (player == null) return;
            if (!TrueFormCastRuntime.IsLocking(player) && !s_combo.HasBufferedPress) return;
            if (!TrueFormCastAnimRules.ShouldForceReleaseCastLock(
                player.IsDead(), player.IsStaggering(), player.IsTeleporting(), player.InCutscene(), IsActive)) return;
            TrueFormCastRuntime.ForceRelease();
            MonsterAttackComboRules.OnActionInterrupted(ref s_combo.ActionEndAt, ref s_combo.HasBufferedPress, Time.time);
        }

        private static float RemainingCd(int key)
        {
            float t;
            return s_cdUntil.TryGetValue(key, out t) ? Mathf.Max(0f, t - Time.time) : 0f;
        }

        // 槽 1-6 怪物技剩余冷却秒数（供 HUD CD 环读取；缺口/越界返回 0）。
        public static float RemainingCdSeconds(int slot)
        {
            if (slot < 1 || slot > TrueBodyInputRules.MonsterSlotCount) return 0f;
            return RemainingCd(slot);
        }

        // 槽 1-6 怪物技表冷却秒数（CSV cd，供 HUD CD 环分母；缺口/越界/计划缺失返回 0）。
        public static float BaseCdSeconds(string soulId, int slot)
        {
            var binding = TrueBodyInputRules.SlotSkill(soulId, slot);
            if (binding == null) return 0f;
            SkillPrimitivePlan plan;
            if (SkillPrimitiveRunner.TryGetPlan(binding.Value.SkillId, out plan) && plan != null)
                return Mathf.Max(0f, plan.Cd);
            return 0f;
        }

        // 主循环轮询（DouluoDalu.Update 调用）：左键普攻 / 右键重击。
        public static void Tick(Player player, SoulState soul)
        {
            // P2（真身攻击模板）：在飞招的延迟结算必须先推进——它要早于下面所有早退分支（陨石演出锁输入 /
            // !IsActive / 已收身），否则「按下去、真身恰好到期」那次判定会被永远跳过。空队列时本调用
            // 只有一数组长度判断，零开销。
            BeastAttackRuntime.Tick(player);
            // B4（K5 防护③ 六安全阀）：死亡/受击硬直/传送/过场/真身到期 ⇒ 强制解锁＋清缓冲（单点，见下）。
            EnforceCastLockSafetyValves(player);
            if (player == null || soul == null || !IsActive) return;
            // 片 4：陨石俯冲演出期**左/右键怪物技也停手**。为什么不能只靠 root 锁：
            // ChannelRootLockRules 只清移动通道（攻击通道刻意保留给引导技），而 Attack 键走 ZInput 直读——
            // 不挡就会出现「玩家在 60m 高空扑空挥砍」的怪相（伤害打不到东西，但动作/耐力/CD 照跑）。
            // 槽 1-6 由 SkillSystem.Cast 的闸挡，这里补左/右键。
            if (MeteorDescentRuntime.IsLockingInput) return;
            // m15：真身施法动作锁窗内的**左/右键重入自闸**（尘裁决 Q3=②）。
            // 为什么不能靠 SetControls 锁：Attack/SecondaryAttack 键走 ZInput 直读（本方法就是证据），
            // 不经 SetControls 的攻击通道，不清零就还能在施法动作里再开一招（观感=动作被自己打断）。
            // 为什么不能直接 return：下面的 TickFlightHover 必须继续跑，否则飞行悬停会断（Q6「不清 jump 通道」同源顾虑）。
            // 槽 1-6 **不受本自闸**：它们走 SkillSystem.Cast → CastMonsterSkill，可继续按，节奏由各自 CD 约束；
            // 但要说清楚——**施法动作锁对槽技同样生效**（槽技走 CastMonsterAttack 同样会 Play→起锁窗），
            // 真正「不锁」的只是这里的鼠标键重入自闸，不是槽位本身。
            if (!TrueFormCastRuntime.IsLocking(player))
            {
                if (ZInput.GetButtonDown("Attack"))
                {
                    CastMonsterAttack(player, soul, LeftKey, TrueBodyInputRules.ActionCdLeftSeconds,
                        TrueBodyInputRules.LeftSkill(s_soulId), costStamina: true);
                }
                if (ZInput.GetButtonDown("SecondaryAttack"))
                {
                    CastMonsterAttack(player, soul, HeavyKey, TrueBodyInputRules.ActionCdHeavySeconds,
                        TrueBodyInputRules.RightSkill(s_soulId), costStamina: true);
                }
            }
            // B3（K1/K3/K4/§14.2＋M-6）：模板真身闸后分支（AppliesTo 分流；BA5 起 Boss 也进来）——
            // 时序＝**先 flush 后缓冲判定**。闸内两鼠标分支原样保留（Boss 左键经池分支走轮播，
            // 中键/兽中键由 CastMonsterAttack 退役门静默挡掉）。
            // 缓冲读是闸后第二处 GetButtonDown("Attack")；首个字面量仍留在上面的 !IsLocking 闸内（保 L-14）。
            if (UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(soul.SoulId))
            {
                bool comboLocking = TrueFormCastRuntime.IsLocking(player);
                float comboCdRemaining = RemainingCd(LeftKey);
                // ① 先 flush：锁窗结束且冷却转好 ⇒ 自动放出缓冲的下一招（走 CastTemplateAttack 单一执行/发送点）。
                if (MonsterAttackComboRules.ShouldFlushBuffer(s_combo.HasBufferedPress, comboLocking, comboCdRemaining))
                {
                    if (!CastTemplateAttack(player, soul, LeftKey, costStamina: true))
                    {
                        // M-6②：flush 失败（非锁/CD 原因：体力不足/队列满）⇒ 清缓冲不重试。
                        MonsterAttackComboRules.OnFlushFailed(ref s_combo.HasBufferedPress);
                    }
                }
                // ② 后缓冲判定：见物理左键 ⇒ 无条件刷新 lastInputTime（M-6③，在 Core 首步）再判缓冲。
                if (ZInput.GetButtonDown("Attack"))
                {
                    // M-6①：cast 成功后同帧键仍为 down ⇒ 整帧禁入缓冲（否则无按键自动连招）。
                    bool castSucceededThisFrame = s_lastCastFrame == Time.frameCount;
                    MonsterAttackComboRules.OnPhysicalPress(ref s_combo.LastInputTime,
                        ref s_combo.HasBufferedPress, Time.time, comboLocking, RemainingCd(LeftKey),
                        castSucceededThisFrame);
                }
            }
            // M5-04 S4：S04 拍翼续航（Flight 被动）——空中按住跳跃键悬停。
            BossMechanicRuntime.TickFlightHover(player, soul);
        }

        // B3（K4）：测量值晚到（BeastAttackRuntime.Tick 消费同一份读数后转发）⇒ 以该发按键时刻为基准
        // 改写游标动作结束时刻；只认「当前这一发」（soulId + 按键时刻匹配），旧发的测量不得覆盖新发。
        internal static void OnTemplateActionMeasured(string soulId, float pressedAt, float measuredSeconds)
        {
            if (!string.Equals(soulId, s_soulId, StringComparison.Ordinal)) return;
            if (s_comboActionPressAt < 0f || !Mathf.Approximately(pressedAt, s_comboActionPressAt)) return;
            MonsterAttackComboRules.OnMeasuredLength(ref s_combo.ActionEndAt, pressedAt, measuredSeconds);
        }

        // 槽 1-6 怪物技（Cast 真身分支调用）；CD = CSV 行 cd（拍板 2/5），不扣耐力/魂力。
        // M5-04 S4：槽位带 MechanicKey 时走 BossMechanicRuntime.DispatchByKey（而非 SkillPrimitiveRunner），
        // runtime CD 自管；Volley 由映射 skill_id 解析落点伤害计划（S3 遗留①）；缺口位仍 null 提示不可用。
        public static bool CastMonsterSkill(Player player, SoulState soul, int slot)
        {
            if (player == null || soul == null || !IsActive) return false;
            if (slot < 1 || slot > TrueBodyInputRules.MonsterSlotCount) return false;
            var binding = TrueBodyInputRules.SlotBinding(s_soulId, slot);
            // P2（真身攻击模板）：兽系真身一律往模板分支走（有招就放、没招由下游给轻提示）。
            // 回退开关关闭时 `template` 恒 false，下面的旧分流（含「缺口位 → 真身形态暂无此动作」）逐字生效。
            bool template = UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s_soulId);
            // B3（K1/T-03/T-12）：兽真身槽键 Z/B/N/J/K/L 全部退役（静默 no-op）；放在机制位路由之前。
            // BA5（K-B1/K-B13）：AppliesTo 放开 Boss 后拆门为两谓词——template ∧ RetiresKey 才退役：
            // 兽槽键恒退役（RetiresKey 对兽槽键恒 true＝兽波终态，零行为变）；Boss 保留槽键（RetiresKey=false）
            // 落下方既有 binding.IsMechanic → CastMonsterMechanic 路由（机制分派一行不动）；
            // Boss 退役槽键（含技能行/缺口位）静默 no-op 零消耗。
            if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;
            if (!template && (binding == null || (binding.Value.IsGap && !binding.Value.IsMechanic)))
            {
                DouluoPlugin.ShowMsg("真身形态暂无此动作");
                return false;
            }
            if (binding != null && binding.Value.IsMechanic)
            {
                return CastMonsterMechanic(player, soul, slot, binding.Value);
            }
            return CastMonsterAttack(player, soul, slot, 0f, binding, costStamina: false);
        }

        // 机制位分派（M5-04 S4）：runtime CD 自管（长度单源 BossMechanicRules.ResolveMechanicCdSeconds），
        // Volley 借映射 skill_id 解析计划，委托 BossMechanicRuntime.DispatchByKey；Summon/Zone 无需借用（伤害自含）。
        // 片 4：陨石天降（MeteorDescent）是**两步操作**（无落点先武装选点，再按一次才施放）⇒
        //   1) CD 改在分派**之后**记（判据单源 BossMechanicRules.CommitsCooldownBeforeDispatch），
        //      否则第一次按 3 就被 6s CD 锁死，根本走不到第二步；
        //   2) 三态结果：Armed（只进了选点态）不记 CD、不报失败（Arm 自己已经提示过了）。
        // 片 6：CD 长度按 kind 分流（陨石天降 300s / 其余 6s），记账点与 HUD 环分母共用同一份判据。
        private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)
        {
            if (player == null || soul == null) return false;
            if (RemainingCd(key) > 0f)
            {
                DouluoPlugin.ShowMsg(binding.ActionName + " 冷却中");
                return false;
            }

            SkillPrimitivePlan volleyPlan = null;
            if (!string.IsNullOrEmpty(binding.SkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(binding.SkillId, out volleyPlan) || volleyPlan == null)
                {
                    DouluoPlugin.Log.LogWarning("[TrueBodyInput] 机制借用计划缺失: " + binding.SkillId);
                    DouluoPlugin.ShowMsg("技能数据缺失：「" + binding.ActionName + "」无法释放");
                    return false;
                }
            }

            // CD 记账时机单源在 Core（陨石天降等「先准备、后施放」的机制必须在分派后才记）；
            // CD 长度同样单源在 Core（陨石天降 300s、机制位默认 6s、m14 起毒云 28s 按机制键覆盖）。
            BossMechanicSpec spec;
            bool known = BossMechanicRules.TryGetSpec(soul.SoulId, binding.MechanicKey, out spec);
            bool commitAfter = known && !BossMechanicRules.CommitsCooldownBeforeDispatch(spec.Kind);
            // m14：改走「按机制键」解析（含每键覆盖表），与 HUD 冷却环分母同一入口 ——
            // 之前这里只看 kind，遇到按键定节奏的机制（毒云 28s）会账本记 6s、环也画 6s（都不对）。
            // T4-a（需求 truebody-v1 §E1/E5）：时长参数传**本次真身快照** `DurationSeconds`（非 cfg 现读）——
            // 默认 6s 档随本次时长缩放 clamp(d×0.10, 6, 30)；毒云 28 / S08 横扫 3 / 陨石 300 由 Core 先行返回不缩放。
            float mechanicCd = BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds);
            if (!commitAfter) s_cdUntil[key] = Time.time + mechanicCd;

            // 不写 soul.Cooldowns（污染读档），只用运行时 CD 表。
            // 片 6.2：记下上报序号 —— 分派链里若已给过**具体原因**（落点太远/未探索/区块未加载…），
            // 这里就不该再盖一句更模糊的「XX 释放失败」（端内就是只看到后者才说不清原因）。
            int reportSerial = SkillCastFailureFeedback.ReportSerial;
            BossMechanicDispatchResult outcome = BossMechanicRuntime.DispatchByKeyDetailed(
                player, soul, binding.MechanicKey, volleyPlan);

            if (commitAfter)
            {
                if (outcome == BossMechanicDispatchResult.Done) s_cdUntil[key] = Time.time + mechanicCd;
                // Armed = 只进了选点态：不记 CD（否则第二次按 3 会被判「冷却中」）、不报失败。
                if (outcome == BossMechanicDispatchResult.Armed) return false;
            }

            if (outcome != BossMechanicDispatchResult.Done)
            {
                // 只在「一路静默」时补通用句（否则玩家会看到两条，模糊的那条还会把具体原因挤出提示队列）
                if (SkillCastFailureFeedback.ReportSerial == reportSerial)
                {
                    DouluoPlugin.ShowMsg(binding.ActionName + " 释放失败");
                }
                return false;
            }
            // m15：机制位施法成功（Done）后的真身演出协调（与伤害/冷却记账无关，纯演出）。
            // 位置：必须在 outcome==Done 判定之后 —— Armed（陨石选点第一步）与失败分支都在上面返回了，
            // 早早打 trigger 会出现「只进了选点态，克隆体却已经在放招」。
            // 键：机制键（binding.MechanicKey），锁窗回落值取机制档（0.9s）。
            TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey, TrueFormCastAnimRules.MechanicFallbackSeconds);
            // C2（需求 truebody-v1）：远端施法动作同步。位置紧跟本地演出之后、且只在 outcome==Done 之后
            //（= 技能真的发生了）——与上行同一个成功点，两个“技能没发生”的早退分支（Armed / 失败）都在上面返回了。
            // key 就是本次激活的运行时键：槽技 1-6 直接过；左/右键（-1/-2）由 Core 的 IsCoveredSlot 挡掉（本单不做）。
            CoopSyncManager.SendTrueBodyCastVisual(player, key);
            return true;
        }

        private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,
            TrueBodyInputBinding? binding, bool costStamina)
        {
            if (player == null || soul == null) return false;
            // BA5（K-B1/K-B13）：(魂,键) 退役门——必须在机制优先分支**之前**：Boss 中键今天绑机制
            //（S02/S03/S08），不挡在这里开门后中键机制仍会触发。退役键/中键静默 no-op 零消耗
            //（不落任何招、不扣耐力、不进 CD、无提示）；兽中键也在此静默 no-op（与旧 CastTemplateAttack
            // 中键守卫行为一致）；左键 RetiresKey=false ⇒ 过门走池分支轮播。回退开关关闭时本门恒不生效
            //⇒ 旧路径逐字生效（与下方池分支条件同源）。
            if (UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(soul.SoulId)
                && MonsterAttackTemplateRules.RetiresKey(soul.SoulId, key)) return false;
            // M5-04 S4b：右键重击支持 MechanicKey（S02 根须地刺）——机制位走 CastMonsterMechanic，
            // runtime CD 自管（MechanicCdSeconds）、不扣耐力（Boss 机制非物理挥击）；左键不绑机制（兽/Boss 左键走轮播）不受影响。
            // P2 起本判断上提到缺口位判定之前（旧代码在缺口位之后），并把「binding 非空」写进条件——
            // 模板分支可能带着 null 绑定进来，null 不再一律早退。语义未变：机制位仍恒优先（保留键经上方退役门后照旧落这里）。
            // BA5（K-B1/K-B13）：机制键在 S 系；AppliesTo 已放开 Boss，但退役槽键/中键在上方退役门已静默 no-op，
            // 走到这里的机制绑定只剩保留键（RetiresKey=false）⇒ 机制优先语义对保留键不变。
            if (binding != null && binding.Value.IsMechanic)
            {
                return CastMonsterMechanic(player, soul, key, binding.Value);
            }

            // P2（真身攻击模板）：22 只兽＋8 只 Boss（BA5 起）的真身攻击改走「怪物原版招」（招式/动画/几何/投射物全来自 prefab）。
            // 本单只换来源、**不换伤害**：结算用的是怪物那件隐形武器的伤害与击退（P3 才接我方公式）。
            // 位置：在机制位之后、旧路径之前。先问机制位是为了保留键（RetiresKey=false）机制仍优先，
            // 而不会静默退化成一个普通挥击（退役键/中键已在上方退役门挡掉）。
            // 池为空（prefab 无 Humanoid / 武器池读不出有效招）⇒ **整只魂回落旧路径**（行为与改造前一致）：
            // 池空意味着「这只怪根本读不到招」，继续走模板只会把一整只魂变成无攻击可用；
            // 而池非空、但这一槽没招，才是规格 §五 要的「留空 + 轻提示」。
            // 池空的具体原因已由 BeastAttackPool 去重告警过（humanoid/empty/nomoves 三类），这里只在每只
            // 魂每轮真身第一次按下去时补一句「已回落」，避免每次按键都刷日志。
            if (UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(soul.SoulId))
            {
                if (BeastAttackPool.Get(soul.SoulId).Count > 0)
                {
                    return CastTemplateAttack(player, soul, key, costStamina);
                }
                if (!string.Equals(s_fallbackLoggedSoul, soul.SoulId, StringComparison.Ordinal))
                {
                    s_fallbackLoggedSoul = soul.SoulId;
                    DouluoPlugin.Log.LogWarning("[TrueBodyInput] 怪物招池为空，本魂回落旧技能路径: soul=" + soul.SoulId);
                }
            }

            // ---------- 以下为旧路径（模板分支未接管：回退开关关闭 / 非模板魂 / 池为空）----------
            if (binding == null || (binding.Value.IsGap && !binding.Value.IsMechanic))
            {
                DouluoPlugin.ShowMsg("真身形态暂无此动作");
                return false;
            }
            if (RemainingCd(key) > 0f)
            {
                DouluoPlugin.ShowMsg(binding.Value.ActionName + " 冷却中");
                return false;
            }

            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(binding.Value.SkillId, out plan) || plan == null)
            {
                DouluoPlugin.Log.LogWarning("[TrueBodyInput] 怪物技计划缺失: " + binding.Value.SkillId);
                DouluoPlugin.ShowMsg("技能数据缺失：「" + binding.Value.ActionName + "」无法释放");
                return false;
            }

            // 保留原版耐力消耗（拍板 2）：普攻/重击扣耐力，不足则退回不发动；槽技不扣（走 CSV CD）。
            if (costStamina)
            {
                if (!player.HaveStamina(AttackStaminaCost))
                {
                    DouluoPlugin.ShowMsg("耐力不足");
                    return false;
                }
                player.UseStamina(AttackStaminaCost);
            }

            // 槽技 CD = CSV 行 cd；左/右 = 固定拍板值。绝不写 soul.Cooldowns。
            float cd = fixedCd > 0f ? fixedCd : Mathf.Max(0f, plan.Cd);
            s_cdUntil[key] = Time.time + cd;

            // 不扣魂力、不写冷却、不过激活门禁（SkillPrimitiveRunner.Execute 语义）。
            // M5-03 S6 审查中A：来源级标记——Execute 同步执行期间置 true（try/finally 复位，绝不空 catch）。
            s_monsterSkillCastActive = true;
            bool executed;
            SkillExecutionContext castCtx;
            try
            {
                // A-2（联机表现 A）：改走带上下文出参的重载（既有重载只是转调它），拿本次施放 ctx 供补发 Ex 包。
                executed = SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx);
            }
            finally
            {
                s_monsterSkillCastActive = false;
            }

            // m14 S03：重拳近战演出对齐（原版 punch 起手音直放）。
            // 判据/名单在 Core（BossMeleeSfxRules），未登记的 (soulId, skillId) 直接返回、零开销。
            // 放在 Execute 之后且**只在 Execute 真返回 true 时**出声（Execute 内部失败=技能没发生，
            // 上面各失败分支早退只是「没进到这一步」，两者都要挡住假反馈）。
            if (executed) DdBossMeleeSfx.PlayCast(player, soul.SoulId, binding.Value.SkillId);

            // m16 S08：CSV 计划行的原版命中演出（锁链砸击 → fx_frozenking_chain_ground_impact_1）。
            // 判据/名单单源在 Core（FrozenKingSkillRules.CastFxFor），未登记零开销早退；
            // 与上一条同范式——只在 Execute 真返回 true 时放（技能没发生就不放演出，防假反馈）。
            if (executed) FrozenKingSkillFx.PlayCastFx(player, soul.SoulId, binding.Value.SkillId);

            // m15：真身施法演出协调（与上一条同范式：**只在 Execute 真返回 true 时**播，技能没发生就不播不动画）。
            // 锁窗回落值按**键位分档**（左 0.45 / 右 0.75 / 槽技 0.9）——判据单源在 Core（FallbackSecondsForAction），
            // 宿主不得自己写秒数字面量。
            if (executed)
            {
                TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,
                    TrueFormCastAnimRules.FallbackSecondsForAction(key == LeftKey, key == HeavyKey));
                // C2（需求 truebody-v1）：远端施法动作同步。与上行同一判定面——只在 executed==true
                //（SkillPrimitiveRunner.Execute 真返回成功）时发，技能没发生就不发（防假反馈）。
                // key 槽技 1-6 直通；左/右键 -1/-2 由 Core 的 IsCoveredSlot 挡掉（本单不做）。
                CoopSyncManager.SendTrueBodyCastVisual(player, key);
                // A-2（联机表现 A）：真身怪物技 CSV 路径补发 Ex 包（与普通 CastSkill 同一 RPC/编解码，零新 RPC）——
                // 远端由此获得主预设/余留圈/领域/附加原版演出（鹿王 Eikthyr 仅在这条路触发）。
                // 上下文临时写到 LastCastContext 供打包器消费（方法内部消费后置空，finally 再兵底）。
                SkillSystem.LastCastContext = castCtx;
                try
                {
                    CoopSyncManager.SendSkillCastVisualExBySkillId(player, binding.Value.SkillId, plan.Slot, soul, true);
                }
                finally
                {
                    SkillSystem.LastCastContext = null;
                }
            }
            return true;
        }

        // P2（真身攻击模板）：模板招的接入点。
        // 消耗口径与旧路径同值同序：左/右键扣耐力（AttackStaminaCost）、槽 1-6 不扣；冷却取 Core 单源
        // （MonsterAttackTimingRules.CooldownSecondsForSlot，模板招没有 CSV 行的 cd 可依）。
        // 与旧路径的差别只在「招从哪来」：不再查 SkillPrimitivePlan，改由 BeastAttackRuntime 从 prefab 读池取招。
        // 返回值 true 只代表「已排上」（伤害在动画中点由 BeastAttackRuntime.Tick 结算），不是「已命中」。
        private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)
        {
            // B3（K1/T-03）：兽模板真身只认鼠标左键（中键 HeavyKey 静默 no-op，零消耗）。
            if (key != LeftKey) return false;

            // B3（K3）：左键读单游标（同一个下标同时决定动作与判定；不再由按键反推槽位）。
            int count = BeastAttackPool.Get(soul.SoulId).Count;
            int slotIndex = MonsterAttackComboRules.ResolveIndexOnPress(
                s_combo.NextIndex, count, Time.time, s_combo.ActionEndAt, s_combo.LastInputTime,
                s_combo.HasBufferedPress, MonsterAttackComboRules.IdleResetSeconds);
            if (slotIndex < 0) return false;

            if (RemainingCd(key) > 0f)
            {
                // R-10：冷却拒按会被兽侧闸后分支缓冲（§14.2 深度 1），提示改「已排队」（旧「冷却中」语义不符）。
                DouluoPlugin.ShowMsg("已排队");
                return false;
            }

            // 没有这一招 ⇒ 轻提示 + 零消耗（规格 §五：怪物有几招就几招，留空位按键无响应）
            if (!BeastAttackRuntime.CanExecute(soul.SoulId, slotIndex))
            {
                DouluoPlugin.ShowMsg(MonsterAttackTimingRules.NoSuchMoveMessage(slotIndex));
                return false;
            }

            // 保留原版耐力消耗（拍板 2）：先查后扣——「没排上」不得白扣一次耐力。
            if (costStamina && !player.HaveStamina(AttackStaminaCost))
            {
                DouluoPlugin.ShowMsg("耐力不足");
                return false;
            }

            // 缺陷 2（联机视觉）：TryExecute 顺带把本次实际播放的动画名交回（含随机变体），供下面广播给远端。
            if (!BeastAttackRuntime.TryExecute(player, soul.SoulId, slotIndex, out string animTrigger)) return false;

            // B4（K5/T-05）：模板招开锁——TryExecute 已打过动作 trigger，这里直调 BeginLock 开一次锁窗
            //（不重打 trigger）。乐观锁先按兜底值（1.0s）立刻生效，下一帧测量回传再按实测长度收紧/判废。
            TrueFormCastRuntime.LockAfterTriggerFired(player, animTrigger);

            // 与旧路径一样只写运行时 CD 表，绝不写 soul.Cooldowns（会污染读档）。
            if (costStamina) player.UseStamina(AttackStaminaCost);
            s_cdUntil[key] = Time.time + MonsterAttackTimingRules.CooldownSecondsForSlot(slotIndex);
            // 缺陷 2（联机视觉）：远端施法动作同步。只在 TryExecute 返回 true（= 本次招真排上了）之后发，
            // 一次施放恰一次（与上两处 SendTrueBodyCastVisual 同口径）；失败早退分支都在上面 return 了。
            // 为何不复用 SendTrueBodyCastVisual：那个通道靠远端按 slot 反查静态表，无法承载运行时动态动画名，
            // 且不含左/右键（key=-1/-2）。这里直接发本次实际播放的 trigger 名。
            CoopSyncManager.SendTrueFormAttackAnim(player, animTrigger);
            // B3（K3/K4/§14.2）：出招成功 ⇒ 提交游标（下标 +1、刷 LastInputTime、按兜底记 ActionEndAt、清缓冲），
            // 并记成功帧（M-6① 同帧守卫用）。flush 与物理按键都经过这里（单一提交点）。
            float now = Time.time;
            MonsterAttackComboRules.CommitPress(ref s_combo.NextIndex, ref s_combo.ActionEndAt,
                ref s_combo.LastInputTime, ref s_combo.HasBufferedPress, slotIndex, count, now,
                MonsterAttackTimingRules.FallbackAttackLengthSeconds);
            s_comboActionPressAt = now;
            s_lastCastFrame = Time.frameCount;
            return true;
        }
    }

    // M5-05 切片 B：真身结束虚弱施加（宿主）。按「进身快照 soulId」取虚弱剖面，避洗练/切魂漂移
    // （洗练先改 SoulId 再 EndTrueBody、dd_setsoul 反之，读 soul.SoulId 口径不一，见 recon A2）。
    // 快照在 TrueBody 成功时由 SkillSystem 调 BeginSnapshot 记录；OnEnded 消费一次即清空（幂等）。
    // 死亡跳过（复活不残留虚弱）；器/辅助（category=weapon）→ 通用轻度虚弱（切片 F）；兽/Boss 按六类剖面。
    // 特殊机制 flag 只登记进 s_activeMechanic / s_weaknessUntil，由切片 C（WeaknessControl）消费。
    public static class TrueBodyWeakness
    {
        private static string s_snapshotSoulId = "";

        // 最近一次已施加虚弱的剖面（f31 探针回显；OnEnded 消费快照后仍可读，新一轮 BeginSnapshot 清空）。
        private static string s_lastWeaknessProfile = "";

        // 虚弱期特殊机制状态（切片 C 引擎钩子消费；到期自动失效）。
        private static WeaknessMechanic s_activeMechanic = WeaknessMechanic.None;
        private static float s_weaknessUntil = 0f;

        // T4-a（需求 truebody-v1 §E5/E10）：进身时的**本次真身时长快照**。
        // 为什么不能读 `TrueBodyInput.DurationSeconds`：`SkillSystem.EndTrueBody` 开头就是 `TrueBodyInput.Reset()`，
        // 跑到 `OnEnded` 时那边已经归 0。所以虚弱公式的入参必须由 `BeginSnapshot` 自己拍一份。
        private static float s_snapshotDurationSeconds = 0f;

        // 本次**实际施加**的虚弱窗长度（秒；0 = 未施加/已清）。
        // 这是「虚弱窗有多长」的唯一运行时真源：WeaknessControl 靠它反推 elapsed（E10）。
        private static float s_weaknessDurationSeconds = 0f;

        /// <summary>进身快照 soulId（探针/调试回显；OnEnded 消费后清空）。</summary>
        public static string SnapshotSoulId => s_snapshotSoulId;

        /// <summary>最近一次已施加虚弱的 weakness_profile（无/未施加为空串；真身结束后 snapshot 已清但此缓存仍可读）。</summary>
        public static string LastWeaknessProfile => s_lastWeaknessProfile;

        /// <summary>当前生效的特殊机制标记（虚弱窗口内），无虚弱/已到期为 None。</summary>
        public static WeaknessMechanic ActiveMechanic =>
            Time.time < s_weaknessUntil ? s_activeMechanic : WeaknessMechanic.None;

        /// <summary>虚弱窗口剩余秒数（0 = 无虚弱/已到期）。</summary>
        public static float RemainingSeconds => Mathf.Max(0f, s_weaknessUntil - Time.time);

        /// <summary>
        /// 本次实际施加的虚弱窗**总长**（秒；0 = 未施加）。
        /// <para>T4-a §E10：`WeaknessControl` 必须用它（而不是任何剖面常量）反推窗内 elapsed，
        /// `elapsed = WeaknessDurationSeconds - RemainingSeconds`。旧实现拿 VenomDurationSeconds(6) 当分母，
        /// 公式改 19s 后会算出 -13 → 钳 0 → 整段 19s 持续锁输入（功能反向损坏）。</para>
        /// </summary>
        public static float WeaknessDurationSeconds => s_weaknessDurationSeconds;

        /// <summary>
        /// TrueBody 成功时记录进身快照（避洗练/切魂漂移；重进覆盖旧快照）。
        /// <para>T4-a §E5：<paramref name="durationSeconds"/> = 本次生效时长快照，供 <see cref="OnEnded"/> 算
        /// 虚弱窗（10 + d×3%）——结束时刻已经拿不到开身时的那个局部变量了。</para>
        /// </summary>
        public static void BeginSnapshot(string soulId, float durationSeconds)
        {
            s_snapshotSoulId = soulId ?? "";
            s_snapshotDurationSeconds = durationSeconds;
            s_activeMechanic = WeaknessMechanic.None;
            s_weaknessUntil = 0f;
            s_weaknessDurationSeconds = 0f;
            s_lastWeaknessProfile = ""; // 新一轮真身开始，清旧虚弱剖面缓存
        }

        /// <summary>退世界/重生兜底清空快照与机制态（防跨档泄漏）。</summary>
        public static void Reset()
        {
            s_snapshotSoulId = "";
            s_snapshotDurationSeconds = 0f;
            s_activeMechanic = WeaknessMechanic.None;
            s_weaknessUntil = 0f;
            s_weaknessDurationSeconds = 0f;
            s_lastWeaknessProfile = "";
        }

        public static void OnEnded(SoulState soul, Player player)
        {
            if (soul == null) { s_snapshotSoulId = ""; s_snapshotDurationSeconds = 0f; return; }
            string snapshotId = s_snapshotSoulId;
            // T4-a §E5：时长快照同样一次性消费（先取后清，与 soulId 同句式）
            float snapshotDuration = s_snapshotDurationSeconds;
            s_snapshotSoulId = ""; // 快照一次性消费，无论是否施加（幂等/防残留）
            s_snapshotDurationSeconds = 0f;

            // 死亡跳过：死亡也走 EndTrueBody（recon F），复活后不应残留虚弱。
            if (player == null || player.IsDead()) return;
            if (string.IsNullOrEmpty(snapshotId)) return;

            var def = WuhunData.ById(snapshotId);
            if (def == null) return;
            var spec = TrueBodyWeaknessRules.WeaknessFor(def.WeaknessProfile, def.Profile, def.Category, snapshotDuration);
            if (!spec.HasValue) return;

            // 缓存剖面：OnEnded 消费快照后（s_snapshotSoulId 已清）dd_weakness 仍可回显 profile（f31 探针）。
            s_lastWeaknessProfile = def.WeaknessProfile ?? "";

            // 幂等刷新：先撤销旧 form:weak: 前缀再写（recon F：切魂可能连续两次 EndTrueBody）。
            soul.Ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);
            var stats = spec.Value.Stats;
            for (int i = 0; i < stats.Count; i++)
            {
                var w = stats[i];
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = w.SourceKey,
                    DisplayName = w.DisplayName,
                    SourceLabel = soul.SoulName,
                    Stat = w.Stat,
                    Value = w.Value,
                    Duration = spec.Value.DurationSeconds
                }, Time.time);
            }

            // 特殊机制 flag 登记（切片 C 消费；到期由 ActiveMechanic 的 s_weaknessUntil 判定）。
            // T4-a §E10：窗长（spec.DurationSeconds，= 10 + d×3%）同时记进 s_weaknessDurationSeconds——
            // WeaknessControl 靠它反推 elapsed，绝不能再拿剖面常量当分母。
            s_activeMechanic = spec.Value.Mechanic;
            s_weaknessDurationSeconds = spec.Value.DurationSeconds;
            s_weaknessUntil = Time.time + spec.Value.DurationSeconds;
        }
    }
}
