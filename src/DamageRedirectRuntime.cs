using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// C 波 · S4 · C3（伤害重定向）**宿主运行时**：两个变体共用一族 —— 你受伤时把伤害
    /// ①分给半径内最近 N 只敌对怪（荆棘领域），或 ②转给半径内最近 N 个己方建筑（工坊领域）。
    ///
    /// <para><b>单源分工</b>：算术（均分 / 自留 / 钳制 / 方向词表）全在
    /// <see cref="DamageRedirectRules"/>（Core，可离线直测）；本类只做三件宿主才能做的事：
    /// ① 取场景里的真目标并按距离排序；② 把 <c>hit.m_damage</c> 按结算结果缩放（唯一改写点）；
    /// ③ 把转出去的伤害交给既有的造伤工具（<see cref="SkillCombatHelpers.DamageEach"/>、
    /// <see cref="ApplyToBuilding"/>）。**本类不写第二份伤害公式**（规格 §3.3-5）。</para>
    ///
    /// <para><b>为什么零新 RPC / 零新 ZDO</b>（规格 §3.4）：受方（怪/建筑）都是本机可见实体，伤害由本机发起即可 ——
    /// 原版 <c>Character.Damage</c> / <c>WearNTear.Damage</c> 自己会路由给它自己的 ZDO owner。
    /// 所以不需要 <c>ally_damage_share</c> 那套「受害端拆分 + RPC 转发」的链路（那是**跨端**转账才需要的）。</para>
    ///
    /// <para><b>顺序是命门</b>（规格 §3.3-4）：调用点在 <c>CombatPatches.PatchCombatVictimDefense</c> 里
    /// **减伤写回与次数核销之后、生命链接分摊之前**。改到护盾吸收之后 ⇒ 转出去的量会把护盾吃掉；
    /// 改到分摊之后 ⇒ 两者叠乘顺序反了（生命链接按「你已经缩小的伤害」再分一次）。
    /// 源码锁 <c>tests/DamageRedirectLockTests</c> 钉住「本调用点行号早于
    /// <c>AllyDamageShareRuntime.TryRedirectIncomingDamage</c>」与「调用点恰好 1 处」。</para>
    ///
    /// <para><b>R1 递归防护</b>（规格 §3.8-R1）：最危险的是「分流出去的伤害又触发一次分流」。
    /// 三道闸：① 转出去的伤害走 <c>SkillCombatHelpers.DamageEach</c> 内部唯一的
    /// <see cref="SkillHitScope.Enter"/>（与全仓造伤同门）；② 本类静态重入闸 <see cref="s_redirecting"/>
    /// （仿 <c>DeathWardRuntime.s_exploding</c>）；③ <see cref="TryRedirect"/> 只对
    /// <see cref="Player.m_localPlayer"/> 且是自己的 owner 端生效 —— 转给的目标都不是玩家，天然不会再进这条链。</para>
    /// </summary>
    public static class DamageRedirectRuntime
    {
        /// <summary>
        /// 一次重定向的**生效快照**：方向 + 已钳制的三个数值 + 到期时刻。
        /// **没有次数、没有单只上限**（R3：`per_target_cap` 已撤销；均分口径下每只最多 `ratio/count`，更不需要它）。
        /// </summary>
        private sealed class Profile
        {
            public RedirectAim Aim;
            public float Ratio;
            public float RadiusMeters;
            public int Count;
            public float SelfTakePct;
            public float ExpireAt;
            /// <summary>
            /// 登记本档案的技能 id（D7 开关关断清账用，空 = 未报身份）。
            /// 单槽语义下必须有这个字段：关断只能摘「自己那份」，否则会顺手废掉别的技（见
            /// <see cref="DamageRedirectRules.ShouldClearOnToggleOff"/>）。
            /// 纯运行时字段：**不进 ZDO / 不落存档 / 不加 RPC**。
            /// </summary>
            public string SkillId;
            /// <summary>Stage D：元素串单源（Register 调用点传入；空 = 中性徽章/中性色）。</summary>
            public string Element;
            /// <summary>Stage D：释放该技的魂环年份（外圈年份色用；0 = 拿不到 skill，回退元素色）。</summary>
            public int RingYear;
        }

        // 每 SoulState 单槽：后施的覆盖先施的（规格 G3 明文：不做「按 ratio 挑最优」，也不打「跳过哪几条」的日志）。
        // 弱键 ⇒ 玩家对象销毁即自动可回收；退世界另有 ClearAll 确定性清场。
        private static readonly ConditionalWeakTable<SoulState, Profile> s_profiles =
            new ConditionalWeakTable<SoulState, Profile>();

        /// <summary>递归闸（仿 <c>DeathWardRuntime.s_exploding</c>）：分流伤害结算期间不再分流。</summary>
        private static bool s_redirecting;

        /// <summary>
        /// 登记/覆盖本 soul 的重定向规格（由 <c>SkillPayloadExecutor</c> 的
        /// <c>case SkillPayloadKind.DamageRedirect:</c> 分支调用）。
        /// </summary>
        /// <param name="durationSeconds">生效秒数（取投送层时长；≤0 或 +∞ ⇒ 永久，与 C8/C1 同口径）。
        /// 规格的五键里**没有** `duration`（R3 定稿），所以这里不读效果块自己的时长。</param>
        /// <param name="now">本次施放的时钟（与调用方同一个 now，避免一次施放两次读时钟）。</param>
        /// <param name="skillId">登记本档案的技能 id（D7：开关关断时按它对号清账；空 = 不报身份）。</param>
        /// <param name="element">Stage D：元素串单源（Register 调用点按 ctx.Element → InferElementFromPlan 传入；空 = 中性）。</param>
        /// <param name="ringYear">Stage D：释放该技的魂环年份（外圈年份色；0 = skill 拿不到，回退元素色）。</param>
        /// <param name="spawnAura">要不要另建重定向法阵皮肤（判据单源 <see cref="DamageRedirectRules.ShouldSpawnAura"/>：
        /// persistent_zone 载体自带领域法阵 ⇒ 不另建，避免叠两圈；缺省 true = 旧行为）。</param>
        public static void Register(Player player, SoulState soul, RedirectParams redirect, float durationSeconds, float now, string skillId, string element = "", int ringYear = 0, bool spawnAura = true)
        {
            if (player == null || soul == null || redirect == null) return;
            // 试放抑制门（规格 §0.3-5）：预览态不写「本体状态」。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(player))) return;

            var profile = new Profile
            {
                Aim = redirect.Aim,
                Ratio = DamageRedirectRules.ClampRatio(redirect.Ratio),
                RadiusMeters = redirect.RadiusMeters > 0f ? redirect.RadiusMeters : DamageRedirectRules.DefaultRadiusMeters,
                Count = DamageRedirectRules.ClampCount(redirect.Count),
                SelfTakePct = DamageRedirectRules.ClampSelfTakePct(redirect.SelfTakePct),
                ExpireAt = durationSeconds > 0f && !float.IsInfinity(durationSeconds)
                    ? now + durationSeconds
                    : float.PositiveInfinity,
                SkillId = skillId ?? "",
                Element = element ?? "",
                RingYear = ringYear
            };
            // ConditionalWeakTable 没有索引器：Remove + Add 才是「覆盖」的确定写法
            // （Add 对已存在的键会抛 ArgumentException，不能只写 Add）。
            s_profiles.Remove(soul);
            s_profiles.Add(soul, profile);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Redirect] registered skill=" + profile.SkillId
                    + " aim=" + DamageRedirectRules.ToWire(profile.Aim)
                    + " ratio=" + profile.Ratio.ToString("0.00")
                    + " radius=" + profile.RadiusMeters.ToString("0.#")
                    + " count=" + profile.Count
                    + " selfTake=" + profile.SelfTakePct.ToString("0.00")
                    + " dur=" + (float.IsInfinity(profile.ExpireAt) ? "inf" : durationSeconds.ToString("0.#")));
            }
            // Stage D：本地玩家登记成功 → 建/更新常驻法阵皮肤（试放抑制门已在上方早退；非本地玩家不建）。
            // 领域载体（persistent_zone + toggle_origin=1）自带领域法阵 ⇒ 不另建（判据单源 ShouldSpawnAura）。
            if (player == Player.m_localPlayer && spawnAura)
            {
                DdDamageRedirectAura.EnsureFor(player, soul, profile.RadiusMeters, profile.Element, profile.RingYear, profile.SkillId);
            }
        }

        /// <summary>
        /// Stage D：只读访问器（本地玩家 + 该 soul 有未到期档案才 true）。
        /// 只读：不摘档案、不写档案、不改变 TryRedirect 语义；每帧轮询零分配。
        /// </summary>
        public static bool TryGetActiveFor(Player player, SoulState soul, out DamageRedirectView view)
        {
            view = default(DamageRedirectView);
            if (player == null || soul == null) return false;
            if (player != Player.m_localPlayer) return false;
            Profile profile;
            if (!s_profiles.TryGetValue(soul, out profile) || profile == null) return false;
            if (DamageRedirectAuraRules.IsExpired(Time.time, profile.ExpireAt)) return false;
            view = new DamageRedirectView(profile.RadiusMeters, profile.ExpireAt, profile.SkillId, profile.Element, profile.RingYear);
            return true;
        }

        /// <summary>
        /// <b>开关关断清账口</b>（D7 工坊领域改开关型）：把「本技登记的那份档案」摘掉，让转伤立即停。
        ///
        /// <para><b>为什么在 <c>RemoveToggleOwnedState</c> 里调</b>：仓里已有 **唯一**「开关名下宿主态摘除」口
        /// （M3 收口：手动关断 + 强制退出共用），它已负责增益前缀与 empower 窗口；重定向档案是第三种开关态，
        /// 挂进去就自动覆盖全部退出原因（手动关 / 到期 / 资源尽 / 死亡 / 换魂 / 定义消失），零第二份清点。
        /// 反过来再写一处在 <c>ForceExitToggle</c> 里 ⇒ 必然漏一处（漏了就是「关掉后还在转伤」的幽灵领域）。</para>
        ///
        /// <para>**只摘自己那份**：判据单源 <see cref="DamageRedirectRules.ShouldClearOnToggleOff"/>；
        /// 不相符（槽里是别的技登记的）⇒ 不动，否则关本技会顺手废掉对方（两条 damage_redirect 定义现在都是开关型）。</para>
        ///
        /// <para>**不动资源、不退 CD、不告警**：清账与退 CD 是两条路（退 CD 只服务手动关，在调用方另行完成）。</para>
        /// </summary>
        /// <returns>true = 确有档案被摘（审计/日志用）。</returns>
        public static bool ClearFor(SoulState soul, string skillId)
        {
            if (soul == null) return false;
            Profile profile;
            if (!s_profiles.TryGetValue(soul, out profile) || profile == null) return false;
            if (!DamageRedirectRules.ShouldClearOnToggleOff(profile.SkillId, skillId)) return false;
            bool removed = s_profiles.Remove(soul);
            if (removed && DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Redirect] cleared on toggle off skill=" + (skillId ?? "")
                    + " (profile was " + (profile.SkillId ?? "") + ")");
            }
            // Stage D：摘档即收尾（幂等；轮询发现 TryGetActiveFor=false 也会收，双触发不双销毁）。
            if (removed) DdDamageRedirectAura.NotifyProfileRemoved(soul);
            return removed;
        }

        /// <summary>
        /// 受害端（本地玩家、自己的 owner 端）在减伤写回之后调用：按 profile 把本次伤害分给怪 / 建筑，
        /// 并把自身伤害缩放到结算结果。返回 true = 本次真的改写了 <paramref name="hit"/>。
        /// </summary>
        public static bool TryRedirect(Player player, SoulState soul, HitData hit)
        {
            if (s_redirecting) return false;
            if (player == null || soul == null || hit == null) return false;
            if (player != Player.m_localPlayer || !player.IsOwner()) return false;
            // A2（尘拍板）：cfg 总开关（默认开）。关 = 两变体都退回旧行为（伤害全自己吃）。
            if (DouluoPlugin.CfgDamageRedirectEnabled == null || !DouluoPlugin.CfgDamageRedirectEnabled.Value) return false;

            float total = hit.GetTotalDamage();
            if (total <= 0.001f) return false;

            Profile profile;
            if (!s_profiles.TryGetValue(soul, out profile) || profile == null) return false;

            float now = Time.time;
            if (now > profile.ExpireAt) return false;

            s_redirecting = true;
            try
            {
                if (profile.Aim == RedirectAim.ToBuildings)
                {
                    return RedirectToBuildings(player, hit, profile, total);
                }
                return RedirectToEnemies(player, hit, profile, total);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Redirect] redirect failed: " + e.Message);
                return false;
            }
            finally
            {
                s_redirecting = false;
            }
        }

        /// <summary>分给怪（荆棘领域）：半径内按距离升序取最近 N 只敌对怪，**把 total×ratio 均分给它们**。</summary>
        private static bool RedirectToEnemies(Player player, HitData hit, Profile profile, float total)
        {
            List<Character> targets = CollectEnemies(player, profile.RadiusMeters);
            int effective = DamageRedirectRules.EffectiveCount(profile.Count, targets.Count);
            bool hasAny = effective > 0;

            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                total, profile.Ratio, profile.SelfTakePct, effective, hasAny, RedirectAim.ToEnemies);

            // 先缩放自身（这一步是「我受伤」的唯一改写点），再把转移量打出去：
            // 顺序反过来的话，若 DamageEach 中途异常，自身已经全额吃到、却仍打出了一部分反伤（白送）。
            ScaleSelfDamage(hit, total, split.SelfDamage);

            int applied = 0;
            if (split.PerTargetFull > 0.001f && effective > 0)
            {
                var list = new List<Character>(effective);
                for (int i = 0; i < effective; i++) list.Add(targets[i]);
                // 数值来源单源：转出去的量就是「无属性伤害」，不再乘任何倍率（禁第二份伤害公式）。
                var perTarget = new SkillDamageResult(split.PerTargetFull, SkillDamageCalculator.UnspecifiedType, 0f, "");
                applied = SkillCombatHelpers.DamageEach(player, list, perTarget, false);
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Redirect] to_enemies total=" + total.ToString("0.0")
                    + " self=" + split.SelfDamage.ToString("0.0")
                    + " perTarget=" + split.PerTargetFull.ToString("0.0")
                    + " targets=" + applied + "/" + effective
                    + " redirected=" + split.Redirected.ToString("0.0"));
            }
            return true;
        }

        /// <summary>
        /// 转给建筑（工坊领域）：半径内按距离升序取最近 N 个己方建筑，**把 total×ratio 均分给它们**；
        /// 自身按 `self_take_pct` 承受。**没有任何合格建筑 ⇒ ratio 按 0**（G2 护栏：建筑拆光了不该白免伤）。
        /// </summary>
        private static bool RedirectToBuildings(Player player, HitData hit, Profile profile, float total)
        {
            List<WearNTear> targets = CollectBuildings(player, profile.RadiusMeters);
            int effective = DamageRedirectRules.EffectiveCount(profile.Count, targets.Count);
            bool hasAny = effective > 0;

            DamageRedirectSplit split = DamageRedirectRules.ResolveSplit(
                total, profile.Ratio, profile.SelfTakePct, effective, hasAny, RedirectAim.ToBuildings);

            ScaleSelfDamage(hit, total, split.SelfDamage);

            int applied = 0;
            if (split.PerTargetFull > 0.001f && effective > 0)
            {
                for (int i = 0; i < effective; i++)
                {
                    applied += ApplyToBuilding(targets[i], split.PerTargetFull);
                }
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Redirect] to_buildings total=" + total.ToString("0.0")
                    + " self=" + split.SelfDamage.ToString("0.0")
                    + " perTarget=" + split.PerTargetFull.ToString("0.0")
                    + " pieces=" + applied + "/" + effective
                    + " redirected=" + split.Redirected.ToString("0.0"));
            }
            return true;
        }

        /// <summary>
        /// 半径内**敌对**怪（<see cref="SkillTargetSnapshot.IsHostileEnemy"/> 单源判据），按水平距离升序。
        /// 只收集、不截断：截断归 <see cref="DamageRedirectRules.EffectiveCount"/>（count 上钳 8 的唯一判据点），
        /// 这样日志里的「请求 N / 实到 M」永远能对上同一处算术。
        /// </summary>
        private static List<Character> CollectEnemies(Player player, float radius)
        {
            var result = new List<Character>();
            if (player == null) return result;
            Vector3 center = player.transform.position;
            var all = Character.GetAllCharacters();
            for (int i = 0; i < all.Count; i++)
            {
                Character c = all[i];
                if (c == null || c == player || c.IsDead()) continue;
                if (!SkillTargetSnapshot.IsHostileEnemy(player, c)) continue;
                if (HorizontalDistance(c.transform.position, center) > radius) continue;
                InsertByDistance(result, c, center);
            }
            return result;
        }

        /// <summary>
        /// 半径内**己方建筑**（`WearNTear` + `Piece.IsPlacedByPlayer()`，与 W16 修复先例同一判据），按水平距离升序。
        /// **只作用于 <see cref="WearNTear"/>**：岩石/树（<c>Destructible</c>）不参与（规格 §3.3-6 明文）。
        /// </summary>
        private static List<WearNTear> CollectBuildings(Player player, float radius)
        {
            var result = new List<WearNTear>();
            if (player == null) return result;
            Vector3 center = player.transform.position;
            List<WearNTear> all = WearNTear.GetAllInstances();
            if (all == null) return result;
            for (int i = 0; i < all.Count; i++)
            {
                WearNTear wnt = all[i];
                if (wnt == null) continue;
                float dist = HorizontalDistance(wnt.transform.position, center);
                if (dist > radius) continue;
                var piece = wnt.GetComponent<Piece>();
                if (piece == null || !piece.IsPlacedByPlayer()) continue;
                if (wnt.GetHealthPercentage() <= 0f) continue;   // 已塌的残骸不再吃伤害
                InsertByDistance(result, wnt, center);
            }
            return result;
        }

        /// <summary>
        /// 对单面建筑结算一次转移伤害。**本类是构造建筑 <c>HitData</c> 的唯一处**（源码锁：`ApplyToBuilding(` 定义 = 1）。
        ///
        /// <para>为什么走 <c>WearNTear.Damage(hit)</c>（m33 已取证 public，`WearNTear.cs:1178-1184`）：
        /// 它内部是 <c>m_nview.InvokeRPC("RPC_Damage", hit)</c>，即**按原版路由**交给这面墙自己的 ZDO owner 结算 ——
        /// 我们自己算耐久就会在客机端与主机端算出两个数（不一致 = 拆不掉的鬼墙）。
        /// 不走 RPC 直连是我们自己发起的；这条路由是原版内置的，不算新 RPC（规格 §3.4 的「零新 RPC」口径）。</para>
        ///
        /// <para><b>不设 attacker</b>：规格给的签名就是 <c>ApplyToBuilding(WearNTear, float)</c>。
        /// 原版 <c>RPC_Damage</c> 只在 `m_triggerPrivateArea`（护罩区）分支里读攻击者，其余路径对空攻击者安全；
        /// 而把玩家塞进去会让「自家墙被自己的技能拆了」额外触发护罩区通知，属未评估的副作用。</para>
        /// </summary>
        public static int ApplyToBuilding(WearNTear wnt, float damage)
        {
            if (wnt == null || damage <= 0.001f) return 0;
            try
            {
                var hit = new HitData();
                hit.m_damage.m_damage = damage;       // 无属性伤害：不吃武器类型/元素抗性，只吃建筑自身材料抗性
                hit.m_point = wnt.transform.position + Vector3.up * 0.5f;
                hit.m_dir = Vector3.down;
                hit.m_hitType = HitData.HitType.PlayerHit;
                hit.m_ignorePVP = true;
                wnt.Damage(hit);
                return 1;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Redirect] building damage failed: " + e.Message);
                return 0;
            }
        }

        /// <summary>
        /// 自身伤害缩放（本次受击在 <c>hit.m_damage</c> 上只剩 <paramref name="selfDamage"/>）。
        /// 系数 = 结果 / 原始总量；<c>≈1</c> 时 <see cref="PatchCombatAttackScale.ScaleHit"/> 自带早退（逐字节零变化）。
        /// </summary>
        private static void ScaleSelfDamage(HitData hit, float total, float selfDamage)
        {
            if (hit == null || total <= 0.0001f) return;
            float factor = selfDamage / total;
            if (float.IsNaN(factor) || factor < 0f) factor = 0f;
            if (factor > 1f) factor = 1f;   // 自留比例上钳 1：永不放大本次伤害
            PatchCombatAttackScale.ScaleHit(hit, factor);
        }

        /// <summary>按距离升序插入（取最近 N 个；N ≤ 8，线性插入比排序整个列表更省，且不分配额外数组）。</summary>
        private static void InsertByDistance<T>(List<T> list, T item, Vector3 center) where T : Component
        {
            if (list == null || item == null) return;
            float dist = HorizontalDistance(item.transform.position, center);
            int at = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                Component other = list[i];
                if (other == null) continue;
                if (HorizontalDistance(other.transform.position, center) > dist)
                {
                    at = i;
                    break;
                }
            }
            list.Insert(at, item);
        }

        /// <summary>
        /// 水平距离（与 <c>SkillCombatHelpers.DamageAround</c> 的范围判据同口径）：
        /// 三维距离会把「站在悬崖上方 6 米的怪」判成 8 米外，而玩家观感里它就在身边。
        /// </summary>
        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>退世界 / 重生的确定性清场口（弱键本身也会回收，但清场保证「旧档规格不串新档」）。</summary>
        public static void ClearAll()
        {
            s_redirecting = false;
            // 与 BlinkOnHitRuntime / DeathWardSaveRuntime 同写法（netstandard2.1 的 ConditionalWeakTable
            // 提供 Clear）：清场必须是无条件的，不能写成「逐个 Remove」那种可能半途抛下旧表的循环。
            s_profiles.Clear();
            // Stage D：退世界时同步收掉常驻法阵（幂等；轮询兜底仍在）。
            DdDamageRedirectAura.CloseActive();
        }
    }

    /// <summary>Stage D：供常驻法阵轮询的只读快照（不改写既有行为；到期/无档案返回 false）。</summary>
    public readonly struct DamageRedirectView
    {
        public readonly float RadiusMeters;
        public readonly float ExpireAt;
        public readonly string SkillId;
        public readonly string Element;
        public readonly int RingYear;

        public DamageRedirectView(float radiusMeters, float expireAt, string skillId, string element, int ringYear)
        {
            RadiusMeters = radiusMeters;
            ExpireAt = expireAt;
            SkillId = skillId ?? "";
            Element = element ?? "";
            RingYear = ringYear;
        }
    }
}
