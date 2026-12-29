using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 探针波 B 微补（Spec/Standards J-1）：HUD 魂技槽**非真身**输入装配的**单源**。
    //
    // 为什么单抽：`DouluoHud.RefreshSkills` 与 `dd_hud` 探针此前各写一份同样的装配
    // （SkillName / Type / IsLocked / IsCharging / CurrentSpirit / SpiritCost / RemainingCd / BaseCd / CdrPct）。
    // 而探针要证的正是「HUD 渲染文本 = 正确值」，装配却是第二份实现 —— HUD 改口径（G44 槽重绑、CDR 折算）时
    // 探针会照旧装配 ⇒ 探针绿而 HUD 错（Standards J-1 的核心风险）。抽出后两处同调本函数。
    //
    // 边界（防蔓延）：
    //   · 只搬**非真身分支**的装配。真身期怪物技映射（TrueBodyInputRules 那一段）与 slot7 倒计时仍留在
    //     RefreshSkills 原位；dd_hud 探针侧对真身期/真身槽整段标 `state=truebody` 并跳过（既有登记偏离）。
    //   · 零行为变更：方法体是原 `else if (found != null)` 块的**逐字搬移**，赋值顺序与表达式一字未改；
    //     `input.Slot` 由调用方先行写入（与搬移前 `slot` 是同一个值），IsCharging 判据因此逐位等价。
    //
    // 验证天花板（如实登记）：宿主层（Unity + 静态账本）无法离线构造 ⇒ 只能由源码锁钉「两处调用同一单源、
    // 且本方法体表达式逐字」，端内 HUD 渲染仍归视觉回归/W4 判据。
    // ============================================================================================

    internal static class HudSlotInputBuilder
    {
        /// <summary>
        /// 填充一格的**普通（非真身）**输入：已学技能 ⇒ 按 <see cref="SkillSystem.Resolve"/> 结果填
        /// 名称/类型/锁态/引导/魂力/CD/CDR；该槽没有技能（<paramref name="found"/> = null）⇒ 输入保持
        /// 调用方初值（SkillName 空 ⇒ <see cref="HudViewModel.ComputeSlot"/> 落 Empty）。只读：不改灵魂状态。
        /// </summary>
        internal static void FillNormalSlot(
            HudSkillSlotInput input,
            SoulState soul,
            LearnedSkill found,
            bool soulActive,
            float cdrPct,
            float spirit)
        {
            if (input == null || soul == null || found == null) return;
            int slot = input.Slot;
            ResolvedSkill resolved = SkillSystem.Resolve(found);
            input.SkillName = resolved != null ? resolved.Name : found.Name;
            input.Type = found.Type;
            input.IsLocked = !soul.IsAwakened || !soulActive || LockedForUnarmedHand(soul, found);
            input.IsCharging = SkillProjectiles.IsCharging && SkillProjectiles.CurrentSlot == slot;
            input.IsToggleOn = ToggleOnForHud(soul, found);
            input.CurrentSpirit = spirit;
            input.SpiritCost = resolved != null ? resolved.Spirit : 0f;
            input.RemainingCd = soul.GetCooldown(found.Order);
            input.BaseCd = resolved != null ? resolved.Cd : 0f;
            input.CdrPct = cdrPct;
        }

        /// <summary>
        /// 开关技是否「开着」（尘 2026-12-21：HUD 槽中显示「关」的输入位）。
        /// 键口径与 CastSkill 同源：取本槽技能最终 plan（含真身变体选择）的 SkillId，问既有权威门面
        /// <see cref="SkillToggleRuntime.IsActive"/>（内部已委托 <see cref="SkillZoneActivityRuntime.IsActive"/>
        /// = v4 域/钩子活性 ∨ v3 真 toggle 账本）。零新账本、零新判据；只读不写。
        /// </summary>
        private static bool ToggleOnForHud(SoulState soul, LearnedSkill found)
        {
            if (found == null || !string.Equals(found.Type, SkillIdFormat.TypeActive, StringComparison.Ordinal)) return false;
            Player player = Player.m_localPlayer;
            if (player == null) return false;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(found, out plan) || plan == null) return false;
            plan = SkillTrueBodyVariantRegistry.Select(plan, SkillTrueBodyState.IsActive(soul));
            if (plan == null) return false;
            return SkillToggleRuntime.IsActive(player.GetInstanceID(), plan.SkillId);
        }

        /// <summary>
        /// 规格 A2 / §5-1：**未手持武魂武器时 BLOCK 槽变灰**（照抄施法门判据，不另写一套）。
        ///
        /// 判据链（与 `CastSkill` 的 C 片施法门逐项同源，只多一条 toggle 豁免）：
        ///   `HudLockRules.ShouldLockForUnarmed(器武魂位, 背包有件位, 手持位, 能力位, 开关态位)`
        ///     · 器武魂位 = <c>soul.SoulCategory == "weapon"</c>（兽/Boss/辅助不走这条，与门一致）；
        ///     · 背包有件位 = <c>SkillSystem.HasSoulbound</c>（没件不灰：那条由激活门报 skill_need_soul，不是「要手持」）；
        ///     · 手持位 = <c>SkillSystem.IsHoldingSoulboundHand</c> —— 内部就是 C 片那一对
        ///       `FindSoulboundHandItem` + `IsHoldingSoulboundHandItem`（**含隐藏槽**）。严禁换 `GetCurrentWeapon`：
        ///       上工作台/床/游泳/吃东西时原版把手持搬进 `m_hidden*Item`，`GetCurrentWeapon` 读不到 ⇒ 瞬灰（验收第 10 条）；
        ///     · 能力位 = `SkillCastCapabilityRules.BlocksWhenUnarmed(plan)`（伤害/赋能位 + 位移豁免白名单，单源）；
        ///     · 开关态位 = 该技此刻是否 ON（ON ⇒ 不变灰，否则玩家以为关不掉而不敢按第二下）。
        ///
        /// 计划取 `SkillPrimitiveRunner.TryGetPlan`（**字典查询**，与门同一张表）；拿不到 plan ⇒ 不灰（交给原逻辑）。
        /// **禁止**改用 `SkillDefinitionLookup.Find`：那是全库深拷贝（121 条/次），HUD 0.15s × 9 槽 ≈ 每秒 60 次（规格 P7）。
        ///
        /// 性能：只有「器武魂 + 有件 + 未手持」这一种状态才会走到两次字典查询（换变体 / 查开关态）；
        /// 手持中、没件、非器武魂三条都是先短路返回，绝大多数帧零额外成本。
        ///
        /// 只读：不改灵魂状态、不写账本（探针波 B 的装配锁要求）。
        /// </summary>
        private static bool LockedForUnarmedHand(SoulState soul, LearnedSkill found)
        {
            // HUD 只跑本机 ⇒ 玩家固定取 m_localPlayer（本方法签名不变，`ProbeWaveBTests` 逐字锁 6 参调用串）。
            Player player = Player.m_localPlayer;
            if (player == null) return false;

            bool isWeaponSoul = soul.SoulCategory == "weapon";
            // 先算手持（最便宜且最常见的放行条件）：手持/非器武魂 ⇒ 后面一次字典查询都不做
            bool holding = isWeaponSoul && SkillSystem.IsHoldingSoulboundHand(player);
            // 方案2（尘 2026-12-17 拍板）：盾牌武魂 W18 的魂绑盾**实际装备在副手**即视同手持
            // （与施放门 CastSkill 读同一判据单源 SkillCastCapabilityRules.IsSoulboundHoldSatisfied；
            //  只在背包里没装备 ⇒ 不算，槽仍置灰）。非器武魂不做这两次查询。
            bool isShieldSoul = isWeaponSoul
                && ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory) == WuhunArchetype.DefenseShield;
            bool equippedSoulboundShield = isShieldSoul && SkillSystem.IsEquippedSoulboundShield(player);
            bool hasSoulbound = isWeaponSoul && !holding && SkillSystem.HasSoulbound(player);

            SkillPrimitivePlan plan = null;
            bool toggleActive = false;
            if (hasSoulbound && SkillPrimitiveRunner.TryGetPlan(found, out SkillPrimitivePlan mainPlan) && mainPlan != null)
            {
                // 与 `CastSkill` 同序：G41 真身变体先把计划换掉 —— 开关态账本的键与能力位都按**换过的最终 plan** 算
                // （`SkillToggleRuntime.Enter` 写的就是 `v2Plan.SkillId`），此处不换就会在真身期漏判 toggle 豁免。
                plan = SkillTrueBodyVariantRegistry.Select(mainPlan, SkillTrueBodyState.IsActive(soul));
                if (plan != null)
                {
                    toggleActive = SkillToggleRuntime.IsActive(player.GetInstanceID(), plan.SkillId);
                }
            }

            return HudLockRules.ShouldLockForUnarmed(
                isWeaponSoul,
                hasSoulbound,
                holding,
                plan != null && SkillCastCapabilityRules.BlocksWhenUnarmed(plan),
                toggleActive,
                isShieldSoul,
                equippedSoulboundShield,
                soul.SoulId);
        }
    }
}
