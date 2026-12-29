using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // MeleeActionTracker：**动作事实采集**（melee-empower-qi S3 片；宿主层，零行为改写）。
    //
    // 要解决的问题（spec §3.2.2 难点确认）：`HitData` 只有武器技能整数（`hit.m_skill`），没有动画名/段号字段，
    // 所以「这次命中对应那一刀的哪个动作」必须从**别处**取。本类交两个只读来源：
    //
    //   主源（命中栈内读当前攻击实例）：近战伤害发生在
    //     `动画事件 → Humanoid.OnAttackTrigger → Attack.OnAttackTrigger → DoMeleeAttack → character.Damage`
    //     的同步调用栈内（CharacterAnimEvent.cs:244-252 → Humanoid.cs:555-558 → Attack.cs:609-627）
    //     ⇒ Damage Postfix 里读攻击者 `Humanoid.m_currentAttack` **恰是产生这一击的那个 Attack 实例**。
    //     读四个字段：`m_attackAnimation`（public）/`m_attackChainLevels`（public）/
    //     `m_attackRandomAnimations`（public）/`m_currentAttackCainLevel`（private，原版拼写 Cain）；
    //     另读 `Humanoid.m_currentAttackIsSecondary`（protected）作中键核对。
    //     **注意**：原版每次挥击都 `Clone()` 一份 Attack（Humanoid.cs:304-305），`m_currentAttack`
    //     在 `attack.Start(...)` **返回之后**才赋值（:306-311）——所以 trigger 派发那一刻主源还读不到，
    //     只能在命中同步栈内读（这正是本类被 `SkillLaunchProjectileRuntime` 在命中钩子里调用的原因）。
    //
    //   辅源（trigger 捕获账本）：Harmony Postfix 挂 `ZSyncAnimation.SetTrigger(string)`（ZSyncAnimation.cs:149，
    //     所有攻击 trigger 的唯一漏斗：Attack.cs:421/426/430 三条分支全经过它）。仅当该组件属于**本地玩家**
    //     时记录 `{triggerName, Time.time}` 单槽账本。为什么需要它：`m_attackRandomAnimations >= 2` 的武器
    //     掷出来的随机下标是 `Attack.Start` 内的局部变量、**不落任何字段**（Attack.cs:425-426）⇒
    //     精确变体名只有这条账本有。它同时兜「主源读空」并供对账（spec §3.2.2 第 3 条）。
    //
    // 可信时效窗（spec §9-R9 定稿 1.5s）：非攻击 trigger（jump/emote/dodge）也走 SetTrigger，可能顶掉槽位；
    //   故捕获名只在 `MeleeQiMapRules.CaptureWindowSeconds` 内参与解析，超窗当「无捕获」。
    //
    // 探针支持（spec §3.2.2 第 3 条 / §9-R1 取证门）：`Tick()` 每帧采一次本地玩家 `m_currentAttack` 的
    //   事实快照（同一发只读一次）⇒ 攻击结束后 `dd_attackfact` 仍能回显「最近一次攻击」的
    //   chainLevels / randomAnims / cainLevel，以及捕获账本里的 trigger 名与其年龄。
    //   **没有这个采样，锤类取证不可能完成**：人敲命令时那一刀早已 Stop、`m_currentAttack` 已归空。
    //
    // 纪律：零 Harmony Prefix、零返回值改写、零 trigger 派发改动；零 catch（Gate b 双棘轮：新文件不许
    //   有 empty/silent catch）；字段取不到 ⇒ 该字段按缺省（0/空）+ 一次性警告，绝不崩（原版改名的兜底）。
    // ============================================================================================

    /// <summary>
    /// 一次攻击的动作事实快照（纯数据，零 Unity 类型 ⇒ 探针/日志/测试可逐字段打印）。
    /// `HasAttack == false` 表示「没有攻击实例」（例如刚从主菜单进世界、或刚打完且尚无样本）。
    /// </summary>
    public struct MeleeAttackFact
    {
        /// <summary>是否有攻击实例事实（`Humanoid.m_currentAttack` 非空，或最近一次采样到的攻击）。</summary>
        public bool HasAttack;

        /// <summary>是否有**任何**事实（攻击样本 或 捕获账本之一）——探针「有事实/无事实」判据。</summary>
        public bool HasAnyFact;

        /// <summary>`Attack.m_attackAnimation`（原版动作基名，如 `swing_longsword` / `swing_hammer`）。</summary>
        public string BaseName;

        /// <summary>`Attack.m_attackChainLevels`（&gt;1 时原版发「基名+段号」编号 trigger）。</summary>
        public int ChainLevels;

        /// <summary>`Attack.m_attackRandomAnimations`（&gt;=2 时原版发「基名+随机下标」，精确名只在捕获账本）。</summary>
        public int RandomAnims;

        /// <summary>`Attack.m_currentAttackCainLevel`（**0-based**；原版拼写 Cain；-1 = 未知）。</summary>
        public int CainLevel0Based;

        /// <summary>`Humanoid.m_currentAttackIsSecondary`（这一击是不是中键攻击）。</summary>
        public bool IsSecondary;

        /// <summary>捕获账本最近一条 trigger 名（""=从未捕获；**可能已超时**，用 <see cref="CapturedFresh"/> 判）。</summary>
        public string CapturedTrigger;

        /// <summary>捕获时刻距 now 的秒数（无捕获 = NaN ⇒ 探针打 `none`）。</summary>
        public float CapturedAge;

        /// <summary>捕获是否还在可信窗内（<see cref="MeleeQiMapRules.CaptureWindowSeconds"/>）。</summary>
        public bool CapturedFresh;
    }

    /// <summary>动作事实采集（主源反射 + 辅源 trigger 账本）；只读，零行为改写。</summary>
    public static class MeleeActionTracker
    {
        /// <summary>捕获可信窗（秒）——取 Core 常量，禁在宿主另写一个数字。</summary>
        public const float CaptureWindowSeconds = MeleeQiMapRules.CaptureWindowSeconds;

        // ---------------- 反射缓存（AccessTools 静态字段；取不到 = null ⇒ 该字段按缺省处理，不崩） ----------------
        // 先例：ArrowQuickbarPatches.cs:153-155 用同一手法缓存原版私有字段。
        // 版本升级改名时这里会整片变 null ⇒ 解析退化到「捕获名 / 兜底 H」并打一次性警告，dd_attackfact 探针兼作回归点。

        /// <summary>`Humanoid.m_currentAttack`（protected）。</summary>
        private static readonly FieldInfo s_currentAttackField = AccessTools.Field(typeof(Humanoid), "m_currentAttack");

        /// <summary>`Humanoid.m_currentAttackIsSecondary`（protected）。</summary>
        private static readonly FieldInfo s_currentAttackIsSecondaryField =
            AccessTools.Field(typeof(Humanoid), "m_currentAttackIsSecondary");

        /// <summary>`Attack.m_attackAnimation`（public）。</summary>
        private static readonly FieldInfo s_attackAnimationField = AccessTools.Field(typeof(Attack), "m_attackAnimation");

        /// <summary>`Attack.m_attackChainLevels`（public）。</summary>
        private static readonly FieldInfo s_attackChainLevelsField = AccessTools.Field(typeof(Attack), "m_attackChainLevels");

        /// <summary>`Attack.m_attackRandomAnimations`（public）。</summary>
        private static readonly FieldInfo s_attackRandomAnimationsField =
            AccessTools.Field(typeof(Attack), "m_attackRandomAnimations");

        /// <summary>`Attack.m_currentAttackCainLevel`（private；**原版拼写 Cain**，不是 Chain）。</summary>
        private static readonly FieldInfo s_currentAttackCainLevelField =
            AccessTools.Field(typeof(Attack), "m_currentAttackCainLevel");

        // ---------------- 捕获账本（单槽：只记本地玩家，远程玩家的 trigger 不经过本机这个函数） ----------------

        private static string s_capturedTrigger = "";
        private static float s_capturedAt;
        private static bool s_hasCapture;

        // ---------------- 采样快照（`dd_attackfact` 取证用：攻击结束后仍能回显「最近一次」） ----------------

        private static Attack s_sampledAttack;
        private static MeleeAttackFact s_lastSample;
        private static bool s_hasSample;

        private static bool s_missingFieldsWarned;

        // ---------------- 对外：命中栈内读主源 ----------------

        /// <summary>
        /// 读**这一击**的动作事实（主源）。返回 true = 读到了当前攻击实例；false = 主源读空
        /// （非典型命中：反射/DoT/脚本伤害等），此时 <paramref name="fact"/> 仍带捕获账本字段，
        /// 调用方照 <see cref="MeleeQiMapRules.ResolveWithCapture"/> 继续解析（无捕获 ⇒ 兜底 H）。
        /// 绝不抛：反射字段缺失时逐字段退缺省。
        /// </summary>
        public static bool TryReadLive(Character attacker, out MeleeAttackFact fact)
        {
            WarnMissingFieldsOnce();
            Humanoid humanoid = attacker as Humanoid;
            Attack attack = ReadCurrentAttack(humanoid);
            fact = ApplyCapture(ReadAttack(attack, humanoid));
            if (fact.HasAttack) Remember(attack, fact);
            return fact.HasAttack;
        }

        // ---------------- 对外：实例级读（spec §8.5；swing_launch 的 Stop 钩子唯一入口） ----------------

        /// <summary>
        /// 读**指定攻击实例**的动作事实（swing_launch 的 Stop 钩子用，spec §8.4/§8.5）。
        /// 为什么要有这一层：<see cref="TryReadLive"/> 读的是 `Humanoid.m_currentAttack`，而原版
        /// `Humanoid.StartAttack` 会 `Clone()` 一份 Attack 并在 `Start` **返回之后**才赋给 `m_currentAttack`
        /// （`Humanoid.cs:299-303`），Stop 时刻它虽尚未归空（spec §3.3 实证）——但那是**时序巧合**，不该被依赖；
        /// 钩子手里有 `__instance`（这次 Stop 的那个 Attack）⇒ 实例级入口更稳、零时序假设。
        ///
        /// 实现**零第二份字段读取**：复用私有 <see cref="ReadAttack"/>（四个字段）+ <see cref="ApplyCapture"/>
        /// （捕获账本叠加）<see cref="Remember"/>（探针「最近一次」回显同链）。
        /// <paramref name="attack"/> 为 null ⇒ <paramref name="fact"/> 全缺省（`CainLevel0Based = -1`）且返回 false。
        /// </summary>
        public static bool TryReadInstance(Attack attack, Humanoid owner, out MeleeAttackFact fact)
        {
            WarnMissingFieldsOnce();
            fact = ApplyCapture(ReadAttack(attack, owner));
            if (fact.HasAttack) Remember(attack, fact);
            return fact.HasAttack;
        }

        // ---------------- 对外：探针快照（活体优先，其次最近一次采样） ----------------

        /// <summary>
        /// 探针用快照：此刻正在攻击 ⇒ 读活体（并顺手更新采样）；否则回显最近一次采样（可能为空）。
        /// 捕获账本的年龄/可信位总按**当前时刻**重算（不缓存，免得把「超窗」显示成「新鲜」）。
        /// </summary>
        public static MeleeAttackFact Snapshot()
        {
            WarnMissingFieldsOnce();
            Player local = Player.m_localPlayer;
            if (local != null)
            {
                Attack live = ReadCurrentAttack(local);
                if (live != null)
                {
                    MeleeAttackFact liveFact = ReadAttack(live, local);
                    Remember(live, liveFact);
                    return ApplyCapture(liveFact);
                }
            }
            if (s_hasSample) return ApplyCapture(s_lastSample);
            var none = new MeleeAttackFact();
            none.CainLevel0Based = -1;   // -1 = 未知（不把「没有事实」伪装成「第 1 段」）
            return ApplyCapture(none);
        }

        // ---------------- 对外：逐帧采样（探针取证；无玩家/无攻击时零分配极早退） ----------------

        /// <summary>
        /// 每帧采一次本地玩家 `m_currentAttack` 的事实（同一发只读一次反射 ⇒ 一次挥击只付一次装箱成本）。
        /// 为什么必须在逐帧层采样：原版每次挥击 Clone 一份 Attack 且在 Stop 后把 `m_currentAttack` 置空
        /// （Humanoid.cs:299-303）⇒ 命中栈之外无法再读到「这一刀」的 chainLevels/cainLevel。
        /// 只读，零行为影响；主源字段缺失时本函数立即早退（零开销）。
        /// </summary>
        public static void Tick()
        {
            if (s_currentAttackField == null) return;
            Player local = Player.m_localPlayer;
            if (local == null)
            {
                s_sampledAttack = null;
                return;
            }
            Attack attack = ReadCurrentAttack(local);
            if (attack == null)
            {
                s_sampledAttack = null;
                return;
            }
            if (ReferenceEquals(attack, s_sampledAttack)) return;   // 同一发已采过
            s_sampledAttack = attack;
            s_lastSample = ReadAttack(attack, local);
            s_hasSample = true;
        }

        // ---------------- 对外：退世界清场（挂既有 ResetOnExitWorld 链） ----------------

        /// <summary>
        /// 清捕获账本 + 采样快照（换档/回主菜单不得让上一局的 trigger 名或攻击事实污染下一局解析）。
        /// 幂等；不重置警告位（避免每次退世界重复刷同一条版本警告）。
        /// </summary>
        public static void ResetOnExitWorld()
        {
            s_capturedTrigger = "";
            s_capturedAt = 0f;
            s_hasCapture = false;
            s_sampledAttack = null;
            s_lastSample = default(MeleeAttackFact);
            s_hasSample = false;
        }

        // ---------------- 对外：捕获入口（只由 ZSyncAnimation.SetTrigger Postfix 调） ----------------

        /// <summary>
        /// 记录一条本地玩家的 trigger（单槽覆盖：每玩家只留最近一条，防列表膨胀）。
        /// 只记名字与时刻，不判断是否攻击 trigger（判据在解析侧：表内命中才算，表外走重建/兜底）。
        /// </summary>
        internal static void NoteLocalTrigger(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return;
            s_capturedTrigger = trigger;
            s_capturedAt = Time.time;
            s_hasCapture = true;
        }

        // ---------------- 内部 ----------------

        private static Attack ReadCurrentAttack(Humanoid humanoid)
        {
            if (humanoid == null || s_currentAttackField == null) return null;
            return s_currentAttackField.GetValue(humanoid) as Attack;
        }

        /// <summary>读一个 Attack 实例的四个字段（null ⇒ 全缺省；字段缺失 ⇒ 逐项缺省）。</summary>
        private static MeleeAttackFact ReadAttack(Attack attack, Humanoid owner)
        {
            var fact = new MeleeAttackFact();
            if (attack == null)
            {
                fact.CainLevel0Based = -1;   // -1 = 未知（探针回显 cainLevel=-1，不伪装成「第 1 段」）
                return fact;
            }
            fact.HasAttack = true;
            fact.BaseName = s_attackAnimationField != null
                ? (s_attackAnimationField.GetValue(attack) as string) ?? ""
                : "";
            fact.ChainLevels = ReadInt(s_attackChainLevelsField, attack);
            fact.RandomAnims = ReadInt(s_attackRandomAnimationsField, attack);
            fact.CainLevel0Based = ReadInt(s_currentAttackCainLevelField, attack);
            fact.IsSecondary = owner != null && s_currentAttackIsSecondaryField != null
                && ReadBool(s_currentAttackIsSecondaryField, owner);
            return fact;
        }

        /// <summary>把捕获账本的当前状态叠加到一份事实快照上（年龄按 now 现算）。</summary>
        private static MeleeAttackFact ApplyCapture(MeleeAttackFact fact)
        {
            fact.CapturedTrigger = s_hasCapture ? s_capturedTrigger : "";
            fact.CapturedAge = s_hasCapture ? Time.time - s_capturedAt : float.NaN;
            fact.CapturedFresh = s_hasCapture && MeleeQiMapRules.IsCaptureFresh(fact.CapturedAge);
            fact.HasAnyFact = fact.HasAttack || s_hasCapture;
            return fact;
        }

        /// <summary>记住一次命中时的活体事实（探针与「最近一次」回显共用；覆盖式，单槽）。</summary>
        private static void Remember(Attack attack, MeleeAttackFact fact)
        {
            s_sampledAttack = attack;
            s_lastSample = fact;
            s_hasSample = true;
        }

        private static int ReadInt(FieldInfo field, object instance)
        {
            if (field == null || instance == null) return 0;
            object value = field.GetValue(instance);
            return value is int ? (int)value : 0;
        }

        private static bool ReadBool(FieldInfo field, object instance)
        {
            if (field == null || instance == null) return false;
            object value = field.GetValue(instance);
            return value is bool && (bool)value;
        }

        /// <summary>
        /// 原版字段缺失（版本改名）时的一次性警告（说人话纪律：禁静默错方向）。六个字段只要缺一个就报一次，
        /// 报清楚缺了谁 —— 后续排查不需要再猜。字段齐全时本函数是一次 bool 判断，零日志。
        /// </summary>
        private static void WarnMissingFieldsOnce()
        {
            if (s_missingFieldsWarned) return;
            string missing = "";
            if (s_currentAttackField == null) missing += " Humanoid.m_currentAttack";
            if (s_currentAttackIsSecondaryField == null) missing += " Humanoid.m_currentAttackIsSecondary";
            if (s_attackAnimationField == null) missing += " Attack.m_attackAnimation";
            if (s_attackChainLevelsField == null) missing += " Attack.m_attackChainLevels";
            if (s_attackRandomAnimationsField == null) missing += " Attack.m_attackRandomAnimations";
            if (s_currentAttackCainLevelField == null) missing += " Attack.m_currentAttackCainLevel";
            if (missing.Length == 0) return;
            s_missingFieldsWarned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning(
                    "[MeleeQi] 原版攻击字段缺失（游戏版本改名？）：" + missing.Trim()
                    + "；动作→方向解析将退化到捕获 trigger / 兜底 H（不崩、不静默错方向）。");
            }
        }
    }

    // ============================================================================================
    // 辅源捕获补丁：ZSyncAnimation.SetTrigger(string) 的**只读 Postfix**（spec §3.2.2 第 2 条）。
    //
    // 为什么挂这里：原版三条攻击分支（chain / random / bare，Attack.cs:411-430）**全部**经
    // `ZSyncAnimation.SetTrigger(string)`（ZSyncAnimation.cs:149）⇒ 它是攻击 trigger 的唯一漏斗。
    // 为什么只要 string 重载：`SetTrigger` 只有这一个公开重载；真正的动画落地在 RPC 侧
    // （`RPC_SetTrigger(long, string)`，ZSyncAnimation.cs:218-221），远程玩家的 trigger 不走本方法 ⇒
    // 本补丁天然只看见「本机发出的动作」，随后再按「组件归属 = 本地玩家」筛一道。
    // 只读纪律：Postfix 不改参数、不改返回值、不干预 RPC 派发（零行为改写）。
    // ============================================================================================

    /// <summary>本地玩家攻击 trigger 捕获（只读 Postfix；供动作→方向解析的辅源）。</summary>
    [HarmonyPatch(typeof(ZSyncAnimation), "SetTrigger", new Type[] { typeof(string) })]
    public static class PatchMeleeTriggerCapture
    {
        // 形参名用 __0 而不是 name：原版参数改名时 Harmony 绑定不会失败（位置绑定最稳）。
        static void Postfix(ZSyncAnimation __instance, string __0)
        {
            if (__instance == null || string.IsNullOrEmpty(__0)) return;
            Player local = Player.m_localPlayer;
            if (local == null) return;
            // ZSyncAnimation 与 Character 同挂角色根节点（Character.cs:668 `m_zanim = GetComponent<ZSyncAnimation>()`）
            Character owner = __instance.GetComponent<Character>();
            if (owner == null || owner != local) return;
            MeleeActionTracker.NoteLocalTrigger(__0);
        }
    }
}
