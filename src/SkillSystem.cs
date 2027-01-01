using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace DouluoDalu
{
    // 弓/弩武魂：不需要真实箭矢；魂力在弹道真正触发时扣一次
    // 关键：原版 Attack.FireProjectileBurst 在 m_attackProjectile 为 null 且无弹药时会
    // Object.Instantiate(null) 抛 ArgumentException（历史报错来源）。这里在真正开火前把
    // 投射物 prefab 补到「本次攻击的克隆实例」上，之后完全交给原版生成投射物
    // （速度曲线/精度/暴击/命中判定都和原版一致），不再手动 Instantiate。
    [HarmonyLib.HarmonyPatch(typeof(Attack), "ProjectileAttackTriggered")]
    public static class PatchBowSpirit
    {
        private static int s_enterCount;
        // 同一次射击可能触发两次 ProjectileAttackTriggered（动画事件 + 连发），
        // 用极短时间窗去重，避免一次拉弓扣两份魂力
        private static float s_lastChargeTime = -999f;

        static bool Prefix(Attack __instance)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return true;
                var soul = SoulState.Ensure(p);
                var weapon = p.GetCurrentWeapon();
                // 只在前几次打印入口信息，便于排查「按键没反应」是没进补丁还是被提前返回
                if (s_enterCount < 10)
                {
                    s_enterCount++;
                    DouluoPlugin.Log.LogInfo("[SpiritShot] enter weapon="
                        + (weapon != null && weapon.m_shared != null ? weapon.m_shared.m_name + "/" + weapon.m_shared.m_itemType.ToString() : "null")
                        + " soul=" + (soul != null && soul.IsAwakened ? soul.SoulId : "none")
                        + " ammo=" + (weapon != null && weapon.m_shared != null ? ("'" + (weapon.m_shared.m_ammoType ?? "") + "'") : "-")
                        + " proj=" + (__instance.m_attackProjectile != null ? __instance.m_attackProjectile.name : "null"));
                }
                if (soul == null || !soul.IsAwakened || soul.SoulCategory != "weapon") return true;
                if (soul.SoulId != "W07" && soul.SoulId != "W08") return true;
                if (weapon == null || weapon.m_shared == null) return true;
                if (weapon.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Bow) return true;

                // 留包波 E 片：只有魂绑弓/弩才走武魂弹药与射速门；原生弓弩完全按原版
                if (weapon.m_customData == null || !weapon.m_customData.ContainsKey("dd_soulbound")) return true;

                // PatchSoulAttackGate 在开弓时决定弹药类型：有真实箭/弩箭 = 保留原版弹药键
                // → 这里不扣魂力，也不改投射物
                if (!string.IsNullOrEmpty(weapon.m_shared.m_ammoType)) return true;

                if (__instance.m_attackProjectile == null
                    || __instance.m_attackProjectile.GetComponent<Projectile>() == null)
                {
                    var prefab = SkillSystem.SpiritProjectilePrefab(soul.SoulId);
                    if (prefab != null) __instance.m_attackProjectile = prefab;
                }
                if (__instance.m_attackProjectile == null)
                {
                    DouluoPlugin.ShowMsg("魂力弹道缺失：未找到投射物 prefab");
                    DouluoPlugin.Log.LogWarning("[SpiritShot] no projectile prefab for " + soul.SoulId);
                    return false;
                }

                // S18（B07）：弓读旧键「每次射击魂耗」；弩读从弓拆出的新键「弩每次射击魂耗」（键名/默认单源在 Core）
                float baseCost = soul.SoulId == "W08"
                    ? (DouluoPlugin.CfgCrossbowSpiritCost != null ? DouluoPlugin.CfgCrossbowSpiritCost.Value : WeaponSpiritCostRules.DefaultCrossbowCost)
                    : (DouluoPlugin.CfgBowSpiritCost != null ? DouluoPlugin.CfgBowSpiritCost.Value : WeaponSpiritCostRules.DefaultBowCost);
                float cost = SkillSystem.SpendSpirit(soul, baseCost);
                WeaponSpiritCostRules.BurstVerdict verdict = WeaponSpiritCostRules.DecideBurst(soul.Spirit, cost);
                if (verdict == WeaponSpiritCostRules.BurstVerdict.BlockInsufficient)
                {
                    DouluoPlugin.ShowMsg("魂力不足，无法射击（需要 " + cost.ToString("0") + "）");
                    return false;
                }
                if (verdict == WeaponSpiritCostRules.BurstVerdict.AllowCharge && Time.time - s_lastChargeTime > 0.12f)
                {
                    s_lastChargeTime = Time.time;
                    soul.Spirit -= cost;
                    soul.Save();
                }
                DouluoPlugin.Log.LogInfo("[SpiritShot] " + soul.SoulId + " cost=" + cost.ToString("0")
                    + " proj=" + __instance.m_attackProjectile.name
                    + " spirit=" + soul.Spirit.ToString("0") + "/" + soul.SpiritMax.ToString("0"));
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SpiritShot] prefix failed: " + e);
                return true;
            }
        }
    }

    // S18（2026-12-17 尘拍板 B07）：W10 法杖普攻魂耗。
    // 挂点 = 原版 Attack.FireProjectileBurst（private 实例方法；反编译 Attack.cs:847）：玩家所有法杖
    // 「实际出弹/生成法术对象」的唯一出口 —— 7 档全部经过它（Attack.OnAttackTrigger :607 → case AttackType.Projectile :626
    // → ProjectileAttackTriggered :775 → 单发当帧 FireProjectileBurst :786；连发在 UpdateProjectile :798-810
    // 每 0.2s 调一次）。霜球杖（staff_FrostOrbs_aoe，Aoe 组件）/唤灵杖（staff_SpiritCaller_spawn，召唤组件）
    // 虽无 Projectile 组件，但仍走 FireProjectileBurst 的 Instantiate 循环（:931 循环 / :955 Instantiate / :996 可选 IProjectile）。
    // 为什么不照抄 PatchBowSpirit 挂 ProjectileAttackTriggered（D17 两个大坑）：
    //   ① 冰锥杖 m_projectileBursts=999：ProjectileAttackTriggered 每次按住只进 1 次 ⇒ 挂错点只扣 1 份；
    //   ② PatchBowSpirit 的「补投射物」分支会用 SpiritProjectilePrefab("W10") 回落 ArrowWood，把霜球杖/
    //      唤灵杖的法术对象换成箭 ⇒ 破坏原版行为。⇒ 本补丁绝不碰 m_attackProjectile，也不碰 itemType
    //      （W10 霜球杖/唤灵杖原版 itemType=22，其余 5 档=14；判据按 SoulId=="W10" + 魂绑）。
    // 一次 burst = 一次出弹事件 = 扣 1 份：雷电 12 弹齐射 1 份、集束 12 碎片 1 份、真身弹数 +1 仍 1 份；
    // 冰锥按住连射天然每 0.2s 一次事件 ⇒ 每枚 1 份。魂力不足语义与弓弩一致（拦本次出弹 + 提示）。
    // 零 catch（Gate b 棘轮；反射字段全部缓存 + 判空早退）。
    [HarmonyLib.HarmonyPatch(typeof(Attack), "FireProjectileBurst")]
    public static class PatchStaffSpirit
    {
        private static readonly System.Reflection.FieldInfo s_characterField =
            HarmonyLib.AccessTools.Field(typeof(Attack), "m_character");
        private static readonly System.Reflection.FieldInfo s_weaponField =
            HarmonyLib.AccessTools.Field(typeof(Attack), "m_weapon");
        private static int s_logCount;
        private static float s_lastNoSpiritMsgTime = -99f;

        static bool Prefix(Attack __instance)
        {
            var p = Player.m_localPlayer;
            if (p == null || __instance == null) return true;
            if (s_characterField == null || s_weaponField == null) return true;
            // 原版 Attack 实例也用于敌人/队友：只处理本地玩家的出弹（判据在魂力读取之前，零额外开销）
            if (!ReferenceEquals(s_characterField.GetValue(__instance), p)) return true;
            var weapon = s_weaponField.GetValue(__instance) as ItemDrop.ItemData;
            if (weapon == null || weapon.m_shared == null) return true;
            var soul = SoulState.Ensure(p);
            if (soul == null) return true;
            bool soulbound = weapon.m_customData != null && weapon.m_customData.ContainsKey("dd_soulbound");
            if (!WeaponSpiritCostRules.ShouldChargeStaffBurst(soul.SoulId, soul.IsAwakened, soul.SoulCategory, soulbound)) return true;

            int tier = SoulModels.EffectiveTier(soul);
            float baseCost = SkillSystem.StaffSpiritBaseCost(tier);
            float cost = SkillSystem.SpendSpirit(soul, baseCost);
            WeaponSpiritCostRules.BurstVerdict verdict = WeaponSpiritCostRules.DecideBurst(soul.Spirit, cost);
            if (verdict == WeaponSpiritCostRules.BurstVerdict.BlockInsufficient)
            {
                // 提示节流 1.2s（沿用 W22 禁平砍提示先例）：冰锥杖按住连射会反复尝试出弹，不节流会刷屏
                if (Time.unscaledTime - s_lastNoSpiritMsgTime >= 1.2f)
                {
                    s_lastNoSpiritMsgTime = Time.unscaledTime;
                    DouluoPlugin.ShowMsg("魂力不足，无法施法（需要 " + cost.ToString("0") + "）");
                    if (s_logCount < 20) { s_logCount++; DouluoPlugin.Log.LogInfo("[StaffSpirit] no spirit tier=" + tier + " cost=" + cost.ToString("0") + " spirit=" + soul.Spirit.ToString("0") + "/" + soul.SpiritMax.ToString("0")); }
                }
                // 与弓弩「拦下本次出弹」同口径；Stop 与 vanilla 缺资源口径一致（Attack.cs:854-868 缺体力/缺 eitr 即 Stop+return），
                // 同时终止冰锥杖的连射出弹计时，不再每 0.2s 重复尝试
                __instance.Stop();
                return false;
            }
            if (verdict == WeaponSpiritCostRules.BurstVerdict.AllowCharge)
            {
                soul.Spirit -= cost;
                soul.Save();
                if (s_logCount < 20)
                {
                    s_logCount++;
                    DouluoPlugin.Log.LogInfo("[StaffSpirit] W10 tier=" + tier + " cost=" + cost.ToString("0")
                        + " spirit=" + soul.Spirit.ToString("0") + "/" + soul.SpiritMax.ToString("0"));
                }
            }
            return true;
        }
    }

    // 弓：原版「开始拉弓」时 Attack.StartDraw 就先调 HaveAmmo 检查弹药，
    // 没有箭直接提示弹药不足、连拉弓动作都不会进入（这是「按左键没反应」的真正原因）。
    // 所以必须在拉弓前把武魂弓的 ammoType 定成「有箭用箭 / 没箭走魂力」。
    [HarmonyLib.HarmonyPatch(typeof(Attack), "StartDraw")]
    public static class PatchBowDrawAmmo
    {
        static bool Prefix(Humanoid character, ItemDrop.ItemData weapon)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || character != p) return true;
                // M5-03 S3：真身期禁拉弓——兽形徒手不拉弓（补 S2 遗留②，禁武器操作完整；近战早退见 PatchSoulAttackGate）。
                if (TrueBodyInput.IsActive) return false;
                if (weapon == null || weapon.m_shared == null) return true;
                if (weapon.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Bow) return true;
                if (weapon.m_customData == null || !weapon.m_customData.ContainsKey("dd_soulbound")) return true;
                var soul = SoulState.Ensure(p);
                if (soul == null || !soul.IsAwakened || soul.SoulCategory != "weapon") return true;
                if (soul.SoulId != "W07" && soul.SoulId != "W08") return true;

                string before = weapon.m_shared.m_ammoType;
                if (soul.SoulId == "W08") weapon.m_shared.m_ammoType = "";
                else weapon.m_shared.m_ammoType = SkillSystem.HasAmmoType(p, "$ammo_arrows") ? "$ammo_arrows" : "";
                if (before != weapon.m_shared.m_ammoType)
                    DouluoPlugin.Log.LogInfo("[SoulAtk] StartDraw " + soul.SoulId + " 弹药类型 " + (string.IsNullOrEmpty(before) ? "(空)" : before)
                        + " -> " + (string.IsNullOrEmpty(weapon.m_shared.m_ammoType) ? "(空，走魂力)" : weapon.m_shared.m_ammoType));
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[SoulAtk] StartDraw failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "StartAttack")]
    public static class PatchSoulAttackGate
    {
        public static float s_crossbowNext;
        public static bool s_crossbowNeedRelease;
        private static float s_lastW22MsgTime = -99f;

        private static readonly System.Reflection.FieldInfo s_rightItemField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_rightItem");
        private static readonly System.Reflection.FieldInfo s_leftItemField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_leftItem");

        internal static ItemDrop.ItemData GetRightItem(Humanoid h)
        {
            return h != null && s_rightItemField != null ? s_rightItemField.GetValue(h) as ItemDrop.ItemData : null;
        }

        internal static ItemDrop.ItemData GetLeftItem(Humanoid h)
        {
            return h != null && s_leftItemField != null ? s_leftItemField.GetValue(h) as ItemDrop.ItemData : null;
        }

        // N1 修单：反射直写手持槽（ForceEquipSoulItem 兜底复用，与 GetRightItem/GetLeftItem 同族口径）。
        // 返回 false = 字段未解析/宿主为空（静默不执行），供兜底方 LogWarning 并放弃本次兜底。
        internal static bool SetRightItem(Humanoid h, ItemDrop.ItemData item)
        {
            if (h == null || s_rightItemField == null) return false;
            s_rightItemField.SetValue(h, item);
            return true;
        }

        internal static bool SetLeftItem(Humanoid h, ItemDrop.ItemData item)
        {
            if (h == null || s_leftItemField == null) return false;
            s_leftItemField.SetValue(h, item);
            return true;
        }

        internal static bool IsHoldingW22Soulbound(Humanoid h)
        {
            if (h == null) return false;
            var w = h.GetCurrentWeapon();
            if (w != null && w.m_customData != null && w.m_customData.ContainsKey("dd_soulbound")) return true;
            var right = GetRightItem(h);
            if (right != null && right.m_customData != null && right.m_customData.ContainsKey("dd_soulbound")) return true;
            var left = GetLeftItem(h);
            if (left != null && left.m_customData != null && left.m_customData.ContainsKey("dd_soulbound")
                && (right == null || !right.IsWeapon()))
            {
                return true;
            }
            return false;
        }

        internal static bool IsW22SoulboundBlocker(Humanoid h)
        {
            if (h == null) return false;
            var left = GetLeftItem(h);
            if (left != null)
            {
                return left.m_customData != null && left.m_customData.ContainsKey("dd_soulbound");
            }
            var w = h.GetCurrentWeapon();
            if (w != null && w.m_customData != null && w.m_customData.ContainsKey("dd_soulbound")) return true;
            var right = GetRightItem(h);
            return right != null && right.m_customData != null && right.m_customData.ContainsKey("dd_soulbound");
        }

        // T5-pre：单个技能计划是不是「等一次真实命中」的形态（empower / swing_launch）。
        // 只读静态数据（已编译计划的 delivery），**不碰任何窗口账本/时钟** ⇒ 无时序依赖、可单测。
        // 空 id / 计划未装载一律 false（= 照旧拦，不会把「技能数据缺失」放大成「可以掏刀」）。
        internal static bool PlanWaitsForRealHit(string skillId)
        {
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skillId, out plan) || plan == null) return false;
            return plan.Delivery != null && TrueBodyAttackGateRules.DeliveryWaitsForRealHit(plan.Delivery.Kind);
        }

        // T5-pre：该键（左/右键）绑定的怪物技是否是「等真实命中」型（缺口位/机制位返回 false）。
        internal static bool BindingWaitsForRealHit(string soulId, bool secondaryAttack)
        {
            TrueBodyInputBinding? binding = secondaryAttack
                ? TrueBodyInputRules.RightSkill(soulId)
                : TrueBodyInputRules.LeftSkill(soulId);
            return binding != null && PlanWaitsForRealHit(binding.Value.SkillId);
        }

        // T5-pre：**这个魂**的怪物技绑定里是否至少有一条「等真实命中」型（左/右 + 槽 1-6 全扫）。
        // 为什么判据域是「魂」而不是「本键」：窗口由任一按键武装，消费却只发生在「之后的真实命中」上——
        // B26 灰烬之鹫的唯一 empower 绑在**槽 2**（B26_A01a），左/右键都是 instant；按本键判则槽 2 开的窗口
        // 永远等不到命中（本单缺口只修一半）。按魂判「这个魂需不需要真实命中通道」才是真正的原因域。
        internal static bool SoulNeedsRealHit(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            if (BindingWaitsForRealHit(soulId, false)) return true;
            if (BindingWaitsForRealHit(soulId, true)) return true;
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                TrueBodyInputBinding? binding = TrueBodyInputRules.SlotBinding(soulId, slot);
                if (binding == null || binding.Value.IsMechanic) continue;
                if (PlanWaitsForRealHit(binding.Value.SkillId)) return true;
            }
            return false;
        }

        // T5-pre：手持件是不是**原版徒手件**——引用比较（与 CombatPatches.IsWieldingNonUnarmedWeapon 同口径）。
        // 不用 itemType/名字判据：爪击（附体/限时爪）只替换 `m_itemData.m_shared`、实例不变 ⇒ 爪态仍判徒手；
        // 持任何真武器/工具/火把 ⇒ GetCurrentWeapon 返回别的实例 ⇒ 判持械（真身期照旧禁武器操作）。
        internal static bool IsHoldingVanillaUnarmed(Player p)
        {
            if (p == null || p.m_unarmedWeapon == null) return false;
            return ReferenceEquals(p.GetCurrentWeapon(), p.m_unarmedWeapon.m_itemData);
        }

        static bool Prefix(Humanoid __instance, Character target, bool secondaryAttack)
        {
            try
            {
                var p = __instance as Player;
                if (p == null || p != Player.m_localPlayer) return true;
                var soul = SoulState.Ensure(p);
                // M5-03 S2：真身期（兽/Boss）禁武器操作——左/右键近战与徒手全部早退，交棒给 TrueBodyInput（主循环轮询）。
                // T5-pre 修订（P0 死链）：**empower / swing_launch 型怪物技的徒手例外**。这两种 delivery 的施放语义是
                // 「上窗口、不打伤害」（SkillPrimitiveRunner 的 case Empower 明写不调 ExecutePayloads；原 case SwingLaunch
                // 已随 R3b-2b 删），载荷只在「真实命中」时由 CombatPatches.PatchCombatEmpowerHit（Character.Damage）消费；
                // 而真身克隆体的动画已剥掉 CharacterAnimEvent、
                // 不产生任何伤害事件 ⇒ 把 StartAttack 连徒手一起拦死 = 30 条兽/Boss 绑定（13 只左键 + 11 只右键
                // + 6 只槽技）永远打不出伤害。持真武器/工具照旧拦（禁武器操作语义不变），判据单源在 Core。
                bool trueBodyActive = soul != null && TrueBodyInput.IsActive;
                // K9（口径卡 §四 / 规格 §2.7）：尘拍「禁掉玩家本体攻击」——真身期 Humanoid.StartAttack 全拦（
                // 第二参恒 false ⇒ 三态门恒 Block，含徒手例外一起退场）。Core 三态真值表不动（L-28a 绿）；
                // SoulNeedsRealHit 方法体保留（N-09 锁它），只是 Prefix 不再传值；Boss 今天已恒 Block（L-36），零影响。
                TrueBodyAttackGate trueBodyGate = TrueBodyAttackGateRules.Decide(
                    trueBodyActive,
                    false,
                    IsHoldingVanillaUnarmed(p));
                if (trueBodyGate == TrueBodyAttackGate.AllowUnarmedHit) return true;
                if (trueBodyGate == TrueBodyAttackGate.Block) return false;
                if (soul == null || !soul.IsAwakened || soul.SoulCategory != "weapon") return true;

                // W22 灵肴鼎：禁止本身挥击平砍；但留在背包而手持普通武器时完全放行战斗
                if (soul.SoulId == "W22")
                {
                    if (IsHoldingW22Soulbound(p))
                    {
                        if (Time.unscaledTime - s_lastW22MsgTime >= 1.2f)
                        {
                            s_lastW22MsgTime = Time.unscaledTime;
                            DouluoPlugin.ShowMsg(L.T("w22_no_attack"));
                        }
                        return false;
                    }
                    return true;
                }

                var w = p.GetCurrentWeapon();
                if (w == null || w.m_shared == null) return true;

                // 留包波 E 片：只有魂绑弓/弩才走武魂弹药与射速门；原生弓弩完全按原版
                if (w.m_customData == null || !w.m_customData.ContainsKey("dd_soulbound")) return true;

                if (soul.SoulId == "W07" && w.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow)
                {
                    // 有真实箭矢 = 用箭（原版弹药类型）；没有 = 弹药类型清空，直接耗魂力发射
                    string before = w.m_shared.m_ammoType;
                    w.m_shared.m_ammoType = SkillSystem.HasAmmoType(p, "$ammo_arrows") ? "$ammo_arrows" : "";
                    if (before != w.m_shared.m_ammoType)
                        DouluoPlugin.Log.LogInfo("[SoulAtk] W07 弹药类型 " + (string.IsNullOrEmpty(before) ? "(空)" : before)
                            + " -> " + (string.IsNullOrEmpty(w.m_shared.m_ammoType) ? "(空，走魂力)" : w.m_shared.m_ammoType));
                }

                if (soul.SoulId == "W08" && w.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow)
                {
                    // 弩：单击即射，不能按住连发（弓靠射速成长保持优势）
                    bool singleClick = DouluoPlugin.CfgCrossbowSingleClick == null || DouluoPlugin.CfgCrossbowSingleClick.Value;
                    if (singleClick)
                    {
                        bool held = Input.GetMouseButton(0) || Input.GetMouseButton(1);
                        if (!held) s_crossbowNeedRelease = false;
                        if (s_crossbowNeedRelease) return false;
                    }
                    if (Time.time < s_crossbowNext) return false;
                    // 批 3 · S3 · P1-3：attack_interval_pct 豁免弩间隔（100 = 连发不写 next；<100 按比例缩短）。
                    // 禁接 attack_speed_pct（BowHaste 拉弓路径，对弩门零作用）；s_crossbowNext 赋值点全文件唯一（本处）。
                    float interval = CombatPipeline.ComputeAttackInterval(
                        SkillSystem.CrossbowInterval(soul),
                        DdBuffs.Get(soul, StatusStat.AttackIntervalPct));
                    if (interval > 0f) s_crossbowNext = Time.time + interval;
                    // 每发开火（含脱靶——门在释放口）核销一次：次数型条目用完自动回源
                    if (soul.Ledger != null)
                    {
                        SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.AttackIntervalPct, SkillChargeTrigger.ShotFired, Time.time);
                    }
                    if (singleClick) s_crossbowNeedRelease = true;
                }
                return true;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulAtk] StartAttack gate prefix failed: " + e.Message); return true; }
        }
    }

    // W22 灵肴鼎：手持酒杯时禁止格挡（留在背包并手持普通武器/盾牌时正常格挡）
    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "IsBlocking")]
    public static class PatchSoulBlockGate
    {
        static void Postfix(Humanoid __instance, ref bool __result)
        {
            try
            {
                if (!__result) return;
                var p = __instance as Player;
                if (p == null || p != Player.m_localPlayer) return;
                var soul = SoulState.Local ?? SoulState.Ensure(p);
                if (soul == null || !soul.IsAwakened || soul.SoulId != "W22") return;
                if (PatchSoulAttackGate.IsW22SoulboundBlocker(p))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulBlock] IsBlocking failed: " + e.Message);
            }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "BlockAttack")]
    public static class PatchSoulBlockAttackGate
    {
        static bool Prefix(Humanoid __instance, ref bool __result)
        {
            try
            {
                var p = __instance as Player;
                if (p == null || p != Player.m_localPlayer) return true;
                var soul = SoulState.Local ?? SoulState.Ensure(p);
                if (soul == null || !soul.IsAwakened || soul.SoulId != "W22") return true;
                if (PatchSoulAttackGate.IsW22SoulboundBlocker(p))
                {
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulBlock] BlockAttack failed: " + e.Message);
            }
            return true;
        }
    }

    // 武魂装备不可丢弃
    [HarmonyLib.HarmonyPatch(typeof(ItemDrop), "DropItem")]
    public static class PatchSoulDrop
    {
        static bool Prefix(ItemDrop.ItemData item, int amount, Vector3 position, Quaternion rotation, ref ItemDrop __result)
        {
            try
            {
                if (item != null && item.m_customData != null && item.m_customData.ContainsKey("dd_soulbound"))
                {
                    DouluoPlugin.ShowMsg(L.T("soulbound_no_drop"));
                    __result = null;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    // ================================================================================================
    // N-1（对抗找茬 id 8787，尘 2026-12-01 拍板）：魂绑装备「丢地」永久消失链的根修。
    // 原版 `Humanoid.DropItem`（反编译 Humanoid.cs:814-862）顺序是：`UnequipItem` → `inventory.RemoveItem(item)`
    // （物品此刻已从背包删除）→ `ItemDrop.DropItem(...)` → `itemDrop.OnPlayerDrop()`。
    // 而 `ItemDrop.DropItem` 被既有 PatchSoulDrop 拦成 `__result=null` ⇒ itemDrop 为 null ⇒ `OnPlayerDrop()`
    // 抛 NRE，且物品早已出包 ⇒ **永久消失**（form:weapon: 加值还在，因为 Humanoid 槽位已被清）。
    // 修法：在 `Humanoid.DropItem` 这一步就把**整个丢地动作**拒掉（不卸下、不出包、不生成掉落物、无 NRE）；
    //   PatchSoulDrop 保留作为第二层（其他来源直接调 ItemDrop.DropItem 的路径仍被拦）。
    // 与 MAJ-2 不冲突：MAJ-2 是「纪律闸门不得拦卸下步」，本条是「丢地动作根本不发生」，两者作用在不同宿主。
    // 源码锁：SourceLock_DropActionGateBlocksSoulboundWholeAction。
    // ================================================================================================
    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "DropItem")]
    public static class PatchSoulDropActionGate
    {
        static bool Prefix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
        {
            try
            {
                // 只对本机玩家生效（远程玩家的丢地由它自己的客户端处理，本地不抢刀）
                if (__instance == null || __instance != Player.m_localPlayer) return true;
                if (!SkillSystem.IsSoulboundItem(item)) return true;   // 魂绑判定单源（禁再拷一份 ContainsKey）
                __result = false;   // 原方法返回 bool：false = 没丢出去（调用方只当失败处理）
                EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastDropDeniedMsg, L.T("soulbound_no_drop"));
                DouluoPlugin.Log.LogInfo("[EquipDiscipline] 拒绝丢地：魂绑装备 item="
                    + (item.m_shared != null ? item.m_shared.m_name : "?"));
                return false;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[EquipDiscipline] drop action gate failed: " + e.Message); }
            return true;
        }
    }

    // 武魂装备无法放进容器 / 交易给其他玩家
    [HarmonyLib.HarmonyPatch(typeof(Inventory), "AddItem", new Type[] { typeof(ItemDrop.ItemData) })]
    public static class PatchSoulInvAddA
    {
        static bool Prefix(Inventory __instance, ItemDrop.ItemData item)
        {
            return SkillSystem.AllowSoulboundTransfer(__instance, item);
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Inventory), "AddItem", new Type[] { typeof(ItemDrop.ItemData), typeof(Vector2i) })]
    public static class PatchSoulInvAddB
    {
        static bool Prefix(Inventory __instance, ItemDrop.ItemData item)
        {
            return SkillSystem.AllowSoulboundTransfer(__instance, item);
        }
    }

    // 武魂装备不能放到物品架
    [HarmonyLib.HarmonyPatch(typeof(ItemStand), "UseItem")]
    public static class PatchSoulStandGuard
    {
        static bool Prefix(ItemStand __instance, Humanoid user, ItemDrop.ItemData item)
        {
            try
            {
                if (user != null && user == Player.m_localPlayer && item != null && item.m_customData != null && item.m_customData.ContainsKey("dd_soulbound"))
                {
                    DouluoPlugin.ShowMsg(L.T("soulbound_no_stand"));
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    // ================================================================================================
    // M8 武魂装备纪律波（m8-equipdiscipline，尘 2026-12-01 拍板）—— 甲三件「手动卸/换装顶替」拦截。
    // 照同宿主既有拦截风格（丢地 PatchSoulDrop / 进容器 PatchSoulInvAddA·B / 物品架 PatchSoulStandGuard）：
    //   prefix 返回 false = 拒绝本次操作，判据全部下放到纯 Core 的 EquipDisciplineRules（离线可测）。
    // 发起方分类走调用栈帧：原版背包/拖拽/右键/快捷栏/装备列点击 = 手动（拦），
    //   其余（读档复位、死亡墓碑、退世界、换魂、U 收起、武魂自身重装、dd 命令）= 系统/撤销（放行）。
    //   栈里没有任何已登记宿主帧（第三方 Mod 直调）→ Unknown → 保守放行，绝不误伤。
    // 仅甲三件（W11/W12/W13 魂绑头/胸/腿）；盾 W18 与武器、其他物品一律放行（尘明确裁决）。
    // ================================================================================================
    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "UnequipItem")]
    public static class PatchSoulArmorUnequipGate
    {
        // Priority.First：本拦截必须在同宿的槽位重排补丁（EquipInventoryPatches 系列）之前拿到话语权，
        // 否则被拦下的卸下已先把哨兵位/背包格改了一截（仓库既有教训：顺序类缺陷用源码/优先级钉先后）。
        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
        static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)
        {
            try
            {
                if (item == null || item.m_shared == null || __instance == null) return true;
                // 只拦「真的穿着」的那件：原 UnequipItem 对未装备件本就是空操，
                // 而背包内平移（拖拽换位）会先调一次 UnequipItem——不卡这一条会把「背包内自由整理」误拦。
                if (!item.m_equipped) return true;
                // 非本机热路径前置：怪物/NPC 的 AI 换装也走 EquipItem/UnequipItem，先零成本挡掉。
                if (__instance != Player.m_localPlayer) return true;

                // m-7（§8.5⑪）：本地玩家 + 甲系武魂开启判定收口在 SkillSystem.TryGetLocalArmorSoul（两闸门共用单点）。
                // m-6（§8.5⑩）：助手只取**真值**、不做拦截决定——armorSoulActive / 魂绑 / 槽位类型
                // 三个前置一律原样喂给 EquipDisciplineRules.DenyManualUnequip，拦不拦只由 Core 一处裁决
                // （宿主禁再复制 Core 前置 if 链，防「宿主早退 + Core 判据」双门禁将来静默偏移）。
                bool armorSoulActive = SkillSystem.TryGetLocalArmorSoul(__instance, out _);
                bool isSoulbound = SkillSystem.IsSoulboundItem(item);
                int type = (int)item.m_shared.m_itemType;

                var origin = EquipDisciplineRuntime.ClassifyOrigin(typeof(PatchSoulArmorUnequipGate));
                if (!EquipDisciplineRules.DenyManualUnequip(armorSoulActive, origin, isSoulbound, type)) return true;

                EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastArmorLockMsg, L.T("soul_armor_locked"));
                DouluoPlugin.Log.LogInfo("[EquipDiscipline] 拒绝手动卸下魂绑护甲 slot=" + type
                    + " item=" + (item.m_shared != null ? item.m_shared.m_name : "?")
                    + " origin=" + origin);
                return false;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[EquipDiscipline] unequip gate failed: " + e.Message); }
            return true;
        }
    }

    // 换装顶替拦截：魂绑护甲正占着的槽位（头/胸/腿）不接受另一件护甲；盾/武器/非护甲目标放行。
    // 兼「兽/Boss 真身期禁持械」闸门（truebody-unequip，尘 2026-12-07）：真身内任何手槽件禁装，
    // 判定**先于**甲系顶替判定（两档互斥：真身锁只认兽/Boss，甲系只认 W11~W13；次序写死防将来改判据时打架）。
    [HarmonyLib.HarmonyPatch(typeof(Humanoid), "EquipItem")]
    public static class PatchSoulArmorSwapGate
    {
        // 同上：顶替拦截跑在 PatchEquipInventoryEquip（只置交换旗）与槽位重排前；
        // 附体期不再禁持械（原兽附体装备补丁已随器武魂留包波 F1 删除）—— 但**真身期**禁持械由本闸门前置段执行。
        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
        static bool Prefix(Humanoid __instance, ItemDrop.ItemData item)
        {
            try
            {
                if (item == null || item.m_shared == null || __instance == null) return true;
                // 非本机热路径前置：同上（怪物/NPC 的 AI 换装也走 EquipItem）。
                if (__instance != Player.m_localPlayer) return true;
                var p = Player.m_localPlayer;
                if (p == null) return true;   // 上一行已保证 == __instance 且判空，仅作反射取值前的防守

                int type = (int)item.m_shared.m_itemType;
                var origin = EquipDisciplineRuntime.ClassifyOrigin(typeof(PatchSoulArmorSwapGate));

                // ④真身期禁持械（**必须先于甲系判定**）：兽/Boss 真身 = 本体形态，手上一件不留。
                // 器/辅助真身恒不触发（真身期必须持械：武魂覆刃 + 光膜）；origin 口径同裁决②（系统/撤销/未知放行）。
                bool trueBodyHandLock = SkillSystem.TryGetLocalTrueBodyHandLock(__instance);
                if (EquipDisciplineRules.DenyEquipDuringTrueBody(trueBodyHandLock, origin, type))
                {
                    EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastTrueBodyLockMsg, L.T("truebody_no_equip"));
                    DouluoPlugin.Log.LogInfo("[EquipDiscipline] 真身期拒绝装备手持件 slot=" + type
                        + " item=" + (item.m_shared != null ? item.m_shared.m_name : "?")
                        + " origin=" + origin);
                    return false;
                }

                // m-7（§8.5⑪）：与卸甲闸门共用同一前置单点。m-6（§8.5⑩）：三个前置全传**真值**，
                // 宿主不再提前 if 链拦（槽位占用/魂绑/类型判定只属于 DenyEquipOver）。
                bool armorSoulActive = SkillSystem.TryGetLocalArmorSoul(__instance, out _);
                var occupant = SkillSystem.GetArmorSlotItem(p, type);   // 非甲类 type 读到 null（ArmorSlotField 只认头/胸/腿）
                bool slotCurrentSoulboundArmor =
                    occupant != null && occupant != item && SkillSystem.IsSoulboundItem(occupant);

                if (!EquipDisciplineRules.DenyEquipOver(armorSoulActive, origin, slotCurrentSoulboundArmor, type)) return true;

                EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastArmorLockMsg, L.T("soul_armor_locked"));
                DouluoPlugin.Log.LogInfo("[EquipDiscipline] 拒绝顶替魂绑护甲 slot=" + type
                    + " occupant=" + (occupant.m_shared != null ? occupant.m_shared.m_name : "?")
                    + " incoming=" + (item.m_shared != null ? item.m_shared.m_name : "?")
                    + " origin=" + origin);
                return false;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[EquipDiscipline] swap gate failed: " + e.Message); }
            return true;
        }
    }

    // 两个拦截补丁（甲三件禁卸 / 丢地防绕过）共用的运行时：发起方分类与去抖时钟。
    internal static class EquipDisciplineRuntime
    {
        /// <summary>去抖初值单源：「从未提示过」。所有宿主 + 测试锁只准引用本常量。</summary>
        internal const float NoMessageYet = -99f;

        internal static float s_lastArmorLockMsg = NoMessageYet;
        /// <summary>N-1：丢地拒绝提示的去抖时钟（与其它纪律提示同用 MessageDebounceSeconds）。</summary>
        internal static float s_lastDropDeniedMsg = NoMessageYet;
        /// <summary>裁决④：真身期禁持械提示的去抖时钟（truebody-unequip，2026-12-07）。</summary>
        internal static float s_lastTrueBodyLockMsg = NoMessageYet;

        /// <summary>纪律静态量全量复位（退世界/重生）：三个去抖时钟（甲禁卸 / 丢地拒绝 / 真身禁械提示）。</summary>
        internal static void Reset()
        {
            s_lastArmorLockMsg = NoMessageYet;
            s_lastDropDeniedMsg = NoMessageYet;
            s_lastTrueBodyLockMsg = NoMessageYet;
        }

        /// <summary>提示去抖（MessageHud 是队列，连点会刷屏），窗口单源 Core.EquipDisciplineRules.MessageDebounceSeconds。</summary>
        internal static void ShowDebounced(ref float lastShown, string text)
        {
            float now = Time.unscaledTime;
            if (!EquipDisciplineRules.ShouldShowMessage(now, lastShown, EquipDisciplineRules.MessageDebounceSeconds)) return;
            lastShown = now;
            DouluoPlugin.ShowMsg(text);
        }

        /// <summary>
        /// 从调用栈归并发起方：手动帧优先（任一命中即拦），否则系统帧放行，都没有 → Unknown（保守放行）。
        /// selfType = 当前补丁类（跳过自身帧）；编译器/反射/Harmony 中转帧由 Core 判 Unknown 后自然跳过。
        /// 只在「魂绑护甲 + 甲系开启」的罕见路径上被调用，每帧零成本。
        /// skipFrames **必须为 0**（从栈顶第一帧起走）：本方法自身、补丁 Prefix、Harmony 中转帧由下面的
        /// selfType/DynamicMethod/匿名类过滤剔除，无需魔数。跳过固定层数会把贴近 EquipItem/UnequipItem 的
        /// 手动帧一起吃掉——`InventoryGui.OnSelectedItem ← InventoryGrid.OnLeftDown` 的 Ctrl+点击/拖拽路径
        /// 只比栈顶高 2 层，skip=6 时全落在被跳过区间 → 归 Unknown → 保守放行 → 裁决②在该路径静默失效
        /// （闸门 BLK-1 实证）。源码锁：`SourceLock_OriginWalkSkipFramesIsZero`。
        /// </summary>
        internal static EquipCallOrigin ClassifyOrigin(Type selfType)
        {
            var origin = EquipCallOrigin.Unknown;
            try
            {
                var frames = new System.Diagnostics.StackTrace(0, false).GetFrames();
                if (frames == null) return EquipCallOrigin.Unknown;
                // 整链强制系统帧（MAJ-2）：`Humanoid.DropItem` 先 UnequipItem（返回 void）再**无条件**
                // RemoveItem；若「手动优先」把它的卸下步判成 Manual 拦下，原版仍会 RemoveItem ⇒ 物品出包 +
                // 槽字段悬空（脏引用，比放行更坑）。故先整栈预扫一次：链上有 DropItem ⇒ 整链归 SystemDriven
                // （卸下步放行、落地步由既有 PatchSoulDrop 拦），不受帧先后影响。判据单源 Core.IsSystemOverrideFrame。
                for (int i = 0; i < frames.Length; i++)
                {
                    var of = frames[i] == null ? null : frames[i].GetMethod();
                    if (of == null) continue;
                    var ot = of.DeclaringType;
                    if (EquipDisciplineRules.IsSystemOverrideFrame(ot == null ? null : ot.Name, of.Name))
                        return EquipCallOrigin.SystemDriven;
                }
                var modAsm = typeof(SkillSystem).Assembly;
                for (int i = 0; i < frames.Length; i++)
                {
                    var mf = frames[i] == null ? null : frames[i].GetMethod();
                    var t = mf == null ? null : mf.DeclaringType;
                    if (t == null || t == selfType || t == typeof(EquipDisciplineRuntime)) continue;
                    var name = t.Name ?? "";
                    // 编译器生成的委托/lambda/反射中转帧：无归属信息，直接跳过
                    if (name.Length == 0
                        || name.StartsWith("DynamicMethod", StringComparison.Ordinal)
                        || name.StartsWith("Anonymous", StringComparison.Ordinal)
                        || name.StartsWith("<", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    var o = EquipDisciplineRules.ClassifyFrame(name, mf.Name, t.Assembly == modAsm);
                    origin = EquipDisciplineRules.MergeOrigin(origin, o);
                    if (origin == EquipCallOrigin.Manual) return EquipCallOrigin.Manual;
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[EquipDiscipline] origin walk failed: " + e.Message); }
            return origin;
        }
    }

    public class SkillDef
    {
        public string SkillId;
        public string WuhunId;
        public string Type;      // active/passive
        public string School;    // 强攻/辅助/…
        public string Name;
        public string EffectText;
        public string EffectId;
        public float DmgScale;
        public float Cd;
        public float Spirit;
        public int CsvSlot;   // 原始技能表里的槽位（1 = 该武魂的招牌技能）
    }

    // 持久化仅存身份与出处引用，不再保存 School/EffectId/DmgScale/Cd/Spirit 数值快照
    public class LearnedSkill
    {
        public string WuhunId = "";
        public string SkillId = "";
        public string Name = "";
        public string Type = "";
        public int Slot = 1;
        // 魂技序号（获得顺序，稳定不变）：第X魂技用它；Slot 只是当前按键位置，可被玩家交换
        public int Order = 1;
        // 授予该魂技的魂环年份（0 = 存量档未记，回退口径单源：SkillSlotRules.RingYearFallbackOrder；真身恒回退第 7 环）
        public int RingYear;
        // 魂环词缀带来的元素变异：fire / frost / lightning / poison（空 = 无元素）
        public string Element = "";
        // 掉落该魂环的怪物词缀数量：词缀越多，被动加成越低（防止一个魂环给多种高额加成）
        public int AffixCount = 1;
        public string Prefix = "";
        // M8-12b1：定义引用哈希（自定义定义的 SHA256）。空串 = 基线技/旧存档（不做定义引用校验）。
        public string DefHash = "";

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Prefix) ? Name : Prefix + Name; }
        }

        public SkillRefRecord ToRecord()
        {
            return new SkillRefRecord
            {
                WuhunId = WuhunId ?? "",
                SkillId = SkillId ?? "",
                Name = Name ?? "",
                Type = Type ?? "",
                Slot = Slot,
                Order = Order,
                RingYear = RingYear,
                Element = Element ?? "",
                AffixCount = Mathf.Max(1, AffixCount),
                Prefix = Prefix ?? "",
                DefHash = DefHash ?? ""
            };
        }

        public static LearnedSkill FromRecord(SkillRefRecord r)
        {
            if (r == null) return null;
            return new LearnedSkill
            {
                WuhunId = r.WuhunId ?? "",
                SkillId = r.SkillId ?? "",
                Name = r.Name ?? "",
                Type = r.Type ?? "",
                Slot = r.Slot,
                Order = r.Order,
                RingYear = r.RingYear,
                Element = r.Element ?? "",
                AffixCount = Mathf.Max(1, r.AffixCount),
                Prefix = r.Prefix ?? "",
                DefHash = r.DefHash ?? ""
            };
        }

        public string ToSaved()
        {
            return SoulSaveCodec.EncodeSkillRecord(ToRecord());
        }

        public static LearnedSkill FromSaved(string s)
        {
            return FromRecord(SoulSaveCodec.DecodeSkillRecord(s));
        }

        public ResolvedSkill Resolve()
        {
            return SkillSystem.Resolve(this);
        }
    }

    // M4 魂技 + M5 武魂真身 + M6 器武魂召唤 + M8 魂骨
    public static class SkillSystem
    {
        public static readonly Dictionary<string, List<SkillDef>> Pool = new Dictionary<string, List<SkillDef>>();
        public static readonly SkillAliasMap Aliases = new SkillAliasMap();
        public static SkillCatalog Catalog { get; private set; } = SkillCatalog.Empty;
        private static bool s_loaded;

        /// <summary>
        /// A02（联机视觉 Tier 1）：最近一次成功施放的上下文（仅 <see cref="CastSkill"/> 写，
        /// <see cref="Cast"/> 随后同步调 <see cref="CoopSyncManager.SendSkillCastVisual"/> 时由 Ex 广播消费并清空）。
        /// 为什么不改 CastSkill 签名：既有源码锁钉死签名 `CastSkill(SoulState, Player, LearnedSkill)`；
        /// Cast 在 CastSkill 返回后立即同步发包，中间无重入/并发，不存在串上下文。
        /// </summary>
        internal static SkillExecutionContext LastCastContext;

        public static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            try
            {
                WuhunData.EnsureLoaded();
                SkillPresentationRuntime.EnsureLoaded();

                string activePath;
                if (!DataPaths.TryResolveDataFile("active_skill_defs.csv", "Skills", out activePath)) return;
                string activeText;
                string activeDecodeErr;
                if (!SkillCsvV2Parser.TryDecodeUtf8(File.ReadAllBytes(activePath), "active_skill_defs.csv", out activeText, out activeDecodeErr))
                {
                    DouluoPlugin.Log.LogWarning("[Skills] " + activeDecodeErr);
                    return;
                }
                var activeErrors = new List<string>();
                var activeRows = SkillCsvV2Parser.ParseActiveCsv(activeText, "active_skill_defs.csv", activeErrors);
                if (activeErrors.Count > 0)
                {
                    DouluoPlugin.Log.LogWarning("[Skills] active_skill_defs.csv parse error: " + activeErrors[0]);
                    return;
                }

                string passivePath;
                if (!DataPaths.TryResolveDataFile("passive_skill_defs.csv", "Skills", out passivePath)) return;
                string passiveText;
                string passiveDecodeErr;
                if (!SkillCsvV2Parser.TryDecodeUtf8(File.ReadAllBytes(passivePath), "passive_skill_defs.csv", out passiveText, out passiveDecodeErr))
                {
                    DouluoPlugin.Log.LogWarning("[Skills] " + passiveDecodeErr);
                    return;
                }
                var passiveErrors = new List<string>();
                var passiveRows = SkillCsvV2Parser.ParsePassiveCsv(passiveText, "passive_skill_defs.csv", passiveErrors);
                if (passiveErrors.Count > 0)
                {
                    DouluoPlugin.Log.LogWarning("[Skills] passive_skill_defs.csv parse error: " + passiveErrors[0]);
                    return;
                }

                // 波 0 · S3（规格 §4.4 ② / §8.2 / 分叉 D3+D4）：CSV 运行时退役门 —— 19 个器武魂的主动行
                // 在**注册计划之前一行**整批滤掉；赋值回 activeRows ⇒ 紧随其后的 PassiveRuntime 注册不受影响，
                // 而 Catalog.CreateFromV2Rows(activeRows, …) 与由它填充的 Pool 用的是同一批过滤后行，
                // 于是「池 / 计划 / 显示目录 / 四路回落」四面同断（只做池排除 = 假退役：老档按 id 仍能放出 CSV 版）。
                // 豁免行 W10_A03 保留（S04 真身弹幕借用链；判据与豁免清单单源见 SkillBaselineRetirementRules）。
                activeRows = SkillBaselineRetirementRules.FilterRetired(activeRows, out _);
                SkillPrimitiveRunner.RegisterDefinitions(activeRows);
                PassiveRuntime.RegisterDefinitions(passiveRows);

                var presentationRows = SkillPresentationRuntime.Rows.Values;
                RegisterNameAliases();
                Catalog = SkillCatalog.CreateFromV2Rows(activeRows, passiveRows, presentationRows, Aliases, PoolFallback);

                Pool.Clear();
                // ==============================================================================
                // 授予池数据源（2026-12-08 本单）：**优先 v3 内置库**，CSV 仅作回退。
                //
                // 为什么必须换源：四表 CSV 的 skill_id 是**无变体后缀**的旧形态（`W01_A01`），而运行时定义
                // 回查（`SkillDefinitionLookup.Find` → `SkillBaselineLibrary`）用的是 v3 库里**带后缀**的新形态
                // （`W01_A01a`）。池里发出旧 id ⇒ 回查 null ⇒ 环系数（`ArchetypeRules.RingYearCoefficient`）
                // 与精调（`TuneInvestmentRules`）双双 fail-open 成 ×1，玩家侧表现就是「抽到的技能没有年份成长」。
                //
                // 为什么保留 CSV 回退：内置库是随包资产，可能因打包事故或损坏而缺失（`Status` = Missing /
                // Invalid）。那时宁愿退回旧行为（技能仍抽得到，只是环系数失效），也不能让整个授予面变成
                // 「抽不出技能」——静默清零比带缺陷可用严重得多。
                //
                // 退役口径（与 CSV 面**刻意不同**，请勿照着「补齐」）：`RetiredWuhunIds` 的语义是
                // 「**CSV 主动行**运行时退役，唯一授来源改为内置库」（见 SkillBaselineRetirementRules 头注）。
                // v3 库正是它指定的授来源，对它套用同一张表会把 1082 条整批滤掉（56 个武魂 id 全在该表内）⇒
                // 池清零。故 v3 面**不设**退役门，本方法内 `FilterRetired(` / `IsRetiredWuhun(` /
                // `IsRetiredPassiveSkill(` 三个判据仍各只有 CSV 分支那一处（消费点计数锁见
                // tests/SkillBaselineWiringLockTests + tests/PassiveW22LandingTests）。
                //
                // `wuhun_id = "shared"` 的共享定义（6 条 SHARED_*）按 v3 原样落进 `Pool["shared"]`：
                // 共享技的展开（`shared_for`）单源在 `SkillCustomGrantRegistry.EntriesForWuhun`，池侧不做
                // 第二份展开；"shared" 不是任何真实武魂 id ⇒ `PoolOf` 永不会取到它，零副作用。
                // ==============================================================================
                List<SkillDefV3> v3Defs = null;
                try
                {
                    v3Defs = SkillBaselineLibrary.LoadAll();
                }
                catch (Exception e3)
                {
                    // 硬 IO 异常在 SkillBaselineLibrary 里刻意冒泡（零 catch 是它的硬边界）；到这里说明内置库
                    // 读不出来 ⇒ 按「加载失败 = 回退 CSV」处置，绝不把整张授予池一起打空。
                    DouluoPlugin.Log.LogWarning("[Skills] v3 内置技能库读取异常，授予池回退 CSV 旧路径：" + e3.Message);
                    v3Defs = null;
                }

                if (v3Defs != null && v3Defs.Count > 0)
                {
                    int skippedV3 = 0;
                    for (int i = 0; i < v3Defs.Count; i++)
                    {
                        var v3Def = ToSkillDef(v3Defs[i]);
                        if (v3Def == null) { skippedV3++; continue; }
                        List<SkillDef> bucket;
                        if (!Pool.TryGetValue(v3Def.WuhunId, out bucket))
                        {
                            bucket = new List<SkillDef>();
                            Pool[v3Def.WuhunId] = bucket;
                        }
                        bucket.Add(v3Def);
                    }
                    DouluoPlugin.Log.LogInfo("[Skills] 授予池取自 v3 内置库 " + (v3Defs.Count - skippedV3) + " 条 / "
                        + Pool.Count + " 个武魂池" + (skippedV3 > 0 ? "（跳过空定义 " + skippedV3 + " 条）" : ""));
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[Skills] v3 内置技能库为空或不可用（status=" + SkillBaselineLibrary.Status
                        + "），授予池回退 CSV 旧路径：发出的 skill_id 无变体后缀，环系数与精调会 fail-open 成 ×1");
                    var catalogDefs = Catalog.Definitions;
                    // 被动入池波 · S4（规格 passive-pool-spec §3.3 / 附录 C）：W22 9 条 CSV 被动行的**池侧**退役。
                    // 「一断两留」与主动面「四面同断」不同：被动**没有施放面**（不存在计划表），三面里——
                    //   ① 池（取得面）→ **必须断**：不断就是新老两版同名被动可双抽（V3 `W22_P0Na` + CSV `W22_P0N`）；
                    //   ② 行表（`PassiveRuntime.RegisterDefinitions(passiveRows)`，上一行）→ **必须留**：
                    //      老档已学 `W22_P0N` 靠行表解析效果，过滤 = 老玩家被动静默消失且无「重新获得」救济；
                    //   ③ 显示目录（`Catalog.CreateFromV2Rows(…, passiveRows, …)`，上一行）→ **必须留**：
                    //      角色页名称/描述/Resolve 回查靠 Catalog，过滤 = 显示降级成存档里的旧名字。
                    // 判据单源 = `SkillBaselineRetirementRules.IsRetiredPassiveSkill`（宿主消费点仅此一处，
                    // 锁在 tests/PassiveW22LandingTests.PoolSideFilter_LockedInHost）；只认 skill_id 精确匹配，
                    // 不按武魂整片退（W22 的 10 条主动另由 `RetiredWuhunIds` 管，两条判据正交）。
                    int retiredPassiveSkipped = 0;
                    for (int i = 0; i < catalogDefs.Count; i++)
                    {
                        var cd = catalogDefs[i];
                        if (string.Equals(cd.Type, SkillIdFormat.TypePassive, StringComparison.Ordinal)
                            && SkillBaselineRetirementRules.IsRetiredPassiveSkill(cd.SkillId))
                        {
                            retiredPassiveSkipped++;
                            continue;
                        }
                        var d = new SkillDef
                        {
                            SkillId = cd.SkillId,
                            WuhunId = cd.WuhunId,
                            Type = cd.Type,
                            School = cd.School,
                            Name = cd.Name,
                            EffectText = !string.IsNullOrEmpty(cd.DisplayDesc) ? cd.DisplayDesc : cd.EffectText,
                            EffectId = cd.EffectId,
                            DmgScale = cd.DmgScale,
                            Cd = cd.Cd,
                            Spirit = cd.Spirit,
                            CsvSlot = cd.CsvSlot
                        };
                        List<SkillDef> list;
                        if (!Pool.TryGetValue(d.WuhunId, out list)) { list = new List<SkillDef>(); Pool[d.WuhunId] = list; }
                        list.Add(d);
                    }
                    if (retiredPassiveSkipped > 0)
                    {
                        // R4：一条日志说清「退了几条 + 清单在哪」（不刷屏，零命中不写）。
                        DouluoPlugin.Log.LogInfo("[Skills] 退役被动行 " + retiredPassiveSkipped
                            + " 条（池侧断；行表与显示目录保留给老档，清单 = SkillBaselineRetirementRules.RetiredPassiveSkillIds）");
                    }
                }
                DouluoPlugin.Log.LogInfo("[Skills] loaded " + Pool.Count + " wuhun pools (active=" + activeRows.Count
                    + ", passive=" + passiveRows.Count + ", presentation=" + SkillPresentationRuntime.Count + ")");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Skills] load failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------------------------------
        // 授予池投影（2026-12-08 本单）：v3 内置定义 → 池条目。
        // ------------------------------------------------------------------------------------------
        /// <summary>
        /// **纯函数**：<see cref="SkillDefV3"/> → 授予池条目 <see cref="SkillDef"/>（零副作用：不读盘、
        /// 不读 cfg、不改任何静态状态）。唯一调用方 = <see cref="EnsureLoaded"/> 的 v3 装配段。
        /// <para>
        /// 字段映射（`SkillDef` 实有 **11** 个字段，逐项都在下面显式赋值 —— 新增字段必须同时补这一处，
        /// 否则池条目会带着缺省值进授予链）：
        /// SkillId / WuhunId / School / Name / DmgScale / Cd / CsvSlot ← v3 同名（CsvSlot ← Slot）；
        /// Spirit ← CostSpirit；Type 与 EffectId ← <see cref="SkillGrantPoolProjection"/>（判据单源在 Core）；
        /// EffectText **恒空**。
        /// </para>
        /// <para>
        /// 为什么 `EffectText` 留空：v3 定义没有这一列（它的 `display_desc` 走
        /// `SkillPresentationRuntime` / `Catalog`，不经过池）。已核实全仓**没有任何消费点**读
        /// `SkillDef.EffectText`（池条目只在 `BuildGrantEntries` / `LearnSpecific` / `PoolOf` 三条链上被读，
        /// 用的字段是 SkillId/Type/School/Name/CsvSlot/WuhunId）；真正要显示文本的地方一律走
        /// `SkillCatalog.EffectTextOf` 或表现表 `SkillPresentationRowV2.EffectText`。
        /// 若将来有人要读池条目的 EffectText，请改从表现表取（`SkillPresentationRuntime.Rows`），
        /// 不要在这里臆造一份 v3 没有的文案。
        /// </para>
        /// <para>
        /// **为什么这里不再过滤退役武魂 / 被动退役 id**：见 <see cref="EnsureLoaded"/> 内授予池段的注释 ——
        /// `RetiredWuhunIds` 是「CSV 主动行退役，授来源改内置库」的判据，对内置库套用 = 池清零。
        /// </para>
        /// </summary>
        internal static SkillDef ToSkillDef(SkillDefV3 def)
        {
            if (def == null) return null;
            return new SkillDef
            {
                SkillId = def.SkillId ?? "",
                WuhunId = def.WuhunId ?? "",
                Type = SkillGrantPoolProjection.TypeOf(def),
                School = def.School ?? "",
                Name = def.Name ?? "",
                EffectText = "",
                EffectId = SkillGrantPoolProjection.EffectIdOf(def),
                DmgScale = def.DmgScale,
                Cd = def.Cd,
                Spirit = def.CostSpirit,
                CsvSlot = def.Slot
            };
        }

        // M5-09 命名审计：旧名→新名别名登记（消老存档 HasSkill 只比名字的重复授予副作用）。
        // 与 tests/SkillNameAuditTests.cs 的 M509 改名清单保持一致；名实对齐波（2026-12-01）的 36 条
        // 旧名映射同样在该测试文件里有锁（AliasMap_RealignWaveOldNames_ResolveToNewNames + 源码锁）。
        private static void RegisterNameAliases()
        {
            // 主动技改名（名匹配实际效果）
            Aliases.AddNameAlias("W15", "挖掘加速", "耐力回涌");
            Aliases.AddNameAlias("W15", "护盾", "岩肤");
            Aliases.AddNameAlias("W15", "矿脉感知", "负重如山");
            Aliases.AddNameAlias("W16", "护盾", "岩肤");
            Aliases.AddNameAlias("W16", "免费建造", "省材建造");
            Aliases.AddNameAlias("W17", "采集加速", "体力回涌");
            Aliases.AddNameAlias("W17", "荆棘", "藤甲");
            // 被动技改名
            Aliases.AddNameAlias("W15", "矿脉感知强化", "矿囊加固");
            Aliases.AddNameAlias("W15", "矿脉破甲", "矿脉削韧");
            Aliases.AddNameAlias("W16", "拆解回收", "铁肩负重");
            Aliases.AddNameAlias("W16", "采集效率", "省力搬运");
            Aliases.AddNameAlias("W17", "采集效率", "省力搬运");

            // 名实对齐波（2026-12-01 单1：37 条改名）——旧名只作**过渡归一**，新名才是正式名。
            // 作用域按武魂（AliasMap 的 wuhun|oldName 键）：本波存在多达 10 个武魂共用同一旧名
            // （「闪避成长」= W04/W06/W07/W13/B01/B06/B12/B14/B16/S06，四张表实测；「破甲成长」4 个、
            // 「破甲」2 个、「团队加速」2 个），跨武魂新名各不相同，只有带武魂才能无歧义归一。
            // 主动技改名（13 条中 12 条登记，W12_A04 见下方例外说明）
            Aliases.AddNameAlias("W13", "团队加速", "灵风战意");
            Aliases.AddNameAlias("W16", "建造加速", "巧工省料");
            Aliases.AddNameAlias("B04", "团队加速", "鹿群激昂"); // 与 W13 同名不同武魂：走各自武魂键，互不串味
            Aliases.AddNameAlias("B07", "击退", "铁背震慑");
            Aliases.AddNameAlias("B14", "幽影潜行", "幽影短闪");
            Aliases.AddNameAlias("B18", "雪影潜行", "雪影突进");
            Aliases.AddNameAlias("B21", "血雾潜行", "血雾领域");
            Aliases.AddNameAlias("B23", "骨浪潜行", "骨浪突进");
            Aliases.AddNameAlias("B25", "骸震击退", "骸震炎爆");
            Aliases.AddNameAlias("B26", "灰羽潜行", "灰羽炎击");
            Aliases.AddNameAlias("S02", "荆棘", "古木硬化");
            Aliases.AddNameAlias("S06", "精神控制", "蜂针贯刺");
            // W12_A04「荆棘反伤」→「荆棘甲」**故意不登记**：荆棘反伤仍是同武魂 W12_A03 的正式名
            // （§1.5-4 拆名保 A03）。登记旧名会把旧档里 A03 的「荆棘反伤」归一成 A04 的「荆棘甲」，
            // 描述/去重双双串到另一条技能。旧档 A04 由 SkillCatalog 的「按槽位回落」兜住（名字对不上仍按 WuhunId+Type+Slot 命中）。
            // 被动技改名（24 条）
            Aliases.AddNameAlias("W02", "破甲", "斧刃重击");
            Aliases.AddNameAlias("W03", "破甲成长", "锤势重击");
            Aliases.AddNameAlias("W04", "破甲成长", "枪芒重击");
            Aliases.AddNameAlias("W04", "闪避成长", "枪步轻身");
            Aliases.AddNameAlias("W06", "闪避成长", "暗刃疾步");
            Aliases.AddNameAlias("W07", "闪避成长", "游猎疾步");
            Aliases.AddNameAlias("W08", "破甲成长", "弩矢重击");
            Aliases.AddNameAlias("W13", "闪避成长", "腾跃轻身");
            Aliases.AddNameAlias("W19", "护甲穿透", "重剑锋芒");
            Aliases.AddNameAlias("W20", "破甲", "巨斧重击");
            Aliases.AddNameAlias("W21", "破甲成长", "巨锤重击");
            Aliases.AddNameAlias("B01", "闪避成长", "疾步轻身");
            Aliases.AddNameAlias("B04", "轻灵闪避", "轻灵跃步");
            Aliases.AddNameAlias("B06", "闪避成长", "潮行轻身");
            Aliases.AddNameAlias("B12", "闪避成长", "血翼疾行");
            Aliases.AddNameAlias("B13", "蝠影闪避", "蝠影轻掠");
            Aliases.AddNameAlias("B14", "幽魂闪避", "幽魂轻身");
            Aliases.AddNameAlias("B14", "闪避成长", "阴风疾步");
            Aliases.AddNameAlias("B16", "闪避成长", "缚丝疾步");
            Aliases.AddNameAlias("S06", "闪避成长", "蜂翼疾步");
            Aliases.AddNameAlias("B18", "雪影游走", "雪影轻身");
            Aliases.AddNameAlias("B23", "骨齿穿鳞", "骨齿锐咬");
            Aliases.AddNameAlias("B23", "鳞滑闪身", "鳞滑疾行");
            Aliases.AddNameAlias("B28", "烬刺穿躯", "烬刺蓄势");
            // 霜龙冰抗全套（2026-12-01 T-b05）：B05_P01 名「龙血炽热」与实际效果（冰霜抗性）不符 → 改「龙血寒凝」。
            // 与上方 36 条同为旧名过渡归一（作用域键 B05|旧名），新名才是正式名。
            Aliases.AddNameAlias("B05", "龙血炽热", "龙血寒凝");
        }

        public static ResolvedSkill Resolve(LearnedSkill skill)
        {
            EnsureLoaded();
            var resolved = Catalog.Resolve(skill != null ? skill.ToRecord() : null);
            // 12b2 G5：定义缺失时不得静默——占位（IsFallback）+ 一条去重审计
            AuditMissingCustomDefinitionOnResolve(skill, resolved);
            return resolved;
        }

        /// <summary>
        /// 12b2 G5：自定义定义缺失时的解析侧审计。读档链已有 <see cref="AuditCustomDefinitionRef"/>（Missing → 占位）；
        /// 这条补齐「没走读档 / 旧档无哈希」的面板/施放路径，让占位显示在日志里有据可查。
        /// 去重先于拼串：HUD 每帧都在 Resolve，已审计过的 id 不得再产生垃圾字符串。
        /// </summary>
        private static void AuditMissingCustomDefinitionOnResolve(LearnedSkill skill, ResolvedSkill resolved)
        {
            if (skill == null || resolved == null || !resolved.IsFallback) return;
            // 真身条目（Type=truebody）本来就是 fallback：SkillCatalog.Resolve 对它在池子之前短路透传
            // （真身是固定标记条目，不在四表 CSV 池内）。所以「IsFallback」对真身是正常态，不是定义失踪——
            // 不排除就会每次 Resolve 报一条「定义已不在定义库」的假告警（名实对齐波端内回归发现：
            // 真身的 skill_id 也不满足基线形态 → 下面 IsNonBaselineId 判真 → 误报必然触发）。
            // 判据用 SkillSlotRules.TrueBodyType 单源，禁手抄 "truebody" 字面量。
            if (string.Equals(skill.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)) return;
            string id = skill.SkillId ?? "";
            if (!IsCustomGrantSkill(skill) && !SkillDefRefRules.IsNonBaselineId(id)) return;
            if (!s_auditedMissingResolveDefs.Add(id)) return;
            AuditWarn("[Skills] 自定义魂技「" + (skill.Name ?? "") + "」（skill_id=" + id
                + "）的定义已不在定义库：面板按占位显示、施放会报数据缺失；请恢复该定义或重新获得魂技");
        }

        public static List<SkillRefRecord> ParseSkillRefs(string csv)
        {
            return SoulSaveCodec.DecodeSkills(csv);
        }

        public static List<LearnedSkill> ParseLearned(string csv)
        {
            var refs = SoulSaveCodec.DecodeSkills(csv);
            var list = new List<LearnedSkill>(refs.Count);
            for (int i = 0; i < refs.Count; i++)
            {
                var l = LearnedSkill.FromRecord(refs[i]);
                if (l != null) list.Add(l);
            }
            return list;
        }

        public static string SaveLearned(List<LearnedSkill> list)
        {
            if (list == null || list.Count == 0) return "";
            var refs = new List<SkillRefRecord>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) refs.Add(list[i].ToRecord());
            }
            return SoulSaveCodec.EncodeSkills(refs);
        }

        // 新兽武魂复用相近武魂的技能池
        private static readonly Dictionary<string, string> PoolFallback = new Dictionary<string, string>
        {
            { "B18", "B01" }, { "B19", "B03" }, { "B20", "B15" }, { "B21", "B12" }, { "B22", "B09" },
            { "B23", "B06" }, { "B24", "B08" }, { "B25", "B02" }, { "B26", "B13" }, { "B27", "B11" }, { "B28", "B10" },
        };

        public static List<SkillDef> PoolOf(string soulId)
        {
            List<SkillDef> pool;
            if (Pool.TryGetValue(soulId, out pool)) return pool;
            string baseId;
            if (PoolFallback.TryGetValue(soulId, out baseId) && Pool.TryGetValue(baseId, out pool)) return pool;
            return null;
        }

        // 吸收魂环时获得技能：先选系，再随机主动/被动（受词缀影响）
        // 设计：人物魂技位数 = [魂环] 最大魂环数（默认 9 = 吸收 9 个魂环 = 9 个魂技），
        // 每个魂技位可能是主动也可能是被动；极端情况可以全部主动或全部被动。
        // 12b2 #1 单源：魂技位上限只认 <see cref="SkillSlotRules.MaxSlots"/>，这里只保留旧名字供既有调用点（ConsoleCommands）使用。
        // M8-17 参数化：const 改访问器（const 编译期内联无法跟随配置注入），运行时读 MaxSlots。
        public static int MaxSkills { get { return SkillSlotRules.MaxSlots; } }

        // 按武魂 + 技能名查技能表里的 effect_text（支持改名别名）
        public static string EffectTextOf(string soulId, string name)
        {
            EnsureLoaded();
            return Catalog.EffectTextOf(soulId, name);
        }
        // B5 · n5（2026-12-23）：本 2 参重载**当前 0 调用方**（既存疑义只作兼容保留）。若将来用它接吸环路径，
        // 路线会静默失效——它委托 3 参重载 ⇒ applyRoute=false ⇒ **不读成长路线**（路线只作用于 4 参吸环重载）。
        public static LearnedSkill GrantFromRing(SoulState soul, string affixCsv)
        {
            return GrantFromRing(soul, affixCsv, null);
        }

        /// <summary>
        /// 3 参重载 = **管理员随机直授**路径（`dd_learnskill` `ConsoleCommands.cs:709` / `AdminOps.cs:270` 随机循环）。
        /// B3（spec §3.3【已定】「路线只作用于吸环」）：本路径**不读成长路线**（`applyRoute=false`）——
        /// 否则管理命令会被玩家的路线安排改写抽签结果。其余与 4 参重载逐字相同（含 EnsureTrueBody 自愈）。
        /// </summary>
        public static LearnedSkill GrantFromRing(SoulState soul, string affixCsv, string forceType)
        {
            return GrantFromRingWithHealth(soul, affixCsv, forceType, 0, false);
        }

        /// <summary>
        /// 授予一个魂技（四条吸收宿主 + dd_absorb 的唯一收口）。
        /// 单4 §5.1：授予后统一自愈真身——真身丢失的存量档在下一次授予时收回 slot7。
        /// 满位（对齐 D3 未修后的现状）/ 未达第 7 环 / MaxSlots&lt;7 不补，见 ShouldEnsureTrueBody。
        /// B3（spec §3.3）：4 参重载 = **吸环**路径（`SoulRing.AbsorbYear:759` / `dd_absorb` `DouluoDalu.cs:3578`）
        /// ⇒ 读成长路线（`applyRoute=true`）。
        /// </summary>
        public static LearnedSkill GrantFromRing(SoulState soul, string affixCsv, string forceType, int ringYear)
        {
            return GrantFromRingWithHealth(soul, affixCsv, forceType, ringYear, true);
        }

        // 两条公开重载的共用壳（只差 applyRoute 一个开关；EnsureTrueBody 自愈两条路径都要，禁复制第二份 catch）。
        private static LearnedSkill GrantFromRingWithHealth(SoulState soul, string affixCsv, string forceType, int ringYear, bool applyRoute)
        {
            var skill = GrantFromRingCore(soul, affixCsv, forceType, ringYear, applyRoute);
            try { EnsureTrueBody(soul); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Skills] EnsureTrueBody failed: " + e.Message); }
            return skill;
        }

        private static LearnedSkill GrantFromRingCore(SoulState soul, string affixCsv, string forceType, int ringYear, bool applyRoute)
        {
            EnsureLoaded();
            if (!soul.IsAwakened) return null;
            List<SkillDef> pool = PoolOf(soul.SoulId);
            // M8-12a 池扩展：自定义定义只挂到自己的 wuhun_id（不参与 B18-B28 老池回退，spec §8.1）；
            // 两边都空才算「无池」（基线池为空的武魂 + 没自定义定义 = 旧行为里的 return null）。
            var custom = CustomEntriesOf(soul.SoulId);
            if ((pool == null || pool.Count == 0) && custom.Count == 0) return null;

            var learned = ParseLearned(soul.LearnedSkills);
            if (learned.Count >= MaxSkills)
            {
                // D4 拍板：9 位满维持「不发环照记」，不挤占玩家已学技能；这里补一条审计留痕
                AuditWarn("[Grant] 魂技位已满 " + learned.Count + "/" + MaxSkills + "，本环不发魂技：wuhun=" + soul.SoulId + " ring=" + soul.RingsAbsorbed);
                return null;
            }

            // 第 7 环固定授真身槽（slot7）：真身作为槽内条目固化，取代本环的普通随机技能。
            // 判据 = 当前已吸收环数恰为 7（调用方 SoulRing.AbsorbYear 已在 Rings.Add 后调用）。
            if (SkillSlotRules.ShouldGrantTrueBody(soul.RingsAbsorbed, HasTrueBody(learned)))
            {
                var tb = SkillSlotRules.NewTrueBodyRecord(soul.SoulId);
                // 序号口径单源（SkillSlotRules.NextOrder = 已有序号 max+1）：禁本地再写一份 max 循环
                tb.Order = SkillSlotRules.NextOrder(OrdersOf(learned));
                tb.RingYear = Mathf.Max(0, ringYear);
                var tbSkill = LearnedSkill.FromRecord(tb);
                learned.Add(tbSkill);
                soul.LearnedSkills = SaveLearned(learned);
                soul.RefreshPassiveBonus();
                Audit("[Grant] 真身授槽 slot" + SkillSlotRules.TrueBodySlot + " wuhun=" + soul.SoulId
                    + " ring=" + soul.RingsAbsorbed + " order=" + tbSkill.Order + " year=" + tbSkill.RingYear);
                return tbSkill;
            }

            // 12a：基线池 + 自定义池 → 纯核心池条目（基线在前、自定义追加在后：招牌扫描与均匀拨号口径不变）
            var entries = BuildGrantEntries(pool, custom);
            // 已学过滤（12b2 观察 B）：身份键 skill_id 优先、名字/改名别名兜底（与 12b1 #6 同口径）
            var learnedKeys = BuildLearnedKeys(learned);
            var isLearned = new Func<SkillGrantEntry, bool>(d => IsLearnedEntry(learnedKeys, d));
            // 批 2 · B2-1：组占用派生（与已学门同一判据 SkillLearnedGate.Classify；**不**按 skill_id 回查）——
            // 同组已授一条后，本池里那个组的兄弟不再进候选（三层回退 + 招牌四处同源过滤，见 BuildRandomCandidates）。
            var blockedGroups = SkillGrantRules.BlockedGroupsOf(entries, learnedKeys);
            var fixedIds = FixedSkillIds(entries);
            // B5 · M1（2026-12-23）：路线直授的非 fixed 主动技与必定环直授同等豁免「招牌名额」
            // （单源 GrowthRouteGrantRules.SignatureExemptIds）。无路线 / applyRoute=false ⇒ 保持 null
            // ⇒ 豁免集与 fixedIds 内容相同（505/504 基线逐位不变）。
            string[] routeSignatureSlots = null;

            // ---------------- 成长路线（B3，spec §3.3 / §5.2）：优先级 路线 > 必定环 fixed_ring > 招牌 > 随机 ----------------
            // 插点：第 7 环真身分支之后、FindFixed 之前（entries / learnedKeys / isLearned / blockedGroups 均已就绪）。
            // 命中 ⇒ 与必定技分支同构：走原 ApplyGrant 链直授并直接 return（不掷随机、不改任何定义、路线槽不自动清）；
            // 判据单源 = Core GrowthRouteGrantRules.Decide（无路线/空槽/属别武魂 ⇒ NoRoute/EmptySlot/WrongWuhun）。
            // 未命中且属可告警原因（ReservedSlot/SkillNotFound/AlreadyLearned/MinYearUnmet）⇒ AuditWarn（不静默）+ 回退原规则。
            // 空槽/无路线/路线属于别的武魂 ⇒ 原逻辑逐位不变（505/504 基线零变化；spec §3.3【已定】）。
            if (applyRoute)
            {
                GrowthRouteState route = GrowthRouteRuntime.CurrentRoute(soul);
                // M1：路线槽表交给下面的招牌豁免集并集（route.Slots 恒非 null；空路线 = 无可用槽）
                routeSignatureSlots = route.Slots;
                GrowthRouteGrantDecision routeHit = GrowthRouteGrantRules.Decide(
                    route.WuhunId, route.Slots, soul.SoulId, soul.RingsAbsorbed, ringYear, entries, isLearned);
                if (routeHit.Entry != null)
                {
                    var routeSkill = ApplyGrant(soul, learned, routeHit.Entry, affixCsv, ringYear);
                    if (routeSkill != null)
                    {
                        Audit("[Grant] 路线直授：「" + routeSkill.DisplayName + "」wuhun=" + soul.SoulId
                            + " ring=" + soul.RingsAbsorbed + " routeSlot=" + soul.RingsAbsorbed + " slot=" + routeSkill.Slot);
                    }
                    return routeSkill;
                }
                if (GrowthRouteGrantRules.IsAuditWarn(routeHit.Miss))
                {
                    AuditWarn("[Grant] 路线安排未命中（" + routeHit.Miss + "："
                        + GrowthRouteGrantRules.MissTextZh(routeHit.Miss) + "）：wuhun=" + soul.SoulId
                        + " ring=" + soul.RingsAbsorbed + " 本环回退原规则");
                }
            }

            // D5 拍板：必定 > 招牌 > 随机 —— 本环有必定技就直授，不掷随机（词缀仍照常写进技能记录）
            // v3.2 第 4 步：传入当前环年份（挂环时 RingYear 来源 = SoulRing.AbsorbYear 的 year），
            // min_year 判定吃同一年份（年份不足 = A 严格错过，单源判定在 SkillGrantRules.MeetsMinYear）。
            int dupFixed;
            var fixedEntry = SkillGrantRules.FindFixed(entries, soul.RingsAbsorbed, out dupFixed, ringYear);
            if (dupFixed > 0)
            {
                AuditWarn("[Grant] 同武魂同环存在 " + (dupFixed + 1) + " 个必定技，只授池内第一个：wuhun="
                    + soul.SoulId + " ring=" + soul.RingsAbsorbed + " skill=" + fixedEntry.SkillId);
            }
            if (fixedEntry != null && !isLearned(fixedEntry))
            {
                var fixedSkill = ApplyGrant(soul, learned, fixedEntry, affixCsv, ringYear);
                if (fixedSkill != null)
                {
                    Audit("[Grant] 必定技直授：「" + fixedSkill.DisplayName + "」wuhun=" + soul.SoulId
                        + " ring=" + soul.RingsAbsorbed + " order=" + fixedSkill.Order + " slot=" + fixedSkill.Slot);
                }
                return fixedSkill;
            }

            bool wantActive = string.Equals(forceType, SkillIdFormat.TypeActive, StringComparison.Ordinal) ? true
                : string.Equals(forceType, SkillIdFormat.TypePassive, StringComparison.Ordinal) ? false
                : UnityEngine.Random.value < 0.55f;
            // 六系加权：强攻 28% / 敏攻 20% / 控制 14% / 防御 14% / 辅助 12% / 治疗 12%
            float roll = UnityEngine.Random.value;
            string school;
            if (roll < 0.28f) school = "强攻";
            else if (roll < 0.48f) school = "敏攻";
            else if (roll < 0.62f) school = "控制";
            else if (roll < 0.76f) school = "防御";
            else if (roll < 0.88f) school = "辅助";
            else school = "治疗";

            // D5：招牌名额是否仍欠（必定技占掉的主动不算兼现，招牌顺延到下一随机主动位）
            // B5 · M1：路线直授的主动技同样不算兼现（否则路线一填，该武魂招牌技整局不发）
            bool signatureOwed = SkillGrantRules.NeedsSignature(ActiveSkillIdsOf(learned),
                GrowthRouteGrantRules.SignatureExemptIds(fixedIds, routeSignatureSlots));
            var candidates = SkillGrantRules.BuildRandomCandidates(
                entries, wantActive, school, isLearned, soul.RingsAbsorbed, signatureOwed, blockedGroups);
            if (candidates.Count == 0)
            {
                // T1 可观测面：候选被变体组互斥清空（blocked>0）。措辞只陈述状态，不作因果断言（m6：
                // 候选为空也可能同时因为已学/环序/系别，日志不替玩家下结论）。
                if (blockedGroups.Count > 0)
                {
                    AuditWarn("[Grant] 本环候选为空（变体组互斥生效中，blocked=" + blockedGroups.Count + "）：wuhun="
                        + soul.SoulId + " ring=" + soul.RingsAbsorbed);
                }
                return null;
            }

            // 505 基线逐位等价的关键：无自定义定义（权重全 1）时仍走旧的均匀整数拨号，随机序列一位不差
            int pick = SkillGrantRules.IsUniformWeights(candidates)
                ? UnityEngine.Random.Range(0, candidates.Count)
                : SkillGrantRules.PickWeightedIndex(candidates, UnityEngine.Random.value);
            if (pick < 0)
            {
                // 只有「候选权重全为 0」会走到这里（weight=0 = 服主声明永不随机抽到）
                AuditWarn("[Grant] 本环无可选魂技（候选权重全为 0）：wuhun=" + soul.SoulId + " ring=" + soul.RingsAbsorbed);
                return null;
            }
            return ApplyGrant(soul, learned, candidates[pick], affixCsv, ringYear);
        }

        // ---------------- B3（spec §6.4 / §9 B3）：授予池只读视图（选技界面数据源，B4 消费） ----------------

        /// <summary>
        /// 授予池只读视图单条（spec §6.4）：**同一份**授予池条目（`BuildGrantEntries(PoolOf, CustomEntriesOf)`）
        /// + 定义指针。选技界面看到的与吸环授予看到的是同一份（含 shared_for 展开、owner 过滤、v4 字段）。
        /// 只读快照（引用持有，调用方禁写）；<see cref="Def"/> 为 null 表示定义库未加载 / 该 id 无定义。
        /// </summary>
        public sealed class GrantPoolViewEntry
        {
            public string SkillId = "";
            public string Name = "";
            /// <summary>`active` / `passive`（同 <see cref="SkillGrantEntry.Type"/>）。</summary>
            public string Type = "";
            /// <summary>预设魂环年限档（同 <see cref="SkillGrantEntry.CsvSlot"/>；自定义定义取 `def.slot`）。</summary>
            public int Slot;
            public int MinYear;
            public int MinRing;
            public int FixedRing;
            /// <summary>`random` / `fixed` / `manual`（取定义 `acquire_mode` 的线值；无定义时为空串）。</summary>
            public string AcquireMode = "";
            /// <summary>是否自定义来源（`!IsBuiltinSkillId`；用户覆盖内置时按内置库减用户库口径判）。</summary>
            public bool IsCustom;
            /// <summary>池条目本体（喂 <see cref="GrowthRoutePickRules.Evaluate"/> 的 entry）。</summary>
            public SkillGrantEntry Entry;
            /// <summary>定义指针（喂预览 / acquire_mode 判定）；无定义时为 null（调用方按 DefinitionMissing 展示）。</summary>
            public SkillDefV3 Def;
        }

        /// <summary>
        /// B3（spec §6.4）：当前武魂的授予池只读视图。内部**直接复用**
        /// `PoolOf` + `CustomEntriesOf` + `BuildGrantEntries`（禁另开第二套池装配），每条再挂一份定义指针
        /// （定义快照 `s_defsById`，由定义库加载点与 id 集合同批填——一屏一次，不按行重读盘）。
        /// 只读：零写盘、零 catch；池与自定义都空时返回 false + 空表。
        /// </summary>
        public static bool GrantPoolViewOf(string wuhunId, out List<GrantPoolViewEntry> view)
        {
            view = new List<GrantPoolViewEntry>();
            if (string.IsNullOrEmpty(wuhunId)) return false;
            EnsureLoaded();
            // 顺序 = 吸环授予顺序（基线在前、自定义追加在后）：与 BuildGrantEntries(pool, custom) 逐位同序。
            List<SkillDef> pool = PoolOf(wuhunId);
            List<SkillGrantEntry> custom = CustomEntriesOf(wuhunId);
            if ((pool == null || pool.Count == 0) && (custom == null || custom.Count == 0)) return false;
            List<SkillGrantEntry> entries = BuildGrantEntries(pool, custom);
            // B12 · 2026-12-23：授予池当前会对同一 skill_id 重复入池（内置「baseline-migration」主动与被动同时出现在
            // Pool 与 CustomEntriesOf 两条链上 ⇒ BuildGrantEntries 拼出 2× 条目），选技界面据此排成重行。
            // 视图层按 skill_id 去重（首份胜、保基线在前顺序）；这是「授予池只读视图」的展示契约，不改抽签池本体。
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                SkillGrantEntry e = entries[i];
                if (e == null) continue;
                if (!string.IsNullOrEmpty(e.SkillId) && !seenIds.Add(e.SkillId)) continue;
                SkillDefV3 def = null;
                if (!string.IsNullOrEmpty(e.SkillId)) s_defsById.TryGetValue(e.SkillId, out def);
                var row = new GrantPoolViewEntry
                {
                    SkillId = e.SkillId ?? "",
                    Name = e.Name ?? "",
                    Type = e.Type ?? "",
                    Slot = e.CsvSlot,
                    MinYear = e.MinYear,
                    MinRing = e.MinRing,
                    FixedRing = e.FixedRing,
                    AcquireMode = def != null ? SkillDefV3Wire.AcquireToWire(def.AcquireMode) : "",
                    IsCustom = !IsBuiltinSkillId(e.SkillId),
                    Entry = e,
                    Def = def
                };
                view.Add(row);
            }
            return view.Count > 0;
        }

        /// <summary>
        /// B5 · m12（2026-12-23）：按 skill_id 读已填好的定义快照（只读、零 IO、不触发整库重载）。
        /// 快照由定义库加载点填充（与 s_customSkillIds / s_builtinSkillIds 同批）；未加载/未命中 ⇒ false（调用方自定回落）。
        /// 用途：工坊只为了拼一行黄字名字时不得调 GrantPoolViewOf（会触发 LoadCustomDefinitions 整库深拷贝）。
        /// </summary>
        public static bool TryGetDefSnapshot(string skillId, out SkillDefV3 def)
        {
            def = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            EnsureLoaded();
            SkillDefV3 found;
            if (!s_defsById.TryGetValue(skillId, out found) || found == null) return false;
            def = found;
            return true;
        }

        // ---------------- M8-12a 获取链（池扩展 + 必定技 + Reroll 补发） ----------------

        // 自定义定义诊断去重（定义库里的同一件坏件不重复刷屏）
        private static readonly HashSet<string> s_loggedCustomDiagnostics = new HashSet<string>(StringComparer.Ordinal);
        // 12a：已入池的自定义技能 id（定义库加载点刷新）。施放侧用它避开「按槽位拼 id 猜计划」把自定义技错映成基线技。
        private static readonly HashSet<string> s_customSkillIds = new HashSet<string>(StringComparer.Ordinal);
        // lbag-I：本会话「来源 = 内置基库」的 skill_id 集合（定义库加载点与 s_customSkillIds 同批 Clear/填充）。
        // 唯一用途：施放前的世界注册表闸判「可否豁免」——快照 custom_skills.json **恒不含内置 id**（刻意设计，
        // 见 SkillRegistrySync.FilterDefsBySnapshot 上方口径），不豁免则任何带自定义技能的世界里内置整库 RegistryMissing。
        // 构建口径 = 内置库全部 id **减去**用户库 id（同名用户胜 ⇒ 该 id 来源判用户，继续受注册表闸约束）。
        private static readonly HashSet<string> s_builtinSkillIds = new HashSet<string>(StringComparer.Ordinal);
        // B3（spec §6.4 / §9 B3）：授予池只读视图的定义快照（skill_id → 合并后的定义，Ordinal，首份胜）。
        // 与 s_customSkillIds / s_builtinSkillIds 同一个定义库加载点同批清填（刷新点唯一）；空 = 尚未加载 / 加载失败。
        private static readonly Dictionary<string, SkillDefV3> s_defsById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
        // 12b1：skill_id → 当前定义哈希（定义库加载点刷新；读档时与存档哈希对照，判定「定义缺失/已更新」）
        private static readonly Dictionary<string, string> s_customHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        // 12b2 G5：Resolve 已审计过「定义缺失」的 skill_id（HUD 每帧都 Resolve，去重先于拼串；加载点刷新时清空）
        private static readonly HashSet<string> s_auditedMissingResolveDefs = new HashSet<string>(StringComparer.Ordinal);
        // 波 0 · S3（规格 §8.3 / m3）：退役断代审计去重键（武魂 + skill_id + 名字；同一条旧档残留在每次会话只报一次）
        private static readonly HashSet<string> s_auditedRetiredWuhunRefs = new HashSet<string>(StringComparer.Ordinal);
        private static bool s_customPoolLogged;
        // 波 0 · S2：内置基库合并层「用户覆盖内置」一次性告警（规格 §3.4「允许覆盖，但留痕」；反复加载不刷屏）
        private static bool s_baselineOverrideLogged;
        // v3.2 第 3 步：额度闸 fail-open 日志去重（同 s_auditedMissingResolveDefs 口径：理论不可达路径防高频刷屏）
        private static readonly HashSet<string> s_auditedBudgetFailOpenIds = new HashSet<string>(StringComparer.Ordinal);
        // 单 A · 额度闸退役（2026-12-07 方案定案 #9）：超额度审计去重（同 s_auditedBudgetFailOpenIds 口径 ——
        // 施放是高频路径，同 skill_id 只报一次，防刷屏）。本集合只用于留痕「哪些技超了额度」，不影响施放结果。
        // 权威通知：dd-backlog/skill-rewrite/deprecation-notice-budget-gate.md。
        private static readonly HashSet<string> s_auditedBudgetOverIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 12a：把选中的池条目写成魂技记录（必定技/招牌/随机/Reroll 补发四条路径共用，防多处各写一套）。
        /// 词缀变异/序号/槽位的口径与旧 GrantFromRing 逐字一致（505 基线零变化）。
        /// </summary>
        private static LearnedSkill ApplyGrant(SoulState soul, List<LearnedSkill> learned, SkillGrantEntry def, string affixCsv, int ringYear)
        {
            if (soul == null || learned == null || def == null) return null;
            string affixName = Affix.Display(affixCsv);
            // 词缀决定魂技变异：元素词缀（烈焰/冰霜/雷电/剧毒）→ 技能带对应元素，
            // 名字也变成「烈焰·剑气斩」这种；没有元素词缀则用第一个词缀做前缀。
            string element = Affix.ElementOf(affixCsv);
            string prefix;
            if (element.Length > 0) prefix = Affix.ElementName(element) + "·";
            else prefix = affixName.Length > 0 ? affixName.Split('·')[0] + "·" : "";

            var skill = new LearnedSkill();
            skill.WuhunId = def.WuhunId;
            skill.SkillId = def.SkillId;
            skill.Type = def.Type;
            skill.Name = def.Name;
            skill.Prefix = prefix;
            skill.Element = element;
            skill.AffixCount = Mathf.Max(1, Affix.FromCsv(affixCsv).Count);
            skill.RingYear = Mathf.Max(0, ringYear);
            // 12b1：自定义技带定义引用哈希落盘（基线为空 ⇒ 存档文本与 12a 逐字节相同）
            skill.DefHash = def.DefHash ?? "";
            // 序号 = 获得顺序（第X魂技），和按键位置(Slot)分开。口径单源（SkillSlotRules.NextOrder = 已有序号 max+1）：
            // 禁本地再写一份 max 循环（单4 回炉：这里原本就是那份额外拷贝）
            skill.Order = SkillSlotRules.NextOrder(OrdersOf(learned));
            // 主动/被动都占一个魂技位（1..9），被动不占按键但同样计数；第 7 位保留给武魂真身
            int slot = SkillSlotRules.FirstFreeNormalSlot(s => SlotUsed(learned, s));
            if (slot <= 0) return null;
            skill.Slot = slot;
            learned.Add(skill);
            soul.LearnedSkills = SaveLearned(learned);
            soul.RefreshPassiveBonus();
            return skill;
        }

        // 12a：基线池（List<SkillDef>，Unity 侧）+ 自定义条目 → 纯核心池条目。
        // 基线在前、自定义追加在后：招牌扫描（池内第一个 CsvSlot==1）与均匀拨号下标（=池内位置）都不变。
        private static List<SkillGrantEntry> BuildGrantEntries(List<SkillDef> pool, List<SkillGrantEntry> custom)
        {
            var entries = new List<SkillGrantEntry>();
            if (pool != null)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d == null) continue;
                    // 基线条目取获取四字段缺省：MinRing=1 / FixedRing=0 / Weight=1 / MinYear=0（505 基线零变化的前提）
                    entries.Add(SkillGrantEntry.FromFields(d.SkillId, d.WuhunId, d.Type, d.School, d.Name, d.CsvSlot, 1, 0, 1f, 0));
                }
            }
            if (custom != null) entries.AddRange(custom);
            return entries;
        }

        // 12a：池内「必定技」的 skillId 集合（招牌名额判定用：必定技占掉的主动不算招牌兼现）
        private static List<string> FixedSkillIds(List<SkillGrantEntry> entries)
        {
            var ids = new List<string>();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e != null && e.FixedRing >= 1) ids.Add(e.SkillId ?? "");
            }
            return ids;
        }

        // 12a：已学主动的 skillId 列表（招牌欠不欠的输入）
        private static List<string> ActiveSkillIdsOf(List<LearnedSkill> learned)
        {
            var ids = new List<string>();
            if (learned == null) return ids;
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] != null && string.Equals(learned[i].Type, SkillIdFormat.TypeActive, StringComparison.Ordinal)) ids.Add(learned[i].SkillId ?? "");
            }
            return ids;
        }

        // 12a 池扩展：本地定义库 → 目标 wuhun_id 的抽签条目。
        // 12b1：只做“按武魂取”，真正的加载在 LoadCustomDefinitions（定义库加载点唯一）。
        private static List<SkillGrantEntry> CustomEntriesOf(string wuhunId)
        {
            if (string.IsNullOrEmpty(wuhunId)) return new List<SkillGrantEntry>();
            var built = LoadCustomDefinitions();
            // 机制补齐波批 2 · B2-2：池装配的唯一展开点（own 分支收原件 + shared 分支按 shared_for 展开成宿主武魂副本）。
            // 本函数只做「按武魂取」；任何按 WuhunId 的逐条过滤/哨兵排除都归 EntriesForWuhun（禁在宿主写第二份）。
            var mine = SkillCustomGrantRegistry.EntriesForWuhun(wuhunId, built.Entries);
            // 被动入池波 S2：效果型被动的抽签条目也进抽签池（与壳行同位置、同一条装配点）。
            // 同样**不**并进 built.Entries：那个集合会填 s_customSkillIds，被动一旦被当成主动，
            // 「定义失踪审计 / 精确计划查询 / 额度闸」三处就会刷假告警（与壳行同理由，见上）。
            // 按精确 wuhun_id 收：被动不支持共享哨兵（lint 红 shared_wuhun_requires_active）。
            SkillCustomGrantRegistry.CopyPassiveEntriesFor(wuhunId, built.PassiveEntries, mine);
            // D26（2026-12-17）：仅设计者自己能拿到带 owner 的自定义定义；owner 空的老定义照旧全服共享；
            // 本机身份取不到时 fail-closed（只放行 owner 空）。只裁剪抽签池条目，不动定义本体（已学会的照旧能放）。
            return SkillOwnerGrantRules.FilterForOwner(mine, SkillOwnerIdentity.LocalOwnerId());
        }

        /// <summary>
        /// 12b1：定义库加载点（唯一）——抽签池条目 + 执行计划 + 会话内 id/哈希集合四处同源刷新。
        /// 为何读档链也要跑：12a 只在授予/补发时填充 <c>s_customSkillIds</c>，读档首启未授予时集合为空，
        /// 已学自定义技会被当成基线技按槽位猜计划（gate-12a 缺口 G-1）。
        /// 现取不缓存：工坊刚保存的定义，下一环就该能抽到、且能放出来（吸收/洗练是低频事件，代价可忽略）；
        /// 坏件诊断按文案去重（N1：不静默消失，也不刷屏）。
        /// </summary>
        private static SkillCustomRegistryResult LoadCustomDefinitions()
        {
            var result = new SkillCustomRegistryResult();
            // 12b2：先确保基线目录已建（显示条目要登记到 Catalog 实例上；
            // NormalizeLearned 读档链比任何授予都早，不先 EnsureLoaded 会把登记落进 Catalog.Empty 而丢失）
            EnsureLoaded();
            try
            {
                // 波 0 · S2（规格 §3.3 / §4.1）：定义库三层装配，**顺序铁律**不可反：
                //   ① 用户库（可写）→ ② 快照过滤（**只作用于用户库**）→ ③ 与内置基库合并（同名用户胜，原位替换）→ Build。
                // 为什么快照过滤必须在合并前：`FilterDefsBySnapshot` 的判据是 `snapshot.Contains(skill_id)`
                // （`SkillRegistryPlayRules`），而服务器注册表快照**只含用户投稿 id、恒不含内置 id** ⇒ 若放到合并之后，
                // 联机时会把内置 122 条整批抹掉（单机正常、一联机技能全没，最难排查的一类回归）。
                // 源码锁 G2 把「FilterDefsBySnapshot 行号 < Merge 行号」写死在 `LoadCustomDefinitions` 体内。
                // B7（D10 / spec §7.2）：定义来源按角色分支——客机只读服务器只读缓存（完全不读本地用户库文件）；
                // 单人/服务器进程仍读本地库（现状不变）。本地库只在客机「保存到本地」时被写、只在自己当单机/房主时被读。
                bool clientRole = ZNet.instance != null && !ZNet.instance.IsServer();
                var userDefs = clientRole
                    ? SkillRegistryPlayRules.ClientCacheDefinitions(SkillRegistrySyncRuntime.ClientCache.Definitions)
                    : SkillForgeLibraryStore.LoadAll();
                // v3.2 第 6 步：空册/快照禁获取（§7.1）——联机时本地定义库以服务器注册表为准，
                // 快照外的本地作品不参与获取（文件保留只读、单机可用）。快照 null（单机/未同步）= 本地库权威，原样入池。
                // 与 13a「空册不覆盖」是两条并排规则：不覆盖保文件，本过滤保玩法（纯规则见 SkillRegistryPlayRules）。
                userDefs = SkillRegistryPlayRules.FilterDefsBySnapshot(userDefs, SkillRegistrySyncRuntime.PlayableSnapshot);
                // 2026-12-07 片 1′ §8 P0-1 修正 2 第二半：**合并前**对用户库逐条过「用户库口径」lint
                // （治理档阈值 + 基线形态红 + 剥后缀变体形态红），红件拒收、不入合并池。
                // 为何必须在合并前：合并层「同名用户胜 + 原位替换」——一条冒牌 `W01_A01a` 会顶掉随包内置同 id 真技能；
                // Build 看不到这一面（它的选项不开变体旗标，开了会把内置 1082 条全拒载），按 id 给豁免集又会连冒牌货一起豁免。
                // 为何这不会误杀内置库：本预检只吃 `userDefs`（内置库路径一个字节不动），且 Build 的 lint 门与
                // 本层选项同源同值 ⇒ 非 id 面的红件本来也会被 Build 拒收，这里只是提前到合并前并并入同一条日志。
                var admissionRejections = new List<SkillUserLibraryAdmission.Rejection>();
                userDefs = SkillUserLibraryAdmission.RejectLintRed(userDefs, admissionRejections);
                if (admissionRejections.Count > 0)
                {
                    for (int i = 0; i < admissionRejections.Count; i++)
                    {
                        var rejection = admissionRejections[i];
                        // 去重口径沿用 s_loggedCustomDiagnostics（同一件坏件不重复刷屏）；改好/删掉后不再出现。
                        if (!s_loggedCustomDiagnostics.Add("admit|" + rejection.SkillId + "|" + rejection.Code)) continue;
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[Skills] 用户库定义未准入（合并前拒收）：" + rejection.SkillId
                                + " " + rejection.ReasonZh);
                        }
                    }
                }
                // 波 0 · S2（规格 D2）：内置基库（只读、随包、已过两道 lint 准入）+ 用户库合并。
                // 同名 skill_id **用户胜**且**原位替换**（保内置声明顺序）；这条裁决必须在合并层做，不能交给 Build 的
                // seenIds（内置在前 first-wins ⇒ 内置胜 + 每条被覆盖的用户定义各刷一条重复诊断）。
                // overriddenBuiltin = 被用户覆盖掉的内置条数（仅用于一次性留痕，不影响池内条目）。
                int overriddenBuiltin;
                // lbag-I：内置库只取这**一次**（深拷贝）——同一份结果既给合并层，也给下面的「内置来源集合」。
                // 禁为集合再 LoadAll 一次：每次都是整库 JSON 往返（P7 挂账热点），施放路径更是明令禁止。
                var builtinDefs = SkillBaselineLibrary.LoadAll();
                var defs = SkillBaselineMerge.Merge(builtinDefs, userDefs, out overriddenBuiltin);
                if (overriddenBuiltin > 0 && !s_baselineOverrideLogged)
                {
                    s_baselineOverrideLogged = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[Skills] 用户库覆盖了 " + overriddenBuiltin
                            + " 条内置技能定义（同名用户胜，合并层原位替换；联机时服务器注册表无该 id ⇒ 客机按快照回落内置版本）");
                    }
                }
                if (defs == null || defs.Count == 0)
                {
                    // O-2：定义库空（内置库空占位 + 用户库空/快照全滤）也要清，不残留上一轮的 id / 哈希 / 计划 / 显示条目
                    // lbag-I：内置来源集合与 s_customSkillIds 同链清（跨档不得留上一轮的豁免面）
                    s_customSkillIds.Clear();
                    s_builtinSkillIds.Clear();
                    s_defsById.Clear();   // B3：定义库空 ⇒ 视图定义快照同链清（不得留上一轮定义）
                    s_customHashes.Clear();
                    s_auditedMissingResolveDefs.Clear();
                    SkillPrimitiveRunner.ClearAdditionalPlans();
                    SkillTrueBodyVariantRegistry.Clear();
                    SkillEmpowerPayloadRegistry.Clear();   // W2b-5a：赋能载荷旁表同链清空（同上）
                    SkillTogglePayloadRegistry.Clear();   // G45/G27-C1：关闭载荷旁表同链清空（同上）
                    SkillToggleFinisherRegistry.Clear();   // P2 小机制片 B：开关期处决窗口旁表同链清空（同上）
                    // 探针波 A：清场前逐条留退出原因（只记账，不摘状态/不碰增益），随后原样清表
                    SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);
                    SkillToggleRuntime.ClearAll();   // G45/G27-C1：定义库空了 ⇒ 开关态不得攥着旧定义继续挂账
                    // 片 4c-3（A-new-3 / C 级七审②）：域活性账本**同链 bare-clear**（只清表、不逐条跑清理链）。
                    // 平价口径照搬 v3（NoteAllActiveExits + ClearAll）：域稍后随场景/池重建 OnDestroy 时
                    // Exit 返 false ⇒ 分技清理跳过；Empower.ClearAll + 计划作废覆盖大部分 ⇒ 残留有界。
                    // 施工者勿在此补逐条清理（与 OnDestroy 的清理链双跑）。
                    SkillZoneActivityRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);
                    SkillZoneActivityRuntime.ClearAll();
                    SkillEmpowerRuntime.ClearAll();   // W2b-5a：定义库空了 ⇒ 账本里的旧条目攥着旧计划，一并作废
                    SkillSwingTriggerRuntime.ClearAll();   // S5b：挥砍触发窗口同链作废
                    SkillReactiveRuntime.ClearAll();   // B6-b：受击投送计划同源（旧计划攥着旧定义，必须随库作废）
                    SkillVariantElementRegistry.Clear();   // P2-9：随机元素候选集同链清（旧定义的元素表不得跨轮生效）
                    PassiveRuntime.ClearCustomDefRows();    // S2：效果型被动行同链摘（行表不得留上一轮的被动）
                    Catalog.RegisterCustomDefs(null);
                    // 2026-12-07 换皮片 2′（§8 P0-5）：库空 ⇒ 显式音效登记也同链清（不得留上一轮已删定义的覆盖）
                    SkillSounds.ClearSkillIdOverrides();
                    return result;
                }
                // B3（spec §6.4 / §9 B3）：授予池只读视图的定义快照（一屏一次，不按行重读盘）。
                // 填点与 s_customSkillIds / s_builtinSkillIds 同批（定义库加载点唯一）；先清后填，首份胜（与 Build 的 seenIds 同口径）。
                s_defsById.Clear();
                for (int i = 0; i < defs.Count; i++)
                {
                    SkillDefV3 snapDef = defs[i];
                    if (snapDef == null || string.IsNullOrEmpty(snapDef.SkillId)) continue;
                    if (!s_defsById.ContainsKey(snapDef.SkillId)) s_defsById[snapDef.SkillId] = snapDef;
                }
                var built = SkillCustomGrantRegistry.Build(defs);
                // G41 层 2（12 单 d 片）：同一批 defs 注册真身态变体旁表（全量重建；合成/编译失败诊断并入
                // built.Diagnostics 统一打日志，不静默）——与 RegisterAdditionalPlans 同源同批（schema §2.4）。
                // P2-3：注册面 = 池接受面——由 built.Plans（Build 8 道门之后）的 SkillId 重建集合传入，
                // enabled=false/manual/lint 红/重复等被拒定义不得劫持旁表（重复口径与池同为「保留第一份」）。
                var acceptedSkillIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < built.Plans.Count; i++)
                {
                    var p = built.Plans[i];
                    if (p != null && !string.IsNullOrEmpty(p.SkillId)) acceptedSkillIds.Add(p.SkillId);
                }
                // 被动入池波 S2：效果型被动的合成行进被动行表（与壳行**同点、同批**：两者都是「加载期合成 → 行表」）。
                // 为何必须紧贴壳行：壳行与效果行共享同一张行表与同一套重放机制，分开注册就会出现
                // 「CSV 重建时一张重放、另一张被静默抹掉」的半启动态。空表也要调：它是全量重建入口（兼清上一轮）。
                PassiveRuntime.RegisterCustomDefRows(built.PassiveRows);
                SkillTrueBodyVariantRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);
                // W2b-5a / B4（G29 赋能状态机）：同一批 defs 注册 empower.attack_payload 旁表（全量重建，与变体/空放/段
                // 三张旁表**同批同口径**：同一 acceptedSkillIds 过滤 + 失败诊断并入 built.Diagnostics 统一打日志）。
                // 四张表都是「加载期合成 + 施放期一次查询」，任一张偏离池接受面就会让被拒定义仍能换个载荷/参数/赋能。
                SkillEmpowerPayloadRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);
                // G45 / G27-C1：同一批 defs 注册 toggle.off_payloads 旁表（全量重建；同 acceptedSkillIds 过滤 +
                // 失败诊断并入 built.Diagnostics）—— 与变体/空放/段/赋能四张旁表同批同口径。
                SkillTogglePayloadRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);
                // P2 小机制片 B：同一批 defs 注册「开关期处决窗口」旁表（toggle ∧ finisher_window 都启用的定义；
                // 全量重建 + acceptedSkillIds 过滤，与上述五张旁表同批同口径）。
                // 为何同批：开关态账本只存 (owner, skillId)，斩杀参数不随状态走 —— 命中时要按 skillId 回查，
                // 旁表一旦滞后于定义重载，旧窗口就会继续抖旧倍率/旧阈值。
                SkillToggleFinisherRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);
                // P2 波 · 片 1b · P2-9（随机元素）：同一批 defs 注册候选元素旁表（全量重建，与上述五张旁表**同批同口径**：
                // 同一 acceptedSkillIds 过滤 + 失败诊断并入 built.Diagnostics）。为何必须同批：候选集 = 「同组兄弟的
                // 元素类型」，它只能从**本轮的池接受面**算 —— 分开注册就会出现「已删/已禁用的兄弟仍被抽到」。
                SkillVariantElementRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);
                for (int i = 0; i < built.Diagnostics.Count; i++) LogCustomDiagnostic(built.Diagnostics[i]);

                s_customSkillIds.Clear();
                s_builtinSkillIds.Clear();   // lbag-I：与 s_customSkillIds 同批 Clear（下面同一点填充，禁跨档泄漏）
                s_customHashes.Clear();
                s_auditedMissingResolveDefs.Clear();
                for (int i = 0; i < built.Entries.Count; i++)
                {
                    var e = built.Entries[i];
                    if (e == null || string.IsNullOrEmpty(e.SkillId)) continue;
                    s_customSkillIds.Add(e.SkillId);
                    if (!string.IsNullOrEmpty(e.DefHash)) s_customHashes[e.SkillId] = e.DefHash;
                }
                // lbag-I：内置来源集合 = 内置库全部 id **减去**用户库 id（减法是「来源 = 用户」的唯一裁决，
                // 与合并层原位替换 / SkillDefinitionLookupRules.Prefer 同口径：被用户覆盖的 id 必须继续受注册表闸约束）。
                // 这里的 userDefs 是**已过快照过滤**的那一份 = 合并层真正吃的那一份：客机联机时快照外的本地覆盖会被整条滤掉、
                // 合并层实际回落内置版本 ⇒ 该 id 来源确实是内置（豁免成立，与上方「客机按快照回落内置版本」日志同口径）。
                s_builtinSkillIds.UnionWith(SkillRegistryPlayRules.BuiltinSourceIds(builtinDefs, userDefs));

                // G1：同一批降型行注册成执行计划（不清基线表；撞名/编译失败由 RegisterAdditionalPlans 出诊断）
                // M8-12c（P1-1）：extras 与 rows 同序传入——G44 slot_replace 等 17 列之外字段随授予计划进运行时
                SkillPrimitiveRunner.RegisterAdditionalPlans(built.Plans, built.Extras);
                // 12b2 G5：同一批定义登记为显示来源（角色页/HUD/施放报错的名字、流派、描述、冷却、耗魂全取定义库）
                Catalog.RegisterCustomDefs(built.DisplayDefs);

                // ---- 2026-12-07 换皮片 2′（§片 2.3 + §8 P0-4 / P0-5）：用户库定义的音效在**本地**生效 ----
                // 为何必须补：`def.sound_key / volume / pitch` 此前只有队友端读（SkillCoopSyncRules.Build），
                // 本地施放走 `SkillSounds.Resolve` → `skill_presentation.csv` 按 id 查表；`dd_custom_*` 在表现表里
                // 没有行 ⇒ 自定义技一律静音。此处在「定义库 → 音效登记簿」之间搭一座桥。
                // 为何在合并 + 冒牌 id 预检 + Build 之后：被准入层拒收的 def（基线/变体形态 id）不得注册音效——
                // 否则一条冒牌 `W01_A01a` 会给**内置真技能**挂上玩家自定义音效（等于用音效把内置音效裁决撬开一个口）。
                // 为何只走 userDefs 而不是合并后的 defs：内置库 1082 条音效的真源是表现表（2026-12-24 器武魂音效修复后
                // 内置技能已能按候选键命中表现表音效），拿内置 def 的 sound_key 去覆盖表就是第二次裁决——本片不碰。
                // 每轮先清旧登记：定义库是全量重载，已删/改名的 id 不得把上一轮音效赖在表里（P0-5）。
                SkillSounds.ClearSkillIdOverrides();
                for (int i = 0; i < userDefs.Count; i++)
                {
                    var userDef = userDefs[i];
                    if (userDef == null || string.IsNullOrEmpty(userDef.SkillId)) continue;
                    // 2026-12-07 换皮片 2′ 补审 P1-5（存量冒牌件后门）：准入层对 `enabled=false` 的定义**整条放行**
                    // （RejectLintRed 的「服主有意停用」分支），于是片 1′ 之前落盘的「enabled=false + id=W01_A01a」存量件会走
                    // 到此处：合并层「同名用户胜」顶掉内置真技 → Build 因 disabled 跳过（内置技从池里消失）→ 而本循环仍
                    // 给它注册音效 ⇒ 这条冒牌 id 拿着一把「内置真技的音效」的钥匙。故对 id 形态再加一道闸：基线形态
                    // （W01_A01）与基线变体形态（W01_A01a）一律不注册。判据单源 = SkillUserLibraryAdmission.IsBaselineIdShape
                    // （与两道 id 形态红卡同源；本层不动准入层口径，只在本消费点多一道自己的闸）。
                    if (SkillUserLibraryAdmission.IsBaselineIdShape(userDef.SkillId)) continue;
                    // 空 sound_key 由登记簿统一拒收（§8 P0-4：Parse("") 会注册成「显式静音」把默认音效打死）
                    SkillSounds.RegisterSkillIdOverride(userDef.SkillId, userDef.SoundKey, userDef.Volume, userDef.Pitch);
                }

                if (!s_customPoolLogged)
                {
                    s_customPoolLogged = true;
                    if (DouluoPlugin.Log != null)
                    {
                        // P-07（清理批 3A）：拒收三层口径互不混用，本行只补第三层且仅非 0 时输出（无拒收该段不出现）：
                        //   ① built.SkippedCount = 入池跳过（本行「拒收 N 条」即它，SkillCatalog 入池构建拒绝）；
                        //   ② admissionRejections = 用户库 lint 准入（合并前，上方逐条 Warning「未准入」）；
                        //   ③ SkillForgeLibraryStore.LastRejectCount = legacy 旧格式拒收门（SkillForgeLibraryFile.TryLoad 内拒收；
                        //      userDefs = LoadAll() 在本方法前部已触发 EnsureLoaded ⇒ 此处读到的是本轮真值）。
                        int legacyRejected = SkillForgeLibraryStore.LastRejectCount;
                        DouluoPlugin.Log.LogInfo("[Skills] 12a 自定义定义入池 " + built.Entries.Count + " 条／拒收 "
                            + built.SkippedCount + " 条／仅直授 " + built.ManualCount + " 条（lint 黄 "
                            + built.YellowCount + "；合并后定义库共 " + defs.Count + " 条（用户库 " + userDefs.Count
                            + " 条，其中覆盖内置 " + overriddenBuiltin + " 条）"
                            + (legacyRejected > 0 ? "／legacy 旧格式拒收 " + legacyRejected + " 条" : ""));
                    }
                }
                return built;
            }
            catch (Exception e)
            {
                // 定义库读失败不能连基线抽签一起砸（回落纯基线池 = 旧行为）
                // 观察 G（gate-12b1）：异常路径也不得留上一轮的集合/哈希/计划/显示条目，与 O-2 同口径清三件 + 显示表
                s_customSkillIds.Clear();
                s_builtinSkillIds.Clear();   // lbag-I：内置来源集合同链清（异常回落不得留上一轮豁免面）
                s_defsById.Clear();   // B3：异常回落同链清（不得留上一轮定义快照）
                s_customHashes.Clear();
                s_auditedMissingResolveDefs.Clear();
                SkillPrimitiveRunner.ClearAdditionalPlans();
                SkillTrueBodyVariantRegistry.Clear();
                SkillEmpowerPayloadRegistry.Clear();   // W2b-5a：赋能载荷旁表同链清空（异常回落不得留上一轮计划）
                SkillTogglePayloadRegistry.Clear();   // G45/G27-C1：关闭载荷旁表同链清空（异常回落不得留上一轮计划）
                SkillToggleFinisherRegistry.Clear();   // P2 小机制片 B：开关期处决窗口旁表同链清空（异常回落不得留上一轮窗口）
                // 探针波 A：清场前逐条留退出原因（只记账，不摘状态/不碰增益），随后原样清表
                SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);
                SkillToggleRuntime.ClearAll();   // 旧定义的计划已作废 ⇒ 开关态不得带旧增益/旧载荷继续存活
                // 片 4c-3：域活性账本同链 bare-clear（与上面两条同口径，见定义库空分支的说明）
                SkillZoneActivityRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);
                SkillZoneActivityRuntime.ClearAll();
                SkillEmpowerRuntime.ClearAll();   // W2b-5a：旧定义的计划已作废 ⇒ 账本旧条目不得带旧载荷继续赋能
                SkillSwingTriggerRuntime.ClearAll();   // S5b：挥砍触发窗口同链作废
                SkillReactiveRuntime.ClearAll();   // B6-b：受击投送计划同源（旧定义作废 ⇒ 旧受击窗不得继续投旧载荷）
                PassiveRuntime.ClearCustomDefRows();    // S2：效果型被动行同链摘除（异常回落不得留上一轮被动）
                Catalog.RegisterCustomDefs(null);
                // 2026-12-07 换皮片 2′（§8 P0-5）：异常回落同样清显式音效登记（旧定义可能已不存在）
                SkillSounds.ClearSkillIdOverrides();
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] 自定义定义入池失败，回落基线池：" + e.Message);
                return result;
            }
        }

        /// <summary>
        /// 13b1：强制重载定义库集合并重建消费面（抽签池条目 / 执行计划 / 会话内 id 与哈希 / 显示条目）。
        /// 用途：客户端定义同步把服务器定义写回本地定义库后，让新技能**本会话**就能抽到、放到、显示正确
        /// （否则 <c>SkillForgeLibraryStore</c> 的一次性缓存会让它拖到下次重启）。
        /// 调用方先得自己把磁盘文件换好（<see cref="SkillForgeLibraryStore.Reload"/>），本入口只负责消费面刷新；
        /// 任何异常都在内部收口，绝不断同步/游戏主循环。
        /// </summary>
        public static void ReloadCustomDefinitions()
        {
            try
            {
                LoadCustomDefinitions();
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] 定义库重载失败（保留上一轮消费面）：" + e.Message);
            }
        }

        private static void LogCustomDiagnostic(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!s_loggedCustomDiagnostics.Add(message)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] " + message);
        }

        /// <summary>
        /// 洗练（保留环）后的**真身授槽自愈**入口——2026-12-08 尘拍板：洗练终态 = 普通武魂技能 0 条，
        /// 12 单 D1 补发（<see cref="SupplementAfterReroll"/>）已取消接线，洗练后只剩这一件真身相关动作。
        /// 为何保留真身：真身是 slot7 的固定标记条目（<see cref="SkillSlotRules.TrueBodyType"/>，
        /// SkillId/Type 均为常量，**不落四表 CSV 池**），属「环/形态机制」而非武魂技能——
        /// ≥7 环角色洗练后仍可开真身，不违背「武魂技能 0 条」口径。
        /// 返回本次新建/订正的条目数（0 = 无动作，含未达 7 环 / 满位 / MaxSlots&lt;7）。
        /// </summary>
        public static int EnsureTrueBodyAfterReroll(SoulState soul)
        {
            if (soul == null) return 0;
            try
            {
                var healed = EnsureTrueBody(soul);
                return healed != null ? 1 : 0;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] EnsureTrueBody failed after reroll: " + e.Message); return 0; }
        }

        /// <summary>
        /// 12 单 a 片 D1 拍板的补发链——**自 2026-12-08 尘拍板（洗练终态 = 普通武魂技能 0 条）起已无生产调用方**：
        /// Reroll 改接 <see cref="EnsureTrueBodyAfterReroll"/>，其余换魂路径（dd_setsoul / dd_clearsoul）全清、本就不调。
        /// 保留为规则载体（片 4 路径 A 先例：留方法与载体、只撤分派调用）：Core <see cref="SkillGrantRules.PlanRerollSupplement"/>
        /// 是「必定技 + 招牌确定性补发」的唯一实现，与其回归锁（变体组互斥 / min_year / 同名不同 id）成链；
        /// 将来若有玩法需要“环补发”，接线点就是这里。**禁止重新接回 Reroll**（负锁见 tests/SoulResetRoutingLockTests.cs）。
        /// 返回值语义不变：补发条数（0 = 无补发，含 9 位满）。
        /// </summary>
        public static int SupplementAfterReroll(SoulState soul)
        {
            EnsureLoaded();
            if (soul == null || !soul.IsAwakened || soul.IsReadOnly) return 0;
            List<SkillDef> pool = PoolOf(soul.SoulId);
            var custom = CustomEntriesOf(soul.SoulId);
            if ((pool == null || pool.Count == 0) && custom.Count == 0) return 0;

            var learned = ParseLearned(soul.LearnedSkills);
            int freeSlots = SkillSlotRules.MaxSlots - learned.Count;
            if (freeSlots <= 0)
            {
                // D4：9 位满不挤占，照记审计
                AuditWarn("[Grant] Reroll 补发跳过：魂技位已满 " + learned.Count + "/" + SkillSlotRules.MaxSlots + "：wuhun=" + soul.SoulId);
                return 0;
            }

            var entries = BuildGrantEntries(pool, custom);
            // 已学过滤（12b2 观察 B）：与主授予池同一套 id 优先判定（单源 BuildLearnedKeys/IsLearnedEntry）
            var learnedKeys = BuildLearnedKeys(learned);
            var isLearned = new Func<SkillGrantEntry, bool>(d => IsLearnedEntry(learnedKeys, d));
            // 批 2 · B2-1：补发也吃组互斥（与授予同一派生）：必定技先收但占组，同组招牌在计划内被挡（T6）
            var blockedGroups = SkillGrantRules.BlockedGroupsOf(entries, learnedKeys);
            // #6（12b1）：同名不同 id 两条都补发，但必须把重名提醒带出来（不静默）
            var supplementDiagnostics = new List<string>();
            var plan = SkillGrantRules.PlanRerollSupplement(
                entries, soul.RingsAbsorbed, freeSlots, isLearned, ActiveSkillIdsOf(learned), FixedSkillIds(entries),
                supplementDiagnostics, delegate (int ringOrder) { return RingYearAt(soul, ringOrder); }, blockedGroups);
            for (int i = 0; i < supplementDiagnostics.Count; i++)
            {
                LogCustomDiagnostic("[Reroll] " + supplementDiagnostics[i]);
            }

            int granted = 0;
            for (int i = 0; i < plan.Count; i++)
            {
                var entry = plan[i];
                // 必定技按「它挂的那个环」的年分补 RingYear；招牌（fixed_ring=0）无环可归，记 0（旧存档口径）
                int year = entry.FixedRing >= 1 ? RingYearAt(soul, entry.FixedRing) : 0;
                var skill = ApplyGrant(soul, learned, entry, "", year);
                if (skill == null) break;
                granted++;
                Audit("[Grant] Reroll 补发：「" + skill.DisplayName + "」fixed_ring=" + entry.FixedRing
                    + " order=" + skill.Order + " slot=" + skill.Slot + " wuhun=" + soul.SoulId);
            }
            // 单4 §5.1 洗练后自愈：洗练=换武魂且清空魂技，7 环档在此把真身收回 slot7。
            // 自愈带壳（同 GrantFromRing 壳的 try/catch 口径）：自愈异常不得打断洗练补发结果——返回已补发的技能数。
            // 告警在 catch 内直调 LogWarning（Gate b 只认直接日志调用，catch 内不能包 AuditWarn——见本文件 :3508 同口径）；
            // 非 catch 路径仍走 AuditWarn（= LogWarning + null 守卫）。
            try { EnsureTrueBody(soul); }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] EnsureTrueBody failed after reroll: " + e.Message); }
            return granted;
        }

        // 12a/12b1：该已学技能是否来自自定义定义库（施放侧只认精确 id 计划，不用槽位猜）
        private static bool IsCustomGrantSkill(LearnedSkill skill)
        {
            if (skill == null) return false;
            // 判定已收口到 Core（SkillDefRefRules）：id 在会话集合里，或存档带定义哈希（定义可能已删）都算自定义
            return SkillDefRefRules.LooksCustom(skill.SkillId, skill.DefHash, s_customSkillIds);
        }

        // lbag-I：该 skill_id 的**来源**是否内置基库——只查会话集合（集合由定义库加载点与 s_customSkillIds 同批填充），
        // 是一条纯查表，不做第二套判据（来源裁决在 Core `SkillRegistryPlayRules.BuiltinSourceIds`）。
        // 刻意不复用 SkillDefinitionLookup.FindWithSource：那个每次调用都 LoadAll() 深拷贝整库（P7 挂账热点），
        // 放到施放路径按次调用等于每放一个技能就把内置库反序列化一遍。
        private static bool IsBuiltinSkillId(string skillId)
        {
            return !string.IsNullOrEmpty(skillId) && s_builtinSkillIds.Contains(skillId);
        }

        // 12b1：读档时校验自定义技的定义引用（缺失 → 回落占位 + 审计；内容已改 → 审计提示）
        private static void AuditCustomDefinitionRef(LearnedSkill skill)
        {
            if (skill == null) return;
            string current = null;
            bool present = !string.IsNullOrEmpty(skill.SkillId) && s_customHashes.TryGetValue(skill.SkillId, out current);
            var status = SkillDefRefRules.Classify(skill.DefHash, present ? current : null);
            if (status == SkillDefRefStatus.Missing)
            {
                AuditWarn("[Skills] 读档：自定义魂技「" + (skill.Name ?? "") + "」（skill_id=" + (skill.SkillId ?? "")
                    + "）的定义已不在定义库，回落为占位（放不出来）；请恢复该定义或重新获得魂技");
            }
            else if (status == SkillDefRefStatus.Updated)
            {
                Audit("[Skills] 读档：自定义魂技「" + (skill.Name ?? "") + "」（skill_id=" + (skill.SkillId ?? "")
                    + "）的定义内容已更新（存档哈希 " + ShortHash(skill.DefHash) + " → 当前 " + ShortHash(current)
                    + "），按当前定义生效");
            }
        }

        /// <summary>
        /// 波 0 · S3（规格 §8.3 / m3 订正判据）+ 兽落库前置片：老档已学「已退役武魂 CSV 技」的断代审计
        /// （一次性，不静默）。退役集合 = 器 19 + 兽 28（`SkillBaselineRetirementRules.RetiredWuhunIds`），
        /// 本审计按集合判据自动覆盖两侧，故文案不复述「器武魂」——否则兽武魂老档会看到错误归因。
        /// 为什么必须单独一支：既有 Missing 审计的判据是**自定义**维度（`SkillDefRefRules.LooksCustom` = 带
        /// def_hash 或在会话自定义集合），退役 CSV 行两条都不满足 ⇒ 不增这一支就完全静默，
        /// 玩家只看到「技能在角色页、按不出来」（F23）。
        /// 判据是**武魂**（<c>IsRetiredWuhun(skill.WuhunId)</c>）而不是技能 id：退役集合是武魂维度（m3）。
        /// 「本次会话基线计划缺该 id」是必要条件：豁免行 W10_A03 与用户自定义定义（wuhun_id 可写退役武魂）
        /// 都照常注册计划，不得误报；真身条目是固定标记（不在 CSV 池内）、被动联动壳（Type=passive，
        /// 不注册主动计划）同口径跳过——否则 W01 老玩家每学一条 passive_link 被动壳就会收到一条假「退役」告警。
        /// 真正的自定义条目（带 def_hash / 在会话自定义集合里）也不进本支：它们有更准确的 Missing/Updated 审计，
        /// 在退役消息里再报一句只会误导。旧口径基线 id（如 `W01_active_1`）不带 def_hash，不会被这条误排除。
        /// </summary>
        private static void AuditRetiredWuhunRef(LearnedSkill skill)
        {
            if (skill == null) return;
            if (!SkillBaselineRetirementRules.IsRetiredWuhun(skill.WuhunId)) return;
            if (string.Equals(skill.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)) return;
            if (SkillIdFormat.IsPassiveType(skill.Type)) return;
            if (SkillDefRefRules.LooksCustom(skill.SkillId, skill.DefHash, s_customSkillIds)) return;
            if (SkillPrimitiveRunner.TryGetPlan(skill.SkillId, out _)) return;
            string key = (skill.WuhunId ?? "") + "|" + (skill.SkillId ?? "") + "|" + (skill.Name ?? "");
            if (!s_auditedRetiredWuhunRefs.Add(key)) return;
            Audit("[Skills] 读档：魂技「" + (skill.Name ?? "") + "」（skill_id=" + (skill.SkillId ?? "")
                + "）已随工坊化退役（旧档残留），请重新获得新魂技");
        }

        // 审计里只展哈希前 8 位（完整 64 位刷屏）
        private static string ShortHash(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return "(无)";
            return hash.Length <= 8 ? hash : hash.Substring(0, 8);
        }

        private static int RingYearAt(SoulState soul, int ringOrder)
        {
            if (soul == null || soul.Rings == null) return 0;
            if (ringOrder < 1 || ringOrder > soul.Rings.Count) return 0;
            var ring = soul.Rings[ringOrder - 1];
            return ring != null ? Mathf.Max(0, ring.Year) : 0;
        }

        // 授予链审计：正常直授/补发走 LogInfo，异常（不发环/同环冲突/坏件）走 LogWarning
        private static void Audit(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(message);
        }

        private static void AuditWarn(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
        }

        // 读档时整理魂技：同名去重、最多 9 个、槽位按学习顺序重排为 1..9
        public static void NormalizeLearned(SoulState soul)
        {
            if (soul == null || soul.IsReadOnly) return;
            // M8-12b1 G-1：读档先把定义库加载点跑一遍（填 s_customSkillIds / 哈希 + 注册执行计划），
            // 后面“这条技算不算自定义”的判定才不依赖“本会话发生过授予”。
            LoadCustomDefinitions();
            var list = ParseLearned(soul.LearnedSkills);
            if (list.Count == 0)
            {
                // 空魂技表也要过一遍自愈：读档链是唯一收口，7 环存量档若连真身也被清空，这里收回 slot7
                EnsureTrueBody(soul);
                return;
            }
            bool changed = false;

            var seen = new List<string>();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                // 波 0 · S3（规格 §8.3）：退役断代审计 —— 只对「已学 + 退役武魂 + 本会话无基线计划」的旧档余波出一条日志。
                // 放在分支之前：退役行是基线形态 id，既不会进自定义分支（LooksCustom=false），也不得在这里被静默。
                AuditRetiredWuhunRef(list[i]);
                if (list[i].Type == SkillSlotRules.TrueBodyType)
                {
                    // 真身条目是固定标记（Type=truebody），不在四表 CSV 池内：跳过 Resolve 规范化，
                    // 直接用固定 skillId 做去重身份，避免被 Resolve 的「按槽位放宽匹配」误解析成第 7 个普通技能。
                    string tbKey = (list[i].SkillId ?? "") + "#" + (list[i].Type ?? "");
                    if (seen.Contains(tbKey)) { list.RemoveAt(i); changed = true; }
                    else seen.Add(tbKey);
                    continue;
                }
                // M8-12b1：自定义技/非基线 id 不交给基线 Resolve —— 其末层是「按 WuhunId+Type+Slot 找同槽技」，
                // 会把自定义技改写成同槽基线技（正是 G2 要防的错放）；自定义技的身份就是 skill_id 本身。
                // 同时校验定义引用：定义库已没有它 ⇒ 回落占位（放不出来）并审计（不静默）。
                if (SkillDefRefRules.LooksCustom(list[i].SkillId, list[i].DefHash, s_customSkillIds)
                    || SkillDefRefRules.IsNonBaselineId(list[i].SkillId))
                {
                    AuditCustomDefinitionRef(list[i]);
                    string customId = list[i].SkillId ?? "";
                    string customKey = (customId.Length > 0 ? customId : (list[i].Name ?? "")) + "#" + (list[i].Type ?? "");
                    if (seen.Contains(customKey)) { list.RemoveAt(i); changed = true; }
                    else seen.Add(customKey);
                    continue;
                }
                var r = Resolve(list[i]);
                if (!r.IsFallback && !string.IsNullOrEmpty(r.SkillId) && SkillIdFormat.IsCanonical(r.SkillId)
                    && !string.Equals(list[i].SkillId, r.SkillId, StringComparison.Ordinal))
                {
                    list[i].SkillId = r.SkillId;
                    changed = true;
                }
                string identity = !string.IsNullOrEmpty(r.SkillId) ? r.SkillId : (r.Name ?? "");
                string key = identity + "#" + (list[i].Type ?? "");
                if (seen.Contains(key)) { list.RemoveAt(i); changed = true; }
                else seen.Add(key);
            }
            if (list.Count > MaxSkills) { list.RemoveRange(MaxSkills, list.Count - MaxSkills); changed = true; }
            // 序号稳定：无效/重复的 Order 按当前顺序补齐（旧存档 Order=0 时用槽位）
            var usedOrder = new List<int>();
            for (int i = 0; i < list.Count; i++)
            {
                int o = list[i].Order;
                if (o <= 0 || o > MaxSkills || usedOrder.Contains(o))
                {
                    int next = 1;
                    while (usedOrder.Contains(next)) next++;
                    list[i].Order = next;
                    changed = true;
                }
                usedOrder.Add(list[i].Order);
            }
            // 槽位保持紧凑 1..9（相对顺序不变；玩家换位后的结果仍合法），但第 7 位保留给真身：
            // 真身固定 slot7，普通技能只落到 1..9 中除 7 以外的空位（规则在 Core/SkillSlotRules）。
            var slotOrder = new List<LearnedSkill>(list);
            slotOrder.Sort(delegate (LearnedSkill a, LearnedSkill b) { return a.Slot.CompareTo(b.Slot); });
            int sn = slotOrder.Count;
            var sortedSlots = new int[sn];
            var slotIsTrueBody = new bool[sn];
            for (int i = 0; i < sn; i++)
            {
                sortedSlots[i] = slotOrder[i].Slot;
                slotIsTrueBody[i] = slotOrder[i].Type == SkillSlotRules.TrueBodyType;
            }
            var newSlots = SkillSlotRules.NormalizeSlotAssignments(sortedSlots, slotIsTrueBody);
            for (int i = 0; i < sn; i++)
            {
                if (slotOrder[i].Slot != newSlots[i]) { slotOrder[i].Slot = newSlots[i]; changed = true; }
            }
            if (changed)
            {
                soul.LearnedSkills = SaveLearned(list);
                soul.RefreshPassiveBonus();
                soul.Save();
                DouluoPlugin.Log.LogInfo("[Skills] normalized to " + list.Count + " skills");
            }
            // 单4 §5.1 读档自愈：归一之后真身仍缺就补（含 Order=0 的真身序号订正）
            EnsureTrueBody(soul);
        }

        /// <summary>
        /// 12b2 观察 B：已学门的身份键视图（skill_id 优先、名字/改名别名兜底）。
        /// 别名一次性解好（别名表查询不随条目重复），抽签时每条目只做字符串比较。
        /// </summary>
        private static List<LearnedSkillKey> BuildLearnedKeys(List<LearnedSkill> learned)
        {
            var keys = new List<LearnedSkillKey>();
            if (learned == null) return keys;
            for (int i = 0; i < learned.Count; i++)
            {
                var s = learned[i];
                if (s == null) continue;
                string alias = "";
                // 老存档存了旧名（改名前）：别名归一后与新名相等也视为已学，避免重复授予同一技能。
                if (!string.IsNullOrEmpty(s.Name) && Aliases.TryResolveNameAlias(s.WuhunId, s.Type, s.Name, out var resolved))
                {
                    alias = resolved ?? "";
                }
                keys.Add(new LearnedSkillKey { SkillId = s.SkillId ?? "", Name = s.Name ?? "", AliasName = alias });
            }
            return keys;
        }

        /// <summary>
        /// 12b2 观察 B：池条目是否已学。旧实现只按名字（已删除），
        /// 同名不同 skill_id 的自定义定义会被静默跳过；现在 id 优先，名字只在旧档/改名时兜底。
        /// </summary>
        private static bool IsLearnedEntry(List<LearnedSkillKey> keys, SkillGrantEntry entry)
        {
            var outcome = SkillLearnedGate.Classify(entry, keys);
            if (outcome == LearnedGateOutcome.LearnedByNameDifferentId) NoteLearnedGateNameCollision(keys, entry);
            return outcome != LearnedGateOutcome.New;
        }

        /// <summary>
        /// 观察 B 的「不静默」部分：名字撞了但身份（skill_id）不同 ⇒ 出**一条**去重诊断。
        /// 只在自定义参与时提示，避开旧档旧口径 id（W01_active_1）正常别名兜底的刷屏。
        /// </summary>
        private static void NoteLearnedGateNameCollision(List<LearnedSkillKey> keys, SkillGrantEntry entry)
        {
            if (entry == null || keys == null) return;
            string name = entry.Name ?? "";
            string entryId = entry.SkillId ?? "";
            LearnedSkillKey hit = null;
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                if (k == null) continue;
                if (string.Equals(k.Name ?? "", name, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(k.AliasName) && string.Equals(k.AliasName, name, StringComparison.Ordinal)))
                {
                    hit = k;
                    break;
                }
            }
            if (hit == null) return;
            bool customInvolved = s_customSkillIds.Contains(entryId) || s_customSkillIds.Contains(hit.SkillId ?? "")
                || SkillDefRefRules.IsNonBaselineId(entryId) || SkillDefRefRules.IsNonBaselineId(hit.SkillId ?? "");
            if (!customInvolved) return;
            LogCustomDiagnostic("[Grant] 已学门按名字拦截：「" + name + "」池内 skill_id=" + entryId
                + " 与已学 skill_id=" + (hit.SkillId ?? "") + " 同名不同 id，按已学跳过（不重复授予）；两条都要请在编辑器改名区分");
        }

        private static bool SlotUsed(List<LearnedSkill> list, int slot)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Slot == slot) return true;
            return false;
        }

        private static bool HasTrueBody(List<LearnedSkill> list)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Type == SkillSlotRules.TrueBodyType) return true;
            return false;
        }

        // 已学技能序号视图（SkillSlotRules.NextOrder 的入参）；skipIndex 用于排除自身，避免自比
        private static List<int> OrdersOf(List<LearnedSkill> list, int skipIndex = -1)
        {
            var orders = new List<int>();
            if (list == null) return orders;
            for (int i = 0; i < list.Count; i++)
            {
                if (i == skipIndex || list[i] == null) continue;
                orders.Add(list[i].Order);
            }
            return orders;
        }

        /// <summary>
        /// 真身自愈（单4 §5.1）：三个 choke point 共用——①读档 NormalizeLearned 后 ②GrantFromRing 授予后
        /// ③SupplementAfterReroll 后。两件事：
        ///   a) 缺真身且 SkillSlotRules.ShouldEnsureTrueBody 成立 → 补授到 slot7（Order 走 NextOrder = max+1）；
        ///   b) 已有真身但 Order ≤ 0（迁移/旧自愈补授写下的 0）→ 序号订正，消灭悬停标题「魂技0」（§1.5-8）。
        /// 满位不补（D3 记债不修，只告警留痕）。返回本次新建/订正的条目，无动作返回 null。
        /// </summary>
        private static LearnedSkill EnsureTrueBody(SoulState soul)
        {
            if (soul == null || soul.IsReadOnly || !soul.IsAwakened) return null;
            var learned = ParseLearned(soul.LearnedSkills);

            int tbIndex = -1;
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i].Type == SkillSlotRules.TrueBodyType) { tbIndex = i; break; }
            }
            bool hasTrueBody = tbIndex >= 0;

            if (hasTrueBody)
            {
                var existing = learned[tbIndex];
                if (existing.Order > 0) return null;
                // 存量 Order≤0 防御性订正：**读档路径不可达** —— SoulSaveCodec.DecodeSkillRecord 解码时
                // 已把 order≤0 回填成 slot，且 NormalizeLearned 的序号归一（无效/重复 → 按当前顺序补齐）
                // 在 EnsureTrueBody 之前先跑。真正需要它兜底的是授予/洗练等直授入口（不经读档归一）：
                // 它们先写入 Order=0 再落到这里兜底，攒下的 0 会渲染成悬停标题「魂技0」（§1.5-8）。
                existing.Order = SkillSlotRules.NextOrder(OrdersOf(learned, tbIndex));
                soul.LearnedSkills = SaveLearned(learned);
                soul.Save();
                Audit("[Skills] 真身序号订正：order=" + existing.Order + " slot=" + existing.Slot
                    + " wuhun=" + soul.SoulId + " ring=" + soul.RingsAbsorbed);
                return existing;
            }

            if (!SkillSlotRules.ShouldEnsureTrueBody(soul.RingsAbsorbed, MaxSkills, hasTrueBody, learned.Count))
            {
                // 已达第 7 环却仍不补：区分两种完全不同的原因，别把 cfg 调低的情况说成「满位」。
                // ① 真身位超出当前魂技数：MaxSlots<7（cfg [魂环] 最大魂环数 调低）——真身位本身不在槽位域内，
                //    「腾位」无用（腾多少位都回不到第 7 位），提示改回 ≥7 或回原档。
                // ② 满位：MaxSlots≥7 但玩家的魂技位已占满 —— 对齐 D3 未修后的现状（满位不补），只告警不挤占。
                if (soul.RingsAbsorbed >= SkillSlotRules.TrueBodySlot)
                {
                    if (SkillSlotRules.TrueBodySlot > MaxSkills)
                    {
                        AuditWarn("[Skills] 真身位（第 " + SkillSlotRules.TrueBodySlot + " 位）超出当前最大魂技数 " + MaxSkills
                            + "（cfg [魂环] 最大魂环数 调低），真身不可达，不补授（腾位无用，需调回 ≥"
                            + SkillSlotRules.TrueBodySlot + " 或回原配置）：wuhun=" + soul.SoulId + " ring=" + soul.RingsAbsorbed);
                    }
                    else if (learned.Count >= MaxSkills)
                    {
                        AuditWarn("[Skills] 真身缺失但魂技位已满 " + learned.Count + "/" + MaxSkills
                            + "，对齐 D3 现状不补授（需玩家自行腾位）：wuhun=" + soul.SoulId);
                    }
                }
                return null;
            }

            var tb = SkillSlotRules.NewTrueBodyRecord(soul.SoulId);
            tb.Order = SkillSlotRules.NextOrder(OrdersOf(learned));
            tb.RingYear = RingYearAt(soul, SkillSlotRules.TrueBodySlot);
            var skill = LearnedSkill.FromRecord(tb);
            learned.Add(skill);
            soul.LearnedSkills = SaveLearned(learned);
            soul.RefreshPassiveBonus();
            soul.Save();
            Audit("[Skills] 真身自愈补授：slot=" + skill.Slot + " order=" + skill.Order
                + " year=" + skill.RingYear + " wuhun=" + soul.SoulId + " ring=" + soul.RingsAbsorbed);
            return skill;
        }

        // ---------- 施放 ----------
        // ---------- 技能特效（借用原版 vfx 预制体） ----------
        public static void SpawnVfx(string prefabName, Vector3 pos)
        {
            SpawnVfxScaled(prefabName, pos, 1f, null);
        }

        /// <summary>
        /// <paramref name="throttleContext"/> = 施放上下文技能 id（P2-3）：非空时节流键 = skillId|prefabName
        /// （不同技能同 prefab 不互相压制）；空 = 回落 prefabName 全局名额（无 ctx 的调用点可接受）。
        /// </summary>
        public static void SpawnVfxScaled(string prefabName, Vector3 pos, float scale, string throttleContext = null)
        {
            try
            {
                if (string.IsNullOrEmpty(prefabName) || ZNetScene.instance == null) return;
                // M8-14c VFX 节流（M7 先例同型）：同键 throttle 秒内只 spawn 一次（同键重复 spawn 对观感无益）；
                // throttle ≤ 0 = 不节流（cfg 可关）；时钟异常放行（安全侧）。
                if (!AdmitVfx(SkillVfxThrottleRules.Key(throttleContext, prefabName), Time.time)) return;
                var prefab = ZNetScene.instance.GetPrefab(prefabName);
                if (prefab == null) return;
                var go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                if (go != null)
                {
                    if (Mathf.Abs(scale - 1f) > 0.01f) go.transform.localScale = go.transform.localScale * scale;
                    // 工单 13：VFX 预制体可能带 ZNetView，直接 Object.Destroy 会留僵尸 ZDO 卡死 IsAreaReady；统一走安全定时销毁
                    ZNetDestroyUtil.ScheduleDestroy(go, 3f);
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("SpawnVfx failed: " + e.Message); }
        }

        private static readonly System.Collections.Generic.Dictionary<string, float> s_vfxLastAt =
            new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>VFX 同键节流宿主（判定纯函数 SkillVfxThrottleRules；状态只在这里）。</summary>
        private static bool AdmitVfx(string key, float now)
        {
            float throttle = SkillGovernanceConfig.Limits().VfxThrottleSeconds;
            if (throttle <= 0f) return true;
            float last;
            if (!s_vfxLastAt.TryGetValue(key, out last))
            {
                s_vfxLastAt[key] = now;
                return true;   // 首次放行
            }
            bool allow = SkillVfxThrottleRules.ShouldSpawn(now - last, throttle);
            if (allow) s_vfxLastAt[key] = now;
            return allow;
        }

        // 魂技触发键：动态读取 [按键] 魂技键1..MaxSlots（默认 Z/B/N/J/K/L/I/O/P，取前 MaxSlots 个）
        // HUD 右下魂技槽 / 背包属性面板 / 引导释放判定全部走这一处，改键后自动跟随
        public static string KeyForSlot(int slot)
        {
            if (slot < 1 || slot > SkillSlotRules.MaxSlots) return slot.ToString();
            return ShortcutInput.Label(ShortcutForSlot(slot));
        }

        // 当前热键对象（引导技的「仍按住」判定需要它，不能只拿显示文本）
        public static BepInEx.Configuration.KeyboardShortcut ShortcutForSlot(int slot)
        {
            return DouluoPlugin.SlotShortcut(slot);
        }
        // 学习指定技能（测试/定制用）：按武魂 + 技能名学习（旧名先按改名别名归一，见 RegisterNameAliases）
        // 本函数只做「按名找身份」：①CSV 池（旧路径，命中即原样直授）②v3 内置库兜底（池里查不到才走）。
        // 两条查找面都只产出身份字段，去重/槽位/落盘统一由 GrantNamedSkill 收口（禁第二份收尾）。
        public static LearnedSkill LearnSpecific(SoulState soul, string wuhunId, string name)
        {
            EnsureLoaded();
            if (soul == null || soul.IsReadOnly) return null;
            var pool = PoolOf(wuhunId);
            // 单2 微修：旧名先归一到正式名再查池。M5-09 十二条 + 名实对齐波三十六条共用这张表，
            // 故 dd_learnbyname 传旧名（老存档/老文档里抄的名字）也能学到同一条技能。
            // 作用域取武魂键（type 传 null）：命令只给武魂+名字，拿不到 typed 表的 type 维度。
            string wantName = name;
            string aliasName;
            if (!string.IsNullOrEmpty(name) && Aliases.TryResolveNameAlias(wuhunId, null, name, out aliasName)
                && !string.IsNullOrEmpty(aliasName))
            {
                wantName = aliasName;
            }
            SkillDef def = null;
            if (pool != null)
            {
                for (int i = 0; i < pool.Count; i++) { if (pool[i] != null && pool[i].Name == wantName) { def = pool[i]; break; } }
            }
            var learned = ParseLearned(soul.LearnedSkills);
            if (def != null)
            {
                // 旧路径**逐位不变**：CSV 池命中 ⇒ 用池条目的 id/type/name（无后缀基线形态）原样直授。
                // 必须先判这一支：命中后连一次 LoadAll 都不执行（成本说明见下方兜底注释）。
                return GrantNamedSkill(soul, wuhunId, def.SkillId, def.Type, def.School, def.Name, def.CsvSlot, learned);
            }

            // ---------------- v3 内置库兜底（本单修复） ----------------
            // CSV 池按名查不到（`def == null`，含整池已退役 ⇒ PoolOf 返回 null 的情形）时，
            // 改到内置库按（武魂 + 名字）找第一条。
            // 为什么必须兜这一层：v3 内置库（随包只读 JSON，文件名唯一真源 = CoreTableCatalog.BuiltinLibraryFiles）
            // **从来不在按名查找面里**——
            // PoolOf/EnsureLoaded 只由 active_skill_defs.csv 填充，而 48 个武魂（B01–B28 / W01–W08 /
            // W10–W13 / W15–W22）的 CSV 主动行已在运行时整批退役（SkillBaselineRetirementRules.FilterRetired），
            // 这些武魂连池子都不存在。于是 dd_learnbyname 对内置库版本一律查空：要么什么都学不到，
            // 要么（老 DLL 上）只学到旧的无后缀 id。
            // 学到旧 id 的连带后果正是本单要修的问题：SkillDefinitionLookup.Find("W01_A01") 在 v3 库里查不到
            // （库里只有 W01_A01a）⇒ 环系数（ArchetypeRules.RingYearCoefficient）与精调（TuneInvestmentRules）
            // 都拿不到定义，玩家侧表现就是「还是老技能」。
            // 成本（P7 挂账热点）：LoadAll() 是**整库深拷贝**（每条都做一次序列化往返），是慢路径，
            // 故只在兜底分支调一次；命中 CSV 池的技能一行都不会执行到这里（禁提前加载、禁为集合再调一次）。
            var builtin = SkillBaselineLibrary.LoadAll();
            for (int i = 0; i < builtin.Count; i++)
            {
                var b = builtin[i];
                if (b == null || b.WuhunId != wuhunId || b.Name != wantName) continue;
                // 与 CSV 池同口径「取第一条」：v3 内确有同武魂同名双条（W04 龙牙连刺 / W11 铁头冲击 等 a/b 变体），
                // 文件声明顺序即优先级，与建池「先到先得」同一语义（不排序、不择优、不改数据）。
                return GrantNamedSkill(soul, wuhunId, b.SkillId,
                    b.Kind == SkillDefKind.Passive ? SkillIdFormat.TypePassive : SkillIdFormat.TypeActive,
                    b.School, b.Name, b.Slot, learned);
            }
            return null;
        }

        /// <summary>
        /// 按名直授的**唯一收尾**（dd_learnbyname / dd_learnskill 都落到这里）：满位闸 → 已学门 → 构造条目 →
        /// 序号/槽位 → 落盘 → 被动重算。CSV 池命中与 v3 内置库兜底两条查找面共用这一份，
        /// 禁出现第二份（任一环漏写都是可感知缺陷：漏去重=重复授予、漏槽位=两条技能挤同一键、
        /// 漏 RefreshPassiveBonus=被动到手不生效、漏 Save=重进世界即丢）。
        /// <para>
        /// 调用前置条件：外层已过 <c>EnsureLoaded</c> + <c>IsReadOnly</c> 闸，且 <paramref name="learned"/> 已由
        /// <c>soul.LearnedSkills</c> 解出（本函数不再解析、不再 EnsureLoaded、不再读盘）。
        /// </para>
        /// <para>
        /// 口径注记：已学门的 wuhun 维度取调用方传入的 <paramref name="wuhunId"/>。旧实现在 CSV 分支传的是
        /// <c>def.WuhunId</c>，两者只在「借用池」（PoolFallback）时可能不同——而 <c>SkillLearnedGate.Classify</c>
        /// 只读 skill_id 与 name 两个维度，wuhun/type/school/csvSlot 不参与判定，故判定结果位级等价；
        /// 且借用池的 11 个 B 武魂 CSV 行已整批退役，该分支今日不可达（不是新引入的差异）。
        /// </para>
        /// </summary>
        private static LearnedSkill GrantNamedSkill(SoulState soul, string wuhunId, string skillId, string type,
            string school, string name, int csvSlot, List<LearnedSkill> learned)
        {
            if (learned.Count >= MaxSkills) return null;
            // 去重口径单源（SkillLearnedGate，与抽签授予的已学门同一套）：skill_id 身份键优先，
            // 名字/旧名归一兜底。旧实现只比 (Name, WuhunId) 精确串 ⇒ 旧档里记着旧名时，
            // 按新名再调一次会当成“没学过”重复授予同一技能（同名不同 id 也拦不住）。
            if (IsLearnedEntry(BuildLearnedKeys(learned),
                SkillGrantEntry.FromFields(skillId, wuhunId, type, school, name, csvSlot, 1, 0, 1f)))
                return null;
            var skill = new LearnedSkill();
            skill.WuhunId = wuhunId;
            skill.SkillId = skillId;
            skill.Type = type;
            skill.Name = name;
            skill.Prefix = "";
            skill.Element = "";
            skill.AffixCount = 1;
            // 序号口径单源（SkillSlotRules.NextOrder = 已有序号 max+1）：禁本地再写一份 max 循环
            skill.Order = SkillSlotRules.NextOrder(OrdersOf(learned));
            int slot = SkillSlotRules.FirstFreeNormalSlot(s => SlotUsed(learned, s));
            if (slot <= 0) return null;
            skill.Slot = slot;
            learned.Add(skill);
            soul.LearnedSkills = SaveLearned(learned);
            soul.RefreshPassiveBonus();
            soul.Save();
            return skill;
        }
        // 交换两个魂技位（玩家可以把主动技能换到靠前的按键上）
        public static bool SwapSlots(SoulState soul, int slotA, int slotB)
        {
            if (soul == null || soul.IsReadOnly || slotA == slotB) return false;
            // 单4 §5.2：第 7 魂技位是真身固定位，整格禁换入换出（任一端是 slot7 即拒）。
            // 守卫放本函数（换位服务端校验的唯一收口）：角色页点选/拖拽（CraftingTabHost.ExecuteSwap
            // → 本函数）、dd_moveskill（ConsoleCommands）两路全覆盖，宿主层无需再写一份。
            // 拒绝=静默 + 审计日志（本单不新增 Localization 键；要提示文案留单2）。
            if (SkillSlotRules.IsReservedSlot(slotA) || SkillSlotRules.IsReservedSlot(slotB))
            {
                Audit("[Skills] 换位拒绝：第 " + SkillSlotRules.TrueBodySlot + " 位固定为武魂真身，禁换入换出（"
                    + slotA + "↔" + slotB + " wuhun=" + soul.SoulId + "）");
                return false;
            }
            var list = ParseLearned(soul.LearnedSkills);
            LearnedSkill a = null, b = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Slot == slotA) a = list[i];
                if (list[i].Slot == slotB) b = list[i];
            }
            if (a == null || b == null) return false;
            a.Slot = slotB;
            b.Slot = slotA;
            soul.LearnedSkills = SaveLearned(list);
            soul.Save();
            return true;
        }
        // 武魂装备身份判定单源（R1 advisory：原先 SoulGearDeathPatches 里重复了一份 4 行 ContainsKey 判断，已收归此处）。
        // 同宿的纪律拦截补丁（PatchSoulArmor*Gate，文件内平级类）也用这个单一持有判定，禁再拷一份。
        internal static bool IsSoulboundItem(ItemDrop.ItemData item)
        {
            return item != null && item.m_customData != null && item.m_customData.ContainsKey("dd_soulbound");
        }

        private static bool IsHoldingSoulboundWeapon(Player player)
        {
            if (player == null) return false;
            try
            {
                return player.GetCurrentWeapon() is ItemDrop.ItemData cw
                    && cw.m_shared != null
                    && IsSoulboundItem(cw);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Activation] IsHoldingSoulboundWeapon failed: " + e.Message);
                return false;
            }
        }

        // 方案2（尘 2026-12-17 拍板）：此判据被施放门（CastSkill）与 HUD 灰锁（HudSlotInputBuilder）共用
        // ⇒ private 提为 internal（判据本体一字未改：装备列表里 m_equipped 且 ItemType.Shield 且魂绑的件）。
        internal static bool IsEquippedSoulboundShield(Player player)
        {
            if (player == null) return false;
            try
            {
                var inv = player.GetInventory();
                if (inv == null) return false;
                var equipped = inv.GetEquippedItems();
                if (equipped == null) return false;
                for (int i = 0; i < equipped.Count; i++)
                {
                    var it = equipped[i];
                    if (it == null || !it.m_equipped || it.m_shared == null) continue;
                    if (it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield && IsSoulboundItem(it))
                    {
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Activation] IsEquippedSoulboundShield failed: " + e.Message);
            }
            return false;
        }

        private static bool IsWearingSoulboundArmor(Player player)
        {
            if (player == null) return false;
            try
            {
                var inv = player.GetInventory();
                if (inv == null) return false;
                var equipped = inv.GetEquippedItems();
                if (equipped == null) return false;
                for (int i = 0; i < equipped.Count; i++)
                {
                    var it = equipped[i];
                    if (it == null || !it.m_equipped || it.m_shared == null) continue;
                    var t = it.m_shared.m_itemType;
                    if ((t == ItemDrop.ItemData.ItemType.Helmet
                        || t == ItemDrop.ItemData.ItemType.Chest
                        || t == ItemDrop.ItemData.ItemType.Legs)
                        && IsSoulboundItem(it))
                    {
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Activation] IsWearingSoulboundArmor failed: " + e.Message);
            }
            return false;
        }

        public static SoulActivationResult EvaluateActivation(SoulState soul, Player player)
        {
            // B 片（激活门禁留包化）：规则层已统一用 HasSoulboundInInventory 判定；
            // 手持 / 盾位 / 穿戴三个字段继续如实填充，供显示层与诊断读，禁在此处或规则层再做放行判定。
            var input = new SoulActivationInput
            {
                IsAwakened = soul != null && soul.IsAwakened,
                SoulId = soul != null ? (soul.SoulId ?? "") : "",
                SoulCategory = soul != null ? (soul.SoulCategory ?? "") : "",
                BeastFormActive = BeastForm.Active,
                ClawsActive = ClawsActive && BeastFormRules.IsBeastLike(soul != null ? (soul.SoulCategory ?? "") : ""),
                IsHoldingSoulboundWeapon = IsHoldingSoulboundWeapon(player),
                IsEquippedSoulboundShield = IsEquippedSoulboundShield(player),
                IsWearingSoulboundArmor = IsWearingSoulboundArmor(player),
                HasSoulboundInInventory = HasSoulbound(player)
            };
            return SoulActivationRules.Evaluate(input);
        }

        // 魂技释放前置：按 ADR-0007 4 类门禁判定（薄适配层，规则在 Core/SoulActivationRules）
        public static bool IsSoulActive(SoulState soul, Player player)
        {
            if (soul == null || player == null) return false;
            return EvaluateActivation(soul, player).Allowed;
        }

        public static bool CastRelease(SoulState soul, Player player, int slot)
        {
            if (soul == null || player == null) return false;
            return SkillProjectiles.ReleaseChannel(soul, player, slot);
        }

        // 右键 / Esc / 翻滚：主动取消引导（不进冷却以外的副作用由 DdChannelBase 决定）
        public static void CancelChannel()
        {
            SkillProjectiles.CancelChannel();
        }
        // 授予该魂技的魂环年份：优先技能记录；旧存档按获得顺序回退到 Rings 对应项
        public static int EffectiveRingYear(SoulState soul, LearnedSkill skill)
        {
            if (skill == null) return 0;
            if (skill.RingYear > 0) return skill.RingYear;
            if (soul != null && soul.Rings != null && soul.Rings.Count > 0)
            {
                // 回退口径单源在 Core（SkillSlotRules.RingYearFallbackOrder）：真身恒回退第 7 环，
                // 普通技能按 Order（旧档退 Slot）。禁在此另写一份 —— 真身 Order = max+1，按 Order 回退会取到第 8/9 环年份。
                int idx = SkillSlotRules.RingYearFallbackOrder(skill.Type, skill.Order, skill.Slot) - 1;
                if (idx >= 0 && idx < soul.Rings.Count) return Mathf.Max(0, soul.Rings[idx].Year);
            }
            return 0;
        }

        // 伤害环系数（2026-12-07 方案定案 #7，random-ring-tune-spec-draft-2026-12-07.md）：
        // 每 10 倍年限按对数线性爬向「第 9 环 150 万年 = 1.0 满档」，第 1 环十年 = 0.2 地板。
        // 为什么不在这里写公式：单源在 Core（<see cref="ArchetypeRules.RingYearCoefficient"/>），宿主只做环年份取数。
        // 与旧 1.0~1.6 年限倍率（<see cref="ArchetypeRules.RingYearMultiplier"/>）刻意分离：
        //   后者继续供效果块/被动/灵肴/召唤质量层沿用；本函数供技能伤害（第二轮起位移距离也读同一环系数）——两边不再共享同一根曲线。
        // 已知连带（如实登记）：本轮已**回收**——骨墙 HP 改调旧口径 ArchetypeRules.RingYearMultiplier（召唤物不跟伤害曲线，
        // 见 BoneWallRuntime 落墙处注释），因此本函数的消费面回到「技能伤害 + 位移距离」两类。
        // cfg 说明：旧的 `年限倍率步长/封顶` 两根旋钮从本函数退场（伤害跟环系数），年份质量层仍读它们。
        public static float SkillYearMultiplier(SoulState soul, LearnedSkill skill)
        {
            int year = EffectiveRingYear(soul, skill);
            return ArchetypeRules.RingYearCoefficient(year);
        }

        // ---------------- 机制补齐波 · 批 1 · M1-b：年份质量层宿主接线（规格 R4 §1.3/§1.6） ----------------
        // 「年份 = 质量」的宿主侧 cfg 三维单源：总开关 + 与伤害单源同读的一对年限 cfg（缺省同源 ArchetypeRules 常量）。
        // 倍率公式**不在宿主**：一律经 Core 单源（SkillRingQualityRules → ArchetypeRules.RingYearMultiplier）。
        // cfg 无热重载：改后重进世界生效（BepInEx 不重载 cfg；预瞄缓存键包含这三维，同会话内改也会立即重算）。

        /// <summary>年份质量总开关（cfg `[魂技] 年份质量`，默认 true；null = 未绑定按默认 true）。</summary>
        public static bool SkillQualityYearEnabled
        {
            get { return DouluoPlugin.CfgSkillQualityYear == null || DouluoPlugin.CfgSkillQualityYear.Value; }
        }

        /// <summary>年份质量数值/时长曲线步长（与伤害单源 SkillYearMultiplier 读同一对 cfg，缺省同源常量）。</summary>
        public static float SkillQualityStepPct
        {
            get { return DouluoPlugin.CfgSkillYearStepPct != null ? DouluoPlugin.CfgSkillYearStepPct.Value : ArchetypeRules.DefaultYearStepPct; }
        }

        /// <summary>年份质量曲线封顶（同上；范围曲线的半步派生在 Core，不在宿主再写一份）。</summary>
        public static float SkillQualityCapPct
        {
            get { return DouluoPlugin.CfgSkillYearMaxPct != null ? DouluoPlugin.CfgSkillYearMaxPct.Value : ArchetypeRules.DefaultYearMaxPct; }
        }

        /// <summary>
        /// 召唤质量倍率（M1-b，B4 方案①）：真单位召唤体的最大生命与出伤吃「该技所在魂环」的年份质量。
        /// 只转调 Core 单源 <see cref="SkillRingQualityRules.SummonMultiplier"/>（与数值曲线同一条）；
        /// cfg 关 / 无技能 ⇒ 1f（逐位旧行为）。Boss 召唤不传该值（默认 1f），不受影响。
        /// </summary>
        public static float SummonQualityMultiplier(SoulState soul, LearnedSkill skill)
        {
            if (!SkillQualityYearEnabled) return 1f;
            if (skill == null) return 1f;
            return SkillRingQualityRules.SummonMultiplier(EffectiveRingYear(soul, skill), SkillQualityStepPct, SkillQualityCapPct);
        }

        /// <summary>
        /// 按 Order 回查学习记录（M1-b，B3 命中钩子用）：赋能态只存 Order/SkillId 快照，
        /// 年份质量层要按「该技当前所在魂环」求值。回查不到（换魂/洗技）⇒ null ⇒ EffectiveRingYear 返回 0
        /// ⇒ 质量层中性（×1，不放大也不报错）。
        /// </summary>
        public static LearnedSkill FindLearnedByOrder(SoulState soul, int order)
        {
            if (soul == null) return null;
            List<LearnedSkill> learned = ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] != null && learned[i].Order == order) return learned[i];
            }
            return null;
        }

        public static string RingYearLabel(int year)
        {
            if (year <= 0) return "未关联魂环";
            if (year >= 1000000) return "百万年魂环";
            if (year >= 100000) return "十万年魂环";
            if (year >= 10000) return "万年魂环";
            if (year >= 1000) return "千年魂环";
            if (year >= 100) return "百年魂环";
            return "十年魂环";
        }

        public static bool Cast(SoulState soul, Player player, int slot)
        {
            if (soul == null || player == null) return false;
            // m8-s07-meteor 片 3.1（红队 S-1）：陨石俯冲演出期**整条施放链拒绝**。
            // 为什么闸在这里而不是只靠 SetControls 锁：技能键走 ShortcutInput（直接读 Input.GetKeyDown），
            // 根本不经过 Player.SetControls —— 那是原版移动/攻击通道，锁不住我们的自定义热键。
            // 不挡的后果（红队实测路径）：演出中按 I 开真身 → 真身入场时我们已把玩家 Visual 关掉、
            // 真身自己的隐藏账本因此记空 → 落地恢复时序错位 → 玩家本体永久隐形。
            // 放在 TrueBodyInput.IsActive 之前：slot 7（真身）也必须在闸内。
            if (MeteorDescentRuntime.IsLockingInput)
            {
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "陨石俯冲中");
                return false;
            }
            // A-3（片 3.1）：落点类拒绝后的 1s 重按守卫——退费+不进 CD 之后，连按会在**拒绝之前**
            // 反复结算领域终结与施法表现（那些在 delivery 之前就跑了，退费救不回来）。
            // 窗口内静默丢弃（1s 很短，且上一次的拒绝提示刚弹过，再弹只是噪音）。
            if (SkillCastFailureFeedback.IsInMarkedPointRejectGuard) return false;
            // M5-03 S2：真身期（兽/Boss）输入接管——1-6 怪物技 / 7 真身 / 8-9 不可用；原主动魂技隐藏不可施放。
            if (TrueBodyInput.IsActive)
            {
                if (slot == 7) return TrueBody(soul, player);
                if (slot >= 1 && slot <= TrueBodyInputRules.MonsterSlotCount)
                    return TrueBodyInput.CastMonsterSkill(player, soul, slot);
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "真身期");
                return false;
            }
            var learned = ParseLearned(soul.LearnedSkills);
            LearnedSkill any = null, active = null;
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i].Slot != slot) continue;
                any = learned[i];
                if (string.Equals(learned[i].Type, SkillIdFormat.TypeActive, StringComparison.Ordinal)) active = learned[i];
                break;
            }
            // G44 层 1（12 单 c 片）：槽 → 定义身份重绑（15s 运行期）。插点 A 位于第 0 层真身期输入接管
            // （上方 TrueBodyInput.IsActive 短路）之后——真身期 1-6 槽已 return（怪物技），到不了这里 ⇒
            // 槽重绑只服务非接管路径；格 9 口径：15s 计时在真身期照走，关真身后若仍在窗口内重绑继续生效。
            // any/active 同时替换：魂环浮动（:1504）与远端演出（:1506）两个下游消费者必须吃到替身身份。
            if (active != null && SkillSlotRebindRuntime.TryResolve(soul, slot, out LearnedSkill rebound))
            {
                any = rebound;
                active = rebound;
            }
            // M4 工单 08 切片 2：第 7 魂技位固定为武魂真身——I 键（slot7）与 dd_cast 7 都走既有真身施放入口
            // （含 level>=70 二次门与现有冷却/持续口径），绝不把它当「被动魂技」误报，也不对它调 Resolve 取数值。
            // slot7/I 为真身唯一入口，Y 键别名已移除（M5-07）。普通被动（Type=passive）照旧走下方提示，不误伤。
            if (any != null && SkillSlotRules.IsTrueBodySlot(slot, any.Type))
            {
                return TrueBody(soul, player);
            }
            if (any != null && active == null)
            {
                SkillCastFailureFeedback.Report(Resolve(any).DisplayName, SkillCastFailure.PassiveSkill, null);
                return false;
            }
            if (active == null) { SkillCastFailureFeedback.Report(null, SkillCastFailure.NoSkillInSlot, slot.ToString()); return false; }
            var activation = EvaluateActivation(soul, player);
            if (!activation.Allowed)
            {
                string reasonKey = string.IsNullOrEmpty(activation.DenyReasonKey)
                    ? SoulActivationRules.ReasonNeedSoul
                    : activation.DenyReasonKey;
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, L.T(reasonKey));
                return false;
            }
            bool ok = CastSkill(soul, player, active);
            // 探针波 A（dd_caststate）：只记「这一发成没成」+ 序号，不参与任何判定（零行为变更）。
            SkillCastProbeRuntime.CompleteCast(ok);
            // 魂技施放成功 → 魂环上下浮动（切片二/三，全 56 武魂通用）+ 远端魂环同步（切片四）。
            // 切片十c：删虚影魂技触发——放魂技只动魂环、不再显现虚影（虚影仅开魂 U 一次性亮相）。
            if (ok)
            {
                SpiritRingFloat.OnSkillCast(soul, active, player);
                // M7-05 切片四：远端魂技演出同步（Everybody 广播，仅本地玩家且联机时发包；单机零包）
                CoopSyncManager.SendSkillCastVisual(player, active.Order, active.Slot);
            }
            return ok;
        }

        public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)
        {
            LastCastContext = null;
            if (soul == null || player == null || skill == null) return false;
            EnsureLoaded();
            var resolved = Resolve(skill);
            // v3.2 第 6 步：空册/快照禁施放（§7.1）——联机时本地定义库以服务器注册表为准；
            // 快照不含该自定义定义 id（服务器空册/定义被下架/本地私有作品未同步）→ 明确硬拒。
            // 官方技能零影响（IsCustomGrantSkill 为假直接跳过）；12b2 Resolve 审计（定义缺失）照常先行（上一行已跑），
            // 本闸只补精确反馈与硬拒；快照 null（单机/联机首同步前）= 本地库权威，零回归。
            // lbag-I 内置库豁免：世界注册表快照**恒不含内置 id**（刻意设计，见 FilterDefsBySnapshot 上方口径）
            // ⇒ 内置来源不参与注册表校验（否则任何带自定义技能的世界里内置整库 RegistryMissing = 单机正常、一联机全废）；
            // 用户覆盖内置时该 id 的来源判为**用户**（s_builtinSkillIds 已减去用户库 id）⇒ 照旧受本闸约束。
            // 判据组合收口在 Core SkillRegistryPlayRules.RequiresRegistry（禁在宿主写裸布尔组合：两处判据迟早分叉）。
            if (SkillRegistryPlayRules.RequiresRegistry(IsCustomGrantSkill(skill), IsBuiltinSkillId(skill.SkillId)))
            {
                var registrySnapshot = SkillRegistrySyncRuntime.PlayableSnapshot;
                if (registrySnapshot != null && !SkillRegistryPlayRules.IsPlayable(skill.SkillId, registrySnapshot))
                {
                    string display = resolved != null ? resolved.DisplayName : (skill.Name ?? "");
                    SkillCastFailureFeedback.Report(display, SkillCastFailure.RegistryMissing, null);
                    DdGovernanceAudit.Log("cast_registry_missing",
                        player.GetPlayerName() ?? "-",
                        skill.SkillId ?? "-",
                        skill.SkillId ?? "-",
                        SkillCastFailure.RegistryMissing.ToString(), display);
                    return false;
                }
            }
            SkillPrimitivePlan v2Plan;
            // M8-12a：自定义技只认「精确 skillId」的执行计划。
            // SkillPrimitiveRunner.TryGetPlan(LearnedSkill) 的最后一层是「按 wuhunId+type+slot 拼 id 猜」
            // （SkillPrimitiveRunner.cs:247 Build(wuhunId,type,slot)），自定义技在基线武魂池里并不存在，
            // 猜出来的会是对应槽位的**基线技** —— 那等于把玩家抽到的自定义技错放成别的技能。
            // 在 12a（不注册自定义技执行计划）阶段宁可明确报「数据缺失」，不能错放。
            bool hasPlan = IsCustomGrantSkill(skill)
                ? SkillPrimitiveRunner.TryGetPlan(skill.SkillId, out v2Plan)
                : (SkillPrimitiveRunner.TryGetPlan(skill, out v2Plan)
                    || (!string.IsNullOrEmpty(resolved.SkillId) && SkillPrimitiveRunner.TryGetPlan(resolved.SkillId, out v2Plan)));
            if (hasPlan)
            {
                // G41 层 2（12 单 d 片）插点 B：真身态变体（schema §2.3）——plan 拿到之后、冷却门之前换计划。
                // 为什么必须在这里：v2Plan 从冷却门到 Execute 被读 11 次且含三分支选择（ChannelHold :1571 /
                // ConjureFood :1596 / 普通 :1613），再晚分支已定型、ctx 已按旧 plan 算完倍率（schema §2.3 否决表）。
                // 键 = 最终身份 plan 的 SkillId ⇒ G44 层 1（Cast 已换身份）先于本层（组合语义「先换身份再查变体」）。
                // 口径：SkillTrueBodyState.IsActive（= Time.time < soul.TrueBodyUntil，唯一真源，
                // PassiveEngine.cs:363-364）——刻意不用 TrueBodyInput.IsActive（第 0 层输入接管口径，
                // 器/辅助恒 false，schema §1.4 双口径）。13 单改 CoopSyncManager:815 也调本函数（单一口径源）。
                // 状态隔离：零状态，每次施放现查窗口；身份 Order/账本键不变（变体 schema 不含费/CD）。
                v2Plan = SkillTrueBodyVariantRegistry.Select(v2Plan, SkillTrueBodyState.IsActive(soul));
                // legacy 退役批·R2：G42 segments 机制删除 ⇒ 无段 plan 可换（恒主定义计划，单段旧行为）。
                // G40 层 3（12 单 e 片）：年份全参数曲线——G44 换身份 / G41 换变体之后的最终 plan 参数层
                // （与两层正交：只按最终选定 plan 自己的 YearScale 曲线 × 本技能所在魂环年份缩放参数，
                // 不参与身份/变体决策）。伤害继续走 SkillYearMultiplier 单点（本层不动）。
                // 中性（无 year_scale / 曲线缺省）⇒ 原实例引用返回，与旧行为逐位等价（基线 505 行零变化）。
                // 数值配置批 a2（spec §20 E1/E3）：**治理运行期钳制**——在年份曲线/加成项**之前**按当前 cfg 帽
                // 钳基础几何与计数（半径四处 / target.max_targets / delivery.count / 召唤 count）。
                // 两条不变量：① 必须在加成项（G40 链内的 SkillBoostRules.ApplyToPlan）之前 ⇒ 花积分买的范围不被帽
                // 静默削掉（E3 boost 豁免保留）；② 只钳数值**不拒绝施放**（可放性非硬闸，治理帽 = effect clamp）。
                // 钳层单源 = SkillGovernanceRuntimeClamp / SkillPrimitivePlan.ClampedForGovernance（与写门/净化同表）。
                v2Plan = v2Plan.ClampedForGovernance(SkillGovernanceConfig.Limits());
                v2Plan = SkillYearScalingRules.ScaleForYear(v2Plan, EffectiveRingYear(soul, skill));
                // M1 年份质量（M1-b 插点 1/4，规格 §1.3）：在 G41/G42/年份曲线之后的**最终 plan** 上再叠效果块数值面
                // （护盾/增益/减益幅度、治疗量、半径、apply_buff 时长吃年份质量；伤害 Scale/Ratio、CD、魂力、层数恒不动）。
                // 位置不变量：必须在 NotePlan（探针摘要 = 最终执行计划）与冷却门之前；cfg 关 / 环年 ≤10 ⇒ 原引用返回。
                v2Plan = SkillRingQualityRules.ApplyForYear(
                    v2Plan, EffectiveRingYear(soul, skill),
                    SkillQualityStepPct, SkillQualityCapPct, SkillQualityYearEnabled);
                // P2 波 · 片 1b · P2-9（随机元素）：插点固定在「M1 质量 → NotePlan」之间，两条不变量：
                //   ① 必须在所有计划重建层（G44 身份 / G41 变体 / G42 段 / G40 年份 / M1 质量）**之后**
                //      ⇒ 掷的是本次真正要执行的最终 plan（先掷再被缩可能会换类型/被复制吃掉）；
                //   ② 必须在 NotePlan **之前** ⇒ 探针摘要看到的就是本次抽中的元素（规格 §7.5 末段）。
                // 中性（未标 random_variant / 组空 / 候选 <2 / 无元素载荷）⇒ 原实例引用返回，逐位等价旧行为。
                // 空放 fallback 分支（下方 gate 不满足时的第二条定稿链）**刻意不掷**：已知限制，见规格 §7.3-6；
                // 两片 W10 组都没有 gate/empty_cast ⇒ 今天该分支永不进入。源码锁钉死本函数全文件「调用 1 处」。
                v2Plan = SkillVariantRuntime.ApplyRandomElement(v2Plan);
                // 探针波 A（dd_caststate planDigest）：此处 = 「本发真正要执行的计划」定稿点（段选择 + 年份缩放之后），
                // 只留一份只读引用供探针按运行时段旁表重算摘要，不改任何分支。
                SkillCastProbeRuntime.NotePlan(v2Plan, skill.Order);
                string prefix = skill.Prefix ?? "";
                string v2Name = !string.IsNullOrEmpty(v2Plan.NameBase)
                    ? (prefix.Length > 0 ? prefix + v2Plan.NameBase : v2Plan.NameBase)
                    : resolved.DisplayName;
                // G45（C1）开关技「再按 = 关闭」：**必须早于冷却门**（门内放行分支只覆盖 CD>0 的情形；
                // cd=0 或 CD 已走完时按下去会掉进 ON 路径重新开门/重复扣费）。放在门**之前**同样没有
                // G36 P1-1 那种「门后恒假死码」风险——本判断不依赖门内任何变量。
                // 关闭路径刻意绕过：充能门 / 选点武装 / 实体预算门 / 额度闸 / 前置门 / 全部扣费（设计 §2.2）。
                bool toggleHandled;
                if (TryHandleToggleOff(soul, player, skill, v2Plan, v2Name, out toggleHandled)) return toggleHandled;

                // --------------------------------------------------------------------------------------
                // 器武魂「留包即可」波 · C 片（规格 cast-gate-spec-draft.md §1 B2 / §2.2 / §7）：**技能粒度施法门**。
                // 一句话：背包有件但**没拿在手上**时，伤害/赋能类魂技拒放；位移（突刺/影袭）、治疗、辅助、纯位移照放。
                // 位置定死（三条相对关系都是契约，源码锁 UnarmedCastDenyWiringTests 逐条断言，禁挪动）：
                //   ① 在 `TryHandleToggleOff` **之后** ⇒ 关闭 toggle 已在上一行被消费、走不到这里（豁免条款①天然成立，
                //      不需要额外分支；关闭路径本来也不许被新门拦 —— 否则已开启的技在无手持时关不掉）。
                //   ② 在 `float cooldownRemaining = ...` **之前** ⇒ 拒绝时**零副作用**：不扣魂力/体力/物品/HP、不写 CD、
                //      不消耗充能、不进实体预算（这些全在冷却门之后）。且先于冷却提示 —— 无手持的玩家读到的是
                //      「要手持武器」而不是「还在冷却」。
                //   ③ 在 `NotePlan` 与 G41 变体 / G42 段选择 / G40 年份 / M1 质量之后 ⇒ 判的是**本发真正要执行的最终 plan**，
                //      「判的」与「放的」是同一个对象（规格 §2.2 G3）。
                // 后位路径裁决（规格 G4，**本片不加豁免**，已登记为已知后果）：冷却门之后的 G36 引爆、地图选点武装、
                // EmptyCast 换载荷在无手持时同样被拒 —— 门在它们之前，这是拍板接受的形态（端内若手感有问题后续单开豁免）。
                // 只对器武魂生效：兽/Boss 与其它类别一律跳过（附体的力量不来自手持武器，放开武器是 F 片的事）。
                // `HasSoulbound == false`（根本没开武魂/没件）不在这里拦：那条仍由上面 `Cast` 的激活门报
                // skill_need_soul / skill_need_holdweapon（本门只加「有件但没拿」这一层，不重复上一层的判断）。
                // 手持判据刻意用「背包找件 + 引用比较（含隐藏槽）」这一对既有助手，**不要**换成 IsHoldingSoulboundWeapon
                // （它走 GetCurrentWeapon，上工作台/床/游泳/吃东西时读不到 m_hidden*，会瞬态假阴 → 瞬拒，验收第 10 条）。
                // 方案2（尘 2026-12-17 拍板）：盾牌武魂 W18 的魂绑盾**实际装备在副手**即视同手持
                // （盾不在 s_heldWeaponTypes ⇒ 手持助手永远找不到盾；这里由 Core 判据补上；
                //  只在背包里没装备 ⇒ 不满足，照旧拒放）。只对 DefenseShield 档（W18）生效，其它武魂不外溢。
                // 声明必须仍在冷却读取之前（判的门保持「早于冷却门」这条既有契约）。
                bool isShieldSoul = ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory) == WuhunArchetype.DefenseShield;
                // 冷却剩余（G24/G27 删除后仅本函数内冷却门与充能/写 CD 使用；声明位置保持在手持门前）。
                float cooldownRemaining = soul.GetCooldown(skill.Order);

                if (SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                        soul.SoulCategory == "weapon",
                        HasSoulbound(player),
                        IsHoldingSoulboundHandItem(player, FindSoulboundHandItem(player)),
                        SkillCastCapabilityRules.BlocksWhenUnarmed(v2Plan),
                        isShieldSoul,
                        isShieldSoul && IsEquippedSoulboundShield(player),
                        soul.SoulId))
                {
                    // 文案单源：Describe(NeedHeldWeapon) 与本地化键 skill_need_holdweapon 逐字相同
                    // （UnarmedCastDenyWiringTests 锁等价）。这里**不**再把本地化句当 detail 传进来 ——
                    // 否则会拼成「原因（原因）」双层括号（那是激活门那边的形态，此处原因本身已是完整句子）。
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.NeedHeldWeapon, null);
                    return false;
                }

                // B01 修复配套 · 引导技「同槽再按」豁免（必须早于下面的冷却门）：
                // 正在引导充电中按同一槽 = 引导流程的「0.4s 防误触窗忽略 / 过窗提前结算」，**不是一次新施放**，
                // 直接交给 TryPressChannel 并返回 true。为什么必须在这里：
                //   v4 新编码引导（W01_A02a / W19_A02a：trigger=channel_hold + delivery=projectile +
                //   delivery_params.channel_hold="1"）不走后面的 legacy `Kind == ChannelHold` 分支，
                //   而是在普通路径 `soul.SetCooldown(...)`（本函数内 CD 写点）起手即写 CD（21s）⇒ 引导中 cooldownRemaining > 0。
                //   若不豁免，B01 补回的「CD 未到 ⇒ OnCooldown 拒绝」会把再按挡在 TryPressChannel 之前
                //   （端内 regression 的 wjz guard press / post-window repress 直接红、提前结算废掉）。
                // 位置收益：早于充能门 / 扣费 / 扣层 / 写 CD ⇒ 再按不再重复扣魂力、不重复结算层数、不重复写 CD。
                // 判据单源在 Core `SkillCooldownGateRules.IsChannelRepress`（三条全真才是再按：引导计划 ∧ 正在引导 ∧ 同槽）。
                if (SkillCooldownGateRules.IsChannelRepress(
                        v2Plan.Delivery.IsChannel, SkillProjectiles.IsCharging,
                        SkillProjectiles.CurrentSlot, skill.Slot)
                    && SkillProjectiles.TryPressChannel(soul, player, skill.Slot))
                {
                    soul.Save();
                    return true;
                }

                // 赋能·纯次数型施放闸门（尘拍板 2026-12-22）：「玩家没消耗完这个技能的次数，不准再次施放这个技能；
                // 用完次数进 CD，CD 转好才能再次使用」。
                // 为什么必须有这道门：纯次数型赋能施放时不写 CD（shouldDeferCooldown → skipCastCooldown），
                // 次数没用完之前冷却里没有任何东西挡着 ⇒ 不加门就能再按一次施放同一技能去刷新/续窗口
                // （repeat=Refresh 重置次数 / Extend 累加次数 ⇒ 魂力够就能无限续）。
                // 判据（两层全在 Core，本处只查账本）：
                //   ① 本发是不是纯次数型赋能技 —— SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan)
                //      （time / either / count 但 N=0 / 非赋能一律为假 ⇒ 本门对它们零影响）；
                //   ② 该 owner + skillId 的窗口是否还挂着剩余次数 —— IsEmpowerCountWindowPending
                //      （两本账都查：命中型 SkillEmpowerRuntime + 挥砍触发变体 SkillSwingTriggerRuntime；
                //        判据单源 SkillEmpowerRules.IsWindowBlockingRecast）。
                // 位置：引导同槽再按豁免之后、冷却门之前 ⇒ 拒绝时**零副作用**：不扣魂力/体力/物品/HP、不进 CD、
                // 不扣层、不重置/刷新窗口、不跑 Execute ⇒ 不产生特效（所有扣费/扣层/写 CD 都在冷却门之后）。
                // 为什么在冷却门之前也行：次数没用完时该技本来就没写 CD（cooldownRemaining≈0），门内没有可放行的分支；
                // 次数用完那一刻账本条目被回收 ⇒ 本门放行、由下面冷却门按 OnCooldown 拒。
                if (SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan)
                    && IsEmpowerCountWindowPending(player.GetInstanceID(), v2Plan.SkillId, Time.time))
                {
                    SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.EmpowerCountPending, null);
                    return false;
                }

                if (cooldownRemaining > 0f)
                {
                    // G36（13 单范围 6）：冷却进行中再按 = 操作已存世实体（引爆），不扣费/不过前置门/不进 CD；
                    // 无窗口内目标则回落普通冷却提示（静默 false）。
                    // 闸门 P1-1（fix M8-13d-r2）：豁免必须写进 CD 门**内**——门后追加同条件判断不构成豁免
                    // （同合取式在门后恒假 = 死码，源码锁已改为可达性锁）。
                    // 优先级：引爆（不扣费不写 CD）先于连招放行（要扣费且写 CD）。
                    if (DdEntityHandleRuntime.TryConsumeRecastWindow(soul, skill, v2Plan, out var opVerdict))
                    {
                        soul.Save();
                        return true;
                    }
                    // B01 回归修复（2026-12-12 `27e6a59f` 删 legacy 连招/预输入时连带删掉的拒绝，1.0.0/1.0.1/1.0.2 三版带病）：
                    // CD 未到 ⇒ 单层技（charges ≤ 1，无充能概念）报「技能还在冷却中」并拒绝；
                    // 多层充能技（charges > 1）不在这里拒，留给下面 ChargesAvailable 按剩余层数裁决。
                    // 判据单源在 Core `SkillCooldownGateRules.ShouldRejectOnCooldown`（纯规则可离线测）。
                    // 位置：在引爆窗口之后（引爆/重施优先）、在充能门之前（保持既有相对顺序）。
                    if (SkillCooldownGateRules.ShouldRejectOnCooldown(
                            cooldownRemaining,
                            SkillCostRules.MaxChargesOf(v2Plan.Extras)))
                    {
                        SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.OnCooldown, null);
                        return false;
                    }
                }

                // M8-10：充能层数（P0-1：CD 到期即回层，防「层数用尽 + CD 已过」永久死锁；charges=1 ⇒ 零变化）
                if (SkillCastStateRuntime.ChargesAvailable(soul, skill.Order, v2Plan.Extras, cooldownRemaining) <= 0)
                {
                    SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.NoCharge, null);
                    return false;
                }

                // m8-s07-meteor 片 3：武装态入口（片 1 的 MapPointPickRuntime 当时只有 dd_mappoint 一个入口，
                // 普通玩家根本走不到）。地图选点技按下且**还没有落点** ⇒ 进入选点武装态并取消这一发：
                // 不扣费、不进 CD（本行位置在全部扣费与冷却之前），HUD 提示玩家去大地图中键选点。
                // 判据单源在 Core（SkillMapPointRules.NeedsArming）：声明了 map_point=1 且当前无落点。
                if (SkillMapPointRules.NeedsArming(v2Plan.Targeting.MapPoint, SkillTargetProvider.HasMapPoint))
                {
                    // A-2（片 3.1）：武装态是**可退出**的 toggle —— 规格 §2.2 承诺「必须有明确的进入/退出」。
                    // 已在武装态再按一次 = 取消选点（否则玩家进了选点态只能等 30s 超时，或被迫去点地图）。
                    if (MapPointPickRuntime.IsArmed)
                    {
                        MapPointPickRuntime.Disarm();
                        DouluoPlugin.ShowMsg("陨石选点：已取消（再按技能键可重新开始选点）");
                    }
                    else
                    {
                        MapPointPickRuntime.Arm();
                    }
                    return false;
                }

                // M8-14c：施放前实体预算门（与 10 单消耗门同一层；超预算拒绝施放 + 审计）。
                // 诚实口径（三层权威 §3.1 L3）：本门只防「正常客户端把场景塞爆」，不防改过的客户端
                // （它可以直接跳过本函数）——伤害/位移/位置都是 owner 客户端权威。
                if (!DdEntityBudgetRuntime.AllowsPlannedCast(player, v2Plan, out string budgetDetail))
                {
                    SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.OverBudget, budgetDetail);
                    // §8.12 P2-2 接活：超配额拒绝 = CapReached 的唯一产出路径（枚举死值接活，审计可检索）
                    DdGovernanceAudit.Log("cast_budget_rejected",
                        player != null ? player.GetPlayerName() : "-",
                        v2Plan != null ? v2Plan.SkillId : "-",
                        v2Plan != null ? v2Plan.SkillId : "-",
                        DdEntityOpVerdict.CapReached.ToString(), budgetDetail);
                    return false;
                }

                // v3.2 第 3 步：额度硬闸（施放前、扣费前）。只拦自定义定义——官方技能的计划没有
                // SkillDefV3 分且 IsCustomGrantSkill 为假直接跳过 ⇒ 官方技能零影响。
                // 两层关系口径引用 Core：PlayerBudgetRules.cs 顶部「双闸分层」注释（本侧不重复全文，
                // 防两处副本漂移——钳制与额度谁也不能替代谁，详情以 Core 注释为真源）。
                // 诚实口径（同 M8-14c 实体预算门）：本闸只防正常客户端（客机本地预判省往返），
                // 伤害/位移都是 owner 客户端权威，改过的客户端可跳过本函数；服务器端再判需要
                // 新的施放上行 RPC（换包边界），本单零新 RPC 不新增——缺口归后续单（见 v3.2 简报）。
                if (IsCustomGrantSkill(skill))
                {
                    // S4（全面工坊化 · 波 0）：回查改走**统一定义回查**（用户库 → 内置库 → null，规格 §4.3）。
                    // 为何必改：内置定义虽已入池（合并层），但旧实现只查用户库 ⇒ 内置技恒查不到 ⇒ 本闸
                    // 对它们 fail-open，等于**绕过预算硬闸**（规格 F46-1）。改为回查后，内置技与用户技同受闸。
                    // 注：本闸仍是「客户端本地预判」口径（见上方诚实口径段），本改动只堵「定义查不到」这一个口。
                    SkillDefV3 budgetDef = SkillDefinitionLookup.Find(skill.SkillId);
                    if (budgetDef == null)
                    {
                        // 合并层（内置 + 用户）已入池且同批注册 ⇒ 理论不可达；查不到就判不了，判不了就不改变旧行为
                        // （fail-open：跳过本闸走旧施放路径）。同型先例 CoopSyncManager.RPC_DashAudit
                        // 缺 plan 分支是静默 return（无日志）；本闸日志留证但按 skill_id 去重不刷屏。
                        if (s_auditedBudgetFailOpenIds.Add(skill.SkillId ?? ""))
                        {
                            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] 额度闸查不到定义，跳过（fail-open）：" + (skill.SkillId ?? ""));
                        }
                    }
                    else
                    {
                        float? score = SkillForgeBudget.Score(budgetDef);
                        // H4（2026-12-10 积分片）：审计判据从 PlayerBudgetRules 成长额度模型改读**积分剩余**。
                        // 语义不变：只算分不拒绝，超额度不再等于施放失败；按 skill_id 去重只刷一条审计。
                        if (score.HasValue && score.Value < 0f)
                        {
                                // 单 A · 2026-12-07 方案定案 #9「旧额度闸退役」：预算从「准入门槛」降级为「强度度量」。
                                // 权威通知：dd-backlog/skill-rewrite/deprecation-notice-budget-gate.md（§2 半废弃表首行）。
                                // 本段只算分不拒绝，禁止在此加新拒绝逻辑 —— 不要补拒绝返回、不要补施放失败提示、
                                // 不要新增别的费用/上限判断；余额不足不再等于施放失败（唯一的施放限制只剩魂力/CD 等自身成本）。
                                // 为何删提示：库内大规模负分，每发弹提示等于刷屏噪音。
                                // 2026-12-10 积分片：判据改读剩余积分 < 0（见上），文案固定描述而不是 PlayerBudgetRules 成长额度口径。
                                if (s_auditedBudgetOverIds.Add(skill.SkillId ?? ""))
                                {
                                    if (DouluoPlugin.Log != null)
                                    {
                                        DouluoPlugin.Log.LogWarning("[Skills] 额度闸已退役（只算分不拒绝）："
                                            + (skill.SkillId ?? "") + " 剩余积分 "
                                            + score.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                                            + " 不足，本发照常施放。审计码 "
                                            + SkillCastFailure.SoulBudget.ToString());
                                    }
                                }
                        }
                    }
                }


                // M8-10：放其他技能 = 引导打断源 cast_other（旧行为矩阵下不打断）
                if (SkillProjectiles.IsCharging && SkillProjectiles.CurrentSlot != skill.Slot)
                {
                    SkillProjectiles.NotifyChannelInterrupt(SkillChannelInterruptSource.CastOther);
                    if (!SkillProjectiles.IsCharging) { SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.OnCooldown, null); return false; }
                }

                // M8-10：体力/生命/物品三类新消耗（魂力依旧走下面原有的 SpendSpirit 口径）
                // 预检用「打折后的实际魂力」，否则会被魂力消耗削减被动（SpiritCostPct）误拒
                SkillCostBundle costs = SkillCostRules.Resolve(v2Plan.Extras, SpendSpirit(soul, v2Plan.SpiritCost));
                // 单 C2 精调（魂力投入）：单发魂力 = 上面那份账单的魂力维 + 投入（投入 0 ⇒ 原样返回同一份账单，逐位不变）。
                // 必须紧跟在 Resolve **之后**、ResolveSubstitution/Missing/首扣之前：代付与预检、退费都吃同一份加价后账单。
                costs = TuneInvestmentRuntime.WithInvestment(soul, skill, costs);
                // G26（C7）资源互换 / 双资源付账：**只在 from 维缺口时**由 to 池代付缺口。
                // 顺序不变量：必须在 Resolve 之后、Missing 之前——调整后的账单才进下面既有的
                // Missing（判 to 池付得起、含 MinHpRemain 生命地板）与 PaySecondaryCosts / 魂力扣减，
                // **零第二份支付公式**（转换数学单源 SkillResourceConvertRules，本侧只换账单）。
                // 缺省（extras 无 resource_convert / enabled=false）⇒ 同一账单值原样返回 ⇒ 旧行为逐字节不变。
                // 边界 B-2：造食技魂力走 SoulFoodRules 配方单源（且该分支本就不过 PaySecondaryCosts），
                // 本键显式旁路，免得按调整后账单误判 to 池后又在支付时不用它（假拒绝）。
                if (costs.Stamina > 0f || costs.Hp > 0f || costs.ConsumesItem)
                {
                    SkillCostKind miss = SkillCostRules.Missing(costs, soul.Spirit, player.GetStamina(), player.GetHealth(), CountCostItem(player, costs));
                    if (miss != SkillCostKind.None)
                    {
                        SkillCastFailureFeedback.Report(v2Name, ToFailure(miss), DescribeCost(miss, costs));
                        return false;
                    }
                }

                if (v2Plan.Delivery.Kind == SkillDelivery.ChannelHold)
                {
                    // 通道上下文由通道组件自己持有（SkillProjectiles.s_channel），这里只为满足 out 出参签名
                    SkillExecutionContext channelCtx;

                    if (SkillProjectiles.IsCharging)
                    {
                        if (SkillProjectiles.TryPressChannel(soul, player, skill.Slot)) { soul.Save(); return true; }
                        SkillProjectiles.CancelChannel();
                    }
                    // G26：首扣取**调整后账单**的魂力维（= 折扣后声明魂力 − 被生命/体力代付掉的缺口）。
                    // 未配置转换时 costs.Spirit 就是上面 Resolve 传入的 SpendSpirit(...) 结果 ⇒ 位级同值；
                    // 引导期逐 tick drain（DdPrimitiveChannel）不转换（另单），故此处只影响首扣与退费基数。
                    float holdCost = costs.Spirit;
                    if (soul.Spirit < holdCost) { SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.NoSpirit, "需要 " + holdCost.ToString("0")); return false; }
                    // refine#3 P0-2：体力/生命/物品**先于魂力**扣 —— 物品扣失败时魂力一点没扣（不做半扣 + 回退）
                    if (!PaySecondaryCosts(player, costs))
                    {
                        SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.NoItem, DescribeCost(SkillCostKind.Item, costs));
                        return false;
                    }
                    if (holdCost > 0f) soul.Spirit -= holdCost;
                    // refine#3 P0-1：首扣在「扣费那一刻」作为入参传给 Execute，通道 InitFromPlan 立即可读（不再后置赋值）
                    SkillPrimitiveRunner.Execute(player, soul, v2Plan, skill, out channelCtx, null, holdCost);
                    LastCastContext = channelCtx;
                    soul.Save();
                    return true;
                }

                if (v2Plan.SpecialHandler == SkillSpecialHandler.ConjureFood)
                {
                    SoulFoodRecipeSpec foodSpec;
                    if (!SoulFoodRuntime.TryPrepareConjureCast(v2Plan, soul, v2Name, out foodSpec)) return false;
                    soul.Spirit -= SpendSpirit(soul, foodSpec.SpiritCost);
                    // 防刷铁律：CDR 照常生效但被 20s 下限钳制（Core 规则 ComputeConjureCooldownAfterCdr）
                    float cdrPct = DdBuffs.Get(soul, StatusStat.CooldownPct);
                    soul.SetCooldownAfterCdr(skill.Order,
                        SoulFoodRules.ComputeConjureCooldownAfterCdr(foodSpec.CooldownSeconds, cdrPct));
                    using (SoulFoodRuntime.EnterPrePaidCast())
                    {
                        SkillPrimitiveRunner.Execute(player, soul, v2Plan, skill);
                    }
                    soul.Save();
                    return true;
                }

                // G26：首扣同样取调整后账单的魂力维（未配置转换 ⇒ 与 SpendSpirit 结果位级同值）。
                float castCost = costs.Spirit;
                if (soul.Spirit < castCost) { SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.NoSpirit, "需要 " + castCost.ToString("0")); return false; }
                // refine#3 P0-2：物品/体力/生命先扣，成功后才扣魂力（物品扣失败 ⇒ 魂力零扣，绝不半扣）
                if (!PaySecondaryCosts(player, costs))
                {
                    SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.NoItem, DescribeCost(SkillCostKind.Item, costs));
                    return false;
                }
                soul.Spirit -= castCost;
                // M8-10：充能耗尽才进完整冷却；冷却组同组技一起进冷却（extras 缺省 ⇒ 逐字节旧行为）
                // P0-2：层数在「施放真正成功」之后才扣（Execute 返回 false 不扣层，打断/失败不吃层）
                // m8-s07-meteor 片 3：改用带 ctx 出参的重载——地图选点路径的「落点类拒绝」要在 ctx 上读回来。
                SkillExecutionContext castCtx;
                bool castOk = SkillPrimitiveRunner.Execute(player, soul, v2Plan, skill, out castCtx);
                // m8-s07-meteor 片 3：地图选点落点被拒 = 整发根本没发生 ⇒ **退回魂力、不进冷却、不扣层、
                // 不推进段号、不 arm 槽重绑**（这些全在下面，提前 return 天然跳过）。
                // 范围限制：ctx.RefundOnReject 只由两条「整发根本没发生」的路置真：
                // ① 地图选点路径（TraversalRuntime.RejectMarkedPointCast，Core 判据 ShouldRefundOnMarkedPointReject）；
                // ② B 波 B4 作物系统（批量/简易种植的前置拒绝，见 WorldHookRuntime.BulkPlantOutcome）。
                if (castCtx != null && castCtx.RefundOnReject)
                {
                    RefundSpirit(soul, castCost);
                    soul.Save();
                    return false;
                }
                LastCastContext = castOk ? castCtx : null;
                // 开关技 ON（尘 2026-12-21 拍板）：开启那一刻**不写 CD、不写冷却组**，冷却改为开关结束时才写
                // （手动关 / 自然到期 / 资源耗尽 ⇒ 完整 CD；死亡 / 换魂 / 定义卸载 / 出世界 ⇒ 不写）。
                // 判据单源 = Core SkillToggleRules.IsTogglePlan（extras.toggle.openable ∨ delivery.toggle_origin）。
                bool toggleOnCast = castOk && SkillToggleRules.IsTogglePlan(v2Plan);
                // 赋能·纯次数型（window_type=count，尘拍板）：施放时不写 CD，等次数用完那一刻才写完整 CD
                // （单源判据 SkillEmpowerRules.ShouldDeferCooldownOnCast；耗尽写点 SkillSystem.ApplyEmpowerExhaustCooldown）。
                bool empowerDeferCd = castOk && SkillEmpowerRules.ShouldDeferCooldownOnCast(v2Plan);
                bool skipCastCooldown = toggleOnCast || empowerDeferCd;
                if (castOk && SkillCastStateRuntime.ConsumeCharge(soul, skill.Order, v2Plan.Extras))
                {
                    // 单 C2 精调（魂力投入）不在本行乘：CD 乘区收口在 SoulState.SetCooldown（唯一写 CD 点），
                    // 那里按 skill.Order 找回本技投入再乘——这样三处既有源码锁的锚点（本行原文）保持不变，
                    // 也不会因为多个写 CD 点各乘一次而双算。
                    // legacy 退役批·R2：G24 连招窗口删除 ⇒ 不再有「打折写 CD」分支，恒走满 CD（= 无窗口旧路径）。
                    if (!skipCastCooldown)
                    {
                        soul.SetCooldown(skill.Order, v2Plan.Cd);
                        ApplyCooldownGroup(soul, v2Plan, skill.Order);
                    }
                }
                else if (castOk)
                {
                    // 层数未尽：不进冷却，但冷却组仍需按「本发已用」口径对齐（同组技一起冷静，防用高充能技刷同组）
                    if (!skipCastCooldown)
                        ApplyCooldownGroup(soul, v2Plan, skill.Order);
                }
                // G45（C1）开关技 ON：本发**成功施放**后进入开关态（ON 效果就是上面刚跑过的 v2Plan.Payloads，
                // 不另存第二份 ON 载荷）。开关技 ON 不写 CD（见上方 toggleOnCast）⇒ 冷却在开关结束时才写。
                if (castOk)
                {
                    SkillToggleSpec toggleSpec = SkillToggleRules.ToConfig(v2Plan.Extras != null ? v2Plan.Extras.Toggle : null);
                    if (toggleSpec != null && toggleSpec.Openable)
                        SkillToggleRuntime.Enter(player.GetInstanceID(), v2Plan.SkillId, skill.Order, soul.SoulId, Time.time);
                }
                soul.Save();
                return true;
            }

            // 工单 12：旧主动猜词引擎（18 大类猜词 / 20 定制技手写分支 / 旧散装 eid 分发）已整体退场。
            // 四表（active_skill_defs.csv / skill_presentation.csv 等）缺失、解析失败或存档技能不在表内时，
            // 不再按中文技能名猜效果，而是明确记录警告并给玩家可见提示，避免「技能按不出来」被静默吞掉。
            DouluoPlugin.Log.LogWarning("[Skill] 未找到技能执行计划（V2 四表缺失或技能未注册）：wuhun=" + skill.WuhunId
                + " skill=" + resolved.Name + " skillId=" + (resolved.SkillId ?? "") + " type=" + skill.Type);
            SkillCastFailureFeedback.Report(resolved.DisplayName, SkillCastFailure.DataMissing, null);
            return false;
        }
        // ============================================================================================
        // G45 通用 toggle 框架（G27-C1）—— 宿主接线（ON 在 castOk 段，这里集中 OFF / ticker / 扣租）
        //
        // 分工：算术与判定全在 Core（SkillToggleRules / SkillToggleRuntime / SkillTogglePayloadRegistry），
        // 本区只做三件宿主才有的事：拿 Unity 侧资源值、写 cooldown/血/体力、执行关闭载荷。
        // 缺省契约：extras.Toggle == null / enabled=false ⇒ 三个入口全部首行早退（瞬发技逐字节旧行为）。
        // ============================================================================================

        /// <summary>ticker 复用缓冲（主线程单发；每次 SnapshotActive 先清空）。</summary>
        private static readonly List<SkillToggleSnapshot> s_toggleScratch = new List<SkillToggleSnapshot>(SkillToggleRuntime.MaxStatesPerOwner);

        /// <summary>
        /// 退掉「本技开关名下」的宿主侧持续态（M3 + D7）：增益账本前缀 + empower 窗口 + 伤害重定向档案。
        ///
        /// 手动关断（<see cref="TryHandleToggleOff"/> 步②）与强制退出（<see cref="ForceExitToggle"/>）**共用**这一点：
        /// 两处各写一份必然漏一处（漏了就是「关掉后仍在带载荷」——玩家看不到任何提示的功能残留）。
        ///
        /// 三个半边各自走既有唯一实现，禁在本层再写一份：
        /// · 增益前缀：<see cref="StatusLedger.RemoveBySourcePrefix"/> + <see cref="SkillToggleRules.BuffSourcePrefix"/>
        ///   （本仓该前缀的 RemoveBySourcePrefix 全仓只剩这一处）；
        /// · empower 窗口：<see cref="SkillEmpowerRuntime.Remove"/>（**单键**；ClearOwner 是「该玩家全部赋能态」
        ///   的口径，用在这里会把同玩家其它技正在生效的窗口一起误杀）；
        /// · 伤害重定向档案（D7，2026-12-07）：<see cref="DamageRedirectRuntime.ClearFor"/>——开关期间生效的
        ///   「我受伤时转给建筑」是第三种开关态，不摘就是「关了还在转伤」。它自带身份对号（单槽语义下
        ///   只摘本技登记的那份，不误杀荆棘领域），且覆盖全部退出原因（手动/到期/资源尽/死亡/换魂/定义消失）。
        /// 关闭不扣次、不退窗内已花的魂力/冷却以外的任何东西。
        /// </summary>
        private static void RemoveToggleOwnedState(Player player, SoulState soul, string skillId)
        {
            if (soul != null && soul.Ledger != null)
                soul.Ledger.RemoveBySourcePrefix(SkillToggleRules.BuffSourcePrefix(skillId));
            SkillEmpowerRuntime.Remove(player.GetInstanceID(), skillId);
            SkillSwingTriggerRuntime.Remove(player.GetInstanceID(), skillId);
            DamageRedirectRuntime.ClearFor(soul, skillId);
            // 小机制片 A（缺口 G14）：开关关闭 ⇒ 本技名下的持续域整体解散（delivery=persistent_zone + toggle
            // 的技能，如 W03_A08a / W21_A08a 范围冲击）。域只认自己那条 duration 的到期，不会自己知道开关已退；
            // 不销毁就是「关掉了却还在扣减速/还在打人」。判据单源 = DdEntityLifecycleRules.ShouldRecallOnToggleOff，
            // 销毁走 DdPersistentZone 既有 OnDestroy 路径（领域表 / 实体账本 / 烟幕登记一并反注销）。
            // 本行必须留在本函数内：手动关闭与全部强制退出（死亡/换魂/到期/资源尽/定义消失）共用这一个口。
            if (player != null) DdPersistentZone.RecallOwnedBy(player, skillId);
        }

        /// <summary>
        /// 「再按 = 关闭」唯一入口（在 CastSkill 的冷却门**之前**调用）。
        /// 返回 true = 本次按键已被开关态消费：<paramref name="castStarted"/> 为 true 表示关闭成功并已落盘，
        /// 为 false 表示被 0.4s 切换守卫忽略（整发不生效：不扣费、不进 CD、也不重开）；
        /// 返回 false = 本条不是「已开启的开关技」，调用方继续走原施放全链（ON）。
        /// </summary>
        private static bool TryHandleToggleOff(
            SoulState soul, Player player, LearnedSkill skill, SkillPrimitivePlan plan, string displayName, out bool castStarted)
        {
            castStarted = false;
            SkillToggleSpec spec = SkillToggleRules.ToConfig(plan.Extras != null ? plan.Extras.Toggle : null);

            // 片 4c-3（C2）：v4 开关技无 extras.toggle（B15 toggle 不重建，zone 层接管）⇒ spec == null。
            // 此时「再按 = 关」必须迁到域活性账本，否则 18 条 duration=0 无限域只能等退世界才停（无手动关入口）。
            if (spec == null || !spec.Openable) return TryHandleZoneToggleOff(soul, player, plan, displayName, out castStarted);

            int ownerId = player.GetInstanceID();
            string skillId = plan.SkillId;
            SkillToggleState state;
            if (!SkillToggleRuntime.TryGet(ownerId, skillId, out state))
            {
                // 真 toggle 未开：可能是同技的域载体开着（双轨共存）⇒ 同一条关域入口
                return TryHandleZoneToggleOff(soul, player, plan, displayName, out castStarted);
            }

            float now = Time.time;
            float onSeconds = now - state.ActivatedAt;
            // 三闸之二：0.4s 越切守卫 + 批 3 · P1-5 最短维持（toggle.min_on）——窗口内的「再按」整发忽略
            // （防同帧开→关刷增益；min_on>0 时不足最短维持同样忽略）。
            if (!SkillToggleRules.ShouldAllowOff(onSeconds, spec.MinOnSeconds)) return true;

            // ① （默认哨兵位，尘 2026-12-21 拍板 A）旧「退剩余 CD × off_cd_ratio」已废：ON 不写 CD，
            //    关闭这一刻统一写**完整 CD**（见下方 ④ 的 ApplyToggleEndCooldown，走既有单点 SetCooldown）。
            //    规则函数 RefundSeconds / RemainingAfterOff 保留在 Core 供既有数据/测试，宿主不再消费。

            // ② 先摘本技名下的宿主态（持续增益前缀 + empower 窗口），再执行 off_payloads：off 载荷可能重挂同前缀增益，
            //    反过来（先清后跑）会把刚挂上的抹掉。摘除口径单源 = RemoveToggleOwnedState（强制退出同用一份）。
            RemoveToggleOwnedState(player, soul, skillId);

            // ③ 关闭效果（可空）：旁表计划走既有 ExecutePayloads（吃 G18 乘区与全部语义键，零第二份管线）
            int affected = 0;
            SkillPrimitivePlan offPlan = SkillTogglePayloadRegistry.PlanOf(skillId);
            if (offPlan != null) affected = ExecuteToggleOffPayloads(player, soul, skill, offPlan);

            // ④ 退账本 + 落盘（关闭不扣层；冷却在关闭这一刻才写完整 CD —— 尘 2026-12-21 拍板 A）
            SkillToggleRuntime.Exit(ownerId, skillId);
            // 持续扣魂停回：手动关开关当帧立即恢复回魂。
            SpiritDrainRuntime.Clear(ownerId, "toggle:" + (skillId ?? ""));
            // 探针波 A（dd_togglestate lastExit）：记「玩家主动关」——账本摘除后原因仍可读（零行为变更）
            SkillToggleRuntime.NoteExit(ownerId, skillId, SkillToggleExitReason.Manual, now);
            // 关闭写完整 CD（走既有单点 soul.SetCooldown 吃 CDR 与精调乘区 + 冷却组同口径）
            ApplyToggleEndCooldown(soul, plan, skill.Order, SkillToggleExitReason.Manual);
            soul.Save();
            castStarted = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogDebug("[Toggle] 手动关闭 " + displayName + " / " + skillId
                    + " 开启 " + onSeconds.ToString("0.00") + "s，写完整冷却 "
                    + (plan != null ? plan.Cd.ToString("0.00") : "0") + "s，关闭载荷命中 " + affected);
            }
            return true;
        }

        /// <summary>
        /// 执行关闭载荷：只为 ExecutePayloads 造一个最小上下文（不投送、不演出、不写 CD/段号/媒介）。
        /// 目标选择仍走 <see cref="SkillTargetProvider.SelectTargets"/>（与主链同一张表，含射程/环境门）。
        /// </summary>
        private static int ExecuteToggleOffPayloads(Player player, SoulState soul, LearnedSkill skill, SkillPrimitivePlan offPlan)
        {
            try
            {
                SkillTargetSelection selection = SkillTargetProvider.SelectTargets(
                    player, offPlan.Targeting, 1f, player.transform.position, player.transform.forward, null, null, null);
                if (selection == null) return 0;
                var ctx = new SkillExecutionContext
                {
                    Caster = player,
                    Soul = soul,
                    Plan = offPlan,
                    Skill = skill,
                    Selection = selection,
                    Origin = player.transform.position,
                    Forward = player.transform.forward,
                    AimPoint = selection.AimPoint,
                    DisplayName = offPlan.NameBase ?? "",
                    EffectiveSlot = skill != null && skill.Slot > 0 ? skill.Slot : (offPlan.Slot > 0 ? offPlan.Slot : 1),
                };
                return SkillPayloadExecutor.ExecutePayloads(ctx, selection.Characters, selection.AimPoint, 1f);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Toggle] 关闭载荷执行失败（已按关闭处理，不回滚）: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// 开关技每帧 ticker（DouluoDalu.Update 里 BeastForm.Tick 旁）：只做**强制退出**与持续消耗，
        /// 永远不退 CD（退 CD 只服务手动关闭）。强制退出原因单源：死亡 / 换魂 / max_duration 到期 /
        /// 资源尽 / 定义消失。缺省（账本空）⇒ 首行早退，零开销。
        /// </summary>
        public static void TickToggles(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            // 片 4c-3（四审 A-new-4 R2）：本执法点**只 tick 真 toggle**（v4 恒空，无误杀）。
            // 域条目绝不进这里：v4 无 Extras.Toggle ⇒ 下面的 DefinitionGone 判据会把刚生成的域立刻强行退出。
            if (SkillToggleRuntime.CountTogglesOnly == 0) return;
            int ownerId = player.GetInstanceID();
            float now = Time.time;
            SkillToggleRuntime.SnapshotActiveTogglesOnly(ownerId, s_toggleScratch, now);
            if (s_toggleScratch.Count == 0) return;

            if (player.IsDead())
            {
                ForceExitToggles(player, soul, SkillToggleExitReason.Death);
                return;
            }

            for (int i = 0; i < s_toggleScratch.Count; i++)
            {
                SkillToggleSnapshot snap = s_toggleScratch[i];
                // 换魂：Enter 时记的魂身份与当前不符 ⇒ 强制退（不退 CD）。账本键含 skillId 不含魂身份，
                // 换魂后同一 skillId 可能已是新魂技，必须按记录时的魂身份判。
                if (!string.Equals(snap.SoulId, soul.SoulId ?? "", StringComparison.Ordinal))
                {
                    ForceExitToggle(player, soul, snap.SkillId, SkillToggleExitReason.SoulChanged);
                    continue;
                }

                SkillPrimitivePlan plan;
                if (!SkillPrimitiveRunner.TryGetPlan(snap.SkillId, out plan) || plan == null)
                {
                    ForceExitToggle(player, soul, snap.SkillId, SkillToggleExitReason.DefinitionGone);
                    continue;
                }
                SkillToggleSpec spec = SkillToggleRules.ToConfig(plan.Extras != null ? plan.Extras.Toggle : null);
                if (spec == null || !spec.Openable)
                {
                    ForceExitToggle(player, soul, snap.SkillId, SkillToggleExitReason.DefinitionGone);
                    continue;
                }

                float available = ToggleResourceOf(player, soul, spec.DrainResource);
                float drainSeconds;
                SkillToggleExitReason verdict = SkillToggleRules.ResolveTick(
                    spec, snap.ActivatedAt, snap.NextDrainAt, now, available, out drainSeconds);
                if (verdict != SkillToggleExitReason.None)
                {
                    ForceExitToggle(player, soul, snap.SkillId, verdict);
                    continue;
                }
                if (drainSeconds <= 0f) continue;

                // 收租：先推拍子再扣（TryCollectDrain 返 false ⇒ 本帧已被别处结算过，绝不重复扣）
                float chargedSeconds;
                if (!SkillToggleRuntime.TryCollectDrain(ownerId, snap.SkillId, now, out chargedSeconds)) continue;
                PayToggleDrain(player, soul, snap.SkillId, spec.DrainResource, SkillToggleRules.DrainTickCost(spec.DrainPerSec, chargedSeconds));
            }
        }

        /// <summary>按资源维读当前可用量（只读；扣款在 <see cref="PayToggleDrain"/>）。</summary>
        private static float ToggleResourceOf(Player player, SoulState soul, SkillResourceKind resource)
        {
            switch (resource)
            {
                case SkillResourceKind.Hp: return player.GetHealth();
                case SkillResourceKind.Stamina: return player.GetStamina();
                default: return soul.Spirit;
            }
        }

        /// <summary>扣一拍持续消耗（hp 维钳到 <see cref="SkillCostRules.MinHpRemain"/>，绝不扣死）。</summary>
        private static void PayToggleDrain(Player player, SoulState soul, string skillId, SkillResourceKind resource, float amount)
        {
            if (amount <= 0f) return;
            switch (resource)
            {
                case SkillResourceKind.Hp:
                    float target = player.GetHealth() - amount;
                    if (target < SkillCostRules.MinHpRemain) target = SkillCostRules.MinHpRemain;
                    player.SetHealth(target);
                    break;
                case SkillResourceKind.Stamina:
                    player.UseStamina(amount);
                    break;
                default:
                    soul.Spirit = Mathf.Max(0f, soul.Spirit - amount);
                    // 持续扣魂停回（尘拍板 2026-12-27）：开关技开启期每秒魂力 drain = 「持续扣魂」⇒ 落账；
                    // 关闭（ForceExitToggle / TryHandleToggleOff）显式 Clear；只扣血/体力的开关不落账。
                    if (player != null)
                        SpiritDrainRuntime.Note(player.GetInstanceID(), "toggle:" + (skillId ?? ""), Time.time, SkillToggleRules.DrainTickSeconds);
                    break;
            }
        }

        /// <summary>
        /// 强制退出单条（摘增益 + 退账本 + 留证）。冷却按 reason 单源判据写：
        /// 自然到期 / 资源耗尽 ⇒ 写完整 CD（尘 2026-12-21 拍板 A）；死亡 / 换魂 / 定义卸载 ⇒ 不写。
        /// </summary>
        private static void ForceExitToggle(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)
        {
            // 先取账本记录的 order（CD 写回键），再摘条目（TryGet 只在 Exit 之前读得到）
            SkillToggleState state;
            int order = SkillToggleRuntime.TryGet(player.GetInstanceID(), skillId, out state) && state != null ? state.Order : 0;
            SkillToggleRuntime.Exit(player.GetInstanceID(), skillId);
            // 持续扣魂停回：开关结束当帧立即恢复回魂（尾巴 0 帧）。
            SpiritDrainRuntime.Clear(player.GetInstanceID(), "toggle:" + (skillId ?? ""));
            // 探针波 A（dd_togglestate lastExit）：四种自动关（Expired/Exhausted/Death/SoulChanged/DefinitionGone）
            // 的原因在此留痕——原实现只进 LogDebug（装包 LogLevels 不含 Debug，落不了盘）。零行为变更。
            SkillToggleRuntime.NoteExit(player.GetInstanceID(), skillId, reason, Time.time);
            RemoveToggleOwnedState(player, soul, skillId);
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogDebug("[Toggle] 强制关闭 " + skillId + "：" + reason);
            SkillPrimitivePlan plan;
            if (SkillPrimitiveRunner.TryGetPlan(skillId, out plan)
                && ApplyToggleEndCooldown(soul, plan, order, reason))
                soul.Save();
        }

        /// <summary>强制退出该玩家全部开关态（死亡路径；先抓快照再逐条摘）。
        /// <para>片 4c-3：只清真 toggle（<see cref="SkillToggleRuntime.SnapshotActiveTogglesOnly"/>）。
        /// 域条目的死亡清理由域自身 despawn 链（ShouldDespawn）+ 小 ticker 的 owner 死亡门负责，不双清。</para></summary>
        private static void ForceExitToggles(Player player, SoulState soul, SkillToggleExitReason reason)
        {
            SkillToggleRuntime.SnapshotActiveTogglesOnly(player.GetInstanceID(), s_toggleScratch, Time.time);
            for (int i = 0; i < s_toggleScratch.Count; i++)
            {
                ForceExitToggle(player, soul, s_toggleScratch[i].SkillId, reason);
            }
        }

        // ============================================================================================
        // 片 4c-3（A9 / B-new-5 / 缺口①乙案）：域活性账本的**钩子侧**宿主接线
        //
        // 分工（拍死，禁第二份）：
        // 　　· 35 条 Spawn 域行的 drain 归 DdPersistentZone（B8 已落），本区**不碰**；
        // 　　· 9 条独占钩子行的 drain/duration 由下面这条小 ticker 统一承载。为什么必须是小 ticker：
        // 　　  W16 六行没有任何轮询执行者（WorldHookRuntime 纯静态无 Update、CraftWorkshopRuntime 无 Tick、
        // 　　  CraftAutomationRules 是事件驱动读门）——「钩子自承载」对 6/9 行前提假（B-new-5）。
        // 　　· W13 三行现成轮询门（FootPlatform:185 / AirJump:90,144）保留作自毁消费：本 ticker 只把
        // 　　  条目退掉 ⇒ IsActive 假 ⇒ 它们自己拆板/清次数（不另写销毁调用）。
        // 　　· 小 ticker 还兼两个安全网：SoulId 比对（缺口①乙案：dd_awaken 第 5 路径）与 owner 死亡显式清。
        // ============================================================================================

        /// <summary>钩子小 ticker 复用缓冲（主线程单发；每次快照前清空）。</summary>
        private static readonly List<SkillZoneActivitySnapshot> s_hookZoneScratch =
            new List<SkillZoneActivitySnapshot>(16);

        /// <summary>
        /// `special_handler` 钩子行**成功落地后**的唯一喂入口（A9）：本技带 `toggle_origin=1` 标记键
        /// （= v3 开关技迁移来的 9 行独占钩子）⇒ 向域活性账本 Enter（Source=Hook，drain/duration 从 zone 层取）。
        /// <para>**必须按标记键判别**：`valheim_world_hook` 另有 7 条非 toggle 行共用（W15/W17），
        /// 无条件喂会让「一次性世界钩子」永久挂着活性（HUD 锁豁免 / 状态位 / 工坊活性全错）。</para>
        /// <para>返回 true = 已进账本（调用方可忽略；失败只是「不算开着」，钩子本体照常工作）。</para>
        /// </summary>
        internal static bool FeedHookZoneActivity(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Plan == null) return false;
            DeliveryPlan d = ctx.Plan.Delivery;
            if (d == null || !d.ToggleOrigin) return false;

            int order = ctx.Skill != null ? ctx.Skill.Order : ctx.EffectiveSlot;
            string soulId = ctx.Soul != null ? (ctx.Soul.SoulId ?? "") : "";
            return SkillZoneActivityRuntime.Enter(
                ctx.Caster.GetInstanceID(),
                ctx.Plan.SkillId,
                order,
                soulId,
                Time.time,
                SkillZoneActivitySource.Hook,
                0,
                d.Duration,
                d.DrainSpiritPct,
                d.DrainHpPct,
                d.DrainStaminaPct);
        }

        /// <summary>
        /// 9 条钩子行的 drain / duration / 换魂 / 死亡唯一承载点（DouluoDalu.Update 里
        /// <see cref="TickToggles"/> 旁，且**早于** FootPlatformRuntime.Tick / AirJumpRuntime.Tick 的自毁门）。
        /// 账本无钩子条目 ⇒ 首行早退（零开销）。
        /// </summary>
        public static void TickHookZoneActivity(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            int ownerId = player.GetInstanceID();
            // N1（审察裁决）：早退闸从「有没有钩子条目」改成「有没有任何域活性条目」——
            // 纯 Zone 玩家（18 条 duration=0 无限域）也必须每帧进循环，否则下面的魂变安全网对它们不生效。
            // 开销：每帧最多 MaxEntriesPerOwner=32 条快照遍历，可忽略。
            if (SkillZoneActivityRuntime.CountForOwner(ownerId) == 0) return;

            float now = Time.time;
            SkillZoneActivityRuntime.SnapshotActive(ownerId, s_hookZoneScratch, now);
            bool dead = player.IsDead();

            for (int i = 0; i < s_hookZoneScratch.Count; i++)
            {
                SkillZoneActivitySnapshot snap = s_hookZoneScratch[i];

                // 缺口①乙案（generic 兑底 / N1）：Enter 时记的魂身份与当前不符 ⇒ 退 + 清理。
                // **必须在来源过滤之前**：这条网要覆盖**两种来源**——9 条钩子行（无域 despawn 链）
                // 与 44 条 zone 载体行里的 35 条 Spawn 域（其中 18 条 duration=0 无限域不会自己到期）。
                // 只给 Hook 做等于缺口①只闭合一半：dd_awaken / 任何绕过 SoulResetRules 单收口的第 5 类
                // 身份变更后，无限域会永久残留（admin 可达）。
                // 顺序：Exit 先摘条目 ⇒ CleanupSkillOwnedState 内含 RecallOwnedBy 拆域 ⇒ 域 OnDestroy 时
                // 条目已不在表（且 Destroy 延迟到帧末）⇒ Exit 返 false ⇒ 不双清（与既有「谁成功摘条目谁清理」协议一致）。
                if (!string.Equals(snap.SoulId, soul.SoulId ?? "", StringComparison.Ordinal))
                {
                    EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.SoulChanged);
                    continue;
                }

                if (snap.Source != SkillZoneActivitySource.Hook) continue;   // 域条目：死亡/到期/扣租仍归域自己（防双扣/双到期）

                // ⑤（C 级七审）：owner 死亡——钩子条目无域 despawn 链，ForceExitToggles 又只清真 toggle，
                // 故必须在这里显式清，否则死亡后钩子域永久残留。
                if (dead)
                {
                    EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.Death);
                    continue;
                }

                // max_duration 到期（W16_A03a/A04a duration=30 自动到期 ⇒ IsActive 假 ⇒ 工坊能力同时失效）
                if (SkillZoneActivityRuntime.IsExpired(snap, now))
                {
                    EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.Expired);
                    continue;
                }

                if (!SkillZoneActivityRuntime.HasHookDrain(snap)) continue;
                if (now < snap.NextDrainAt) continue;

                // 先推拍子再扣（与 TickToggles 同序：TryCollect 返 false ⇒ 本帧已被结算过，绝不重复扣）
                float chargedSeconds;
                if (!SkillZoneActivityRuntime.TryCollectHookDrain(ownerId, snap.SkillId, now, out chargedSeconds)) continue;
                if (!PayHookZoneDrain(player, soul, snap, chargedSeconds))
                {
                    // 付不起 ⇒ 解散（与域 drain 失败同一失败边界：提示 + 退条目；域本体由钩子自毁门消费）
                    DouluoPlugin.ShowMsg((snap.SkillId ?? "") + "：" + L.T("custom_spirit_exhausted"));
                    EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.Exhausted);
                }
            }
        }

        /// <summary>
        /// 退一条钩子条目（幂等）并跑清理链（buff 前缀/empower/redirect/flag/工坊能力）。
        /// 显式吃 ticker 的 player/soul 参数（不回落 <c>Player.m_localPlayer</c>：那会让「谁的条目」与
        /// 「清理谁的态」隐式耦合，将来多玩家 tick 路径一开就是清错人）。
        /// </summary>
        private static void EndHookZoneActivity(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)
        {
            if (player == null) return;
            int ownerId = player.GetInstanceID();
            // 先取账本记录的 order（CD 写回键），再退条目
            SkillZoneActivityState state;
            int order = SkillZoneActivityRuntime.TryGet(ownerId, skillId, out state) && state != null ? state.Order : 0;
            if (!SkillZoneActivityRuntime.Exit(ownerId, skillId, 0)) return;
            // 持续扣魂停回：钩子条目结束当帧立即恢复回魂。
            SpiritDrainRuntime.Clear(ownerId, "hook:" + (skillId ?? ""));
            SkillToggleRuntime.NoteExit(ownerId, skillId, reason, Time.time);
            CleanupSkillOwnedState(player, soul, skillId);
            // 钩子条目结束写 CD（尘 2026-12-21 拍板 A）：自然到期 / 资源耗尽 ⇒ 写完整 CD；死亡 / 换魂 ⇒ 不写
            SkillPrimitivePlan plan;
            if (SkillPrimitiveRunner.TryGetPlan(skillId, out plan)
                && ApplyToggleEndCooldown(soul, plan, order, reason))
                soul.Save();
        }

        /// <summary>
        /// 钩子条目一拍扣量（三条 pct 通道，口径与 DdPersistentZone.ChargeDrainTick 逐字一致：
        /// 魂力走 SpendSpirit 折扣 + 余量判；hp 维绝不低于 <see cref="SkillCostRules.MinHpRemain"/>；体力走 UseStamina）。
        /// 返回 false = 付不起 ⇒ 调用方解散。
        /// </summary>
        private static bool PayHookZoneDrain(Player player, SoulState soul, SkillZoneActivitySnapshot snap, float chargedSeconds)
        {
            bool paid = false;
            if (snap.DrainSpiritPct > 0f)
            {
                float cost = SpendSpirit(soul, SkillZoneDrainRules.PerSecond(snap.DrainSpiritPct, soul.SpiritMax));
                if (cost > 0f)
                {
                    if (soul.Spirit < cost) return false;
                    soul.Spirit -= cost;
                    paid = true;
                    // 持续扣魂停回（尘拍板 2026-12-27）：钩子区每秒魂力 drain = 「持续扣魂」⇒ 落账；结束显式 Clear。
                    if (player != null)
                        SpiritDrainRuntime.Note(player.GetInstanceID(), "hook:" + (snap.SkillId ?? ""), Time.time, SkillToggleRules.DrainTickSeconds);
                }
            }
            if (snap.DrainHpPct > 0f && player != null)
            {
                float need = SkillZoneDrainRules.PerSecond(snap.DrainHpPct, player.GetMaxHealth());
                if (need > 0f)
                {
                    if (!SkillZoneDrainRules.CanAfford(need, player.GetHealth(), SkillResourceKind.Hp)) return false;
                    float target = player.GetHealth() - need;
                    if (target < SkillCostRules.MinHpRemain) target = SkillCostRules.MinHpRemain;
                    player.SetHealth(target);
                }
            }
            if (snap.DrainStaminaPct > 0f && player != null)
            {
                float need = SkillZoneDrainRules.PerSecond(snap.DrainStaminaPct, player.GetMaxStamina());
                if (need > 0f)
                {
                    if (!SkillZoneDrainRules.CanAfford(need, player.GetStamina(), SkillResourceKind.Stamina)) return false;
                    player.UseStamina(need);
                }
            }
            if (paid) soul.Save();
            return true;
        }

        /// <summary>
        /// 片 4c-3（A-new-3 / 六审 B-4 / C 级七审④）：**换魂链的域活性清场**（唯一实现，四个宿主调用点共用）。
        /// <para><b>拍死顺序（B-4）</b>：① 先按域账本**逐技 RecallOwnedBy**（把域实体拆掉，防它继续生效）；
        /// ② 再对**每个快照条目无条件**跑 CleanupSkillOwnedState（含 Zone 条目与钩子条目）；
        /// ③ 最后 ClearOwner 工坊账本（:649 零调用点接线）+ ExitOwner 域账本。</para>
        /// <para><b>C-a 的落地形态（审察裁决书偏离 2 理由更正，禁沿用旧表述）</b>：
        /// 「换魂清理永不跳过」由**步②的无条件调用**保证 —— 步②不读 <c>Exit</c> 的返回值，
        /// 每条快照都跑清理。域实体被步①拆掉后 Unity 的 Destroy 延迟到帧末，那时条目已被步②摘掉
        /// ⇒ 域 OnDestroy 里的 Exit 实际返 false ⇒ 那里的清理跳过 = **防双清**，
        /// 而不是「靠 Exit 返 true 才清理」。两处合起来 = 每条技能恰恰清理一次。</para>
        /// <para>幂等：RecallOwnedBy 先出存活表再 Destroy（同帧重入不会2算）；
        /// RemoveToggleOwnedState ⇄ RecallOwnedBy ⇄ OnDestroy 环由 Token 配对 + s_live 出表双闸断开
        ///（SkillSystem:3149 旧环已登记）。</para>
        /// </summary>
        internal static void ClearSkillOwnedStateForSoulChange(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            int ownerId = player.GetInstanceID();
            if (SkillZoneActivityRuntime.CountForOwner(ownerId) > 0)
            {
                float now = Time.time;
                SkillZoneActivityRuntime.SnapshotActive(ownerId, s_hookZoneScratch, now);

                // ① 域载体：先拆域（域结束链会自己跑清理；这里用快照避免拆到一半读脏）
                for (int i = 0; i < s_hookZoneScratch.Count; i++)
                {
                    SkillZoneActivitySnapshot snap = s_hookZoneScratch[i];
                    if (snap.Source != SkillZoneActivitySource.Zone) continue;
                    DdPersistentZone.RecallOwnedBy(player, snap.SkillId);
                }

                // ② 逐条摘 + **无条件**清理（C-a：不看 Exit 返回值，换魂清理永不跳过）。
                //    域对象已被步① Destroy 但真正销毁在本帧末 ⇒ 这里 Exit(0) 先摘条目
                //    ⇒ 域 OnDestroy 里的 Exit 返 false ⇒ 那里不双跑清理。
                //    ⚠ 禁把 CleanupSkillOwnedState 改成 `if (Exit(...)) CleanupSkillOwnedState(...)`：
                //    那会让「没被登记过条目的域」（如同技多域的次实体）残留 buff/flag。
                for (int i = 0; i < s_hookZoneScratch.Count; i++)
                {
                    SkillZoneActivitySnapshot snap = s_hookZoneScratch[i];
                    SkillZoneActivityRuntime.Exit(ownerId, snap.SkillId, 0);
                    SkillToggleRuntime.NoteExit(ownerId, snap.SkillId, SkillToggleExitReason.SoulChanged, now);
                    CleanupSkillOwnedState(player, soul, snap.SkillId);
                }
                s_hookZoneScratch.Clear();
            }

            // ③ 工坊能力账本全清（换魂 = 新身份，旧能力全部作废；域结束链已在①里逐技摘过大部分）
            CraftWorkshopLedger.ClearOwner(ownerId);
            SkillZoneActivityRuntime.ExitOwner(ownerId);
            // 持续扣魂停回：换魂 = 旧身份全部结束 ⇒ 该玩家持续扣魂账整清（回魂立即恢复）。
            SpiritDrainRuntime.ClearOwner(ownerId);
        }

        /// <summary>
        /// 域/钩子条目结束后的**唯一清理链**（片 4c-3③ 落体；本函数是 RemoveToggleOwnedState 的域侧等价）。
        /// 调用面三处：域 OnDestroy（域自身结束）、小 ticker（到期/魂变/死亡/魂尽）、换魂步②（无条件）。
        /// 幂等：每一子步（前缀摘除 / empower 单键摘 / redirect 清 / 单 flag 清 / 工坊逐技移除）重复跑都是空操作。
        /// </summary>
        internal static void CleanupSkillOwnedState(Player player, SoulState soul, string skillId)
        {
            if (player == null || soul == null || string.IsNullOrEmpty(skillId)) return;

            // ① 宿主持续态三物（增益前缀 / empower 窗口 / 伤害重定向）+ 本技名下存活域（RecallOwnedBy）
            RemoveToggleOwnedState(player, soul, skillId);

            // ② 旗标：**按本技 `set_cooldown_or_flag` 载荷声明的 flag 名**逐个清（六审 B21）。
            //    禁无差别 ClearFlags（会误伤他技的瞬态门）。
            //    防御性口径（C 级六审）：TryConsumeFlag 读后即删 ⇒ W16_A03a/A04a 施放后旗标已不在表，
            //    真正的存续态是 CraftWorkshopLedger 条目（由 IsActive 门控）；这里清的是「写了但没人消费」的残留。
            SkillPrimitivePlan plan;
            if (SkillPrimitiveRunner.TryGetPlan(skillId, out plan) && plan != null && plan.Payloads != null)
            {
                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    PayloadPlan p = plan.Payloads[i];
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                    if (string.IsNullOrEmpty(p.FlagRaw)) continue;
                    SkillPrimitiveRunner.ClearFlag(soul, p.FlagRaw);
                }
            }

            // ③ 工坊能力账本：逐技移除（⑦ C 级：新增 RemoveBySkill；ClearOwner 是换魂全清口径）
            CraftWorkshopLedger.RemoveBySkill(player.GetInstanceID(), skillId);
        }

        /// <summary>
        /// 片 4c-3（C2）：**域载体开关技的手动关入口**。v4 开关技无 `extras.toggle` ⇒ 三闸里的
        /// 退 CD / min_on / off_cd_ratio 都无数据可依（禁发明），只保留最核心的两件：
        /// ① 0.4s 越切守卫（<see cref="SkillToggleRules.ShouldAllowOff"/>，防同帧开→关）；
        /// ② 关域清理链（前缀/empower/redirect/flag/工坊能力 + 解散本技名下存活域）。
        /// 返回 true = 本次按键已被开关态消费（<paramref name="castStarted"/> 区分「已关」与「被守卫忽略」）。
        /// </summary>
        private static bool TryHandleZoneToggleOff(
            SoulState soul, Player player, SkillPrimitivePlan plan, string displayName, out bool castStarted)
        {
            castStarted = false;
            if (player == null || soul == null || plan == null || string.IsNullOrEmpty(plan.SkillId)) return false;

            int ownerId = player.GetInstanceID();
            string skillId = plan.SkillId;
            SkillZoneActivityState state;
            if (!SkillZoneActivityRuntime.TryGet(ownerId, skillId, out state)) return false;   // 本条是 ON（首按）

            float now = Time.time;
            float onSeconds = now - state.ActivatedAt;
            if (!SkillToggleRules.ShouldAllowOff(onSeconds, 0f)) return true;   // 越切守卫：整发忽略（不扣费/不重开）

            // 先跑清理链（含 RecallOwnedBy 解散本技名下域），再退条目：
            // 域被 Destroy 后其 OnDestroy 在该帧末才跑，那时 Exit 已无条目 ⇒ 不会二次清理。
            CleanupSkillOwnedState(player, soul, skillId);
            SkillZoneActivityRuntime.Exit(ownerId, skillId, 0);
            // 持续扣魂停回：手动关域当帧立即恢复回魂（域条目由 RecallOwnedBy→BeginFadeAndDestroy 自己摘；
            // 这里补摘可能的钩子条目 key，幂等）。
            SpiritDrainRuntime.Clear(ownerId, "hook:" + (skillId ?? ""));
            SkillToggleRuntime.NoteExit(ownerId, skillId, SkillToggleExitReason.Manual, now);
            // 尘 2026-12-21 拍板 A：手动关域写完整 CD（开启时不写 CD）——同一写点/冷却组口径
            ApplyToggleEndCooldown(soul, plan, state.Order, SkillToggleExitReason.Manual);
            soul.Save();
            castStarted = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogDebug("[Zone] 手动关域 " + displayName + " / " + skillId
                    + " 开启 " + onSeconds.ToString("0.00") + "s，写完整冷却 " + plan.Cd.ToString("0.00") + "s");
            }
            return true;
        }

        // ---------- M8-10 消耗 / 冷却经济辅助（四类消耗 + 冷却组） ----------

        /// <summary>
        /// m8-s07-meteor 片 3：退回本次施放的魂力首扣（地图选点落点被拒时整发作废）。
        /// 为何不退体力/生命/物品：现只有 S07_A03 走这条路径且它未声明任何次要消耗（extras 无 cost_*），
        /// 现实影响为零；退还物品需要重建背包栈序（与并发容器变动竞争），归后续单独处理（已申报）。
        /// 上限钳到 <see cref="SoulState.SpiritMax"/>（含被动/魂骨加成），不制造超上限魂力。
        /// </summary>
        private static void RefundSpirit(SoulState soul, float amount)
        {
            if (soul == null || amount <= 0f) return;
            float max = soul.SpiritMax;
            soul.Spirit = max > 0f ? Mathf.Min(max, soul.Spirit + amount) : soul.Spirit + amount;
        }

        /// <summary>背包里符合本次消耗的 prefab 存量（无物品消耗时返回 0，不遍历背包）。</summary>
        private static int CountCostItem(Player player, SkillCostBundle costs)
        {
            if (player == null || !costs.ConsumesItem) return 0;
            try
            {
                Inventory inv = player.GetInventory();
                return inv != null ? SoulState.CountPrefab(inv, costs.ItemPrefab) : 0;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Cost] count item failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// 扣体力/生命/物品（魂力由调用方另行扣）。缺一不可：调用前必须已过 <see cref="SkillCostRules.Missing"/>；
        /// 物品扣失败（并发/容器变动）时返回 false 并由调用方拒绝施放。
        /// </summary>
        private static bool PaySecondaryCosts(Player player, SkillCostBundle costs)
        {
            if (player == null || costs.IsFree) return true;
            try
            {
                // 物品**最先扣**：背包/容器并发变动导致扣不到时，体力/生命还没被扣（零半扣，无需回退）
                if (costs.ConsumesItem)
                {
                    Inventory inv = player.GetInventory();
                    if (inv == null || !SoulState.ConsumePrefab(inv, costs.ItemPrefab, costs.ItemCount))
                    {
                        return false;
                    }
                }
                if (costs.Stamina > 0f) player.UseStamina(costs.Stamina);
                if (costs.Hp > 0f)
                {
                    float target = player.GetHealth() - costs.Hp;
                    if (target < SkillCostRules.MinHpRemain) target = SkillCostRules.MinHpRemain;
                    player.SetHealth(target);
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Cost] pay failed: " + e.Message);
                return false;
            }
        }


        /// <summary>换载荷日志用：计划载荷块数（零依赖，不读 Unity 对象；不参与任何玩法判定）。</summary>
        private static int CountPlanPayloads(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return 0;
            return plan.Payloads.Count;
        }



        private static SkillCastFailure ToFailure(SkillCostKind kind)
        {
            switch (kind)
            {
                case SkillCostKind.Spirit: return SkillCastFailure.NoSpirit;
                case SkillCostKind.Stamina: return SkillCastFailure.NoStamina;
                case SkillCostKind.Hp: return SkillCastFailure.NoHp;
                case SkillCostKind.Item: return SkillCastFailure.NoItem;
                default: return SkillCastFailure.InvalidParam;
            }
        }

        private static string DescribeCost(SkillCostKind kind, SkillCostBundle costs)
        {
            switch (kind)
            {
                case SkillCostKind.Stamina: return "需要 " + costs.Stamina.ToString("0") + " 体力";
                case SkillCostKind.Hp: return "需要 " + costs.Hp.ToString("0") + " 生命";
                case SkillCostKind.Item: return "需要 " + costs.ItemCount + " 个 " + costs.ItemPrefab;
                default: return null;
            }
        }

        /// <summary>
        /// 开关结束写完整冷却（尘 2026-12-21 拍板 A 唯一宿主写点）：
        /// 是否写由 Core <see cref="SkillToggleRules.ShouldStartCooldownOnExit"/> 单源裁决
        /// （Manual / Expired / Exhausted ⇒ 写；Death / SoulChanged / DefinitionGone / WorldExit / None ⇒ 不写，提前返回）。
        /// 写值 = 完整 CD <c>plan.Cd</c>，走既有唯一写 CD 单点 <see cref="SoulState.SetCooldown"/>（照常吃 CDR 与精调乘区）
        /// + <see cref="ApplyCooldownGroup"/> 同口径。返回 true = 确实写了（调用方按需落盘）。
        /// </summary>
        internal static bool ApplyToggleEndCooldown(SoulState soul, SkillPrimitivePlan plan, int order, SkillToggleExitReason reason)
        {
            if (!SkillToggleRules.ShouldStartCooldownOnExit(reason)) return false;
            if (soul == null || plan == null) return false;
            if (order <= 0) order = plan.Slot > 0 ? plan.Slot : 1;
            soul.SetCooldown(order, plan.Cd);
            ApplyCooldownGroup(soul, plan, order);
            return true;
        }

        /// <summary>
        /// 次数型赋能「次数尚未用完」施放闸门的**账本读取**（尘拍板 2026-12-22；宿主只读账本，判据单源在
        /// Core <see cref="SkillEmpowerRules.IsWindowBlockingRecast"/>）：
        /// 同 owner + skillId 的窗口态若仍 Armed 且还有剩余次数 ⇒ true（本次施放应被拒绝）。
        /// 两本账都要查：命中型 <see cref="SkillEmpowerRuntime"/> 与挥砍触发变体 <see cref="SkillSwingTriggerRuntime"/>
        /// （同一技能按 trigger_point 只落在其中一本；并列查而不是 else-if —— 判据一致，多查一次零成本且不会漏）。
        /// 读口用 TryPeek（顺手懒回收过期条目，与 HUD/探针同一读口）。
        /// 调用面只有 CastSkill 的施放闸门；本方法不写任何状态、不扣费、不写 CD。
        /// </summary>
        private static bool IsEmpowerCountWindowPending(int ownerId, string skillId, float now)
        {
            SkillEmpowerState state;
            if (SkillEmpowerRuntime.TryPeek(ownerId, skillId, now, out state)
                && SkillEmpowerRules.IsWindowBlockingRecast(state, skillId, now)) return true;
            if (SkillSwingTriggerRuntime.TryPeek(ownerId, skillId, now, out state)
                && SkillEmpowerRules.IsWindowBlockingRecast(state, skillId, now)) return true;
            return false;
        }

        /// <summary>
        /// 赋能·纯次数型（window_type=count）次数耗尽写完整冷却（尘拍板；唯一宿主写点）：
        /// 施放时由 CastSkill 按 <see cref="SkillEmpowerRules.ShouldDeferCooldownOnCast(SkillPrimitivePlan)"/> 跳过写 CD；
        /// 命中 / 地形特攻 / 挥砍扣次把剩余次数扣到 0 那一刻，消费路径拿扣前快照的 Order/SkillId 调本方法写**完整 CD**。
        /// 闸门：<see cref="SkillEmpowerRules.ShouldDeferCooldownOnCast(SkillPrimitivePlan)"/> 为假（非纯次数型 / 非赋能 /
        /// 定义已换）⇒ 返回 false 不写（防误给 either/time 窗口重复写 CD）。
        /// 写值 = 该技当前学习记录对应 plan 按魂环年份缩放后的 Cd（与 CastSkill 主路径同口径），走既有唯一写 CD 点
        /// <see cref="SoulState.SetCooldown"/>（吃 CDR 与精调乘区）+ <see cref="ApplyCooldownGroup"/> 同口径。
        /// 返回 true = 确实写了（调用方需 soul.Save()）。
        /// 窗口超时到期 / 被 Remove / 死亡 / 换魂 / 退世界均不调用本方法 ⇒ 不写 CD（尘口径「没用完不进 CD」）。
        /// </summary>
        internal static bool ApplyEmpowerExhaustCooldown(SoulState soul, int order, string skillId)
        {
            if (soul == null || order <= 0) return false;
            LearnedSkill learned = FindLearnedByOrder(soul, order);
            if (learned == null) return false;
            if (!string.IsNullOrEmpty(skillId) && !string.Equals(learned.SkillId, skillId, StringComparison.Ordinal)) return false;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(learned, out plan) || plan == null) return false;
            if (!SkillEmpowerRules.ShouldDeferCooldownOnCast(plan)) return false;
            SkillPrimitivePlan scaled = SkillYearScalingRules.ScaleForYear(plan, EffectiveRingYear(soul, learned));
            soul.SetCooldown(order, scaled.Cd);
            ApplyCooldownGroup(soul, scaled, order);
            return true;
        }

        /// <summary>
        /// 冷却组共享：本技开冷却时，同组其它已学主动技一起进各自 CD（extras 缺省/无组 ⇒ 不遍历，零开销）。
        /// dd_cd 存储口径不变（仍以 Order 为键），不新增存档键。
        /// </summary>
        internal static void ApplyCooldownGroup(SoulState soul, SkillPrimitivePlan plan, int selfOrder)
        {
            if (soul == null || plan == null || plan.Extras == null) return;
            string group = SkillCostRules.NormalizeGroup(plan.Extras.CooldownGroup);
            if (group.Length == 0) return;
            List<LearnedSkill> learned = ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                LearnedSkill other = learned[i];
                if (other == null || !string.Equals(other.Type, SkillIdFormat.TypeActive, StringComparison.Ordinal) || other.Order == selfOrder) continue;
                SkillPrimitivePlan otherPlan;
                if (!SkillPrimitiveRunner.TryGetPlan(other, out otherPlan) || otherPlan.Extras == null) continue;
                if (!SkillCostRules.SharesGroup(group, otherPlan.Extras.CooldownGroup)) continue;
                if (otherPlan.Cd <= 0f) continue;
                // G40 层 3（12 单 e 片，F3 收口）：冷却组写 CD 与主路径同一缩放口径——按「被写技自己」
                // 的魂环年份缩放其 plan（缺省中性 ⇒ 原引用 = 旧行为，基线零变化）。语义闭合：A 配
                // cooldown 曲线 ⇒ 无论谁先放，组写 A 恒用 A 的缩放 CD（此前取注册表原 plan，放 B 时 A 吃原始）。
                SkillPrimitivePlan groupWritePlan = SkillYearScalingRules.ScaleForYear(otherPlan, EffectiveRingYear(soul, other));
                soul.SetCooldown(other.Order, groupWritePlan.Cd);
            }
        }

        // ---------- 兽武魂爪击 ----------
        // 所有权拆分（规则见 Core 层 ClawOwnership）：
        //   form  —— 附体爪（BeastForm.Enter 开启，附体结束释放）
        //   timed —— 30 秒限时爪（ActivateSoulWeapon 开启）
        // 任一方向结束不得清掉另一方仍然有效的爪击；只有双方都释放才真正恢复徒手。
        private static ItemDrop.ItemData.SharedData s_savedUnarmed;
        private static readonly ClawOwnership s_claws = new ClawOwnership();
        private static bool s_clawsApplied;

        // 武魂装备（dd_soulbound）只允许留在玩家自己背包
        // m8-souldeath G3（R1 返工后的定位）：本函数只是**兜底**——它拿不到来源，所以只负责既有
        // 「不允许进容器/物品架/交易」方向；「从容器/坟墓/地面取回」方向由带来源的入口负责
        // （SoulGearDeathPatches 的 DropItem / MoveItemToThis / MoveAll / Pickup 四处）。
        // R1 事故教训（写在这里防回归）：曾在这里用「inv==own 时看 own.ContainsItem(item)」当禁取判据，
        // 在原版 remove-first（InventoryGrid.DropItem:581）与新建克隆（Inventory.Load→:1085）路径上恒假，
        // 导致读档与背包内换格静默销毁装备。此层拿不到来源，禁取判据不得回到这里。
        // SuppressSoulboundTransferGuard：仅由 SoulGearDeathPatches.RestoreStashed 在 try/finally 内置位，
        // 用于 MoveAll 暂存件原格归还（归还目标可能就是容器）。
        internal static bool SuppressSoulboundTransferGuard;

        public static bool AllowSoulboundTransfer(Inventory inv, ItemDrop.ItemData item)
        {
            try
            {
                if (SuppressSoulboundTransferGuard) return true;
                if (!IsSoulboundItem(item)) return true;
                var p = Player.m_localPlayer;
                if (p == null) return true;
                var own = p.GetInventory();
                if (own == null || inv == null || inv == own) return true;
                DouluoPlugin.ShowMsg(L.T("soulbound_no_move"));
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Soul] AllowSoulboundTransfer failed: " + e.Message);
                return true;
            }
        }

        public static bool ClawsActive { get { return s_claws.Active; } }

        private static void ApplyClawShared(SoulState soul, Player player, bool needSnapshot)
        {
            if (soul == null || player == null) return;
            if (player.m_unarmedWeapon == null || player.m_unarmedWeapon.m_itemData == null) return;
            var shared = player.m_unarmedWeapon.m_itemData.m_shared;
            if (shared == null) return;

            // 只在首次进入激活态、且当前不是「爪击克隆体」时快照原始徒手数据：
            // 重入时绝不把已经改成爪子的 shared 再当成原始数据（否则伤害会无限膨胀）。
            if ((needSnapshot || s_savedUnarmed == null) && !BeastFormRules.IsClawName(shared.m_name))
            {
                s_savedUnarmed = shared;
            }
            if (s_savedUnarmed == null) return;

            var sd = CloneByFields(s_savedUnarmed);
            string type = BeastFormRules.ClawDamageType(soul.SoulId);
            // 爪伤单源：TrueBodyAttackDamageRules.ClawDamage（含等级品质倍率 ×1.0~1.3）；禁在此内联公式
            float dmg = TrueBodyAttackDamageRules.ClawDamage(soul.Level, soul.RingsAbsorbed, soul.MasteryPct, soul.SoulId);
            sd.m_damages = ToDamageTypes(type, dmg);
            sd.m_damagesPerLevel = new HitData.DamageTypes();
            sd.m_name = BeastFormRules.ClawNameFor(soul.SoulName);
            player.m_unarmedWeapon.m_itemData.m_shared = sd;
            s_clawsApplied = true;
        }

        // 附体爪：所有权归「附体形态」，BeastForm.Exit 时自动释放（不影响限时爪）
        public static void ActivateFormClaws(SoulState soul, Player player)
        {
            try
            {
                bool needSnapshot = s_claws.BeginForm();
                ApplyClawShared(soul, player, needSnapshot);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ActivateFormClaws failed: " + e.Message); }
        }

        // 30 秒限时爪：所有权归「限时窗口」，附体开/关都不影响它的生命周期
        public static void ActivateClaws(SoulState soul, Player player)
        {
            try
            {
                bool needSnapshot = s_claws.BeginTimed(Time.time, BeastFormRules.ClawTimedSeconds);
                ApplyClawShared(soul, player, needSnapshot);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ActivateClaws failed: " + e.Message); }
        }

        private static void RestoreUnarmed(Player player)
        {
            if (!s_clawsApplied)
            {
                s_savedUnarmed = null;
                return;
            }
            s_clawsApplied = false;
            if (player != null && player.m_unarmedWeapon != null && player.m_unarmedWeapon.m_itemData != null && s_savedUnarmed != null)
                player.m_unarmedWeapon.m_itemData.m_shared = s_savedUnarmed;
            s_savedUnarmed = null;
        }

        // 仅释放「附体爪」所有权：仍存在有效限时爪时不会恢复徒手
        public static void ReleaseFormClaws(Player player)
        {
            try
            {
                if (s_claws.EndForm(Time.time)) RestoreUnarmed(player);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ReleaseFormClaws failed: " + e.Message); }
        }

        // 硬清场（换武魂 / 死亡 / 调试命令）：放弃全部所有权并恢复徒手
        public static void RestoreClaws(Player player)
        {
            try
            {
                s_claws.Reset();
                RestoreUnarmed(player);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("RestoreClaws failed: " + e.Message); }
        }

        // 退出世界 / 重生过渡清场：复位所有静态爪击/真身/武魂护甲状态，避免跨档泄漏
        public static void ResetOnExitWorld(Player player)
        {
            RestoreClaws(player);
            ClearSpirit();
            // 真身武器光膜：退世界/重生兜底还原（无参版本，拿不到 player 也能清；与 EndTrueBody 同句式带日志）
            try { WeaponGlowFx.Clear(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ResetOnExitWorld clear weapon glow failed: " + e.Message); }
            HasSoulArmor = false;
            // M8 装备纪律（m8-equipdiscipline）：退世界/重生复位纪律静态量（锁存旗 + 去抖时钟），防跨档泄漏
            EquipDisciplineRuntime.Reset();
            // 工单 06 切片 B：退出世界/重生过渡复位真身武器字段因子（防跨档泄漏）
            s_trueBodyWeaponFactor = new TrueBodyWeaponFactors(1f, 1f);
            // M5-05 切片 B：退世界/重生兜底清空虚弱快照与机制态（防跨档泄漏）
            TrueBodyWeakness.Reset();
            // M8 真身飞行波：退世界/重生兜底清空飞行 registry（静态活账本，不清就跨档泄漏累计）。
            // 玩家对象随场景销毁，m_flying 跟着一起消失；这里只清静态账本。
            TrueBodyFlight.ResetOnExitWorld(player);
            // A3（需求 §A3）：胶囊碰撞体账本退世界整清（先把原值写回再丢账本，防「留着缩小的胶囊 + 下次重记成原值」的永久缩水）。
            TrueBodyCollider.ResetOnExitWorld();
            // m8-s07-meteor 片 3：陨石演出兜底（播放中切世界/回主菜单 → 销毁控制器、清视觉引用、
            // 撤摔伤账本；不做位置恢复——场景正在拆）。不挂这条就会跨档泄漏一个空引用控制器。
            MeteorDescentRuntime.ResetOnExitWorld();
            // M5-04 切片 S3：退世界/重生兜底销毁所有存活召唤幻影并清空登记表（防跨档泄漏）
            BossMechanicRuntime.ResetOnExitWorld();
            // M8-09：退世界/重生清空实体参数缓存（防旧定义残留）；破盾规格表随 R3a2 的 shatter 键整删
            SkillEntityParamsCache.Clear();
            // G45（C1）开关技：开关态是纯本地内存账本（零 ZDO/RPC），退世界/重生整清（与充能/多段/赋能同链）。
            // 关闭载荷旁表（SkillTogglePayloadRegistry）**不在这里清**：它随定义库重建，重生不重载定义，
            // 跟着清会让重生后的关闭效果永远失效（旁表清场点只有定义加载/回落的四条链）。
            // 探针波 A（dd_caststate）：施放记录随退世界复位（与会话级账本同链，防跨档残留）
            SkillCastProbeRuntime.Reset();
            // 探针波 A：退世界/重生清场前逐条留退出原因（WorldExit 与定义删除的 DefinitionGone 不混口径）
            SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, Time.time);
            SkillToggleRuntime.ClearAll();
            // 持续扣魂停回：退世界/重生整清（与上面两条账本同链；残留条目最坏也只是过期窗内不回魂）。
            SpiritDrainRuntime.ClearAll();
            // 片 4c-3（A-new-3 / C 级七审②）：域活性账本退世界**同链 bare-clear**（v3 平价口径）。
            // 域对象随场景卸载各自 OnDestroy（那时 Exit 返 false ⇒ 分技清理跳过）；退世界全清兑底
            //（buff 自带 duration / Empower.ClearAll / 实体账本 ResetOnExitWorld）⇒ 与 v3 平价残留有界。
            SkillZoneActivityRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, Time.time);
            SkillZoneActivityRuntime.ClearAll();
            // G36（13 单范围 6）：实体句柄账本清空（对象随场景卸载消亡；只清账本不销毁对象）
            DdEntityHandleRuntime.ResetOnExitWorld();
            // 工单 07：退出世界/重生过渡防御性兜底撤销 form:weapon: vitals 增益（与 Ledger.Clear 双保险）
            var soul = SoulState.Local;
            if (soul != null) soul.Ledger.RemoveBySourcePrefix(ArchetypeRules.WeaponSourcePrefix);
            // G44（12 单 c 片）：退世界/重生清槽重绑——主动清、不依赖 GC 时机（SoulState 实例按玩家新建、
            // 退世界置空，CWT 弱键回收时机由 GC 决定，账本语义要求确定性复原；SkillCastStateRuntime.Clear
            // 全仓无调用点的死代码先例）。
            SkillSlotRebindRuntime.Clear(soul);

            // C32 控制递减（W2b-2）：递减账本随退世界/重生清空（纯本地内存计数态，不跨档泄漏；
            // 与 DdEnemyStun/DdEnemyTaunt 同类控制态同链）。注意本链在 DouluoDalu.Update 的
            // `if (!CfgEnabled.Value) return;` 之后，总开关关掉时的残留只会是「无目标命中的陈旧计数」，
            // 由 SkillControlDrRuntime.MaxIdleSeconds/容量上限兜底（进世界后重新按新 ZDOID 计数）。
            SkillControlDrRuntime.Clear();

            // 伤害范围可视化 G3：退世界/重生清瞄准会话（收指示器 + 移除账本）。
            // ⚠ 本条只是「链上有一份」的冗余保险：本链整条在 DouluoDalu.Update 的 `if (!CfgEnabled.Value) return;`
            // 之后（m18 V5 教训）——真正的**不被门控**的落点是 DouluoDalu.cs 里早退门之前那句
            // `if (!inWorld || !CfgEnabled.Value) PreCastAimRuntime.Clear(SoulState.Local);`。
            PreCastAimRuntime.Clear(soul);

            if (player != null)
            {
                try { BeastMorph.ClearTrueForm(player); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("ResetOnExitWorld clear morph failed: " + e.Message); }
            }
        }

        // 每帧协调：死亡提前清场、限时爪到期或附体形态结束时释放对应所有权（互不踩踏）
        public static void TickBeastForm(SoulState soul, Player player)
        {
            if (!s_claws.Active && !s_clawsApplied) return;
            if (player == null || player.IsDead())
            {
                RestoreClaws(player);
                if (soul != null) soul.Ledger.RemoveBySourcePrefix(BeastFormRules.ClawSourcePrefix);
                return;
            }
            bool categoryAllows = soul != null && BeastFormRules.IsBeastLike(soul.SoulCategory);
            if (s_claws.Tick(Time.time, BeastForm.Active, categoryAllows)) RestoreUnarmed(player);
        }

        // ---------- 武魂真身虚影 ----------
        // 统一映射表下沉至 Core 层（BeastFormRules.SpiritPrefab）：武魂 ID 与 wuhun.csv 的 alias
        // 都能归一到真实 prefab，旧 B29~B36 等已裁撤 ID 的死分支已彻底移除。
        public static string SpiritPrefabOf(string soulId) { return BeastFormRules.SpiritPrefab(soulId); }

        private static GameObject s_spirit;

        // 真身期武器字段通道因子（弓弩装填×0.5、盾格挡×1.5；TrueBodyRules.WeaponFactorsFor 唯一真源）。
        // 非真身期恒为 (1,1)；真身开始写入、收尾/死亡/退出世界归位（工单 06 切片 B）。
        private static TrueBodyWeaponFactors s_trueBodyWeaponFactor = new TrueBodyWeaponFactors(1f, 1f);

        // A2（需求 truebody-v1 §A2）：本体隐藏账本**增量扫描**的上次时间戳。
        // 0 = 从未扫过（ShouldScan 视为「该扫」）；真身收尾时归零，下一轮开身立刻扫一次。
        private static float s_visualLedgerScanAt;

        // 魂耗统一入口（工单 06 切片 B）：读账本 SpiritCostPct 折价后返回实际魂力消耗（钳制 ≥0）。
        // 折价纯数学在 Core TrueBodyRules.SpiritCostAfterDiscount（唯一真源），此处只做账本读取；
        // 严禁散写 ×(1-pct/100) 重复倍率。调用方以返回值做「魂力不足」判定并自行扣减 + Save。
        public static float SpendSpirit(SoulState soul, float baseCost)
        {
            if (soul == null) return baseCost;
            float cost = TrueBodyRules.SpiritCostAfterDiscount(baseCost, DdBuffs.Get(soul, StatusStat.SpiritCostPct));
            // M5（P0-7）：spirit_cost_pct 的次数核销 = **魂力真实扣减入口**（不是体力口，也不是 UseStamina 通用口）。
            // 每次计价扣 1 次；0 费（baseCost<=0）不算花魂力，不扣次。
            // 已登记边界（规格 §5.4-5）：本入口也是引导脉动/魂力箭/施法预扣的计价口 ⇒ 这些花销同样扣次；
            // 「计价了但最后没真扣」的场合（魂力不足/施法中止/弓蓄力未出手）也会扣，已在报告挂账。
            if (baseCost > 0f)
            {
                SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.SpiritCostPct, SkillChargeTrigger.SpiritSpend, Time.time);
            }
            return cost;
        }

        // S18（2026-12-17 尘拍板 B07）：W10 法杖 7 档魂耗键读取（档位 = SoulModels.EffectiveTier，觉醒定死）。
        // 档位 → cfg 字段的映射单点在这里（顺序与 SoulModels.ZhNames["W10"] / WeaponSpiritCostRules.TierCostKeys 同序）；
        // cfg 缺失（未绑定/测试态）回落 Core 出厂默认。
        public static float StaffSpiritBaseCost(int tier)
        {
            switch (WeaponSpiritCostRules.ClampTier(tier))
            {
                case 0: return DouluoPlugin.CfgStaffFireballSpiritCost != null ? DouluoPlugin.CfgStaffFireballSpiritCost.Value : WeaponSpiritCostRules.DefaultFireballCost;
                case 1: return DouluoPlugin.CfgStaffIceShardsSpiritCost != null ? DouluoPlugin.CfgStaffIceShardsSpiritCost.Value : WeaponSpiritCostRules.DefaultIceShardsCost;
                case 2: return DouluoPlugin.CfgStaffLightningSpiritCost != null ? DouluoPlugin.CfgStaffLightningSpiritCost.Value : WeaponSpiritCostRules.DefaultLightningCost;
                case 3: return DouluoPlugin.CfgStaffClusterbombSpiritCost != null ? DouluoPlugin.CfgStaffClusterbombSpiritCost.Value : WeaponSpiritCostRules.DefaultClusterbombCost;
                case 4: return DouluoPlugin.CfgStaffFrostOrbsSpiritCost != null ? DouluoPlugin.CfgStaffFrostOrbsSpiritCost.Value : WeaponSpiritCostRules.DefaultFrostOrbsCost;
                case 5: return DouluoPlugin.CfgStaffThunderBloodSpiritCost != null ? DouluoPlugin.CfgStaffThunderBloodSpiritCost.Value : WeaponSpiritCostRules.DefaultThunderBloodCost;
                default: return DouluoPlugin.CfgStaffSpiritCallerSpiritCost != null ? DouluoPlugin.CfgStaffSpiritCallerSpiritCost.Value : WeaponSpiritCostRules.DefaultSpiritCallerCost;
            }
        }

        public static void ClearSpirit()
        {
            if (s_spirit != null) { try { UnityEngine.Object.Destroy(s_spirit); } catch { } s_spirit = null; }
        }

        public static GameObject SpawnSpirit(SoulState soul, Player player)
        {
            try
            {
                if (soul == null || player == null) return null;
                if (DouluoPlugin.CfgSpiritVfx != null && !DouluoPlugin.CfgSpiritVfx.Value) return null;
                ClearSpirit();

                GameObject go = null;
                if (BeastFormRules.IsBeastLike(soul.SoulCategory))
                {
                    Color c = new Color(0.65f, 0.85f, 1f, 1f);
                    string ct = BeastFormRules.ClawDamageType(soul.SoulId);
                    if (ct == "fire") c = new Color(1f, 0.55f, 0.25f, 1f);
                    else if (ct == "frost") c = new Color(0.6f, 0.85f, 1f, 1f);
                    else if (ct == "poison") c = new Color(0.55f, 1f, 0.55f, 1f);
                    else if (ct == "blunt") c = new Color(0.85f, 0.8f, 0.7f, 1f);
                    go = ProcAssets.CreateBeastSilhouette(player.transform, c, 1.6f);
                    if (go != null) go.transform.position = player.transform.position - player.transform.forward * 2.2f;
                }
                else
                {
                    // 器/辅助武魂：按 douluo-v1 05 单 §一.9 拍板，真身不再生成几何方块武器虚影，
                    // 只保留状态光环 + 体型微增 + 增伤（数值机制零改动）。
                    return null;
                }

                var follow = go.AddComponent<DdSpiritFollow>();
                follow.Target = player.transform;
                follow.Offset = new Vector3(0f, 0.3f, -2.2f);
                ProcAssets.MakeTransparent(go, 0.45f);
                // E9（需求 truebody-v1，尘 2026-12-07 拍板）：兜底剪影寿命**跟随本次真身窗口**。
                // 旧实现硬编码 Destroy(go, 25f)：300s 真身里剪影第 25 秒就消失（且 25 已是过时默认值）。
                // 本方法唯一调用点就是 TrueBody 里的「morph 失败 ⇒ 剪影兜底」分支（:3653），
                // 那时 soul.TrueBodyUntil 已写入 ⇒ 剩余秒数就是本次真实窗口；下限 1s 防开身瞬间算出 ≤ 0。
                // 退出/死亡/切魂由 ClearSpirit（:3847）兜底销毁，不依赖本计时器。
                float spiritLifeSeconds = Mathf.Max(1f, soul.TrueBodyUntil - Time.time);
                UnityEngine.Object.Destroy(go, spiritLifeSeconds);
                s_spirit = go;
                return go;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("SpawnSpirit failed: " + e.Message);
                return null;
            }
        }

        // truebody-forceform（尘 2026-12-07 拍板：「真身本来就是武魂强化态」）：开真身时若未开附体，先强制开启。
        // 调用点必须在写 soul.TrueBodyUntil 之前（写入后 Enter 会被「真身期禁附体开启」的门挡回）。
        // 口径边界：
        //   ① 只处理「未开启」这一种；兽/Boss 以外（器/辅助）连调用都不进——本判定走 Core 纯函数 ShouldForceFormOnTrueBody，
        //      否则每个器魂真身都会开一次空调用、再刷一条「强制附体未生效」。
        //   ② 绝不绕过 BeastForm.Enter 自身的拒绝逻辑（非兽武魂 / 玩家死亡等一律由 Enter 自己决定）。
        //   ③ Enter 返回 void，失败判据 = 调用后 Active 仍为 false；失败不阻真身（真身优先），只记一条 warning。
        // 外层 try 兜 Unity 侧异常（如 player 正在销毁时的 MissingReferenceException）；Enter 内部自身已有 catch。
        private static void ForceBeastFormForTrueBody(SoulState soul, Player player)
        {
            if (soul == null) return;
            try
            {
                if (!BeastFormRules.ShouldForceFormOnTrueBody(BeastForm.Active, BeastFormRules.IsBeastLike(soul.SoulCategory))) return;
                // silent: true（truebody-forceform ①）——真身自己紧接着会弹「武魂真身！…」，
                // 两条 Center 提示叠队会把真身文案往后推；只静默文案，特效/吼叫/爪/账本照旧。
                BeastForm.Enter(player, soul, silent: true);
                if (!BeastForm.Active)
                    DouluoPlugin.Log.LogWarning("[TrueBody] 真身前的强制附体未生效（条件不满足，真身继续）：" + soul.SoulId);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[TrueBody] 强制开启附体失败（真身继续）：" + e); }
        }

        // ---------- 武魂真身 ----------
        public static bool TrueBody(SoulState soul, Player player)
        {
            if (soul == null || player == null || player.IsDead()) return false;
            if (soul.Level < 70) { DouluoPlugin.ShowMsg("需要魂师 70 级才能开启武魂真身"); return false; }
            if (Time.time < soul.TrueBodyUntil) { DouluoPlugin.ShowMsg("武魂真身持续中"); return false; }
            if (Time.time < soul.TrueBodyReady) { DouluoPlugin.ShowMsg("武魂真身冷却中（" + (soul.TrueBodyReady - Time.time).ToString("0") + " 秒）"); return false; }
            // 工单 truebody-cfg：真身时长/冷却改为 cfg 可配（[武魂] 真身持续秒数 / 真身冷却秒数）。
            // 本函数内一次性解析两个局部变量，后续 TrueBodyUntil/TrueBodyReady 与所有账本 Duration 全部同源，禁再直读 TrueBodyRules 常量（有源码锁）。
            // cfg 未绑定时传 null（回落 canon 默认），钳位统一走 BalanceClampRules 纯函数。
            float durationSeconds = BalanceClampRules.TrueBodyDurationSeconds(DouluoPlugin.CfgTrueBodySeconds?.Value);
            float cooldownSeconds = BalanceClampRules.TrueBodyCooldownSeconds(DouluoPlugin.CfgTrueBodyCooldownSeconds?.Value);
            // truebody-forceform（尘 2026-12-07）：真身依附于武魂（附体）——未附体则先强制开启。
            // **必须在下面写 TrueBodyUntil 之前**：一旦窗口写入，BeastForm.Enter 会被「真身期禁附体开启」的门
            // （src/BeastForm.cs:58-61）挡回去。那两道门仍归玩家手动操作，本单不改。
            // 开启失败不阻真身（真身优先），只记 warning；本单仅处理「未开启」这一种，不绕过 Enter 的拒绝逻辑。
            ForceBeastFormForTrueBody(soul, player);
            // A1（需求 truebody-v1 §A1）：开启序列可能中途失败，进入本函数前的**窗口原值**必须在这里采样。
            // 特别注意 TrueBodyReady：开身失败**绝不白吃一次 600s 冷却**，回滚要把它还原成进入前的值。
            float prevUntil = soul.TrueBodyUntil;
            float prevReady = soul.TrueBodyReady;
            soul.TrueBodyUntil = Time.time + durationSeconds;
            soul.TrueBodyReady = Time.time + cooldownSeconds;
            // 失败回滚还要还原血量（Health 步会把玩家顶到新上限，失败后再缩回上限就成了白送一次满血）。
            float prevHealth = player.GetHealth();
            bool healthSampled = false;
            // 进度位点（Core TrueBodyOpenStage）：出错时交给 TrueBodyRollbackRules.PlanFor 判定「要回滚哪些步骤」，
            // 宿主只负责执行。位点必须在**进入每一步之前**推进（当步只动了一半也算在内）。
            TrueBodyOpenStage stage = TrueBodyOpenStage.None;
            try
            {
                // 真身开始前必须先采样原始体型基准（否则真身结束会缩回 1 倍）
                BeastForm.EnsureOriginScale(player);
                // A3（需求 §A3）：碰撞体本体原值也必须在**真身放大之前**采样——真身活跃期 TrueBodyCollider
                // 拒绝新建账本（那时读到的可能是已被反除缩小的值，记下来就是永久缩水）。
                TrueBodyCollider.Prepare(player);
                stage = TrueBodyOpenStage.Ledger;
                // 工单 06 切片 B：按 TrueBodyRules 三分类键集逐键写账本（form:truebody:<suffix>，真身全程（时长可配）），
                // 取代旧的单键 +60% DamagePct；辅助档键集为空（无增伤）。
                var tbStats = TrueBodyRules.TrueBodyStatsFor(soul.SoulId, soul.SoulCategory);
                for (int i = 0; i < tbStats.Count; i++)
                {
                    var spec = tbStats[i];
                    soul.Ledger.Apply(new StatusRequest
                    {
                        SourceKey = spec.SourceKey,
                        DisplayName = spec.DisplayName,
                        SourceLabel = soul.SoulName,
                        Stat = spec.Stat,
                        Value = spec.Value,
                        Duration = durationSeconds
                    }, Time.time);
                }
                // M5-03 S4：飞行兽真身滑翔摔伤减免 50%（源键 form:truebody:glide，收尾前缀整体撤销，零新摔伤补丁）。
                if (TrueBodyInputRules.IsWinged(soul.SoulId))
                {
                    soul.Ledger.Apply(new StatusRequest
                    {
                        SourceKey = BeastFormRules.TrueBodySourcePrefix + "glide",
                        DisplayName = "武魂真身·滑翔",
                        SourceLabel = soul.SoulName,
                        Stat = StatusStat.FallDmgReducePct,
                        Value = 50f,
                        Duration = durationSeconds,
                        MaxStacks = 1
                    }, Time.time);
                }
                // 工单 06 切片 C（P5 盾反）：DefenseShield 档真身开始授 1 层 Parry charge（保证可触发弹反）。
                // 窗口真身全程（时长可配）、无反击伤害；源键 form:truebody:shield:parry 由收尾前缀整体撤销。
                // A1 归拢：本段原先写在 SetHealth 之后，现并入 Ledger 段——三段都是同一个 form:truebody: 前缀账本，
                // 归拢后「Ledger 段失败 ⇒ 一次撤账」与位点语义严格一致；写的是 charges、不吃 MaxHp，与满血互不影响。
                var parrySpec = TrueBodyRules.ParrySpecFor(soul.SoulId, soul.SoulCategory);
                if (parrySpec.HasValue)
                {
                    var parryReqs = SkillReactiveRules.BuildRequests(
                        BeastFormRules.TrueBodySourcePrefix + "shield",
                        "武魂真身·盾反",
                        soul.SoulName,
                        durationSeconds,
                        parrySpec.Value.InitialCharges,
                        0f);
                    for (int i = 0; i < parryReqs.Count; i++)
                    {
                        soul.Ledger.Apply(parryReqs[i], Time.time);
                    }
                }
                stage = TrueBodyOpenStage.Health;
                // M5-03 S2 拍板 4：满血进身——必须先写完账本（含兽/Boss MaxHp+50%），GetMaxHealth 才会折入新上限；
                // 再 SetHealth 到新上限 = 满血（吃 MaxHp+50）；不清负面状态（拍板 4 未选清负面）。
                healthSampled = true;
                player.SetHealth(player.GetMaxHealth());
                stage = TrueBodyOpenStage.Weapon;
                // 武器字段通道（弓弩装填/盾格挡）：真身开始写因子并重刷武器生效（非武器档因子恒 1/1）
                s_trueBodyWeaponFactor = TrueBodyRules.WeaponFactorsFor(soul.SoulId, soul.SoulCategory);
                RefreshSoulWeapon(soul, player, false, false);
                stage = TrueBodyOpenStage.Scale;
                // 真身体型倍率：类别感知单源（BeastScaleRules.TrueBodyVisualScaleFor）——
                // 器档（含辅助工具/食物两档，尘拍板 A）= 1.0（人与武器都不放大，视觉走武器/防具光膜 WeaponGlowFx）；
                // 仅兽/Boss = 1.3（视觉零改动）。禁在此处再写裸 1.3f 字面量，一律走规则函数。
                // A1：本步是**可降级步骤**（需求总则 4-b：终局大招不得被纯表现异常否决）。
                // BeastForm.RefreshScale 自己在内部 catch 并记 warning 后正常返回（src/BeastForm.cs:313-322）
                // ⇒ 体型缩放失败不会抛到这里，**也就不会触发外层回滚**，真身照常开启（只是体型没放大）。
                // 外层 try 信封对本步实际是空转；保留裸赋值/调用即可，不额外包 try（包了也只会是永不触发的死分支）。
                BeastForm.TrueBodyScale = BeastScaleRules.TrueBodyVisualScaleFor(soul.SoulId, soul.SoulCategory);
                BeastForm.RefreshScale(player);
                stage = TrueBodyOpenStage.Vfx;
                SpawnVfx("fx_Adrenaline1", player.transform.position + Vector3.up * 1.2f);
                // 真身仪式感（m4-02 切片 C1）：专属音效 + 大号程序化光环双环（兽武魂用附体染色，器武魂用武魂金）
                // A1：原 try/catch 已移除——SpawnVfx / SkillSounds.PlayFile / DdNovaRing.Spawn 内部各自已有 catch，
                // 此处若仍抛异常属于真异常，交给外层失败回滚（不再静默吞掉）。
                Color tint = BeastFormRules.IsBeastLike(soul.SoulCategory)
                    ? BeastForm.TintColor(soul.SoulId)
                    : new Color(1f, 0.85f, 0.45f, 1f);
                SkillSounds.PlayFile(player, "morph_truebody.wav", 0.95f, 0.95f);
                DdNovaRing.Spawn(player.transform.position + Vector3.up * 1.1f, tint, 2.8f, 0.50f);
                DdNovaRing.Spawn(player.transform.position + Vector3.up * 1.1f, tint, 3.6f, 0.85f);
                // 片 6.2（尘 2026-12-03 拍板）：**真身开启不再播「龙王陨石降临」演出**（预兆 + 2s 火球 + 落地冲击音整段删除）。
                // 这段演出当初是「进身仪式感」，实际观感是变身瞬间天上还挂着一颗火球、和真身槽 3 的陨石天降抢戏；
                // 尘决定只保留真身槽 3 那一套（7s 垂直俯冲 + 全队可见火球）。
                // 真身开启仍有的表现：上面的通用特效（fx_Adrenaline1 等）+ 变身音 + 双道冲击环（下方），零空洞。
                stage = TrueBodyOpenStage.Morph;
                bool morph = false;
                if (BeastFormRules.IsBeastLike(soul.SoulCategory))
                {
                    // A1：ApplyTrueForm 内部自带 catch（失败会 ClearTrueForm 后返回 false ⇒ 走兜底剪影），
                    // 这里不再套 catch；若仍抛异常，属于真异常，交给外层失败回滚。
                    morph = BeastMorph.ApplyTrueForm(player, soul);
                }
                if (!morph) SpawnSpirit(soul, player);
                stage = TrueBodyOpenStage.Glow;
                // 器武魂真身视觉（truebody-glow）：体型不放大，改给手持武器/防具覆武魂色光膜（仅本地可见，零同步新增）。
                // 类别守卫 IsVesselArchetype（9 档，含辅助）：仅兽/Boss 真身不贴（视觉零改动）。
                // A1 修订口径（需求总则 4-b）：光膜属**可降级步骤**——WeaponGlowFx.Apply 全文件无 try/catch
                // （src/WeaponGlowFx.cs:60-93），是开身序列里唯一的纯表现 fail-fast 点。在这里降级：
                // 失败只记 warning 并继续开身，绝不因一层光膜否决 300s 终局大招。
                if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))
                {
                    try { WeaponGlowFx.Apply(player, soul.SoulId); }
                    catch (Exception e)
                    {
                        // R2：这里必须有一处**白名单内的直接日志调用**（Gate b 的 HasLoggingInvocation 只认
                        // Log/LogWarning/… 的直接调用，辅助方法 LogTrueBodyDegrade 不在名单内，
                        // 光靠它会让本 catch 被 AST 判为静默、吃掉 catch 棘轮余量）。
                        DouluoPlugin.Log.LogWarning("[TrueBody] 武器光膜降级（真身继续开启）：" + e);
                        // 再走一次统一降级入口：带位点/原因类别，并对「致命步骤被误降级」尖叫。
                        LogTrueBodyDegrade(stage, e);
                    }
                }
                stage = TrueBodyOpenStage.Passive;
                PassiveRuntime.OnTrueBodyStarted(player, soul);
                stage = TrueBodyOpenStage.Input;
                // M5-03 S2：真身输入接管激活（仅兽/Boss 有怪物技映射；器/辅助 IsActive 恒 false）。
                // T4-a（需求 truebody-v1 §E5）：第三个参数 = **本次生效时长快照**，机制槽 CD 缩放与 HUD 环分母都读它。
                TrueBodyInput.Begin(soul.SoulId, soul.TrueBodyUntil, durationSeconds);
                stage = TrueBodyOpenStage.Weakness;
                // 口径卡 §53（尘拍 A2 重进清虚弱）：进身当场清掉旧身残留的 form:weak: 虚弱账本（属性侧）。
                // 与 OnEnded 写账本同前缀单源（TrueBodyWeaknessRules.SourcePrefix）；机制侧仍由 BeginSnapshot 清。
                // 不改 BeginSnapshot 签名（TrueBodyT4DurationRulesTests:125/126 两锁不破）。
                soul.Ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);
                // M5-05 切片 B：进身快照 soulId（避洗练/切魂漂移，OnEnded 按快照取虚弱剖面）
                // T4-a §E5/E2：时长同步进快照（OnEnded 算 10s + d×3% 的虚弱窗，那时局部变量已出作用域，
                // 且 EndTrueBody 开头的 TrueBodyInput.Reset() 已把那边的时间快照清掉）。
                TrueBodyWeakness.BeginSnapshot(soul.SoulId, durationSeconds);
                stage = TrueBodyOpenStage.Glide;
                // M5-03 S4：飞行兽真身滑翔挂载（非飞行兽内部守卫为空操作）。
                TrueBodyGlide.Mount(player, soul.SoulId);
                stage = TrueBodyOpenStage.Flight;
                // M8 真身飞行波（m8-truebodyflight 片 1）：翼兽真身自由飞行挂载（非可飞武魂内部守卫为空操作）。
                // 紧邻滑翔挂载：两者共用同一个生命周期（真身开始 / 收尾），但各自独立管各自的运行时态。
                TrueBodyFlight.Mount(player, soul.SoulId);
                // 裁决④真身期禁持械（truebody-unequip，尘 2026-12-07）：兽/Boss 真身 = 本体形态，
                // 开身当场把手槽手持件收回背包。位点必须在写 TrueBodyUntil / 形态化之后（此时真身窗口已生效，
                // TryGetLocalTrueBodyHandLock 才会判 true）；可降级——卸不下/搬不回都不阻真身，只记 warning。
                // 器/辅助真身不走本段（真身期必须持械）；退出真身也不装回（EndTrueBody 无装回逻辑）。
                int stowedHandItems = TryGetLocalTrueBodyHandLock(player) ? StowHandItemsForTrueBody(player) : 0;
                stage = TrueBodyOpenStage.Notify;
                // 真身开启中央提示（truebody-open-notice）：按类别自动全列当前真身全部增益。
                // 数值/措辞/秒数格式单源 = Core TrueBodyRules.BuildOpenNotice（按 TrueBodyStatsFor / SupportAuraFor /
                // WeaponFactorsFor / ProjectileSpecFor / ParrySpecFor / FoodSpecFor 现算），宿主只传已算好的视觉档、
                // 本次实际生效时长、收回件数——禁止在宿主再写数字/类别表/第二份提示文本。
                // 辅助档同样全列团队光环各项（旧文案只写「团队加成」四个字，现已逐项列出）；旧的单增伤段与辅助独立分支已撤
                //（防「伤害+60%」被账本键集与旧增伤段各列一遍）。
                // 视觉档按类别配词（truebody-words-fallcushion，尘拍板）：词表/类别 switch 单源在 Core
                // TrueBodyRules.VisualWordFor（morph 成功 → 化为本体；兽/Boss morph 失败兜底 → 体型放大；
                // 器档近战/双手/辅助 → 武魂覆刃、弓 → 武魂附弓、弩 → 武魂附弩、法杖 → 武魂附杖、盾 → 武魂覆盾；
                // 护甲没有光 → 空串，提示里不显示视觉词段）。宿主禁手写第二份词表/switch。
                string visualPart = TrueBodyRules.VisualWordFor(soul.SoulId, soul.SoulCategory, morph);
                // 工单 cfg-zh r2 P3①：提示里的秒数读本次实际生效的 durationSeconds（cfg 可配），禁再写死 25。
                // 真身期禁持械（裁决④）：开身当场收回的手持件数并入同一条提示（尾巴由 Core 拼，不单发第二条 Center 消息）。
                DouluoPlugin.ShowMsg(TrueBodyRules.BuildOpenNotice(soul.SoulId, soul.SoulCategory, durationSeconds, visualPart, stowedHandItems));
                return true;
            }
            catch (Exception e)
            {
                // A1：任何一步抛异常都不再吞掉——记 warning（带失败位点）+ 一次性完整回滚 + 明确的失败提示。
                // 回滚决策全部在 Core（TrueBodyRollbackRules.PlanFor，可离线单测），此处只做执行；
                // 禁止在宿主另写一套「要不要清 X」的判断（两套判断迟早打架）。
                DouluoPlugin.Log.LogWarning("[TrueBody] 开启失败（" + TrueBodyRollbackRules.ReasonCategory(stage) + "）：" + e);
                RollbackTrueBody(soul, player, stage, prevUntil, prevReady, prevHealth, healthSampled);
                DouluoPlugin.ShowMsg(TrueBodyRollbackRules.PlayerMessage(stage));
                return false;
            }
        }

        // A1：真身开启失败的一次性完整回滚（需求 truebody-v1 §A1）。
        // 「回滚哪些步骤」的唯一真源在 Core（TrueBodyRollbackRules.PlanFor，可离线单测），本函数只做执行：
        // 逐条 switch，每条单独 try/catch —— 一步坏掉不许拖累其余步骤，否则「完整回滚」名不副实。
        // 参数：prevUntil/prevReady = 进入 TrueBody 前的窗口原值（开身失败绝不白吃一次冷却）；
        //       prevHealth/healthSampled = Health 步之前的血量采样（healthSampled=false 时不动血量）。
        private static void RollbackTrueBody(SoulState soul, Player player, TrueBodyOpenStage failedAt,
            float prevUntil, float prevReady, float prevHealth, bool healthSampled)
        {
            var plan = TrueBodyRollbackRules.PlanFor(failedAt);
            for (int i = 0; i < plan.Count; i++)
            {
                var step = plan[i];
                try
                {
                    switch (step)
                    {
                        case TrueBodyRollbackStep.RestoreWindow:
                            // 先停倒计时：后续步骤再出岔子，玩家也不会看到一个空转的真身窗口。
                            // TrueBodyUntil 走 Core 归一化（过期原值必须变 0，否则下一帧会被 TickTrueBody
                            // 当成「到期」而反手罚虚弱 + 全 CD）；TrueBodyReady 原样填回 = 不白吃冷却。
                            if (soul != null)
                            {
                                soul.TrueBodyUntil = TrueBodyRollbackRules.NormalizeUntilForRestore(prevUntil, Time.time);
                                soul.TrueBodyReady = prevReady;
                            }
                            break;
                        case TrueBodyRollbackStep.ResetInput:
                            TrueBodyInput.Reset();
                            break;
                        case TrueBodyRollbackStep.UnmountGlide:
                            TrueBodyGlide.Unmount(player);
                            break;
                        case TrueBodyRollbackStep.UnmountFlight:
                            // Unmount 内部无条件写 m_flying=false：漏这步就是「开身失败却永久悬空」
                            TrueBodyFlight.Unmount(player);
                            break;
                        case TrueBodyRollbackStep.ResetWeaponFactor:
                            // 通道因子是静态量 + 已烘进物品数据，两步都要收（只归静态量会留下装填×0.5/格挡×1.5）
                            // silent=true（R1-3）：回滚只为刷因子，魂绑武器不存在时不得弹“武魂开启”（把失败装成成功）
                            s_trueBodyWeaponFactor = new TrueBodyWeaponFactors(1f, 1f);
                            if (soul != null) RefreshSoulWeapon(soul, player, false, false, true);
                            break;
                        case TrueBodyRollbackStep.RemoveLedger:
                            if (soul != null) soul.Ledger.RemoveBySourcePrefix(BeastFormRules.TrueBodySourcePrefix);
                            break;
                        case TrueBodyRollbackStep.RestoreHealth:
                            // 撤账后上限已回落，钳一次防超额血；还原到进身前采样值（不是满血）
                            if (player != null && healthSampled) player.SetHealth(Mathf.Min(prevHealth, player.GetMaxHealth()));
                            break;
                        case TrueBodyRollbackStep.EndPassive:
                            PassiveRuntime.OnTrueBodyEnded(soul);
                            break;
                        case TrueBodyRollbackStep.ClearWeaknessSnapshot:
                            // 只清快照、**不施加结束虚弱**：开身失败不该罚玩家（EndTrueBody 走的 OnEnded 会写虚弱，此处刻意不用）
                            TrueBodyWeakness.Reset();
                            break;
                        case TrueBodyRollbackStep.ClearMorph:
                            BeastMorph.ClearTrueForm(player);
                            break;
                        case TrueBodyRollbackStep.ClearSpirit:
                            ClearSpirit();
                            break;
                        case TrueBodyRollbackStep.ClearWeaponGlow:
                            WeaponGlowFx.Clear();
                            break;
                        case TrueBodyRollbackStep.ResetScale:
                            BeastForm.TrueBodyScale = 1f;
                            BeastForm.RefreshScale(player);
                            break;
                        case TrueBodyRollbackStep.RestoreCollider:
                            // A3：胶囊必须写回真身前记录的本体值（不用「除以当前缩放」反算，避免浮点漂移）；
                            // Restore 内部幂等，且仅在账本存在时动作（没反除过就是零操作）。
                            TrueBodyCollider.Restore(player);
                            break;
                    }
                }
                catch (Exception e)
                {
                    // 单步失败：记 warning 且继续跑后续步骤（禁止静默、也不许被一步拖死整轮回滚）
                    DouluoPlugin.Log.LogWarning("[TrueBody] 回滚步骤 " + step + " 失败：" + e.Message);
                }
            }
        }

        // 纯表现步骤降级（需求总则 4-b / A1 修订口径：致命步骤失败 ⇒ 整体回滚；可降级步骤失败 ⇒ 警告继续）。
        // 这里用 Core TrueBodyRollbackRules.IsDegradable 做最后一道自检：万一有人把致命步骤塞进了降级 try
        //（例如账本写账），日志会按「致命步骤被误降级」措辞尖叫，不把致命失败伪装成降级。
        private static void LogTrueBodyDegrade(TrueBodyOpenStage stage, Exception e)
        {
            string tag = TrueBodyRollbackRules.IsDegradable(stage) ? "表现降级" : "致命步骤被误降级";
            DouluoPlugin.Log.LogWarning("[TrueBody] 开身" + tag + "（" + TrueBodyRollbackRules.ReasonCategory(stage) + "）：" + e);
        }

        // 真身收尾统一入口（工单 06 切片 F）：Tick 到期 / 死亡 / 切魂 / 退出世界共用。
        // 武器字段通道因子归 1、账本按 form:truebody: 前缀整体撤销、被动真身链拆除、视觉清场。
        // 不重置 TrueBodyReady（冷却保留，切魂/收尾都不提前解除）；不在此重刷武器（切魂路径已
        // RemoveSoulboundGear 移除武器，此处重刷会误自动召唤并破坏召唤开关态；到期/死亡由调用方单独重刷）。
        public static void EndTrueBody(SoulState soul, Player player)
        {
            TrueBodyInput.Reset();
            TrueBodyGlide.Unmount(player);
            // M8 真身飞行波：真身收尾必须卸飞行态（Unmount 内部无条件写 m_flying=false）——
            // 这一行漏了就是「真身结束还在永久飞行」，是本波的最高危失效点。
            TrueBodyFlight.Unmount(player);
            s_trueBodyWeaponFactor = new TrueBodyWeaponFactors(1f, 1f);
            if (soul != null)
            {
                soul.TrueBodyUntil = 0f;
                // M5-03 S2 拍板 5：结束全 CD——所有 active 槽（含 8/9）按 resolved.Cd 原值进 CD，不经 CDR（惩罚）。
                // 直接写 Cooldowns（key=魂技序号 Order），绝不走 SetCooldown（那会套 CDR 折扣）。
                var learned = ParseLearned(soul.LearnedSkills);
                for (int i = 0; i < learned.Count; i++)
                {
                    var skill = learned[i];
                    if (skill == null || !string.Equals(skill.Type, SkillIdFormat.TypeActive, StringComparison.Ordinal)) continue;
                    float cd = TrueBodyRules.EndAllCooldownSeconds(Resolve(skill).Cd);
                    if (cd > 0f) soul.Cooldowns[skill.Order] = Time.time + cd;
                }
                soul.Ledger.RemoveBySourcePrefix(BeastFormRules.TrueBodySourcePrefix);
                PassiveRuntime.OnTrueBodyEnded(soul);
                // 虚弱空钩子（M5-05 填充 §P5 模板）
                TrueBodyWeakness.OnEnded(soul, player);
            }
            ClearSpirit();
            try { BeastMorph.ClearTrueForm(player); } catch (Exception e) { DouluoPlugin.Log.LogWarning("TrueBody clear morph failed: " + e.Message); }
            // 器真身武器光膜收尾（到期 / 死亡 / 洗练 / dd_setsoul 均过本入口）：还原原材质 + 销毁克隆
            try { WeaponGlowFx.Clear(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("TrueBody weapon glow clear failed: " + e.Message); }
            // 真身结束：若仍在附体中则由 RefreshScale 保持「原始体型 × 附体增幅」，绝不缩回 1 倍
            // A3/R2-3：**必须在缩放归 1 之前**先做回弹探针——此刻玩家根仍带真身缩放，目标几何与位置都是
            // 真身期那一份；若等 RefreshScale 把胶囊捅回本体尺寸，去穿透推力已经发生了。
            // 探针说重叠 ⇒ 进入「待还原」：胶囊保持缩小，由 TickPendingRestore 每帧重试、5s 超时强制写回。
            TrueBodyCollider.PrepareRestore(player);
            BeastForm.TrueBodyScale = 1f;
            BeastForm.RefreshScale(player);
            // A3（需求 §A3）：胶囊碰撞体写回本体值（RefreshScale → Sync 已能还原，这里再做一次硬兜底：
            // 即使 RefreshScale 内部提前抛异常没走到 Sync，碰撞体也不会停在真身期的缩小态）
            TrueBodyCollider.Restore(player);
            // A2：隐藏账本扫描时间戳归零（下一轮开身立刻扫一次；也防跨档 Time.time 回拨）
            s_visualLedgerScanAt = 0f;
        }

        public static void TickTrueBody(SoulState soul, Player player)
        {
            if (player == null) return;
            // A3/R2-3：真身结束但回弹受阻的「待还原」轮询——此刻 soul.TrueBodyUntil 已经归 0/过期，
            // 也不能受下面的 hasState 早退影响，所以必须排在这两处判定之前，且自身不读任何真身状态。
            TrueBodyCollider.TickPendingRestore(player);
            bool dead = player.IsDead();
            bool expired = soul != null && soul.TrueBodyUntil > 0f && Time.time >= soul.TrueBodyUntil;
            bool hasState = (soul != null && soul.TrueBodyUntil > 0f)
                || BeastForm.TrueBodyScale > 1.0001f
                || BeastMorph.TrueActive
                || s_spirit != null;
            if (!hasState)
            {
                // 无真身态兜底：若光膜仍残留（异常路径绕过 EndTrueBody）则还原，绝不把克隆材质留在武器上
                if (WeaponGlowFx.Active) WeaponGlowFx.Clear();
                return;
            }
            if (dead || expired)
            {
                EndTrueBody(soul, player);
                // 真身到期/死亡：武器仍存在，按归 1 后因子重刷一次（真身期装填/格挡因子还原）
                if (soul != null) RefreshSoulWeapon(soul, player, false, false);
                if (dead && !BeastForm.Active) BeastForm.ResetOriginScale();
                return;
            }
            // A2（需求 truebody-v1 § A2）：真身期换/拔/收武器会新建（或重新点亮）Renderer，开身那一刻的隐藏账本只记一次
            // ⇒ 隐形身体旁浮着一把剑。这里做**低频增量**扫描：频率 = Core TrueBodyVisualLedgerRules.ScanIntervalSeconds
            // （0.1s / 10Hz）。为什么不是每帧：玩家 Visual 子树约 30~80 个 Transform，GetComponentsInChildren 每次要走
            // 一遍层级并分配一个数组；10Hz 相对 60fps 省 6 倍，而漏隐窗口最多 6 帧——换装本身带出鞘动画，肉眼不可察。
            // 节流/处置/合法性全部在 Core（纯函数、可离线单测），此处只执行；真正是否在藏由 BeastMorph 账本键决定（O(1) 早退）。
            if (soul != null && Time.time < soul.TrueBodyUntil
                && TrueBodyVisualLedgerRules.ShouldScan(Time.time, s_visualLedgerScanAt, TrueBodyVisualLedgerRules.ScanIntervalSeconds))
            {
                s_visualLedgerScanAt = Time.time;
                int visualAppended = BeastMorph.RefreshHiddenVisuals(player);
                if (visualAppended > 0)
                {
                    DouluoPlugin.Log.LogInfo("[TrueBody] 本体隐藏账本追加 " + visualAppended + " 个 Renderer（真身期换装）");
                }
            }
            // A3-2（需求 §A3）：卡住逃生兜底——真身期按住方向键却持续不动 ⇒ 临时再缩一档胶囊帮玩家脱困。
            // 判定/阈值/防抖全在 Core（TrueBodyStuckEscapeRules，纯函数可离线单测），宿主只做计时、读写与提示。
            TrueBodyCollider.TickEscape(player, soul);
            // 器真身期光膜刷新守卫（换武器 / 双手切换 / 收起后重拔）：引用失配才重建，其余零操作
            if (soul != null && Time.time < soul.TrueBodyUntil
                && BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))
            {
                try { WeaponGlowFx.Tick(player, soul.SoulId); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("TrueBody weapon glow tick failed: " + e.Message); }
            }
        }

        // ---------- 器武魂召唤 / 兽武魂附体 ----------
        public static void ActivateSoulWeapon(SoulState soul, Player player)
        {
            if (soul == null || player == null || player.IsDead()) return;
            if (!soul.IsAwakened) { DouluoPlugin.ShowMsg("尚未觉醒武魂"); return; }
            if (soul.SoulCategory == "weapon")
            {
                // 开关式：已有武魂装备则收起（从背包消失），没有则召唤
                if (HasSoulbound(player))
                {
                    RemoveSoulboundGear(player);
                    DouluoPlugin.ShowMsg("武魂已收起");
                    return;
                }
                if (soul.SoulId == "W11" || soul.SoulId == "W12" || soul.SoulId == "W13")
                {
                    RefreshSoulArmor(soul, player, true, true);
                    // 工单 07（B2）：vitals 专精增益只在护甲真正创建成功后才挂载。
                    // 进入本分支前已确认 HasSoulbound==false，因此刷新后再次 HasSoulbound
                    // 即等价于「dd_soulbound 护甲已真实落包」（W11~W13 护甲同样写 dd_soulbound
                    // 标记，HasSoulbound 对护甲返回 true）；满包创建失败时绝不给幽灵增益。
                    // 先清后写，防切魂/重复开魂残留旧条目（收起路径由 RemoveSoulboundGear 统一清）。
                    if (HasSoulbound(player)) ApplyArchetypeWeaponBonus(soul, player);
                    return;
                }
                string prefab = TierPrefab(soul);
                if (string.IsNullOrEmpty(prefab)) { DouluoPlugin.ShowMsg("该武魂暂不支持召唤"); return; }
                RefreshSoulWeapon(soul, player, true, true);
                // 工单 07（B2）：武器分支同口径 —— 仅在 dd_soulbound 武器真实落包后才挂 vitals 增益
                if (HasSoulbound(player)) ApplyArchetypeWeaponBonus(soul, player);
            }
            else
            {
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = BeastFormRules.ClawSourceDamage,
                    DisplayName = "兽魂爪击",
                    SourceLabel = soul.SoulName,
                    Stat = StatusStat.DamagePct,
                    Value = 30f,
                    Duration = BeastFormRules.ClawTimedSeconds
                }, Time.time);
                ActivateClaws(soul, player);
                DouluoPlugin.ShowMsg("兽魂爪击：" + soul.SoulName + "（伤害 +30%，" + BeastFormRules.ClawTimedSeconds.ToString("0") + " 秒）");
            }
        }

        // 工单 07 → M8 点数池波：开武魂加值（form:weapon: 源前缀，**先清后写**防残留）。
        // 维度集随模板（近战/弓弩/法杖/甲/盾/辅助）变化；逐维口径与写入门禁（0/NaN/±Inf 不入库）
        // 单源在 Core：SoulGrowthRules.ApplyBonusToLedger（宿主不再自写循环，行为测试直接接生产 helper）。
        // 器侧调用点实参恒为 float.PositiveInfinity（器武魂加值无时限；helper 对器侧有限时长整次拒写）。
        // 生命一律走定值 MaxHpFlat（旧 form:weapon:hp_max 的 MaxHpPct 口径已废）。
        private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)
        {
            if (soul == null || player == null || player != Player.m_localPlayer) return;
            soul.Ledger.RemoveBySourcePrefix(ArchetypeRules.WeaponSourcePrefix);

            var lockedConfig = config ?? DouluoPlugin.BuildSoulGrowthConfig();
            // 盾的模板随**当前底座**分流（弹反底座 5:2:2:3 / 无弹反底座 5:4:2:2），所以必须把底座传下去：
            // 底座 = 觉醒时随机定死（SoulModels.ModelTier），不随等级变；传 EffectiveTier 与武器 prefab 完全同源。
            SoulGrowthBonus growth = ArchetypeRules.VitalBonusFor(
                soul.SoulId, soul.SoulCategory, soul.Level, SoulModels.EffectiveTier(soul), lockedConfig);
            if (!string.IsNullOrEmpty(growth.FallbackNote))
            {
                DouluoPlugin.Log.LogWarning("[SoulGrowth] 开武魂 " + soul.SoulId + "：" + growth.FallbackNote);
            }

            // 逐维写入（门禁/口径全在 Core）：器侧条目永久 ⇒ duration 实参恒 float.PositiveInfinity，
            // 宿主方法体内不得出现其它 float 字面量（源码锁正向扫描钉死，防「散写实数/改有限时长」复活）。
            int written = SoulGrowthRules.ApplyBonusToLedger(
                soul.Ledger, growth, ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, soul.SoulName, Time.time);
            // helper 拒写（-1 = 前缀/时长/模板口径不符）不得静默：拒写后账本零条目，玩家看到「开武魂没加值」
            // 但日志一片安静，属「静默失败」债（M8 教训：解析≠消费/写了没人调），故显式报错。
            if (written < 0)
            {
                DouluoPlugin.Log.LogError("[SoulGrowth] 器武魂加值被 Core 写入入口拒收（前缀/时长/模板口径不符）："
                    + soul.SoulId + " 模板 " + growth.Template + "，本次写入 0 条");
            }
        }

        // ---------- M8 武魂成长加值重算：三条挂点的统一出口 ----------
        // 挂点：① SoulState.OnLevelUp ② SoulRing.AbsorbYear 成功段 ③ DouluoDalu.Update 的 60 帧 reconciler。
        // 器路径：HasSoulbound 门禁（无 dd_soulbound 真实落包则不加值，也不清现值）；
        // 兽路径：仅附体中重算，且**只传剩余时长**（见 BeastForm.ReapplyBonus 契约）；
        // 爪路径：按当前等级/环数重算爪伤害（销历史「爪快照债」）。
        // 返回值 = 本次是否真的写入了某条形态（reconciler 据此决定要不要记快照）。
        public static bool RefreshArchetypeVitals(SoulState soul, Player player)
        {
            return RefreshArchetypeVitals(soul, player, DouluoPlugin.BuildSoulGrowthConfig());
        }

        public static bool RefreshArchetypeVitals(SoulState soul, Player player, SoulGrowthConfig config)
        {
            try
            {
                if (soul == null || player == null || !soul.IsAwakened) return false;
                bool applied = false;
                var lockedConfig = config ?? DouluoPlugin.BuildSoulGrowthConfig();

                if (soul.SoulCategory == "weapon")
                {
                    // HasSoulbound 门禁：护甲/武器真实落包才算「已开着武魂」，否则不写幽灵加值
                    if (HasSoulbound(player))
                    {
                        ApplyArchetypeWeaponBonus(soul, player, lockedConfig);
                        // m8-shieldparry：武器**字段**（盾格挡值/移速/弹反倍率）也必须跟着重算。
                        // 为何要在这里补：ApplyArchetypeWeaponBonus 只写账本；而 EnsureSoulGear 的 60 帧修复在
                        // 「名字已是武魂· 且 dd_stats 标记未变」时直接跳过 ⇒ 只改 cfg（不升级也不吸环）时
                        // 旧版会一直用着旧的格挡系数/弹反兑换率。这里补一次 RefreshSoulWeapon 就把
                        // 升级 / 吸环 / cfg 签名变化三条路径统一覆盖（函数内部仅重套 ApplySoulStats，
                        // prefab 未变时不造新件、不弹提示、不递归）。
                        RefreshSoulWeapon(soul, player, false, false);
                        applied = true;
                    }
                }
                else if (BeastFormRules.IsBeastLike(soul.SoulCategory) && BeastForm.Active)
                {
                    BeastForm.ReapplyBonus(player, soul, lockedConfig);
                    applied = true;
                }

                // 爪击重算（snapshot 不重采：needSnapshot=false，仅在 s_savedUnarmed 为空时才快照）
                if (s_claws.Active)
                {
                    ApplyClawShared(soul, player, false);
                    applied = true;
                }

                return applied;
            }
            catch (Exception e)
            {
                // 带上下文（武魂/等级/环数）：这条日志是端内定位「重算失败」的唯一线索，裸 e.Message 读不出是哪个武魂
                DouluoPlugin.Log.LogWarning("RefreshArchetypeVitals failed: "
                    + (soul != null ? soul.SoulId : "?") + "（Lv" + (soul != null ? soul.Level : -1)
                    + "，环 " + (soul != null ? soul.RingsAbsorbed : -1) + "） -> " + e.Message);
                return false;
            }
        }

        // 60 帧 reconciler（每约 1 秒）：等级 / 已吸环数 / [武魂成长] cfg 全键快照 三者任一变化才重算。
        // 快照存在新的 RuntimeState 字段（HasSoulGrowthSignature/LastSoulGrowth*），不得复用
        // LastAppliedStaminaBonus（体力被动通道，语义与节拍均不同）。
        // 只在「真写入过形态」时才记快照：未开武魂/未附体时不记账，形态出现后下一秒自然补算。
        public static void ReconcileArchetypeVitals(SoulState soul, Player player)
        {
            try
            {
                if (soul == null || player == null) return;
                SoulGrowthConfig config = DouluoPlugin.BuildSoulGrowthConfig();
                string signature = SoulGrowthRules.Signature(config);
                PassiveRuntimeState st = soul.RuntimeState;
                // 底座（ModelTier）进守卫：塔盾 ↔ 圆盾互换时等级/环数都可以没变，但模板、格挡系数、
                // 移速、弹反倍率全要跟着换（Standards M3）。哨兵与武器 prefab 同源：SoulModels.EffectiveTier。
                int tier = SoulModels.EffectiveTier(soul);
                if (!SoulGrowthRules.ShouldRecompute(st.HasSoulGrowthSignature, st.LastSoulGrowthLevel, st.LastSoulGrowthRings,
                        st.LastSoulGrowthTier, st.LastSoulGrowthSignature, soul.Level, soul.RingsAbsorbed, tier, signature))
                {
                    return;
                }
                if (!RefreshArchetypeVitals(soul, player, config)) return;
                st.HasSoulGrowthSignature = true;
                st.LastSoulGrowthLevel = soul.Level;
                st.LastSoulGrowthRings = soul.RingsAbsorbed;
                st.LastSoulGrowthTier = tier;
                st.LastSoulGrowthSignature = signature;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("ReconcileArchetypeVitals failed: "
                    + (soul != null ? soul.SoulId : "?") + "（Lv" + (soul != null ? soul.Level : -1)
                    + "，环 " + (soul != null ? soul.RingsAbsorbed : -1) + "） -> " + e.Message);
            }
        }

        // 魂力弹道用的投射物 prefab：优先取原版弹药自身的 m_attackProjectile（原版就是用它生成
        // 飞行物），其次取弹药物品 prefab 本身，最后才查 ZNetScene。返回 null 表示找不到。
        public static GameObject SpiritProjectilePrefab(string soulId)
        {
            string itemName = soulId == "W08" ? "BoltIron" : "ArrowWood";
            GameObject itemPrefab = null;
            try
            {
                if (ObjectDB.instance != null) itemPrefab = ObjectDB.instance.GetItemPrefab(itemName);
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] SpiritProjectilePrefab failed: " + e.Message); itemPrefab = null; }
            if (itemPrefab != null)
            {
                try
                {
                    var drop = itemPrefab.GetComponent<ItemDrop>();
                    if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null
                        && drop.m_itemData.m_shared.m_attack != null
                        && drop.m_itemData.m_shared.m_attack.m_attackProjectile != null)
                        return drop.m_itemData.m_shared.m_attack.m_attackProjectile;
                }
                catch { }
                // 原版箭矢 prefab 自己就带 Projectile 组件
                try { if (itemPrefab.GetComponent<Projectile>() != null) return itemPrefab; } catch { }
            }
            try
            {
                if (ZNetScene.instance != null)
                {
                    var byName = ZNetScene.instance.GetPrefab(itemName);
                    if (byName != null) return byName;
                }
            }
            catch { }
            return null;
        }

        // 背包里是否有指定弹药键的「弹药类」物品（$ammo_arrows / $ammo_bolts）
        // 必须排除武器本身：弓/弩自己的 m_shared.m_ammoType 也是 $ammo_arrows/$ammo_bolts，
        // 之前只比对 ammoType 会把当期弓自己算成「有箭」，导致永远不走魂力弹道
        public static bool HasAmmoType(Player p, string ammoType)
        {
            try
            {
                if (p == null || string.IsNullOrEmpty(ammoType)) return false;
                var items = p.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null) continue;
                    var t = it.m_shared.m_itemType;
                    if (t != ItemDrop.ItemData.ItemType.Ammo && t != ItemDrop.ItemData.ItemType.AmmoNonEquipable) continue;
                    if (it.m_shared.m_ammoType == ammoType) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool HasRealArrow(Player p)
        {
            return HasAmmoType(p, "$ammo_arrows") || HasAmmoType(p, "$ammo_bolts");
        }

        public static bool HasSoulbound(Player player)
        {
            if (player == null) return false;
            try
            {
                var items = player.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it != null && it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound")) return true;
                }
            }
            catch { }
            return false;
        }

        // 器武魂分级模型：档位表已抽到 src/Core/SoulWeaponTiers.cs（纯规则），此处只做 Unity 侧适配。
        // 顺序必须与 SoulModels.ZhNames 对齐，由 tests/SoulWeaponTiersTests.cs 锁死，避免再次漂移（Bug #8）。
        // m8-cleanup：等级驱动档位链废案（TierIndex(soulId,level) / TierPrefab(soulId,level) /
        // WeaponPrefab(soulId) / ArmorPrefab(soulId,level)）已删除——档位自 0.18.0 起由觉醒随机定死
        // （SoulState.ModelTier / EffectiveTier），等级链只剩 Core 纯函数供测试对账。

        // 基于觉醒定死的基础模型（EffectiveTier），不随等级变
        public static string TierPrefab(SoulState soul)
        {
            if (soul == null) return null;
            return SoulWeaponTiers.WeaponPrefabAt(soul.SoulId, SoulModels.EffectiveTier(soul));
        }

        public static string ArmorPrefab(SoulState soul)
        {
            if (soul == null) return null;
            return SoulWeaponTiers.ArmorPrefabAt(soul.SoulId, SoulModels.EffectiveTier(soul));
        }

        // ---------- 武魂武器：只借模型，不继承原版数值 ----------

        public static T CloneByFields<T>(T src) where T : class, new()        {
            var dst = new T();
            var fields = typeof(T).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < fields.Length; i++)
            {
                try { fields[i].SetValue(dst, fields[i].GetValue(src)); } catch { }
            }
            return dst;
        }

        private static string MainDamageType(HitData.DamageTypes d)
        {
            var v = new SoulWeaponRules.DamageVector(d.m_blunt, d.m_slash, d.m_pierce, d.m_fire, d.m_frost, d.m_poison, d.m_lightning, d.m_spirit);
            return SoulWeaponRules.MainDamageType(v);
        }

        // DamageVector → 原版 DamageTypes（8 口径 + 工具分量统一走 Core 纯规则）
        // S9a（B08/B09）：m_chop / m_pickaxe 必须一并写回——树只吃 chop、矿只吃 pickaxe，
        //   少写这两个字段 ⇒ 砍树/挖矿对免疫表总伤为 0（B08/B09 真因）。ToVector 的 8 口径向量
        //   这两个字段为 0 ⇒ ToDamageTypes 路径（徒手/真身普攻）写入 0，逐位等价旧行为。
        private static HitData.DamageTypes VectorToDamageTypes(SoulWeaponRules.DamageVector v)
        {
            var d = new HitData.DamageTypes();
            d.m_blunt = v.BluntValue;
            d.m_slash = v.SlashValue;
            d.m_pierce = v.PierceValue;
            d.m_chop = v.ChopValue;
            d.m_pickaxe = v.PickaxeValue;
            d.m_fire = v.FireValue;
            d.m_frost = v.FrostValue;
            d.m_poison = v.PoisonValue;
            d.m_lightning = v.LightningValue;
            d.m_spirit = v.SpiritValue;
            return d;
        }

        // 主伤类型 + 数值 → 原版 DamageTypes（未命中类型则全 0）
        // internal（P3 起）：真身普攻（BeastAttackRuntime.ApplyOurDamage）要复用同一条「类型+数值 → DamageTypes」
        // 转换，禁在宿主另抄一份 VectorToDamageTypes（两份一旦漂移就会出现「同一类型两套落值」的静默分叉）。
        internal static HitData.DamageTypes ToDamageTypes(string mainType, float amount)
        {
            return VectorToDamageTypes(SoulWeaponRules.ToVector(mainType, amount));
        }

        // B6（规格 §2.6 K7）：12 分量 → 原版 DamageTypes（真身多分量分配结果写回用；逐字段搬运不计算）。
        // 与上一重载并列存在：旧重载逐字不动（ToolDamageWiringLockTests 锁⑦ 钉它仍走 8 口径向量、
        // 不写 m_chop/m_pickaxe）；本重载把 Core `TrueBodyDamageSplitRules.Resolve` 的输出 12 分量
        // 原样搬回 HitData.DamageTypes（宿主仍禁另抄转换：转换单源留在 SkillSystem）。
        internal static HitData.DamageTypes ToDamageTypes(TrueBodyDamageVector v)
        {
            var d = new HitData.DamageTypes();
            d.m_damage = v.Damage;
            d.m_blunt = v.Blunt;
            d.m_slash = v.Slash;
            d.m_pierce = v.Pierce;
            d.m_chop = v.Chop;
            d.m_pickaxe = v.Pickaxe;
            d.m_fire = v.Fire;
            d.m_frost = v.Frost;
            d.m_lightning = v.Lightning;
            d.m_poison = v.Poison;
            d.m_spirit = v.Spirit;
            d.m_nonPlayer = v.NonPlayer;
            return d;
        }

        private static bool HasAnyAttackEitr(Attack atk)
        {
            return atk != null && (atk.m_attackEitr != 0f || atk.m_attackEitrAdd != 0f || atk.m_drawEitrDrain != 0f || atk.m_reloadEitrDrain != 0f);
        }

        private static void ClearAttackEitr(Attack atk)
        {
            if (atk == null) return;
            atk.m_attackEitr = 0f;
            atk.m_attackEitrAdd = 0f;
            atk.m_drawEitrDrain = 0f;
            atk.m_reloadEitrDrain = 0f;
        }

        // 把原版武器的数值清空，只保留模型/动画；伤害由武魂等级/契合度/魂环决定
        private static float ParseFloat(string s)
        {
            float v;
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0f;
        }

        // 射速加成（拉弓/上弦）：魂师等级 + 魂环，不设硬上限，
        // 由各处的时间下限（拉弓 ≥0.40s、弩间隔 ≥0.55s）兜底
        public static float BowHaste(SoulState soul)
        {
            if (soul == null) return 0f;
            float haste = DouluoPlugin.CfgBowHastePerLevel.Value * soul.Level
                + DouluoPlugin.CfgBowHastePerRing.Value * soul.RingsAbsorbed;
            return Mathf.Max(0f, haste);
        }

        // 弩的射击间隔：等级决定基础区间（1 级 2.0s → 100 级 0.6s），魂环再按百分比缩短，最低 0.55s
        public static float CrossbowInterval(SoulState soul)
        {
            if (soul == null) return DouluoPlugin.CfgCrossbowLow.Value;
            float t01 = Mathf.Clamp01(soul.Level / 100f);
            float interval = Mathf.Lerp(DouluoPlugin.CfgCrossbowLow.Value, DouluoPlugin.CfgCrossbowHigh.Value, t01);
            interval /= 1f + DouluoPlugin.CfgBowHastePerRing.Value * soul.RingsAbsorbed;
            // 真身期弩装填 -50%（武器字段通道因子，真身外恒为 1 零影响）
            interval *= s_trueBodyWeaponFactor.ReloadMultiplier;
            return Mathf.Max(0.55f, interval);
        }

        private static ItemDrop.ItemData AddSoulItem(Inventory inv, SoulState soul, string want)
        {
            // 直接用原版武器 prefab：模型/图标完整，武魂数值在实例上覆盖
            return inv.AddItem(want, 1, 1, 0, 0L, "dd", false, true);
        }

        // 武魂装备的「原版基准」SharedData：优先从 prefab 取，保证每次套用都是从干净数据开始，
        // 不会把上一版改过的字段（弹药类型/投射物/攻击克隆）一路带下去
        public static ItemDrop.ItemData.SharedData BaseShared(ItemDrop.ItemData item)
        {
            try
            {
                if (item == null) return null;
                GameObject prefab = item.m_dropPrefab;
                if (prefab == null && item.m_customData != null && item.m_customData.ContainsKey("dd_prefab") && ObjectDB.instance != null)
                    prefab = ObjectDB.instance.GetItemPrefab(item.m_customData["dd_prefab"]);
                if (prefab != null)
                {
                    var drop = prefab.GetComponent<ItemDrop>();
                    if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null) return drop.m_itemData.m_shared;
                }
            }
            catch { }
            return item.m_shared;
        }

        // S9b（B08/B09 第二阶段）：工具档位随世界 Boss 进度成长。
        // 只读原版已同步的全局键（Boss 死亡原版写键 + 服务端 routed RPC 广播 + 客机进房 SendGlobalKeys 同步），
        // 不新增 RPC、不需要房主也装 mod。
        // 判空：ZoneSystem.instance == null（未进世界）⇒ 返回 N=0（tier 最低）；
        // 刚进房全局键尚未同步到客机时同样短暂按 N=0 算，同步到后下一次 EnsureSoulGear 60 帧对账会因
        // dd_stats 标记里的工具档位变化自动重刷纠正（无需新 RPC）。
        private static int DefeatedWorldBossCount()
        {
            var zs = ZoneSystem.instance;
            if (zs == null) return 0;
            return ToolTierProgressRules.CountDefeatedWorldBosses(
                zs.GetGlobalKey(GlobalKeys.defeated_eikthyr),
                zs.GetGlobalKey(GlobalKeys.defeated_gdking),
                zs.GetGlobalKey(GlobalKeys.defeated_bonemass),
                zs.GetGlobalKey(GlobalKeys.defeated_dragon),
                zs.GetGlobalKey(GlobalKeys.defeated_goblinking),
                zs.GetGlobalKey(GlobalKeys.defeated_queen),
                zs.GetGlobalKey(GlobalKeys.defeated_fader),
                zs.GetGlobalKey(ToolTierProgressRules.DefeatedFrozenKingP3Key));
        }

        // 只对 W02/W20/W15 写 m_toolTier；判定与取值全部来自 Core 单源 ToolTierProgressRules。
        private static void ApplyToolTierForProgress(ItemDrop.ItemData.SharedData sd, string soulId)
        {
            if (sd == null) return;
            int tier;
            if (!ToolTierProgressRules.TryGetToolTier(soulId, DefeatedWorldBossCount(), out tier)) return;
            sd.m_toolTier = tier;
        }

        public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)
        {
            try
            {
                if (item == null || item.m_shared == null || soul == null) return;
                var src = BaseShared(item);
                if (src == null) src = item.m_shared;
                var sd = CloneByFields(src);
                item.m_shared = sd;

                var def = WuhunData.ById(soul.SoulId);
                int tierIndex = SoulModels.EffectiveTier(soul);

                // Bug #5：BaseShared 返回的 Attack 是原版 prefab 的共享引用，必须先克隆再改字段；
                // 否则 m_drawDurationMin / m_reloadTime / m_consumeItem / m_requiresReload / m_attackEitr*
                // 会写进所有同类原版武器。这里按“谁要改谁才克隆”最小化突变面。
                string typeName = sd.m_itemType.ToString();
                bool bowTuning = sd.m_attack != null && sd.m_itemType == ItemDrop.ItemData.ItemType.Bow;
                bool ammoFree = sd.m_attack != null && (typeName == "Bow" || typeName == "Crossbow");
                bool staff = SoulWeaponRules.IsStaffSoul(soul.SoulId)
                    || HasAnyAttackEitr(sd.m_attack)
                    || HasAnyAttackEitr(sd.m_secondaryAttack);
                if (sd.m_attack != null && (bowTuning || ammoFree || staff)) sd.m_attack = CloneByFields(sd.m_attack);
                if (sd.m_secondaryAttack != null && staff) sd.m_secondaryAttack = CloneByFields(sd.m_secondaryAttack);

                // 双手器武魂（W19~W21）：按 data/wuhun.csv 的 base_panel_mult / growth_mult 放大面板基伤与每级成长（Bug #9）
                float flatPart = DouluoPlugin.CfgSwDmgBase.Value
                    + soul.RingsAbsorbed * DouluoPlugin.CfgSwDmgPerRing.Value + soul.Mastery * DouluoPlugin.CfgSwDmgPerMastery.Value;
                float growthPart = soul.Level * DouluoPlugin.CfgSwDmgPerLevel.Value;
                float basePanelMult = def != null ? def.BasePanelMult : 1f;
                float growthMult = def != null ? def.GrowthMult : 1f;
                float dmg = SoulWeaponRules.ScaleDamage(flatPart, growthPart, basePanelMult, growthMult);
                dmg *= 1f + soul.MasteryPct * 0.5f;
                // 流派动作/面板系数：W07 0.75 / W08 1.15 / W10 0.85 / 防御辅助 0.75；双手 W19~W21 返回 1.00 避免与 CSV 重复乘
                dmg *= ArchetypeRules.WeaponActionMultiplier(soul.SoulId, soul.SoulCategory);
                // 武器品质随等级（尘 2026-12-20 拍板「做吧 +10%」）：每 10 级 +1 品质（1→4 封顶），
                // 每 +1 品质 = 公式面板 ×1.1（品 4 = ×1.3）——放在全部公式系数之后、BuildWeaponDamageVector 之前，
                // 即最终公式面板整体 ×1.1^(q−1)；每次从 BaseShared 重算 ⇒ 幂等，不会叠加膨胀。
                // 与档位 prefab 无关；仅 W22 灵肴鼎不适用（quality 恒 1）；盾 W18 同吃品质
                // （2026-12-20 尘拍板「护甲和盾都套上」：盾的格挡值在下方盾分支同样 × 品质倍率，
                //  护甲 W11~W13 走 ApplySoulArmorStats 也 × 品质倍率）。
                bool qualityApplies = SoulWeaponRules.WeaponQualityApplies(soul.SoulId,
                    sd.m_itemType == ItemDrop.ItemData.ItemType.Shield);
                int quality = qualityApplies ? SoulWeaponRules.WeaponQualityForLevel(soul.Level) : 1;
                if (qualityApplies) dmg *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);

                // §6（2026-12-31 尘拍板）：器武魂面板伤害 = 总伤 dmg 按原版 prefab 的 8 个战斗分量比例拆分。
                //   sourceVec 传源 prefab（BaseShared 干净引用）的 8 口径 + chop/pickaxe 工具分量；
                //   比例拆分/余数归属/全 0 兜底/辅助档零伤害全在 SoulWeaponRules 单源；
                //   工具分量仍「源带 ⇒ 等值追加 dmg」（S9a 方案 B，不进比例）。
                var sourceVec = new SoulWeaponRules.DamageVector(src.m_damages.m_blunt, src.m_damages.m_slash, src.m_damages.m_pierce,
                    src.m_damages.m_fire, src.m_damages.m_frost, src.m_damages.m_poison, src.m_damages.m_lightning, src.m_damages.m_spirit,
                    src.m_damages.m_chop, src.m_damages.m_pickaxe);
                var damageVec = SoulWeaponRules.BuildWeaponDamageVector(sourceVec, soul.SoulId, tierIndex, dmg);
                sd.m_damages = VectorToDamageTypes(damageVec);
                sd.m_damagesPerLevel = new HitData.DamageTypes();
                // S9b（B08/B09 第二阶段，2026-12-17 尘 07:2x 拍板）：W02/W20（斧列）/ W15（镐列）的 m_toolTier
                // 由「已击杀世界 Boss 数」决定（彻底取代觉醒随机档位）；其它武魂不写（保持 S9a 的零写入）。
                // 写在 CloneByFields 出来的 sd 上（不碰 BaseShared 干净 prefab ⇒ 无共享污染）。
                ApplyToolTierForProgress(sd, soul.SoulId);

                // 弓/弩：拉弓/上弦速度与射击间隔由「魂师等级 + 魂环」决定
                try
                {
                    // 拉弓/上弦基准值从“原版 prefab”取，避免重复套用造成叠加
                    if (bowTuning)
                    {
                        float baseDraw, baseReload;
                        ItemDrop prefabDrop = null;
                        if (item.m_dropPrefab != null) prefabDrop = item.m_dropPrefab.GetComponent<ItemDrop>();
                        if (prefabDrop == null && item.m_customData.ContainsKey("dd_prefab") && ObjectDB.instance != null)
                        {
                            var go = ObjectDB.instance.GetItemPrefab(item.m_customData["dd_prefab"]);
                            if (go != null) prefabDrop = go.GetComponent<ItemDrop>();
                        }
                        if (prefabDrop != null && prefabDrop.m_itemData != null && prefabDrop.m_itemData.m_shared != null && prefabDrop.m_itemData.m_shared.m_attack != null)
                        {
                            baseDraw = prefabDrop.m_itemData.m_shared.m_attack.m_drawDurationMin;
                            baseReload = prefabDrop.m_itemData.m_shared.m_attack.m_reloadTime;
                        }
                        else
                        {
                            baseDraw = sd.m_attack.m_drawDurationMin;
                            baseReload = sd.m_attack.m_reloadTime;
                        }
                        float haste = BowHaste(soul);
                        float drawFactor = soul.SoulId == "W07" ? DouluoPlugin.CfgBowDrawFactor.Value : 1f;
                        sd.m_attack.m_drawDurationMin = Mathf.Max(0.40f, baseDraw * drawFactor / (1f + haste));
                        sd.m_attack.m_reloadTime = Mathf.Max(0.55f, baseReload * s_trueBodyWeaponFactor.ReloadMultiplier / (1f + haste));
                        DouluoPlugin.Log.LogInfo("[ShotRate] " + soul.SoulId + " lv=" + soul.Level + " rings=" + soul.RingsAbsorbed
                            + " 射速加成=+" + (haste * 100f).ToString("0") + "%"
                            + " 拉弓=" + sd.m_attack.m_drawDurationMin.ToString("0.00") + "s"
                            + (soul.SoulId == "W08" ? (" 射击间隔=" + CrossbowInterval(soul).ToString("0.00") + "s") : "")
                            + " 魂力回复=" + soul.SpiritRegenPerSecond.ToString("0.0") + "/s");
                    }
                }
                catch { }

                sd.m_name = "武魂·" + (soul.SoulCategory == "weapon" ? SoulModels.CurrentName(soul) : soul.SoulName);
                // 品质上限钉住 = 当前等级对应品质（盾/灵肴鼎/护甲恒 1），防工作台白升；
                // 原版 m_damagesPerLevel 保持清空（尘否决 +1/级），品质收益已乘进 dmg。
                sd.m_maxQuality = quality;
                sd.m_weight = 0f;
                sd.m_value = 0;
                sd.m_useDurability = false;

                if (soul.SoulId == "W08") sd.m_ammoType = "";
                // 投射物 prefab 只在“本次开火的克隆实例”上改（见 PatchBowSpirit / SpiritProjectilePrefab），
                // 上面的 sd.m_attack 也已经是从原版 prefab 拷出来的私有副本，不会再污染共享 Attack。

                sd.m_durabilityDrain = 0f;
                sd.m_durabilityPerLevel = 0f;
                sd.m_armor = 0f;
                sd.m_armorPerLevel = 0f;
                // M8 盾弹反分化波（m8-shieldparry）：盾的格挡值 / 移速 / 弹反倍率随**底座类别**分流。
                // 底座 = 觉醒随机定死、不随等级变 ⇒ tierIndex 与武器 prefab 完全同源（都用 SoulModels.EffectiveTier）。
                // 本块不写任何实数：底座分类与系数全部来自 Core/SoulGrowthRules（ShieldBaseIsParry /
                // ShieldBlockMultiplierFor / ShieldMoveModifierFor），宿主只做乘法与赋值。
                if (sd.m_itemType == ItemDrop.ItemData.ItemType.Shield)
                {
                    SoulGrowthConfig shieldConfig = DouluoPlugin.BuildSoulGrowthConfig();
                    // ① 格挡值：(20 + 0.6×等级 + 5×环数) × 底座系数 × 真身因子——顺序即契约：
                    //    底座系数先乘（无弹反底座 ×1.5 拉开档位差），真身 BlockPowerMultiplier 最后叠加。
                    sd.m_blockPower = ArchetypeRules.ShieldBlockPower(soul.Level, soul.RingsAbsorbed)
                        * SoulGrowthRules.ShieldBlockMultiplierFor(tierIndex, shieldConfig.NoParryBlockMultiplier)
                        * s_trueBodyWeaponFactor.BlockPowerMultiplier;
                    // ①′ 品质随等级（2026-12-20 尘拍板「护甲和盾都套上」）：盾格挡值与武器面板同吃
                    //      WeaponQualityDamageMultiplier(quality)（Lv10~19 ×1.1 / 20~29 ×1.2 / 30+ ×1.3）；
                    //      弹反值 m_timedBlockBonus 不动；W22/非适用仍 quality=1（×1.0，无行为变更）。
                    //      m_blockPowerPerLevel 清零：品质升高时原版 GetBaseBlockPower(quality) 不得再叠 per-level 成长。
                    if (qualityApplies) sd.m_blockPower *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);
                    sd.m_blockPowerPerLevel = 0f;
                    // ② 移速归一（覆盖原版混杂 -20%/-10%/-5%）：无弹反底座 -10%、弹反底座 -5%（手感常量，禁 cfg）。
                    sd.m_movementModifier = SoulGrowthRules.ShieldMoveModifierFor(tierIndex);
                    // ③ 弹反倍率：**只给弹反底座**写；值 = 底座原值（src = 原版 prefab 干净数据）+ 池弹反值。
                    //    写成绝对值而不是 sd 当前值 +=：ApplySoulStats 会被 RefreshSoulWeapon / EnsureSoulGear
                    //    重复套用，累加会一路膨胀（与 m_projectiles 的 base+extra 同一口径）。
                    //    无弹反底座整段不写 ⇒ 保持克隆出来的原版值（恒 0/1.0，永不弹反）。
                    if (SoulGrowthRules.ShieldBaseIsParry(tierIndex))
                    {
                        sd.m_timedBlockBonus = src.m_timedBlockBonus
                            + ArchetypeRules.VitalBonusFor(soul.SoulId, soul.SoulCategory, soul.Level, tierIndex, shieldConfig).ParryBonus;
                    }
                }
                else sd.m_blockPower = 0f;

                // W22 灵肴鼎（Tankard 外观）：非战斗辅助器武魂，强制清零攻击伤害、格挡、偏斜与击退
                if (soul.SoulId == "W22")
                {
                    sd.m_damages = new HitData.DamageTypes();
                    sd.m_damagesPerLevel = new HitData.DamageTypes();
                    sd.m_blockPower = 0f;
                    sd.m_blockPowerPerLevel = 0f;
                    sd.m_deflectionForce = 0f;
                    sd.m_deflectionForcePerLevel = 0f;
                    sd.m_timedBlockBonus = 0f;
                    sd.m_attackForce = 0f;
                    sd.m_backstabBonus = 0f;
                    sd.m_description = "食物系辅助器武魂「灵肴鼎」：留在背包即可激活施法，不可平砍或格挡，可切回普通武器战斗。";
                }

                // 双手器武魂（W19~W21）：显式锁定双手类型，保证双手持握动画与盾牌互斥真正生效（Bug #9）
                if (def != null && def.TwoHanded) sd.m_itemType = ItemDrop.ItemData.ItemType.TwoHandedWeapon;

                // 弓/弩：武魂武器不消耗箭矢（改用魂力）
                if (ammoFree)
                {
                    sd.m_attack.m_consumeItem = false;
                    // 弩：武魂弩没有真实弩箭，装填会被原版 Attack.Start 直接挡住，
                    // 改成「无装填」，射速由 [Balance] Crossbow 间隔控制
                    if (soul.SoulId == "W08") sd.m_attack.m_requiresReload = false;
                }

                // 法杖（W10）：清零原版 Eitr 消耗（m_attackEitr/m_attackEitrAdd/m_drawEitrDrain/m_reloadEitrDrain），不依赖食物 Eitr，统一只走魂力体系（Bug #7）
                if (staff)
                {
                    ClearAttackEitr(sd.m_attack);
                    ClearAttackEitr(sd.m_secondaryAttack);
                    // M5-11 切片 B：真身期法杖弹数 +1（加法；Q2 2026-12-31 尘拍板：一次出弹事件总伤不变（= 面板 D），弹数 +1 = 分散覆盖）
                    // + 强制 m_destroyPreviousProjectile=false（防多弹反自毁，probe §3）。因子只在真身期非零/为真；真身结束/死亡/退世界/切魂时
                    // EndTrueBody/ResetOnExitWorld 归位因子，RefreshSoulWeapon 从原版 prefab 重克隆即恢复原值
                    // （ApplySoulStats 始终 CloneByFields(BaseShared)，绝不污染共享 prefab）。
                    if (s_trueBodyWeaponFactor.ProjectilesExtra != 0 && src.m_attack != null && sd.m_attack != null)
                        // 切片 F：弹数绝对赋值（幂等）。base 从 BaseShared（src）读，结果 = base + ProjectilesExtra；
                        // 非「读 sd 当前值 +=1」。src 优先取原版 prefab 干净数据，连续两次 ApplySoulStats
                        // （RefreshSoulWeapon / EnsureSoulGear 都会重复套用）结果一致，防 BaseShared 回落
                        // item.m_shared 分支把上一版 +1 的克隆再叠一次。
                        sd.m_attack.m_projectiles = src.m_attack.m_projectiles + s_trueBodyWeaponFactor.ProjectilesExtra;
                    if (s_trueBodyWeaponFactor.ForceDestroyPreviousProjectileFalse && sd.m_attack != null)
                        sd.m_attack.m_destroyPreviousProjectile = false;
                }

                try { item.m_quality = quality; item.m_durability = 1000f; } catch { }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ApplySoulStats failed: " + e.Message); }
        }

        // 护甲类器武魂：借用原版护甲模型，数值由武魂接管（档位表在 src/Core/SoulWeaponTiers.cs）
        public static bool HasSoulArmor;

        public static bool AnySoulArmorEquipped(Player player)
        {
            return IsWearingSoulboundArmor(player);
        }

        public static void ApplySoulArmorStats(ItemDrop.ItemData item, SoulState soul)
        {
            try
            {
                if (item == null || item.m_shared == null || soul == null) return;
                var src = BaseShared(item);
                if (src == null) src = item.m_shared;
                var sd = CloneByFields(src);
                item.m_shared = sd;
                float armor = DouluoPlugin.CfgArmorBase.Value + soul.Level * DouluoPlugin.CfgArmorPerLevel.Value
                    + soul.RingsAbsorbed * DouluoPlugin.CfgArmorPerRing.Value;
                // 品质随等级（2026-12-20 尘拍板「护甲和盾都套上」）：与器武魂武器同一单源
                //  SoulWeaponRules.WeaponQualityForLevel / WeaponQualityDamageMultiplier；
                //  护甲值整体 × 品质倍率（Lv10~19 ×1.1 / 20~29 ×1.2 / 30+ ×1.3），W11~W13 三件同公式同函数。
                int quality = SoulWeaponRules.WeaponQualityForLevel(soul.Level);
                armor *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);
                sd.m_armor = armor;
                sd.m_armorPerLevel = 0f;

                sd.m_name = "武魂·" + (soul.SoulCategory == "weapon" ? SoulModels.CurrentName(soul) : soul.SoulName);
                sd.m_maxQuality = quality;
                sd.m_weight = 0f;
                sd.m_value = 0;
                sd.m_useDurability = false;

                if (soul.SoulId == "W08") sd.m_ammoType = "";

                sd.m_durabilityDrain = 0f;
                try { item.m_quality = quality; item.m_durability = 1000f; } catch { }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ApplySoulArmorStats failed: " + e.Message); }
        }

        public static void RefreshSoulArmor(SoulState soul, Player player, bool force, bool equip)
        {
            if (player == null || soul == null || !soul.IsAwakened) return;
            // G2（m8-souldeath R1 advisory）：与 RefreshSoulWeapon 同口径的死亡门禁。
            // 当前唯一调用方 ActivateSoulWeapon 已在入口用 IsDead 早退（SkillSystem.cs「player.IsDead()) return」），
            // 本行是防未来新增 tick/命令路径绕过——死亡期不得凭空凝聚一件武魂护甲。
            if (SoulGearDeathRules.ShouldBlockSummonWhileDead(player.IsDead()))
            {
                Audit("[SoulDeath] 死亡期间拒绝重生成武魂护甲（soul=" + soul.SoulId + "）");
                return;
            }
            string want = ArmorPrefab(soul);
            if (string.IsNullOrEmpty(want)) return;
            try
            {
                var inv = player.GetInventory();
                var items = inv.GetAllItems();
                ItemDrop.ItemData old = null;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it != null && it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound")
                        && it.m_shared != null && (it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Helmet
                            || it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Chest
                            || it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Legs))
                    { old = it; break; }
                }
                if (old != null)
                {
                    string oldPrefab = old.m_dropPrefab != null ? old.m_dropPrefab.name : "";
                    if (!force && oldPrefab == want)
                    {
                        ApplySoulArmorStats(old, soul);
                        old.m_customData["dd_stats"] = SoulGearStatsMarker(soul);
                        HasSoulArmor = true;
                        return;
                    }
                }
                var item = AddSoulItem(inv, soul, want);
                if (item != null)
                {
                    item.m_customData["dd_soulbound"] = "1";
                    // B6（spec §5.2 / P2-a）：魂绑武器只盖章不强校验（强校验会误伤「放箱子再取出」）；
                    // 字面量不动（tests/SoulGearDeathRulesTests.cs:512 硬钉该字面量）。
                    ItemWorldStampRules.Stamp(item.m_customData);
                    item.m_customData["dd_prefab"] = want;
                    item.m_customData["dd_ver"] = "3";
                    item.m_customData["dd_stats"] = SoulGearStatsMarker(soul);
                    ApplySoulArmorStats(item, soul);
                    // Bug #6：护甲武魂只装备护甲本体，绝不卸下玩家手里正在用的武器（unequipCurrentWeapon=false）
                    if (equip) EquipSoulItem(player, item, false);
                    if (old != null) { try { inv.RemoveItem(old, old.m_stack); } catch { } }
                    HasSoulArmor = true;
                    int msgQuality = SoulWeaponRules.WeaponQualityForLevel(soul.Level);
                    DouluoPlugin.ShowMsg("武魂护甲开启：" + want + "（护甲 " + ((DouluoPlugin.CfgArmorBase.Value + soul.Level * DouluoPlugin.CfgArmorPerLevel.Value + soul.RingsAbsorbed * DouluoPlugin.CfgArmorPerRing.Value) * SoulWeaponRules.WeaponQualityDamageMultiplier(msgQuality)).ToString("0") + "）");
                }
                else if (old != null) DouluoPlugin.ShowMsg("背包已满，武魂护甲未升级（保留旧护甲）");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("refresh soul armor failed: " + e.Message); }
        }

        public static void RemoveSoulboundGear(Player player)
        {
            // 工单 07：统一撤销 form:weapon: vitals 增益 —— 一处同时覆盖手按收起、
            // 洗练 Reroll 与 dd_setsoul 切换武魂三条路径
            var soul = SoulState.Local;
            if (soul != null && (player == null || player == Player.m_localPlayer))
            {
                soul.Ledger.RemoveBySourcePrefix(ArchetypeRules.WeaponSourcePrefix);
            }
            if (player == null) return;
            try
            {
                var inv = player.GetInventory();
                var items = new List<ItemDrop.ItemData>(inv.GetAllItems());
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_customData == null) continue;
                    if (!it.m_customData.ContainsKey("dd_soulbound")) continue;
                    try { if (it.m_equipped) player.UnequipItem(it, true); } catch { }
                    try { inv.RemoveItem(it, it.m_stack); } catch { }
                }
                HasSoulArmor = false;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("RemoveSoulboundGear failed: " + e.Message); }
        }

        // m8-souldeath G1：器武魂死亡彻底消失——OnDeath Prefix 挂点调用（先于原版 CreateTombStone 的
        // MoveInventoryToGrave），无条件销毁本机玩家背包内全部 dd_soulbound 物品。
        //
        // 为什么必须是 OnDeath Prefix 而不是别的点（顺序类根因，见反编译 Player.cs:3323-3433）：
        //   - CreateTombStone 在 OnDeath 内部（:3433）被调；本 Prefix 先跑 ⇒ 坟墓永远见不到武魂装备；
        //   - CreateTombStone 自己会在 DeathKeepInventory 下直接 return（:3291），所以挂 CreateTombStone
        //     无法覆盖「保留物品」全局键；挂 OnDeath 才能「无条件」；
        //   - DeathKeepEquip 下原版不 UnequipAllItems，装着的武魂会绕过坟墓搬运——本函数自己先卸再删，
        //     不依赖原版卸装步骤。
        // 静默口径：不弹「武魂已收起」（会与 $msg_youdied 叠加），只写审计日志。
        // 被动侧 form:weapon: 增益的撒销已由 PassiveRuntime 死亡分支负责（见 PassiveRuntime.cs:536），此处不重复。
        public static int PurgeSoulGearOnDeath(Player player)
        {
            if (player == null) return 0;
            int removed = 0;
            try
            {
                var inv = player.GetInventory();
                if (inv == null) return 0;
                var items = new List<ItemDrop.ItemData>(inv.GetAllItems());
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (!SoulGearDeathRules.ShouldPurgeOnDeath(IsSoulboundItem(it))) continue;
                    // 先卸再删：装着的武器/护甲若直接 RemoveItem，原版 m_rightItem/m_helmetItem 等槽位会悬空。
                    // triggerEquipEffects=false：死亡瞬间不播装备音效/特效。
                    if (it.m_equipped)
                    {
                        // 注意：catch 内不能包 AuditWarn（Gate b 只认 LogWarning/LogError 等直接调用，
                        // 包一层辅助方法会被 AST 计成静默 catch）
                        try { player.UnequipItem(it, false); }
                        catch (Exception ue) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SoulDeath] unequip failed: " + ue.Message); }
                    }
                    if (inv.RemoveItem(it, it.m_stack)) removed++;
                    else AuditWarn("[SoulDeath] remove soul gear failed: " + (it.m_shared != null ? it.m_shared.m_name : "?"));
                }
                if (removed > 0)
                {
                    HasSoulArmor = false;
                    Audit("[SoulDeath] 死亡销毁武魂装备 x" + removed + "（dd_soulbound，不进坟墓、不可拾取）");
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("PurgeSoulGearOnDeath failed: " + e.Message);
            }
            return removed;
        }

        // N1 修单：装备槽私有字段反射缓存。右手/左手复用 PatchSoulAttackGate 的 GetRightItem/GetLeftItem/SetRightItem/SetLeftItem
        // （同族口径，消重复声明）；此处只声明其未覆盖的槽位与 SetupEquipment。
        private static readonly System.Reflection.MethodInfo s_setupEquipmentMethod = HarmonyLib.AccessTools.Method(typeof(Humanoid), "SetupEquipment");
        private static readonly System.Reflection.FieldInfo s_hiddenRightItemField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenRightItem");
        private static readonly System.Reflection.FieldInfo s_hiddenLeftItemField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenLeftItem");
        private static readonly System.Reflection.FieldInfo s_chestItemField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_chestItem");
        private static readonly System.Reflection.FieldInfo s_legItemField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_legItem");
        private static readonly System.Reflection.FieldInfo s_helmetItemField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_helmetItem");

        // N1 修单：单一门禁读取 —— 门禁布尔值折算成 GateSnapshot（供 EquipSoulItem 与 dd_equip 两处消费，消重复构造）。
        // null 入参或读取异常返回 IsValid=false 的快照（调用方据此区分「快照不可用」与「门禁全绿疑似外部改写」）。
        public static SoulWeaponEquipRules.GateSnapshot ReadGates(Player player, ItemDrop.ItemData item)
        {
            var g = new SoulWeaponEquipRules.GateSnapshot();
            if (player == null || item == null || item.m_shared == null) return g;
            try
            {
                g.AlreadyEquipped = player.IsItemEquiped(item);
                g.NotInInventory = !player.GetInventory().ContainsItem(item);
                g.InAttack = player.InAttack();
                g.InDodge = player.InDodge();
                g.Swimming = player.IsSwimming() && !player.IsOnGround();
                g.DurabilityBroken = item.m_shared.m_useDurability && item.m_durability <= 0f;
                g.IsValid = true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Soul] 装备门禁诊断失败: " + e.Message);
            }
            return g;
        }

        // N1 修单：器武魂装备统一入口（武器/护甲共用）—— 检查 EquipItem 返回值，失败时门禁诊断 + 反射兜底。
        // 门禁清单：原版六门禁（已在槽/不在背包/攻击/翻滚/游泳/耐久）。兽附体态门已随器武魂留包波 F1 删除（附体不再禁持械）。
        // unequipCurrentWeapon：武器路径=true（先卸当前非魂bound手持）；护甲路径=false（Bug #6 绝不卸玩家手里武器）。
        // 返回「装备是否真实落地」：原版成功=true；兜底后复核手持（武器）/槽位读回（护甲）才 true，否则 false。
        // 债（记不修）：bool 参可读性一般，后续可拆成 EquipSoulWeapon/EquipSoulArmor 两个具名入口。
        private static bool EquipSoulItem(Player player, ItemDrop.ItemData item, bool unequipCurrentWeapon)
        {
            if (player == null || item == null || item.m_shared == null) return false;
            if (unequipCurrentWeapon)
            {
                try
                {
                    var cur = player.GetCurrentWeapon();
                    if (cur != null && cur != item && !IsSoulboundItem(cur)) player.UnequipItem(cur, true);
                }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[Soul] unequip current failed: " + e.Message); }
            }

            bool ok = player.EquipItem(item);
            if (ok) return true;

            var gates = ReadGates(player, item);
            string msg = SoulWeaponEquipRules.BuildEquipFailureMessage(gates);
            if (!SoulWeaponEquipRules.ShouldAttemptFallback(gates, IsSoulboundItem(item)))
            {
                DouluoPlugin.Log.LogWarning("[Soul] 武魂装备失败（" + msg + "），不反射兜底（瞬态门禁/不在背包/快照不可用）");
                return false;
            }
            DouluoPlugin.Log.LogWarning("[Soul] 武魂装备失败（" + msg + "），尝试反射直写装备槽兜底");
            if (!ForceEquipSoulItem(player, item))
            {
                DouluoPlugin.Log.LogWarning("[Soul] 反射兜底未落地，武魂装备失败");
                return false;
            }
            return VerifySoulEquipped(player, item);
        }

        // N1 修单：EquipItem 被拦时反射直写装备槽兜底。槽位更替复刻原版 EquipItem 分支口径（humanoid_ilspy.cs:1055）：
        //   单手武器：卸右手 + 左手非盾非火把则卸（:1141-1145），写右手，清隐藏态；
        //   弓/左手双手武器：卸双手，写左手，清隐藏态（:1167-1202）；
        //   双手武器：卸双手，写右手，清隐藏态；
        //   护甲（头/胸/腿）：卸同槽旧持有，写对应槽；尾段统一置 m_equipped + SetupEquipment（:1262-1266）。
        // 返回 false = 反射槽字段未解析/写槽失败（静默不执行不再发生，由调用方 LogWarning）。
        private static bool ForceEquipSoulItem(Player player, ItemDrop.ItemData item)
        {
            if (player == null || item == null || item.m_shared == null) return false;
            var t = item.m_shared.m_itemType;
            try
            {
                var prevRight = PatchSoulAttackGate.GetRightItem(player);
                var prevLeft = PatchSoulAttackGate.GetLeftItem(player);
                bool isOneHanded = t == ItemDrop.ItemData.ItemType.OneHandedWeapon;
                bool leftHand = t == ItemDrop.ItemData.ItemType.Bow || t == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft;
                bool twoHanded = t == ItemDrop.ItemData.ItemType.TwoHandedWeapon;
                bool isWeapon = isOneHanded || leftHand || twoHanded;

                if (isWeapon)
                {
                    if (prevRight != null && prevRight != item) player.UnequipItem(prevRight, true);
                    if (prevLeft != null && prevLeft != item)
                    {
                        bool unequipLeft = leftHand || twoHanded
                            || (isOneHanded && prevLeft.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Shield
                                && prevLeft.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Torch);
                        if (unequipLeft) player.UnequipItem(prevLeft, true);
                    }
                    bool written = leftHand ? PatchSoulAttackGate.SetLeftItem(player, item) : PatchSoulAttackGate.SetRightItem(player, item);
                    if (!written)
                    {
                        DouluoPlugin.Log.LogWarning("[Soul] 反射兜底失败：手持槽字段未解析，放弃本次兜底");
                        return false;
                    }
                    ClearHiddenItems(player);
                }
                else
                {
                    var field = ArmorSlotField(t);
                    if (field == null)
                    {
                        DouluoPlugin.Log.LogWarning("[Soul] 反射兜底失败：未知装备槽类型 " + t + "，放弃本次兜底");
                        return false;
                    }
                    var prev = field.GetValue(player) as ItemDrop.ItemData;
                    if (prev != null && prev != item) player.UnequipItem(prev, true);
                    field.SetValue(player, item);
                }
                item.m_equipped = true;
                try { if (s_setupEquipmentMethod != null) s_setupEquipmentMethod.Invoke(player, null); }
                catch (Exception se) { DouluoPlugin.Log.LogWarning("[Soul] SetupEquipment 刷新失败: " + se.Message); }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Soul] 反射兜底失败: " + e.Message);
                return false;
            }
        }

        // N1 修单：兜底后复核装备是否真实落地 —— 武器读手持真值，护甲读回对应槽位。
        private static bool VerifySoulEquipped(Player player, ItemDrop.ItemData item)
        {
            if (player == null || item == null || item.m_shared == null) return false;
            if (item.IsWeapon()) return IsHoldingSoulboundWeapon(player);
            var field = ArmorSlotField(item.m_shared.m_itemType);
            if (field == null) return false;
            return field.GetValue(player) as ItemDrop.ItemData == item;
        }

        // 清隐藏手持态（原版武器分支统一 m_hiddenRightItem/m_hiddenLeftItem = null，ilspy:1149-1150 等）。
        private static void ClearHiddenItems(Humanoid h)
        {
            try
            {
                if (s_hiddenRightItemField != null) s_hiddenRightItemField.SetValue(h, null);
                if (s_hiddenLeftItemField != null) s_hiddenLeftItemField.SetValue(h, null);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Soul] clear hidden items failed: " + e.Message); }
        }

        // 供其它纪律消费点（装备列 UI）用的去抖提示入口：不对外暴露静态字段，但保证与补丁共用同一去抖时钟。
        public static void ShowEquipDisciplineMsg(string text)
        {
            EquipDisciplineRuntime.ShowDebounced(ref EquipDisciplineRuntime.s_lastArmorLockMsg, text);
        }

        // 按 ItemType 读回甲三件槽位的当前持有（复用 N1 修单的反射字段，不新开第二套取值；
        // 抛异常由调用补丁的整体 try/catch 带日志兑底）。
        internal static ItemDrop.ItemData GetArmorSlotItem(Player player, int itemType)
        {
            var field = ArmorSlotField((ItemDrop.ItemData.ItemType)itemType);
            if (field == null) return null;
            return field.GetValue(player) as ItemDrop.ItemData;
        }

        /// <summary>
        /// m-7（装备纪律 §8.5⑪）：两道装备纪律闸门（<see cref="PatchSoulArmorUnequipGate"/> /
        /// <see cref="PatchSoulArmorSwapGate"/>）共用的前置单点——「发起方是本机玩家 + 甲系武魂（W11~W13）开启中」。
        /// <para>m-6（§8.5⑩）：本助手只**取值**不做拦截决定——返回值原样喂给
        /// <c>EquipDisciplineRules.DenyManualUnequip/DenyEquipOver</c> 的 armorSoulActive 形参，
        /// 拦不拦只由 Core 判据一处裁决（宿主禁再复制 Core 前置 if 链，防「宿主早退 + Core 判据」双门禁静默偏移）。</para>
        /// <para>非本机玩家（怪物/NPC 的 AI 换装也走 EquipItem/UnequipItem）一眼 false，调用点可先自行挡热路径。</para>
        /// </summary>
        internal static bool TryGetLocalArmorSoul(Humanoid inst, out SoulState soul)
        {
            soul = null;
            if (inst == null || inst != Player.m_localPlayer) return false;
            var p = Player.m_localPlayer;
            if (p == null) return false;
            var s = SoulState.Local ?? SoulState.Ensure(p);
            if (s == null || !s.IsAwakened || s.SoulCategory != "weapon") return false;
            if (!EquipDisciplineRules.ShouldMonitorArmorSoul(s.SoulId)) return false;
            soul = s;
            return true;
        }

        // ---------- 裁决④：兽/Boss 武魂真身期禁持械（truebody-unequip，尘 2026-12-07 拍板） ----------

        // 原版隐藏手槽（Humanoid.cs:109/111）：上工作台/上床/游泳/吃东西时 HideHandItems 把手持搬进这两字段。
        private static readonly System.Reflection.FieldInfo s_hiddenRightField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenRightItem");
        private static readonly System.Reflection.FieldInfo s_hiddenLeftField =
            HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_hiddenLeftItem");
        // protected void Humanoid.ShowHandItems(bool onlyRightHand, bool animation)（Humanoid.cs:1965）：
        // 把隐藏手槽搬回正常手槽的原版入口。本单不用它——它内部走 EquipItem，会被 InAttack/游泳前置拒掉，
        // 而它已经先把 m_hidden*Item 置 null ⇒ 脏引用（件既不在手槽也不在隐藏槽），所以直卸更稳。

        /// <summary>手槽件判据（单源在 Core：EquipDisciplineRules.IsHandSlotType，宿主禁另写类型数组）。</summary>
        private static bool IsHandSlotItem(ItemDrop.ItemData it)
        {
            return it != null && it.m_shared != null
                && EquipDisciplineRules.IsHandSlotType((int)it.m_shared.m_itemType);
        }

        /// <summary>
        /// 「真身期手槽锁」单点：本机玩家 ∧ 真身窗口开着 ∧ 兽/Boss 武魂。
        /// 器/辅助真身恒 false（真身期必须持械：武魂覆刃 + 光膜 + 召唤武器）；附体态**不算**——
        /// 附体期仍允许持械（只是 F2 增伤被条件化），本闸门只认真身窗口（SkillTrueBodyState 唯一真源）。
        /// </summary>
        internal static bool TryGetLocalTrueBodyHandLock(Humanoid inst)
        {
            if (inst == null || inst != Player.m_localPlayer) return false;
            var p = Player.m_localPlayer;
            if (p == null) return false;
            var s = SoulState.Local ?? SoulState.Ensure(p);
            if (s == null || !s.IsAwakened) return false;
            if (!SkillTrueBodyState.IsActive(s)) return false;
            return BeastFormRules.IsBeastLike(s.SoulCategory);
        }

        /// <summary>
        /// 开真身时把手槽手持件收回背包（不阻真身：内部失败只记 warning，返回已收回件数，0 = 本来是空手）。
        /// 只动 m_rightItem / m_leftItem（含被原版搬到 m_hidden*Item 的隐藏手持件），不碰背包里别的东西；
        /// 退出真身**不自动装回**（EndTrueBody 刻意没有装回逻辑，玩家自行重装）。
        /// 落地语义：手持件不在 M6-07 受管装备集（EquipInventoryRules 只含甲五件+腰带），装备时仍占着真实背包格
        /// ⇒ UnequipItem 只需清槽 + 翻 m_equipped，物品原格就在背包里，**不需要空位**，不存在「背包满卸不下」。
        /// </summary>
        internal static int StowHandItemsForTrueBody(Player player)
        {
            if (player == null) return 0;
            int stowed = 0;
            try
            {
                // 隐藏手槽兜底：开身那一帧可能正在游泳/进食（原版已把手持搬进 m_hidden*Item），
                // 若不处理，退出隐藏态时 Humanoid.ShowHandItems → EquipItem 会被装备门的 origin 口径
                // （Mod/Unknown 帧）放行 ⇒ 真身期又把武器装回来。
                var right = PatchSoulAttackGate.GetRightItem(player);
                var left = PatchSoulAttackGate.GetLeftItem(player);
                if (IsHandSlotItem(right)) { player.UnequipItem(right, triggerEquipEffects: false); stowed++; }
                if (IsHandSlotItem(left)) { player.UnequipItem(left, triggerEquipEffects: false); stowed++; }
                stowed += StowHiddenHandItems(player);
                if (stowed > 0)
                    DouluoPlugin.Log.LogInfo("[TrueBody] 真身期禁持械：已收回手持件 " + stowed + " 件到背包");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 收回手持件失败（真身继续开启，该件可能仍持在手上）：" + e);
            }
            return stowed;
        }

        /// <summary>
        /// 隐藏手槽（上工作台/上床/游泳/吃东西，Humanoid.cs:109/111）：开身那一帧若正处于隐藏态，
        /// 手持件就在这两个字段里（而不在 m_rightItem/m_leftItem）——不处理则退出隐藏态时
        /// Humanoid.ShowHandItems → EquipItem 会被装备门的 origin 口径（Mod/Unknown 帧）放行，真身期又把武器装回来。
        /// <para>原版 HideHandItems 搬进来时已先走过 UnequipItem（m_equipped 已为 false，Humanoid.cs:1978-1986），
        /// 这里只需清掉 hidden 槽引用（UnequipItem 对「不在正常槽」的件清完 hidden 就提前 return，Humanoid.cs:1281-1309）。
        /// 顺手补一道 m_equipped=false 只是防御第三方 Mod 直接往 hidden 字段塞件的异常态。</para>
        /// <para>手持件不在 M6-07 受管装备集，原背包格一直占着 ⇒ 不需空位、不会丢地。</para>
        /// </summary>
        private static int StowHiddenHandItems(Player player)
        {
            int n = 0;
            var hiddenRight = s_hiddenRightField != null ? s_hiddenRightField.GetValue(player) as ItemDrop.ItemData : null;
            var hiddenLeft = s_hiddenLeftField != null ? s_hiddenLeftField.GetValue(player) as ItemDrop.ItemData : null;
            if (IsHandSlotItem(hiddenRight))
            {
                player.UnequipItem(hiddenRight, triggerEquipEffects: false);
                hiddenRight.m_equipped = false;
                n++;
            }
            if (IsHandSlotItem(hiddenLeft))
            {
                player.UnequipItem(hiddenLeft, triggerEquipEffects: false);
                hiddenLeft.m_equipped = false;
                n++;
            }
            return n;
        }

        // 背包里的魂绑「手持件」（武器/工具；**包含 Tool=19**，原版的 IsWeapon() 不含 Tool，
        // 故不能复用 FindSoulboundWeapon，否则 W15~W17 工具武魂的手持判据落空）。
        // 护甲（头/胸/腿）与盾（Shield=5）排除：它们不是「手持武器」。
        // 消费点：C 片技能粒度施法门（CastSkill 的 ShouldDenyUnarmedCast）与 HUD BLOCK 槽手持判据。
        public static ItemDrop.ItemData FindSoulboundHandItem(Player player)
        {
            if (player == null) return null;
            try
            {
                var items = player.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null || !IsSoulboundItem(it)) continue;
                    if (EquipDisciplineRules.IsHeldWeaponType((int)it.m_shared.m_itemType)) return it;
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[EquipDiscipline] find hand item failed: " + e.Message); }
            return null;
        }

        // 手持是否就是那件魂绑手持（**引用比较**，不用 GetCurrentWeapon：空手时它会回落
        // m_unarmedWeapon，爪/防具场景会污染读数 ⇒ 手持判据必须逐槽引用比较）。
        // 隐藏槽（原版 Humanoid.HideHandItems：上工作台/上床/游泳/吃东西把手持搬进 m_hidden*Item）
        // 命中同样算持有——玩家并未换装，回来后原版 ShowHandItems 会自己装回来。
        private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)
        {
            if (bound == null) return false;
            if (PatchSoulAttackGate.GetRightItem(player) == bound) return true;
            if (PatchSoulAttackGate.GetLeftItem(player) == bound) return true;
            if (s_hiddenRightItemField != null && ReferenceEquals(s_hiddenRightItemField.GetValue(player), bound)) return true;
            if (s_hiddenLeftItemField != null && ReferenceEquals(s_hiddenLeftItemField.GetValue(player), bound)) return true;
            return false;
        }

        // G 片（cast-gate 规格 §5-1/§5-4/§5-5）：**只读**薄封装 —— 「这一手（或隐藏槽）拿的是不是魂绑手持件」。
        // 存在理由：C 片那对助手是「找件 + 引用比较」两步（`FindSoulboundHandItem` 为 public，
        // `IsHoldingSoulboundHandItem` 为 private），而 HUD 灰锁、真身光膜、剑气虚影三处都要同一个答案。
        // 若让三处各写一遍「找件再比较」，就会出现三份可能漂移的判据（且隐藏槽那段反射很容易漏抄）。
        // 本方法**不改既有签名、不加状态**，只是把那一对组合起来；施法门仍直调原助手（口径零变化）。
        internal static bool IsHoldingSoulboundHand(Player player)
        {
            return IsHoldingSoulboundHandItem(player, FindSoulboundHandItem(player));
        }

        // 护甲槽字段归位（魂bound护甲仅头/胸/腿三类）。
        private static System.Reflection.FieldInfo ArmorSlotField(ItemDrop.ItemData.ItemType t)
        {
            switch (t)
            {
                case ItemDrop.ItemData.ItemType.Helmet: return s_helmetItemField;
                case ItemDrop.ItemData.ItemType.Chest: return s_chestItemField;
                case ItemDrop.ItemData.ItemType.Legs: return s_legItemField;
                default: return null;
            }
        }

        // N1 修单：找到背包里「武器类」的魂bound物品（排除护甲/盾，供 dd_weaponforce 重装）。
        public static ItemDrop.ItemData FindSoulboundWeapon(Player player)
        {
            if (player == null) return null;
            try
            {
                var items = player.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null || !IsSoulboundItem(it)) continue;
                    if (it.IsWeapon()) return it;
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Soul] FindSoulboundWeapon failed: " + e.Message); }
            return null;
        }

        // N1 修单：dd_weaponforce 用 —— 无在手则重装（走统一装备路径，含反射兜底）。
        public static bool ReequipSoulWeapon(SoulState soul, Player player)
        {
            if (soul == null || player == null || !soul.IsAwakened || soul.SoulCategory != "weapon") return false;
            var item = FindSoulboundWeapon(player);
            if (item == null) return false;
            return EquipSoulItem(player, item, true);
        }

        // N1 修单：手持真值（dd_weaponforce 用，区别于 HasSoulbound 只查背包）。
        public static bool IsSoulWeaponHeld(Player player)
        {
            return IsHoldingSoulboundWeapon(player);
        }

        // R1-3（需求修订口径）：silent = true 抑制本函数**全部玩家提示**（“武魂开启…”/“背包已满…”）。
        // 仅供失败回滚路径使用：回滚调本函数只为把武器通道因子刷回原值，此时弹“武魂开启”等于把失败伪装成成功；
        // 但失败细节（新建失败/旧武器移除失败）仍一律进日志，不静默。默认 false ⇒ 既有调用点行为不变。
        public static void RefreshSoulWeapon(SoulState soul, Player player, bool force, bool equip, bool silent = false)
        {
            if (player == null || soul == null || !soul.IsAwakened || soul.SoulCategory != "weapon") return;
            // W22 灵肴鼎为留包激活的非战斗器武魂：严禁自动装备顶掉玩家手中的普通武器
            if (soul.SoulId == "W22") equip = false;
            // G2（m8-souldeath）：死亡期间零重生成 —— 本函数后面的 AddSoulItem「背包找不到就新建」分支
            // 必须整段不可达。最危险的一条链：TickTrueBody 死亡分支（先 EndTrueBody 再调本函数 false,false）
            // 会在死亡期间把武器重新凝聚出来；另一条：死亡态下逐帧 Update 不会因 IsDead 早退（DouluoDalu.cs）。
            // 判定走 Core/SoulGearDeathRules.ShouldBlockSummonWhileDead（单源），复活后 IsDead 转 false 自然恢复召唤（G4）。
            if (SoulGearDeathRules.ShouldBlockSummonWhileDead(player.IsDead()))
            {
                Audit("[SoulDeath] 死亡期间拒绝重生成武魂武器（soul=" + soul.SoulId + "）");
                return;
            }
            string want = TierPrefab(soul);
            if (string.IsNullOrEmpty(want)) return;
            try
            {
                var inv = player.GetInventory();
                var items = inv.GetAllItems();
                ItemDrop.ItemData old = null;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it != null && it.m_customData != null && it.m_customData.ContainsKey("dd_soulbound")) { old = it; break; }
                }
                bool wasHeld = false;
                if (old != null)
                {
                    string oldPrefab = old.m_dropPrefab != null ? old.m_dropPrefab.name : "";
                    if (!force && oldPrefab == want)
                    {
                        ApplySoulStats(old, soul);
                        old.m_customData["dd_stats"] = SoulGearStatsMarker(soul);
                        return;
                    }
                    // F2 方案 A：换预制体前先记「旧件是否正被玩家手持」（右/左/隐藏右/隐藏左四槽引用比较，
                    // 与施放门 IsHoldingSoulboundHandItem 同尺）。必须在 EquipSoulItem 之前读——装新时原版
                    // EquipItem 会把旧件从手槽摘掉；equip=false（60 帧 reconciler / 真身重刷）时 wasHeld 决定
                    // 新件是否继续拿在手上，避免「同武魂换档位静默丢手持」。
                    wasHeld = SoulWeaponSwapRules.IsOldItemHeld(
                        PatchSoulAttackGate.GetRightItem(player) == old,
                        PatchSoulAttackGate.GetLeftItem(player) == old,
                        s_hiddenRightItemField != null && ReferenceEquals(s_hiddenRightItemField.GetValue(player), old),
                        s_hiddenLeftItemField != null && ReferenceEquals(s_hiddenLeftItemField.GetValue(player), old));
                }
                var item = AddSoulItem(inv, soul, want);
                if (item != null)
                {
                    item.m_customData["dd_soulbound"] = "1";
                    // B6（spec §5.2 / P2-a）：魂绑武器只盖章不强校验（强校验会误伤「放箱子再取出」）；
                    // 字面量不动（tests/SoulGearDeathRulesTests.cs:512 硬钉该字面量）。
                    ItemWorldStampRules.Stamp(item.m_customData);
                    item.m_customData["dd_prefab"] = want;
                    item.m_customData["dd_ver"] = "3";
                    item.m_customData["dd_stats"] = SoulGearStatsMarker(soul);
                    ApplySoulStats(item, soul);
                    if (SoulWeaponSwapRules.ShouldEquipReplacement(equip, wasHeld))
                    {
                        bool held = EquipSoulItem(player, item, true);
                        if (!held) DouluoPlugin.Log.LogWarning("[Soul] 武魂武器装备后仍未手持生效（" + want + " soul=" + soul.SoulId + "）");
                    }
                    if (old != null)
                    {
                        try
                        {
                            if (SoulWeaponSwapRules.ShouldUnequipOldBeforeRemove(old.m_equipped, wasHeld)) player.UnequipItem(old, true);
                            inv.RemoveItem(old, old.m_stack);
                        }
                        catch (Exception re)
                        {
                            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Soul] remove old weapon failed: " + re.Message);
                        }
                    }
                    if (!silent) DouluoPlugin.ShowMsg("武魂开启：" + SoulModels.CurrentName(soul) + "（Lv." + soul.Level + "）");
                }
                else { DouluoPlugin.Log.LogWarning("[Soul] create weapon failed: " + want + " soul=" + soul.SoulId + " slots=" + inv.GetAllItems().Count); if (old != null && !silent) DouluoPlugin.ShowMsg("背包已满，武魂武器未升级（保留旧武器）"); }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("refresh soul weapon failed: " + e.Message); }
        }

        // dd_stats 标记的**唯一构造点**（m8-shieldparry / Standards M3）：标记必须含底座（ModelTier）。
        // 为什么：EnsureSoulGear 60 帧修复在「名字已是武魂· 且标记未变」时直接跳过 ⇒ 只换底座
        // （塔盾↔圆盾，dd_admin/dd_soultier/洗练）不改等级环数时，会一直用旧底座的格挡系数/弹反倍率。
        // 五个写入点（护甲/武器 × 复用/新建 + EnsureSoulGear 比对基准）全部走本方法，禁再内联拼串。
        private static string SoulGearStatsMarker(SoulState soul)
        {
            string marker = soul.SoulId + ":" + soul.Level + ":" + soul.RingsAbsorbed + ":" + SoulModels.EffectiveTier(soul);
            // S9b：工具武魂把「Boss 进度推出的工具档位」也纳入标记 ⇒ 击杀 Boss（或进房键同步）后
            // EnsureSoulGear 60 帧对账发现标记变化即重套 ApplySoulStats，m_toolTier 约 1 秒内生效（不新增 RPC）。
            // 非工具武魂（含护甲）标记仍逐字为旧格式。
            int toolTier;
            if (ToolTierProgressRules.TryGetToolTier(soul.SoulId, DefeatedWorldBossCount(), out toolTier))
                return marker + ":T" + toolTier;
            return marker;
        }

        // 重载后修复：武魂装备的数值/名字只存在于运行时克隆，这里按存档状态重新套用
        public static void EnsureSoulGear(Player player, SoulState soul)
        {
            if (player == null || soul == null || !soul.IsAwakened) return;
            try
            {
                var items = player.GetInventory().GetAllItems();
                string marker = SoulGearStatsMarker(soul);
                bool armor = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.m_shared == null || it.m_customData == null) continue;
                    if (!it.m_customData.ContainsKey("dd_soulbound")) continue;
                    var t = it.m_shared.m_itemType;
                    bool isArmor = t == ItemDrop.ItemData.ItemType.Helmet || t == ItemDrop.ItemData.ItemType.Chest || t == ItemDrop.ItemData.ItemType.Legs;
                    // 读档后物品的 SharedData 是原版 prefab 的干净数据（武魂数值不存档），
                    // 所以不能只靠 dd_ver/dd_stats 判断，必须看运行时名字标记是否还在
                    bool applied = it.m_shared.m_name != null && it.m_shared.m_name.StartsWith("武魂·");
                    bool statsSame = it.m_customData.ContainsKey("dd_stats") && it.m_customData["dd_stats"] == marker;
                    if (applied && statsSame)
                    {
                        if (isArmor) armor = true;
                        continue;
                    }
                    if (isArmor) { ApplySoulArmorStats(it, soul); armor = true; }
                    else ApplySoulStats(it, soul);
                    it.m_customData["dd_stats"] = marker;
                    it.m_customData["dd_ver"] = "3";
                }
                HasSoulArmor = armor;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("EnsureSoulGear failed: " + e.Message); }
        }

        // 魂骨剥离惩罚：超重（优先复用原版 Encumbered 状态，找不到就只提示）
        public static void ApplyOverweight(Player p, float seconds)
        {
            if (p == null) return;
            try
            {
                StatusEffect found = null;
                var db = ObjectDB.instance;
                if (db != null && db.m_StatusEffects != null)
                {
                    for (int i = 0; i < db.m_StatusEffects.Count; i++)
                    {
                        var se = db.m_StatusEffects[i];
                        if (se == null) continue;
                        string key = ((se.name ?? "") + " " + (se.m_name ?? "")).ToLowerInvariant();
                        if (key.IndexOf("encumber") >= 0 || key.IndexOf("超重") >= 0) { found = se; break; }
                    }
                }
                if (found == null)
                {
                    DouluoPlugin.ShowMsg("剥离魂骨：超重 " + seconds.ToString("0") + " 秒");
                    return;
                }
                var clone = UnityEngine.Object.Instantiate(found);
                clone.m_ttl = seconds;
                p.GetSEMan().AddStatusEffect(clone, true, 0, 0f, 0);
                DouluoPlugin.ShowMsg("剥离魂骨：超重 " + seconds.ToString("0") + " 秒");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("ApplyOverweight failed: " + e.Message); }
        }

        // ---------- 魂骨（M8 简化版） ----------
        public static ItemDrop.ItemData FindBone(Player p)
        {
            try
            {
                var items = p.GetInventory().GetAllItems();
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it != null && it.m_customData != null && it.m_customData.ContainsKey("dd_bone")) return it;
                }
            }
            catch { }
            return null;
        }

        public static bool AbsorbBone(SoulState soul, ItemDrop.ItemData item)
        {
            string ignored;
            return AbsorbBone(soul, item, out ignored);
        }

        public static bool AbsorbBone(SoulState soul, ItemDrop.ItemData item, out string message)
        {
            message = "";
            if (soul != null && soul.IsReadOnly)
            {
                message = "只读保护模式：当前存档版本过高，无法融合魂骨，请先升级 Mod";
                DouluoPlugin.ShowMsg(message);
                return false;
            }
            if (item == null || item.m_customData == null) return false;
            BoneItemSaveData boneData;
            if (!SoulSaveCodec.TryReadBoneItemData(item.m_customData, out boneData)) return false;
            if (boneData.IsFutureSchema)
            {
                message = "魂骨物品扩展数据版本过高（v" + boneData.ItemSchemaVersion + "），请先升级 Mod";
                DouluoPlugin.ShowMsg(message);
                return false;
            }
            // B6（spec §5.3/§5.4）：魂骨融合入口出生证三值判定——Mismatch/Unstamped 一律硬拒（P2-a）；
            // 位在 SoulBone.Absorb 与 RemoveItem 之前（硬拒不消费物品）。
            string boneLabel = item.m_shared != null && !string.IsNullOrEmpty(item.m_shared.m_name) ? item.m_shared.m_name : "魂骨";
            if (!WorldStampHost.AllowUse(item.m_customData, "bone", boneLabel))
            {
                message = WorldStampHost.RejectMessageText("bone", item.m_customData);
                return false;
            }
            string slot = boneData.Slot;
            int year = boneData.Year > 0 ? boneData.Year : 10000;
            string affix = boneData.Affix ?? "";
            string before = soul.Bones;
            // 来源 token（同源 3 件套）与自带被动 skill_id（5% 魂骨被动）随融合进装备态（2026-12-30）
            message = SoulBone.Absorb(soul, slot, year, affix, boneData.Source ?? "", boneData.Passive ?? "");
            bool equipped = soul.Bones != before;
            if (equipped)
            {
                try { Player.m_localPlayer.GetInventory().RemoveItem(item, 1); } catch { }
                soul.RefreshBoneBonus();
            }
            DouluoPlugin.ShowMsg(message);
            return equipped;
        }
    }

    /// <summary>
    /// G41 层 2（12 单 d 片）：真身【态】口径判定（schema §1.4 双口径表第一行）。
    /// 唯一实现：soul != null &amp;&amp; Time.time &lt; soul.TrueBodyUntil——与
    /// <c>PassiveContext.IsTrueBodyActive</c>（src/Core/PassiveEngine.cs:363-364「唯一真源」）同式，
    /// 器/辅助武魂同样成立。
    /// 刻意不用 <c>TrueBodyInput.IsActive</c>：那是第 0 层输入接管口径（= 真身窗口 ∧ 有怪物技映射，
    /// 器/辅助恒 false，src/TrueBodyInput.cs:36-42），两口径不得合并。
    /// 13 单把 CoopSyncManager.cs:815 的 trueBody 标志改调本函数（本单不动远端）。
    /// </summary>
    public static class SkillTrueBodyState
    {
        public static bool IsActive(SoulState soul)
        {
            return soul != null && SkillTrueBodyVariantRules.IsWindowActive(Time.time, soul.TrueBodyUntil);
        }
    }

}
