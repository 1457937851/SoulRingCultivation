using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 02（服主管理面板）：管理操作执行层（无 UI；AdminPanel 负责门禁/目标/审计编排，本类只做操作语义）。
    //
    // 换魂 = 01 共享核心 SoulResetRules 全清变体（与 dd_setsoul 装配点同构镜像——02 新增装配点自带位置锁：
    //   tests/AdminPanelWiringLockTests 锁定「改 SoulId 必须落在 apply 步内、先于 SaveHandler」，变异实测真红）。
    // 加环 = SoulState.DebugAbsorbRing（管理员语义：不走震荡流程/不校验等级门槛；只读、满环、**震荡会话中**三道闸仍在）。
    // 加技 = dd_learnskill（GrantFromRing 循环）/ dd_learnbyname（LearnSpecific 按名指定）路径。
    // 清技 = dd_clearskills（按玩家全清）/ 按技能移除（AdminPanelRules.TryRemoveSkillByQuery 纯核心）。
    // 给经验 = dd_xp 同口径（Goal A06-e：目标端同理复用 SoulState.AddExp 单源，不复制命令代码）。
    // 另存为模板 = SkillDefV3TemplateSeeds.TrySaveAsTemplate + SkillForgeTemplateStore.Save（H5 模板发现三来源③）。
    //
    // 阶段2（A06-b 尘拍板）：本方法集是面板 self 操作与目标端远程执行的共用语义层（AdminRemoteRuntime 在目标端
    //   复用同一批方法，self 语义零改动）；本机/远程路由与权限在面板层/AdminRemoteRules 管，本类只做操作语义。
    // 只读保护（存档版本过高）一律拒绝写操作，与 DebugAbsorbRing/换魂同口径。
    // ============================================================================================
    public static class AdminOps
    {
        // ============================================================================================
        // 换魂（全清变体原子序列；位置锁锁定的装配点——SoulId 赋值必须留在 apply 步内、SaveHandler 之前）
        // ============================================================================================

        public static bool RunSwitchSoul(SoulState soul, Player player, WuhunDef def, out string error, out bool tierOnly)
        {
            error = null;
            tierOnly = false;
            if (soul == null) { error = "目标角色状态不存在"; return false; }
            if (player == null) { error = "本地玩家不存在"; return false; }
            if (def == null) { error = "目标武魂不存在"; return false; }
            if (soul.IsReadOnly) { error = "只读保护模式：当前存档版本过高，无法换魂"; return false; }
            // M5-03 S2 拍板 3：真身期禁切魂（与 dd_setsoul 同口径，先等真身结束）
            if (Time.time < soul.TrueBodyUntil) { error = "真身期间无法切换武魂（先等真身结束）"; return false; }

            int modelTier;
            if (def.Category == "weapon")
            {
                modelTier = SoulModels.RollModelTier(def.Id);
            }
            else
            {
                modelTier = 0;
            }

            // 同武魂重设（对齐 dd_setsoul 非换魂分支：ConsoleCommands.DdSetSoul 同款口径）：
            // 仅档位重设，不清技能/魂环/冷却。不赋值 SoulId——身份未变，保持位置锁契约「SoulId 赋值只在 apply 步」。
            if (string.Equals(soul.SoulId, def.Id, StringComparison.Ordinal))
            {
                try
                {
                    soul.ModelTier = modelTier;
                    soul.RefreshAffixBonus();
                    soul.RefreshPassiveBonus();
                    soul.Save();
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[AdminPanel] 同武魂重设档位失败：" + e.Message);
                    error = "同武魂重设档位失败：" + e.Message;
                    tierOnly = true;
                    return false;
                }
                tierOnly = true;
                return true;
            }

            // 换魂前快照（停机补偿回滚用；apply 前失败时字段本就未动，还原幂等无害）
            string prevId = soul.SoulId;
            string prevCategory = soul.SoulCategory;
            int prevTier = soul.ModelTier;
            float prevMastery = soul.Mastery;
            int prevLevel = soul.Level;
            float prevExp = soul.Exp;
            string prevSkills = soul.LearnedSkills;
            // 单 C2：精调表也要进回滚快照（清孤儿会改写 TuneTable，序列失败必须一并还原）
            string prevTune = soul.TuneTable;
            List<AbsorbedRingRecord> prevRings = soul.Rings;
            Dictionary<int, float> prevCooldowns = soul.Cooldowns;
            // 成长路线批 B2（spec §2.5）：换魂（异武魂）清空当前路线、保留预设；失败补偿时原样写回。
            // 同武魂重置分支（上行）不触发。
            string prevGrowthRoute = GrowthRouteRuntime.SnapshotRouteWire(soul);

            var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear);
            var actions = new SoulResetRules.DelegateActions
            {
                // 退附体（含 30s 兽魂爪硬还原）
                DetachBeastHandler = () =>
                {
                    try
                    {
                        if (BeastForm.Active) BeastForm.Exit(player, "");
                        SkillSystem.RestoreClaws(player);
                        return true;
                    }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[AdminPanel] 退附体失败：" + e.Message); return false; }
                },
                // 收魂绑装备
                CollectSoulboundGearHandler = () =>
                {
                    try { SkillSystem.RemoveSoulboundGear(player); return true; }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[AdminPanel] 收魂绑装备失败：" + e.Message); return false; }
                },
                // 结束真身：撤销真身残留（账本/武器因子/视觉），冷却 TrueBodyReady 保留（工单 06 切片 F）
                EndTrueBodyHandler = () =>
                {
                    try { SkillSystem.EndTrueBody(soul, player); return true; }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[AdminPanel] 结束真身失败：" + e.Message); return false; }
                },
                // G44（12 单 c 片）：换魂清槽重绑（替身身份随武魂定义走，换魂后残留无意义）
                // G24 C4-3：连招窗口账本同一失效点，同步清（本地计时态不跨身份泄漏）
                ClearSlotRebindsHandler = () =>
                {
                    try
                    {
                        SkillSlotRebindRuntime.Clear(soul);
                        // 片 4c-3（A-new-3 / B-4）：域活性清场（AdminPanel 换魂同口径）
                        SkillSystem.ClearSkillOwnedStateForSoulChange(player, soul);
                        return true;
                    }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[AdminPanel] 清槽重绑失败：" + e.Message); return false; }
                },
                // 改 SoulId + 全清落地：清项按核心 plan.Scope 分支（MIN-1 单源闭环，禁另写清项清单）；
                // 契合度/魂力不动；等级按 MAJ-1 尘拍板同步降级（环清零→上限回落，防读档静默钳级不可逆）。
                ApplySoulIdentityHandler = () =>
                {
                    soul.SoulId = def.Id;
                    soul.SoulCategory = def.Category;
                    soul.ModelTier = modelTier;
                    // 成长路线批 B2（spec §2.5）：换魂成功分支清当前路线（与 dd_setsoul 异武魂分支同口径）
                    GrowthRouteRuntime.OnSoulIdentityChanged(soul);
                    if ((plan.Scope & SoulResetRules.ClearScope.Skills) != 0) soul.LearnedSkills = "";
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0) soul.Rings = new List<AbsorbedRingRecord>();
                    if ((plan.Scope & SoulResetRules.ClearScope.Cooldowns) != 0) soul.Cooldowns = new Dictionary<int, float>();
                    // MAJ-1 尘拍板：环清零后按 dd_trimrings 口径当场同步降级（等级钳到新上限、Exp 清零），
                    // 必须留审计日志；换魂全清变体必走此分支（环保留变体无此步）。
                    if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0)
                    {
                        int levelBefore = soul.Level;
                        if (SoulResetRules.SyncLevelAfterFullClear(soul.Level, soul.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp))
                        {
                            soul.Level = newLevel;
                            soul.Exp = newExp;
                            DouluoPlugin.Log.LogInfo("[AdminPanel] 换魂全清：环清零等级上限回落，同步降级 Lv" + levelBefore + " -> Lv" + soul.Level + "（Exp 清零，与 dd_trimrings 同口径）");
                        }
                    }
                    soul.RefreshAffixBonus();
                    soul.RefreshPassiveBonus();
                    return true;
                },
                // 全清变体无补发钩子（核心序列不含 preserved_rings_hook 步；防御性 false）
                OnPreservedRingsHandler = () => false,
                // 落盘收尾一次（不逐步骤存）
                SaveHandler = () =>
                {
                    try
                    {
                        // 单 C2：换魂后技能集合已变 ⇒ 落盘前清精调孤儿条目（换魂 = 新身份，旧档位基本全清）
                        TuneInvestmentRuntime.PruneOrphans(soul);
                        soul.Save();
                        return true;
                    }
                    catch (Exception e) { DouluoPlugin.Log.LogWarning("[AdminPanel] 保存失败：" + e.Message); return false; }
                },
                // 停机补偿：还原换魂前字段（等级/Exp 亦一并还原，防降级半态残留）
                CompensateHandler = (failedStep) =>
                {
                    soul.SoulId = prevId;
                    soul.SoulCategory = prevCategory;
                    soul.ModelTier = prevTier;
                    soul.Mastery = prevMastery;
                    soul.LearnedSkills = prevSkills;
                    soul.TuneTable = prevTune;
                    soul.Rings = prevRings;
                    soul.Cooldowns = prevCooldowns;
                    soul.Level = prevLevel;
                    soul.Exp = prevExp;
                    // 成长路线批 B2：补偿时一并还原被清的当前路线
                    GrowthRouteRuntime.RestoreRouteWire(soul, prevGrowthRoute);
                    soul.RefreshAffixBonus();
                    soul.RefreshPassiveBonus();
                }
            };
            var result = SoulResetRules.Execute(plan, actions, new SoulResetAuditLog());
            if (!result.Success)
            {
                DouluoPlugin.Log.LogError("[AdminPanel] 换魂序列失败（步骤 " + result.FailedStep + "），已停机补偿，未落盘");
                error = "换魂失败（" + result.FailedStep + "），已回滚，未保存";
                return false;
            }
            return true;
        }

        // ============================================================================================
        // 加环（DebugAbsorbRing 管理员语义：不走震荡流程/不校验等级门槛；只读、满环、震荡会话中三道闸仍在）
        // ============================================================================================

        public static bool AddRing(SoulState soul, int year, out string detail)
        {
            detail = null;
            if (soul == null) { detail = "目标角色状态不存在"; return false; }
            if (soul.IsReadOnly) { detail = "只读保护模式：当前存档版本过高，无法加环"; return false; }
            if (soul.RingsAbsorbed >= SkillSlotRules.MaxSlots)
            {
                detail = "魂环槽已满（" + SkillSlotRules.MaxSlots + "/" + SkillSlotRules.MaxSlots + "）";
                return false;
            }
            try
            {
                // 如实回报：DebugAbsorbRing 可能被只读/满环/震荡三道闸拒绝（返回 false），不得再宣称「已加环」。
                // 只读与满环在函数上方已各自 detail+return，因此走到这里的唯一剩余原因就是震荡闸。
                if (!soul.DebugAbsorbRing(year))
                {
                    detail = "加环被拒：灵魂震荡尚未平息（震荡中不允许加环）";
                    return false;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 加环失败：" + e.Message);
                detail = "加环失败：" + e.Message;
                return false;
            }
            detail = "已加环 " + year + " 年（槽 " + soul.RingsAbsorbed + "/" + SkillSlotRules.MaxSlots + "）";
            return true;
        }

        // ============================================================================================
        // 加技（dd_learnskill 随机循环 / dd_learnbyname 按名指定）
        // ============================================================================================

        public static bool LearnSkills(SoulState soul, int count, string forceType, string skillName, out string detail)
        {
            detail = null;
            if (soul == null) { detail = "目标角色状态不存在"; return false; }
            if (soul.IsReadOnly) { detail = "只读保护模式：当前存档版本过高，无法修改魂技"; return false; }
            if (!soul.IsAwakened) { detail = "尚未觉醒武魂"; return false; }
            string force = forceType == "active" || forceType == "passive" ? forceType : null;

            if (!string.IsNullOrWhiteSpace(skillName))
            {
                // dd_learnbyname 路径：按名指定学习（wuhunId = 当前武魂；找不到/已学/位满返回 null）
                string name = skillName.Trim();
                LearnedSkill got;
                try { got = SkillSystem.LearnSpecific(soul, soul.SoulId, name); }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[AdminPanel] 按名加技失败：" + e.Message);
                    got = null;
                }
                if (got == null)
                {
                    detail = "按名加技失败（找不到/已学/位满）：「" + name + "」";
                    return false;
                }
                soul.Save();
                detail = "已学「" + got.Name + "」（" + got.Type + "，slot " + got.Slot + "）";
                return true;
            }

            // dd_learnskill 路径：随机循环（force 传 null = 自动；active/passive = 强制类型）
            var gotList = new List<string>();
            for (int i = 0; i < count; i++)
            {
                if (SkillSystem.ParseLearned(soul.LearnedSkills).Count >= SkillSystem.MaxSkills) break;
                var s = SkillSystem.GrantFromRing(soul, "", force);
                if (s == null) break;
                gotList.Add(s.Type + "「" + s.Name + "」[" + (string.IsNullOrEmpty(s.SkillId) ? s.WuhunId : s.SkillId) + "]");
            }
            if (gotList.Count == 0)
            {
                detail = "本轮未学会任何魂技（位满/池耗尽）";
                return false;
            }
            soul.Save();
            detail = "本轮学会 " + gotList.Count + " 个：" + string.Join("，", gotList.ToArray());
            return true;
        }

        // ============================================================================================
        // 清技：按玩家全清（dd_clearskills 同口径）/ 按技能移除一条（AdminPanelRules 纯核心）
        // ============================================================================================

        public static bool ClearAllSkills(SoulState soul, out string detail)
        {
            detail = null;
            if (soul == null) { detail = "目标角色状态不存在"; return false; }
            if (soul.IsReadOnly) { detail = "只读保护模式：当前存档版本过高，无法清空魂技"; return false; }
            soul.LearnedSkills = "";
            soul.Cooldowns.Clear();
            soul.RefreshPassiveBonus();
            soul.Save();
            detail = "已清空魂技（0/" + SkillSlotRules.MaxSlots + "）";
            return true;
        }

        public static bool RemoveSkillOne(SoulState soul, string query, out string removedDisplay, out string detail)
        {
            detail = null;
            removedDisplay = null;
            if (soul == null) { detail = "目标角色状态不存在"; return false; }
            if (soul.IsReadOnly) { detail = "只读保护模式：当前存档版本过高，无法移除魂技"; return false; }
            if (!AdminPanelRules.TryRemoveSkillByQuery(soul.LearnedSkills, query, out string newCsv, out removedDisplay, out string error))
            {
                detail = error;
                return false;
            }
            soul.LearnedSkills = newCsv;
            soul.RefreshPassiveBonus();
            soul.Save();
            // A-3：移除会留槽位空洞，重登 NormalizeLearned 压缩后其余魂技按键会前移补齐——如实告知（零逻辑改动）
            detail = "已移除技能「" + removedDisplay + "」（重登后其余魂技按键会前移补齐）";
            return true;
        }

        // ============================================================================================
        // 给经验（A06-e，dd_xp 同口径：直接复用 SoulState.AddExp 规则层——Exp 累加 → CheckLevelUp 按
        //   LevelCap(rings)=10*(rings+1)（受 cfg 等级上限封顶）钳级、到顶把溢出经验钳到当级需求量 → Save。
        //   dd_xp 本身没有上限钳制（AddExp 仅判 amount>0），协议/面板层用 AdminPanelRules.MaxGrantXp 加合理上限
        //   防 int→float 溢出；本方法再判一次防直调越界。只增不减 ⇒ 不可逆分类＝否（不需二次确认）。
        // ============================================================================================

        public static bool GrantXp(SoulState soul, int amount, out string detail)
        {
            detail = null;
            if (soul == null) { detail = "目标角色状态不存在"; return false; }
            if (soul.IsReadOnly) { detail = "只读保护模式：当前存档版本过高，无法增加经验"; return false; }
            if (amount < AdminPanelRules.MinGrantXp || amount > AdminPanelRules.MaxGrantXp)
            {
                detail = "经验值超出域 [" + AdminPanelRules.MinGrantXp + ".." + AdminPanelRules.MaxGrantXp + "]：" + amount;
                return false;
            }
            int levelBefore = soul.Level;
            // 与 dd_xp 同一条规则层入口：AddExp 内部累加 Exp、CheckLevelUp（LevelCap 钳制）并 soul.Save()。
            // 不在此新增 try/catch（A06-e「零新增 catch」硬约束；极端异常路径由 OnRpc 既有外层防御日志兜底）。
            soul.AddExp(amount);
            detail = "已加经验 " + amount + "：Lv." + levelBefore + " -> Lv." + soul.Level
                + "（当前经验 " + soul.Exp.ToString("0.#", CultureInfo.InvariantCulture)
                + "，等级上限 Lv." + soul.LevelCap + "）";
            return true;
        }

        // ============================================================================================
        // 另存为模板（H5 模板发现三来源③：自定义技能一键提升；04d TrySaveAsTemplate 单一真源）
        // ============================================================================================

        public static bool SaveAsTemplate(SkillDefV3 def, out string templateId, out string detail)
        {
            templateId = null;
            detail = null;
            if (def == null) { detail = "自定义技能定义不存在"; return false; }
            var existingIds = new HashSet<string>(StringComparer.Ordinal);
            List<SkillTemplate> existing;
            try { existing = SkillForgeTemplateStore.LoadAll(); }
            catch (Exception e)
            {
                // a-7：读取失败时保守阻断（existingIds 缺失会失去防撞依据，可能静默覆盖既有模板）
                DouluoPlugin.Log.LogWarning("[AdminPanel] 模板库读取失败：" + e.Message);
                detail = "模板库读取失败，已阻止另存（防覆盖）：" + e.Message;
                return false;
            }
            for (int i = 0; i < existing.Count; i++)
            {
                if (existing[i] != null && !string.IsNullOrEmpty(existing[i].Id)) existingIds.Add(existing[i].Id);
            }
            if (!SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, null, null, existingIds, out SkillTemplate template, out string error))
            {
                detail = "另存为模板失败：" + (error ?? "未知错误");
                return false;
            }
            if (!SkillForgeTemplateStore.Save(template))
            {
                detail = "模板落盘失败（模板 ID " + template.Id + "），详见日志";
                return false;
            }
            templateId = template.Id;
            detail = "已另存为模板 " + template.Id;
            return true;
        }
    }
}
