using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · 危险旗标**只读**探针（`dd_atkflags`）
    //
    // 为什么需要它：P2 把怪物那件隐形武器的 `Attack` 原样交给原版判定 ⇒ `OnAttackTrigger`（`Attack.cs:640-663`）
    // 里所有「对施法者生效」的分支也会对**玩家**生效（自伤/扣物品/强制飞行/黏附/循环/`m_projectileBursts!=1`
    // 一发都不发 …）。这些不是崩溃，而是**静默的体验破坏**，端内极难归因 ⇒ 先逐招列出来，P3 再决定剔除/改写。
    // 判据与文本格式的单源在 Core：`MonsterAttackFlagsRules`（含 `IsDangerous` / 两行文本 / `⚠DANGER` 后缀）。
    //
    // **本类只读**（工单硬约束）：
    //   · 不改任何 `Attack` / `ItemData` 字段，不调用 `StartWithoutAnimation`，**不 Instantiate 任何对象**；
    //   · 不建池、不写 `BeastAttackPool` 缓存（自己走一遍 prefab→Humanoid→武器池，这样连「被读池器剔除的武器」
    //     也能看见 —— 探针的价值正在于暴露被过滤掉的那部分）；
    //   · 武器池**取件机制与运行期共用**：`BeastAttackPool.ReadTiers` + `MonsterAttackTemplateRules.ResolvePoolSources`
    //     + `BeastAttackPool.CollectItems`（禁在探针里另写一套档位判据或取件循环 —— 两侧一分叉，
    //     “探针看得到、真身打不出”这类偏差就再也找不到）。
    //
    // 用法：
    //   dd_atkflags <soulId|prefab>   单只（soulId 走 `BeastFormRules.SpiritPrefab` 映射；映射不到就当 prefab 名直试）
    //   dd_atkflags all               全部在册魂（`PhantomRules.KnownSoulIds` 里按 `MonsterAttackTemplateRules.AppliesTo`
    //                                 过滤 ⇒ BA5 起 30 只＝22 兽＋8 Boss；随机池黑名单自动不出现；K11 后 B04 进随机池黑名单但仍在真身映射 ⇒ 仍计入）
    // ============================================================================================
    internal static class BeastAttackFlagsProbe
    {
        private const string Prefix = "dd: atkflags ";

        /// <summary>`dd_atkflags` 唯一入口（`ConsoleCommands` 里以 `RegisterReadOnly` 注册 ⇒ 非作弊也可用）。</summary>
        public static void Run(Terminal.ConsoleEventArgs args)
        {
            if (args == null || args.Context == null) return;
            var t = args.Context;
            string raw = args.Length > 1 ? (args.Args[1] ?? "").Trim() : "";

            if (raw.Length == 0)
            {
                Say(t, Prefix + "用法：dd_atkflags <soulId|prefab> | dd_atkflags all");
                return;
            }

            if (string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            {
                RunAll(t);
                return;
            }

            int attacks = 0, dangers = 0;
            RunOne(t, raw, ref attacks, ref dangers);
            Say(t, Prefix + "summary target=" + raw + " attacks=" + attacks + " danger=" + dangers);
        }

        /// <summary>`all`：遍历在册魂，**只统计过 `AppliesTo` 的那批**（BA5 起含 Boss；随机池黑名单 7 只中 B04 仍有真身映射、不在此门被排）。</summary>
        private static void RunAll(Terminal t)
        {
            int souls = 0, attacks = 0, dangers = 0;
            foreach (string soulId in PhantomRules.KnownSoulIds)
            {
                if (!MonsterAttackTemplateRules.AppliesTo(soulId)) continue;
                souls++;
                RunOne(t, soulId, ref attacks, ref dangers);
            }
            Say(t, Prefix + "all souls=" + souls + " attacks=" + attacks
                + " danger=" + dangers + " (appliesTo 过滤后)");
        }

        /// <summary>
        /// 单只：prefab → Humanoid → 武器池 → 每件武器的 `m_shared.m_attack` 逐招打印旗标。
        /// 找不到 prefab / 无 Humanoid / 武器池为空 ⇒ 打一行原因后返回（**绝不抛**）。
        /// 计数以引用累加：`all` 模式复用同一个调用，避免两套统计口径。
        /// </summary>
        private static void RunOne(Terminal t, string token, ref int attacks, ref int dangers)
        {
            string prefab = BeastFormRules.SpiritPrefab(token);
            string soulId = token;
            if (string.IsNullOrEmpty(prefab))
            {
                // 映射不到：当成 prefab 名直试（名字写错时下面的「找不到 prefab」会如实喊出来）
                prefab = token;
                soulId = "-";
            }

            var znet = ZNetScene.instance;
            if (znet == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " 世界未就绪（ZNetScene.instance 为 null）");
                return;
            }

            var go = znet.GetPrefab(prefab);
            if (go == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " 找不到 prefab（ZNetScene 未加载该名字）");
                return;
            }

            var humanoid = go.GetComponent<Humanoid>();
            if (humanoid == null) humanoid = go.GetComponentInChildren<Humanoid>(true);
            if (humanoid == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " prefab 无 Humanoid（读不到武器池）");
                return;
            }

            // 六档叠加（**与运行期同一套读池机械**：BeastAttackPool.ReadTiers/CollectItems + Core ResolvePoolSources
            // ⇒ 探针看到的武器序列就是读池器会枚举的那一串，不会有一侧多读/少读一档）。
            WeaponPoolTier tiers = BeastAttackPool.ReadTiers(humanoid);
            IReadOnlyList<WeaponPoolSource> sources = MonsterAttackTemplateRules.ResolvePoolSources(tiers);
            List<GameObject> items = BeastAttackPool.CollectItems(humanoid, sources);
            string sourceWire = MonsterAttackTemplateRules.DescribeSources(sources);

            if (items.Count == 0)
            {
                Say(t, Prefix + soulId + " " + prefab + " 武器池为空 tiers=" + tiers + " sources=" + sourceWire);
                return;
            }

            // 先把「走了哪几档」打一行：端内判少招时第一眼就该看到是哪一档没读进来。
            Say(t, Prefix + soulId + " " + prefab + " tiers=" + tiers + " sources=" + sourceWire
                + " weapons=" + items.Count);

            for (int i = 0; i < items.Count; i++)
            {
                // 每件武器独立 try：一件数据坏掉不该让整只魂的探针断在半路
                try
                {
                    EmitWeapon(t, soulId, prefab, items[i], ref attacks, ref dangers);
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[AttackFlags] 探针读武器失败（已跳过）: soul=" + soulId
                        + " prefab=" + prefab + " index=" + i + " err=" + e.GetType().Name + ": " + e.Message);
                    Say(t, Prefix + soulId + " " + prefab + " 读武器失败（已跳过）index=" + i + " err=" + e.GetType().Name);
                }
            }
        }

        /// <summary>打印一件武器的 `m_attack`（**只取主手**：副手实测全空，禁读，与读池器同一条铁律）。</summary>
        private static void EmitWeapon(Terminal t, string soulId, string prefab, GameObject itemGo,
            ref int attacks, ref int dangers)
        {
            if (itemGo == null) return;

            var drop = itemGo.GetComponent<ItemDrop>();
            if (drop == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " item=" + itemGo.name + " 无 ItemDrop（跳过）");
                return;
            }

            var data = drop.m_itemData;
            if (data == null || data.m_shared == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " item=" + itemGo.name + " 无 shared（工作坊实例未初始化？）");
                return;
            }

            Attack atk = data.m_shared.m_attack;
            if (atk == null)
            {
                Say(t, Prefix + soulId + " " + prefab + " item=" + itemGo.name + " 无 m_attack（跳过）");
                return;
            }

            var flags = Read(atk, data.m_shared);
            bool dangerous = MonsterAttackFlagsRules.IsDangerous(flags);
            attacks++;
            if (dangerous) dangers++;

            Say(t, Prefix + soulId + " " + prefab + " item=" + itemGo.name
                + " anim=" + (atk.m_attackAnimation ?? ""));
            Say(t, "     " + MonsterAttackFlagsRules.LineBursts(flags));
            Say(t, "     " + MonsterAttackFlagsRules.LineCost(flags)
                + MonsterAttackFlagsRules.DangerSuffix(dangerous));
        }

        /// <summary>
        /// 从反编译对象抄成纯数据快照（**只读**）。字段名逐字对应 `Attack.cs` / `ItemData.SharedData`；
        /// `m_ammoType` 在 shared 上（`ItemDrop.cs:282`）而不是 `Attack` 上 —— 这是本单实读确认的一处易错点。
        /// </summary>
        private static MonsterAttackFlags Read(Attack atk, ItemDrop.ItemData.SharedData shared)
        {
            return new MonsterAttackFlags
            {
                ProjectileBursts = atk.m_projectileBursts,
                BowDraw = atk.m_bowDraw,
                AmmoType = shared.m_ammoType ?? "",
                Attach = atk.m_attach,
                Looping = atk.m_loopingAttack,
                KillsSelf = atk.m_attackKillsSelf,
                SelfDamage = atk.m_selfDamage,
                ConsumeItem = atk.m_consumeItem,
                RequiresReload = atk.m_requiresReload,
                ToggleFlying = atk.m_toggleFlying,
                AttackEitr = atk.m_attackEitr,
                AttackHealth = atk.m_attackHealth,
                AttackStamina = atk.m_attackStamina,
                Harvest = atk.m_harvest,
                SnowShovel = atk.m_snowShovel,
                OriginJoint = atk.m_attackOriginJoint ?? "",
            };
        }

        /// <summary>一行输出**同时**进终端与 `LogOutput.log`（端内回归靠后者 grep，两者必须逐字一致）。</summary>
        private static void Say(Terminal t, string line)
        {
            if (t != null) t.AddString(line);
            DouluoPlugin.Log.LogInfo(line);
        }
    }
}
